using System;
using System.IO;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace PulseBar;

public static class AppLog
{
    public static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PulseBar");
    private static readonly string LogPath = Path.Combine(LogDir, "pulsebar-diag.log");
    private static readonly string ErrorLogPath = Path.Combine(LogDir, "pulsebar-error.log");
    private static readonly object _logLock = new();
    private const long MaxDiagLogBytes = 524_288;
    public static bool Enabled { get; set; }

    public static void Write(string message)
    {
        if (!Enabled) return;
        try
        {
            lock (_logLock)
            {
                Directory.CreateDirectory(LogDir);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxDiagLogBytes)
                    File.Move(LogPath, LogPath + ".old", overwrite: true);
                File.AppendAllText(LogPath, $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
            }
        }
        catch { }
    }

    public static void WriteError(string context, object? error = null)
    {
        try
        {
            lock (_logLock)
            {
                Directory.CreateDirectory(LogDir);
                if (File.Exists(ErrorLogPath) && new FileInfo(ErrorLogPath).Length > 262_144)
                {
                    File.Move(ErrorLogPath, ErrorLogPath + ".old", overwrite: true);
                }
                string detail = error is null ? "" : $" | {error}";
                File.AppendAllText(ErrorLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}{detail}{Environment.NewLine}");
                if (Enabled)
                {
                    if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxDiagLogBytes)
                        File.Move(LogPath, LogPath + ".old", overwrite: true);
                    File.AppendAllText(LogPath, $"[{DateTime.Now:HH:mm:ss}] ERROR {context}{detail}{Environment.NewLine}");
                }
            }
        }
        catch { }
    }
}

public partial class App : Application
{
    private static Mutex? _singleInstanceMutex;
    private static int _dispatcherCrashCount;
    private static long _dispatcherCrashWindowStart;
    public static int ShowExistingMessage { get; private set; }
    public static bool ForceOverlayFallback { get; private set; }
    private static long _recreateWindowStartTicks;
    private static int _recreateCount;
    private static DispatcherTimer? _recreateTimer;
    private static readonly IntPtr HWND_BROADCAST = new(0xffff);

