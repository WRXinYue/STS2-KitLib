using System.Reflection;

namespace KitLib.Replay;

internal static class ModVersion {
    internal static readonly string Current =
        typeof(ModVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";
}
