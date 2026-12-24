using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;

namespace SvoyaIgra.Game.Views.Cockpit
{
    public partial class SpecialPanel : UserControl
    {
        /// <summary>Tag of a box that takes only digits: the keys of the question panel (Q, E, Space…) work in it too.</summary>
        public const string DigitsOnly = "digits";

        public SpecialPanel() => InitializeComponent();

        private void Amount_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = !e.Text.All(char.IsAsciiDigit);
    }
}
