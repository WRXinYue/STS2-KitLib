using Godot;
using KitLib.Abstractions.Host;
using KitLib.Commands;
using KitLib.Host;
using KitLib.Replay;
using KitLib.Settings;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Debug;

namespace KitLib.UI;

internal sealed partial class CommandPalette : CanvasLayer {
    sealed record Item(string Command, string Summary, Action Run);
    static CommandPalette? _current;
    internal static bool IsOpen => _current != null && IsInstanceValid(_current);
    readonly LineEdit _query = new() { ClearButtonEnabled = true, MaxLength = 240 };
    readonly Label _footer = new() { ClipText = true };
    readonly List<Item> _items = new();
    readonly List<Button> _rows = new();
    readonly PanelContainer _box = new();
    Control? _previous;
    (string Id, string Title)[]? _cards;
    int _selected;
    int _first;
    bool _busy;
    bool _confirm;
    bool _closing;
    static string L(string en, string zh) => I18N.LangCode == "zhs" ? zh : en;

    static bool Shortcut(InputEventKey key) =>
        !key.AltPressed && !key.ShiftPressed && (key.Keycode == Key.K && (key.CtrlPressed || key.MetaPressed)
        || (key.Keycode == Key.Slash || key.PhysicalKeycode == Key.Slash || key.Unicode == '/') && !key.CtrlPressed && !key.MetaPressed && !OfficialGameInput.UsesPlayerKeyboardShortcut(key.Keycode));

    internal static bool TryOpen(InputEventKey key, Viewport viewport) {
        if (!SettingsStore.Current.HotkeysEnabled || !KitLibState.IsActive || IsOpen ||
            !Shortcut(key) || viewport.GuiGetFocusOwner() is LineEdit or TextEdit ||
            NDevConsole.IsConsoleVisible || NGame.IsTrailerMode || !NGame.IsGameFocusedWindow() ||
            NGame.Instance?.Transition?.InTransition == true) return false;
        var root = viewport.GetTree().Root;
        viewport.SetInputAsHandled();
        // Let the opening keystroke finish before focusing the editor.
        Callable.From(() => {
            if (!IsOpen && IsInstanceValid(root) && root.IsInsideTree())
                root.AddChild(new CommandPalette());
        }).CallDeferred();
        return true;
    }

    // Satellite builds use GodotSharp without generated virtual callbacks.
    public CommandPalette() {
        Ready += Build;
        TreeExiting += Disconnect;
    }

