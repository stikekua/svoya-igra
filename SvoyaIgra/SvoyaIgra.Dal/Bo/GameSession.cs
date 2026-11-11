namespace SvoyaIgra.Dal.Bo;

public class GameSession
{
    public Guid Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? ParametersConfig { get; set; } //TODO not null
    public string? TopicsConfig { get; set; }
    public string? Name { get; set; }
    public int? HostPersonId { get; set; }
    /// <summary>Set once when the game leaves PreGame; the board is locked after it.</summary>
    public DateTime? StartedAt { get; set; }
    /// <summary>Set once when the game first enters Results.</summary>
    public DateTime? FinishedAt { get; set; }
    /// <summary>The package exported for an away game; while set, the session is frozen at home.</summary>
    public Guid? AwayPackageId { get; set; }
    /// <summary>When the package was exported (UTC).</summary>
    public DateTime? AwayAt { get; set; }
}