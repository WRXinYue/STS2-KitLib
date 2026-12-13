using Godot;
using KitLib.Actions;
using KitLib.Commands;
using KitLib.Icons;
using KitLib.Replay;
using MegaCrit.Sts2.Core.Models;

namespace KitLib.UI;

internal sealed partial class CommandPalette {
    static readonly CardTarget[] Targets = [CardTarget.Hand, CardTarget.DrawPile, CardTarget.DiscardPile, CardTarget.ExhaustPile, CardTarget.Deck];
    int _tab, _cursor, _total, _sort;
    bool _showFilter;
    bool _restoreRail = true;
    string _type = "";
    CardModel[]? _library;
    CardCommand _draft = new("", "hand", 1, false, false);
    Action? _activate;

    internal static void OpenPage(Control owner, string page) {
        if (IsOpen || KitLibState.InReplayRun || !Sts2RuntimeProfile.AllowHighRiskModules) return;
        var panel = new CommandPalette { _page = page };
        panel.TreeExiting += () => {
            if (panel._restoreRail && DevPanelUI.HasOpenPanel) DevPanelUI.CloseActivePanel();
        };
        owner.GetTree().Root.AddChild(panel);
    }

    void Back() {
        if (_busy || _closing) return;
        if (_flyout != null) { DismissActions(); return; }
        _returning = true;
        if (_confirm) Refresh();
        else if (_showFilter && Wide) { _showFilter = false; RenderPage(); }
        else if (_history.TryPop(out var previous)) { _page = previous.Page; Fill(previous.Text); }
        else Close();
    }

    void Manual() {
        if (_busy || _closing) return;
        if (_query.Text == "/help") { Back(); return; }
        Navigate("", "/help");
    }

    void Navigate(string page, string text = "") {
        if (page != "" && (KitLibState.InReplayRun || !Sts2RuntimeProfile.AllowHighRiskModules)) {
            Toast(L("Unavailable during replay or compatibility mode.", "回放或兼容模式下不可用。"));
            return;
        }
        _history.Push((_page, _query.Text));
        _page = page;
        _cursor = 0;
        _showFilter = false;
        Fill(text);
    }

    void CycleTab(int step) {
        if (_page == "cards") {
            _tab = (_tab + step + 6) % 6;
            _cursor = 0;
            RenderPage();
        }
        else StepPage(step * 12);
    }

    void StepPage(int step) {
        if (_total <= 0) return;
        _cursor = Math.Clamp(_cursor + step, 0, _total - 1);
        RenderPage();
    }

    void ActivatePage() {
        try { _activate?.Invoke(); }
        catch (Exception ex) { Toast(ex.Message); }
    }

    void RenderPage() {
        DismissActions();
        _activate = null;
        _total = 0;
        Clear(_body);
        try {
            if (_page == "cards") CardsPage();
            else IntentPage();
        }
        catch (Exception ex) {
            Clear(_body);
            TextAt(_body, ex.Message, 22, 25, 990, 45);
            Present(_page, 150, "", "");
        }
    }

    static string Id(CardModel card) => ((AbstractModel)card).Id.Entry;
    static string Title(CardModel card) {
        try { return card.Title; }
        catch { return Id(card); }
    }

    static int Cost(CardModel card) {
        try { return CardEditActions.GetBaseCost(card) ?? -1; }
        catch { return -1; }
    }

