using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace PulseBar;

public partial class FlyoutWindow : Window
{
    private const int GWL_HWNDPARENT = -8;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;
    private const int WCA_ACCENT_POLICY = 19;
    private const int ACCENT_DISABLED = 0;
    private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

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

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly Func<Task> _onPrev;
    private readonly Func<Task> _onPlayPause;
    private readonly Func<Task> _onNext;
    private readonly Func<double, Task> _onSeek;
    private readonly Action<string> _onSelectSession;
    private readonly Action _onCycleSession;
    private readonly Func<(double PosSec, double DurSec, bool IsPlaying)> _onQueryTimeline;
    private readonly Func<(bool Available, float Volume, bool Muted)> _onGetAppVolume;
    private readonly Func<float?, bool?, (bool Available, float Volume, bool Muted)> _onSetAppVolume;
    private readonly Action _onAfterShow;
    private readonly Action _onOpenSettings;
    private readonly Action _onOpenApp;
    private readonly DispatcherTimer _timelineTimer;
    private DispatcherTimer? _copyResetTimer;

    private bool _isPlaying;
    private bool _canSeek;
    private bool _isSeeking;
    private double _posSec;
    private double _durSec;
    private bool _hasTrack;
    private bool _showRemainingTime;
    private double _fontScale = 1.0;
    private IntPtr _ownerTrayHwnd;
    private string? _lastThemeKey;
    private bool _isLightTheme;
    private bool _blurRequested;
    private Color _blurTintColor = Color.FromArgb(122, 18, 19, 22);
    private bool _updatingVolumeUi;
    private int _volPollTicks;
    private int _volRefreshPending;
    private int _volRefreshQueued;
    private int _openingApp;
    private readonly object _volWriteLock = new();
    private float? _queuedAppVol;
    private bool? _queuedAppMute;
    private bool _volWriteRunning;
    private string _currentAppName = "App";
    private string _currentTitle = "";
    private string _currentArtist = "";
    private string _currentMetaText = "SMTC Ready";
    private bool _showVolume = true;
    private bool _showOutput = true;
    private bool _compactMode;
    private double _cornerRadius = 10.0;
    private double _dpiScaleX = 1.0;
    private double _dpiScaleY = 1.0;

    public long LastClosedTicks { get; private set; }

