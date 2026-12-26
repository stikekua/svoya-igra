using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.QuestionTool.Services;

namespace SvoyaIgra.QuestionTool.ViewModel;

public sealed record AuthorRow(int Id, string Name, int Questions);

public partial class AuthorsViewModel(BankState bank, IAuthorService authors, INavigator navigator, ErrorStripViewModel errors) : ScreenViewModel(errors)
{
    [ObservableProperty]
    private IReadOnlyList<AuthorRow> _authors = [];

    [ObservableProperty]
    private AuthorRow? _selected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private string _newName = "";

    public override Task OpenAsync() => RunAsync(LoadAsync);

    private async Task LoadAsync()
    {
        await bank.LoadAsync();
        var questions = bank.Questions.CountBy(q => q.AuthorId).ToDictionary();
        var selected = Selected?.Id;
        Authors = (await authors.GetAllAuthorsAsync()).Select(a => new AuthorRow(a.Id, a.Name, questions.GetValueOrDefault(a.Id)))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Selected = Authors.FirstOrDefault(a => a.Id == selected);
    }

    private bool CanCreate() => IsName(NewName);

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync() => RunAsync(async () =>
    {
        var name = NewName.Trim();
        await LoadAsync(); // somebody else may have added the name
        if (Authors.FirstOrDefault(a => SameName(a.Name, name)) is { } taken)
        {
            Selected = taken;
            Errors.Show("Автор уже есть");
            return;
        }
        var created = await authors.CreateAuthorAsync(name);
        await LoadAsync();
        Selected = Authors.FirstOrDefault(a => a.Id == created?.Id);
        NewName = "";
    });

    [RelayCommand]
    private Task OpenQuestionsAsync(AuthorRow author) => navigator.OpenAsync(Screen.Questions, new QuestionFilter(AuthorId: author.Id, AuthorName: author.Name));
}
