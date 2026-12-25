using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Game.Services;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Game.ViewModels;

/// <summary>What the final needs of the game around it.</summary>
public interface IFinalGame
{
    IReadOnlyList<Player> Players { get; }

    /// <summary>The phase of the final question: from its topic on the play screen to the results.</summary>
    bool IsFinalQuestionOpen { get; }

    /// <summary>Goes to the final question; from now on the host plays by hand.</summary>
    void EnterFinalQuestion(Question question);

    /// <summary>The cell of the question is played in the session.</summary>
    void MarkPlayed(Question question);

    /// <summary>Adds to the score of a player, on the screens and in the results file.</summary>
    void AddScore(int player, int delta, Question question);

    void ShowAnswer();

    /// <summary>The question again, without the answer; what played is stopped.</summary>
    void HideAnswer();

    void Log(string line);
}

/// <summary>
/// The final. The players strike topics out one by one (they say which, the host clicks it) until one is left; that one is the
/// final question. Then its steps: the bets, the question, the time, the answer, and ✓ or ✗ once for every bet.
/// The strikes live in memory and the cockpit log; opening the final marks its cell played.
/// </summary>
public class FinalViewModel : ViewModelBase
{
    /// <summary>A button of the final: where the host is, and which one comes next.</summary>
    public sealed record Step(FinalStage Stage, string Label, bool IsCurrent, bool IsNext);

    private readonly IFinalGame _game;
    private readonly GameResultsRecorder _results;
    private readonly CountdownViewModel _time;

    /// <summary>Whose turn it is and what is struck; <see cref="Topics"/> only show it.</summary>
    private readonly FinalStrikes _strikes = new();

