using System;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using KitLib.Cheat;
using KitLib.Host;
using KitLib.Presets;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace KitLib.Patches;

// Both new runs and restored snapshots pass through this method. SetUpSavedSingleplayer
// otherwise forces saving on, even if the caller intends a temporary replay.
[HarmonyPatch(typeof(RunManager), "InitializeShared")]
internal static class DevRunDisableSavePatch {
    static void Prefix(ref bool shouldSave) {
        if (KitLibState.InDevRun)
            shouldSave = false;
    }

    static void Postfix(RunManager __instance) {
        // Each run gets a new writer. Prevent recording at the source, since
        // CleanUp can write latest.mcr even for a non-saving run.
        if (KitLibState.InReplayRun || KitLibState.InDevRun)
            __instance.CombatReplayWriter.IsEnabled = false;
    }
}

[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.IncrementNumReloads))]
internal static class SlotReloadPatch {
    static bool Prefix(SerializableRun save, ref Task __result) {
        if (!ReferenceEquals(save, SaveSlotManager.LoadingSnapshot) || save == null)
            return true;
        __result = Task.CompletedTask;
        return false;
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
internal static class DevRunCleanupPatch {
    // RunManager clears State in finally, including failed teardown.
    static void Finalizer() {
        ReplayProgress.Restore();
        if (KitLibState.InDevRun)
            KitLibState.OnRunEnded();
    }
}

[HarmonyPatch(typeof(NMainMenu), "OnSubmenuStackChanged")]
internal static class CancelDevRunPatch {
    static void Postfix(NMainMenu __instance) {
        if (!__instance.SubmenuStack.SubmenusOpen && !RunManager.Instance.IsInProgress && KitLibState.InDevRun) {
            KitLibState.InDevRun = false;
            KitLibState.ClearPendingRestart();
        }
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.Launch))]
public static class RunStartPatch {
    [HarmonyPostfix]
    public static void InjectDevContent(RunState __result) {
        if (!KitLibState.InDevRun)
            return;

        MainFile.Logger.Info("KitLib: Injecting dev mode content into run...");

        foreach (var player in __result.Players) {
            InjectForPlayer(player);
        }

        ApplyPendingRestart(__result);
        MainFile.Logger.Info("KitLib: Dev mode content injected successfully.");
    }

    private static void ApplyPendingRestart(RunState runState) {
        // Apply carried-over gold (direct, synchronous)
        if (KitLibState.PendingRestartGold.HasValue) {
            var gold = KitLibState.PendingRestartGold.Value;
            foreach (var player in runState.Players)
                player.Gold = gold;
            KitLog.Info($"Restart: applied gold {gold}.");
        }

        // Apply carried-over cards / relics (async via game command queue)
        if (CheatRestartState.PendingRestartPreset != null) {
            var preset = CheatRestartState.PendingRestartPreset;
            var scope = CheatRestartState.PendingRestartScope;
            KitLog.Info($"Restart: scheduling preset apply (scope: {scope}).");
            TaskHelper.RunSafely(PresetManager.ApplyToRunAsync(preset, scope));
        }

        CheatRestartState.ClearPresetRestart();
        KitLibState.ClearPendingRestart();
    }

    public static void OnRunEnded() {
        KitLibState.OnRunEnded();
    }

    private static void InjectForPlayer(Player player) {
        if (KitLibState.MaxEnergy > 0) {
            player.MaxEnergy = KitLibState.MaxEnergy;
            MainFile.Logger.Info($"KitLib: Set max energy to {KitLibState.MaxEnergy}");
        }
    }
}

// Keep the game's call and completion semantics intact. In particular Continue must
// return the actual load task and must never be invoked a second time by a timer.
[HarmonyPatch(typeof(NCharacterSelectScreen), "OnEmbarkPressed")]
internal static class EmbarkWrapPatch {
    static void Prefix() => EntrySlideGate.Animate();
}

internal static class EntrySlideGate {
    internal static void Animate() {
        try {
            if (KitLibHudOps.IsRailOnScreen?.Invoke() == true)
                KitLibHudOps.SlideRailOutForEntry?.Invoke();
        }
        catch (Exception ex) {
            MainFile.Logger.Warn($"KitLib entry slide: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(NMainMenu), "OnContinueButtonPressedAsync")]
internal static class ContinueEntryWrapPatch {
    static void Prefix() => EntrySlideGate.Animate();
}

/// <summary>
/// Dev and pseudo-coop runs may include mod epochs that fail combat replay serialization on exit.
/// </summary>
[HarmonyPatch(typeof(RunManager), nameof(RunManager.WriteReplay))]
internal static class DevCombatReplaySkipPatch {
    public static bool Prefix(RunManager __instance, bool stopRecording) {
        if (!KitLibState.InDevRun && !KitLibState.InReplayRun && !KitLibState.IsPseudoCoopSession)
            return true;

        if (stopRecording && __instance.CombatReplayWriter.IsRecordingReplay)
            __instance.CombatReplayWriter.StopRecording();

        return false;
    }
}

[HarmonyPatch(typeof(ProgressSaveManager), nameof(ProgressSaveManager.SaveProgress))]
public static class SaveProgressPatch {
    public static bool Prefix() {
        if (KitLibState.InDevRun || KitLibState.InReplayRun) {
            MainFile.Logger.Info("KitLib: Skipping progress save for dev run or replay.");
            return false;
        }
        return true;
    }
}

/// <summary>
/// Intercepts NGame.StartNewSingleplayerRun to inject PendingRestartSeed.
/// NGame.DebugSeedOverride cannot be used here because NCharacterSelectScreen.BeginRun
/// overwrites it from its own settings (and clears it) before the run launches.
/// </summary>
[HarmonyPatch(typeof(NGame), nameof(NGame.StartNewSingleplayerRun))]
public static class SeedInjectPatch {
    public static void Prefix(ref string seed) {
        if (KitLibState.PendingRestartSeed == null) return;

        var canonicalized = SeedHelper.CanonicalizeSeed(KitLibState.PendingRestartSeed);
        KitLog.Info($"SeedInject: overriding seed '{seed}' → '{canonicalized}'.");
        seed = canonicalized;

        // Consumed — clear so a subsequent normal run is not affected.
        KitLibState.PendingRestartSeed = null;
    }
}
