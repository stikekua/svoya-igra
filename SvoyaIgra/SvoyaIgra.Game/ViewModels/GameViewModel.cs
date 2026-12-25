using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Game.Views;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Linq;
using System.Windows.Controls;
using System.IO;
using SvoyaIgra.WebSocketProvider.Client;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.MultimediaProvider.Helpers;
using SvoyaIgra.MultimediaProvider.Services;
using System.Windows.Media;
using SvoyaIgra.Shared.Entities;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Game.Helpers;
using Topic = SvoyaIgra.Game.Metadata.Topic;
using Question = SvoyaIgra.Game.Metadata.Question;
using System.Media;
using SvoyaIgra.Game.Views.Questions;
using SvoyaIgra.Game.Services;
using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.Dal.Services;

namespace SvoyaIgra.Game.ViewModels
{
    public partial class GameViewModel : ViewModelBase
    {
        public WindowLocator WindowLocator { get; set; }
        private readonly IMultimediaService _multimediaService;

        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

        #region Properties

        #region Buttons

        #region WS

        public WebSocketClientProvider WebSocketClient { get; set; }

        string _buttonServerAddress = "ws://localhost:81"; 
        public string ButtonServerAddress
        {
            get { return _buttonServerAddress; }
            set
            {
                if (_buttonServerAddress != value)
                {
                    _buttonServerAddress = value;
                    OnPropertyChanged(nameof(ButtonServerAddress));
                }
            }
        }
        
        ObservableCollection<string> _wsLogOC = new ObservableCollection<string>();
        public ObservableCollection<string> WsLogOC
        {
            get { return _wsLogOC; }
            set
            {
                if (_wsLogOC != value)
                {
                    _wsLogOC = value;
                    OnPropertyChanged(nameof(WsLogOC));
                    OnPropertyChanged(nameof(WsLogSelectedIndex));
                }
            }
        }

        public int WsLogSelectedIndex =>  WsLogOC.Count > 0 ? WsLogOC.Count - 1 : -1;

        private string _buttonsConnectionStatus = BtnsConnectionStatus.Unknown;
        public string ButtonsConnectionStatus
        {
            get { return _buttonsConnectionStatus; }
            set
            {
                if (_buttonsConnectionStatus != value)
                {
                    _buttonsConnectionStatus = value;
                    OnPropertyChanged(nameof(ButtonsConnectionStatus));
                    OnPropertyChanged(nameof(IsButtonsConnected));
                }
            }
        }

        string _buttonsMessageText = ButtonMessageDecoder.EmptyMessage;
        public string ButtonsMessageText
        {
            get { return _buttonsMessageText; }
            set
            {
                if (_buttonsMessageText != value)
                {
                    _buttonsMessageText = value;
                    OnPropertyChanged(nameof(ButtonsMessageText));

                    if (IsButtonTestRunning)
                    {
                        // The test only shows the queue: nobody is selected, whatever the selection mode.
                        UpdateAnswerQueue();
                    }
                    else if (PlayerSelectionMode==PlayerSelectionModeEnum.Auto && !IsSpecialQuestionOpen && !IsChoiceDecided) // the host chooses who plays; nobody plays any more
                    {
                        SelectPlayerMethod((int)ButtonMessageDecoder.GetSelectedPlayerIndex(ButtonsMessageText, Players.Count));
                        PlayerInQueueDetector(ButtonsMessageText);
                        UpdateAnswerQueue();
                    }
                }
            }
        }

        public bool IsButtonsConnected => ButtonsConnectionStatus == BtnsConnectionStatus.Connected;

        public RelayCommand ConnectButtonsServerCommand { get; set; }
        public RelayCommand DisconnectButtonsServerCommand { get; set; }
        public RelayCommand RequestNextPlayerCommand { get; set; }
        public RelayCommand ResetButtonsStateCommand { get; set; }
        public RelayCommand ClearWsLogCommand { get; set; }
        #endregion
        
        PlayerSelectionModeEnum _playerSelectionMode = PlayerSelectionModeEnum.Auto;
        public PlayerSelectionModeEnum PlayerSelectionMode
        {
            get { return _playerSelectionMode; }
            set
            {
                if (_playerSelectionMode != value)
                {
                    _playerSelectionMode = value;
                    OnPropertyChanged(nameof(PlayerSelectionMode));
                    OnPropertyChanged(nameof(IsManualSelection));

                    if (_playerSelectionMode == PlayerSelectionModeEnum.Manual)
                    {
                        ButtonsMessageText = ButtonMessageDecoder.EmptyMessage;
                        SelectPlayerMethod(-1);
                    }

                }
            }
        }

        #region Buttons control

        bool _readyToCollectAnswers = false;
        public bool ReadyToCollectAnswers
        {
            get { return _readyToCollectAnswers; }
            set
            {
                if (_readyToCollectAnswers != value)
                {
                    _readyToCollectAnswers = value;
                    OnPropertyChanged(nameof(ReadyToCollectAnswers));
                    if (value && ButtonsConnectionStatus == BtnsConnectionStatus.Connected) ResetButtonsStateMethod(null);
                }
            }
        }
        
        #endregion

        public RelayCommand SetReadyForAnswersCommand { get; set; }
        #endregion                

        #region Cockpit window control

        public RelayCommand CloseAppCommand { get; set; }
        
        #endregion

        #region PlayScreen

        PlayScreenWindow _playScreenWindow;
        public PlayScreenWindow PlayScreenWindow 
        { 
            get { return _playScreenWindow; }
            set
            {
                if (_playScreenWindow!=value)
                {
                    _playScreenWindow = value;
                    OnPropertyChanged(nameof(PlayScreenWindow));
                    OnPropertyChanged(nameof(PlayScreenRunning));
                }
            }
        }

        private WindowState _playScreenWindowState = WindowState.Normal;
        public WindowState PlayScreenWindowState
        {
            get { return _playScreenWindowState; }
            set
            {
                if (_playScreenWindowState != value)
                {
                    _playScreenWindowState = value;
                    OnPropertyChanged(nameof(PlayScreenWindowState));
                }
            }
        }
        
        public bool PlayScreenRunning => PlayScreenWindow != null;

        bool _playScreenLocked;
        public bool PlayScreenLocked
        {
            get { return _playScreenLocked; }
            set
            {
                if (_playScreenLocked != value)
                {
                    _playScreenLocked = value;
                    OnPropertyChanged(nameof(PlayScreenLocked));
                    LockPresentScreenMethod(value);
                }
            }
        }
        
        public RelayCommand OpenPresentScreenCommand { get; set; } 
        public RelayCommand ClosePresentScreenCommand { get; set; } 
        public RelayCommand ChangeGamePhaseCommand { get; set; }
        
        #endregion

        #region Game phase

        private int _gamePhase = (int)GamePhaseEnum.PreGame;
        public int GamePhase
        {
            get { return _gamePhase; }
            set
            {
                if (_gamePhase == (int)GamePhaseEnum.FirstRound || _gamePhase == (int)GamePhaseEnum.SecondRound || _gamePhase == (int)GamePhaseEnum.ThirdRound)
                    ActualRoundGamePhase = _gamePhase;

                if (_gamePhase != value)
                {
                    _gamePhase = value;
                    _resultsRound = (GamePhaseEnum)value switch
                    {
                        GamePhaseEnum.FirstRound => 1,
                        GamePhaseEnum.SecondRound => 2,
                        GamePhaseEnum.ThirdRound => 3,
                        GamePhaseEnum.FinalRoundIntro or GamePhaseEnum.FinalRound => GameResultsFile.FinalRound,
                        _ => _resultsRound,
                    };
                    if (value != (int)GamePhaseEnum.Results) IsHistoryShown = false;
                    else OnGameFinished();
                    OnPropertyChanged(nameof(GamePhase));
                    OnPropertyChanged(nameof(IsIntroOnScreen));
                    OnPropertyChanged(nameof(IsQuestion));
                    OnPropertyChanged(nameof(IsQuestionPanelShown));
                    OnPropertyChanged(nameof(CanStartButtonTest));
                    NotifyPhaseNavigation();
                    NotifyLayout();
                    if (value != (int)GamePhaseEnum.Question) Log($"Phase: {PhaseName((GamePhaseEnum)value)}");
                    if (value != (int)GamePhaseEnum.PreGame && !_isGameStarted)
                    {
                        _isGameStarted = true;
                        OnGameStarted();
                        OnPropertyChanged(nameof(IsGameStarted));
                    }
                    if (IsQuestion) IsSetupOverlayShown = false;
                    else { HideQuestionIntro(); StopQuestionTimer(); RestoreSettingsAfterFinal(); }

                    StopAllMedia();
                    GamePhaseUpdate();
                }
            }
        }
        public bool IsIntroOnScreen
        {
            get {
                return (GamePhase == (int)GamePhaseEnum.GameIntro)
                       || (GamePhase == (int)GamePhaseEnum.FirstRoundIntro)
                       || (GamePhase == (int)GamePhaseEnum.SecondRoundIntro)
                       || (GamePhase == (int)GamePhaseEnum.ThirdRoundIntro)
                       || (GamePhase == (int)GamePhaseEnum.FinalRoundIntro);
            }
        }

        private int _actualRoundGamePhase = 0;
        public int ActualRoundGamePhase
        {
            get { return _actualRoundGamePhase; }
            set
            {
                if (_actualRoundGamePhase != value)
                {
                    _actualRoundGamePhase = value;
                    OnPropertyChanged(nameof(ActualRoundGamePhase));
                }
            }
        }
        #endregion

        #region Game log

        const int GameLogLimit = 500;

        /// <summary>Everything that happened in the game, newest first; also appended to the game's .log.txt file.</summary>
        public ObservableCollection<GameLogEntry> GameLog { get; } = new();

        string _lastLoggedQueue = "";

        private void Log(string text, int? player = null)
        {
            var entry = player is { } p && p >= 0 && p < Players.Count
                ? new GameLogEntry(DateTime.Now, text, Players[p].Name, Players[p].ColorCode)
                : new GameLogEntry(DateTime.Now, text);
            _dispatcher.Invoke(() =>
            {
                GameLog.Insert(0, entry);
                while (GameLog.Count > GameLogLimit) GameLog.RemoveAt(GameLog.Count - 1);
            });
            _results.AppendLog(entry.At, entry.PlayerName, entry.Text);
        }

        #endregion

        #region Score correction

        bool _isScoreCorrectionShown;
        public bool IsScoreCorrectionShown
        {
            get => _isScoreCorrectionShown;
            private set
            {
                if (_isScoreCorrectionShown == value) return;
                _isScoreCorrectionShown = value;
                OnPropertyChanged(nameof(IsScoreCorrectionShown));
            }
        }

        /// <summary>Not over the Setup overlay, the button test or the question panel (its Q / E / C keys).</summary>
        public bool CanShowScoreCorrection => IsGameStarted && !IsSetupOverlayShown && !IsButtonTestRunning && !IsQuestionPanelShown;

