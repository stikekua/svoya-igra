using SvoyaIgra.Dal.Dto;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Tests;

public sealed class GamesTests
{
    private readonly FakeBank _bank = new();
    private readonly FakeGames _games = new();
    private readonly ErrorStripViewModel _errors = new();
    private readonly BankState _state;
    private readonly GamesViewModel _screen;
    private readonly PersonDto _anna, _boris, _host;

    public GamesTests()
    {
        _state = new BankState(_bank, _bank, new FakeStore(), _errors);
        _screen = _games.Screen(_state, _errors);
        (_anna, _boris, _host) = (_games.Person("Анна"), _games.Person("Борис"), _games.Person("Ведущий"));
    }

    private async Task OpenAsync(Guid game)
    {
        await _screen.OpenAsync();
        _screen.Selected = _screen.Games.Single(g => g.Session.Id == game);
        await _screen.Loading;
        Assert.Null(_errors.Text);
    }

    private BoardRow RowOf(int round, int order) => _screen.Rounds[round - 1].Rows.Single(r => r.TopicOrder == order);

    [Fact]
    public async Task Old_sessions_without_a_board_are_hidden_until_asked_for()
    {
        var question = _bank.Question("q");
        _bank.Topic("Кино", questions: question);
        var played = _games.Game("Рождество", SessionStatus.Played);
        _bank.Games.Add(new BankGameDto(played, "Рождество", DateTime.Today, true, []));
        _games.Game("Готовлю");
        _games.Game("В отъезде", isAway: true);
        _games.Game(null, SessionStatus.Played);
        _games.Game("Smoke 3");

        await _screen.OpenAsync();
        Assert.Equal(["Рождество", "Готовлю"], _screen.Games.Select(g => g.Name));

        _screen.ShowAll = true;
        Assert.Equal(["Рождество", "Готовлю", "В отъезде", "Игра 20.12.2026", "Smoke 3"], _screen.Games.Select(g => g.Name));
        Assert.Equal([false, true, false, false, true], _screen.Games.Select(g => g.CanChange));
        Assert.Contains("в отъезде", _screen.Games[2].State);
    }

    [Fact]
    public async Task A_new_game_gets_its_people()
    {
        await _screen.OpenAsync();
        _screen.NewName = " Новый год ";
        await _screen.CreateCommand.ExecuteAsync(null);
        Assert.Equal(("Новый год", "", true), (_screen.Selected!.Name, _screen.NewName, _screen.CanChange));
        Assert.Equal(["Красные", "Зелёные"], _screen.Teams.Select(t => t.Name));

        _screen.Host = _host;
        await _screen.Loading;
        _screen.TeamCount = 3;
        await _screen.Loading;
        _screen.Teams[0].Chosen = _anna;
        await _screen.Loading;
        _screen.Teams[2].Chosen = _boris;
        await _screen.Loading;

        Assert.Equal(["create ru Новый год", $"host {_host.Id}", "teams 3", $"team 0: {_anna.Id}", $"team 2: {_boris.Id}"], _games.Calls);
        Assert.Equal(_host, _screen.Host);
        Assert.All(_screen.Teams, t => Assert.Empty(t.Free)); // nobody is offered twice
        Assert.True(_screen.HasPlayers);

        await _screen.RemoveMemberCommand.ExecuteAsync(_screen.Teams[2].Members[0]);
        Assert.Equal([_boris], _screen.Teams[0].Free);
    }

    [Fact]
    public async Task What_is_chosen_while_another_choice_is_saved_is_not_lost()
    {
        var game = _games.Game("Пятница", teams: [[], []]);
        await OpenAsync(game);
        var gate = new TaskCompletionSource();
        _games.BoardWaits = gate.Task;

        _screen.Teams[0].Chosen = _anna;
        var first = _screen.Loading;
        _screen.Teams[0].Chosen = _boris; // the people are shown already, the board is not
        _screen.Host = _host;
        gate.SetResult();
        await first;
        await _screen.Loading;

        Assert.Equal([$"team 0: {_anna.Id}", $"team 0: {_anna.Id},{_boris.Id}", $"host {_host.Id}"], _games.Calls); // in the order they were made
    }

