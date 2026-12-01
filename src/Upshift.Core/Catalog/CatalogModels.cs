using System.Text.Json.Serialization;
using Upshift.Core.Models;

namespace Upshift.Core.Catalog;

/// <summary>The list of every download source and DLSS 5 backend the app knows about.</summary>
public sealed class UpscalerCatalog
{
    public int Schema { get; set; }
    public string? Updated { get; set; }
    public List<CatalogComponent> Components { get; set; } = new();
    public List<NeuralBackend> NeuralBackends { get; set; } = new();
    public List<KnownFile> KnownNvidiaNrFiles { get; set; } = new();
    public ArtworkSources ArtworkSources { get; set; } = new();
    public PcGamingWikiSource PcGamingWiki { get; set; } = new();
    public RecommendationRules Recommendations { get; set; } = new();
    public List<DlssPreset> DlssPresets { get; set; } = new();
    public Fsr4Support Fsr4 { get; set; } = new();
    public OptiScalerWikiSource OptiScalerWiki { get; set; } = new();
    public Guides Guides { get; set; } = new();

    /// <summary>DLSS DLL version → marketing name ("310.9.1" is DLSS 4.5), checked in order.</summary>
    public List<DlssVersionName> DlssVersionNames { get; set; } = new();

    /// <summary>Newer copies of the DLSS, FSR and XeSS files games ship, and which game files each may replace.</summary>
    public UpscalerFileCatalog UpscalerFiles { get; set; } = new();

    /// <summary>HelixSR (experimental): the one reviewed release Upshift may download and set up, with its hashes.</summary>
    public HelixSrRelease? HelixSr { get; set; }
    /// <summary>HelixSR 3.x (1.9+). <see cref="HelixSr"/> stays at 1.4.3 for older copies and the games set up with it.</summary>
    public HelixSr3Release? HelixSr3 { get; set; }
    /// <summary>The cards AMDNR supports: on them AMDNR Launcher is the suggested upscaling route (1.9+).</summary>
    public AmdnrRoute? Amdnr { get; set; }

    /// <summary>Capcom RE Engine games and REFramework: the engine's fingerprint and the OptiScaler wiki's lists.</summary>
    public ReEngineCatalog? ReEngine { get; set; }

    /// <summary>
    /// Where the user gets the modified FSR 4.1.1b file (Upshift only opens the page, never downloads it), and the release
    /// archive's hash, so a file the user picks can be checked against the archive they downloaded.
    /// </summary>
    public UserFileRelease? Fsr411bRelease { get; set; }

    /// <summary>Where the newest NVIDIA, AMD and Intel drivers are looked up (read only; drivers are never downloaded).</summary>
    public Hardware.DriverChecks? DriverChecks { get; set; }

    /// <summary>
    /// Opt-in test builds (Settings > "OptiScaler test builds"): the official nightly builds. Kept out of Components so
    /// copies that don't know them never show them.
    /// </summary>
    public List<CatalogComponent> TestBuilds { get; set; } = new();

    /// <summary>
    /// Optional add-ons for an OptiScaler install (OptiPatcher), pinned to one release and hash. Kept out of Components so
    /// copies that don't know them never show or download them.
    /// </summary>
    public List<CatalogComponent> Addons { get; set; } = new();

    /// <summary>Games that ship NVIDIA's own DLSS 5: the game's menu turns it on, so the DLSS 5 build of OptiScaler isn't offered.</summary>
    public OfficialDlss5List? OfficialDlss5 { get; set; }

    /// <summary>Per-game advice by card vendor (e.g. which upscaler to set in the game before installing OptiScaler).</summary>
    public List<GameNote> GameNotes { get; set; } = new();

    /// <summary>"Best quality / Balanced / Most FPS" for the Upscaling tab, per card vendor and generation.</summary>
    public List<OptiScalerPresetSet> OptiScalerPresets { get; set; } = new();

    /// <summary>Upscaling built into a game but hidden, turned on by a few lines in the game's own config file.</summary>
    public List<EngineUnlock> EngineUnlocks { get; set; } = new();
}

/// <summary>Games with official DLSS 5, by title (matched like the wiki's titles: case, punctuation and "™" don't matter).</summary>
public sealed class OfficialDlss5List
{
    public List<string> Titles { get; set; } = new();
    public string? Notes { get; set; }
}

