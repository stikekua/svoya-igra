using SvoyaIgra.Dal.Dto;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

public sealed class QuestionEditTests : IDisposable
{
    private readonly FakeBank _bank = new();
    private readonly TempStore _store = new();
    private readonly ErrorStripViewModel _errors = new();
    private readonly BankState _state;
    private readonly QuestionsViewModel _questions;

    private QuestionEditViewModel Edit => _questions.Card.Edit;

    public QuestionEditTests()
    {
        _state = new BankState(_bank, _bank, _store, _errors);
        _questions = new QuestionsViewModel(_state, _bank, _bank.Card(_state, _store, _errors), new SetExporter(_store), new FakeDialogs(), _errors);
    }

    public void Dispose() => _store.Dispose();

    private QuestionNode Node(string answer) => _questions.Topics.SelectMany(t => t.Questions).Single(q => q.Question.Answer == answer);

    private async Task SelectAsync(string answer)
    {
        _questions.Selected = Node(answer);
        await _questions.Card.Loading;
    }

    private async Task OpenAsync()
    {
        await _questions.OpenAsync();
        await _state.MediaCheck;
        await _state.SimilarCheck;
    }

    /// <summary>"Кино" with two questions, "Музыка" with one, a final; the first question is on the card.</summary>
    private async Task ShowAsync()
    {
        _bank.Topic("Кино", questions: [_bank.Question("Q1", 1, answer: "A1"), _bank.Question("Q2", 2, answer: "A2")]);
        _bank.Topic("Музыка", questions: _bank.Question("Q3", 1, author: "Second", answer: "A3"));
        _bank.Topic("Финал", kind: TopicDifficulty.Final, questions: _bank.Question("Q4", 6, answer: "A4"));
        await OpenAsync();
        await SelectAsync("A1");
    }

    private BankQuestionDto InBank(string answer) => _bank.Topics.SelectMany(t => t.Questions).Single(q => q.Answer == answer);

    [Fact]
    public async Task The_fields_hold_the_question_and_nothing_is_to_be_saved()
    {
        await ShowAsync();

        Assert.Equal(("Q1", "A1", QuestionType.Text, QuestionDifficulty.Level1, "Кино", "Kuanysh"),
            (Edit.Text, Edit.Answer, Edit.Type!.Value, Edit.Level!.Value, Edit.Topic!.Name, Edit.Author!.Name));
        Assert.False(Edit.IsDirty);
        Assert.False(Edit.SaveCommand.CanExecute(null));
        Assert.Equal(["＋ Новая тема…", "Кино", "Музыка"], Edit.Topics.Select(t => t.Name)); // not the final
    }

    [Fact]
    public async Task A_question_of_an_agent_comes_into_the_list_and_moves_nothing()
    {
        await ShowAsync();
        var (selected, topic) = (_questions.Selected!.Question.Id, InBank("A1").TopicId);
        _questions.Topics[0].IsExpanded = true;

        var draft = Edit.ProposeNew(topic, QuestionType.Text, QuestionDifficulty.Level3, "От агента", "Ответ агента");

        var node = Node("Ответ агента");
        Assert.True(node is { IsNew: true, HasDraft: true, IsFromAgent: true });
        Assert.Equal((selected, "Q1", false), (_questions.Selected!.Question.Id, Edit.Text, Edit.IsDirty));
        Assert.True(_questions.Topics[0].IsExpanded);
        Assert.False(_questions.MayClose()); // it would be lost

        _questions.OnlyFromAgent = true;
        Assert.Equal(draft.Id, Assert.Single(_questions.Topics.SelectMany(t => t.Questions)).Question.Id);

        _questions.Selected = Node("Ответ агента");
        Assert.Contains("агент", Edit.Remark);
        Assert.Equal(("От агента", "Ответ агента", "Kuanysh"), (Edit.Text, Edit.Answer, Edit.Author!.Name));
        Edit.CancelCommand.Execute(null);
        Assert.Empty(_questions.Topics);
        Assert.Empty(Edit.AgentDrafts);
    }

    [Fact]
    public async Task A_change_by_an_agent_shows_on_the_open_card_with_the_text_of_the_bank_beside_it()
    {
        await ShowAsync();

        Edit.ProposeChange(InBank("A1").Id, null, null, "Q1 лучше", null);

        Assert.Equal(("Q1 лучше", "A1", true), (Edit.Text, Edit.Answer, Edit.IsDirty));
        Assert.EndsWith("в базе вопрос «Q1»", Edit.Remark);
        Assert.True(Node("A1").IsFromAgent);
        await Edit.SaveCommand.ExecuteAsync(null);
        await _questions.Card.Loading;
        Assert.Equal("Q1 лучше", InBank("A1").Text);
        Assert.False(Node("A1").IsFromAgent);
        Assert.Equal("", Edit.Remark);
    }

