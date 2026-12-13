using System.Text.Json.Nodes;
using KitLib.Commands;

namespace KitLib.Mcp.Tools;

// Explicit capability list. Never invoke console input or bind arbitrary methods.
internal sealed class DevCommandTool(McpToolRegistry registry) : IMcpResultTool {
    public string Name => CommandCatalog.Name;
    public string Description => CommandCatalog.Instructions;
    public string InputSchemaJson => """
        {"type":"object","properties":{
          "command":{"type":"string","description":"e.g. /state, /cards, /add card, /add card BASH --draw, /help /turn"},
          "params":{"type":"object","description":"Use /help <command> for parameter names."},
          "confirm":{"type":"boolean","default":false}
        },"required":["command"],"additionalProperties":false}
        """;

    public async Task<JsonObject> ExecuteResultAsync(JsonObject args) {
        if (args["command"] is JsonValue command && command.TryGetValue<string>(out var text)
            && text.Trim().Equals("/screenshot", StringComparison.OrdinalIgnoreCase)
            && Validate(args) == null && args["params"]?["save"]?.GetValue<bool>() != true)
            return await registry.CallAsync("dev_screenshot", args["params"]?.AsObject());
        var result = await ExecuteAsync(args);
        if (result is JsonObject data && data["ok"]?.ToString() == "false" && data["error"] != null)
            return McpToolRegistry.ErrorResult(data["error"]!.ToString());
        return McpToolRegistry.SuccessResult(result);
    }

    private string? Validate(JsonObject args) {
        if (CommandCatalog.Validate(args, registry.Schema(Name)) is { } error) return error;
        var text = args["command"]!.GetValue<string>().Trim();
        if (text.Length == 0) return "Missing command.";
        if (args["params"] is not JsonObject parameters) parameters = new JsonObject();
        if (CommandCatalog.Routes.TryGetValue(text, out var route))
            return CommandCatalog.Validate(parameters, registry.Schema(route.Tool));
        if (text.StartsWith("/help", StringComparison.OrdinalIgnoreCase) && parameters.Count > 0)
            return "Use /help <command> without params.";
        return null;
    }

    public async Task<JsonNode> ExecuteAsync(JsonObject args) {
        if (Validate(args) is { } error) return DevCardMcpHelper.Fail(error);
        var text = args["command"]!.GetValue<string>().Trim();
        var parameters = args["params"]?.AsObject() ?? new JsonObject();
        bool confirmed = args["confirm"]?.GetValue<bool>() ?? false;
        if (text.Equals("/help", StringComparison.OrdinalIgnoreCase)) {
            var commands = new JsonArray("/add card");
            foreach (var key in CommandCatalog.Routes.Keys) commands.Add(key);
            return new JsonObject {
                ["ok"] = true,
                ["commands"] = commands,
                ["usage"] = CardCommand.Usage,
                ["instructions"] = CommandCatalog.Instructions
            };
        }
        if (text.StartsWith("/help ", StringComparison.OrdinalIgnoreCase)) {
            var target = "/" + text[6..].Trim().TrimStart('/');
            if (target.Equals("/add card", StringComparison.OrdinalIgnoreCase))
                return new JsonObject { ["command"] = target, ["confirm"] = true, ["params"] = JsonNode.Parse(CommandCatalog.CardSchema) };
            if (!CommandCatalog.Routes.TryGetValue(target, out var found)) return DevCardMcpHelper.Fail("Unknown command. Try /help.");
            return new JsonObject { ["command"] = target, ["confirm"] = found.Confirm, ["params"] = registry.Schema(found.Tool) };
        }
        if (CommandCatalog.Routes.TryGetValue(text, out var route)) {
            if (route.Tool == "dev_screenshot" && parameters["save"]?.GetValue<bool>() == true)
                return DevCardMcpHelper.Fail("Use /screenshot without save for an inline image.");
            if (route.Confirm && !confirmed)
                return new JsonObject {
                    ["ok"] = true,
                    ["applied"] = false,
                    ["requires_confirm"] = true,
                    ["command"] = text,
                    ["params"] = parameters.DeepClone()
                };
            return await registry.ExecuteToolAsync(route.Tool, parameters);
        }
        var cmd = CommandCatalog.Card(text, parameters);
        if (cmd == null) return DevCardMcpHelper.Fail("Try /help or " + CardCommand.Usage);
        var hits = CardCommand.Match(CardCommandHandler.Catalog(), cmd.Query).Take(10).ToArray();
        if (hits.Length == 0) return DevCardMcpHelper.Fail("No matching cards.");
        var id = hits[0].Id;
        var exact = cmd.Query.Equals(id, StringComparison.OrdinalIgnoreCase)
            || cmd.Query.Equals("CARD." + id, StringComparison.OrdinalIgnoreCase);
        if (!exact || !confirmed)
            return new JsonObject {
                ["ok"] = true,
                ["applied"] = false,
                ["requires_confirm"] = true,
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
