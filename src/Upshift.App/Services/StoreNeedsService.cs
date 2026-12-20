using System.Diagnostics;
using System.Text.Json;
using Upshift.Core.Hardware;
using Upshift.Core.Install;
using Upshift.Core.Models;
using Upshift.Core.Store;

namespace Upshift.App.Services;

/// <summary>
/// An entry's "needs" on this PC: each one checked (✓/✗) with the button that fixes it, and "Get everything", which does every
/// automatic step in order (store items, official runtimes from the fixed list, then the entry) after one confirmation. Driver,
/// SDK, your own file and game steps are left for the user and listed. What Get everything did is recorded per entry
/// (data\store\gets.json); Undo takes it back, except the shared runtimes (VC++, .NET), which stay and are listed.
/// </summary>
public static class StoreNeedsService
{
    /// <summary>One checklist line. Automatic lines are done by Get everything; PerGame lines are checked on each game.</summary>
    public sealed record Check(string Text, bool Done, string? ActionLabel, string? Action, bool Automatic, bool PerGame = false, bool Blocking = false);

    private static GpuInfo? Gpu => AppServices.Gpu;

    /// <summary>The driver's published version (NVIDIA 617.42, AMD Adrenalin 26.10.1, Intel 32.0.101.x).</summary>
    public static string? DriverVersion => DriverDetails.PublishedVersion(Gpu, AppServices.EffectiveDriver);

    // ---------------- the checklist ----------------

    public static List<Check> Checklist(StoreEntry e)
    {
        var list = new List<Check>();
        var gpu = Gpu;
        var needs = StoreNeeds.For(e);
        if (!needs.Any(n => n.Kind == "gpu"))
            list.Add(new Check(StoreCatalog.FitsGpu(e, gpu) ? $"Works on this PC's card ({gpu?.Name ?? "any card"})" : $"Not for this PC's card ({gpu?.Name ?? "not detected"})",
                StoreCatalog.FitsGpu(e, gpu), null, null, false, Blocking: true));
        if (e.Id == Anr.ComponentId)
            list.Add(new Check("ANR turned on", AppServices.Settings.Current.AnrEnabled, "Turn on", "anr-on", true));
        foreach (var need in needs)
        {
            if (!need.AppliesTo(gpu)) continue;
            if (CheckFor(e, need) is { } check) list.Add(check);
        }
        // Entries without needs (or older store files): what their recipe requires.
        var requires = (e.Recipe ?? new()).Where(s => s.Type == "requires").SelectMany(s => s.Values ?? new()).ToList();
        if (!needs.Any(n => n.Kind == "store" && n.Value == "optiscaler") && requires.Any(v => v is "OptiScaler from Upshift" or "OptiScaler test build") && !needs.Any(n => n.Kind == "store" && n.Value == "optiscaler-test-builds"))
            list.Add(OptiScalerDownloaded());
        if (!needs.Any(n => n.Kind == "store" && n.Value == "optiscaler-test-builds") && requires.Contains("OptiScaler test build"))
            list.Add(new Check("OptiScaler test builds allowed", TestBuilds.Allowed, "Allow", "testbuilds-on", true));
        if (StoreService.Downloads(e).Any())
        {
            var app = e.Type == StoreTypes.App;
            list.Add(new Check(app ? $"{e.Name} in Upshift's folder" : $"{e.Name} downloaded",
                app ? StoreService.AppInstalled(e) is not null : StoreService.Downloaded(e), app ? "Get" : "Download", "download", true));
        }
        if (!needs.Any(n => n.Kind == "user-file"))
            foreach (var step in StoreService.UserFileSteps(e))
                list.Add(UserFile(e, step));
        return list;
    }

    private static Check OptiScalerDownloaded() => new($"OptiScaler {AppServices.OptiScaler.PinnedVersion} downloaded",
        AppServices.OptiScaler.PinnedVersion is { } v && AppServices.Components.TryGetCached(AppServices.OptiScaler, v) is not null, "Download", "optiscaler-download", true);

    private static Check UserFile(StoreEntry e, RecipeStep step) =>
        step.FindInGame && StoreService.UserFileFor(e, step) is null
            // Checked per game: the game's own copy is used when it has one of the accepted versions.
            ? new($"Your {step.FileName}{(step.Versions is { Count: > 0 } v ? " " + string.Join(" or ", v) : "")}: the game's own copy is used when it has one (checked per game); or choose yours",
                false, "Choose file", "user-file:" + step.FileName, false, Blocking: false, PerGame: true)
            : new(step.Optional ? $"Your {step.FileName} (optional)" : $"Your {step.FileName} chosen", StoreService.UserFileFor(e, step) is not null,
                "Choose file", "user-file:" + step.FileName, false, Blocking: !step.Optional);

