using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Dal;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Dal.Sibot;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

/// <summary>The tables of the bot as its own migrations create them; the bot is always on PostgreSQL.</summary>
public sealed class SibotSourceTests_PostgreSql(PostgreSqlTestDatabase db) : IClassFixture<PostgreSqlTestDatabase>, IAsyncLifetime
{
    private static readonly Guid Topic = Guid.NewGuid();

    public async ValueTask InitializeAsync() => await RunAsync("""
        DROP SCHEMA IF EXISTS "Sibot" CASCADE;
        CREATE SCHEMA "Sibot";
        CREATE TABLE "Sibot"."Users" ("Id" bigint PRIMARY KEY, "Username" varchar(64), "Fullname" varchar(256), "IsManager" boolean NOT NULL DEFAULT false,
            "Language" varchar(8), "AddedAt" timestamp NOT NULL DEFAULT now(), "UpdatedAt" timestamp NOT NULL DEFAULT now());
        CREATE TABLE "Sibot"."Topics" ("Id" uuid PRIMARY KEY, "UserId" bigint NOT NULL REFERENCES "Sibot"."Users", "Name" varchar(256) NOT NULL,
            "Difficulty" smallint NOT NULL, "Language" varchar(8) NOT NULL, "CreatedAt" timestamp NOT NULL DEFAULT now());
        CREATE TABLE "Sibot"."Questions" ("Id" uuid PRIMARY KEY, "TopicId" uuid NOT NULL REFERENCES "Sibot"."Topics", "Type" varchar(16) NOT NULL, "Text" text,
            "Difficulty" smallint NOT NULL, "Answer" text NOT NULL, "MediaPath" varchar(512), "AnswerMediaPath" varchar(512), "AnswerMediaType" varchar(16),
            "MediaFileId" varchar(256), "AnswerMediaFileId" varchar(256), "CreatedAt" timestamp NOT NULL DEFAULT now());
        """);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task RunAsync(string sql)
    {
        await using var ctx = db.CreateContext();
        await ctx.Database.ExecuteSqlRawAsync(sql);
    }

    private Task UserAsync(string? username, string? fullname) =>
        RunAsync($"""
            INSERT INTO "Sibot"."Users" ("Id", "Username", "Fullname") VALUES (777000000001, {Sql(username)}, {Sql(fullname)});
            INSERT INTO "Sibot"."Topics" ("Id", "UserId", "Name", "Difficulty", "Language") VALUES ('{Topic}', 777000000001, 'Кино', 3, 'ru');
            """);

    private Task QuestionAsync(string type, int level, string? text, string? media = null, string? answerMedia = null) =>
        RunAsync($"""
            INSERT INTO "Sibot"."Questions" ("Id", "TopicId", "Type", "Text", "Difficulty", "Answer", "MediaPath", "AnswerMediaPath")
            VALUES ('{Guid.NewGuid()}', '{Topic}', '{type}', {Sql(text)}, {level}, 'A', {Sql(media)}, {Sql(answerMedia)});
            """);

    private static string Sql(string? value) => value == null ? "NULL" : $"'{value}'";

    private static IBotSource Source(IConfiguration config) =>
        new ServiceCollection().AddSubmissions(config).BuildServiceProvider().GetRequiredService<IBotSource>();

    private Task<IReadOnlyList<BotTopic>> ReadAsync() => Source(Config(("ConnectionStrings:SibotDbContext", db.ConnectionString))).ReadAsync();

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value)).Build();

    [Fact]
    public async Task Topics_are_read_with_their_questions_by_level()
    {
        await UserAsync("anna", "Анна Иванова");
        await QuestionAsync("video", 5, "V", @"0C0C0C0C-0000-0000-0000-000000000001/Question/question.mp4");
        await QuestionAsync("text", 1, "T");
        await QuestionAsync("picture", 2, null, @"data/multimedia\0c0c0c0c-0000-0000-0000-000000000002\Question\question.jpg", "0c0c0c0c-0000-0000-0000-000000000002/Answer/answer.mp4");

        var topic = Assert.Single(await ReadAsync());

        Assert.Equal((Topic, "Кино", "ru", 3, 777000000001, "Анна Иванова"), (topic.Id, topic.Name, topic.Lang, topic.Round, topic.AuthorTelegramId, topic.AuthorName));
        Assert.Equal([(QuestionType.Text, 1, "T"), (QuestionType.Picture, 2, null), (QuestionType.Video, 5, "V")], topic.Questions.Select(q => (q.Type, q.Level, q.Text)));
        Assert.Null(topic.Questions[0].File);
        // Rows from before the bot had S3 hold a path of the machine that wrote them.
        Assert.Equal(new BotFile("0c0c0c0c-0000-0000-0000-000000000002", MultimediaForEnum.Question, "question.jpg"), topic.Questions[1].File);
        Assert.Equal(new BotFile("0c0c0c0c-0000-0000-0000-000000000002", MultimediaForEnum.Answer, "answer.mp4"), topic.Questions[1].AnswerFile);
        Assert.Equal("0c0c0c0c-0000-0000-0000-000000000001", topic.Questions[2].File!.MultimediaId);
    }

    [Theory]
    [InlineData("anna", null, "anna")]
    [InlineData("anna", "  ", "anna")]
    [InlineData(null, null, "Telegram 777000000001")]
    public async Task The_author_has_always_a_name(string? username, string? fullname, string expected)
    {
        await UserAsync(username, fullname);

        Assert.Equal(expected, Assert.Single(await ReadAsync()).AuthorName);
    }

    [Fact]
    public async Task The_bot_is_in_the_database_of_the_bank_unless_it_has_its_own()
    {
        await UserAsync("anna", null);

        var bank = Config(("Database:Provider", "PostgreSql"), ("ConnectionStrings:SvoyaIgraDbContext", db.ConnectionString));
        Assert.Single(await Source(bank).ReadAsync());
    }
}
