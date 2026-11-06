# Cockpit setup screen and button test: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** In the Game app, the PreGame phase of the cockpit becomes a step-by-step setup screen, player names show live on the play screen, and a button test runs before the game and between questions, in the cockpit and on the play screen.

**Architecture:** All state lives in the singleton `GameViewModel` (new properties and commands, like the question panel from commit `89f1b54`). The setup steps are one UserControl used twice: as the cockpit's PreGame screen and as a "Setup" overlay during the game. The button test is a flag, not a phase; overlays in both windows bind to it. Checks are added to `SvoyaIgra.GameSmoke` (the Game project is WPF; `SvoyaIgra.Tests` cannot reference it).

**Tech Stack:** .NET 10, WPF, the Game app's own `ViewModelBase` / `RelayCommand`, WebSocketSharp via `SvoyaIgra.WebSocketProvider`.

**Spec:** `docs/plans/2026-11-06-cockpit-setup-and-button-test.md`

## Global Constraints

- `GamePhaseEnum` does not change; the test is a state flag.
- Button protocol and firmware do not change.
- Existing `GameViewModel` commands keep their names (GameSmoke drives them).
- The button test never changes a score, never writes to the results file, and leaves no selected player, no queue and no `isInQueue` behind.
- Setup overlay and button test are not available while a question is open.
- Setup steps never block each other: Start game is always enabled.
- UI text stays English, like the rest of the cockpit.
- Run the game and GameSmoke with LocalDB, never Azure: `ConnectionStrings__SvoyaIgraDbContext='Server=(localDb)\MSSQLLocalDB;Database=SvoyaIgra;Trusted_Connection=True;TrustServerCertificate=True'`, `Database__Provider=SqlServer`, `MultimediaStore__Provider=Local`, `MultimediaStore__RootPath=C:\SvoyaIgra\MultimediaStore`.

## Review Focus

1. Button test started with no buttons server connected: overlay says "not connected", no MessageBox (today `Send` on a null client throws into a MessageBox). Pinned in Task 1 (smoke, before Connect).
2. Button test in Manual selection mode: presses still fill the queue. Pinned in Task 1.
3. The first question after a test starts clean: no selected player, empty queue. Pinned in Task 1.
4. A player name cleared while typing stays empty instead of jumping to "NoName" mid-edit. Pinned in Task 2.
5. Space / Q / E / C typed into a name field during Setup must type, not trigger hotkeys; Esc with a test started from the Setup overlay ends the test first, a second Esc closes Setup. Manual check in Task 3 (keyboard focus is not reachable from the smoke).

---

### Task 1: Button test state in the view model

**Files:**
- Modify: `SvoyaIgra/SvoyaIgra.Game/ViewModels/GameViewModel.cs`
- Modify: `SvoyaIgra/SvoyaIgra.GameSmoke/Program.cs`

**Interfaces:**
- Consumes: `AnswerQueue`, `UpdateAnswerQueue()`, `ButtonMessageDecoder.GetQueue` (question panel).
- Produces (on `GameViewModel`):
  - `bool IsButtonTestRunning` (notifying)
  - `bool CanStartButtonTest` — `!IsButtonTestRunning` and `GamePhase` is `PreGame`, `FirstRound`, `SecondRound` or `ThirdRound`
  - `bool IsButtonsConnected` — `ButtonsConnectionStatus == BtnsConnectionStatus.Connected`
  - `RelayCommand StartButtonTestCommand` (CanExecute = `CanStartButtonTest`), `ResetButtonTestCommand`, `EndButtonTestCommand`

- [ ] **Step 1: Write the smoke checks** in `Program.Run`, as `private static async Task ButtonTest(GameViewModel vm, WebSocketClientProvider? buzzer)`:
  - Before `vm.ConnectButtonsServerCommand.Execute(null)`: `StartButtonTestCommand` → `Check(vm.IsButtonTestRunning && !vm.IsButtonsConnected, "button test runs without a server")`; `EndButtonTestCommand` → `Check(!vm.IsButtonTestRunning, ...)`. No MessageBox may appear (the smoke already fails on one).
  - After the buzzer connects, still in PreGame: Start; `buzzer.Send("Green")`, `buzzer.Send("Red")` (1200 ms steps as elsewhere); `Check(vm.AnswerQueue.Select(e => e.Name) is [Green name, Red name] && vm.AnswerQueue[0].IsCurrent)`; `Check(vm.SelectedPlayerIndex == -1, "test selects nobody")`; scores of all players unchanged.
  - Reset → after a step `Check(vm.AnswerQueue.Count == 0)`; press `"Blue"` → queue `[Blue]`.
  - Set `vm.PlayerSelectionMode = Manual`, Reset, press `"Yellow"` → queue `[Yellow]`; End; set back to `Auto`.
  - End → `Check(!vm.IsButtonTestRunning && vm.AnswerQueue.Count == 0 && vm.SelectedPlayerIndex == -1 && vm.Players.All(p => !p.isInQueue))`.
  - In the first question (after `OpenQuestionCommand`): `Check(!vm.CanStartButtonTest, "no button test during a question")`.
  - Results file: the existing event-count check must still match (the test adds no events).

