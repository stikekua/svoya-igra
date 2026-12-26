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
        var (navigator, errors, state) = (new Navigator(), new ErrorStripViewModel(), new BankState(bank));
        var authors = new AuthorsViewModel(state, bank, navigator, errors);
        var main = new MainViewModel(navigator, errors, new SummaryViewModel(errors), new QuestionsViewModel(errors),
            new TopicsViewModel(state, bank, navigator, errors), authors, new ImportViewModel(errors));
        Assert.Equal([Screen.Summary], Selected());

        await navigator.OpenAsync(Screen.Authors);

        Assert.Equal([Screen.Authors], Selected());
        Assert.Same(authors, main.Current.View);
        Assert.Single(authors.Authors); // opening a screen reads it

        IEnumerable<Screen> Selected() => main.Menu.Where(m => m.IsSelected).Select(m => m.Screen);
    }
}