        int _correctionPlayerIndex = -1;
        public int CorrectionPlayerIndex
        {
            get => _correctionPlayerIndex;
            set
            {
                if (_correctionPlayerIndex == value) return;
                _correctionPlayerIndex = value;
                OnPropertyChanged(nameof(CorrectionPlayerIndex));
                OnPropertyChanged(nameof(CorrectionPreview));
            }
        }

        int _correctionAmount;
        public int CorrectionAmount
        {
            get => _correctionAmount;
            set
            {
                if (_correctionAmount == value) return;
                _correctionAmount = Math.Max(0, value);
                OnPropertyChanged(nameof(CorrectionAmount));
                OnPropertyChanged(nameof(CorrectionPreview));
            }
        }

        /// <summary>Prices of the round board in play (or the last one played); the first round's before any.</summary>
        public IReadOnlyList<int> CorrectionQuickAmounts =>
            ((CurrentRoundQuestions?.Count > 0 ? CurrentRoundQuestions : AllRoundsQuestions.FirstOrDefault())?.FirstOrDefault()?.Questions
                ?.Select(q => q.Price).ToList()) ?? [];

        public string CorrectionPreview =>
            CorrectionPlayerIndex < 0 || CorrectionPlayerIndex >= Players.Count ? "Choose a player"
            : $"{Players[CorrectionPlayerIndex].Name}: + {Players[CorrectionPlayerIndex].Score} → {Players[CorrectionPlayerIndex].Score + CorrectionAmount}"
              + $"   − {Players[CorrectionPlayerIndex].Score} → {Players[CorrectionPlayerIndex].Score - CorrectionAmount}";

        public RelayCommand ShowScoreCorrectionCommand { get; set; }
        public RelayCommand HideScoreCorrectionCommand { get; set; }
        public RelayCommand SelectCorrectionPlayerCommand { get; set; }
        public RelayCommand SetCorrectionAmountCommand { get; set; }
        public RelayCommand ApplyCorrectionCommand { get; set; }

        private void ShowScoreCorrectionMethod(object obj)
        {
            if (!CanShowScoreCorrection) return;
            CorrectionPlayerIndex = -1;
            OnPropertyChanged(nameof(CorrectionQuickAmounts));
            OnPropertyChanged(nameof(CorrectionPreview));
            IsScoreCorrectionShown = true;
        }

        /// <summary>Changes only the score: selection, mode, queue and buttons stay. Recorded as a correction (no question).</summary>
        private void ApplyCorrectionMethod(object obj)
        {
            if (CorrectionPlayerIndex < 0 || CorrectionAmount <= 0) return;
            var delta = (string)obj == "-" ? -CorrectionAmount : CorrectionAmount;
            Players[CorrectionPlayerIndex].Score += delta;
            OnPropertyChanged(nameof(Players));
            RecordScoreChange(CorrectionPlayerIndex, delta, null, " correction");
            OnPropertyChanged(nameof(CorrectionPreview));
            // In the final: rows not scored yet follow the corrected score (who plays, the highest bet).
            foreach (var row in FinalBets.Where(r => !r.IsLocked))
            {
                row.Score = Players[row.PlayerIndex].Score;
                row.IsPlaying = row.Score > 0;
            }
        }

        #endregion

        #region Final bets

        /// <summary>The final's bets table, rebuilt each time the final opens.</summary>
        public ObservableCollection<FinalBetRow> FinalBets { get; } = new();

        /// <summary>Players whose bet of 0 was applied: nothing recorded, but the row stays locked.</summary>
        readonly HashSet<int> _finalZeroBets = new();

        public RelayCommand FinalBetCorrectCommand { get; set; }
        public RelayCommand FinalBetWrongCommand { get; set; }

        /// <summary>Not before the question was shown: during the bets ✓ and ✗ would only be a wrong click.</summary>
        private bool CanApplyFinalBet(object obj) =>
            FinalStage != FinalStage.Bets && obj is FinalBetRow { IsPlaying: true, IsLocked: false, IsBetValid: true };

        /// <summary>
        /// The final's topic on the play screen, then its steps (<see cref="FinalStage"/>): manual selection, no auto close.
        /// Opened again, it goes on with the question if that was already shown.
        /// </summary>
        private void EnterFinalQuestion()
        {
            CurrentQuestion = FinalQuestion;
            BuildFinalBets();
            _settingsBeforeFinal ??= (PlayerSelectionMode, AutoCloseuestionOnPositiveAnswer, AutoNextPLayerOnNegativeAnswer);
            AutoCloseuestionOnPositiveAnswer = false;
            AutoNextPLayerOnNegativeAnswer = false;
            PlayerSelectionMode = PlayerSelectionModeEnum.Manual;
            GamePhase = (int)GamePhaseEnum.Question;
            FinalStage = FinalStage == FinalStage.Bets ? FinalStage.Bets : FinalStage.Question;
        }

        (PlayerSelectionModeEnum Mode, bool AutoClose, bool AutoNext)? _settingsBeforeFinal;

        /// <summary>Leaving the final brings back the host's selection mode, auto close and auto next for the rounds.</summary>
        private void RestoreSettingsAfterFinal()
        {
            if (_settingsBeforeFinal is not { } before) return;
            _settingsBeforeFinal = null;
            PlayerSelectionMode = before.Mode;
            AutoCloseuestionOnPositiveAnswer = before.AutoClose;
            AutoNextPLayerOnNegativeAnswer = before.AutoNext;
        }

        /// <summary>Rows locked from the results file (a final Score with the question), so a reload keeps them locked.</summary>
        private void BuildFinalBets()
        {
            if (_results.Current?.SessionId != _finalBetsSession)
            {
                _finalZeroBets.Clear();
                _finalBetsSession = _results.Current?.SessionId;
            }
            var typed = FinalBets.Where(r => !r.IsLocked).ToDictionary(r => r.PlayerIndex, r => r.Bet); // Back and Next keep them
            FinalBets.Clear();
            for (var i = 0; i < Players.Count; i++)
            {
                var index = i;
                var recorded = _results.Current?.Events.Any(e => e.Kind == ResultsEventKind.Score
                    && e.Round == GameResultsFile.FinalRound && e.Question != null && e.Player == index) == true;
                var row = new FinalBetRow(i, Players[i].Name, Players[i].ColorCode, Players[i].Score, recorded || _finalZeroBets.Contains(i));
                if (!row.IsLocked && typed.TryGetValue(i, out var bet)) row.Bet = bet;
                row.PropertyChanged += (_, _) => OnPropertyChanged(nameof(FinalHint)); // who has no bet yet
                FinalBets.Add(row);
            }
        }

        Guid? _finalBetsSession;

        private void ApplyFinalBet(object obj, int sign)
        {
            if (!CanApplyFinalBet(obj)) return;
            var row = (FinalBetRow)obj;
            var delta = sign * row.Bet;
            if (delta == 0) _finalZeroBets.Add(row.PlayerIndex);
            else
            {
                Players[row.PlayerIndex].Score += delta;
                OnPropertyChanged(nameof(Players));
                RecordScoreChange(row.PlayerIndex, delta, ResultsQuestionOf(FinalQuestion), " final");
            }
            var after = Players[row.PlayerIndex].Score;
            row.IsLocked = true;
            row.ResultText = $"{(delta < 0 ? "−" : "+")}{row.Bet} → {after}";
            row.Score = after;
        }

        #endregion

        #region Cockpit layout by phase

        /// <summary>A round board or a question opened from it (not the final): board, lamps, Standard control.</summary>
        public bool IsRoundBoardPhase =>
            GamePhase is (int)GamePhaseEnum.FirstRound or (int)GamePhaseEnum.SecondRound or (int)GamePhaseEnum.ThirdRound
            || (IsQuestion && !IsFinalQuestionOpen);

        /// <summary>Intros, topics preview and results: the cockpit only shows them.</summary>
        public bool IsDisplayOnlyPhase =>
            IsIntroOnScreen || GamePhase is (int)GamePhaseEnum.TopicsPreview or (int)GamePhaseEnum.Results;

        /// <summary>Not in the final: its steps show the question and the answer.</summary>
        public bool ShowOptionsBlock => IsChoiceQuestionOpen && !IsFinalQuestionOpen;
        public bool ShowPictureSeriesBlock => IsQuestion && IsPictureSeriesQuestion;
        public bool ShowMusicBlock => IsQuestion && IsMusicQuestion;
        public bool ShowVideoBlock => IsQuestion && IsVideoQuestion;

        /// <summary>A lamp of the queue: a player in press order, or an empty place.</summary>
        public sealed record QueueSlot(string Label, string ColorCode, bool IsCurrent, bool IsEmpty);

        /// <summary>A lamp per player: the queue in press order, then empty places.</summary>
        public IReadOnlyList<QueueSlot> QueueSlots =>
            Enumerable.Range(0, Players.Count).Select(i => i < AnswerQueue.Count
                    ? new QueueSlot($"{AnswerQueue[i].Position}. {AnswerQueue[i].Name}", AnswerQueue[i].ColorCode, AnswerQueue[i].IsCurrent, false)
                    : new QueueSlot("—", "#D4D4D8", false, true))
                .ToList();

        private void NotifyLayout()
        {
            OnPropertyChanged(nameof(IsRoundBoardPhase));
            OnPropertyChanged(nameof(IsDisplayOnlyPhase));
            OnPropertyChanged(nameof(ShowPictureSeriesBlock));
            OnPropertyChanged(nameof(ShowMusicBlock));
            OnPropertyChanged(nameof(ShowVideoBlock));
            NotifyAnswer();
            OnPropertyChanged(nameof(ShowOptionsBlock));
            NotifySpecial();
            NotifyChoice();
            NotifyFinalSteps();
        }

        #endregion

        #region Question timer

        int _questionTimerSeconds = 20;
        /// <summary>How long the players have from Ready (RCA); set in the setup (5–300 s).</summary>
        public int QuestionTimerSeconds
        {
            get => _questionTimerSeconds;
            set
            {
                var clamped = Math.Clamp(value, 5, 300);
                if (_questionTimerSeconds == clamped) return;
                _questionTimerSeconds = clamped;
                OnPropertyChanged(nameof(QuestionTimerSeconds));
            }
        }

        bool _isQuestionTimerRunning;
        public bool IsQuestionTimerRunning
        {
            get => _isQuestionTimerRunning;
            private set
            {
                if (_isQuestionTimerRunning == value) return;
                _isQuestionTimerRunning = value;
                OnPropertyChanged(nameof(IsQuestionTimerRunning));
                OnPropertyChanged(nameof(FinalHint));
            }
        }

