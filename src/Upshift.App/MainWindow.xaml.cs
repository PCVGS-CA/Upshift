using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Upshift.App.Helpers;
using Upshift.App.Views;
using Windows.Graphics;

namespace Upshift.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        bool black = AppServices.Settings.Current.BlackTheme;
        if (black)
        {
            var resources = Application.Current.Resources;
            resources["SubtleTextBrush"] = Ui.Brush("#B4B4B4");
            resources["HairlineBrush"] = Ui.Brush("#3C3C3C");
            resources["CardSurfaceBrush"] = Ui.Brush("#292929");
            resources["CardBackgroundFillColorDefaultBrush"] = resources["CardSurfaceBrush"];
            resources["CardStrokeColorDefaultBrush"] = resources["HairlineBrush"];
            resources["UpshiftAccentBrush"] = Ui.Brush("#ECECEC");
            resources["SystemAccentColorLight1"] = Ui.Brush("#B4B4B4").Color;
            resources["SystemAccentColorLight2"] = Ui.Brush("#ECECEC").Color;
            resources["SystemAccentColorLight3"] = Colors.White;
        }
        InitializeComponent();
        if (black)
        {
            RootGrid.RequestedTheme = ElementTheme.Dark;
            RootGrid.Resources["NavigationViewContentBackground"] = Ui.Brush("#212121");
            RootGrid.Background = Ui.Brush("#181818");
        }

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        var titleBar = AppWindow.TitleBar;
        titleBar.PreferredTheme = black ? TitleBarTheme.Dark : TitleBarTheme.Light;
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        if (!black) SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new SizeInt32(1440, 920));

        // Window and taskbar icon, and the logo in the title bar, from the Assets folder next to Upshift.exe.
        var assets = AppInfo.AssetsDir;
        AppWindow.SetIcon(Path.Combine(assets, "Upshift.ico"));
        TitleBarLogo.Source = new Microsoft.UI.Xaml.Media.Imaging.SvgImageSource(new Uri(Path.Combine(assets, "Upshift.svg")));

        NavigateTo(typeof(LibraryPage));
#if DEBUG
        // Test only: "snap-request.txt" in the (throwaway) data folder names a PNG to render the window's content into, for
        // screenshots where the desktop capture of a WinUI window comes out white.
        var snapTimer = _snapTimer = DispatcherQueue.CreateTimer();
        snapTimer.Interval = TimeSpan.FromMilliseconds(500);
        snapTimer.Tick += async (_, _) =>
        {
            var request = Path.Combine(AppServices.DataDir, "snap-request.txt");
            if (!File.Exists(request)) return;
            var target = File.ReadAllText(request).Trim();
            File.Delete(request);
            var problem = Content is UIElement root ? await Helpers.ImageExport.RenderToFileAsync(root, target) : "no content";
            File.WriteAllText(Path.Combine(AppServices.DataDir, "snap-done.txt"), problem ?? "ok");
        };
        snapTimer.Start();
