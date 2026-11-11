# Offline package (part 2): Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A prepared session is exported at home into one `.sgpack` file and frozen; on a PC with only the Game and no database it is played from that file with everything written to files; an `.sgresult` file brought home is imported into the database without duplicates; the cockpit log goes to a text file in both modes.

**Architecture:** File formats (package, away journal, results package, board hash) live in `SvoyaIgra.Shared/Offline` with no EF and no WPF. The Dal gets an `IAwayService` (go away / cancel / import, tested on both providers), a freeze rule in `SessionSetupService`, and a file-backed `OfflineSessionSetupService` that implements `ISessionSetupService` over the away journal. The Game registers either the database or the offline service by `Offline:Enabled`; `GameViewModel` does not know which.

**Tech Stack:** .NET 10, EF Core (SQL Server + Npgsql), `System.IO.Compression` zip, `System.Text.Json`, SHA-256, xUnit + Testcontainers, WPF with the Game's own `ViewModelBase` / `RelayCommand`.

**Spec:** `docs/plans/2026-11-11-offline-package.md`

## Global Constraints

- File extensions: game package `.sgpack`, results package `.sgresult`; both are zip files. Every format starts at `Format = 1`; a reader refuses a newer format with an `InvalidDataException` naming the file.
- Config: `Offline:Enabled` (default false), `Offline:Folder` (default `C:\SvoyaIgra\Offline`), read like every other key (`.env` with `NoClobber`, then `AddEnvironmentVariables`). In offline mode the media store is `Local` whatever `MultimediaStore:Provider` says, and no connection string is needed.
- Schema change only in `Game`: `GameSessions.AwayPackageId` (Guid, NULL), `GameSessions.AwayAt` (UTC, NULL), `GameSessionNotes.ExternalId` (Guid, NULL, unique per session). Migrations for `GameDbMigrationContext` and `GameDbMigrationPostgreSqlContext`, then `sh deploy/postgresql/generate-sql.sh` and commit `deploy/postgresql/sql/*.sql` with them. `copy-db` copies the new columns. `MigrationTests` stays green on both.
- A Dal task is done only when its tests pass on `_SqlServer` and `_PostgreSql`. Times are `DateTime.UtcNow`; services return DTOs; a short-lived context per call.
- Freeze: while `AwayPackageId` is set, every write of `ISessionSetupService` on that session (host, members, rename, fill, replace, move, specials, final, patch, notes, start / finish / played) throws `SetupLockedException("The game is away: …")`. Only `IAwayService.ImportAsync` and `CancelAwayAsync` write to it.
- Import: away wins in everything; all DB writes of one import in one transaction; nothing is written when it is refused. Repeating an import (same or later snapshot) adds nothing twice and moves no time.
- The board hash covers, per cell in key order: `Round`, `TopicOrder`, `Level`, `QuestionId`, `Special`, `CatPrice`, `IsChosen`. Not text patches, not `PlayedAt` (so applying the away patches does not break a second import). One implementation (`BoardHash.Compute`), used at export and at import.
- Away text patches write the same automatic note text as `SessionSetupService.SetOverrideAsync` does at home (one shared helper).
- The game log line file sits next to the results file: same name, `.log.txt` instead of `.json`; append-only; a write failure is reported once and the game goes on.
- Run tests, the Game and GameSmoke against LocalDB, never Azure: `ConnectionStrings__SvoyaIgraDbContext='Server=(localDb)\MSSQLLocalDB;Database=SvoyaIgra;Trusted_Connection=True;TrustServerCertificate=True'`, `Database__Provider=SqlServer`, `MultimediaStore__Provider=Local`, `MultimediaStore__RootPath=C:\SvoyaIgra\MultimediaStore`. Apply the new Game migration to that LocalDB before GameSmoke. Stop any running Game / WSTestServer first.
- UI text in the Game stays English. Nothing about other quiz programs goes into tracked files.

