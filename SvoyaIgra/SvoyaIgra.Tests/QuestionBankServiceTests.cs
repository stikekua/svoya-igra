using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

public abstract class QuestionBankServiceTests<TDb>(TDb db) : DalTestBase<TDb>(db) where TDb : TestDatabase
{
    private static BankImportQuestion Question(string text, int level = 1, string? answer = null, string? media = null,
        QuestionType type = QuestionType.Text) => new(type, (QuestionDifficulty)level, text, answer ?? $"{text} answer", media);

    private static BankImport Import(params BankImportTopic[] topics) => new("Importer", "ru", topics);

    private static BankImportTopic NewTopic(string name, params BankImportQuestion[] questions) =>
        new(null, name, TopicDifficulty.Round, questions);

    private async Task<(int Authors, int Topics, int Questions)> RowsAsync()
    {
        await using var ctx = Db.CreateContext();
        return (await ctx.Set<Author>().CountAsync(), await ctx.Set<Topic>().CountAsync(), await ctx.Set<Question>().CountAsync());
    }

    [Fact]
    public async Task The_bank_has_topics_with_questions_and_authors()
    {
        var cinema = await Seed.RoundTopicAsync("Кино", levels: [2, 1]);
        await Seed.EmptyRoundTopicAsync("Автомобили");
        await Seed.FinalTopicAsync("Финал", "en");
        var author = await Seed.AuthorAsync("Second");
        var second = await Seed.QuestionAsync(cinema, 1, author, "One more");
        await Dal.Questions.SetQuestionMultimediaIdAsync(second, "ABCDEF01-0000-0000-0000-000000000001");

        var bank = await Dal.Bank.GetBankAsync();

        Assert.Equal(["Автомобили", "Кино", "Финал"], bank.Select(t => t.Name));
        Assert.Empty(bank[0].Questions);
        Assert.Equal(["Кино question 1", "One more", "Кино question 2"], bank[1].Questions.Select(q => q.Text));
        Assert.Equal((author, "Second", cinema), (bank[1].Questions[1].AuthorId, bank[1].Questions[1].AuthorName, bank[1].Questions[1].TopicId));
        Assert.Null(bank[1].Questions[0].MultimediaId);
        Assert.Equal("ABCDEF01-0000-0000-0000-000000000001", bank[1].Questions[1].MultimediaId);
        Assert.Equal(("en", TopicDifficulty.Final, QuestionDifficulty.LevelFinal), (bank[2].Lang, bank[2].Difficulty, bank[2].Questions[0].Difficulty));
    }

    [Fact]
    public async Task An_import_adds_to_an_existing_topic_and_creates_a_new_one()
    {
        var known = await Seed.RoundTopicAsync("Known", levels: [1]);

        var result = await Dal.Bank.ImportAsync(new BankImport("Importer", "en",
        [
            new(known, "Known", TopicDifficulty.Round, [Question("Second", 2)]),
            new(null, "Fresh", TopicDifficulty.Final, [Question("Last", 6, media: "ABCDEF01-0000-0000-0000-000000000002", type: QuestionType.Picture)]),
        ]));

        Assert.Equal(new BankImportResult(Added: 2, Skipped: 0, MediaAdded: 0, TopicsCreated: 1), result);
        var bank = await Dal.Bank.GetBankAsync();
        Assert.Equal(["Known question 1", "Second"], bank.Single(t => t.Id == known).Questions.Select(q => q.Text));
        var fresh = bank.Single(t => t.Name == "Fresh");
        Assert.Equal(("en", TopicDifficulty.Final), (fresh.Lang, fresh.Difficulty));
        var last = Assert.Single(fresh.Questions);
        Assert.Equal((QuestionType.Picture, QuestionDifficulty.LevelFinal, "Last", "Last answer", "Importer", "abcdef01-0000-0000-0000-000000000002"),
            (last.Type, last.Difficulty, last.Text, last.Answer, last.AuthorName, last.MultimediaId));
    }

    [Fact]
    public async Task The_author_is_found_ignoring_case_or_created()
    {
        await Seed.AuthorAsync("IMPORTER");

        await Dal.Bank.ImportAsync(Import(NewTopic("A", Question("1"))));
        await Dal.Bank.ImportAsync(Import(NewTopic("A", Question("2"))) with { AuthorName = " Another " });

        Assert.Equal(["Another", "IMPORTER"], (await Dal.Authors.GetAllAuthorsAsync()).Select(a => a.Name).Order());
    }

