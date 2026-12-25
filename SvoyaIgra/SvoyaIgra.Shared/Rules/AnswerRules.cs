namespace SvoyaIgra.Shared.Rules;

/// <summary>What the host's + or − meets.</summary>
/// <param name="HasOptions">A question with options is open.</param>
/// <param name="IsDecided">Its right option is on the screen: nobody answers any more.</param>
/// <param name="IsSpecial">A Cat, an Auction or a Daily Double: one player answers it.</param>
/// <param name="IsManual">The host picks who answers, not the buttons.</param>
/// <param name="AutoClose">A question is open and closes by itself after a right answer.</param>
/// <param name="AutoNext">After a wrong answer the next one in the queue answers.</param>
/// <param name="IsLastInQueue">Nobody pressed after the player who answered.</param>
public sealed record AnswerSituation(bool IsRight, bool HasOptions = false, bool IsDecided = false, bool IsSpecial = false,
    bool IsManual = false, bool AutoClose = false, bool AutoNext = false, bool IsLastInQueue = false);

/// <summary>What follows once the score is changed and recorded.</summary>
/// <param name="AskNext">The buttons select the next one in the queue.</param>
/// <param name="ClearAmount">The amount goes to 0, so that a second + gives nothing.</param>
public sealed record AnswerOutcome(bool RevealRight = false, bool Close = false, bool StopTimer = false, bool Deselect = false,
    bool AskNext = false, bool ClearAmount = false);

/// <summary>What happens after a right or a wrong answer.</summary>
public static class AnswerRules
{
    public static AnswerOutcome After(AnswerSituation s)
    {
        // With options the right one lights up and the question stays open, with its price, until everybody saw it.
        if (s.IsRight)
            return s.HasOptions
                ? new AnswerOutcome(RevealRight: true, Deselect: true)
                : new AnswerOutcome(Close: s.AutoClose, ClearAmount: true, Deselect: s.IsManual);

        // Nobody else answers a special question or the last option left.
        if (s.IsSpecial || s.IsDecided) return new AnswerOutcome(StopTimer: true, Deselect: true);
        if (s.IsManual) return new AnswerOutcome(Deselect: true);
        // After the last press the server has no next one and repeats its message, so nothing would deselect.
        return s.AutoNext ? new AnswerOutcome(AskNext: true, Deselect: s.IsLastInQueue) : new AnswerOutcome();
    }
}
