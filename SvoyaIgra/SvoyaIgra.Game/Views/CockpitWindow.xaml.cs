using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SvoyaIgra.Game.ViewModels;

namespace SvoyaIgra.Game
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class CockpitWindow : Window
    {
        public CockpitWindow()
        {
            InitializeComponent();
            PreviewKeyDown += QuestionPanel_PreviewKeyDown;
        }

        /// <summary>
        /// Overlay keys. Button test: Space = reset, Esc = end. Setup overlay: Esc = close.
        /// Question panel, under the left hand: Space = ready to collect answers, Q = +, E = −,
        /// C = close question, 1–4 = the option the player named, Esc = hide the panel.
        /// Handled before any focused button, so Space never clicks one; typing in a text box is left alone,
        /// but the amount of a Cat or an Auction takes only digits, so the letters and Space stay keys there.
        /// </summary>
        private void QuestionPanel_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (DataContext is not GameViewModel vm || Keyboard.Modifiers != ModifierKeys.None) return;

            // Button test first: it may run on top of the Setup overlay (first Esc ends it, the next closes Setup).
            if (vm.IsButtonTestRunning)
            {
                if (e.Key == Key.Escape) vm.EndButtonTestCommand.Execute(null);
                else if (e.Key == Key.Space) // the overlay has no text box; focus may still sit in a name field under it
                {
                    if (!e.IsRepeat) vm.ResetButtonTestCommand.Execute(null);
                }
                else return;
                e.Handled = true;
                return;
            }

            if (vm.IsScoreCorrectionShown)
            {
                if (e.Key == Key.Escape) vm.HideScoreCorrectionCommand.Execute(null);
                // Focus stays on + or − after a click: Space (the Ready habit) or Enter must not record it again.
                else if (e.Key is Key.Space or Key.Enter && e.OriginalSource is not TextBoxBase) { }
                else return;
                e.Handled = true;
                return;
            }

            // Esc types nothing, so it also works from a name field.
            if (vm.IsSetupOverlayShown && e.Key == Key.Escape)
            {
                vm.HideSetupCommand.Execute(null);
                e.Handled = true;
                return;
            }
            if (vm.IsNoteShown)
            {
                if (e.Key == Key.Escape) { vm.HideNoteCommand.Execute(null); e.Handled = true; }
                return; // typing the note
            }
            if (!vm.IsQuestionPanelShown || Keyboard.FocusedElement is TextBoxBase { Tag: not Views.Cockpit.SpecialPanel.DigitsOnly }) return;

            switch (e.Key)
            {
                case Key.Space:
                    if (!e.IsRepeat && (vm.IsWaitingForAnswer || vm.IsSpecialQuestionOpen)) vm.SetReadyForAnswersCommand.Execute(null);
                    if (Keyboard.FocusedElement is TextBoxBase) Focus(); // the bid is typed: the next digits choose an option
                    break;
                case Key.Q:
                    if (!e.IsRepeat && vm.IsAvailableForScoreChange) vm.ChangePlayerScoreCommand.Execute("+");
                    break;
                case Key.E:
                    if (!e.IsRepeat && vm.IsAvailableForScoreChange) vm.ChangePlayerScoreCommand.Execute("-");
                    break;
                case Key.A:
                    if (e.IsRepeat) break;
                    if (vm.ShowTextAnswerCommand.CanExecute(null)) vm.ShowTextAnswerCommand.Execute(null);
                    if (vm.ShowChoiceAnswerCommand.CanExecute(null)) vm.ShowChoiceAnswerCommand.Execute(null);
                    break;
                case Key.C:
                    if (!e.IsRepeat) vm.CloseQuestionCommand.Execute(null);
                    break;
                case Key.N:
                    if (!e.IsRepeat) vm.ShowNoteCommand.Execute(null);
                    break;
                case >= Key.D1 and <= Key.D4 when vm.IsChoiceQuestionOpen && Keyboard.FocusedElement is not TextBoxBase:
                    if (!e.IsRepeat) vm.ChooseOption(e.Key - Key.D1);
                    break;
                case >= Key.NumPad1 and <= Key.NumPad4 when vm.IsChoiceQuestionOpen && Keyboard.FocusedElement is not TextBoxBase:
                    if (!e.IsRepeat) vm.ChooseOption(e.Key - Key.NumPad1);
                    break;
                case Key.Escape:
                    vm.DismissQuestionPanelCommand.Execute(null);
                    break;
                default:
                    return;
            }
            e.Handled = true;
        }
    }
}
