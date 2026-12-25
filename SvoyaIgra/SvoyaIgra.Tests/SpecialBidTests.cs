using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public class SpecialBidTests
{
    private static SpecialBid Of(SpecialKind kind) => new(kind, Price: 400, RoundPrices: [200, 400, 600, 800, 1000]);

    [Theory]
    [InlineData("1800", 1800)]
    [InlineData("1", 1)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("abc", null)]
    [InlineData("1800 ", null)]
    [InlineData("1 800", null)]
    [InlineData("99999999999", null)]
    public void Only_digits_above_zero_are_an_amount(string? text, int? amount) => Assert.Equal(amount, SpecialBid.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData(5000)]
    public void A_Cat_has_the_lowest_and_the_highest_price_of_the_round_whatever_the_score(int? score) =>
        Assert.Equal([("Min", 200), ("Max", 1000)], Of(SpecialKind.Cat).Options(score));

    [Theory]
    [InlineData(null)]
    [InlineData(400)]
    [InlineData(-100)]
    public void An_Auction_offers_its_price(int? score) => Assert.Equal([("Price", 400)], Of(SpecialKind.Auction).Options(score));

    [Fact]
    public void An_Auction_offers_the_whole_score_once_it_is_above_the_price() =>
        Assert.Equal([("Price", 400), ("All in", 401)], Of(SpecialKind.Auction).Options(401));

    [Fact]
    public void A_Daily_Double_offers_the_whole_score_only_above_the_highest_price()
    {
        Assert.Equal([("Min", 200), ("Max", 1000)], Of(SpecialKind.DailyDouble).Options(1000));
        Assert.Equal([("Min", 200), ("Max", 1000), ("All in", 1500)], Of(SpecialKind.DailyDouble).Options(1500));
    }

    [Theory]
    [InlineData(SpecialKind.Auction, 300, 5000, BidRemark.BelowLowest)]
    [InlineData(SpecialKind.Auction, 400, 100, BidRemark.None)]
    [InlineData(SpecialKind.Auction, 500, 100, BidRemark.MoreThanScore)]
    [InlineData(SpecialKind.Auction, 5000, 5000, BidRemark.None)]
    [InlineData(SpecialKind.DailyDouble, 199, 5000, BidRemark.BelowLowest)]
    [InlineData(SpecialKind.DailyDouble, 1000, -300, BidRemark.None)]
    [InlineData(SpecialKind.DailyDouble, 1001, -300, BidRemark.MoreThanScore)]
    [InlineData(SpecialKind.DailyDouble, 5001, 5000, BidRemark.MoreThanScore)]
    [InlineData(SpecialKind.Cat, 1, 0, BidRemark.None)]
    public void An_unusual_bid_is_pointed_out(SpecialKind kind, int amount, int score, BidRemark remark) => Assert.Equal(remark, Of(kind).Remark(amount, score));
}
