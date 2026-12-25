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
        while (game.Vm.FinalTopicsLeft > 1) game.Vm.StrikeTopic(game.Vm.FinalTopics.First(t => !t.IsStruck).TopicOrder);
    }

    private void Bet(int player, int? bet) => _game.Vm.FinalBets[player].Bet = bet;
    private void Step(FinalStage stage) => _game.Vm.GoFinalStepCommand.Execute(stage);

    [Fact]
    public void The_topics_are_struck_from_the_lowest_score_up()
    {
        Strike(_game);

        Assert.Equal(["Player Blue", "Player Green", "Player Yellow", "Player Red"], _game.Vm.FinalTopics.Take(4).Select(t => t.StruckBy));
        Assert.True(_game.Vm.FinalTopics[4].IsLast);
        Assert.Equal(GamePhaseEnum.Question, _game.Vm.NextPhase);
    }

    [Fact]
    public void Opening_the_final_marks_its_cell_and_shows_only_the_topic()
    {
        Strike(_game);
        _game.Vm.OpenFinalQuestion();

        Assert.Contains(_game.Setup.Calls, c => c.StartsWith("MarkPlayedAsync") && c.Contains("Round = 4") && c.Contains("TopicOrder = 4"));
        Assert.True(_game.Vm.IsFinalPanelShown);
        Assert.Equal(FinalStage.Bets, _game.Vm.FinalStage);
    }

    [Fact]
    public void Who_has_no_points_does_not_bet_and_the_question_waits_for_the_others()
    {
        Strike(_game);
        _game.Vm.OpenFinalQuestion();
        Assert.Equal([true, false, false, true], _game.Vm.FinalBets.Select(b => b.IsPlaying));

        Bet(Red, 500);
        Step(FinalStage.Question);
        Assert.Equal(FinalStage.Bets, _game.Vm.FinalStage);
        Bet(Yellow, 301);
        Step(FinalStage.Question);
        Assert.Equal(FinalStage.Bets, _game.Vm.FinalStage);
        Bet(Yellow, 1);
        Step(FinalStage.Question);
        Assert.Equal(FinalStage.Question, _game.Vm.FinalStage);
    }

    [Fact]
    public void The_bets_are_scored_once_and_the_final_is_closed_once()
    {
        Strike(_game);
        _game.Vm.OpenFinalQuestion();
        Bet(Red, 500);
        Bet(Yellow, 200);
        Assert.False(_game.Vm.FinalBetCorrectCommand.CanExecute(_game.Vm.FinalBets[Red])); // not before the question
        Step(FinalStage.Question);
        Step(FinalStage.Time);
        Assert.True(_game.Vm.IsQuestionTimerRunning);
        Step(FinalStage.Answer);
        Assert.False(_game.Vm.IsQuestionTimerRunning);
        Assert.True(_game.Vm.IsAnswerShown);

        _game.Vm.FinalBetWrongCommand.Execute(_game.Vm.FinalBets[Red]);
        _game.Vm.FinalBetWrongCommand.Execute(_game.Vm.FinalBets[Red]);
        _game.Vm.FinalBetCorrectCommand.Execute(_game.Vm.FinalBets[Yellow]);
        Assert.Equal([0, 0, -100, 500], _game.Scores);

        _game.Vm.NextPhaseCommand.Execute(null);
        Assert.Equal(GamePhaseEnum.Results, _game.Phase);
        _game.Vm.BackPhaseCommand.Execute(null);
        _game.Vm.OpenFinalQuestion();
        _game.Go(GamePhaseEnum.Results);
        Assert.Single(_game.Events, e => e.Kind == ResultsEventKind.QuestionClosed && e.Round == GameResultsFile.FinalRound);
        Assert.True(_game.Vm.FinalBets[Red].IsLocked);
    }

    [Fact]
    public void The_settings_of_the_rounds_come_back_after_the_final()
    {
        _game.Vm.AutoCloseuestionOnPositiveAnswer = true;
        Strike(_game);
        _game.Vm.OpenFinalQuestion();
        Assert.False(_game.Vm.AutoCloseuestionOnPositiveAnswer);

        _game.Go(GamePhaseEnum.Results);
        Assert.True(_game.Vm.AutoCloseuestionOnPositiveAnswer && _game.Vm.AutoNextPLayerOnNegativeAnswer);
    }

    [Fact]
    public void After_a_restart_in_the_final_it_is_the_same_final_and_the_scored_bets_stay_scored()
    {
        Strike(_game);
        _game.Vm.OpenFinalQuestion();
        Bet(Red, 100);
        Bet(Yellow, 100);
        Step(FinalStage.Question);
        _game.Vm.FinalBetCorrectCommand.Execute(_game.Vm.FinalBets[Red]);
        _game.Go(GamePhaseEnum.Results); // closed: its cell is in the file

        using var again = new TestGame(before: _game);
        again.Go(GamePhaseEnum.FinalRound);
        Assert.False(again.Vm.CanStrike);
        again.Vm.OpenFinalQuestion();

        Assert.Equal(4, again.Vm.CurrentQuestion.TopicOrder);
        Assert.Equal([600, 0, -100, 300], again.Scores);
        Assert.Equal([true, false, false, false], again.Vm.FinalBets.Select(b => b.IsLocked));
    }
}
