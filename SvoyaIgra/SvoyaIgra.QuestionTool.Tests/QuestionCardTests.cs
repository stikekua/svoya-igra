using SvoyaIgra.Dal.Dto;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

public sealed class QuestionCardTests : IDisposable
{
    private readonly FakeBank _bank = new();
    private readonly TempStore _store = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly ErrorStripViewModel _errors = new();
    private readonly BankState _state;
    private readonly QuestionCardViewModel _card;
    private readonly QuestionsViewModel _questions;

    public QuestionCardTests()
    {
        _state = new BankState(_bank, _bank, _store, _errors);
        _card = new QuestionCardViewModel(_state, _bank, _bank, _store, new QuestionMedia(_store), _dialogs, new StoreKind(IsS3: true),
            new QuestionEditViewModel(_state, _bank, _errors), new GameThemes("no-theme-here.json"), _errors);
        _questions = new QuestionsViewModel(_state, _card, new SetExporter(_store), _dialogs, _errors);
    }

    public void Dispose() => _store.Dispose();

    /// <summary>The bank with these questions in one topic, the first one on the card.</summary>
    private async Task ShowAsync(params BankQuestionDto[] questions)
    {
        _bank.Topic("Кино", questions: questions);
        await _questions.OpenAsync();
        await _state.MediaCheck;
        await SelectAsync(0);
    }

    private async Task SelectAsync(int index)
    {
        _questions.Selected = _questions.Topics[0].Questions[index];
        await _card.Loading;
    }

    private QuestionNode Node(int index = 0) => _questions.Topics[0].Questions[index];

    private string? IdInBank(int index = 0) => _bank.Topics[0].Questions[index].MultimediaId;

    private BankQuestionDto Picture(params string[] files) => _bank.Question("Q", type: QuestionType.Picture, media: _store.Folder(files));

    private static string[] Names(MediaPlaceViewModel place) => place.Shown.Select(f => f.Name).ToArray();

    [Fact]
    public async Task The_card_shows_what_the_game_shows()
    {
        await ShowAsync(Picture("Question/a.mp3", "Question/b.jpg", "Question/c.jpg", "Answer/x.mp4"));

        Assert.Equal(["b.jpg"], Names(_card.QuestionPlace));
        Assert.Equal(["a.mp3", "c.jpg"], _card.QuestionPlace.NotShown);
        Assert.Equal(("x.mp4", MediaType.Video), (_card.AnswerPlace.Shown[0].Name, _card.AnswerPlace.Shown[0].Kind));
        Assert.True(File.Exists(_card.AnswerPlace.Shown[0].Path));
        Assert.Equal(("Кино · 100", "Картинка · Kuanysh"), (_card.Title, _card.Subtitle));
    }

    [Fact]
    public async Task A_text_question_has_no_place_for_a_question_file()
    {
        await ShowAsync(_bank.Question("Q"));

        Assert.False(_card.QuestionPlace.IsAvailable);
        Assert.True(_card.AnswerPlace.IsAvailable);
    }

    [Fact]
    public async Task A_dropped_file_switches_the_question_to_a_new_Id()
    {
        var question = _bank.Question("Q", type: QuestionType.Picture, media: _store.Folder("Question/a.mp3", "Answer/x.jpg"));
        await ShowAsync(question);
        Assert.True(Node().LacksMedia);

        await _card.QuestionPlace.DropAsync([_store.Source("new.PNG")]);

        Assert.Null(_errors.Text);
        Assert.NotEqual(question.MultimediaId, IdInBank());
        Assert.Equal(["Answer/x.jpg", "Question/question.png"], _store.FilesOf(IdInBank()!));
        Assert.Equal(["Answer/x.jpg", "Question/a.mp3"], _store.FilesOf(question.MultimediaId!));
        Assert.Equal(["question.png"], Names(_card.QuestionPlace));
        Assert.False(Node().LacksMedia);
        Assert.Equal(IdInBank(), Node().Question.MultimediaId);
        Assert.Empty(_state.WithoutMedia!);
        Assert.False(_card.IsChanging);
    }