    void CardsPage() {
        bool active = RunContext.TryGetRunAndPlayer(out _, out var player);
        _library ??= ModelDb.AllCards.ToArray();
        var piles = Targets.Select(t => player == null ? new List<CardModel>() : CardActions.GetCardsForTarget(player, t)).ToArray();
        for (int i = 0; i < 6; i++) {
            int tab = i;
            string name = i == 0 ? L("library", "library · 图鉴") :
                CardCommand.Piles[i - 1] + L("", " · " + PileName(CardCommand.Piles[i - 1])) + $"  {piles[i - 1].Count}";
            Chip(_body, name, 14 + 146 * i, 10, 141, 34, () => { _tab = tab; _cursor = 0; RenderPage(); }, i == _tab, flat: true);
        }
        Chip(_body, L("Refresh", "刷新"), 938, 10, 82, 34, RenderPage);
        Tile(_body, 0, 53, 1038, 1, "ffffff17", 0);
        Tile(_body, 577, 54, 1, 504, "ffffff17", 0);
        string[] sorts = [L("Default", "默认"), "ID", L("Cost", "费用"), L("Rarity", "稀有度")];
        Chip(_body, L("Filter", "筛选") + "  ·  " + (_type == "" ? L("All", "全部") : _type), 14, 66, 128, 31,
            () => { _showFilter = !_showFilter; RenderPage(); }, _showFilter || _type.Length > 0);
        Chip(_body, L("Sort", "排序") + "  ·  " + sorts[_sort], 149, 66, 127, 31,
            () => { _sort = (_sort + 1) % sorts.Length; _cursor = 0; RenderPage(); });
        Chip(_body, L("Upgrade preview", "升级预览"), 283, 66, 130, 31,
            () => { _draft = _draft with { Upgrade = !_draft.Upgrade }; RenderPage(); }, _draft.Upgrade);
        IEnumerable<CardModel> source = _tab == 0 ? _library : piles[_tab - 1];
        var q = _query.Text.Trim();
        if (q.Length > 0) source = source.Where(c => Id(c).Contains(q, StringComparison.OrdinalIgnoreCase) ||
            Title(c).Contains(q, StringComparison.OrdinalIgnoreCase));
        if (_type.Length > 0) source = source.Where(c => c.Type.ToString() == _type);
        var cards = (_sort switch {
            1 => source.OrderBy(Id),
            2 => source.OrderBy(Cost),
            3 => source.OrderBy(c => c.Rarity),
            _ => source
        }).ToArray();
        _total = cards.Length;
        _cursor = Math.Clamp(_cursor, 0, Math.Max(0, _total - 1));
        int start = _cursor / 12 * 12;
        Chip(_body, "‹", 421, 66, 30, 31, () => StepPage(-12), disabled: start == 0);
        TextAt(_body, $"{Math.Min(_cursor + 1, _total)} / {_total}", 451, 66, 82, 31, 12, Dim, HorizontalAlignment.Center);
        Chip(_body, "›", 534, 66, 30, 31, () => StepPage(12), disabled: start + 12 >= _total);
        if (_total == 0) TextAt(_body, L("No matching cards", "没有符合条件的卡牌"), 16, 125, 524, 50);
        for (int i = start; i < Math.Min(start + 12, _total); i++) {
            int index = i;
            var card = cards[i];
            var kind = card.Type.ToString();
            var (tint, icon) = kind switch {
                "Attack" => ("ff9aae", MdiIcon.Flash),
                "Power" => ("ffd476", MdiIcon.Star),
                "Skill" => (Blue, MdiIcon.Shield),
                _ => ("b8a0ff", MdiIcon.Cards)
            };
            var cell = Chip(_body, "", 14 + i % 3 * 185, 109 + (i - start) / 3 * 109, 177, 100,
                () => { _cursor = index; _showFilter = false; RenderPage(); }, index == _cursor, accent: tint);
            cell.AddThemeStyleboxOverride("normal", Surface(index == _cursor ? tint + "22" : "ffffff08", 12,
                index == _cursor ? tint : "ffffff1d"));
            Glyph(cell, icon, 10, 12, 18, tint);
            TextAt(cell, kind, 34, 6, 98, 30, 12, tint);
            var cost = Cost(card);
            var orb = Tile(cell, 144, 10, 23, 23, "00000032", 12, tint);
            TextAt(orb, cost < 0 ? "X" : cost.ToString(), 0, 0, 23, 23, 12, Bright, HorizontalAlignment.Center);
            TextAt(cell, Id(card), 12, 37, 154, 26, 13, Bright, bold: true);
            TextAt(cell, $"{Title(card)} · {card.Rarity}", 12, 64, 154, 25, 12);
            cell.TooltipText = Title(card) + "\n" + Id(card);
        }
        if (_total > 0) CardDetail(cards[_cursor], active);
        if (_showFilter) {
            var types = _library.Select(c => c.Type.ToString()).Distinct().Order().Prepend("").ToArray();
            var menu = Tile(_body, 14, 101, 360, 16 + ((types.Length + 1) / 2 * 38), "24262bff", 12, "ffffff38");
            menu.MouseFilter = Control.MouseFilterEnum.Stop;
            for (int i = 0; i < types.Length; i++) {
                var type = types[i];
                Chip(menu, type == "" ? L("All", "全部") : type, 8 + i % 2 * 174, 8 + i / 2 * 38, 170, 34,
                    () => { _showFilter = false; _type = type; _cursor = 0; RenderPage(); }, _type == type);
            }
            Fly(menu);
        }
        Present("cards", 558, L("Preview", "预览"), L("Source", "来源"));
    }

