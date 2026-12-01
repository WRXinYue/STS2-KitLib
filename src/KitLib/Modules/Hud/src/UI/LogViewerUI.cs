using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using KitLib;
using KitLib.Icons;
using KitLib.Modding;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace KitLib.UI;

/// <summary>
/// Log viewer spliced to the DevMode rail (fixed-width browser panel + backdrop, same pattern as Console).
/// Filters live in a left scroll sidebar (level, text, mod source, suppress rules); log center; stats + pie on the right.
/// </summary>
internal static partial class LogViewerUI {
    private const string RootName = "KitLibLogViewer";
    private const float PanelW = 880f;
    private const float LogExportExtWidth = 300f;
    private const float FilterSideMinW = 216f;
    private const float StatsSideMinW = 164f;

    private static Label CreateLogFilterSectionHeading(string i18nKey, string fallback) {
        var l = new Label { Text = I18N.T(i18nKey, fallback) };
        l.AddThemeFontSizeOverride("font_size", 10);
        l.AddThemeColorOverride("font_color", KitLibTheme.Subtle);
        return l;
    }

    public static void ShowOnMainMenu(NMainMenu mainMenu, bool expandLogExport = false) {
        var parent = mainMenu.GetTree().Root;
        HideAnywhere();
        Action close = HideAnywhere;
        LogCollector.AcknowledgeAlerts();
        LogCollector.RefreshFileSnapshot();
        if (HudTouchSheet.IsMobile) {
            ShowTouchLogs(parent, close, expandLogExport);
            return;
        }
        var (root, vbox, mainPanel) = DevMainMenuOverlay.CreateWithPanel(
            parent, RootName, PanelW, close, contentSeparation: 8);
        var exportBtn = BuildPanel(vbox, root, close);
        WireMainMenuLogExportExtension(root, mainPanel, exportBtn, expandLogExport);
    }