    [Fact]
    public async Task A_check_that_ends_after_a_change_does_not_undo_it()
    {
        var gate = new TaskCompletionSource();
        var question = _bank.Question("Q", type: QuestionType.Picture, media: _store.Folder());
        _bank.Topic("Кино", questions: question);
        await _questions.OpenAsync();
        await _state.MediaCheck;
        await SelectAsync(0);
        _store.ListWaits[question.MultimediaId!] = gate.Task;
        await _state.LoadAsync(); // the check hangs at the old Id
        var change = _card.QuestionPlace.DropAsync([_store.Source("new.png")]);
        gate.SetResult();
        await change;
        await _state.MediaCheck;

        Assert.Empty(_state.WithoutMedia!);
    }

    [Fact]
    public async Task A_picked_file_does_the_same_and_the_dialog_offers_the_right_kind()
    {
        await ShowAsync(Picture());
        _dialogs.Picks = _store.Source("new.jpg");

        await _card.QuestionPlace.ReplaceCommand.ExecuteAsync(null);

        Assert.Equal(["question.jpg"], Names(_card.QuestionPlace));
        Assert.Contains("*.jpg", _dialogs.Filter);
        Assert.DoesNotContain("*.mp3", _dialogs.Filter);

        _dialogs.Picks = null; // cancelled
        var id = IdInBank();
        await _card.AnswerPlace.ReplaceCommand.ExecuteAsync(null);
        Assert.Contains("*.mp3", _dialogs.Filter);
        Assert.Equal(id, IdInBank());
    }

