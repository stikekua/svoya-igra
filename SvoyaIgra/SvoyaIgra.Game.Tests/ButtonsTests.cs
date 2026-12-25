using SvoyaIgra.Game.Enums;
using SvoyaIgra.Game.ViewModels;
using static SvoyaIgra.Game.Tests.TestGame;

namespace SvoyaIgra.Game.Tests;

/// <summary>The connection to the hub, and what the game sends over it.</summary>
public sealed class ButtonsTests : IDisposable
{
    private readonly TestGame _game = new();
    private ButtonsViewModel Buttons => _game.Vm.Buttons;
    private List<string> Sent => _game.Connection.Sent;
    public void Dispose() => _game.Dispose();

    [Fact]
    public void Connected_at_the_address_of_the_setup()
    {
        Assert.True(Buttons.IsConnected);
        Assert.Equal("ws://localhost:81", _game.Connection.Address);
        Assert.False(Buttons.ConnectCommand.CanExecute(null));
        Assert.Contains(_game.Vm.GameLog, e => e.Text == "Buttons connected");
    }

    [Fact]
    public void Without_a_server_it_can_be_tried_again()
    {
        using var game = new TestGame(connected: false);
        game.Connection.IsThere = false;
        game.Vm.Buttons.ConnectCommand.Execute(null);
        Assert.Equal(BtnsConnectionStatus.Error, game.Vm.Buttons.Status);
        Assert.True(game.Vm.Buttons.ConnectCommand.CanExecute(null));

        game.Connection.IsThere = true;
        game.Vm.Buttons.ConnectCommand.Execute(null);
        Assert.True(game.Vm.Buttons.IsConnected);
        Assert.Empty(game.Messages.Errors);
    }

    [Fact]
    public void An_address_that_is_none_is_an_error_and_does_not_stay_on_Connecting()
    {
        using var game = new TestGame(connected: false);
        game.Connection.Failure = new ArgumentException("not a WebSocket URI");
        game.Vm.Buttons.ConnectCommand.Execute(null);

        Assert.Equal(["Buttons: not a WebSocket URI"], game.Messages.Errors);
        Assert.True(game.Vm.Buttons.ConnectCommand.CanExecute(null));
    }

    [Fact]
    public void A_lost_connection_shows_and_is_in_the_game_log()
    {
        _game.Connection.Drop();

        Assert.Equal(BtnsConnectionStatus.Disconnected, Buttons.Status);
        Assert.Contains(_game.Vm.GameLog, e => e.Text == "Buttons disconnected");
        Assert.True(Buttons.ConnectCommand.CanExecute(null));
    }

    [Fact]
    public void Disconnect_ends_the_connection()
    {
        Buttons.DisconnectCommand.Execute(null);

        Assert.True(_game.Connection.IsDisposed);
        Assert.Equal(BtnsConnectionStatus.Disconnected, Buttons.Status);
    }

    [Fact]
    public void A_connection_given_up_has_nothing_to_say_any_more()
    {
        var connections = new List<FakeConnection>();
        var buttons = new ButtonsViewModel(_ => { connections.Add(new FakeConnection()); return connections[^1]; }, _game.Messages);
        buttons.ConnectCommand.Execute(null);
        connections[0].Drop();
        buttons.ConnectCommand.Execute(null);
        connections[0].Fail("late");
        connections[0].Receive("1;1;0;0;0");

        Assert.True(connections[0].IsDisposed && buttons.IsConnected);
        Assert.Equal("1;0;0;0;0", buttons.Queue);
    }

    [Fact]
    public void Every_round_starts_with_the_buttons_reset_and_Ready_turns_them_on()
    {
        _game.InRound();
        Assert.Equal(["SGReset"], Sent);
        Sent.Clear();
        _game.Open(0, 1);
        _game.Vm.SetReadyForAnswersCommand.Execute(null);

        Assert.Equal(["SGReset", "SGStart"], Sent);
    }

    [Fact]
    public void A_wrong_answer_asks_for_the_next_one_a_right_one_does_not()
    {
        _game.InRound().Open(0, 1);
        _game.Hub(1, Red, Green);
        Sent.Clear();
        _game.Wrong();
        Assert.Equal(["SGNext"], Sent);
        _game.Hub(2, Red, Green);
        _game.Right();
        Assert.Equal(["SGNext"], Sent);
    }

    [Fact]
    public void In_manual_mode_the_game_does_not_touch_the_buttons_between_the_rounds()
    {
        _game.Vm.PlayerSelectionMode = PlayerSelectionModeEnum.Manual;
        _game.InRound(2);

        Assert.Empty(Sent);
    }

    [Fact]
    public void Without_buttons_the_host_plays_by_hand_and_nothing_is_an_error()
    {
        using var game = new TestGame(connected: false).InRound();
        game.Open(0, 1);
        game.Vm.SetReadyForAnswersCommand.Execute(null);
        game.Vm.SelectPlayerCommand.Execute(Red);
        game.Wrong();
        game.Vm.SelectPlayerCommand.Execute(Green);
        game.Right();

        Assert.Equal([-100, 100, 0, 0], game.Scores);
        Assert.Empty(game.Messages.Errors);
        Assert.Contains(game.Vm.Buttons.Log, l => l.EndsWith("Buttons server is not connected"));
    }

    [Theory]
    [InlineData("SGStatus;3920;1:4012:2;2:3890:1;4:0:-1;8:3700:4")]
    [InlineData("SGFalsestart;2")]
    [InlineData("")]
    public void A_message_that_is_no_queue_is_only_in_the_log(string message)
    {
        _game.InRound().Open(0, 1);
        _game.Hub(1, Red);
        _game.Connection.Receive(message);

        Assert.Empty(_game.Messages.Errors);
        Assert.Equal(Red, _game.Vm.SelectedPlayerIndex);
        Assert.EndsWith($"S: {message}", Buttons.Log[^1]);
    }

    [Fact]
    public void A_broken_queue_is_an_error_and_the_next_one_works()
    {
        _game.InRound().Open(0, 1);
        _game.Connection.Receive("1;x;0;0;0");
        Assert.Single(_game.Messages.Errors);
        _game.Hub(1, Blue);

        Assert.Equal(Blue, _game.Vm.SelectedPlayerIndex);
    }

    [Fact]
    public void The_button_test_resets_and_starts_the_buttons_and_leaves_them_off()
    {
        _game.Vm.StartButtonTestCommand.Execute(null);
        Assert.Equal(["SGReset", "SGStart"], Sent);
        Sent.Clear();
        _game.Vm.EndButtonTestCommand.Execute(null);

        Assert.Equal(["SGReset"], Sent);
    }
}
