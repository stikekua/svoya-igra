using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

public abstract class GameServiceTests<TDb>(TDb db) : DalTestBase<TDb>(db) where TDb : TestDatabase
{
    [Fact]
    public async Task Round_topics_are_18_topics_of_the_game_language_with_one_question_per_level()
    {
        await Seed.RoundTopicsAsync(20, "ru");
        await Seed.RoundTopicsAsync(20, "en");
        var gameId = await Dal.Games.CreateGameAsync("ru");

        var topics = (await Dal.Games.GetTopicsAsync(gameId)).ToList();

        Assert.Equal(GameConstants.Round.TopicsCount, topics.Count);
        Assert.Equal(topics.Count, topics.Select(t => t.Id).Distinct().Count());
        Assert.All(topics, t =>
        {
            Assert.Equal("ru", t.Lang);
            Assert.Equal([1, 2, 3, 4, 5], t.Questions!.Select(q => (int)q.Difficulty).OrderBy(x => x));
        });
    }

    [Fact]
    public async Task Round_topics_are_the_same_on_a_second_call_for_the_same_game()
    {
        await Seed.RoundTopicsAsync(25);
        var gameId = await Dal.Games.CreateGameAsync("ru");

        var first = (await Dal.Games.GetTopicsAsync(gameId)).Select(t => t.Id).ToList();
        var second = (await Dal.Games.GetTopicsAsync(gameId)).Select(t => t.Id).ToList();

        Assert.Equal(first, second);
    }

    [Fact]
    public async Task Topic_missing_a_level_is_never_used_in_a_round()
    {
        await Seed.RoundTopicsAsync(18);
        var incomplete = await Seed.RoundTopicAsync("No level 5", "ru", 1, 2, 3, 4);
        var gameId = await Dal.Games.CreateGameAsync("ru");

        var topics = (await Dal.Games.GetTopicsAsync(gameId)).ToList();

        Assert.Equal(18, topics.Count);
        Assert.DoesNotContain(topics, t => t.Id == incomplete);
    }

    [Fact]
    public async Task Fewer_than_18_complete_topics_gives_a_shorter_round()
    {
        await Seed.RoundTopicsAsync(10);
        var gameId = await Dal.Games.CreateGameAsync("ru");

        var topics = (await Dal.Games.GetTopicsAsync(gameId)).ToList();

        Assert.Equal(10, topics.Count);
    }

    [Fact]
    public async Task Final_uses_only_topics_that_have_a_final_question()
    {
        var withQuestion1 = await Seed.FinalTopicAsync("Final 1");
        var withQuestion2 = await Seed.FinalTopicAsync("Final 2");
        await Seed.FinalTopicAsync("Final without question", withFinalQuestion: false);
        await Seed.FinalTopicAsync("Final en", "en");
        var gameId = await Dal.Games.CreateGameAsync("ru");

        var topics = (await Dal.Games.GetTopicsFinalAsync(gameId)).ToList();

        Assert.Equal([withQuestion1, withQuestion2], topics.Select(t => t.Id).Order());
        Assert.All(topics, t => Assert.Equal(QuestionDifficulty.LevelFinal, Assert.Single(t.Questions!).Difficulty));
    }

    [Fact]
    public async Task Final_without_usable_topics_is_empty_instead_of_failing()
    {
        await Seed.FinalTopicAsync("Final without question", withFinalQuestion: false);
        var gameId = await Dal.Games.CreateGameAsync("ru");

        var topics = await Dal.Games.GetTopicsFinalAsync(gameId);

        Assert.Empty(topics);
    }

    [Fact]
    public async Task Cat_in_a_bag_is_a_single_question_from_a_topic_outside_the_round()
    {
        await Seed.RoundTopicsAsync(20);
        var gameId = await Dal.Games.CreateGameAsync("ru");
        var round = (await Dal.Games.GetTopicsAsync(gameId)).Select(t => t.Id).ToList();

        var cat = await Dal.Games.GetCatQuestionAsync(gameId);

        Assert.NotNull(cat);
        Assert.DoesNotContain(cat.Id, round);
        Assert.Single(cat.Questions!);
    }

    [Fact]
    public async Task Cat_in_a_bag_never_picks_a_topic_without_questions()
    {
        await Seed.RoundTopicsAsync(18);
        await Seed.EmptyRoundTopicAsync("Empty");
        var withQuestion = await Seed.RoundTopicAsync("One question", "ru", 3);
        var gameId = await Dal.Games.CreateGameAsync("ru");
        await Dal.Games.GetTopicsAsync(gameId); // the round takes the 18 complete topics

        for (var i = 0; i < 10; i++)
        {
            var cat = await Dal.Games.GetCatQuestionAsync(gameId);
            Assert.Equal(withQuestion, cat?.Id);
            Assert.Single(cat!.Questions!);
        }
    }

    [Fact]
    public async Task Cat_in_a_bag_without_a_free_topic_is_null_instead_of_failing()
    {
        await Seed.RoundTopicsAsync(18);
        await Seed.EmptyRoundTopicAsync("Empty");
        var gameId = await Dal.Games.CreateGameAsync("ru");
        await Dal.Games.GetTopicsAsync(gameId); // all topics with questions are in the round

        Assert.Null(await Dal.Games.GetCatQuestionAsync(gameId));
    }

    [Fact]
    public async Task Last_game_is_the_most_recently_created_one()
    {
        await Dal.Games.CreateGameAsync("ru");
        await Task.Delay(20);
        var newest = await Dal.Games.CreateGameAsync("en");

        Assert.Equal(newest, await Dal.Games.GetLastGameAsync());
    }

    [Fact]
    public async Task Game_creation_time_is_stored_in_utc()
    {
        var before = DateTime.UtcNow;
        var gameId = await Dal.Games.CreateGameAsync("ru");

        await using var ctx = Db.CreateContext();
        var createdAt = (await ctx.Set<GameSession>().SingleAsync(g => g.Id == gameId)).CreatedAt;

        Assert.InRange(createdAt, before.AddSeconds(-5), DateTime.UtcNow.AddSeconds(5));
    }
}

public sealed class GameServiceTests_SqlServer(SqlServerTestDatabase db)
    : GameServiceTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class GameServiceTests_PostgreSql(PostgreSqlTestDatabase db)
    : GameServiceTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
