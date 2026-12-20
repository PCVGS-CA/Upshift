using Upshift.Core.Catalog;
using Upshift.Core.Components;
using Upshift.Core.Install;
using Upshift.Core.Models;
using Upshift.Core.Store;
using Upshift.Core.UserFiles;

namespace Upshift.App.Services;

/// <summary>
/// The Upscaler Store in the app: the entries (store.json, built in or a newer copy from the repo), what can go into which
/// game, and adding, taking out and going back a version. Downloads come only from the entry's own GitHub repo, through the
/// component store with <c>RequireDigest</c> (no GitHub SHA-256, or a different one → refused). Recipes whose downloads say
/// "latest" are checked at start-up and once a day: "Ask first" (default) or automatic, never while the game runs; a game
/// taken back a version is left alone until "Use the newest". Before an OptiScaler update, undo or switch the game's add-ons
/// come out (OptiScaler refuses otherwise); an update puts them back when they still fit.
/// </summary>
public static class StoreService
{
    private static StoreCatalog? _store;
    public static StoreCatalog Store
    {
        get
        {
            if (_store is not null) return _store;
            _store = StoreCatalog.Load(AppServices.DataDir);
            ForeignSetups.Entries = _store.Entries;   // the install checks (OptiScaler's Preview, Update, Repair) read it
            return _store;
        }
    }

    /// <summary>
    /// Entries kept out of sight while AMDNR is the route on this Radeon card: Upshift's DLSS 5 build and its AMD-NR recipe
    /// (AMDNR Launcher does both). Settings > OptiScaler's "Use OptiScaler on my Radeon instead of AMDNR" brings them back.
    /// </summary>
    public static bool HiddenForAmdnr(StoreEntry entry) =>
        AppServices.AmdnrActive && (entry.Builtin == "dlss5" || entry.Id == "amd-nr");

    /// <summary>A game set up by a separate app (AMDNR Launcher, NeuralHub), from its files in the exe folder.</summary>
    public static List<ForeignSetup> ForeignSetupsIn(GameInfo game) => ForeignSetups.Find(game.TargetDir, Store.Entries);

    /// <summary>A message for the Library ("ANR updated to FG-V.B16: …"), and whether it offers "Update now".</summary>
    public static event Action<string, bool>? Notice;

    // ---------------- what fits ----------------

    public static StoreContext Context(GameInfo game) => new()
    {
        GpuVendor = AppServices.Gpu?.Vendor.ToString().ToLowerInvariant(),
        GpuGeneration = AppServices.Gpu?.Generation,
        Api = game.Api.ToString(),
        TestBuildComponentId = GameUpdates.TestBuild?.Id
    };

    public static bool WorksOnThisPc(StoreEntry entry) => StoreCatalog.FitsGpu(entry, AppServices.Gpu);

    /// <summary>Why the entry can't go into this game, or null when it can.</summary>
    public static string? WhyNot(StoreEntry entry, GameInfo game)
    {
        if (!entry.Installable) return "Nothing is installed for this one.";
        if (game.HasAntiCheat) return "Not for games with anti-cheat.";
        if (game.TargetDir is null) return "The game's folder isn't known.";
        if (entry.Type == StoreTypes.AuthorSetup && AuthorSetup.Blocked(AppServices.DataDir).TryGetValue(entry.Id, out var why))
            return $"Can't be managed safely on this PC: {why}";
        if (!StoreCatalog.FitsGpu(entry, AppServices.Gpu)) return "Not for this graphics card.";
        if (!StoreCatalog.FitsApi(entry, game.Api)) return $"Only for {string.Join(" or ", entry.Apis)} games.";
        return OptiScalerInstaller.StoreRequirementProblem(entry, game.TargetDir, Context(game));
    }

    public static IReadOnlyList<StoreInstalled> InGame(GameInfo game) =>
        game.TargetDir is { } dir ? OptiScalerInstaller.ReadStoreRecord(dir).Entries : Array.Empty<StoreInstalled>();

    public static StoreInstalled? InGame(GameInfo game, string entryId) => InGame(game).FirstOrDefault(e => e.EntryId == entryId);

    // ---------------- downloads ----------------

