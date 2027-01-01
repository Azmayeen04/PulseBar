using System;
using System.Collections.Generic;
using System.Linq;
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
    [JsonPropertyName("trayClickAction")] public string TrayClickAction { get; init; } = "toggle-widget";
    [JsonPropertyName("trayDoubleClickAction")] public string TrayDoubleClickAction { get; init; } = "off";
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
    [JsonPropertyName("customTop")] public double? CustomTop { get; init; } // Legacy field retained for backwards-compatible JSON deserialization
    [JsonPropertyName("customTopOffset")] public double? CustomTopOffset { get; init; }
    [JsonPropertyName("offsetX")] public double OffsetX { get; init; } = 0;
    [JsonPropertyName("offsetY")] public double OffsetY { get; init; } = 0;
    [JsonPropertyName("trayMenu")] public TrayMenuConfig TrayMenu { get; init; } = new();
    [JsonPropertyName("hotkeys")] public HotkeyConfig Hotkeys { get; init; } = new();
    [JsonPropertyName("appRules")] public List<SmtcAppRule> AppRules { get; init; } = new();
    [JsonPropertyName("performance")] public PerformanceConfig Performance { get; init; } = new();
}

internal static class SettingsSanitizer
{
    public static string NormalizeAesthetic(string? aesthetic) =>
        aesthetic is "windhawk-fluentglass" or "fluent-mica" or "obsidian-glass" or "ambient-strip" or "borderless"
            ? aesthetic
            : "windhawk-fluentglass";

    public static string NormalizeFlyoutTheme(string? theme, bool allowMatchPill = true)
    {
        string normalized = (theme ?? "translucent").Trim().ToLowerInvariant();
        if (allowMatchPill && normalized == "match-pill")
            return "match-pill";
        return normalized switch
        {
            "acrylic" => "album-tint",
            "solid" => "obsidian",
            "auto" => "translucent",
            "album-tint" or "clear-frost" or "obsidian" or "translucent" => normalized,
            _ => "translucent",
        };
    }