    [Fact]
    public async Task A_row_a_player_has_written_for_says_so_and_the_check_leads_to_it()
    {
        var game = _games.Game("Пятница", teams: [[_anna]]);
        _games.Row(game, 1, 0, "Море");
        _games.Boards[game] = _games.Boards[game].Select(c => c with { AuthorPlays = true }).ToList();
        _games.Found.Add(new(new CellKey(1, 0, 1), true, "x", SetupProblemKind.AuthorPlays));
        await OpenAsync(game);

        Assert.True(_screen.HasHeard && RowOf(1, 0).IsMarked);
        Assert.Equal("вопрос темы написал игрок", RowOf(1, 0).Heard);
        await _screen.CheckCommand.ExecuteAsync(null);
        await _screen.GoToCommand.ExecuteAsync(Assert.Single(_screen.Problems));
        Assert.True(_screen is { HasRow: true, HasCell: false }); // the topic is to be replaced, not a question
    }

    [Fact]
    public async Task Fewer_teams_are_confirmed_when_somebody_would_have_to_leave()
    {
        await OpenAsync(_games.Game("Пятница", teams: [[_anna], [], [_boris]]));

        _screen.TeamCount = 2;
        Assert.Empty(_games.Calls);
        Assert.Contains("Борис", _screen.Confirmation.Text);
        Assert.Equal(3, _screen.TeamCount);

        await _screen.Confirmation.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal(["teams 2"], _games.Calls);
    }

    [Fact]
    public async Task A_new_person_can_be_an_author_and_does_not_come_twice()
    {
        _bank.Author("Самат");
        await OpenAsync(_games.Game("Пятница"));

        _screen.NewPerson = "анна ";
        await _screen.CreatePersonCommand.ExecuteAsync(null);
        Assert.Contains("уже есть", _errors.Text);

        _screen.NewPerson = "Самат";
        _screen.NewPersonAuthor = _screen.FreeAuthors.Single();
        await _screen.CreatePersonCommand.ExecuteAsync(null);
        Assert.Equal(_bank.Authors[0].Id, _games.People[^1].AuthorId);
        Assert.Empty(_screen.FreeAuthors);
        Assert.Contains(_screen.Teams[0].Free, p => p.Name == "Самат");
    }

    [Fact]
    public async Task The_stock_says_what_is_missing_and_because_of_whom()
    {
        _games.Stock = new StockDto(19, 55, 16, 18, 1, 3, 3, 100, 333, [new StockWithoutDto(_boris.Id, "Борис", 30), new StockWithoutDto(_anna.Id, "Анна", 19)]);
        await OpenAsync(_games.Game("Пятница", teams: [[_anna], [_boris]]));

        Assert.Equal(("нужно 18, не хватает 2: часть тем не для всех раундов", true), (_screen.RoundStock, _screen.IsRoundShort));
        Assert.Equal(("нужно 3, не хватает 2", true), (_screen.FinalStock, _screen.IsFinalShort));
        Assert.Contains("Борис", _screen.StockRemark);

        _games.Stock = new StockDto(30, 55, 18, 18, 3, 3, 3, 100, 333, [new StockWithoutDto(_boris.Id, "Борис", 30), new StockWithoutDto(_anna.Id, "Анна", 30)]);
        await _screen.OpenAsync();
        Assert.Equal(("нужно 18, хватает", false, ""), (_screen.RoundStock, _screen.IsRoundShort, _screen.StockRemark));
    }

    [Fact]
    public async Task A_board_is_filled_for_somebody_and_not_anew_without_asking()
    {
        var game = _games.Game("Пятница");
        await OpenAsync(game);
        await _screen.FillNewCommand.ExecuteAsync(null);
        Assert.Contains("игроков", _errors.Text);
        Assert.Empty(_games.Calls);

        _screen.Teams[0].Chosen = _anna;
        await _screen.Loading;
        Assert.False(_screen.HasEmpty); // there is no board to go on with
        await _screen.FillNewCommand.ExecuteAsync(null);
        Assert.Equal("fill New", _games.Calls[^1]);
        Assert.True(_screen.HasBoard && _screen.HasEmpty && _screen.CanFillUp);
        Assert.Equal(("Несыгранного не хватило, пустых рядов: 20. Их можно добить сыгранным", false), (_errors.Text, _errors.IsError));

        await _screen.FillNewCommand.ExecuteAsync(null);
        Assert.True(_screen.Confirmation.IsOpen);
        Assert.Equal(2, _games.Calls.Count);
        await _screen.Confirmation.ConfirmCommand.ExecuteAsync(null);
        await _screen.FillEmptyCommand.ExecuteAsync(null);
        await _screen.FillWithHeardCommand.ExecuteAsync(null);
        await _screen.ReplaceHeardCommand.ExecuteAsync(null);
        Assert.Equal(["fill New", "fill New", "fill Empty", "fill EmptyWithHeard", "fill Heard"], _games.Calls[1..]);
    }

