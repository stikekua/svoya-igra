using SvoyaIgra.Game.Enums;
using SvoyaIgra.Shared.Rules;
using static SvoyaIgra.Game.Tests.TestGame;

namespace SvoyaIgra.Game.Tests;

/// <summary>The countdowns: topic and price before a question, the time of a question, the time of the final.</summary>
public sealed class TimeTests : IDisposable
{
    private readonly TestGame _game = new TestGame().InRound();
    public void Dispose() => _game.Dispose();

    private int TimesUp => _game.Vm.GameLog.Count(e => e.Text.StartsWith("Time is up"));

    [Fact]
    public void The_host_waits_while_topic_and_price_are_on_the_screen_then_reads()
    {
        _game.Vm.QuestionIntroSeconds = 3;
        _game.Open(0, 1);
        Assert.True(_game.Vm.IntroTime.IsRunning);
        Assert.Equal(3, _game.Vm.IntroTime.SecondsLeft);
        Assert.False(_game.Vm.IsTimeToRead);

        _game.Wait(1.5);
        Assert.Equal(2, _game.Vm.IntroTime.SecondsLeft);
        _game.Wait(1.5);
        Assert.False(_game.Vm.IntroTime.IsRunning);
        Assert.True(_game.Vm.IsTimeToRead);
        Assert.Equal(0, TimesUp); // that is only for the time of the players
    }

    [Fact]
    public void A_special_question_has_no_topic_and_price()
    {
        _game.Vm.QuestionIntroSeconds = 3;
        _game.Open(0, 1, SpecialityTypesEnum.Auction);

        Assert.False(_game.Vm.IntroTime.IsRunning);
    }

    [Fact]
    public void The_answer_does_not_wait_for_topic_and_price()
    {
        _game.Vm.QuestionIntroSeconds = 3;
        _game.Open(0, 1);
        _game.Vm.ShowAnswerCommand.Execute(null);

        Assert.False(_game.Vm.IntroTime.IsRunning);
        Assert.True(_game.Vm.IsAnswerShown);
    }

    [Fact]
    public void The_time_of_a_question_runs_out_once_and_Ready_does_not_bring_it_back()
    {
        _game.Vm.QuestionTimerSeconds = 10;
        _game.Open(0, 1);
        _game.Vm.SetReadyForAnswersCommand.Execute(null);
        _game.Wait(4);
        _game.Vm.SetReadyForAnswersCommand.Execute(null); // the next one may press, the time goes on
        Assert.Equal((0.6, 6), (Math.Round(_game.Vm.QuestionTime.Fraction, 6), _game.Vm.QuestionTime.SecondsLeft));

        _game.Wait(6);
        _game.Wait(1);
        _game.Vm.SetReadyForAnswersCommand.Execute(null);
        Assert.False(_game.Vm.QuestionTime.IsRunning);
        Assert.Equal(1, TimesUp);
        Assert.Equal(0, _game.Vm.QuestionTime.Fraction);
    }

    [Fact]
    public void The_next_question_has_its_time_from_the_beginning()
    {
        _game.Open(0, 1);
        _game.Vm.SetReadyForAnswersCommand.Execute(null);
        _game.Wait(15);
        _game.Close();
        _game.Open(0, 2);
        _game.Vm.SetReadyForAnswersCommand.Execute(null);

        Assert.Equal((1.0, 20), (_game.Vm.QuestionTime.Fraction, _game.Vm.QuestionTime.SecondsLeft));
    }

    [Theory]
    [InlineData(0, "#22C55E")]
    [InlineData(10, "#F59E0B")]
    [InlineData(16, "#EF4444")]
    public void The_bars_turn_amber_at_a_half_and_red_at_a_fifth(double after, string color)
    {
        _game.Open(0, 1);
        _game.Vm.SetReadyForAnswersCommand.Execute(null);
        _game.Wait(after);

        Assert.Equal(color, _game.Vm.QuestionTime.Color);
    }
}
