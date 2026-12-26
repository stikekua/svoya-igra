using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Entities;
using System.Xml.Linq;

namespace SvoyaIgra.Dal.Services;

public interface ITopicService
{
    public Task<TopicDto?> GetTopicAsync(int id);
    public Task<TopicDto?> GetTopicAsync(string name);
    public Task<TopicDto?> CreateTopicAsync(string name, TopicDifficulty difficulty);
    public Task<TopicDto?> CreateTopicAsync(string name, TopicDifficulty difficulty, string lang, TopicRounds rounds = TopicRounds.Any);

    /// <summary>Changes the bank: every game prepared from now on. Boards that have the topic keep it.</summary>
    public Task SetRoundsAsync(int id, TopicRounds rounds);
    /// <summary>A round topic stays one and a final topic too: their questions have other levels.</summary>
    /// <exception cref="BankRuleException">The name is empty, too long or taken.</exception>
    public Task UpdateTopicAsync(int id, string name, string lang, TopicRounds rounds);
    /// <exception cref="BankRuleException">It has questions, or is on the board of a game that is not over.</exception>
    public Task DeleteTopicAsync(int id);
    /// <summary>The questions of one topic go into another, on the boards of the games too; the first topic is deleted.</summary>
    /// <exception cref="BankRuleException">Another language or kind, or both are on the board of a game that is not over.</exception>
    public Task MergeTopicsAsync(int fromId, int intoId);

    public IEnumerable<TopicDto> GetAllTopics();
}