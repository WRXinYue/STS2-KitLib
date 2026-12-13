using System.Collections.Generic;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves;

namespace KitLib.Progress;

internal static class CharacterProgressActivity {
#if STS2_V115_OR_GREATER
    // Keep the same order for comparisons. A win in one mode cannot replace a lost win in another.
    static CharacterModeStats[] Modes(CharacterStats s) => [
        s.StandardStats, s.StandardStatsMultiplayer,
        s.BlitzStats, s.BlitzStatsMultiplayer,
        s.DreadStats, s.DreadStatsMultiplayer,
    ];

    public static int Wins(CharacterStats s) => Modes(s).Sum(m => m.TotalWins);
    public static int Losses(CharacterStats s) => Modes(s).Sum(m => m.TotalLosses);
    public static long Best(CharacterStats s) => Modes(s).Max(m => m.BestWinStreak);
    public static long Current(CharacterStats s) => Modes(s).Max(m => m.CurrentWinStreak);

    public static void MergeCounts(CharacterStats existing, CharacterStats incoming) {
        foreach (var (target, source) in Modes(existing).Zip(Modes(incoming))) {
            target.TotalWins = Math.Max(target.TotalWins, source.TotalWins);
            target.TotalLosses = Math.Max(target.TotalLosses, source.TotalLosses);
            target.BestWinStreak = Math.Max(target.BestWinStreak, source.BestWinStreak);
            target.CurrentWinStreak = Math.Max(target.CurrentWinStreak, source.CurrentWinStreak);
        }
    }

    static bool LostRuns(CharacterStats loaded, CharacterStats backup) =>
        Modes(loaded).Zip(Modes(backup)).Any(pair =>
            pair.First.TotalWins < pair.Second.TotalWins || pair.First.TotalLosses < pair.Second.TotalLosses);
#else
    public static int Wins(CharacterStats s) => s.TotalWins;
    public static int Losses(CharacterStats s) => s.TotalLosses;
    public static long Best(CharacterStats s) => s.BestWinStreak;
    public static long Current(CharacterStats s) => s.CurrentWinStreak;

    public static void MergeCounts(CharacterStats existing, CharacterStats incoming) {
        existing.TotalWins = Math.Max(existing.TotalWins, incoming.TotalWins);
        existing.TotalLosses = Math.Max(existing.TotalLosses, incoming.TotalLosses);
        existing.BestWinStreak = Math.Max(existing.BestWinStreak, incoming.BestWinStreak);
        existing.CurrentWinStreak = Math.Max(existing.CurrentWinStreak, incoming.CurrentWinStreak);
    }

    static bool LostRuns(CharacterStats loaded, CharacterStats backup) =>
        loaded.TotalWins < backup.TotalWins || loaded.TotalLosses < backup.TotalLosses;
#endif

    public static bool HasActivity(CharacterStats stats) =>
        Wins(stats) > 0
        || Losses(stats) > 0
        || stats.Playtime > 0
        || stats.MaxAscension > 0;

    public static bool IsMissingOrDegraded(
        IReadOnlyDictionary<ModelId, CharacterStats> loaded,
        ModelId id,
        CharacterStats backupStat) {
        if (!HasActivity(backupStat))
            return false;

        if (!loaded.TryGetValue(id, out var loadedStat))
            return true;

        if (!HasActivity(loadedStat))
            return true;

        return loadedStat.MaxAscension < backupStat.MaxAscension
               || LostRuns(loadedStat, backupStat)
               || loadedStat.Playtime < backupStat.Playtime;
    }
}