- [ ] **Step 2: Build GameSmoke, expect compile errors** for the missing members.
  Run: `dotnet build SvoyaIgra/SvoyaIgra.GameSmoke -v q` → FAIL, `IsButtonTestRunning` not defined.

- [ ] **Step 3: Implement in `GameViewModel`**
  - The three commands and properties above. Start: `IsButtonTestRunning = true`, `AnswerQueue = []`, then if connected `ResetButtonsStateMethod(null)` and send `WsMessages.StartCommand` (the same as `SetReadyForAnswersMethod`, which also guards a null client). Reset: the same sends, `AnswerQueue = []`. End: if connected reset; `AnswerQueue = []`; `SelectPlayerMethod(-1)`; every `isInQueue = false` and notify `Players`; `IsButtonTestRunning = false`.
  - `ButtonsMessageText` setter: while `IsButtonTestRunning`, call only `UpdateAnswerQueue()` (whatever the selection mode); otherwise the current Auto path.
  - `Wss_Closed`: `ButtonsConnectionStatus = BtnsConnectionStatus.Disconnected`. `ButtonsConnectionStatus` setter also notifies `IsButtonsConnected`.
  - `GamePhase` setter notifies `CanStartButtonTest`; `IsButtonTestRunning` setter notifies it too.

- [ ] **Step 4: Run GameSmoke** with the LocalDB environment from Global Constraints.
  Run: `dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- --lang ru` → exit 0, `PASSED`.

- [ ] **Step 5: Commit** `Game: button test state and checks in GameSmoke`.

### Task 2: Setup screen and Setup overlay in the cockpit

**Files:**
- Create: `SvoyaIgra/SvoyaIgra.Game/Views/Cockpit/SetupPanel.xaml` (+ `.xaml.cs`)
- Modify: `SvoyaIgra/SvoyaIgra.Game/Views/CockpitWindow.xaml`, `CockpitWindow.xaml.cs`
- Modify: `SvoyaIgra/SvoyaIgra.Game/ViewModels/GameViewModel.cs`
- Modify: `SvoyaIgra/SvoyaIgra.Game/Metadata/Player.cs`
- Modify: `SvoyaIgra/SvoyaIgra.GameSmoke/Program.cs`

**Interfaces:**
- Consumes: Task 1 (`StartButtonTestCommand`, `IsButtonsConnected`), `QuestionsSetupViewModel.GameId` and `.MediaStatus` (bound through `{StaticResource Locator}`), `QuestionsArePrepared`.
- Produces (on `GameViewModel`):
  - `bool IsGameStarted` — `GamePhase != PreGame`
  - `bool IsSetupOverlayShown` (notifying), `RelayCommand ShowSetupCommand` (CanExecute: `IsGameStarted && !IsQuestion`), `HideSetupCommand`
  - `RelayCommand StartGameCommand` → `ChangeGamePhaseMethod(GamePhaseEnum.GameIntro)`

- [ ] **Step 1: Write the smoke checks:** in PreGame `vm.Players[0].Name = ""` → `Check(vm.Players[0].Name == "")`, then restore; `Check(!vm.ShowSetupCommand.CanExecute(null))` in PreGame and inside a question, `Check(vm.ShowSetupCommand.CanExecute(null))` on a round board; replace the smoke's PreGame → GameIntro step with `vm.StartGameCommand.Execute(null)` and `Check(vm.GamePhase == (int)GamePhaseEnum.GameIntro)`.

- [ ] **Step 2: Build GameSmoke** → FAIL, `StartGameCommand` not defined.

- [ ] **Step 3: `Player.Name` stores the value as typed** (no "NoName" substitution). Names in the results file come from the same property; an empty one is the host's choice.

