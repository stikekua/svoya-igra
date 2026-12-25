# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

"Svoya Igra" (Своя игра, a Jeopardy-style quiz show): WPF host apps in `SvoyaIgra/` plus ESP8266 buzzer-button firmware in `Buttons/`. Game rules live in the GitHub Wiki, not in the repo.

## Commands

All .NET projects target `net10.0` / `net10.0-windows` (WPF, Windows only); `global.json` requires SDK 10.0.100 or a later feature band. There is no CI.

Package versions are central: `SvoyaIgra/Directory.Packages.props` holds every version, and `.csproj` files use `<PackageReference Include="..." />` without `Version`. `dotnet-ef` is a local tool (`dotnet-tools.json`): run `dotnet tool restore` once per clone.

```bash
dotnet build SvoyaIgra/SvoyaIgra.sln
dotnet run --project SvoyaIgra/SvoyaIgra.Game            # main game (host cockpit + play screen)
dotnet run --project SvoyaIgra/SvoyaIgra.QuestionTool    # question bank editor / CSV import
dotnet run --project SvoyaIgra/SvoyaIgra.MultimediaViewer
dotnet run --project SvoyaIgra/SvoyaIgra.Btn.WSTestServer  # fake button server on ws://localhost:81

dotnet test SvoyaIgra/SvoyaIgra.Tests                    # Dal tests on LocalDB and PostgreSQL (Docker needed)
dotnet test SvoyaIgra/SvoyaIgra.Tests --filter "FullyQualifiedName~GameServiceTests"   # one class
dotnet test SvoyaIgra/SvoyaIgra.Game.Tests               # the whole game without a window or a database, ~2 s
dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- --parallel --lang ru   # the whole game in parts at the same time, ~1.5 min; exit 0 = passed
dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- --part final --lang ru  # one part: setup, board, rounds, specials, bids, final, away
dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- --lang ru   # the same as one game, phase after phase, ~5 min
dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- --provider PostgreSql --connection "<cs>" --lang ru
dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- --offline-startup   # the Game in offline mode, no database
dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- --themes            # the play screen in every theme, no database, ~1 min

# local PostgreSQL 17 for development on 127.0.0.1:5433 (password in the gitignored .env.postgres-dev)
docker compose -f docker/postgres-dev/compose.yaml --env-file .env.postgres-dev up -d
# local S3 for media on 127.0.0.1:9100 (keys in the gitignored .env.s3-dev)
docker compose -f docker/s3-dev/compose.yaml --env-file .env.s3-dev up -d
# copy a local media folder into the bucket from MultimediaStore__S3__* and compare size + MD5
dotnet run --project SvoyaIgra/SvoyaIgra.TestClient -- upload-media --from C:\SvoyaIgra\MultimediaStore [--create-bucket] [--verify-only]
# copy a whole database into a freshly migrated, empty one (any provider to any provider)
dotnet run --project SvoyaIgra/SvoyaIgra.TestClient -- copy-db --from-provider SqlServer --from "<cs>" --to-provider PostgreSql --to "<cs>" [--verify-only]
```

