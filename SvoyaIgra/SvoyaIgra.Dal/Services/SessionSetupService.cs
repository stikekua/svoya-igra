using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Rules;
using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Helpers;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal.Services;

public partial class SessionSetupService(IDbContextFactory<SvoyaIgraDbContext> dbContextFactory) : ISessionSetupService
{
    /// <summary>Team slots follow the buttons: 0 = Red … 3 = Yellow.</summary>
    private static readonly IReadOnlyList<string> DefaultTeamNames = DefaultPlayers.GetNames();

    public const int MinTeams = 2;
    public const int MaxTeams = 4;

    // ---- sessions, people, teams ----

    public async Task<IReadOnlyList<SessionSummaryDto>> GetSessionsAsync()
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var sessions = await db.Set<GameSession>().AsNoTracking().OrderByDescending(s => s.CreatedAt).ToListAsync();
        return await SummariesAsync(db, sessions);
    }

    public async Task<SessionSummaryDto?> GetSessionAsync(Guid sessionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await db.Set<GameSession>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == sessionId);
        return session == null ? null : (await SummariesAsync(db, [session]))[0];
    }

    public async Task<Guid> CreateSessionAsync(string lang, string? name)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = new GameSession
        {
            CreatedAt = DateTime.UtcNow,
            ParametersConfig = ParametersConfigParser.ToString(new ParametersConfig { Lang = lang }),
            Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
        };
        db.Add(session);
        await db.SaveChangesAsync();
        db.AddRange(DefaultTeamNames.Select((n, i) => new GameSessionTeam { SessionId = session.Id, Index = i, Name = n }));
        await db.SaveChangesAsync();
        return session.Id;
    }

    public async Task<IReadOnlyList<PersonDto>> GetPeopleAsync()
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        return (await PeopleAsync(db, null)).OrderBy(p => p.Name).ToList();
    }

    public async Task<PersonDto> CreatePersonAsync(string name, int? authorId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        if (string.IsNullOrWhiteSpace(name)) throw new SetupRuleException("A person needs a name.");
        if (authorId != null && await db.Set<Person>().AnyAsync(p => p.AuthorId == authorId))
            throw new SetupRuleException("This author is already linked to another person.", SetupRefusal.AuthorTaken);
        var person = new Person { Name = name.Trim(), AuthorId = authorId };
        db.Add(person);
        await db.SaveChangesAsync();
        return (await PeopleAsync(db, [person.Id]))[0];
    }

    public async Task SetHostAsync(Guid sessionId, int? personId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await WritableSessionAsync(db, sessionId);
        if (personId != null &&
            await db.Set<GameSessionTeamMember>().AnyAsync(m => m.SessionId == sessionId && m.PersonId == personId))
            throw new SetupRuleException("The host cannot play in a team.", SetupRefusal.HostPlays);
        session.HostPersonId = personId;
        await db.SaveChangesAsync();
    }

    public async Task SetTeamMembersAsync(Guid sessionId, int index, IReadOnlyList<int> personIds)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await WritableSessionAsync(db, sessionId);
        if (session.StartedAt != null) throw new SetupLockedException("The game has started: teams cannot change.");
        var ids = personIds.Distinct().ToList();
        if (session.HostPersonId is { } host && ids.Contains(host))
            throw new SetupRuleException("The host cannot play in a team.", SetupRefusal.HostPlays);
        if (await db.Set<GameSessionTeamMember>().AnyAsync(m => m.SessionId == sessionId && m.Index != index && ids.Contains(m.PersonId)))
            throw new SetupRuleException("A person can play in one team only.", SetupRefusal.PlaysTwice);

        await db.Set<GameSessionTeamMember>().Where(m => m.SessionId == sessionId && m.Index == index).ExecuteDeleteAsync();
        db.AddRange(ids.Select(p => new GameSessionTeamMember { SessionId = sessionId, Index = index, PersonId = p }));
        await db.SaveChangesAsync();
    }

    public async Task RenameTeamAsync(Guid sessionId, int index, string name)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        await WritableSessionAsync(db, sessionId);
        var team = await db.Set<GameSessionTeam>().FirstOrDefaultAsync(t => t.SessionId == sessionId && t.Index == index)
                   ?? throw new InvalidOperationException($"Team {index} of session {sessionId} does not exist.");
        team.Name = name.Trim();
        await db.SaveChangesAsync();
    }

    public async Task SetTeamCountAsync(Guid sessionId, int count)
    {
        if (count is < MinTeams or > MaxTeams) throw new SetupRuleException($"A game has {MinTeams} to {MaxTeams} players.");
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await WritableSessionAsync(db, sessionId);
        if (session.StartedAt != null) throw new SetupLockedException("The game has started: teams cannot change.");
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Set<GameSessionTeamMember>().Where(m => m.SessionId == sessionId && m.Index >= count).ExecuteDeleteAsync();
        await db.Set<GameSessionTeam>().Where(t => t.SessionId == sessionId && t.Index >= count).ExecuteDeleteAsync();
        await db.Set<GameSessionCell>().Where(c => c.SessionId == sessionId && c.Round == BoardRules.FinalRound && c.TopicOrder > count)
            .ExecuteDeleteAsync();
        var have = await db.Set<GameSessionTeam>().Where(t => t.SessionId == sessionId).Select(t => t.Index).ToListAsync();
        db.AddRange(Enumerable.Range(0, count).Except(have)
            .Select(i => new GameSessionTeam { SessionId = sessionId, Index = i, Name = DefaultTeamNames[i] }));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    // ---- board ----

    public async Task<IReadOnlyList<BoardCellDto>> GetBoardAsync(Guid sessionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var cells = await db.Set<GameSessionCell>().AsNoTracking().Where(c => c.SessionId == sessionId).ToListAsync();
        var questionIds = cells.Where(c => c.QuestionId != null).Select(c => c.QuestionId!.Value).Distinct().ToList();
        var questions = await db.Set<Question>().AsNoTracking().Where(q => questionIds.Contains(q.Id)).ToDictionaryAsync(q => q.Id);
        var topicIds = cells.Select(c => c.TopicId).Concat(questions.Values.Select(q => q.TopicId)).Distinct().ToList();
        var topics = await db.Set<Topic>().AsNoTracking().Where(t => topicIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Name);
        var authorIds = questions.Values.Select(q => q.AuthorId).Distinct().ToList();
        var authors = await db.Set<Author>().AsNoTracking().Where(a => authorIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name);
        var excluded = (await ExcludedTopics(db, sessionId).Where(t => topicIds.Contains(t)).ToListAsync()).ToHashSet();
        var playedBefore = await PlayedBeforeAsync(db, sessionId, questionIds, []);

        return cells.OrderBy(c => c.Round).ThenBy(c => c.TopicOrder).ThenBy(c => c.Level).Select(c =>
        {
            var q = c.QuestionId is { } qid && questions.TryGetValue(qid, out var found) ? found : null;
            var special = (SpecialKind)c.Special;
            return new BoardCellDto(
                new CellKey(c.Round, c.TopicOrder, c.Level), c.TopicId, topics.GetValueOrDefault(c.TopicId, "?"),
                q?.ToDto(), q == null ? null : authors.GetValueOrDefault(q.AuthorId),
                special == SpecialKind.Cat && q != null ? topics.GetValueOrDefault(q.TopicId) : null,
                special, c.CatPrice, c.TextOverride, c.AnswerOverride, c.IsChosen, c.PlayedAt,
                excluded.Contains(c.TopicId) || (q != null && excluded.Contains(q.TopicId)),
                q == null ? [] : playedBefore.Questions.GetValueOrDefault(q.Id, []));
        }).ToList();
    }

    public async Task FillRandomAsync(Guid sessionId, bool onlyEmpty)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await WritableSessionAsync(db, sessionId);
        EnsureNotStarted(session);
        var lang = LangOf(session);
        if (!onlyEmpty)
        {
            await db.Set<GameSessionCell>().Where(c => c.SessionId == sessionId).ExecuteDeleteAsync();
        }
        var cells = await db.Set<GameSessionCell>().Where(c => c.SessionId == sessionId).ToListAsync();
        var finalTopics = await db.Set<GameSessionTeam>().CountAsync(t => t.SessionId == sessionId) + 1;

        // Rows (round, topic order) without a topic get a free topic of the right kind.
        var used = await BoardTopicIds(db, sessionId).ToListAsync();
        var missingRound = RoundRows().Where(r => !cells.Any(c => c.Round == r.Round && c.TopicOrder == r.TopicOrder)).ToList();
        var missingFinal = Enumerable.Range(0, finalTopics)
            .Where(o => !cells.Any(c => c.Round == BoardRules.FinalRound && c.TopicOrder == o)).ToList();
        var roundPool = await FreeTopics(db, sessionId, lang, final: false, used)
            .OrderBy(x => Guid.NewGuid()).Select(t => new { t.Id, t.Rounds }).ToListAsync();
        var assigned = TopicRoundRules.Assign(missingRound.Select(r => r.Round).ToList(), roundPool.Select(t => t.Rounds).ToList());
        var finalPool = await FreeTopics(db, sessionId, lang, final: true, used)
            .OrderBy(x => Guid.NewGuid()).Take(missingFinal.Count).Select(t => t.Id).ToListAsync();
        foreach (var (row, topic) in missingRound.Zip(assigned))
            for (var level = 1; topic != null && level <= BoardRules.LevelsCount; level++)
                cells.Add(Add(db, new GameSessionCell { SessionId = sessionId, Round = row.Round, TopicOrder = row.TopicOrder, Level = level, TopicId = roundPool[topic.Value].Id }));
        foreach (var (order, topicId) in missingFinal.Zip(finalPool))
            cells.Add(Add(db, new GameSessionCell { SessionId = sessionId, Round = BoardRules.FinalRound, TopicOrder = order, Level = BoardRules.FinalLevel, TopicId = topicId }));
        // A row whose topic was there but lost cells (e.g. a deleted level) gets them back.
        foreach (var row in cells.Where(c => c.Round <= BoardRules.RoundsCount).GroupBy(c => (c.Round, c.TopicOrder)).ToList())
            for (var level = 1; level <= BoardRules.LevelsCount; level++)
                if (row.All(c => c.Level != level))
                    cells.Add(Add(db, new GameSessionCell { SessionId = sessionId, Round = row.Key.Round, TopicOrder = row.Key.TopicOrder, Level = level, TopicId = row.First().TopicId }));

        await FillQuestionsAsync(db, cells.Where(c => c.QuestionId == null && c.Special != (int)SpecialKind.Cat).ToList());
        await db.SaveChangesAsync();
    }

    public async Task<OptionsDto<QuestionOptionDto>> GetQuestionOptionsAsync(Guid sessionId, CellKey key)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var cell = await CellAsync(db, sessionId, key);
        var topicId = await QuestionTopicOfCell(db, cell);
        var questions = await db.Set<Question>().AsNoTracking()
            .Where(q => q.TopicId == topicId && (cell.Special == (int)SpecialKind.Cat || (int)q.Difficulty == key.Level))
            .OrderBy(q => q.Id).ToListAsync();
        var excluded = await ExcludedTopics(db, sessionId).AnyAsync(t => t == topicId);
        if (excluded) return new OptionsDto<QuestionOptionDto>([], questions.Count);

        var authorIds = questions.Select(q => q.AuthorId).Distinct().ToList();
        var authors = await db.Set<Author>().AsNoTracking().Where(a => authorIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Name);
        var playedBefore = await PlayedBeforeAsync(db, sessionId, questions.Select(q => q.Id).ToList(), []);
        return new OptionsDto<QuestionOptionDto>(questions.Select(q => new QuestionOptionDto(
            q.ToDto(), authors.GetValueOrDefault(q.AuthorId, "?"), playedBefore.Questions.GetValueOrDefault(q.Id, []))).ToList(), 0);
    }

    public async Task ReplaceQuestionAsync(Guid sessionId, CellKey key, int questionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await WritableSessionAsync(db, sessionId);
        var cell = await CellAsync(db, sessionId, key);
        if (cell.PlayedAt != null) throw new SetupLockedException("This question was played: it cannot be replaced.");
        var topicId = await QuestionTopicOfCell(db, cell);
        var question = await db.Set<Question>().AsNoTracking().FirstOrDefaultAsync(q => q.Id == questionId)
                       ?? throw new SetupRuleException("This question no longer exists.", SetupRefusal.QuestionGone);
        if (question.TopicId != topicId || (cell.Special != (int)SpecialKind.Cat && (int)question.Difficulty != key.Level))
            throw new SetupRuleException("The question must be of the same topic and level.");
        if (await ExcludedTopics(db, sessionId).AnyAsync(t => t == topicId))
            throw new SetupRuleException("A person who plays today has a question in this topic.", SetupRefusal.AuthorPlays);

        var old = cell.QuestionId;
        cell.QuestionId = questionId;
        cell.TextOverride = null;
        cell.AnswerOverride = null;
        if (session.StartedAt != null)
            await AddAutoNoteAsync(db, sessionId, key, questionId, $"{await CellLabelAsync(db, cell)}: question {old} → {questionId}");
        await db.SaveChangesAsync();
    }

    public async Task<OptionsDto<TopicOptionDto>> GetTopicOptionsAsync(Guid sessionId, int round, int topicOrder)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await SessionAsync(db, sessionId);
        var final = round == BoardRules.FinalRound;
        var used = await BoardTopicIds(db, sessionId).ToListAsync();
        var candidates = Candidates(db, LangOf(session), final).Where(t => !used.Contains(t.Id));
        var excluded = ExcludedTopics(db, sessionId);
        var hidden = await candidates.CountAsync(t => excluded.Contains(t.Id));
        var topics = await candidates.Where(t => !excluded.Contains(t.Id)).OrderBy(t => t.Name)
            .Select(t => new { t.Id, t.Name, t.Rounds }).ToListAsync();
        var playedBefore = await PlayedBeforeAsync(db, sessionId, [], topics.Select(t => t.Id).ToList());
        // Those for this round first, each part by name.
        return new OptionsDto<TopicOptionDto>(topics.OrderBy(t => final || TopicRoundRules.Fits(t.Rounds, round) ? 0 : 1).Select(t =>
            new TopicOptionDto(t.Id, t.Name, playedBefore.Topics.GetValueOrDefault(t.Id, []), t.Rounds)).ToList(), hidden);
    }

    public async Task ReplaceTopicAsync(Guid sessionId, int round, int topicOrder, int topicId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        await ReplaceTopicAsync(db, sessionId, round, topicOrder, topicId, cells => FillQuestionsAsync(db, cells));
    }

    private static async Task ReplaceTopicAsync(SvoyaIgraDbContext db, Guid sessionId, int round, int topicOrder, int topicId, Func<List<GameSessionCell>, Task> fill)
    {
        var session = await WritableSessionAsync(db, sessionId);
        EnsureNotStarted(session);
        var final = round == BoardRules.FinalRound;
        var used = await BoardTopicIds(db, sessionId).ToListAsync();
        if (!await FreeTopics(db, sessionId, LangOf(session), final, used).AnyAsync(t => t.Id == topicId))
            throw new SetupRuleException("This topic cannot be used here: it is on the board, incomplete, of another language, or its author plays today.", SetupRefusal.TopicNotFree);

        var row = await db.Set<GameSessionCell>().Where(c => c.SessionId == sessionId && c.Round == round && c.TopicOrder == topicOrder).ToListAsync();
        var wasChosen = row.Any(c => c.IsChosen);
        db.RemoveRange(row);
        await db.SaveChangesAsync();
        var levels = final ? [BoardRules.FinalLevel] : Enumerable.Range(1, BoardRules.LevelsCount).ToArray();
        var cells = levels.Select(l => Add(db, new GameSessionCell
        {
            SessionId = sessionId, Round = round, TopicOrder = topicOrder, Level = l, TopicId = topicId, IsChosen = final && wasChosen,
        })).ToList();
        await fill(cells);
        await db.SaveChangesAsync();
    }

    public async Task<IReadOnlyDictionary<int, int>> GetTopicLevelCountsAsync(int topicId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        return await db.Set<Question>().Where(q => q.TopicId == topicId).GroupBy(q => q.Difficulty)
            .Select(g => new { Level = (int)g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Level, x => x.Count);
    }

    public async Task MoveTopicAsync(Guid sessionId, int round, int topicOrder, int toRound, int toTopicOrder)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        EnsureNotStarted(await WritableSessionAsync(db, sessionId));
        if (round is < 1 or > BoardRules.RoundsCount || toRound is < 1 or > BoardRules.RoundsCount)
            throw new SetupRuleException("Only topics of rounds 1-3 can be moved.");
        if (round == toRound && topicOrder == toTopicOrder) return;

        var cells = await db.Set<GameSessionCell>().AsNoTracking()
            .Where(c => c.SessionId == sessionId && ((c.Round == round && c.TopicOrder == topicOrder) || (c.Round == toRound && c.TopicOrder == toTopicOrder)))
            .ToListAsync();
        var moved = cells.Select(c =>
        {
            var from = c.Round == round && c.TopicOrder == topicOrder;
            var copy = Copy(c);
            (copy.Round, copy.TopicOrder) = from ? (toRound, toTopicOrder) : (round, topicOrder);
            if (copy.Special == (int)SpecialKind.Cat && copy.Round != c.Round) copy.CatPrice = BoardRules.Price(copy.Round, copy.Level);
            return copy;
        }).ToList();
        CheckSpecialLimits(await db.Set<GameSessionCell>().AsNoTracking()
            .Where(c => c.SessionId == sessionId && (c.Round == round || c.Round == toRound)).ToListAsync(), cells, moved);

        // Keys change: remove and add again, in one save.
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Set<GameSessionCell>()
            .Where(c => c.SessionId == sessionId && ((c.Round == round && c.TopicOrder == topicOrder) || (c.Round == toRound && c.TopicOrder == toTopicOrder)))
            .ExecuteDeleteAsync();
        db.AddRange(moved);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    /// <summary>The Cat and Auction limits of the rounds touched by a move, with the moved cells in place.</summary>
    private static void CheckSpecialLimits(List<GameSessionCell> roundCells, List<GameSessionCell> before, List<GameSessionCell> after)
    {
        bool Moved(GameSessionCell c) => before.Any(b => b.Round == c.Round && b.TopicOrder == c.TopicOrder && b.Level == c.Level);
        CheckSpecialLimits(roundCells.Where(c => !Moved(c)).Concat(after));
    }

    public const int MaxSpecialsPerRound = 2;
    public const int MaxSpecialsPerTopic = 1;

    /// <summary>Prices a Cat can have in a round: the nominals of that round.</summary>
    public static IReadOnlyList<int> CatPrices(int round) => Enumerable.Range(1, BoardRules.LevelsCount).Select(l => BoardRules.Price(round, l)).ToList();

    private static void CheckSpecialLimits(IEnumerable<GameSessionCell> cells)
    {
        foreach (var kind in new[] { SpecialKind.Cat, SpecialKind.Auction, SpecialKind.DailyDouble })
        {
            var name = kind switch { SpecialKind.Cat => "Cats in a bag", SpecialKind.Auction => "Auctions", _ => "Daily Doubles" };
            var marked = cells.Where(c => c.Special == (int)kind && c.Round <= BoardRules.RoundsCount).ToList();
            if (marked.GroupBy(c => c.Round).FirstOrDefault(g => g.Count() > MaxSpecialsPerRound) is { } round)
                throw new SetupRuleException($"Round {round.Key} would have more than {MaxSpecialsPerRound} {name} (at most {MaxSpecialsPerRound} per round).", SetupRefusal.SpecialLimit);
            if (marked.GroupBy(c => (c.Round, c.TopicOrder)).Any(g => g.Count() > MaxSpecialsPerTopic))
                throw new SetupRuleException($"A topic can have at most {MaxSpecialsPerTopic} of the {name}.", SetupRefusal.SpecialLimit);
        }
    }

    public async Task SetSpecialAsync(Guid sessionId, CellKey key, SpecialKind special, int? catQuestionId = null, int? catPrice = null)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await WritableSessionAsync(db, sessionId);
        EnsureNotStarted(session);
        if (key.Round is < 1 or > BoardRules.RoundsCount) throw new SetupRuleException("Cats, Auctions and Daily Doubles are for rounds 1-3 only.");
        var cell = await CellAsync(db, sessionId, key);
        var round = await db.Set<GameSessionCell>().AsNoTracking().Where(c => c.SessionId == sessionId && c.Round == key.Round).ToListAsync();
        CheckSpecialLimits(round.Select(c => c.TopicOrder == key.TopicOrder && c.Level == key.Level ? new GameSessionCell
        {
            Round = c.Round, TopicOrder = c.TopicOrder, Level = c.Level, Special = (int)special,
        } : c));

        var wasCat = cell.Special == (int)SpecialKind.Cat;
        if (special == SpecialKind.Cat)
        {
            if (catPrice is not > 0) throw new SetupRuleException("A Cat in a bag needs a price.");
            if (catQuestionId == null) throw new SetupRuleException("A Cat in a bag needs a question from another topic.");
            var question = await db.Set<Question>().AsNoTracking().FirstOrDefaultAsync(q => q.Id == catQuestionId)
                           ?? throw new SetupRuleException("This question no longer exists.", SetupRefusal.QuestionGone);
            var ownSource = wasCat ? await QuestionTopicOfCell(db, cell) : (int?)null;
            var used = (await BoardTopicIds(db, sessionId).ToListAsync()).Where(t => t != ownSource).ToList();
            if (!await FreeCatTopics(db, sessionId, LangOf(session), used).AnyAsync(t => t.Id == question.TopicId))
                throw new SetupRuleException("A Cat's question must come from a round topic of this language that is not on the board and whose author does not play today.", SetupRefusal.TopicNotFree);
            cell.QuestionId = question.Id;
            cell.CatPrice = catPrice;
        }
        else
        {
            if (wasCat)
            {
                cell.QuestionId = null;
                await FillQuestionsAsync(db, [cell]);
            }
            cell.CatPrice = null;
        }
        if (wasCat || special == SpecialKind.Cat)
        {
            cell.TextOverride = null;
            cell.AnswerOverride = null;
        }
        cell.Special = (int)special;
        await db.SaveChangesAsync();
    }

    public async Task<OptionsDto<TopicOptionDto>> GetCatTopicOptionsAsync(Guid sessionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await SessionAsync(db, sessionId);
        var used = await BoardTopicIds(db, sessionId).ToListAsync();
        var candidates = CatCandidates(db, LangOf(session)).Where(t => !used.Contains(t.Id));
        var excluded = ExcludedTopics(db, sessionId);
        var hidden = await candidates.CountAsync(t => excluded.Contains(t.Id));
        var topics = await candidates.Where(t => !excluded.Contains(t.Id)).OrderBy(t => t.Name).Select(t => new { t.Id, t.Name, t.Rounds }).ToListAsync();
        var playedBefore = await PlayedBeforeAsync(db, sessionId, [], topics.Select(t => t.Id).ToList());
        return new OptionsDto<TopicOptionDto>(topics.Select(t =>
            new TopicOptionDto(t.Id, t.Name, playedBefore.Topics.GetValueOrDefault(t.Id, []), t.Rounds)).ToList(), hidden);
    }

    public async Task<QuestionDto?> RandomCatQuestionAsync(Guid sessionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await SessionAsync(db, sessionId);
        var used = await BoardTopicIds(db, sessionId).ToListAsync();
        var topicId = await FreeCatTopics(db, sessionId, LangOf(session), used)
            .OrderBy(x => Guid.NewGuid()).Select(t => (int?)t.Id).FirstOrDefaultAsync();
        if (topicId == null) return null;
        var question = await db.Set<Question>().AsNoTracking().Where(q => q.TopicId == topicId)
            .OrderBy(x => Guid.NewGuid()).FirstOrDefaultAsync();
        return question?.ToDto();
    }

    /// <summary>Round topics of the language with at least one question: where a Cat can come from.</summary>
    private static IQueryable<Topic> CatCandidates(SvoyaIgraDbContext db, string lang) =>
        db.Set<Topic>().Where(t => t.Difficulty == TopicDifficulty.Round && t.Lang == lang && db.Set<Question>().Any(q => q.TopicId == t.Id));

    private static IQueryable<Topic> FreeCatTopics(SvoyaIgraDbContext db, Guid sessionId, string lang, List<int> used)
    {
        var excluded = ExcludedTopics(db, sessionId);
        return CatCandidates(db, lang).Where(t => !used.Contains(t.Id) && !excluded.Contains(t.Id));
    }

    private static IEnumerable<(int Round, int TopicOrder)> RoundRows() =>
        from r in Enumerable.Range(1, BoardRules.RoundsCount) from o in Enumerable.Range(0, BoardRules.TopicsPerRound) select (r, o);

    private static GameSessionCell Add(SvoyaIgraDbContext db, GameSessionCell cell)
    {
        db.Add(cell);
        return cell;
    }

    private static GameSessionCell Copy(GameSessionCell c) => new()
    {
        SessionId = c.SessionId, Round = c.Round, TopicOrder = c.TopicOrder, Level = c.Level, TopicId = c.TopicId,
        QuestionId = c.QuestionId, Special = c.Special, CatPrice = c.CatPrice, TextOverride = c.TextOverride,
        AnswerOverride = c.AnswerOverride, IsChosen = c.IsChosen, PlayedAt = c.PlayedAt,
    };

    private static void EnsureNotStarted(GameSession session)
    {
        if (session.StartedAt != null) throw new SetupLockedException("The game has started: the board cannot change.");
    }

    private static async Task<GameSessionCell> CellAsync(SvoyaIgraDbContext db, Guid sessionId, CellKey key) =>
        await db.Set<GameSessionCell>().FirstOrDefaultAsync(c =>
            c.SessionId == sessionId && c.Round == key.Round && c.TopicOrder == key.TopicOrder && c.Level == key.Level)
        ?? throw new InvalidOperationException($"Cell {key} of session {sessionId} does not exist.");

    /// <summary>The topic a cell's question comes from: its own, or for a Cat the topic of the Cat's question.</summary>
    private static async Task<int> QuestionTopicOfCell(SvoyaIgraDbContext db, GameSessionCell cell)
    {
        if (cell.Special != (int)SpecialKind.Cat || cell.QuestionId == null) return cell.TopicId;
        return await db.Set<Question>().Where(q => q.Id == cell.QuestionId).Select(q => (int?)q.TopicId).FirstOrDefaultAsync() ?? cell.TopicId;
    }

    /// <summary>Topics with a question by a person in a team of the session. The host does not exclude.</summary>
    private static IQueryable<int> ExcludedTopics(SvoyaIgraDbContext db, Guid sessionId)
    {
        var playing = db.Set<GameSessionTeamMember>().Where(m => m.SessionId == sessionId).Select(m => m.PersonId);
        var authors = db.Set<Person>().Where(p => playing.Contains(p.Id) && p.AuthorId != null).Select(p => p.AuthorId!.Value);
        return db.Set<Question>().Where(q => authors.Contains(q.AuthorId)).Select(q => q.TopicId).Distinct();
    }

    /// <summary>Topics on the board, including the topics the Cats take their questions from.</summary>
    private static IQueryable<int> BoardTopicIds(SvoyaIgraDbContext db, Guid sessionId)
    {
        var cells = db.Set<GameSessionCell>().Where(c => c.SessionId == sessionId);
        var catTopics = db.Set<Question>()
            .Where(q => cells.Any(c => c.Special == (int)SpecialKind.Cat && c.QuestionId == q.Id)).Select(q => q.TopicId);
        return cells.Select(c => c.TopicId).Union(catTopics);
    }

    /// <summary>Round topics with every level, or final topics with a final question, of the language.</summary>
    private static IQueryable<Topic> Candidates(SvoyaIgraDbContext db, string lang, bool final) => final
        ? db.Set<Topic>().Where(t => t.Difficulty == TopicDifficulty.Final && t.Lang == lang &&
                                     db.Set<Question>().Any(q => q.TopicId == t.Id && q.Difficulty == QuestionDifficulty.LevelFinal))
        : GameService.ValidRoundTopics(db, lang);

    private static IQueryable<Topic> FreeTopics(SvoyaIgraDbContext db, Guid sessionId, string lang, bool final, List<int> used)
    {
        var excluded = ExcludedTopics(db, sessionId);
        return Candidates(db, lang, final).Where(t => !used.Contains(t.Id) && !excluded.Contains(t.Id));
    }

    /// <summary>A random question of each cell's topic and level.</summary>
    private static async Task FillQuestionsAsync(SvoyaIgraDbContext db, List<GameSessionCell> cells)
    {
        var topicIds = cells.Select(c => c.TopicId).Distinct().ToList();
        var questions = await db.Set<Question>().AsNoTracking().Where(q => topicIds.Contains(q.TopicId))
            .Select(q => new { q.Id, q.TopicId, Level = (int)q.Difficulty }).ToListAsync();
        foreach (var cell in cells)
        {
            var choice = questions.Where(q => q.TopicId == cell.TopicId && q.Level == cell.Level).ToList();
            cell.QuestionId = choice.Count == 0 ? null : choice[Random.Shared.Next(choice.Count)].Id;
        }
    }

    private sealed record PlayedBefore(
        Dictionary<int, IReadOnlyList<PlayedBeforeDto>> Questions, Dictionary<int, IReadOnlyList<PlayedBeforeDto>> Topics);

    /// <summary>Other started sessions whose board had these questions or topics.</summary>
    private static async Task<PlayedBefore> PlayedBeforeAsync(SvoyaIgraDbContext db, Guid sessionId, List<int> questionIds, List<int> topicIds)
    {
        var started = db.Set<GameSession>().Where(s => s.Id != sessionId && s.StartedAt != null);
        var hits = await db.Set<GameSessionCell>().AsNoTracking()
            .Where(c => started.Any(s => s.Id == c.SessionId) &&
                        ((c.QuestionId != null && questionIds.Contains(c.QuestionId.Value)) || topicIds.Contains(c.TopicId)))
            .Select(c => new { c.SessionId, c.QuestionId, c.TopicId }).ToListAsync();
        var sessionIds = hits.Select(h => h.SessionId).Distinct().ToList();
        var startedAt = await db.Set<GameSession>().Where(s => sessionIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.StartedAt!.Value);
        var members = await db.Set<GameSessionTeamMember>().Where(m => sessionIds.Contains(m.SessionId))
            .Join(db.Set<Person>(), m => m.PersonId, p => p.Id, (m, p) => new { m.SessionId, p.Name }).ToListAsync();
        var infos = sessionIds.ToDictionary(id => id, id => new PlayedBeforeDto(id, startedAt[id],
            members.Where(m => m.SessionId == id).Select(m => m.Name).Order().ToList()));

        IReadOnlyList<PlayedBeforeDto> Of(IEnumerable<Guid> ids) =>
            ids.Distinct().Select(id => infos[id]).OrderByDescending(i => i.StartedAt).ToList();
        return new PlayedBefore(
            hits.Where(h => h.QuestionId != null && questionIds.Contains(h.QuestionId.Value)).GroupBy(h => h.QuestionId!.Value)
                .ToDictionary(g => g.Key, g => Of(g.Select(h => h.SessionId))),
            hits.Where(h => topicIds.Contains(h.TopicId)).GroupBy(h => h.TopicId)
                .ToDictionary(g => g.Key, g => Of(g.Select(h => h.SessionId))));
    }

    /// <summary>"Round 1 · Films · 200" for notes and the game log.</summary>
    private static async Task<string> CellLabelAsync(SvoyaIgraDbContext db, GameSessionCell cell) =>
        CellLabel(new CellKey(cell.Round, cell.TopicOrder, cell.Level),
            await db.Set<Topic>().Where(t => t.Id == cell.TopicId).Select(t => t.Name).FirstOrDefaultAsync() ?? "?");

    internal static string CellLabel(CellKey key, string topicName) =>
        BoardRules.CellName(key.Round, key.Level, topicName);

    /// <summary>The automatic note of a text patch, at home and away.</summary>
    internal static string PatchNoteText(string cellLabel) => $"{cellLabel}: text patched";

    /// <summary>A note written by the setup itself (replace, text patch).</summary>
    private static Task AddAutoNoteAsync(SvoyaIgraDbContext db, Guid sessionId, CellKey? key, int? questionId, string text) =>
        AddNoteAsync(db, sessionId, NoteKind.Auto, key, questionId, text);

    // ---- lock, played cells, text patches, notes, check ----

    public async Task MarkStartedAsync(Guid sessionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await WritableSessionAsync(db, sessionId);
        session.StartedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task MarkFinishedAsync(Guid sessionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var session = await WritableSessionAsync(db, sessionId);
        session.StartedAt ??= DateTime.UtcNow;
        session.FinishedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task MarkPlayedAsync(Guid sessionId, CellKey key)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        await WritableSessionAsync(db, sessionId);
        var cell = await CellAsync(db, sessionId, key);
        cell.PlayedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task SetOverrideAsync(Guid sessionId, CellKey key, string? text, string? answer)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        await WritableSessionAsync(db, sessionId);
        var cell = await CellAsync(db, sessionId, key);
        if (cell.PlayedAt != null) throw new SetupLockedException("This question was played: its text cannot change.");
        cell.TextOverride = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        cell.AnswerOverride = string.IsNullOrWhiteSpace(answer) ? null : answer.Trim();
        if (await db.Set<Question>().AsNoTracking().FirstOrDefaultAsync(q => q.Id == cell.QuestionId) is { } question)
            CheckPatch(question.Type, question.Text, question.Answer, cell.TextOverride, cell.AnswerOverride);
        await AddAutoNoteAsync(db, sessionId, key, cell.QuestionId, PatchNoteText(await CellLabelAsync(db, cell)));
        await db.SaveChangesAsync();
    }

    /// <summary>A patch must leave a Choice question its options and its right answer; taking the patch back is always allowed.</summary>
    internal static void CheckPatch(QuestionType type, string? bankText, string? bankAnswer, string? text, string? answer)
    {
        if (text == null && answer == null) return;
        if (ChoiceQuestion.ProblemOf(type, text ?? bankText, answer ?? bankAnswer) is { } problem)
            throw new SetupRuleException($"A question with options: {problem}.");
    }

    public async Task<SessionNoteDto> AddNoteAsync(Guid sessionId, string text, CellKey? cell = null, int? questionId = null)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new SetupRuleException("A note needs some text.");
        await using var db = await dbContextFactory.CreateDbContextAsync();
        await WritableSessionAsync(db, sessionId);
        var note = await AddNoteAsync(db, sessionId, NoteKind.Host, cell, questionId, text.Trim());
        await db.SaveChangesAsync();
        return ToDto(note);
    }

    public async Task<IReadOnlyList<SessionNoteDto>> GetNotesAsync(Guid sessionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        return (await db.Set<GameSessionNote>().AsNoTracking().Where(n => n.SessionId == sessionId).OrderBy(n => n.Seq).ToListAsync())
            .Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<QuestionNoteDto>> GetQuestionNotesAsync(int questionId)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync();
        return (await db.Set<GameSessionNote>().AsNoTracking().Where(n => n.QuestionId == questionId)
                .OrderByDescending(n => n.At).ThenByDescending(n => n.Seq).ToListAsync())
            .Select(n => new QuestionNoteDto(n.SessionId, n.At, (NoteKind)n.Kind, n.Text)).ToList();
    }

    public async Task<IReadOnlyList<SetupProblemDto>> CheckAsync(Guid sessionId)
    {
        var board = await GetBoardAsync(sessionId);
        var session = await GetSessionAsync(sessionId) ?? throw new InvalidOperationException($"Session {sessionId} does not exist.");
        await using var db = await dbContextFactory.CreateDbContextAsync();
        var cells = await db.Set<GameSessionCell>().AsNoTracking().Where(c => c.SessionId == sessionId).ToListAsync();
        var excluded = (await ExcludedTopics(db, sessionId).ToListAsync()).ToHashSet();
        var topicIds = cells.Select(c => c.TopicId).Distinct().ToList();
        var topicRounds = await db.Set<Topic>().Where(t => topicIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Rounds);
        var problems = new List<SetupProblemDto>();
        void Error(SetupProblemKind kind, CellKey? key, string text) => problems.Add(new SetupProblemDto(key, true, text, kind));
        void Warning(SetupProblemKind kind, CellKey? key, string text, int? team = null) => problems.Add(new SetupProblemDto(key, false, text, kind, team));
        string Label(BoardCellDto c) => BoardRules.CellName(c.Key.Round, c.Key.Level, c.TopicName);

        foreach (var row in board.GroupBy(c => (c.Key.Round, c.Key.TopicOrder)))
        {
            var first = row.First();
            if (excluded.Contains(first.TopicId))
                Error(SetupProblemKind.AuthorPlays, first.Key, $"{first.TopicName}: a person who plays today has a question in this topic.");
            if (!first.Key.IsFinal && topicRounds.GetValueOrDefault(first.TopicId) is var rounds && !TopicRoundRules.Fits(rounds, first.Key.Round))
                Warning(SetupProblemKind.OtherRounds, first.Key, $"{first.TopicName} is for round {TopicRoundRules.Text(rounds)}, not {first.Key.Round}.");
            foreach (var c in row)
            {
                var stored = cells.Single(x => x.Round == c.Key.Round && x.TopicOrder == c.Key.TopicOrder && x.Level == c.Key.Level);
                if (stored.QuestionId == null) Error(SetupProblemKind.EmptyCell, c.Key, $"{Label(c)}: the cell is empty.");
                else if (c.Question == null) Error(SetupProblemKind.DeletedQuestion, c.Key, $"{Label(c)}: its question was deleted from the bank.");
                if (c.Question != null && ChoiceQuestion.ProblemOf(c.Question.Type, c.TextOverride ?? c.Question.Text, c.AnswerOverride ?? c.Question.Answer) is { } problem)
                    Error(SetupProblemKind.BadOptions, c.Key, $"{Label(c)}: a question with options: {problem}.");
                if (c.Special == SpecialKind.Cat)
                {
                    if (c.CatPrice is not > 0) Error(SetupProblemKind.CatWithoutPrice, c.Key, $"{Label(c)}: the Cat in a bag has no price.");
                    if (c.Question != null && excluded.Contains(c.Question.TopicId))
                        Error(SetupProblemKind.CatAuthorPlays, c.Key, $"{Label(c)}: the Cat's topic has a question by a person who plays today.");
                }
                if (c.PlayedBefore.Count > 0 && c.PlayedAt == null)
                    Warning(SetupProblemKind.PlayedBefore, c.Key, $"{Label(c)}: the question was played on {c.PlayedBefore[0].StartedAt.ToLocalTime():d} ({string.Join(", ", c.PlayedBefore[0].People)}).");
            }
        }
        // A row the fill could not place (too few free topics in the bank) leaves the round short of a topic.
        foreach (var (round, order) in RoundRows().Where(r => !cells.Any(c => c.Round == r.Round && c.TopicOrder == r.TopicOrder)))
            Error(SetupProblemKind.MissingTopic, new CellKey(round, order, 1), $"Round {round}, topic {order + 1}: no topic. Fill empty cells, or the bank has too few free topics for this round.");
        try { CheckSpecialLimits(cells); }
        catch (SetupRuleException e) { Error(SetupProblemKind.TooManySpecials, null, e.Message); }

        var final = board.Where(c => c.Key.IsFinal).ToList();
        var finalNeeded = session.Teams.Count + 1;
        if (final.Count == 0) Error(SetupProblemKind.NoFinal, null, "The final has no topic.");
        else if (final.Count != finalNeeded) Warning(SetupProblemKind.FinalCount, null, $"The final should have {finalNeeded} topics (one more than teams), it has {final.Count}.");

        if (session.Host == null) Warning(SetupProblemKind.NoHost, null, "No host is set.");
        foreach (var team in session.Teams)
        {
            if (string.IsNullOrWhiteSpace(team.Name)) Warning(SetupProblemKind.TeamWithoutName, null, $"Team {team.Index + 1} has no name.", team.Index);
            if (team.Members.Count == 0) Warning(SetupProblemKind.TeamWithoutPlayers, null, $"Team {team.Name} has no players.", team.Index);
        }

        return problems.OrderBy(p => p.IsError ? 0 : 1)
            .ThenBy(p => p.Cell?.Round ?? 99).ThenBy(p => p.Cell?.TopicOrder ?? 0).ThenBy(p => p.Cell?.Level ?? 0).ToList();
    }

    private static SessionNoteDto ToDto(GameSessionNote n) => new(
        n.Seq, n.At, (NoteKind)n.Kind, n.Text,
        n.Round is { } r && n.TopicOrder is { } o && n.Level is { } l ? new CellKey(r, o, l) : null, n.QuestionId);

    private static async Task<GameSessionNote> AddNoteAsync(
        SvoyaIgraDbContext db, Guid sessionId, NoteKind kind, CellKey? key, int? questionId, string text)
    {
        var seq = (await db.Set<GameSessionNote>().Where(n => n.SessionId == sessionId).MaxAsync(n => (int?)n.Seq) ?? 0) + 1;
        var note = new GameSessionNote
        {
            SessionId = sessionId, Seq = seq, At = DateTime.UtcNow, Kind = (int)kind, Text = text,
            Round = key?.Round, TopicOrder = key?.TopicOrder, Level = key?.Level, QuestionId = questionId,
        };
        db.Add(note);
        return note;
    }

    // ---- helpers ----

    private static async Task<GameSession> SessionAsync(SvoyaIgraDbContext db, Guid sessionId) =>
        await db.Set<GameSession>().FirstOrDefaultAsync(s => s.Id == sessionId)
        ?? throw new InvalidOperationException($"Session {sessionId} does not exist.");

    /// <summary>A session that may be changed here: not away (a package was exported, the away game owns it).</summary>
    private static async Task<GameSession> WritableSessionAsync(SvoyaIgraDbContext db, Guid sessionId)
    {
        var session = await SessionAsync(db, sessionId);
        if (session.AwayPackageId != null)
            throw new SetupLockedException("The game is away: a package was exported. Import its results, or cancel away to change it here.");
        return session;
    }

    private static SessionStatus StatusOf(GameSession s) =>
        s.FinishedAt != null ? SessionStatus.Played : s.StartedAt != null ? SessionStatus.Playing : SessionStatus.Prepared;

    private static string LangOf(GameSession s) => ParametersConfigParser.ToObject(s.ParametersConfig)?.Lang ?? "ru";

    /// <summary>People with their author's name; all of them when <paramref name="ids"/> is null.</summary>
    private static async Task<List<PersonDto>> PeopleAsync(SvoyaIgraDbContext db, IReadOnlyCollection<int>? ids)
    {
        var people = db.Set<Person>().AsNoTracking();
        if (ids != null) people = people.Where(p => ids.Contains(p.Id));
        return await people
            .Select(p => new PersonDto(p.Id, p.Name, p.AuthorId,
                db.Set<Author>().Where(a => a.Id == p.AuthorId).Select(a => a.Name).FirstOrDefault()))
            .ToListAsync();
    }

    private static async Task<List<SessionSummaryDto>> SummariesAsync(SvoyaIgraDbContext db, List<GameSession> sessions)
    {
        var ids = sessions.Select(s => s.Id).ToList();
        var teams = await db.Set<GameSessionTeam>().AsNoTracking().Where(t => ids.Contains(t.SessionId)).ToListAsync();
        var members = await db.Set<GameSessionTeamMember>().AsNoTracking().Where(m => ids.Contains(m.SessionId)).ToListAsync();
        var personIds = members.Select(m => m.PersonId)
            .Concat(sessions.Where(s => s.HostPersonId != null).Select(s => s.HostPersonId!.Value)).Distinct().ToList();
        var people = (await PeopleAsync(db, personIds)).ToDictionary(p => p.Id);

        return sessions.Select(s => new SessionSummaryDto(
            s.Id, s.CreatedAt, s.Name, LangOf(s), StatusOf(s),
            s.HostPersonId is { } h && people.TryGetValue(h, out var host) ? host : null,
            teams.Where(t => t.SessionId == s.Id).OrderBy(t => t.Index)
                .Select(t => new TeamDto(t.Index, t.Name, members
                    .Where(m => m.SessionId == s.Id && m.Index == t.Index && people.ContainsKey(m.PersonId))
                    .Select(m => people[m.PersonId]).OrderBy(p => p.Name).ToList()))
                .ToList(),
            s.AwayPackageId)).ToList();
    }
}
