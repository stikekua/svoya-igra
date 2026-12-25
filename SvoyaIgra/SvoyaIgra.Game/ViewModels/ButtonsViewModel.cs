using System;
using System.Collections.ObjectModel;
using System.Windows.Threading;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Game.Helpers;
using SvoyaIgra.Game.Services;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.WebSocketProvider.Client;

namespace SvoyaIgra.Game.ViewModels;

/// <summary>
/// The connection to the hub of the buttons: its address and state, what went over it, and the queue it sent last. It knows
/// neither the players nor the game: what a press means is decided by <see cref="GameViewModel"/>.
/// </summary>
public class ButtonsViewModel : ViewModelBase
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Func<string, IWebSocketClient> _connectionTo;
    private readonly IHostMessages _messages;
    private IWebSocketClient _connection;

    public ButtonsViewModel(Func<string, IWebSocketClient> connectionTo, IHostMessages messages)
    {
        _connectionTo = connectionTo;
        _messages = messages;
        ConnectCommand = new RelayCommand(_ => Connect(), _ => Status is not (BtnsConnectionStatus.Connected or BtnsConnectionStatus.Connecting));
        DisconnectCommand = new RelayCommand(_ => Disconnect(), _ => Status is BtnsConnectionStatus.Connected or BtnsConnectionStatus.Error);
        NextCommand = new RelayCommand(_ => Next());
        ResetCommand = new RelayCommand(_ => Reset());
        ClearLogCommand = new RelayCommand(_ => Log.Clear());
    }

    /// <summary>The queue changed: <see cref="Queue"/>. From the thread of the connection.</summary>
    public event Action QueueChanged;

    /// <summary>A line for the game log.</summary>
    public event Action<string> Said;

    public RelayCommand ConnectCommand { get; }
    public RelayCommand DisconnectCommand { get; }
    public RelayCommand NextCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand ClearLogCommand { get; }

    private string _address = "ws://localhost:81";
    public string Address
    {
        get => _address;
        set { if (_address == value) return; _address = value; OnPropertyChanged(); }
    }

    private string _status = BtnsConnectionStatus.Unknown;
    /// <summary>One of <see cref="BtnsConnectionStatus"/>.</summary>
    public string Status
    {
        get => _status;
        private set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsConnected));
        }
    }

    public bool IsConnected => Status == BtnsConnectionStatus.Connected;

    /// <summary>Everything that went over the connection, oldest first.</summary>
    public ObservableCollection<string> Log { get; } = [];
    public int LogSelectedIndex => Log.Count - 1;

    /// <summary>The last queue message of the hub, read by <see cref="ButtonMessageDecoder"/>.</summary>
    public string Queue { get; private set; } = ButtonMessageDecoder.EmptyMessage;

    /// <summary>Forgets who pressed, without asking the hub: the host picks who answers.</summary>
    public void ForgetQueue() => SetQueue(ButtonMessageDecoder.EmptyMessage);

    /// <summary>Turns the buttons on.</summary>
    public void Start()
    {
        if (_connection == null) Write("Buttons server is not connected");
        else Send(WsMessages.StartCommand);
    }

    /// <summary>Asks for the next one in the queue; without buttons the host goes on by hand.</summary>
    public void Next()
    {
        if (_connection != null) Send(WsMessages.NextCommand);
    }

    /// <summary>Empties the queue and turns the buttons off.</summary>
    public void Reset()
    {
        if (IsConnected && Send(WsMessages.ResetCommand)) Said?.Invoke("Reset");
    }

    private bool Send(string command)
    {
        if (!_connection.Send(command)) return false;
        Write($"C: {command}");
        return true;
    }

    private void Connect()
    {
        var old = _connection;
        _connection = null;
        try
        {
            old?.Dispose();
            var connection = _connection = _connectionTo(Address);
            connection.Opened += () => On(connection, () => Write("Opened"));
            connection.Closed += () => On(connection, () => Lost("Closed", BtnsConnectionStatus.Disconnected, "Buttons disconnected"));
            connection.Error += message => On(connection, () => Lost($"Error {message}", BtnsConnectionStatus.Error, $"Buttons error: {message}"));
            connection.Received += message => On(connection, () => Receive(message));

            Status = BtnsConnectionStatus.Connecting;
            if (connection.Connect())
            {
                Write("Connected to buttons server");
                Said?.Invoke("Buttons connected");
                Status = BtnsConnectionStatus.Connected;
            }
            else
            {
                Write("Error while connection to buttons server");
                Status = BtnsConnectionStatus.Error;
            }
        }
        catch (Exception e)
        {
            Status = BtnsConnectionStatus.Error; // not Connecting for ever: Connect is on again
            _messages.Error("Buttons", e);
        }
    }

    private void Disconnect()
    {
        _connection?.Dispose();
        Write("Disconnected from buttons server");
        Status = BtnsConnectionStatus.Disconnected;
    }

    /// <summary>The connection's own thread, where nothing else would catch an error; one given up has nothing to say any more.</summary>
    private void On(IWebSocketClient connection, Action action)
    {
        if (connection != _connection) return;
        try { action(); }
        catch (Exception e) { _messages.Error("Buttons", e); }
    }

    private void Lost(string line, string status, string said)
    {
        Write(line);
        Status = status;
        Said?.Invoke(said);
    }

    /// <summary>A message of the hub.</summary>
    public void Receive(string message)
    {
        Write($"S: {message}");
        // The queue starts with a number. A newer hub sends other messages too, each with a name in front: not a queue.
        if (message.Length > 0 && char.IsAsciiDigit(message[0])) SetQueue(message);
    }

    private void SetQueue(string message)
    {
        if (Queue == message) return;
        Queue = message;
        OnPropertyChanged(nameof(Queue));
        QueueChanged?.Invoke();
    }

    private void Write(string message)
    {
        _dispatcher.Invoke(() => Log.Add($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\t {message}"));
        OnPropertyChanged(nameof(LogSelectedIndex));
    }
}
