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
        CREATE TABLE "Sibot"."Reviews" ("QuestionId" uuid PRIMARY KEY REFERENCES "Sibot"."Questions" ON DELETE CASCADE, "Status" varchar(16) NOT NULL
            CONSTRAINT "CK_Reviews_Status" CHECK ("Status" IN ('waiting', 'returned', 'approved', 'rejected')),
            "Note" text, "ReviewedAt" timestamp NOT NULL, "NotifiedAt" timestamp);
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

    private static ISubmissionService Source(IConfiguration config) =>
        new ServiceCollection().AddSubmissions(config).BuildServiceProvider().GetRequiredService<ISubmissionService>();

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
        Assert.Equal(new BotFile("0c0c0c0c-0000-0000-0000-000000000002", MultimediaForEnum.Question, "question.jpg", null), topic.Questions[1].File);
        Assert.Equal(new BotFile("0c0c0c0c-0000-0000-0000-000000000002", MultimediaForEnum.Answer, "answer.mp4", null), topic.Questions[1].AnswerFile);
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
    public void Without_a_connection_of_its_own_there_is_no_bot()
    {
        Assert.False(Source(Config(("Database:Provider", "PostgreSql"), ("ConnectionStrings:SvoyaIgraDbContext", db.ConnectionString))).IsConfigured);
    }

    private ISubmissionService Bot => Source(Config(("ConnectionStrings:SibotDbContext", db.ConnectionString)));

    private async Task<BotTopic> TopicAsync() => Assert.Single(await ReadAsync());

    private async Task<BotQuestion> OneAsync() => Assert.Single(Assert.Single(await ReadAsync()).Questions);

    [Fact]
    public async Task A_decision_is_kept_by_the_bot_and_can_change()
    {
        await UserAsync("anna", null);
        await QuestionAsync("text", 1, "T");
        var question = await OneAsync();
        Assert.Equal((SubmissionStatus.New, null, null), (question.Status, question.Note, question.ReviewedAt));

        await Bot.DecideAsync(await TopicAsync(), question, SubmissionStatus.Returned, "Уточни год");
        var returned = await OneAsync();
        Assert.Equal((SubmissionStatus.Returned, "Уточни год"), (returned.Status, returned.Note));
        Assert.InRange(returned.ReviewedAt!.Value, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(1));

        await RunAsync("UPDATE \"Sibot\".\"Reviews\" SET \"Status\" = 'waiting', \"NotifiedAt\" = now()"); // what the bot does when its author edits
        var corrected = await OneAsync();
        Assert.Equal((SubmissionStatus.Fixed, "Уточни год"), (corrected.Status, corrected.Note));

        await Bot.DecideAsync(await TopicAsync(), corrected, SubmissionStatus.Approved);
        Assert.Equal((SubmissionStatus.Approved, null), ((await OneAsync()).Status, (await OneAsync()).Note));
        await RunAsync("DO $$ BEGIN IF NOT EXISTS (SELECT FROM \"Sibot\".\"Reviews\" WHERE \"NotifiedAt\" IS NULL) THEN RAISE 'the author is not told again'; END IF; END $$");

        await Bot.DecideAsync(await TopicAsync(), await OneAsync(), SubmissionStatus.New);
        Assert.Equal(SubmissionStatus.New, (await OneAsync()).Status);
    }

    [Theory]
    [InlineData("\"Questions\" SET \"Text\" = 'Better'")]
    [InlineData("\"Topics\" SET \"Language\" = 'en'")] // it would go to a topic of another language
    [InlineData("\"Questions\" SET \"MediaFileId\" = 'another'")] // a replaced file keeps its key
    public async Task A_question_changed_since_it_was_read_is_not_decided_about(string change)
    {
        await UserAsync("anna", null);
        await QuestionAsync("picture", 1, "T", "0c0c0c0c-0000-0000-0000-000000000002/Question/question.jpg");
        var topic = await TopicAsync();
        var question = topic.Questions[0];
        await RunAsync($"UPDATE \"Sibot\".{change}");
        var isStored = false;

        await Assert.ThrowsAsync<BankRuleException>(() => Bot.DecideAsync(topic, question, SubmissionStatus.Approved, null, () => { isStored = true; return Task.CompletedTask; }));

        Assert.False(isStored);
        Assert.Equal(SubmissionStatus.New, (await OneAsync()).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // there is a decision already
    public async Task An_edit_that_was_saved_while_the_decision_waited_for_it_is_seen(bool isReviewed)
    {
        await UserAsync("anna", null);
        await QuestionAsync("text", 1, "T");
        if (isReviewed) await Bot.DecideAsync(await TopicAsync(), await OneAsync(), SubmissionStatus.New);
        var topic = await TopicAsync();
        await using var ctx = db.CreateContext(); // the bot, saving an edit
        await using var edit = await ctx.Database.BeginTransactionAsync();
        await ctx.Database.ExecuteSqlRawAsync("""SELECT 1 FROM "Sibot"."Questions" FOR UPDATE""");
        await ctx.Database.ExecuteSqlRawAsync("""SELECT 1 FROM "Sibot"."Reviews" FOR UPDATE""");
        await ctx.Database.ExecuteSqlRawAsync("""UPDATE "Sibot"."Questions" SET "Text" = 'Better'""");

        var isStored = false;
        var decision = Bot.DecideAsync(topic, topic.Questions[0], SubmissionStatus.Approved, null, () => { isStored = true; return Task.CompletedTask; });
        await Task.Delay(500);
        Assert.False(decision.IsCompleted);
        await edit.CommitAsync();

        await Assert.ThrowsAsync<BankRuleException>(() => decision);
        Assert.False(isStored);
        Assert.Equal(("Better", SubmissionStatus.New), ((await OneAsync()).Text, (await OneAsync()).Status));
    }

    [Fact]
    public async Task What_goes_with_a_decision_and_fails_takes_it_back()
    {
        await UserAsync("anna", null);
        await QuestionAsync("text", 1, "T");

        await Assert.ThrowsAsync<IOException>(async () => await Bot.DecideAsync(await TopicAsync(), await OneAsync(), SubmissionStatus.Approved, null, () => throw new IOException("the bank")));

        Assert.Equal(SubmissionStatus.New, (await OneAsync()).Status);
    }

    [Fact]
    public async Task The_rights_the_design_asks_for_are_enough()
    {
        await UserAsync("anna", null);
        await QuestionAsync("text", 1, "T");
        await RunAsync("""
            DO $$ BEGIN IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'reviewer') THEN CREATE ROLE reviewer; END IF; END $$;
            GRANT USAGE ON SCHEMA "Sibot" TO reviewer; GRANT SELECT ON ALL TABLES IN SCHEMA "Sibot" TO reviewer; GRANT INSERT, UPDATE ON "Sibot"."Reviews" TO reviewer;
            """);
        var own = new Npgsql.NpgsqlConnectionStringBuilder(db.ConnectionString) { Options = "-c role=reviewer" };
        var bot = Source(Config(("ConnectionStrings:SibotDbContext", own.ConnectionString)));

        var topic = Assert.Single(await bot.ReadAsync());
        await bot.DecideAsync(topic, topic.Questions[0], SubmissionStatus.Rejected, "Нет");

        Assert.Equal(SubmissionStatus.Rejected, (await OneAsync()).Status);
    }
}
