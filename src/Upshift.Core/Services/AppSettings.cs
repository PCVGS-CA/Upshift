using System.Text.Json;
using Upshift.Core.Catalog;

namespace Upshift.Core.Services;

/// <summary>User preferences, saved as settings.json in the app data folder.</summary>
public sealed class AppSettings
{
    /// <summary>Optional. When set, SteamGridDB is used as the last cover art source.</summary>
    public string? SteamGridDbKey { get; set; }

    /// <summary>Check GitHub for new releases at start-up (at most every 6 hours).</summary>
    public bool AutoCheckUpdates { get; set; } = true;

    /// <summary>"Allow OptiScaler test builds": the official nightly builds, chosen per game. Off by default.</summary>
    public bool OptiScalerTestBuilds { get; set; }

    /// <summary>The one-time notice shown when test builds are first allowed.</summary>
    public bool TestBuildsNoticeShown { get; set; }

    /// <summary>"Update test builds automatically" (true) or "Ask first" (false, the default).</summary>
    public bool TestBuildAutoUpdate { get; set; }

    public DateTime? TestBuildLastCheckUtc { get; set; }

    /// <summary>Games taken back to an earlier test build: left alone by test build updates until "Use the newest test build".</summary>
    public List<string> TestBuildHeldGames { get; set; } = new();

    /// <summary>Optional address of another catalog.json. Empty means Upshift's online catalog (DefaultCatalogUrl).</summary>
    public string CatalogUrl { get; set; } = "";

    /// <summary>
    /// Upshift's own catalog on GitHub, used when CatalogUrl is empty, so fixes and new entries reach everyone with a
    /// commit. When it can't be reached, or isn't newer, the built-in copy is used. Stable versions read catalog.v2.json on
    /// main; Nightlies read it on the "nightly" branch, so their catalog changes never reach Stable before they're ready.
    /// </summary>
    public static string DefaultCatalogUrl { get; } = IsNightlyBuild ? NightlyCatalogUrl : MainCatalogUrl;

    public const string MainCatalogUrl = "https://raw.githubusercontent.com/PCVGS-CA/Upshift/main/src/Upshift.Core/Catalog/catalog.v2.json";
    public const string NightlyCatalogUrl = "https://raw.githubusercontent.com/PCVGS-CA/Upshift/nightly/src/Upshift.Core/Catalog/catalog.v2.json";

