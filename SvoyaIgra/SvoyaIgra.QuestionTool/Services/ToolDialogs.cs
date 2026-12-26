using System.Diagnostics;
using System.Windows;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.Services;

public sealed class ToolDialogs : IToolDialogs
{
    public string? PickFile(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? SaveFile(string title, string filter, string name)
    {
        var dialog = new SaveFileDialog { Title = title, Filter = filter, FileName = name };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public void ShowPreview(PreviewViewModel preview) => new PreviewWindow(preview) { Owner = Application.Current.MainWindow }.Show();

    public void OpenFolder(string path) => Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path } });

    public void RecycleFolder(string path) =>
        FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);

    public void CopyText(string text) => Clipboard.SetText(text);

    public void OpenPage(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
