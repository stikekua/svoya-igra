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
    /// A Cat or an Auction: one player answers it. The host sees the scores, clicks who plays and sets for how much
    /// (a Cat: the lowest or the highest price of the round; an Auction: the bid), then + or − as for any question.
    /// The buttons do not choose anybody. The amount is <see cref="ScoreBoardText"/>, so there is one price to score with.
    /// </summary>
    public partial class GameViewModel
    {
        /// <summary>An amount offered as a button: the prices of a Cat, or the start price and the whole score in an Auction.</summary>
        public sealed record SpecialAmountOption(string Label, int Amount, bool IsChosen);

        public bool IsSpecialQuestionOpen =>
            IsQuestion && _resultsRound != GameResultsFile.FinalRound && CurrentQuestion is { IsSpecial: true };

        public bool IsAuctionOpen => IsSpecialQuestionOpen && CurrentQuestion.SpecialityType == SpecialityTypesEnum.Auction;

        /// <summary>A regular question nobody answers yet: Ready turns the buttons on.</summary>
        public bool IsWaitingForButtons => IsWaitingForAnswer && !IsSpecialQuestionOpen && !IsChoiceDecided;

        /// <summary>Manual mode picks who answers a regular question; a Cat or an Auction has its own choice.</summary>
        public bool IsManualChoiceShown => IsManualSelection && !IsSpecialQuestionOpen && !IsChoiceDecided;

        private int? SpecialAmount =>
            int.TryParse(ScoreBoardText, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount > 0 ? amount : null;

        public bool IsSpecialAmountValid => SpecialAmount != null;

        public string SpecialTitle => IsAuctionOpen ? "Auction: who bids the most?" : "Cat in a bag: who gets it?";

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
                    var prices = (CurrentRoundQuestions ?? []).SelectMany(t => t.Questions).Select(q => q.Price).DefaultIfEmpty(CurrentQuestion.Price).ToList();
                    options.Add(("Min", prices.Min()));
                    options.Add(("Max", prices.Max()));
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
                if (!IsAuctionOpen) return hint;
                if (amount < CurrentQuestion.Price) return $"{hint}   · below the price {CurrentQuestion.Price}";
                return amount > Math.Max(score, CurrentQuestion.Price) ? $"{hint}   · more than the player has ({score})" : hint;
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
            if (IsSpecialQuestionOpen && !IsAuctionOpen && SpecialAmount is { } amount) CurrentQuestion.SpecialityCatPrice = amount;
        }

        private void NotifySpecial()
        {
            OnPropertyChanged(nameof(IsSpecialQuestionOpen));
            OnPropertyChanged(nameof(IsAuctionOpen));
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
