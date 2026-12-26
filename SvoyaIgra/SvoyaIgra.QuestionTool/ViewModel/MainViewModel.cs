using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FontAwesome.Sharp;
using SvoyaIgra.QuestionTool.Services;

namespace SvoyaIgra.QuestionTool.ViewModel;

public partial class MenuItemViewModel(Screen screen, string title, IconChar icon, ScreenViewModel view) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public Screen Screen { get; } = screen;
    public string Title { get; } = title;
    public IconChar Icon { get; } = icon;
    public ScreenViewModel View { get; } = view;
}

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private MenuItemViewModel _current;

    private readonly QuestionsViewModel _questions;
    private readonly SubmissionsViewModel _submissions;

    public IReadOnlyList<MenuItemViewModel> Menu { get; }

    public ErrorStripViewModel Errors { get; }

    public MainViewModel(Navigator navigator, ErrorStripViewModel errors, SummaryViewModel summary, QuestionsViewModel questions,
        TopicsViewModel topics, AuthorsViewModel authors, ImportViewModel import, MediaViewModel media, SubmissionsViewModel submissions, AgentsViewModel agents, GamesViewModel games)
    {
        Errors = errors;
        (_questions, _submissions) = (questions, submissions);
        Menu =
        [
            new(Screen.Summary, "Сводка", IconChar.Home, summary),
            new(Screen.Questions, "Вопросы", IconChar.QuestionCircle, questions),
            new(Screen.Topics, "Темы", IconChar.Folder, topics),
            new(Screen.Authors, "Авторы", IconChar.User, authors),
            new(Screen.Games, "Игры", IconChar.Trophy, games),
            new(Screen.Submissions, "На проверку", IconChar.PaperPlane, submissions),
            new(Screen.Import, "Импорт", IconChar.FileImport, import),
            new(Screen.Media, "Медиа", IconChar.PhotoFilm, media),
            new(Screen.Agents, "Агенты", IconChar.Robot, agents),
        ];
        _current = Menu[0];
        _current.IsSelected = true;
        navigator.Handler = OpenAsync;
    }

    // The other screens can be opened while one still waits for the database.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ShowAsync(MenuItemViewModel item) => OpenAsync(item.Screen, null);

    /// <summary>False the first time while a question is not saved or a correction of one from the bot would be lost.</summary>
    public bool MayClose() => _questions.MayClose() && _submissions.MayClose();

    private Task OpenAsync(Screen screen, QuestionFilter? filter)
    {
        if (filter != null) _questions.Apply(filter);
        Current = Menu.First(m => m.Screen == screen);
        foreach (var item in Menu) item.IsSelected = item == Current;
        return Current.View.OpenAsync();
    }
}
