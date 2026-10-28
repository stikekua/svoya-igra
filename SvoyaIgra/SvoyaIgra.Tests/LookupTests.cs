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
