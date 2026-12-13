using Godot;
using KitLib.Commands;
using KitLib.Icons;
using KitLib.Settings;
using MegaCrit.Sts2.Core.Combat;

namespace KitLib.UI;

internal sealed partial class CommandPalette {
    const int VisibleRows = 7;
    readonly List<Button> _rows = new();
    Panel? _highlight;
    static string PileName(string pile) => pile switch {
        "hand" => L("Hand", "手牌"),
        "draw" => L("Draw", "抽牌堆"),
        "discard" => L("Discard", "弃牌堆"),
        "exhaust" => L("Exhaust", "消耗堆"),
        "deck" => L("Deck", "牌组"),
        _ => ""
    };

    static (MdiIcon, string, string, string) Decorate(string command) {
        string KeyFor(string id) => SettingsStore.Current.GetRailTabHotkey("devmode." + id).FormatLabel();
        return command.Split(' ')[0] switch {
            "/add" => (MdiIcon.Cards, Blue, L("Card", "卡牌"), ""),
            "/cards" => (MdiIcon.From("view-grid-outline"), Blue, L("Card", "卡牌"), KeyFor("cards")),
            "/intent" => (MdiIcon.From("eye-outline"), Mint, L("Run", "本局信息"), KeyFor("enemyIntent")),
            "/logs" => (MdiIcon.TextBoxOutline, "ffad81", L("Logs", "日志"), KeyFor("logs")),
            "/replay" => (MdiIcon.AnimationPlay, "ba9eff", L("Replay", "回放"), ""),
            "/debug" => (MdiIcon.From("pulse"), "ff9caf", L("Metrics", "诊断"), SettingsStore.Current.HotkeyTogglePerfHud.FormatLabel()),
            "/commands" or "/help" => (MdiIcon.BookOpenVariant, "99dde9", L("Help", "帮助"), ""),
            "Esc" => (MdiIcon.Close, "ff9caf", "", ""),
            _ => (MdiIcon.Console, Mint, "", "")
        };
    }

    void Select(int index) {
        _selected = index;
        if (index < _first || index >= _first + _rows.Count) {
            DrawRows();
            return;
        }
        if (_highlight == null) return;
        _highlightTween?.Kill();
        var from = _highlight.Position;
        var to = _rows[index - _first].Position;
        _highlightTween = Animate(_highlight).SetTrans(Tween.TransitionType.Linear);
        _highlightTween.TweenMethod(Callable.From<float>(t => _highlight.Position = from.Lerp(to, Ease(t))), 0f, 1f, Duration(.14));
    }

