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

        /// <summary>Whose turn it is and what is struck; the topics above only show it.</summary>
        private readonly FinalStrikes _strikes = new();

        private List<int> Scores => Players.Select(p => p.Score).ToList();

        public bool HasFinalTopics => _strikes.HasTopics;
        public bool IsFinalStrikePhase => GamePhase == (int)GamePhaseEnum.FinalRound;
        public int FinalTopicsLeft => _strikes.Left;
        public bool CanOpenFinal => _strikes.CanOpen;
        public bool CanStrike => _strikes.CanStrike;

        /// <summary>Whose turn it is to strike.</summary>
        public Player StrikeTurn => _strikes.Turn(Scores) is { } player ? Players[player] : null;

        public string StrikeHint =>
            !HasFinalTopics ? "The final has no topics."
            : _strikes.IsOpened ? $"The final: {FinalTopics.FirstOrDefault(t => !t.IsStruck)?.Name}"
            : CanOpenFinal ? $"The final: {FinalTopics.First(t => !t.IsStruck).Name}. Open it."
            : $"Strikes out: {StrikeTurn?.Name}";

        public RelayCommand StrikeTopicCommand { get; private set; }
        public RelayCommand UndoStrikeCommand { get; private set; }
        public RelayCommand OpenFinalQuestionCommand { get; private set; }

        private void InitFinalCommands()
        {
            StrikeTopicCommand = new RelayCommand(o => { if (o is FinalTopic t) StrikeTopic(t.TopicOrder); }, o => CanStrike && o is FinalTopic { IsStruck: false });
            UndoStrikeCommand = new RelayCommand(_ => UndoStrike(), _ => _strikes.CanUndo);
            OpenFinalQuestionCommand = new RelayCommand(_ => OpenFinalQuestion(), _ => CanOpenFinal);
        }

        /// <summary>A new game (another session loaded): every topic back, nothing opened.</summary>
        public void ResetFinal()
        {
            _strikes.Reset();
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
            FinalTopics.Clear();
            foreach (var q in finals.OrderBy(q => q.TopicOrder)) FinalTopics.Add(new FinalTopic(q));
            _strikes.SetTopics(FinalTopics.Select(t => t.TopicOrder).ToList(), FinalTopics.FirstOrDefault(t => !t.Question.NotYetAsked)?.TopicOrder);
            AfterStrikes();
        }

        /// <summary>The host clicks the topic a player named: struck out on the player whose turn it is.</summary>
        public void StrikeTopic(int topicOrder)
        {
            if (!_strikes.Strike(topicOrder, Scores)) return;
            AfterStrikes();
            var topic = FinalTopics.First(t => t.TopicOrder == topicOrder);
            Log($"Final: {topic.StruckBy} struck {topic.Name}");
        }

        /// <summary>The last strike back (a wrong click); not after the final was opened.</summary>
        public void UndoStrike()
        {
            if (_strikes.Undo() is not { } topicOrder) return;
            AfterStrikes();
            Log($"Final: {FinalTopics.First(t => t.TopicOrder == topicOrder).Name} back");
        }

        /// <summary>One topic left: its question is the final; the first opening marks its cell played.</summary>
        public void OpenFinalQuestion()
        {
            if (!CanOpenFinal) return;
            var topic = FinalTopics.First(t => t.IsLast);
            FinalQuestion = topic.Question;
            if (_strikes.Open())
            {
                topic.Question.NotYetAsked = false;
                OnCellOpened(topic.Question);
                Log($"Final: {topic.Name} opened");
                NotifyFinal();
            }
            EnterFinalQuestion();
        }

        private void AfterStrikes()
        {
            foreach (var t in FinalTopics)
            {
                t.IsStruck = _strikes.IsStruck(t.TopicOrder);
                t.StruckBy = _strikes.StruckBy(t.TopicOrder) is { } player ? Players[player].Name : null;
                t.IsLast = t.TopicOrder == _strikes.Last;
            }
            if (!IsFinalQuestionOpen) FinalQuestion = FinalTopics.FirstOrDefault(t => t.IsLast)?.Question ?? new Question();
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
