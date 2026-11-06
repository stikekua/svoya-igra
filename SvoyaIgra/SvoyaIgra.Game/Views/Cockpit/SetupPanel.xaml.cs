using System.Windows.Controls;

namespace SvoyaIgra.Game.Views.Cockpit;

public partial class SetupPanel : UserControl
{
    public SetupPanel()
    {
        InitializeComponent();
    }

    /// <summary>Keeps the newest log line in view.</summary>
    private void Log_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var list = (ListView)sender;
        if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
    }
}
