using KitLib.Progress;

namespace KitLib.DevTools.Tests;

public sealed class ProgressFileSwapTests : IDisposable {
    readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("kitlib-restore-");
    string Target => Path.Combine(_directory.FullName, "progress.save");

    [Theory]
    [InlineData("{}")]
    [InlineData("{")]
    [InlineData("""{"schema_version":27}""")]
    [InlineData("""{"schema_version":27,"unique_id":"A"}""")]
    [InlineData("""{"schema_version":27,"character_stats":[]}""")]
    [InlineData("""{"schema_version":27,"unique_id":" ","character_stats":[]}""")]
    [InlineData("""{"schema_version":28,"unique_id":"A","character_stats":[]}""")]
    [InlineData("""{"schema_version":27,"unique_id":"A","character_stats":null}""")]
    public void Invalid_or_future_saves_are_rejected(string json) {
        Assert.Null(ProgressFileSwap.ReadIdentity(System.Text.Encoding.UTF8.GetBytes(json), 27));
    }

    [Fact]
    public void Empty_stats_array_is_valid_for_a_new_profile() {
        Assert.Equal("A", ProgressFileSwap.ReadIdentity("""{"schema_version":27,"unique_id":"A","character_stats":[]}"""u8.ToArray(), 27));
    }

    [Fact]
    public void Restore_keeps_original_beside_verified_replacement() {
        File.WriteAllText(Target, "original");
        Assert.Equal(ProgressRestoreResult.Success,
            ProgressFileSwap.Restore(Target, "candidate"u8.ToArray(), _ => File.ReadAllText(Target) == "candidate"));
        Assert.Equal("original", File.ReadAllText(_directory.GetFiles("*.pre_restore_*").Single().FullName));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Failed_reload_rolls_back_even_if_game_writes_defaults(bool throws) {
        File.WriteAllText(Target, "original");
        int attempts = 0;
        var result = ProgressFileSwap.Restore(Target, "candidate"u8.ToArray(), _ => {
            if (++attempts == 2)
                return File.ReadAllText(Target) == "original";
            File.WriteAllText(Target, "default");
            return throws ? throw new IOException() : false;
        });
        Assert.Equal(throws ? ProgressRestoreResult.IoError : ProgressRestoreResult.LoadFailed, result);
        Assert.Equal(2, attempts);
        Assert.Equal("original", File.ReadAllText(Target));
        Assert.Empty(_directory.GetFiles("*.tmp_*"));
    }

    [Fact]
    public void Missing_target_cannot_be_replaced_or_create_a_new_save() {
        Assert.ThrowsAny<IOException>(() => ProgressFileSwap.Restore(Target, [1], _ => true));
        Assert.Empty(_directory.GetFiles());
    }

    [Fact]
    public void Rollback_failure_is_distinct_and_preserves_recovery_copy() {
        File.WriteAllText(Target, "original");
        var result = ProgressFileSwap.Restore(Target, [1], _ => {
            File.WriteAllText(Target, "bad");
            return false;
        });
        Assert.Equal(ProgressRestoreResult.RollbackFailed, result);
        Assert.Equal("original", File.ReadAllText(_directory.GetFiles("*.pre_restore_*").Single().FullName));
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
