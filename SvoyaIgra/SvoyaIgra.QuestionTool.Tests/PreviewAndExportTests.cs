using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Themes;

namespace SvoyaIgra.QuestionTool.Tests;

public sealed class PreviewAndExportTests : IDisposable
{
    private readonly FakeBank _bank = new();
    private readonly TempStore _store = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly ErrorStripViewModel _errors = new();
    private readonly BankState _state;
    private readonly QuestionsViewModel _questions;

    public PreviewAndExportTests()
    {
        _state = new BankState(_bank, _bank, _store, _errors);
        _questions = new QuestionsViewModel(_state, _bank, _bank.Card(_state, _store, _errors, _dialogs), new SetExporter(_store), _dialogs, _errors);
    }

    public void Dispose() => _store.Dispose();

    private async Task ShowAsync(QuestionType type, string text = "Q", string answer = "A", params string[] files)
    {
        _bank.Topic("Кино", questions: _bank.Question(text, type: type, answer: answer, media: files.Length == 0 ? null : _store.Folder(files)));
        await _questions.OpenAsync();
        _questions.Selected = _questions.Topics[0].Questions[0];
        await _questions.Card.Loading;
    }

    private PreviewViewModel Preview()
    {
        _questions.Card.PreviewCommand.Execute(null);
        return _dialogs.Preview!;
    }

    [Fact]
    public async Task The_preview_shows_what_is_written_also_unsaved()
    {
        await ShowAsync(QuestionType.Text);
        _questions.Card.Edit.Text = "Draft";

        var preview = Preview();

        Assert.Equal((PreviewKind.Text, "Draft", ""), (preview.Kind, preview.CurrentQuestion.QuestionText, preview.Note));
        preview.IsAnswer = true;
        Assert.Equal((PreviewKind.Answer, "A", MediaType.None), (preview.Kind, preview.CurrentQuestion.QuestionAnswer, preview.AnswerMedia));
    }

    [Fact]
    public async Task Pictures_of_the_question_and_the_answer_are_shown()
    {
        await ShowAsync(QuestionType.Picture, "Q", "A", "Question/q.bmp", "Answer/a.bmp");

        var preview = Preview();

        Assert.Equal(PreviewKind.Picture, preview.Kind);
        Assert.NotNull(preview.ImageSourceQuestion);
        Assert.Equal(MediaType.Image, preview.AnswerMedia);
        Assert.NotNull(preview.AnswerImage);
    }

    [Theory]
    [InlineData(QuestionType.Picture, PreviewKind.Nothing, "Картинки нет")]
    [InlineData(QuestionType.Musical, PreviewKind.Music, "звук")]
    [InlineData(QuestionType.Video, PreviewKind.Nothing, "Видео")]
    [InlineData(QuestionType.Choice, PreviewKind.Text, "вариантов 0")]
    public async Task What_cannot_be_shown_is_said(QuestionType type, PreviewKind kind, string note)
    {
        await ShowAsync(type);

        Assert.Equal(kind, Preview().Kind);
        Assert.Contains(note, Preview().Note);
    }

    [Fact]
    public async Task Options_are_in_their_places_and_the_right_one_lights_up_with_the_answer()
    {
        await ShowAsync(QuestionType.Choice, "Река?\nA) Нил\nB) Дон\nC) Обь", "Дон");

        var preview = Preview();
        Assert.Equal((PreviewKind.Options, "Река?"), (preview.Kind, preview.ChoiceText));
        Assert.Equal(["Нил", "Дон", "Обь"], preview.ChoiceOptions.Select(o => o.Text));

        preview.IsAnswer = true;
        Assert.Equal(PreviewKind.Options, preview.Kind); // as in the game: no screen of its own
        Assert.Equal([false, true, false], preview.ChoiceOptions.Select(o => o.IsRevealed));
    }

    [Fact]
    public async Task The_themes_are_those_of_the_game_and_the_chosen_one_comes_first()
    {
        await ShowAsync(QuestionType.Text);

        var preview = new PreviewViewModel(_questions.Card.Edit.Current!, "Кино", null, null,
            new PlayScreenThemeSettings("Jeopardy", PlayScreenThemes.Classic with { Name = PlayScreenThemes.MyTheme }));

        Assert.Equal("Jeopardy", preview.Theme.Name);
        Assert.Equal(PlayScreenThemes.Ready.Count + 1, preview.Themes.Count);
    }

    [Fact]
    public async Task The_export_writes_what_the_filters_leave()
    {
        _bank.Topic("Кино", questions: [_bank.Question("Первый", answer: "A1"), _bank.Question("Второй", 2, answer: "A2")]);
        _bank.Topic("Cinema", "en", questions: _bank.Question("First", author: "Second", answer: "B1"));
        await _questions.OpenAsync();
        _dialogs.Picks = Path.Combine(_store.Root, "out", "set.csv");
        _questions.Search = "Второй";

        await _questions.ExportCommand.ExecuteAsync(null);
        Assert.Equal(["Второй"], CsvSetReader.ReadFile(_dialogs.Picks).Rows.Select(r => r.Text));
        Assert.Equal("Выгружено вопросов: 1, файлов: 0", _errors.Text);

        _questions.Search = "";
        _questions.NewQuestionCommand.Execute(_questions.Topics[0]);
        await _questions.ExportCommand.ExecuteAsync(null);

        Assert.Equal(3, CsvSetReader.ReadFile(_dialogs.Picks).Rows.Count);
        Assert.Contains("на разных языках", _errors.Text);
        Assert.Contains("разных авторов", _errors.Text);
        Assert.Contains("несохранённ", _errors.Text);
    }

    [Fact]
    public async Task An_empty_list_or_a_cancelled_dialog_writes_nothing()
    {
        await ShowAsync(QuestionType.Text);
        await _questions.ExportCommand.ExecuteAsync(null);
        Assert.Null(_errors.Text);

        _questions.Search = "nothing";
        Assert.False(_questions.ExportCommand.CanExecute(null));
    }
}
