using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>Prepared games in memory: what the screen reads and what it asked to be changed. The rules are tested with the services.</summary>
public sealed class FakeGames : ISessionSetupService, IFreshBoardService
{
    public List<SessionSummaryDto> Sessions { get; } = [];
    public List<PersonDto> People { get; } = [];
    public Dictionary<Guid, List<BoardCellDto>> Boards { get; } = [];
    public List<HeardCellDto> Heard { get; } = [];
    public List<SetupProblemDto> Found { get; } = [];
    public List<FreshTopicDto> Topics { get; } = [];
    public StockDto Stock { get; set; } = new(20, 55, 18, 18, 3, 3, 3, 120, 333, []);
    public QuestionDto? Cat { get; set; } = new() { Id = 900, TopicId = 90, Text = "Кот?", Answer = "Кот" };

    /// <summary>What was asked for, in words.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>The unwanted authors of the last call.</summary>
    public IReadOnlyCollection<int> Unwanted { get; private set; } = [];

    /// <summary>The next change is refused.</summary>
    public Exception? Refuses { get; set; }

    /// <summary>Reading a board waits for it.</summary>
    public Task BoardWaits { get; set; } = Task.CompletedTask;

    public GamesViewModel Screen(BankState state, ErrorStripViewModel errors, BuilderSettings? settings = null) => new(this, this, state, settings ?? NoSettings(), errors);

    public static BuilderSettings NoSettings() => new(Path.Combine(Path.GetTempPath(), $"builder-{Guid.NewGuid()}.json"));

    public PersonDto Person(string name, int? authorId = null)
    {
        People.Add(new PersonDto(People.Count + 1, name, authorId, null));
        return People[^1];
    }

    public Guid Game(string? name, SessionStatus status = SessionStatus.Prepared, PersonDto? host = null, bool isAway = false, params PersonDto[][] teams)
    {
        var id = Guid.NewGuid();
        var names = new[] { "Red", "Green", "Blue", "Yellow" };
        Sessions.Add(new SessionSummaryDto(id, new DateTime(2026, 12, 20), name, "ru", status, host,
            Enumerable.Range(0, Math.Max(2, teams.Length)).Select(i => new TeamDto(i, names[i], teams.ElementAtOrDefault(i) ?? [])).ToList(), isAway ? Guid.NewGuid() : null));
        Boards[id] = [];
        return id;
    }

    /// <summary>A full row, or an empty question at some level.</summary>
    public void Row(Guid game, int round, int order, string name, int? without = null)
    {
        foreach (var level in round == BoardRules.FinalRound ? [6] : Enumerable.Range(1, 5))
        {
            var id = round * 1000 + order * 10 + level;
            Boards[game].Add(new BoardCellDto(new CellKey(round, order, level), round * 100 + order, name, level == without ? null : new QuestionDto { Id = id, TopicId = round * 100 + order, Text = $"Вопрос {id}", Answer = $"Ответ {id}" },
                "Kuanysh", null, SpecialKind.None, null, null, null, false, null, false, []));
        }
    }

    private void Change(Guid game, string call)
    {
        if (Refuses is { } e)
        {
            Refuses = null;
            throw e;
        }
        Calls.Add(call);
    }

    private void Put(Guid id, Func<SessionSummaryDto, SessionSummaryDto> change)
    {
        var i = Sessions.FindIndex(s => s.Id == id);
        Sessions[i] = change(Sessions[i]);
    }

    public Task<IReadOnlyList<SessionSummaryDto>> GetSessionsAsync() => Task.FromResult<IReadOnlyList<SessionSummaryDto>>(Sessions.ToList());
    public Task<SessionSummaryDto?> GetSessionAsync(Guid sessionId) => Task.FromResult(Sessions.Find(s => s.Id == sessionId));

    public Task<Guid> CreateSessionAsync(string lang, string? name)
    {
        Calls.Add($"create {lang} {name}");
        return Task.FromResult(Game(name));
    }

    public Task<IReadOnlyList<PersonDto>> GetPeopleAsync() => Task.FromResult<IReadOnlyList<PersonDto>>(People.OrderBy(p => p.Name).ToList());

    public Task<PersonDto> CreatePersonAsync(string name, int? authorId) => Task.FromResult(Person(name, authorId));

    public Task SetHostAsync(Guid sessionId, int? personId)
    {
        Change(sessionId, $"host {personId}");
        Put(sessionId, s => s with { Host = People.Find(p => p.Id == personId) });
        return Task.CompletedTask;
    }

    public Task SetTeamMembersAsync(Guid sessionId, int index, IReadOnlyList<int> personIds)
    {
        Change(sessionId, $"team {index}: {string.Join(",", personIds)}");
        Put(sessionId, s => s with { Teams = s.Teams.Select(t => t.Index == index ? t with { Members = personIds.Select(i => People.Single(p => p.Id == i)).ToList() } : t).ToList() });
        return Task.CompletedTask;
    }

