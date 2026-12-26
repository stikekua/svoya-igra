using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;

namespace SvoyaIgra.QuestionTool.Services;

public sealed class ToolDialogs : IToolDialogs
{
    public string? PickFile(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public void OpenFolder(string path) => Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path } });

    public void CopyText(string text) => Clipboard.SetText(text);
}
