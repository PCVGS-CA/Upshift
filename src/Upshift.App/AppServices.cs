using System.Reflection;
using Upshift.Core.Artwork;
using Upshift.Core.Catalog;
using Upshift.Core.Components;
using Upshift.Core.Wiki;
using Upshift.Core.Hardware;
using Upshift.Core.Install;
using Upshift.Core.Services;
using Upshift.Core.UserFiles;

namespace Upshift.App;

/// <summary>The few shared objects the whole app uses.</summary>
public static class AppServices
{
    /// <summary>
    /// %LocalAppData%\Upshift. Chosen by App.OnLaunched (after moving older data across) before anything here is used,
    /// because every service below is created from it the first time AppServices is touched.
    /// </summary>
    public static string DataDir => DataFolder.Path;

    public static GameLibraryService Library { get; } = new(DataDir);

    // Before Catalog: which catalog to use depends on the "catalogUrl" setting.
    public static SettingsStore Settings { get; } = new(DataDir);

    /// <summary>The catalog compiled into the app.</summary>
    public static UpscalerCatalog BuiltInCatalog { get; } = CatalogLoader.LoadBuiltIn();

    public static UpscalerCatalog Catalog { get; } = LoadCatalog();

    /// <summary>True when Catalog is the downloaded online one (Upshift's, or the "catalogUrl" address) rather than the built-in one.</summary>
    public static bool UsingRemoteCatalog { get; private set; }

    /// <summary>
    /// The online catalog (Upshift's, or the "catalogUrl" address) when it's valid and newer, otherwise the built-in one,
    /// with every web request identifying itself as "Upshift/&lt;version&gt;".
    /// </summary>
    private static UpscalerCatalog LoadCatalog()
    {
        var remote = RemoteCatalog.LoadIfNewer(DataDir, Settings.Current.EffectiveCatalogUrl, BuiltInCatalog);
        UsingRemoteCatalog = remote is not null;
        var catalog = remote ?? CatalogLoader.LoadBuiltIn();
        catalog.ArtworkSources.UserAgent = AppInfo.UserAgent;
        catalog.PcGamingWiki.UserAgent = $"{AppInfo.UserAgent} (Upshift for Windows; reads engine and upscaler info)";
        catalog.OptiScalerWiki.UserAgent = AppInfo.UserAgent;
        return catalog;
    }

    public static ArtworkFinder Artwork { get; } = new(Catalog.ArtworkSources, Library.ArtworkDir, () => Settings.Current.SteamGridDbKey);

    public static PcGamingWikiClient WikiClient { get; } = new(Catalog.PcGamingWiki);

    public static WikiCache WikiCache { get; } = new(DataDir);

    /// <summary>Downloaded releases (OptiScaler etc.), kept under components\.</summary>
    public static ComponentStore Components { get; } = new(DataDir, AppInfo.UserAgent);

    /// <summary>Release checks for every catalog component (GitHub, cached with ETags).</summary>
    public static UpdateChecker Updates { get; } = new(Components, Settings, Catalog.Components.Concat(Catalog.TestBuilds).ToList());

    /// <summary>The last line about the online catalog, for Settings and the Updates page (null when there's nothing to say).</summary>
    public static string? CatalogStatus { get; set; }

    /// <summary>The official OptiScaler entry from the catalog (repo and pinned version).</summary>
    public static CatalogComponent OptiScaler => Catalog.Components.First(c => c.Id == "optiscaler");

    /// <summary>Files the user supplies (DLSS 5, FSR 4.0.2c INT8). Never downloaded or bundled.</summary>
    public static UserFileStore UserFiles { get; } = new(DataDir);

    /// <summary>Uninstalls and their results, and when Upshift last started each game (outlasts OptiScaler's record).</summary>
    public static Core.Services.GameHistoryStore History { get; } = new(DataDir);

    /// <summary>Raised when Upshift's window comes back to the front (e.g. after playing), so statuses can be read again.</summary>
    public static event Action? WindowActivated;
    public static void RaiseWindowActivated() => WindowActivated?.Invoke();

    /// <summary>"Measure performance" results per game (kept on this PC only).</summary>
    public static Core.Measure.MeasurementStore Measurements { get; } = new(DataDir);

    public static InstallPreferences InstallPrefs { get; } = new(DataDir);

    /// <summary>Each game's launch options for Play.</summary>
    public static Core.Launch.LaunchOptionsStore LaunchOptions { get; } = new(DataDir);

    public static OptiScalerWikiClient OptiWiki { get; } = new(Catalog.OptiScalerWiki, DataDir);

    /// <summary>"Suggestions for this game" from the OptiScaler wiki (or general advice).</summary>
    public static SuggestionService Suggestions { get; } = new(OptiWiki, DataDir, () => OptiIniKeys);

