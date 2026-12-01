using Upshift.Core.Catalog;
using Upshift.Core.Components;
using Upshift.Core.Install;
using Upshift.Core.Models;

namespace Upshift.App.Services;

/// <summary>A game with an OptiScaler from this app that a newer release on the user's channel can replace.</summary>
public sealed record GameUpdateCandidate(GameInfo Game, string Installed, string Target, string? ComponentId = null)
{
    /// <summary>"v0.9.3 → v0.9.4", or test build dates.</summary>
    public string Text => $"{GameUpdates.VersionText(ComponentId, Installed)} → {GameUpdates.VersionText(ComponentId, Target)}";
}

/// <summary>
/// Updating, undoing and repairing OptiScaler in games, shared by the Library and the Updates page, plus the
/// start-up update check. Every change goes through InstallRunner (UAC when the folder needs it), one at a time.
/// </summary>
public static class GameUpdates
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Raised on the calling thread after a game folder changed, so pages can rebuild their cards.</summary>
    /// <remarks>The argument is the game's id: only that game's card needs rebuilding.</remarks>
    public static event Action<string>? LibraryChanged;

    /// <summary>Every card rebuilds (a setting changed what cards show, e.g. AMDNR as the route on Radeon cards).</summary>
    public static void RefreshAllCards()
    {
        foreach (var game in AppServices.Library.Current) LibraryChanged?.Invoke(game.Id);
    }

    public static bool IsBusy => Gate.CurrentCount == 0;

    /// <summary>The game being updated, undone or repaired right now (Play is off for it meanwhile).</summary>
    public static string? BusyGameId { get; private set; }

    /// <summary>Raised on the calling thread when BusyGameId changes.</summary>
    public static event Action? BusyChanged;

    /// <summary>The catalog component installed in a game: regular OptiScaler, or a DLSS 5 build.</summary>
    public static CatalogComponent ComponentFor(string? componentId) =>
        AppServices.Catalog.Components.Concat(AppServices.Catalog.TestBuilds).FirstOrDefault(c => c.Id == componentId) ?? AppServices.OptiScaler;

    /// <summary>The OptiScaler test build component (the official nightly builds), or null when the catalog has none.</summary>
    public static CatalogComponent? TestBuild => AppServices.Catalog.TestBuilds.FirstOrDefault(c => c.TestBuildOf == AppServices.OptiScaler.Id);

    /// <summary>"v0.9.4", or "Test build (23 Oct 2026)" for a nightly.</summary>
    public static string VersionText(string? componentId, string? version) =>
        version is null ? "" : ComponentFor(componentId).TestBuildOf is not null ? OptiScalerOptions.TestBuildLabel(version) : version;

    /// <summary>Games whose OptiScaler is a test build.</summary>
    public static List<GameInfo> GamesOnTestBuild() => TestBuild is { } t ? GamesOnComponent(t.Id) : new();

    /// <summary>
    /// Games that can move to the test build: regular OptiScaler installed by Upshift (not a DLSS 5 build), no anti-cheat.
    /// </summary>
    public static List<GameInfo> GamesForTestBuild() =>
        AppServices.Library.Current
            .Where(g => !g.HasAntiCheat && g.TargetDir is not null && Core.Store.ForeignSetups.Find(g.TargetDir).Count == 0
                        && OptiScalerInstaller.ReadManifest(g.TargetDir) is { Removed: false, Switch: null } m && m.ComponentId == AppServices.OptiScaler.Id)
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>Moves a game to the newest test build: a normal update (settings kept, "Undo last update" possible).</summary>
    public static Task<InstallResult> InstallTestBuildAsync(GameInfo game, IProgress<string>? progress)
    {
        if (TestBuild is not { } test || AppServices.Updates.Target(test) is not { } newest)
            return Task.FromResult(Fail("No test build is known yet. Press Check now on the Updates page."));
        return UpdateAsync(game, newest.Tag, progress, to: test);
    }

    /// <summary>
    /// Back to the stable release from a test build: "Undo last update" when the last update came from it (exact),
    /// otherwise an update to it that keeps the settings.
    /// </summary>
    public static async Task<InstallResult> BackToStableAsync(GameInfo game, IProgress<string>? progress)
    {
        var stable = AppServices.Updates.Status(AppServices.OptiScaler.Id).Stable?.Tag ?? AppServices.OptiScaler.PinnedVersion;
        if (stable is null) return Fail("The stable OptiScaler version isn't known.");
        if (game.TargetDir is { } dir && OptiScalerInstaller.ReadManifest(dir) is { LastUpdate: { FromVersion: { } from, UndoFolder: { } undo } }
            && from == stable && Directory.Exists(Path.Combine(dir, undo)))
            return await UndoAsync(game, progress);
        return await UpdateAsync(game, stable, progress, to: AppServices.OptiScaler);
    }

    /// <summary>
    /// The release to update an install to: the user's channel (Stable or Beta) for the build that's installed
    /// (OptiScaler, OptiScaler DLSSNR or AMD-NR), when it's later than the installed version and has a file to
    /// download. Null when there's nothing newer.
    /// </summary>
    public static string? TargetFor(string? installedVersion, string? componentId = null)
    {
        var component = ComponentFor(componentId);
        if (AppServices.Updates.Target(component) is not { } target || !ComponentStore.IsDownloadable(component, target)) return null;
        return AppServices.Updates.IsNewer(component, target.Tag, installedVersion) ? target.Tag : null;
    }

    /// <summary>Games that can be updated, whichever build they use. Games with anti-cheat never are.</summary>
    public static List<GameUpdateCandidate> Candidates() =>
        AppServices.Library.Current
            .Where(g => !g.HasAntiCheat && g.TargetDir is not null && Core.Store.ForeignSetups.Find(g.TargetDir).Count == 0)
            .Select(g => (Game: g, Manifest: OptiScalerInstaller.ReadManifest(g.TargetDir!)))
            .Where(x => x.Manifest is { Removed: false } m && !HelixSr3.IsScaler(m) && ComponentFor(m.ComponentId).Installable)
            .Select(x => TargetFor(x.Manifest!.Version, x.Manifest.ComponentId) is { } target
                ? new GameUpdateCandidate(x.Game, x.Manifest!.Version ?? "unknown", target, x.Manifest.ComponentId) : null)
            .OfType<GameUpdateCandidate>()
            .OrderBy(c => c.Game.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>
    /// AMD-NR's danielblnc runtime for a release (the component grouped with it), downloaded when needed: the one
    /// with the same tag, or the catalog's pinned one when that release has none. Null for other builds.
    /// </summary>
    private static async Task<CachedComponent?> RuntimeForAsync(CatalogComponent component, string version, IProgress<string>? progress)
    {
        var runtime = AppServices.Catalog.Components.FirstOrDefault(c => c.GroupWith == component.Id && c.Kind == "runtime");
        if (runtime is null) return null;
        try { return await AppServices.Components.EnsureAsync(runtime, version, progress, CancellationToken.None); }
        catch (ComponentDownloadException) when (runtime.PinnedVersion is { } pinned && pinned != version)
        {
            return await AppServices.Components.EnsureAsync(runtime, pinned, progress, CancellationToken.None);
        }
    }

    /// <summary>Downloads the release (and the installed one, whose OptiScaler.ini gives the old defaults), then updates.</summary>
    public static Task<InstallResult> UpdateAsync(GameInfo game, string version, IProgress<string>? progress, CatalogComponent? to = null) =>
        RunAsync(game, progress, async manifest =>
        {
            if (game.HasAntiCheat) return Fail("Installs are blocked for games with anti-cheat.");
            if (Core.Store.ForeignSetups.Blocker(game.TargetDir) is { } foreign) return Fail(foreign);
            if (HelixSr3.IsScaler(manifest)) return Fail("This game uses HelixSR Scaler: HelixSR's setup brings its updates. Switch back to update OptiScaler.");
            var component = ComponentFor(manifest.ComponentId);
            var into = to ?? component;   // a test build, or back from one, is an update to another component
            var installed = manifest.Version;
            var target = await AppServices.Components.EnsureAsync(into, version, progress, CancellationToken.None,
                keep: installed is null || into != component ? null : new[] { installed });

            CachedComponent? old = null;
            if (installed is not null)
            {
                try { old = await AppServices.Components.EnsureAsync(component, installed, progress, CancellationToken.None, keep: new[] { version }); }
                catch (ComponentDownloadException) { /* the ini merge then carries over only this app's recorded changes */ }
            }
            var runtime = await RuntimeForAsync(into, version, progress);

            // Upscaler Store add-ons (ANR…) come out first and go back in afterwards, where the new OptiScaler can still take them.
            var (anr, anrFailed) = await StoreService.TakeOutAsync(game, manifest, progress);
            if (anrFailed is not null) return anrFailed;
            progress?.Report($"Updating {component.Name} in {game.Name} to {VersionText(into.Id, version)}…");
            var updated = await InstallRunner.RunAsync(new InstallPlan
            {
                Operation = InstallOperation.Update,
                GameId = game.Id,
                GameName = game.Name,
                TargetDir = game.TargetDir!,
                SourceDir = target.Folder,
                OldSourceDir = old?.Folder,
                ExtraSourceDir = runtime?.Folder,
                ComponentId = into.Id,
                ComponentName = into.Name,
                Version = version
            });
            if (await StoreService.PutBackAsync(game, anr, progress) is { } anrNote) updated.Message = $"{updated.Message} {anrNote}".Trim();
            return updated;
        });

    /// <summary>
    /// Switches the game's regular OptiScaler to the DLSS 5 build for this card (DLSSNR for NVIDIA, AMD-NR for AMD):
    /// downloads it (and AMD-NR's runtime), keeps the user's OptiScaler.ini settings like an update, copies in the
    /// user's DLSS 5 file for NVIDIA, sets the runtime for AMD, and saves an exact return point for "Switch back".
    /// </summary>
    public static Task<InstallResult> SwitchToDlss5Async(GameInfo game, NeuralBackend backend, NeuralRuntime? runtime, IProgress<string>? progress,
        IReadOnlyList<IniSetting>? carried = null) =>
        RunAsync(game, progress, async manifest =>
        {
            if (game.HasAntiCheat) return Fail("Installs are blocked for games with anti-cheat.");
            if (Core.Store.ForeignSetups.Blocker(game.TargetDir) is { } foreign) return Fail(foreign);
            if (AppServices.PretendGpu is not null) return Fail("A pretend graphics card is set in Settings, so nothing is installed. Turn it off first.");
            if (manifest.Switch is not null) return Fail("This game already uses a DLSS 5 build.");
            var fork = ComponentFor(backend.ComponentId);
            if (fork.PinnedVersion is not { } version) return Fail($"The catalog has no tested version of {fork.Name}.");

            string? userFile = null;
            if (backend.NeedsNvidiaDll)
            {
                userFile = AppServices.UserFiles.Get(Core.UserFiles.UserFileKind.DlssNr)?.Path;
                if (userFile is null) return Fail("Add your DLSS 5 file (nvngx_dlssnr.dll) in Settings > Optional files you supply first.");
            }

            var target = await AppServices.Components.EnsureAsync(fork, version, progress, CancellationToken.None);
            CachedComponent? old = null;
            if (manifest.Version is { } installed)
            {
                try { old = await AppServices.Components.EnsureAsync(ComponentFor(manifest.ComponentId), installed, progress, CancellationToken.None); }
                catch (ComponentDownloadException) { }
            }
            var runtimeFiles = await RuntimeForAsync(fork, version, progress);
            if ((await StoreService.TakeOutAsync(game, manifest, progress)).Failed is { } anrFailed) return anrFailed;

            progress?.Report($"Switching {game.Name} to {fork.Name}…");
            return await InstallRunner.RunAsync(new InstallPlan
            {
                Operation = InstallOperation.SwitchBuild,
                GameId = game.Id,
                GameName = game.Name,
                TargetDir = game.TargetDir!,
                SourceDir = target.Folder,
                OldSourceDir = old?.Folder,
                ExtraSourceDir = runtimeFiles?.Folder,
                ComponentId = fork.Id,
                ComponentName = fork.Name,
                Version = version,
                AddFileFrom = userFile,
                AddFileAs = userFile is null ? null : Dlss5.NvidiaFileName,
                KeepOldFiles = fork.Overlay,
                IniSettings = SwitchSettings(target.Folder, runtime, carried)
            });
        });

    /// <summary>
    /// HelixSR 3 in this game: switches Upshift's OptiScaler to the HelixSR Scaler package built by HelixSR's setup (the same
    /// switch as the DLSS 5 build: an exact return point, Switch back restores it), with the mode's OptiScaler.ini values. A
    /// game already on HelixSR Scaler only gets the mode's values. FSR 4 settings of Upshift's OptiScaler don't apply there.
    /// </summary>
    public static Task<InstallResult> SwitchToHelixSrAsync(GameInfo game, string mode, IProgress<string>? progress) =>
        RunAsync(game, progress, async manifest =>
        {
            if (game.HasAntiCheat) return Fail("Installs are blocked for games with anti-cheat.");
            if (Core.Store.ForeignSetups.Blocker(game.TargetDir) is { } foreign) return Fail(foreign);
            if (AppServices.PretendGpu is not null) return Fail("A pretend graphics card is set in Settings, so nothing is installed. Turn it off first.");
            if (HelixSr3.Installed(AppServices.DataDir) is not { } helix) return Fail("Set HelixSR up first (Store > HelixSR).");
            if (mode == HelixSr3.PresetK && !HelixSr3.HasPresetK(AppServices.DataDir))
                return Fail("Preset K wasn't built by HelixSR's setup. Run the setup again with Preset K ticked (Store > HelixSR).");
            if (HelixSr3.IsScaler(manifest))
                return await InstallRunner.RunAsync(new InstallPlan
                {
                    Operation = InstallOperation.Configure, GameId = game.Id, GameName = game.Name, TargetDir = game.TargetDir!,
                    IniSettings = HelixSr3.IniFor(mode)
                });
            if (manifest.Switch is not null) return Fail("This game uses a DLSS 5 build. Switch it back first.");
            if ((await StoreService.TakeOutAsync(game, manifest, progress)).Failed is { } storeFailed) return storeFailed;
            CachedComponent? old = null;
            if (manifest.Version is { } installed)
            {
                try { old = await AppServices.Components.EnsureAsync(ComponentFor(manifest.ComponentId), installed, progress, CancellationToken.None); }
                catch (ComponentDownloadException) { }
            }
            progress?.Report($"Switching {game.Name} to HelixSR Scaler…");
            return await InstallRunner.RunAsync(new InstallPlan
            {
                Operation = InstallOperation.SwitchBuild,
                GameId = game.Id,
                GameName = game.Name,
                TargetDir = game.TargetDir!,
                SourceDir = HelixSr3.ScalerDir(AppServices.DataDir),
                OldSourceDir = old?.Folder,
                ComponentId = HelixSr3.ScalerComponentId,
                ComponentName = HelixSr3.ScalerName,
                Version = helix.Version,
                IniSettings = HelixSr3.IniFor(mode)
            });
        });

    /// <summary>
    /// The settings a switch writes: AMD-NR's runtime (asked on first launch unless set; preselected for the card), and
    /// DLSS 5 settings carried from a replaced build, each only when the new build's ini has that key.
    /// </summary>
    private static List<IniSetting> SwitchSettings(string sourceFolder, NeuralRuntime? runtime, IReadOnlyList<IniSetting>? carried)
    {
        var settings = new List<IniSetting>();
        if (runtime?.IniValue is { } value) settings.Add(new(Dlss5.Section, "NrBackend", value));
        if (carried is { Count: > 0 } && File.Exists(Path.Combine(sourceFolder, "OptiScaler.ini")))
        {
            var shipped = IniFile.Load(Path.Combine(sourceFolder, "OptiScaler.ini"));
            settings.AddRange(carried.Where(c => shipped.Get(c.Section, c.Key) is not null));
        }
        return settings;
    }

    /// <summary>Returns the game to the regular OptiScaler it had before the switch, keeping settings changed since.</summary>
    public static Task<InstallResult> SwitchBackAsync(GameInfo game, IProgress<string>? progress) =>
        RunAsync(game, progress, manifest =>
        {
            if (manifest.Switch is null) return Task.FromResult(Fail("This game isn't using a DLSS 5 build."));
            progress?.Report($"Switching {game.Name} back to OptiScaler {manifest.Switch.FromVersion}…");
            return InstallRunner.RunAsync(new InstallPlan
            {
                Operation = InstallOperation.SwitchBack,
                GameId = game.Id,
                GameName = game.Name,
                TargetDir = game.TargetDir!
            });
        });

    /// <summary>Games where Upshift installed this component (e.g. a DLSS 5 build that was replaced).</summary>
    public static List<GameInfo> GamesOnComponent(string componentId) =>
        AppServices.Library.Current
            .Where(g => g.TargetDir is not null && OptiScalerInstaller.ReadManifest(g.TargetDir) is { Removed: false } m && m.ComponentId == componentId)
            .ToList();

    /// <summary>
    /// Moves a game from a DLSS 5 build Upshift replaced (Dagherbou's) to the one that replaced it: switch back to the
    /// regular OptiScaler (restored exactly), then switch to the new build, carrying the DLSS 5 settings the game had
    /// (the regular build has no [DlssNr] section, so switching back alone would drop them).
    /// </summary>
    public static async Task<InstallResult> MoveDlss5BuildAsync(GameInfo game, NeuralBackend backend, IProgress<string>? progress)
    {
        if (game.TargetDir is not { } dir) return Fail("OptiScaler isn't installed in this game by this app.");
        var carried = new List<IniSetting>();
        try
        {
            var iniPath = Path.Combine(dir, "OptiScaler.ini");
            if (File.Exists(iniPath))
            {
                var ini = IniFile.Load(iniPath);
                foreach (var key in Dlss5.CarriedKeys)
                    if (ini.Get(Dlss5.Section, key) is { } value && !string.Equals(value.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
                        carried.Add(new IniSetting(Dlss5.Section, key, value.Trim()));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var back = await SwitchBackAsync(game, progress);
        if (!back.Success) return back;
        return await SwitchToDlss5Async(game, backend, null, progress, carried);
    }

    /// <summary>Games whose folder has the user's DLSS 5 file from Upshift (a DLSS 5 build switched in).</summary>
    public static List<GameInfo> GamesUsingDlss5File() =>
        AppServices.Library.Current
            .Where(g => g.TargetDir is not null && OptiScalerInstaller.ReadManifest(g.TargetDir) is { Removed: false } m
                        && m.Added.Concat(m.Replaced).Any(f => f.Path.Equals(Dlss5.NvidiaFileName, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public static Task<InstallResult> UndoAsync(GameInfo game, IProgress<string>? progress) =>
        RunAsync(game, progress, async manifest =>
        {
            progress?.Report($"Putting back OptiScaler {manifest.LastUpdate?.FromVersion} in {game.Name}…");
            var model = Fsr4ModelOf(game);
            if ((await StoreService.TakeOutAsync(game, manifest, progress)).Failed is { } anrFailed) return anrFailed;
            var result = await InstallRunner.RunAsync(new InstallPlan
            {
                Operation = InstallOperation.UndoUpdate,
                GameId = game.Id,
                GameName = game.Name,
                TargetDir = game.TargetDir!
            });
            if (result.Success) await KeepFsr4ModelAsync(game, model);
            return result;
        });

    /// <summary>The game's FSR 4 model value in its OptiScaler.ini, or null when it has none.</summary>
    private static string? Fsr4ModelOf(GameInfo game)
    {
        try
        {
            var path = Path.Combine(game.TargetDir!, "OptiScaler.ini");
            return File.Exists(path) && IniFile.Load(path) is var ini && Fsr4Models.Supported(ini) ? ini.Get(Fsr4Models.Section, Fsr4Models.Key)?.Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Undo puts back the files from before the last update, OptiScaler.ini included: the game's FSR 4 model is then written
    /// back when the restored ini has the setting and a different value. A change of its own, recorded like any other.
    /// </summary>
    private static async Task KeepFsr4ModelAsync(GameInfo game, string? model)
    {
        if (model is null || Fsr4ModelOf(game) is not { } now || string.Equals(now, model, StringComparison.OrdinalIgnoreCase)) return;
        await InstallRunner.RunAsync(new InstallPlan
        {
            Operation = InstallOperation.Configure, GameId = game.Id, GameName = game.Name, TargetDir = game.TargetDir!,
            IniSettings = Fsr4Models.Settings(model)
        });
    }

    /// <summary>Reinstalls the files of the installed version (downloading it again if needed), keeping the settings.</summary>
    public static Task<InstallResult> RepairAsync(GameInfo game, IProgress<string>? progress) =>
        RunAsync(game, progress, async manifest =>
        {
            if (game.HasAntiCheat) return Fail("Installs are blocked for games with anti-cheat.");
            if (Core.Store.ForeignSetups.Blocker(game.TargetDir) is { } foreign) return Fail(foreign);
            if (HelixSr3.IsScaler(manifest)) return Fail("Repair isn't available for HelixSR Scaler. Switch back, then pick the HelixSR mode again.");
            if (manifest.Version is not { } version) return Fail("The install record doesn't say which version is installed.");
            var component = ComponentFor(manifest.ComponentId);
            var source = await AppServices.Components.EnsureAsync(component, version, progress, CancellationToken.None);
            // An overlay build (the DLSS 5 build) sits on the regular release it was switched from, which has the other files.
            CachedComponent? under = null;
            if (component.Overlay && manifest.Switch is { FromVersion: { } fromVersion } from)
                under = await AppServices.Components.EnsureAsync(ComponentFor(from.FromComponentId), fromVersion, progress, CancellationToken.None);
            progress?.Report($"Repairing OptiScaler in {game.Name}…");
            return await InstallRunner.RunAsync(new InstallPlan
            {
                Operation = InstallOperation.Repair,
                GameId = game.Id,
                GameName = game.Name,
                TargetDir = game.TargetDir!,
                SourceDir = source.Folder,
                ExtraSourceDir = under?.Folder,
                ComponentId = manifest.ComponentId,
                Version = version
            });
        });

    private static Task<InstallResult> RunAsync(GameInfo game, IProgress<string>? progress, Func<InstallManifest, Task<InstallResult>> work)
    {
        if (game.TargetDir is null || OptiScalerInstaller.ReadManifest(game.TargetDir) is not { Removed: false } manifest)
            return Task.FromResult(Fail("OptiScaler isn't installed in this game by this app."));
        return RunExclusiveAsync(game, () => work(manifest));
    }

    /// <summary>
    /// Runs one change to a game folder, never two at once: Play is off for the game meanwhile, and the game is
    /// looked at again afterwards. Download problems come back as a failed result.
    /// </summary>
    public static async Task<InstallResult> RunExclusiveAsync(GameInfo game, Func<Task<InstallResult>> work)
    {
        if (!await Gate.WaitAsync(0)) return Fail("Another install or update is still running.");
        BusyGameId = game.Id;
        BusyChanged?.Invoke();
        try
        {
            InstallResult result;
            try { result = await work(); }
            catch (ComponentDownloadException ex) { result = Fail(Helpers.ScreenText.Clean(ex.Message)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                result = Fail(Helpers.ScreenText.Clean(ex.Message));
            }
            await AppServices.Library.ReanalyzeAsync(game.Id);
            LibraryChanged?.Invoke(game.Id);
            return result;
        }
        finally
        {
            BusyGameId = null;
            Gate.Release();
            BusyChanged?.Invoke();
        }
    }

    private static InstallResult Fail(string message) => new() { Message = message };

    // ---------------- start-up ----------------

    /// <summary>
    /// At start-up: the online catalog (Upshift's on GitHub, or the "catalogUrl" address), used from the next start when
    /// it's valid and newer; then, when automatic checks are on and the last one was 6 or more hours ago, a release check
    /// and downloads for components set to "Keep updated". Offline just means nothing new (the built-in catalog stays).
    /// </summary>
    public static async Task StartupAsync()
    {
        try
        {
            var settings = AppServices.Settings.Current;
            var status = await RemoteCatalog.RefreshAsync(AppServices.DataDir, settings.EffectiveCatalogUrl, AppServices.BuiltInCatalog, AppInfo.UserAgent, CancellationToken.None);
            // Upshift's own catalog only needs a mention when it's actually in use; a custom address always gets its status.
            if (!string.IsNullOrWhiteSpace(settings.CatalogUrl) || AppServices.UsingRemoteCatalog) AppServices.CatalogStatus = status;

            if (!AppServices.Updates.AutoCheckDue) return;
            await AppServices.Updates.CheckAsync(CancellationToken.None);
            await AppServices.Updates.DownloadKeptUpdatedAsync(CancellationToken.None);
        }
        catch (Exception) { /* update checks are never allowed to disturb the app */ }
    }
}
