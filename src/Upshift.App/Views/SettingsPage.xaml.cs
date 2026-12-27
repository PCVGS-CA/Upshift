using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Upshift.App.Services;
using Upshift.Core.Catalog;
using Upshift.Core.Hardware;
using Upshift.Core.Install;
using Upshift.Core.Models;
using Upshift.Core.Services;
using Upshift.Core.UserFiles;
using Windows.Storage.Pickers;

namespace Upshift.App.Views;

/// <summary>
/// Settings in categories (General, OptiScaler, Measure, Store &amp; add-ons, Your files, Advanced): a list on the left, top tabs
/// when the window is narrow, and the last one opened remembered. Each row is a SettingsCard (label and one line of help on the
/// left, the control on the right, longer help in an ⓘ tooltip). The search box jumps to a row. No path with the Windows user
/// name is shown.
/// </summary>
public sealed partial class SettingsPage : Page
{
    /// <summary>A category to open next time Settings opens (set by other pages, e.g. the Store's "Add your file in Settings").</summary>
    public static string? RequestedCategory { get; set; }

    private static readonly (string Id, string Title, string Glyph)[] Categories =
    {
        ("general", "General", "\uE713"), ("optiscaler", "OptiScaler", "\uE7F4"), ("measure", "Measure", "\uE9D2"),
        ("store", "Store & add-ons", "\uE719"), ("files", "Your files", "\uE8B7"), ("advanced", "Advanced", "\uE90F")
    };

    private bool _switchingCategory;

    public SettingsPage()
    {
        InitializeComponent();
        BuildCategories();
        StartPageBox.SelectedItem = StartPageBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == AppServices.Settings.Current.StartPage)
                                    ?? StartPageBox.Items[0];
        _startPageReady = true;
        ShowChannel();
        SteamGridDbKeyBox.Password = AppServices.Settings.Current.SteamGridDbKey ?? "";
        AutoCheckSwitch.IsOn = AppServices.Settings.Current.AutoCheckUpdates;
        AutoCheckSwitch.Toggled += AutoCheck_Toggled;
        _loadingTestBuilds = true;
        RadeonOptiScalerSwitch.IsOn = AppServices.Settings.Current.UseOptiScalerOnRadeon;
        // Only for cards AMDNR supports; on every other card the setting changes nothing.
        RadeonOptiScalerCard.Visibility = AppServices.AmdnrSupported || AppServices.Settings.Current.UseOptiScalerOnRadeon ? Visibility.Visible : Visibility.Collapsed;
        TestBuildsSwitch.IsOn = AppServices.Settings.Current.OptiScalerTestBuilds;
        TestBuildUpdateBox.SelectedIndex = AppServices.Settings.Current.TestBuildAutoUpdate ? 1 : 0;
        TestBuildUpdateCard.Visibility = TestBuildsSwitch.IsOn ? Visibility.Visible : Visibility.Collapsed;
        _loadingTestBuilds = false;
        CatalogUrlBox.Text = AppServices.Settings.Current.CatalogUrl;
        CatalogStatusText.Text = AppServices.CatalogStatus
            ?? (AppServices.UsingRemoteCatalog
                ? string.IsNullOrWhiteSpace(AppServices.Settings.Current.CatalogUrl) ? "Using Upshift's online catalog." : "Using the catalog from this address."
                : "Using the built-in catalog (the online one isn't newer or couldn't be reached).");
        BuildUserFileRows();
        Helpers.Sections.Bind(AdvancedFilesExpander, "settings.notUsedFiles");
        ShowScsKiller();

