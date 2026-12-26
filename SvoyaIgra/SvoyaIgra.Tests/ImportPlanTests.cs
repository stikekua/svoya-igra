using SvoyaIgra.Dal.Dto;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.Shared.Entities;
using static SvoyaIgra.Shared.Entities.MultimediaForEnum;

namespace SvoyaIgra.Tests;

public sealed class ImportPlanTests
{
    private const string Id1 = "abcdef01-0000-0000-0000-000000000001", Id2 = "abcdef01-0000-0000-0000-000000000002";
    private int _line = 1;

    private CsvSetRow Row(string topic, string text, int level = 1, string answer = "A", string? media = null, QuestionType type = QuestionType.Text) =>
        new(++_line, topic, level == 6 ? TopicDifficulty.Final : TopicDifficulty.Round, (QuestionDifficulty)level, type, text, answer, media);

    private CsvSetRow[] FiveLevels(string topic) => Enumerable.Range(1, 5).Select(l => Row(topic, $"{topic} {l}", l)).ToArray();

    private static BankTopicDto Topic(int id, string name, string lang = "ru", TopicDifficulty kind = TopicDifficulty.Round, params (string Text, string? Media)[] questions) =>
        new(id, name, lang, kind, questions.Select((q, i) =>
            new BankQuestionDto(id * 100 + i, id, QuestionType.Text, (QuestionDifficulty)(i + 1), q.Text, "A", 1, "Author", q.Media)).ToList());

