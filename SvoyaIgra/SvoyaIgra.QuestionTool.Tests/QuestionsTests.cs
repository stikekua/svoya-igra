using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

public sealed class QuestionsTests
{
    private readonly FakeBank _bank = new();
    private readonly FakeStore _store = new();
    private readonly ErrorStripViewModel _errors = new();
    private readonly BankState _state;
    private readonly QuestionsViewModel _questions;

    public QuestionsTests()
    {
        _state = new BankState(_bank, _bank, _store, _errors);
        _questions = new QuestionsViewModel(_state, _bank, _bank.Card(_state, _store, _errors), new SetExporter(_store), new FakeDialogs(), _errors);
    }

    private async Task OpenAsync()
    {
        await _questions.OpenAsync();
        await _state.MediaCheck;
    }

    private string[] Names() => _questions.Topics.Select(t => t.Name).ToArray();

    private string[] Texts() => _questions.Topics.SelectMany(t => t.Questions).Select(q => q.Question.Text).ToArray();

    [Fact]
    public async Task A_topic_counts_its_levels_and_a_question_shows_the_price_of_round_one()
    {
        _bank.Topic("Кино", questions: _bank.Levels("q", 1, 1, 2, 5));
        _bank.Topic("Полная", questions: _bank.Levels("q", 1, 2, 3, 4, 5));
        _bank.Topic("Финал", kind: TopicDifficulty.Final, questions: _bank.Question("f", 6));

        await OpenAsync();

        Assert.Equal([("3 / 5", true), ("5 / 5", false), ("финал", false)], _questions.Topics.Select(t => (t.Counter, t.IsIncomplete)));
        Assert.Equal(["100", "100", "200", "500"], _questions.Topics[0].Questions.Select(q => q.Price));
        Assert.Equal("финал", _questions.Topics[2].Questions[0].Price);
    }

    [Fact]
    public async Task Search_finds_topic_question_and_answer_ignoring_case()
    {
        _bank.Topic("Кино", questions: [_bank.Question("Первый", answer: "Титаник"), _bank.Question("Второй", 2, answer: "Аватар")]);
        _bank.Topic("Корабли", questions: [_bank.Question("Какой корабль утонул?", answer: "ТИТАНИК"), _bank.Question("Крейсер", 2, answer: "Аврора")]);
        _bank.Topic("Пусто");
        await OpenAsync();

        _questions.Search = " титаник ";
        Assert.Equal(["Кино", "Корабли"], Names());
        Assert.Equal(["Первый", "Какой корабль утонул?"], Texts());
        Assert.All(_questions.Topics, t => Assert.True(t.IsExpanded));

        _questions.Search = "КИНО"; // the name of the topic keeps all its questions
        Assert.Equal(["Первый", "Второй"], Texts());

        _questions.Search = "крейсер";
        Assert.Equal(["Крейсер"], Texts());

        _questions.Search = "";
        Assert.Equal(["Кино", "Корабли", "Пусто"], Names());
        Assert.All(_questions.Topics, t => Assert.False(t.IsExpanded));
    }

    [Fact]
    public async Task Filters_work_together()
    {
        _bank.Topic("Кино", questions: [_bank.Question("1", author: "A"), _bank.Question("2", author: "B")]);
        _bank.Topic("Cinema", "en", questions: _bank.Question("3", author: "A"));
        _bank.Topic("Финал", kind: TopicDifficulty.Final, questions: _bank.Question("4", 6, author: "A"));
        await OpenAsync();
        Assert.Equal(["Все авторы", "A", "B"], _questions.Authors.Select(a => a.Name));

        _questions.Author = _questions.Authors[1];
        Assert.Equal(["1", "3", "4"], Texts().Order());

        _questions.Lang = _questions.Languages.Single(l => l.Value == "ru");
        Assert.Equal(["1", "4"], Texts().Order());

        _questions.Kind = _questions.Kinds.Single(k => k.Value == TopicDifficulty.Round);
        Assert.Equal(["1"], Texts());

        _questions.Author = _questions.Authors[0];
        _questions.OnlyIncomplete = true;
        Assert.Equal(["Кино"], Names());
    }

