using System.Text.Json;
using Upshift.Core.Hardware;
using Upshift.Core.Models;
using Upshift.Core.Store;

namespace Upshift.Core.Install;

/// <summary>A HelixSR mode this card gets: its id, its name and how sure HelixSR's own GPU table is ("Expected", "May work"…).</summary>
public sealed record HelixMode(string Id, string Label, string Level, string? Note);

/// <summary>What Upshift set up for HelixSR 3: the version, when, the release zip's hash, whether Preset K was built.</summary>
public sealed class HelixSr3Installed
{
    public string Version { get; set; } = "";
    public DateTime SetUpUtc { get; set; }
    public string AssetSha256 { get; set; } = "";
    public bool PresetK { get; set; }
}

/// <summary>
/// HelixSR 3.x (1.9+). Upshift runs the release's build step once (HelixSr3Setup) and keeps a ready game package in
/// data\helixsr\v3\scaler: HelixSR Scaler (HelixSR's own OptiScaler, GPL-3.0) without NVIDIA's Streamline files, plus the
/// HelixSR folder with the built helixsr.dll (and Preset K's k folder when built). A game uses HelixSR by switching from
/// Upshift's OptiScaler to that package (the same switch as the DLSS 5 build: exact return point, Switch back), and each mode
/// is chosen with the values HelixSR Scaler's own OptiScaler.ini and setup write:
///   HLX DLSS        [Upscalers] Dx12Upscaler = dlss, [DLSS] HelixSR = true ("HelixSR is used as the DLSS upscaler when …
///                   HelixSR\helixsr.dll is next to the game"), [Plugins] LoadAsiPlugins = true (helixsr_bridge.py,
///                   write_scaler_defaults, for this layout: OptiPatcher needs the ASI loader)
///   Preset K        the same values: the ini has no key for it; it's picked in HelixSR Scaler's menu (Insert), DLSS Upscaler
///   HLX FSR 4       Dx12Upscaler = ffx (OptiScaler\amd_fidelityfx_upscaler_dx12.dll is HLX FSR 4 in this package)
///   HLX FSR 4 Full  Dx12Upscaler = HLX FSR 4 Full (a folder in OptiScaler\custom: "or the name of a folder in the 'custom' folder")
/// HelixSR 1.4.3's games (OptiScaler's FidelityFX paths into data\helixsr\files) keep those files and keep working.
/// </summary>
public static class HelixSr3
{
    public const string ScalerComponentId = "helixsr-scaler";
    public const string ScalerName = "HelixSR Scaler";
    public const string HlxDlss = "hlx-dlss", PresetK = "preset-k", HlxFsr4 = "hlx-fsr4", HlxFsr4Full = "hlx-fsr4-full";
    public static readonly string[] ModeIds = { HlxDlss, PresetK, HlxFsr4, HlxFsr4Full };
    public const string ChoicePrefix = "helixsr:";
    public const string MarkerName = "upshift-helixsr3.json";
    public const string FullFolder = "HLX FSR 4 Full";

    public static string Label(string mode) => mode switch
    {
        HlxDlss => "HLX DLSS", PresetK => "Preset K", HlxFsr4 => "HLX FSR 4", HlxFsr4Full => "HLX FSR 4 Full", _ => mode
    };

    /// <summary>What each mode is, in one line (HelixSR's README).</summary>
    public static string What(string mode) => mode switch
    {
        HlxDlss => "NVIDIA's DLSS Model E network: fast and stable.",
        PresetK => "NVIDIA's DLSS 4 Preset K network: sharper, about 2.5× the cost of HLX DLSS.",
        HlxFsr4 => "AMD's smaller FSR 4 network: fast.",
        HlxFsr4Full => "AMD's full FSR 4 network: sharper and slower than HLX FSR 4.",
        _ => ""
    };

    public static string Root(string dataDir) => Path.Combine(HelixSr.Root(dataDir), "v3");
    public static string ScalerDir(string dataDir) => Path.Combine(Root(dataDir), "scaler");
    private static string MarkerPath(string dataDir) => Path.Combine(Root(dataDir), MarkerName);

    // ---------------- cards ----------------

    /// <summary>
    /// The modes this card gets, from the Store's HelixSR entry (HelixSR's own GPU table, so the list can change without an
    /// app update). Empty when the card isn't listed: then <see cref="WhyNot"/> says why.
    /// </summary>
    public static List<HelixMode> ModesFor(GpuInfo? gpu, StoreEntry? entry)
    {
        if (gpu is null || entry?.HelixModes is not { } sets) return new();
        var vendor = gpu.Vendor.ToString().ToLowerInvariant();
        var set = sets.FirstOrDefault(s => s.Vendor == vendor && s.Generations.Contains(gpu.Generation, StringComparer.OrdinalIgnoreCase));
        return set is null ? new() : ModeIds.Where(set.Modes.ContainsKey).Select(m => new HelixMode(m, Label(m), set.Modes[m], set.Note)).ToList();
    }