        double _questionTimeFraction = 1;
        /// <summary>Time left as a share of the whole: 1 when the question shows, 0 when time is up.</summary>
        public double QuestionTimeFraction
        {
            get => _questionTimeFraction;
            private set
            {
                _questionTimeFraction = value;
                OnPropertyChanged(nameof(QuestionTimeFraction));
                OnPropertyChanged(nameof(QuestionTimeLeft));
                OnPropertyChanged(nameof(QuestionTimerColor));
            }
        }

        public int QuestionTimeLeft => (int)Math.Ceiling(QuestionTimeFraction * _runningTimerSeconds);

        public string QuestionTimerColor =>
            QuestionTimeFraction > 0.5 ? "#22C55E" : QuestionTimeFraction > 0.2 ? "#F59E0B" : "#EF4444";

        DispatcherTimer _questionTimer;
        readonly System.Diagnostics.Stopwatch _questionTimerClock = new();
        int _runningTimerSeconds = 20;
        /// <summary>The timer of the open question has started: it runs once per question, from the first Ready (RCA).</summary>
        bool _questionTimerUsed;

        /// <summary>Starts on the first Ready (RCA) of a round question; a later Ready keeps it running, after time is up nothing. The final has its own time.</summary>
        private void StartQuestionTimer()
        {
            if (!IsQuestion || IsFinalQuestionOpen || _questionTimerUsed) return;
            _questionTimerUsed = true;
            NotifyReadingCue();
            RunTimer(QuestionTimerSeconds);
        }

        private void RunTimer(int seconds)
        {
            _runningTimerSeconds = seconds;
            QuestionTimeFraction = 1;
            _questionTimerClock.Restart();
            _questionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _questionTimer.Tick += (_, _) =>
            {
                var left = 1 - _questionTimerClock.Elapsed.TotalSeconds / _runningTimerSeconds;
                if (left > 0) { QuestionTimeFraction = left; return; }
                StopQuestionTimer();
                QuestionTimeFraction = 0;
                Log($"Time is up: {CurrentQuestion?.TopicName} {CurrentQuestion?.Price}");
            };
            _questionTimer.Start();
            IsQuestionTimerRunning = true;
        }

        private void StopQuestionTimer()
        {
            _questionTimer?.Stop();
            _questionTimer = null;
            _questionTimerClock.Stop();
            IsQuestionTimerRunning = false;
        }

        #endregion

        #region Phase navigation

        /// <summary>Order of Back / Next. PreGame is not in it: after Start the setup is the Setup overlay.</summary>
        public static IReadOnlyList<GamePhaseEnum> PhaseOrder { get; } =
        [
            GamePhaseEnum.GameIntro, GamePhaseEnum.TopicsPreview,
            GamePhaseEnum.FirstRoundIntro, GamePhaseEnum.FirstRound,
            GamePhaseEnum.SecondRoundIntro, GamePhaseEnum.SecondRound,
            GamePhaseEnum.ThirdRoundIntro, GamePhaseEnum.ThirdRound,
            GamePhaseEnum.FinalRoundIntro, GamePhaseEnum.FinalRound, GamePhaseEnum.Results,
        ];

        /// <summary>Phase names as on the cockpit's phase radio buttons.</summary>
        public static string PhaseName(GamePhaseEnum phase) => phase switch
        {
            GamePhaseEnum.PreGame => "PreGame",
            GamePhaseEnum.GameIntro => "Game Intro",
            GamePhaseEnum.TopicsPreview => "Topics preview",
            GamePhaseEnum.FirstRoundIntro => "1st round Intro",
            GamePhaseEnum.FirstRound => "1st round",
            GamePhaseEnum.SecondRoundIntro => "2nd round Intro",
            GamePhaseEnum.SecondRound => "2nd round",
            GamePhaseEnum.ThirdRoundIntro => "3rd round Intro",
            GamePhaseEnum.ThirdRound => "3rd round",
            GamePhaseEnum.FinalRoundIntro => "Final round Intro",
            GamePhaseEnum.FinalRound => "Final round",
            GamePhaseEnum.Results => "Results",
            _ => phase.ToString(),
        };

        public bool HasFinalQuestion => !string.IsNullOrWhiteSpace(FinalQuestion?.QuestionText);

        /// <summary>The final is the Question phase with the final question (FinalRound switches to Question at once).</summary>
        public bool IsFinalQuestionOpen => IsQuestion && _resultsRound == GameResultsFile.FinalRound;

        /// <summary>The phase whose radio button is checked: a round question keeps its round checked, the final its own.</summary>
        public int CheckedPhase =>
            IsFinalQuestionOpen ? (int)GamePhaseEnum.FinalRound
            : IsQuestion ? ActualRoundGamePhase
            : GamePhase;

        public GamePhaseEnum? NextPhase => StepPhase(+1);
        public GamePhaseEnum? BackPhase => StepPhase(-1);
        public string NextPhaseLabel =>
            IsFinalStrikePhase && NextPhase == GamePhaseEnum.Question ? "Next: Final question ▶"
            : NextPhase is { } p ? $"Next: {PhaseName(p)} ▶" : "Next ▶";
        public string BackPhaseLabel => BackPhase is { } p ? $"◀ Back: {PhaseName(p)}" : "◀ Back";

        public RelayCommand NextPhaseCommand { get; set; }
        public RelayCommand BackPhaseCommand { get; set; }

        private GamePhaseEnum? StepPhase(int direction)
        {
            if (IsFinalQuestionOpen) return direction > 0 ? GamePhaseEnum.Results : GamePhaseEnum.FinalRound;
            if (IsQuestion) return null; // close the round question first
            // Strikes first: Next opens the final question once one topic is left.
            if (IsFinalStrikePhase) return direction > 0 ? (CanOpenFinal ? GamePhaseEnum.Question : null) : GamePhaseEnum.FinalRoundIntro;
            var order = (IList<GamePhaseEnum>)PhaseOrder;
            var i = order.IndexOf((GamePhaseEnum)GamePhase);
            if (i < 0) return null;
            for (i += direction; i >= 0 && i < order.Count; i += direction)
            {
                if (order[i] == GamePhaseEnum.FinalRound && !HasFinalTopics) continue; // no empty final on the play screen
                return order[i];
            }
            return null;
        }

        private void NotifyPhaseNavigation()
        {
            OnPropertyChanged(nameof(IsFinalQuestionOpen));
            OnPropertyChanged(nameof(IsFinalStrikePhase));
            OnPropertyChanged(nameof(CheckedPhase));
            OnPropertyChanged(nameof(NextPhase));
            OnPropertyChanged(nameof(BackPhase));
            OnPropertyChanged(nameof(NextPhaseLabel));
            OnPropertyChanged(nameof(BackPhaseLabel));
        }

        private void NextPhaseMethod(object obj)
        {
            if (NextPhase is not { } next) return;
            if (IsFinalStrikePhase)
            {
                OpenFinalQuestion();
                return;
            }
            ChangeGamePhaseMethod(next);
        }

        private void BackPhaseMethod(object obj)
        {
            if (BackPhase is { } back) ChangeGamePhaseMethod(back);
        }

        #endregion

        #region Questions

        private ObservableCollection<ObservableCollection<Topic>> _allRoundsQuestions { get; set; } = new ObservableCollection<ObservableCollection<Topic>>();
        public ObservableCollection<ObservableCollection<Topic>> AllRoundsQuestions
        {
            get { return _allRoundsQuestions; }
            set
            {
                if (_allRoundsQuestions != value)
                {
                    _allRoundsQuestions = value;
                    OnPropertyChanged(nameof(AllRoundsQuestions));
                    OnPropertyChanged(nameof(QuestionsArePrepared));
                }
            }
        }


        private ObservableCollection<Topic> _currentRoundQuestions;
        public ObservableCollection<Topic> CurrentRoundQuestions
        {
            get { return _currentRoundQuestions; }
            set
            {
                if (_currentRoundQuestions != value)
                {
                    _currentRoundQuestions = value;
                    OnPropertyChanged(nameof(CurrentRoundQuestions));
                }
            }
        }

        public bool QuestionsArePrepared => AllRoundsQuestions.Count > 0;

        private Question _currentQuestion = new Question();
        public Question CurrentQuestion 
        {   
            get {  return _currentQuestion; }
            set 
            {
                if (_currentQuestion!=value)
                {                    
                    _currentQuestion = value;
                    OnPropertyChanged(nameof(CurrentQuestion));
                    OnPropertyChanged(nameof(SpecialIntroTopics));
                    OnPropertyChanged(nameof(IsPictureQuestion));
                    OnPropertyChanged(nameof(IsPictureSeriesQuestion));
                    OnPropertyChanged(nameof(IsMusicQuestion));
                    OnPropertyChanged(nameof(IsVideoQuestion));
                    OnPropertyChanged(nameof(IsMediaQuestion));
                    NotifyLayout();
                }
            }
        }
        public bool IsQuestion => GamePhase == (int)GamePhaseEnum.Question;

        public sealed record SpecialIntroTopic(string Name, bool IsOpen);

        /// <summary>
        /// The column of topics beside the pictogram of a special question, in the rows of the board: an auction shows its
        /// topic, a cat shows none (its real topic is the surprise).
        /// </summary>
        public IReadOnlyList<SpecialIntroTopic> SpecialIntroTopics =>
            (CurrentRoundQuestions ?? []).Select(t =>
            {
                var open = CurrentQuestion.SpecialityType == SpecialityTypesEnum.Auction && t.Questions.Contains(CurrentQuestion);
                return new SpecialIntroTopic(open ? t.Name : "", open);
            }).ToList();

        public bool IsPictureQuestion => CurrentQuestion.QuestionType == QuestionTypeEnum.Picture;
        public bool IsPictureSeriesQuestion => CurrentQuestion.QuestionType == QuestionTypeEnum.PictureSeries;
        /// <summary>The play screen shows a picture question now: not its topic and price, a special intro or the final's topic.</summary>
        public bool IsPictureOnScreen =>
            IsQuestion && (IsPictureQuestion || IsPictureSeriesQuestion) && !IsQuestionIntroShown && !IsFinalPanelShown && !IsAnswerScreenShown
            && !(CurrentQuestion.IsSpecial && CurrentQuestion.SpecialIntroWasNotPlayed);
        public bool IsMusicQuestion => CurrentQuestion.QuestionType == QuestionTypeEnum.Musical;
        public bool IsVideoQuestion => CurrentQuestion.QuestionType == QuestionTypeEnum.Video;
        public bool IsMediaQuestion => IsMusicQuestion || IsVideoQuestion;


        private Question _finalQuestion = new Question();
        public Question FinalQuestion
        {
            get { return _finalQuestion; }
            set
            {
                if (_finalQuestion != value)
                {
                    _finalQuestion = value;
                    OnPropertyChanged(nameof(FinalQuestion));
                    if (GamePhase == (int)GamePhaseEnum.FinalRoundIntro) CurrentQuestion = value; // loaded during its intro
                    OnPropertyChanged(nameof(HasFinalQuestion));
                    NotifyPhaseNavigation();
                }
            }
        }

