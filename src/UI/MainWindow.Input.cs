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

public partial class MainWindow
{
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

    private List<string> RegisterConfiguredHotkeys()
    {
        var failed = new List<string>();
        if (_hwnd == IntPtr.Zero) return failed;
        for (int id = 9001; id <= 9007; id++)
            UnregisterHotKey(_hwnd, id);

        var hk = _settings.Hotkeys ?? new HotkeyConfig();
        TryRegisterSlot(9001, hk.ToggleFlyout, "Toggle Flyout", failed);
        TryRegisterSlot(9002, hk.PlayPause, "Play / Pause", failed);
        TryRegisterSlot(9003, hk.NextTrack, "Next Track", failed);
        TryRegisterSlot(9004, hk.SwitchSession, "Switch Source", failed);
        TryRegisterSlot(9005, hk.ToggleWidget, "Show / Hide", failed);
        TryRegisterSlot(9006, hk.NextPreset, "Next Preset", failed);
        TryRegisterSlot(9007, hk.PrevPreset, "Previous Preset", failed);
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
                case 9006:
                    CyclePresetBy(1);
                    break;
                case 9007:
                    CyclePresetBy(-1);
                    break;
            }
        }
        catch (Exception ex)
        {
            AppLog.WriteError($"HandleHotkeyCommand({id})", ex);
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
            () => _ = Task.Run(() => _engine.FocusOrLaunchActiveApp()));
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
                _ = Task.Run(() => _engine.FocusOrLaunchActiveApp());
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

    private void CycleActivePreset() => CyclePresetBy(1);

    private void CyclePresetBy(int delta)
    {
        if (_presets.Count == 0) return;
        int idx = _presets.FindIndex(p => p.Id == _settings.ActivePresetId);
        int nextIdx = ((idx + delta) % _presets.Count + _presets.Count) % _presets.Count;
        var nextPreset = _presets[nextIdx];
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
}
