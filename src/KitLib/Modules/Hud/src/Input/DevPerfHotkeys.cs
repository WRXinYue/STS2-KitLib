using Godot;
using KitLib.Settings;
using KitLib.UI;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Debug;

namespace KitLib.Hotkeys;

internal static class DevPerfHotkeys {
    internal static bool TryHandle(InputEventKey key, Viewport viewport) {
        var settings = SettingsStore.Current;
        if (!key.Pressed || key.Echo || key.MetaPressed || !settings.HotkeysEnabled ||
            !KitLibState.IsActive || viewport.GuiGetFocusOwner() is LineEdit or TextEdit)
            return false;

        var binding = settings.HotkeyTogglePerfHud;
        // Existing profiles keep Ctrl+Shift+P. Do not add aliases for custom bindings.
        var defaultKey = binding.Keycode == Key.F3 && !binding.Ctrl && !binding.Alt && !binding.Shift;
        var legacy = binding.Keycode == Key.P && binding.Ctrl && binding.Shift && !binding.Alt;
        var f3 = key.Keycode == Key.F3 && !key.CtrlPressed && !key.AltPressed;
        if (f3 && (NGame.IsTrailerMode || NDevConsole.IsConsoleVisible || !NGame.IsGameFocusedWindow() ||
            OfficialGameInput.UsesPlayerKeyboardShortcut(Key.F3))) return false;
        if (!binding.Matches(key) && !(f3 && (defaultKey || legacy))) return false;
        if (f3 && key.ShiftPressed && (defaultKey || legacy))
            DevPerfOverlayUI.SetPage(true, !settings.PerfHudEnabled || !DevPerfOverlayUI.Detail);
        else
            DevPerfOverlayUI.SetPage(!settings.PerfHudEnabled);
        viewport.SetInputAsHandled();
        return true;
    }
}