    private static Check? CheckFor(StoreEntry e, StoreNeed need)
    {
        switch (need.Kind)
        {
            case "store":
            {
                var dep = StoreService.Store.Find(need.Value);
                if (dep is null) return null;
                if (dep.Id == "optiscaler") return OptiScalerDownloaded();
                if (dep.Id == "optiscaler-test-builds") return new Check("OptiScaler test builds allowed", TestBuilds.Allowed, "Allow", "testbuilds-on", true);
                if (dep.Type == StoreTypes.App)
                    return new Check($"{dep.Name} (app) in Upshift's folder", StoreService.AppInstalled(dep) is not null, "Get", "get-app:" + dep.Id, true);
                if (dep.Type is StoreTypes.Recipe or StoreTypes.UserSupplied)
                    return new Check($"{dep.Name} downloaded (added to each game first)", StoreService.Downloaded(dep), "Download", "download:" + dep.Id, true);
                if (dep.Builtin == "helixsr")
                    return new Check("HelixSR set up", HelixSr.ReadState(AppServices.DataDir).IsSetUp, "Open", "open:" + dep.Id, false, Blocking: true);
                return new Check($"{dep.Name}: set it up in its Store panel", false, "Open", "open:" + dep.Id, false);
            }
            case "runtime":
            {
                var runtime = Runtimes.Find(need.Value)!;
                if (!runtime.SystemWide) return new Check($"{runtime.Name} in the game", false, "Get it", "runtime-page:" + runtime.Id, false, PerGame: true);
                return new Check($"{runtime.Name}" + (runtime.Shared ? " (for all of Windows)" : ""), Runtimes.Installed(runtime.Id), "Install", "runtime:" + runtime.Id, true);
            }
            case "driver":
            {
                var (vendor, version) = StoreNeeds.ParseDriver(need.Value)!.Value;
                var have = DriverVersion;
                var met = StoreNeeds.DriverMet(need.Value, have);
                return new Check($"{Vendor(vendor)} driver {version} or newer" + (have is null ? "" : $" (this PC: {have})"), met == true, "Update your driver", "driver:" + vendor, false, Blocking: met == false);
            }
            case "sdk":
            {
                var sdk = Sdks.Find(need.Value)!;
                return new Check($"{sdk.Name} installed (Upshift doesn't install it)", Sdks.Installed(sdk.Id), "Get it", "sdk:" + sdk.Id, false, Blocking: true);
            }
            case "user-file":
                return StoreService.UserFileSteps(e).FirstOrDefault(s => string.Equals(s.FileName, need.Value, StringComparison.OrdinalIgnoreCase)) is { } step
                    ? UserFile(e, step) : null;
            case "game":
            {
                var g = StoreNeeds.GameNeed(need.Value)!;
                if (g.NoOptiScaler) return new Check(g.Text + " (checked per game)", true, null, null, false, PerGame: true);
                return new Check(g.Step is { } gameStep && g.Api is null && !g.DlssFg ? $"In the game: {gameStep}" : g.Text + (g.DlssFg ? " (checked per game)" : ""), true, null, null, false, PerGame: true);
            }
            case "os":
            {
                var build = Environment.OSVersion.Version.Build;
                return new Check($"Windows build {need.Value} or newer (this PC: {build})", StoreNeeds.OsMet(need.Value, build), null, null, false, Blocking: true);
            }
            case "gpu":
            {
                var ok = StoreNeeds.GpuMatches(need.Value, Gpu);
                return new Check((ok ? "Works on this PC's card" : "Not for this PC's card") + $" ({Gpu?.Name ?? "not detected"})", ok, null, null, false, Blocking: true);
            }
        }
        return null;
    }

    private static string Vendor(string v) => v switch { "nvidia" => "NVIDIA", "amd" => "AMD", _ => "Intel" };

    /// <summary>The first unmet step only the user can do (driver, SDK, your file, Windows, card), or null.</summary>
    public static Check? Blocker(StoreEntry e) => Checklist(e).FirstOrDefault(c => c.Blocking && !c.Done);

