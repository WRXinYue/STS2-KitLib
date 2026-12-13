using System.Text.Json.Nodes;
using KitLib.Commands;
using KitLib.Mcp.Tools;

namespace KitLib.DevTools.Tests;

public class CommandCatalogTests {
    [Fact]
    public void CommandEndpointDoesNotExpandCoreOrAllowDirectTools() {
        Assert.True(CommandCatalog.Exposes(McpProfile.Command, "dev_command"));
        Assert.False(CommandCatalog.Exposes(McpProfile.Command, "get_game_state"));
        Assert.False(CommandCatalog.Exposes(McpProfile.Core, "dev_command"));
        Assert.True(CommandCatalog.Exposes(McpProfile.Full, "dev_command"));
        Assert.DoesNotContain(CommandCatalog.Routes.Values, r => r.Tool is "dev_batch" or "dev_command" or "dev_add_card");
        Assert.True(CommandCatalog.Routes["/save load"].Confirm);
        Assert.True(CommandCatalog.Routes["/set stat"].Confirm);
        Assert.False(CommandCatalog.Routes["/cards"].Confirm);
    }

    [Fact]
    public void StructuredCardMatchesNativeGrammar() {
        var args = JsonNode.Parse("""{"card_id":"BASH","target":"draw","count":2,"upgrade":true}""")!.AsObject();
        Assert.Equal(CardCommand.Parse("/add card BASH --draw --count 2 --upgrade"), CommandCatalog.Card("/add card", args));
        Assert.Null(CommandCatalog.Card("/add card BASH --hand", args));
        args["target"] = "deck";
        Assert.True(CommandCatalog.Card("/add card", args)!.Permanent);
        args["permanent"] = false;
        Assert.Null(CommandCatalog.Card("/add card", args));
    }

    [Theory]
    [InlineData("""{"card_id":"BASH","taret":"deck"}""")]
    [InlineData("""{"card_id":"BASH","target":"invalid"}""")]
    [InlineData("""{"card_id":"BASH","count":12}""")]
    [InlineData("""{"card_id":"BASH","count":"2"}""")]
    [InlineData("""{"card_id":"BASH","upgrade":0}""")]
    [InlineData("""{"card_id":null}""")]
    public void InvalidArgumentsNeverDefaultToHand(string json) =>
        Assert.Null(CommandCatalog.Card("/add card", JsonNode.Parse(json)!.AsObject()));
}
