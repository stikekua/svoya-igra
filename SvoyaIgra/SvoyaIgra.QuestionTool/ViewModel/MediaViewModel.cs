using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.QuestionTool.Services;

namespace SvoyaIgra.QuestionTool.ViewModel;

public partial class MediaFolderRow(StoredFolder folder) : ObservableObject
{
    [ObservableProperty]
    private bool _isChecked;

    public string Id { get; } = folder.Id;
    public string Files { get; } = folder.Files.Count == 0 ? "пустая папка" : string.Join(", ", folder.Files.Select(f => f.Name).Distinct());
    public long Bytes { get; } = folder.Size;
    public string Size { get; } = MediaViewModel.SizeText(folder.Size);
    public DateTime Date { get; } = folder.LastModifiedUtc.ToLocalTime();
}

/// <summary>
/// The folders of the store no question uses: what questions had before their files were changed, and files prepared for later.
/// Which of them can go only the user knows, so nothing is checked beforehand.
/// </summary>
public partial class MediaViewModel(IQuestionBankService bank, IMultimediaStore store, IToolDialogs dialogs, StoreKind storeKind, ErrorStripViewModel errors)
    : ScreenViewModel(errors)
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckAllCommand))]
    private IReadOnlyList<MediaFolderRow> _folders = [];

    [ObservableProperty]
    private MediaFolderRow? _selected;

    /// <summary>What is in the selected folder.</summary>
    [ObservableProperty]
    private IReadOnlyList<ShownFile> _files = [];

    [ObservableProperty]
    private string _status = "";

    public ConfirmationViewModel Confirmation { get; } = new();

    public Task Loading { get; private set; } = Task.CompletedTask;

    private List<MediaFolderRow> Checked => Folders.Where(f => f.IsChecked).ToList();

    public string DeleteLabel => Checked.Count == 0 ? "Удалить выбранные" : $"Удалить выбранные: {Checked.Count}";

    public override Task OpenAsync() => RunAsync(LoadAsync);

    private async Task LoadAsync()
    {
        Confirmation.Cancel();
        var used = await bank.GetUsedMultimediaIdsAsync();
        var folders = await Task.Run(() => store.ListFoldersAsync());
        var before = Checked.Select(f => f.Id).ToHashSet();
        var rows = folders.Where(f => !used.Contains(f.Id)).OrderBy(f => f.LastModifiedUtc).Select(f => new MediaFolderRow(f) { IsChecked = before.Contains(f.Id) }).ToList();
        foreach (var row in rows) row.PropertyChanged += (_, _) => OnChecked();
        Selected = null;
        Folders = rows;
        Status = $"Папок: {rows.Count} · {SizeText(rows.Sum(r => r.Bytes))}";
        OnChecked();
    }

    private void OnChecked()
    {
        Confirmation.Cancel(); // it named another number
        OnPropertyChanged(nameof(DeleteLabel));
        DeleteCommand.NotifyCanExecuteChanged();
    }

    protected override void OnBusyChanged() => DeleteCommand.NotifyCanExecuteChanged();

    partial void OnSelectedChanged(MediaFolderRow? value)
    {
        Files = [];
        if (value != null) Loading = ShowFilesAsync(value);
    }

    private async Task ShowFilesAsync(MediaFolderRow row)
    {
        try
        {
            var files = await Task.Run(async () => (await store.ListAsync(row.Id)).Select(f => (f.Name, Path: store.GetMultimediaPath(row.Id, f.For, f.Name)))
                .Where(f => f.Path != null).Select(f => new ShownFile(f.Name, f.Path!, QuestionMedia.KindOf(f.Name))).ToList());
            if (Selected == row) Files = files;
        }
        catch (Exception e)
        {
            if (Selected == row) Errors.Show(e);
        }
    }

    /// <summary>In the Explorer. With S3 it is a copy on this PC, which has to have the files first.</summary>
    [RelayCommand]
    private Task OpenFolderAsync(MediaFolderRow row) => RunAsync(async () =>
    {
        if (storeKind.IsS3 && (await Task.Run(() => store.PrefetchAsync([row.Id]))).Failed is { Count: > 0 } failed)
            throw new IOException($"Файлы не получены с сервера: {string.Join("; ", failed)}");
        // The Explorer opens another folder instead of one that is gone.
        if (store.GetFolderPath(row.Id) is not { } path || !Directory.Exists(path)) throw new IOException("Папки уже нет, нажмите «Обновить»");
        dialogs.OpenFolder(path);
        if (storeKind.IsS3) Errors.Show("Это копия с сервера: то, что вы измените в папке, на сервер не попадёт");
    });

    private bool HasFolders() => Folders.Count > 0;

    /// <summary>All of them, or none if all are checked.</summary>
    [RelayCommand(CanExecute = nameof(HasFolders))]
    private void CheckAll()
    {
        var check = Folders.Any(f => !f.IsChecked);
        foreach (var folder in Folders) folder.IsChecked = check;
    }

    private bool CanDelete() => !IsBusy && Checked.Count > 0;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        var chosen = Checked;
        Confirmation.Ask($"Удалить папок: {chosen.Count} ({SizeText(chosen.Sum(f => f.Bytes))})? Их не использует ни один вопрос этой базы; другие базы и наборы, которые вы ещё не загрузили, программа не проверяет. "
            + (storeKind.IsS3 ? "Они удалятся с сервера, вернуть их будет нельзя." : "Они попадут в корзину Windows."), "Удалить", () => DeleteAsync(chosen));
    }

    private async Task DeleteAsync(List<MediaFolderRow> chosen)
    {
        var taken = 0;
        await RunAsync(async () =>
        {
            var used = await bank.GetUsedMultimediaIdsAsync(); // as it is now: a question may have got one of them back
            taken = chosen.Count(f => used.Contains(f.Id));
            Files = []; // a file that is shown or played is open
            Selected = null;
            try
            {
                foreach (var folder in chosen.Where(f => !used.Contains(f.Id)))
                {
                    if (storeKind.IsS3) await Task.Run(() => store.DeleteAsync(folder.Id));
                    else dialogs.RecycleFolder(store.GetFolderPath(folder.Id)!);
                }
            }
            finally
            {
                await LoadAsync();
            }
        });
        if (taken > 0) Errors.Show($"Не удалено папок: {taken}, их уже использует вопрос");
    }

    public static string SizeText(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} Б",
        < 1024 * 1024 => $"{bytes / 1024.0:0} КБ",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.0} МБ",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.0} ГБ",
    };
}
