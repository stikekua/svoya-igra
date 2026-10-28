using Microsoft.EntityFrameworkCore;
using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;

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

    public Task<QuestionDto?> UpdateQuestionAsync(UpdateQuestionRequestDto request)
    {
        throw new NotImplementedException();
    }

    public Task<QuestionDto?> DeleteQuestionAsync(int id)
    {
        throw new NotImplementedException();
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
