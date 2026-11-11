using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SvoyaIgra.Game.Views.Cockpit;

public partial class NotePanel : UserControl
{
    public NotePanel() => InitializeComponent();

    /// <summary>The text box gets the keyboard as soon as the note box shows.</summary>
    private void NotePanel_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Text.Focus());
    }
}