    [Fact]
    public async Task Removing_empties_the_place_and_undo_brings_everything_back_step_by_step()
    {
        await ShowAsync(Picture("Question/a.jpg"));
        var first = IdInBank();
        Assert.False(_card.UndoCommand.CanExecute(null));
        await _card.QuestionPlace.DropAsync([_store.Source("new.jpg")]);
        var second = IdInBank();

        await _card.QuestionPlace.RemoveCommand.ExecuteAsync(_card.QuestionPlace.Shown[0]);
        Assert.Null(IdInBank());
        Assert.Empty(_card.QuestionPlace.Shown);
        Assert.True(Node().LacksMedia);

        await _card.UndoCommand.ExecuteAsync(null);
        Assert.Equal(second, IdInBank());
        await _card.UndoCommand.ExecuteAsync(null);
        Assert.Equal(first, IdInBank());
        Assert.Equal(["a.jpg"], Names(_card.QuestionPlace));
        Assert.False(_card.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Files_deleted_for_good_do_not_come_back_by_undo()
    {
        var folder = _store.Folder("Question/q.jpg");
        var question = _bank.Topic("Deleted", questions: _bank.Question("q", type: QuestionType.Picture, media: folder)).Questions[0];
        await _state.LoadAsync();
        await _card.ShowAsync(_state.Find(question.Id));
        await _card.QuestionPlace.DropAsync([_store.Source("new.jpg")]);
        var now = _card.Question!.MultimediaId;
        await _store.DeleteAsync(folder); // on the screen «Медиа»

        await _card.UndoCommand.ExecuteAsync(null);

        Assert.Equal(now, _card.Question!.MultimediaId);
        Assert.Contains("удалены", _errors.Text);
    }

    [Fact]
    public async Task Undo_is_gone_after_leaving_the_card_and_stays_after_reading_again()
    {
        await ShowAsync(Picture("Question/a.jpg"), Picture("Question/b.jpg"));
        await _card.QuestionPlace.DropAsync([_store.Source("new.jpg")]);

        await _questions.OpenAsync();
        Assert.True(_card.UndoCommand.CanExecute(null));

        await SelectAsync(1);
        await SelectAsync(0);
        Assert.False(_card.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_wrong_file_changes_nothing()
    {
        await ShowAsync(Picture("Question/a.jpg"));
        var (id, folders) = (IdInBank(), _store.Folders);

        await _card.QuestionPlace.DropAsync([_store.Source("a.mp3")]);

        Assert.Contains("a.mp3", _errors.Text);
        Assert.Equal((id, folders), (IdInBank(), _store.Folders));
        Assert.False(_card.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task Several_files_a_folder_or_a_link_are_refused()
    {
        await ShowAsync(Picture("Question/a.jpg"));
        var id = IdInBank();

        await _card.QuestionPlace.DropAsync([_store.Source("1.jpg"), _store.Source("2.jpg")]);
        Assert.Equal("Перетащите один файл", _errors.Text);
        await _card.QuestionPlace.DropAsync([_store.Root]);
        Assert.StartsWith("Это не файл", _errors.Text);
        await _card.QuestionPlace.DropAsync([]);
        Assert.StartsWith("Это не файл", _errors.Text);

        Assert.Equal(id, IdInBank());
    }

    [Fact]
    public async Task If_the_database_fails_the_question_keeps_its_files()
    {
        await ShowAsync(Picture("Question/a.jpg"));
        _bank.Fails = new InvalidOperationException("no server");

        await _card.QuestionPlace.DropAsync([_store.Source("new.jpg")]);

        Assert.Contains("no server", _errors.Text);
        Assert.Equal(["a.jpg"], Names(_card.QuestionPlace));
        Assert.False(_card.IsChanging);
    }

    [Fact]
    public async Task A_late_answer_does_not_change_another_card()
    {
        var (one, two) = (Picture("Question/one.jpg"), Picture("Question/two.jpg"));
        await ShowAsync(one, two);
        await SelectAsync(1);
        var gate = new TaskCompletionSource();
        _store.ListWaits[one.MultimediaId!] = gate.Task;

        _questions.Selected = Node(0);
        var late = _card.Loading;
        Assert.Empty(_card.QuestionPlace.Shown); // the files of the last question are gone at once
        await SelectAsync(1);
        gate.SetResult();
        await late;

        Assert.Equal(["two.jpg"], Names(_card.QuestionPlace));
    }

    [Fact]
    public async Task A_change_that_ends_after_the_card_moved_on_belongs_to_its_question()
    {
        await ShowAsync(Picture("Question/one.jpg"), Picture("Question/two.jpg"));
        var (one, two) = (IdInBank(0), IdInBank(1));
        var gate = new TaskCompletionSource();
        _store.SaveWaits = gate.Task;

        var change = _card.QuestionPlace.DropAsync([_store.Source("new.png")]);
        Assert.True(_card.IsChanging);
        await SelectAsync(1);
        Assert.False(_card.IsChanging);
        gate.SetResult();
        await change;

        Assert.NotEqual(one, IdInBank(0));
        Assert.Equal(two, IdInBank(1));
        Assert.Equal(["two.jpg"], Names(_card.QuestionPlace));
        Assert.False(_card.UndoCommand.CanExecute(null));
        Assert.Equal(IdInBank(0), Node(0).Question.MultimediaId);
    }

    [Fact]
    public async Task An_own_folder_is_opened_as_it_is()
    {
        await ShowAsync(Picture("Question/a.jpg"));
        var id = IdInBank();

        await _card.OpenFolderCommand.ExecuteAsync(null);

        Assert.Equal(id, IdInBank());
        Assert.Equal([_store.GetFolderPath(id!)], _dialogs.OpenedFolders);
        Assert.True(Directory.Exists(Path.Combine(_dialogs.OpenedFolders[0], "Answer")));
    }

    [Fact]
    public async Task A_shared_folder_is_copied_before_it_is_opened()
    {
        var one = Picture("Question/a.jpg");
        await ShowAsync(one, _bank.Question("Q2", type: QuestionType.Picture, media: one.MultimediaId!.ToUpperInvariant()));

        await _card.OpenFolderCommand.ExecuteAsync(null);

        Assert.NotEqual(one.MultimediaId, IdInBank());
        Assert.Equal([_store.GetFolderPath(IdInBank()!)], _dialogs.OpenedFolders);
        Assert.Equal(["Question/a.jpg"], _store.FilesOf(IdInBank()!));
        Assert.Equal("Файлы общие с другим вопросом: открыта своя копия", _errors.Text);
    }

    [Fact]
    public async Task A_question_without_media_gets_an_empty_folder_to_fill()
    {
        await ShowAsync(_bank.Question("Q", type: QuestionType.Picture));

        await _card.OpenFolderCommand.ExecuteAsync(null);

        Assert.Equal([_store.GetFolderPath(IdInBank()!)], _dialogs.OpenedFolders);
        Assert.True(Node().LacksMedia);
    }

    [Fact]
    public async Task The_Id_is_copied_and_the_folder_uploaded()
    {
        await ShowAsync(Picture("Question/a.jpg"), _bank.Question("bare"));

        _card.CopyIdCommand.Execute(null);
        await _card.UploadFolderCommand.ExecuteAsync(null);

        Assert.Equal(IdInBank(), _dialogs.Copied);
        Assert.Equal([IdInBank()], _store.Uploaded);
        Assert.Contains("2", _errors.Text);
        await SelectAsync(1);
        Assert.False(_card.CopyIdCommand.CanExecute(null));
        Assert.False(_card.UploadFolderCommand.CanExecute(null));
    }

    [Fact]
    public async Task Free_folders_are_those_no_question_uses_and_one_can_be_taken()
    {
        var used = Picture("Question/a.jpg");
        var free = _store.Folder("Question/free.jpg", "Answer/free.mp3");
        _store.Folder(); // an empty one is of no use
        await ShowAsync(used with { MultimediaId = used.MultimediaId!.ToUpperInvariant() });

        await _card.ShowFreeFoldersCommand.ExecuteAsync(null);

        Assert.True(_card.AreFreeFoldersOpen);
        var folder = Assert.Single(_card.FreeFolders);
        Assert.Equal((free, "free.jpg, free.mp3"), (folder.Id, folder.Files));
        _card.SelectedFolder = folder;
        await _card.Loading;
        Assert.Equal(["free.jpg", "free.mp3"], _card.FolderFiles.Select(f => f.Name));

        await _card.TakeFolderCommand.ExecuteAsync(null);

        Assert.Equal(free, IdInBank());
        Assert.False(_card.AreFreeFoldersOpen);
        Assert.Equal(["free.jpg"], Names(_card.QuestionPlace));
        Assert.True(_card.UndoCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_series_grows_and_loses_one_picture()
    {
        await ShowAsync(_bank.Question("Q", type: QuestionType.PictureSeries, media: _store.Folder("Question/question-1.jpg")));
        Assert.Equal("Добавить", _card.QuestionPlace.ReplaceLabel);

        await _card.QuestionPlace.DropAsync([_store.Source("2.jpg"), _store.Source("3.png")]);
        Assert.Equal(["question-1.jpg", "question-2.jpg", "question-3.png"], Names(_card.QuestionPlace));

        await _card.QuestionPlace.RemoveCommand.ExecuteAsync(_card.QuestionPlace.Shown[0]);
        Assert.Equal(["question-1.jpg", "question-2.png"], Names(_card.QuestionPlace));
    }

    [Fact]
    public async Task Coming_back_while_a_change_runs_shows_its_result_and_builds_on_it()
    {
        await ShowAsync(Picture("Question/one.jpg", "Answer/x.jpg"), Picture("Question/two.jpg"));
        var first = IdInBank();
        var gate = new TaskCompletionSource();
        _store.SaveWaits = gate.Task;

        var change = _card.QuestionPlace.DropAsync([_store.Source("new.png")]);
        await SelectAsync(1);
        await SelectAsync(0);
        Assert.True(_card.IsChanging); // still the change of this question
        gate.SetResult();
        await change;
        await _card.Loading;

        Assert.False(_card.IsChanging);
        Assert.Equal(["question.png"], Names(_card.QuestionPlace));
        await _card.AnswerPlace.DropAsync([_store.Source("answer.mp3")]);
        Assert.Equal(["Answer/answer.mp3", "Question/question.png"], _store.FilesOf(IdInBank()!));
        await _card.UndoCommand.ExecuteAsync(null);
        await _card.UndoCommand.ExecuteAsync(null);
        Assert.Equal(first, IdInBank());
    }

    [Fact]
    public async Task A_change_that_ends_while_the_bank_is_read_is_not_lost()
    {
        await ShowAsync(Picture("Question/one.jpg"));
        var gate = new TaskCompletionSource();
        _bank.BankWaits = gate.Task;

        var refresh = _questions.OpenAsync();
        await _card.QuestionPlace.DropAsync([_store.Source("new.png")]);
        gate.SetResult();
        await refresh;
        await _card.Loading;

        Assert.Equal(IdInBank(), Node().Question.MultimediaId);
        Assert.Equal(["question.png"], Names(_card.QuestionPlace));
    }

    [Fact]
    public async Task Leaving_while_an_undo_runs_is_no_error()
    {
        await ShowAsync(Picture("Question/one.jpg"), Picture("Question/two.jpg"));
        var first = IdInBank();
        await _card.QuestionPlace.DropAsync([_store.Source("new.png")]);
        var gate = new TaskCompletionSource();
        _store.ListWaits[first!] = gate.Task;

        var undo = _card.UndoCommand.ExecuteAsync(null);
        await SelectAsync(1);
        _questions.Selected = Node(0);
        gate.SetResult();
        await undo;
        await _card.Loading;

        Assert.Null(_errors.Text);
        Assert.Equal(first, IdInBank());
        Assert.Equal(["one.jpg"], Names(_card.QuestionPlace));
    }

    [Fact]
    public async Task A_slow_loading_does_not_hide_the_result_of_a_change()
    {
        await ShowAsync(Picture("Question/two.jpg"), Picture("Question/one.jpg"));
        var gate = new TaskCompletionSource();
        var fetching = new TaskCompletionSource();
        _store.Fetches = id =>
        {
            if (id != IdInBank(1) || fetching.Task.IsCompleted) return;
            fetching.SetResult();
            gate.Task.Wait();
        };
        _questions.Selected = Node(1);
        var loading = _card.Loading;
        await fetching.Task;

        await _card.QuestionPlace.DropAsync([_store.Source("new.png")]);
        gate.SetResult();
        await loading;

        Assert.Equal(["question.png"], Names(_card.QuestionPlace));
    }

    [Fact]
    public async Task A_place_says_that_it_is_loading_or_could_not_be_read()
    {
        var one = Picture("Question/one.jpg");
        var gate = new TaskCompletionSource();
        await ShowAsync(Picture("Question/two.jpg"), one);
        _store.ListWaits[one.MultimediaId!] = gate.Task;

        _questions.Selected = Node(1);
        Assert.Equal("Загружается…", _card.QuestionPlace.Hint);
        gate.SetException(new IOException("no server"));
        await _card.Loading;

        Assert.Equal("Файлы не прочитаны", _card.QuestionPlace.Hint);
        await SelectAsync(0);
        await _card.AnswerPlace.DropAsync([]);
        Assert.StartsWith("Перетащите", _card.AnswerPlace.Hint);
    }

    [Fact]
    public async Task Opening_a_folder_belongs_to_the_question_it_was_asked_for()
    {
        await ShowAsync(_bank.Question("bare", type: QuestionType.Picture), Picture("Question/two.jpg"));
        var gate = new TaskCompletionSource();
        _bank.SharedWaits = gate.Task;
        await SelectAsync(1);
        var two = IdInBank(1);
        var shared = Picture();
        _bank.Topic("Другая", questions: shared with { MultimediaId = two });

        var open = _card.OpenFolderCommand.ExecuteAsync(null);
        await SelectAsync(0);
        gate.SetResult();
        await open;

        Assert.Null(IdInBank(0));
        Assert.NotEqual(two, IdInBank(1));
        Assert.Equal([_store.GetFolderPath(IdInBank(1)!)], _dialogs.OpenedFolders);
    }

    [Fact]
    public async Task Free_folders_do_not_open_over_another_question_and_leave_nothing_behind()
    {
        _store.Folder("Question/free.mp3");
        await ShowAsync(Picture("Question/one.jpg"), Picture("Question/two.jpg"));
        await _card.ShowFreeFoldersCommand.ExecuteAsync(null);
        _card.SelectedFolder = _card.FreeFolders[0];
        await _card.Loading;
        Assert.NotEmpty(_card.FolderFiles);

        _card.CloseFreeFoldersCommand.Execute(null);
        Assert.Empty(_card.FolderFiles);

        var gate = new TaskCompletionSource();
        _store.ListWaits[_card.FreeFolders[0].Id] = gate.Task;
        var show = _card.ShowFreeFoldersCommand.ExecuteAsync(null);
        await SelectAsync(1);
        gate.SetResult();
        await show;
        Assert.False(_card.AreFreeFoldersOpen);
    }

    [Fact]
    public async Task What_was_edited_in_the_opened_folder_is_not_fetched_over_and_goes_into_the_next_change()
    {
        await ShowAsync(Picture("Question/a.jpg", "Answer/x.jpg"));
        var id = IdInBank()!;
        await _card.OpenFolderCommand.ExecuteAsync(null);
        var edited = Path.Combine(_store.GetFolderPath(id)!, "Answer", "x.jpg");
        File.WriteAllText(edited, "edited");
        File.WriteAllText(Path.Combine(_store.GetFolderPath(id)!, "Question", "b.txt"), "by hand");
        _store.Fetches = i => { if (i == id && !_store.Uploaded.Contains(id)) File.WriteAllText(edited, "server"); };

        await _questions.OpenAsync();
        await _card.Loading;
        await _card.OpenFolderCommand.ExecuteAsync(null);
        Assert.Equal("edited", File.ReadAllText(edited));
        Assert.Equal(["b.txt"], _card.QuestionPlace.NotShown); // the folder as it is, not the list of the server

        await _card.QuestionPlace.DropAsync([_store.Source("new.jpg")]);

        Assert.Equal([id], _store.Uploaded);
        Assert.Equal("edited", File.ReadAllText(Path.Combine(_store.GetFolderPath(IdInBank()!)!, "Answer", "x.jpg")));
    }

    [Fact]
    public async Task A_folder_that_could_not_be_fetched_is_not_opened()
    {
        await ShowAsync(Picture("Question/a.jpg"));
        _store.PrefetchFailures = ["a.jpg: no server"];

        await _card.OpenFolderCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.OpenedFolders);
        Assert.Contains("no server", _errors.Text);
    }

    [Fact]
    public async Task A_picture_of_a_series_can_be_put_ahead()
    {
        await ShowAsync(_bank.Question("Q", type: QuestionType.PictureSeries, media: _store.Folder("Question/question-1.jpg", "Question/question-2.png")));
        var place = _card.QuestionPlace;
        Assert.False(place.MoveAheadCommand.CanExecute(place.Shown[0]));
        Assert.True(place.IsSeries);

        await place.MoveAheadCommand.ExecuteAsync(place.Shown[1]);

        Assert.Equal(["question-1.png", "question-2.jpg"], Names(place));
    }
}
