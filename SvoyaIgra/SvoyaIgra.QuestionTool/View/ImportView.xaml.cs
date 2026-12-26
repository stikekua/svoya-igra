using System.IO;
using System.Windows;
using System.Windows.Controls;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.View;

public partial class ImportView : UserControl
{
    public ImportView() => InitializeComponent();

    private static string? CsvOf(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files && Path.GetExtension(files[0]).Equals(".csv", StringComparison.OrdinalIgnoreCase)
            ? files[0] : null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = CsvOf(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (CsvOf(e) is { } path) await ((ImportViewModel)DataContext).LoadAsync(path);
    }
}
