using Godot;
using KitLib;
using KitLib.Abstractions.Host;
using KitLib.Abstractions.Modding;
using KitLib.Host;
using KitLib.Settings;
using KitLib.UI;
using MegaCrit.Sts2.addons.mega_text;

namespace KitLib.Integration;

internal static class KitLibNativeModSettingsBootstrap {
    internal static void RegisterKitLibPages() {
        var modId = KitLibModuleIds.Core;
        KitLibModSettingsRegistry.Register(new KitLibModSettingsPageRegistration {
            ModId = modId,
            PageId = "general",
            TitleKey = "modpanel.kitlib.page.general",
            Title = "General",
            SortOrder = 0,
            BuildBody = BuildGeneralPage,
        });
        KitLibModSettingsRegistry.Register(new KitLibModSettingsPageRegistration {
            ModId = modId,
            PageId = "modules",
            TitleKey = "modpanel.kitlib.page.modules",
            Title = "Modules",
            SortOrder = 1,
            BuildBody = KitLibSatelliteModuleSettingsUi.BuildPage,
        });
        KitLibModSettingsRegistry.Register(new KitLibModSettingsPageRegistration {
            ModId = modId,
            PageId = "progressGuard",
            TitleKey = "modpanel.kitlib.page.progressGuard",
            Title = "Progress protection",
            SortOrder = 5,
            BuildBody = BuildProgressGuardPage,
        });
        KitLibModSettingsRegistry.Register(new KitLibModSettingsPageRegistration {
            ModId = modId,
            PageId = "performance",
            TitleKey = "modpanel.kitlib.page.performance",
            Title = "Performance",
            SortOrder = 10,
            BuildBody = BuildPerformancePage,
        });
        KitLibModSettingsRegistry.Register(new KitLibModSettingsPageRegistration {
            ModId = modId,
            PageId = "hotkeys",
            TitleKey = "modpanel.kitlib.page.hotkeys",
            Title = "Hotkeys",
            SortOrder = 20,
            BuildBody = BuildHotkeysPage,
        });
    }

    static Control BuildGeneralPage() {
        var stack = CreatePageStack();
        stack.AddChild(KitLibNativeModSettingsUi.CreateAccentColorRow());
        stack.AddChild(KitLibNativeModSettingsUi.CreateNormalRunModeRow());
        stack.AddChild(KitLibNativeModSettingsUi.CreateBoolToggle(
            I18N.T("modpanel.kitlib.minimalHud", "Minimal HUD"),
            I18N.T("modpanel.kitlib.minimalHud.desc",
                "Hide the frame, sidebar, top notifications and combat rings. Open commands with / or Ctrl/⌘ K."),
            () => SettingsStore.Current.MinimalHud,
            SettingsStore.SetMinimalHud));
        stack.AddChild(KitLibNativeModSettingsUi.CreateBoolToggle(
            I18N.T("modpanel.kitlib.diagnosticMode", "Mod panel diagnostic mode"),
            I18N.T("modpanel.kitlib.diagnosticMode.desc",
                "Log [ModPanelPerf] timings and verbose sidebar diagnostics to the main log."),
            () => SettingsStore.Current.ModPanelDiagnosticMode,
            SettingsStore.SetModPanelDiagnosticMode));
        stack.AddChild(KitLibNativeModSettingsUi.CreateBoolToggle(
            I18N.T("settings.launchKitlogOnStartup", "Auto-open developer console on startup"),
            I18N.T("settings.launchKitlogOnStartup.desc",
                "When KitLib loads, open the developer console in your browser if no tab is already connected (http://127.0.0.1:9878/#/logs). Requires KitLib.Dev."),
            () => SettingsStore.Current.LaunchKitlogOnStartup,
            SettingsStore.SetLaunchKitlogOnStartup));
        stack.AddChild(KitLibNativeModSettingsUi.CreateBoolToggle(
            I18N.T("modpanel.kitlib.multiplayerCheatOptIn", "Multiplayer cheat opt-in"),
            I18N.T("modpanel.kitlib.multiplayerCheatOptIn.desc",
                "Allow KitLib cheat tools during multiplayer runs. Required for pseudo co-op and dual-instance LAN testing."),
            () => SettingsStore.Current.MultiplayerCheatOptIn,
            SettingsStore.SetMultiplayerCheatOptIn));
        return stack;
    }

    static Control BuildPerformancePage() {
        var stack = CreatePageStack();
        stack.AddChild(KitLibNativeModSettingsUi.CreateBoolToggle(
            I18N.T("perfHud.enabled", "Performance overlay"),
            I18N.T("perfHud.enabled.desc",
                "Text diagnostics. Use Ctrl+Shift+P on macOS or F3 elsewhere. Type /debug detail for details."),
            () => SettingsStore.Current.PerfHudEnabled,
            SettingsStore.SetPerfHudEnabled));
        stack.AddChild(KitLibNativeModSettingsUi.CreateBoolToggle(
            I18N.T("perfHud.traceToFile", "Write perf trace to file"),
            I18N.T("perfHud.traceToFile.desc",
                "Append CSV lines to mod_data/KitLib/perf-trace.log when transitions or frame spikes are logged."),
            () => SettingsStore.Current.PerfHudTraceToFile,
            SettingsStore.SetPerfHudTraceToFile));
        stack.AddChild(KitLibNativeModSettingsUi.CreateBoolToggle(
            I18N.T("cardBrowser.perfLogging", "Card browser / rail switch perf logging"),
            I18N.T("cardBrowser.perfLogging.desc",
                "Log [CardBrowserPerf] and [RailSwitchPerf] timings to the main log while using Dev Mode panels."),
            () => SettingsStore.Current.CardBrowserPerfLoggingEnabled,
            SettingsStore.SetCardBrowserPerfLoggingEnabled));
        return stack;
    }

    static Control BuildHotkeysPage() {
        var stack = CreatePageStack();
        stack.AddChild(KitLibHotkeySettingsUi.BuildSection());
        return stack;
    }

    static Control BuildProgressGuardPage() {
        var built = KitLibPanelUiOps.BuildProgressGuardModSettingsPage?.Invoke(ModPanelUI.TryGetOverlayHost());
        if (built is Control control)
            return control;
        return CreateUnavailablePage(
            I18N.T("modpanel.kitlib.progressGuard.unavailable",
                "Progress protection requires the KitLib.Hud module."));
    }

    static MegaRichTextLabel CreateUnavailablePage(string message) {
        var label = new MegaRichTextLabel {
            BbcodeEnabled = false,
            FitContent = true,
            ScrollActive = false,
            Text = message,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        label.AddThemeFontSizeOverride("normal_font_size", 14);
        ModPanelUI.ApplyMegaRichTextFontOverrides(label);
        return label;
    }

    internal static string ResolvePageTitle(KitLibModSettingsPageRegistration page) =>
        KitLibModSettingsRegistry.ResolveTitle(page, I18N.T);

    static VBoxContainer CreatePageStack() =>
        (VBoxContainer)KitLibModSettingsUiBuilders.CreatePageStack();
}
