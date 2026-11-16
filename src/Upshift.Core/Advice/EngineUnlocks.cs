using System.Security.Cryptography;
using System.Text.Json;
using Upshift.Core.Catalog;
using Upshift.Core.Install;
using Upshift.Core.Models;

namespace Upshift.Core.Advice;

/// <summary>What an engine unlock changed in one game's config file, so Undo is exact.</summary>
public sealed class EngineUnlockRecord
{
    public string UnlockId { get; set; } = "";
    public string GameId { get; set; } = "";
    public string Path { get; set; } = "";
    public bool Existed { get; set; }
    /// <summary>The whole file as it was (inside Upshift's data folder), put back byte for byte when nobody changed it since.</summary>
    public string? Backup { get; set; }
    public string? ResultSha256 { get; set; }
    public List<IniChange> Keys { get; set; } = new();
    public DateTime AppliedUtc { get; set; }
}

public enum UnlockCheck { NotApplied, NotRunYet, StillSet, GameUndidIt, FileGone }

/// <summary>
/// Engine unlocks (catalog "engineUnlocks"): a few lines in one game's own config file that turn on upscaling built into it but
/// hidden. **The one exception to "game folder only"** (the user's decision, 2026-11-16): Upshift may edit that game's config
/// file in its user config folder (%LOCALAPPDATA%, %APPDATA% or Documents, then the game's own folder), only the listed lines,
/// with a backup of the whole file and an exact Undo. Nothing else outside a game folder.
/// </summary>
public static class EngineUnlocks
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>The allowed roots, as written in the catalog, and where they are on this PC.</summary>
    public static IReadOnlyList<(string Token, string Folder)> Roots(Func<string, string>? env = null)
    {
        env ??= name => Environment.GetEnvironmentVariable(name) ?? "";
        return new[]
        {
            ("%LOCALAPPDATA%", env("LOCALAPPDATA")), ("%APPDATA%", env("APPDATA")),
            ("%USERPROFILE%\\Documents", Path.Combine(env("USERPROFILE"), "Documents")),
            ("%USERPROFILE%\\Saved Games", Path.Combine(env("USERPROFILE"), "Saved Games"))
        };
    }

    public static IEnumerable<string> Problems(EngineUnlock u)
    {
        if (string.IsNullOrWhiteSpace(u.Id) || string.IsNullOrWhiteSpace(u.Name)) yield return "an unlock needs an id and a name";
        if (u.Titles.Count + u.SteamIds.Count + u.ExeNames.Count == 0) yield return "an unlock must name its game";
        if (u.Lines.Count == 0) yield return "an unlock changes no lines";
        foreach (var l in u.Lines)
            if (string.IsNullOrWhiteSpace(l.Section) || string.IsNullOrWhiteSpace(l.Key) || l.Value.Contains('\n') || l.Key.IndexOfAny(new[] { '[', ']', '=' }) >= 0)
                yield return "an unlock line needs a section, a key and a one-line value";
        var root = Roots().Select(r => r.Token).FirstOrDefault(t => u.File.StartsWith(t + "\\", StringComparison.OrdinalIgnoreCase));
        if (root is null) yield return "the file must be under %LOCALAPPDATA%, %APPDATA%, %USERPROFILE%\\Documents or %USERPROFILE%\\Saved Games";
        else
        {
            var rest = u.File[(root.Length + 1)..];
            var parts = rest.Split('\\');
            if (parts.Length < 2 || parts.Any(p => p is "" or "." or "..") || rest.Contains('%') || rest.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                yield return "the file must be inside the game's own folder there, without \"..\"";
            if (!u.File.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) && !u.File.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
                yield return "only .ini and .cfg config files";
        }
    }

    /// <summary>The config file's real path, or null when the entry breaks a rule.</summary>
    public static string? PathOf(EngineUnlock u, Func<string, string>? env = null)
    {
        if (Problems(u).Any()) return null;
        var (token, folder) = Roots(env).First(r => u.File.StartsWith(r.Token + "\\", StringComparison.OrdinalIgnoreCase));
        if (folder.Length == 0) return null;
        var full = Path.GetFullPath(Path.Combine(folder, u.File[(token.Length + 1)..]));
        return full.StartsWith(Path.GetFullPath(folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    /// <summary>The unlocks for this game (Steam id, exe name, or title).</summary>
    public static List<EngineUnlock> For(GameInfo game, IEnumerable<EngineUnlock> all)
    {
        var exe = game.ExePath is { } p ? Path.GetFileName(p) : null;
        var title = Wiki.WikiMatcher.Key(game.Name);
        return all.Where(u => !Problems(u).Any() && (
            (game.Source == GameSourceKind.Steam && game.SourceId is { } id && u.SteamIds.Contains(id))
            || (exe is not null && u.ExeNames.Contains(exe, StringComparer.OrdinalIgnoreCase))
            || u.Titles.Any(t => Wiki.WikiMatcher.Key(t) == title))).ToList();
    }

    private static string RecordPath(string dataDir, EngineUnlock u, string gameId) =>
        Path.Combine(dataDir, "engine-unlocks", $"{u.Id}-{Safe(gameId)}.json");

    private static string Safe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));

    public static EngineUnlockRecord? Record(string dataDir, EngineUnlock u, string gameId)
    {
        try { return File.Exists(RecordPath(dataDir, u, gameId)) ? JsonSerializer.Deserialize<EngineUnlockRecord>(File.ReadAllText(RecordPath(dataDir, u, gameId))) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Writes the listed lines, after a backup of the whole file. Returns null, or why it wasn't done (nothing changed then).</summary>
    public static string? Apply(string dataDir, EngineUnlock u, GameInfo game, Func<string, string>? env = null)
    {
        if (game.HasAntiCheat) return "Not for games with anti-cheat.";
        if (PathOf(u, env) is not { } path) return $"{u.Name}'s file isn't one Upshift may change.";
        if (Record(dataDir, u, game.Id) is not null) return "It's already on.";
        var folder = Path.GetDirectoryName(path)!;
        if (!Directory.Exists(folder)) return "The game's config folder isn't there yet. Start the game once, then try again.";
        var backupDir = Path.Combine(dataDir, "engine-unlocks", "backups");
        Directory.CreateDirectory(backupDir);
        var record = new EngineUnlockRecord { UnlockId = u.Id, GameId = game.Id, Path = path, Existed = File.Exists(path), AppliedUtc = DateTime.UtcNow };
        try
        {
            if (record.Existed)
            {
                record.Backup = Path.Combine(backupDir, $"{u.Id}-{Safe(game.Id)}-{DateTime.UtcNow:yyyyMMdd-HHmmss}{Path.GetExtension(path)}");
                File.Copy(path, record.Backup, overwrite: true);
            }
            var ini = record.Existed ? IniFile.Load(path) : IniFile.Parse("");
            foreach (var line in u.Lines)
            {
                record.Keys.Add(new IniChange { Section = line.Section, Key = line.Key, Original = ini.Get(line.Section, line.Key), Current = line.Value, ChangedUtc = DateTime.UtcNow });
                ini.Set(line.Section, line.Key, line.Value);
            }
            ini.Save(path);
            record.ResultSha256 = Sha(path);
            Directory.CreateDirectory(Path.GetDirectoryName(RecordPath(dataDir, u, game.Id))!);
            File.WriteAllText(RecordPath(dataDir, u, game.Id), JsonSerializer.Serialize(record, Json));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                if (record.Existed && record.Backup is not null && File.Exists(record.Backup)) File.Copy(record.Backup, path, overwrite: true);
                else if (!record.Existed && File.Exists(path)) File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return ex.Message;
        }
    }

    /// <summary>
    /// Undo: the whole file back byte for byte when nobody changed it since (or removed, if Upshift made it); otherwise only the
    /// listed lines go back to what they were. Returns null, or why it wasn't done.
    /// </summary>
    public static string? Undo(string dataDir, EngineUnlock u, string gameId)
    {
        if (Record(dataDir, u, gameId) is not { } record) return "It isn't on.";
        try
        {
            if (File.Exists(record.Path) && Sha(record.Path) == record.ResultSha256)
            {
                if (record.Existed && record.Backup is not null) File.Copy(record.Backup, record.Path, overwrite: true);
                else File.Delete(record.Path);
            }
            else if (File.Exists(record.Path))
            {
                var ini = IniFile.Load(record.Path);
                foreach (var key in record.Keys)
                    if (key.Original is null) ini.Remove(key.Section, key.Key); else ini.Set(key.Section, key.Key, key.Original);
                ini.Save(record.Path);
            }
            if (record.Backup is not null && File.Exists(record.Backup)) File.Delete(record.Backup);
            File.Delete(RecordPath(dataDir, u, gameId));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ex.Message; }
    }

    /// <summary>"Did it work?": whether the lines are still there, and whether the game has written the file since.</summary>
    public static (UnlockCheck Check, string Text) Check(string dataDir, EngineUnlock u, string gameId)
    {
        if (Record(dataDir, u, gameId) is not { } record) return (UnlockCheck.NotApplied, "");
        if (!File.Exists(record.Path)) return (UnlockCheck.FileGone, "The game deleted its config file, so the unlock is gone. Undo, then turn it on again.");
        IniFile ini;
        try { ini = IniFile.Load(record.Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (UnlockCheck.NotRunYet, "The config file couldn't be read."); }
        var lost = record.Keys.Where(k => !OptiScalerSettings.Matches(ini.Get(k.Section, k.Key), k.Current)).ToList();
        if (lost.Count > 0)
            return (UnlockCheck.GameUndidIt, $"The game rewrote its config and dropped {string.Join(", ", lost.Select(k => k.Key))}, so the unlock doesn't stick in this game.");
        var written = File.GetLastWriteTimeUtc(record.Path);
        return written > record.AppliedUtc.AddSeconds(5)
            ? (UnlockCheck.StillSet, $"Still set after the game wrote its config ({written.ToLocalTime():d MMM HH:mm}). Check the game's graphics menu.")
            : (UnlockCheck.NotRunYet, "Start the game once; then Upshift can tell whether the game keeps the change.");
    }

    private static string Sha(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
