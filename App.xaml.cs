using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace SnapKit;

public partial class App : System.Windows.Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private AppState? _state;
    private bool _firstRun;
    private DispatcherTimer? _tempCleanupTimer;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += OnDomain;
        TaskScheduler.UnobservedTaskException += OnTask;

        if (HasArg(e.Args, "--uninstall"))
        {
            Installer.Uninstall();
            Shutdown();
            return;
        }

        if (!HasArg(e.Args, "--portable") && Installer.ShouldInstall())
        {
            Installer.InstallAndRelaunch();
            Shutdown();
            return;
        }

        _firstRun = HasArg(e.Args, "--first-run");
        bool updated = HasArg(e.Args, "--updated");

        try
        {
            _mutex = new Mutex(true, Brand.MutexName, out _ownsMutex);
        }
        catch (UnauthorizedAccessException)
        {
            // Another instance in another elevation context already owns the named mutex.
            _ownsMutex = false;
        }
        catch
        {
            _ownsMutex = true;
        }

        if (!_ownsMutex)
        {
            Shutdown();
            return;
        }

        // Start Failsafe only after confirming this is the single active app instance.
        Failsafe.Start();

        var settings = SettingsStore.Load();
        Palette.Apply(settings.Theme);
        SystemEvents.UserPreferenceChanged += OnSystemPreferencesChanged;
        _state = new AppState { Settings = settings };
        _state.Hotkeys = new HotkeyHost(_state);
        _state.Coordinator = new CaptureCoordinator(_state);
        _state.Tray = new TrayHost(_state);
        _state.Hotkeys.RegisterAll();
        if (settings.StartWithWindows && !PackagedRuntime.IsPackaged)
        {
            try
            {
                StartupRegistration.Apply(true);
            }
            catch (Exception ex)
            {
                _state.Tray.Balloon(Brand.Name, ex.Message);
            }
        }
        if (updated)
        {
            _state.Tray.Balloon(Brand.Name, $"Updated to {Brand.Name} v{ReleaseClient.Display}.");
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                ReleaseClient.CleanupTempDownloads();
            });
        }
        else
        {
            if (_firstRun)
                _state.Tray.Balloon(Brand.Name, "Installed. SnapKit " + ReleaseClient.Display + " starts with Windows and sits next to the clock. Ctrl+Alt+Shift+Esc quits if a window gets stuck.");
            _ = Task.Run(ReleaseClient.CleanupTempDownloads);
        }
        _ = Task.Run(CleanupTempRecordings);
        _tempCleanupTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromHours(6) };
        _tempCleanupTimer.Tick += (_, _) => _ = Task.Run(CleanupTempRecordings);
        _tempCleanupTimer.Start();
        UpdateCheck.Queue();
    }

    private static void CleanupTempRecordings()
    {
        try
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SnapKit-recordings");
            if (!System.IO.Directory.Exists(dir))
                return;
            foreach (var file in System.IO.Directory.EnumerateFiles(dir))
            {
                try
                {
                    if ((DateTime.UtcNow - System.IO.File.GetLastWriteTimeUtc(file)) > TimeSpan.FromHours(12))
                        System.IO.File.Delete(file);
                }
                catch { /* in use */ }
            }
        }
        catch { /* best effort */ }
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        ShowFailure(e.Exception);
    }

    private void OnDomain(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            if (e.IsTerminating)
            {
                Failsafe.ReleaseCovers();
                return;
            }
            ShowFailure(ex);
        }
        else
        {
            Failsafe.ReleaseCovers();
        }
    }

    private static void OnTask(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        var app = Current;
        if (app == null)
            return;
        app.Dispatcher.BeginInvoke(() =>
        {
            Failsafe.ReleaseCovers();
            try
            {
                var window = new ErrorWindow(e.Exception.ToString());
                window.Show();
            }
            catch
            {
                // The failsafe hotkey still ends the process.
            }
        });
    }

    private void ShowFailure(Exception exception)
    {
        void ShowOnUi()
        {
            try
            {
                Failsafe.ReleaseCovers();
                var window = new ErrorWindow(exception.ToString());
                window.Show();
                window.Activate();
            }
            catch
            {
                try { _state?.Tray?.Balloon(Brand.Name, exception.Message); } catch { /* tray may be gone */ }
            }
        }

        try
        {
            if (Dispatcher.CheckAccess())
                ShowOnUi();
            else
                Dispatcher.BeginInvoke(ShowOnUi);
        }
        catch
        {
            Failsafe.ReleaseCovers();
        }
    }

    private static bool HasArg(string[] args, string name) =>
        args.Any(arg => string.Equals(arg, name, StringComparison.OrdinalIgnoreCase));

    private void OnSystemPreferencesChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
        {
            Dispatcher.BeginInvoke(() =>
            {
                Palette.RefreshForSystemChange();
                _state?.Tray?.RefreshTheme();
            });
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnSystemPreferencesChanged;
        DispatcherUnhandledException -= OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException -= OnDomain;
        TaskScheduler.UnobservedTaskException -= OnTask;
        _tempCleanupTimer?.Stop();
        UpdateCheck.Stop();
        Failsafe.Stop();
        _state?.Hotkeys?.Dispose();
        _state?.Tray?.Dispose();
        if (_mutex != null)
        {
            if (_ownsMutex)
            {
                try { _mutex.ReleaseMutex(); } catch { /* already released */ }
            }
            _mutex.Dispose();
        }
        base.OnExit(e);
    }
}
