using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>The bot in memory, with the decisions it keeps.</summary>
public sealed class FakeSubmissions : ISubmissionService
{
    public bool IsConfigured { get; set; } = true;
    public List<BotTopic> Topics { get; } = [];
    public List<(Guid Id, SubmissionStatus Status, string? Note)> Decisions { get; } = [];
    /// <summary>The bot takes no decision, after what goes with it was done.</summary>
    public Exception? Fails { get; set; }

    public BotTopic Topic(string name, params BotQuestion[] questions)
    {
        Topics.Add(new BotTopic(Guid.NewGuid(), name, "ru", 1, 777, "Анна", questions));
        return Topics[^1];
    }

    public static BotQuestion Question(string? text, int level = 1, QuestionType type = QuestionType.Text, string? answer = null, string? media = null, string? answerMedia = null,
        SubmissionStatus status = SubmissionStatus.New, string? note = null) =>
        new(Guid.NewGuid(), type, level, text, answer ?? $"{text} answer", media == null ? null : new BotFile(media, MultimediaForEnum.Question, "question.bmp", null),
            answerMedia == null ? null : new BotFile(answerMedia, MultimediaForEnum.Answer, "answer.mp3", null), status, note, status == SubmissionStatus.New ? null : DateTime.UtcNow);

    public void Set(Guid id, Func<BotQuestion, BotQuestion> change)
    {
        for (var i = 0; i < Topics.Count; i++) Topics[i] = Topics[i] with { Questions = Topics[i].Questions.Select(q => q.Id == id ? change(q) : q).ToList() };
    }

    public Task<IReadOnlyList<BotTopic>> ReadAsync() => Task.FromResult<IReadOnlyList<BotTopic>>(Topics.ToList());

    public async Task DecideAsync(BotTopic topic, BotQuestion question, SubmissionStatus status, string? note = null, Func<Task>? together = null)
    {
        if (Topics.SelectMany(t => t.Questions).Single(q => q.Id == question.Id) != question) throw new BankRuleException("Автор изменил вопрос");
        if (together != null) await together();
        if (Fails is { } e) throw e;
        Decisions.Add((question.Id, status, note));
        Set(question.Id, q => q with { Status = status, Note = note, ReviewedAt = DateTime.UtcNow });
    }
}

/// <summary>The screen of what the bot has and the bank does not.</summary>
public sealed class SubmissionsTests : IDisposable
{
    private readonly FakeBank _bank = new();
    private readonly FakeSubmissions _bot = new();
    private readonly TempStore _store = new(), _botStore = new();
    private readonly ErrorStripViewModel _errors = new();

    public void Dispose()
    {
        _store.Dispose();
        _botStore.Dispose();
    }

    private SubmissionsViewModel Screen(bool hasMedia = true) => new(_bot, new BotMedia(hasMedia ? _botStore : null, hasMedia ? "" : "SibotMedia не настроены"), new QuestionMedia(_store),
        new BankState(_bank, _bank, _store, _errors), _bank, _errors);

    private IEnumerable<BankImportQuestion> Stored => _bank.Imports.SelectMany(i => i.Topics).SelectMany(t => t.Questions);

