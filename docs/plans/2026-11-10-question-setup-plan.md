# Question setup (part 1): Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A game is prepared in the Question setup window step by step (game, people, board tree, final, check): host and teams are stored in the session, topics of playing authors are excluded, the board is stored per cell, Cats and Auctions follow the wiki rules, a crashed game continues with played cells restored, unplayed cells can be replaced and texts patched mid-game with a trace, and the host writes notes from the cockpit.

**Architecture:** New tables (`Person` in `QBank`; team, member, cell and note tables plus four `GameSessions` columns in `Game`) with migrations for both providers. One new Dal service `ISessionSetupService` holds all rules (exclusion, specials, lock, check, notes) and is tested on both providers. The Game's `QuestionsSetupViewModel` becomes a thin step-by-step UI over that service and builds the same `AllRoundsQuestions` / `FinalQuestions` as now from the cells; `GameViewModel` gets the service for start / finish / played / notes. The results file gets a cell key (format 2).

**Tech Stack:** .NET 10, EF Core (SQL Server + Npgsql), xUnit + Testcontainers, WPF with the Game's own `ViewModelBase` / `RelayCommand`.

**Spec:** `docs/plans/2026-11-10-question-setup.md`

## Global Constraints

- Every model change: migrations for both providers of the touched schema (`--context QBankDbMigrationContext` / `QBankDbMigrationPostgreSqlContext` / `GameDbMigrationContext` / `GameDbMigrationPostgreSqlContext`), then `sh deploy/postgresql/generate-sql.sh` and commit `deploy/postgresql/sql/*.sql` with them. `MigrationTests` (`Model_matches_the_latest_migration`) stays green on both.
- A Dal task is done only when its tests pass on `_SqlServer` and `_PostgreSql`.
- Queries behave the same on both providers: random order `OrderBy(x => Guid.NewGuid())`, times `DateTime.UtcNow`, names compared with `ToLower()` on both sides, services return materialized DTOs, a short-lived context per call.
- No FK from `Game` tables to `QBank` tables (separate migration contexts); FK only inside a schema.
- Board shape: 3 rounds × 6 topics × levels 1…5; final = round 4 (`GameResultsFile.FinalRound`), level 6 (`QuestionDifficulty.LevelFinal`), topic count = teams + 1 = 5. Price of a round cell = level × 100 × round (as the Game does now).
- Specials: Cat ≤ 1 per topic and ≤ 2 per round; Auction ≤ 1 per topic and ≤ 2 per round; a Cat's question comes from a round topic of the same language not on this game's board; the Cat shows and records its source topic name.
- Exclusion: a topic is excluded if any of its questions in the DB has an author linked to a person in a team of the session; the host does not exclude. Applies to round, final and Cat source topics.
- After `StartedAt`: no topic moves, no special changes, no team member changes; a cell with `PlayedAt` cannot be replaced or patched; team renames, replacing / patching unplayed cells and notes are allowed. Enforced in the Dal (`SetupLockedException`), mirrored in the UI.
- A cell counts as played when it is opened, because the Game already greys it on open (`OpenQuestionMethod` sets `NotYetAsked = false`): `PlayedAt` is set on open. The spec said "when closed"; this plan follows the Game's existing behaviour so a crash mid-question still shows that cell as played.
- Every replace and patch writes an auto note (`NoteKind.Auto`) and, in the Game, a game log line.
- Run tests, the Game and GameSmoke against LocalDB, never Azure: `ConnectionStrings__SvoyaIgraDbContext='Server=(localDb)\MSSQLLocalDB;Database=SvoyaIgra;Trusted_Connection=True;TrustServerCertificate=True'`, `Database__Provider=SqlServer`, `MultimediaStore__Provider=Local`, `MultimediaStore__RootPath=C:\SvoyaIgra\MultimediaStore`. Apply the new migrations to that LocalDB (`dotnet ef database update` for `QBankDbMigrationContext` and `GameDbMigrationContext` with the same env) before running GameSmoke. Stop any running Game / WSTestServer first (port 81, locked bin).
- UI text in the Game stays English, like the rest of the cockpit.

## Review Focus

