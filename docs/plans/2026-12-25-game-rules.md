# The rules of the game out of GameViewModel (step 1 of 3)

**Goal:** what happens in the game (whose turn, which phase comes next, what + and − do) is decided by classes without WPF
that tests check in milliseconds. Today only `GameSmoke` with real windows can check it, in two minutes.

**Where:** `SvoyaIgra.Shared/Rules`. No new project: Shared has no WPF, the tests already see it, and `QuestionChooser`,
`ChoiceQuestion` and the themes went the same way.

**How:** one rule at a time, each a commit of its own. The rule class takes plain values (player index, score, topic order)
and returns a decision; `GameViewModel` asks it, carries the decision out and notifies the views. The game works after
every commit, and the work can stop after any of them.

## What does not change

- Names of the properties and commands of `GameViewModel`: neither the bindings nor the checks of `GameSmoke` change.
  The one exception is the namespace of `GamePhaseEnum` (step 1).
- What the game does. A bug found on the way gets its own commit, never one with a move.
- The results file, the database, the package of an away game, the button protocol.
- The region `WS` and `ButtonMessageDecoder`: `SGStatus` and `SGFalsestart` of the hub (branch `dev-buttons`,
  `2026-12-25-hub-status.md`) come there next.

## Steps

### 1. Phases: `GamePhases`

From `Phase navigation` (`PhaseOrder`, `PhaseName`, `StepPhase`) and the round number in the setter of `GamePhase`.
`GamePhaseEnum` moves to Shared with it (38 uses in 6 XAML files, a mechanical change the compiler checks).

```csharp
public sealed record PhaseState(bool IsRoundQuestionOpen, bool IsFinalQuestionOpen, bool HasFinalTopics, bool CanOpenFinal);

public static class GamePhases
{
    public static IReadOnlyList<GamePhaseEnum> Order { get; }
    public static string Name(GamePhaseEnum phase);
    public static GamePhaseEnum? Step(GamePhaseEnum phase, int direction, PhaseState state);
    /// <summary>1–3, 4 for the final, null for a phase that keeps the round before it.</summary>
    public static int? RoundOf(GamePhaseEnum phase);
}
```

Tests: Next walks through the whole game, and Back the same way; without final topics the strike screen is skipped; an open
round question has neither; on the strike screen Next waits for one topic left; from the final question Next is Results and
Back the strikes; PreGame has neither. Smoke part: `final`.

### 2. Strikes of the final: `FinalStrikes`

From `GameViewModel.Final.cs`: `_strikes`, `_strikeOrder`, `_finalOpened`. `FinalTopic` stays the row the views show.

```csharp
public sealed class FinalStrikes
{
    public void SetTopics(IReadOnlyList<int> orders, int? played); // keeps the strikes of topics still there
    public bool CanStrike { get; }
    public bool CanOpen { get; }
    public int? Last { get; }                                      // the one topic left
    public int? Turn(IReadOnlyList<int> scores);                   // the player who strikes now
    public bool Strike(int order, IReadOnlyList<int> scores);
    public int? Undo();                                            // the topic that is back
    public int? StruckBy(int order);
    public bool IsStruck(int order);
    public void Open();
    public void Reset();
}
```

Tests: the lowest score first, equal ones by index; the order is fixed by the first strike and free again when it is undone;
more topics than players go round again; the last topic cannot be struck; a replaced topic keeps the strikes of the others;
a played topic (after a crash) is the final at once; after Open neither a strike nor Undo. Smoke part: `final`.

### 3. Bets and steps of the final: `FinalRules`

From `FinalBetRow`, `CanApplyFinalBet`, `CanGoFinalStep`. `FinalStage` moves to Shared.

```csharp
public static class FinalRules
{
    public static bool CanBet(int score);                          // above 0
    public static bool IsBet(int? bet, int score);                 // 1..score
    public static bool CanGo(FinalStage from, FinalStage to, bool betsMissing);
}
```

Tests: 0, 1, the score, one more, null; a player with 0 or less; the question waits for the bets, the time and the answer for
the question, back is always possible, with nobody who can bet nothing waits. Smoke part: `final`.

### 4. Amount of a special question: `SpecialBid`

From `GameViewModel.Special.cs`: `SpecialAmountOptions`, the parsing and the limits in `SpecialHint`.

```csharp
public enum SpecialKind { Cat, Auction, DailyDouble }

public sealed record SpecialBid(SpecialKind Kind, int Price, IReadOnlyList<int> RoundPrices)
{
    public static int? Parse(string text);
    public IReadOnlyList<(string Label, int Amount)> Options(int? score);
    public (int Low, int High) Usual(int score);                   // outside of it the host is only told
}
```

An enum of its own: `CellSpecial` belongs to the Dal, which Shared cannot see, and `SpecialityTypesEnum` of the Game is bound in
the views. `GameViewModel` translates in one place.

Tests: Cat, lowest and highest price; Auction, the price and All in only above it; Daily Double, up to the score or the highest
price; "", "0", "-5", "abc", "1800 " are no amount. Smoke parts: `specials`, `bids`.

### 5. + and −: `AnswerRules`

The most valuable and the most delicate: `ChangePlayerScoreMethod` and `ChooseOption`. Last, when the pattern is settled.

```csharp
public sealed record AnswerSituation(bool IsRight, bool HasOptions, bool IsDecided, bool IsSpecial, bool IsManual,
    bool AutoClose, bool AutoNext, bool IsLastInQueue);

public sealed record AnswerOutcome(bool Close, bool RevealRight, bool StopTimer, bool Deselect, bool AskNext, bool ClearAmount);

public static class AnswerRules
{
    public static AnswerOutcome After(AnswerSituation situation);
}
```

`GameViewModel` keeps the order that matters: the score is recorded before the question is closed.

Tests, one row each: right: closes with auto close, stays open without; with options lights the right one up and stays open with
its price. Wrong: the next in the queue is asked; the last in the queue is deselected as well; without auto next nothing;
in Manual only deselected; a special question and the last option left stop the time and nobody else answers.
Smoke parts: `rounds`, `specials`.

### 6. Close

`CLAUDE.md`: rules go to `Shared/Rules` with a test, `GameViewModel` only asks. One full run.

## Checking

- Every step: its tests, a build without new warnings, and the one or two smoke parts named above, once.
- The full run once, at the end.
- A smoke part that fails is explained before it is run again.

## Done (2026-12-25)

All six steps. 75 tests on the rules; `GameViewModel` went from 3450 to 3309 lines, less than the 300 expected below: what
carries a decision out and notifies the views stays there. Differences from the steps above: `SpecialBid.Remark` instead of
`Usual`, and `FinalRules.CanScore`.

## What it gives

About 40 tests on rules that have none, and about 300 lines fewer in `GameViewModel`. It stays large (about 3100 lines of 3450): the
size goes down in the next two steps.

- **Step 2:** the players of sound and video, and the message boxes, behind interfaces (`IPlayScreenMedia`, `IHostMessages`):
  99 uses of `MediaElement` and 49 of `MessageBox` leave the view model.
- **Step 3:** what is left becomes view models for the round, the final and the buttons, and then the names in the bindings change.

Each has a plan of its own when its turn comes.
