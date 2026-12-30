using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace PulseBar;

public sealed record SessionSummary(
    string AppId,
    string AppName,
    string Title,
    string MediaType,
    bool IsPlaying
);

public sealed record MediaTrackInfo(
    string AppId,
    string AppName,
    string MediaType,
    string Title,
    string Artist,
    string Album,
    bool IsPlaying,
    bool CanPlayPause,
    bool CanGoPrevious,
    bool CanGoNext,
    bool CanSeek,
    string OutputDeviceName,
    double PositionSec,
    double DurationSec,
    Color PrimaryColor,
    Color SecondaryColor,
    byte[]? ThumbnailBytes,
    ulong ThumbnailHash,
    List<SessionSummary> Sessions
);

public sealed record VisualizerPreset
{
    [JsonPropertyName("id")] public string Id { get; init; } = "fluent-spectrum";
    [JsonPropertyName("name")] public string Name { get; init; } = "Fluent Spectrum";
    [JsonPropertyName("mode")] public string Mode { get; init; } = "bars";
    [JsonPropertyName("barCount")] public int BarCount { get; init; } = 16;
    [JsonPropertyName("barWidth")] public double BarWidth { get; init; } = 3;
    [JsonPropertyName("barGap")] public double BarGap { get; init; } = 2;
    [JsonPropertyName("cornerRadius")] public double CornerRadius { get; init; } = 2;
    [JsonPropertyName("sensitivity")] public double Sensitivity { get; init; } = 1.15;
    [JsonPropertyName("smoothing")] public double Smoothing { get; init; } = 0.72;
    [JsonPropertyName("peakHold")] public bool PeakHold { get; init; } = true;
    [JsonPropertyName("colorMode")] public string ColorMode { get; init; } = "album-gradient";
    [JsonPropertyName("customPrimary")] public string CustomPrimary { get; init; } = "#3B82F6";
    [JsonPropertyName("customSecondary")] public string CustomSecondary { get; init; } = "#38BDF8";
    [JsonPropertyName("isBuiltIn")] public bool IsBuiltIn { get; init; } = true;
    public override string ToString() => Name;
}

public sealed record PerformanceConfig
{
    [JsonPropertyName("targetFps")] public int TargetFps { get; init; } = 30;
    [JsonPropertyName("sleepOnPause")] public bool SleepOnPause { get; init; } = true;
    [JsonPropertyName("sleepOnSilence")] public bool SleepOnSilence { get; init; } = true;
    [JsonPropertyName("hideOnFullscreen")] public bool HideOnFullscreen { get; init; } = true;
    [JsonPropertyName("lowGpuFlatMode")] public bool LowGpuFlatMode { get; init; } = false;
    [JsonPropertyName("batterySaverEco")] public bool BatterySaverEco { get; init; } = true;
    [JsonPropertyName("maxArtDecodePx")] public int MaxArtDecodePx { get; init; } = 64;
}

public sealed record TrayMenuConfig
{
    [JsonPropertyName("showFilter")] public bool ShowFilter { get; init; } = true;
    [JsonPropertyName("showDock")] public bool ShowDock { get; init; } = false;
    [JsonPropertyName("showHostMode")] public bool ShowHostMode { get; init; } = false;
    [JsonPropertyName("showAutoStart")] public bool ShowAutoStart { get; init; } = false;
    [JsonPropertyName("showResetPosition")] public bool ShowResetPosition { get; init; } = false;
    [JsonPropertyName("showPreset")] public bool ShowPreset { get; init; } = true;
    [JsonPropertyName("showCopyTrack")] public bool ShowCopyTrack { get; init; } = true;
}

public sealed record HotkeyConfig
{
    [JsonPropertyName("toggleFlyout")] public string ToggleFlyout { get; init; } = "";
    [JsonPropertyName("playPause")] public string PlayPause { get; init; } = "";
    [JsonPropertyName("nextTrack")] public string NextTrack { get; init; } = "";
    [JsonPropertyName("switchSession")] public string SwitchSession { get; init; } = "";
    [JsonPropertyName("toggleWidget")] public string ToggleWidget { get; init; } = "";
    [JsonPropertyName("prevPreset")] public string PrevPreset { get; init; } = "";
    [JsonPropertyName("nextPreset")] public string NextPreset { get; init; } = "";
}

