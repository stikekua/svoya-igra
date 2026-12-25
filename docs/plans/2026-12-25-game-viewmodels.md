# Tests of the whole game without a window, and GameViewModel in parts (step 3 of 3)

**Before:** the rules (`2026-12-25-game-rules.md`) and the services (`2026-12-25-game-services.md`) are out of `GameViewModel`.

## What changed the plan

The plan of step 2 said that `GameViewModel` could not be tested without WPF until it is cut. That was wrong. Everything its
constructor asks for can be replaced now; a trial made it on an ordinary thread, without a window or an `Application`, and played 30
questions with the right scores (2 s, nearly all of it writing the results file). So the tests come first, and the cuts are made under them.

## Where it can be cut (counted 2026-12-25, 2745 lines)

| Part | Lines | Bindings | Uses in GameSmoke | Used by the rest | |
|---|---|---|---|---|---|
| Buttons: connection, messages, their log, button test | 300 | 31 | 44 | 15 | cut |
| Score history (texts and statistics) | 150 | 5 | 5 | few | cut |
| Countdowns: topic and price, question, final | 170 | 20 | 51 | 10 | cut |
| Final: strikes, bets, steps | 380 | 51 | 118 | 24 | cut |
| The open question: answer, options, special, pictures | 500 | 58 | 67 | 39, and it uses 35 | stays |
| Phases, players, score, board | 1070 | 197 | 415 | | stays |

The open question and the rest of the round use each other in about 60 places: who answers, for how much, whether anybody may still
answer. Two classes there would only call each other. They stay one, about 1800 lines, in files by topic as today.

## Steps

Each a commit of its own; the game works after every one, and the work can stop after any of them. **Steps 1 and 2 are the ones worth
doing in any case.**

### 1. `SvoyaIgra.Game.Tests`: a game without a window

A test project of its own (`net10.0-windows`, because the Game is WPF; `SvoyaIgra.Tests` stays as it is). `TestGame` makes a
`GameViewModel` with services that remember what they were asked, an in-memory setup service and a board of made-up questions.

Tests, as the host plays:

- a round: right, wrong, next in the queue, the last one in the queue, nobody; manual selection; auto close and auto next off;
- a Cat, an Auction, a Daily Double, a question with options: who may answer, the amount, the end;
- the queue from messages as the hub sends them, a spare button in a game for three;
- corrections; who chooses next, also after a restart from the results file;
- the final from the strikes to Results, once closed, once scored;
- each phase tells the media, the windows and the setup service what it should, and an error in one of them does not stop the game.

About 40 tests. `GameSmoke` keeps what only it can see: that the views show it, sizes and fonts, real files, the database.
`docs/local/check-all.ps1` runs them too.

### 2. `ButtonsViewModel`

Connection, status, address, log, `Start` / `Next` / `Reset`, the button test. It knows neither the game nor the players:
it says what came (`QueueChanged`, `StatusChanged`), and who is selected is decided by `GameViewModel`. The connection comes through a small interface
(`Connect`, `Send`, `Dispose`, four events), so the tests need no server.

**This is the place for `SGStatus` and `SGFalsestart`** of the hub (`dev-buttons`, `2026-12-25-hub-status.md`): a feature of its own,
after this step.

### 3. `HistoryViewModel`

Reads the results, changes nothing.

### 4. `Countdown`

The arithmetic (left, fraction, time is up) without a timer in `Shared/Rules`, with the time given from outside; a small view model with
the WPF timer around it, one for the topic and price, one for the question and the final.

### 5. `FinalViewModel`

Strikes, bets, steps. What it needs of the game goes through an interface: the players, record a score, show the answer, start and stop
the time, mark the cell. The most bindings and checks to rename, so last.

### 6. Close

`CLAUDE.md`, the numbers, one full run.

## Names

The bindings get the part in front, `{Binding Buttons.Status}`, or a panel gets the part as its `DataContext` where all of it belongs
there. A wrong name in a binding is no compiler error, but the smoke run has failed on every one of them since `WpfTrace`.

## Not in it

- Commands and names with typing errors (`PlayMediaInQustionCommand`, `AutoCloseuestionOnPositiveAnswer`): only in what moves anyway.
- `QuestionsSetupViewModel` (1209 lines): its rules are already in `ISessionSetupService`, and it has its tests there.

## Checking

Per step: all tests without a database (seconds), then the parts of the smoke run the step touches, once. The full run once at the end. With
step 1 a mistake in the game shows in seconds instead of two minutes, and the smoke run is needed less often from then on.

## Done (2026-12-26)

- Step 1: 55 tests in two seconds. Eight mistakes put into the game on purpose were each caught by the test meant for them.
- Step 2: `ButtonsViewModel` with 14 tests; `GameViewModel` from 2745 to 2552 lines. The button test stayed in `GameViewModel`: it belongs to the
  phases and shows the queue with the players. A message that is no queue is only logged now, so a hub with `SGStatus` does no harm to
  this version of the Game.
- Step 3: `HistoryViewModel`. Step 4: `Shared/Rules/Countdown` and `CountdownViewModel`, one for the topic and price (`IntroTime`), one for the
  question and the final (`QuestionTime`). The clock comes from outside, so a test lets the time run out without waiting.
- The names with typing errors were corrected after all, in a commit of their own.
- Step 5: `FinalViewModel`; what it needs of the game is `IFinalGame`, eight members.
- `GameViewModel` has 2056 lines now, from 2745: more than the 1800 of the plan, which had counted the button test and the settings of
  the times out of it. The open question stays in it, as planned. 86 tests of the whole game; six more mistakes on purpose were caught.

## What it gives

Step 1: the game itself under test. Steps 2 to 5: `GameViewModel` from 2745 to about 1800 lines and four parts with one job each.