    private static IReadOnlyDictionary<string, List<string>>? _optiIniKeys;

    /// <summary>Every setting name in the downloaded OptiScaler.ini, and its section (for turning wiki fixes into ini changes).</summary>
    public static IReadOnlyDictionary<string, List<string>> OptiIniKeys
    {
        get
        {
            if (_optiIniKeys is not null) return _optiIniKeys;
            var ini = Components.TryGetCached(OptiScaler) is { } c ? Path.Combine(c.Folder, "OptiScaler.ini") : null;
            if (ini is null || !File.Exists(ini)) return new Dictionary<string, List<string>>();
            return _optiIniKeys = IniFile.Load(ini).KeyIndex();
        }
    }

    /// <summary>The primary graphics card once detection has finished (null until then).</summary>
    public static GpuInfo? Gpu => _gpus is { IsCompletedSuccessfully: true } t ? GpuDetector.PickPrimary(t.Result) : null;

    /// <summary>
    /// Developer preview only (Settings, opened with Shift held): a card to pretend this PC has, so the DLSS 5 screens
    /// can be seen as AMD or Intel users see them. Never saved, and nothing is installed while it's set.
    /// </summary>
    public static GpuInfo? PretendGpu { get; private set; }

    /// <summary>The card the DLSS 5 screens describe: the pretend one when set, otherwise this PC's.</summary>
    public static GpuInfo? EffectiveGpu => PretendGpu ?? Gpu;

    /// <summary>
    /// AMDNR is the upscaling route on this card (a Radeon card AMDNR supports, and "Use OptiScaler on my Radeon instead of AMDNR"
    /// is off): Upshift suggests AMDNR Launcher and hides its own OptiScaler install, DLSS 5 build and AMD-NR. Games that already
    /// have Upshift's OptiScaler keep it as it is.
    /// </summary>
    public static bool AmdnrActive => Core.Advice.Amdnr.Active(EffectiveGpu, Catalog.Amdnr, Settings.Current.UseOptiScalerOnRadeon);

    /// <summary>The card is one AMDNR supports (whatever the setting).</summary>
    public static bool AmdnrSupported => Core.Advice.Amdnr.Supported(EffectiveGpu, Catalog.Amdnr);

    /// <summary>HelixSR 3 is set up: then OptiScaler and HelixSR stay available on AMDNR cards, for the games the user picks.</summary>
    public static bool HelixSr3SetUp => Core.Install.HelixSr3.Installed(DataDir) is not null;

