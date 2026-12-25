using SvoyaIgra.Shared.Rules;
using static SvoyaIgra.Shared.Rules.GamePhaseEnum;

namespace SvoyaIgra.Tests;

public class GamePhasesTests
{
    private static readonly PhaseState Playing = new(false, false, HasFinalTopics: true, CanOpenFinal: false);

    private static List<GamePhaseEnum> Walk(GamePhaseEnum from, int direction, PhaseState state)
    {
        var phases = new List<GamePhaseEnum> { from };
        while (GamePhases.Step(phases[^1], direction, state) is { } next) phases.Add(next);
        return phases;
    }

    [Fact]
    public void Next_goes_through_the_whole_game_to_the_strikes_and_waits_there() =>
        Assert.Equal([GameIntro, TopicsPreview, FirstRoundIntro, FirstRound, SecondRoundIntro, SecondRound, ThirdRoundIntro, ThirdRound, FinalRoundIntro, FinalRound],
            Walk(GameIntro, +1, Playing));

    [Fact]
    public void Back_goes_the_same_way_to_the_beginning() => Assert.Equal(GamePhases.Order.Reverse(), Walk(Results, -1, Playing));

    [Fact]
    public void Without_final_topics_there_are_no_strikes_either_way()
    {
        var state = Playing with { HasFinalTopics = false };

        Assert.Equal(Results, GamePhases.Step(FinalRoundIntro, +1, state));
        Assert.Equal(FinalRoundIntro, GamePhases.Step(Results, -1, state));
    }

    [Theory]
    [InlineData(+1)]
    [InlineData(-1)]
    public void An_open_round_question_has_to_be_closed_first(int direction) =>
        Assert.Null(GamePhases.Step(Question, direction, Playing with { IsRoundQuestionOpen = true }));

    [Fact]
    public void One_topic_left_opens_the_final_question() =>
        Assert.Equal(Question, GamePhases.Step(FinalRound, +1, Playing with { CanOpenFinal = true }));

    [Fact]
    public void From_the_final_question_to_the_results_or_back_to_the_strikes()
    {
        var state = Playing with { IsFinalQuestionOpen = true, CanOpenFinal = true };

        Assert.Equal(Results, GamePhases.Step(Question, +1, state));
        Assert.Equal(FinalRound, GamePhases.Step(Question, -1, state));
    }

    [Theory]
    [InlineData(+1)]
    [InlineData(-1)]
    public void Before_the_start_there_is_no_way(int direction) => Assert.Null(GamePhases.Step(PreGame, direction, Playing));

    [Fact]
    public void Only_the_boards_and_the_final_have_a_round()
    {
        Assert.Equal([1, 2, 3, 4, 4], new[] { FirstRound, SecondRound, ThirdRound, FinalRoundIntro, FinalRound }.Select(GamePhases.RoundOf));
        Assert.All(new[] { PreGame, GameIntro, TopicsPreview, FirstRoundIntro, SecondRoundIntro, ThirdRoundIntro, Results, Question }, p => Assert.Null(GamePhases.RoundOf(p)));
    }
}
