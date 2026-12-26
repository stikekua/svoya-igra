using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SvoyaIgra.Game.Views.QuestionsSetup;

public partial class RoundsBox : UserControl
{
    public RoundsBox() => InitializeComponent();

    /// <summary>The wheel over a closed box scrolls the list around it: it must not change the bank.</summary>
    private void Box_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (((ComboBox)sender).IsDropDownOpen) return;
        e.Handled = true;
        (Parent as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
    }
}
