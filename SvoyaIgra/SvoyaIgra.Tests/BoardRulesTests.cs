using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public class BoardRulesTests
{
    [Theory]
    [InlineData(1, 1, 100)]
    [InlineData(1, 5, 500)]
    [InlineData(2, 3, 600)]
    [InlineData(3, 5, 1500)]
    public void The_price_grows_with_the_level_and_the_round(int round, int level, int price) => Assert.Equal(price, BoardRules.Price(round, level));

    [Fact]
    public void A_cell_is_named_by_its_price_and_the_final_has_none()
    {
        Assert.Equal("Round 2 · Films · 600", BoardRules.CellName(2, 3, "Films"));
        Assert.Equal("Final · Films", BoardRules.CellName(4, 6, "Films"));
    }
}
