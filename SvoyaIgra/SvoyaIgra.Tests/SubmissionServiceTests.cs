using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

/// <summary>Questions of the bot and the decisions about them, which are kept in the bank.</summary>
public abstract class SubmissionServiceTests<TDb>(TDb db) : DalTestBase<TDb>(db) where TDb : TestDatabase
{
    private const string Media = "abcdef01-0000-0000-0000-000000000001";

    private sealed class FakeBot : IBotSource
    {
        public List<BotTopic> Topics { get; } = [];
        public Task<IReadOnlyList<BotTopic>> ReadAsync() => Task.FromResult<IReadOnlyList<BotTopic>>(Topics.ToList());
    }

    private readonly FakeBot _bot = new();

    private ISubmissionService Service => new SubmissionService(Db.ContextFactory, _bot);

    private static BotQuestion Question(string text, int level = 1, string? answer = null, QuestionType type = QuestionType.Text) =>
        new(Guid.NewGuid(), type, level, text, answer ?? $"{text} answer", null, null);

    private BotTopic Topic(string name, params BotQuestion[] questions)
    {
        var topic = new BotTopic(Guid.NewGuid(), name, "ru", 2, 777_000_000_001, "Анна", questions);
        _bot.Topics.Add(topic);
        return topic;
    }

    private static Approval Approve(BotTopic topic, BotQuestion q, int? topicId = null, int? authorId = null, string? authorName = null, string? media = null, DateTime? filesAt = null) =>
        new(topic, q, topicId, topic.Name, authorId, authorName ?? topic.AuthorName, q.Type, (QuestionDifficulty)q.Level, q.Text!, q.Answer, media, filesAt);

    private void Edit(BotTopic topic, BotQuestion question, BotQuestion now)
    {
        var i = _bot.Topics.IndexOf(topic);
        _bot.Topics[i] = topic with { Questions = topic.Questions.Select(q => q == question ? now : q).ToList() };
    }

    private async Task<SubmittedQuestion> ReadAsync(Guid id) => (await Service.GetAsync()).SelectMany(t => t.Questions).Single(q => q.Question.Id == id);

    private async Task<BankQuestionDto> BankAsync(int id) => (await Dal.Bank.GetBankAsync()).SelectMany(t => t.Questions).Single(q => q.Id == id);

    [Fact]
    public async Task What_nobody_decided_about_is_new()
    {
        var topic = Topic("Кино", Question("Q"));

        var read = Assert.Single(await Service.GetAsync());

        Assert.Equal((topic, null, null), (read.Topic, read.BankTopicId, read.BankAuthorId));
        Assert.Equal((SubmissionStatus.New, null), (read.Questions[0].Status, read.Questions[0].BankQuestionId));
    }

    [Fact]
    public async Task An_approved_question_is_in_the_bank_with_its_topic_and_author()
    {
        var (first, second) = (Question("Q1", 3), Question("Q2", 4));
        var topic = Topic("Кино", first, second);

        var id = await Service.ApproveAsync(Approve(topic, first, media: Media.ToUpperInvariant()));
        await Service.ApproveAsync(Approve(topic, second));

        var bank = Assert.Single(await Dal.Bank.GetBankAsync());
        Assert.Equal(("Кино", "ru", TopicDifficulty.Round, TopicRounds.Second), (bank.Name, bank.Lang, bank.Difficulty, bank.Rounds));
        Assert.Equal([("Q1", QuestionDifficulty.Level3, Media, "Анна"), ("Q2", QuestionDifficulty.Level4, null, "Анна")],
            bank.Questions.Select(q => (q.Text, q.Difficulty, q.MultimediaId, q.AuthorName)));
        Assert.Equal((SubmissionStatus.Approved, (int?)id), ((await ReadAsync(first.Id)).Status, (await ReadAsync(first.Id)).BankQuestionId));
        var read = Assert.Single(await Service.GetAsync());
        Assert.Equal((bank.Id, bank.Questions[0].AuthorId), (read.BankTopicId, read.BankAuthorId));
        Assert.Equal(DateTimeKind.Utc, read.Questions[0].ReviewedAt!.Value.Kind);
    }

    [Fact]
    public async Task The_author_is_known_by_the_telegram_id_whatever_the_name_is()
    {
        var author = await Seed.AuthorAsync("Аня");
        var (first, second) = (Question("Q1"), Question("Q2"));
        var topic = Topic("Кино", first, second);

        await Service.ApproveAsync(Approve(topic, first, authorId: author)); // chosen by the user once
        Assert.Equal(author, Assert.Single(await Service.GetAsync()).BankAuthorId); // the next time it is known
        await Service.ApproveAsync(Approve(topic, second, authorId: author));

        Assert.All((await Dal.Bank.GetBankAsync()).Single().Questions, q => Assert.Equal(author, q.AuthorId));
    }