/// <summary>
/// Advice for one game on some card vendors, from testing: shown before installing OptiScaler ("Do this first"), on the
/// game page once it's installed, and as the in-game upscaler to pick (ahead of the OptiScaler wiki's advice).
/// </summary>
public sealed class GameNote
{
    /// <summary>The game, for people reading the catalog; also matched when there are no exe names.</summary>
    public List<string> Titles { get; set; } = new();

    /// <summary>The game's exe file names; when given, only these match.</summary>
    public List<string> ExeNames { get; set; } = new();

    /// <summary>"amd", "nvidia", "intel".</summary>
    public List<string> Vendors { get; set; } = new();

    public string? Before { get; set; }
    public string? After { get; set; }

    /// <summary>The upscaler to choose in the game's own menu once OptiScaler is in ("DLSS").</summary>
    public string? InGamePick { get; set; }

    public string? Notes { get; set; }
}

/// <summary>
/// RE Engine games need REFramework before OptiScaler works (OptiScaler wiki). Games are recognised by the engine's
/// files, not by name; the two lists only decide how firm the warning is.
/// </summary>
public sealed class ReEngineCatalog
{
    public string? Notes { get; set; }

    /// <summary>Files next to the exe that mark an RE Engine game (any one of them).</summary>
    public List<string> EngineFiles { get; set; } = new();

    /// <summary>Files or folders next to the exe that mean REFramework is installed (any one of them).</summary>
    public List<string> ReFrameworkFiles { get; set; } = new();

    /// <summary>Wiki titles of games the OptiScaler wiki says crash or don't work without REFramework: the firm warning.</summary>
    public List<string> RequiresReFramework { get; set; } = new();

    /// <summary>Wiki titles of RE Engine games the OptiScaler wiki says don't need REFramework: no warning.</summary>
    public List<string> NoWarning { get; set; } = new();
}

public sealed class UpscalerFileCatalog
{
    /// <summary>Per family, the signer names (certificate O or CN) a new file must be signed by.</summary>
    public Dictionary<UpscalerFamily, List<string>> Signers { get; set; } = new();
    public List<UpscalerFileSource> Sources { get; set; } = new();
}

/// <summary>
/// One DLL a game's file of the same name can be updated to. It replaces a game file whose version is at least
/// MinVersion and below BelowVersion (when set), and older than Version.
/// </summary>
public sealed class UpscalerFileSource
{
    public string File { get; set; } = "";
    public UpscalerFamily Family { get; set; }
    /// <summary>The file's own version (not the SDK's), e.g. "310.9.1" or "2.0.2.68".</summary>
    public string Version { get; set; } = "";
    public string? MinVersion { get; set; }
    public string? BelowVersion { get; set; }
    /// <summary>The catalog component (repo) it comes from.</summary>
    public string ComponentId { get; set; } = "";
    /// <summary>The release tag (or git tag) it's read at.</summary>
    public string Tag { get; set; } = "";
    /// <summary>Read straight from the repository at Tag (checked against GitHub's git blob hash).</summary>
    public string? RepoPath { get; set; }
    /// <summary>Or: the path inside the release's zip (the component's assetPattern picks the zip).</summary>
    public string? ArchivePath { get; set; }

    [JsonIgnore] public string Key => $"{ComponentId}/{Tag}/{File}".ToLowerInvariant();
}

/// <summary>"Which one should I pick?" text for the option dropdowns, kept in the catalog so it can change without a new app.</summary>
public sealed class Guides
{
    public Guide DlssModel { get; set; } = new();
    public Guide Upscaler { get; set; } = new();
    public Guide FrameGen { get; set; } = new();
    public Guide FrameCap { get; set; } = new();
}

public sealed class Guide
{
    public string Title { get; set; } = "Which one should I pick?";
    /// <summary>One per dropdown option (matched by the option's id); only options the dropdown offers are shown.</summary>
    public List<GuideRow> Rows { get; set; } = new();
    /// <summary>Lines about the user's graphics card; the first that matches is shown.</summary>
    public List<GuideNote> CardNotes { get; set; } = new();
    /// <summary>A closing line shown for every card.</summary>
    public string? Footer { get; set; }
}

