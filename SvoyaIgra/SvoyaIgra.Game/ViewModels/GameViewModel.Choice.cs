using System;
using System.Collections.Generic;
using System.Linq;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.MultimediaProvider;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Game.ViewModels
{
    /// <summary>An option of the open Choice question, on the play screen and in the cockpit.</summary>
    public class ChoiceOption(int index, string text, bool isRight) : ViewModelBase
    {
        public int Index { get; } = index;
        public string Letter { get; } = ChoiceQuestion.Letter(index);
        /// <summary>The key that chooses it in the question panel.</summary>
        public string Key { get; } = $"({index + 1})";
        public string Text { get; } = text;
        public bool IsRight { get; } = isRight;

        private bool _isStruck;
        /// <summary>A player named it and it was wrong.</summary>
        public bool IsStruck
        {
            get => _isStruck;
            set { if (value == _isStruck) return; _isStruck = value; OnPropertyChanged(nameof(IsStruck)); }
        }

        private bool _isRevealed;
        /// <summary>The right option, shown to everybody.</summary>
        public bool IsRevealed
        {
            get => _isRevealed;
            set { if (value == _isRevealed) return; _isRevealed = value; OnPropertyChanged(nameof(IsRevealed)); }
        }
    }

    /// <summary>
    /// A question with 3 or 4 options. A player presses and names one, the host clicks it: the right one lights up and
    /// gives the points; a wrong one is struck out, takes them, and the next player answers. When only the right one is
    /// left it is shown and nobody gets it for free.
    /// </summary>
    public partial class GameViewModel
    {
        private ChoiceQuestion _choice;

        /// <summary>The options of the open question; none when its text has none that can be played (then it is a text question to look at).</summary>
        public IReadOnlyList<ChoiceOption> ChoiceOptions { get; private set; } = [];

        /// <summary>The question without the lines of its options.</summary>
        public string ChoiceText => _choice?.Text ?? CurrentQuestion?.QuestionText ?? "";

        /// <summary>What the question panel shows as the text: the options have their own buttons there.</summary>
        public string QuestionPanelText => IsChoiceQuestionOpen ? ChoiceText : CurrentQuestion?.QuestionText;

        /// <summary>A question with options that can be played is open, also in the final.</summary>
        public bool IsChoiceQuestionOpen => IsQuestion && CurrentQuestion?.QuestionType == QuestionTypeEnum.Choice && ChoiceOptions.Count > 0;

        /// <summary>The right option is on the screen: nobody answers any more.</summary>
        public bool IsChoiceDecided => IsChoiceQuestionOpen && ChoiceOptions.Any(o => o.IsRevealed);

        /// <summary>Somebody answers and the host may click the option they named.</summary>
        public bool CanChooseOption => IsChoiceQuestionOpen && !IsChoiceDecided && IsAvailableForScoreChange;

        public RelayCommand ChooseOptionCommand { get; private set; }
        public RelayCommand ShowChoiceAnswerCommand { get; private set; }

        private void InitChoiceCommands()
        {
            ChooseOptionCommand = new RelayCommand(i => ChooseOption(Convert.ToInt32(i)));
            ShowChoiceAnswerCommand = new RelayCommand(_ => ShowAnswer(), _ => IsChoiceQuestionOpen && !IsAnswerShown && CanShowAnswer);
        }

        private void LoadChoice()
        {
            _choice = ChoiceQuestion.Parse(CurrentQuestion.QuestionText, CurrentQuestion.QuestionAnswer, out var problem);
            if (problem != null) Log($"Options of {CurrentQuestion.TopicName} {CurrentQuestion.Price} cannot be played: {problem}");
            ChoiceOptions = _choice?.Options.Select((text, i) => new ChoiceOption(i, text, i == _choice.RightIndex)).ToList() ?? [];
            // A picture is optional here, so only a link that leads nowhere is reported.
            ShowChoicePicture();
            NotifyLayout();
        }

        private void ShowChoicePicture()
        {
            if (Guid.TryParse(CurrentQuestion.MediaLink, out var media) && media != Guid.Empty) ShowPictureInQuestionMethod(MultimediaForEnum.Question);
        }

        /// <summary>The host clicks the option the player named (its button, or the keys 1–4).</summary>
        public void ChooseOption(int index)
        {
            if (!CanChooseOption || index < 0 || index >= ChoiceOptions.Count) return;
            var option = ChoiceOptions[index];
            if (option.IsStruck) return;
            Log($"{option.Letter}: {option.Text}", SelectedPlayerIndex);
            if (option.IsRight)
            {
                ChangePlayerScoreMethod("+");
                return;
            }
            option.IsStruck = true;
            if (ChoiceOptions.Count(o => !o.IsStruck) == 1) RevealChoice();
            ChangePlayerScoreMethod("-");
        }

        /// <summary>The right option lights up on the play screen; the time stops.</summary>
        private void RevealChoice()
        {
            if (!IsChoiceQuestionOpen) return;
            foreach (var option in ChoiceOptions) option.IsRevealed = option.IsRight;
            QuestionTime.Stop();
            NotifySpecial();
            NotifyChoice();
        }

        private void NotifyChoice()
        {
            OnPropertyChanged(nameof(ChoiceOptions));
            OnPropertyChanged(nameof(ChoiceText));
            OnPropertyChanged(nameof(QuestionPanelText));
            OnPropertyChanged(nameof(IsChoiceQuestionOpen));
            OnPropertyChanged(nameof(IsChoiceDecided));
            OnPropertyChanged(nameof(CanChooseOption));
        }
    }
}
