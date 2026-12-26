using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Dal.Services;

/// <summary>The board from what the players have not heard.</summary>
public partial class SessionSetupService : IFreshBoardService
{
    private sealed record StockSource(IReadOnlyList<StockTopic> Topics, IReadOnlyList<Hearing> Hearings, IReadOnlyDictionary<int, string> People, IReadOnlyDictionary<int, int> AuthorOf);

    /// <summary>The bank of a language in a random order, and who has heard what in the other games.</summary>
    private static async Task<StockSource> SourceAsync(SvoyaIgraDbContext db, string lang, Guid? except)
    {
        var questions = (await db.Set<Question>().AsNoTracking().Select(q => new { q.TopicId, Question = new StockQuestion(q.Id, (int)q.Difficulty, q.AuthorId) }).ToListAsync())
            .ToLookup(q => q.TopicId, q => q.Question);
        StockQuestion[] Shuffled(IEnumerable<StockQuestion> of)
        {
            var array = of.ToArray();
            Random.Shared.Shuffle(array);
            return array;
        }
        var topics = (await db.Set<Topic>().AsNoTracking().Where(t => t.Lang == lang).ToListAsync())
            .Select(t => new StockTopic(t.Id, t.Name, t.Difficulty == TopicDifficulty.Final, t.Rounds, Shuffled(questions[t.Id]))).ToArray();
        Random.Shared.Shuffle(topics);

        var sessions = (await db.Set<GameSession>().AsNoTracking().Where(s => s.Id != except).Select(s => new { s.Id, s.Name, s.HostPersonId }).ToListAsync())
            .Where(s => !AutomaticGames.Has(s.Name)).ToDictionary(s => s.Id);
        var members = (await db.Set<GameSessionTeamMember>().AsNoTracking().ToListAsync()).ToLookup(m => m.SessionId, m => m.PersonId);
        var hearings = (await db.Set<GameSessionCell>().AsNoTracking().Where(c => c.PlayedAt != null && c.QuestionId != null)
                .Select(c => new { c.SessionId, QuestionId = c.QuestionId!.Value, At = c.PlayedAt!.Value }).ToListAsync())
            .Where(c => sessions.ContainsKey(c.SessionId))
            .Select(c => new Hearing(c.QuestionId, c.At, sessions[c.SessionId].HostPersonId is { } host ? [.. members[c.SessionId], host] : members[c.SessionId].ToList())).ToList();
        var people = await db.Set<Person>().AsNoTracking().ToListAsync();
        return new StockSource(topics, hearings, people.ToDictionary(p => p.Id, p => p.Name), people.Where(p => p.AuthorId != null).ToDictionary(p => p.Id, p => p.AuthorId!.Value));
    }

    private static Stock StockOf(StockSource source, IReadOnlyCollection<int>? players, IReadOnlyCollection<int> unwanted) => new(source.Topics, source.Hearings, players,
        (players ?? []).Where(source.AuthorOf.ContainsKey).Select(p => source.AuthorOf[p]).ToHashSet(), unwanted.ToHashSet());

    private static Task<List<int>> PlayersAsync(SvoyaIgraDbContext db, Guid sessionId) =>
        db.Set<GameSessionTeamMember>().Where(m => m.SessionId == sessionId).Select(m => m.PersonId).ToListAsync();

    private static async Task<(Stock Stock, StockSource Source)> StockAsync(SvoyaIgraDbContext db, GameSession session, IReadOnlyCollection<int> unwanted)
    {
        var source = await SourceAsync(db, LangOf(session), session.Id);
        return (StockOf(source, await PlayersAsync(db, session.Id), unwanted), source);
    }

