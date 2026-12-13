using KitLib.Replay;

namespace KitLib.DevTools.Tests;

public sealed class ReplayPreflightTests {
    [Fact]
    public void Combat_header_uses_native_length_prefix_and_little_endian_hash() {
        byte[] bytes = [2, 0, 0, 0, 118, 49, 1, 0, 0, 0, 97, 1, 2, 3, 4, 10];
        Assert.Equal(new CombatHeader("v1", "a", 0x04030201), ReplayPreflight.ReadHeader(bytes));
        for (int end = 0; end < bytes.Length; end++)
            Assert.Throws<InvalidDataException>(() => ReplayPreflight.ReadHeader(bytes.AsSpan(0, end)));
        Array.Fill(bytes, (byte)255, 0, 4);
        Assert.Throws<InvalidDataException>(() => ReplayPreflight.ReadHeader(bytes));
    }

    [Theory]
    [InlineData("v0.115.0", "0.115.0", true)]
    [InlineData("v0.114.0", "v0.115.0", false)]
    [InlineData("v0.115.0", null, false)]
    public void Game_builds_must_match(string recorded, string? local, bool expected) =>
        Assert.Equal(expected, ReplayPreflight.SameVersion(recorded, local));

    [Fact]
    public void Missing_legacy_core_defaults_to_one_but_bad_explicit_versions_do_not() {
        var old = ReplayFormat.Parse(["# Seed: A", "# Character: IRONCLAD", "EndTurn"]);
        Assert.Equal(1, old.CoreVersion);
        Assert.Null(old.GameVersion);
        Assert.False(ReplayFormat.IsPlayable(ReplayFormat.Parse(["# ReplayCore: broken"]).CoreVersion));
        Assert.False(ReplayFormat.IsPlayable(ReplayFormat.Parse(["# ReplayCore: 2", "# ReplayCore: 1"]).CoreVersion));
        Assert.False(ReplayFormat.IsPlayable(ReplayFormat.Parse(["# Game: v1", "# Game: v2"]).CoreVersion));
    }

    [Fact]
    public void Metadata_and_checkpoints_round_trip_without_changing_commands() {
        var text = ReplayFormat.Format(1, "IRONCLAD", "A", 2, "ACT.HIVE", "v0.115.0", 10,
            new Dictionary<long, int> { [11] = 1 }, ["EndTurn # note || state", "SkipRewards"]);
        var log = ReplayFormat.Parse(text.Split(Environment.NewLine));
        Assert.Equal("v0.115.0", log.GameVersion);
        Assert.Equal(ModVersion.Current, log.RecordedModVersion);
        Assert.Equal(1, log.CommandCountForSave(11));
        Assert.Equal(["EndTurn # note || state", "SkipRewards"], log.Commands);
    }
}
