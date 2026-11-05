namespace SvoyaIgra.Dal.Bo;

/// <summary>A player of a recorded game, from its results file. Key: session and index (0 = Red … 3 = Yellow).</summary>
public class GameSessionPlayer
{
    public Guid SessionId { get; set; }
    public int Index { get; set; }
    public string Name { get; set; } = "";
    public string Color { get; set; } = "";
}