## Review Focus

1. Importing twice after the first import applied text patches: the second import must not be refused as "board changed" and must add nothing. Pinned in Task 4 (`Import_twice_adds_nothing_and_is_not_refused`).
2. Opening a re-exported package (new PackageId) on a PC where that game already started away: refused, journal untouched; reopening the same package keeps the journal. Pinned in Task 5.
3. Media files with spaces and non-ASCII names, and two questions sharing one MultimediaId: survive the package round trip. Pinned in Task 1.
4. A crash in the middle of a journal write leaves the previous journal readable. Pinned in Task 2.
5. Import when the home results folder already has a results file of that session: the one with more events stays under the normal name, the other is renamed with a suffix, nothing is deleted. Pinned in Task 2 (`PlaceResults_*`).

---

### Task 1: Game package format and board hash

**Files:**
- Create: `SvoyaIgra/SvoyaIgra.Shared/Offline/GamePackage.cs` (records), `GamePackageFile.cs` (write / open / extract), `BoardHash.cs`
- Test: `SvoyaIgra/SvoyaIgra.Tests/GamePackageTests.cs` (no database; plain `[Fact]`s, temp folders)

**Interfaces:**
- Produces:
  - `record PackageCell(int Round, int TopicOrder, int Level, string TopicName, string? SourceTopicName, int? QuestionId, string? BankText, string? BankAnswer, string? TextOverride, string? AnswerOverride, int QuestionType, string MultimediaId, int Special, int? CatPrice, bool IsChosen, DateTime? PlayedAt)`
  - `record PackageTeam(int Index, string Name, IReadOnlyList<string> Members)`
  - `record PackageGame(string? HostName, IReadOnlyList<PackageTeam> Teams, IReadOnlyList<PackageCell> Cells)`
  - `record PackageFileEntry(string Path, long Size, string Sha256)` (path with `/`, hex lower case)
  - `record PackageManifest(int Format, Guid PackageId, Guid SessionId, string? Name, string Lang, DateTime BuiltAt, string GameVersion, string BoardHash, IReadOnlyList<PackageFileEntry> Files)`; `const int CurrentFormat = 1`
  - `record PackageMediaFile(string MultimediaId, string For, string FileName, string SourcePath)` (`For` = `Question` / `Answer`)
  - `static class BoardHash { string Compute(IEnumerable<PackageCell> cells) }`
  - `static class GamePackageFile`:
    - `PackageManifest Write(string path, Guid packageId, Guid sessionId, string? name, string lang, string gameVersion, PackageGame game, IReadOnlyList<PackageMediaFile> media)`: zip with `manifest.json`, `game.json`, `media/<id lower>/<For>/<file>`; writes to `path + ".tmp"` then moves.
    - `(PackageManifest Manifest, PackageGame Game) Open(string path)`: refuses a newer format, a missing / extra / wrong-size / wrong-hash file (message names the file).
    - `void Extract(string path, string gameFolder, string mediaRoot)`: `Open` first; `manifest.json` and `game.json` into `gameFolder`; media into `mediaRoot/<id>/<For>/<file>`, skipping a file that exists with the same size and SHA-256.
  - JSON with `GameResultsStore.JsonOptions`.

- [ ] **Step 1: Write the failing tests** in `GamePackageTests`:
  - `Round_trip_keeps_the_game_and_the_media`: write a package with 2 teams, 3 cells (one Cat with `SourceTopicName` and `CatPrice` 100, one patched), media `a b ü.jpg` in `Question` and `ans.png` in `Answer`; `Open` returns equal `PackageGame` (record equality per cell) and `Manifest.Files.Count == 4` (manifest not listed: game.json + media); `Extract` puts `mediaRoot/<id>/Question/a b ü.jpg` with the same bytes.
  - `Two_cells_with_one_multimedia_id_store_it_once`.
  - `A_changed_file_is_refused`: rewrite one media entry inside the zip → `Open` throws `InvalidDataException` whose message contains its path.
  - `An_extra_or_missing_file_is_refused`.
  - `A_newer_format_is_refused` (manifest `Format = 2`).
  - `Extract_does_not_rewrite_an_equal_file` (last write time unchanged).
  - `Board_hash_ignores_patches_and_played_but_not_the_board`: same hash after changing `TextOverride`, `AnswerOverride`, `PlayedAt` or cell order; different after changing each of `QuestionId`, `Special`, `CatPrice`, `IsChosen`.
