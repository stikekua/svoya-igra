using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.Shared.Rules;
using static SvoyaIgra.Game.Tests.TestGame;

namespace SvoyaIgra.Game.Tests;

/// <summary>From the strikes to the results.</summary>
public sealed class FinalTests : IDisposable
{
    private readonly TestGame _game = new TestGame().InRound();
    public void Dispose() => _game.Dispose();

    /// <summary>Red 500, Green 0, Blue −100, Yellow 300, and one topic left.</summary>
    private void Strike(TestGame game)
    {
        game.Play(0, 5, Red, right: true);
        game.Play(0, 1, Blue, right: false);
        game.Play(0, 3, Yellow, right: true);
        game.Go(GamePhaseEnum.FinalRound);
        while (game.Vm.Final.TopicsLeft > 1) game.Vm.Final.Strike(game.Vm.Final.Topics.First(t => !t.IsStruck).TopicOrder);
    }

    private void Bet(int player, int? bet) => _game.Vm.Final.Bets[player].Bet = bet;
    private void Step(FinalStage stage) => _game.Vm.Final.GoStepCommand.Execute(stage);

    [Fact]
    public void The_topics_are_struck_from_the_lowest_score_up()
    {
        Strike(_game);

        Assert.Equal(["Player Blue", "Player Green", "Player Yellow", "Player Red"], _game.Vm.Final.Topics.Take(4).Select(t => t.StruckBy));
        Assert.True(_game.Vm.Final.Topics[4].IsLast);
        Assert.Equal(GamePhaseEnum.Question, _game.Vm.NextPhase);
    }

    [Fact]
    public void Opening_the_final_marks_its_cell_and_shows_only_the_topic()
    {
        Strike(_game);
        _game.Vm.Final.Open();

        Assert.Contains(_game.Setup.Calls, c => c.StartsWith("MarkPlayedAsync") && c.Contains("Round = 4") && c.Contains("TopicOrder = 4"));
        Assert.True(_game.Vm.Final.IsTopicOnScreen);
        Assert.Equal(FinalStage.Bets, _game.Vm.Final.Stage);
    }

    [Fact]
    public void Who_has_no_points_does_not_bet_and_the_question_waits_for_the_others()
    {
        Strike(_game);
        _game.Vm.Final.Open();
        Assert.Equal([true, false, false, true], _game.Vm.Final.Bets.Select(b => b.IsPlaying));

        Bet(Red, 500);
        Step(FinalStage.Question);
        Assert.Equal(FinalStage.Bets, _game.Vm.Final.Stage);
        Bet(Yellow, 301);
        Step(FinalStage.Question);
        Assert.Equal(FinalStage.Bets, _game.Vm.Final.Stage);
        Bet(Yellow, 1);
        Step(FinalStage.Question);
        Assert.Equal(FinalStage.Question, _game.Vm.Final.Stage);
    }

    [Fact]
    public void The_bets_are_scored_once_and_the_final_is_closed_once()
    {
        Strike(_game);
        _game.Vm.Final.Open();
        Bet(Red, 500);
        Bet(Yellow, 200);
        Assert.False(_game.Vm.Final.CorrectCommand.CanExecute(_game.Vm.Final.Bets[Red])); // not before the question
        Step(FinalStage.Question);
        Step(FinalStage.Time);
        Assert.True(_game.Vm.QuestionTime.IsRunning);
        Step(FinalStage.Answer);
        Assert.False(_game.Vm.QuestionTime.IsRunning);
        Assert.True(_game.Vm.IsAnswerShown);

        _game.Vm.Final.WrongCommand.Execute(_game.Vm.Final.Bets[Red]);
        _game.Vm.Final.WrongCommand.Execute(_game.Vm.Final.Bets[Red]);
        _game.Vm.Final.CorrectCommand.Execute(_game.Vm.Final.Bets[Yellow]);
        Assert.Equal([0, 0, -100, 500], _game.Scores);

        _game.Vm.NextPhaseCommand.Execute(null);
        Assert.Equal(GamePhaseEnum.Results, _game.Phase);
        _game.Vm.BackPhaseCommand.Execute(null);
        _game.Vm.Final.Open();
        _game.Go(GamePhaseEnum.Results);
        Assert.Single(_game.Events, e => e.Kind == ResultsEventKind.QuestionClosed && e.Round == GameResultsFile.FinalRound);
        Assert.True(_game.Vm.Final.Bets[Red].IsLocked);
    }

    [Fact]
    public void The_settings_of_the_rounds_come_back_after_the_final()
    {
        _game.Vm.AutoCloseQuestionOnPositiveAnswer = true;
        Strike(_game);
        _game.Vm.Final.Open();
        Assert.False(_game.Vm.AutoCloseQuestionOnPositiveAnswer);

        _game.Go(GamePhaseEnum.Results);
        Assert.True(_game.Vm.AutoCloseQuestionOnPositiveAnswer && _game.Vm.AutoNextPlayerOnNegativeAnswer);
    }

