namespace SvoyaIgra.Dal.Bo;

/// <summary>A team of a prepared game. Key: session and index (0 = Red … 3 = Yellow). The name is cosmetic.</summary>
public class GameSessionTeam
{
    public Guid SessionId { get; set; }
    public int Index { get; set; }
    public string Name { get; set; } = "";
}
