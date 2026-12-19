using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Upshift.App.Helpers;
using Upshift.App.Services;
using Upshift.Core.Catalog;
using Upshift.Core.Install;
using Upshift.Core.Models;
using Upshift.Core.Store;
using Windows.Storage.Pickers;

namespace Upshift.App.Views;

/// <summary>
/// The Upscaler Store: where things are got (the Updates page lists what's already on this PC). Cards from store.json in
/// sections (Managed by Upshift, Apps, Driver features, and a collapsed "Not installable yet"), each with its main action:
/// Open, Add to a game, Get / Open, Get on Steam, Open page. The detail panel has the description, notes, licence and link,
/// and per type: Upshift's own panel (HelixSR's setup, the DLSS 5 build's download), an app's version and Remove, a driver
/// feature's "how to turn it on", or for anything that goes into games a checklist of what's missing on this PC (each with
/// the button that fixes it) and every game's status with Add, Set up (does the missing steps after one confirmation),
/// Remove or Undo set-up.
/// </summary>
public sealed partial class StorePage : Page
{
    private StoreEntry? _selected;
    private bool _busy;
    private string _status = "";

    /// <summary>An entry to show when the page opens (set by other pages).</summary>
    public static string? RequestedEntry { get; set; }

    public StorePage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (RequestedEntry is { } id)
            {
                _selected = StoreService.Store.Find(id);
                RequestedEntry = null;
                if (_selected is not null && !StoreService.WorksOnThisPc(_selected)) FitsSwitch.IsOn = false;
            }
            Fill();
            StoreService.AppChanged += OnAppChanged;
        };
        Unloaded += (_, _) => StoreService.AppChanged -= OnAppChanged;
    }

    private void OnAppChanged(string id) => DispatcherQueue.TryEnqueue(() => { if (!_busy) Fill(); });

    private void Filter_Changed(object sender, object e) => Fill();
    private void Search_Changed(object sender, TextChangedEventArgs e) => Fill();

    private IEnumerable<StoreEntry> Visible()
    {
        var store = StoreService.Store;
        var status = (StatusBox?.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        var type = (TypeBox?.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        var search = SearchBox?.Text?.Trim() ?? "";
        // Game-specific mods show only when one of your games is theirs ("For your games").
        var games = AppServices.Library.Current;
        return store.Entries.Where(e =>
            (e.Games is not { Count: > 0 } || games.Any(g => StoreGames.Matches(e, g)))
            && !StoreService.HiddenForAmdnr(e)
            && (FitsSwitch?.IsOn != true || StoreService.WorksOnThisPc(e))
            && (status.Length == 0 || e.Status == status)
            && (type.Length == 0 || e.Type == type)
            && (search.Length == 0 || $"{e.Name} {e.Author} {e.Description} {e.Notes} {UiText.T(e.Description)} {UiText.T(e.Name)}".Contains(search, StringComparison.CurrentCultureIgnoreCase)));
    }

    private void Fill()
    {
        if (Cards is null) return;
        var list = Visible().ToList();
        Cards.Children.Clear();
        // Entries recommended for this card's vendor go first, under their own heading, and nowhere else.
        var vendor = AppServices.EffectiveGpu?.Vendor.ToString().ToLowerInvariant();
        var recommended = list.Where(e => e.Recommend is { } r && r == vendor && StoreCatalog.FitsGpu(e, AppServices.EffectiveGpu)).ToList();
        var heading = StoreTypes.RecommendedFor(vendor);
        foreach (var section in recommended.Count > 0 ? StoreTypes.Sections.Prepend(heading) : StoreTypes.Sections)
        {
            var inSection = section == heading ? recommended : list.Where(e => StoreTypes.SectionOf(e) == section && !recommended.Contains(e)).ToList();
            if (inSection.Count == 0) continue;
            var grid = new GridView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true };
            AutomationProperties.SetName(grid, section);
            grid.ItemClick += Card_Click;
            foreach (var entry in inSection) grid.Items.Add(CardFor(entry));
            if (section == StoreTypes.NotYet)
            {
                // Projects without a downloadable release: kept apart, collapsed, below everything that installs.
                var expander = new Expander
                {
                    Header = $"{UiText.T(section)} ({inSection.Count})", Content = grid, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 10, 0, 0)
                };
                AutomationProperties.SetName(expander, section);
                Helpers.Sections.Bind(expander, "store.notYet");
                Cards.Children.Add(expander);
                continue;
            }
            Cards.Children.Add(new TextBlock { Text = UiText.T(section), FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) });
            Cards.Children.Add(grid);
        }
        var all = StoreService.Store.Entries.Count;
        CountText.Text = UiText.Russian ? $"Показано {list.Count} из {all}" : list.Count == all ? $"{all} entries" : $"{list.Count} of {all} entries"
                         + (FitsSwitch.IsOn && list.Count < all ? " (Works on my PC is on)" : "");
        if (_selected is null || !list.Contains(_selected)) _selected = list.FirstOrDefault();
        ShowDetail();
    }

    // ---------------- cards ----------------

    private FrameworkElement CardFor(StoreEntry e)
    {
        // A fixed height: GridView gives every item the first one's size, so a taller card would be cut off at the bottom.
        var grid = new Grid { Width = 310, Height = 186, Padding = new Thickness(14, 12, 14, 12), RowSpacing = 4, Tag = e };
        for (var i = 0; i < 5; i++) grid.RowDefinitions.Add(new RowDefinition { Height = i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        var title = new Grid { ColumnSpacing = 8 };
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        title.Children.Add(new TextBlock { Text = UiText.T(e.Name), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var badge = Badge(e.Status);
        Grid.SetColumn(badge, 1);
        title.Children.Add(badge);
        grid.Children.Add(title);
        var description = new TextBlock { Text = UiText.T(e.Description), TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 };
        Grid.SetRow(description, 1);
        grid.Children.Add(description);
        var gpus = OneLine(StoreTags.Gpus(e), 12);
        ToolTipService.SetToolTip(gpus, StoreTags.Gpus(e));
        Grid.SetRow(gpus, 2);
        grid.Children.Add(gpus);
        var apis = OneLine(StoreTags.Apis(e), 12);
        apis.Foreground = Subtle();
        Grid.SetRow(apis, 3);
        grid.Children.Add(apis);
        var bottom = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 4, 0, 0) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var type = OneLine(StoreTypes.Label(e.Type), 12);
        type.Foreground = Subtle();
        type.VerticalAlignment = VerticalAlignment.Center;
        bottom.Children.Add(type);
        var action = MainAction(e);
        Grid.SetColumn(action, 1);
        bottom.Children.Add(action);
        Grid.SetRow(bottom, 4);
        grid.Children.Add(bottom);
        AutomationProperties.SetName(grid, e.Name);
        return new Border
        {
            Child = grid, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"], Tag = e
        };
    }

    private static TextBlock OneLine(string text, double size) => new() { Text = UiText.T(text), FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };

    /// <summary>Every card's main button.</summary>
    private Button MainAction(StoreEntry e)
    {
        var app = e.Type == StoreTypes.App ? StoreService.AppInstalled(e) : null;
        var steam = e.App?.SteamAppId is { } id ? Core.Discovery.SteamSource.AppInstalled(id) : (bool?)null;
        var label = e.Type switch
        {
            StoreTypes.Builtin => "Open",
            StoreTypes.App when steam is not null => steam == true ? "Open" : "Get on Steam",
            StoreTypes.App when e.App?.Installs is not null => StoreService.InstalledProgram(e) is not null ? "Open" : app is null ? "Get" : "Run setup",
            StoreTypes.App => app is null ? "Get" : "Open",
            StoreTypes.DriverFeature => "Open",
            StoreTypes.LinkOnly => "Open page",
            _ => "Add to a game"
        };
        var button = new Button { Content = UiText.T(label), Padding = new Thickness(12, 4, 12, 4) };
        if (label is "Get" or "Add to a game" or "Get on Steam" or "Run setup") button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        AutomationProperties.SetName(button, $"{label}: {e.Name}");
        button.Click += async (_, _) =>
        {
            _selected = e;
            switch (e.Type)
            {
                case StoreTypes.App when label == "Run setup":
                    if (StoreService.RunAppSetup(e) is { } swhy) await Message($"{e.Name}'s setup didn't start", swhy);
                    break;
                case StoreTypes.App when steam is not null || app is not null || label == "Open":
                    if (StoreService.OpenApp(e) is { } why) await Message($"{e.Name} didn't open", why);
                    break;
                case StoreTypes.App:
                    ShowDetail();
                    await GetAppAsync(e);
                    return;
                case StoreTypes.DriverFeature:
                    if (StoreService.OpenDriverApp(e) is { } dwhy) await Message($"{e.Name} didn't open", dwhy);
                    break;
                case StoreTypes.LinkOnly:
                    await Windows.System.Launcher.LaunchUriAsync(new Uri(e.Repo));
                    break;
                case StoreTypes.Builtin when e.Builtin is not ("helixsr" or "dlss5"):
                    OpenBuiltin(e);
                    return;
            }
            ShowDetail();
        };
        return button;
    }

    private static Brush Subtle() => (Brush)Application.Current.Resources["SubtleTextBrush"];

    private static Border Badge(string status) => new()
    {
        CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), VerticalAlignment = VerticalAlignment.Top,
        Background = Ui.Brush(status switch { "Stable" => "#1F6F43", "Beta" => "#7A5A00", _ => "#8A2B2B" }),
        Child = new TextBlock { Text = UiText.Status(status), FontSize = 11, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White) }
    };

    private void Card_Click(object sender, ItemClickEventArgs e)
    {
        _selected = (e.ClickedItem as FrameworkElement)?.Tag as StoreEntry;
        ShowDetail();
    }

    private static void OpenBuiltin(StoreEntry e)
    {
        if (e.Builtin == "testbuilds") SettingsPage.RequestedCategory = "optiscaler";
        (App.MainAppWindow as MainWindow)?.ShowPage(e.Builtin switch { "upscaler-files" => "updates", "testbuilds" => "settings", _ => "library" });
    }

    // ---------------- detail ----------------

    private void ShowDetail()
    {
        Detail.Children.Clear();
        if (_selected is not { } e)
        {
            Detail.Children.Add(new TextBlock { Text = UiText.Russian ? "Ничего не найдено. Отключите фильтр «Для моего ПК»." : "Nothing matches. Turn off Works on my PC to see everything.", TextWrapping = TextWrapping.Wrap });
            return;
        }
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        head.Children.Add(new TextBlock { Text = UiText.T(e.Name), FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 250 });
        head.Children.Add(Badge(e.Status));
        Detail.Children.Add(head);
        Detail.Children.Add(new TextBlock { Text = $"{e.Author} · {UiText.T(StoreTypes.Label(e.Type))}", Foreground = Subtle(), TextWrapping = TextWrapping.Wrap });
        Detail.Children.Add(new TextBlock { Text = UiText.T(e.Description), TextWrapping = TextWrapping.Wrap });
        Detail.Children.Add(new TextBlock { Text = $"{UiText.T(StoreTags.Gpus(e))} · {UiText.T(StoreTags.Apis(e))}", FontSize = 12, TextWrapping = TextWrapping.Wrap });
        if (e.Notes is { Length: > 0 } notes) Detail.Children.Add(new TextBlock { Text = UiText.T(notes), TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        Detail.Children.Add(new TextBlock { Text = $"{UiText.T("Licence")}: {e.License}", Foreground = Subtle() });
        if (!StoreService.WorksOnThisPc(e)) Detail.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Message = "Not for the graphics card in this PC." });

        var linkText = e.Type is StoreTypes.DriverFeature || e.Section == StoreTypes.DriverSection ? "Open page" : "Open project page";
        var link = new HyperlinkButton { Content = UiText.T(linkText), NavigateUri = new Uri(e.Repo), Padding = new Thickness(0) };
        AutomationProperties.SetName(link, linkText);
        Detail.Children.Add(link);

        switch (e.Type)
        {
            case StoreTypes.Builtin: BuiltinPanel(e); break;
            case StoreTypes.App: AppPanel(e); break;
            case StoreTypes.DriverFeature: DriverPanel(e); break;
            case StoreTypes.LinkOnly:
                Detail.Children.Add(Line(e.Section == StoreTypes.DriverSection
                    ? "A setting in your graphics driver's own app; Upshift doesn't change it."
                    : "No downloadable release Upshift can use yet. Follow the project's own instructions; it becomes installable here once store.json lists a release."));
                break;
            default: AddToGamePanel(e); break;
        }
    }

    private static TextBlock Line(string text) => new() { Text = UiText.T(text), TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Subtle() };
    private static TextBlock Heading(string text) => new() { Text = UiText.T(text), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) };
    private static Style Accent => (Style)Application.Current.Resources["AccentButtonStyle"];

    // ---- builtin: Upshift's own panels ----

    private void BuiltinPanel(StoreEntry e)
    {
        switch (e.Builtin)
        {
            case "helixsr":
                // HelixSR's setup, notices and Remove (the same view the Updates page shows once it's set up).
                Detail.Children.Add(new HelixSrRowView());
                return;
            case "dlss5":
                Dlss5Panel();
                return;
        }
        var open = new Button
        {
            Content = UiText.T(e.Builtin switch
            {
                "upscaler-files" => "Open the Updates page", "testbuilds" => "Open Settings > OptiScaler", _ => "Open the Library"
            })
        };
        AutomationProperties.SetName(open, "Open in Upshift");
        open.Click += (_, _) => OpenBuiltin(e);
        Detail.Children.Add(open);
        var where = e.Builtin switch
        {
            "optiscaler" => "Pick a game in the Library, then Install OptiScaler (or Select to install it on several games).",
            "upscaler-files" => "Per game: Upscaling > Updates for this game. For all games: the DLSS, FidelityFX and XeSS rows on the Updates page.",
            "amd-fsr4" => "Pick a DirectX 12 game, then Upscaling > Allow AMD's FSR 4 upgrade.",
            "testbuilds" => "Then pick Test build on a game's Upscaling tab.",
            _ => null
        };
        if (where is not null) Detail.Children.Add(Line(where));
    }

    /// <summary>The DLSS 5 build (Skynizz): its download, your DLSS 5 file, and the card's rule. Switching stays on each game's page.</summary>
    private void Dlss5Panel()
    {
        var component = AppServices.Catalog.Components.FirstOrDefault(c => c.Id == "optiscaler-dlss5");
        Detail.Children.Add(Heading("On this PC"));
        if (component is null) { Detail.Children.Add(Line("This catalog doesn't list the DLSS 5 build.")); return; }
        var cached = AppServices.Components.Downloaded(component).OrderByDescending(d => d.Version, StringComparer.Ordinal).FirstOrDefault();
        var option = NeuralSelector.Evaluate(AppServices.EffectiveGpu, AppServices.Catalog);
        var file = AppServices.UserFiles.Get(Core.UserFiles.UserFileKind.DlssNr);
        Detail.Children.Add(Checkmark(cached is not null, cached is null ? $"{component.Name}: not downloaded" : $"{component.Name} {cached.Version} downloaded"));
        Detail.Children.Add(Checkmark(file is not null, file is null ? "Your DLSS 5 file (nvngx_dlssnr.dll): not added" : $"Your DLSS 5 file: {Dlss5.CheckFile(file.Path, AppServices.Catalog).Label}"));
        Detail.Children.Add(Line(Dlss5.FileRule(option)));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var status = Line(_status);
        if (cached is null && component.PinnedVersion is { } pinned)
        {
            var download = new Button { Content = $"Download {pinned}", Style = Accent, IsEnabled = !_busy };
            AutomationProperties.SetName(download, "Download the DLSS 5 build");
            download.Click += async (_, _) => await RunAsync(status, async p =>
            {
                await AppServices.Components.EnsureAsync(component, pinned, p, CancellationToken.None);
                AppServices.Updates.NotifyChanged();
                return null;
            });
            buttons.Children.Add(download);
        }
        if (file is null)
        {
            var add = new Button { Content = "Add your file in Settings" };
            add.Click += (_, _) => { SettingsPage.RequestedCategory = "files"; (App.MainAppWindow as MainWindow)?.ShowPage("settings"); };
            buttons.Children.Add(add);
        }
        Detail.Children.Add(buttons);
        Detail.Children.Add(status);
        Detail.Children.Add(Line("Then, per game: Upscaling > More options > DLSS 5. Its updates are on the Updates page once it's downloaded."));
    }

    // ---- app ----

    private void AppPanel(StoreEntry e)
    {
        Detail.Children.Add(Heading("On this PC"));
        var status = Line(_status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (e.App?.SteamAppId is { } steamId)
        {
            var installed = Core.Discovery.SteamSource.AppInstalled(steamId);
            Detail.Children.Add(Checkmark(installed, installed ? "Installed through Steam" : "Not installed"));
            var open = new Button { Content = UiText.T(installed ? "Open" : "Get on Steam"), Style = Accent };
            AutomationProperties.SetName(open, installed ? $"Open {e.Name}" : "Get on Steam");
            open.Click += async (_, _) => { if (StoreService.OpenApp(e) is { } why) await Message($"{e.Name} didn't open", why); };
            buttons.Children.Add(open);
            Detail.Children.Add(buttons);
            Detail.Children.Add(Line("Bought and installed through Steam. Upshift only opens it."));
            return;
        }
        var app = StoreService.AppInstalled(e);
        var newest = StoreService.NewestKnown(e.Id);
        if (e.App?.Installs is not null)
        {
            SetupAppPanel(e, app, newest, status, buttons);
            return;
        }
        if (StoreNeeds.For(e).Count > 0)
        {
            Detail.Children.Add(new TextBlock { Text = UiText.T("What it needs"), FontSize = 13, FontWeight = FontWeights.SemiBold });
            NeedsPanel(e, status);
        }
        Detail.Children.Add(Checkmark(app is not null, app is null ? "Not in Upshift's folder" : $"Version {app.Version}" + (app.Released is { } r ? $" ({r.LocalDateTime:d MMM yyyy})" : "")));
        if (app is null)
        {
            var get = new Button { Content = UiText.T("Get"), Style = Accent, IsEnabled = !_busy };
            AutomationProperties.SetName(get, $"Get {e.Name}");
            get.Click += async (_, _) => await GetAppAsync(e);
            buttons.Children.Add(get);
        }
        else
        {
            var open = new Button { Content = UiText.T("Open"), Style = Accent };
            AutomationProperties.SetName(open, $"Open {e.Name}");
            open.Click += async (_, _) => { if (StoreService.OpenApp(e) is { } why) await Message($"{e.Name} didn't open", why); };
            buttons.Children.Add(open);
            if (newest is not null && newest.Tag != app.Version)
            {
                var update = new Button { Content = $"Update to {newest.Tag}", IsEnabled = !_busy };
                update.Click += async (_, _) => await GetAppAsync(e);
                buttons.Children.Add(update);
            }
            var remove = new Button { Content = UiText.T("Remove"), IsEnabled = !_busy };
            AutomationProperties.SetName(remove, $"Remove {e.Name}");
            remove.Click += async (_, _) =>
            {
                if (StoreService.RemoveApp(e) is { } why) await Message($"{e.Name} wasn't removed", why);
                Fill();
            };
            buttons.Children.Add(remove);
        }
        Detail.Children.Add(buttons);
        Detail.Children.Add(status);
        Detail.Children.Add(Line($"Kept in Upshift's own folder and started from there: nothing is installed in Windows and {e.Name}'s own installer is never run. " +
                                 "Updates follow Settings > Store & add-ons (Ask first by default)."));
    }

    /// <summary>
    /// An app installed by its own setup (NeuralHub): Get keeps the author's setup in Upshift's folder (checked against GitHub's
    /// digest); "Run setup" starts it when the user presses it, never elevated by Upshift; once Windows lists the program, Open.
    /// </summary>
    private void SetupAppPanel(StoreEntry e, StoreAppRecord? setup, Upshift.Core.Components.ReleaseInfo? newest, TextBlock status, StackPanel buttons)
    {
        if (StoreNeeds.For(e).Count > 0)
        {
            Detail.Children.Add(new TextBlock { Text = UiText.T("What it needs"), FontSize = 13, FontWeight = FontWeights.SemiBold });
            NeedsPanel(e, status);
        }
        var program = StoreService.InstalledProgram(e);
        Detail.Children.Add(Checkmark(setup is not null, setup is null ? "Setup not downloaded" : $"Setup {setup.Version} in Upshift's folder" + (setup.Released is { } r ? $" ({r.LocalDateTime:d MMM yyyy})" : "")));
        Detail.Children.Add(Checkmark(program is not null, program is null ? $"{e.Name} isn't installed" : $"{e.Name} is installed"));
        if (program is not null)
        {
            var open = new Button { Content = UiText.T("Open"), Style = Accent };
            AutomationProperties.SetName(open, $"Open {e.Name}");
            open.Click += async (_, _) => { if (StoreService.OpenApp(e) is { } why) await Message($"{e.Name} didn't open", why); };
            buttons.Children.Add(open);
        }
        if (setup is null)
        {
            var get = new Button { Content = program is null ? "Get" : "Get its setup", Style = program is null ? Accent : null, IsEnabled = !_busy };
            AutomationProperties.SetName(get, $"Get {e.Name}");
            get.Click += async (_, _) => await GetAppAsync(e);
            buttons.Children.Add(get);
        }
        else
        {
            if (newest is not null && newest.Tag != setup.Version)
            {
                var update = new Button { Content = $"Get {newest.Tag}", IsEnabled = !_busy };
                AutomationProperties.SetName(update, $"Get {e.Name} {newest.Tag}");
                update.Click += async (_, _) => await GetAppAsync(e);
                buttons.Children.Add(update);
            }
            var run = new Button { Content = program is null ? "Run setup" : "Run setup again", Style = program is null ? Accent : null };
            AutomationProperties.SetName(run, $"Run {e.Name} setup");
            run.Click += async (_, _) => { if (StoreService.RunAppSetup(e) is { } why) await Message($"{e.Name}'s setup didn't start", why); };
            buttons.Children.Add(run);
            var remove = new Button { Content = "Remove setup", IsEnabled = !_busy };
            AutomationProperties.SetName(remove, $"Remove {e.Name} setup");
            remove.Click += async (_, _) =>
            {
                if (StoreService.RemoveApp(e) is { } why) await Message($"{e.Name}'s setup wasn't removed", why);
                Fill();
            };
            buttons.Children.Add(remove);
        }
        var check = new HyperlinkButton { Content = UiText.T("Check again"), Padding = new Thickness(0) };
        check.Click += (_, _) => ShowDetail();
        Detail.Children.Add(buttons);
        Detail.Children.Add(check);
        Detail.Children.Add(status);
        Detail.Children.Add(Line($"{e.Name} installs itself with its own setup, which you run from here; Upshift never runs it with admin rights " +
                                 "(the setup may ask Windows itself). Uninstall it in Windows Settings > Apps. New setups follow Settings > Store & add-ons (Ask first by default)."));
    }

    private async Task GetAppAsync(StoreEntry e)
    {
        if (_busy) return;
        var status = Descendants(Detail).OfType<TextBlock>().LastOrDefault() ?? Line("");
        // Anything else it needs first (another app, a runtime): Get everything, with its one confirmation.
        if (StoreNeedsService.Blocker(e) is { } blocker) { await Message($"{e.Name} can't be got yet", $"First: {blocker.Text}."); return; }
        if (StoreNeedsService.PlanFor(e).Steps.Count > 1) { await GetEverythingAsync(e, status); return; }
        if (e.Status == "Experimental" && !await NoticeOnceAsync(e)) return;
        await RunAsync(status, p => StoreService.GetAppAsync(e, p), $"{e.Name} wasn't added");
    }

    // ---- driver feature ----

    private void DriverPanel(StoreEntry e)
    {
        Detail.Children.Add(Heading("How to turn it on"));
        Detail.Children.Add(new TextBlock { Text = e.Driver?.HowTo ?? "", TextWrapping = TextWrapping.Wrap });
        var vendor = e.Driver?.Vendor ?? "";
        var found = DriverApps.Find(vendor) is not null;
        var open = new Button { Content = found ? $"Open {DriverApps.AppName(vendor)}" : $"Get {DriverApps.AppName(vendor)}", Style = Accent };
        AutomationProperties.SetName(open, found ? "Open the driver app" : "Get the driver app");
        open.Click += async (_, _) => { if (StoreService.OpenDriverApp(e) is { } why) await Message("It didn't open", why); };
        Detail.Children.Add(open);
        Detail.Children.Add(Line(found ? "A setting in your driver's own app; Upshift doesn't change it." : $"{DriverApps.AppName(vendor)} wasn't found on this PC, so this opens its download page."));
    }

    // ---- add to a game: checklist, then each game ----

    private void AddToGamePanel(StoreEntry e)
    {
        Detail.Children.Add(Heading("Add to a game"));
        var status = Line(_status);
        NeedsPanel(e, status);

        var states = AppServices.Library.Current.Where(g => e.Games is not { Count: > 0 } || StoreGames.Matches(e, g))
            .Select(g => StoreSetup.ForGame(e, g)).ToList();
        var shown = states.Where(s => s.Kind != StoreSetup.GameKind.Blocked)
            .OrderBy(s => s.Kind switch { StoreSetup.GameKind.Added => 0, StoreSetup.GameKind.Ready => 1, _ => 2 })
            .ThenBy(s => s.Game.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var blocked = states.Where(s => s.Kind == StoreSetup.GameKind.Blocked).OrderBy(s => s.Game.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Detail.Children.Add(Heading("Your games"));
        Detail.Children.Add(status);
        if (states.Count == 0) Detail.Children.Add(Line("No games in the Library."));
        else if (shown.Count == 0) Detail.Children.Add(Line("None of your games can take it (see why below)."));
        foreach (var state in shown) Detail.Children.Add(GameRow(e, state, status));
        if (blocked.Count > 0)
        {
            var list = new StackPanel { Spacing = 4 };
            foreach (var state in blocked) list.Children.Add(GameRow(e, state, status));
            var expander = new Expander
            {
                Header = UiText.Russian ? $"Несовместимые игры ({blocked.Count})" : $"{blocked.Count} game{(blocked.Count == 1 ? "" : "s")} can't take it", Content = list,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(expander, "Games that can't take it");
            Helpers.Sections.Bind(expander, "store.blockedGames");
            Detail.Children.Add(expander);
        }
    }

    /// <summary>Every need with ✓/✗ and the button that fixes it, then "Get everything" (or its Undo).</summary>
    private void NeedsPanel(StoreEntry e, TextBlock status)
    {
        var checks = StoreNeedsService.Checklist(e);
        foreach (var check in checks)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(check.PerGame ? Info(check.Text) : Checkmark(check.Done, check.Text));
            if ((!check.Done || check.PerGame) && check.Action is { } action)
            {
                var fix = new Button { Content = check.ActionLabel, IsEnabled = !_busy, Padding = new Thickness(10, 3, 10, 3) };
                AutomationProperties.SetName(fix, $"{check.ActionLabel}: {check.Text}");
                fix.Click += async (_, _) => await FixAsync(e, action, status);
                Grid.SetColumn(fix, 1);
                row.Children.Add(fix);
            }
            Detail.Children.Add(row);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };
        var plan = StoreNeedsService.PlanFor(e);
        if (plan.Steps.Count > 0)
        {
            var all = new Button { Content = UiText.T("Get everything"), Style = Accent, IsEnabled = !_busy };
            AutomationProperties.SetName(all, $"Get everything for {e.Name}");
            all.Click += async (_, _) => await GetEverythingAsync(e, status);
            buttons.Children.Add(all);
        }
        if (checks.Any(c => !c.Done && !c.Automatic && !c.PerGame))
        {
            var again = new Button { Content = UiText.T("Check again"), IsEnabled = !_busy };
            again.Click += (_, _) => { AppServices.RefreshDriver(); ShowDetail(); };
            buttons.Children.Add(again);
        }
        if (StoreNeedsService.RecordFor(e) is not null)
        {
            var undo = new Button { Content = "Undo Get everything", IsEnabled = !_busy };
            AutomationProperties.SetName(undo, $"Undo Get everything for {e.Name}");
            undo.Click += async (_, _) =>
            {
                if (!await Confirm($"Undo Get everything for {e.Name}?",
                        "Upshift removes what it got for this entry (apps, downloads, the switches it turned on) unless a game or another entry still uses them. " +
                        "Shared runtimes (Visual C++, .NET) stay installed, because other programs use them too.", "Undo")) return;
                var summary = StoreNeedsService.Undo(e);
                Fill();
                await Message($"Undo for {e.Name}", summary);
            };
            buttons.Children.Add(undo);
        }
        if (buttons.Children.Count > 0) Detail.Children.Add(buttons);
    }

    /// <summary>"Get everything": one confirmation listing exactly what will be downloaded and installed, and what's left for you.</summary>
    private async Task GetEverythingAsync(StoreEntry e, TextBlock status)
    {
        var plan = StoreNeedsService.PlanFor(e);
        var text = "Upshift will:\n" + string.Join("\n", plan.Steps.Select((s, i) => $"{i + 1}. {s}")) +
                   (plan.Left.Count == 0 ? "" : "\n\nLeft for you:\n" + string.Join("\n", plan.Left.Select(l => "• " + l))) +
                   (plan.Steps.Any(s => s.Contains("for all of Windows")) ? "\n\nRuntimes are the only things Upshift installs for all of Windows: official ones from a fixed list, checked before they run." : "") +
                   (e.Status != "Stable" ? $"\n\n{e.Name} is {e.Status.ToLowerInvariant()} and from a third party ({e.Author})." : "") +
                   (plan.Steps.Any(s => s.Contains("test builds")) ? $"\n\n{TestBuilds.NoticeText}" : "") +
                   (plan.Steps.Any(s => s.Contains("ANR")) ? $"\n\n{Anr.Notice}" : "") +
                   "\n\nUndo Get everything takes it back.";
        if (!await Confirm($"Get everything for {e.Name}?", text, "Get everything")) return;
        if (e.Status == "Experimental") MarkNoticeShown(e);
        await RunAsync(status, p => StoreNeedsService.GetEverythingAsync(e, p), $"{e.Name}: not everything was got",
            success: e.Type == StoreTypes.App ? $"{e.Name} is ready" : $"{e.Name} is ready to add to a game");
    }

    private static FrameworkElement Info(string text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new FontIcon { Glyph = "\uE946", FontSize = 13, Foreground = Subtle() });
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 290, FontSize = 13 });
        AutomationProperties.SetName(panel, "Per game: " + text);
        return panel;
    }

    private FrameworkElement GameRow(StoreEntry e, StoreSetup.GameState state, TextBlock status)
    {
        var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var texts = new StackPanel();
        texts.Children.Add(new TextBlock { Text = state.Game.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        var line = new TextBlock
        {
            Text = (state.Kind switch { StoreSetup.GameKind.Ready or StoreSetup.GameKind.Added => "✓ ", StoreSetup.GameKind.Blocked => "✗ ", _ => "• " }) + UiText.T(state.Status),
            FontSize = 12, Foreground = Subtle(), TextWrapping = TextWrapping.Wrap
        };
        if (state.Steps.Count > 0) ToolTipService.SetToolTip(line, "Set up will:\n" + string.Join("\n", state.Steps.Select((s, i) => $"{i + 1}. {s}")));
        texts.Children.Add(line);
        row.Children.Add(texts);
        AutomationProperties.SetName(row, $"{state.Game.Name}: {state.Status}");

        Button? button = state.Kind switch
        {
            StoreSetup.GameKind.Ready => new Button { Content = UiText.T(e.Type == StoreTypes.AuthorSetup ? "Run setup" : "Add"), Style = Accent },
            StoreSetup.GameKind.SetUp => new Button { Content = UiText.T("Set up"), Style = Accent },
            StoreSetup.GameKind.Added => new Button { Content = UiText.T(StoreSetup.RecordFor(state.Game, e) is null ? "Remove" : "Undo set-up") },
            _ => null
        };
        if (button is null) return row;
        button.IsEnabled = !_busy;
        button.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(button, $"{button.Content} {state.Game.Name}");
        button.Click += async (_, _) =>
        {
            switch (state.Kind)
            {
                case StoreSetup.GameKind.Ready: await AddAsync(e, state.Game, status); break;
                case StoreSetup.GameKind.SetUp: await SetUpAsync(e, state, status); break;
                case StoreSetup.GameKind.Added:
                    await RunAsync(status, async p =>
                    {
                        var r = await StoreSetup.UndoAsync(e, state.Game, p);
                        return r.Success ? null : r.Message;
                    }, $"{e.Name} wasn't removed");
                    break;
            }
        };
        Grid.SetColumn(button, 1);
        row.Children.Add(button);
        return row;
    }

    private static FrameworkElement Checkmark(bool done, string text)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new FontIcon { Glyph = done ? "" : "", FontSize = 13, Foreground = done ? Ui.Brush("#1F8A4C") : Ui.Brush("#B3261E") });
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 290, FontSize = 13 });
        AutomationProperties.SetName(panel, (done ? "Done: " : "Missing: ") + text);
        return panel;
    }

    /// <summary>A checklist button: turn on ANR, allow test builds, download OptiScaler or the entry, choose the user's file.</summary>
    private async Task FixAsync(StoreEntry e, string action, TextBlock status)
    {
        var settings = AppServices.Settings.Current;
        switch (action)
        {
            case "anr-on":
                if (!settings.AnrNoticeShown && !await Confirm("ANR frame generation (beta)", Anr.Notice, "Turn on")) return;
                settings.AnrEnabled = true;
                settings.AnrNoticeShown = true;
                SaveSettings(settings);
                AppServices.RaiseEffectiveGpuChanged();
                break;
            case "testbuilds-on":
                if (!settings.TestBuildsNoticeShown && !await Confirm("OptiScaler test builds", TestBuilds.NoticeText, "Allow")) return;
                settings.OptiScalerTestBuilds = true;
                settings.TestBuildsNoticeShown = true;
                SaveSettings(settings);
                AppServices.RaiseEffectiveGpuChanged();
                AppServices.Updates.NotifyChanged();
                await RunAsync(status, async p => { p.Report("Looking for the newest test build…"); await TestBuilds.CheckAsync(); return null; });
                return;
            case "optiscaler-download":
                await RunAsync(status, async p =>
                {
                    await AppServices.Components.EnsureAsync(AppServices.OptiScaler, AppServices.OptiScaler.PinnedVersion!, p, CancellationToken.None);
                    AppServices.Updates.NotifyChanged();
                    return null;
                });
                return;
            case "download" when e.Type == StoreTypes.App:
                await GetAppAsync(e);
                return;
            case "download":
                if (e.Status == "Experimental" && !await NoticeOnceAsync(e)) return;
                await RunAsync(status, async p => { await StoreService.DownloadAsync(e, p); return null; }, $"{e.Name} wasn't downloaded");
                return;
            case { } a when a.StartsWith("get-app:") && StoreService.Store.Find(a[8..]) is { } depApp:
                await RunAsync(status, p => StoreService.GetAppAsync(depApp, p), $"{depApp.Name} wasn't added");
                return;
            case { } a when a.StartsWith("download:") && StoreService.Store.Find(a[9..]) is { } dep:
                await RunAsync(status, async p => { await StoreService.DownloadAsync(dep, p); return null; }, $"{dep.Name} wasn't downloaded");
                return;
            case { } a when a.StartsWith("open:") && StoreService.Store.Find(a[5..]) is { } other:
                _selected = other;
                FitsSwitch.IsOn = false;
                Fill();
                return;
            case { } a when a.StartsWith("runtime:") && Runtimes.Find(a[8..]) is { } runtime:
                if (!await Confirm($"Install {runtime.Name}?",
                        $"Upshift downloads {runtime.Name} ({runtime.Size}) from {runtime.Vendor}'s own address, checks its signature" +
                        (runtime.Id.StartsWith("dotnet") ? " and Microsoft's published hash" : "") +
                        ", and installs it for all of Windows. Windows asks for permission. Runtimes from this fixed list are the only things Upshift installs outside a game or its own folder; " +
                        "Undo leaves it installed, because other programs use it too.", "Install")) return;
                await RunAsync(status, p => StoreNeedsService.InstallRuntimeAsync(runtime.Id, p), $"{runtime.Name} wasn't installed");
                return;
            case { } a when a.StartsWith("runtime-page:") && Runtimes.Find(a[13..]) is { } page:
                await Windows.System.Launcher.LaunchUriAsync(new Uri(page.Page));
                return;
            case { } a when a.StartsWith("driver:"):
                await Windows.System.Launcher.LaunchUriAsync(new Uri(StoreNeedsService.DriverPage(a[7..])));
                return;
            case { } a when a.StartsWith("sdk:") && Sdks.Find(a[4..]) is { } sdk:
                await Windows.System.Launcher.LaunchUriAsync(new Uri(sdk.Page));
                await Message(sdk.Name, $"Install {sdk.Name} from AMD's page, then press Check again. Upshift never installs SDKs.");
                return;
            default:
                if (action.StartsWith("user-file:") && StoreService.UserFileSteps(e).FirstOrDefault(s => s.FileName == action["user-file:".Length..]) is { } step)
                {
                    var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
                    picker.FileTypeFilter.Add(Path.GetExtension(step.FileName!) is { Length: > 0 } ext ? ext : "*");
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainAppWindow));
                    if (await picker.PickSingleFileAsync() is not { } picked) return;
                    if (StoreService.SetUserFile(e, step, picked.Path) is { } why) await Message($"That {step.FileName} wasn't accepted", why);
                }
                break;
        }
        ShowDetail();
    }

    private static void SaveSettings(Core.Services.AppSettings settings)
    {
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private async Task SetUpAsync(StoreEntry e, StoreSetup.GameState state, TextBlock status)
    {
        var pc = StoreSetup.PcSteps(e);
        var steps = pc.Concat(state.Steps).ToList();
        var text = $"Upshift will do this for {state.Game.Name}:\n\n" + string.Join("\n", steps.Select((s, i) => $"{i + 1}. {s}")) +
                   (StoreNeedsService.PlanFor(e).Left is { Count: > 0 } left ? "\n\nLeft for you:\n" + string.Join("\n", left.Select(l => "• " + l)) : "") +
                   "\n\nUndo set-up (in this list afterwards) reverses all of it." +
                   (e.Status != "Stable" ? $"\n\n{e.Name} is {e.Status.ToLowerInvariant()} and from a third party ({e.Author}). It may crash games." : "") +
                   (pc.Any(s => s.Contains("test builds")) ? $"\n\n{TestBuilds.NoticeText}" : "") +
                   (pc.Any(s => s.Contains("ANR")) ? $"\n\n{Anr.Notice}" : "");
        if (!await Confirm($"Set up {e.Name} in {state.Game.Name}?", text, "Set up")) return;
        if (e.Status == "Experimental") MarkNoticeShown(e);
        await RunAsync(status, async p =>
        {
            var r = await StoreSetup.SetUpAsync(e, state.Game, p);
            return r.Success ? null : r.Message;
        }, $"{e.Name} wasn't set up", success: $"{e.Name} is set up in {state.Game.Name}");
    }

    private async Task AddAsync(StoreEntry e, GameInfo game, TextBlock status)
    {
        // An author's setup: exactly what runs, every time. Experimental entries: their notes once.
        if (e.Type == StoreTypes.AuthorSetup)
        {
            if (!await Confirm($"Run {e.Name}'s setup?",
                    $"Upshift will download {e.Name}'s setup from {e.Repo} (checked against GitHub's checksum) and run the author's own program, without administrator rights, in {game.Name}'s folder. " +
                    "It snapshots the game folder and Upshift's folder for it before and after, so Remove can undo every change. If the setup changes anything outside those two folders " +
                    "(the registry, Windows, Program Files…), Upshift undoes what it did and won't run it again on this PC. Changes to things that already existed outside can't be seen.\n\n" +
                    $"What runs: {e.Setup!.Run} {string.Join(" ", e.Setup.Args)}", "Run setup")) return;
        }
        else if (e.Status == "Experimental" && !await NoticeOnceAsync(e)) return;
        string? file = null;
        if (e.Type == StoreTypes.UserSupplied)
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            picker.FileTypeFilter.Add(Path.GetExtension(e.UserFile!.FileName) is { Length: > 0 } ext ? ext : "*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainAppWindow));
            if (await picker.PickSingleFileAsync() is not { } picked) return;
            file = picked.Path;
        }
        await RunAsync(status, async p =>
        {
            var result = await StoreService.AddAsync(e, game, p, userFile: file);
            return result.Success ? null : result.Message;
        }, $"{e.Name} wasn't added", success: $"{e.Name} added to {game.Name}");
    }

    private async Task<bool> NoticeOnceAsync(StoreEntry e)
    {
        if (AppServices.Settings.Current.StoreNoticesShown.Contains(e.Id)) return true;
        if (!await Confirm(e.Name, $"{e.Name} is experimental and from a third party ({e.Author}). It may crash games. {e.Notes}", "Continue")) return false;
        MarkNoticeShown(e);
        return true;
    }

    private static void MarkNoticeShown(StoreEntry e)
    {
        var settings = AppServices.Settings.Current;
        if (!settings.StoreNoticesShown.Contains(e.Id)) settings.StoreNoticesShown.Add(e.Id);
        SaveSettings(settings);
    }

    /// <summary>Runs one change with its progress in the status line, everything else off meanwhile; a failure is shown in a dialog.</summary>
    private async Task RunAsync(TextBlock status, Func<IProgress<string>, Task<string?>> work, string failTitle = "That didn't work", string? success = null)
    {
        if (_busy) return;
        _busy = true;
        foreach (var button in Descendants(Detail).OfType<Button>()) button.IsEnabled = false;
        var progress = new Progress<string>(s => { _status = s; status.Text = s; });
        string? problem;
        try { problem = await work(progress); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { problem = ScreenText.Clean(ex.Message); }
        finally { _busy = false; _status = ""; }
        Fill();
        if (problem is not null) await Message(failTitle, ScreenText.Clean(problem));
        else if (success is not null) await Message(success, "Done. Undo set-up or Remove in the list puts the game back.");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    private async Task<bool> Confirm(string title, string text, string yes) =>
        await new ContentDialog
        {
            XamlRoot = XamlRoot, Title = title, PrimaryButtonText = yes, CloseButtonText = UiText.T("Cancel"), DefaultButton = ContentDialogButton.Primary,
            Content = new ScrollViewer { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }, MaxHeight = 420 }
        }.ShowAsync() == ContentDialogResult.Primary;

    private async Task Message(string title, string text) =>
        await new ContentDialog
        {
            XamlRoot = XamlRoot, Title = title, CloseButtonText = "OK",
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }
        }.ShowAsync();
}
