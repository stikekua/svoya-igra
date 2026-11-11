using System.Windows.Controls;
using System.Windows.Input;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Game.ViewModels;

namespace SvoyaIgra.Game.Views.QuestionsSetup;

public partial class CellPanel : UserControl
{
    public CellPanel() => InitializeComponent();

    /// <summary>A Cat from the double-clicked topic.</summary>
    private void CatTopic_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is QuestionsSetupViewModel vm && (sender as ListBox)?.SelectedItem is TopicOptionDto topic)
            vm.CatFromTopicCommand.Execute(topic);
    }
}