    public static List<VisualizerPreset> SanitizePresets(IEnumerable<VisualizerPreset>? raw)
    {
        var clean = raw?
            .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Id))
            .Select(p => p with
            {
                BarCount = Math.Clamp(p.BarCount <= 0 ? 16 : p.BarCount, 4, 48),
                BarWidth = Math.Clamp(double.IsFinite(p.BarWidth) && p.BarWidth > 0 ? p.BarWidth : 3, 1.5, 10),
                BarGap = Math.Clamp(double.IsFinite(p.BarGap) && p.BarGap >= 0 ? p.BarGap : 2, 0, 8),
                CornerRadius = Math.Clamp(double.IsFinite(p.CornerRadius) && p.CornerRadius >= 0 ? p.CornerRadius : 2, 0, 8),
                Sensitivity = Math.Clamp(double.IsFinite(p.Sensitivity) && p.Sensitivity > 0 ? p.Sensitivity : 1.15, 0.3, 3.0),
                Smoothing = Math.Clamp(double.IsFinite(p.Smoothing) ? p.Smoothing : 0.72, 0.15, 0.95),
            })
            .ToList() ?? [];
        if (clean.Count == 0)
            clean.Add(new VisualizerPreset());
        return clean;
    }

    public static WidgetSettings SanitizeSettings(WidgetSettings? raw, IReadOnlyList<VisualizerPreset> presets)
    {
        var s = raw ?? new WidgetSettings();
        var perf = s.Performance ?? new PerformanceConfig();
        int targetFps = perf.TargetFps is 15 or 24 or 30 or 60 ? perf.TargetFps : 30;
        int maxArtPx = Math.Clamp(perf.MaxArtDecodePx <= 0 ? 64 : perf.MaxArtDecodePx, 24, 64);
        string activePresetId = presets.Any(p => p.Id == s.ActivePresetId)
            ? s.ActivePresetId
            : (presets.Count > 0 ? presets[0].Id : "fluent-spectrum");
        double? customLeft = s.CustomLeft is double cl && double.IsFinite(cl) ? cl : null;
        double? customTopOffset = s.CustomTopOffset is double ct && double.IsFinite(ct) ? ct : null;

        return s with
        {
            Aesthetic = NormalizeAesthetic(s.Aesthetic),
            ActivePresetId = activePresetId,
            FlyoutTheme = NormalizeFlyoutTheme(s.FlyoutTheme, allowMatchPill: true),
            TaskbarHostMode = "overlay",
            WidgetOpacity = double.IsFinite(s.WidgetOpacity) && s.WidgetOpacity > 0 ? Math.Clamp(s.WidgetOpacity, 0.15, 1.0) : 0.70,
            FlyoutOpacity = double.IsFinite(s.FlyoutOpacity) && s.FlyoutOpacity > 0 ? Math.Clamp(s.FlyoutOpacity, 0.15, 1.0) : 0.48,
            FlyoutTintStrength = double.IsFinite(s.FlyoutTintStrength) ? Math.Clamp(s.FlyoutTintStrength, 0.0, 1.0) : 0.60,
            FontScale = double.IsFinite(s.FontScale) && s.FontScale > 0 ? Math.Clamp(s.FontScale, 0.85, 1.45) : 1.0,
            WidgetMaxWidth = double.IsFinite(s.WidgetMaxWidth) && s.WidgetMaxWidth > 0 ? Math.Clamp(s.WidgetMaxWidth, 160.0, 420.0) : 250.0,
            FlyoutCornerRadius = double.IsFinite(s.FlyoutCornerRadius) && s.FlyoutCornerRadius > 0 ? Math.Clamp(s.FlyoutCornerRadius, 6.0, 20.0) : 10.0,
            OffsetX = double.IsFinite(s.OffsetX) ? Math.Clamp(s.OffsetX, -300.0, 300.0) : 0,
            OffsetY = double.IsFinite(s.OffsetY) ? Math.Clamp(s.OffsetY, -80.0, 40.0) : 0,
            CustomLeft = customLeft,
            CustomTopOffset = customTopOffset,
            DockSlot = s.DockSlot is "auto" or "manual" or "inside-start" or "left" or "tray-left" or "above-taskbar" ? s.DockSlot : "auto",
            TargetMonitor = s.TargetMonitor is "primary" or "secondary" or "cursor" ? s.TargetMonitor : "primary",
            TaskbarTheme = s.TaskbarTheme is "auto" or "dark" or "light" ? s.TaskbarTheme : "auto",
            FilterMode = s.FilterMode is "music-only" or "all" ? s.FilterMode : "all",
            ScrollAction = s.ScrollAction is "switch-session" or "app-volume" or "off" ? s.ScrollAction : "switch-session",
            RightClickAction = s.RightClickAction is "menu" or "play-pause" or "next-track" or "switch-session" ? s.RightClickAction : "menu",
            DoubleClickAction = s.DoubleClickAction is "off" or "play-pause" or "next-track" or "open-app" or "settings" ? s.DoubleClickAction : "off",
            TrayClickAction = s.TrayClickAction is "toggle-widget" or "toggle-flyout" or "play-pause" or "next-track" or "open-app" or "settings" or "menu" or "off" ? s.TrayClickAction : "toggle-widget",
            TrayDoubleClickAction = s.TrayDoubleClickAction is "off" or "toggle-widget" or "toggle-flyout" or "play-pause" or "next-track" or "open-app" or "settings" or "menu" ? s.TrayDoubleClickAction : "off",
            Performance = perf with { TargetFps = targetFps, MaxArtDecodePx = maxArtPx },
            TrayMenu = s.TrayMenu ?? new TrayMenuConfig(),
            Hotkeys = s.Hotkeys ?? new HotkeyConfig(),
            AppRules = s.AppRules?.Where(r => r is not null && (!string.IsNullOrWhiteSpace(r.AppId) || !string.IsNullOrWhiteSpace(r.AppName))).ToList() ?? [],
        };
    }
}
