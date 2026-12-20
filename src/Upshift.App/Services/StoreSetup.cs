using System.Text.Json;
using Upshift.App.ViewModels;
using Upshift.Core.Install;
using Upshift.Core.Models;
using Upshift.Core.Store;

namespace Upshift.App.Services;

/// <summary>
/// "Add to a game" for an installable Store entry, explained and fixed: a checklist of what the entry needs on this PC (ANR
/// turned on, OptiScaler downloaded, test builds allowed, the entry downloaded, your own file chosen), then each game's status
/// ("Ready", "Needs OptiScaler test build", "Anti-cheat: blocked"…). Set up does a game's missing steps in order, after one
/// confirmation: the switches it needs, OptiScaler (Stable, with the usual backups), the move to the test build, then the
/// entry. What Set up did is recorded (data\store\setups.json), so Undo reverses all of it.
/// </summary>
public static class StoreSetup
{
    public enum GameKind { Ready, SetUp, Blocked, Added }

    /// <summary>A game's status for the entry, and for SetUp the steps Set up would do.</summary>
    public sealed record GameState(GameInfo Game, string Status, GameKind Kind, List<string> Steps);

    private static bool NeedsOptiScaler(StoreEntry e) => Requires(e).Any(v => v is "OptiScaler from Upshift" or "OptiScaler test build")
        || StoreDeps(e).Any(id => id is "optiscaler" or "optiscaler-test-builds");
    private static bool NeedsTestBuild(StoreEntry e) => Requires(e).Contains("OptiScaler test build") || StoreDeps(e).Contains("optiscaler-test-builds");
    private static IEnumerable<string> StoreDeps(StoreEntry e) => StoreNeeds.For(e).Where(n => n.Kind == "store" && n.AppliesTo(AppServices.Gpu)).Select(n => n.Value);

    /// <summary>Add-ons from the Store that must be in the game first (a recipe's store: needs).</summary>
    private static List<StoreEntry> RecipeDeps(StoreEntry e) =>
        StoreDeps(e).Select(id => StoreService.Store.Find(id)).OfType<StoreEntry>().Where(d => d.Installable && d.Type != StoreTypes.AuthorSetup).ToList();
    private static IEnumerable<string> Requires(StoreEntry e) => (e.Recipe ?? new()).Where(s => s.Type == "requires").SelectMany(s => s.Values ?? new());
    private static bool IsAnr(StoreEntry e) => e.Id == Anr.ComponentId;

    // ---------------- each game ----------------

