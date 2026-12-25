using SvoyaIgra.Game.Enums;
using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.Shared.Rules;
using static SvoyaIgra.Game.Tests.TestGame;

namespace SvoyaIgra.Game.Tests;

/// <summary>A round as the host plays it: presses, + and −, corrections, who chooses next.</summary>
public sealed class RoundTests : IDisposable
{
    private readonly TestGame _game = new TestGame().InRound();
    public void Dispose() => _game.Dispose();

    [Fact]
    public void The_right_answer_gives_the_price_once_and_the_question_stays_open()
    {
        _game.Open(0, 3);
        _game.Hub(1, Green);
        _game.Right();
        _game.Right(); // a second click

        Assert.Equal([0, 300, 0, 0], _game.Scores);
        Assert.True(_game.Vm.IsQuestion);
    }

    [Fact]
    public void With_auto_close_the_right_answer_goes_back_to_the_board()
    {
        _game.Vm.AutoCloseuestionOnPositiveAnswer = true;
        var question = _game.Open(0, 3);
        _game.Hub(1, Green);
        _game.Right();

        Assert.Equal(GamePhaseEnum.FirstRound, _game.Phase);
        Assert.False(question.NotYetAsked);
        Assert.Equal(-1, _game.Vm.SelectedPlayerIndex);
    }

    [Fact]
    public void The_score_is_recorded_before_the_question_is_closed()
    {
        _game.Vm.AutoCloseuestionOnPositiveAnswer = true;
        _game.Open(2, 4);
        _game.Hub(1, Blue);
        _game.Right();

        Assert.Equal([ResultsEventKind.Score, ResultsEventKind.QuestionClosed], _game.Events.Select(e => e.Kind));
        var score = _game.Events.First();
        Assert.Equal((1, Blue, 400, 400, 2, 4), (score.Round, score.Player!.Value, score.Delta, score.ScoreAfter!.Value, score.Question!.TopicOrder!.Value, score.Question.Level!.Value));
    }

    [Fact]
    public void After_a_wrong_answer_the_next_one_in_the_queue_answers()
    {
        _game.Open(0, 2);
        _game.Hub(1, Red, Yellow);
        Assert.Equal("Player Red", _game.Vm.SelectedPlayer.Name);
        _game.Wrong();
        _game.Hub(2, Red, Yellow); // the hub answers Next
        Assert.Equal(Yellow, _game.Vm.SelectedPlayerIndex);
        _game.Right();

        Assert.Equal([-200, 0, 0, 200], _game.Scores);
    }

    [Fact]
    public void After_the_last_wrong_answer_nobody_is_selected()
    {
        _game.Open(0, 2);
        _game.Hub(1, Red);
        _game.Wrong();

        Assert.True(_game.Vm.IsWaitingForAnswer);
        _game.Wrong(); // nobody to take it from
        Assert.Equal([-200, 0, 0, 0], _game.Scores);
    }

    [Fact]
    public void Without_auto_next_the_host_decides_when_the_next_one_answers()
    {
        _game.Vm.AutoNextPLayerOnNegativeAnswer = false;
        _game.Open(0, 2);
        _game.Hub(1, Red, Yellow);
        _game.Wrong();

        Assert.Equal(Red, _game.Vm.SelectedPlayerIndex);
    }

    [Fact]
    public void In_manual_mode_the_buttons_choose_nobody_and_every_answer_deselects()
    {
        _game.Vm.PlayerSelectionMode = PlayerSelectionModeEnum.Manual;
        _game.Open(0, 1);
        _game.Hub(1, Red);
        Assert.Equal(-1, _game.Vm.SelectedPlayerIndex);

        _game.Vm.SelectPlayerCommand.Execute(Blue);
        _game.Wrong();
        Assert.Equal(-1, _game.Vm.SelectedPlayerIndex);
        _game.Vm.SelectPlayerCommand.Execute(Green);
        _game.Right();

        Assert.Equal([0, 100, -100, 0], _game.Scores);
    }