- `SvoyaIgra.Tests` (xUnit): every test class is written once against `TestDatabase` and has one subclass per provider (`…_SqlServer` on LocalDB, `…_PostgreSql` in a `postgres:17-alpine` Testcontainers container shared by the run). Each class gets its own database built by the real migrations and dropped afterwards; each test starts with empty tables (`ResetAsync`) and seeds its own rows via `Seed`. `SVOYAIGRA_TESTS_SQLSERVER` points the SQL Server tests at another server than LocalDB `MSSQLLocalDB`. A change counts as done only when both providers pass. `S3MultimediaStoreTests` run against a Versity S3 Gateway container (`TestS3`, a bucket per test): open-source MinIO is archived and no longer ships images or binaries, so `docker/s3-dev` uses the same gateway; the app speaks plain S3 either way.
- `SvoyaIgra.Game.Tests` (xUnit, `net10.0-windows`) plays the real `GameViewModel` with services that remember what they were asked (`TestGame`: board, hub, media, windows, setup service). What the game does is tested here first; `GameSmoke` is for what only it can see: views, sizes, real files, the database. Tests stay synchronous (the view model belongs to its thread), and WPF timers do not tick.
- `SvoyaIgra.GameSmoke` runs the real Game app in-process: drives the cockpit commands through every phase and question type, presses buzzers through an in-process `Btn.WSTestServer`, takes every error the Game reports (`HostMessages`) and every MessageBox as a failure, and reports missing media as data warnings. It needs a desktop session, so it is not a CI job. It writes one game session per run, defaults to LocalDB `SvoyaIgra`, and refuses Azure unless `--allow-azure`. Options: `--connection`, `--provider`, `--lang`, `--stuck-after`, `--port` (its button server). While working run the part you change (`GameSmoke/Parts.cs`), before a commit `--parallel` (all parts and the themes, each a process with its own session and port; logs in `%TEMP%\svoyaigra-smoke-parts`); the undivided run is needed only after a change of the phase order. A new check goes behind `Covers(Part.X)`. Every run fails on what WPF tells only a debugger (`GameSmoke/WpfTrace.cs`: a failed binding, a missing resource). The run also prepares a second session, exports it as a package, plays it in a second process of itself in offline mode (`--offline-game <sgpack> --results-out <sgresult>`, no database at all) and imports the results back; `--offline-startup` only starts the Game offline (`GameSmoke/Offline.cs`); `--themes` shows every play screen in every theme on test questions, checks cell sizes, fonts and the Look step, and saves screenshots to `%TEMP%\svoyaigra-smoke-themes` (`GameSmoke/Themes.cs`): run it after any change of a play screen view. Media come from the Game's configured store; set `MultimediaStore__Provider=S3` and `MultimediaStore__S3__*` in the environment to run it on S3.
- Deploying to a real PostgreSQL server (owner and app roles, grants, `pg_hba`, migrations, copy, checks): `deploy/postgresql/README.md`. `setup-app-role.sql` must be re-run after a migration only if it adds a schema; new tables in `"QBank"`/`"Game"` are covered by default privileges. `verify-app-role.sh` proves the app role's rights by trying them. `deploy/postgresql/sql/*.sql` are the PostgreSQL migrations as idempotent SQL (for a server without the SDK); after adding a PostgreSQL migration run `sh deploy/postgresql/generate-sql.sh` and commit the result with it (`--check` exits 1 if stale).
- `copy-db` (`Dal/DatabaseCopier.cs`) keeps Ids, moves PostgreSQL identity sequences, converts SQL Server's zone-less game times (local before 2026-10-28; `--source-times`), then compares row counts and a hash of every table. It refuses a non-empty target and Azure without `--allow-azure`.

EF Core migrations live in `SvoyaIgra.DbMigrations`: **two** schemas times **two** providers = four contexts, so `--context` is always required, and every model change needs a migration for both providers. Run from that project folder (the factories read `appsettings.json` and `.env` there):

```bash
cd SvoyaIgra/SvoyaIgra.DbMigrations
dotnet ef migrations add <Name> --context QBankDbMigrationContext --output-dir Migrations/QBank
dotnet ef migrations add <Name> --context GameDbMigrationContext  --output-dir Migrations/Game
dotnet ef migrations add <Name> --context QBankDbMigrationPostgreSqlContext --output-dir Migrations/QBank/PostgreSql
dotnet ef migrations add <Name> --context GameDbMigrationPostgreSqlContext  --output-dir Migrations/Game/PostgreSql
dotnet ef database update --context QBankDbMigrationContext
dotnet ef migrations has-pending-model-changes --context QBankDbMigrationContext  # model vs snapshot, no DB needed
```

