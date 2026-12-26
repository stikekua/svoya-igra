using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>The screen of the folders no question uses.</summary>
public sealed class MediaTests : IDisposable
{
    private readonly FakeBank _bank = new();
    private readonly TempStore _store = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly ErrorStripViewModel _errors = new();

    public void Dispose() => _store.Dispose();

    private MediaViewModel Media(bool isS3 = false) => new(_bank, _store, _dialogs, new StoreKind(isS3), _errors);

    [Fact]
    public async Task Only_folders_no_question_uses_are_listed_and_none_is_checked()
    {
        var used = _store.Folder("Question/used.jpg");
        var free = _store.Folder("Question/free.jpg", "Answer/free.mp3");
        _bank.Topic("A", questions: _bank.Question("q", type: QuestionType.Picture, media: used.ToUpperInvariant()));
        var media = Media();

        await media.OpenAsync();

        var row = Assert.Single(media.Folders);
        Assert.Equal((free, "free.jpg, free.mp3", false), (row.Id, row.Files, row.IsChecked));
        Assert.Equal("Папок: 1 · 16 Б", media.Status);
        Assert.False(media.DeleteCommand.CanExecute(null));
    }

    [Fact]
    public async Task Checked_folders_go_to_the_recycle_bin_after_a_confirmation()
    {
        var (one, two) = (_store.Folder("Question/1.jpg"), _store.Folder("Question/2.jpg"));
        var media = Media();
        await media.OpenAsync();
        media.Folders.Single(f => f.Id == one).IsChecked = true;
        Assert.Equal("Удалить выбранные: 1", media.DeleteLabel);

        media.DeleteCommand.Execute(null);
        Assert.Contains("корзин", media.Confirmation.Text);
        Assert.Empty(_dialogs.Recycled);
        await media.Confirmation.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal([one], _dialogs.Recycled);
        Assert.Equal([two], media.Folders.Select(f => f.Id));
    }

    [Fact]
    public async Task On_a_server_it_is_said_that_they_cannot_come_back()
    {
        var one = _store.Folder("Question/1.jpg");
        var media = Media(isS3: true);
        await media.OpenAsync();
        media.CheckAllCommand.Execute(null);

        media.DeleteCommand.Execute(null);
        Assert.Contains("вернуть их будет нельзя", media.Confirmation.Text);
        await media.Confirmation.ConfirmCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Recycled);
        Assert.Empty(_store.FilesOf(one));
    }

    [Fact]
    public async Task A_folder_a_question_has_taken_meanwhile_stays()
    {
        var (taken, free) = (_store.Folder("Question/1.jpg"), _store.Folder("Question/2.jpg"));
        var media = Media();
        await media.OpenAsync();
        media.CheckAllCommand.Execute(null);
        media.DeleteCommand.Execute(null);
        _bank.Topic("A", questions: _bank.Question("q", type: QuestionType.Picture, media: taken));

        await media.Confirmation.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal([free], _dialogs.Recycled);
        Assert.Contains("1", _errors.Text);
    }

    [Fact]
    public async Task A_folder_opens_in_the_Explorer_unless_it_is_gone()
    {
        var (one, two) = (_store.Folder("Question/1.jpg"), _store.Folder("Question/2.jpg"));
        var media = Media();
        await media.OpenAsync();

        await media.OpenFolderCommand.ExecuteAsync(media.Folders.Single(f => f.Id == two));
        Assert.Equal([_store.GetFolderPath(two)!], _dialogs.OpenedFolders);
        Assert.Null(_errors.Text);

        Directory.Delete(_store.GetFolderPath(one)!, recursive: true);
        await media.OpenFolderCommand.ExecuteAsync(media.Folders.Single(f => f.Id == one));
        Assert.Single(_dialogs.OpenedFolders);
        Assert.Contains("Папки уже нет", _errors.Text);
    }

    [Fact]
    public async Task A_folder_of_a_server_is_fetched_before_it_opens()
    {
        var one = _store.Folder("Question/1.jpg");
        var fetched = new List<string>();
        _store.Fetches = fetched.Add;
        var media = Media(isS3: true);
        await media.OpenAsync();

        await media.OpenFolderCommand.ExecuteAsync(media.Folders[0]);
        Assert.Equal([one], fetched);
        Assert.Equal((1, false), (_dialogs.OpenedFolders.Count, _errors.IsError));
        Assert.Contains("на сервер не попадёт", _errors.Text);

        _store.PrefetchFailures = ["1.jpg"];
        await media.OpenFolderCommand.ExecuteAsync(media.Folders[0]);
        Assert.Equal((1, true), (_dialogs.OpenedFolders.Count, _errors.IsError));
    }

    [Fact]
    public async Task The_files_of_the_selected_folder_are_shown()
    {
        _store.Folder("Question/1.jpg", "Answer/2.mp3");
        var media = Media();
        await media.OpenAsync();

        media.Selected = media.Folders[0];
        await media.Loading;

        Assert.Equal(["1.jpg", "2.mp3"], media.Files.Select(f => f.Name));
        media.CheckAllCommand.Execute(null);
        media.CheckAllCommand.Execute(null); // the second time takes the checks away
        Assert.False(media.Folders[0].IsChecked);
    }
}