- [ ] **Step 2: Run** `dotnet test SvoyaIgra/SvoyaIgra.Tests --filter "FullyQualifiedName~GamePackageTests"` — Expected: build FAIL (types missing).
- [ ] **Step 3: Implement** the records, `BoardHash` (SHA-256 of the key-ordered fields joined with `\u001f` per field and `\n` per cell, hex lower) and `GamePackageFile` (`ZipArchive`; `Extract` checks the zip entry path stays under the target folder).
- [ ] **Step 4: Run** the same filter — Expected: PASS.
- [ ] **Step 5: Commit** `Offline: game package format and board hash`.

### Task 2: Away journal, results package, log file name

**Files:**
- Create: `SvoyaIgra/SvoyaIgra.Shared/Offline/AwayJournal.cs`, `ResultsPackageFile.cs`
- Modify: `SvoyaIgra/SvoyaIgra.Shared/GameResults/GameResultsStore.cs` (log file name)
- Test: `SvoyaIgra/SvoyaIgra.Tests/AwayJournalTests.cs`

**Interfaces:**
- Produces:
  - `class AwayJournal { int Format = 1; Guid SessionId; Guid PackageId; DateTime? StartedAt; DateTime? FinishedAt; List<AwayPlayed> Played; List<AwayNote> Notes; List<AwayPatch> Patches; List<AwayTeamName> TeamNames }`
  - `record AwayPlayed(int Round, int TopicOrder, int Level, DateTime At)`; `record AwayNote(Guid Id, DateTime At, int Kind, string Text, int? Round, int? TopicOrder, int? Level, int? QuestionId)`; `record AwayPatch(Guid Id, DateTime At, int Round, int TopicOrder, int Level, int? QuestionId, string? Text, string? Answer)`; `record AwayTeamName(int Index, string Name)` (one per index, last write wins).
  - `static class AwayJournalStore { AwayJournal Load(string path); void Save(string path, AwayJournal journal) }` — Save through `path + ".tmp"` + move, like `GameResultsStore.Save`.
  - `record ResultsManifest(int Format, Guid SessionId, Guid PackageId, string BoardHash, DateTime SnapshotAt)`
  - `record ResultsPackage(ResultsManifest Manifest, AwayJournal Journal, GameResultsFile? Results, string? ResultsFileName, string? Log)`
  - `static class ResultsPackageFile`:
    - `void Write(string path, ResultsManifest manifest, AwayJournal journal, string? resultsPath, string? logPath)`
    - `ResultsPackage Read(string path)` (refuses a newer format)
    - `string PlaceResults(ResultsPackage package, string resultsFolder)`: writes the results file and the log under `GameResultsStore.FileName` / `LogFileName`; if a results file of that session already exists, the one with more events keeps the normal name and the other gets the suffix `.home` (or `.away`) before `.json`; nothing is deleted. Returns the path that won.
  - `GameResultsStore.LogFileName(GameResultsFile results)` = `FileName(results)` with `.json` replaced by `.log.txt`.

