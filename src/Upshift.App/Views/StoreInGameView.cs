using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Upshift.App.Services;
using Upshift.Core.Install;
using Upshift.Core.Store;

namespace Upshift.App.Views;

/// <summary>
/// "From the Upscaler Store" on the game's Upscaling tab: each add-on in this game with its version and date, "Remove" (the
/// game exactly as before), "Go back to the previous version" and "Use the newest" for recipes that follow the author's newest
/// release, and "Browse the Store". Hidden when the game has none.
/// </summary>
public sealed class StoreInGameView : CardPart
{
    /// <summary>Opens a tab of the game page (set by the Library page).</summary>
    public static Action<string>? ShowGameTab { get; set; }

    public StoreInGameView()
    {
        // "Did it work?" is read again when the page shows and when Upshift comes back to the front (after the game ran).
        void Activated() => DispatcherQueue?.TryEnqueue(Rebuild);
        Loaded += (_, _) => { AppServices.WindowActivated += Activated; Rebuild(); };
        Unloaded += (_, _) => AppServices.WindowActivated -= Activated;
    }

    protected override void Build()
    {
        var card = Card;
        var added = card is null ? Array.Empty<StoreInstalled>() : StoreService.InGame(card.Info);
        if (card is null || added.Count == 0) { Content = null; Visibility = Visibility.Collapsed; return; }
        Visibility = Visibility.Visible;
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(Text("From the Upscaler Store", 16, bold: true));
        foreach (var installed in added)
        {
            var entry = StoreService.Store.Find(installed.EntryId) ?? installed.Entry;
            var row = new StackPanel { Spacing = 4 };
            var date = installed.Released is { } r ? $" · released {r.LocalDateTime:d MMM yyyy}" : "";
            row.Children.Add(Text($"{installed.Name} {installed.Version}{date}" + (StoreService.IsHeld(card.Info, installed.EntryId) ? " · kept on this version" : ""), bold: true));
            if (installed.Message is { Length: > 0 } message) row.Children.Add(Text(message, subtle: true));
            if (installed.Proxy is { } proxy) row.Children.Add(Text($"Loads as {proxy}.", subtle: true));
            if (AddonSettingsList.For(installed.EntryId) is { } addonSettings && card.Info.TargetDir is { } addonDir)
                row.Children.Add(AddonSettingsPanel(installed.EntryId, addonSettings, addonDir));
            // "Did it work?": its log after the game ran, a known error in plain words, or that it's running.
            if (entry?.Verify is not null && card.Info.TargetDir is { } dir)
            {
                var check = StoreVerify.Check(entry, dir, installed.AddedUtc);
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                line.Children.Add(new FontIcon
                {
                    FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
                    Glyph = check.Kind switch { VerifyKind.Running => "\uE73E", VerifyKind.Error => "\uE783", _ => "\uE946" },
                    Foreground = check.Kind switch
                    {
                        VerifyKind.Running => Helpers.Ui.Brush("#1F8A4C"), VerifyKind.Error => Helpers.Ui.Brush("#B3261E"),
                        _ => (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SubtleTextBrush"]
                    }
                });
                line.Children.Add(Text(check.Message, subtle: check.Kind is VerifyKind.NotRunYet));
                AutomationProperties.SetName(line, check.Message);
                row.Children.Add(line);
                if (check.Kind is VerifyKind.Error or VerifyKind.NoSign)
                {
                    var report = new Button { Content = "Report a problem" };
                    AutomationProperties.SetName(report, $"Report a problem with {installed.Name}");
                    report.Click += async (_, _) => { if (XamlRoot is not null) await ReportDialog.ShowAsync(XamlRoot, card); };
                    row.Children.Add(report);
                }
            }
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var pretend = AppServices.PretendGpu is not null;
            if (entry is not null && StoreService.PreviousOf(entry, installed.Version) is { } previous)
                buttons.Children.Add(Act("Go back to the previous version", $"{installed.Name} {previous.Version}, kept in Upshift's folder", !pretend,
                    () => StoreService.GoBackAsync(entry, card.Info, null)));
            if (entry is not null && (StoreService.IsHeld(card.Info, installed.EntryId)
                                      || (StoreService.NewestKnown(installed.EntryId) is { } n && n.Tag != installed.Version)))
                buttons.Children.Add(Act("Use the newest", null, !pretend, () => StoreService.UseNewestAsync(entry, card.Info, null)));
            buttons.Children.Add(Act("Remove", "Takes it out: the game is exactly as before it was added", !pretend,
                () => StoreService.RemoveAsync(card.Info, installed.EntryId, null), $"Remove {installed.Name}"));
            row.Children.Add(buttons);
            if (entry is not null && Uri.TryCreate(entry.Repo + "/issues", UriKind.Absolute, out var issues))
                row.Children.Add(new HyperlinkButton { Content = $"Problems with {installed.Name}? Its issues page", NavigateUri = issues, Padding = new Thickness(0) });
            body.Children.Add(row);
        }
        var browse = new HyperlinkButton { Content = "Browse the Upscaler Store", Padding = new Thickness(0) };
        browse.Click += (_, _) => (App.MainAppWindow as MainWindow)?.ShowPage("store");
        body.Children.Add(browse);
        Content = body;
    }

    /// <summary>
    /// An add-on's own settings (dlssg_for_sm86's dlssg_sm86.ini, OtterRR's OtterRR.ini), next to the game's exe; keys and values
    /// from the file each project ships (Core/Store/Sm86.cs). A value set by hand is shown as it is.
    /// </summary>
    private FrameworkElement AddonSettingsPanel(string entryId, AddonSettings settings, string dir)
    {
        var panel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
        var path = Path.Combine(dir, settings.IniName);
        if (!File.Exists(path)) { panel.Children.Add(Text($"{settings.IniName} isn't in the game folder.", subtle: true)); return panel; }
        IniFile ini;
        try { ini = IniFile.Load(path); }
        catch (IOException ex) { panel.Children.Add(Text(Helpers.ScreenText.Clean(ex.Message), subtle: true)); return panel; }
        foreach (var setting in settings.Settings)
        {
            var box = new ComboBox { Header = setting.Label, MinWidth = 260 };
            AutomationProperties.SetName(box, setting.Label);
            foreach (var (value, label) in setting.Options) box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
            var current = ini.Get(setting.Section, setting.Key)?.Trim() ?? setting.Default;
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, current, StringComparison.OrdinalIgnoreCase));
            if (box.SelectedItem is null)
            {
                box.Items.Add(new ComboBoxItem { Content = $"{current} (set by hand)", Tag = current });
                box.SelectedIndex = box.Items.Count - 1;
            }
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is not ComboBoxItem { Tag: string value } || AppServices.PretendGpu is not null) return;
                try
                {
                    var fresh = IniFile.Load(path);
                    fresh.Set(setting.Section, setting.Key, value);
                    fresh.Save(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _ = ShowErrorAsync(Helpers.ScreenText.Clean(ex.Message)); }
            };
            panel.Children.Add(box);
        }
        panel.Children.Add(Text(settings.Note, subtle: true));
        if (entryId == StoreCatalog.NvidiaBundleEntry)
        {
            var measure = new HyperlinkButton { Content = "Compare with FSR or XeSS frame generation: Measure", Padding = new Thickness(0) };
            measure.Click += (_, _) => ShowGameTab?.Invoke("performance");
            panel.Children.Add(measure);
        }
        return panel;
    }

    private async Task ShowErrorAsync(string message)
    {
        if (XamlRoot is null) return;
        await new ContentDialog { XamlRoot = XamlRoot, Title = "The setting wasn't saved", CloseButtonText = "OK", Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap } }.ShowAsync();
    }

    private Button Act(string label, string? tip, bool enabled, Func<Task<InstallResult>> work, string? name = null)
    {
        var button = new Button { Content = label, IsEnabled = enabled };
        if (tip is not null) ToolTipService.SetToolTip(button, tip);
        AutomationProperties.SetName(button, name ?? label);
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            var result = await work();
            if (!result.Success && XamlRoot is not null)
                await new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = "Nothing was changed", CloseButtonText = "OK",
                    Content = new TextBlock { Text = Helpers.ScreenText.Clean(result.Message), TextWrapping = TextWrapping.Wrap }
                }.ShowAsync();
            Rebuild();
        };
        return button;
    }
}
