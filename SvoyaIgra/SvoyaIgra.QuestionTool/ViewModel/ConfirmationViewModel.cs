using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <summary>A question to the user in the place it is about, before something that cannot be taken back.</summary>
public partial class ConfirmationViewModel : ObservableObject
{
    private Func<Task>? _action;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _text = "";

    /// <summary>What the button says that does it.</summary>
    [ObservableProperty]
    private string _actionText = "";

    public void Ask(string text, string actionText, Func<Task> action) => (Text, ActionText, _action, IsOpen) = (text, actionText, action, true);

    [RelayCommand]
    private Task ConfirmAsync()
    {
        var action = _action;
        Cancel();
        return action?.Invoke() ?? Task.CompletedTask;
    }

    [RelayCommand]
    public void Cancel() => (IsOpen, _action) = (false, null);
}
