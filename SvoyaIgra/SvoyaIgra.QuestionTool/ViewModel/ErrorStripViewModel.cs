using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <summary>The strip at the bottom of the window: red for an error, quiet for a remark. The program works on under it.</summary>
public partial class ErrorStripViewModel : ObservableObject
{
    [ObservableProperty]
    private string? _text;

    [ObservableProperty]
    private bool _isError;

    /// <summary>A remark, for example a name that is taken.</summary>
    public void Show(string text) => (IsError, Text) = (false, text);

    public void ShowError(string text) => (IsError, Text) = (true, text);

    /// <summary>With the innermost reason: Entity Framework's own message only says to look there.</summary>
    public void Show(Exception e)
    {
        var inner = e.GetBaseException();
        ShowError(inner == e || e.Message.Contains(inner.Message) ? e.Message : $"{e.Message} {inner.Message}");
    }

    [RelayCommand]
    public void Close() => Text = null;
}
