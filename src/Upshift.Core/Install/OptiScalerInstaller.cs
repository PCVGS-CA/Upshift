using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Upshift.Core.Detection;

namespace Upshift.Core.Install;

public enum InstallOperation { Install, Uninstall, Configure, Update, UndoUpdate, Repair, UpdateUpscalerFiles, RestoreUpscalerFiles, SwitchBuild, SwitchBack, RemoveWithoutRecord, RemoveFromGame, AddAnr, RemoveAnr, StoreAdd, StoreRemove, StoreSetup }

/// <summary>Everything needed to install or uninstall, so an elevated copy of the app can carry it out from a file.</summary>
public sealed class InstallPlan
{
    public InstallOperation Operation { get; set; }
    public string GameId { get; set; } = "";
    public string GameName { get; set; } = "";
    /// <summary>The main exe's folder: where OptiScaler goes.</summary>
    public string TargetDir { get; set; } = "";
    /// <summary>The unpacked OptiScaler release (install, update and repair).</summary>
    public string? SourceDir { get; set; }

    /// <summary>Update only: the unpacked release that is installed now, whose OptiScaler.ini holds the old defaults.</summary>
    public string? OldSourceDir { get; set; }

    /// <summary>A second unpacked download copied in with SourceDir (AMD-NR's danielblnc runtime).</summary>
    public string? ExtraSourceDir { get; set; }
    /// <summary>The new build only brings its own files (an overlay): the installed release's other files stay.</summary>
    public bool KeepOldFiles { get; set; }
    public string ComponentId { get; set; } = "optiscaler";
    /// <summary>The component's display name, e.g. "OptiScaler DLSSNR" (for messages).</summary>
    public string? ComponentName { get; set; }
    public string? Version { get; set; }
    /// <summary>AddAnr / store entries: when the release was published (shown on the game page).</summary>
    public DateTimeOffset? Released { get; set; }

    /// <summary>Store entries: the entry as JSON (checked again by the installer), its id, the unpacked downloads by the
    /// recipe's download id (all inside Upshift's data folder), and the card and game its requirements are checked against.</summary>
    public string? StoreEntryJson { get; set; }
    public string? StoreEntryId { get; set; }
    public Dictionary<string, string> StoreSources { get; set; } = new();
    /// <summary>Store recipes' user-file steps: the file name → the user's copy, kept inside Upshift's data folder.</summary>
    public Dictionary<string, string> StoreUserFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public StoreContext? StoreContext { get; set; }
    /// <summary>The name OptiScaler.dll is installed as, e.g. dxgi.dll (install only).</summary>
    public string? ProxyName { get; set; }

    /// <summary>OptiScaler.ini values to write (install: after copying; configure: on the installed copy).</summary>
    public List<IniSetting> IniSettings { get; set; } = new();

    /// <summary>
    /// The game's folder in %LocalAppData%\Upshift\saved-settings. Uninstall saves OptiScaler.ini there before removing
    /// it; Install backs up a leftover OptiScaler.ini there before removing it.
    /// </summary>
    public string? SettingsFolder { get; set; }

    /// <summary>Install only: remove a leftover OptiScaler.ini from an earlier install (after backing it up) instead of stopping.</summary>
    public bool RemoveLeftovers { get; set; }

    /// <summary>Install only: a saved OptiScaler.ini whose values go into the fresh one ("Restore my previous OptiScaler settings").</summary>
    public string? RestoreSettingsFrom { get; set; }

    /// <summary>Install only: restore from the leftover OptiScaler.ini this install removes (it's newer than any saved copy).</summary>
    public bool RestoreFromLeftover { get; set; }

    /// <summary>Install only: the OptiScaler.ini of the version the saved settings came from, so its plain defaults aren't carried over.</summary>
    public string? RestoreDefaultsFrom { get; set; }

    /// <summary>Configure only: a user-supplied file to copy next to the game exe (from the app's user-files folder).</summary>
    public string? AddFileFrom { get; set; }
    /// <summary>Configure only: the name AddFileFrom is copied in as, e.g. amdxcffx64.dll.</summary>
    public string? AddFileAs { get; set; }
    /// <summary>
    /// Uninstall only: also remove files that changed since the install, and put the originals back over game files that
    /// changed ("Remove anyway and restore the originals"). Off: such files are left in place and listed.
    /// </summary>
    public bool RemoveChanged { get; set; }

    /// <summary>
    /// RemoveFromGame only: the game's install folder, where the record of upscaler files Upshift updated lives (often
    /// not the exe folder in TargetDir).
    /// </summary>
    public string? InstallRoot { get; set; }

    /// <summary>
    /// RemoveWithoutRecord only (Upshift's record is missing or damaged): the files and folders the user ticked, relative to
    /// the target folder, and the backed-up originals in .upshift to copy back (backup path, original path).
    /// </summary>
    public List<string> RemovePaths { get; set; } = new();
    public List<RestoreJob> RestoreBackups { get; set; } = new();

    /// <summary>Configure only: a file this app added earlier to take out again (the game's own copy comes back if it had one).</summary>
    public string? RemoveFile { get; set; }

    /// <summary>
    /// Configure only: a user-supplied file (from the app's user-files folder) that takes the place of one of
    /// OptiScaler's own files, named by OverrideAs (e.g. the modified FSR 4.1.1b amd_fidelityfx_upscaler_dx12.dll).
    /// OptiScaler's copy is kept in .upshift\overrides and comes back when the override is removed.
    /// </summary>
    public string? OverrideFrom { get; set; }
    public string? OverrideAs { get; set; }
    /// <summary>What the override is, for the record and the app ("fsr4-4.1.1b").</summary>
    public string? OverrideKind { get; set; }
    /// <summary>Configure only: an override to take out again (OptiScaler's own copy comes back).</summary>
    public string? RemoveOverride { get; set; }

    /// <summary>
    /// Upscaler file updates and restores: the files, relative to TargetDir, which for these operations is the game's
    /// install folder (not the exe folder), since DLLs can sit anywhere in the game.
    /// </summary>
    public List<UpscalerFileJob> UpscalerFiles { get; set; } = new();
}

/// <summary>An OptiScaler.ini value this app changed, and what it was before, so it can be put back.</summary>
public sealed class IniChange
{
    public string Section { get; set; } = "";
    public string Key { get; set; } = "";
    public string? Original { get; set; }
    public string? Current { get; set; }

    /// <summary>When this app last set the value (not recorded by versions before 2026-09-28).</summary>
    public DateTime? ChangedUtc { get; set; }
}

public sealed class InstallResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    /// <summary>Files that were changed after we installed them, so they were left in place instead of removed or restored.</summary>
    public List<string> KeptChanged { get; set; } = new();
    /// <summary>Files OptiScaler created while running (not ours to delete), e.g. OptiScaler.log.</summary>
    public List<string> LeftBehind { get; set; } = new();
    public InstallManifest? Manifest { get; set; }

    /// <summary>
    /// Uninstall: what is still left after it, each with its full path and why ("C:\…\dxgi.dll: in use by another
    /// program"), from the check made after the uninstall. Empty with no KeptChanged means the folder is back to how it was.
    /// </summary>
    public List<string> Remaining { get; set; } = new();
    /// <summary>Windows' permission prompt was declined (the folder needs admin rights).</summary>
    public bool PermissionRefused { get; set; }
    /// <summary>Uninstall: every file Upshift added is gone and every original is back, checked file by file.</summary>
    public bool FolderRestored => Success && Remaining.Count == 0 && KeptChanged.Count == 0 && LeftBehind.Count == 0;
}

/// <summary>A backed-up original to copy back (RemoveWithoutRecord).</summary>
public sealed class RestoreJob
{
    public string Backup { get; set; } = "";
    public string Path { get; set; } = "";
}

/// <summary>What an install would do, for the confirmation dialog.</summary>
public sealed class InstallPreview
{
    public string ProxyName { get; set; } = "dxgi.dll";
    /// <summary>Game files that would be overwritten, so they get backed up first.</summary>
    public List<string> WillBackUp { get; set; } = new();
    public List<string> WillAdd { get; set; } = new();
    /// <summary>Reasons the install can't go ahead (e.g. another OptiScaler already there). Empty when it can.</summary>
    public List<string> Blockers { get; set; } = new();

    /// <summary>
    /// Files an earlier OptiScaler left behind (OptiScaler.ini) that don't have to stop the install: with "Remove it and
    /// continue" they're backed up to the saved settings and removed first.
    /// </summary>
    public List<string> Leftovers { get; set; } = new();
}

public sealed class ManifestFile
{
    /// <summary>Path relative to the target folder.</summary>
    public string Path { get; set; } = "";
    /// <summary>SHA-256 of the file as we installed it.</summary>
    public string Sha256 { get; set; } = "";
    /// <summary>For replaced files: the backup copy, relative to the target folder.</summary>
    public string? Backup { get; set; }
    /// <summary>For replaced files: SHA-256 of the game's original.</summary>
    public string? OriginalSha256 { get; set; }