- [ ] **Step 1: Write the failing tests:**
  - `Journal_round_trip` (every list filled).
  - `A_crash_mid_write_keeps_the_previous_journal`: save, then leave a garbage `journal.json.tmp` beside it → `Load` returns the saved one; next `Save` succeeds.
  - `Results_package_round_trip` (with results file and log; and without both).
  - `PlaceResults_into_an_empty_folder`.
  - `PlaceResults_keeps_the_file_with_more_events` — two cases (home has more / away has more); both files exist afterwards, the winner under `FileName`.
  - `Log_file_name_is_the_results_name_with_log_txt`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~AwayJournalTests"` — Expected: build FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `Offline: away journal and results package`.

### Task 3: Schema and freeze

**Files:**
- Modify: `SvoyaIgra/SvoyaIgra.Dal/Bo/GameSession.cs`, `Bo/GameSessionNote.cs`, `ModelBuilderExtensions.cs` (unique index `(SessionId, ExternalId)`), `DatabaseCopier.cs` (new columns; `AwayAt` is UTC), `Dto/SessionSetupDtos.cs`, `Services/SessionSetupService.cs`
- Create: migrations `AddAway` in `SvoyaIgra.DbMigrations/Migrations/Game` and `Migrations/Game/PostgreSql`; regenerated `deploy/postgresql/sql/*.sql`
- Test: `SvoyaIgra/SvoyaIgra.Tests/SessionSetupServiceTests.cs`, `DatabaseCopierTests.cs`, `Infrastructure/Seed.cs`

**Interfaces:**
- Produces:
  - `GameSession.AwayPackageId : Guid?`, `GameSession.AwayAt : DateTime?`, `GameSessionNote.ExternalId : Guid?`
  - `SessionSummaryDto` gains `Guid? AwayPackageId` (last parameter); the setup shows "away" when it is set.
  - `Seed.AwayAsync(Guid sessionId, Guid packageId)` sets the two columns directly (for freeze tests before Task 4 exists).
  - `internal static string SessionSetupService.OverrideNoteText(string topicName, int price, string? text, string? answer)` — the text `SetOverrideAsync` writes today, moved into a helper (no behaviour change).

- [ ] **Step 1: Write the failing tests** (both providers via the existing base class):
  - `An_away_session_refuses_every_change`: one `Assert.ThrowsAsync<SetupLockedException>` each for `SetHostAsync`, `SetTeamMembersAsync`, `RenameTeamAsync`, `FillRandomAsync`, `ReplaceQuestionAsync`, `ReplaceTopicAsync`, `MoveTopicAsync`, `SetSpecialAsync`, `ChooseFinalAsync`, `SetOverrideAsync`, `AddNoteAsync`, `MarkStartedAsync`, `MarkFinishedAsync`, `MarkPlayedAsync`; the board is unchanged afterwards.
  - `The_session_list_shows_the_away_package`.
  - `DatabaseCopierTests`: the new columns are copied (extend the seeded rows and `AssertEveryTableIsCopied`).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~SessionSetupServiceTests|FullyQualifiedName~DatabaseCopierTests"` — Expected: build FAIL.
- [ ] **Step 3: Implement** the columns, index, DTO field, the freeze check (one private helper used by every write), `OverrideNoteText`, copier; add the two migrations (`dotnet ef migrations add AddAway --context GameDbMigrationContext --output-dir Migrations/Game` and the PostgreSQL one), run `sh deploy/postgresql/generate-sql.sh`.
- [ ] **Step 4: Run** the filter plus `MigrationTests` — Expected: PASS on both providers.
- [ ] **Step 5: Commit** `Offline: away columns and freeze` (migrations and generated SQL included).

### Task 4: Away service in the Dal (go away, cancel, import)

**Files:**
- Create: `SvoyaIgra/SvoyaIgra.Dal/Services/IAwayService.cs`, `AwayService.cs`; DTOs in `Dto/AwayDtos.cs`
- Modify: `SvoyaIgra/SvoyaIgra.Dal/DatabaseConfiguration.cs` (register singleton), `CLAUDE.md` service count
- Test: `SvoyaIgra/SvoyaIgra.Tests/AwayServiceTests.cs` (`AwayServiceTests<TDb>` + `_SqlServer` / `_PostgreSql`, like `SessionSetupServiceTests`)