        private ImageSource _imageSourceQuestion;
        public ImageSource ImageSourceQuestion
        {
            get { return _imageSourceQuestion; }
            set
            {
                if (_imageSourceQuestion != value)
                {
                    _imageSourceQuestion = value;
                    OnPropertyChanged(nameof(ImageSourceQuestion));
                }
            }
        }

        private ObservableCollection<BitmapImage> _pictureSeriesBitmaps;
        public ObservableCollection<BitmapImage> PictureSeriesBitmaps
        {
            get { return _pictureSeriesBitmaps; }
            set
            {
                if (_pictureSeriesBitmaps != value)
                {
                    _pictureSeriesBitmaps = value;
                    OnPropertyChanged(nameof(PictureSeriesBitmaps));
                    OnPropertyChanged(nameof(CurrentInPictureSeries));
                }
            }
        }

        private int _pictureSeriesIndex;

        private BitmapImage? _currentInPictureSeries;
        public BitmapImage? CurrentInPictureSeries
        {
            get { return _currentInPictureSeries; }
            set
            {
                if (_currentInPictureSeries != value)
                {
                    _currentInPictureSeries = value;
                    OnPropertyChanged(nameof(CurrentInPictureSeries));
                    OnPropertyChanged(nameof(IsPictureSeries));
                    OnPropertyChanged(nameof(IsPictureSeriesEnd));
                }
            }
        }

        public bool IsPictureSeries => CurrentInPictureSeries != null;
        public bool IsPictureSeriesEnd => CurrentInPictureSeries == null;

        private MediaElement _musicQuestionMediaElement;
        public MediaElement MusicQuestionMediaElement
        {
            get { return _musicQuestionMediaElement; }
            set
            {
                if (_musicQuestionMediaElement != value)
                {
                    _musicQuestionMediaElement = value;
                    OnPropertyChanged(nameof(MusicQuestionMediaElement));
                }
            }
        }

        private MediaElement _videoQuestionMediaElement;
        public MediaElement VideoQuestionMediaElement
        {
            get { return _videoQuestionMediaElement; }
            set
            {
                if (_videoQuestionMediaElement != value)
                {
                    _videoQuestionMediaElement = value;
                    OnPropertyChanged(nameof(VideoQuestionMediaElement));
                }
            }
        }

        private UserControl _currentUc;
        public UserControl CurrentUc
        {
            get { return _currentUc; }
            set
            {
                if (_currentUc != value)
                {
                    _currentUc = value;
                    OnPropertyChanged(nameof(CurrentUc));
                }
            }
        }

        SoundPlayer FinalMusicPlayer { get; set; } = new SoundPlayer();

        public RelayCommand OpenQuestionsSetupWindowCommand { get; set; }
        public RelayCommand OpenQuestionCommand { get; set; }
        public RelayCommand CloseQuestionCommand { get; set; }

        public RelayCommand ShowPictureInQustionCommand { get; set; }
        public RelayCommand NextInPictureSeriesCommand { get; set; }
        
        public RelayCommand PlayMediaInQustionCommand { get; set; }
        public RelayCommand StopMediaInQustionCommand { get; set; }

        public RelayCommand LoadMusicMediaInQustionCommand { get; set; }
        public RelayCommand LoadVideoMediaInQustionCommand { get; set; }
        public RelayCommand PlayFinalMusicCommand { get; set; }


    #endregion

        #region Players

        ObservableCollection<Player> _players = new ObservableCollection<Player>();
        public ObservableCollection<Player> Players
        {
            get { return _players; }
            set
            {
                if (_players != value)
                {
                    _players = value;
                    OnPropertyChanged(nameof(Players));
                }
            }
        }

        int _selectedPlayerIndex = -1;
        public int SelectedPlayerIndex
        {
            get  { return _selectedPlayerIndex; }
            set
            {
                if (_selectedPlayerIndex != value)
                {
                    _selectedPlayerIndex = value;
                    OnPropertyChanged(nameof(SelectedPlayerIndex));
                    OnPropertyChanged(nameof(SelectedPlayer));
                    OnPropertyChanged(nameof(IsAvailableForScoreChange));
                    OnPropertyChanged(nameof(HasAnsweringPlayer));
                    OnPropertyChanged(nameof(IsWaitingForAnswer));
                    NotifySpecial();
                    NotifyChoice();
                }
            }
        }

        public Player SelectedPlayer =>
            SelectedPlayerIndex != -1 ? Players[SelectedPlayerIndex] : new Player("None", "#a2a2a2");

        public RelayCommand SelectPlayerCommand { get; set; }

        #endregion

        #region Question panel

        public sealed record AnswerQueueEntry(int Position, string Name, string ColorCode, bool IsCurrent);

        bool _questionPanelDismissed;
        /// <summary>The cockpit overlay with only what an open question needs; not in the final.</summary>
        public bool IsQuestionPanelShown =>
            IsQuestion && !_questionPanelDismissed && _resultsRound != GameResultsFile.FinalRound;

        public bool HasAnsweringPlayer => SelectedPlayerIndex != -1;
        public bool IsWaitingForAnswer => SelectedPlayerIndex == -1;
        public bool IsManualSelection => PlayerSelectionMode == PlayerSelectionModeEnum.Manual;

        IReadOnlyList<AnswerQueueEntry> _answerQueue = [];
        /// <summary>Who pressed, in press order, from the last buttons message.</summary>
        public IReadOnlyList<AnswerQueueEntry> AnswerQueue
        {
            get { return _answerQueue; }
            private set
            {
                _answerQueue = value;
                OnPropertyChanged(nameof(AnswerQueue));
                OnPropertyChanged(nameof(QueueSlots));
            }
        }

        public RelayCommand DismissQuestionPanelCommand { get; set; }
        public RelayCommand ShowQuestionPanelCommand { get; set; }

        #endregion

        #region Question intro

        /// <summary>How long the play screen shows the topic and price before a regular question.</summary>
        int _questionIntroSeconds = 3;
        /// <summary>How long the play screen shows the topic and price before a regular question; set in the setup (0–10 s, 0 = none).</summary>
        public int QuestionIntroSeconds
        {
            get => _questionIntroSeconds;
            set
            {
                var clamped = Math.Clamp(value, 0, 10);
                if (_questionIntroSeconds == clamped) return;
                _questionIntroSeconds = clamped;
                OnPropertyChanged(nameof(QuestionIntroSeconds));
            }
        }

        bool _isQuestionIntroShown;
        /// <summary>The play screen shows the opened question's topic and price instead of the question.</summary>
        public bool IsQuestionIntroShown
        {
            get { return _isQuestionIntroShown; }
            private set
            {
                if (_isQuestionIntroShown == value) return;
                _isQuestionIntroShown = value;
                OnPropertyChanged(nameof(IsQuestionIntroShown));
                OnPropertyChanged(nameof(IsPictureOnScreen));
                NotifyReadingCue();
            }
        }

        int _questionIntroTimeLeft;
        /// <summary>Seconds until the question replaces its topic and price: the host waits with the reading.</summary>
        public int QuestionIntroTimeLeft
        {
            get => _questionIntroTimeLeft;
            private set
            {
                if (_questionIntroTimeLeft == value) return;
                _questionIntroTimeLeft = value;
                OnPropertyChanged(nameof(QuestionIntroTimeLeft));
            }
        }

        /// <summary>A regular round question: the cockpit says when to read it. A special one starts when the host closes its intro.</summary>
        public bool HasReadingCue => IsQuestion && !IsFinalQuestionOpen && CurrentQuestion?.IsSpecial == false;

        /// <summary>The question is on the play screen, and Ready was not pressed yet.</summary>
        public bool IsTimeToRead => HasReadingCue && !IsQuestionIntroShown && !_questionTimerUsed && !IsAnswerShown;

        private void NotifyReadingCue()
        {
            OnPropertyChanged(nameof(HasReadingCue));
            OnPropertyChanged(nameof(IsTimeToRead));
        }

        DispatcherTimer _questionIntroTimer;

        private void ShowQuestionIntro()
        {
            _questionIntroTimer?.Stop();
            var (seconds, clock) = (QuestionIntroSeconds, System.Diagnostics.Stopwatch.StartNew());
            QuestionIntroTimeLeft = seconds;
            IsQuestionIntroShown = true;
            _questionIntroTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _questionIntroTimer.Tick += (_, _) =>
            {
                var left = seconds - clock.Elapsed.TotalSeconds;
                if (left > 0) QuestionIntroTimeLeft = (int)Math.Ceiling(left);
                else HideQuestionIntro();
            };
            _questionIntroTimer.Start();
        }

        private void HideQuestionIntro()
        {
            _questionIntroTimer?.Stop();
            _questionIntroTimer = null;
            IsQuestionIntroShown = false;
        }

        #endregion

        #region Button test

        bool _isButtonTestRunning;
        /// <summary>
        /// Players press to check their buttons; the queue shows in both windows. A flag, not a phase:
        /// it never scores, never records results and leaves no selection or queue behind.
        /// </summary>
        public bool IsButtonTestRunning
        {
            get { return _isButtonTestRunning; }
            private set
            {
                if (_isButtonTestRunning != value)
                {
                    _isButtonTestRunning = value;
                    OnPropertyChanged(nameof(IsButtonTestRunning));
                    OnPropertyChanged(nameof(CanStartButtonTest));
                }
            }
        }

        /// <summary>Before the game and on a round board, never while a question is open.</summary>
        public bool CanStartButtonTest =>
            !IsButtonTestRunning && (GamePhaseEnum)GamePhase is GamePhaseEnum.PreGame
                or GamePhaseEnum.FirstRound or GamePhaseEnum.SecondRound or GamePhaseEnum.ThirdRound;

        public RelayCommand StartButtonTestCommand { get; set; }
        public RelayCommand ResetButtonTestCommand { get; set; }
        public RelayCommand EndButtonTestCommand { get; set; }

        #endregion

        #region Setup

        bool _isGameStarted;
        /// <summary>
        /// Before the first phase change the setup is the cockpit's screen; after it the setup is the
        /// Setup overlay. Latched: PreGame clicked by mistake later neither brings the screen back nor
        /// reopens Questions setup (another game would swap the board and the results file).
        /// Another session starts over from the setup screen (<see cref="ResetGameStarted"/>).
        /// </summary>
        public bool IsGameStarted => _isGameStarted;

        /// <summary>A started game of a session, not yet in Results: loading a board now would replace it.</summary>
        public bool IsSessionGameRunning => IsGameStarted && SessionId != Guid.Empty && GamePhase != (int)GamePhaseEnum.Results;

        /// <summary>Another session is loaded: back to the setup screen, so that its own Start marks it as started.</summary>
        private void ResetGameStarted()
        {
            if (!_isGameStarted) return;
            GamePhase = (int)GamePhaseEnum.PreGame;
            IsSetupOverlayShown = false;
            _resultsRound = 0;
            _isGameStarted = false;
            OnPropertyChanged(nameof(IsGameStarted));
        }