    [Fact]
    public async Task A_filter_from_another_screen_replaces_the_filters()
    {
        _bank.Topic("Кино", questions: _bank.Question("1", author: "A"));
        _bank.Topic("Финал", kind: TopicDifficulty.Final, questions: _bank.Question("2", 6, author: "B"));
        await OpenAsync();
        _questions.Search = "nothing";
        _questions.Kind = _questions.Kinds.Last();
        _questions.OnlyIncomplete = true;

        _questions.Apply(new QuestionFilter(AuthorId: _bank.Authors.Single(a => a.Name == "A").Id));
        await OpenAsync();

        Assert.Equal(["1"], Texts());
        Assert.Equal("", _questions.Search);

        _questions.Apply(new QuestionFilter(Topic: "Финал"));
        Assert.Equal(["2"], Texts());

        _questions.Apply(new QuestionFilter(Incomplete: true));
        Assert.Equal(["Кино"], Names());
    }

    [Fact]
    public async Task An_author_without_questions_shows_none_and_not_everybodys()
    {
        _bank.Topic("Кино", questions: _bank.Question("1", author: "A"));
        var id = _bank.Author("Новый");

        _questions.Apply(new QuestionFilter(AuthorId: id, AuthorName: "Новый"));
        await OpenAsync();

        Assert.Empty(_questions.Topics);
        Assert.Equal("Новый", _questions.Author?.Name);
        Assert.Contains(_questions.Author, _questions.Authors);
    }

    [Fact]
    public async Task Questions_without_the_file_they_need_are_marked()
    {
        _bank.Topic("A", questions:
        [
            _bank.Question("no Id", type: QuestionType.Picture),
            _bank.Question("wrong kind", type: QuestionType.Picture, media: _store.Folder("Question/a.mp3")),
            _bank.Question("only an answer", type: QuestionType.Video, media: _store.Folder("Answer/a.mp4")),
            _bank.Question("sound", type: QuestionType.Musical, media: _store.Folder("Question/a.mp3")),
            _bank.Question("text"),
            _bank.Question("choice", type: QuestionType.Choice),
        ]);
        await OpenAsync();

        Assert.Equal(["no Id", "wrong kind", "only an answer"], _questions.Topics[0].Questions.Where(q => q.LacksMedia).Select(q => q.Question.Text));
        Assert.Equal(3, _store.Asked);

        _questions.OnlyWithoutMedia = true;
        Assert.Equal(["no Id", "wrong kind", "only an answer"], Texts());
    }

    [Fact]
    public async Task One_Id_is_asked_for_once()
    {
        var id = _store.Folder("Question/a.jpg");
        _bank.Topic("A", questions: [_bank.Question("1", type: QuestionType.Picture, media: id), _bank.Question("2", type: QuestionType.Picture, media: id.ToUpperInvariant())]);

        await OpenAsync();

        Assert.Equal(1, _store.Asked);
        Assert.Empty(_state.WithoutMedia!);
    }

    [Fact]
    public async Task The_check_does_not_hold_up_the_tree()
    {
        var gate = new TaskCompletionSource();
        _store.Waits = gate.Task;
        _bank.Topic("A", questions: _bank.Question("1", type: QuestionType.Picture, media: _store.Folder()));

        await _questions.OpenAsync();

        Assert.False(_questions.IsBusy);
        Assert.False(_questions.Topics[0].Questions[0].LacksMedia);
        Assert.Null(_state.WithoutMedia);

        gate.SetResult();
        await _state.MediaCheck;

        Assert.True(_questions.Topics[0].Questions[0].LacksMedia);
    }

