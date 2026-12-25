using System;
using System.Collections.Generic;
using System.Linq;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.MultimediaProvider;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Game.ViewModels
{
    /// <summary>The steps of the final once its topic is chosen, in the order the host goes through them.</summary>
    public enum FinalStage
    {
        /// <summary>The play screen shows the topic; the players bet, the host writes the bets down.</summary>
        Bets,
        /// <summary>The question is on the play screen.</summary>
        Question,
        /// <summary>The time runs, or has run out: the players write, then the host listens to the answers.</summary>
        Time,
        /// <summary>The right answer is on the play screen; the host marks who was right.</summary>
        Answer,
    }

    public partial class GameViewModel
    {
        /// <summary>A button of the final: where the host is, and which one comes next.</summary>
        public sealed record FinalStep(FinalStage Stage, string Label, bool IsCurrent, bool IsNext);

        private FinalStage _finalStage;
        public FinalStage FinalStage
        {
            get => _finalStage;
            private set { _finalStage = value; NotifyFinalSteps(); }
        }

        int _finalTimerSeconds = 90;
        /// <summary>How long the players think in the final; set in the setup (5–300 s).</summary>
        public int FinalTimerSeconds
        {
            get => _finalTimerSeconds;
            set
            {
                var clamped = Math.Clamp(value, 5, 300);
                if (_finalTimerSeconds == clamped) return;
                _finalTimerSeconds = clamped;
                OnPropertyChanged(nameof(FinalTimerSeconds));
                OnPropertyChanged(nameof(FinalSteps));
            }
        }

        public IReadOnlyList<FinalStep> FinalSteps =>
            new[]
            {
                (FinalStage.Bets, "1. Topic, bets"), (FinalStage.Question, "2. Show question"),
                (FinalStage.Time, $"3. Start {FinalTimerSeconds} s"), (FinalStage.Answer, "4. Show answer"),
            }.Select(s => new FinalStep(s.Item1, s.Item2, s.Item1 == FinalStage, s.Item1 == FinalStage + 1)).ToList();

        /// <summary>The strike screen or the final question: the players' plates in full colour, everybody plays.</summary>
        public bool IsFinalPlaying => IsFinalStrikePhase || IsFinalQuestionOpen;

        /// <summary>The right answer has no picture or text view of its own (e.g. a musical question): it is written on the panel.</summary>
        private bool _isFinalAnswerWritten;

        /// <summary>The play screen shows a line of text in place of the question: the topic during the bets, or the answer.</summary>
        public bool IsFinalPanelShown =>
            IsFinalQuestionOpen && (FinalStage == FinalStage.Bets || (FinalStage == FinalStage.Answer && _isFinalAnswerWritten));

        public string FinalPanelText => FinalStage == FinalStage.Bets ? CurrentQuestion?.TopicName : CurrentQuestion?.QuestionAnswer;

        /// <summary>What the host does now.</summary>
        public string FinalHint
        {
            get
            {
                switch (FinalStage)
                {
                    case FinalStage.Bets:
                        var without = FinalBets.Where(r => r is { IsPlaying: true, IsLocked: false, Bet: 0 }).Select(r => r.Name).ToList();
                        return without.Count > 0 ? $"Write down the bets. No bet yet: {string.Join(", ", without)}" : "All bets are written down: show the question.";
                    case FinalStage.Question: return "Read the question, then start the time.";
                    case FinalStage.Time:
                        return IsQuestionTimerRunning ? "The players think." : "Time is up: listen to the answers, then show the right one.";
                    default: return "Mark who was right.";
                }
            }
        }

        public RelayCommand GoFinalStepCommand { get; private set; }

        private void InitFinalStepCommands() =>
            GoFinalStepCommand = new RelayCommand(s => { if (s is FinalStage stage) GoFinalStep(stage); },
                s => s is FinalStage stage && CanGoFinalStep(stage));

        /// <summary>The question comes after the bets; the time and the answer after the question. Back is always possible.</summary>
        private bool CanGoFinalStep(FinalStage stage) =>
            IsFinalQuestionOpen && (stage <= FinalStage.Question || FinalStage != FinalStage.Bets);

        public void GoFinalStep(FinalStage stage)
        {
            if (!CanGoFinalStep(stage)) return;
            StopMediaInQustionMethod(null);
            StopQuestionTimer();
            _isFinalAnswerWritten = false;
            if (stage != FinalStage.Answer) HideFinalAnswer();
            if (FinalStage == FinalStage.Bets && stage != FinalStage.Bets)
            {
                // In the log file too: after a crash the bets can be typed again from it.
                var bets = FinalBets.Where(r => r is { IsPlaying: true, IsLocked: false }).Select(r => $"{r.Name} {r.Bet}").ToList();
                if (bets.Count > 0) Log($"Final bets: {string.Join(", ", bets)}");
            }
            if (stage == FinalStage.Time) RunTimer(FinalTimerSeconds);
            if (stage == FinalStage.Answer) ShowFinalAnswer();
            FinalStage = stage;
        }

        private void HideFinalAnswer()
        {
            IsTextAnswerShown = false;
            foreach (var option in ChoiceOptions) option.IsRevealed = false;
            NotifyChoice();
            if (CurrentQuestion.QuestionType == QuestionTypeEnum.Picture && FinalStage == FinalStage.Answer) ShowPictureInQustionMethod(MultimediaForEnum.Question);
        }

        private void ShowFinalAnswer()
        {
            if (CurrentQuestion.QuestionType == QuestionTypeEnum.Text || (CurrentQuestion.QuestionType == QuestionTypeEnum.Choice && !IsChoiceQuestionOpen))
            {
                IsTextAnswerShown = true;
                _isFinalAnswerWritten = CurrentQuestion.QuestionType == QuestionTypeEnum.Choice; // its options cannot be played
                return;
            }
            if (IsChoiceQuestionOpen)
            {
                RevealChoice();
                return;
            }
            var hasFile = HasAnswerFile();
            _isFinalAnswerWritten = !hasFile || CurrentQuestion.QuestionType is QuestionTypeEnum.Musical or QuestionTypeEnum.PictureSeries;
            if (!hasFile) return;
            if (CurrentQuestion.QuestionType == QuestionTypeEnum.Picture) ShowPictureInQustionMethod(MultimediaForEnum.Answer);
            else if (CurrentQuestion.QuestionType is QuestionTypeEnum.Musical or QuestionTypeEnum.Video) PlayMediaInQustionMethod(MultimediaForEnum.Answer);
        }

        private bool HasAnswerFile()
        {
            try { return FirstMediaFile(MultimediaForEnum.Answer).path != null; }
            catch (Exception) { return false; } // no media at all: the answer is written instead
        }

        /// <summary>The close of the final, once per game file, whichever way the host goes to the results.</summary>
        private void RecordFinalClosed()
        {
            if (_results.Current?.Events.Any(e => e.Kind == ResultsEventKind.QuestionClosed && e.Round == GameResultsFile.FinalRound) == true) return;
            _results.RecordQuestionClosed(GameResultsFile.FinalRound, ResultsQuestionOf(CurrentQuestion), Players);
            Log($"Final: {CurrentQuestion.TopicName} closed");
        }

        private void NotifyFinalSteps()
        {
            OnPropertyChanged(nameof(FinalStage));
            OnPropertyChanged(nameof(FinalSteps));
            OnPropertyChanged(nameof(FinalHint));
            OnPropertyChanged(nameof(IsFinalPlaying));
            OnPropertyChanged(nameof(IsFinalPanelShown));
            OnPropertyChanged(nameof(IsPictureOnScreen));
            OnPropertyChanged(nameof(FinalPanelText));
            GoFinalStepCommand?.RaiseCanExecuteChanged();
        }
    }
}
