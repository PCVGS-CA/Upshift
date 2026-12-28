using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Upshift.App.ViewModels;
using Upshift.Core.Detection;
using Upshift.Core.Install;
using Upshift.Core.Models;

namespace Upshift.App.Views;

/// <summary>A code-built part of the game page that rebuilds whenever the page shows another game.</summary>
public abstract class CardPart : UserControl
{
    public static readonly DependencyProperty CardProperty = DependencyProperty.Register(
        nameof(Card), typeof(GameCardViewModel), typeof(CardPart), new PropertyMetadata(null, (d, _) => ((CardPart)d).SafeBuild()));

    public GameCardViewModel? Card
    {
        get => (GameCardViewModel?)GetValue(CardProperty);
        set => SetValue(CardProperty, value);
    }

    public void Rebuild() => SafeBuild();

    private void SafeBuild()
    {
        try { Build(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Services.CrashLog.Write(ex, GetType().Name);
            Content = null;
            Visibility = Visibility.Collapsed;
        }
    }

    protected abstract void Build();

    protected static TextBlock Text(string text, double size = 14, bool bold = false, bool subtle = false)
    {
        // Subtle notes follow the one-short-line rule (longer text goes into a tooltip).
        if (subtle) return Helpers.Hints.Note(text, size);
        var block = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
        if (subtle) block.Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SubtleTextBrush"];
        return block;
    }
}

/// <summary>
/// The Overview's game-specific notices: Capcom RE Engine games without REFramework (or "REFramework found"), and
/// Battle.net games. Upshift never downloads or installs REFramework; it only says where to get it and checks again.
/// </summary>
public sealed class GameNoticesView : CardPart
{
    /// <summary>The Battle.net warning (Overview, and before installing OptiScaler).</summary>
    public const string BattleNetText = "Most Battle.net games are played online. Online games can ban players for changed game files, so check that this game " +
                                        "allows mods before installing OptiScaler. Upshift's anti-cheat check can't see every online game's protection.";

    /// <summary>"Remove OptiScaler" in the REFramework notice: the page's own uninstall, which explains itself.</summary>
    public Func<Task>? RemoveOptiScaler { get; set; }

    protected override void Build()
    {
        var card = Card;
        var panel = new StackPanel { Spacing = 8 };
        if (card is not null)
        {
            if (ReEngineGames.Notice(card.Info, AppServices.Catalog.ReEngine) is { } re)
                panel.Children.Add(re.Found ? Found() : ReFrameworkNotice(card, re.Warning));
            // The catalog's advice for this game on this card, once OptiScaler is in (from testing on that vendor's cards).
            if (card.IsInstalledByUs && GameNotes.For(card.Info, AppServices.EffectiveGpu?.Vendor, AppServices.Catalog.GameNotes)?.After is { } after)
                panel.Children.Add(new InfoBar
                {
                    IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational,
                    Title = $"For this game on {GameNotes.VendorName(AppServices.EffectiveGpu?.Vendor)} cards", Message = after
                });
            if (card.Info.Source == GameSourceKind.BattleNet && !card.HasAntiCheat)
                panel.Children.Add(new InfoBar
                {
                    IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Title = "Battle.net game",
                    Message = BattleNetText
                });
        }
        Content = panel;
        Visibility = panel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static FrameworkElement Found()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.Add(new FontIcon { Glyph = "", FontSize = 12, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["UpshiftAccentBrush"] });
        row.Children.Add(Text("REFramework found in the game folder.", 13));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, "REFramework found");
        return row;
    }