    /// <summary>Why this card doesn't see HelixSR, or null when it does.</summary>
    public static string? WhyNot(GpuInfo? gpu, StoreEntry? entry)
    {
        if (ModesFor(gpu, entry).Count > 0) return null;
        if (gpu is null) return "Upshift couldn't detect your graphics card.";
        if (OptiScalerOptions.IsNvidiaRtx(gpu)) return $"Your {HelixSr.ShortName(gpu.Name)} doesn't need it: it runs NVIDIA's DLSS itself.";
        return $"HelixSR doesn't list your card ({gpu.Name}) in its GPU table.";
    }

    // ---------------- the shared package ----------------

    /// <summary>What's set up (null when nothing complete is there). Never throws.</summary>
    public static HelixSr3Installed? Installed(string dataDir)
    {
        try
        {
            var scaler = ScalerDir(dataDir);
            if (!File.Exists(MarkerPath(dataDir)) || !File.Exists(Path.Combine(scaler, "OptiScaler.dll"))
                || !File.Exists(Path.Combine(scaler, "HelixSR", "helixsr.dll"))) return null;
            var record = JsonSerializer.Deserialize<HelixSr3Installed>(File.ReadAllText(MarkerPath(dataDir)));
            return record is { Version.Length: > 0 } ? record : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    public static void WriteMarker(string dataDir, HelixSr3Installed installed)
    {
        Directory.CreateDirectory(Root(dataDir));
        File.WriteAllText(MarkerPath(dataDir), JsonSerializer.Serialize(installed, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Preset K's files are in the package (the setup built them).</summary>
    public static bool HasPresetK(string dataDir) =>
        Directory.Exists(Path.Combine(ScalerDir(dataDir), "HelixSR", "k")) && File.Exists(Path.Combine(ScalerDir(dataDir), "HelixSR", "k", "helixsr.dll"));

    /// <summary>A game on HelixSR Scaler (switched by Upshift).</summary>
    public static bool IsScaler(InstallManifest? manifest) => manifest is { Removed: false, ComponentId: ScalerComponentId };

    // ---------------- OptiScaler.ini (HelixSR Scaler's) ----------------

    /// <summary>The values that choose a mode in HelixSR Scaler's OptiScaler.ini (see the class summary for where each comes from).</summary>
    public static List<IniSetting> IniFor(string mode) => mode switch
    {
        HlxDlss or PresetK => new()
        {
            new("Upscalers", "Dx12Upscaler", "dlss"), new("DLSS", "HelixSR", "true"), new("Plugins", "LoadAsiPlugins", "true"),
            new("FSR", "UpscalerIndex", null)
        },
        HlxFsr4 => new() { new("Upscalers", "Dx12Upscaler", "ffx"), new("FSR", "UpscalerIndex", null), new("Plugins", "LoadAsiPlugins", "true") },
        HlxFsr4Full => new() { new("Upscalers", "Dx12Upscaler", FullFolder), new("Plugins", "LoadAsiPlugins", "true") },
        _ => throw new ArgumentException($"unknown HelixSR mode {mode}")
    };

    /// <summary>The mode a game's HelixSR Scaler ini is set to (Preset K can't be told from HLX DLSS: it's a menu choice), or null.</summary>
    public static string? CurrentMode(IniFile ini)
    {
        var up = ini.Get("Upscalers", "Dx12Upscaler")?.Trim();
        if (up is null) return null;
        if (up.Equals(FullFolder, StringComparison.OrdinalIgnoreCase)) return HlxFsr4Full;
        if (up.Equals("ffx", StringComparison.OrdinalIgnoreCase)) return HlxFsr4;
        if (up.Equals("dlss", StringComparison.OrdinalIgnoreCase) && !string.Equals(ini.Get("DLSS", "HelixSR")?.Trim(), "false", StringComparison.OrdinalIgnoreCase))
            return HlxDlss;
        return null;
    }

    /// <summary>The game's choice id for a mode ("helixsr:hlx-dlss").</summary>
    public static string ChoiceId(string mode) => ChoicePrefix + mode;
    public static string? ModeOfChoice(string? choiceId) =>
        choiceId is not null && choiceId.StartsWith(ChoicePrefix, StringComparison.Ordinal) && ModeIds.Contains(choiceId[ChoicePrefix.Length..]) ? choiceId[ChoicePrefix.Length..] : null;

    /// <summary>
    /// Files of HelixSR Scaler's package that never go into Upshift's game package: NVIDIA's Streamline DLLs (OptiScaler\streamline),
    /// HelixSR's frame generation (not built by this release's setup; its DLL is named like NVIDIA's), and the package's own
    /// readme and Linux script.
    /// </summary>
    public static bool LeftOutOfPackage(string relative)
    {
        var r = relative.Replace('\\', '/');
        var name = Path.GetFileName(r);
        return StoreCatalog.IsNeverDownloadedPath(r) || StoreCatalog.IsNeverDownloaded(name)
               || name.StartsWith("nvngx_dlss", StringComparison.OrdinalIgnoreCase)
               || r.Contains("/custom/HelixSR-FG/", StringComparison.OrdinalIgnoreCase) || r.StartsWith("OptiScaler/custom/HelixSR-FG", StringComparison.OrdinalIgnoreCase)
               || name.Equals("README.txt", StringComparison.OrdinalIgnoreCase) || name.Equals("README-Linux.txt", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith(".sh", StringComparison.OrdinalIgnoreCase) || name.Equals("HelixSR-Scaler-package.txt", StringComparison.OrdinalIgnoreCase);
    }
}