    void Build() {
        _current = this;
        DevPerfOverlayUI.SyncExisting();
        Layer = 110;
        ProcessMode = ProcessModeEnum.Always;
        _previous = GetViewport().GuiGetFocusOwner();
        var outside = new Control { MouseFilter = Control.MouseFilterEnum.Stop };
        AddChild(outside);
        outside.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        outside.GuiInput += e => {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) Close();
        };
        outside.AddChild(_box);
        _box.MouseFilter = Control.MouseFilterEnum.Stop;
        var surface = new StyleBoxFlat { BgColor = new Color("181a1dfb"), BorderColor = new Color("505457"), ShadowSize = 18 };
        surface.SetCornerRadiusAll(20);
        surface.SetBorderWidthAll(1);
        surface.SetContentMarginAll(14);
        _box.AddThemeStyleboxOverride("panel", surface);
        var list = new VBoxContainer();
        _box.AddChild(list);
        _query.PlaceholderText = L("Search KitLib or enter a command…", "搜索工具或输入 / 命令…");
        _query.AddThemeFontSizeOverride("font_size", 23);
        _query.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        _query.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        _query.CustomMinimumSize = new Vector2(0, 54);
        list.AddChild(_query);
        list.AddChild(new HSeparator());
        var active = new StyleBoxFlat { BgColor = new Color("35393d") };
        active.SetCornerRadiusAll(10);
        for (int i = 0; i < 8; i++) {
            var index = i;
            var row = new Button {
                Flat = true,
                Alignment = HorizontalAlignment.Left,
                ClipText = true,
                FocusMode = Control.FocusModeEnum.None,
                CustomMinimumSize = new Vector2(0, 43)
            };
            row.AddThemeFontSizeOverride("font_size", 17);
            row.AddThemeStyleboxOverride("hover", active);
            row.Pressed += () => Execute(_first + index);
            _rows.Add(row);
            list.AddChild(row);
        }
        list.AddChild(new HSeparator());
        _footer.AddThemeColorOverride("font_color", new Color("aabac2"));
        _footer.AddThemeFontSizeOverride("font_size", 15);
        _footer.CustomMinimumSize = new Vector2(0, 33);
        list.AddChild(_footer);
        _query.TextChanged += _ => Refresh();
        _query.GuiInput += OnKey;
        _query.KeepEditingOnTextSubmit = true;
        _query.TextSubmitted += _ => {
            if (!_query.HasImeText()) Execute(_selected);
        };
        GetTree().ProcessFrame += CheckScene;
        _box.GuiInput += e => {
            if (e is InputEventMouseButton { Pressed: true } mouse) {
                if (mouse.ButtonIndex == MouseButton.WheelDown) Move(1);
                if (mouse.ButtonIndex == MouseButton.WheelUp) Move(-1);
            }
        };
        GetViewport().SizeChanged += Layout;
        Layout();
        Refresh();
        _query.GrabFocus();
        _box.Modulate = new Color(1, 1, 1, 0);
        var tween = CreateTween().SetParallel();
        tween.TweenProperty(_box, "modulate:a", 1f, 0.12);
        tween.TweenProperty(_box, "position:y", _box.Position.Y, 0.15).From(_box.Position.Y - 10).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
    }

    void Layout() {
        var size = GetViewport().GetVisibleRect().Size;
        var scale = Math.Min(1.25f, Math.Min((size.X - 24) / 740f, size.Y / 670f));
        _box.Scale = Vector2.One * scale;
        _box.Size = new Vector2(740, 0);
        _box.Position = new Vector2((size.X - 740 * scale) / 2, size.Y * 0.11f);
    }

    void CheckScene() {
        if (!_closing && (NGame.Instance?.Transition?.InTransition == true || !KitLibState.IsActive))
            Close(false);
    }

    void Disconnect() {
        GetTree().ProcessFrame -= CheckScene;
        GetViewport().SizeChanged -= Layout;
        if (_current == this) {
            _current = null;
            if (!GetTree().Root.IsQueuedForDeletion()) DevPerfOverlayUI.SyncExisting();
        }
    }

    void Close(bool restore = true) {
        if (_closing) return;
        _closing = true;
        _query.ReleaseFocus();
        Hide();
        QueueFree();
        if (restore && IsInstanceValid(_previous) && _previous!.IsInsideTree() && _previous.IsVisibleInTree())
            _previous.GrabFocus();
    }

    void OnKey(InputEvent input) {
        if (_closing || input is not InputEventKey { Pressed: true } k || _query.HasImeText()) return;
        switch (k.Keycode) {
            case Key.Enter or Key.KpEnter when k.Echo:
                break;
            case Key.Escape:
                if (_confirm) Refresh(); else Close();
                break;
            case Key.Up: Move(-1); break;
            case Key.Down: Move(1); break;
            case Key.Tab:
                if (!_busy && !_confirm && _items.Count > 0) Fill(_items[_selected].Command + " ");
                break;
            case Key.F3 when !k.AltPressed && !k.CtrlPressed && !k.MetaPressed:
            case Key.P when k.CtrlPressed && k.ShiftPressed && !k.AltPressed && !k.MetaPressed:
                if (k.Echo) break;
                _query.ReleaseFocus();
                if (Hotkeys.DevPerfHotkeys.TryHandle(k, GetViewport())) Close(); else _query.GrabFocus();
                break;
            case Key.K when Shortcut(k): Close(); break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }

    void Move(int step) {
        if (_items.Count == 0) return;
        _selected = (_selected + step + _items.Count) % _items.Count;
        DrawRows();
    }

    void DrawRows() {
        _first = Math.Clamp(_first, Math.Max(0, _selected - _rows.Count + 1), _selected);
        if (_items.Count > _rows.Count) Message($"{_first + 1}–{Math.Min(_first + _rows.Count, _items.Count)} / {_items.Count}    ↑ ↓    Tab    Enter    Esc    /help");
        for (int i = 0; i < _rows.Count; i++) {
            var row = _rows[i];
            var index = i + _first;
            row.Visible = index < _items.Count;
            if (!row.Visible) continue;
            var item = _items[index];
            row.Text = "   " + item.Command + "     " + item.Summary;
            row.TooltipText = item.Command + "\n" + item.Summary;
            row.Flat = index != _selected;
            row.AddThemeStyleboxOverride("normal", row.GetThemeStylebox("hover"));
            row.AddThemeColorOverride("font_color", index == _selected ? new Color("97ffe3") : Colors.White);
        }
        _box.ResetSize();
        _box.Size = new Vector2(740, _box.Size.Y);
    }

    void Execute(int index) {
        if (_busy || _closing || index < 0 || index >= _items.Count) return;
        try { _items[index].Run(); }
        catch (Exception ex) { Message(ex.Message); }
    }

    void Fill(string text) {
        _query.Text = text;
        _query.CaretColumn = text.Length;
        Refresh();
        _query.GrabFocus();
    }

    void Message(string text) {
        _footer.Text = text;
        _footer.TooltipText = text;
    }

    void Refresh() {
        _items.Clear();
        _first = _selected = 0;
        _confirm = false;
        var input = _query.Text.TrimStart();
        Message(L("KitLib    ↑ ↓ Select    Tab Complete    Enter Open    Esc Close    /help",
            "KitLib    ↑ ↓ 选择    Tab 补全    Enter 打开    Esc 关闭    /help 帮助"));
        try {
            if (input.StartsWith("/add card ", StringComparison.OrdinalIgnoreCase)) AddRows(input);
            else Search(input.Trim());
            if (_items.Count == 0) Message(L("No matches. Try /help", "没有匹配项，输入 /help 查看手册"));
        }
        catch (Exception ex) { Message(ex.Message); }
        DrawRows();
    }


    void Minimal(bool enabled) {
        SettingsStore.SetMinimalHud(enabled);
        Close();
    }

    void Search(string input) {
        var query = input.TrimStart('/').ToLowerInvariant();
        if (query is "fps" or "f3") query = "debug";
        if (query is "help" or "?") {
            _items.Add(new("/add card BASH --hand", L("Preview one temporary card", "预览一张临时手牌"), () => Fill("/add card BASH --hand")));
            _items.Add(new("/add card BASH --", L("Choose a pile and options", "查看中英文参数与目标牌堆"), () => Fill("/add card BASH --")));
            _items.Add(new("/debug detail", L("Input and replay diagnostics", "查看输入和回放状态"), () => Fill("/debug detail")));
            _items.Add(new("/commands", L("All commands", "全部命令"), () => Fill("/")));
            var toggle = SettingsStore.Current.HotkeyTogglePerfHud.FormatLabel();
            Message(L($"Ctrl/⌘ K or /    {toggle} diagnostics    /debug detail    Tab complete",
                $"Ctrl/⌘ K 或 / 唤出    {toggle} 诊断    /debug detail 详情    Tab 补全"));
            return;
        }
        if (query == "commands") query = "";
        if (query is "加牌" or "添加卡牌") query = "add card";
        void Add(string id, string en, string zh, Action action, string aliases = "") {
            if (query.Length != 0 && !id.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                (input.StartsWith('/') || !($"{en} {zh} {aliases}".Contains(query, StringComparison.OrdinalIgnoreCase)
                  || aliases.Split(' ').Any(s => s.Length >= 2 && query.Contains(s))))) return;
            var item = new Item("/" + id, L(en, zh), action);
            if (id == query) _items.Insert(0, item);
            else _items.Add(item);
        }
        void Open(Action action) {
            action();
            Close(false);
        }
        void Tool(string id, string en, string zh, Action open, string aliases = "") {
            Add(id, en, zh, () => {
                if (KitLibState.InReplayRun || !Sts2RuntimeProfile.AllowHighRiskModules ||
                    KitLibPanelOps.CurrentGlobalUi is not { } ui || !IsInstanceValid(ui) || !ui.IsInsideTree()) {
                    Message(L("Requires an active, supported non-replay run.", "需要进入受支持的普通局或测试局。"));
                    return;
                }
                Open(open);
            }, aliases);
        }
        if (NGame.Instance?.MainMenu != null && !KitLibState.InReplayRun)
            Add("replay", "Open .mcr or .replay", "打开录像文件", () => {
                if (NGame.Instance?.MainMenu is { } menu && IsInstanceValid(menu) && menu.IsVisibleInTree())
                    Open(() => DevMainMenuUI.PlayReplay(menu));
                else Message(L("Return to the main menu.", "请先返回主菜单。"));
            }, "回放 录像 播放 录制");
        if (KitLibState.InReplayRun) {
            void Playback(string id, string en, string zh, Action action) =>
                Add(id, en, zh, () => {
                    if (CombatReplayPlayback.IsActive) Open(action);
                    else Message(L("Playback inactive.", "当前未在播放。"));
                });
            Playback("replay pause", "Pause / resume", "暂停或继续", CombatReplayPlayback.TogglePause);
            Playback("replay speed", "Cycle speed", "切换倍速", CombatReplayPlayback.CycleSpeed);
            Playback("replay step", "Next step", "下一步", CombatReplayPlayback.StepNext);
        }
        Tool("cards", "Browse and edit cards", "查看、编辑、升级和移除卡牌", DevPanel.OpenCards, "改牌 牌堆 手牌 卡片 卡牌");
        Add("add card", "Add a card by ID or name", "按 ID 或名称加牌", () => Fill("/add card "), "加牌 添加卡片 加卡");
        Tool("intent", "Inspect and edit enemy moves", "查看和编辑敌人意图", DevPanel.OpenEnemyIntent, "意图 敌人 行动");
        var binding = SettingsStore.Current.HotkeyTogglePerfHud.FormatLabel();
        Add("debug", $"Toggle diagnostics    {binding}", $"切换诊断信息    {binding}", () => Open(() =>
            DevPerfOverlayUI.SetPage(!SettingsStore.Current.PerfHudEnabled)), "帧率 卡顿 性能 fps f3 内存");
        Tool("logs", "Open logs", "查看日志与错误", DevPanel.OpenLogs, "报错 错误 日志");
        Add("help", "Command manual", "命令手册", () => Fill("/help"), "帮助 手册");
        Add("ui", "Toggle frame and rail", "显隐边框和侧栏", () => Open(() => KitLibScreenFrame.ToggleWrapShown(true)), "隐藏 侧栏 边框");
        Add("ui minimal", "Keep the frame and rail hidden", "默认收起边框、通知岛、侧栏和战斗环", () => Minimal(true), "极简 纯净");
        Add("ui restore", "Restore the frame and rail", "恢复默认界面", () => Minimal(false));
        Add("debug overview", "Performance and run", "性能与对局总览", () => Open(() => DevPerfOverlayUI.SetPage(true)));
        Add("debug detail", "Input and replay", "输入与回放诊断", () => Open(() => DevPerfOverlayUI.SetPage(true, true)));
        Add("debug off", "Hide diagnostics", "关闭诊断层", () => Open(() => DevPerfOverlayUI.SetPage(false)));
        Tool("logs export", "Export logs", "导出日志", DevPanel.OpenLogExport);
        Tool("relics", "Relic browser", "遗物管理", DevPanel.OpenRelics);
        Tool("enemies", "Enemy browser", "敌人管理", DevPanel.OpenEnemies);
        Tool("powers", "Powers", "能力管理", DevPanel.OpenPowers);
        Tool("potions", "Potions", "药水管理", DevPanel.OpenPotions);
        Tool("events", "Events", "事件浏览", DevPanel.OpenEvents);
        Tool("rooms", "Rooms", "房间浏览", DevPanel.OpenRooms);
        Tool("console", "Game console", "游戏原生命令", DevPanel.OpenConsole);
        Tool("presets", "Presets", "预设管理", DevPanel.OpenPresets);
        Tool("hooks", "Hooks", "查看补丁", DevPanel.OpenHooks);
    }

    void AddRows(string input) {
        if (KitLibState.InReplayRun || !Sts2RuntimeProfile.AllowHighRiskModules || !KitLib.RunInventory.RunInventoryBridge.IsAvailable ||
            !RunContext.TryGetRunAndPlayer(out var run, out var player)) {
            _items.Add(new("/help", L("Requires active run and Cheat module", "需要对局与 Cheat 模块，回放中禁用"), () => Fill("/help")));
            return;
        }
        var split = input.IndexOf(" --", StringComparison.Ordinal);
        var name = input[10..(split < 10 ? input.Length : split)].Trim().Trim('"');
        var options = split < 0 ? "" : input[split..];
        int last = input.LastIndexOf(' ');
        if (split >= 0 && input[(last + 1)..].StartsWith("--")) {
            var token = input[(last + 1)..];
            var matches = CardCommand.Options.Where(o => o.Flag.StartsWith(token, StringComparison.OrdinalIgnoreCase)
                || o.Alias.StartsWith(token)).ToArray();
            if (!matches.Any(o => o.Flag.Equals(token, StringComparison.OrdinalIgnoreCase) || o.Alias == token)) {
                foreach (var option in matches) {
                    var flag = option.Flag == "--count" ? "--count 2" : option.Flag;
                    var text = input[..(last + 1)] + flag;
                    _items.Add(new(text, option.Alias, () => Fill(text + " ")));
                }
                return;
            }
        }
        var parsed = CardCommand.Parse(input);
        if (parsed == null && (name.Length > 0 || options.Length > 0)) {
            _items.Add(new("/help", L("Invalid or conflicting flags", "参数无效或重复，查看示例"), () => Fill("/help")));
            Message(CardCommand.Usage);
            return;
        }
        _cards ??= CardCommandHandler.Catalog().ToArray();
        foreach (var hit in CardCommand.Match(_cards, name).Take(24)) {
            var text = "/add card " + hit.Id + options;
            if (parsed == null || !(hit.Id.Equals(name, StringComparison.OrdinalIgnoreCase)
                || ("CARD." + hit.Id).Equals(name, StringComparison.OrdinalIgnoreCase) || hit.Title == name)) {
                _items.Add(new(text, hit.Title, () => Fill(text)));
                continue;
            }
            var request = CardCommandHandler.Request(parsed, hit.Id);
            var combat = player.PlayerCombatState;
            string summary = $"{hit.Title} × {parsed.Count}   → {parsed.Target}   " +
                (parsed.Permanent ? L("Permanent", "永久") : L("Temporary", "临时")) + (parsed.Upgrade ? "   +1" : "");
            _items.Add(new(text, summary, () => {
                _confirm = true;
                _items.Clear();
                _first = _selected = 0;
                _items.Add(new(L("Confirm", "确认添加"), summary, () => {
                    if (!RunContext.TryGetRunAndPlayer(out var now, out var owner) || now != run || owner != player ||
                        player.PlayerCombatState != combat) {
                        Refresh();
                        Message(L("Run changed. Preview again.", "对局状态已变化，请重新预览。"));
                        return;
                    }
                    _ = Apply(request, parsed.Count);
                }));
                _items.Add(new("Esc", L("Cancel", "取消"), Refresh));
                Message(text);
                DrawRows();
            }));
        }
    }

    async Task Apply(KitLibAddCardRequest request, int count) {
        _busy = true;
        _query.Editable = false;
        _confirm = false;
        string status;
        try {
            var result = await CardCommandHandler.Execute(request, count);
            status = result.Ok ? $"+ {count}   {request.CardId}   → {request.Pile}" : result.Error ?? "Failed";
        }
        catch (Exception ex) { status = ex.Message; }
        if (!IsInstanceValid(this) || !IsInsideTree() || _closing) return;
        _busy = false;
        _query.Editable = true;
        Refresh();
        Message(status);
    }
}
