using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

public abstract class SessionSetupServiceTests<TDb>(TDb db) : DalTestBase<TDb>(db) where TDb : TestDatabase
{
    // ---- sessions, people, teams ----

    [Fact]
    public async Task A_new_session_is_prepared_with_four_teams()
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", "Пятница");

        var session = await Dal.Setup.GetSessionAsync(id);

        Assert.NotNull(session);
        Assert.Equal("Пятница", session.Name);
        Assert.Equal("ru", session.Lang);
        Assert.Equal(SessionStatus.Prepared, session.Status);
        Assert.Null(session.Host);
        Assert.Equal(["Red", "Green", "Blue", "Yellow"], session.Teams.Select(t => t.Name));
        Assert.Equal([0, 1, 2, 3], session.Teams.Select(t => t.Index));
        Assert.All(session.Teams, t => Assert.Empty(t.Members));
    }

    [Fact]
    public async Task Sessions_are_listed_newest_first_with_status()
    {
        var prepared = await Dal.Setup.CreateSessionAsync("ru", "prepared");
        var playing = await Dal.Setup.CreateSessionAsync("ru", "playing");
        var played = await Dal.Setup.CreateSessionAsync("ru", "played");
        await using (var ctx = Db.CreateContext())
        {
            var now = DateTime.UtcNow;
            var sessions = await ctx.Set<GameSession>().ToListAsync();
            sessions.Single(s => s.Id == prepared).CreatedAt = now.AddDays(-3);
            var p = sessions.Single(s => s.Id == playing);
            p.CreatedAt = now.AddDays(-2); p.StartedAt = now;
            var f = sessions.Single(s => s.Id == played);
            f.CreatedAt = now.AddDays(-1); f.StartedAt = now; f.FinishedAt = now;
            await ctx.SaveChangesAsync();
        }

        var list = await Dal.Setup.GetSessionsAsync();

        Assert.Equal([played, playing, prepared], list.Select(s => s.Id));
        Assert.Equal([SessionStatus.Played, SessionStatus.Playing, SessionStatus.Prepared], list.Select(s => s.Status));
    }

    [Fact]
    public async Task A_person_can_be_linked_to_an_author_once()
    {
        var author = await Seed.AuthorAsync("Иван");

        var ivan = await Dal.Setup.CreatePersonAsync("Ваня", author);
        var olga = await Dal.Setup.CreatePersonAsync("Ольга", null);

        Assert.Equal(author, ivan.AuthorId);
        Assert.Equal("Иван", ivan.AuthorName);
        Assert.Null(olga.AuthorId);
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.CreatePersonAsync("Иван 2", author));
        Assert.Equal(["Ваня", "Ольга"], (await Dal.Setup.GetPeopleAsync()).Select(p => p.Name));
    }

    [Fact]
    public async Task Host_and_team_members_are_stored()
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", null);
        var host = await Seed.PersonAsync("Ведущий");
        var anna = await Seed.PersonAsync("Анна");
        var boris = await Seed.PersonAsync("Борис");

        await Dal.Setup.SetHostAsync(id, host);
        await Dal.Setup.SetTeamMembersAsync(id, 2, [anna, boris]);
        await Dal.Setup.RenameTeamAsync(id, 2, "Синие");

        var session = (await Dal.Setup.GetSessionAsync(id))!;
        Assert.Equal(host, session.Host!.Id);
        Assert.Equal("Синие", session.Teams[2].Name);
        Assert.Equal(["Анна", "Борис"], session.Teams[2].Members.Select(m => m.Name).Order());

        await Dal.Setup.SetTeamMembersAsync(id, 2, [boris]);
        Assert.Equal(["Борис"], (await Dal.Setup.GetSessionAsync(id))!.Teams[2].Members.Select(m => m.Name));
    }

    [Fact]
    public async Task A_person_cannot_be_in_two_teams_or_host_and_player()
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", null);
        var anna = await Seed.PersonAsync("Анна");
        var host = await Seed.PersonAsync("Ведущий");
        await Dal.Setup.SetTeamMembersAsync(id, 0, [anna]);
        await Dal.Setup.SetHostAsync(id, host);

        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetTeamMembersAsync(id, 1, [anna]));
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetTeamMembersAsync(id, 1, [host]));
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Setup.SetHostAsync(id, anna));
    }

    [Fact]
    public async Task Members_cannot_change_after_start_but_names_can()
    {
        var id = await Dal.Setup.CreateSessionAsync("ru", null);
        var anna = await Seed.PersonAsync("Анна");
        await Dal.Setup.SetTeamMembersAsync(id, 0, [anna]);
        await StartAsync(id);

        await Assert.ThrowsAsync<SetupLockedException>(() => Dal.Setup.SetTeamMembersAsync(id, 0, []));
        await Dal.Setup.RenameTeamAsync(id, 0, "Красные");

        var session = (await Dal.Setup.GetSessionAsync(id))!;
        Assert.Equal("Красные", session.Teams[0].Name);
        Assert.Equal(["Анна"], session.Teams[0].Members.Select(m => m.Name));
    }

    // ---- helpers ----

    protected async Task StartAsync(Guid id)
    {
        await using var ctx = Db.CreateContext();
        var session = await ctx.Set<GameSession>().SingleAsync(s => s.Id == id);
        session.StartedAt = DateTime.UtcNow;
        await ctx.SaveChangesAsync();
    }
}

public sealed class SessionSetupServiceTests_SqlServer(SqlServerTestDatabase db)
    : SessionSetupServiceTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class SessionSetupServiceTests_PostgreSql(PostgreSqlTestDatabase db)
    : SessionSetupServiceTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
