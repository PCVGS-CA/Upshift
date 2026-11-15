using System.Text.RegularExpressions;
using Upshift.Core.Install;

namespace Upshift.Core.Store;

/// <summary>store.json "verify": where the add-on writes its log, the text that says it ran, and known errors in plain words.</summary>
public sealed class VerifySpec
{
    /// <summary>Log files: under {GameFolder} or {OptiScalerFolder}, "*" allowed in the file name (nr_fg-*.log).</summary>
    public List<string> Logs { get; set; } = new();
    public List<string> Success { get; set; } = new();
    public List<VerifyError> Errors { get; set; } = new();
}

public sealed class VerifyError
{
    public string Text { get; set; } = "";
    /// <summary>What it means, in plain words.</summary>
    public string Says { get; set; } = "";
}

public enum VerifyKind { NotRunYet, Running, Error, NoSign }

public sealed record VerifyResult(VerifyKind Kind, string Message, string? LogFile);

/// <summary>"Did it work?": after the game ran, the add-on's newest log (written after it was added) is read for a known error, then for its success text.</summary>
public static class StoreVerify
{
    public static IEnumerable<string> Problems(StoreEntry e)
    {
        if (e.Verify is not { } v) yield break;
        if (v.Logs.Count == 0) yield return "verify lists no log";
        foreach (var log in v.Logs)
        {
            var dir = Path.GetDirectoryName(log) ?? "";
            if (!StoreCatalog.UnderRoot(dir.Length == 0 ? log : dir, e.Id, gameOnly: true) || log.Contains("..") || dir.Contains('*'))
                yield return $"verify log \"{log}\" must be under {{GameFolder}} or {{OptiScalerFolder}}, with \"*\" only in the file name";
        }
        if (v.Success.Count == 0 && v.Errors.Count == 0) yield return "verify has no success or error text";
        foreach (var err in v.Errors) if (string.IsNullOrWhiteSpace(err.Text) || string.IsNullOrWhiteSpace(err.Says)) yield return "a verify error needs text and says";
    }

    /// <summary>Reads the newest matching log written after <paramref name="since"/>.</summary>
    public static VerifyResult Check(StoreEntry e, string target, DateTime since)
    {
        var name = e.Name;
        if (e.Verify is not { } v) return new VerifyResult(VerifyKind.NotRunYet, "", null);
        var opti = OptiScalerInstaller.OptiScalerFolder(target);
        FileInfo? newest = null;
        foreach (var pattern in v.Logs)
        {
            var path = pattern.Replace("{GameFolder}", target).Replace("{OptiScalerFolder}", opti);
            var dir = Path.GetDirectoryName(path);
            if (dir is null || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var file in new DirectoryInfo(dir).EnumerateFiles(Path.GetFileName(path)))
                    if (file.LastWriteTimeUtc >= since && (newest is null || file.LastWriteTimeUtc > newest.LastWriteTimeUtc)) newest = file;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        if (newest is null) return new VerifyResult(VerifyKind.NotRunYet, $"Start the game once; then Upshift can tell whether {name} works.", null);
        string text;
        try
        {
            using var stream = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 4 << 20) stream.Seek(-(4 << 20), SeekOrigin.End);
            using var reader = new StreamReader(stream);
            text = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new VerifyResult(VerifyKind.NoSign, $"{name}'s log couldn't be read.", newest.FullName); }
        foreach (var err in v.Errors)
            if (text.Contains(err.Text, StringComparison.OrdinalIgnoreCase)) return new VerifyResult(VerifyKind.Error, $"{name}: {err.Says}", newest.FullName);
        if (v.Success.Any(s => text.Contains(s, StringComparison.OrdinalIgnoreCase)))
            return new VerifyResult(VerifyKind.Running, $"{name} is running ({newest.LastWriteTime:d MMM HH:mm}).", newest.FullName);
        return new VerifyResult(VerifyKind.NoSign, $"{name} wrote a log but there's no sign it ran. Check that it's switched on in the game.", newest.FullName);
    }
}