    private FrameworkElement ReFrameworkNotice(GameCardViewModel card, ReFrameworkWarning warning)
    {
        var body = new StackPanel { Spacing = 6 };
        var installed = card.IsInstalledByUs;
        body.Children.Add(Text(ReEngineGames.Text(warning) ?? ReEngineGames.LikelyText, 14));
        if (installed)
            body.Children.Add(Text("OptiScaler is already installed here without REFramework. If the game doesn't start, install REFramework, or remove OptiScaler to get it running again.", 13));
        var steps = new RichTextBlock { FontSize = 13 };
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = "1. Press Get REFramework and download REFramework.zip from the newest release (the file named for this game, when there is one).\n" });
        p.Inlines.Add(new Run { Text = "2. Open the zip and copy only dinput8.dll next to the game's exe:\n" });
        p.Inlines.Add(new Run { Text = "     " + (card.Info.TargetDir ?? ""), FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas") });
        p.Inlines.Add(new Run { Text = "\n3. Press Check again." });
        steps.Blocks.Add(p);
        body.Children.Add(steps);
        body.Children.Add(Text("After a game update the game may crash at start until REFramework is updated too. Removing OptiScaler gets it running again. " +
                               "Upshift never downloads or installs REFramework.", 12, subtle: true));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var get = new Button { Content = UiText.T("Get REFramework") };
        get.Click += async (_, _) => await Windows.System.Launcher.LaunchUriAsync(new Uri(ReEngineGames.DownloadPage));
        var again = new Button { Content = UiText.T("Check again") };
        again.Click += (_, _) => Rebuild();
        buttons.Children.Add(get);
        buttons.Children.Add(again);
        if (installed && RemoveOptiScaler is { } remove)
        {
            var removeButton = new Button { Content = UiText.T("Remove OptiScaler") };
            removeButton.Click += async (_, _) => { await remove(); Rebuild(); };
            buttons.Children.Add(removeButton);
        }
        body.Children.Add(buttons);

        var bar = new InfoBar
        {
            IsOpen = true, IsClosable = false, Severity = warning == ReFrameworkWarning.Confirmed ? InfoBarSeverity.Warning : InfoBarSeverity.Informational,
            Title = UiText.T("REFramework isn't installed"), Content = body
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(bar, "REFramework notice");
        return bar;
    }
}

/// <summary>
/// The Files tab's "Files you supply": each optional file the user adds in Settings (Upshift never downloads them),
/// whether it's on this PC, and whether this game uses it. "Add or change in Settings" opens Settings.
/// </summary>
public sealed class UserFilesSummaryView : CardPart
{
    private static readonly (Core.UserFiles.UserFileKind Kind, string Title)[] Kinds =
    {
        (Core.UserFiles.UserFileKind.DlssNr, "DLSS 5 (nvngx_dlssnr.dll)"),
        (Core.UserFiles.UserFileKind.Fsr4Int8, "FSR 4.0.2c INT8 (amdxcffx64.dll)"),
        (Core.UserFiles.UserFileKind.Fsr411bInt8, "FSR 4.1.1b INT8 for RX 6000"),
    };

    protected override void Build()
    {
        var card = Card;
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(Text("Files you supply", 15, bold: true));
        panel.Children.Add(Text("Upshift never downloads these. You add them once in Settings, and a game's options can then use them.", 12, subtle: true));

        Fsr4Source fsr4 = Fsr4Source.Off;
        var switched = false;
        try
        {
            if (card?.Info.TargetDir is { } dir && OptiScalerInstaller.ReadManifest(dir) is { Removed: false } manifest)
            {
                var iniPath = Path.Combine(dir, "OptiScaler.ini");
                if (File.Exists(iniPath))
                    fsr4 = OptiScalerOptions.Fsr4InUse(dir, manifest, IniFile.Load(iniPath), AppServices.Catalog.Fsr4.CommunityInt8FileName).Source;
                switched = manifest.Switch is not null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        foreach (var (kind, title) in Kinds)
        {
            // The 4.1.1b file is only listed while this game still uses it (it's no longer offered).
            if (kind == Core.UserFiles.UserFileKind.Fsr411bInt8 && fsr4 != Fsr4Source.File411b) continue;
            var info = AppServices.UserFiles.Get(kind);
            var used = kind switch
            {
                Core.UserFiles.UserFileKind.DlssNr => switched,
                Core.UserFiles.UserFileKind.Fsr4Int8 => fsr4 == Fsr4Source.File402c,
                _ => fsr4 == Fsr4Source.File411b
            };
            var row = new StackPanel { Spacing = 2 };
            row.Children.Add(Text(title, 13, bold: true));
            row.Children.Add(Text((info is null ? "Not added" : $"Added{(info.Version is { } v ? $", version {v}" : "")}, {info.AddedUtc.ToLocalTime():d MMM yyyy}") +
                                  (used ? " · used by this game" : ""), 12, subtle: true));
            panel.Children.Add(row);
        }
        var open = new Button { Content = "Add or change in Settings" };
        open.Click += (_, _) => { SettingsPage.RequestedCategory = "files"; (App.MainAppWindow as MainWindow)?.ShowPage("settings"); };
        panel.Children.Add(open);
        Content = new Border
        {
            Padding = new Thickness(16, 14, 16, 14), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardSurfaceBrush"],
            BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["HairlineBrush"], Child = panel
        };
    }
}
