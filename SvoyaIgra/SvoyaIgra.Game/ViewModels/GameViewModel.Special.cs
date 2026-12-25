using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Game.ViewModels
{
    /// <summary>
    /// A Cat, an Auction or a Daily Double: one player answers it. The host sees the scores, clicks who plays and sets for how much
    /// (a Cat: the lowest or the highest price of the round; an Auction: the highest bid; a Daily Double: the bet of the
    /// player who opened it), then + or − as for any question.
    /// The buttons do not choose anybody. The amount is <see cref="ScoreBoardText"/>, so there is one price to score with.
    /// </summary>
    public partial class GameViewModel
    {
        /// <summary>An amount offered as a button: the prices of a Cat, or the start price and the whole score in an Auction.</summary>
        public sealed record SpecialAmountOption(string Label, int Amount, bool IsChosen);

        public bool IsSpecialQuestionOpen =>
            IsQuestion && _resultsRound != GameResultsFile.FinalRound && CurrentQuestion is { IsSpecial: true };

        public bool IsAuctionOpen => IsSpecialQuestionOpen && CurrentQuestion.SpecialityType == SpecialityTypesEnum.Auction;
        public bool IsDailyDoubleOpen => IsSpecialQuestionOpen && CurrentQuestion.SpecialityType == SpecialityTypesEnum.DailyDouble;

        /// <summary>The name of a Daily Double is on the play screen, before its question.</summary>
        public bool IsDailyDoubleIntro => IsDailyDoubleOpen && CurrentQuestion.SpecialIntroWasNotPlayed;

        /// <summary>The player names the amount and the host types it; a Cat has only its two prices.</summary>
        public bool IsBidOpen => IsAuctionOpen || IsDailyDoubleOpen;

        /// <summary>Who answered right last and so chose this question, as a hint for a Daily Double; -1 when nobody yet.</summary>
        private int _lastRightPlayer = -1;

        private List<int> RoundPrices() =>
            (CurrentRoundQuestions ?? []).SelectMany(t => t.Questions).Select(q => q.Price).DefaultIfEmpty(CurrentQuestion.Price).ToList();

        /// <summary>A regular question nobody answers yet: Ready turns the buttons on.</summary>
        public bool IsWaitingForButtons => IsWaitingForAnswer && !IsSpecialQuestionOpen && !IsChoiceDecided;

        /// <summary>Manual mode picks who answers a regular question; a Cat or an Auction has its own choice.</summary>
        public bool IsManualChoiceShown => IsManualSelection && !IsSpecialQuestionOpen && !IsChoiceDecided;

        private int? SpecialAmount =>
            int.TryParse(ScoreBoardText, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0 ? amount : null;

        public bool IsSpecialAmountValid => SpecialAmount != null;

        public string SpecialTitle =>
            IsAuctionOpen ? "Auction: who bids the most?"
            : !IsDailyDoubleOpen ? "Cat in a bag: who gets it?"
            : "Daily Double: who opened it?" + (_lastRightPlayer >= 0 && _lastRightPlayer < Players.Count ? $" Last right answer: {Players[_lastRightPlayer].Name}" : "");

        public IReadOnlyList<SpecialAmountOption> SpecialAmountOptions
        {
            get
            {
                if (!IsSpecialQuestionOpen) return [];
                var options = new List<(string Label, int Amount)>();
                if (IsAuctionOpen)
                {
                    options.Add(("Price", CurrentQuestion.Price));
                    if (SelectedPlayerIndex >= 0 && SelectedPlayer.Score > CurrentQuestion.Price) options.Add(("All in", SelectedPlayer.Score));
                }
                else
                {
                    var prices = RoundPrices();
                    options.Add(("Min", prices.Min()));
                    options.Add(("Max", prices.Max()));
                    if (IsDailyDoubleOpen && SelectedPlayerIndex >= 0 && SelectedPlayer.Score > prices.Max()) options.Add(("All in", SelectedPlayer.Score));
                }
                return options.Select(o => new SpecialAmountOption(o.Label, o.Amount, o.Amount == SpecialAmount)).ToList();
            }
        }

        /// <summary>What is missing, or what the answer gives and takes; an unusual bid is only pointed out, the host decides.</summary>
        public string SpecialHint
        {
            get
            {
                if (!IsSpecialQuestionOpen) return "";
                if (SelectedPlayerIndex < 0) return "Choose who plays";
                if (SpecialAmount is not { } amount) return "The amount must be a number above 0";
                var score = SelectedPlayer.Score;
                var hint = $"{SelectedPlayer.Name}: + {score + amount}   − {score - amount}";
                if (!IsBidOpen) return hint;
                // A Daily Double: up to the score, or to the highest price of the round if the player has less.
                var (low, high) = IsDailyDoubleOpen ? (RoundPrices().Min(), RoundPrices().Max()) : (CurrentQuestion.Price, CurrentQuestion.Price);
                if (amount < low) return $"{hint}   · below {low}";
                return amount > Math.Max(score, high) ? $"{hint}   · more than the player has ({score})" : hint;
            }
        }

        public RelayCommand ChooseSpecialPlayerCommand { get; private set; }
        public RelayCommand SetSpecialAmountCommand { get; private set; }

        private void InitSpecialCommands()
        {
            ChooseSpecialPlayerCommand = new RelayCommand(p => ChooseSpecialPlayer(Convert.ToInt32(p)));
            SetSpecialAmountCommand = new RelayCommand(a => { if (IsSpecialQuestionOpen) ScoreBoardText = Convert.ToInt32(a).ToString(CultureInfo.InvariantCulture); });
        }

        private void ChooseSpecialPlayer(int index)
        {
            if (!IsSpecialQuestionOpen || index < 0 || index >= Players.Count) return;
            for (var i = 0; i < Players.Count; i++) Players[i].isSelected = Players[i].isInQueue = i == index;
            SelectedPlayerIndex = index;
        }

        /// <summary>Ready of a Cat or an Auction: the player's time starts, once, when it is known who plays and for how much.</summary>
        private void StartSpecialAnswer()
        {
            if (!CanStartSpecialAnswer || SpecialAmount is not { } amount) return;
            Log($"{CurrentQuestion.SpecialityType}: plays for {amount}", SelectedPlayerIndex);
            ReadyToCollectAnswers = true; // the play screen lights the player up, as after a press
            StartQuestionTimer();
            OnPropertyChanged(nameof(CanStartSpecialAnswer));
        }

        public bool CanStartSpecialAnswer => IsSpecialQuestionOpen && !_questionTimerUsed && SelectedPlayerIndex >= 0 && IsSpecialAmountValid;

        /// <summary>The price of a Cat is what it is played for; the results file records it with the question.</summary>
        private void KeepCatPrice()
        {
            if (IsSpecialQuestionOpen && !IsBidOpen && SpecialAmount is { } amount) CurrentQuestion.SpecialityCatPrice = amount;
        }

        private void NotifySpecial()
        {
            OnPropertyChanged(nameof(IsSpecialQuestionOpen));
            OnPropertyChanged(nameof(IsAuctionOpen));
            OnPropertyChanged(nameof(IsBidOpen));
            OnPropertyChanged(nameof(IsDailyDoubleIntro));
            OnPropertyChanged(nameof(IsWaitingForButtons));
            OnPropertyChanged(nameof(IsManualChoiceShown));
            OnPropertyChanged(nameof(IsSpecialAmountValid));
            OnPropertyChanged(nameof(IsAvailableForScoreChange));
            OnPropertyChanged(nameof(CanStartSpecialAnswer));
            OnPropertyChanged(nameof(SpecialTitle));
            OnPropertyChanged(nameof(SpecialAmountOptions));
            OnPropertyChanged(nameof(SpecialHint));
        }
    }
}
