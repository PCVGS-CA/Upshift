using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;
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
            // One .exe download whose name carries its version (AMDNR-Launcher-0.3.5.128.exe) is kept under the fixed "run" name.
            if (!File.Exists(Path.Combine(staging, run)) && Directory.GetDirectories(staging).Length == 0 && Directory.GetFiles(staging) is { Length: 1 } one
                && one[0].EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && run.IndexOfAny(new[] { '\\', '/' }) < 0)
                File.Move(one[0], Path.Combine(staging, run));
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

    /// <summary>
    /// For an app installed by its own setup (<see cref="AppSpec.Installs"/>): its program, from Windows' list of installed
    /// programs (HKCU and HKLM, 64- and 32-bit views): the entry's icon when it's an .exe, else InstallLocation\Program.
    /// </summary>
    public static string? InstalledProgram(AppInstalls installs)
    {
        foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Default),
                     (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    using var key = uninstall.OpenSubKey(name);
                    if (key?.GetValue("DisplayName") is not string display || !display.StartsWith(installs.DisplayName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (key.GetValue("DisplayIcon") is string icon)
                    {
                        var path = icon.Split(',')[0].Trim().Trim('"');
                        if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !StoreCatalog.IsInstallerName(path) && File.Exists(path)) return path;
                    }
                    if (key.GetValue("InstallLocation") is string location && installs.Program is { } program
                        && File.Exists(Path.Combine(location.Trim().Trim('"'), program))) return Path.Combine(location.Trim().Trim('"'), program);
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        return null;
    }

    /// <summary>
    /// Starts the app's program, never elevated by Upshift (the program may still ask Windows itself). For an app installed by its
    /// own setup that's the installed program; before it's installed, "Run setup" (<see cref="RunSetup"/>) comes first.
    /// </summary>
    public static string? Open(string dataDir, StoreEntry entry)
    {
        if (entry.App?.Installs is { } installs)
            return InstalledProgram(installs) is { } program ? Start(program) : $"{entry.Name} isn't installed yet: run its setup first.";
        if (Installed(dataDir, entry.Id) is not { } record) return "It isn't in Upshift's folder.";
        return Start(ExePath(dataDir, record));
    }

    /// <summary>Starts the author's own setup kept in Upshift's folder (only for apps with <see cref="AppSpec.Installs"/>), unelevated by Upshift.</summary>
    public static string? RunSetup(string dataDir, StoreEntry entry)
    {
        if (entry.App?.Installs is null) return $"{entry.Name} has no setup.";
        if (Installed(dataDir, entry.Id) is not { } record) return "Its setup isn't in Upshift's folder: Get it first.";
        return Start(ExePath(dataDir, record));
    }

    private static string? Start(string exe)
    {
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
