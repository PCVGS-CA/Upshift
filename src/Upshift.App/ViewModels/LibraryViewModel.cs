using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Upshift.App.Services;
using Upshift.Core.Catalog;
using Upshift.Core.Components;
using Upshift.Core.Install;
using Upshift.Core.Models;

namespace Upshift.App.ViewModels;

/// <summary>The Install dialog's choices about earlier settings.</summary>
public sealed record InstallRestore(string SettingsFolder, bool RemoveLeftovers, string? RestoreFrom, bool RestoreFromLeftover, string? RestoreDefaultsFrom);

public sealed partial class LibraryViewModel : ObservableObject
{
    private readonly List<GameCardViewModel> _all = new();
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _artCts;
    private Task? _artTask;
    private bool _initialized;
    private int _filterIndex;

    public ObservableCollection<GameCardViewModel> Games { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(HasNoSelection), nameof(CanPlaySelected))]
    private GameCardViewModel? selected;

    /// <summary>The game this page is installing, changing or updating right now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPlaySelected))]
    private string? busyGameId;

    /// <summary>Play is off while Upshift is installing or updating the selected game (here or on the Updates page).</summary>
    public bool CanPlaySelected => Selected is { } s && !IsGameBusy(s.Info.Id);

    private bool IsGameBusy(string gameId) => BusyGameId == gameId || GameUpdates.BusyGameId == gameId;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoGames), nameof(IsIdle), nameof(BusyReason), nameof(HasBusyReason))]
    private bool isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BusyReason))]
    private string statusText = string.Empty;

    /// <summary>
    /// Why buttons such as Repair are off right now: "Available when unpacking finishes." (empty when nothing runs).
    /// Worked out from the running task's own progress line.
    /// </summary>
    public string BusyReason => !IsBusy ? "" : $"Available when {TaskName(StatusText)} finishes.";
    public bool HasBusyReason => IsBusy;

    private static string TaskName(string status)
    {
        bool Has(string word) => status.Contains(word, StringComparison.OrdinalIgnoreCase);
        if (Has("unpack") || Has("extract")) return "unpacking";
        if (Has("download")) return "the download";
        if (Has("verif") || Has("checking the download")) return "checking the download";
        if (Has("uninstall")) return "the uninstall";
        if (Has("install")) return "the install";
        if (Has("repair")) return "the repair";
        if (Has("undo")) return "the undo";
        if (Has("switch")) return "the switch";
        if (Has("updat")) return "the update";
        if (Has("restor")) return "the restore";
        if (Has("saving")) return "saving the settings";
        if (Has("scan") || Has("looking") || Has("checking the folder")) return "the scan";
        return "the current task";
    }

    [ObservableProperty]
    private string searchPlaceholder = "Search games";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoGames))]
    private int gameCount;

    public bool HasSelection => Selected is not null;
    public bool HasNoSelection => Selected is null;
    public bool HasNoGames => GameCount == 0 && !IsBusy;
    public bool IsIdle => !IsBusy;

    /// <summary>"DLSS 4.5 can be added to 3 of your games", after a new DLSS file finished downloading.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDlssNotice))]
    private string dlssNotice = "";

    public bool HasDlssNotice => DlssNotice.Length > 0;

    /// <summary>Games switched back from HelixSR because its files were missing (or HelixSR was removed).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHelixSrNotice))]
    private string helixSrNotice = "";

    public bool HasHelixSrNotice => HelixSrNotice.Length > 0;

    /// <summary>HelixSR was switched off after a bad exit: the notice offers "Turn HelixSR back on".</summary>
    [ObservableProperty]
    private bool hasHelixSrPaused;

    public void DismissHelixSrNotice() => HelixSrNotice = "";

    /// <summary>Upscaler Store add-ons: "ANR frame generation updated to FG-V.B16: …", or (Ask first) "… is available" with "Update now".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnrNotice))]
    private string anrNotice = "";

    public bool HasAnrNotice => AnrNotice.Length > 0;

    [ObservableProperty]
    private bool anrNoticeAsks;

    public void DismissAnrNotice() => AnrNotice = "";

    /// <summary>"OptiScaler test build updated to 10.0.0-pre1 · 14 Nov …", or (Ask first) "… is available" with "Update now".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTestBuildNotice))]
    private string testBuildNotice = "";

    public bool HasTestBuildNotice => TestBuildNotice.Length > 0;

    [ObservableProperty]
    private bool testBuildNoticeAsks;

    public void DismissTestBuildNotice() => TestBuildNotice = "";

    public async Task UpdateTestBuildsNowAsync()
    {
        TestBuildNotice = "";
        await TestBuilds.ApplyAsync();
    }

    public async Task UpdateAnrNowAsync()
    {
        AnrNotice = "";
        await Services.StoreService.ApplyAsync();
    }

    public async Task ResumeHelixSrAsync()
    {
        HelixSrNotice = "";
        ShowHelixSrNotices(await Services.HelixSrGames.ResumeAsync());
        HasHelixSrPaused = Services.HelixSrGames.Paused.Count > 0;
        AppServices.RaiseEffectiveGpuChanged();
    }

    private void ShowHelixSrNotices(IReadOnlyList<string> messages) =>
        HelixSrNotice = string.Join("\n", (HelixSrNotice.Length > 0 ? new[] { HelixSrNotice } : Array.Empty<string>()).Concat(messages));

    /// <summary>The filter's label, naming what's out of date across the library: "DLSS + XeSS updates (7)".</summary>
    [ObservableProperty]
    private string upscalerFilterLabel = "Upscaler updates";

    /// <summary>The filter's tooltip: each technology with the games that have an update for it.</summary>
    [ObservableProperty]
    private string upscalerFilterTip = "No DLSS, FSR or XeSS file in your games has a newer version";

    private void RefreshUpscalerFilter()
    {
        var withUpdates = _all.Where(c => c.HasUpscalerUpdate).ToList();
        var families = withUpdates.SelectMany(c => c.UpscalerUpdateFamilies).Distinct()
            .OrderBy(f => f switch { "DLSS" => 0, "FSR" => 1, _ => 2 }).ToList();
        // Compact, so it fits the filter bar: "XeSS updates", "DLSS+XeSS updates"; the tooltip has the count and games.
        UpscalerFilterLabel = withUpdates.Count == 0 ? "Upscaler updates" : $"{string.Join("+", families)} updates";
        UpscalerFilterTip = withUpdates.Count == 0
            ? "No DLSS, FSR or XeSS file in your games has a newer version"
            : $"Upscaler update available in {(withUpdates.Count == 1 ? "1 game" : $"{withUpdates.Count} games")}:\n"
              + string.Join("\n", families.Select(f =>
                  $"{f}: {string.Join(", ", withUpdates.Where(c => c.UpscalerUpdateFamilies.Contains(f)).Select(c => c.Name))}"));
    }

    /// <summary>The DLSS name in the notice ("DLSS 4.5"), kept so the count can be refreshed after updates.</summary>
    private string? _dlssNoticeName;

    public void DismissDlssNotice()
    {
        _dlssNoticeName = null;
        DlssNotice = "";
    }

    private void RefreshDlssNotice()
    {
        if (_dlssNoticeName is null) return;
        var count = UpscalerUpdates.DlssCandidates().Count(c => !IsHidden(c.Game.Id));
        DlssNotice = count == 0 ? "" : $"{_dlssNoticeName} can be added to {count} of your games";
    }

    /// <summary>0 = All, 1 = Has upscalers, 2 = OptiScaler found, 3 = Blocked, 4 = Has suggestions, 5 = Updates available, 6 = Upscaler update available.</summary>
    public int FilterIndex
    {
        get => _filterIndex;
        set
        {
            if (SetProperty(ref _filterIndex, value)) ApplyFilter();
        }
    }

    public LibraryViewModel()
    {
        AppServices.ArtworkSettingsChanged += () => _dispatcher.TryEnqueue(StartBackgroundLookups);
        // A finished update check (or a new channel) can change which games have an update.
        AppServices.Updates.Changed += () => _dispatcher.TryEnqueue(() =>
        {
            foreach (var card in _all) card.RefreshUpdate();
            if (FilterIndex == 5) ReapplyFilterInPlace();
        });
        GameUpdates.BusyChanged += () => _dispatcher.TryEnqueue(() => OnPropertyChanged(nameof(CanPlaySelected)));
        // A game updated, undone or repaired from the Updates page.
        GameUpdates.LibraryChanged += gameId => _dispatcher.TryEnqueue(() => RefreshCard(gameId));
        Services.StoreService.Notice += (text, asks) => _dispatcher.TryEnqueue(() => { AnrNotice = text; AnrNoticeAsks = asks; });
        Services.TestBuilds.Notice += (text, asks) => _dispatcher.TryEnqueue(() => { TestBuildNotice = text; TestBuildNoticeAsks = asks; });
        AppServices.HiddenGamesChanged += () => _dispatcher.TryEnqueue(() =>
        {
            SetGames(AppServices.Library.Current);
            if (StatusText.Contains(" is hidden.", StringComparison.Ordinal)) StatusText = string.Empty;
        });
        // A newer DLSS file finished downloading: say how many games could use it.
        UpscalerUpdates.DlssDownloaded += source => _dispatcher.TryEnqueue(() =>
        {
            _dlssNoticeName = Core.Catalog.DlssNames.Name(AppServices.Catalog.DlssVersionNames, source.Version) ?? $"DLSS {source.Version}";
            RefreshDlssNotice();
        });
    }

    // ---------------- Hidden games ----------------

    private static bool IsHidden(string gameId) => AppServices.Settings.Current.HiddenGames.ContainsKey(gameId);

    /// <summary>Takes the game out of the Library; Settings > "Show hidden games" brings it back.</summary>
    public void HideGame(GameCardViewModel card)
    {
        try
        {
            var settings = AppServices.Settings.Current;
            settings.HiddenGames[card.Info.Id] = card.Name;
            AppServices.Settings.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = $"Couldn't hide {card.Name}: {Helpers.ScreenText.Clean(ex.Message)}";
            return;
        }
        if (Selected == card) Selected = null;
        // Only this card goes; the rest of the list (and its scroll position) stays as it is.
        _all.Remove(card);
        Games.Remove(card);
        GameCount = Games.Count;
        SearchPlaceholder = _all.Count == 1 ? "Search 1 game" : $"Search {_all.Count} games";
        RefreshDlssNotice();
        RefreshUpscalerFilter();
        StatusText = $"{card.Name} is hidden. Settings > Hidden games brings it back.";
    }

    // ---------------- Upscaler files ----------------

    /// <summary>Updates the listed files (all that can be when null), downloading them first if needed.</summary>
    public Task<InstallResult?> UpdateUpscalerFilesAsync(GameCardViewModel card, IReadOnlyCollection<string>? paths) =>
        RunGameUpdateAsync(card, p => UpscalerUpdates.UpdateAsync(card.Info, paths, p));

    /// <summary>"Update DLSS": the game's DLSS Super Resolution and Ray Reconstruction files.</summary>
    public Task<InstallResult?> UpdateDlssAsync(GameCardViewModel card) =>
        UpdateUpscalerFilesAsync(card, UpscalerUpdates.DlssPaths(card.Info));

    // ---------------- DLSS 5 ----------------

    /// <summary>Replaces the game's OptiScaler with the DLSS 5 build for this card (see GameUpdates.SwitchToDlss5Async).</summary>
    public Task<InstallResult?> SwitchToDlss5Async(GameCardViewModel card, Core.Catalog.NeuralBackend backend, Core.Catalog.NeuralRuntime? runtime) =>
        RunGameUpdateAsync(card, p => GameUpdates.SwitchToDlss5Async(card.Info, backend, runtime, p));

    /// <summary>Back to the regular OptiScaler the game had before the switch.</summary>
    /// <summary>Moves the game from a replaced DLSS 5 build to its replacement (see GameUpdates.MoveDlss5BuildAsync).</summary>
    public Task<InstallResult?> MoveDlss5BuildAsync(GameCardViewModel card, Core.Catalog.NeuralBackend backend) =>
        RunGameUpdateAsync(card, p => GameUpdates.MoveDlss5BuildAsync(card.Info, backend, p));

    /// <summary>A HelixSR mode in this game (switches to HelixSR Scaler first when needed; see GameUpdates.SwitchToHelixSrAsync).</summary>
    public Task<InstallResult?> UseHelixSrAsync(GameCardViewModel card, string mode) =>
        RunGameUpdateAsync(card, p => GameUpdates.SwitchToHelixSrAsync(card.Info, mode, p));

    public Task<InstallResult?> SwitchBackAsync(GameCardViewModel card) =>
        RunGameUpdateAsync(card, p => GameUpdates.SwitchBackAsync(card.Info, p));

    /// <summary>ANR (experimental) as the game's frame generation: the newest release, downloaded the first time.</summary>
    public Task<InstallResult?> AddAnrAsync(GameCardViewModel card) => RunGameUpdateAsync(card, p => AnrGames.AddAsync(card.Info, p));

    /// <summary>"Switch back": plain OptiScaler again, exactly.</summary>
    public Task<InstallResult?> RemoveAnrAsync(GameCardViewModel card) => RunGameUpdateAsync(card, p => AnrGames.RemoveAsync(card.Info, p));

    public Task<InstallResult?> AnrGoBackAsync(GameCardViewModel card) => RunGameUpdateAsync(card, p => AnrGames.GoBackAsync(card.Info, p));

    /// <summary>OptiScaler version for one game: the newest test build, Stable, or the test build before.</summary>
    public Task<InstallResult?> UseTestBuildAsync(GameCardViewModel card) => RunGameUpdateAsync(card, p => TestBuilds.UseNewestAsync(card.Info, p));
    public Task<InstallResult?> UseStableAsync(GameCardViewModel card) => RunGameUpdateAsync(card, p => TestBuilds.BackToStableAsync(card.Info, p));
    public Task<InstallResult?> PreviousTestBuildAsync(GameCardViewModel card) => RunGameUpdateAsync(card, p => TestBuilds.GoBackAsync(card.Info, p));

    /// <summary>Puts back every original Upshift replaced in this game.</summary>
    public Task<InstallResult?> RestoreUpscalerFilesAsync(GameCardViewModel card, IReadOnlyCollection<string>? paths = null) =>
        RunGameUpdateAsync(card, p => UpscalerUpdates.RestoreAsync(card.Info, paths, p));

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;

        var gpuTask = AppServices.GetGpuAsync();
        SetGames(await AppServices.Library.LoadCachedAsync());

        await gpuTask;
        // The recommendation lines and the DLSS 5 section need the graphics card, which is known from here on.
        foreach (var card in _all) card.RefreshSuggestions();
        AppServices.RaiseEffectiveGpuChanged();

        if (_all.Count == 0) await RunScanAsync(includeDriveScan: false);
        else StartBackgroundLookups();

        // A game set to HelixSR whose files are missing goes back to its previous upscaler (and the user is told).
        Services.HelixSrGames.Notices += ShowHelixSrNotices;
        // After a bad exit, games using HelixSR start without it (it might have been the cause), with an offer to turn it back on.
        ShowHelixSrNotices(await Services.HelixSrGames.PauseAfterBadExitAsync());
        HasHelixSrPaused = Services.HelixSrGames.Paused.Count > 0;
        ShowHelixSrNotices(await Services.HelixSrGames.CheckAllAsync());
        // Once after 1.3.0-beta.1: OptiScaler.ini values and data left by the removed "Pre-build shaders".
        await Services.ShaderLeftoverCleanup.RunAsync();
    }

    [RelayCommand]
    private Task ScanAsync() => RunScanAsync(includeDriveScan: false);

    [RelayCommand]
    private Task DeepScanAsync() => RunScanAsync(includeDriveScan: true);

    [RelayCommand]
    private void CancelScan() => _cts?.Cancel();

    public async Task AddFolderAsync(string folder)
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Checking the folder…";
        try
        {
            await StopBackgroundLookupsAsync();
            var info = await AppServices.Library.AddManualAsync(folder);
            SetGames(AppServices.Library.Current);
            Selected = _all.FirstOrDefault(g => g.Info.Id == info.Id);
            StatusText = string.Empty;
            StartBackgroundLookups();
        }
        catch (Exception ex)
        {
            StatusText = $"Couldn't add that folder: {Helpers.ScreenText.Clean(ex.Message)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RunScanAsync(bool includeDriveScan)
    {
        if (IsBusy) return;
        IsBusy = true;
        var cts = new CancellationTokenSource();
        _cts = cts;
        var progress = new Progress<string>(s => StatusText = s);

        try
        {
            await StopBackgroundLookupsAsync();
            SetGames(await AppServices.Library.ScanAsync(includeDriveScan, progress, cts.Token));
            ScrollToSelectedRequested?.Invoke();
            StatusText = string.Empty;
            StartBackgroundLookups();
        }
        catch (OperationCanceledException)
        {
            StatusText = "Scan cancelled. Showing the games found so far last time.";
        }
        catch (Exception ex)
        {
            StatusText = $"The scan stopped with an error: {Helpers.ScreenText.Clean(ex.Message)}";
        }
        finally
        {
            IsBusy = false;
            _cts = null;
            cts.Dispose();
        }
    }

    /// <summary>Uses a picture the user chose for this game.</summary>
    public async Task ChoosePictureAsync(GameCardViewModel card, string imageFile)
    {
        try
        {
            if (await AppServices.Library.SetCustomArtworkAsync(card.Info.Id, imageFile) is not null) card.RefreshArtwork();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = $"Couldn't use that picture: {Helpers.ScreenText.Clean(ex.Message)}";
        }
    }

    /// <summary>Drops the user's picture; automatic cover art comes back, or is looked up if there is none.</summary>
    public async Task ResetPictureAsync(GameCardViewModel card)
    {
        if (await AppServices.Library.ResetArtworkAsync(card.Info.Id) is null) return;
        card.RefreshArtwork();
        if (!card.HasArtwork) StartBackgroundLookups();
    }

    /// <summary>
    /// Makes sure an OptiScaler release (the pinned Stable one unless another version is given) is downloaded and
    /// unpacked. Null (with a status message) if it couldn't be.
    /// </summary>
    public async Task<CachedComponent?> PrepareOptiScalerAsync(string? version = null)
    {
        if (IsBusy) return null;
        version ??= AppServices.OptiScaler.PinnedVersion!;
        if (AppServices.Components.TryGetCached(AppServices.OptiScaler, version) is { } cached) return cached;

        IsBusy = true;
        try
        {
            var component = await AppServices.Components.EnsureAsync(AppServices.OptiScaler, version, new Progress<string>(s => StatusText = s), CancellationToken.None);
            StatusText = string.Empty;
            return component;
        }
        catch (ComponentDownloadException ex)
        {
            StatusText = Helpers.ScreenText.Clean(ex.Message);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusText = $"Couldn't get OptiScaler: {Helpers.ScreenText.Clean(ex.Message)}";
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// OptiPatcher into an installed game: the catalog's pinned release (downloaded from its GitHub release the first time,
    /// checked against GitHub's digest and the catalog's own hash), copied into OptiScaler's plugins folder, ASI loading on.
    /// Null result with <see cref="StatusText"/> set when it couldn't be fetched.
    /// </summary>
    public async Task<InstallResult?> AddOptiPatcherAsync(GameCardViewModel card)
    {
        if (IsBusy || card.Info.TargetDir is not { } target) return null;
        // Since 1.8 OptiPatcher is the Upscaler Store's "optipatcher" recipe (same file, folder and setting, recorded in the game's
        // store record). The catalog route below stays for a store without the entry.
        if (StoreService.Store.Find(OptiPatcher.ComponentId) is { } entry)
        {
            IsBusy = true;
            try
            {
                var result = await StoreService.AddAsync(entry, card.Info, new Progress<string>(s => StatusText = s));
                StatusText = string.Empty;
                return result;
            }
            catch (Exception ex) when (ex is ComponentDownloadException or IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException)
            {
                StatusText = $"Couldn't get OptiPatcher: {Helpers.ScreenText.Clean(ex.Message)}";
                return null;
            }
            finally { IsBusy = false; }
        }
        if (AppServices.Catalog.Addons.FirstOrDefault(c => c.Id == OptiPatcher.ComponentId) is not { PinnedVersion: { } version } component)
        {
            StatusText = "This catalog has no OptiPatcher release.";
            return null;
        }
        string file;
        IsBusy = true;
        try
        {
            var cached = AppServices.Components.TryGetCached(component, version)
                ?? await AppServices.Components.EnsureAsync(component, version, new Progress<string>(s => StatusText = s), CancellationToken.None);
            file = Directory.EnumerateFiles(cached.Folder, "*.asi").First();
            StatusText = string.Empty;
        }
        catch (Exception ex) when (ex is ComponentDownloadException or IOException or UnauthorizedAccessException or InvalidOperationException or HttpRequestException)
        {
            StatusText = $"Couldn't get OptiPatcher: {Helpers.ScreenText.Clean(ex.Message)}";
            return null;
        }
        finally
        {
            IsBusy = false;
        }
        return await ConfigureOptiScalerAsync(card, OptiPatcher.Settings(true), addFileFrom: file, addFileAs: OptiPatcher.RelativePath(target));
    }

    /// <summary>Takes OptiPatcher out again: its file (and the plugins folder Upshift made for it) and the ASI setting.</summary>
    public async Task<InstallResult?> RemoveOptiPatcherAsync(GameCardViewModel card, string? relativePath)
    {
        if (StoreService.InGame(card.Info, OptiPatcher.ComponentId) is not null)
            return await StoreService.RemoveAsync(card.Info, OptiPatcher.ComponentId, new Progress<string>(s => StatusText = s));
        return relativePath is null ? null : await ConfigureOptiScalerAsync(card, OptiPatcher.Settings(false), removeFile: relativePath);
    }

    /// <summary>OptiPatcher in this game: from the store (1.8+) or added by 1.6/1.7 through the game's record.</summary>
    public static bool HasOptiPatcherIn(GameCardViewModel card, InstallManifest? manifest) =>
        StoreService.InGame(card.Info, OptiPatcher.ComponentId) is not null || (manifest is not null && OptiPatcher.InstalledPath(manifest) is not null);

    public static bool OptiPatcherOffered =>
        StoreService.Store.Find(OptiPatcher.ComponentId) is not null || AppServices.Catalog.Addons.Any(a => a.Id == OptiPatcher.ComponentId);

    public Task<InstallResult?> InstallOptiScalerAsync(GameCardViewModel card, CachedComponent component, string proxyName, InstallRestore? restore = null) =>
        RunInstallAsync(card, InstallPlanFor(card, component, proxyName, restore), "Installing OptiScaler…");

    /// <summary>The plan a Library install uses (also the Store's Set up): the suggested upscaler, the log, the FSR 4 model default, restored settings.</summary>
    public static InstallPlan InstallPlanFor(GameCardViewModel card, CachedComponent component, string proxyName, InstallRestore? restore) =>
        new InstallPlan
        {
            Operation = InstallOperation.Install,
            GameId = card.Info.Id,
            GameName = card.Name,
            TargetDir = card.Info.TargetDir!,
            SourceDir = component.Folder,
            ComponentId = component.Id,
            Version = component.Version,
            ProxyName = proxyName,
            // The upscaler dropdown starts on the suggestion, so the fresh OptiScaler.ini gets it too.
            // OptiScaler's log at its lightest level, for "According to OptiScaler's log" in the game's panel.
            // Plus the default FSR 4 model from Settings, where this card and game can use it (a build without the setting
            // leaves it out). Restored settings are applied after these, so a reinstall keeps the game's own choice.
            IniSettings = SuggestedUpscalerSettings(card).Concat(OptiScalerLog.LogSettings(true))
                .Concat(Fsr4Models.ForNewInstall(Fsr4Models.Parse(AppServices.Settings.Current.Fsr4ModelDefault), AppServices.Gpu, card.Info.Api)).ToList(),
            SettingsFolder = restore?.SettingsFolder ?? SavedSettings.FolderFor(AppServices.DataDir, card.Name),
            RemoveLeftovers = restore?.RemoveLeftovers ?? false,
            RestoreSettingsFrom = restore?.RestoreFrom,
            RestoreFromLeftover = restore?.RestoreFromLeftover ?? false,
            RestoreDefaultsFrom = restore?.RestoreDefaultsFrom
        };

    private static List<IniSetting> SuggestedUpscalerSettings(GameCardViewModel card)
    {
        var choiceId = card.Recommendation?.ChoiceId;
        if (choiceId is null) return new();
        var choices = OptiScalerOptions.Upscalers(AppServices.Gpu, card.Info.Api, AppServices.Catalog.Fsr4, int8On: false);
        return choices.FirstOrDefault(c => c.Id == choiceId)?.Settings.ToList() ?? new();
    }

    /// <summary>Changes OptiScaler's settings (and/or a user-supplied file) for an installed game.</summary>
    public Task<InstallResult?> ConfigureOptiScalerAsync(GameCardViewModel card, IReadOnlyList<IniSetting> settings,
        string? addFileFrom = null, string? addFileAs = null, string? removeFile = null,
        string? overrideFrom = null, string? overrideAs = null, string? overrideKind = null, string? removeOverride = null) =>
        RunInstallAsync(card, new InstallPlan
        {
            Operation = InstallOperation.Configure,
            GameId = card.Info.Id,
            GameName = card.Name,
            TargetDir = card.Info.TargetDir!,
            IniSettings = settings.ToList(),
            AddFileFrom = addFileFrom,
            AddFileAs = addFileAs,
            RemoveFile = removeFile,
            OverrideFrom = overrideFrom,
            OverrideAs = overrideAs,
            OverrideKind = overrideKind,
            RemoveOverride = removeOverride
        }, "Saving OptiScaler settings…");

    /// <summary>Called after the user changes which wiki entry a game matches (or turns suggestions off).</summary>
    public void RefreshSuggestions(GameCardViewModel card)
    {
        card.RefreshSuggestions();
        ReapplyFilterInPlace();
    }

    public Task<InstallResult?> UpdateOptiScalerAsync(GameCardViewModel card, string version) =>
        RunGameUpdateAsync(card, p => GameUpdates.UpdateAsync(card.Info, version, p));

    public Task<InstallResult?> UndoUpdateAsync(GameCardViewModel card) =>
        RunGameUpdateAsync(card, p => GameUpdates.UndoAsync(card.Info, p));

    public Task<InstallResult?> RepairOptiScalerAsync(GameCardViewModel card) =>
        RunGameUpdateAsync(card, p => GameUpdates.RepairAsync(card.Info, p));

    // ---------------- Play ----------------

    /// <summary>Starts the game through its store (never as admin). A failure is shown on the game's details.</summary>
    public async Task PlayAsync(GameCardViewModel card)
    {
        if (IsGameBusy(card.Info.Id))
        {
            card.LaunchError = "Upshift is installing or updating this game. Play is available again when that's done.";
            return;
        }
        try
        {
            if (await StoreService.RepairModsAsync(card.Info, new Progress<string>(s => StatusText = s)) is { } failure)
            {
                card.LaunchError = StatusText = failure.Message;
                return;
            }
        }
        catch (Exception ex)
        {
            card.LaunchError = StatusText = $"Mod repair failed: {Helpers.ScreenText.Clean(ex.Message)}";
            return;
        }
        var options = card.LaunchOptions;
        var result = await Task.Run(() => Core.Launch.GameLauncher.Launch(card.Info, options));
        card.LaunchError = result.Success ? null : result.Message;
        if (result.Success)
        {
            AppServices.History.Launched(card.Info.Id);
            if (AppServices.Settings.Current.RepairGameMods && !card.HasAntiCheat &&
                (card.IsInstalledByUs || StoreService.InGame(card.Info).Any(e => Core.Store.ModRepair.Pinned(e.EntryId))))
                _ = CheckAfterCrashAsync(card.Info);
        }
        StatusText = result.Success ? result.Message : string.Empty;
    }

    private async Task CheckAfterCrashAsync(GameInfo game)
    {
        try
        {
            // Store launches return the launcher process, so match the actual game's full path.
            for (int i = 0; i < 90; i++)
            {
                using var process = Measurement.FindGame(game);
                if (process is not null && string.Equals(process.MainModule?.FileName, game.ExePath, StringComparison.OrdinalIgnoreCase))
                {
                    await process.WaitForExitAsync();
                    if (process.ExitCode != 0 && !IsGameBusy(game.Id) &&
                        AppServices.Library.Current.FirstOrDefault(g => g.Id == game.Id && g.ExePath == game.ExePath) is { } current)
                    {
                        var failure = await StoreService.RepairModsAsync(current, new Progress<string>(s => StatusText = s));
                        if (failure is not null) StatusText = failure.Message;
                    }
                    return;
                }
                await Task.Delay(500);
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // A process can disappear before its path or exit code is available. Play checks again.
        }
        catch (Exception ex) { StatusText = Helpers.ScreenText.Clean(ex.Message); }
    }

    /// <summary>Saves the game's launch options (empty clears them).</summary>
    public void SetLaunchOptions(GameCardViewModel card, string options)
    {
        options = options.Trim();
        if (options == card.LaunchOptions) return;
        try
        {
            AppServices.LaunchOptions.Set(card.Info.Id, options);
            card.LaunchOptions = options;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = $"Couldn't save the launch options: {Helpers.ScreenText.Clean(ex.Message)}";
        }
    }

    /// <summary>Adds one option (e.g. from a suggestion) to the game's launch options, if it isn't there yet.</summary>
    public void AddLaunchOption(GameCardViewModel card, string option)
    {
        var current = card.LaunchOptions.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (current.Contains(option, StringComparer.OrdinalIgnoreCase)) return;
        SetLaunchOptions(card, string.Join(' ', current.Append(option)));
    }

    private async Task<InstallResult?> RunGameUpdateAsync(GameCardViewModel card, Func<IProgress<string>, Task<InstallResult>> work)
    {
        if (IsBusy) return null;
        IsBusy = true;
        BusyGameId = card.Info.Id;
        try
        {
            var result = await work(new Progress<string>(s => StatusText = s));
            RefreshCard(card.Info.Id);
            StatusText = result.Success ? result.Message : string.Empty;
            return result;
        }
        finally
        {
            IsBusy = false;
            BusyGameId = null;
        }
    }

    /// <summary>
    /// Uninstalls, then records the result in the game's history (it outlasts OptiScaler's own record).
    /// <paramref name="removeChanged"/>: also remove files that changed and restore the originals.
    /// </summary>
    public async Task<InstallResult?> UninstallOptiScalerAsync(GameCardViewModel card, bool removeChanged = false)
    {
        var version = card.InstalledText;
        var result = await RunInstallAsync(card, new InstallPlan
        {
            Operation = InstallOperation.Uninstall,
            GameId = card.Info.Id,
            GameName = card.Name,
            TargetDir = card.Info.TargetDir!,
            RemoveChanged = removeChanged,
            // OptiScaler.ini is saved here before it's removed, for "Restore my previous OptiScaler settings".
            SettingsFolder = SavedSettings.FolderFor(AppServices.DataDir, card.Name)
        }, "Removing OptiScaler…");
        if (result is not null && !result.PermissionRefused)
        {
            var left = result.Remaining.Concat(result.KeptChanged.Select(k => $"{Path.Combine(card.Info.TargetDir!, k)}: changed since the install, left in place"));
            AppServices.History.Add(card.Info.Id,
                result.FolderRestored ? $"Uninstalled {version.Replace(" installed as", ", loaded as")}: the folder is back to how it was"
                    : result.Success ? $"Uninstalled {version.Replace(" installed as", ", loaded as")}, with files left in place" : "Uninstall didn't finish",
                string.Join("\n", left.Prepend(result.Message)));
            RefreshCardNow(card.Info.Id);
        }
        return result;
    }

    /// <summary>"Remove what Upshift added" when its record is missing or damaged: only what the user ticked.</summary>
    public async Task<InstallResult?> RemoveWithoutRecordAsync(GameCardViewModel card, List<string> paths, List<RestoreJob> backups)
    {
        var result = await RunInstallAsync(card, new InstallPlan
        {
            Operation = InstallOperation.RemoveWithoutRecord, GameId = card.Info.Id, GameName = card.Name, TargetDir = card.Info.TargetDir!,
            RemovePaths = paths, RestoreBackups = backups
        }, "Removing OptiScaler's files…");
        if (result is not null && !result.PermissionRefused)
        {
            AppServices.History.Add(card.Info.Id, $"Removed {paths.Count} OptiScaler item(s) without Upshift's record" + (backups.Count > 0 ? $", {backups.Count} original(s) restored" : ""),
                string.Join("\n", paths.Concat(result.Remaining).Prepend(result.Message)));
            RefreshCardNow(card.Info.Id);
        }
        return result;
    }

    /// <summary>Rebuilds one card (after its history changed outside an install).</summary>
    public void RefreshCardNow(string gameId) => RefreshCard(gameId);

    private async Task<InstallResult?> RunInstallAsync(GameCardViewModel card, InstallPlan plan, string busyText)
    {
        if (IsBusy || card.Info.TargetDir is null) return null;
        IsBusy = true;
        BusyGameId = card.Info.Id;
        StatusText = busyText;
        try
        {
            var result = await InstallRunner.RunAsync(plan);
            // Badge, filter and details pick up the change straight away.
            await AppServices.Library.ReanalyzeAsync(card.Info.Id);
            RefreshCard(card.Info.Id);
            StatusText = result.Success ? result.Message : string.Empty;
            return result;
        }
        finally
        {
            IsBusy = false;
            BusyGameId = null;
        }
    }

    /// <summary>Uses the exe the user picked as the game's main exe. It has to be inside the game's folder.</summary>
    public async Task ChangeExeAsync(GameCardViewModel card, string exePath)
    {
        var inside = Core.Util.PathUtil.IsSameOrInside(Core.Util.PathUtil.Normalize(exePath), Core.Util.PathUtil.Normalize(card.Info.InstallDir));
        if (!inside)
        {
            StatusText = "Pick an .exe inside the game's own folder.";
            return;
        }
        await ApplyExeAsync(card, exePath);
    }

    /// <summary>Goes back to the automatically picked exe.</summary>
    public Task UseAutomaticExeAsync(GameCardViewModel card) => ApplyExeAsync(card, null);

    private async Task ApplyExeAsync(GameCardViewModel card, string? exePath)
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "Checking the game again…";
        try
        {
            await StopBackgroundLookupsAsync();
            if (await AppServices.Library.SetExeOverrideAsync(card.Info.Id, exePath) is not null)
                RefreshCard(card.Info.Id); // keeps the same game selected
            StatusText = string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = $"Couldn't save that choice: {Helpers.ScreenText.Clean(ex.Message)}";
        }
        finally
        {
            IsBusy = false;
            StartBackgroundLookups();
        }
    }

    /// <summary>
    /// Fills in missing cover art, then gets each game's PCGamingWiki entry (cached for 30 days).
    /// Results appear on their cards as they arrive; being offline just means nothing happens.
    /// </summary>
    private void StartBackgroundLookups()
    {
        _artCts?.Cancel();
        var cts = new CancellationTokenSource();
        _artCts = cts;
        var previous = _artTask;

        _artTask = Task.Run(async () =>
        {
            if (previous is not null)
            {
                try { await previous; } catch { /* already reported nothing; it's only cover art */ }
            }
            try
            {
                await AppServices.Library.FillArtworkAsync(AppServices.Artwork, AppServices.Catalog.ArtworkSources,
                    game => _dispatcher.TryEnqueue(() => _all.FirstOrDefault(c => c.Info.Id == game.Id)?.RefreshArtwork()),
                    cts.Token);
                // Cards without a cached answer say "Checking…" until theirs arrives.
                _dispatcher.TryEnqueue(() =>
                {
                    foreach (var card in _all.Where(c => AppServices.WikiCache.Get(c.Info.Id) is null)) card.ApplyWiki(null, checking: true);
                });
                await AppServices.Library.FillWikiAsync(AppServices.WikiClient, AppServices.WikiCache, AppServices.Catalog.PcGamingWiki,
                    (game, entry) => _dispatcher.TryEnqueue(() =>
                    {
                        var card = _all.FirstOrDefault(c => c.Info.Id == game.Id);
                        card?.ApplyWiki(entry);
                        card?.RefreshEngine();
                    }),
                    cts.Token);

                // OptiScaler wiki: the Compatibility List and matched games' pages, refreshed weekly.
                await AppServices.Suggestions.RefreshAsync(AppServices.Library.Current, cts.Token);
                _dispatcher.TryEnqueue(() =>
                {
                    foreach (var card in _all) card.RefreshSuggestions();
                    if (FilterIndex == 4) ReapplyFilterInPlace();
                });
            }
            catch (OperationCanceledException) { }
            catch (Exception) { /* cover art, wiki data and suggestions are nice-to-haves; never let them disturb the Library */ }
        });
    }

    private async Task StopBackgroundLookupsAsync()
    {
        _artCts?.Cancel();
        if (_artTask is not null)
        {
            try { await _artTask; } catch { }
        }
    }

    private void SetGames(IReadOnlyList<GameInfo> games)
    {
        var selectedId = Selected?.Info.Id;
        _all.Clear();
        _all.AddRange(games.Where(g => !IsHidden(g.Id)).Select(g => new GameCardViewModel(g)));
        SearchPlaceholder = _all.Count == 1 ? "Search 1 game" : $"Search {_all.Count} games";
        ApplyFilter();
        Selected = selectedId is null ? null : _all.FirstOrDefault(g => g.Info.Id == selectedId);
        RefreshDlssNotice();
        RefreshUpscalerFilter();
    }

    private void ApplyFilter()
    {
        var visible = _all.Where(Matches);
        Games.Clear();
        foreach (var g in visible) Games.Add(g);
        GameCount = Games.Count;
    }

    /// <summary>
    /// Brings the shown cards in line with the filter without clearing the list: cards that stopped matching leave,
    /// cards that started matching come in at their place, and everything else (and the scroll position) stays.
    /// </summary>
    private void ReapplyFilterInPlace()
    {
        var wanted = _all.Where(Matches).ToList();
        for (var i = Games.Count - 1; i >= 0; i--)
            if (!wanted.Contains(Games[i])) Games.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
            if (!Games.Contains(wanted[i])) Games.Insert(Math.Min(i, Games.Count), wanted[i]);
        GameCount = Games.Count;
    }

    /// <summary>True when the card passes the search box and the selected filter.</summary>
    private bool Matches(GameCardViewModel g)
    {
        var query = SearchText.Trim();
        return (query.Length == 0 || g.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
               && FilterIndex switch
               {
                   1 => g.HasUpscalers,
                   2 => g.Info.HasOptiScaler,
                   3 => g.HasAntiCheat,
                   4 => g.HasWikiSuggestions,
                   5 => g.HasUpdate,
                   6 => g.HasUpscalerUpdate,
                   _ => true
               };
    }

    /// <summary>
    /// Rebuilds one game's card from the library after something changed that game (an install, uninstall, settings
    /// change or update) and swaps it in at the same place. The rest of the list, its scroll position and the
    /// selection stay as they are; the card only leaves the list if it no longer passes the filter.
    /// </summary>
    private void RefreshCard(string gameId)
    {
        var index = _all.FindIndex(c => c.Info.Id == gameId);
        var info = AppServices.Library.Current.FirstOrDefault(g => g.Id == gameId);
        if (index < 0 || info is null) return;

        var wasSelected = Selected?.Info.Id == gameId;
        var old = _all[index];
        var card = new GameCardViewModel(info);
        _all[index] = card;

        var shown = Games.IndexOf(old);
        if (shown >= 0)
        {
            if (Matches(card)) Games[shown] = card;
            else Games.RemoveAt(shown);
        }
        else if (Matches(card))
        {
            // Back into the filtered list, in library order.
            var position = _all.Take(index).Count(c => Games.Contains(c));
            Games.Insert(position, card);
        }
        GameCount = Games.Count;
        if (wasSelected) Selected = card;
        RefreshDlssNotice();
        RefreshUpscalerFilter();
    }

    /// <summary>Raised after a full rescan rebuilt the list, so the page can scroll back to the selected game.</summary>
    public event Action? ScrollToSelectedRequested;
}
