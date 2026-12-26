using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;
using static SvoyaIgra.Shared.Entities.TopicRounds;

namespace SvoyaIgra.Tests;

public class TopicRoundRulesTests
{
    [Theory]
    [InlineData(Any, 0, "any", new[] { 1, 2, 3 })]
    [InlineData(First, 1, "1", new[] { 1 })]
    [InlineData(Second, 2, "2", new[] { 2 })]
    [InlineData(Third, 3, "3", new[] { 3 })]
    [InlineData(FirstOrSecond, 12, "1, 2", new[] { 1, 2 })]
    [InlineData(SecondOrThird, 23, "2, 3", new[] { 2, 3 })]
    public void The_digits_of_the_number_are_the_rounds(TopicRounds rounds, int number, string text, int[] fits)
    {
        Assert.Equal(number, (int)rounds); // stored: never to change
        Assert.Equal(text, TopicRoundRules.Text(rounds));
        Assert.Equal(fits, new[] { 1, 2, 3 }.Where(r => TopicRoundRules.Fits(rounds, r)));
    }

    [Theory]
    [InlineData(FirstOrSecond, First, 1, 0)] // the first in the list could be in both rounds
    [InlineData(Any, First, 1, 0)]
    [InlineData(First, FirstOrSecond, 0, 1)]
    public void A_topic_for_more_rounds_gives_way(TopicRounds one, TopicRounds other, int first, int second) =>
        Assert.Equal([first, second], TopicRoundRules.Assign([1, 2], [one, other]));

    [Fact]
    public void A_topic_gives_way_also_when_others_have_to_move_with_it() =>
        Assert.DoesNotContain(null, TopicRoundRules.Assign([1, 2, 3], [FirstOrSecond, SecondOrThird, First]));

    [Fact]
    public void A_round_without_topics_stays_empty_and_the_others_are_full()
    {
        var rows = TopicRoundRules.Assign([1, 1, 2, 2, 3, 3], [First, First, FirstOrSecond, Second, First]);

        Assert.All(rows.Take(4), r => Assert.NotNull(r));
        Assert.Equal([null, null], rows.Skip(4));
    }

    [Fact]
    public void Topics_for_any_round_fill_the_board_in_their_order() =>
        Assert.Equal([0, 1, 2], TopicRoundRules.Assign([1, 2, 3], [Any, Any, Any, Any]));

    [Fact]
    public void Every_board_is_as_full_as_it_can_be_and_every_topic_is_in_one_row_for_it()
    {
        var kinds = Enum.GetValues<TopicRounds>();
        var random = new Random(1);
        int[] rows = [1, 1, 2, 2, 3, 3];
        for (var i = 0; i < 300; i++)
        {
            var topics = Enumerable.Range(0, random.Next(0, 9)).Select(_ => kinds[random.Next(kinds.Length)]).ToList();
            var assigned = TopicRoundRules.Assign(rows, topics);

            var used = assigned.OfType<int>().ToList();
            Assert.Equal(used.Count, used.Distinct().Count());
            Assert.All(assigned.Zip(rows), a => Assert.True(a.First is not { } t || TopicRoundRules.Fits(topics[t], a.Second)));
            Assert.Equal(Most(0, topics), used.Count);
        }

        // Every way there is, one row after another.
        int Most(int row, IReadOnlyList<TopicRounds> left)
        {
            if (row == rows.Length) return 0;
            var best = Most(row + 1, left);
            foreach (var kind in left.Distinct().Where(k => TopicRoundRules.Fits(k, rows[row])))
            {
                var rest = left.ToList();
                rest.Remove(kind);
                best = Math.Max(best, 1 + Most(row + 1, rest));
            }
            return best;
        }
    }
}
