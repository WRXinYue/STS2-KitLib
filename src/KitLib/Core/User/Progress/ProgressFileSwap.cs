using System.Text.Json;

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
    // The game constructor supplies a random id and empty stats for missing fields.
    // Validate the actual file before allowing deserialization or replacing anything.
    internal static string? ReadIdentity(byte[] bytes, int latestSchema) {
        try {
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("schema_version", out var schema) || schema.ValueKind != JsonValueKind.Number
                || !schema.TryGetInt32(out int version) || version <= 0 || version > latestSchema
                || !root.TryGetProperty("character_stats", out var stats) || stats.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("unique_id", out var id) || id.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(id.GetString()))
                return null;
            return id.GetString();
        }
        catch (JsonException) {
            return null;
        }
    }

    // Require a previous file so a failed game reload always has a recovery point.
    // The game can write defaults on read failure, so rollback must restore both disk and memory.
    internal static ProgressRestoreResult Restore(string target, byte[] replacement, Func<byte[], bool> reload) {
        var suffix = Guid.NewGuid().ToString("N");
        var temp = target + ".tmp_" + suffix;
        var previous = target + ".pre_restore_" + suffix;
        try {
            File.WriteAllBytes(temp, replacement);
            File.Replace(temp, target, previous);
            var failure = ProgressRestoreResult.LoadFailed;
            try {
                if (reload(replacement))
                    return ProgressRestoreResult.Success;
            }
            catch (Exception) {
                failure = ProgressRestoreResult.IoError;
            }

            try {
                var original = File.ReadAllBytes(previous);
                File.WriteAllBytes(temp, original);
                File.Move(temp, target, overwrite: true);
                if (!reload(original) || !File.ReadAllBytes(target).AsSpan().SequenceEqual(original))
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