    public static GameState ForGame(StoreEntry e, GameInfo g)
    {
        if (StoreService.InGame(g, e.Id) is { } installed)
            return new GameState(g, $"Added · {installed.Version}".TrimEnd(' ', '·'), GameKind.Added, new());
        GameState Blocked(string why) => new(g, why, GameKind.Blocked, new());
        if (e.Games is { Count: > 0 } && !StoreGames.Matches(e, g)) return Blocked("Made for other games");
        if (g.HasAntiCheat) return Blocked("Anti-cheat: blocked");
        if (g.TargetDir is null) return Blocked("The game's folder isn't known");
        if (StoreService.ForeignSetupsIn(g) is { Count: > 0 } foreign) return Blocked($"Set up by {ForeignSetups.Names(foreign)}: remove it there first");
        if (e.Type == StoreTypes.AuthorSetup && AuthorSetup.Blocked(AppServices.DataDir).TryGetValue(e.Id, out var unsafeWhy)) return Blocked($"Can't be managed safely on this PC: {unsafeWhy}");
        if (!StoreCatalog.FitsGpu(e, AppServices.Gpu)) return Blocked("Not for this graphics card");
        if (!StoreCatalog.FitsApi(e, g.Api)) return Blocked($"Not {string.Join(" / ", e.Apis.Select(ApiName))}");
        if ((e.GameNeeds ?? new()).Contains("dlss-fg") && !HasDlssFrameGeneration(g)) return Blocked("Game has no DLSS frame generation");
        foreach (var need in StoreNeeds.For(e).Where(n => n.Kind == "game" && n.AppliesTo(AppServices.Gpu)))
        {
            var req = StoreNeeds.GameNeed(need.Value)!;
            if (req.DlssFg && !HasDlssFrameGeneration(g)) return Blocked("Game has no DLSS frame generation");
            if (req.Api is { } api && !StoreNeeds.ApiMet(api, g.Api)) return Blocked($"Not a {req.Text}");
            if (req.NoOptiScaler && (g.HasOptiScaler || (g.TargetDir is { } t && OptiScalerInstaller.ReadManifest(t) is { Removed: false })))
                return Blocked(e.Provides?.Contains("framegen") == true
                    ? "Remove OptiScaler first, or use OptiScaler's frame generation"
                    : "Has OptiScaler: both load as dxgi.dll, so remove OptiScaler first");
        }
        if (StoreService.UserFileSteps(e).FirstOrDefault(s => s.FindInGame && !s.Optional && !StoreService.UserFileReady(e, s, g)) is { } fileStep)
            return Blocked($"No {fileStep.FileName} {string.Join(" or ", fileStep.Versions ?? new())} in this game: choose yours above");
        // Something only the user can do on this PC (driver, SDK, your own file, Windows, the card) comes first.
        if (StoreNeedsService.Blocker(e) is { } pcBlocker) return Blocked($"First: {pcBlocker.Text}");
        if (NeedsOptiScaler(e) && g.Is64Bit == false) return Blocked("32-bit game: OptiScaler is 64-bit only");

        var manifest = OptiScalerInstaller.ReadManifest(g.TargetDir);
        var active = manifest is { Removed: false };
        var steps = new List<string>();
        if (NeedsOptiScaler(e))
        {
            if (!active && g.HasOptiScaler) return Blocked("OptiScaler installed by hand: remove it, then use Set up");
            if (active && HelixSr3.IsScaler(manifest)) return Blocked("On HelixSR Scaler: switch back first");
            if (active && manifest!.Switch is not null) return Blocked("On the DLSS 5 build: switch back first");
            if (!active) steps.Add($"Install OptiScaler {AppServices.OptiScaler.PinnedVersion} (Stable, every file backed up)");
            if (NeedsTestBuild(e) && !TestBuilds.OnTestBuild(manifest))
            {
                if (TestBuilds.Component is null) return Blocked("No OptiScaler test build is listed in this catalog");
                steps.Add("Switch to the newest OptiScaler test build");
            }
        }
        foreach (var dep in RecipeDeps(e))
            if (StoreService.InGame(g, dep.Id) is null) steps.Add($"Add {dep.Name} (needed first)");
        // Other requirements (card generation, API) the steps can't fix.
        if (steps.Count == 0 && OptiScalerInstaller.StoreRequirementProblem(e, g.TargetDir, StoreService.Context(g)) is { } unmet) return Blocked(unmet.TrimEnd('.'));
        if (steps.Count == 0) return new GameState(g, "Ready", GameKind.Ready, new());
        steps.Add($"Add {e.Name}");
        var status = steps[0].StartsWith("Install") ? NeedsTestBuild(e) ? "Needs OptiScaler (test build)" : "Needs OptiScaler"
            : steps[0].StartsWith("Switch") ? "Needs OptiScaler test build" : $"Needs {steps[0][4..].Replace(" (needed first)", "")} first";
        return new GameState(g, status, GameKind.SetUp, steps);
    }

    private static string ApiName(string api) => api switch { "DX12" => "DirectX 12", "DX11" => "DirectX 11", _ => api };

    /// <summary>DLSS frame generation in the game's own files (NVIDIA's DLL, or Streamline's DLSS-G plugin).</summary>
    public static bool HasDlssFrameGeneration(GameInfo g) =>
        g.Upscalers.Any(u => u.FileName.Equals("nvngx_dlssg.dll", StringComparison.OrdinalIgnoreCase) || u.FileName.Equals("sl.dlss_g.dll", StringComparison.OrdinalIgnoreCase))
        || (g.TargetDir is { } dir && SafeExists(dir, "sl.dlss_g.dll", "nvngx_dlssg.dll"));