    [Fact]
    public async Task A_failed_check_goes_to_the_strip_and_marks_nothing()
    {
        _store.Fails = new IOException("no server");
        _bank.Topic("A", questions: _bank.Question("1", type: QuestionType.Picture, media: _store.Folder()));

        await OpenAsync();

        Assert.Contains("no server", _errors.Text);
        Assert.False(_questions.Topics[0].Questions[0].LacksMedia);
        Assert.Null(_state.WithoutMedia);
    }

    [Fact]
    public async Task Reading_again_keeps_what_is_open_and_selected()
    {
        _bank.Topic("A", questions: _bank.Levels("a", 1, 2));
        _bank.Topic("B", questions: _bank.Levels("b", 1));
        await OpenAsync();
        _questions.Topics[0].IsExpanded = true;
        _questions.Selected = _questions.Topics[0].Questions[1];

        await OpenAsync();

        Assert.Equal([true, false], _questions.Topics.Select(t => t.IsExpanded));
        Assert.Same(_questions.Topics[0].Questions[1], _questions.Selected);
        Assert.True(_questions.Selected!.IsSelected);

        _questions.Search = "b 1";
        Assert.Null(_questions.Selected);
    }

    [Fact]
    public async Task Reading_again_under_the_filter_without_media_keeps_the_selection()
    {
        _bank.Topic("A", questions: [_bank.Question("no file", type: QuestionType.Picture), _bank.Question("text")]);
        await OpenAsync();
        _questions.OnlyWithoutMedia = true;
        _questions.Selected = _questions.Topics[0].Questions[0];
        var gate = new TaskCompletionSource();
        _store.Waits = gate.Task;
        _bank.Topic("B", questions: _bank.Question("other", type: QuestionType.Picture, media: _store.Folder()));

        await _questions.OpenAsync();
        Assert.Equal("no file", _questions.Selected?.Question.Text);

        gate.SetResult();
        await _state.MediaCheck;
        Assert.Equal("no file", _questions.Selected?.Question.Text);
        Assert.Equal(["no file", "other"], Texts());
    }

    // ---- the card of a topic ----

    private async Task<TopicNode> TopicAsync(string name)
    {
        if (_questions.Topics.Count == 0) await _questions.OpenAsync();
        return _questions.Topics.Single(t => t.Name == name);
    }

    [Fact]
    public async Task A_topic_and_a_question_are_shown_in_turn()
    {
        _bank.Topic("Кино", questions: [_bank.Question("Q1", 1), _bank.Question("Q2", 2), _bank.Question("Q3", 4)]);
        var kino = await TopicAsync("Кино");
        _questions.Selected = kino.Questions[0];
        await _questions.Card.Loading;
        _questions.Card.Edit.Text = "Q1, но лучше";

        _questions.SelectTopic(kino.Id);
        Assert.Equal((null, true, false), (_questions.Selected, _questions.Topic.HasTopic, _questions.Card.HasQuestion));
        Assert.Equal(("Кино", "раунд · ru · 3 вопроса, нет за 300, 500"), (_questions.Topic.Title, _questions.Topic.Facts));

        _questions.Selected = kino.Questions[0];
        await _questions.Card.Loading;
        Assert.Equal((false, "Q1, но лучше"), (_questions.Topic.HasTopic, _questions.Card.Edit.Text)); // it was a draft all the time
    }

    private async Task RenameAsync(string name, string to)
    {
        _questions.SelectTopic((await TopicAsync(name)).Id);
        _questions.Topic.Name = to;
        await _questions.Topic.SaveCommand.ExecuteAsync(null);
        Assert.Null(_errors.Text);
    }

