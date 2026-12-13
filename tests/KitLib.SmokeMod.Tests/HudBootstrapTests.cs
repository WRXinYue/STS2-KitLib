using System.Reflection;
using System.Runtime.Loader;
using Mono.Cecil;

namespace KitLib.SmokeMod.Tests;

public sealed class HudBootstrapTests {
    static string Modules => Path.Combine(Environment.GetEnvironmentVariable("KITLIB_RELEASE_TEST") == "1"
        ? Path.GetDirectoryName(SmokeModPaths.KitLibDll)!
        : SmokeModPaths.BundleDir, "modules");

    [Fact]
    public void DevDependencyStaysInCoreContextEvenWhenAnotherModHasLoadedIt() {
        var foreign = new AssemblyLoadContext("foreign", isCollectible: true);
        var host = new AssemblyLoadContext("kitlib", isCollectible: true);
        try {
            var dev = Path.GetFullPath(Path.Combine(Modules, "KitLib.Dev.dll"));
            foreign.LoadFromAssemblyPath(dev);
            var core = host.LoadFromAssemblyPath(SmokeModPaths.KitLibDll);
            var loader = core.GetType("KitLib.Host.ModAssemblyLoader", throwOnError: true)!;
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            var load = loader.GetMethod("LoadFromModPath", flags)!;
            var loaded = (Assembly)load.Invoke(null, [dev])!;
            Assert.Same(host, AssemblyLoadContext.GetLoadContext(loaded));
            Assert.Same(loaded, load.Invoke(null, [dev]));
        }
        finally {
            host.Unload();
            foreign.Unload();
        }
    }

    [Fact]
    public void PaletteHooksGodotSignalsWithoutGeneratedVirtualDispatch() {
        using var hud = ModuleDefinition.ReadModule(Path.Combine(Modules, "KitLib.Hud.dll"));
        var palette = hud.GetType("KitLib.UI.CommandPalette");
        var calls = palette.Methods.Where(m => m.HasBody)
            .SelectMany(m => m.Body.Instructions)
            .Select(i => i.Operand).OfType<MethodReference>().Select(m => m.Name).ToHashSet();
        foreach (var signal in new[] { "Ready", "TreeExiting", "GuiInput", "TextSubmitted" })
            Assert.Contains("add_" + signal, calls);
    }
}
