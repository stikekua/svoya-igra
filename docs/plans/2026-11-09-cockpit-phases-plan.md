# Cockpit phases (round board, final): Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The Game cockpit gets Back / Next phase buttons, a lamp queue, a Score correction overlay, a game log, type/special icons on the round board, a bets table for the final, and a text answer on the play screen; each phase shows only what it needs.

**Architecture:** All state stays in the singleton `GameViewModel` (new properties and commands, like the question panel and the button test). New cockpit pieces are UserControls in `Views/Cockpit/`; `CockpitWindow.xaml` is rearranged into a status row, a phase row and three columns. View-model work comes first, each task pinned by checks in `SvoyaIgra.GameSmoke` (the Game is WPF; `SvoyaIgra.Tests` cannot reference it); the layout task comes last.

**Tech Stack:** .NET 10, WPF, the Game app's own `ViewModelBase` / `RelayCommand`, WebSocketSharp via `SvoyaIgra.WebSocketProvider`.

**Spec:** `docs/plans/2026-11-09-cockpit-phases.md`

## Global Constraints

- `GamePhaseEnum` values do not change.
- Existing `GameViewModel` commands keep their names and behaviour (GameSmoke drives them); the Manual path (select a player, + / − in Standard control) keeps working.
- Results go to the file only through `GameResultsRecorder.RecordScore` / `RecordQuestionClosed`; file format unchanged.
- Score correction writes a Score event with `Question = null`, even while a question is open.
- Final bet writes a Score event with the final question and round `GameResultsFile.FinalRound` (4); bet 0 writes nothing.
- Next from the final writes one `QuestionClosed` for the final, never a second one per game file; Back writes nothing.
- Button protocol, firmware, play screen (except the text answer) do not change.
- UI text stays English, like the rest of the cockpit.
- Run the game and GameSmoke with LocalDB, never Azure: `ConnectionStrings__SvoyaIgraDbContext='Server=(localDb)\MSSQLLocalDB;Database=SvoyaIgra;Trusted_Connection=True;TrustServerCertificate=True'`, `Database__Provider=SqlServer`, `MultimediaStore__Provider=Local`, `MultimediaStore__RootPath=C:\SvoyaIgra\MultimediaStore`. Stop any running Game / WSTestServer first (port 81, locked bin).

## Review Focus

1. Back from Results to the final, then Next again: still exactly one `QuestionClosed` for the final in the results file. Pinned in Task 1 (smoke).
2. Reloading the same game session after final bets: the bet rows come back locked, no second Score per player. Pinned in Task 5 (VM rebuilds rows from `_results.Current`, smoke rebuilds and checks).
3. Score correction while a question is open: the event has no question, the selected player and the queue stay as they were. Pinned in Task 4.
4. A text answer left shown, then the next question opens: the play screen shows the new question text, not the old answer. Pinned in Task 2.
5. No final question loaded (default LocalDB has none): Next from Final round Intro lands on Results, no empty question on the play screen. Pinned in Task 1.

---

### Task 1: Back / Next through the phases

**Files:**
- Modify: `SvoyaIgra/SvoyaIgra.Game/ViewModels/GameViewModel.cs`
- Modify: `SvoyaIgra/SvoyaIgra.Game/Views/CockpitWindow.xaml` (phase row only)
- Modify: `SvoyaIgra/SvoyaIgra.GameSmoke/Program.cs`

**Interfaces:**
- Produces (on `GameViewModel`):
  - `static IReadOnlyList<GamePhaseEnum> PhaseOrder` = GameIntro, TopicsPreview, FirstRoundIntro, FirstRound, SecondRoundIntro, SecondRound, ThirdRoundIntro, ThirdRound, FinalRoundIntro, FinalRound, Results
  - `bool HasFinalQuestion` — `!string.IsNullOrWhiteSpace(FinalQuestion?.QuestionText)`
  - `bool IsFinalQuestionOpen` — `IsQuestion && _resultsRound == GameResultsFile.FinalRound`
  - `GamePhaseEnum? NextPhase`, `GamePhaseEnum? BackPhase` (null = button disabled), `string NextPhaseLabel`, `string BackPhaseLabel` ("Next: 2nd round Intro ▶", "◀ Back: 1st round Intro"; names as on the radio buttons)
  - `RelayCommand NextPhaseCommand`, `BackPhaseCommand` (CanExecute = the phase is not null)