    [Fact]
    public async Task Renamed_topics_stay_in_their_places_until_the_screen_is_opened_again()
    {
        _bank.SortsTopics = true;
        foreach (var name in new[] { "Аисты", "Кино", "Музыка", "Яблоки", "Ягоды" }) _bank.Topic(name, questions: _bank.Question(name));

        await RenameAsync("Яблоки", "Еда: яблоки");
        Assert.Equal(["Аисты", "Кино", "Музыка", "Еда: яблоки", "Ягоды"], Names());
        Assert.Equal(("Еда: яблоки", true), (_questions.Topic.Title, _questions.Topics[3].IsSelected));
        Assert.False(_questions.Topic.SaveCommand.CanExecute(null));
        await RenameAsync("Ягоды", "Еда: ягоды");
        await RenameAsync("Кино", "Яхты");
        Assert.Equal(["Аисты", "Яхты", "Музыка", "Еда: яблоки", "Еда: ягоды"], Names());

        await _questions.OpenAsync();
        Assert.Equal(["Аисты", "Еда: яблоки", "Еда: ягоды", "Музыка", "Яхты"], Names());
    }

    [Fact]
    public async Task A_name_that_is_taken_keeps_what_was_written()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1"));
        _bank.Topic("Музыка");
        _questions.SelectTopic((await TopicAsync("Кино")).Id);

        _questions.Topic.Name = "Музыка";
        await _questions.Topic.SaveCommand.ExecuteAsync(null);

