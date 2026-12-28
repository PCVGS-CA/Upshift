using Upshift.Core.Install;
using Upshift.Core.Models;

namespace Upshift.Core.Store;

public static class MfgUnlocker
{
    public const string PluginId = "mfg-plugin";

    public static bool OfferPlugin(GameInfo game, Hardware.GpuInfo? gpu) =>
        !game.HasAntiCheat && game.Is64Bit != false && OptiScalerOptions.IsNvidiaRtx(gpu);

    public static bool Pinned(string id) => id is "mfg-unlocker" or "mfg-plugin";

    public static void CheckFile(string path)
    {
        if (OptiScalerInstaller.Sha256(path) != "ae31d1d40ad47c017e7a61c94b40ee828475ebc544bf4a84711c70b7fa46db7c")
            throw new IOException("Mod checksum mismatch. Delete the cached download and try again.");
    }

    private static string Relative(string id) => id switch
    {
        "mfg-unlocker" => "version.dll",
        "mfg-plugin" => @"OptiScaler\plugins\MFGUnlocker.asi",
        _ => throw new InvalidOperationException("Unknown game mod.")
    };

    public static string? Problem(StoreEntry entry, string target, InstallManifest? manifest)
    {
        try { return CheckTarget(entry, target, manifest); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }

    private static string? CheckTarget(StoreEntry entry, string target, InstallManifest? manifest)
    {
        CheckFolders(Path.GetDirectoryName(Path.Combine(target, Relative(entry.Id)))!);
        if (entry.Id == "mfg-plugin" && Directory.Exists(Path.Combine(target, "OptiScaler", "plugins"))
            && Directory.EnumerateFiles(Path.Combine(target, "OptiScaler", "plugins"), "*.asi").Any()
            && File.Exists(Path.Combine(target, "OptiScaler.ini"))
            && !string.Equals(IniFile.Load(Path.Combine(target, "OptiScaler.ini")).Get("Plugins", "LoadAsiPlugins"), "true", StringComparison.OrdinalIgnoreCase))
            return "Review existing ASI plugins and enable ASI loading first.";
        if (File.Exists(Path.Combine(target, Relative(entry.Id)))) return $"{Relative(entry.Id)} already exists. It won't be overwritten.";
        if (File.Exists(Path.Combine(target, "MFGUnlocker.dll")) || File.Exists(Path.Combine(target, Relative("mfg-plugin"))))
            return "Remove the existing MFG Unlocker first.";
        if (entry.Id == "mfg-unlocker")
            return manifest is { Removed: false } || File.Exists(Path.Combine(target, "OptiScaler.ini"))
                ? "With OptiScaler, use the MFG Unlocker plugin instead." : null;

        if (manifest is not { Removed: false, Version: { } tag } || !tag.StartsWith("nightly-", StringComparison.Ordinal)
            || !int.TryParse(tag.AsSpan(8), out var date) || date < 20261122 || !File.Exists(Path.Combine(target, "OptiScaler.ini")))
            return "Requires OptiScaler 10 nightly-20261122 or newer installed by Upshift.";
        if (!string.Equals(OptiScalerInstaller.OptiScalerFolder(target), Path.Combine(target, "OptiScaler"), StringComparison.OrdinalIgnoreCase))
            return "Requires the default OptiScaler 10 folder.";
        if (OptiScalerInstaller.ReadStoreRecord(target).Entries.Any(e => e.EntryId == "mfg-unlocker"))
            return "Remove standalone MFG Unlocker before installing the plugin.";
        return null;
    }

    private static void CheckFolders(string parent)
    {
        for (var d = new DirectoryInfo(parent); d != null; d = d.Parent)
            if (d.Exists && d.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Cannot install through a linked folder.");
    }
}
