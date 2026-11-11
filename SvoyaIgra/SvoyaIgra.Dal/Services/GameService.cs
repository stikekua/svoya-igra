using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Helpers;
using SvoyaIgra.Shared.Entities;
using System.Linq;
using SvoyaIgra.Shared.Constants;

namespace SvoyaIgra.Dal.Services;

public class GameService : IGameService
{
    internal static readonly QuestionDifficulty[] RoundLevels =
    {
        QuestionDifficulty.Level1,
        QuestionDifficulty.Level2,
        QuestionDifficulty.Level3,
        QuestionDifficulty.Level4,
        QuestionDifficulty.Level5
    };

    private readonly IDbContextFactory<SvoyaIgraDbContext> _dbContextFactory;

    public GameService(IDbContextFactory<SvoyaIgraDbContext> dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public async Task<Guid> CreateGameAsync(string lang)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var game = new GameSession();
        game.CreatedAt = DateTime.UtcNow;

        var parameters = new ParametersConfig {
            Lang = lang
        };

        game.ParametersConfig = ParametersConfigParser.ToString(parameters);

        db.Set<GameSession>().Add(game);
        await db.SaveChangesAsync();
        return game.Id;
    }

    public async Task<Guid> GetLastGameAsync()
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var game = await db.Set<GameSession>().AsNoTracking().OrderByDescending(g => g.CreatedAt).FirstOrDefaultAsync();
        return game?.Id ?? Guid.Empty;
    }

    public async Task<IEnumerable<TopicDto>> GetTopicsAsync(Guid gameId)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var game = await db.Set<GameSession>().FirstOrDefaultAsync(g => g.Id == gameId);
        var topics = new List<TopicDto>();

        if (game == null) return topics; //game does not exist

        var topicConfig = TopicConfigParser.ToObject(game.TopicsConfig);
        var parametersConfig = ParametersConfigParser.ToObject(game.ParametersConfig);
        var lang = parametersConfig != null ? parametersConfig.Lang : "ru";

        if (topicConfig?.RoundTopicIds != null && topicConfig?.RoundTopicIds.Count() == GameConstants.Round.TopicsCount) //topic once generated, return it
        {
            var idsList = topicConfig.RoundTopicIds.ToList();
            topics.AddRange((await db.Set<Topic>()
                .Where(t => idsList.Contains(t.Id))
                .ToListAsync())
                .Select(t => t.ToDto())
            );

            topics = topics.OrderBy(t => idsList.IndexOf(t.Id)).ToList();
        }
        else //new topic set
        {
            topics.AddRange((await ValidRoundTopics(db, lang)
                .OrderBy(x => Guid.NewGuid()).Take(GameConstants.Round.TopicsCount)
                .ToListAsync())
                .Select(t => t.ToDto())
            );

            if (topicConfig == null) topicConfig = new TopicConfig();
            topicConfig.RoundTopicIds = topics.Select(t => t.Id).ToList();
            game.TopicsConfig = TopicConfigParser.ToString(topicConfig);
            await db.SaveChangesAsync();
        }

        foreach (var topic in topics)
        {
            var questions = new List<QuestionDto>();
            foreach (var questionDifficulty in RoundLevels)
            {
                questions.Add((await db.Set<Question>()
                    .Where(q => q.TopicId == topic.Id && q.Difficulty == questionDifficulty)
                    .OrderBy(x => Guid.NewGuid())
                    .FirstAsync()).ToDto()
                    );
            }
            topic.Questions = questions;
        }

        return topics;
    }

    public async Task<IEnumerable<TopicDto>> GetTopicsFinalAsync(Guid gameId)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var game = await db.Set<GameSession>().FirstOrDefaultAsync(g => g.Id == gameId);
        var topics = new List<TopicDto>();

        if (game == null) return topics; //game does not exist

        var topicConfig = TopicConfigParser.ToObject(game.TopicsConfig);
        var parametersConfig = ParametersConfigParser.ToObject(game.ParametersConfig);
        var lang = parametersConfig != null ? parametersConfig.Lang : "ru";

        if (topicConfig?.FinalTopicIds != null && topicConfig?.FinalTopicIds.Count() == GameConstants.Final.TopicsCount) //topic once generated, return it
        {
            var idsList = topicConfig.FinalTopicIds.ToList();
            topics.AddRange((await db.Set<Topic>()
                .Where(t => idsList.Contains(t.Id))
                .ToListAsync())
                .Select(t => t.ToDto())
            );

            topics = topics.OrderBy(t => idsList.IndexOf(t.Id)).ToList();
        }
        else
        {
            //only topics that have a final question, otherwise the final round has nothing to ask
            topics.AddRange((await db.Set<Topic>()
                .Where(t => t.Difficulty == TopicDifficulty.Final && t.Lang == lang &&
                            db.Set<Question>().Any(q => q.TopicId == t.Id && q.Difficulty == QuestionDifficulty.LevelFinal))
                .OrderBy(x => Guid.NewGuid()).Take(GameConstants.Final.TopicsCount)
                .ToListAsync())
                .Select(t => t.ToDto())
            );

            if (topicConfig == null) topicConfig = new TopicConfig();
            topicConfig.FinalTopicIds = topics.Select(t => t.Id).ToList();
            game.TopicsConfig = TopicConfigParser.ToString(topicConfig);
            await db.SaveChangesAsync();
        }

        var topicsWithQuestion = new List<TopicDto>();
        foreach (var topic in topics)
        {
            var question = await db.Set<Question>()
                .Where(q => q.TopicId == topic.Id && q.Difficulty == QuestionDifficulty.LevelFinal)
                .OrderBy(x => Guid.NewGuid())
                .FirstOrDefaultAsync();
            if (question == null) continue; //e.g. the question was deleted after the topic set was saved
            topic.Questions = new List<QuestionDto> { question.ToDto() };
            topicsWithQuestion.Add(topic);
        }

        return topicsWithQuestion;
    }

    public async Task<TopicDto> GetCatQuestionAsync(Guid gameId)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var game = await db.Set<GameSession>().AsNoTracking().FirstOrDefaultAsync(g => g.Id == gameId);
        if (game == null) return null; //game does not exist

        var topicConfig = TopicConfigParser.ToObject(game.TopicsConfig);
        var parametersConfig = ParametersConfigParser.ToObject(game.ParametersConfig);
        var lang = parametersConfig != null ? parametersConfig.Lang : "ru";

        if (topicConfig?.RoundTopicIds == null) return null; //topics not generated

        //only a round topic outside this game's round that has a question, as the final does
        var roundTopicIds = topicConfig.RoundTopicIds.ToList();
        var topicEntity = await db.Set<Topic>()
            .Where(t => !roundTopicIds.Contains(t.Id) && t.Difficulty == TopicDifficulty.Round && t.Lang == lang &&
                        db.Set<Question>().Any(q => q.TopicId == t.Id))
            .OrderBy(x => Guid.NewGuid())
            .FirstOrDefaultAsync();
        if (topicEntity == null) return null; //no free topic with a question

        var question = await db.Set<Question>()
            .Where(q => q.TopicId == topicEntity.Id)
            .OrderBy(x => Guid.NewGuid())
            .FirstOrDefaultAsync();
        if (question == null) return null; //the question was deleted meanwhile

        var topic = topicEntity.ToDto();
        topic.Questions = new List<QuestionDto> { question.ToDto() };

        return topic;
    }

    /// <summary>Round topics of the language that have at least one question of every level 1-5.</summary>
    internal static IQueryable<Topic> ValidRoundTopics(SvoyaIgraDbContext db, string lang)
    {
        var completeTopicIds = db.Set<Question>()
            .Where(q => RoundLevels.Contains(q.Difficulty))
            .GroupBy(q => q.TopicId)
            .Where(g => g.Select(q => q.Difficulty).Distinct().Count() == RoundLevels.Length)
            .Select(g => g.Key);

        return db.Set<Topic>()
            .Where(t => t.Difficulty == TopicDifficulty.Round && t.Lang == lang && completeTopicIds.Contains(t.Id));
    }
}
