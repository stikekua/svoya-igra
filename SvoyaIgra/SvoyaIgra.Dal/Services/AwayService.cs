using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Offline;

namespace SvoyaIgra.Dal.Services;

public class AwayService(IDbContextFactory<SvoyaIgraDbContext> dbContextFactory) : IAwayService
{
    private const string EmptyMultimedia = "00000000-0000-0000-0000-000000000000";
    private readonly SessionSetupService _setup = new(dbContextFactory);

    public async Task<AwayExportDto> GoAwayAsync(Guid sessionId)
    {
        await using (var db = await dbContextFactory.CreateDbContextAsync())
        {
            var session = await SessionAsync(db, sessionId);
            if (session.AwayPackageId == null)
            {
                if (session.StartedAt != null)
                    throw new SetupLockedException("The game has started here: it cannot go away.");
                var errors = (await _setup.CheckAsync(sessionId)).Where(p => p.IsError).Select(p => p.Text).ToList();
                if (errors.Count > 0)
                    throw new SetupRuleException("Fix the check errors first: " + string.Join("; ", errors));
                session.AwayPackageId = Guid.NewGuid();
                session.AwayAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
        }
        var summary = (await _setup.GetSessionAsync(sessionId))!;
        var game = await PackageGameAsync(summary);
        return new AwayExportDto(summary.AwayPackageId!.Value, sessionId, summary.Name, summary.Lang, game, BoardHash.Compute(game.Cells));
    }

    public async Task CancelAwayAsync(Guid sessionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await SessionAsync(db, sessionId);
        if (session.AwayPackageId == null) return;
        if (session.StartedAt != null || await db.Set<GameSessionNote>().AnyAsync(n => n.SessionId == sessionId && n.ExternalId != null))
            throw new SetupLockedException("Results of the away game were imported: away cannot be cancelled.");
        session.AwayPackageId = null;
        session.AwayAt = null;
        await db.SaveChangesAsync();
    }

    public async Task<ImportSummaryDto> ImportAsync(ResultsManifest manifest, AwayJournal journal)
    {
        if (journal.SessionId != manifest.SessionId || journal.PackageId != manifest.PackageId)
            throw new SetupRuleException("The results package is damaged: its journal belongs to another game.");
        var summary = await _setup.GetSessionAsync(manifest.SessionId)
                      ?? throw new SetupRuleException("This results package is from another database: its game is not here.");
        if (summary.AwayPackageId != manifest.PackageId)
            throw new SetupRuleException("This game is not away with this package: away was cancelled or another package was exported.");
        var board = await PackageGameAsync(summary);
        if (BoardHash.Compute(board.Cells) != manifest.BoardHash)
            throw new SetupRuleException("The board here differs from the one the package was made from: nothing was imported.");

        await using var db = await dbContextFactory.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var sessionId = manifest.SessionId;
        var session = await SessionAsync(db, sessionId);

        var started = session.StartedAt == null && journal.StartedAt != null;
        if (started) session.StartedAt = journal.StartedAt;
        var finished = session.FinishedAt == null && journal.FinishedAt != null;
        if (finished) session.FinishedAt = journal.FinishedAt;

        var cells = await db.Set<GameSessionCell>().Where(c => c.SessionId == sessionId).ToListAsync();
        GameSessionCell? Cell(int round, int topicOrder, int level) =>
            cells.FirstOrDefault(c => c.Round == round && c.TopicOrder == topicOrder && c.Level == level);

        var played = 0;
        foreach (var p in journal.Played)
            if (Cell(p.Round, p.TopicOrder, p.Level) is { PlayedAt: null } cell)
            {
                cell.PlayedAt = p.At;
                played++;
            }

        var patched = new HashSet<GameSessionCell>();
        foreach (var p in journal.Patches.OrderBy(p => p.At))
        {
            if (Cell(p.Round, p.TopicOrder, p.Level) is not { } cell || cell.QuestionId != p.QuestionId) continue;
            var text = string.IsNullOrWhiteSpace(p.Text) ? null : p.Text.Trim();
            var answer = string.IsNullOrWhiteSpace(p.Answer) ? null : p.Answer.Trim();
            if (cell.TextOverride == text && cell.AnswerOverride == answer) continue;
            cell.TextOverride = text;
            cell.AnswerOverride = answer;
            patched.Add(cell);
        }

        var known = await db.Set<GameSessionNote>().Where(n => n.SessionId == sessionId && n.ExternalId != null)
            .Select(n => n.ExternalId!.Value).ToListAsync();
        var seq = await db.Set<GameSessionNote>().Where(n => n.SessionId == sessionId).MaxAsync(n => (int?)n.Seq) ?? 0;
        var notes = 0;
        foreach (var n in journal.Notes.Where(n => !known.Contains(n.Id)).OrderBy(n => n.At))
        {
            db.Add(new GameSessionNote
            {
                SessionId = sessionId, Seq = ++seq, At = n.At, Kind = n.Kind, Text = n.Text,
                Round = n.Round, TopicOrder = n.TopicOrder, Level = n.Level, QuestionId = n.QuestionId, ExternalId = n.Id,
            });
            notes++;
        }

        var teams = await db.Set<GameSessionTeam>().Where(t => t.SessionId == sessionId).ToListAsync();
        var renamed = 0;
        foreach (var name in journal.TeamNames)
            if (teams.FirstOrDefault(t => t.Index == name.Index) is { } team && !string.IsNullOrWhiteSpace(name.Name) && team.Name != name.Name.Trim())
            {
                team.Name = name.Name.Trim();
                renamed++;
            }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new ImportSummaryDto(played, notes, patched.Count, renamed, started, finished);
    }

    /// <summary>The package's view of a session: host, teams with their people, every cell with bank text and patches.</summary>
    private async Task<PackageGame> PackageGameAsync(SessionSummaryDto session)
    {
        var board = await _setup.GetBoardAsync(session.Id);
        await using var db = await dbContextFactory.CreateDbContextAsync();
        // The cell's own question Id: the bank question may be deleted while the game is away.
        var stored = await db.Set<GameSessionCell>().AsNoTracking().Where(c => c.SessionId == session.Id)
            .ToDictionaryAsync(c => (c.Round, c.TopicOrder, c.Level), c => c.QuestionId);
        return new PackageGame(
            session.Host?.Name,
            session.Teams.Select(t => new PackageTeam(t.Index, t.Name, t.Members.Select(m => m.Name).ToList())).ToList(),
            board.Select(c => new PackageCell(
                c.Key.Round, c.Key.TopicOrder, c.Key.Level, c.TopicId, c.TopicName, c.SourceTopicName,
                stored.GetValueOrDefault((c.Key.Round, c.Key.TopicOrder, c.Key.Level)),
                c.Question?.Text, c.Question?.Answer, c.TextOverride, c.AnswerOverride, (int)(c.Question?.Type ?? default),
                c.Question?.MultimediaId ?? EmptyMultimedia, (int)c.Special, c.CatPrice, c.IsChosen, c.PlayedAt)).ToList());
    }

    private static async Task<GameSession> SessionAsync(SvoyaIgraDbContext db, Guid sessionId) =>
        await db.Set<GameSession>().FirstOrDefaultAsync(s => s.Id == sessionId)
        ?? throw new InvalidOperationException($"Session {sessionId} does not exist.");
}
