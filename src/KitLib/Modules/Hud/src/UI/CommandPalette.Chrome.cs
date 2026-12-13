using Godot;
using KitLib.Icons;
using KitLib.Settings;
using MegaCrit.Sts2.Core.Combat;

namespace KitLib.UI;

internal sealed partial class CommandPalette {
    const string Mint = "93e8d5", Dim = "b0b4bc", Bright = "f2f4f7", Blue = "83c6ff";
    const int Header = 70, Foot = 54;
    readonly Panel _box = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    readonly ColorRect _shade = new() { MouseFilter = Control.MouseFilterEnum.Stop };
    readonly Control _body = new() { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Pass };
    readonly Control _bar = new();
    readonly Control _hints = new();
    readonly Control _leading = new();
    readonly Control _tools = new();
    readonly Panel _notice = new() { Visible = false };
    readonly Label _noticeText = new();
    Tween? _sizeTween, _openTween, _pageTween, _noticeTween, _highlightTween;
    float _visibility;
    string _page = "", _rendered = "";
    bool Wide => _page.Length > 0;
    bool _returning;
    readonly Stack<(string Page, string Text)> _history = new();

    // Keep the scene and its paused state intact. The back buffer is sampled only
    // while this modal is in the tree, never by the diagnostics overlay.
    const string Backdrop = """
        shader_type canvas_item;
        uniform sampler2D frame : hint_screen_texture, repeat_disable, filter_linear_mipmap;
        void fragment() {
            vec3 blurred = textureLod(frame, SCREEN_UV, 2.0).rgb;
            COLOR = vec4(mix(blurred,vec3(.016,.024,.035),.45), COLOR.a);
        }
        """;

    static StyleBoxFlat Surface(string fill, int radius, string? border = null) {
        var style = new StyleBoxFlat { BgColor = new Color(fill) };
        style.SetCornerRadiusAll(radius);
        if (border != null) {
            style.BorderColor = new Color(border);
            style.SetBorderWidthAll(1);
        }
        return style;
    }

    static T Place<T>(Node parent, T node, float x, float y, float w, float h) where T : Control {
        parent.AddChild(node);
        node.Position = new Vector2(x, y);
        node.Size = new Vector2(w, h);
        if (node is Label or Panel or TextureRect or ColorRect) node.MouseFilter = Control.MouseFilterEnum.Ignore;
        return node;
    }

    static Label TextAt(Node parent, string text, float x, float y, float w, float h, int font = 13,
        string color = Dim, HorizontalAlignment align = HorizontalAlignment.Left, bool bold = false) {
        var label = new Label {
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = align,
            Text = text
        };
        label.AddThemeFontSizeOverride("font_size", font);
        label.AddThemeColorOverride("font_color", new Color(color));
        if (bold) {
            label.AddThemeConstantOverride("outline_size", 1);
            label.AddThemeColorOverride("font_outline_color", new Color(color + "80"));
        }
        return Place(parent, label, x, y, w, h);
    }

    static Panel Tile(Node parent, float x, float y, float w, float h, string color, int radius, string? edge = null) {
        var panel = Place(parent, new Panel(), x, y, w, h);
        panel.AddThemeStyleboxOverride("panel", Surface(color, radius, edge));
        return panel;
    }

    static TextureRect Glyph(Node parent, MdiIcon icon, float x, float y, int size, string color) =>
        Place(parent, new TextureRect {
            Texture = icon.Texture(size * 2, new Color(color)),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
        }, x, y, size, size);

    static void Clear(Node parent) {
        foreach (var child in parent.GetChildren()) {
            if (child is Control c) c.Hide();
            child.QueueFree();
        }
    }

