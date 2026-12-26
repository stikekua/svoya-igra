using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

public sealed class ImportTests : IDisposable
{
    private const string Header = "Round;TopicNo;Topic;QuestionDifficulty;QuestionType;Question;Answer;MultimediaId\r\n";

    private readonly FakeBank _bank = new();
    private readonly TempStore _store = new();
    private readonly FakeNavigator _navigator = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly ErrorStripViewModel _errors = new();
    private readonly ImportViewModel _import;

    public ImportTests()
    {
        _import = new ImportViewModel(new BankState(_bank, _bank, _store, _errors), _bank, new SetImporter(_bank, _store), _navigator, _dialogs, _errors);
    }

    public void Dispose() => _store.Dispose();

    private string Csv(params string[] rows)
    {
        var path = Path.Combine(_store.Root, "set.csv");
        File.WriteAllText(path, Header + string.Join("\r\n", rows));
        return path;
    }

    private static string[] Five(string topic) => Enumerable.Range(1, 5).Select(l => $"1;1;{topic};{l};Text;{topic} {l};A;").ToArray();

    private async Task PickAsync(params string[] rows)
    {
        _dialogs.Picks = Csv(rows);
        await _import.OpenAsync();
        await _import.PickCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task Choosing_a_file_shows_the_plan()
    {
        _bank.Topic("Кино", questions: _bank.Question("Кино 1", answer: "A"));

        await PickAsync([.. Five("Кино"), .. Five("Новая")]);

        Assert.Equal([("Кино", 4, 1, "Кино"), ("Новая", 5, 0, "новая тема")],
            _import.Topics.Select(t => (t.Plan.Name, t.Plan.New, t.Plan.Existing, t.Target.Label)));
        Assert.Empty(_import.Problems);
        Assert.Equal("Импортировать 9 вопросов", _import.ImportLabel);
        Assert.EndsWith("set.csv", _import.FilePath);
        Assert.Contains("Kuanysh", _import.AuthorNames);
    }

    [Fact]
    public async Task Choosing_another_target_or_language_counts_again()
    {
        var films = _bank.Topic("Фильмы", questions: _bank.Question("Кино 1", answer: "A"));
        await PickAsync(Five("Кино"));

        _import.Topics[0].Target = _import.Topics[0].Plan.Choices.Single(c => c.TopicId == films.Id);
        Assert.Equal((4, 1), (_import.Topics[0].Plan.New, _import.Topics[0].Plan.Existing));

        _import.Lang = "en";
        Assert.Equal((null, 5), (_import.Topics[0].Target.TopicId, _import.Topics[0].Plan.New));
    }

    [Fact]
    public async Task Without_an_author_or_with_an_error_import_is_off()
    {
        await PickAsync(Five("Кино"));
        Assert.False(_import.ImportCommand.CanExecute(null));
        Assert.Equal("Укажите автора", _import.WhyNot);

        _import.Author = new string('я', 51);
        Assert.False(_import.ImportCommand.CanExecute(null));

        _import.Author = "Me";
        Assert.True(_import.ImportCommand.CanExecute(null));
        Assert.Equal("", _import.WhyNot);

        await PickAsync([.. Five("Кино"), "1;1;Кино;9;Text;Q;A;"]);
        Assert.False(_import.ImportCommand.CanExecute(null));
        Assert.StartsWith("Ошибок в файле: 1", _import.WhyNot);
        Assert.Equal((7, true), (_import.Problems[0].Line, _import.Problems[0].IsError));
    }

    [Fact]
    public async Task Reload_reads_the_corrected_file_and_keeps_the_chosen_target()
    {
        var films = _bank.Topic("Фильмы");
        await PickAsync([.. Five("Кино"), "1;1;Другая;9;Text;Q;A;"]);
        _import.Topics[0].Target = _import.Topics[0].Plan.Choices.Single(c => c.TopicId == films.Id);

        Csv(Five("Кино"));
        await _import.ReloadCommand.ExecuteAsync(null);

        Assert.Empty(_import.Problems);
        Assert.Equal(films.Id, _import.Topics[0].Target.TopicId);
    }

    [Fact]
    public async Task A_second_click_does_not_import_again()
    {
        await PickAsync(Five("Кино"));
        _import.Author = "Me";
        var gate = new TaskCompletionSource();
        _bank.ImportWaits = gate.Task;

        var first = _import.ImportCommand.ExecuteAsync(null);
        Assert.False(_import.ImportCommand.CanExecute(null));
        await _import.ImportCommand.ExecuteAsync(null);
        gate.SetResult();
        await first;

        Assert.Single(_bank.Imports);
    }

    [Fact]
    public async Task What_was_previewed_is_written()
    {
        await PickAsync(Five("Кино"));
        _import.Author = " Me ";
        Csv(Five("Other"));

        await _import.ImportCommand.ExecuteAsync(null);

        Assert.Equal("Кино", _bank.Imports.Single().Topics.Single().Name);
        Assert.Equal("Me", _bank.Imports[0].AuthorName);
    }

    [Fact]
    public async Task After_the_import_the_result_and_the_new_bank_are_shown()
    {
        _bank.Topic("Старая", questions: _bank.Question("Старая 1", answer: "A"));
        await PickAsync([.. Five("Кино"), "1;1;Старая;1;Text;Старая 1;A;"]);
        _import.Author = "Me";
        Assert.False(_import.HasResult);

        await _import.ImportCommand.ExecuteAsync(null);

        Assert.Equal("Добавлено 5, пропущено 1, медиа добавлено 0", _import.Result);
        Assert.Equal([0, 0], _import.Topics.Select(t => t.Plan.New));
        Assert.False(_import.ImportCommand.CanExecute(null));
        Assert.Equal("Всё из этого файла уже есть в базе", _import.WhyNot);
        Assert.Contains("Me", _import.AuthorNames);

        await _import.ShowInQuestionsCommand.ExecuteAsync(null);
        Assert.Equal((Screen.Questions, new QuestionFilter(AuthorId: _bank.Authors.Single(a => a.Name == "Me").Id, AuthorName: "Me")), _navigator.Opened.Single());

        await _import.PickCommand.ExecuteAsync(null); // another file, another result
        Assert.False(_import.HasResult);
    }

    [Fact]
    public async Task Media_beside_the_file_go_into_the_store()
    {
        var id = Guid.NewGuid().ToString();
        Directory.CreateDirectory(Path.Combine(_store.Root, "media", id, "Question"));
        File.Copy(_store.Source("a.jpg"), Path.Combine(_store.Root, "media", id, "Question", "a.jpg"));
        await PickAsync($"2;1;Финал;6;Picture;Q;A;{id}");
        _import.Author = "Me";
        Assert.Empty(_import.Problems);

        await _import.ImportCommand.ExecuteAsync(null);

        Assert.Equal(["Question/a.jpg"], _store.FilesOf(id));
    }

    [Fact]
    public async Task Media_forgotten_at_the_first_import_are_added_by_the_second()
    {
        var id = Guid.NewGuid().ToString();
        await PickAsync($"2;1;Финал;6;Picture;Q;A;{id}");
        _import.Author = "Me";
        await _import.ImportCommand.ExecuteAsync(null);
        Directory.CreateDirectory(Path.Combine(_store.Root, "media", id, "Question"));
        File.Copy(_store.Source("a.jpg"), Path.Combine(_store.Root, "media", id, "Question", "a.jpg"));

        await _import.ReloadCommand.ExecuteAsync(null);
        Assert.Equal("Добавить медиа: 1", _import.ImportLabel);
        await _import.ImportCommand.ExecuteAsync(null);

        Assert.Equal(["Question/a.jpg"], _store.FilesOf(id));
        Assert.Equal("Добавлено 0, пропущено 0, медиа добавлено 1", _import.Result);
        Assert.Single(_bank.Topics.SelectMany(t => t.Questions));
        Assert.Equal("Всё из этого файла уже есть в базе", _import.WhyNot);
    }

    [Fact]
    public async Task Only_media_to_add_is_said_so()
    {
        var id = _store.Folder("Question/a.jpg");
        _bank.Topic("Финал", kind: TopicDifficulty.Final, questions: _bank.Question("Q", 6, QuestionType.Picture, answer: "A"));

        await PickAsync($"2;1;Финал;6;Picture;Q;A;{id}");

        Assert.Equal("Добавить медиа: 1", _import.ImportLabel);
    }

    [Fact]
    public async Task A_failed_import_keeps_the_plan()
    {
        await PickAsync(Five("Кино"));
        _import.Author = "Me";
        _bank.Fails = new InvalidOperationException("no server");

        await _import.ImportCommand.ExecuteAsync(null);

        Assert.Contains("no server", _errors.Text);
        Assert.Equal(5, _import.Topics[0].Plan.New);
        Assert.True(_import.ImportCommand.CanExecute(null));
        Assert.False(_import.HasResult);
    }

    [Fact]
    public async Task A_dropped_file_is_read_and_a_cancelled_dialog_or_a_missing_file_changes_nothing()
    {
        await _import.OpenAsync();
        await _import.LoadAsync(Csv(Five("Кино")));
        Assert.Single(_import.Topics);

        _dialogs.Picks = null;
        await _import.PickCommand.ExecuteAsync(null);
        await _import.LoadAsync(Path.Combine(_store.Root, "not-there.csv"));

        Assert.True(_errors.IsError);
        Assert.Single(_import.Topics);
        Assert.EndsWith("set.csv", _import.FilePath);
    }

    [Fact]
    public async Task Coming_back_to_the_screen_counts_against_the_bank_of_now()
    {
        await PickAsync(Five("Кино"));
        _bank.Topic("Кино", questions: _bank.Question("Кино 1", answer: "A"));

        await _import.OpenAsync();

        Assert.Equal(4, _import.Topics[0].Plan.New);
    }

    [Theory]
    [InlineData(1, "Импортировать 1 вопрос")]
    [InlineData(3, "Импортировать 3 вопроса")]
    public async Task The_button_says_how_many(int count, string expected)
    {
        await PickAsync(Five("Кино").Take(count).ToArray());

        Assert.Equal(expected, _import.ImportLabel);
    }

    [Fact]
    public async Task An_exported_file_updates_its_questions()
    {
        _bank.Topic("Кино", questions: _bank.Levels("Кино", 1, 2, 3, 4, 5));
        var q = _bank.Topics[0].Questions[0];
        var key = new CsvSetKey(q.Id, SvoyaIgra.Shared.Rules.QuestionKey.Fingerprint(q.Type, q.Difficulty, q.Text, q.Answer));
        var path = Path.Combine(_store.Root, "set.csv");
        File.WriteAllText(path, $"Round;Topic;QuestionDifficulty;QuestionType;Question;Answer;Rounds;Key\r\n1;Кино;1;Text;Лучше;{q.Answer};;{key}\r\n");

        await _import.OpenAsync();
        await _import.LoadAsync(path);
        _import.Author = "Me";
        Assert.Equal(("Обновить 1 вопрос", 1), (_import.ImportLabel, _import.Topics[0].Plan.Updated));
        await _import.ImportCommand.ExecuteAsync(null);

        Assert.Equal(q.Id, _bank.Imports.Single().Topics.Single().Questions.Single().UpdateId);
        Assert.Equal("Добавлено 0, обновлено 1, пропущено 0, медиа добавлено 0", _import.Result);
    }

    [Fact]
    public async Task The_user_decides_about_questions_changed_on_both_sides()
    {
        _bank.Topic("Кино", questions: _bank.Levels("Кино", 1, 2, 3, 4, 5));
        var q = _bank.Topics[0].Questions[0];
        var old = SvoyaIgra.Shared.Rules.QuestionKey.Fingerprint(q.Type, q.Difficulty, "as exported", q.Answer);
        var path = Path.Combine(_store.Root, "set.csv");
        File.WriteAllText(path, $"Round;Topic;QuestionDifficulty;QuestionType;Question;Answer;Key\r\n1;Кино;1;Text;Лучше;{q.Answer};{q.Id}-{old}\r\n");
        await _import.OpenAsync();
        await _import.LoadAsync(path);
        Assert.Equal((1, true, false), (_import.Conflicts, _import.HasConflicts, _import.ImportCommand.CanExecute(null)));

        _import.TakeConflicts = true;

        Assert.True(_import.ImportCommand.CanExecute(null)); // and no author is asked for
        await _import.ImportCommand.ExecuteAsync(null);
        Assert.Equal("Лучше", _bank.Topics[0].Questions.Single(x => x.Id == q.Id).Text);
        Assert.False(_import.HasConflicts); // the file says now what the bank does
    }

    [Fact]
    public async Task A_file_dropped_during_an_import_is_answered()
    {
        await PickAsync(Five("Кино"));
        _import.Author = "Me";
        var gate = new TaskCompletionSource();
        _bank.ImportWaits = gate.Task;
        var import = _import.ImportCommand.ExecuteAsync(null);

        await _import.LoadAsync(_import.FilePath);

        Assert.Contains("ещё раз", _errors.Text);
        gate.SetResult();
        await import;
    }

    [Fact]
    public async Task A_plan_is_made_on_the_bank_even_if_it_could_not_be_read_at_first()
    {
        _bank.Topic("Кино", questions: _bank.Question("Кино 1", answer: "A"));
        _bank.Fails = new InvalidOperationException("no server");
        await _import.OpenAsync();
        await _import.OpenAsync(); // the authors
        _bank.Fails = new InvalidOperationException("no server");

        await _import.LoadAsync(Csv(Five("Кино")));
        Assert.Empty(_import.Topics); // nothing rather than something wrong

        await _import.LoadAsync(Csv(Five("Кино")));
        Assert.Equal((4, 1), (_import.Topics[0].Plan.New, _import.Topics[0].Plan.Existing));
    }
}
