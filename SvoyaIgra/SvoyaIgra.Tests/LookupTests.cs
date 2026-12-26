using SvoyaIgra.Dal.Dto;
using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

/// <summary>SQL Server compares names case-insensitively by default; every provider must behave the same.</summary>
public abstract class LookupTests<TDb>(TDb db) : DalTestBase<TDb>(db) where TDb : TestDatabase
{
    [Fact]
    public async Task Author_is_found_by_name_ignoring_case()
    {
        var created = await Dal.Authors.CreateAuthorAsync("Ivan Petrov");

        var found = await Dal.Authors.GetAuthorAsync("ivan PETROV");

        Assert.Equal(created!.Id, found?.Id);
    }

    [Fact]
    public async Task Topic_is_found_by_name_ignoring_case()
    {
        var created = await Dal.Topics.CreateTopicAsync("Фильмы", TopicDifficulty.Round, "ru");

        var found = await Dal.Topics.GetTopicAsync("фильмы");

        Assert.Equal(created!.Id, found?.Id);
    }

    [Fact]
    public async Task The_rounds_of_a_topic_are_kept_as_their_number()
    {
        var any = await Dal.Topics.CreateTopicAsync("Any", TopicDifficulty.Round, "ru");
        var early = await Dal.Topics.CreateTopicAsync("Early", TopicDifficulty.Round, "ru", TopicRounds.FirstOrSecond);
        Assert.Equal((TopicRounds.Any, TopicRounds.FirstOrSecond), (any!.Rounds, early!.Rounds));

        await Dal.Topics.SetRoundsAsync(early.Id, TopicRounds.SecondOrThird);

        await using var ctx = Db.CreateContext();
        Assert.Equal(23, await ctx.Database.SqlQueryRaw<int>("SELECT \"Rounds\" AS \"Value\" FROM \"QBank\".\"Topic\" WHERE \"Name\" = 'Early'").SingleAsync());
        Assert.Equal(TopicRounds.SecondOrThird, (await Dal.Topics.GetTopicAsync(early.Id))!.Rounds);
        await Dal.Topics.SetRoundsAsync(early.Id, TopicRounds.Any);
        Assert.Equal(TopicRounds.Any, (await Dal.Topics.GetTopicAsync(early.Id))!.Rounds);
    }

    [Fact]
    public async Task Rounds_that_are_none_and_a_round_of_a_final_topic_are_refused()
    {
        var round = await Seed.RoundTopicAsync("Round");
        var final = await Seed.FinalTopicAsync("Final");

        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Topics.SetRoundsAsync(round, (TopicRounds)13));
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Topics.SetRoundsAsync(final, TopicRounds.Third));
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Topics.CreateTopicAsync("Final 2", TopicDifficulty.Final, "ru", TopicRounds.First));
        await Assert.ThrowsAsync<SetupRuleException>(() => Dal.Topics.SetRoundsAsync(-1, TopicRounds.First));
    }

    [Fact]
    public async Task An_older_version_can_still_add_a_topic()
    {
        await using var ctx = Db.CreateContext();
        await ctx.Database.ExecuteSqlRawAsync("INSERT INTO \"QBank\".\"Topic\" (\"Name\", \"Lang\", \"Difficulty\") VALUES ('Old', 'ru', 1)");

        Assert.Equal(TopicRounds.Any, (await Dal.Topics.GetTopicAsync("Old"))!.Rounds);
    }

    [Fact]
    public async Task Questions_by_topic_can_be_read_after_the_call_returns()
    {
        var topicId = await Seed.RoundTopicAsync("Topic");

        var questions = await Dal.Questions.GetQuestionsByTopicAsync(topicId);

        Assert.Equal(5, questions!.Count());
    }

    [Fact]
    public async Task Questions_by_author_can_be_read_after_the_call_returns()
    {
        await Seed.RoundTopicAsync("Topic 1");
        await Seed.RoundTopicAsync("Topic 2");
        var authorId = (await Dal.Authors.GetAllAuthorsAsync()).Single().Id;

        var questions = await Dal.Questions.GetQuestionsByAuthorAsync(authorId);

        Assert.Equal(10, questions!.Count());
    }

    [Fact]
    public async Task All_authors_and_topics_are_listed()
    {
        await Dal.Authors.CreateAuthorAsync("A");
        await Dal.Authors.CreateAuthorAsync("B");
        await Seed.RoundTopicAsync("Round");
        await Seed.FinalTopicAsync("Final");

        Assert.Equal(3, (await Dal.Authors.GetAllAuthorsAsync()).Count()); // + the seed author
        Assert.Equal(["Final", "Round"], Dal.Topics.GetAllTopics().Select(t => t.Name).Order());
    }
}

public sealed class LookupTests_SqlServer(SqlServerTestDatabase db)
    : LookupTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class LookupTests_PostgreSql(PostgreSqlTestDatabase db)
    : LookupTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
