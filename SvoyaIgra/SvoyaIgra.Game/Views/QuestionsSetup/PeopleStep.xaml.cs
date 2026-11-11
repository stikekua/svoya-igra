using System.Windows;
using System.Windows.Controls;
using SvoyaIgra.Game.ViewModels;

namespace SvoyaIgra.Game.Views.QuestionsSetup;

public partial class PeopleStep : UserControl
{
    public PeopleStep() => InitializeComponent();

    /// <summary>A team name is saved when the host leaves its box (or presses Enter).</summary>
    private void TeamName_LostFocus(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TeamSetup team && team.RenameCommand.CanExecute(null))
            team.RenameCommand.Execute(null);
    }
}
