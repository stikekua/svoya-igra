using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public class StockTests
{
    private const int Anna = 1, Boris = 2, Clara = 3, Writer = 50, Tests = 51;
    private static readonly DateTime Long = new(2022, 1, 1), Lately = new(2026, 1, 1);
    private int _id;

    private StockTopic Topic(string name, params int[] levels) => new(++_id, name, false, TopicRounds.Any, levels.Select(l => new StockQuestion(++_id, l, Writer)).ToList());

    private static Stock Of(IReadOnlyList<StockTopic> topics, int[]? players, Hearing[]? hearings = null, int[]? playerAuthors = null, int[]? unwanted = null) =>
        new(topics, hearings ?? [], players, (playerAuthors ?? []).ToHashSet(), (unwanted ?? []).ToHashSet());

    [Fact]
    public void A_topic_is_fresh_while_each_price_has_a_question_none_of_the_players_heard()
    {
        var (one, two) = (Topic("One question a price", 1, 2, 3, 4, 5), Topic("Two for 100", 1, 1, 2, 3, 4, 5));
        Hearing[] hearings = [new(one.Questions[0].Id, Lately, [Anna]), new(two.Questions[0].Id, Lately, [Anna, Clara])];

        var anna = Of([one, two], [Anna, Boris], hearings);
        Assert.Equal((false, true), (anna.IsFresh(one), anna.IsFresh(two)));
        Assert.Equal(two.Questions[1], anna.Pick(two, 1, onlyFresh: true)); // the other one
        Assert.Null(anna.Pick(one, 1, onlyFresh: true));
        Assert.Equal(one.Questions[0], anna.Pick(one, 1)); // rather that than nothing
        Assert.Equal([Anna], Assert.Single(anna.HeardIn(two.Questions[0].Id)).People); // Clara does not play today

        Assert.True(Of([one, two], [Boris], hearings).IsFresh(one));
        Assert.False(Of([one, two], null, hearings).IsFresh(one)); // somebody has heard it
    }

    [Fact]
    public void A_game_without_known_people_counts_only_for_anybody()
    {
        var topic = Topic("T", 1, 2, 3, 4, 5);
        Hearing[] hearings = [new(topic.Questions[2].Id, Lately, [])];

        Assert.True(Of([topic], [Anna], hearings).IsFresh(topic));
        Assert.False(Of([topic], null, hearings).IsFresh(topic));
    }

    [Fact]
    public void An_incomplete_topic_and_one_by_a_player_are_not_for_them()
    {
        var (incomplete, own) = (Topic("Without 500", 1, 2, 3, 4), Topic("T", 1, 2, 3, 4, 5));
        own = own with { Questions = [.. own.Questions, new StockQuestion(999, 5, 77)] };
        var stock = Of([incomplete, own], [Anna], playerAuthors: [77]);

        Assert.False(stock.IsFresh(incomplete) || stock.IsPossible(incomplete));
        Assert.False(stock.IsFresh(own) || stock.IsPossible(own)); // also when another question could be taken
    }

    [Fact]
    public void Questions_of_unwanted_authors_do_not_count()
    {
        var tests = new StockTopic(1, "Тема1", false, TopicRounds.Any, Enumerable.Range(1, 5).Select(l => new StockQuestion(100 + l, l, Tests)).ToList());
        var mixed = tests with { Id = 2, Questions = [.. tests.Questions, .. Enumerable.Range(1, 5).Select(l => new StockQuestion(200 + l, l, Writer))] };
        var stock = Of([tests, mixed], null, unwanted: [Tests]);

        Assert.Equal((false, true), (stock.IsFresh(tests), stock.IsFresh(mixed)));
        Assert.Equal(203, stock.Pick(mixed, 3)!.Id);
        Assert.Equal(103, stock.Pick(tests, 3)!.Id); // by hand it can still be had
    }

    [Fact]
    public void Of_heard_topics_those_come_first_that_fewer_players_heard_longer_ago()
    {
        var (all, one, longAgo, fresh) = (Topic("All", 1, 2, 3, 4, 5), Topic("One lately", 1, 2, 3, 4, 5), Topic("One long ago", 1, 2, 3, 4, 5), Topic("Fresh", 1, 2, 3, 4, 5));
        Hearing[] hearings = [new(all.Questions[0].Id, Long, [Anna]), new(all.Questions[1].Id, Long, [Boris]), new(one.Questions[0].Id, Lately, [Anna]), new(longAgo.Questions[4].Id, Long, [Boris])];
        var stock = Of([all, one, longAgo, fresh], [Anna, Boris], hearings);

        Assert.Equal(["Fresh", "One long ago", "One lately", "All"], stock.Topics.OrderBy(stock.Known).Select(t => t.Name));
    }

    [Fact]
    public void Of_heard_questions_the_least_known_is_picked()
    {
        var topic = Topic("T", 1, 1, 1);
        Hearing[] hearings = [new(topic.Questions[0].Id, Long, [Anna, Boris]), new(topic.Questions[1].Id, Lately, [Anna]), new(topic.Questions[2].Id, Long, [Boris])];

        Assert.Equal(topic.Questions[2], Of([topic], [Anna, Boris], hearings).Pick(topic, 1));
    }

    [Fact]
    public void A_final_topic_needs_its_one_question()
    {
        var final = new StockTopic(1, "F", true, TopicRounds.Any, [new StockQuestion(10, 6, Writer)]);

        Assert.True(Of([final], [Anna]).IsFresh(final));
        Assert.False(Of([final], [Anna], [new Hearing(10, Lately, [Anna])]).IsFresh(final));
    }

    [Fact]
    public void Topics_for_one_round_fill_only_its_rows()
    {
        var first = Enumerable.Range(0, 20).Select(_ => Topic("T", 1, 2, 3, 4, 5) with { Rounds = TopicRounds.First }).ToList();

        Assert.Equal(BoardRules.TopicsPerRound, Stock.RowsFor(first));
        Assert.Equal(18, Stock.RowsFor(first.Concat(Enumerable.Range(0, 30).Select(_ => Topic("T", 1)))));
    }
}
