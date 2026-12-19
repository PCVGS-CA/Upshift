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
Check(store.Entries.Count(e => MfgUnlocker.Pinned(e.Id)) == 2, string.Join(", ", store.Rejected));
var root = Directory.CreateTempSubdirectory("UpshiftMods");
try
{
    var dir = root.CreateSubdirectory("game").FullName;
    var source = root.CreateSubdirectory("cache").FullName;
    var game = new GameInfo { TargetDir = dir, ExePath = Path.Combine(dir, "re4.exe"), Name = "Resident Evil 4" };
    var gpu = new Upshift.Core.Hardware.GpuInfo("RTX 3080", GpuVendor.Nvidia, 0x10de, 0, null, "Ampere", false);
    Check(MfgUnlocker.OfferPlugin(game, gpu), "RTX 30");
    Check(MfgUnlocker.OfferPlugin(game, gpu with { Name = "RTX 2080", Generation = "Turing" }), "RTX 20");
    Check(!MfgUnlocker.OfferPlugin(game, gpu with { Vendor = GpuVendor.Amd }), "Radeon");
    game.Is64Bit = false;
    Check(!MfgUnlocker.OfferPlugin(game, gpu), "32 bit");
    game.Is64Bit = true;
    File.WriteAllText(game.ExePath, "");
    var manifest = new InstallManifest { Version = "nightly-20261122", ComponentId = "optiscaler-nightly" };
    var state = Directory.CreateDirectory(Path.Combine(dir, StateFolder)).FullName;
    var record = Path.Combine(state, ManifestName);
    var ini = Path.Combine(dir, "OptiScaler.ini");
    File.WriteAllText(record, JsonSerializer.Serialize(manifest));
    File.WriteAllText(ini, "[FrameGen]\nFGOutput=auto\n");
    Directory.CreateDirectory(Path.Combine(dir, "OptiScaler"));
    game.AntiCheat.Add("test");
    Check(!MfgUnlocker.OfferPlugin(game, gpu), "MFG anti-cheat");
    game.AntiCheat.Clear();
    if (args.Length > 0)
    {
        File.Copy(Path.Combine(args[0], "MFGUnlocker.dll"), Path.Combine(source, "MFGUnlocker.dll"));
        foreach (var id in new[] { "mfg-plugin", "mfg-unlocker" })
        {
            if (id == "mfg-unlocker") { File.Delete(record); File.Delete(ini); }
            var plan = new InstallPlan { TargetDir = dir, StoreEntryId = id, StoreSources = new() { ["mod"] = source },
                StoreEntryJson = JsonSerializer.Serialize(store.Find(id), CatalogLoader.JsonOptions) };
            var log = new InstallLog(root.FullName);
            var result = StoreAdd(plan, root.FullName, log);
            Check(result.Success, result.Message);
            if (id == MfgUnlocker.PluginId)
            {
                var active = IniFile.Load(ini);
                Check(active.Get("FrameGen", "FGOutput") == "DLSSG" && active.Get("FrameGen", "Enabled") == "true"
                    && active.Get("FrameGen", "FGInput") == "dlssg" && active.Get("Plugins", "LoadAsiPlugins") == "true", "Plugin settings");
            }
            var path = Path.Combine(dir, ReadStoreRecord(dir).Entries.Single().Files.Single().Path);
            MfgUnlocker.CheckFile(path);
            var removed = StoreRemove(plan, root.FullName, log);
            Check(removed.Success && !File.Exists(path), removed.Message);
            if (id == "mfg-plugin") Check(IniFile.Load(ini).Get("FrameGen", "FGOutput") == "auto", "Rollback");
            Console.WriteLine($"{id}: install and removal OK");
        }
    }
    Console.WriteLine("Game mod checks passed");
}
finally { root.Delete(true); }
