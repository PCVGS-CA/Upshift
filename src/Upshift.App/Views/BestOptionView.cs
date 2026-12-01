using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Upshift.App.Services;
using Upshift.App.ViewModels;
using Upshift.Core.Advice;
using Upshift.Core.Hardware;
using Upshift.Core.Install;
using Upshift.Core.Store;

namespace Upshift.App.Views;

/// <summary>
/// The Overview's top card, "Best option for this game": one recommendation with its reason and buttons, the alternatives under
/// it (<see cref="BestOption.Decide"/>). OptiScaler only appears where it can hook one of the game's upscalers; elsewhere there's a
/// quiet "Install OptiScaler anyway…" for those who insist. Engine unlocks are turned on and undone here, with "Did it work?".
/// </summary>
public sealed class BestOptionView : CardPart
{
    /// <summary>Opens a tab of the game page ("upscaling").</summary>
    public Action<string>? ShowTab { get; set; }
    /// <summary>The page's Install OptiScaler (with its usual checks); true = the user insisted where it can't hook anything.</summary>
    public Func<bool, Task>? Install { get; set; }
    public Func<ContentDialog, Task<ContentDialogResult>>? ShowDialog { get; set; }
    /// <summary>The page's Uninstall (with its usual dialog), for "Remove OptiScaler and use AMDNR".</summary>
    public Func<Task>? Uninstall { get; set; }

    public BestOptionView()
    {
        Loaded += (_, _) => { AppServices.EffectiveGpuChanged += OnGpu; Rebuild(); };
        Unloaded += (_, _) => AppServices.EffectiveGpuChanged -= OnGpu;
    }

    private void OnGpu() => DispatcherQueue?.TryEnqueue(Rebuild);

    /// <summary>Everything the decision needs, gathered from the card, the catalog and the Store.</summary>
    public static BestOptionResult DecideFor(GameCardViewModel card)
    {
        var game = card.Info;
        var gpu = AppServices.EffectiveGpu;
        var manifest = game.TargetDir is { } dir ? OptiScalerInstaller.ReadManifest(dir) : null;
        var added = manifest is { Removed: false } && game.TargetDir is { } target
            ? manifest.Added.Select(f => Path.GetFullPath(Path.Combine(target, f.Path))).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>();
        // The game's own upscalers: OptiScaler's added copies don't count.
        var rows = card.Upscalers.CoreRows
            .Where(r => r.RelativePath is null || !added.Contains(Path.GetFullPath(Path.Combine(game.InstallDir, r.RelativePath)))).ToList();
        var adrenalin = AppServices.PretendAmdDriver ?? AppServices.EffectiveDriver.AdrenalinVersion;
        var upgrade = AmdFsr4Upgrade.For(gpu, adrenalin, game, added.ToList()) is Fsr4UpgradeOffer.Offered or Fsr4UpgradeOffer.OfferedTesting;
        var store = StoreService.Store.Entries;
        var amdnrId = Amdnr.EntryId(AppServices.Catalog.Amdnr);
        var amdnrEntry = StoreService.Store.Find(amdnrId);
        // HelixSR modes for this card (its own GPU table, from the Store), in Direct3D 12 games without anti-cheat.
        var helixModes = game.Api.HasFlag(Core.Models.GraphicsApi.D3D12) && !game.HasAntiCheat
            ? HelixSr3.ModesFor(gpu, StoreService.Store.Find("helixsr")) : new List<HelixMode>();
        var input = new BestOptionInput(gpu, rows, game.Api, game.Is64Bit, game.HasAntiCheat, card.Suggestions?.NotWorking == true,
            card.IsInstalledByUs, card.UpscalerUpdateFamilies, upgrade, store,
            store.Where(e => StoreGames.Matches(e, game) && StoreCatalog.FitsGpu(e, gpu)).ToList(),
            EngineUnlocks.For(game, AppServices.Catalog.EngineUnlocks),
            card.ForeignSetup is { } foreign ? ForeignSetups.Names(foreign) : null,
            AppServices.AmdnrActive, amdnrEntry is not null && StoreService.AppInstalled(amdnrEntry) is not null, amdnrId,
            helixModes, AppServices.HelixSr3SetUp);
        return BestOption.Decide(input);
    }

