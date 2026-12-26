using SvoyaIgra.Shared.Entities;
using System.Globalization;

namespace SvoyaIgra.Shared.Rules;

/// <summary>An unusual amount is only pointed out: the host decides.</summary>
public enum BidRemark { None, BelowLowest, MoreThanScore, AboveHighest }

/// <summary>
/// The amount a special question is played for. A Cat: the lowest or the highest price of the round. An Auction: from its
/// price up to the score. A Daily Double: from the lowest price of the round up to <see cref="DailyDoubleHighest"/>, whatever
/// the score.
/// </summary>
public sealed record SpecialBid(SpecialKind Kind, int Price, IReadOnlyList<int> RoundPrices)
{
    /// <summary>The same in every round.</summary>
    public const int DailyDoubleHighest = 1500;

    /// <summary>What the host typed as an amount: digits only, above 0; null for anything else.</summary>
    public static int? Parse(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0 ? amount : null;

    public int Lowest => Kind == SpecialKind.Auction ? Price : RoundPrices.Min();

    /// <summary>What everybody may play for, whatever the score.</summary>
    public int Highest => Kind switch { SpecialKind.Auction => Price, SpecialKind.DailyDouble => DailyDoubleHighest, _ => RoundPrices.Max() };

    /// <summary>The amounts offered as buttons; in an Auction the whole score too, when it is more than the price.</summary>
    /// <param name="score">Of the player chosen; null when nobody is yet.</param>
    public IReadOnlyList<(string Label, int Amount)> Options(int? score)
    {
        var options = Kind == SpecialKind.Auction
            ? new List<(string, int)> { ("Price", Price) }
            : [("Min", Lowest), ("Max", Highest)];
        if (Kind == SpecialKind.Auction && score > Highest) options.Add(("All in", score.Value));
        return options;
    }

    public BidRemark Remark(int amount, int score) =>
        Kind == SpecialKind.Cat ? BidRemark.None // the host clicks one of its two prices
        : amount < Lowest ? BidRemark.BelowLowest
        : Kind == SpecialKind.DailyDouble ? amount > Highest ? BidRemark.AboveHighest : BidRemark.None
        : amount > Math.Max(score, Highest) ? BidRemark.MoreThanScore
        : BidRemark.None;
}
