namespace Upshift.Core.Store;

/// <summary>Short card and API tags for a Store card, one line each: "NVIDIA RTX 20+ · AMD RX 5000+ · Intel Arc", "Any card".</summary>
public static class StoreTags
{
    private static readonly (string Gen, string Label)[] Nvidia = { ("Turing", "20"), ("Ampere", "30"), ("Ada Lovelace", "40"), ("Blackwell", "50") };
    private static readonly (string Gen, string Label)[] Amd = { ("RDNA 1", "5000"), ("RDNA 2", "6000"), ("RDNA 3", "7000"), ("RDNA 4", "9000") };

    public static string Gpus(StoreEntry e)
    {
        if (e.Gpus.Count == 0) return "Any card";
        return string.Join(" · ", e.Gpus.Select(g => g.Vendor switch
        {
            "nvidia" => "NVIDIA" + Range(g.Generations, Nvidia, "RTX "),
            "amd" => "AMD" + Range(g.Generations, Amd, "RX "),
            "intel" => g.Generations.Count > 0 && g.Generations.All(x => x is "Battlemage" or "Xe2 integrated") ? "Intel Arc B / Xe2" : "Intel Arc",
            _ => g.Vendor
        } + (g.Level is { Length: > 0 } level ? $" ({level})" : "")));
    }

    /// <summary>" RTX 20+" (from the oldest named to the newest there is), " RX 5000–6000", " RTX 40"; "" for every card.</summary>
    private static string Range(List<string> generations, (string Gen, string Label)[] order, string prefix)
    {
        var idx = generations.Select(g => Array.FindIndex(order, o => o.Gen.Equals(g, StringComparison.OrdinalIgnoreCase))).Where(i => i >= 0).ToList();
        if (idx.Count == 0) return "";
        int min = idx.Min(), max = idx.Max();
        if (max == order.Length - 1 && min < max) return $" {prefix}{order[min].Label}+";
        return min == max ? $" {prefix}{order[min].Label}" : $" {prefix}{order[min].Label}–{order[max].Label}";
    }

    public static string Apis(StoreEntry e) =>
        e.Apis.Count == 0 ? "Any API" : string.Join(" / ", e.Apis.Select(a => a switch { "DX12" => "DirectX 12", "DX11" => "DirectX 11", _ => a }));
}
