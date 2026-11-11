using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Helpers;

namespace SvoyaIgra.Dal.Services;

public class SessionSetupService(IDbContextFactory<SvoyaIgraDbContext> dbContextFactory) : ISessionSetupService
{
    /// <summary>Team slots follow the buttons: 0 = Red … 3 = Yellow.</summary>
    public static readonly IReadOnlyList<string> DefaultTeamNames = ["Red", "Green", "Blue", "Yellow"];

    // ---- sessions, people, teams ----

    public async Task<IReadOnlyList<SessionSummaryDto>> GetSessionsAsync()
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var sessions = await db.Set<GameSession>().AsNoTracking().OrderByDescending(s => s.CreatedAt).ToListAsync();
        return await SummariesAsync(db, sessions);
    }

    public async Task<SessionSummaryDto?> GetSessionAsync(Guid sessionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await db.Set<GameSession>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId);
        return session == null ? null : (await SummariesAsync(db, [session]))[0];
    }

    public async Task<Guid> CreateSessionAsync(string lang, string? name)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = new GameSession
        {
            CreatedAt = DateTime.UtcNow,
            ParametersConfig = ParametersConfigParser.ToString(new ParametersConfig { Lang = lang }),
            Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
        };
        db.Add(session);
        await db.SaveChangesAsync();
        db.AddRange(DefaultTeamNames.Select((n, i) => new GameSessionTeam { SessionId = session.Id, Index = i, Name = n }));
        await db.SaveChangesAsync();
        return session.Id;
    }

    public async Task<IReadOnlyList<PersonDto>> GetPeopleAsync()
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        return (await PeopleAsync(db, null)).OrderBy(p => p.Name).ToList();
    }

    public async Task<PersonDto> CreatePersonAsync(string name, int? authorId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        if (string.IsNullOrWhiteSpace(name)) throw new SetupRuleException("A person needs a name.");
        if (authorId != null && await db.Set<Person>().AnyAsync(p => p.AuthorId == authorId))
            throw new SetupRuleException("This author is already linked to another person.");
        var person = new Person { Name = name.Trim(), AuthorId = authorId };
        db.Add(person);
        await db.SaveChangesAsync();
        return (await PeopleAsync(db, [person.Id]))[0];
    }

    public async Task SetHostAsync(Guid sessionId, int? personId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await SessionAsync(db, sessionId);
        if (personId != null &&
            await db.Set<GameSessionTeamMember>().AnyAsync(m => m.SessionId == sessionId && m.PersonId == personId))
            throw new SetupRuleException("The host cannot play in a team.");
        session.HostPersonId = personId;
        await db.SaveChangesAsync();
    }

    public async Task SetTeamMembersAsync(Guid sessionId, int index, IReadOnlyList<int> personIds)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await SessionAsync(db, sessionId);
        if (session.StartedAt != null) throw new SetupLockedException("The game has started: teams cannot change.");
        var ids = personIds.Distinct().ToList();
        if (session.HostPersonId is { } host && ids.Contains(host))
            throw new SetupRuleException("The host cannot play in a team.");
        if (await db.Set<GameSessionTeamMember>().AnyAsync(m => m.SessionId == sessionId && m.Index != index && ids.Contains(m.PersonId)))
            throw new SetupRuleException("A person can play in one team only.");

        await db.Set<GameSessionTeamMember>().Where(m => m.SessionId == sessionId && m.Index == index).ExecuteDeleteAsync();
        db.AddRange(ids.Select(p => new GameSessionTeamMember { SessionId = sessionId, Index = index, PersonId = p }));
        await db.SaveChangesAsync();
    }

    public async Task RenameTeamAsync(Guid sessionId, int index, string name)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var team = await db.Set<GameSessionTeam>().FirstOrDefaultAsync(t => t.SessionId == sessionId && t.Index == index)
                   ?? throw new InvalidOperationException($"Team {index} of session {sessionId} does not exist.");
        team.Name = name.Trim();
        await db.SaveChangesAsync();
    }

    // ---- helpers ----

    private static async Task<GameSession> SessionAsync(SvoyaIgraDbContext db, Guid sessionId) =>
        await db.Set<GameSession>().FirstOrDefaultAsync(s => s.Id == sessionId)
        ?? throw new InvalidOperationException($"Session {sessionId} does not exist.");

    private static SessionStatus StatusOf(GameSession s) =>
        s.FinishedAt != null ? SessionStatus.Played : s.StartedAt != null ? SessionStatus.Playing : SessionStatus.Prepared;

    private static string LangOf(GameSession s) => ParametersConfigParser.ToObject(s.ParametersConfig)?.Lang ?? "ru";

    /// <summary>People with their author's name; all of them when <paramref name="ids"/> is null.</summary>
    private static async Task<List<PersonDto>> PeopleAsync(SvoyaIgraDbContext db, IReadOnlyCollection<int>? ids)
    {
        var people = db.Set<Person>().AsNoTracking();
        if (ids != null) people = people.Where(p => ids.Contains(p.Id));
        return await people
            .Select(p => new PersonDto(p.Id, p.Name, p.AuthorId,
                db.Set<Author>().Where(a => a.Id == p.AuthorId).Select(a => a.Name).FirstOrDefault()))
            .ToListAsync();
    }

    private static async Task<List<SessionSummaryDto>> SummariesAsync(SvoyaIgraDbContext db, List<GameSession> sessions)
    {
        var ids = sessions.Select(s => s.Id).ToList();
        var teams = await db.Set<GameSessionTeam>().AsNoTracking().Where(t => ids.Contains(t.SessionId)).ToListAsync();
        var members = await db.Set<GameSessionTeamMember>().AsNoTracking().Where(m => ids.Contains(m.SessionId)).ToListAsync();
        var personIds = members.Select(m => m.PersonId)
            .Concat(sessions.Where(s => s.HostPersonId != null).Select(s => s.HostPersonId!.Value)).Distinct().ToList();
        var people = (await PeopleAsync(db, personIds)).ToDictionary(p => p.Id);

        return sessions.Select(s => new SessionSummaryDto(
            s.Id, s.CreatedAt, s.Name, LangOf(s), StatusOf(s),
            s.HostPersonId is { } h && people.TryGetValue(h, out var host) ? host : null,
            teams.Where(t => t.SessionId == s.Id).OrderBy(t => t.Index)
                .Select(t => new TeamDto(t.Index, t.Name, members
                    .Where(m => m.SessionId == s.Id && m.Index == t.Index && people.ContainsKey(m.PersonId))
                    .Select(m => people[m.PersonId]).OrderBy(p => p.Name).ToList()))
                .ToList())).ToList();
    }
}
