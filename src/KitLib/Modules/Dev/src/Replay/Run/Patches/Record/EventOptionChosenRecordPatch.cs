using HarmonyLib;
using KitLib.Replay.Utils;
using MegaCrit.Sts2.Core.Events;

namespace KitLib.Replay.Patches;

using KitLib.Replay;
using KitLib.Replay.Commands;
using KitLib.Replay.Patches.Record;

/// <summary>
/// Harmony prefix on EventOption.Chosen that logs to the dev console whenever
/// an event option's action is executed, including its title and text key.
/// </summary>
[HarmonyPatch(typeof(EventOption), nameof(EventOption.Chosen))]
public static class EventOptionChosenRecordPatch {
    [HarmonyPrefix]
    public static void Prefix(EventOption __instance) {
        int? idx = EventSelectionPatch.PendingIndex;
        EventSelectionPatch.PendingIndex = null;
        try {
            string textKey = __instance.TextKey;
            PlayerActionBuffer.RecordVerboseOnly($"[EventOption] Chosen — textKey='{textKey}' index={idx}");
            var cmd = new ChooseEventOptionCommand(idx ?? -1) { Comment = textKey };
            PlayerActionBuffer.RecordMinimalOnly(cmd.ToLogString());
        }
        catch (Exception ex) {
            KitLog.Warn("Replay", $"Event recording skipped: {ex.Message}");
        }
    }
}
