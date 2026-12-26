using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;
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
        var topic = await db.Set<Topic>().AsNoTracking().FirstOrDefaultAsync(t => t.Id == request.TopicId)
            ?? throw new BankRuleException("Этой темы больше нет в базе");
        if (QuestionCheck.ProblemsOf(topic.Difficulty, request.Type, request.Difficulty, request.Text, request.Answer) is { Count: > 0 } problems)
            throw new BankRuleException($"Вопрос не сохранён: {string.Join("; ", problems)}");

        (question.TopicId, question.AuthorId, question.Type, question.Difficulty) = (request.TopicId, request.AuthorId, request.Type, request.Difficulty);
        (question.Text, question.Answer) = (request.Text.Trim(), request.Answer.Trim());
        await db.SaveChangesAsync();
        return question.ToDto();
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
