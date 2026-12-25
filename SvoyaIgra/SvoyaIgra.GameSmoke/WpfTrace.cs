using System.Diagnostics;
using System.Text.RegularExpressions;

namespace SvoyaIgra.GameSmoke;

/// <summary>
/// What WPF tells only a debugger: a binding that failed, a resource that is not there. The game goes on, but something is
/// not shown as it was meant. Every different message counts once.
/// </summary>
public static partial class WpfTrace
{
    private static readonly Dictionary<string, int> Seen = [];

    public static void Start()
    {
        PresentationTraceSources.Refresh(); // without a debugger the sources are off until they are asked for
        var listener = new Listener();
        foreach (var source in new[] { PresentationTraceSources.DataBindingSource, PresentationTraceSources.ResourceDictionarySource })
        {
            source.Switch.Level = SourceLevels.Warning;
            source.Listeners.Add(listener);
        }
    }

    /// <summary>The different messages with how often each came.</summary>
    public static List<string> Messages()
    {
        lock (Seen) return Seen.Select(m => $"{m.Value}x {m.Key}").ToList();
    }

    private sealed partial class Listener : TraceListener
    {
        public override void TraceEvent(TraceEventCache? cache, string source, TraceEventType type, int id, string? format, params object?[]? args) =>
            Add(source, id, args is { Length: > 0 } ? string.Format(format ?? "", args) : format);

        public override void TraceEvent(TraceEventCache? cache, string source, TraceEventType type, int id, string? message) => Add(source, id, message);

        private static void Add(string source, int id, string? message)
        {
            // The hash codes of the objects differ, the stack of the exception says nothing.
            var text = $"{source} {id}: {HashCodes().Replace((message ?? "").Split("   at ")[0], "").ReplaceLineEndings(" ").Trim()}";
            lock (Seen) Seen[text] = Seen.GetValueOrDefault(text) + 1;
        }

        public override void Write(string? message) { }
        public override void WriteLine(string? message) { }

        [GeneratedRegex(@"\s*\(?(HashCode|hash)=\d+\)?;?")]
        private static partial Regex HashCodes();
    }
}
