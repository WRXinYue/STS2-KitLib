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
    CardCommand? _picker;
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
        Layer = 1020;
        ProcessMode = ProcessModeEnum.Always;
        _previous = GetViewport().GuiGetFocusOwner();
        BuildChrome();
        _query.TextChanged += _ => Refresh();
        _query.GuiInput += OnKey;
        _query.KeepEditingOnTextSubmit = true;
        _query.TextSubmitted += _ => {
            if (!_query.HasImeText()) Execute(_selected);
        };
        EnemyIntent.MonsterIntentOverlayTracker.Changed += IntentChanged;
        GetTree().ProcessFrame += CheckScene;
        GetViewport().SizeChanged += Layout;
        Refresh();
        _query.GrabFocus();
        Reveal(true);
    }

    void CheckScene() {
        if (!_closing && (NGame.Instance?.Transition?.InTransition == true || !KitLibState.IsActive))
            Close(false);
        if (_intentDirty && !_closing && _page == "intent") {
            _intentDirty = false;
            RenderPage();
        }
    }

    void Disconnect() {
        EnemyIntent.MonsterIntentOverlayTracker.Changed -= IntentChanged;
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
        DismissActions();
        if (!restore) {
            Hide();
            QueueFree();
            return;
        }
        _query.Editable = false;
        Reveal(false);
    }

    void FinishClose() {
        _query.ReleaseFocus();
        Hide();
        QueueFree();
        if (IsInstanceValid(_previous) && _previous!.IsInsideTree() && _previous.IsVisibleInTree())
            _previous.GrabFocus();
    }

    void OnKey(InputEvent input) {
        if (_closing || input is not InputEventKey { Pressed: true } k || _query.HasImeText()) return;
        if (_flyout != null && k.Keycode is Key.Up or Key.Down or Key.Enter or Key.KpEnter or Key.Tab or Key.Escape) {
            if (k.Keycode is Key.Up or Key.Down) SelectAction(_actionIndex + (k.Keycode == Key.Up ? -1 : 1));
            else if (k.Keycode is Key.Tab or Key.Escape) DismissActions();
            else if (!k.Echo) _actions[_actionIndex].Run();
            GetViewport().SetInputAsHandled();
            return;
        }
        switch (k.Keycode) {
            case Key.Enter or Key.KpEnter when k.Echo:
                break;
            case Key.Escape:
                Back();
                break;
            case Key.Backspace when Wide && _query.Text.Length == 0: Back(); break;
            case Key.S when k.AltPressed && !k.Echo: Favorite(SelectedCommand); break;
            case Key.Right when !Wide && !_confirm && !_busy && _picker == null && _items.Count > 0 &&
                _query.CaretColumn == _query.Text.Length && !_query.HasSelection():
                Fill(_items[_selected].Command + " "); break;
            case Key.F1: Manual(); break;
            case Key.Left or Key.Right when Wide && _query.Text.Length == 0:
                StepPage(k.Keycode == Key.Left ? -1 : 1); break;
            case Key.Up: Move(-1); break;
            case Key.Down: Move(1); break;
            case Key.Tab:
                if (_busy || _confirm) break;
                int step = k.ShiftPressed ? -1 : 1;
                if (k.CtrlPressed) ToggleActions();
                else if (Wide) CycleTab(step);
                else if (_picker is { } cmd)
                    Pick(cmd.SwitchPile(CardCommand.Piles[(Array.IndexOf(CardCommand.Piles, cmd.Target) + step + 5) % 5]));
                else ToggleActions();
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
        if (Wide) { StepPage(step * (_page == "cards" ? 3 : 12)); return; }
        if (_items.Count == 0) return;
        Select((_selected + step + _items.Count) % _items.Count);
    }

    void Execute(int index) {
        if (_busy || _closing) return;
        if (_flyout != null) { DismissActions(); return; }
        if (Wide) { ActivatePage(); return; }
        if (index < 0 || index >= _items.Count) return;
        Remember(SelectedCommand);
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
        DismissActions();
        if (Wide) { _cursor = 0; _showFilter = false; }
        _items.Clear();
        _first = _selected = 0;
        _confirm = false;
        _picker = null;
        var input = _query.Text.TrimStart();
        Message("");
        try {
            if (Wide) { RenderPage(); return; }
            if (input.StartsWith("/add card ", StringComparison.OrdinalIgnoreCase)) AddRows(input);
            else Search(input.Trim());
            if (_items.Count == 0) Message(L("No matches. Try /help", "没有匹配项，输入 /help 查看手册"));
        }
        catch (Exception ex) { Message(ex.Message); }
        DrawRows();
    }

    bool CanEditRun() {
        if (KitLibState.CheatsInRun && !KitLibState.InReplayRun && !ReplayInputGuard.BlocksCheats &&
            Sts2RuntimeProfile.AllowHighRiskModules) return true;
        Toast(L("Read-only. Enable cheats for normal runs or start a test run.", "当前只读。请启用普通局作弊工具或进入测试局。"));
        return false;
    }

    void Minimal(bool enabled) {
        SettingsStore.SetMinimalHud(enabled);
        Close();
    }

    void Search(string input) {
        var query = input.TrimStart('/').ToLowerInvariant();
        if (query is "fps" or "f3") query = "debug";
        if (query is "favorites" or "history") { Collection(query == "favorites"); return; }
        if (query is "help" or "?") {
            _items.Add(new("/cards", L("Library and five live piles", "浏览图鉴和五个牌堆 · Tab 切换来源"), () => Navigate("cards")));
            _items.Add(new("/intent", L("Inspect enemy turns", "查看意图 · 方向键选择敌人和回合"), () => Navigate("intent")));
            _items.Add(new("/add card BASH --hand", L("Preview one temporary card", "预览一张临时手牌"), () => Fill("/add card BASH --hand")));
            _items.Add(new("/add card BASH --draw", L("Tab cycles piles", "Tab 切牌堆 · 支持 --count 和 --upgrade"), () => Fill("/add card BASH --draw")));
            _items.Add(new("/add card BASH --deck", L("Permanent • confirm before adding", "永久写入牌组 · 添加前需确认"), () => Fill("/add card BASH --deck")));
            _items.Add(new("/debug detail", L("Input and replay diagnostics", "查看输入和回放状态"), () => Fill("/debug detail")));
            _items.Add(new("/commands", L("All commands", "全部命令"), () => Fill("/commands")));
            var toggle = SettingsStore.Current.HotkeyTogglePerfHud.FormatLabel();
            Message(L($"/   Ctrl/⌘ K    {toggle}    → complete   Tab actions",
                $"/  或  Ctrl/⌘ K    {toggle} 诊断    → 补全   Tab 操作"));
            return;
        }
        var home = input.Length == 0;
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
                if (id is "logs" or "logs export" || CanEditRun()) Open(open);
            }, aliases);
        }
        Add("add card", "Add a card", "添加卡牌", () => Fill("/add card "), "加牌 添加卡片 加卡");
        Add("cards", "Browse cards", "浏览卡牌", () => Navigate("cards"), "改牌 牌堆 手牌 卡片 卡牌");
        Add("intent", "Enemy intent chain", "敌人意图链", () => Navigate("intent"), "意图 敌人 行动");
        if (NGame.Instance?.MainMenu is { } main && IsInstanceValid(main) && main.IsVisibleInTree())
            Add("logs", "Log viewer", "日志浏览器", () => Open(() => DevMainMenuUI.ShowLogs(main)), "报错 错误 日志");
        else Tool("logs", "Log viewer", "日志浏览器", DevPanel.OpenLogs, "报错 错误 日志");
        if (!KitLibState.InReplayRun)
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
        Add("debug", "Toggle diagnostics", "切换诊断信息", () => Open(() =>
            DevPerfOverlayUI.SetPage(!SettingsStore.Current.PerfHudEnabled)), "帧率 卡顿 性能 fps f3 内存");
        Add("commands", "All commands", "全部命令", () => Fill("/commands"), "命令");
        if (home) return;
        Add("intent pin", "Toggle floating intents", "切换悬浮意图", TogglePin);
        Add("intent next", "Select next enemy", "选择下一名敌人", () => {
            Navigate("intent");
            if (_page == "intent" && _total > 12) StepPage(12);
        });
        Add("help", "Command manual", "命令手册", () => Navigate("", "/help"), "帮助 手册");
        Add("favorites", "Favorites • Alt S", "收藏 · Alt S", () => Fill("/favorites"));
        Add("history", "Recent commands", "最近使用", () => Fill("/history"));
        Add("motion", "Toggle motion", "切换减弱动效", ToggleMotion);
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
                    var prior = CardCommand.Parse(input[..last]);
                    if (prior != null && prior.WithFlag(option.Flag) == null) continue;
                    var text = prior?.WithFlag(option.Flag)?.Format() ?? input[..(last + 1)] + flag;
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
        var matchesByName = CardCommand.Match(_cards, name).Take(24).ToList();
        bool unique = matchesByName.Count(hit => hit.Title.Equals(name, StringComparison.OrdinalIgnoreCase)) == 1;
        foreach (var hit in matchesByName) {
            var text = "/add card " + hit.Id + options;
            if (parsed == null || !(hit.Id.Equals(name, StringComparison.OrdinalIgnoreCase)
                || ("CARD." + hit.Id).Equals(name, StringComparison.OrdinalIgnoreCase) || unique && hit.Title.Equals(name, StringComparison.OrdinalIgnoreCase))) {
                _items.Add(new(text, hit.Title, () => Fill(text)));
                continue;
            }
            _items.Clear();
            _picker = parsed with { Query = hit.Id };
            var request = CardCommandHandler.Request(parsed, hit.Id);
            var combat = player.PlayerCombatState;
            string summary = $"{hit.Title} × {parsed.Count}   → {parsed.Target}   " +
                (parsed.Permanent ? L("Permanent", "永久") : L("Temporary", "临时")) + (parsed.Upgrade ? "   +1" : "");
            _items.Add(new("/add card " + hit.Id, summary, () => {
                if (!CanEditRun()) return;
                if (parsed.Target != "deck" && combat == null) {
                    Toast(L("Outside combat, choose --deck.", "战斗外请明确选择 --deck 牌组。"));
                    return;
                }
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
                    if (CanEditRun()) _ = Apply(request, parsed.Count);
                }));
                _items.Add(new("Esc", L("Cancel", "取消"), Refresh));
                Message(_picker?.Format() ?? text);
                DrawRows();
            }));
            break;
        }
    }

    async Task Apply(KitLibAddCardRequest request, int count) {
        // Toggling LineEdit.Editable during TextSubmitted ends its edit session
        // even with KeepEditingOnTextSubmit. Guard actions, keep text input alive.
        _busy = true;
        _confirm = false;
        string status;
        try {
            var result = await CardCommandHandler.Execute(request, count);
            status = result.Ok ? $"+ {count}   {request.CardId}   → {request.Pile}" : result.Error ?? "Failed";
        }
        catch (Exception ex) { status = ex.Message; }
        if (!IsInstanceValid(this) || !IsInsideTree() || _closing) return;
        _busy = false;
        _query.GrabFocus();
        Refresh();
        Toast(status);
    }
}
