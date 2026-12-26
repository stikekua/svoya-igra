using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

public sealed class SummaryTests
{
    private readonly FakeBank _bank = new();
    private readonly FakeStore _store = new();
    private readonly FakeNavigator _navigator = new();
    private readonly ErrorStripViewModel _errors = new();
    private readonly BankState _state;
    private readonly SummaryViewModel _summary;

    public SummaryTests()
    {
        _state = new BankState(_bank, _bank, _store, _errors);
        _summary = new SummaryViewModel(_state, _bank, _navigator, FakeGames.NoSettings(), _errors);
    }

    [Fact]
    public async Task The_numbers_of_the_bank()
    {
        _bank.Topic("Полная", questions: _bank.Levels("q", 1, 2, 3, 4, 5));
        _bank.Topic("Кино", questions: [_bank.Question("p", type: QuestionType.Picture), _bank.Question("p2", 2, QuestionType.Picture)]);
        _bank.Topic("Cinema", "en", questions: _bank.Question("v", type: QuestionType.Video, author: "Second"));
        _bank.Topic("Финал", kind: TopicDifficulty.Final, questions: _bank.Question("f", 6));
        _bank.Author("Without questions");

        await _summary.OpenAsync();
        await _state.MediaCheck;

        Assert.Equal((4, "раунд 3 · финал 1"), (_summary.TopicCount, _summary.TopicKinds));
        Assert.Equal((9, "ru 8 · en 1"), (_summary.QuestionCount, _summary.QuestionLanguages));
        Assert.Equal((3, "в среднем 3 вопроса"), (_summary.AuthorCount, _summary.AuthorAverage));
        Assert.Equal((2, "3"), (_summary.IncompleteCount, _summary.WithoutMedia));
        Assert.Equal([("Текст", 6), ("Картинка", 2), ("Видео", 1)], _summary.Types.Select(t => (t.Name, t.Count)));
        Assert.Equal(6, _summary.MostOfOneType);
    }

    [Theory]
    [InlineData(1, "в среднем 1 вопрос")]
    [InlineData(4, "в среднем 4 вопроса")]
    [InlineData(5, "в среднем 5 вопросов")]
    [InlineData(11, "в среднем 11 вопросов")]
    [InlineData(21, "в среднем 21 вопрос")]
    public async Task The_average_is_said_in_Russian(int count, string expected)
    {
        _bank.Topic("A", questions: Enumerable.Range(0, count).Select(i => _bank.Question($"{i}")).ToArray());

        await _summary.OpenAsync();

        Assert.Equal(expected, _summary.AuthorAverage);
    }

    [Fact]
    public async Task Without_media_is_dots_until_checked_and_a_question_mark_after_a_failure()
    {
        var gate = new TaskCompletionSource();
        _store.Waits = gate.Task;
        _bank.Topic("A", questions: _bank.Question("1", type: QuestionType.Picture, media: _store.Folder()));

        await _summary.OpenAsync();
        Assert.Equal(("…", false), (_summary.WithoutMedia, _summary.HasWithoutMedia));

        gate.SetResult();
        await _state.MediaCheck;
        Assert.Equal(("1", true), (_summary.WithoutMedia, _summary.HasWithoutMedia));

        _store.Fails = new IOException("no server");
        await _summary.OpenAsync();
        await _state.MediaCheck;
        Assert.Equal("?", _summary.WithoutMedia);
    }

    [Fact]
    public async Task Similar_questions_and_patches_of_games_want_attention()
    {
        var patched = _bank.Question("1", answer: "Прага");
        _bank.Topic("A", questions: [patched, _bank.Question("2", answer: "прага"), _bank.Question("3", answer: "Рим")]);
        _bank.Game("Пятница", isFinished: true, (patched, true));
        _bank.Patch(patched, "other", null);

        await _summary.OpenAsync();
        await _state.SimilarCheck;

        Assert.Equal((2, 1), (_summary.SimilarCount, _summary.PatchedCount));
    }

    [Fact]
    public async Task What_no_game_has_opened_is_counted_without_the_test_topics()
    {
        var (played, onBoard) = (_bank.Levels("played", 1, 2, 3, 4, 5), _bank.Levels("on a board", 1, 2, 3, 4, 5));
        _bank.Topic("Сыграна", questions: played);
        _bank.Topic("Была на доске", questions: onBoard);
        _bank.Topic("Тема1", questions: Enumerable.Range(1, 5).Select(l => _bank.Question($"t{l}", l, author: "Test")).ToArray());
        _bank.Topic("Cinema", "en", questions: _bank.Levels("en", 1, 2, 3, 4, 5));
        _bank.Topic("Финал", kind: TopicDifficulty.Final, questions: _bank.Question("f", 6));
        _bank.Game("Пятница", isFinished: true, [(played[0], true), .. onBoard.Select(q => (q, false))]);

        await _summary.OpenAsync();

        Assert.Equal((2, "темы · финал 1 · вопросов 15"), (_summary.FreshCount, _summary.FreshOthers));
        Assert.Equal("ru: тем раунда 1, финал 1, вопросов 10\nen: тем раунда 1, финал 0, вопросов 5\nБез авторов: Test", _summary.FreshTip);
    }

    [Fact]
    public async Task An_empty_bank_is_all_zeros()
    {
        await _summary.OpenAsync();
        await _state.MediaCheck;

        Assert.Equal((0, 0, 0, 0, "0"), (_summary.TopicCount, _summary.QuestionCount, _summary.AuthorCount, _summary.IncompleteCount, _summary.WithoutMedia));
        Assert.Equal(("нет вопросов", "нет вопросов"), (_summary.QuestionLanguages, _summary.AuthorAverage));
        Assert.Empty(_summary.Types);
        Assert.Null(_errors.Text);
    }

    [Fact]
    public async Task A_tile_opens_its_screen()
    {
        foreach (var tile in Enum.GetValues<SummaryTile>()) await _summary.OpenTileCommand.ExecuteAsync(tile);

        Assert.Equal(
        [
            (Screen.Topics, null),
            (Screen.Questions, new QuestionFilter()),
            (Screen.Authors, null),
            (Screen.Questions, new QuestionFilter(Incomplete: true)),
            (Screen.Questions, new QuestionFilter(WithoutMedia: true)),
            (Screen.Questions, new QuestionFilter(Similar: true)),
            (Screen.Questions, new QuestionFilter(Patched: true)),
            (Screen.Questions, new QuestionFilter(Fresh: true)),
        ], _navigator.Opened);
    }
}
