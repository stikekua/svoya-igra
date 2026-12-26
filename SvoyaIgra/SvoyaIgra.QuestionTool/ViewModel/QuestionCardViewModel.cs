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

/// <summary>A game with the question on its board.</summary>
public sealed record GameLine(string Name, string Date, string State, string People);

/// <summary>What the question said in one game; the parts the game did not change are those of the bank.</summary>
public sealed record PatchLine(string GameName, string Text, string Answer, QuestionUseDto Use);

public sealed record SimilarLine(int Id, string Place, string Text, string Answer, string Reason);

/// <param name="Files">Their names, to recognize the folder by.</param>
public sealed record FreeFolder(string Id, string Files);

/// <summary>
/// The selected question with its files. A change builds a new folder (<see cref="QuestionMedia"/>) and switches the question to
/// it at once. Loading and changing can take a while, and the user may go to another question meanwhile and come back: a change
/// belongs to its question, whatever the card shows, and of several loadings only the last one is shown.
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
    private readonly GameThemes _themes;
    private readonly DraftMedia _drafts;
    private readonly Stack<string?> _former = []; // the Ids before the changes made on this card
    private readonly HashSet<int> _changing = []; // questions whose files are being changed
    private readonly HashSet<string> _opened = []; // S3: folders opened here and not uploaded since; they are ahead of the server
    private int _loading;                         // counts the loadings
    private (int Id, QuestionType Type)? _placesOf; // what the places are laid out for

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuestion), nameof(HasDraftFiles), nameof(HasBankFiles), nameof(IsCardVisible), nameof(Title), nameof(Subtitle))]
    [NotifyCanExecuteChangedFor(nameof(CopyIdCommand), nameof(UploadFolderCommand), nameof(OpenFolderCommand), nameof(ShowFreeFoldersCommand))]
    private BankQuestionDto? _question;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoCommand), nameof(OpenFolderCommand), nameof(UploadFolderCommand), nameof(TakeFolderCommand))]
    private bool _isChanging;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCardVisible))]
    private bool _areFreeFoldersOpen;

    [ObservableProperty]
    private IReadOnlyList<FreeFolder> _freeFolders = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TakeFolderCommand))]
    private FreeFolder? _selectedFolder;

    /// <summary>What is in the selected free folder.</summary>
    [ObservableProperty]
    private IReadOnlyList<ShownFile> _folderFiles = [];

    [ObservableProperty] private IReadOnlyList<GameLine> _games = [];
    [ObservableProperty] private IReadOnlyList<PatchLine> _patches = [];
    [ObservableProperty] private IReadOnlyList<string> _notes = [];
    [ObservableProperty] private IReadOnlyList<SimilarLine> _similar = [];

    public QuestionEditViewModel Edit { get; }

    /// <summary>The user wants to write a new question into this topic.</summary>
    public event Action<int>? NewRequested;

    /// <summary>The user wants to see another question.</summary>
    public event Action<int>? OpenRequested;

    public MediaPlaceViewModel QuestionPlace { get; }
    public MediaPlaceViewModel AnswerPlace { get; }

    public bool IsS3 { get; }
    public bool HasQuestion => Question != null;
    /// <summary>The files belong to a draft: they go to the bank with it.</summary>
    public bool HasDraftFiles => Question is { } q && Edit.HasDraftFiles(q.Id);
    /// <summary>The files are those of the bank, and a change of them is stored at once.</summary>
    public bool HasBankFiles => Question != null && !HasDraftFiles;
    public bool IsCardVisible => HasQuestion && !AreFreeFoldersOpen;
    public string Title => Question is { } q ? $"{(Edit.FindTopic(q.TopicId) is { } topic ? QuestionEditViewModel.NameOf(topic) : "")} · {BankCounts.PriceOf(q.Difficulty)}" : "";
    public string Subtitle => Question is { } q ? $"{BankCounts.TypeName(q.Type)} · {q.AuthorName}" : "";

    /// <summary>The loading that was started last.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    public QuestionCardViewModel(BankState bank, IQuestionBankService bankService, IQuestionService questions, IMultimediaStore store,
        QuestionMedia media, IToolDialogs dialogs, StoreKind storeKind, QuestionEditViewModel edit, DraftMedia drafts, GameThemes themes, ErrorStripViewModel errors)
    {
        (_themes, _drafts) = (themes, drafts);
        Edit = edit;
        edit.AreBankFilesChanging = _changing.Contains;
        drafts.IsOpened = IsOpened;
        edit.FilesChanged += id =>
        {
            if (Question?.Id == id) ShowFiles();
        };
        edit.DraftChanged += id =>
        {
            // The places of a draft follow its type; those of the bank the type that is stored.
            if (Question is { } question && question.Id == id && HasDraftFiles && _placesOf?.Type != Edit.TypeOf(question)) ShowFiles();
        };
        edit.DraftProposed += () => OnPropertyChanged(nameof(Title)); // a new topic may have another name
        bank.SimilarFound += ShowFacts;
        (_bank, _bankService, _questions, _store, _media, _dialogs, _errors) = (bank, bankService, questions, store, media, dialogs, errors);
        IsS3 = storeKind.IsS3;
        QuestionPlace = new MediaPlaceViewModel(MultimediaForEnum.Question, this, dialogs);
        AnswerPlace = new MediaPlaceViewModel(MultimediaForEnum.Answer, this, dialogs);
    }

    /// <summary>Null: no question is selected. The same question again is read again and keeps its former files.</summary>
    public Task ShowAsync(BankQuestionDto? question)
    {
        if (question?.Id != Question?.Id)
        {
            _former.Clear();
            AreFreeFoldersOpen = false;
        }
        else if (question != null && question.MultimediaId != Question!.MultimediaId) _former.Push(Question.MultimediaId); // a draft brought others
        LayPlaces(question);
        Question = question;
        OnPropertyChanged(nameof(Title)); // its topic may have another name now
        Edit.Show(question);
        ShowFacts();
        UpdateIsChanging();
        return LoadAsync();
    }

    /// <summary>The files of another question, or of one that has another type now, go away at once.</summary>
    private void LayPlaces(BankQuestionDto? question)
    {
        var places = question == null ? ((int, QuestionType)?)null : (question.Id, Edit.TypeOf(question));
        if (places == _placesOf && places != null) return;
        _placesOf = places;
        QuestionPlace.Clear(places?.Item2 ?? QuestionType.Text);
        AnswerPlace.Clear(places?.Item2 ?? QuestionType.Text);
    }

    /// <summary>The draft on the card got files, lost them, or needs others.</summary>
    private void ShowFiles()
    {
        LayPlaces(Question);
        if (HasDraftFiles) AreFreeFoldersOpen = false; // they are for the files of the bank
        foreach (var name in new[] { nameof(HasDraftFiles), nameof(HasBankFiles) }) OnPropertyChanged(name);
        UpdateIsChanging();
        foreach (var command in new IRelayCommand[] { OpenFolderCommand, UploadFolderCommand, ShowFreeFoldersCommand, CopyIdCommand }) command.NotifyCanExecuteChanged();
        _ = LoadAsync();
    }

    /// <summary>What the games and the rest of the bank say about the question.</summary>
    private void ShowFacts()
    {
        if (Question is not { } question)
        {
            (Games, Patches, Notes, Similar) = ([], [], [], []);
            return;
        }
        Games = _bank.UsesOf(question.Id).Select(u => new GameLine(u.Game.Name, $"{u.Game.Date:dd.MM.yyyy}",
            u.Use.PlayedAt != null ? "сыгран" : u.Game.IsFinished ? "не дошли" : "стоит на доске", string.Join(", ", u.Game.People.Select(p => p.Name)))).ToList();
        Patches = _bank.PatchesOf(question).Select(u => new PatchLine(u.Game.Name, u.Use.TextPatch ?? question.Text, u.Use.AnswerPatch ?? question.Answer, u.Use)).ToList();
        Notes = _bank.NotesOf(question.Id).ToList();
        var others = _bank.Topics.SelectMany(t => t.Questions.Select(q => (Topic: t, Question: q))).ToDictionary(q => q.Question.Id);
        Similar = _bank.Similar.GetValueOrDefault(question.Id, []).Where(s => others.ContainsKey(s.Id)).Select(s => (Found: s, Other: others[s.Id]))
            .Select(s => new SimilarLine(s.Found.Id, $"{s.Other.Topic.Name} · {BankCounts.PriceOf(s.Other.Question.Difficulty)}", s.Other.Question.Text, s.Other.Question.Answer,
                s.Found.Reason == SimilarReason.Answer ? "тот же ответ" : "похожий текст")).ToList();
    }

    /// <summary>The text of a game into the bank: saved at once, unless something else is being written.</summary>
    [RelayCommand]
    private async Task TakePatchAsync(PatchLine patch)
    {
        var wasDirty = Edit.IsDirty;
        if (patch.Use.TextPatch is { } text) Edit.Text = text;
        if (patch.Use.AnswerPatch is { } answer) Edit.Answer = answer;
        if (wasDirty) _errors.Show("Текст из игры в полях рядом с вашими правками: проверьте и сохраните");
        else if (Edit.SaveCommand.CanExecute(null)) await Edit.SaveCommand.ExecuteAsync(null);
    }

    /// <summary>The text of the game was meant for it alone.</summary>
    [RelayCommand]
    private async Task DismissPatchAsync(PatchLine patch)
    {
        try
        {
            await _bankService.DismissPatchAsync(patch.Use.GameId, patch.Use.QuestionId);
            await _bank.LoadGamesAsync();
            ShowFacts();
        }
        catch (Exception e)
        {
            _errors.Show(e);
        }
    }

    /// <summary>What is in the fields, saved or not, as the players will see it.</summary>
    [RelayCommand]
    private void Preview()
    {
        if (Edit.Current is not { } question) return;
        _dialogs.ShowPreview(new PreviewViewModel(question, Edit.FindTopic(question.TopicId)?.Name ?? "", QuestionPlace.Shown.FirstOrDefault(), AnswerPlace.Shown.FirstOrDefault(), _themes.Load()));
    }

    [RelayCommand]
    private void NewInTopic()
    {
        if (Question is { } question) NewRequested?.Invoke(question.TopicId);
    }

    [RelayCommand]
    private void OpenSimilar(SimilarLine similar) => OpenRequested?.Invoke(similar.Id);

    private void UpdateIsChanging()
    {
        IsChanging = Question is { } question && _changing.Contains(question.Id);
        UndoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Reads the files of the question; a loading that is still running is not shown any more.</summary>
    private Task LoadAsync()
    {
        var loading = ++_loading;
        return Loading = Question is { } question ? LoadFilesAsync(question, loading) : Task.CompletedTask;
    }

    private async Task LoadFilesAsync(BankQuestionDto question, int loading)
    {
        try
        {
            var type = Edit.TypeOf(question);
            var places = !Edit.HasDraftFiles(question.Id) ? await ReadPlacesAsync(_store, type, question.MultimediaId, await ListAsync(question.MultimediaId))
                : Edit.DraftFilesOf(question.Id) is { } id ? await ReadPlacesAsync(_drafts.Store, type, id, await _drafts.Files.ListAsync(id))
                : await ReadPlacesAsync(_store, type, null, []);
            if (loading == _loading) ShowPlaces(places);
        }
        catch (Exception e)
        {
            if (loading != _loading) return;
            QuestionPlace.Fail();
            AnswerPlace.Fail();
            _errors.Show(e);
        }
    }

    private bool IsOpened(string? multimediaId) => multimediaId != null && _opened.Contains(multimediaId.ToLowerInvariant());

    /// <summary>A folder that is ahead of the server is read as it is here.</summary>
    private async Task<IReadOnlyList<MediaFile>> ListAsync(string? multimediaId)
    {
        if (!IsOpened(multimediaId)) return await _media.ListAsync(multimediaId);
        var folder = _store.GetFolderPath(multimediaId!)!;
        return Enum.GetValues<MultimediaForEnum>().Where(place => Directory.Exists(Path.Combine(folder, place.ToString())))
            .SelectMany(place => new DirectoryInfo(Path.Combine(folder, place.ToString())).GetFiles()
                .Where(f => !f.Attributes.HasFlag(FileAttributes.Hidden) && f.Extension != ".part")
                .OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => new MediaFile(place, f.Name, QuestionMedia.KindOf(f.Name)))).ToList();
    }

    private sealed record PlaceFiles(IReadOnlyList<ShownFile> Shown, IReadOnlyList<string> NotShown);

    private void ShowPlaces(IReadOnlyDictionary<MultimediaForEnum, PlaceFiles> places)
    {
        foreach (var place in new[] { QuestionPlace, AnswerPlace }) place.Show(places[place.Place].Shown, places[place.Place].NotShown);
    }

    /// <summary>Off the thread of the window: with S3 the files are fetched here.</summary>
    private Task<Dictionary<MultimediaForEnum, PlaceFiles>> ReadPlacesAsync(IMultimediaStore store, QuestionType type, string? multimediaId, IReadOnlyList<MediaFile> files)
    {
        var isOpened = store == _store && IsOpened(multimediaId);
        return Task.Run(() => Enum.GetValues<MultimediaForEnum>().ToDictionary(place => place, place =>
        {
            var here = files.Where(f => f.For == place).ToList();
            var names = QuestionFiles.Shown(type, place, here.Select(f => (f.Name, f.Kind)));
            return new PlaceFiles(names.Select(n => Located(store, multimediaId!, here.First(f => f.Name == n), isOpened)).ToList(),
                here.Select(f => f.Name).Except(names).ToList());
        }));
    }

    private static ShownFile Located(IMultimediaStore store, string id, MediaFile file, bool isOpened) => new(file.Name,
        isOpened ? Path.Combine(store.GetFolderPath(id)!, file.For.ToString(), file.Name)
            : store.GetMultimediaPath(id, file.For, file.Name) ?? throw new IOException($"Файл {file.Name} не читается из хранилища"), file.Kind);

    /// <param name="build">Gets the Id of the question, null if it has none, and returns the new one.</param>
    /// <returns>False if nothing was changed.</returns>
    public async Task<bool> ChangeAsync(Func<QuestionMedia, string?, Task<string>> build) =>
        Question is { } question && await AloneAsync(question, () => HasDraftFiles ? Edit.ChangeFilesAsync(question.Id, build) : SwitchAsync(question, id => build(_media, id)));

    /// <summary>One change of a question at a time; an exception goes to the strip.</summary>
    private async Task<bool> AloneAsync(BankQuestionDto question, Func<Task> action)
    {
        if (!_changing.Add(question.Id)) return false;
        UpdateIsChanging();
        _errors.Close();
        try
        {
            await action();
            return true;
        }
        catch (Exception e)
        {
            _errors.Show(e);
            return false;
        }
        finally
        {
            _changing.Remove(question.Id);
            UpdateIsChanging();
        }
    }

    private async Task<BankQuestionDto> SwitchAsync(BankQuestionDto question, Func<string?, Task<string>> build, bool isUndo = false)
    {
        // What was put into the opened folder by hand goes into the new one too.
        if (IsOpened(question.MultimediaId)) await UploadAsync(question.MultimediaId!);
        var id = await build(question.MultimediaId);
        var files = await _media.ListAsync(id);
        if (await _questions.SetQuestionMultimediaIdAsync(question.Id, id) == null)
            throw new InvalidOperationException("Этого вопроса больше нет в базе");
        var now = MultimediaIds.IsEmpty(id) ? null : id;
        _bank.SetMedia(question.Id, now, files);
        var changed = _bank.Find(question.Id) ?? question with { MultimediaId = now }; // with the texts saved meanwhile
        if (Question?.Id == question.Id) // also when the user has been away meanwhile
        {
            if (isUndo) _former.TryPop(out _);
            else _former.Push(question.MultimediaId);
            Question = changed;
            await LoadAsync();
        }
        return changed;
    }

    private async Task<int> UploadAsync(string multimediaId)
    {
        var count = await Task.Run(() => _store.UploadFolderAsync(multimediaId));
        _opened.Remove(multimediaId.ToLowerInvariant());
        return count;
    }

    private bool CanChange() => !IsChanging && HasBankFiles;

    private bool CanUndo() => _former.Count > 0 && CanChange();

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private Task UndoAsync()
    {
        var (question, former) = (Question!, _former.Peek() ?? MultimediaIds.Empty);
        return AloneAsync(question, async () =>
        {
            // The screen «Медиа» deletes what nobody uses, and that is what was here before.
            if (!MultimediaIds.IsEmpty(former) && (await _media.ListAsync(former)).Count == 0)
                throw new MediaRefusedException("Прежние файлы удалены, вернуть их нельзя");
            await SwitchAsync(question, _ => Task.FromResult(former), isUndo: true);
        });
    }

    private bool HasMedia() => HasBankFiles && Question?.MultimediaId != null;

    [RelayCommand(CanExecute = nameof(HasMedia))]
    private void CopyId() => _dialogs.CopyText(Question!.MultimediaId!);

    /// <summary>What is changed in the Explorer goes past the program, so a folder another question uses is copied first.</summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task OpenFolderAsync()
    {
        if (Question is not { } question) return;
        await AloneAsync(question, async () =>
        {
            var isShared = question.MultimediaId != null && await _bankService.IsMultimediaSharedAsync(question.Id);
            if (question.MultimediaId == null || isShared)
                question = await SwitchAsync(question, own => own == null ? Task.Run(_store.CreateMultimedia) : _media.CopyAsync(own));
            var (id, isOpened) = (question.MultimediaId!, IsOpened(question.MultimediaId));
            var folder = await Task.Run(async () =>
            {
                // With S3 the folder is a cache: it has to have the files, but not over those that were changed here.
                if (!isOpened && (await _store.PrefetchAsync([id])).Failed is { Count: > 0 } failed)
                    throw new IOException($"Файлы не получены с сервера: {string.Join("; ", failed)}");
                var path = _store.GetFolderPath(id)!;
                foreach (var place in Enum.GetNames<MultimediaForEnum>()) Directory.CreateDirectory(Path.Combine(path, place));
                return path;
            });
            if (IsS3) _opened.Add(id.ToLowerInvariant());
            _dialogs.OpenFolder(folder);
            if (isShared) _errors.Show("Файлы общие с другим вопросом: открыта своя копия");
            else if (IsS3) _errors.Show("Когда файлы в папке готовы, нажмите «Выгрузить папку»");
        });
    }

    private bool CanUpload() => HasMedia() && CanChange();

    /// <summary>Files put into the opened folder by hand, to the S3 bucket.</summary>
    [RelayCommand(CanExecute = nameof(CanUpload))]
    private Task UploadFolderAsync()
    {
        var question = Question!;
        return AloneAsync(question, async () =>
        {
            var count = await UploadAsync(question.MultimediaId!);
            _bank.SetMedia(question.Id, question.MultimediaId, await _media.ListAsync(question.MultimediaId));
            if (Question?.Id == question.Id) await LoadAsync();
            _errors.Show($"Выгружено файлов: {count}");
        });
    }

    /// <summary>Folders of the store no question uses: files prepared by hand, and those a question had before.</summary>
    [RelayCommand(CanExecute = nameof(HasBankFiles))]
    private async Task ShowFreeFoldersAsync()
    {
        var question = Question?.Id;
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
            if (Question?.Id != question) return; // the list would cover another question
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

    /// <summary>A closed list plays nothing and holds no file.</summary>
    partial void OnAreFreeFoldersOpenChanged(bool value)
    {
        if (!value) SelectedFolder = null;
    }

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
            var located = await Task.Run(() => files.Select(f => Located(_store, folder.Id, f, isOpened: false)).ToList());
            if (SelectedFolder == folder) FolderFiles = located;
        }
        catch (Exception e)
        {
            _errors.Show(e);
        }
    }

    private bool CanTake() => SelectedFolder != null && CanChange();

    [RelayCommand(CanExecute = nameof(CanTake))]
    private async Task TakeFolderAsync()
    {
        var folder = SelectedFolder!;
        if (await ChangeAsync((_, _) => Task.FromResult(folder.Id))) AreFreeFoldersOpen = false;
    }
}
