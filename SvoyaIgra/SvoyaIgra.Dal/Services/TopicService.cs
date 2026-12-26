using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal.Services;

public class TopicService : ITopicService
{
    private readonly IDbContextFactory<SvoyaIgraDbContext> _dbContextFactory;

    public TopicService(IDbContextFactory<SvoyaIgraDbContext> dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public IEnumerable<TopicDto> GetAllTopics()
    {
        using var db = _dbContextFactory.CreateDbContext();
        var topics = db.Set<Topic>().AsNoTracking().ToList();

        return topics.Select(t => t.ToDto()).ToList();
    }

    public async Task<TopicDto?> GetTopicAsync(int id)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var topic = await db.Set<Topic>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id);

        return topic?.ToDto();
    }

    public async Task<TopicDto?> GetTopicAsync(string name)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        //case-insensitive on every provider (SQL Server already is by default, PostgreSQL is not)
        var topic = await db.Set<Topic>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Name.ToLower() == name.ToLower());

        return topic?.ToDto();
    }

    public Task<TopicDto?> CreateTopicAsync(string name, TopicDifficulty difficulty)
    {
        return CreateTopicAsync(name, difficulty, "ru");
    }

    public async Task<TopicDto?> CreateTopicAsync(string name, TopicDifficulty difficulty, string lang, TopicRounds rounds = TopicRounds.Any)
    {
        CheckRounds(name, difficulty, rounds);
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var topic = new Topic
        {
            Name = name,
            Difficulty = difficulty,
            Lang = lang,
            Rounds = rounds,
        };
        db.Set<Topic>().Add(topic);
        await db.SaveChangesAsync();
        return topic.ToDto();
    }

    public async Task SetRoundsAsync(int id, TopicRounds rounds)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var topic = await db.Set<Topic>().FirstOrDefaultAsync(t => t.Id == id) ?? throw new SetupRuleException("This topic no longer exists.");
        CheckRounds(topic.Name, topic.Difficulty, rounds);
        topic.Rounds = rounds;
        await db.SaveChangesAsync();
    }

    private static void CheckRounds(string name, TopicDifficulty difficulty, TopicRounds rounds)
    {
        if (!Enum.IsDefined(rounds)) throw new SetupRuleException($"{name}: {(int)rounds} is not a choice of rounds.");
        if (difficulty == TopicDifficulty.Final && rounds != TopicRounds.Any) throw new SetupRuleException($"{name} is a final topic: it has no round.");
    }

    public async Task UpdateTopicAsync(int id, string name, string lang, TopicRounds rounds)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var topic = await TopicAsync(db, id);
        name = name.Trim();
        if (name.Length is 0 or > DbConstants.StringLength) throw new BankRuleException($"Имя темы: от 1 до {DbConstants.StringLength} символов");
        if (await db.Set<Topic>().AnyAsync(t => t.Id != id && t.Name.ToLower() == name.ToLower() && t.Lang == lang && t.Difficulty == topic.Difficulty))
            throw new BankRuleException($"Тема «{name}» уже есть. Чтобы объединить их, выберите «Влить в…»");
        CheckRounds(name, topic.Difficulty, rounds);
        (topic.Name, topic.Lang, topic.Rounds) = (name, lang, rounds);
        await db.SaveChangesAsync();
    }

    public async Task DeleteTopicAsync(int id)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var topic = await TopicAsync(db, id);
        if (await db.Set<Question>().AnyAsync(q => q.TopicId == id)) throw new BankRuleException($"В теме «{topic.Name}» есть вопросы");
        if (await OpenGamesOfAsync(db, id) is [var game, ..]) throw new BankRuleException($"Тема «{topic.Name}» стоит на доске игры «{game.Name}»");
        db.Remove(topic);
        await db.SaveChangesAsync();
    }

    public async Task MergeTopicsAsync(int fromId, int intoId)
    {
        if (fromId == intoId) throw new BankRuleException("Это одна и та же тема");
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var (from, into) = (await TopicAsync(db, fromId), await TopicAsync(db, intoId));
        if (from.Lang != into.Lang || from.Difficulty != into.Difficulty) throw new BankRuleException("Влить можно только в тему того же языка и вида");
        var games = (await OpenGamesOfAsync(db, fromId)).IntersectBy((await OpenGamesOfAsync(db, intoId)).Select(g => g.Id), g => g.Id).ToList();
        if (games.Count > 0) throw new BankRuleException($"Обе темы стоят на доске игры «{games[0].Name}»: тема была бы на ней дважды. Доиграйте её или замените там одну из тем");

        foreach (var question in await db.Set<Question>().Where(q => q.TopicId == fromId).ToListAsync()) question.TopicId = intoId;
        foreach (var cell in await db.Set<GameSessionCell>().Where(c => c.TopicId == fromId).ToListAsync()) cell.TopicId = intoId;
        db.Remove(from);
        await db.SaveChangesAsync(); // the only write: everything or nothing
    }

    private static async Task<Topic> TopicAsync(SvoyaIgraDbContext db, int id) =>
        await db.Set<Topic>().FirstOrDefaultAsync(t => t.Id == id) ?? throw new BankRuleException("Этой темы больше нет в базе");

    /// <summary>Games that are not over with the topic on their board, also as the source of a Cat.</summary>
    private static async Task<List<(Guid Id, string Name)>> OpenGamesOfAsync(SvoyaIgraDbContext db, int topicId)
    {
        var games = await db.Set<GameSession>().Where(s => s.FinishedAt == null && db.Set<GameSessionCell>().Any(c => c.SessionId == s.Id
                && (c.TopicId == topicId || db.Set<Question>().Any(q => q.Id == c.QuestionId && q.TopicId == topicId))))
            .Select(s => new { s.Id, s.Name, s.CreatedAt }).ToListAsync();
        return games.Where(g => !AutomaticGames.Has(g.Name)).Select(g => (g.Id, g.Name ?? $"{g.CreatedAt.ToLocalTime():dd.MM.yyyy}")).ToList();
    }
}
