using Upshift.Core.Install;

namespace Upshift.Core.Store;

/// <summary>A game set up by a separate app from the Store (AMDNR Launcher, NeuralHub): which one, and the files that show it.</summary>
public sealed record ForeignSetup(string EntryId, string Name, IReadOnlyList<string> Found);

/// <summary>
/// Games another app set up (Store entries with <see cref="StoreEntry.Detect"/>): their known files in the game's exe folder,
/// leaving out every file Upshift recorded itself (OptiScaler's manifest, the Store record). Upshift doesn't install, update or
/// repair OptiScaler in such a game until those are removed with that app; Measure still works there.
/// </summary>
public static class ForeignSetups
{
    /// <summary>The Store's entries, set by the app when the Store loads (the install checks read it).</summary>
    public static IReadOnlyList<StoreEntry> Entries { get; set; } = Array.Empty<StoreEntry>();

    public static List<ForeignSetup> Find(string? exeDir) => Find(exeDir, Entries);

    public static List<ForeignSetup> Find(string? exeDir, IEnumerable<StoreEntry> entries)
    {
        var found = new List<ForeignSetup>();
        if (exeDir is null || !Directory.Exists(exeDir)) return found;
        var detecting = entries.Where(e => e.Detect is { Files.Count: > 0 }).ToList();
        if (detecting.Count == 0) return found;

        // What Upshift put there itself never counts, and its own installs explain shared files (NotWith).
        var ours = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ourIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (OptiScalerInstaller.ReadManifest(exeDir) is { Removed: false } manifest)
            {
                foreach (var f in manifest.Added.Concat(manifest.Replaced)) ours.Add(Norm(f.Path));
                ourIds.Add(manifest.ComponentId);
                if (manifest.Switch?.FromComponentId is { Length: > 0 } from) ourIds.Add(from);
            }
            foreach (var installed in OptiScalerInstaller.ReadStoreRecord(exeDir).Entries)
            {
                ourIds.Add(installed.EntryId);
                foreach (var f in installed.Files) ours.Add(Norm(f.Path));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }

        foreach (var entry in detecting)
        {
            var hits = new List<string>();
            foreach (var name in entry.Detect!.Files)
            {
                var folder = name.EndsWith('/');
                var plain = name.TrimEnd('/');
                if (ours.Contains(Norm(plain))) continue;
                var path = Path.Combine(exeDir, plain);
                if (folder ? Directory.Exists(path) : File.Exists(path)) hits.Add(plain);
            }
            if (hits.Count > 0) found.Add(new ForeignSetup(entry.Id, entry.Name, hits));
        }
        // Shared files are credited to the other app (or to Upshift's own install) named in NotWith.
        var ids = found.Select(f => f.EntryId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return found.Where(f => detecting.First(e => e.Id == f.EntryId).Detect!.NotWith is not { } not
                                || !not.Any(n => (ids.Contains(n) && !n.Equals(f.EntryId, StringComparison.OrdinalIgnoreCase)) || ourIds.Contains(n))).ToList();
    }

    /// <summary>Why OptiScaler isn't installed or updated here, or null.</summary>
    public static string? Blocker(string? exeDir) =>
        Find(exeDir) is { Count: > 0 } setups
            ? $"This game was set up by {Names(setups)} ({string.Join(", ", setups.SelectMany(s => s.Found))}). " +
              $"Don't use it and Upshift's OptiScaler on the same game: remove it with {Names(setups)} first."
            : null;

    public static string Names(IEnumerable<ForeignSetup> setups) => string.Join(" and ", setups.Select(s => s.Name).Distinct());

    private static string Norm(string relative) => relative.Replace('/', '\\').TrimStart('.', '\\');
}
