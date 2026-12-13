using Godot;
using KitLib.Host;
using KitLib.UI;

namespace KitLib.DevPerf;

internal static class KitLibRootServices {
    internal const string RootNodeName = "KitLibRootServices";
    internal const int CanvasLayerId = 32;

    internal static KitLibRootServicesNode? Instance { get; set; }

    internal static void EnsureRootServicesNode() {
        if (Engine.GetMainLoop() is not SceneTree tree)
            return;

        var root = tree.Root;
        if (root == null || !GodotObject.IsInstanceValid(root))
            return;

        var existing = root.GetNodeOrNull<KitLibRootServicesNode>(RootNodeName);
        if (existing != null && GodotObject.IsInstanceValid(existing)) {
            Instance = existing;
            existing.EnsureOverlayAttached();
            KitLibHost.TryRunDevBootstrap();
            return;
        }

        var node = new KitLibRootServicesNode { Name = RootNodeName };
        root.AddChild(node);
        Instance = node;
        node.EnsureOverlayAttached();
        KitLibHost.TryRunDevBootstrap();
    }
}

internal partial class KitLibRootServicesNode : CanvasLayer {
    ulong _lastUsec;

    public KitLibRootServicesNode() {
        TreeEntered += Enter;
        TreeExiting += Leave;
        Layer = KitLibRootServices.CanvasLayerId;
        ProcessMode = ProcessModeEnum.Always;
    }

    void Enter() {
        KitLibRootServices.Instance = this;
        _lastUsec = Time.GetTicksUsec();
        GetTree().ProcessFrame += Sample;
        Callable.From(EnsureOverlayAttached).CallDeferred();
    }

    void Leave() {
        GetTree().ProcessFrame -= Sample;
        if (KitLibRootServices.Instance == this)
            KitLibRootServices.Instance = null;
    }

    internal void EnsureOverlayAttached() {
        DevPerfOverlayUI.Attach(this);
        DevPerfOverlayUI.SyncVisibility();
    }

    void Sample() {
        var now = Time.GetTicksUsec();
        DevPerfFrameTimeSampler.Process((now - _lastUsec) / 1_000_000d);
        _lastUsec = now;
    }
}
