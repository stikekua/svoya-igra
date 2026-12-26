using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>The bot and the decisions in memory; an approved question goes to the bank.</summary>
public sealed class FakeSubmissions(FakeBank bank) : ISubmissionService
{
    public bool IsConfigured { get; set; } = true;
    public List<SubmittedTopic> Topics { get; } = [];
    public List<Approval> Approvals { get; } = [];
    public Func<Approval, Exception?> Fails { get; set; } = _ => null;

    public BotTopic Topic(string name, params BotQuestion[] questions)
    {
        var topic = new BotTopic(Guid.NewGuid(), name, "ru", 1, 777, "Анна", questions);
        Topics.Add(new SubmittedTopic(topic, null, null, questions.Select(q => new SubmittedQuestion(q, SubmissionStatus.New, null, null, null)).ToList()));
        return topic;
    }

    public static BotQuestion Question(string? text, int level = 1, QuestionType type = QuestionType.Text, string? answer = null, string? media = null, string? answerMedia = null) =>
        new(Guid.NewGuid(), type, level, text, answer ?? $"{text} answer", media == null ? null : new BotFile(media, MultimediaForEnum.Question, "question.bmp"),
            answerMedia == null ? null : new BotFile(answerMedia, MultimediaForEnum.Answer, "answer.mp3"));

    public void Set(Guid id, Func<SubmittedQuestion, SubmittedQuestion> change)
    {
        for (var i = 0; i < Topics.Count; i++)
            Topics[i] = Topics[i] with { Questions = Topics[i].Questions.Select(q => q.Question.Id == id ? change(q) : q).ToList() };
    }

    public Task<IReadOnlyList<SubmittedTopic>> GetAsync() => Task.FromResult<IReadOnlyList<SubmittedTopic>>(Topics.ToList());

    public Task<int> ApproveAsync(Approval a)
    {
        if (Fails(a) is { } e) throw e;
        Approvals.Add(a);
        var question = bank.Question(a.Text, (int)a.Level, a.Type, a.MultimediaId, a.AuthorName, a.Answer);
        if (bank.Topics.FindIndex(t => a.TopicId == null ? t.Name == a.TopicName : t.Id == a.TopicId) is >= 0 and var i)
            bank.Topics[i] = bank.Topics[i] with { Questions = [.. bank.Topics[i].Questions, question with { TopicId = bank.Topics[i].Id }] };
        else bank.Topic(a.TopicName, a.Topic.Lang, questions: question);
        Set(a.Question.Id, q => q with { Status = SubmissionStatus.Approved, BankQuestionId = question.Id, ReviewedAt = DateTime.UtcNow, FilesSeenAt = a.FilesAt, FilesTakenAt = a.MultimediaId == null ? q.FilesTakenAt : a.FilesAt });
        return Task.FromResult(question.Id);
    }

    public Task RejectAsync(BotTopic topic, BotQuestion question, string? note, DateTime? filesAt = null)
    {
        Set(question.Id, q => q with { Status = SubmissionStatus.Rejected, Note = note, ReviewedAt = DateTime.UtcNow, FilesSeenAt = filesAt });
        return Task.CompletedTask;
    }

    public Task ReopenAsync(Guid questionId)
    {
        Set(questionId, q => q with { Status = SubmissionStatus.New, Note = null, ReviewedAt = null });
        return Task.CompletedTask;
    }
}

/// <summary>The screen of what the bot has and the bank does not.</summary>
public sealed class SubmissionsTests : IDisposable
{
    private readonly FakeBank _bank = new();
    private readonly FakeSubmissions _bot;
    private readonly TempStore _store = new(), _botStore = new();
    private readonly ErrorStripViewModel _errors = new();
    private QuestionFilter? _opened;

    public SubmissionsTests() => _bot = new FakeSubmissions(_bank);

    public void Dispose()
    {
        _store.Dispose();
        _botStore.Dispose();
    }

    private SubmissionsViewModel Screen(bool hasMedia = true) => new(_bot, new BotMedia(hasMedia ? _botStore : null, hasMedia ? "" : "SibotMedia не настроены"), new QuestionMedia(_store),
        new BankState(_bank, _bank, _store, _errors), new Navigator { Handler = (_, f) => { _opened = f; return Task.CompletedTask; } }, _errors);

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
        var (waits, rejected) = (FakeSubmissions.Question("waits"), FakeSubmissions.Question("rejected"));
        _bot.Topic("Кино", waits, rejected);
        await _bot.RejectAsync(null!, rejected, "Плохо");
        var screen = await OpenedAsync();

        Assert.Equal(["waits"], Assert.Single(screen.Topics).Shown.Select(r => r.Text));
        Assert.Equal("Ждут проверки: 1", screen.Status);