#endif
        // Settings > General > "Page at start-up".
        if (AppServices.Settings.Current.StartPage is "updates" or "store")
            DispatcherQueue.TryEnqueue(() => ShowPage(AppServices.Settings.Current.StartPage));
        // Back from a game: the Library reads OptiScaler's log again.
        Activated += (_, e) => { if (e.WindowActivationState != WindowActivationState.Deactivated) AppServices.RaiseWindowActivated(); };
        _ = ShowGpuAsync();
        // The "catalogUrl" catalog and, at most every 6 hours, the release check (both in the background).
        _ = Task.Run(Services.GameUpdates.StartupAsync);
        Services.StoreService.Start();
        Services.TestBuilds.Start();

        // A newer Upshift, when "Check for updates automatically" is on (never downloaded until the user chooses).
        Services.AppUpdates.Changed += () => DispatcherQueue.TryEnqueue(ShowAppUpdate);
        AppUpdateBar.Closed += (_, _) => _appUpdateBarDismissed = true;
        _ = Task.Run(Services.AppUpdates.StartupAsync);

        // Measurement folders left by an earlier session are removed.
        _ = Task.Run(Services.Measurement.CleanLeftovers);

        // A newer graphics driver (one lookup a day; a failed one shows nothing).
        Services.DriverUpdates.Changed += () => DispatcherQueue.TryEnqueue(ShowDriverUpdate);
        _ = Task.Run(Services.DriverUpdates.StartupAsync);
    }

    private void ShowDriverUpdate()
    {
        if (Services.DriverUpdates.Newer is not { } newer) return;
        DriverText.Text = $"Newer driver available (version {newer.Version})";
        ToolTipService.SetToolTip(DriverNotesButton, newer.ReleaseNotesUrl);
        DriverPanel.Visibility = Visibility.Visible;
    }

    private async void DriverNotes_Click(object sender, RoutedEventArgs e)
    {
        // Only the vendor's own page, and only https.
        if (Services.DriverUpdates.Newer is { } newer && Uri.TryCreate(newer.ReleaseNotesUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            await Windows.System.Launcher.LaunchUriAsync(uri);
    }

    private bool _thisPcOpen;

    /// <summary>"This PC": processor, graphics card and driver, memory, Windows, displays. No user name, PC name or folder path.</summary>
    private async void ThisPc_Click(object sender, RoutedEventArgs e)
    {
        if (_thisPcOpen) return;
        _thisPcOpen = true;
        try
        {
            var pc = await Task.Run(Services.DriverUpdates.ThisPc);
            var grid = new Grid { ColumnSpacing = 16, RowSpacing = 6 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var lines = pc.Lines();
            for (var i = 0; i < lines.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = new TextBlock { Text = lines[i].Label, Foreground = (Brush)Application.Current.Resources["SubtleTextBrush"] };
                var value = new TextBlock { Text = lines[i].Value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
                Grid.SetRow(label, i);
                Grid.SetRow(value, i);
                Grid.SetColumn(value, 1);
                grid.Children.Add(label);
                grid.Children.Add(value);
            }
            var dialog = new ContentDialog
            {
                Title = "This PC", Content = grid, XamlRoot = Content.XamlRoot,
                PrimaryButtonText = "Copy as text", CloseButtonText = "Close", DefaultButton = ContentDialogButton.Close
            };
            dialog.PrimaryButtonClick += (_, args) =>
            {
                var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText(pc.Text());
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                args.Cancel = true;   // stays open
                dialog.PrimaryButtonText = "Copied";
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
        finally { _thisPcOpen = false; }
    }

#if DEBUG
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _snapTimer;   // kept, or it's collected and stops
#endif

    private bool _appUpdateBarDismissed;

    private void ShowAppUpdate()
    {
        AppUpdateBadge.Visibility = Services.AppUpdates.NewerExists ? Visibility.Visible : Visibility.Collapsed;
        var state = Services.AppUpdates.State;
        if (state is not (Services.AppUpdateState.Available or Services.AppUpdateState.Downloading))
        {
            AppUpdateBar.IsOpen = false;
            return;
        }
        AppUpdateBar.Title = "Update for Upshift";
        AppUpdateBar.Message = Services.AppUpdates.Message;
        if (AppUpdateBar.ActionButton is Button button) button.IsEnabled = state == Services.AppUpdateState.Available;
        if (!_appUpdateBarDismissed) AppUpdateBar.IsOpen = true;
    }

    private async void RestartToUpdate_Click(object sender, RoutedEventArgs e) => await Services.AppUpdates.DownloadAndRestartAsync();

    private async Task ShowGpuAsync()
    {
        var gpu = await AppServices.GetGpuAsync();
        GpuNameText.Text = gpu?.Name ?? "Not detected";
        GpuGenText.Text = gpu?.Generation ?? "Unknown";

        var (background, foreground) = RootGrid.RequestedTheme == ElementTheme.Dark
            ? ("#363636", "#ECECEC") : Ui.VendorColors(gpu?.Vendor ?? Core.Models.GpuVendor.Unknown);
        GpuChip.Background = Ui.Brush(background);
        GpuGenText.Foreground = Ui.Brush(foreground);
        await ShowAmdnrNoteAsync();
    }

    /// <summary>
    /// On a Radeon card AMDNR supports: one screen explaining the split (AMDNR for upscaling there; Upshift for Measure, file
    /// updates, AMD's FSR 4 switch and the Store), on first start and once after an update to a new version (major.minor).
    /// </summary>
    private async Task ShowAmdnrNoteAsync()
    {
        try
        {
            var settings = AppServices.Settings.Current;
            var version = string.Join('.', AppInfo.Version.Split('-')[0].Split('.').Take(2));
            if (!AppServices.AmdnrActive || settings.AmdnrNoteShownFor == version) return;
            for (var i = 0; i < 40 && Content?.XamlRoot is null; i++) await Task.Delay(250);
            if (Content?.XamlRoot is null) return;
            var text = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, MaxWidth = 460,
                Text = "On your Radeon card, AMDNR is the way to upscale: " + Core.Advice.Amdnr.Reason + " Each game's Overview points to AMDNR Launcher.\n\n" +
                       "Upshift keeps doing the rest on every card: Measure performance, DLSS/FSR/XeSS file updates, AMD's FSR 4 driver switch and the Upscaler Store. " +
                       "Games that already have Upshift's OptiScaler keep it exactly as it is.\n\n" +
                       "Prefer Upshift's OptiScaler on this card? Settings > OptiScaler > \"Use OptiScaler on my Radeon instead of AMDNR\"."
            };
            var dialog = new ContentDialog
            {
                Title = "Upshift and AMDNR", Content = text, XamlRoot = Content.XamlRoot,
                PrimaryButtonText = "Get AMDNR Launcher", CloseButtonText = "Not now", DefaultButton = ContentDialogButton.Primary
            };
            settings.AmdnrNoteShownFor = version;
            try { AppServices.Settings.Save(settings); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                StorePage.RequestedEntry = Core.Advice.Amdnr.EntryId(AppServices.Catalog.Amdnr);
                ShowPage("store");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Services.CrashLog.Write(ex, "AMDNR note"); }
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var tag = (args.SelectedItemContainer as NavigationViewItem)?.Tag as string;
        NavigateTo(tag switch
        {
            "updates" => typeof(UpdatesPage),
            "store" => typeof(StorePage),
            "settings" => typeof(SettingsPage),
            "about" => typeof(AboutPage),
            _ => typeof(LibraryPage)
        });
    }

    /// <summary>Selects a page in the navigation ("library", "updates", "settings" or "about").</summary>
    public void ShowPage(string tag)
    {
        if (Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag) is { } item) Nav.SelectedItem = item;
    }

    private void NavigateTo(Type page)
    {
        if (ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page);
    }
}
