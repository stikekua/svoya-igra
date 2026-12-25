namespace SvoyaIgra.Shared.Entities;

/// <summary>What a cell of the board has besides its question. The numbers are stored in the database and in the away packages.</summary>
public enum SpecialKind
{
    None = 0,
    /// <summary>A cat in a bag: another topic, played by whom the host says.</summary>
    Cat = 1,
    Auction = 2,
    DailyDouble = 3,
}
