using System;
using Godot;

namespace KitLib.UI;

internal static class HudTouchSheet {
    internal static bool IsMobile => OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();

    internal static (Control Root, VBoxContainer Content) Create(Node parent, string name, Action close) {
        var (root, content, panel) = DevMainMenuOverlay.CreateWithPanel(parent, name, 0, close);
        root.TopLevel = true;
        panel.AnchorLeft = 0;
        panel.AnchorRight = 1;
        panel.AnchorTop = 0.28f;
        panel.AnchorBottom = 1;
        panel.OffsetLeft = 10;
        panel.OffsetRight = -10;

        var window = parent.GetWindow();
        int restingHeight = window.Size.Y;
        var timer = new Godot.Timer { WaitTime = 0.08, Autostart = true };
        timer.Timeout += () => {
            int height = window.Size.Y;
            int keyboard = DisplayServer.VirtualKeyboardGetHeight();
            if (keyboard == 0)
                restingHeight = height;
            // The launcher may already resize the viewport when the keyboard opens.
            int overlap = Math.Max(0, keyboard - Math.Max(0, restingHeight - height));
            float inset = height > 0 ? overlap * root.Size.Y / height : 0;
            panel.AnchorTop = keyboard > 0 ? 0 : 0.28f;
            panel.OffsetBottom = -inset;
        };
        root.AddChild(timer);
        return (root, content);
    }
}