    /// <summary>Size and time of the file as we left it, so a scan can skip hashing files that are clearly unchanged.</summary>
    public long? Size { get; set; }
    public DateTime? LastWriteUtc { get; set; }
}

/// <summary>
/// A user-supplied file in place of one of OptiScaler's own files (the modified FSR 4.1.1b upscaler DLL). The manifest's
/// Added/Replaced entry for the path keeps describing OptiScaler's copy, which waits in Backup.
/// </summary>
public sealed class FileOverride
{
    /// <summary>Path relative to the target folder (the same as OptiScaler's file it replaces).</summary>
    public string Path { get; set; } = "";
    /// <summary>"fsr4-4.1.1b".</summary>
    public string Kind { get; set; } = "";
    /// <summary>SHA-256 and version of the user's file as copied in.</summary>
    public string Sha256 { get; set; } = "";
    public string? Version { get; set; }
    /// <summary>OptiScaler's own copy, relative to the target folder (.upshift\overrides\…), and its SHA-256.</summary>
    public string Backup { get; set; } = "";
    public string BackupSha256 { get; set; } = "";
    public DateTime AddedUtc { get; set; }
}

/// <summary>What the last update did, and where the copy for "Undo last update" is.</summary>
public sealed class UpdateRecord
{
    public string? FromVersion { get; set; }
    public string? ToVersion { get; set; }
    public DateTime UpdatedUtc { get; set; }
    /// <summary>Relative to the target folder. Holds the previous files, OptiScaler.ini and manifest. Null once used or replaced.</summary>
    public string? UndoFolder { get; set; }
    /// <summary>OptiScaler.ini values carried over from before the update (Original = the new version's default).</summary>
    public List<IniChange> KeptIniValues { get; set; } = new();
    /// <summary>Settings the new version added, left at their defaults ("[Section] Key").</summary>
    public List<string> NewIniOptions { get; set; } = new();
    /// <summary>Settings the new version no longer has, so they were dropped.</summary>
    public List<string> DroppedIniOptions { get; set; } = new();
    public List<string> AddedFiles { get; set; } = new();
    public List<string> RemovedFiles { get; set; } = new();
}

/// <summary>What the last repair put back.</summary>
public sealed class RepairRecord
{
    public DateTime RepairedUtc { get; set; }
    public List<string> Fixed { get; set; } = new();
    /// <summary>Relative to the target folder: the changed files that were replaced, kept just in case.</summary>
    public string? SafetyFolder { get; set; }
}

/// <summary>.upshift\manifest.json (.pcvgs\ in older installs): the record uninstall works from.</summary>
public sealed class InstallManifest
{
    public int Schema { get; set; } = 1;
    public string ComponentId { get; set; } = "";
    public string? Version { get; set; }
    public string ProxyName { get; set; } = "";
    public string GameId { get; set; } = "";
    public DateTime InstalledUtc { get; set; }

    /// <summary>The version first installed (later updates change Version). Not recorded before 2026-09-28.</summary>
    public string? FirstVersion { get; set; }

    /// <summary>When Uninstall left changed files behind and marked this record Removed.</summary>
    public DateTime? RemovedUtc { get; set; }
    public string BackupFolder { get; set; } = "";
    public List<ManifestFile> Added { get; set; } = new();
    public List<ManifestFile> Replaced { get; set; } = new();
    /// <summary>Folders we created, deepest last; removed on uninstall when empty.</summary>
    public List<string> CreatedFolders { get; set; } = new();

    /// <summary>
    /// Set by uninstall when some files had changed and were left in place. OptiScaler is no longer installed;
    /// the manifest only remembers which leftovers came from us.
    /// </summary>
    public bool Removed { get; set; }

    /// <summary>Every OptiScaler.ini value this app changed after copying it, with the value it replaced.</summary>
    public List<IniChange> IniChanges { get; set; } = new();

    public UpdateRecord? LastUpdate { get; set; }
    public RepairRecord? LastRepair { get; set; }

    /// <summary>Set while a DLSS 5 build replaces the regular OptiScaler: where "Switch back" returns to.</summary>
    /// <remarks>Left out of the file when empty, so manifests written before DLSS 5 support stay byte-identical.</remarks>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SwitchRecord? Switch { get; set; }

    /// <summary>User-supplied files in place of OptiScaler's own (null when there are none, so older manifests stay the same).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<FileOverride>? Overrides { get; set; }

    /// <summary>ANR frame generation added on top (experimental); left out of the JSON when there is none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnrRecord? Anr { get; set; }