    private static StockDto Counted(Stock stock, int finalNeeded, IReadOnlyList<StockWithoutDto> people)
    {
        var fresh = stock.Topics.Where(stock.IsFresh).ToList();
        var questions = stock.Topics.Where(t => !stock.IsByPlayer(t)).SelectMany(t => t.Questions).Where(stock.IsWanted).ToList();
        return new StockDto(fresh.Count(t => !t.IsFinal), stock.Topics.Count(t => !t.IsFinal && stock.IsPossible(t)), Stock.RowsFor(fresh), BoardRules.RoundsCount * BoardRules.TopicsPerRound,
            fresh.Count(t => t.IsFinal), stock.Topics.Count(t => t.IsFinal && stock.IsPossible(t)), finalNeeded, questions.Count(q => !stock.IsHeard(q.Id)), questions.Count, people);
    }

    public async Task<StockDto> GetStockAsync(Guid sessionId, IReadOnlyCollection<int> unwantedAuthors)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await SessionAsync(db, sessionId);
        var source = await SourceAsync(db, LangOf(session), sessionId);
        var players = await PlayersAsync(db, sessionId);
        var without = players.Select(p => StockOf(source, players.Where(o => o != p).ToList(), unwantedAuthors) is var stock
                ? new StockWithoutDto(p, source.People.GetValueOrDefault(p, "?"), stock.Topics.Count(t => !t.IsFinal && stock.IsFresh(t))) : null!)
            .OrderByDescending(p => p.RoundFresh).ThenBy(p => p.Name).ToList();
        return Counted(StockOf(source, players, unwantedAuthors), await db.Set<GameSessionTeam>().CountAsync(t => t.SessionId == sessionId) + 1, without);
    }

    public async Task<StockDto> GetStockAsync(string lang, IReadOnlyCollection<int> unwantedAuthors)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        return Counted(StockOf(await SourceAsync(db, lang, except: null), players: null, unwantedAuthors), MinTeams + 1, []);
    }

    public async Task FillAsync(Guid sessionId, FreshFill fill, IReadOnlyCollection<int> unwantedAuthors)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await WritableSessionAsync(db, sessionId);
        EnsureNotStarted(session);
        var (stock, _) = await StockAsync(db, session, unwantedAuthors);
        var topics = stock.Topics.ToDictionary(t => t.Id);
        var cells = await db.Set<GameSessionCell>().Where(c => c.SessionId == sessionId).ToListAsync();
        if (fill == FreshFill.New)
        {
            db.RemoveRange(cells);
            await db.SaveChangesAsync(); // the new rows have the keys of the old ones
            cells = [];
        }
        // Topics of the board, and those the Cats take their questions from.
        var topicOf = topics.Values.SelectMany(t => t.Questions.Select(q => (q.Id, Topic: t.Id))).ToDictionary(q => q.Id, q => q.Topic);
        HashSet<int> Used() => [.. cells.Select(c => c.TopicId), .. cells.Where(c => c.Special == (int)SpecialKind.Cat && c.QuestionId != null).Select(c => topicOf.GetValueOrDefault(c.QuestionId!.Value))];
        bool IsKnown(GameSessionCell c) => c.QuestionId is { } id && (stock.IsHeard(id) || topicOf.TryGetValue(id, out var t) && !stock.IsWanted(topics[t].Questions.First(q => q.Id == id)));

        if (fill == FreshFill.Heard)
        {
            foreach (var cell in cells.Where(IsKnown).ToList())
            {
                var question = cell.Special == (int)SpecialKind.Cat ? FreshCat(stock, Used()) : topics.TryGetValue(cell.TopicId, out var topic) ? stock.Pick(topic, cell.Level, onlyFresh: true) : null;
                if (question != null) (cell.QuestionId, cell.TextOverride, cell.AnswerOverride) = (question.Id, null, null);
            }
            // A topic without another question for some price goes as a whole, if there is one to come.
            var known = cells.Where(c => c.Special != (int)SpecialKind.Cat && IsKnown(c)).Select(c => (c.Round, c.TopicOrder)).Distinct().ToList();
            await PlaceAsync(known, stock.Topics.Where(stock.IsFresh), onlyFresh: true);
        }
        else
        {
            foreach (var cell in cells.Where(c => c.QuestionId == null && c.Special != (int)SpecialKind.Cat))
                cell.QuestionId = topics.TryGetValue(cell.TopicId, out var topic) ? stock.Pick(topic, cell.Level, onlyFresh: fill != FreshFill.EmptyWithHeard)?.Id : null;
            var finals = await db.Set<GameSessionTeam>().CountAsync(t => t.SessionId == sessionId) + 1;
            var empty = RoundRows().Concat(Enumerable.Range(0, finals).Select(o => (Round: BoardRules.FinalRound, TopicOrder: o)))
                .Where(r => !cells.Any(c => c.Round == r.Round && c.TopicOrder == r.TopicOrder)).ToList();
            var isFresh = fill != FreshFill.EmptyWithHeard;
            await PlaceAsync(empty, isFresh ? stock.Topics.Where(stock.IsFresh) : stock.Topics.Where(stock.IsPossible).OrderBy(stock.Known), isFresh);
        }
        await db.SaveChangesAsync();

        // Topics into rows, what is in a row goes; a row for which none is left stays as it is.
        async Task PlaceAsync(IReadOnlyList<(int Round, int TopicOrder)> rows, IEnumerable<StockTopic> from, bool onlyFresh)
        {
            var used = Used();
            var pool = from.Where(t => !used.Contains(t.Id)).ToList();
            foreach (var isFinal in new[] { false, true })
            {
                var (places, choice) = (rows.Where(r => r.Round == BoardRules.FinalRound == isFinal).ToList(), pool.Where(t => t.IsFinal == isFinal).ToList());
                var assigned = isFinal ? places.Select((_, i) => i < choice.Count ? i : (int?)null).ToList() : TopicRoundRules.Assign(places.Select(r => r.Round).ToList(), choice.Select(t => t.Rounds).ToList());
                foreach (var (row, index) in places.Zip(assigned))
                {
                    if (index is not { } i) continue;
                    var old = cells.Where(c => c.Round == row.Round && c.TopicOrder == row.TopicOrder).ToList();
                    if (old.Count > 0)
                    {
                        db.RemoveRange(old);
                        cells.RemoveAll(old.Contains);
                        await db.SaveChangesAsync();
                    }
                    cells.AddRange(RowOf(db, sessionId, row.Round, row.TopicOrder, stock, choice[i], onlyFresh));
                }
            }
        }
    }

    private static List<GameSessionCell> RowOf(SvoyaIgraDbContext db, Guid sessionId, int round, int topicOrder, Stock stock, StockTopic topic, bool onlyFresh) =>
        Stock.LevelsOf(topic).Select(level => Add(db, new GameSessionCell
        {
            SessionId = sessionId, Round = round, TopicOrder = topicOrder, Level = level, TopicId = topic.Id, QuestionId = stock.Pick(topic, level, onlyFresh)?.Id,
        })).ToList();

    /// <summary>Any price: a Cat has its own.</summary>
    private static StockQuestion? FreshCat(Stock stock, IReadOnlySet<int> used) => stock.Topics.Where(t => !t.IsFinal && !used.Contains(t.Id) && !stock.IsByPlayer(t))
        .SelectMany(t => t.Questions).FirstOrDefault(q => stock.IsWanted(q) && !stock.IsHeard(q.Id));

    private static IReadOnlyList<HeardDto> Told(IEnumerable<Hearing> hearings, StockSource source) => hearings.GroupBy(h => h.At.Date).OrderByDescending(g => g.Key)
        .Select(g => new HeardDto(g.Max(h => h.At), g.SelectMany(h => h.People).Distinct().Select(p => source.People.GetValueOrDefault(p, "?")).Order().ToList())).ToList();

    public async Task<IReadOnlyList<HeardCellDto>> GetHeardAsync(Guid sessionId, IReadOnlyCollection<int> unwantedAuthors)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var (stock, source) = await StockAsync(db, await SessionAsync(db, sessionId), unwantedAuthors);
        var questions = source.Topics.SelectMany(t => t.Questions).ToDictionary(q => q.Id);
        var cells = await db.Set<GameSessionCell>().AsNoTracking().Where(c => c.SessionId == sessionId && c.QuestionId != null).ToListAsync();
        return cells.Select(c => new HeardCellDto(new CellKey(c.Round, c.TopicOrder, c.Level), Told(stock.HeardIn(c.QuestionId!.Value), source),
            questions.TryGetValue(c.QuestionId.Value, out var q) && !stock.IsWanted(q))).Where(c => c.Heard.Count > 0 || c.IsUnwanted).ToList();
    }

    public async Task<IReadOnlyList<FreshTopicDto>> GetTopicOptionsAsync(Guid sessionId, int round, int topicOrder, IReadOnlyCollection<int> unwantedAuthors)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await SessionAsync(db, sessionId);
        var isFinal = round == BoardRules.FinalRound;
        var used = await BoardTopicIds(db, sessionId).ToListAsync();
        var free = (await FreeTopics(db, sessionId, LangOf(session), isFinal, used).Select(t => t.Id).ToListAsync()).ToHashSet();
        var (stock, source) = await StockAsync(db, session, unwantedAuthors);
        return stock.Topics.Where(t => free.Contains(t.Id))
            .Select(t => (Topic: t, Fits: isFinal || TopicRoundRules.Fits(t.Rounds, round), IsPossible: stock.IsPossible(t)))
            .OrderByDescending(t => t.Fits).ThenByDescending(t => t.IsPossible).ThenBy(t => stock.Known(t.Topic)).ThenBy(t => t.Topic.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => new FreshTopicDto(t.Topic.Id, t.Topic.Name, t.Topic.Rounds, t.Fits,
                Told(Stock.LevelsOf(t.Topic).Select(l => stock.Pick(t.Topic, l)).OfType<StockQuestion>().SelectMany(q => stock.HeardIn(q.Id)), source), !t.IsPossible)).ToList();
    }

    public async Task ReplaceTopicAsync(Guid sessionId, int round, int topicOrder, int topicId, IReadOnlyCollection<int> unwantedAuthors)
    {
        await ReplaceTopicAsync(sessionId, round, topicOrder, topicId); // with all its rules; the questions are random
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var (stock, _) = await StockAsync(db, await WritableSessionAsync(db, sessionId), unwantedAuthors);
        var topic = stock.Topics.Single(t => t.Id == topicId);
        foreach (var cell in await db.Set<GameSessionCell>().Where(c => c.SessionId == sessionId && c.Round == round && c.TopicOrder == topicOrder).ToListAsync())
            cell.QuestionId = stock.Pick(topic, cell.Level)?.Id;
        await db.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<FreshQuestionDto>> GetQuestionOptionsAsync(Guid sessionId, CellKey cell, IReadOnlyCollection<int> unwantedAuthors)
    {
        var options = (await GetQuestionOptionsAsync(sessionId, cell)).Options;
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var (stock, source) = await StockAsync(db, await SessionAsync(db, sessionId), unwantedAuthors);
        return options.Select(o => new FreshQuestionDto(o.Question, o.AuthorName, Told(stock.HeardIn(o.Question.Id), source), unwantedAuthors.Contains(o.Question.AuthorId)))
            .OrderBy(o => o.IsUnwanted).ThenBy(o => o.Heard.SelectMany(h => h.People).Distinct().Count()).ThenBy(o => o.Heard.Count == 0 ? DateTime.MinValue : o.Heard[0].At).ToList();
    }

    public async Task<QuestionDto?> GetCatQuestionAsync(Guid sessionId, IReadOnlyCollection<int> unwantedAuthors)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var (stock, _) = await StockAsync(db, await SessionAsync(db, sessionId), unwantedAuthors);
        if (FreshCat(stock, (await BoardTopicIds(db, sessionId).ToListAsync()).ToHashSet()) is not { } cat) return null;
        return (await db.Set<Question>().AsNoTracking().FirstOrDefaultAsync(q => q.Id == cat.Id))?.ToDto();
    }
}
