using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Upshift.Core.Catalog;

namespace Upshift.Core.Install;

/// <summary>
/// Sets HelixSR 3.x up once, in Upshift's data folder:
/// 1. downloads the release the catalog names (size and SHA-256 checked), unpacks it into a temporary folder and checks every
///    file that runs or goes into games against the catalog's SHA-256: nothing runs when one doesn't match;
/// 2. downloads the tools HelixSR's own helixsr-setup.ps1 downloads, from the same addresses with the same SHA-256, into the
///    same folder (%LOCALAPPDATA%\HelixSR: Python's embeddable package + numpy, Microsoft's shader compiler);
/// 3. runs the author's build, setup\helixsr_setup.py &lt;release&gt;\HelixSR --dxc … --no-fg --yes [--preset-k] (--yes: the
///    user agreed in Upshift's notice to NVIDIA's DLSS file being downloaded from NVIDIA, used once and deleted). It is the
///    build step of helixsr-setup.ps1 without the games step after it, which with -Yes would update games HelixSR's own
///    tools had set up: Upshift's setup changes no game;
/// 4. assembles the game package (HelixSR Scaler without NVIDIA's Streamline files and the unbuilt frame generation, plus
///    the built HelixSR folder) and moves it into place only when everything worked. Any failure deletes the temporary
///    folder; a previous package is replaced only by a complete one.
/// </summary>
public static class HelixSr3Setup
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    public static bool Running => Gate.CurrentCount == 0;

    public static async Task<HelixSrSetupResult> RunAsync(HelixSr3Release release, string dataDir, HttpClient http, bool presetK,
        IProgress<HelixSrProgress>? progress, CancellationToken cancel, string? toolsDir = null)
    {
        if (!await Gate.WaitAsync(0, cancel)) return new HelixSrSetupResult(false, "The HelixSR setup is already running.");
        var root = HelixSr3.Root(dataDir);
        var staging = Path.Combine(root, "setup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        toolsDir ??= HelixSr.ToolsDir;
        try
        {
            Directory.CreateDirectory(staging);

            // ---- 1. the release ----
            progress?.Report(new HelixSrProgress($"Downloading HelixSR {release.Version} from its GitHub release", 0.01));
            var zip = Path.Combine(staging, "HelixSR.zip");
            await DownloadAsync(http, release.AssetUrl, zip, release.AssetSize, cancel);
            if (!HelixSrSetup.Sha256(zip).Equals(release.AssetSha256, StringComparison.OrdinalIgnoreCase))
                return Fail($"The downloaded HelixSR {release.Version} isn't the release Upshift checked (its SHA-256 is different), so nothing was run.");
            progress?.Report(new HelixSrProgress("Unpacking HelixSR", 0.12));
            var unpacked = Path.Combine(staging, "release");
            ZipFile.ExtractToDirectory(zip, unpacked);   // refuses entries that would land outside the folder
            File.Delete(zip);
            var folder = Path.Combine(unpacked, release.ZipFolder);
            foreach (var (relative, sha) in release.FileSha256)
            {
                var path = Path.Combine(folder, relative.Replace('/', '\\'));
                if (!File.Exists(path)) return Fail($"HelixSR's {relative} is missing from the release, so nothing was run.");
                if (!HelixSrSetup.Sha256(path).Equals(sha, StringComparison.OrdinalIgnoreCase))
                    return Fail($"HelixSR's {relative} isn't the copy Upshift checked (its SHA-256 is different), so nothing was run.");
            }
            if (!release.FileSha256.ContainsKey("setup/helixsr_setup.py")) return Fail("The catalog has no hash for HelixSR's build script, so it wasn't run.");

            // ---- 2. the tools ----
            var (python, dxc) = await EnsureToolsAsync(release, toolsDir, http, progress, cancel);

            // ---- 3. the build ----
            progress?.Report(new HelixSrProgress("Building HelixSR's network on this PC (downloads NVIDIA's DLSS file first)", 0.2));
            var args = new List<string> { Path.Combine(folder, "setup", "helixsr_setup.py"), Path.Combine(folder, "HelixSR"), "--dxc", dxc, "--no-fg", "--yes" };
            if (presetK) args.Add("--preset-k");
            var (exit, tail, started) = await RunAsync(python, args, folder, progress, cancel);
            if (!started) return new HelixSrSetupResult(false, $"Windows didn't start HelixSR's setup: {tail}", tail, MaybeBlocked: true);
            var kFailed = exit == 5;
            if (exit != 0 && !kFailed)
            {
                var error = tail.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)
                    || l.Contains("not built", StringComparison.OrdinalIgnoreCase) || l.Contains("missing", StringComparison.OrdinalIgnoreCase));
                var blocked = tail.Contains("Application Control", StringComparison.OrdinalIgnoreCase) || tail.Contains("blocked", StringComparison.OrdinalIgnoreCase);
                return new HelixSrSetupResult(false, error is not null ? $"HelixSR's setup stopped: {error}"
                    : $"HelixSR's setup ended without finishing (exit code {exit}). Nothing was changed; you can try again.", tail, blocked);
            }
            var built = Path.Combine(folder, "HelixSR", "helixsr.dll");
            if (HelixSrSetup.Sha256(built).Equals(release.FileSha256.GetValueOrDefault("HelixSR/helixsr.dll"), StringComparison.OrdinalIgnoreCase))
                return Fail("HelixSR's setup finished without building its network into helixsr.dll.", tail);

            // ---- 4. the game package ----
            progress?.Report(new HelixSrProgress("Putting the game package together", 0.95));
            var package = Path.Combine(staging, "scaler");
            var scalerSource = Path.Combine(folder, "helixsr-scaler");
            foreach (var file in Directory.EnumerateFiles(scalerSource, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(scalerSource, file);
                if (HelixSr3.LeftOutOfPackage(relative)) continue;
                CopyTo(file, Path.Combine(package, relative));
            }
            var helix = Path.Combine(folder, "HelixSR");
            CopyTo(built, Path.Combine(package, "HelixSR", "helixsr.dll"));
            if (File.Exists(Path.Combine(helix, "helixsr.ini"))) CopyTo(Path.Combine(helix, "helixsr.ini"), Path.Combine(package, "HelixSR", "helixsr.ini"));
            var k = Path.Combine(helix, "k");
            var withK = !kFailed && Directory.Exists(k) && File.Exists(Path.Combine(k, "helixsr.dll"));
            if (withK)
                foreach (var file in Directory.EnumerateFiles(k))
                    if (!Path.GetFileName(file).EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                        CopyTo(file, Path.Combine(package, "HelixSR", "k", Path.GetFileName(file)));

            // ---- into place ----
            var target = HelixSr3.ScalerDir(dataDir);
            string? old = null;
            if (Directory.Exists(target))
            {
                old = Path.Combine(root, "old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                Directory.Move(target, old);
            }
            try { Directory.Move(package, target); }
            catch
            {
                if (old is not null) Directory.Move(old, target);
                throw;
            }
            if (old is not null) TryDelete(old);
            HelixSr3.WriteMarker(dataDir, new HelixSr3Installed
            {
                Version = release.Version, SetUpUtc = DateTime.UtcNow, AssetSha256 = release.AssetSha256, PresetK = withK
            });
            progress?.Report(new HelixSrProgress("Done", 1));
            return new HelixSrSetupResult(true, presetK && !withK
                ? $"HelixSR {release.Version} is set up. Preset K wasn't built (the reason is in the setup's output); the other modes work."
                : $"HelixSR {release.Version} is set up.", tail);
        }
        catch (OperationCanceledException) { return Fail("The HelixSR setup was cancelled. Nothing was kept."); }
        catch (HttpRequestException ex) { return Fail($"Downloading failed: {ex.Message}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { return Fail($"The HelixSR setup failed: {ex.Message}"); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return Fail($"The HelixSR setup failed unexpectedly: {ex.GetType().Name}: {ex.Message}"); }
        finally
        {
            TryDelete(staging);
            Gate.Release();
        }
    }

    /// <summary>
    /// Python (embeddable) with numpy, and DXC, in the tools folder as helixsr-setup.ps1 lays them out (python\, dxc\ = the
    /// zip's bin\x64). Each download is checked against the catalog's SHA-256 (the script's own values) before it's unpacked.
    /// </summary>
    public static async Task<(string Python, string Dxc)> EnsureToolsAsync(HelixSr3Release release, string toolsDir, HttpClient http,
        IProgress<HelixSrProgress>? progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(toolsDir);
        HelixSrTool Tool(string id) => release.Tools.FirstOrDefault(t => t.Id == id) ?? throw new InvalidDataException($"the catalog has no {id} for HelixSR's setup");
        var pythonDir = Path.Combine(toolsDir, "python");
        if (!Directory.Exists(Path.Combine(pythonDir, "numpy")))
        {
            progress?.Report(new HelixSrProgress("Downloading Python from python.org", 0.14));
            await FetchUnpackAsync(http, Tool("python"), toolsDir, pythonDir, null, cancel);
            progress?.Report(new HelixSrProgress("Downloading numpy from PyPI", 0.16));
            await FetchUnpackAsync(http, Tool("numpy"), toolsDir, pythonDir, null, cancel);
        }
        var dxcDir = Path.Combine(toolsDir, "dxc");
        if (!File.Exists(Path.Combine(dxcDir, "dxc.exe")))
        {
            progress?.Report(new HelixSrProgress("Downloading Microsoft's shader compiler", 0.18));
            await FetchUnpackAsync(http, Tool("dxc"), toolsDir, dxcDir, "bin/x64/", cancel);
        }
        return (Path.Combine(pythonDir, "python.exe"), Path.Combine(dxcDir, "dxc.exe"));
    }

    private static async Task FetchUnpackAsync(HttpClient http, HelixSrTool tool, string toolsDir, string into, string? only, CancellationToken cancel)
    {
        var file = Path.Combine(toolsDir, tool.Id + ".download");
        try
        {
            await DownloadAsync(http, tool.Url, file, 0, cancel);
            if (!HelixSrSetup.Sha256(file).Equals(tool.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{Path.GetFileName(new Uri(tool.Url).LocalPath)} isn't the file HelixSR's setup expects (SHA-256 differs)");
            Directory.CreateDirectory(into);
            using var archive = ZipFile.OpenRead(file);
            var full = Path.GetFullPath(into).TrimEnd('\\') + "\\";
            foreach (var entry in archive.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith('/')) continue;
                if (only is not null) { if (!name.StartsWith(only, StringComparison.OrdinalIgnoreCase)) continue; name = name[only.Length..]; }
                var to = Path.GetFullPath(Path.Combine(into, name));
                if (!to.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue;   // never outside the folder
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                entry.ExtractToFile(to, overwrite: true);
            }
        }
        finally { try { File.Delete(file); } catch (IOException) { } }
    }

    private static async Task DownloadAsync(HttpClient http, string url, string path, long expectedSize, CancellationToken cancel)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        await using (var file = File.Create(path))
            await response.Content.CopyToAsync(file, cancel);
        var size = new FileInfo(path).Length;
        if (expectedSize > 0 && size != expectedSize)
            throw new InvalidDataException($"the download is {size:N0} bytes, not the {expectedSize:N0} the release should be");
    }

    /// <summary>The build, with standard input closed (a question gets no answer instead of waiting). 90 minutes at most.</summary>
    private static async Task<(int Exit, string Tail, bool Started)> RunAsync(string python, List<string> args, string workDir,
        IProgress<HelixSrProgress>? progress, CancellationToken cancel)
    {
        var info = new ProcessStartInfo(python)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workDir,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        info.Environment["PYTHONIOENCODING"] = "utf-8";
        foreach (var a in args) info.ArgumentList.Add(a);
        var tail = new Queue<string>();
        void Keep(string line) { lock (tail) { tail.Enqueue(line); while (tail.Count > 60) tail.Dequeue(); } }
        Process process;
        try { process = Process.Start(info) ?? throw new InvalidOperationException("no process"); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return (-1, ex.Message, false); }
        using (process)
        {
            process.StandardInput.Close();
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not { } line) return;
                Keep(line);
                if (StepFor(line) is { } step) progress?.Report(step with { Line = line });
            };
            process.ErrorDataReceived += (_, e) => { if (e.Data is { } line) Keep(line); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromMinutes(90));
            try { while (!process.HasExited) await Task.Delay(500, timeout.Token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                if (cancel.IsCancellationRequested) throw;
                Keep("Upshift stopped the setup after 90 minutes.");
                return (-1, Joined(), true);
            }
            process.WaitForExit(3000);
            return (process.ExitCode, Joined(), true);
        }
        string Joined() { lock (tail) return string.Join("\n", tail); }
    }

    /// <summary>The build's own "[helixsr-setup] …" lines as plain steps (setup/helixsr_setup.py, 3.4.1).</summary>
    public static HelixSrProgress? StepFor(string line)
    {
        var text = line.StartsWith("[helixsr-setup]", StringComparison.Ordinal) ? line["[helixsr-setup]".Length..].Trim() : line.Trim();
        if (text.Contains("nvngx_dlss.dll", StringComparison.OrdinalIgnoreCase)) return new("Downloading NVIDIA's DLSS file from NVIDIA's GitHub", 0.22);
        if (text.StartsWith("done:", StringComparison.OrdinalIgnoreCase)) return new("The network is built", 0.85);
        if (text.Contains("Preset K", StringComparison.OrdinalIgnoreCase)) return new("Building Preset K (this takes many minutes)", 0.88);
        if (text.Contains("shader", StringComparison.OrdinalIgnoreCase)) return new("Building the network's shaders (several minutes, little output)", 0.6);
        if (text.Contains("weights", StringComparison.OrdinalIgnoreCase) || text.Contains("PTX", StringComparison.OrdinalIgnoreCase)) return new("Building the network", 0.35);
        return null;
    }

    /// <summary>Removes the HelixSR 3 package (games keep their own copies until they switch back).</summary>
    public static List<string> Remove(string dataDir)
    {
        var problems = new List<string>();
        try { if (Directory.Exists(HelixSr3.Root(dataDir))) Directory.Delete(HelixSr3.Root(dataDir), true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { problems.Add(ex.Message); }
        return problems;
    }

    private static void CopyTo(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to, overwrite: true);
    }

    private static HelixSrSetupResult Fail(string message, string? output = null) => new(false, message, output);

    private static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
