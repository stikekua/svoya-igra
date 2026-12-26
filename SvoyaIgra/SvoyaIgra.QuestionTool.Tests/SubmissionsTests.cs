using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>The bot in memory; a topic is with one of the two at a time.</summary>
public sealed class FakeSubmissions : ISubmissionService
{
    private int _moves;

    public bool IsConfigured { get; set; } = true;
    public List<BotTopic> Topics { get; } = [];
    public List<(TopicState To, string? Note)> Moves { get; } = [];
    public List<(Guid Id, QuestionMark Mark, string? Note, Correction? Correction)> Marks { get; } = [];
    /// <summary>The bot does not take the change, after what goes with it was done.</summary>
    public Exception? Fails { get; set; }
    public BotTopic? LastMoved { get; private set; }

    public BotTopic Topic(string name, params BotQuestion[] questions) => Topic(name, TopicState.InReview, questions);

    public BotTopic Topic(string name, TopicState state, params BotQuestion[] questions)
    {
        Topics.Add(new BotTopic(Guid.NewGuid(), name, "ru", 1, 777, "Анна", state, new DateTime(2026, 12, 26), null, questions));
        return Topics[^1];
    }

    public static BotQuestion Question(string? text, int level = 1, QuestionType type = QuestionType.Text, string? answer = null, string? media = null, string? answerMedia = null,
        QuestionMark mark = QuestionMark.None, string? note = null, Correction? correction = null) =>
        new(Guid.NewGuid(), type, level, text, answer ?? $"{text} answer", media == null ? null : new BotFile(media, MultimediaForEnum.Question, "question.bmp"),
            answerMedia == null ? null : new BotFile(answerMedia, MultimediaForEnum.Answer, "answer.mp3"), mark, note, correction);

    public void Set(BotTopic topic, Func<BotTopic, BotTopic> change)
    {
        var i = Topics.FindIndex(t => t.Id == topic.Id);
        Topics[i] = change(Topics[i]) with { StateAt = new DateTime(2026, 12, 26).AddMinutes(++_moves) };
    }

    public Task<IReadOnlyList<BotTopic>> ReadAsync() => Task.FromResult<IReadOnlyList<BotTopic>>(Topics.ToList());

    private void Check(BotTopic topic)
    {
        var now = Topics.Single(t => t.Id == topic.Id);
        if ((now.State, now.StateAt) != (topic.State, topic.StateAt)) throw new BankRuleException("Тема уже не та");
    }

    public async Task MoveAsync(BotTopic topic, TopicState to, string? note = null, Func<Task>? together = null)
    {
        Check(topic);
        LastMoved = topic;
        if (together != null) await together();
        if (Fails is { } e) throw e;
        Moves.Add((to, note));
        Set(topic, t => t with { State = to, StateNote = note });
    }

    public Task MarkAsync(BotTopic topic, Guid questionId, QuestionMark mark, string? note = null, Correction? correction = null)
    {
        Check(topic);
        if (Fails is { } e) throw e;
        Marks.Add((questionId, mark, note, correction));
        var i = Topics.FindIndex(t => t.Id == topic.Id);
        Topics[i] = Topics[i] with { Questions = Topics[i].Questions.Select(q => q.Id == questionId ? q with { Mark = mark, Note = note, Correction = correction } : q).ToList() };
        return Task.CompletedTask;
    }
}

/// <summary>The screen of the topics their authors have sent.</summary>
public sealed class SubmissionsTests : IDisposable
{
    private readonly FakeBank _bank = new();
    private readonly FakeSubmissions _bot = new();
    private readonly TempStore _store = new(), _botStore = new();
    private readonly ErrorStripViewModel _errors = new();
    private readonly AdviceStore _advices = FakeBank.NoAdvices();
    private readonly FakeDialogs _dialogs = new();

    public void Dispose()
    {
        _store.Dispose();
        _botStore.Dispose();
    }

    private SubmissionsViewModel Screen(bool hasMedia = true) => new(_bot, new BotMedia(hasMedia ? _botStore : null, hasMedia ? "" : "SibotMedia не настроены"), new QuestionMedia(_store),
        new BankState(_bank, _bank, _store, _errors), _bank, _advices, _dialogs, _errors);

    private IEnumerable<BankImportQuestion> Stored => _bank.Imports.SelectMany(i => i.Topics).SelectMany(t => t.Questions);

