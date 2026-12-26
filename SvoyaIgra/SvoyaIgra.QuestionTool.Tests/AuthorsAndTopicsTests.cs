using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

public sealed class AuthorsAndTopicsTests
{
    private readonly FakeBank _bank = new();
    private readonly FakeNavigator _navigator = new();
    private readonly ErrorStripViewModel _errors = new();
    private readonly AuthorsViewModel _authors;
    private readonly TopicsViewModel _topics;

    public AuthorsAndTopicsTests()
    {
        var state = new BankState(_bank, _bank, new FakeStore(), _errors);
        _authors = new AuthorsViewModel(state, _bank, _navigator, _errors);
        _topics = new TopicsViewModel(state, _bank, _navigator, _errors);
    }

    [Fact]
    public async Task Authors_are_listed_with_their_question_counts()
    {
        _bank.Topic("A", questions: [_bank.Question("1", author: "Б"), _bank.Question("2", author: "Б"), _bank.Question("3", author: "а")]);
        _bank.Author("Новый");

        await _authors.OpenAsync();

        Assert.Equal([("а", 1), ("Б", 2), ("Новый", 0)], _authors.Authors.Select(a => (a.Name, a.Questions)));
    }

    [Fact]
    public async Task A_new_author_is_created_and_selected()
    {
        await _authors.OpenAsync();
        _authors.NewName = " Kuanysh ";

        await _authors.CreateCommand.ExecuteAsync(null);

        Assert.Equal("Kuanysh", Assert.Single(_authors.Authors).Name);
        Assert.Equal("Kuanysh", _authors.Selected?.Name);
        Assert.Equal("", _authors.NewName);
    }

