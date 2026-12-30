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
                if (!_fullscreenHidden && !_isOffscreenHidden && _targetOpacity > 0.05)
                {
                    _zOrderDirty = true;
                    ScheduleZOrderCheck(24);
                }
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
                if (!_isOffscreenHidden && _targetOpacity > 0.05)
                {
                    bool isDesktopFg = IsDesktopWindowClass(fg);
                    if (isDesktopFg)
                    {
                        _shellSettleUntilTicks = 0;
                        _zOrderDirty = true;
                        ScheduleZOrderCheck(16);
                    }
                    else
                    {
                        _shellSettleUntilTicks = Environment.TickCount64 + 24;
                        _zOrderDirty = true;
                        ScheduleZOrderCheck(24);
                    }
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
                if (!_isOffscreenHidden && _targetOpacity > 0.05)
                    ScheduleZOrderCheck(20);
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

    private void ScheduleZOrderCheck(int delayMs)
    {
        if (_userHidden || _fullscreenHidden || _isDragging || _displayOff || _isOffscreenHidden) return;
        _zOrderTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(delayMs, 8, 80));
        if (!_zOrderTimer.IsEnabled)
            _zOrderTimer.Start();
    }

    private void OnZOrderTick(object? sender, EventArgs e)
    {
        _zOrderTimer.Stop();
        if (_userHidden || _fullscreenHidden || _isDragging || _displayOff || _isOffscreenHidden || _targetOpacity <= 0.05)
            return;
        if (!_isEmbeddedInTaskbar && _trayHwnd != IntPtr.Zero && IsWindowAbove(_trayHwnd, _hwnd))
        {
            _zOrderDirty = false;
            _lastTopmostGuardTicks = Environment.TickCount64;
            EnsureTopmostAboveTaskbar(force: false);
            return;
        }
        if (_zOrderDirty && !IsAltTabOrShellOverlayActive())
        {
            _zOrderDirty = false;
            _lastTopmostGuardTicks = Environment.TickCount64;
            EnsureTopmostAboveTaskbar(force: false);
        }
    }

    private bool IsDesktopWindowClass(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        if (hWnd == GetShellWindow()) return true;
        _fgClassSb.Clear();
        if (GetClassName(hWnd, _fgClassSb, _fgClassSb.Capacity) <= 0) return false;
        string cls = _fgClassSb.ToString();
        return cls is "Progman" or "WorkerW";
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

        bool trayAboveNow = !_isEmbeddedInTaskbar && _trayHwnd != IntPtr.Zero && IsWindowAbove(_trayHwnd, _hwnd);
        bool needZCheck = _zOrderDirty || trayAboveNow || (nowTicks - _lastZOrderSafetyTicks >= 2500);
        bool blockedByShellOverlay = !trayAboveNow && IsAltTabOrShellOverlayActive();
        if (!skipFullscreenZOrder && (trayAboveNow || nowTicks >= _shellSettleUntilTicks) && !blockedByShellOverlay && !_isOffscreenHidden && _targetOpacity > 0.05 && needZCheck && (trayAboveNow || nowTicks - _lastTopmostGuardTicks >= 150))
        {
            if (trayAboveNow)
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
            IntPtr zInsert = (_isEmbeddedInTaskbar && _trayHwnd != IntPtr.Zero && IsWindow(_trayHwnd))
                ? HWND_TOP
                : ResolveOverlayInsertAfter(out _);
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

    private IntPtr ResolveOverlayInsertAfter(out bool alreadyDirectlyAboveTray)
    {
        alreadyDirectlyAboveTray = false;
        if (_trayHwnd == IntPtr.Zero || !IsWindow(_trayHwnd))
            return HWND_TOPMOST;

        // Walk upward from Shell_TrayWnd, skipping our own windows, to slot PulseBar strictly above the taskbar
        // and strictly below Start Menu, Quick Settings (Win+A), Task View (Win+Tab), Alt+Tab, and other topmost overlays.
        IntPtr cur = _trayHwnd;
        bool sawSelf = false;
        for (int i = 0; i < 32; i++)
        {
            cur = GetWindow(cur, GW_HWNDPREV);
            if (cur == IntPtr.Zero || cur == _trayHwnd)
                break;
            if (cur == _hwnd)
            {
                sawSelf = true;
                continue;
            }
            GetWindowThreadProcessId(cur, out uint pid);
            if (pid == _ownPid)
                continue;
            if (sawSelf)
            {
                if ((GetWindowLong(cur, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0)
                {
                    alreadyDirectlyAboveTray = true;
                    return cur;
                }
                continue;
            }
            if ((GetWindowLong(cur, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0)
                return cur;
            break;
        }
        alreadyDirectlyAboveTray = sawSelf;
        return HWND_TOPMOST;
    }

    private bool SetWindowAboveTarget(IntPtr insertAfter)
    {
        if (!SetWindowPos(_hwnd, insertAfter, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER))
            return false;
        return (GetWindowLong(_hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0 && !IsWindowAbove(_trayHwnd, _hwnd);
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

        IntPtr insertAfter = ResolveOverlayInsertAfter(out bool alreadyDirectlyAboveTray);
        if (alreadyDirectlyAboveTray && !lostTopmost)
            return;

        if (insertAfter != HWND_TOPMOST && SetWindowAboveTarget(insertAfter))
        {
            if (_flyoutWindow is { IsVisible: true } || _contextMenuWindow is { IsVisible: true })
                LiftOwnPopupsAboveWidget();
            return;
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
        try { _zOrderTimer.Stop(); } catch { }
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
