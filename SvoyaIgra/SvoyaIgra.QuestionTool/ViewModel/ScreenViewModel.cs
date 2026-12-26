using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <summary>A screen of the menu.</summary>
public abstract partial class ScreenViewModel(ErrorStripViewModel errors) : ObservableObject
{
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>It works also while another screen is shown: a dot in the menu says so.</summary>
    [ObservableProperty]
    private bool _isActive;

    partial void OnIsBusyChanged(bool value) => OnBusyChanged();

    /// <summary>For the commands that are off while the screen is busy.</summary>
    protected virtual void OnBusyChanged() { }

    protected ErrorStripViewModel Errors { get; } = errors;

    /// <summary>Reads what the screen shows: every time it is opened and by «Обновить».</summary>
    [RelayCommand]
    public abstract Task OpenAsync();

    /// <summary>Busy while it runs; an exception goes to the strip. False if it failed or if something is running already.</summary>
    protected async Task<bool> RunAsync(Func<Task> action)
    {
        if (IsBusy) return false;
        IsBusy = true;
        Errors.Close();
        try
        {
            await action();
            return true;
        }
        catch (Exception e)
        {
            Errors.Show(e);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>A name for a topic or an author that the database takes.</summary>
    protected static bool IsName(string? name) => name?.Trim() is { Length: > 0 and <= Shared.Constants.DbConstants.StringLength };

    protected static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