**Interfaces:**
- Consumes: Task 1 `PackageGame`, `PackageCell`, `BoardHash`; Task 2 `AwayJournal`, `ResultsManifest`; Task 3 columns, freeze, `OverrideNoteText`.
- Produces:
  - `record AwayExportDto(Guid PackageId, Guid SessionId, string? Name, string Lang, PackageGame Game, string BoardHash)`
  - `record ImportSummaryDto(int PlayedCells, int Notes, int Patches, int TeamNames, bool Started, bool Finished)` (counts of what this import added or changed)
  - `interface IAwayService`:
    - `Task<AwayExportDto> GoAwayAsync(Guid sessionId)` — `CheckAsync` errors → `SetupRuleException` listing them; a started session → `SetupLockedException`; sets `AwayPackageId` (a new Guid, or keeps the existing one: a second export while away is the same package) and `AwayAt`.
    - `Task CancelAwayAsync(Guid sessionId)` — refused (`SetupLockedException`) once anything was imported (`StartedAt` set or a note with `ExternalId`); clears both columns.
    - `Task<ImportSummaryDto> ImportAsync(ResultsManifest manifest, AwayJournal journal)` — refusals (`SetupRuleException`, nothing written): no such session ("from another database"), not away or another `AwayPackageId` ("away was cancelled or another package was exported"), `BoardHash.Compute` of the board ≠ `manifest.BoardHash`. Then in one transaction: `StartedAt` / `FinishedAt` from the journal (set if null or different), `PlayedAt` per played cell (set if null), patches in `At` order onto `TextOverride` / `AnswerOverride` of the matching cell with the same `QuestionId` (others skipped and counted out), notes with `ExternalId` not yet in the session (new `Seq` after the last), team names.
  - `PackageGame` from a board: host name, teams with member names, every cell with bank text and overrides.

- [ ] **Step 1: Write the failing tests:**
  - `Go_away_returns_the_board_and_freezes`: `Game.Cells` equal the board (key, question, special, cat price, overrides, chosen); `BoardHash` = `BoardHash.Compute(Game.Cells)`; then `RenameTeamAsync` throws `SetupLockedException`.
  - `Go_away_twice_is_the_same_package`.
  - `Go_away_with_check_errors_is_refused` (an empty cell).
  - `Cancel_away_unfreezes_and_the_old_package_cannot_be_imported`.
  - `Cancel_away_after_an_import_is_refused`.
  - `Import_writes_times_cells_notes_patches_names`: a journal with start, finish, 2 played cells, a host note about a cell, a patch with its auto note, a renamed team → session `Played`, the two `PlayedAt`, `GetNotesAsync` has both notes, the cell shows the patched text, the team name changed; summary counts 2/2/1/1, `Started` and `Finished` true.
  - `Import_twice_adds_nothing_and_is_not_refused`: second `ImportAsync` of the same journal → summary all zero / false, notes count unchanged, times unchanged.
  - `A_later_snapshot_adds_only_the_new_records`.
  - `Import_into_another_database_is_refused` (unknown session id).
  - `Import_with_a_changed_board_hash_is_refused_and_writes_nothing`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~AwayServiceTests"` — Expected: build FAIL.
- [ ] **Step 3: Implement** (a transaction via `db.Database.BeginTransactionAsync()`; the freeze check must let the import itself write).
- [ ] **Step 4: Run** — Expected: PASS on both providers; then the whole suite `dotnet test SvoyaIgra/SvoyaIgra.Tests` — Expected: all pass.
- [ ] **Step 5: Commit** `Offline: away service: go away, cancel, import`.

### Task 5: Offline session service over the journal

**Files:**
- Create: `SvoyaIgra/SvoyaIgra.Dal/Offline/OfflineOptions.cs`, `OfflineSessionSetupService.cs`, `OfflineGames.cs`
- Test: `SvoyaIgra/SvoyaIgra.Tests/OfflineSessionSetupServiceTests.cs` (no database)

