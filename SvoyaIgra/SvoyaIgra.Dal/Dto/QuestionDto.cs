using SvoyaIgra.Dal.Bo;
using System.Text.Json.Serialization;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Dal.Dto
{
    public class QuestionDto
    {
        public int Id { get; set; }

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public QuestionType Type { get; set; }

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public QuestionDifficulty Difficulty { get; set; }

        public int TopicId { get; set; }
        public int AuthorId { get; set; }

        public string Text { get; set; }

        public string MultimediaId { get; set; }

        public string Answer { get; set; }
    }

    /// <summary>A topic that comes into the bank with its first question. One of the same name, language and kind that is there already is taken instead.</summary>
    public sealed record NewTopicDto(string Name, string Lang, TopicDifficulty Difficulty, TopicRounds Rounds = TopicRounds.Any);

    public class CreateQuestionRequestDto
    {
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public QuestionType Type { get; set; }

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public QuestionDifficulty Difficulty { get; set; }

        /// <summary>The topic is not in the bank yet: it is stored with the question, both or none. <see cref="TopicId"/> does not count then.</summary>
        public NewTopicDto? NewTopic { get; set; }

        public int TopicId { get; set; }
        public int AuthorId { get; set; }

        public string Text { get; set; }

        public string MultimediaId { get; set; }

        public string Answer { get; set; }
    }

    public class UpdateQuestionRequestDto
    {
        public int Id { get; set; }

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public QuestionType Type { get; set; }

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public QuestionDifficulty Difficulty { get; set; }

        /// <summary>As in <see cref="CreateQuestionRequestDto"/>.</summary>
        public NewTopicDto? NewTopic { get; set; }

        public int TopicId { get; set; }
        public int AuthorId { get; set; }

        public string Text { get; set; }

        /// <summary>Other files; null: those it has.</summary>
        public string? MultimediaId { get; set; }

        public string Answer { get; set; }
    }
}