        screen.Show = screen.Filters.Single(f => f.Value == SubmissionFilter.Rejected);
        Assert.Equal(["rejected"], Assert.Single(screen.Topics).Shown.Select(r => r.Text));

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
        var approval = Assert.Single(_bot.Approvals);
        Assert.Equal(("Что это?", "Нил", QuestionDifficulty.Level2, "Кино", null), (approval.Text, approval.Answer, approval.Level, approval.TopicName, approval.TopicId));
        Assert.NotEqual(folder, approval.MultimediaId);
        Assert.Equal(["Answer/answer.mp3", "Question/question.bmp"], _store.FilesOf(approval.MultimediaId!));
        Assert.Empty(screen.Topics); // nothing waits any more
    }

    [Fact]
    public async Task The_topic_of_the_bank_is_found_by_its_name_or_by_what_was_approved_before()
    {
        var films = _bank.Topic("Фильмы");
        _bank.Topic("кино");
        _bank.Topic("Кино", "en");
        _bot.Topic("Кино", FakeSubmissions.Question("Q"));
        _bot.Topic("Музыка", FakeSubmissions.Question("M"));
        _bot.Topics[1] = _bot.Topics[1] with { BankTopicId = films.Id };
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

        Assert.Equal(["Q1", "Q4"], _bot.Approvals.Select(a => a.Text));
        Assert.Equal("Одобрено: 2, ждут ещё: 2", screen.Result);
        Assert.Equal(2, Assert.Single(screen.Topics).Shown.Count);
    }

    [Fact]
    public async Task A_failure_half_way_keeps_what_was_done_and_says_why()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q1", 1), FakeSubmissions.Question("Q2", 2));
        _bot.Fails = a => a.Text == "Q2" ? new BankRuleException("Тема занята") : null;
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

        _bot.Set(question.Id, q => q with { Question = question with { Text = "From the author" } });
        await screen.OpenAsync();

        Assert.Equal("From the author", screen.Topics[0].Shown[0].Text);
    }

    [Fact]
    public async Task A_changed_question_shows_what_the_bank_has_and_keeps_its_files_there()
    {
        var folder = _botStore.Folder("Question/question.bmp");
        var question = FakeSubmissions.Question("New text", type: QuestionType.Picture, media: folder);
        _bot.Topic("Кино", question);
        var old = _bank.Topic("Кино", questions: _bank.Question("Old text", media: _store.Folder("Question/own.bmp"), type: QuestionType.Picture, answer: "Old")).Questions[0];
        _bot.Set(question.Id, q => q with { Status = SubmissionStatus.Changed, BankQuestionId = old.Id, FilesSeenAt = DateTime.UtcNow.AddHours(1), FilesTakenAt = DateTime.UtcNow.AddHours(1) });
        var screen = await OpenedAsync();

        Assert.True(screen.Selected!.IsUpdate);
        Assert.Contains("Old text", screen.Selected.BankVersion);
        await screen.ApproveCommand.ExecuteAsync(null);

        Assert.Null(Assert.Single(_bot.Approvals).MultimediaId); // the files are older than the decision
    }

    [Fact]
    public async Task A_file_replaced_in_the_bot_after_the_decision_makes_the_question_changed()
    {
        var question = FakeSubmissions.Question("Q", type: QuestionType.Picture, media: _botStore.Folder("Question/question.bmp"));
        _bot.Topic("Кино", question);
        var old = _bank.Topic("Кино", questions: _bank.Question("Q", type: QuestionType.Picture)).Questions[0];
        _bot.Set(question.Id, q => q with { Status = SubmissionStatus.Approved, BankQuestionId = old.Id, FilesSeenAt = DateTime.UtcNow.AddHours(-1), FilesTakenAt = DateTime.UtcNow.AddHours(-1) });

        var screen = await OpenedAsync();

        Assert.Equal(SubmissionStatus.Changed, Assert.Single(screen.Topics).Shown[0].Status);
        await screen.ApproveCommand.ExecuteAsync(null);
        Assert.NotNull(Assert.Single(_bot.Approvals).MultimediaId);
    }

    /// <summary>A question that was corrected when it was approved, with a file.</summary>
    private (BotQuestion Question, BankQuestionDto InBank) Corrected(DateTime? files, SubmissionStatus status = SubmissionStatus.Approved)
    {
        var question = FakeSubmissions.Question("С ашибкой", type: QuestionType.Picture, answer: "A", media: _botStore.Folder("Question/question.bmp"));
        _bot.Topic("Кино", question);
        var old = _bank.Topic("Кино", questions: _bank.Question("С ошибкой", type: QuestionType.Picture, answer: "A", media: _store.Folder("Question/q.bmp"))).Questions[0];
        _bot.Set(question.Id, q => q with { Status = status, BankQuestionId = old.Id, FilesSeenAt = files, FilesTakenAt = files });
        return (question, old);
    }

    [Fact]
    public async Task When_only_the_file_is_new_the_corrected_text_of_the_bank_stays()
    {
        Corrected(DateTime.UtcNow.AddHours(-1));

        var screen = await OpenedAsync();
        Assert.Equal(("С ошибкой", SubmissionStatus.Changed), (screen.Selected!.Text, screen.Selected.Status));
        Assert.Equal("Одобрить тему: 1", screen.ApproveTopicLabel); // nothing of the bank is lost by it
        await screen.ApproveCommand.ExecuteAsync(null);

        Assert.Equal("С ошибкой", Assert.Single(_bot.Approvals).Text);
    }

    [Fact]
    public async Task Another_text_for_a_question_of_the_bank_is_never_taken_with_the_whole_topic()
    {
        Corrected(DateTime.UtcNow.AddHours(1), SubmissionStatus.Changed);

        var screen = await OpenedAsync();

        Assert.Equal("С ашибкой", screen.Selected!.Text);
        Assert.False(screen.ApproveTopicCommand.CanExecute(null));
        Assert.True(screen.ApproveCommand.CanExecute(null)); // one by one, with the text of the bank beside it
    }

    [Fact]
    public async Task The_files_of_a_rejected_change_are_taken_when_it_is_approved_after_all()
    {
        Corrected(DateTime.UtcNow.AddHours(-1));
        var screen = await OpenedAsync();
        await screen.RejectCommand.ExecuteAsync(null);
        Assert.Empty(screen.Topics); // seen: it does not come back by itself

        _bot.Set(_bot.Topics[0].Questions[0].Question.Id, q => q with { Status = SubmissionStatus.Changed }); // taken back
        screen = await OpenedAsync();
        await screen.ApproveCommand.ExecuteAsync(null);

        Assert.NotNull(Assert.Single(_bot.Approvals).MultimediaId);
    }

    [Fact]
    public async Task A_file_that_does_not_come_is_an_error_and_nothing_is_approved()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("Q", type: QuestionType.Picture, media: _botStore.Folder("Question/question.bmp")));
        var screen = await OpenedAsync();
        _botStore.FetchFails = new IOException("обрыв");

        await screen.ApproveCommand.ExecuteAsync(null);

        Assert.Contains("обрыв", _errors.Text);
        Assert.Empty(_bot.Approvals);
        Assert.Single(screen.Topics);
    }

    [Fact]
    public async Task A_file_of_another_kind_is_a_problem_and_does_not_stop_the_others()
    {
        _bot.Topic("Кино", FakeSubmissions.Question("V", 1, QuestionType.Video, media: _botStore.Folder("Question/question.bmp")), FakeSubmissions.Question("Q", 2));
        var screen = await OpenedAsync();
        Assert.Contains("question.bmp", screen.Selected!.Problems);

        await screen.ApproveTopicCommand.ExecuteAsync(null);

        Assert.Equal(["Q"], _bot.Approvals.Select(a => a.Text));
        Assert.Null(_errors.Text);
    }

    [Fact]
    public async Task A_namesake_with_another_telegram_id_is_not_suggested()
    {
        _bank.Author("Анна");
        _bank.Authors[0].ExternalId = 5;
        _bot.Topic("Кино", FakeSubmissions.Question("Q"));

        Assert.Equal("Новый автор", (await OpenedAsync()).Topics[0].Author.Name);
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
    public async Task Rejecting_keeps_the_reason_and_can_be_taken_back()
    {
        var question = FakeSubmissions.Question("Q");
        _bot.Topic("Кино", question);
        var screen = await OpenedAsync();
        screen.Selected!.Note = "Уже был";

        await screen.RejectCommand.ExecuteAsync(null);
        Assert.Empty(screen.Topics);

        screen.Show = screen.Filters.Single(f => f.Value == SubmissionFilter.Rejected);
        screen.Selected = screen.Topics[0].Shown[0];
        Assert.Equal("Уже был", screen.Selected.Note);
        Assert.False(screen.RejectCommand.CanExecute(null));
        await screen.ReopenCommand.ExecuteAsync(null);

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
        Assert.Empty(_bot.Approvals);

        await screen.Confirmation.ConfirmCommand.ExecuteAsync(null);
        Assert.Single(_bot.Approvals);
    }

    [Fact]
    public async Task An_approved_question_can_be_opened_in_the_bank()
    {
        var question = FakeSubmissions.Question("Q");
        _bot.Topic("Кино", question);
        var screen = await OpenedAsync();
        await screen.ApproveCommand.ExecuteAsync(null);
        screen.Show = screen.Filters.Single(f => f.Value == SubmissionFilter.Approved);
        screen.Selected = screen.Topics[0].Shown[0];

        await screen.ShowInQuestionsCommand.ExecuteAsync(null);

        Assert.Equal("Кино", _opened?.Topic);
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
