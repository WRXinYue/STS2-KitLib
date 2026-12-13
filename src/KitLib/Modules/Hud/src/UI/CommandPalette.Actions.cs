using Godot;
using KitLib.Icons;

namespace KitLib.UI;

internal sealed partial class CommandPalette {
    // Session-only UI state. Never store command arguments in player saves or settings.
    static bool _quiet;
    static readonly HashSet<string> Favorites = new();
    static readonly List<string> Recent = new();
    readonly List<(Button Button, Action Run)> _actions = new();
    Panel? _flyout;
    int _actionIndex;
    string SelectedCommand => Wide ? "/" + _page : _picker?.Format() ??
        (_items.Count == 0 ? "" : _items[_selected].Command);

    static double Duration(double seconds) => _quiet ? 0 : seconds;

    // CSS cubic-bezier(.2,.8,.2,1). Solve x(t) before evaluating y(t).
    static float Ease(float x) {
        if (x is <= 0 or >= 1) return x;
        float low = 0, high = 1, t = x;
        for (int i = 0; i < 13; i++) {
            if (t * (.6f + t * (-.6f + t)) < x) low = t;
            else high = t;
            t = (low + high) / 2;
        }
        return t * (2.4f + t * (-1.8f + .4f * t));
    }

    static void Remember(string command) {
        if (!command.StartsWith('/')) return;
        Recent.Remove(command);
        Recent.Insert(0, command);
        if (Recent.Count > 20) Recent.RemoveAt(20);
    }

    void Collection(bool favorites) {
        var commands = favorites ? Favorites.Order().ToList() : Recent.ToList();
        foreach (var command in commands)
            _items.Add(new(command, L("Fill only", "仅填入命令"), () => Fill(command)));
        if (commands.Count == 0)
            _items.Add(new("/commands", L("Empty • browse commands", "暂无记录 · 浏览命令"), () => Fill("/commands")));
    }

    void Favorite(string command) {
        if (!command.StartsWith('/')) return;
        if (Favorites.Add(command)) Toast(L("Saved  ", "已收藏  ") + command);
        else {
            Favorites.Remove(command);
            Toast(L("Removed  ", "已取消收藏  ") + command);
        }
        if (_query.Text == "/favorites") Refresh();
    }

    void DismissActions() {
        if (_flyout == null) return;
        _flyout.Hide();
        _flyout.QueueFree();
        _flyout = null;
        _actions.Clear();
    }

    void SelectAction(int index) {
        _actionIndex = (index + _actions.Count) % _actions.Count;
        for (int i = 0; i < _actions.Count; i++)
            _actions[i].Button.AddThemeStyleboxOverride("normal", Surface(i == _actionIndex ? "ffffff16" : "00000000", 8));
    }

    void ToggleActions() {
        if (_flyout != null) { DismissActions(); return; }
        if (_busy || _confirm || _closing) return;
        var command = SelectedCommand;
        var menu = _flyout = Tile(_box, 0, 0, 262, 0, "202226ff", 14, "ffffff30");
        menu.MouseFilter = Control.MouseFilterEnum.Stop;
        void Add(MdiIcon icon, string title, Action action) {
            int index = _actions.Count;
            void Invoke() {
                DismissActions();
                action();
            }
            var b = Chip(menu, "", 7, 7 + 37 * index, 248, 37, Invoke, flat: true);
            Glyph(b, icon, 11, 9, 18, Dim);
            TextAt(b, title, 41, 0, 198, 37, 14, Bright);
            b.GuiInput += e => {
                if (e is InputEventMouseMotion && _flyout == menu) SelectAction(index);
            };
            _actions.Add((b, Invoke));
        }
        if (command.StartsWith('/')) {
            Add(MdiIcon.Star, Favorites.Contains(command) ? L("Remove favorite", "取消收藏") : L("Favorite", "加入收藏"), () => Favorite(command));
            Add(MdiIcon.Console, L("Fill example", "填入示例"), () => Navigate("", command == "/add card" ? "/add card BASH --draw --count 2" : command));
            Add(MdiIcon.ContentCopy, L("Copy command", "复制命令"), () => {
                DisplayServer.ClipboardSet(command);
                Toast(L("Copied", "已复制命令"));
            });
        }
        Add(MdiIcon.From("view-grid-outline"), L("All commands", "全部命令"), () => Navigate("", "/commands"));
        Add(MdiIcon.Star, L("Favorites", "我的收藏"), () => Navigate("", "/favorites"));
        Add(MdiIcon.Refresh, L("Recent commands", "最近使用"), () => Navigate("", "/history"));
        Add(MdiIcon.BookOpenVariant, L("Manual", "帮助手册"), Manual);
        Add(MdiIcon.Cog, _quiet ? L("Enable motion", "恢复标准动效") : L("Reduce motion", "减少动效"), ToggleMotion);
        menu.Size = new Vector2(262, 14 + 37 * _actions.Count);
        menu.Position = new Vector2(_box.Size.X - 276, Math.Max(4, _box.Size.Y - menu.Size.Y - Foot));
        SelectAction(0);
        Fly(menu);
    }

    void ToggleMotion() {
        _quiet = !_quiet;
        Toast(_quiet ? L("Motion reduced", "已减少动效") : L("Motion enabled", "已恢复标准动效"));
    }
}