- [ ] **Step 1: Smoke checks.** Replace `vm.ChangeGamePhaseCommand.Execute(phase)` in the phase loop with `vm.NextPhaseCommand.Execute(null)` (keep `StartGameCommand` for GameIntro), after `Check(vm.NextPhase == phase, ...)` and `Check(vm.NextPhaseLabel.Contains(<radio name>), ...)`. Add:
  - On GameIntro: `Check(vm.BackPhase == null && !vm.BackPhaseCommand.CanExecute(null))`.
  - On 1st round Intro: Back → TopicsPreview, then Next → back to 1st round Intro.
  - In an open round question (in `PlayQuestion`): `Check(!vm.NextPhaseCommand.CanExecute(null) && !vm.BackPhaseCommand.CanExecute(null))`.
  - The smoke loads no final question: Next from FinalRoundIntro → `GamePhase == Results`, `Views()` has no `TextQuestion`; Back from Results → FinalRoundIntro. (Task 5 adds the in-memory final and the close-once check.)
  - Phase radio of `GamePhase` is checked (find the RadioButton by content in the cockpit, `IsChecked == true`).
- [ ] **Step 2: Build GameSmoke** → FAIL: `NextPhaseCommand` not defined.
- [ ] **Step 3: Implement.** Next/Back step through `PhaseOrder` from `GamePhase`; in the final question (`IsFinalQuestionOpen`) Back = FinalRoundIntro, Next = Results; in another open question both null; PreGame and Question outside the final: null. Without `HasFinalQuestion`, FinalRound is skipped both ways. Next from the final: if `_results.Current` has no `QuestionClosed` with `Round == FinalRound`, `RecordQuestionClosed(FinalRound, ResultsQuestionOf(CurrentQuestion), Players)`; then `ChangeGamePhaseMethod(Results)`. `GamePhase` setter and `FinalQuestion` setter notify the five properties. In `CockpitWindow.xaml`: bind each phase RadioButton's `IsChecked` to `GamePhase` (one-way, via a converter comparing to its enum value; the final radio is checked while `IsFinalQuestionOpen`), and add the Back / Next buttons to the right of the radios, Next styled as the primary button.
- [ ] **Step 4: Run GameSmoke** (env from Global Constraints) → exit 0, `PASSED`.
- [ ] **Step 5: Commit** `Cockpit: Back / Next through the game phases`.

### Task 2: Text answer on the play screen

**Files:**
- Modify: `GameViewModel.cs`, `Views/Questions/TextQuestion.xaml`, `Views/CockpitWindow.xaml` (question panel: text type row), `Views/CockpitWindow.xaml.cs` (key A)
- Modify: `SvoyaIgra.GameSmoke/Program.cs`

**Interfaces:**
- Produces: `bool IsTextAnswerShown` (notifying); `RelayCommand ShowTextAnswerCommand`, `ShowTextQuestionCommand` (CanExecute: `IsQuestion && CurrentQuestion.QuestionType == Text`).

- [ ] **Step 1: Smoke checks** in `PlayQuestion` for a Text question, after the intro: `Texts("TextQuestion")` contains `q.QuestionText`; `ShowTextAnswerCommand` → contains `q.QuestionAnswer`, not the text; `ShowTextQuestionCommand` → text again; then leave the answer shown before closing. On the next opened Text question: `!vm.IsTextAnswerShown` and the text is shown. Screenshot `svoyaigra-smoke-text-answer.png` once.
- [ ] **Step 2: Build** → FAIL: `ShowTextAnswerCommand` not defined.
- [ ] **Step 3: Implement.** `OpenQuestionMethod` and `CloseQuestionMethod` set `IsTextAnswerShown = false`; entering FinalRound too. `TextQuestion.xaml` shows `CurrentQuestion.QuestionAnswer` instead of `QuestionText` while `IsTextAnswerShown` (same style; DataTrigger swaps the bound text or two TextBlocks with visibility). Question panel: for a Text question a row "Show question" / "Show answer  (A)" like the picture row; `CockpitWindow.xaml.cs` maps `Key.A` to `ShowTextAnswerCommand` while the panel is shown.
- [ ] **Step 4: Run GameSmoke** → `PASSED`.
- [ ] **Step 5: Commit** `Play screen: answer of a text question`.

### Task 3: Game log

**Files:**
- Create: `SvoyaIgra/SvoyaIgra.Game/Views/Cockpit/GameLogPanel.xaml` (+ `.xaml.cs`)
- Modify: `GameViewModel.cs`, `SvoyaIgra.GameSmoke/Program.cs`