    private static string RepoOf(StoreEntry entry) => new Uri(entry.Repo).AbsolutePath.Trim('/');

    private static CatalogComponent Component(StoreEntry entry, string downloadId, string asset)
    {
        // A download with a fixed tag and a SHA-256 (OptiPatcher): checked against that too, besides GitHub's digest.
        var step = entry.Recipe?.FirstOrDefault(s => s.Type == "download" && s.Id == downloadId);
        // Only the paths the recipe's extract step names are unpacked; NVIDIA's own and modified files never are.
        var extract = entry.Recipe?.FirstOrDefault(s => s.Type == "extract" && s.From == downloadId);
        return new()
        {
            Id = $"store-{entry.Id}-{downloadId}", Name = entry.Name, Kind = "store", Repo = RepoOf(entry), AssetPattern = asset, RequireDigest = true,
            PinnedVersion = step?.Sha256 is not null ? step.Tag : null, PinnedSha256 = step?.Sha256,
            KeepPaths = extract?.Only, SkipNeverDownloaded = !StoreCatalog.NvidiaBundleAllowed(entry)
        };
    }

    public static IEnumerable<(string Id, string Asset, string Tag)> Downloads(StoreEntry entry) =>
        entry.Type == StoreTypes.AuthorSetup && entry.Setup is { } s ? new[] { ("setup", s.Asset, s.Tag) }
        : entry.Type == StoreTypes.App && entry.App is { Asset: { } a } app ? new[] { ("app", a, app.Tag) }
        : (entry.Recipe ?? new()).Where(x => x.Type == "download").Select(x => (x.Id!, x.Asset!, x.Tag!));

    /// <summary>Whether every download the entry needs is already in Upshift's folder (any version for "latest").</summary>
    public static bool Downloaded(StoreEntry entry) => Downloads(entry).All(d =>
    {
        var component = Component(entry, d.Id, d.Asset);
        return d.Tag == "latest" ? AppServices.Components.Downloaded(component).Any() : AppServices.Components.TryGetCached(component, d.Tag) is not null;
    });