    /// <summary>Where "Update your driver" goes: the newer driver Upshift's check found, else the vendor's driver page.</summary>
    public static string DriverPage(string vendor) =>
        DriverUpdates.Newer is { } newer && string.Equals(Gpu?.Vendor.ToString(), vendor, StringComparison.OrdinalIgnoreCase) ? newer.ReleaseNotesUrl
        : vendor switch
        {
            "nvidia" => "https://www.nvidia.com/en-us/geforce/drivers/",
            "amd" => "https://www.amd.com/en/support/download/drivers.html",
            _ => "https://www.intel.com/content/www/us/en/download/785597/intel-arc-iris-xe-graphics-windows.html"
        };

    // ---------------- Get everything ----------------

    /// <summary>What Get everything would do (in order) and what's left for the user.</summary>
    public sealed record Plan(List<string> Steps, List<string> Left);

    public static Plan PlanFor(StoreEntry e)
    {
        var steps = new List<string>();
        var left = new List<string>();
        foreach (var check in Checklist(e))
        {
            if (check.Done && !check.PerGame) continue;
            if (check.PerGame) { if (check.Text.StartsWith("In the game:") || check.Action is not null) left.Add(check.Text); continue; }
            if (!check.Automatic) { if (check.Action is not null || check.Blocking) left.Add(check.Text); continue; }
            steps.Add(Describe(e, check));
        }
        foreach (var need in StoreNeeds.For(e).Where(n => n.Kind == "game" && n.AppliesTo(Gpu)))
            if (StoreNeeds.GameNeed(need.Value) is { DlssFg: true, Step: { } step } && !left.Contains("In the game: " + step)) left.Add("In the game: " + step);
        return new Plan(steps, left);
    }

    private static string Describe(StoreEntry e, Check check) => check.Action switch
    {
        "anr-on" => "Turn on ANR (Settings > Store & add-ons)",
        "testbuilds-on" => "Allow OptiScaler test builds (Settings > OptiScaler)",
        "optiscaler-download" => $"Download OptiScaler {AppServices.OptiScaler.PinnedVersion} from github.com/{AppServices.OptiScaler.Repo}",
        "download" when e.Type == StoreTypes.App => $"Get {e.Name} from {e.Repo} into Upshift's folder",
        "download" => $"Download {e.Name} from {e.Repo}",
        { } a when a.StartsWith("get-app:") && StoreService.Store.Find(a[8..]) is { } dep => $"Get {dep.Name} from {dep.Repo} into Upshift's folder",
        { } a when a.StartsWith("download:") && StoreService.Store.Find(a[9..]) is { } dep => $"Download {dep.Name} from {dep.Repo}",
        { } a when a.StartsWith("runtime:") && Runtimes.Find(a[8..]) is { } r =>
            $"Install {r.Name} for all of Windows ({r.Size}, from {r.Vendor}; Windows asks for permission)",
        _ => check.Text
    };

    /// <summary>What Get everything did for an entry, for Undo.</summary>
    public sealed class GetRecord
    {
        public string EntryId { get; set; } = "";
        public List<string> AppsGot { get; set; } = new();
        public List<string> Downloaded { get; set; } = new();
        public List<string> Runtimes { get; set; } = new();
        public bool TurnedOnAnr { get; set; }
        public bool AllowedTestBuilds { get; set; }
        public DateTime WhenUtc { get; set; }
    }

    private static string RecordsPath => Path.Combine(AppServices.DataDir, "store", "gets.json");

