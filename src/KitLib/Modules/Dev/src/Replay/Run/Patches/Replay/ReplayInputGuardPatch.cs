using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;

namespace KitLib.Replay.Patches.Replay;

[HarmonyPatch]
static class ReplayInputGuardPatch {
    [HarmonyPrefix]
    [HarmonyPatch(typeof(RunManager), "InitializeShared")]
    static void ProtectReplayWrites(ref bool shouldSave) {
        KitLibState.InReplayRun = CombatReplayPlayback.IsActive;
        if (KitLibState.InReplayRun)
            shouldSave = false;
    }

    // The game can return directly, bypassing the replay bar's exit button.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(NGame), nameof(NGame.ReturnToMainMenu))]
    static void ReleaseInputOnMenu() {
        try {
            CombatReplayPlayback.StopForMainMenu();
        }
        catch (Exception ex) {
            KitLog.Warn("Replay", $"Replay cleanup failed: {ex.Message}");
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(NClickableControl), "OnReleaseHandler")]
    static bool SkipPlayerClicks(NClickableControl __instance) {
        if (!ReplayInputGuard.IsLocked || ReplayInputGuard.IsAutomated)
            return true;
        if (__instance is NCombatCardPile)
            return true;
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(NMapPoint), "OnRelease")]
    static bool SkipMapTravel() {
        if (!ReplayInputGuard.IsLocked || ReplayInputGuard.IsAutomated)
            return true;
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(CardModel), nameof(CardModel.TryManualPlay))]
    static bool SkipManualCardPlay(ref bool __result) {
        if (!ReplayInputGuard.IsLocked || CardPlayReplayPatch._dispatching)
            return true;
        __result = false;
        return false;
    }
}
