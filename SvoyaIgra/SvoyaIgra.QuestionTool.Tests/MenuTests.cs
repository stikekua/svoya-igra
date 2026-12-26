using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool.Tests;

public sealed class MenuTests
{
    [Fact]
    public async Task The_menu_follows_the_screen_also_when_another_screen_opened_it()
    {
        var bank = new FakeBank();
        bank.Author("Kuanysh");
        var (navigator, errors, store) = (new Navigator(), new ErrorStripViewModel(), new FakeStore());
        var state = new BankState(bank, bank, store, errors);
        var authors = new AuthorsViewModel(state, bank, navigator, errors);
        var questions = new QuestionsViewModel(state, bank, bank.Card(state, store, errors), new SetExporter(store), new FakeDialogs(), errors);
        var main = new MainViewModel(navigator, errors, new SummaryViewModel(state, bank, navigator, FakeGames.NoSettings(), errors), questions,
            new TopicsViewModel(state, bank, navigator, errors), authors, new ImportViewModel(state, bank, new SetImporter(bank, store), navigator, new FakeDialogs(), errors),
            new MediaViewModel(bank, store, new FakeDialogs(), new StoreKind(false), errors),
            new SubmissionsViewModel(new FakeSubmissions(), new BotMedia(store), new QuestionMedia(store), state, bank, FakeBank.NoAdvices(), new FakeDialogs(), errors), bank.Agents(state, store, errors), new FakeGames().Screen(state, errors));
        Assert.Equal([Screen.Summary], Selected());

        await navigator.OpenAsync(Screen.Authors);

        Assert.Equal([Screen.Authors], Selected());
        Assert.Same(authors, main.Current.View);
        Assert.Single(authors.Authors); // opening a screen reads it

        await navigator.OpenAsync(Screen.Questions, new QuestionFilter(Topic: "Кино"));

        Assert.Equal("Кино", questions.Search);

        await navigator.OpenAsync(Screen.Questions, new QuestionFilter(Fresh: true));

        Assert.Equal(("", true), (questions.Search, questions.Heard!.OnlyFresh));

        var gate = new TaskCompletionSource();
        bank.BankWaits = gate.Task; // the database does not answer: the menu goes on working
        var slow = ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand<MenuItemViewModel>)main.ShowCommand).ExecuteAsync(main.Menu[0]);
        Assert.True(main.ShowCommand.CanExecute(main.Menu[4]));
        gate.SetResult();
        await slow;

        IEnumerable<Screen> Selected() => main.Menu.Where(m => m.IsSelected).Select(m => m.Screen);
    }
}
