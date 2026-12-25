namespace SvoyaIgra.Shared.GameResults;

/// <summary>
/// Who chooses the next question of a round: the player who answered last, right or wrong, also when nobody answered since.
/// A Cat, an Auction and a Daily Double count for the player who played them, even if they were closed without a score.
/// Before the first answer of the round it is the player with the lowest score.
/// </summary>
/// <param name="Players">Indexes of the players: one, or several with the same lowest score, and then the host decides.</param>
/// <param name="Answered">False before the first answer of the round.</param>
public sealed record QuestionChooser(IReadOnlyList<int> Players, bool Answered)
{
    /// <summary>Read from the recorded events, so it is known again after a restart.</summary>
    public static QuestionChooser Of(IEnumerable<ResultsEvent> events, int round, IReadOnlyList<int> scores)
    {
        // A score without a question is a correction: nobody answered.
        var last = events.LastOrDefault(e => e.Round == round && e.Question != null && e.Player >= 0 && e.Player < scores.Count);
        if (last != null) return new QuestionChooser([last.Player!.Value], true);
        return new QuestionChooser(Enumerable.Range(0, scores.Count).Where(i => scores[i] == scores.Min()).ToList(), false);
    }
}
