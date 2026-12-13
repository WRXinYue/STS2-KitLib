using System.Reflection;
using System.Runtime.Loader;

namespace KitLib.SmokeMod.Tests;

internal static class SmokeModTestHost {
    static readonly AssemblyLoadContext Alc = new("kitlib-smoke-mod-test", isCollectible: false);

    static SmokeModTestHost() => Alc.Resolving += (_, name) => Resolve(name.Name);

    public static void InvokeModInitializer() {
        var sts2 = Alc.LoadFromAssemblyPath(Path.Combine(SmokeModPaths.Sts2DataDir, "sts2.dll"));
        _ = Alc.LoadFromAssemblyPath(SmokeModPaths.AbstractionsDll);
        var core = Alc.LoadFromAssemblyPath(SmokeModPaths.KitLibDll);

        var smoke = Alc.LoadFromAssemblyPath(SmokeModPaths.ModDll);
        var initializerAttr = sts2.GetType("MegaCrit.Sts2.Core.Modding.ModInitializerAttribute", throwOnError: true)!;

        foreach (var type in smoke.GetTypes()) {
            // Read the initializer name without constructing a game attribute, which
            // runs the game's module initializer and requires the Godot runtime.
            var attr = type.CustomAttributes.SingleOrDefault(a => a.AttributeType == initializerAttr);
            if (attr is null)
                continue;

            var methodName = (string)attr.ConstructorArguments[0].Value!;
            var method = type.GetMethod(
                methodName,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException($"Initializer {methodName} not found on {type.FullName}.");

            method.Invoke(null, null);
            var registry = core.GetType("KitLib.Abstractions.Modding.KitLibModSettingsRegistry", true)!;
            Assert.True((bool)registry.GetMethod("Contains")!.Invoke(null, ["KitLibSmokeMod", "smoke"])!);
            var parser = core.GetType("KitLib.Abstractions.Compat.Sts2SemVersion", true)!;
            var semver = parser.GetMethod("TryParse")!.GetParameters()[1].ParameterType.GetElementType()!;
            Assert.Equal("Semver", semver.Assembly.GetName().Name);
            Assert.True((bool)parser.GetMethod("TryParse")!.Invoke(null, ["v0.115.0", null])!);
            return;
        }

        throw new InvalidOperationException("No ModInitializer found in smoke mod assembly.");
    }

    static Assembly? Resolve(string? simpleName) {
        if (string.IsNullOrWhiteSpace(simpleName))
            return null;

        if (string.Equals(simpleName, "KitLib.Abstractions", StringComparison.OrdinalIgnoreCase)
            && File.Exists(SmokeModPaths.AbstractionsDll))
            return Alc.LoadFromAssemblyPath(SmokeModPaths.AbstractionsDll);

        if (string.Equals(simpleName, "KitLib.Core", StringComparison.OrdinalIgnoreCase)
            && File.Exists(SmokeModPaths.KitLibDll))
            return Alc.LoadFromAssemblyPath(SmokeModPaths.KitLibDll);

        var loader = Path.Combine(SmokeModPaths.RepoRoot, "build", "KitLib", "KitLib.dll");
        if (string.Equals(simpleName, "KitLib", StringComparison.OrdinalIgnoreCase) && File.Exists(loader))
            return Alc.LoadFromAssemblyPath(loader);

        var sibling = Path.Combine(Path.GetDirectoryName(SmokeModPaths.KitLibDll)!, $"{simpleName}.dll");
        if (File.Exists(sibling))
            return Alc.LoadFromAssemblyPath(sibling);

        var sts2Candidate = Path.Combine(SmokeModPaths.Sts2DataDir, $"{simpleName}.dll");
        if (File.Exists(sts2Candidate))
            return Alc.LoadFromAssemblyPath(sts2Candidate);

        var kitLibDir = Path.Combine(SmokeModPaths.RepoRoot, "build", "KitLib", $"{simpleName}.dll");
        if (File.Exists(kitLibDir))
            return Alc.LoadFromAssemblyPath(kitLibDir);

        return null;
    }
}
