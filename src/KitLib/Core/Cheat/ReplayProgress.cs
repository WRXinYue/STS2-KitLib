using System;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Validation;

namespace KitLib;

// Stats and FTUE mutate Progress before SaveProgressFile. Keep the original
// object (including unsaved changes) out of the entire native replay lifetime.
internal static class ReplayProgress {
    static ProgressState? _original;
    static ProgressState? _copy;

    internal static bool Active => _copy != null;

    internal static ProgressState Prepare() {
        // Restart/seek must start from the real profile. ToSerializable alone
        // can retain references to nested mutable statistics.
        var source = _original ?? SaveManager.Instance.Progress;
        var json = JsonSerializationUtility.ToJson(source.ToSerializable());
        var read = JsonSerializationUtility.FromJson<SerializableProgress>(json);
        if (read.Status != ReadSaveStatus.Success || read.SaveData == null)
            throw new InvalidOperationException("Could not copy progress.");
        var context = new DeserializationContext();
        var copy = ProgressState.FromSerializable(read.SaveData, context);
        if (context.HasFatal)
            throw new InvalidOperationException("Invalid progress snapshot.");
        // A blocking tutorial cannot be dismissed while replay input is locked.
        copy.EnableFtues = false;
        return copy;
    }

    internal static void Enter(ProgressState copy) {
        if (Active)
            throw new InvalidOperationException("Replay cleanup is still pending.");
        var manager = SaveManager.Instance;
        _original = manager.Progress;
        _copy = copy;
        manager.Progress = copy;
    }

    internal static void Restore() {
        if (_copy == null)
            return;
        var manager = SaveManager.Instance;
        if (ReferenceEquals(manager.Progress, _copy))
            manager.Progress = _original!;
        _original = _copy = null;
    }
}
