using System.Text.RegularExpressions;
using Upshift.Core.Catalog;
using Upshift.Core.Hardware;
using Upshift.Core.Models;

namespace Upshift.Core.Install;

/// <summary>One choice of a setting: what's written to OptiScaler.ini, and its words.</summary>
public sealed record SettingChoice(string Label, IReadOnlyList<IniSetting> Values);

/// <summary>
/// A setting on the game's Upscaling tab in plain words. It's shown only when the installed OptiScaler.ini has every key it
/// writes (so only what that version supports); its default comes from that ini's own comment ("Default (auto) is …").
/// </summary>
public sealed record OptiScalerSetting(string Id, string Label, string Help, string Group, IReadOnlyList<(string Section, string Key)> Keys,
    Func<IniFile, IniComments, GpuInfo?, IReadOnlyList<SettingChoice>> Choices, Func<GpuInfo?, bool>? ForCard = null);

/// <summary>The comment lines above each key of an OptiScaler.ini (its own documentation), read from the installed file.</summary>
public sealed class IniComments
{
    private readonly Dictionary<string, string> _comments = new(StringComparer.OrdinalIgnoreCase);

    public static IniComments Read(string iniPath)
    {
        var result = new IniComments();
        if (!File.Exists(iniPath)) return result;
        string section = "";
        var block = new List<string>();
        foreach (var raw in File.ReadAllLines(iniPath))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1]; block.Clear(); continue; }
            if (line.StartsWith(';')) { block.Add(line.TrimStart(';').Trim()); continue; }
            if (line.Length == 0) { block.Clear(); continue; }
            var eq = line.IndexOf('=');
            if (eq > 0) result._comments[section + "|" + line[..eq].Trim()] = string.Join(" ", block.Where(b => !b.StartsWith("---")));
            block.Clear();
        }
        return result;
    }

    public string Of(string section, string key) => _comments.TryGetValue(section + "|" + key, out var c) ? c : "";

    /// <summary>"Default (auto) is 0.4" → "0.4"; null when the comment doesn't say.</summary>
    public string? Default(string section, string key) =>
        Regex.Match(Of(section, key), @"Default \(auto\) is ([^\s,;]+)", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value.TrimEnd('.') : null;
}

/// <summary>
/// The Upscaling tab's OptiScaler control panel, beyond the upscaler / frame generation / frame cap / FSR 4 model / DLSS model
/// choices it already had: render resolution, sharpening, XeSS model, and "If the game has problems" (spoofing, which of the
/// game's upscalers OptiScaler takes over). Keys and values are the ones OptiScaler 0.9.4 and the v10 test builds document in
/// their own OptiScaler.ini; each is offered only when the game's installed ini has its keys.
/// </summary>
public static class OptiScalerSettings
{
    private static IniSetting S(string section, string key, string? value) => new(section, key, value);

    /// <summary>Upscale ratios: the game renders at 1/ratio of the output size.</summary>
    private static readonly (string Label, string Ratio)[] Ratios =
    {
        ("100% (native, like DLAA)", "1.0"), ("77% (Ultra quality)", "1.3"), ("67% (Quality)", "1.5"), ("59% (Balanced)", "1.7"),
        ("50% (Performance)", "2.0"), ("33% (Ultra performance)", "3.0")
    };

