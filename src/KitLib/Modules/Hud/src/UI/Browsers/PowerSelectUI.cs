using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using KitLib;
using KitLib.Abstractions.Host;
using KitLib.Actions;
using KitLib.Hooks;
using KitLib.Modding;
using KitLib.Multiplayer.Cheat;
using KitLib.RunInventory;
using KitLib.Settings;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Runs;

namespace KitLib.UI;

/// <summary>Power browser — grid in main column; detail / apply slide out in the extension column.</summary>
internal static class PowerSelectUI {
    private const string RootName = "KitLibPowerSelect";
    private const string DualMetaKey = "dm_dual_power_select";
    private const string CarrierNodeName = "PowerSelectDualCarrier";
    private const float DefaultExtWidth = 320f;
    private const float TileMinWidth = 72f;
    private const float IconSize = 44f;
    private const int FrameRadius = 6;
    private const float GridHSep = 8f;
    private const float GridVSep = 8f;

    private static Color ColFrameBg => KitLibTheme.ButtonBgNormal;
    private static Color ColFrameHover => KitLibTheme.ButtonBgHover;
    private static Color ColFrameSelected => KitLibTheme.AccentAlpha;
    private static readonly Color ColBuff = new(0.30f, 0.75f, 0.45f);
    private static readonly Color ColDebuff = new(0.85f, 0.35f, 0.30f);
    private static readonly Color ColNone = new(0.55f, 0.55f, 0.65f);
    private static Color ColLight => KitLibTheme.TextPrimary;

    // ─────────────────────────────── State ───────────────────────────────

    private sealed class State {
        public required Player Player;
        public DevPanelUI.DualColumnOverlayHandle Dual = null!;
        public List<PowerModel> AllPowers = [];
        public List<PowerModel> Filtered = [];
        public PowerModel? Selected;
        public Panel? SelectedFrame;
        public PowerType? TypeFilter;
        public string SearchText = "";
        public readonly HashSet<string> ActiveModSourceFilters = new();
        public readonly HashSet<string> ExcludedModSourceFilters = new();
        public PowerTarget Target = PowerTarget.Self;
        public int Amount = 1;

        // Left pane
        public GridContainer Grid = null!;
        public ScrollContainer GridScroll = null!;
        public Label CountLabel = null!;

        // Right detail pane
        public TextureRect DetailIcon = null!;
        public ColorRect DetailIconFallback = null!;
        public Label DetailName = null!;
        public Label DetailTypeBadge = null!;
        public Label DetailStackBadge = null!;
        public RichTextLabel DetailDesc = null!;
        public VBoxContainer DetailIdContainer = null!;
        public Button BtnSelf = null!;
        public Button BtnAllEnemies = null!;
        public Button BtnAllies = null!;
        public SpinBox AmountSpin = null!;
        public Button ApplyBtn = null!;
        public Button AutoApplyBtn = null!;
        public VBoxContainer CurrentPowersList = null!;
        public VBoxContainer AutoApplyList = null!;
        public Label CombatWarningLabel = null!;
        public MpCheatTargetPlayerRef? TargetRef;
        public bool MpItemSync;
    }

    private static Player EffectivePlayer(State s) => s.TargetRef?.Value ?? s.Player;

    private static readonly Dictionary<ulong, State> StatesByRoot = new();

    // ─────────────────────────────── Public API ───────────────────────────────

    internal static bool TryReveal(NGlobalUi globalUi) {
        if (!RunContext.TryGetRunAndPlayer(out _, out var player) || player == null)
            return false;
        return TryReveal(globalUi, player);
    }

    internal static bool TryReveal(NGlobalUi globalUi, Player player) {
        var root = ((Node)globalUi).GetNodeOrNull<Control>(RootName);
        if (root == null || !DevPanelUI.IsSessionCached(root))
            return false;
        if (!StatesByRoot.TryGetValue(root.GetInstanceId(), out var s))
            return false;

        s.Player = player;
        s.TargetRef = null;
        RefreshCurrentPowers(s);
        RefreshAutoApplyList(s);
        DevPanelUI.RevealSessionOverlay(globalUi, root);
        return true;
    }

