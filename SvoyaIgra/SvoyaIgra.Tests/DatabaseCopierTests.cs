using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

/// <summary>Copies between a SQL Server and a PostgreSQL test database, in both directions.</summary>
public sealed class DatabaseCopierTests(SqlServerTestDatabase sqlServer, PostgreSqlTestDatabase postgreSql)
    : IClassFixture<SqlServerTestDatabase>, IClassFixture<PostgreSqlTestDatabase>, IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await sqlServer.ResetAsync();
        await postgreSql.ResetAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Sql_server_to_postgresql_keeps_ids_and_rows_and_converts_local_game_times_to_utc()
    {
        // How old games were stored: local time, no zone, 100 ns precision (PostgreSQL keeps only microseconds).
        var localTime = new DateTime(2025, 1, 1, 20, 0, 0, DateTimeKind.Unspecified).AddTicks(1_234_567);
        var gameId = await SeedAsync(sqlServer, localTime);

        var reports = await CopyAsync(sqlServer, postgreSql, sourceTimesAreLocal: true);

        Assert.All(reports, r => Assert.True(r.Matches, $"{r.Table}: {r.SourceRows}/{r.TargetRows} rows, {r.SourceHash}/{r.TargetHash}"));
        AssertEveryTableIsCopied(reports);
        await using var pg = postgreSql.CreateContext();
        var copied = await pg.Set<GameSession>().SingleAsync(g => g.Id == gameId);
        var expected = DateTime.SpecifyKind(localTime, DateTimeKind.Local).ToUniversalTime();
        Assert.Equal(expected.AddTicks(-(expected.Ticks % 10)), copied.CreatedAt);
        Assert.Equal(copied.CreatedAt.AddHours(1), copied.StartedAt); // the same zone rule as CreatedAt
        await AssertNewRowsGetFreshIds(postgreSql);
    }

    [Fact]
    public async Task Postgresql_to_sql_server_keeps_ids_and_rows()
    {
        await SeedAsync(postgreSql, DateTime.UtcNow);

        var reports = await CopyAsync(postgreSql, sqlServer, sourceTimesAreLocal: false);

        Assert.All(reports, r => Assert.True(r.Matches, $"{r.Table}: {r.SourceRows}/{r.TargetRows} rows, {r.SourceHash}/{r.TargetHash}"));
        AssertEveryTableIsCopied(reports);
        await AssertNewRowsGetFreshIds(sqlServer);
    }

    [Fact]
    public async Task Copy_refuses_a_target_that_is_not_empty()
    {
        await SeedAsync(sqlServer, DateTime.UtcNow);
        await new Seed(postgreSql).AuthorAsync("Already here");

        await Assert.ThrowsAsync<InvalidOperationException>(() => CopyAsync(sqlServer, postgreSql, sourceTimesAreLocal: true));
    }

    private static async Task<Guid> SeedAsync(TestDatabase db, DateTime gameCreatedAt)
    {
        var seed = new Seed(db);
        // Gaps in Ids, like a real bank where rows were deleted.
        await seed.RoundTopicsAsync(3);
        await using (var ctx = db.CreateContext())
        {
            ctx.Remove(await ctx.Set<Topic>().OrderBy(t => t.Id).FirstAsync());
            await ctx.SaveChangesAsync();
        }
        var filmy = await seed.RoundTopicAsync("Фильмы", "ru");
        await seed.FinalTopicAsync("Final", "en");
        await seed.RoundTopicForAsync(SvoyaIgra.Shared.Entities.TopicRounds.SecondOrThird, "Late");

        await using var context = db.CreateContext();
        // People with a gap in Ids too; one of them writes questions.
        var authorId = await context.Set<Author>().Select(a => a.Id).FirstAsync();
        var people = new[] { new Person { Name = "Removed" }, new Person { Name = "Anna", AuthorId = authorId }, new Person { Name = "Boris" } };
        context.AddRange(people);
        await context.SaveChangesAsync();
        context.Remove(people[0]);
        (await context.Set<Author>().SingleAsync(a => a.Id == authorId)).ExternalId = 777_000_000_001;
        context.Add(new SibotReview { SibotQuestionId = Guid.NewGuid(), SibotTopicId = Guid.NewGuid(), ContentHash = "abc", Status = 1, ReviewedAt = DateTime.UtcNow.AddTicks(3), FilesSeenAt = DateTime.UtcNow.AddTicks(7),
            QuestionId = await context.Set<Question>().Select(q => q.Id).FirstAsync() });
        context.Add(new SibotReview { SibotQuestionId = Guid.NewGuid(), SibotTopicId = Guid.NewGuid(), ContentHash = "def", Status = 2, ReviewedAt = DateTime.UtcNow, Note = "Нет" });
        await context.SaveChangesAsync();

        var game = new GameSession
        {
            CreatedAt = gameCreatedAt, ParametersConfig = "{\"Lang\":\"ru\"}",
            Name = "Пятница", HostPersonId = people[2].Id, StartedAt = gameCreatedAt.AddHours(1),
            AwayPackageId = Guid.NewGuid(), AwayAt = DateTime.UtcNow.AddTicks(7),
        };
        context.Add(game);
        await context.SaveChangesAsync();
        var questionId = await context.Set<Question>().Where(q => q.TopicId == filmy).Select(q => q.Id).FirstAsync();
        var playedAt = DateTime.UtcNow.AddTicks(3);
        context.Add(new GameSessionTeam { SessionId = game.Id, Index = 0, Name = "Красные" });
        await context.SaveChangesAsync();
        context.Add(new GameSessionTeamMember { SessionId = game.Id, Index = 0, PersonId = people[1].Id });
        context.Add(new GameSessionCell { SessionId = game.Id, Round = 1, TopicOrder = 0, Level = 1, TopicId = filmy, QuestionId = questionId, PlayedAt = playedAt });
        context.Add(new GameSessionCell
        {
            SessionId = game.Id, Round = 1, TopicOrder = 0, Level = 2, TopicId = filmy, QuestionId = questionId,
            Special = 1, CatPrice = 400, TextOverride = "Опечатка исправлена", AnswerOverride = "Ответ",
        });
        context.Add(new GameSessionCell { SessionId = game.Id, Round = 4, TopicOrder = 0, Level = 6, TopicId = filmy, IsChosen = true });
        context.Add(new GameSessionNote { SessionId = game.Id, Seq = 1, At = playedAt, Kind = 0, Text = "Проверить ответ", Round = 1, TopicOrder = 0, Level = 1, QuestionId = questionId, ExternalId = Guid.NewGuid() });
        await context.SaveChangesAsync();
        // Its results: players and score events, with times in 100 ns that PostgreSQL rounds to microseconds.
        var results = ResultsSamples.Game(game.Id);
        results.Events.ForEach(e => e.At = e.At.AddTicks(7));
        await new GameResultsService(db.ContextFactory).SaveAsync(results);
        return game.Id;
    }

    private static async Task<IReadOnlyList<DatabaseCopier.TableReport>> CopyAsync(
        TestDatabase from, TestDatabase to, bool sourceTimesAreLocal)
    {
        await using var source = from.CreateContext();
        await using var target = to.CreateContext();
        return await DatabaseCopier.CopyAsync(source, target, sourceTimesAreLocal);
    }

    private static void AssertEveryTableIsCopied(IReadOnlyList<DatabaseCopier.TableReport> reports)
    {
        string[] tables =
        [
            "QBank.Author", "QBank.Topic", "QBank.Question", "QBank.Person", "QBank.SibotReview",
            "Game.GameSessions", "Game.GameSessionPlayers", "Game.GameScoreEvents",
            "Game.GameSessionTeams", "Game.GameSessionTeamMembers", "Game.GameSessionCells", "Game.GameSessionNotes",
        ];
        Assert.Equal(tables.Order(), reports.Select(r => r.Table).Order());
        Assert.All(reports, r => Assert.True(r.SourceRows > 0, $"{r.Table}: the seed must have rows"));
    }

    private static async Task AssertNewRowsGetFreshIds(TestDatabase db)
    {
        int maxTopicId, maxPersonId;
        await using (var ctx = db.CreateContext())
        {
            maxTopicId = await ctx.Set<Topic>().MaxAsync(t => t.Id);
            maxPersonId = await ctx.Set<Person>().MaxAsync(p => p.Id);
        }

        var newTopic = await new Seed(db).RoundTopicAsync("Inserted after copy");
        await using var context = db.CreateContext();
        var newPerson = new Person { Name = "Inserted after copy" };
        context.Add(newPerson);
        await context.SaveChangesAsync();

        Assert.True(newTopic > maxTopicId, $"new topic Id {newTopic} must be above {maxTopicId}");
        Assert.True(newPerson.Id > maxPersonId, $"new person Id {newPerson.Id} must be above {maxPersonId}");
    }
}