    [Fact]
    public async Task Players_who_have_heard_everything_get_a_board_too()
    {
        await OpenAsync(_games.Game("Пятница", teams: [[_anna]]));
        Assert.False(_screen.CanFillUp); // there is enough

        _games.Stock = _games.Stock with { Rows = 0, RoundFresh = 0 };
        await _screen.OpenAsync();
        Assert.Equal((false, false, true), (_screen.HasBoard, _screen.HasEmpty, _screen.CanFillUp));
    }

    [Fact]
    public async Task What_the_players_heard_is_marked_on_the_board()
    {
        var game = _games.Game("Пятница", teams: [[_anna], [_boris]]);
        _games.Row(game, 1, 0, "Море");
        _games.Row(game, 1, 1, "Кино", without: 3);
        _games.Row(game, 4, 0, "Финал");
        _games.Heard.Add(new HeardCellDto(new CellKey(1, 0, 2), [new HeardDto(new DateTime(2024, 10, 31), ["Анна", "Борис"])], false));
        await OpenAsync(game);

        Assert.Equal([6, 6, 6, 3], _screen.Rounds.Select(r => r.Rows.Count));
        Assert.Equal([false, true, false, false, false], RowOf(1, 0).Cells.Select(c => c.IsMarked));
        Assert.Equal("слышали 31.10.2024: Анна, Борис", RowOf(1, 0).Heard);
        Assert.Equal([false, false, true, false, false], RowOf(1, 1).Cells.Select(c => c.IsMarked));
        Assert.True(_screen.HasHeard && _screen.HasEmpty);
        Assert.Equal("финал", RowOf(4, 0).Cells.Single().Price);
    }

    [Fact]
    public async Task Topics_and_questions_are_replaced_in_the_place_that_is_selected()
    {
        var game = _games.Game("Пятница", teams: [[_anna]]);
        _games.Row(game, 1, 0, "Море");
        _games.Row(game, 2, 3, "Кино");
        _games.Topics.AddRange([new FreshTopicDto(5, "Свежая", TopicRounds.Any, true, [], false), new FreshTopicDto(6, "Старая", TopicRounds.Third, false, [new HeardDto(new DateTime(2024, 10, 31), ["Анна"])], false)]);
        await OpenAsync(game);

        await _screen.OpenRowCommand.ExecuteAsync(RowOf(1, 0));
        Assert.True(_screen is { HasRow: true, HasCell: false, IsRoundRow: true });
        Assert.Equal(["не играли", "для раундов 3; слышали 31.10.2024: Анна"], _screen.TopicLines.Select(t => t.Remark));
        await _screen.TakeTopicCommand.ExecuteAsync(_screen.TopicLines[0]);
        Assert.True(RowOf(1, 0).IsSelected); // the selection stays

        _screen.ChosenRow = _screen.OtherRows.Single(r => r.Name == "Раунд 2: Кино");
        await _screen.Loading;
        Assert.True(RowOf(2, 3).IsSelected && !RowOf(1, 0).IsSelected);

        await _screen.OpenCellCommand.ExecuteAsync(RowOf(2, 3).Cells[1]);
        Assert.Equal("Вопрос за 400", _screen.CellTitle);
        Assert.Equal([(false, "не играли"), (true, "на доске; слышали 31.10.2024: Анна")], _screen.QuestionLines.Select(q => (q.IsNow, q.Remark)));
        await _screen.TakeQuestionCommand.ExecuteAsync(_screen.QuestionLines[0]);

        Assert.Equal(["topic 1.0 = 5", "move 1.0 to 2.3", "question 2.3.2 = 777"], _games.Calls);
    }