    public Task SetTeamCountAsync(Guid sessionId, int count)
    {
        Change(sessionId, $"teams {count}");
        Put(sessionId, s => s with { Teams = Enumerable.Range(0, count).Select(i => s.Teams.ElementAtOrDefault(i) ?? new TeamDto(i, "Blue", [])).ToList() });
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<BoardCellDto>> GetBoardAsync(Guid sessionId)
    {
        await BoardWaits;
        return Boards[sessionId].ToList();
    }

    public Task ReplaceQuestionAsync(Guid sessionId, CellKey cell, int questionId)
    {
        Change(sessionId, $"question {cell.Round}.{cell.TopicOrder}.{cell.Level} = {questionId}");
        return Task.CompletedTask;
    }

    public Task MoveTopicAsync(Guid sessionId, int round, int topicOrder, int toRound, int toTopicOrder)
    {
        Change(sessionId, $"move {round}.{topicOrder} to {toRound}.{toTopicOrder}");
        return Task.CompletedTask;
    }

    public Task SetSpecialAsync(Guid sessionId, CellKey cell, SpecialKind special, int? catQuestionId = null, int? catPrice = null)
    {
        Change(sessionId, $"special {special} {catQuestionId} {catPrice}".Trim());
        var i = Boards[sessionId].FindIndex(c => c.Key == cell);
        Boards[sessionId][i] = Boards[sessionId][i] with { Special = special, CatPrice = catPrice, SourceTopicName = special == SpecialKind.Cat ? "Животные" : null };
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SetupProblemDto>> CheckAsync(Guid sessionId) => Task.FromResult<IReadOnlyList<SetupProblemDto>>(Found.ToList());

    public Task<StockDto> GetStockAsync(Guid sessionId, IReadOnlyCollection<int> unwantedAuthors)
    {
        Unwanted = unwantedAuthors;
        return Task.FromResult(Stock);
    }

    public Task FillAsync(Guid sessionId, FreshFill fill, IReadOnlyCollection<int> unwantedAuthors)
    {
        Change(sessionId, $"fill {fill}");
        if (Boards[sessionId].Count == 0) Row(sessionId, 1, 0, "Море");
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<HeardCellDto>> GetHeardAsync(Guid sessionId, IReadOnlyCollection<int> unwantedAuthors) => Task.FromResult<IReadOnlyList<HeardCellDto>>(Heard.ToList());

    public Task<IReadOnlyList<FreshTopicDto>> GetTopicOptionsAsync(Guid sessionId, int round, int topicOrder, IReadOnlyCollection<int> unwantedAuthors) =>
        Task.FromResult<IReadOnlyList<FreshTopicDto>>(Topics.ToList());

    public Task ReplaceTopicAsync(Guid sessionId, int round, int topicOrder, int topicId, IReadOnlyCollection<int> unwantedAuthors)
    {
        Change(sessionId, $"topic {round}.{topicOrder} = {topicId}");
        return Task.CompletedTask;
    }

    /// <summary>The one on the board, heard, after one that is not.</summary>
    public Task<IReadOnlyList<FreshQuestionDto>> GetQuestionOptionsAsync(Guid sessionId, CellKey cell, IReadOnlyCollection<int> unwantedAuthors) => Task.FromResult<IReadOnlyList<FreshQuestionDto>>(
    [
        new(new QuestionDto { Id = 777, Text = "Другой вопрос", Answer = "Другой ответ" }, "Kuanysh", [], false),
        .. Boards[sessionId].Where(c => c.Key == cell && c.Question != null).Select(c => new FreshQuestionDto(c.Question!, "Kuanysh", [new HeardDto(new DateTime(2024, 10, 31), ["Анна"])], false)),
    ]);

    public Task<QuestionDto?> GetCatQuestionAsync(Guid sessionId, IReadOnlyCollection<int> unwantedAuthors) => Task.FromResult(Cat);

    // What the screen has no use for.
    public Task RenameTeamAsync(Guid sessionId, int index, string name) => throw new NotSupportedException();
    public Task FillRandomAsync(Guid sessionId, bool onlyEmpty) => throw new NotSupportedException();
    public Task<OptionsDto<QuestionOptionDto>> GetQuestionOptionsAsync(Guid sessionId, CellKey cell) => throw new NotSupportedException();
    public Task<OptionsDto<TopicOptionDto>> GetTopicOptionsAsync(Guid sessionId, int round, int topicOrder) => throw new NotSupportedException();
    public Task ReplaceTopicAsync(Guid sessionId, int round, int topicOrder, int topicId) => throw new NotSupportedException();
    public Task<IReadOnlyDictionary<int, int>> GetTopicLevelCountsAsync(int topicId) => throw new NotSupportedException();
    public Task<OptionsDto<TopicOptionDto>> GetCatTopicOptionsAsync(Guid sessionId) => throw new NotSupportedException();
    public Task<QuestionDto?> RandomCatQuestionAsync(Guid sessionId) => throw new NotSupportedException();
    public Task MarkStartedAsync(Guid sessionId) => throw new NotSupportedException();
    public Task MarkFinishedAsync(Guid sessionId) => throw new NotSupportedException();
    public Task MarkPlayedAsync(Guid sessionId, CellKey cell) => throw new NotSupportedException();
    public Task SetOverrideAsync(Guid sessionId, CellKey cell, string? text, string? answer) => throw new NotSupportedException();
    public Task<SessionNoteDto> AddNoteAsync(Guid sessionId, string text, CellKey? cell = null, int? questionId = null) => throw new NotSupportedException();
    public Task<IReadOnlyList<SessionNoteDto>> GetNotesAsync(Guid sessionId) => throw new NotSupportedException();
    public Task<IReadOnlyList<QuestionNoteDto>> GetQuestionNotesAsync(int questionId) => throw new NotSupportedException();
}