public sealed class GuideRow
{
    public string Id { get; set; } = "";
    /// <summary>Shown in the table; the dropdown's own label when empty.</summary>
    public string? Name { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Replaces Text for a vendor ("Nvidia", "Amd", "Intel") or a generation ("RDNA 4").</summary>
    public Dictionary<string, string> ForCard { get; set; } = new();
    public string? BestFor { get; set; }

    public string TextFor(GpuVendor? vendor, string? generation) =>
        generation is not null && ForCard.TryGetValue(generation, out var g) ? g
        : vendor is not null && ForCard.TryGetValue(vendor.Value.ToString(), out var v) ? v
        : Text;
}

public sealed class GuideNote
{
    /// <summary>Matches when the card's vendor is listed (empty: any vendor).</summary>
    public List<GpuVendor> Vendors { get; set; } = new();
    /// <summary>Matches when the card's generation is listed (empty: any generation).</summary>
    public List<string> Generations { get; set; } = new();
    public string Text { get; set; } = "";

    public bool Matches(GpuVendor? vendor, string? generation) =>
        (Vendors.Count == 0 || (vendor is not null && Vendors.Contains(vendor.Value)))
        && (Generations.Count == 0 || (generation is not null && Generations.Contains(generation)));
}

public sealed class CatalogComponent
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Description { get; set; } = "";
    public string Repo { get; set; } = "";
    public string? AssetPattern { get; set; }
    public string? RepoFilePath { get; set; }
    public string? PinnedVersion { get; set; }
    /// <summary>The pinned version's file SHA-256, written in the catalog: the download must match it as well as GitHub's own digest.</summary>
    public string? PinnedSha256 { get; set; }
    /// <summary>A download is refused unless GitHub reports a SHA-256 digest for the asset (and it matches).</summary>
    public bool RequireDigest { get; set; }
    /// <summary>
    /// Store downloads: only these paths inside the archive are unpacked (a file, or a folder ending in "/"), folders kept. Null =
    /// everything. Store downloads also never unpack the files Upshift never downloads (NVIDIA's own and modified files).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<string>? KeepPaths { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool SkipNeverDownloaded { get; set; }
    public string? VerifyBeforeRelease { get; set; }

    /// <summary>For a test build: the component it's a test build of ("optiscaler"). Its newest release is its target.</summary>
    public string? TestBuildOf { get; set; }

    /// <summary>True when the app can install this component into games (only OptiScaler so far).</summary>
    public bool Installable { get; set; }

    /// <summary>Maintainer notes about the component's releases (asset names, quirks). Not shown in the app.</summary>
    public string? Notes { get; set; }

    /// <summary>Shown on another component's card (the AMD-NR runtime on AMD-NR's), sharing its channel and settings.</summary>
    public string? GroupWith { get; set; }

    /// <summary>Id of the component that ships this one inside its release (fakenvapi and dlssg-to-fsr3 come with OptiScaler).</summary>
    public string? BundledIn { get; set; }

    /// <summary>Finds the bundled version in the host's release notes; group 1 is the version (e.g. "Fakenvapi 1.4.1").</summary>
    public string? BundledVersionPattern { get; set; }

    /// <summary>
    /// Only these files are kept from the release, wherever the archive has them, flattened into the download folder
    /// (a release that also carries its own installer, scripts and tools: none of those may reach a game). Every one must
    /// be in the archive. Null: everything is kept as the archive lays it out.
    /// </summary>
    public List<string>? PackageFiles { get; set; }

    /// <summary>
    /// A build that brings only its own files (OptiScaler.dll and the like) on top of an installed OptiScaler: switching
    /// to it keeps the installed release's other files (FSR, XeSS, fakenvapi) instead of removing them.
    /// </summary>
    public bool Overlay { get; set; }

    /// <summary>A component Upshift no longer installs: games on it are offered a move to this component id instead.</summary>
    public string? ReplacedBy { get; set; }

    [JsonIgnore] public Uri RepoUrl => new($"https://github.com/{Repo}");
    [JsonIgnore] public string PinnedText => PinnedVersion is null ? "No version pinned" : $"Tested version: {PinnedVersion}";
}