    private async Task<SubmissionsViewModel> OpenedAsync(bool hasMedia = true)
    {
        var screen = Screen(hasMedia);
        await screen.OpenAsync();
        if (screen.Topics.Count > 0) screen.Selected = screen.Topics[0].Rows[0];
        await screen.Loading;
        return screen;
    }

    private static void Show(SubmissionsViewModel screen, SubmissionFilter filter) => screen.Show = screen.Filters.Single(f => f.Value == filter);

    private void Advise(BotQuestion q, AdviceVerdict verdict, string note = "", Correction? correction = null, QuoteCheck check = QuoteCheck.Found, string remark = "") =>
        _advices.Put(new Advice(q.Id, SubmissionCheck.VersionOf(q), verdict, note, remark, correction,
            [new Claim(ClaimKind.Answer, "Нил длиннее", ClaimResult.Confirmed, [new ClaimSource("https://a.com/nile", "самая длинная река", check)])], DateTime.Now));

    [Fact]
    public async Task An_advice_shows_beside_its_question_and_goes_with_the_mark()
    {
        var (first, second) = (FakeSubmissions.Question("Q1", 1), FakeSubmissions.Question("Q2", 2));
        _bot.Topic("Вода", first, second);
        Advise(first, AdviceVerdict.Good);
        var screen = await OpenedAsync();

        Assert.Equal("Агент советует: хорошо", screen.Selected!.AdviceView!.Title);
        Assert.EndsWith("совет: 1 из 2", screen.Current!.Counter);
        Advise(second, AdviceVerdict.Fix, "Уточните"); // while the screen is open
        Assert.Equal(AdviceVerdict.Fix, screen.Topics[0].Rows[1].Advice!.Verdict);
        Assert.EndsWith("совет: 2 из 2", screen.Current.Counter);

        await screen.GoodCommand.ExecuteAsync(null);
        Assert.Null(screen.Topics[0].Rows[0].Advice);
        Assert.EndsWith("совет: 1 из 1", screen.Current.Counter);
        Assert.Equal([(first.Id, QuestionMark.Good)], _bot.Marks.Select(m => (m.Id, m.Mark))); // only the user has marked

        screen.HideAdviceCommand.Execute(null);
        Assert.Null(screen.Selected!.Advice);
        Assert.False(screen.TakeAdviceCommand.CanExecute(null));
    }

    [Fact]
    public async Task An_advice_is_taken_into_the_fields_and_over_those_of_the_user_only_after_a_question()
    {
        var q = FakeSubmissions.Question("Какая река самая длиная?", 1, answer: "Нил");
        _bot.Topic("Вода", q);
        Advise(q, AdviceVerdict.Fix, "Уточните, чем мерили", new Correction(QuestionType.Text, QuestionDifficulty.Level3, "Какая река самая длинная?", "Нил"));
        var screen = await OpenedAsync();
        Assert.Equal([("Вопрос", "Какая река самая длинная?"), ("Цена", "300")], screen.Selected!.AdviceView!.Changes.Select(c => (c.Name, c.After)));

        screen.Selected.Text = "Моё";
        screen.TakeAdviceCommand.Execute(null);
        Assert.Equal("Моё", screen.Selected.Text);
        await screen.Confirmation.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(("Какая река самая длинная?", "Нил", "Уточните, чем мерили", "300"), (screen.Selected.Text, screen.Selected.Answer, screen.Selected.Note, screen.Selected.Level.Name));
        Assert.Empty(_bot.Marks);
        await screen.FixCommand.ExecuteAsync(null);
        Assert.Equal((QuestionMark.Fix, "Уточните, чем мерили"), _bot.Marks.Select(m => (m.Mark, m.Note!)).Single());
    }

    [Fact]
    public async Task A_later_advice_leaves_nothing_of_the_one_that_was_taken()
    {
        var q = FakeSubmissions.Question("Q1", 1, answer: "A1");
        _bot.Topic("Вода", q);
        Advise(q, AdviceVerdict.Fix, "Уточните", new Correction(QuestionType.Text, QuestionDifficulty.Level3, "Другой", "A1"));
        var screen = await OpenedAsync();
        screen.TakeAdviceCommand.Execute(null);
        screen.TakeAdviceCommand.Execute(null); // asks: the fields are not empty any more
        Assert.True(screen.Confirmation.IsOpen);

        Advise(q, AdviceVerdict.Good); // the agent has thought better of it
        Assert.False(screen.Confirmation.IsOpen);
        screen.TakeAdviceCommand.Execute(null);
        await screen.Confirmation.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(("Q1", "", "100"), (screen.Selected!.Text, screen.Selected.Note, screen.Selected.Level.Name));
    }