    static Tween Animate(Node node) => node.CreateTween().SetPauseMode(Tween.TweenPauseMode.Process)
        .SetIgnoreTimeScale(true).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);

    Button Chip(Control parent, string title, float x, float y, float w, float h, Action action,
        bool selected = false, bool disabled = false, string accent = Mint, bool flat = false) {
        var b = new Button {
            Text = title,
            ClipText = true,
            FocusMode = Control.FocusModeEnum.None,
            Disabled = disabled,
            MouseDefaultCursorShape = disabled ? Control.CursorShape.Arrow : Control.CursorShape.PointingHand
        };
        var normal = Surface(selected ? accent + "1c" : flat ? "00000000" : "ffffff09", 8,
            selected ? accent + "66" : null);
        b.AddThemeStyleboxOverride("normal", normal);
        b.AddThemeStyleboxOverride("disabled", normal);
        b.AddThemeStyleboxOverride("hover", Surface(selected ? accent + "32" : "ffffff16", 8));
        b.AddThemeStyleboxOverride("pressed", Surface(accent + "24", 8));
        b.AddThemeFontSizeOverride("font_size", 13);
        b.AddThemeColorOverride("font_color", new Color(selected ? accent : "d0d4dc"));
        b.AddThemeColorOverride("font_disabled_color", new Color("74777d"));
        b.PivotOffset = new Vector2(w / 2, h / 2);
        Tween? press = null;
        void ScaleTo(float factor) {
            press?.Kill();
            press = Animate(b);
            press.TweenProperty(b, "scale", Vector2.One * factor, Duration(.10));
        }
        var glow = Tile(b, 0, 0, w, h, "ffffff0b", 8);
        glow.Modulate = Colors.Transparent;
        Tween? hover = null;
        void Fade(float alpha) {
            if (b.Disabled) return;
            hover?.Kill();
            hover = Animate(b);
            hover.TweenProperty(glow, "modulate:a", alpha, Duration(.14));
        }
        b.MouseEntered += () => Fade(1);
        b.MouseExited += () => Fade(0);
        b.ButtonDown += () => ScaleTo(w > 300 ? .993f : .966f);
        b.ButtonUp += () => ScaleTo(1);
        b.Pressed += () => {
            if (_closing || _busy) return;
            try { action(); }
            catch (Exception ex) { Toast(ex.Message); }
        };
        return Place(parent, b, x, y, w, h);
    }

    static void Keycap(Control parent, string key, float x, float y, int w) {
        var box = Tile(parent, x, y, w, 22, "ffffff06", 6, "ffffff31");
        TextAt(box, key, 1, 0, w - 2, 22, 12, Bright, HorizontalAlignment.Center);
    }

    void BuildChrome() {
        AddChild(_shade);
        _shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _shade.Color = new Color("07090b80");
        if (RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility") {
            _shade.Color = Colors.White;
            _shade.Material = new ShaderMaterial { Shader = new Shader { Code = Backdrop } };
        }
        _shade.GuiInput += e => {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) Close();
        };
        AddChild(_box);
        var skin = Surface("16181afb", 23, "ffffff3d");
        skin.ShadowSize = 32;
        skin.ShadowOffset = new Vector2(0, 12);
        skin.ShadowColor = new Color("00000065");
        _box.AddThemeStyleboxOverride("panel", skin);
        var wash = new GradientTexture2D {
            Gradient = new Gradient { Colors = [new Color("ffffff0c"), new Color("ffffff00")] },
            FillTo = new Vector2(.85f, .7f)
        };
        var sheen = Place(_box, new TextureRect { Texture = wash, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize }, 6, 6, 0, 0);
        sheen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect, margin: 6);
        Place(_box, _leading, 0, 0, 124, Header);
        Place(_box, _tools, 0, 0, 150, Header);
        var manual = Chip(_tools, "", 0, 18, 94, 34, Manual, flat: true);
        Glyph(manual, MdiIcon.BookOpenVariant, 7, 8, 17, Dim);
        TextAt(manual, L("Help", "手册"), 29, 0, 36, 34, 12);
        Keycap(manual, "?", 65, 6, 22);
        var esc = Chip(_tools, "", 104, 18, 42, 34, Back, flat: true);
        Keycap(esc, "esc", 4, 6, 34);
        _query.AddThemeFontSizeOverride("font_size", 19);
        foreach (var key in new[] { "normal", "focus", "read_only" }) _query.AddThemeStyleboxOverride(key, new StyleBoxEmpty());
        _query.AddThemeColorOverride("font_color", new Color(Bright));
        _query.AddThemeColorOverride("font_placeholder_color", new Color("999fa8"));
        _query.AddThemeColorOverride("caret_color", new Color(Mint));
        _query.CaretBlink = true;
        Place(_box, _query, 55, 6, 440, Header - 12);
        var line = Tile(_box, 1, Header - 1, 700, 1, "ffffff17", 0);
        line.AnchorRight = 1;
        line.OffsetRight = -1;
        Place(_box, _body, 1, Header, 706, 0);
        Place(_box, _bar, 0, 0, 708, Foot);
        _bar.MouseFilter = Control.MouseFilterEnum.Stop;
        var rule = Tile(_bar, 1, 0, 706, 1, "ffffff17", 0);
        rule.AnchorRight = 1;
        rule.OffsetRight = -1;
        Glyph(_bar, MdiIcon.From("layers-outline"), 20, 17, 20, Mint);
        TextAt(_bar, "KitLib", 47, 0, 52, Foot, 14, Bright, bold: true);
        _footer.AddThemeFontSizeOverride("font_size", 12);
        _footer.AddThemeColorOverride("font_color", new Color(Dim));
        _footer.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _footer.VerticalAlignment = VerticalAlignment.Center;
        Place(_bar, _footer, 101, 0, 350, Foot);
        Place(_bar, _hints, 0, 0, 235, Foot);
        _box.GuiInput += e => {
            if (e is not InputEventMouseButton { Pressed: true } m) return;
            if (m.ButtonIndex == MouseButton.WheelDown) Move(1);
            if (m.ButtonIndex == MouseButton.WheelUp) Move(-1);
        };
        AddChild(_notice);
        _notice.MouseFilter = Control.MouseFilterEnum.Ignore;
        _notice.AddThemeStyleboxOverride("panel", Surface("1e2728fc", 13, "93e8d568"));
        Glyph(_notice, MdiIcon.TextBoxOutline, 15, 13, 20, Mint);
        _noticeText.AddThemeFontSizeOverride("font_size", 14);
        _noticeText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _noticeText.VerticalAlignment = VerticalAlignment.Center;
        Place(_notice, _noticeText, 46, 0, 435, 46);
    }

    void Toast(string text) {
        _noticeTween?.Kill();
        _noticeText.Text = text;
        var size = GetViewport().GetVisibleRect().Size;
        _notice.Size = new Vector2(500, Math.Max(46, _noticeText.GetCombinedMinimumSize().Y + 12));
        _noticeText.Size = new Vector2(435, _notice.Size.Y);
        _notice.Scale = Vector2.One * Math.Min(_box.Scale.X, (size.X - 20) / 500);
        var pos = new Vector2((size.X - _notice.Size.X * _notice.Scale.X) / 2, size.Y - _notice.Size.Y * _notice.Scale.Y - 16);
        pos.Y = size.Y * .03f;
        _notice.Position = pos;
        _notice.Show();
        _noticeTween = Animate(_notice);
        _noticeTween.TweenProperty(_notice, "position:y", pos.Y, Duration(.22)).From(0f);
        _noticeTween.Parallel().TweenProperty(_notice, "modulate:a", 1f, Duration(.22)).From(0f);
        _noticeTween.TweenInterval(2.3);
        _noticeTween.TweenProperty(_notice, "modulate:a", 0f, Duration(.165));
        _noticeTween.Parallel().TweenProperty(_notice, "position:y", pos.Y - 8, Duration(.165));
        _noticeTween.TweenCallback(Callable.From(_notice.Hide));
    }

    void Reveal(bool opening) {
        _openTween?.Kill();
        _openTween = Animate(this);
        _openTween.SetTrans(Tween.TransitionType.Linear);
        var from = _visibility;
        var duration = opening ? .255f : .15f;
        _openTween.TweenMethod(Callable.From<float>(v => {
            _visibility = Mathf.Lerp(from, opening ? 1f : 0f, Ease(v));
            float shade = Mathf.Lerp(from, opening ? 1f : 0f, Ease(Math.Min(1, v * duration / (opening ? .175f : .145f))));
            _shade.Modulate = new Color(1, 1, 1, shade);
            _box.Modulate = new Color(1, 1, 1, _visibility);
            Layout();
        }), 0f, 1f, Duration(duration));
        if (!opening) _openTween.TweenCallback(Callable.From(FinishClose));
        else _shade.Modulate = _box.Modulate = Colors.Transparent;
    }

    void Layout() {
        var size = GetViewport().GetVisibleRect().Size;
        var w = _box.Size.X;
        var h = _box.Size.Y;
        float wide = Math.Clamp((w - 708) / 332, 0, 1);
        float factor = Math.Min(Math.Clamp(size.Y / 798, .92f, 1.55f),
            Math.Min((size.X - 24) / Math.Max(w, 708), (size.Y - 24) / Math.Max(h, 584)));
        _box.PivotOffset = new Vector2(w * .5f, 0);
        _box.Scale = Vector2.One * factor * (1 - (1 - _visibility) * (_closing ? .024f : .037f));
        _box.Position = new Vector2((size.X - w) / 2, Math.Min(size.Y * (.13f - .07f * wide),
            (size.Y - h * factor) / 2) - (_closing ? 12 : 17) * (1 - _visibility));
        _tools.Position = new Vector2(w - 160, 0);
        _query.Size = new Vector2(w - _query.Position.X - 170, Header - 12);
        _bar.Position = new Vector2(0, h - Foot);
        _bar.Size = new Vector2(w, Foot);
        _footer.Size = new Vector2(w - 345, Foot);
        _hints.Position = new Vector2(w - 235, 0);
        _body.Size = new Vector2(w - 2, Math.Max(0, h - Header - Foot));
    }

    void Present(string view, int height, string primary, string secondary) {
        bool changed = _rendered != view;
        _rendered = view;
        if (changed) {
            Clear(_leading);
            if (Wide) {
                Chip(_leading, "←", 12, 18, 36, 34, Back, flat: true);
                var badge = Tile(_leading, 56, 19, 65, 32, Mint + "15", 8);
                TextAt(badge, "/" + _page, 0, 0, 65, 32, 14, Mint, HorizontalAlignment.Center);
            }
            else Glyph(_leading, MdiIcon.Magnify, 19, 23, 25, Dim);
            _query.Position = new Vector2(Wide ? 132 : 55, 6);
            _query.PlaceholderText = Wide ? (_page == "cards" ? L("Card name or ID…", "输入卡名或 ID…") : L("Filter enemies…", "搜索敌人…"))
                : L("Search tools or type a / command…", "搜索工具或输入 / 命令…");
        }
        Clear(_hints);
        Chip(_hints, "", 0, 8, 124, 38, () => Execute(_selected), flat: true);
        var actions = Chip(_hints, "", 132, 8, 96, 38, () => {
            if (_confirm) Back();
            else if (Wide) CycleTab(1);
            else if (_picker is { } cmd) Pick(cmd.SwitchPile(Commands.CardCommand.Piles[(Array.IndexOf(Commands.CardCommand.Piles, cmd.Target) + 1) % 5]));
            else ToggleActions();
        }, flat: true);
        actions.TooltipText = L("Actions • Ctrl+Tab", "操作菜单 · Ctrl+Tab");
        TextAt(_hints, primary, 0, 0, 84, Foot, 12, Bright, HorizontalAlignment.Right);
        Keycap(_hints, "↵", 91, 16, 26);
        Tile(_hints, 129, 12, 1, 30, "ffffff18", 0);
        TextAt(_hints, _confirm ? L("Cancel", "取消") : secondary, 133, 0, 51, Foot, 12, Dim, HorizontalAlignment.Right);
        Keycap(_hints, _confirm ? "esc" : "Tab", 191, 16, 32);
        if (_footer.Text.Length == 0) {
            var scene = KitLibState.InReplayRun ? L("Replay", "回放中") : CombatManager.Instance?.IsInProgress == true
                ? L("Combat", "战斗中") : RunContext.TryGetRunAndPlayer(out _, out _) ? L("Run", "局内") : L("Main menu", "主菜单");
            Message("●  " + scene);
        }
        var target = new Vector2(Wide ? 1040 : 708, Header + Foot + height);
        _sizeTween?.Kill();
        if (_box.Size.X < 1 || _visibility == 0) _box.Size = target;
        else if (_box.Size != target) {
            var from = _box.Size;
            var duration = from.X == target.X ? .185f : .23f;
            _sizeTween = Animate(this).SetTrans(Tween.TransitionType.Linear);
            _sizeTween.TweenMethod(Callable.From<float>(t => {
                _box.Size = new Vector2(Mathf.Lerp(from.X, target.X, Ease(t)),
                    Mathf.Lerp(from.Y, target.Y, Ease(Math.Min(1, t * duration / .185f))));
                Layout();
            }), 0f, 1f, Duration(duration));
        }
        Layout();
        _pageTween?.Kill();
        float direction = _returning ? -1 : 1;
        _pageTween = Animate(_body).SetTrans(Tween.TransitionType.Linear);
        _pageTween.TweenMethod(Callable.From<float>(t => {
            var progress = Ease(t);
            _body.Modulate = new Color(1, 1, 1, Mathf.Lerp(changed ? .3f : .78f, 1, progress));
            _body.Position = new Vector2(1 + (changed ? 15 * direction * (1 - progress) : 0), Header);
        }), 0f, 1f, Duration(changed ? .185 : .09));
        _returning = false;
    }
}