        bool _isSetupOverlayShown;
        public bool IsSetupOverlayShown
        {
            get { return _isSetupOverlayShown; }
            private set
            {
                if (_isSetupOverlayShown != value)
                {
                    _isSetupOverlayShown = value;
                    OnPropertyChanged(nameof(IsSetupOverlayShown));
                }
            }
        }

        public RelayCommand ShowSetupCommand { get; set; }
        public RelayCommand HideSetupCommand { get; set; }
        public RelayCommand StartGameCommand { get; set; }

        #endregion

        #region Score history

        private readonly GameResultsRecorder _results;

        /// <summary>Round of the recorded events: 1–3, GameResultsFile.FinalRound, or 0 before the first round.</summary>
        private int _resultsRound;

        bool _isHistoryShown;
        /// <summary>Results phase: the history chart and statistics instead of the score bars.</summary>
        public bool IsHistoryShown
        {
            get { return _isHistoryShown; }
            set
            {
                if (_isHistoryShown != value)
                {
                    _isHistoryShown = value;
                    OnPropertyChanged(nameof(IsHistoryShown));
                    OnPropertyChanged(nameof(IsScoreBarsShown));
                    OnPropertyChanged(nameof(HistoryButtonText));
                }
            }
        }
        public bool IsScoreBarsShown => !IsHistoryShown;
        public string HistoryButtonText => IsHistoryShown ? "Scores" : "History";

        /// <summary>The recorded game, taken when the History screen is opened.</summary>
        public GameResultsFile? History { get; private set; }
        public GameStatistics? HistoryStats { get; private set; }
        public string HistorySummary { get; private set; } = "";

        public RelayCommand ToggleHistoryCommand { get; set; }

        #endregion

        #region Scores

        string _scoreBoardText = "";
        public string ScoreBoardText
        {
            get { return _scoreBoardText; }
            set
            {
                if (_scoreBoardText != value)
                {
                    _scoreBoardText = value;
                    OnPropertyChanged(nameof(ScoreBoardText));
                    int score = 0;
                    if (int.TryParse(value, out score)) ScoreToChange = score;
                    KeepCatPrice();
                    NotifySpecial();
                }
            }
        }

        int _scoreToChange = 0;
        int ScoreToChange
        {
            get { return _scoreToChange;}
            set
            {
                if (_scoreToChange != value)
                {
                    _scoreToChange = value;
                    OnPropertyChanged(nameof(ScoreToChange));
                }
            }
        }

        public bool IsAvailableForScoreChange
        {
            get
            {
                return SelectedPlayerIndex != -1
                       && (!IsSpecialQuestionOpen || IsSpecialAmountValid)
                       && (
                           (GamePhase == (int)GamePhaseEnum.Question && PlayerSelectionMode == PlayerSelectionModeEnum.Auto)
                           || PlayerSelectionMode == PlayerSelectionModeEnum.Manual
                       );
            }
        }

        bool _autoCloseuestionOnPositiveAnswer = true;
        public bool AutoCloseuestionOnPositiveAnswer
        {
            get { return _autoCloseuestionOnPositiveAnswer; }
            set
            {
                if (_autoCloseuestionOnPositiveAnswer != value)
                {
                    _autoCloseuestionOnPositiveAnswer = value;
                    OnPropertyChanged(nameof(AutoCloseuestionOnPositiveAnswer));
                }
            }
        }

        bool _autoNextPLayerOnNegativeAnswer = true;
        public bool AutoNextPLayerOnNegativeAnswer
        {
            get { return _autoNextPLayerOnNegativeAnswer; }
            set
            {
                if (_autoNextPLayerOnNegativeAnswer != value)
                {
                    _autoNextPLayerOnNegativeAnswer = value;
                    OnPropertyChanged(nameof(AutoNextPLayerOnNegativeAnswer));
                }
            }
        }

        public RelayCommand ChangePlayerScoreCommand { get; set; }

        #endregion

        #region Intro Media elements

        MediaElement _videoMediaElement = new MediaElement();
        public MediaElement VideoMediaElement
        {
            get { return _videoMediaElement; }
            set
            {
                if (_videoMediaElement != value)
                {
                    _videoMediaElement = value;
                    OnPropertyChanged(nameof(VideoMediaElement));
                }
            }
        }

        MediaElement _specialtyVideoMediaElement = new MediaElement();
        public MediaElement SpecialtyVideoMediaElement
        {
            get { return _specialtyVideoMediaElement; }
            set
            {
                if (_specialtyVideoMediaElement != value)
                {
                    _specialtyVideoMediaElement = value;
                    OnPropertyChanged(nameof(SpecialtyVideoMediaElement));
                }
            }
        }

        public RelayCommand SpecialtyVideoMediaElementLoadedCommand { get; set; }
        public RelayCommand MediaElementLoadedCommand { get; set; }
        public RelayCommand CloseSpecialIntroCommand { get; set; }

        #endregion
        
        #endregion

        public GameViewModel(IMultimediaService multimediaService, GameResultsRecorder results, ISessionSetupService sessionSetup, PlayScreenThemeService themes)
        {
            WindowLocator = new WindowLocator();
            _multimediaService = multimediaService;
            _results = results;
            InitSession(sessionSetup);
            if (themes.Error != null) Log($"Play screen theme: Classic. {themes.Error}");

            CloseAppCommand = new RelayCommand(CloseAppMethod);
            OpenPresentScreenCommand = new RelayCommand(OpenPresentScreenMethod);
            ClosePresentScreenCommand = new RelayCommand(ClosePresentScreenMethod);

            OpenQuestionsSetupWindowCommand = new RelayCommand(OpenQuestionsSetupWindowMethod);

            ChangeGamePhaseCommand = new RelayCommand(ChangeGamePhaseMethod);
            NextPhaseCommand = new RelayCommand(NextPhaseMethod, _ => NextPhase != null);
            InitFinalCommands();
            InitFinalStepCommands();
            InitSpecialCommands();
            InitChoiceCommands();
            InitAnswerCommands();
            FinalBetCorrectCommand = new RelayCommand(r => ApplyFinalBet(r, +1), CanApplyFinalBet);
            FinalBetWrongCommand = new RelayCommand(r => ApplyFinalBet(r, -1), CanApplyFinalBet);
            ShowScoreCorrectionCommand = new RelayCommand(ShowScoreCorrectionMethod, _ => CanShowScoreCorrection);
            HideScoreCorrectionCommand = new RelayCommand(_ => IsScoreCorrectionShown = false);
            SelectCorrectionPlayerCommand = new RelayCommand(p => CorrectionPlayerIndex = Convert.ToInt32(p));
            SetCorrectionAmountCommand = new RelayCommand(a => CorrectionAmount = Convert.ToInt32(a));
            ApplyCorrectionCommand = new RelayCommand(ApplyCorrectionMethod, _ => CorrectionPlayerIndex >= 0 && CorrectionAmount > 0);
            BackPhaseCommand = new RelayCommand(BackPhaseMethod, _ => BackPhase != null);
            CloseSpecialIntroCommand = new RelayCommand(CloseSpecialIntroMethod);
            
            OpenQuestionCommand = new RelayCommand(OpenQuestionMethod);
            CloseQuestionCommand = new RelayCommand(CloseQuestionMethod);
            ShowPictureInQustionCommand = new RelayCommand(ShowPictureInQustionMethod);
            NextInPictureSeriesCommand = new RelayCommand(NextInPictureSeriesMethod);
            ChangePlayerScoreCommand = new RelayCommand(ChangePlayerScoreMethod);
            SelectPlayerCommand = new RelayCommand(SelectPlayerMethod);
            PlayMediaInQustionCommand = new RelayCommand(PlayMediaInQustionMethod);
            StopMediaInQustionCommand = new RelayCommand(StopMediaInQustionMethod);
            LoadMusicMediaInQustionCommand = new RelayCommand(LoadMusicMediaInQustionMethod);
            LoadVideoMediaInQustionCommand = new RelayCommand(LoadVideoMediaInQustionMethod);
            PlayFinalMusicCommand = new RelayCommand(PlayFinalMusicMethod);
            
            MediaElementLoadedCommand = new RelayCommand(MediaElementLoadedMethod);
            SpecialtyVideoMediaElementLoadedCommand = new RelayCommand(SpecialtyVideoMediaElementLoadedMethod);

            ToggleHistoryCommand = new RelayCommand(ToggleHistoryMethod);
            DismissQuestionPanelCommand = new RelayCommand(_ => SetQuestionPanelDismissed(true));
            ShowQuestionPanelCommand = new RelayCommand(_ => SetQuestionPanelDismissed(false));
            StartButtonTestCommand = new RelayCommand(StartButtonTestMethod, _ => CanStartButtonTest);
            ResetButtonTestCommand = new RelayCommand(ResetButtonTestMethod);
            EndButtonTestCommand = new RelayCommand(EndButtonTestMethod);
            ShowSetupCommand = new RelayCommand(_ => IsSetupOverlayShown = true, _ => IsGameStarted && !IsQuestion);
            HideSetupCommand = new RelayCommand(_ => IsSetupOverlayShown = false);
            StartGameCommand = new RelayCommand(_ => ChangeGamePhaseMethod(GamePhaseEnum.GameIntro), _ => QuestionsArePrepared && PlayScreenRunning);
            
            GetPlayers();

            #region Buttons control

            ConnectButtonsServerCommand = new RelayCommand(ConnectButtonsServerMethod, ConnectButtonsServer_CanExecute);
            DisconnectButtonsServerCommand = new RelayCommand(DisconnectButtonsServerMethod, DisconnectButtonsServer_CanExecute);
            RequestNextPlayerCommand = new RelayCommand(RequestNextPlayerMethod);
            ResetButtonsStateCommand = new RelayCommand(ResetButtonsStateMethod);
            SetReadyForAnswersCommand = new RelayCommand(SetReadyForAnswersMethod);

            ClearWsLogCommand = new RelayCommand(ClearWsLogMethod);
            #endregion
        
        }

        #region Methods

        #region Player buttons methods

        private void SetReadyForAnswersMethod(object obj)
        {
            if (IsChoiceDecided) return;
            if (IsSpecialQuestionOpen)
            {
                StartSpecialAnswer(); // one player answers: no buttons
                return;
            }
            if (GamePhase==(int)GamePhaseEnum.Question)
            {
                ReadyToCollectAnswers = true;
                Log("Ready (RCA)");
                StartQuestionTimer();
            }

            if (WebSocketClient == null)
            {
                AddToLogList("Buttons server is not connected");
                return;
            }
            try
            {
                if (WebSocketClient.Send(WsMessages.StartCommand))
                {
                    AddToLogList($"C: {WsMessages.StartCommand}");
                }
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in StartButtonsMethod, message:{e.Message}");
            }
            //_log.Info("OnStartButtonPressed");
        }

