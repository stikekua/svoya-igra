using SvoyaIgra.Dal.Bo;
using SvoyaIgra.Dal.Dto;

namespace SvoyaIgra.Dal.Services;

public interface IQuestionService
{
    public Task<QuestionDto?> GetQuestionAsync(int id);
    public Task<QuestionDto?> CreateQuestionAsync(CreateQuestionRequestDto request);
    /// <summary>The media only if they are named. Null: the question is gone.</summary>
    /// <exception cref="BankRuleException">The question could not be played so.</exception>
    public Task<QuestionDto?> UpdateQuestionAsync(UpdateQuestionRequestDto request);
    /// <summary>For good; the boards of games that have it lose it. Its files stay in the store. Null: it was gone already.</summary>
    public Task<QuestionDto?> DeleteQuestionAsync(int id);
    
    public Task<IEnumerable<QuestionDto>?> GetQuestionsByAuthorAsync(int authorId);
    public Task<IEnumerable<QuestionDto>?> GetQuestionsByTopicAsync(int topicId);

    public Task<QuestionDto?> SetQuestionMultimediaIdAsync(int id, string multimediaId);
}