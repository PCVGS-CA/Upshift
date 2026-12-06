namespace Upshift.Core.Store;

/// <summary>One of dlssg_for_sm86's settings on the game page: its key in dlssg_sm86.ini, its default, and the values offered.</summary>
public sealed record Sm86Setting(string Label, string Section, string Key, string Default, IReadOnlyList<(string Value, string Label)> Options);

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