        private void ResetButtonsStateMethod(object obj)
        {
            try
            {
                if (ButtonsConnectionStatus == BtnsConnectionStatus.Connected)
                {
                    if (WebSocketClient.Send(WsMessages.ResetCommand))
                    {
                        AddToLogList($"C: {WsMessages.ResetCommand}");
                        Log("Reset");
                    }
                }
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in ResetButtonsStateMethod, message:{e.Message}");
            }
            //_log.Info("OnResetButtonPressed");
   
        }

        private void RequestNextPlayerMethod(object obj)
        {
            try
            {
                if (WebSocketClient.Send(WsMessages.NextCommand))
                {
                    AddToLogList($"C: {WsMessages.NextCommand}");
                }
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in RequestNextPlayerMethod, message:{e.Message}");
            }
            //_log.Info("OnNextButtonPressed");

        }

        private bool ConnectButtonsServer_CanExecute(object obj)
        {
            try
            {
                return ButtonsConnectionStatus != BtnsConnectionStatus.Connected && ButtonsConnectionStatus != BtnsConnectionStatus.Connecting;
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in ConnectButtonsServer_CanExecute, message:{e.Message}");
                return false;
            }            
        }
        private void DisconnectButtonsServerMethod(object obj)
        {
            try
            {
                WebSocketClient.Dispose();
                AddToLogList("Connected to buttons server");

                ButtonsConnectionStatus = "Disconnected";
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in DisconnectButtonsServerMethod, message:{e.Message}");
            }


        }
        private void ConnectButtonsServerMethod(object obj)
        {
            try
            {
                WebSocketClient = new WebSocketClientProvider(ButtonServerAddress);
                WebSocketClient.Opened += Wss_Opened;
                WebSocketClient.Closed += Wss_Closed;
                WebSocketClient.Error += Wss_Error;
                WebSocketClient.Received += Wss_NewMessage;

                ButtonsConnectionStatus = BtnsConnectionStatus.Connecting;

                if (WebSocketClient.Connect())
                {
                    AddToLogList("Connected to buttons server");
                    Log("Buttons connected");
                    //_log.Info("WebSocketClient Connect");

                    ButtonsConnectionStatus = BtnsConnectionStatus.Connected;
                }
                else
                {
                    AddToLogList($"Error while connection to buttons server");
                    //_log.Error("WebSocketClient Error");

                    ButtonsConnectionStatus = BtnsConnectionStatus.Error;
                }
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in ConnectButtonsServerMethod, message:{e.Message}");
            }
        }
        private bool DisconnectButtonsServer_CanExecute(object obj)
        {
            try
            {
                return ButtonsConnectionStatus == BtnsConnectionStatus.Connected || ButtonsConnectionStatus == BtnsConnectionStatus.Error;
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in DisconnectButtonsServer_CanExecute, message:{e.Message}");
                return false;
            }            
        }
        #endregion

        #region Game phase

        void GamePhaseUpdate()
        {
            try
            {
                switch (GamePhase)
                {
                    case (int)GamePhaseEnum.GameIntro:
                        PlayFrom(VideoMediaElement, IntroVideo);
                        break;

                    case (int)GamePhaseEnum.FirstRoundIntro:
                        PlayFrom(VideoMediaElement, IntroVideo);
                        break;

                    case (int)GamePhaseEnum.FirstRound:
                        CurrentRoundQuestions = AllRoundsQuestions[0];
                        if (PlayerSelectionMode == PlayerSelectionModeEnum.Auto && ButtonsConnectionStatus == BtnsConnectionStatus.Connected) ResetButtonsStateMethod(null);
                        break;

                    case (int)GamePhaseEnum.SecondRoundIntro:
                        PlayFrom(VideoMediaElement, IntroVideo);
                        break;

                    case (int)GamePhaseEnum.SecondRound:
                        CurrentRoundQuestions = AllRoundsQuestions[1];
                        if (PlayerSelectionMode == PlayerSelectionModeEnum.Auto && ButtonsConnectionStatus == BtnsConnectionStatus.Connected) ResetButtonsStateMethod(null);

                        break;

                    case (int)GamePhaseEnum.ThirdRoundIntro:
                        PlayFrom(VideoMediaElement, IntroVideo);
                        break;

                    case (int)GamePhaseEnum.ThirdRound:
                        CurrentRoundQuestions = AllRoundsQuestions[2];
                        if (PlayerSelectionMode == PlayerSelectionModeEnum.Auto && ButtonsConnectionStatus == BtnsConnectionStatus.Connected) ResetButtonsStateMethod(null);

                        break;

                    case (int)GamePhaseEnum.FinalRoundIntro:
                        CurrentQuestion = FinalQuestion;
                        PlayFrom(VideoMediaElement, IntroVideo);
                        break;

                    case (int)GamePhaseEnum.FinalRound:
                        // The strike screen (also by its radio, e.g. after a reload); no empty final on the play screen.
                        if (!HasFinalTopics)
                        {
                            GamePhase = (int)GamePhaseEnum.Results;
                            break;
                        }
                        NotifyFinal();
                        break;

                    case (int)GamePhaseEnum.Question:
                        if (Players != null)
                        {
                            for (int i = 0; i < Players.Count; i++)
                            {
                                Players[i].isInQueue = false;
                            }
                            OnPropertyChanged(nameof(Players));
                        }
                        AnswerQueue = [];

                        if (SpecialVideo != null) PlayFrom(SpecialtyVideoMediaElement, SpecialVideo);
                        else SpecialtyVideoMediaElement.Source = null;

                        ImageSourceQuestion = null;
                        LoadAnswer();

                        switch (CurrentQuestion.QuestionType)
                        {
                            case QuestionTypeEnum.Text:
                                CurrentUc = new TextQuestion();
                                break;
                            case QuestionTypeEnum.Picture:
                                CurrentUc = new PictureQuestion();
                                ShowPictureInQustionMethod(MultimediaForEnum.Question);
                                break;
                            case QuestionTypeEnum.PictureSeries:
                                CurrentUc = new PictureSeriesQuestion();
                                LoadPictureSeries();
                                break;
                            case QuestionTypeEnum.Musical:
                                CurrentUc = new MusicalQuestion();
                                break;
                            case QuestionTypeEnum.Video: 
                                CurrentUc = new VideoQuestion();
                                break;
                            case QuestionTypeEnum.Choice:
                                LoadChoice();
                                CurrentUc = new OptionsQuestion();
                                break;
                            default:
                                break;
                        }
                        break;

                    default:
                        break;
                }

                if (GamePhase != (int)GamePhaseEnum.Question)
                {
                    SelectPlayerMethod(-1);
                    ReadyToCollectAnswers = false;
                }
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in GamePhaseUpdate, message:{e.Message}");
            }
        }
        private void ChangeGamePhaseMethod(object obj)
        {
            try
            {
                var next = Convert.ToInt32(obj);
                // The final has no Close question: going to the results closes it.
                if (IsFinalQuestionOpen && next == (int)GamePhaseEnum.Results) RecordFinalClosed();
                GamePhase = next;
                CurrentQuestion.SpecialIntroWasNotPlayed = true;
                OnPropertyChanged(nameof(CurrentQuestion));
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in ChangeGamePhaseMethod, message:{e.Message}");
            }
        }

        #endregion

        #region Present screen methods

        private void LockPresentScreenMethod(bool parameter)
        {
            try
            {
                if (PlayScreenWindow != null)
                {
                    if (parameter)
                    {
                        PlayScreenWindowState = WindowState.Normal;
                        PlayScreenWindow.WindowStyle = WindowStyle.None;
                        PlayScreenWindowState = WindowState.Maximized;
                        PlayScreenWindow.Topmost = true;
                    }
                    else
                    {
                        PlayScreenWindow.Topmost = false;
                        PlayScreenWindow.WindowStyle = WindowStyle.SingleBorderWindow;
                    }
                }
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in LockPresentScreenMethod, message:{e.Message}");
            }            
        }

        private void ClosePresentScreenMethod(object obj)
        {
            if (PlayScreenWindow != null) PlayScreenWindow.Close();
        }
        private void OpenPresentScreenMethod(object obj)
        {
            try
            {
                PlayScreenWindow = WindowLocator.PlayScreenWindow;
                PlayScreenWindow.Closed += (_, _) =>
                {
                    PlayScreenWindow = null;
                    PlayScreenLocked = false;
                    ForgetPlayers();
                };
                PlayScreenWindow.WindowState = WindowState.Maximized;
                PlayScreenWindow.Show();
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in OpenPresentScreenMethod, message:{e.Message}");
            }
        }

        #endregion

        #region Image