    void Fly(Control menu) {
        menu.PivotOffset = menu.Size / 2;
        var tween = Animate(menu);
        tween.TweenProperty(menu, "position:y", menu.Position.Y, Duration(.175)).From(menu.Position.Y + 8);
        tween.Parallel().TweenProperty(menu, "scale", Vector2.One, Duration(.175)).From(Vector2.One * .98f);
        tween.Parallel().TweenProperty(menu, "modulate:a", 1f, Duration(.175)).From(0f);
    }

    void CardDetail(CardModel card, bool active) {
        var id = Id(card);
        var draft = _draft with { Query = id };
        var preview = CardPreviewHelper.GetDisplayModel(card, draft.Upgrade);
        TextAt(_body, $"{card.Type}   ·   {card.Rarity}", 594, 64, 303, 34, 13, Mint);
        Chip(_body, L("Copy ID", "复制 ID"), 927, 65, 95, 32, () => {
            DisplayServer.ClipboardSet(id);
            Toast(L("Copied ", "已复制 ") + id);
        });
        TextAt(_body, id, 594, 101, 425, 32, 19, Bright, bold: true);
        TextAt(_body, Title(card) + L("   ·   Adds a new copy", "   ·   添加新副本"), 594, 135, 425, 26);
        TextAt(_body, L("TARGET", "TARGET  ·  加入位置"), 594, 167, 420, 24, 12, Dim, bold: true);
        Options(_body, draft, 594, 195, 427, next => { _draft = next; RenderPage(); });
        TextAt(_body, draft.Permanent ? L("Permanent • run deck", "永久 · 写入本局牌组") :
            L("Temporary • combat only", "临时 · 仅本场战斗"), 594, 278, 420, 28, 13, draft.Permanent ? "ffd476" : Mint);
        var desc = KitLibTheme.ToPlainTooltipText(CardPreviewHelper.GetDescription(card, draft.Upgrade));
        var description = TextAt(_body, desc, 594, 308, 425, 69, 14, Bright);
        description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        description.MaxLinesVisible = 3;
        description.MouseFilter = Control.MouseFilterEnum.Pass;
        description.TooltipText = desc;
        var values = new[] {
            (L("Cost", "费用"), CardEditActions.GetBaseCost(preview)), (L("Damage", "伤害"), CardEditActions.GetDamage(preview)),
            (L("Block", "格挡"), CardEditActions.GetBlock(preview)), (L("Replay", "重放"), CardEditActions.GetReplayCount(preview))
        };
        for (int i = 0; i < values.Length; i++) {
            var stat = Tile(_body, 594 + i % 2 * 216, 384 + i / 2 * 38, 210, 32, "00000022", 7, "ffffff17");
            TextAt(stat, values[i].Item1, 12, 0, 125, 32);
            TextAt(stat, values[i].Item2?.ToString() ?? "—", 132, 0, 62, 32, 14, Bright, HorizontalAlignment.Right);
        }
        TextAt(_body, draft.Format(), 594, 461, 425, 31, 12);
        if (active) _activate = () => Navigate("", draft.Format());
        Chip(_body, "/add card   ↵", 594, 502, 155, 39, ActivatePage, true, !active);
        Chip(_body, L("Advanced editor", "高级编辑器"), 815, 502, 206, 39, () => {
            if (!CanEditRun()) return;
            _restoreRail = false;
            DevPanel.OpenAdvancedCards();
            Close(false);
        }, disabled: !active);
    }
}
