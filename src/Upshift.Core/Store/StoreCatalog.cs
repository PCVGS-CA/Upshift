using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Upshift.Core.Catalog;
using Upshift.Core.Hardware;
using Upshift.Core.Models;

namespace Upshift.Core.Store;

/// <summary>
/// Loads store.json: the copy built into the app, or a newer one downloaded from the repo (main, like catalog.v2.json), so new
/// entries need no app update. Every entry is checked when loaded (<see cref="Problems"/>); one that breaks a rule is left out
/// and the reason kept in <see cref="Rejected"/>.
/// </summary>
public sealed class StoreCatalog
{
    /// <summary>store.v2.json on main: 1.8+ only. store.json stays frozen for 1.7.0, which can't read the newer types.</summary>
    public const string MainUrl = "https://raw.githubusercontent.com/PCVGS-CA/Upshift/main/src/Upshift.Core/Catalog/store.v2.json";

    public string Updated { get; private init; } = "";
    public IReadOnlyList<StoreEntry> Entries { get; private init; } = Array.Empty<StoreEntry>();
    /// <summary>Entries left out, with why.</summary>
    public IReadOnlyList<(string Id, string Problem)> Rejected { get; private init; } = Array.Empty<(string, string)>();
    public bool FromDownload { get; private init; }

    public StoreEntry? Find(string id) => Entries.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private static readonly JsonSerializerOptions Json = new(CatalogLoader.JsonOptions) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static StoreFile ParseFile(string json) => JsonSerializer.Deserialize<StoreFile>(json, Json) ?? new StoreFile();