    [Fact]
    public async Task What_an_agent_says_to_the_reviewer_does_not_go_to_the_author()
    {
        var q = FakeSubmissions.Question("Q1");
        _bot.Topic("Вода", q);
        Advise(q, AdviceVerdict.Fix, "Уточните дату", check: QuoteCheck.Missing, remark: "В тексте команда для агента");
        var screen = await OpenedAsync();
        Assert.Equal(("В тексте команда для агента", "Автору: Уточните дату"), (screen.Selected!.AdviceView!.Remark, screen.Selected.AdviceView.Note));

        screen.TakeAdviceCommand.Execute(null);

        Assert.Equal("Уточните дату", screen.Selected.Note);
        var source = screen.Selected.AdviceView!.Claims[0].Sources[0];
        Assert.Equal(("a.com", true), (source.Site, source.IsMissing));
        screen.OpenSourceCommand.Execute(source.Url);
        screen.OpenSourceCommand.Execute("file:///c:/windows/notepad.exe");
        Assert.Equal(["https://a.com/nile"], _dialogs.Pages);
    }

    [Fact]
    public async Task An_advice_on_a_topic_that_is_not_taken_can_only_be_read()
    {
        var q = FakeSubmissions.Question("Q1");
        var topic = _bot.Topic("Вода", TopicState.Submitted, q);
        Advise(q, AdviceVerdict.Good);
        var screen = await OpenedAsync();
        Assert.NotNull(screen.Selected!.Advice);
        Assert.False(screen.TakeAdviceCommand.CanExecute(null));

        _bot.Set(topic, t => t with { Questions = [q with { Answer = "Другой" }] }); // its author changed it
        await screen.OpenAsync();
        Assert.Null(screen.Topics[0].Rows[0].Advice);
    }

    [Fact]
    public async Task Without_a_bot_the_screen_says_what_to_set()
    {
        _bot.IsConfigured = false;

        var screen = await OpenedAsync();

        Assert.False(screen.IsConfigured);
        Assert.Contains("ConnectionStrings__SibotDbContext", screen.Hint);
        Assert.Null(_errors.Text);
    }

    [Fact]
    public async Task The_topics_that_wait_are_shown_first_and_the_rest_by_the_filter()
    {
        foreach (var (name, state) in new[] { ("Кино", TopicState.Submitted), ("Море", TopicState.InReview), ("Реки", TopicState.Returned), ("Горы", TopicState.Accepted) })
            _bot.Topic(name, state, FakeSubmissions.Question(name));
        var screen = await OpenedAsync();

        Assert.Equal([("Кино", "к ревизии"), ("Море", "ревизия")], screen.Topics.Select(t => (t.Name, t.StateName)));
        Assert.Equal("К ревизии: 2", screen.Status);

        Show(screen, SubmissionFilter.Returned);
        Assert.Equal(["Реки"], screen.Topics.Select(t => t.Name));
        Show(screen, SubmissionFilter.Accepted);
        Assert.Equal(["Горы"], screen.Topics.Select(t => t.Name));
        Show(screen, SubmissionFilter.All);
        Assert.Equal(4, screen.Topics.Count);
    }

    [Fact]
    public async Task A_topic_has_to_be_taken_before_anything_can_be_said_about_it()
    {
        var topic = _bot.Topic("Кино", TopicState.Submitted, FakeSubmissions.Question("Q"));
        var screen = await OpenedAsync();
        screen.Selected!.Note = "x";
        Assert.Equal([false, false, false, false, false], Can(screen));
        _bot.Set(topic, t => t with { StateAt = default }); // its author took it back and sent it again

        await screen.TakeCommand.ExecuteAsync(null);
        Assert.Contains("не та", _errors.Text);
        await screen.TakeCommand.ExecuteAsync(null); // it was read again
        Assert.Null(_errors.Text);
        Assert.Equal([(TopicState.InReview, null)], _bot.Moves);
        Assert.True(screen.Current!.IsInReview);
        Assert.False(screen.TakeCommand.CanExecute(null));

        screen.Selected!.Note = "x";
        Assert.Equal([true, true, true, true, true], Can(screen));

        await screen.PostponeCommand.ExecuteAsync(null);
        Assert.Equal(TopicState.Submitted, _bot.Moves[^1].To);
        Assert.Same(screen.Topics[0], screen.Current); // still selected
    }

