using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace PulseBar;

public partial class ContextMenuWindow : Window
{
    private const int GWL_HWNDPARENT = -8;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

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

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    [DllImport("user32.dll", EntryPoint = "SetWindowLong")] private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    private readonly Action _onToggleVis;
    private readonly Action _onOpenSettings;
    private readonly Action _onToggleFilter;
    private readonly Action _onCycleDock;
    private readonly Action _onToggleHostMode;
    private readonly Action _onToggleAutoStart;
    private readonly Action _onResetPosition;
    private readonly Action _onQuit;
    private readonly Action _onAfterShow;
    private readonly Action _onPrev;
    private readonly Action _onPlayPause;
    private readonly Action _onNext;
    private readonly Action _onToggleMute;
    private readonly Action _onCyclePreset;
    private readonly Action _onCopyTrack;
    private readonly DispatcherTimer _outsideClickTimer;

    private IntPtr _ownerTrayHwnd;
    private bool _lowGpuFlat;
    private bool _isLightTheme;
    private bool _isMuted;
    private string? _lastThemeKey;
    private long _openedTicks;
    private double _dpiScaleX = 1.0;
    private double _dpiScaleY = 1.0;

    public long LastClosedTicks { get; private set; }

    public ContextMenuWindow(
        Action onToggleVis,
        Action onOpenSettings,
        Action onToggleFilter,
        Action onCycleDock,
        Action onToggleHostMode,
        Action onToggleAutoStart,
        Action onResetPosition,
        Action onQuit,
        Action onAfterShow,
        Action onPrev,
        Action onPlayPause,
        Action onNext,
        Action onToggleMute,
        Action onCyclePreset,
        Action onCopyTrack)
    {
        InitializeComponent();
        _onToggleVis = onToggleVis;
        _onOpenSettings = onOpenSettings;
        _onToggleFilter = onToggleFilter;
        _onCycleDock = onCycleDock;
        _onToggleHostMode = onToggleHostMode;
        _onToggleAutoStart = onToggleAutoStart;
        _onResetPosition = onResetPosition;
        _onQuit = onQuit;
        _onAfterShow = onAfterShow;
        _onPrev = onPrev;
        _onPlayPause = onPlayPause;
        _onNext = onNext;
        _onToggleMute = onToggleMute;
        _onCyclePreset = onCyclePreset;
        _onCopyTrack = onCopyTrack;

        _outsideClickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _outsideClickTimer.Tick += OnOutsideClickCheck;

        SourceInitialized += (_, _) => UpdateDpi();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                HideMenu();
            }
        };
        Deactivated += (_, _) => HideMenu();
        Closed += (_, _) => _outsideClickTimer.Stop();
    }

    public void ApplyTheme(bool isLight, string aesthetic, bool lowGpuFlat, double fontScale, Color accentColor)
    {
        double fs = Math.Clamp(fontScale <= 0 ? 1.0 : fontScale, 0.85, 1.30);
        string key = $"{isLight}|{aesthetic}|{lowGpuFlat}|{fs:F2}|{accentColor.R},{accentColor.G},{accentColor.B}";
        if (string.Equals(key, _lastThemeKey, StringComparison.Ordinal))
            return;
        _lastThemeKey = key;
        _lowGpuFlat = lowGpuFlat;
        _isLightTheme = isLight;

        MenuCard.Width = Math.Round(248.0 * fs);
        MenuAccentDot.Background = FrozenBrush(accentColor);

        Color tintBase = isLight
            ? Color.FromRgb(247, 249, 253)
            : aesthetic == "obsidian-glass" ? Color.FromRgb(10, 10, 14) : Color.FromRgb(18, 20, 26);
        byte alpha = lowGpuFlat ? (byte)248 : isLight ? (byte)236 : (byte)204;

        MenuCard.Background = FrozenBrush(Color.FromArgb(alpha, tintBase.R, tintBase.G, tintBase.B));
        MenuCard.BorderThickness = isLight ? new Thickness(1) : new Thickness(0);
        MenuCard.BorderBrush = FrozenBrush(isLight ? Color.FromArgb(46, 15, 23, 42) : Colors.Transparent);
        MenuHeaderBorder.Background = FrozenBrush(isLight ? Color.FromArgb(22, 15, 23, 42) : Color.FromArgb(18, 255, 255, 255));

        var primaryBrush = FrozenBrush(isLight ? Color.FromRgb(11, 18, 32) : Color.FromRgb(241, 245, 249));
        var mutedBrush = FrozenBrush(isLight ? Color.FromRgb(51, 65, 85) : Color.FromRgb(148, 163, 184));
        var sepBrush = FrozenBrush(isLight ? Color.FromArgb(40, 15, 23, 42) : Color.FromArgb(30, 255, 255, 255));

        MenuHeaderTitle.Foreground = primaryBrush;
        MenuHeaderStatus.Foreground = mutedBrush;
        MenuPrevBtn.Foreground = primaryBrush;
        MenuPlayBtn.Foreground = primaryBrush;
        MenuNextBtn.Foreground = primaryBrush;
        MenuMuteBtn.Foreground = primaryBrush;
        MenuToggleVisBtn.Foreground = primaryBrush;
        MenuSettingsBtn.Foreground = primaryBrush;
        MenuPresetBtn.Foreground = primaryBrush;
        MenuCopyTrackBtn.Foreground = primaryBrush;
        MenuFilterBtn.Foreground = primaryBrush;
        MenuDockBtn.Foreground = primaryBrush;
        MenuHostModeBtn.Foreground = primaryBrush;
        MenuAutoStartBtn.Foreground = primaryBrush;
        MenuResetPosBtn.Foreground = primaryBrush;
        MenuPresetBadgeText.Foreground = mutedBrush;
        MenuFilterBadgeText.Foreground = mutedBrush;
        MenuDockBadgeText.Foreground = mutedBrush;
        MenuHostModeBadgeText.Foreground = mutedBrush;
        MenuQuitBtn.Foreground = FrozenBrush(isLight ? Color.FromRgb(220, 38, 38) : Color.FromRgb(252, 165, 165));
        MenuSep1.Background = sepBrush;
        MenuSep2.Background = sepBrush;

        Resources["MenuHoverBg"] = FrozenBrush(isLight ? Color.FromArgb(28, 15, 23, 42) : Color.FromArgb(34, 255, 255, 255));
        Resources["MenuBadgeBg"] = FrozenBrush(isLight ? Color.FromArgb(28, 15, 23, 42) : Color.FromArgb(28, 255, 255, 255));
        Resources["MenuQuitHoverBg"] = FrozenBrush(isLight ? Color.FromArgb(34, 239, 68, 68) : Color.FromArgb(42, 239, 68, 68));
    }

    public void UpdateState(WidgetSettings settings, bool userHidden, bool isAutoStart, bool isEmbedded, MediaTrackInfo? track, string activePresetName = "", bool isMuted = false, bool canMute = true)
    {
        MenuHeaderStatus.Text = track is null
            ? "Idle"
            : track.IsPlaying ? $"{track.AppName} · Playing" : $"{track.AppName} · Paused";

        bool hasTrack = track is not null;
        MenuPlayIcon.Text = track is { IsPlaying: true } ? "\uE769" : "\uE768";
        MenuPrevBtn.IsEnabled = hasTrack && track!.CanGoPrevious;
        MenuPlayBtn.IsEnabled = hasTrack && track!.CanPlayPause;
        MenuNextBtn.IsEnabled = hasTrack && track!.CanGoNext;
        UpdateMuteState(isMuted, hasTrack && canMute);
        MenuCopyTrackBtn.IsEnabled = hasTrack && !string.IsNullOrWhiteSpace(track!.Title);
        MenuPresetBadgeText.Text = string.IsNullOrWhiteSpace(activePresetName) ? "Default" : activePresetName;

        MenuToggleVisLabel.Text = userHidden ? "Show Widget" : "Hide Widget";
        MenuToggleVisIcon.Text = userHidden ? "\uE890" : "\uED1A";

        var tm = settings.TrayMenu ?? new TrayMenuConfig();
        MenuPresetBtn.Visibility = tm.ShowPreset ? Visibility.Visible : Visibility.Collapsed;
        MenuCopyTrackBtn.Visibility = tm.ShowCopyTrack ? Visibility.Visible : Visibility.Collapsed;
        MenuFilterBtn.Visibility = tm.ShowFilter ? Visibility.Visible : Visibility.Collapsed;
        MenuDockBtn.Visibility = tm.ShowDock ? Visibility.Visible : Visibility.Collapsed;
        MenuHostModeBtn.Visibility = tm.ShowHostMode ? Visibility.Visible : Visibility.Collapsed;
        MenuAutoStartBtn.Visibility = tm.ShowAutoStart ? Visibility.Visible : Visibility.Collapsed;
        MenuResetPosBtn.Visibility = tm.ShowResetPosition ? Visibility.Visible : Visibility.Collapsed;
        bool anyMiddle = tm.ShowPreset || tm.ShowCopyTrack || tm.ShowFilter || tm.ShowDock || tm.ShowHostMode || tm.ShowAutoStart || tm.ShowResetPosition;
        MenuSep1.Visibility = anyMiddle ? Visibility.Visible : Visibility.Collapsed;

        MenuFilterBadgeText.Text = settings.FilterMode == "music-only" ? "Music Only" : "All Media";
        MenuDockBadgeText.Text = settings.DockSlot switch
        {
            "manual" => "Manual",
            "inside-start" => "Near Start",
            "left" => "Left",
            "tray-left" => "Near Tray",
            "above-taskbar" => "Above",
            _ => "Auto"
        };
        MenuHostModeBadgeText.Text = isEmbedded ? "Attached" : "Overlay";
        MenuAutoStartBadgeText.Text = isAutoStart ? "On" : "Off";
        MenuAutoStartBadgeText.Foreground = isAutoStart
            ? FrozenBrush(Color.FromRgb(52, 211, 153))
            : MenuFilterBadgeText.Foreground;
    }

    public void ShowAboveWidget(
        double widgetLeft,
        double widgetTop,
        double widgetWidth,
        double widgetHeight,
        double scaleX,
        double scaleY,
        IntPtr trayHwnd)
    {
        UpdateLayout();
        double menuW = ActualWidth > 40 ? ActualWidth : MenuCard.Width;
        double menuH = ActualHeight > 40 ? ActualHeight : 238;

        var mon = GetMonitorDip(trayHwnd, widgetLeft + widgetWidth * 0.5, widgetTop + widgetHeight * 0.5, scaleX, scaleY);
        double minX = mon.Left + 8;
        double maxX = Math.Max(minX, mon.Right - menuW - 8);
        double minY = mon.Top + 8;

        Left = Math.Clamp(widgetLeft + (widgetWidth - menuW) * 0.5, minX, maxX);
        double aboveTop = widgetTop - menuH - 8;
        Top = aboveTop >= minY ? aboveTop : Math.Min(mon.Bottom - menuH - 8, widgetTop + widgetHeight + 8);

        OpenWithFocus(trayHwnd);

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            double settledW = ActualWidth > 40 ? ActualWidth : menuW;
            double settledH = ActualHeight > 40 ? ActualHeight : menuH;
            double maxSX = Math.Max(minX, mon.Right - settledW - 8);
            double nextLeft = Math.Clamp(widgetLeft + (widgetWidth - settledW) * 0.5, minX, maxSX);
            double sAboveTop = widgetTop - settledH - 8;
            double nextTop = sAboveTop >= minY ? sAboveTop : Math.Min(mon.Bottom - settledH - 8, widgetTop + widgetHeight + 8);
            if (Math.Abs(nextLeft - Left) > 1.0) Left = nextLeft;
            if (Math.Abs(nextTop - Top) > 1.0) Top = nextTop;
        });
    }

    public void ShowAtTrayCursor(int cursorPhysX, int cursorPhysY, double scaleX, double scaleY, IntPtr trayHwnd)
    {
        UpdateLayout();
        double menuW = ActualWidth > 40 ? ActualWidth : MenuCard.Width;
        double menuH = ActualHeight > 40 ? ActualHeight : 238;

        double curX = cursorPhysX / Math.Max(0.5, scaleX);
        double curY = cursorPhysY / Math.Max(0.5, scaleY);
        var mon = GetMonitorDip(trayHwnd, curX, curY, scaleX, scaleY);

        double minX = mon.Left + 8;
        double maxX = Math.Max(minX, mon.Right - menuW - 8);
        double minY = mon.Top + 8;

        Left = Math.Clamp(curX - menuW * 0.5, minX, maxX);
        Top = Math.Max(minY, curY - menuH - 12);

        OpenWithFocus(trayHwnd);

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            double settledW = ActualWidth > 40 ? ActualWidth : menuW;
            double settledH = ActualHeight > 40 ? ActualHeight : menuH;
            double maxSX = Math.Max(minX, mon.Right - settledW - 8);
            double nextLeft = Math.Clamp(curX - settledW * 0.5, minX, maxSX);
            double nextTop = Math.Max(minY, curY - settledH - 12);
            if (Math.Abs(nextLeft - Left) > 1.0) Left = nextLeft;
            if (Math.Abs(nextTop - Top) > 1.0) Top = nextTop;
        });
    }

    public void UpdateMuteState(bool isMuted, bool canMute = true)
    {
        _isMuted = isMuted;
        MenuMuteBtn.IsEnabled = canMute;
        MenuMuteIcon.Text = isMuted ? "\uE74F" : "\uE767";
        System.Windows.Automation.AutomationProperties.SetName(MenuMuteBtn, isMuted ? "Unmute active app" : "Mute active app");
        if (isMuted)
        {
            MenuMuteBtn.Background = FrozenBrush(_isLightTheme ? Color.FromArgb(40, 220, 38, 38) : Color.FromArgb(72, 239, 68, 68));
            MenuMuteBtn.Foreground = FrozenBrush(_isLightTheme ? Color.FromRgb(185, 28, 28) : Color.FromRgb(252, 165, 165));
        }
        else
        {
            MenuMuteBtn.Background = Brushes.Transparent;
            MenuMuteBtn.Foreground = FrozenBrush(_isLightTheme ? Color.FromRgb(15, 23, 42) : Color.FromRgb(241, 245, 249));
        }
    }

    private void UpdateDpi()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            if (dpi.DpiScaleX > 0) _dpiScaleX = dpi.DpiScaleX;
            if (dpi.DpiScaleY > 0) _dpiScaleY = dpi.DpiScaleY;
        }
        catch { }
    }

    private void OpenWithFocus(IntPtr trayHwnd)
    {
        _openedTicks = Environment.TickCount64;
        UpdateDpi();
        BeginAnimation(OpacityProperty, null);
        Opacity = _lowGpuFlat ? 1.0 : 0.0;
        AttachOwnerToTaskbar(trayHwnd);
        Show();
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            SetForegroundWindow(hwnd);
        if (!_lowGpuFlat)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(110)) { EasingFunction = ease });
        }
        _onAfterShow();
        _outsideClickTimer.Start();
    }

    public void HideMenu()
    {
        _outsideClickTimer.Stop();
        if (IsVisible)
        {
            LastClosedTicks = Environment.TickCount64;
            BeginAnimation(OpacityProperty, null);
            Hide();
        }
    }

    private void OnOutsideClickCheck(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            _outsideClickTimer.Stop();
            return;
        }
        if (Environment.TickCount64 - _openedTicks < 180)
            return;

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        IntPtr fg = GetForegroundWindow();
        if (hwnd != IntPtr.Zero && fg != IntPtr.Zero && fg != hwnd)
            HideMenu();
    }

    private void AttachOwnerToTaskbar(IntPtr trayHwnd)
    {
        if (trayHwnd == IntPtr.Zero) return;
        IntPtr hwnd = new WindowInteropHelper(this).EnsureHandle();
        if (hwnd == IntPtr.Zero || _ownerTrayHwnd == trayHwnd) return;
        _ownerTrayHwnd = trayHwnd;
        if (IntPtr.Size == 8)
            SetWindowLongPtr64(hwnd, GWL_HWNDPARENT, trayHwnd);
        else
            SetWindowLong32(hwnd, GWL_HWNDPARENT, trayHwnd.ToInt32());
    }

    private static (double Left, double Top, double Right, double Bottom) GetMonitorDip(
        IntPtr trayHwnd, double fallbackX, double fallbackY, double scaleX, double scaleY)
    {
        double sx = scaleX > 0 ? scaleX : 1.0;
        double sy = scaleY > 0 ? scaleY : 1.0;
        if (trayHwnd != IntPtr.Zero)
        {
            try
            {
                uint dpi = GetDpiForWindow(trayHwnd);
                if (dpi >= 72 && dpi <= 480)
                {
                    sx = dpi / 96.0;
                    sy = sx;
                }
            }
            catch { }
        }
        var pt = new POINT { X = (int)Math.Round(fallbackX * sx), Y = (int)Math.Round(fallbackY * sy) };
        IntPtr mon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
        if (mon == IntPtr.Zero && trayHwnd != IntPtr.Zero)
            mon = MonitorFromWindow(trayHwnd, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (mon != IntPtr.Zero && GetMonitorInfoW(mon, ref mi))
        {
            return (
                mi.rcMonitor.Left / sx,
                mi.rcMonitor.Top / sy,
                mi.rcMonitor.Right / sx,
                mi.rcMonitor.Bottom / sy
            );
        }
        return (
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight
        );
    }

    private static SolidColorBrush FrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private void OnPrevClick(object sender, RoutedEventArgs e) { HideMenu(); _onPrev(); }
    private void OnPlayPauseClick(object sender, RoutedEventArgs e) { HideMenu(); _onPlayPause(); }
    private void OnNextClick(object sender, RoutedEventArgs e) { HideMenu(); _onNext(); }
    private void OnMuteClick(object sender, RoutedEventArgs e)
    {
        // Keep menu open and flip immediately so user gets crisp muted/unmuted feedback
        UpdateMuteState(!_isMuted, MenuMuteBtn.IsEnabled);
        _onToggleMute();
    }
    private void OnPresetClick(object sender, RoutedEventArgs e) { HideMenu(); _onCyclePreset(); }
    private void OnCopyTrackClick(object sender, RoutedEventArgs e) { HideMenu(); _onCopyTrack(); }
    private void OnToggleVisClick(object sender, RoutedEventArgs e) { HideMenu(); _onToggleVis(); }
    private void OnSettingsClick(object sender, RoutedEventArgs e) { HideMenu(); _onOpenSettings(); }
    private void OnFilterClick(object sender, RoutedEventArgs e) { HideMenu(); _onToggleFilter(); }
    private void OnDockClick(object sender, RoutedEventArgs e) { HideMenu(); _onCycleDock(); }
    private void OnHostModeClick(object sender, RoutedEventArgs e) { HideMenu(); _onToggleHostMode(); }
    private void OnAutoStartClick(object sender, RoutedEventArgs e) { HideMenu(); _onToggleAutoStart(); }
    private void OnResetPosClick(object sender, RoutedEventArgs e) { HideMenu(); _onResetPosition(); }
    private void OnQuitClick(object sender, RoutedEventArgs e) { HideMenu(); _onQuit(); }
}
