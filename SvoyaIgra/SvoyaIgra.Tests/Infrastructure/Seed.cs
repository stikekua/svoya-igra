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

    /// <summary>A round topic with no questions at all.</summary>
    public Task<int> EmptyRoundTopicAsync(string name, string lang = "ru") =>
        TopicAsync(name, lang, TopicDifficulty.Round, []);

    /// <summary>A final topic, with one LevelFinal question or none.</summary>
    public Task<int> FinalTopicAsync(string name, string lang = "ru", bool withFinalQuestion = true) =>
        TopicAsync(name, lang, TopicDifficulty.Final,
            withFinalQuestion ? [(int)QuestionDifficulty.LevelFinal] : []);

    public async Task<List<int>> RoundTopicsAsync(int count, string lang = "ru", string prefix = "Round")
    {
        var ids = new List<int>();
        for (var i = 1; i <= count; i++) ids.Add(await RoundTopicAsync($"{prefix} {lang} {i}", lang));
        return ids;
    }

    private async Task<int> TopicAsync(string name, string lang, TopicDifficulty difficulty, int[] levels)
    {
        _authorId ??= await AuthorAsync();
        await using var ctx = db.CreateContext();
        var topic = new Topic { Name = name, Lang = lang, Difficulty = difficulty };
        ctx.Add(topic);
        await ctx.SaveChangesAsync();
        foreach (var level in levels)
        {
            ctx.Add(new Question
            {
                TopicId = topic.Id,
                AuthorId = _authorId.Value,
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
