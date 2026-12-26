using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <summary>
/// A game is put together: who plays, what of the bank they have not heard, and the board from it. The rules are those of the
/// Game's own setup (<see cref="ISessionSetupService"/>), and the session is there to be loaded as any other.
/// </summary>
public partial class GamesViewModel : ScreenViewModel
{
    private readonly ISessionSetupService _setup;
    private readonly IFreshBoardService _fresh;
    private readonly BankState _bank;
    private readonly BuilderSettings _settings;
    private IReadOnlyList<GameRow> _all = [];
    private bool _isFilling;
    private Guid? _shown;
    private Task _last = Task.CompletedTask;
    private CellKey? _wanted; // what is selected, also after the board is read again

    public GamesViewModel(ISessionSetupService setup, IFreshBoardService fresh, BankState bank, BuilderSettings settings, ErrorStripViewModel errors) : base(errors) =>
        (_setup, _fresh, _bank, _settings) = (setup, fresh, bank, settings);

    // ---- games ----

    [ObservableProperty] private IReadOnlyList<GameRow> _games = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGame), nameof(CanChange), nameof(Title))]
    private GameRow? _selected;

    /// <summary>Also those of the tests, and sessions without a name and a board, of which the old versions made many.</summary>
    [ObservableProperty] private bool _showAll;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private string _newName = "";

    [ObservableProperty] private string _newLang = Language.LangCode_Ru;

    public IReadOnlyList<string> Languages => Language.SupportedLangs;
    public bool HasGame => Selected != null;
    public bool CanChange => Selected?.CanChange == true;
    public string Title => Selected == null ? "" : $"{Selected.Name} · {Selected.State}";

    /// <summary>The reading that was started by a click in the list.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    public override Task OpenAsync() => RunAsync(async () =>
    {
        await _bank.LoadAsync();
        await ListAsync(Selected?.Session.Id);
        await ShowAsync();
    });

    private async Task ListAsync(Guid? select)
    {
        _all = (await _setup.GetSessionsAsync()).Select(s => new GameRow(s)).ToList();
        Filter(select);
    }

    private void Filter(Guid? select)
    {
        var withBoard = _bank.Games.Games.Select(g => g.Id).ToHashSet();
        _isFilling = true;
        Games = _all.Where(g => ShowAll || g.Session.Id == select || (g.CanChange && !AutomaticGames.Has(g.Session.Name)) || withBoard.Contains(g.Session.Id)).ToList();
        Selected = Games.FirstOrDefault(g => g.Session.Id == select);
        _isFilling = false;
    }

    partial void OnShowAllChanged(bool value) => Filter(Selected?.Session.Id);

    partial void OnSelectedChanged(GameRow? value)
    {
        if (_isFilling) return;
        if (!IsBusy) Loading = RunAsync(ShowSelectedAsync);
    }

    /// <summary>Another game was clicked while something ran.</summary>
    protected override void OnBusyChanged()
    {
        if (!IsBusy && _shown != Selected?.Session.Id) Loading = RunAsync(ShowSelectedAsync);
    }

    private Task ShowSelectedAsync()
    {
        _wanted = null;
        Confirmation.Cancel();
        return ShowAsync();
    }

    private bool CanCreate() => IsName(NewName);

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync() => NextAsync(async () =>
    {
        var id = await _setup.CreateSessionAsync(NewLang, NewName.Trim());
        NewName = "";
        await ListAsync(id);
        await ShowSelectedAsync();
    });

    /// <summary>After what is running: the lists save at once, and a choice in one of them while another is being saved must not be lost.</summary>
    private Task<bool> NextAsync(Func<Task> action)
    {
        var next = AfterAsync(_last);
        _last = next;
        return next;

        async Task<bool> AfterAsync(Task before)
        {
            await before; // it does not fail: its error is in the strip
            while (IsBusy) await Task.Delay(20); // a game that is being read
            return await RunAsync(action);
        }
    }

    /// <summary>All of the selected game, from the database.</summary>
    private async Task ShowAsync()
    {
        var id = _shown = Selected?.Session.Id;
        (Problems, IsChecked) = ([], false); // they were about what was shown before
        var people = await _setup.GetPeopleAsync();
        if (id != null && await _setup.GetSessionAsync(id.Value) is { } session)
        {
            var row = new GameRow(session);
            _all = _all.Select(g => g.Session.Id == id ? row : g).ToList();
            Filter(Selected?.Session.Id);
        }
        ShowPeople(people);
        ShowUnwanted();
        await ShowStockAsync();
        await ShowBoardAsync();
    }

    /// <summary>A change, and everything it may have changed. What a rule refuses is said in Russian.</summary>
    private Task<bool> ChangeAsync(Func<Guid, Task> change)
    {
        var game = Selected; // where it was asked for
        return NextAsync(() => ChangeAsync(game, change));
    }

    private async Task ChangeAsync(GameRow? game, Func<Guid, Task> change)
    {
        if (game is not { CanChange: true }) return;
        Confirmation.Cancel();
        try
        {
            await change(game.Session.Id);
        }
        catch (Exception e) when (e is InvalidOperationException and not BankRuleException or DbUpdateException)
        {
            await ShowAsync(); // it may have changed in the Game meanwhile
            throw new BankRuleException(GameWords.Refused(e));
        }
        await ShowAsync();
    }

    // ---- people ----

    [ObservableProperty] private IReadOnlyList<PersonDto> _hosts = [];
    [ObservableProperty] private IReadOnlyList<GameTeam> _teams = [];
    [ObservableProperty] private IReadOnlyList<AuthorOption> _freeAuthors = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreatePersonCommand))]
    private string _newPerson = "";

    /// <summary>The new person as an author: topics with a question of theirs are not for a game they play in.</summary>
    [ObservableProperty] private AuthorOption? _newPersonAuthor;

    public IReadOnlyList<int> TeamCounts { get; } = Enumerable.Range(SessionSetupService.MinTeams, SessionSetupService.MaxTeams - SessionSetupService.MinTeams + 1).ToList();

    private PersonDto? _host;

    public PersonDto? Host
    {
        get => _host;
        set
        {
            if (value == null || _isFilling || value.Id == _host?.Id) return; // a combo box that gets another list sets null
            Loading = ChangeAsync(id => _setup.SetHostAsync(id, value.Id));
        }
    }

    public int TeamCount
    {
        get => Teams.Count;
        set
        {
            if (value == 0 || _isFilling || value == Teams.Count) return;
            var leaving = Teams.Skip(value).SelectMany(t => t.Members).Select(m => m.Person.Name).ToList();
            if (leaving.Count == 0) Loading = ChangeAsync(id => _setup.SetTeamCountAsync(id, value));
            else
            {
                Confirmation.Ask($"Из игры уйдут: {string.Join(", ", leaving)}.", "Убрать команды", () => ChangeAsync(id => _setup.SetTeamCountAsync(id, value)));
                OnPropertyChanged(); // the list shows the old number until then
            }
        }
    }

    public bool HasPlayers => Teams.Any(t => t.Members.Count > 0);

    private void ShowPeople(IReadOnlyList<PersonDto> people)
    {
        _isFilling = true;
        var session = Selected?.Session;
        var playing = (session?.Teams ?? []).SelectMany(t => t.Members).Select(m => m.Id).ToHashSet();
        Hosts = people.Where(p => !playing.Contains(p.Id)).ToList();
        _host = session?.Host == null ? null : Hosts.FirstOrDefault(p => p.Id == session.Host.Id);
        OnPropertyChanged(nameof(Host));
        var free = Hosts.Where(p => p.Id != _host?.Id).ToList();
        Teams = (session?.Teams ?? []).Select(t => new GameTeam(t, free, (team, person) => Loading = SetMembersAsync(team.Index, now => now.Append(person.Id)))).ToList();
        OnPropertyChanged(nameof(TeamCount));
        OnPropertyChanged(nameof(HasPlayers));
        var linked = people.Select(p => p.AuthorId).ToHashSet();
        FreeAuthors = _bank.Authors.Where(a => !linked.Contains(a.Id)).Select(a => new AuthorOption(a.Id, a.Name)).ToList();
        _isFilling = false;
    }

    private Task SetMembersAsync(int team, Func<IEnumerable<int>, IEnumerable<int>> change) => ChangeAsync(async id =>
    {
        var now = (await _setup.GetSessionAsync(id))?.Teams.FirstOrDefault(t => t.Index == team) ?? throw new SetupRuleException("This team is not there any more.");
        await _setup.SetTeamMembersAsync(id, team, change(now.Members.Select(m => m.Id)).Distinct().ToList());
    });

    [RelayCommand]
    private Task RemoveMemberAsync(GameMember member) =>
        SetMembersAsync(member.Team, now => now.Where(p => p != member.Person.Id));

    private bool CanCreatePerson() => IsName(NewPerson);

    [RelayCommand(CanExecute = nameof(CanCreatePerson))]
    private Task CreatePersonAsync() => NextAsync(async () =>
    {
        if (Hosts.Concat(Teams.SelectMany(t => t.Members).Select(m => m.Person)).Any(p => SameName(p.Name, NewPerson))) throw new BankRuleException($"{NewPerson.Trim()} уже есть в списке");
        try
        {
            await _setup.CreatePersonAsync(NewPerson.Trim(), NewPersonAuthor?.Id);
        }
        catch (SetupRuleException e)
        {
            throw new BankRuleException(GameWords.Refused(e));
        }
        (NewPerson, NewPersonAuthor) = ("", null);
        ShowPeople(await _setup.GetPeopleAsync());
    });

    // ---- authors who are not wanted ----

    [ObservableProperty] private IReadOnlyList<string> _unwanted = [];
    [ObservableProperty] private IReadOnlyList<string> _wantedAuthors = [];

    private IReadOnlyCollection<int> UnwantedIds => _settings.IdsOf(_bank.Authors);

    private void ShowUnwanted()
    {
        Unwanted = _settings.UnwantedAuthors;
        WantedAuthors = _bank.Authors.Select(a => a.Name).Where(n => !Unwanted.Contains(n.Trim(), StringComparer.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Always empty: whoever is chosen goes into the list.</summary>
    public string? ChosenUnwanted
    {
        get => null;
        set
        {
            if (value != null) Loading = SetUnwantedAsync(now => now.Append(value));
        }
    }

    [RelayCommand]
    private Task WantAsync(string author) => SetUnwantedAsync(now => now.Where(a => a != author));

    private Task SetUnwantedAsync(Func<IEnumerable<string>, IEnumerable<string>> change) => NextAsync(async () =>
    {
        _settings.Set(change(_settings.UnwantedAuthors).ToList());
        await ShowAsync();
    });

    // ---- what is left for them ----

    [ObservableProperty] private StockDto? _stock;
    [ObservableProperty] private string _roundStock = "";
    [ObservableProperty] private string _finalStock = "";
    [ObservableProperty] private bool _isRoundShort;
    [ObservableProperty] private bool _isFinalShort;
    /// <summary>Who has played most, if that makes a difference.</summary>
    [ObservableProperty] private string _stockRemark = "";

    private async Task ShowStockAsync()
    {
        Stock = Selected is { } game && HasPlayers ? await _fresh.GetStockAsync(game.Session.Id, UnwantedIds) : null;
        if (Stock is not { } stock)
        {
            (RoundStock, FinalStock, StockRemark, IsRoundShort, IsFinalShort) = ("", "", "", false, false);
            return;
        }
        static string Enough(int have, int need) => have >= need ? $"нужно {need}, хватает" : $"нужно {need}, не хватает {need - have}";
        IsRoundShort = stock.Rows < stock.RowsNeeded;
        RoundStock = Enough(stock.Rows, stock.RowsNeeded) + (IsRoundShort && stock.RoundFresh > stock.Rows ? ": часть тем не для всех раундов" : "");
        IsFinalShort = stock.FinalFresh < stock.FinalNeeded;
        FinalStock = Enough(stock.FinalFresh, stock.FinalNeeded);
        StockRemark = stock.People.Count > 1 && stock.People[0] is var first && first.RoundFresh > stock.RoundFresh ? $"Сильнее всех запас сокращает {first.Name}: без этого игрока тем раунда было бы {first.RoundFresh}" : "";
    }

    // ---- the board ----

    [ObservableProperty] private IReadOnlyList<BoardRound> _rounds = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRow), nameof(IsRoundRow))]
    private BoardRow? _row;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCell), nameof(IsRoundCell), nameof(IsCat), nameof(CellTitle), nameof(CellRemark), nameof(CatPrices), nameof(CatPrice), nameof(Special))]
    private BoardCell? _cell;

    [ObservableProperty] private IReadOnlyList<TopicLine> _topicLines = [];
    [ObservableProperty] private IReadOnlyList<QuestionLine> _questionLines = [];
    [ObservableProperty] private IReadOnlyList<Option<BoardRow>> _otherRows = [];
    [ObservableProperty] private bool _hasBoard;
    /// <summary>Rows or cells without a question on a board that has some.</summary>
    [ObservableProperty] private bool _hasEmpty;
    /// <summary>Also while the board is empty, if there is not enough they have not heard: there may be nothing at all.</summary>
    [ObservableProperty] private bool _canFillUp;
    [ObservableProperty] private bool _hasHeard;

    public ConfirmationViewModel Confirmation { get; } = new();

    public bool HasRow => Row != null;
    public bool IsRoundRow => Row is { IsEmpty: false, Round: <= BoardRules.RoundsCount };
    public bool HasCell => Cell != null;
    public bool IsRoundCell => Cell is { Cell.Key.IsFinal: false };
    public bool IsCat => Cell?.Cell.Special == SpecialKind.Cat;
    public SpecialKind Special => Cell?.Cell.Special ?? SpecialKind.None;
    public string CellTitle => Cell == null ? "" : Cell.Cell.Key.IsFinal ? "Вопрос финала" : $"Вопрос за {Cell.Price}";
    public string CellRemark => Cell == null ? "" : string.Join("; ", new[] { IsCat ? $"Кот из темы «{Cell.Cell.SourceTopicName}»" : "", Cell.Heard }.Where(r => r.Length > 0));
    public IReadOnlyList<int> CatPrices => IsRoundCell ? SessionSetupService.CatPrices(Cell!.Cell.Key.Round) : [];

    public int? CatPrice
    {
        get => Cell?.Cell.CatPrice;
        set
        {
            if (value == null || _isFilling || Cell is not { Cell: { Special: SpecialKind.Cat, Question: { } question } } cell || value == cell.Cell.CatPrice) return;
            Loading = ChangeAsync(id => _setup.SetSpecialAsync(id, cell.Cell.Key, SpecialKind.Cat, question.Id, value));
        }
    }

    private async Task ShowBoardAsync()
    {
        if (Selected is not { } game)
        {
            (Rounds, Row, Cell, HasBoard, HasEmpty, CanFillUp, HasHeard) = ([], null, null, false, false, false, false);
            return;
        }
        var id = game.Session.Id;
        var heard = (await _fresh.GetHeardAsync(id, UnwantedIds)).ToDictionary(h => h.Key);
        var cells = (await _setup.GetBoardAsync(id)).ToLookup(c => (c.Key.Round, c.Key.TopicOrder), c => new BoardCell(c, heard.GetValueOrDefault(c.Key)));
        BoardRound RoundOf(int round, int rows) => new(GameWords.RoundName(round),
            // The rows it should have, and those an old game has besides.
            Enumerable.Range(0, game.CanChange ? rows : 0).Union(cells.Where(c => c.Key.Round == round).Select(c => c.Key.TopicOrder)).Order()
                .Select(order => new BoardRow(round, order, cells[(round, order)].OrderBy(c => c.Cell.Key.Level).ToList())).ToList());
        Rounds = [.. Enumerable.Range(1, BoardRules.RoundsCount).Select(r => RoundOf(r, BoardRules.TopicsPerRound)), RoundOf(BoardRules.FinalRound, game.Session.Teams.Count + 1)];
        var all = Rounds.SelectMany(r => r.Rows).ToList();
        HasBoard = all.Any(r => !r.IsEmpty);
        HasEmpty = game.CanChange && HasBoard && all.Any(r => r.IsEmpty || r.Cells.Any(c => c.Cell.Question == null));
        CanFillUp = HasEmpty || (game.CanChange && !HasBoard && (IsRoundShort || IsFinalShort));
        HasHeard = game.CanChange && all.SelectMany(r => r.Cells).Any(c => c.Heard.Length > 0);
        await SelectAsync(_wanted);
    }

    private IEnumerable<BoardRow> AllRows => Rounds.SelectMany(r => r.Rows);

    /// <summary>A row (level 0) or a cell; the choices for it are read when the game can be changed.</summary>
    private async Task SelectAsync(CellKey? key)
    {
        _wanted = key;
        foreach (var row in AllRows)
        {
            row.IsSelected = key != null && (row.Round, row.TopicOrder) == (key.Round, key.TopicOrder);
            foreach (var cell in row.Cells) cell.IsSelected = cell.Cell.Key == key;
        }
        _isFilling = true;
        Row = AllRows.FirstOrDefault(r => r.IsSelected);
        Cell = Row?.Cells.FirstOrDefault(c => c.IsSelected);
        OtherRows = !IsRoundRow || !CanChange ? [] : Rounds.Take(BoardRules.RoundsCount).SelectMany(r => r.Rows.Where(o => o != Row && o.TopicOrder < BoardRules.TopicsPerRound)
            .Select(o => new Option<BoardRow>(o, $"{r.Name}: {(o.IsEmpty ? "пустой ряд" : o.Name)}"))).ToList();
        _isFilling = false;
        (TopicLines, QuestionLines) = ([], []);
        if (Row == null || !CanChange) return;
        var id = Selected!.Session.Id;
        if (Cell == null) TopicLines = (await _fresh.GetTopicOptionsAsync(id, Row.Round, Row.TopicOrder, UnwantedIds)).Select(t => new TopicLine(t)).ToList();
        else QuestionLines = (await _fresh.GetQuestionOptionsAsync(id, Cell.Cell.Key, UnwantedIds)).Select(q => new QuestionLine(q, q.Question.Id == Cell.Cell.Question?.Id)).ToList();
    }

    [RelayCommand]
    private Task OpenRowAsync(BoardRow row) => NextAsync(() => SelectAsync(new CellKey(row.Round, row.TopicOrder, 0)));

    [RelayCommand]
    private Task OpenCellAsync(BoardCell cell) => NextAsync(() => SelectAsync(cell.Cell.Key));

    private async Task FillAsync(FreshFill fill)
    {
        if (!HasPlayers)
        {
            Errors.Show("Сначала назовите игроков: по ним видно, что они уже играли");
            return;
        }
        if (await ChangeAsync(id => _fresh.FillAsync(id, fill, UnwantedIds)) && fill is FreshFill.New or FreshFill.Empty && AllRows.Count(r => r.IsEmpty) is > 0 and var empty)
            Errors.Show($"Несыгранного не хватило, пустых рядов: {empty}. Их можно добить сыгранным");
    }

    /// <summary>The whole board anew.</summary>
    [RelayCommand]
    private Task FillNewAsync()
    {
        if (!HasBoard || !HasPlayers) return FillAsync(FreshFill.New);
        Confirmation.Ask("Доска соберётся заново: замены, коты и аукционы пропадут.", "Собрать заново", () => FillAsync(FreshFill.New));
        return Task.CompletedTask;
    }

    [RelayCommand] private Task FillEmptyAsync() => FillAsync(FreshFill.Empty);
    [RelayCommand] private Task FillWithHeardAsync() => FillAsync(FreshFill.EmptyWithHeard);
    [RelayCommand] private Task ReplaceHeardAsync() => FillAsync(FreshFill.Heard);

    [RelayCommand]
    private Task TakeTopicAsync(TopicLine line)
    {
        var row = Row!;
        return ChangeAsync(id => _fresh.ReplaceTopicAsync(id, row.Round, row.TopicOrder, line.Topic.TopicId, UnwantedIds));
    }

    [RelayCommand]
    private Task TakeQuestionAsync(QuestionLine line)
    {
        var key = Cell!.Cell.Key;
        return ChangeAsync(id => _setup.ReplaceQuestionAsync(id, key, line.Question.Question.Id));
    }

    /// <summary>Always empty: the topics change places at once.</summary>
    public Option<BoardRow>? ChosenRow
    {
        get => null;
        set
        {
            if (value == null || _isFilling || Row is not { } row) return;
            Loading = ChangeAsync(async id =>
            {
                await _setup.MoveTopicAsync(id, row.Round, row.TopicOrder, value.Value.Round, value.Value.TopicOrder);
                _wanted = new CellKey(value.Value.Round, value.Value.TopicOrder, 0); // the topic takes the selection along
            });
        }
    }

    /// <summary>None makes it a regular question; a Cat again gets another question.</summary>
    [RelayCommand]
    private Task SetSpecialAsync(SpecialKind kind)
    {
        if (Cell is not { } cell) return Task.CompletedTask;
        return ChangeAsync(async id =>
        {
            if (kind == SpecialKind.Cat)
            {
                var cat = await _fresh.GetCatQuestionAsync(id, UnwantedIds) ?? throw new BankRuleException("Для кота нет темы вне доски с вопросом, которого игроки не слышали");
                await _setup.SetSpecialAsync(id, cell.Cell.Key, kind, cat.Id, cell.Cell.CatPrice ?? BoardRules.Price(cell.Cell.Key.Round, cell.Cell.Key.Level));
                return;
            }
            await _setup.SetSpecialAsync(id, cell.Cell.Key, kind);
            // Without the Cat it has a question of its own topic again, but any.
            if (cell.Cell.Special == SpecialKind.Cat && (await _fresh.GetQuestionOptionsAsync(id, cell.Cell.Key, UnwantedIds)).FirstOrDefault() is { } best)
                await _setup.ReplaceQuestionAsync(id, cell.Cell.Key, best.Question.Id);
        });
    }

    // ---- the check ----

    [ObservableProperty] private IReadOnlyList<GameProblem> _problems = [];
    [ObservableProperty] private bool _isChecked;

    /// <summary>What keeps the board from being loaded in the Game, and what these players have heard. That others have heard something does not matter here.</summary>
    [RelayCommand]
    private Task CheckAsync() => NextAsync(async () =>
    {
        if (Selected is not { } game) return;
        await ShowAsync();
        var problems = (await _setup.CheckAsync(game.Session.Id)).Where(p => p.Kind != SetupProblemKind.PlayedBefore)
            .Select(p => new GameProblem(GameWords.Problem(p, NameOf, Teams), p.IsError,
                p.Cell != null && p.Kind is SetupProblemKind.AuthorPlays or SetupProblemKind.OtherRounds ? p.Cell! with { Level = 0 } : p.Cell)).ToList();
        problems.AddRange(AllRows.SelectMany(HeardOf));
        (Problems, IsChecked) = (problems, true);
    });

    /// <summary>One line for the prices with the same story: mostly a game had the whole topic.</summary>
    private static IEnumerable<GameProblem> HeardOf(BoardRow row) => row.Cells.Where(c => c.Heard.Length > 0 && !c.Cell.AuthorPlays).GroupBy(c => c.Heard).Select(g =>
    {
        var prices = g.Count() == row.Cells.Count ? "" : $", {string.Join(", ", g.Select(c => c.Price))}";
        return new GameProblem($"{GameWords.RoundName(row.Round)}, {row.Name}{prices}: {g.Key}", false, g.First().Cell.Key with { Level = g.Count() == 1 ? g.First().Cell.Key.Level : 0 });
    });

    private string NameOf(CellKey key) => AllRows.FirstOrDefault(r => (r.Round, r.TopicOrder) == (key.Round, key.TopicOrder)) is { IsEmpty: false } row ? row.Name : $"ряд {key.TopicOrder + 1}";

    [RelayCommand]
    private Task GoToAsync(GameProblem problem) => problem.Cell is not { } key ? Task.CompletedTask
        : NextAsync(() => SelectAsync(AllRows.SelectMany(r => r.Cells).Any(c => c.Cell.Key == key) ? key : key with { Level = 0 }));
}