    [Fact]
    public async Task A_taken_name_selects_the_existing_author()
    {
        _bank.Author("Kuanysh");
        await _authors.OpenAsync();
        _authors.NewName = "kuanysh";

        await _authors.CreateCommand.ExecuteAsync(null);

        Assert.Equal("Kuanysh", Assert.Single(_authors.Authors).Name);
        Assert.Equal("Kuanysh", _authors.Selected?.Name);
        Assert.Equal(("Автор уже есть", false), (_errors.Text, _errors.IsError));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public void An_empty_or_too_long_name_cannot_be_created(object name, bool can)
    {
        _authors.NewName = _topics.NewName = name as string ?? new string('я', (int)name);

        Assert.Equal((can, can), (_authors.CreateCommand.CanExecute(null), _topics.CreateCommand.CanExecute(null)));
    }

    [Fact]
    public async Task Topics_show_the_questions_of_each_level()
    {
        _bank.Topic("Кино", questions: _bank.Levels("q", 1, 1, 2, 5));
        _bank.Topic("Финал", "en", TopicDifficulty.Final, _bank.Question("f", 6));

        await _topics.OpenAsync();

        Assert.Equal([2, 1, 0, 0, 1], _topics.Topics[0].Levels);
        Assert.Equal(("ru", "раунд", 4, true), (_topics.Topics[0].Lang, _topics.Topics[0].Kind, _topics.Topics[0].Questions, _topics.Topics[0].IsIncomplete));
        Assert.Equal(("en", "финал", 1, false), (_topics.Topics[1].Lang, _topics.Topics[1].Kind, _topics.Topics[1].Questions, _topics.Topics[1].IsIncomplete));
    }

    [Fact]
    public async Task The_same_name_language_and_kind_is_not_created()
    {
        _bank.Topic("Кино");
        await _topics.OpenAsync();
        _topics.NewName = "кино";

        await _topics.CreateCommand.ExecuteAsync(null);

        Assert.Single(_bank.Topics);
        Assert.Equal("Кино", _topics.Selected?.Name);
        Assert.Equal("Тема уже есть", _errors.Text);
    }

    [Theory]
    [InlineData("en", TopicDifficulty.Round)]
    [InlineData("ru", TopicDifficulty.Final)]
    public async Task Another_language_or_kind_is_created_with_a_warning(string lang, TopicDifficulty kind)
    {
        _bank.Topic("Кино");
        await _topics.OpenAsync();
        (_topics.NewName, _topics.NewLang, _topics.NewKind) = ("Кино", lang, kind);

        await _topics.CreateCommand.ExecuteAsync(null);

        Assert.Equal((lang, kind), (_bank.Topics[1].Lang, _bank.Topics[1].Difficulty));
        Assert.Equal(_bank.Topics[1].Id, _topics.Selected?.Id);
        Assert.Contains("уже есть", _errors.Text);
    }

    [Fact]
    public async Task Opening_an_author_or_a_topic_goes_to_the_questions_with_the_filter()
    {
        var author = _bank.Author("Kuanysh");
        _bank.Topic("Кино");
        await _authors.OpenAsync();
        await _topics.OpenAsync();

        await _authors.OpenQuestionsCommand.ExecuteAsync(_authors.Authors[0]);
        await _topics.OpenQuestionsCommand.ExecuteAsync(_topics.Topics[0]);

        Assert.Equal([(Screen.Questions, new QuestionFilter(AuthorId: author, AuthorName: "Kuanysh")), (Screen.Questions, new QuestionFilter(Topic: "Кино"))], _navigator.Opened);
    }

    [Fact]
    public async Task An_error_goes_to_the_strip_and_the_screen_works_on()
    {
        _bank.Author("Kuanysh");
        _bank.Fails = new InvalidOperationException("no server");

        await _authors.OpenAsync();

        Assert.Contains("no server", _errors.Text);
        Assert.True(_errors.IsError);
        Assert.False(_authors.IsBusy);

        await _authors.OpenAsync();

        Assert.Single(_authors.Authors);
        Assert.Null(_errors.Text);
    }

    [Fact]
    public async Task The_selected_topic_is_changed()
    {
        _bank.Topic("Кино");
        _bank.Topic("Финал", kind: TopicDifficulty.Final);
        await _topics.OpenAsync();
        Assert.False(_topics.Edit.SaveCommand.CanExecute(null));

        _topics.Selected = _topics.Topics[0];
        Assert.Equal(("Кино", "ru", TopicRounds.Any, true), (_topics.Edit.Name, _topics.Edit.Lang, _topics.Edit.Rounds, _topics.Edit.HasRounds));
        Assert.False(_topics.Edit.SaveCommand.CanExecute(null)); // nothing changed
        (_topics.Edit.Name, _topics.Edit.Rounds) = (" Фильмы ", TopicRounds.SecondOrThird);
        await _topics.Edit.SaveCommand.ExecuteAsync(null);

        Assert.Equal(("Фильмы", TopicRounds.SecondOrThird), (_bank.Topics[0].Name, _bank.Topics[0].Rounds));
        Assert.Equal(("Фильмы", "2, 3"), (_topics.Selected!.Name, _topics.Selected.Rounds));
        _topics.Selected = _topics.Topics.Single(t => t.Name == "Финал");
        Assert.False(_topics.Edit.HasRounds);
        _topics.Edit.Name = "";
        Assert.False(_topics.Edit.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_refused_change_keeps_what_was_written()
    {
        _bank.Topic("Кино");
        _bank.Topic("Музыка");
        await _topics.OpenAsync();
        _topics.Selected = _topics.Topics[0];
        _topics.Edit.Name = "Музыка";

        await _topics.Edit.SaveCommand.ExecuteAsync(null);

        Assert.Contains("уже есть", _errors.Text);
        Assert.Equal("Музыка", _topics.Edit.Name);
    }

    [Fact]
    public async Task A_new_topic_has_rounds_and_a_final_has_none()
    {
        await _topics.OpenAsync();
        (_topics.NewName, _topics.NewRounds) = ("A", TopicRounds.First);
        await _topics.CreateCommand.ExecuteAsync(null);
        (_topics.NewName, _topics.NewRounds, _topics.NewKind) = ("B", TopicRounds.First, TopicDifficulty.Final);
        await _topics.CreateCommand.ExecuteAsync(null);

        Assert.Equal([TopicRounds.First, TopicRounds.Any], _bank.Topics.Select(t => t.Rounds));
    }

    [Fact]
    public async Task Topics_are_merged_after_a_confirmation()
    {
        var from = _bank.Topic("Фильмы", questions: _bank.Levels("q", 1, 2));
        var into = _bank.Topic("Кино", questions: _bank.Levels("w", 1));
        _bank.Topic("Cinema", "en");
        _bank.Topic("Финал", kind: TopicDifficulty.Final);
        await _topics.OpenAsync();
        _topics.Selected = _topics.Topics.Single(t => t.Id == from.Id);
        Assert.Equal([into.Id], _topics.Edit.MergeTargets.Select(t => t.Id));
        Assert.False(_topics.Edit.MergeCommand.CanExecute(null));

        _topics.Edit.MergeTarget = _topics.Edit.MergeTargets[0];
        _topics.Edit.MergeCommand.Execute(null);
        Assert.Contains("«Фильмы»", _topics.Edit.Confirmation.Text);
        Assert.Equal(4, _bank.Topics.Count);
        await _topics.Edit.Confirmation.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(3, _bank.Topics.Single(t => t.Id == into.Id).Questions.Count);
        Assert.Equal(into.Id, _topics.Selected?.Id);
        Assert.Equal(3, _topics.Topics.Count);
    }

    [Fact]
    public async Task Only_a_topic_and_an_author_without_questions_can_be_deleted()
    {
        _bank.Topic("Full", questions: _bank.Levels("q", 1));
        _bank.Topic("Empty");
        _bank.Author("Nobody");
        await _topics.OpenAsync();
        await _authors.OpenAsync();
        _topics.Selected = _topics.Topics[0];
        _authors.Selected = _authors.Authors[0];
        Assert.Equal(("Full", "Kuanysh"), (_topics.Selected.Name, _authors.Selected.Name));
        Assert.Equal((false, false), (_topics.Edit.DeleteCommand.CanExecute(null), _authors.DeleteCommand.CanExecute(null)));

        _topics.Selected = _topics.Topics[1];
        _authors.Selected = _authors.Authors[1];
        _topics.Edit.DeleteCommand.Execute(null);
        _authors.DeleteCommand.Execute(null);
        await _topics.Edit.Confirmation.ConfirmCommand.ExecuteAsync(null);
        await _authors.Confirmation.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal("Full", Assert.Single(_bank.Topics).Name);
        Assert.Equal("Kuanysh", Assert.Single(_bank.Authors).Name);
        Assert.Equal((1, 1), (_topics.Topics.Count, _authors.Authors.Count));
    }

    [Fact]
    public async Task An_author_is_renamed()
    {
        _bank.Author("Иван");
        await _authors.OpenAsync();
        _authors.Selected = _authors.Authors[0];
        Assert.False(_authors.SaveCommand.CanExecute(null));

        _authors.EditName = "Пётр";
        await _authors.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Пётр", _bank.Authors[0].Name);
        Assert.Equal("Пётр", _authors.Selected?.Name);
    }

    [Fact]
    public async Task Another_row_closes_the_question_about_the_last_one()
    {
        _bank.Topic("A");
        _bank.Topic("B");
        await _topics.OpenAsync();
        _topics.Selected = _topics.Topics[0];
        _topics.Edit.DeleteCommand.Execute(null);

        _topics.Selected = _topics.Topics[1];

        Assert.False(_topics.Edit.Confirmation.IsOpen);
    }

    [Fact]
    public async Task Reading_again_keeps_the_name_that_is_being_typed()
    {
        _bank.Topic("Кино");
        await _topics.OpenAsync();
        _topics.Selected = _topics.Topics[0];
        _topics.Edit.Name = "Кинофи";

        await _topics.OpenAsync();

        Assert.Equal("Кинофи", _topics.Edit.Name);
    }

    [Fact]
    public async Task A_merge_names_the_games_whose_players_wrote_a_question_of_the_other_topic()
    {
        var from = _bank.Topic("Фильмы", questions: _bank.Question("q", author: "Иван"));
        var into = _bank.Topic("Кино");
        _bank.Game("Пятница", isFinished: false);
        _bank.Games[^1] = _bank.Games[^1] with { TopicIds = [into.Id], PlayerAuthorIds = [_bank.Authors.Single(a => a.Name == "Иван").Id] };
        await _topics.OpenAsync();
        _topics.Selected = _topics.Topics.Single(t => t.Id == from.Id);
        _topics.Edit.MergeTarget = _topics.Edit.MergeTargets[0];

        _topics.Edit.MergeCommand.Execute(null);

        Assert.Contains("«Пятница»", _topics.Edit.Confirmation.Text);
    }
}