    /// <summary>The override at this path, if any.</summary>
    public FileOverride? OverrideFor(string relativePath) =>
        Overrides?.FirstOrDefault(o => o.Path.Equals(relativePath, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A switch to another build of OptiScaler (the DLSS 5 forks), and the exact state it came from.</summary>
public sealed class SwitchRecord
{
    public string FromComponentId { get; set; } = "";
    public string? FromVersion { get; set; }
    public DateTime SwitchedUtc { get; set; }
    /// <summary>Relative to the target folder: the files, OptiScaler.ini and manifest from before the switch.</summary>
    public string ReturnFolder { get; set; } = "";
}

/// <summary>
/// Installs the official OptiScaler release the way its own setup_windows.bat does: every file from the release goes
/// into the game's exe folder (keeping D3D12_Optiscaler\ and Licenses\), OptiScaler.dll is renamed to the loading name,
/// and the setup's own readme and scripts are left out (the official setup deletes them when it succeeds).
/// Unlike the official setup, every overwritten game file is backed up first, everything is recorded in
/// .upshift\manifest.json, and a failure part-way through puts the folder back exactly as it was.
/// </summary>
public static partial class OptiScalerInstaller
{
    public const string StateFolder = ".upshift";

    /// <summary>The folder name installs used before the app was renamed. Still read; moved to StateFolder on the next change.</summary>
    public const string LegacyStateFolder = ".pcvgs";
    public const string ManifestName = "manifest.json";

    /// <summary>Names OptiScaler can load as, in the order the official setup offers them.</summary>
    public static readonly string[] ProxyNames =
        { "dxgi.dll", "winmm.dll", "version.dll", "dbghelp.dll", "d3d12.dll", "wininet.dll", "winhttp.dll" };

    /// <summary>Tried in this order when the user hasn't picked a name.</summary>
    private static readonly string[] AutoProxyNames = { "dxgi.dll", "winmm.dll", "version.dll" };

    /// <summary>Files in the release that the official setup removes, so they never end up in the game folder.</summary>
    private static readonly HashSet<string> SetupOnlyFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "!! README_EXTRACT ALL FILES TO GAME FOLDER !!.txt", "setup_windows.bat", "setup_linux.sh", ".upshift-complete.json", ".pcvgs-complete.json",
        // The DLSS 5 forks' notes and checksums (their Licenses folders still go in).
        "!! EXTRACT ALL FILES TO GAME FOLDER !!", "READ ME - DLSS Neural Rendering.txt", "CHANGELOG.md", "SHA256SUMS.txt"
    };

    /// <summary>Readmes in any language (README.md, README.zh-CN.md…) stay out of the game folder too.</summary>
    private static bool IsSetupOnly(string relative) =>
        SetupOnlyFiles.Contains(relative)
        || (!relative.Contains('\\') && relative.StartsWith("README", StringComparison.OrdinalIgnoreCase) && relative.EndsWith(".md", StringComparison.OrdinalIgnoreCase));

    /// <summary>Leftovers of an OptiScaler not installed by us; the official setup warns about the same files.</summary>
    private static readonly string[] ForeignOptiScalerFiles =
        { "nvapi64.dll", "nvngx.dll", "OptiScaler.asi", "Remove OptiScaler.bat", "Remove_OptiScaler.bat" };

    /// <summary>A leftover settings file from an earlier OptiScaler: backed up and removed on request, never a blocker.</summary>
    private const string LeftoverIni = "OptiScaler.ini";

    /// <summary>Files OptiScaler and its bundled tools write next to the game while it runs; Uninstall removes them.</summary>
    private static readonly string[] RuntimeFiles = { "OptiScaler.log", "fakenvapi.log", "dlssg_to_fsr3.log" };

    /// <summary>Folders OptiScaler's releases bring; Uninstall removes them when nothing else is left in them.</summary>
    private static readonly string[] OptiScalerFolders = { "D3D12_Optiscaler", "Licenses", "OptiScaler" };

    /// <summary>True for logs OptiScaler and its tools write while running (OptiScaler.log, fakenvapi.log, OptiScaler.log.1…).</summary>
    private static bool IsRuntimeFile(string name) =>
        RuntimeFiles.Contains(name, StringComparer.OrdinalIgnoreCase)
        || (name.StartsWith("OptiScaler", StringComparison.OrdinalIgnoreCase) && name.Contains(".log", StringComparison.OrdinalIgnoreCase));

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static InstallManifest? ReadManifest(string targetDir)
    {
        var path = Path.Combine(targetDir, StateFolder, ManifestName);
        if (!File.Exists(path)) path = Path.Combine(targetDir, LegacyStateFolder, ManifestName);
        try { return File.Exists(path) ? JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(path), Json) : null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public static string SerializePlan(InstallPlan plan) => JsonSerializer.Serialize(plan, Json);
    public static InstallPlan? DeserializePlan(string json) => JsonSerializer.Deserialize<InstallPlan>(json, Json);
    public static string SerializeResult(InstallResult result) => JsonSerializer.Serialize(result, Json);
    public static InstallResult? DeserializeResult(string json) => JsonSerializer.Deserialize<InstallResult>(json, Json);

    /// <summary>True when this process can create and delete files in the folder (false under Program Files without admin).</summary>
    public static bool CanWrite(string dir)
    {
        try
        {
            var probe = Path.Combine(dir, $".upshift-write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return false; }
    }

    /// <summary>The loading name to use when the user hasn't chosen: dxgi.dll, or winmm/version.dll if dxgi.dll is taken.</summary>
    public static string? AutoProxyName(string targetDir) =>
        AutoProxyNames.FirstOrDefault(n => !File.Exists(Path.Combine(targetDir, n)));

    public static InstallPreview Preview(string sourceDir, string targetDir, string? proxyName)
    {
        var preview = new InstallPreview();

        if (ReadManifest(targetDir) is { Removed: false } existing)
            preview.Blockers.Add($"OptiScaler {existing.Version} is already installed here as {existing.ProxyName}.");

        foreach (var name in ForeignOptiScalerFiles.Where(n => File.Exists(Path.Combine(targetDir, n))))
            preview.Blockers.Add($"{name} is left over from another OptiScaler install. Remove it first.");
        // A settings file from an earlier install (ours or another) doesn't stop anything: it can be backed up and removed.
        if (ReadManifest(targetDir) is not { Removed: false } && File.Exists(Path.Combine(targetDir, LeftoverIni)))
            preview.Leftovers.Add(LeftoverIni);
        // dlssg_for_sm86 from the Store: not with OptiScaler in the same game until that's tested.
        if (ReadStoreRecord(targetDir).Entries.Any(e => e.EntryId == Store.StoreCatalog.NvidiaBundleEntry))
            preview.Blockers.Add("This game has dlssg_for_sm86 from the Upscaler Store. Remove it first, or keep it for frame generation without OptiScaler.");
        // A game another app set up (AMDNR Launcher, NeuralHub): said by name, instead of "an OptiScaler copy".
        if (Store.ForeignSetups.Blocker(targetDir) is { } foreign) preview.Blockers.Add(foreign);
        else foreach (var name in ProxyNames.Where(n => IsOptiScalerDll(Path.Combine(targetDir, n))))
            preview.Blockers.Add($"{name} is an OptiScaler copy that this app didn't install. Remove it first.");

        var proxy = proxyName ?? AutoProxyName(targetDir);
        if (proxy is null)
        {
            preview.Blockers.Add("dxgi.dll, winmm.dll and version.dll are all taken by the game. Choose another name under Advanced.");
            proxy = "dxgi.dll";
        }
        preview.ProxyName = proxy;

        if (!Directory.Exists(Path.Combine(sourceDir)) || !File.Exists(Path.Combine(sourceDir, "OptiScaler.dll")))
        {
            preview.Blockers.Add("The downloaded OptiScaler is missing OptiScaler.dll.");
            return preview;
        }

        foreach (var (_, relative) in FilesToCopy(sourceDir, proxy))
        {
            if (File.Exists(Path.Combine(targetDir, relative))) preview.WillBackUp.Add(relative);
            else preview.WillAdd.Add(relative);
        }
        return preview;
    }

    /// <summary>Copies everything or nothing. Any failure rolls the folder back to how it was.</summary>
    public static InstallResult Install(InstallPlan plan, InstallLog log)
    {
        var target = plan.TargetDir;
        var source = plan.SourceDir ?? "";
        log.Write($"INSTALL {plan.GameName} | {plan.ComponentId} {plan.Version} as {plan.ProxyName} | into {target}");
        if (MoveLegacyState(target, log) is { } moveProblem) return Refuse(log, moveProblem);

        var preview = Preview(source, target, plan.ProxyName);
        if (preview.Blockers.Count > 0)
        {
            log.Write("  refused: " + string.Join(" / ", preview.Blockers));
            return new InstallResult { Message = string.Join(" ", preview.Blockers) };
        }
        if (preview.Leftovers.Count > 0 && (!plan.RemoveLeftovers || plan.SettingsFolder is null))
            return Refuse(log, "OptiScaler.ini from an earlier OptiScaler install is still in the game folder. Choose \"Remove it and continue\" to back it up and remove it.");

        // A leftover OptiScaler.ini is backed up to the saved settings first, then removed, so the fresh one goes in.
        string? leftoverCopy = null;
        foreach (var leftover in preview.Leftovers)
        {
            var path = Path.Combine(target, leftover);
            try
            {
                leftoverCopy = SavedSettings.Save(plan.SettingsFolder!, path, plan.GameName, null, null, wasLeftover: true);
                File.Delete(path);
                log.Write($"  leftover {leftover} backed up to {leftoverCopy} and removed");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Refuse(log, $"The leftover {leftover} couldn't be backed up, so nothing was changed: {ex.Message}");
            }
        }

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var manifest = new InstallManifest
        {
            ComponentId = plan.ComponentId,
            Version = plan.Version,
            FirstVersion = plan.Version,
            ProxyName = preview.ProxyName,
            GameId = plan.GameId,
            InstalledUtc = DateTime.UtcNow,
            BackupFolder = Path.Combine(StateFolder, "backup" + stamp)
        };
        var stateDir = Path.Combine(target, StateFolder);
        var stateDirExisted = Directory.Exists(stateDir);

        try
        {
            var files = FilesToCopy(source, preview.ProxyName).ToList();

            // 1. Back up every game file that will be overwritten, and check each copy.
            foreach (var (_, relative) in files.Where(f => File.Exists(Path.Combine(target, f.Relative))))
            {
                var original = Path.Combine(target, relative);
                var backupRelative = Path.Combine(manifest.BackupFolder, relative);
                var backup = Path.Combine(target, backupRelative);
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                File.Copy(original, backup, overwrite: false);
                var originalHash = Sha256(original);
                if (Sha256(backup) != originalHash) throw new IOException($"The backup of {relative} doesn't match the original.");
                manifest.Replaced.Add(new ManifestFile { Path = relative, Backup = backupRelative, OriginalSha256 = originalHash });
                log.Write($"  backed up {relative} -> {backupRelative}");
            }

            // 2. Copy the release in.
            foreach (var (from, relative) in files)
            {
                var to = Path.Combine(target, relative);
                var folder = Path.GetDirectoryName(to)!;
                if (!Directory.Exists(folder))
                {
                    // Record each new folder level so uninstall (and rollback) can remove exactly those.
                    var missing = new Stack<string>();
                    for (var f = folder; !Directory.Exists(f); f = Path.GetDirectoryName(f)!) missing.Push(f);
                    Directory.CreateDirectory(folder);
                    foreach (var created in missing) manifest.CreatedFolders.Add(Path.GetRelativePath(target, created));
                }

                var replaced = manifest.Replaced.FirstOrDefault(r => r.Path.Equals(relative, StringComparison.OrdinalIgnoreCase));
                File.Copy(from, to, overwrite: replaced is not null);
                var hash = Sha256(to);
                if (hash != Sha256(from)) throw new IOException($"{relative} didn't copy correctly.");

                if (replaced is not null) Stamp(replaced, to, hash);
                else manifest.Added.Add(Stamp(new ManifestFile { Path = relative }, to, hash));
                log.Write($"  {(replaced is null ? "added" : "replaced")} {relative} ({hash[..12]})");
            }

            // 3. Settings chosen before installing (e.g. the suggested upscaler) go into the fresh OptiScaler.ini, then
            //    the user's previous settings when they asked for them back (those win).
            if (plan.IniSettings.Count > 0) ApplyIni(target, manifest, plan.IniSettings, log, fileWasOurs: true);
            var restoreFrom = plan.RestoreFromLeftover ? leftoverCopy ?? plan.RestoreSettingsFrom : plan.RestoreSettingsFrom;
            var iniPath = Path.Combine(target, LeftoverIni);
            List<IniSetting> notKept = new();
            if (restoreFrom is not null && File.Exists(restoreFrom) && File.Exists(iniPath))
            {
                (var restore, notKept) = SavedSettings.Edits(restoreFrom, iniPath, plan.RestoreFromLeftover ? null : plan.RestoreDefaultsFrom);
                log.Write($"  restoring {restore.Count} previous setting(s) from {restoreFrom}");
                if (restore.Count > 0) ApplyIni(target, manifest, restore, log, fileWasOurs: true);
                if (notKept.Count > 0) log.Write($"  not kept (this version has no such setting): {SavedSettings.Describe(notKept)}");
            }

            // 4. The manifest goes last: without it, the install didn't happen.
            Directory.CreateDirectory(stateDir);
            var manifestPath = Path.Combine(stateDir, ManifestName);
            File.WriteAllText(manifestPath + ".tmp", JsonSerializer.Serialize(manifest, Json));
            File.Move(manifestPath + ".tmp", manifestPath, overwrite: true);

            log.Write($"  done: {manifest.Added.Count} added, {manifest.Replaced.Count} replaced (backed up)");
            return new InstallResult
            {
                Success = true,
                Manifest = manifest,
                Message = $"OptiScaler {plan.Version} installed as {manifest.ProxyName}."
                          + (restoreFrom is not null ? " Your previous OptiScaler settings were restored." : "")
                          + (notKept.Count > 0 ? $" Not kept, because this version has no such setting: {SavedSettings.Describe(notKept)}." : "")
                          + (leftoverCopy is not null ? " The leftover OptiScaler.ini was backed up to Upshift's saved settings." : "")
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"  FAILED: {ex.Message} - rolling back");
            var rollbackProblems = Rollback(target, manifest, stateDirExisted, log);
            // The leftover OptiScaler.ini removed before copying goes back too.
            if (leftoverCopy is not null && !File.Exists(Path.Combine(target, LeftoverIni)))
            {
                try { File.Copy(leftoverCopy, Path.Combine(target, LeftoverIni)); log.Write("  rollback: put the leftover OptiScaler.ini back"); }
                catch (Exception copyEx) when (copyEx is IOException or UnauthorizedAccessException) { rollbackProblems.Add(LeftoverIni); }
            }
            return new InstallResult
            {
                Message = rollbackProblems.Count == 0
                    ? $"Install failed and nothing was changed: {ex.Message}"
                    : $"Install failed: {ex.Message} Some files couldn't be put back: {string.Join(", ", rollbackProblems)}. The backups are in {manifest.BackupFolder}."
            };
        }
    }

    /// <summary>
    /// Removes only files the manifest says we added, and only if they're unchanged; puts back the game's own files
    /// from the backup. Anything changed since the install is left in place and listed.
    /// </summary>
    public static InstallResult Uninstall(InstallPlan plan, InstallLog log)
    {
        if (ReadStoreRecord(plan.TargetDir).Entries.Count > 0 && StoreRemoveAll(plan.TargetDir, "", log) is { } storeProblem)
            return Refuse(log, $"The add-ons from the Upscaler Store couldn't all be taken out first, so OptiScaler wasn't removed: {storeProblem}");
        var target = plan.TargetDir;
        log.Write($"UNINSTALL {plan.GameName} | from {target}" + (plan.RemoveChanged ? " | changed files too" : ""));
        if (MoveLegacyState(target, log) is { } moveProblem) return Refuse(log, moveProblem);

        var manifest = ReadManifest(target);
        if (manifest is null or { Removed: true })
        {
            log.Write("  refused: no manifest");
            return new InstallResult { Message = "This app has no record of installing anything in this folder, so it won't remove anything." };
        }

        var before = JsonSerializer.Deserialize<InstallManifest>(JsonSerializer.Serialize(manifest, Json), Json)!;
        var result = new InstallResult { Manifest = manifest };
        var failed = new List<(string Relative, string Why)>();
        string Why(Exception ex) => ex is UnauthorizedAccessException
            ? "Windows didn't allow the change"
            : ex.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021) ? "in use by another program (is the game still running?)" : ex.Message;

        // The user's OptiScaler.ini (whatever the in-game menu changed) is saved before anything is removed, so a later
        // install can restore it. If it can't be saved, nothing is removed.
        var iniPath = Path.Combine(target, LeftoverIni);
        if (plan.SettingsFolder is not null && File.Exists(iniPath))
        {
            try
            {
                var copy = SavedSettings.Save(plan.SettingsFolder, iniPath, plan.GameName, manifest.ComponentId, manifest.Version, wasLeftover: false);
                log.Write($"  saved OptiScaler.ini to {copy}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Refuse(log, $"Your OptiScaler settings couldn't be saved, so nothing was removed: {ex.Message}");
            }
        }

        // Folders the install created, including the ones from before a switch to a DLSS 5 build.
        var createdFolders = manifest.CreatedFolders.ToList();
        if (manifest.Switch is { } sw && ReadSwitchOriginal(target, sw) is { } original)
            createdFolders.AddRange(original.CreatedFolders.Where(f => !createdFolders.Contains(f, StringComparer.OrdinalIgnoreCase)));

        // Every file is tried on its own: one that can't be removed doesn't stop the rest, and the record keeps exactly
        // what is still Upshift's, so trying again later picks up where this left off.
        var stillAdded = new List<ManifestFile>();
        var stillReplaced = new List<ManifestFile>();
        foreach (var file in manifest.Added)
        {
            var path = Path.Combine(target, file.Path);
            try
            {
                if (!File.Exists(path)) { log.Write($"  already gone: {file.Path}"); continue; }
                var over = manifest.OverrideFor(file.Path);
                // OptiScaler.ini goes even when the in-game menu changed it: it was saved above.
                var mayRemove = over is not null || (IsIni(file.Path) && plan.SettingsFolder is not null) || plan.RemoveChanged || Anr.IsConfig(file.Path)
                                || Sha256(path) == file.Sha256;
                if (!mayRemove)
                {
                    result.KeptChanged.Add(file.Path);
                    stillAdded.Add(file);
                    log.Write($"  KEPT (changed since install): {file.Path}");
                    continue;
                }
                File.Delete(path);
                log.Write($"  removed {file.Path}" + (over is not null ? $" (your {over.Kind} file)" : ""));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                stillAdded.Add(file);
                failed.Add((file.Path, Why(ex)));
                log.Write($"  COULDN'T REMOVE {file.Path}: {ex.Message}");
            }
        }

        foreach (var file in manifest.Replaced)
        {
            var path = Path.Combine(target, file.Path);
            var backup = Path.Combine(target, file.Backup!);
            try
            {
                if (File.Exists(path) && Sha256(path) == file.OriginalSha256 && !File.Exists(backup))
                {
                    log.Write($"  already restored: {file.Path}");   // an earlier attempt got this far
                    continue;
                }
                if (File.Exists(path) && Sha256(path) != file.Sha256 && manifest.OverrideFor(file.Path) is null && !plan.RemoveChanged)
                {
                    // Something (a game update, say) replaced our copy; don't overwrite it, and keep the backup.
                    result.KeptChanged.Add(file.Path);
                    stillReplaced.Add(file);
                    log.Write($"  KEPT (changed since install), backup kept: {file.Path}");
                    continue;
                }
                if (!File.Exists(backup))
                {
                    stillReplaced.Add(file);
                    failed.Add((file.Path, $"the game's original, backed up in {file.Backup}, is missing"));
                    log.Write($"  COULDN'T RESTORE {file.Path}: backup missing");
                    continue;
                }
                File.Copy(backup, path, overwrite: true);
                if (Sha256(path) != file.OriginalSha256) throw new IOException($"restoring it gave a different file than the original");
                File.Delete(backup);
                log.Write($"  restored {file.Path}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                stillReplaced.Add(file);
                failed.Add((file.Path, "couldn't put the game's original back: " + Why(ex)));
                log.Write($"  COULDN'T RESTORE {file.Path}: {ex.Message}");
            }
        }

        // Logs OptiScaler and its tools wrote next to the game while it ran.
        foreach (var file in Directory.EnumerateFiles(target).Where(f => IsRuntimeFile(Path.GetFileName(f))).ToList())
        {
            try { File.Delete(file); log.Write($"  removed {Path.GetFileName(file)} (written by OptiScaler while running)"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { result.LeftBehind.Add(Path.GetFileName(file)); }
        }

        // Folders the install made: whatever OptiScaler wrote into them while running goes too (files kept above stay).
        var keptPaths = stillAdded.Concat(stillReplaced).Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in createdFolders.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(f => f.Length))
        {
            var dir = Path.Combine(target, folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
            {
                var relative = Path.GetRelativePath(target, file);
                if (keptPaths.Contains(relative)) continue;
                try { File.Delete(file); log.Write($"  removed {relative} (written by OptiScaler while running)"); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { result.LeftBehind.Add(relative); }
            }
            RemoveEmptyFolders(dir);
        }
        // OptiScaler's own folder names, when an earlier record didn't list them but they're empty now.
        foreach (var folder in OptiScalerFolders) RemoveEmptyFolders(Path.Combine(target, folder));

        var stateDir = Path.Combine(target, StateFolder);
        try
        {
            if (stillAdded.Count == 0 && stillReplaced.Count == 0)
            {
                // Everything in .upshift except the record of upscaler files Upshift updated (when the exe folder is
                // also the install folder, that record and its originals live here too, and outlast OptiScaler).
                foreach (var entry in Directory.EnumerateFileSystemEntries(stateDir))
                {
                    var name = Path.GetFileName(entry);
                    if (name.Equals(UpscalerFiles.RecordName, StringComparison.OrdinalIgnoreCase)
                        || name.Equals(UpscalerFiles.OriginalsFolder, StringComparison.OrdinalIgnoreCase)) continue;
                    if (Directory.Exists(entry)) Directory.Delete(entry, recursive: true);
                    else File.Delete(entry);
                }
                TryRemoveEmptyFolder(stateDir);
                log.Write(Directory.Exists(stateDir) ? $"  removed OptiScaler's records from {StateFolder} (upscaler file records kept)" : $"  removed {StateFolder}");
            }
            else
            {
                // Keep the record of what's still ours and any backup not restored. When files couldn't be removed,
                // OptiScaler is still installed and the record stays active, so Uninstall can be tried again.
                manifest.Added = stillAdded;
                manifest.Replaced = stillReplaced;
                manifest.Removed = failed.Count == 0;
                if (manifest.Removed) manifest.RemovedUtc = DateTime.UtcNow;
                TryRemoveEmptyFolder(Path.Combine(target, manifest.BackupFolder));
                File.WriteAllText(Path.Combine(stateDir, ManifestName), JsonSerializer.Serialize(manifest, Json));
                log.Write($"  kept the record in {StateFolder} for {stillAdded.Count + stillReplaced.Count} file(s)");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failed.Add((StateFolder, "Upshift's record couldn't be updated: " + ex.Message));
            log.Write($"  COULDN'T UPDATE {StateFolder}: {ex.Message}");
        }

        // ---- Check the result, file by file ----
        foreach (var (relative, why) in failed) result.Remaining.Add($"{Path.Combine(target, relative)}: {why}");
        result.Remaining.AddRange(VerifyUninstall(target, before, result.KeptChanged, failed.Select(f => f.Relative)));
        foreach (var left in result.LeftBehind) result.Remaining.Add($"{Path.Combine(target, left)}: written by OptiScaler while the game ran, couldn't be removed");
        foreach (var line in result.Remaining) log.Write("  LEFT: " + line);

        result.Success = failed.Count == 0;
        var settingsNote = plan.SettingsFolder is not null ? " Your OptiScaler settings were saved, so a reinstall can restore them." : "";
        result.Message = !result.Success
            ? $"OptiScaler wasn't fully removed: {failed.Count} file(s) couldn't be removed or restored. Everything else was finished, and Upshift's record lists what's left, so you can try again."
            : result.FolderRestored
                ? "This game's folder is back to how it was before Upshift." + settingsNote
                : result.KeptChanged.Count > 0
                    ? $"OptiScaler was removed. {result.KeptChanged.Count} file(s) that changed since the install were left in place, as you chose." + settingsNote
                    : "OptiScaler was removed, but some files are left (listed below)." + settingsNote;
        log.Write((result.Success ? "  done: " : "  INCOMPLETE: ") + result.Message);
        return result;
    }

    /// <summary>
    /// After an uninstall: every file Upshift added is gone and every original it backed up is back and matches the
    /// backup's record. Returns what doesn't, with full paths (files left on purpose or already reported are skipped).
    /// </summary>
    public static List<string> VerifyUninstall(string target, InstallManifest before, IEnumerable<string> keptOnPurpose, IEnumerable<string> alreadyReported)
    {
        var skip = keptOnPurpose.Concat(alreadyReported).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var left = new List<string>();
        foreach (var file in before.Added.Where(f => !skip.Contains(f.Path)))
            if (File.Exists(Path.Combine(target, file.Path)))
                left.Add($"{Path.Combine(target, file.Path)}: still there");
        foreach (var file in before.Replaced.Where(f => !skip.Contains(f.Path)))
        {
            var path = Path.Combine(target, file.Path);
            if (!File.Exists(path)) left.Add($"{path}: the game's original is missing");
            else if (Sha256(path) != file.OriginalSha256) left.Add($"{path}: doesn't match the game's original");
        }
        return left;
    }

    // ---------------- Before an uninstall ----------------

    /// <summary>What could stop an uninstall, found before anything is changed.</summary>
    public sealed class UninstallCheck
    {
        /// <summary>Programs running from the game's folder (the game or its launcher), by file name.</summary>
        public List<string> Running { get; } = new();
        /// <summary>Upshift's files that another program has open.</summary>
        public List<string> InUse { get; } = new();
        /// <summary>The folder can't be changed without Windows' permission (games under Program Files).</summary>
        public bool NeedsPermission { get; set; }
        /// <summary>Files that changed since Upshift installed them: (relative path, what happened).</summary>
        public List<(string Path, string What)> Changed { get; } = new();
        /// <summary>Backed-up originals that are missing.</summary>
        public List<string> MissingBackups { get; } = new();
    }

    /// <summary>
    /// Looks for problems before uninstalling: the game or its launcher running from the game's folder, files in use,
    /// Windows permission, files changed since the install, and missing backups. Reads only.
    /// </summary>
    public static UninstallCheck CheckUninstall(string target, string installDir)
    {
        var check = new UninstallCheck();
        if (ReadManifest(target) is not { Removed: false } manifest) return check;
        check.Running.AddRange(RunningFrom(target, installDir));
        check.NeedsPermission = !CanWrite(target);

        foreach (var file in manifest.Added)
        {
            var path = Path.Combine(target, file.Path);
            if (!File.Exists(path)) continue;
            if (IsLocked(path)) check.InUse.Add(file.Path);
            if (!IsIni(file.Path) && manifest.OverrideFor(file.Path) is null && HasChanged(file, path))
                check.Changed.Add((file.Path, "changed since Upshift installed it"));
        }
        foreach (var file in manifest.Replaced)
        {
            var path = Path.Combine(target, file.Path);
            if (File.Exists(path) && IsLocked(path)) check.InUse.Add(file.Path);
            if (!File.Exists(Path.Combine(target, file.Backup!))) check.MissingBackups.Add(file.Path);
            else if (File.Exists(path) && manifest.OverrideFor(file.Path) is null && Sha256(path) != file.Sha256 && Sha256(path) != file.OriginalSha256)
                check.Changed.Add((file.Path, "replaced by a different copy since the install (a game update, say)"));
        }
        check.Running.Sort(StringComparer.OrdinalIgnoreCase);
        return check;
    }

    /// <summary>The names of programs running from these folders (or below), e.g. the game or its launcher.</summary>
    public static List<string> RunningFrom(params string?[] folders)
    {
        var running = new List<string>();
        var roots = folders.Where(d => !string.IsNullOrEmpty(d))
            .Select(d => Path.GetFullPath(d!).TrimEnd('\\') + "\\").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (roots.Count == 0) return running;
        foreach (var process in System.Diagnostics.Process.GetProcesses())
        {
            try
            {
                var exe = process.MainModule?.FileName;
                if (exe is not null && roots.Any(r => exe.StartsWith(r, StringComparison.OrdinalIgnoreCase)))
                    running.Add(Path.GetFileName(exe));
            }
            catch (Exception) { /* system or elevated processes can't be inspected; they don't run from a game folder */ }
            finally { process.Dispose(); }
        }
        return running.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>True when another program has the file open (a running game, say).</summary>
    public static bool IsLocked(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (UnauthorizedAccessException) { return false; }   // read-only or needs permission: not "in use"
        catch (IOException) { return true; }
    }

    // ---------------- When Upshift's record is missing or damaged ----------------

    /// <summary>An OptiScaler file or folder found without a record, and whether it's surely OptiScaler's.</summary>
    public sealed record FoundFile(string Path, string What, bool SurelyOptiScaler, bool IsFolder);

    /// <summary>True when the folder has Upshift's state folder but no readable record of an active install.</summary>
    public static bool RecordMissingOrDamaged(string target)
    {
        var state = Path.Combine(target, StateFolder);
        if (!Directory.Exists(state)) return false;
        var path = Path.Combine(state, ManifestName);
        // No record: only a problem when OptiScaler's files are there (.upshift may just hold the upscaler-file record).
        if (!File.Exists(path)) return FindWithoutRecord(target).Any(f => f.SurelyOptiScaler && f.Path != StateFolder);
        try { return JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(path), Json) is null; }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException) { return true; }
    }

    /// <summary>
    /// OptiScaler's files in the folder, found by looking (for when there's no record): OptiScaler's DLL under any
    /// loading name, its ini, logs and folders, and its bundled tools. The FSR and XeSS DLLs may be the game's own, so
    /// they're listed as "may be the game's". Backups Upshift made (.upshift\backup…) are offered for restoring.
    /// </summary>
    public static (List<FoundFile> Files, List<RestoreJob> Backups) ScanWithoutRecord(string target) =>
        (FindWithoutRecord(target), BackupsWithoutRecord(target));

    private static List<FoundFile> FindWithoutRecord(string target)
    {
        var found = new List<FoundFile>();
        if (!Directory.Exists(target)) return found;
        foreach (var file in Directory.EnumerateFiles(target))
        {
            var name = Path.GetFileName(file);
            if (IsOptiScalerDll(file)) found.Add(new FoundFile(name, $"OptiScaler itself (loaded by the game as {name})", true, false));
            else if (name.Equals("OptiScaler.ini", StringComparison.OrdinalIgnoreCase)) found.Add(new FoundFile(name, "OptiScaler's settings", true, false));
            else if (IsRuntimeFile(name)) found.Add(new FoundFile(name, "a log OptiScaler wrote", true, false));
            else if (name.Equals("fakenvapi.dll", StringComparison.OrdinalIgnoreCase) || name.Equals("fakenvapi.ini", StringComparison.OrdinalIgnoreCase))
                found.Add(new FoundFile(name, "fakenvapi, bundled with OptiScaler", true, false));
            else if (name.StartsWith("dlssg_to_fsr3", StringComparison.OrdinalIgnoreCase)) found.Add(new FoundFile(name, "dlssg-to-fsr3, bundled with OptiScaler", true, false));
            else if (UpscalerFiles.OptiScalerFileNames.Contains(name)) found.Add(new FoundFile(name, "an upscaler DLL OptiScaler ships, but it may be the game's own", false, false));
        }
        foreach (var folder in new[] { "D3D12_Optiscaler", "OptiScaler" })
            if (Directory.Exists(Path.Combine(target, folder))) found.Add(new FoundFile(folder, "OptiScaler's folder", true, true));
        // OptiScaler ships its licences in a Licenses folder, but a game can have one of its own.
        if (Directory.Exists(Path.Combine(target, "Licenses")))
            found.Add(new FoundFile("Licenses", "licence files OptiScaler ships, but the folder may also be the game's", false, true));
        if (Directory.Exists(Path.Combine(target, StateFolder))) found.Add(new FoundFile(StateFolder, "Upshift's own records for this folder", true, true));
        return found;
    }

    private static List<RestoreJob> BackupsWithoutRecord(string target)
    {
        var jobs = new List<RestoreJob>();
        var state = Path.Combine(target, StateFolder);
        if (!Directory.Exists(state)) return jobs;
        foreach (var dir in Directory.EnumerateDirectories(state, "backup*"))
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                jobs.Add(new RestoreJob { Backup = Path.GetRelativePath(target, file), Path = Path.GetRelativePath(dir, file) });
        return jobs;
    }

    /// <summary>
    /// "Remove what Upshift added" (no usable record): copies the chosen backed-up originals back, then deletes the
    /// files and folders the user ticked. Only names this scan offers can be removed.
    /// </summary>
    public static InstallResult RemoveWithoutRecord(InstallPlan plan, InstallLog log)
    {
        var target = plan.TargetDir;
        log.Write($"REMOVE WITHOUT RECORD {plan.GameName} | {target} | {plan.RemovePaths.Count} item(s), {plan.RestoreBackups.Count} original(s) to restore");
        var (offered, backups) = ScanWithoutRecord(target);
        var allowed = offered.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new InstallResult();
        foreach (var job in plan.RestoreBackups)
        {
            if (!backups.Any(b => b.Backup.Equals(job.Backup, StringComparison.OrdinalIgnoreCase) && b.Path.Equals(job.Path, StringComparison.OrdinalIgnoreCase)))
                continue;
            try
            {
                File.Copy(Path.Combine(target, job.Backup), Path.Combine(target, job.Path), overwrite: true);
                log.Write($"  restored {job.Path} from {job.Backup}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Remaining.Add($"{Path.Combine(target, job.Path)}: the backed-up original couldn't be copied back ({ex.Message})");
            }
        }
        foreach (var relative in plan.RemovePaths.Where(allowed.Contains))
        {
            var path = Path.Combine(target, relative);
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else if (File.Exists(path)) File.Delete(path);
                log.Write($"  removed {relative}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Remaining.Add($"{path}: couldn't be removed ({ex.Message})");
            }
        }
        foreach (var line in result.Remaining) log.Write("  LEFT: " + line);
        result.Success = result.Remaining.Count == 0;
        result.Message = result.Success ? "The files you chose were removed." : "Some files couldn't be removed (listed below).";
        log.Write("  done: " + result.Message);
        return result;
    }

    /// <summary>
    /// Changes an existing install: OptiScaler.ini values, a user-supplied file next to the exe (added or removed), and a
    /// user-supplied file in place of one of OptiScaler's own (an override, added or removed). Everything is checked
    /// before anything changes; every change is recorded in the manifest (the ini's hash, the first value we replaced,
    /// backups of what we overwrite), so Uninstall still puts the folder back exactly. If anything fails part-way, the
    /// ini, files and manifest are put back as they were.
    /// </summary>
    public static InstallResult Configure(InstallPlan plan, InstallLog log)
    {
        var target = plan.TargetDir;
        log.Write($"CONFIGURE {plan.GameName} | {plan.IniSettings.Count} ini value(s)"
                  + (plan.AddFileAs is null ? "" : $", add {plan.AddFileAs}") + (plan.RemoveFile is null ? "" : $", remove {plan.RemoveFile}")
                  + (plan.OverrideAs is null ? "" : $", your {plan.OverrideKind} file as {plan.OverrideAs}")
                  + (plan.RemoveOverride is null ? "" : $", OptiScaler's {plan.RemoveOverride} back"));

        if (MoveLegacyState(target, log) is { } moveProblem) return Refuse(log, moveProblem);
        var manifest = ReadManifest(target);
        if (manifest is null or { Removed: true })
            return Refuse(log, "OptiScaler isn't installed here by this app, so its settings weren't changed.");

        var iniPath = Path.Combine(target, "OptiScaler.ini");
        var iniEntry = manifest.Added.FirstOrDefault(f => f.Path.Equals("OptiScaler.ini", StringComparison.OrdinalIgnoreCase));
        if (plan.IniSettings.Count > 0 && !File.Exists(iniPath))
            return Refuse(log, "OptiScaler.ini is missing from the game folder.");

        // ---- 1. Check everything before anything changes, so a refusal never leaves half a change behind ----
        // Only keys that exist in OptiScaler's own ini can be written, so a plan can't add arbitrary settings. Putting a
        // value back (null) is fine for any key: one that was never changed is simply left alone.
        if (plan.IniSettings.Count > 0)
        {
            var current = IniFile.Load(iniPath);
            plan.IniSettings = OptiScalerOptions.ForIni(plan.IniSettings, current);   // the installed build's keys (v10 test builds)
            var unknown = plan.IniSettings.Where(s => s.Value is not null && !current.Has(s.Section, s.Key) && !IsAddableIniKey(s.Section, s.Key))
                .Select(s => $"[{s.Section}] {s.Key}").ToList();
            if (unknown.Count > 0) return Refuse(log, $"OptiScaler.ini has no setting called {string.Join(", ", unknown)}.");
        }

        ManifestFile? removeAdded = null, removeReplaced = null;
        if (plan.RemoveFile is { } remove)
        {
            removeAdded = manifest.Added.FirstOrDefault(f => f.Path.Equals(remove, StringComparison.OrdinalIgnoreCase));
            removeReplaced = manifest.Replaced.FirstOrDefault(f => f.Path.Equals(remove, StringComparison.OrdinalIgnoreCase));
            if (removeAdded is null && removeReplaced is null) return Refuse(log, $"{remove} wasn't added by this app, so it wasn't removed.");
            var path = Path.Combine(target, remove);
            if (File.Exists(path) && Sha256(path) != (removeAdded ?? removeReplaced)!.Sha256)
                return Refuse(log, $"{remove} has changed since it was copied in, so it was left in place.");
        }

        if (plan.AddFileFrom is { } addFrom && plan.AddFileAs is { } addName)
        {
            var stillManaged = AllEntries(manifest).Any(f => f.Path.Equals(addName, StringComparison.OrdinalIgnoreCase))
                               && !addName.Equals(plan.RemoveFile, StringComparison.OrdinalIgnoreCase);
            if (stillManaged) return Refuse(log, $"{addName} is already managed by this app; remove it first.");
            if (!File.Exists(addFrom)) return Refuse(log, $"Your {addName} isn't in Upshift's folder any more. Add it again in Settings.");
        }

        FileOverride? removeOverride = null;
        if (plan.RemoveOverride is { } removeOverridePath)
        {
            removeOverride = manifest.OverrideFor(removeOverridePath);
            if (removeOverride is null) return Refuse(log, $"Upshift didn't put a file of yours in place of {removeOverridePath}, so nothing was changed.");
            if (!File.Exists(Path.Combine(target, removeOverride.Backup)))
                return Refuse(log, $"OptiScaler's own {removeOverridePath} is missing from {StateFolder}, so yours was left in place. Repair OptiScaler to get it back.");
        }

        if (plan.OverrideFrom is { } overrideFrom && plan.OverrideAs is { } overrideAs)
        {
            if (manifest.OverrideFor(overrideAs) is { } existing && existing != removeOverride)
                return Refuse(log, $"{overrideAs} is already replaced by a file of yours; turn that off first.");
            if (!AllEntries(manifest).Any(f => f.Path.Equals(overrideAs, StringComparison.OrdinalIgnoreCase)))
                return Refuse(log, $"This OptiScaler doesn't have {overrideAs}, so your file can't take its place.");
            if (!File.Exists(Path.Combine(target, overrideAs)))
                return Refuse(log, $"OptiScaler's {overrideAs} is missing from the game folder. Repair OptiScaler first.");
            if (!File.Exists(overrideFrom)) return Refuse(log, $"Your {Path.GetFileName(overrideFrom)} isn't in Upshift's folder any more. Add it again in Settings.");
        }

        // ---- 2. Change, with an undo step for every file change ----
        var iniBefore = File.Exists(iniPath) ? File.ReadAllBytes(iniPath) : null;
        var manifestBefore = JsonSerializer.Serialize(manifest, Json);
        var undo = new Stack<Action>();
        try
        {
            if (plan.IniSettings.Count > 0)
            {
                // If the user edited OptiScaler.ini by hand, it stays theirs: Uninstall will leave it in place.
                var ours = iniEntry is not null && Sha256(iniPath) == iniEntry.Sha256;
                ApplyIni(target, manifest, plan.IniSettings, log, ours);
            }

            if (plan.RemoveFile is { } removeName)
            {
                var path = Path.Combine(target, removeName);
                var keep = path + ".upshift-undo";
                if (File.Exists(path))
                {
                    File.Copy(path, keep, overwrite: true);
                    undo.Push(() => PutBack(keep, path));
                }
                if (removeAdded is not null)
                {
                    if (File.Exists(path)) File.Delete(path);
                    manifest.Added.Remove(removeAdded);
                }
                else
                {
                    var backup = Path.Combine(target, removeReplaced!.Backup!);
                    File.Copy(backup, path, overwrite: true);
                    if (Sha256(path) != removeReplaced.OriginalSha256) throw new IOException($"Restoring {removeName} gave a different file than the original.");
                    var backupKeep = backup + ".upshift-undo";
                    File.Copy(backup, backupKeep, overwrite: true);
                    File.Delete(backup);
                    undo.Push(() => PutBack(backupKeep, backup));
                    manifest.Replaced.Remove(removeReplaced);
                }
                log.Write($"  removed {removeName}");
            }

            if (removeOverride is not null)
            {
                var live = Path.Combine(target, removeOverride.Path);
                var backup = Path.Combine(target, removeOverride.Backup);
                var keep = live + ".upshift-undo";
                if (File.Exists(live))
                {
                    File.Copy(live, keep, overwrite: true);
                    undo.Push(() => PutBack(keep, live));
                }
                File.Copy(backup, live, overwrite: true);
                if (Sha256(live) != removeOverride.BackupSha256) throw new IOException($"OptiScaler's {removeOverride.Path} didn't come back unchanged.");
                File.Delete(backup);
                undo.Push(() => File.Copy(live, backup, overwrite: true));
                manifest.Overrides!.Remove(removeOverride);
                log.Write($"  put OptiScaler's {removeOverride.Path} back (your {removeOverride.Kind} file removed)");
            }

            if (plan.AddFileFrom is { } from && plan.AddFileAs is { } name)
            {
                var path = Path.Combine(target, name);
                if (File.Exists(path))
                {
                    // The game (or something else) already has this file: back it up so it comes back on uninstall.
                    var backupRelative = Path.Combine(manifest.BackupFolder, name);
                    var backup = Path.Combine(target, backupRelative);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Copy(path, backup, overwrite: false);
                    var originalHash = Sha256(path);
                    undo.Push(() => { File.Copy(backup, path, overwrite: true); File.Delete(backup); });
                    File.Copy(from, path, overwrite: true);
                    manifest.Replaced.Add(Stamp(new ManifestFile { Path = name, Backup = backupRelative, OriginalSha256 = originalHash }, path, Sha256(path)));
                    log.Write($"  replaced {name} (the game's copy is backed up in {backupRelative})");
                }
                else
                {
                    // A file in a subfolder (OptiPatcher's plugins\): the folders made for it are recorded, so they go again.
                    var folder = Path.GetDirectoryName(path)!;
                    var made = new List<string>();
                    for (var dir = folder; !Directory.Exists(dir); dir = Path.GetDirectoryName(dir)!) made.Insert(0, dir);
                    foreach (var dir in made)
                    {
                        Directory.CreateDirectory(dir);
                        var relativeDir = Path.GetRelativePath(target, dir);
                        manifest.CreatedFolders.Add(relativeDir);
                        undo.Push(() => { TryRemoveEmptyFolder(dir); manifest.CreatedFolders.Remove(relativeDir); });
                    }
                    File.Copy(from, path, overwrite: false);
                    undo.Push(() => File.Delete(path));
                    manifest.Added.Add(Stamp(new ManifestFile { Path = name }, path, Sha256(path)));
                    log.Write($"  added {name}");
                }
            }

            if (plan.OverrideFrom is { } overrideSource && plan.OverrideAs is { } overrideName)
            {
                var live = Path.Combine(target, overrideName);
                var backupRelative = Path.Combine(StateFolder, "overrides", overrideName);
                var backup = Path.Combine(target, backupRelative);
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                File.Copy(live, backup, overwrite: true);
                var backupHash = Sha256(backup);
                if (backupHash != Sha256(live)) throw new IOException($"The copy of OptiScaler's {overrideName} doesn't match.");
                undo.Push(() => { File.Copy(backup, live, overwrite: true); File.Delete(backup); });
                File.Copy(overrideSource, live, overwrite: true);
                var hash = Sha256(live);
                if (hash != Sha256(overrideSource)) throw new IOException($"Your {overrideName} didn't copy correctly.");
                manifest.Overrides ??= new List<FileOverride>();
                manifest.Overrides.Add(new FileOverride
                {
                    Path = overrideName, Kind = plan.OverrideKind ?? "", Sha256 = hash, Version = FileVersions.Read(live),
                    Backup = backupRelative, BackupSha256 = backupHash, AddedUtc = DateTime.UtcNow
                });
                log.Write($"  your {plan.OverrideKind} file is now {overrideName} (OptiScaler's copy kept in {backupRelative})");
            }

            if (manifest.Overrides is { Count: 0 }) manifest.Overrides = null;
            WriteManifest(target, manifest);
            // Nothing to undo any more: drop the temporary copies.
            foreach (var temp in Directory.EnumerateFiles(target, "*.upshift-undo", SearchOption.AllDirectories).ToList())
                try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            // A removed file's folder, when Upshift made it for that file (OptiPatcher's plugins) and it's empty now.
            if (removeAdded is not null && Path.GetDirectoryName(plan.RemoveFile!) is { Length: > 0 } parent
                && manifest.CreatedFolders.Contains(parent, StringComparer.OrdinalIgnoreCase))
            {
                var folder = Path.Combine(target, parent);
                if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    TryRemoveEmptyFolder(folder);
                    if (!Directory.Exists(folder))
                    {
                        manifest.CreatedFolders.RemoveAll(f => f.Equals(parent, StringComparison.OrdinalIgnoreCase));
                        WriteManifest(target, manifest);
                    }
                }
            }
            log.Write("  done");
            return new InstallResult { Success = true, Manifest = manifest, Message = "OptiScaler settings saved." };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"  FAILED: {ex.Message} - putting things back");
            // Every step is tried even when an earlier one fails, so as much as possible is put back.
            var steps = new List<Action> { () => { if (iniBefore is not null) File.WriteAllBytes(iniPath, iniBefore); } };
            steps.AddRange(undo); // a Stack enumerates newest first
            steps.Add(() => File.WriteAllText(Path.Combine(target, StateFolder, ManifestName), manifestBefore));
            foreach (var step in steps)
            {
                try { step(); }
                catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
                {
                    log.Write($"  could not fully put back: {rollback.Message}");
                }
            }
            return new InstallResult { Message = $"The settings couldn't be saved: {ex.Message}" };
        }

        // Puts a file back from its temporary copy. A file that never changed (the step failed before writing it) is
        // left alone, so a file the game has open doesn't stop the rest of the rollback.
        static void PutBack(string keep, string path)
        {
            if (!File.Exists(keep)) return;
            if (!File.Exists(path) || Sha256(path) != Sha256(keep)) File.Copy(keep, path, overwrite: true);
            File.Delete(keep);
        }
    }

    /// <summary>
    /// Settings a build ships commented out, which may be added: AMD-NR's runtime choice (";NrBackend=daniel") is only
    /// written once chosen, and the game asks on first launch while it's missing.
    /// </summary>
    private static bool IsAddableIniKey(string section, string key) =>
        section.Equals("DlssNr", StringComparison.OrdinalIgnoreCase) && key.Equals("NrBackend", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Writes ini values and records each first change with the value it replaced. A null value puts the original back
    /// and forgets the change. When the ini is ours, the manifest's hash follows, so Uninstall still removes it cleanly.
    /// </summary>
    private static void ApplyIni(string target, InstallManifest manifest, IReadOnlyList<IniSetting> settings, InstallLog log, bool fileWasOurs)
    {
        var iniPath = Path.Combine(target, "OptiScaler.ini");
        var ini = IniFile.Load(iniPath);
        foreach (var setting in OptiScalerOptions.ForIni(settings, ini))
        {
            var change = manifest.IniChanges.FirstOrDefault(c =>
                c.Section.Equals(setting.Section, StringComparison.OrdinalIgnoreCase) && c.Key.Equals(setting.Key, StringComparison.OrdinalIgnoreCase));
            var before = ini.Get(setting.Section, setting.Key);

            if (setting.Unrecorded)
            {
                if (setting.Value is null || change is not null || string.Equals(before, setting.Value, StringComparison.Ordinal)) continue;
                ini.Set(setting.Section, setting.Key, setting.Value);
                log.Write($"  ini [{setting.Section}] {setting.Key}: {before} -> {setting.Value} (a change made outside Upshift, undone)");
                continue;
            }

            if (setting.Value is null)
            {
                if (change is null) continue;
                if (change.Original is not null) ini.Set(setting.Section, setting.Key, change.Original);
                manifest.IniChanges.Remove(change);
                log.Write($"  ini [{setting.Section}] {setting.Key}: {before} -> {change.Original} (put back)");
                continue;
            }

            if (string.Equals(before, setting.Value, StringComparison.Ordinal) && change is null) continue;
            if (change is null)
            {
                change = new IniChange { Section = setting.Section, Key = setting.Key, Original = before };
                manifest.IniChanges.Add(change);
            }
            ini.Set(setting.Section, setting.Key, setting.Value);
            change.Current = setting.Value;
            change.ChangedUtc = DateTime.UtcNow;
            if (string.Equals(change.Original, change.Current, StringComparison.Ordinal)) manifest.IniChanges.Remove(change);
            log.Write($"  ini [{setting.Section}] {setting.Key}: {before} -> {setting.Value}");
        }
        ini.Save(iniPath);

        var entry = manifest.Added.FirstOrDefault(f => f.Path.Equals("OptiScaler.ini", StringComparison.OrdinalIgnoreCase));
        if (entry is not null && fileWasOurs) Stamp(entry, iniPath, Sha256(iniPath));
    }

    /// <summary>
    /// Installs made before the rename keep their record in .pcvgs. The first time the app changes such a game, the folder
    /// becomes .upshift and the backup paths in its manifest follow. Returns a message when that couldn't be done.
    /// </summary>
    public static string? MoveLegacyState(string target, InstallLog log)
    {
        var legacy = Path.Combine(target, LegacyStateFolder);
        var current = Path.Combine(target, StateFolder);
        if (!Directory.Exists(legacy)) return null;
        if (Directory.Exists(current))
            return $"This game folder has both {LegacyStateFolder} and {StateFolder}, so nothing was changed. Please report this.";

        try
        {
            Directory.Move(legacy, current);
            var manifestPath = Path.Combine(current, ManifestName);
            if (File.Exists(manifestPath) && JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(manifestPath), Json) is { } m)
            {
                string Fix(string p) => p.StartsWith(LegacyStateFolder + "\\", StringComparison.OrdinalIgnoreCase) ? StateFolder + p[LegacyStateFolder.Length..] : p;
                m.BackupFolder = Fix(m.BackupFolder);
                foreach (var f in m.Replaced.Where(f => f.Backup is not null)) f.Backup = Fix(f.Backup!);
                WriteManifest(target, m);
            }
            log.Write($"  moved {LegacyStateFolder} to {StateFolder} (older install record)");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Put the folder back under its old name so the install stays recognised.
            if (Directory.Exists(current) && !Directory.Exists(legacy))
            {
                try { Directory.Move(current, legacy); } catch (Exception) { }
            }
            return $"The install record in {LegacyStateFolder} couldn't be moved to {StateFolder}: {ex.Message}";
        }
    }

    private static ManifestFile Stamp(ManifestFile file, string path, string sha256)
    {
        var info = new FileInfo(path);
        file.Sha256 = sha256;
        file.Size = info.Length;
        file.LastWriteUtc = info.LastWriteTimeUtc;
        return file;
    }

    private static void WriteManifest(string target, InstallManifest manifest)
    {
        var path = Path.Combine(target, StateFolder, ManifestName);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(manifest, Json));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private static InstallResult Refuse(InstallLog log, string message)
    {
        log.Write("  refused: " + message);
        return new InstallResult { Message = message };
    }

    /// <summary>Every release file and where it goes: OptiScaler.dll under its loading name, the rest as they are.</summary>
    private static IEnumerable<(string From, string Relative)> FilesToCopy(string sourceDir, string proxyName)
    {
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceDir, file);
            if (IsSetupOnly(relative)) continue;
            yield return (file, relative.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase) ? proxyName : relative);
        }
    }

    private static List<string> Rollback(string target, InstallManifest manifest, bool stateDirExisted, InstallLog log)
    {
        var problems = new List<string>();
        foreach (var file in manifest.Added)
        {
            try { File.Delete(Path.Combine(target, file.Path)); log.Write($"  rollback: removed {file.Path}"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problems.Add(file.Path); }
        }
        foreach (var file in manifest.Replaced)
        {
            try
            {
                // The failure may have happened before this file was overwritten; then there's nothing to put back.
                var path = Path.Combine(target, file.Path);
                if (File.Exists(path) && Sha256(path) == file.OriginalSha256)
                {
                    log.Write($"  rollback: {file.Path} was never changed");
                    continue;
                }
                File.Copy(Path.Combine(target, file.Backup!), path, overwrite: true);
                log.Write($"  rollback: restored {file.Path}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problems.Add(file.Path); }
        }
        foreach (var folder in manifest.CreatedFolders.AsEnumerable().Reverse())
            TryRemoveEmptyFolder(Path.Combine(target, folder));

        if (problems.Count == 0)
        {
            try
            {
                var backup = Path.Combine(target, manifest.BackupFolder);
                if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
                var stateDir = Path.Combine(target, StateFolder);
                if (!stateDirExisted) TryRemoveEmptyFolder(stateDir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        log.Write(problems.Count == 0 ? "  rollback complete" : "  rollback incomplete: " + string.Join(", ", problems));
        return problems;
    }

    /// <summary>Removes the folder and any empty folders inside it, keeping every folder that still holds a file.</summary>
    private static void RemoveEmptyFolders(string folder)
    {
        if (!Directory.Exists(folder)) return;
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(folder).ToList()) RemoveEmptyFolders(sub);
            TryRemoveEmptyFolder(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The OptiScaler version a recorded file came with: during a switch, a file still exactly as the release from before
    /// the switch had it is that release's (an overlay build such as the DLSS 5 one keeps them); otherwise the installed one.
    /// </summary>
    public static string? VersionOfFile(string target, InstallManifest manifest, ManifestFile file)
    {
        if (manifest.Switch is { } sw && ReadSwitchOriginal(target, sw) is { } before
            && before.Added.Concat(before.Replaced).Any(f => f.Path.Equals(file.Path, StringComparison.OrdinalIgnoreCase) && f.Sha256 == file.Sha256))
            return sw.FromVersion ?? manifest.Version;
        return manifest.Version;
    }

    /// <summary>The manifest from before a switch to a DLSS 5 build (kept in its return folder), or null.</summary>
    private static InstallManifest? ReadSwitchOriginal(string target, SwitchRecord sw)
    {
        var path = Path.Combine(target, sw.ReturnFolder, "manifest.original.json");
        try { return File.Exists(path) ? JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(path), Json) : null; }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }

    private static void TryRemoveEmptyFolder(string folder)
    {
        try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsOptiScalerDll(string path) =>
        File.Exists(path) && string.Equals(FileVersions.TryGetInfo(path)?.OriginalFilename, "OptiScaler.dll", StringComparison.OrdinalIgnoreCase);

    public static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}

/// <summary>Appends to logs\install-yyyy-MM-dd.log. Every install and uninstall is written here, including failures.</summary>
public sealed class InstallLog
{
    private readonly string _path;
    private readonly object _sync = new();

    public InstallLog(string dataDir)
    {
        var dir = Path.Combine(dataDir, "logs");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, $"install-{DateTime.Now:yyyy-MM-dd}.log");
    }

    public string FilePath => _path;

    public void Write(string line)
    {
        var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [pid {Environment.ProcessId}{(IsElevated ? ", admin" : "")}] {line}{Environment.NewLine}";
        lock (_sync)
        {
            try { File.AppendAllText(_path, text); }
            catch (IOException) { Debug.WriteLine(text); }
        }
    }

    private static bool IsElevated =>
        new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
}
