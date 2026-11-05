using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Tests.Infrastructure;

/// <summary>Results files for database tests. Times have whole microseconds, which both providers keep.</summary>
public static class ResultsSamples
{
    public static GameResultsFile Game(Guid sessionId, int questions = 2)
    {
        var start = new DateTime(2026, 11, 5, 18, 0, 0, DateTimeKind.Utc).AddTicks(1_234_560);
        var results = new GameResultsFile
        {
            SessionId = sessionId,
            StartedAt = start,
            Players =
            [
                new() { Index = 0, Name = "Анна", Color = "#FF0000" },
                new() { Index = 1, Name = "Boris", Color = "#00FF00" },
            ],
        };
        for (var i = 0; i < questions; i++) AddQuestion(results, player: i % 2, delta: (i + 1) * 100);
        // A manual correction: a score change without a question.
        results.Events.Add(new ResultsEvent
        {
            Seq = results.Events.Count + 1, At = start.AddMinutes(30), Kind = ResultsEventKind.Score,
            Round = 1, Player = 1, Delta = -50, ScoreAfter = 150,
        });
        return results;
    }

    /// <summary>Appends a right answer and the closed question, as the game records them.</summary>
    public static void AddQuestion(GameResultsFile results, int player, int delta, int round = 1)
    {
        var question = new ResultsQuestion { Topic = $"Тема {results.Events.Count}", Price = delta, Type = "Text", Special = "NotSpecial" };
        var at = results.StartedAt.AddMinutes(results.Events.Count + 1);
        var score = results.Events.Where(e => e.Player == player).Sum(e => e.Delta) + delta;
        results.Events.Add(new ResultsEvent
        {
            Seq = results.Events.Count + 1, At = at, Kind = ResultsEventKind.Score,
            Round = round, Player = player, Delta = delta, ScoreAfter = score, Question = question,
        });
        results.Events.Add(new ResultsEvent
        {
            Seq = results.Events.Count + 1, At = at.AddSeconds(5), Kind = ResultsEventKind.QuestionClosed,
            Round = round, Question = question,
        });
    }
}