public sealed class NeuralBackend
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ComponentId { get; set; } = "";
    public GpuVendor Vendor { get; set; }
    public List<string> Generations { get; set; } = new();
    public bool NeedsNvidiaDll { get; set; }
    public bool RequiresSignedDll { get; set; } = true;
    public List<NeuralRuntime> Runtimes { get; set; } = new();
    public string Summary { get; set; } = "";

    /// <summary>The oldest NVIDIA driver (e.g. "616.56") the backend works with; null when there's no minimum.</summary>
    public string? MinNvidiaDriver { get; set; }

    /// <summary>The build's default in-game toggle key (a Windows virtual-key code; 36 = Home); null when unbound.</summary>
    public int? ToggleKey { get; set; }
}

public sealed class NeuralRuntime
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>What goes in [DlssNr] NrBackend to choose this runtime ("daniel", "lmxxf").</summary>
    public string? IniValue { get; set; }
    public List<string> Generations { get; set; } = new();
    public string? ComponentId { get; set; }
}

public sealed class KnownFile
{
    public string Version { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public string? Source { get; set; }
}

/// <summary>
/// Where cover art is downloaded from. URL templates use {id}, {name}, {appid}, {formatter} and {ext} placeholders.
/// Sources are tried in this order: Steam's local cache, GOG, Epic, Steam store search, then SteamGridDB (only with a key).
/// </summary>
public sealed class ArtworkSources
{
    public string UserAgent { get; set; } = "Upshift/1.0";
    public int TimeoutSeconds { get; set; } = 20;
    public int MaxParallel { get; set; } = 3;
    /// <summary>A game with no art found anywhere is looked up again after this many days.</summary>
    public int RetryMissingAfterDays { get; set; } = 7;
    public GogArtworkSource Gog { get; set; } = new();
    public EpicArtworkSource Epic { get; set; } = new();
    public SteamSearchArtworkSource SteamSearch { get; set; } = new();
    public SteamGridDbArtworkSource SteamGridDb { get; set; } = new();
}

public sealed class GogArtworkSource
{
    public string? GamesDbUrl { get; set; }
    /// <summary>Fills {formatter} in game.vertical_cover.url_format.</summary>
    public string CoverFormatter { get; set; } = "";
    public string CoverExtension { get; set; } = "jpg";
    public string? ApiUrl { get; set; }
    public string ApiImageLink { get; set; } = "boxArtImage";
}

public sealed class EpicArtworkSource
{
    /// <summary>Environment variables such as %ProgramData% are expanded.</summary>
    public string? CatalogCachePath { get; set; }
    public string? ManifestsPath { get; set; }
    public List<string> ImageTypes { get; set; } = new();
    /// <summary>Appended to the image URL, e.g. to ask Epic's CDN for a smaller copy.</summary>
    public string? ImageQuery { get; set; }
}

public sealed class SteamSearchArtworkSource
{
    public string? SearchUrl { get; set; }
    /// <summary>Tried in order for the matched app.</summary>
    public List<string> ImageUrls { get; set; } = new();
    /// <summary>0 to 1. How close the store's name must be to the game's name after tidying both.</summary>
    public double MinNameSimilarity { get; set; } = 0.9;
}

public sealed class SteamGridDbArtworkSource
{
    public string? SearchUrl { get; set; }
    public string? GridsUrl { get; set; }
}

/// <summary>
/// PCGamingWiki, read through its MediaWiki API for a game's engine and supported upscalers.
/// URL templates use {title} (a page title) and {name} (a tidied game name).
/// </summary>
public sealed class PcGamingWikiSource
{
    /// <summary>Names this app to the wiki's operators, as MediaWiki asks API clients to do.</summary>
    public string UserAgent { get; set; } = "Upshift/1.0";
    public int TimeoutSeconds { get; set; } = 20;
    /// <summary>How long an answer (a page, or "no page") is reused before asking again.</summary>
    public int CacheDays { get; set; } = 30;
    /// <summary>action=parse returning the page's wikitext as JSON.</summary>
    public string? WikitextUrl { get; set; }
    /// <summary>Full-text search, used once when no page has the game's exact name.</summary>
    public string? SearchUrl { get; set; }
    /// <summary>The page link shown next to "Source: PCGamingWiki".</summary>
    public string? PageUrl { get; set; }
    /// <summary>0 to 1. How close a search result's title must be to the game's name.</summary>
    public double MinNameSimilarity { get; set; } = 0.9;
}

/// <summary>Which upscaler and frame generation to suggest for a graphics card. Suggestions only.</summary>
public sealed class RecommendationRules
{
    public List<RecommendationRule> Rules { get; set; } = new();
    public RecommendationRule Fallback { get; set; } = new();
}

public sealed class RecommendationRule
{
    public GpuVendor Vendor { get; set; }
    public List<string> Generations { get; set; } = new();
    /// <summary>Only matches when FSR 4 is officially supported on the card (desktop RDNA 3); otherwise the next rule applies.</summary>
    public bool RequiresOfficialFsr4 { get; set; }
    /// <summary>Suggested when the game has it.</summary>
    public string Upscaler { get; set; } = "";
    /// <summary>Suggested when the game only has other upscalers that OptiScaler can swap out.</summary>
    public string? UpscalerViaOptiScaler { get; set; }
    public string? Alternative { get; set; }
    public string Reason { get; set; } = "";
    public string? FrameGen { get; set; }
    public string? FrameGenReason { get; set; }
}

/// <summary>A DLSS render preset OptiScaler can force, and the oldest nvngx_dlss.dll that has it.</summary>
public sealed class DlssPreset
{
    public string Id { get; set; } = "";
    /// <summary>The number OptiScaler.ini uses (10 = J, 11 = K, 12 = L, 13 = M).</summary>
    public int Value { get; set; }
    public string Name { get; set; } = "";
    public string MinVersion { get; set; } = "";
    public string Note { get; set; } = "";
}

public sealed class Fsr4Support
{
    /// <summary>FSR 4 is official here, so the INT8 options are hidden (desktop cards only; integrated GPUs have their own labels).</summary>
    public List<string> OfficialGenerations { get; set; } = new();
    /// <summary>Cards that support INT8 and may try FSR 4 through OptiScaler.</summary>
    public List<string> Int8Generations { get; set; } = new();
    public string CommunityInt8FileName { get; set; } = "amdxcffx64.dll";
}

/// <summary>The OptiScaler wiki, read as raw markdown/AsciiDoc from its git repo. {page} is a page name like "The-Witcher-3-Wild-Hunt".</summary>
public sealed class OptiScalerWikiSource
{
    public string? CompatibilityListUrl { get; set; }
    public string? PageUrl { get; set; }
    public string? WebPageUrl { get; set; }
    public string? WebListUrl { get; set; }
    public int RefreshDays { get; set; } = 7;
    public string UserAgent { get; set; } = "Upshift/1.0";
}

/// <summary>
/// HelixSR: an unofficial FSR 3.1-compatible upscaler DLL that runs NVIDIA's DLSS network on AMD cards. Its release has
/// no NVIDIA files: its own setup builds them on the user's PC from NVIDIA's DLSS DLL. Upshift only downloads the one
/// release named here, checks it against these hashes, and runs the author's setup script, which it checks too. A new
/// version is offered only after its scripts have been read again and these values changed (never automatically).
/// </summary>
public sealed class HelixSrRelease
{
    public string Version { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public string AssetUrl { get; set; } = "";
    public long AssetSize { get; set; }
    public string AssetSha256 { get; set; } = "";
    /// <summary>The folder the zip unpacks into, e.g. "HelixSR-1.4.3".</summary>
    public string ZipFolder { get; set; } = "";
    /// <summary>Files inside ZipFolder Upshift runs, with their SHA-256: never run when one doesn't match.</summary>
    public Dictionary<string, string> ScriptSha256 { get; set; } = new();
    /// <summary>The script Upshift runs (it calls the other one).</summary>
    public string SetupScript { get; set; } = "helixsr-setup.ps1";
    /// <summary>What the setup downloads, for the notice: name and where from.</summary>
    public List<HelixSrDownload> SetupDownloads { get; set; } = new();
    public string DlssLicenseUrl { get; set; } = "";
    public int SetupMinutes { get; set; }
    /// <summary>Rough disk use: Upshift's shared folder and the setup's tools folder (%LOCALAPPDATA%\HelixSR), in MB.</summary>
    public int FilesMb { get; set; }
    public int ToolsMb { get; set; }
    /// <summary>Cards HelixSR is offered on (GpuInfo.Generation), and those among them nobody has tested yet.</summary>
    public List<string> Generations { get; set; } = new();
    public List<string> UntestedGenerations { get; set; } = new();
    public string? Notes { get; set; }
}

/// <summary>
/// HelixSR 3.x: the release zip, the files Upshift runs (pinned by SHA-256), the tools its setup script would download
/// (the same URLs and SHA-256 as helixsr-setup.ps1), and what the notice lists. Upshift runs only setup/helixsr_setup.py
/// (the build) and never the games step (helixsr_install.py), so no game is changed by the setup.
/// </summary>
public sealed class HelixSr3Release
{
    public string Version { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public string AssetUrl { get; set; } = "";
    public long AssetSize { get; set; }
    public string AssetSha256 { get; set; } = "";
    public string ZipFolder { get; set; } = "";
    /// <summary>Files inside ZipFolder that run or are installed, with their SHA-256: nothing runs when one doesn't match.</summary>
    public Dictionary<string, string> FileSha256 { get; set; } = new();
    /// <summary>The tools, downloaded into %LOCALAPPDATA%\HelixSR as the author's script does.</summary>
    public List<HelixSrTool> Tools { get; set; } = new();
    public List<HelixSrDownload> SetupDownloads { get; set; } = new();
    public string DlssLicenseUrl { get; set; } = "";
    public int SetupMinutes { get; set; }
    public int PresetKMinutes { get; set; }
    public int FilesMb { get; set; }
    public int ToolsMb { get; set; }
    public string? Notes { get; set; }
}

/// <summary>A tool HelixSR's setup needs: python (embeddable zip), numpy (wheel, unpacked into python) or dxc (bin\x64 of the zip).</summary>
public sealed class HelixSrTool
{
    public string Id { get; set; } = "";
    public string Url { get; set; } = "";
    public string Sha256 { get; set; } = "";
}

/// <summary>AMDNR's supported cards (vendor + generations), and the Store entry of its launcher.</summary>
public sealed class AmdnrRoute
{
    public string StoreEntry { get; set; } = "amdnr-launcher";
    public List<CatalogGpu> Gpus { get; set; } = new();
    public string? Notes { get; set; }
}

public sealed class CatalogGpu
{
    public string Vendor { get; set; } = "";
    public List<string> Generations { get; set; } = new();
}

public sealed class HelixSrDownload
{
    public string Name { get; set; } = "";
    public string From { get; set; } = "";
    public string Url { get; set; } = "";
}

/// <summary>A release page for a file the user supplies, and its archive (as the release lists it) for checking their copy.</summary>
public sealed class UserFileRelease
{
    public string Url { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The archive's file name; browsers may add " (1)" before the extension.</summary>
    public string ArchiveName { get; set; } = "";
    public long ArchiveSize { get; set; }
    public string ArchiveSha256 { get; set; } = "";
    /// <summary>The file inside the archive that the user picks.</summary>
    public string FileName { get; set; } = "";
    public string? Notes { get; set; }
}

/// <summary>Presets for one card vendor ("nvidia", "amd", "intel", or "any"), optionally only some generations.</summary>
public sealed class OptiScalerPresetSet
{
    public string Vendor { get; set; } = "any";
    public List<string> Generations { get; set; } = new();
    public List<OptiScalerPreset> Presets { get; set; } = new();
}

public sealed class OptiScalerPreset
{
    /// <summary>"Best quality", "Balanced" or "Most FPS".</summary>
    public string Name { get; set; } = "";
    public string? Note { get; set; }
    public List<CatalogIniValue> Values { get; set; } = new();
}

public sealed class CatalogIniValue
{
    public string Section { get; set; } = "";
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

/// <summary>
/// An engine unlock: specific lines in one game's own config file (e.g. Unreal's Engine.ini in %LOCALAPPDATA%\&lt;Game&gt;\Saved\
/// Config\Windows) that turn on upscaling built into the game but hidden. The only change Upshift makes outside a game folder:
/// only these lines, with a backup and an exact Undo.
/// </summary>
public sealed class EngineUnlock
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>What it turns on, in one line.</summary>
    public string What { get; set; } = "";
    public List<string> Titles { get; set; } = new();
    public List<string> SteamIds { get; set; } = new();
    public List<string> ExeNames { get; set; } = new();
    /// <summary>The config file: %LOCALAPPDATA%, %APPDATA% or %USERPROFILE%\Documents, then the game's own folder.</summary>
    public string File { get; set; } = "";
    public List<CatalogIniValue> Lines { get; set; } = new();
    public string? Notes { get; set; }
    /// <summary>Where the information comes from (a page anyone can check).</summary>
    public string? Source { get; set; }
}