    internal static Button BuildPanel(
        VBoxContainer vbox,
        Control root,
        Action onClose,
        Action<LogSourcePieChart>? capturePieChart = null,
        bool compact = false,
        Button? windowMode = null) {
        bool external = windowMode != null;
        var theme = ThemeManager.Current;
        bool light = !ThemeManager.IsDarkMode;
        // ── Header ──
        var (exportBtn, clearBtn, header) = BuildHeader(vbox, onClose, compact, windowMode);

        // ── Level / search / rule chips (wired below; placed in filter sidebar) ──
        var chipAll = DevPanelUI.CreateFilterChip(I18N.T("log.filter.all", "All"), active: true);
        var chipInfo = DevPanelUI.CreateFilterChip(I18N.T("log.filter.info", "≥ Info"), active: false);
        var chipWarn = DevPanelUI.CreateFilterChip(I18N.T("log.filter.warn", "≥ Warn"), active: false);
        var chipError = DevPanelUI.CreateFilterChip(I18N.T("log.filter.error", "Error"), active: false);

        var (searchRow, searchInput) = DevPanelUI.CreateSearchRow(I18N.T("log.search", "Filter text..."));
        searchRow.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;

        var ruleChips = new Button[LogSuppressor.BuiltInRules.Length];
        for (int i = 0; i < LogSuppressor.BuiltInRules.Length; i++) {
            var rule = LogSuppressor.BuiltInRules[i];
            var chip = DevPanelUI.CreateFilterChip(rule.Pattern, active: rule.Enabled);
            chip.TooltipText = rule.Description;
            chip.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            ruleChips[i] = chip;
        }

        // ── Body: filter sidebar | log | stats ────────────────────────────
        var bodyHBox = new HBoxContainer {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        bodyHBox.AddThemeConstantOverride("separation", 10);

        var emptyBox = new StyleBoxEmpty();

        var filterScroll = new ScrollContainer {
            CustomMinimumSize = new Vector2(compact ? 0 : FilterSideMinW, 0),
            SizeFlagsHorizontal = compact ? Control.SizeFlags.ExpandFill : Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            ClipContents = true,
        };
        filterScroll.AddThemeStyleboxOverride("panel", emptyBox);
        filterScroll.AddThemeStyleboxOverride("focus", emptyBox);

        var filterInner = new VBoxContainer {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        filterInner.AddThemeConstantOverride("separation", 10);

        var filterTitle = new Label { Text = I18N.T("log.filter.sidebar", "Filters") };
        filterTitle.AddThemeFontSizeOverride("font_size", 12);
        filterTitle.AddThemeColorOverride("font_color", KitLibTheme.Accent);
        filterInner.AddChild(filterTitle);

        filterInner.AddChild(CreateLogFilterSectionHeading("log.filter.section.level", "Level"));
        var levelVBox = new VBoxContainer();
        levelVBox.AddThemeConstantOverride("separation", 6);
        foreach (var c in new[] { chipAll, chipInfo, chipWarn, chipError }) {
            c.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            levelVBox.AddChild(c);
        }

        filterInner.AddChild(levelVBox);

        filterInner.AddChild(new ColorRect {
            CustomMinimumSize = new Vector2(0, 1),
            Color = KitLibTheme.ButtonBgNormal,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        });

        filterInner.AddChild(CreateLogFilterSectionHeading("log.filter.section.text", "Text"));
        filterInner.AddChild(searchRow);

        filterInner.AddChild(new ColorRect {
            CustomMinimumSize = new Vector2(0, 1),
            Color = KitLibTheme.ButtonBgNormal,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        });

        filterInner.AddChild(CreateLogFilterSectionHeading("log.filter.section.mods", "Mod source"));
        var modFilterVBox = new VBoxContainer();
        modFilterVBox.AddThemeConstantOverride("separation", 4);
        filterInner.AddChild(modFilterVBox);

        filterInner.AddChild(new ColorRect {
            CustomMinimumSize = new Vector2(0, 1),
            Color = KitLibTheme.ButtonBgNormal,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        });

        filterInner.AddChild(CreateLogFilterSectionHeading("log.filter.section.rules", "Suppress rules"));
        var rulesVBox = new VBoxContainer();
        rulesVBox.AddThemeConstantOverride("separation", 4);
        foreach (var chip in ruleChips)
            rulesVBox.AddChild(chip);

        filterInner.AddChild(rulesVBox);
        filterScroll.AddChild(filterInner);
        bodyHBox.AddChild(filterScroll);

        var filterDivider = new ColorRect {
            Visible = !compact,
            CustomMinimumSize = new Vector2(1, 0),
            Color = KitLibTheme.Separator,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
        };
        bodyHBox.AddChild(filterDivider);

        var logColumn = new VBoxContainer {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };

        // RichTextLabel scrolls internally — avoids ScrollContainer↔min-height resize feedback loops
        // (those could freeze the main thread on click / layout with no managed exception).
        var richText = new RichTextLabel {
            BbcodeEnabled = !external,
            SelectionEnabled = true,
            ScrollActive = true,
            FitContent = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            ContextMenuEnabled = true,
        };
        richText.AddThemeFontSizeOverride("normal_font_size", compact ? 16 : 14);
        if (external)
            richText.AddThemeColorOverride("default_color", new Color("e2e2e2"));
        var rtlNoBg = new StyleBoxEmpty();
        richText.AddThemeStyleboxOverride("normal", rtlNoBg);
        richText.AddThemeStyleboxOverride("focus", rtlNoBg);
        logColumn.AddChild(richText);
        bodyHBox.AddChild(logColumn);

        bodyHBox.AddChild(new ColorRect {
            Visible = !compact,
            CustomMinimumSize = new Vector2(1, 0),
            Color = KitLibTheme.Separator,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
        });

        var statsColumn = new VBoxContainer {
            Visible = !compact,
            CustomMinimumSize = new Vector2(StatsSideMinW, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            ClipContents = false,
        };
        statsColumn.AddThemeConstantOverride("separation", 6);

        var statsTitle = new Label { Text = I18N.T("log.stats.title", "来源统计") };
        statsTitle.AddThemeFontSizeOverride("font_size", 12);
        statsTitle.AddThemeColorOverride("font_color", KitLibTheme.Accent);
        statsColumn.AddChild(statsTitle);

        var pieHost = new CenterContainer {
            CustomMinimumSize = new Vector2(0, 148),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        var pieChart = new LogSourcePieChart();
        pieHost.AddChild(pieChart);
        statsColumn.AddChild(pieHost);
        capturePieChart?.Invoke(pieChart);

        var statsScroll = new ScrollContainer {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            ClipContents = true,
        };
        statsScroll.AddThemeStyleboxOverride("panel", emptyBox);
        statsScroll.AddThemeStyleboxOverride("focus", emptyBox);

        var statsVBox = new VBoxContainer {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        statsVBox.AddThemeConstantOverride("separation", 4);
        statsScroll.AddChild(statsVBox);
        statsColumn.AddChild(statsScroll);

        bodyHBox.AddChild(statsColumn);

        vbox.AddChild(bodyHBox);
        if (compact) {
            filterScroll.Hide();
            var filters = DevPanelUI.CreateFilterChip(I18N.T("log.filter.sidebar", "Filters"), active: false);
            if (HudTouchSheet.IsMobile)
                filters.CustomMinimumSize = new Vector2(0, 40);
            void UpdateFilterLayout() {
                bool sideBySide = external && bodyHBox.Size.X >= 520;
                filterScroll.CustomMinimumSize = new Vector2(sideBySide ? FilterSideMinW : 0, 0);
                filterScroll.SizeFlagsHorizontal = sideBySide
                    ? Control.SizeFlags.ShrinkBegin
                    : Control.SizeFlags.ExpandFill;
                filterScroll.Visible = filters.ButtonPressed;
                filterDivider.Visible = sideBySide && filters.ButtonPressed;
                logColumn.Visible = sideBySide || !filters.ButtonPressed;
            }
            filters.Toggled += _ => UpdateFilterLayout();
            bodyHBox.Resized += UpdateFilterLayout;
            header.AddChild(filters);
            header.MoveChild(filters, 1);
        }

        // ── Footer: entry count and reading controls ──
        var footerRow = new HBoxContainer();
        footerRow.AddThemeConstantOverride("separation", 8);

        var countLabel = new Label {
            ClipText = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        countLabel.AddThemeFontSizeOverride("font_size", 11);
        countLabel.AddThemeColorOverride("font_color", KitLibTheme.Subtle);
        footerRow.AddChild(countLabel);
        var follow = DevPanelUI.CreateFilterChip(I18N.T("log.followLatest", "Follow"), active: true);
        var copy = DevPanelUI.CreateHeaderIconButton(MdiIcon.ContentCopy, I18N.T("log.copyAll", "Copy All"));
        if (HudTouchSheet.IsMobile) {
            follow.CustomMinimumSize = new Vector2(0, 40);
            copy.CustomMinimumSize = new Vector2(40, 40);
        }
        footerRow.AddChild(follow);
        footerRow.AddChild(copy);
        vbox.AddChild(DevPanelUI.CreateOverlaySeparator());
        vbox.AddChild(footerRow);

        string lastPlainText = "";
        copy.Pressed += () => {
            DisplayServer.ClipboardSet(lastPlainText);
            copy.Icon = MdiIcon.Check.Texture(16, KitLibTheme.Accent);
            copy.GetTree().CreateTimer(1.15).Timeout += () => {
                if (GodotObject.IsInstanceValid(copy))
                    copy.Icon = MdiIcon.ContentCopy.Texture(16, KitLibTheme.Subtle);
            };
        };

        if (external)
            WireQuickExport(vbox, exportBtn);

        // ── State ──
        LogLevel? minLevel = null;
        string textFilter = "";
        var modVisible = new Dictionary<string, bool>(StringComparer.Ordinal);
        var modChips = new Dictionary<string, Button>(StringComparer.Ordinal);
        var lastSyncedModIds = new HashSet<string>(StringComparer.Ordinal);
        int viewedRevision = -1;

        void PublishFilters(HashSet<string>? loaded = null, Dictionary<string, string>? aliases = null) {
            if (external)
                return;
            loaded ??= ModRuntime.Catalog.GetIdSet();
            aliases ??= LogModSourceResolver.BuildAliasLookup(loaded);
            LogViewerFilterSync.Publish(minLevel, textFilter, modVisible, loaded, aliases);
            lastSyncedModIds = new HashSet<string>(loaded, StringComparer.Ordinal);
        }
        void SyncModFilterChips(HashSet<string> loadedModIds) {
            var discovered = new HashSet<string>(StringComparer.Ordinal) { "Game", "KitLib" };
            foreach (var id in loadedModIds)
                discovered.Add(id);

            foreach (var key in modChips.Keys.ToArray()) {
                if (discovered.Contains(key)) continue;
                modChips[key].QueueFree();
                modChips.Remove(key);
                modVisible.Remove(key);
            }

            var ordered = discovered
                .OrderBy(k => k == "Game" ? 0 : 1)
                .ThenBy(k => k, StringComparer.Ordinal)
                .ToList();

            foreach (var id in ordered) {
                if (modChips.ContainsKey(id))
                    continue;

                if (!modVisible.ContainsKey(id))
                    modVisible[id] = true;

                var chip = DevPanelUI.CreateFilterChip(ShortModLabel(id), active: modVisible[id]);
                chip.TooltipText = id;
                chip.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                var capturedId = id;
                chip.Toggled += v => {
                    modVisible[capturedId] = v;
                    PublishFilters();
                    Repopulate();
                };
                modChips[id] = chip;
                modFilterVBox.AddChild(chip);
            }
        }

        bool programmaticScroll = false;
        var tailScrollBar = richText.GetVScrollBar();

        void RestoreScroll(double previousPosition) {
            if (tailScrollBar == null)
                return;
            programmaticScroll = true;
            try {
                tailScrollBar.Value = follow.ButtonPressed
                    ? tailScrollBar.MaxValue
                    : previousPosition;
            }
            finally {
                programmaticScroll = false;
            }
        }

        follow.Toggled += enabled => {
            if (enabled)
                RestoreScroll(0);
        };
        if (tailScrollBar != null) {
            tailScrollBar.ValueChanged += position => {
                if (!programmaticScroll &&
                    position < tailScrollBar.MaxValue - tailScrollBar.Page - 12)
                    follow.SetPressedNoSignal(false);
            };
            if (HudTouchSheet.IsMobile) {
                richText.SelectionEnabled = false;
                richText.GuiInput += e => {
                    if (e is InputEventScreenDrag { Index: 0 } drag) {
                        tailScrollBar.Value -= drag.Relative.Y;
                        richText.AcceptEvent();
                    }
                };
            }
        }

        string BuildBbCode(
            List<FilteredLogEntry> entries,
            HashSet<string> loadedModIds,
            Dictionary<string, string> modIdAliases) {
            var sb = new StringBuilder(entries.Count * 96);
            string boundaryCol = LogSourceColors.ColorToBbHex(theme.Accent);
            string timeCol = LogSourceColors.ColorToBbHex(theme.Subtle);
            string bodyCol = LogSourceColors.ColorToBbHex(theme.TextPrimary);
            string secondaryCol = LogSourceColors.ColorToBbHex(theme.TextSecondary);
            string warnCol = light ? "#865315" : "#FFC840";
            string errorCol = light ? "#AB3239" : "#FF7373";

            foreach (var (entry, source) in entries) {
                if (LogCollector.IsSessionBoundary(entry)) {
                    sb.Append($"[color={boundaryCol}]──── {LogCollector.SessionBoundaryMarker} ────[/color]\n");
                    continue;
                }

                if (entry.IsFromFile) {
                    sb.Append($"[color={timeCol}]--:--:--[/color] ");
                    sb.Append($"[color={secondaryCol}]{EscapeBbCode(entry.Text)}[/color]\n");
                    continue;
                }

                string levelCol = entry.Level switch {
                    LogLevel.Error => errorCol,
                    LogLevel.Warn => warnCol,
                    _ => secondaryCol,
                };
                string time = entry.HasWallClockTime
                    ? entry.Time.ToString("HH:mm:ss")
                    : "--:--:--";
                sb.Append($"[color={timeCol}]{time}[/color] ");
                AppendLiveEntryBody(sb, entry, source, levelCol, bodyCol, timeCol, light, loadedModIds, modIdAliases);
                sb.Append('\n');
            }

            return sb.ToString();
        }

        static string BuildPlainText(List<FilteredLogEntry> entries) {
            var sb = new StringBuilder(entries.Count * 80);
            foreach (var (entry, _) in entries) {
                if (LogCollector.IsSessionBoundary(entry)) {
                    sb.Append("──── ").Append(LogCollector.SessionBoundaryMarker).Append(" ────\n");
                    continue;
                }

                if (entry.IsFromFile) {
                    sb.Append("--:--:-- ").AppendLine(entry.Text);
                    continue;
                }

                string time = entry.HasWallClockTime
                    ? entry.Time.ToString("HH:mm:ss")
                    : "--:--:--";
                sb.Append(time).Append(' ').Append(LevelBadge(entry.Level)).Append(' ').AppendLine(entry.Text);
            }

            return sb.ToString();
        }

        void Repopulate() {
            if (!GodotObject.IsInstanceValid(root) || !root.IsInsideTree() || root.IsQueuedForDeletion())
                return;
            double prevScroll = tailScrollBar?.Value ?? 0;

            var entries = LogCollector.GetSnapshot(out viewedRevision);

            LogSuppressor.ResetCounts();
            var loadedModIds = ModRuntime.Catalog.GetIdSet();
            var modIdAliases = LogModSourceResolver.BuildAliasLookup(loadedModIds);
            SyncModFilterChips(loadedModIds);
            var (filtered, suppressed, modStats) = FilterEntries(
                entries, minLevel, textFilter, modVisible, loadedModIds, modIdAliases);

            programmaticScroll = true;
            try {
                lastPlainText = BuildPlainText(filtered);
                richText.Text = external
                    ? lastPlainText
                    : BuildBbCode(filtered, loadedModIds, modIdAliases);
            }
            finally {
                programmaticScroll = false;
            }
            // Update count label
            countLabel.Text = suppressed > 0
                ? I18N.T("log.count.withNoise", "{0} entries  •  {1} filtered", filtered.Count, suppressed)
                : I18N.T("log.count", "{0} entries", filtered.Count);

            // Update rule chip labels with hit counts
            for (int i = 0; i < LogSuppressor.BuiltInRules.Length; i++) {
                var rule = LogSuppressor.BuiltInRules[i];
                var chip = ruleChips[i];
                // Short label: first word(s) of pattern + count
                chip.SetPressedNoSignal(rule.Enabled);
                string shortLabel = ShortRuleLabel(rule.Pattern);
                chip.Text = rule.HitCount > 0
                    ? $"{shortLabel} ({rule.HitCount})"
                    : shortLabel;
            }

            // Update stats panel + pie chart
            if (!compact) {
                pieChart.SetData(modStats);
                RefreshStatsPanel(statsVBox, modStats);
            }
            if (!external && !loadedModIds.SetEquals(lastSyncedModIds))
                PublishFilters(loadedModIds, modIdAliases);

            Callable.From(() => {
                if (GodotObject.IsInstanceValid(richText) && richText.IsInsideTree())
                    RestoreScroll(prevScroll);
            }).CallDeferred();
        }

        for (int i = 0; i < LogSuppressor.BuiltInRules.Length; i++) {
            var capturedRule = LogSuppressor.BuiltInRules[i];
            ruleChips[i].Toggled += v => {
                capturedRule.Enabled = v;
                LogCollector.InvalidateViews();
                PublishFilters();
                Repopulate();
            };
        }

        // ── Level chip logic ──
        void SetMinLevel(LogLevel? level) {
            minLevel = level;
            chipAll.ButtonPressed = level == null;
            chipInfo.ButtonPressed = level == LogLevel.Info;
            chipWarn.ButtonPressed = level == LogLevel.Warn;
            chipError.ButtonPressed = level == LogLevel.Error;
            PublishFilters();
            Repopulate();
        }

        chipAll.Pressed += () => SetMinLevel(null);
        chipInfo.Pressed += () => SetMinLevel(LogLevel.Info);
        chipWarn.Pressed += () => SetMinLevel(LogLevel.Warn);
        chipError.Pressed += () => SetMinLevel(LogLevel.Error);

        searchInput.TextChanged += t => { textFilter = t; PublishFilters(); Repopulate(); };

        void OnClear() { LogCollector.Clear(); Repopulate(); }
        clearBtn.Pressed += OnClear;

        // ── Auto-refresh timer (1 s) ──
        var timer = new Godot.Timer { WaitTime = 1.0, Autostart = true };
        timer.Timeout += () => {
            if (vbox.IsVisibleInTree() && (!external || root.GetWindow().Visible) &&
                LogCollector.Revision != viewedRevision)
                Repopulate();
        };
        root.AddChild(timer);

        void ScheduleInitialRepopulate() {
            if (root.IsInsideTree()) {
                Callable.From(Repopulate).CallDeferred();
                return;
            }

            void OnTreeEntered() {
                root.TreeEntered -= OnTreeEntered;
                Callable.From(Repopulate).CallDeferred();
            }

            root.TreeEntered += OnTreeEntered;
        }

        ScheduleInitialRepopulate();
        return exportBtn;
    }

    public static void HideAnywhere() => DevMainMenuOverlay.RemoveAnywhere(RootName);

    internal static bool IsVisible => DevMainMenuOverlay.IsPresent(RootName);

    // ── Filtering ────────────────────────────────────────────────────────

    private readonly record struct FilteredLogEntry(LogCollector.Entry Entry, string Source);

    private static (List<FilteredLogEntry> filtered, int suppressed, Dictionary<string, int> modStats)
        FilterEntries(
            List<LogCollector.Entry> entries,
            LogLevel? minLevel,
            string textFilter,
            Dictionary<string, bool> modSourceFilter,
            HashSet<string> loadedModIds,
            Dictionary<string, string> modIdAliases,
            bool countSuppression = true) {
        var result = new List<FilteredLogEntry>(entries.Count);
        var modStats = new Dictionary<string, int>(StringComparer.Ordinal);
        int suppressed = 0;
        bool inSuppressedNativeBlock = false;

        foreach (var e in entries) {
            if (LogCollector.IsSessionBoundary(e)) {
                inSuppressedNativeBlock = false;
                result.Add(new FilteredLogEntry(e, "KitLib"));
                continue;
            }

            // A suppressed Godot native error (e.g. "ERROR:") is followed by indented "at:"/
            // "C# backtrace"/"[n] ..." lines; swallow them so the whole block hides together.
            if (inSuppressedNativeBlock && IsNativeErrorContinuation(e.Text)) {
                suppressed++;
                continue;
            }
            inSuppressedNativeBlock = false;

            if (minLevel != null && e.Level < minLevel.Value) continue;
            if (!string.IsNullOrWhiteSpace(textFilter) &&
                !e.Text.Contains(textFilter, StringComparison.OrdinalIgnoreCase)) continue;

            // Pre-boundary file history: plain display only — no mod attribution, filters, or stats.
            if (e.IsFromFile) {
                result.Add(new FilteredLogEntry(e, ""));
                continue;
            }

            string source = ParseSource(e.Text, loadedModIds, modIdAliases);
            if (modSourceFilter.TryGetValue(source, out var showMod) && !showMod)
                continue;

            if (LogSuppressor.IsSuppressed(e.Text, countSuppression)) {
                suppressed++;
                inSuppressedNativeBlock = IsNativeErrorHeader(e.Text);
                continue;
            }

            result.Add(new FilteredLogEntry(e, source));

            modStats.TryGetValue(source, out int n);
            modStats[source] = n + 1;
        }
        return (result, suppressed, modStats);
    }

    /// <summary>True for a Godot native error/warning header whose indented detail lines should collapse with it.</summary>
    private static bool IsNativeErrorHeader(string text)
        => text.StartsWith("ERROR:", StringComparison.Ordinal)
           || text.StartsWith("WARNING:", StringComparison.Ordinal);

    /// <summary>Godot prints error detail ("at:", "C# backtrace", "[n] …") indented under the header line.</summary>
    private static bool IsNativeErrorContinuation(string text)
        => text.Length > 0 && char.IsWhiteSpace(text[0]);

    /// <summary>
    /// Resolves log source by matching bracket tags against <see cref="ModRuntime.Catalog"/> ids.
    /// Walks <c>[...]</c> segments from the left and returns the first whose inner text matches a loaded mod id
    /// (exact or normalized via <see cref="LogModSourceResolver.NormalizeIdKey"/>); otherwise "Game".
    /// </summary>
    private static string ParseSource(
        string text,
        HashSet<string> loadedModIds,
        Dictionary<string, string> modIdAliases) {
        if (loadedModIds.Count == 0 || string.IsNullOrEmpty(text))
            return "Game";

        return TryFindModTagSpan(text, loadedModIds, modIdAliases, out _, out _, out var modId)
            ? modId
            : "Game";
    }

    private static bool TryFindModTagSpan(
        string text,
        HashSet<string> loadedModIds,
        Dictionary<string, string> modIdAliases,
        out int tagStart,
        out int tagEndExclusive,
        out string modId) {
        tagStart = 0;
        tagEndExclusive = 0;
        modId = "";

        if (loadedModIds.Count == 0 || string.IsNullOrEmpty(text))
            return false;

        int i = 0;
        while (i < text.Length) {
            int open = text.IndexOf('[', i);
            if (open < 0) break;
            int close = text.IndexOf(']', open + 1);
            if (close <= open + 1) {
                i = open + 1;
                continue;
            }

            string inner = text.Substring(open + 1, close - open - 1);
            if (TryResolveModId(inner, loadedModIds, modIdAliases, out modId)) {
                tagStart = open;
                tagEndExclusive = close + 1;
                return true;
            }

            i = close + 1;
        }

        return false;
    }

    private static readonly HashSet<string> LogLevelBracketTags = new(StringComparer.OrdinalIgnoreCase) {
        "INFO", "WARN", "WARNING", "ERROR", "DEBUG", "LOAD", "VERYDEBUG", "VDB", "DBG",
    };

    private static bool TryResolveModId(
        string candidate,
        HashSet<string> loadedModIds,
        Dictionary<string, string> modIdAliases,
        out string modId) {
        modId = "";

        if (LogLevelBracketTags.Contains(candidate))
            return false;

        if (!LooksLikeModOrScopeTag(candidate))
            return false;

        if (loadedModIds.Contains(candidate)) {
            modId = candidate;
            return true;
        }

        if (TryResolveModIdKey(LogModSourceResolver.NormalizeIdKey(candidate), modIdAliases, out modId))
            return true;

        int lastDot = candidate.LastIndexOf('.');
        if (lastDot >= 0 && lastDot < candidate.Length - 1 &&
            TryResolveModIdKey(LogModSourceResolver.NormalizeIdKey(candidate[(lastDot + 1)..]), modIdAliases, out modId))
            return true;

        return false;
    }

    private static bool TryResolveModIdKey(
        string normalizedKey,
        Dictionary<string, string> modIdAliases,
        out string modId) {
        if (modIdAliases.TryGetValue(normalizedKey, out var resolved) && resolved != null) {
            modId = resolved;
            return true;
        }

        modId = "";
        return false;
    }

    private static void AppendLiveEntryBody(
        StringBuilder sb,
        LogCollector.Entry entry,
        string source,
        string levelCol,
        string bodyCol,
        string timeCol,
        bool light,
        HashSet<string> loadedModIds,
        Dictionary<string, string> modIdAliases) {
        string badge = LevelBadge(entry.Level);
        sb.Append($"[color={levelCol}]{badge,-4}[/color]");

        if (source == "Game" ||
            !TryFindModTagSpan(entry.Text, loadedModIds, modIdAliases, out int tagStart, out int tagEnd, out _)) {
            sb.Append($" [color={bodyCol}]{EscapeBbCode(entry.Text)}[/color]");
            return;
        }

        string modCol = SourceTagColor(source, light);
        string prefix = entry.Text[..tagStart];
        string tag = entry.Text[tagStart..tagEnd];

        if (prefix.Length > 0)
            sb.Append($" [color={bodyCol}]{EscapeBbCode(prefix)}[/color]");
        else
            sb.Append(' ');

        sb.Append($"[color={modCol}]{EscapeBbCode(tag)}[/color]");

        int pos = tagEnd;
        while (TryFindSecondaryTagSpan(
                   entry.Text,
                   pos,
                   source,
                   loadedModIds,
                   modIdAliases,
                   out int secondaryStart,
                   out int secondaryEnd,
                   out bool isContentModTag,
                   out var secondaryInner)) {
            if (secondaryStart > pos)
                sb.Append($"[color={bodyCol}]{EscapeBbCode(entry.Text[pos..secondaryStart])}[/color]");
            else if (secondaryStart == pos && entry.Text[secondaryStart] == '[')
                sb.Append(' ');

            string secondaryCol = isContentModTag
                ? SourceTagColor(secondaryInner, light)
                : timeCol;
            sb.Append($"[color={secondaryCol}]{EscapeBbCode(entry.Text[secondaryStart..secondaryEnd])}[/color]");
            pos = secondaryEnd;
        }

        if (pos < entry.Text.Length)
            sb.Append($"[color={bodyCol}]{EscapeBbCode(entry.Text[pos..])}[/color]");
    }

    private static string SourceTagColor(string modId, bool light) {
        var color = LogSourceColors.GetModHighlightColor(modId);
        return LogSourceColors.ColorToBbHex(light ? color.Darkened(0.4f) : color);
    }

    private static bool TryFindSecondaryTagSpan(
        string text,
        int searchFrom,
        string primaryModId,
        HashSet<string> loadedModIds,
        Dictionary<string, string> modIdAliases,
        out int tagStart,
        out int tagEndExclusive,
        out bool isContentModTag,
        out string tagInner) {
        tagStart = 0;
        tagEndExclusive = 0;
        isContentModTag = false;
        tagInner = "";

        int pos = searchFrom;
        while (pos < text.Length) {
            while (pos < text.Length && char.IsWhiteSpace(text[pos]))
                pos++;

            if (pos >= text.Length || text[pos] != '[')
                return false;

            int open = pos;
            int close = text.IndexOf(']', open + 1);
            if (close <= open + 1) {
                pos = open + 1;
                continue;
            }

            tagInner = text.Substring(open + 1, close - open - 1);
            if (LogLevelBracketTags.Contains(tagInner)) {
                pos = close + 1;
                continue;
            }

            if (tagInner.Equals(primaryModId, StringComparison.OrdinalIgnoreCase)) {
                pos = close + 1;
                continue;
            }

            if (!LooksLikeModOrScopeTag(tagInner)) {
                pos = close + 1;
                continue;
            }

            tagStart = open;
            tagEndExclusive = close + 1;
            if (TryResolveModId(tagInner, loadedModIds, modIdAliases, out _))
                isContentModTag = true;

            return true;
        }

        return false;
    }

    static bool LooksLikeModOrScopeTag(string inner) {
        if (string.IsNullOrWhiteSpace(inner))
            return false;

        return inner.IndexOf('=') < 0 && inner.IndexOf(',') < 0;
    }

    private static void RefreshStatsPanel(
        VBoxContainer statsVBox,
        Dictionary<string, int> modStats) {
        foreach (Node child in statsVBox.GetChildren())
            child.QueueFree();

        if (modStats.Count == 0) {
            var empty = new Label { Text = I18N.T("log.stats.empty", "无可见日志") };
            empty.AddThemeFontSizeOverride("font_size", 11);
            empty.AddThemeColorOverride("font_color", KitLibTheme.Subtle);
            statsVBox.AddChild(empty);
            return;
        }

        // Sort: Game first, then mods by count desc
        var sorted = new List<KeyValuePair<string, int>>(modStats);
        sorted.Sort((a, b) => {
            if (a.Key == "Game") return -1;
            if (b.Key == "Game") return 1;
            return b.Value.CompareTo(a.Value);
        });

        foreach (var (source, count) in sorted) {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 4);

            Color sliceCol = LogSourceColors.GetSliceColor(source, 0);

            var nameLabel = new Label {
                Text = source,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                ClipText = true,
            };
            nameLabel.AddThemeFontSizeOverride("font_size", 11);
            nameLabel.AddThemeColorOverride("font_color", sliceCol);
            nameLabel.TooltipText = source;
            row.AddChild(nameLabel);

            var countLabel = new Label { Text = count.ToString() };
            countLabel.AddThemeFontSizeOverride("font_size", 11);
            countLabel.AddThemeColorOverride("font_color", sliceCol);
            row.AddChild(countLabel);

            statsVBox.AddChild(row);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    /// <summary>Short label for mod id chips in the log filter rail.</summary>
    private static string ShortModLabel(string modId) {
        const int MaxLen = 26;
        if (modId.Length <= MaxLen) return modId;
        return modId[..(MaxLen - 1)] + "…";
    }

    /// <summary>Produce a compact display label for a rule pattern.</summary>
    private static string ShortRuleLabel(string pattern) {
        // Take up to the first 22 chars, trim at last space before cutoff
        const int MaxLen = 22;
        if (pattern.Length <= MaxLen) return pattern;
        int cut = pattern.LastIndexOf(' ', MaxLen);
        return cut > 4 ? pattern[..cut] + "…" : pattern[..MaxLen] + "…";
    }

    private static string LevelBadge(LogLevel level) => level switch {
        LogLevel.Error => "ERR ",
        LogLevel.Warn => "WARN",
        LogLevel.Info => "INFO",
        LogLevel.Load => "LOAD",
        LogLevel.Debug => "DBG ",
        LogLevel.VeryDebug => "VDB ",
        _ => "?   "
    };

    /// <summary>Escape characters that would be interpreted as BBCode tags.</summary>
    private static string EscapeBbCode(string text)
        => text.Replace("[", "[lb]");

    private static string GetGameLogsDirectory() => GameLogFileHydrator.LogsDirectory;

    private static void OpenGameLogsFolder() {
        var dir = GetGameLogsDirectory();
        try {
            Directory.CreateDirectory(dir);
            OS.ShellOpen(dir);
        }
        catch (Exception ex) {
            KitLog.Warn("LogViewer", $"Open logs folder failed: {ex.Message}");
        }
    }

    // ── Header builder ────────────────────────────────────────────────────

    private static (Button Export, Button Clear, HBoxContainer Row) BuildHeader(
        VBoxContainer vbox, Action onClose, bool compact, Button? windowMode) {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);

        var title = DevPanelUI.CreatePanelTitle(I18N.T("log.title", "Log Viewer"));
        title.HorizontalAlignment = HorizontalAlignment.Left;
        title.ClipText = compact;
        row.AddChild(title);

        var exportBtn = new Button {
            Text = I18N.T("log.export", "Log Export"),
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(64, 26),
            Icon = MdiIcon.ZipBox.Texture(14, KitLibTheme.Subtle),
            TooltipText = I18N.T("log.export.subtitle",
                "Export selected game log and diagnostics as a ZIP package."),
        };
        ApplySmallFlatButton(exportBtn);
        row.AddChild(exportBtn);

        var openFolderBtn = new Button {
            Text = I18N.T("log.openFolder", "Open Folder"),
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(64, 26),
            Icon = MdiIcon.FolderOpen.Texture(14, KitLibTheme.Subtle),
            TooltipText = I18N.T("log.openFolderTip", "Open the game log folder (user://logs/) in the system file manager"),
        };
        ApplySmallFlatButton(openFolderBtn);
        openFolderBtn.Pressed += OpenGameLogsFolder;
        row.AddChild(openFolderBtn);

        var clearBtn = new Button {
            Text = I18N.T("log.clear", "Clear"),
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(64, 26),
            Icon = MdiIcon.Delete.Texture(14, KitLibTheme.Subtle)
        };
        ApplySmallFlatButton(clearBtn);
        row.AddChild(clearBtn);

        var closeBtn = new Button {
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(28, 28),
            TooltipText = I18N.T("log.close", "Close"),
            Icon = MdiIcon.Close.Texture(16, KitLibTheme.Subtle)
        };
        ApplySmallFlatButton(closeBtn);
        closeBtn.Pressed += onClose;
        row.AddChild(closeBtn);

        if (compact) {
            foreach (var button in new[] { exportBtn, openFolderBtn, clearBtn, closeBtn }) {
                if (string.IsNullOrEmpty(button.TooltipText))
                    button.TooltipText = button.Text;
                button.Text = "";
                button.CustomMinimumSize = HudTouchSheet.IsMobile
                    ? new Vector2(38, 40)
                    : new Vector2(28, 28);
            }
            openFolderBtn.Visible = windowMode != null;
            if (windowMode != null)
                exportBtn.TooltipText = I18N.T("log.export.zip", "Export ZIP");
        }
        if (windowMode == null && ExternalLogWindow.IsSupported) {
            var externalButton = new Button { Text = I18N.T("log.openExternal", "Open in window") };
            ApplySmallFlatButton(externalButton);
            externalButton.Pressed += ExternalLogWindow.Open;
            row.AddChild(externalButton);
            row.MoveChild(externalButton, row.GetChildCount() - 2);
        }

        vbox.AddChild(row);

        var instanceRow = new HBoxContainer();
        var instanceLabel = new Label {
            Text = KitLibInstance.LogViewerSubtitle,
            ClipText = compact,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        instanceLabel.AddThemeFontSizeOverride("font_size", 10);
        instanceLabel.AddThemeColorOverride("font_color", KitLibTheme.Subtle);
        instanceRow.AddChild(instanceLabel);
        if (windowMode != null) {
            ApplySmallFlatButton(windowMode);
            instanceRow.AddChild(windowMode);
        }
        vbox.AddChild(instanceRow);

        if (!compact && KitLibProcessScope.IsDualInstanceActive()) {
            var dualHint = new Label {
                Text = I18N.T("log.instance.dualHint",
                    "Dual-instance: logs share user://logs/godot.log. Open Dev viewer for live tail (this window PID {0}).",
                    KitLibInstance.ProcessId),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
            };
            dualHint.AddThemeFontSizeOverride("font_size", 10);
            dualHint.AddThemeColorOverride("font_color", KitLibTheme.Subtle);
            dualHint.AddThemeConstantOverride("margin_left", 4);
            vbox.AddChild(dualHint);
        }

        vbox.AddChild(DevPanelUI.CreateOverlaySeparator());

        return (exportBtn, clearBtn, row);
    }

    private static void WireQuickExport(VBoxContainer content, Button exportBtn) {
        var status = new Label {
            ClipText = true,
            Visible = false,
        };
        status.AddThemeColorOverride("font_color", KitLibTheme.TextSecondary);
        content.AddChild(status);

        async System.Threading.Tasks.Task Export() {
            exportBtn.Disabled = true;
            status.Text = I18N.T("log.export.exporting", "Generating…");
            status.Visible = true;
            string? zipPath;
            string? error;
            try {
                (zipPath, error) = await FeedbackReportUI.ExportDefaultZipAsync();
            }
            catch (Exception ex) {
                (zipPath, error) = (null, ex.Message);
            }
            if (!GodotObject.IsInstanceValid(exportBtn))
                return;

            exportBtn.Disabled = false;
            status.Text = zipPath != null
                ? I18N.T("log.export.success", "Saved: {0}", zipPath)
                : error != null
                    ? I18N.T("log.export.error", "Export failed: {0}", error)
                    : I18N.T("log.export.log.missing", "No game log file found under user://logs/.");
            status.TooltipText = status.Text;
            if (zipPath != null)
                OS.ShellShowInFileManager(zipPath);
        }

        exportBtn.Pressed += () => TaskHelper.RunSafely(Export());
    }

    internal static void WireMainMenuLogExportExtension(
        Control overlayRoot,
        PanelContainer mainPanel,
        Button exportBtn,
        bool openInitially) {
        const string extName = "KitLibLogViewerLogExportExt";
        PanelContainer? extPanel = null;
        Tween? closeTween = null;

        void CloseExtension() {
            closeTween?.Kill();
            closeTween = null;
            if (extPanel == null || !GodotObject.IsInstanceValid(extPanel))
                return;

            float w = Mathf.Max(1f, extPanel.Size.X);
            closeTween = extPanel.CreateTween();
            closeTween.SetTrans(Tween.TransitionType.Cubic);
            closeTween.SetEase(Tween.EaseType.In);
            closeTween.TweenProperty(extPanel, "position:x", w, 0.28f);
            closeTween.TweenCallback(Callable.From(() => {
                closeTween = null;
                if (extPanel != null && GodotObject.IsInstanceValid(extPanel)) {
                    extPanel.QueueFree();
                    extPanel = null;
                }
            }));
        }

        void ToggleLogExportExtension() {
            if (extPanel != null && GodotObject.IsInstanceValid(extPanel)) {
                CloseExtension();
                return;
            }

            closeTween?.Kill();
            closeTween = null;

            extPanel = DevPanelUI.CreateMainMenuModalPanel(LogExportExtWidth);
            extPanel.Name = extName;
            extPanel.MouseFilter = Control.MouseFilterEnum.Stop;

            // In both the main-menu (centered) and in-game (slide/draggable) scenes the extension
            // aligns to the main panel's right edge; the overlay root shares the viewport origin,
            // so the global rect can be used directly as a local offset.
            const float gap = 8f;
            var mainRect = mainPanel.GetGlobalRect();
            extPanel.AnchorLeft = 0;
            extPanel.AnchorRight = 0;
            extPanel.AnchorTop = 0;
            extPanel.AnchorBottom = 0;
            float rightX = mainRect.End.X + gap;
            extPanel.OffsetLeft = rightX;
            extPanel.OffsetRight = rightX + LogExportExtWidth;
            extPanel.OffsetTop = mainRect.Position.Y;
            extPanel.OffsetBottom = mainRect.End.Y;

            var extContent = extPanel.GetNode<VBoxContainer>("Content");
            extContent.AddThemeConstantOverride("separation", 8);
            var backBtn = BuildLogExportExtensionBackHeader(extContent);
            backBtn.Pressed += CloseExtension;

            var extScroll = new ScrollContainer {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                SizeFlagsVertical = Control.SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            };
            var exportInner = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            FeedbackReportUI.BuildContent(exportInner, compact: false);
            extScroll.AddChild(exportInner);
            extContent.AddChild(extScroll);

            overlayRoot.AddChild(extPanel);
            DevPanelUI.PlayControlSlideOpenFromLeft(extPanel, 0.28f);
        }

        exportBtn.Pressed += ToggleLogExportExtension;
        if (openInitially)
            Callable.From(ToggleLogExportExtension).CallDeferred();
    }

    private static Button BuildLogExportExtensionBackHeader(VBoxContainer extVbox) {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);

        var backBtn = new Button {
            Text = I18N.T("room.ancients.back", "Back"),
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(0, 32),
        };
        var flat = new StyleBoxFlat {
            BgColor = Colors.Transparent,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 4,
            ContentMarginBottom = 6,
        };
        foreach (var st in new[] { "normal", "hover", "pressed", "focus" })
            backBtn.AddThemeStyleboxOverride(st, flat);
        backBtn.AddThemeColorOverride("font_color", KitLibTheme.Subtle);
        backBtn.AddThemeFontSizeOverride("font_size", 12);
        row.AddChild(backBtn);
        row.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        extVbox.AddChild(row);
        extVbox.AddChild(new ColorRect {
            CustomMinimumSize = new Vector2(0, 1),
            Color = KitLibTheme.Separator,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        });
        return backBtn;
    }

    private static void ApplySmallFlatButton(Button btn) {
        var normal = new StyleBoxFlat {
            BgColor = Colors.Transparent,
            ContentMarginLeft = 6,
            ContentMarginRight = 6,
            ContentMarginTop = 3,
            ContentMarginBottom = 3,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4
        };
        var hover = new StyleBoxFlat {
            BgColor = KitLibTheme.ButtonBgNormal,
            ContentMarginLeft = 6,
            ContentMarginRight = 6,
            ContentMarginTop = 3,
            ContentMarginBottom = 3,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4
        };
        btn.AddThemeStyleboxOverride("normal", normal);
        btn.AddThemeStyleboxOverride("hover", hover);
        btn.AddThemeStyleboxOverride("pressed", hover);
        btn.AddThemeStyleboxOverride("focus", normal);
        btn.AddThemeColorOverride("font_color", KitLibTheme.TextPrimary);
        btn.AddThemeColorOverride("font_hover_color", KitLibTheme.TextPrimary);
        btn.AddThemeFontSizeOverride("font_size", 12);
    }
}
