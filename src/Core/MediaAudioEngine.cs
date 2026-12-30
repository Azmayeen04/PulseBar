using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Dsp;
using NAudio.Wave;
using Windows.Media;
using Windows.Media.Control;

namespace PulseBar;

public sealed class MediaAudioEngine : IDisposable
{
    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    private const int FftSize = 2048;
    private readonly Complex[] _fftBuffer = new Complex[FftSize];
    private readonly float[] _magnitudes = new float[FftSize / 2];
    private readonly object _sync = new();
    private readonly object _captureLock = new();
    private readonly SemaphoreSlim _smtcGate = new(1, 1);
    private readonly List<GlobalSystemMediaTransportControlsSession> _watchedSessions = new();

    private GlobalSystemMediaTransportControlsSessionManager? _smtcManager;
    private volatile GlobalSystemMediaTransportControlsSession? _activeSession;
    private WasapiLoopbackCapture? _capture;
    private MMDeviceEnumerator? _deviceEnumerator;
    private AudioEndpointCallback? _endpointCallback;
    private WidgetSettings _settings = new();
    private string? _pinnedAppId;
    private volatile bool _pinnedWasPlaying;
    private int _sampleIndex;
    private int _sampleRate = 48000;
    private int _capChannels = 2;
    private int _capBitsPerSample = 32;
    private WaveFormatEncoding _capEncoding = WaveFormatEncoding.IeeeFloat;
    private bool _capIsFloat = true;
    private static readonly Guid KsSubtypeIeeeFloat = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly float[] _hannWindow = BuildHannWindow(FftSize);
    private int _cachedSpecBarCount;
    private int _cachedSpecSampleRate;
    private int[]? _cachedBinStart;
    private int[]? _cachedBinEnd;
    private long _lastAudibleTicks = Environment.TickCount64;
    private long _lastAudioPacketTicks = Environment.TickCount64;
    private long _pausedSinceTicks;
    private long _lastSessionPollTicks;
    private volatile bool _isCaptureSleeping;
    private volatile bool _intentionalStop;
    private volatile bool _disposed;
    private volatile bool _isAnyPlaying;

    private sealed record CachedArtEntry(string Key, ulong Hash, byte[] Bytes, Color Primary, Color Secondary);
    private readonly List<CachedArtEntry> _artLru = new(2);

    private const int MaxThumbnailBytes = 1_572_864;
    private string? _lastTrackKey;
    private long _cachedThumbHash;
    private volatile byte[]? _cachedThumbBytes;
    private Color _cachedPrimary = Color.FromRgb(59, 130, 246);
    private Color _cachedSecondary = Color.FromRgb(56, 189, 248);
    private CancellationTokenSource? _artRetryCts;
    private CancellationTokenSource? _captureRecoveryCts;
    private volatile bool _thumbnailDirty = true;
    private int _thumbRetryCount;
    private int _refreshQueued;
    private int _deviceRefreshRunning;
    private int _deviceRefreshQueued;
    private int _deviceVerifySeq;
    private string? _pendingDeviceId;
    private volatile bool _isExternallySleeping;
    private volatile float _latestBassEnergy;
    private volatile string _cachedOutputDevice = "Default Audio";
    private long _lastDeviceCheckTicks;
    private volatile List<SessionSummary> _lastSummaries = new();
    private sealed record CachedSessionMeta(string Title, string Artist, string Album, string MediaType);
    private readonly Dictionary<string, CachedSessionMeta> _lastPropsByAppId = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _propsCacheLock = new();

