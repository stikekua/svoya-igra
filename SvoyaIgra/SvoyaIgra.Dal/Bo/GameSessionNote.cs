namespace SvoyaIgra.Dal.Bo;

/// <summary>A note of a game: by the host, or written automatically for a replace or a text patch.</summary>
public class GameSessionNote
{
    public Guid SessionId { get; set; }
    public int Seq { get; set; }
    public DateTime At { get; set; }
    /// <summary>0 host, 1 auto.</summary>
    public int Kind { get; set; }
    public string Text { get; set; } = "";
    public int? Round { get; set; }
    public int? TopicOrder { get; set; }
    public int? Level { get; set; }
    public int? QuestionId { get; set; }
    /// <summary>Id of the note in an away journal: an import adds it once.</summary>
    public Guid? ExternalId { get; set; }
}
