using Upshift.Core.Catalog;
using Upshift.Core.Detection;
using Upshift.Core.Install;
using Upshift.Core.Models;

namespace Upshift.Core.Store;

public static class ModRepair
{
    public static bool Pinned(string id) => id is "mfg-unlocker" or "mfg-plugin" or "reframework";

    private static string Hash(string id) => id switch
    {
        "reframework" => "a6b11a86c1aa655249a4df0b1099f510db0c4b178ad9c97bd3ed3382f1c173b1",
        "mfg-unlocker" or "mfg-plugin" => "ae31d1d40ad47c017e7a61c94b40ee828475ebc544bf4a84711c70b7fa46db7c",
        _ => throw new InvalidOperationException("Unknown game mod.")
    };

    public static void CheckFile(string id, string path)
    {
        if (OptiScalerInstaller.Sha256(path) != Hash(id))
            throw new IOException("Mod checksum mismatch. Delete the cached download and try again.");
    }

    private static string Relative(string id) => id switch
    {
        "reframework" => "dinput8.dll",
        "mfg-unlocker" => "version.dll",
        "mfg-plugin" => @"OptiScaler\plugins\MFGUnlocker.asi",
        _ => throw new InvalidOperationException("Unknown game mod.")
    };

    public static string? Requirement(StoreEntry entry, string target)
    {
        if (entry.Id != "reframework") return null;
        if (!ReEngineGames.IsReEngine(target, null) || entry.Games?.Any(g => g.Exe != null && File.Exists(Path.Combine(target, g.Exe))) != true)
            return "Requires a supported RE Engine game.";
        if (File.Exists(Path.Combine(target, "dinput8.dll")) || File.Exists(Path.Combine(target, "ReShade64.dll")))
            return "Check the existing dinput8.dll or ReShade64.dll first.";
        try { CheckFolders(target); }
        catch (IOException ex) { return ex.Message; }
        return null;
    }

    // Only built-in destinations and hashes are trusted, never paths supplied by a game's store record.
    public static IEnumerable<(StoreEntry Entry, string? RestorePath)> Missing(GameInfo game, StoreCatalog store, ReEngineCatalog? catalog)
    {
        if (game.HasAntiCheat || game.Is64Bit == false || game.TargetDir is not { } dir || !File.Exists(game.ExePath)
            || !string.Equals(Path.GetDirectoryName(game.ExePath), dir, StringComparison.OrdinalIgnoreCase)) yield break;
        var installed = OptiScalerInstaller.ReadStoreRecord(dir).Entries;
        var manifest = OptiScalerInstaller.ReadManifest(dir);
        foreach (var entry in store.Entries.Where(e => Pinned(e.Id)))
        {
            var id = entry.Id;
            var old = installed.FirstOrDefault(e => e.EntryId == id);
            if (old is null && (id != "reframework" || manifest is not { Removed: false }
                || !StoreGames.Matches(entry, game) || ReEngineGames.For(game, catalog) != ReFrameworkWarning.Confirmed)) continue;
            if (File.Exists(Path.Combine(dir, Relative(id))) || OptiScalerInstaller.StoreRequirementProblem(entry, dir, new StoreContext()) is not null) continue;
            if (old is null) yield return (entry, null);
            else if (old.Files is [{ Kind: StoreFileKind.Added } file] && file.Path == Relative(id) && file.Sha256 == Hash(id))
                yield return (entry, Path.Combine(dir, Relative(id)));
        }
    }

    public static ManifestFile? MissingProxy(InstallManifest manifest, string dir)
    {
        if (manifest.Removed || !OptiScalerInstaller.ProxyNames.Contains(manifest.ProxyName, StringComparer.OrdinalIgnoreCase)
            || manifest.OverrideFor(manifest.ProxyName) is not null || File.Exists(Path.Combine(dir, manifest.ProxyName))) return null;
        return manifest.Added.Concat(manifest.Replaced).FirstOrDefault(f => f.Path == manifest.ProxyName);
    }

    public static void RestoreProxy(string source, string dir, InstallManifest manifest)
    {
        if (MissingProxy(manifest, dir) is not { } file || OptiScalerInstaller.Sha256(source) != file.Sha256)
            throw new IOException("The OptiScaler DLL doesn't match the installation record.");
        CopyMissing(source, dir, Path.Combine(dir, file.Path));
    }

    public static void Restore(StoreEntry entry, string folder, string dir, string path)
    {
        if (path != Path.Combine(dir, Relative(entry.Id)))
            throw new IOException("Check the game folder and close the game before repairing.");
        var source = Path.Combine(folder, entry.Id == "reframework" ? "dinput8.dll" : "MFGUnlocker.dll");
        CheckFile(entry.Id, source);
        CopyMissing(source, dir, path);
    }

    private static void CopyMissing(string source, string dir, string path)
    {
        if (OptiScalerInstaller.RunningFrom(dir).Count > 0) throw new IOException("Close the game before repairing.");
        var parent = Path.GetDirectoryName(path)!;
        CheckFolders(parent);
        Directory.CreateDirectory(parent);
        File.Copy(source, path, overwrite: false);
    }

    private static void CheckFolders(string parent)
    {
        for (var d = new DirectoryInfo(parent); d != null; d = d.Parent)
            if (d.Exists && d.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Cannot install through a linked folder.");
    }
}
