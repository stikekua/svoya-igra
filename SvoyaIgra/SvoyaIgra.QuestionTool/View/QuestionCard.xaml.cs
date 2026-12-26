using System.Windows;
using System.Windows.Controls;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.View;

public partial class QuestionCard : UserControl
{
    public QuestionCard() => InitializeComponent();

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var paths = e.Data.GetData(DataFormats.FileDrop) as string[] ?? [];
        await ((MediaPlaceViewModel)((FrameworkElement)sender).DataContext).DropAsync(paths);
    }
}
