using HarmonyLib;
using KitLib.Progress;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace KitLib.Patches;

[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.InitProfileId))]
internal static class ModChangeGuardInitProfilePatch {
    static void Postfix() => ModChangeGuard.TryRun(ModChangeTriggerReason.Startup);
}

[HarmonyPatch(typeof(ProgressSaveManager), nameof(ProgressSaveManager.SaveProgress))]
internal static class ModChangeGuardSaveProgressPatch {
    static void Prefix() {
        if (!KitLibState.InDevRun)
            ModChangeGuard.TryRun(ModChangeTriggerReason.SafetyNet);
    }
}
