using System;
using System.Collections.Generic;
using KitLib.Modding;
using KitLib.Settings;
using MegaCrit.Sts2.Core.Saves;

namespace KitLib.Progress;

internal static class ModChangeGuard {
    static int? _completedProfile;

    internal static bool ModSetChangedThisSession { get; private set; }

    internal static string? LastSessionBackupDir { get; private set; }

    public static void TryRun(ModChangeTriggerReason reason) {
        try {
            var profileId = SaveManager.Instance.CurrentProfileId;
            if (_completedProfile == profileId)
                return;
            LastSessionBackupDir = null;
            ModSetChangedThisSession = false;
            var settings = SettingsStore.Current;
            var mods = ModRuntime.Catalog.GetSnapshot();
            var hash = ModSetFingerprintStore.ComputeHash(mods);
            var stored = ModSetFingerprintStore.Load(profileId);

            if (stored != null && string.Equals(stored.Hash, hash, StringComparison.Ordinal)) {
                ModSetChangedThisSession = false;
                _completedProfile = profileId;
                return;
            }

            ModSetChangedThisSession = true;

            var autoBackup = settings.AutoBackupProgressOnModChange;
            var warnResidue = settings.WarnOnRemovedModProgressResidue;

            if (!autoBackup && !warnResidue) {
                ModSetFingerprintStore.Save(mods, hash, profileId);
                _completedProfile = profileId;
                return;
            }

            string? backupDir = null;

            if (autoBackup) {
                backupDir = ProfileProgressBackupService.BackupActiveProfile(
                    profileId, reason, hash, mods);
                if (!string.IsNullOrEmpty(backupDir))
                    LastSessionBackupDir = backupDir;
            }

            if (warnResidue)
                RemovedModProgressScanner.WarnIfResidue(stored, mods, profileId, backupDir);

            ModSetFingerprintStore.Save(mods, hash, profileId);
            _completedProfile = profileId;
        }
        catch (Exception ex) {
            KitLog.Warn("ModChangeGuard", $"Guard run failed ({reason}): {ex.Message}");
        }
    }
}
