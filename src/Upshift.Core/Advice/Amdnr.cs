using Upshift.Core.Catalog;
using Upshift.Core.Hardware;
using Upshift.Core.Models;

namespace Upshift.Core.Advice;

/// <summary>
/// AMDNR as the upscaling route on the Radeon cards it supports (catalog.v2.json "amdnr", so the list can change without an
/// app update). On those cards Upshift suggests AMDNR Launcher and keeps its own OptiScaler install, DLSS 5 build and AMD-NR
/// out of sight unless the user turns "Use OptiScaler on my Radeon instead of AMDNR" on. Other cards, integrated graphics
/// and older Radeon cards keep Upshift's OptiScaler path as it was.
/// </summary>
public static class Amdnr
{
    public const string Reason = "AMDNR gives Radeon cards DLSS 5 neural rendering and the DLSS features in DX12 games.";
    public const string Wording = "Best on NVIDIA and Intel. On Radeon, it works alongside AMDNR.";

    /// <summary>This card is on AMDNR's list (a desktop card of a listed generation).</summary>
    public static bool Supported(GpuInfo? gpu, AmdnrRoute? route) =>
        gpu is { IsIntegrated: false } && route is not null
        && route.Gpus.Any(g => g.Vendor.Equals(gpu.Vendor.ToString(), StringComparison.OrdinalIgnoreCase)
                               && g.Generations.Contains(gpu.Generation, StringComparer.OrdinalIgnoreCase));

    /// <summary>AMDNR is the route: a supported card, and the user hasn't asked for Upshift's OptiScaler instead.</summary>
    public static bool Active(GpuInfo? gpu, AmdnrRoute? route, bool useOptiScalerInstead) => !useOptiScalerInstead && Supported(gpu, route);

    /// <summary>The store entry for its launcher.</summary>
    public static string EntryId(AmdnrRoute? route) => route?.StoreEntry ?? "amdnr-launcher";
}
