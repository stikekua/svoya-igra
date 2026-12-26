using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Dal.Services;

public class QuestionService : IQuestionService
{
    private readonly IDbContextFactory<SvoyaIgraDbContext> _dbContextFactory;

    public QuestionService(IDbContextFactory<SvoyaIgraDbContext> dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public async Task<QuestionDto?> GetQuestionAsync(int id)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var questions = await db.Set<Question>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id);

        return questions?.ToDto();
    }

    public async Task<QuestionDto?> CreateQuestionAsync(CreateQuestionRequestDto request)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var question = new Question
        {
            Type = request.Type,
            Difficulty = request.Difficulty,
            TopicId = request.TopicId,
            AuthorId = request.AuthorId,
            Text = request.Text,
            MultimediaId = request.MultimediaId,
            Answer = request.Answer
        };
        if (request.NewTopic is { } topic) question.Topic = await TopicForAsync(db, topic);
        db.Set<Question>().Add(question);
        await db.SaveChangesAsync();
        return question.ToDto();
    }

    public async Task<QuestionDto?> SetQuestionMultimediaIdAsync(int id, string multimediaId)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var question = await db.Set<Question>().FirstOrDefaultAsync(t => t.Id == id);
        if (question == null) return null;

        question.MultimediaId = multimediaId;
        await db.SaveChangesAsync();
        return question.ToDto();
    }

    public async Task<QuestionDto?> UpdateQuestionAsync(UpdateQuestionRequestDto request)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var question = await db.Set<Question>().FirstOrDefaultAsync(q => q.Id == request.Id);
        if (question == null) return null;
        var topic = request.NewTopic is { } wanted ? await TopicForAsync(db, wanted)
            : await db.Set<Topic>().FirstOrDefaultAsync(t => t.Id == request.TopicId)
            ?? throw new BankRuleException("Этой темы больше нет в базе");
        if (QuestionCheck.ProblemsOf(topic.Difficulty, request.Type, request.Difficulty, request.Text, request.Answer) is { Count: > 0 } problems)
            throw new BankRuleException($"Вопрос не сохранён: {string.Join("; ", problems)}");

        (question.Topic, question.AuthorId, question.Type, question.Difficulty) = (topic, request.AuthorId, request.Type, request.Difficulty);
        if (request.MultimediaId != null) question.MultimediaId = request.MultimediaId;
        (question.Text, question.Answer) = (request.Text.Trim(), request.Answer.Trim());
        await db.SaveChangesAsync();
        return question.ToDto();
    }

    /// <summary>The topic of this name, language and kind, or a new one: it is stored with what the caller stores.</summary>
    private static async Task<Topic> TopicForAsync(SvoyaIgraDbContext db, NewTopicDto wanted)
    {
        var name = wanted.Name.Trim();
        if (name.Length is 0 or > DbConstants.StringLength) throw new BankRuleException($"Имя темы: от 1 до {DbConstants.StringLength} символов");
        if (!Enum.IsDefined(wanted.Rounds) || (wanted.Difficulty == TopicDifficulty.Final && wanted.Rounds != TopicRounds.Any))
            throw new BankRuleException($"У темы «{name}» не может быть таких раундов");
        return await db.Set<Topic>().OrderBy(t => t.Id).FirstOrDefaultAsync(t => t.Name.ToLower() == name.ToLower() && t.Lang == wanted.Lang && t.Difficulty == wanted.Difficulty)
            ?? db.Add(new Topic { Name = name, Lang = wanted.Lang, Difficulty = wanted.Difficulty, Rounds = wanted.Rounds }).Entity;
    }

    public async Task<QuestionDto?> DeleteQuestionAsync(int id)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var question = await db.Set<Question>().FirstOrDefaultAsync(q => q.Id == id);
        if (question == null) return null;
        db.Remove(question);
        await db.SaveChangesAsync();
        return question.ToDto();
    }

    public async Task<IEnumerable<QuestionDto>?> GetQuestionsByAuthorAsync(int authorId)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var questions = await db.Set<Question>()
            .Where(q => q.AuthorId == authorId)
            .AsNoTracking()
            .ToListAsync();

        return questions.Select(q => q.ToDto()).ToList();
    }

    public async Task<IEnumerable<QuestionDto>?> GetQuestionsByTopicAsync(int topicId)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var questions = await db.Set<Question>()
            .Where(q => q.TopicId == topicId)
            .AsNoTracking()
            .ToListAsync();

        return questions.Select(q => q.ToDto()).ToList();
    }
}