1. A team member is the author of one question of a topic (not the one on the board): the topic disappears from fill, replace-topic and Cat options, and an existing cell with it is an error in `CheckAsync`. Pinned in Task 4 and Task 6.
2. Moving a topic that holds a Cat to a round that already has two Cats: refused, nothing changed. Pinned in Task 5.
3. Crash after a question was opened but before it was closed, then Continue: that cell is grey (played on open, as the Game marks it now). Pinned in Task 8 (smoke).
4. A results file of format 1 (no cell keys) loads, statistics still work, no cell is restored from it. Pinned in Task 7.
5. Old sessions after the migration: status Played, read-only, no cells, absent from "played before". Pinned in Task 1 and Task 4.

---

### Task 1: Schema: people, session columns, teams, cells, notes

**Files:**
- Create: `SvoyaIgra.Dal/Bo/Person.cs`, `Bo/GameSessionTeam.cs`, `Bo/GameSessionTeamMember.cs`, `Bo/GameSessionCell.cs`, `Bo/GameSessionNote.cs`
- Modify: `SvoyaIgra.Dal/Bo/GameSession.cs`, `SvoyaIgra.Dal/ModelBuilderExtensions.cs`
- Create: migrations `AddPerson` (QBank, both providers), `AddSessionSetup` (Game, both providers); regenerated `deploy/postgresql/sql/*.sql`
- Modify: `SvoyaIgra.Tests/Infrastructure/TestDatabase.cs` (`ResetAsync`), `SvoyaIgra.Tests/MigrationTests.cs`

**Interfaces:**
- Produces (entities, columns exactly as the spec table "Изменения схемы"):
  - `Person { int Id; string Name; int? AuthorId }` → `"QBank"."Person"`, Name ≤ `StringLength`, unique index on `AuthorId` filtered to not null, FK → `Author`.
  - `GameSession` + `string? Name` (≤ `StringLength`), `int? HostPersonId`, `DateTime? StartedAt`, `DateTime? FinishedAt`.
  - `GameSessionTeam { Guid SessionId; int Index; string Name }` key (SessionId, Index), cascade from `GameSession`.
  - `GameSessionTeamMember { Guid SessionId; int Index; int PersonId }` key (SessionId, Index, PersonId), FK (SessionId, Index) → team, cascade.
  - `GameSessionCell { Guid SessionId; int Round; int TopicOrder; int Level; int TopicId; int? QuestionId; int Special; int? CatPrice; string? TextOverride; string? AnswerOverride; bool IsChosen; DateTime? PlayedAt }` key (SessionId, Round, TopicOrder, Level), indexes on `QuestionId` and `TopicId`, cascade. Overrides ≤ `LongLongStringLength`.
  - `GameSessionNote { Guid SessionId; int Seq; DateTime At; int Kind; string Text; int? Round; int? TopicOrder; int? Level; int? QuestionId }` key (SessionId, Seq), Text ≤ `LongLongStringLength`, cascade.
  - Table names: `GameSessionTeams`, `GameSessionTeamMembers`, `GameSessionCells`, `GameSessionNotes`.

- [ ] **Step 1: Tests.** In `MigrationTests<TDb>` add `Sessions_from_before_the_migration_are_played`: migrate the Game context to the previous migration (`IMigrator.MigrateAsync(<last GameResults migration id of this provider>)` — the id differs per provider, take it from `GetAppliedMigrationsAsync` before the last one), insert a `GameSessions` row with raw SQL (`Id`, `CreatedAt`), migrate to the latest, read it back: `StartedAt == CreatedAt && FinishedAt == CreatedAt`. Extend `ResetAsync` with the new sets, children first (`GameSessionNote`, `GameSessionCell`, `GameSessionTeamMember`, `GameSessionTeam` before `GameSession`; `Person` before `Author`).
- [ ] **Step 2: Run** `dotnet test SvoyaIgra/SvoyaIgra.Tests --filter "FullyQualifiedName~MigrationTests"` → FAIL (build: entities missing).
- [ ] **Step 3: Implement** entities and the model in `AddQBankModel` / `AddGameModel`, then the four migrations (commands in `CLAUDE.md`, names `AddPerson`, `AddSessionSetup`). In both `AddSessionSetup` migrations add after the columns: `migrationBuilder.Sql` setting `StartedAt` and `FinishedAt` to `CreatedAt` for all rows (provider-specific quoting). Run `generate-sql.sh`.
- [ ] **Step 4: Run** the MigrationTests filter, then `generate-sql.sh --check` → PASS / exit 0.
- [ ] **Step 5: Commit** `Dal: people, teams, board cells and notes in the schema`.

