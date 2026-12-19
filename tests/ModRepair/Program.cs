using System.Text.Json;
using Upshift.Core.Catalog;
using Upshift.Core.Install;
using Upshift.Core.Models;
using Upshift.Core.Store;
using static Upshift.Core.Install.OptiScalerInstaller;

static void Check(bool ok, string why)
{
    if (!ok) throw new Exception(why);
}

var store = StoreCatalog.LoadBuiltIn();
Check(store.Find("reframework") != null, string.Join(", ", store.Rejected));
var catalog = CatalogLoader.LoadBuiltIn().ReEngine;
var root = Directory.CreateTempSubdirectory("UpshiftMods");
try
{
    var dir = root.CreateSubdirectory("game").FullName;
    var source = root.CreateSubdirectory("cache").FullName;
    var game = new GameInfo { TargetDir = dir, ExePath = Path.Combine(dir, "re4.exe"), Name = "Resident Evil 4" };
    File.WriteAllText(game.ExePath, "");
    File.WriteAllText(Path.Combine(dir, "re_chunk_000.pak"), "");
    var manifest = new InstallManifest { Version = "nightly-20261122", ComponentId = "optiscaler-nightly" };
    var state = Directory.CreateDirectory(Path.Combine(dir, StateFolder)).FullName;
    var record = Path.Combine(state, ManifestName);
    var ini = Path.Combine(dir, "OptiScaler.ini");
    var proxy = Path.Combine(dir, "dxgi.dll");
    var original = Path.Combine(source, "OptiScaler.dll");
    File.WriteAllText(original, "test");
    manifest.ProxyName = "dxgi.dll";
    manifest.Added.Add(new ManifestFile { Path = manifest.ProxyName, Sha256 = Sha256(original) });
    ModRepair.RestoreProxy(original, dir, manifest);
    Check(File.ReadAllText(proxy) == "test" && ModRepair.MissingProxy(manifest, dir) == null, "OptiScaler proxy");
    File.Delete(proxy);
    manifest.ProxyName = @"..\dxgi.dll";
    Check(ModRepair.MissingProxy(manifest, dir) == null, "Proxy traversal");
    manifest.ProxyName = "dxgi.dll";
    File.WriteAllText(record, JsonSerializer.Serialize(manifest));
    File.WriteAllText(ini, "[FrameGen]\nFGOutput=auto\n");
    Directory.CreateDirectory(Path.Combine(dir, "OptiScaler"));
    var re = ModRepair.Missing(game, store, catalog).Single();
    Check(re.Entry.Id == "reframework" && re.RestorePath == null, "Expected REFramework");
    game.AntiCheat.Add("test");
    Check(!ModRepair.Missing(game, store, catalog).Any(), "Anti-cheat");
    game.AntiCheat.Clear();
    var dll = Path.Combine(dir, "dinput8.dll");
    File.WriteAllText(dll, "other mod");
    Check(!ModRepair.Missing(game, store, catalog).Any(), "Existing DLL");
    File.Delete(dll);
    File.WriteAllText(Path.Combine(source, "dinput8.dll"), "bad");
    try { ModRepair.Restore(re.Entry, source, dir, dll); throw new Exception("Accepted invalid DLL"); }
    catch (IOException) { Check(!File.Exists(dll), "Bad DLL written"); }

    if (args.Length > 0)
    {
        var id = "reframework";
        File.Copy(Path.Combine(args[0], "dinput8.dll"), Path.Combine(source, "dinput8.dll"), true);
        var plan = new InstallPlan { TargetDir = dir, StoreEntryId = id, StoreSources = new() { ["mod"] = source },
            StoreEntryJson = JsonSerializer.Serialize(store.Find(id), CatalogLoader.JsonOptions) };
        var log = new InstallLog(root.FullName);
        var result = StoreAdd(plan, root.FullName, log);
        Check(result.Success, result.Message);
        var path = Path.Combine(dir, ReadStoreRecord(dir).Entries.Single().Files.Single().Path);
        ModRepair.CheckFile(id, path);
        File.Delete(path);
        var repair = ModRepair.Missing(game, store, catalog).Single(m => m.Entry.Id == id);
        ModRepair.Restore(repair.Entry, source, dir, repair.RestorePath);
        ModRepair.CheckFile(id, path);
        var removed = StoreRemove(plan, root.FullName, log);
        Check(removed.Success && !File.Exists(path), removed.Message);
    }
    Console.WriteLine("Mod repair checks passed");
}
finally { root.Delete(true); }
