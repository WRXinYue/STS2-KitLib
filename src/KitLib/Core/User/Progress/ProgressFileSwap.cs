namespace KitLib.Progress;

internal enum ProgressRestoreResult {
    Success,
    BlockedRunInProgress,
    MissingProgress,
    IoError,
    LoadFailed,
    RollbackFailed,
}

internal static class ProgressFileSwap {
    // Require a previous file so a failed game reload always has a recovery point.
    // The game can write defaults on read failure, so rollback must restore both disk and memory.
    internal static ProgressRestoreResult Restore(string target, byte[] replacement, Func<bool> reload) {
        var suffix = Guid.NewGuid().ToString("N");
        var temp = target + ".tmp_" + suffix;
        var previous = target + ".pre_restore_" + suffix;
        try {
            File.WriteAllBytes(temp, replacement);
            File.Replace(temp, target, previous);
            var failure = ProgressRestoreResult.LoadFailed;
            try {
                if (reload())
                    return ProgressRestoreResult.Success;
            }
            catch (Exception) {
                failure = ProgressRestoreResult.IoError;
            }

            try {
                var original = File.ReadAllBytes(previous);
                File.WriteAllBytes(temp, original);
                File.Move(temp, target, overwrite: true);
                if (!reload() || !File.ReadAllBytes(target).AsSpan().SequenceEqual(original))
                    return ProgressRestoreResult.RollbackFailed;
                return failure;
            }
            catch (Exception) {
                return ProgressRestoreResult.RollbackFailed;
            }
        }
        finally {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}