public sealed record SmtcAppRule
{
    [JsonPropertyName("appId")] public string AppId { get; init; } = "";
    [JsonPropertyName("appName")] public string AppName { get; init; } = "";
    [JsonPropertyName("defaultMediaType")] public string DefaultMediaType { get; init; } = "music";
    [JsonPropertyName("behavior")] public string Behavior { get; init; } = "allow";
}

public sealed record WidgetSettings
{
    [JsonPropertyName("aesthetic")] public string Aesthetic { get; init; } = "windhawk-fluentglass";
    [JsonPropertyName("widgetOpacity")] public double WidgetOpacity { get; init; } = 0.70;
    [JsonPropertyName("flyoutTheme")] public string FlyoutTheme { get; init; } = "translucent";
    [JsonPropertyName("flyoutOpacity")] public double FlyoutOpacity { get; init; } = 0.48;
    [JsonPropertyName("flyoutTintStrength")] public double FlyoutTintStrength { get; init; } = 0.60;
    [JsonPropertyName("flyoutCornerRadius")] public double FlyoutCornerRadius { get; init; } = 10;
    [JsonPropertyName("flyoutCompact")] public bool FlyoutCompact { get; init; } = false;
    [JsonPropertyName("showFlyoutVolume")] public bool ShowFlyoutVolume { get; init; } = true;
    [JsonPropertyName("showFlyoutOutput")] public bool ShowFlyoutOutput { get; init; } = true;
    [JsonPropertyName("fontScale")] public double FontScale { get; init; } = 1.0;
    [JsonPropertyName("widgetMaxWidth")] public double WidgetMaxWidth { get; init; } = 250;
    [JsonPropertyName("scrollLongTitles")] public bool ScrollLongTitles { get; init; } = true;
    [JsonPropertyName("scrollAction")] public string ScrollAction { get; init; } = "switch-session";
    [JsonPropertyName("rightClickAction")] public string RightClickAction { get; init; } = "menu";
    [JsonPropertyName("doubleClickAction")] public string DoubleClickAction { get; init; } = "off";
    [JsonPropertyName("dockMode")] public string DockMode { get; init; } = "on-taskbar";
    [JsonPropertyName("dockSlot")] public string DockSlot { get; init; } = "auto";
    [JsonPropertyName("targetMonitor")] public string TargetMonitor { get; init; } = "primary";
    [JsonPropertyName("taskbarHostMode")] public string TaskbarHostMode { get; init; } = "overlay";
    [JsonPropertyName("beatEdgeGlow")] public bool BeatEdgeGlow { get; init; } = true;
    [JsonPropertyName("showTaskbarProgress")] public bool ShowTaskbarProgress { get; init; } = true;
    [JsonPropertyName("hideWhenNoMedia")] public bool HideWhenNoMedia { get; init; } = false;
    [JsonPropertyName("autoHideWithTaskbar")] public bool AutoHideWithTaskbar { get; init; } = true;
    [JsonPropertyName("filterMode")] public string FilterMode { get; init; } = "all";
    [JsonPropertyName("activePresetId")] public string ActivePresetId { get; init; } = "fluent-spectrum";
    [JsonPropertyName("taskbarTheme")] public string TaskbarTheme { get; init; } = "auto";
    [JsonPropertyName("taskbarAlignment")] public string TaskbarAlignment { get; init; } = "center";
    [JsonPropertyName("showTrackText")] public bool ShowTrackText { get; init; } = true;
    [JsonPropertyName("showControlsInline")] public bool ShowControlsInline { get; init; } = false;
    [JsonPropertyName("lockPosition")] public bool LockPosition { get; init; } = false;
    [JsonPropertyName("customLeft")] public double? CustomLeft { get; init; }
    [JsonPropertyName("customTop")] public double? CustomTop { get; init; }
    [JsonPropertyName("customTopOffset")] public double? CustomTopOffset { get; init; }
    [JsonPropertyName("offsetX")] public double OffsetX { get; init; } = 0;
    [JsonPropertyName("offsetY")] public double OffsetY { get; init; } = 0;
    [JsonPropertyName("trayMenu")] public TrayMenuConfig TrayMenu { get; init; } = new();
    [JsonPropertyName("hotkeys")] public HotkeyConfig Hotkeys { get; init; } = new();
    [JsonPropertyName("appRules")] public List<SmtcAppRule> AppRules { get; init; } = new();
    [JsonPropertyName("performance")] public PerformanceConfig Performance { get; init; } = new();
}