    /// <summary>The checked store from JSON text: valid entries kept, the rest listed as rejected.</summary>
    public static StoreCatalog FromJson(string json, bool fromDownload = false)
    {
        var file = ParseFile(json);
        var kept = new List<StoreEntry>();
        var rejected = new List<(string, string)>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in file.Entries)
        {
            var problem = Problems(entry).FirstOrDefault() ?? (ids.Add(entry.Id) ? null : "the id is used twice");
            if (problem is null) kept.Add(entry); else rejected.Add((entry.Id, problem));
        }
        // store:<id> needs must name an entry that's in this store (and loaded), repeated until nothing changes.
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var entry in kept.ToList())
                if (StoreNeeds.For(entry).FirstOrDefault(n => n.Kind == "store" && !kept.Any(k => k.Id == n.Value)) is { } missing)
                {
                    kept.Remove(entry);
                    rejected.Add((entry.Id, $"need \"{missing.Raw}\" names an entry that isn't in this store"));
                    changed = true;
                }
        }
        return new StoreCatalog { Updated = file.Updated, Entries = kept, Rejected = rejected, FromDownload = fromDownload };
    }

    public static StoreCatalog LoadBuiltIn()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("store.json")
            ?? throw new InvalidOperationException("store.json isn't built into the app.");
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    }

    private static string SavedPath(string dataDir) => Path.Combine(dataDir, "catalog", "remote-store.json");

    /// <summary>The downloaded store when it's valid JSON and newer than the built-in one; otherwise the built-in one.</summary>
    public static StoreCatalog Load(string dataDir)
    {
        var builtIn = LoadBuiltIn();
        try
        {
            var path = SavedPath(dataDir);
            if (!File.Exists(path)) return builtIn;
            var saved = FromJson(File.ReadAllText(path), fromDownload: true);
            return string.CompareOrdinal(saved.Updated, builtIn.Updated) > 0 ? saved : builtIn;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return builtIn; }
    }

    /// <summary>Downloads store.json from the repo and keeps it when it parses and is newer. Returns a line for the log.</summary>
    public static async Task<string> RefreshAsync(string dataDir, string userAgent, CancellationToken ct, string url = MainUrl)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
            using var response = await http.GetAsync(url, ct);
            if (response.StatusCode != HttpStatusCode.OK) return $"The online store answered HTTP {(int)response.StatusCode}; the built-in one is used.";
            var json = await response.Content.ReadAsStringAsync(ct);
            var store = FromJson(json, fromDownload: true);
            if (string.CompareOrdinal(store.Updated, LoadBuiltIn().Updated) <= 0) return "The online store isn't newer than the built-in one.";
            var path = SavedPath(dataDir);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path + ".tmp", json, ct);
            File.Move(path + ".tmp", path, overwrite: true);
            return $"A newer store ({store.Updated}) was downloaded; {store.Rejected.Count} entr{(store.Rejected.Count == 1 ? "y" : "ies")} rejected.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JsonException or UnauthorizedAccessException)
        {
            return $"The online store couldn't be read ({ex.GetType().Name}); the built-in one is used.";
        }
    }

    // ---------------- rules ----------------

    private static readonly Regex IdPattern = new(@"^[a-z0-9][a-z0-9-]{1,40}$");
    private static readonly Regex GitHubRepo = new(@"^https://github\.com/[A-Za-z0-9._-]+/[A-Za-z0-9._-]+/?$");
    private static readonly string[] GameRoots = { "{GameFolder}", "{OptiScalerFolder}" };

    /// <summary>
    /// Files never downloaded or copied by a recipe or setup: NVIDIA's own and modified AMD/NVIDIA files are always supplied by the
    /// user. (Copied files signed by NVIDIA are refused at install time too.)
    /// </summary>
    public static readonly string[] NeverDownloaded =
    {
        "nvngx_dlss.dll", "nvngx_dlssd.dll", "nvngx_dlssnr.dll", "nvngx.dll", "amdxcffx64.dll", "amdxcffx.dll", "dlssg_for_sm86.dll"
    };

    public static bool IsNeverDownloaded(string fileName) =>
        NeverDownloaded.Contains(Path.GetFileName(fileName), StringComparer.OrdinalIgnoreCase)
        || Path.GetFileName(fileName).StartsWith("dlssg_for_sm86", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Folders in forks' packages that hold NVIDIA's files or ones made from them (Streamline's NVIDIA DLLs, modified frame
    /// generation for older cards, converted model weights): never unpacked by a store download.
    /// </summary>
    public static bool IsNeverDownloadedPath(string path)
    {
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(p => p.Equals("streamline", StringComparison.OrdinalIgnoreCase) || p.StartsWith("dlssg_sm86", StringComparison.OrdinalIgnoreCase)
                              || p.StartsWith("dlssg_for_sm86", StringComparison.OrdinalIgnoreCase) || p.Equals("nvfp4", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The one named exception to "NVIDIA's files are always the user's" (Dev's decision, 2026-12-05): dlssg_for_sm86's official
    /// release zip from github.com/sdli1995/dlssg_for_sm86 bundles NVIDIA's runtime DLLs, and Upshift may download it and copy them
    /// into a game unchanged. Fixed here, by id and repository, so no store.json can widen it to another entry.
    /// </summary>
    public const string NvidiaBundleEntry = "dlssg-for-sm86";
    public static bool NvidiaBundleAllowed(StoreEntry e) =>
        e.Id == NvidiaBundleEntry && e.Type == StoreTypes.Recipe
        && e.Repo.TrimEnd('/').Equals("https://github.com/sdli1995/dlssg_for_sm86", StringComparison.OrdinalIgnoreCase);

    /// <summary>Everything wrong with an entry (empty when it's fine).</summary>
    public static List<string> Problems(StoreEntry e)
    {
        var p = new List<string>();
        if (!IdPattern.IsMatch(e.Id ?? "")) p.Add("the id must be lower-case letters, digits and dashes");
        if (string.IsNullOrWhiteSpace(e.Name)) p.Add("it has no name");
        if (string.IsNullOrWhiteSpace(e.Description) || e.Description.Contains('\n')) p.Add("the description must be one line");
        if (!StoreTypes.All.Contains(e.Type)) p.Add($"unknown type \"{e.Type}\"");
        if (!StoreTypes.Statuses.Contains(e.Status)) p.Add($"unknown status \"{e.Status}\"");
        if (!Uri.TryCreate(e.Repo, UriKind.Absolute, out var repoUri) || repoUri.Scheme != Uri.UriSchemeHttps) p.Add("the project link must be https");
        if (string.IsNullOrWhiteSpace(e.License)) p.Add("the licence is missing (write \"not stated\")");
        foreach (var api in e.Apis) if (!StoreTypes.Apis.Contains(api)) p.Add($"unknown API \"{api}\"");
        foreach (var gpu in e.Gpus) if (gpu.Vendor is not ("nvidia" or "amd" or "intel")) p.Add($"unknown GPU vendor \"{gpu.Vendor}\"");
        foreach (var gpu in e.Gpus) if (gpu.Level is { } level && (level.Length is 0 or > 20 || level.Contains('\n'))) p.Add("a GPU level is a short word or two");

        // Only the type's own part may be filled in.
        if (e.Type != StoreTypes.Recipe && e.Recipe is not null) p.Add("only recipe entries have a recipe");
        if (e.Type != StoreTypes.AuthorSetup && e.Setup is not null) p.Add("only author-setup entries have a setup");
        if (e.Type != StoreTypes.UserSupplied && e.UserFile is not null) p.Add("only user-supplied entries have a user file");
        if (e.Type != StoreTypes.Builtin && e.Builtin is not null) p.Add("only builtin entries name a built-in page");
        foreach (var need in e.GameNeeds ?? new()) if (need != "dlss-fg") p.Add($"unknown game need \"{need}\"");
        p.AddRange(StoreNeeds.Problems(e));
        p.AddRange(StoreVerify.Problems(e));
        if (e.Verify is not null && !e.Installable) p.Add("only entries that go into games have a verify");
        foreach (var kind in e.Provides ?? new())
        {
            if (!StoreGames.ProvideKinds.Contains(kind)) p.Add($"unknown provides \"{kind}\" (upscaler, framegen or denoiser)");
            else if (!StoreGames.SelectedKinds.Contains(kind)) { }
            // An entry that can't be with OptiScaler (game:no-optiscaler) provides its own choice, not an OptiScaler.ini one.
            else if (!(e.Needs ?? new()).Contains("game:no-optiscaler")
                     && (e.Select is null || !e.Select.TryGetValue(kind, out var sel) || string.IsNullOrWhiteSpace(sel.Label) || sel.Ini.Count == 0))
                p.Add($"provides {kind} needs a select.{kind} with a label and its OptiScaler.ini values");
        }
        if (e.Role is not (null or "driver-override" or "driver-scaling" or "whole-screen")) p.Add($"unknown role \"{e.Role}\"");
        if (e.Provides is { Count: > 0 } && !e.Installable) p.Add("only entries that go into games provide choices");
        foreach (var sel in (e.Select ?? new()).Values)
            foreach (var v in sel.Ini.Concat(sel.Options.SelectMany(o => o.Ini)))
                if (!IniName(v.Section) || !IniName(v.Key) || v.Value is null || v.Value.Contains('\n') || v.Value.Contains('{'))
                    p.Add("a select value needs a section, a key and a one-line value");
        foreach (var g in e.Games ?? new())
            if (g.Steam is null && g.Gog is null && g.Epic is null && g.Exe is null) p.Add("a game needs a Steam, GOG or Epic id, or an exe name");
            else if (g.Exe is { } exeName && (exeName.IndexOfAny(new[] { '\\', '/' }) >= 0 || !exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                p.Add("a game's exe is a plain file name ending in .exe");
        if (e.Type != StoreTypes.App && e.App is not null) p.Add("only app entries have an app");
        if (e.Recommend is not null and not ("nvidia" or "amd" or "intel")) p.Add("recommend names nvidia, amd or intel");
        if (e.HelixModes is { } helix)
        {
            if (e.Builtin != "helixsr") p.Add("only the helixsr entry lists HelixSR modes");
            foreach (var set in helix)
                if (set.Vendor is not ("nvidia" or "amd" or "intel") || set.Generations.Count == 0 || set.Modes.Count == 0
                    || set.Modes.Any(m => !Install.HelixSr3.ModeIds.Contains(m.Key) || string.IsNullOrWhiteSpace(m.Value) || m.Value.Length > 20))
                    p.Add($"a HelixSR mode set needs a vendor, generations and modes from {string.Join(", ", Install.HelixSr3.ModeIds)} with a short level");
        }
        if (e.Detect is { } detect)
        {
            if (e.Type != StoreTypes.App) p.Add("only app entries detect games they set up");
            if (detect.Files.Count == 0 || detect.Files.Any(f => !SafeRelative(f.TrimEnd('/')) || f.TrimEnd('/').IndexOfAny(new[] { '/', '\\', '*', '?' }) >= 0))
                p.Add("detect lists plain file or folder names in the game's exe folder");
        }
        if (e.Type != StoreTypes.DriverFeature && e.Driver is not null) p.Add("only driver-feature entries name a driver");
        if (e.Section is not null && (e.Section != StoreTypes.DriverSection || e.Type != StoreTypes.LinkOnly)) p.Add("only link-only entries have a section, and it can only be \"driver\"");

        switch (e.Type)
        {
            case StoreTypes.Builtin:
                if (!StoreTypes.Builtins.Contains(e.Builtin)) p.Add($"a builtin entry must name one of {string.Join(", ", StoreTypes.Builtins)}");
                break;
            case StoreTypes.Recipe:
                if (!GitHubRepo.IsMatch(e.Repo)) p.Add("a recipe downloads only from the author's own GitHub repo (https://github.com/owner/repo)");
                if (e.Recipe is not { Count: > 0 }) p.Add("the recipe has no steps");
                else p.AddRange(RecipeProblems(e));
                break;
            case StoreTypes.AuthorSetup:
                if (e.Status != "Experimental") p.Add("an author-setup entry must be Experimental");
                if (!GitHubRepo.IsMatch(e.Repo)) p.Add("a setup downloads only from the author's own GitHub repo");
                if (e.Setup is null) p.Add("the setup is missing");
                else
                {
                    if (!ValidRegex(e.Setup.Asset)) p.Add("the setup's asset isn't a valid pattern");
                    if (string.IsNullOrWhiteSpace(e.Setup.Tag)) p.Add("the setup has no tag");
                    if (!SafeRelative(e.Setup.Run) || !e.Setup.Run.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p.Add("the setup must run an .exe inside the download");
                    else if (IsScriptHost(e.Setup.Run)) p.Add("a project's own scripts (.bat, .cmd, .ps1…) are never run");
                    foreach (var arg in e.Setup.Args)
                    {
                        if (!OnlyPlaceholders(arg, "{GameFolder}", "{EntryFolder}")) p.Add($"the argument \"{arg}\" uses an unknown placeholder");
                        if (ScriptExtensions.Any(x => arg.Contains(x, StringComparison.OrdinalIgnoreCase))) p.Add("a project's own scripts (.bat, .cmd, .ps1…) are never run");
                    }
                }
                break;
            case StoreTypes.App:
                if (e.App is null) p.Add("the app is missing");
                else if (e.App.SteamAppId is { } steam)
                {
                    if (steam <= 0 || e.App.Asset is not null) p.Add("a Steam app has a Steam app id and no download");
                }
                else
                {
                    if (!GitHubRepo.IsMatch(e.Repo)) p.Add("an app downloads only from the author's own GitHub repo (https://github.com/owner/repo)");
                    if (!ValidRegex(e.App.Asset)) p.Add("the app's asset isn't a valid pattern");
                    if (string.IsNullOrWhiteSpace(e.App.Tag)) p.Add("the app has no tag");
                    if (!SafeRelative(e.App.Run) || !e.App.Run!.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p.Add("the app must start an .exe inside its download");
                    else if (IsScriptHost(e.App.Run)) p.Add("an app never runs a script host");
                    // Its own setup only when the entry says so (installs), and then the program is found in Windows' list afterwards.
                    else if (IsInstallerName(e.App.Run) && e.App.Installs is null) p.Add("an app runs an installer only with \"installs\" (how to find the program afterwards)");
                    if (e.App.Installs is { } inst && (inst.DisplayName.Trim().Length < 3 || inst.Program is { } prog && (prog.IndexOfAny(new[] { '/', '\\' }) >= 0 || !prog.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))))
                        p.Add("installs needs a display name (3+ characters) and a plain .exe program name");
                }
                break;
            case StoreTypes.DriverFeature:
                if (e.Driver is null || e.Driver.Vendor is not ("nvidia" or "amd" or "intel")) p.Add("a driver feature names nvidia, amd or intel");
                if (string.IsNullOrWhiteSpace(e.Driver?.HowTo)) p.Add("a driver feature says how to turn it on");
                break;
            case StoreTypes.UserSupplied:
                if (e.UserFile is null) p.Add("the user file is missing");
                else
                {
                    if (string.IsNullOrWhiteSpace(e.UserFile.FileName) || e.UserFile.FileName.IndexOfAny(new[] { '\\', '/' }) >= 0) p.Add("the user file needs a plain file name");
                    if (!UnderRoot(e.UserFile.To, e.Id ?? "", gameOnly: true)) p.Add("the user file must go into the game folder");
                    if (e.UserFile.Link is { } link && (!Uri.TryCreate(link, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)) p.Add("the link must be https");
                }
                break;
        }
        return p;
    }

    private static IEnumerable<string> RecipeProblems(StoreEntry e)
    {
        var downloads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var copied = new List<string>();
        foreach (var (s, i) in e.Recipe!.Select((s, i) => (s, i + 1)))
        {
            var at = $"step {i} ({s.Type})";
            if (!StoreTypes.Steps.Contains(s.Type)) { yield return $"{at}: not one of {string.Join(", ", StoreTypes.Steps)}"; continue; }
            switch (s.Type)
            {
                case "download":
                    if (string.IsNullOrWhiteSpace(s.Id) || !downloads.Add(s.Id)) yield return $"{at}: needs a new id";
                    if (!ValidRegex(s.Asset)) yield return $"{at}: the asset isn't a valid pattern";
                    if (string.IsNullOrWhiteSpace(s.Tag)) yield return $"{at}: needs a tag (\"latest\" or a tag)";
                    if (s.Sha256 is not null && (s.Tag == "latest" || !Regex.IsMatch(s.Sha256, "^[0-9a-fA-F]{64}$")))
                        yield return $"{at}: a SHA-256 is 64 hex digits, and only for a fixed tag";
                    break;
                case "extract":
                    if (s.From is null || !downloads.Contains(s.From)) yield return $"{at}: extracts an unknown download";
                    else extracted.Add(s.From);
                    foreach (var only in s.Only ?? new()) if (!SafeRelative(only.TrimEnd('/'))) yield return $"{at}: \"{only}\" isn't a path inside the archive";
                    break;
                case "user-file":
                    foreach (var v in s.Versions ?? new()) if (!Regex.IsMatch(v, @"^\d+\.\d+\.\d+\.\d+$")) yield return $"{at}: \"{v}\" isn't a file version like 310.9.1.0";
                    if (string.IsNullOrWhiteSpace(s.FileName) || s.FileName.IndexOfAny(new[] { '\\', '/', ':' }) >= 0 || s.FileName.Contains("..") || s.FileName.Contains('{'))
                        yield return $"{at}: needs a plain file name";
                    if (!UnderRoot(s.To, e.Id, gameOnly: true)) yield return $"{at}: the file goes only into {{GameFolder}} or {{OptiScalerFolder}}";
                    else copied.Add(s.To! + "\\" + s.FileName);
                    foreach (var h in s.Sha256s ?? new()) if (!Regex.IsMatch(h, "^[0-9a-fA-F]{64}$")) yield return $"{at}: \"{h}\" isn't a SHA-256";
                    if (s.Signer is not (null or "nvidia" or "amd" or "intel")) yield return $"{at}: the signer is nvidia, amd or intel";
                    if (s.Link is { } link && (!Uri.TryCreate(link, UriKind.Absolute, out var lu) || lu.Scheme != Uri.UriSchemeHttps)) yield return $"{at}: the link must be https";
                    break;
                case "copy":
                    var parts = s.From?.Split(':', 2);
                    // An extracted download: any path inside. A download that is one file (an .asi): "id:" alone, that file.
                    if (parts is not { Length: 2 } || !downloads.Contains(parts[0]) || !SafeRelative(parts[1], allowEmpty: true)
                        || (!extracted.Contains(parts[0]) && parts[1].Length > 0))
                        yield return $"{at}: copies from \"downloadId:path\" of an extracted download (or \"downloadId:\" for a one-file download), without \"..\"";
                    else if (IsNeverDownloaded(parts[1]) && !NvidiaBundleAllowed(e)) yield return $"{at}: {Path.GetFileName(parts[1])} is always supplied by the user";
                    if (!UnderRoot(s.To, e.Id, gameOnly: false)) yield return $"{at}: copies only into {{GameFolder}}, {{OptiScalerFolder}} or {{UpshiftData}}\\{e.Id}";
                    else copied.Add(s.To!);
                    foreach (var keep in s.Keep ?? new()) if (!SafeRelative(keep)) yield return $"{at}: \"{keep}\" isn't a path inside the copy";
                    foreach (var f in s.Fresh ?? new()) if (!f.EndsWith('/') || !SafeRelative(f.TrimEnd('/'))) yield return $"{at}: \"{f}\" isn't a folder (ending in \"/\") inside the copy";
                    break;
                case "rename":
                    if (s.File is null || !UnderRoot(s.File, e.Id, gameOnly: false) || !copied.Any(c => s.File.Equals(c, StringComparison.OrdinalIgnoreCase)
                            || s.File.StartsWith(c.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                        yield return $"{at}: renames only a file the recipe copied";
                    if (string.IsNullOrWhiteSpace(s.Name) || (s.Name != "{ProxyName}" && (s.Name.IndexOfAny(new[] { '\\', '/', ':' }) >= 0 || s.Name.Contains("..") || s.Name.Contains('{'))))
                        yield return $"{at}: the new name must be a plain file name or {{ProxyName}}";
                    else if (IsNeverDownloaded(s.Name)) yield return $"{at}: {s.Name} is always supplied by the user";
                    break;
                case "proxy":
                    var pp = s.From?.Split(':', 2);
                    if (pp is not { Length: 2 } || !extracted.Contains(pp[0]) || pp[1].Length > 0) yield return $"{at}: takes its loaders from \"downloadId:\" of an extracted download";
                    if (s.Candidates is not { Count: > 0 } || s.Candidates.Any(c => !SafeRelative(c) || !StoreTypes.ProxyNames.Contains(Path.GetFileName(c), StringComparer.OrdinalIgnoreCase)))
                        yield return $"{at}: lists the loader DLLs to try, each named one of {string.Join(", ", StoreTypes.ProxyNames)}";
                    if (!UnderRoot(s.To, e.Id, gameOnly: true)) yield return $"{at}: puts the loader only into {{GameFolder}}";
                    break;
                case "ini-set":
                    if (s.File is null || !UnderRoot(s.File, e.Id, gameOnly: false) || !s.File.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
                        yield return $"{at}: edits only an .ini under {{GameFolder}} or {{UpshiftData}}\\{e.Id}";
                    if (!IniName(s.Section) || !IniName(s.Key)) yield return $"{at}: needs a section and key without brackets, '=' or line breaks";
                    if (s.Value is null || s.Value.Contains('\n') || s.Value.Contains('\r') || !OnlyPlaceholders(s.Value, "{GameFolder}", "{UpshiftData}", "{EntryFolder}"))
                        yield return $"{at}: the value must be one line, using only {{GameFolder}}, {{UpshiftData}} or {{EntryFolder}}";
                    break;
                case "requires":
                    if (s.Values is not { Count: > 0 }) yield return $"{at}: lists nothing";
                    else foreach (var v in s.Values)
                        if (!ValidRequirement(v)) yield return v.StartsWith("Upshift ") ? $"{at}: needs {v} or newer" : $"{at}: unknown requirement \"{v}\"";
                    break;
                case "message":
                    if (string.IsNullOrWhiteSpace(s.Text)) yield return $"{at}: has no text";
                    break;
            }
        }
        if (!copied.Any()) yield return "the recipe copies nothing";
    }

    /// <summary>This copy of Upshift's version (Directory.Build.props sets it for every project).</summary>
    public static Version AppVersion { get; set; } = typeof(StoreCatalog).Assembly.GetName().Version ?? new Version(0, 0);

    private static readonly string[] ScriptExtensions = { ".bat", ".cmd", ".ps1", ".vbs", ".js", ".wsf", ".psm1" };
    private static readonly string[] ScriptHosts = { "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe", "mshta.exe", "rundll32.exe", "regsvr32.exe", "reg.exe" };
    private static bool IsScriptHost(string run) => ScriptHosts.Contains(Path.GetFileName(run), StringComparer.OrdinalIgnoreCase);
    /// <summary>"setup.exe", "SCSKiller-Setup.exe", "unins000.exe": an app is never installed system-wide by its own installer.</summary>
    public static bool IsInstallerName(string run) =>
        Regex.IsMatch(Path.GetFileNameWithoutExtension(run), @"(^|[-_. ])(setup|unins\d*|uninstall)$", RegexOptions.IgnoreCase);

    public static bool ValidRequirement(string v)
    {
        // "Upshift 1.8": entries for newer versions of the app; an older copy that doesn't know a step leaves the entry out.
        if (Regex.Match(v, @"^Upshift (\d+)\.(\d+)$") is { Success: true } m)
            return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) <= new Version(AppVersion.Major, AppVersion.Minor);
        return v is "OptiScaler from Upshift" or "OptiScaler test build" or "DX12" or "Vulkan" or "DX11"
        || Regex.IsMatch(v, @"^(DX12|Vulkan|DX11)(\|(DX12|Vulkan|DX11))+$")
        || Regex.IsMatch(v, @"^GPU:(nvidia|amd|intel)(:[A-Za-z0-9 .]+(\|[A-Za-z0-9 .]+)*)?$");
    }

    private static bool IniName(string? s) => !string.IsNullOrWhiteSpace(s) && s.IndexOfAny(new[] { '[', ']', '=', '\n', '\r', ';' }) < 0;

    private static bool ValidRegex(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return false;
        try { _ = new Regex(pattern); return true; } catch (ArgumentException) { return false; }
    }

    private static bool SafeRelative(string? path, bool allowEmpty = false)
    {
        if (path is null) return false;
        if (path.Length == 0) return allowEmpty;
        return !Path.IsPathRooted(path) && !path.Split('\\', '/').Any(s => s == "..") && path.IndexOfAny(Path.GetInvalidPathChars()) < 0
               && !path.Contains(':') && !path.Contains('{');
    }

    private static bool OnlyPlaceholders(string text, params string[] allowed) =>
        Regex.Matches(text, @"\{[^}]*\}").All(m => allowed.Contains(m.Value));

    /// <summary>A path that starts with an allowed place and stays inside it.</summary>
    public static bool UnderRoot(string? path, string entryId, bool gameOnly)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string rest;
        var root = GameRoots.FirstOrDefault(r => path.Equals(r, StringComparison.Ordinal) || path.StartsWith(r + "\\", StringComparison.Ordinal));
        if (root is not null) rest = path[root.Length..].TrimStart('\\');
        else if (!gameOnly && (path.Equals($"{{UpshiftData}}\\{entryId}", StringComparison.Ordinal) || path.StartsWith($"{{UpshiftData}}\\{entryId}\\", StringComparison.Ordinal)))
            rest = path[$"{{UpshiftData}}\\{entryId}".Length..].TrimStart('\\');
        else return false;
        return SafeRelative(rest, allowEmpty: true);
    }

    // ---------------- works on this PC ----------------

    public static bool FitsGpu(StoreEntry e, GpuInfo? gpu)
    {
        if (e.Gpus.Count == 0) return true;
        if (gpu is null) return false;
        var vendor = gpu.Vendor.ToString().ToLowerInvariant();
        return e.Gpus.Any(g => g.Vendor == vendor && (g.Generations.Count == 0 || g.Generations.Any(x => GenerationIs(gpu.Generation, x))));
    }

    /// <summary>
    /// The card's generation is the named one, or a variant of it ("RDNA 2 integrated", "RDNA 3.5 integrated" for "RDNA 3"); but
    /// "Turing" (RTX 20) never matches "Turing GTX" (GTX 16, no RTX features).
    /// </summary>
    public static bool GenerationIs(string? generation, string named) =>
        generation is not null && generation.StartsWith(named, StringComparison.OrdinalIgnoreCase)
        && (generation.Length == named.Length || !generation.EndsWith(" GTX", StringComparison.OrdinalIgnoreCase));

    public static bool FitsApi(StoreEntry e, GraphicsApi api) =>
        e.Apis.Count == 0 || e.Apis.Any(a => a switch
        {
            "DX12" => api.HasFlag(GraphicsApi.D3D12),
            "Vulkan" => api.HasFlag(GraphicsApi.Vulkan),
            "DX11" => api.HasFlag(GraphicsApi.D3D11),
            _ => false
        });
}
