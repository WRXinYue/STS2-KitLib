using HarmonyLib;
using KitLib.Progress;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace KitLib.Patches;

[HarmonyPatch(typeof(ProgressSaveManager), nameof(ProgressSaveManager.LoadProgress))]
internal static class ProgressLossLoadProgressPatch {
    static void Postfix() => ModCharacterProgressLossDetector.DetectAfterProgressLoad();
}