    public static List<GetRecord> Records()
    {
        try { return File.Exists(RecordsPath) ? JsonSerializer.Deserialize<List<GetRecord>>(File.ReadAllText(RecordsPath)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    private static void Save(List<GetRecord> records)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RecordsPath)!);
        if (records.Count == 0) { if (File.Exists(RecordsPath)) File.Delete(RecordsPath); return; }
        File.WriteAllText(RecordsPath, JsonSerializer.Serialize(records, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static GetRecord? RecordFor(StoreEntry e) => Records().FirstOrDefault(r => r.EntryId == e.Id);

    /// <summary>
    /// Does every automatic step in order: switches, OptiScaler, dependency apps and downloads, runtimes, then the entry itself
    /// (an app into Upshift's folder, a recipe downloaded). Stops at the first failure and says what was done. Returns null or why.
    /// </summary>
    public static async Task<string?> GetEverythingAsync(StoreEntry e, IProgress<string>? progress)
    {
        if (Blocker(e) is { Action: null } stop) return $"Can't be got on this PC: {stop.Text}.";
        var record = RecordFor(e) ?? new GetRecord { EntryId = e.Id };
        record.WhenUtc = DateTime.UtcNow;
        try
        {
            foreach (var check in Checklist(e).Where(c => c.Automatic && !c.Done && !c.PerGame))
            {
                switch (check.Action)
                {
                    case "anr-on":
                        SaveSetting(s => { s.AnrEnabled = true; s.AnrNoticeShown = true; });
                        record.TurnedOnAnr = true;
                        break;
                    case "testbuilds-on":
                        SaveSetting(s => { s.OptiScalerTestBuilds = true; s.TestBuildsNoticeShown = true; });
                        record.AllowedTestBuilds = true;
                        AppServices.Updates.NotifyChanged();
                        progress?.Report("Looking for the newest OptiScaler test build…");
                        await TestBuilds.CheckAsync();
                        break;
                    case "optiscaler-download":
                        await AppServices.Components.EnsureAsync(AppServices.OptiScaler, AppServices.OptiScaler.PinnedVersion!, progress, CancellationToken.None);
                        break;
                    case { } a when a.StartsWith("get-app:") && StoreService.Store.Find(a[8..]) is { } dep:
                        if (await StoreService.GetAppAsync(dep, progress) is { } appWhy) return Stopped(record, $"{dep.Name}: {appWhy}");
                        record.AppsGot.Add(dep.Id);
                        break;
                    case { } a when a.StartsWith("download:") && StoreService.Store.Find(a[9..]) is { } dep:
                        await StoreService.DownloadAsync(dep, progress);
                        record.Downloaded.Add(dep.Id);
                        break;
                    case { } a when a.StartsWith("runtime:"):
                        if (await InstallRuntimeAsync(a[8..], progress) is { } rtWhy) return Stopped(record, rtWhy);
                        record.Runtimes.Add(a[8..]);
                        break;
                    case "download" when e.Type == StoreTypes.App:
                        if (await StoreService.GetAppAsync(e, progress) is { } why) return Stopped(record, why);
                        record.AppsGot.Add(e.Id);
                        break;
                    case "download":
                        await StoreService.DownloadAsync(e, progress);
                        record.Downloaded.Add(e.Id);
                        break;
                }
            }
        }
        catch (Core.Components.ComponentDownloadException ex) { return Stopped(record, ex.Message); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException) { return Stopped(record, ex.Message); }
        Keep(record);
        AppServices.RaiseEffectiveGpuChanged();
        return null;
    }

    private static string Stopped(GetRecord record, string why)
    {
        Keep(record);   // what was done so far can still be undone
        return Helpers.ScreenText.Clean(why) + " What was done before that is kept; Undo takes it back.";
    }

    private static void Keep(GetRecord record)
    {
        var records = Records();
        records.RemoveAll(r => r.EntryId == record.EntryId);
        if (record.AppsGot.Count + record.Downloaded.Count + record.Runtimes.Count > 0 || record.TurnedOnAnr || record.AllowedTestBuilds) records.Add(record);
        Save(records);
    }

    /// <summary>Undo: the apps and downloads Get everything got (unless a game or another entry still uses them), the switches it
    /// turned on; shared runtimes stay and are listed. Returns the summary.</summary>
    public static string Undo(StoreEntry e)
    {
        if (RecordFor(e) is not { } record) return "Nothing to undo.";
        var others = Records().Where(r => r.EntryId != e.Id).ToList();
        var done = new List<string>();
        var kept = new List<string>();
        foreach (var id in record.AppsGot)
        {
            if (StoreService.Store.Find(id) is not { } app) continue;
            if (others.Any(o => o.AppsGot.Contains(id))) { kept.Add($"{app.Name} (another entry uses it)"); continue; }
            if (StoreService.RemoveApp(app) is { } why) kept.Add($"{app.Name} ({why})"); else done.Add($"{app.Name} removed");
        }
        foreach (var id in record.Downloaded)
        {
            if (StoreService.Store.Find(id) is not { } dep) continue;
            if (StoreService.Games(id).Count > 0 || others.Any(o => o.Downloaded.Contains(id))) { kept.Add($"{dep.Name}'s download (in use)"); continue; }
            StoreService.DeleteDownloads(dep);
            done.Add($"{dep.Name}'s download deleted");
        }
        if (record.TurnedOnAnr && !others.Any(o => o.TurnedOnAnr) && StoreService.Games(Anr.ComponentId).Count == 0) { SaveSetting(s => s.AnrEnabled = false); done.Add("ANR turned off"); }
        if (record.AllowedTestBuilds && !others.Any(o => o.AllowedTestBuilds) && GameUpdates.GamesOnTestBuild().Count == 0)
        {
            SaveSetting(s => s.OptiScalerTestBuilds = false);
            AppServices.Updates.NotifyChanged();
            done.Add("test builds no longer allowed");
        }
        foreach (var id in record.Runtimes) if (Runtimes.Find(id) is { Shared: true } r) kept.Add($"{r.Name} (shared by other programs, so it stays installed)");
        var records = Records();
        records.RemoveAll(r => r.EntryId == e.Id);
        Save(records);
        AppServices.RaiseEffectiveGpuChanged();
        return (done.Count == 0 ? "Nothing was removed." : "Done: " + string.Join(", ", done) + ".") + (kept.Count == 0 ? "" : " Kept: " + string.Join("; ", kept) + ".");
    }

    /// <summary>The switches went back off another way (Undo set-up): the Get everything record forgets them, and goes when empty.</summary>
    public static void ForgetSwitches(string entryId)
    {
        var records = Records();
        if (records.FirstOrDefault(r => r.EntryId == entryId) is not { } record) return;
        if (!AppServices.Settings.Current.AnrEnabled) record.TurnedOnAnr = false;
        if (!AppServices.Settings.Current.OptiScalerTestBuilds) record.AllowedTestBuilds = false;
        records.RemoveAll(r => r.EntryId == entryId);
        Save(records);
        Keep(record);
    }

    private static void SaveSetting(Action<Core.Services.AppSettings> change)
    {
        var settings = AppServices.Settings.Current;
        change(settings);
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ---------------- runtimes ----------------

    /// <summary>
    /// Downloads an official runtime from its vendor (the fixed list only), checks it (signature; Microsoft's SHA-512 for .NET),
    /// and runs it with Windows' permission prompt, quietly, with no restart. Returns null, or why it wasn't installed.
    /// </summary>
    public static async Task<string?> InstallRuntimeAsync(string id, IProgress<string>? progress)
    {
        if (Runtimes.Find(id) is not { SystemWide: true } runtime) return $"{id} isn't a runtime Upshift installs.";
        if (Runtimes.Installed(id)) return null;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        string url;
        string? sha512 = null;
        if (id == "vcredist-x64") url = Runtimes.VcRedistUrl;
        else if (id.StartsWith("dotnet-desktop-") && int.TryParse(id["dotnet-desktop-".Length..], out var major)
                 && await Runtimes.DotNetDesktopAsync(major, http, CancellationToken.None) is { } found) (url, sha512) = found;
        else return $"Microsoft's download for {runtime.Name} wasn't found.";
        if (!Runtimes.OfficialMicrosoftUrl(url)) return $"{runtime.Name}'s address isn't Microsoft's own, so it wasn't used.";

        var folder = Path.Combine(AppServices.DataDir, "runtimes");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, id + ".exe");
        try
        {
            progress?.Report($"Downloading {runtime.Name}…");
            await using (var target = File.Create(file))
            await using (var source = await http.GetStreamAsync(url))
                await source.CopyToAsync(target);
            if (Runtimes.CheckInstaller(runtime, file, sha512) is { } bad) return bad;
            progress?.Report($"Installing {runtime.Name} (Windows asks for permission)…");
            int exit;
            try
            {
                using var process = Process.Start(new ProcessStartInfo(file, "/install /quiet /norestart") { UseShellExecute = true, Verb = "runas" })!;
                await process.WaitForExitAsync();
                exit = process.ExitCode;
            }
            catch (System.ComponentModel.Win32Exception) { return $"{runtime.Name} wasn't installed: Windows' permission was refused."; }
            if (!Runtimes.InstallerSucceeded(exit)) return $"{runtime.Name}'s installer ended with code {exit}; it may not be installed.";
            return Runtimes.Installed(id) ? null : $"{runtime.Name}'s installer finished but it isn't found. Restart Windows and press Check again.";
        }
        finally
        {
            try { if (File.Exists(file)) File.Delete(file); } catch (IOException) { }
        }
    }
}