    /// <summary>
    /// OtterRR (an OptiScaler plugin for Radeon) is downloaded or in a game: like HelixSR, OptiScaler and its settings then stay
    /// available on AMDNR cards for the games the user picks. AMDNR stays the suggestion.
    /// </summary>
    public static bool OtterRrWanted
    {
        get
        {
            try
            {
                return Services.StoreService.Store.Find(Core.Store.OtterRr.EntryId) is { } otter
                       && (Services.StoreService.Downloaded(otter) || Services.StoreService.Games(otter.Id).Count > 0);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
        }
    }

    /// <summary>Raised when the card the DLSS 5 screens describe changes (detected, or a pretend one set), so they redraw.</summary>
    public static event Action? EffectiveGpuChanged;

    public static void RaiseEffectiveGpuChanged() => EffectiveGpuChanged?.Invoke();

    /// <summary>The cards offered for the preview.</summary>
    public static IReadOnlyList<GpuInfo> PretendGpus { get; } = new[]
    {
        new GpuInfo("NVIDIA GeForce RTX 5080", Core.Models.GpuVendor.Nvidia, 0x10DE, 0x2C02, "32.0.16.1692", "Blackwell", false),
        new GpuInfo("NVIDIA GeForce RTX 4070", Core.Models.GpuVendor.Nvidia, 0x10DE, 0x2786, "32.0.16.1692", "Ada Lovelace", false),
        new GpuInfo("NVIDIA GeForce RTX 3070", Core.Models.GpuVendor.Nvidia, 0x10DE, 0x2484, "32.0.16.1692", "Ampere", false),
        new GpuInfo("AMD Radeon RX 9070 XT", Core.Models.GpuVendor.Amd, 0x1002, 0x7550, "32.0.21013.1000", "RDNA 4", false),
        new GpuInfo("AMD Radeon RX 7900 XTX", Core.Models.GpuVendor.Amd, 0x1002, 0x744C, "32.0.21013.1000", "RDNA 3", false),
        new GpuInfo("AMD Radeon RX 6800", Core.Models.GpuVendor.Amd, 0x1002, 0x73BF, "32.0.21013.1000", "RDNA 2", false),
        new GpuInfo("AMD Radeon RX 6600", Core.Models.GpuVendor.Amd, 0x1002, 0x73FF, "32.0.21013.1000", "RDNA 2", false),
        new GpuInfo("AMD Radeon RX 5700 XT", Core.Models.GpuVendor.Amd, 0x1002, 0x731F, "32.0.21013.1000", "RDNA 1", false),
        new GpuInfo("AMD Radeon 680M", Core.Models.GpuVendor.Amd, 0x1002, 0x1681, "32.0.21013.1000", "RDNA 2 integrated", true),
        new GpuInfo("Intel Arc B580 Graphics", Core.Models.GpuVendor.Intel, 0x8086, 0xE20B, "32.0.101.6979", "Battlemage", false)
    };

    public static void SetPretendGpu(GpuInfo? gpu)
    {
        PretendGpu = gpu;
        EffectiveGpuChanged?.Invoke();
    }

    /// <summary>
    /// Developer option (Settings, opened with Shift held): offer HelixSR on this PC's card even though it's normally
    /// only offered on RDNA 1 and RDNA 2, so the whole flow can be tried on any card. Off at every start, never saved.
    /// </summary>
    public static bool ShowHelixSrForTesting { get; private set; }

    public static void SetShowHelixSrForTesting(bool on)
    {
        ShowHelixSrForTesting = on;
        EffectiveGpuChanged?.Invoke();
    }

    /// <summary>
    /// Developer option: an Adrenalin version to use instead of this PC's ("26.10.1"), so official FSR 4.1 can be tried
    /// with a pretend AMD card. Session-only, never saved.
    /// </summary>
    public static string? PretendAmdDriver { get; private set; }

    public static void SetPretendAmdDriver(string? version)
    {
        PretendAmdDriver = string.IsNullOrWhiteSpace(version) ? null : version.Trim();
        EffectiveGpuChanged?.Invoke();
    }

    /// <summary>The processor's name (for Ryzen Z2 handhelds, whose graphics have no model name).</summary>
    public static string? ProcessorName => _processor ??= PcInfo.Read(null, null).Processor ?? "";
    private static string? _processor;

    /// <summary>The effective card's driver details from the registry (a pretend card reads nothing).</summary>
    public static DriverDetails EffectiveDriver => PretendGpu is not null ? DriverDetails.None
        : _driver ??= DriverDetails.Read(Gpu);
    private static DriverDetails? _driver;

    /// <summary>Reads the driver again (the Store's "Check again" after a driver update).</summary>
    public static void RefreshDriver() => _driver = null;

    /// <summary>AMD's official FSR 4.1 (Adrenalin 26.10.1) on the effective card. Never throws.</summary>
    public static OfficialFsr4 OfficialFsr4
    {
        get
        {
            try
            {
                var gpu = EffectiveGpu;
                var adrenalin = PretendAmdDriver ?? EffectiveDriver.AdrenalinVersion;
                return AmdOfficialFsr4.For(gpu, PretendGpu is not null ? null : ProcessorName, adrenalin);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return OfficialFsr4.NotCovered; }
        }
    }

    /// <summary>Raised when a setting that affects cover art changes, so the Library can look again.</summary>
    public static event Action? ArtworkSettingsChanged;

    public static void RaiseArtworkSettingsChanged() => ArtworkSettingsChanged?.Invoke();

    /// <summary>Raised when Settings shows a hidden game again, so the Library can bring its card back.</summary>
    public static event Action? HiddenGamesChanged;

    public static void RaiseHiddenGamesChanged() => HiddenGamesChanged?.Invoke();

    private static Task<IReadOnlyList<GpuInfo>>? _gpus;

    /// <summary>Runs GPU detection once, in the background, and reuses the answer.</summary>
    public static Task<IReadOnlyList<GpuInfo>> GetAllGpusAsync() => _gpus ??= Task.Run(() => GpuDetector.DetectAll());

    public static async Task<GpuInfo?> GetGpuAsync() => GpuDetector.PickPrimary(await GetAllGpusAsync());
}

/// <summary>Where the app keeps its data. Set once at start-up, before AppServices is first used.</summary>
public static class DataFolder
{
    public static string Path { get; set; } = Core.Services.DataMigration.NewDataDir;
}

/// <summary>The app's name and version, e.g. for the About section and the HTTP User-Agent ("Upshift/1.0.0").</summary>
public static class AppInfo
{
    /// <summary>From Directory.Build.props, e.g. "1.0.0" or "1.9.0-nightly.20261227".</summary>
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "1.0.0";

    public static string UserAgent => $"Upshift/{Version}";

    /// <summary>Where Upshift's releases are published; the installer and the app's own updates come from here.</summary>
    public const string RepoUrl = "https://github.com/PCVGS-CA/Upshift";

    /// <summary>The Assets folder next to Upshift.exe (logo and icons).</summary>
    public static string AssetsDir => Path.Combine(Core.Services.AppLocations.ExeDir, "Assets");
}
