using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace PulseBar;

public sealed class VisualizerCanvas : FrameworkElement
{
    private readonly VisualCollection _visuals;
    private readonly DrawingVisual _drawingVisual = new();
    private readonly DispatcherTimer _timer;
    private readonly float[] _bars = new float[64];
    private readonly float[] _prevBars = new float[64];
    private readonly float[] _peaks = new float[64];

    private MediaAudioEngine? _engine;
    private VisualizerPreset _preset = new();
    private PerformanceConfig _perf = new();
    private Color _albumPrimary = Color.FromRgb(59, 130, 246);
    private Color _albumSecondary = Color.FromRgb(56, 189, 248);
    private Color _targetPrimary = Color.FromRgb(59, 130, 246);
    private Color _targetSecondary = Color.FromRgb(56, 189, 248);
    private SolidColorBrush _solidBrush;
    private SolidColorBrush _peakBrush;
    private LinearGradientBrush _gradientBrush;
    private Pen _waveformPen;
    private bool _isPlaying;
    private bool _isLightTheme;
    private bool _batteryThrottle;
    private bool _externalSleep;
    private bool _isHostHidden;
    private int _effectiveFps = 30;
    private bool _isSilenceThrottled;
    private readonly Stopwatch _frameWatch = Stopwatch.StartNew();
    private double _lastFrameSec;
    private readonly double[] _peakHoldSec = new double[64];

    public event Action<float>? BassEnergySampled;

    public VisualizerCanvas()
    {
        _visuals = new VisualCollection(this) { _drawingVisual };
        _solidBrush = FrozenSolid(_albumPrimary);
        _peakBrush = FrozenSolid(Colors.White);
        _gradientBrush = FrozenGradient(_albumPrimary, _albumSecondary);
        _waveformPen = FrozenPen(_gradientBrush, 2.0);

        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += OnTick;
    }

    protected override int VisualChildrenCount => _visuals.Count;
    protected override Visual GetVisualChild(int index) => _visuals[index];

    public void Configure(MediaAudioEngine engine, VisualizerPreset preset, PerformanceConfig perf, bool isLightTheme)
    {
        _engine = engine;
        _preset = preset;
        _perf = perf;
        _isLightTheme = isLightTheme;
        ApplyPowerTimer();
        RebuildBrushes();
        Array.Clear(_prevBars);
        if (_externalSleep || _isHostHidden || (!_isPlaying && _perf.SleepOnPause))
        {
            _timer.Stop();
            DrawDormant();
        }
        else if (!_timer.IsEnabled)
        {
            _lastFrameSec = _frameWatch.Elapsed.TotalSeconds;
            _timer.Start();
        }
    }

    public void SetHostVisible(bool visible)
    {
        bool hidden = !visible;
        if (_isHostHidden == hidden) return;
        _isHostHidden = hidden;
        if (_isHostHidden)
        {
            _timer.Stop();
        }
        else if (!_externalSleep && (_isPlaying || !_perf.SleepOnPause) && !_timer.IsEnabled)
        {
            _isSilenceThrottled = false;
            ApplyPowerTimer();
            _timer.Start();
        }
    }

    public void UpdatePowerState(bool batteryThrottle, bool externalSleep)
    {
        _batteryThrottle = batteryThrottle;
        _externalSleep = externalSleep;
        ApplyPowerTimer();

        if (_externalSleep)
        {
            _timer.Stop();
            Array.Clear(_bars);
            Array.Clear(_prevBars);
            Array.Clear(_peaks);
            Array.Clear(_peakHoldSec);
            DrawDormant();
        }
        else if (!_isHostHidden && (_isPlaying || !_perf.SleepOnPause) && !_timer.IsEnabled)
        {
            _lastFrameSec = _frameWatch.Elapsed.TotalSeconds;
            _timer.Start();
        }
    }

    private void ApplyPowerTimer()
    {
        _effectiveFps = Math.Clamp(_batteryThrottle ? Math.Min(15, _perf.TargetFps) : _perf.TargetFps, 10, 60);
        _timer.Interval = TimeSpan.FromMilliseconds(1000.0 / _effectiveFps);
    }

    public void SetPlaybackState(bool isPlaying, Color primary, Color secondary)
    {
        _isPlaying = isPlaying;
        _targetPrimary = primary;
        _targetSecondary = secondary;

        if (_externalSleep || (!_isPlaying && _perf.SleepOnPause))
        {
            _albumPrimary = primary;
            _albumSecondary = secondary;
            RebuildBrushes();
            _timer.Stop();
            Array.Clear(_bars);
            Array.Clear(_prevBars);
            Array.Clear(_peaks);
            Array.Clear(_peakHoldSec);
            DrawDormant();
        }
        else if (!_isHostHidden && !_timer.IsEnabled)
        {
            RebuildBrushes();
            Array.Clear(_prevBars);
            _lastFrameSec = _frameWatch.Elapsed.TotalSeconds;
            _timer.Start();
        }
    }