### Task 2: copy-db carries the new tables

**Files:**
- Modify: `SvoyaIgra.Dal/DatabaseCopier.cs`, `SvoyaIgra.Tests/DatabaseCopierTests.cs`

- [ ] **Step 1: Test.** Extend `DatabaseCopierTests.SeedAsync`: two `Person` rows (one with `AuthorId`), then delete one to leave an Id gap; the seeded session gets `Name`, `HostPersonId`, `StartedAt`, a team with a member, two cells (one Cat with `CatPrice`, `TextOverride`, `PlayedAt`), a note. Existing assertions over every `TableReport` must now list `QBank.Person`, `Game.GameSessionTeams`, `Game.GameSessionTeamMembers`, `Game.GameSessionCells`, `Game.GameSessionNotes` and all match; `AssertNewRowsGetFreshIds` also for `Person`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~DatabaseCopierTests"` → FAIL (reports missing the tables).
- [ ] **Step 3: Implement** in `DatabaseCopier`: `Person` in the emptiness check, load + `InsertKeepingIds` after `Author`, `IdentityTable.Person` in both SQL switches; the four Game tables loaded and `AddRange`d after `GameSession`; `CompareAsync` rows for all five (times in µs, as for `GameSessions`; the new `GameSessions` columns in its row string). Zone-less source times convert like `CreatedAt`.
- [ ] **Step 4: Run** the filter → PASS.
- [ ] **Step 5: Commit** `copy-db: people, teams, cells and notes`.

### Task 3: Setup service: sessions, people, host, teams

**Files:**
- Create: `SvoyaIgra.Dal/Services/ISessionSetupService.cs`, `Services/SessionSetupService.cs`, `Dto/SessionSetupDtos.cs`
- Modify: `SvoyaIgra.Dal/DatabaseConfiguration.cs` (register singleton), `SvoyaIgra.Tests/Infrastructure/DalServices.cs` (`Setup`), `Infrastructure/Seed.cs`
- Create: `SvoyaIgra.Tests/SessionSetupServiceTests.cs` (abstract class + `_SqlServer` / `_PostgreSql`, like `GameServiceTests`)

**Interfaces:**
- Produces (`Dto/SessionSetupDtos.cs`):
  - `enum SessionStatus { Prepared, Playing, Played }`; `enum CellSpecial { None = 0, Cat = 1, Auction = 2 }`; `enum NoteKind { Host = 0, Auto = 1 }`
  - `record PersonDto(int Id, string Name, int? AuthorId, string? AuthorName)`
  - `record TeamDto(int Index, string Name, IReadOnlyList<PersonDto> Members)`
  - `record SessionSummaryDto(Guid Id, DateTime CreatedAt, string? Name, string Lang, SessionStatus Status, PersonDto? Host, IReadOnlyList<TeamDto> Teams)`
  - `class SetupLockedException : InvalidOperationException`, `class SetupRuleException : InvalidOperationException` (message = the reason shown in the UI)
- Produces (`ISessionSetupService`, this task):
  - `Task<IReadOnlyList<SessionSummaryDto>> GetSessionsAsync()` — newest first; status: `FinishedAt` → Played, `StartedAt` → Playing, else Prepared.
  - `Task<SessionSummaryDto?> GetSessionAsync(Guid sessionId)`
  - `Task<Guid> CreateSessionAsync(string lang, string? name)` — `CreatedAt = UtcNow`, `ParametersConfig = {Lang}`, 4 teams named `Red`, `Green`, `Blue`, `Yellow` (index 0…3), no members.
  - `Task<IReadOnlyList<PersonDto>> GetPeopleAsync()` (by name); `Task<PersonDto> CreatePersonAsync(string name, int? authorId)` (author already linked → `SetupRuleException`)
  - `Task SetHostAsync(Guid sessionId, int? personId)`
  - `Task SetTeamMembersAsync(Guid sessionId, int index, IReadOnlyList<int> personIds)` — after `StartedAt` → `SetupLockedException`; a person in two teams, or the host in a team → `SetupRuleException`.
  - `Task RenameTeamAsync(Guid sessionId, int index, string name)` — allowed always.
- Seed additions: `Task<int> PersonAsync(string name, int? authorId = null)`, `Task<int> RoundTopicByAsync(string name, int authorId, string lang = "ru")` (levels 1…5, all by that author), `Task<int> FinalTopicByAsync(string name, int authorId, string lang = "ru")`.

