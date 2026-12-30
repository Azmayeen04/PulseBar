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
                ? opacityFactor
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
            PillContainer.Opacity = opacityFactor;
            BeatGlowRing.Opacity = 0;
            _glowDirty = false;
        }
        else if (_settings.Aesthetic == "ambient-strip")
        {
            PillContainer.Opacity = 1.0;
            byte alpha = opacityFactor >= 0.995 ? (byte)255 : (byte)Math.Round(opacityFactor * 255);
            Color baseCol = isLight ? Color.FromRgb(244, 247, 253) : Color.FromRgb(16, 17, 20);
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
            Color solidBase = isLight ? Color.FromRgb(252, 253, 255) : Color.FromRgb(6, 6, 9);
            PillContainer.Background = CreateFrozenBrush(solidBase);
            _baseBorderColor = isLight ? Color.FromArgb(88, 15, 23, 42) : Color.FromArgb(78, 255, 255, 255);
            _baseBorderBrush = CreateFrozenBrush(_baseBorderColor);
            PillContainer.BorderBrush = _baseBorderBrush;
            PillContainer.BorderThickness = new Thickness(1);
            _glowDirty = false;
        }
        else if (_settings.Aesthetic == "fluent-mica")
        {
            // Album Tint: visibly washes the pill background and border with the active track palette
            PillContainer.Opacity = 1.0;
            double effective = _settings.Performance.LowGpuFlatMode ? Math.Max(0.30, opacityFactor) : opacityFactor;
            byte alpha = opacityFactor >= 0.995 ? (byte)255 : (byte)Math.Round(effective * 255);
            Color neutral = isLight ? Color.FromRgb(244, 247, 253) : Color.FromRgb(18, 19, 24);
            Color accent = _lastTrack?.PrimaryColor ?? Color.FromRgb(59, 130, 246);
            Color tintedBg = BlendColor(neutral, accent, isLight ? 0.30 : 0.34);
            PillContainer.Background = CreateFrozenBrush(Color.FromArgb(alpha, tintedBg.R, tintedBg.G, tintedBg.B));
            Color tintedBorder = BlendColor(isLight ? Color.FromRgb(15, 23, 42) : Color.FromRgb(255, 255, 255), accent, 0.58);
            _baseBorderColor = Color.FromArgb(isLight ? (byte)145 : (byte)115, tintedBorder.R, tintedBorder.G, tintedBorder.B);
            _baseBorderBrush = CreateFrozenBrush(_baseBorderColor);
            PillContainer.BorderBrush = _baseBorderBrush;
            PillContainer.BorderThickness = new Thickness(1);
            _glowDirty = false;
        }
        else
        {
            // Default: Fluent Glass
            PillContainer.Opacity = 1.0;
            double effective = _settings.Performance.LowGpuFlatMode ? Math.Max(0.30, opacityFactor) : opacityFactor;
            byte alpha = opacityFactor >= 0.995 ? (byte)255 : (byte)Math.Round(effective * 255);
            Color baseCol = isLight ? Color.FromRgb(244, 247, 253) : Color.FromRgb(18, 19, 22);
            PillContainer.Background = CreateFrozenBrush(Color.FromArgb(alpha, baseCol.R, baseCol.G, baseCol.B));
            _baseBorderColor = isLight ? Color.FromArgb(68, 15, 23, 42) : Color.FromArgb(58, 255, 255, 255);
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

        double artSz = Math.Round(26.0 * fs);
        double artR = _settings.Aesthetic == "obsidian-glass"
            ? artSz * 0.5
            : _settings.Aesthetic == "ambient-strip"
                ? Math.Round(4.0 * fs)
                : Math.Round((_isEmbeddedInTaskbar ? 5.5 : 6.5) * fs);
        ArtFrame.Width = artSz;
        ArtFrame.Height = artSz;
        ArtFrame.CornerRadius = new CornerRadius(artR);
        ArtFrame.BorderBrush = CreateFrozenBrush(isLight ? Color.FromArgb(42, 15, 23, 42) : Color.FromArgb(34, 255, 255, 255));
        ArtRect.RadiusX = Math.Max(0, artR - 1.0);
        ArtRect.RadiusY = Math.Max(0, artR - 1.0);
        ArtFallbackGlyph.FontSize = Math.Round(13.0 * fs);

        double vizW = Math.Round(64.0 * fs);
        double vizH = Math.Round(22.0 * fs);
        Visualizer.Width = vizW;
        Visualizer.Height = vizH;
        Visualizer.Margin = new Thickness(0);

        double btnSz = Math.Round((_isEmbeddedInTaskbar ? 24.0 : 25.0) * fs);
        double iconSz = Math.Round(11.5 * fs);
        InlineControlsPanel.Margin = new Thickness(Math.Round(7.0 * fs), 0, 0, 0);
        InlineDivider.Height = Math.Round(16.0 * fs);
        InlineDivider.Margin = new Thickness(0, 0, Math.Round(5.0 * fs), 0);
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
        double padL = Math.Round((_isEmbeddedInTaskbar ? 6.0 : 7.0) * fs);
        double padR = InlineControlsPanel.Visibility == Visibility.Visible
            ? Math.Round((_isEmbeddedInTaskbar ? 4.0 : 5.0) * fs)
            : padL;

        double cornerR;
        if (_isEmbeddedInTaskbar)
        {
            double maxInnerH = Math.Clamp(Math.Round(_lastStableTrayHeight - 8.0), 28, 46);
            PillContainer.Padding = new Thickness(padL, seamlessBarRoom ? Math.Round(1.0 * fs) : Math.Round(1.5 * fs), padR, seamlessBarRoom ? Math.Round(3.5 * fs) : Math.Round(1.5 * fs));
            cornerR = _settings.Aesthetic == "ambient-strip" ? 2.0 : _settings.Aesthetic == "obsidian-glass" ? Math.Round(maxInnerH * 0.5) : Math.Round(5.0 * fs);
            PillContainer.CornerRadius = new CornerRadius(cornerR);
            BeatGlowRing.CornerRadius = new CornerRadius(cornerR);
            Height = Math.Clamp(Math.Round(38.0 * fs), 28, maxInnerH);
        }
        else
        {
            double targetH = Math.Clamp(Math.Round(38.0 * fs), 33, 56);
            PillContainer.Padding = new Thickness(padL, topPadAdj, padR, botPadAdj);
            cornerR = _settings.Aesthetic == "ambient-strip" ? 2.0 : _settings.Aesthetic == "obsidian-glass" ? Math.Round(targetH * 0.5) : Math.Round(9.0 * fs);
            PillContainer.CornerRadius = new CornerRadius(cornerR);
            BeatGlowRing.CornerRadius = new CornerRadius(cornerR);
            Height = targetH;
        }
        ApplyProgressBarGeometry(cornerR, fs);
        TrackPanel.Margin = new Thickness(Math.Round(8.0 * fs), 0, Math.Round(8.0 * fs), 0);
        UpdateTaskbarProgressUi(forceQuery: false);

        TitleText.FontSize = 11.0 * fs;
        TitleText.LineHeight = Math.Round(13.0 * fs);
        ArtistText.FontSize = 9.5 * fs;
        ArtistText.LineHeight = Math.Round(11.0 * fs);
        ArtistText.Margin = new Thickness(0, Math.Round(1.0 * fs), 0, 0);
        double trackCap = Math.Round(Math.Clamp((maxW - 114.0) * fs, 68.0, 320.0));
        TrackPanel.MaxWidth = trackCap;
        double inlineExtra = InlineControlsPanel.Visibility == Visibility.Visible ? (btnSz * 3 + Math.Round(20.0 * fs)) : 0;
        MaxWidth = Math.Round(trackCap + artSz + vizW + Math.Round(36.0 * fs) + inlineExtra);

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

        TitleText.Foreground = CreateFrozenBrush(isLight ? Color.FromRgb(11, 18, 32) : Color.FromRgb(248, 250, 252));
        ArtistText.Foreground = CreateFrozenBrush(isLight ? Color.FromRgb(51, 65, 85) : Color.FromRgb(184, 196, 212));
        InlineDivider.Background = CreateFrozenBrush(isLight ? Color.FromArgb(52, 15, 23, 42) : Color.FromArgb(40, 255, 255, 255));
        Resources["PillHoverBg"] = CreateFrozenBrush(isLight ? Color.FromArgb(32, 15, 23, 42) : Color.FromArgb(30, 255, 255, 255));
        _attachedHoverBgBrush = CreateFrozenBrush(isLight ? Color.FromArgb(28, 15, 23, 42) : Color.FromArgb(24, 255, 255, 255));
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

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private void RefreshTitleLayout()
    {
        double titleH = Math.Ceiling(TitleText.FontSize * 1.24);
        TitleClip.Height = titleH;
        TitleCanvas.Height = titleH;

        bool allowScroll = _settings.ScrollLongTitles && _settings.ShowTrackText;
        TitleText.TextTrimming = allowScroll ? TextTrimming.None : TextTrimming.CharacterEllipsis;
        TitleText.MaxWidth = allowScroll ? double.PositiveInfinity : TrackPanel.MaxWidth;
        TitleText.Measure(new Size(double.PositiveInfinity, titleH));
        double titleTop = Math.Max(0, Math.Floor((titleH - TitleText.DesiredSize.Height) * 0.5));
        Canvas.SetTop(TitleText, titleTop);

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
}
