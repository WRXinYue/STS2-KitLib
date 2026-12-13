using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using KitLib.Abstractions.Host;
using KitLib.Host;

namespace KitLib.Settings;

/// <summary>
/// Loads and saves <see cref="KitLibSettings"/> to <c>settings.json</c> in the KitLib user-data directory.
/// </summary>
public static class SettingsStore {
    private static readonly JsonSerializerOptions JsonOpts = new() {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static string FilePath => DataPaths.SettingsFile;

    public static KitLibSettings Current { get; private set; } = new();

    public static void Load() {
        for (int attempt = 0; attempt < 3; attempt++) {
            try {
                if (!File.Exists(FilePath)) {
                    Current = new KitLibSettings { RailIntroDismissed = false };
                    EnsureSatelliteModuleToggles();
                    ApplyNormalRunModeFromSettings();
                    Save();
                    return;
                }
                var json = ReadSharedText(FilePath);
                Current = JsonSerializer.Deserialize<KitLibSettings>(json, JsonOpts) ?? new();
                ApplyHotkeyDefaults();
                EnsureSatelliteModuleToggles();
                ApplyNormalRunModeFromSettings();
                return;
            }
            catch (IOException) when (attempt < 2) {
                System.Threading.Thread.Sleep(40);
            }
            catch (Exception ex) {
                MainFile.Logger.Warn($"SettingsStore load failed: {ex.Message}");
                Current = new();
                ApplyNormalRunModeFromSettings();
                return;
            }
        }
    }

    public static void SetMultiplayerCheatOptIn(bool enabled) {
        Current.MultiplayerCheatOptIn = enabled;
        KitLibCheatApi.SetMultiplayerCheatOptIn?.Invoke(enabled);
        Save();
    }

    public static void SetMinimalHud(bool enabled) {
        Current.MinimalHud = enabled;
        Save();
        KitLibHudOps.ApplyMinimalHud?.Invoke(enabled);
    }

    public static void SetNormalRunMode(NormalRunMode mode) {
        Current.NormalRunMode = mode.ToString();
        KitLibState.NormalRunMode = mode;
        Save();
    }

    public static RailOpenMode GetRailOpenMode() => ParseRailOpenMode(Current.RailOpenMode);

    public static void SetRailOpenMode(RailOpenMode mode) {
        Current.RailOpenMode = mode.ToString();
        Save();
    }

    static RailOpenMode ParseRailOpenMode(string? value) {
        if (Enum.TryParse(value, ignoreCase: true, out RailOpenMode mode))
            return mode;
        return RailOpenMode.HoverButton;
    }

    public static CombatRingMetric GetCombatRingMetric() {
        if (Enum.TryParse(Current.CombatRingMetric, ignoreCase: true, out CombatRingMetric metric))
            return metric;
        return CombatRingMetric.Damage;
    }

    public static void SetCombatRingMetric(CombatRingMetric metric) {
        Current.CombatRingMetric = metric.ToString();
        Save();
    }

    /// <summary>Metrics the single-player rings list, rebuilt in enum order so rows never shuffle.</summary>
    public static List<CombatRingMetric> GetCombatRingMetrics() {
        var enabled = new HashSet<CombatRingMetric>();
        foreach (string name in Current.CombatRingMetrics.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            if (Enum.TryParse(name, ignoreCase: true, out CombatRingMetric metric))
                enabled.Add(metric);
        }

        var listed = new List<CombatRingMetric>();
        foreach (CombatRingMetric metric in Enum.GetValues<CombatRingMetric>()) {
            if (enabled.Contains(metric))
                listed.Add(metric);
        }
        return listed;
    }

    public static bool IsCombatRingMetricEnabled(CombatRingMetric metric) =>
        GetCombatRingMetrics().Contains(metric);

    /// <summary>Turns one metric on or off for the single-player rings.</summary>
    public static void SetCombatRingMetricEnabled(CombatRingMetric metric, bool enabled) {
        var metrics = GetCombatRingMetrics();
        if (enabled) {
            if (!metrics.Contains(metric))
                metrics.Add(metric);
        }
        else {
            metrics.RemoveAll(m => m == metric);
        }

        metrics.Sort();
        Current.CombatRingMetrics = string.Join(",", metrics);
        Save();
    }

    public static void SetPerfHudEnabled(bool enabled) {
        Current.PerfHudEnabled = enabled;
        Save();
        KitLibHost.NotifyPerfHudEnabledChanged?.Invoke();
        KitLibHost.SyncPerfHudOverlay?.Invoke();
    }

    public static void SetPerfHudTraceToFile(bool enabled) {
        Current.PerfHudTraceToFile = enabled;
        Save();
    }

    public static void SetCardBrowserPerfLoggingEnabled(bool enabled) {
        Current.CardBrowserPerfLoggingEnabled = enabled;
        Save();
    }

    public static void SetModPanelDiagnosticMode(bool enabled) {
        Current.ModPanelDiagnosticMode = enabled;
        Save();
    }

    public static void SetLaunchKitlogOnStartup(bool enabled) {
        Current.LaunchKitlogOnStartup = enabled;
        Save();
    }

    public static IReadOnlyDictionary<string, bool> GetResolvedSatelliteModulesEnabled() =>
        SatelliteModuleLoadPolicy.ResolveEnabled(Current.SatelliteModulesEnabled);

    public static void SetSatelliteModuleEnabled(string moduleId, bool enabled) {
        if (!SatelliteModuleLoadPolicy.IsToggleable(moduleId))
            return;

        var toggles = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var module in SatelliteModuleLoadPolicy.Modules.Where(m => !m.AlwaysOn)) {
            toggles[module.Id] = Current.SatelliteModulesEnabled.TryGetValue(module.Id, out var on) && on;
        }

        SatelliteModuleLoadPolicy.ApplyDependencyRulesToToggles(toggles, moduleId, enabled);
        Current.SatelliteModulesEnabled = toggles;
        Save();
    }

