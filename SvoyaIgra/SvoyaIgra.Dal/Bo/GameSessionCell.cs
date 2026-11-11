namespace SvoyaIgra.Dal.Bo;

/// <summary>
/// One cell of a game's board. Round 1-3 and level 1-5; the final is round 4, level 6.
/// TopicId and QuestionId point to QBank, without foreign keys (a deleted question is caught by the check).
/// A Cat keeps the cell's topic in TopicId and its question from another topic in QuestionId.
/// </summary>
public class GameSessionCell
{
    public Guid SessionId { get; set; }
    public int Round { get; set; }
    public int TopicOrder { get; set; }
    public int Level { get; set; }
    public int TopicId { get; set; }
    public int? QuestionId { get; set; }
    /// <summary>0 regular, 1 Cat, 2 Auction (the values of the Game's SpecialityTypesEnum).</summary>
    public int Special { get; set; }
    public int? CatPrice { get; set; }
    public string? TextOverride { get; set; }
    public string? AnswerOverride { get; set; }
    /// <summary>The final question that is played (one cell of round 4).</summary>
    public bool IsChosen { get; set; }
    public DateTime? PlayedAt { get; set; }
}
