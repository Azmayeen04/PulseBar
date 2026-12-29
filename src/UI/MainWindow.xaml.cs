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
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const int WS_VISIBLE = 0x10000000;
    private const int WS_CHILD = 0x40000000;
    private const int WS_CLIPSIBLINGS = 0x04000000;
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_CAPTION = 0x00C00000;
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_NOOWNERZORDER = 0x0200;
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MENUPOPUPSTART = 0x0006;
    private const uint EVENT_SYSTEM_MENUPOPUPEND = 0x0007;
    private const uint EVENT_SYSTEM_CAPTUREEND = 0x0009;
    private const uint EVENT_OBJECT_CREATE = 0x8000;
    private const uint EVENT_OBJECT_DESTROY = 0x8001;
    private const uint EVENT_OBJECT_SHOW = 0x8002;
    private const uint EVENT_OBJECT_HIDE = 0x8003;
    private const uint EVENT_OBJECT_REORDER = 0x8004;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    private const int DWMWA_EXCLUDED_FROM_PEEK = 12;
    private const int DWMWA_CLOAKED = 14;

    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const int MA_NOACTIVATE = 3;
    private const int WM_HOTKEY = 0x0312;
    private const int WM_DPICHANGED = 0x02E0;
    private const int WM_POWERBROADCAST = 0x0218;
    private const int PBT_APMSUSPEND = 0x0004;
    private const int PBT_APMRESUMESUSPEND = 0x0007;
    private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
    private const int PBT_APMPOWERSTATUSCHANGE = 0x000A;
    private const int PBT_POWERSETTINGCHANGE = 0x8013;
    private const uint DEVICE_NOTIFY_WINDOW_HANDLE = 0x00000000;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint MONITORINFOF_PRIMARY = 1;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const uint MOD_NOREPEAT = 0x4000;
    private static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new("6fe69556-704a-47a0-8f24-c28d936fda47");

    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_CONTEXTMENU = 0x007B;
    private const int WM_TRAYICON = 0x8001;

    private const int NIM_ADD = 0x00000000;
    private const int NIM_MODIFY = 0x00000001;
    private const int NIM_DELETE = 0x00000002;
    private const int NIF_MESSAGE = 0x00000001;
    private const int NIF_ICON = 0x00000002;
    private const int NIF_TIP = 0x00000004;

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;

    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private static readonly IntPtr HWND_BOTTOM = new(1);

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POWERBROADCAST_SETTING
    {
        public Guid PowerSetting;
        public int DataLength;
        public byte Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    private sealed record TaskbarLayoutMetrics(
        double StartLeft,
        double StartRight,
        double StartMidOffsetY,
        double FirstAppLeft,
        double TrayLeft,
        bool HasStart,
        bool HasFirstApp,
        bool HasTray,
        double WidgetsRight = 0,
        double LastAppRight = 0,
        double ClusterRight = 0,
        bool HasWidgets = false,
        bool HasLastApp = false
    );

    private const uint GW_HWNDPREV = 3;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr hWndParent, IntPtr hWndChildAfter, string lpszClass, string? lpszWindow);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    private const int GWL_HWNDPARENT = -8;
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    [DllImport("user32.dll", EntryPoint = "SetWindowLong")] private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr hWndParent, IntPtr hWnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);
    private const int VK_LBUTTON = 0x01;
    private const int VK_RBUTTON = 0x02;
    private const int VK_MENU = 0x12;
    private const int SM_SWAPBUTTON = 23;

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hWinEventHook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessageW(string lpString);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint cPlanes, uint cBitsPerPel, byte[] lpvBits);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    private const uint ABM_GETSTATE = 0x00000004;
    private const uint ABS_AUTOHIDE = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(int dwMessage, ref NOTIFYICONDATAW lpData);
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int pquns);
    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid PowerSettingGuid, uint Flags);
    [DllImport("user32.dll")] private static extern bool UnregisterPowerSettingNotification(IntPtr Handle);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    private readonly MediaAudioEngine _engine = new();
    private readonly DispatcherTimer _guardTimer;
    private readonly DispatcherTimer _dragTimer;
    private readonly DispatcherTimer _marqueeTimer;
    private readonly DispatcherTimer _saveTimer;
    private static readonly string _appDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PulseBar");
    private readonly string _settingsPath = Path.Combine(_appDataDir, "settings.json");
    private readonly string _presetsPath = Path.Combine(_appDataDir, "presets.json");
    private static readonly object _diskWriteLock = new();
    private static readonly JsonSerializerOptions _writeJsonOptions = new() { WriteIndented = true };
    private bool _pendingSaveSettings;
    private bool _pendingSavePresets;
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
    private bool _isEmbeddedInTaskbar;
    private bool _wasEmbeddedForRecovery;
    private IntPtr _embeddedParentHwnd;
    private bool _embedFailedForCurrentTray;
    private int _embedEjectCount;
    private bool _isPillHovered;
    private bool _autoCompactForSpace;
    private double _lastFullPillWidth;
    private long _lastUiaRefreshTicks;
    private bool _uiaRefreshQueued;
    private Brush _attachedHoverBgBrush = Brushes.Transparent;
    private string _hostStatusReason = "Overlay (Recommended)";
    private long _lastProgressRefreshTicks;
    private double _progressBasePosSec;
    private double _progressDurSec;
    private long _progressSampleTicks;
    private int _progressQueryRunning;
    private int _progressQuerySeq;
    private long _manualRevealUntilTicks;
    private SolidColorBrush _progressAccentBrush = CreateFrozenBrush(Color.FromRgb(59, 130, 246));
    private readonly SolidColorBrush _progressTrackDarkBrush = CreateFrozenBrush(Color.FromArgb(0x24, 255, 255, 255));
    private readonly SolidColorBrush _progressTrackLightBrush = CreateFrozenBrush(Color.FromArgb(0x24, 15, 23, 42));
    private bool _zOrderDirty = true;
    private long _lastZOrderSafetyTicks;
    private int _lastGuardIntervalMs = 75;
    private bool _isExplicitShutdown;
    private int _savedWinStyle;
    private int _savedWinExStyle;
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

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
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
            IntPtr dpiTarget = (_isEmbeddedInTaskbar && _trayHwnd != IntPtr.Zero && IsWindow(_trayHwnd))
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
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(MA_NOACTIVATE);
        }
        if (msg == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero && _isEmbeddedInTaskbar && !_userHidden && !_fullscreenHidden && !_isOffscreenHidden && _targetOpacity > 0.05)
        {
            var wp = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((wp.flags & SWP_NOZORDER) == 0 && wp.hwndInsertAfter == HWND_BOTTOM)
            {
                wp.hwndInsertAfter = HWND_TOP;
                Marshal.StructureToPtr(wp, lParam, false);
            }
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
            if (ev == WM_LBUTTONUP)
            {
                ToggleVisibility();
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
            if (!App.ForceOverlayFallback)
            {
                _embedFailedForCurrentTray = false;
                _embedEjectCount = 0;
            }
            _zOrderDirty = true;
            _uiaMetrics = null;
            _lastValidLeft = null;
            _autoCompactForSpace = false;
            AddOrUpdateTrayIcon();
            InstallTaskbarHook();
            if (ShouldUseEmbeddedHost())
                TryAttachToTaskbar();
            else
                DetachFromTaskbar();
            StartVSyncBurst(800);
            SyncWithTaskbar(forceShow: true);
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

    public static bool ResolveIsTaskbarLeftAligned()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", false);
            if (key?.GetValue("TaskbarAl") is int alignVal)
                return alignVal == 0;
        }
        catch (Exception ex) { AppLog.Write($"ResolveIsTaskbarLeftAligned failed: {ex.Message}"); }
        return false;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var loadedSettings = LoadJsonWithRecovery<WidgetSettings>(
                _settingsPath, "PulseBar.settings.json", "settings.json");
            _settings = loadedSettings ?? new WidgetSettings();
            _settings = _settings with
            {
                Performance = _settings.Performance ?? new PerformanceConfig(),
                TrayMenu = _settings.TrayMenu ?? new TrayMenuConfig(),
                Hotkeys = _settings.Hotkeys ?? new HotkeyConfig(),
                AppRules = _settings.AppRules ?? new List<SmtcAppRule>(),
            };

            _presets = LoadJsonWithRecovery<List<VisualizerPreset>>(
                _presetsPath, "PulseBar.presets.json", "presets.json") ?? new List<VisualizerPreset>();
            if (_presets.Count == 0)
                _presets.Add(new VisualizerPreset());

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

            await RefreshTaskbarMetricsAsync();

            if (ShouldUseEmbeddedHost())
                TryAttachToTaskbar();

            SyncWithTaskbar(forceShow: true);

            var (readyX, readyY) = GetWidgetScreenOriginDip();
            AppLog.Write($"Window ready: Left={readyX:F0}, Top={readyY:F0}, Width={ActualWidth:F0}, Host={(_isEmbeddedInTaskbar ? "embedded" : "overlay")}, DockSlot={_settings.DockSlot}, Aesthetic={_settings.Aesthetic}");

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

    private static T? LoadJsonWithRecovery<T>(string primaryPath, string embeddedResourceName, string label) where T : class
    {
        if (File.Exists(primaryPath))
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
            }
            catch (Exception ex)
            {
                QuarantineCorruptFile(primaryPath, $"{label} parse failed: {ex.Message}");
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

    private IntPtr ResolveTargetTaskbar()
    {
        string mode = _settings.TargetMonitor ?? "primary";
        IntPtr primary = FindWindow("Shell_TrayWnd", null);
        if (mode == "primary") return primary;

        var taskbars = new List<IntPtr>();
        if (primary != IntPtr.Zero)
            taskbars.Add(primary);
        IntPtr secondary = IntPtr.Zero;
        while ((secondary = FindWindowExW(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            taskbars.Add(secondary);

        if (mode == "cursor" && GetCursorPos(out POINT pt))
        {
            IntPtr cursorMon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
            foreach (var tb in taskbars)
            {
                if (MonitorFromWindow(tb, MONITOR_DEFAULTTONEAREST) == cursorMon)
                    return tb;
            }
        }
        else if (mode == "secondary")
        {
            foreach (var tb in taskbars)
            {
                IntPtr mon = MonitorFromWindow(tb, MONITOR_DEFAULTTONEAREST);
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfoW(mon, ref mi) && (mi.dwFlags & MONITORINFOF_PRIMARY) == 0)
                    return tb;
            }
        }
        return primary;
    }

    private (double Left, double Top, double Right, double Bottom, double WorkLeft) GetMonitorBoundsDip(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero && hwnd == _cachedMonTrayHwnd)
            return _cachedMonDip;
        RefreshMonitorCache(hwnd, force: true);
        return _cachedMonDip;
    }

    private (int Left, int Top, int Right, int Bottom) GetMonitorBoundsPhys(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero && hwnd == _cachedMonTrayHwnd)
            return _cachedMonPhys;
        RefreshMonitorCache(hwnd, force: true);
        return _cachedMonPhys;
    }

    private void RefreshMonitorCache(bool force = false) => RefreshMonitorCache(_trayHwnd, force);

    private void RefreshMonitorCache(IntPtr hwnd, bool force)
    {
        if (!force && hwnd != IntPtr.Zero && hwnd == _cachedMonTrayHwnd)
            return;

        if (hwnd != IntPtr.Zero)
        {
            IntPtr mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(mon, ref mi))
            {
                _cachedMonTrayHwnd = hwnd;
                _cachedMonPhys = (mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom);
                _cachedMonDip = (
                    mi.rcMonitor.Left / _dpiScaleX,
                    mi.rcMonitor.Top / _dpiScaleY,
                    mi.rcMonitor.Right / _dpiScaleX,
                    mi.rcMonitor.Bottom / _dpiScaleY,
                    mi.rcWork.Left / _dpiScaleX
                );
                return;
            }
        }

        var wa = SystemParameters.WorkArea;
        _cachedMonTrayHwnd = hwnd;
        _cachedMonDip = (0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight, wa.Left);
        _cachedMonPhys = (
            0,
            0,
            (int)Math.Round(SystemParameters.PrimaryScreenWidth * _dpiScaleX),
            (int)Math.Round(SystemParameters.PrimaryScreenHeight * _dpiScaleY)
        );
    }

    private void SetClickThrough(bool clickThrough)
    {
        if (_hwnd == IntPtr.Zero || _isClickThrough == clickThrough) return;
        _isClickThrough = clickThrough;
        int exStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
        int next = clickThrough ? (exStyle | WS_EX_TRANSPARENT) : (exStyle & ~WS_EX_TRANSPARENT);
        SetWindowLong(_hwnd, GWL_EXSTYLE, next);
    }

    private void InstallTaskbarHook()
    {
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

        _trayHwnd = ResolveTargetTaskbar();
        if (_trayHwnd == IntPtr.Zero) return;

        UpdateCachedDpi();
        RefreshMonitorCache(_trayHwnd, force: true);
        SyncTrayOwner();
        _bridgeHwnd = FindWindowExW(_trayHwnd, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null);
        _rebarHwnd = FindWindowExW(_trayHwnd, IntPtr.Zero, "ReBarWindow32", null);
        _notifyHwnd = FindWindowExW(_trayHwnd, IntPtr.Zero, "TrayNotifyWnd", null);

        GetWindowThreadProcessId(_trayHwnd, out uint explorerPid);
        if (explorerPid == 0) return;

        _winEventDelegate ??= OnWinEvent;
        _winEventHook = SetWinEventHook(
            EVENT_OBJECT_CREATE,
            EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero,
            _winEventDelegate,
            explorerPid,
            0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _fgEventHook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND,
            EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _shellPopupHook = SetWinEventHook(
            EVENT_SYSTEM_MENUPOPUPSTART,
            EVENT_SYSTEM_CAPTUREEND,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _lastAutoHideQueryTicks = 0;
        _lastTrayTopPhys = int.MinValue;
        _lastTrayBottomPhys = int.MinValue;
        _lastBridgeTopPhys = int.MinValue;
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_inWinEvent || _isDragging || _userHidden || idObject != 0)
            return;

        if (eventType != EVENT_SYSTEM_FOREGROUND &&
            eventType != EVENT_SYSTEM_MENUPOPUPSTART &&
            eventType != EVENT_SYSTEM_MENUPOPUPEND &&
            eventType != EVENT_SYSTEM_CAPTUREEND &&
            eventType != EVENT_OBJECT_LOCATIONCHANGE &&
            eventType != EVENT_OBJECT_SHOW &&
            eventType != EVENT_OBJECT_HIDE &&
            eventType != EVENT_OBJECT_CREATE &&
            eventType != EVENT_OBJECT_DESTROY)
            return;

        _inWinEvent = true;
        try
        {
            if (eventType == EVENT_SYSTEM_MENUPOPUPSTART)
            {
                return;
            }
            if (eventType is EVENT_SYSTEM_MENUPOPUPEND or EVENT_SYSTEM_CAPTUREEND)
            {
                _shellSettleUntilTicks = Environment.TickCount64 + 80;
                if (!_fullscreenHidden && !_isOffscreenHidden && _targetOpacity > 0.05)
                    _zOrderDirty = true;
                return;
            }
            if (eventType == EVENT_SYSTEM_FOREGROUND)
            {
                if (_fullscreenHidden)
                {
                    bool shellOverFs = IsAnyShellPopupForeground() && (_wasTrayHidden || IsTaskbarAutoHideEnabled());
                    if (!_settings.Performance.HideOnFullscreen || (!shellOverFs && !IsRealFullscreenActive()))
                        ExitFullscreenHidden();
                    return;
                }
                if (_settings.Performance.HideOnFullscreen && IsRealFullscreenActive() &&
                    _flyoutWindow is not { IsVisible: true } && _contextMenuWindow is not { IsVisible: true })
                {
                    EnterFullscreenHidden();
                    return;
                }
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero)
                {
                    GetWindowThreadProcessId(fg, out uint fgPid);
                    if (fgPid == _ownPid) return;
                }
                if (!_isOffscreenHidden && _targetOpacity > 0.05 && !IsAltTabOrShellOverlayActive())
                {
                    _shellSettleUntilTicks = Environment.TickCount64 + 80;
                    _zOrderDirty = true;
                }
                return;
            }
            if (_fullscreenHidden)
                return;

            bool isTrayWindow = hwnd == _trayHwnd ||
                (_bridgeHwnd != IntPtr.Zero && hwnd == _bridgeHwnd) ||
                (_rebarHwnd != IntPtr.Zero && hwnd == _rebarHwnd) ||
                (_notifyHwnd != IntPtr.Zero && hwnd == _notifyHwnd);
            bool isChildOfTray = false;
            if (!isTrayWindow && _trayHwnd != IntPtr.Zero)
            {
                if (_settings.AutoHideWithTaskbar || eventType is EVENT_OBJECT_CREATE or EVENT_OBJECT_DESTROY)
                    isChildOfTray = IsChild(_trayHwnd, hwnd);
            }
            if (eventType is EVENT_OBJECT_CREATE or EVENT_OBJECT_DESTROY)
            {
                if ((isTrayWindow || isChildOfTray) && _settings.DockSlot != "manual")
                    _uiaRefreshQueued = true;
                return;
            }
            if (!isTrayWindow && !isChildOfTray)
                return;
            if (!_settings.AutoHideWithTaskbar && !isTrayWindow)
                return;

            if (eventType == EVENT_OBJECT_HIDE || eventType == EVENT_OBJECT_SHOW)
            {
                _zOrderDirty = true;
                RefreshTrayCloaked(force: true);
            }

            // Ignore noisy taskbar child LOCATIONCHANGE events (clock, tooltips, hover animations) unless tray/bridge geometry moved
            if (eventType == EVENT_OBJECT_LOCATIONCHANGE && !isTrayWindow)
            {
                bool moved = false;
                if (_trayHwnd != IntPtr.Zero && GetWindowRect(_trayHwnd, out RECT tr))
                {
                    if (tr.Top != _lastTrayTopPhys || tr.Bottom != _lastTrayBottomPhys)
                    {
                        _lastTrayTopPhys = tr.Top;
                        _lastTrayBottomPhys = tr.Bottom;
                        moved = true;
                    }
                }
                if (_bridgeHwnd != IntPtr.Zero && IsWindow(_bridgeHwnd) && GetWindowRect(_bridgeHwnd, out RECT br))
                {
                    if (br.Top != _lastBridgeTopPhys)
                    {
                        _lastBridgeTopPhys = br.Top;
                        moved = true;
                    }
                }
                if (!moved) return;
            }

            bool prevTrayHidden = _wasTrayHidden;
            ComputeTaskbarTargets();
            if (_settings.AutoHideWithTaskbar && _animInitialized && !_wasHoldingFlyout)
            {
                _animY = _targetY;
                _animOpacity = _targetOpacity;
                CommitWindowState(forceShow: false);
            }
            if (_settings.AutoHideWithTaskbar && (prevTrayHidden != _wasTrayHidden || _isTaskbarSliding))
                StartVSyncBurst(450);
        }
        catch { }
        finally
        {
            _inWinEvent = false;
        }
    }

    private void StartVSyncBurst(int durationMs)
    {
        long now = Environment.TickCount64;
        long target = now + durationMs;
        _zOrderDirty = true;
        if (target > _vsyncUntilTicks)
            _vsyncUntilTicks = target;

        if (!_vsyncHooked)
        {
            _lastVsyncTicks = now;
            _vsyncHooked = true;
            CompositionTarget.Rendering += OnVSyncRendering;
        }
    }

    private void OnVSyncRendering(object? sender, EventArgs e)
    {
        if (_isDragging || _userHidden || _fullscreenHidden)
        {
            if (_vsyncHooked)
            {
                _vsyncHooked = false;
                CompositionTarget.Rendering -= OnVSyncRendering;
            }
            return;
        }

        long now = Environment.TickCount64;
        double dt = Math.Clamp((now - _lastVsyncTicks) / 1000.0, 0.002, 0.05);
        _lastVsyncTicks = now;

        ComputeTaskbarTargets();
        bool animating = StepSmoothTransform(dt);
        bool watchingZOrder = now <= _zOrderWatchUntilTicks && !_isOffscreenHidden && _targetOpacity > 0.05;
        if (watchingZOrder)
            EnsureTopmostAboveTaskbar(force: false);

        if (_isTaskbarSliding && _vsyncUntilTicks < now + 180)
            _vsyncUntilTicks = now + 180;

        if (!animating && !_isTaskbarSliding && !watchingZOrder && now > _vsyncUntilTicks)
        {
            if (_vsyncHooked)
            {
                _vsyncHooked = false;
                CompositionTarget.Rendering -= OnVSyncRendering;
            }
        }
    }

    private void InitializeTrayIcon()
    {
        _trayHIcon = CreateTrayIconHandle();
        AddOrUpdateTrayIcon();
    }

    private void AddOrUpdateTrayIcon()
    {
        if (_hwnd == IntPtr.Zero || _trayHIcon == IntPtr.Zero) return;
        string tip = _trayTooltip.Length > 127 ? _trayTooltip[..127] : _trayTooltip;
        if (_trayAdded && string.Equals(tip, _lastSentTooltip, StringComparison.Ordinal))
            return;

        var data = new NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _trayHIcon,
            szTip = tip,
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
        };
        if (_trayAdded)
            Shell_NotifyIconW(NIM_MODIFY, ref data);
        else
            _trayAdded = Shell_NotifyIconW(NIM_ADD, ref data);
        _lastSentTooltip = tip;
    }

    private void RemoveTrayIcon()
    {
        if (!_trayAdded || _hwnd == IntPtr.Zero) return;
        var data = new NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = 1,
            szTip = string.Empty,
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
        };
        Shell_NotifyIconW(NIM_DELETE, ref data);
        _trayAdded = false;
    }

    private ContextMenuWindow EnsureContextMenuWindow()
    {
        if (_contextMenuWindow is not null) return _contextMenuWindow;
        _contextMenuWindow = new ContextMenuWindow(
            ToggleVisibility,
            OpenSettingsWindow,
            ToggleFilterMode,
            CycleDockSlot,
            ToggleHostMode,
            ToggleAutoStart,
            ResetPosition,
            () => { PrepareForShutdown(); Application.Current.Shutdown(); },
            () => EnsureTopmostAboveTaskbar(force: false),
            () => _ = _engine.PreviousTrackAsync(),
            () => _ = _engine.TogglePlayPauseAsync(),
            () => _ = _engine.NextTrackAsync(),
            ToggleActiveAppMute,
            CycleActivePreset,
            CopyNowPlayingTrack);
        _contextMenuWindow.Closed += (_, _) => _contextMenuWindow = null;
        return _contextMenuWindow;
    }

    private void ShowContextMenu(bool fromTray = false)
    {
        _flyoutWindow?.HideFlyout();
        var menu = EnsureContextMenuWindow();
        if (menu.IsVisible)
        {
            menu.HideMenu();
            return;
        }
        if (!fromTray && Environment.TickCount64 - menu.LastClosedTicks < 240)
            return;

        bool isLight = ResolveIsLightTheme(_settings.TaskbarTheme);
        double fs = _settings.FontScale <= 0 ? 1.0 : _settings.FontScale;
        Color accent = _lastTrack?.PrimaryColor ?? Color.FromRgb(59, 130, 246);
        string activePresetName = _presets.FirstOrDefault(p => p.Id == _settings.ActivePresetId)?.Name ?? "Default";
        menu.ApplyTheme(isLight, _settings.Aesthetic, _settings.Performance.LowGpuFlatMode, fs, accent);
        menu.UpdateState(_settings, _userHidden, IsAutoStartEnabled(), _isEmbeddedInTaskbar, _lastTrack, activePresetName, _lastAppMuted, _lastAppVolAvailable);
        _ = Task.Run(() =>
        {
            try
            {
                var cur = _engine.GetActiveAppVolume();
                Dispatcher.BeginInvoke(() =>
                {
                    _lastAppVolAvailable = cur.Available;
                    _lastAppMuted = cur.Muted;
                    if (_contextMenuWindow is { IsVisible: true })
                        _contextMenuWindow.UpdateMuteState(cur.Muted, _lastTrack is not null && cur.Available);
                });
            }
            catch { }
        });

        if (fromTray && GetCursorPos(out POINT pt))
        {
            menu.ShowAtTrayCursor(pt.X, pt.Y, _dpiScaleX, _dpiScaleY, _trayHwnd);
        }
        else
        {
            double w = ActualWidth > 20 ? ActualWidth : 220;
            double h = ActualHeight > 10 ? ActualHeight : Height;
            var (sx, sy) = GetWidgetScreenOriginDip();
            menu.ShowAboveWidget(sx, sy, w, h, _dpiScaleX, _dpiScaleY, _trayHwnd);
        }
    }

    private void OnPillMouseEnter(object sender, MouseEventArgs e)
    {
        if (!_isPillHovered)
        {
            _isPillHovered = true;
            UpdatePillSurface();
        }
    }

    private void OnPillMouseLeave(object sender, MouseEventArgs e)
    {
        if (_isPillHovered)
        {
            _isPillHovered = false;
            UpdatePillSurface();
        }
    }

    private bool UsesSeamlessTaskbarChrome() =>
        _isEmbeddedInTaskbar &&
        _settings.Aesthetic is "windhawk-fluentglass" or "borderless";

    private static Color BlendColor(Color a, Color b, double amount)
    {
        double t = Math.Clamp(amount, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    private void UpdatePillSurface()
    {
        bool isLight = ResolveIsLightTheme(_settings.TaskbarTheme);
        var desiredTrackBrush = isLight ? _progressTrackLightBrush : _progressTrackDarkBrush;
        if (!ReferenceEquals(TaskbarProgressTrack.Background, desiredTrackBrush))
            TaskbarProgressTrack.Background = desiredTrackBrush;
        double opacityFactor = Math.Clamp(_settings.WidgetOpacity <= 0 ? 0.70 : _settings.WidgetOpacity, 0.15, 1.0);

        if (UsesSeamlessTaskbarChrome())
        {
            PillContainer.Opacity = _settings.Aesthetic == "borderless"
                ? Math.Clamp(0.25 + ((opacityFactor - 0.15) / 0.85) * 0.75, 0.25, 1.0)
                : 1.0;
            PillContainer.Background = _isPillHovered ? _attachedHoverBgBrush : Brushes.Transparent;
            PillContainer.BorderBrush = Brushes.Transparent;
            PillContainer.BorderThickness = new Thickness(0);
            BeatGlowRing.Opacity = 0;
            _glowDirty = false;
            return;
        }

        if (_settings.Aesthetic == "borderless")
        {
            PillContainer.Background = Brushes.Transparent;
            PillContainer.BorderThickness = new Thickness(0);
            PillContainer.Opacity = Math.Clamp(0.25 + ((opacityFactor - 0.15) / 0.85) * 0.75, 0.25, 1.0);
            BeatGlowRing.Opacity = 0;
            _glowDirty = false;
        }
        else if (_settings.Aesthetic == "ambient-strip")
        {
            PillContainer.Opacity = 1.0;
            byte alpha = opacityFactor >= 0.995 ? (byte)255 : (byte)Math.Round(opacityFactor * 255);
            Color baseCol = isLight ? Color.FromRgb(250, 250, 252) : Color.FromRgb(16, 17, 20);
            PillContainer.Background = CreateFrozenBrush(Color.FromArgb(alpha, baseCol.R, baseCol.G, baseCol.B));
            _baseBorderColor = _lastTrack?.PrimaryColor ?? Color.FromRgb(59, 130, 246);
            _baseBorderBrush = CreateFrozenBrush(_baseBorderColor);
            PillContainer.BorderBrush = _baseBorderBrush;
            PillContainer.BorderThickness = TaskbarProgressTrack.Visibility == Visibility.Visible
                ? new Thickness(0)
                : new Thickness(0, 0, 0, 2);
            BeatGlowRing.Opacity = 0;
            _glowDirty = false;
        }
        else if (_settings.Aesthetic == "obsidian-glass")
        {
            // Capsule Solid: crisp opaque pill with full rounded ends
            PillContainer.Opacity = 1.0;
            Color solidBase = isLight ? Color.FromRgb(255, 255, 255) : Color.FromRgb(6, 6, 9);
            PillContainer.Background = CreateFrozenBrush(solidBase);
            _baseBorderColor = isLight ? Color.FromArgb(72, 15, 23, 42) : Color.FromArgb(78, 255, 255, 255);
            _baseBorderBrush = CreateFrozenBrush(_baseBorderColor);
            PillContainer.BorderBrush = _baseBorderBrush;
            PillContainer.BorderThickness = new Thickness(1);
            _glowDirty = false;
        }
        else if (_settings.Aesthetic == "fluent-mica")
        {
            // Album Tint: visibly washes the pill background and border with the active track palette
            PillContainer.Opacity = 1.0;
            double effective = _settings.Performance.LowGpuFlatMode ? Math.Max(0.55, opacityFactor) : Math.Max(0.42, opacityFactor);
            byte alpha = opacityFactor >= 0.995 ? (byte)255 : (byte)Math.Round(effective * 255);
            Color neutral = isLight ? Color.FromRgb(246, 248, 252) : Color.FromRgb(18, 19, 24);
            Color accent = _lastTrack?.PrimaryColor ?? Color.FromRgb(59, 130, 246);
            Color tintedBg = BlendColor(neutral, accent, isLight ? 0.24 : 0.34);
            PillContainer.Background = CreateFrozenBrush(Color.FromArgb(alpha, tintedBg.R, tintedBg.G, tintedBg.B));
            Color tintedBorder = BlendColor(isLight ? Color.FromRgb(15, 23, 42) : Color.FromRgb(255, 255, 255), accent, 0.55);
            _baseBorderColor = Color.FromArgb(115, tintedBorder.R, tintedBorder.G, tintedBorder.B);
            _baseBorderBrush = CreateFrozenBrush(_baseBorderColor);
            PillContainer.BorderBrush = _baseBorderBrush;
            PillContainer.BorderThickness = new Thickness(1);
            _glowDirty = false;
        }
        else
        {
            // Default: Fluent Glass
            PillContainer.Opacity = 1.0;
            double effective = _settings.Performance.LowGpuFlatMode ? Math.Max(0.45, opacityFactor) : opacityFactor;
            byte alpha = opacityFactor >= 0.995 ? (byte)255 : (byte)Math.Round(effective * 255);
            Color baseCol = isLight ? Color.FromRgb(250, 250, 252) : Color.FromRgb(18, 19, 22);
            PillContainer.Background = CreateFrozenBrush(Color.FromArgb(alpha, baseCol.R, baseCol.G, baseCol.B));
            _baseBorderColor = isLight ? Color.FromArgb(52, 15, 23, 42) : Color.FromArgb(58, 255, 255, 255);
            _baseBorderBrush = CreateFrozenBrush(_baseBorderColor);
            PillContainer.BorderBrush = _baseBorderBrush;
            PillContainer.BorderThickness = new Thickness(1);
            _glowDirty = false;
        }
    }

    private void ApplyVisualSettings()
    {
        bool isLight = ResolveIsLightTheme(_settings.TaskbarTheme);
        double fs = Math.Clamp(_settings.FontScale <= 0 ? 1.0 : _settings.FontScale, 0.85, 1.45);
        double maxW = Math.Clamp(_settings.WidgetMaxWidth <= 0 ? 250.0 : _settings.WidgetMaxWidth, 160.0, 420.0);
        TrackPanel.Visibility = (_settings.ShowTrackText && !_autoCompactForSpace) ? Visibility.Visible : Visibility.Collapsed;
        InlineControlsPanel.Visibility = _settings.ShowControlsInline
            ? Visibility.Visible
            : Visibility.Collapsed;

        double artSz = Math.Round(24.0 * fs);
        double artR = _settings.Aesthetic == "obsidian-glass"
            ? artSz * 0.5
            : _settings.Aesthetic == "ambient-strip"
                ? Math.Round(4.0 * fs)
                : Math.Round((_isEmbeddedInTaskbar ? 5.5 : 6.5) * fs);
        ArtFrame.Width = artSz;
        ArtFrame.Height = artSz;
        ArtFrame.CornerRadius = new CornerRadius(artR);
        ArtFrame.BorderBrush = CreateFrozenBrush(isLight ? Color.FromArgb(24, 15, 23, 42) : Color.FromArgb(34, 255, 255, 255));
        ArtRect.RadiusX = Math.Max(0, artR - 1.0);
        ArtRect.RadiusY = Math.Max(0, artR - 1.0);
        ArtFallbackGlyph.FontSize = Math.Round(12.0 * fs);

        double vizW = Math.Round(64.0 * fs);
        double vizH = Math.Round(22.0 * fs);
        Visualizer.Width = vizW;
        Visualizer.Height = vizH;
        Visualizer.Margin = new Thickness(Math.Round(2.0 * fs), 0, 0, 0);

        double btnSz = Math.Round((_isEmbeddedInTaskbar ? 25.0 : 26.0) * fs);
        double iconSz = Math.Round(11.5 * fs);
        InlineControlsPanel.Margin = new Thickness(Math.Round(5.0 * fs), 0, 0, 0);
        InlineDivider.Height = Math.Round(16.0 * fs);
        InlineDivider.Margin = new Thickness(0, 0, Math.Round(2.0 * fs), 0);
        InlinePrevBtn.Width = btnSz;
        InlinePrevBtn.Height = btnSz;
        InlinePrevBtn.FontSize = iconSz;
        InlinePlayBtn.Width = btnSz;
        InlinePlayBtn.Height = btnSz;
        InlinePlayBtn.FontSize = iconSz;
        InlineNextBtn.Width = btnSz;
        InlineNextBtn.Height = btnSz;
        InlineNextBtn.FontSize = iconSz;

        bool seamlessBarRoom = _settings.ShowTaskbarProgress && (_settings.Aesthetic == "borderless" || UsesSeamlessTaskbarChrome());
        double topPadAdj = seamlessBarRoom ? Math.Round(1.0 * fs) : Math.Round(2.0 * fs);
        double botPadAdj = seamlessBarRoom ? Math.Round(4.0 * fs) : Math.Round(2.0 * fs);

        double cornerR;
        if (_isEmbeddedInTaskbar)
        {
            double maxInnerH = Math.Clamp(Math.Round(_lastStableTrayHeight - 8.0), 28, 46);
            PillContainer.Padding = new Thickness(Math.Round(6.0 * fs), seamlessBarRoom ? Math.Round(1.0 * fs) : Math.Round(1.5 * fs), Math.Round(6.0 * fs), seamlessBarRoom ? Math.Round(3.5 * fs) : Math.Round(1.5 * fs));
            cornerR = _settings.Aesthetic == "ambient-strip" ? 2.0 : _settings.Aesthetic == "obsidian-glass" ? Math.Round(maxInnerH * 0.5) : Math.Round(5.0 * fs);
            PillContainer.CornerRadius = new CornerRadius(cornerR);
            BeatGlowRing.CornerRadius = new CornerRadius(cornerR);
            Height = Math.Clamp(Math.Round(38.0 * fs), 28, maxInnerH);
        }
        else
        {
            double targetH = Math.Clamp(Math.Round(38.0 * fs), 33, 56);
            PillContainer.Padding = new Thickness(Math.Round(7.0 * fs), topPadAdj, Math.Round(7.0 * fs), botPadAdj);
            cornerR = _settings.Aesthetic == "ambient-strip" ? 2.0 : _settings.Aesthetic == "obsidian-glass" ? Math.Round(targetH * 0.5) : Math.Round(9.0 * fs);
            PillContainer.CornerRadius = new CornerRadius(cornerR);
            BeatGlowRing.CornerRadius = new CornerRadius(cornerR);
            Height = targetH;
        }
        ApplyProgressBarGeometry(cornerR, fs);
        TrackPanel.Margin = new Thickness(Math.Round(7.0 * fs), 0, Math.Round(7.0 * fs), 0);
        UpdateTaskbarProgressUi(forceQuery: false);

        TitleText.FontSize = 11.0 * fs;
        ArtistText.FontSize = 9.5 * fs;
        double trackCap = Math.Round(Math.Clamp((maxW - 114.0) * fs, 68.0, 320.0));
        TrackPanel.MaxWidth = trackCap;
        double inlineExtra = InlineControlsPanel.Visibility == Visibility.Visible ? (btnSz * 3 + Math.Round(18.0 * fs)) : 0;
        MaxWidth = Math.Round(trackCap + artSz + vizW + Math.Round(34.0 * fs) + inlineExtra);

        if (!_settings.AutoHideWithTaskbar)
        {
            _isOffscreenHidden = false;
            if (!_userHidden)
            {
                SetClickThrough(false);
                IsHitTestVisible = true;
                Opacity = 1.0;
            }
        }

        var activePreset = _presets.FirstOrDefault(p => p.Id == _settings.ActivePresetId) ?? _presets.FirstOrDefault() ?? new VisualizerPreset();
        Visualizer.Configure(_engine, activePreset, _settings.Performance, isLight);
        UpdateProgressBarBrush(activePreset);

        TitleText.Foreground = CreateFrozenBrush(isLight ? Color.FromRgb(15, 23, 42) : Color.FromRgb(248, 250, 252));
        ArtistText.Foreground = CreateFrozenBrush(isLight ? Color.FromRgb(71, 85, 105) : Color.FromRgb(184, 196, 212));
        InlineDivider.Background = CreateFrozenBrush(isLight ? Color.FromArgb(42, 15, 23, 42) : Color.FromArgb(40, 255, 255, 255));
        Resources["PillHoverBg"] = CreateFrozenBrush(isLight ? Color.FromArgb(24, 15, 23, 42) : Color.FromArgb(30, 255, 255, 255));
        _attachedHoverBgBrush = CreateFrozenBrush(isLight ? Color.FromArgb(20, 0, 0, 0) : Color.FromArgb(24, 255, 255, 255));
        InlinePrevBtn.Foreground = TitleText.Foreground;
        InlinePlayBtn.Foreground = TitleText.Foreground;
        InlineNextBtn.Foreground = TitleText.Foreground;
        RefreshTitleLayout();

        UpdatePillSurface();

        _flyoutWindow?.ApplyTheme(
            isLight,
            _settings.FlyoutTheme,
            _settings.FlyoutOpacity <= 0 ? 0.48 : _settings.FlyoutOpacity,
            _settings.Aesthetic,
            _settings.Performance.LowGpuFlatMode,
            fs,
            _lastTrack?.PrimaryColor,
            _lastTrack?.SecondaryColor,
            _settings.FlyoutCornerRadius,
            _settings.FlyoutCompact,
            _settings.ShowFlyoutVolume,
            _settings.ShowFlyoutOutput,
            _settings.FlyoutTintStrength);

        // All windows inherit ProcessRenderMode = SoftwareOnly from App.xaml.cs so PulseBar never allocates
        // a Direct3D/DXGI swapchain or drops high-refresh/VRR displays out of Hardware DirectFlip.
        App.ApplyWindowRenderMode(this, true);
    }

    private void ApplyPowerEcoState()
    {
        bool batteryEco = false;
        if (_settings.Performance.BatterySaverEco && GetSystemPowerStatus(out SYSTEM_POWER_STATUS sps))
        {
            bool onBattery = sps.ACLineStatus == 0;
            bool saverOn = (sps.SystemStatusFlag & 1) != 0;
            batteryEco = onBattery || saverOn;
        }
        _isBatteryEco = batteryEco;
        bool sleepNow = _displayOff || _fullscreenHidden || _userHidden;
        Visualizer.UpdatePowerState(_isBatteryEco, sleepNow);
        _engine.SetExternalSleep(sleepNow);
    }

    private void OnBassEnergySampled(float bass)
    {
        if (_isOffscreenHidden || Visibility != Visibility.Visible || !_settings.BeatEdgeGlow || !_isPlayingCurrent || UsesSeamlessTaskbarChrome() || _settings.Aesthetic == "borderless" || _settings.Aesthetic == "ambient-strip" || _settings.Performance.LowGpuFlatMode || _lastTrack is null)
        {
            if (_glowDirty)
            {
                _glowDirty = false;
                _lastGlowOpacity = 0;
                BeatGlowRing.Opacity = 0;
            }
            return;
        }
        long now = Environment.TickCount64;
        if (now - _lastGlowTick < 80) return;
        _lastGlowTick = now;

        double curved = Math.Clamp(Math.Pow(Math.Max(0f, bass), 0.68), 0.0, 1.0);
        if (_glowBrush.Color != _lastTrack.PrimaryColor)
        {
            _glowBrush.Color = _lastTrack.PrimaryColor;
            if (!ReferenceEquals(BeatGlowRing.BorderBrush, _glowBrush))
                BeatGlowRing.BorderBrush = _glowBrush;
        }
        double nextOpacity = Math.Clamp(curved * 0.90, 0.0, 0.90);
        if (Math.Abs(nextOpacity - _lastGlowOpacity) >= 0.02)
        {
            _lastGlowOpacity = nextOpacity;
            BeatGlowRing.Opacity = nextOpacity;
            _glowDirty = nextOpacity > 0.01;
        }
    }

    private List<string> RegisterConfiguredHotkeys()
    {
        var failed = new List<string>();
        if (_hwnd == IntPtr.Zero) return failed;
        for (int id = 9001; id <= 9005; id++)
            UnregisterHotKey(_hwnd, id);

        var hk = _settings.Hotkeys ?? new HotkeyConfig();
        TryRegisterSlot(9001, hk.ToggleFlyout, "Toggle Flyout", failed);
        TryRegisterSlot(9002, hk.PlayPause, "Play / Pause", failed);
        TryRegisterSlot(9003, hk.NextTrack, "Next Track", failed);
        TryRegisterSlot(9004, hk.SwitchSession, "Switch Source", failed);
        TryRegisterSlot(9005, hk.ToggleWidget, "Show / Hide", failed);
        _failedHotkeys = failed;
        return failed;
    }

    private void TryRegisterSlot(int id, string? shortcut, string label, List<string> failed)
    {
        if (string.IsNullOrWhiteSpace(shortcut)) return;
        if (TryParseHotkey(shortcut, out uint mods, out uint vk))
        {
            if (!RegisterHotKey(_hwnd, id, mods | MOD_NOREPEAT, vk))
                failed.Add($"{label} ({shortcut})");
        }
        else
        {
            failed.Add($"{label} ({shortcut})");
        }
    }

    private static bool TryParseHotkey(string shortcut, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        string[] parts = shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        string? keyToken = null;
        foreach (string p in parts)
        {
            if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || p.Equals("Control", StringComparison.OrdinalIgnoreCase))
                modifiers |= MOD_CONTROL;
            else if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                modifiers |= MOD_ALT;
            else if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                modifiers |= MOD_SHIFT;
            else if (p.Equals("Win", StringComparison.OrdinalIgnoreCase))
                modifiers |= MOD_WIN;
            else
                keyToken = p;
        }
        if (string.IsNullOrWhiteSpace(keyToken) || modifiers == 0) return false;

        try
        {
            var conv = new KeyConverter();
            if (conv.ConvertFromInvariantString(keyToken) is Key k && k != Key.None)
            {
                int vk = KeyInterop.VirtualKeyFromKey(k);
                if (vk > 0)
                {
                    virtualKey = (uint)vk;
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    private async void HandleHotkeyCommand(int id)
    {
        try
        {
            switch (id)
            {
                case 9001:
                    ToggleFlyoutAtWidget();
                    break;
                case 9002:
                    await _engine.TogglePlayPauseAsync();
                    break;
                case 9003:
                    await _engine.NextTrackAsync();
                    break;
                case 9004:
                    _engine.CycleNextSession();
                    break;
                case 9005:
                    ToggleVisibility();
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLog.WriteError($"HandleHotkeyCommand({id})", ex);
        }
    }

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private async Task RefreshTaskbarMetricsAsync()
    {
        // Fast skip: manual Shift+Drag positioning never needs UIAutomation (~10-14 MB RAM saved)
        if (_settings.DockSlot == "manual" && _settings.CustomLeft.HasValue)
            return;

        if (Interlocked.CompareExchange(ref _uiaRunning, 1, 0) != 0)
            return;

        try
        {
            IntPtr trayHwnd = _trayHwnd != IntPtr.Zero && IsWindow(_trayHwnd)
                ? _trayHwnd
                : ResolveTargetTaskbar();
            if (trayHwnd == IntPtr.Zero) return;

            double scaleX = _dpiScaleX;
            double scaleY = _dpiScaleY;
            var mon = GetMonitorBoundsDip(trayHwnd);
            double screenBottom = mon.Bottom;

            if (!GetWindowRect(trayHwnd, out RECT trayRect)) return;
            double trayTopDip = trayRect.Top / scaleY;
            double trayHeightDip = (trayRect.Bottom - trayRect.Top) / scaleY;
            if (trayTopDip >= screenBottom - 8 || trayHeightDip < 24)
                return;

            // Fast Win32-only path when user chooses tray-left / left / above-taskbar (never JITs UIAutomationClient)
            if (_settings.DockSlot is "tray-left" or "left" or "above-taskbar")
            {
                IntPtr notifyHwnd = FindWindowExW(trayHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
                if (notifyHwnd != IntPtr.Zero && GetWindowRect(notifyHwnd, out RECT notifyRect) && notifyRect.Left > 0)
                {
                    double trayL = notifyRect.Left / scaleX;
                    _uiaMetrics = new TaskbarLayoutMetrics(0, 0, 0, double.MaxValue, trayL, false, false, true);
                    return;
                }
            }

            var result = await Task.Run(() => TaskbarUiaLocator.Discover(trayHwnd, scaleX, scaleY, trayTopDip));
            if (result is not null)
                _uiaMetrics = result;
        }
        finally
        {
            Interlocked.Exchange(ref _uiaRunning, 0);
        }
    }

    private void OnGuardTick(object? sender, EventArgs e)
    {
        _engine.CheckIdleSuspend();

        if (_userHidden || _isDragging || _displayOff) return;

        if (_trayHwnd == IntPtr.Zero || !IsWindow(_trayHwnd))
        {
            InstallTaskbarHook();
        }
        else if (_settings.TargetMonitor == "cursor")
        {
            IntPtr cursorTray = ResolveTargetTaskbar();
            if (cursorTray != IntPtr.Zero && cursorTray != _trayHwnd)
            {
                InstallTaskbarHook();
                _uiaMetrics = null;
                _lastValidLeft = null;
                _ = RefreshTaskbarMetricsAsync();
            }
        }

        if (_trayHwnd != IntPtr.Zero)
        {
            RefreshMonitorCache(_trayHwnd, force: false);
            RefreshTrayCloaked(force: false);
        }

        long nowTicks = Environment.TickCount64;
        if (_uiaRefreshQueued && _settings.DockSlot != "manual" && !(_settings.LockPosition && _uiaMetrics is not null) && nowTicks - _lastUiaRefreshTicks >= 4000)
        {
            _uiaRefreshQueued = false;
            _lastUiaRefreshTicks = nowTicks;
            _ = RefreshTaskbarMetricsAsync();
        }
        if (_settings.ShowTaskbarProgress && _isPlayingCurrent && !_isOffscreenHidden && _lastTrack is not null)
            UpdateTaskbarProgressUi(forceQuery: false);

        bool flyoutOpen = _flyoutWindow is { IsVisible: true };
        bool contextMenuOpen = _contextMenuWindow is { IsVisible: true };
        bool isFullscreen = _settings.Performance.HideOnFullscreen && IsRealFullscreenActive();
        bool shellOverFs = _fullscreenHidden && _settings.Performance.HideOnFullscreen &&
            IsAnyShellPopupForeground() && (_wasTrayHidden || IsTaskbarAutoHideEnabled());
        bool shouldHideFullscreen = _settings.Performance.HideOnFullscreen && (isFullscreen || shellOverFs) && !flyoutOpen && !contextMenuOpen;
        if (shouldHideFullscreen)
        {
            EnterFullscreenHidden();
            if (_lastGuardIntervalMs != 500)
            {
                _lastGuardIntervalMs = 500;
                _guardTimer.Interval = TimeSpan.FromMilliseconds(500);
            }
            return;
        }
        if (_fullscreenHidden)
        {
            ExitFullscreenHidden();
            return;
        }

        bool wantEmbedded = ShouldUseEmbeddedHost();
        if (wantEmbedded != _isEmbeddedInTaskbar)
        {
            if (wantEmbedded)
                TryAttachToTaskbar();
            else
                DetachFromTaskbar();
        }

        // Only start high-frequency VSync when the taskbar is actually hidden (waking) or actively sliding
        bool autoHideActive = _settings.AutoHideWithTaskbar && (IsTaskbarAutoHideEnabled() || _isOffscreenHidden || _wasTrayHidden || _isTaskbarSliding);
        bool cursorNearEdge = false;
        if (autoHideActive && (_wasTrayHidden || _isTaskbarSliding))
        {
            var monPhys = GetMonitorBoundsPhys(_trayHwnd);
            int wakeBandPhys = Math.Max(24, (int)Math.Round(36 * _dpiScaleY));
            int padBottomPhys = Math.Max(2, (int)Math.Round(4 * _dpiScaleY));
            if (GetCursorPos(out POINT pt) && pt.X >= monPhys.Left && pt.X <= monPhys.Right &&
                pt.Y >= monPhys.Bottom - wakeBandPhys && pt.Y <= monPhys.Bottom + padBottomPhys)
            {
                cursorNearEdge = true;
                StartVSyncBurst(600);
            }
        }

        SyncWithTaskbar(forceShow: false);
        bool skipFullscreenZOrder = !_settings.Performance.HideOnFullscreen && _wasTrayHidden && !IsManualPositionOutsideTaskbar() && IsRealFullscreenActive();
        int desiredGuardMs = (skipFullscreenZOrder && !cursorNearEdge)
            ? 500
            : (cursorNearEdge || _vsyncHooked || _isTaskbarSliding)
                ? 100
                : (_settings.TargetMonitor == "cursor" ? 250 : 350);
        if (desiredGuardMs != _lastGuardIntervalMs)
        {
            _lastGuardIntervalMs = desiredGuardMs;
            _guardTimer.Interval = TimeSpan.FromMilliseconds(desiredGuardMs);
        }

        bool needZCheck = _zOrderDirty || (nowTicks - _lastZOrderSafetyTicks >= 2500);
        if (!skipFullscreenZOrder && nowTicks >= _shellSettleUntilTicks && !IsAltTabOrShellOverlayActive() && !_isOffscreenHidden && _targetOpacity > 0.05 && needZCheck && nowTicks - _lastTopmostGuardTicks >= 150)
        {
            if (!_isEmbeddedInTaskbar && _trayHwnd != IntPtr.Zero && IsWindowAbove(_trayHwnd, _hwnd))
                _zOrderDirty = true;
            _lastTopmostGuardTicks = nowTicks;
            if (nowTicks - _lastZOrderSafetyTicks >= 2500)
                _lastZOrderSafetyTicks = nowTicks;
            if (_zOrderDirty)
            {
                _zOrderDirty = false;
                EnsureTopmostAboveTaskbar(force: false);
            }
        }
    }

    private void RefreshTrayCloaked(bool force)
    {
        if (_trayHwnd == IntPtr.Zero || !IsWindow(_trayHwnd)) return;
        long now = Environment.TickCount64;
        if (!force && _lastCloakedCheckTicks != 0 && now - _lastCloakedCheckTicks < 150)
            return;
        _lastCloakedCheckTicks = now;
        if (DwmGetWindowAttribute(_trayHwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0)
            _trayCloaked = cloaked != 0;
    }

    private bool IsTaskbarAutoHideEnabled()
    {
        long now = Environment.TickCount64;
        if (_lastAutoHideQueryTicks != 0 && now - _lastAutoHideQueryTicks < 2000)
            return _cachedAutoHideEnabled;
        _lastAutoHideQueryTicks = now;
        try
        {
            var abd = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>() };
            UIntPtr state = SHAppBarMessage(ABM_GETSTATE, ref abd);
            _cachedAutoHideEnabled = (state.ToUInt64() & ABS_AUTOHIDE) != 0;
        }
        catch { _cachedAutoHideEnabled = true; }
        return _cachedAutoHideEnabled;
    }

    private double MeasureRestingTaskbarHeightDip()
    {
        if (_trayHwnd != IntPtr.Zero && IsWindow(_trayHwnd) && GetWindowRect(_trayHwnd, out RECT rect))
        {
            var monPhys = GetMonitorBoundsPhys(_trayHwnd);
            double h = (rect.Bottom - rect.Top) / Math.Max(0.5, _dpiScaleY);
            bool resting = Math.Abs(rect.Bottom - monPhys.Bottom) <= 4 && h >= 36 && h <= 120;
            bool fullWidthHidden = (rect.Right - rect.Left) >= (monPhys.Right - monPhys.Left) - 8 && h >= 36 && h <= 120;
            if (resting || fullWidthHidden)
                _lastStableTrayHeight = Math.Round(h, 1);
        }
        return _lastStableTrayHeight;
    }

    private double GetCurrentAnchorTop()
    {
        var mon = GetMonitorBoundsDip(_trayHwnd);
        double screenBottom = mon.Bottom;
        double anchorTop = screenBottom - _lastStableTrayHeight;
        if (_trayHwnd != IntPtr.Zero && GetWindowRect(_trayHwnd, out RECT rect))
        {
            anchorTop = rect.Top / _dpiScaleY;
            if (_bridgeHwnd != IntPtr.Zero && IsWindow(_bridgeHwnd) && GetWindowRect(_bridgeHwnd, out RECT bridgeRect))
            {
                double bTop = bridgeRect.Top / _dpiScaleY;
                double bHeight = (bridgeRect.Bottom - bridgeRect.Top) / _dpiScaleY;
                if (bHeight > 10 && bTop > anchorTop + 1.5 && bTop < screenBottom + 60)
                    anchorTop = bTop;
            }
        }
        return anchorTop;
    }

    private void SyncWithTaskbar(bool forceShow)
    {
        ComputeTaskbarTargets();
        if (forceShow || !_animInitialized)
        {
            _animInitialized = true;
            _animX = _targetX;
            _animY = _targetY;
            _animOpacity = _targetOpacity;
            CommitWindowState(forceShow);
            return;
        }

        if (Math.Abs(_targetX - _animX) > 0.25 ||
            Math.Abs(_targetY - _animY) > 0.25 ||
            Math.Abs(_targetOpacity - _animOpacity) > 0.015)
        {
            StartVSyncBurst(450);
            StepSmoothTransform(0.016);
        }
        else
        {
            CommitWindowState(forceShow: false);
        }
    }

    private bool StepSmoothTransform(double dt)
    {
        if (!_animInitialized)
        {
            _animInitialized = true;
            _animX = _targetX;
            _animY = _targetY;
            _animOpacity = _targetOpacity;
            CommitWindowState(forceShow: false);
            return false;
        }

        double posAlpha = 1.0 - Math.Exp(-34.0 * dt);
        double opAlpha = 1.0 - Math.Exp(-30.0 * dt);

        double dx = _targetX - _animX;
        double dy = _targetY - _animY;
        double dOp = _targetOpacity - _animOpacity;

        bool stillMoving = false;
        if (Math.Abs(dx) < 0.35) _animX = _targetX;
        else { _animX += dx * posAlpha; stillMoving = true; }

        bool useLockstepAutoHide = _settings.AutoHideWithTaskbar && !_wasHoldingFlyout;
        if (useLockstepAutoHide)
        {
            // Track Windows taskbar's own eased Y & fade directly 1:1 with zero trailing lag
            _animY = _targetY;
            _animOpacity = _targetOpacity;
        }
        else
        {
            if (Math.Abs(dy) < 0.35) _animY = _targetY;
            else { _animY += dy * posAlpha; stillMoving = true; }

            if (Math.Abs(dOp) < 0.015) _animOpacity = _targetOpacity;
            else { _animOpacity += dOp * opAlpha; stillMoving = true; }
        }

        CommitWindowState(forceShow: false);
        return stillMoving;
    }

    private void CommitWindowState(bool forceShow)
    {
        double w = ActualWidth > 20 ? ActualWidth : 220;
        double h = ActualHeight > 10 ? ActualHeight : Height;
        var mon = GetMonitorBoundsDip(_trayHwnd);

        bool wasOffscreen = _isOffscreenHidden;
        bool hiddenNow = _animOpacity <= 0.03;
        _isOffscreenHidden = hiddenNow;

        // Skip RootGrid.Clip layout dirtying while completely invisible or clipped natively as a WS_CHILD
        if (_isEmbeddedInTaskbar)
        {
            if (RootGrid.Clip is not null)
            {
                _lastClipH = -1;
                _lastClipW = -1;
                RootGrid.Clip = null;
            }
        }
        else if (!hiddenNow && !IsManualPositionOutsideTaskbar() && _animY + h > mon.Bottom)
        {
            double visibleH = Math.Max(0, mon.Bottom - _animY);
            double clipW = w + 4;
            if (Math.Abs(visibleH - _lastClipH) > 0.5 || Math.Abs(clipW - _lastClipW) > 0.5)
            {
                _lastClipH = visibleH;
                _lastClipW = clipW;
                _clipGeometry.Rect = new Rect(0, 0, clipW, visibleH);
            }
            if (!ReferenceEquals(RootGrid.Clip, _clipGeometry))
                RootGrid.Clip = _clipGeometry;
        }
        else if (!hiddenNow && RootGrid.Clip is not null)
        {
            _lastClipH = -1;
            _lastClipW = -1;
            RootGrid.Clip = null;
        }

        if (_hwnd != IntPtr.Zero)
        {
            int targetX = (int)Math.Round(_animX * _dpiScaleX);
            int targetY = (int)Math.Round(_animY * _dpiScaleY);
            IntPtr zInsert = HWND_TOPMOST;
            if (_isEmbeddedInTaskbar && _trayHwnd != IntPtr.Zero && IsWindow(_trayHwnd))
            {
                var clientPt = new POINT { X = targetX, Y = targetY };
                if (!ScreenToClient(_trayHwnd, ref clientPt))
                {
                    AppLog.WriteError("ScreenToClient failed while updating embedded taskbar coordinates; skipping move.");
                    return;
                }
                targetX = clientPt.X;
                targetY = clientPt.Y;
                zInsert = HWND_TOP;
            }
            bool needInitialReveal = (forceShow || Visibility != Visibility.Visible) && !_userHidden && !_fullscreenHidden;
            if (needInitialReveal)
            {
                if (Visibility != Visibility.Visible)
                    Visibility = Visibility.Visible;
                SetWindowPos(_hwnd, zInsert, targetX, targetY, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | (forceShow ? SWP_SHOWWINDOW : 0u));
                _lastPhysX = targetX;
                _lastPhysY = targetY;
            }
            else if (targetX != _lastPhysX || targetY != _lastPhysY)
            {
                SetWindowPos(_hwnd, IntPtr.Zero, targetX, targetY, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOZORDER);
                _lastPhysX = targetX;
                _lastPhysY = targetY;
            }
        }
        else
        {
            Left = _animX;
            Top = _animY;
            if ((forceShow || Visibility != Visibility.Visible) && !_userHidden && !_fullscreenHidden)
                Visibility = Visibility.Visible;
        }

        if (hiddenNow)
        {
            if (Opacity > 0.0) Opacity = 0;
            if (IsHitTestVisible) IsHitTestVisible = false;
            SetClickThrough(true);
            Visualizer.SetHostVisible(false);
        }
        else
        {
            SetClickThrough(false);
            if (!IsHitTestVisible && !_userHidden && !_fullscreenHidden) IsHitTestVisible = true;
            if (wasOffscreen && !_userHidden && !_fullscreenHidden)
            {
                if (IsAltTabOrShellOverlayActive())
                    _zOrderDirty = true;
                else
                    EnsureTopmostAboveTaskbar(force: true);
            }
            if (!_userHidden && !_fullscreenHidden && Math.Abs(Opacity - _animOpacity) > 0.004)
                Opacity = _animOpacity;
            Visualizer.SetHostVisible(!_userHidden && !_fullscreenHidden && Visibility == Visibility.Visible);
        }
    }

    private void ComputeTaskbarTargets()
    {
        if (_trayHwnd == IntPtr.Zero || !IsWindow(_trayHwnd))
            _trayHwnd = ResolveTargetTaskbar();

        if ((_bridgeHwnd == IntPtr.Zero || !IsWindow(_bridgeHwnd)) && _trayHwnd != IntPtr.Zero)
            _bridgeHwnd = FindWindowExW(_trayHwnd, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null);

        double scaleX = _dpiScaleX;
        double scaleY = _dpiScaleY;
        var mon = GetMonitorBoundsDip(_trayHwnd);
        var monPhys = GetMonitorBoundsPhys(_trayHwnd);
        double screenBottom = mon.Bottom;

        double anchorTop = screenBottom - _lastStableTrayHeight;
        double trayHeight = _lastStableTrayHeight;
        bool trayVisible = true;
        bool trayHidden = _settings.AutoHideWithTaskbar && _wasTrayHidden;

        if (_trayHwnd != IntPtr.Zero && IsWindow(_trayHwnd) && GetWindowRect(_trayHwnd, out RECT rect))
        {
            RefreshTrayCloaked(force: false);

            double trayTop = rect.Top / scaleY;
            trayHeight = Math.Max(0, (rect.Bottom - rect.Top) / scaleY);
            anchorTop = trayTop;
            int effTopPhys = rect.Top;

            _lastTrayTopPhys = rect.Top;
            _lastTrayBottomPhys = rect.Bottom;
            if (_bridgeHwnd != IntPtr.Zero && IsWindow(_bridgeHwnd) && GetWindowRect(_bridgeHwnd, out RECT bridgeRect))
            {
                _lastBridgeTopPhys = bridgeRect.Top;
                int bHPhys = bridgeRect.Bottom - bridgeRect.Top;
                double bTop = bridgeRect.Top / scaleY;
                double bHeight = bHPhys / scaleY;
                if (bHeight > 10 && bTop > anchorTop + 1.5 && bTop < screenBottom + 60)
                {
                    anchorTop = bTop;
                    effTopPhys = bridgeRect.Top;
                }
            }

            trayVisible = IsWindowVisible(_trayHwnd);
            int hideThresholdPhys = Math.Max(4, (int)Math.Round(6 * scaleY));
            int stableThresholdPhys = Math.Max(28, (int)Math.Round(34 * scaleY));
            int visiblePhysH = monPhys.Bottom - effTopPhys;

            bool clippedOffEdge = rect.Bottom <= monPhys.Top + hideThresholdPhys
                || rect.Top >= monPhys.Bottom - hideThresholdPhys
                || visiblePhysH < hideThresholdPhys
                || rect.Right <= monPhys.Left + hideThresholdPhys
                || rect.Left >= monPhys.Right - hideThresholdPhys;

            bool restingAtBottom = Math.Abs(rect.Bottom - monPhys.Bottom) <= 2 && Math.Abs((rect.Bottom - effTopPhys) - (rect.Bottom - rect.Top)) <= 2;
            if (restingAtBottom && !_isTaskbarSliding && trayHeight >= 36 && trayHeight <= 120 && visiblePhysH >= stableThresholdPhys && trayVisible && !_trayCloaked)
                _lastStableTrayHeight = Math.Round(trayHeight, 1);

            trayHidden = !trayVisible || _trayCloaked || clippedOffEdge || trayHeight < 10;
        }

        if (_wasTrayHidden != trayHidden)
        {
            if (_settings.AutoHideWithTaskbar)
                StartVSyncBurst(450);
            if (_wasTrayHidden && !trayHidden && _uiaMetrics is null)
                _ = RefreshTaskbarMetricsAsync();
        }
        _wasTrayHidden = trayHidden;

        bool flyoutActive = _flyoutWindow is { IsVisible: true };
        bool contextMenuActive = _contextMenuWindow is { IsVisible: true };
        bool popupOpen = flyoutActive || contextMenuActive;
        double hoverPad = popupOpen ? 14 : 8;
        bool directPillHover = !_isOffscreenHidden && !_trayCloaked && (IsMouseOver || IsCursorOverWindow(this, scaleX, scaleY, 6));
        bool flyoutOrWidgetHovered = popupOpen && (
            IsMouseOver
            || IsCursorOverWindow(this, scaleX, scaleY, hoverPad)
            || (flyoutActive && (_flyoutWindow!.IsActive || IsCursorOverWindow(_flyoutWindow!, scaleX, scaleY, hoverPad)))
            || (contextMenuActive && (_contextMenuWindow!.IsActive || IsCursorOverWindow(_contextMenuWindow!, scaleX, scaleY, hoverPad))));

        double w = ActualWidth > 20 ? ActualWidth : 220;
        double h = ActualHeight > 10 ? ActualHeight : Height;
        double effTrayH = Math.Max(40, _lastStableTrayHeight);
        bool above = _settings.DockSlot == "above-taskbar" || _settings.DockMode == "above-taskbar";

        double restAnchorTop = screenBottom - effTrayH;
        double restTargetTop;
        if (_settings.CustomTopOffset.HasValue)
        {
            restTargetTop = restAnchorTop + _settings.CustomTopOffset.Value;
        }
        else if (above)
        {
            restTargetTop = restAnchorTop - h - 6 + _settings.OffsetY;
        }
        else if (_uiaMetrics is { HasStart: true, StartMidOffsetY: > 4 } mMetrics)
        {
            restTargetTop = restAnchorTop + mMetrics.StartMidOffsetY - h * 0.5 + _settings.OffsetY;
        }
        else
        {
            restTargetTop = restAnchorTop + (effTrayH - h) * 0.5 + _settings.OffsetY;
        }

        double minY = (_settings.DockSlot == "manual" && !_isEmbeddedInTaskbar)
            ? SystemParameters.VirtualScreenTop
            : mon.Top;
        double maxRestY = (_settings.DockSlot == "manual" && !_isEmbeddedInTaskbar)
            ? Math.Max(minY, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - h)
            : above
                ? Math.Max(minY, screenBottom - effTrayH - h - 6)
                : Math.Max(minY, screenBottom - h - 1);
        restTargetTop = Math.Clamp(restTargetTop, minY, maxRestY);

        double targetTop;
        double targetOpacity;

        if (_settings.AutoHideWithTaskbar)
        {
            bool floatingOnDesktop = _settings.DockSlot == "manual" && IsManualPositionOutsideTaskbar();
            if (floatingOnDesktop)
            {
                _wasHoldingFlyout = false;
                _isTaskbarSliding = false;
                targetTop = restTargetTop;
                targetOpacity = 1.0;
            }
            else if (!_trayCloaked && popupOpen && flyoutOrWidgetHovered)
            {
                _wasHoldingFlyout = true;
                _isTaskbarSliding = false;
                targetTop = restTargetTop;
                targetOpacity = 1.0;
            }
            else if (trayHidden)
            {
                if (flyoutActive) _flyoutWindow?.HideFlyout();
                if (contextMenuActive) _contextMenuWindow?.HideMenu();
                _isTaskbarSliding = false;
                targetTop = Math.Min(screenBottom + 2, restTargetTop + effTrayH);
                targetOpacity = 0.0;
                if (_wasHoldingFlyout && Math.Abs(targetTop - _animY) < 1.0)
                    _wasHoldingFlyout = false;
            }
            else
            {
                _wasHoldingFlyout = false;
                double slideDeltaY = Math.Max(0.0, anchorTop - restAnchorTop);
                double visibleTaskbarDip = Math.Max(0.0, screenBottom - anchorTop);
                _isTaskbarSliding = visibleTaskbarDip > 1.5 && visibleTaskbarDip < effTrayH - 1.5;
                targetTop = Math.Clamp(restTargetTop + slideDeltaY, minY, screenBottom + 2);
                // On-taskbar pills rise solid near the bottom edge to match native icons clipped at mon.Bottom;
                // floating/custom-offset pills fade smoothly so they don't pop out above the taskbar.
                targetOpacity = (above || _settings.CustomTopOffset.HasValue)
                    ? Math.Clamp((visibleTaskbarDip - 2.0) / Math.Max(14.0, effTrayH * 0.42), 0.0, 1.0)
                    : Math.Clamp((visibleTaskbarDip - 1.0) / Math.Max(8.0, effTrayH * 0.22), 0.0, 1.0);
            }
        }
        else
        {
            _wasHoldingFlyout = false;
            _isTaskbarSliding = false;
            targetTop = restTargetTop;
            targetOpacity = 1.0;
        }

        bool manualRevealActive = Environment.TickCount64 < _manualRevealUntilTicks;
        if (_settings.HideWhenNoMedia && _lastTrack is null && !popupOpen && !directPillHover && !manualRevealActive)
            targetOpacity = 0.0;

        double targetLeft;
        bool wantCompact = false;
        if (_settings.CustomLeft.HasValue)
        {
            targetLeft = _settings.CustomLeft.Value;
        }
        else if ((trayHidden || _settings.LockPosition) && _lastValidLeft.HasValue)
        {
            targetLeft = _lastValidLeft.Value;
            wantCompact = _autoCompactForSpace;
        }
        else
        {
            var m = _uiaMetrics;
            string slot = above ? "above-taskbar" : _settings.DockSlot;
            double gap = 10.0;
            double trayAnchor = m is { HasTray: true } ? m.TrayLeft : mon.Right - 180;
            double clusterR = m is not null
                ? Math.Max(m.StartRight, Math.Max(m.LastAppRight, m.ClusterRight))
                : 0;
            double leftSafeStart = m is { HasWidgets: true } ? m.WidgetsRight + gap : mon.WorkLeft + 12.0;

            if (slot == "inside-start" && m is { HasStart: true })
            {
                targetLeft = m.StartRight + gap + _settings.OffsetX;
            }
            else if (slot == "tray-left")
            {
                targetLeft = trayAnchor - w - gap + _settings.OffsetX;
                if (m is not null && clusterR > 0 && (trayAnchor - clusterR) < w + gap * 2)
                    wantCompact = true;
            }
            else if (slot == "left")
            {
                targetLeft = (m is { HasStart: true } && (m.StartLeft - leftSafeStart) > w + gap)
                    ? m.StartLeft - w - gap + _settings.OffsetX
                    : leftSafeStart + _settings.OffsetX;
            }
            else
            {
                if (TrackPanel.Visibility == Visibility.Visible && w > 0)
                    _lastFullPillWidth = w;
                double rightFreeGap = (m is { HasTray: true } && clusterR > 0) ? (trayAnchor - clusterR) : 0;
                double leftFreeGap = (m is { HasStart: true }) ? (m.StartLeft - leftSafeStart) : 0;
                double fullW = (_autoCompactForSpace && _lastFullPillWidth > w) ? _lastFullPillWidth : w;
                double needW = fullW + gap * 2;
                double compactW = TrackPanel.Visibility == Visibility.Visible
                    ? Math.Max(92.0, w - Math.Max(60.0, TrackPanel.ActualWidth + 10.0))
                    : Math.Max(92.0, w);
                double compactNeedW = compactW + gap * 2;

                bool isLeftAligned = _isEmbeddedInTaskbar || _settings.TaskbarAlignment == "left" || ResolveIsTaskbarLeftAligned();
                if (isLeftAligned)
                {
                    // Classic native taskbar widget placement: left of system tray when clear of open app icons.
                    if (m is { HasTray: true } && (clusterR <= 0 || rightFreeGap >= needW))
                    {
                        targetLeft = trayAnchor - fullW - gap + _settings.OffsetX;
                    }
                    else if (m is { HasStart: true } && leftFreeGap >= needW)
                    {
                        targetLeft = leftSafeStart + _settings.OffsetX;
                    }
                    else if (m is { HasTray: true } && rightFreeGap >= compactNeedW)
                    {
                        wantCompact = true;
                        targetLeft = trayAnchor - compactW - gap + _settings.OffsetX;
                    }
                    else if (m is { HasStart: true } && leftFreeGap >= compactNeedW)
                    {
                        wantCompact = true;
                        targetLeft = leftSafeStart + _settings.OffsetX;
                    }
                    else if (m is { HasStart: true, HasFirstApp: true } && (m.FirstAppLeft - m.StartRight) >= needW)
                    {
                        targetLeft = m.StartRight + gap + _settings.OffsetX;
                    }
                    else
                    {
                        wantCompact = m is { HasTray: true } && clusterR > 0 && rightFreeGap < needW;
                        targetLeft = (m is { HasTray: true } ? trayAnchor - w - gap : mon.WorkLeft + 14.0) + _settings.OffsetX;
                    }
                }
                else
                {
                    if (m is { HasStart: true, HasFirstApp: true } && (m.FirstAppLeft - m.StartRight) >= w + 24)
                        targetLeft = m.StartRight + gap + _settings.OffsetX;
                    else if (m is { HasTray: true } && (clusterR <= 0 || rightFreeGap >= needW))
                        targetLeft = trayAnchor - w - gap + _settings.OffsetX;
                    else if (m is { HasStart: true } && leftFreeGap >= w + 20)
                        targetLeft = m.StartLeft - w - gap + _settings.OffsetX;
                    else if (mon.Right - mon.Left > w + 200 && !string.Equals(_settings.TargetMonitor, "primary", StringComparison.OrdinalIgnoreCase))
                        targetLeft = mon.Right - w - 140 + _settings.OffsetX;
                    else
                        targetLeft = mon.WorkLeft + 14 + _settings.OffsetX;
                }
            }

            if (!trayHidden && m is not null)
                _lastValidLeft = targetLeft;
        }

        if (_settings.ShowTrackText && _settings.DockSlot != "manual" && wantCompact != _autoCompactForSpace)
        {
            _autoCompactForSpace = wantCompact;
            TrackPanel.Visibility = _autoCompactForSpace ? Visibility.Collapsed : Visibility.Visible;
        }
        else if ((!_settings.ShowTrackText || _settings.DockSlot == "manual") && _autoCompactForSpace)
        {
            _autoCompactForSpace = false;
            TrackPanel.Visibility = _settings.ShowTrackText ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_settings.CustomLeft.HasValue)
        {
            double minX = SystemParameters.VirtualScreenLeft;
            double maxX = Math.Max(minX, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - w);
            if (targetLeft < minX || targetLeft > maxX)
                targetLeft = Math.Clamp(targetLeft, mon.Left, Math.Max(mon.Left, mon.Right - w));
            _targetX = Math.Clamp(targetLeft, minX, maxX);
        }
        else
        {
            _targetX = Math.Clamp(targetLeft, mon.Left, Math.Max(mon.Left, mon.Right - w));
        }

        _targetY = targetTop;
        _targetOpacity = targetOpacity;
    }

    private bool SetWindowAboveTarget(IntPtr insertAfter)
    {
        if (!SetWindowPos(_hwnd, insertAfter, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER))
            return false;
        return !IsWindowAbove(_trayHwnd, _hwnd);
    }

    private void LiftOwnPopupsAboveWidget()
    {
        if (_flyoutWindow is { IsVisible: true })
        {
            IntPtr fh = new WindowInteropHelper(_flyoutWindow).Handle;
            if (fh != IntPtr.Zero && IsWindowAbove(_hwnd, fh))
                SetWindowPos(fh, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }
        if (_contextMenuWindow is { IsVisible: true })
        {
            IntPtr ch = new WindowInteropHelper(_contextMenuWindow).Handle;
            if (ch != IntPtr.Zero && IsWindowAbove(_hwnd, ch))
                SetWindowPos(ch, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }
    }

    private bool IsManualPositionOutsideTaskbar()
    {
        if (!_settings.CustomTopOffset.HasValue && !_settings.CustomLeft.HasValue)
            return false;
        var mon = GetMonitorBoundsDip(_trayHwnd);
        double effTrayH = Math.Max(40, _lastStableTrayHeight);
        double restAnchorTop = mon.Bottom - effTrayH;
        double restBottom = mon.Bottom;
        double w = ActualWidth > 20 ? ActualWidth : 220;
        double h = ActualHeight > 10 ? ActualHeight : Height;

        if (_settings.CustomTopOffset.HasValue)
        {
            double expectedTop = restAnchorTop + _settings.CustomTopOffset.Value;
            if (expectedTop < restAnchorTop - 2.0 || expectedTop + h > restBottom + 2.0)
                return true;
        }
        if (_settings.CustomLeft.HasValue)
        {
            double expectedLeft = _settings.CustomLeft.Value;
            if (expectedLeft < mon.Left - 2.0 || expectedLeft + w > mon.Right + 2.0)
                return true;
        }
        return false;
    }

    private bool ShouldUseEmbeddedHost()
    {
        if (App.ForceOverlayFallback || _embedFailedForCurrentTray || _isDragging || _userHidden)
            return false;
        if (!string.Equals(_settings.TaskbarHostMode, "embedded", StringComparison.OrdinalIgnoreCase))
            return false;
        if (_settings.DockSlot == "above-taskbar" || _settings.DockMode == "above-taskbar")
            return false;
        if (IsManualPositionOutsideTaskbar())
            return false;
        return _trayHwnd != IntPtr.Zero && IsWindow(_trayHwnd);
    }

    private bool TryAttachToTaskbar()
    {
        if (_hwnd == IntPtr.Zero || !ShouldUseEmbeddedHost())
        {
            DetachFromTaskbar();
            return false;
        }
        if (_isEmbeddedInTaskbar && _embeddedParentHwnd == _trayHwnd && IsChild(_trayHwnd, _hwnd))
            return true;
        if (_isEmbeddedInTaskbar && _embeddedParentHwnd != _trayHwnd)
            DetachFromTaskbar();
        if (!IsWindowVisible(_trayHwnd))
        {
            _hostStatusReason = "Overlay Fallback (Waiting for taskbar)";
            _settingsWindow?.SetHostStatus(GetHostStatusText());
            return false;
        }

        try
        {
            _savedWinStyle = GetWindowLong(_hwnd, GWL_STYLE);
            _savedWinExStyle = GetWindowLong(_hwnd, GWL_EXSTYLE);
            int childStyle = (_savedWinStyle & ~WS_POPUP) | WS_CHILD | WS_CLIPSIBLINGS;
            if (!_userHidden && !_fullscreenHidden)
                childStyle |= WS_VISIBLE;
            int childExStyle = (_savedWinExStyle & ~WS_EX_TOPMOST) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;

            // Compute resting slot BEFORE attaching so the window lands in place with zero flash at (0,0)
            _cachedMonTrayHwnd = IntPtr.Zero;
            UpdateCachedDpi();
            _isEmbeddedInTaskbar = true;
            ComputeTaskbarTargets();
            _animInitialized = true;
            _animX = _targetX;
            _animY = _targetY;
            _animOpacity = _targetOpacity;

            var clientPt = new POINT
            {
                X = (int)Math.Round(_animX * _dpiScaleX),
                Y = (int)Math.Round(_animY * _dpiScaleY)
            };
            ScreenToClient(_trayHwnd, ref clientPt);

            // Clear cross-process owner before reparenting as WS_CHILD
            SetTrayOwnerHandle(IntPtr.Zero);
            SetWindowLong(_hwnd, GWL_STYLE, childStyle);
            SetWindowLong(_hwnd, GWL_EXSTYLE, childExStyle);
            IntPtr prevParent = SetParent(_hwnd, _trayHwnd);
            int setParentErr = prevParent == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;

            if (!IsChild(_trayHwnd, _hwnd))
            {
                _isEmbeddedInTaskbar = false;
                int err = setParentErr != 0 ? setParentErr : Marshal.GetLastWin32Error();
                _hostStatusReason = $"Overlay Fallback (SetParent error {err})";
                AppLog.WriteError($"SetParent taskbar embed failed (Win32 {err}), falling back to overlay.");
                SetWindowLong(_hwnd, GWL_STYLE, _savedWinStyle);
                SetWindowLong(_hwnd, GWL_EXSTYLE, _savedWinExStyle);
                SetParent(_hwnd, IntPtr.Zero);
                _embedFailedForCurrentTray = true;
                _settingsWindow?.SetHostStatus(GetHostStatusText());
                return false;
            }

            _wasEmbeddedForRecovery = true;
            _embeddedParentHwnd = _trayHwnd;
            _hostStatusReason = "Taskbar-Attached (WS_CHILD)";
            _lastPhysX = clientPt.X;
            _lastPhysY = clientPt.Y;
            _bridgeHwnd = FindWindowExW(_trayHwnd, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null);
            _rebarHwnd = FindWindowExW(_trayHwnd, IntPtr.Zero, "ReBarWindow32", null);
            _notifyHwnd = FindWindowExW(_trayHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
            uint showFlag = (!_userHidden && !_fullscreenHidden) ? SWP_SHOWWINDOW : 0u;
            SetWindowPos(_hwnd, HWND_TOP, clientPt.X, clientPt.Y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED | showFlag);
            ApplyVisualSettings();
            _lastPhysX = int.MinValue;
            _lastPhysY = int.MinValue;
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual));
            _settingsWindow?.SetHostStatus(GetHostStatusText());
            AppLog.Write("Embedded MainWindow inside taskbar (WS_CHILD | WS_CLIPSIBLINGS, native chrome).");
            return true;
        }
        catch (Exception ex)
        {
            _isEmbeddedInTaskbar = false;
            _hostStatusReason = "Overlay Fallback (Attach exception)";
            AppLog.WriteError("TryAttachToTaskbar", ex);
            _embedFailedForCurrentTray = true;
            DetachFromTaskbar();
            _settingsWindow?.SetHostStatus(GetHostStatusText());
            return false;
        }
    }

    private void DetachFromTaskbar(bool clearRecovery = true, int? restorePhysX = null, int? restorePhysY = null)
    {
        if (!_isEmbeddedInTaskbar)
        {
            if (clearRecovery) _wasEmbeddedForRecovery = false;
            UpdateOverlayStatusReason();
            return;
        }
        _isEmbeddedInTaskbar = false;
        _isPillHovered = false;
        _autoCompactForSpace = false;
        if (clearRecovery) _wasEmbeddedForRecovery = false;
        _embeddedParentHwnd = IntPtr.Zero;
        if (_hwnd == IntPtr.Zero || !IsWindow(_hwnd)) return;
        try
        {
            SetParent(_hwnd, IntPtr.Zero);
            int restoreStyle = ((_savedWinStyle != 0 ? _savedWinStyle : GetWindowLong(_hwnd, GWL_STYLE)) & ~(WS_CHILD | WS_CLIPSIBLINGS)) | WS_POPUP;
            if (!_userHidden && !_fullscreenHidden)
                restoreStyle |= WS_VISIBLE;
            int restoreExStyle = (_savedWinExStyle != 0 ? _savedWinExStyle : GetWindowLong(_hwnd, GWL_EXSTYLE)) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            SetWindowLong(_hwnd, GWL_STYLE, restoreStyle);
            SetWindowLong(_hwnd, GWL_EXSTYLE, restoreExStyle);
            _cachedMonTrayHwnd = IntPtr.Zero;
            UpdateCachedDpi();
            _lastPhysX = int.MinValue;
            _lastPhysY = int.MinValue;
            _zOrderDirty = true;
            SyncTrayOwner();
            uint showFlag = (!_userHidden && !_fullscreenHidden) ? SWP_SHOWWINDOW : 0u;
            bool hasRestorePos = restorePhysX.HasValue && restorePhysY.HasValue;
            uint posFlag = hasRestorePos ? 0u : SWP_NOMOVE;
            SetWindowPos(
                _hwnd,
                HWND_TOPMOST,
                hasRestorePos ? restorePhysX!.Value : 0,
                hasRestorePos ? restorePhysY!.Value : 0,
                0,
                0,
                posFlag | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_NOOWNERZORDER | showFlag);
            if (!_preparedForShutdown)
            {
                ApplyVisualSettings();
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(InvalidateVisual));
                UpdateOverlayStatusReason();
                _settingsWindow?.SetHostStatus(GetHostStatusText());
            }
        }
        catch (Exception ex)
        {
            AppLog.WriteError("DetachFromTaskbar", ex);
        }
    }

    private void UpdateOverlayStatusReason()
    {
        if (_isEmbeddedInTaskbar)
            _hostStatusReason = "Taskbar-Attached (Experimental · WS_CHILD)";
        else if (App.ForceOverlayFallback)
            _hostStatusReason = "Overlay Fallback (Explorer restarts)";
        else if (!string.Equals(_settings.TaskbarHostMode, "embedded", StringComparison.OrdinalIgnoreCase))
            _hostStatusReason = "Overlay (Recommended)";
        else if (_settings.DockSlot == "above-taskbar" || _settings.DockMode == "above-taskbar")
            _hostStatusReason = "Overlay Fallback (Above Taskbar)";
        else if (IsManualPositionOutsideTaskbar())
            _hostStatusReason = "Overlay Fallback (Manual position)";
        else if (_trayHwnd != IntPtr.Zero && IsWindow(_trayHwnd) && !IsWindowVisible(_trayHwnd))
            _hostStatusReason = "Overlay Fallback (Waiting for taskbar)";
        else if (_embedFailedForCurrentTray)
        {
            if (!_hostStatusReason.StartsWith("Overlay Fallback (SetParent", StringComparison.Ordinal) &&
                !_hostStatusReason.StartsWith("Overlay Fallback (Attach exception", StringComparison.Ordinal) &&
                !_hostStatusReason.StartsWith("Overlay Fallback (Taskbar rejected", StringComparison.Ordinal))
                _hostStatusReason = "Overlay Fallback (Attach unavailable)";
        }
        else
            _hostStatusReason = "Overlay Fallback (Temporary)";
    }

    public string GetHostStatusText()
    {
        UpdateOverlayStatusReason();
        return _hostStatusReason;
    }

    public string BuildDiagnosticsReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"PulseBar Diagnostics ({DateTime.Now:yyyy-MM-dd HH:mm:ss})");
        sb.AppendLine($"OS: {Environment.OSVersion}");
        sb.AppendLine($"Host Status: {GetHostStatusText()}");
        sb.AppendLine($"Config Host Mode: {_settings.TaskbarHostMode} | DockSlot: {_settings.DockSlot} | TargetMonitor: {_settings.TargetMonitor}");
        sb.AppendLine($"Embedded: {_isEmbeddedInTaskbar} | ForceFallback: {App.ForceOverlayFallback} | TrayValid: {_trayHwnd != IntPtr.Zero && IsWindow(_trayHwnd)}");
        sb.AppendLine($"DPI: {_dpiScaleX:F2}x / {_dpiScaleY:F2}x | FullscreenHidden: {_fullscreenHidden} | UserHidden: {_userHidden} | Offscreen: {_isOffscreenHidden}");
        var (diagX, diagY) = GetWidgetScreenOriginDip();
        sb.AppendLine($"TrayH: {_lastStableTrayHeight:F1} | AutoHide: {IsTaskbarAutoHideEnabled()} | HideFS: {_settings.Performance.HideOnFullscreen} | TrayHidden: {_wasTrayHidden} | Pos: {diagX:F0},{diagY:F0} ({ActualWidth:F0}x{ActualHeight:F0})");
        long privateMb = 0;
        try
        {
            using var self = Process.GetCurrentProcess();
            privateMb = self.PrivateMemorySize64 / (1024 * 1024);
        }
        catch { }
        long managedMb = GC.GetTotalMemory(false) / (1024 * 1024);
        var uptime = TimeSpan.FromMilliseconds(Math.Max(0, Environment.TickCount64 - _startedTicks));
        string presetName = _presets.FirstOrDefault(p => p.Id == _settings.ActivePresetId)?.Name ?? _settings.ActivePresetId;
        sb.AppendLine($"WorkingSet: {Environment.WorkingSet / (1024 * 1024)} MB | PrivateMem: {privateMb} MB | ManagedHeap: {managedMb} MB");
        sb.AppendLine($"Uptime: {(int)uptime.TotalHours}h {uptime.Minutes}m {uptime.Seconds}s | Sessions: {_engine.ActiveSessionCount} | Device: {_engine.GetDefaultOutputDeviceName()}");
        sb.AppendLine($"Theme: {_settings.Aesthetic} | Flyout: {_settings.FlyoutTheme} (Compact={_settings.FlyoutCompact}, R={_settings.FlyoutCornerRadius:F0}) | Preset: {presetName}");
        string errLog = Path.Combine(AppLog.LogDir, "pulsebar-error.log");
        if (File.Exists(errLog))
        {
            try
            {
                var lines = File.ReadAllLines(errLog);
                sb.AppendLine("--- Recent Errors ---");
                foreach (var line in lines.TakeLast(8))
                    sb.AppendLine(line);
            }
            catch { }
        }
        return sb.ToString();
    }

    private (double Left, double Top) GetWidgetScreenOriginDip()
    {
        if (_hwnd != IntPtr.Zero && IsWindow(_hwnd) && GetWindowRect(_hwnd, out RECT wr))
            return (wr.Left / _dpiScaleX, wr.Top / _dpiScaleY);
        return (Left, Top);
    }

    private void EnsureTopmostAboveTaskbar(bool force = false)
    {
        if (_hwnd == IntPtr.Zero || _userHidden || _fullscreenHidden || Visibility != Visibility.Visible || _isOffscreenHidden)
            return;

        if (_isEmbeddedInTaskbar)
        {
            if (!IsChild(_trayHwnd, _hwnd))
            {
                if (_trayHwnd == IntPtr.Zero || !IsWindow(_trayHwnd))
                {
                    _isEmbeddedInTaskbar = false;
                    _embeddedParentHwnd = IntPtr.Zero;
                    // Keep _wasEmbeddedForRecovery armed so OnClosed recreates after Explorer dies
                }
                else
                {
                    _embedEjectCount++;
                    if (_embedEjectCount >= 2)
                    {
                        _embedFailedForCurrentTray = true;
                        _hostStatusReason = "Overlay Fallback (Taskbar rejected attach)";
                        AppLog.WriteError("Explorer ejected attached child repeatedly; staying in overlay fallback for this taskbar.");
                    }
                    DetachFromTaskbar(clearRecovery: _embedEjectCount >= 2);
                }
                return;
            }
            bool bridgeAbove =
                (_bridgeHwnd != IntPtr.Zero && IsWindow(_bridgeHwnd) && IsWindowAbove(_bridgeHwnd, _hwnd)) ||
                (_rebarHwnd != IntPtr.Zero && IsWindow(_rebarHwnd) && IsWindowAbove(_rebarHwnd, _hwnd)) ||
                (_notifyHwnd != IntPtr.Zero && IsWindow(_notifyHwnd) && IsWindowAbove(_notifyHwnd, _hwnd));
            if (force || bridgeAbove)
                SetWindowPos(_hwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            return;
        }

        long nowTicks = Environment.TickCount64;
        bool lostTopmost = (GetWindowLong(_hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) == 0;
        bool trayAbove = IsWindowAbove(_trayHwnd, _hwnd);
        if (!force && !lostTopmost)
        {
            if (!trayAbove && (nowTicks < _shellSettleUntilTicks || nowTicks - _lastEnsureTopmostTicks < 500))
                return;
            if (trayAbove && nowTicks - _lastEnsureTopmostTicks < 120)
                return;
            if (!trayAbove && IsAltTabOrShellOverlayActive())
                return;
        }
        _lastEnsureTopmostTicks = nowTicks;
        if (!force && !lostTopmost && !trayAbove)
            return;

        if (_trayHwnd != IntPtr.Zero)
        {
            IntPtr prev = GetWindow(_trayHwnd, GW_HWNDPREV);
            if (prev == _hwnd && !lostTopmost)
                return;
            if (prev != IntPtr.Zero && prev != _hwnd && (GetWindowLong(prev, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0 && !IsShellPopupWindow(prev))
            {
                GetWindowThreadProcessId(prev, out uint prevPid);
                if (!IsShellHostProcess(prevPid) && SetWindowAboveTarget(prev))
                {
                    if (_flyoutWindow is { IsVisible: true } || _contextMenuWindow is { IsVisible: true })
                        LiftOwnPopupsAboveWidget();
                    return;
                }
            }
        }
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        if (_flyoutWindow is { IsVisible: true } || _contextMenuWindow is { IsVisible: true })
            LiftOwnPopupsAboveWidget();
    }

    private void SyncTrayOwner()
    {
        if (_hwnd == IntPtr.Zero || _isEmbeddedInTaskbar)
        {
            _ownerTrayHwnd = IntPtr.Zero;
            return;
        }
        bool floating = _settings.DockSlot == "manual" && IsManualPositionOutsideTaskbar();
        IntPtr desired = (!floating && _trayHwnd != IntPtr.Zero && IsWindow(_trayHwnd))
            ? _trayHwnd
            : IntPtr.Zero;
        SetTrayOwnerHandle(desired);
    }

    private void SetTrayOwnerHandle(IntPtr desired)
    {
        if (_hwnd == IntPtr.Zero || _ownerTrayHwnd == desired) return;
        _ownerTrayHwnd = desired;
        if (IntPtr.Size == 8)
            SetWindowLongPtr64(_hwnd, GWL_HWNDPARENT, desired);
        else
            SetWindowLong32(_hwnd, GWL_HWNDPARENT, desired.ToInt32());
    }

    private bool IsAltTabOrShellOverlayActive()
    {
        if ((GetAsyncKeyState(VK_MENU) & 0x8000) != 0)
            return true;
        return IsAnyShellPopupForeground();
    }

    private bool IsAnyShellPopupForeground()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == _hwnd || fg == _trayHwnd || fg == GetShellWindow())
            return false;
        _fgClassSb.Clear();
        if (GetClassName(fg, _fgClassSb, _fgClassSb.Capacity) > 0)
        {
            string cls = _fgClassSb.ToString();
            if (cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW")
                return false;
            if (IsShellWindowClass(cls))
                return true;
        }
        GetWindowThreadProcessId(fg, out uint fgPid);
        if (fgPid == 0 || fgPid == _ownPid) return false;
        return IsShellHostProcess(fgPid);
    }

    private static bool IsShellWindowClass(string cls) =>
        cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW" or
            "ControlCenterWindow" or "TopLevelWindowForXamlIsland" or "XamlExplorerHostIslandWindow" or
            "Xaml_WindowedPopupClass" or "Microsoft.UI.Content.DesktopChildSiteBridge" or "Windows.Internal.Shell.TabProxyWindow" or
            "Windows.UI.Core.CoreWindow" or "Windows.UI.Input.InputSite.WindowClass" or
            "Shell_InputSwitchTopLevelWindow" or "ForegroundStaging" or "PopupHost" or
            "DropDown" or "NativeHWNDHost" or "SearchPane" or "NotifyIconOverflowWindow" or
            "MultitaskingViewFrame" or "TaskListThumbnailWnd" or "TaskListOverlayWnd" or "Shell_Dim" or
            "TaskSwitcherWnd" or "TaskSwitcherOverlayWnd";

    private bool IsShellPopupWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        _fgClassSb.Clear();
        if (GetClassName(hWnd, _fgClassSb, _fgClassSb.Capacity) <= 0) return false;
        return IsShellWindowClass(_fgClassSb.ToString());
    }

    private bool IsShellHostProcess(uint pid)
    {
        if (pid == 0) return false;
        if (pid == _lastShellCheckPid) return _lastShellCheckResult;
        bool isShell = false;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            string name = proc.ProcessName;
            isShell =
                string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "ShellExperienceHost", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "SearchHost", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "SearchApp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "SearchUI", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "TextInputHost", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "LockApp", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Widgets", StringComparison.OrdinalIgnoreCase);
        }
        catch { }
        _lastShellCheckPid = pid;
        _lastShellCheckResult = isShell;
        return isShell;
    }

    private static bool IsWindowAbove(IntPtr candidateAbove, IntPtr targetBelow)
    {
        if (candidateAbove == IntPtr.Zero || targetBelow == IntPtr.Zero || candidateAbove == targetBelow)
            return false;
        IntPtr cur = targetBelow;
        for (int i = 0; i < 128; i++)
        {
            cur = GetWindow(cur, GW_HWNDPREV);
            if (cur == IntPtr.Zero || cur == targetBelow) return false;
            if (cur == candidateAbove) return true;
        }
        return false;
    }

    private static bool IsCursorOverWindow(Window win, double scaleX, double scaleY, double pad = 8)
    {
        if (!win.IsVisible || !GetCursorPos(out POINT pt)) return false;
        double cx = pt.X / scaleX;
        double cy = pt.Y / scaleY;
        IntPtr h = new WindowInteropHelper(win).Handle;
        if (h != IntPtr.Zero && IsWindow(h) && GetWindowRect(h, out RECT wr))
        {
            double l = wr.Left / scaleX;
            double t = wr.Top / scaleY;
            double r = wr.Right / scaleX;
            double b = wr.Bottom / scaleY;
            return cx >= l - pad && cx <= r + pad && cy >= t - pad && cy <= b + pad;
        }
        return cx >= win.Left - pad && cx <= win.Left + win.ActualWidth + pad
            && cy >= win.Top - pad && cy <= win.Top + win.ActualHeight + pad;
    }

    private void EnterFullscreenHidden()
    {
        if (_fullscreenHidden) return;
        _fullscreenHidden = true;
        _zOrderWatchUntilTicks = 0;
        _vsyncUntilTicks = 0;
        if (_vsyncHooked)
        {
            _vsyncHooked = false;
            CompositionTarget.Rendering -= OnVSyncRendering;
        }
        SetClickThrough(true);
        if (Visibility == Visibility.Visible) Visibility = Visibility.Hidden;
        Visualizer.SetHostVisible(false);
        ApplyPowerEcoState();
    }

    private void ExitFullscreenHidden()
    {
        if (!_fullscreenHidden) return;
        _fullscreenHidden = false;
        _cachedMonTrayHwnd = IntPtr.Zero;
        _lastPhysX = int.MinValue;
        _lastPhysY = int.MinValue;
        UpdateCachedDpi();
        RefreshMonitorCache(force: true);
        if (!_userHidden)
        {
            if (ShouldUseEmbeddedHost())
                TryAttachToTaskbar();
            SetClickThrough(false);
            ApplyPowerEcoState();
            StartVSyncBurst(600);
            SyncWithTaskbar(forceShow: true);
            EnsureTopmostAboveTaskbar(force: true);
            if (_settings.DockSlot != "manual")
                _ = RefreshTaskbarMetricsAsync();
        }
    }

    private bool IsRealFullscreenActive()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == GetShellWindow()) return false;
        GetWindowThreadProcessId(fg, out uint fgPid);
        if (fgPid == _ownPid) return false;

        if (_trayHwnd != IntPtr.Zero)
        {
            IntPtr fgMon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
            IntPtr trayMon = MonitorFromWindow(_trayHwnd, MONITOR_DEFAULTTONEAREST);
            if (fgMon != IntPtr.Zero && trayMon != IntPtr.Zero && fgMon != trayMon)
                return false;
        }
        if (IsShellPopupWindow(fg) || IsShellHostProcess(fgPid))
            return false;

        int state = 0;
        bool hasState = SHQueryUserNotificationState(out state) == 0;
        if (hasState && (state == 3 || state == 4))
            return true;

        if (GetWindowRect(fg, out RECT r))
        {
            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            IntPtr mon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            bool coversMonitor;
            if (GetMonitorInfoW(mon, ref mi))
                coversMonitor = w >= (mi.rcMonitor.Right - mi.rcMonitor.Left) - 4 && h >= (mi.rcMonitor.Bottom - mi.rcMonitor.Top) - 4;
            else
                coversMonitor = (w / _dpiScaleX) >= SystemParameters.PrimaryScreenWidth - 4 && (h / _dpiScaleY) >= SystemParameters.PrimaryScreenHeight - 4;

            if (!coversMonitor) return false;
            if (hasState && state == 2) return true;

            // Avoid false hiding on maximized custom-titlebar apps (e.g., Chrome/Discord/VS Code) when taskbar auto-hide is enabled.
            if (IsZoomed(fg)) return false;

            // Catch borderless-windowed games and F11 fullscreen apps when Win11 reports QUNS_ACCEPTS_NOTIFICATIONS (5).
            int style = GetWindowLong(fg, GWL_STYLE);
            return (style & WS_CAPTION) == 0;
        }
        return false;
    }

    private void RefreshTitleLayout()
    {
        double titleH = Math.Ceiling(TitleText.FontSize * 1.42);
        TitleClip.Height = titleH;
        TitleCanvas.Height = titleH;
        Canvas.SetTop(TitleText, 0);

        bool allowScroll = _settings.ScrollLongTitles && _settings.ShowTrackText;
        TitleText.TextTrimming = allowScroll ? TextTrimming.None : TextTrimming.CharacterEllipsis;
        TitleText.MaxWidth = allowScroll ? double.PositiveInfinity : TrackPanel.MaxWidth;
        TitleText.Measure(new Size(double.PositiveInfinity, titleH));

        double textW = Math.Ceiling(TitleText.DesiredSize.Width) + 1;
        double cap = Math.Max(28, TrackPanel.MaxWidth);
        double clipW = Math.Clamp(textW, 28, cap);
        TitleClip.Width = clipW;
        TitleCanvas.Width = clipW;

        double overflow = Math.Max(0, textW - clipW);
        _marqueeMaxScroll = overflow;
        _marqueeOffset = 0;
        _marqueeDir = 1;
        _marqueePauseTicks = 30;
        Canvas.SetLeft(TitleText, 0);

        if (allowScroll && _isPlayingCurrent && overflow > 2)
        {
            if (!_marqueeTimer.IsEnabled) _marqueeTimer.Start();
        }
        else
        {
            _marqueeTimer.Stop();
        }
    }

    private void OnMarqueeTick(object? sender, EventArgs e)
    {
        if (!_settings.ScrollLongTitles || !_isPlayingCurrent || _marqueeMaxScroll <= 2 || !_settings.ShowTrackText)
        {
            _marqueeTimer.Stop();
            _marqueeOffset = 0;
            Canvas.SetLeft(TitleText, 0);
            return;
        }

        if (IsMouseOver || _isOffscreenHidden || _fullscreenHidden || _trayCloaked || Visibility != Visibility.Visible) return;

        if (_marqueePauseTicks > 0)
        {
            _marqueePauseTicks--;
            return;
        }

        _marqueeOffset += _marqueeDir * 1.4;
        if (_marqueeOffset >= _marqueeMaxScroll)
        {
            _marqueeOffset = _marqueeMaxScroll;
            _marqueeDir = -1;
            _marqueePauseTicks = 18;
        }
        else if (_marqueeOffset <= 0)
        {
            _marqueeOffset = 0;
            _marqueeDir = 1;
            _marqueePauseTicks = 18;
        }
        Canvas.SetLeft(TitleText, -_marqueeOffset);
    }

    private Color ResolveWaveformAccentColor(VisualizerPreset? preset, bool isLight)
    {
        var p = preset ?? _presets.FirstOrDefault(x => x.Id == _settings.ActivePresetId) ?? _presets.FirstOrDefault();
        if (p is not null)
        {
            if (p.ColorMode == "monochrome")
                return isLight ? Color.FromRgb(30, 41, 59) : Color.FromRgb(241, 245, 249);
            if (p.ColorMode == "custom")
                return VisualizerCanvas.ParseHex(p.CustomPrimary, Color.FromRgb(59, 130, 246));
        }
        return _lastTrack?.PrimaryColor ?? Color.FromRgb(59, 130, 246);
    }

    private void UpdateProgressBarBrush(VisualizerPreset? preset = null)
    {
        bool isLight = ResolveIsLightTheme(_settings.TaskbarTheme);
        Color accent = ResolveWaveformAccentColor(preset, isLight);
        if (_progressAccentBrush.Color != accent)
        {
            _progressAccentBrush = CreateFrozenBrush(accent);
            TaskbarProgressFill.Background = _progressAccentBrush;
        }
    }

    private void ApplyProgressBarGeometry(double cornerR, double fs)
    {
        bool isAmbient = _settings.Aesthetic == "ambient-strip";
        bool noVisibleBox = _settings.Aesthetic == "borderless" || UsesSeamlessTaskbarChrome();
        double bottom = (isAmbient || noVisibleBox) ? 0.0 : 1.0;
        double leftInset;
        double rightInset;
        if (noVisibleBox)
        {
            double btnGlyphPad = InlineControlsPanel.Visibility == Visibility.Visible
                ? Math.Max(0.0, Math.Round((InlineNextBtn.Width - InlineNextBtn.FontSize) * 0.5 + 1.0))
                : 0.0;
            leftInset = PillContainer.Padding.Left;
            rightInset = PillContainer.Padding.Right + btnGlyphPad;
        }
        else if (isAmbient)
        {
            leftInset = 0.0;
            rightInset = 0.0;
        }
        else
        {
            double inset = 0.0;
            if (cornerR > 3.0)
            {
                double chordY = cornerR - 3.0;
                double innerOffset = cornerR - Math.Sqrt(Math.Max(0.0, cornerR * cornerR - chordY * chordY));
                inset = Math.Max(5.0, Math.Ceiling(innerOffset));
            }
            leftInset = inset;
            rightInset = inset;
        }
        TaskbarProgressTrack.Margin = new Thickness(leftInset, 0, rightInset, bottom);
        var cr = isAmbient ? new CornerRadius(0, 0, 2, 2) : new CornerRadius(1);
        TaskbarProgressTrack.CornerRadius = cr;
        TaskbarProgressFill.CornerRadius = cr;
    }

    private void SyncAmbientStripBorder()
    {
        if (_settings.Aesthetic != "ambient-strip" || UsesSeamlessTaskbarChrome()) return;
        var desired = TaskbarProgressTrack.Visibility == Visibility.Visible
            ? new Thickness(0)
            : new Thickness(0, 0, 0, 2);
        if (PillContainer.BorderThickness != desired)
            PillContainer.BorderThickness = desired;
    }

    private void UpdateTaskbarProgressUi(bool forceQuery)
    {
        if (!_settings.ShowTaskbarProgress || _lastTrack is null)
        {
            if (TaskbarProgressTrack.Visibility != Visibility.Collapsed)
            {
                TaskbarProgressTrack.Visibility = Visibility.Collapsed;
                SyncAmbientStripBorder();
            }
            return;
        }

        long now = Environment.TickCount64;
        double estPos = _progressBasePosSec;
        if (_isPlayingCurrent && _progressSampleTicks > 0)
            estPos += Math.Max(0, (now - _progressSampleTicks) / 1000.0);

        if (_progressDurSec > 0.1)
        {
            double frac = Math.Clamp(estPos / _progressDurSec, 0.0, 1.0);
            if (TaskbarProgressTrack.Visibility != Visibility.Visible)
            {
                TaskbarProgressTrack.Visibility = Visibility.Visible;
                SyncAmbientStripBorder();
            }
            if (Math.Abs(TaskbarProgressScale.ScaleX - frac) > 0.002)
                TaskbarProgressScale.ScaleX = frac;
        }
        else if (TaskbarProgressTrack.Visibility != Visibility.Collapsed)
        {
            TaskbarProgressTrack.Visibility = Visibility.Collapsed;
            SyncAmbientStripBorder();
        }

        bool shouldPoll = forceQuery || _progressSampleTicks == 0 || (_isPlayingCurrent && now - _lastProgressRefreshTicks >= 4000);
        if (!shouldPoll) return;
        if (Interlocked.CompareExchange(ref _progressQueryRunning, 1, 0) != 0) return;

        _lastProgressRefreshTicks = now;
        int seq = Volatile.Read(ref _progressQuerySeq);
        double fallbackPos = _lastTrack.PositionSec;
        double fallbackDur = _lastTrack.DurationSec;
        _ = Task.Run(() =>
        {
            double qPos = fallbackPos;
            double qDur = fallbackDur;
            try
            {
                var (pos, dur, _) = _engine.GetLiveTimeline();
                if (dur > 0.1)
                {
                    qPos = pos;
                    qDur = dur;
                }
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _progressQueryRunning, 0);
            }

            if (Dispatcher.HasShutdownStarted) return;
            _ = Dispatcher.BeginInvoke(() =>
            {
                if (seq != Volatile.Read(ref _progressQuerySeq) || !_settings.ShowTaskbarProgress || _lastTrack is null)
                    return;
                _progressBasePosSec = qPos;
                _progressDurSec = qDur;
                _progressSampleTicks = Environment.TickCount64;
                if (_progressDurSec <= 0.1)
                {
                    if (TaskbarProgressTrack.Visibility != Visibility.Collapsed)
                    {
                        TaskbarProgressTrack.Visibility = Visibility.Collapsed;
                        SyncAmbientStripBorder();
                    }
                    return;
                }
                double frac = Math.Clamp(_progressBasePosSec / _progressDurSec, 0.0, 1.0);
                if (TaskbarProgressTrack.Visibility != Visibility.Visible)
                {
                    TaskbarProgressTrack.Visibility = Visibility.Visible;
                    SyncAmbientStripBorder();
                }
                if (Math.Abs(TaskbarProgressScale.ScaleX - frac) > 0.002)
                    TaskbarProgressScale.ScaleX = frac;
            });
        });
    }

    private void OnOutputDeviceChanged(string deviceName)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_lastTrack is not null)
                _lastTrack = _lastTrack with { OutputDeviceName = deviceName };
            _flyoutWindow?.UpdateOutputDevice(deviceName);
        });
    }

    private void SyncFlyoutThemeIfVisible()
    {
        if (_flyoutWindow is not { IsVisible: true }) return;
        if (_settings.FlyoutTheme is not ("album-tint" or "acrylic" or "match-pill")) return;
        _flyoutWindow.ApplyTheme(
            ResolveIsLightTheme(_settings.TaskbarTheme),
            _settings.FlyoutTheme,
            _settings.FlyoutOpacity <= 0 ? 0.48 : _settings.FlyoutOpacity,
            _settings.Aesthetic,
            _settings.Performance.LowGpuFlatMode,
            _settings.FontScale <= 0 ? 1.0 : _settings.FontScale,
            _lastTrack?.PrimaryColor,
            _lastTrack?.SecondaryColor,
            _settings.FlyoutCornerRadius,
            _settings.FlyoutCompact,
            _settings.ShowFlyoutVolume,
            _settings.ShowFlyoutOutput,
            _settings.FlyoutTintStrength);
    }

    private void OnTrackChanged(MediaTrackInfo? track)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            _lastTrack = track;
            if (track is null)
            {
                _isPlayingCurrent = false;
                Interlocked.Increment(ref _progressQuerySeq);
                _progressBasePosSec = 0;
                _progressDurSec = 0;
                _progressSampleTicks = 0;
                UpdateTaskbarProgressUi(forceQuery: false);
                string idleTitle = _settings.FilterMode == "music-only" ? "Music Only (Idle)" : "No Active Media";
                if (!string.Equals(TitleText.Text, idleTitle, StringComparison.Ordinal))
                {
                    TitleText.Text = idleTitle;
                    RefreshTitleLayout();
                }
                else
                {
                    _marqueeTimer.Stop();
                }
                ArtistText.Text = "PulseBar";
                InlinePlayBtn.Content = "\uE768";
                InlinePlayBtn.IsEnabled = false;
                InlinePrevBtn.IsEnabled = false;
                InlineNextBtn.IsEnabled = false;
                ArtImageBrush.ImageSource = null;
                ArtRect.Visibility = Visibility.Collapsed;
                ArtFallbackGlyph.Text = "\uE8D6";
                ArtFallbackGlyph.Foreground = _idleBlueFgBrush;
                ArtFrame.Background = _idleBlueBgBrush;
                ArtFallbackGlyph.Visibility = Visibility.Visible;
                _cachedArtSource = null;
                _renderedThumbHash = 0;
                if (_settings.Aesthetic is "ambient-strip" or "fluent-mica")
                    UpdatePillSurface();
                Visualizer.SetPlaybackState(false, Colors.SteelBlue, Colors.SkyBlue);
                OnBassEnergySampled(0f);
                _trayTooltip = "PulseBar - Idle";
                AddOrUpdateTrayIcon();
                if (_flyoutWindow is { IsVisible: true })
                    _flyoutWindow.UpdateTrack(null, _settings.FilterMode, null);
                if (_settings.HideWhenNoMedia)
                    SyncWithTaskbar(forceShow: false);
                return;
            }

            _isPlayingCurrent = track.IsPlaying;
            bool titleChanged = !string.Equals(TitleText.Text, track.Title, StringComparison.Ordinal);
            if (titleChanged)
            {
                TitleText.Text = track.Title;
                RefreshTitleLayout();
            }
            else if (_settings.ScrollLongTitles && _settings.ShowTrackText && _marqueeMaxScroll > 2)
            {
                if (_isPlayingCurrent && !_marqueeTimer.IsEnabled) _marqueeTimer.Start();
                else if (!_isPlayingCurrent && _marqueeTimer.IsEnabled) _marqueeTimer.Stop();
            }
            ArtistText.Text = string.IsNullOrWhiteSpace(track.Artist) || string.Equals(track.Artist, track.AppName, StringComparison.OrdinalIgnoreCase)
                ? track.AppName
                : $"{track.Artist} · {track.AppName}";

            InlinePlayBtn.Content = track.IsPlaying ? "\uE769" : "\uE768";
            InlinePlayBtn.IsEnabled = track.CanPlayPause;
            InlinePrevBtn.IsEnabled = track.CanGoPrevious;
            InlineNextBtn.IsEnabled = track.CanGoNext;

            if (_settings.Aesthetic is "ambient-strip" or "fluent-mica")
                UpdatePillSurface();
            if (_settings.ShowTaskbarProgress)
                UpdateProgressBarBrush();
            Interlocked.Increment(ref _progressQuerySeq);
            _progressBasePosSec = track.PositionSec;
            _progressDurSec = track.DurationSec;
            _progressSampleTicks = Environment.TickCount64;
            _lastProgressRefreshTicks = 0;
            UpdateTaskbarProgressUi(forceQuery: true);
            if (_settings.HideWhenNoMedia)
                SyncWithTaskbar(forceShow: false);
            Visualizer.SetPlaybackState(track.IsPlaying, track.PrimaryColor, track.SecondaryColor);
            if (!track.IsPlaying) OnBassEnergySampled(0f);

            _trayTooltip = $"PulseBar ({track.AppName}): {track.Title}";
            AddOrUpdateTrayIcon();

            bool thumbPending = false;
            if (track.ThumbnailBytes is not null)
            {
                if (track.ThumbnailHash == _renderedThumbHash && _cachedArtSource is not null)
                {
                    ArtFallbackGlyph.Visibility = Visibility.Collapsed;
                    if (!ReferenceEquals(ArtFrame.Background, _trayArtBgBrush))
                        ArtFrame.Background = _trayArtBgBrush;
                    thumbPending = true;
                }
                else if (_artBitmapCache.TryGetValue(track.ThumbnailHash, out var cachedBmp))
                {
                    _cachedArtSource = cachedBmp;
                    _renderedThumbHash = track.ThumbnailHash;
                    ArtImageBrush.ImageSource = _cachedArtSource;
                    ArtRect.Visibility = Visibility.Visible;
                    ArtFallbackGlyph.Visibility = Visibility.Collapsed;
                    if (!ReferenceEquals(ArtFrame.Background, _trayArtBgBrush))
                        ArtFrame.Background = _trayArtBgBrush;
                    thumbPending = true;
                }
                else
                {
                    thumbPending = true;
                    int seq = Interlocked.Increment(ref _artDecodeSeq);
                    byte[] artBytes = track.ThumbnailBytes;
                    ulong artHash = track.ThumbnailHash;
                    int displayDecodePx = _settings.Performance.MaxArtDecodePx <= 32 ? 96 : Math.Clamp(_settings.Performance.MaxArtDecodePx, 64, 128);
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            using var ms = new MemoryStream(artBytes);
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.DecodePixelWidth = displayDecodePx;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();

                            Dispatcher.BeginInvoke(() =>
                            {
                                if (seq != Volatile.Read(ref _artDecodeSeq) || _lastTrack is null || _lastTrack.ThumbnailHash != artHash)
                                    return;
                                _cachedArtSource = bmp;
                                _renderedThumbHash = artHash;
                                _lastTrack = _lastTrack with { ThumbnailBytes = null };
                                CacheArtBitmap(artHash, bmp);
                                ArtImageBrush.ImageSource = bmp;
                                ArtRect.Visibility = Visibility.Visible;
                                ArtFallbackGlyph.Visibility = Visibility.Collapsed;
                                if (!ReferenceEquals(ArtFrame.Background, _trayArtBgBrush))
                                    ArtFrame.Background = _trayArtBgBrush;
                                if (_flyoutWindow is { IsVisible: true })
                                {
                                    SyncFlyoutThemeIfVisible();
                                    _flyoutWindow.UpdateTrack(_lastTrack, _settings.FilterMode, bmp);
                                }
                            });
                        }
                        catch
                        {
                            Dispatcher.BeginInvoke(() =>
                            {
                                if (seq != Volatile.Read(ref _artDecodeSeq)) return;
                                _cachedArtSource = null;
                                _renderedThumbHash = 0;
                                ArtImageBrush.ImageSource = null;
                                ArtRect.Visibility = Visibility.Collapsed;
                            });
                        }
                    });
                }
            }

            if (!thumbPending)
            {
                Interlocked.Increment(ref _artDecodeSeq);
                _cachedArtSource = null;
                _renderedThumbHash = 0;
                ArtImageBrush.ImageSource = null;
                ArtRect.Visibility = Visibility.Collapsed;
                string lower = $"{track.AppId} {track.AppName}".ToLowerInvariant();
                bool isBrowser = lower.Contains("edge") || lower.Contains("chrome") || lower.Contains("brave") || lower.Contains("firefox") || lower.Contains("opera");
                ArtFallbackGlyph.Text = isBrowser ? "\uE774" : track.MediaType == "video" ? "\uE714" : "\uE8D6";
                ArtFallbackGlyph.Foreground = CreateFrozenBrush(track.PrimaryColor);
                ArtFrame.Background = CreateFrozenBrush(Color.FromArgb(46, track.PrimaryColor.R, track.PrimaryColor.G, track.PrimaryColor.B));
                ArtFallbackGlyph.Visibility = Visibility.Visible;
            }

            if (_flyoutWindow is { IsVisible: true })
            {
                SyncFlyoutThemeIfVisible();
                _flyoutWindow.UpdateTrack(track, _settings.FilterMode, _cachedArtSource);
            }
        });
    }

    private void CacheArtBitmap(ulong hash, ImageSource bmp)
    {
        if (hash == 0) return;
        if (_artBitmapCache.ContainsKey(hash))
        {
            _artCacheOrder.Remove(hash);
            _artCacheOrder.AddFirst(hash);
            return;
        }
        _artBitmapCache[hash] = bmp;
        _artCacheOrder.AddFirst(hash);
        while (_artCacheOrder.Count > 2)
        {
            ulong oldest = _artCacheOrder.Last!.Value;
            _artCacheOrder.RemoveLast();
            _artBitmapCache.Remove(oldest);
        }
    }

    private void OnWidgetMouseGenericDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            _engine.CycleNextSession();
            e.Handled = true;
        }
    }

    private void OnWidgetMouseWheel(object sender, MouseWheelEventArgs e)
    {
        string action = _settings.ScrollAction;
        if (action == "off") return;

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && _lastTrack is { CanSeek: true } && _progressDurSec > 1)
        {
            double nowPos = _progressBasePosSec;
            if (_isPlayingCurrent && _progressSampleTicks > 0)
                nowPos += Math.Max(0, (Environment.TickCount64 - _progressSampleTicks) / 1000.0);
            double targetSec = Math.Clamp(nowPos + (e.Delta > 0 ? 5.0 : -5.0), 0.0, _progressDurSec);
            _progressBasePosSec = targetSec;
            _progressSampleTicks = Environment.TickCount64;
            UpdateTaskbarProgressUi(forceQuery: false);
            _ = _engine.SeekAsync(targetSec);
            e.Handled = true;
            return;
        }

        if (action == "app-volume")
        {
            int deltaStep = e.Delta > 0 ? 1 : -1;
            Interlocked.Add(ref _pendingVolDeltaSteps, deltaStep);
            if (Interlocked.CompareExchange(ref _volWheelRunning, 1, 0) == 0)
            {
                _ = Task.Run(() =>
                {
                    try
                    {
                        while (true)
                        {
                            int steps = Interlocked.Exchange(ref _pendingVolDeltaSteps, 0);
                            if (steps == 0) break;
                            _engine.AdjustActiveAppVolume(steps * 0.05f);
                        }
                        Dispatcher.BeginInvoke(() =>
                        {
                            if (_flyoutWindow is { IsVisible: true })
                                _flyoutWindow.RefreshAppVolume();
                        });
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _volWheelRunning, 0);
                        if (Volatile.Read(ref _pendingVolDeltaSteps) != 0 &&
                            Interlocked.CompareExchange(ref _volWheelRunning, 1, 0) == 0)
                        {
                            _ = Task.Run(() =>
                            {
                                try
                                {
                                    int rem = Interlocked.Exchange(ref _pendingVolDeltaSteps, 0);
                                    if (rem != 0) _engine.AdjustActiveAppVolume(rem * 0.05f);
                                }
                                finally { Interlocked.Exchange(ref _volWheelRunning, 0); }
                            });
                        }
                    }
                });
            }
            e.Handled = true;
            return;
        }

        long now = Environment.TickCount64;
        if (now - _lastWheelSwitchTicks < 240) return;
        _lastWheelSwitchTicks = now;
        _engine.CycleNextSession();
        e.Handled = true;
    }

    private async void OnWidgetRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        string action = string.IsNullOrWhiteSpace(_settings.RightClickAction) ? "menu" : _settings.RightClickAction;
        if (action == "menu")
        {
            e.Handled = true;
            ShowContextMenu(fromTray: false);
            return;
        }

        if (FindVisualParent<Button>(e.OriginalSource as DependencyObject) is not null)
            return;

        e.Handled = true;
        try
        {
            switch (action)
            {
                case "play-pause":
                    await _engine.TogglePlayPauseAsync();
                    break;
                case "next-track":
                    await _engine.NextTrackAsync();
                    break;
                case "switch-session":
                    _engine.CycleNextSession();
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLog.WriteError($"OnWidgetRightButtonUp({action})", ex);
        }
    }

    private static bool IsPrimaryMouseButtonDown()
    {
        int vk = GetSystemMetrics(SM_SWAPBUTTON) != 0 ? VK_RBUTTON : VK_LBUTTON;
        return (GetAsyncKeyState(vk) & 0x8000) != 0;
    }

    private void OnWidgetMouseDown(object sender, MouseButtonEventArgs e)
    {
        _mouseDownPoint = e.GetPosition(this);
        _contextMenuWindow?.HideMenu();
        if (FindVisualParent<Button>(e.OriginalSource as DependencyObject) is not null)
            return;

        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2 &&
            _settings.DoubleClickAction is not (null or "" or "off") &&
            (Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Alt)) == ModifierKeys.None)
        {
            _singleClickTimer?.Stop();
            _suppressSingleClickUp = true;
            ExecuteDoubleClickAction();
            e.Handled = true;
            return;
        }
        _suppressSingleClickUp = false;

        if (!_settings.LockPosition &&
            !_isDragging &&
            e.ChangedButton == MouseButton.Left &&
            ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 || Keyboard.Modifiers == ModifierKeys.Alt))
        {
            if (_hwnd == IntPtr.Zero || !IsWindow(_hwnd) || !GetWindowRect(_hwnd, out RECT wr) || !GetCursorPos(out POINT cur))
                return;

            _isDragging = true;
            _didDrag = true;
            _dragMoved = false;
            _dragLockHorizontal = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            _dragStartCursorPhysX = cur.X;
            _dragStartCursorPhysY = cur.Y;
            _dragStartWinPhysX = wr.Left;
            _dragStartWinPhysY = wr.Top;
            _dragLastPhysX = wr.Left;
            _dragLastPhysY = wr.Top;

            _flyoutWindow?.HideFlyout();
            if (_isEmbeddedInTaskbar)
            {
                DetachFromTaskbar(clearRecovery: false, restorePhysX: wr.Left, restorePhysY: wr.Top);
            }
            SetClickThrough(false);
            if (Visibility != Visibility.Visible) Visibility = Visibility.Visible;
            if (Opacity < 0.99) Opacity = 1.0;
            SetWindowPos(_hwnd, HWND_TOPMOST, wr.Left, wr.Top, 0, 0,
                SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_SHOWWINDOW);
            CaptureMouse();
            _dragTimer.Start();
            e.Handled = true;
        }
    }

    private void OnDragTick(object? sender, EventArgs e)
    {
        if (!_isDragging || _hwnd == IntPtr.Zero || !IsWindow(_hwnd))
        {
            _dragTimer.Stop();
            return;
        }
        if (!IsPrimaryMouseButtonDown())
        {
            FinishManualDrag();
            return;
        }
        UpdateManualDragPosition();
    }

    private void UpdateManualDragPosition()
    {
        if (!GetCursorPos(out POINT cur))
            return;

        int dx = cur.X - _dragStartCursorPhysX;
        int dy = _dragLockHorizontal ? 0 : (cur.Y - _dragStartCursorPhysY);
        if (!_dragMoved && (Math.Abs(dx) > 2 || Math.Abs(dy) > 2))
            _dragMoved = true;

        int winW = GetWindowRect(_hwnd, out RECT wr) ? Math.Max(40, wr.Right - wr.Left) : (int)Math.Round(220 * _dpiScaleX);
        int winH = wr.Bottom > wr.Top ? Math.Max(20, wr.Bottom - wr.Top) : (int)Math.Round(40 * _dpiScaleY);
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        int nextX;
        int nextY;
        if (vw > 0 && vh > 0)
        {
            int maxX = Math.Max(vx, vx + vw - winW);
            int maxY = Math.Max(vy, vy + vh - winH);
            nextX = Math.Clamp(_dragStartWinPhysX + dx, vx, maxX);
            nextY = Math.Clamp(_dragStartWinPhysY + dy, vy, maxY);
        }
        else
        {
            nextX = _dragStartWinPhysX + dx;
            nextY = _dragStartWinPhysY + dy;
        }

        if (nextX == _dragLastPhysX && nextY == _dragLastPhysY)
            return;

        _dragLastPhysX = nextX;
        _dragLastPhysY = nextY;
        SetWindowPos(_hwnd, HWND_TOPMOST, _dragLastPhysX, _dragLastPhysY, 0, 0,
            SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_SHOWWINDOW);
    }

    private void OnWidgetMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging || _hwnd == IntPtr.Zero || !IsWindow(_hwnd))
            return;
        if (!IsPrimaryMouseButtonDown())
        {
            FinishManualDrag();
            return;
        }
        UpdateManualDragPosition();
    }

    private void OnWidgetLostMouseCapture(object sender, MouseEventArgs e)
    {
        // Reparenting out of WS_CHILD or DPI transitions can drop WPF capture while the button is still held.
        // Keep dragging via _dragTimer until the physical button is released.
        if (_isDragging && !_finishingDrag && !IsPrimaryMouseButtonDown())
            FinishManualDrag();
    }

    private void FinishManualDrag()
    {
        if (!_isDragging || _finishingDrag)
            return;
        _finishingDrag = true;
        _dragTimer.Stop();
        try
        {
            if (IsMouseCaptured)
                ReleaseMouseCapture();

            if (_dragMoved)
            {
                double dropLeft = _dragLastPhysX / _dpiScaleX;
                double dropTop = _dragLastPhysY / _dpiScaleY;
                var mon = GetMonitorBoundsDip(_trayHwnd);
                double anchorTop = mon.Bottom - Math.Max(40, MeasureRestingTaskbarHeightDip());

                _settings = _settings with
                {
                    DockSlot = "manual",
                    DockMode = "on-taskbar",
                    CustomLeft = Math.Round(dropLeft, 1),
                    CustomTop = null,
                    CustomTopOffset = Math.Round(dropTop - anchorTop, 1)
                };
                SaveSettings();
                _settingsWindow?.RefreshDockSlot(_settings);
            }
        }
        catch (Exception ex)
        {
            AppLog.WriteError("FinishManualDrag", ex);
        }
        finally
        {
            _isDragging = false;
            _finishingDrag = false;
            _lastPhysX = int.MinValue;
            _lastPhysY = int.MinValue;
            if (ShouldUseEmbeddedHost())
                TryAttachToTaskbar();
            SyncTrayOwner();
            UpdateOverlayStatusReason();
            _settingsWindow?.SetHostStatus(GetHostStatusText());
            SyncWithTaskbar(forceShow: true);
            if (!_isEmbeddedInTaskbar)
                EnsureTopmostAboveTaskbar(force: true);
        }
    }

    private FlyoutWindow EnsureFlyoutWindow()
    {
        if (_flyoutWindow is not null) return _flyoutWindow;
        _flyoutWindow = new FlyoutWindow(
            () => _engine.PreviousTrackAsync(),
            () => _engine.TogglePlayPauseAsync(),
            () => _engine.NextTrackAsync(),
            sec => _engine.SeekAsync(sec),
            id => _engine.SelectManualSession(id),
            () => _engine.CycleNextSession(),
            () => _engine.GetLiveTimeline(),
            () => _engine.GetActiveAppVolume(),
            (vol, muted) => _engine.SetActiveAppVolume(vol, muted),
            () => EnsureTopmostAboveTaskbar(force: false),
            OpenSettingsWindow,
            () => _engine.FocusOrLaunchActiveApp());
        _flyoutWindow.ApplyTheme(
            ResolveIsLightTheme(_settings.TaskbarTheme),
            _settings.FlyoutTheme,
            _settings.FlyoutOpacity <= 0 ? 0.48 : _settings.FlyoutOpacity,
            _settings.Aesthetic,
            _settings.Performance.LowGpuFlatMode,
            _settings.FontScale <= 0 ? 1.0 : _settings.FontScale,
            _lastTrack?.PrimaryColor,
            _lastTrack?.SecondaryColor,
            _settings.FlyoutCornerRadius,
            _settings.FlyoutCompact,
            _settings.ShowFlyoutVolume,
            _settings.ShowFlyoutOutput,
            _settings.FlyoutTintStrength);
        _flyoutWindow.UpdateTrack(_lastTrack, _settings.FilterMode, _cachedArtSource);
        _flyoutWindow.Closed += (_, _) => _flyoutWindow = null;
        return _flyoutWindow;
    }

    private void ToggleFlyoutAtWidget()
    {
        if (_userHidden) ToggleVisibility();
        _contextMenuWindow?.HideMenu();
        var flyout = EnsureFlyoutWindow();
        if (flyout.IsVisible)
        {
            flyout.HideFlyout();
            EnsureTopmostAboveTaskbar(force: false);
            return;
        }
        _engine.RequestOutputDeviceRefresh();
        flyout.ApplyTheme(
            ResolveIsLightTheme(_settings.TaskbarTheme),
            _settings.FlyoutTheme,
            _settings.FlyoutOpacity <= 0 ? 0.48 : _settings.FlyoutOpacity,
            _settings.Aesthetic,
            _settings.Performance.LowGpuFlatMode,
            _settings.FontScale <= 0 ? 1.0 : _settings.FontScale,
            _lastTrack?.PrimaryColor,
            _lastTrack?.SecondaryColor,
            _settings.FlyoutCornerRadius,
            _settings.FlyoutCompact,
            _settings.ShowFlyoutVolume,
            _settings.ShowFlyoutOutput,
            _settings.FlyoutTintStrength);
        flyout.UpdateOutputDevice(_engine.GetDefaultOutputDeviceName());
        flyout.UpdateTrack(_lastTrack, _settings.FilterMode, _cachedArtSource);
        double w = ActualWidth > 20 ? ActualWidth : 220;
        var (sx, sy) = GetWidgetScreenOriginDip();
        flyout.ShowNearWidget(sx, sy, w, _trayHwnd);
    }

    private void OnWidgetMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            FinishManualDrag();
            _didDrag = false;
            e.Handled = true;
            return;
        }
        if (_didDrag)
        {
            _didDrag = false;
            return;
        }
        if (FindVisualParent<Button>(e.OriginalSource as DependencyObject) is not null)
            return;

        if (_suppressSingleClickUp)
        {
            _suppressSingleClickUp = false;
            return;
        }
        Point up = e.GetPosition(this);
        if (Math.Abs(up.X - _mouseDownPoint.X) < 5 && Math.Abs(up.Y - _mouseDownPoint.Y) < 5)
        {
            var flyout = EnsureFlyoutWindow();
            if (flyout.IsVisible)
            {
                flyout.HideFlyout();
                EnsureTopmostAboveTaskbar(force: false);
                return;
            }
            if (Environment.TickCount64 - flyout.LastClosedTicks < 320)
            {
                EnsureTopmostAboveTaskbar(force: false);
                return;
            }

            if (_settings.DoubleClickAction is null or "" or "off")
            {
                ToggleFlyoutAtWidget();
            }
            else
            {
                _singleClickTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
                _singleClickTimer.Stop();
                _singleClickTimer.Tick -= OnSingleClickTimerTick;
                _singleClickTimer.Tick += OnSingleClickTimerTick;
                _singleClickTimer.Start();
            }
        }
    }

    private void OnSingleClickTimerTick(object? sender, EventArgs e)
    {
        _singleClickTimer?.Stop();
        ToggleFlyoutAtWidget();
    }

    private void ExecuteDoubleClickAction()
    {
        switch (_settings.DoubleClickAction)
        {
            case "play-pause":
                _ = _engine.TogglePlayPauseAsync();
                break;
            case "next-track":
                _ = _engine.NextTrackAsync();
                break;
            case "open-app":
                _engine.FocusOrLaunchActiveApp();
                break;
            case "settings":
                OpenSettingsWindow();
                break;
        }
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T match) return match;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    private static void BringWindowToFront(Window win)
    {
        if (win.WindowState == WindowState.Minimized)
            win.WindowState = WindowState.Normal;
        win.Show();
        IntPtr targetHwnd = new WindowInteropHelper(win).Handle;
        if (targetHwnd != IntPtr.Zero)
        {
            ShowWindow(targetHwnd, 9); // SW_RESTORE
            if (!SetForegroundWindow(targetHwnd))
            {
                IntPtr fg = GetForegroundWindow();
                uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
                uint curThread = GetCurrentThreadId();
                bool attached = fgThread != 0 && fgThread != curThread && AttachThreadInput(curThread, fgThread, true);
                try { SetForegroundWindow(targetHwnd); }
                finally { if (attached) AttachThreadInput(curThread, fgThread, false); }
            }
        }
        bool wasTopmost = win.Topmost;
        win.Topmost = true;
        win.Topmost = wasTopmost;
        win.Activate();
        win.Focus();
    }

    private void OpenSettingsWindow()
    {
        _flyoutWindow?.HideFlyout();
        _contextMenuWindow?.HideMenu();
        if (_settingsWindow is not null)
        {
            BringWindowToFront(_settingsWindow);
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, _presets, ApplyLiveCustomization, ResetAllToDefaults, BuildDiagnosticsReport);
        _settingsWindow.SetHotkeyConflicts(_failedHotkeys);
        _settingsWindow.SetHostStatus(GetHostStatusText());
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
        };
        BringWindowToFront(_settingsWindow);
    }

    private void ApplyLiveCustomization(WidgetSettings updatedSettings, List<VisualizerPreset> updatedPresets)
    {
        var prev = _settings;
        bool onlyLockChanged =
            prev.LockPosition != updatedSettings.LockPosition &&
            (prev with { LockPosition = updatedSettings.LockPosition }) == updatedSettings &&
            _presets.SequenceEqual(updatedPresets);
        if (onlyLockChanged)
        {
            _settings = updatedSettings;
            SaveSettings();
            return;
        }

        bool monitorChanged = !string.Equals(prev.TargetMonitor, updatedSettings.TargetMonitor, StringComparison.OrdinalIgnoreCase);
        bool hostModeChanged = !string.Equals(prev.TaskbarHostMode, updatedSettings.TaskbarHostMode, StringComparison.OrdinalIgnoreCase);
        bool dockChanged = !string.Equals(prev.DockSlot, updatedSettings.DockSlot, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(prev.DockMode, updatedSettings.DockMode, StringComparison.OrdinalIgnoreCase);
        bool offsetXChanged = Math.Abs(prev.OffsetX - updatedSettings.OffsetX) > 0.01;
        bool hotkeysChanged = prev.Hotkeys != updatedSettings.Hotkeys;
        bool engineChanged =
            !string.Equals(prev.FilterMode, updatedSettings.FilterMode, StringComparison.OrdinalIgnoreCase) ||
            prev.Performance.SleepOnPause != updatedSettings.Performance.SleepOnPause ||
            prev.Performance.MaxArtDecodePx != updatedSettings.Performance.MaxArtDecodePx ||
            !ReferenceEquals(prev.AppRules, updatedSettings.AppRules);

        if (prev.WidgetMaxWidth != updatedSettings.WidgetMaxWidth ||
            prev.ShowControlsInline != updatedSettings.ShowControlsInline ||
            Math.Abs(prev.FontScale - updatedSettings.FontScale) > 0.01 ||
            prev.ShowTrackText != updatedSettings.ShowTrackText)
        {
            _lastFullPillWidth = 0;
        }

        _settings = updatedSettings;
        _presets = updatedPresets;
        ApplyVisualSettings();
        if (hotkeysChanged)
        {
            var failed = RegisterConfiguredHotkeys();
            _settingsWindow?.SetHotkeyConflicts(failed);
        }
        ApplyPowerEcoState();
        SaveSettings();
        SavePresets();
        if (prev.Performance.HideOnFullscreen != _settings.Performance.HideOnFullscreen)
        {
            if (_settings.Performance.HideOnFullscreen && IsRealFullscreenActive() &&
                _flyoutWindow is not { IsVisible: true } && _contextMenuWindow is not { IsVisible: true })
                EnterFullscreenHidden();
            else if (!_settings.Performance.HideOnFullscreen && _fullscreenHidden)
                ExitFullscreenHidden();
        }
        if (engineChanged)
            _engine.UpdateSettings(_settings);
        if (hostModeChanged || dockChanged || monitorChanged)
        {
            if (!App.ForceOverlayFallback)
                _embedFailedForCurrentTray = false;
        }
        if (monitorChanged)
        {
            _uiaMetrics = null;
            _lastValidLeft = null;
            InstallTaskbarHook();
            if (ShouldUseEmbeddedHost())
                TryAttachToTaskbar();
            else
                DetachFromTaskbar();
            _ = RefreshTaskbarMetricsAsync().ContinueWith(_ => Dispatcher.BeginInvoke(() => SyncWithTaskbar(forceShow: true)));
        }
        else
        {
            if (dockChanged || offsetXChanged)
                _lastValidLeft = null;
            bool needUiaRefresh = dockChanged &&
                (_settings.DockSlot is "auto" or "inside-start" || _uiaMetrics is null);
            if (needUiaRefresh)
                _uiaMetrics = null;
            if (ShouldUseEmbeddedHost())
                TryAttachToTaskbar();
            else
                DetachFromTaskbar();
            SyncTrayOwner();
            SyncWithTaskbar(forceShow: true);
            if (!_isEmbeddedInTaskbar)
                EnsureTopmostAboveTaskbar(force: true);
            if (needUiaRefresh)
                _ = RefreshTaskbarMetricsAsync().ContinueWith(_ => Dispatcher.BeginInvoke(() => SyncWithTaskbar(forceShow: true)));
        }
        _settingsWindow?.SetHostStatus(GetHostStatusText());
    }

    private (WidgetSettings Settings, List<VisualizerPreset> Presets) ResetAllToDefaults()
    {
        string? embeddedSettings = ReadEmbeddedText("PulseBar.settings.json");
        var defaults = (!string.IsNullOrWhiteSpace(embeddedSettings)
            ? JsonSerializer.Deserialize<WidgetSettings>(embeddedSettings)
            : null) ?? new WidgetSettings();
        defaults = defaults with
        {
            CustomLeft = null,
            CustomTop = null,
            CustomTopOffset = null,
            OffsetX = 0,
            OffsetY = 0
        };
        _userHidden = false;
        _lastValidLeft = null;
        Visibility = Visibility.Visible;
        Opacity = 1.0;

        string? embeddedPresets = ReadEmbeddedText("PulseBar.presets.json");
        List<VisualizerPreset> defaultPresets = !string.IsNullOrWhiteSpace(embeddedPresets)
            ? (JsonSerializer.Deserialize<List<VisualizerPreset>>(embeddedPresets) ?? new List<VisualizerPreset> { new() })
            : new List<VisualizerPreset> { new() };
        ApplyLiveCustomization(defaults, defaultPresets);
        return (defaults, defaultPresets);
    }

    private void ToggleVisibility()
    {
        _userHidden = !_userHidden;
        if (_userHidden)
        {
            _fullscreenHidden = false;
            _flyoutWindow?.HideFlyout();
            _contextMenuWindow?.HideMenu();
            SetClickThrough(true);
            ApplyPowerEcoState();
            Visualizer.SetHostVisible(false);
            Visibility = Visibility.Hidden;
            Opacity = 0;
        }
        else
        {
            _fullscreenHidden = false;
            if (_settings.HideWhenNoMedia && _lastTrack is null)
                _manualRevealUntilTicks = Environment.TickCount64 + 8000;
            _lastPhysX = int.MinValue;
            _lastPhysY = int.MinValue;
            UpdateCachedDpi();
            if (ShouldUseEmbeddedHost())
                TryAttachToTaskbar();
            SetClickThrough(false);
            _animInitialized = false;
            ApplyPowerEcoState();
            Visualizer.SetHostVisible(true);
            SyncWithTaskbar(forceShow: true);
            EnsureTopmostAboveTaskbar(force: true);
        }
    }

    private void ToggleFilterMode()
    {
        string next = _settings.FilterMode == "music-only" ? "all" : "music-only";
        _settings = _settings with { FilterMode = next };
        _settingsWindow?.RefreshFilterMode(_settings);
        SaveSettings();
        _engine.UpdateSettings(_settings);
    }

    private void ToggleActiveAppMute()
    {
        _ = Task.Run(() =>
        {
            var cur = _engine.GetActiveAppVolume();
            if (!cur.Available)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    _lastAppVolAvailable = false;
                    if (_contextMenuWindow is { IsVisible: true })
                        _contextMenuWindow.UpdateMuteState(_lastAppMuted, false);
                });
                return;
            }
            bool nextMuted = !cur.Muted;
            var res = _engine.SetActiveAppVolume(null, nextMuted);
            Dispatcher.BeginInvoke(() =>
            {
                _lastAppVolAvailable = res.Available;
                _lastAppMuted = res.Available ? res.Muted : nextMuted;
                if (_contextMenuWindow is { IsVisible: true })
                    _contextMenuWindow.UpdateMuteState(_lastAppMuted, _lastTrack is not null && _lastAppVolAvailable);
                _flyoutWindow?.RefreshAppVolume();
            });
        });
    }

    private void CycleActivePreset()
    {
        if (_presets.Count == 0) return;
        int idx = _presets.FindIndex(p => p.Id == _settings.ActivePresetId);
        var nextPreset = _presets[(idx + 1) % _presets.Count];
        _settings = _settings with { ActivePresetId = nextPreset.Id };
        ApplyLiveCustomization(_settings, _presets);
        _settingsWindow?.RefreshPresetSelection(_settings);
    }

    private void CopyNowPlayingTrack()
    {
        if (_lastTrack is null || string.IsNullOrWhiteSpace(_lastTrack.Title)) return;
        try
        {
            string formatted = string.IsNullOrWhiteSpace(_lastTrack.Artist)
                ? _lastTrack.Title
                : $"{_lastTrack.Title} — {_lastTrack.Artist}";
            Clipboard.SetText(formatted);
        }
        catch { }
    }

    private void ToggleHostMode()
    {
        string next = string.Equals(_settings.TaskbarHostMode, "embedded", StringComparison.OrdinalIgnoreCase)
            ? "overlay"
            : "embedded";
        _settings = _settings with { TaskbarHostMode = next };
        if (string.Equals(next, "embedded", StringComparison.OrdinalIgnoreCase) && !App.ForceOverlayFallback)
            _embedFailedForCurrentTray = false;
        SaveSettings();
        if (ShouldUseEmbeddedHost())
            TryAttachToTaskbar();
        else
            DetachFromTaskbar();
        SyncWithTaskbar(forceShow: true);
        if (!_isEmbeddedInTaskbar)
            EnsureTopmostAboveTaskbar(force: true);
        _settingsWindow?.RefreshHostMode(_settings);
        _settingsWindow?.SetHostStatus(GetHostStatusText());
    }

    private void CycleDockSlot()
    {
        if (_settings.LockPosition)
            return;
        string[] order = ["auto", "inside-start", "left", "tray-left", "above-taskbar"];
        int idx = Array.IndexOf(order, _settings.DockSlot);
        string next = order[(idx + 1) % order.Length];
        _settings = _settings with
        {
            DockSlot = next,
            DockMode = next == "above-taskbar" ? "above-taskbar" : "on-taskbar",
            CustomLeft = null,
            CustomTop = null,
            CustomTopOffset = null
        };
        _lastValidLeft = null;
        if (next is "auto" or "inside-start")
            _uiaMetrics = null;
        _settingsWindow?.RefreshDockSlot(_settings);
        SaveSettings();
        _ = RefreshTaskbarMetricsAsync().ContinueWith(_ => Dispatcher.BeginInvoke(() => SyncWithTaskbar(forceShow: true)));
    }

    private void ToggleAutoStart()
    {
        SetAutoStartEnabled(!IsAutoStartEnabled());
        _settingsWindow?.RefreshAutoStartCheckbox();
    }

    private static bool IsStartupDisabledByTaskManager()
    {
        try
        {
            using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedRunRegistryPath, writable: false);
            if (approvedKey?.GetValue(RunValueName) is byte[] data && data.Length > 0)
                return (data[0] & 1) == 1;
        }
        catch (Exception ex) { AppLog.Write($"IsStartupDisabledByTaskManager failed: {ex.Message}"); }
        return false;
    }

    public static bool IsAutoStartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            bool hasRun = key?.GetValue(RunValueName) is string value && !string.IsNullOrWhiteSpace(value);
            return hasRun && !IsStartupDisabledByTaskManager();
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveCurrentExePath()
    {
        string? procPath = Environment.ProcessPath;
        return (!string.IsNullOrWhiteSpace(procPath) &&
            !Path.GetFileName(procPath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            ? procPath
            : Path.Combine(AppContext.BaseDirectory, "PulseBar.exe");
    }

    private static void RefreshAutoStartIfRelocated()
    {
        try
        {
            if (IsStartupDisabledByTaskManager()) return;
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            if (key?.GetValue(RunValueName) is not string existing || string.IsNullOrWhiteSpace(existing))
                return;

            string trimmed = existing.Trim().Trim('"');
            string current = ResolveCurrentExePath();
            if (!File.Exists(trimmed) && File.Exists(current) &&
                !string.Equals(trimmed, current, StringComparison.OrdinalIgnoreCase))
            {
                using var wKey = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
                wKey?.SetValue(RunValueName, $"\"{current}\"", RegistryValueKind.String);
                AppLog.Write($"Updated relocated startup entry -> {current}");
            }
        }
        catch (Exception ex)
        {
            AppLog.WriteError("RefreshAutoStartIfRelocated", ex);
        }
    }

    public static bool SetAutoStartEnabled(bool enabled)
    {
        try
        {
            if (enabled && IsStartupDisabledByTaskManager())
            {
                MessageBox.Show(
                    "Windows disabled PulseBar under Task Manager > Startup apps.\n\nRe-enable PulseBar there to start automatically with Windows.",
                    "PulseBar",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return false;
            }

            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunRegistryPath);
            if (key is null) return false;

            if (enabled)
            {
                string exePath = ResolveCurrentExePath();
                key.SetValue(RunValueName, $"\"{exePath}\"", RegistryValueKind.String);
            }
            else if (key.GetValue(RunValueName) is not null)
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch (Exception ex)
        {
            AppLog.WriteError("SetAutoStartEnabled", ex);
            return false;
        }
    }

    private void ResetPosition()
    {
        string nextSlot = _settings.DockSlot == "manual" ? "auto" : _settings.DockSlot;
        _settings = _settings with
        {
            DockSlot = nextSlot,
            DockMode = nextSlot == "above-taskbar" ? "above-taskbar" : "on-taskbar",
            CustomLeft = null,
            CustomTop = null,
            CustomTopOffset = null,
            OffsetX = 0,
            OffsetY = 0
        };
        _lastValidLeft = null;
        if (nextSlot is "auto" or "inside-start")
            _uiaMetrics = null;
        _settingsWindow?.RefreshDockSlot(_settings);
        SaveSettings();
        _ = RefreshTaskbarMetricsAsync().ContinueWith(_ => Dispatcher.BeginInvoke(() => SyncWithTaskbar(forceShow: true)));
    }

    private void SaveSettings()
    {
        _pendingSaveSettings = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SavePresets()
    {
        _pendingSavePresets = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void FlushPendingSaves(bool synchronous = false)
    {
        string? settingsJson = null;
        string? presetsJson = null;

        if (_pendingSaveSettings)
        {
            _pendingSaveSettings = false;
            try
            {
                settingsJson = JsonSerializer.Serialize(_settings, _writeJsonOptions);
            }
            catch (Exception ex)
            {
                AppLog.WriteError("SaveSettings", ex);
            }
        }

        if (_pendingSavePresets)
        {
            _pendingSavePresets = false;
            try
            {
                presetsJson = JsonSerializer.Serialize(_presets, _writeJsonOptions);
            }
            catch (Exception ex)
            {
                AppLog.WriteError("SavePresets", ex);
            }
        }

        if (settingsJson is null && presetsJson is null)
            return;

        if (synchronous)
        {
            WritePendingJsonSnapshots(settingsJson, presetsJson);
        }
        else
        {
            _ = Task.Run(() => WritePendingJsonSnapshots(settingsJson, presetsJson));
        }
    }

    private void WritePendingJsonSnapshots(string? settingsJson, string? presetsJson)
    {
        if (settingsJson is not null)
        {
            try { AtomicWriteText(_settingsPath, settingsJson); }
            catch (Exception ex) { AppLog.WriteError("SaveSettings", ex); }
        }
        if (presetsJson is not null)
        {
            try { AtomicWriteText(_presetsPath, presetsJson); }
            catch (Exception ex) { AppLog.WriteError("SavePresets", ex); }
        }
    }

    private static void AtomicWriteText(string path, string content)
    {
        lock (_diskWriteLock)
        {
            Directory.CreateDirectory(_appDataDir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content);
            File.Move(tmp, path, overwrite: true);
        }
    }

    private void StopTimersAndTray()
    {
        try { _guardTimer.Stop(); } catch { }
        try { _dragTimer.Stop(); } catch { }
        try { _marqueeTimer.Stop(); } catch { }
        try { _saveTimer.Stop(); } catch { }
        try { _singleClickTimer?.Stop(); } catch { }
        FlushPendingSaves(synchronous: true);
        try { RemoveTrayIcon(); } catch { }
    }

    public void PrepareForShutdown()
    {
        if (_preparedForShutdown) return;
        _preparedForShutdown = true;
        _isExplicitShutdown = true;
        StopTimersAndTray();
        DetachFromTaskbar(clearRecovery: true);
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
        bool diedWithTaskbar = !_isExplicitShutdown && (_isEmbeddedInTaskbar || _wasEmbeddedForRecovery || _ownerTrayHwnd != IntPtr.Zero);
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
            for (int id = 9001; id <= 9005; id++)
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

    private static class TaskbarUiaLocator
    {
        public static TaskbarLayoutMetrics? Discover(IntPtr trayHwnd, double scaleX, double scaleY, double trayTopDip)
        {
            try
            {
                var root = UIA.AutomationElement.FromHandle(trayHwnd);
                if (root is null) return null;

                var elements = root.FindAll(UIA.TreeScope.Descendants,
                    new UIA.PropertyCondition(UIA.AutomationElement.ControlTypeProperty, UIA.ControlType.Button));

                double startL = 0, startR = 0, startMidOffsetY = 0, firstAppL = double.MaxValue, lastAppR = 0;
                double widgetsR = 0, clusterR = 0, trayL = double.MaxValue;
                bool hasStart = false, hasApp = false, hasTray = false, hasWidgets = false;

                foreach (UIA.AutomationElement el in elements)
                {
                    try
                    {
                        var r = el.Current.BoundingRectangle;
                        if (r.IsEmpty || r.Width <= 0) continue;
                        string aid = el.Current.AutomationId ?? "";
                        string name = el.Current.Name ?? "";
                        string cls = el.Current.ClassName ?? "";
                        double left = r.Left / scaleX;
                        double right = r.Right / scaleX;

                        if (!hasWidgets && r.Width < 360 && (aid == "WidgetsButton" || name.Contains("Widget", StringComparison.OrdinalIgnoreCase)))
                        {
                            widgetsR = right;
                            hasWidgets = true;
                        }
                        else if (!hasStart && (aid == "StartButton" || (name == "Start" && cls.Contains("ToggleButton", StringComparison.OrdinalIgnoreCase))))
                        {
                            startL = left;
                            startR = right;
                            startMidOffsetY = ((r.Top + r.Bottom) * 0.5 / scaleY) - trayTopDip;
                            if (right > clusterR) clusterR = right;
                            hasStart = true;
                        }
                        else if (aid is "SearchButton" or "TaskViewButton")
                        {
                            if (right > clusterR) clusterR = right;
                        }
                        else if (cls.Contains("TaskList", StringComparison.OrdinalIgnoreCase) || aid.StartsWith("Appid:", StringComparison.OrdinalIgnoreCase))
                        {
                            if (left < firstAppL) { firstAppL = left; hasApp = true; }
                            if (right > lastAppR) lastAppR = right;
                            if (right > clusterR) clusterR = right;
                        }
                        else if (r.Width < 420 &&
                                 (aid.Contains("SystemTray", StringComparison.OrdinalIgnoreCase) ||
                                  cls.Contains("SystemTray", StringComparison.OrdinalIgnoreCase) ||
                                  cls.Contains("Notify", StringComparison.OrdinalIgnoreCase) ||
                                  aid.Contains("Clock", StringComparison.OrdinalIgnoreCase)))
                        {
                            if (left > 0 && left < trayL) { trayL = left; hasTray = true; }
                        }
                    }
                    catch { }
                }

                if (!hasTray)
                {
                    var trayPane = root.FindFirst(UIA.TreeScope.Descendants,
                        new UIA.PropertyCondition(UIA.AutomationElement.AutomationIdProperty, "SystemTrayIcon"));
                    if (trayPane is not null)
                    {
                        var tr = trayPane.Current.BoundingRectangle;
                        if (!tr.IsEmpty && tr.Left > 0) { trayL = tr.Left / scaleX; hasTray = true; }
                    }
                }

                if (!hasTray)
                {
                    IntPtr notifyHwnd = FindWindowExW(trayHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
                    if (notifyHwnd != IntPtr.Zero && GetWindowRect(notifyHwnd, out RECT nr) && nr.Left > 0)
                    {
                        trayL = nr.Left / scaleX;
                        hasTray = true;
                    }
                }

                return new TaskbarLayoutMetrics(
                    startL, startR, startMidOffsetY, firstAppL, trayL,
                    hasStart, hasApp, hasTray,
                    widgetsR, lastAppR, clusterR, hasWidgets, lastAppR > 0);
            }
            catch
            {
                return null;
            }
        }
    }
}
