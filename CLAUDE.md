# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

"Svoya Igra" (Своя игра, a Jeopardy-style quiz show): WPF host apps in `SvoyaIgra/` plus ESP8266 buzzer-button firmware in `Buttons/`. Game rules live in the GitHub Wiki, not in the repo.

## Commands

All .NET projects target `net10.0` / `net10.0-windows` (WPF, Windows only); `global.json` requires SDK 10.0.100 or a later feature band. There are no test projects and no CI.

Package versions are central: `SvoyaIgra/Directory.Packages.props` holds every version, and `.csproj` files use `<PackageReference Include="..." />` without `Version`. `dotnet-ef` is a local tool (`dotnet-tools.json`): run `dotnet tool restore` once per clone.

```bash
dotnet build SvoyaIgra/SvoyaIgra.sln
dotnet run --project SvoyaIgra/SvoyaIgra.Game            # main game (host cockpit + play screen)
dotnet run --project SvoyaIgra/SvoyaIgra.QuestionTool    # question bank editor / CSV import
dotnet run --project SvoyaIgra/SvoyaIgra.MultimediaViewer
dotnet run --project SvoyaIgra/SvoyaIgra.Btn.WSTestServer  # fake button server on ws://localhost:81
```

EF Core migrations live in `SvoyaIgra.DbMigrations`, which has **two** contexts, so `--context` is always required. The design-time factories read `appsettings.json` from the current directory, so run from that project folder:

```bash
cd SvoyaIgra/SvoyaIgra.DbMigrations
dotnet ef migrations add <Name> --context QBankDbMigrationContext --output-dir Migrations/QBank
dotnet ef migrations add <Name> --context GameDbMigrationContext  --output-dir Migrations/Game
dotnet ef database update --context QBankDbMigrationContext
dotnet ef migrations has-pending-model-changes --context QBankDbMigrationContext  # model vs snapshot, no DB needed
```

Firmware is built and flashed with the Arduino IDE (ESP8266 core). Each `Buttons/<Sketch>/` folder is one sketch; the extra `.ino` files in a folder are tabs of the same sketch.

## Architecture

### Database: one SQL Server DB, two schemas
- `SvoyaIgra.Dal` holds entities (`Bo/`), DTOs, and services. The services are generic over the context type, e.g. `QuestionService<TContext>`, so the Dal has no `DbContext` of its own.
- The model is defined only in `ModelBuilderExtensions`: `AddQBankModel()` creates the `QBank` schema (Author, Topic, Question) and `AddGameModel()` creates the `Game` schema (GameSessions).
- Every app (Game, QuestionTool, MultimediaViewer, TestClient) declares its own internal `Data/SvoyaIgraDbContext` that calls these extensions. It registers the Dal services against that context in its `DiConfiguration.cs`.
- Migrations use separate contexts per schema (`QBankDbMigrationContext`, `GameDbMigrationContext`), each with its own `__EFMigrationsHistory` table in its schema. Seed data is in `DbMigrations/Data/InitialData.cs`.
- When you change the model, edit `ModelBuilderExtensions` and add a migration for the matching context.

### App wiring (all WPF apps follow the same pattern)
- `App.xaml.cs` builds `IConfiguration` from `appsettings.json` (connection string `SvoyaIgraDbContext`) and starts a Generic Host. It exposes `App.ServiceProvider` as a static.
- ViewModels and windows are DI singletons and transients. XAML reaches them through `ViewModelLocator` and `WindowLocator`, which are static resources that call `App.ServiceProvider.GetRequiredService<T>()`. Add new VMs and windows both to the DI registrations in `App.xaml.cs` and to the matching locator.
- The QuestionTool, MultimediaViewer and ButtonClient apps use CommunityToolkit.Mvvm. The Game app uses its own `ViewModelBase` and `RelayCommand` in `ViewModels/Helpers`.

### Game app
- A single `GameViewModel` (~1600 lines) drives two windows. `CockpitWindow` is the host's control panel. `PlayScreenWindow` is the audience screen, opened via `WindowLocator`.
- Which view shows is chosen by `GamePhase`, an int backed by `GamePhaseEnum`. Views under `Views/GamePhases/` and `Views/Questions/` are switched with DataTriggers and converters in the XAML of both windows.
- When you add a phase, you must update the enum, the `GameViewModel` phase logic (`IsIntro`, `ActualRoundGamePhase`, and so on), and the triggers in both `CockpitWindow.xaml` and `PlayScreenWindow.xaml`.
- Question media are files, not DB blobs. `Question.MultimediaId` (a GUID) maps to `<MultimediaStore:RootPath>/<MultimediaId>/<Question|Answer>/<file>`, read through `SvoyaIgra.MultimediaProvider` (`IMultimediaStore`).

### Buzzer buttons: firmware ↔ PC protocol
- Four wireless buttons (ESP8266 clients) talk to an ESP8266 server over ESP-NOW. The server runs a Wi-Fi AP and a WebSocket server on port 81. The Game connects as a client via `SvoyaIgra.WebSocketProvider` (WebSocketSharp); the default address is `ws://localhost:81`.
- PC → server: plain-text commands `SGStart`, `SGNext`, `SGReset` (`Shared/Constants/WsMessages.cs` on the PC side, `SG_*` constants in the server sketch).
- Server → PC: queue status `"<selector>;<b1>;<b2>;<b3>;<b4>"`.
  - `selector` is the 1-based index of the currently selected slot.
  - `b1`–`b4` are button IDs in press order: 0 = nobody, 1 = Red, 2 = Green, 4 = Blue, 8 = Yellow.
  - The firmware builds it in `makeWSMessage()`, `ButtonEnum` has the same values on the PC side, and `Game/Helpers/ButtonMessageDecoder` parses it.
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
- Each app has its own `appsettings.json`, copied to the output folder, with `ConnectionStrings:SvoyaIgraDbContext`. The Game also has `MultimediaStore:RootPath`. The committed default is LocalDB (`(localDb)\MSSQLLocalDB`, database `SvoyaIgra`).
- Secrets live in a gitignored `.env` at the repo root (template: `.env.example`).
  - All six config sites (the 4 apps plus both migration factories) call `DotNetEnv.Env.TraversePath().Load()`, then `.AddEnvironmentVariables()` after `appsettings.json`.
  - So `ConnectionStrings__SvoyaIgraDbContext` from `.env` overrides the LocalDB default. With no `.env`, the apps fall back to LocalDB.
  - On a deployed machine, put `.env` next to the exe.
  - Any new config entry point must follow the same pattern.
- The repo is public on GitHub. `.claude/hooks/secret-guard.sh` blocks commits that would publish secrets or private infrastructure details:
  - local-only files: `.env`, `*.env`, `.env.*` (except `.env.example`), firmware `secrets.h`, `CLAUDE.local.md`, `docs/local/`;
  - added lines with passwords, credentialed URIs, S3/MinIO/AWS keys, Telegram bot tokens, private keys, or private (RFC 1918) IP addresses.
- It runs as a Claude Code PreToolUse hook and as a git pre-commit hook via `.githooks/`. Enable the git hook once per clone with `git config core.hooksPath .githooks`.
- Infrastructure details (hosts, roles, buckets) never go into tracked files; keep them in `CLAUDE.local.md` or `docs/local/`, both gitignored.