    public static void Show(NGlobalUi globalUi, Player player) {
        if (TryReveal(globalUi, player))
            return;

        DevPanelUI.DestroySessionOverlay(globalUi, RootName);

        var s = new State { Player = player, MpItemSync = MpCheatSession.InMultiplayerRun };
        s.AllPowers = BrowserCatalogDiskCache.TryLoadSortedPowers() ?? BuildSortedPowers();

        var dual = DevPanelUI.CreateDualColumnOverlay(new DevPanelUI.DualColumnOverlayOptions {
            GlobalUi = globalUi,
            RootName = RootName,
            DualMetaKey = DualMetaKey,
            CarrierNodeName = CarrierNodeName,
            MainUseMaxWidth = true,
            ExtDefaultWidth = DefaultExtWidth,
            FallbackClose = () => Remove(globalUi),
        });
        s.Dual = dual;
        dual.MainContent.AddThemeConstantOverride("separation", 8);
        var vbox = dual.MainContent;

        var backBtn = BuildExtensionBackHeader(dual.ExtContent);
        backBtn.Pressed += () => {
            dual.CloseExtension();
            ClearDetail(s);
        };

        var extScroll = new ScrollContainer {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        var extInner = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        extInner.AddThemeConstantOverride("separation", 10);
        extScroll.AddChild(extInner);
        dual.ExtContent.AddChild(extScroll);

        // ── Nav bar (title + type filter chips + search) ──
        var (search, filterChips) = BuildNavBar(vbox, s);

        var powerModSourceRow = BrowserDetailHelpers.TryCreateModSourceFilterRow(
            ContentModResolver.BuildFilterEntries(s.AllPowers.Cast<AbstractModel>()),
            s.ActiveModSourceFilters,
            s.ExcludedModSourceFilters,
            () => Rebuild(s));
        if (powerModSourceRow != null)
            vbox.AddChild(powerModSourceRow);

        vbox.AddChild(MakeDivider());

        BuildLeftPane(vbox, s);
        BuildRightPane(extInner, s, player, globalUi);

        WireFilterChips(filterChips, s);

        search.TextChanged += filter => {
            s.SearchText = filter;
            Rebuild(s);
        };

        Rebuild(s);
        ShowEmptyDetail(s);

        s.GridScroll.Resized += () => UpdateGridColumns(s);
        UpdateGridColumns(s);

        dual.AttachToScene();
        TrackState(dual.Root, s);
        search.GrabFocus();
    }

    public static void Remove(NGlobalUi globalUi)
        => DevPanelUI.DestroySessionOverlay(globalUi, RootName);

    private static List<PowerModel> BuildSortedPowers() {
        var list = PowerActions.GetAllPowers()
            .OrderBy(p => p.Type)
            .ThenBy(p => PowerActions.GetPowerDisplayName(p))
            .ToList();
        BrowserCatalogDiskCache.SaveSortedPowers(list);
        return list;
    }

    private static void TrackState(Control root, State state) {
        ulong id = root.GetInstanceId();
        StatesByRoot[id] = state;
        root.TreeExiting += () => StatesByRoot.Remove(id);
    }

    // ─────────────────────────────── Nav bar ───────────────────────────────

    private static (LineEdit search, List<(Button chip, PowerType? type)> chips) BuildNavBar(VBoxContainer vbox, State s) {
        // Row 1: title + type chips
        var row1 = new HBoxContainer();
        row1.AddThemeConstantOverride("separation", 10);

        var title = new Label {
            Text = I18N.T("power.nav.title", "Powers"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        title.AddThemeFontSizeOverride("font_size", 14);
        title.AddThemeColorOverride("font_color", KitLibTheme.Accent);
        row1.AddChild(title);

        row1.AddChild(new Control { CustomMinimumSize = new Vector2(6, 0) });

        // Type filter chips
        var chipDefs = new (string label, PowerType? type)[]
        {
            (I18N.T("power.filter.all",    "All"),    null),
            (I18N.T("power.filter.buff",   "Buff"),   PowerType.Buff),
            (I18N.T("power.filter.debuff", "Debuff"), PowerType.Debuff),
        };

        var chips = new List<(Button chip, PowerType? type)>();
        foreach (var (label, type) in chipDefs) {
            var chip = DevPanelUI.CreateFilterChip(label);
            chip.ButtonPressed = type == null; // "All" active by default
            chip.ToggleMode = true;
            chips.Add((chip, type));
            row1.AddChild(chip);
        }

        row1.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        vbox.AddChild(row1);

        // Row 2: search bar
        var (searchRow, search) = DevPanelUI.CreateSearchRow(I18N.T("power.search", "Search powers..."));
        vbox.AddChild(searchRow);

        return (search, chips);
    }

    private static void WireFilterChips(List<(Button chip, PowerType? type)> chips, State s) {
        foreach (var (chip, type) in chips) {
            var capturedType = type;
            chip.Pressed += () => {
                s.TypeFilter = capturedType;
                foreach (var (c, t) in chips)
                    c.ButtonPressed = t == capturedType;
                Rebuild(s);
            };
        }
    }

    // ─────────────────────────────── Left pane ───────────────────────────────

    private static void BuildLeftPane(VBoxContainer mainContent, State s) {
        var pane = new VBoxContainer {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        pane.AddThemeConstantOverride("separation", 6);

        s.GridScroll = new ScrollContainer {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };

        var gridWrapper = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        gridWrapper.AddThemeConstantOverride("separation", 0);

        s.Grid = new GridContainer {
            Columns = 6,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        s.Grid.AddThemeConstantOverride("h_separation", (int)GridHSep);
        s.Grid.AddThemeConstantOverride("v_separation", (int)GridVSep);

        gridWrapper.AddChild(s.Grid);
        s.GridScroll.AddChild(gridWrapper);
        pane.AddChild(s.GridScroll);

        s.CountLabel = new Label { HorizontalAlignment = HorizontalAlignment.Left };
        s.CountLabel.AddThemeFontSizeOverride("font_size", 11);
        s.CountLabel.AddThemeColorOverride("font_color", KitLibTheme.TextPrimary);
        pane.AddChild(s.CountLabel);

        mainContent.AddChild(pane);
    }

    // ─────────────────────────────── Extension detail pane ───────────────────────────────

    private static void BuildRightPane(VBoxContainer inner, State s, Player player, NGlobalUi globalUi) {
        inner.AddThemeConstantOverride("separation", 10);

        if (s.MpItemSync)
            MpCheatUi.AddSessionBanner(inner);

        var runState = RunManager.Instance?.DebugOnlyGetState();
        if (runState != null)
            s.TargetRef = MpCheatUi.TryBuildTargetPlayerPicker(inner, runState, player);

        Player TargetPlayer() => EffectivePlayer(s);

        // ── Icon + name header ──
        var iconRow = new HBoxContainer();
        iconRow.AddThemeConstantOverride("separation", 12);

        var iconHost = new Control { CustomMinimumSize = new Vector2(60, 60) };

        s.DetailIcon = new TextureRect {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(60, 60),
            Visible = false,
        };
        iconHost.AddChild(s.DetailIcon);

        s.DetailIconFallback = new ColorRect {
            Color = ColNone.Darkened(0.5f),
            CustomMinimumSize = new Vector2(60, 60),
            Visible = true,
        };
        iconHost.AddChild(s.DetailIconFallback);

        iconRow.AddChild(iconHost);

        var nameCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        nameCol.AddThemeConstantOverride("separation", 5);

        s.DetailName = new Label {
            Text = I18N.T("power.detail.placeholder", "Select a power"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        s.DetailName.AddThemeFontSizeOverride("font_size", 14);
        s.DetailName.AddThemeColorOverride("font_color", ColLight);
        nameCol.AddChild(s.DetailName);

        var badgeRow = new HBoxContainer();
        badgeRow.AddThemeConstantOverride("separation", 6);
        s.DetailTypeBadge = MakeBadgeLabel("", ColNone);
        s.DetailStackBadge = MakeBadgeLabel("", KitLibTheme.Subtle);
        badgeRow.AddChild(s.DetailTypeBadge);
        badgeRow.AddChild(s.DetailStackBadge);
        nameCol.AddChild(badgeRow);

        s.DetailIdContainer = new VBoxContainer();
        nameCol.AddChild(s.DetailIdContainer);

        iconRow.AddChild(nameCol);
        inner.AddChild(iconRow);

        // ── Description ──
        s.DetailDesc = KitLibTheme.CreateGameBbcodeLabel();
        s.DetailDesc.CustomMinimumSize = new Vector2(0, 50);
        s.DetailDesc.AddThemeFontSizeOverride("normal_font_size", 11);
        s.DetailDesc.AddThemeColorOverride("default_color", KitLibTheme.TextSecondary);
        inner.AddChild(s.DetailDesc);

        inner.AddChild(MakeDivider());

        // ── Combat warning (shown when not in combat) ──
        s.CombatWarningLabel = new Label {
            Text = I18N.T("power.combat_only", "⚠  Powers only work during combat"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Visible = false,
        };
        s.CombatWarningLabel.AddThemeFontSizeOverride("font_size", 11);
        s.CombatWarningLabel.AddThemeColorOverride("font_color", new Color(1f, 0.78f, 0.28f));
        inner.AddChild(s.CombatWarningLabel);

        // ── Target buttons ──
        var targetHdr = new Label { Text = I18N.T("power.target.label", "Target") };
        targetHdr.AddThemeFontSizeOverride("font_size", 11);
        targetHdr.AddThemeColorOverride("font_color", KitLibTheme.TextPrimary);
        inner.AddChild(targetHdr);

        var targetRow = new VBoxContainer();
        targetRow.AddThemeConstantOverride("separation", 4);
        s.BtnSelf = MakeTargetButton(I18N.T("power.target.self", "Self"));
        s.BtnAllEnemies = MakeTargetButton(I18N.T("power.target.allEnemies", "All Enemies"));
        s.BtnAllies = MakeTargetButton(I18N.T("power.target.allies", "Allies"));
        s.BtnSelf.Pressed += () => { s.Target = PowerTarget.Self; SyncTargetButtons(s); };
        s.BtnAllEnemies.Pressed += () => { s.Target = PowerTarget.AllEnemies; SyncTargetButtons(s); };
        s.BtnAllies.Pressed += () => { s.Target = PowerTarget.Allies; SyncTargetButtons(s); };
        targetRow.AddChild(s.BtnSelf);
        targetRow.AddChild(s.BtnAllEnemies);
        targetRow.AddChild(s.BtnAllies);
        inner.AddChild(targetRow);
        SyncTargetButtons(s);

        // ── Amount row ──
        var amountRow = new HBoxContainer();
        amountRow.AddThemeConstantOverride("separation", 8);
        var amountLbl = new Label {
            Text = I18N.T("power.amount", "Amount"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        amountLbl.AddThemeFontSizeOverride("font_size", 12);
        amountLbl.AddThemeColorOverride("font_color", KitLibTheme.TextPrimary);
        amountRow.AddChild(amountLbl);
        s.AmountSpin = new SpinBox { MinValue = 1, MaxValue = 999, Value = 1, Step = 1, CustomMinimumSize = new Vector2(88, 28) };
        s.AmountSpin.ValueChanged += v => s.Amount = (int)v;
        amountRow.AddChild(s.AmountSpin);
        inner.AddChild(amountRow);

        // ── Apply button ──
        s.ApplyBtn = new Button {
            Text = I18N.T("power.apply", "Apply Power"),
            Disabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 34),
        };
        ApplyBtnStyle(s.ApplyBtn);
        s.ApplyBtn.Pressed += () => {
            if (s.Selected == null) return;
            if (s.MpItemSync && !MpCheatSession.CanUseMultiplayerCheats) return;
            var target = TargetPlayer();
            TaskHelper.RunSafely(ApplyAsync());

            async System.Threading.Tasks.Task ApplyAsync() {
                var apiTarget = s.Target switch {
                    PowerTarget.AllEnemies => KitLibPowerTarget.AllEnemies,
                    PowerTarget.Allies => KitLibPowerTarget.Allies,
                    _ => KitLibPowerTarget.Self,
                };
                var result = await PowerBridge.TryAddPower(new KitLibAddPowerRequest(
                    ((AbstractModel)s.Selected!).Id.Entry ?? "",
                    s.Amount,
                    apiTarget,
                    target.NetId));
                if (!result.Ok)
                    KitLog.Info("MpCheat", $"Power apply failed: {result.Error}");
                RefreshCurrentPowers(s);
            }
        };
        if (s.MpItemSync && !MpCheatSession.IsHost)
            s.ApplyBtn.TooltipText = I18N.T(
                "mpcheat.powerAdd.clientTooltip",
                "Requests host to sync apply power to your character.");
        inner.AddChild(s.ApplyBtn);

        // ── Add to Auto-Apply button ──
        s.AutoApplyBtn = new Button {
            Text = I18N.T("power.autoApply.add", "Add to Auto-Apply"),
            Disabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 30),
        };
        AutoApplyBtnStyle(s.AutoApplyBtn);
        if (s.MpItemSync)
            MpCheatUi.ApplyMultiplayerUnsupported(
                s.AutoApplyBtn,
                "mpcheat.power.autoApply.mpDisabled",
                "Auto-Apply is not synced in multiplayer.");
        s.AutoApplyBtn.Pressed += () => {
            if (s.Selected == null) return;
            var powerId = ((AbstractModel)s.Selected).Id.Entry;
            var target = s.Target switch {
                PowerTarget.AllEnemies => HookTargetType.AllEnemies,
                PowerTarget.Allies => HookTargetType.Allies,
                _ => HookTargetType.Player
            };
            var entry = new HookEntry {
                Name = PowerActions.GetPowerDisplayName(s.Selected),
                Trigger = TriggerType.CombatStart,
                Actions = [new HookAction
                {
                    Type     = ActionType.ApplyPower,
                    TargetId = powerId,
                    Amount   = s.Amount,
                    Target   = target,
                }],
            };
            SettingsStore.Current.Hooks.Add(entry);
            SettingsStore.Save();
            RefreshAutoApplyList(s);
        };
        inner.AddChild(s.AutoApplyBtn);

        inner.AddChild(MakeDivider());

        // ── Active powers on player ──
        var curHdr = new HBoxContainer();
        curHdr.AddThemeConstantOverride("separation", 8);
        var curLbl = new Label {
            Text = I18N.T("power.current", "Active Powers"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        curLbl.AddThemeFontSizeOverride("font_size", 11);
        curLbl.AddThemeColorOverride("font_color", KitLibTheme.TextPrimary);
        curHdr.AddChild(curLbl);

        var clearBtn = new Button { Text = I18N.T("power.clear_all", "Clear All"), FocusMode = Control.FocusModeEnum.None };
        clearBtn.AddThemeFontSizeOverride("font_size", 10);
        clearBtn.Pressed += () => {
            if (s.MpItemSync && !MpCheatSession.CanUseMultiplayerCheats) return;
            var target = TargetPlayer();
            if (target.Creature == null) return;
            TaskHelper.RunSafely(ClearAsync());

            async System.Threading.Tasks.Task ClearAsync() {
                var result = await PowerBridge.TryClearPowers(target.NetId);
                if (!result.Ok)
                    KitLog.Info("MpCheat", $"Power clear failed: {result.Error}");
                RefreshCurrentPowers(s);
            }
        };
        curHdr.AddChild(clearBtn);
        inner.AddChild(curHdr);

        var curScroll = new ScrollContainer {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(0, 60),
        };
        s.CurrentPowersList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        s.CurrentPowersList.AddThemeConstantOverride("separation", 4);
        curScroll.AddChild(s.CurrentPowersList);
        inner.AddChild(curScroll);

        inner.AddChild(MakeDivider());

        // ── Auto-Apply list ──
        var autoHdr = new HBoxContainer();
        autoHdr.AddThemeConstantOverride("separation", 8);
        var autoLbl = new Label {
            Text = I18N.T("power.autoApply.title", "Auto-Apply (Combat Start)"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        autoLbl.AddThemeFontSizeOverride("font_size", 11);
        autoLbl.AddThemeColorOverride("font_color", KitLibTheme.TextPrimary);
        autoHdr.AddChild(autoLbl);

        var autoClearBtn = new Button { Text = I18N.T("power.autoApply.clearAll", "Clear All"), FocusMode = Control.FocusModeEnum.None };
        autoClearBtn.AddThemeFontSizeOverride("font_size", 10);
        autoClearBtn.Pressed += () => {
            SettingsStore.Current.Hooks.RemoveAll(h =>
                h.Trigger == TriggerType.CombatStart &&
                h.Actions.Count == 1 &&
                h.Actions[0].Type == ActionType.ApplyPower);
            SettingsStore.Save();
            RefreshAutoApplyList(s);
        };
        autoHdr.AddChild(autoClearBtn);
        inner.AddChild(autoHdr);

        var autoScroll = new ScrollContainer {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(0, 50),
        };
        s.AutoApplyList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        s.AutoApplyList.AddThemeConstantOverride("separation", 4);
        autoScroll.AddChild(s.AutoApplyList);
        inner.AddChild(autoScroll);

        RefreshCurrentPowers(s);
        RefreshAutoApplyList(s);
    }

    // ─────────────────────────────── Grid rebuild ───────────────────────────────

    private static void Rebuild(State s) {
        foreach (var child in s.Grid.GetChildren())
            ((Node)child).QueueFree();

        var list = s.AllPowers.AsEnumerable();

        if (s.TypeFilter.HasValue)
            list = list.Where(p => p.Type == s.TypeFilter.Value);

        list = list.Where(p => ContentModResolver.MatchesModSourceFilter(
            ContentModResolver.Resolve(p),
            s.ActiveModSourceFilters,
            s.ExcludedModSourceFilters));

        if (!string.IsNullOrWhiteSpace(s.SearchText))
            list = list.Where(p => PowerActions.GetPowerDisplayName(p)
                .Contains(s.SearchText, StringComparison.OrdinalIgnoreCase));

        s.Filtered = list.ToList();

        // Reselect tile if previously selected power is still visible
        s.SelectedFrame = null;

        foreach (var power in s.Filtered)
            s.Grid.AddChild(CreatePowerTile(power, s));

        s.CountLabel.Text = I18N.T("power.count", "{0} powers", s.Filtered.Count);
    }

    private static void UpdateGridColumns(State s) {
        var available = s.GridScroll.Size.X;
        if (available <= 0) return;
        var cols = Math.Max(1, (int)((available + GridHSep) / (TileMinWidth + GridHSep)));
        if (s.Grid.Columns != cols)
            s.Grid.Columns = cols;
    }

    // ─────────────────────────────── Power tile ───────────────────────────────

    private static Control CreatePowerTile(PowerModel power, State s) {
        var typeCol = TypeColor(power.Type);
        var name = PowerActions.GetPowerDisplayName(power);

        var outer = new VBoxContainer {
            CustomMinimumSize = new Vector2(TileMinWidth, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            TooltipText = name,
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        outer.AddThemeConstantOverride("separation", 4);

        // ── Icon frame ──
        var frameCenter = new CenterContainer {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, TileMinWidth),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var frameSize = TileMinWidth - 4f;
        var frameHost = new Control {
            CustomMinimumSize = new Vector2(frameSize, frameSize),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };

        var frame = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        frame.AddThemeStyleboxOverride("panel", MakeFrameStyle(ColFrameBg, typeCol, 0.40f));
        frame.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        frameHost.AddChild(frame);

        // Icon
        Texture2D? iconTex = null;
        try { iconTex = power.Icon; } catch { /* missing atlas entry */ }

        if (iconTex != null) {
            frameHost.AddChild(new TextureRect {
                Texture = iconTex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(IconSize, IconSize),
                Position = new Vector2((frameSize - IconSize) / 2f, (frameSize - IconSize) / 2f),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            });
        }
        else {
            frameHost.AddChild(new ColorRect {
                Color = typeCol.Darkened(0.5f),
                CustomMinimumSize = new Vector2(IconSize, IconSize),
                Position = new Vector2((frameSize - IconSize) / 2f, (frameSize - IconSize) / 2f),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            });
        }

        frameCenter.AddChild(frameHost);
        outer.AddChild(frameCenter);

        // ── Name ──
        var nameColor = typeCol.Lerp(ColLight, 0.45f);
        var label = new Label {
            Text = name,
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 26),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", 10);
        label.AddThemeColorOverride("font_color", nameColor);
        outer.AddChild(label);

        // ── Mouse interaction ──
        outer.MouseEntered += () => {
            if (s.SelectedFrame != frame)
                frame.AddThemeStyleboxOverride("panel", MakeFrameStyle(ColFrameHover, typeCol, 0.70f));
        };
        outer.MouseExited += () => {
            if (s.SelectedFrame != frame)
                frame.AddThemeStyleboxOverride("panel", MakeFrameStyle(ColFrameBg, typeCol, 0.40f));
        };
        outer.GuiInput += evt => {
            if (evt is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left && mb.Pressed)
                SelectTile(s, frame, power, typeCol);
        };

        return outer;
    }

    private static void SelectTile(State s, Panel newFrame, PowerModel power, Color typeCol) {
        if (s.SelectedFrame != null && s.Selected != null) {
            var oldCol = TypeColor(s.Selected.Type);
            s.SelectedFrame.AddThemeStyleboxOverride("panel", MakeFrameStyle(ColFrameBg, oldCol, 0.40f));
        }

        s.Selected = power;
        s.SelectedFrame = newFrame;
        newFrame.AddThemeStyleboxOverride("panel", MakeFrameStyle(ColFrameSelected, typeCol, 0.95f));

        ShowPowerDetail(s, power);
        s.Dual.OpenExtension();
    }

    // ─────────────────────────────── Detail update ───────────────────────────────

    private static void ClearDetail(State s) {
        if (s.Dual.ExtSlot.Visible)
            s.Dual.CloseExtension();
        if (s.SelectedFrame != null && s.Selected != null) {
            var oldCol = TypeColor(s.Selected.Type);
            s.SelectedFrame.AddThemeStyleboxOverride("panel", MakeFrameStyle(ColFrameBg, oldCol, 0.40f));
        }
        s.Selected = null;
        s.SelectedFrame = null;
        ShowEmptyDetail(s);
    }

    private static Button BuildExtensionBackHeader(VBoxContainer extVbox) {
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
        backBtn.AddThemeColorOverride("font_color", KitLibTheme.TextPrimary);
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

    private static void ShowEmptyDetail(State s) {
        s.DetailName.Text = I18N.T("power.detail.placeholder", "Select a power");
        s.DetailTypeBadge.Text = "";
        s.DetailStackBadge.Text = "";
        s.DetailDesc.Text = "";
        s.DetailIcon.Visible = false;
        s.DetailIconFallback.Visible = true;
        foreach (var c in s.DetailIdContainer.GetChildren()) ((Node)c).QueueFree();
        s.ApplyBtn.Disabled = true;
        s.AutoApplyBtn.Disabled = true;
        s.CombatWarningLabel.Visible = false;
    }

    private static void ShowPowerDetail(State s, PowerModel power) {
        s.DetailName.Text = PowerActions.GetPowerDisplayName(power);

        var typeCol = TypeColor(power.Type);
        s.DetailTypeBadge.Text = power.Type.ToString();
        s.DetailTypeBadge.AddThemeColorOverride("font_color", typeCol);

        s.DetailStackBadge.Text = power.StackType.ToString();
        s.DetailStackBadge.AddThemeColorOverride("font_color", KitLibTheme.TextPrimary);

        // ID row
        foreach (var c in s.DetailIdContainer.GetChildren()) ((Node)c).QueueFree();
        var powerId = ((AbstractModel)power).Id.Entry;
        if (!string.IsNullOrEmpty(powerId))
            s.DetailIdContainer.AddChild(KitLibTheme.CreateCopyableIdRow(powerId));
        s.DetailIdContainer.AddChild(BrowserDetailHelpers.CreateModSourceRow(ContentModResolver.Resolve(power)));

        // Icon — try BigIcon first, fall back to atlas Icon
        Texture2D? icon = null;
        try { icon = power.BigIcon; } catch { }
        if (icon == null) { try { icon = power.Icon; } catch { } }

        if (icon != null) {
            s.DetailIcon.Texture = icon;
            s.DetailIcon.Visible = true;
            s.DetailIconFallback.Visible = false;
        }
        else {
            s.DetailIcon.Visible = false;
            s.DetailIconFallback.Visible = true;
            s.DetailIconFallback.Color = typeCol.Darkened(0.5f);
        }

        // Description
        try {
            var raw = power.Description?.GetFormattedText();
            s.DetailDesc.Text = string.IsNullOrEmpty(raw)
                ? I18N.T("power.no_desc", "(No description)")
                : KitLibTheme.ConvertGameBbcode(raw);
        }
        catch { s.DetailDesc.Text = I18N.T("power.no_desc", "(No description)"); }

        s.ApplyBtn.Disabled = false;
        s.AutoApplyBtn.Disabled = false;

        // Show combat warning if not in combat
        var inCombat = CombatManager.Instance?.IsInProgress ?? false;
        s.CombatWarningLabel.Visible = !inCombat;

        RefreshCurrentPowers(s);
    }

    private static void RefreshCurrentPowers(State s) {
        var player = EffectivePlayer(s);
        foreach (var child in s.CurrentPowersList.GetChildren())
            ((Node)child).QueueFree();

        var powers = player.Creature?.Powers?.Where(p => p != null).ToArray() ?? [];

        if (powers.Length == 0) {
            var none = new Label { Text = I18N.T("power.none_active", "No active powers") };
            none.AddThemeFontSizeOverride("font_size", 11);
            none.AddThemeColorOverride("font_color", KitLibTheme.TextPrimary);
            s.CurrentPowersList.AddChild(none);
            return;
        }

        foreach (var p in powers) {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);

            // Small icon
            Texture2D? tex = null;
            try { tex = p.Icon; } catch { }
            if (tex != null) {
                row.AddChild(new TextureRect {
                    Texture = tex,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    CustomMinimumSize = new Vector2(18, 18),
                });
            }

            var col = TypeColor(p.Type);
            var nameLabel = new Label {
                Text = $"{PowerActions.GetPowerDisplayName(p)}  ×{p.Amount}",
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                VerticalAlignment = VerticalAlignment.Center,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
            };
            nameLabel.AddThemeFontSizeOverride("font_size", 11);
            nameLabel.AddThemeColorOverride("font_color", col.Lerp(ColLight, 0.4f));
            row.AddChild(nameLabel);

            var removeBtn = new Button {
                Text = "×",
                CustomMinimumSize = new Vector2(24, 22),
                FocusMode = Control.FocusModeEnum.None,
            };
            removeBtn.AddThemeFontSizeOverride("font_size", 13);
            var captured = p;
            removeBtn.Pressed += () => {
                if (s.MpItemSync && !MpCheatSession.CanUseMultiplayerCheats) return;
                var powerId = ((AbstractModel)captured).Id.Entry ?? "";
                TaskHelper.RunSafely(RemoveAsync());

                async System.Threading.Tasks.Task RemoveAsync() {
                    var result = await PowerBridge.TryRemovePower(powerId, player.NetId);
                    if (!result.Ok)
                        KitLog.Info("MpCheat", $"Power remove failed: {result.Error}");
                    RefreshCurrentPowers(s);
                }
            };
            row.AddChild(removeBtn);

            s.CurrentPowersList.AddChild(row);
        }
    }

    // ─────────────────────────────── Target buttons ───────────────────────────────

    private static void SyncTargetButtons(State s) {
        SetTargetActive(s.BtnSelf, s.Target == PowerTarget.Self);
        SetTargetActive(s.BtnAllEnemies, s.Target == PowerTarget.AllEnemies);
        SetTargetActive(s.BtnAllies, s.Target == PowerTarget.Allies);
    }

    private static void SetTargetActive(Button btn, bool active) {
        btn.AddThemeColorOverride("font_color", active ? KitLibTheme.Accent : KitLibTheme.Subtle);
        btn.AddThemeStyleboxOverride("normal", MakeTargetStyle(active ? KitLibTheme.AccentAlpha : KitLibTheme.PanelBorder));
        btn.AddThemeStyleboxOverride("hover", MakeTargetStyle(active ? KitLibTheme.Accent : new Color(0.4f, 0.4f, 0.55f)));
    }

    private static StyleBoxFlat MakeTargetStyle(Color borderCol) => new() {
        BgColor = new Color(0.16f, 0.16f, 0.22f),
        CornerRadiusTopLeft = 5,
        CornerRadiusTopRight = 5,
        CornerRadiusBottomLeft = 5,
        CornerRadiusBottomRight = 5,
        BorderWidthTop = 1,
        BorderWidthBottom = 1,
        BorderWidthLeft = 1,
        BorderWidthRight = 1,
        BorderColor = borderCol,
        ContentMarginLeft = 6,
        ContentMarginRight = 6,
        ContentMarginTop = 4,
        ContentMarginBottom = 4,
    };

    private static Button MakeTargetButton(string label) => new() {
        Text = label,
        FocusMode = Control.FocusModeEnum.None,
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        CustomMinimumSize = new Vector2(0, 28),
    };

    // ─────────────────────────────── Helpers ───────────────────────────────

    private static StyleBoxFlat MakeFrameStyle(Color bg, Color border, float borderAlpha) => new() {
        BgColor = bg,
        CornerRadiusTopLeft = FrameRadius,
        CornerRadiusTopRight = FrameRadius,
        CornerRadiusBottomLeft = FrameRadius,
        CornerRadiusBottomRight = FrameRadius,
        BorderWidthTop = 2,
        BorderWidthBottom = 2,
        BorderWidthLeft = 2,
        BorderWidthRight = 2,
        BorderColor = border with { A = borderAlpha },
    };

    private static Label MakeBadgeLabel(string text, Color col) {
        var lbl = new Label { Text = text };
        lbl.AddThemeFontSizeOverride("font_size", 10);
        lbl.AddThemeColorOverride("font_color", col);
        return lbl;
    }

    private static void ApplyBtnStyle(Button btn) {
        var style = new StyleBoxFlat {
            BgColor = new Color(0.28f, 0.48f, 0.72f, 0.90f),
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
        };
        var hoverStyle = new StyleBoxFlat {
            BgColor = new Color(0.35f, 0.58f, 0.85f, 0.95f),
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
        };
        btn.AddThemeStyleboxOverride("normal", style);
        btn.AddThemeStyleboxOverride("pressed", style);
        btn.AddThemeStyleboxOverride("hover", hoverStyle);
        btn.AddThemeFontSizeOverride("font_size", 13);
        btn.AddThemeColorOverride("font_color", ColLight);
    }

    private static Color TypeColor(PowerType type) => type switch {
        PowerType.Buff => ColBuff,
        PowerType.Debuff => ColDebuff,
        _ => ColNone,
    };

    private static ColorRect MakeDivider() => new() {
        Color = KitLibTheme.Separator,
        CustomMinimumSize = new Vector2(0, 1),
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
    };

    // ─────────────────────────────── Auto-Apply list ───────────────────────────────

    private static void RefreshAutoApplyList(State s) {
        foreach (var child in s.AutoApplyList.GetChildren())
            ((Node)child).QueueFree();

        var hooks = SettingsStore.Current.Hooks;
        var autoBuffs = hooks
            .Where(h => h.Actions.Any(a => a.Type == ActionType.ApplyPower))
            .ToList();

        if (autoBuffs.Count == 0) {
            var none = new Label { Text = I18N.T("power.autoApply.empty", "No auto-apply rules") };
            none.AddThemeFontSizeOverride("font_size", 11);
            none.AddThemeColorOverride("font_color", KitLibTheme.TextPrimary);
            s.AutoApplyList.AddChild(none);
            return;
        }

        foreach (var hook in autoBuffs) {
            foreach (var action in hook.Actions.Where(a => a.Type == ActionType.ApplyPower)) {
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 6);

                var triggerLabel = new Label {
                    Text = GetTriggerShortLabel(hook.Trigger),
                    CustomMinimumSize = new Vector2(18, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                triggerLabel.AddThemeFontSizeOverride("font_size", 9);
                triggerLabel.AddThemeColorOverride("font_color", KitLibTheme.Accent);
                row.AddChild(triggerLabel);

                var targetCol = action.Target switch {
                    HookTargetType.AllEnemies => ColDebuff,
                    HookTargetType.Allies => new Color(0.45f, 0.65f, 0.85f),
                    _ => ColBuff
                };

                var nameLabel = new Label {
                    Text = $"{action.TargetId}  x{action.Amount}",
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                    VerticalAlignment = VerticalAlignment.Center,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                };
                nameLabel.AddThemeFontSizeOverride("font_size", 11);
                nameLabel.AddThemeColorOverride("font_color", targetCol.Lerp(ColLight, 0.4f));
                row.AddChild(nameLabel);

                var targetTag = new Label {
                    Text = GetTargetShortLabel(action.Target),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                targetTag.AddThemeFontSizeOverride("font_size", 9);
                targetTag.AddThemeColorOverride("font_color", KitLibTheme.TextPrimary);
                row.AddChild(targetTag);

                var toggleBtn = new CheckButton {
                    ButtonPressed = hook.Enabled,
                    FocusMode = Control.FocusModeEnum.None,
                    CustomMinimumSize = new Vector2(40, 22),
                };
                var capturedHook = hook;
                toggleBtn.Toggled += on => {
                    capturedHook.Enabled = on;
                    SettingsStore.Save();
                };
                row.AddChild(toggleBtn);

                var removeBtn = new Button {
                    Text = "×",
                    CustomMinimumSize = new Vector2(24, 22),
                    FocusMode = Control.FocusModeEnum.None,
                };
                removeBtn.AddThemeFontSizeOverride("font_size", 13);
                removeBtn.Pressed += () => {
                    SettingsStore.Current.Hooks.Remove(capturedHook);
                    SettingsStore.Save();
                    RefreshAutoApplyList(s);
                };
                row.AddChild(removeBtn);

                s.AutoApplyList.AddChild(row);
            }
        }
    }

    private static string GetTriggerShortLabel(TriggerType t) => t switch {
        TriggerType.CombatStart => I18N.T("hook.trigger.combatStart.short", "⚔"),
        TriggerType.CombatEnd => I18N.T("hook.trigger.combatEnd.short", "🏁"),
        TriggerType.TurnStart => I18N.T("hook.trigger.turnStart.short", "▶"),
        TriggerType.TurnEnd => I18N.T("hook.trigger.turnEnd.short", "⏸"),
        TriggerType.OnDraw => I18N.T("hook.trigger.onDraw.short", "🂠"),
        TriggerType.OnDamageDealt => I18N.T("hook.trigger.onDamageDealt.short", "💥"),
        TriggerType.OnDamageTaken => I18N.T("hook.trigger.onDamageTaken.short", "🩸"),
        TriggerType.OnPotionUsed => I18N.T("hook.trigger.onPotionUsed.short", "🧪"),
        _ => "?"
    };

    private static string GetTargetShortLabel(HookTargetType t) => t switch {
        HookTargetType.Player => I18N.T("hook.target.player.short", "P"),
        HookTargetType.AllEnemies => I18N.T("hook.target.enemies.short", "E"),
        HookTargetType.Allies => I18N.T("hook.target.allies.short", "A"),
        _ => "?"
    };

    private static void AutoApplyBtnStyle(Button btn) {
        var style = new StyleBoxFlat {
            BgColor = new Color(0.25f, 0.55f, 0.38f, 0.85f),
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
        };
        var hoverStyle = new StyleBoxFlat {
            BgColor = new Color(0.32f, 0.65f, 0.45f, 0.95f),
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
        };
        btn.AddThemeStyleboxOverride("normal", style);
        btn.AddThemeStyleboxOverride("pressed", style);
        btn.AddThemeStyleboxOverride("hover", hoverStyle);
        btn.AddThemeFontSizeOverride("font_size", 12);
        btn.AddThemeColorOverride("font_color", ColLight);
    }
}
