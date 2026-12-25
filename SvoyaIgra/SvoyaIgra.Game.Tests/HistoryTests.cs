using SvoyaIgra.Shared.Rules;
using static SvoyaIgra.Game.Tests.TestGame;

namespace SvoyaIgra.Game.Tests;

/// <summary>The history of the game in the Results phase.</summary>
public sealed class HistoryTests : IDisposable
{
    private readonly TestGame _game = new TestGame().InRound();
    public void Dispose() => _game.Dispose();

    [Fact]
    public void It_shows_the_game_as_it_was_recorded()
    {
        _game.Play(0, 1, Red, right: true);
        _game.Play(0, 5, Green, right: true);
        _game.Go(GamePhaseEnum.Results);
        _game.Vm.History.ToggleCommand.Execute(null);

        Assert.True(_game.Vm.History.IsShown);
        Assert.False(_game.Vm.History.IsScoreBarsShown);
        Assert.Equal(4, _game.Vm.History.Stats!.Players.Count);
        Assert.Contains("biggest gain: Player Green on Topic 1.0 500", _game.Vm.History.Summary);
        Assert.Equal("Scores", _game.Vm.History.ButtonText);
    }

    [Fact]
    public void Opened_again_it_has_what_came_meanwhile()
    {
        _game.Play(0, 1, Red, right: true);
        _game.Go(GamePhaseEnum.Results);
        _game.Vm.History.ToggleCommand.Execute(null);
        _game.Vm.History.ToggleCommand.Execute(null);
        _game.Vm.SelectCorrectionPlayerCommand.Execute(Blue);
        _game.Vm.CorrectionAmount = 900;
        _game.Vm.ApplyCorrectionCommand.Execute("+");
        _game.Vm.History.ToggleCommand.Execute(null);

        Assert.Equal(900, _game.Vm.History.Stats!.Timeline[^1].Scores[Blue]);
    }

    [Fact]
    public void Leaving_the_results_hides_it()
    {
        _game.Go(GamePhaseEnum.Results);
        _game.Vm.History.ToggleCommand.Execute(null);
        _game.Vm.BackPhaseCommand.Execute(null);
        _game.Go(GamePhaseEnum.Results);

        Assert.False(_game.Vm.History.IsShown);
    }
}
