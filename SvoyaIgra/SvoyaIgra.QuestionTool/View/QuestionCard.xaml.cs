using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.View;

public partial class QuestionCard : UserControl
{
    public QuestionCard() => InitializeComponent();

    /// <summary>A topic was just begun: its name is what is missing.</summary>
    private void OnNewTopicNameVisible(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox { IsVisible: true, Text: "" } name) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => name.Focus());
    }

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