        /// <summary>A picture read at once, or null when the file is damaged or not a picture: that goes to the log, never over the game.</summary>
        private BitmapImage GetBitmapImage(string path)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.EndInit();
                return bitmap;
            }
            catch (Exception e)
            {
                Log($"The picture {Path.GetFileName(path)} cannot be read: {e.Message}");
                return null;
            }
        }

        private static bool IsPictureFile(string name) => new FileExtensionMediaTypeProvider().TryGetMediaType(name, out var type) && type == MediaType.Image;

        private void LoadPictureSeries()
        {
            PictureSeriesBitmaps = new ObservableCollection<BitmapImage>();
            string multimediaId = CurrentQuestion.MediaLink;
            var mutimediaCfg = _multimediaService.GetMultimediaConfig(multimediaId);

            foreach (var fileName in mutimediaCfg.QuestionFiles.Order(StringComparer.Ordinal).Where(IsPictureFile))
            {
                if (_multimediaService.GetMultimediaPath(multimediaId, MultimediaForEnum.Question, fileName).path is { } path && GetBitmapImage(path) is { } bitmap)
                    PictureSeriesBitmaps.Add(bitmap);
                if (PictureSeriesBitmaps.Count == 4) break;
            }

            _pictureSeriesIndex = 0;
            CurrentInPictureSeries = PictureSeriesBitmaps.FirstOrDefault();
            if (CurrentInPictureSeries == null) LogMissingMedia(MultimediaForEnum.Question);
        }

        /// <summary>The question or answer file of the open question; null if it has none the game can show.</summary>
        private (string? path, MediaType mediaType) FirstMediaFile(MultimediaForEnum mediaFor)
        {
            var preferred = mediaFor == MultimediaForEnum.Answer ? MediaType.None : CurrentQuestion.QuestionType switch
            {
                QuestionTypeEnum.Musical => MediaType.Audio,
                QuestionTypeEnum.Video => MediaType.Video,
                _ => MediaType.Image,
            };
            var choice = _multimediaService.ChooseMultimedia(CurrentQuestion.MediaLink, mediaFor, preferred);
            if (choice.Skipped.Count > 0) Log($"Not shown, unknown kind of file: {string.Join(", ", choice.Skipped)} ({CurrentQuestion.TopicName} {CurrentQuestion.Price})");
            return (choice.Path, choice.Type);
        }

        private void LogMissingMedia(MultimediaForEnum mediaFor) =>
            Log($"No {mediaFor.ToString().ToLowerInvariant()} media file: {CurrentQuestion.TopicName} {CurrentQuestion.Price}");

        private void ShowPictureInQustionMethod(object obj)
        {
            try
            {
                MultimediaForEnum questionFor = (MultimediaForEnum)obj;
                var mutimedia = FirstMediaFile(questionFor);
                if (mutimedia.path == null) LogMissingMedia(questionFor);

                if (mutimedia.mediaType == MediaType.Image)
                {
                    ImageSourceQuestion = GetBitmapImage(mutimedia.path);
                }
                else
                {
                    ImageSourceQuestion = null;
                }
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in ShowPictureInQustionMethod, message:{e.Message}");
            }
        }

        private void NextInPictureSeriesMethod(object obj)
        {
            _pictureSeriesIndex++;
            CurrentInPictureSeries = _pictureSeriesIndex < PictureSeriesBitmaps.Count
                ? PictureSeriesBitmaps[_pictureSeriesIndex]
                : null;
        }

        #endregion

        #region Players

        private void GetPlayers() => SetPlayerCount(DefaultPlayers.GetNames().Length);

        /// <summary>
        /// The game plays with this many players (2..4; a loaded session has one per team): player i plays button i
        /// (Red, Green, Blue, Yellow). A different count starts over with the default names and zero scores.
        /// </summary>
        public void SetPlayerCount(int count)
        {
            var colors = DefaultPlayers.GetColors();
            var names = DefaultPlayers.GetNames();
            count = Math.Clamp(count, 1, colors.Length);
            if (Players.Count == count) return;
            SelectedPlayerIndex = -1;
            CorrectionPlayerIndex = -1;
            Players.Clear();
            for (var i = 0; i < count; i++) Players.Add(new Player($"Player {names[i]}", colors[i]));
            AnswerQueue = [];
            OnPropertyChanged(nameof(Players));
            OnPropertyChanged(nameof(QueueSlots));
        }

        private void ChangePlayerScoreMethod(object obj)
        {
            try
            {
                if (SelectedPlayerIndex > -1)
                {
                    switch ((string)obj)
                    {
                        case "+":
                            Players[SelectedPlayerIndex].Score += ScoreToChange;
                            _lastRightPlayer = SelectedPlayerIndex;
                            OnPropertyChanged(nameof(Players));
                            RecordScoreChange(SelectedPlayerIndex, ScoreToChange); // before an auto-close records the question
                            if (IsChoiceQuestionOpen)
                            {
                                RevealChoice(); // the right option lights up: the host closes the question when everybody saw it
                                SelectPlayerMethod(-1);
                            }
                            else if (GamePhase == (int)GamePhaseEnum.Question && AutoCloseuestionOnPositiveAnswer)
                            {
                                CloseQuestionMethod(null);
                                //ChangeGamePhaseMethod(ActualRoundGamePhase);
                            }
                            if (!IsChoiceQuestionOpen) ScoreBoardText = "0"; // still open there, with its price
                            break;
                        case "-":
                            Players[SelectedPlayerIndex].Score -= ScoreToChange;
                            OnPropertyChanged(nameof(Players));
                            RecordScoreChange(SelectedPlayerIndex, -ScoreToChange);
                            if (IsSpecialQuestionOpen || IsChoiceDecided)
                            {
                                StopQuestionTimer();
                                SelectPlayerMethod(-1); // nobody else answers a Cat, an Auction or the last option left
                            }
                            else if (PlayerSelectionMode==PlayerSelectionModeEnum.Auto && AutoNextPLayerOnNegativeAnswer)
                            {
                                // After the fourth press the server has no next one and repeats its message, so nothing would deselect.
                                if (AnswerQueue.Count > 0 && AnswerQueue[^1].IsCurrent) SelectPlayerMethod(-1);
                                RequestNextPlayerMethod(null);
                            }

                            break;
                        default:
                            break;
                    }
                    if (PlayerSelectionMode == PlayerSelectionModeEnum.Manual)
                    {
                        SelectPlayerMethod(-1);
                    }

                }
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in ChangePlayerScoreMethod, message:{e.Message}");
            }
        }

        private void SelectPlayerMethod(object obj)
        {
            try
            {
                int index = Convert.ToInt32(obj);

                if (index != -1)
                {
                    if (Players[index].isSelected && PlayerSelectionMode == PlayerSelectionModeEnum.Manual)
                    {
                        Players[index].isSelected = false;
                    }
                    else
                    {
                        for (int i = 0; i < Players.Count; i++) Players[i].isSelected = false;
                        Players[index].isSelected = true;
                    }
                }
                else
                {
                    for (int i = 0; i < Players.Count; i++) Players[i].isSelected = false;
                }

                OnPropertyChanged(nameof(Players));
                SelectedPlayerIndex = Players.IndexOf(Players.FirstOrDefault(x => x.isSelected));
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in SelectPlayerMethod, message:{e.Message}");
            }
        }

        /// <summary>Marks who is in the queue; a spare button above the game's players marks nobody.</summary>
        void PlayerInQueueDetector(string message)
        {
            try
            {
                foreach (var player in Players) player.isInQueue = false;
                foreach (var p in ButtonMessageDecoder.GetQueue(message, Players.Count).Players) Players[(int)p].isInQueue = true;
                OnPropertyChanged(nameof(Players));
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in PlayerInQueueDetector, message:{e.Message}");
            }
        }

        #endregion

        #region Questions

        private void OpenQuestionsSetupWindowMethod(object obj)
        {
            try
            {
                var questionsSetupWindow = WindowLocator.QuestionsSetupWindow;
                questionsSetupWindow.ShowDialog();
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in OpenQuestionsSetupWindowMethod, message:{e.Message}");
            }
        }

        private void OpenQuestionMethod(object obj)
        {
            try
            {
                Question q = (Question)obj;

                int topicIndex = -2;
                int questionIndex = -2;
                for (int i = 0; i < CurrentRoundQuestions.Count; i++)
                {
                    questionIndex = CurrentRoundQuestions[i].Questions.IndexOf(q);
                    if (questionIndex > -1)
                    {
                        topicIndex = i;
                        break;
                    }
                }
                CurrentQuestion = CurrentRoundQuestions[topicIndex].Questions[questionIndex];
                CurrentRoundQuestions[topicIndex].Questions[questionIndex].NotYetAsked = false;
                OnCellOpened(CurrentRoundQuestions[topicIndex].Questions[questionIndex]);
                StopQuestionTimer();
                _questionTimerUsed = false;

                _questionPanelDismissed = false;

                GamePhase = (int)GamePhaseEnum.Question;
                Log($"{CurrentQuestion.TopicName} {CurrentQuestion.Price} opened");
                // A Cat or an Auction has its own intro video; a regular question shows its topic and price first.
                if (!CurrentQuestion.IsSpecial && QuestionIntroSeconds > 0) ShowQuestionIntro();
                if (CurrentQuestion.SpecialityType == SpecialityTypesEnum.Cat) ScoreBoardText = CurrentQuestion.SpecialityCatPrice.ToString();
                else ScoreBoardText = CurrentQuestion.Price.ToString();

                OnPropertyChanged(nameof(CurrentRoundQuestions));
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in OpenQuestionMethod, message:{e.Message}");
            }
        }

        private void StopMediaInQustionMethod(object obj)
        {
            try
            {
                if (MusicQuestionMediaElement != null) MusicQuestionMediaElement.Stop();
                if (VideoQuestionMediaElement != null) VideoQuestionMediaElement.Stop();
                AnswerMediaElement?.Stop();
                if (FinalMusicPlayer != null) FinalMusicPlayer.Stop();
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in StopMediaInQustionMethod, message:{e.Message}");
            }
        }

        /// <summary>The play screen only hides its views, so whatever still plays has to be stopped on every phase change.</summary>
        private void StopAllMedia()
        {
            StopMediaInQustionMethod(null);
            StopVideo(VideoMediaElement);
            StopVideo(SpecialtyVideoMediaElement);
        }

        // Intro videos and sounds are copied next to the exe (Content in the .csproj).
        private static string VideoFile(string name) => Path.Combine(AppContext.BaseDirectory, "Resources", "Videos", name);

        /// <summary>The video of the intro on the screen, or null.</summary>
        private string IntroVideo => (GamePhaseEnum)GamePhase switch
        {
            GamePhaseEnum.GameIntro => VideoFile("Intro.wmv"),
            GamePhaseEnum.FirstRoundIntro => VideoFile("FirstRound.wmv"),
            GamePhaseEnum.SecondRoundIntro => VideoFile("SecondRound.wmv"),
            GamePhaseEnum.ThirdRoundIntro => VideoFile("ThirdRound.wmv"),
            GamePhaseEnum.FinalRoundIntro => VideoFile("FinalRound.wmv"),
            _ => null,
        };

        /// <summary>The intro video of the open Cat or Auction, or null; a Daily Double has none.</summary>
        private string SpecialVideo => !IsQuestion ? null : CurrentQuestion?.SpecialityType switch
        {
            SpecialityTypesEnum.Cat => VideoFile("Cat.wmv"),
            SpecialityTypesEnum.Auction => VideoFile("Auction.wmv"),
            _ => null,
        };

        /// <summary>Plays a file on the play screen; with the play screen closed the game goes on without it and the log says so.</summary>
        private void PlayFrom(MediaElement element, string path)
        {
            if (element?.LoadedBehavior != MediaState.Manual)
            {
                Log($"The play screen is closed: {Path.GetFileName(path)} is not played");
                return;
            }
            element.Source = new Uri(path, UriKind.RelativeOrAbsolute);
            element.Play();
        }

        /// <summary>The play screen was closed: its players would go on with the sound, and nothing may use them any more.</summary>
        private void ForgetPlayers()
        {
            StopAllMedia();
            VideoMediaElement = new MediaElement();
            SpecialtyVideoMediaElement = new MediaElement();
            MusicQuestionMediaElement = null;
            VideoQuestionMediaElement = null;
            AnswerMediaElement = null;
        }

        private static void StopVideo(MediaElement element)
        {
            // Without the play screen these are placeholders that cannot be controlled (LoadedBehavior is not Manual).
            if (element?.LoadedBehavior == MediaState.Manual) element.Stop();
        }

        private void PlayMediaInQustionMethod(object obj)
        {
            try
            {
                MultimediaForEnum questionFor = (MultimediaForEnum)obj;
                var whatToPlay = FirstMediaFile(questionFor);
                if (whatToPlay.path == null)
                {
                    LogMissingMedia(questionFor);
                    return;
                }

                if (CurrentQuestion.QuestionType == QuestionTypeEnum.Musical)
                {
                    PlayFrom(MusicQuestionMediaElement, whatToPlay.path);
                }
                else if (CurrentQuestion.QuestionType == QuestionTypeEnum.Video)
                {
                    PlayFrom(VideoQuestionMediaElement, whatToPlay.path);
                }
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in PlayMediaInQustionMethod, message:{e.Message}");
            }

        }

        private void CloseQuestionMethod(object obj)
        {
            try
            {
                StopQuestionTimer();
                if (GamePhase == (int)GamePhaseEnum.Question && CurrentQuestion != null)
                {
                    _results.RecordQuestionClosed(_resultsRound, ResultsQuestionOf(CurrentQuestion), Players);
                    Log($"{CurrentQuestion.TopicName} {CurrentQuestion.Price} closed");
                }
                ChangeGamePhaseMethod(ActualRoundGamePhase);
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in CloseQuestionMethod, message:{e.Message}");
            }
        }


        private void PlayFinalMusicMethod(object obj)
        {
            try
            {
                // Intro videos and sounds are copied next to the exe (Content in the .csproj).
                string projectDirectory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
                string finalFile = projectDirectory + @"\Resources\Sounds\FinalTime.wav";
                FinalMusicPlayer = new SoundPlayer(finalFile); //put your own .wave file path
                FinalMusicPlayer.Play();
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in PlayFinalMusicMethod, message:{e.Message}");
            }
        }

        #endregion

        #region Media element

        private void SpecialtyVideoMediaElementLoadedMethod(object obj)
        {
            try
            {
                SpecialtyVideoMediaElement = (MediaElement)obj;
                // A play screen opened in the middle of the intro.
                if (SpecialtyVideoMediaElement.Source == null && SpecialVideo != null && CurrentQuestion.SpecialIntroWasNotPlayed) PlayFrom(SpecialtyVideoMediaElement, SpecialVideo);
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in SpecialtyVideoMediaElementLoadedMethod, message:{e.Message}");
            }
        }

        private void MediaElementLoadedMethod(object obj)
        {
            try
            {
                VideoMediaElement = (MediaElement)obj;
                if (VideoMediaElement.Source == null && IntroVideo != null) PlayFrom(VideoMediaElement, IntroVideo); // opened in the middle of the intro
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in MediaElementLoadedMethod, message:{e.Message}");
            }
        }

        private void CloseSpecialIntroMethod(object obj)
        {
            try
            {
                if (CurrentQuestion != null)
                {
                    CurrentQuestion.SpecialIntroWasNotPlayed = false;
                    StopVideo(SpecialtyVideoMediaElement);
                    NotifyAnswer();
                    OnPropertyChanged(nameof(CurrentQuestion));
                    OnPropertyChanged(nameof(IsPictureOnScreen));
                    OnPropertyChanged(nameof(CurrentRoundQuestions));
                }
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in CloseSpecialIntroMethod, message:{e.Message}");
            }
        }

        private void LoadMusicMediaInQustionMethod(object obj)
        {
            try
            {
                MusicQuestionMediaElement = WatchFailures((MediaElement)obj);
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in LoadMusicMediaInQustionMethod, message:{e.Message}");
            }
        }
        private void LoadVideoMediaInQustionMethod(object obj)
        {
            try
            {
                VideoQuestionMediaElement = WatchFailures((MediaElement)obj);
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in LoadVideoMediaInQustionMethod, message:{e.Message}");
            }
        }

        #endregion

        #region WS        

        private void Wss_Opened()
        {
            try
            {
                AddToLogList($"Opened");
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in Wss_Opened, message:{e.Message}");
            }
        }
        private void Wss_Closed()
        {
            try
            {
                AddToLogList($"Closed");
                ButtonsConnectionStatus = BtnsConnectionStatus.Disconnected;
                Log("Buttons disconnected");
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in Wss_Closed, message:{e.Message}");
            }
        }
        private void Wss_Error(string message)
        {
            try
            {
                AddToLogList($"Error {message}");
                ButtonsConnectionStatus = BtnsConnectionStatus.Error;
                Log($"Buttons error: {message}");
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in Wss_Error, message:{e.Message}");
            }
        }
        private void Wss_NewMessage(string message)
        {
            try
            {
                AddToLogList($"S: {message}");
                ButtonsMessageText = message;
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in Wss_NewMessage, message:{e.Message}");
            }
        }
        private void AddToLogList(string message)
        {
            try
            {
                _dispatcher.Invoke(() => WsLogOC.Add($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}\t {message}"));
                OnPropertyChanged(nameof(WsLogSelectedIndex));
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in AddToLogList, message:{e.Message}");
            }
        }
        private void ClearWsLogMethod(object obj)
        {
            try
            {
                WsLogOC.Clear();
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in ClearWsLogMethod, message:{e.Message}");
            }
        }

        #endregion

        #region Score history

        /// <summary>
        /// Called when the questions of a database game are loaded. Recording goes to that session's file;
        /// if the file already has events (the game was restarted), names and scores come back from it.
        /// Another session starts from zero: the scores of the game loaded before do not carry over.
        /// </summary>
        public void BeginResults(Guid sessionId)
        {
            try
            {
                var isOtherSession = _results.Current?.SessionId != sessionId;
                var results = _results.Begin(sessionId);
                if (isOtherSession)
                {
                    _lastRightPlayer = -1;
                    foreach (var p in Players) p.Score = 0;
                    OnPropertyChanged(nameof(Players));
                }
                if (results.Events.Count > 0)
                {
                    foreach (var p in results.Players.Where(p => p.Index >= 0 && p.Index < Players.Count))
                        Players[p.Index].Name = p.Name;
                    foreach (var e in results.Events.Where(e => e.Kind == ResultsEventKind.Score && e.ScoreAfter != null && e.Player >= 0 && e.Player < Players.Count))
                        Players[e.Player!.Value].Score = e.ScoreAfter!.Value;
                    OnPropertyChanged(nameof(Players));
                }
                _results.UpdatePlayers(Players);
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in BeginResults, message:{e.Message}");
            }
        }

        private void RecordScoreChange(int player, int delta) =>
            RecordScoreChange(player, delta,
                GamePhase == (int)GamePhaseEnum.Question && CurrentQuestion != null ? ResultsQuestionOf(CurrentQuestion) : null, "");

        /// <summary>Records a score change already applied to the player; a null question means a manual correction.</summary>
        private void RecordScoreChange(int player, int delta, ResultsQuestion question, string logSuffix)
        {
            if (delta == 0) return;
            NotifyFinal(); // the strike order follows the scores until the first strike
            _results.RecordScore(_resultsRound, player, delta, Players[player].Score, question, Players);
            Log($"{(delta > 0 ? "+" : "−")}{Math.Abs(delta)} ({Players[player].Score}){logSuffix}", player);
        }

        private static ResultsQuestion ResultsQuestionOf(Question q) => new()
        {
            Topic = q.TopicName,
            Price = q.SpecialityType == SpecialityTypesEnum.Cat ? q.SpecialityCatPrice : q.Price,
            Type = q.QuestionType.ToString(),
            Special = q.SpecialityType.ToString(),
            TopicOrder = q.Level > 0 ? q.TopicOrder : null,
            Level = q.Level > 0 ? q.Level : null,
        };

        private void SetQuestionPanelDismissed(bool dismissed)
        {
            _questionPanelDismissed = dismissed;
            OnPropertyChanged(nameof(IsQuestionPanelShown));
        }

        private void StartButtonTestMethod(object obj)
        {
            if (!CanStartButtonTest) return;
            IsButtonTestRunning = true;
            Log("Button test started");
            ResetButtonTestMethod(null);
        }

        /// <summary>Empties the queue and turns the buttons on again.</summary>
        private void ResetButtonTestMethod(object obj)
        {
            if (!IsButtonTestRunning) return;
            AnswerQueue = [];
            if (!IsButtonsConnected) return;
            ResetButtonsStateMethod(null);
            SetReadyForAnswersMethod(null); // outside a question it only sends the start command
        }

        private void EndButtonTestMethod(object obj)
        {
            if (!IsButtonTestRunning) return;
            if (IsButtonsConnected) ResetButtonsStateMethod(null);
            IsButtonTestRunning = false;
            Log("Button test ended");
            AnswerQueue = [];
            SelectPlayerMethod(-1);
            foreach (var player in Players) player.isInQueue = false;
            OnPropertyChanged(nameof(Players));
        }

        private void UpdateAnswerQueue()
        {
            try
            {
                var (pressed, selected) = ButtonMessageDecoder.GetQueue(ButtonsMessageText, Players.Count);
                AnswerQueue = pressed
                    .Select((p, i) => new AnswerQueueEntry(i + 1, Players[(int)p].Name, Players[(int)p].ColorCode, i + 1 == selected))
                    .ToList();
                var names = string.Join(", ", AnswerQueue.Select(e => e.Name));
                if (names != _lastLoggedQueue)
                {
                    _lastLoggedQueue = names;
                    if (names.Length > 0) Log($"Queue: {names}");
                }
            }
            catch (Exception e)
            {
                AddToLogList($"Cannot read the queue: {e.Message}");
            }
        }

        private void ToggleHistoryMethod(object obj)
        {
            try
            {
                if (!IsHistoryShown)
                {
                    History = _results.Current;
                    HistoryStats = History == null ? null : GameStatistics.From(History);
                    HistorySummary = History == null || HistoryStats == null
                        ? "No scores recorded yet"
                        : Summary(History, HistoryStats);
                    OnPropertyChanged(nameof(History));
                    OnPropertyChanged(nameof(HistorySummary));
                    OnPropertyChanged(nameof(HistoryStats)); // last: the view redraws on it
                }
                IsHistoryShown = !IsHistoryShown;
            }
            catch (Exception e)
            {
                MessageBox.Show($"Some problem in ToggleHistoryMethod, message:{e.Message}");
            }
        }

        /// <summary>The line under the table: what belongs to the whole game, not to one player.</summary>
        private static string Summary(GameResultsFile results, GameStatistics stats)
        {
            string Name(int player) => results.Players.FirstOrDefault(p => p.Index == player)?.Name ?? $"Player {player + 1}";
            static string Round(int round) => round == GameResultsFile.FinalRound ? "the final" : $"round {round}";

            var parts = new List<string> { $"Lead changes: {stats.LeadChanges}" };
            if (stats.BiggestGain is { } gain && gain.Question != null)
                parts.Add($"biggest gain: {Name(gain.Player)} on {gain.Question.Topic} {gain.Question.Price}");
            if (stats.Comeback is { } comeback)
                parts.Add($"comeback: {Name(comeback.Player)} was {comeback.Deficit} behind in {Round(comeback.Round)}");
            return string.Join(" · ", parts);
        }

        #endregion

        #region Overall SW methods
        private void CloseAppMethod(object obj)
        {
            //https://preview.redd.it/wudbck9rhuw61.jpg?auto=webp&s=75ebd5191a97a9f6a4e3b2e3d5ae16c7016f57e9
            App.Current.Shutdown();
        }
        #endregion

        #endregion


    }
}
