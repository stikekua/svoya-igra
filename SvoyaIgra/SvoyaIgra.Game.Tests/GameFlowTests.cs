using SvoyaIgra.Shared.Rules;
using static SvoyaIgra.Game.Tests.TestGame;

namespace SvoyaIgra.Game.Tests;

/// <summary>The way through the game, and what it asks of its services.</summary>
public sealed class GameFlowTests : IDisposable
{
    private readonly TestGame _game = new();
    public void Dispose() => _game.Dispose();

    [Fact]
    public void The_game_starts_only_with_the_play_screen_open()
    {
        Assert.False(_game.Vm.StartGameCommand.CanExecute(null));
        _game.Vm.OpenPresentScreenCommand.Execute(null);
        Assert.True(_game.Vm.StartGameCommand.CanExecute(null));
        _game.Vm.StartGameCommand.Execute(null);

        Assert.Equal(GamePhaseEnum.GameIntro, _game.Phase);
        Assert.Equal(["MarkStartedAsync"], _game.Setup.Calls);
    }

    [Theory]
    [InlineData(GamePhaseEnum.GameIntro, "Intro Intro.wmv")]
    [InlineData(GamePhaseEnum.FirstRoundIntro, "Intro FirstRound.wmv")]
    [InlineData(GamePhaseEnum.SecondRoundIntro, "Intro SecondRound.wmv")]
    [InlineData(GamePhaseEnum.ThirdRoundIntro, "Intro ThirdRound.wmv")]
    [InlineData(GamePhaseEnum.FinalRoundIntro, "Intro FinalRound.wmv")]
    public void Every_intro_plays_its_video_after_everything_else_stopped(GamePhaseEnum phase, string plays)
    {
        _game.Go(phase);

        Assert.Equal(["Stop", plays], _game.Media.Calls);
    }

    [Fact]
    public void Next_goes_from_the_intro_to_the_strikes()
    {
        _game.Go(GamePhaseEnum.GameIntro);
        for (var i = 0; i < 20; i++) _game.Vm.NextPhaseCommand.Execute(null);

        Assert.Equal(GamePhaseEnum.FinalRound, _game.Phase); // four topics have to be struck first
    }

    [Fact]
    public void An_open_question_keeps_its_round_and_has_no_Next()
    {
        _game.InRound(2).Open(0, 1);

        Assert.Equal((int)GamePhaseEnum.SecondRound, _game.Vm.CheckedPhase);
        Assert.Null(_game.Vm.NextPhase);
        _game.Close();
        Assert.Equal(GamePhaseEnum.SecondRound, _game.Phase);
    }

    [Fact]
    public void An_opened_question_is_marked_played_in_the_session()
    {
        _game.InRound().Open(2, 4);

        Assert.Contains(_game.Setup.Calls, c => c.StartsWith("MarkPlayedAsync") && c.Contains("Round = 1") && c.Contains("TopicOrder = 2") && c.Contains("Level = 4"));
    }

    [Fact]
    public void Players_that_fail_do_not_keep_the_game_in_the_old_phase()
    {
        _game.Media.Failure = new InvalidOperationException("no sound card");
        _game.Go(GamePhaseEnum.FirstRoundIntro);
        _game.InRound().Open(0, 1);
        _game.Media.Failure = null;
        _game.Close();
        _game.Open(0, 2);
        _game.Hub(1, Red);
        _game.Right();

        Assert.Equal(200, _game.Scores[Red]);
        Assert.Contains(_game.Messages.Errors, e => e.EndsWith("no sound card"));
        Assert.Contains(_game.Vm.GameLog, e => e.Text.StartsWith("Error:"));
    }

    [Fact]
    public void A_database_that_fails_is_a_line_in_the_log()
    {
        _game.Setup.Failure = new InvalidOperationException("no server");
        _game.InRound().Play(0, 1, Red, right: true);

        Assert.Equal(100, _game.Scores[Red]);
        Assert.Contains(_game.Vm.GameLog, e => e.Text == "Database (played cell) failed: no server");
    }

    [Fact]
    public void Closing_the_play_screen_unlocks_it_and_releases_the_players()
    {
        _game.Vm.OpenPresentScreenCommand.Execute(null);
        _game.Vm.PlayScreenLocked = true;
        Assert.True(_game.Windows.IsLocked);
        _game.Windows.ClosePlayScreen(); // the ✕ of its window

        Assert.False(_game.Vm.PlayScreenRunning || _game.Vm.PlayScreenLocked);
        Assert.Contains("Release", _game.Media.Calls);
    }

    [Fact]
    public void The_button_test_shows_the_queue_and_scores_nobody()
    {
        _game.InRound();
        _game.Vm.StartButtonTestCommand.Execute(null);
        _game.Hub(1, Yellow, Red);

        Assert.Equal(["Player Yellow", "Player Red"], _game.Vm.AnswerQueue.Select(e => e.Name));
        Assert.Equal(-1, _game.Vm.SelectedPlayerIndex);
        _game.Vm.EndButtonTestCommand.Execute(null);
        _game.Open(0, 1);
        Assert.False(_game.Vm.StartButtonTestCommand.CanExecute(null));
    }

    [Fact]
    public void A_name_is_taken_with_Update_names_and_goes_to_the_session()
    {
        _game.Vm.Players[Blue].DraftName = "  Vera ";
        _game.Vm.Players[Red].DraftName = " ";
        Assert.Equal("Player Blue", _game.Vm.Players[Blue].Name);
        _game.Vm.UpdateNamesCommand.Execute(null);

        Assert.Equal(["Player Red", "Player Green", "Vera", "Player Yellow"], _game.Vm.Players.Select(p => p.Name));
        Assert.Equal(["RenameTeamAsync 2 Vera"], _game.Setup.Calls);
    }

    [Fact]
    public void The_same_game_loaded_again_leaves_the_name_being_typed_another_one_does_not()
    {
        _game.Vm.Players[Red].DraftName = "Ann";
        _game.Vm.Players[Red].Name = "Player Red"; // as Load into game sets it
        Assert.Equal("Ann", _game.Vm.Players[Red].DraftName);

        _game.Vm.BeginResults(Guid.NewGuid());
        Assert.Equal("Player Red", _game.Vm.Players[Red].DraftName);
    }
}
