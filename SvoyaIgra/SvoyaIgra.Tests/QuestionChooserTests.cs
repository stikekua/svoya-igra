using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Tests;

public class QuestionChooserTests
{
    private const int Red = 0, Green = 1, Blue = 2;
    private static readonly int[] Scores = [300, -100, 200];

    private static ResultsEvent Answer(int player, int delta, int round = 1) =>
        new() { Kind = ResultsEventKind.Score, Round = round, Player = player, Delta = delta, Question = new ResultsQuestion() };

    private static ResultsEvent Correction(int player) => new() { Kind = ResultsEventKind.Score, Round = 1, Player = player, Delta = 100 };

    private static ResultsEvent Closed(int? player = null) =>
        new() { Kind = ResultsEventKind.QuestionClosed, Round = 1, Player = player, Question = new ResultsQuestion() };

    private static void Chooses(int player, params ResultsEvent[] events)
    {
        var chooser = QuestionChooser.Of(events, 1, Scores);
        Assert.Equal([player], chooser.Players);
        Assert.True(chooser.Answered);
    }

    [Fact]
    public void The_right_answer_chooses_next() => Chooses(Blue, Answer(Red, -100), Answer(Blue, 100), Closed());

    [Fact]
    public void A_wrong_answer_nobody_followed_chooses_next() => Chooses(Red, Answer(Blue, -100), Answer(Red, -100), Closed());

    [Fact]
    public void A_question_nobody_answered_changes_nothing() => Chooses(Blue, Answer(Blue, 100), Closed(), Closed(), Closed());

    [Fact]
    public void A_correction_is_no_answer() => Chooses(Blue, Answer(Blue, 100), Closed(), Correction(Red));

    [Fact]
    public void The_player_of_a_special_question_chooses_next_also_without_a_score() => Chooses(Red, Answer(Blue, 100), Closed(), Closed(Red));

    [Fact]
    public void A_round_starts_with_the_lowest_score_whoever_answered_last_in_the_round_before()
    {
        var chooser = QuestionChooser.Of([Answer(Red, 100), Closed()], 2, Scores);

        Assert.Equal([Green], chooser.Players);
        Assert.False(chooser.Answered);
    }

    [Fact]
    public void Equal_lowest_scores_are_all_named() =>
        Assert.Equal([Red, Blue], QuestionChooser.Of([], 1, [0, 100, 0]).Players);

    [Fact]
    public void A_player_who_is_not_in_the_game_is_passed_over() => Chooses(Blue, Answer(Blue, 100), Answer(3, 100));
}
