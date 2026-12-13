using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using KitLib.Abstractions.Modding;
using KitLib.Modding;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace KitLib.Progress;

internal enum ModChangeTriggerReason {
    Startup,
    SafetyNet,
}

internal readonly record struct ProfileBackupSummary(
    string DirectoryName,
    string BackupDirectory,
    DateTimeOffset UtcTimestamp,
    bool HasProgressSave);

internal sealed class ProfileBackupMeta {
    public DateTimeOffset UtcTimestamp { get; set; }
    public int ProfileId { get; set; }
    public string TriggerReason { get; set; } = "";
    public string FingerprintHash { get; set; } = "";
    public List<string> CopiedFiles { get; set; } = [];
    public List<ModFingerprintEntry> Mods { get; set; } = [];
}

internal static class ProfileProgressBackupService {
    private const int MaxBackupsPerProfile = 10;

    private static readonly (string FileName, string ScopedPath)[] OptionalFiles = [
        ("prefs.save", "saves/prefs.save"),
        ("current_run.save", "saves/current_run.save"),
    ];

    public static string? BackupActiveProfile(
        int profileId,
        ModChangeTriggerReason reason,
        string fingerprintHash,
        IReadOnlyList<KitLibModInfo> mods) {
        var progressPath = ResolveProfileScopedPath(profileId, "saves/progress.save");
        FileStream progress;
        try {
            progress = File.OpenRead(progressPath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) {
            KitLog.Info("ModChangeGuard", $"No progress.save for profile {profileId}; skipping backup.");
            return null;
        }

        // Only a confirmed missing save may return null. I/O failures must reach
        // ModChangeGuard so the old fingerprint survives and a later save retries.
        using (progress) {
            var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd_HHmmss_fffffff");
            var backupDir = Path.Combine(DataPaths.ProfileBackupsDir, $"{stamp}_profile{profileId}");
            Directory.CreateDirectory(backupDir);

            var copied = new List<string>();
            using (var output = new FileStream(Path.Combine(backupDir, "progress.save"), FileMode.CreateNew, System.IO.FileAccess.Write)) {
                progress.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            copied.Add("progress.save");

            foreach (var (fileName, scopedPath) in OptionalFiles) {
                var source = ResolveProfileScopedPath(profileId, scopedPath);
                CopyIfExists(source, Path.Combine(backupDir, fileName), copied);
            }

            var meta = new ProfileBackupMeta {
                UtcTimestamp = DateTimeOffset.UtcNow,
                ProfileId = profileId,
                TriggerReason = reason.ToString(),
                FingerprintHash = fingerprintHash,
                CopiedFiles = copied,
                Mods = mods.Select(m => new ModFingerprintEntry {
                    Id = m.Id,
                    Version = m.Version,
                    Dependencies = m.Dependencies.Count == 0 ? [] : m.Dependencies.ToList(),
                }).ToList(),
            };

            var metaPath = Path.Combine(backupDir, "backup_meta.json");
            File.WriteAllText(metaPath, JsonSerializer.Serialize(meta, new JsonSerializerOptions {
                WriteIndented = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            }));

            TrimOldBackups(profileId);

            KitLog.Info("ModChangeGuard", $"Backed up profile {profileId} progress to {backupDir} ({reason}).");
            return backupDir;
        }
    }

    public static string ResolveProfileScopedPath(int profileId, string scopedPath) {
        var godotPath = UserDataPathProvider.GetProfileScopedPath(profileId, scopedPath);
        return ProjectSettings.GlobalizePath(godotPath);
    }

    public static IReadOnlyList<ProfileBackupSummary> ListRecentBackups(int profileId, int maxCount = 5) {
        if (maxCount <= 0 || !Directory.Exists(DataPaths.ProfileBackupsDir))
            return Array.Empty<ProfileBackupSummary>();

        var suffix = $"_profile{profileId}";
        var summaries = new List<ProfileBackupSummary>(maxCount);

        foreach (var dir in Directory.GetDirectories(DataPaths.ProfileBackupsDir)) {
            var name = Path.GetFileName(dir);
            if (!name.EndsWith(suffix, StringComparison.Ordinal) || !File.Exists(Path.Combine(dir, "backup_meta.json")))
                continue;

            var stampPart = name.AsSpan(0, name.Length - suffix.Length);
            if (!DateTimeOffset.TryParseExact(
                    stampPart,
                    ["yyyyMMdd_HHmmss", "yyyyMMdd_HHmmss_fffffff"],
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal,
                    out var timestamp)) {
                continue;
            }

            summaries.Add(new ProfileBackupSummary(
                name,
                dir,
                timestamp,
                File.Exists(Path.Combine(dir, "progress.save"))));
        }

        summaries.Sort((a, b) => b.UtcTimestamp.CompareTo(a.UtcTimestamp));
        if (summaries.Count <= maxCount)
            return summaries;

        return summaries.GetRange(0, maxCount);
    }

    public static string GetBackupDirectory(string directoryName) =>
        Path.Combine(DataPaths.ProfileBackupsDir, directoryName);

    public static ProfileBackupMeta? TryLoadMeta(string backupDir) {
        try {
            var metaPath = Path.Combine(backupDir, "backup_meta.json");
            if (!File.Exists(metaPath))
                return null;

            return JsonSerializer.Deserialize<ProfileBackupMeta>(File.ReadAllText(metaPath), new JsonSerializerOptions {
                PropertyNameCaseInsensitive = true,
            });
        }
        catch (Exception ex) {
            KitLog.Warn("ModChangeGuard", $"Failed to read backup meta: {ex.Message}");
            return null;
        }
    }

    public static ProgressRestoreResult TryRestoreProgress(string backupDir, int profileId) {
        if (RunManager.Instance?.IsInProgress == true)
            return ProgressRestoreResult.BlockedRunInProgress;

        try {
            var manager = SaveManager.Instance;
            if (manager.CurrentProfileId != profileId || TryLoadMeta(backupDir)?.ProfileId != profileId)
                return ProgressRestoreResult.LoadFailed;
            var sourcePath = Path.Combine(backupDir, "progress.save");
            if (!File.Exists(sourcePath))
                return ProgressRestoreResult.MissingProgress;

            var bytes = File.ReadAllBytes(sourcePath);
            var latest = manager.GetLatestSchemaVersion<SerializableProgress>();
            var identity = ProgressFileSwap.ReadIdentity(bytes, latest);
            if (identity == null)
                return ProgressRestoreResult.LoadFailed;
            var parsed = SaveManager.FromJson<SerializableProgress>(System.Text.Encoding.UTF8.GetString(bytes));
            if (parsed.Status != ReadSaveStatus.Success || parsed.SaveData is not { } save
                || save.UniqueId != identity || save.CharStats == null)
                return ProgressRestoreResult.LoadFailed;

            var target = ResolveProfileScopedPath(profileId, "saves/progress.save");
            if (!File.Exists(target))
                return ProgressRestoreResult.MissingProgress;

            var result = ProgressFileSwap.Restore(target, bytes, expected => {
                if (manager.CurrentProfileId != profileId)
                    return false;
                var expectedId = ProgressFileSwap.ReadIdentity(expected, latest);
                if (expectedId == null)
                    return false;
                var loaded = manager.InitProgressData();
                return loaded.Status is ReadSaveStatus.Success or ReadSaveStatus.MigrationRequired
                       && loaded.SaveData?.UniqueId == expectedId && manager.Progress.UniqueId == expectedId;
            });
            if (result != ProgressRestoreResult.Success)
                KitLog.Warn("ModChangeGuard", $"Restore failed ({result}). Retained the pre-restore copy beside {target}.");
            return result;
        }
        catch (Exception ex) {
            KitLog.Warn("ModChangeGuard", $"Restore failed: {ex.Message}");
            return ProgressRestoreResult.IoError;
        }
    }

    private static void CopyIfExists(string source, string dest, List<string> copied) {
        if (!File.Exists(source))
            return;

        File.Copy(source, dest, overwrite: true);
        copied.Add(Path.GetFileName(dest));
    }

    private static void TrimOldBackups(int profileId) {
        if (!Directory.Exists(DataPaths.ProfileBackupsDir))
            return;

        var suffix = $"_profile{profileId}";
        var dirs = Directory.GetDirectories(DataPaths.ProfileBackupsDir)
            .Where(d => Path.GetFileName(d).EndsWith(suffix, StringComparison.Ordinal)
                && File.Exists(Path.Combine(d, "backup_meta.json")))
            .OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal)
            .ToList();

        for (var i = MaxBackupsPerProfile; i < dirs.Count; i++) {
            try {
                Directory.Delete(dirs[i], recursive: true);
            }
            catch (Exception ex) {
                KitLog.Warn("ModChangeGuard", $"Failed to trim old backup '{dirs[i]}': {ex.Message}");
            }
        }
    }
}
