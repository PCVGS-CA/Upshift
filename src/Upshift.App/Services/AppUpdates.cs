using System.Net;
using Upshift.Core.Services;
using Velopack;
using Velopack.Sources;

namespace Upshift.App.Services;

public enum AppUpdateState { Idle, NotInstalled, Checking, UpToDate, Available, Downloading, Failed }

/// <summary>
/// Updates for Upshift itself, through Velopack, from the GitHub releases at AppInfo.RepoUrl. Checking only reads the
/// release list; nothing is downloaded until the user chooses "Restart to update". A copy that wasn't installed with
/// the installer (a build from Visual Studio, say) can't update itself, but still learns the latest version from
/// GitHub's release list, so the Updates page can show it.
/// Channels (Settings > General > Update channel):
/// - Stable: x.y.z, packed in Velopack's "win" channel, normal GitHub releases. Read straight from the release GitHub marks
///   "Latest", so it's found however many Nightlies were published after it (Velopack's GitHub source reads only the 10
///   newest releases).
/// - Nightly: x.y.z-nightly.YYYYMMDD(.N), "nightly" channel, GitHub pre-releases. A Nightly copy also reads Stable, so the
///   finished x.y.z replaces its Nightlies; it stays on the Nightly channel.
/// Changed is raised on whichever thread did the work.
/// </summary>
public static class AppUpdates
{
    private const string Repo = "PCVGS-CA/Upshift";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static UpdateManager? _stable;
    private static UpdateManager? _backToStable;
    private static UpdateManager? _nightly;
    private static UpdateInfo? _update;
    /// <summary>The manager that found <see cref="_update"/> (a Nightly copy's update can come from either channel).</summary>
    private static UpdateManager? _updateFrom;

    /// <summary>This program is a Nightly build (whatever channel is chosen for its updates).</summary>
    public static bool IsNightlyBuild => AppSettings.IsNightlyBuild;

    /// <summary>The chosen channel. A Nightly build that was never told otherwise follows Nightly.</summary>
    public static bool OnNightlyChannel => AppServices.Settings.Current.OnNightlyChannel;

    public static string ChannelName => OnNightlyChannel ? "Nightly" : "Stable";

    public static AppUpdateState State { get; private set; } = AppUpdateState.Idle;

    /// <summary>The last check's result in a sentence, for the Upshift row on the Updates page.</summary>
    public static string Message { get; private set; } = "";

    /// <summary>The newer version found by the last check, e.g. "1.0.3" (null when there's none).</summary>
    public static string? AvailableVersion => _update?.TargetFullRelease.Version.ToString();

    /// <summary>The newest released version the last check saw (null until a check has run).</summary>
    public static string? LatestVersion { get; private set; }

    /// <summary>A newer Upshift exists (for the marker on Updates in the sidebar).</summary>
    public static bool NewerExists => State is AppUpdateState.Available or AppUpdateState.Downloading
        || (State == AppUpdateState.NotInstalled && LatestVersion is { } latest && IsNewer(latest, AppInfo.Version));

    public static event Action? Changed;

    private static SimpleWebSource StableSource => new(AppInfo.RepoUrl + "/releases/latest/download/");

    private static UpdateManager Stable => _stable ??= new UpdateManager(StableSource, new UpdateOptions { ExplicitChannel = "win" });

    /// <summary>Finds the latest Stable even when it's older than this Nightly.</summary>
    private static UpdateManager BackToStable => _backToStable ??=
        new UpdateManager(StableSource, new UpdateOptions { ExplicitChannel = "win", AllowVersionDowngrade = true });

    private static UpdateManager Nightly => _nightly ??=
        new UpdateManager(new GithubSource(AppInfo.RepoUrl, null, true), new UpdateOptions { ExplicitChannel = "nightly" });

