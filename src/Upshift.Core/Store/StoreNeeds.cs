using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Upshift.Core.Hardware;
using Upshift.Core.Models;

namespace Upshift.Core.Store;

/// <summary>
/// One of an entry's "needs" (store.json): "kind:value", optionally only for some cards ("…@gpu:amd/RDNA 2"). Kinds:
/// store:&lt;entry id&gt; (got first), runtime:&lt;id&gt; (the fixed list in <see cref="Runtimes"/>, installed after one confirmation),
/// driver:&lt;vendor&gt;&gt;=&lt;version&gt; (checked), sdk:&lt;id&gt; (checked, never installed: <see cref="Sdks"/>), user-file:&lt;name&gt; (the
/// recipe's own "choose your file" step), game:&lt;requirement&gt; (dlss-fg, dx12, dx11, vulkan, "dx12|vulkan", or step:&lt;text&gt;),
/// os:&lt;minimum Windows build&gt;, gpu:&lt;vendor&gt;[/&lt;generation&gt;|…].
/// </summary>
public sealed record StoreNeed(string Kind, string Value, string? GpuCondition, string Raw)
{
    public static readonly string[] Kinds = { "store", "runtime", "driver", "sdk", "user-file", "game", "os", "gpu" };

    public static StoreNeed? Parse(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string? condition = null;
        var text = raw.Trim();
        var at = text.LastIndexOf("@gpu:", StringComparison.Ordinal);
        if (at > 0) { condition = text[(at + 5)..]; text = text[..at]; }
        var colon = text.IndexOf(':');
        if (colon <= 0) return null;
        var kind = text[..colon];
        var value = text[(colon + 1)..];
        return Kinds.Contains(kind) && value.Length > 0 ? new StoreNeed(kind, value, condition, raw) : null;
    }