    public static void SetHotkeysEnabled(bool enabled) {
        Current.HotkeysEnabled = enabled;
        Save();
    }

    public static HotkeyBinding GetHotkeyBinding(string actionId) =>
        Current.GetHotkey(actionId).Clone();

    public static string? TrySetHotkeyBinding(string actionId, HotkeyBinding binding) {
        var reason = HotkeyBinding.ValidateForAssign(actionId, binding, Current);
        if (reason != null)
            return reason;
        Current.SetHotkey(actionId, binding);
        Save();
        return null;
    }

    public static void ResetHotkeys() {
        HotkeyDefaults.ApplyTo(Current);
        RailTabHotkeyDefaults.ResetAll(Current);
        Save();
    }

    public static void SetCombatStatsMonsterIntentOverlayEnabled(bool enabled) {
        Current.CombatStatsMonsterIntentOverlayEnabled = enabled;
        Save();
    }

    public static void SetCombatStatsMonsterIntentOverlayPosition(float x, float y) {
        if (KitLibHost.IsDualInstanceActive?.Invoke() == true) {
            KitLibInstance.SessionOverlay.MonsterIntentOverlayPosX = x;
            KitLibInstance.SessionOverlay.MonsterIntentOverlayPosY = y;
            return;
        }
        Current.CombatStatsMonsterIntentOverlayPosX = x;
        Current.CombatStatsMonsterIntentOverlayPosY = y;
        Save();
    }

    public static (float? X, float? Y) GetCombatStatsMonsterIntentOverlayPosition() {
        if (KitLibHost.IsDualInstanceActive?.Invoke() == true)
            return (KitLibInstance.SessionOverlay.MonsterIntentOverlayPosX,
                KitLibInstance.SessionOverlay.MonsterIntentOverlayPosY);
        return (Current.CombatStatsMonsterIntentOverlayPosX, Current.CombatStatsMonsterIntentOverlayPosY);
    }

    public static bool ShouldShowRailIntroHint()
        => Current.RailIntroDismissed == false;

    public static void MarkRailIntroDismissed() {
        if (Current.RailIntroDismissed == true)
            return;
        Current.RailIntroDismissed = true;
        Save();
    }

    /// <summary>True while the player has not dismissed the welcome card at this version.</summary>
    public static bool ShouldShowWelcomeCard(int version)
        => Current.WelcomeCardSeenVersion < version;

    public static void MarkWelcomeCardSeen(int version) {
        if (Current.WelcomeCardSeenVersion >= version)
            return;
        Current.WelcomeCardSeenVersion = version;
        Save();
    }

    /// <summary>True while the first-run main-menu hint has not been shown at this version.</summary>
    public static bool ShouldShowFirstRunTip(int version)
        => Current.FirstRunTipSeenVersion < version;

    public static void MarkFirstRunTipSeen(int version) {
        if (Current.FirstRunTipSeenVersion >= version)
            return;
        Current.FirstRunTipSeenVersion = version;
        Current.FirstRunTipStep = 0;
        Save();
    }

    /// <summary>Step of the first-run walkthrough to show, 0-based; past the last step once it has been seen.</summary>
    public static int FirstRunTipStep => Current.FirstRunTipStep;

    /// <summary>Persists the walkthrough step so leaving the menu mid-tutorial resumes where it stopped.</summary>
    public static void SetFirstRunTipStep(int step) {
        if (Current.FirstRunTipStep == step)
            return;
        Current.FirstRunTipStep = step;
        Save();
    }

    private static void ApplyNormalRunModeFromSettings() {
        KitLibState.NormalRunMode = ParseNormalRunMode(Current.NormalRunMode);
    }

