using Godot;
using KitLib.Icons;
using KitLib.Replay;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Rooms;

namespace KitLib.UI;

/// <summary>Standalone overlay for <see cref="KitLib.Replay.CombatReplayPlayback"/>.</summary>
internal static class CombatReplayBarUI {
    const string NodeName = "KitLibCombatReplayBar";
    const int LayerId = 128;
    const float TimelineHeight = 40f;
    const int IconPx = 24;
    static readonly Color BarBg = new(0.055f, 0.07f, 0.09f, 0.94f);
    static readonly Color BarBorder = new(0.22f, 0.22f, 0.24f);
    static readonly Color TrackColor = new(0.18f, 0.18f, 0.20f);
    static readonly Color FillPast = new(0.78f, 0.78f, 0.80f);
    static readonly Color FillCurrent = Colors.White;

    static CanvasLayer? _layer;
    static Button? _playBtn;
    static Button? _restartBtn;
    static Button? _nextBtn;
    static Button? _modeBtn;
    static Button? _liveBtn;
    static Button? _speedBtn;
    static Button? _exitBtn;
    static Label? _status;
    static Label? _matchLabel;
    static HBoxContainer? _timeline;
    static readonly List<ColorRect> _roomFills = new();
    static ShaderMaterial? _whiteIconMat;

    internal static bool IsShowing => _layer != null && GodotObject.IsInstanceValid(_layer);

