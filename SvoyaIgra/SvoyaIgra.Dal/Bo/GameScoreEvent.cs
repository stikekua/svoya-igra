using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Dal.Bo;

/// <summary>
/// One event of a results file: a score change or a closed question. Key: session and Seq, so
/// importing the same file again adds nothing. The question is stored as the game showed it.
/// </summary>
public class GameScoreEvent
{
    public Guid SessionId { get; set; }
    public int Seq { get; set; }
    public DateTime At { get; set; }
    public ResultsEventKind Kind { get; set; }
    public int Round { get; set; }
    public int? Player { get; set; }
    public int Delta { get; set; }
    public int? ScoreAfter { get; set; }
    public string? Topic { get; set; }
    public int? Price { get; set; }
    public string? QuestionType { get; set; }
    public string? Special { get; set; }
}
