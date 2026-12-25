using System.Collections.ObjectModel;
using System.Reflection;
using Microsoft.Extensions.Options;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Game.Services;
using SvoyaIgra.Game.ViewModels;
using SvoyaIgra.MultimediaProvider.Entities;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.Shared.Rules;
using SvoyaIgra.WebSocketProvider.Client;

namespace SvoyaIgra.Game.Tests;

/// <summary>
/// A game without a window, a database or a button server: the real view model on made-up questions, with services that
/// remember what they were asked. Prices are level x 100 x round, as on a real board.
/// Tests stay synchronous: the view model belongs to the thread that made it.
/// </summary>
public sealed class TestGame : IDisposable
{
    public const int Red = 0, Green = 1, Blue = 2, Yellow = 3;

    public GameViewModel Vm { get; }
    public FakeSetup Setup { get; }
    public FakeMedia Media { get; } = new();
    public FakeWindows Windows { get; } = new();
    public FakeMessages Messages { get; } = new();
    public FakeFiles Files { get; } = new();
    public FakeConnection Connection { get; } = new();
    public FakeClock Clock { get; } = new();
    public GameResultsRecorder Results { get; }
    public string Folder { get; }
    public Guid Session { get; }

    private readonly bool _ownsFolder;

    /// <param name="before">The same session after a restart: a new view model on the same results file.</param>
    /// <param name="connected">False: a game without buttons.</param>
    public TestGame(int players = 4, TestGame? before = null, bool connected = true)
    {
        _ownsFolder = before == null;
        Folder = before?.Folder ?? Directory.CreateTempSubdirectory("svoyaigra-game-tests").FullName;
        Session = before?.Session ?? Guid.NewGuid();
        Results = new GameResultsRecorder(Options.Create(new GameResultsOptions { Path = Folder }));
        var setup = DispatchProxy.Create<ISessionSetupService, FakeSetup>();
        Setup = (FakeSetup)(object)setup;
        Vm = new GameViewModel(Files, Results, setup,
            new PlayScreenThemeService(Options.Create(new PlayScreenThemeOptions { Path = Path.Combine(Folder, "theme.json") })), Messages, Media, Windows,
            new ButtonsViewModel(address => { Connection.Address = address; return Connection; }, Messages), Clock)
        {
            QuestionIntroSeconds = 0,
            AutoCloseQuestionOnPositiveAnswer = false,
            AutoNextPlayerOnNegativeAnswer = true,
        };
        if (connected) Vm.Buttons.ConnectCommand.Execute(null);
        // As Load into game does it.
        Vm.SetPlayerCount(players);
        Vm.SessionId = Session;
        Vm.BeginResults(Session);
        var played = Vm.ResultsPlayedCells();
        Vm.AllRoundsQuestions = new ObservableCollection<ObservableCollection<Topic>>(Enumerable.Range(1, 3).Select(round =>
            new ObservableCollection<Topic>(Enumerable.Range(0, 6).Select(topic => new Topic(
                Enumerable.Range(1, 5).Select(level => Cell(round, topic, level, level * 100 * round)).ToList(), $"Topic {round}.{topic}")))));
        Vm.Final.Reset();
        Vm.Final.SetTopics(Enumerable.Range(0, players + 1).Select(i => Cell(GameResultsFile.FinalRound, i, 6, 0)).ToList());

        Question Cell(int round, int topic, int level, int price) =>
            new($"Topic {round}.{topic}", $"Question {round}.{topic}.{level}", $"Answer {round}.{topic}.{level}", price)
                { Round = round, TopicOrder = topic, Level = level, QuestionId = round * 100 + topic * 10 + level, NotYetAsked = !played.Contains((round, topic, level)) };
    }

    /// <summary>In round 1, or another one, with its board on the screen.</summary>
    public TestGame InRound(int round = 1)
    {
        Go(round switch { 1 => GamePhaseEnum.FirstRound, 2 => GamePhaseEnum.SecondRound, _ => GamePhaseEnum.ThirdRound });
        return this;
    }

    public void Go(GamePhaseEnum phase) => Vm.ChangeGamePhaseCommand.Execute(phase);
    public GamePhaseEnum Phase => (GamePhaseEnum)Vm.GamePhase;

    /// <summary>Opens a question of the board on the screen: a topic from 0, a level from 1.</summary>
    public Question Open(int topic, int level, SpecialityTypesEnum special = SpecialityTypesEnum.NotSpecial)
    {
        var question = Vm.CurrentRoundQuestions[topic].Questions[level - 1];
        question.SpecialityType = special;
        Vm.OpenQuestionCommand.Execute(question);
        return question;
    }

    /// <summary>What the hub sends: who pressed, in order, and which of them it has selected (1 = the first).</summary>
    public void Hub(int selected, params int[] pressed) =>
        Connection.Receive($"{selected};{string.Join(";", Enumerable.Range(0, 4).Select(i => i < pressed.Length ? 1 << pressed[i] : 0))}");

    public void Right() => Vm.ChangePlayerScoreCommand.Execute("+");
    public void Wrong() => Vm.ChangePlayerScoreCommand.Execute("-");
    public void Close() => Vm.CloseQuestionCommand.Execute(null);

    /// <summary>One answer to a question from press to close.</summary>
    public void Play(int topic, int level, int player, bool right)
    {
        Open(topic, level);
        Hub(1, player);
        if (right) Right();
        else Wrong();
        Close();
        Hub(1);
    }

    /// <summary>So many seconds pass, and both countdowns see it.</summary>
    public void Wait(double seconds)
    {
        Clock.Now += TimeSpan.FromSeconds(seconds);
        Vm.IntroTime.Update();
        Vm.QuestionTime.Update();
    }

