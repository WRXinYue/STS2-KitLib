using KitLib.Commands;

namespace KitLib.DevTools.Tests;

public class CardCommandTests {
    [Theory]
    [InlineData("/add card BASH", "BASH", "hand", false)]
    [InlineData("/add card Double Tap --draw", "Double Tap", "draw", false)]
    [InlineData("/add card 痛击 --弃牌堆", "痛击", "discard", false)]
    [InlineData("/add card 痛击 --消耗堆", "痛击", "exhaust", false)]
    [InlineData("/add card BASH --deck", "BASH", "deck", true)]
    [InlineData("/add card BASH --手牌 --永久", "BASH", "hand", true)]
    public void ParsesTargets(string input, string id, string target, bool permanent) =>
        Assert.Equal(new CardCommand(id, target, 1, permanent, false), CardCommand.Parse(input));

    [Fact]
    public void FlagsAreBilingualAndOrderIndependent() {
        var cmd = CardCommand.Parse("/add card 痛击 --升级 --count 2 --抽牌堆");
        Assert.Equal(new CardCommand("痛击", "draw", 2, false, true), cmd);
    }

    [Theory]
    [InlineData("/add card")]
    [InlineData("/add card --draw")]
    [InlineData("/add card BASH --hand --牌组")]
    [InlineData("/add card BASH --hand --手牌")]
    [InlineData("/add card BASH --count 0")]
    [InlineData("/add card BASH --count 11")]
    [InlineData("/add card BASH --count 2 --数量 1")]
    [InlineData("/add card BASH --upgrade --升级")]
    [InlineData("/add card BASH --unknown")]
    [InlineData("/add card BASH --count")]
    [InlineData("/console BASH")]
    public void InvalidInputIsNotExecutable(string input) => Assert.Null(CardCommand.Parse(input));

    [Fact]
    public void RanksIdsBeforeNamesAndKeepsAmbiguousTitles() {
        (string, string)[] cards = [("MOD_BASH", "痛击"), ("BASH", "痛击"), ("OTHER", "Bash")];
        Assert.Equal("BASH", CardCommand.Match(cards, "card.bash").First().Id);
        Assert.Equal(2, CardCommand.Match(cards, "痛击").Count());
    }
}
