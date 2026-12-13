using Mono.Cecil;

namespace KitLib.SmokeMod.Tests;

public sealed class GameplayContractTests {
    [Theory]
    [InlineData("v0.115.0", "0.115.0", true)]
    [InlineData("0.111.1", "0.111.1", true)]
    [InlineData("v0.115.0", "0.111.1", false)]
    [InlineData("v0.116.0", "0.115.0", false)]
    [InlineData("0.115.0-rc.1", "0.115.0", false)]
    [InlineData(null, "0.115.0", false)]
    [InlineData("v0.115.0", null, false)]
    public void Only_matching_variant_can_enable_gameplay_hooks(string? host, string? target, bool expected) =>
        Assert.Equal(expected, RuntimePatchPolicy.Matches(host, target));

    [Fact]
    public void Compiled_target_matches_game_and_native_transitions() {
        using var core = ModuleDefinition.ReadModule(SmokeModPaths.KitLibDll);
        var target = Assert.Single(core.Assembly.CustomAttributes, a =>
            a.AttributeType.Name == "AssemblyMetadataAttribute"
            && (string)a.ConstructorArguments[0].Value == "KitLib.Sts2Target");
        Assert.Equal(SmokeModPaths.CompatTarget,
            (string)target.ConstructorArguments[1].Value);

        using var game = ModuleDefinition.ReadModule(Path.Combine(SmokeModPaths.Sts2DataDir, "sts2.dll"));
        var beta = Environment.GetEnvironmentVariable("STS2_PROFILE") != "stable";
        var events = game.GetType("MegaCrit.Sts2.Core.Multiplayer.Game.EventSynchronizer");
        var runs = game.GetType("MegaCrit.Sts2.Core.Runs.RunManager");
        var collection = Assert.Single(events.Properties, p => p.Name == "Events").PropertyType;
        Assert.Equal(beta ? "IEnumerable`1" : "IReadOnlyList`1", collection.Name);
        Assert.Equal("Int32", Assert.Single(Assert.Single(events.Methods,
            m => m.Name == "ChooseLocalOption").Parameters).ParameterType.Name);
        MethodDefinition Run(string name) => Assert.Single(runs.Methods, m => m.Name == name);
        Assert.Equal("Task", Run("SetUpSavedSingleplayer").ReturnType.Name);
        Assert.Equal("Task", Run("LoadIntoLatestMapCoord").ReturnType.Name);
        Assert.Equal(beta ? "Void" : "Task", Run("ProceedFromTerminalRewardsScreen").ReturnType.Name);
        Assert.Equal(new[] { "RunState", "CombatReplay", "UInt64" },
            Run("SetUpReplay").Parameters.Select(p => p.ParameterType.Name));
    }
}
