using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Shared.Rules;
using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Game.ViewModels.Helpers;

namespace SvoyaIgra.Game.ViewModels
{
    /// <summary>A topic of the final on the strike screen (cockpit and play screen).</summary>
    public class FinalTopic : ViewModelBase
    {
        public FinalTopic(Question question) => Question = question;

        public Question Question { get; }
        public int TopicOrder => Question.TopicOrder;
        public string Name => Question.TopicName;

        private bool _isStruck;
        public bool IsStruck
        {
            get => _isStruck;
            set { if (value == _isStruck) return; _isStruck = value; OnPropertyChanged(nameof(IsStruck)); }
        }

        private string _struckBy;
        /// <summary>Whose turn it was when the host struck the topic out; null for one struck because another was played.</summary>
        public string StruckBy
        {
            get => _struckBy;
            set { if (value == _struckBy) return; _struckBy = value; OnPropertyChanged(nameof(StruckBy)); }
        }

        private bool _isLast;
        /// <summary>The one topic left: the final.</summary>
        public bool IsLast
        {
            get => _isLast;
            set { if (value == _isLast) return; _isLast = value; OnPropertyChanged(nameof(IsLast)); }
        }
    }

    /// <summary>
    /// The final round: the players strike topics out one by one (they say which, the host clicks it) until one is left;
    /// that one is the final question. The strikes live in memory and the cockpit log; opening the final marks its cell played.
    /// </summary>
    public partial class GameViewModel
    {
        /// <summary>The final's topics in board order.</summary>
        public ObservableCollection<FinalTopic> FinalTopics { get; } = [];

        /// <summary>Topic orders in the order they were struck (Undo takes the last).</summary>
        private readonly List<int> _strikes = [];

        /// <summary>The final question was opened (or played before a crash): the strikes cannot change any more.</summary>
        private bool _finalOpened;

        /// <summary>The order of the strikes, fixed at the first one: a correction meanwhile does not change whose turn it is.</summary>
        private List<Player> _strikeOrder;

        public bool HasFinalTopics => FinalTopics.Count > 0;
        public bool IsFinalStrikePhase => GamePhase == (int)GamePhaseEnum.FinalRound;
        public int FinalTopicsLeft => FinalTopics.Count(t => !t.IsStruck);
        public bool CanOpenFinal => FinalTopicsLeft == 1;
        public bool CanStrike => !_finalOpened && FinalTopicsLeft > 1;

        /// <summary>Whose turn it is to strike: the lowest score first (then the lower index), in turn.</summary>
        public Player StrikeTurn
        {
            get
            {
                if (!CanStrike || Players.Count == 0) return null;
                var order = _strikeOrder ?? StrikeOrder();
                return order[_strikes.Count % order.Count];
            }
        }

        private List<Player> StrikeOrder() =>
            Players.Select((p, i) => (p, i)).OrderBy(x => x.p.Score).ThenBy(x => x.i).Select(x => x.p).ToList();

        public string StrikeHint =>
            !HasFinalTopics ? "The final has no topics."
            : _finalOpened ? $"The final: {FinalTopics.FirstOrDefault(t => !t.IsStruck)?.Name}"
            : CanOpenFinal ? $"The final: {FinalTopics.First(t => !t.IsStruck).Name}. Open it."
            : $"Strikes out: {StrikeTurn?.Name}";

        public RelayCommand StrikeTopicCommand { get; private set; }
        public RelayCommand UndoStrikeCommand { get; private set; }
        public RelayCommand OpenFinalQuestionCommand { get; private set; }

        private void InitFinalCommands()
        {
            StrikeTopicCommand = new RelayCommand(o => { if (o is FinalTopic t) StrikeTopic(t.TopicOrder); }, o => CanStrike && o is FinalTopic { IsStruck: false });
            UndoStrikeCommand = new RelayCommand(_ => UndoStrike(), _ => !_finalOpened && _strikes.Count > 0);
            OpenFinalQuestionCommand = new RelayCommand(_ => OpenFinalQuestion(), _ => CanOpenFinal);
        }

