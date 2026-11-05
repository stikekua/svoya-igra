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
    public async Task InitializeAsync()
    {
        await sqlServer.ResetAsync();
        await postgreSql.ResetAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Sql_server_to_postgresql_keeps_ids_and_rows_and_converts_local_game_times_to_utc()
    {
        // How old games were stored: local time, no zone, 100 ns precision (PostgreSQL keeps only microseconds).
        var localTime = new DateTime(2025, 1, 1, 20, 0, 0, DateTimeKind.Unspecified).AddTicks(1_234_567);
        var gameId = await SeedAsync(sqlServer, localTime);

        var reports = await CopyAsync(sqlServer, postgreSql, sourceTimesAreLocal: true);

        Assert.All(reports, r => Assert.True(r.Matches, $"{r.Table}: {r.SourceRows}/{r.TargetRows} rows, {r.SourceHash}/{r.TargetHash}"));
        await using var pg = postgreSql.CreateContext();
        var copied = await pg.Set<GameSession>().SingleAsync(g => g.Id == gameId);
        var expected = DateTime.SpecifyKind(localTime, DateTimeKind.Local).ToUniversalTime();
        Assert.Equal(expected.AddTicks(-(expected.Ticks % 10)), copied.CreatedAt);
        await AssertNewRowsGetFreshIds(postgreSql);
    }

    [Fact]
    public async Task Postgresql_to_sql_server_keeps_ids_and_rows()
    {
        await SeedAsync(postgreSql, DateTime.UtcNow);

        var reports = await CopyAsync(postgreSql, sqlServer, sourceTimesAreLocal: false);

        Assert.All(reports, r => Assert.True(r.Matches, $"{r.Table}: {r.SourceRows}/{r.TargetRows} rows, {r.SourceHash}/{r.TargetHash}"));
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
        await seed.RoundTopicAsync("Фильмы", "ru");
        await seed.FinalTopicAsync("Final", "en");

        await using var context = db.CreateContext();
        var game = new GameSession { CreatedAt = gameCreatedAt, ParametersConfig = "{\"Lang\":\"ru\"}" };
        context.Add(game);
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

    private static async Task AssertNewRowsGetFreshIds(TestDatabase db)
    {
        int maxTopicId;
        await using (var ctx = db.CreateContext()) maxTopicId = await ctx.Set<Topic>().MaxAsync(t => t.Id);

        var newTopic = await new Seed(db).RoundTopicAsync("Inserted after copy");

        Assert.True(newTopic > maxTopicId, $"new topic Id {newTopic} must be above {maxTopicId}");
    }
}
