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
        _questions = new QuestionsViewModel(_state, _bank.Card(_state, _store, _errors), new SetExporter(_store), new FakeDialogs(), _errors);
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
        Assert.Equal(["Кино", "Музыка"], Edit.Topics.Select(t => t.Name)); // not the final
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
        Assert.False(_questions.Card.HasStoredQuestion); // no files before it is stored
        (Edit.Text, Edit.Answer) = ("Q5", "A5");
        Edit.Author = Edit.Authors.Single(a => a.Name == "Second");
        await Edit.SaveCommand.ExecuteAsync(null);
        await _questions.Card.Loading;

        Assert.Equal((QuestionDifficulty.Level3, "Second"), (InBank("A5").Difficulty, InBank("A5").AuthorName));
        Assert.Equal(InBank("A5").Id, _questions.Selected!.Question.Id);
        Assert.True(_questions.Card.HasStoredQuestion);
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
}