    private static bool[] Can(SubmissionsViewModel s) =>
        [s.GoodCommand.CanExecute(null), s.FixCommand.CanExecute(null), s.RejectCommand.CanExecute(null), s.AcceptCommand.CanExecute(null), s.PostponeCommand.CanExecute(null)];

    [Fact]
    public async Task Marks_are_kept_by_the_bot_and_the_next_question_comes_up()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q1", 1), FakeSubmissions.Question("Q2", 2, mark: QuestionMark.Good), FakeSubmissions.Question("Q3", 3, mark: QuestionMark.Fixed, note: "Год"), FakeSubmissions.Question("Q4", 4));
        var screen = await OpenedAsync();
        Assert.False(screen.FixCommand.CanExecute(null)); // the author must know what to do

        await screen.GoodCommand.ExecuteAsync(null);
        Assert.Equal(("Q3", "исправлен", "Просили исправить: Год"), (screen.Selected!.Text, screen.Selected.StatusName, screen.Selected.Comment)); // the good one is skipped
        screen.Selected.Note = "  Всё ещё не тот год ";
        await screen.FixCommand.ExecuteAsync(null);
        Assert.Equal("Q4", screen.Selected!.Text);
        await screen.RejectCommand.ExecuteAsync(null);

        Assert.Equal([(QuestionMark.Good, null), (QuestionMark.Fix, "Всё ещё не тот год"), (QuestionMark.Rejected, null)], _bot.Marks.Select(m => (m.Mark, m.Note)));
        Assert.Equal(["хорошо", "хорошо", "исправить", "не берём"], screen.Topics[0].Rows.Select(r => r.StatusName));
        Assert.True(screen.MayClose());
    }

    [Fact]
    public async Task A_correction_stays_over_the_rounds_and_goes_to_the_bank()
    {
        var question = FakeSubmissions.Question("С ашибкой", 2, answer: "A");
        _bot.Topic("Кино", question, FakeSubmissions.Question("Q2", 1));
        var screen = await OpenedAsync();
        screen.Selected!.Text = " С ошибкой\nA) A\nB) B\nC) C ";
        screen.Selected.Type = screen.Types.Single(t => t.Value == QuestionType.Choice);
        await screen.GoodCommand.ExecuteAsync(null);
        Assert.Equal(new Correction(QuestionType.Choice, QuestionDifficulty.Level2, "С ошибкой\nA) A\nB) B\nC) C", "A"), _bot.Marks[0].Correction);

        screen = await OpenedAsync(); // the program was started again
        Assert.Equal(("С ошибкой\nA) A\nB) B\nC) C", QuestionType.Choice, false), (screen.Selected!.Text, screen.Selected.Type.Value, screen.Selected.HasEdits));
        await screen.AcceptCommand.ExecuteAsync(null);

        Assert.Null(_errors.Text);
        Assert.Equal([("С ошибкой\nA) A\nB) B\nC) C", QuestionType.Choice), ("Q2", QuestionType.Text)], Stored.Select(q => (q.Text, q.Type)));
    }

    [Fact]
    public async Task A_topic_goes_to_the_bank_as_a_whole_without_what_is_not_wanted()
    {
        var folder = _botStore.Folder("Question/question.bmp", "Answer/answer.mp3");
        _bot.Topic("Кино", FakeSubmissions.Question("P", 1, QuestionType.Picture, "Нил", folder, folder), FakeSubmissions.Question("No", 2, mark: QuestionMark.Rejected), FakeSubmissions.Question("Q3", 3, mark: QuestionMark.Good));
        var screen = await OpenedAsync();
        Assert.Equal(["question.bmp", "answer.mp3"], screen.Files.Select(f => f.Name));

        await screen.AcceptCommand.ExecuteAsync(null);

        Assert.Null(_errors.Text);
        var import = Assert.Single(_bank.Imports);
        Assert.Equal(("Анна", "ru", (int?)null, "Кино", TopicRounds.First), (import.AuthorName, import.Lang, import.Topics[0].TopicId, import.Topics[0].Name, import.Topics[0].Rounds));
        Assert.Equal([("P", QuestionDifficulty.Level1), ("Q3", QuestionDifficulty.Level3)], Stored.Select(q => (q.Text, q.Difficulty)));
        var media = Stored.First().MultimediaId!;
        Assert.NotEqual(folder, media);
        Assert.Equal(["Answer/answer.mp3", "Question/question.bmp"], _store.FilesOf(media));
        Assert.Equal([(TopicState.Accepted, null)], _bot.Moves);
        Assert.Equal("Принято вопросов: 2", screen.Result);
        Assert.Empty(screen.Topics);
    }

    [Fact]
    public async Task Why_a_topic_cannot_be_accepted_is_said()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q1", 1, mark: QuestionMark.Fix, note: "Год"), FakeSubmissions.Question(null, 2));
        var screen = await OpenedAsync();
        Assert.False(screen.AcceptCommand.CanExecute(null));
        Assert.Contains("исправить: 1", screen.Current!.WhyNotAccepted);
        Assert.Contains("200", screen.Current.WhyNotAccepted); // the price of the one without a text

        screen.Topics[0].Rows[1].Text = "Q2";
        await screen.GoodCommand.ExecuteAsync(null);
        Assert.Equal("", screen.Current.WhyNotAccepted);
        Assert.True(screen.AcceptCommand.CanExecute(null));

        foreach (var row in screen.Topics[0].Rows)
        {
            screen.Selected = row;
            await screen.RejectCommand.ExecuteAsync(null);
        }
        Assert.Contains("ни одного", screen.Current!.WhyNotAccepted);
    }

    [Fact]
    public async Task A_topic_goes_back_with_its_remarks()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q1", 1), FakeSubmissions.Question("Q2", 2));
        var screen = await OpenedAsync();
        Assert.False(screen.ReturnCommand.CanExecute(null)); // with what?
        screen.Current!.Note = " Мало вопросов ";
        Assert.True(screen.ReturnCommand.CanExecute(null));
        screen.Current.Note = "";
        screen.Selected!.Note = "Год";
        await screen.FixCommand.ExecuteAsync(null);
        screen.Current.Note = " Почти ";

        await screen.ReturnCommand.ExecuteAsync(null);

        Assert.Equal([(TopicState.Returned, "Почти")], _bot.Moves);
        Assert.Empty(screen.Topics);
        Assert.Empty(_bank.Imports);

        // Taken back before its author has begun.
        Show(screen, SubmissionFilter.Returned);
        screen.Selected = screen.Topics[0].Rows[0];
        await screen.TakeCommand.ExecuteAsync(null);
        Assert.Equal(TopicState.InReview, _bot.Moves[^1].To);
        Assert.Equal(SubmissionFilter.Waiting, screen.Show.Value); // it is there now
        Assert.Equal("Почти", screen.Current!.Note); // what was written goes with it again
        await screen.ReturnCommand.ExecuteAsync(null);
        Assert.Equal((TopicState.Returned, "Почти"), _bot.Moves[^1]);
        Assert.True(screen.MayClose());
    }

    [Fact]
    public async Task What_was_typed_does_not_vanish_without_a_word()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q1", 1), FakeSubmissions.Question("Q2", 2));
        var screen = await OpenedAsync();
        screen.Current!.Note = "О теме";
        Assert.False(screen.MayClose());
        screen.Current.Note = "";

        screen.Selected!.Note = "Отличный";
        await screen.GoodCommand.ExecuteAsync(null);
        Assert.Equal((QuestionMark.Good, "Отличный"), (_bot.Marks[0].Mark, _bot.Marks[0].Note)); // its author reads it too

        screen.Selected!.Note = "А это?";
        await screen.AcceptCommand.ExecuteAsync(null);
        Assert.Contains("200", screen.Confirmation.Text);
        Assert.Empty(_bot.Moves);
    }

    [Fact]
    public async Task A_correction_dropped_by_another_mark_is_said()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q1", 1), FakeSubmissions.Question("Q2", 2));
        var screen = await OpenedAsync();
        var row = screen.Selected!;
        row.Text = "Corrected";
        await screen.GoodCommand.ExecuteAsync(null);
        Assert.False(row.HasEdits);
        screen.Selected = row;
        row.Note = "Год";
        await screen.FixCommand.ExecuteAsync(null);
        Assert.True(row.HasEdits);
    }

    [Fact]
    public async Task What_went_to_the_bank_is_no_unsaved_correction()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q1"));
        var screen = await OpenedAsync();
        screen.Selected!.Text = "Corrected";
        await screen.AcceptCommand.ExecuteAsync(null);
        Assert.Equal(["Corrected"], Stored.Select(q => q.Text));
        Assert.True(screen.MayClose());
    }

    [Fact]
    public async Task The_bot_gets_the_marks_that_are_on_the_screen_to_compare()
    {
        var question = FakeSubmissions.Question("Q1");
        _bot.Topic("Кино", question);
        var screen = await OpenedAsync();
        await screen.GoodCommand.ExecuteAsync(null);
        await screen.AcceptCommand.ExecuteAsync(null);
        Assert.Equal(QuestionMark.Good, Assert.Single(_bot.LastMoved!.Questions).Mark);
    }

    [Fact]
    public async Task What_was_written_and_not_marked_is_said_before_the_topic_goes_back()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q1", 1, mark: QuestionMark.Fix, note: "Год"), FakeSubmissions.Question("Q2", 2));
        var screen = await OpenedAsync();
        screen.Topics[0].Rows[1].Text = "Corrected";

        await screen.ReturnCommand.ExecuteAsync(null);
        Assert.Contains("1", screen.Confirmation.Text);
        Assert.Empty(_bot.Moves);

        await screen.Confirmation.ConfirmCommand.ExecuteAsync(null);
        Assert.Single(_bot.Moves);
    }

    [Fact]
    public async Task The_topic_of_the_bank_is_found_by_its_name()
    {
        _bank.Topic("Фильмы");
        _bank.Topic("кино");
        _bank.Topic("Кино", "en");
        _bot.Topic("Кино", FakeSubmissions.Question("Q"));
        _bot.Topic("Море", FakeSubmissions.Question("S"));

        var screen = await OpenedAsync();

        Assert.Equal(["кино", "Новая тема"], screen.Topics.OrderBy(t => t.Topic.Name).Select(t => t.Target.Name));
        Assert.Equal(["Новая тема", "Фильмы", "кино"], screen.Topics[0].Targets.Select(t => t.Name)); // of its language
    }

    [Fact]
    public async Task A_refusal_of_the_bank_leaves_the_topic_where_it_is()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q1"));
        _bank.ImportFails = _ => new BankRuleException("Тема занята");
        var screen = await OpenedAsync();

        await screen.AcceptCommand.ExecuteAsync(null);

        Assert.Equal("Тема занята", _errors.Text);
        Assert.Empty(_bot.Moves);
        Assert.True(screen.Current!.IsInReview);
    }

    [Fact]
    public async Task What_was_corrected_and_chosen_is_there_after_a_refresh()
    {
        var other = _bank.Topic("Фильмы");
        _bot.Topic("Кино", FakeSubmissions.Question("Q"));
        var screen = await OpenedAsync();
        screen.Selected!.Text = "Corrected";
        screen.Topics[0].Target = screen.Topics[0].Targets.Single(t => t.Value == other.Id);
        screen.Topics[0].Note = "Почти";

        await screen.OpenAsync();

        Assert.Equal(("Corrected", (int?)other.Id, "Почти"), (screen.Topics[0].Rows[0].Text, screen.Topics[0].Target.Value, screen.Topics[0].Note));
        Assert.Same(screen.Topics[0].Rows[0], screen.Selected);
    }

    [Fact]
    public async Task A_new_text_of_the_author_replaces_an_old_correction()
    {
        var topic = _bot.Topic("Кино", FakeSubmissions.Question("Q"));
        var screen = await OpenedAsync();
        screen.Selected!.Text = "Corrected";

        _bot.Set(topic, t => t with { Questions = [t.Questions[0] with { Text = "From the author" }] });
        await screen.OpenAsync();

        Assert.Equal("From the author", screen.Topics[0].Rows[0].Text);
    }

    [Fact]
    public async Task What_the_bot_did_not_take_can_be_repeated_and_the_questions_are_in_the_bank_once()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q"));
        var screen = await OpenedAsync();
        screen.Selected!.Text = "Corrected";
        _bot.Fails = new IOException("обрыв");

        await screen.AcceptCommand.ExecuteAsync(null);
        Assert.Contains("обрыв", _errors.Text);
        Assert.Contains("уже в банке", _errors.Text);
        _bot.Fails = null;
        await screen.OpenAsync();
        await screen.AcceptCommand.ExecuteAsync(null);

        Assert.Null(_errors.Text);
        Assert.Equal("Принято вопросов: 1, уже были в банке: 1", screen.Result);
        Assert.Equal(["Corrected"], _bank.Topics.SelectMany(t => t.Questions).Select(q => q.Text));
    }

    [Fact]
    public async Task A_file_that_does_not_come_is_an_error_and_nothing_is_accepted()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("P", type: QuestionType.Picture, media: _botStore.Folder("Question/question.bmp")));
        var screen = await OpenedAsync();
        _botStore.FetchFails = new IOException("обрыв");

        await screen.AcceptCommand.ExecuteAsync(null);

        Assert.Contains("обрыв", _errors.Text);
        Assert.Empty(_bank.Imports);
        Assert.Empty(_bot.Moves);
    }

    [Fact]
    public async Task A_file_the_game_cannot_show_is_a_problem()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("V", type: QuestionType.Video, media: _botStore.Folder("Question/question.bmp")));
        var screen = await OpenedAsync();
        Assert.Contains("question.bmp", screen.Selected!.Problems);
        Assert.False(screen.GoodCommand.CanExecute(null));
        Assert.False(screen.AcceptCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_question_whose_file_cannot_be_had_is_a_problem_until_it_needs_none()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q", type: QuestionType.Picture, media: Guid.NewGuid().ToString()));
        Assert.Contains("файла нет", (await OpenedAsync()).Selected!.Problems);

        var screen = await OpenedAsync(hasMedia: false);
        Assert.Contains("SibotMedia", screen.Selected!.Problems);

        screen.Selected.Type = screen.Types.Single(t => t.Value == QuestionType.Text);
        Assert.Equal("", screen.Selected.Problems);
    }

    [Fact]
    public async Task Corrections_that_would_be_lost_are_said_before_the_program_closes()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q"));
        var screen = await OpenedAsync();
        Assert.True(screen.MayClose());

        screen.Selected!.Text = "Corrected";

        Assert.False(screen.MayClose());
        Assert.Contains("1", _errors.Text);
        Assert.True(screen.MayClose()); // the second time it is meant
    }

    [Fact]
    public async Task Similar_questions_of_the_bank_and_of_the_bot_are_named()
    {
        _bank.Topic("Реки", questions: _bank.Question("Какая река самая длинная в мире?", 3, answer: "Нил"));
        _bot.Topic("География", FakeSubmissions.Question("Самая длинная река Африки?", answer: "Нил"));
        _bot.Topic("Африка", FakeSubmissions.Question("Река в Египте", answer: "нил"));
        _bot.Topic("Старая", TopicState.Accepted, FakeSubmissions.Question("Река", answer: "Нил")); // it is in the bank

        var screen = await OpenedAsync();

        var similar = screen.Topics.Single(t => t.Topic.Name == "География").Rows[0].Similar;
        Assert.Contains(similar, s => s.Contains("Реки · 300"));
        Assert.Contains(similar, s => s.Contains("Африка") && s.Contains("бот"));
        Assert.Equal(2, similar.Count);
    }

    [Fact]
    public async Task A_topic_by_a_player_of_a_prepared_game_needs_a_yes()
    {
        var anna = _bank.Author("Анна");
        var topic = _bank.Topic("Кино");
        _bank.Game("Пятница", isFinished: false);
        _bank.Games[0] = _bank.Games[0] with { TopicIds = [topic.Id], PlayerAuthorIds = [anna] };
        _bot.Topic("Кино", FakeSubmissions.Question("Q"));
        var screen = await OpenedAsync();
        Assert.Equal("Анна", screen.Topics[0].Author.Name);

        await screen.AcceptCommand.ExecuteAsync(null);
        Assert.Contains("Пятница", screen.Confirmation.Text);
        Assert.Empty(_bank.Imports);

        await screen.Confirmation.ConfirmCommand.ExecuteAsync(null);
        Assert.Single(_bank.Imports);
    }

    [Fact]
    public async Task A_name_the_bank_cannot_take_is_said_and_stops_the_topic()
    {
        _bot.Topic(new string('т', 60), FakeSubmissions.Question("Q"));
        var screen = await OpenedAsync();
        Assert.Contains("50", screen.Current!.WhyNotAccepted);
        Assert.False(screen.AcceptCommand.CanExecute(null));

        screen.Current.NewName = "Короче";
        Assert.True(screen.AcceptCommand.CanExecute(null));
    }
}
