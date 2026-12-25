using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared;

namespace SvoyaIgra.Game.Services;

/// <summary>What the host is told besides the game itself.</summary>
public interface IHostMessages
{
    /// <summary>Something failed: a strip in the cockpit and a line in the game log; the game goes on. From any thread.</summary>
    /// <param name="what">What was being done; null: named after the method of the game it happened in.</param>
    void Error(string what, Exception e);

    /// <summary>A line for the log for every error worth one, and the whole exception for the log file.</summary>
    event Action<string, Exception> Reported;

    bool Confirm(string question, string title);
}

/// <summary>Bound by the strip at the bottom of the cockpit and of the Question setup.</summary>
public sealed class HostMessages : ViewModelBase, IHostMessages
{
    private readonly ErrorStrip _strip = new(TimeProvider.System);

    public HostMessages() => DismissCommand = new RelayCommand(_ => { _strip.Dismiss(); Changed(); });

    public string ErrorText => _strip.Text;
    public bool HasError => _strip.Text.Length > 0;
    public RelayCommand DismissCommand { get; }

    public event Action<string, Exception> Reported;

    public void Error(string what, Exception e)
    {
        var line = $"{what ?? PlaceOf(e)}: {e.Message}";
        var isNew = _strip.Report(line);
        Changed();
        if (isNew) Reported?.Invoke(line, e);
    }

    public bool Confirm(string question, string title) =>
        MessageBox.Show(question, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private void Changed()
    {
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
    }

    /// <summary>The innermost method of our own code on the stack.</summary>
    private static string PlaceOf(Exception e)
    {
        var method = new StackTrace(e).GetFrames().Select(f => f.GetMethod()).FirstOrDefault(m => m?.DeclaringType?.Namespace?.StartsWith("SvoyaIgra") == true);
        if (method == null) return "Error";
        // A lambda or an async method is called <Name>b__1 or is a class <Name>d__1 of its own.
        var written = Regex.Match($"{method.DeclaringType!.Name}.{method.Name}", @"<(\w+)>");
        var type = method.DeclaringType;
        while (type.DeclaringType is { } outer) type = outer;
        return $"{type.Name}.{(written.Success ? written.Groups[1].Value : method.Name)}";
    }
}
