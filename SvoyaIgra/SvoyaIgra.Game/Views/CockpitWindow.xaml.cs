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

        private void ListView_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            var lv = (ListView)sender;
            lv.ScrollIntoView(lv.SelectedItem);
        }

        /// <summary>
        /// Question panel keys, under the left hand: Space = ready to collect answers, Q = +, E = −,
        /// C = close question, Esc = hide the panel.
        /// Handled before any focused button, so Space never clicks one; typing in a text box is left alone.
        /// </summary>
        private void QuestionPanel_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (DataContext is not GameViewModel vm || !vm.IsQuestionPanelShown) return;
            if (Keyboard.FocusedElement is TextBoxBase || Keyboard.Modifiers != ModifierKeys.None) return;

            switch (e.Key)
            {
                case Key.Space:
                    if (!e.IsRepeat && vm.IsWaitingForAnswer) vm.SetReadyForAnswersCommand.Execute(null);
                    break;
                case Key.Q:
                    if (!e.IsRepeat && vm.IsAvailableForScoreChange) vm.ChangePlayerScoreCommand.Execute("+");
                    break;
                case Key.E:
                    if (!e.IsRepeat && vm.IsAvailableForScoreChange) vm.ChangePlayerScoreCommand.Execute("-");
                    break;
                case Key.C:
                    if (!e.IsRepeat) vm.CloseQuestionCommand.Execute(null);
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
