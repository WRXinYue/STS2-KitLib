using Mono.Cecil;

namespace KitLib.SmokeMod.Tests;

public sealed class ReleaseAbiTests {
    [Fact]
    public void Published_game_references_resolve_and_facade_matches_contract() {
        var root = SmokeModPaths.RepoRoot;
        var variant = Path.GetDirectoryName(SmokeModPaths.KitLibDll)!;
        var modules = Path.Combine(Environment.GetEnvironmentVariable("KITLIB_RELEASE_TEST") == "1"
            ? variant
            : SmokeModPaths.BundleDir, "modules");
        var loader = Path.Combine(SmokeModPaths.BundleDir, "KitLib.dll");
        using var resolver = new DefaultAssemblyResolver();
        foreach (var dir in new[] { SmokeModPaths.Sts2DataDir, variant, modules, Path.GetDirectoryName(typeof(object).Assembly.Location)! })
            resolver.AddSearchDirectory(dir);
        var paths = new[] { loader, SmokeModPaths.KitLibDll, SmokeModPaths.AbstractionsDll }
            .Concat(new[] { "KitLib.Dev", "KitLib.Hud", "KitModPanel" }.Select(n => Path.Combine(modules, n + ".dll")));
        int count = 0;
        foreach (var path in paths) {
            using var dll = ModuleDefinition.ReadModule(path, new ReaderParameters { AssemblyResolver = resolver });
            foreach (var reference in dll.GetMemberReferences().Where(m => m.DeclaringType?.Scope?.Name == "sts2")) {
                Assert.True(reference.Resolve() != null, $"{path} missing {reference.FullName}");
                count++;
            }
        }
        Assert.True(count > 0);
        using var facade = ModuleDefinition.ReadModule(SmokeModPaths.AbstractionsDll);
        using var core = ModuleDefinition.ReadModule(SmokeModPaths.KitLibDll);
        var config = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        using var contract = ModuleDefinition.ReadModule(Path.Combine(root, "src", "KitLib", "Abstractions", "bin", config, "net9.0", "KitLib.Abstractions.dll"));
        Assert.Equal(contract.Assembly.Name.FullName, facade.Assembly.Name.FullName);
        var forwards = facade.ExportedTypes.Where(t => t.IsForwarder && t.Scope.Name == "KitLib.Core").Select(t => t.FullName).ToHashSet();
        var published = core.GetTypes().Where(t => t.IsPublic).SelectMany(t => t.Methods.Where(m => m.IsPublic)).Select(m => m.FullName).ToHashSet();
        foreach (var type in contract.GetTypes().Where(t => t.IsPublic)) {
            Assert.Contains(type.FullName, forwards);
            foreach (var method in type.Methods.Where(m => m.IsPublic))
                Assert.Contains(method.FullName, published);
        }
    }
}