    [Fact]
    public async Task An_author_of_the_same_name_is_taken_but_not_one_with_another_telegram_id()
    {
        var author = await Seed.AuthorAsync("анна");
        var topic = Topic("Кино", Question("Q1"));
        await Service.ApproveAsync(Approve(topic, topic.Questions[0]));
        Assert.Equal(author, Assert.Single(await Service.GetAsync()).BankAuthorId);

        var other = Topic("Море", Question("Q2")) with { AuthorTelegramId = 5 };
        await Assert.ThrowsAsync<BankRuleException>(() => Service.ApproveAsync(Approve(other, other.Questions[0])));

        Assert.Single((await Dal.Bank.GetBankAsync()).SelectMany(t => t.Questions)); // nothing of it was written, no topic either
        Assert.Single(await Dal.Bank.GetBankAsync());
    }

    [Fact]
    public async Task One_account_can_send_for_somebody_else()
    {
        var topic = Topic("Кино", Question("Q1"), Question("Q2"), Question("Q3"));
        await Service.ApproveAsync(Approve(topic, topic.Questions[0]));

        await Service.ApproveAsync(Approve(topic, topic.Questions[1], authorName: "Пётр"));
        await Service.ApproveAsync(Approve(topic, topic.Questions[2], authorName: "пётр"));

        var bank = (await Dal.Bank.GetBankAsync()).Single().Questions;
        Assert.Equal(["Анна", "Пётр", "Пётр"], bank.Select(q => q.AuthorName));
        Assert.Equal(bank[0].AuthorId, Assert.Single(await Service.GetAsync()).BankAuthorId); // the account stays hers
        Assert.Equal([777_000_000_001, null], (await Dal.Authors.GetAllAuthorsAsync()).OrderBy(a => a.Name).Select(a => a.ExternalId));
    }

    [Fact]
    public async Task What_files_were_seen_and_which_are_in_the_bank_are_two_dates()
    {
        var question = Question("Q");
        var topic = Topic("Кино", question);
        var (first, second) = (new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc));
        async Task<(DateTime?, DateTime?)> Dates() => await ReadAsync(question.Id) is var q ? (q.FilesSeenAt, q.FilesTakenAt) : default;

        await Service.ApproveAsync(Approve(topic, question, media: Media, filesAt: first));
        Assert.Equal((first, first), await Dates());

        await Service.RejectAsync(topic, question, null, second);
        Assert.Equal((second, first), await Dates());

        await Service.ReopenAsync(question.Id);
        Assert.Equal((second, first), await Dates()); // the bank still has the old ones

