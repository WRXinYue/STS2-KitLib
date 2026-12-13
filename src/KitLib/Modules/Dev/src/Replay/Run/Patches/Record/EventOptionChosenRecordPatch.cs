using HarmonyLib;
using MegaCrit.Sts2.Core.Events;

namespace KitLib.Replay.Patches;

using KitLib.Replay;
using KitLib.Replay.Commands;

/// <summary>Resolve the actual chosen option after the synchronizer has finished waiting for prior choices.</summary>
[HarmonyPatch(typeof(EventOption), nameof(EventOption.Chosen))]
public static class EventOptionChosenRecordPatch {
    [HarmonyPrefix]
    public static void Prefix(EventOption __instance) {
        try {
            var idx = -1;
            if (!__instance.IsProceed) {
                var options = ReplayState.LocalEvent(ReplayState.ActiveEventSynchronizer)?.CurrentOptions;
                if (options == null)
                    return;
                for (int i = 0; i < options.Count; i++) {
                    if (ReferenceEquals(options[i], __instance)) {
                        idx = i;
                        break;
                    }
                }
                if (idx < 0)
                    return;
            }
            string textKey = __instance.TextKey;
            PlayerActionBuffer.RecordVerboseOnly($"[EventOption] Chosen — textKey='{textKey}' index={idx}");
            var cmd = new ChooseEventOptionCommand(idx) { Comment = textKey };
            PlayerActionBuffer.RecordMinimalOnly(cmd.ToLogString());
        }
        catch (Exception ex) {
            KitLog.Warn("Replay", $"Event recording skipped: {ex.Message}");
        }
    }
}
