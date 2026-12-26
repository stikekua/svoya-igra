using System.Windows.Threading;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>The bank and the drafts belong to the thread of the window; the agents come from others.</summary>
public interface IUiThread
{
    Task<T> RunAsync<T>(Func<Task<T>> action);

    void Post(Action action);
}

public sealed class UiThread(Dispatcher dispatcher) : IUiThread
{
    public Task<T> RunAsync<T>(Func<Task<T>> action) => dispatcher.InvokeAsync(action).Task.Unwrap();

    public void Post(Action action) => dispatcher.BeginInvoke(action);
}
