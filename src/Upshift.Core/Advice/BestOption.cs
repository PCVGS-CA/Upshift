using System.Globalization;
using Upshift.Core.Catalog;
using Upshift.Core.Detection;
using Upshift.Core.Hardware;
using Upshift.Core.Install;
using Upshift.Core.Models;
using Upshift.Core.Store;

namespace Upshift.Core.Advice;

public enum OptionKind { Amdnr, GameOwn, UpdateFiles, DriverOverride, OptiScaler, HelixSr, Denoiser, GameMod, EngineUnlock, WholeScreen, DriverScaling }

/// <summary>A button on an option: what it says, and what it does (the page decides how: "update-files", "optiscaler", "store:&lt;id&gt;", "unlock:&lt;id&gt;").</summary>
public sealed record OptionAction(string Label, string Action);

/// <summary>One way to upscale a game, with a short reason and its buttons.</summary>
public sealed record GameOption(OptionKind Kind, string Title, string Reason, IReadOnlyList<OptionAction> Actions);

/// <summary>What the decision is made from (the page gathers it from detection, the catalog and the Store).</summary>
public sealed record BestOptionInput(
    GpuInfo? Gpu,
    IReadOnlyList<UpscalerRow> Rows,
    GraphicsApi Api,
    bool? Is64Bit,
    bool AntiCheat,
    bool WikiNotWorking,
    bool OptiScalerInstalled,
    IReadOnlyList<string> FileUpdateFamilies,
    bool AmdFsr4Upgrade,
    IReadOnlyList<StoreEntry> Store,
    IReadOnlyList<StoreEntry> GameMods,
    IReadOnlyList<EngineUnlock> Unlocks,
    string? SetUpBy = null,
    bool AmdnrActive = false,
    bool AmdnrInstalled = false,
    string AmdnrEntryId = "amdnr-launcher",
    IReadOnlyList<HelixMode>? HelixModes = null,
    bool HelixSetUp = false);

public sealed record BestOptionResult(GameOption Best, IReadOnlyList<GameOption> Others, bool OptiScalerCanHook, string? WhyNotOptiScaler);

/// <summary>
/// "Best option for this game", decided in this order:
/// (a) the game has an upscaler this card runs natively (DLSS on RTX, FSR 3.1 on Radeon cards AMD upgrades to FSR 4, XeSS on
/// Arc): use it, with its file updates and the driver override for the card; (b) OptiScaler, when it can hook one of the game's
/// upscalers (DLSS 2+, FSR 2+, XeSS; DirectX 11/12 or Vulkan, 64-bit, no anti-cheat, not listed as not working); (c) a
/// game-specific mod from the Store; (d) an engine unlock from the catalog; (e) a whole-screen upscaler or the driver's own
/// scaling. The rest are listed as alternatives. OptiScaler is never offered where it can't hook anything.
/// </summary>
public static class BestOption
{
    private static int Major(string? version) =>
        version is not null && int.TryParse(version.Split('.')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) ? m : -1;

    private static bool Has(BestOptionInput i, string tech, string feature) => i.Rows.Any(r => r.Tech == tech && r.Feature == feature);

    /// <summary>The game's upscalers OptiScaler can take over: DLSS 2+, FSR 2+ (FSR 1 has no inputs), XeSS.</summary>
    public static List<string> Hookable(IReadOnlyList<UpscalerRow> rows)
    {
        var list = new List<string>();
        if (rows.Any(r => r.Tech == "DLSS" && r.Feature == "Super Resolution" && (r.Version is null || Major(r.Version) is >= 2 or -1))) list.Add("DLSS");
        if (rows.Any(r => r.Tech == "FSR" && r.Feature == "Upscaling" && (r.Version is null || Major(r.Version) != 1))) list.Add("FSR");
        if (rows.Any(r => r.Tech == "XeSS" && r.Feature == "Super Resolution")) list.Add("XeSS");
        return list;
    }

    /// <summary>Why OptiScaler can't be used in this game, or null.</summary>
    public static string? WhyNotOptiScaler(BestOptionInput i)
    {
        if (i.AntiCheat) return "the game has anti-cheat";
        if (i.SetUpBy is { } other) return $"{other} set this game up; don't use it and Upshift's OptiScaler on the same game";
        if (i.Is64Bit == false) return "it's a 32-bit game";
        if ((i.Api & (GraphicsApi.D3D11 | GraphicsApi.D3D12 | GraphicsApi.Vulkan)) == 0) return "OptiScaler works with DirectX 11, DirectX 12 and Vulkan games";
        if (i.WikiNotWorking) return "the OptiScaler wiki lists this game as not working";
        if (Hookable(i.Rows).Count == 0) return "the game has no DLSS, FSR 2+ or XeSS for OptiScaler to take over";
        return null;
    }