    public FlyoutWindow(
        Func<Task> onPrev,
        Func<Task> onPlayPause,
        Func<Task> onNext,
        Func<double, Task> onSeek,
        Action<string> onSelectSession,
        Action onCycleSession,
        Func<(double PosSec, double DurSec, bool IsPlaying)> onQueryTimeline,
        Func<(bool Available, float Volume, bool Muted)> onGetAppVolume,
        Func<float?, bool?, (bool Available, float Volume, bool Muted)> onSetAppVolume,
        Action onAfterShow,
        Action onOpenSettings,
        Action onOpenApp)
    {
        InitializeComponent();
        _onPrev = onPrev;
        _onPlayPause = onPlayPause;
        _onNext = onNext;
        _onSeek = onSeek;
        _onSelectSession = onSelectSession;
        _onCycleSession = onCycleSession;
        _onQueryTimeline = onQueryTimeline;
        _onGetAppVolume = onGetAppVolume;
        _onSetAppVolume = onSetAppVolume;
        _onAfterShow = onAfterShow;
        _onOpenSettings = onOpenSettings;
        _onOpenApp = onOpenApp;

        _timelineTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timelineTimer.Tick += (_, _) =>
        {
            if (_isSeeking) return;
            var (pos, dur, playing) = _onQueryTimeline();
            _posSec = pos;
            _durSec = dur;
            _isPlaying = playing;
            UpdateTimelineUi();
            if (++_volPollTicks >= 4)
            {
                _volPollTicks = 0;
                if (!FlyoutVolumeSlider.IsMouseCaptureWithin)
                    RefreshAppVolume();
            }
        };

        SourceInitialized += (_, _) =>
        {
            UpdateDpi();
            ApplyWindowBackdrop(_blurRequested, _blurTintColor);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                HideFlyout();
                e.Handled = true;
            }
            else if (e.Key == Key.Space && _hasTrack)
            {
                _ = _onPlayPause();
                e.Handled = true;
            }
            else if (e.Key == Key.Left && _hasTrack)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                    _ = _onPrev();
                else if (_canSeek && _durSec > 1)
                    _ = _onSeek(Math.Max(0, _posSec - 5.0));
                e.Handled = true;
            }
            else if (e.Key == Key.Right && _hasTrack)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
                    _ = _onNext();
                else if (_canSeek && _durSec > 1)
                    _ = _onSeek(Math.Min(_durSec, _posSec + 5.0));
                e.Handled = true;
            }
            else if (e.Key == Key.Up && _showVolume && FlyoutVolumeRow.Visibility == Visibility.Visible && FlyoutVolumeSlider.IsEnabled)
            {
                AdjustAppVolumeBy(0.05f);
                e.Handled = true;
            }
            else if (e.Key == Key.Down && _showVolume && FlyoutVolumeRow.Visibility == Visibility.Visible && FlyoutVolumeSlider.IsEnabled)
            {
                AdjustAppVolumeBy(-0.05f);
                e.Handled = true;
            }
            else if (e.Key == Key.M && _hasTrack)
            {
                OnMuteToggleClick(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.Tab)
            {
                _onCycleSession();
                e.Handled = true;
            }
            else if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) != 0 && _hasTrack)
            {
                CopyCurrentTrackToClipboard();
                e.Handled = true;
            }
        };
        Deactivated += (_, _) => HideFlyout();
        Closed += (_, _) =>
        {
            _timelineTimer.Stop();
            _copyResetTimer?.Stop();
        };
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

    private string _lastOutputDevice = "Default Audio";

    private static string NormalizeFlyoutTheme(string? raw) => raw switch
    {
        "acrylic" => "album-tint",
        "solid" => "obsidian",
        "auto" => "translucent",
        "album-tint" or "clear-frost" or "obsidian" or "translucent" => raw,
        _ => "translucent",
    };

    private static Color MixColor(Color a, Color b, double amount)
    {
        double t = Math.Clamp(amount, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    public void ApplyTheme(
        bool isLight,
        string flyoutTheme = "translucent",
        double flyoutOpacity = 0.48,
        string aesthetic = "windhawk-fluentglass",
        bool lowGpuFlat = false,
        double fontScale = 1.0,
        Color? accentColor = null,
        Color? secondaryColor = null,
        double cornerRadius = 10.0,
        bool compact = false,
        bool showVolume = true,
        bool showOutput = true)
    {
        double clamped = Math.Clamp(flyoutOpacity, 0.15, 1.0);
        double fs = Math.Clamp(fontScale <= 0 ? 1.0 : fontScale, 0.85, 1.45);
        double rad = Math.Clamp(cornerRadius <= 0 ? 10.0 : cornerRadius, 6.0, 20.0);
        string theme = NormalizeFlyoutTheme(flyoutTheme);
        Color accent = accentColor ?? Color.FromRgb(59, 130, 246);
        Color secondary = secondaryColor ?? Color.FromRgb(56, 189, 248);
        string tintKey = theme == "album-tint"
            ? $"{accent.R},{accent.G},{accent.B}|{secondary.R},{secondary.G},{secondary.B}"
            : "-";
        string key = $"{isLight}|{theme}|{clamped:F2}|{aesthetic}|{lowGpuFlat}|{fs:F2}|{tintKey}|{rad:F0}|{compact}|{showVolume}|{showOutput}";
        if (string.Equals(key, _lastThemeKey, StringComparison.Ordinal))
            return;
        _lastThemeKey = key;
        _isLightTheme = isLight;
        _fontScale = fs;
        _cornerRadius = rad;
        _compactMode = compact;
        _showVolume = showVolume;
        _showOutput = showOutput;

        double artSize = Math.Round((compact ? 42.0 : 52.0) * fs);
        double sideBtn = Math.Round((compact ? 34.0 : 40.0) * fs);
        double playBtn = Math.Round((compact ? 36.0 : 42.0) * fs);
        double topBtn = Math.Round((compact ? 26.0 : 30.0) * fs);
        double muteBtn = Math.Round((compact ? 24.0 : 28.0) * fs);
        double pad = Math.Round((compact ? 10.0 : 14.0) * fs);

        FlyoutCard.Width = Math.Round((compact ? 292.0 : 320.0) * fs);
        FlyoutCard.Padding = new Thickness(pad);
        FlyoutCard.CornerRadius = new CornerRadius(Math.Round(_cornerRadius));
        FlyoutOutputBtn.Visibility = _showOutput ? Visibility.Visible : Visibility.Collapsed;
        if (!_showVolume)
            FlyoutVolumeRow.Visibility = Visibility.Collapsed;
        double artRadius = Math.Round((compact ? 7.0 : 9.0) * fs);
        FlyoutArtBorder.Width = artSize;
        FlyoutArtBorder.Height = artSize;
        FlyoutArtBorder.CornerRadius = new CornerRadius(artRadius);
        FlyoutArtRect.RadiusX = Math.Max(0, artRadius - 1.0);
        FlyoutArtRect.RadiusY = Math.Max(0, artRadius - 1.0);

        FlyoutTitle.FontSize = 13.5 * fs;
        FlyoutArtist.FontSize = 11.5 * fs;
        FlyoutMeta.FontSize = 10.5 * fs;
        FlyoutElapsedText.FontSize = 10.0 * fs;
        FlyoutDurationText.FontSize = 10.0 * fs;
        FlyoutLiveText.FontSize = 9.5 * fs;

        FlyoutProgressHitArea.Height = Math.Round(18.0 * fs);
        FlyoutProgressTrack.Height = Math.Round(5.0 * fs);
        FlyoutProgressTrack.CornerRadius = new CornerRadius(Math.Round(2.5 * fs));
        FlyoutProgressFill.Height = Math.Round(5.0 * fs);
        FlyoutProgressFill.CornerRadius = new CornerRadius(Math.Round(2.5 * fs));
        FlyoutArtFallbackGlyph.FontSize = Math.Round(22.0 * fs);

        FlyoutPrevBtn.Width = sideBtn;
        FlyoutPrevBtn.Height = sideBtn;
        FlyoutPrevBtn.FontSize = 13.5 * fs;
        FlyoutNextBtn.Width = sideBtn;
        FlyoutNextBtn.Height = sideBtn;
        FlyoutNextBtn.FontSize = 13.5 * fs;

        FlyoutPlayBtn.Width = playBtn;
        FlyoutPlayBtn.Height = playBtn;
        FlyoutPlayBtn.FontSize = 14.5 * fs;
        FlyoutPlayBtn.Tag = new CornerRadius(playBtn * 0.5);

        FlyoutSwitchBtn.Width = topBtn;
        FlyoutSwitchBtn.Height = topBtn;
        FlyoutSwitchBtn.FontSize = 12.0 * fs;
        FlyoutSettingsBtn.Width = topBtn;
        FlyoutSettingsBtn.Height = topBtn;
        FlyoutSettingsBtn.FontSize = 13.0 * fs;

        FlyoutMuteBtn.Width = muteBtn;
        FlyoutMuteBtn.Height = muteBtn;
        FlyoutMuteBtn.FontSize = 12.5 * fs;
        FlyoutVolAppLabel.FontSize = 10.0 * fs;
        FlyoutVolAppLabel.MaxWidth = Math.Round(72.0 * fs);
        FlyoutVolumePctText.FontSize = 10.0 * fs;
        FlyoutVolumePctText.MinWidth = Math.Round(32.0 * fs);

        foreach (UIElement child in FlyoutSessionsPanel.Children)
        {
            if (child is Button chip)
                chip.FontSize = 10.5 * fs;
        }

        byte alpha;
        Color baseDark = Color.FromRgb(18, 19, 22);
        Color baseLight = Color.FromRgb(250, 250, 252);
        bool fullSolid = clamped >= 0.995;
        bool wantBlur = !lowGpuFlat && theme != "obsidian" && !fullSolid;

        Color tintBase;
        if (theme == "obsidian")
        {
            wantBlur = false;
            alpha = 255;
            tintBase = isLight ? Color.FromRgb(255, 255, 255) : Color.FromRgb(6, 6, 8);
        }
        else if (theme == "clear-frost")
        {
            tintBase = isLight ? Color.FromRgb(236, 243, 252) : Color.FromRgb(22, 26, 36);
            alpha = fullSolid
                ? (byte)255
                : (byte)Math.Round(Math.Clamp(clamped * (isLight ? 0.24 : 0.22), 0.08, 0.46) * 255);
        }
        else if (theme == "album-tint")
        {
            Color targetBase = isLight ? Color.FromRgb(248, 249, 252) : Color.FromRgb(14, 15, 20);
            tintBase = MixColor(targetBase, accent, isLight ? 0.24 : 0.36);
            alpha = fullSolid
                ? (byte)255
                : (byte)Math.Round(Math.Clamp(Math.Max(clamped, 0.42), 0.28, 0.94) * 255);
        }
        else
        {
            // Default: Neutral Glass (balanced smoked Windows 11 glass)
            tintBase = isLight ? baseLight : baseDark;
            alpha = fullSolid ? (byte)255 : (byte)Math.Round(clamped * 255);
        }

        _blurRequested = wantBlur;
        _blurTintColor = Color.FromArgb(alpha, tintBase.R, tintBase.G, tintBase.B);
        bool blurApplied = ApplyWindowBackdrop(wantBlur, _blurTintColor);

        Brush cardBgBrush;
        Color borderColor;
        if (theme == "album-tint")
        {
            Color endBase = isLight ? Color.FromRgb(248, 249, 252) : Color.FromRgb(12, 13, 18);
            Color topTint = MixColor(endBase, accent, isLight ? 0.34 : 0.56);
            Color midTint = MixColor(endBase, secondary, isLight ? 0.22 : 0.36);
            byte topA = blurApplied ? (byte)Math.Round(Math.Clamp(clamped * 0.68, 0.34, 0.62) * 255) : (byte)242;
            byte midA = blurApplied ? (byte)Math.Round(Math.Clamp(clamped * 0.38, 0.18, 0.38) * 255) : (byte)244;
            byte endA = blurApplied ? (byte)Math.Round(Math.Clamp(clamped * 0.24, 0.10, 0.26) * 255) : (byte)248;
            var grad = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
            };
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(topA, topTint.R, topTint.G, topTint.B), 0.0));
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(midA, midTint.R, midTint.G, midTint.B), 0.52));
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(endA, endBase.R, endBase.G, endBase.B), 1.0));
            grad.Freeze();
            cardBgBrush = grad;
            borderColor = Color.FromArgb(isLight ? (byte)108 : (byte)128, accent.R, accent.G, accent.B);
        }
        else if (theme == "obsidian")
        {
            cardBgBrush = FrozenBrush(tintBase);
            borderColor = isLight
                ? Color.FromArgb(46, 15, 23, 42)
                : Color.FromArgb(42, 255, 255, 255);
        }
        else if (theme == "clear-frost")
        {
            var frostGrad = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
            };
            if (blurApplied)
            {
                frostGrad.GradientStops.Add(new GradientStop(Color.FromArgb(isLight ? (byte)76 : (byte)46, 255, 255, 255), 0.0));
                frostGrad.GradientStops.Add(new GradientStop(Color.FromArgb(isLight ? (byte)18 : (byte)16, tintBase.R, tintBase.G, tintBase.B), 1.0));
            }
            else
            {
                frostGrad.GradientStops.Add(new GradientStop(Color.FromArgb(isLight ? (byte)196 : (byte)172, 255, 255, 255), 0.0));
                frostGrad.GradientStops.Add(new GradientStop(Color.FromArgb(Math.Max(alpha, (byte)155), tintBase.R, tintBase.G, tintBase.B), 1.0));
            }
            frostGrad.Freeze();
            cardBgBrush = frostGrad;
            borderColor = isLight
                ? Color.FromArgb(232, 255, 255, 255)
                : Color.FromArgb(116, 255, 255, 255);
        }
        else
        {
            // When DWM AcrylicBlurBehind handles tint+opacity via GradientColor, keep Card surface near-transparent for hit-testing so tints never double
            var cardBg = blurApplied
                ? Color.FromArgb(4, tintBase.R, tintBase.G, tintBase.B)
                : Color.FromArgb(Math.Max(alpha, (byte)216), tintBase.R, tintBase.G, tintBase.B);
            cardBgBrush = FrozenBrush(cardBg);
            borderColor = isLight
                ? Color.FromArgb(46, 15, 23, 42)
                : Color.FromArgb(wantBlur ? (byte)64 : (byte)48, 255, 255, 255);
        }

        FlyoutCard.Background = cardBgBrush;
        FlyoutCard.BorderBrush = FrozenBrush(borderColor);
        var titleBrush = FrozenBrush(isLight ? Color.FromRgb(15, 23, 42) : Color.FromRgb(248, 250, 252));
        var artistBrush = FrozenBrush(isLight ? Color.FromRgb(51, 65, 85) : Color.FromRgb(212, 216, 222));
        var metaBrush = FrozenBrush(isLight ? Color.FromRgb(71, 85, 105) : Color.FromRgb(156, 163, 175));
        FlyoutTitle.Foreground = titleBrush;
        FlyoutArtist.Foreground = artistBrush;
        FlyoutMeta.Foreground = metaBrush;
        FlyoutOpenHintIcon.Foreground = metaBrush;
        FlyoutOpenHintIcon.FontSize = 9.0 * fs;
        FlyoutPrevBtn.Foreground = titleBrush;
        FlyoutNextBtn.Foreground = titleBrush;
        FlyoutSwitchBtn.Foreground = titleBrush;
        FlyoutSettingsBtn.Foreground = titleBrush;
        FlyoutMuteBtn.Foreground = titleBrush;
        FlyoutElapsedText.Foreground = metaBrush;
        FlyoutDurationText.Foreground = metaBrush;
        FlyoutArtBorder.BorderBrush = FrozenBrush(isLight ? Color.FromArgb(26, 15, 23, 42) : Color.FromArgb(36, 255, 255, 255));
        FlyoutVolAppLabel.Foreground = metaBrush;
        FlyoutVolumePctText.Foreground = metaBrush;
        FlyoutOutputIcon.Foreground = metaBrush;
        FlyoutOutputText.Foreground = metaBrush;
        FlyoutProgressTrack.Background = FrozenBrush(isLight ? Color.FromArgb(38, 15, 23, 42) : Color.FromArgb(40, 255, 255, 255));
        FlyoutSessionsDivider.Background = FrozenBrush(isLight ? Color.FromArgb(28, 15, 23, 42) : Color.FromArgb(31, 255, 255, 255));
        Resources["VolTrackBg"] = FrozenBrush(isLight ? Color.FromArgb(42, 15, 23, 42) : Color.FromArgb(56, 255, 255, 255));
        Resources["VolThumbBg"] = FrozenBrush(isLight ? Color.FromRgb(255, 255, 255) : Color.FromRgb(54, 58, 66));
        Resources["VolThumbBorder"] = FrozenBrush(isLight ? Color.FromArgb(46, 15, 23, 42) : Color.FromArgb(58, 255, 255, 255));
        Resources["FlyoutHoverBg"] = FrozenBrush(isLight ? Color.FromArgb(30, 15, 23, 42) : Color.FromArgb(44, 255, 255, 255));
    }

    private static SolidColorBrush FrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private bool ApplyWindowBackdrop(bool enableBlur, Color tintColor)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return false;

            int corner = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

            uint abgr = ((uint)tintColor.A << 24) | ((uint)tintColor.B << 16) | ((uint)tintColor.G << 8) | tintColor.R;
            var accent = new AccentPolicy
            {
                AccentState = enableBlur ? ACCENT_ENABLE_ACRYLICBLURBEHIND : ACCENT_DISABLED,
                AccentFlags = enableBlur ? 2 : 0,
                GradientColor = enableBlur ? abgr : 0,
                AnimationId = 0,
            };
            int size = Marshal.SizeOf(accent);
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, ptr, false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = WCA_ACCENT_POLICY,
                    Data = ptr,
                    SizeOfData = size,
                };
                int ok = SetWindowCompositionAttribute(hwnd, ref data);
                return enableBlur && ok != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
        catch { return false; }
    }

    public void UpdateTrack(MediaTrackInfo? track, string filterMode, ImageSource? artSource)
    {
        if (track is null)
        {
            _isPlaying = false;
            _canSeek = false;
            _posSec = 0;
            _durSec = 0;
            _currentAppName = "App";
            FlyoutTitle.Text = filterMode == "music-only" ? "Music Only (Idle)" : "No Active Media";
            FlyoutArtist.Text = "Waiting for Spotify or media";
            FlyoutMeta.Text = "SMTC Ready";
            FlyoutOutputText.Text = _lastOutputDevice;
            FlyoutPlayBtn.Content = "\uE768";
            _hasTrack = false;
            FlyoutPlayBtn.IsEnabled = false;
            FlyoutPrevBtn.IsEnabled = false;
            FlyoutNextBtn.IsEnabled = false;
            FlyoutProgressHitArea.Cursor = Cursors.Arrow;
            FlyoutArtImageBrush.ImageSource = null;
            FlyoutArtRect.Visibility = Visibility.Collapsed;
            FlyoutArtFallbackGlyph.Text = "\uE8D6";
            FlyoutArtFallbackGlyph.Foreground = FrozenBrush(Color.FromRgb(59, 130, 246));
            FlyoutArtBorder.Background = FrozenBrush(Color.FromArgb(48, 59, 130, 246));
            FlyoutArtFallbackGlyph.Visibility = Visibility.Visible;
            FlyoutVolumeRow.Visibility = Visibility.Collapsed;
            FlyoutAppBtn.IsEnabled = false;
            FlyoutOpenHintIcon.Visibility = Visibility.Collapsed;
            UpdateTimelineUi();
            RebuildSessions(null);
            return;
        }

        _hasTrack = true;
        _isPlaying = track.IsPlaying;
        _canSeek = track.CanSeek;
        _currentAppName = track.AppName;
        _currentTitle = track.Title ?? "";
        _currentArtist = track.Artist ?? "";
        var (livePos, liveDur, livePlaying) = _onQueryTimeline();
        _posSec = liveDur > 0 ? livePos : track.PositionSec;
        _durSec = liveDur > 0 ? liveDur : track.DurationSec;
        _isPlaying = liveDur > 0 ? livePlaying : track.IsPlaying;

        FlyoutAppBtn.IsEnabled = true;
        FlyoutOpenHintIcon.Visibility = Visibility.Visible;
        FlyoutTitle.Text = track.Title;
        FlyoutArtist.Text = track.Artist;
        _currentMetaText = string.IsNullOrWhiteSpace(track.Album) || string.Equals(track.Album, track.AppName, StringComparison.OrdinalIgnoreCase)
            ? track.AppName
            : $"{track.AppName} · {track.Album}";
        FlyoutMeta.Text = _currentMetaText;
        _lastOutputDevice = string.IsNullOrWhiteSpace(track.OutputDeviceName) ? _lastOutputDevice : track.OutputDeviceName;
        FlyoutOutputText.Text = _lastOutputDevice;
        FlyoutOutputBtn.Visibility = _showOutput ? Visibility.Visible : Visibility.Collapsed;
        FlyoutPlayBtn.Content = _isPlaying ? "\uE769" : "\uE768";
        FlyoutPlayBtn.IsEnabled = track.CanPlayPause;
        FlyoutPrevBtn.IsEnabled = track.CanGoPrevious;
        FlyoutNextBtn.IsEnabled = track.CanGoNext;
        FlyoutProgressHitArea.Cursor = _canSeek && _durSec > 1 ? Cursors.Hand : Cursors.Arrow;
        var accentBrush = FrozenBrush(track.PrimaryColor);
        FlyoutPlayBtn.Background = accentBrush;
        FlyoutProgressFill.Background = accentBrush;
        Resources["VolAccentBg"] = accentBrush;
        FlyoutArtImageBrush.ImageSource = artSource;
        if (artSource is null)
        {
            FlyoutArtRect.Visibility = Visibility.Collapsed;
            string lower = $"{track.AppId} {track.AppName}".ToLowerInvariant();
            bool isBrowser = lower.Contains("edge") || lower.Contains("chrome") || lower.Contains("brave") || lower.Contains("firefox") || lower.Contains("opera");
            FlyoutArtFallbackGlyph.Text = isBrowser ? "\uE774" : track.MediaType == "video" ? "\uE714" : "\uE8D6";
            FlyoutArtFallbackGlyph.Foreground = accentBrush;
            FlyoutArtBorder.Background = FrozenBrush(Color.FromArgb(46, track.PrimaryColor.R, track.PrimaryColor.G, track.PrimaryColor.B));
            FlyoutArtFallbackGlyph.Visibility = Visibility.Visible;
        }
        else
        {
            FlyoutArtRect.Visibility = Visibility.Visible;
            FlyoutArtFallbackGlyph.Visibility = Visibility.Collapsed;
            FlyoutArtBorder.Background = FrozenBrush(Color.FromRgb(30, 41, 59));
        }
        UpdateTimelineUi();
        RebuildSessions(track);
        RefreshAppVolumeAsync();
    }

    public void UpdateOutputDevice(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return;
        _lastOutputDevice = deviceName.Trim();
        FlyoutOutputText.Text = _lastOutputDevice;
    }

    public void RefreshAppVolume()
    {
        RefreshAppVolumeAsync();
    }

    private void RefreshAppVolumeAsync()
    {
        if (!_showVolume)
        {
            FlyoutVolumeRow.Visibility = Visibility.Collapsed;
            return;
        }
        if (System.Threading.Interlocked.CompareExchange(ref _volRefreshPending, 1, 0) != 0)
        {
            System.Threading.Interlocked.Exchange(ref _volRefreshQueued, 1);
            return;
        }

        string targetApp = _currentAppName;
        _ = Task.Run(() =>
        {
            (bool Available, float Volume, bool Muted) res = (false, 1f, false);
            try { res = _onGetAppVolume(); }
            catch { }
            finally { System.Threading.Interlocked.Exchange(ref _volRefreshPending, 0); }

            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(() =>
            {
                bool rerun = System.Threading.Interlocked.Exchange(ref _volRefreshQueued, 0) == 1;
                if (!res.Available || !_showVolume)
                {
                    if (!rerun || !_showVolume)
                        FlyoutVolumeRow.Visibility = Visibility.Collapsed;
                }
                else if (!FlyoutVolumeSlider.IsMouseCaptureWithin)
                {
                    ApplyAppVolumeUi(_currentAppName.Length > 0 ? _currentAppName : targetApp, res.Volume, res.Muted);
                }
                if (rerun && _showVolume)
                    RefreshAppVolumeAsync();
            });
        });
    }

    private void ApplyAppVolumeUi(string appName, float vol, bool muted)
    {
        if (!_showVolume)
        {
            FlyoutVolumeRow.Visibility = Visibility.Collapsed;
            return;
        }
        _updatingVolumeUi = true;
        try
        {
            FlyoutVolumeRow.Visibility = Visibility.Visible;
            int pct = (int)Math.Round(Math.Clamp(vol, 0f, 1f) * 100f);
            FlyoutVolAppLabel.Text = appName;
            FlyoutVolumeSlider.Value = pct;
            FlyoutMuteBtn.Content = (muted || pct == 0) ? "\uE74F" : "\uE767";
            FlyoutVolumePctText.Text = muted ? "Muted" : $"{pct}%";
        }
        finally
        {
            _updatingVolumeUi = false;
        }
    }

    private void OnAppVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolumeUi) return;
        float targetVol = (float)Math.Clamp(e.NewValue / 100.0, 0.0, 1.0);
        int pct = (int)Math.Round(targetVol * 100f);
        FlyoutMuteBtn.Content = pct == 0 ? "\uE74F" : "\uE767";
        FlyoutVolumePctText.Text = $"{pct}%";
        EnqueueAppVolumeWrite(targetVol, targetVol > 0 ? false : null);
    }

    private void EnqueueAppVolumeWrite(float? targetVol, bool? targetMute)
    {
        bool startWorker = false;
        lock (_volWriteLock)
        {
            if (targetVol.HasValue) _queuedAppVol = targetVol;
            if (targetMute.HasValue) _queuedAppMute = targetMute;
            if (!_volWriteRunning)
            {
                _volWriteRunning = true;
                startWorker = true;
            }
        }
        if (!startWorker) return;

        _ = Task.Run(() =>
        {
            (bool Available, float Volume, bool Muted) lastResult = default;
            while (true)
            {
                float? vol;
                bool? mute;
                lock (_volWriteLock)
                {
                    if (!_queuedAppVol.HasValue && !_queuedAppMute.HasValue)
                    {
                        _volWriteRunning = false;
                        break;
                    }
                    vol = _queuedAppVol;
                    mute = _queuedAppMute;
                    _queuedAppVol = null;
                    _queuedAppMute = null;
                }
                lastResult = _onSetAppVolume(vol, mute);
            }
            if (lastResult.Available)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (!FlyoutVolumeSlider.IsMouseCaptureWithin)
                        ApplyAppVolumeUi(_currentAppName, lastResult.Volume, lastResult.Muted);
                });
            }
        });
    }

    private void OnMuteToggleClick(object sender, RoutedEventArgs e)
    {
        _ = Task.Run(() =>
        {
            var cur = _onGetAppVolume();
            if (!cur.Available) return;
            var res = _onSetAppVolume(null, !cur.Muted);
            if (res.Available)
            {
                Dispatcher.BeginInvoke(() =>
                    ApplyAppVolumeUi(_currentAppName, res.Volume, res.Muted));
            }
        });
    }

    private void AdjustAppVolumeBy(float delta)
    {
        if (!_showVolume || FlyoutVolumeRow.Visibility != Visibility.Visible || !FlyoutVolumeSlider.IsEnabled)
            return;
        double nextPct = Math.Round(Math.Clamp(FlyoutVolumeSlider.Value + delta * 100.0, 0.0, 100.0));
        FlyoutVolumeSlider.Value = nextPct;
    }

    private void OnVolumeRowMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_showVolume || FlyoutVolumeRow.Visibility != Visibility.Visible || !FlyoutVolumeSlider.IsEnabled)
            return;
        float step = e.Delta > 0 ? 0.04f : -0.04f;
        AdjustAppVolumeBy(step);
        e.Handled = true;
    }

    private void CopyCurrentTrackToClipboard()
    {
        if (!_hasTrack || string.IsNullOrWhiteSpace(_currentTitle)) return;
        try
        {
            string formatted = string.IsNullOrWhiteSpace(_currentArtist)
                ? _currentTitle
                : $"{_currentTitle} — {_currentArtist}";
            Clipboard.SetText(formatted);
            FlyoutMeta.Text = "Copied to clipboard!";
            if (_copyResetTimer is null)
            {
                _copyResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
                _copyResetTimer.Tick += (_, _) =>
                {
                    _copyResetTimer.Stop();
                    if (_hasTrack) FlyoutMeta.Text = _currentMetaText;
                };
            }
            _copyResetTimer.Stop();
            _copyResetTimer.Start();
        }
        catch { }
    }

    public void ShowNearWidget(double widgetLeft, double widgetTop, double widgetWidth, IntPtr trayHwnd)
    {
        var (livePos, liveDur, livePlaying) = _onQueryTimeline();
        if (liveDur > 0 || livePos > 0)
        {
            _posSec = livePos;
            _durSec = liveDur;
            _isPlaying = livePlaying;
            UpdateTimelineUi();
        }
        RefreshAppVolumeAsync();

        UpdateDpi();
        UpdateLayout();
        double cardW = ActualWidth > 40 ? ActualWidth : FlyoutCard.Width;
        double cardH = ActualHeight > 40 ? ActualHeight : 210;

        var mon = GetMonitorDip(trayHwnd, widgetLeft + widgetWidth * 0.5, widgetTop, _dpiScaleX, _dpiScaleY);
        double minX = mon.Left + 8;
        double maxX = Math.Max(minX, mon.Right - cardW - 8);
        double minY = mon.Top + 8;
        double maxY = Math.Max(minY, mon.Bottom - cardH - 8);

        bool placeBelow = (widgetTop - cardH - 8) < minY && (widgetTop + 48 + cardH + 8) <= mon.Bottom;
        Left = Math.Clamp(widgetLeft + (widgetWidth - cardW) * 0.5, minX, maxX);
        Top = placeBelow
            ? Math.Clamp(widgetTop + 48, minY, maxY)
            : Math.Max(minY, widgetTop - cardH - 8);

        Show();
        AttachOwnerToTaskbar(trayHwnd);
        _onAfterShow();

        // Re-align once actual measured height (e.g. session chips / volume row) settles without re-raising taskbar over widget
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            double settledW = ActualWidth > 40 ? ActualWidth : cardW;
            double settledH = ActualHeight > 40 ? ActualHeight : cardH;
            double maxSX = Math.Max(minX, mon.Right - settledW - 8);
            double maxSY = Math.Max(minY, mon.Bottom - settledH - 8);
            double nextLeft = Math.Clamp(widgetLeft + (widgetWidth - settledW) * 0.5, minX, maxSX);
            bool belowNow = (widgetTop - settledH - 8) < minY && (widgetTop + 48 + settledH + 8) <= mon.Bottom;
            double nextTop = belowNow
                ? Math.Clamp(widgetTop + 48, minY, maxSY)
                : Math.Max(minY, widgetTop - settledH - 8);
            if (Math.Abs(nextLeft - Left) > 1.0) Left = nextLeft;
            if (Math.Abs(nextTop - Top) > 1.0) Top = nextTop;
            _onAfterShow();
            UpdateTimelineUi();
        });

        _timelineTimer.Start();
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

    public void HideFlyout()
    {
        _timelineTimer.Stop();
        if (_copyResetTimer is not null && _copyResetTimer.IsEnabled)
        {
            _copyResetTimer.Stop();
            if (_hasTrack) FlyoutMeta.Text = _currentMetaText;
        }
        if (IsVisible)
        {
            LastClosedTicks = Environment.TickCount64;
            Hide();
        }
    }

    private void AttachOwnerToTaskbar(IntPtr trayHwnd)
    {
        if (trayHwnd == IntPtr.Zero) return;
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (_ownerTrayHwnd != trayHwnd)
        {
            _ownerTrayHwnd = trayHwnd;
            if (IntPtr.Size == 8)
                SetWindowLongPtr64(hwnd, GWL_HWNDPARENT, trayHwnd);
            else
                SetWindowLong32(hwnd, GWL_HWNDPARENT, trayHwnd.ToInt32());
        }

        SetForegroundWindow(hwnd);
    }

    private void RebuildSessions(MediaTrackInfo? track)
    {
        FlyoutSessionsPanel.Children.Clear();
        if (track is null || track.Sessions.Count <= 1)
        {
            FlyoutSwitchBtn.Visibility = Visibility.Collapsed;
            FlyoutSessionsDivider.Visibility = Visibility.Collapsed;
            FlyoutSessionsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        FlyoutSwitchBtn.Visibility = Visibility.Visible;
        FlyoutSessionsDivider.Visibility = Visibility.Visible;
        FlyoutSessionsPanel.Visibility = Visibility.Visible;

        var flatStyle = TryFindResource("FlyoutFlatBtn") as Style;
        var chipInactiveFg = FrozenBrush(_isLightTheme ? Color.FromRgb(51, 65, 85) : Color.FromRgb(203, 213, 225));
        var chipInactiveBg = FrozenBrush(_isLightTheme ? Color.FromArgb(24, 15, 23, 42) : Color.FromArgb(32, 255, 255, 255));
        var chipActiveBg = FrozenBrush(Color.FromArgb(145, 59, 130, 246));
        foreach (var s in track.Sessions)
        {
            bool active = string.Equals(s.AppId, track.AppId, StringComparison.OrdinalIgnoreCase);
            var btn = new Button
            {
                Style = flatStyle,
                Content = s.IsPlaying ? $"▶ {s.AppName}" : $"❚❚ {s.AppName}",
                FontSize = 10.5 * _fontScale,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                Margin = new Thickness(0, 0, 6, 4),
                Padding = new Thickness(9, 4, 9, 4),
                Foreground = active ? Brushes.White : chipInactiveFg,
                Background = active ? chipActiveBg : chipInactiveBg,
            };
            string targetId = s.AppId;
            btn.Click += (_, _) => _onSelectSession(targetId);
            FlyoutSessionsPanel.Children.Add(btn);
        }
    }

    private void OnDurationToggleClick(object sender, MouseButtonEventArgs e)
    {
        if (_durSec <= 0) return;
        _showRemainingTime = !_showRemainingTime;
        UpdateTimelineUi();
        e.Handled = true;
    }

    private void UpdateTimelineUi()
    {
        bool isLive = _hasTrack && _durSec <= 0.1;
        FlyoutProgressHitArea.Visibility = isLive ? Visibility.Collapsed : Visibility.Visible;
        FlyoutElapsedText.Visibility = isLive ? Visibility.Collapsed : Visibility.Visible;
        FlyoutDurationText.Visibility = isLive ? Visibility.Collapsed : Visibility.Visible;
        FlyoutLiveBadge.Visibility = isLive ? Visibility.Visible : Visibility.Collapsed;
        if (isLive) return;

        FlyoutElapsedText.Text = FormatSec(_posSec);
        if (_showRemainingTime && _durSec > 0)
            FlyoutDurationText.Text = $"-{FormatSec(Math.Max(0, _durSec - _posSec))}";
        else
            FlyoutDurationText.Text = FormatSec(_durSec);
        double pct = _durSec > 0 ? Math.Clamp(_posSec / _durSec, 0, 1) : 0;
        double trackW = FlyoutProgressTrack.ActualWidth > 10
            ? FlyoutProgressTrack.ActualWidth
            : Math.Max(200.0, FlyoutCard.Width - FlyoutCard.Padding.Left - FlyoutCard.Padding.Right);
        FlyoutProgressFill.Width = trackW * pct;
    }

    private static string FormatSec(double sec)
    {
        int total = Math.Max(0, (int)Math.Round(sec));
        return $"{total / 60}:{total % 60:D2}";
    }

    private void OnProgressMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_canSeek || _durSec <= 1) return;
        _isSeeking = true;
        FlyoutProgressHitArea.CaptureMouse();
        PreviewSeekFromMouse(e.GetPosition(FlyoutProgressHitArea).X);
        e.Handled = true;
    }

    private void OnProgressMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isSeeking || !_canSeek || _durSec <= 1) return;
        PreviewSeekFromMouse(e.GetPosition(FlyoutProgressHitArea).X);
    }

    private async void OnProgressMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isSeeking) return;
        _isSeeking = false;
        if (FlyoutProgressHitArea.IsMouseCaptured) FlyoutProgressHitArea.ReleaseMouseCapture();
        if (_canSeek && _durSec > 1)
        {
            PreviewSeekFromMouse(e.GetPosition(FlyoutProgressHitArea).X);
            try { await _onSeek(_posSec); } catch { }
        }
        e.Handled = true;
    }

    private void OnProgressLostMouseCapture(object sender, MouseEventArgs e)
    {
        _isSeeking = false;
    }

    private void PreviewSeekFromMouse(double x)
    {
        double w = Math.Max(1.0, FlyoutProgressHitArea.ActualWidth);
        double pct = Math.Clamp(x / w, 0.0, 1.0);
        _posSec = pct * _durSec;
        UpdateTimelineUi();
    }

    private void OnOutputDeviceClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
        }
        catch { }
    }

    private async void OnPrevClick(object sender, RoutedEventArgs e)
    {
        try { await _onPrev(); } catch { }
    }
    private async void OnPlayPauseClick(object sender, RoutedEventArgs e)
    {
        try { await _onPlayPause(); } catch { }
    }
    private async void OnNextClick(object sender, RoutedEventArgs e)
    {
        try { await _onNext(); } catch { }
    }
    private void OnCycleSessionClick(object sender, RoutedEventArgs e) => _onCycleSession();
    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        _onOpenSettings();
    }

    private void OnAppHeaderClick(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        if (Interlocked.CompareExchange(ref _openingApp, 1, 0) != 0) return;
        _ = Task.Run(() =>
        {
            try { _onOpenApp(); }
            catch (Exception ex) { AppLog.Write($"OpenApp error: {ex.Message}"); }
            finally { Interlocked.Exchange(ref _openingApp, 0); }
        });
    }
}
