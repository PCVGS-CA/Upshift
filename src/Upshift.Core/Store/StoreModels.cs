using System.Text.Json.Serialization;

namespace Upshift.Core.Store;

/// <summary>store.json: the Upscaler Store's entries (in the repo next to catalog.v2.json, fetched from main like it).</summary>
public sealed class StoreFile
{
    public int Schema { get; set; } = 1;
    /// <summary>A timestamp; a downloaded store.json is only used when it's newer than the built-in one.</summary>
    public string Updated { get; set; } = "";
    public string? Notes { get; set; }
    public List<StoreEntry> Entries { get; set; } = new();
}

public sealed class StoreEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    /// <summary>The project's page, https://github.com/owner/repo for anything downloaded.</summary>
    public string Repo { get; set; } = "";
    /// <summary>"link" is accepted for <see cref="Repo"/> (store.json keeps "repo" so 1.7.0 copies still read it).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Link { get => null; set { if (!string.IsNullOrWhiteSpace(value)) Repo = value; } }
    /// <summary>The licence as the project states it, or "not stated".</summary>
    public string License { get; set; } = "not stated";
    /// <summary>One line.</summary>
    public string Description { get; set; } = "";
    /// <summary>Cards it works on; empty means any. A vendor with no generations means every card of that vendor.</summary>
    public List<StoreGpu> Gpus { get; set; } = new();
    /// <summary>"DX12", "Vulkan", "DX11"; empty means any.</summary>
    public List<string> Apis { get; set; } = new();
    /// <summary>Stable, Beta or Experimental.</summary>
    public string Status { get; set; } = "Experimental";
    /// <summary>recipe, author-setup, user-supplied, app, driver-feature, link-only or builtin.</summary>
    public string Type { get; set; } = "link-only";
    public string? Notes { get; set; }
    /// <summary>What it needs, each "kind:value" (see <see cref="StoreNeed"/>): store items and runtimes are got first, the rest checked or shown as steps.</summary>
    public List<string>? Needs { get; set; }
    /// <summary>"Did it work?": its log and the texts that say so.</summary>
    public VerifySpec? Verify { get; set; }
    /// <summary>What it adds to a game's choices: "upscaler", "framegen" or both. Each needs its <see cref="Select"/> entry.</summary>
    public List<string>? Provides { get; set; }
    /// <summary>How each provided kind is chosen in OptiScaler.ini (and its model/preset options), by kind.</summary>
    public Dictionary<string, StoreSelect>? Select { get; set; }
    /// <summary>Where "Best option for this game" uses it: "driver-override", "driver-scaling" or "whole-screen".</summary>
    public string? Role { get; set; }
    /// <summary>The games it's for (game-specific mods): shown only on those games' pages and under "For your games".</summary>
    public List<StoreGameRef>? Games { get; set; }
    /// <summary>What a game itself must have: "dlss-fg" (DLSS frame generation in its files). Older copies ignore this field.</summary>
    public List<string>? GameNeeds { get; set; }
    /// <summary>Link-only entries: "driver" puts it under Driver features (a setting in the graphics driver's own app); otherwise Other projects.</summary>
    public string? Section { get; set; }
    /// <summary>builtin: the app page it opens (<see cref="StoreTypes.Builtins"/>).</summary>
    public string? Builtin { get; set; }
    /// <summary>recipe: the steps.</summary>
    public List<RecipeStep>? Recipe { get; set; }
    /// <summary>author-setup: what to download and run.</summary>
    public AuthorSetupSpec? Setup { get; set; }
    /// <summary>user-supplied: the file the user picks and where it goes.</summary>
    public UserSuppliedSpec? UserFile { get; set; }
    /// <summary>app: a standalone tool kept in Upshift's folder (data\apps\&lt;id&gt;), or a Steam app.</summary>
    public AppSpec? App { get; set; }
    /// <summary>driver-feature: which vendor's app, and how to turn the feature on.</summary>
    public DriverFeatureSpec? Driver { get; set; }
    /// <summary>nvidia, amd or intel: shown first in the Store ("Recommended for your Radeon") on that vendor's cards.</summary>
    public string? Recommend { get; set; }
    /// <summary>Separate apps that set games up themselves: the files they leave in a game's exe folder, so Upshift can tell.</summary>
    public StoreDetect? Detect { get; set; }
    /// <summary>builtin helixsr: per card family, each HelixSR mode it gets and how sure that is (HelixSR's own GPU table).</summary>
    public List<HelixModeSet>? HelixModes { get; set; }

    /// <summary>Goes into games ("Add to a game").</summary>
    [JsonIgnore] public bool Installable => Type is StoreTypes.Recipe or StoreTypes.AuthorSetup or StoreTypes.UserSupplied;
}

