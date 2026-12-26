using CsvHelper.Configuration.Attributes;

namespace SvoyaIgra.ImportCSV.Dto;

public class CsvQuestion
{
    //Round;TopicNo;Topic;QuestionDifficulty;QuestionType;Question;Answer;MultimediaId[;Rounds]

    /// <summary>1 for a round topic, 2 for a final one (TopicDifficulty).</summary>
    public int Round { get; set; }
    public int TopicNo { get; set; }
    public string Topic { get; set; }
    public int QuestionDifficulty { get; set; }
    public string QuestionType { get; set; }
    public string Question { get; set; }
    public string Answer { get; set; }
    public string? MultimediaId { get; set; }

    /// <summary>The rounds the topic is for, a number of TopicRounds: 1, 2, 3, 12, 23; empty for any. The column can be missing.</summary>
    [Optional]
    public string? Rounds { get; set; }

}