    /// <summary>Whether the need applies on this card (its @gpu condition, and a driver need only for its own vendor).</summary>
    public bool AppliesTo(GpuInfo? gpu)
    {
        if (GpuCondition is { } c && !StoreNeeds.GpuMatches(c, gpu)) return false;
        if (Kind == "driver" && StoreNeeds.ParseDriver(Value) is { } d && !string.Equals(gpu?.Vendor.ToString(), d.Vendor, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>Done by Upshift on "Get everything" (store items and runtimes), as opposed to steps left for the user.</summary>
    public bool Automatic => Kind is "store" or "runtime";
}

public static class StoreNeeds
{
    public static List<StoreNeed> For(StoreEntry e) => (e.Needs ?? new()).Select(StoreNeed.Parse).OfType<StoreNeed>().ToList();

    /// <summary>Everything wrong with an entry's needs (store ids are checked against the whole store when it loads).</summary>
    public static IEnumerable<string> Problems(StoreEntry e)
    {
        foreach (var raw in e.Needs ?? new())
        {
            if (StoreNeed.Parse(raw) is not { } need) { yield return $"need \"{raw}\" isn't kind:value with a known kind"; continue; }
            if (need.GpuCondition is { } c && !ValidGpu(c)) yield return $"need \"{raw}\": unknown card condition";
            switch (need.Kind)
            {
                case "store":
                    if (!Regex.IsMatch(need.Value, "^[a-z0-9][a-z0-9-]{1,40}$") || need.Value == e.Id) yield return $"need \"{raw}\": not another entry's id";
                    break;
                case "runtime":
                    if (Runtimes.Find(need.Value) is null) yield return $"need \"{raw}\": only {string.Join(", ", Runtimes.Ids)} are installed by Upshift";
                    break;
                case "sdk":
                    if (Sdks.Find(need.Value) is null) yield return $"need \"{raw}\": unknown SDK (known: {string.Join(", ", Sdks.Known)})";
                    break;
                case "driver":
                    if (ParseDriver(need.Value) is null) yield return $"need \"{raw}\": write driver:nvidia>=617.42, driver:amd>=26.9.1 or driver:intel>=32.0.101.8000";
                    break;
                case "user-file":
                    if (e.Type == StoreTypes.Recipe && !(e.Recipe ?? new()).Any(s => s.Type == "user-file" && string.Equals(s.FileName, need.Value, StringComparison.OrdinalIgnoreCase)))
                        yield return $"need \"{raw}\": the recipe has no user-file step for it";
                    break;
                case "game":
                    if (GameNeed(need.Value) is null) yield return $"need \"{raw}\": write game:dlss-fg, no-optiscaler, dx12, dx11, vulkan, dx12|vulkan or step:<text>";
                    break;
                case "os":
                    if (!int.TryParse(need.Value, out var build) || build < 10240) yield return $"need \"{raw}\": a Windows build number (19041 = Windows 10 2004)";
                    break;
                case "gpu":
                    if (!ValidGpu(need.Value)) yield return $"need \"{raw}\": write gpu:amd, gpu:nvidia|amd or gpu:amd/RDNA 4|RDNA 3";
                    break;
            }
        }
    }

    // ---------------- cards, drivers, Windows ----------------

    private static bool ValidGpu(string value) => Regex.IsMatch(value, @"^(nvidia|amd|intel)(\|(nvidia|amd|intel))*(/[A-Za-z0-9 .]+(\|[A-Za-z0-9 .]+)*)?$");

    /// <summary>"amd", "nvidia|amd", "amd/RDNA 4|RDNA 3".</summary>
    public static bool GpuMatches(string value, GpuInfo? gpu)
    {
        if (gpu is null) return false;
        var parts = value.Split('/', 2);
        if (!parts[0].Split('|').Any(v => v.Equals(gpu.Vendor.ToString(), StringComparison.OrdinalIgnoreCase))) return false;
        return parts.Length == 1 || parts[1].Split('|').Any(g => StoreCatalog.GenerationIs(gpu.Generation, g));
    }

    public static (string Vendor, string Version)? ParseDriver(string value) =>
        Regex.Match(value, @"^(nvidia|amd|intel)>=([0-9][0-9.]*)$") is { Success: true } m ? (m.Groups[1].Value, m.Groups[2].Value) : null;

    /// <summary>Whether the installed driver (its published version: NVIDIA 617.42, AMD Adrenalin 26.10.1, Intel 32.0.101.x) is new enough.</summary>
    public static bool? DriverMet(string value, string? installed) =>
        ParseDriver(value) is { } d && installed is not null && DriverDetails.CompareVersions(installed, d.Version) is { } cmp ? cmp >= 0 : null;

    public static bool OsMet(string value, int build) => int.TryParse(value, out var min) && build >= min;

    // ---------------- game requirements ----------------

    /// <summary>What a game: need means: a check on the game (dlss-fg, APIs) or a step for the user (step:text).</summary>
    public sealed record GameRequirement(string? Api, bool DlssFg, string? Step, string Text, bool NoOptiScaler = false);

    public static GameRequirement? GameNeed(string value)
    {
        if (value.StartsWith("step:")) return value.Length > 5 ? new GameRequirement(null, false, value[5..], value[5..]) : null;
        if (value == "dlss-fg") return new GameRequirement(null, true, "Turn on DLSS frame generation in the game's menu.", "Game has DLSS frame generation");
        if (value == "no-optiscaler") return new GameRequirement(null, false, null, "No OptiScaler in the game (both load as dxgi.dll)", NoOptiScaler: true);
        if (Regex.IsMatch(value, "^(dx12|dx11|vulkan)(\\|(dx12|dx11|vulkan))*$"))
            return new GameRequirement(value, false, null, string.Join(" or ", value.Split('|').Select(a => a switch { "dx12" => "DirectX 12", "dx11" => "DirectX 11", _ => "Vulkan" })) + " game");
        return null;
    }

    public static bool ApiMet(string api, GraphicsApi game) => api.Split('|').Any(a => a switch
    {
        "dx12" => game.HasFlag(GraphicsApi.D3D12),
        "dx11" => game.HasFlag(GraphicsApi.D3D11),
        "vulkan" => game.HasFlag(GraphicsApi.Vulkan),
        _ => false
    });
}

/// <summary>
/// The only things Upshift installs for all of Windows: official runtimes from a fixed list, downloaded from the vendor's own
/// address, checked (Authenticode signature, and the published hash where there is one), installed after one confirmation.
/// Nothing that isn't on this list is ever installed outside a game folder or Upshift's own folder.
/// </summary>
public static class Runtimes
{
    public sealed record Runtime(string Id, string Name, string Vendor, string Signer, bool SystemWide, bool Shared, string Size, string Page);

    public static readonly string[] Ids = { "vcredist-x64", "dotnet-desktop-<version>", "reshade-addon" };

    public static Runtime? Find(string id)
    {
        if (id == "vcredist-x64")
            return new Runtime(id, "Microsoft Visual C++ Redistributable (x64)", "Microsoft", "Microsoft Corporation", true, true, "about 25 MB",
                "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist");
        if (Regex.Match(id, @"^dotnet-desktop-(\d{1,2})$") is { Success: true } m && int.Parse(m.Groups[1].Value) >= 6)
            return new Runtime(id, $".NET {m.Groups[1].Value} Desktop Runtime (x64)", "Microsoft", "Microsoft Corporation", true, true, "about 60 MB",
                $"https://dotnet.microsoft.com/download/dotnet/{m.Groups[1].Value}.0");
        if (id == "reshade-addon")
            return new Runtime(id, "ReShade with add-on support", "reshade.me", "", false, false, "about 5 MB", "https://reshade.me/");
        return null;
    }

    public const string VcRedistUrl = "https://aka.ms/vs/17/release/vc_redist.x64.exe";

    /// <summary>Whether the runtime is on this PC (the game folder for ReShade).</summary>
    public static bool Installed(string id, string? gameFolder = null)
    {
        try
        {
            if (id == "vcredist-x64")
            {
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view).OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64");
                    if (key?.GetValue("Installed") is int i && i == 1) return true;
                }
                return false;
            }
            if (Regex.Match(id, @"^dotnet-desktop-(\d{1,2})$") is { Success: true } m)
            {
                var shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared", "Microsoft.WindowsDesktop.App");
                return Directory.Exists(shared) && Directory.EnumerateDirectories(shared, m.Groups[1].Value + ".*").Any();
            }
            if (id == "reshade-addon" && gameFolder is not null)
                return new[] { "dxgi.dll", "d3d12.dll", "d3d11.dll", "ReShade64.dll", "opengl32.dll" }.Any(n =>
                    File.Exists(Path.Combine(gameFolder, n)) && (System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(gameFolder, n)).ProductName ?? "")
                        .Contains("ReShade", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return false;
    }

    /// <summary>
    /// Where Microsoft publishes the .NET Desktop Runtime installer for a major version, with its SHA-512: the release metadata
    /// (dotnet/core), newest release. Null when it can't be read.
    /// </summary>
    public static async Task<(string Url, string Sha512)?> DotNetDesktopAsync(int major, HttpClient http, CancellationToken ct)
    {
        var meta = $"https://builds.dotnet.microsoft.com/dotnet/release-metadata/{major}.0/releases.json";
        using var doc = JsonDocument.Parse(await http.GetStringAsync(meta, ct));
        var latest = doc.RootElement.GetProperty("latest-release").GetString();
        foreach (var release in doc.RootElement.GetProperty("releases").EnumerateArray())
        {
            if (release.GetProperty("release-version").GetString() != latest) continue;
            if (!release.TryGetProperty("windowsdesktop", out var desktop)) return null;
            foreach (var file in desktop.GetProperty("files").EnumerateArray())
                if (file.GetProperty("name").GetString() == "windowsdesktop-runtime-win-x64.exe"
                    && file.GetProperty("url").GetString() is { } url && file.GetProperty("hash").GetString() is { } hash
                    && OfficialMicrosoftUrl(url))
                    return (url, hash);
        }
        return null;
    }

    /// <summary>Downloads come only from Microsoft's own hosts.</summary>
    public static bool OfficialMicrosoftUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase) || u.Host.Equals("aka.ms", StringComparison.OrdinalIgnoreCase)
            || u.Host.EndsWith(".dot.net", StringComparison.OrdinalIgnoreCase));

    /// <summary>Why a downloaded installer isn't accepted (signature, and the published SHA-512 when there is one), or null.</summary>
    public static string? CheckInstaller(Runtime runtime, string path, string? sha512)
    {
        if (!File.Exists(path)) return "The download is missing.";
        if (sha512 is not null)
        {
            using var stream = File.OpenRead(path);
            var actual = Convert.ToHexString(System.Security.Cryptography.SHA512.HashData(stream));
            if (!actual.Equals(sha512, StringComparison.OrdinalIgnoreCase)) return $"{runtime.Name} doesn't match Microsoft's published hash.";
        }
        if (runtime.Signer.Length > 0 && Install.SignatureCheck.Problem(path, new[] { runtime.Signer }) is { } why) return $"{runtime.Name} isn't signed by {runtime.Vendor}: {why}";
        return null;
    }

    /// <summary>Exit codes the Microsoft installers use for "done": 0, 3010 (restart needed), 1638 (a newer one is installed).</summary>
    public static bool InstallerSucceeded(int exitCode) => exitCode is 0 or 3010 or 1638;
}

/// <summary>SDKs an entry may need. Never installed by Upshift: checked, and linked to the vendor's page.</summary>
public static class Sdks
{
    public sealed record Sdk(string Id, string Name, string Page);
    public static readonly string[] Known = { "amd-hip-<version>" };

    public static Sdk? Find(string id) =>
        Regex.Match(id, @"^amd-hip-(\d+\.\d+)$") is { Success: true } m
            ? new Sdk(id, $"AMD HIP SDK {m.Groups[1].Value}", "https://www.amd.com/en/developer/resources/rocm-hub/hip-sdk.html")
            : null;

    /// <summary>Whether the SDK is installed: HIP_PATH, or a ROCm folder of that version (or newer in the same major).</summary>
    public static bool Installed(string id)
    {
        if (Regex.Match(id, @"^amd-hip-(\d+)\.(\d+)$") is not { Success: true } m) return false;
        var wanted = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
        try
        {
            var roots = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AMD", "ROCm") };
            foreach (var name in new[] { "HIP_PATH", "HIP_PATH_" + m.Groups[1].Value + m.Groups[2].Value })
                if (Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine) is { Length: > 0 } p) roots.Add(Path.GetDirectoryName(p.TrimEnd('\\')) ?? p);
            foreach (var root in roots.Where(Directory.Exists))
                foreach (var dir in Directory.EnumerateDirectories(root))
                    if (Version.TryParse(Path.GetFileName(dir), out var v) && v.Major == wanted.Major && v >= wanted) return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return false;
    }
}
