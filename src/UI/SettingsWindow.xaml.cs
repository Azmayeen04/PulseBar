using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace PulseBar;

public partial class SettingsWindow : Window
{
    private sealed record OptionItem(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record IntOptionItem(int Id, string Label)
    {
        public override string ToString() => Label;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly Action<WidgetSettings, List<VisualizerPreset>> _onApply;
    private readonly Func<(WidgetSettings Settings, List<VisualizerPreset> Presets)> _onResetDefaults;
    private readonly Func<string>? _buildDiagnostics;
    private WidgetSettings _settings;
    private List<VisualizerPreset> _presets;
    private System.Windows.Threading.DispatcherTimer? _diagResetTimer;
    private string? _recordingSlot;
    private bool _loading = true;

    public SettingsWindow(
        WidgetSettings settings,
        List<VisualizerPreset> presets,
        Action<WidgetSettings, List<VisualizerPreset>> onApply,
        Func<(WidgetSettings Settings, List<VisualizerPreset> Presets)> onResetDefaults,
        Func<string>? buildDiagnostics = null)
    {
        InitializeComponent();
        Icon = MainWindow.LoadWindowIcon();
        _settings = settings;
        _presets = presets.ToList();
        _onApply = onApply;
        _onResetDefaults = onResetDefaults;
        _buildDiagnostics = buildDiagnostics;

        ApplyWindowTheme(MainWindow.ResolveIsLightTheme(_settings.TaskbarTheme));

        SourceInitialized += (_, _) =>
        {
            App.ApplyWindowRenderMode(this, softwareOnly: true);
            ApplyTitleBarTheme(MainWindow.ResolveIsLightTheme(_settings.TaskbarTheme));
        };
        Closed += (_, _) =>
        {
            _diagResetTimer?.Stop();
            AppRulesPanel.Children.Clear();
            AestheticBox.ItemsSource = null;
            FlyoutThemeBox.ItemsSource = null;
            DockSlotBox.ItemsSource = null;
            TargetMonitorBox.ItemsSource = null;
            HostModeBox.ItemsSource = null;
            ThemeBox.ItemsSource = null;
            RuleTypeBox.ItemsSource = null;
            ScrollActionBox.ItemsSource = null;
            RightClickActionBox.ItemsSource = null;
            DoubleClickActionBox.ItemsSource = null;
            PresetBox.ItemsSource = null;
            ModeBox.ItemsSource = null;
            ColorModeBox.ItemsSource = null;
            FilterBox.ItemsSource = null;
            FpsBox.ItemsSource = null;
        };

        AestheticBox.ItemsSource = new[]
        {
            new OptionItem("windhawk-fluentglass", "Fluent Glass"),
            new OptionItem("fluent-mica", "Album Tint"),
            new OptionItem("obsidian-glass", "Capsule Solid"),
            new OptionItem("ambient-strip", "Ambient Strip"),
            new OptionItem("borderless", "Borderless"),
        };

        FlyoutThemeBox.ItemsSource = new[]
        {
            new OptionItem("translucent", "Translucent Glass"),
            new OptionItem("album-tint", "Album Tint"),
            new OptionItem("match-pill", "Match Pill"),
            new OptionItem("clear-frost", "Clear Frost"),
            new OptionItem("obsidian", "Midnight Solid"),
        };

        DockSlotBox.ItemsSource = new[]
        {
            new OptionItem("auto", "Auto"),
            new OptionItem("manual", "Manual (Shift + Drag)"),
            new OptionItem("inside-start", "Next to Start"),
            new OptionItem("left", "Left of Taskbar"),
            new OptionItem("tray-left", "Near System Tray"),
            new OptionItem("above-taskbar", "Above Taskbar"),
        };

        TargetMonitorBox.ItemsSource = new[]
        {
            new OptionItem("primary", "Primary Display"),
            new OptionItem("secondary", "Secondary Display"),
            new OptionItem("cursor", "Follow Mouse Display"),
        };

        HostModeBox.ItemsSource = new[]
        {
            new OptionItem("overlay", "Overlay (Recommended)"),
            new OptionItem("embedded", "Taskbar-Attached (Experimental · Win 10)"),
        };

        ThemeBox.ItemsSource = new[]
        {
            new OptionItem("auto", "Auto (Match Windows)"),
            new OptionItem("dark", "Dark"),
            new OptionItem("light", "Light"),
        };

        RuleTypeBox.ItemsSource = new[]
        {
            new OptionItem("music", "Music"),
            new OptionItem("video", "Video"),
            new OptionItem("podcast", "Podcast"),
        };
        RuleTypeBox.SelectedValue = "music";

        ScrollActionBox.ItemsSource = new[]
        {
            new OptionItem("switch-session", "Switch Audio Source"),
            new OptionItem("app-volume", "Adjust Active App Volume"),
            new OptionItem("off", "Off"),
        };

        RightClickActionBox.ItemsSource = new[]
        {
            new OptionItem("menu", "Open Context Menu"),
            new OptionItem("play-pause", "Play / Pause"),
            new OptionItem("next-track", "Next Track"),
            new OptionItem("switch-session", "Switch Audio Source"),
        };

        DoubleClickActionBox.ItemsSource = new[]
        {
            new OptionItem("off", "Off (Fast single-click)"),
            new OptionItem("play-pause", "Play / Pause"),
            new OptionItem("next-track", "Next Track"),
            new OptionItem("open-app", "Open Active App"),
            new OptionItem("settings", "Open Settings"),
        };

        ModeBox.ItemsSource = new[]
        {
            new OptionItem("bars", "Equalizer Bars"),
            new OptionItem("mirror-bars", "Mirror Equalizer"),
            new OptionItem("waveform", "Silk Waveform"),
            new OptionItem("pulse", "Ambient Pulse"),
        };

        ColorModeBox.ItemsSource = new[]
        {
            new OptionItem("album-gradient", "Album Art Gradient"),
            new OptionItem("album-solid", "Album Art Solid"),
            new OptionItem("monochrome", "Monochrome"),
            new OptionItem("custom", "Custom Color"),
        };

        FilterBox.ItemsSource = new[]
        {
            new OptionItem("music-only", "Music Only"),
            new OptionItem("all", "All Media"),
        };

        FpsBox.ItemsSource = new[]
        {
            new IntOptionItem(15, "15 FPS (Ultra-Light)"),
            new IntOptionItem(24, "24 FPS (Film Eco)"),
            new IntOptionItem(30, "30 FPS (Balanced)"),
            new IntOptionItem(60, "60 FPS (Smooth)"),
        };

        LoadControlsFromState();
        _loading = false;
    }

    private void ApplyTitleBarTheme(bool isLight)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        int dark = isLight ? 0 : 1;
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
    }

    private void ApplyWindowTheme(bool isLight)
    {
        Resources["WinBg"] = CreateFrozenBrush(isLight ? Color.FromRgb(238, 242, 248) : Color.FromRgb(16, 17, 20));
        Resources["PanelBg"] = CreateFrozenBrush(isLight ? Color.FromRgb(255, 255, 255) : Color.FromRgb(22, 24, 29));
        Resources["ControlBg"] = CreateFrozenBrush(isLight ? Color.FromRgb(245, 247, 251) : Color.FromRgb(30, 33, 40));
        Resources["ControlHover"] = CreateFrozenBrush(isLight ? Color.FromRgb(226, 232, 240) : Color.FromRgb(40, 44, 54));
        Resources["ControlBorder"] = CreateFrozenBrush(isLight ? Color.FromArgb(56, 15, 23, 42) : Color.FromArgb(52, 255, 255, 255));
        Resources["PopupBg"] = CreateFrozenBrush(isLight ? Color.FromRgb(255, 255, 255) : Color.FromRgb(24, 26, 32));
        Resources["TabActiveBg"] = CreateFrozenBrush(isLight ? Color.FromRgb(255, 255, 255) : Color.FromRgb(34, 37, 45));
        Resources["TabInactiveBg"] = CreateFrozenBrush(isLight ? Color.FromRgb(220, 227, 238) : Color.FromRgb(20, 22, 27));
        Resources["TextPrimary"] = CreateFrozenBrush(isLight ? Color.FromRgb(11, 18, 32) : Color.FromRgb(248, 250, 252));
        Resources["TextMuted"] = CreateFrozenBrush(isLight ? Color.FromRgb(51, 65, 85) : Color.FromRgb(156, 163, 175));
        ApplyTitleBarTheme(isLight);
    }

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private void LoadControlsFromState()
    {
        string normalizedAesthetic = _settings.Aesthetic is "windhawk-fluentglass" or "fluent-mica" or "obsidian-glass" or "ambient-strip" or "borderless"
            ? _settings.Aesthetic
            : "windhawk-fluentglass";
        AestheticBox.SelectedValue = normalizedAesthetic;
        WidgetOpacitySlider.Value = Math.Clamp(Math.Round((_settings.WidgetOpacity <= 0 ? 0.70 : _settings.WidgetOpacity) * 100), 15, 100);
        WidgetWidthSlider.Value = Math.Clamp(Math.Round(_settings.WidgetMaxWidth <= 0 ? 250 : _settings.WidgetMaxWidth), 160, 420);
        FontScaleSlider.Value = Math.Clamp(Math.Round((_settings.FontScale <= 0 ? 1.0 : _settings.FontScale) * 100), 85, 145);
        string normalizedFlyoutTheme = _settings.FlyoutTheme switch
        {
            "acrylic" => "album-tint",
            "solid" => "obsidian",
            "auto" => "translucent",
            "album-tint" or "clear-frost" or "obsidian" or "translucent" or "match-pill" => _settings.FlyoutTheme,
            _ => "translucent",
        };
        FlyoutThemeBox.SelectedValue = normalizedFlyoutTheme;
        FlyoutOpacitySlider.Value = Math.Clamp(Math.Round((_settings.FlyoutOpacity <= 0 ? 0.48 : _settings.FlyoutOpacity) * 100), 15, 100);
        FlyoutTintStrengthSlider.Value = Math.Clamp(Math.Round((double.IsFinite(_settings.FlyoutTintStrength) ? _settings.FlyoutTintStrength : 0.60) * 100), 0, 100);
        FlyoutCornerRadiusSlider.Value = Math.Clamp(Math.Round(_settings.FlyoutCornerRadius <= 0 ? 10 : _settings.FlyoutCornerRadius), 6, 20);
        UpdateTintStrengthVisibility();
        FlyoutCompactCheck.IsChecked = _settings.FlyoutCompact;
        ShowFlyoutVolumeCheck.IsChecked = _settings.ShowFlyoutVolume;
        ShowFlyoutOutputCheck.IsChecked = _settings.ShowFlyoutOutput;
        DockSlotBox.SelectedValue = _settings.DockSlot;
        TargetMonitorBox.SelectedValue = string.IsNullOrWhiteSpace(_settings.TargetMonitor) ? "primary" : _settings.TargetMonitor;
        HostModeBox.SelectedValue = string.IsNullOrWhiteSpace(_settings.TaskbarHostMode) ? "overlay" : _settings.TaskbarHostMode;
        ThemeBox.SelectedValue = string.IsNullOrWhiteSpace(_settings.TaskbarTheme) ? "auto" : _settings.TaskbarTheme;
        ScrollActionBox.SelectedValue = string.IsNullOrWhiteSpace(_settings.ScrollAction) ? "switch-session" : _settings.ScrollAction;
        RightClickActionBox.SelectedValue = string.IsNullOrWhiteSpace(_settings.RightClickAction) ? "menu" : _settings.RightClickAction;
        DoubleClickActionBox.SelectedValue = string.IsNullOrWhiteSpace(_settings.DoubleClickAction) ? "off" : _settings.DoubleClickAction;
        OffsetXSlider.Value = _settings.OffsetX;
        OffsetYSlider.Value = _settings.OffsetY;
        ShowTextCheck.IsChecked = _settings.ShowTrackText;
        ScrollTextCheck.IsChecked = _settings.ScrollLongTitles;
        ScrollTextCheck.IsEnabled = _settings.ShowTrackText;
        ShowInlineCheck.IsChecked = _settings.ShowControlsInline;
        BeatEdgeGlowCheck.IsChecked = _settings.BeatEdgeGlow;
        ShowTaskbarProgressCheck.IsChecked = _settings.ShowTaskbarProgress;
        HideWhenNoMediaCheck.IsChecked = _settings.HideWhenNoMedia;
        LockPositionCheck.IsChecked = _settings.LockPosition;
        UpdatePositionControlsEnabled();
        AutoHideCheck.IsChecked = _settings.AutoHideWithTaskbar;
        AutoStartCheck.IsChecked = MainWindow.IsAutoStartEnabled();

        var tm = _settings.TrayMenu ?? new TrayMenuConfig();
        TrayPresetCheck.IsChecked = tm.ShowPreset;
        TrayCopyTrackCheck.IsChecked = tm.ShowCopyTrack;
        TrayFilterCheck.IsChecked = tm.ShowFilter;
        TrayDockCheck.IsChecked = tm.ShowDock;
        TrayHostModeCheck.IsChecked = tm.ShowHostMode;
        TrayAutoStartCheck.IsChecked = tm.ShowAutoStart;
        TrayResetPosCheck.IsChecked = tm.ShowResetPosition;
        RefreshHotkeyButtons();

        PresetBox.ItemsSource = _presets;
        PresetBox.SelectedValue = _settings.ActivePresetId;
        if (PresetBox.SelectedIndex < 0 && _presets.Count > 0)
            PresetBox.SelectedIndex = 0;
        LoadActivePresetControls();

        FilterBox.SelectedValue = _settings.FilterMode;
        FpsBox.SelectedValue = _settings.Performance.TargetFps;
        SleepPauseCheck.IsChecked = _settings.Performance.SleepOnPause;
        SleepSilenceCheck.IsChecked = _settings.Performance.SleepOnSilence;
        HideFullscreenCheck.IsChecked = _settings.Performance.HideOnFullscreen;
        LowGpuCheck.IsChecked = _settings.Performance.LowGpuFlatMode;
        BatteryEcoCheck.IsChecked = _settings.Performance.BatterySaverEco;

        RebuildAppRulesUi();
        UpdateLabels();
    }

    public void RefreshDockSlot(WidgetSettings updated)
    {
        _loading = true;
        _settings = updated;
        DockSlotBox.SelectedValue = updated.DockSlot;
        OffsetXSlider.Value = updated.OffsetX;
        OffsetYSlider.Value = updated.OffsetY;
        LockPositionCheck.IsChecked = updated.LockPosition;
        UpdatePositionControlsEnabled();
        UpdateLabels();
        _loading = false;
    }

    public void RefreshFilterMode(WidgetSettings updated)
    {
        _loading = true;
        _settings = updated;
        FilterBox.SelectedValue = updated.FilterMode;
        _loading = false;
    }

    public void RefreshPresetSelection(WidgetSettings updated)
    {
        _loading = true;
        _settings = updated;
        PresetBox.SelectedValue = updated.ActivePresetId;
        LoadActivePresetControls();
        UpdateLabels();
        _loading = false;
    }

    public void RefreshHostMode(WidgetSettings updated)
    {
        _loading = true;
        _settings = updated;
        HostModeBox.SelectedValue = string.IsNullOrWhiteSpace(updated.TaskbarHostMode) ? "overlay" : updated.TaskbarHostMode;
        _loading = false;
    }

    public void RefreshTheme(WidgetSettings updated)
    {
        _settings = updated;
        ApplyWindowTheme(MainWindow.ResolveIsLightTheme(updated.TaskbarTheme));
    }

    private void RebuildAppRulesUi()
    {
        AppRulesPanel.Children.Clear();
        var rules = _settings.AppRules ?? new List<SmtcAppRule>();
        if (rules.Count == 0)
        {
            var emptyNote = new TextBlock
            {
                Text = "No custom rules — detected apps use default behavior.",
                FontSize = 11,
                Margin = new Thickness(0, 4, 0, 2),
                TextWrapping = TextWrapping.Wrap,
            };
            emptyNote.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            AppRulesPanel.Children.Add(emptyNote);
            return;
        }

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visibleRules = new List<SmtcAppRule>();
        foreach (var rule in rules)
        {
            string dedupeKey = string.IsNullOrWhiteSpace(rule.AppName) ? rule.AppId : rule.AppName;
            if (seenNames.Add(dedupeKey))
                visibleRules.Add(rule);
        }

        for (int vi = 0; vi < visibleRules.Count; vi++)
        {
            var rule = visibleRules[vi];
            string id = rule.AppId;
            string name = rule.AppName;
            int rank = vi + 1;
            var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var rankBadge = new TextBlock
            {
                Text = $"#{rank}",
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };
            rankBadge.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            Grid.SetColumn(rankBadge, 0);

            var cb = new CheckBox
            {
                Content = $"{rule.AppName} ({rule.DefaultMediaType})",
                Margin = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                IsChecked = !string.Equals(rule.Behavior, "block", StringComparison.OrdinalIgnoreCase),
            };
            cb.Checked += (_, _) => ToggleAppRule(id, name, true);
            cb.Unchecked += (_, _) => ToggleAppRule(id, name, false);
            Grid.SetColumn(cb, 1);

            var upBtn = new Button
            {
                Content = "\uE70E",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 10,
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 2, 0),
                IsEnabled = vi > 0,
                ToolTip = $"Move {rule.AppName} up in priority",
            };
            upBtn.Click += (_, _) => MoveAppRule(id, name, -1);
            Grid.SetColumn(upBtn, 2);

            var downBtn = new Button
            {
                Content = "\uE70D",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 10,
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 2, 0),
                IsEnabled = vi < visibleRules.Count - 1,
                ToolTip = $"Move {rule.AppName} down in priority",
            };
            downBtn.Click += (_, _) => MoveAppRule(id, name, 1);
            Grid.SetColumn(downBtn, 3);

            var delBtn = new Button
            {
                Content = "\uE74D",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 11,
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = $"Remove {rule.AppName}",
            };
            delBtn.Click += (_, _) => RemoveAppRule(id, name);
            Grid.SetColumn(delBtn, 4);

            row.Children.Add(rankBadge);
            row.Children.Add(cb);
            row.Children.Add(upBtn);
            row.Children.Add(downBtn);
            row.Children.Add(delBtn);
            AppRulesPanel.Children.Add(row);
        }
    }

    private void MoveAppRule(string appId, string appName, int delta)
    {
        if (_loading) return;
        var list = (_settings.AppRules ?? new List<SmtcAppRule>()).ToList();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visibleIndices = new List<int>();
        for (int i = 0; i < list.Count; i++)
        {
            string key = string.IsNullOrWhiteSpace(list[i].AppName) ? list[i].AppId : list[i].AppName;
            if (seen.Add(key))
                visibleIndices.Add(i);
        }

        int vIdx = visibleIndices.FindIndex(i =>
            string.Equals(list[i].AppId, appId, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(appName) && string.Equals(list[i].AppName, appName, StringComparison.OrdinalIgnoreCase)));
        int vTarget = vIdx + delta;
        if (vIdx < 0 || vTarget < 0 || vTarget >= visibleIndices.Count) return;

        int idx = visibleIndices[vIdx];
        int target = visibleIndices[vTarget];
        (list[idx], list[target]) = (list[target], list[idx]);
        _settings = _settings with { AppRules = list };
        RebuildAppRulesUi();
        _onApply(_settings, _presets);
    }

    private void ToggleAppRule(string appId, string appName, bool allow)
    {
        if (_loading) return;
        var updated = (_settings.AppRules ?? new List<SmtcAppRule>())
            .Select(r => string.Equals(r.AppId, appId, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(appName) && string.Equals(r.AppName, appName, StringComparison.OrdinalIgnoreCase))
                ? r with { Behavior = allow ? "allow" : "block" }
                : r)
            .ToList();
        _settings = _settings with { AppRules = updated };
        _onApply(_settings, _presets);
    }

    private void RemoveAppRule(string appId, string appName)
    {
        if (_loading) return;
        var updated = (_settings.AppRules ?? new List<SmtcAppRule>())
            .Where(r => !string.Equals(r.AppId, appId, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(appName) || !string.Equals(r.AppName, appName, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        _settings = _settings with { AppRules = updated };
        RebuildAppRulesUi();
        _onApply(_settings, _presets);
    }

    private void OnAddAppRuleClick(object sender, RoutedEventArgs e)
    {
        string name = RuleNameBox.Text.Trim();
        string proc = RuleIdBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(proc)) return;
        if (string.IsNullOrWhiteSpace(name)) name = proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? proc[..^4] : proc;
        if (string.IsNullOrWhiteSpace(proc)) proc = name.ToLowerInvariant().Replace(" ", "") + ".exe";
        string mediaType = RuleTypeBox.SelectedValue as string ?? "music";

        var nextRule = new SmtcAppRule { AppId = proc, AppName = name, DefaultMediaType = mediaType, Behavior = "allow" };
        var list = (_settings.AppRules ?? new List<SmtcAppRule>()).ToList();
        int existingIdx = list.FindIndex(r =>
            string.Equals(r.AppId, proc, StringComparison.OrdinalIgnoreCase)
            || string.Equals(r.AppName, name, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0)
            list[existingIdx] = nextRule;
        else
            list.Add(nextRule);
        _settings = _settings with { AppRules = list };
        RuleNameBox.Text = "";
        RuleIdBox.Text = "";
        RebuildAppRulesUi();
        _onApply(_settings, _presets);
    }

    private void RefreshHotkeyButtons()
    {
        var hk = _settings.Hotkeys ?? new HotkeyConfig();
        SetHotkeyButtonState(HkToggleFlyoutBtn, HkToggleFlyoutClear, "toggleFlyout", hk.ToggleFlyout);
        SetHotkeyButtonState(HkPlayPauseBtn, HkPlayPauseClear, "playPause", hk.PlayPause);
        SetHotkeyButtonState(HkNextTrackBtn, HkNextTrackClear, "nextTrack", hk.NextTrack);
        SetHotkeyButtonState(HkSwitchSessionBtn, HkSwitchSessionClear, "switchSession", hk.SwitchSession);
        SetHotkeyButtonState(HkToggleWidgetBtn, HkToggleWidgetClear, "toggleWidget", hk.ToggleWidget);
        SetHotkeyButtonState(HkPrevPresetBtn, HkPrevPresetClear, "prevPreset", hk.PrevPreset);
        SetHotkeyButtonState(HkNextPresetBtn, HkNextPresetClear, "nextPreset", hk.NextPreset);
    }

    private void SetHotkeyButtonState(Button btn, Button clearBtn, string slot, string? value)
    {
        bool isRec = _recordingSlot == slot;
        bool hasVal = !string.IsNullOrWhiteSpace(value);
        btn.Content = isRec ? "Press keys..." : (hasVal ? value! : "Unassigned");
        btn.BorderBrush = isRec
            ? CreateFrozenBrush(Color.FromRgb(59, 130, 246))
            : (TryFindResource("ControlBorder") as Brush ?? CreateFrozenBrush(Color.FromArgb(52, 255, 255, 255)));
        clearBtn.Visibility = hasVal ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnHotkeyRecordClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string slot) return;
        _recordingSlot = _recordingSlot == slot ? null : slot;
        RefreshHotkeyButtons();
        if (_recordingSlot is not null) btn.Focus();
    }

    private void OnHotkeyLostFocus(object sender, RoutedEventArgs e)
    {
        if (_recordingSlot is not null)
        {
            _recordingSlot = null;
            RefreshHotkeyButtons();
        }
    }

    public void SetHotkeyConflicts(IReadOnlyList<string> failed)
    {
        if (failed is null || failed.Count == 0)
        {
            HotkeyConflictText.Text = "";
            HotkeyConflictText.Visibility = Visibility.Collapsed;
            return;
        }
        HotkeyConflictText.Text = "Already in use by another app or invalid: " + string.Join(", ", failed);
        HotkeyConflictText.Visibility = Visibility.Visible;
    }

    private void OnHotkeyPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_recordingSlot is null) return;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab)
        {
            _recordingSlot = null;
            RefreshHotkeyButtons();
            return;
        }
        e.Handled = true;
        if (key == Key.Escape)
        {
            _recordingSlot = null;
            RefreshHotkeyButtons();
            return;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        ModifierKeys mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None) return;

        var parts = new List<string>();
        if ((mods & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((mods & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((mods & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((mods & ModifierKeys.Windows) != 0) parts.Add("Win");
        parts.Add(key.ToString());
        string shortcut = string.Join("+", parts);

        UpdateHotkeySlot(_recordingSlot, shortcut);
        _recordingSlot = null;
        RefreshHotkeyButtons();
    }

    private void OnHotkeyClearClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string slot) return;
        _recordingSlot = null;
        UpdateHotkeySlot(slot, "");
        RefreshHotkeyButtons();
    }

    private void UpdateHotkeySlot(string slot, string value)
    {
        var hk = _settings.Hotkeys ?? new HotkeyConfig();
        hk = slot switch
        {
            "toggleFlyout" => hk with { ToggleFlyout = value },
            "playPause" => hk with { PlayPause = value },
            "nextTrack" => hk with { NextTrack = value },
            "switchSession" => hk with { SwitchSession = value },
            "toggleWidget" => hk with { ToggleWidget = value },
            "prevPreset" => hk with { PrevPreset = value },
            "nextPreset" => hk with { NextPreset = value },
            _ => hk
        };
        _settings = _settings with { Hotkeys = hk };
        _onApply(_settings, _presets);
    }

    public void RefreshAutoStartCheckbox()
    {
        _loading = true;
        AutoStartCheck.IsChecked = MainWindow.IsAutoStartEnabled();
        _loading = false;
    }

    private void LoadActivePresetControls()
    {
        var p = _presets.FirstOrDefault(x => x.Id == _settings.ActivePresetId) ?? _presets[0];
        ModeBox.SelectedValue = p.Mode;
        PeakHoldCheck.IsChecked = p.PeakHold;
        PeakHoldCheck.Visibility = (p.Mode == "bars" || p.Mode == "mirror-bars") ? Visibility.Visible : Visibility.Collapsed;
        ColorModeBox.SelectedValue = p.ColorMode;
        PrimaryHexBox.Text = p.CustomPrimary;
        SecondaryHexBox.Text = p.CustomSecondary;
        PrimarySwatchDot.Background = CreateFrozenBrush(VisualizerCanvas.ParseHex(p.CustomPrimary, Color.FromRgb(59, 130, 246)));
        SecondarySwatchDot.Background = CreateFrozenBrush(VisualizerCanvas.ParseHex(p.CustomSecondary, Color.FromRgb(56, 189, 248)));
        CustomColorsPanel.Visibility = p.ColorMode == "custom" ? Visibility.Visible : Visibility.Collapsed;
        BarCountSlider.Value = p.BarCount;
        BarWidthSlider.Value = Math.Clamp(p.BarWidth <= 0 ? 3.0 : p.BarWidth, 1.5, 6.0);
        BarGapSlider.Value = Math.Clamp(p.BarGap <= 0 ? 2.0 : p.BarGap, 1.0, 6.0);
        CornerRadiusSlider.Value = Math.Clamp(p.CornerRadius, 0.0, 4.0);
        SensitivitySlider.Value = p.Sensitivity;
        SmoothingSlider.Value = p.Smoothing;
    }

    private void UpdateLabels()
    {
        WidgetOpacityLabel.Text = $"Widget Opacity: {WidgetOpacitySlider.Value:F0}%";
        WidgetWidthLabel.Text = $"Widget Max Width: {WidgetWidthSlider.Value:F0} px";
        FontScaleLabel.Text = $"Text & Button Size: {FontScaleSlider.Value:F0}%";
        FlyoutOpacityLabel.Text = $"Card Opacity: {FlyoutOpacitySlider.Value:F0}%";
        FlyoutTintStrengthLabel.Text = $"Tint Strength: {FlyoutTintStrengthSlider.Value:F0}%";
        FlyoutCornerRadiusLabel.Text = $"Card Corner Radius: {FlyoutCornerRadiusSlider.Value:F0} px";
        OffsetXLabel.Text = $"X Offset: {OffsetXSlider.Value:F0} px";
        OffsetYLabel.Text = $"Y Offset: {OffsetYSlider.Value:F0} px";
        BarCountLabel.Text = $"Bands: {BarCountSlider.Value:F0}";
        BarWidthLabel.Text = $"Bar Width: {BarWidthSlider.Value:F1} px";
        BarGapLabel.Text = $"Bar Gap: {BarGapSlider.Value:F1} px";
        CornerRadiusLabel.Text = $"Corner Radius: {CornerRadiusSlider.Value:F1} px";
        SensitivityLabel.Text = $"Sensitivity: {SensitivitySlider.Value:F2}x";
        SmoothingLabel.Text = $"Smoothing: {SmoothingSlider.Value * 100:F0}%";
        UpdateTintStrengthVisibility();
    }

    private void UpdateTintStrengthVisibility()
    {
        string ft = FlyoutThemeBox.SelectedValue as string ?? _settings.FlyoutTheme;
        string aes = AestheticBox.SelectedValue as string ?? _settings.Aesthetic;
        bool show = ft == "album-tint" || (ft == "match-pill" && aes == "fluent-mica");
        FlyoutTintStrengthPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPresetSelected(object sender, EventArgs e)
    {
        if (_loading || PresetBox.SelectedValue is not string id) return;
        _loading = true;
        _settings = _settings with { ActivePresetId = id };
        LoadActivePresetControls();
        UpdateLabels();
        _loading = false;
        _onApply(_settings, _presets);
    }

    private void OnPaletteSwatchClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string pair) return;
        string[] parts = pair.Split('|');
        if (parts.Length != 2) return;

        var current = _presets.FirstOrDefault(x => x.Id == _settings.ActivePresetId);
        if (current is null) return;

        _loading = true;
        ColorModeBox.SelectedValue = "custom";
        PrimaryHexBox.Text = parts[0];
        SecondaryHexBox.Text = parts[1];
        PrimarySwatchDot.Background = CreateFrozenBrush(VisualizerCanvas.ParseHex(parts[0], Color.FromRgb(59, 130, 246)));
        SecondarySwatchDot.Background = CreateFrozenBrush(VisualizerCanvas.ParseHex(parts[1], Color.FromRgb(56, 189, 248)));
        CustomColorsPanel.Visibility = Visibility.Visible;
        _loading = false;

        var updated = current with
        {
            ColorMode = "custom",
            CustomPrimary = parts[0],
            CustomSecondary = parts[1],
        };
        _presets = _presets.Select(p => p.Id == updated.Id ? updated : p).ToList();
        _onApply(_settings, _presets);
    }

    private void OnCustomHexChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        var current = _presets.FirstOrDefault(x => x.Id == _settings.ActivePresetId);
        if (current is null) return;

        string pHex = PrimaryHexBox.Text.Trim();
        string sHex = SecondaryHexBox.Text.Trim();
        Color fallback1 = VisualizerCanvas.ParseHex(current.CustomPrimary, Color.FromRgb(59, 130, 246));
        Color fallback2 = VisualizerCanvas.ParseHex(current.CustomSecondary, Color.FromRgb(56, 189, 248));
        Color c1 = VisualizerCanvas.ParseHex(pHex, fallback1);
        Color c2 = VisualizerCanvas.ParseHex(sHex, fallback2);
        PrimarySwatchDot.Background = CreateFrozenBrush(c1);
        SecondarySwatchDot.Background = CreateFrozenBrush(c2);

        bool validPrimary = pHex.StartsWith("#") && (pHex.Length == 7 || pHex.Length == 9);
        bool validSecondary = sHex.StartsWith("#") && (sHex.Length == 7 || sHex.Length == 9);
        if (!validPrimary && !validSecondary) return;

        string nextPrimary = validPrimary ? pHex : current.CustomPrimary;
        string nextSecondary = validSecondary ? sHex : current.CustomSecondary;
        if (string.Equals(nextPrimary, current.CustomPrimary, StringComparison.OrdinalIgnoreCase)
            && string.Equals(nextSecondary, current.CustomSecondary, StringComparison.OrdinalIgnoreCase)
            && current.ColorMode == "custom")
            return;

        var updated = current with
        {
            ColorMode = "custom",
            CustomPrimary = nextPrimary,
            CustomSecondary = nextSecondary,
        };
        _presets = _presets.Select(p => p.Id == updated.Id ? updated : p).ToList();
        _onApply(_settings, _presets);
    }

    private void OnPresetTuningChanged(object sender, EventArgs e)
    {
        if (_loading) return;
        UpdateLabels();
        var current = _presets.FirstOrDefault(x => x.Id == _settings.ActivePresetId);
        if (current is null) return;

        string mode = ModeBox.SelectedValue as string ?? current.Mode;
        string colorMode = ColorModeBox.SelectedValue as string ?? current.ColorMode;
        PeakHoldCheck.Visibility = (mode == "bars" || mode == "mirror-bars") ? Visibility.Visible : Visibility.Collapsed;
        CustomColorsPanel.Visibility = colorMode == "custom" ? Visibility.Visible : Visibility.Collapsed;

        var updated = current with
        {
            Mode = mode,
            PeakHold = PeakHoldCheck.IsChecked == true,
            ColorMode = colorMode,
            BarCount = (int)Math.Round(BarCountSlider.Value),
            BarWidth = Math.Round(BarWidthSlider.Value, 1),
            BarGap = Math.Round(BarGapSlider.Value, 1),
            CornerRadius = Math.Round(CornerRadiusSlider.Value, 1),
            Sensitivity = Math.Round(SensitivitySlider.Value, 2),
            Smoothing = Math.Round(SmoothingSlider.Value, 2),
        };
        _presets = _presets.Select(p => p.Id == updated.Id ? updated : p).ToList();
        _onApply(_settings, _presets);
    }

    private void OnControlChanged(object sender, EventArgs e)
    {
        if (_loading) return;
        UpdateLabels();

        string theme = ThemeBox.SelectedValue as string ?? _settings.TaskbarTheme;
        bool wasLight = MainWindow.ResolveIsLightTheme(_settings.TaskbarTheme);
        bool nowLight = MainWindow.ResolveIsLightTheme(theme);
        if (wasLight != nowLight)
            ApplyWindowTheme(nowLight);

        bool locked = _settings.LockPosition;
        string prevSlot = _settings.DockSlot;
        string slot = locked ? prevSlot : (DockSlotBox.SelectedValue as string ?? _settings.DockSlot);
        bool switchedFromManual = !locked && prevSlot == "manual" && slot != "manual";
        bool showText = ShowTextCheck.IsChecked == true;
        ScrollTextCheck.IsEnabled = showText;

        _settings = _settings with
        {
            Aesthetic = AestheticBox.SelectedValue as string ?? _settings.Aesthetic,
            WidgetOpacity = Math.Clamp(WidgetOpacitySlider.Value / 100.0, 0.15, 1.0),
            WidgetMaxWidth = Math.Clamp(WidgetWidthSlider.Value, 160.0, 420.0),
            FontScale = Math.Clamp(FontScaleSlider.Value / 100.0, 0.85, 1.45),
            FlyoutTheme = FlyoutThemeBox.SelectedValue as string ?? _settings.FlyoutTheme,
            FlyoutOpacity = Math.Clamp(FlyoutOpacitySlider.Value / 100.0, 0.15, 1.0),
            FlyoutTintStrength = Math.Clamp(FlyoutTintStrengthSlider.Value / 100.0, 0.0, 1.0),
            FlyoutCornerRadius = Math.Clamp(FlyoutCornerRadiusSlider.Value, 6.0, 20.0),
            FlyoutCompact = FlyoutCompactCheck.IsChecked == true,
            ShowFlyoutVolume = ShowFlyoutVolumeCheck.IsChecked == true,
            ShowFlyoutOutput = ShowFlyoutOutputCheck.IsChecked == true,
            DockSlot = slot,
            DockMode = locked ? _settings.DockMode : (slot == "above-taskbar" ? "above-taskbar" : "on-taskbar"),
            TargetMonitor = locked ? _settings.TargetMonitor : (TargetMonitorBox.SelectedValue as string ?? _settings.TargetMonitor),
            TaskbarHostMode = HostModeBox.SelectedValue as string ?? _settings.TaskbarHostMode,
            CustomLeft = switchedFromManual ? null : _settings.CustomLeft,
            CustomTop = switchedFromManual ? null : _settings.CustomTop,
            CustomTopOffset = switchedFromManual ? null : _settings.CustomTopOffset,
            TaskbarTheme = theme,
            ScrollAction = ScrollActionBox.SelectedValue as string ?? _settings.ScrollAction,
            RightClickAction = RightClickActionBox.SelectedValue as string ?? _settings.RightClickAction,
            DoubleClickAction = DoubleClickActionBox.SelectedValue as string ?? _settings.DoubleClickAction,
            OffsetX = locked ? _settings.OffsetX : OffsetXSlider.Value,
            OffsetY = locked ? _settings.OffsetY : OffsetYSlider.Value,
            ShowTrackText = showText,
            ScrollLongTitles = ScrollTextCheck.IsChecked == true,
            ShowControlsInline = ShowInlineCheck.IsChecked == true,
            BeatEdgeGlow = BeatEdgeGlowCheck.IsChecked == true,
            ShowTaskbarProgress = ShowTaskbarProgressCheck.IsChecked == true,
            HideWhenNoMedia = HideWhenNoMediaCheck.IsChecked == true,
            LockPosition = locked,
            AutoHideWithTaskbar = AutoHideCheck.IsChecked == true,
            FilterMode = FilterBox.SelectedValue as string ?? _settings.FilterMode,
            TrayMenu = new TrayMenuConfig
            {
                ShowPreset = TrayPresetCheck.IsChecked == true,
                ShowCopyTrack = TrayCopyTrackCheck.IsChecked == true,
                ShowFilter = TrayFilterCheck.IsChecked == true,
                ShowDock = TrayDockCheck.IsChecked == true,
                ShowHostMode = TrayHostModeCheck.IsChecked == true,
                ShowAutoStart = TrayAutoStartCheck.IsChecked == true,
                ShowResetPosition = TrayResetPosCheck.IsChecked == true,
            },
            Performance = _settings.Performance with
            {
                TargetFps = FpsBox.SelectedValue is int fps ? fps : _settings.Performance.TargetFps,
                SleepOnPause = SleepPauseCheck.IsChecked == true,
                SleepOnSilence = SleepSilenceCheck.IsChecked == true,
                HideOnFullscreen = HideFullscreenCheck.IsChecked == true,
                LowGpuFlatMode = LowGpuCheck.IsChecked == true,
                BatterySaverEco = BatteryEcoCheck.IsChecked == true,
            }
        };

        _onApply(_settings, _presets);
    }

    private void UpdatePositionControlsEnabled()
    {
        bool unlocked = LockPositionCheck.IsChecked != true;
        DockSlotBox.IsEnabled = unlocked;
        TargetMonitorBox.IsEnabled = unlocked;
        OffsetXSlider.IsEnabled = unlocked;
        OffsetYSlider.IsEnabled = unlocked;
    }

    private void OnLockPositionChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool locked = LockPositionCheck.IsChecked == true;
        UpdatePositionControlsEnabled();
        _settings = _settings with { LockPosition = locked };
        _onApply(_settings, _presets);
    }

    private void OnAutoStartChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool desired = AutoStartCheck.IsChecked == true;
        if (!MainWindow.SetAutoStartEnabled(desired) && desired)
        {
            _loading = true;
            AutoStartCheck.IsChecked = false;
            _loading = false;
            return;
        }
        _onApply(_settings, _presets);
    }

    private void OnResetPositionClick(object sender, RoutedEventArgs e)
    {
        _loading = true;
        OffsetXSlider.Value = 0;
        OffsetYSlider.Value = 0;
        string nextSlot = _settings.DockSlot == "manual" ? "auto" : _settings.DockSlot;
        DockSlotBox.SelectedValue = nextSlot;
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
        UpdatePositionControlsEnabled();
        UpdateLabels();
        _loading = false;
        _onApply(_settings, _presets);
    }

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            this,
            "Reset all PulseBar settings and presets back to factory defaults?",
            "Reset Defaults",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);
        if (result != MessageBoxResult.Yes) return;

        _loading = true;
        var (defaults, defaultPresets) = _onResetDefaults();
        _settings = defaults;
        _presets = defaultPresets.ToList();
        ApplyWindowTheme(MainWindow.ResolveIsLightTheme(_settings.TaskbarTheme));
        LoadControlsFromState();
        _loading = false;
    }

    public void SetHostStatus(string status)
    {
        if (HostStatusText is not null)
            HostStatusText.Text = $"Host: {status}";
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppLog.LogDir);
            Process.Start(new ProcessStartInfo { FileName = AppLog.LogDir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.WriteError("OpenDataFolder", ex);
        }
    }

    private static readonly JsonSerializerOptions BackupWriteJsonOpts = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions BackupReadJsonOpts = new() { AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip };

    private sealed record BackupBundle(
        [property: System.Text.Json.Serialization.JsonPropertyName("version")] string Version,
        [property: System.Text.Json.Serialization.JsonPropertyName("settings")] WidgetSettings Settings,
        [property: System.Text.Json.Serialization.JsonPropertyName("presets")] List<VisualizerPreset> Presets);

    private void OnExportSettingsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new SaveFileDialog
            {
                Title = "Export PulseBar Backup",
                Filter = "PulseBar Backup (*.json)|*.json",
                FileName = $"pulsebar-backup-{DateTime.Now:yyyyMMdd}.json",
            };
            if (dlg.ShowDialog(this) != true) return;
            var bundle = new BackupBundle("2.0.1", _settings, _presets);
            string json = JsonSerializer.Serialize(bundle, BackupWriteJsonOpts);
            File.WriteAllText(dlg.FileName, json);
            MessageBox.Show(this, "Settings and presets exported successfully.", "PulseBar Backup", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppLog.WriteError("ExportSettings", ex);
            MessageBox.Show(this, $"Could not export backup: {ex.Message}", "PulseBar Backup", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnImportSettingsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new OpenFileDialog
            {
                Title = "Import PulseBar Backup",
                Filter = "PulseBar Backup (*.json)|*.json",
            };
            if (dlg.ShowDialog(this) != true) return;
            string json = File.ReadAllText(dlg.FileName);
            var bundle = JsonSerializer.Deserialize<BackupBundle>(json, BackupReadJsonOpts);
            if (bundle?.Settings is null)
            {
                MessageBox.Show(this, "Selected file is not a valid PulseBar backup.", "PulseBar Backup", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var confirm = MessageBox.Show(
                this,
                "Replace your current PulseBar settings and presets with this backup?",
                "Import Backup",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;

            var cleanPresets = bundle.Presets?
                .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Id))
                .Select(p => p with
                {
                    BarCount = Math.Clamp(p.BarCount <= 0 ? 16 : p.BarCount, 4, 48),
                    BarWidth = Math.Clamp(double.IsFinite(p.BarWidth) && p.BarWidth > 0 ? p.BarWidth : 3, 1.5, 10),
                    BarGap = Math.Clamp(double.IsFinite(p.BarGap) && p.BarGap >= 0 ? p.BarGap : 2, 0, 8),
                    Sensitivity = Math.Clamp(double.IsFinite(p.Sensitivity) && p.Sensitivity > 0 ? p.Sensitivity : 1.15, 0.3, 3.0),
                    Smoothing = Math.Clamp(double.IsFinite(p.Smoothing) ? p.Smoothing : 0.72, 0.15, 0.95),
                })
                .ToList();
            if (cleanPresets is { Count: > 0 })
                _presets = cleanPresets;

            string importedTheme = (bundle.Settings.FlyoutTheme ?? "translucent").Trim().ToLowerInvariant() switch
            {
                "acrylic" => "album-tint",
                "solid" => "obsidian",
                "auto" => "translucent",
                "album-tint" or "clear-frost" or "obsidian" or "translucent" or "match-pill" => bundle.Settings.FlyoutTheme!.Trim().ToLowerInvariant(),
                _ => "translucent",
            };
            string activePresetId = _presets.Any(p => p.Id == bundle.Settings.ActivePresetId)
                ? bundle.Settings.ActivePresetId
                : (_presets.Count > 0 ? _presets[0].Id : "fluent-spectrum");
            double wOpacity = double.IsFinite(bundle.Settings.WidgetOpacity) && bundle.Settings.WidgetOpacity > 0
                ? Math.Clamp(bundle.Settings.WidgetOpacity, 0.15, 1.0)
                : 0.7;
            double fOpacity = double.IsFinite(bundle.Settings.FlyoutOpacity) && bundle.Settings.FlyoutOpacity > 0
                ? Math.Clamp(bundle.Settings.FlyoutOpacity, 0.15, 1.0)
                : 0.48;
            double fTint = double.IsFinite(bundle.Settings.FlyoutTintStrength)
                ? Math.Clamp(bundle.Settings.FlyoutTintStrength, 0.0, 1.0)
                : 0.60;
            double fScale = double.IsFinite(bundle.Settings.FontScale) && bundle.Settings.FontScale > 0
                ? Math.Clamp(bundle.Settings.FontScale, 0.85, 1.45)
                : 1.0;
            double maxW = double.IsFinite(bundle.Settings.WidgetMaxWidth) && bundle.Settings.WidgetMaxWidth > 0
                ? Math.Clamp(bundle.Settings.WidgetMaxWidth, 160.0, 420.0)
                : 250.0;
            double flyoutR = double.IsFinite(bundle.Settings.FlyoutCornerRadius) && bundle.Settings.FlyoutCornerRadius > 0
                ? Math.Clamp(bundle.Settings.FlyoutCornerRadius, 6.0, 20.0)
                : 10.0;

            _loading = true;
            _settings = bundle.Settings with
            {
                ActivePresetId = activePresetId,
                FlyoutTheme = importedTheme,
                WidgetOpacity = wOpacity,
                FlyoutOpacity = fOpacity,
                FlyoutTintStrength = fTint,
                FontScale = fScale,
                WidgetMaxWidth = maxW,
                FlyoutCornerRadius = flyoutR,
                Performance = bundle.Settings.Performance ?? new PerformanceConfig(),
                TrayMenu = bundle.Settings.TrayMenu ?? new TrayMenuConfig(),
                Hotkeys = bundle.Settings.Hotkeys ?? new HotkeyConfig(),
                AppRules = bundle.Settings.AppRules?.Where(r => r is not null && !string.IsNullOrWhiteSpace(r.AppId)).ToList() ?? [],
            };
            ApplyWindowTheme(MainWindow.ResolveIsLightTheme(_settings.TaskbarTheme));
            LoadControlsFromState();
            _loading = false;
            _onApply(_settings, _presets);
        }
        catch (Exception ex)
        {
            AppLog.WriteError("ImportSettings", ex);
            MessageBox.Show(this, $"Could not import backup: {ex.Message}", "PulseBar Backup", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnCopyDiagnosticsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            string report = _buildDiagnostics?.Invoke() ?? $"PulseBar Diagnostics{Environment.NewLine}OS: {Environment.OSVersion}";
            Clipboard.SetText(report);
            CopyDiagButton.Content = "Copied!";
            if (_diagResetTimer is null)
            {
                _diagResetTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                _diagResetTimer.Tick += (_, _) =>
                {
                    _diagResetTimer.Stop();
                    CopyDiagButton.Content = "Diagnostics";
                };
            }
            _diagResetTimer.Stop();
            _diagResetTimer.Start();
        }
        catch (Exception ex)
        {
            AppLog.WriteError("CopyDiagnostics", ex);
        }
    }
}
