using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.MultimediaProvider.Helpers;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

public sealed record ShownFile(string Name, string Path, MediaType Kind);

/// <summary>The files of the question or those of its answer on the card.</summary>
public partial class MediaPlaceViewModel(MultimediaForEnum place, QuestionCardViewModel card, IToolDialogs dialogs) : ObservableObject
{
    private QuestionType _type;
    private string _invitation = "";

    /// <summary>A question of this type has a file here.</summary>
    [ObservableProperty]
    private bool _isAvailable = true;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _hint = "";

    [ObservableProperty]
    private string _replaceLabel = "";

    /// <summary>What the game shows, in its order.</summary>
    [ObservableProperty]
    private IReadOnlyList<ShownFile> _shown = [];

    /// <summary>Files that are here too, but the game does not show them.</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _notShown = [];

    public MultimediaForEnum Place { get; } = place;

    /// <summary>Several pictures with an order.</summary>
    public bool IsSeries => QuestionFiles.MaxFiles(_type, Place) > 1;

    /// <summary>The place of another question, still without its files.</summary>
    public void Clear(QuestionType type)
    {
        _type = type;
        OnPropertyChanged(nameof(IsSeries));
        IsAvailable = QuestionFiles.MaxFiles(type, Place) > 0;
        Title = Place == MultimediaForEnum.Answer ? "Файл ответа" : IsSeries ? "Картинки вопроса" : "Файл вопроса";
        _invitation = "Перетащите сюда " + (Place == MultimediaForEnum.Answer ? "картинку, звук или видео" : QuestionFiles.QuestionKind(type) switch
        {
            MediaType.Audio => "звук",
            MediaType.Video => "видео",
            _ => IsSeries ? "картинки, до четырёх" : "картинку",
        });
        Show([], []);
        Hint = "Загружается…";
    }

    /// <summary>What is here is not known: that must not look like an empty place.</summary>
    public void Fail()
    {
        Show([], []);
        Hint = "Файлы не прочитаны";
    }

    public void Show(IReadOnlyList<ShownFile> shown, IReadOnlyList<string> notShown)
    {
        (Shown, NotShown, Hint) = (shown, notShown, _invitation);
        ReplaceLabel = IsSeries ? "Добавить" : shown.Count == 0 ? "Выбрать" : "Заменить";
    }

    /// <param name="paths">Empty when something else than files was dropped, a link for example.</param>
    public Task DropAsync(IReadOnlyList<string> paths) => card.ChangeAsync((media, id) => media.WithFilesAsync(_type, id, Place, paths));

    [RelayCommand]
    private async Task ReplaceAsync()
    {
        if (dialogs.PickFile(Title, Filter()) is { } path) await DropAsync([path]);
    }

    private bool CanMoveAhead(ShownFile? file) => IsSeries && file != null && Shown.Count > 0 && Shown[0] != file;

    [RelayCommand(CanExecute = nameof(CanMoveAhead))]
    private Task MoveAheadAsync(ShownFile file) => card.ChangeAsync((media, id) => media.WithFileAheadAsync(_type, id, Place, file.Name));

    [RelayCommand]
    private Task RemoveAsync(ShownFile file) => card.ChangeAsync((media, id) => media.WithoutFileAsync(_type, id, Place, file.Name));

    private string Filter()
    {
        var extensions = Enum.GetValues<MediaType>().Where(k => QuestionFiles.Accepts(_type, Place, k)).SelectMany(FileExtensionMediaTypeProvider.ExtensionsOf);
        return $"{Title}|{string.Join(';', extensions.Select(e => $"*{e.ToLowerInvariant()}"))}";
    }
}