    private static SetFiles Files(params (string Id, MultimediaForEnum For, string Name)[] files) =>
        new(files.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => (IReadOnlyList<MediaFile>)g.Select(f => new MediaFile(f.For, f.Name, QuestionMedia.KindOf(f.Name))).ToList()));

    private static ImportPlan Plan(CsvSetRow[] rows, BankTopicDto[] bank, SetFiles? files = null, Dictionary<string, int?>? targets = null, params ImportProblem[] problems) =>
        ImportPlan.Build(new CsvSet(rows, problems), bank, "ru", files ?? Files(), targets ?? []);

    [Fact]
    public void A_topic_goes_to_the_one_of_the_same_name_language_and_kind()
    {
        var plan = Plan([Row("КИНО", "new")], [Topic(1, "Кино", "en"), Topic(2, "Кино", kind: TopicDifficulty.Final), Topic(3, "Кино ")]);

        var topic = Assert.Single(plan.Topics);
        Assert.Equal((3, 1, 0), (topic.Target.TopicId, topic.New, topic.Existing));
        Assert.Equal([3], topic.Choices.Select(c => c.TopicId));
    }

    [Fact]
    public void An_unknown_topic_is_a_new_one()
    {
        var plan = Plan(FiveLevels("Кино"), [Topic(1, "Музыка"), Topic(2, "Music", "en")]);

        var topic = Assert.Single(plan.Topics);
        Assert.Equal(new ImportTarget(null, "новая тема"), topic.Target);
        Assert.Equal([null, 1], topic.Choices.Select(c => c.TopicId));
        Assert.Empty(plan.Problems);
        Assert.True(plan.CanImport);
        Assert.Equal(5, plan.NewQuestions);
    }

    [Theory]
    [InlineData("en", TopicDifficulty.Round)]
    [InlineData("ru", TopicDifficulty.Final)]
    public void A_name_taken_in_another_language_or_kind_gives_a_new_topic_and_a_warning(string lang, TopicDifficulty kind)
    {
        var plan = Plan(FiveLevels("Кино"), [Topic(1, "кино", lang, kind)]);

        Assert.Null(plan.Topics[0].Target.TopicId);
        Assert.False(Assert.Single(plan.Problems).IsError);
        Assert.True(plan.CanImport);
    }

    [Fact]
    public void The_user_can_send_a_topic_elsewhere()
    {
        var bank = new[] { Topic(1, "Кино"), Topic(2, "Фильмы", questions: [("Кино 1", null), ("Кино 2", null)]) };

        var plan = Plan(FiveLevels("Кино"), bank, targets: new() { ["кино"] = 2 });

        Assert.Equal((2, "Фильмы", 3, 2), (plan.Topics[0].Target.TopicId, plan.Topics[0].Target.Label, plan.Topics[0].New, plan.Topics[0].Existing));
        Assert.Equal((2, 3), (plan.ToImport(" Me ").Topics[0].TopicId, plan.ToImport("Me").Topics[0].Questions.Count));
    }

    [Fact]
    public void A_choice_that_is_not_there_any_more_is_ignored()
    {
        Assert.Equal(1, Plan(FiveLevels("Кино"), [Topic(1, "Кино")], targets: new() { ["Кино"] = 77 }).Topics[0].Target.TopicId);
        Assert.Equal(1, Plan(FiveLevels("Кино"), [Topic(1, "Кино")], targets: new() { ["Кино"] = null }).Topics[0].Target.TopicId);
    }

    [Fact]
    public void The_same_text_with_another_answer_is_new_with_a_warning()
    {
        var plan = Plan([Row("Кино", "Кто?", answer: "B")], [Topic(1, "Кино", questions: [("Кто?", null), ("2", null), ("3", null), ("4", null), ("5", null)])]);

        Assert.Equal((1, 0), (plan.Topics[0].New, plan.Topics[0].Existing));
        Assert.Equal((2, false), (Assert.Single(plan.Problems).Line, plan.Problems[0].IsError));
    }

    [Fact]
    public void Pictures_under_one_text_are_no_warning()
    {
        var plan = Plan([Row("A", "Назовите", 1, "1", Id1, QuestionType.Picture), Row("A", "Назовите", 2, "2", Id2, QuestionType.Picture),
            Row("A", "3", 3), Row("A", "4", 4), Row("A", "5", 5)], [], Files((Id1, Question, "a.jpg"), (Id2, Question, "b.jpg")));

        Assert.Empty(plan.Problems);
        Assert.Equal(5, plan.NewQuestions);
    }

    [Fact]
    public void A_repeat_in_the_file_is_skipped_also_between_topics_that_go_to_one()
    {
        var plan = Plan([Row("A", "1"), Row("A", " 1 "), Row("B", "1")], [Topic(1, "A"), Topic(2, "B")], targets: new() { ["B"] = 1 });

        Assert.Equal([(1, 1), (0, 1)], plan.Topics.Select(t => (t.New, t.Existing)));
        Assert.Equal(1, plan.NewQuestions);
    }

    [Fact]
    public void A_known_question_without_media_gets_them_only_if_the_Id_has_files()
    {
        var bank = Topic(1, "A", questions: [("1", null), ("2", null), ("3", Id2), ("4", null), ("5", null)]);

        var plan = Plan([Row("A", "1", media: Id1), Row("A", "2", media: Id2), Row("A", "3", media: Id1)], [bank], Files((Id1, Answer, "a.jpg")));

        Assert.Equal((0, 2, 1), (plan.Topics[0].New, plan.Topics[0].Existing, plan.Topics[0].MediaAdded));
        Assert.Equal((0, true), (plan.NewQuestions, plan.CanImport));
        Assert.Equal(["1"], plan.ToImport("Me").Topics.Single().Questions.Select(q => q.Text));
        Assert.Equal([Id1], plan.MediaIds);
    }

    [Fact]
    public void An_Id_without_files_is_no_media_but_another_Id_is_kept()
    {
        var bank = Topic(1, "A", questions: [("1", Id1.ToUpperInvariant()), ("2", Id2), ("3", null), ("4", null), ("5", null)]);
        var files = Files((Id1, Question, "a.jpg"), (Id2, Question, "b.jpg")) with { NotStored = new HashSet<string> { Id1 } };

        var plan = Plan([Row("A", "1", media: Id1), Row("A", "1", media: Id1), Row("A", "2", media: Id1)], [bank], files);

        Assert.Equal((0, 2, 1), (plan.Topics[0].New, plan.Topics[0].Existing, plan.Topics[0].MediaAdded));
        Assert.Equal([Id1], plan.MediaIds);
    }

    [Fact]
    public void Missing_and_wrong_files_are_warnings()
    {
        var plan = Plan(
        [
            Row("A", "no Id", 1, type: QuestionType.Picture),
            Row("A", "no files", 2, media: Id2, type: QuestionType.Text),
            Row("A", "wrong kind", 3, media: Id1, type: QuestionType.Musical),
            Row("A", "Q\nA) a\nB) b\nC) c", 4, "a", type: QuestionType.Choice),
            Row("A", "fine", 5),
        ], [], Files((Id1, Question, "a.jpg"), (Id1, Answer, "notes.txt")));

        Assert.All(plan.Problems, p => Assert.False(p.IsError));
        Assert.Equal([2, 3, 4], plan.Problems.Select(p => p.Line!.Value).Distinct());
        Assert.Contains(plan.Problems, p => p.Line == 4 && p.Message.Contains("a.jpg"));
        Assert.Contains(plan.Problems, p => p.Line == 4 && p.Message.Contains("notes.txt"));
        Assert.True(plan.CanImport);
    }

    [Fact]
    public void A_topic_without_all_levels_is_a_warning_and_the_bank_counts()
    {
        Assert.Contains("400, 500", Assert.Single(Plan([Row("A", "1"), Row("A", "2", 2), Row("A", "3", 3)], []).Problems).Message);
        Assert.Empty(Plan([Row("A", "4", 4), Row("A", "5", 5)], [Topic(1, "A", questions: [("1", null), ("2", null), ("3", null)])]).Problems);
        Assert.Empty(Plan([Row("Финал", "1", 6)], []).Problems);
    }

    [Fact]
    public void An_error_closes_the_import_and_comes_first()
    {
        var plan = Plan([Row("A", "1")], [], problems: new ImportProblem(9, true, "bad"));

        Assert.False(plan.CanImport);
        Assert.Equal([true, false], plan.Problems.Select(p => p.IsError));
    }

    [Fact]
    public void Nothing_new_closes_it_too()
    {
        Assert.False(Plan([Row("A", "1")], [Topic(1, "A", questions: [("1", null)])]).CanImport);
        Assert.False(Plan([], []).CanImport);
    }

    [Fact]
    public void What_is_imported_has_the_author_the_language_and_only_the_topics_with_something_new()
    {
        var import = Plan([.. FiveLevels("New"), Row("Old", "1")], [Topic(1, "Old", questions: [("1", null)])]).ToImport(" Me ");

        Assert.Equal(("Me", "ru"), (import.AuthorName, import.Lang));
        var topic = Assert.Single(import.Topics);
        Assert.Equal((null, "New", TopicDifficulty.Round, 5), (topic.TopicId, topic.Name, topic.Difficulty, topic.Questions.Count));
    }

    private static CsvSetKey KeyOf(BankQuestionDto q) => new(q.Id, SvoyaIgra.Shared.Rules.QuestionKey.Fingerprint(q.Type, q.Difficulty, q.Text, q.Answer));

    [Fact]
    public void A_row_with_the_key_of_an_untouched_question_updates_it()
    {
        var bank = Topic(1, "A", questions: [("1", null), ("2", null), ("3", null), ("4", null), ("5", null)]);
        var q = bank.Questions;

        var plan = Plan([Row("A", "better") with { Key = KeyOf(q[0]) }, Row("A", "2", 2) with { Key = KeyOf(q[1]) }], [bank]);

        Assert.Equal((0, 1, 1), (plan.Topics[0].New, plan.Topics[0].Existing, plan.Topics[0].Updated));
        Assert.Contains("«1»", Assert.Single(plan.Problems).Message); // what will be written over
        Assert.True(plan.CanImport);
        var update = plan.ToImport("Me").Topics.Single().Questions.Single();
        Assert.Equal((q[0].Id, "better"), (update.UpdateId, update.Text));
    }

    private static readonly BankTopicDto Full = Topic(1, "A", questions: [("1", null), ("2", null), ("3", null), ("4", null), ("5", null)]);

    /// <summary>The key a question had when it was exported with another text.</summary>
    private static CsvSetKey ExportedAs(string text) => KeyOf(Full.Questions[0] with { Text = text });

    [Fact]
    public void A_key_of_another_database_is_read_as_a_plain_row()
    {
        var plan = Plan([.. FiveLevels("B").Select(r => r with { Key = new CsvSetKey(Full.Questions[0].Id, "00000000") })], [Full]);

        Assert.Equal((5, 0, 0), (plan.NewQuestions, plan.Updated, plan.Conflicts));
        Assert.Empty(plan.Problems);
    }

    [Fact]
    public void An_old_text_does_not_come_back_from_the_file()
    {
        var plan = Plan([Row("A", "typo") with { Key = ExportedAs("typo") }], [Full]); // corrected in the bank since

        Assert.Equal((0, 1, 0), (plan.NewQuestions, plan.Topics[0].Existing, plan.Conflicts));
        Assert.Empty(plan.Problems);
        Assert.False(plan.CanImport);
    }

    [Fact]
    public void The_same_file_again_finds_nothing_to_do()
    {
        var plan = Plan([Row("A", "1") with { Key = ExportedAs("typo") }], [Full]); // the first import wrote it

        Assert.Equal((0, 1, 0), (plan.NewQuestions, plan.Topics[0].Existing, plan.Conflicts));
    }

    [Fact]
    public void Changed_here_and_there_is_for_the_user_to_decide()
    {
        CsvSetRow[] rows = [Row("A", "third text") with { Key = ExportedAs("typo") }];

        var kept = Plan(rows, [Full]);
        Assert.Equal((0, 0, 1, false), (kept.NewQuestions, kept.Updated, kept.Conflicts, kept.CanImport));
        Assert.Equal((2, false), (Assert.Single(kept.Problems).Line, kept.Problems[0].IsError));

        var taken = ImportPlan.Build(new CsvSet(rows, []), [Full], "ru", Files(), new Dictionary<string, int?>(), takeConflicts: true);
        Assert.Equal((0, 1, 1, true), (taken.NewQuestions, taken.Updated, taken.Conflicts, taken.CanImport));
        Assert.Equal(Full.Questions[0].Id, taken.ToImport("").Topics.Single().Questions.Single().UpdateId);
    }

    [Fact]
    public void Media_come_with_a_key_too()
    {
        var files = Files((Id1, Answer, "a.jpg"));
        var bank = Topic(1, "A", questions: [("1", null), ("2", null), ("3", Id2), ("4", null), ("5", null)]);
        var q = bank.Questions;

        var plan = Plan([Row("A", "1", media: Id1) with { Key = KeyOf(q[0]) }, Row("A", "better", 2, media: Id1) with { Key = KeyOf(q[1]) },
            Row("A", "3", 3, media: Id1) with { Key = KeyOf(q[2]) }], [bank], files);

        Assert.Equal((1, 1, 1), (plan.Topics[0].MediaAdded, plan.Topics[0].Updated, plan.Topics[0].Existing));
        Assert.Equal([(null, Id1), (q[1].Id, Id1)], plan.ToImport("").Topics.SelectMany(t => t.Questions).Select(x => (x.UpdateId, x.MultimediaId)).OrderBy(x => x.UpdateId));
        Assert.Contains(plan.Problems, p => p.Line == 4 && p.Message.Contains("в карточке")); // it has others
    }

    [Fact]
    public void A_round_topic_and_a_final_one_of_one_name_go_their_own_ways()
    {
        var plan = Plan([.. FiveLevels("A"), Row("A", "last", 6)], [Full, Topic(2, "A", kind: TopicDifficulty.Final)]);

        Assert.Equal([1, 2], plan.Topics.Select(t => t.Target.TopicId));
        Assert.Equal([5, 1], plan.Topics.Select(t => t.New));
    }

    [Fact]
    public void Only_new_questions_need_an_author()
    {
        Assert.False(Plan([Row("A", "better") with { Key = KeyOf(Full.Questions[0]) }], [Full]).NeedsAuthor);
        Assert.True(Plan([Row("A", "new")], [Full]).NeedsAuthor);
    }

    [Fact]
    public void An_updated_question_stays_in_its_topic_and_makes_no_new_one()
    {
        var bank = Topic(1, "A", questions: [("1", null)]);

        var plan = Plan([Row("Renamed", "better") with { Key = KeyOf(bank.Questions[0]) }], [bank]);

        var topic = Assert.Single(plan.ToImport("Me").Topics);
        Assert.Equal((1, 1), (topic.TopicId, topic.Questions.Count));
        Assert.Contains(plan.Problems, p => p.Message.Contains("«A»"));
    }

    [Fact]
    public void Rounds_go_to_a_new_topic_and_those_of_the_bank_stay()
    {
        var rows = FiveLevels("New").Concat(FiveLevels("Old")).ToArray();
        rows[1] = rows[1] with { Rounds = TopicRounds.Third };
        rows[6] = rows[6] with { Rounds = TopicRounds.Third };

        var plan = Plan(rows, [Topic(1, "Old")]);

        Assert.Equal(TopicRounds.Third, plan.ToImport("Me").Topics.Single(t => t.TopicId == null).Rounds);
        Assert.Contains("Old", Assert.Single(plan.Problems).Message);
    }

    [Fact]
    public void The_same_question_in_another_topic_is_a_warning()
    {
        var plan = Plan([.. FiveLevels("New"), Row("New", "known")], [Topic(1, "Other", questions: [("Known ", null)]), Topic(2, "English", "en", questions: [("New 1", null)])]);

        Assert.Equal((7, false), (Assert.Single(plan.Problems).Line, plan.Problems[0].IsError));
        Assert.Contains("«Other»", plan.Problems[0].Message);
    }
}
