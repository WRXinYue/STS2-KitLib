using System;
using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace KitLib.UI;

internal static partial class LogViewerUI {
    internal static void ShowTouchLogs(Node parent, Action close, bool expandExport, bool showCombat = false) {
        var (root, content) = HudTouchSheet.Create(parent, RootName, close);
        if (parent is NGlobalUi globalUi) {
            root.TreeExiting += () => Callable.From(() => {
                if (GodotObject.IsInstanceValid(globalUi) && globalUi.IsInsideTree()) {
                    LogCollector.SyncLogViewerOpen(globalUi);
                    DevPanelUI.RefreshRailHintPresentation();
                }
            }).CallDeferred();
        }
        var tabs = new HBoxContainer { Visible = showCombat };
        content.AddChild(tabs);

        var logs = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        content.AddChild(logs);
        var exportButton = BuildPanel(logs, root, close, compact: true);
        var export = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, Visible = false };
        content.AddChild(export);
        var back = BuildLogExportExtensionBackHeader(export);
        var scroll = new ScrollContainer {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        export.AddChild(scroll);
        var form = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(form);
        FeedbackReportUI.BuildContent(form, compact: true);

        void ShowExport(bool enabled) {
            tabs.Visible = showCombat && !enabled;
            logs.Visible = !enabled;
            export.Visible = enabled;
        }
        exportButton.Pressed += () => ShowExport(true);
        back.Pressed += () => ShowExport(false);
        if (showCombat) {
            var combat = new VBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, Visible = false };
            content.AddChild(combat);
            CombatStatsUI.Attach(combat);
            var logsTab = DevPanelUI.CreateFilterChip(I18N.T("floatingLogCombat.tab.logs", "Logs"), true);
            var combatTab = DevPanelUI.CreateFilterChip(I18N.T("floatingLogCombat.tab.combat", "Combat"), false);
            foreach (var tab in new[] { logsTab, combatTab }) {
                tab.CustomMinimumSize = new Vector2(0, 40);
                tabs.AddChild(tab);
            }
            void SelectTab(bool showLogs) {
                logs.Visible = showLogs;
                combat.Visible = !showLogs;
                logsTab.SetPressedNoSignal(showLogs);
                combatTab.SetPressedNoSignal(!showLogs);
            }
            logsTab.Pressed += () => SelectTab(true);
            combatTab.Pressed += () => SelectTab(false);
        }
        if (expandExport)
            ShowExport(true);
    }
}
