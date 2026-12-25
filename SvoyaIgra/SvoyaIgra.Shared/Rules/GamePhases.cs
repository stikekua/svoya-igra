using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Shared.Rules;

/// <summary>What decides which phase comes next, besides the phase itself.</summary>
/// <param name="IsRoundQuestionOpen">A question of a round: it has to be closed first.</param>
/// <param name="CanOpenFinal">One final topic is left.</param>
public sealed record PhaseState(bool IsRoundQuestionOpen, bool IsFinalQuestionOpen, bool HasFinalTopics, bool CanOpenFinal);

/// <summary>The order of the game, for Next and Back.</summary>
public static class GamePhases
{
    /// <summary>Order of Back / Next. PreGame is not in it: after Start the setup is the Setup overlay.</summary>
    public static IReadOnlyList<GamePhaseEnum> Order { get; } =
    [
        GamePhaseEnum.GameIntro, GamePhaseEnum.TopicsPreview,
        GamePhaseEnum.FirstRoundIntro, GamePhaseEnum.FirstRound,
        GamePhaseEnum.SecondRoundIntro, GamePhaseEnum.SecondRound,
        GamePhaseEnum.ThirdRoundIntro, GamePhaseEnum.ThirdRound,
        GamePhaseEnum.FinalRoundIntro, GamePhaseEnum.FinalRound, GamePhaseEnum.Results,
    ];

    /// <summary>Phase names as on the cockpit's phase radio buttons.</summary>
    public static string Name(GamePhaseEnum phase) => phase switch
    {
        GamePhaseEnum.PreGame => "PreGame",
        GamePhaseEnum.GameIntro => "Game Intro",
        GamePhaseEnum.TopicsPreview => "Topics preview",
        GamePhaseEnum.FirstRoundIntro => "1st round Intro",
        GamePhaseEnum.FirstRound => "1st round",
        GamePhaseEnum.SecondRoundIntro => "2nd round Intro",
        GamePhaseEnum.SecondRound => "2nd round",
        GamePhaseEnum.ThirdRoundIntro => "3rd round Intro",
        GamePhaseEnum.ThirdRound => "3rd round",
        GamePhaseEnum.FinalRoundIntro => "Final round Intro",
        GamePhaseEnum.FinalRound => "Final round",
        GamePhaseEnum.Results => "Results",
        _ => phase.ToString(),
    };

    /// <summary>The phase after (+1) or before (−1); null when there is none, or something has to be done first.</summary>
    public static GamePhaseEnum? Step(GamePhaseEnum phase, int direction, PhaseState state)
    {
        if (state.IsFinalQuestionOpen) return direction > 0 ? GamePhaseEnum.Results : GamePhaseEnum.FinalRound;
        if (state.IsRoundQuestionOpen) return null;
        // Strikes first: Next opens the final question once one topic is left.
        if (phase == GamePhaseEnum.FinalRound)
            return direction < 0 ? GamePhaseEnum.FinalRoundIntro : state.CanOpenFinal ? GamePhaseEnum.Question : null;
        var i = Order.TakeWhile(p => p != phase).Count();
        if (i == Order.Count) return null;
        for (i += direction; i >= 0 && i < Order.Count; i += direction)
        {
            if (Order[i] == GamePhaseEnum.FinalRound && !state.HasFinalTopics) continue; // no empty final on the play screen
            return Order[i];
        }
        return null;
    }

    /// <summary>1–3 for the boards, <see cref="GameResultsFile.FinalRound"/> for the final; null for a phase that keeps the round before it.</summary>
    public static int? RoundOf(GamePhaseEnum phase) => phase switch
    {
        GamePhaseEnum.FirstRound => 1,
        GamePhaseEnum.SecondRound => 2,
        GamePhaseEnum.ThirdRound => 3,
        GamePhaseEnum.FinalRoundIntro or GamePhaseEnum.FinalRound => GameResultsFile.FinalRound,
        _ => null,
    };
}