    [Fact]
    public async Task The_same_import_again_adds_nothing()
    {
        var import = Import(NewTopic("Кино", Question("Первый"), Question("Второй", 2)));
        await Dal.Bank.ImportAsync(import);
        var before = await RowsAsync();

        var again = await Dal.Bank.ImportAsync(Import(NewTopic(" кино", Question("ПЕРВЫЙ ", answer: "первый  ANSWER"), Question("Второй", 2))));

        Assert.Equal(new BankImportResult(0, 2, 0, 0), again);
        Assert.Equal(before, await RowsAsync());
    }

    [Fact]
    public async Task A_name_in_another_language_or_kind_is_another_topic()
    {
        await Seed.RoundTopicAsync("Кино", "en");
        await Seed.FinalTopicAsync("Кино");

        var result = await Dal.Bank.ImportAsync(Import(NewTopic("Кино", Question("1"))));

        Assert.Equal(1, result.TopicsCreated);
        Assert.Equal(3, (await Dal.Bank.GetBankAsync()).Count);
    }

    [Fact]
    public async Task A_repeat_inside_the_import_is_skipped()
    {
        var result = await Dal.Bank.ImportAsync(Import(NewTopic("A", Question("1"), Question("1"), Question("1", answer: "other"))));

        Assert.Equal((2, 1), (result.Added, result.Skipped));
    }

    [Fact]
    public async Task Two_topics_sent_to_one_do_not_double_a_question()
    {
        var known = await Seed.EmptyRoundTopicAsync("Known");

        var result = await Dal.Bank.ImportAsync(Import(
            new BankImportTopic(known, "A", TopicDifficulty.Round, [Question("1")]),
            new BankImportTopic(known, "B", TopicDifficulty.Round, [Question("1"), Question("2")])));

        Assert.Equal(new BankImportResult(2, 1, 0, 0), result);
    }

    [Fact]
    public async Task A_known_question_without_media_gets_them_and_keeps_its_own_otherwise()
    {
        const string first = "abcdef01-0000-0000-0000-000000000001", second = "abcdef01-0000-0000-0000-000000000002";
        await Dal.Bank.ImportAsync(Import(NewTopic("A", Question("bare"), Question("has", media: first))));

        var result = await Dal.Bank.ImportAsync(Import(NewTopic("A", Question("bare", media: second), Question("has", media: second))));

        Assert.Equal(new BankImportResult(0, 1, 1, 0), result);
        var questions = (await Dal.Bank.GetBankAsync()).Single().Questions;
        Assert.Equal([second, first], questions.Select(q => q.MultimediaId));
    }

    [Fact]
    public async Task A_failing_import_leaves_nothing()
    {
        await Seed.RoundTopicAsync("Known");
        var before = await RowsAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => Dal.Bank.ImportAsync(Import(
            NewTopic("Fresh", Question("1")),
            new BankImportTopic(int.MaxValue, "Gone", TopicDifficulty.Round, [Question("2")]))));

        Assert.Equal(before, await RowsAsync());
    }

    [Fact]
    public async Task A_shared_Id_is_found_ignoring_case()
    {
        const string shared = "abcdef01-0000-0000-0000-000000000001", own = "abcdef01-0000-0000-0000-000000000002";
        var topic = await Seed.EmptyRoundTopicAsync("A");
        var author = await Seed.AuthorAsync();
        var ids = new List<int>();
        foreach (var media in new[] { shared, shared.ToUpperInvariant(), own, null, null })
        {
            ids.Add(await Seed.QuestionAsync(topic, 1, author, $"q{ids.Count}"));
            if (media != null) await Dal.Questions.SetQuestionMultimediaIdAsync(ids[^1], media);
        }

        var isShared = new List<bool>();
        foreach (var id in ids) isShared.Add(await Dal.Bank.IsMultimediaSharedAsync(id));

        Assert.Equal([true, true, false, false, false], isShared);
        Assert.Equal([shared, own], (await Dal.Bank.GetUsedMultimediaIdsAsync()).Order());
    }
}

public sealed class QuestionBankServiceTests_SqlServer(SqlServerTestDatabase db)
    : QuestionBankServiceTests<SqlServerTestDatabase>(db), IClassFixture<SqlServerTestDatabase>;

public sealed class QuestionBankServiceTests_PostgreSql(PostgreSqlTestDatabase db)
    : QuestionBankServiceTests<PostgreSqlTestDatabase>(db), IClassFixture<PostgreSqlTestDatabase>;
