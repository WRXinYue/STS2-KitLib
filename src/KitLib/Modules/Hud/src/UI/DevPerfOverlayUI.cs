using Godot;
using KitLib.DevPerf;
using KitLib.Replay;
using KitLib.Settings;
using MegaCrit.Sts2.Core.Combat;

namespace KitLib.UI;

internal static class DevPerfOverlayUI {
    internal const string RootName = "KitLibDevPerfOverlay";

    internal static bool Detail { get; private set; }

    internal static void SetPage(bool enabled, bool detail = false) {
        Detail = enabled && detail;
        if (SettingsStore.Current.PerfHudEnabled != enabled)
            SettingsStore.SetPerfHudEnabled(enabled);
        else
            SyncVisibility();
    }

    static DevPerfOverlayHost? _overlay;
    static Node? _host;

    internal static bool ShouldShow() {
        if (!KitLibState.IsActive || CommandPalette.IsOpen)
            return false;
        return SettingsStore.Current.PerfHudEnabled;
    }

    internal static void SyncExisting() {
        if (GodotObject.IsInstanceValid(_overlay) && _overlay!.IsInsideTree()) _overlay.SyncVisibility();
    }

    internal static void SyncVisibility() {
        if (_host == null || !GodotObject.IsInstanceValid(_host)) {
            if (KitLibRootServices.Instance != null && GodotObject.IsInstanceValid(KitLibRootServices.Instance))
                Attach(KitLibRootServices.Instance);
        }

        if (_overlay == null || !GodotObject.IsInstanceValid(_overlay))
            EnsureAttached();

        _overlay?.SyncVisibility();
    }

    internal static void Attach(Node host) {
        if (host == null || !GodotObject.IsInstanceValid(host))
            return;

        _host = host;
        EnsureAttached();
    }

    static void EnsureAttached() {
        if (_host == null || !GodotObject.IsInstanceValid(_host))
            return;

        var existing = _host.GetNodeOrNull<Control>(RootName);
        if (existing is DevPerfOverlayHost host && GodotObject.IsInstanceValid(host)) {
            _overlay = host;
            host.SyncVisibility();
            return;
        }

        if (_overlay != null && GodotObject.IsInstanceValid(_overlay)
            && _overlay.IsInsideTree() && _overlay.GetParent() == _host)
            return;

        _overlay = new DevPerfOverlayHost();
        _host.AddChild(_overlay);
        _overlay.SyncVisibility();
    }

    sealed partial class DevPerfOverlayHost : Control {
        readonly List<Label> _labels = new();
        readonly List<DevPerfLine> _providers = new();
        double _elapsed;
        int _used;
        int _row;
        int _font;
        Vector2 _size;
        bool _right;

        public DevPerfOverlayHost() {
            Name = RootName;
            MouseFilter = MouseFilterEnum.Ignore;
            TreeExiting += () => {
                if (_overlay == this) _overlay = null;
            };
        }

        public void SyncVisibility() {
            Visible = ShouldShow();
            SetProcess(Visible);
            if (Visible && IsInsideTree()) Refresh();
        }

        public override void _Process(double delta) {
            _elapsed += delta;
            if (_elapsed < 0.25) return;
            if (!ShouldShow()) SyncVisibility();
            else Refresh();
        }

        void Refresh() {
            _elapsed = 0;
            _used = _row = 0;
            _right = false;
            _size = GetViewport().GetVisibleRect().Size;
            _font = Math.Clamp((int)Math.Min(_size.X / 98, _size.Y / 57), 10, 28);
            try {
                Line(Detail ? "KITLIB   /   DIAGNOSTICS" : "KITLIB   /   OVERVIEW", heading: true);
                Line($"{Engine.GetFramesPerSecond():F0} FPS   {DevPerfFrameTimeSampler.LastFrameMs:F1} ms   peak {DevPerfFrameTimeSampler.WindowPeakMs:F1} ms",
                    DevPerfFrameTimeSampler.WindowPeakMs >= 100);
                Line(DevPerfFrameTimeSampler.Percentiles());
                Line($"Process {Metric(Performance.Monitor.TimeProcess) * 1000:F1}   Physics {Metric(Performance.Monitor.TimePhysicsProcess) * 1000:F1} ms");
                Line($"Draw {Metric(Performance.Monitor.RenderTotalDrawCallsInFrame)}   Nodes {Metric(Performance.Monitor.ObjectNodeCount)}   Objects {Metric(Performance.Monitor.ObjectCount)}");
                Line($"VRAM {Metric(Performance.Monitor.RenderVideoMemUsed) / 1048576:F0} MiB   Managed {GC.GetTotalMemory(false) / 1048576} MiB");
                Line($"GC  {GC.CollectionCount(0)} / {GC.CollectionCount(1)} / {GC.CollectionCount(2)}");
                if (Detail) {
                    Line("INPUT   /   UI", heading: true);
                    Line($"Focus {GetViewport().GuiGetFocusOwner()?.Name.ToString() ?? "—"}   Tree paused {GetTree().Paused}");
                    Line($"Panel {KitLibState.ActivePanel}   Mode {KitLibState.NormalRunMode}");
                    Line($"Logs rev {LogCollector.Revision}   Unseen {LogCollector.UnseenAlertSeverity?.ToString() ?? "—"}");
                }
                else {
                    Line("SCENE   /   TIMING", heading: true);
                    _providers.Clear();
                    DevPerfMetrics.CollectLines(_providers);
                    foreach (var entry in _providers.Where(p => !p.Text.StartsWith("frame:", StringComparison.Ordinal)).Take(6))
                        Line(entry.Text, entry.Alert);
                }
                Line($"{SettingsStore.Current.HotkeyTogglePerfHud.FormatLabel()}   /debug   /help", heading: true);
                _right = true;
                _row = 0;
                Line($"STS2   /   {Sts2RuntimeProfile.RawVersion}   {Sts2RuntimeProfile.Current}", heading: true);
                Line($"KitLib {typeof(KitLibState).Assembly.GetName().Version}   {OS.GetName()}");
                Line($"{_size.X:F0} × {_size.Y:F0}   Scale {Engine.TimeScale:F2}×");
                if (Sts2RuntimeProfile.AllowHighRiskModules) {
                    RunLines();
                    if (Detail || KitLibState.InReplayRun) ReplayLines();
                }
                else Line("Unverified build · gameplay disabled", true);
            }
            catch (Exception ex) {
                Line($"Unavailable · {ex.GetType().Name}", true);
            }
            for (var i = _used; i < _labels.Count; i++) _labels[i].Hide();
        }