- [ ] **Step 4: `SetupPanel`** (DataContext inherited, `GameViewModel`), steps top to bottom, each with a status line:
  1. Questions: "Open Questions setup" (`OpenQuestionsSetupWindowCommand`), visible only when `!IsGameStarted`; status: loaded / not loaded, `GameId` when not empty, first line of `MediaStatus`.
  2. Playscreen: Open, Close, Lock (moved from the cockpit's top row, same bindings).
  3. Buttons: address, Connect, Disconnect, status (moved from the cockpit's "Connection" group; Connect enabled in Manual mode too); log in an `Expander`, collapsed, with Clear log (the `ListView_SelectionChanged` auto-scroll moves into `SetupPanel.xaml.cs`).
  4. Players: four `TextBox`es in the player colours, `UpdateSourceTrigger=PropertyChanged`.
  5. Button test: `StartButtonTestCommand`.
  6. Start game: `StartGameCommand`, visible only when `!IsGameStarted`, always enabled.
  An unfinished step (questions not loaded, play screen closed or unlocked, buttons not connected) is highlighted; nothing is disabled because of another step.

- [ ] **Step 5: Cockpit layout:**
  - In PreGame a `SetupPanel` fills rows 1–3 with an opaque background (`Visibility` from `IsGameStarted`, inverted).
  - Row 0 becomes the status row: Playscreen (open / locked), Buttons (`ButtonsConnectionStatus`), Button test, Setup, Close app (right).
  - Removed from the cockpit: the "1. Questions" and "2. Playscreen" groups, the "Connection" and "Logs" groups, the player-name editor (toggle + grid).
  - Setup overlay: a second `SetupPanel` in a backdrop over the whole window with ✕ (`HideSetupCommand`), visible when `IsSetupOverlayShown`.
  - `CockpitWindow.xaml.cs` key handler: Esc hides the Setup overlay when it is shown (Task 3 gives the test priority).

- [ ] **Step 6: Run GameSmoke** → exit 0, `PASSED`.

- [ ] **Step 7: Commit** `Cockpit: setup screen and Setup overlay`.

### Task 3: Button test overlays, names on the play screen

**Files:**
- Modify: `SvoyaIgra/SvoyaIgra.Game/Views/CockpitWindow.xaml`, `CockpitWindow.xaml.cs`
- Modify: `SvoyaIgra/SvoyaIgra.Game/Views/PlayScreenWindow.xaml`
- Modify: `SvoyaIgra/SvoyaIgra.Game/Views/GamePhases/PreGame.xaml`
- Modify: `CLAUDE.md` (Game app section)

**Interfaces:**
- Consumes: Task 1 (`IsButtonTestRunning`, `IsButtonsConnected`, `ResetButtonTestCommand`, `EndButtonTestCommand`, `AnswerQueue`), Task 2 (`IsSetupOverlayShown`, `HideSetupCommand`).
- Produces: nothing for later tasks.

- [ ] **Step 1: Cockpit test overlay** over the whole window (above the Setup overlay), in the question panel's style: title "Button test", "Buttons are not connected" line when `!IsButtonsConnected`, the queue (same item template as the question panel; extract it to a shared `DataTemplate` resource instead of copying), Reset (Space), End test (Esc).

- [ ] **Step 2: Keys** in `CockpitWindow.xaml.cs`, before the question-panel branch: while `IsButtonTestRunning`, Space → Reset, Esc → End, both handled; otherwise Esc hides the Setup overlay if shown. The existing `TextBoxBase` and modifier guards apply to all of them.

- [ ] **Step 3: Play screen.** `PreGame.xaml`: under the existing label, the four players as plates in their colours with their names, bound to `Players` (they follow typing). `PlayScreenWindow.xaml`: wrap `MainScreenPart` in a `Grid` and add a test overlay visible on `IsButtonTestRunning`: title "Button test" and the queue, large, in the play screen font and colours (`Styles.xaml`, `Colors.xaml`).

- [ ] **Step 4: CLAUDE.md**, Game app section: one bullet — PreGame is the setup screen (`Views/Cockpit/SetupPanel`, also the Setup overlay during the game); the button test is the `IsButtonTestRunning` flag, not a phase, and never touches scores or results.

- [ ] **Step 5: Build, run GameSmoke** → exit 0, `PASSED`.

- [ ] **Step 6: Manual check** with `Btn.WSTestServer` + `Btn.ButtonClient` (both on `ws://localhost:81`), launched from their `bin` folders with the LocalDB environment:
  - Setup step by step; names typed with spaces and the letters Q, E, C appear on the play screen as typed, no hotkey fires.
  - Test in PreGame: presses appear in order in both windows; Space resets several times; Esc ends.
  - Test between questions on a round board, then the next question starts with an empty queue and no selected player; scores unchanged.
  - Setup overlay during the game: no Questions button, no Start; start the test from it; first Esc ends the test, second closes Setup.
  - Kill `Btn.WSTestServer`: status turns Disconnected.

- [ ] **Step 7: Commit** `Button test overlays and player names on the play screen`.