    [Fact]
    public async Task What_the_user_touches_is_theirs()
    {
        await ShowAsync();
        var (mine, other) = (InBank("A1").Id, InBank("A2").Id);
        Edit.Text = "Пишу";
        Assert.Contains("правит пользователь", Assert.Throws<BankRuleException>(() => Edit.ProposeChange(mine, null, null, "Агент", null)).Message);
        Assert.Equal("Пишу", Edit.Text);

        Edit.ProposeChange(other, null, null, "Агент", null);
        Edit.ProposeChange(other, null, null, null, "Агент ответил"); // its own draft it can change
        await SelectAsync("A2");
        Assert.Equal(("Агент", "Агент ответил"), (Edit.Text, Edit.Answer));
        Edit.Answer = "Моё";
        Assert.False(Node("A2").IsFromAgent);
        Assert.True(Node("A2").HasDraft);
        Assert.Empty(Edit.AgentDrafts);
        Assert.Throws<BankRuleException>(() => Edit.ProposeChange(other, null, null, "Ещё", null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_card_stays_open_under_the_hand_while_an_agent_writes(bool isNew)
    {
        await ShowAsync();
        var topic = InBank("A1").TopicId;
        if (isNew) Edit.ProposeNew(topic, QuestionType.Text, QuestionDifficulty.Level3, "Новый", "A9");
        else Edit.ProposeChange(InBank("A2").Id, null, null, "Агент", null);
        _questions.OnlyFromAgent = true;
        await SelectAsync(isNew ? "A9" : "A2");
        Edit.Text = "Пишу"; // theirs now: the filter would hide it

        Edit.ProposeNew(topic, QuestionType.Text, QuestionDifficulty.Level4, "Другой", "A8");
        Edit.Text += " дальше";

        Assert.True(_questions.Card.HasQuestion);
        Assert.Equal("Пишу дальше", Edit.Current!.Text);
        Assert.Equal(2, _questions.Topics.Sum(t => t.Questions.Count));
    }

    [Fact]
    public async Task What_the_user_reads_does_not_change_before_the_click()
    {
        await ShowAsync();
        var id = InBank("A2").Id;
        Edit.ProposeChange(id, null, null, "Прочитано", null);
        await SelectAsync("A2");

        Assert.Contains("открыт у пользователя", Assert.Throws<BankRuleException>(() => Edit.ProposeChange(id, null, null, "Подменено", null)).Message);

        Assert.Equal("Прочитано", Edit.Text);
        await SelectAsync("A1");
        Edit.ProposeChange(id, null, null, "Теперь можно", null);
    }

    [Fact]
    public async Task The_remark_names_everything_an_agent_changes()
    {
        await ShowAsync();
        Edit.ProposeChange(InBank("A2").Id, QuestionType.Picture, QuestionDifficulty.Level4, null, null);

        await SelectAsync("A2");

        Assert.EndsWith("в базе цена 200, тип «Текст»", Edit.Remark);
    }

    [Fact]
    public async Task A_draft_of_an_agent_does_not_bring_an_old_text_back_unnoticed()
    {
        await ShowAsync();
        var q = InBank("A2");
        Edit.ProposeChange(q.Id, null, null, null, "Ответ агента");
        _bank.Topics[0] = _bank.Topics[0] with { Questions = [_bank.Topics[0].Questions[0], q with { Text = "Исправлено импортом" }] };
        await OpenAsync();

        await SelectAsync("A2");
        Assert.Contains("вопрос «Исправлено импортом», ответ «A2»", Edit.Remark);
        Assert.Contains("изменился уже после", Edit.Remark);

        await SelectAsync("A1");
        var again = Edit.ProposeChange(q.Id, null, null, null, "Новый ответ агента"); // it has read the question again
        Assert.Equal(("Исправлено импортом", "Новый ответ агента"), (again.Text, again.Answer));
        await SelectAsync("A2");
        Assert.EndsWith("в базе ответ «A2»", Edit.Remark);
    }

    [Fact]
    public async Task Agents_cannot_pile_up_more_than_the_user_can_look_at()
    {
        await ShowAsync();
        var topic = InBank("A1").TopicId;
        for (var i = 0; i < QuestionEditViewModel.MaxAgentDrafts; i++) Edit.ProposeNew(topic, QuestionType.Text, QuestionDifficulty.Level1, $"T{i}", $"R{i}");

        Assert.Contains("CSV", Assert.Throws<BankRuleException>(() => Edit.ProposeNew(topic, QuestionType.Text, QuestionDifficulty.Level1, "T", "R")).Message);
        Assert.Throws<BankRuleException>(() => Edit.ProposeChange(InBank("A1").Id, null, null, "T", null));
        Edit.ProposeChange(Edit.AgentDrafts.First().Id, null, null, "T0 лучше", null); // it was one of them already
        Assert.Equal(QuestionEditViewModel.MaxAgentDrafts, Edit.DraftCount);
    }

    [Fact]
    public async Task Everything_that_was_changed_is_saved()
    {
        await ShowAsync();
        var old = InBank("A1");

        (Edit.Text, Edit.Answer) = (" New ", "B1");
        Edit.Type = Edit.Types.Single(t => t.Value == QuestionType.Picture);
        Edit.Level = Edit.Levels.Single(l => l.Value == QuestionDifficulty.Level5);
        Edit.Author = Edit.Authors.Single(a => a.Name == "Second");
        Edit.Topic = Edit.Topics.Single(t => t.Name == "Музыка");
        Assert.True(Edit.IsDirty);
        Assert.True(Node("A1").HasDraft);
        await Edit.SaveCommand.ExecuteAsync(null);
        await _questions.Card.Loading;

        Assert.Null(_errors.Text);
        var now = InBank("B1");
        Assert.Equal((old.Id, "New", QuestionType.Picture, QuestionDifficulty.Level5, "Second"), (now.Id, now.Text, now.Type, now.Difficulty, now.AuthorName));
        Assert.Equal("Музыка", _bank.Topics.Single(t => t.Id == now.TopicId).Name);
        Assert.False(Edit.IsDirty);
        Assert.Same(Node("B1"), _questions.Selected);
        Assert.Equal("Музыка", _questions.Topics.Single(t => t.Questions.Contains(Node("B1"))).Name);
        Assert.Equal((false, true), (Node("B1").HasDraft, Node("B1").LacksMedia)); // a picture question now
        Assert.True(_questions.Card.QuestionPlace.IsAvailable);
        Assert.Equal("Музыка · 500", _questions.Card.Title);
    }

    [Fact]
    public async Task What_cannot_be_played_cannot_be_saved()
    {
        await ShowAsync();

        Edit.Answer = " ";

        Assert.Equal("нет ответа", Edit.Problems);
        Assert.False(Edit.SaveCommand.CanExecute(null));
        Edit.Answer = "A1";
        Assert.Equal(("", false), (Edit.Problems, Edit.IsDirty)); // as it was
        Assert.False(Node("A1").HasDraft);
    }

    [Fact]
    public async Task A_draft_waits_until_the_question_is_opened_again()
    {
        await ShowAsync();
        Edit.Text = "Draft";
        await SelectAsync("A2");
        Assert.Equal("Q2", Edit.Text);
        Assert.Equal((true, false), (Node("A1").HasDraft, Node("A2").HasDraft));

        await OpenAsync(); // also after reading the bank again
        Assert.True(Node("A1").HasDraft);
        await SelectAsync("A1");

        Assert.Equal(("Draft", true), (Edit.Text, Edit.IsDirty));
        Assert.Equal(1, _questions.DraftCount);
        Edit.CancelCommand.Execute(null);
        Assert.Equal(("Q1", false, 0), (Edit.Text, Edit.IsDirty, _questions.DraftCount));
        Assert.Equal("Q1", InBank("A1").Text);
    }

    [Fact]
    public async Task A_draft_of_a_question_somebody_changed_meanwhile_says_so()
    {
        await ShowAsync();
        Edit.Text = "Draft";
        await _bank.UpdateQuestionAsync(new UpdateQuestionRequestDto { Id = InBank("A1").Id, TopicId = InBank("A1").TopicId, AuthorId = InBank("A1").AuthorId,
            Type = QuestionType.Text, Difficulty = QuestionDifficulty.Level1, Text = "Theirs", Answer = "A1" });

        await OpenAsync();
        await _questions.Card.Loading;

        Assert.Equal("Draft", Edit.Text);
        Assert.Contains("Theirs", Edit.Remark);
    }

    [Fact]
    public async Task A_failed_save_keeps_the_draft()
    {
        await ShowAsync();
        Edit.Text = "New";
        _bank.Fails = new InvalidOperationException("no server");

        await Edit.SaveCommand.ExecuteAsync(null);

        Assert.Contains("no server", _errors.Text);
        Assert.Equal(("New", true), (Edit.Text, Edit.IsDirty));
        Assert.True(Edit.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_save_that_ends_after_the_card_moved_on_leaves_the_other_question_alone()
    {
        await ShowAsync();
        Edit.Text = "New";
        var gate = new TaskCompletionSource();
        _bank.UpdateWaits = gate.Task;

        var save = Edit.SaveCommand.ExecuteAsync(null);
        await SelectAsync("A2");
        Edit.Answer = "typing";
        gate.SetResult();
        await save;

        Assert.Equal("New", InBank("A1").Text);
        Assert.Equal(("Q2", "typing"), (Edit.Text, Edit.Answer));
        Assert.Equal("A2", _questions.Selected?.Question.Answer);
        Assert.False(Node("A1").HasDraft);
        Assert.Equal("New", Node("A1").Question.Text);
    }

    [Fact]
    public async Task Another_topic_price_or_no_question_at_all_is_confirmed_when_an_open_game_has_it()
    {
        await ShowAsync();
        _bank.Game("Пятница", isFinished: false, (InBank("A1"), false));
        await OpenAsync();
        Assert.Contains("«Пятница»", Edit.GamesRemark);

        Edit.Text = "New"; // a text goes to the board too: nothing to ask
        await Edit.SaveCommand.ExecuteAsync(null);
        Assert.Equal("New", InBank("A1").Text);

        Edit.Level = Edit.Levels[4];
        await Edit.SaveCommand.ExecuteAsync(null);
        Assert.True(Edit.Confirmation.IsOpen);
        Assert.Contains("«Пятница»", Edit.Confirmation.Text);
        Assert.Equal(QuestionDifficulty.Level1, InBank("A1").Difficulty);
        Edit.Confirmation.CancelCommand.Execute(null);
        Assert.Equal((false, true), (Edit.Confirmation.IsOpen, Edit.IsDirty));

        await Edit.SaveCommand.ExecuteAsync(null);
        await Edit.Confirmation.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal((QuestionDifficulty.Level5, false), (InBank("A1").Difficulty, Edit.Confirmation.IsOpen));
    }

    [Fact]
    public async Task A_question_is_deleted_only_after_a_confirmation()
    {
        await ShowAsync();

        await Edit.DeleteCommand.ExecuteAsync(null);
        Assert.Contains("A1", Edit.Confirmation.Text);
        await SelectAsync("A2");
        Assert.False(Edit.Confirmation.IsOpen); // asked about the other one
        await SelectAsync("A1");
        await Edit.DeleteCommand.ExecuteAsync(null);
        await Edit.Confirmation.ConfirmCommand.ExecuteAsync(null);

        Assert.DoesNotContain(_bank.Topics.SelectMany(t => t.Questions), q => q.Answer == "A1");
        Assert.DoesNotContain(_questions.Topics.SelectMany(t => t.Questions), q => q.Question.Answer == "A1");
        Assert.Null(_questions.Selected);
        Assert.False(_questions.Card.HasQuestion);
    }

    [Fact]
    public async Task A_new_question_takes_the_first_free_price_and_is_there_after_saving()
    {
        await ShowAsync();
        var topic = _questions.Topics.Single(t => t.Name == "Кино");

        _questions.NewQuestionCommand.Execute(topic);

        Assert.True(Edit.IsNew);
        Assert.Equal((QuestionDifficulty.Level3, "Кино", "", ""), (Edit.Level!.Value, Edit.Topic!.Name, Edit.Text, Edit.Answer));
        Assert.True(_questions.Selected!.IsNew);
        Assert.True(_questions.Card.HasDraftFiles); // its files wait with it
        (Edit.Text, Edit.Answer) = ("Q5", "A5");
        Edit.Author = Edit.Authors.Single(a => a.Name == "Second");
        await Edit.SaveCommand.ExecuteAsync(null);
        await _questions.Card.Loading;

        Assert.Equal((QuestionDifficulty.Level3, "Second"), (InBank("A5").Difficulty, InBank("A5").AuthorName));
        Assert.Equal(InBank("A5").Id, _questions.Selected!.Question.Id);
        Assert.True(_questions.Card.HasBankFiles);
        Assert.Single(_questions.Topics.SelectMany(t => t.Questions), q => q.Question.Answer == "A5");
        _questions.NewQuestionCommand.Execute(_questions.Topics.Single(t => t.Name == "Финал"));
        Assert.Equal((QuestionDifficulty.LevelFinal, "Second"), (Edit.Level!.Value, Edit.Author!.Name)); // the author used last
    }

    [Fact]
    public async Task A_new_question_can_be_left_and_thrown_away()
    {
        await ShowAsync();
        _questions.NewQuestionCommand.Execute(_questions.Topics[0]);
        Edit.Text = "Half";
        await SelectAsync("A2");
        await OpenAsync();

        var half = _questions.Topics.SelectMany(t => t.Questions).Single(q => q.IsNew);
        _questions.Selected = half;
        Assert.Equal("Half", Edit.Text);
        Edit.CancelCommand.Execute(null);

        Assert.DoesNotContain(_questions.Topics.SelectMany(t => t.Questions), q => q.IsNew);
        Assert.Equal(0, _questions.DraftCount);
        Assert.False(_questions.Card.HasQuestion);
    }

    [Fact]
    public async Task A_saved_question_stays_in_sight_although_a_filter_would_hide_it()
    {
        await ShowAsync();
        _questions.Search = "Q1";
        await SelectAsync("A1");

        Edit.Text = "Other";
        await Edit.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Other", _questions.Selected?.Question.Text);
        _questions.Search = "Q2";
        Assert.Equal(["Q2"], _questions.Topics.SelectMany(t => t.Questions).Select(q => q.Question.Text));
    }

    [Fact]
    public async Task The_window_closes_with_drafts_only_the_second_time()
    {
        await ShowAsync();
        Assert.True(_questions.MayClose());

        Edit.Text = "Draft";

        Assert.False(_questions.MayClose());
        Assert.Contains("1", _errors.Text);
        Assert.True(_questions.MayClose());
        Edit.Text = "Draft 2"; // going on after all
        Assert.False(_questions.MayClose());
    }

    // ---- what the games know ----

    [Fact]
    public async Task The_card_says_where_the_question_was_played()
    {
        await ShowAsync();
        var game = _bank.Game("Пятница", isFinished: true, (InBank("A1"), true), (InBank("A2"), false));
        _bank.Game("Суббота", isFinished: false, (InBank("A1"), false));
        _bank.Remark(game, InBank("A1"), "Спорный ответ");
        await OpenAsync();

        Assert.Equal([("Суббота", "стоит на доске"), ("Пятница", "сыгран")], _questions.Card.Games.Select(g => (g.Name, g.State)));
        Assert.Equal("Ведущий, Игрок", _questions.Card.Games[1].People);
        Assert.Equal(["Пятница: Спорный ответ"], _questions.Card.Notes);
        await SelectAsync("A2");
        Assert.Equal("не дошли", Assert.Single(_questions.Card.Games).State);
    }

    [Fact]
    public async Task A_patch_of_a_game_goes_into_the_bank_with_one_click()
    {
        await ShowAsync();
        _bank.Game("Пятница", isFinished: true, (InBank("A1"), true));
        _bank.Patch(InBank("A1"), "Patched", null);
        await OpenAsync();
        Assert.Equal(1, _state.Patched.Count);

        var patch = Assert.Single(_questions.Card.Patches);
        Assert.Equal(("Пятница", "Patched", "A1"), (patch.GameName, patch.Text, patch.Answer));
        await _questions.Card.TakePatchCommand.ExecuteAsync(patch);
        await _questions.Card.Loading;

        Assert.Equal(("Patched", "A1"), (InBank("A1").Text, InBank("A1").Answer));
        Assert.Empty(_questions.Card.Patches);
        Assert.Empty(_state.Patched);
    }

    [Fact]
    public async Task A_patch_does_not_save_what_somebody_is_writing()
    {
        await ShowAsync();
        _bank.Game("Пятница", isFinished: true, (InBank("A1"), true));
        _bank.Patch(InBank("A1"), "Patched", null);
        await OpenAsync();
        Edit.Answer = "typing";

        await _questions.Card.TakePatchCommand.ExecuteAsync(_questions.Card.Patches[0]);

        Assert.Equal(("Patched", "typing", true), (Edit.Text, Edit.Answer, Edit.IsDirty));
        Assert.Equal("Q1", InBank("A1").Text);
    }

    [Fact]
    public async Task The_filter_who_heard_it()
    {
        await ShowAsync();
        _bank.Game("Пятница", isFinished: true, (InBank("A1"), true), (InBank("A2"), false));
        _bank.Topics.Clear();
        _bank.Topic("Кино", questions: [.. _bank.Uses.Select(u => _bank.Question("Q", answer: $"use {u.QuestionId}") with { Id = u.QuestionId }), _bank.Question("Q", answer: "fresh")]);
        await OpenAsync();
        string[] Shown() => _questions.Topics.SelectMany(t => t.Questions).Select(q => q.Question.Answer).ToArray();
        Assert.Equal(["Кто слышал: неважно", "Ещё не сыграны", "Не слышал: Ведущий", "Не слышал: Игрок"], _questions.HeardBy.Select(h => h.Name));

        _questions.Heard = _questions.HeardBy[1];
        Assert.Equal(2, Shown().Length); // the one on the board nobody opened counts as fresh
        _questions.Heard = _questions.HeardBy[2]; // the host heard it too
        Assert.Equal(2, Shown().Length);
        _questions.Heard = _questions.HeardBy[0];
        Assert.Equal(3, Shown().Length);
    }

    // ---- similar questions ----

    [Fact]
    public async Task Similar_questions_are_on_the_card_and_one_click_away()
    {
        await ShowAsync();
        _bank.Topic("Прага", questions: [_bank.Question("Столица Чехии", answer: "Прага"), _bank.Question("Город на Влтаве", 2, answer: "«Прага»")]);
        await OpenAsync();
        await SelectAsync("Прага");

        var similar = Assert.Single(_questions.Card.Similar);
        Assert.Equal(("Прага · 200", "Город на Влтаве", "тот же ответ"), (similar.Place, similar.Text, similar.Reason));
        _questions.OnlySimilar = true;
        Assert.Equal(["Прага", "«Прага»"], _questions.Topics.SelectMany(t => t.Questions).Select(q => q.Question.Answer));
        _questions.OnlySimilar = false;
        _questions.Search = "Столица";

        _questions.Card.OpenSimilarCommand.Execute(similar);
        await _questions.Card.Loading;

        Assert.Equal("Город на Влтаве", _questions.Selected?.Question.Text);
        Assert.Equal("", _questions.Search);
    }

    [Fact]
    public async Task Similar_questions_follow_a_change()
    {
        await ShowAsync();
        Assert.Empty(_state.Similar);

        Edit.Answer = "a3";
        await Edit.SaveCommand.ExecuteAsync(null);
        await _state.SimilarCheck;

        Assert.Equal(2, _state.Similar.Count);
        Assert.Equal("Q3", Assert.Single(_questions.Card.Similar).Text);
    }

    // ---- findings of the review ----

    [Fact]
    public async Task A_text_saved_while_a_file_is_being_stored_stays()
    {
        await ShowAsync();
        var gate = new TaskCompletionSource();
        _store.SaveWaits = gate.Task;
        var file = _questions.Card.AnswerPlace.DropAsync([_store.Source("a.jpg")]);

        Edit.Text = "New";
        await Edit.SaveCommand.ExecuteAsync(null);
        gate.SetResult();
        await file;

        Assert.NotNull(InBank("A1").MultimediaId);
        var inMemory = _state.Questions.Single(q => q.Answer == "A1");
        Assert.Equal(("New", InBank("A1").MultimediaId), (inMemory.Text, inMemory.MultimediaId));
        Assert.Equal(inMemory, _questions.Card.Question);
        await SelectAsync("A2");
        await SelectAsync("A1");
        Assert.Equal("New", Edit.Text);
    }

    [Fact]
    public async Task A_file_stored_while_a_text_is_being_saved_stays()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1", type: QuestionType.Picture, answer: "A1", media: _store.Folder("Question/a.jpg")));
        await OpenAsync();
        await SelectAsync("A1");
        var gate = new TaskCompletionSource();
        _store.ListWaits[InBank("A1").MultimediaId!] = gate.Task; // the check after the save hangs at the old folder
        Edit.Text = "New";
        var save = Edit.SaveCommand.ExecuteAsync(null);
        await _bank.SetQuestionMultimediaIdAsync(InBank("A1").Id, _store.Folder("Question/b.jpg"));
        _state.SetMedia(InBank("A1").Id, InBank("A1").MultimediaId, []);
        gate.SetResult();
        await save;

        Assert.Equal(InBank("A1").MultimediaId, _state.Questions.Single().MultimediaId);
        Assert.Equal("New", _state.Questions.Single().Text);
    }

    [Fact]
    public async Task A_store_that_does_not_answer_does_not_undo_a_save()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1", type: QuestionType.Picture, answer: "A1", media: _store.Folder("Question/a.jpg")));
        await OpenAsync();
        await SelectAsync("A1");
        _store.ListWaits[InBank("A1").MultimediaId!] = Task.FromException(new IOException("no store"));
        Edit.Text = "New";

        await Edit.SaveCommand.ExecuteAsync(null);

        Assert.Equal(("New", "New", false), (InBank("A1").Text, _state.Questions.Single().Text, Edit.IsDirty));
    }

    [Fact]
    public async Task What_is_typed_into_a_new_question_while_it_is_saved_is_a_draft_of_it()
    {
        await ShowAsync();
        _questions.NewQuestionCommand.Execute(_questions.Topics[0]);
        (Edit.Text, Edit.Answer) = ("Q5", "A5");
        var gate = new TaskCompletionSource();
        _bank.CreateWaits = gate.Task;
        var save = Edit.SaveCommand.ExecuteAsync(null);
        Edit.Text = "Q5 and more";
        gate.SetResult();
        await save;

        Assert.Equal("Q5", InBank("A5").Text);
        Assert.Equal(("Q5 and more", true, false), (Edit.Text, Edit.IsDirty, Edit.IsNew));
    }

    [Fact]
    public async Task Each_new_question_takes_a_price_of_its_own()
    {
        await ShowAsync();
        var prices = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            _questions.NewQuestionCommand.Execute(_questions.Topics[0]);
            prices.Add(Edit.Level!.Name);
        }

        Assert.Equal(["300", "400", "500"], prices);
    }

    [Fact]
    public async Task What_an_agent_writes_for_a_topic_that_goes_away_is_not_left_without_one()
    {
        _bank.Topic("Пустая");
        await ShowAsync();
        var topics = new TopicsViewModel(_state, _bank, new FakeNavigator(), _errors);
        await topics.OpenAsync();
        var (empty, from, into) = (_bank.Topics[0].Id, _bank.Topics[1].Id, _bank.Topics[2].Id);

        topics.Selected = topics.Topics.Single(t => t.Id == empty);
        topics.Edit.DeleteCommand.Execute(null);
        var draft = Edit.ProposeNew(empty, QuestionType.Text, QuestionDifficulty.Level1, "T", "A"); // the question is on the screen
        await topics.Edit.Confirmation.ConfirmCommand.ExecuteAsync(null);
        Assert.Contains(_bank.Topics, t => t.Id == empty);
        Assert.Contains("не сохранён", _errors.Text);

        topics.Selected = topics.Topics.Single(t => t.Id == from);
        topics.Edit.MergeTarget = topics.Edit.MergeTargets.Single(t => t.Id == into);
        topics.Edit.MergeCommand.Execute(null);
        var gate = new TaskCompletionSource();
        _bank.BankWaits = gate.Task;
        var merge = topics.Edit.Confirmation.ConfirmCommand.ExecuteAsync(null);
        var late = Edit.ProposeNew(from, QuestionType.Text, QuestionDifficulty.Level4, "Поздний", "B"); // the bank is being read again
        gate.SetResult();
        await merge;

        Assert.Equal([empty, into], Edit.NewQuestions.OrderByDescending(q => q.Id).Select(q => q.TopicId));
        Assert.Equal((draft.Id, late.Id), (Edit.NewQuestions.Max(q => q.Id), Edit.NewQuestions.Min(q => q.Id)));
    }

    [Fact]
    public async Task Drafts_go_with_their_merged_topic()
    {
        await ShowAsync();
        var (from, into) = (_bank.Topics[0].Id, _bank.Topics[1].Id);
        Edit.Text = "Draft";
        _questions.NewQuestionCommand.Execute(_questions.Topics[0]);
        Edit.Text = "New draft";

        await _bank.MergeTopicsAsync(from, into);
        _state.MovedTopic(from, into);
        await OpenAsync();
        await _questions.Card.Loading;

        Assert.Equal(("New draft", "Музыка"), (Edit.Text, Edit.Topic?.Name));
        await SelectAsync("A1");
        Assert.Equal(("Draft", "Музыка", ""), (Edit.Text, Edit.Topic?.Name, Edit.Problems));
        Assert.Equal(2, _questions.DraftCount);
    }

    [Fact]
    public async Task A_draft_whose_topic_is_gone_can_still_be_reached_and_written()
    {
        await ShowAsync();
        _questions.NewQuestionCommand.Execute(_questions.Topics[1]);
        Edit.Text = "Half";
        _bank.Topics.RemoveAt(1);

        await OpenAsync();
        var half = _questions.Topics.SelectMany(t => t.Questions).Single(q => q.IsNew);
        await SelectAsync("A2");
        _questions.Selected = half;
        Assert.Contains("выберите тему", Edit.Problems);
        Edit.Text = "Half and more";
        await SelectAsync("A2");
        _questions.Selected = _questions.Topics.SelectMany(t => t.Questions).Single(q => q.IsNew);

        Assert.Equal("Half and more", Edit.Text);
        Assert.Equal(1, _state.UnsavedIn(half.Question.TopicId));
    }

    [Fact]
    public async Task The_card_says_which_games_get_the_new_text()
    {
        await ShowAsync();
        var question = InBank("A1");
        _bank.Game("Готова", isFinished: false, (question, false));
        _bank.Games[^1] = _bank.Games[^1] with { IsStarted = false };
        _bank.Game("Идёт", isFinished: false, (question, false));
        _bank.Games[^1] = _bank.Games[^1] with { IsStarted = true };
        _bank.Game("Дача", isFinished: false, (question, false));
        _bank.Games[^1] = _bank.Games[^1] with { IsAway = true };
        await OpenAsync();

        Assert.Contains("«Готова»: новый текст попадёт и туда", Edit.GamesRemark);
        Assert.Contains("«Идёт»: игра уже началась", Edit.GamesRemark);
        Assert.Contains("«Дача»: пакет уже выгружен", Edit.GamesRemark);
    }

    [Fact]
    public async Task A_game_prepared_meanwhile_is_named_before_a_question_is_deleted()
    {
        await ShowAsync();
        _bank.Game("Пятница", isFinished: false, (InBank("A1"), false));

        await Edit.DeleteCommand.ExecuteAsync(null);

        Assert.Contains("«Пятница»", Edit.Confirmation.Text);
    }

    [Fact]
    public async Task Of_several_patches_the_last_game_counts()
    {
        await ShowAsync();
        _bank.Game("Первая", isFinished: true, (InBank("A1"), true));
        _bank.Patch(InBank("A1"), "Old patch", null);
        _bank.Game("Вторая", isFinished: true, (InBank("A1"), true));
        _bank.Patch(InBank("A1"), "Last patch", null);
        await OpenAsync();

        await _questions.Card.TakePatchCommand.ExecuteAsync(Assert.Single(_questions.Card.Patches));

        Assert.Equal("Last patch", InBank("A1").Text);
        Assert.Empty(_state.Patched);
    }

    [Fact]
    public async Task A_new_question_can_be_begun_from_the_card()
    {
        await ShowAsync();

        _questions.Card.NewInTopicCommand.Execute(null);

        Assert.True(Edit.IsNew);
        Assert.Equal("Кино", Edit.Topic!.Name);
    }

    [Fact]
    public async Task A_patch_that_is_not_needed_goes_from_the_list()
    {
        await ShowAsync();
        _bank.Game("Пятница", isFinished: true, (InBank("A1"), true));
        _bank.Patch(InBank("A1"), "Patched", null);
        await OpenAsync();

        await _questions.Card.DismissPatchCommand.ExecuteAsync(Assert.Single(_questions.Card.Patches));

        Assert.Empty(_questions.Card.Patches);
        Assert.Empty(_state.Patched);
        Assert.Equal("Q1", InBank("A1").Text);
        await OpenAsync(); // it stays so
        Assert.Empty(_state.Patched);
    }

    [Fact]
    public async Task A_question_by_somebody_who_plays_is_confirmed()
    {
        await ShowAsync();
        var second = _bank.Authors.Single(a => a.Name == "Second").Id;
        _bank.Game("Пятница", isFinished: false);
        _bank.Games[^1] = _bank.Games[^1] with { TopicIds = [_bank.Topics[0].Id], PlayerAuthorIds = [second] };

        Edit.Author = Edit.Authors.Single(a => a.Name == "Second");
        await Edit.SaveCommand.ExecuteAsync(null);

        Assert.True(Edit.Confirmation.IsOpen);
        Assert.Contains("«Пятница»", Edit.Confirmation.Text);
        Assert.Contains("Second", Edit.Confirmation.Text);
        await Edit.Confirmation.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal("Second", InBank("A1").AuthorName);

        Edit.Text = "Only the text"; // it was so before
        await Edit.SaveCommand.ExecuteAsync(null);
        Assert.False(Edit.Confirmation.IsOpen);
    }
}