**Interfaces:**
- Produces: `public sealed record GameLogEntry(DateTime At, string Text, string? PlayerName, string? ColorCode)`; `ObservableCollection<GameLogEntry> GameLog` (newest at index 0, in memory only); `void Log(string text, int? player = null)` private.

- [ ] **Step 1: Smoke checks** at the end of the run: `vm.GameLog` has entries containing `"Phase: 1st round"`, `"opened"` with a played question's topic and price, `"closed"`, a score entry `"+"`/`"−"` with Blue's name, `"Ready"`, `"Queue: "` with Blue then Red, `"Buttons connected"`, `"Button test"`; entries ordered newest first by `At`.
- [ ] **Step 2: Build** → FAIL: `GameLog` not defined.
- [ ] **Step 3: Implement** `Log` calls: `GamePhase` setter (phase name, skip Question), `OpenQuestionMethod` ("<topic> <price> opened"), `CloseQuestionMethod` and the final close ("… closed"), `RecordScoreChange` ("<name> +400 (600)"; suffix " correction" / " final" from Tasks 4/5), `SetReadyForAnswersMethod` ("Ready (RCA)"), `ResetButtonsStateMethod` ("Reset"), queue changes in the `ButtonsMessageText` setter ("Queue: Blue, Red", only when the name list changes), connect / `Wss_Closed`, button test start / end. Marshal to the UI dispatcher (WS events arrive off the UI thread). `GameLogPanel` lists entries: time `HH:mm` grey, text, the player name in the player's colour.
- [ ] **Step 4: Run GameSmoke** → `PASSED`.
- [ ] **Step 5: Commit** `Cockpit: game log`.

### Task 4: Score correction overlay

**Files:**
- Create: `Views/Cockpit/ScoreCorrectionPanel.xaml` (+ `.xaml.cs`)
- Modify: `GameViewModel.cs`, `Views/CockpitWindow.xaml` (overlay host + status row button), `Views/CockpitWindow.xaml.cs` (Esc), `SvoyaIgra.GameSmoke/Program.cs`

**Interfaces:**
- Produces: `bool IsScoreCorrectionShown`; `int CorrectionPlayerIndex` (-1 = none); `int CorrectionAmount`; `IReadOnlyList<int> CorrectionQuickAmounts`; `string CorrectionPreview` ("Anna: 0 → 400"); commands `ShowScoreCorrectionCommand` (CanExecute: `IsGameStarted` and no Setup, button test or shown question panel), `HideScoreCorrectionCommand`, `SelectCorrectionPlayerCommand(int)`, `SetCorrectionAmountCommand(int)`, `ApplyCorrectionCommand("+"|"-")` (CanExecute: player chosen, amount > 0).

