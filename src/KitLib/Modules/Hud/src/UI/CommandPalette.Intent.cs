using Godot;
using KitLib.EnemyIntent;
using KitLib.Host;
using KitLib.Multiplayer.Cheat;
using KitLib.Replay;
using KitLib.Settings;
using MegaCrit.Sts2.Core.Combat;

namespace KitLib.UI;

internal sealed partial class CommandPalette {
    string? _pendingMove;
    int _moveOffset;
    bool _intentDirty;

    void IntentChanged() {
        if (_page == "intent") _intentDirty = true;
    }

    void TogglePin() {
        if (KitLibState.InReplayRun || KitLibPanelOps.CurrentGlobalUi is not { } ui || !IsInstanceValid(ui)) {
            Toast(L("Requires an active run.", "请先进入对局。"));
            return;
        }
        SettingsStore.SetCombatStatsMonsterIntentOverlayEnabled(!MonsterIntentOverlayUI.IsEnabled());
        MonsterIntentOverlayUI.SyncState(ui);
        if (_page == "intent") RenderPage();
        else Toast(MonsterIntentOverlayUI.IsEnabled() ? L("Pinned", "已固定") : L("Unpinned", "已取消固定"));
    }

    void IntentPage() {
        var state = CombatManager.Instance?.DebugOnlyGetState();
        var entries = MonsterIntentOps.CaptureCurrent(state)
            .Where(e => e.Steps.Count > 0 && e.DisplayName.Contains(_query.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        _total = entries.Length * 12;
        _cursor = Math.Clamp(_cursor, 0, Math.Max(0, _total - 1));
        int enemy = _cursor / 12;
        int start = enemy / 2 * 2;
        TextAt(_body, $"Turn {state?.RoundNumber}    ·    {entries.Length} " +
            L("enemies     ? uncertain    * overridden", "个敌人     ? 可能分支    * 已覆盖"), 16, 0, 610, 52, 13, Mint);
        Chip(_body, "/intent pin", 744, 9, 120, 34, TogglePin, MonsterIntentOverlayUI.IsEnabled());
        Chip(_body, "/intent next", 872, 9, 146, 34, () => {
            _cursor = (_cursor + 12) % _total;
            RenderPage();
        }, disabled: _total <= 12);
        Tile(_body, 0, 52, 1038, 1, "ffffff17", 0);
        if (entries.Length == 0) {
            TextAt(_body, L("No matching enemies in combat.", "战斗中没有匹配的敌人。"), 19, 70, 990, 50);
            Present("intent", 160, "", "");
            return;
        }
        var current = entries[enemy];
        int turn = Math.Min(current.Steps.Count - 1, _cursor % 12);
        _cursor = enemy * 12 + turn;
        for (int i = start; i < Math.Min(entries.Length, start + 2); i++) {
            int y = 61 + (i - start) * 152;
            var entry = entries[i];
            TextAt(_body, $"#{i + 1}    {entry.DisplayName}    HP  {entry.Owner.CurrentHp} / {entry.Owner.MaxHp}",
                18, y, 610, 34, 14, Bright, bold: true);
            if (entry.Steps.Count > 1)
                TextAt(_body, L("Next   ", "下一回合   ") + entry.Steps[1].MoveName + (entry.Steps[1].IsUncertain ? " ?" : ""),
                    638, y, 380, 34, 13, Mint, HorizontalAlignment.Right);
            for (int j = 0; j < Math.Min(12, entry.Steps.Count); j++) {
                int index = i * 12 + j;
                var step = entry.Steps[j];
                bool overridden = MonsterIntentOverrides.HasOverride(entry.EnemyKey, j);
                var color = overridden ? "bda5ff" : index == _cursor ? Mint : Dim;
                var button = Chip(_body, "", 18 + 84 * j, y + 36, 78, 106, () => {
                    _cursor = index;
                    RenderPage();
                }, index == _cursor, accent: color);
                button.AddThemeStyleboxOverride("normal", Surface(index == _cursor ? color + "18" : "ffffff07",
                    11, index == _cursor || overridden ? color : "ffffff1a"));
                var caption = j == 0 ? L("Now", "当前") : "+" + j;
                TextAt(button, caption + (overridden ? " *" : step.IsUncertain ? " ?" : ""), 2, 3, 74, 24, 12, color, HorizontalAlignment.Center);
                int count = Math.Min(2, step.Intents.Count);
                for (int k = 0; k < count; k++) {
                    var badge = new IntentOverlayBadge(32, false, largeValue: true);
                    badge.Bind(step.Intents[k], entry.Targets, entry.Owner);
                    badge.MouseFilter = Control.MouseFilterEnum.Ignore;
                    Place(button, badge, 39 - count * 17 + k * 34, 26, 32, 32);
                }
                TextAt(button, step.MoveName, 4, 76, 70, 24, 12, Bright, HorizontalAlignment.Center);
                button.TooltipText = IntentTooltip.FormatStep(step, entry.Targets, entry.Owner);
            }
        }
        int top = 69 + Math.Min(2, entries.Length - start) * 152;
        Tile(_body, 18, top, 1000, 1, "ffffff17", 0);
        var selected = current.Steps[turn];
        TextAt(_body, $"{current.DisplayName}   ·   +{turn}     {selected.MoveId}    {selected.MoveName}",
            19, top + 5, 832, 33, 14, Bright);
        if (current.Owner.Monster is { } monster) {
            var moves = MonsterIntentEditor.ListMoves(monster, current.Owner);
            _moveOffset = Math.Clamp(_moveOffset, 0, Math.Max(0, (moves.Count - 1) / 5 * 5));
            Chip(_body, "‹", 930, top + 6, 40, 26, () => { _moveOffset -= 5; RenderPage(); }, disabled: _moveOffset == 0);
            Chip(_body, "›", 978, top + 6, 40, 26, () => { _moveOffset += 5; RenderPage(); }, disabled: _moveOffset + 5 >= moves.Count);
            var round = state?.RoundNumber;
            for (int i = _moveOffset; i < Math.Min(_moveOffset + 5, moves.Count); i++) {
                var move = moves[i];
                string key = $"{current.EnemyKey}/{round}/{turn}/{move.Id}";
                bool pending = key == _pendingMove;
                void Choose() {
                    if (!CanEditRun()) return;
                    if (!pending) {
                        _pendingMove = key;
                        RenderPage();
                        _pendingMove = null;
                        return;
                    }
                    var live = CombatManager.Instance?.DebugOnlyGetState();
                    if (KitLibState.InReplayRun || ReplayInputGuard.BlocksCheats || MpCheatSession.InMultiplayerRun ||
                        state == null || state != live || live.RoundNumber != round || _intentDirty ||
                        !MonsterIntentOps.CaptureCurrent(live).Any(e => e.Owner == current.Owner && e.Steps.ElementAtOrDefault(turn)?.MoveId == selected.MoveId)) {
                        Toast(L("Combat changed or editing unavailable.", "战斗已变化或当前不允许编辑。"));
                    }
                    else {
                        var ok = MonsterIntentEditor.TrySetMoveAtTurn(current.Owner, turn, move.Id, out var error);
                        Toast(ok ? L("Applied ", "已应用 ") + move.Id : error ?? "Failed");
                    }
                    RenderPage();
                }
                var caption = pending ? L("Confirm   ", "确认   ") + move.Id : MonsterIntentEditor.FormatMoveOptionLabel(move);
                var b = Chip(_body, caption, 18 + (i - _moveOffset) * 201, top + 40, 194, 36, Choose,
                    pending || move.Id == selected.MoveId, MpCheatSession.InMultiplayerRun, pending ? "ffd476" : Mint);
                if (pending) _activate = Choose;
                b.TooltipText = caption;
            }
        }
        TextAt(_body, MpCheatSession.InMultiplayerRun ? L("Read-only in multiplayer", "多人游戏仅查看") :
            L("Select a turn, then a move. Confirm to override.", "选择回合，再选行动。二次确认后覆盖。方向键切换回合和敌人。"),
            19, top + 80, 990, 36, 12);
        if (_activate == null) {
            _activate = () => { _cursor = enemy * 12 + (turn + 1) % Math.Min(12, current.Steps.Count); RenderPage(); };
        }
        Present("intent", top + 122, _pendingMove != null ? L("Confirm", "确认") : L("Next", "下回合"), L("Enemy", "敌人"));
    }
}
