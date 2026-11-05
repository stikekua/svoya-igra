using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

public abstract class GameResultsServiceTests<TDb>(TDb db) : DalTestBase<TDb>(db) where TDb : TestDatabase
{
    [Fact]
    public async Task Results_of_an_unknown_session_add_the_session_and_read_back_as_the_same_file()
    {
        var results = ResultsSamples.Game(Guid.NewGuid());

        var added = await Dal.Results.SaveAsync(results);
        var stored = await Dal.Results.GetAsync(results.SessionId);

        Assert.Equal(results.Events.Count, added);
        Assert.Equal(Json(results), Json(stored!));
        await using var ctx = Db.CreateContext();
        // Stored in UTC; SQL Server gives it back without a kind.
        Assert.Equal(results.StartedAt, DateTime.SpecifyKind((await ctx.Set<GameSession>().SingleAsync()).CreatedAt, DateTimeKind.Utc));
    }

    [Fact]
    public async Task Saving_again_adds_nothing_and_a_longer_file_adds_only_its_new_events()
    {
        var results = ResultsSamples.Game(Guid.NewGuid());
        await Dal.Results.SaveAsync(results);

        var again = await Dal.Results.SaveAsync(results);
        ResultsSamples.AddQuestion(results, player: 0, delta: 500, round: 2);
        results.Players[0].Name = "Anna";
        var more = await Dal.Results.SaveAsync(results);
        var stored = await Dal.Results.GetAsync(results.SessionId);

        Assert.Equal(0, again);
        Assert.Equal(2, more);
        Assert.Equal(Json(results), Json(stored!));
    }

    [Fact]
    public async Task Results_of_a_game_from_the_database_keep_its_session()
    {
        var gameId = await Dal.Games.CreateGameAsync("ru");
        await using (var before = Db.CreateContext())
            Assert.NotNull((await before.Set<GameSession>().SingleAsync()).ParametersConfig);

        await Dal.Results.SaveAsync(ResultsSamples.Game(gameId));

        await using var ctx = Db.CreateContext();
        var session = await ctx.Set<GameSession>().SingleAsync();
        Assert.Equal(gameId, session.Id);
        Assert.Contains("ru", session.ParametersConfig);
    }

    [Fact]
    public async Task Texts_longer_than_their_column_are_cut_not_refused()
    {
        var results = ResultsSamples.Game(Guid.NewGuid());
        results.Players[0].Name = new string('N', 80);
        results.Events[0].Question!.Topic = new string('T', 80);

        await Dal.Results.SaveAsync(results);
        var stored = (await Dal.Results.GetAsync(results.SessionId))!;

        Assert.Equal(50, stored.Players[0].Name.Length);
        Assert.Equal(50, stored.Events[0].Question!.Topic.Length);
    }

    [Fact]
    public async Task Removing_a_session_removes_its_results()
    {
        var results = ResultsSamples.Game(Guid.NewGuid());
        await Dal.Results.SaveAsync(results);

        await using var ctx = Db.CreateContext();
        await ctx.Set<GameSession>().Where(g => g.Id == results.SessionId).ExecuteDeleteAsync();

        Assert.Equal(0, await ctx.Set<GameScoreEvent>().CountAsync());
        Assert.Equal(0, await ctx.Set<GameSessionPlayer>().CountAsync());
        Assert.Null(await Dal.Results.GetAsync(results.SessionId));
    }

    [Fact]
    public async Task A_session_without_results_has_none()
    {
        var gameId = await Dal.Games.CreateGameAsync("ru");

        Assert.Null(await Dal.Results.GetAsync(gameId));
    }

    private static string Json(GameResultsFile results) => JsonSerializer.Serialize(results, GameResultsStore.JsonOptions);
}

public sealed class GameResultsServiceTests_SqlServer(SqlServerTestDatabase db)
    : GameResultsServiceTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class GameResultsServiceTests_PostgreSql(PostgreSqlTestDatabase db)
    : GameResultsServiceTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
