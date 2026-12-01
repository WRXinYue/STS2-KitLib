using System;
using System.Text;
using Godot;
using KitLib.Logging;
using KitLib.Settings;

namespace KitLib.UI;

internal sealed class ExternalLogWindow {
    private const string LaunchArgument = "--kitlib-external-panels";
    private static ExternalLogWindow? _current;
    private readonly Window _window;
    private readonly RichTextLabel _terminal;
    private Rect2I _bounds;
    private ulong _saveAfter;
    private int _revision = -1;
    private LogViewerFilterSnapshot? _filter;
    private bool _following = true;
    private bool _updating;

    internal static bool IsSupported =>
        !HudTouchSheet.IsMobile && DisplayServer.HasFeature(DisplayServer.Feature.Subwindows);

    internal static void Schedule() {
        if (IsSupported && Array.IndexOf(OS.GetCmdlineUserArgs(), LaunchArgument) >= 0)
            Callable.From(Open).CallDeferred();
    }

    internal static void Open() {
        if (!IsSupported || Engine.GetMainLoop() is not SceneTree tree)
            return;
        var current = _current ??= new ExternalLogWindow(tree.Root);
        if (current._window.Mode == Window.ModeEnum.Minimized)
            current._window.Mode = Window.ModeEnum.Windowed;
        current._window.GrabFocus();
    }

    private ExternalLogWindow(Window game) {
        _window = new Window {
            Name = "KitLibExternalLogs",
            Title = I18N.T("log.externalTitle", "KitLib Logs"),
            Visible = false,
            ForceNative = true,
            ProcessMode = Node.ProcessModeEnum.Always,
            ContentScaleMode = Window.ContentScaleModeEnum.CanvasItems,
        };
        var fallbackFont = new SystemFont {
            FontNames = ["Menlo", "Consolas", "DejaVu Sans Mono", "monospace"],
        };
        Font font = fallbackFont;
        if (OperatingSystem.IsMacOS()) {
            var terminalFont = new FontFile();
            const string path = "/System/Applications/Utilities/Terminal.app/Contents/Resources/Fonts/SFMono-Terminal.ttf";
            if (terminalFont.LoadDynamicFont(path) == Error.Ok) {
                var chineseFont = new FontFile();
                if (chineseFont.LoadDynamicFont("/System/Library/Fonts/Hiragino Sans GB.ttc") == Error.Ok)
                    terminalFont.Fallbacks.Add(chineseFont);
                terminalFont.Fallbacks.Add(fallbackFont);
                font = terminalFont;
            }
        }
        _window.Theme = new Theme { DefaultFont = font, DefaultFontSize = 11 };
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat {
            BgColor = new Color("191919"),
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 10,
            ContentMarginBottom = 10,
        });
        _window.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _terminal = new RichTextLabel {
            Name = "Terminal",
            BbcodeEnabled = true,
            SelectionEnabled = true,
            ContextMenuEnabled = true,
            ScrollActive = true,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
        };
        _terminal.AddThemeColorOverride("default_color", new Color("e2e2e2"));
        _terminal.AddThemeFontOverride("normal_font", font);
        _terminal.AddThemeFontSizeOverride("normal_font_size", 11);
        _terminal.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        _terminal.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        panel.AddChild(_terminal);
        _terminal.GetVScrollBar().ValueChanged += value => {
            if (_updating)
                return;
            var bar = _terminal.GetVScrollBar();
            _following = value >= bar.MaxValue - bar.Page - 12;
        };
        LogCollector.RefreshFileSnapshot();
        var timer = new Godot.Timer { WaitTime = 0.25, Autostart = true };
        timer.Timeout += Tick;
        _window.AddChild(timer);
        _window.CloseRequested += Close;
        _window.TreeExiting += () => {
            SaveBounds();
            if (_current == this)
                _current = null;
        };
        game.AddChild(_window);
        int screen = game.CurrentScreen;
        var area = DisplayServer.ScreenGetUsableRect(screen);
        float scale = DisplayServer.ScreenGetScale(screen);
        var size = new Vector2I(Mathf.RoundToInt(580 * scale), Mathf.RoundToInt(500 * scale));
        _bounds = SettingsStore.Current.ExternalLogWindowBounds is [var x, var y, var w, var h] && w > 0 && h > 0
            ? new Rect2I(x, y, w, h)
            : new Rect2I(area.GetCenter() - size / 2, size);
        int targetScreen = DisplayServer.GetScreenFromRect(new Rect2(_bounds.Position, _bounds.Size));
        if (targetScreen < 0)
            targetScreen = screen;
        area = DisplayServer.ScreenGetUsableRect(targetScreen);
        _bounds.Size = _bounds.Size.Min(area.Size);
        _bounds.Position = _bounds.Position.Clamp(area.Position, area.End - _bounds.Size);
        _window.ContentScaleFactor = DisplayServer.ScreenGetScale(targetScreen);
        _window.MinSize = new Vector2I(260, 200);
        _window.Size = _bounds.Size;
        _window.Position = _bounds.Position;
        _window.Show();
        if (_window.Position != _bounds.Position)
            _window.Position = _bounds.Position;
        Refresh();
    }

    private void Tick() {
        if (!_window.Visible)
            return;
        if (_window.Mode == Window.ModeEnum.Windowed) {
            var bounds = new Rect2I(_window.Position, _window.Size);
            if (bounds != _bounds) {
                _bounds = bounds;
                _saveAfter = Time.GetTicksMsec() + 600;
            }
            float scale = DisplayServer.ScreenGetScale(_window.CurrentScreen);
            if (_window.ContentScaleFactor != scale)
                _window.ContentScaleFactor = scale;
        }
        if (_saveAfter != 0 && Time.GetTicksMsec() >= _saveAfter)
            SaveBounds();
        if (_revision != LogCollector.Revision || _filter != LogStreamHub.CurrentFilter)
            Refresh();
    }

    private void Refresh() {
        var filter = LogStreamHub.CurrentFilter;
        var entries = LogCollector.GetSnapshot(out _revision);
        var output = LogViewerUI.BuildTerminalText(entries, filter);
        var bar = _terminal.GetVScrollBar();
        double previous = bar.Value;
        bool follow = _following;
        _filter = filter;
        _updating = true;
        try {
            _terminal.Text = output;
        }
        finally {
            _updating = false;
        }
        Callable.From(() => {
            if (!GodotObject.IsInstanceValid(_terminal) || !_terminal.IsInsideTree())
                return;
            _updating = true;
            try {
                bar.Value = follow ? bar.MaxValue : previous;
                _following = follow;
            }
            finally {
                _updating = false;
            }
        }).CallDeferred();
    }

    private void Close() {
        if (_window.Mode == Window.ModeEnum.Windowed)
            _bounds = new Rect2I(_window.Position, _window.Size);
        SaveBounds();
        _window.Hide();
        _window.QueueFree();
        _current = null;
    }

    private void SaveBounds() {
        _saveAfter = 0;
        SettingsStore.Current.ExternalLogWindowBounds =
            [_bounds.Position.X, _bounds.Position.Y, _bounds.Size.X, _bounds.Size.Y];
        SettingsStore.Save();
    }
}
