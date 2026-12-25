namespace SvoyaIgra.Shared.Rules;

/// <summary>The board: three rounds of six topics with five levels, and the final, a round of its own with a level of its own.</summary>
public static class BoardRules
{
    public const int RoundsCount = 3;
    public const int TopicsPerRound = 6;
    public const int LevelsCount = 5;

    /// <summary>The round of the final in the database, the away packages and the results files; 0 there is before the first round.</summary>
    public const int FinalRound = 4;
    public const int FinalLevel = 6;

    /// <summary>The price of a cell of the rounds: level x 100 x round.</summary>
    public static int Price(int round, int level) => level * 100 * round;

    /// <summary>A cell for the host, in messages and notes.</summary>
    public static string CellName(int round, int level, string topicName) =>
        round == FinalRound ? $"Final · {topicName}" : $"Round {round} · {topicName} · {Price(round, level)}";
}
