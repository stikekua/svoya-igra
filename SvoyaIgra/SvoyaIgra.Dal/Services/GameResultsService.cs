using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Dal.Services;

public sealed class GameResultsService(IDbContextFactory<SvoyaIgraDbContext> dbContextFactory) : IGameResultsService
{
    public async Task<int> SaveAsync(GameResultsFile results)
    {
        var id = results.SessionId;
        await using var db = await dbContextFactory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();

        if (!await db.Set<GameSession>().AnyAsync(g => g.Id == id))
            db.Add(new GameSession { Id = id, CreatedAt = Utc(results.StartedAt) });

        await db.Set<GameSessionPlayer>().Where(p => p.SessionId == id).ExecuteDeleteAsync();
        db.AddRange(results.Players.Select(p => new GameSessionPlayer
        {
            SessionId = id,
            Index = p.Index,
            Name = Fit(p.Name, DbConstants.StringLength)!,
            Color = Fit(p.Color, DbConstants.ColorLength)!,
        }));

        var lastSeq = await db.Set<GameScoreEvent>().Where(e => e.SessionId == id).MaxAsync(e => (int?)e.Seq) ?? 0;
        var added = results.Events.Where(e => e.Seq > lastSeq).Select(e => new GameScoreEvent
        {
            SessionId = id,
            Seq = e.Seq,
            At = Utc(e.At),
            Kind = e.Kind,
            Round = e.Round,
            Player = e.Player,
            Delta = e.Delta,
            ScoreAfter = e.ScoreAfter,
            Topic = Fit(e.Question?.Topic, DbConstants.StringLength),
            Price = e.Question?.Price,
            QuestionType = Fit(e.Question?.Type, DbConstants.ShortStringLength),
            Special = Fit(e.Question?.Special, DbConstants.ShortStringLength),
        }).ToList();
        db.AddRange(added);

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return added.Count;
    }

    public async Task<GameResultsFile?> GetAsync(Guid sessionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await db.Set<GameSession>().AsNoTracking().FirstOrDefaultAsync(g => g.Id == sessionId);
        var players = await db.Set<GameSessionPlayer>().AsNoTracking().Where(p => p.SessionId == sessionId).OrderBy(p => p.Index).ToListAsync();
        var events = await db.Set<GameScoreEvent>().AsNoTracking().Where(e => e.SessionId == sessionId).OrderBy(e => e.Seq).ToListAsync();
        if (session == null || (players.Count == 0 && events.Count == 0)) return null;

        return new GameResultsFile
        {
            SessionId = sessionId,
            StartedAt = Utc(session.CreatedAt),
            Players = players.Select(p => new ResultsPlayer { Index = p.Index, Name = p.Name, Color = p.Color }).ToList(),
            Events = events.Select(e => new ResultsEvent
            {
                Seq = e.Seq,
                At = Utc(e.At),
                Kind = e.Kind,
                Round = e.Round,
                Player = e.Player,
                Delta = e.Delta,
                ScoreAfter = e.ScoreAfter,
                Question = e.Topic == null && e.Price == null ? null : new ResultsQuestion
                {
                    Topic = e.Topic ?? "",
                    Price = e.Price ?? 0,
                    Type = e.QuestionType ?? "",
                    Special = e.Special ?? "",
                },
            }).ToList(),
        };
    }

    /// <summary>Times are UTC everywhere; SQL Server gives them back without a kind.</summary>
    private static DateTime Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    /// <summary>Cuts a text to its column length rather than failing the whole import.</summary>
    private static string? Fit(string? value, int length) => value == null || value.Length <= length ? value : value[..length];
}
