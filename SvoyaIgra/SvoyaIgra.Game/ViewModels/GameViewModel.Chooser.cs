using System.Collections.Generic;
using System.Linq;
using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Game.ViewModels
{
    /// <summary>The cockpit's hint who chooses the next question (<see cref="QuestionChooser"/> has the rules); it holds nothing back.</summary>
    public partial class GameViewModel
    {
        private QuestionChooser Chooser =>
            QuestionChooser.Of(_results.Current?.Events ?? [], _resultsRound, Players.Select(p => p.Score).ToList());

        /// <summary>On a round board with something left to choose.</summary>
        public bool IsChooserShown =>
            IsRoundBoardPhase && !IsQuestion && CurrentRoundQuestions?.Any(t => t.Questions.Any(q => q.NotYetAsked)) == true;

        public IReadOnlyList<Player> Choosers => Chooser.Players.Select(i => Players[i]).ToList();

        public string ChooserReason =>
            Chooser is not { Answered: false } start ? "answered last"
            : start.Players.Count == 1 ? "lowest score, starts the round"
            : "equal lowest scores: you decide who starts";

        private void NotifyChooser()
        {
            OnPropertyChanged(nameof(IsChooserShown));
            OnPropertyChanged(nameof(Choosers));
            OnPropertyChanged(nameof(ChooserReason));
        }
    }
}
