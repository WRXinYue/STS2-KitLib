namespace KitLib.Commands;

// Shared grammar. No Godot nodes, console eval, or UI dependencies.
internal sealed record CardCommand(string Query, string Target, int Count, bool Permanent, bool Upgrade) {
    internal const string Usage = "/add card <name|ID> [--hand|--draw|--discard|--exhaust|--deck] [--count 1..10] [--upgrade] [--temporary|--permanent]";
    internal static readonly (string Flag, string Alias)[] Options = [
        ("--hand", "--手牌"), ("--draw", "--抽牌堆"), ("--discard", "--弃牌堆"),
        ("--exhaust", "--消耗堆"), ("--deck", "--牌组"), ("--count", "--数量"),
        ("--upgrade", "--升级"), ("--temporary", "--临时"), ("--permanent", "--永久")
    ];

    internal static readonly string[] Piles = ["hand", "draw", "discard", "exhaust", "deck"];

    // Deck is intrinsically persistent. Never carry its implicit permanence back into combat.
    internal CardCommand SwitchPile(string pile) => this with {
        Target = pile,
        Permanent = pile == "deck" || (Target != "deck" && Permanent)
    };

    internal string Format() => $"/add card {Query} --{Target}"
        + (Permanent && Target != "deck" ? " --permanent" : "")
        + (Count > 1 ? $" --count {Count}" : "")
        + (Upgrade ? " --upgrade" : "");

    internal CardCommand? WithFlag(string flag) => flag switch {
        "--count" => this with { Count = Count == 1 ? 2 : Count },
        "--upgrade" => this with { Upgrade = true },
        "--temporary" when Target != "deck" => this with { Permanent = false },
        "--permanent" => this with { Permanent = true },
        _ when flag.StartsWith("--") && Piles.Contains(flag[2..]) => SwitchPile(flag[2..]),
        _ => null
    };

    internal static CardCommand? Parse(string input) {
        var parts = input.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || !parts[0].Equals("/add", StringComparison.OrdinalIgnoreCase)
            || !parts[1].Equals("card", StringComparison.OrdinalIgnoreCase)) return null;
        int i = 2;
        while (i < parts.Length && !parts[i].StartsWith('-')) i++;
        var name = string.Join(" ", parts[2..i]).Trim('"').Trim();
        if (name.Length == 0) return null;
        string? target = null;
        int? count = null;
        bool upgrade = false;
        bool? permanent = null;
        for (; i < parts.Length; i++) {
            var key = parts[i].ToLowerInvariant();
            var flag = Options.FirstOrDefault(o => key == o.Flag || key == o.Alias).Flag;
            switch (flag) {
                case "--count":
                    if (count != null || ++i == parts.Length || !int.TryParse(parts[i], out int n) || n is < 1 or > 10)
                        return null;
                    count = n;
                    break;
                case "--upgrade" when !upgrade: upgrade = true; break;
                case "--temporary" when permanent == null: permanent = false; break;
                case "--permanent" when permanent == null: permanent = true; break;
                case "--deck" or "--hand" or "--draw" or "--discard" or "--exhaust" when target == null:
                    target = flag[2..];
                    break;
                default: return null;
            }
        }
        if (target == "deck" && permanent == false) return null;
        return new(name, target ?? "hand", count ?? 1, permanent ?? (target == "deck"), upgrade);
    }

    internal static IEnumerable<(string Id, string Title)> Match(IEnumerable<(string Id, string Title)> cards, string query) {
        var name = query.StartsWith("CARD.", StringComparison.OrdinalIgnoreCase) ? query[5..] : query;
        const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
        return cards.Where(c => c.Id.Contains(name, cmp) || c.Title.Contains(name, cmp))
            .OrderBy(c => c.Id.Equals(name, cmp) ? 0 : c.Title.Equals(name, cmp) ? 1 : 2)
            .ThenBy(c => c.Id, StringComparer.Ordinal);
    }
}
