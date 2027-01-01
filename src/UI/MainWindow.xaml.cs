using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using UIA = System.Windows.Automation;

namespace PulseBar;

public partial class MainWindow : Window
{
    private readonly MediaAudioEngine _engine = new();
    private readonly DispatcherTimer _guardTimer;
    private readonly DispatcherTimer _dragTimer;
    private readonly DispatcherTimer _marqueeTimer;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _zOrderTimer;
    private static readonly string _appDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PulseBar");
    private readonly string _settingsPath = Path.Combine(_appDataDir, "settings.json");
    private readonly string _presetsPath = Path.Combine(_appDataDir, "presets.json");
    private static readonly object _diskWriteLock = new();
    private static readonly JsonSerializerOptions _writeJsonOptions = new() { WriteIndented = true };
    private bool _pendingSaveSettings;
    private bool _pendingSavePresets;
    private bool _settingsReadBlocked;
    private bool _presetsReadBlocked;
    private bool _preparedForShutdown;

    private FlyoutWindow? _flyoutWindow;
    private ContextMenuWindow? _contextMenuWindow;
    private SettingsWindow? _settingsWindow;
    private long _lastTrayMenuTicks;

    private IntPtr _hwnd;
    private IntPtr _trayHwnd;
    private IntPtr _bridgeHwnd;
    private IntPtr _rebarHwnd;
    private IntPtr _notifyHwnd;
    private IntPtr _winEventHook;
    private IntPtr _fgEventHook;
    private IntPtr _shellPopupHook;
    private IntPtr _trayHIcon;
    private int _taskbarCreatedMsg;
    private bool _trayAdded;
    private string _trayTooltip = "PulseBar - Taskbar Visualizer";
    private string _lastSentTooltip = "";
    private WinEventDelegate? _winEventDelegate;

    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedRunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string RunValueName = "PulseBar";