    /// <param name="time">The time of an open question: here for all the players at once.</param>
    public FinalViewModel(IFinalGame game, GameResultsRecorder results, CountdownViewModel time)
    {
        _game = game;
        _results = results;
        _time = time;
        _time.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CountdownViewModel.IsRunning)) OnPropertyChanged(nameof(Hint)); };
        StrikeCommand = new RelayCommand(o => { if (o is FinalTopic t) Strike(t.TopicOrder); }, o => CanStrike && o is FinalTopic { IsStruck: false });
        UndoCommand = new RelayCommand(_ => Undo(), _ => _strikes.CanUndo);
        OpenCommand = new RelayCommand(_ => Open(), _ => CanOpen);
        GoStepCommand = new RelayCommand(s => { if (s is FinalStage stage) GoStep(stage); }, s => s is FinalStage stage && CanGoStep(stage));
        CorrectCommand = new RelayCommand(r => Score(r, +1), CanScore);
        WrongCommand = new RelayCommand(r => Score(r, -1), CanScore);
    }

    public RelayCommand StrikeCommand { get; }
    public RelayCommand UndoCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand GoStepCommand { get; }
    public RelayCommand CorrectCommand { get; }
    public RelayCommand WrongCommand { get; }

    #region The strikes

    /// <summary>The final's topics in board order.</summary>
    public ObservableCollection<FinalTopic> Topics { get; } = [];

    public bool HasTopics => _strikes.HasTopics;
    public int TopicsLeft => _strikes.Left;
    public bool CanOpen => _strikes.CanOpen;
    public bool CanStrike => _strikes.CanStrike;

    /// <summary>Whose turn it is to strike.</summary>
    public Player StrikeTurn => _strikes.Turn(Scores) is { } player ? _game.Players[player] : null;

    public string StrikeHint =>
        !HasTopics ? "The final has no topics."
        : _strikes.IsOpened ? $"The final: {Topics.FirstOrDefault(t => !t.IsStruck)?.Name}"
        : CanOpen ? $"The final: {Topics.First(t => !t.IsStruck).Name}. Open it."
        : $"Strikes out: {StrikeTurn?.Name}";

    private Question _question = new();
    /// <summary>The question of the one topic left; an empty one before that.</summary>
    public Question Question
    {
        get => _question;
        private set { if (_question == value) return; _question = value; OnPropertyChanged(); }
    }

    private List<int> Scores => _game.Players.Select(p => p.Score).ToList();

    /// <summary>A new game (another session loaded): every topic back, nothing opened.</summary>
    public void Reset()
    {
        _strikes.Reset();
        Bets.Clear();
        Topics.Clear();
        Stage = FinalStage.Bets;
        NotifyStrikes();
    }

    /// <summary>
    /// The final's topics from the board; strikes of topic rows still there are kept (a topic replaced during the game).
    /// A played final cell (opened before a crash) is the final at once, the others struck.
    /// </summary>
    public void SetTopics(IReadOnlyList<Question> finals)
    {
        Topics.Clear();
        foreach (var q in finals.OrderBy(q => q.TopicOrder)) Topics.Add(new FinalTopic(q));
        _strikes.SetTopics(Topics.Select(t => t.TopicOrder).ToList(), Topics.FirstOrDefault(t => !t.Question.NotYetAsked)?.TopicOrder);
        AfterStrikes();
    }

    /// <summary>The host clicks the topic a player named: struck out on the player whose turn it is.</summary>
    public void Strike(int topicOrder)
    {
        if (!_strikes.Strike(topicOrder, Scores)) return;
        AfterStrikes();
        var topic = Topics.First(t => t.TopicOrder == topicOrder);
        _game.Log($"Final: {topic.StruckBy} struck {topic.Name}");
    }

    /// <summary>The last strike back (a wrong click); not after the final was opened.</summary>
    public void Undo()
    {
        if (_strikes.Undo() is not { } topicOrder) return;
        AfterStrikes();
        _game.Log($"Final: {Topics.First(t => t.TopicOrder == topicOrder).Name} back");
    }

    /// <summary>
    /// One topic left: its question is the final; the first opening marks its cell played. Opened again, it goes on with the
    /// question if that was already shown.
    /// </summary>
    public void Open()
    {
        if (!CanOpen) return;
        var topic = Topics.First(t => t.IsLast);
        Question = topic.Question;
        if (_strikes.Open())
        {
            topic.Question.NotYetAsked = false;
            _game.MarkPlayed(topic.Question);
            _game.Log($"Final: {topic.Name} opened");
            NotifyStrikes();
        }
        BuildBets();
        _game.EnterFinalQuestion(Question);
        Stage = Stage == FinalStage.Bets ? FinalStage.Bets : FinalStage.Question;
    }

    private void AfterStrikes()
    {
        foreach (var t in Topics)
        {
            t.IsStruck = _strikes.IsStruck(t.TopicOrder);
            t.StruckBy = _strikes.StruckBy(t.TopicOrder) is { } player ? _game.Players[player].Name : null;
            t.IsLast = t.TopicOrder == _strikes.Last;
        }
        if (!_game.IsFinalQuestionOpen) Question = Topics.FirstOrDefault(t => t.IsLast)?.Question ?? new Question();
        NotifyStrikes();
    }

    private void NotifyStrikes()
    {
        OnPropertyChanged(nameof(HasTopics));
        OnPropertyChanged(nameof(TopicsLeft));
        OnPropertyChanged(nameof(CanOpen));
        OnPropertyChanged(nameof(CanStrike));
        OnPropertyChanged(nameof(StrikeTurn));
        OnPropertyChanged(nameof(StrikeHint));
        StrikeCommand.RaiseCanExecuteChanged(); // of every command
    }

    #endregion

    #region The steps

    private FinalStage _stage;
    public FinalStage Stage
    {
        get => _stage;
        private set { _stage = value; NotifySteps(); }
    }

    private int _timerSeconds = 90;
    /// <summary>How long the players think in the final; set in the setup (5–300 s).</summary>
    public int TimerSeconds
    {
        get => _timerSeconds;
        set
        {
            var clamped = Math.Clamp(value, 5, 300);
            if (_timerSeconds == clamped) return;
            _timerSeconds = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Steps));
        }
    }

    public IReadOnlyList<Step> Steps =>
        new[]
        {
            (FinalStage.Bets, "1. Topic, bets"), (FinalStage.Question, "2. Show question"),
            (FinalStage.Time, $"3. Start {TimerSeconds} s"), (FinalStage.Answer, "4. Show answer"),
        }.Select(s => new Step(s.Item1, s.Item2, s.Item1 == Stage, s.Item1 == Stage + 1)).ToList();

    /// <summary>The play screen shows the topic in place of the question: during the bets.</summary>
    public bool IsTopicOnScreen => _game.IsFinalQuestionOpen && Stage == FinalStage.Bets;

    /// <summary>What the host does now.</summary>
    public string Hint
    {
        get
        {
            switch (Stage)
            {
                case FinalStage.Bets when Bets.All(r => !r.IsPlaying):
                    return "Nobody can bet: a bet needs a score above 0. Score correction adds points.";
                case FinalStage.Bets:
                    var wrong = BetsMissing.Where(r => r.IsBetWrong).Select(r => $"{r.Name} from 1 to {r.Score}").ToList();
                    if (wrong.Count > 0) return $"This bet is not possible: {string.Join(", ", wrong)}";
                    var without = BetsMissing.Select(r => r.Name).ToList();
                    return without.Count > 0 ? $"Write down the bets. No bet yet: {string.Join(", ", without)}" : "All bets are written down: show the question.";
                case FinalStage.Question: return "Read the question, then start the time.";
                case FinalStage.Time:
                    return _time.IsRunning ? "The players think." : "Time is up: listen to the answers, then show the right one.";
                default: return "Mark who was right.";
            }
        }
    }

    private bool CanGoStep(FinalStage stage) => _game.IsFinalQuestionOpen && FinalRules.CanGo(Stage, stage, BetsMissing.Any());

    public void GoStep(FinalStage stage)
    {
        if (!CanGoStep(stage)) return;
        _time.Stop();
        if (Stage == FinalStage.Bets && stage != FinalStage.Bets)
        {
            // In the log file too: after a crash the bets can be typed again from it.
            var bets = Bets.Where(r => r is { IsPlaying: true, IsLocked: false }).Select(r => $"{r.Name} {r.Bet}").ToList();
            if (bets.Count > 0) _game.Log($"Final bets: {string.Join(", ", bets)}");
        }
        if (stage == FinalStage.Answer) _game.ShowAnswer();
        else _game.HideAnswer();
        if (stage == FinalStage.Time) _time.Start(TimerSeconds);
        Stage = stage;
    }

    /// <summary>The close of the final, once per game file, whichever way the host goes to the results.</summary>
    public void Close()
    {
        if (_results.Current?.Events.Any(e => e.Kind == ResultsEventKind.QuestionClosed && e.Round == GameResultsFile.FinalRound) == true) return;
        _results.RecordQuestionClosed(GameResultsFile.FinalRound, Question.ForResults(), _game.Players);
        _game.Log($"Final: {Question.TopicName} closed");
    }

    private void NotifySteps()
    {
        OnPropertyChanged(nameof(Stage));
        OnPropertyChanged(nameof(Steps));
        OnPropertyChanged(nameof(Hint));
        OnPropertyChanged(nameof(IsTopicOnScreen));
        GoStepCommand.RaiseCanExecuteChanged();
    }

    #endregion

    #region The bets

    /// <summary>A row per player, rebuilt each time the final opens.</summary>
    public ObservableCollection<FinalBetRow> Bets { get; } = [];

    /// <summary>Whose bets the rows are.</summary>
    private Guid? _betsSession;

    /// <summary>Who plays the final and has no bet, or none that is possible.</summary>
    private IEnumerable<FinalBetRow> BetsMissing => Bets.Where(r => r is { IsPlaying: true, IsLocked: false, IsBetMade: false });

    /// <summary>Rows locked from the results file (a final Score with the question), so a reload keeps them locked.</summary>
    private void BuildBets()
    {
        if (_results.Current?.SessionId != _betsSession)
        {
            if (_betsSession != null) Bets.Clear(); // the bets of another game
            _betsSession = _results.Current?.SessionId;
        }
        var typed = Bets.Where(r => !r.IsLocked).ToDictionary(r => r.PlayerIndex, r => r.Bet); // Back and Next keep them
        Bets.Clear();
        for (var i = 0; i < _game.Players.Count; i++)
        {
            var (index, player) = (i, _game.Players[i]);
            var recorded = _results.Current?.Events.Any(e => e.Kind == ResultsEventKind.Score
                && e.Round == GameResultsFile.FinalRound && e.Question != null && e.Player == index) == true;
            var row = new FinalBetRow(i, player.Name, player.ColorCode, player.Score, recorded);
            if (!row.IsLocked && typed.TryGetValue(i, out var bet)) row.Bet = bet;
            row.PropertyChanged += (_, _) => { OnPropertyChanged(nameof(Hint)); GoStepCommand.RaiseCanExecuteChanged(); }; // who has no bet yet
            Bets.Add(row);
        }
    }

    private bool CanScore(object obj) =>
        FinalRules.CanScore(Stage) && obj is FinalBetRow { IsPlaying: true, IsLocked: false, IsBetMade: true };

    private void Score(object obj, int sign)
    {
        if (!CanScore(obj)) return;
        var row = (FinalBetRow)obj;
        var delta = sign * row.Bet!.Value;
        row.IsLocked = true; // first: the row of who loses everything stays one that plays
        _game.AddScore(row.PlayerIndex, delta, Question);
        row.Score = _game.Players[row.PlayerIndex].Score;
        row.ResultText = $"{(delta < 0 ? "−" : "+")}{row.Bet} → {row.Score}";
    }

    #endregion

    /// <summary>
    /// The names, the scores or the phase changed: the strike order follows the scores until the first strike, and rows not scored
    /// yet a corrected score (who plays, the highest bet).
    /// </summary>
    public void Refresh()
    {
        foreach (var row in Bets.Where(r => !r.IsLocked && r.PlayerIndex < _game.Players.Count))
        {
            row.Score = _game.Players[row.PlayerIndex].Score;
            row.IsPlaying = FinalRules.CanBet(row.Score);
        }
        NotifyStrikes();
        NotifySteps();
    }
}