- [ ] **Step 1: Smoke checks.** On the 1st round board: Show; `CorrectionQuickAmounts` equals the prices of the board columns (first topic's question prices); select Green, amount = second quick amount, `+` → Green's score up by it; `-` → back. Open a question, `DismissQuestionPanelCommand`, Show, select Yellow, `+` 100 → selected player and `AnswerQueue` unchanged. Hide, close question. Results file: the correction events have `Question == null` (count them; add to `_scoreChanges`). `Show` not executable while the question panel is shown. Screenshot `svoyaigra-smoke-score-correction.png`.
- [ ] **Step 2: Build** → FAIL.
- [ ] **Step 3: Implement.** Quick amounts: the prices of the current round board (`CurrentRoundQuestions[0].Questions` prices); outside a round, the round in `ActualRoundGamePhase`. Apply changes `Players[i].Score`, notifies `Players`, records through a new `RecordScoreChange(int player, int delta, ResultsQuestion? question, string logSuffix)` overload (the old one keeps its behaviour) with `question: null`, logs " correction". It never touches selection, mode, queue or buttons. Panel: four player tiles (colour, name, score; chosen one framed), amount box, quick buttons, + / −, preview, ✕; Esc closes.
- [ ] **Step 4: Run GameSmoke** → `PASSED`.
- [ ] **Step 5: Commit** `Cockpit: Score correction overlay`.

### Task 5: Final bets

**Files:**
- Create: `Views/Cockpit/FinalBetsPanel.xaml` (+ `.xaml.cs`), `SvoyaIgra/SvoyaIgra.Game/Metadata/FinalBetRow.cs`
- Modify: `GameViewModel.cs`, `SvoyaIgra.GameSmoke/Program.cs`

**Interfaces:**
- Produces: `FinalBetRow : ViewModelBase` with `int PlayerIndex`, `string Name`, `string ColorCode`, `int Score`, `int Bet`, `bool IsPlaying` (Score > 0), `bool IsLocked`, `string ResultText`; `ObservableCollection<FinalBetRow> FinalBets` (rebuilt on entering the final question); `RelayCommand FinalBetCorrectCommand(FinalBetRow)`, `FinalBetWrongCommand(FinalBetRow)` (CanExecute: playing, not locked, 0 ≤ Bet ≤ Score).

- [ ] **Step 1: Smoke checks.** On FinalRoundIntro, first keep Task 1's pin as a property check: with no final question loaded, `vm.NextPhase == Results`. Then, if the DB gave no final question, set `vm.FinalQuestion = new Question("Smoke", "Final text", "Final answer", 0)` (in memory, like the Cat) and check `vm.NextPhase == FinalRound`; Task 1's walk to Results without a final becomes this property check. In the final: one player with score ≤ 0 has `!IsPlaying` (set a score to 0 with Score correction first if none is); a playing row with Bet > Score → commands disabled; Bet = Score/2, correct → score + bet, row locked, `ResultText` has the new score; another row wrong → minus; a row with Bet 0 correct → locked, no event. Rebuild (`Back` to FinalRoundIntro, `Next`): applied rows still locked. Next → Results: one `QuestionClosed` with Round 4; Back, Next again → still one. Results counts in the existing check include the bet events and the final close. Screenshot `svoyaigra-smoke-final-bets.png`.
- [ ] **Step 2: Build** → FAIL.
- [ ] **Step 3: Implement.** Rows from `Players`; `IsLocked` if `_results.Current` has a Score event with `Round == FinalRound`, `Question != null`, `Player == i`, or after a click this session (bet 0). Apply: score ± bet, `RecordScoreChange(i, ±bet, ResultsQuestionOf(FinalQuestion), " final")`, lock, `ResultText = "+1000 → 2800"`. Panel: final topic, text, answer, final music buttons and the type block; table as in the spec.
- [ ] **Step 4: Run GameSmoke** → `PASSED`.
- [ ] **Step 5: Commit** `Cockpit: bets table for the final`.

### Task 6: Round board icons and legend

**Files:**
- Create: `Views/Cockpit/RoundBoard.xaml` (+ `.xaml.cs`) — the board and its legend, replacing the DataGrid in `CockpitWindow.xaml`
- Create: `SvoyaIgra/SvoyaIgra.Game/ViewModels/Helpers/QuestionTypeIconConverter.cs` (Text → null, Picture 🖼, PictureSeries 🎞, Musical 🎵, Video 🎬) and `SpecialityIconConverter.cs` (Cat 🐱, Auction 🔨)
- Modify: `Views/CockpitWindow.xaml`, `SvoyaIgra.GameSmoke/Program.cs`

- [ ] **Step 1: Smoke checks** on the 1st round board: `Views()` contains `RoundBoard`; `Texts("RoundBoard")` contains the legend words `Picture`, `Picture series`, `Musical`, `Video`, `Cat in a bag`, `Auction`, `played`; after the first played question, re-open it with `OpenQuestionCommand` from the board (same object) → question phase, close again (counts as a played question for the results check). Screenshot `svoyaigra-smoke-round-board.png`.
- [ ] **Step 2: Build / run** → FAIL on the missing `RoundBoard` view.
- [ ] **Step 3: Implement.** Topic rows × price cells, each cell a Button (`OpenQuestionCommand`, parameter the question): blue `#1d4ed8` with yellow price; played (`NotYetAsked == false`) grey `#9ca3af`, light text, icons at 60 % opacity, still enabled; type icon in a white circle with a 1.5 px `#0f172a` ring at top-left, special icon in an `#f97316` circle with the same ring at top-right; no tooltip. Legend below in one wrap row. Keep the Viewbox scaling of today's board.
- [ ] **Step 4: Run GameSmoke** → `PASSED`.
- [ ] **Step 5: Commit** `Cockpit: question type and special icons on the round board`.

### Task 7: Cockpit layout by phase, lamps, blocks by type

**Files:**
- Create: `Views/Cockpit/QueueLamps.xaml` (+ `.xaml.cs`)
- Modify: `Views/CockpitWindow.xaml` (and `Views/Questions` only if a block moves), `CLAUDE.md` (Game app cockpit bullets), `SvoyaIgra.GameSmoke/Program.cs`

**Interfaces:**
- Consumes: everything above; `AnswerQueue` (`AnswerQueueEntry(Position, Name, ColorCode, IsCurrent)`).
- Produces: `bool IsRoundBoardPhase` (FirstRound / SecondRound / ThirdRound or a round question) and `bool IsDisplayOnlyPhase` (intros, TopicsPreview, Results) on `GameViewModel`, notified from `GamePhase`.

- [ ] **Step 1: Smoke checks.**
  - Round board and round question: `Views()` has `QueueLamps`, `RoundBoard`, `GameLogPanel`; no TextBox bound to `ButtonsMessageText` visible in the cockpit.
  - Lamps: after Blue then Red presses, `Texts("QueueLamps")` has "1. <Blue name>" and "2. <Red name>"; the empty slots show "—".
  - Blocks by type: for each opened question exactly one type block is visible (Text block for Text, Picture block for Picture, …); none on the board; the final music block only in the final.
  - Intros / TopicsPreview / Results: no `RoundBoard`, no `QueueLamps`; `GameLogPanel` visible; Results has the History button.
  - Final: `FinalBetsPanel` visible, Standard control hidden.
  - Screenshots of the cockpit on the board and in the final.
- [ ] **Step 2: Run GameSmoke** → FAIL on the new view checks.
- [ ] **Step 3: Implement.** Status row: Playscreen, Buttons, then Score correction, Button test, Setup, Close app. Phase row from Task 1. Three columns (left 1fr, middle 1.25fr, right ~240): left players (selection mode, player toggles as today) + `RoundBoard`; middle `QueueLamps` (four 40 px lamps in player colours, current framed and glowing, grey "—" when empty; Ready (RCA) / Next / Reset under them), current question info, Standard control, the type block (new Text block with Show question / Show answer); right `GameLogPanel`. The "Button message" TextBox leaves the cockpit (raw messages stay in the Setup buttons log). Phase visibility via `IsRoundBoardPhase`, `IsDisplayOnlyPhase`, `IsFinalQuestionOpen`. The Speciality GroupBoxes become Visible only for their type (Collapsed otherwise), the final music block only with `IsFinalQuestionOpen`. Update `CLAUDE.md` cockpit bullets: Back / Next, Score correction, game log, final bets, text answer (A).
- [ ] **Step 4: Run GameSmoke** → `PASSED`. Then by hand with `Btn.WSTestServer` + `Btn.ButtonClient`: a round with presses (lamps), a correction, the final bets.
- [ ] **Step 5: Commit** `Cockpit: layout by phase, queue lamps, blocks by question type`.

### Task 8: Question timer bars (added on the host's request)

**Files:**
- Create: `SvoyaIgra/SvoyaIgra.Game/Views/Questions/QuestionTimerBars.xaml` (+ `.xaml.cs`)
- Modify: `GameViewModel.cs`, `Views/PlayScreenWindow.xaml`, `Views/Cockpit/SetupPanel.xaml`, `Views/CockpitWindow.xaml` (question panel header), `SvoyaIgra.GameSmoke/Program.cs`, `CLAUDE.md`

**Interfaces:**
- Produces: `int QuestionTimerSeconds` (default 30, clamped 5–300), `bool IsQuestionTimerRunning`, `double QuestionTimeFraction` (1 → 0), `int QuestionTimeLeft` (whole seconds, rounded up), `string QuestionTimerColor` (`#22C55E` > 50 %, `#F59E0B` > 20 %, else `#EF4444`).

- [ ] **Step 1: Smoke checks.** PreGame: `QuestionTimerSeconds == 30`, `Texts("SetupPanel")` has "6. Timer". First question: set 2 s; once the question shows, `IsQuestionTimerRunning`, `QuestionTimerBars` visible, the fraction falls; then it stops by itself and the log has "Time is up"; set back to 30. Every round question: running once shown, stopped after close. The final: not running. Screenshot `svoyaigra-smoke-timer.png`.
- [ ] **Step 2: Build / run** → FAIL.
- [ ] **Step 3: Implement.** Start in the intro timer's tick (after `HideQuestionIntro`) and in `CloseSpecialIntroMethod` (round question only); stop in `CloseQuestionMethod` and when the phase leaves Question. `DispatcherTimer` at 100 ms with a `Stopwatch`. Bars: four rectangles at the play screen edges, `ScaleTransform` from the centre bound to the fraction.
- [ ] **Step 4: Run GameSmoke** → `PASSED`.
- [ ] **Step 5: Commit** `Play screen: question timer bars`.
