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
    /// <summary>One line of the checklist. Action: what its button does (null when there's nothing to do here).</summary>
    public sealed record Check(string Text, bool Done, string? ActionLabel, string? Action);

    public enum GameKind { Ready, SetUp, Blocked, Added }

    /// <summary>A game's status for the entry, and for SetUp the steps Set up would do.</summary>
    public sealed record GameState(GameInfo Game, string Status, GameKind Kind, List<string> Steps);

    private static bool NeedsOptiScaler(StoreEntry e) => Requires(e).Any(v => v is "OptiScaler from Upshift" or "OptiScaler test build");
    private static bool NeedsTestBuild(StoreEntry e) => Requires(e).Contains("OptiScaler test build");
    private static IEnumerable<string> Requires(StoreEntry e) => (e.Recipe ?? new()).Where(s => s.Type == "requires").SelectMany(s => s.Values ?? new());
    private static bool IsAnr(StoreEntry e) => e.Id == Anr.ComponentId;

    // ---------------- the checklist ----------------

    public static List<Check> Checklist(StoreEntry e)
    {
        var list = new List<Check>();
        var gpu = AppServices.Gpu;
        list.Add(new Check(StoreCatalog.FitsGpu(e, gpu) ? $"Works on this PC's card ({gpu?.Name ?? "any card"})" : $"Not for this PC's card ({gpu?.Name ?? "not detected"})",
            StoreCatalog.FitsGpu(e, gpu), null, null));
        if (IsAnr(e)) list.Add(new Check("ANR turned on", AppServices.Settings.Current.AnrEnabled, "Turn on", "anr-on"));
        if (NeedsOptiScaler(e))
            list.Add(new Check($"OptiScaler {AppServices.OptiScaler.PinnedVersion} downloaded",
                AppServices.OptiScaler.PinnedVersion is { } v && AppServices.Components.TryGetCached(AppServices.OptiScaler, v) is not null, "Download", "optiscaler-download"));
        if (NeedsTestBuild(e)) list.Add(new Check("OptiScaler test builds allowed", TestBuilds.Allowed, "Allow", "testbuilds-on"));
        if (StoreService.Downloads(e).Any())
            list.Add(new Check($"{e.Name} downloaded", StoreService.Downloaded(e), "Download", "download"));
        foreach (var step in StoreService.UserFileSteps(e))
            list.Add(new Check(step.Optional ? $"Your {step.FileName} (optional)" : $"Your {step.FileName} chosen",
                StoreService.UserFileFor(e, step) is not null, "Choose file", "user-file:" + step.FileName));
        return list;
    }

    // ---------------- each game ----------------

    public static GameState ForGame(StoreEntry e, GameInfo g)
    {
        if (StoreService.InGame(g, e.Id) is { } installed)
            return new GameState(g, $"Added · {installed.Version}".TrimEnd(' ', '·'), GameKind.Added, new());
        GameState Blocked(string why) => new(g, why, GameKind.Blocked, new());
        if (g.HasAntiCheat) return Blocked("Anti-cheat: blocked");
        if (g.TargetDir is null) return Blocked("The game's folder isn't known");
        if (e.Type == StoreTypes.AuthorSetup && AuthorSetup.Blocked(AppServices.DataDir).TryGetValue(e.Id, out var unsafeWhy)) return Blocked($"Can't be managed safely on this PC: {unsafeWhy}");
        if (!StoreCatalog.FitsGpu(e, AppServices.Gpu)) return Blocked("Not for this graphics card");
        if (!StoreCatalog.FitsApi(e, g.Api)) return Blocked($"Not {string.Join(" / ", e.Apis.Select(ApiName))}");
        if ((e.GameNeeds ?? new()).Contains("dlss-fg") && !HasDlssFrameGeneration(g)) return Blocked("Game has no DLSS frame generation");
        if (NeedsOptiScaler(e) && g.Is64Bit == false) return Blocked("32-bit game: OptiScaler is 64-bit only");

        var manifest = OptiScalerInstaller.ReadManifest(g.TargetDir);
        var active = manifest is { Removed: false };
        var steps = new List<string>();
        if (NeedsOptiScaler(e))
        {
            if (!active && g.HasOptiScaler) return Blocked("OptiScaler installed by hand: remove it, then use Set up");
            if (active && manifest!.Switch is not null) return Blocked("On the DLSS 5 build: switch back first");
            if (!active) steps.Add($"Install OptiScaler {AppServices.OptiScaler.PinnedVersion} (Stable, every file backed up)");
            if (NeedsTestBuild(e) && !TestBuilds.OnTestBuild(manifest))
            {
                if (TestBuilds.Component is null) return Blocked("No OptiScaler test build is listed in this catalog");
                steps.Add("Switch to the newest OptiScaler test build");
            }
        }
        // Other requirements (card generation, API) the steps can't fix.
        if (steps.Count == 0 && OptiScalerInstaller.StoreRequirementProblem(e, g.TargetDir, StoreService.Context(g)) is { } unmet) return Blocked(unmet.TrimEnd('.'));
        if (steps.Count == 0) return new GameState(g, "Ready", GameKind.Ready, new());
        steps.Add($"Add {e.Name}");
        var status = steps[0].StartsWith("Install") ? NeedsTestBuild(e) ? "Needs OptiScaler (test build)" : "Needs OptiScaler" : "Needs OptiScaler test build";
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

    /// <summary>The PC-wide steps Set up does first (each listed in its confirmation).</summary>
    public static List<string> PcSteps(StoreEntry e)
    {
        var steps = new List<string>();
        if (IsAnr(e) && !AppServices.Settings.Current.AnrEnabled) steps.Add("Turn on ANR (Settings > Store & add-ons)");
        if (NeedsTestBuild(e) && !TestBuilds.Allowed) steps.Add("Allow OptiScaler test builds (Settings > OptiScaler)");
        return steps;
    }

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

        if (IsAnr(e) && !AppServices.Settings.Current.AnrEnabled)
        {
            SaveSetting(s => { s.AnrEnabled = true; s.AnrNoticeShown = true; });
            record.TurnedOnAnr = true;
        }
        if (NeedsTestBuild(e) && !AppServices.Settings.Current.OptiScalerTestBuilds)
        {
            SaveSetting(s => { s.OptiScalerTestBuilds = true; s.TestBuildsNoticeShown = true; });
            record.AllowedTestBuilds = true;
            AppServices.Updates.NotifyChanged();
        }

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

        progress?.Report($"Adding {e.Name} to {g.Name}…");
        var added = await StoreService.AddAsync(e, g, progress);
        if (!added.Success) return await UndoPartsAsync(record, g, e, added, progress);
        if (record.InstalledOptiScaler || record.MovedToTestBuild || record.TurnedOnAnr || record.AllowedTestBuilds)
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