    public int[] Scores => Vm.Players.Select(p => p.Score).ToArray();
    public IEnumerable<ResultsEvent> Events => Results.Current?.Events ?? [];

    public void Dispose()
    {
        if (_ownsFolder) Directory.Delete(Folder, recursive: true);
    }
}

/// <summary>Remembers the writes of a session; with <see cref="Failure"/> every one of them fails.</summary>
public class FakeSetup : DispatchProxy
{
    public List<string> Calls { get; } = [];
    public Exception? Failure { get; set; }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        Calls.Add($"{method!.Name} {string.Join(" ", args!.Skip(1))}".TrimEnd());
        if (method.ReturnType != typeof(Task)) throw new NotSupportedException($"The game does not read {method.Name}.");
        return Failure == null ? Task.CompletedTask : Task.FromException(Failure);
    }
}

public sealed class FakeMedia : IPlayScreenMedia
{
    /// <summary>"Intro FirstRound.wmv", "Stop", "Clear Music", …</summary>
    public List<string> Calls { get; } = [];
    public Exception? Failure { get; set; }

    public event Action<string>? Said;
    public event Action<MediaRole>? GaveUp;

    public void Play(MediaRole role, string path) => Call($"{role} {Path.GetFileName(path)}");
    public void Stop(params MediaRole[] roles) => Call($"Stop {string.Join(" ", roles)}".TrimEnd());
    public void Clear(MediaRole role) => Call($"Clear {role}");
    public void PlayFinalMusic() => Call("Final music");
    public void Release() => Call("Release");

    public void Say(string line) => Said?.Invoke(line);
    public void GiveUp(MediaRole role) => GaveUp?.Invoke(role);

    private void Call(string call)
    {
        Calls.Add(call);
        if (Failure != null) throw Failure;
    }
}

/// <summary>A clock that goes only when it is told to.</summary>
public sealed class FakeClock : TimeProvider
{
    public TimeSpan Now { get; set; }
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Now.Ticks;
}

/// <summary>The hub of the buttons.</summary>
public sealed class FakeConnection : IWebSocketClient
{
    public string? Address { get; set; }
    public List<string> Sent { get; } = [];

    /// <summary>What Connect answers; with an exception it throws.</summary>
    public bool IsThere { get; set; } = true;
    public Exception? Failure { get; set; }
    public bool IsDisposed { get; private set; }

    public event ClosedEventHandler? Closed;
    public event OpenedEventHandler? Opened;
    public event SvoyaIgra.WebSocketProvider.Client.ErrorEventHandler? Error; // System.IO has one too
    public event MessageReceivedEventHandler? Received;

    public bool Connect()
    {
        if (Failure != null) throw Failure;
        if (IsThere) Opened?.Invoke();
        else Closed?.Invoke(); // as WebSocketSharp does it
        return IsThere;
    }

    public bool Send(string message)
    {
        Sent.Add(message);
        return true;
    }

    public void Receive(string message) => Received?.Invoke(message);
    public void Drop() => Closed?.Invoke();
    public void Fail(string message) => Error?.Invoke(message);
    public void Dispose() => IsDisposed = true;
}

public sealed class FakeWindows : IGameWindows
{
    public bool IsPlayScreenOpen { get; private set; }
    public bool IsLocked { get; private set; }
    public event Action? PlayScreenChanged;

    public void OpenPlayScreen() => Set(true);
    public void ClosePlayScreen() => Set(false);
    public void LockPlayScreen(bool locked) => IsLocked = locked;
    public void ShowQuestionsSetup() { }
    public void CloseApp() { }

    private void Set(bool open)
    {
        IsPlayScreenOpen = open;
        PlayScreenChanged?.Invoke();
    }
}

public sealed class FakeMessages : IHostMessages
{
    public List<string> Errors { get; } = [];
    public event Action<string, Exception>? Reported;

    public void Error(string what, Exception e)
    {
        Errors.Add($"{what}: {e.Message}");
        Reported?.Invoke(Errors[^1], e);
    }

    public bool Confirm(string question, string title) => true;
}

/// <summary>Media by question or answer: only their names, nothing is read.</summary>
public sealed class FakeFiles : IMultimediaService
{
    private readonly Dictionary<(string Id, MultimediaForEnum For), (string Name, MediaType Type)> _files = [];

    public void Add(Question question, MultimediaForEnum mediaFor, string name, MediaType type)
    {
        if (!Guid.TryParse(question.MediaLink, out var id) || id == Guid.Empty) question.MediaLink = Guid.NewGuid().ToString();
        _files[(question.MediaLink, mediaFor)] = (name, type);
    }

    public MultimediaChoice ChooseMultimedia(string multimediaId, MultimediaForEnum multimediaFor, MediaType preferred = MediaType.None) =>
        _files.TryGetValue((multimediaId, multimediaFor), out var file) ? new MultimediaChoice(file.Name, file.Type, []) : new MultimediaChoice(null, MediaType.None, []);

    public MultimediaConfig GetMultimediaConfig(string multimediaId) => new() { FolderPath = "", QuestionFiles = [], AnswerFiles = [] };
    public (string? path, MediaType mediaType) GetMultimediaPath(string multimediaId, MultimediaForEnum multimediaFor, string fileName) => (null, MediaType.None);
    public (Stream stream, MediaType mediaType) GetMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName) => throw new NotSupportedException();
    public string CreateMultimedia() => throw new NotSupportedException();
    public Task SaveMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName, Stream fileStream) => throw new NotSupportedException();
    public string[] GetMultimedias() => throw new NotSupportedException();
    public Task<PrefetchReport> PrefetchAsync(IEnumerable<string> multimediaIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<int> UploadFolderAsync(string multimediaId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
