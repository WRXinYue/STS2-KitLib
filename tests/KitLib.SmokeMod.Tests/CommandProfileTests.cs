using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json.Nodes;

namespace KitLib.SmokeMod.Tests;

public sealed class CommandProfileTests {
    [Fact]
    public async Task SingleToolDiscoversTheRealHandlersAndPreviewsWithoutAGame() {
        var coreDir = Path.GetDirectoryName(SmokeModPaths.KitLibDll)!;
        var modules = Path.Combine(Environment.GetEnvironmentVariable("KITLIB_RELEASE_TEST") == "1" ?
            coreDir : SmokeModPaths.BundleDir, "modules");
        var context = new AssemblyLoadContext("command-profile", isCollectible: true);
        context.Resolving += (_, name) => {
            foreach (var dir in new[] { coreDir, SmokeModPaths.Sts2DataDir }) {
                var path = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(path)) return context.LoadFromAssemblyPath(path);
            }
            return null;
        };
        try {
            var dev = context.LoadFromAssemblyPath(Path.GetFullPath(Path.Combine(modules, "KitLib.Dev.dll")));
            var type = dev.GetType("KitLib.Mcp.Tools.McpToolRegistry", true)!;
            var registry = Activator.CreateInstance(type)!;
            dev.GetType("KitLib.Mcp.McpBridge", true)!.GetMethod("RegisterTools", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, [registry]);
            var profile = dev.GetType("KitLib.Mcp.Tools.McpProfile", true)!;
            JsonArray List(string name) => (JsonArray)type.GetMethod("ListToolSchemas")!.Invoke(registry, [Enum.Parse(profile, name)])!;
            Assert.Equal("dev_command", Assert.Single(List("Command"))!["name"]!.ToString());
            Assert.Equal(11, List("Core").Count);
            Assert.Equal(28, List("Full").Count);
            Task<JsonObject> Call(string command, JsonObject? args = null) =>
                (Task<JsonObject>)type.GetMethod("CallAsync")!.Invoke(registry, ["dev_command",
                    new JsonObject { ["command"] = command, ["params"] = args ?? new JsonObject() }])!;
            var commands = (await Call("/help"))["structuredContent"]!["commands"]!.AsArray();
            Assert.Equal(26, commands.Count);
            foreach (var command in commands)
                Assert.NotNull((await Call("/help " + command))["structuredContent"]?["params"]);
            var preview = await Call("/set stat", new JsonObject { ["stat"] = "gold", ["value"] = 10 });
            Assert.True(preview["structuredContent"]!["requires_confirm"]!.GetValue<bool>());
            Assert.True((await Call("/batch"))["isError"]!.GetValue<bool>());
        }
        finally { context.Unload(); }
    }
}
