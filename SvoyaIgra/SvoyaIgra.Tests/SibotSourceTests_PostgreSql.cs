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
            "Difficulty" smallint NOT NULL, "Language" varchar(8) NOT NULL, "CreatedAt" timestamp NOT NULL DEFAULT now(),
            "Status" varchar(16) NOT NULL DEFAULT 'submitted' CONSTRAINT "CK_Topics_Status" CHECK ("Status" IN ('draft', 'submitted', 'review', 'returned', 'accepted')),
            "StatusNote" text, "StatusAt" timestamp NOT NULL DEFAULT now(), "NotifiedAt" timestamp);
        CREATE TABLE "Sibot"."Questions" ("Id" uuid PRIMARY KEY, "TopicId" uuid NOT NULL REFERENCES "Sibot"."Topics", "Type" varchar(16) NOT NULL, "Text" text,
            "Difficulty" smallint NOT NULL, "Answer" text NOT NULL, "MediaPath" varchar(512), "AnswerMediaPath" varchar(512), "AnswerMediaType" varchar(16),
            "MediaFileId" varchar(256), "AnswerMediaFileId" varchar(256), "CreatedAt" timestamp NOT NULL DEFAULT now());
        CREATE TABLE "Sibot"."Reviews" ("QuestionId" uuid PRIMARY KEY REFERENCES "Sibot"."Questions" ON DELETE CASCADE, "Mark" varchar(16) NOT NULL
            CONSTRAINT "CK_Reviews_Mark" CHECK ("Mark" IN ('ok', 'fix', 'fixed', 'reject')), "Note" text, "Correction" text, "ReviewedAt" timestamp NOT NULL);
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
    public void Without_a_connection_of_its_own_there_is_no_bot()
    {
        Assert.False(Source(Config(("Database:Provider", "PostgreSql"), ("ConnectionStrings:SvoyaIgraDbContext", db.ConnectionString))).IsConfigured);
    }

    private ISubmissionService Bot => Source(Config(("ConnectionStrings:SibotDbContext", db.ConnectionString)));

    private async Task<BotTopic> TopicAsync() => Assert.Single(await ReadAsync());

    private async Task<BotTopic> SubmittedAsync()
    {
        await UserAsync("anna", null);
        await QuestionAsync("text", 1, "T");
        return await TopicAsync();
    }

    private async Task<BotTopic> TakenAsync()
    {
        await Bot.MoveAsync(await SubmittedAsync(), TopicState.InReview);
        return await TopicAsync();
    }

    [Fact]
    public async Task A_draft_is_not_shown()
    {
        await SubmittedAsync();
        await RunAsync("""UPDATE "Sibot"."Topics" SET "Status" = 'draft'""");
        Assert.Empty(await ReadAsync());
    }

    [Fact]
    public async Task A_topic_goes_to_the_reviewer_and_back()
    {
        var topic = await SubmittedAsync();
        Assert.Equal((TopicState.Submitted, null), (topic.State, topic.StateNote));

        await Bot.MoveAsync(topic, TopicState.InReview);
        topic = await TopicAsync();
        Assert.Equal(TopicState.InReview, topic.State);
        await RunAsync("""UPDATE "Sibot"."Topics" SET "NotifiedAt" = now()""");

        await Bot.MoveAsync(topic, TopicState.Returned, "  Почти  ");
        topic = await TopicAsync();
        Assert.Equal((TopicState.Returned, "Почти"), (topic.State, topic.StateNote));
        await RunAsync("DO $$ BEGIN IF NOT EXISTS (SELECT FROM \"Sibot\".\"Topics\" WHERE \"NotifiedAt\" IS NULL AND \"StatusAt\" BETWEEN (now() AT TIME ZONE 'utc') - interval '1 minute' AND (now() AT TIME ZONE 'utc')) THEN RAISE 'the author is not told, or at another time'; END IF; END $$");

        await Bot.MoveAsync(topic, TopicState.InReview);
        Assert.Equal("Почти", (await TopicAsync()).StateNote); // what was asked for the last time
    }

    [Fact]
    public async Task Marks_and_corrections_are_kept()
    {
        var topic = await TakenAsync();
        var question = topic.Questions[0];
        Assert.Equal((QuestionMark.None, null, null), (question.Mark, question.Note, question.Correction));
        var correction = new Correction(QuestionType.Choice, QuestionDifficulty.Level3, "Т\nA) «х»", "A");

        await Bot.MarkAsync(topic, question.Id, QuestionMark.Good, null, correction);
        question = (await TopicAsync()).Questions[0];
        Assert.Equal((QuestionMark.Good, null, correction), (question.Mark, question.Note, question.Correction));

        await Bot.MarkAsync(topic, question.Id, QuestionMark.Fix, " Уточни год ");
        question = (await TopicAsync()).Questions[0];
        Assert.Equal((QuestionMark.Fix, "Уточни год", null), (question.Mark, question.Note, question.Correction));

        await RunAsync("""UPDATE "Sibot"."Reviews" SET "Mark" = 'fixed'"""); // the bot, when its author edits
        Assert.Equal(QuestionMark.Fixed, (await TopicAsync()).Questions[0].Mark);
        await Bot.MarkAsync(topic, question.Id, QuestionMark.Rejected);
        Assert.Equal(QuestionMark.Rejected, (await TopicAsync()).Questions[0].Mark);
    }

    [Theory]
    [InlineData(TopicState.Submitted)] // taken back by another window
    [InlineData(TopicState.InReview)] // and taken again: another round
    public async Task A_topic_that_has_moved_since_it_was_read_is_refused(TopicState last)
    {
        var topic = await TakenAsync();
        await Bot.MoveAsync(topic, TopicState.Submitted);
        if (last == TopicState.InReview) await Bot.MoveAsync(await TopicAsync(), TopicState.InReview);
        var isStored = false;

        await Assert.ThrowsAsync<BankRuleException>(() => Bot.MoveAsync(topic, TopicState.Accepted, null, () => { isStored = true; return Task.CompletedTask; }));
        await Assert.ThrowsAsync<BankRuleException>(() => Bot.MarkAsync(topic, topic.Questions[0].Id, QuestionMark.Good));

        Assert.False(isStored);
        Assert.Equal((last, QuestionMark.None), ((await TopicAsync()).State, (await TopicAsync()).Questions[0].Mark));
    }

    [Theory]
    [InlineData(TopicState.Accepted)]
    [InlineData(TopicState.Returned)]
    public async Task A_window_that_does_not_know_the_marks_cannot_give_the_topic_away(TopicState to)
    {
        var old = await TakenAsync();
        await Bot.MarkAsync(old, old.Questions[0].Id, QuestionMark.Rejected);

        await Assert.ThrowsAsync<BankRuleException>(() => Bot.MoveAsync(old, to));
        Assert.Equal(TopicState.InReview, (await TopicAsync()).State);

        await Bot.MoveAsync(await TopicAsync(), to);
        Assert.Equal(to, (await TopicAsync()).State);
    }

    [Fact]
    public async Task Taking_a_topic_waits_for_its_author_who_saves_something()
    {
        var topic = await SubmittedAsync();
        await using var ctx = db.CreateContext(); // the bot: the author takes the topic back
        await using var edit = await ctx.Database.BeginTransactionAsync();
        await ctx.Database.ExecuteSqlRawAsync("""UPDATE "Sibot"."Topics" SET "Status" = 'draft'""");

        var take = Bot.MoveAsync(topic, TopicState.InReview);
        await Task.Delay(500);
        Assert.False(take.IsCompleted);
        await edit.CommitAsync();

        await Assert.ThrowsAsync<BankRuleException>(() => take);
        Assert.Empty(await ReadAsync());
    }

    [Fact]
    public async Task What_goes_with_a_move_and_fails_takes_it_back()
    {
        var topic = await TakenAsync();

        await Assert.ThrowsAsync<IOException>(() => Bot.MoveAsync(topic, TopicState.Accepted, null, () => throw new IOException("the bank")));

        Assert.Equal(TopicState.InReview, (await TopicAsync()).State);
    }

    [Fact]
    public async Task The_rights_the_readme_of_the_bot_gives_are_enough()
    {
        var topic = await SubmittedAsync();
        await RunAsync("""
            DO $$ BEGIN IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'reviewer') THEN CREATE ROLE reviewer; END IF; END $$;
            GRANT USAGE ON SCHEMA "Sibot" TO reviewer;
            GRANT SELECT ON "Sibot"."Users", "Sibot"."Topics", "Sibot"."Questions", "Sibot"."Reviews" TO reviewer;
            GRANT UPDATE ("Status", "StatusNote", "StatusAt", "NotifiedAt") ON "Sibot"."Topics" TO reviewer;
            GRANT INSERT, UPDATE ON "Sibot"."Reviews" TO reviewer;
            """);
        var own = new Npgsql.NpgsqlConnectionStringBuilder(db.ConnectionString) { Options = "-c role=reviewer" };
        var bot = Source(Config(("ConnectionStrings:SibotDbContext", own.ConnectionString)));

        await bot.MoveAsync(topic, TopicState.InReview);
        topic = Assert.Single(await bot.ReadAsync());
        await bot.MarkAsync(topic, topic.Questions[0].Id, QuestionMark.Good);
        await bot.MarkAsync(topic, topic.Questions[0].Id, QuestionMark.Fix, "Год");
        await bot.MoveAsync(Assert.Single(await bot.ReadAsync()), TopicState.Returned);

        Assert.Equal((TopicState.Returned, QuestionMark.Fix), ((await TopicAsync()).State, (await TopicAsync()).Questions[0].Mark));
    }
}