    private static bool Rtx(GpuInfo? gpu) => gpu?.Vendor == GpuVendor.Nvidia && gpu.Generation is "Turing" or "Ampere" or "Ada Lovelace" or "Blackwell";

    private static bool Fsr31(BestOptionInput i) =>
        i.Rows.Any(r => r.Tech == "FSR" && r.Feature == "Upscaling" && (r.FileName?.StartsWith("amd_fidelityfx", StringComparison.OrdinalIgnoreCase) == true
                                                                       || (r.Version is { } v && Version.TryParse(v.Contains('.') ? v : v + ".0", out var ver) && ver >= new Version(3, 1))));

    public static BestOptionResult Decide(BestOptionInput i)
    {
        var options = new List<GameOption>();
        var gpu = i.Gpu;
        var whyNot = WhyNotOptiScaler(i);
        var hook = Hookable(i.Rows);
        // AMDNR first on the Radeon cards it supports (unless the user asked for OptiScaler, or another app set the game up).
        if (i.AmdnrActive && i.SetUpBy is null)
            options.Add(new GameOption(OptionKind.Amdnr, "AMDNR Launcher", Amdnr.Reason, new[]
            {
                i.AmdnrInstalled ? new OptionAction("Open AMDNR Launcher", "open-app:" + i.AmdnrEntryId) : new OptionAction("Get AMDNR Launcher", "store:" + i.AmdnrEntryId)
            }));
        var helixModes = i.HelixModes ?? Array.Empty<HelixMode>();

        // (a) The game's own upscaler, when this card runs it natively.
        string? native = null;
        if (Rtx(gpu) && Has(i, "DLSS", "Super Resolution")) native = "DLSS";
        else if (gpu?.Vendor == GpuVendor.Amd && Fsr31(i) && i.AmdFsr4Upgrade) native = "FSR";
        else if (gpu?.Vendor == GpuVendor.Intel && Has(i, "XeSS", "Super Resolution")) native = "XeSS";
        if (native is not null)
        {
            var actions = new List<OptionAction>();
            // Only the files of the upscaler in use help here; other families' updates are listed separately below.
            if (i.FileUpdateFamilies.Contains(native, StringComparer.OrdinalIgnoreCase)) actions.Add(new OptionAction($"Update its {native} files", "update-files"));
            foreach (var d in Overrides(i, native)) actions.Add(new OptionAction(d.Name, "store:" + d.Id));
            var reason = native switch
            {
                "DLSS" => "Your RTX card runs the game's own DLSS. Newer DLSS files and NVIDIA's override make it look better; nothing else to install.",
                "FSR" => "AMD's driver can upgrade the game's own FSR 3.1 to FSR 4 on this card. No OptiScaler needed.",
                _ => "Your Arc card runs the game's own XeSS at its best."
            };
            options.Add(new GameOption(OptionKind.GameOwn, $"Use the game's own {native}", reason, actions));
        }

        // (b) OptiScaler, where it can hook something. On an AMDNR card only when HelixSR is set up, for the games the user picks.
        if (whyNot is null && i.AmdnrActive && i.HelixSetUp && helixModes.Count > 0)
            options.Add(new GameOption(OptionKind.HelixSr, "OptiScaler with HelixSR", $"HelixSR is set up: {ModesText(helixModes)}. For the games you pick; AMDNR stays the suggestion.",
                new[] { new OptionAction(i.OptiScalerInstalled ? "Choose a HelixSR mode" : "Install OptiScaler", i.OptiScalerInstalled ? "helixsr" : "optiscaler") }));
        else if (whyNot is null && !i.AmdnrActive)
        {
            var into = gpu?.Vendor switch
            {
                GpuVendor.Nvidia when Rtx(gpu) => "DLSS",
                GpuVendor.Amd when gpu!.Generation is "RDNA 4" or "RDNA 3" => "FSR 4",
                GpuVendor.Amd => "FSR",
                GpuVendor.Intel => "XeSS",
                _ => "a better upscaler"
            };
            var reason = native is not null
                ? $"For more choices: another upscaler, frame generation, a frame cap. It takes over the game's {string.Join(", ", hook)}."
                : $"OptiScaler takes over the game's {string.Join(" / ", hook)} and runs {into} instead, which suits this card.";
            options.Add(new GameOption(OptionKind.OptiScaler, i.OptiScalerInstalled ? "OptiScaler (installed)" : "OptiScaler",
                reason, new[] { new OptionAction(i.OptiScalerInstalled ? "Open its settings" : "Install OptiScaler", "optiscaler") }));
        }
        // HelixSR, on the cards its GPU table lists (not needed on RTX): its modes with how sure HelixSR is of each.
        if (whyNot is null && !i.AmdnrActive && helixModes.Count > 0)
            options.Add(new GameOption(OptionKind.HelixSr, "HelixSR (experimental)", $"Runs NVIDIA's and AMD's networks on this card: {ModesText(helixModes)}.",
                new[] { i.HelixSetUp
                    ? new OptionAction(i.OptiScalerInstalled ? "Choose a HelixSR mode" : "Install OptiScaler", i.OptiScalerInstalled ? "helixsr" : "optiscaler")
                    : new OptionAction("Set HelixSR up", "store:helixsr") }));
        var otherUpdates = i.FileUpdateFamilies.Where(f => native is null || !f.Equals(native, StringComparison.OrdinalIgnoreCase)).ToList();
        if (otherUpdates.Count > 0 && (whyNot is not null || native is not null))
            options.Add(new GameOption(OptionKind.UpdateFiles, $"Update its {string.Join(" and ", otherUpdates)} files",
                "Newer versions of files the game ships, for when you pick them in its menu.", new[] { new OptionAction("Update them", "update-files") }));

        // Store add-ons that bring ray reconstruction to this card (OtterRR on Radeon), in games that have DLSS Ray Reconstruction.
        if (i.AntiCheat is false && Has(i, "DLSS", "Ray Reconstruction"))
            foreach (var denoiser in i.Store.Where(e => e.Provides?.Contains("denoiser") == true && StoreCatalog.FitsGpu(e, i.Gpu) && StoreCatalog.FitsApi(e, i.Api)))
                options.Add(new GameOption(OptionKind.Denoiser, denoiser.Name, denoiser.Description, new[] { new OptionAction("Open in the Store", "store:" + denoiser.Id) }));

        // (c) Mods made for this game, (d) engine unlocks.
        foreach (var mod in i.GameMods)
            options.Add(new GameOption(OptionKind.GameMod, mod.Name, mod.Description, new[] { new OptionAction(mod.Installable ? "Add to this game" : "Open in the Store", "store:" + mod.Id) }));
        foreach (var unlock in i.Unlocks)
            options.Add(new GameOption(OptionKind.EngineUnlock, unlock.Name, unlock.What, new[] { new OptionAction("Turn it on", "unlock:" + unlock.Id) }));

        // (e) Whole-screen upscalers and the driver's own scaling: always possible, never the first choice when something above is.
        foreach (var app in Role(i, "whole-screen"))
            options.Add(new GameOption(OptionKind.WholeScreen, app.Name, app.Description, new[] { new OptionAction("Open in the Store", "store:" + app.Id) }));
        foreach (var drv in Role(i, "driver-scaling"))
            options.Add(new GameOption(OptionKind.DriverScaling, drv.Name, drv.Description, new[] { new OptionAction("Open in the Store", "store:" + drv.Id) }));

        if (options.Count == 0)
            options.Add(new GameOption(OptionKind.WholeScreen, "Nothing to add", "No upscaler Upshift knows of fits this game and card.", Array.Empty<OptionAction>()));
        // Native first, then OptiScaler, then the rest in the order above.
        var best = options[0];
        return new BestOptionResult(best, options.Skip(1).ToList(), whyNot is null, whyNot);
    }

    private static string ModesText(IReadOnlyList<HelixMode> modes) => string.Join(", ", modes.Select(m => $"{m.Label} ({m.Level.ToLowerInvariant()})"));

    /// <summary>The driver overrides for this card and the game's upscaler (Store entries with role "driver-override").</summary>
    private static IEnumerable<StoreEntry> Overrides(BestOptionInput i, string native) =>
        Role(i, "driver-override").Where(e => e.Driver?.Vendor is not { } v || v.Equals(i.Gpu?.Vendor.ToString(), StringComparison.OrdinalIgnoreCase))
            .Where(e => e.Id != "intel-xess3-fg-override" || Has(i, "XeSS", "Frame Generation"));

    private static IEnumerable<StoreEntry> Role(BestOptionInput i, string role) =>
        i.Store.Where(e => e.Role == role && StoreCatalog.FitsGpu(e, i.Gpu));
}