- SQL Server contexts use `ConnectionStrings:SvoyaIgraDbContext`. PostgreSQL contexts use `ConnectionStrings:SvoyaIgraDbMigrations` (the schema owner role, never the app role; no fallback) and have no seed rows, because a PostgreSQL database is filled by `copy-db`.

Firmware is built and flashed with the Arduino IDE (ESP8266 core). Each `Buttons/<Sketch>/` folder is one sketch; the extra `.ino` files in a folder are tabs of the same sketch.

## Architecture

### Database: one DB, two schemas, provider chosen by config
- `SvoyaIgra.Dal` holds entities (`Bo/`), DTOs, services, and the one `SvoyaIgraDbContext` (both schemas).
- The model is defined only in `ModelBuilderExtensions`: `AddQBankModel()` creates the `QBank` schema (Author, Topic, Question, and Person: a host, player or author, linked to at most one Author) and `AddGameModel()` creates the `Game` schema (GameSessions; the preparation of a game: GameSessionTeams, GameSessionTeamMembers, GameSessionCells (the board per cell) and GameSessionNotes; the results of played games: GameSessionPlayers and GameScoreEvents, keyed by session and Seq; all deleted with their session). Ids from `Game` into `QBank` (people, topics, questions) have no foreign key: the two schemas migrate separately.
- Every app calls `services.AddSvoyaIgraDb(config)` (`Dal/DatabaseConfiguration.cs`). It reads `Database:Provider` (`SqlServer` default, or `PostgreSql`; see `docs/plans/2026-10-27-p2-postgresql.md`) and the `SvoyaIgraDbContext` connection string. Table and column names are PascalCase on both providers (quoted in PostgreSQL: `"QBank"."Question"`). It registers `IDbContextFactory<SvoyaIgraDbContext>` and the seven Dal services as singletons (`IGameResultsService` stores a results file; saving it again adds only new events; `ISessionSetupService` holds every preparation rule, see Question setup below; `IAwayService` freezes a session for an away game and imports what it wrote, see Away games below).
- Services open a short-lived context per call (`await using var db = await _dbContextFactory.CreateDbContextAsync()`) and return materialized results, never an `IQueryable`, because the ViewModels that hold them are singletons.
- Queries must behave the same on every provider: keep `OrderBy(x => Guid.NewGuid())` for random order (`EF.Functions.Random()` is `RAND()` on SQL Server, evaluated once per query), compare names with `ToLower()` on both sides, and store times as `DateTime.UtcNow`.
- Migrations use separate contexts per schema (`QBankDbMigrationContext`, `GameDbMigrationContext`), each with its own `__EFMigrationsHistory` table in its schema. Seed data is in `DbMigrations/Data/InitialData.cs`, added through the virtual `AddSeedData` so a provider-specific subclass can skip it.
- When you change the model, edit `ModelBuilderExtensions` and add a migration for the matching context.

### App wiring (all WPF apps follow the same pattern)
- `App.xaml.cs` builds `IConfiguration` from `appsettings.json` (connection string `SvoyaIgraDbContext`) and starts a Generic Host. It exposes `App.ServiceProvider` as a static.
- ViewModels and windows are DI singletons and transients. XAML reaches the ViewModels through `ViewModelLocator`, a static resource that calls `App.ServiceProvider.GetRequiredService<T>()`. Add new VMs and windows to the DI registrations in `App.xaml.cs`, a VM also to the locator.
- The QuestionTool, MultimediaViewer and ButtonClient apps use CommunityToolkit.Mvvm. The Game app uses its own `ViewModelBase` and `RelayCommand` in `ViewModels/Helpers`.