    private static bool SafeExists(string dir, params string[] names)
    {
        try { return names.Any(n => Directory.EnumerateFiles(dir, n, SearchOption.TopDirectoryOnly).Any()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The PC-wide steps Set up does first: Get everything's (switches, downloads, runtimes), each listed in its confirmation.</summary>
    public static List<string> PcSteps(StoreEntry e) => StoreNeedsService.PlanFor(e).Steps;

    // ---------------- Set up and Undo ----------------

    /// <summary>What Set up changed for one game and entry, so Undo puts it all back.</summary>
    public sealed class SetupRecord
    {
        public string GameId { get; set; } = "";
        public string EntryId { get; set; } = "";
        public bool InstalledOptiScaler { get; set; }
        public bool MovedToTestBuild { get; set; }
        public bool TurnedOnAnr { get; set; }
        public bool AllowedTestBuilds { get; set; }
        /// <summary>Store add-ons Set up added first because the entry needs them.</summary>
        public List<string> AddedDeps { get; set; } = new();
        public DateTime WhenUtc { get; set; }
    }

    private static string RecordsPath => Path.Combine(AppServices.DataDir, "store", "setups.json");

    public static List<SetupRecord> Records()
    {
        try { return File.Exists(RecordsPath) ? JsonSerializer.Deserialize<List<SetupRecord>>(File.ReadAllText(RecordsPath)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    private static void Save(List<SetupRecord> records)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RecordsPath)!);
        if (records.Count == 0) { if (File.Exists(RecordsPath)) File.Delete(RecordsPath); return; }
        File.WriteAllText(RecordsPath, JsonSerializer.Serialize(records, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static SetupRecord? RecordFor(GameInfo g, StoreEntry e) => Records().FirstOrDefault(r => r.GameId == g.Id && r.EntryId == e.Id);

    private static void SaveSetting(Action<Core.Services.AppSettings> change)
    {
        var settings = AppServices.Settings.Current;
        change(settings);
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Does the game's missing steps in order: the PC-wide switches, OptiScaler, the test build, then the entry. A step that
    /// fails undoes the ones Set up already did, so the game is as it was.
    /// </summary>
    public static async Task<InstallResult> SetUpAsync(StoreEntry e, GameInfo g, IProgress<string>? progress)
    {
        var state = ForGame(e, g);
        if (state.Kind is GameKind.Blocked or GameKind.Added) return Fail(state.Status);
        if (StoreService.UserFileSteps(e).FirstOrDefault(s => !s.Optional && StoreService.UserFileFor(e, s) is null) is { } missing)
            return Fail($"Choose your {missing.FileName} first.");
        if (AppServices.PretendGpu is not null) return Fail("A pretend graphics card is set in Settings, so nothing is installed. Turn it off first.");
        var record = new SetupRecord { GameId = g.Id, EntryId = e.Id, WhenUtc = DateTime.UtcNow };

        // The PC-wide automatic steps first (switches, downloads, runtimes): Get everything, recorded under the entry.
        var anrWasOn = AppServices.Settings.Current.AnrEnabled;
        var testWasOn = AppServices.Settings.Current.OptiScalerTestBuilds;
        if (StoreNeedsService.PlanFor(e).Steps.Count > 0 && await StoreNeedsService.GetEverythingAsync(e, progress) is { } pcWhy) return Fail(pcWhy);
        if (NeedsTestBuild(e) && !AppServices.Settings.Current.OptiScalerTestBuilds)
        {
            SaveSetting(s => { s.OptiScalerTestBuilds = true; s.TestBuildsNoticeShown = true; });
            AppServices.Updates.NotifyChanged();
        }
        record.TurnedOnAnr = !anrWasOn && AppServices.Settings.Current.AnrEnabled;
        record.AllowedTestBuilds = !testWasOn && AppServices.Settings.Current.OptiScalerTestBuilds;

        var manifest = OptiScalerInstaller.ReadManifest(g.TargetDir!);
        if (NeedsOptiScaler(e) && manifest is not { Removed: false })
        {
            progress?.Report($"Installing OptiScaler in {g.Name}…");
            var installed = await InstallOptiScalerAsync(g, progress);
            if (!installed.Success) return await UndoPartsAsync(record, g, e, installed, progress);
            record.InstalledOptiScaler = true;
            manifest = OptiScalerInstaller.ReadManifest(g.TargetDir!);
        }
        if (NeedsTestBuild(e) && !TestBuilds.OnTestBuild(manifest))
        {
            progress?.Report($"Moving {g.Name} to the OptiScaler test build…");
            var moved = await TestBuilds.UseNewestAsync(g, progress);
            if (!moved.Success) return await UndoPartsAsync(record, g, e, moved, progress);
            record.MovedToTestBuild = true;
        }

        foreach (var dep in RecipeDeps(e).Where(d => StoreService.InGame(g, d.Id) is null))
        {
            progress?.Report($"Adding {dep.Name} to {g.Name} first…");
            var depResult = await StoreService.AddAsync(dep, g, progress);
            if (!depResult.Success) return await UndoPartsAsync(record, g, e, depResult, progress);
            record.AddedDeps.Add(dep.Id);
        }
        progress?.Report($"Adding {e.Name} to {g.Name}…");
        var added = await StoreService.AddAsync(e, g, progress);
        if (!added.Success) return await UndoPartsAsync(record, g, e, added, progress);
        if (record.InstalledOptiScaler || record.MovedToTestBuild || record.TurnedOnAnr || record.AllowedTestBuilds || record.AddedDeps.Count > 0)
        {
            var records = Records();
            records.RemoveAll(r => r.GameId == g.Id && r.EntryId == e.Id);
            records.Add(record);
            Save(records);
        }
        AppServices.RaiseEffectiveGpuChanged();   // option panels pick up the new state
        return added;
    }

    /// <summary>A failed Set up: the steps it already did go back, and the failure is reported with what was undone.</summary>
    private static async Task<InstallResult> UndoPartsAsync(SetupRecord record, GameInfo g, StoreEntry e, InstallResult failed, IProgress<string>? progress)
    {
        var undone = await ReverseAsync(record, g, e, progress, removeEntry: false);
        return Fail(failed.Message + (undone.Count == 0 ? "" : $" Set up put back what it had done ({string.Join(", ", undone)})."));
    }

    /// <summary>Undo for a game set up from the Store: the entry out, back to Stable, OptiScaler out, the switches back off.</summary>
    public static async Task<InstallResult> UndoAsync(StoreEntry e, GameInfo g, IProgress<string>? progress)
    {
        var record = RecordFor(g, e);
        if (record is null) return await StoreService.RemoveAsync(g, e.Id, progress);
        var undone = await ReverseAsync(record, g, e, progress, removeEntry: true);
        var records = Records();
        records.RemoveAll(r => r.GameId == g.Id && r.EntryId == e.Id);
        Save(records);
        AppServices.RaiseEffectiveGpuChanged();
        return new InstallResult { Success = !undone.Contains("FAILED"), Message = $"Undone: {string.Join(", ", undone.Where(u => u != "FAILED"))}." };
    }

    private static async Task<List<string>> ReverseAsync(SetupRecord record, GameInfo g, StoreEntry e, IProgress<string>? progress, bool removeEntry)
    {
        var done = new List<string>();
        if (removeEntry && StoreService.InGame(g, e.Id) is not null)
        {
            var r = await StoreService.RemoveAsync(g, e.Id, progress);
            done.Add(r.Success ? $"{e.Name} removed" : "FAILED");
            if (!r.Success) return done;
        }
        foreach (var depId in Enumerable.Reverse(record.AddedDeps))
            if (StoreService.InGame(g, depId) is not null)
            {
                var r = await StoreService.RemoveAsync(g, depId, progress);
                done.Add(r.Success ? $"{StoreService.Store.Find(depId)?.Name ?? depId} removed" : "FAILED");
            }
        if (record.MovedToTestBuild && !record.InstalledOptiScaler)
        {
            var r = await TestBuilds.BackToStableAsync(g, progress);
            done.Add(r.Success ? "back to Stable" : "FAILED");
        }
        if (record.InstalledOptiScaler && OptiScalerInstaller.ReadManifest(g.TargetDir!) is { Removed: false })
        {
            progress?.Report($"Removing OptiScaler from {g.Name}…");
            var r = await GameUpdates.RunExclusiveAsync(g, () => InstallRunner.RunAsync(new InstallPlan
            {
                Operation = InstallOperation.Uninstall, GameId = g.Id, GameName = g.Name, TargetDir = g.TargetDir!,
                SettingsFolder = SavedSettings.FolderFor(AppServices.DataDir, g.Name)
            }));
            done.Add(r.Success ? "OptiScaler removed" : "FAILED");
        }
        // The PC-wide switches go back off only when nothing else uses them now.
        var others = Records().Where(r => !(r.GameId == record.GameId && r.EntryId == record.EntryId)).ToList();
        if (record.TurnedOnAnr && !others.Any(r => r.TurnedOnAnr) && StoreService.Games(Anr.ComponentId).Count == 0)
        {
            SaveSetting(s => s.AnrEnabled = false);
            done.Add("ANR turned off");
        }
        if (record.AllowedTestBuilds && !others.Any(r => r.AllowedTestBuilds) && GameUpdates.GamesOnTestBuild().Count == 0)
        {
            SaveSetting(s => s.OptiScalerTestBuilds = false);
            AppServices.Updates.NotifyChanged();
            done.Add("test builds no longer allowed");
        }
        StoreNeedsService.ForgetSwitches(record.EntryId);
        return done;
    }

    /// <summary>OptiScaler Stable into the game, as the Library's install does (suggested upscaler, saved settings restored).</summary>
    private static async Task<InstallResult> InstallOptiScalerAsync(GameInfo g, IProgress<string>? progress)
    {
        var version = AppServices.OptiScaler.PinnedVersion!;
        Core.Components.CachedComponent component;
        try
        {
            component = AppServices.Components.TryGetCached(AppServices.OptiScaler, version)
                        ?? await AppServices.Components.EnsureAsync(AppServices.OptiScaler, version, progress, CancellationToken.None);
        }
        catch (Core.Components.ComponentDownloadException ex) { return Fail(Helpers.ScreenText.Clean(ex.Message)); }
        var card = new GameCardViewModel(g);
        var preview = OptiScalerInstaller.Preview(component.Folder, g.TargetDir!, AppServices.InstallPrefs.ProxyFor(g.Id));
        if (preview.Blockers.Count > 0) return Fail(string.Join(" ", preview.Blockers));
        var restore = Views.LibraryPage.RestoreSourceFor(card, g.TargetDir!).ToRestore(restore: true, removeLeftovers: true);
        return await GameUpdates.RunExclusiveAsync(g, () => InstallRunner.RunAsync(LibraryViewModel.InstallPlanFor(card, component, preview.ProxyName, restore)));
    }

    private static InstallResult Fail(string message) => new() { Message = message };
}