    internal static void Show(SceneTree tree) {
        if (IsShowing && !_layer!.IsQueuedForDeletion()) {
            Refresh();
            return;
        }
        Hide();
        var layer = new CanvasLayer {
            Name = NodeName,
            Layer = LayerId,
        };

        // Only this panel intercepts pointer events. Let Godot center it as
        // the viewport changes without resizing any game-owned controls.
        var anchor = new CenterContainer {
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        anchor.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        anchor.OffsetTop = anchor.OffsetBottom = 108;
        var dock = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
        dock.AddThemeStyleboxOverride("panel", MakeBarStyle());

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 4);

        var row = new HBoxContainer {
            CustomMinimumSize = new Vector2(0, 44),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        row.AddThemeConstantOverride("separation", 8);

        _playBtn = MakeIconButton(MdiIcon.Pause, I18N.T("replay.bar.pause", "Pause"));
        _playBtn.Pressed += CombatReplayPlayback.TogglePause;
        row.AddChild(_playBtn);

        _status = MakeLabel(18, Colors.White);
        _status.CustomMinimumSize = new Vector2(88, 0);
        row.AddChild(_status);

        var restartBtn = _restartBtn = MakeIconButton(MdiIcon.SkipBackward, I18N.T("replay.bar.restart", "Restart from beginning"));
        _restartBtn.Pressed += CombatReplayPlayback.RestartFromBeginning;
        row.AddChild(_restartBtn);

        _nextBtn = MakeIconButton(MdiIcon.SkipNext, I18N.T("replay.bar.stepNext", "Next sequence"));
        _nextBtn.Pressed += CombatReplayPlayback.StepNext;
        row.AddChild(_nextBtn);

        var modeBtn = _modeBtn = MakeTextButton(I18N.T("replay.bar.auto", "Auto"));
        _modeBtn.CustomMinimumSize = new Vector2(88, 44);
        _modeBtn.Pressed += CombatReplayPlayback.ToggleMode;
        row.AddChild(_modeBtn);

        var liveBtn = _liveBtn = MakeTextButton(I18N.T("replay.bar.live", "Live"));
        _liveBtn.CustomMinimumSize = new Vector2(88, 44);
        _liveBtn.Pressed += CombatReplayPlayback.ToggleLive;
        row.AddChild(_liveBtn);

        var matchLabel = _matchLabel = MakeLabel(18, new Color(0.85f, 0.85f, 0.88f));
        row.AddChild(_matchLabel);

        _speedBtn = MakeTextButton("1×");
        _speedBtn.Pressed += CombatReplayPlayback.CycleSpeed;
        row.AddChild(_speedBtn);

        _exitBtn = MakeTextButton(I18N.T("replay.bar.exit", "End Replay"), MdiIcon.ExitToApp);
        _exitBtn.Pressed += () => {
            Hide();
            CombatReplayPlayback.ExitToMainMenu();
        };
        row.AddChild(_exitBtn);

        var timeline = MakeTimeline();
        var scroll = new ScrollContainer {
            CustomMinimumSize = new Vector2(0, TimelineHeight + 12),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        scroll.AddChild(timeline);
        var details = MakeTextButton("");
        details.Name = "TimelineToggle";
        void Expand(bool expanded) {
            scroll.Visible = expanded;
            restartBtn.Visible = expanded;
            modeBtn.Visible = expanded && !CombatReplayPlayback.IsRunSession;
            liveBtn.Visible = expanded && CombatReplayPlayback.IsRunSession;
            matchLabel.Visible = expanded;
            details.Text = expanded ? I18N.T("replay.bar.less", "Less") : I18N.T("replay.bar.more", "Timeline");
        }
        details.Pressed += () => Expand(!scroll.Visible);
        row.AddChild(details);
        row.MoveChild(details, _exitBtn.GetIndex());
        Expand(false);
        stack.AddChild(row);
        stack.AddChild(scroll);
        dock.AddChild(stack);
        anchor.AddChild(dock);
        layer.AddChild(anchor);
        tree.Root.AddChild(layer);
        _layer = layer;
        CombatReplayPlayback.Changed += Refresh;
        Refresh();
    }

    internal static void Hide() {
        CombatReplayPlayback.Changed -= Refresh;
        if (_layer != null && GodotObject.IsInstanceValid(_layer))
            _layer.QueueFree();
        _layer = null;
        _playBtn = null;
        _restartBtn = null;
        _nextBtn = null;
        _modeBtn = null;
        _liveBtn = null;
        _speedBtn = null;
        _exitBtn = null;
        _status = null;
        _matchLabel = null;
        _timeline = null;
        _roomFills.Clear();
    }

    static Button MakeIconButton(MdiIcon icon, string tooltip) {
        var btn = new Button {
            CustomMinimumSize = new Vector2(44, 44),
            FocusMode = Control.FocusModeEnum.None,
            TooltipText = tooltip,
            IconAlignment = HorizontalAlignment.Center,
            ExpandIcon = true,
            Icon = icon.Texture(IconPx, Colors.White),
        };
        ApplyFlatButton(btn);
        return btn;
    }

    static Button MakeTextButton(string text, MdiIcon? icon = null) {
        var btn = new Button {
            Text = text,
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(icon == null ? 56 : 108, 44),
            IconAlignment = HorizontalAlignment.Left,
        };
        if (icon is { } mdi)
            btn.Icon = mdi.Texture(18, Colors.White);
        ApplyFlatButton(btn);
        btn.AddThemeColorOverride("font_color", Colors.White);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeColorOverride("font_pressed_color", Colors.White);
        btn.AddThemeColorOverride("font_disabled_color", new Color(0.55f, 0.55f, 0.58f));
        btn.AddThemeFontSizeOverride("font_size", 18);
        return btn;
    }

    static void ApplyFlatButton(Button btn) {
        var normal = new StyleBoxFlat {
            BgColor = Colors.Transparent,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 4,
            ContentMarginBottom = 4,
        };
        var hover = new StyleBoxFlat {
            BgColor = new Color(1f, 1f, 1f, 0.08f),
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 4,
            ContentMarginBottom = 4,
        };
        btn.AddThemeStyleboxOverride("normal", normal);
        btn.AddThemeStyleboxOverride("hover", hover);
        btn.AddThemeStyleboxOverride("pressed", hover);
        btn.AddThemeStyleboxOverride("focus", normal);
        btn.AddThemeStyleboxOverride("disabled", normal);
    }

    static Label MakeLabel(int size, Color color) {
        var label = new Label {
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    static void Refresh() {
        if (_playBtn == null || _restartBtn == null || _nextBtn == null || _modeBtn == null ||
            _liveBtn == null || _speedBtn == null || _status == null || _matchLabel == null)
            return;

        var finished = CombatReplayPlayback.IsFinished;
        var active = CombatReplayPlayback.IsActive;
        var manual = CombatReplayPlayback.IsManual;
        bool paused = CombatReplayPlayback.IsPaused;
        _playBtn.Disabled = finished || !active;
        _speedBtn.Disabled = finished || !active || manual;
        _restartBtn.Disabled = !CombatReplayPlayback.CanRestart;
        _nextBtn.Visible = manual;
        _nextBtn.Disabled = !CombatReplayPlayback.CanStep;
        _playBtn.Icon = (paused
            ? MdiIcon.Play
            : MdiIcon.Pause).Texture(IconPx, Colors.White);
        _playBtn.TooltipText = paused
            ? I18N.T("replay.bar.play", "Play")
            : I18N.T("replay.bar.pause", "Pause");
        _modeBtn.Text = manual
            ? I18N.T("replay.bar.manual", "Manual")
            : I18N.T("replay.bar.auto", "Auto");
        bool live = CombatReplayPlayback.IsLive;
        _liveBtn.Text = live
            ? I18N.T("replay.bar.live", "Live")
            : I18N.T("replay.bar.liveOff", "Game speed");
        _liveBtn.TooltipText = I18N.T(
            "replay.bar.liveTip",
            "On: real-player pace. Off: game speed.");
        _liveBtn.Disabled = finished || !active;
        string speed = CombatReplayPlayback.SpeedLabel;
        _speedBtn.Text = speed;
        _speedBtn.TooltipText = I18N.T("replay.bar.speed", "Speed {0}", speed);
        _matchLabel.Text = CombatReplayPlayback.IsRunSession
            ? I18N.T("replay.bar.run", "DevTools")
            : I18N.T("replay.bar.match", "Official");
        int index = CombatReplayPlayback.EventIndex;
        int count = CombatReplayPlayback.EventCount;
        _status.Text = finished
            ? I18N.T("replay.bar.done", "Replay finished")
            : I18N.T("replay.bar.progress", "{0} / {1}", index, count);
        RefreshTimeline();
    }

    static StyleBoxFlat MakeBarStyle() {
        return new StyleBoxFlat {
            BgColor = BarBg,
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 6,
            ContentMarginBottom = 6,
            CornerRadiusTopLeft = 12,
            CornerRadiusTopRight = 12,
            CornerRadiusBottomLeft = 12,
            CornerRadiusBottomRight = 12,
            BorderWidthTop = 1,
            BorderWidthBottom = 1,
            BorderWidthLeft = 1,
            BorderWidthRight = 1,
            BorderColor = BarBorder,
        };
    }

    static Control MakeTimeline() {
        _timeline = new HBoxContainer {
            CustomMinimumSize = new Vector2(0, TimelineHeight),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.Fill,
        };
        _timeline.AddThemeConstantOverride("separation", 4);
        return _timeline;
    }

    static void RefreshTimeline() {
        if (_timeline == null)
            return;

        var rooms = CombatReplayPlayback.Rooms;
        if (_roomFills.Count != rooms.Count) {
            foreach (var child in _timeline.GetChildren()) {
                _timeline.RemoveChild(child);
                // Seeking can rebuild this very segment during its GuiInput signal.
                child.QueueFree();
            }
            _roomFills.Clear();
            for (int i = 0; i < rooms.Count; i++)
                _timeline.AddChild(MakeRoomSegment(rooms[i], i));
        }

        int current = CombatReplayPlayback.CurrentRoomIndex;
        bool finished = CombatReplayPlayback.IsFinished;
        float progress = CombatReplayPlayback.RoomProgress;
        for (int i = 0; i < _roomFills.Count; i++) {
            float ratio = finished || i < current ? 1f : i == current ? progress : 0f;
            _roomFills[i].AnchorRight = ratio;
            _roomFills[i].Color = i == current && !finished ? FillCurrent : FillPast;
        }
    }

    static Control MakeRoomSegment(ReplayRoomSegment room, int index) {
        var col = new VBoxContainer {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Stop,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            TooltipText = RoomTooltip(room),
        };
        col.AddThemeConstantOverride("separation", 3);
        col.GuiInput += e => {
            if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                return;
            col.AcceptEvent();
            CombatReplayPlayback.SeekToRoom(index);
        };

        var icon = new TextureRect {
            CustomMinimumSize = new Vector2(18, 18),
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Texture = LoadRoomIcon(room),
            Material = WhiteIconMaterial(),
        };
        col.AddChild(icon);

        var track = new ColorRect {
            CustomMinimumSize = new Vector2(0, 6),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkEnd,
            Color = TrackColor,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ClipContents = true,
        };
        var fill = new ColorRect {
            Color = FillPast,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        fill.SetAnchor(Side.Left, 0);
        fill.SetAnchor(Side.Top, 0);
        fill.SetAnchor(Side.Bottom, 1);
        fill.SetAnchor(Side.Right, 0);
        fill.OffsetLeft = 0;
        fill.OffsetTop = 0;
        fill.OffsetRight = 0;
        fill.OffsetBottom = 0;
        track.AddChild(fill);
        _roomFills.Add(fill);
        col.AddChild(track);
        return col;
    }

    static string RoomTooltip(ReplayRoomSegment room) {
        string name = room.IsStartingBonus
            ? I18N.T("replay.bar.roomNeow", "Starting bonus")
            : room.RoomType switch {
                RoomType.Monster => I18N.T("map.roomNormal", "Normal"),
                RoomType.Elite => I18N.T("map.roomElite", "Elite"),
                RoomType.Boss => I18N.T("map.roomBoss", "Boss"),
                RoomType.Event => I18N.T("map.roomEvent", "Event"),
                RoomType.Shop => I18N.T("map.roomShop", "Shop"),
                RoomType.Treasure => I18N.T("map.roomTreasure", "Treasure"),
                RoomType.RestSite => I18N.T("map.roomRest", "Rest Site"),
                _ => room.PointType == MapPointType.Unknown
                    ? I18N.T("replay.bar.roomUnknown", "Unknown")
                    : I18N.T("replay.bar.room", "{0}", room.RoomType),
            };
        string seek = CombatReplayPlayback.IsRunSession
            ? I18N.T("replay.bar.seekRoom", "Click to jump to this room")
            : I18N.T("replay.bar.seekCombatOnly", "This replay is a single combat. Click to restart.");
        return $"{name}\n{seek}";
    }

    static Texture2D? LoadRoomIcon(ReplayRoomSegment room) {
        string? path = ImageHelper.GetRoomIconPath(room.PointType, room.RoomType, room.ModelId)
            ?? ImageHelper.GetRoomIconPath(room.PointType, room.RoomType, null);
        if (string.IsNullOrEmpty(path) && room.IsStartingBonus)
            path = ImageHelper.GetRoomIconPath(MapPointType.Unknown, RoomType.Event, null);
        if (string.IsNullOrEmpty(path))
            return null;
        try {
            if (PreloadManager.Cache.ContainsKey(path)) {
                try {
                    return PreloadManager.Cache.GetCompressedTexture2D(path);
                }
                catch (Exception) {
                    return PreloadManager.Cache.GetTexture2D(path);
                }
            }
            return ResourceLoader.Load<Texture2D>(path);
        }
        catch (Exception) {
            return null;
        }
    }

    static ShaderMaterial WhiteIconMaterial() {
        if (_whiteIconMat != null)
            return _whiteIconMat;
        var shader = new Shader {
            Code =
                "shader_type canvas_item;\n" +
                "void fragment() {\n" +
                "  vec4 c = texture(TEXTURE, UV);\n" +
                "  COLOR = vec4(1.0, 1.0, 1.0, c.a);\n" +
                "}\n",
        };
        _whiteIconMat = new ShaderMaterial { Shader = shader };
        return _whiteIconMat;
    }
}
