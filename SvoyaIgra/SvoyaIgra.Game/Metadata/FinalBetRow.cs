using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Game.Metadata
{
    /// <summary>One player's line in the final's bets table: the bet, then ✓ or ✗ once.</summary>
    public class FinalBetRow : ViewModelBase
    {
        public FinalBetRow(int playerIndex, string name, string colorCode, int score, bool isLocked)
        {
            PlayerIndex = playerIndex;
            Name = name;
            ColorCode = colorCode;
            _score = score;
            _isPlaying = FinalRules.CanBet(score);
            _isLocked = isLocked;
            if (isLocked) _resultText = "recorded";
        }

        public int PlayerIndex { get; }
        public string Name { get; }
        public string ColorCode { get; }

        int _score;
        public int Score
        {
            get => _score;
            set { if (_score == value) return; _score = value; OnPropertyChanged(); NotifyBet(); }
        }

        bool _isPlaying;
        /// <summary>Only a player with points plays the final: decided when the table is built (or a correction changes it
        /// before the bet), so a player who bets everything and loses still shows the result, not "does not play".</summary>
        public bool IsPlaying
        {
            get => _isPlaying;
            set { if (_isPlaying == value) return; _isPlaying = value; OnPropertyChanged(); }
        }

        int? _bet;
        /// <summary>From 1 to the score; null while nothing is written down.</summary>
        public int? Bet
        {
            get => _bet;
            set { if (_bet == value) return; _bet = value; OnPropertyChanged(); NotifyBet(); }
        }

        /// <summary>A bet that can be played is written down.</summary>
        public bool IsBetMade => FinalRules.IsBet(Bet, Score);

        /// <summary>Something is written down that is no bet: 0, or more than the player has.</summary>
        public bool IsBetWrong => Bet != null && !IsBetMade;

        private void NotifyBet()
        {
            OnPropertyChanged(nameof(IsBetMade));
            OnPropertyChanged(nameof(IsBetWrong));
        }

        bool _isLocked;
        public bool IsLocked
        {
            get => _isLocked;
            set { if (_isLocked == value) return; _isLocked = value; OnPropertyChanged(); }
        }

        string _resultText = "";
        public string ResultText
        {
            get => _resultText;
            set { if (_resultText == value) return; _resultText = value; OnPropertyChanged(); }
        }
    }
}