    private WidgetSettings _settings = new();
    private List<VisualizerPreset> _presets = new();
    private MediaTrackInfo? _lastTrack;
    private readonly long _startedTicks = Environment.TickCount64;
    private DispatcherTimer? _singleClickTimer;
    private bool _suppressSingleClickUp;
    private DispatcherTimer? _traySingleClickTimer;
    private bool _suppressTraySingleClickUp;
    private ImageSource? _cachedArtSource;
    private ulong _renderedThumbHash;
    private readonly Dictionary<ulong, ImageSource> _artBitmapCache = new();
    private readonly LinkedList<ulong> _artCacheOrder = new();
    private TaskbarLayoutMetrics? _uiaMetrics;
    private bool _userHidden;
    private bool _isDragging;
    private bool _finishingDrag;
    private bool _dragLockHorizontal;
    private int _dragStartCursorPhysX;
    private int _dragStartCursorPhysY;
    private int _dragStartWinPhysX;
    private int _dragStartWinPhysY;
    private int _dragLastPhysX;
    private int _dragLastPhysY;
    private bool _dragMoved;
    private bool _wasTrayHidden;
    private bool _vsyncHooked;
    private long _vsyncUntilTicks;
    private double _dpiScaleX = 1.0;
    private double _dpiScaleY = 1.0;
    private double _lastStableTrayHeight = 48;
    private double? _lastValidLeft;
    private int _lastPhysX = int.MinValue;
    private int _lastPhysY = int.MinValue;
    private IntPtr _ownerTrayHwnd;
    private bool _isOffscreenHidden;
    private bool _isClickThrough;
    private bool _trayCloaked;
    private long _lastCloakedCheckTicks;
    private double _animX;
    private double _animY;
    private double _animOpacity = 1.0;
    private double _targetX;
    private double _targetY;
    private double _targetOpacity = 1.0;
    private bool _animInitialized;
    private readonly RectangleGeometry _clipGeometry = new();
    private double _lastClipH = -1;
    private double _lastClipW = -1;
    private long _lastVsyncTicks;
    private (double Left, double Top, double Right, double Bottom, double WorkLeft) _cachedMonDip;
    private (int Left, int Top, int Right, int Bottom) _cachedMonPhys;
    private IntPtr _cachedMonTrayHwnd;
    private Point _mouseDownPoint;
    private int _uiaRunning;
    private long _lastWheelSwitchTicks;
    private double _marqueeOffset;
    private double _marqueeMaxScroll;
    private int _marqueeDir = 1;
    private int _marqueePauseTicks = 30;
    private bool _isPlayingCurrent;
    private IntPtr _powerNotifyHandle;
    private bool _displayOff;
    private bool _fullscreenHidden;
    private bool _isPillHovered;
    private bool _autoCompactForSpace;
    private double _lastFullPillWidth;
    private long _lastUiaRefreshTicks;
    private bool _uiaRefreshQueued;
    private long _lastProgressRefreshTicks;
    private double _progressBasePosSec;
    private double _progressDurSec;
    private long _progressSampleTicks;
    private int _progressQueryRunning;
    private int _progressQuerySeq;
    private long _manualRevealUntilTicks;
    private SolidColorBrush _progressAccentBrush = CreateFrozenBrush(Color.FromRgb(59, 130, 246));
    private readonly SolidColorBrush _progressTrackDarkBrush = CreateFrozenBrush(Color.FromArgb(0x24, 255, 255, 255));
    private readonly SolidColorBrush _progressTrackLightBrush = CreateFrozenBrush(Color.FromArgb(0x38, 15, 23, 42));
    private bool _zOrderDirty = true;
    private long _lastZOrderSafetyTicks;
    private int _lastGuardIntervalMs = 75;
    private bool _isExplicitShutdown;
    private bool _isBatteryEco;
    private bool _wasHoldingFlyout;
    private bool _isTaskbarSliding;
    private int _artDecodeSeq;
    private static readonly uint _ownPid = (uint)Environment.ProcessId;
    private static readonly StringBuilder _fgClassSb = new(64);
    private uint _lastShellCheckPid;
    private bool _lastShellCheckResult;
    private Color _baseBorderColor = Color.FromArgb(54, 255, 255, 255);
    private SolidColorBrush _baseBorderBrush = CreateFrozenBrush(Color.FromArgb(54, 255, 255, 255));
    private readonly SolidColorBrush _glowBrush = new(Color.FromArgb(54, 255, 255, 255));
    private readonly SolidColorBrush _idleBlueFgBrush = CreateFrozenBrush(Color.FromRgb(59, 130, 246));
    private readonly SolidColorBrush _idleBlueBgBrush = CreateFrozenBrush(Color.FromArgb(46, 59, 130, 246));
    private readonly SolidColorBrush _trayArtBgBrush = CreateFrozenBrush(Color.FromRgb(30, 41, 59));
    private long _lastGlowTick;
    private bool _glowDirty;
    private double _lastGlowOpacity;
    private bool _inWinEvent;
    private long _shellSettleUntilTicks;
    private long _lastTopmostGuardTicks;
    private long _lastEnsureTopmostTicks;
    private bool _lastDemoteOk;
    private int _lastDemoteErr;
    private int _lastOwnerErr;
    private string _lastPlacedBelowClass = "none";
    private bool _lastAppMuted;
    private bool _lastAppVolAvailable = true;
    private long _zOrderWatchUntilTicks;
    private long _lastAutoHideQueryTicks;
    private bool _cachedAutoHideEnabled;
    private int _lastTrayTopPhys = int.MinValue;
    private int _lastTrayBottomPhys = int.MinValue;
    private int _lastBridgeTopPhys = int.MinValue;
    private bool _didDrag;
    private int _pendingVolDeltaSteps;
    private int _volWheelRunning;
    private List<string> _failedHotkeys = new();
    private static bool _configWasQuarantined;

    public MainWindow()
    {
        InitializeComponent();
        _guardTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(75) };
        _guardTimer.Tick += OnGuardTick;

        _dragTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _dragTimer.Tick += OnDragTick;