    void DrawRows() {
        _highlightTween?.Kill();
        Clear(_body);
        _rows.Clear();
        _first = Math.Clamp(_first, Math.Max(0, _selected - VisibleRows + 1), _selected);
        var home = string.IsNullOrWhiteSpace(_query.Text);
        bool picker = _picker != null && !_confirm;
        string view = _confirm ? "confirm" : picker ? "picker" : home ? "home" : _query.Text.Trim() == "/help" ? "manual" : "results";
        _highlight = Tile(_body, 9, 0, 688, 53, "ffffff14", 11, "ffffff08");
        _highlight.Visible = _items.Count > 0;
        int y = 8;
        void Group(string name) {
            TextAt(_body, name, 22, y, 660, 34, 12, "a2a7b1", bold: true);
            y += 34;
        }
        Group(view switch {
            "home" => CombatManager.Instance?.IsInProgress == true ? L("Combat picks", "战斗中推荐") : L("Quick access", "快捷入口"),
            "picker" => L("Preview", "添加预览"),
            "confirm" => L("Confirm changes", "确认修改"),
            "manual" => L("Command manual   ·   Select an example", "命令手册   ·   选择示例填入输入框"),
            _ => L("Matches", "匹配结果")
        });
        if (_items.Count == 0) {
            TextAt(_body, _footer.Text, 23, y, 660, 50, 16, Bright);
            y += 56;
        }
        for (int i = _first; i < Math.Min(_first + VisibleRows, _items.Count); i++) {
            if (home && i == 3) { y += 4; Group(L("Tools", "常用工具")); }
            var index = i;
            var item = _items[index];
            var row = Chip(_body, "", 9, y, 688, 53, () => Execute(index), flat: true);
            row.AddThemeStyleboxOverride("hover", new StyleBoxEmpty());
            row.GuiInput += e => {
                if (e is InputEventMouseMotion && _selected != index && !row.IsQueuedForDeletion()) Select(index);
            };
            _rows.Add(row);
            if (index == _selected) _highlight.Position = row.Position;
            var (icon, color, group, key) = Decorate(item.Command);
            var tile = Tile(row, 12, 10, 32, 32, color + "23", 9);
            Glyph(tile, icon, 6, 6, 20, color);
            bool longRow = picker || _confirm || item.Command.Length > 20;
            float end = longRow ? 671 : 487;
            var title = TextAt(row, item.Command, 56, 0, end - 56, 53, 15, Bright, bold: true);
            var width = title.GetThemeFont("font").GetStringSize(item.Command, fontSize: 15).X;
            float start = 56 + Math.Min(width + 13, longRow ? 310 : 255);
            title.Size = new Vector2(start - 64, 53);
            TextAt(row, item.Summary, start, 0, end - start, 53, 13, Dim);
            row.TooltipText = item.Command + "\n" + item.Summary;
            if (!longRow) {
                int kw = key.Length == 0 ? 14 : Math.Clamp(13 + key.Length * 7, 42, 120);
                TextAt(row, group, 490, 0, 172 - kw, 53, 12, Dim, HorizontalAlignment.Right);
                if (key.Length == 0) Glyph(row, MdiIcon.ChevronRight, 660, 18, 17, Dim);
                else Keycap(row, key, 676 - kw, 15, kw);
            }
            y += 53;
        }
        if (_items.Count > VisibleRows) Message($"{_first + 1}–{_first + _rows.Count} / {_items.Count}     ↑ ↓");
        if (picker && _picker is { } cmd) {
            y += 7;
            Group(L("Target pile", "目标牌堆"));
            Options(_body, cmd, 19, y, 668, Pick);
            y += 94;
            Message(cmd.Target == "deck" ? L("Permanent • run deck", "永久 · 写入本局牌组")
                : cmd.Permanent ? L("Also adds to run deck", "同时写入本局牌组") : L("This combat only", "仅本场战斗有效"));
        }
        Present(view, y + 9, _confirm ? L("Confirm", "确认") : picker ? L("Preview", "预览") : L("Open", "打开"),
            picker ? L("Pile", "牌堆") : L("Actions", "操作"));
    }

    void Pick(CardCommand command) => Fill(command.Format() + " ");

    void Options(Control parent, CardCommand cmd, int x, int y, int w, Action<CardCommand> update) {
        int cell = (w + 6) / 5;
        bool compact = w < 600;
        for (int i = 0; i < CardCommand.Piles.Length; i++) {
            var pile = CardCommand.Piles[i];
            var title = compact ? pile : "--" + pile + L("", "  " + PileName(pile));
            var b = Chip(parent, title, x + cell * i, y, cell - 6, 36, () => update(cmd.SwitchPile(pile)), cmd.Target == pile);
            b.TooltipText = "--" + pile + "  " + PileName(pile);
        }
        y += 44;
        int flag = compact ? 91 : 151;
        Chip(parent, compact ? L("Temporary", "临时") : "--temporary" + L("", "  临时"), x, y, flag, 36,
            () => update(cmd with { Permanent = false }), !cmd.Permanent, cmd.Target == "deck");
        Chip(parent, compact ? L("Permanent", "永久") : "--permanent" + L("", "  永久"), x + flag + 6, y, flag, 36,
            () => update(cmd with { Permanent = true }), cmd.Permanent);
        Chip(parent, compact ? L("+1", "升级 +1") : "--upgrade" + L("", "  升级"), x + 2 * flag + 12, y, compact ? 77 : 135, 36,
            () => update(cmd with { Upgrade = !cmd.Upgrade }), cmd.Upgrade);
        int count = compact ? 50 : 104;
        Chip(parent, "−", x + w - count - 72, y, 36, 36, () => update(cmd with { Count = cmd.Count - 1 }), disabled: cmd.Count <= 1);
        TextAt(parent, (compact ? "× " : "--count  ") + cmd.Count, x + w - count - 36, y, count, 36, 14, Bright, HorizontalAlignment.Center);
        Chip(parent, "+", x + w - 36, y, 36, 36, () => update(cmd with { Count = cmd.Count + 1 }), disabled: cmd.Count >= 10);
    }
}
