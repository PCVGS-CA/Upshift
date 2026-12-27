using Microsoft.UI.Xaml;

namespace Upshift.App;

public partial class App : Application
{
    public static Window? MainAppWindow { get; private set; }

    public App()
    {
        InitializeComponent();
        // Exceptions XAML raises on the UI thread (event handlers, bindings, layout) are logged before they close the app.
        UnhandledException += (_, e) => Services.CrashLog.Write(e.Exception, "Unhandled exception in the UI (Upshift closed)");
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        // Started elevated by the main window for one install or uninstall: do it, write the result, and quit (no window).
        var commandLine = Environment.GetCommandLineArgs();
        if (commandLine.Contains("--apply"))
        {
            Environment.ExitCode = Services.InstallRunner.RunElevated(commandLine);
            Exit();
            return;
        }

        // Started elevated by the main window for one measurement: wait for the hotkey's signal, run PresentMon once, quit.
        if (commandLine.Contains("--measure"))
        {
            string? Arg(string name) => Array.IndexOf(commandLine, name) is var i and >= 0 && i + 1 < commandLine.Length ? commandLine[i + 1] : null;
            var job = Arg("--measure");
            var hash = Arg("--sha256");
            // The job sits in <data>\measure\<id>\job.json.
            var dataDir = job is null ? null : Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(job))));
            Environment.ExitCode = job is null || hash is null || dataDir is null ? 2 : Core.Measure.PresentMonRunner.RunHelper(job, hash, dataDir);
            Exit();
            return;
        }

        try
        {
            // Data from before the rename (%LocalAppData%\PCVGS\UpscalerManager) moves to %LocalAppData%\Upshift once.
            // This must run before AppServices is touched, since its services are created from the data folder.
            DataFolder.Path = Core.Services.DataMigration.Run();
#if DEBUG
            // Tests of changes to many games run against a throwaway data folder (and its own list of games).
            if (Environment.GetEnvironmentVariable("UPSHIFT_TEST_DATA") is { Length: > 0 } testData) DataFolder.Path = testData;
#endif

            // The first start of each Nightly: settings and game records are copied before this version writes any of them.
            if (Core.Services.AppSettings.IsNightlyBuild)
            {
                try { Core.Services.DataBackup.BeforeNightly(DataFolder.Path, AppInfo.Version); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Services.CrashLog.Write(ex, "Backup before the first start of this Nightly"); }
            }
            if (AppServices.Settings.Current.NormalizeChannel(Core.Services.AppSettings.IsNightlyBuild))
            {
                try { AppServices.Settings.Save(AppServices.Settings.Current); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            // Upshift.exe --crash-test: fails on purpose here, to check that a start-up crash reaches crash.log.
            if (commandLine.Contains("--crash-test"))
                throw new InvalidOperationException("Crash test: Upshift was started with --crash-test.");

            // Whether the last session closed properly (HelixSR's safety net uses it); this one's marker goes when its window closes.
            Services.RunMarker.Start();
            MainAppWindow = new MainWindow();
            MainAppWindow.Closed += (_, _) => Services.RunMarker.End();
            MainAppWindow.Activate();

            // An installed copy repairs its own shortcuts if they point elsewhere or lost the icon (in the background).
            _ = Task.Run(() => Services.Shortcuts.Ensure(createMissing: false));
        }
        catch (Exception ex)
        {
            Services.CrashLog.Write(ex, "Start-up failed while opening the main window");
            throw;
        }
    }
}