public sealed class StoreGpu
{
    /// <summary>nvidia, amd or intel.</summary>
    public string Vendor { get; set; } = "";
    /// <summary>As Upshift names them: "RDNA 4", "Blackwell", "Alchemist"… Empty = every card of the vendor.</summary>
    public List<string> Generations { get; set; } = new();
    /// <summary>How sure the project is on these cards ("Tested", "Experimental"…), shown next to them. Optional.</summary>
    public string? Level { get; set; }
}

/// <summary>
/// One recipe step. The step list is fixed (<see cref="StoreTypes.Steps"/>); a store.json with any other step, or with a
/// path outside the allowed places, has that entry rejected when it's loaded.
/// </summary>
public sealed class RecipeStep
{
    public string Type { get; set; } = "";

    // download: the author's own GitHub release (the entry's repo). Asset = a regex for the file's name; Tag = "latest" or a tag.
    /// <summary>download/extract/copy: the download's name inside the recipe.</summary>
    public string? Id { get; set; }
    public string? Asset { get; set; }
    public string? Tag { get; set; }
    /// <summary>download with a fixed tag: the asset's SHA-256 as well (checked besides GitHub's digest).</summary>
    public string? Sha256 { get; set; }

    // extract: From = a download id.
    // copy: From = "downloadId:path inside" (a file or folder; "downloadId:" alone for a download that is one file, not extracted), To = a path under {GameFolder}, {OptiScalerFolder} or {UpshiftData}\<entry id>.
    public string? From { get; set; }
    public string? To { get; set; }
    /// <summary>copy: files (relative to To) the user may edit; on a version change their edited copy is kept.</summary>
    public List<string>? Keep { get; set; }
    /// <summary>copy of a folder: sub-folders (ending in "/") cleared on a version change, so nothing of the old version stays there
    /// (OtterRR's README: clear patches/ and shaders/ before an upgrade). Files the add-on wrote elsewhere in the folder are kept.</summary>
    public List<string>? Fresh { get; set; }
    /// <summary>user-file: the file versions the project accepts ("310.9.1.0"), checked besides the signer.</summary>
    public List<string>? Versions { get; set; }
    /// <summary>user-file: the game's own copy is used when it's in the game folder or the step's folder already and passes the checks.</summary>
    public bool FindInGame { get; set; }
    /// <summary>download: the release also has "&lt;asset&gt;.sha256"; its hash must equal GitHub's digest, or nothing is used.</summary>
    public bool Sha256File { get; set; }
    /// <summary>
    /// proxy: the loader DLLs to try, in order (paths inside the extracted download, e.g. "version.dll", "alternatives/winmm.dll").
    /// The first whose file name isn't in the target folder yet is copied there; the name used is recorded.
    /// </summary>
    public List<string>? Candidates { get; set; }
    /// <summary>
    /// extract: only these paths inside the archive (a file, or a folder ending in "/") are unpacked, keeping their folders.
    /// Files Upshift never downloads (NVIDIA's and modified files) are skipped whatever this says.
    /// </summary>
    public List<string>? Only { get; set; }

    // user-file: the user chooses FileName (e.g. nvngx_dlssnr.dll); it's checked (Sha256s / Signer when given) and copied to To.
    /// <summary>user-file: the file's name; the chosen file must have it.</summary>
    public string? FileName { get; set; }
    /// <summary>user-file: accepted SHA-256 values (any of them), when the project lists them.</summary>
    public List<string>? Sha256s { get; set; }
    /// <summary>user-file: nvidia, amd or intel: a file with that vendor's valid signature is accepted too.</summary>
    public string? Signer { get; set; }
    /// <summary>user-file: the add-on also works without it (the step is skipped when none is chosen).</summary>
    public bool Optional { get; set; }
    /// <summary>user-file: where to get it (shown with "Choose file").</summary>
    public string? Link { get; set; }

    // rename: File = a path the recipe copied; Name = the new file name (may be {ProxyName}: the name OptiScaler is loaded as).
    public string? File { get; set; }
    public string? Name { get; set; }