        BuildHiddenRows();
        Helpers.Sections.Bind(HiddenExpander, "settings.hiddenGames");
        Helpers.Sections.Bind(OverlayExpander, "settings.overlay");
        Helpers.AutoScroll.Attach(PageScroller);
        BuildMeasureKeys();
        BuildFsr4ModelDefault();
        BuildAnr();
        BuildDeveloperOptions();
        if (DeveloperPanel.Visibility == Visibility.Visible) RequestedCategory ??= "advanced";
        ShowCategory(RequestedCategory ?? AppServices.Settings.Current.SettingsCategory, remember: RequestedCategory is null);
        RequestedCategory = null;
    }

    // ---------------- categories ----------------

    private IEnumerable<StackPanel> Panels => new[] { GeneralPanel, OptiScalerPanel, MeasurePanel, StorePanel, FilesPanel, AdvancedPanel };

    private void BuildCategories()
    {
        foreach (var (id, title, glyph) in Categories)
        {
            var item = new ListViewItem
            {
                Tag = id,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 12,
                    Children = { new FontIcon { Glyph = glyph, FontSize = 16 }, new TextBlock { Text = title } }
                }
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, title);
            CategoryList.Items.Add(item);
            var tab = new SelectorBarItem { Text = title, Tag = id };
            CategoryTabs.Items.Add(tab);
        }
    }

    /// <summary>Shows one category's rows and selects it in the list and the tabs; remembered for next time.</summary>
    private void ShowCategory(string? id, bool remember = true)
    {
        if (Categories.All(c => c.Id != id)) id = "general";
        _switchingCategory = true;
        foreach (var panel in Panels) panel.Visibility = (string)panel.Tag == id ? Visibility.Visible : Visibility.Collapsed;
        CategoryList.SelectedItem = CategoryList.Items.OfType<ListViewItem>().First(i => (string)i.Tag == id);
        CategoryTabs.SelectedItem = CategoryTabs.Items.First(i => (string)i.Tag == id);
        _switchingCategory = false;
        PageScroller.ChangeView(null, 0, null, true);
        if (!remember || AppServices.Settings.Current.SettingsCategory == id) return;
        var settings = AppServices.Settings.Current;
        settings.SettingsCategory = id!;
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void CategoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_switchingCategory && CategoryList.SelectedItem is ListViewItem { Tag: string id }) ShowCategory(id);
    }

    private void CategoryTabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_switchingCategory && sender.SelectedItem is { Tag: string id }) ShowCategory(id);
    }

    /// <summary>Narrow window: the categories become tabs above the rows.</summary>
    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 820;
        CategoryList.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        CategoryTabs.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        NavColumn.Width = narrow ? new GridLength(0) : new GridLength(220);
        Grid.SetColumn(NavHeader, narrow ? 1 : 0);
        Grid.SetColumn(CategoryTabs, 1);
        Grid.SetRow(CategoryTabs, narrow ? 0 : 0);
        NavHeader.Orientation = narrow ? Orientation.Horizontal : Orientation.Vertical;
        CategoryTabs.Margin = narrow ? new Thickness(0, 96, 0, 0) : new Thickness(0);
    }

    // ---------------- search ----------------

    /// <summary>Every row the search can jump to: its label, help and keywords, and the category it's in.</summary>
    private List<(string Header, string Text, string Category, FrameworkElement Row)> Index()
    {
        var rows = new List<(string, string, string, FrameworkElement)>();
        foreach (var panel in Panels)
            foreach (var row in Rows(panel))
                switch (row)
                {
                    case Helpers.SettingsCard card when card.Header.Length > 0:
                        rows.Add((card.Header, $"{card.Header} {card.Description} {card.Tip} {card.Keywords}", (string)panel.Tag, card));
                        break;
                    case Helpers.SettingsExpander expander:
                        rows.Add((expander.Header, $"{expander.Header} {expander.Description} {expander.Tip} {expander.Keywords}", (string)panel.Tag, expander));
                        break;
                }
        return rows;
    }

    private static IEnumerable<FrameworkElement> Rows(Panel panel)
    {
        foreach (var child in panel.Children.OfType<FrameworkElement>())
        {
            yield return child;
            if (child is Panel inner) foreach (var nested in Rows(inner)) yield return nested;
        }
    }

    private List<(string Header, string Text, string Category, FrameworkElement Row)> Matches(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Index().Where(r => words.All(w => r.Text.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            .OrderByDescending(r => r.Header.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    private void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var text = sender.Text.Trim();
        sender.ItemsSource = text.Length == 0 ? null
            : Matches(text).Select(m => $"{m.Header} · {Categories.First(c => c.Id == m.Category).Title}").Distinct().Take(12).ToList();
    }

    private void Search_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string chosen) JumpTo(chosen.Split(" · ")[0]);
    }

    private void Search_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is string chosen) JumpTo(chosen.Split(" · ")[0]);
        else if (Matches(args.QueryText.Trim()).FirstOrDefault() is { Header: { } header }) JumpTo(header);
    }

    /// <summary>Opens the row's category, scrolls it into view and outlines it for a moment.</summary>
    private void JumpTo(string header)
    {
        if (Index().FirstOrDefault(r => r.Header == header) is not { Row: { } row } match) return;
        ShowCategory(match.Category);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            row.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.2, AnimationDesired = true });
            if (row is Helpers.SettingsCard card) card.Flash();
            if (row is Helpers.SettingsExpander expander) { expander.IsExpanded = true; expander.Flash(); }
        });
    }

    // ---------------- General: update channel ----------------

    private bool _loadingChannel;

    private void ShowChannel()
    {
        _loadingChannel = true;
        ChannelBox.SelectedIndex = AppUpdates.OnNightlyChannel ? 1 : 0;
        _loadingChannel = false;
    }

    private void ChannelStatus(string? text)
    {
        ChannelStatusText.Text = text ?? "";
        ChannelStatusText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Channel_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingChannel) return;
        var nightly = ChannelBox.SelectedIndex == 1;
        ChannelBox.IsEnabled = false;
        void Progress() => DispatcherQueue.TryEnqueue(() => ChannelStatus(AppUpdates.Message));
        AppUpdates.Changed += Progress;
        try
        {
            if (!await AppUpdates.SetChannelAsync(nightly))
            {
                ShowChannel();
                ChannelStatus("Wait for the download in progress to finish.");
                return;
            }
            // A copy that can't update itself says so in the status line.
            if (nightly || !AppUpdates.IsNightlyBuild || AppUpdates.State == AppUpdateState.Available || !AppUpdates.CanUpdate) return;
            // Leaving Nightly: the latest Stable is an older version, so it's only installed when asked for.
            var answer = await ShowDialogAsync(new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "Go back to the latest Stable now?",
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = "Upshift downloads the latest Stable, installs it over this Nightly and restarts. Your settings and everything " +
                           "installed in games stay. Features only this Nightly has are gone until a Stable has them; what they put in a " +
                           "game stays there.\n\nOr keep this Nightly: the next Stable will replace it."
                },
                PrimaryButtonText = "Go back now", CloseButtonText = "Wait for the next Stable", DefaultButton = ContentDialogButton.Primary
            });
            if (answer == ContentDialogResult.Primary && await AppUpdates.GoBackToStableAsync() is { } problem) ChannelStatus(problem);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ChannelStatus("Couldn't save the setting. " + Helpers.ScreenText.Clean(ex.Message)); }
        finally
        {
            AppUpdates.Changed -= Progress;
            ChannelBox.IsEnabled = true;
        }
    }

    // ---------------- General: page at start-up ----------------

    private bool _startPageReady;

    private void StartPage_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_startPageReady || StartPageBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var settings = AppServices.Settings.Current;
        settings.StartPage = tag;
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ---------------- Advanced: logs, reset ----------------

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        var logs = Path.Combine(AppServices.DataDir, "logs");
        Directory.CreateDirectory(logs);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{logs}\"") { UseShellExecute = true });
    }

    /// <summary>Choices back to their defaults. Kept: your files, hidden games, the SteamGridDB key, records of what's in games, and
    /// test builds / ANR while a game uses them.</summary>
    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        var answer = await ShowDialogAsync(new ContentDialog
        {
            XamlRoot = XamlRoot, Title = "Reset settings?",
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "Switches, choices and remembered layout go back to their defaults. Your files, hidden games, the SteamGridDB key " +
                       "and everything installed in games stay as they are. Test builds and ANR stay allowed while a game uses them."
            },
            PrimaryButtonText = "Reset", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
        });
        if (answer != ContentDialogResult.Primary) return;
        var s = AppServices.Settings.Current;
        var fresh = new Core.Services.AppSettings();
        s.AutoCheckUpdates = fresh.AutoCheckUpdates;
        s.StartPage = fresh.StartPage;
        s.CatalogUrl = fresh.CatalogUrl;
        s.MeasureHotkey = fresh.MeasureHotkey;
        s.MeasureSeconds = fresh.MeasureSeconds;
        s.MeasureOverlay = fresh.MeasureOverlay;
        s.OverlayCorner = fresh.OverlayCorner;
        s.OverlayStyle = fresh.OverlayStyle;
        s.OverlayOpacity = fresh.OverlayOpacity;
        s.OverlayItems = null;
        s.Fsr4ModelDefault = fresh.Fsr4ModelDefault;
        s.TestBuildAutoUpdate = fresh.TestBuildAutoUpdate;
        s.StoreAutoUpdate = fresh.StoreAutoUpdate;
        s.OpenSections = new();
        s.SettingsCategory = "advanced";
        if (GameUpdates.GamesOnTestBuild().Count == 0) s.OptiScalerTestBuilds = false;
        if (StoreService.Games(Anr.ComponentId).Count == 0) s.AnrEnabled = false;
        try { AppServices.Settings.Save(s); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        AppServices.RaiseEffectiveGpuChanged();
        AppServices.Updates.NotifyChanged();
        // The page is rebuilt from the saved settings.
        RequestedCategory = "advanced";
        Frame?.Navigate(typeof(SettingsPage));
        Frame?.BackStack.Clear();
    }

    private void ScsKillerStore_Click(object sender, RoutedEventArgs e)
    {
        StorePage.RequestedEntry = "scskiller";
        (App.MainAppWindow as MainWindow)?.ShowPage("store");
    }

    // ---------------- Experimental: ANR ----------------

    private bool _fillingAnr;

    private void BuildAnr()
    {
        _fillingAnr = true;
        var settings = AppServices.Settings.Current;
        AnrSwitch.IsOn = settings.AnrEnabled;
        AnrUpdateBox.SelectedIndex = settings.StoreAutoUpdate ? 1 : 0;
        _fillingAnr = false;
    }

    private async void Anr_Toggled(object sender, RoutedEventArgs e)
    {
        if (_fillingAnr) return;
        var settings = AppServices.Settings.Current;
        if (AnrSwitch.IsOn && !settings.AnrNoticeShown)
        {
            // Said once, the first time it's turned on.
            await new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "ANR frame generation (beta)", CloseButtonText = "OK",
                Content = new TextBlock { Text = Upshift.Core.Install.Anr.Notice, TextWrapping = TextWrapping.Wrap }
            }.ShowAsync();
            settings.AnrNoticeShown = true;
        }
        settings.AnrEnabled = AnrSwitch.IsOn;
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        AppServices.RaiseEffectiveGpuChanged();   // option panels are rebuilt, so the choice appears or goes

    }

    private void AnrUpdate_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingAnr || AnrUpdateBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var settings = AppServices.Settings.Current;
        settings.StoreAutoUpdate = tag == "auto";
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ---------------- FSR 4 model for new installs ----------------

    private bool _fillingModels;

    private void BuildFsr4ModelDefault()
    {
        _fillingModels = true;
        foreach (var choice in Enum.GetValues<Upshift.Core.Install.Fsr4ModelChoice>())
            Fsr4ModelDefaultBox.Items.Add(new ComboBoxItem { Content = Upshift.Core.Install.Fsr4Models.Label(choice), Tag = choice.ToString() });
        var current = Upshift.Core.Install.Fsr4Models.Parse(AppServices.Settings.Current.Fsr4ModelDefault).ToString();
        Fsr4ModelDefaultBox.SelectedItem = Fsr4ModelDefaultBox.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == current);
        _fillingModels = false;
    }

    private void Fsr4ModelDefault_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingModels || Fsr4ModelDefaultBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var settings = AppServices.Settings.Current;
        settings.Fsr4ModelDefault = tag;
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ---------------- Measure performance ----------------

    private bool _fillingKeys;

    private void BuildMeasureKeys()
    {
        _fillingKeys = true;
        foreach (var vk in GlobalHotkey.OfferedKeys)
            MeasureKeyBox.Items.Add(new ComboBoxItem { Content = GlobalHotkey.KeyName(vk), Tag = vk });
        var current = AppServices.Settings.Current.MeasureHotkey;
        MeasureKeyBox.SelectedItem = MeasureKeyBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == current) ?? MeasureKeyBox.Items[9];
        _fillingKeys = false;
    }

    private void MeasureKey_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingKeys || MeasureKeyBox.SelectedItem is not ComboBoxItem { Tag: int vk }) return;
        var settings = AppServices.Settings.Current;
        settings.MeasureHotkey = vk;
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ---------------- Hidden games ----------------

    private void BuildHiddenRows()
    {
        HiddenRows.Children.Clear();
        var hidden = AppServices.Settings.Current.HiddenGames.OrderBy(h => h.Value, StringComparer.CurrentCultureIgnoreCase).ToList();
        HiddenExpander.Description = hidden.Count == 0 ? "None hidden." : $"{hidden.Count} hidden. They're still scanned; they just don't show up.";
        if (hidden.Count == 0)
        {
            HiddenRows.Children.Add(new TextBlock { Text = "No games are hidden.", FontSize = 12, Foreground = Brush("SubtleTextBrush") });
            return;
        }
        foreach (var (id, name) in hidden)
        {
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            var show = new Button { Content = "Show in Library" };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(show, $"Show {name} in Library");
            show.Click += (_, _) =>
            {
                var settings = AppServices.Settings.Current;
                settings.HiddenGames.Remove(id);
                AppServices.Settings.Save(settings);
                AppServices.RaiseHiddenGamesChanged();
                BuildHiddenRows();
            };
            Grid.SetColumn(show, 1);
            row.Children.Add(show);
            HiddenRows.Children.Add(row);
        }
    }

    // ---------------- Optional files you supply ----------------

    private static readonly (UserFileKind Kind, string Title, string Use)[] UserFileKinds =
    {
        (UserFileKind.DlssNr, "DLSS 5 (nvngx_dlssnr.dll)", "Used by a later version of this app."),
        (UserFileKind.Fsr4Int8, "FSR 4.0.2c INT8 (amdxcffx64.dll)", "Used by the \"Your 4.0.2c file\" FSR 4 source in a game's OptiScaler options.")
        // The FSR 4.1.1b file is no longer offered (AMD's official FSR 4.1 covers RX 6000). A file added earlier stays in
        // user-files, and games that use it keep it until switched in their FSR 4 options.
    };

    private bool _dialogOpen;

    /// <summary>A running or finished "Find it for me" search for one file.</summary>
    private sealed class SearchState
    {
        public CancellationTokenSource Cts { get; } = new();
        public bool Running { get; set; } = true;
        public string Status { get; set; } = "";
        public List<FoundFile> Found { get; set; } = new();
    }

    private readonly Dictionary<UserFileKind, SearchState> _searches = new();
    private readonly Dictionary<UserFileKind, StackPanel> _resultPanels = new();

    private static Microsoft.UI.Xaml.Media.Brush Brush(string key) => (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[key];

    private void BuildUserFileRows()
    {
        UserFileRows.Children.Clear();
        AdvancedFileRows.Children.Clear();
        _resultPanels.Clear();
        foreach (var (kind, title, use) in UserFileKinds)
        {
            var info = AppServices.UserFiles.Get(kind);
            var texts = new StackPanel { Spacing = 2 };
            texts.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            texts.Children.Add(new TextBlock
            {
                FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
                Foreground = Brush("SubtleTextBrush"),
                Text = info is null
                    ? $"Not added. {use}"
                    : kind == UserFileKind.DlssNr
                        ? $"{Dlss5.CheckFile(info.Path, AppServices.Catalog).Label} · SHA-256 {info.Sha256}"
                        : kind == UserFileKind.Fsr411bInt8
                            ? $"Modified file: not signed by AMD, can't be verified as safe · Version {VersionText(kind, info.Version)} · SHA-256 {info.Sha256}"
                            : $"Version {VersionText(kind, info.Version)} · SHA-256 {info.Sha256} · Community build, can't be verified. {use}"
            });
            if (kind == UserFileKind.Fsr411bInt8 && info is not null)
            {
                if (AppServices.Catalog.Fsr411bRelease is { } release)
                    texts.Children.Add(new TextBlock
                    {
                        FontSize = 12, TextWrapping = TextWrapping.Wrap,
                        Text = ReleaseFileCheck.Remembered(info.Sha256, release, AppServices.UserFiles.Folder) switch
                        {
                            ReleaseMatch.Matches => $"✓ The file from the {release.Name} release (checked against its download).",
                            ReleaseMatch.Different => $"⚠ Not the file from the {release.Name} release. Kept because you chose it.",
                            _ => $"Not checked against the {release.Name} release (its download wasn't found when you added it)."
                        }
                    });
                texts.Children.Add(new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Text = use });
            }
            if (kind == UserFileKind.DlssNr)
            {
                // The catalog's rule for this card (or the pretend one), in one sentence.
                var option = NeuralSelector.Evaluate(AppServices.EffectiveGpu, AppServices.Catalog);
                texts.Children.Add(new TextBlock
                {
                    FontSize = 12, TextWrapping = TextWrapping.Wrap,
                    Text = Dlss5.FileRule(option) + (AppServices.PretendGpu is { } p ? $" (preview: {p.Name})" : "")
                });
            }

            var running = _searches.TryGetValue(kind, out var search) && search.Running;
            var select = new Button { Content = "Select file…" };
            select.Click += async (_, _) => await SelectUserFileAsync(kind);
            var find = new Button { Content = running ? "Stop searching" : "Find it for me" };
            find.Click += async (_, _) =>
            {
                if (_searches.TryGetValue(kind, out var s) && s.Running) s.Cts.Cancel();
                else await FindUserFileAsync(kind);
            };
            var remove = new Button { Content = "Remove", IsEnabled = info is not null };
            remove.Click += async (_, _) =>
            {
                if (kind == UserFileKind.DlssNr && !await AskAboutGamesUsingDlss5Async()) return;
                AppServices.UserFiles.Remove(kind);
                BuildUserFileRows();
            };

            var results = new StackPanel { Spacing = 6 };
            _resultPanels[kind] = results;

            var row = new StackPanel { Spacing = 6 };
            row.Children.Add(texts);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { select, find, remove } };
            row.Children.Add(buttons);
            if (kind == UserFileKind.Fsr411bInt8 && AppServices.Catalog.Fsr411bRelease is { Url.Length: > 0 } get)
            {
                // Upshift only opens the release page; it never downloads this file.
                var open = new Button { Content = $"Get {get.Name}" };
                ToolTipService.SetToolTip(open, get.Url);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(open, $"Get {get.Name}");
                open.Click += async (_, _) =>
                {
                    if (Uri.TryCreate(get.Url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                        await Windows.System.Launcher.LaunchUriAsync(uri);
                };
                buttons.Children.Add(open);
                row.Children.Add(new TextBlock
                {
                    FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brush("SubtleTextBrush"),
                    Text = $"Download the release, then choose {get.FileName} here. Made for RDNA 2 cards."
                });
            }
            row.Children.Add(results);
            // The title is the card's label; the rest of the row (state, buttons, search) goes under it.
            texts.Children.RemoveAt(0);
            var card = new Helpers.SettingsCard
            {
                Header = title, Description = UsedFor(kind), Wide = true, Action = row,
                Keywords = $"{UserFileStore.FileNameFor(kind)} file user dlss5 fsr4 modified"
            };
            (AppliesHere(kind) ? UserFileRows : AdvancedFileRows).Children.Add(card);
            RenderSearch(kind);
        }
        AdvancedFilesExpander.Visibility = AdvancedFileRows.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        AdvancedFilesExpander.Description = AdvancedFileRows.Children.Count == 1 ? "1 file for other graphics cards." : $"{AdvancedFileRows.Children.Count} files for other graphics cards.";
    }

    private static string UsedFor(UserFileKind kind) => kind switch
    {
        UserFileKind.DlssNr => "NVIDIA's DLSS 5 file, for the DLSS 5 build.",
        UserFileKind.Fsr4Int8 => "Modified FSR 4 file for cards without official FSR 4.",
        _ => "Modified FSR 4 file."
    };

    /// <summary>Whether a file is used with this PC's card (or the pretend one): the rest goes under "Not used on this PC".</summary>
    private static bool AppliesHere(UserFileKind kind)
    {
        var gpu = AppServices.EffectiveGpu;
        return kind switch
        {
            UserFileKind.DlssNr => gpu?.Vendor == GpuVendor.Nvidia,
            UserFileKind.Fsr4Int8 or UserFileKind.Fsr411bInt8 => gpu?.Vendor == GpuVendor.Amd && gpu.Generation is not ("RDNA 4" or "RDNA 3")
                                                               && AppServices.OfficialFsr4 != OfficialFsr4.Ready,
            _ => true
        };
    }

    /// <summary>
    /// Before the stored DLSS 5 file is removed: when games still have it (a DLSS 5 build switched in), asks "Also
    /// remove DLSS 5 from these games?". Yes switches each back to regular OptiScaler, keeping its settings; No leaves
    /// them as they are. Returns false when the user cancels (nothing is removed then).
    /// </summary>
    private async Task<bool> AskAboutGamesUsingDlss5Async()
    {
        var games = GameUpdates.GamesUsingDlss5File();
        if (games.Count == 0) return true;
        if (_dialogOpen) return false;

        var list = new StackPanel { Spacing = 4 };
        list.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = "These games still use your DLSS 5 file. Yes switches each back to regular OptiScaler (your settings are kept); " +
                   "No leaves them as they are. Either way, Upshift's stored copy is deleted."
        });
        foreach (var game in games) list.Children.Add(new TextBlock { Text = "• " + game.Name, TextWrapping = TextWrapping.Wrap });

        ContentDialogResult answer;
        _dialogOpen = true;
        try
        {
            answer = await new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "Also remove DLSS 5 from these games?", Content = list,
                PrimaryButtonText = "Yes", SecondaryButtonText = "No", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
            }.ShowAsync();
        }
        finally { _dialogOpen = false; }
        if (answer == ContentDialogResult.None) return false;
        if (answer == ContentDialogResult.Secondary) return true;

        var problems = new List<string>();
        foreach (var game in games)
        {
            var result = await GameUpdates.SwitchBackAsync(game, null);
            if (!result.Success) problems.Add($"{game.Name}: {result.Message}");
        }
        if (problems.Count > 0)
        {
            _dialogOpen = true;
            try
            {
                await new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = "Some games weren't switched back", CloseButtonText = "OK",
                    Content = new TextBlock { Text = string.Join("\n", problems), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }
                }.ShowAsync();
            }
            finally { _dialogOpen = false; }
        }
        return true;
    }

    // ---------------- Developer options ----------------

    /// <summary>Shown when Settings is opened with Shift held, or while a pretend card is set (so it can be turned off).</summary>
    private void BuildDeveloperOptions()
    {
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!shift && AppServices.PretendGpu is null && !AppServices.ShowHelixSrForTesting && AppServices.PretendAmdDriver is null) return;
        DeveloperPanel.Visibility = Visibility.Visible;
        _building = true;
        ShowHelixSrSwitch.IsOn = AppServices.ShowHelixSrForTesting;
        PretendAmdDriverBox.Text = AppServices.PretendAmdDriver ?? "";
        PretendGpuBox.Items.Clear();
        PretendGpuBox.Items.Add(new ComboBoxItem { Content = $"Off (this PC's card: {AppServices.Gpu?.Name ?? "not detected"})" });
        foreach (var gpu in AppServices.PretendGpus)
            PretendGpuBox.Items.Add(new ComboBoxItem { Content = $"{gpu.Name} ({gpu.Generation})", Tag = gpu });
        PretendGpuBox.SelectedItem = PretendGpuBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is GpuInfo g && g == AppServices.PretendGpu)
                                     ?? PretendGpuBox.Items[0];
        _building = false;
    }

    private bool _building;

    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        if (_dialogOpen) return ContentDialogResult.None;
        _dialogOpen = true;
        try { return await dialog.ShowAsync(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { return ContentDialogResult.None; }
        finally { _dialogOpen = false; }
    }

    private void ShowHelixSr_Toggled(object sender, RoutedEventArgs e)
    {
        if (_building) return;
        AppServices.SetShowHelixSrForTesting(ShowHelixSrSwitch.IsOn);
    }

    private void PretendGpu_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_building || PretendGpuBox.SelectedItem is not ComboBoxItem item) return;
        AppServices.SetPretendGpu(item.Tag as GpuInfo);
        BuildUserFileRows();
    }

    /// <summary>The file's version; the DLSS 5 file's with its name, "310.8.0.0 (DLSS 5)".</summary>
    private static string VersionText(UserFileKind kind, string? version) =>
        version is null ? "unknown" : kind == UserFileKind.DlssNr ? Helpers.Ui.VersionLabel(version, UserFileStore.FileNameFor(kind)) : version;

    private async Task SelectUserFileAsync(UserFileKind kind)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add(".dll");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainAppWindow));
        var file = await picker.PickSingleFileAsync();
        if (file is not null) await ImportAsync(kind, file.Path);
    }

    /// <summary>
    /// Searches Downloads, Desktop, Documents, the games' folders and then the drives (read-only). Each file shows up
    /// under the row as soon as it's found, so one can be used without waiting; the button stops the search.
    /// </summary>
    private async Task FindUserFileAsync(UserFileKind kind)
    {
        var name = UserFileStore.FileNameFor(kind);
        var state = new SearchState { Status = $"Looking for {name}…" };
        _searches[kind] = state;
        BuildUserFileRows();

        var games = AppServices.Library.Current.Select(g => g.InstallDir).ToList();
        // For the 4.1.1b file only Downloads, Desktop and Documents, never AMD-signed copies or OptiScaler packages.
        if (UserFileStore.MustBeModified(kind)) state.Status = $"Looking for a modified {name} in Downloads, Desktop and Documents…";
        var result = await AppServices.UserFiles.FindAsync(kind, games,
            new Progress<string>(s => { if (state.Running) { state.Status = s; RenderSearch(kind); } }),
            new Progress<FoundFile>(f =>
            {
                if (state.Found.Any(x => x.Path.Equals(f.Path, StringComparison.OrdinalIgnoreCase))) return;
                state.Found.Add(f);
                RenderSearch(kind);
            }),
            state.Cts.Token);

        // The search may finish before its last progress reports arrive, so its own list is the complete one.
        state.Found = result.Found;
        state.Running = false;
        state.Status = result.Cancelled
            ? state.Found.Count == 0 ? "Search cancelled." : $"Search cancelled. Found {state.Found.Count} so far:"
            : state.Found.Count == 0
                ? UserFileStore.MustBeModified(kind)
                    ? "No modified copy found in Downloads, Desktop or Documents (AMD's ordinary signed copies are skipped). Use Select file… if it's elsewhere."
                    : "No copy found on this PC. Download the file first, then use Select file…"
                : $"Search finished. Found {state.Found.Count}:";
        state.Cts.Dispose();
        if (_searches.TryGetValue(kind, out var current) && current == state) BuildUserFileRows();
    }

    /// <summary>The status line and the found files under a row, each with "Use this one".</summary>
    private void RenderSearch(UserFileKind kind)
    {
        if (!_resultPanels.TryGetValue(kind, out var panel)) return;
        panel.Children.Clear();
        if (!_searches.TryGetValue(kind, out var state)) return;

        var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (state.Running) statusRow.Children.Add(new ProgressRing { IsActive = true, Width = 16, Height = 16 });
        statusRow.Children.Add(new TextBlock { Text = state.Status, FontSize = 12, Foreground = Brush("SubtleTextBrush"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(statusRow);

        foreach (var file in state.Found)
        {
            var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(6), Background = Brush("LayerFillColorDefaultBrush") };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var texts = new StackPanel { Spacing = 1 };
            texts.Children.Add(new TextBlock { Text = Helpers.ScreenText.FriendlyPath(file.Path), FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            texts.Children.Add(new TextBlock
            {
                Text = $"Version {VersionText(kind, file.Version)} · Modified {file.Modified:d MMM yyyy HH:mm}",
                FontSize = 12, Foreground = Brush("SubtleTextBrush")
            });
            grid.Children.Add(texts);
            var use = new Button { Content = "Use this one", VerticalAlignment = VerticalAlignment.Center };
            use.Click += async (_, _) => await UseFoundAsync(kind, file.Path);
            Grid.SetColumn(use, 1);
            grid.Children.Add(use);
            panel.Children.Add(grid);
        }
    }

    private async Task UseFoundAsync(UserFileKind kind, string path)
    {
        if (_searches.TryGetValue(kind, out var state))
        {
            if (state.Running) state.Cts.Cancel();
            _searches.Remove(kind);
        }
        await ImportAsync(kind, path);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        foreach (var s in _searches.Values.Where(s => s.Running)) s.Cts.Cancel();
    }

    private async Task ImportAsync(UserFileKind kind, string path)
    {
        try
        {
            await AppServices.UserFiles.ImportAsync(kind, path);
            if (kind == UserFileKind.Fsr411bInt8 && AppServices.Catalog.Fsr411bRelease is { } release)
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(path));
                var up = dir is null ? null : Path.GetDirectoryName(dir);
                var folders = new[] { dir, up, up is null ? null : Path.GetDirectoryName(up), KnownFolders.Downloads,
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) }.OfType<string>();
                var check = await Task.Run(() => ReleaseFileCheck.Check(path, release, folders, AppServices.UserFiles.Folder));
                BuildUserFileRows();
                await ShowDialogAsync(new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = check.Match switch
                    {
                        ReleaseMatch.Matches => $"{release.Name} file added",
                        ReleaseMatch.Different => $"This isn't the {release.Name} file",
                        _ => "File added, not checked"
                    },
                    Content = new TextBlock { Text = check.Message, TextWrapping = TextWrapping.Wrap },
                    CloseButtonText = "OK"
                });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (_dialogOpen) return;
            _dialogOpen = true;
            try
            {
                await new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = "That file wasn't added",
                    Content = new TextBlock { Text = Helpers.ScreenText.Clean(ex.Message), TextWrapping = TextWrapping.Wrap }, CloseButtonText = "OK"
                }.ShowAsync();
            }
            finally { _dialogOpen = false; }
        }
        BuildUserFileRows();
    }

    // ---------------- Updates ----------------

    // ---------------- SCSKiller (only started, never read or changed) ----------------

    private void ShowScsKiller()
    {
        var picked = AppServices.Settings.Current.ScsKillerPath;
        var found = ScsKiller.Find();
        ScsKillerText.Text = found is null ? "Not found. Get it in the Store, or select SCSKiller.exe if you installed it yourself."
            : picked is { Length: > 0 } && found == picked ? $"Using the SCSKiller.exe you selected ({Helpers.ScreenText.FriendlyPath(Path.GetDirectoryName(picked)!)})."
            : ScsKiller.FromStore ? "Using the copy from the Upscaler Store (in Upshift's folder)." : "Found where SCSKiller's installer puts it.";
        ClearScsKillerButton.IsEnabled = picked is { Length: > 0 };
    }

    private async void SelectScsKiller_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add(".exe");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainAppWindow));
        if (await picker.PickSingleFileAsync() is not { } file) return;
        if (!string.Equals(Path.GetFileName(file.Path), ScsKiller.ExeName, StringComparison.OrdinalIgnoreCase))
        {
            ScsKillerText.Text = $"That's not {ScsKiller.ExeName}.";
            return;
        }
        var settings = AppServices.Settings.Current;
        settings.ScsKillerPath = file.Path;
        AppServices.Settings.Save(settings);
        ShowScsKiller();
    }

    private void ClearScsKiller_Click(object sender, RoutedEventArgs e)
    {
        var settings = AppServices.Settings.Current;
        settings.ScsKillerPath = null;
        AppServices.Settings.Save(settings);
        ShowScsKiller();
    }

    private void PretendAmdDriver_LostFocus(object sender, RoutedEventArgs e)
    {
        if (PretendAmdDriverBox.Text.Trim() != (AppServices.PretendAmdDriver ?? "")) AppServices.SetPretendAmdDriver(PretendAmdDriverBox.Text);
    }

    private bool _loadingTestBuilds;

    /// <summary>"Use OptiScaler on my Radeon instead of AMDNR": brings back OptiScaler's install, the DLSS 5 build and AMD-NR.</summary>
    private void RadeonOptiScaler_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loadingTestBuilds) return;
        var settings = AppServices.Settings.Current;
        settings.UseOptiScalerOnRadeon = RadeonOptiScalerSwitch.IsOn;
        AppServices.Settings.Save(settings);
        AppServices.RaiseEffectiveGpuChanged();   // option panels and the Overview are rebuilt
        GameUpdates.RefreshAllCards();
    }

    /// <summary>"Allow OptiScaler test builds": a one-time notice the first time; on asks GitHub about the nightlies straight away.</summary>
    private async void TestBuilds_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loadingTestBuilds) return;
        var settings = AppServices.Settings.Current;
        if (TestBuildsSwitch.IsOn && !settings.TestBuildsNoticeShown)
        {
            await new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "OptiScaler test builds", CloseButtonText = "OK",
                Content = new TextBlock { Text = Services.TestBuilds.NoticeText, TextWrapping = TextWrapping.Wrap }
            }.ShowAsync();
            settings.TestBuildsNoticeShown = true;
        }
        settings.OptiScalerTestBuilds = TestBuildsSwitch.IsOn;
        TestBuildUpdateCard.Visibility = TestBuildsSwitch.IsOn ? Visibility.Visible : Visibility.Collapsed;
        AppServices.Settings.Save(settings);
        AppServices.RaiseEffectiveGpuChanged();   // option panels are rebuilt, so the version picker appears or goes
        if (TestBuildsSwitch.IsOn)
            _ = Task.Run(async () => { try { await Services.TestBuilds.CheckAsync(); } catch (Exception ex) when (ex is not OutOfMemoryException) { Services.CrashLog.Write(ex, "Test build check"); } });
        else AppServices.Updates.NotifyChanged();
    }

    private void TestBuildUpdate_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingTestBuilds || TestBuildUpdateBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var settings = AppServices.Settings.Current;
        settings.TestBuildAutoUpdate = tag == "auto";
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void AutoCheck_Toggled(object sender, RoutedEventArgs e)
    {
        var settings = AppServices.Settings.Current;
        settings.AutoCheckUpdates = AutoCheckSwitch.IsOn;
        AppServices.Settings.Save(settings);
    }

    /// <summary>Saves the address and fetches it straight away; a valid, newer catalog is used from the next start.</summary>
    private async void SaveCatalogUrl_Click(object sender, RoutedEventArgs e)
    {
        var url = CatalogUrlBox.Text.Trim();
        if (url.Length > 0 && !(Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
        {
            CatalogStatusText.Text = "Enter an https:// address, or leave it empty to use Upshift's online catalog.";
            return;
        }
        var settings = AppServices.Settings.Current;
        settings.CatalogUrl = url;
        AppServices.Settings.Save(settings);
        CatalogStatusText.Text = "Downloading the catalog…";
        AppServices.CatalogStatus = await Core.Catalog.RemoteCatalog.RefreshAsync(AppServices.DataDir, settings.EffectiveCatalogUrl, AppServices.BuiltInCatalog, AppInfo.UserAgent, CancellationToken.None);
        CatalogStatusText.Text = AppServices.CatalogStatus;
    }

    private async void SaveSteamGridDbKey_Click(object sender, RoutedEventArgs e)
    {
        var key = SteamGridDbKeyBox.Password.Trim();
        try
        {
            var settings = AppServices.Settings.Current;
            settings.SteamGridDbKey = key.Length == 0 ? null : key;
            AppServices.Settings.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SteamGridDbStatusText.Text = $"Couldn't save: {Helpers.ScreenText.Clean(ex.Message)}";
            return;
        }

        // Games that found nothing before get another try with the new key.
        await AppServices.Library.ForgetArtworkMissesAsync();
        AppServices.RaiseArtworkSettingsChanged();
        SteamGridDbStatusText.Text = key.Length == 0
            ? "Saved. SteamGridDB won't be used."
            : "Saved. Games without a cover will be looked up again in the background.";
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        GpuList.ItemsSource = await AppServices.GetAllGpusAsync();
    }

    /// <summary>"Remove Upshift from all games…": lists the games, asks, removes, then shows what was done and skipped.</summary>
    private async void RemoveFromGames_Click(object sender, RoutedEventArgs e)
    {
        if (Services.GameUpdates.IsBusy || Services.InstallRunner.IsRunning)
        {
            RemoveFromGamesText.Text = "Another change to a game is running. Try again when it has finished.";
            return;
        }
        var games = AppServices.Library.Current.ToList();
        var targets = await Task.Run(() => Core.Install.GameCleanup.Find(games));
        var cacheBackup = Core.Install.ShaderLeftovers.Pending(AppServices.DataDir);
        var fsr4Upgrades = AmdFsr4Upgrade.Records(AppServices.DataDir);
        if (targets.Count == 0 && !cacheBackup && fsr4Upgrades.Count == 0)
        {
            RemoveFromGamesText.Text = "No game has changes from Upshift.";
            return;
        }

        var list = targets.Select(t => "• " + t.Name).ToList();
        if (cacheBackup) list.Add("• What Pre-build shaders left (its data and moved-aside driver caches)");
        list.AddRange(fsr4Upgrades.Select(r => $"• {r.GameName}: AMD's FSR 4 upgrade (taken off AMD's driver list)"));
        var answer = await ShowDialogAsync(new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Remove Upshift from all games?",
            Content = new ScrollViewer
            {
                MaxHeight = 360,
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = string.Join("\n", list) + "\n\nOptiScaler and everything Upshift added goes, and the game's own DLSS, FSR and XeSS files " +
                           "Upshift replaced come back. Your OptiScaler settings are saved, so a reinstall can restore them. Files changed " +
                           "since Upshift's change are left as they are and listed. Games in protected folders ask for Windows' permission." +
                           (Core.Detection.GameNotes.WarnBeforeRemoving(AppServices.EffectiveGpu?.Vendor) ? "\n\n" + Core.Detection.GameNotes.RemoveWarning : "")
                }
            },
            PrimaryButtonText = "Remove", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary
        });
        if (answer != ContentDialogResult.Primary) return;

        RemoveFromGamesButton.IsEnabled = false;
        RemoveFromGamesRing.IsActive = true;
        try
        {
            var summary = await Services.RemoveFromGames.RunAsync(games, new Progress<string>(p => RemoveFromGamesText.Text = p), inApp: true);
            RemoveFromGamesText.Text = summary.Skipped.Count == 0
                ? $"Done: {summary.Done.Count} game(s)."
                : $"Done: {summary.Done.Count} game(s); {summary.Skipped.Count} skipped (see the list).";
            await ShowDialogAsync(new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = summary.Skipped.Count == 0 ? "Upshift was removed from your games" : "Some games were skipped",
                Content = new ScrollViewer
                {
                    MaxHeight = 420,
                    Content = new TextBlock { Text = summary.Text(), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }
                },
                CloseButtonText = "OK"
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            RemoveFromGamesText.Text = $"Stopped: {Helpers.ScreenText.Clean(ex.Message)}";
        }
        finally
        {
            RemoveFromGamesButton.IsEnabled = true;
            RemoveFromGamesRing.IsActive = false;
        }
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppServices.DataDir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppServices.DataDir}\"") { UseShellExecute = true });
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        var cache = Path.Combine(AppServices.DataDir, "library.json");
        if (File.Exists(cache)) File.Delete(cache);
        CacheStatusText.Text = "Done. The next scan starts fresh. Folders you added yourself are kept.";
    }
}