    /// <summary>Deletes every downloaded version of the entry's downloads (Undo of Get everything, when no game uses it).</summary>
    public static void DeleteDownloads(StoreEntry entry)
    {
        foreach (var (id, asset, _) in Downloads(entry))
        {
            var component = Component(entry, id, asset);
            foreach (var cached in AppServices.Components.Downloaded(component).ToList())
                try { AppServices.Components.Remove(component, cached.Version); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        return http;
    }

    /// <summary>
    /// The release's "&lt;asset&gt;.sha256" must name the same SHA-256 as GitHub's digest for the asset (the download itself is then
    /// checked against that digest by the component store). Missing or different: nothing is downloaded.
    /// </summary>
    private static async Task CheckSha256FileAsync(CatalogComponent component, string tag)
    {
        var release = await AppServices.Components.GitHub.GetReleaseAsync(component.Repo, tag, CancellationToken.None);
        if (ComponentStore.PickAsset(component, release) is not { Sha256: { } digest } asset)
            throw new ComponentDownloadException($"{component.Name} {tag} has no file with a GitHub checksum.");
        if (release.Assets.FirstOrDefault(a => a.Name.Equals(asset.Name + ".sha256", StringComparison.OrdinalIgnoreCase)) is not { } side
            || !Uri.TryCreate(side.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
            throw new ComponentDownloadException($"{component.Name} {tag} has no {asset.Name}.sha256 next to it, so it wasn't downloaded.");
        var text = await Http.GetStringAsync(url);
        var listed = System.Text.RegularExpressions.Regex.Match(text, "[0-9a-fA-F]{64}").Value.ToLowerInvariant();
        if (listed != digest)
            throw new ComponentDownloadException($"{asset.Name}.sha256 doesn't match GitHub's checksum for {asset.Name}, so it wasn't downloaded.");
    }

    /// <summary>Downloads what the entry needs now (the Store's "Download" before adding it to a game).</summary>
    public static async Task DownloadAsync(StoreEntry entry, IProgress<string>? progress) => await EnsureAsync(entry, null, progress);

    // ---------------- user files (a recipe's user-file steps) ----------------

    public static IEnumerable<RecipeStep> UserFileSteps(StoreEntry entry) => (entry.Recipe ?? new()).Where(s => s.Type == "user-file");

    /// <summary>Upshift's copy of the user's file for this entry (data\store-user\&lt;id&gt;), so updates can put it back.</summary>
    public static string KeptUserFile(StoreEntry entry, RecipeStep step) => Path.Combine(AppServices.DataDir, "store-user", entry.Id, step.FileName!);

    /// <summary>The user's file for the step: Upshift's kept copy, or the DLSS 5 file from Settings > Your files (copied in when it passes).</summary>
    public static string? UserFileFor(StoreEntry entry, RecipeStep step)
    {
        var kept = KeptUserFile(entry, step);
        if (File.Exists(kept) && OptiScalerInstaller.UserFileProblem(step, kept) is null) return kept;
        if (step.FileName!.Equals(UserFileStore.FileNameFor(UserFileKind.DlssNr), StringComparison.OrdinalIgnoreCase)
            && AppServices.UserFiles.Get(UserFileKind.DlssNr) is { } settingsFile && File.Exists(settingsFile.Path)
            && OptiScalerInstaller.UserFileProblem(step, settingsFile.Path) is null)
            return settingsFile.Path;
        return null;
    }

    /// <summary>
    /// A user-file step's file anywhere in the game's folders (games ship nvngx_dlssd.dll in plugin folders), passing the step's
    /// checks (name, version, signer); null when there's none. Only reads the game's files.
    /// </summary>
    public static string? FindUserFileInGame(RecipeStep step, GameInfo game)
    {
        foreach (var root in new[] { game.TargetDir, game.InstallDir }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 8 };
                foreach (var path in Directory.EnumerateFiles(root, step.FileName!, options))
                    if (!path.Contains(@"\.upshift\", StringComparison.OrdinalIgnoreCase) && OptiScalerInstaller.UserFileProblem(step, path) is null) return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>The step is met for this game: Upshift's kept copy, the game's own copy where it's read, or one found in the game.</summary>
    public static bool UserFileReady(StoreEntry entry, RecipeStep step, GameInfo game) =>
        UserFileFor(entry, step) is not null
        || (step.FindInGame && ((game.TargetDir is { } t && OptiScalerInstaller.GameHasUserFile(entry, step, t, AppServices.DataDir, null) is not null)
                                || FindUserFileInGame(step, game) is not null));

    /// <summary>Checks the chosen file and keeps a copy for the entry. Returns null, or why it wasn't accepted.</summary>
    public static string? SetUserFile(StoreEntry entry, RecipeStep step, string path)
    {
        if (OptiScalerInstaller.UserFileProblem(step, path) is { } why) return why;
        var kept = KeptUserFile(entry, step);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
            if (!Path.GetFullPath(path).Equals(Path.GetFullPath(kept), StringComparison.OrdinalIgnoreCase)) File.Copy(path, kept, true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Helpers.ScreenText.Clean(ex.Message); }
    }

    /// <summary>The user files for a plan, each copied into Upshift's folder first (the installer and its UAC helper accept only those).</summary>
    private static Dictionary<string, string> UserFilesForPlan(StoreEntry entry, GameInfo game)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var step in UserFileSteps(entry))
        {
            // The game's own copy where the add-on reads it is used in place; one elsewhere in the game is copied in.
            if (step.FindInGame && game.TargetDir is { } t && OptiScalerInstaller.GameHasUserFile(entry, step, t, AppServices.DataDir, null) is not null) continue;
            var path = UserFileFor(entry, step) ?? (step.FindInGame ? FindUserFileInGame(step, game) : null);
            if (path is null) continue;
            var kept = KeptUserFile(entry, step);
            if (!path.Equals(kept, StringComparison.OrdinalIgnoreCase)) SetUserFile(entry, step, path);
            if (File.Exists(kept)) files[step.FileName!] = kept;
        }
        return files;
    }

    // ---------------- apps (kept in data\apps\<id>) ----------------

    public static StoreAppRecord? AppInstalled(StoreEntry entry) => StoreApps.Installed(AppServices.DataDir, entry.Id);

    /// <summary>"Get" / "Update": the newest release (or the entry's tag) into data\apps\&lt;id&gt;. Returns null, or why not.</summary>
    public static async Task<string?> GetAppAsync(StoreEntry entry, IProgress<string>? progress)
    {
        if (entry.App?.SteamAppId is not null) return "This one comes from Steam.";
        try
        {
            var (sources, version, released) = await EnsureAsync(entry, null, progress);
            progress?.Report($"Putting {entry.Name} in Upshift's folder…");
            var problem = await Task.Run(() => StoreApps.Install(AppServices.DataDir, entry, sources["app"], version, released));
            if (problem is null) AppChanged?.Invoke(entry.Id);
            return problem is null ? null : Helpers.ScreenText.Clean(problem);
        }
        catch (ComponentDownloadException ex) { return Helpers.ScreenText.Clean(ex.Message); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException) { return Helpers.ScreenText.Clean(ex.Message); }
    }

    public static string? RemoveApp(StoreEntry entry)
    {
        var problem = StoreApps.Remove(AppServices.DataDir, entry.Id);
        if (problem is null) AppChanged?.Invoke(entry.Id);
        return problem is null ? null : Helpers.ScreenText.Clean(problem);
    }

    public static string? OpenApp(StoreEntry entry)
    {
        if (entry.App?.SteamAppId is { } steam)
        {
            var installed = Core.Discovery.SteamSource.AppInstalled(steam);
            return LaunchUri(installed ? $"steam://rungameid/{steam}" : $"steam://store/{steam}", entry.Repo);
        }
        return StoreApps.Open(AppServices.DataDir, entry) is { } why ? Helpers.ScreenText.Clean(why) : null;
    }

    /// <summary>"Run setup" for an app installed by its own setup (NeuralHub): the author's setup, unelevated by Upshift.</summary>
    public static string? RunAppSetup(StoreEntry entry) =>
        StoreApps.RunSetup(AppServices.DataDir, entry) is { } why ? Helpers.ScreenText.Clean(why) : null;

    /// <summary>An app installed by its own setup: its program when Windows lists it.</summary>
    public static string? InstalledProgram(StoreEntry entry) => entry.App?.Installs is { } i ? StoreApps.InstalledProgram(i) : null;

    /// <summary>A driver feature's "Open": the vendor's app when it's installed, else the vendor's page.</summary>
    public static string? OpenDriverApp(StoreEntry entry)
    {
        if (entry.Driver is { } d && DriverApps.Find(d.Vendor) is { } exe)
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true })?.Dispose(); return null; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        return LaunchUri(entry.Repo, null);
    }

    private static string? LaunchUri(string uri, string? fallback)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose(); return null; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (fallback is not null && Uri.TryCreate(fallback, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps) return LaunchUri(fallback, null);
            return Helpers.ScreenText.Clean(ex.Message);
        }
    }

    /// <summary>An app was added, updated or removed (pages redraw their buttons).</summary>
    public static event Action<string>? AppChanged;

    /// <summary>The newest regular release of the entry's repo with a matching asset that GitHub gives a SHA-256 for.</summary>
    public static async Task<ReleaseInfo?> NewestAsync(StoreEntry entry, string asset, bool fromCache = false)
    {
        var repo = RepoOf(entry);
        var list = fromCache ? AppServices.Components.GitHub.GetCachedReleases(repo) : await AppServices.Components.GitHub.GetReleasesAsync(repo, CancellationToken.None);
        var component = Component(entry, "x", asset);
        return list?.Releases.Where(r => !r.Prerelease && ComponentStore.PickAsset(component, r) is { Sha256: not null })
            .OrderByDescending(r => r.Published).FirstOrDefault();
    }

    /// <summary>Downloads (or finds) every release the entry needs: by tag, or the newest for "latest" (or <paramref name="version"/>).</summary>
    public static async Task<(Dictionary<string, string> Sources, string Version, DateTimeOffset? Released)> EnsureAsync(StoreEntry entry, string? version, IProgress<string>? progress)
    {
        var sources = new Dictionary<string, string>();
        var tags = new List<string>();
        DateTimeOffset? released = null;
        var versions = version?.Split(" + ");
        var i = 0;
        foreach (var (id, asset, tag) in Downloads(entry))
        {
            var component = Component(entry, id, asset);
            string chosen;
            if (versions is not null && i < versions.Length) chosen = versions[i];
            else if (tag == "latest") chosen = (await NewestAsync(entry, asset))?.Tag ?? throw new ComponentDownloadException($"No release of {entry.Name} with a GitHub checksum was found.");
            else chosen = tag;
            var keep = Games(entry.Id).Select(g => g.Installed.Version.Split(" + ").ElementAtOrDefault(i)).OfType<string>().Distinct().ToList();
            if (entry.Recipe?.FirstOrDefault(s => s.Type == "download" && s.Id == id) is { Sha256File: true })
                await CheckSha256FileAsync(component, chosen);
            var cached = await AppServices.Components.EnsureAsync(component, chosen, progress, CancellationToken.None, keep: keep);
            sources[id] = cached.Folder;
            tags.Add(chosen);
            released ??= (await AppServices.Components.GitHub.GetReleaseAsync(component.Repo, chosen, CancellationToken.None)).Published;
            i++;
        }
        return (sources, string.Join(" + ", tags), released);
    }

    // ---------------- per game ----------------

    public static List<(GameInfo Game, StoreInstalled Installed)> Games(string entryId) =>
        AppServices.Library.Current.Select(g => (Game: g, Installed: InGame(g, entryId))).Where(x => x.Installed is not null).Select(x => (x.Game, x.Installed!)).ToList();

    /// <summary>Adds the entry (newest, or a given version) to a game, inside the one-change-at-a-time gate.</summary>
    public static Task<InstallResult> AddAsync(StoreEntry entry, GameInfo game, IProgress<string>? progress, string? version = null, string? userFile = null) =>
        GameUpdates.RunExclusiveAsync(game, () => AddInGateAsync(entry, game, progress, version, userFile));

    private static async Task<InstallResult> AddInGateAsync(StoreEntry entry, GameInfo game, IProgress<string>? progress, string? version, string? userFile)
    {
        if (WhyNot(entry, game) is { } why) return Fail(why);
        if (UserFileSteps(entry).FirstOrDefault(s => !s.Optional && !UserFileReady(entry, s, game)) is { } missing)
            return Fail(missing.FindInGame
                ? $"The game has no {missing.FileName} {string.Join(" or ", missing.Versions ?? new())}: choose yours in the Store first."
                : $"Choose your {missing.FileName} first.");
        if (AppServices.PretendGpu is not null) return Fail("A pretend graphics card is set in Settings, so nothing is installed. Turn it off first.");
        if (entry.Type == StoreTypes.UserSupplied)
        {
            // The user's file is kept in Upshift's folder, so it can go back in after an OptiScaler update.
            var kept = Path.Combine(AppServices.DataDir, "store-user", entry.Id, entry.UserFile!.FileName);
            if (userFile is not null)
            {
                if (!Path.GetFileName(userFile).Equals(entry.UserFile.FileName, StringComparison.OrdinalIgnoreCase))
                    return Fail($"Choose a file called {entry.UserFile.FileName}.");
                Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                File.Copy(userFile, kept, true);
            }
            if (!File.Exists(kept)) return Fail($"Choose your {entry.UserFile.FileName} first.");
            userFile = kept;
        }
        var (sources, tags, released) = entry.Type == StoreTypes.UserSupplied ? (new Dictionary<string, string>(), "", (DateTimeOffset?)null) : await EnsureAsync(entry, version, progress);
        progress?.Report(entry.Type == StoreTypes.AuthorSetup ? $"Running {entry.Name}'s setup…" : $"Adding {entry.Name} to {game.Name}…");
        return await InstallRunner.RunAsync(new InstallPlan
        {
            Operation = entry.Type == StoreTypes.AuthorSetup ? InstallOperation.StoreSetup : InstallOperation.StoreAdd,
            GameId = game.Id, GameName = game.Name, TargetDir = game.TargetDir!, ComponentName = entry.Name,
            StoreEntryJson = System.Text.Json.JsonSerializer.Serialize(entry, CatalogLoader.JsonOptions), StoreEntryId = entry.Id,
            StoreSources = sources, Version = tags, Released = released, StoreContext = Context(game), AddFileFrom = userFile,
            StoreUserFiles = UserFilesForPlan(entry, game)
        });
    }

    /// <summary>Takes the entry out: the game is exactly as before it was added.</summary>
    public static Task<InstallResult> RemoveAsync(GameInfo game, string entryId, IProgress<string>? progress) =>
        GameUpdates.RunExclusiveAsync(game, async () =>
        {
            SetHeld(game, entryId, false);
            progress?.Report($"Taking it out of {game.Name}…");
            return await InstallRunner.RunAsync(new InstallPlan { Operation = InstallOperation.StoreRemove, GameId = game.Id, GameName = game.Name, TargetDir = game.TargetDir!, StoreEntryId = entryId });
        });

    /// <summary>The downloaded version before the game's one (single-download recipes on "latest"); updates then leave the game alone.</summary>
    public static CachedComponent? PreviousOf(StoreEntry entry, string? version)
    {
        if (version is null || Downloads(entry).ToList() is not { Count: 1 } list || list[0].Tag != "latest") return null;
        var component = Component(entry, list[0].Id, list[0].Asset);
        var cachedList = AppServices.Components.GitHub.GetCachedReleases(component.Repo)?.Releases;
        DateTimeOffset? Date(string tag) => cachedList?.FirstOrDefault(r => r.Tag == tag)?.Published;
        var current = Date(version);
        return AppServices.Components.Downloaded(component)
            .Where(d => d.Version != version && (current is null || Date(d.Version) is not { } dt || dt < current))
            .OrderByDescending(d => Date(d.Version) ?? DateTimeOffset.MinValue).FirstOrDefault();
    }

    public static async Task<InstallResult> GoBackAsync(StoreEntry entry, GameInfo game, IProgress<string>? progress)
    {
        if (InGame(game, entry.Id) is not { } installed || PreviousOf(entry, installed.Version) is not { } previous)
            return Fail("No earlier version is in Upshift's folder.");
        var result = await AddAsync(entry, game, progress, previous.Version);
        if (result.Success) SetHeld(game, entry.Id, true);
        return result;
    }

    public static async Task<InstallResult> UseNewestAsync(StoreEntry entry, GameInfo game, IProgress<string>? progress)
    {
        SetHeld(game, entry.Id, false);
        return await AddAsync(entry, game, progress);
    }

    public static bool IsHeld(GameInfo game, string entryId) => AppServices.Settings.Current.StoreHeld.Contains($"{game.Id}|{entryId}");

    private static void SetHeld(GameInfo game, string entryId, bool held)
    {
        var settings = AppServices.Settings.Current;
        var key = $"{game.Id}|{entryId}";
        if (held == settings.StoreHeld.Contains(key)) return;
        if (held) settings.StoreHeld.Add(key); else settings.StoreHeld.Remove(key);
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ---------------- around OptiScaler changes (inside the caller's exclusive change) ----------------

    /// <summary>Every add-on out of the game first (also an old ANR record). Returns what was there, or a failure.</summary>
    public static async Task<(List<StoreInstalled> Was, InstallResult? Failed)> TakeOutAsync(GameInfo game, InstallManifest manifest, IProgress<string>? progress)
    {
        if (manifest.Anr is not null)
        {
            progress?.Report($"Taking ANR out of {game.Name} first…");
            var legacy = await InstallRunner.RunAsync(new InstallPlan { Operation = InstallOperation.RemoveAnr, GameId = game.Id, GameName = game.Name, TargetDir = game.TargetDir! });
            if (!legacy.Success) return (new(), legacy);
        }
        var was = InGame(game).ToList();
        foreach (var installed in Enumerable.Reverse(was))
        {
            progress?.Report($"Taking {installed.Name} out of {game.Name} first…");
            var result = await InstallRunner.RunAsync(new InstallPlan { Operation = InstallOperation.StoreRemove, GameId = game.Id, GameName = game.Name, TargetDir = game.TargetDir!, StoreEntryId = installed.EntryId });
            if (!result.Success) return (was, result);
        }
        return (was, null);
    }

    /// <summary>After an OptiScaler update: the add-ons go back in (same version), where they still fit. Returns a note.</summary>
    public static async Task<string?> PutBackAsync(GameInfo game, List<StoreInstalled> was, IProgress<string>? progress)
    {
        var notes = new List<string>();
        foreach (var installed in was)
        {
            var entry = installed.Entry ?? Store.Find(installed.EntryId);
            if (entry is null || entry.Type == StoreTypes.AuthorSetup) { notes.Add($"{installed.Name} was taken out; add it again from the Store."); continue; }
            if (WhyNot(entry, game) is { } why) { notes.Add($"{installed.Name} was taken out: {why}"); continue; }
            try
            {
                var result = await AddInGateAsync(entry, game, progress, installed.Version, null);
                if (!result.Success) notes.Add($"{installed.Name} couldn't be put back: {result.Message}");
            }
            catch (ComponentDownloadException ex) { notes.Add($"{installed.Name} couldn't be put back: {Helpers.ScreenText.Clean(ex.Message)}"); }
        }
        return notes.Count == 0 ? null : string.Join(" ", notes);
    }

    // ---------------- updates ----------------

    private static Timer? _timer;
    private static int _checking;
    private static bool _startupDone;
    private static readonly Dictionary<string, ReleaseInfo> NewestSeen = new();

    public static ReleaseInfo? NewestKnown(string entryId) => NewestSeen.GetValueOrDefault(entryId);

    /// <summary>
    /// The author's repository or release is gone (GitHub says "not found", or no release has the asset any more): games that
    /// have it keep working, the Store says "No longer available from its author", and update checks skip it from then on.
    /// </summary>
    public static bool Gone(StoreEntry entry) => AppServices.Settings.Current.StoreGone.Contains(entry.Id);

    private static async Task<ReleaseInfo?> CheckOneAsync(StoreEntry entry, string asset)
    {
        if (Gone(entry)) return null;
        var list = await AppServices.Components.GitHub.GetReleasesAsync(RepoOf(entry), CancellationToken.None);
        var component = Component(entry, "x", asset);
        var missing = list.Problem == "Not found."
                      || (list.Status != FetchStatus.FromCache && list.Problem is null && !list.Releases.Any(r => ComponentStore.PickAsset(component, r) is not null));
        if (missing)
        {
            var settings = AppServices.Settings.Current;
            if (!settings.StoreGone.Contains(entry.Id)) settings.StoreGone.Add(entry.Id);
            try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return null;
        }
        return await NewestAsync(entry, asset, fromCache: true);
    }

    public static void Start()
    {
        _ = Store;   // loaded now, so the install checks know which games other apps set up
        _ = Task.Run(async () =>
        {
            try { await StoreCatalog.RefreshAsync(AppServices.DataDir, AppInfo.UserAgent, CancellationToken.None); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { CrashLog.Write(ex, "Store refresh"); }
        });
        _timer ??= new Timer(_ => _ = TickAsync(), null, TimeSpan.FromSeconds(25), TimeSpan.FromMinutes(10));
    }

    private static async Task TickAsync()
    {
        if (Interlocked.Exchange(ref _checking, 1) == 1) return;
        try
        {
            var settings = AppServices.Settings.Current;
            var due = !_startupDone || settings.StoreLastCheckUtc is not { } last || DateTime.UtcNow - last > TimeSpan.FromDays(1);
            _startupDone = true;
            if (due) await CheckAsync();
            else if (settings.StoreAutoUpdate) await ApplyAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { CrashLog.Write(ex, "Store update check"); }
        finally { Interlocked.Exchange(ref _checking, 0); }
    }

    /// <summary>Recipes in use whose downloads follow "latest": a newer release is offered (Ask first) or put in.</summary>
    public static async Task CheckAsync()
    {
        var settings = AppServices.Settings.Current;
        var ids = AppServices.Library.Current.SelectMany(InGame).Select(i => i.EntryId).Distinct().ToList();
        var apps = Store.Entries.Where(e => e.Type == StoreTypes.App && e.App is { Asset: not null, Tag: "latest" } && AppInstalled(e) is not null).ToList();
        if (ids.Count == 0 && apps.Count == 0) return;
        foreach (var id in ids)
            if (Store.Find(id) is { Type: StoreTypes.Recipe } entry && Downloads(entry).ToList() is { Count: 1 } list && list[0].Tag == "latest"
                && await CheckOneAsync(entry, list[0].Asset) is { } newest)
                NewestSeen[id] = newest;
        foreach (var app in apps)
            if (await NewestAsync(app, app.App!.Asset!) is { } newest) NewestSeen[app.Id] = newest;
        settings.StoreLastCheckUtc = DateTime.UtcNow;
        try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var behind = Behind();
        var appsBehind = AppsBehind();
        if (behind.Count == 0 && appsBehind.Count == 0) return;
        if (settings.StoreAutoUpdate) await ApplyAsync();
        else
        {
            foreach (var group in behind.GroupBy(b => b.Entry.Id))
                Notice?.Invoke($"{group.First().Entry.Name} {NewestSeen[group.Key].Tag} is available: {Anr.NotesLine(NewestSeen[group.Key].Notes)}", true);
            foreach (var app in appsBehind)
                Notice?.Invoke($"{app.Name} {NewestSeen[app.Id].Tag} is available: {Anr.NotesLine(NewestSeen[app.Id].Notes)}", true);
        }
    }

    private static List<(GameInfo Game, StoreEntry Entry, StoreInstalled Installed)> Behind() =>
        AppServices.Library.Current.SelectMany(g => InGame(g).Select(i => (Game: g, Installed: i)))
            .Where(x => NewestSeen.TryGetValue(x.Installed.EntryId, out var n) && n.Tag != x.Installed.Version
                        && (x.Installed.Released is null || n.Published > x.Installed.Released) && !IsHeld(x.Game, x.Installed.EntryId)
                        && Store.Find(x.Installed.EntryId) is not null && !x.Game.HasAntiCheat)
            .Select(x => (x.Game, Store.Find(x.Installed.EntryId)!, x.Installed)).ToList();

    /// <summary>Apps in Upshift's folder with a newer release seen.</summary>
    public static List<StoreEntry> AppsBehind() =>
        Store.Entries.Where(e => e.Type == StoreTypes.App && AppInstalled(e) is { } r && NewestSeen.TryGetValue(e.Id, out var n) && n.Tag != r.Version
                                 && (r.Released is null || n.Published > r.Released)).ToList();

    /// <summary>"Update now", or the automatic update: every game behind and not running; running games wait for a later tick.</summary>
    public static async Task ApplyAsync()
    {
        var updated = new Dictionary<string, List<string>>();
        var waiting = new List<string>();
        foreach (var app in AppsBehind())
        {
            if (StoreApps.Running(AppServices.DataDir, app.Id) is not null) { waiting.Add(app.Name); continue; }
            if (await GetAppAsync(app, null) is null)
                Notice?.Invoke(app.App?.Installs is not null
                    ? $"{app.Name} {NewestSeen[app.Id].Tag}'s setup is downloaded: run it from the Store to install it."
                    : $"{app.Name} updated to {NewestSeen[app.Id].Tag}: {Anr.NotesLine(NewestSeen[app.Id].Notes)}", false);
        }
        foreach (var (game, entry, _) in Behind())
        {
            if (OptiScalerInstaller.RunningFrom(game.TargetDir!).Count > 0) { waiting.Add(game.Name); continue; }
            var result = await AddAsync(entry, game, null);
            if (result.Success) (updated.TryGetValue(entry.Id, out var l) ? l : updated[entry.Id] = new()).Add(game.Name);
        }
        foreach (var (id, games) in updated)
            Notice?.Invoke($"{Store.Find(id)!.Name} updated to {NewestSeen[id].Tag}: {Anr.NotesLine(NewestSeen[id].Notes)}" +
                           (waiting.Count > 0 ? $" ({string.Join(", ", waiting)}: after the game closes.)" : ""), false);
        if (updated.Count == 0 && waiting.Count > 0 && !AppServices.Settings.Current.StoreAutoUpdate)
            Notice?.Invoke($"Close {string.Join(", ", waiting)} first: add-ons are never updated while the game runs.", false);
    }

    private static InstallResult Fail(string message) => new() { Message = message };
}