    protected override void Build()
    {
        if (Card is not { } card) { Content = null; return; }
        var result = DecideFor(card);
        var body = new StackPanel { Spacing = 10 };
        if (card.ForeignSetup is { } setups) body.Children.Add(ForeignNotice(setups));
        else if (AmdnrGameNotice(card) is { } amdnrNote) body.Children.Add(amdnrNote);
        body.Children.Add(Text("Best option for this game", 16, bold: true));
        body.Children.Add(OptionBlock(card, result.Best, best: true));
        if (result.Others.Count > 0)
        {
            body.Children.Add(Text("Other options", 13, bold: true));
            foreach (var option in result.Others) body.Children.Add(OptionBlock(card, option, best: false));
        }
        if (!result.OptiScalerCanHook && !card.IsInstalledByUs && card.CanInstall)
        {
            // Only for those who insist: OptiScaler has nothing to take over here.
            var anyway = new HyperlinkButton { Content = "Install OptiScaler anyway…", Padding = new Thickness(0), FontSize = 12 };
            ToolTipService.SetToolTip(anyway, $"Not suggested: {result.WhyNotOptiScaler}.");
            anyway.Click += async (_, _) => { if (Install is not null) await Install(true); };
            body.Children.Add(anyway);
        }
        else if (!result.OptiScalerCanHook && result.WhyNotOptiScaler is { } why)
            body.Children.Add(Text($"OptiScaler isn't suggested: {why}.", 12, subtle: true));
        Content = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 14, 16, 14),
            Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardSurfaceBrush"],
            BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["HairlineBrush"], BorderThickness = new Thickness(1), Child = body
        };
        AutomationProperties.SetName(this, "Best option for this game");
    }

    /// <summary>
    /// A game that already has Upshift's OptiScaler on a Radeon card where AMDNR is now the route: left exactly as it is, with a
    /// one-time note offering to keep it or remove it and use AMDNR instead.
    /// </summary>
    private FrameworkElement? AmdnrGameNotice(GameCardViewModel card)
    {
        var settings = AppServices.Settings.Current;
        if (!AppServices.AmdnrActive || !card.IsInstalledByUs || settings.AmdnrNoteGames.Contains(card.Info.Id)) return null;
        var bar = new InfoBar
        {
            IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Title = "This game has OptiScaler from Upshift",
            Message = "On your Radeon, AMDNR is now the suggested route. OptiScaler stays exactly as it is unless you remove it."
        };
        AutomationProperties.SetName(bar, "OptiScaler or AMDNR");
        var keep = new Button { Content = "Keep" };
        var remove = new Button { Content = "Remove OptiScaler and use AMDNR" };
        AutomationProperties.SetName(keep, "Keep OptiScaler in this game");
        AutomationProperties.SetName(remove, "Remove OptiScaler and use AMDNR");
        void Answered()
        {
            if (!settings.AmdnrNoteGames.Contains(card.Info.Id)) settings.AmdnrNoteGames.Add(card.Info.Id);
            try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        keep.Click += (_, _) => { Answered(); Rebuild(); };
        remove.Click += async (_, _) =>
        {
            if (Uninstall is null) return;
            await Uninstall();
            if (card.Info.TargetDir is { } dir && OptiScalerInstaller.ReadManifest(dir) is { Removed: false }) return;   // cancelled or failed
            Answered();
            StorePage.RequestedEntry = Amdnr.EntryId(AppServices.Catalog.Amdnr);
            (App.MainAppWindow as MainWindow)?.ShowPage("store");
        };
        bar.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8), Children = { keep, remove } };
        return bar;
    }

    /// <summary>"Set up by AMDNR Launcher": the files that show it, and its app to change or remove it. Measure still works.</summary>
    private FrameworkElement ForeignNotice(List<ForeignSetup> setups)
    {
        var names = ForeignSetups.Names(setups);
        var bar = new InfoBar
        {
            IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Title = $"Set up by {names}",
            Message = $"Found {string.Join(", ", setups.SelectMany(s => s.Found))}. Change or remove it with {names}. " +
                      "Upshift doesn't install or update OptiScaler here until it's removed; Measure still works."
        };
        AutomationProperties.SetName(bar, $"Set up by {names}");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var setup in setups)
        {
            if (StoreService.Store.Find(setup.EntryId) is not { } entry) continue;
            var installed = entry.App?.Installs is not null ? StoreService.InstalledProgram(entry) is not null : StoreService.AppInstalled(entry) is not null;
            var button = new Button { Content = installed ? $"Open {entry.Name}" : $"{entry.Name} in the Store" };
            AutomationProperties.SetName(button, (string)button.Content);
            button.Click += async (_, _) =>
            {
                if (installed && StoreService.OpenApp(entry) is null) return;
                await RunAsync(Card!, "store:" + entry.Id);
            };
            buttons.Children.Add(button);
        }
        if (buttons.Children.Count == 1)
        {
            var only = (ButtonBase)buttons.Children[0];
            buttons.Children.Clear();
            bar.ActionButton = only;
        }
        else if (buttons.Children.Count > 1) bar.Content = buttons;
        return bar;
    }

    private FrameworkElement OptionBlock(GameCardViewModel card, GameOption option, bool best)
    {
        var panel = new StackPanel { Spacing = 4, Padding = best ? new Thickness(12, 10, 12, 10) : new Thickness(0, 2, 0, 2) };
        if (best)
        {
            panel.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"];
            panel.CornerRadius = new CornerRadius(6);
        }
        panel.Children.Add(new TextBlock { Text = option.Title, FontWeight = best ? FontWeights.SemiBold : FontWeights.Normal, FontSize = best ? 15 : 14, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(Text(option.Reason, 13, subtle: !best));
        // Two buttons side by side; more stack, so long names never run off the card.
        var buttons = new StackPanel { Orientation = option.Actions.Count > 2 ? Orientation.Vertical : Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var action in option.Actions)
        {
            if (action.Action.StartsWith("unlock:") && AppServices.Catalog.EngineUnlocks.FirstOrDefault(u => u.Id == action.Action[7..]) is { } unlock)
            {
                panel.Children.Add(UnlockControls(card, unlock));
                continue;
            }
            var button = new Button { Content = action.Label };
            if (best && buttons.Children.Count == 0) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            AutomationProperties.SetName(button, $"{action.Label} ({option.Title})");
            button.Click += async (_, _) => await RunAsync(card, action.Action);
            buttons.Children.Add(button);
        }
        if (buttons.Children.Count > 0) panel.Children.Add(buttons);
        AutomationProperties.SetName(panel, (best ? "Best: " : "Also: ") + option.Title);
        return panel;
    }

    private async Task RunAsync(GameCardViewModel card, string action)
    {
        switch (action)
        {
            case "update-files":
            case "store:amd-fsr4-upgrade":
                ShowTab?.Invoke("upscaling");
                return;
            case "optiscaler":
                if (card.IsInstalledByUs) ShowTab?.Invoke("upscaling");
                else if (Install is not null) await Install(false);
                return;
            case "helixsr":
                ShowTab?.Invoke("upscaling");
                return;
        }
        if (action.StartsWith("open-app:") && StoreService.Store.Find(action[9..]) is { } app)
        {
            if (StoreService.OpenApp(app) is null) return;
            action = "store:" + app.Id;
        }
        if (action.StartsWith("store:"))
        {
            StorePage.RequestedEntry = action[6..];
            (App.MainAppWindow as MainWindow)?.ShowPage("store");
        }
    }

    // ---------------- engine unlocks ----------------

    private FrameworkElement UnlockControls(GameCardViewModel card, Core.Catalog.EngineUnlock unlock)
    {
        var panel = new StackPanel { Spacing = 4 };
        var record = EngineUnlocks.Record(AppServices.DataDir, unlock, card.Info.Id);
        var path = EngineUnlocks.PathOf(unlock);
        panel.Children.Add(Text($"Changes {string.Join(", ", unlock.Lines.Select(l => $"{l.Key}={l.Value}"))} in {Helpers.ScreenText.FriendlyPath(path ?? unlock.File)}." +
                                " The only change Upshift makes outside a game folder: a backup first, and Undo puts the file back exactly.", 12, subtle: true));
        var status = Text("", 12);
        var button = new Button { Content = record is null ? "Turn it on" : "Undo" };
        if (record is null) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        AutomationProperties.SetName(button, (record is null ? "Turn on " : "Undo ") + unlock.Name);
        button.Click += async (_, _) =>
        {
            if (record is null && ShowDialog is not null && await ShowDialog(new ContentDialog
                {
                    XamlRoot = XamlRoot, Title = $"Turn on {unlock.Name}?", PrimaryButtonText = "Turn it on", CloseButtonText = "Cancel",
                    Content = new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        Text = $"Upshift changes only these lines in the game's own config file ({Helpers.ScreenText.FriendlyPath(path ?? unlock.File)}):\n\n" +
                               string.Join("\n", unlock.Lines.Select(l => $"[{l.Section}] {l.Key}={l.Value}")) +
                               "\n\nThe whole file is backed up first; Undo puts it back exactly. Close the game first." + (unlock.Notes is { } n ? "\n\n" + n : "")
                    }
                }) != ContentDialogResult.Primary) return;
            button.IsEnabled = false;
            var problem = record is null
                ? EngineUnlocks.Apply(AppServices.DataDir, unlock, card.Info)
                : EngineUnlocks.Undo(AppServices.DataDir, unlock, card.Info.Id);
            if (problem is not null) status.Text = Helpers.ScreenText.Clean(problem);
            else Rebuild();
            button.IsEnabled = true;
        };
        panel.Children.Add(button);
        if (record is not null)
        {
            // "Did it work?": the lines after the game ran.
            var (check, text) = EngineUnlocks.Check(AppServices.DataDir, unlock, card.Info.Id);
            if (text.Length > 0) panel.Children.Add(Text(text, 12, subtle: check == UnlockCheck.NotRunYet));
        }
        panel.Children.Add(status);
        return panel;
    }
}