**Interfaces:**
- Consumes: Tasks 1–2 file APIs; `ISessionSetupService` and its DTOs; `SessionSetupService.Nominal`, `OverrideNoteText`.
- Produces:
  - `class OfflineOptions { bool Enabled; string Folder = @"C:\SvoyaIgra\Offline"; }` (section `Offline`)
  - `class OfflineGames(IOptions<OfflineOptions>)`:
    - `Guid OpenPackage(string packagePath, string mediaRoot)` — `GamePackageFile.Extract` into `<Folder>/<SessionId>`; creates `journal.json` (with `PackageId`) if missing; if a journal exists with another `PackageId` and `StartedAt` set → `SetupLockedException` ("this game already started with another package"), nothing extracted; another `PackageId` and not started → journal replaced. Returns the session id.
    - `string JournalPath(Guid sessionId)`, `string GameFolder(Guid sessionId)`
    - `ResultsManifest SnapshotManifest(Guid sessionId)`
  - `class OfflineSessionSetupService(IOptions<OfflineOptions>) : ISessionSetupService` — implemented from the unpacked games: `GetSessionsAsync` (every folder with a valid `manifest.json`), `GetSessionAsync` (status from the journal, team names from the journal over the package, `AwayPackageId` = the package), `GetBoardAsync` (`BoardCellDto` from `PackageCell`: `Question` as `QuestionDto` from bank text / type / media, overrides from the latest journal patch, `PlayedAt` from package or journal, `AuthorPlays = false`, `PlayedBefore = []`), `MarkStartedAsync` / `MarkFinishedAsync` / `MarkPlayedAsync` (first call counts), `RenameTeamAsync`, `SetOverrideAsync` (played cell → `SetupLockedException`; adds an `AwayPatch` and an Auto `AwayNote` with `OverrideNoteText`), `AddNoteAsync`, `GetNotesAsync` (journal notes as `SessionNoteDto`, `Seq` = position), `GetQuestionNotesAsync` (across journals in the folder), `CheckAsync` (`[]`). Every other method throws `SetupLockedException("Not available away: prepare the game at home.")`. Each write saves the journal before returning.

- [ ] **Step 1: Write the failing tests:**
  - `Open_package_lists_the_game_with_its_board`: a package from Task 1 helpers → `GetSessionsAsync` has it (Prepared), `GetBoardAsync` cells match the package (topic, Cat source, price via question type, patched text).
  - `Writes_go_to_the_journal_and_survive_a_restart`: start, played cell, note, patch, rename → a new `OfflineSessionSetupService` instance reads them back (status Playing, `PlayedAt` set, notes 2, patched text, team name).
  - `A_patch_on_a_played_cell_is_refused`.
  - `Preparation_methods_are_refused_away` (`FillRandomAsync`, `ReplaceQuestionAsync`, `CreateSessionAsync`).
  - `Reopening_the_same_package_keeps_the_journal`.
  - `A_new_package_for_a_started_game_is_refused`; `A_new_package_before_the_start_replaces_the_journal`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~OfflineSessionSetupServiceTests"` — Expected: build FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — Expected: PASS.
- [ ] **Step 5: Commit** `Offline: session service over the away journal`.

### Task 6: Cockpit log to a file (both modes)

**Files:**
- Modify: `SvoyaIgra/SvoyaIgra.Game/Services/GameResultsRecorder.cs` (`AppendLog`), `ViewModels/GameViewModel.cs` (`Log` calls it), `SvoyaIgra.GameSmoke/Program.cs`

**Interfaces:**
- Produces: `GameResultsRecorder.AppendLog(DateTime at, string? playerName, string text)` — creates `Current` like `Add` does when there is none (test game), appends `HH:mm:ss  [player]  text` (no brackets part without a player) to `Path.Combine(Folder, GameResultsStore.LogFileName(Current))`; a failure is reported once (same `Report` path) and swallowed. `string? LogPath` (null before `Current`).

