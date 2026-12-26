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
    public Task<TopicDto?> UpdateTopicAsync(int id, string name, TopicDifficulty difficulty);
    public Task<TopicDto?> DeleteTopicAsync(int id);

    public IEnumerable<TopicDto> GetAllTopics();
}