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
        _questions = new QuestionsViewModel(_state, _bank.Card(_state, _store, _errors), new SetExporter(_store), new FakeDialogs(), _errors);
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
}