- [ ] **Step 1: Write the failing smoke check** after the first scored question: `File.ReadAllText(recorder.LogPath)` contains the log line of that score (`Check(..., "the cockpit log goes to <name>.log.txt")`) and the file name equals the results file name with `.log.txt`.
- [ ] **Step 2: Run** the smoke (`dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- --lang ru` with the LocalDB env) — Expected: `SMOKE FAILED` on that check.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the smoke — Expected: `SMOKE PASSED`.
- [ ] **Step 5: Commit** `Game: cockpit log to a text file next to the results`.

### Task 7: Offline wiring in the Game

**Files:**
- Modify: `SvoyaIgra/SvoyaIgra.Game/App.xaml.cs`, `DiConfiguration.cs` / `OptionsConfiguration.cs` (as found), `ViewModels/QuestionsSetupViewModel.cs` (constructor), `appsettings.json` (`Offline` section with defaults), `.env.example` (commented `Offline__Enabled`)

**Interfaces:**
- Consumes: Task 5 `OfflineOptions`, `OfflineGames`, `OfflineSessionSetupService`.
- Produces:
  - Offline: no `AddSvoyaIgraDb`; `ISessionSetupService` → `OfflineSessionSetupService`, `OfflineGames` singleton; the configuration gets `MultimediaStore:Provider = Local` layered over it before `AddMultimediaStore`.
  - Online: as today, plus `OfflineGames` is not registered.
  - `QuestionsSetupViewModel` constructor: `ITopicService? topicService = null, IQuestionService? questionService = null, IGameService? gameService = null, IAuthorService? authorService = null, IAwayService? away = null, OfflineGames? offlineGames = null` (DI passes the default when a service is not registered); `bool IsOffline` = `offlineGames != null`.
  - `GameViewModel` unchanged.

- [ ] **Step 1: Write the failing smoke check** as a new GameSmoke option `--offline-startup` (this task adds it; Task 9 reuses the child-process pattern): with `Offline__Enabled=true`, `ConnectionStrings__SvoyaIgraDbContext` empty and `Database__Provider=Nope`, `new App()` builds, the cockpit opens, `ServiceProvider.GetRequiredService<ISessionSetupService>()` is `OfflineSessionSetupService`. For this task, run that child mode alone: `dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- --offline-startup` — Expected: FAIL (connection string required).
- [ ] **Step 2: Implement.**
- [ ] **Step 3: Run** `--offline-startup` — Expected: passes; and the full online smoke — Expected: `SMOKE PASSED`.
- [ ] **Step 4: Commit** `Game: offline mode without a database`.

### Task 8: Setup UI: export, cancel, import, offline window, export results

**Files:**
- Create: `SvoyaIgra/SvoyaIgra.Game/Services/AwayExporter.cs`, `ViewModels/QuestionsSetupViewModel.Away.cs`
- Modify: `Views/QuestionsSetup/GameStep.xaml`, `CheckStep.xaml`, `BoardStep.xaml` / `CellPanel.xaml` (offline: read-only, patch only), `Views/Questions/QuestionsSetupWindow.xaml` (steps 2–5 hidden offline except Board / Final read-only), `Views/GamePhases` Results cockpit area or `CockpitWindow.xaml` (Export results button in the Results phase), `ViewModels/QuestionsSetupViewModel.Sessions.cs` (status text "away"; Load / Continue / Start disabled for an away session at home)

