using Mono.Cecil;

namespace KitLib.SmokeMod.Tests;

public sealed class GameContractTests {
    [Fact]
    public void Critical_harmony_targets_have_expected_signatures() {
        using var game = ModuleDefinition.ReadModule(Path.Combine(SmokeModPaths.Sts2DataDir, "sts2.dll"));
        TypeDefinition Type(string name) => game.GetType("MegaCrit.Sts2.Core." + name);
        MethodDefinition Method(string type, string name) => Assert.Single(Type(type).Methods, m => m.Name == name);

        var beta = Environment.GetEnvironmentVariable("STS2_PROFILE") != "stable";
        var hp = Method("Entities.Creatures.Creature", "LoseHpInternal");
        Assert.Equal(beta ? "HpLossResult" : "DamageResult", hp.ReturnType.Name);
        Assert.Contains(hp.Parameters, p => p.Name == (beta ? "dryRun" : "props"));
        Assert.Equal("EventModel", Method("Multiplayer.Game.EventSynchronizer", "GetLocalEvent").ReturnType.Name);
        Assert.Equal("Task", Method("Saves.SaveManager", "IncrementNumReloads").ReturnType.Name);
        Assert.Contains(Method("Runs.RunManager", "InitializeShared").Parameters,
            p => p.Name == "shouldSave" && p.ParameterType.Name == "Boolean");
        Assert.Equal("Void", Method("Saves.Managers.ProgressSaveManager", "SaveProgress").ReturnType.Name);
        Assert.Equal("Task", Method("Nodes.NGame", "ReturnToMainMenu").ReturnType.Name);
        var progress = Assert.Single(Type("Saves.SaveManager").Properties, p => p.Name == "Progress");
        Assert.Equal("ProgressState", progress.PropertyType.Name);
        Assert.True(progress.GetMethod?.IsPublic);
        Assert.True(progress.SetMethod?.IsPublic);
        Assert.True(Assert.Single(Type("Saves.ProgressState").Properties, p => p.Name == "EnableFtues").SetMethod?.IsPublic);
        Assert.Equal("SerializableProgress", Method("Saves.ProgressState", "ToSerializable").ReturnType.Name);
        Assert.Equal(new[] { "SerializableProgress", "DeserializationContext" },
            Method("Saves.ProgressState", "FromSerializable").Parameters.Select(p => p.ParameterType.Name));
        Assert.Equal("Void", Method("Runs.RunManager", "CleanUp").ReturnType.Name);
        string[] merchants = beta ? ["NStandardMerchantRoom", "NBlitzMerchantRoom"] : ["NMerchantRoom"];
        foreach (var merchant in merchants)
            Assert.False(Method("Nodes.Rooms." + merchant, "OpenInventory").IsAbstract);
    }
}
