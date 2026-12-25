namespace SvoyaIgra.Shared;

/// <summary>
/// The error the host sees at the bottom of the cockpit: the last one, until it is put away. The same one again soon only
/// counts up, so a timer that fails ten times a second fills neither the strip nor the log.
/// </summary>
public sealed class ErrorStrip(TimeProvider time)
{
    public static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private readonly object _gate = new(); // errors come from the button server's thread too
    private string _error = "";
    private int _count;
    private DateTimeOffset _last;

    /// <summary>Empty when there is nothing to show.</summary>
    public string Text { get; private set; } = "";

    /// <summary>True for an error worth a line in the log: another one, or the same after a while.</summary>
    public bool Report(string error)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            var again = error == _error && now - _last < Soon;
            (_error, _count, _last) = (error, again ? _count + 1 : 1, now);
            Text = _count == 1 ? error : $"{error}  ({_count}x)";
            return !again;
        }
    }

    /// <summary>The host has read it. The same error soon after is shown again, but not logged again.</summary>
    public void Dismiss()
    {
        lock (_gate) Text = "";
    }
}
