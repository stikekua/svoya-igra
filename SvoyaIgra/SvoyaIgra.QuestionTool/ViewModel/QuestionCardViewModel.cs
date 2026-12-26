using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <param name="Files">Their names, to recognize the folder by.</param>
public sealed record FreeFolder(string Id, string Files);

/// <summary>
/// The selected question with its files. A change builds a new folder (<see cref="QuestionMedia"/>) and switches the question to
/// it at once. Loading and changing can take a while; the user may have gone to another question by then, so everything that
/// ends late looks whether the card is still its own.
/// </summary>
public partial class QuestionCardViewModel : ObservableObject
{
    private readonly BankState _bank;
    private readonly IQuestionBankService _bankService;
    private readonly IQuestionService _questions;
    private readonly IMultimediaStore _store;
    private readonly QuestionMedia _media;
    private readonly IToolDialogs _dialogs;
    private readonly ErrorStripViewModel _errors;
    private readonly Stack<string?> _former = []; // the Ids before the changes made on this card
    private int _shown;                           // counts the questions shown

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuestion), nameof(Title), nameof(Subtitle))]
    [NotifyCanExecuteChangedFor(nameof(CopyIdCommand), nameof(UploadFolderCommand))]
    private BankQuestionDto? _question;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand), nameof(OpenFolderCommand), nameof(UploadFolderCommand), nameof(TakeFolderCommand))]
    private bool _isChanging;

    [ObservableProperty]
    private bool _areFreeFoldersOpen;

    [ObservableProperty]
    private IReadOnlyList<FreeFolder> _freeFolders = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TakeFolderCommand))]
    private FreeFolder? _selectedFolder;

    /// <summary>What is in the selected free folder.</summary>
    [ObservableProperty]
    private IReadOnlyList<ShownFile> _folderFiles = [];

    public MediaPlaceViewModel QuestionPlace { get; }
    public MediaPlaceViewModel AnswerPlace { get; }

    public bool IsS3 { get; }
    public bool HasQuestion => Question != null;
    public string Title => Question is { } q ? $"{_bank.Topics.FirstOrDefault(t => t.Id == q.TopicId)?.Name} · {BankCounts.PriceOf(q.Difficulty)}" : "";
    public string Subtitle => Question is { } q ? $"{BankCounts.TypeName(q.Type)} · {q.AuthorName}" : "";

    /// <summary>The loading that was started last.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    public QuestionCardViewModel(BankState bank, IQuestionBankService bankService, IQuestionService questions, IMultimediaStore store,
        QuestionMedia media, IToolDialogs dialogs, StoreKind storeKind, ErrorStripViewModel errors)
    {
        (_bank, _bankService, _questions, _store, _media, _dialogs, _errors) = (bank, bankService, questions, store, media, dialogs, errors);
        IsS3 = storeKind.IsS3;
        QuestionPlace = new MediaPlaceViewModel(MultimediaForEnum.Question, this, media, dialogs);
        AnswerPlace = new MediaPlaceViewModel(MultimediaForEnum.Answer, this, media, dialogs);
    }

    /// <summary>Null: no question is selected. The same question again is read again and keeps its former files.</summary>
    public Task ShowAsync(BankQuestionDto? question)
    {
        var shown = ++_shown;
        if (question?.Id != Question?.Id)
        {
            _former.Clear();
            AreFreeFoldersOpen = false;
        }
        IsChanging = false; // a change that is still running belongs to the question before
        Question = question;
        UndoCommand.NotifyCanExecuteChanged();
        QuestionPlace.Clear(question?.Type ?? QuestionType.Text);
        AnswerPlace.Clear(question?.Type ?? QuestionType.Text);
        return Loading = question == null ? Task.CompletedTask : LoadFilesAsync(question, shown);
    }

    private async Task LoadFilesAsync(BankQuestionDto question, int shown)
    {
        try
        {
            var files = await _media.ListAsync(question.MultimediaId);
            var places = await ReadPlacesAsync(question, files);
            if (shown == _shown) ShowPlaces(places);
        }
        catch (Exception e)
        {
            if (shown == _shown) _errors.Show(e);
        }
    }

    private sealed record PlaceFiles(IReadOnlyList<ShownFile> Shown, IReadOnlyList<string> NotShown);

    private void ShowPlaces(IReadOnlyDictionary<MultimediaForEnum, PlaceFiles> places)
    {
        foreach (var place in new[] { QuestionPlace, AnswerPlace }) place.Show(places[place.Place].Shown, places[place.Place].NotShown);
    }

    /// <summary>Off the thread of the window: with S3 the files are fetched here.</summary>
    private Task<Dictionary<MultimediaForEnum, PlaceFiles>> ReadPlacesAsync(BankQuestionDto question, IReadOnlyList<MediaFile> files) => Task.Run(() =>
        Enum.GetValues<MultimediaForEnum>().ToDictionary(place => place, place =>
        {
            var here = files.Where(f => f.For == place).ToList();
            var names = QuestionFiles.Shown(question.Type, place, here.Select(f => (f.Name, f.Kind)));
            return new PlaceFiles(names.Select(n => Located(question.MultimediaId!, here.First(f => f.Name == n))).ToList(),
                here.Select(f => f.Name).Except(names).ToList());
        }));

    private ShownFile Located(string id, MediaFile file) => new(file.Name,
        _store.GetMultimediaPath(id, file.For, file.Name) ?? throw new IOException($"Файл {file.Name} не читается из хранилища"), file.Kind);

    /// <param name="build">Gets the Id of the question, null if it has none, and returns the new one.</param>
    /// <returns>The question with its new files; null if nothing was changed.</returns>
    public async Task<BankQuestionDto?> ChangeAsync(Func<string?, Task<string>> build, bool isUndo = false)
    {
        if (Question is not { } question || IsChanging) return null;
        var shown = _shown;
        IsChanging = true;
        _errors.Close();
        try
        {
            var id = await build(question.MultimediaId);
            var files = await _media.ListAsync(id);
            if (await _questions.SetQuestionMultimediaIdAsync(question.Id, id) == null)
                throw new InvalidOperationException("Этого вопроса больше нет в базе");
            var changed = question with { MultimediaId = MultimediaIds.IsEmpty(id) ? null : id };
            _bank.SetMedia(changed, files);
            if (shown == _shown)
            {
                if (!isUndo) _former.Push(question.MultimediaId);
                else _former.Pop();
                Question = changed;
                var places = await ReadPlacesAsync(changed, files);
                if (shown == _shown) ShowPlaces(places);
            }
            return changed;
        }
        catch (Exception e)
        {
            _errors.Show(e);
            return null;
        }
        finally
        {
            if (shown == _shown) IsChanging = false;
        }
    }

    private bool CanChange() => !IsChanging;

    private bool CanUndo() => _former.Count > 0 && !IsChanging;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private Task UndoAsync() => ChangeAsync(_ => Task.FromResult(_former.Peek() ?? MultimediaIds.Empty), isUndo: true);

    private bool HasMedia() => Question?.MultimediaId != null;

    [RelayCommand(CanExecute = nameof(HasMedia))]
    private void CopyId() => _dialogs.CopyText(Question!.MultimediaId!);

    /// <summary>What is changed in the Explorer goes past the program, so a folder another question uses is copied first.</summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task OpenFolderAsync()
    {
        if (Question is not { } question) return;
        try
        {
            var isShared = question.MultimediaId != null && await _bankService.IsMultimediaSharedAsync(question.Id);
            if (question.MultimediaId == null || isShared)
            {
                var changed = await ChangeAsync(id => id == null ? Task.Run(_store.CreateMultimedia) : _media.CopyAsync(id));
                if (changed == null) return;
                question = changed;
            }
            var folder = await Task.Run(async () =>
            {
                await _store.PrefetchAsync([question.MultimediaId!]); // with S3 the folder is a cache: it has to have the files
                var path = _store.GetFolderPath(question.MultimediaId!)!;
                foreach (var place in Enum.GetNames<MultimediaForEnum>()) Directory.CreateDirectory(Path.Combine(path, place));
                return path;
            });
            _dialogs.OpenFolder(folder);
            if (isShared) _errors.Show("Файлы общие с другим вопросом: открыта своя копия");
        }
        catch (Exception e)
        {
            _errors.Show(e);
        }
    }

    private bool CanUpload() => HasMedia() && CanChange();

    /// <summary>Files put into the opened folder by hand, to the S3 bucket.</summary>
    [RelayCommand(CanExecute = nameof(CanUpload))]
    private async Task UploadFolderAsync()
    {
        var question = Question!;
        try
        {
            var count = await Task.Run(() => _store.UploadFolderAsync(question.MultimediaId!));
            _bank.SetMedia(question, await _media.ListAsync(question.MultimediaId));
            if (Question?.Id == question.Id) await ShowAsync(Question);
            _errors.Show($"Выгружено файлов: {count}");
        }
        catch (Exception e)
        {
            _errors.Show(e);
        }
    }

    /// <summary>Folders of the store no question uses: files prepared by hand, and those a question had before.</summary>
    [RelayCommand]
    private async Task ShowFreeFoldersAsync()
    {
        try
        {
            var used = await _bankService.GetUsedMultimediaIdsAsync();
            var folders = new System.Collections.Concurrent.ConcurrentBag<FreeFolder>();
            await Task.Run(() => Parallel.ForEachAsync(_store.GetMultimedias().Where(id => Guid.TryParse(id, out _) && !used.Contains(id.ToLowerInvariant())),
                new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (id, ct) =>
                {
                    var files = await _store.ListAsync(id, ct);
                    if (files.Count > 0) folders.Add(new FreeFolder(id, string.Join(", ", files.Select(f => f.Name).Distinct())));
                }));
            FreeFolders = folders.OrderBy(f => f.Files, StringComparer.CurrentCultureIgnoreCase).ThenBy(f => f.Id).ToList();
            SelectedFolder = null;
            AreFreeFoldersOpen = true;
            if (FreeFolders.Count == 0) _errors.Show("Свободных папок в хранилище нет");
        }
        catch (Exception e)
        {
            _errors.Show(e);
        }
    }

    [RelayCommand]
    private void CloseFreeFolders() => AreFreeFoldersOpen = false;

    partial void OnSelectedFolderChanged(FreeFolder? value)
    {
        FolderFiles = [];
        if (value != null) Loading = LoadFolderAsync(value);
    }

    private async Task LoadFolderAsync(FreeFolder folder)
    {
        try
        {
            var files = await _media.ListAsync(folder.Id);
            var located = await Task.Run(() => files.Select(f => Located(folder.Id, f)).ToList());
            if (SelectedFolder == folder) FolderFiles = located;
        }
        catch (Exception e)
        {
            _errors.Show(e);
        }
    }

    private bool CanTake() => SelectedFolder != null && !IsChanging;

    [RelayCommand(CanExecute = nameof(CanTake))]
    private async Task TakeFolderAsync()
    {
        var folder = SelectedFolder!;
        if (await ChangeAsync(_ => Task.FromResult(folder.Id)) != null) AreFreeFoldersOpen = false;
    }
}