    // ini-set: File = an ini under {GameFolder} or {UpshiftData}; Section, Key, Value (may use {GameFolder}, {UpshiftData}, {EntryFolder}).
    public string? Section { get; set; }
    public string? Key { get; set; }
    public string? Value { get; set; }

    // requires: Values, all must hold ("OptiScaler from Upshift", "OptiScaler test build", "DX12", "Vulkan", "DX12|Vulkan",
    // "GPU:amd", "GPU:amd:RDNA 4|RDNA 3", "Upshift 1.8" = this version of Upshift or newer; older copies reject the entry).
    public List<string>? Values { get; set; }

    // message: Text, shown after the install.
    public string? Text { get; set; }
}

public sealed class AuthorSetupSpec
{
    /// <summary>The release asset (regex) and tag ("latest" or a tag) from the entry's repo.</summary>
    public string Asset { get; set; } = "";
    public string Tag { get; set; } = "latest";
    /// <summary>The program to run, relative to the unpacked download (or the asset itself when it's an .exe).</summary>
    public string Run { get; set; } = "";
    /// <summary>Arguments; may use {GameFolder} and {EntryFolder}.</summary>
    public List<string> Args { get; set; } = new();
}

public sealed class UserSuppliedSpec
{
    /// <summary>The file's name; the picked file must have it.</summary>
    public string FileName { get; set; } = "";
    /// <summary>Where it goes: a path under {GameFolder} or {OptiScalerFolder}.</summary>
    public string To { get; set; } = "";
    /// <summary>Where to get it (the project page by default).</summary>
    public string? Link { get; set; }
}

public sealed class AppSpec
{
    /// <summary>The release asset (regex) and tag ("latest" or a tag) from the entry's repo: a .zip/.7z (unpacked) or an .exe.</summary>
    public string? Asset { get; set; }
    public string Tag { get; set; } = "latest";
    /// <summary>The program "Open" starts, relative to the app's folder. Never an installer or a script.</summary>
    public string? Run { get; set; }
    /// <summary>A Steam app instead of a download: "Get on Steam" / "Open" through Steam.</summary>
    public int? SteamAppId { get; set; }
    /// <summary>
    /// The download is the author's own setup (e.g. NeuralHub_v0.9.0_setup.exe): Upshift keeps it in data\apps\&lt;id&gt; and starts
    /// it only when the user presses "Run setup" (never elevated by Upshift). Once Windows lists the program, "Open" starts it.
    /// </summary>
    public AppInstalls? Installs { get; set; }
}

/// <summary>One card family's HelixSR modes: mode id (hlx-dlss, preset-k, hlx-fsr4, hlx-fsr4-full) → level ("Expected", "May work"…).</summary>
public sealed class HelixModeSet
{
    public string Vendor { get; set; } = "";
    public List<string> Generations { get; set; } = new();
    public Dictionary<string, string> Modes { get; set; } = new();
    public string? Note { get; set; }
}

/// <summary>An app installed by its own setup: how Upshift finds it afterwards (Windows' list of installed programs).</summary>
public sealed class AppInstalls
{
    /// <summary>The start of its name in Windows' installed programs ("NeuralHub").</summary>
    public string DisplayName { get; set; } = "";
    /// <summary>Its program's file name, used when the uninstall entry names no icon (e.g. "NeuralHub.exe").</summary>
    public string? Program { get; set; }
}

/// <summary>
/// Files a separate app leaves in a game's exe folder ("AMDNR_backup/" for a folder). Files Upshift itself recorded never count.
/// <see cref="NotWith"/>: ids that explain the same files instead (another app found in the game, or Upshift's own store entry or
/// component installed there), so shared files (the danielblnc runtime's ini) aren't credited twice.
/// </summary>
public sealed class StoreDetect
{
    public List<string> Files { get; set; } = new();
    public List<string>? NotWith { get; set; }
}

public sealed class DriverFeatureSpec
{
    /// <summary>nvidia, amd or intel: whose app "Open" starts (the NVIDIA app, AMD Adrenalin, Intel Graphics Software).</summary>
    public string Vendor { get; set; } = "";
    /// <summary>One or two lines: where the switch is.</summary>
    public string HowTo { get; set; } = "";
}