        await Service.ApproveAsync(Approve(topic, question, filesAt: second)); // without the files
        Assert.Equal((second, first), await Dates());
    }

    [Fact]
    public async Task It_goes_to_the_topic_that_was_chosen_and_the_next_ones_follow()
    {
        var bankTopic = await Seed.EmptyRoundTopicAsync("Фильмы");
        var topic = Topic("Кино", Question("Q1"), Question("Q2"));

        await Service.ApproveAsync(Approve(topic, topic.Questions[0], topicId: bankTopic));

        Assert.Equal(bankTopic, Assert.Single(await Service.GetAsync()).BankTopicId);
        Assert.Single((await Dal.Bank.GetBankAsync()).Single().Questions);
        await Assert.ThrowsAsync<BankRuleException>(() => Service.ApproveAsync(Approve(topic, topic.Questions[1], topicId: 987654)));
    }

    [Fact]
    public async Task A_question_the_topic_has_already_is_linked_and_not_added()
    {
        var topic = Topic("Кино", Question("Самая  длинная РЕКА?", answer: "Нил"));
        var bankTopic = await Seed.EmptyRoundTopicAsync("Кино");
        var old = await Seed.QuestionAsync(bankTopic, 1, await Seed.AuthorAsync("Борис"), "Самая длинная река?");
        await Dal.Questions.UpdateQuestionAsync(new UpdateQuestionRequestDto
        {
            Id = old, TopicId = bankTopic, AuthorId = (await BankAsync(old)).AuthorId, Type = QuestionType.Text, Difficulty = QuestionDifficulty.Level1,
            Text = "Самая длинная река?", Answer = "Нил",
        });

        var id = await Service.ApproveAsync(Approve(topic, topic.Questions[0], bankTopic, media: Media));

        Assert.Equal(old, id);
        var question = Assert.Single((await Dal.Bank.GetBankAsync()).Single().Questions);
        Assert.Equal(("Борис", Media), (question.AuthorName, question.MultimediaId)); // it had no files
    }

    [Fact]
    public async Task An_edit_in_the_bot_makes_it_changed_and_approving_it_again_updates_the_same_question()
    {
        var question = Question("Q", 2);
        var topic = Topic("Кино", question);
        var id = await Service.ApproveAsync(Approve(topic, question, media: Media));
        var home = (await Dal.Bank.GetBankAsync()).Single().Id;
        var moved = await Seed.EmptyRoundTopicAsync("Другая");
        await using (var ctx = Db.CreateContext()) await ctx.Set<Question>().ExecuteUpdateAsync(s => s.SetProperty(q => q.TopicId, moved));
        var now = question with { Text = "Q better", Level = 5 };
        Edit(topic, question, now);

        var changed = await ReadAsync(question.Id);
        Assert.Equal((SubmissionStatus.Changed, (int?)id), (changed.Status, changed.BankQuestionId));
        Assert.Equal(id, await Service.ApproveAsync(Approve(topic, now, home)));

        var stored = await BankAsync(id);
        // Where it is and what it costs was decided in the bank; no new files: it keeps its own.
        Assert.Equal(("Q better", moved, QuestionDifficulty.Level2, Media), (stored.Text, stored.TopicId, stored.Difficulty, stored.MultimediaId));
        Assert.Equal(SubmissionStatus.Approved, (await ReadAsync(question.Id)).Status);
    }

    [Fact]
    public async Task A_rejected_question_stays_so_until_it_is_changed_or_taken_back()
    {
        var question = Question("Q");
        var topic = Topic("Кино", question);

        await Service.RejectAsync(topic, question, "  Уже был такой  ");
        var rejected = await ReadAsync(question.Id);
        Assert.Equal((SubmissionStatus.Rejected, "Уже был такой"), (rejected.Status, rejected.Note));
        Assert.Empty(await Dal.Bank.GetBankAsync());

        await Service.ReopenAsync(question.Id);
        Assert.Equal(SubmissionStatus.New, (await ReadAsync(question.Id)).Status);

        await Service.RejectAsync(topic, question, null);
        Edit(topic, question, question with { Answer = "Another" });
        Assert.Equal(SubmissionStatus.Changed, (await ReadAsync(question.Id)).Status);
    }

    [Fact]
    public async Task A_rejected_change_that_is_taken_back_is_still_about_the_same_question()
    {
        var question = Question("Q");
        var topic = Topic("Кино", question);
        var id = await Service.ApproveAsync(Approve(topic, question));
        var now = question with { Text = "Worse" };
        Edit(topic, question, now);
        await Service.RejectAsync(topic, now, null);
        Assert.Equal((SubmissionStatus.Rejected, (int?)id), ((await ReadAsync(question.Id)).Status, (await ReadAsync(question.Id)).BankQuestionId));
        Assert.Equal("Q", (await BankAsync(id)).Text);

        await Service.ReopenAsync(question.Id);

        Assert.Equal((SubmissionStatus.Changed, (int?)id), ((await ReadAsync(question.Id)).Status, (await ReadAsync(question.Id)).BankQuestionId));
    }

    [Fact]
    public async Task An_approved_question_deleted_in_the_bank_can_be_deleted_there_and_comes_back_only_by_a_new_approval()
    {
        var question = Question("Q");
        var topic = Topic("Кино", question);
        var id = await Service.ApproveAsync(Approve(topic, question));

        await Dal.Questions.DeleteQuestionAsync(id);

        var read = await ReadAsync(question.Id);
        Assert.Equal((SubmissionStatus.Approved, null), (read.Status, read.BankQuestionId));
        Assert.NotEqual(id, await Service.ApproveAsync(Approve(topic, question)));
        Assert.Single((await Dal.Bank.GetBankAsync()).Single().Questions);
    }

    [Theory]
    [InlineData("", "A", "Кино", "Анна")]
    [InlineData("Q", " ", "Кино", "Анна")]
    [InlineData("Q", "A", " ", "Анна")]
    [InlineData("Q", "A", "Очень длинное имя темы, которое в базу банка никак не поместится", "Анна")]
    [InlineData("Q", "A", "Кино", "Очень длинное имя автора, которое в базу банка никак не поместится")]
    public async Task What_the_bank_cannot_take_is_refused(string text, string answer, string topicName, string authorName)
    {
        var question = Question(text, answer: answer);
        var topic = Topic("Кино", question);

        await Assert.ThrowsAsync<BankRuleException>(() => Service.ApproveAsync(Approve(topic, question) with { TopicName = topicName, AuthorName = authorName }));

        Assert.Empty(await Dal.Bank.GetBankAsync());
        Assert.Equal(SubmissionStatus.New, (await ReadAsync(question.Id)).Status);
    }

    [Fact]
    public void The_hash_changes_with_everything_the_author_can_change()
    {
        var question = Question("Q");
        BotQuestion[] edits =
        [
            question with { Text = "q" }, question with { Text = null }, question with { Answer = "x" }, question with { Level = 2 }, question with { Type = QuestionType.Picture },
            question with { File = new BotFile(Media, MultimediaForEnum.Question, "question.jpg") }, question with { AnswerFile = new BotFile(Media, MultimediaForEnum.Answer, "answer.jpg") },
        ];

        Assert.Equal(question.Hash, (question with { }).Hash);
        Assert.Equal(edits.Length + 1, edits.Select(e => e.Hash).Append(question.Hash).Distinct().Count());
    }
}

public sealed class SubmissionServiceTests_SqlServer(SqlServerTestDatabase db)
    : SubmissionServiceTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class SubmissionServiceTests_PostgreSql(PostgreSqlTestDatabase db)
    : SubmissionServiceTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
