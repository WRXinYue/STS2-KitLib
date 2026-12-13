using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer.Game;

namespace KitLib.Replay.Patches.Record;

using KitLib.Replay;

/// <summary>
/// Harmony prefix on EventSynchronizer.ChooseLocalOption(int index) that records
/// the chosen option to the action buffer.
///
/// Format: "ChooseEventOption {index} {textKey}"
/// The index ensures correct replay even when multiple options share a TextKey
/// (e.g. "The Future of Potions?" event).
/// </summary>
[HarmonyPatch(typeof(EventSynchronizer), nameof(EventSynchronizer.ChooseLocalOption))]
public static class EventSelectionPatch {
    [HarmonyPrefix]
    public static void Prefix(EventSynchronizer __instance, int index) {
        PendingIndex = null;
        try {
            var options = ReplayState.LocalEvent(__instance)?.CurrentOptions;
            if (options != null && index >= 0 && index < options.Count)
                PendingIndex = index;
        }
        catch (Exception ex) {
            KitLog.Warn("Replay", $"Event recording skipped: {ex.Message}");
        }
    }

    /// <summary>
    /// The 0-based index of the option being chosen, captured by the Prefix
    /// and consumed by EventOptionChosenLogPatch.
    /// </summary>
    internal static int? PendingIndex;
}