**Interfaces:**
- Consumes: Task 4 `IAwayService`, Task 5 `OfflineGames`, Task 1–2 file APIs, `IMultimediaStore` (`PrefetchAsync`, `ListMultimedia`, `GetMultimediaPath`), `GameResultsRecorder` (`Current`, `Folder`, `LogPath`).
- Produces (all commands go through `SafeAsync`; file dialogs sit behind settable `Func<string?>` properties so the smoke can answer them, like `Confirm`):
  - `AwayExporter.ExportAsync(Guid sessionId, string path) : Task<IReadOnlyList<string>>` — `GoAwayAsync`, prefetch, collect every media file, `GamePackageFile.Write`; returns the questions without media (shown in `SetupMessage`).
  - Home: `ExportPackageCommand` (Check step, enabled when no errors), `CancelAwayCommand`, `ImportResultsCommand` (Game step: `ResultsPackageFile.Read` → `ImportAsync` → `PlaceResults` into `GameResults:Path` → summary in `SetupMessage` → refresh the list). Properties `SaveFileAsk`, `OpenFileAsk`.
  - Away: `OpenPackageCommand` (Game step), the session list from `OfflineSessionSetupService`, Board / Final trees read-only with only the text patch enabled, `LoadIntoGameCommand` as today.
  - `ExportResultsCommand` (in setup for the current away game, and a button in the cockpit's Results phase bound to the same command through `ViewModelLocator.QuestionsSetupViewModel`): `ResultsPackageFile.Write(path, offlineGames.SnapshotManifest(id), journal, results file path, log path)`.

- [ ] **Step 1: Write the failing smoke checks** (online run, after the board steps): export to a temp `.sgpack` → file opens with `GamePackageFile.Open`, list shows the session as away, `LoadIntoGameCommand` disabled for it, `RenameTeamAsync` refused with a message; `CancelAwayCommand` → editable again; export again (kept away for Task 9).
- [ ] **Step 2: Run** the smoke — Expected: `SMOKE FAILED` on those checks.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the smoke — Expected: `SMOKE PASSED`.
- [ ] **Step 5: Commit** `Game: export package, cancel away, import results, offline setup`.

### Task 9: GameSmoke: the whole trip, and docs

**Files:**
- Modify: `SvoyaIgra/SvoyaIgra.GameSmoke/Program.cs` (child modes), `CLAUDE.md` (offline mode, formats, `IAwayService`, seven Dal services, `Offline:*` keys, GameSmoke option)

**Interfaces:**
- Produces: GameSmoke options `--offline-startup` (Task 7) and `--offline-game <sgpack> --results-out <sgresult>`: the child process runs with `Offline__Enabled=true`, an empty connection string, `Offline__Folder` and `GameResults__Path` in a temp folder, `MultimediaStore__RootPath` in a temp folder; exit 0 = passed. The parent (online run) starts it with `Process.Start` on its own exe and waits.

- [ ] **Step 1: Write the failing checks:**
  - Child: `OpenPackageCommand` with the exported package; the list shows it; Load into game; the board matches the package (prices, Cat, Auctions, team names); media file of a question exists under the temp `RootPath`; Start; open a cell, score; patch an unplayed cell's text (the game shows it); a note; "crash" = `ContinueSessionAsync` on a fresh service instance → same scores and grey cells; Results; `ExportResultsCommand` to `--results-out`. Any database access fails the run (the connection string is empty and `Database__Provider` invalid, so a Dal call throws).
  - Parent: after the child exits 0, `ImportResultsCommand` with the `.sgresult` → session Played in LocalDB, `PlayedAt` on the played cells, the note and the patch are there, the results file and the log are in the parent's results folder; a second import → summary all zero.
- [ ] **Step 2: Run** the smoke — Expected: `SMOKE FAILED` (child mode missing).
- [ ] **Step 3: Implement** the child mode and the parent steps; update `CLAUDE.md`.
- [ ] **Step 4: Run** the smoke — Expected: `SMOKE PASSED`; `dotnet test SvoyaIgra/SvoyaIgra.Tests` — Expected: all pass on both providers.
- [ ] **Step 5: Commit** `GameSmoke: away trip end to end; docs`.