        static double Metric(Performance.Monitor monitor) => Performance.GetMonitor(monitor);

        void RunLines() {
            if (!RunContext.TryGetRunAndPlayer(out var run, out var player)) {
                Line("No active run");
                return;
            }
            Line($"ACT {run.CurrentActIndex + 1}   /   FLOOR {run.ActFloor}   /   {run.CurrentRoom?.RoomType}", heading: true);
            Line($"Seed {run.Rng.StringSeed}");
            Line($"{player.Creature.CurrentHp}/{player.Creature.MaxHp} HP   Block {player.Creature.Block}   Gold {player.Gold}");
            Line($"Deck {player.Deck.Cards.Count}   Relics {player.Relics.Count()}   Potions {player.Potions.Count()}");
            if (Detail) {
                Line($"RNG  Shuffle {run.Rng.Shuffle.ToSerializable().counter}   AI {run.Rng.MonsterAi.ToSerializable().counter}   UpFront {run.Rng.UpFront.ToSerializable().counter}");
                return;
            }
            if (player.PlayerCombatState is not { } c) return;
            var combat = CombatManager.Instance.DebugOnlyGetState();
            Line($"TURN {combat?.RoundNumber}   /   {combat?.CurrentSide}", heading: true);
            Line($"Energy {c.Energy}   Hand {c.Hand.Cards.Count}   Draw {c.DrawPile.Cards.Count}");
            Line($"Discard {c.DiscardPile.Cards.Count}   Exhaust {c.ExhaustPile.Cards.Count}");
            if (combat == null) return;
            foreach (var e in combat.Enemies.Where(e => e.IsAlive).Take(3))
                Line($"{e.Name}   {e.CurrentHp} HP   {e.Monster?.NextMove?.Id}");
        }

        void ReplayLines() {
            Line($"REPLAY   /   {(CombatReplayPlayback.IsActive ? "ACTIVE" : "IDLE")}", heading: true);
            Line($"Input lock {ReplayInputGuard.IsLocked}   Temp progress {KitLibState.InReplayRun}");
            if (!CombatReplayPlayback.IsActive) return;
            Line($"{CombatReplayPlayback.EventIndex}/{CombatReplayPlayback.EventCount}   {CombatReplayPlayback.SpeedLabel}   Paused {CombatReplayPlayback.IsPaused}");
            if (!CombatReplayPlayback.IsRunSession || !Detail) return;
            Line($"Seeking {ReplayDispatcher.IsSeeking}   Live {ReplayLiveMode.Enabled}");
            Line($"Action {ReplayState.ActionInFlight}   Map {ReplayDispatcher.MapMoveInFlight}");
            Line($"Card {ReplayState.CardPlayInFlight}   Potion {ReplayState.PotionInFlight}");
            if (ReplayEngine.PeekNext(out var cmd)) Line($"Next   {cmd?.GetType().Name}");
        }

        void Line(string text, bool alert = false, bool heading = false) {
            if (_used == _labels.Count) {
                var label = new Label { MouseFilter = MouseFilterEnum.Ignore, ClipText = true };
                label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
                label.AddThemeConstantOverride("outline_size", 3);
                AddChild(label);
                _labels.Add(label);
            }
            var line = _labels[_used++];
            var width = _size.X * 0.39f;
            line.HorizontalAlignment = _right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            line.Position = new Vector2(_right ? _size.X * 0.96f - width : _size.X * 0.018f,
                _size.Y * 0.16f + _row++ * _font * 1.36f);
            if (line.GetThemeFontSize("font_size") != _font) line.AddThemeFontSizeOverride("font_size", _font);
            line.Size = new Vector2(width, _font * 1.36f);
            line.AddThemeColorOverride("font_color", alert ? new Color("ffdc91") :
                heading ? new Color("97ffe3") : Colors.White);
            line.Text = text.Replace('\n', ' ').Replace('\r', ' ');
            line.Show();
        }
    }
}
