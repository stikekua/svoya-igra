using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Tests.Infrastructure;

/// <summary>Builds question-bank rows for a test.</summary>
public sealed class Seed(TestDatabase db)
{
    private int? _authorId;

    public async Task<int> AuthorAsync(string name = "Seed Author")
    {
        await using var ctx = db.CreateContext();
        var author = new Author { Name = name };
        ctx.Add(author);
        await ctx.SaveChangesAsync();
        return author.Id;
    }

    /// <summary>A round topic with one question per given level (default: all five).</summary>
    public async Task<int> RoundTopicAsync(string name, string lang = "ru", params int[] levels)
    {
        if (levels.Length == 0) levels = [1, 2, 3, 4, 5];
        return await TopicAsync(name, lang, TopicDifficulty.Round, levels);
    }

    /// <summary>A complete round topic for these rounds.</summary>
    public Task<int> RoundTopicForAsync(TopicRounds rounds, string name) => TopicAsync(name, "ru", TopicDifficulty.Round, [1, 2, 3, 4, 5], rounds: rounds);

    /// <summary>A round topic with no questions at all.</summary>
    public Task<int> EmptyRoundTopicAsync(string name, string lang = "ru") =>
        TopicAsync(name, lang, TopicDifficulty.Round, []);

    /// <summary>A final topic, with one LevelFinal question or none.</summary>
    public Task<int> FinalTopicAsync(string name, string lang = "ru", bool withFinalQuestion = true) =>
        TopicAsync(name, lang, TopicDifficulty.Final,
            withFinalQuestion ? [(int)QuestionDifficulty.LevelFinal] : []);

    /// <summary>A round topic with all five levels, every question by the given author.</summary>
    public Task<int> RoundTopicByAsync(string name, int authorId, string lang = "ru") =>
        TopicAsync(name, lang, TopicDifficulty.Round, [1, 2, 3, 4, 5], authorId);

    /// <summary>A final topic whose final question is by the given author.</summary>
    public Task<int> FinalTopicByAsync(string name, int authorId, string lang = "ru") =>
        TopicAsync(name, lang, TopicDifficulty.Final, [(int)QuestionDifficulty.LevelFinal], authorId);

    /// <summary>One more question in an existing topic, e.g. by another author.</summary>
    public async Task<int> QuestionAsync(int topicId, int level, int authorId, string text,
        QuestionType type = QuestionType.Text, string? answer = null)
    {
        await using var ctx = db.CreateContext();
        var question = new Question
        {
            TopicId = topicId, AuthorId = authorId, Type = type, Difficulty = (QuestionDifficulty)level,
            Text = text, Answer = answer ?? $"{text} answer", MultimediaId = Guid.Empty.ToString(),
        };
        ctx.Add(question);
        await ctx.SaveChangesAsync();
        return question.Id;
    }

    /// <summary>Marks a session as away with a package, as an export does.</summary>
    public async Task AwayAsync(Guid sessionId, Guid packageId)
    {
        await using var ctx = db.CreateContext();
        var session = await ctx.Set<GameSession>().SingleAsync(s => s.Id == sessionId);
        session.AwayPackageId = packageId;
        session.AwayAt = DateTime.UtcNow;
        await ctx.SaveChangesAsync();
    }

    public async Task<int> PersonAsync(string name, int? authorId = null)
    {
        await using var ctx = db.CreateContext();
        var person = new Person { Name = name, AuthorId = authorId };
        ctx.Add(person);
        await ctx.SaveChangesAsync();
        return person.Id;
    }

    public async Task<List<int>> RoundTopicsAsync(int count, string lang = "ru", string prefix = "Round")
    {
        var ids = new List<int>();
        for (var i = 1; i <= count; i++) ids.Add(await RoundTopicAsync($"{prefix} {lang} {i}", lang));
        return ids;
    }

    private async Task<int> TopicAsync(string name, string lang, TopicDifficulty difficulty, int[] levels, int? authorId = null, TopicRounds rounds = TopicRounds.Any)
    {
        authorId ??= _authorId ??= await AuthorAsync();
        await using var ctx = db.CreateContext();
        var topic = new Topic { Name = name, Lang = lang, Difficulty = difficulty, Rounds = rounds };
        ctx.Add(topic);
        await ctx.SaveChangesAsync();
        foreach (var level in levels)
        {
            ctx.Add(new Question
            {
                TopicId = topic.Id,
                AuthorId = authorId.Value,
                Type = QuestionType.Text,
                Difficulty = (QuestionDifficulty)level,
                Text = $"{name} question {level}",
                Answer = $"{name} answer {level}",
                MultimediaId = Guid.Empty.ToString(),
            });
        }
        await ctx.SaveChangesAsync();
        return topic.Id;
    }
}
