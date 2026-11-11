using System.Windows.Controls;
using System.Windows.Input;
using SvoyaIgra.Game.ViewModels;

namespace SvoyaIgra.Game.Views.QuestionsSetup;

public partial class CheckStep : UserControl
{
    public CheckStep() => InitializeComponent();

    private void Problems_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is QuestionsSetupViewModel vm && (sender as ListBox)?.SelectedItem is { } problem)
            vm.GoToProblemCommand.Execute(problem);
    }
}
