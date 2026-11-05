namespace SvoyaIgra.Shared.GameResults;

/// <summary>Scores of all players at one step of the game: the start, and after every closed question.</summary>
public sealed record ScorePoint(int Round, IReadOnlyList<int> Scores);

/// <summary>One score change: who, how much, in which round and on which question (null for a manual correction).</summary>
public sealed record SwingStat(int Player, int Delta, int Round, ResultsQuestion? Question);

public sealed record AccuracyStat(int Player, int Right, int Wrong)
{
    public int? Percent => Right + Wrong == 0 ? null : (int)Math.Round(100.0 * Right / (Right + Wrong));
}

public sealed record BestRoundStat(int Player, int Round, int Points);

/// <summary>The largest lead the eventual winner had to overcome, and the round it was at.</summary>
public sealed record ComebackStat(int Player, int Deficit, int Round);

/// <summary>Statistics of one player; <see cref="LedSteps"/> counts closed questions after which the player alone led.</summary>
public sealed record PlayerStat(
    int Player,
    int FinalScore,
    AccuracyStat Accuracy,
    BestRoundStat? BestRound,
    SwingStat? BiggestGain,
    SwingStat? BiggestLoss,
    int LedSteps);

/// <summary>What the History screen shows: the score timeline and a few statistics, from a results file.</summary>
public sealed record GameStatistics(
    IReadOnlyList<ScorePoint> Timeline,
    SwingStat? BiggestGain,
    SwingStat? BiggestLoss,
    int LeadChanges,
    int? LongestLeader,
    int LongestLeadSteps,
    IReadOnlyList<AccuracyStat> Accuracy,
    IReadOnlyList<BestRoundStat> BestRounds,
    ComebackStat? Comeback)
{
    public static GameStatistics From(GameResultsFile results)
    {
        var players = results.Players.Count;
        var events = results.Events.OrderBy(e => e.Seq).ToList();
        var scoreEvents = events
            .Where(e => e.Kind == ResultsEventKind.Score && e.Player is { } p && p >= 0 && p < players)
            .ToList();

        var timeline = BuildTimeline(players, events, scoreEvents);
        var leaders = timeline.Select(Leader).ToList();
        var (leadChanges, longestLeader, longestLeadSteps, ledSteps) = Leads(players, leaders);
        var accuracy = Enumerable.Range(0, players).Select(p => new AccuracyStat(
            p,
            scoreEvents.Count(e => e.Player == p && e.Question != null && e.Delta > 0),
            scoreEvents.Count(e => e.Player == p && e.Question != null && e.Delta < 0))).ToList();
        var bestRounds = FindBestRounds(players, scoreEvents);

        return new GameStatistics(
            timeline,
            BiggestGainOf(scoreEvents),
            BiggestLossOf(scoreEvents),
            leadChanges,
            longestLeader,
            longestLeadSteps,
            accuracy,
            bestRounds,
            FindComeback(timeline))
        {
            Players = Enumerable.Range(0, players).Select(p => new PlayerStat(
                p,
                timeline[^1].Scores[p],
                accuracy[p],
                bestRounds.FirstOrDefault(r => r.Player == p),
                BiggestGainOf(scoreEvents.Where(e => e.Player == p)),
                BiggestLossOf(scoreEvents.Where(e => e.Player == p)),
                ledSteps[p])).ToList(),
        };
    }

    /// <summary>One column of the statistics table: everything about one player.</summary>
    public IReadOnlyList<PlayerStat> Players { get; init; } = [];

    private static SwingStat? BiggestGainOf(IEnumerable<ResultsEvent> events) =>
        events.Where(e => e.Delta > 0).MaxBy(e => e.Delta) is { } gain ? Swing(gain) : null;

    private static SwingStat? BiggestLossOf(IEnumerable<ResultsEvent> events) =>
        events.Where(e => e.Delta < 0).MinBy(e => e.Delta) is { } loss ? Swing(loss) : null;

    private static SwingStat Swing(ResultsEvent e) => new(e.Player!.Value, e.Delta, e.Round, e.Question);

    private static List<ScorePoint> BuildTimeline(int players, List<ResultsEvent> events, List<ResultsEvent> scoreEvents)
    {
        // Start from the scores before each player's first change (a resumed game may not start at 0).
        var scores = new int[players];
        for (var p = 0; p < players; p++)
            if (scoreEvents.FirstOrDefault(e => e.Player == p) is { ScoreAfter: { } after } first)
                scores[p] = after - first.Delta;

        var valid = scoreEvents.ToHashSet();
        var round = events.FirstOrDefault()?.Round ?? 0;
        var timeline = new List<ScorePoint> { new(round, scores.ToArray()) };
        var pending = false;
        foreach (var e in events)
        {
            round = e.Round;
            if (valid.Contains(e))
            {
                scores[e.Player!.Value] = e.ScoreAfter ?? scores[e.Player.Value] + e.Delta;
                pending = true;
            }
            else if (e.Kind == ResultsEventKind.QuestionClosed)
            {
                timeline.Add(new ScorePoint(e.Round, scores.ToArray()));
                pending = false;
            }
        }
        // Changes after the last closed question (the final is often scored without closing it).
        if (pending) timeline.Add(new ScorePoint(round, scores.ToArray()));
        return timeline;
    }

    /// <summary>The player with the single highest score, or null on a tie at the top.</summary>
    private static int? Leader(ScorePoint point)
    {
        if (point.Scores.Count == 0) return null;
        var max = point.Scores.Max();
        return point.Scores.Count(s => s == max) == 1 ? point.Scores.ToList().IndexOf(max) : null;
    }

    private static (int Changes, int? Longest, int Steps, int[] PerPlayer) Leads(int players, List<int?> leaders)
    {
        var changes = 0;
        int? previous = null;
        var steps = new int[players];
        for (var i = 1; i < leaders.Count; i++) // point 0 is the start, before any question
        {
            if (leaders[i] is not { } leader) continue;
            steps[leader]++;
            if (previous != null && previous != leader) changes++;
            previous = leader;
        }
        var most = steps.DefaultIfEmpty(0).Max();
        return (changes, most > 0 ? Array.IndexOf(steps, most) : null, most, steps);
    }

    private static List<BestRoundStat> FindBestRounds(int players, List<ResultsEvent> scoreEvents) =>
        Enumerable.Range(0, players)
            .Select(p => scoreEvents
                .Where(e => e.Player == p && e.Round > 0)
                .GroupBy(e => e.Round)
                .Select(g => new BestRoundStat(p, g.Key, g.Sum(e => e.Delta)))
                .MaxBy(r => r.Points))
            .OfType<BestRoundStat>()
            .ToList();

    private static ComebackStat? FindComeback(List<ScorePoint> timeline)
    {
        if (Leader(timeline[^1]) is not { } winner) return null;
        ComebackStat? worst = null;
        foreach (var point in timeline)
        {
            var best = point.Scores.Where((_, p) => p != winner).DefaultIfEmpty(int.MinValue).Max();
            var deficit = best - point.Scores[winner];
            if (deficit > 0 && deficit > (worst?.Deficit ?? 0)) worst = new ComebackStat(winner, deficit, point.Round);
        }
        return worst;
    }
}
