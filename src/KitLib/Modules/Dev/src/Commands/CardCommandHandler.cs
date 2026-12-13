using KitLib.Abstractions.Host;
using KitLib.Replay;
using KitLib.RunInventory;
using MegaCrit.Sts2.Core.Models;

namespace KitLib.Commands;

internal static class CardCommandHandler {
    internal static IEnumerable<(string Id, string Title)> Catalog() {
        foreach (var card in ModelDb.AllCards) {
            var id = ((AbstractModel)card).Id.Entry;
            string title;
            try { title = card.Title; }
            catch { title = id; }
            yield return (id, title);
        }
    }

    internal static KitLibAddCardRequest Request(CardCommand command, string id) => new(id,
        Enum.Parse<KitLibCardPile>(command.Target, ignoreCase: true),
        command.Permanent ? KitLibCardDuration.Permanent : KitLibCardDuration.Temporary,
        command.Upgrade ? 1 : 0);

    internal static async Task<KitLibRunItemResult> Execute(KitLibAddCardRequest request, int count = 1) {
        if (count is < 1 or > 10) return KitLibRunItemResult.Fail("Count must be 1–10.");
        if (!RunContext.TryGetRunAndPlayer(out var run, out var player))
            return KitLibRunItemResult.Fail("No active run.");
        var combat = player.PlayerCombatState;
        for (var i = 0; i < count; i++) {
            if (KitLibState.InReplayRun || ReplayInputGuard.BlocksCheats || !Sts2RuntimeProfile.AllowHighRiskModules ||
                !RunContext.TryGetRunAndPlayer(out var current, out var owner) || run != current || owner != player ||
                (request.Pile != KitLibCardPile.Deck && (combat == null || combat != player.PlayerCombatState)))
                return KitLibRunItemResult.Fail($"Stopped at {i}/{count}. Check run, combat and replay state.");
            var result = await RunInventoryBridge.TryAddCard(request);
            if (!result.Ok) return KitLibRunItemResult.Fail($"{i}/{count} added. {result.Error}");
            if (i + 1 == count) return result;
        }
        return KitLibRunItemResult.Fail("No cards added.");
    }
}