public static class StoreTypes
{
    public const string Recipe = "recipe", AuthorSetup = "author-setup", UserSupplied = "user-supplied", LinkOnly = "link-only", Builtin = "builtin",
        App = "app", DriverFeature = "driver-feature";
    public static readonly string[] All = { Recipe, AuthorSetup, UserSupplied, App, DriverFeature, LinkOnly, Builtin };
    public static readonly string[] Statuses = { "Stable", "Beta", "Experimental" };
    public static readonly string[] Steps = { "download", "extract", "copy", "rename", "ini-set", "user-file", "requires", "message", "proxy" };
    /// <summary>The loader names a proxy step may use (the names games load DLLs under).</summary>
    public static readonly string[] ProxyNames = { "version.dll", "winmm.dll", "dbghelp.dll", "dinput8.dll", "dxgi.dll", "d3d12.dll" };
    public static readonly string[] Builtins = { "optiscaler", "testbuilds", "upscaler-files", "dlss5", "helixsr", "amd-fsr4" };
    public const string DriverSection = "driver";

    public const string ForGames = "For your games", Managed = "Managed by Upshift", Apps = "Apps", Drivers = "Driver features", NotYet = "Not installable yet";

    /// <summary>
    /// The store page's sections: Managed by Upshift (builtin, recipes, user-supplied files, author setups), Apps, Driver features,
    /// and "Not installable yet" (link-only: no downloadable release), collapsed at the bottom. A link-only entry marked
    /// "section": "driver" (store.json for 1.7/1.8) counts as a driver feature without its Open button.
    /// </summary>
    public static string SectionOf(StoreEntry e) => e.Games is { Count: > 0 } ? ForGames : e.Type switch
    {
        App => Apps,
        DriverFeature => Drivers,
        LinkOnly => e.Section == DriverSection ? Drivers : NotYet,
        _ => Managed
    };
    public static readonly string[] Sections = { ForGames, Managed, Apps, Drivers, NotYet };

    /// <summary>The heading over entries recommended for this vendor's cards ("Recommended for your Radeon").</summary>
    public static string RecommendedFor(string? vendor) => vendor switch
    {
        "amd" => "Recommended for your Radeon", "nvidia" => "Recommended for your GeForce", "intel" => "Recommended for your Arc", _ => "Recommended"
    };
    public static readonly string[] Apis = { "DX12", "Vulkan", "DX11" };

    public static string Label(string type) => type switch
    {
        Recipe => "Installs into a game",
        AuthorSetup => "Runs the author's setup",
        UserSupplied => "You supply the file",
        App => "App",
        DriverFeature => "Driver feature",
        LinkOnly => "Not installable yet",
        Builtin => "Built into Upshift",
        _ => type
    };
}

/// <summary>How an entry's upscaler or frame generation is chosen: OptiScaler.ini values, plus optional model/preset options.</summary>
public sealed class StoreSelect
{
    /// <summary>Its name in the game's dropdown ("ANR (beta)").</summary>
    public string Label { get; set; } = "";
    public List<Catalog.CatalogIniValue> Ini { get; set; } = new();
    public List<StoreSelectOption> Options { get; set; } = new();
}

public sealed class StoreSelectOption
{
    public string Label { get; set; } = "";
    public List<Catalog.CatalogIniValue> Ini { get; set; } = new();
}

/// <summary>A game a game-specific mod is for: any of its store ids or its exe name.</summary>
public sealed class StoreGameRef
{
    public string? Title { get; set; }
    public string? Steam { get; set; }
    public string? Gog { get; set; }
    public string? Epic { get; set; }
    public string? Exe { get; set; }
}

public static class StoreGames
{
    /// <summary>Whether a game-specific entry is for this game: its Steam/GOG/Epic id, or its exe name.</summary>
    public static bool Matches(StoreEntry e, Models.GameInfo game)
    {
        if (e.Games is not { Count: > 0 } games) return false;
        var exe = game.ExePath is { } p ? Path.GetFileName(p) : null;
        return games.Any(g =>
            (g.Steam is not null && game.Source == Models.GameSourceKind.Steam && g.Steam == game.SourceId)
            || (g.Gog is not null && game.Source == Models.GameSourceKind.Gog && g.Gog == game.SourceId)
            || (g.Epic is not null && game.Source == Models.GameSourceKind.Epic && string.Equals(g.Epic, game.SourceId, StringComparison.OrdinalIgnoreCase))
            || (g.Exe is not null && exe is not null && g.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)));
    }

    public static readonly string[] ProvideKinds = { "upscaler", "framegen", "denoiser" };
    /// <summary>Kinds chosen in OptiScaler.ini through the game's dropdowns (they need a select); a denoiser is OptiScaler's own RR choice.</summary>
    public static readonly string[] SelectedKinds = { "upscaler", "framegen" };
}
