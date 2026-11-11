namespace SvoyaIgra.Dal.Bo;

/// <summary>A person in a team of a game. <see cref="PersonId"/> points to QBank, without a foreign key.</summary>
public class GameSessionTeamMember
{
    public Guid SessionId { get; set; }
    public int Index { get; set; }
    public int PersonId { get; set; }
}
