using System.Diagnostics;
using System.Text.Json;
using Upshift.Core.Install;

namespace Upshift.Core.Store;

/// <summary>An app from the Store kept in Upshift's folder: which release, and the program "Open" starts.</summary>
public sealed class StoreAppRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public DateTimeOffset? Released { get; set; }
    /// <summary>Relative to the app's folder.</summary>
    public string Run { get; set; } = "";
    public DateTime AddedUtc { get; set; }
}

/// <summary>
/// "app" entries: a standalone tool downloaded from the author's GitHub release (checked against GitHub's SHA-256 by the
/// component store) and kept in data\apps\&lt;id&gt;, nowhere else. Nothing is installed system-wide and the project's own
/// installer is never run: "Open" starts the program named in store.json, unelevated. Remove deletes the folder.
/// </summary>
public static class StoreApps
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string Root(string dataDir) => Path.Combine(dataDir, "apps");
    public static string Folder(string dataDir, string id) => Path.Combine(Root(dataDir), id);
    private static string RecordPath(string dataDir, string id) => Path.Combine(Root(dataDir), id + ".json");

    public static StoreAppRecord? Installed(string dataDir, string id)
    {
        try
        {
            var path = RecordPath(dataDir, id);
            if (!File.Exists(path)) return null;
            var record = JsonSerializer.Deserialize<StoreAppRecord>(File.ReadAllText(path), Json);
            return record is not null && File.Exists(ExePath(dataDir, record)) ? record : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public static string ExePath(string dataDir, StoreAppRecord record) => Path.Combine(Folder(dataDir, record.Id), record.Run);

    /// <summary>A program from the app's folder that's running now (so it isn't replaced or removed underneath).</summary>
    public static string? Running(string dataDir, string id) =>
        Directory.Exists(Folder(dataDir, id)) ? OptiScalerInstaller.RunningFrom(Folder(dataDir, id)).FirstOrDefault() : null;

    /// <summary>
    /// Puts the downloaded release (an unpacked folder, or one .exe) into data\apps\&lt;id&gt;: copied to a new folder first, then
    /// swapped in, so a failure leaves the old version as it was. Returns null, or why it wasn't done.
    /// </summary>
    public static string? Install(string dataDir, StoreEntry entry, string sourceFolder, string version, DateTimeOffset? released)
    {
        if (entry.Type != StoreTypes.App || entry.App?.Run is not { } run || StoreCatalog.Problems(entry).FirstOrDefault() is { } bad)
            return $"{entry.Name} can't be kept as an app here.";
        if (Running(dataDir, entry.Id) is { } running) return $"Close {running} first.";
        var folder = Folder(dataDir, entry.Id);
        var staging = folder + ".new";
        var old = folder + ".old";
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);
            foreach (var file in Directory.EnumerateFiles(sourceFolder, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith(".upshift-") || name.StartsWith(".pcvgs-")) continue;   // the component store's own marker
                var to = Path.Combine(staging, Path.GetRelativePath(sourceFolder, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            // A release zip with one top folder ("Magpie-v0.13.0\…") is used from inside it, so "run" is relative to the app.
            if (!File.Exists(Path.Combine(staging, run)) && Directory.GetFiles(staging).Length == 0 && Directory.GetDirectories(staging) is { Length: 1 } single
                && File.Exists(Path.Combine(single[0], run)))
            {
                var inner = staging + ".inner";
                Directory.Move(single[0], inner);
                Directory.Delete(staging, true);
                Directory.Move(inner, staging);
            }
            if (!File.Exists(Path.Combine(staging, run)))
            {
                Directory.Delete(staging, true);
                return $"{run} isn't in {entry.Name}'s download.";
            }
            if (Directory.Exists(old)) Directory.Delete(old, true);
            if (Directory.Exists(folder)) Directory.Move(folder, old);
            Directory.Move(staging, folder);
            if (Directory.Exists(old)) Directory.Delete(old, true);
            var record = new StoreAppRecord { Id = entry.Id, Name = entry.Name, Version = version, Released = released, Run = run, AddedUtc = DateTime.UtcNow };
            File.WriteAllText(RecordPath(dataDir, entry.Id), JsonSerializer.Serialize(record, Json));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                if (!Directory.Exists(folder) && Directory.Exists(old)) Directory.Move(old, folder);
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return ex.Message;
        }
    }

    /// <summary>Deletes the app's folder and record. Returns null, or why it wasn't done.</summary>
    public static string? Remove(string dataDir, string id)
    {
        if (Running(dataDir, id) is { } running) return $"Close {running} first.";
        try
        {
            if (Directory.Exists(Folder(dataDir, id))) Directory.Delete(Folder(dataDir, id), true);
            if (File.Exists(RecordPath(dataDir, id))) File.Delete(RecordPath(dataDir, id));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }

    /// <summary>Starts the app's program, never elevated by Upshift (the program may still ask Windows itself).</summary>
    public static string? Open(string dataDir, string id)
    {
        if (Installed(dataDir, id) is not { } record) return "It isn't in Upshift's folder.";
        var exe = ExePath(dataDir, record);
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return ex.Message; }
    }
}

/// <summary>Where each vendor's driver app lives (the NVIDIA app, AMD Adrenalin, Intel Graphics Software / Arc Control).</summary>
public static class DriverApps
{
    public static IEnumerable<string> Candidates(string vendor)
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return vendor switch
        {
            "nvidia" => new[]
            {
                Path.Combine(pf, "NVIDIA Corporation", "NVIDIA app", "CEF", "NVIDIA app.exe"),
                Path.Combine(pf, "NVIDIA Corporation", "NVIDIA App", "CEF", "NVIDIA App.exe")
            },
            "amd" => new[] { Path.Combine(pf, "AMD", "CNext", "CNext", "RadeonSoftware.exe") },
            "intel" => new[]
            {
                Path.Combine(pf, "Intel", "Intel Graphics Software", "IntelGraphicsSoftware.exe"),
                Path.Combine(pf, "Intel", "Intel Arc Control", "ArcControl.exe")
            },
            _ => Array.Empty<string>()
        };
    }

    public static string? Find(string vendor) => Candidates(vendor).FirstOrDefault(File.Exists);

    public static string AppName(string vendor) => vendor switch
    {
        "nvidia" => "the NVIDIA app", "amd" => "AMD Software: Adrenalin Edition", _ => "Intel Graphics Software"
    };
}