    [Fact]
    public async Task A_cat_comes_and_goes_with_a_question_they_have_not_heard()
    {
        var game = _games.Game("Пятница", teams: [[_anna]]);
        _games.Row(game, 2, 0, "Море");
        await OpenAsync(game);
        await _screen.OpenCellCommand.ExecuteAsync(RowOf(2, 0).Cells[2]);

        await _screen.SetSpecialCommand.ExecuteAsync(SpecialKind.Cat);
        Assert.Equal((true, 600), (_screen.IsCat, _screen.CatPrice));
        Assert.Contains("Животные", _screen.CellRemark);
        _screen.CatPrice = 200;
        await _screen.Loading;
        await _screen.SetSpecialCommand.ExecuteAsync(SpecialKind.None);
        await _screen.SetSpecialCommand.ExecuteAsync(SpecialKind.Auction);

        Assert.Equal(["special Cat 900 600", $"special Cat {2003} 200", "special None", "question 2.0.3 = 777", "special Auction"], _games.Calls);

        _games.Cat = null;
        await _screen.SetSpecialCommand.ExecuteAsync(SpecialKind.Cat);
        Assert.Contains("Для кота нет темы", _errors.Text);
    }

    [Fact]
    public async Task Refusals_are_said_in_Russian()
    {
        var game = _games.Game("Пятница", teams: [[_anna]]);
        _games.Row(game, 1, 0, "Море");
        await OpenAsync(game);
        await _screen.OpenCellCommand.ExecuteAsync(RowOf(1, 0).Cells[0]);

        _games.Refuses = new SetupRuleException("Round 1 would have more than 2", SetupRefusal.SpecialLimit);
        await _screen.SetSpecialCommand.ExecuteAsync(SpecialKind.Auction);
        Assert.Contains("не больше двух в раунде", _errors.Text);

        _games.Refuses = new InvalidOperationException("Cell CellKey { } of session x does not exist.");
        await _screen.SetSpecialCommand.ExecuteAsync(SpecialKind.Auction);
        Assert.Contains("тем временем изменилась", _errors.Text);

        _games.Refuses = new SetupLockedException("The game has started");
        await _screen.FillEmptyCommand.ExecuteAsync(null);
        Assert.Contains("уже началась", _errors.Text);
    }

    [Fact]
    public async Task The_check_is_in_Russian_and_leads_to_the_place()
    {
        var game = _games.Game("Пятница", teams: [[_anna], []]);
        _games.Row(game, 1, 0, "Море", without: 2);
        _games.Found.AddRange([new(new CellKey(1, 0, 2), true, "x", SetupProblemKind.EmptyCell), new(new CellKey(1, 4, 1), true, "x", SetupProblemKind.MissingTopic),
            new(null, false, "x", SetupProblemKind.TeamWithoutPlayers, Team: 1), new(new CellKey(1, 0, 1), false, "x", SetupProblemKind.PlayedBefore)]);
        _games.Heard.Add(new HeardCellDto(new CellKey(1, 0, 5), [], true));
        await OpenAsync(game);

        await _screen.CheckCommand.ExecuteAsync(null);

        // That others have heard a question does not matter to those who play today.
        Assert.Equal([("Раунд 1, Море, 200: нет вопроса", true), ("Раунд 1, ряд 5: нет темы", true), ("Зелёные: нет игроков", false), ("Раунд 1, Море, 500: автор, от которого не берём", false)],
            _screen.Problems.Select(p => (p.Text, p.IsError)));
        await _screen.GoToCommand.ExecuteAsync(_screen.Problems[1]);
        Assert.Equal((4, true), (_screen.Row!.TopicOrder, _screen.Row.IsEmpty));
        await _screen.GoToCommand.ExecuteAsync(_screen.Problems[0]);
        Assert.Equal("Вопрос за 200", _screen.CellTitle);

        await _screen.FillEmptyCommand.ExecuteAsync(null);
        Assert.Equal((false, 0), (_screen.IsChecked, _screen.Problems.Count)); // that was another board
    }

    [Fact]
    public async Task The_check_says_once_what_is_the_same_for_several_prices()
    {
        var game = _games.Game("Пятница", teams: [[_anna], [_boris]]);
        _games.Row(game, 1, 0, "Море");
        _games.Row(game, 1, 1, "Кино");
        _games.Row(game, 4, 0, "Финал");
        HeardDto[] heard = [new(new DateTime(2024, 10, 31), ["Анна"])];
        _games.Heard.AddRange(Enumerable.Range(1, 5).Select(l => new HeardCellDto(new CellKey(1, 0, l), heard, false)));
        _games.Heard.AddRange([new(new CellKey(1, 1, 2), heard, false), new(new CellKey(1, 1, 4), heard, false), new(new CellKey(4, 0, 6), heard, false)]);
        await OpenAsync(game);

        await _screen.CheckCommand.ExecuteAsync(null);

        Assert.Equal(["Раунд 1, Море: слышали 31.10.2024: Анна", "Раунд 1, Кино, 200, 400: слышали 31.10.2024: Анна", "Финал, Финал: слышали 31.10.2024: Анна"], _screen.Problems.Select(p => p.Text));
        Assert.Equal([0, 0, 6], _screen.Problems.Select(p => p.Cell!.Level));
    }