    private void RebuildBrushes()
    {
        switch (_preset.ColorMode)
        {
            case "monochrome":
                var m1 = _isLightTheme ? Color.FromRgb(30, 41, 59) : Color.FromRgb(241, 245, 249);
                var m2 = _isLightTheme ? Color.FromRgb(100, 116, 139) : Color.FromRgb(148, 163, 184);
                _solidBrush = FrozenSolid(m1);
                _gradientBrush = FrozenGradient(m1, m2);
                _peakBrush = FrozenSolid(_isLightTheme ? Color.FromRgb(15, 23, 42) : Color.FromRgb(248, 250, 252));
                break;
            case "custom":
                var c1 = ParseHex(_preset.CustomPrimary, Color.FromRgb(59, 130, 246));
                var c2 = ParseHex(_preset.CustomSecondary, Color.FromRgb(56, 189, 248));
                _solidBrush = FrozenSolid(c1);
                _gradientBrush = FrozenGradient(c1, c2);
                _peakBrush = FrozenSolid(LerpColor(c2, _isLightTheme ? Color.FromRgb(15, 23, 42) : Colors.White, 0.45));
                break;
            default:
                _solidBrush = FrozenSolid(_albumPrimary);
                _gradientBrush = FrozenGradient(_albumPrimary, _albumSecondary);
                _peakBrush = FrozenSolid(LerpColor(_albumSecondary, _isLightTheme ? Color.FromRgb(15, 23, 42) : Colors.White, 0.48));
                break;
        }
        Brush penBrush = _preset.ColorMode == "album-solid" ? _solidBrush : _gradientBrush;
        _waveformPen = FrozenPen(penBrush, Math.Max(1.5, Math.Min(3.5, _preset.BarWidth)));
    }

    private static bool ColorsClose(Color a, Color b) =>
        Math.Abs(a.R - b.R) <= 2 && Math.Abs(a.G - b.G) <= 2 && Math.Abs(a.B - b.B) <= 2;

