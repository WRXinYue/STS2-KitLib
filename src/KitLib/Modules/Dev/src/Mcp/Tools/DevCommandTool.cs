using System.Text.Json.Nodes;
using KitLib.Commands;

namespace KitLib.Mcp.Tools;

// Explicit capability list. Never invoke console input or bind arbitrary methods.
internal sealed class DevCommandTool : IMcpTool {
    public string Name => "dev_command";
    public string Description => "KitLib commands: /help, /cards, /intent, /add card. Adds preview by default. Supply the exact card ID and confirm=true to apply.";
    public string InputSchemaJson => """
        {"type":"object","properties":{"command":{"type":"string"},"confirm":{"type":"boolean","default":false}},"required":["command"],"additionalProperties":false}
        """;

    public async Task<JsonNode> ExecuteAsync(JsonObject args) {
        if (args["command"] is not JsonValue value || !value.TryGetValue<string>(out var raw))
            return DevCardMcpHelper.Fail("Missing command.");
        var text = raw.Trim();
        switch (text.ToLowerInvariant()) {
            case "/help": return new JsonObject { ["ok"] = true, ["usage"] = "/cards | /intent | " + CardCommand.Usage };
            case "/cards": return await new DevListCardsTool().ExecuteAsync(new JsonObject());
            case "/intent": return await new DevListEnemiesTool().ExecuteAsync(new JsonObject());
        }
        var cmd = CardCommand.Parse(text);
        if (cmd == null) return DevCardMcpHelper.Fail(CardCommand.Usage);
        var hits = CardCommand.Match(CardCommandHandler.Catalog(), cmd.Query).Take(10).ToArray();
        if (hits.Length == 0) return DevCardMcpHelper.Fail("No matching cards.");
        var id = hits[0].Id;
        var exact = cmd.Query.Equals(id, StringComparison.OrdinalIgnoreCase)
            || cmd.Query.Equals("CARD." + id, StringComparison.OrdinalIgnoreCase);
        if (!exact || args["confirm"] is not JsonValue confirm || !confirm.TryGetValue<bool>(out var apply) || !apply)
            return new JsonObject {
                ["ok"] = true,
                ["applied"] = false,
                ["target"] = cmd.Target,
                ["count"] = cmd.Count,
                ["permanent"] = cmd.Permanent,
                ["upgrade"] = cmd.Upgrade,
                ["candidates"] = new JsonArray(hits.Select(h => (JsonNode)new JsonObject {
                    ["card_id"] = h.Id,
                    ["name"] = h.Title
                }).ToArray())
            };
        var result = await CardCommandHandler.Execute(CardCommandHandler.Request(cmd, id), cmd.Count);
        if (!result.Ok) return DevCardMcpHelper.Fail(result.Error ?? "Add failed.");
        return new JsonObject { ["ok"] = true, ["applied"] = true, ["card_id"] = id, ["count"] = cmd.Count };
    }
}
