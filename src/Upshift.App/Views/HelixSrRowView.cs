using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Upshift.App.Services;
using Upshift.Core.Install;
using Upshift.Core.Services;

namespace Upshift.App.Views;

/// <summary>
/// HelixSR's panel (Store > HelixSR), experimental. It lists this card's HelixSR modes with their levels (the Store's HelixSR
/// entry, HelixSR's own GPU table); cards it doesn't list get the reason (RTX cards don't need it). "Set up" shows a notice
/// first (what HelixSR is, everything the setup downloads and runs, time and disk space, Smart App Control, and Preset K as
/// an option), then starts the setup in HelixSrSetupSession, which runs independently of any page. "Remove HelixSR" switches
/// the games that use it back first (HelixSR 3's games to Upshift's OptiScaler, 1.4.3's to their previous upscaler), then
/// deletes the shared files and offers to delete the setup's tools. Drawing and every button are guarded.
/// </summary>
public sealed class HelixSrRowView : UserControl
{
    private readonly StackPanel _body = new() { Spacing = 6 };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private TextBlock? _progressText;

    /// <summary>The last Remove's message (kept for the session).</summary>
    private static string? _removeMessage;
    private static bool _removeFailed;

    public HelixSrRowView()
    {
        Content = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 12, 16, 12),
            Background = Res("CardSurfaceBrush"), BorderBrush = Res("HairlineBrush"), BorderThickness = new Thickness(1),
            Child = _body
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, "HelixSR");
        _clock.Tick += (_, _) => UpdateProgressText();
        Loaded += (_, _) =>
        {
            HelixSrSetupSession.Changed += OnChanged;
            AppServices.EffectiveGpuChanged += OnGpuChanged;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            HelixSrSetupSession.Changed -= OnChanged;
            AppServices.EffectiveGpuChanged -= OnGpuChanged;
            _clock.Stop();
        };
        Refresh();
    }

    private void OnChanged() => Refresh();
    private void OnGpuChanged() => DispatcherQueue?.TryEnqueue(Refresh);

    public void Refresh()
    {
        try { RefreshCore(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _body.Children.Clear();
            _body.Children.Add(new TextBlock { Text = "HelixSR: not set up", FontWeight = FontWeights.SemiBold });
            _body.Children.Add(Line($"Upshift couldn't show HelixSR's state: {Helpers.ScreenText.Clean(ex.Message)}"));
        }
    }

    private void RefreshCore()
    {
        _body.Children.Clear();
        _progressText = null;
        var release = HelixSrGames.Release3;
        var modes = HelixSrGames.Modes;
        var installed = HelixSr3.Installed(AppServices.DataDir);
        var legacy = HelixSrGames.Installed;
        var running = HelixSrSetupSession.Running;
        var newer = installed is not null && release is not null && installed.Version != release.Version;

        // ---- state and the main button ----
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        head.Children.Add(new TextBlock
        {
            Text = running ? "Setting up…" : installed is null ? "Not set up" : $"Set up: HelixSR {installed.Version}" + (installed.PresetK ? " with Preset K" : ""),
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
        });
        var button = new Button { MinWidth = 140 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "HelixSR action");
        if (running)
        {
            button.Content = "Cancel";
            button.Click += (_, _) => HelixSrSetupSession.Cancel();
        }
        else if (installed is null || newer || (modes.Any(m => m.Id == HelixSr3.PresetK) && !installed.PresetK))
        {
            button.Content = installed is null ? "Set up" : newer ? $"Set up {release!.Version}" : "Set up again with Preset K";
            button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            button.IsEnabled = modes.Count > 0 && release is not null;
            button.Click += async (_, _) => await Guarded(SetUpAsync);
        }
        else button.Visibility = Visibility.Collapsed;
        head.Children.Add(button);
        if ((installed is not null || legacy is not null || HelixSrGames.State.Status != HelixSrStatus.NotSetUp) && !running)
        {
            var remove = new Button { Content = "Remove HelixSR" };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, "Remove HelixSR");
            remove.Click += async (_, _) => await Guarded(RemoveAsync);
            head.Children.Add(remove);
        }
        _body.Children.Add(head);

        // ---- this card's modes ----
        if (modes.Count > 0)
        {
            _body.Children.Add(new TextBlock { Text = $"On your {AppServices.EffectiveGpu?.Name}", FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
            foreach (var mode in modes)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new TextBlock { Text = mode.Label, FontSize = 13, Width = 120, VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(LevelBadge(mode.Level));
                row.Children.Add(new TextBlock { Text = HelixSr3.What(mode.Id), FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420 });
                _body.Children.Add(row);
            }
            if (modes[0].Note is { } note) _body.Children.Add(Subtle(note));
            _body.Children.Add(Subtle("Levels are from HelixSR's own GPU table: tested only on its author's AMD BC-250; \"Expected\" means a tuned path nobody has run on this card yet."));
            _body.Children.Add(Subtle("Pick a mode on a game's Upscaling tab. HelixSR and FSR 4 use the same slot, so only one of them is on in a game."));
        }
        else if (HelixSrGames.WhyNot is { } why) _body.Children.Add(Line(why, strong: true));

        // ---- the running setup ----
        if (running)
        {
            _progressText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            UpdateProgressText();
            _body.Children.Add(_progressText);
            _body.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1, Value = HelixSrSetupSession.Fraction, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left });
            _body.Children.Add(Subtle("You can use the rest of Upshift meanwhile; the setup keeps running and this panel follows it."));
            _clock.Start();
        }
        else _clock.Stop();

        // ---- the last result ----
        if (!running && HelixSrSetupSession.LastResult is { } last)
        {
            var took = HelixSrSetupSession.LastDuration is { } d ? $" It took {d:h\\:mm\\:ss}." : "";
            if (last.Success) _body.Children.Add(Line($"{last.Message}{took} Pick a HelixSR mode on a game's Upscaling tab."));
            else
            {
                var sac = SmartAppControl.Read();
                _body.Children.Add(Line(last.Message + took + " Nothing was kept, and no game was changed."
                    + (last.MaybeBlocked && sac is SmartAppControlState.On or SmartAppControlState.Evaluation
                        ? " Smart App Control is on and may have blocked HelixSR's unsigned helper program. Upshift doesn't work around that." : ""), strong: true));
                if (last.Output is { Length: > 0 } output)
                    _body.Children.Add(new Expander
                    {
                        Header = "What HelixSR's setup printed", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Content = new TextBlock { Text = output, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"), FontSize = 11, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }
                    });
            }
        }
        if (!running && _removeMessage is { } removed) _body.Children.Add(Line(removed, strong: _removeFailed));
        if (newer) _body.Children.Add(Line($"Upshift has checked HelixSR {release!.Version}. Set it up again to use it; games keep their HelixSR {installed!.Version} until you pick a mode again."));
        if (AppServices.PretendGpu is { } pretend && modes.Count > 0)
            _body.Children.Add(Line($"Preview for {pretend.Name}: nothing is set up while a pretend card is set (Settings > Developer options)."));

        // ---- games ----
        if (!running)
        {
            var scaler = HelixSrGames.ScalerGames();
            if (installed is not null)
                _body.Children.Add(Subtle(scaler.Count == 0 ? "No game uses HelixSR yet." : $"Used by {string.Join(", ", scaler.Select(g => g.Name))}."));
            var old = HelixSrGames.GamesUsingIt();
            if (old.Count > 0)
                _body.Children.Add(Subtle($"Still on HelixSR {legacy?.Version ?? "1.4.3"}: {string.Join(", ", old.Select(g => g.Name))}. They keep working; pick a HelixSR mode on their Upscaling tab to move them."));
        }
        if (release is not null && Uri.TryCreate(release.PageUrl, UriKind.Absolute, out var page))
            _body.Children.Add(new HyperlinkButton { Content = "HelixSR on GitHub", NavigateUri = page, Padding = new Thickness(0), FontSize = 12 });
    }

    private void UpdateProgressText()
    {
        if (_progressText is null) return;
        if (!HelixSrSetupSession.Running) { _clock.Stop(); return; }
        var elapsed = HelixSrSetupSession.StartedUtc is { } s ? DateTime.UtcNow - s : TimeSpan.Zero;
        _progressText.Text = $"{HelixSrSetupSession.Step}… {elapsed:h\\:mm\\:ss} so far";
    }

    // ---------------- set up ----------------

    private async Task SetUpAsync()
    {
        var release = HelixSrGames.Release3;
        if (release is null || HelixSrSetupSession.Running || XamlRoot is null) return;
        if (AppServices.PretendGpu is not null)
        {
            await Dialog("Nothing was set up", "A pretend graphics card is set in Settings > Developer options, so HelixSR isn't set up. Turn it off first.");
            return;
        }
        var presetK = await NoticeAsync(release);
        if (presetK is null) return;
        _removeMessage = null;
        HelixSrSetupSession.Start(release, presetK.Value);
    }

    /// <summary>The notice the user must accept before the setup runs. Returns whether to build Preset K, or null when cancelled.</summary>
    private async Task<bool?> NoticeAsync(Core.Catalog.HelixSr3Release release)
    {
        var panel = new StackPanel { Spacing = 10, MaxWidth = 560 };
        var sac = SmartAppControl.Read();
        if (sac is SmartAppControlState.On or SmartAppControlState.Evaluation)
            panel.Children.Add(new InfoBar
            {
                IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning,
                Title = sac == SmartAppControlState.On ? "Smart App Control is on" : "Smart App Control is in evaluation mode",
                Message = "Windows may block HelixSR's setup or its DLLs in games, because HelixSR's own files aren't signed. If that happens, Upshift says so and stops; it never works around Smart App Control."
            });
        panel.Children.Add(Para("HelixSR is experimental: an unofficial project, not affiliated with or endorsed by NVIDIA or AMD, tested by its author only on an AMD BC-250. " +
                                "It runs NVIDIA's DLSS and AMD's FSR 4 networks as ordinary shaders, on cards without the hardware for them."));
        panel.Children.Add(Para("Its source code isn't published, so neither you nor Upshift can verify that it's safe. Upshift downloads only the HelixSR release it has checked " +
                                "and runs only its build step (setup\\helixsr_setup.py), which it has read. It doesn't run HelixSR's games step, so the setup changes no game."));
        panel.Children.Add(new TextBlock { Text = "What it downloads", FontWeight = FontWeights.SemiBold });
        var list = new StackPanel { Spacing = 4 };
        foreach (var d in release.SetupDownloads) list.Children.Add(Bullet($"{d.Name}, from {d.From}."));
        panel.Children.Add(list);
        var license = new RichTextBlock { FontSize = 13 };
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = "NVIDIA's DLSS file is NVIDIA's, under NVIDIA's licence: " });
        if (Uri.TryCreate(release.DlssLicenseUrl, UriKind.Absolute, out var licenseUri))
        {
            var link = new Hyperlink { NavigateUri = licenseUri };
            link.Inlines.Add(new Run { Text = "read the licence" });
            p.Inlines.Add(link);
        }
        p.Inlines.Add(new Run { Text = ". The setup uses it once to build HelixSR's network into HelixSR\\helixsr.dll on this PC, then deletes it. The result holds NVIDIA's network: it stays on this PC and is never put in a problem report." });
        license.Blocks.Add(p);
        panel.Children.Add(license);
        panel.Children.Add(Para($"It takes about {release.SetupMinutes} minutes. Disk space: about {release.FilesMb} MB in Upshift's data folder and about {release.ToolsMb} MB of tools " +
                                $"(Python, numpy, the shader compiler, the build cache) in {HelixSr.ToolsDir}, the folder HelixSR's setup uses. No administrator rights."));
        var k = new CheckBox
        {
            Content = $"Also build Preset K (about {release.PresetKMinutes} more minutes; sharper, about 2.5× the cost of HLX DLSS)",
            IsChecked = HelixSrGames.Modes.Any(m => m.Id == HelixSr3.PresetK) && HelixSr3.Installed(AppServices.DataDir) is { PresetK: false },
            Visibility = HelixSrGames.Modes.Any(m => m.Id == HelixSr3.PresetK) ? Visibility.Visible : Visibility.Collapsed
        };
        panel.Children.Add(k);
        if (Uri.TryCreate(release.PageUrl, UriKind.Absolute, out var pageUri))
            panel.Children.Add(new HyperlinkButton { Content = "HelixSR on GitHub", NavigateUri = pageUri, Padding = new Thickness(0) });
        var dialog = new ContentDialog
        {
            Title = $"Set up HelixSR {release.Version} (experimental)?",
            Content = new ScrollViewer { Content = panel, MaxHeight = 520 },
            PrimaryButtonText = "Accept and set up", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? k.IsChecked == true : null;
    }

    // ---------------- remove ----------------

    private async Task RemoveAsync()
    {
        if (XamlRoot is null || HelixSrSetupSession.Running) return;
        var scaler = HelixSrGames.ScalerGames();
        var old = HelixSrGames.GamesUsingIt();
        var games = scaler.Concat(old).Select(g => g.Name).Distinct().ToList();
        var tools = new CheckBox { Content = $"Also delete the setup's tools in {HelixSr.ToolsDir} (Python, numpy, the shader compiler and its build cache)", IsChecked = false };
        var panel = new StackPanel { Spacing = 10, MaxWidth = 520 };
        panel.Children.Add(Para(games.Count == 0
            ? "This deletes HelixSR's files in Upshift's data folder."
            : $"{string.Join(", ", games)} {(games.Count == 1 ? "uses" : "use")} HelixSR. Each goes back first (to Upshift's OptiScaler, or the upscaler it had before HelixSR 1.4.3); then HelixSR's files are deleted."));
        if (Directory.Exists(HelixSr.ToolsDir)) panel.Children.Add(tools);
        var dialog = new ContentDialog
        {
            Title = "Remove HelixSR?", Content = panel, PrimaryButtonText = "Remove", CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var messages = new List<string>();
        foreach (var game in scaler)
        {
            var result = await GameUpdates.SwitchBackAsync(game, null);
            messages.Add(result.Success ? $"{game.Name} is back on Upshift's OptiScaler." : $"{game.Name}: {Helpers.ScreenText.Clean(result.Message)}");
        }
        foreach (var game in old) messages.Add(await HelixSrGames.SwitchBackAsync(game, "HelixSR was removed"));
        if (HelixSrGames.ScalerGames().Concat(HelixSrGames.GamesUsingIt()).Select(g => g.Name).Distinct().ToList() is { Count: > 0 } still)
        {
            _removeFailed = true;
            _removeMessage = $"HelixSR wasn't removed: {string.Join(", ", still)} couldn't be switched back. " + string.Join(" ", messages);
            HelixSrGames.RaiseNotices(messages);
            Refresh();
            return;
        }
        var problems = HelixSr3Setup.Remove(AppServices.DataDir);
        problems.AddRange(HelixSrSetup.Remove(AppServices.DataDir, tools.IsChecked == true));
        HelixSrGames.ClearPaused();
        _removeFailed = problems.Count > 0;
        _removeMessage = problems.Count == 0
            ? "HelixSR was removed." + (tools.IsChecked == true ? " Its setup's tools were deleted too." : "")
            : $"Part of HelixSR couldn't be removed (close any game that uses it, then try again): {string.Join("; ", problems)}";
        HelixSrGames.RaiseNotices(messages);
        AppServices.RaiseEffectiveGpuChanged();
        Refresh();
    }

    // ---------------- helpers ----------------

    private async Task Guarded(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _removeFailed = true;
            _removeMessage = $"Something went wrong: {Helpers.ScreenText.Clean(ex.Message)} No game was changed by it.";
            Refresh();
        }
    }

    private async Task Dialog(string title, string text)
    {
        if (XamlRoot is null) return;
        await new ContentDialog { Title = title, Content = Para(text), CloseButtonText = "OK", XamlRoot = XamlRoot }.ShowAsync();
    }

    /// <summary>A mode's level: "Expected" plain, the rest outlined.</summary>
    public static Border LevelBadge(string level) => new()
    {
        CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 2), VerticalAlignment = VerticalAlignment.Center,
        BorderBrush = Res("UpshiftAccentBrush"), BorderThickness = new Thickness(1),
        Child = new TextBlock { Text = level, FontSize = 11, Foreground = Res("UpshiftAccentBrush") }
    };

    private static TextBlock Para(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private static TextBlock Bullet(string text) => new() { Text = "•  " + text, TextWrapping = TextWrapping.Wrap, FontSize = 13 };

    private static TextBlock Line(string text, bool strong = false) => new()
    {
        Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal
    };

    private static TextBlock Subtle(string text) => Helpers.Hints.Note(text);
    private static Microsoft.UI.Xaml.Media.Brush Res(string key) => (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[key];
}