    private async Task<SubmissionsViewModel> OpenedAsync(bool hasMedia = true)
    {
        var screen = Screen(hasMedia);
        await screen.OpenAsync();
        if (screen.Topics.Count > 0 && screen.Topics[0].Shown.Count > 0) screen.Selected = screen.Topics[0].Shown[0];
        await screen.Loading;
        return screen;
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
    public async Task What_waits_is_shown_first_and_the_rest_by_the_filter()
    {
        var (waits, rejected) = (FakeSubmissions.Question("waits"), FakeSubmissions.Question("rejected", status: SubmissionStatus.Rejected, note: "Плохо"));
        _bot.Topic("Кино", waits, rejected, FakeSubmissions.Question("fixed", status: SubmissionStatus.Fixed, note: "Опечатка"), FakeSubmissions.Question("returned", status: SubmissionStatus.Returned, note: "Опечатка"));
        var screen = await OpenedAsync();

        Assert.Equal([("waits", "новый", ""), ("fixed", "исправлен", "Просили исправить: Опечатка")], Assert.Single(screen.Topics).Shown.Select(r => (r.Text, r.StatusName, r.Comment)));
        Assert.Equal("Ждут проверки: 2", screen.Status);

        screen.Show = screen.Filters.Single(f => f.Value == SubmissionFilter.Rejected);
        Assert.Equal(["rejected"], Assert.Single(screen.Topics).Shown.Select(r => r.Text));

        screen.Show = screen.Filters.Single(f => f.Value == SubmissionFilter.Returned);
        Assert.Equal(["returned"], Assert.Single(screen.Topics).Shown.Select(r => r.Text));
        Assert.False(screen.ApproveCommand.CanExecute(null)); // it is with its author

        screen.Show = screen.Filters.Single(f => f.Value == SubmissionFilter.Approved);
        Assert.Empty(screen.Topics);
    }

    [Fact]
    public async Task An_approved_question_goes_to_the_bank_as_it_was_corrected_with_its_files()
    {
        var folder = _botStore.Folder("Question/question.bmp", "Answer/answer.mp3");
        _bot.Topic("Кино", FakeSubmissions.Question(null, 2, QuestionType.Picture, "Нил", folder, folder));
        var screen = await OpenedAsync();
        var row = screen.Selected!;
        Assert.Equal(["question.bmp", "answer.mp3"], screen.Files.Select(f => f.Name));
        Assert.Contains("нет вопроса", row.Problems);
        Assert.False(screen.ApproveCommand.CanExecute(null));

        row.Text = "Что это?";
        Assert.True(screen.ApproveCommand.CanExecute(null));
        await screen.ApproveCommand.ExecuteAsync(null);

        Assert.Null(_errors.Text);
        var import = Assert.Single(_bank.Imports);
        Assert.Equal(("Анна", "ru", (int?)null, "Кино", TopicRounds.First), (import.AuthorName, import.Lang, import.Topics[0].TopicId, import.Topics[0].Name, import.Topics[0].Rounds));
        var stored = Assert.Single(Stored);
        Assert.Equal((QuestionType.Picture, QuestionDifficulty.Level2, "Что это?", "Нил"), (stored.Type, stored.Difficulty, stored.Text, stored.Answer));
        Assert.NotEqual(folder, stored.MultimediaId);
        Assert.Equal(["Answer/answer.mp3", "Question/question.bmp"], _store.FilesOf(stored.MultimediaId!));
        Assert.Equal([SubmissionStatus.Approved], _bot.Decisions.Select(d => d.Status));
        Assert.Empty(screen.Topics); // nothing waits any more
    }

    [Fact]
    public async Task The_topic_of_the_bank_is_found_by_its_name_or_by_what_was_approved_before()
    {
        _bank.Topic("Фильмы", questions: _bank.Question("Old", answer: "A"));
        _bank.Topic("кино");
        _bank.Topic("Кино", "en");
        _bot.Topic("Кино", FakeSubmissions.Question("Q"));
        _bot.Topic("Музыка", FakeSubmissions.Question("M"), FakeSubmissions.Question("old", answer: "a", status: SubmissionStatus.Approved)); // sent there
        _bot.Topic("Море", FakeSubmissions.Question("S"));

        var screen = await OpenedAsync();

        Assert.Equal(["кино", "Новая тема", "Фильмы"], screen.Topics.OrderBy(t => t.Topic.Name).Select(t => t.Target.Name));
        Assert.Equal(["Новая тема", "Фильмы", "кино"], screen.Topics[0].Targets.Select(t => t.Name)); // of its language
    }

    [Fact]
    public async Task A_whole_topic_is_approved_except_what_has_a_problem()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q1", 1), FakeSubmissions.Question(null, 2), FakeSubmissions.Question("P", 3, QuestionType.Picture), FakeSubmissions.Question("Q4", 4));
        var screen = await OpenedAsync();
        Assert.Equal("Одобрить тему: 2", screen.ApproveTopicLabel);

        await screen.ApproveTopicCommand.ExecuteAsync(null);

        Assert.Equal(["Q1", "Q4"], Stored.Select(q => q.Text));
        Assert.Equal("Одобрено: 2, ждут ещё: 2", screen.Result);
        Assert.Equal(2, Assert.Single(screen.Topics).Shown.Count);
    }