    private void OnTick(object? sender, EventArgs e)
    {
        if (_engine is null || _externalSleep || _isHostHidden) return;
        if (_perf.SleepOnSilence && _engine.IsSilent)
        {
            if (!_isSilenceThrottled)
            {
                _isSilenceThrottled = true;
                _timer.Interval = TimeSpan.FromMilliseconds(500);
                Array.Clear(_peaks);
                Array.Clear(_peakHoldSec);
                DrawDormant();
            }
            return;
        }
        if (_isSilenceThrottled)
        {
            _isSilenceThrottled = false;
            _lastFrameSec = _frameWatch.Elapsed.TotalSeconds;
            ApplyPowerTimer();
        }

        double nowSec = _frameWatch.Elapsed.TotalSeconds;
        double dt = Math.Clamp(nowSec - _lastFrameSec, 0.008, 0.12);
        _lastFrameSec = nowSec;

        bool colorsChanged = false;
        bool usesAlbumColor = _preset.ColorMode != "monochrome" && _preset.ColorMode != "custom";
        if (usesAlbumColor && (_albumPrimary != _targetPrimary || _albumSecondary != _targetSecondary))
        {
            double step = Math.Clamp(1.0 - Math.Exp(-7.5 * dt), 0.08, 0.55);
            _albumPrimary = ColorsClose(_albumPrimary, _targetPrimary) ? _targetPrimary : LerpColor(_albumPrimary, _targetPrimary, step);
            _albumSecondary = ColorsClose(_albumSecondary, _targetSecondary) ? _targetSecondary : LerpColor(_albumSecondary, _targetSecondary, step);
            RebuildBrushes();
            colorsChanged = true;
        }

        int count = Math.Clamp(_preset.BarCount, 4, _bars.Length);
        _engine.CopySpectrum(_bars, count, _preset.Sensitivity, _preset.Smoothing, dt);
        BassEnergySampled?.Invoke(_engine.LatestBassEnergy);

        // Skip redundant DrawingVisual uploads when bars and palette are visually unchanged (reduces DWM layered redraws)
        if (!colorsChanged && !_isSilenceThrottled)
        {
            float maxDelta = 0f;
            for (int i = 0; i < count; i++)
            {
                float d = Math.Abs(_bars[i] - _prevBars[i]);
                if (d > maxDelta) maxDelta = d;
            }
            if (maxDelta < 0.008f)
                return;
        }
        Array.Copy(_bars, _prevBars, count);

        using DrawingContext dc = _drawingVisual.RenderOpen();
        double w = ActualWidth > 0 ? ActualWidth : 68;
        double h = ActualHeight > 0 ? ActualHeight : 20;
        Brush brush = _preset.ColorMode == "album-solid" ? _solidBrush : _gradientBrush;

        if (_preset.Mode == "waveform")
        {
            Point prevPt = default;
            for (int i = 0; i < count; i++)
            {
                double x = (double)i / Math.Max(1, count - 1) * (w - 4) + 2;
                double amp = Math.Clamp(_bars[i], 0.05f, 1f) * (h * 0.44);
                double y = h * 0.5 + (i % 2 == 0 ? -amp : amp);
                var pt = new Point(x, y);
                if (i > 0) dc.DrawLine(_waveformPen, prevPt, pt);
                prevPt = pt;
            }
            return;
        }

        if (_preset.Mode == "pulse")
        {
            double avg = 0;
            for (int i = 0; i < count; i++) avg += _bars[i];
            avg = Math.Clamp(avg / count, 0.05, 1.0);
            double stripW = Math.Max(10, (w - 6) * (0.25 + avg * 0.75));
            double stripH = Math.Max(3, Math.Min(h - 4, 4 + avg * (h - 8)));
            dc.DrawRoundedRectangle(brush, null, new Rect((w - stripW) * 0.5, (h - stripH) * 0.5, stripW, stripH), stripH * 0.5, stripH * 0.5);
            return;
        }

        double totalW = count * _preset.BarWidth + (count - 1) * _preset.BarGap;
        double scale = totalW > w ? w / totalW : 1.0;
        double bw = Math.Max(1.5, _preset.BarWidth * scale);
        double gap = _preset.BarGap * scale;
        double startX = Math.Max(0, (w - (count * bw + (count - 1) * gap)) * 0.5);
        bool drawPeaks = _preset.PeakHold;

        for (int i = 0; i < count; i++)
        {
            float level = Math.Clamp(_bars[i], 0.08f, 1f);
            double barH = Math.Max(2.5, level * (h - 2));
            double x = startX + i * (bw + gap);
            double y = _preset.Mode == "mirror-bars" ? (h - barH) * 0.5 : h - barH - 1;
            dc.DrawRoundedRectangle(brush, null, new Rect(x, y, bw, barH), _preset.CornerRadius, _preset.CornerRadius);

            if (drawPeaks)
            {
                if (level >= _peaks[i])
                {
                    _peaks[i] = level;
                    _peakHoldSec[i] = 0.30;
                }
                else if (_peakHoldSec[i] > 0)
                {
                    _peakHoldSec[i] -= dt;
                }
                else
                {
                    _peaks[i] = Math.Max(level, _peaks[i] - (float)(0.95 * dt));
                }

                if (_peaks[i] > 0.10f)
                {
                    double peakH = Math.Max(2.5, _peaks[i] * (h - 2));
                    if (_preset.Mode == "mirror-bars")
                    {
                        double halfP = peakH * 0.5;
                        double midY = h * 0.5;
                        double topY = Math.Max(0, midY - halfP - 2.0);
                        double botY = Math.Min(h - 1.5, midY + halfP + 0.5);
                        dc.DrawRoundedRectangle(_peakBrush, null, new Rect(x, topY, bw, 1.5), 0.75, 0.75);
                        dc.DrawRoundedRectangle(_peakBrush, null, new Rect(x, botY, bw, 1.5), 0.75, 0.75);
                    }
                    else
                    {
                        double capY = Math.Max(0, h - peakH - 2.5);
                        dc.DrawRoundedRectangle(_peakBrush, null, new Rect(x, capY, bw, 1.5), 0.75, 0.75);
                    }
                }
            }
        }
    }

    private void DrawDormant()
    {
        Array.Clear(_prevBars);
        BassEnergySampled?.Invoke(0f);
        using DrawingContext dc = _drawingVisual.RenderOpen();
        // Keep completely transparent when paused or silent (no flat idle line)
    }

    public static Color ParseHex(string? hex, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) && ColorConverter.ConvertFromString(hex) is Color c)
                return c;
        }
        catch { }
        return fallback;
    }

    private static Color LerpColor(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    private static SolidColorBrush FrozenSolid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static LinearGradientBrush FrozenGradient(Color c1, Color c2) { var g = new LinearGradientBrush(c1, c2, 90); g.Freeze(); return g; }
    private static Pen FrozenPen(Brush b, double thickness) { var p = new Pen(b, thickness); p.Freeze(); return p; }
}