    [DllImport("uxtheme.dll", EntryPoint = "#135")]
    private static extern int SetPreferredAppMode(int preferredAppMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public static void ScheduleHostRecreate()
    {
        var app = Current;
        if (app is null || app.Dispatcher.HasShutdownStarted) return;
        app.Dispatcher.BeginInvoke(() =>
        {
            if (app.Dispatcher.HasShutdownStarted) return;
            long now = Environment.TickCount64;
            if (now - _recreateWindowStartTicks > 30_000)
            {
                _recreateWindowStartTicks = now;
                _recreateCount = 0;
            }
            _recreateCount++;
            if (_recreateCount >= 2 && !ForceOverlayFallback)
            {
                ForceOverlayFallback = true;
                AppLog.WriteError("Repeated Explorer host destruction detected; switching to Overlay Fallback mode.");
            }

            _recreateTimer?.Stop();
            int polls = 0;
            _recreateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _recreateTimer.Tick += (_, _) =>
            {
                polls++;
                IntPtr tray = FindWindow("Shell_TrayWnd", null);
                if (tray != IntPtr.Zero || polls >= 120)
                {
                    _recreateTimer?.Stop();
                    _recreateTimer = null;
                    if (tray == IntPtr.Zero)
                        ForceOverlayFallback = true;
                    var win = new MainWindow();
                    app.MainWindow = win;
                    win.Show();
                }
            };
            _recreateTimer.Start();
        });
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        try { Directory.SetCurrentDirectory(AppContext.BaseDirectory); } catch { }
        ShowExistingMessage = RegisterWindowMessageW("PulseBar_ShowExisting_Msg");
        bool createdNew = true;
        try
        {
            _singleInstanceMutex = new Mutex(true, @"Local\PulseBar_SingleInstance_Mutex", out createdNew);
            if (!createdNew)
            {
                try
                {
                    if (_singleInstanceMutex.WaitOne(0, false))
                        createdNew = true;
                }
                catch (AbandonedMutexException)
                {
                    createdNew = true;
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is WaitHandleCannotBeOpenedException || ex is AbandonedMutexException)
        {
            if (ex is AbandonedMutexException)
            {
                createdNew = true;
            }
            else
            {
                createdNew = false;
            }
        }

        if (!createdNew)
        {
            if (ShowExistingMessage != 0)
                PostMessageW(HWND_BROADCAST, ShowExistingMessage, IntPtr.Zero, IntPtr.Zero);
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;
            Shutdown(0);
            return;
        }

        AppLog.Enabled = Array.Exists(e.Args, a => string.Equals(a, "--diag", StringComparison.OrdinalIgnoreCase));

        // Software rendering avoids 25-40 MB of D3D/DXGI GPU driver allocations on a tiny taskbar widget
        // and prevents layered-child D3D glitches inside Windows 11 Taskbar-Attached mode.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        try { SetPreferredAppMode(2); } catch { }

        AppLog.Write($"Starting PulseBar on .NET {Environment.Version} ({Environment.OSVersion})");

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            AppLog.WriteError("UnhandledException", args.ExceptionObject);
            if (args.IsTerminating) return;
            try
            {
                if (!Dispatcher.HasShutdownStarted)
                {
                    Dispatcher.BeginInvoke(() =>
                        MessageBox.Show(
                            "PulseBar encountered an unexpected error and wrote diagnostics to %LOCALAPPDATA%\\PulseBar\\pulsebar-error.log.",
                            "PulseBar",
                            MessageBoxButton.OK,
                            MessageBoxImage.Error));
                }
            }
            catch { }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.WriteError("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.WriteError("DispatcherUnhandledException", args.Exception);
            long now = Environment.TickCount64;
            if (now - _dispatcherCrashWindowStart > 5000)
            {
                _dispatcherCrashWindowStart = now;
                _dispatcherCrashCount = 0;
            }
            _dispatcherCrashCount++;

            if (args.Exception is OutOfMemoryException || _dispatcherCrashCount >= 3)
            {
                args.Handled = false;
                try
                {
                    MessageBox.Show(
                        "PulseBar encountered repeated errors and must close. Diagnostics were written to %LOCALAPPDATA%\\PulseBar\\pulsebar-error.log.",
                        "PulseBar",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
                catch { }
                try { Shutdown(1); } catch { }
                return;
            }
            args.Handled = true;
        };

        SessionEnding += (_, _) =>
        {
            try
            {
                if (MainWindow is MainWindow mw)
                    mw.PrepareForShutdown();
            }
            catch (Exception ex)
            {
                AppLog.WriteError("SessionEnding", ex);
            }
        };

        var trimTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.0) };
        trimTimer.Tick += (_, _) =>
        {
            trimTimer.Stop();
            TrimMemory(compact: true);
        };
        trimTimer.Start();

        base.OnStartup(e);

        var mainWin = new MainWindow();
        MainWindow = mainWin;
        mainWin.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;
        base.OnExit(e);
    }

    public static void ApplyWindowRenderMode(Window window, bool softwareOnly)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            HwndSource? hs = (hwnd != IntPtr.Zero ? HwndSource.FromHwnd(hwnd) : null)
                ?? PresentationSource.FromVisual(window) as HwndSource;
            if (hs?.CompositionTarget is not null)
                hs.CompositionTarget.RenderMode = softwareOnly ? RenderMode.SoftwareOnly : RenderMode.Default;
        }
        catch { }
    }

    public static void TrimMemory(bool compact = false)
    {
        try
        {
            if (compact)
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: false, compacting: true);
            }
            else
            {
                GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
            }
        }
        catch { }
    }
}
