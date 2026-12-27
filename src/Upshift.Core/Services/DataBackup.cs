using System.Text.Json;

namespace Upshift.Core.Services;

/// <summary>
/// The copy of Upshift's settings and game records taken the first time each Nightly version starts, before it writes
/// anything: <c>backups\before-&lt;version&gt;\</c> with <c>data\</c> (settings and the other .json files in the data folder,
/// plus history\), <c>games\&lt;n&gt;\</c> (each game's .upshift\*.json) and <c>backup.json</c> (which format the files were in and
/// where each came from).
/// <see cref="Format"/> is raised by a version that writes settings or records an older Upshift would misread (a new field
/// isn't enough: every version ignores fields it doesn't know). Going back to Stable from a higher format puts the settings
/// from the newest older-format backup back. It's still 1: no version has changed the format yet.
/// </summary>
public static class DataBackup
{
    /// <summary>The settings and record format this build writes.</summary>
    public const int Format = 1;

    private const string FormatFile = "format.txt";
    // Re-downloaded or rebuilt when missing, so not worth copying.
    private static readonly string[] Caches = { "wiki-cache.json", "driver-check.json" };
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public sealed class Info
    {
        public string Before { get; set; } = "";
        public int Format { get; set; } = 1;
        public DateTime Utc { get; set; }
        /// <summary>Folder under games\ → the game's .upshift folder it was copied from.</summary>
        public Dictionary<string, string> Games { get; set; } = new();
    }

    /// <summary>The backup's folder, or null when there was nothing to back up or this version already made one.</summary>
    public static string? BeforeNightly(string dataDir, string version, int format = Format)
    {
        if (!File.Exists(Path.Combine(dataDir, "settings.json")) && !File.Exists(Path.Combine(dataDir, "library.json")))
        {
            WriteFormat(dataDir, format);
            return null;
        }
        var target = Path.Combine(dataDir, "backups", "before-" + version);
        if (Directory.Exists(target)) return null;

        // Made under another name and renamed at the end, so a half-finished copy is never taken for a backup.
        var temp = target + ".tmp";
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        var data = Directory.CreateDirectory(Path.Combine(temp, "data")).FullName;
        foreach (var file in Directory.EnumerateFiles(dataDir, "*.json"))
            if (!Caches.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase))
                File.Copy(file, Path.Combine(data, Path.GetFileName(file)));
        CopyJson(Path.Combine(dataDir, "history"), Path.Combine(data, "history"));

        var info = new Info { Before = version, Format = ReadFormat(dataDir), Utc = DateTime.UtcNow };
        foreach (var state in GameRecordFolders(dataDir))
        {
            var name = (info.Games.Count + 1).ToString();
            try { if (CopyJson(state, Path.Combine(temp, "games", name)) > 0) info.Games[name] = state; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // one unreadable game folder doesn't stop the rest
        }
        File.WriteAllText(Path.Combine(temp, "backup.json"), JsonSerializer.Serialize(info, Json));
        Directory.Move(temp, target);
        WriteFormat(dataDir, format);
        return target;
    }

    /// <summary>
    /// Before going back to Stable: when this build writes a newer format, the settings files from the newest backup in an
    /// older format go back (true). Game records aren't replaced, since the games may have changed after the backup.
    /// </summary>
    public static bool RestoreForStable(string dataDir, int format = Format)
    {
        var root = Path.Combine(dataDir, "backups");
        if (!Directory.Exists(root)) return false;
        var best = Directory.EnumerateDirectories(root, "before-*")
            .Select(d => (Dir: d, Info: ReadInfo(d)))
            .Where(b => b.Info is not null && b.Info.Format < format)
            .OrderByDescending(b => b.Info!.Utc)
            .FirstOrDefault();
        if (best.Info is null) return false;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(best.Dir, "data"), "*.json"))
            File.Copy(file, Path.Combine(dataDir, Path.GetFileName(file)), overwrite: true);
        WriteFormat(dataDir, best.Info.Format);
        return true;
    }

    private static Info? ReadInfo(string dir)
    {
        try { return JsonSerializer.Deserialize<Info>(File.ReadAllText(Path.Combine(dir, "backup.json"))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Format 1 for every copy that never wrote the file (1.8.1 and older).</summary>
    private static int ReadFormat(string dataDir)
    {
        try { return int.TryParse(File.ReadAllText(Path.Combine(dataDir, FormatFile)).Trim(), out var f) ? f : 1; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 1; }
    }

    private static void WriteFormat(string dataDir, int format)
    {
        Directory.CreateDirectory(dataDir);
        File.WriteAllText(Path.Combine(dataDir, FormatFile), format.ToString());
    }

    /// <summary>The .upshift folders of the games in library.json (next to the exe, and in the install folder).</summary>
    private static List<string> GameRecordFolders(string dataDir)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var library = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "library.json")));
            if (library.RootElement.ValueKind != JsonValueKind.Array) return new();
            foreach (var game in library.RootElement.EnumerateArray())
                foreach (var property in game.EnumerateObject())
                    if ((property.NameEquals("InstallDir") || property.NameEquals("TargetDir")
                         || property.Name is "installDir" or "targetDir")
                        && property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { Length: > 0 } dir)
                    {
                        var state = Path.Combine(dir, ".upshift");
                        if (Directory.Exists(state)) found.Add(Path.GetFullPath(state));
                    }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        return found.ToList();
    }

    private static int CopyJson(string from, string to)
    {
        if (!Directory.Exists(from)) return 0;
        var files = Directory.GetFiles(from, "*.json");
        if (files.Length > 0) Directory.CreateDirectory(to);
        foreach (var file in files) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        return files.Length;
    }
}