    /// <summary>
    /// False for a build run straight from Visual Studio or an unzipped build folder. The installed app and the
    /// portable zip (both made by Velopack) can update themselves.
    /// </summary>
    public static bool CanUpdate
    {
        get
        {
            try { return Stable.IsInstalled; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>At start-up, when "Check for updates automatically" is on.</summary>
    public static async Task StartupAsync()
    {
        if (!AppServices.Settings.Current.AutoCheckUpdates) return;
        await CheckAsync();
    }

    /// <summary>Checks for a newer Upshift (also run by "Check now" on the Updates page).</summary>
    public static async Task CheckAsync()
    {
        if (!await Gate.WaitAsync(0)) return;
        try { await CheckLockedAsync(); }
        finally { Gate.Release(); }
    }

    /// <summary>Saves the chosen channel and looks for updates there. False while an update is downloading.</summary>
    public static async Task<bool> SetChannelAsync(bool nightly)
    {
        if (State == AppUpdateState.Downloading) return false;
        await Gate.WaitAsync();   // a check already running finishes first
        try
        {
            var settings = AppServices.Settings.Current;
            settings.UpshiftChannel = nightly ? AppSettings.NightlyChannel : AppSettings.StableChannel;
            AppServices.Settings.Save(settings);
            _update = null;
            await CheckLockedAsync();
            return true;
        }
        finally { Gate.Release(); }
    }

    private static async Task CheckLockedAsync()
    {
        try
        {
            Set(AppUpdateState.Checking, "Checking for a newer Upshift…");
            var onNightly = OnNightlyChannel;
            if (!CanUpdate)
            {
                // Only the version is read here; this copy can't install it.
                var list = await AppServices.Components.GitHub.GetReleasesAsync(Repo, CancellationToken.None);
                // Stable counts only stable releases; Nightly counts Nightlies too. The highest version wins.
                LatestVersion = list.Releases.Where(r => !r.Prerelease || (onNightly && AppSettings.IsNightlyVersion(r.Tag)))
                    .Select(r => r.Tag.TrimStart('v', 'V'))
                    .Aggregate((string?)null, (best, v) => best is null || IsNewer(v, best) ? v : best) ?? LatestVersion;
                Set(AppUpdateState.NotInstalled,
                    (LatestVersion is { } l && IsNewer(l, AppInfo.Version) ? $"Upshift {l} is out. " : "") +
                    "This copy can't update itself because it wasn't installed with the Upshift installer. New versions are on GitHub.");
                return;
            }
            _update = await Stable.CheckForUpdatesAsync();
            _updateFrom = Stable;
            if (onNightly && await Nightly.CheckForUpdatesAsync() is { } nightly
                && (_update is null || IsNewer(nightly.TargetFullRelease.Version.ToString(), _update.TargetFullRelease.Version.ToString())))
            {
                _update = nightly;
                _updateFrom = Nightly;
            }
            if (_update is null)
            {
                LatestVersion = AppInfo.Version;
                Set(AppUpdateState.UpToDate, IsNightlyBuild && !onNightly
                    ? $"This Nightly is newer than the latest Stable. The next Stable will replace it. Checked {DateTime.Now:HH:mm}."
                    : $"You have the latest version. Checked {DateTime.Now:HH:mm}.");
            }
            else
            {
                LatestVersion = AvailableVersion;
                Set(AppUpdateState.Available, $"Upshift {AvailableVersion} is available. Update downloads it, then restarts Upshift.");
            }
        }
        catch (Exception ex)
        {
            _update = null;
            Set(AppUpdateState.Failed, $"Couldn't check for a newer Upshift. {Describe(ex)}");
        }
    }

    /// <summary>Downloads the update found by the last check, then closes Upshift, applies it and starts it again.</summary>
    public static async Task DownloadAndRestartAsync()
    {
        if (_update is null || !await Gate.WaitAsync(0)) return;
        try { await DownloadLockedAsync(beforeRestart: null); }
        finally { Gate.Release(); }
    }

    /// <summary>
    /// From a Nightly to the latest Stable now, although its version is lower: Velopack installs it over this one and
    /// restarts. Settings and game records stay (or go back to the older format's backup, see DataBackup). Returns what
    /// went wrong, or null.
    /// </summary>
    public static async Task<string?> GoBackToStableAsync()
    {
        await Gate.WaitAsync();
        try
        {
            if (!CanUpdate) return "This copy can't change itself. Download Stable from the Releases page.";
            Set(AppUpdateState.Checking, "Looking for the latest Stable…");
            _update = await BackToStable.CheckForUpdatesAsync();
            _updateFrom = BackToStable;
            if (_update is null)
            {
                Set(AppUpdateState.UpToDate, "GitHub has no Stable version to go back to. The next Stable will replace this Nightly.");
                return Message;
            }
            LatestVersion = AvailableVersion;
            await DownloadLockedAsync(() => DataBackup.RestoreForStable(AppServices.DataDir));
            return Message;   // still here: the restart didn't happen
        }
        catch (Exception ex)
        {
            _update = null;
            Set(AppUpdateState.Failed, $"Couldn't go back to Stable. {Describe(ex)}");
            return Message;
        }
        finally { Gate.Release(); }
    }

    private static async Task DownloadLockedAsync(Action? beforeRestart)
    {
        if (_update is not { } update) return;
        var version = AvailableVersion;
        try
        {
            if (IsWorkRunning())
            {
                Set(AppUpdateState.Available, $"Upshift {version} is available. Wait for the install or update in progress to finish, then restart.");
                return;
            }
            Set(AppUpdateState.Downloading, $"Downloading Upshift {version}…");
            var manager = _updateFrom ?? Stable;
            await manager.DownloadUpdatesAsync(update, percent => Set(AppUpdateState.Downloading, $"Downloading Upshift {version}… {percent}%"));

            // An install may have been started while the download ran.
            if (IsWorkRunning())
            {
                Set(AppUpdateState.Available, $"Upshift {version} is downloaded. Wait for the install or update in progress to finish, then restart.");
                return;
            }
            beforeRestart?.Invoke();
            manager.ApplyUpdatesAndRestart(update.TargetFullRelease);
        }
        catch (Exception ex)
        {
            Set(AppUpdateState.Available, $"Upshift {version} couldn't be downloaded. {Describe(ex)}");
        }
    }

    private static bool IsWorkRunning() => GameUpdates.IsBusy || InstallRunner.IsRunning;

    /// <summary>
    /// SemVer order: "1.0.3" is newer than "1.0.2", a release is newer than its pre-releases ("1.9.0" than
    /// "1.9.0-nightly.20261227"), and a later Nightly than an earlier one. Anything that isn't a version counts as not newer.
    /// </summary>
    public static bool IsNewer(string candidate, string current) => SemVer.IsNewer(candidate, current);

    private static void Set(AppUpdateState state, string message)
    {
        State = state;
        Message = message;
        Changed?.Invoke();
    }

    private static string Describe(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "GitHub didn't find Upshift's releases.",
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } =>
            "GitHub's limit on requests was reached. Try again in an hour.",
        HttpRequestException or TaskCanceledException => "Check your internet connection and try again.",
        _ => Helpers.ScreenText.Clean(ex.Message)
    };
}
