using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public class FinalStrikesTests
{
    private const int Red = 0, Green = 1, Blue = 2;
    private static readonly int[] Scores = [500, -100, 200]; // Green, Blue, Red

    private static FinalStrikes Of(params int[] topics)
    {
        var strikes = new FinalStrikes();
        strikes.SetTopics(topics, played: null);
        return strikes;
    }

    [Fact]
    public void The_lowest_score_strikes_first_then_in_turn_and_round_again()
    {
        var strikes = Of(0, 1, 2, 3, 4);

        for (var topic = 0; topic < 4; topic++) Assert.True(strikes.Strike(topic, Scores));

        Assert.Equal([Green, Blue, Red, Green], Enumerable.Range(0, 4).Select(t => strikes.StruckBy(t)!.Value));
        Assert.Equal(4, strikes.Last);
    }

    [Fact]
    public void Equal_scores_strike_by_their_index() => Assert.Equal(Red, Of(0, 1, 2).Turn([0, 0, 0]));

    [Fact]
    public void The_last_topic_cannot_be_struck()
    {
        var strikes = Of(0, 1);
        strikes.Strike(0, Scores);

        Assert.False(strikes.CanStrike);
        Assert.Null(strikes.Turn(Scores));
        Assert.False(strikes.Strike(1, Scores));
        Assert.True(strikes.CanOpen);
    }

    [Fact]
    public void A_topic_is_struck_once_and_only_a_topic_of_the_final()
    {
        var strikes = Of(0, 1, 2);
        strikes.Strike(0, Scores);

        Assert.False(strikes.Strike(0, Scores));
        Assert.False(strikes.Strike(9, Scores));
        Assert.Equal(Blue, strikes.Turn(Scores));
    }

    [Fact]
    public void A_correction_after_the_first_strike_changes_no_turn_and_before_it_does()
    {
        var strikes = Of(0, 1, 2, 3);
        Assert.Equal(Green, strikes.Turn(Scores));
        Assert.Equal(Blue, strikes.Turn([500, 5000, 200]));
        strikes.Strike(0, Scores);

        Assert.Equal(Blue, strikes.Turn([-900, 5000, 5000]));
    }

    [Fact]
    public void With_fewer_players_nobody_who_left_has_a_turn()
    {
        var strikes = Of(0, 1, 2, 3);
        strikes.Strike(0, Scores);
        strikes.Strike(1, Scores);

        Assert.InRange(strikes.Turn([100, 200])!.Value, 0, 1);
    }

    [Fact]
    public void Undo_gives_back_the_last_topic_and_its_turn_and_the_first_one_frees_the_order()
    {
        var strikes = Of(0, 1, 2, 3);
        strikes.Strike(2, Scores);
        strikes.Strike(0, Scores);

        Assert.Equal(0, strikes.Undo());
        Assert.Equal(Blue, strikes.Turn([-900, 5000, 5000]));
        Assert.Equal(2, strikes.Undo());
        Assert.Equal(Red, strikes.Turn([-900, 5000, 5000]));
        Assert.Null(strikes.Undo());
        Assert.Equal(4, strikes.Left);
    }

    [Fact]
    public void A_replaced_topic_keeps_the_strikes_of_the_others()
    {
        var strikes = Of(0, 1, 2, 3);
        strikes.Strike(1, Scores);
        strikes.Strike(3, Scores);

        strikes.SetTopics([0, 1, 2], played: null);

        Assert.Equal(Green, strikes.StruckBy(1));
        Assert.False(strikes.IsStruck(3));
        Assert.Equal(2, strikes.Left);
    }

    [Fact]
    public void A_final_played_before_a_crash_is_the_final_at_once()
    {
        var strikes = new FinalStrikes();
        strikes.SetTopics([0, 1, 2], played: 1);

        Assert.Equal(1, strikes.Last);
        Assert.True(strikes.IsStruck(0) && strikes.IsStruck(2) && strikes.StruckBy(0) == null);
        Assert.False(strikes.CanStrike || strikes.CanUndo || strikes.Open());
    }

    [Fact]
    public void Once_opened_nothing_changes_until_a_new_game()
    {
        var strikes = Of(0, 1);
        Assert.False(strikes.Open());
        strikes.Strike(0, Scores);

        Assert.True(strikes.Open());
        Assert.False(strikes.Open());
        Assert.Null(strikes.Undo());

        strikes.Reset();
        strikes.SetTopics([0, 1], played: null);
        Assert.True(strikes.CanStrike);
    }
}