    [Fact]
    public void After_a_restart_in_the_final_it_is_the_same_final_and_the_scored_bets_stay_scored()
    {
        Strike(_game);
        _game.Vm.Final.Open();
        Bet(Red, 100);
        Bet(Yellow, 100);
        Step(FinalStage.Question);
        _game.Vm.Final.CorrectCommand.Execute(_game.Vm.Final.Bets[Red]);
        _game.Go(GamePhaseEnum.Results); // closed: its cell is in the file

        using var again = new TestGame(before: _game);
        again.Go(GamePhaseEnum.FinalRound);
        Assert.False(again.Vm.Final.CanStrike);
        again.Vm.Final.Open();

        Assert.Equal(4, again.Vm.CurrentQuestion.TopicOrder);
        Assert.Equal([600, 0, -100, 300], again.Scores);
        Assert.Equal([true, false, false, false], again.Vm.Final.Bets.Select(b => b.IsLocked));
    }

    [Fact]
    public void A_wrong_strike_can_be_taken_back_and_it_is_the_same_players_turn()
    {
        _game.Go(GamePhaseEnum.FinalRound);
        _game.Vm.Final.Strike(2);
        Assert.Equal("Player Green", _game.Vm.Final.StrikeTurn.Name);
        _game.Vm.Final.UndoCommand.Execute(null);

        Assert.Equal("Player Red", _game.Vm.Final.StrikeTurn.Name);
        Assert.DoesNotContain(_game.Vm.Final.Topics, t => t.IsStruck);
    }

    [Fact]
    public void A_correction_decides_who_strikes_first_and_who_may_bet()
    {
        Correct(Red, 500);
        _game.Go(GamePhaseEnum.FinalRound);
        Assert.Equal("Player Green", _game.Vm.Final.StrikeTurn.Name);
        while (_game.Vm.Final.TopicsLeft > 1) _game.Vm.Final.Strike(_game.Vm.Final.Topics.First(t => !t.IsStruck).TopicOrder);
        _game.Vm.Final.Open();
        Assert.False(_game.Vm.Final.Bets[Blue].IsPlaying);

        Correct(Blue, 200);
        Assert.True(_game.Vm.Final.Bets[Blue].IsPlaying);
        Assert.Contains("Player Blue", _game.Vm.Final.Hint);
    }

    [Fact]
    public void Who_loses_everything_still_shows_the_result()
    {
        Strike(_game);
        _game.Vm.Final.Open();
        Bet(Red, 500);
        Bet(Yellow, 1);
        Step(FinalStage.Question);
        _game.Vm.Final.WrongCommand.Execute(_game.Vm.Final.Bets[Red]);
        Correct(Green, 100);

        var row = _game.Vm.Final.Bets[Red];
        Assert.Equal((true, true, 0, "−500 → 0"), (row.IsPlaying, row.IsLocked, row.Score, row.ResultText));
    }

    [Fact]
    public void The_time_of_the_final_is_its_own_and_can_be_started_again()
    {
        _game.Vm.Final.TimerSeconds = 60;
        Strike(_game);
        _game.Vm.Final.Open();
        Bet(Red, 1);
        Bet(Yellow, 1);
        Step(FinalStage.Question);
        Step(FinalStage.Time);
        _game.Wait(50);
        Assert.Equal((10, "The players think."), (_game.Vm.QuestionTime.SecondsLeft, _game.Vm.Final.Hint));
        Step(FinalStage.Time);
        Assert.Equal(60, _game.Vm.QuestionTime.SecondsLeft);

        _game.Wait(60);
        Assert.StartsWith("Time is up", _game.Vm.Final.Hint);
    }

    [Fact]
    public void Back_to_the_rounds_and_again_to_the_final_keeps_the_bets()
    {
        Strike(_game);
        _game.Vm.Final.Open();
        Bet(Red, 123);
        _game.Go(GamePhaseEnum.ThirdRound);
        _game.Go(GamePhaseEnum.FinalRound);
        _game.Vm.NextPhaseCommand.Execute(null);

        Assert.True(_game.Vm.IsFinalQuestionOpen && _game.Vm.Final.IsTopicOnScreen);
        Assert.Equal(123, _game.Vm.Final.Bets[Red].Bet);
    }

    [Fact]
    public void A_topic_replaced_during_the_game_keeps_the_strikes_of_the_others()
    {
        _game.Go(GamePhaseEnum.FinalRound);
        _game.Vm.Final.Strike(0);
        var topics = _game.Vm.Final.Topics.Select(t => t.Question).ToList();
        topics[3] = new Metadata.Question("Another", "Question", "Answer", 0) { Round = 4, TopicOrder = 3, Level = 6 };
        _game.Vm.Final.SetTopics(topics);

        Assert.Equal([0], _game.Vm.Final.Topics.Where(t => t.IsStruck).Select(t => t.TopicOrder));
        Assert.Equal("Another", _game.Vm.Final.Topics[3].Name);
    }

    private void Correct(int player, int amount)
    {
        _game.Vm.SelectCorrectionPlayerCommand.Execute(player);
        _game.Vm.CorrectionAmount = amount;
        _game.Vm.ApplyCorrectionCommand.Execute("+");
    }
}
