namespace KitLib;

internal static class RuntimePatchPolicy {
    // The loader may resolve a nearby bundle. Only the variant compiled for
    // this release can opt in to gameplay hooks. Keep suffixes significant.
    internal static bool Matches(string? release, string? target) {
        if (string.IsNullOrWhiteSpace(release) || !Version.TryParse(target, out _))
            return false;
        var label = release.Trim();
        if (label.StartsWith('v') || label.StartsWith('V'))
            label = label[1..];
        return string.Equals(label, target, StringComparison.Ordinal);
    }
}