    private static NormalRunMode ParseNormalRunMode(string? value) {
        if (Enum.TryParse(value, ignoreCase: true, out NormalRunMode mode))
            return mode;
        return NormalRunMode.DevPanel;
    }

    private static void EnsureSatelliteModuleToggles() {
        MigrateLegacyPanelToggle();
        var defaults = SatelliteModuleLoadPolicy.GetDefaultToggles();
        if (Current.SatelliteModulesEnabled.Count == 0) {
            Current.SatelliteModulesEnabled = new Dictionary<string, bool>(defaults, StringComparer.OrdinalIgnoreCase);
            return;
        }

        foreach (var (moduleId, enabled) in defaults) {
            if (!Current.SatelliteModulesEnabled.ContainsKey(moduleId))
                Current.SatelliteModulesEnabled[moduleId] = enabled;
        }
    }

    /// <summary>Carry a stored <c>KitLib.Panel</c> toggle over to its renamed <c>KitLib.Hud</c> module.</summary>
    private static void MigrateLegacyPanelToggle() {
        if (!Current.SatelliteModulesEnabled.Remove(KitLibModuleIds.LegacyPanel, out var legacy))
            return;
        if (!Current.SatelliteModulesEnabled.ContainsKey(KitLibModuleIds.Hud))
            Current.SatelliteModulesEnabled[KitLibModuleIds.Hud] = legacy;
    }

    private static void ApplyHotkeyDefaults() {
        if (Current.HotkeyOpenModPanel.KeyCode == 0)
            Current.HotkeyOpenModPanel = HotkeyDefaults.OpenModPanel.Clone();
        if (Current.HotkeyToggleRail.KeyCode == 0)
            Current.HotkeyToggleRail = HotkeyDefaults.ToggleRail.Clone();
        // One-time migration: the legacy rail toggle was Ctrl+Shift+D; upgrade a still-stored
        // old default to the new Ctrl+B default without clobbering genuine user rebinds.
        else if (Current.HotkeyToggleRail.EqualsBinding(HotkeyBinding.Of(Godot.Key.D, ctrl: true, shift: true)))
            Current.HotkeyToggleRail = HotkeyDefaults.ToggleRail.Clone();
        if (Current.HotkeyClosePanel.KeyCode == 0)
            Current.HotkeyClosePanel = HotkeyDefaults.ClosePanel.Clone();
        if (Current.HotkeyNextTab.KeyCode == 0)
            Current.HotkeyNextTab = HotkeyDefaults.NextTab.Clone();
        if (Current.HotkeyPrevTab.KeyCode == 0)
            Current.HotkeyPrevTab = HotkeyDefaults.PrevTab.Clone();
        if (Current.HotkeyLockRail.KeyCode == 0)
            Current.HotkeyLockRail = HotkeyDefaults.LockRail.Clone();
        if (Current.HotkeyQuickSave.KeyCode == 0)
            Current.HotkeyQuickSave = HotkeyDefaults.QuickSave.Clone();
        if (Current.HotkeyQuickLoad.KeyCode == 0)
            Current.HotkeyQuickLoad = HotkeyDefaults.QuickLoad.Clone();
        if (Current.HotkeyQuickReplayCombat.KeyCode == 0)
            Current.HotkeyQuickReplayCombat = HotkeyDefaults.QuickReplayCombat.Clone();
        if (Current.HotkeyQuickReplayTurn.KeyCode == 0)
            Current.HotkeyQuickReplayTurn = HotkeyDefaults.QuickReplayTurn.Clone();
        if (Current.HotkeyTogglePerfHud.KeyCode == 0)
            Current.HotkeyTogglePerfHud = HotkeyDefaults.TogglePerfHud.Clone();
        RailTabHotkeyDefaults.ApplyMissingTo(Current);
    }

    public static void SetShowHiddenCards(bool enabled) {
        Current.ShowHiddenCards = enabled;
        Save();
    }

    public static void SetAutoBackupProgressOnModChange(bool enabled) {
        Current.AutoBackupProgressOnModChange = enabled;
        Save();
    }

    public static void SetWarnOnRemovedModProgressResidue(bool enabled) {
        Current.WarnOnRemovedModProgressResidue = enabled;
        Save();
    }

    public static void SetPromptOnModCharacterProgressLoss(bool enabled) {
        Current.PromptOnModCharacterProgressLoss = enabled;
        Save();
    }

    public static void Save() {
        for (int attempt = 0; attempt < 3; attempt++) {
            try {
                var dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Current, JsonOpts));
                File.Move(tmp, FilePath, overwrite: true);
                return;
            }
            catch (IOException) when (attempt < 2) {
                System.Threading.Thread.Sleep(40);
            }
            catch (Exception ex) {
                MainFile.Logger.Warn($"SettingsStore save failed: {ex.Message}");
                return;
            }
        }
    }

    private static string ReadSharedText(string path) {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
