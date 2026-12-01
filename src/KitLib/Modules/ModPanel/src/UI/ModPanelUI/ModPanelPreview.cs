#if DEBUG
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;
using Color = Godot.Color;

namespace KitLib.UI;

internal sealed class ModPanelPreview(string directoryPath) {
    internal static ModPanelPreview Current { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".kitlib-dev", "modpanel-preview"));
    private static readonly JsonSerializerOptions StyleOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private long _nextCheck;
    private int _styleRevision;
    private FileStamp? _styleStamp;
    private FileStamp? _behaviorStamp;
    private AssemblyLoadContext? _behaviorContext;
    private Func<int, int, int, int>? _nextSidebarIndex;
    private bool _reportedRuntime;

    internal Color? SelectedAccent { get; private set; }
    internal Color? SelectedBackground { get; private set; }

    internal int Poll(bool force = false) {
        var now = Environment.TickCount64;
        if (!force && now < _nextCheck)
            return _styleRevision;

        _nextCheck = now + 300;
        if (ReloadIfChanged("style.json", ref _styleStamp, LoadStyle))
            _styleRevision++;
        ReloadIfChanged("SidebarBehavior.dll", ref _behaviorStamp, LoadBehavior);
        if (!_reportedRuntime && (_styleStamp.HasValue || _behaviorStamp.HasValue)) {
            _reportedRuntime = true;
            MainFile.Logger.Info($"ModPanel preview enabled. CLR metadata updates: {MetadataUpdater.IsSupported}.");
        }
        return _styleRevision;
    }

    internal int ResolveNextSidebarIndex(int current, int delta, int count, int defaultIndex) {
        if (_nextSidebarIndex == null)
            return defaultIndex;

        try {
            var next = _nextSidebarIndex(current, delta, count);
            if (next >= 0 && next < count)
                return next;
            MainFile.Logger.Warn($"ModPanel preview returned sidebar index {next} for {count} rows.");
        }
        catch (Exception ex) {
            MainFile.Logger.Warn($"ModPanel preview sidebar logic failed: {ex.Message}");
        }
        SwapBehavior(null, null);
        return defaultIndex;
    }

    private bool ReloadIfChanged(string fileName, ref FileStamp? previous, Action<string?> load) {
        try {
            var file = new FileInfo(Path.Combine(directoryPath, fileName));
            FileStamp? stamp = file.Exists ? new(file.LastWriteTimeUtc, file.Length) : null;
            if (stamp == previous)
                return false;

            previous = stamp;
            load(stamp.HasValue ? file.FullName : null);
            MainFile.Logger.Info($"ModPanel preview {fileName}: {(stamp.HasValue ? "reloaded" : "reset")}.");
            return true;
        }
        catch (Exception ex) {
            MainFile.Logger.Warn($"ModPanel preview could not reload {fileName}: {ex.Message}");
            return false;
        }
    }

    private void LoadStyle(string? path) {
        var accent = default(Color?);
        var background = default(Color?);
        if (path != null) {
            using var stream = OpenPreviewFile(path);
            var style = JsonSerializer.Deserialize<PreviewStyle>(stream, StyleOptions)
                ?? throw new JsonException("Expected a style object.");
            accent = ParseColor(style.SidebarSelectedAccent);
            background = ParseColor(style.SidebarSelectedBackground);
        }
        SelectedAccent = accent;
        SelectedBackground = background;
    }

    private static Color? ParseColor(string? value) {
        if (value == null)
            return null;
        if (!Color.HtmlIsValid(value))
            throw new JsonException($"Invalid color '{value}'. Expected a hex color such as #37D7E9.");
        return new Color(value);
    }

    private void LoadBehavior(string? path) {
        if (path == null) {
            SwapBehavior(null, null);
            return;
        }

        using var stream = OpenPreviewFile(path);
        var context = new AssemblyLoadContext("ModPanel sidebar preview", isCollectible: true);
        try {
            var assembly = context.LoadFromStream(stream);
            var type = assembly.GetType("KitLib.ModPanelPreview.SidebarBehavior", throwOnError: true)!;
            var method = type.GetMethod("GetNextIndex", BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingMethodException(type.FullName, "GetNextIndex");
            var next = method.CreateDelegate<Func<int, int, int, int>>();
            SwapBehavior(context, next);
        }
        catch {
            context.Unload();
            throw;
        }
    }

    private void SwapBehavior(AssemblyLoadContext? context, Func<int, int, int, int>? next) {
        var old = _behaviorContext;
        _nextSidebarIndex = next;
        _behaviorContext = context;
        old?.Unload();
    }

    private static FileStream OpenPreviewFile(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    private sealed record PreviewStyle(string? SidebarSelectedAccent, string? SidebarSelectedBackground);
    private readonly record struct FileStamp(DateTime Modified, long Length);
}
#endif
