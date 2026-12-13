using System.Text.Json.Nodes;
using KitLib.Commands;

namespace KitLib.Mcp.Tools;

internal enum McpProfile { Full, Core, Command }

internal static class CommandCatalog {
    internal const string Name = "dev_command";
    internal const string Instructions = "Call dev_command with command=/help to list commands. /help /cards returns its params schema. Pass a command and params object. Changes preview by default. Only repeat with confirm=true when authorized.";
    internal sealed record Route(string Tool, bool Confirm = false);

    // Explicit allowlist. Batch and self-dispatch are intentionally absent.
    internal static readonly IReadOnlyDictionary<string, Route> Routes =
        new Dictionary<string, Route>(StringComparer.OrdinalIgnoreCase) {
            ["/state"] = new("get_game_state"),
            ["/session"] = new("dev_get_session"),
            ["/cards"] = new("dev_list_cards"),
            ["/intent"] = new("dev_list_enemies"),
            ["/monsters"] = new("dev_list_monsters"),
            ["/map"] = new("get_map_state"),
            ["/selection"] = new("get_selection_state"),
            ["/stats"] = new("get_combat_stats"),
            ["/saves"] = new("dev_list_save_slots"),
            ["/text"] = new("dev_read_text"),
            ["/wait"] = new("dev_wait_phase"),
            ["/screenshot"] = new("dev_screenshot"),
            ["/hover"] = new("dev_hover", true),
            ["/combat"] = new("combat_action", true),
            ["/turn"] = new("dev_combat_turn", true),
            ["/map action"] = new("map_action", true),
            ["/select"] = new("selection_action", true),
            ["/remove card"] = new("dev_remove_card", true),
            ["/add relic"] = new("dev_add_relic", true),
            ["/add monster"] = new("dev_add_monster", true),
            ["/set cheat"] = new("dev_set_cheat", true),
            ["/set stat"] = new("dev_set_stat", true),
            ["/save tag"] = new("dev_tag_save_slot", true),
            ["/save load"] = new("dev_load_save_slot", true),
            ["/test start"] = new("dev_start_test_run", true)
        };

    internal static bool Exposes(McpProfile profile, string name) => profile switch {
        McpProfile.Full => true,
        McpProfile.Core => McpToolCatalog.IsCore(name),
        McpProfile.Command => name == Name,
        _ => false
    };

    internal const string CardSchema = """
        {"type":"object","additionalProperties":false,"required":["card_id"],"properties":{
           "card_id":{"type":"string","description":"Name to search or exact ID to apply"},
           "target":{"type":"string","enum":["hand","draw","discard","exhaust","deck"],"default":"hand"},
           "count":{"type":"integer","minimum":1,"maximum":10,"default":1},
           "upgrade":{"type":"boolean","default":false},
           "permanent":{"type":"boolean","description":"Defaults to true for deck only"}
        }}
        """;

    internal static CardCommand? Card(string text, JsonObject args) {
        if (args.Count == 0) return CardCommand.Parse(text);
        if (!text.Equals("/add card", StringComparison.OrdinalIgnoreCase) ||
            Validate(args, JsonNode.Parse(CardSchema)!.AsObject()) != null) return null;
        var id = args["card_id"]!.GetValue<string>().Trim();
        var pile = args["target"]?.GetValue<string>() ?? "hand";
        var count = args["count"]?.GetValue<int>() ?? 1;
        var permanent = args["permanent"]?.GetValue<bool>() ?? pile == "deck";
        if (id.Length == 0 || count is < 1 or > 10 || (pile == "deck" && !permanent)) return null;
        return new CardCommand(id, pile, count, permanent, args["upgrade"]?.GetValue<bool>() ?? false);
    }

    // Catch misspelled parameters before an underlying tool can default a write target.
    internal static string? Validate(JsonObject args, JsonObject schema) {
        if (schema["required"] is JsonArray required)
            foreach (var key in required)
                if (args[key!.GetValue<string>()] == null) return $"Missing parameter: {key}";
        foreach (var (key, value) in args) {
            if (schema["properties"]?[key] is not JsonObject spec) return $"Unknown parameter: {key}";
            bool valid = spec["type"]?.ToString() switch {
                "string" => value is JsonValue s && s.TryGetValue<string>(out _),
                "integer" => value is JsonValue n && n.TryGetValue<long>(out _) || value is JsonValue i && i.TryGetValue<int>(out _),
                "boolean" => value is JsonValue b && b.TryGetValue<bool>(out _),
                "number" => value?.GetValueKind() == System.Text.Json.JsonValueKind.Number,
                "array" => value is JsonArray,
                "object" => value is JsonObject,
                _ => value != null
            };
            if (!valid || (spec["enum"] is JsonArray allowed && !allowed.Any(v => JsonNode.DeepEquals(v, value))))
                return $"Invalid parameter: {key}";
        }
        return null;
    }
}
