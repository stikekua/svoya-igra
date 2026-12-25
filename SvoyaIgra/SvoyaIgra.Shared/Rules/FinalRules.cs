namespace SvoyaIgra.Shared.Rules;

/// <summary>The steps of the final once its topic is chosen, in the order the host goes through them.</summary>
public enum FinalStage
{
    /// <summary>The play screen shows the topic; the players bet, the host writes the bets down.</summary>
    Bets,
    /// <summary>The question is on the play screen.</summary>
    Question,
    /// <summary>The time runs, or has run out: the players write, then the host listens to the answers.</summary>
    Time,
    /// <summary>The right answer is on the play screen; the host marks who was right.</summary>
    Answer,
}

/// <summary>Who bets in the final, how much, and which step can follow.</summary>
public static class FinalRules
{
    /// <summary>Only a player with points plays the final.</summary>
    public static bool CanBet(int score) => score > 0;

    /// <summary>A bet is from 1 to the score; null is none written down.</summary>
    public static bool IsBet(int? bet, int score) => bet >= 1 && bet <= score;

    /// <summary>The question comes after every bet, the time and the answer after the question; back is always possible.</summary>
    public static bool CanGo(FinalStage from, FinalStage to, bool betsMissing) =>
        to == FinalStage.Bets || from != FinalStage.Bets || (to == FinalStage.Question && !betsMissing);

    /// <summary>✓ and ✗ not before the question was shown: during the bets they would only be a wrong click.</summary>
    public static bool CanScore(FinalStage stage) => stage != FinalStage.Bets;
}