    public static readonly IReadOnlyList<OptiScalerSetting> All = new List<OptiScalerSetting>
    {
        new("render", "Render resolution", "OptiScaler renders the game at this share of your screen's resolution, whatever quality mode the game is set to.",
            "main", new[] { ("UpscaleRatio", "UpscaleRatioOverrideEnabled"), ("UpscaleRatio", "UpscaleRatioOverrideValue") },
            (_, _, _) => new[] { new SettingChoice("The game's quality mode", new[] { S("UpscaleRatio", "UpscaleRatioOverrideEnabled", "false") }) }
                .Concat(Ratios.Select(r => new SettingChoice(r.Label, new[] { S("UpscaleRatio", "UpscaleRatioOverrideEnabled", "true"), S("UpscaleRatio", "UpscaleRatioOverrideValue", r.Ratio) })))
                .ToList()),
        new("sharpening", "Sharpening", "OptiScaler's sharpening, instead of the game's. Higher is crisper; too high can look grainy.",
            "main", new[] { ("Sharpness", "OverrideSharpness"), ("Sharpness", "Sharpness") },
            (_, comments, _) =>
            {
                var def = comments.Default("Sharpness", "Sharpness");
                // The usual steps, plus this version's own default when it's between them (0.3 in 0.9.4).
                var levels = new[] { "0.0", "0.2", "0.4", "0.6", "0.8", "1.0" }.ToList();
                if (def is not null && double.TryParse(def, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)
                    && d is >= 0 and <= 1.3 && !levels.Any(l => Same(l, def)))
                    levels = levels.Append(d.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture))
                        .OrderBy(l => double.Parse(l, System.Globalization.CultureInfo.InvariantCulture)).ToList();
                return new[] { new SettingChoice("The game decides", new[] { S("Sharpness", "OverrideSharpness", "false") }) }
                    .Concat(levels.Select(l => new SettingChoice(l == "0.0" ? "Off (0)" : l + (def is not null && Same(l, def) ? " (OptiScaler's default)" : ""),
                        new[] { S("Sharpness", "OverrideSharpness", "true"), S("Sharpness", "Sharpness", l) })))
                    .ToList();
            }),
        new("sharpenshader", "Sharpening type", "RCAS is AMD's sharpening; the depth-based ones sharpen less across object edges to avoid halos.",
            "main", new[] { ("Sharpness", "Shader") },
            (_, _, _) => new[]
            {
                new SettingChoice("RCAS (OptiScaler's default)", new[] { S("Sharpness", "Shader", "auto") }),
                new SettingChoice("Depth-based (fewer halos)", new[] { S("Sharpness", "Shader", "da") }),
                new SettingChoice("Depth-based, local contrast", new[] { S("Sharpness", "Shader", "lcda") })
            }),
        new("xessmodel", "XeSS model", "OptiScaler's own ini notes this currently doesn't seem to do anything.",
            "advanced", new[] { ("XeSS", "NetworkModel") },
            (_, _, _) => new[] { ("Default", "auto"), ("KPSS", "0"), ("Splat", "1"), ("Model 3", "2"), ("Model 4", "3"), ("Model 5", "4"), ("Model 6", "5") }
                .Select(m => new SettingChoice(m.Item1, new[] { S("XeSS", "NetworkModel", m.Item2) })).ToList()),
        new("spoof", "Report the card as NVIDIA", "Lets games show DLSS on AMD and Intel cards. Turn off if the game crashes or looks wrong.",
            "problems", new[] { ("Spoofing", "Dxgi") },
            (_, _, gpu) => new[]
            {
                new SettingChoice(gpu?.Vendor == GpuVendor.Nvidia ? "Default (off on NVIDIA)" : "Default (on for AMD and Intel)", new[] { S("Spoofing", "Dxgi", "auto") }),
                new SettingChoice("On", new[] { S("Spoofing", "Dxgi", "true") }),
                new SettingChoice("Off", new[] { S("Spoofing", "Dxgi", "false") })
            }),
        new("spoofvulkan", "Report the card as NVIDIA (Vulkan)", "The same for Vulkan games. OptiScaler leaves it off unless you turn it on.",
            "problems", new[] { ("Spoofing", "Vulkan") },
            (_, _, _) => new[]
            {
                new SettingChoice("Default (off)", new[] { S("Spoofing", "Vulkan", "auto") }),
                new SettingChoice("On", new[] { S("Spoofing", "Vulkan", "true") })
            }),
        Input("inputdlss", "Take over the game's DLSS", "EnableDlssInputs"),
        Input("inputxess", "Take over the game's XeSS", "EnableXeSSInputs"),
        Input("inputfsr2", "Take over the game's FSR 2", "EnableFsr2Inputs"),
        Input("inputfsr3", "Take over the game's FSR 3", "EnableFsr3Inputs"),
        Input("inputffx", "Take over the game's FSR 3.1 / FidelityFX", "EnableFfxInputs"),
    };

    private static OptiScalerSetting Input(string id, string label, string key) =>
        new(id, label, "Which of the game's own upscalers OptiScaler replaces. Turn one off if picking it in the game causes problems.",
            "problems", new[] { ("Inputs", key) },
            (_, _, _) => new[]
            {
                new SettingChoice("Default (on)", new[] { S("Inputs", key, "auto") }),
                new SettingChoice("Off", new[] { S("Inputs", key, "false") })
            });

    private static bool Same(string a, string b) =>
        double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
        && double.TryParse(b, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y) ? Math.Abs(x - y) < 0.001
        : string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The settings this game's installed OptiScaler.ini has every key of (only what that version supports).</summary>
    public static List<OptiScalerSetting> Offered(IniFile ini, GpuInfo? gpu) =>
        All.Where(s => s.Keys.All(k => ini.Get(k.Section, k.Key) is not null) && (s.ForCard?.Invoke(gpu) ?? true)).ToList();

    /// <summary>The choice the ini is set to now, or null ("as set by hand").</summary>
    public static int? Current(OptiScalerSetting setting, IReadOnlyList<SettingChoice> choices, IniFile ini)
    {
        // Exact first ("false" is Off, not Default), then "auto" and "false" alike (the game's quality mode, sharpening off).
        for (var i = 0; i < choices.Count; i++)
            if (choices[i].Values.All(v => Exact(ini.Get(v.Section, v.Key), v.Value))) return i;
        for (var i = 0; i < choices.Count; i++)
            if (choices[i].Values.All(v => Matches(ini.Get(v.Section, v.Key), v.Value))) return i;
        return null;
    }

    private static bool Exact(string? have, string? want) => Same((have ?? "auto").Trim(), (want ?? "auto").Trim());

    /// <summary>"false" and "auto" (when OptiScaler's default is off) count as the same; numbers compare by value.</summary>
    public static bool Matches(string? have, string? want)
    {
        have = (have ?? "auto").Trim();
        want = (want ?? "auto").Trim();
        if (Same(have, want)) return true;
        bool Off(string v) => v.Equals("auto", StringComparison.OrdinalIgnoreCase) || v.Equals("false", StringComparison.OrdinalIgnoreCase);
        return Off(have) && Off(want);
    }

    // ---------------- presets ----------------

    /// <summary>The catalog's presets for this card (the most specific match), or none.</summary>
    public static OptiScalerPresetSet? PresetsFor(UpscalerCatalog catalog, GpuInfo? gpu) =>
        catalog.OptiScalerPresets
            .Where(p => gpu is not null && p.Vendor.Equals(gpu.Vendor.ToString(), StringComparison.OrdinalIgnoreCase)
                        && (p.Generations.Count == 0 || p.Generations.Any(g => Store.StoreCatalog.GenerationIs(gpu.Generation, g))))
            .OrderByDescending(p => p.Generations.Count).FirstOrDefault()
        ?? catalog.OptiScalerPresets.FirstOrDefault(p => p.Vendor == "any");

    /// <summary>A preset's values, only the keys this ini has.</summary>
    public static List<IniSetting> PresetValues(OptiScalerPreset preset, IniFile ini) =>
        preset.Values.Where(v => ini.Get(v.Section, v.Key) is not null).Select(v => new IniSetting(v.Section, v.Key, v.Value)).ToList();

    /// <summary>The preset the ini matches ("Best quality", "Balanced", "Most FPS"), or "Custom".</summary>
    public static string CurrentPreset(OptiScalerPresetSet? set, IniFile ini)
    {
        if (set is null) return "Custom";
        foreach (var preset in set.Presets)
        {
            var values = PresetValues(preset, ini);
            if (values.Count > 0 && values.All(v => Matches(ini.Get(v.Section, v.Key), v.Value))) return preset.Name;
        }
        return "Custom";
    }

    // ---------------- the raw editor ----------------

    /// <summary>
    /// What a raw edit of OptiScaler.ini changes, as key values (comments and layout stay as they are): every key whose value
    /// differs, and keys removed (back to "auto"). Keys the original doesn't have are refused, so only real settings are written.
    /// </summary>
    public static (List<IniSetting> Changes, List<string> Refused) Diff(string before, string after)
    {
        var a = ParseValues(before);
        var b = ParseValues(after);
        var changes = new List<IniSetting>();
        var refused = new List<string>();
        foreach (var (key, value) in b)
        {
            if (!a.TryGetValue(key, out var old)) { refused.Add(key.Replace("|", "] ").Insert(0, "[")); continue; }
            if (!string.Equals(old, value, StringComparison.Ordinal)) changes.Add(Split(key, value));
        }
        foreach (var key in a.Keys.Where(k => !b.ContainsKey(k))) changes.Add(Split(key, "auto"));
        return (changes, refused);
        static IniSetting Split(string key, string value) { var p = key.Split('|', 2); return new IniSetting(p[0], p[1], value); }
    }

    private static Dictionary<string, string> ParseValues(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var section = "";
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1].Trim(); continue; }
            var eq = line.IndexOf('=');
            if (eq > 0) values[section + "|" + line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return values;
    }

    /// <summary>The control panel's values in words, for Measure ("Render resolution" → "67% (Quality)").</summary>
    public static Dictionary<string, string> Describe(IniFile ini, IniComments comments, GpuInfo? gpu, OptiScalerPresetSet? presets)
    {
        var result = new Dictionary<string, string>();
        result["Preset"] = CurrentPreset(presets, ini);
        foreach (var setting in Offered(ini, gpu).Where(s => s.Group == "main"))
        {
            var choices = setting.Choices(ini, comments, gpu);
            result[setting.Label] = Current(setting, choices, ini) is { } i ? choices[i].Label : "Set by hand";
        }
        return result;
    }
}