    [Fact]
    public async Task A_failure_half_way_keeps_what_was_done_and_says_why()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q1", 1), FakeSubmissions.Question("Q2", 2));
        _bank.ImportFails = i => i.Topics[0].Questions[0].Text == "Q2" ? new BankRuleException("Тема занята") : null;
        var screen = await OpenedAsync();

        await screen.ApproveTopicCommand.ExecuteAsync(null);

        Assert.Contains("Тема занята", _errors.Text);
        Assert.Contains("Q2 answer", _errors.Text); // which one
        Assert.Equal(["Q2"], Assert.Single(screen.Topics).Shown.Select(r => r.Text));
    }

    [Fact]
    public async Task What_was_corrected_and_chosen_is_there_after_a_refresh()
    {
        var other = _bank.Topic("Фильмы");
        _bot.Topic("Кино", FakeSubmissions.Question("Q"));
        var screen = await OpenedAsync();
        screen.Selected!.Text = "Corrected";
        screen.Topics[0].Target = screen.Topics[0].Targets.Single(t => t.Value == other.Id);

        await screen.OpenAsync();

        Assert.Equal(("Corrected", (int?)other.Id), (screen.Topics[0].Shown[0].Text, screen.Topics[0].Target.Value));
        Assert.Same(screen.Topics[0].Shown[0], screen.Selected);
    }

    [Fact]
    public async Task A_new_text_from_the_bot_replaces_an_old_correction()
    {
        var question = FakeSubmissions.Question("Q");
        _bot.Topic("Кино", question);
        var screen = await OpenedAsync();
        screen.Selected!.Text = "Corrected";

        _bot.Set(question.Id, q => q with { Text = "From the author" });
        await screen.OpenAsync();

        Assert.Equal("From the author", screen.Topics[0].Shown[0].Text);
    }

    [Fact]
    public async Task What_the_author_changed_meanwhile_is_not_approved_but_shown()
    {
        var question = FakeSubmissions.Question("Q");
        _bot.Topic("Кино", question);
        var screen = await OpenedAsync();
        _bot.Set(question.Id, q => q with { Text = "Better" });

        await screen.ApproveCommand.ExecuteAsync(null);

        Assert.Contains("Автор изменил", _errors.Text);
        Assert.Empty(_bank.Imports);
        Assert.Equal("Better", screen.Topics[0].Shown[0].Text);
    }

    [Fact]
    public async Task A_decision_the_bot_did_not_take_can_be_repeated_and_the_question_is_in_the_bank_once()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q"));
        var screen = await OpenedAsync();
        screen.Selected!.Text = "Corrected";
        _bot.Fails = new IOException("обрыв");

        await screen.ApproveCommand.ExecuteAsync(null);
        Assert.Contains("обрыв", _errors.Text);
        _bot.Fails = null;
        await screen.OpenAsync();
        await screen.ApproveCommand.ExecuteAsync(null);

        Assert.Null(_errors.Text);
        Assert.Equal("Одобрено: 1, уже были в банке: 1", screen.Result);
        Assert.Equal(["Corrected"], _bank.Topics.SelectMany(t => t.Questions).Select(q => q.Text));
        Assert.Empty(screen.Topics);
    }

    [Fact]
    public async Task A_file_that_does_not_come_is_an_error_and_nothing_is_approved()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q", type: QuestionType.Picture, media: _botStore.Folder("Question/question.bmp")));
        var screen = await OpenedAsync();
        _botStore.FetchFails = new IOException("обрыв");

        await screen.ApproveCommand.ExecuteAsync(null);

        Assert.Contains("обрыв", _errors.Text);
        Assert.Empty(_bank.Imports);
        Assert.Empty(_bot.Decisions);
        Assert.Single(screen.Topics);
    }

    [Fact]
    public async Task A_file_of_another_kind_is_a_problem_and_does_not_stop_the_others()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("V", 1, QuestionType.Video, media: _botStore.Folder("Question/question.bmp")), FakeSubmissions.Question("Q", 2));
        var screen = await OpenedAsync();
        Assert.Contains("question.bmp", screen.Selected!.Problems);

        await screen.ApproveTopicCommand.ExecuteAsync(null);

        Assert.Equal(["Q"], Stored.Select(q => q.Text));
        Assert.Null(_errors.Text);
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
    public async Task A_question_whose_file_cannot_be_had_is_not_approved_with_its_topic()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q", type: QuestionType.Picture, media: Guid.NewGuid().ToString()));

        var screen = await OpenedAsync();
        Assert.Contains("файла нет", screen.Selected!.Problems);
        Assert.False(screen.ApproveCommand.CanExecute(null));

        screen = await OpenedAsync(hasMedia: false);
        Assert.Contains("SibotMedia", screen.Selected!.Problems);
        Assert.False(screen.ApproveCommand.CanExecute(null));

        screen.Selected.Type = screen.Types.Single(t => t.Value == QuestionType.Text); // without its picture it is a text question
        Assert.Equal("", screen.Selected.Problems);
    }

    [Fact]
    public async Task Similar_questions_of_the_bank_and_of_the_bot_are_named()
    {
        _bank.Topic("Реки", questions: _bank.Question("Какая река самая длинная в мире?", 3, answer: "Нил"));
        _bot.Topic("География", FakeSubmissions.Question("Самая длинная река Африки?", answer: "Нил"));
        _bot.Topic("Африка", FakeSubmissions.Question("Река в Египте", answer: "нил"));

        var screen = await OpenedAsync();

        var similar = screen.Topics.Single(t => t.Topic.Name == "География").Shown[0].Similar;
        Assert.Contains(similar, s => s.Contains("Реки · 300"));
        Assert.Contains(similar, s => s.Contains("Африка") && s.Contains("бот"));
        Assert.Equal(2, similar.Count);
    }

    [Fact]
    public async Task A_question_goes_back_to_its_author_with_what_to_fix()
    {
        var question = FakeSubmissions.Question("Q");
        _bot.Topic("Кино", question);
        var screen = await OpenedAsync();
        Assert.False(screen.ReturnCommand.CanExecute(null)); // the author must know what to do
        screen.Selected!.Note = "  Уточни год  ";

        await screen.ReturnCommand.ExecuteAsync(null);

        Assert.Equal([(question.Id, SubmissionStatus.Returned, "Уточни год")], _bot.Decisions);
        Assert.Empty(screen.Topics);
        Assert.Empty(_bank.Imports);
        Assert.True(screen.MayClose()); // the note was sent, nothing is lost
    }

    [Fact]
    public async Task Rejecting_needs_no_reason_and_can_be_taken_back()
    {
        var question = FakeSubmissions.Question("Q");
        _bot.Topic("Кино", question);
        var screen = await OpenedAsync();

        await screen.RejectCommand.ExecuteAsync(null);
        Assert.Empty(screen.Topics);

        screen.Show = screen.Filters.Single(f => f.Value == SubmissionFilter.Rejected);
        screen.Selected = screen.Topics[0].Shown[0];
        Assert.False(screen.RejectCommand.CanExecute(null));
        await screen.ReopenCommand.ExecuteAsync(null);

        Assert.Equal([SubmissionStatus.Rejected, SubmissionStatus.New], _bot.Decisions.Select(d => d.Status));
        screen.Show = screen.Filters[0];
        Assert.Single(screen.Topics);
    }

    [Fact]
    public async Task A_question_by_a_player_of_a_prepared_game_needs_a_yes()
    {
        var anna = _bank.Author("Анна");
        var topic = _bank.Topic("Кино");
        _bank.Game("Пятница", isFinished: false);
        _bank.Games[0] = _bank.Games[0] with { TopicIds = [topic.Id], PlayerAuthorIds = [anna] };
        _bot.Topic("Кино", FakeSubmissions.Question("Q"));
        var screen = await OpenedAsync();
        Assert.Equal("Анна", screen.Topics[0].Author.Name);

        await screen.ApproveCommand.ExecuteAsync(null);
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

        Assert.Contains("50", screen.Topics[0].Problem);
        Assert.False(screen.ApproveTopicCommand.CanExecute(null));

        screen.Topics[0].NewName = "Короче";
        Assert.True(screen.ApproveTopicCommand.CanExecute(null));
    }
}