        _marqueeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(66) };
        _marqueeTimer.Tick += OnMarqueeTick;

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            FlushPendingSaves();
        };

        _zOrderTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(24) };
        _zOrderTimer.Tick += OnZOrderTick;

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _engine.SetExternalSleep(true);
            return;
        }
        if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.RemoteConnect || e.Reason == SessionSwitchReason.ConsoleConnect)
        {
            Dispatcher.BeginInvoke(() =>
            {
                _cachedMonTrayHwnd = IntPtr.Zero;
                UpdateCachedDpi();
                RefreshMonitorCache(force: true);
                InstallTaskbarHook();
                _engine.HandlePowerResume();
                StartVSyncBurst(600);
                SyncWithTaskbar(forceShow: true);
            });
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _cachedMonTrayHwnd = IntPtr.Zero;
            _uiaMetrics = null;
            _lastValidLeft = null;
            _lastPhysX = int.MinValue;
            _lastPhysY = int.MinValue;
            _zOrderDirty = true;
            UpdateCachedDpi();
            RefreshMonitorCache(force: true);
            if (_userHidden || _fullscreenHidden || (_settings.Performance.HideOnFullscreen && IsRealFullscreenActive()))
                return;
            StartVSyncBurst(600);
            SyncWithTaskbar(forceShow: true);
        });
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        UpdateCachedDpi();
        if (_hwnd != IntPtr.Zero)
        {
            int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
            SetWindowLong(_hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            int excludeFromPeek = 1;
            DwmSetWindowAttribute(_hwnd, DWMWA_EXCLUDED_FROM_PEEK, ref excludeFromPeek, sizeof(int));
            _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");
            Guid displayGuid = GUID_CONSOLE_DISPLAY_STATE;
            _powerNotifyHandle = RegisterPowerSettingNotification(_hwnd, ref displayGuid, DEVICE_NOTIFY_WINDOW_HANDLE);
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _dpiScaleX = newDpi.DpiScaleX > 0 ? newDpi.DpiScaleX : 1.0;
        _dpiScaleY = newDpi.DpiScaleY > 0 ? newDpi.DpiScaleY : 1.0;
        RefreshMonitorCache(_trayHwnd, force: true);
        SyncWithTaskbar(forceShow: false);
    }

    private void UpdateCachedDpi()
    {
        try
        {
            IntPtr dpiTarget = (_trayHwnd != IntPtr.Zero && IsWindow(_trayHwnd))
                ? _trayHwnd
                : _hwnd;
            if (dpiTarget != IntPtr.Zero)
            {
                uint winDpi = GetDpiForWindow(dpiTarget);
                if (winDpi >= 72 && winDpi <= 480)
                {
                    _dpiScaleX = winDpi / 96.0;
                    _dpiScaleY = _dpiScaleX;
                    return;
                }
            }
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            if (dpi.DpiScaleX > 0) _dpiScaleX = dpi.DpiScaleX;
            if (dpi.DpiScaleY > 0) _dpiScaleY = dpi.DpiScaleY;
        }
        catch { }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLOSE)
        {
            _isExplicitShutdown = true;
            PrepareForShutdown();
        }
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(MA_NOACTIVATE);
        }
        if (App.ShowExistingMessage != 0 && msg == App.ShowExistingMessage)
        {
            _userHidden = false;
            _animInitialized = false;
            SetClickThrough(false);
            SyncWithTaskbar(forceShow: true);
            handled = true;
            return IntPtr.Zero;
        }
        if (msg == WM_HOTKEY)
        {
            HandleHotkeyCommand(wParam.ToInt32());
            handled = true;
            return IntPtr.Zero;
        }
        if (msg == WM_POWERBROADCAST)
        {
            int wp = wParam.ToInt32();
            if (wp == PBT_APMSUSPEND)
            {
                _engine.SetExternalSleep(true);
            }
            else if (wp == PBT_APMRESUMESUSPEND || wp == PBT_APMRESUMEAUTOMATIC)
            {
                _displayOff = false;
                ApplyPowerEcoState();
                _engine.HandlePowerResume();
                Dispatcher.BeginInvoke(() =>
                {
                    _cachedMonTrayHwnd = IntPtr.Zero;
                    UpdateCachedDpi();
                    RefreshMonitorCache(force: true);
                    InstallTaskbarHook();
                    StartVSyncBurst(600);
                    SyncWithTaskbar(forceShow: true);
                });
            }
            else if (wp == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero)
            {
                var pbs = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(lParam);
                if (pbs.PowerSetting == GUID_CONSOLE_DISPLAY_STATE && pbs.DataLength >= 1)
                {
                    _displayOff = pbs.Data == 0;
                    ApplyPowerEcoState();
                }
            }
            else if (wp == PBT_APMPOWERSTATUSCHANGE)
            {
                ApplyPowerEcoState();
            }
        }
        if (msg == WM_DPICHANGED)
        {
            Dispatcher.BeginInvoke(() =>
            {
                _cachedMonTrayHwnd = IntPtr.Zero;
                _uiaMetrics = null;
                _lastValidLeft = null;
                _lastPhysX = int.MinValue;
                _lastPhysY = int.MinValue;
                _zOrderDirty = true;
                UpdateCachedDpi();
                RefreshMonitorCache(force: true);
                if (!_userHidden && !_fullscreenHidden)
                {
                    StartVSyncBurst(600);
                    SyncWithTaskbar(forceShow: true);
                }
            });
        }
        if (msg == WM_SETTINGCHANGE)
        {
            _lastAutoHideQueryTicks = 0;
            _cachedTaskbarLeftAligned = null;
            _zOrderDirty = true;
            if (string.Equals(_settings.TaskbarTheme, "auto", StringComparison.OrdinalIgnoreCase))
            {
                string? param = lParam != IntPtr.Zero ? Marshal.PtrToStringUni(lParam) : null;
                if (param is null || string.Equals(param, "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        ApplyVisualSettings();
                        _settingsWindow?.RefreshTheme(_settings);
                    });
                }
            }
        }
        if (msg == WM_TRAYICON)
        {
            int ev = unchecked((int)(lParam.ToInt64() & 0xFFFF));
            if (ev == WM_LBUTTONDBLCLK)
            {
                _traySingleClickTimer?.Stop();
                if (_settings.TrayDoubleClickAction is not (null or "" or "off"))
                {
                    _suppressTraySingleClickUp = true;
                    ExecuteTrayAction(_settings.TrayDoubleClickAction);
                }
                handled = true;
            }
            else if (ev == WM_LBUTTONUP)
            {
                if (_suppressTraySingleClickUp)
                {
                    _suppressTraySingleClickUp = false;
                }
                else
                {
                    string singleAction = string.IsNullOrWhiteSpace(_settings.TrayClickAction) ? "toggle-widget" : _settings.TrayClickAction;
                    if (singleAction != "off")
                    {
                        if (_settings.TrayDoubleClickAction is null or "" or "off")
                        {
                            ExecuteTrayAction(singleAction);
                        }
                        else
                        {
                            int dblMs = Math.Clamp((int)GetDoubleClickTime(), 200, 600);
                            _traySingleClickTimer ??= new DispatcherTimer();
                            _traySingleClickTimer.Interval = TimeSpan.FromMilliseconds(dblMs);
                            _traySingleClickTimer.Stop();
                            _traySingleClickTimer.Tick -= OnTraySingleClickTimerTick;
                            _traySingleClickTimer.Tick += OnTraySingleClickTimerTick;
                            _traySingleClickTimer.Start();
                        }
                    }
                }
                handled = true;
            }
            else if (ev == WM_RBUTTONUP || ev == WM_CONTEXTMENU)
            {
                long now = Environment.TickCount64;
                if (now - _lastTrayMenuTicks >= 150)
                {
                    _lastTrayMenuTicks = now;
                    ShowContextMenu(fromTray: true);
                }
                handled = true;
            }
        }
        else if (_taskbarCreatedMsg != 0 && msg == _taskbarCreatedMsg)
        {
            _trayAdded = false;
            _lastSentTooltip = "";
            _zOrderDirty = true;
            _uiaMetrics = null;
            _lastValidLeft = null;
            _autoCompactForSpace = false;
            AddOrUpdateTrayIcon();
            InstallTaskbarHook();
            SyncWithTaskbar(forceShow: true);
            PrimeOverlayZOrderAfterReveal();
        }
        return IntPtr.Zero;
    }

    public static bool ResolveIsLightTheme(string? setting)
    {
        if (string.Equals(setting, "light", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(setting, "dark", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false);
            if (key?.GetValue("SystemUsesLightTheme") is int sysVal)
                return sysVal != 0;
            if (key?.GetValue("AppsUseLightTheme") is int appVal)
                return appVal != 0;
        }
        catch (Exception ex) { AppLog.Write($"ResolveIsLightTheme failed: {ex.Message}"); }
        return false;
    }

    private static bool? _cachedTaskbarLeftAligned;

    public static bool ResolveIsTaskbarLeftAligned()
    {
        if (_cachedTaskbarLeftAligned.HasValue)
            return _cachedTaskbarLeftAligned.Value;
        bool left = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", false);
            if (key?.GetValue("TaskbarAl") is int alignVal)
                left = alignVal == 0;
        }
        catch (Exception ex) { AppLog.Write($"ResolveIsTaskbarLeftAligned failed: {ex.Message}"); }
        _cachedTaskbarLeftAligned = left;
        return left;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var loadedPresets = LoadJsonWithRecovery<List<VisualizerPreset>>(
                _presetsPath, "PulseBar.presets.json", "presets.json", out _presetsReadBlocked);
            _presets = SettingsSanitizer.SanitizePresets(loadedPresets);

            var loadedSettings = LoadJsonWithRecovery<WidgetSettings>(
                _settingsPath, "PulseBar.settings.json", "settings.json", out _settingsReadBlocked);
            _settings = SettingsSanitizer.SanitizeSettings(loadedSettings, _presets);

            RefreshAutoStartIfRelocated();
            Icon = LoadWindowIcon();

            // Resolve taskbar, DPI, monitor bounds, and resting taskbar height before first layout/placement
            InstallTaskbarHook();
            UpdateCachedDpi();
            RefreshMonitorCache(_trayHwnd, force: true);
            MeasureRestingTaskbarHeightDip();

            ApplyVisualSettings();
            UpdateLayout();
            RegisterConfiguredHotkeys();
            ApplyPowerEcoState();
            InitializeTrayIcon();

            // Slot PulseBar right above Shell_TrayWnd (below Start / Win+A) before cold-start UIAutomation runs
            EnsureTopmostAboveTaskbar(force: true);

            await RefreshTaskbarMetricsAsync();

            SyncWithTaskbar(forceShow: true);
            PrimeOverlayZOrderAfterReveal();

            var (readyX, readyY) = GetWidgetScreenOriginDip();
            AppLog.Write($"Window ready: Left={readyX:F0}, Top={readyY:F0}, Width={ActualWidth:F0}, Host=overlay, DockSlot={_settings.DockSlot}, Aesthetic={_settings.Aesthetic}");

            if (_configWasQuarantined)
            {
                _configWasQuarantined = false;
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                    MessageBox.Show(
                        "PulseBar detected a corrupted configuration file, backed it up in %LOCALAPPDATA%\\PulseBar\\, and restored defaults.",
                        "PulseBar",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information));
            }

            _guardTimer.Start();
            Visualizer.BassEnergySampled += OnBassEnergySampled;
            _engine.ActiveTrackChanged += OnTrackChanged;
            _engine.OutputDeviceChanged += OnOutputDeviceChanged;
            await _engine.InitializeAsync(_settings);
            AppLog.Write("MediaAudioEngine initialized.");
        }
        catch (Exception ex)
        {
            Opacity = 1.0;
            AppLog.WriteError("OnLoaded", ex);
            MessageBox.Show(
                "PulseBar could not finish initializing. Details were written to %LOCALAPPDATA%\\PulseBar\\pulsebar-error.log.",
                "PulseBar Startup Error",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private static readonly JsonSerializerOptions LenientJsonOptions = new()
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private static T? LoadJsonWithRecovery<T>(string primaryPath, string embeddedResourceName, string label, out bool readBlocked) where T : class
    {
        readBlocked = false;
        if (File.Exists(primaryPath))
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    string raw = File.ReadAllText(primaryPath);
                    if (!string.IsNullOrWhiteSpace(raw))
                    {
                        T? parsed = JsonSerializer.Deserialize<T>(raw, LenientJsonOptions);
                        if (parsed is not null)
                            return parsed;
                    }
                    QuarantineCorruptFile(primaryPath, $"{label} was empty or null");
                    break;
                }
                catch (JsonException ex)
                {
                    QuarantineCorruptFile(primaryPath, $"{label} parse failed: {ex.Message}");
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt < 2)
                    {
                        Thread.Sleep(40);
                        continue;
                    }
                    readBlocked = true;
                    AppLog.WriteError($"LoadJsonWithRecovery({label}) temporary read failure; keeping file untouched", ex);
                    break;
                }
                catch (Exception ex)
                {
                    readBlocked = true;
                    AppLog.WriteError($"LoadJsonWithRecovery({label}) read failed; keeping file untouched", ex);
                    break;
                }
            }
        }

        try
        {
            string? embedded = ReadEmbeddedText(embeddedResourceName);
            if (!string.IsNullOrWhiteSpace(embedded))
                return JsonSerializer.Deserialize<T>(embedded, LenientJsonOptions);
        }
        catch (Exception ex)
        {
            AppLog.WriteError($"LoadEmbedded({label})", ex);
        }
        return null;
    }

    private static void QuarantineCorruptFile(string path, string reason)
    {
        AppLog.WriteError($"Corrupt config quarantined ({path}): {reason}");
        _configWasQuarantined = true;
        try
        {
            string corruptPath = path + ".corrupt";
            if (File.Exists(corruptPath))
                corruptPath = $"{path}.{DateTime.Now:yyyyMMddHHmmss}.corrupt";
            File.Move(path, corruptPath, overwrite: false);
        }
        catch (Exception ex)
        {
            AppLog.WriteError($"QuarantineMove({path})", ex);
        }
    }

    private void StopTimersAndTray()
    {
        try { _guardTimer.Stop(); } catch { }
        try { _dragTimer.Stop(); } catch { }
        try { _marqueeTimer.Stop(); } catch { }
        try { _saveTimer.Stop(); } catch { }
        try { _zOrderTimer.Stop(); } catch { }
        try { _singleClickTimer?.Stop(); } catch { }
        try { _traySingleClickTimer?.Stop(); } catch { }
        FlushPendingSaves(synchronous: true);
        try { RemoveTrayIcon(); } catch { }
    }

    public void PrepareForShutdown()
    {
        if (_preparedForShutdown) return;
        _preparedForShutdown = true;
        _isExplicitShutdown = true;
        StopTimersAndTray();
    }

    private async void OnPrevClick(object sender, RoutedEventArgs e)
    {
        try { await _engine.PreviousTrackAsync(); } catch (Exception ex) { AppLog.WriteError("OnPrevClick", ex); }
    }
    private async void OnPlayPauseClick(object sender, RoutedEventArgs e)
    {
        try { await _engine.TogglePlayPauseAsync(); } catch (Exception ex) { AppLog.WriteError("OnPlayPauseClick", ex); }
    }
    private async void OnNextClick(object sender, RoutedEventArgs e)
    {
        try { await _engine.NextTrackAsync(); } catch (Exception ex) { AppLog.WriteError("OnNextClick", ex); }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        bool ownerTrayGone = _ownerTrayHwnd != IntPtr.Zero && !IsWindow(_ownerTrayHwnd);
        bool diedWithTaskbar = !_isExplicitShutdown && ownerTrayGone;
        _isExplicitShutdown = true;
        if (diedWithTaskbar)
            StopTimersAndTray();
        else
            PrepareForShutdown();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        Visualizer.BassEnergySampled -= OnBassEnergySampled;
        Visualizer.SetHostVisible(false);
        _engine.ActiveTrackChanged -= OnTrackChanged;
        _engine.OutputDeviceChanged -= OnOutputDeviceChanged;
        if (_hwnd != IntPtr.Zero)
        {
            HwndSource.FromHwnd(_hwnd)?.RemoveHook(WndProc);
            for (int id = 9001; id <= 9007; id++)
                UnregisterHotKey(_hwnd, id);
        }
        if (_powerNotifyHandle != IntPtr.Zero)
        {
            UnregisterPowerSettingNotification(_powerNotifyHandle);
            _powerNotifyHandle = IntPtr.Zero;
        }
        if (_vsyncHooked)
        {
            _vsyncHooked = false;
            CompositionTarget.Rendering -= OnVSyncRendering;
        }
        if (_winEventHook != IntPtr.Zero)
        {
            UnhookWinEvent(_winEventHook);
            _winEventHook = IntPtr.Zero;
        }
        if (_fgEventHook != IntPtr.Zero)
        {
            UnhookWinEvent(_fgEventHook);
            _fgEventHook = IntPtr.Zero;
        }
        if (_shellPopupHook != IntPtr.Zero)
        {
            UnhookWinEvent(_shellPopupHook);
            _shellPopupHook = IntPtr.Zero;
        }
        _flyoutWindow?.Close();
        _contextMenuWindow?.Close();
        _settingsWindow?.Close();
        _engine.Dispose();
        if (_trayHIcon != IntPtr.Zero)
        {
            DestroyIcon(_trayHIcon);
            _trayHIcon = IntPtr.Zero;
        }
        if (diedWithTaskbar)
            App.ScheduleHostRecreate();
        else if (!Application.Current.Dispatcher.HasShutdownStarted)
            Application.Current.Shutdown();
    }

    private static string? ReadEmbeddedText(string resourceName)
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            if (stream is null) return null;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? _cachedWindowIcon;

    public static ImageSource? LoadWindowIcon()
    {
        if (_cachedWindowIcon is not null)
            return _cachedWindowIcon;

        try
        {
            string icoPath = Path.Combine(AppContext.BaseDirectory, "PulseBar.ico");
            if (File.Exists(icoPath))
            {
                var frame = BitmapFrame.Create(new Uri(icoPath, UriKind.Absolute), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                frame.Freeze();
                _cachedWindowIcon = frame;
                return frame;
            }

            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PulseBar.ico");
            if (stream is not null)
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count > 0)
                {
                    var frame = decoder.Frames[0];
                    frame.Freeze();
                    _cachedWindowIcon = frame;
                    return frame;
                }
            }

            byte[] bgra = BuildEqualizerPixels(32);
            var src = BitmapSource.Create(32, 32, 96, 96, PixelFormats.Bgra32, null, bgra, 32 * 4);
            src.Freeze();
            _cachedWindowIcon = src;
            return src;
        }
        catch
        {
            return null;
        }
    }

    private static IntPtr CreateTrayIconHandle()
    {
        try
        {
            string icoPath = Path.Combine(AppContext.BaseDirectory, "PulseBar.ico");
            if (File.Exists(icoPath))
            {
                IntPtr loaded = LoadImageW(IntPtr.Zero, icoPath, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
                if (loaded != IntPtr.Zero) return loaded;
            }
        }
        catch (Exception ex) { AppLog.Write($"LoadWindowIcon file failed: {ex.Message}"); }

        const int size = 16;
        byte[] bgra = null!;
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("PulseBar.ico");
            if (stream is not null)
            {
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = decoder.Frames.FirstOrDefault(f => f.PixelWidth == size) ?? decoder.Frames.FirstOrDefault();
                if (frame is not null)
                {
                    BitmapSource scaled = (frame.PixelWidth != size || frame.PixelHeight != size)
                        ? new TransformedBitmap(frame, new ScaleTransform((double)size / frame.PixelWidth, (double)size / frame.PixelHeight))
                        : frame;
                    var formatted = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
                    bgra = new byte[size * size * 4];
                    formatted.CopyPixels(bgra, size * 4, 0);
                }
            }
        }
        catch (Exception ex) { AppLog.Write($"LoadWindowIcon resource failed: {ex.Message}"); }

        bgra ??= BuildEqualizerPixels(size);
        byte[] mask = new byte[size * size / 8];
        IntPtr hColor = CreateBitmap(size, size, 1, 32, bgra);
        IntPtr hMask = CreateBitmap(size, size, 1, 1, mask);
        try
        {
            var info = new ICONINFO { fIcon = true, hbmColor = hColor, hbmMask = hMask };
            return CreateIconIndirect(ref info);
        }
        finally
        {
            if (hColor != IntPtr.Zero) DeleteObject(hColor);
            if (hMask != IntPtr.Zero) DeleteObject(hMask);
        }
    }

    private static byte[] BuildEqualizerPixels(int size)
    {
        byte[] buf = new byte[size * size * 4];
        int s = Math.Max(1, size / 16);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int idx = (y * size + x) * 4;
                if (x >= s && x < size - s && y >= s && y < size - s)
                {
                    bool bar1 = x >= 2 * s && x < 5 * s && y >= 7 * s && y < 14 * s;
                    bool bar2 = x >= 6 * s && x < 9 * s && y >= 3 * s && y < 14 * s;
                    bool bar3 = x >= 10 * s && x < 13 * s && y >= 5 * s && y < 14 * s;
                    if (bar2)
                    {
                        buf[idx] = 248; buf[idx + 1] = 189; buf[idx + 2] = 56; buf[idx + 3] = 255;
                    }
                    else if (bar1 || bar3)
                    {
                        buf[idx] = 246; buf[idx + 1] = 130; buf[idx + 2] = 59; buf[idx + 3] = 255;
                    }
                    else
                    {
                        buf[idx] = 38; buf[idx + 1] = 23; buf[idx + 2] = 16; buf[idx + 3] = 255;
                    }
                }
            }
        }
        return buf;
    }
}