### Game app
- A single `GameViewModel` (~2550 lines in partial files by topic) drives two windows. `CockpitWindow` is the host's control panel. `PlayScreenWindow` is the audience screen, opened by `IGameWindows`.
- What the view model does not do itself is in `Services`: `IHostMessages` (an error is a red strip in the cockpit and a line in the game log, never a box; `App` reports every unhandled exception there, so do not wrap methods in try / catch to show it; `Guard` only where the rest must still happen), `IPlayScreenMedia` (sound and video by `MediaRole`, the second try; a view hands its player over with `play:Media.Role`), `IGameWindows`.
- The rules of the game are classes without WPF in `SvoyaIgra.Shared/Rules`, with a test per case: `GamePhases` (Next, Back, round), `FinalStrikes`, `FinalRules` (bets, steps), `SpecialBid` (amounts of a Cat, an Auction, a Daily Double), `AnswerRules` (what follows + and −), beside `GameResults/QuestionChooser` and `Entities/ChoiceQuestion`. `GameViewModel` asks them, carries the answer out and notifies the views: a new rule goes there with its tests, not into the view model (plan: `docs/plans/2026-12-25-game-rules.md`).
- Which view shows is chosen by `GamePhase`, an int backed by `GamePhaseEnum`. Views under `Views/GamePhases/` and `Views/Questions/` are switched with DataTriggers and converters in the XAML of both windows.
- When you add a phase, you must update `GamePhaseEnum` and `GamePhases` (`Shared/Rules`), the `GameViewModel` phase logic (`IsIntroOnScreen`, `ActualRoundGamePhase`, and so on), and the triggers in both `CockpitWindow.xaml` and `PlayScreenWindow.xaml`. Enum values must stay unique: the views compare the int value.
- The cockpit shows only what the moment needs (`Views/Cockpit/`; design in `docs/plans/2026-11-09-cockpit-phases.md`):
  - Phase row: the radios (follow `CheckedPhase`) plus **Back / Next** through `GamePhases.Order` (`NextPhase`, `BackPhase`); none during a round question; Next skips the final without final topics, on the strike screen opens the final question once one topic is left; from the final it goes to Results.
  - Body, three columns: players and the `RoundBoard` (type / special icons, legend; played cells grey and clickable) | `QueueLamps`, the open question, Standard control and only the block of its type (`IsRoundBoardPhase`, `Show*Block`) | `GameLogPanel` (`GameLog`, in memory). Intros, Topics preview and Results show players and log only (`IsDisplayOnlyPhase`).
  - **Score correction** overlay (`ScoreCorrectionPanel`): any player, amount or a board price, + / −; recorded as a Score event without a question; not over the question panel.
  - The Final round phase is the strike screen (`GameViewModel.Final.cs`, `FinalStrikePanel`, `GamePhases/FinalRound` on the play screen; design in `docs/plans/2026-11-12-final-strike-and-players.md`): players name a topic, the host clicks it and it disappears from the play screen (its place stays empty, the cockpit shows it struck out); the hint names whose turn it is (lowest score first, in turn); Undo; one topic left is the final, Open (or Next) opens it and marks its cell played. Strikes live in memory and the log only; a played final cell (Continue) is the final at once, no strikes.
  - The final (`IsFinalQuestionOpen`: the Question phase with the final question) goes in steps (`GameViewModel.FinalSteps.cs`, `FinalStage`; buttons in `FinalBetsPanel`): Bets (the play screen shows only the topic, the host writes the bets down) → Question → Time (`FinalTimerSeconds`, 90 s default, setup step "6. Times"; clicked again it starts over) → Answer (the right answer on the play screen). Bets 1..score, the question can be shown only when every player above 0 has one, ✓ / ✗ once per player and not before the question was shown, recorded with the final question; rows locked from the results file; the bets go to the log when the question is shown. The players' plates with the scores are on the play screen from the strikes to the answer. Going to Results by Next or by the radio records the close, once.
  - PreGame is the setup screen (`SetupPanel`: questions, play screen, buttons, player names, button test, times, look, Start game); typed names (`Player.DraftName`) reach the play screen, the session's teams and the results file only on Update names; Start game needs loaded questions and the open play screen (closed during the game, media are skipped with a log line); during the game the same panel is the Setup overlay, without Start.
  - Opening a regular question shows its topic and price on the play screen for `QuestionIntroSeconds` (3 s default, 0–10, 0 = none; setup step "6. Times"; `IsQuestionIntroShown`, `Views/Questions/QuestionIntro`), then the question; meanwhile the cockpit counts down to the reading (`ReadingCue`, in the question panel and over the question text); a Cat or an Auction keeps its own intro video instead, a Daily Double its name (`SpecialQuestionIntro`, no video; the host says the topic).
  - A Cat, an Auction or a Daily Double (`GameViewModel.Special.cs`, `SpecialPanel` in the question panel and the middle column): the host sees the scores, clicks who plays and sets the amount (Cat: the lowest or highest price of the round, starting from the setup's Cat price; Auction: typed, the price or All in; Daily Double, played by who opened it: typed, from the lowest price of the round up to the score or the highest price; an unusual bid is only pointed out). The buttons choose nobody (`IsSpecialQuestionOpen`), Ready only starts the time, after − nobody else answers. The amount is `ScoreBoardText`; the score is recorded with the question.
  - The answer has a kind of its own, whatever the question is (as in sibot; `GameViewModel.Answer.cs`, `Views/Questions/AnswerScreen`): its text always, with a picture, a sound or a video if the question's `Answer` folder has a file; the kind is the file's (`MediaType` by extension), there is no column for it. `IMultimediaService.ChooseMultimedia` picks the file (preferred kind, then by name) and names those of an unknown kind; they are listed when a game is loaded. A damaged or unknown file never stops the game: the log says so and the text is shown alone. Show answer (A) is one command for every type and in the final; Back to question.
  - A question with options (type `Choice` = 6, `GameViewModel.Choice.cs`, `ChoicePanel`, `Views/Questions/OptionsQuestion`): 3 or 4 options, written as the last lines of the question text (`A) …`; the answer is the right option's text or mark; parsed by `Shared/Entities/ChoiceQuestion`), so the bank, CSV, text patches and away packages need nothing of their own. Text (under a picture, if it has one) at the left, the options in a column at the right. The host clicks the option the player named (keys 1–4): a wrong one is struck out in the cockpit, disappears from the play screen (its place stays empty) and the next player answers; the right one lights up (`PlayRight`) and the question stays open until the host closes it; when only the right one is left it is shown and nobody gets it. The Check step and `SetOverrideAsync` refuse options that cannot be played.
  - Who chooses the next question (`ChooserCue`, over the place of the open question; a hint only): who answered last in the round, right or wrong, also when nobody answered since; a special question counts for who played it; before the first answer the lowest score, equal ones are all named. Rules in `Shared/GameResults/QuestionChooser`, read from the results events, so Continue knows it too.
  - Question timer: the first Ready (RCA) of a round question starts it (once per question; a later Ready keeps it, none after time is up); bars on the play screen edges shrink for `QuestionTimerSeconds` (20 s default, setup step "6. Times"; `Views/Questions/QuestionTimerBars`); no pause; the final has its own time; the question panel shows the seconds left.
  - An open question shows the question panel (Space = ready, Q = +, E = −, A = show the answer, C = close, N = note, Esc = hide; keys in `CockpitWindow.xaml.cs`).
  - Host notes (`NotePanel`, the 📝 Note button or N): stored in the session's GameSessionNotes with the open question's cell, shown in the game log and in the Question setup.
  - The button test (`ButtonTestPanel`, and `GamePhases/ButtonTestScreen` on the play screen) is the `IsButtonTestRunning` flag, not a phase: before the game or on a round board, never during a question; it never scores, records or selects anyone.
- Play screen themes (design in `docs/plans/2026-12-23-playscreen-themes.md`): Classic (default), TV studio, Jeopardy, 2024 and My theme (a copy of one of them the host edits); chosen in setup step "7. Look" (`LookPanel`, `ThemeViewModel`), applied at once.
  - A theme is data without WPF (`Shared/Themes/PlayScreenTheme`), so its contrast is tested. `PlayScreenThemeService` keeps the choice and My theme in `Theme:Path`, a file of this PC; not in the session or the away package.
  - `Views/PlayScreen/ThemeResources` turns the theme into `Play*` resources of the play screen window and of the preview. Views of the play screen take every colour and font by those keys with `DynamicResource`, never a fixed colour or `StaticResource` (the application has Classic as a fallback, only for views not in a window yet); text straight on the background is `PlayText`, not `PlayTopic` or `PlayQuestion`.
  - The board (`NormalRound`) is a fixed 1920x1080 stage: cells of 640x145 and 240x145 with topics in rows, 306x195 and 306x135 with topics in columns (`TopicsInColumns`, Jeopardy; the cockpit board stays in rows); gap and border are inside the cell, a long topic shrinks (`FittedTextBlock`). A question (`QuestionPanel`) takes the board's place.
  - A theme with a `PictureBackground` (Jeopardy, a light blue gradient) has it over the whole screen behind a picture question (`IsPictureOnScreen`).
  - A theme with `StudioFrame` (Jeopardy) has a studio around the round board (`Views/PlayScreen/StudioFrame`): the whole board is scaled by `PlayBoardTransform`, so its cells keep one size, and the players by `PlayPlayersTransform` on every screen. 2024 has one green gradient over the whole window and no board panel.
  - A theme with `DrawnIntros` (TV studio) has the intros of the game, the rounds, the final, a Cat, an Auction and a Daily Double drawn and moving (`Views/PlayScreen/StudioIntro`, WPF 3D, one scene per `StudioIntroKind`, alive only while visible); their videos play unseen for the sound, the game's and the final's from after their sponsor.
  - A theme with an `Accent` (2024) shows pictograms (`Views/PlayScreen/Pictograms.xaml`) for the cat, the auction, music and the final; the cat and auction videos then play only for their sound. A musical question shows a turning treble clef (`TrebleClef`), with pictograms a turning record; both turn as long as the question is on the screen.
  - Fonts are embedded (`Resources/Fonts`, SIL OFL, one weight per file; the license texts ship with the program); Segoe UI is the one of Windows.
- Question setup (`QuestionsSetupWindow`, `Views/QuestionsSetup/`; design in `docs/plans/2026-11-10-question-setup.md`): steps 1 Game (sessions: New, Open, Continue after a crash), 2 People (host, the player count 2..4, one team per player with its people), 3 Board and 4 Final (tree Round > Topic > Question; replace from the bank, move topics, Cat / Auction / Daily Double, text patch; the final is not chosen here, the game strikes it), 5 Check (errors keep the board out of the game). Rules live in `ISessionSetupService` (tests on both providers):
  - A topic with any question by a person in a team is excluded (the host does not count); Cat ≤ 1 per topic and ≤ 2 per round, from a round topic off the board; Auction and Daily Double (`CellSpecial`) the same limits, their own topic; a final of teams + 1 topics.
  - Players = the session's `GameSessionTeams` rows (2..4, `SetTeamCountAsync`, before the start): team i plays button i (Red, Green, Blue, Yellow); fewer drops the last teams with their people and the final topics above teams + 1. Load into game sets `GameViewModel.SetPlayerCount`; every player view is an ItemsControl over `Players`. `GameSessionCells.IsChosen` is no longer used.
  - The board is stored per cell; Load into game builds the rounds from it (price = level × 100 × round). After the start (`StartedAt`, set when the game leaves PreGame) only unplayed cells can be replaced or patched, each with an automatic note; a cell is played when opened (`PlayedAt`).
- Away games (design in `docs/plans/2026-11-11-offline-package.md`): a PC with only the Game, no database and no network.
  - Home, Question setup: Export package (Check step) writes one `.sgpack` (zip: `manifest.json` with SHA-256 of every file and the board hash, `game.json`, `media/<id>/<Question|Answer>/<file>`; `Shared/Offline`) and freezes the session (`GameSessions.AwayPackageId`): every `ISessionSetupService` write on it throws `SetupLockedException`, no Load / Continue at home. Cancel away unfreezes it until anything was imported; a package made before the cancel can no longer be imported.
  - Away PC: `Offline:Enabled = true` (`Offline:Folder`, default `C:\SvoyaIgra\Offline`). `App.xaml.cs` then registers `AddOfflineGame` instead of `AddSvoyaIgraDb` (no connection string, no bank services; `QuestionsSetupViewModel` takes them as optional) and forces the Local media store. `OfflineSessionSetupService` implements `ISessionSetupService` over the unpacked package and `journal.json` (start, finish, played cells, notes, text patches, team names); preparing is refused. Open package unpacks into `Offline:Folder/<SessionId>` and the media into `MultimediaStore:RootPath`; Export results (setup step 1 or the cockpit's Results phase) writes one `.sgresult` (journal, results file, log).
  - Home: Import results (step 1) → `IAwayService.ImportAsync`: refused for another database, another or a cancelled package, or a changed board hash (`BoardHash`: cell, question, special, Cat price, chosen final; not patches or played times); else away wins in one transaction; notes carry `ExternalId`, so importing again adds nothing. The results file and log go to `GameResults:Path` (`ResultsPackageFile.PlaceResults`: the file with more events keeps the name, the other gets `.home` / `.away`).
- Score history is always recorded (`Services/GameResultsRecorder`): every score change and closed question goes at once to a JSON file per game in `GameResults:Path`, named by the GameSession Id; the cockpit log goes beside it as `<same name>.log.txt` (lines before a game has a results file wait in memory); reloading the same session continues it and restores names and scores; format 2 stores each question's board cell, so Continue greys the played cells again (format 1 files are still read). The model and the statistics live in `Shared/GameResults` (no WPF) so a later DB import can reuse them. The Results phase has a History button (chart + statistics, `Views/GamePhases/ScoreHistory`).
- Question media are files, not DB blobs. `Question.MultimediaId` (a GUID) maps to `<MultimediaId>/<Question|Answer>/<file>`, read through `SvoyaIgra.MultimediaProvider` (`IMultimediaStore`, registered by `AddMultimediaStore(config)`). `MultimediaStore:Provider` picks the store:
  - `Local` (default): the folder `MultimediaStore:RootPath`.
  - `S3` (`S3MultimediaStore`): an S3 bucket (MinIO or any S3 server), keys with the Id in lower case; `RootPath` is then a local cache, because WPF plays files from disk. A cached file carries the object's `LastModified` as its write time, which is how staleness is detected. QuestionsSetup prefetches every loaded question's media (`PrefetchAsync`) and shows what is missing; after that the game lists from memory and reads from the cache, also when the server is down. Address and keys only in `.env` (`MultimediaStore__S3__*`).
  - New Ids are lower-case GUIDs; old ones in the database are upper case, so compare Ids case-insensitively.

### Buzzer buttons: firmware ↔ PC protocol
- Four wireless buttons (ESP8266 clients) talk to an ESP8266 server over ESP-NOW. The server runs a Wi-Fi AP and a WebSocket server on port 81. The Game connects as a client via `SvoyaIgra.WebSocketProvider` (WebSocketSharp); the default address is `ws://localhost:81`.
- `ButtonsViewModel` (`GameViewModel.Buttons`) holds the connection, its log and the last queue message; a message that does not start with a number is not a queue and only logged. What a press means is decided in `GameViewModel.OnQueueChanged`.
- PC → server: plain-text commands `SGStart`, `SGNext`, `SGReset` (`Shared/Constants/WsMessages.cs` on the PC side, `SG_*` constants in the server sketch).
- Server → PC: queue status `"<selector>;<b1>;<b2>;<b3>;<b4>"`.
  - `selector` is the 1-based index of the currently selected slot.
  - `b1`–`b4` are button IDs in press order: 0 = nobody, 1 = Red, 2 = Green, 4 = Blue, 8 = Yellow.
  - The firmware builds it in `makeWSMessage()`, `ButtonEnum` has the same values on the PC side, and `Game/Helpers/ButtonMessageDecoder` parses it; a game with fewer players ignores the buttons above its count (the protocol is the same).
- If you change the message format or the IDs, change the firmware, `ButtonEnum`, `ButtonMessageDecoder`, and `Btn.WSTestServer/QueueOperator` together.
- Firmware:
  - `Btn21_server` is the hub. It pairs buttons and stores their MAC addresses in EEPROM.
  - `Button2_client` is the newer button firmware, with pairing support. `Btn21_client` is the older one.
  - `*_hwtest`, `*_listener` and `Btn21_readMac` are bench tools.
- `Buttons/libraries/` holds vendored third-party Arduino libraries. Don't edit them.

### Other projects
- `SvoyaIgra.ImportCSV`: CsvHelper-based question import into the Dal. Only `TestClient` references it.
- `SvoyaIgra.TestClient`: console app for exercising the Dal services and import against a real DB.
- `SvoyaIgra.Btn.WSTestClient` / `Btn.ButtonClient`: WPF clients for testing the button WebSocket server.

### Related project outside this repo: sibot
- Part of the Svoya Igra project: a Python Telegram bot where authors submit questions. It lives in its own **private** repo, with its own PostgreSQL database and MinIO bucket.
- It has no direct link to this repo: no shared code, and a different database from the SQL Server one these apps use.
- Changes to sibot belong in its own repo, not here.
- Local paths, hosting and infrastructure details are in the gitignored `CLAUDE.local.md`. Don't copy them into tracked files.

## Configuration
- Each app has its own `appsettings.json`, copied to the output folder, with `ConnectionStrings:SvoyaIgraDbContext`. The Game, QuestionTool and MultimediaViewer also have `MultimediaStore:RootPath` (and optionally `Provider` and `S3`); the Game also `GameResults:Path`, `Theme:Path` and `Offline:Enabled` / `Offline:Folder` (an away PC needs no connection string). The Game's intro videos and sounds are copied next to the exe (`Resources/`). The committed default is LocalDB (`(localDb)\MSSQLLocalDB`, database `SvoyaIgra`).
- Secrets live in a gitignored `.env` at the repo root (template: `.env.example`).
  - All six config sites (the 4 apps plus both migration factories) call `DotNetEnv.Env.NoClobber().TraversePath().Load()`, then `.AddEnvironmentVariables()` after `appsettings.json`.
  - So `ConnectionStrings__SvoyaIgraDbContext` and `Database__Provider` from `.env` override `appsettings.json`. With no `.env`, the apps fall back to LocalDB.
  - A real environment variable wins over `.env` (`NoClobber`): set `ConnectionStrings__SvoyaIgraDbContext` in the shell to point an app or a `dotnet ef` command at another database without editing `.env`.
  - On a deployed machine, put `.env` next to the exe.
  - Any new config entry point must follow the same pattern.
- The repo is public on GitHub. `.claude/hooks/secret-guard.sh` blocks commits that would publish secrets or private infrastructure details:
  - local-only files: `.env`, `*.env`, `.env.*` (except `.env.example`), firmware `secrets.h`, `CLAUDE.local.md`, `docs/local/`;
  - added lines with passwords, credentialed URIs, S3/MinIO/AWS keys, Telegram bot tokens, private keys, or private (RFC 1918) IP addresses.
- It runs as a Claude Code PreToolUse hook and as a git pre-commit hook via `.githooks/`. Enable the git hook once per clone with `git config core.hooksPath .githooks`.
- Infrastructure details (hosts, roles, buckets) never go into tracked files; keep them in `CLAUDE.local.md` or `docs/local/`, both gitignored.
