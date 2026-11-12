# Final strike and 2–4 players: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task.

**Goal:** a session plays with 2, 3 or 4 players; the final is chosen in the game by striking topics (players speak, host clicks).

**Architecture:** the player count is the number of `GameSessionTeams` rows; a new `ISessionSetupService.SetTeamCountAsync` changes it before the start. The Game builds its `Players` from the loaded session and ignores buttons above the count. The Final round phase becomes a strike screen driven by in-memory state in `GameViewModel`; opening the last topic marks its cell played.

**Tech Stack:** .NET 10 WPF, EF Core (SQL Server + PostgreSQL), xUnit, GameSmoke.

**Spec:** `docs/plans/2026-11-12-final-strike-and-players.md`

## Global Constraints

- Player count 2..4; team index i plays button i (0 Red, 1 Green, 2 Blue, 3 Yellow).
- Final topics = players + 1.
- No new migration; `IsChosen` stays in the schema, the hash and the package, unused.
- No change to the button protocol or firmware.
- Every Dal change passes on both providers.
- The repo is public: no infrastructure details; commits end with the Co-Authored-By line.

## Review Focus

- Removing a team while one of its people is the only reason a topic was excluded: that topic must become available again (follows from deleting members).
- Reducing players after the board was filled: final cells above the new count disappear; the Check stays clean.
- An unused button pressed in a 3-player game: nobody is queued, nothing crashes (no index out of range).
- Continue after a crash with the final question open: the same final question, not the strike screen.
- Results / ScoreHistory / FinalBets with 2 players: layout and statistics take exactly 2.

---

### Task 1: Dal: team count, no chosen final

**Files:**
- Modify: `SvoyaIgra.Dal/Services/ISessionSetupService.cs`, `SessionSetupService.cs`, `Offline/OfflineSessionSetupService.cs`
- Test: `SvoyaIgra.Tests/SessionSetupServiceTests.cs`, `OfflineSessionSetupServiceTests.cs`

**Interfaces:**
- Produces: `Task SetTeamCountAsync(Guid sessionId, int count)` (2..4, else `SetupRuleException`; after start or away `SetupLockedException`; offline refused). Constants `SessionSetupService.MinTeams = 2`, `MaxTeams = 4`.
- Removes: `ChooseFinalAsync`.

- [ ] Tests:
  - `SetTeamCount_down_removes_teams_members_and_extra_final_topics`
  - `SetTeamCount_up_adds_default_teams_and_check_reports_missing_final`
  - `SetTeamCount_out_of_range_is_refused`
  - `SetTeamCount_after_start_is_locked`
  - `Fill_for_three_teams_makes_four_final_topics_none_chosen`
  - `Check_has_no_chosen_final_rule`
  - the offline refusal
  - the away freeze list gets `SetTeamCountAsync`
- [ ] Run them; expect a build failure.
- [ ] Implement, remove `ChooseFinalAsync`, update the old tests that used it.
- [ ] Run the whole Dal suite on both providers; expect all green.
- [ ] Commit.

### Task 2: Game: 2–4 players

**Files:**
- Modify:
  - `GameViewModel.cs` (`GetPlayers`, `PlayerInQueueDetector`, `QueueSlots`, `UpdateAnswerQueue`, selection);
  - `Helpers/ButtonMessageDecoder.cs` (a `playerCount` parameter);
  - `GameViewModel.Session.cs` (`SetPlayerCount(int)`);
  - `QuestionsSetupViewModel.Sessions.cs` (Load sets the count);
  - setup People step (count selector, `SetTeamCountCommand`);
  - XAML with fixed `Players[0..3]`: `CockpitWindow.xaml` selector, `NormalRound.xaml`, `ScoreBoard.xaml`, `Results.xaml`. They become ItemsControls with `UniformGrid Rows="1"`.

**Interfaces:**
- Produces:
  - `GameViewModel.SetPlayerCount(int count)`: rebuilds `Players` with default names and colours when the count differs;
  - `ButtonMessageDecoder.GetSelectedPlayerIndex(string message, int playerCount)`;
  - `ButtonMessageDecoder.GetQueue(string message, int playerCount)`: players at or above the count are `Nobody`.

- [ ] Build, then run the smoke on 4 players (unchanged behaviour); the 3-player checks come in Task 4.
- [ ] Commit.

### Task 3: Game: final strike

**Files:**
- Modify:
  - `GameViewModel.cs`: the FinalRound phase case; Next/Back from the final; `HasFinalQuestion` becomes "has final topics";
  - `GameViewModel.Session.cs`: mark the final cell played;
  - `QuestionsSetupViewModel*.cs`: hand over `FinalQuestions`, drop `ChooseFinal`, the chosen mark and `FinalQuestionSetup`'s choice;
  - `Views/GamePhases/FinalRound.xaml`: the play screen strike view;
  - `CockpitWindow.xaml`: the strike panel in the FinalRound phase.
- Create: `Views/Cockpit/FinalStrikePanel.xaml`, `ViewModels/GameViewModel.Final.cs`.

**Interfaces:**
- Produces:
  - `ObservableCollection<FinalTopic> FinalTopics` (`TopicOrder`, `Name`, `IsStruck`, `StruckBy`, `IsLast`);
  - `StrikeTopicCommand(FinalTopic)`, `UndoStrikeCommand`, `OpenFinalQuestionCommand`;
  - `string StrikeTurnName`;
  - `bool IsFinalStrikePhase`;
  - `Task`-free methods `StrikeTopic(int topicOrder)`, `UndoStrike()`, `OpenFinalQuestion()` (the smoke uses them).
  - Turn order: by score ascending, then index, cycling.
  - When `FinalQuestions` has a played cell (`NotYetAsked == false`), the FinalRound phase opens it at once.

- [ ] Build, then run the smoke; expect it to fail until Task 4 strikes.
- [ ] Commit together with Task 4 if the smoke cannot pass alone.

### Task 4: GameSmoke

**Files:** `SvoyaIgra.GameSmoke/Program.cs`, `Offline.cs`

- [ ] Main run:
  - FinalRound shows 5 topics;
  - strike 4 (Undo once in between);
  - the play screen shows the last one;
  - open; the final cell is played in the DB;
  - `FinalBets.Count == 4`.
- [ ] Away session:
  - `SetTeamCountAsync(3)` before export;
  - the child game has 3 players and 4 final topics;
  - a Yellow press queues nobody;
  - strike 3 and open the final;
  - crash and Continue reopen the same final question;
  - the results file has 3 players;
  - the import marks the final cell played.
- [ ] Run the smoke; expect PASSED.
- [ ] Commit.

### Task 5: Docs

- [ ] CLAUDE.md: setup rules (player count, no chosen final), cockpit final strike, Players by session, buttons above the count ignored.
- [ ] Commit.
