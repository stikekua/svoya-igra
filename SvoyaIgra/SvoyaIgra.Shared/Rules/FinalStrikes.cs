namespace SvoyaIgra.Shared.Rules;

/// <summary>
/// The strikes of the final: the players strike topics out in turn, the lowest score first, until one is left; that one is
/// the final. Topics are known by their order on the board, players by their index.
/// </summary>
public sealed class FinalStrikes
{
    private IReadOnlyList<int> _topics = [];
    private readonly List<(int Topic, int Player)> _strikes = [];

    /// <summary>The order of the players, fixed at the first strike: a correction meanwhile does not change whose turn it is.</summary>
    private List<int>? _turns;

    /// <summary>The final was played before (a crash): it is the final at once, the others count as struck by nobody.</summary>
    private int? _played;

    /// <summary>The final question was opened: the strikes cannot change any more.</summary>
    public bool IsOpened { get; private set; }

    public bool HasTopics => _topics.Count > 0;
    public int Left => _topics.Count(t => !IsStruck(t));
    public bool CanStrike => !IsOpened && Left > 1;
    public bool CanUndo => !IsOpened && _strikes.Count > 0;
    public bool CanOpen => Left == 1;

    /// <summary>The one topic left, or null.</summary>
    public int? Last => CanOpen ? _topics.First(t => !IsStruck(t)) : null;

    public bool IsStruck(int topic) => _played is { } played ? topic != played : _strikes.Any(s => s.Topic == topic);

    /// <summary>Whose turn it was; null for a topic not struck, or struck because another was played.</summary>
    public int? StruckBy(int topic) => _strikes.Where(s => s.Topic == topic).Select(s => (int?)s.Player).FirstOrDefault();

    /// <summary>The final's topics from the board; the strikes of topics still there are kept (one was replaced during the game).</summary>
    public void SetTopics(IReadOnlyList<int> topics, int? played)
    {
        _topics = topics;
        _played = played;
        if (played != null) IsOpened = true;
        _strikes.RemoveAll(s => played != null || !topics.Contains(s.Topic));
    }

    /// <summary>Whose turn it is: the lowest score first (then the lower index), in turn; null when nothing can be struck.</summary>
    public int? Turn(IReadOnlyList<int> scores)
    {
        if (!CanStrike || scores.Count == 0) return null;
        var turns = _turns?.Count == scores.Count ? _turns : TurnsBy(scores); // another number of players: another game
        return turns[_strikes.Count % turns.Count];
    }

    /// <summary>Strikes the topic on the player whose turn it is; false if it is struck already or nothing can be struck.</summary>
    public bool Strike(int topic, IReadOnlyList<int> scores)
    {
        if (Turn(scores) is not { } player || !_topics.Contains(topic) || IsStruck(topic)) return false;
        if (_strikes.Count == 0) _turns = TurnsBy(scores);
        _strikes.Add((topic, player));
        return true;
    }

    /// <summary>The last strike back (a wrong click); returns its topic.</summary>
    public int? Undo()
    {
        if (!CanUndo) return null;
        var (topic, _) = _strikes[^1];
        _strikes.RemoveAt(_strikes.Count - 1);
        if (_strikes.Count == 0) _turns = null;
        return topic;
    }

    /// <summary>The final question is opened; true the first time.</summary>
    public bool Open()
    {
        if (!CanOpen || IsOpened) return false;
        return IsOpened = true;
    }

    /// <summary>A new game: no topics, nothing opened.</summary>
    public void Reset()
    {
        _topics = [];
        _strikes.Clear();
        _turns = null;
        _played = null;
        IsOpened = false;
    }

    private static List<int> TurnsBy(IReadOnlyList<int> scores) => Enumerable.Range(0, scores.Count).OrderBy(i => scores[i]).ThenBy(i => i).ToList();
}
