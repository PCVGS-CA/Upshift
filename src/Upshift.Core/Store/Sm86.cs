namespace Upshift.Core.Store;

/// <summary>One of an add-on's settings on the game page: its key in the add-on's own ini, its default, and the values offered.</summary>
public sealed record Sm86Setting(string Label, string Section, string Key, string Default, IReadOnlyList<(string Value, string Label)> Options);

/// <summary>An add-on's settings on the game page: its ini (next to the game's exe), the settings, and a line under them.</summary>
public sealed record AddonSettings(string IniName, IReadOnlyList<Sm86Setting> Settings, string Note);

/// <summary>Store add-ons with settings on the game page, by entry id. Keys and values come from each project's own shipped ini.</summary>
public static class AddonSettingsList
{
    public static AddonSettings? For(string entryId) => entryId switch
    {
        StoreCatalog.NvidiaBundleEntry => new(Sm86.IniName, Sm86.Settings,
            "Changes apply the next time the game starts. Turn on DLSS Frame Generation in the game's menu."),
        OtterRr.EntryId => new(OtterRr.IniName, OtterRr.Settings,
            "OtterRR reloads OtterRR.ini about half a second after a change, so this can be changed while the game runs. The preset is ignored in Fidelity mode."),
        _ => null
    };
}

/// <summary>
/// dlssg_for_sm86 (Store entry "dlssg-for-sm86"): the settings the game page offers, taken from the dlssg_sm86.ini its
/// 0.4.3-bugfix release ships (comments quoted there). It reads the file at game start; an invalid value turns that feature off.
/// </summary>
public static class Sm86
{
    public const string IniName = "dlssg_sm86.ini";

    public static readonly IReadOnlyList<Sm86Setting> Settings = new[]
    {
        // "; A=default, B=UI recomposition, C=FG Lite (faster, slightly lower HUD/edge quality)"
        new Sm86Setting("Frame generation preset", "DLSSG", "Preset", "A", new[]
        {
            ("A", "A: default"), ("B", "B: UI recomposition"), ("C", "C: FG Lite (faster, slightly lower HUD and edge quality)")
        }),
        // "; 0=stock, 1=bit-exact accel (default), 2=tier 1 + lossy image kernels, 3=max lossy speed"
        new Sm86Setting("Optimized kernels", "DLSSG", "Optimized", "1", new[]
        {
            ("0", "0: stock"), ("1", "1: bit-exact speed-up (default)"), ("2", "2: plus lossy image kernels"), ("3", "3: fastest, lossy")
        }),
        // "[SuperResolution] … Off (default) | Auto-PERF (Performance tier) | Auto-INT8 (Precision tier)"
        new Sm86Setting("INT8 super resolution", "SuperResolution", "Mode", "Off", new[]
        {
            ("Off", "Off (default)"), ("Auto-INT8", "On: INT8, precision tier")
        })
    };
}

/// <summary>
/// OtterRR (Store entry "otterrr"): the settings the game page offers, from the OtterRR.ini its v2.0.1 release ships
/// ([OtterRR] Mode and Preset, with that file's own comments). OtterRR reloads the file about 0.5 s after it changes.
/// </summary>
public static class OtterRr
{
    public const string EntryId = "otterrr";
    public const string IniName = "OtterRR.ini";

    public static readonly IReadOnlyList<Sm86Setting> Settings = new[]
    {
        // "; standard = Recommended fast pipeline … fidelity = Full unpruned reference kernels (highest quality, slower …)"
        new Sm86Setting("Mode", "OtterRR", "Mode", "standard", new[]
        {
            ("standard", "Standard: the recommended fast pipeline (default)"), ("fidelity", "Fidelity: full reference kernels, highest quality, slower")
        }),
        // "; full … quality … balanced (default) … performance … ultra_performance … v2_experimental …"
        new Sm86Setting("Preset", "OtterRR", "Preset", "balanced", new[]
        {
            ("full", "Full: baseline, highest fidelity"), ("quality", "Quality: minor speed-up"), ("balanced", "Balanced: quality and speed (default)"),
            ("performance", "Performance: faster (+22 MB VRAM)"), ("ultra_performance", "Ultra performance: fastest, less VRAM on RDNA 4"),
            ("v2_experimental", "v2 experimental: extreme speed on RDNA 4")
        })
    };
}