- [ ] **Step 1: Tests:** `A_new_session_is_prepared_with_four_teams`; `Sessions_are_listed_newest_first_with_status` (set `StartedAt` / `FinishedAt` through the context); `A_person_can_be_linked_to_an_author_once`; `Host_and_team_members_are_stored`; `A_person_cannot_be_in_two_teams_or_host_and_player`; `Members_cannot_change_after_start_but_names_can`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~SessionSetupServiceTests"` → FAIL (build).
- [ ] **Step 3: Implement** the service methods above.
- [ ] **Step 4: Run** the filter → PASS on both providers.
- [ ] **Step 5: Commit** `Dal: session setup service — sessions, people, teams`.

### Task 4: Board: fill, read, replace, move, exclusion, played before

**Files:**
- Modify: `ISessionSetupService.cs`, `SessionSetupService.cs`, `SessionSetupDtos.cs`, `SessionSetupServiceTests.cs`

**Interfaces:**
- Produces:
  - `record CellKey(int Round, int TopicOrder, int Level)`
  - `record PlayedBeforeDto(Guid SessionId, DateTime StartedAt, IReadOnlyList<string> People)` (members of that session's teams, by name)
  - `record BoardCellDto(CellKey Key, int TopicId, string TopicName, QuestionDto? Question, string? AuthorName, string? SourceTopicName, CellSpecial Special, int? CatPrice, string? TextOverride, string? AnswerOverride, bool IsChosen, DateTime? PlayedAt, bool AuthorPlays, IReadOnlyList<PlayedBeforeDto> PlayedBefore)` — `Question` null = empty or deleted; `SourceTopicName` set for a Cat.
  - `record QuestionOptionDto(QuestionDto Question, string AuthorName, IReadOnlyList<PlayedBeforeDto> PlayedBefore)`, `record TopicOptionDto(int TopicId, string Name, IReadOnlyList<PlayedBeforeDto> PlayedBefore)`, `record OptionsDto<T>(IReadOnlyList<T> Options, int HiddenCount)`
  - `Task<IReadOnlyList<BoardCellDto>> GetBoardAsync(Guid sessionId)` — ordered by Round, TopicOrder, Level.
  - `Task FillRandomAsync(Guid sessionId, bool onlyEmpty)` — round: 18 `ValidRoundTopics`-style topics of the session language, not excluded, one random question per level; final: teams + 1 final topics with a `LevelFinal` question, `IsChosen` on order 0. `onlyEmpty`: keeps existing topics and fills missing topics / null questions. After start → `SetupLockedException`.
  - `Task<OptionsDto<QuestionOptionDto>> GetQuestionOptionsAsync(Guid sessionId, CellKey cell)` — same topic and level, the current one included; hidden = by playing authors.
  - `Task ReplaceQuestionAsync(Guid sessionId, CellKey cell, int questionId)` — question must be of the cell's topic and level (Cat: of its source topic) and not excluded; clears overrides; played cell → `SetupLockedException`; writes an auto note after start (Task 6 adds the note writer; here keep a private hook).
  - `Task<OptionsDto<TopicOptionDto>> GetTopicOptionsAsync(Guid sessionId, int round, int topicOrder)` — round 1–3: valid round topics; round 4: final topics with a final question; not on the board, not a Cat source, not excluded.
  - `Task ReplaceTopicAsync(Guid sessionId, int round, int topicOrder, int topicId)` — random question per level, specials of that topic reset; after start → locked.
  - `Task<IReadOnlyDictionary<int, int>> GetTopicLevelCountsAsync(int topicId)` — level → number of questions in the DB (topic panel).
  - `Task MoveTopicAsync(Guid sessionId, int round, int topicOrder, int toRound, int toTopicOrder)` — swaps the two topics with their cells (specials travel; a Cat price resets to level × 100 × new round); rounds 1–3 only; after start → locked.
- Exclusion and "played before" as in Global Constraints and the spec; "played before" = cells of other sessions with `StartedAt` that hold the same `QuestionId` (question) or `TopicId` (topic); old sessions have no cells, so they never show.

- [ ] **Step 1: Tests:** `Fill_puts_18_topics_and_5_final_topics_with_one_question_each`; `Fill_skips_topics_of_playing_authors_but_not_of_the_host` (one question of a topic by a team member → topic never on the board across 20 fills, its options hidden count ≥ 1; the host's topic can appear); `Fill_only_empty_keeps_the_existing_cells`; `The_board_is_the_same_on_every_read`; `Replace_question_offers_the_same_topic_and_level`; `Replace_question_of_another_topic_is_refused`; `Replace_topic_offers_only_free_valid_topics`; `Move_topic_swaps_cells_between_rounds`; `Played_before_shows_date_and_people_of_a_started_session`; `Old_played_sessions_are_not_played_before` (session with `StartedAt` and no cells).
- [ ] **Step 2: Run** filter → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** filter → PASS both providers.
- [ ] **Step 5: Commit** `Dal: board cells — fill, replace, move, author exclusion`.

### Task 5: Specials and the final

**Files:** as Task 4.

**Interfaces:**
- Produces:
  - `Task SetSpecialAsync(Guid sessionId, CellKey cell, CellSpecial special, int? catQuestionId = null, int? catPrice = null)` — Cat needs `catQuestionId` (round topic of the language, not on the board, not excluded) and `catPrice > 0`; stores the Cat question in `QuestionId`, the original question is restored by setting `None` (pick a random question of the cell's topic and level). Limits per Global Constraints → `SetupRuleException`. Rounds 1–3 only. After start → locked.
  - `Task<OptionsDto<TopicOptionDto>> GetCatTopicOptionsAsync(Guid sessionId)`; `Task<QuestionDto?> RandomCatQuestionAsync(Guid sessionId)` (like `GameService.GetCatQuestionAsync`, with exclusion).
  - `static IReadOnlyList<int> CatPrices(int round)` → `[100·r, 200·r, 300·r, 400·r, 500·r]`.
  - `Task ChooseFinalAsync(Guid sessionId, int topicOrder)` — exactly one `IsChosen` in round 4; after start → locked.
  - `MoveTopicAsync` (Task 4) refuses a move that breaks the round limits.

- [ ] **Step 1: Tests:** `A_third_cat_in_a_round_is_refused`; `A_second_auction_in_a_topic_is_refused`; `A_cat_and_an_auction_in_one_topic_are_allowed`; `A_cat_takes_a_question_from_a_topic_off_the_board`; `A_cat_from_a_board_topic_or_a_playing_author_is_refused`; `Moving_a_topic_into_a_round_with_two_cats_is_refused`; `Moving_a_cat_resets_its_price_to_the_new_round`; `Choosing_a_final_keeps_one_chosen`.
- [ ] **Step 2–4:** filter FAIL → implement → PASS both providers.
- [ ] **Step 5: Commit** `Dal: Cats, Auctions and the final in the board`.

### Task 6: Lock, played cells, overrides, check, notes

**Files:** as Task 4.

**Interfaces:**
- Produces:
  - `record SessionNoteDto(int Seq, DateTime At, NoteKind Kind, string Text, CellKey? Cell, int? QuestionId)`; `record QuestionNoteDto(Guid SessionId, DateTime At, NoteKind Kind, string Text)`
  - `record SetupProblemDto(CellKey? Cell, bool IsError, string Text)`
  - `Task MarkStartedAsync(Guid sessionId)` / `Task MarkFinishedAsync(Guid sessionId)` — set once (`UtcNow`), later calls keep the first value.
  - `Task MarkPlayedAsync(Guid sessionId, CellKey cell)` — sets `PlayedAt` once.
  - `Task SetOverrideAsync(Guid sessionId, CellKey cell, string? text, string? answer)` — null / blank = no override; played cell → locked; auto note "<Round> · <Topic> · <price>: text patched".
  - `ReplaceQuestionAsync` after start writes the auto note "<Round> · <Topic> · <price>: question <old> → <new>".
  - `Task<SessionNoteDto> AddNoteAsync(Guid sessionId, string text, CellKey? cell = null, int? questionId = null)` — `Kind = Host`, `Seq` next in the session.
  - `Task<IReadOnlyList<SessionNoteDto>> GetNotesAsync(Guid sessionId)` (by Seq); `Task<IReadOnlyList<QuestionNoteDto>> GetQuestionNotesAsync(int questionId)` (all sessions, newest first).
  - `Task<IReadOnlyList<SetupProblemDto>> CheckAsync(Guid sessionId)` — errors: empty cell, deleted question, topic or Cat by a playing author, special limits, Cat without question or price, final topics ≠ teams + 1 or no chosen final; warnings: team without name or members, no host, question or topic played before. Missing media is checked in the Game (Task 8), not here.

- [ ] **Step 1: Tests:** `After_start_moves_and_specials_are_refused`; `After_start_an_unplayed_cell_can_be_replaced_and_leaves_a_note`; `A_played_cell_cannot_be_replaced_or_patched`; `An_override_is_stored_in_the_cell_and_leaves_a_note`; `Start_and_finish_are_set_once`; `Host_notes_are_numbered_and_can_point_to_a_question`; `Question_notes_come_from_all_sessions`; `Check_reports_an_empty_cell_and_a_deleted_question`; `Check_reports_a_topic_whose_author_joined_a_team_later`; `Check_of_a_filled_board_has_no_errors`.
- [ ] **Step 2–4:** filter FAIL → implement → PASS both providers.
- [ ] **Step 5: Commit** `Dal: setup lock, played cells, text patches, check and notes`.

### Task 7: Results file format 2 with the cell key

**Files:**
- Modify: `SvoyaIgra.Shared/GameResults/GameResultsFile.cs`, `SvoyaIgra.Tests/GameResultsTests.cs`

**Interfaces:**
- Produces: `GameResultsFile.CurrentFormat = 2`; `ResultsQuestion` + `int? TopicOrder`, `int? Level` (with the event's `Round` this is the cell key; null in format 1 files and for corrections); `static IEnumerable<(int Round, int TopicOrder, int Level)> PlayedCells(this GameResultsFile file)` in `GameResultsStore` (or a static helper next to it) — keys of events whose question has a key.

- [ ] **Step 1: Tests:** `A_format_1_file_loads_without_cell_keys` (JSON literal with `"format": 1`, statistics computed, `PlayedCells` empty); `Cell_keys_survive_save_and_load`; existing `A_file_of_a_newer_format_is_refused` uses `CurrentFormat + 1`.
- [ ] **Step 2–4:** `--filter "FullyQualifiedName~GameResultsTests"` FAIL → implement → PASS; also `GameResultsServiceTests` still PASS (the DB does not store the key yet — part 2).
- [ ] **Step 5: Commit** `Results file: format 2 with the board cell of each question`.

### Task 8: Game wiring: sessions, people, load from cells, start / played / finish, Continue

**Files:**
- Modify: `SvoyaIgra.Game/Metadata/Question.cs` (+ `int? QuestionId`, `int Round`, `int TopicOrder`, `int Level`), `ViewModels/QuestionsSetupViewModel.cs`, `ViewModels/GameViewModel.cs`, `Views/Questions/QuestionsSetupWindow.xaml` (+ new `Views/QuestionsSetup/GameStep.xaml`, `PeopleStep.xaml`), `SvoyaIgra.GameSmoke/Program.cs`

**Interfaces:**
- Consumes: Tasks 3–7.
- Produces on `QuestionsSetupViewModel` (constructor adds `ISessionSetupService`):
  - `int SetupStep` (0 Game … 4 Check), `ObservableCollection<SessionSummaryDto> Sessions`, `SessionSummaryDto? SelectedSession`, `bool IsReadOnly` (session not Prepared), `string NewSessionName`
  - `ObservableCollection<PersonDto> People`, `PersonDto? Host`, `ObservableCollection<TeamSetup> Teams` (`TeamSetup : ViewModelBase { int Index; string Name; ObservableCollection<PersonDto> Members }`), `string NewPersonName`, `AuthorDto? NewPersonAuthor`, `string ExcludedSummary`
  - Commands: `RefreshSessionsCommand`, `NewSessionCommand`, `OpenSessionCommand` (to Check), `ContinueSessionCommand`, `CreatePersonCommand`, `AddMemberCommand(PersonDto)` / `RemoveMemberCommand(PersonDto)` per team, `LoadIntoGameCommand` (CanExecute: `CheckAsync` has no errors; replaces `GetRealQuestionsFromDbCommand`, which stays as an alias for the smoke until Task 10).
  - `CreateGameCommand` / `GetLastGameCommand` keep working (create = `CreateSessionAsync` + fill random; last = newest session opened).
- `LoadIntoGameCommand`: `GetBoardAsync` → `AllRoundsQuestions` (3 × 6 `Topic`, price = level × 100 × round, overrides applied, Cat: `SpecialityType = Cat`, `SpecialityCatPrice`, `TopicName = SourceTopicName`; Auction: `SpecialityType = Auction`; cell key and `QuestionId` on each `Question`; `NotYetAsked = false` for cells with `PlayedAt` or in `_results.Current.PlayedCells()`); `FinalQuestions` from round 4, `FinalQuestionSetup` = the chosen one; team names → `GameViewModel.Players[i].Name`; then `BeginResults(sessionId)` (file names win if it has events, as now) and `PrefetchMediaAsync` (missing media listed in the Check step as warnings).
- On `GameViewModel` (constructor adds `ISessionSetupService`): `Guid SessionId` (set by load); on the `_isGameStarted` latch → `MarkStartedAsync`; on first entry to Results → `MarkFinishedAsync`; `OpenQuestionMethod` → `MarkPlayedAsync(cell)`; `ResultsQuestionOf` fills `TopicOrder` / `Level` from the question; player name edits during the game → `RenameTeamAsync` (debounced on LostFocus). Dal failures are logged to the game log and never stop the game.

- [ ] **Step 1: Smoke checks.** Replace the question load: create a person linked to the author of one seeded LocalDB question's topic (pick the first `Author` with questions) and put that person into Red; `NewSessionCommand` with name "Smoke"; fill random; set one Cat and one Auction in round 1 and one Auction in round 2 through the service (drop the in-memory Text → Cat/Auction swap); `LoadIntoGameCommand`. Before loading, `RenameTeamAsync(session, 0, "Smoke Red")`. Check: no board topic of round 1–3 or final is by Red's author; the Cat cell shows its source topic and cat price; `vm.Players[0].Name == "Smoke Red"`; session status Playing after Start game; a played cell has `PlayedAt`; after Results: status Played. Continue: after the first round's first played question and one more opened (not closed) question, reload via `ContinueSessionCommand` + load → both cells `!NotYetAsked`, scores equal to before. The results file is format 2 and every closed question has a cell key.
- [ ] **Step 2: Build GameSmoke** → FAIL (`NewSessionCommand` not defined).
- [ ] **Step 3: Implement** the view model parts above; `GameStep` (session list with status, name box, New / Open / Continue / View) and `PeopleStep` (host combo, four team rows with colour, name box, member chips with ✕ and an add combo, new person row with author combo, excluded summary); window shows the steps bar on top and the step content below (Board, Final and Check steps are placeholders until Tasks 9–10). Register nothing new in DI besides the constructors (service is in `AddSvoyaIgraDb`).
- [ ] **Step 4: Run GameSmoke** (env and LocalDB migrations from Global Constraints) → exit 0, `PASSED`.
- [ ] **Step 5: Commit** `Question setup: sessions and people; game loads the stored board and restores played cells`.

### Task 9: Board and Final steps: tree, panel, specials, patch

**Files:**
- Create: `SvoyaIgra.Game/Views/QuestionsSetup/BoardStep.xaml`, `CellPanel.xaml`, `TopicPanel.xaml`, `SvoyaIgra.Game/ViewModels/SetupTree.cs` (tree node view models)
- Modify: `QuestionsSetupViewModel.cs`, `QuestionsSetupWindow.xaml`, `SvoyaIgra.GameSmoke/Program.cs`

**Interfaces:**
- Produces:
  - `SetupRoundNode { int Round; string Header ("Round 1", "Final"); string Counts ("🐱 1/2 · 🔨 0/2", empty for the final); ObservableCollection<SetupTopicNode> Topics }`, `SetupTopicNode { int Round; int TopicOrder; string Name; string Marks; ObservableCollection<SetupCellNode> Cells }`, `SetupCellNode { BoardCellDto Cell; int Price; string Icons }` — marks: ⚠ empty / deleted, ⛔ author plays, 🕘 played before, ✎ patched, ✓ chosen final.
  - On `QuestionsSetupViewModel`: `ObservableCollection<SetupRoundNode> Tree` (rounds 1–3 for the Board step, round 4 for the Final step), `object? SelectedNode`, `OptionsDto<QuestionOptionDto>? QuestionOptions`, `OptionsDto<TopicOptionDto>? TopicOptions`, `ObservableCollection<QuestionNoteDto> SelectedQuestionNotes`, `string? RuleMessage`; commands `FillRandomCommand(bool onlyEmpty)`, `ReplaceQuestionCommand(QuestionOptionDto)`, `ReplaceTopicCommand(TopicOptionDto)`, `MoveTopicCommand((SetupTopicNode from, int toRound, int toOrder))`, `SetSpecialCommand(CellSpecial)`, `RandomCatCommand`, `SetCatPriceCommand(int)`, `EditTextCommand` (shows the patch box), `SaveTextCommand`, `ChooseFinalCommand`.
  - `SetupRuleException` / `SetupLockedException` message → `RuleMessage` (shown under the panel), never a MessageBox; disabled special options carry the reason as a tooltip (computed from the counts).
- Drag: a topic node dropped on another topic node (any round 1–3) → `MoveTopicCommand`; context menu "Move to round 1/2/3" swaps with the last topic of that round. The old "Round Question" and "Final Question" groups are removed.

- [ ] **Step 1: Smoke checks** in the setup before loading: Board step shows 3 round nodes with counts "🐱 1/2 · 🔨 1/2" in round 1; select a round-1 cell, `QuestionOptions.HiddenCount` ≥ 0 and options of the same topic; replace with another option if there is one → tree cell updated; set a second Cat in round 1 → allowed, a third → `RuleMessage` not empty and the count still 2/2; move a round-1 topic to round 2 → it is in round 2; patch a cell text "Smoke patched text" → ✎ mark, and after loading the play screen shows it when that cell is played (choose it among the played questions); Final step shows 5 topics, choose order 1 → ✓. `ClippedInCockpit`-style check for the setup window (buttons and texts inside the window) and screenshot `svoyaigra-smoke-question-setup.png`.
- [ ] **Step 2: Build** → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run GameSmoke** → `PASSED`.
- [ ] **Step 5: Commit** `Question setup: board tree with replace, move, specials and text patch`.

### Task 10: Check step, mid-game replace, host notes

**Files:**
- Create: `Views/QuestionsSetup/CheckStep.xaml`, `Views/Cockpit/NotePanel.xaml`
- Modify: `QuestionsSetupViewModel.cs`, `GameViewModel.cs`, `Views/CockpitWindow.xaml` (+ status row button), `Views/CockpitWindow.xaml.cs` (key N), `SvoyaIgra.GameSmoke/Program.cs`, `CLAUDE.md`

**Interfaces:**
- Produces:
  - `QuestionsSetupViewModel`: `ObservableCollection<SetupProblemDto> Problems` (DB check + missing media warnings), `GoToProblemCommand(SetupProblemDto)`; `ObservableCollection<SessionNoteDto> SessionNotes` of the selected session, listed in the Game step; `GetRealQuestionsFromDbCommand` removed (smoke uses `LoadIntoGameCommand`).
  - Mid-game: the Setup overlay's "Open Questions setup" opens the session read-only except replace / patch of unplayed cells; after a replace or patch the game reloads that cell's `Question` in `AllRoundsQuestions` / `FinalQuestions` and logs "… question 123 → 456" / "… text patched".
  - `GameViewModel`: `bool IsNoteShown`, `string NoteText`, `ShowNoteCommand` (always), `SaveNoteCommand` (non-blank; cell and `QuestionId` of `CurrentQuestion` when `IsQuestion`), `HideNoteCommand`; log line "📝 <text>". Key N in the question panel shows the note box; Enter saves, Esc hides (ignored while typing elsewhere).
- `CLAUDE.md`: Question setup steps, `ISessionSetupService` (six Dal services), new tables, results file format 2, notes key N.

- [ ] **Step 1: Smoke checks:** Check step lists no errors for the prepared board; empty one cell through the service (`ReplaceQuestionAsync` cannot empty — set `QuestionId = null` via the context in the smoke) → an error row, `LoadIntoGameCommand` disabled, refill only empty → no error. In round 1 after Start: replace an unplayed cell through the setup → the game's cell shows the new question text, game log has the line, `GetNotesAsync` has the auto note; a played cell's replace → refused. Open a question, press N, type "Smoke note", Enter → `GetNotesAsync` has a Host note with that cell's key and `QuestionId`; the game log has "📝 Smoke note"; the Game step's `SessionNotes` of this session lists it.
- [ ] **Step 2: Build** → FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run GameSmoke** → `PASSED`; run `dotnet test SvoyaIgra/SvoyaIgra.Tests` (whole suite) → all PASS.
- [ ] **Step 5: Commit** `Question setup: check step, replace during the game, host notes`.