    private static async Task<T> AwaitWithTimeoutAsync<T>(Task<T> task, int timeoutMs, T fallback)
    {
        if (task.IsCompleted)
        {
            try { return await task.ConfigureAwait(false); }
            catch { return fallback; }
        }
        using var delayCts = new CancellationTokenSource();
        var delayTask = Task.Delay(timeoutMs, delayCts.Token);
        var winner = await Task.WhenAny(task, delayTask).ConfigureAwait(false);
        if (winner == task)
        {
            delayCts.Cancel();
            try { return await task.ConfigureAwait(false); }
            catch { return fallback; }
        }
        _ = task.ContinueWith(static t => { _ = t.Exception; }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return fallback;
    }

    private static async Task<int> ReadStreamWithTimeoutAsync(Stream stream, byte[] buffer, int timeoutMs, CancellationToken totalCt)
    {
        try
        {
            var readTask = stream.ReadAsync(buffer, 0, buffer.Length, totalCt);
            using var stepCts = CancellationTokenSource.CreateLinkedTokenSource(totalCt);
            var delayTask = Task.Delay(timeoutMs, stepCts.Token);
            var winner = await Task.WhenAny(readTask, delayTask).ConfigureAwait(false);
            if (winner == readTask)
            {
                stepCts.Cancel();
                return await readTask.ConfigureAwait(false);
            }
            _ = readTask.ContinueWith(static t => { _ = t.Exception; }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return -1;
        }
        catch
        {
            return -1;
        }
    }

    private static float[] BuildHannWindow(int size)
    {
        var w = new float[size];
        for (int i = 0; i < size; i++)
            w[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (size - 1)));
        return w;
    }

    public event Action<MediaTrackInfo?>? ActiveTrackChanged;
    public event Action<string>? OutputDeviceChanged;
    public int ActiveSessionCount => _lastSummaries.Count;
    public bool IsSilent => Environment.TickCount64 - Interlocked.Read(ref _lastAudibleTicks) > 1500;
    public float LatestBassEnergy => _latestBassEnergy;

    private sealed class AudioEndpointCallback : IMMNotificationClient
    {
        private readonly MediaAudioEngine _owner;
        public AudioEndpointCallback(MediaAudioEngine owner) => _owner = owner;
        public void OnDeviceStateChanged(string deviceId, DeviceState newState)
        {
            if (newState == DeviceState.Active || newState == DeviceState.Unplugged || newState == DeviceState.Disabled)
                _owner.OnAudioEndpointChanged(newState == DeviceState.Active ? deviceId : null);
        }
        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) => _owner.OnAudioEndpointChanged(null);
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && (role == Role.Multimedia || role == Role.Console))
                _owner.OnAudioEndpointChanged(defaultDeviceId);
        }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }

    public async Task InitializeAsync(WidgetSettings settings)
    {
        _settings = settings;

        try
        {
            _smtcManager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _smtcManager.CurrentSessionChanged += OnManagerCurrentSessionChanged;
            _smtcManager.SessionsChanged += OnManagerSessionsChanged;
            await RefreshAllSessionsAsync();
        }
        catch (Exception ex)
        {
            AppLog.WriteError("SMTC init warning", ex.Message);
            ActiveTrackChanged?.Invoke(null);
        }

        try
        {
            _deviceEnumerator = new MMDeviceEnumerator();
            _endpointCallback = new AudioEndpointCallback(this);
            _deviceEnumerator.RegisterEndpointNotificationCallback(_endpointCallback);
            RefreshOutputDeviceName(null, scheduleVerify: false);
        }
        catch (Exception ex)
        {
            AppLog.WriteError("MMDeviceEnumerator callback warning", ex.Message);
        }

        RecreateLoopbackCapture("Initialize");
    }

    private void OnAudioEndpointChanged(string? preferredDeviceId = null)
    {
        RefreshOutputDeviceName(preferredDeviceId, scheduleVerify: true);
        _ = RefreshAllSessionsAsync();
        ScheduleCaptureRecovery("EndpointChanged", 350);
    }

    private void OnCaptureStopped(object? sender, StoppedEventArgs e)
    {
        bool intentional = _intentionalStop;
        _intentionalStop = false;
        if (_disposed || intentional || _isCaptureSleeping || _isExternallySleeping)
            return;

        if (e.Exception is not null)
            AppLog.WriteError("WASAPI capture stopped unexpectedly", e.Exception.Message);
        ScheduleCaptureRecovery("RecordingStopped", 450);
    }

    private void ScheduleCaptureRecovery(string reason, int delayMs)
    {
        if (_disposed) return;
        var cts = new CancellationTokenSource();
        var prev = Interlocked.Exchange(ref _captureRecoveryCts, cts);
        try { prev?.Cancel(); } catch { }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs, cts.Token);
                if (!cts.IsCancellationRequested && !_disposed)
                    RecreateLoopbackCapture(reason);
            }
            catch { }
            finally
            {
                Interlocked.CompareExchange(ref _captureRecoveryCts, null, cts);
                try { cts.Dispose(); } catch { }
            }
        });
    }

    private void RecreateLoopbackCapture(string reason)
    {
        lock (_captureLock)
        {
            if (_capture is not null)
            {
                _intentionalStop = true;
                _capture.DataAvailable -= OnAudioData;
                _capture.RecordingStopped -= OnCaptureStopped;
                try { _capture.StopRecording(); } catch { }
                try { _capture.Dispose(); } catch { }
                _capture = null;
                _intentionalStop = false;
            }

            _isCaptureSleeping = true;
            if (_disposed || _isExternallySleeping) return;

            try
            {
                _capture = new WasapiLoopbackCapture();
                var fmt = _capture.WaveFormat;
                _sampleRate = Math.Max(8000, fmt.SampleRate);
                Volatile.Write(ref _capChannels, Math.Max(1, fmt.Channels));
                Volatile.Write(ref _capBitsPerSample, Math.Max(8, fmt.BitsPerSample));
                _capEncoding = fmt.Encoding;
                _capIsFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat ||
                    (fmt is WaveFormatExtensible ext && ext.SubFormat == KsSubtypeIeeeFloat);
                _capture.DataAvailable += OnAudioData;
                _capture.RecordingStopped += OnCaptureStopped;

                if (_isAnyPlaying || !_settings.Performance.SleepOnPause)
                {
                    _capture.StartRecording();
                    _isCaptureSleeping = false;
                    Interlocked.Exchange(ref _lastAudibleTicks, Environment.TickCount64);
                }
                AppLog.Write($"WASAPI loopback active ({reason}, {_sampleRate}Hz)");
            }
            catch (Exception ex)
            {
                AppLog.WriteError($"WASAPI loopback unavailable ({reason})", ex.Message);
                _capture = null;
                _isCaptureSleeping = true;
            }
        }
    }

    public void HandlePowerResume()
    {
        _isExternallySleeping = false;
        RefreshOutputDeviceName(null, scheduleVerify: true);
        _thumbnailDirty = true;
        ScheduleCaptureRecovery("PowerResume", 500);
        _ = RefreshAllSessionsAsync();
    }

    public void SetExternalSleep(bool sleep)
    {
        _isExternallySleeping = sleep;
        if (sleep)
        {
            SetCaptureSleeping(true);
        }
        else if (_isAnyPlaying || !_settings.Performance.SleepOnPause)
        {
            SetCaptureSleeping(false);
        }
    }

    private long _lastSessionsEnumTicks;
    private int _driftCheckRunning;

    public void CheckIdleSuspend()
    {
        long nowTicks = Environment.TickCount64;
        if (_smtcManager is not null &&
            nowTicks - Interlocked.Read(ref _lastSessionPollTicks) >= 2500 &&
            Interlocked.CompareExchange(ref _driftCheckRunning, 1, 0) == 0)
        {
            Interlocked.Exchange(ref _lastSessionPollTicks, nowTicks);
            _ = Task.Run(() =>
            {
                try { CheckPlaybackPriorityDrift(nowTicks); }
                finally { Interlocked.Exchange(ref _driftCheckRunning, 0); }
            });
        }

        if (_isExternallySleeping)
        {
            SetCaptureSleeping(true);
            return;
        }

        if (!_settings.Performance.SleepOnPause)
        {
            SetCaptureSleeping(false);
            return;
        }

        if (_isAnyPlaying)
        {
            SetCaptureSleeping(false);
            return;
        }

        long pausedSince = Interlocked.Read(ref _pausedSinceTicks);
        if (pausedSince > 0 && nowTicks - pausedSince > 2200)
        {
            SetCaptureSleeping(true);
        }
    }

    private void CheckPlaybackPriorityDrift(long nowTicks)
    {
        if (_smtcManager is null || !_smtcGate.Wait(0)) return;
        bool triggerRefresh = false;
        try
        {
            bool rescanCount = nowTicks - Interlocked.Read(ref _lastSessionsEnumTicks) >= 5000;
            IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions = _watchedSessions;
            if (rescanCount)
            {
                Interlocked.Exchange(ref _lastSessionsEnumTicks, nowTicks);
                sessions = _smtcManager.GetSessions();
                if (sessions.Count != _watchedSessions.Count)
                {
                    triggerRefresh = true;
                    return;
                }
            }

            bool activeIsPlaying = false;
            bool activeIsSpotify = false;
            int activeRank = int.MaxValue;
            bool anyAllowedPlaying = false;
            bool playingSpotifyFound = false;
            int bestPlayingRank = int.MaxValue;
            string? activeId = _activeSession?.SourceAppUserModelId;

            foreach (var s in sessions)
            {
                var pb = s.GetPlaybackInfo();
                if (pb is null || pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed)
                    continue;

                string appId = s.SourceAppUserModelId ?? "";
                string defaultFriendly = FormatFriendlyAppName(appId);
                var rule = FindRule(appId, defaultFriendly);
                if (string.Equals(rule?.Behavior, "block", StringComparison.OrdinalIgnoreCase))
                    continue;

                string friendlyName = FormatFriendlyAppName(appId, rule);
                bool isMusic = EvaluateIsMusic(appId, friendlyName, rule, pb);

                if (string.Equals(_settings.FilterMode, "music-only", StringComparison.OrdinalIgnoreCase) && !isMusic)
                    continue;

                bool playing = pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                bool isSpotify = IsSpotifyApp(appId, friendlyName);
                int rank = GetAppPriorityRank(appId, friendlyName);

                if (activeId is not null && string.Equals(appId, activeId, StringComparison.OrdinalIgnoreCase))
                {
                    activeIsPlaying |= playing;
                    activeIsSpotify |= isSpotify;
                    if (rank < activeRank) activeRank = rank;
                }
                if (playing)
                {
                    anyAllowedPlaying = true;
                    if (isSpotify) playingSpotifyFound = true;
                    if (rank < bestPlayingRank) bestPlayingRank = rank;
                }
            }

            bool pinnedStillActive = _pinnedAppId is not null && sessions.Any(s =>
                string.Equals(s.SourceAppUserModelId, _pinnedAppId, StringComparison.OrdinalIgnoreCase));
            bool pinnedYielded = pinnedStillActive && _pinnedWasPlaying && !activeIsPlaying && anyAllowedPlaying;
            bool higherPriorityPlaying = !pinnedStillActive && anyAllowedPlaying &&
                (bestPlayingRank < activeRank || (bestPlayingRank == int.MaxValue && activeRank == int.MaxValue && playingSpotifyFound && !activeIsSpotify));

            triggerRefresh =
                (activeId is not null && activeIsPlaying != _isAnyPlaying) ||
                (!pinnedStillActive && !activeIsPlaying && anyAllowedPlaying) ||
                pinnedYielded ||
                higherPriorityPlaying;
        }
        catch (Exception ex) { AppLog.Write($"CheckPlaybackPriorityDrift skipped: {ex.Message}"); }
        finally
        {
            try { _smtcGate.Release(); } catch (ObjectDisposedException) { }
        }

        if (triggerRefresh || Interlocked.CompareExchange(ref _refreshQueued, 0, 1) == 1)
        {
            _thumbnailDirty = true;
            _ = RefreshAllSessionsAsync();
        }
    }

    private void SetCaptureSleeping(bool sleep)
    {
        if (sleep == _isCaptureSleeping) return;
        lock (_captureLock)
        {
            if (_disposed || sleep == _isCaptureSleeping) return;
            if (_capture is null)
            {
                if (!sleep && !_isExternallySleeping)
                {
                    ScheduleCaptureRecovery("WakeFromNull", 10);
                }
                return;
            }
            try
            {
                if (sleep)
                {
                    _intentionalStop = true;
                    _capture.StopRecording();
                    _isCaptureSleeping = true;
                }
                else
                {
                    _intentionalStop = false;
                    _capture.StartRecording();
                    _isCaptureSleeping = false;
                    Interlocked.Exchange(ref _lastAudibleTicks, Environment.TickCount64);
                }
            }
            catch (Exception ex)
            {
                _intentionalStop = false;
                AppLog.WriteError("WASAPI capture state transition warning", ex.Message);
                if (!sleep)
                    ScheduleCaptureRecovery("StartFailed", 250);
            }
        }
    }

    public void UpdateSettings(WidgetSettings settings)
    {
        _settings = settings;
        _thumbnailDirty = true;
        _ = RefreshAllSessionsAsync();
    }

    public void SelectManualSession(string appId)
    {
        _pinnedAppId = appId;
        var match = _lastSummaries.FirstOrDefault(s => string.Equals(s.AppId, appId, StringComparison.OrdinalIgnoreCase));
        _pinnedWasPlaying = match?.IsPlaying ?? false;
        _thumbnailDirty = true;
        _ = RefreshAllSessionsAsync();
    }

    public void CycleNextSession()
    {
        var list = _lastSummaries;
        if (list.Count <= 1) return;

        string? curId = _pinnedAppId ?? _activeSession?.SourceAppUserModelId;
        int idx = list.FindIndex(s => string.Equals(s.AppId, curId, StringComparison.OrdinalIgnoreCase));
        int nextIdx = (idx + 1) % list.Count;
        SelectManualSession(list[nextIdx].AppId);
    }

    public (double PosSec, double DurSec, bool IsPlaying) GetLiveTimeline()
    {
        var session = ResolveLiveSession();
        if (session is null) return (0, 0, false);
        try
        {
            var pb = session.GetPlaybackInfo();
            bool playing = pb?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var tl = session.GetTimelineProperties();
            if (tl is null) return (0, 0, playing);

            double startSec = Math.Max(0, tl.StartTime.TotalSeconds);
            double endSec = Math.Max(startSec, tl.EndTime.TotalSeconds);
            double durSec = Math.Max(0, endSec - startSec);
            double rawPos = Math.Max(0, tl.Position.TotalSeconds - startSec);

            if (playing && tl.LastUpdatedTime != default && tl.LastUpdatedTime.Year > 2000)
            {
                double elapsed = Math.Max(0, (DateTimeOffset.UtcNow - tl.LastUpdatedTime).TotalSeconds);
                if (elapsed < 14400)
                    rawPos += elapsed;
            }

            double posSec = durSec > 0 ? Math.Clamp(rawPos, 0, durSec) : Math.Max(0, rawPos);
            return (posSec, durSec, playing);
        }
        catch
        {
            return (0, 0, false);
        }
    }

    private GlobalSystemMediaTransportControlsSession? ResolveLiveSession()
    {
        if (_activeSession is null) return null;
        string? targetId = _activeSession.SourceAppUserModelId;
        if (_smtcManager is not null && !string.IsNullOrEmpty(targetId))
        {
            try
            {
                var match = _smtcManager.GetSessions()
                    .FirstOrDefault(s => string.Equals(s.SourceAppUserModelId, targetId, StringComparison.OrdinalIgnoreCase));
                if (match is not null) return match;
            }
            catch { }
        }
        return _activeSession;
    }

    public (bool Available, float Volume, bool Muted) GetActiveAppVolume() =>
        AccessActiveAppAudio(null, null);

    public (bool Available, float Volume, bool Muted) SetActiveAppVolume(float? volume, bool? muted) =>
        AccessActiveAppAudio(volume, muted);

    public (bool Available, float Volume, bool Muted) AdjustActiveAppVolume(float delta)
    {
        var cur = AccessActiveAppAudio(null, null);
        if (!cur.Available) return cur;
        float next = Math.Clamp(cur.Volume + delta, 0f, 1f);
        return AccessActiveAppAudio(next, cur.Muted && delta > 0 ? false : null);
    }

    private string? _lastAudioDeviceId;

    private (bool Available, float Volume, bool Muted) AccessActiveAppAudio(float? setVol, bool? setMute)
    {
        var session = ResolveLiveSession();
        if (session is null) return (false, 1f, false);
        string appId = session.SourceAppUserModelId ?? "";
        string friendly = FormatFriendlyAppName(appId, FindRule(appId, FormatFriendlyAppName(appId)));

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var checkedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pidNames = new Dictionary<uint, string>();
            string? fallbackDeviceId = null;
            float fallbackVol = 1f;
            bool fallbackMute = false;

            // Fast path: check default endpoints first (Multimedia, Console) and prefer an Active session.
            Role[] roles = [Role.Multimedia, Role.Console];
            foreach (var role in roles)
            {
                MMDevice? device = null;
                try
                {
                    device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, role);
                    if (device is null) continue;
                    string devId = device.ID;
                    if (!checkedIds.Add(devId)) continue;

                    var res = TryScanDeviceAudio(device, appId, friendly, setVol, setMute, pidNames, allowInactiveWrite: false);
                    if (res.ActiveMatched)
                    {
                        Volatile.Write(ref _lastAudioDeviceId, devId);
                        return (true, res.Vol, res.Mute);
                    }
                    if (fallbackDeviceId is null && res.InactiveMatched)
                    {
                        fallbackDeviceId = devId;
                        fallbackVol = res.Vol;
                        fallbackMute = res.Mute;
                    }
                }
                catch { }
                finally
                {
                    device?.Dispose();
                }
            }

            // Hint path: re-check the last non-default device that matched before enumerating everything.
            string? cachedId = Volatile.Read(ref _lastAudioDeviceId);
            if (!string.IsNullOrEmpty(cachedId) && checkedIds.Add(cachedId))
            {
                MMDevice? cachedDev = null;
                try
                {
                    cachedDev = enumerator.GetDevice(cachedId);
                    if (cachedDev is not null && cachedDev.State == DeviceState.Active)
                    {
                        var res = TryScanDeviceAudio(cachedDev, appId, friendly, setVol, setMute, pidNames, allowInactiveWrite: false);
                        if (res.ActiveMatched)
                            return (true, res.Vol, res.Mute);
                        if (fallbackDeviceId is null && res.InactiveMatched)
                        {
                            fallbackDeviceId = cachedId;
                            fallbackVol = res.Vol;
                            fallbackMute = res.Mute;
                        }
                    }
                }
                catch { }
                finally
                {
                    cachedDev?.Dispose();
                }
            }

            // Fallback: scan remaining active output devices (covers apps routed via Windows Volume mixer).
            try
            {
                var activeDevices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                try
                {
                    for (int i = 0; i < activeDevices.Count; i++)
                    {
                        var dev = activeDevices[i];
                        try
                        {
                            string devId = dev.ID;
                            if (!checkedIds.Add(devId)) continue;

                            var res = TryScanDeviceAudio(dev, appId, friendly, setVol, setMute, pidNames, allowInactiveWrite: false);
                            if (res.ActiveMatched)
                            {
                                Volatile.Write(ref _lastAudioDeviceId, devId);
                                return (true, res.Vol, res.Mute);
                            }
                            if (fallbackDeviceId is null && res.InactiveMatched)
                            {
                                fallbackDeviceId = devId;
                                fallbackVol = res.Vol;
                                fallbackMute = res.Mute;
                            }
                        }
                        catch { }
                    }
                }
                finally
                {
                    for (int i = 0; i < activeDevices.Count; i++)
                    {
                        try { activeDevices[i].Dispose(); } catch { }
                    }
                }
            }
            catch { }

            // No Active session found anywhere -> fall back to a non-expired Inactive (e.g. paused) session.
            if (fallbackDeviceId is not null)
            {
                if (!setVol.HasValue && !setMute.HasValue)
                {
                    Volatile.Write(ref _lastAudioDeviceId, fallbackDeviceId);
                    return (true, fallbackVol, fallbackMute);
                }

                MMDevice? fbDev = null;
                try
                {
                    fbDev = enumerator.GetDevice(fallbackDeviceId);
                    if (fbDev is not null && fbDev.State == DeviceState.Active)
                    {
                        var res = TryScanDeviceAudio(fbDev, appId, friendly, setVol, setMute, pidNames, allowInactiveWrite: true);
                        if (res.ActiveMatched || res.InactiveMatched)
                        {
                            Volatile.Write(ref _lastAudioDeviceId, fallbackDeviceId);
                            return (true, res.Vol, res.Mute);
                        }
                    }
                }
                catch { }
                finally
                {
                    fbDev?.Dispose();
                }
            }

            return (false, 1f, false);
        }
        catch
        {
            return (false, 1f, false);
        }
    }

    private static (bool ActiveMatched, bool InactiveMatched, float Vol, bool Mute) TryScanDeviceAudio(
        MMDevice device,
        string appId,
        string friendly,
        float? setVol,
        bool? setMute,
        Dictionary<uint, string> pidNames,
        bool allowInactiveWrite)
    {
        var sessionMgr = device.AudioSessionManager;
        var sessions = sessionMgr.Sessions;
        bool activeMatched = false;
        bool inactiveMatched = false;
        float outVol = 1f;
        bool outMute = false;

        try
        {
            for (int i = 0; i < sessions.Count; i++)
            {
                try
                {
                    using var audioCtrl = sessions[i];
                    var state = audioCtrl.State;
                    if (state == AudioSessionState.AudioSessionStateExpired)
                        continue;
                    if (!MatchesAudioSession(audioCtrl, appId, friendly, pidNames))
                        continue;

                    bool isActive = state == AudioSessionState.AudioSessionStateActive;
                    var simple = audioCtrl.SimpleAudioVolume;
                    if (isActive || allowInactiveWrite)
                    {
                        if (setVol.HasValue)
                            simple.Volume = Math.Clamp(setVol.Value, 0f, 1f);
                        if (setMute.HasValue)
                            simple.Mute = setMute.Value;
                    }

                    if (isActive && !activeMatched)
                    {
                        outVol = Math.Clamp(simple.Volume, 0f, 1f);
                        outMute = simple.Mute;
                        activeMatched = true;
                    }
                    else if (!activeMatched && !inactiveMatched)
                    {
                        outVol = Math.Clamp(simple.Volume, 0f, 1f);
                        outMute = simple.Mute;
                        inactiveMatched = true;
                    }
                }
                catch { }
            }
        }
        finally
        {
            (sessions as IDisposable)?.Dispose();
            (sessionMgr as IDisposable)?.Dispose();
        }

        return (activeMatched, inactiveMatched, outVol, outMute);
    }

    private static bool MatchesAudioSession(
        AudioSessionControl ctrl,
        string appId,
        string friendly,
        Dictionary<uint, string> pidNames)
    {
        string procName = "";
        uint pid = ctrl.GetProcessID;
        if (pid != 0)
        {
            if (!pidNames.TryGetValue(pid, out procName!))
            {
                try
                {
                    using var p = Process.GetProcessById((int)pid);
                    procName = p.ProcessName;
                }
                catch
                {
                    procName = "";
                }
                pidNames[pid] = procName;
            }
        }

        string? sessId = null;
        string? disp = null;
        try { sessId = ctrl.GetSessionInstanceIdentifier; } catch { }
        try { disp = ctrl.DisplayName; } catch { }

        string hay = $"{procName} {sessId} {disp}".ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(hay)) return false;

        string fLower = friendly.ToLowerInvariant();
        if (fLower.Contains("spotify") && hay.Contains("spotify")) return true;
        if (fLower.Contains("brave") && hay.Contains("brave")) return true;
        if (fLower.Contains("edge") && hay.Contains("msedge")) return true;
        if (fLower.Contains("chrome") && hay.Contains("chrome")) return true;
        if (fLower.Contains("firefox") && hay.Contains("firefox")) return true;
        if (IsKnownFirefoxAumid(appId) && hay.Contains("firefox")) return true;
        if (fLower.Contains("opera") && hay.Contains("opera")) return true;
        if (fLower.Contains("vivaldi") && hay.Contains("vivaldi")) return true;
        if (fLower.Contains("zen") && ContainsWholeToken(hay, "zen")) return true;
        if (fLower.Contains("floorp") && hay.Contains("floorp")) return true;
        if (fLower.Contains("waterfox") && hay.Contains("waterfox")) return true;
        if (fLower.Contains("librewolf") && hay.Contains("librewolf")) return true;
        if (fLower.Contains("apple") && (hay.Contains("applemusic") || hay.Contains("itunes"))) return true;
        if (fLower.Contains("tidal") && hay.Contains("tidal")) return true;
        if (fLower.Contains("youtube music") && (hay.Contains("youtubemusic") || hay.Contains("youtube music") || hay.Contains("ytmusic") || hay.Contains("pear"))) return true;
        if (fLower.Contains("deezer") && hay.Contains("deezer")) return true;
        if (fLower.Contains("soundcloud") && hay.Contains("soundcloud")) return true;
        if (fLower.Contains("qobuz") && hay.Contains("qobuz")) return true;
        if (fLower.Contains("amazon") && hay.Contains("amazon")) return true;
        if (fLower.Contains("foobar") && hay.Contains("foobar")) return true;
        if (fLower.Contains("musicbee") && hay.Contains("musicbee")) return true;
        if (fLower.Contains("aimp") && hay.Contains("aimp")) return true;
        if (fLower.Contains("winamp") && hay.Contains("winamp")) return true;
        if (fLower.Contains("cider") && hay.Contains("cider")) return true;
        if (fLower.Contains("plexamp") && hay.Contains("plexamp")) return true;
        if (fLower.Contains("dopamine") && hay.Contains("dopamine")) return true;
        if (fLower.Contains("mediamonkey") && hay.Contains("mediamonkey")) return true;
        if (fLower.Contains("potplayer") && hay.Contains("potplayer")) return true;
        if (fLower.Contains("mpv") && ContainsWholeToken(hay, "mpv")) return true;
        if (fLower.Contains("mpc") && hay.Contains("mpc-")) return true;
        if (fLower.Contains("vlc") && hay.Contains("vlc")) return true;
        if (fLower.Contains("discord") && hay.Contains("discord")) return true;
        if (fLower.Contains("media player") && hay.Contains("microsoft.media")) return true;

        string token = appId.Split('!')[0];
        if (token.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) token = token[..^4];
        int us = token.IndexOf('_');
        if (us > 0) token = token[..us];
        int dot = token.LastIndexOf('.');
        if (dot >= 0 && dot < token.Length - 1) token = token[(dot + 1)..];
        token = token.Trim().ToLowerInvariant();

        if (token.Length >= 4 && ContainsWholeToken(hay, token)) return true;
        return fLower.Length >= 4 && ContainsWholeToken(hay, fLower);
    }

    private static bool ContainsWholeToken(string haystack, string needle)
    {
        int idx = haystack.IndexOf(needle, StringComparison.Ordinal);
        while (idx >= 0)
        {
            bool startOk = idx == 0 || !char.IsLetterOrDigit(haystack[idx - 1]);
            int end = idx + needle.Length;
            bool endOk = end >= haystack.Length || !char.IsLetterOrDigit(haystack[end]);
            if (startOk && endOk) return true;
            idx = haystack.IndexOf(needle, idx + 1, StringComparison.Ordinal);
        }
        return false;
    }

    public async Task TogglePlayPauseAsync()
    {
        var session = ResolveLiveSession();
        if (session is null) return;
        try
        {
            bool ok = await session.TryTogglePlayPauseAsync();
            AppLog.Write($"TogglePlayPause({session.SourceAppUserModelId}) -> {ok}");
            ScheduleRefreshAfterDelay(150);
        }
        catch (Exception ex) { AppLog.Write($"TogglePlayPause error: {ex.Message}"); }
    }

    public async Task NextTrackAsync()
    {
        var session = ResolveLiveSession();
        if (session is null) return;
        try
        {
            bool ok = await session.TrySkipNextAsync();
            AppLog.Write($"SkipNext({session.SourceAppUserModelId}) -> {ok}");
            _thumbnailDirty = true;
            ScheduleRefreshAfterDelay(180);
        }
        catch (Exception ex) { AppLog.Write($"SkipNext error: {ex.Message}"); }
    }

    public async Task PreviousTrackAsync()
    {
        var session = ResolveLiveSession();
        if (session is null) return;
        try
        {
            bool ok = await session.TrySkipPreviousAsync();
            AppLog.Write($"SkipPrev({session.SourceAppUserModelId}) -> {ok}");
            _thumbnailDirty = true;
            ScheduleRefreshAfterDelay(180);
        }
        catch (Exception ex) { AppLog.Write($"SkipPrev error: {ex.Message}"); }
    }

    public async Task SeekAsync(double positionSec)
    {
        var session = ResolveLiveSession();
        if (session is null) return;
        try
        {
            long ticks = TimeSpan.FromSeconds(Math.Max(0, positionSec)).Ticks;
            bool ok = await session.TryChangePlaybackPositionAsync(ticks);
            AppLog.Write($"Seek({session.SourceAppUserModelId}, {positionSec:F1}s) -> {ok}");
            ScheduleRefreshAfterDelay(150);
        }
        catch (Exception ex) { AppLog.Write($"Seek error: {ex.Message}"); }
    }

    public void RequestOutputDeviceRefresh() => RefreshOutputDeviceName(null, scheduleVerify: false);

    private void RefreshOutputDeviceName(string? preferredDeviceId = null, bool scheduleVerify = false)
    {
        if (_disposed) return;

        if (!string.IsNullOrWhiteSpace(preferredDeviceId))
            Interlocked.Exchange(ref _pendingDeviceId, preferredDeviceId);

        if (Interlocked.CompareExchange(ref _deviceRefreshRunning, 1, 0) != 0)
        {
            Interlocked.Exchange(ref _deviceRefreshQueued, 1);
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                do
                {
                    Interlocked.Exchange(ref _deviceRefreshQueued, 0);
                    string? hintId = Interlocked.Exchange(ref _pendingDeviceId, null);
                    string? resolved = null;

                    try
                    {
                        using var localEnum = new MMDeviceEnumerator();
                        if (!string.IsNullOrWhiteSpace(hintId))
                        {
                            try
                            {
                                using var hinted = localEnum.GetDevice(hintId);
                                if (hinted.State == DeviceState.Active && hinted.DataFlow == DataFlow.Render && !string.IsNullOrWhiteSpace(hinted.FriendlyName))
                                    resolved = hinted.FriendlyName.Trim();
                            }
                            catch (Exception ex)
                            {
                                AppLog.Write($"Output device hint lookup failed: {ex.Message}");
                            }
                        }

                        if (string.IsNullOrWhiteSpace(resolved))
                        {
                            try
                            {
                                using var mm = localEnum.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                                if (!string.IsNullOrWhiteSpace(mm.FriendlyName))
                                    resolved = mm.FriendlyName.Trim();
                            }
                            catch (Exception ex)
                            {
                                AppLog.Write($"Multimedia endpoint lookup failed: {ex.Message}");
                            }
                        }

                        if (string.IsNullOrWhiteSpace(resolved))
                        {
                            try
                            {
                                using var console = localEnum.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
                                if (!string.IsNullOrWhiteSpace(console.FriendlyName))
                                    resolved = console.FriendlyName.Trim();
                            }
                            catch (Exception ex)
                            {
                                AppLog.Write($"Console endpoint lookup failed: {ex.Message}");
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(resolved))
                        {
                            string prev = _cachedOutputDevice;
                            _cachedOutputDevice = resolved;
                            Interlocked.Exchange(ref _lastDeviceCheckTicks, Environment.TickCount64);
                            if (!string.Equals(prev, resolved, StringComparison.Ordinal))
                            {
                                AppLog.Write($"Output device -> {resolved}");
                                OutputDeviceChanged?.Invoke(resolved);
                            }
                        }
                        else if (Interlocked.Read(ref _lastDeviceCheckTicks) == 0)
                        {
                            _cachedOutputDevice = "Default Audio";
                        }
                    }
                    catch (Exception ex)
                    {
                        AppLog.Write($"Output device refresh error: {ex.Message}");
                        if (Interlocked.Read(ref _lastDeviceCheckTicks) == 0)
                            _cachedOutputDevice = "Default Audio";
                    }
                }
                while (!_disposed && Interlocked.Exchange(ref _deviceRefreshQueued, 0) == 1);
            }
            finally
            {
                Interlocked.Exchange(ref _deviceRefreshRunning, 0);
                if (!_disposed && Interlocked.Exchange(ref _deviceRefreshQueued, 0) == 1)
                    RefreshOutputDeviceName(null, scheduleVerify: false);
            }
        });

        if (scheduleVerify)
        {
            int seq = Interlocked.Increment(ref _deviceVerifySeq);
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(450).ConfigureAwait(false);
                    if (!_disposed && seq == Volatile.Read(ref _deviceVerifySeq))
                        RefreshOutputDeviceName(null, scheduleVerify: false);
                }
                catch { }
            });
        }
    }

    public string GetDefaultOutputDeviceName()
    {
        if (Interlocked.Read(ref _lastDeviceCheckTicks) == 0)
            RefreshOutputDeviceName(null, scheduleVerify: false);
        return _cachedOutputDevice;
    }

    public void FocusOrLaunchActiveApp()
    {
        var session = ResolveLiveSession();
        if (session is null) return;

        string appId = session.SourceAppUserModelId ?? "";
        string friendly = FormatFriendlyAppName(appId, FindRule(appId, FormatFriendlyAppName(appId)));
        string appLower = appId.ToLowerInvariant();
        string fLower = friendly.ToLowerInvariant();

        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (fLower.Contains("spotify") || appLower.Contains("spotify")) candidates.Add("spotify");
        if (fLower.Contains("edge") || appLower.Contains("msedge")) candidates.Add("msedge");
        if (fLower.Contains("chrome") || appLower.Contains("chrome")) candidates.Add("chrome");
        if (fLower.Contains("brave") || appLower.Contains("brave")) candidates.Add("brave");
        if (fLower.Contains("firefox") || appLower.Contains("firefox")) candidates.Add("firefox");
        if (fLower.Contains("opera") || appLower.Contains("opera")) candidates.Add("opera");
        if (fLower.Contains("vivaldi") || appLower.Contains("vivaldi")) candidates.Add("vivaldi");
        if (fLower.Contains("zen") || appLower.Contains("zen.")) candidates.Add("zen");
        if (fLower.Contains("floorp") || appLower.Contains("floorp")) candidates.Add("floorp");
        if (fLower.Contains("waterfox") || appLower.Contains("waterfox")) candidates.Add("waterfox");
        if (fLower.Contains("librewolf") || appLower.Contains("librewolf")) candidates.Add("librewolf");
        if (fLower.Contains("arc") || appLower.Contains("thebrowser")) candidates.Add("Arc");
        if (fLower.Contains("apple") || appLower.Contains("applemusic"))
        {
            candidates.Add("applemusic");
            candidates.Add("itunes");
        }
        if (fLower.Contains("tidal") || appLower.Contains("tidal")) candidates.Add("tidal");
        if (fLower.Contains("youtube music") || appLower.Contains("youtubemusic") || appLower.Contains("ytmusic"))
        {
            candidates.Add("YouTube Music");
            candidates.Add("youtube-music");
            candidates.Add("ytmdesktop");
        }
        if (fLower.Contains("deezer") || appLower.Contains("deezer")) candidates.Add("Deezer");
        if (fLower.Contains("soundcloud") || appLower.Contains("soundcloud")) candidates.Add("SoundCloud");
        if (fLower.Contains("qobuz") || appLower.Contains("qobuz")) candidates.Add("Qobuz");
        if (fLower.Contains("amazon") || appLower.Contains("amazon music")) candidates.Add("Amazon Music");
        if (fLower.Contains("foobar") || appLower.Contains("foobar")) candidates.Add("foobar2000");
        if (fLower.Contains("musicbee") || appLower.Contains("musicbee")) candidates.Add("musicbee");
        if (fLower.Contains("aimp") || appLower.Contains("aimp")) candidates.Add("AIMP");
        if (fLower.Contains("winamp") || appLower.Contains("winamp")) candidates.Add("winamp");
        if (fLower.Contains("cider") || appLower.Contains("cider")) candidates.Add("Cider");
        if (fLower.Contains("plexamp") || appLower.Contains("plexamp")) candidates.Add("Plexamp");
        if (fLower.Contains("dopamine") || appLower.Contains("dopamine")) candidates.Add("Dopamine");
        if (fLower.Contains("mediamonkey") || appLower.Contains("mediamonkey")) candidates.Add("MediaMonkey");
        if (fLower.Contains("potplayer") || appLower.Contains("potplayer"))
        {
            candidates.Add("PotPlayerMini64");
            candidates.Add("PotPlayerMini");
            candidates.Add("PotPlayer64");
        }
        if (fLower.Contains("mpv") || appLower.Contains("mpv")) candidates.Add("mpv");
        if (fLower.Contains("mpc-hc") || appLower.Contains("mpc-hc")) candidates.Add("mpc-hc64");
        if (fLower.Contains("mpc-be") || appLower.Contains("mpc-be")) candidates.Add("mpc-be64");
        if (fLower.Contains("vlc") || appLower.Contains("vlc")) candidates.Add("vlc");
        if (fLower.Contains("discord") || appLower.Contains("discord")) candidates.Add("discord");
        if (fLower.Contains("media player") || appLower.Contains("zunemusic"))
        {
            candidates.Add("microsoft.media.player");
            candidates.Add("wmplayer");
        }

        string token = appId.Split('!')[0];
        if (token.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) token = token[..^4];
        int us = token.IndexOf('_');
        if (us > 0) token = token[..us];
        int dot = token.LastIndexOf('.');
        if (dot >= 0 && dot < token.Length - 1) token = token[(dot + 1)..];
        token = token.Trim();
        if (token.Length >= 4) candidates.Add(token);
        if (friendly.Trim().Length >= 4) candidates.Add(friendly.Trim());

        IntPtr targetHwnd = IntPtr.Zero;
        string? fallbackExePath = null;
        var matchedPids = new HashSet<uint>();

        var procs = Process.GetProcesses();
        try
        {
            foreach (var p in procs)
            {
                try
                {
                    string pname = p.ProcessName ?? "";
                    bool match = candidates.Any(c =>
                        pname.Equals(c, StringComparison.OrdinalIgnoreCase));
                    if (!match) continue;

                    matchedPids.Add((uint)p.Id);
                    if (targetHwnd == IntPtr.Zero && p.MainWindowHandle != IntPtr.Zero && IsWindowVisible(p.MainWindowHandle))
                        targetHwnd = p.MainWindowHandle;

                    if (fallbackExePath is null)
                    {
                        try { fallbackExePath = p.MainModule?.FileName; } catch { }
                    }
                }
                catch { }
                finally
                {
                    p.Dispose();
                }
            }
        }
        catch { }

        if (targetHwnd == IntPtr.Zero && matchedPids.Count > 0)
        {
            EnumWindows((h, _) =>
            {
                if (!IsWindowVisible(h)) return true;
                int ex = GetWindowLong(h, GWL_EXSTYLE);
                if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
                GetWindowThreadProcessId(h, out uint pid);
                if (matchedPids.Contains(pid))
                {
                    targetHwnd = h;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
        }

        if (targetHwnd != IntPtr.Zero)
        {
            try
            {
                ShowWindow(targetHwnd, IsIconic(targetHwnd) ? SW_RESTORE : SW_SHOW);
                SetForegroundWindow(targetHwnd);
                AppLog.Write($"Focused active media app: {friendly} (0x{targetHwnd.ToInt64():X})");
                return;
            }
            catch (Exception ex)
            {
                AppLog.Write($"Focus app window warning ({friendly}): {ex.Message}");
            }
        }

        try
        {
            if (appId.Contains('!') && Regex.IsMatch(appId, @"^[A-Za-z0-9._!+-]+$"))
            {
                var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                psi.ArgumentList.Add($"shell:AppsFolder\\{appId}");
                Process.Start(psi);
                AppLog.Write($"Launched Store/UWP media app: {appId}");
                return;
            }
            if (!string.IsNullOrWhiteSpace(fallbackExePath) &&
                !fallbackExePath.StartsWith(@"\\", StringComparison.Ordinal) &&
                Path.IsPathRooted(fallbackExePath) &&
                File.Exists(fallbackExePath))
            {
                Process.Start(new ProcessStartInfo(fallbackExePath) { UseShellExecute = false });
                AppLog.Write($"Raised media app via exe: {fallbackExePath}");
                return;
            }
            if (appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                !appId.StartsWith(@"\\", StringComparison.Ordinal) &&
                Path.IsPathRooted(appId) &&
                File.Exists(appId))
            {
                Process.Start(new ProcessStartInfo(appId) { UseShellExecute = false });
            }
        }
        catch (Exception ex)
        {
            AppLog.Write($"Launch media app warning ({friendly}): {ex.Message}");
        }
    }

    private void ScheduleRefreshAfterDelay(int delayMs)
    {
        var cts = new CancellationTokenSource();
        var prev = Interlocked.Exchange(ref _artRetryCts, cts);
        try { prev?.Cancel(); } catch { }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs, cts.Token);
                if (!cts.IsCancellationRequested && !_disposed)
                {
                    _thumbnailDirty = true;
                    await RefreshAllSessionsAsync();
                }
            }
            catch { }
            finally
            {
                Interlocked.CompareExchange(ref _artRetryCts, null, cts);
                try { cts.Dispose(); } catch { }
            }
        });
    }

    private async Task RefreshAllSessionsAsync()
    {
        if (_smtcManager is null) return;
        if (!_smtcGate.Wait(0))
        {
            Interlocked.Exchange(ref _refreshQueued, 1);
            return;
        }
        try
        {
        repeatRefresh:
            Interlocked.Exchange(ref _refreshQueued, 0);
            foreach (var old in _watchedSessions)
            {
                try { old.MediaPropertiesChanged -= OnSessionMediaChanged; } catch { }
                try { old.PlaybackInfoChanged -= OnSessionPlaybackChanged; } catch { }
            }
            _watchedSessions.Clear();

            IReadOnlyList<GlobalSystemMediaTransportControlsSession> allSessions;
            try { allSessions = _smtcManager.GetSessions(); }
            catch (Exception ex)
            {
                AppLog.Write($"GetSessions failed: {ex.Message}");
                allSessions = Array.Empty<GlobalSystemMediaTransportControlsSession>();
            }
            GlobalSystemMediaTransportControlsSession? currentWinSession = null;
            try { currentWinSession = _smtcManager.GetCurrentSession(); } catch { }
            string? currentWinAppId = currentWinSession?.SourceAppUserModelId;

            foreach (var s in allSessions)
            {
                try
                {
                    s.MediaPropertiesChanged += OnSessionMediaChanged;
                    s.PlaybackInfoChanged += OnSessionPlaybackChanged;
                    _watchedSessions.Add(s);
                }
                catch (Exception ex) { AppLog.Write($"Session subscribe failed: {ex.Message}"); }
            }

            if (_watchedSessions.Count == 0)
            {
                _activeSession = null;
                _lastTrackKey = null;
                _thumbRetryCount = 0;
                _lastSummaries = new();
                lock (_propsCacheLock) { _lastPropsByAppId.Clear(); }
                ActiveTrackChanged?.Invoke(null);
                if (Interlocked.CompareExchange(ref _refreshQueued, 0, 1) == 1)
                    goto repeatRefresh;
                return;
            }

            if (_pinnedAppId is not null && !_watchedSessions.Any(s => string.Equals(s.SourceAppUserModelId, _pinnedAppId, StringComparison.OrdinalIgnoreCase)))
            {
                _pinnedAppId = null;
                _pinnedWasPlaying = false;
            }

            if (_pinnedAppId is not null && _pinnedWasPlaying)
            {
                bool pinnedPlayingNow = false;
                bool otherPlayingNow = false;
                foreach (var ws in _watchedSessions)
                {
                    try
                    {
                        var wpb = ws.GetPlaybackInfo();
                        if (wpb is null || wpb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed)
                            continue;
                        string wAppId = ws.SourceAppUserModelId ?? "";
                        var wRule = FindRule(wAppId, FormatFriendlyAppName(wAppId));
                        if (string.Equals(wRule?.Behavior, "block", StringComparison.OrdinalIgnoreCase))
                            continue;
                        string wName = FormatFriendlyAppName(wAppId, wRule);
                        bool wMusic = EvaluateIsMusic(wAppId, wName, wRule, wpb);
                        if (string.Equals(_settings.FilterMode, "music-only", StringComparison.OrdinalIgnoreCase) && !wMusic)
                            continue;

                        bool wPlay = wpb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                        if (string.Equals(wAppId, _pinnedAppId, StringComparison.OrdinalIgnoreCase))
                            pinnedPlayingNow |= wPlay;
                        else if (wPlay)
                            otherPlayingNow = true;
                    }
                    catch (Exception ex) { AppLog.Write($"Pinned yield check skipped: {ex.Message}"); }
                }

                if (!pinnedPlayingNow && otherPlayingNow)
                {
                    // Previously playing pinned session was paused while another audio source is live -> yield back automatically
                    _pinnedAppId = null;
                    _pinnedWasPlaying = false;
                }
            }

            GlobalSystemMediaTransportControlsSession? bestSession = null;
            GlobalSystemMediaTransportControlsSessionMediaProperties? bestProps = null;
            GlobalSystemMediaTransportControlsSessionPlaybackInfo? bestPlayback = null;
            string bestAppName = "Media";
            string bestMediaType = "music";
            int bestScore = int.MinValue;

            var summaries = new List<SessionSummary>();

            var candidates = new List<(
                GlobalSystemMediaTransportControlsSession Session,
                GlobalSystemMediaTransportControlsSessionPlaybackInfo Playback,
                string AppId,
                string FriendlyName,
                SmtcAppRule? Rule,
                bool IsMusic)>();

            foreach (var s in _watchedSessions)
            {
                try
                {
                    var pb = s.GetPlaybackInfo();
                    if (pb is null || pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed)
                        continue;

                    string appId = s.SourceAppUserModelId ?? "";
                    var rule = FindRule(appId, FormatFriendlyAppName(appId));
                    if (string.Equals(rule?.Behavior, "block", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string friendlyName = FormatFriendlyAppName(appId, rule);
                    bool isMusic = EvaluateIsMusic(appId, friendlyName, rule, pb);
                    if (string.Equals(_settings.FilterMode, "music-only", StringComparison.OrdinalIgnoreCase) && !isMusic)
                        continue;

                    candidates.Add((s, pb, appId, friendlyName, rule, isMusic));
                }
                catch { }
            }

            var propTasks = candidates.Select(async c =>
            {
                try
                {
                    return await AwaitWithTimeoutAsync(
                        c.Session.TryGetMediaPropertiesAsync().AsTask(),
                        1500,
                        (GlobalSystemMediaTransportControlsSessionMediaProperties?)null);
                }
                catch
                {
                    return null;
                }
            }).ToArray();

            var propResults = propTasks.Length > 0
                ? await Task.WhenAll(propTasks)
                : Array.Empty<GlobalSystemMediaTransportControlsSessionMediaProperties?>();

            string bestResolvedTitle = "Media";
            string bestResolvedArtist = "Media";
            string bestResolvedAlbum = "Media";

            for (int i = 0; i < candidates.Count; i++)
            {
                var props = propResults[i];
                var c = candidates[i];
                bool isPlaying = c.Playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                CachedSessionMeta? cachedMeta = null;
                lock (_propsCacheLock)
                {
                    _lastPropsByAppId.TryGetValue(c.AppId, out cachedMeta);
                }

                string mediaType = string.Equals(c.Rule?.DefaultMediaType, "music", StringComparison.OrdinalIgnoreCase)
                    ? "music"
                    : c.Playback.PlaybackType switch
                    {
                        MediaPlaybackType.Music => "music",
                        MediaPlaybackType.Video => "video",
                        _ => IsKnownMusicApp(c.AppId, c.FriendlyName, c.Rule) ? "music" : (cachedMeta?.MediaType ?? c.Rule?.DefaultMediaType ?? "video")
                    };

                string resolvedTitle;
                string resolvedArtist;
                string resolvedAlbum;
                if (props is not null)
                {
                    bool titleChanged = cachedMeta is not null
                        && !string.IsNullOrWhiteSpace(props.Title)
                        && !string.Equals(props.Title, cachedMeta.Title, StringComparison.Ordinal);
                    resolvedTitle = string.IsNullOrWhiteSpace(props.Title) ? (cachedMeta?.Title ?? c.FriendlyName) : props.Title;
                    resolvedArtist = string.IsNullOrWhiteSpace(props.Artist)
                        ? (titleChanged ? c.FriendlyName : (cachedMeta?.Artist ?? c.FriendlyName))
                        : props.Artist;
                    resolvedAlbum = string.IsNullOrWhiteSpace(props.AlbumTitle)
                        ? (titleChanged ? c.FriendlyName : (cachedMeta?.Album ?? c.FriendlyName))
                        : props.AlbumTitle;
                    lock (_propsCacheLock)
                    {
                        if (_lastPropsByAppId.Count > 12) _lastPropsByAppId.Clear();
                        _lastPropsByAppId[c.AppId] = new CachedSessionMeta(resolvedTitle, resolvedArtist, resolvedAlbum, mediaType);
                    }
                }
                else
                {
                    // Transient null/timeout on paused or stalled browser session: keep showing it instead of dropping to "No Media"
                    resolvedTitle = cachedMeta?.Title ?? c.FriendlyName;
                    resolvedArtist = cachedMeta?.Artist ?? (isPlaying ? c.FriendlyName : "Paused");
                    resolvedAlbum = cachedMeta?.Album ?? c.FriendlyName;
                }

                summaries.Add(new SessionSummary(c.AppId, c.FriendlyName, resolvedTitle, mediaType, isPlaying));

                bool isSpotify = IsSpotifyApp(c.AppId, c.FriendlyName);
                int priorityRank = GetAppPriorityRank(c.AppId, c.FriendlyName);
                bool isPinned = _pinnedAppId is not null && string.Equals(c.AppId, _pinnedAppId, StringComparison.OrdinalIgnoreCase);

                int score = 0;
                if (isPinned) score += 50000;
                if (isPlaying) score += 10000;
                if (priorityRank < int.MaxValue)
                    score += Math.Max(700, 8000 - priorityRank * 30);
                else if (isSpotify)
                    score += 400;
                if (priorityRank == int.MaxValue && c.IsMusic) score += 200;
                if (priorityRank == int.MaxValue && currentWinAppId is not null && string.Equals(c.AppId, currentWinAppId, StringComparison.OrdinalIgnoreCase)) score += 50;
                if (!string.IsNullOrWhiteSpace(resolvedTitle) && !string.Equals(resolvedTitle, c.FriendlyName, StringComparison.OrdinalIgnoreCase)) score += 20;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestSession = c.Session;
                    bestProps = props;
                    bestPlayback = c.Playback;
                    bestAppName = c.FriendlyName;
                    bestMediaType = mediaType;
                    bestResolvedTitle = resolvedTitle;
                    bestResolvedArtist = resolvedArtist;
                    bestResolvedAlbum = resolvedAlbum;
                }
            }

            summaries.Sort((a, b) =>
            {
                int nameCmp = string.Compare(a.AppName, b.AppName, StringComparison.OrdinalIgnoreCase);
                return nameCmp != 0 ? nameCmp : string.Compare(a.AppId, b.AppId, StringComparison.OrdinalIgnoreCase);
            });
            _lastSummaries = summaries;
            _activeSession = bestSession;
            if (bestSession is null || bestPlayback is null)
            {
                _isAnyPlaying = false;
                _lastTrackKey = null;
                _thumbRetryCount = 0;
                if (Interlocked.Read(ref _pausedSinceTicks) == 0)
                    Interlocked.Exchange(ref _pausedSinceTicks, Environment.TickCount64);
                ActiveTrackChanged?.Invoke(null);
                if (Interlocked.CompareExchange(ref _refreshQueued, 0, 1) == 1)
                    goto repeatRefresh;
                return;
            }

            string bestAppId = bestSession.SourceAppUserModelId ?? "";
            bool playing = bestPlayback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            if (_pinnedAppId is not null && string.Equals(bestAppId, _pinnedAppId, StringComparison.OrdinalIgnoreCase))
            {
                if (playing) _pinnedWasPlaying = true;
            }
            else if (_pinnedAppId is not null && !candidates.Any(c => string.Equals(c.AppId, _pinnedAppId, StringComparison.OrdinalIgnoreCase)))
            {
                _pinnedAppId = null;
                _pinnedWasPlaying = false;
            }
            string title = bestResolvedTitle;
            string artist = bestResolvedArtist;
            string album = bestResolvedAlbum;
            _isAnyPlaying = playing;
            if (playing)
            {
                Interlocked.Exchange(ref _pausedSinceTicks, 0);
                if (!_isExternallySleeping)
                    SetCaptureSleeping(false);
            }
            else if (Interlocked.Read(ref _pausedSinceTicks) == 0)
            {
                Interlocked.Exchange(ref _pausedSinceTicks, Environment.TickCount64);
            }

            var controls = bestPlayback.Controls;
            bool canPlayPause = controls is null || controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled;
            bool canGoPrev = controls?.IsPreviousEnabled ?? false;
            bool canGoNext = controls?.IsNextEnabled ?? false;

            double posSec = 0;
            double durSec = 0;
            try
            {
                var tl = bestSession.GetTimelineProperties();
                if (tl is not null)
                {
                    double startSec = Math.Max(0, tl.StartTime.TotalSeconds);
                    double endSec = Math.Max(startSec, tl.EndTime.TotalSeconds);
                    durSec = Math.Max(0, endSec - startSec);
                    double rawPos = Math.Max(0, tl.Position.TotalSeconds - startSec);
                    if (playing && tl.LastUpdatedTime != default && tl.LastUpdatedTime.Year > 2000)
                    {
                        double elapsed = Math.Max(0, (DateTimeOffset.UtcNow - tl.LastUpdatedTime).TotalSeconds);
                        if (elapsed < 14400) rawPos += elapsed;
                    }
                    posSec = durSec > 0 ? Math.Clamp(rawPos, 0, durSec) : Math.Max(0, rawPos);
                }
            }
            catch (Exception ex) { AppLog.Write($"Timeline read skipped: {ex.Message}"); }

            bool canSeek = durSec > 1 && (controls?.IsPlaybackPositionEnabled ?? true);
            string outputDevice = GetDefaultOutputDeviceName();

            string trackKey = $"{bestAppId}|{title}|{artist}";
            bool trackChanged = !string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal);
            if (trackChanged)
                _thumbRetryCount = 0;

            byte[]? thumbBytes = _cachedThumbBytes;
            ulong thumbHash = unchecked((ulong)Interlocked.Read(ref _cachedThumbHash));
            Color primary = _cachedPrimary;
            Color secondary = _cachedSecondary;

            var lruByTrack = trackChanged ? FindLruByKey(trackKey) : null;
            if (lruByTrack is not null)
            {
                _thumbnailDirty = false;
                _thumbRetryCount = 0;
                _cachedThumbBytes = thumbBytes = lruByTrack.Bytes;
                thumbHash = lruByTrack.Hash;
                Interlocked.Exchange(ref _cachedThumbHash, unchecked((long)thumbHash));
                _cachedPrimary = primary = lruByTrack.Primary;
                _cachedSecondary = secondary = lruByTrack.Secondary;
            }
            else if (trackChanged || _thumbnailDirty || _cachedThumbBytes is null)
            {
                _thumbnailDirty = false;
                byte[]? freshBytes = null;
                ulong freshHash = 0;

                if (bestProps?.Thumbnail is not null)
                {
                    try
                    {
                        using var totalCts = new CancellationTokenSource(2500);
                        using var ras = await AwaitWithTimeoutAsync(
                            bestProps.Thumbnail.OpenReadAsync().AsTask(),
                            2000,
                            (Windows.Storage.Streams.IRandomAccessStreamWithContentType?)null);
                        if (ras is not null && ras.Size <= MaxThumbnailBytes)
                        {
                            int initCap = ras.Size > 0 ? (int)Math.Min(ras.Size, 262_144UL) : 16384;
                            using var stream = ras.AsStreamForRead();
                            using var ms = new MemoryStream(initCap);
                            byte[] buf = new byte[16384];
                            int totalRead = 0;
                            bool tooLarge = false;
                            bool timedOut = false;
                            int read;
                            while ((read = await ReadStreamWithTimeoutAsync(stream, buf, 1500, totalCts.Token)) > 0)
                            {
                                totalRead += read;
                                if (totalRead > MaxThumbnailBytes)
                                {
                                    tooLarge = true;
                                    break;
                                }
                                ms.Write(buf, 0, read);
                            }
                            if (read < 0) timedOut = true;
                            if (!tooLarge && !timedOut && ms.Length > 0)
                            {
                                freshBytes = ms.ToArray();
                                freshHash = ComputeFastHash(freshBytes);
                            }
                        }
                        else if (ras is not null)
                        {
                            AppLog.Write($"Thumbnail skipped ({bestAppName}): exceeded {MaxThumbnailBytes} bytes");
                        }
                    }
                    catch (Exception ex)
                    {
                        AppLog.Write($"Thumbnail read warning ({bestAppName}): {ex.Message}");
                    }
                }

                ulong currentCachedHash = unchecked((ulong)Interlocked.Read(ref _cachedThumbHash));
                if (freshBytes is null)
                {
                    _cachedThumbBytes = null;
                    Interlocked.Exchange(ref _cachedThumbHash, 0L);
                    thumbBytes = null;
                    thumbHash = 0;
                    primary = Color.FromRgb(59, 130, 246);
                    secondary = Color.FromRgb(56, 189, 248);
                    _cachedPrimary = primary;
                    _cachedSecondary = secondary;
                    int retry = Volatile.Read(ref _thumbRetryCount);
                    if (playing && retry < 2)
                    {
                        int delay = retry == 0 ? 120 : 280;
                        Interlocked.Increment(ref _thumbRetryCount);
                        ScheduleRefreshAfterDelay(delay);
                    }
                }
                else if (freshHash != currentCachedHash || _cachedThumbBytes is null)
                {
                    Interlocked.Exchange(ref _thumbRetryCount, 0);
                    var lruByHash = FindLruByHash(freshHash);
                    if (lruByHash is not null)
                    {
                        primary = lruByHash.Primary;
                        secondary = lruByHash.Secondary;
                    }
                    else
                    {
                        int palettePx = Math.Clamp(_settings.Performance.MaxArtDecodePx, 32, 64);
                        (primary, secondary) = ExtractPalette(freshBytes, palettePx);
                    }
                    PutLruArt(trackKey, freshHash, freshBytes, primary, secondary);
                    _cachedThumbBytes = freshBytes;
                    Interlocked.Exchange(ref _cachedThumbHash, unchecked((long)freshHash));
                    _cachedPrimary = primary;
                    _cachedSecondary = secondary;
                    thumbBytes = freshBytes;
                    thumbHash = freshHash;
                }
                else if (trackChanged && playing && Volatile.Read(ref _thumbRetryCount) < 2)
                {
                    // Previous track's art bytes may still be lingering in SMTC; retry quickly before caching under new trackKey
                    int delay = Volatile.Read(ref _thumbRetryCount) == 0 ? 120 : 280;
                    Interlocked.Increment(ref _thumbRetryCount);
                    ScheduleRefreshAfterDelay(delay);
                }
                else if (_cachedThumbBytes is not null)
                {
                    PutLruArt(trackKey, currentCachedHash, _cachedThumbBytes, _cachedPrimary, _cachedSecondary);
                }
            }

            _lastTrackKey = trackKey;

            ActiveTrackChanged?.Invoke(new MediaTrackInfo(
                AppId: bestAppId,
                AppName: bestAppName,
                MediaType: bestMediaType,
                Title: title,
                Artist: artist,
                Album: album,
                IsPlaying: playing,
                CanPlayPause: canPlayPause,
                CanGoPrevious: canGoPrev,
                CanGoNext: canGoNext,
                CanSeek: canSeek,
                OutputDeviceName: outputDevice,
                PositionSec: posSec,
                DurationSec: durSec,
                PrimaryColor: primary,
                SecondaryColor: secondary,
                ThumbnailBytes: thumbBytes,
                ThumbnailHash: thumbHash,
                Sessions: summaries
            ));

            if (Interlocked.CompareExchange(ref _refreshQueued, 0, 1) == 1)
                goto repeatRefresh;
        }
        finally
        {
            try { _smtcGate.Release(); } catch (ObjectDisposedException) { }
        }
    }

    private CachedArtEntry? FindLruByKey(string trackKey)
    {
        int idx = _artLru.FindIndex(e => string.Equals(e.Key, trackKey, StringComparison.Ordinal));
        if (idx < 0) return null;
        var item = _artLru[idx];
        if (idx > 0) { _artLru.RemoveAt(idx); _artLru.Insert(0, item); }
        return item;
    }

    private CachedArtEntry? FindLruByHash(ulong hash)
    {
        if (hash == 0) return null;
        int idx = _artLru.FindIndex(e => e.Hash == hash);
        if (idx < 0) return null;
        var item = _artLru[idx];
        if (idx > 0) { _artLru.RemoveAt(idx); _artLru.Insert(0, item); }
        return item;
    }

    private void PutLruArt(string key, ulong hash, byte[] bytes, Color primary, Color secondary)
    {
        _artLru.RemoveAll(e => string.Equals(e.Key, key, StringComparison.Ordinal));
        _artLru.Insert(0, new CachedArtEntry(key, hash, bytes, primary, secondary));
        while (_artLru.Count > 2)
            _artLru.RemoveAt(_artLru.Count - 1);
    }

    private static ulong ComputeFastHash(byte[] bytes)
    {
        ulong hash = 14695981039346656037UL;
        if (bytes.Length <= 262_144)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                hash ^= bytes[i];
                hash *= 1099511628211UL;
            }
        }
        else
        {
            int chunk = 65_536;
            int mid = (bytes.Length - chunk) / 2;
            int tail = bytes.Length - chunk;
            foreach (int start in new[] { 0, mid, tail })
            {
                for (int i = start; i < start + chunk; i++)
                {
                    hash ^= bytes[i];
                    hash *= 1099511628211UL;
                }
            }
        }
        hash ^= (ulong)bytes.Length;
        return hash == 0 ? 1 : hash;
    }

    private void OnSessionMediaChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        if (sender == _activeSession || _activeSession is null)
        {
            Interlocked.Exchange(ref _thumbRetryCount, 0);
            _thumbnailDirty = true;
        }
        _ = RefreshAllSessionsAsync();
    }

    private void OnSessionPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, object args) =>
        _ = RefreshAllSessionsAsync();

    private SmtcAppRule? FindRule(string appId, string friendlyName)
    {
        int idx = FindRuleIndex(appId, friendlyName);
        var rules = _settings.AppRules;
        return idx >= 0 && rules is not null && idx < rules.Count ? rules[idx] : null;
    }

    private int GetAppPriorityRank(string appId, string friendlyName)
    {
        int idx = FindRuleIndex(appId, friendlyName);
        return idx >= 0 ? idx : int.MaxValue;
    }

    private int FindRuleIndex(string appId, string friendlyName)
    {
        var rules = _settings.AppRules;
        if (rules is null || rules.Count == 0) return -1;
        string appIdLower = appId.ToLowerInvariant();
        for (int i = 0; i < rules.Count; i++)
        {
            var r = rules[i];
            if (string.IsNullOrWhiteSpace(r.AppId) && string.IsNullOrWhiteSpace(r.AppName))
                continue;
            string ruleIdNoExe = r.AppId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? r.AppId[..^4] : r.AppId;
            if ((!string.IsNullOrEmpty(r.AppId) && appId.Contains(r.AppId, StringComparison.OrdinalIgnoreCase))
                || (ruleIdNoExe.Length >= 4 && ContainsWholeToken(appIdLower, ruleIdNoExe.ToLowerInvariant()))
                || (!string.IsNullOrEmpty(r.AppName) && (friendlyName.Equals(r.AppName, StringComparison.OrdinalIgnoreCase)
                    || (r.AppName.Length >= 4 && ContainsWholeToken(appIdLower, r.AppName.ToLowerInvariant())))))
                return i;
        }
        return -1;
    }

    private static bool IsKnownFirefoxAumid(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return false;
        string lower = appId.ToLowerInvariant();
        return lower.Contains("firefox")
            || lower.Contains("308046b0af4a39cb")
            || lower.Contains("e7cf176e110c211b")
            || lower.Contains("6f193ccc56814779")
            || lower.Contains("ca9422711ae1a81c");
    }

    private static bool IsSpotifyApp(string appId, string friendlyName) =>
        appId.Contains("spotify", StringComparison.OrdinalIgnoreCase) ||
        friendlyName.Contains("spotify", StringComparison.OrdinalIgnoreCase);

    private static bool IsKnownBrowserApp(string appId, string friendlyName)
    {
        string lower = (appId + " " + friendlyName).ToLowerInvariant();
        return lower.Contains("chrome")
            || lower.Contains("msedge")
            || ContainsWholeToken(lower, "edge")
            || lower.Contains("brave")
            || IsKnownFirefoxAumid(appId)
            || lower.Contains("firefox")
            || lower.Contains("opera")
            || lower.Contains("vivaldi")
            || ContainsWholeToken(lower, "zen")
            || lower.Contains("floorp")
            || lower.Contains("waterfox")
            || lower.Contains("librewolf")
            || ContainsWholeToken(lower, "arc");
    }

    private static bool EvaluateIsMusic(
        string appId,
        string friendlyName,
        SmtcAppRule? rule,
        GlobalSystemMediaTransportControlsSessionPlaybackInfo pb)
    {
        if (string.Equals(rule?.DefaultMediaType, "music", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(rule?.DefaultMediaType, "video", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(rule?.DefaultMediaType, "podcast", StringComparison.OrdinalIgnoreCase))
            return false;
        if (IsKnownMusicApp(appId, friendlyName, rule))
            return true;
        if (IsKnownBrowserApp(appId, friendlyName))
            return false;
        return pb.PlaybackType == MediaPlaybackType.Music;
    }

    private static bool IsKnownMusicApp(string appId, string friendlyName, SmtcAppRule? rule)
    {
        if (string.Equals(rule?.DefaultMediaType, "music", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(rule?.DefaultMediaType, "video", StringComparison.OrdinalIgnoreCase)) return false;

        string lower = (appId + " " + friendlyName).ToLowerInvariant();
        return lower.Contains("spotify")
            || lower.Contains("applemusic")
            || lower.Contains("apple music")
            || lower.Contains("itunes")
            || lower.Contains("tidal")
            || lower.Contains("deezer")
            || lower.Contains("soundcloud")
            || lower.Contains("qobuz")
            || lower.Contains("zunemusic")
            || lower.Contains("foobar2000")
            || lower.Contains("musicbee")
            || lower.Contains("aimp")
            || lower.Contains("winamp")
            || lower.Contains("cider")
            || lower.Contains("plexamp")
            || lower.Contains("dopamine")
            || lower.Contains("mediamonkey")
            || lower.Contains("amazon music")
            || lower.Contains("youtubemusic")
            || lower.Contains("youtube music")
            || lower.Contains("ytmusic");
    }

    private static string NormalizeFriendlyName(string name)
    {
        string n = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        n = n.Trim();
        if (n.Contains("microsoft edge", StringComparison.OrdinalIgnoreCase)) return "Edge";
        if (n.Contains("google chrome", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (n.Contains("brave browser", StringComparison.OrdinalIgnoreCase)) return "Brave";
        if (n.Contains("mozilla firefox", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (n.Contains("vlc media player", StringComparison.OrdinalIgnoreCase)) return "VLC";
        if (n.Contains("youtube music", StringComparison.OrdinalIgnoreCase)) return "YouTube Music";
        if (n.Contains("amazon music", StringComparison.OrdinalIgnoreCase)) return "Amazon Music";
        if (n.Contains("potplayer", StringComparison.OrdinalIgnoreCase)) return "PotPlayer";
        if (n.Contains("mpc-hc", StringComparison.OrdinalIgnoreCase)) return "MPC-HC";
        if (n.Contains("mpc-be", StringComparison.OrdinalIgnoreCase)) return "MPC-BE";
        return n;
    }

    public static string FormatFriendlyAppName(string appId, SmtcAppRule? rule = null)
    {
        if (rule is not null && !string.IsNullOrWhiteSpace(rule.AppName))
            return NormalizeFriendlyName(rule.AppName);

        if (string.IsNullOrWhiteSpace(appId)) return "Media";
        string lower = appId.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("applemusic") || lower.Contains("apple music")) return "Apple Music";
        if (lower.Contains("itunes")) return "iTunes";
        if (lower.Contains("tidal")) return "Tidal";
        if (lower.Contains("youtubemusic") || lower.Contains("youtube music") || lower.Contains("ytmusic") || lower.Contains("pear-desktop")) return "YouTube Music";
        if (lower.Contains("deezer")) return "Deezer";
        if (lower.Contains("soundcloud")) return "SoundCloud";
        if (lower.Contains("qobuz")) return "Qobuz";
        if (lower.Contains("amazonmusic") || lower.Contains("amazon music")) return "Amazon Music";
        if (lower.Contains("cider")) return "Cider";
        if (lower.Contains("plexamp")) return "Plexamp";
        if (lower.Contains("dopamine")) return "Dopamine";
        if (lower.Contains("mediamonkey")) return "MediaMonkey";
        if (lower.Contains("pocketcasts") || lower.Contains("pocket casts")) return "Pocket Casts";
        if (lower.Contains("brave")) return "Brave";
        if (lower.Contains("msedge")) return "Edge";
        if (lower.Contains("chrome")) return "Chrome";
        if (IsKnownFirefoxAumid(appId)) return "Firefox";
        if (lower.Contains("opera")) return "Opera";
        if (lower.Contains("vivaldi")) return "Vivaldi";
        if (lower.Contains("zen-browser") || ContainsWholeToken(lower, "zen")) return "Zen";
        if (lower.Contains("floorp")) return "Floorp";
        if (lower.Contains("waterfox")) return "Waterfox";
        if (lower.Contains("librewolf")) return "LibreWolf";
        if (lower.Contains("thebrowser") || ContainsWholeToken(lower, "arc")) return "Arc";
        if (lower.Contains("zunemusic")) return "Media Player";
        if (lower.Contains("vlc")) return "VLC";
        if (lower.Contains("potplayer")) return "PotPlayer";
        if (ContainsWholeToken(lower, "mpv")) return "mpv";
        if (lower.Contains("mpc-hc")) return "MPC-HC";
        if (lower.Contains("mpc-be")) return "MPC-BE";
        if (lower.Contains("foobar2000")) return "foobar2000";
        if (lower.Contains("musicbee")) return "MusicBee";
        if (lower.Contains("aimp")) return "AIMP";
        if (lower.Contains("winamp")) return "Winamp";
        if (lower.Contains("discord")) return "Discord";

        string raw = appId.Split('!')[0];
        if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            raw = raw[..^4];
        int underscore = raw.IndexOf('_');
        if (underscore > 0) raw = raw[..underscore];
        int lastDot = raw.LastIndexOf('.');
        if (lastDot >= 0 && lastDot < raw.Length - 1)
            raw = raw[(lastDot + 1)..];
        if (string.IsNullOrWhiteSpace(raw)) return "Media";
        return char.ToUpperInvariant(raw[0]) + raw[1..];
    }

    private void OnAudioData(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded == 0 || _disposed) return;

        try
        {
            float peak = 0f;
            int channels = Math.Max(1, Volatile.Read(ref _capChannels));
            int bitsPerSample = Math.Max(8, Volatile.Read(ref _capBitsPerSample));
            bool isFloat = Volatile.Read(ref _capIsFloat);
            int bytesPerSample = Math.Max(1, bitsPerSample / 8);
            int stride = bytesPerSample * channels;

            for (int offset = 0; offset + stride <= e.BytesRecorded; offset += stride)
            {
                float sum = 0f;
                for (int ch = 0; ch < channels; ch++)
                {
                    int chOff = offset + (ch * bytesPerSample);
                    float sample;
                    if (bitsPerSample == 8)
                    {
                        sample = (e.Buffer[chOff] - 128) / 128f;
                    }
                    else if (bitsPerSample == 16)
                    {
                        sample = BitConverter.ToInt16(e.Buffer, chOff) / 32768f;
                    }
                    else if (bitsPerSample == 24)
                    {
                        int s24 = (e.Buffer[chOff] << 8) | (e.Buffer[chOff + 1] << 16) | (e.Buffer[chOff + 2] << 24);
                        sample = s24 / 2147483648f;
                    }
                    else if (bitsPerSample == 64 && isFloat)
                    {
                        sample = (float)BitConverter.ToDouble(e.Buffer, chOff);
                    }
                    else if (bitsPerSample == 32 && !isFloat)
                    {
                        sample = BitConverter.ToInt32(e.Buffer, chOff) / 2147483648f;
                    }
                    else if (bitsPerSample == 32 && isFloat)
                    {
                        sample = BitConverter.ToSingle(e.Buffer, chOff);
                    }
                    else
                    {
                        sample = 0f;
                    }

                    if (float.IsFinite(sample))
                        sum += sample;
                }

                float mono = channels > 1 ? sum / channels : sum;
                float abs = Math.Abs(mono);
                if (abs > peak) peak = abs;

                _fftBuffer[_sampleIndex].X = mono * _hannWindow[_sampleIndex];
                _fftBuffer[_sampleIndex].Y = 0f;
                _sampleIndex++;

                if (_sampleIndex >= FftSize)
                {
                    _sampleIndex = 0;
                    FastFourierTransform.FFT(true, (int)Math.Log2(FftSize), _fftBuffer);
                    lock (_sync)
                    {
                        for (int i = 0; i < _magnitudes.Length; i++)
                        {
                            float re = _fftBuffer[i].X;
                            float im = _fftBuffer[i].Y;
                            _magnitudes[i] = MathF.Sqrt(re * re + im * im) * 18f;
                        }
                    }
                }
            }

            Interlocked.Exchange(ref _lastAudioPacketTicks, Environment.TickCount64);
            if (peak > 0.0015f)
            {
                Interlocked.Exchange(ref _lastAudibleTicks, Environment.TickCount64);
            }
        }
        catch { }
    }

    public void CopySpectrum(float[] destination, int barCount, double sensitivity, double smoothing, double dt = 1.0 / 30.0)
    {
        float smooth = (float)(double.IsFinite(smoothing) ? Math.Clamp(smoothing, 0.1, 0.95) : 0.72);
        float sens = (float)(double.IsFinite(sensitivity) ? Math.Clamp(sensitivity, 0.1, 5.0) : 1.0);
        float dtScale = (float)Math.Clamp(double.IsFinite(dt) ? dt * 30.0 : 1.0, 0.25, 3.6);
        float baseAttack = 1f - smooth * 0.45f;
        float baseDecay = 1f - smooth * 0.85f;
        float attack = Math.Clamp(1f - MathF.Pow(1f - baseAttack, dtScale), 0.05f, 1f);
        float decay = Math.Clamp(1f - MathF.Pow(1f - baseDecay, dtScale), 0.02f, 1f);
        int sr = Math.Max(8000, Volatile.Read(ref _sampleRate));

        lock (_sync)
        {
            if (_cachedSpecBarCount != barCount || _cachedSpecSampleRate != sr || _cachedBinStart is null || _cachedBinEnd is null)
            {
                _cachedSpecBarCount = barCount;
                _cachedSpecSampleRate = sr;
                _cachedBinStart = new int[barCount];
                _cachedBinEnd = new int[barCount];
                double minFreq = 55.0;
                double maxFreq = Math.Min(11500.0, sr * 0.44);
                double hzPerBin = (double)sr / FftSize;
                for (int i = 0; i < barCount; i++)
                {
                    double fStart = minFreq * Math.Pow(maxFreq / minFreq, (double)i / Math.Max(1, barCount));
                    double fEnd = minFreq * Math.Pow(maxFreq / minFreq, (double)(i + 1) / Math.Max(1, barCount));
                    int start = Math.Clamp((int)Math.Floor(fStart / hzPerBin), 1, _magnitudes.Length - 1);
                    int end = Math.Clamp((int)Math.Ceiling(fEnd / hzPerBin), start + 1, _magnitudes.Length);
                    _cachedBinStart[i] = start;
                    _cachedBinEnd[i] = end;
                }
            }

            bool packetsStale = Environment.TickCount64 - Interlocked.Read(ref _lastAudioPacketTicks) > 220;
            float bassAccum = 0f;
            int bassCount = Math.Min(3, barCount);
            for (int i = 0; i < barCount && i < destination.Length; i++)
            {
                float target = 0f;
                if (!packetsStale)
                {
                    int start = _cachedBinStart[i];
                    int end = _cachedBinEnd[i];

                    float peak = 0f;
                    for (int b = start; b < end; b++)
                        if (_magnitudes[b] > peak) peak = _magnitudes[b];

                    // Pink-noise treble tilt + logarithmic dB scaling so highs match bass/vocals dynamically
                    float tilt = 1f + 3.2f * ((float)i / Math.Max(1, barCount - 1));
                    float weighted = MathF.Max(0f, peak * tilt * sens);
                    float dbNorm = Math.Clamp((20f * MathF.Log10(weighted + 1e-4f) + 46f) / 42f, 0f, 1f);
                    target = MathF.Pow(dbNorm, 1.25f);
                }

                float prev = float.IsFinite(destination[i]) ? destination[i] : 0f;
                float nextVal = prev + (target - prev) * (target > prev ? attack : decay);
                if (!float.IsFinite(nextVal)) nextVal = 0f;
                destination[i] = nextVal;
                if (i < bassCount) bassAccum += nextVal;
            }
            _latestBassEnergy = bassCount > 0 ? Math.Clamp(bassAccum / bassCount, 0f, 1f) : 0f;
        }
    }

    private static (Color Primary, Color Secondary) ExtractPalette(byte[] bytes, int maxPx)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.DecodePixelWidth = Math.Clamp(maxPx, 24, 64);
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();

            var formatted = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            int stride = formatted.PixelWidth * 4;
            byte[] pixels = new byte[formatted.PixelHeight * stride];
            formatted.CopyPixels(pixels, stride, 0);

            double bestScore = -1, rSum = 0, gSum = 0, bSum = 0, wSum = 0;
            byte bestR = 59, bestG = 130, bestB = 246;

            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 128) continue;
                byte b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                byte max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                double sat = max == 0 ? 0 : (double)(max - min) / max;
                double lum = (r + g + b) / (3.0 * 255.0);
                double score = sat * 2.2 + Math.Max(0.1, 1.0 - Math.Abs(lum - 0.52) * 1.4);
                if (score > bestScore) { bestScore = score; bestR = r; bestG = g; bestB = b; }
                double w = 0.25 + sat;
                rSum += r * w; gSum += g * w; bSum += b * w; wSum += w;
            }

            if (wSum <= 0) return (Color.FromRgb(59, 130, 246), Color.FromRgb(56, 189, 248));
            return (
                Color.FromRgb(bestR, bestG, bestB),
                Color.FromRgb((byte)Math.Clamp(rSum / wSum, 0, 255), (byte)Math.Clamp(gSum / wSum, 0, 255), (byte)Math.Clamp(bSum / wSum, 0, 255))
            );
        }
        catch
        {
            return (Color.FromRgb(59, 130, 246), Color.FromRgb(56, 189, 248));
        }
    }

    public void Dispose()
    {
        _disposed = true;
        var prevArt = Interlocked.Exchange(ref _artRetryCts, null);
        try { prevArt?.Cancel(); prevArt?.Dispose(); } catch { }
        var prevCap = Interlocked.Exchange(ref _captureRecoveryCts, null);
        try { prevCap?.Cancel(); prevCap?.Dispose(); } catch { }

        if (_deviceEnumerator is not null && _endpointCallback is not null)
        {
            try { _deviceEnumerator.UnregisterEndpointNotificationCallback(_endpointCallback); } catch { }
        }
        try { _deviceEnumerator?.Dispose(); } catch { }
        _deviceEnumerator = null;
        _endpointCallback = null;

        if (_smtcManager is not null)
        {
            try { _smtcManager.CurrentSessionChanged -= OnManagerCurrentSessionChanged; } catch { }
            try { _smtcManager.SessionsChanged -= OnManagerSessionsChanged; } catch { }
            _smtcManager = null;
        }

        bool gateAcquired = false;
        try { gateAcquired = _smtcGate.Wait(0); } catch { }
        try
        {
            foreach (var s in _watchedSessions)
            {
                s.MediaPropertiesChanged -= OnSessionMediaChanged;
                s.PlaybackInfoChanged -= OnSessionPlaybackChanged;
            }
            _watchedSessions.Clear();
        }
        finally
        {
            if (gateAcquired)
                try { _smtcGate.Release(); } catch { }
        }

        lock (_captureLock)
        {
            if (_capture is not null)
            {
                _intentionalStop = true;
                _capture.DataAvailable -= OnAudioData;
                _capture.RecordingStopped -= OnCaptureStopped;
                try { _capture.StopRecording(); } catch { }
                try { _capture.Dispose(); } catch { }
                _capture = null;
            }
        }
        try { _smtcGate.Dispose(); } catch { }
    }

    private void OnManagerCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        if (_disposed) return;
        _thumbnailDirty = true;
        _ = RefreshAllSessionsAsync();
    }

    private void OnManagerSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        if (_disposed) return;
        _thumbnailDirty = true;
        _ = RefreshAllSessionsAsync();
    }
}
