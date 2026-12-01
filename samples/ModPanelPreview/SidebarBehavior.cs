namespace KitLib.ModPanelPreview;

public static class SidebarBehavior {
    public static int GetNextIndex(int current, int delta, int count) {
        // Wrap from the last row to the first, and from the first to the last.
        return (current + delta + count) % count;
    }
}