        Assert.Contains("уже есть", _errors.Text);
        Assert.Equal(("Музыка", "Кино"), (_questions.Topic.Name, _questions.Topic.Title));
    }

    [Fact]
    public async Task The_typed_name_outlives_a_filter_and_a_draft_of_an_agent()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1"));
        _bank.Topic("Музыка", questions: _bank.Question("Q2"));
        var kino = await TopicAsync("Кино");
        _questions.SelectTopic(kino.Id);
        _questions.Topic.Name = "Кинофи";

        _questions.Search = "Музыка"; // its row is not there now
        Assert.Equal("Кинофи", _questions.Topic.Name);
        _questions.Search = "";
        _questions.Card.Edit.ProposeNew(kino.Id, QuestionType.Text, QuestionDifficulty.Level2, "T", "A");

        Assert.Equal(("Кинофи", null), (_questions.Topic.Name, _questions.Selected));
        Assert.True(_questions.Topics.Single(t => t.Name == "Кино").IsSelected);
    }

    [Fact]
    public async Task A_topic_is_merged_and_an_empty_one_deleted_in_the_tree()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1"));
        _bank.Topic("Фильмы", questions: _bank.Question("Q2"));
        _bank.Topic("Пусто");
        var kino = await TopicAsync("Кино");
        _questions.SelectTopic(kino.Id);
        Assert.False(_questions.Topic.DeleteCommand.CanExecute(null));

        _questions.Topic.MergeTarget = _questions.Topic.MergeTargets.Single(t => t.Name == "Фильмы");
        _questions.Topic.MergeCommand.Execute(null);
        await _questions.Topic.Confirmation.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal("Фильмы", _questions.Topic.Title);
        Assert.True(_questions.Topics.Single(t => t.Name == "Фильмы") is { IsSelected: true, IsExpanded: true, Questions.Count: 2 });

        _questions.SelectTopic(_questions.Topics.Single(t => t.Name == "Пусто").Id);
        _questions.Topic.DeleteCommand.Execute(null);
        await _questions.Topic.Confirmation.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(["Фильмы"], _questions.Topics.Select(t => t.Name));
        Assert.False(_questions.Topic.HasTopic);
    }

    [Fact]
    public async Task A_topic_that_is_not_in_the_bank_yet_is_changed_with_all_its_drafts()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1"));
        await _questions.OpenAsync();
        var edit = _questions.Card.Edit;
        var id = edit.ProposeTopic("Гиннесс", "ru", TopicDifficulty.Round, TopicRounds.Any);
        var drafts = new[] { 1, 2 }.Select(l => edit.ProposeNew(id, QuestionType.Text, (QuestionDifficulty)l, $"T{l}", $"A{l}")).ToList();

        _questions.SelectTopic(id);
        Assert.Equal((true, false, "Применить"), (_questions.Topic.IsNew, _questions.Topic.DeleteCommand.CanExecute(null), _questions.Topic.SaveLabel));
        Assert.Contains("ещё нет в базе", _questions.Topic.Facts);
        (_questions.Topic.Name, _questions.Topic.Rounds) = ("Рекорды", TopicRounds.Third);
        await _questions.Topic.SaveCommand.ExecuteAsync(null);
        Assert.Equal((2, "Рекорды", false), (_bank.Topics.Count + _bank.NewTopics.Count + 1, _questions.Topics[0].Name, _questions.Topic.SaveCommand.CanExecute(null)));

        // The first question takes the topic into the bank; the card of the topic knows it then.
        _questions.Selected = _questions.Topics[0].Questions.Single(q => q.Question.Id == drafts[0].Id);
        await _questions.Card.Loading;
        await edit.SaveCommand.ExecuteAsync(null);
        Assert.Equal(TopicRounds.Third, _bank.Topics.Single(t => t.Name == "Рекорды").Rounds);
        _questions.SelectTopic(_questions.Topics[0].Id);
        Assert.Equal((true, "Сохранить"), (_questions.Topic.IsStored, _questions.Topic.SaveLabel));
    }

    [Fact]
    public async Task What_is_written_in_a_topic_waits_while_something_else_is_shown()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1"));
        _bank.Topic("Музыка", questions: _bank.Question("Q2"));
        var (kino, music) = (await TopicAsync("Кино"), await TopicAsync("Музыка"));
        _questions.SelectTopic(kino.Id);
        _questions.Topic.Name = "Кинофильмы";
        Assert.True(kino.HasDraft);

        _questions.SelectTopic(music.Id);
        Assert.Equal("Музыка", _questions.Topic.Name);
        _questions.Selected = music.Questions[0];
        Assert.False(_questions.MayClose());
        Assert.Contains("тем: 1", _errors.Text);

        _questions.SelectTopic(kino.Id);
        Assert.Equal(("Кино", "Кинофильмы"), (_questions.Topic.Title, _questions.Topic.Name));
        _questions.Topic.CancelCommand.Execute(null);
        Assert.Equal(("Кино", false, false), (_questions.Topic.Name, kino.HasDraft, _questions.Topic.CancelCommand.CanExecute(null)));
        Assert.True(_questions.MayClose());
    }

    [Fact]
    public async Task Only_the_row_that_is_shown_is_selected()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1"));
        _bank.Topic("Музыка", questions: _bank.Question("Q2"));
        var kino = await TopicAsync("Кино");
        _questions.Search = "Кино";
        _questions.SelectTopic(kino.Id);
        _questions.Search = ""; // the rows are made again, and the tree has not seen this one yet
        Assert.Equal([true, false], _questions.Topics.Select(t => t.IsSelected));

        _questions.Selected = _questions.Topics[1].Questions[0];
        Assert.All(_questions.Topics, t => Assert.False(t.IsSelected)); // or it would select itself when it is scrolled to
        _questions.SelectTopic(_questions.Topics[1].Id);
        Assert.Equal([false, true], _questions.Topics.Select(t => t.IsSelected));
    }

    [Fact]
    public async Task Saving_a_topic_does_not_call_the_user_back_to_it()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1"));
        _bank.Topic("Музыка", questions: _bank.Question("Q2"));
        var (kino, music) = (await TopicAsync("Кино"), await TopicAsync("Музыка"));
        var gate = new TaskCompletionSource();
        _bank.BankWaits = gate.Task;
        _questions.SelectTopic(kino.Id);
        _questions.Topic.Name = "Фильмы";
        var saving = _questions.Topic.SaveCommand.ExecuteAsync(null);

        _questions.SelectTopic(music.Id);
        _questions.Topic.Name = "Музыка и";
        gate.SetResult();
        await saving;

        Assert.Equal(("Музыка", "Музыка и"), (_questions.Topic.Title, _questions.Topic.Name));
        Assert.Equal("Фильмы", _bank.Topics[0].Name);
        Assert.Equal([false, true], _questions.Topics.Select(t => t.HasDraft));
    }

    [Fact]
    public async Task What_is_written_after_the_click_on_save_stays()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1"));
        var gate = new TaskCompletionSource();
        _bank.BankWaits = Task.CompletedTask;
        _questions.SelectTopic((await TopicAsync("Кино")).Id);
        _bank.BankWaits = gate.Task;
        _questions.Topic.Name = "Фильмы";
        var saving = _questions.Topic.SaveCommand.ExecuteAsync(null);
        _questions.Topic.Name = "Фильмы и";
        gate.SetResult();
        await saving;

        Assert.Equal(("Фильмы", "Фильмы и", true), (_questions.Topic.Title, _questions.Topic.Name, _questions.Topic.SaveCommand.CanExecute(null)));
    }

    [Fact]
    public async Task A_draft_of_an_agent_leaves_the_choice_and_the_confirmation_alone()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1"));
        _bank.Topic("Музыка", questions: _bank.Question("Q2"));
        var (kino, music) = (await TopicAsync("Кино"), await TopicAsync("Музыка"));
        _questions.SelectTopic(kino.Id);
        _questions.Topic.MergeTarget = _questions.Topic.MergeTargets.Single();
        _questions.Topic.MergeCommand.Execute(null);

        _questions.Card.Edit.ProposeNew(music.Id, QuestionType.Text, QuestionDifficulty.Level2, "T", "A");

        Assert.Equal((true, "Музыка"), (_questions.Topic.Confirmation.IsOpen, _questions.Topic.MergeTarget?.Name));
        _questions.Topic.Name = "Другое"; // the user is at something else now
        Assert.False(_questions.Topic.Confirmation.IsOpen);
    }

    [Fact]
    public async Task A_topic_that_came_new_and_was_merged_does_not_pull_the_other_one_up()
    {
        _bank.SortsTopics = true;
        foreach (var name in new[] { "Аисты", "Музыка" }) _bank.Topic(name, questions: _bank.Question(name));
        await _questions.OpenAsync();
        var edit = _questions.Card.Edit;
        var draft = edit.ProposeNew(edit.ProposeTopic("Рекорды", "ru", TopicDifficulty.Round, TopicRounds.Any), QuestionType.Text, QuestionDifficulty.Level1, "T", "A");
        _questions.Selected = _questions.Topics[0].Questions.Single(q => q.Question.Id == draft.Id);
        await _questions.Card.Loading;
        await edit.SaveCommand.ExecuteAsync(null);
        Assert.Equal(["Рекорды", "Аисты", "Музыка"], Names());

        _questions.SelectTopic(_questions.Topics[0].Id);
        _questions.Topic.MergeTarget = _questions.Topic.MergeTargets.Single(t => t.Name == "Музыка");
        _questions.Topic.MergeCommand.Execute(null);
        await _questions.Topic.Confirmation.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(["Аисты", "Музыка"], Names());
        Assert.Equal("Музыка", _questions.Topic.Title);
    }

    [Fact]
    public async Task A_topic_is_saved_after_what_is_running()
    {
        _bank.Topic("Кино", questions: _bank.Question("Q1"));
        _questions.SelectTopic((await TopicAsync("Кино")).Id);
        var gate = new TaskCompletionSource();
        _bank.BankWaits = gate.Task;
        var opening = _questions.OpenAsync(); // «Обновить»

        _questions.Topic.Name = "Фильмы";
        var saving = _questions.Topic.SaveCommand.ExecuteAsync(null);
        gate.SetResult();
        await opening;
        await saving;

        Assert.Equal("Фильмы", _bank.Topics[0].Name);
    }
}