    [Fact]
    public void A_question_nobody_answers_changes_no_score_and_is_recorded_as_closed()
    {
        _game.Open(0, 5);
        _game.Close();

        Assert.Equal([0, 0, 0, 0], _game.Scores);
        var closed = Assert.Single(_game.Events);
        Assert.Equal((ResultsEventKind.QuestionClosed, null), (closed.Kind, closed.Player));
    }

    [Fact]
    public void In_a_game_for_three_the_fourth_button_is_nobody()
    {
        using var game = new TestGame(players: 3).InRound();
        game.Open(0, 1);
        game.Hub(1, Yellow, Blue);

        Assert.Equal(-1, game.Vm.SelectedPlayerIndex);
        Assert.Equal(["Player Blue"], game.Vm.AnswerQueue.Select(e => e.Name));
    }

    [Fact]
    public void A_message_that_is_no_queue_does_not_stop_the_game()
    {
        _game.Open(0, 1);
        var error = Record.Exception(() => _game.Vm.ButtonsMessageText = "SGStatus;3920;1:4012:2");
        _game.Hub(1, Red);

        Assert.True(error == null || _game.Vm.IsQuestion);
        Assert.Equal(Red, _game.Vm.SelectedPlayerIndex);
    }

    [Fact]
    public void Ready_starts_the_time_once_and_the_answer_stops_it()
    {
        _game.Open(0, 1);
        Assert.False(_game.Vm.IsQuestionTimerRunning);
        Assert.True(_game.Vm.IsTimeToRead);

        _game.Vm.SetReadyForAnswersCommand.Execute(null);
        Assert.True(_game.Vm.IsQuestionTimerRunning);
        Assert.False(_game.Vm.IsTimeToRead);

        _game.Vm.ShowAnswerCommand.Execute(null);
        _game.Vm.SetReadyForAnswersCommand.Execute(null);
        Assert.False(_game.Vm.IsQuestionTimerRunning);
    }

    [Fact]
    public void A_correction_is_recorded_without_a_question()
    {
        _game.Vm.SelectCorrectionPlayerCommand.Execute(Yellow);
        _game.Vm.SetCorrectionAmountCommand.Execute(700);
        _game.Vm.ApplyCorrectionCommand.Execute("-");

        Assert.Equal([0, 0, 0, -700], _game.Scores);
        Assert.Null(Assert.Single(_game.Events).Question);
    }

    [Fact]
    public void Who_answered_last_chooses_next_and_a_round_starts_with_the_lowest_score()
    {
        Assert.Equal(4, _game.Vm.Choosers.Count); // all equal: the host decides

        _game.Play(0, 1, Green, right: true);
        _game.Open(0, 2);
        _game.Close();
        Assert.Equal(["Player Green"], Choosers(_game));

        _game.Play(0, 3, Blue, right: false);
        Assert.Equal(["Player Blue"], Choosers(_game));

        _game.Play(0, 4, Green, right: true);
        _game.InRound(2);
        Assert.Equal(["Player Blue"], Choosers(_game)); // the lowest score, not who answered last
    }

    [Fact]
    public void After_a_restart_the_names_the_scores_the_board_and_who_chooses_are_the_same()
    {
        _game.Vm.Players[Red].DraftName = "Anna";
        _game.Vm.UpdateNamesCommand.Execute(null);
        _game.Play(1, 5, Red, right: true);
        _game.Play(1, 4, Yellow, right: false);

        using var again = new TestGame(before: _game).InRound();

        Assert.Equal([500, 0, 0, -400], again.Scores);
        Assert.Equal("Anna", again.Vm.Players[Red].Name);
        Assert.Equal(["Player Yellow"], Choosers(again));
        Assert.Equal([4, 5], again.Vm.CurrentRoundQuestions[1].Questions.Where(q => !q.NotYetAsked).Select(q => q.Level));
    }

    [Theory]
    [InlineData(1, 100)]
    [InlineData(2, 200)]
    [InlineData(3, 300)]
    public void Every_round_has_its_own_board(int round, int price) =>
        Assert.Equal(price, _game.InRound(round).Vm.CurrentRoundQuestions[0].Questions[0].Price);

    private static IEnumerable<string> Choosers(TestGame game) => game.Vm.Choosers.Select(p => p.Name);
}