        /// <summary>A new game (another session loaded): every topic back, nothing opened.</summary>
        public void ResetFinal()
        {
            _strikes.Clear();
            _strikeOrder = null;
            _finalOpened = false;
            _finalStage = FinalStage.Bets;
            FinalBets.Clear();
            FinalTopics.Clear();
            NotifyFinal();
        }

        /// <summary>
        /// The final's topics from the board; strikes of topic rows still there are kept (a topic replaced during the game).
        /// A played final cell (opened before a crash) is the final at once, the others struck.
        /// </summary>
        public void SetFinalTopics(IReadOnlyList<Question> finals)
        {
            var struckBy = FinalTopics.Where(t => t.IsStruck).ToDictionary(t => t.TopicOrder, t => t.StruckBy);
            FinalTopics.Clear();
            foreach (var q in finals.OrderBy(q => q.TopicOrder)) FinalTopics.Add(new FinalTopic(q));
            _strikes.RemoveAll(o => FinalTopics.All(t => t.TopicOrder != o));

            var played = FinalTopics.FirstOrDefault(t => !t.Question.NotYetAsked);
            if (played != null) _finalOpened = true;
            foreach (var t in FinalTopics)
            {
                if (played != null) t.IsStruck = t != played;
                else if (struckBy.TryGetValue(t.TopicOrder, out var by)) { t.IsStruck = true; t.StruckBy = by; }
            }
            AfterStrikes();
        }

        /// <summary>The host clicks the topic a player named: struck out on the player whose turn it is.</summary>
        public void StrikeTopic(int topicOrder)
        {
            if (!CanStrike || FinalTopics.FirstOrDefault(t => t.TopicOrder == topicOrder && !t.IsStruck) is not { } topic) return;
            if (_strikes.Count == 0) _strikeOrder = StrikeOrder();
            var by = StrikeTurn;
            topic.IsStruck = true;
            topic.StruckBy = by?.Name;
            _strikes.Add(topicOrder);
            Log($"Final: {by?.Name} struck {topic.Name}");
            AfterStrikes();
        }

        /// <summary>The last strike back (a wrong click); not after the final was opened.</summary>
        public void UndoStrike()
        {
            if (_finalOpened || _strikes.Count == 0) return;
            var order = _strikes[^1];
            _strikes.RemoveAt(_strikes.Count - 1);
            if (_strikes.Count == 0) _strikeOrder = null;
            if (FinalTopics.FirstOrDefault(t => t.TopicOrder == order) is { } topic)
            {
                topic.IsStruck = false;
                topic.StruckBy = null;
                Log($"Final: {topic.Name} back");
            }
            AfterStrikes();
        }

        /// <summary>One topic left: its question is the final; the first opening marks its cell played.</summary>
        public void OpenFinalQuestion()
        {
            if (!CanOpenFinal) return;
            var topic = FinalTopics.First(t => !t.IsStruck);
            FinalQuestion = topic.Question;
            if (!_finalOpened)
            {
                _finalOpened = true;
                topic.Question.NotYetAsked = false;
                OnCellOpened(topic.Question);
                Log($"Final: {topic.Name} opened");
                NotifyFinal();
            }
            EnterFinalQuestion();
        }

        private void AfterStrikes()
        {
            var left = FinalTopicsLeft;
            foreach (var t in FinalTopics) t.IsLast = left == 1 && !t.IsStruck;
            if (!IsFinalQuestionOpen)
                FinalQuestion = left == 1 ? FinalTopics.First(t => !t.IsStruck).Question : new Question();
            NotifyFinal();
        }

        private void NotifyFinal()
        {
            OnPropertyChanged(nameof(HasFinalTopics));
            OnPropertyChanged(nameof(FinalTopicsLeft));
            OnPropertyChanged(nameof(CanOpenFinal));
            OnPropertyChanged(nameof(CanStrike));
            OnPropertyChanged(nameof(StrikeTurn));
            OnPropertyChanged(nameof(StrikeHint));
            StrikeTopicCommand?.RaiseCanExecuteChanged();
            UndoStrikeCommand?.RaiseCanExecuteChanged();
            OpenFinalQuestionCommand?.RaiseCanExecuteChanged();
            NotifyPhaseNavigation();
        }
    }
}