    [Fact]
    public void Every_problem_has_its_Russian_words()
    {
        foreach (var kind in Enum.GetValues<SetupProblemKind>().Where(k => k != SetupProblemKind.PlayedBefore))
            Assert.DoesNotContain("English", GameWords.Problem(new SetupProblemDto(new CellKey(1, 0, 1), true, "English", kind, 0), _ => "Море", []));
        foreach (var refusal in Enum.GetValues<SetupRefusal>().Where(r => r != SetupRefusal.Other))
            Assert.DoesNotContain("English", GameWords.Refused(new SetupRuleException("English", refusal)));
    }

    [Fact]
    public async Task A_played_game_is_only_looked_at_with_all_its_rows()
    {
        var game = _games.Game("Рождество", SessionStatus.Played, teams: [[_anna]]);
        _bank.Games.Add(new BankGameDto(game, "Рождество", DateTime.Today, true, []));
        _games.Row(game, 1, 0, "Море");
        _games.Row(game, 1, 13, "Лишний ряд");
        await OpenAsync(game);

        Assert.Equal(["Море", "Лишний ряд"], _screen.Rounds[0].Rows.Select(r => r.Name));
        Assert.Equal((false, false, false), (_screen.CanChange, _screen.HasEmpty, _screen.HasHeard));
        await _screen.OpenRowCommand.ExecuteAsync(RowOf(1, 13));
        await _screen.FillNewCommand.ExecuteAsync(null);
        await _screen.Confirmation.ConfirmCommand.ExecuteAsync(null);
        _screen.Host = _host;
        await _screen.Loading;
        Assert.Empty(_games.Calls);
        Assert.Empty(_screen.TopicLines);
    }

    [Fact]
    public async Task Another_game_that_is_clicked_while_one_is_read_is_shown_in_the_end()
    {
        var (first, second) = (_games.Game("Первая", teams: [[_anna]]), _games.Game("Вторая", teams: [[_boris]]));
        _games.Row(first, 1, 0, "Первой");
        _games.Row(second, 1, 0, "Второй");
        await _screen.OpenAsync();
        var gate = new TaskCompletionSource();
        _games.BoardWaits = gate.Task;

        _screen.Selected = _screen.Games.Single(g => g.Name == "Первая");
        var reading = _screen.Loading;
        _screen.Selected = _screen.Games.Single(g => g.Name == "Вторая");
        gate.SetResult();
        await reading;
        await _screen.Loading;

        Assert.Equal(("Вторая", "Второй", "Борис"), (_screen.Selected!.Name, RowOf(1, 0).Name, _screen.Teams[0].Members.Single().Person.Name));
    }

    [Fact]
    public async Task Authors_who_are_not_wanted_are_kept_for_the_next_time()
    {
        var path = Path.Combine(Path.GetTempPath(), $"builder-{Guid.NewGuid()}", "game-builder.json");
        try
        {
            var (test, other) = (_bank.Author("test"), _bank.Author("Самат"));
            var game = _games.Game("Пятница", teams: [[_anna]]);
            var screen = _games.Screen(_state, _errors, new BuilderSettings(path));
            await screen.OpenAsync();
            screen.Selected = screen.Games.Single(g => g.Session.Id == game);
            await screen.Loading;
            Assert.Equal(["Test"], screen.Unwanted);
            Assert.Equal([test], _games.Unwanted);
            Assert.Equal(["Самат"], screen.WantedAuthors);

            await screen.CheckCommand.ExecuteAsync(null);
            Assert.True(screen.IsChecked);
            screen.ChosenUnwanted = "Самат";
            await screen.Loading;
            Assert.Equal([test, other], _games.Unwanted.Order());
            Assert.False(screen.IsChecked); // for other authors
            await screen.WantCommand.ExecuteAsync("Test");
            Assert.Equal([other], _games.Unwanted);

            Assert.Equal(["Самат"], new BuilderSettings(path).UnwantedAuthors);
            await screen.WantCommand.ExecuteAsync("Самат");
            Assert.Empty(new BuilderSettings(path).UnwantedAuthors); // nobody is a choice too, not the default again
        }
        finally
        {
            if (Directory.Exists(Path.GetDirectoryName(path))) Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }
}
