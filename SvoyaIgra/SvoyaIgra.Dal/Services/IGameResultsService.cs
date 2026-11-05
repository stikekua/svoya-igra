using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Dal.Services;

/// <summary>Results files of played games in the database (schema Game).</summary>
public interface IGameResultsService
{
    /// <summary>
    /// Stores a results file. Safe to repeat: events the database already has (by Seq) are skipped,
    /// players are replaced (names change during a game). A session the database does not know (a game
    /// on test questions, or created elsewhere) is added. Returns the number of events added.
    /// </summary>
    Task<int> SaveAsync(GameResultsFile results);

    /// <summary>The stored results of a session as a results file, or null if it has none.</summary>
    Task<GameResultsFile?> GetAsync(Guid sessionId);
}