    /// <summary>This build's version is a Nightly (x.y.z-nightly.YYYYMMDD).</summary>
    public static bool IsNightlyBuild => IsNightlyVersion(
        System.Reflection.CustomAttributeExtensions.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(AppSettings).Assembly)
            ?.InformationalVersion ?? "");

    public static bool IsNightlyVersion(string version) => version.Contains("-nightly.", StringComparison.OrdinalIgnoreCase);

    public const string StableChannel = "stable";
    public const string NightlyChannel = "nightly";

    /// <summary>
    /// "Update channel" for Upshift itself: "stable" or "nightly"; null until chosen, when it follows the build (Stable, or
    /// Nightly for a Nightly). A string, not an enum, so older versions can always read the file.
    /// </summary>
    public string? UpshiftChannel { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool OnNightlyChannel => UpshiftChannel is { } channel ? channel == NightlyChannel : IsNightlyBuild;

    /// <summary>
    /// At start-up, so the choice survives a change of build: a Nightly is remembered as on the Nightly channel (the finished
    /// release it updates to keeps getting Nightlies), and on a Stable build "stable" is just the default again (so a Nightly
    /// installed over it by hand follows Nightly). True when something changed.
    /// </summary>
    public bool NormalizeChannel(bool nightlyBuild)
    {
        var before = UpshiftChannel;
        if (nightlyBuild) UpshiftChannel ??= NightlyChannel;
        else if (UpshiftChannel == StableChannel) UpshiftChannel = null;
        return UpshiftChannel != before;
    }

    /// <summary>The address actually used: the user's own, or Upshift's online catalog.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string EffectiveCatalogUrl => string.IsNullOrWhiteSpace(CatalogUrl) ? DefaultCatalogUrl : CatalogUrl.Trim();

    public DateTime? LastUpdateCheckUtc { get; set; }

    /// <summary>Games the user hid from the Library ("Hide from library"), by game id, with the name for Settings.</summary>
    public Dictionary<string, string> HiddenGames { get; set; } = new();

    /// <summary>Per component (by catalog id): the chosen channel and whether to download new releases automatically.</summary>
    public Dictionary<string, ComponentPreference> Components { get; set; } = new();

    /// <summary>The monitor the frame cap's numbers come from (Windows' device name, e.g. DISPLAY2); null means the main monitor.</summary>
    public string? FrameCapDisplay { get; set; }

    /// <summary>The key that starts a measurement while a game runs (a Windows virtual-key code; F10 by default).</summary>
    public int MeasureHotkey { get; set; } = 0x79;

    /// <summary>How long a measurement runs, in seconds (the last value typed; 10 to 1800).</summary>
    public int MeasureSeconds { get; set; } = Measure.MeasureThresholds.MeasureSeconds;

    /// <summary>"Show overlay while measuring": Upshift's own corner window with live FPS while a measurement runs.</summary>
    public bool MeasureOverlay { get; set; } = true;

    /// <summary>The overlay's corner: TopLeft, TopRight, BottomLeft or BottomRight.</summary>
    public string OverlayCorner { get; set; } = "TopRight";

    /// <summary>"Default FSR 4 model for new installs": Auto, Full or Lite. Existing games keep their own choice.</summary>
    public string Fsr4ModelDefault { get; set; } = "Auto";

    /// <summary>The overlay's style: "Full" (panel with tiles) or "Minimal" (one line).</summary>
    public string OverlayStyle { get; set; } = "Full";

    /// <summary>The overlay panel's opacity in percent (30 to 100).</summary>
    public int OverlayOpacity { get; set; } = 70;

    /// <summary>"Show on overlay": the ticked items (<see cref="Measure.OverlayItems"/> keys); null means the defaults.</summary>
    public List<string>? OverlayItems { get; set; }

    /// <summary>Games already told that exclusive fullscreen keeps the overlay from showing (said once per game).</summary>
    public List<string> OverlayNoticeShown { get; set; } = new();

    /// <summary>Settings > OptiScaler > "Use OptiScaler on my Radeon instead of AMDNR" (off: AMDNR is the route on the cards it supports).</summary>
    public bool UseOptiScalerOnRadeon { get; set; }

    /// <summary>The app version whose "AMDNR on Radeon" note was shown (shown on first start and once after an update).</summary>
    public string? AmdnrNoteShownFor { get; set; }

    /// <summary>Games with Upshift's OptiScaler whose "use AMDNR instead?" note was answered (Keep, or removed).</summary>
    public List<string> AmdnrNoteGames { get; set; } = new();

    /// <summary>Settings > Experimental > "ANR frame generation (beta)": off by default.</summary>
    public bool AnrEnabled { get; set; }

    /// <summary>The one-time notice shown when ANR is first turned on.</summary>
    public bool AnrNoticeShown { get; set; }

    /// <summary>Upscaler Store add-on updates: automatic (true) or "Ask first" (false, the default). ANR included.</summary>
    public bool StoreAutoUpdate { get; set; }

    public DateTime? StoreLastCheckUtc { get; set; }

    /// <summary>Store entries whose author's repository or release is gone: no more update checks; installed games keep working.</summary>
    public List<string> StoreGone { get; set; } = new();

    /// <summary>"gameId|entryId" for add-ons taken back a version: updates leave them alone until "Use the newest".</summary>
    public List<string> StoreHeld { get; set; } = new();

    /// <summary>Experimental store entries whose notice was confirmed once.</summary>
    public List<string> StoreNoticesShown { get; set; } = new();

    /// <summary>Where SCSKiller.exe is, when the user pointed Upshift at it (Upshift only starts it).</summary>
    public string? ScsKillerPath { get; set; }


    /// <summary>The page Upshift opens on: "library" (default), "updates" or "store".</summary>
    public string StartPage { get; set; } = "library";

    /// <summary>The Settings category opened last (general, optiscaler, measure, store, files, advanced).</summary>
    public string SettingsCategory { get; set; } = "general";

    /// <summary>Collapsible sections the user left open (true) or closed (false), by a fixed key such as "game.changes".</summary>
    public Dictionary<string, bool> OpenSections { get; set; } = new();

    public ComponentPreference For(string componentId) =>
        Components.TryGetValue(componentId, out var p) ? p : Components[componentId] = new ComponentPreference();
}

public enum UpdateChannel { Stable, Beta }

public sealed class ComponentPreference
{
    /// <summary>Stable = the catalog's tested version; Beta = the newest release, pre-releases included.</summary>
    public UpdateChannel Channel { get; set; } = UpdateChannel.Stable;

    /// <summary>Download the channel's newest release automatically after each check.</summary>
    public bool KeepUpdated { get; set; }
}

public sealed class SettingsStore
{
    private readonly string _path;
    private readonly object _sync = new();
    private AppSettings _current;

    public SettingsStore(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        _path = Path.Combine(dataDir, "settings.json");
        _current = Load();
    }

    public AppSettings Current
    {
        get { lock (_sync) return _current; }
    }

    public void Save(AppSettings settings)
    {
        lock (_sync)
        {
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions
            {
                WriteIndented = true,
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
            }));
            File.Move(temp, _path, overwrite: true);
            _current = settings;
        }
    }

    private AppSettings Load()
    {
        try
        {
            return File.Exists(_path) ? Read(File.ReadAllText(_path)) : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new();
        }
    }

    /// <summary>
    /// Fields this version doesn't know are ignored. A value it can't read (a newer version's new choice, say) costs only
    /// that setting, which goes back to its default, not the whole file.
    /// </summary>
    public static AppSettings Read(string json)
    {
        try { return JsonSerializer.Deserialize<AppSettings>(json, CatalogLoader.JsonOptions) ?? new(); }
        catch (JsonException)
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject all) throw;
            foreach (var name in all.Select(p => p.Key).ToList())
            {
                var one = new System.Text.Json.Nodes.JsonObject { [name] = all[name]?.DeepClone() };
                try { one.Deserialize<AppSettings>(CatalogLoader.JsonOptions); }
                catch (JsonException) { all.Remove(name); }
            }
            return all.Deserialize<AppSettings>(CatalogLoader.JsonOptions) ?? new();
        }
    }
}
