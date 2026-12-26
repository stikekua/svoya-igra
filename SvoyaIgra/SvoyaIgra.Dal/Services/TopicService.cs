using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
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

    public Task<TopicDto?> UpdateTopicAsync(int id, string name, TopicDifficulty difficulty)
    {
        throw new NotImplementedException();
    }
    public Task<TopicDto?> DeleteTopicAsync(int id)
    {
        throw new NotImplementedException();
    }
}
