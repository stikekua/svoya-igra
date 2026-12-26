// Offline modes of the smoke: the Game as it runs on an away PC, with no database at all.
//
//   --offline-startup                 the Game starts in offline mode; any database access fails the run
//   --offline-game <p> --results-out <r>  plays the package <p> away and saves its results to <r>; the online run
//                                     starts this itself (AwayTrip) and imports <r> back into the database
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Offline;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Shared.Rules;
using SvoyaIgra.Game.Helpers;
using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Game;
using SvoyaIgra.Game.ViewModels;
using SvoyaIgra.Shared.Offline;

namespace SvoyaIgra.GameSmoke;

public static partial class Program
{
    private static readonly string OfflineRoot = Path.Combine(Path.GetTempPath(), $"svoyaigra-smoke-offline-{Guid.NewGuid():N}");
    private static readonly string AwayFolder = Path.Combine(Path.GetTempPath(), $"svoyaigra-smoke-away-{Guid.NewGuid():N}");

    /// <summary>
    /// Home side of an away game: a second prepared session goes out as a package and is frozen; Cancel away unfreezes
    /// it; a new export is a new package. Returns the session and the package of the last export (still away).
    /// </summary>
    private static async Task<(Guid SessionId, string Package)> AwayExport(QuestionsSetupViewModel setup)
    {
        Directory.CreateDirectory(AwayFolder);
        var package = Path.Combine(AwayFolder, "away" + GamePackageFile.Extension);
        string? askedName = null;
        setup.SaveFileAsk = (name, extension) => { askedName = name; return extension == GamePackageFile.Extension ? package : null; };

        await setup.NewSessionAsync($"Smoke away {DateTime.Now:HHmm}");
        var id = setup.SelectedSession.Id;
        // The away game has 3 players: Red, Green, Blue; the final gets one topic more (as far as the bank has them).
        setup.SetupStep = QuestionsSetupViewModel.PeopleStep;
        Check(setup.CanChangeTeamCount && setup.TeamCounts.SequenceEqual([2, 3, 4]), "away: the player count can be chosen, 2 to 4");
        await setup.SetTeamCountAsync(3);
        Check(setup.TeamCount == 3 && setup.Teams.Select(t => t.Name).SequenceEqual(["Red", "Green", "Blue"]),
            $"away: 3 players are the teams Red, Green, Blue ({setup.SetupMessage})");
        setup.SetupStep = QuestionsSetupViewModel.BoardStep;
        setup.Confirm = _ => true;
        setup.FillRandomCommand.Execute(false);
        await Step(3000);
        setup.SetupStep = QuestionsSetupViewModel.CheckStep;
        await setup.RefreshChecksAsync();
        Check(setup.ExportPackageCommand.CanExecute(null), $"away: Export package is on for a checked board ({setup.SetupMessage})");

        // Loaded into the game here, it would still be played at home after the export: refused until another game is loaded.
        await setup.LoadIntoGameAsync();
        await setup.ExportPackageAsync();
        Check(!File.Exists(package) && setup.SelectedSession.AwayPackageId == null && setup.SetupMessage.Contains("loaded"),
            $"away: a game loaded here is not exported (got '{setup.SetupMessage}')");
        setup.GetTestQuestionsCommand.Execute(null);
        await Step(800);
        setup.SelectedSession = setup.Sessions.Single(s => s.Id == id);

        await setup.ExportPackageAsync();
        Check(File.Exists(package) && askedName?.EndsWith(GamePackageFile.Extension) == true,
            $"away: the package is saved where the host chose ({setup.SetupMessage})");
        if (!File.Exists(package)) return (id, package);
        var (manifest, game) = GamePackageFile.Open(package);
        var board = await App.ServiceProvider.GetRequiredService<ISessionSetupService>().GetBoardAsync(id);
        Check(manifest.SessionId == id && game.Cells.Count == board.Count, $"away: the package has the board ({game.Cells.Count} of {board.Count} cells)");
        Check(manifest.Files.Count(f => f.Path.StartsWith("media/")) > 0 || game.Cells.All(c => c.MultimediaId == "00000000-0000-0000-0000-000000000000"),
            "away: the package carries the media");
        Check(setup.SelectedSession.AwayPackageId == manifest.PackageId && setup.Sessions.Single(s => s.Id == id).AwayPackageId == manifest.PackageId,
            "away: the session and the list show it away with this package");
        Check(!setup.LoadIntoGameCommand.CanExecute(null) && setup.CancelAwayCommand.CanExecute(null),
            "away: at home no Load into game; Cancel away is on");
        File.Delete(package); // the stick was pulled: export the same package again
        Check(setup.ExportPackageCommand.CanExecute(null), "away: the frozen game can be exported again");
        await setup.ExportPackageAsync();
        Check(File.Exists(package) && GamePackageFile.Open(package).Manifest.PackageId == manifest.PackageId,
            $"away: exporting again while away gives the same package ({setup.SetupMessage})");
        await setup.RenameTeamAsync(setup.Teams[0], "Renamed at home");
        Check(setup.SetupMessage.Contains("away"), $"away: a change at home is refused with the reason (got '{setup.SetupMessage}')");

        await setup.CancelAwayAsync();
        Check(setup.SelectedSession.AwayPackageId == null && setup.LoadIntoGameCommand.CanExecute(null), $"away: Cancel away unfreezes ({setup.SetupMessage})");
        await setup.ExportPackageAsync();
        var (again, _) = GamePackageFile.Open(package);
        Check(again.PackageId != manifest.PackageId && setup.SelectedSession.AwayPackageId == again.PackageId,
            "away: an export after Cancel away is a new package");
        return (id, package);
    }

    private static int RunOffline(Options options)
    {
        // No database: a provider that does not exist and a fake server make any Dal call fail, and real environment
        // variables keep .env from filling them in (DotNetEnv NoClobber). The S3 provider without keys would stop the
        // Game at start, so it also proves that offline mode plays media from the local folder only.
        Environment.SetEnvironmentVariable("Logging__LogLevel__Default", "Warning");
        Environment.SetEnvironmentVariable("Offline__Enabled", "true");
        Environment.SetEnvironmentVariable("Offline__Folder", Path.Combine(OfflineRoot, "Offline"));
        Environment.SetEnvironmentVariable("ConnectionStrings__SvoyaIgraDbContext", "Server=no-database-away");
        Environment.SetEnvironmentVariable("Database__Provider", "NoDatabaseAway");
        Environment.SetEnvironmentVariable("MultimediaStore__Provider", "S3");
        Environment.SetEnvironmentVariable("MultimediaStore__RootPath", Path.Combine(OfflineRoot, "Media"));
        Environment.SetEnvironmentVariable("GameResults__Path", Path.Combine(OfflineRoot, "Results"));
        Environment.SetEnvironmentVariable("Theme__Path", Path.Combine(OfflineRoot, "theme.json"));
        if (!UseGameBin()) return 3;
        StartWatchdog();

        App app;
        try
        {
            WpfTrace.Start();
            app = new App();
        }
        catch (Exception e)
        {
            Fail($"offline: the Game does not start: {e.GetType().Name}: {e.Message}");
            return Report();
        }
        app.InitializeComponent();
        app.DispatcherUnhandledException += (_, e) =>
        {
            if (IsExpected(e.Exception)) return; // the Game shows it to the host
            Fail($"unhandled {e.Exception.GetType().Name}: {e.Exception.Message}");
            e.Handled = true;
        };
        app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                WatchErrors();
                await Task.Delay(1500);
                if (options.Mode == "offline-game") await OfflineGame(options.Package!, options.ResultsOut!);
                else if (options.Mode == "themes") await Themes();
                else await OfflineStartup();
            }
            catch (Exception ex) { Fail($"offline smoke crashed: {ex}"); }
            app.Shutdown();
        });
        app.Run();
        try { Directory.Delete(OfflineRoot, recursive: true); } catch (IOException) { }
        return Report();
    }

    /// <summary>
    /// Home: the package goes away (a second process plays it with no database), the results come back and are imported;
    /// a second import adds nothing.
    /// </summary>
    private static async Task AwayTrip(QuestionsSetupViewModel setup, Guid sessionId, string package)
    {
        var resultsOut = Path.Combine(AwayFolder, "away" + ResultsPackageFile.Extension);
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "--offline-game", package, "--results-out", resultsOut }) start.ArgumentList.Add(a);
        using var child = Process.Start(start)!;
        child.OutputDataReceived += (_, e) => { if (e.Data != null) Console.WriteLine($"  away| {e.Data}"); };
        child.ErrorDataReceived += (_, e) => { if (e.Data != null) Console.WriteLine($"  away! {e.Data}"); };
        child.BeginOutputReadLine();
        child.BeginErrorReadLine();
        var until = DateTime.Now.AddMinutes(5);
        while (!child.HasExited && DateTime.Now < until) await Step(1000); // keeps this run's watchdog quiet
        if (!child.HasExited) child.Kill(entireProcessTree: true);
        Check(child.HasExited && child.ExitCode == 0, $"away: the game played from the package passes (exit {(child.HasExited ? child.ExitCode : -1)})");
        if (!File.Exists(resultsOut)) return;

        setup.OpenFileAsk = extension => extension == ResultsPackageFile.Extension ? resultsOut : null;
        await setup.ImportResultsAsync();
        Log($"import: {setup.SetupMessage}");
        var dal = App.ServiceProvider.GetRequiredService<ISessionSetupService>();
        var session = (await dal.GetSessionAsync(sessionId))!;
        var board = await dal.GetBoardAsync(sessionId);
        var notes = await dal.GetNotesAsync(sessionId);
        Check(session.Status == SessionStatus.Played, $"import: the session is played (got {session.Status})");
        Check(board.Count(c => c.PlayedAt != null) >= 1, "import: the played cells are marked");
        if (board.Any(c => c.Key.IsFinal))
            Check(board.Count(c => c.Key.IsFinal && c.PlayedAt != null) == 1, "import: the final opened away is marked played");
        Check(session.Teams.Count == 3, $"import: the session still has 3 teams (got {session.Teams.Count})");
        Check(notes.Any(n => n.Text == "Smoke away note" && n.Kind == NoteKind.Host) && notes.Any(n => n.Kind == NoteKind.Auto && n.Text.EndsWith("text patched")),
            $"import: the host note and the patch note are there ({string.Join(" | ", notes.Select(n => n.Text))})");
        Check(board.Any(c => c.TextOverride?.StartsWith("Smoke away patch") == true), "import: the text patch is on its cell");
        Check(session.Teams[0].Name == "Smoke Away Red", $"import: the team renamed away (got {session.Teams[0].Name})");
        var results = Directory.Exists(ResultsFolder) ? Directory.GetFiles(ResultsFolder, $"*_{sessionId}.json").SingleOrDefault() : null;
        Check(results != null && File.Exists(results[..^".json".Length] + ".log.txt"), "import: the results file and the log are in the results folder");

        await setup.ImportResultsAsync();
        Check(setup.SetupMessage.StartsWith("Imported: 0 played cells, 0 notes, 0 text patches, 0 team names"),
            $"import twice: nothing is added (got '{setup.SetupMessage}')");
        Check((await dal.GetNotesAsync(sessionId)).Count == notes.Count, "import twice: no note twice");
        try { Directory.Delete(AwayFolder, recursive: true); } catch (IOException) { }
    }

    /// <summary>
    /// The away PC: open the package, load it, play a question with a note, a score, a text patch and a team name,
    /// "crash" and continue, finish, export the results.
    /// </summary>
    private static async Task OfflineGame(string package, string resultsOut)
    {
        var services = App.ServiceProvider;
        var vm = services.GetRequiredService<GameViewModel>();
        var setup = services.GetRequiredService<QuestionsSetupViewModel>();
        setup.ViewModelLocator ??= new ViewModelLocator();
        var (manifest, game) = GamePackageFile.Open(package);

        setup.OpenFileAsk = extension => extension == GamePackageFile.Extension ? package : null;
        await setup.OpenPackageAsync();
        var id = manifest.SessionId;
        Check(setup.SelectedSession?.Id == id && setup.Sessions.Any(s => s.Id == id), $"offline: the opened package is listed ({setup.SetupMessage})");
        Check(setup.LoadIntoGameCommand.CanExecute(null), "offline: Load into game is on");
        vm.PlayerSelectionMode = PlayerSelectionModeEnum.Manual;
        vm.SelectPlayerCommand.Execute(3); // Yellow selected in the 4-player game before
        await setup.LoadIntoGameAsync();
        await Step(1500);
        Check(vm.SessionId == id, $"offline: the package is the game ({setup.SetupMessage})");
        Check(vm.AllRoundsQuestions.Count == 3 && vm.AllRoundsQuestions.All(r => r.Count == 6), "offline: 3 rounds of 6 topics");
        var cell = game.Cells.Single(c => c.Round == 1 && c.TopicOrder == 0 && c.Level == 1);
        var first = vm.AllRoundsQuestions[0][0].Questions[0];
        Check(first.Price == 100 && first.TopicName == (cell.Special == 1 ? cell.SourceTopicName ?? cell.TopicName : cell.TopicName) && first.QuestionId == cell.QuestionId,
            $"offline: the board is the package's (got {first.TopicName} {first.Price})");
        Check(vm.Players.Select(p => p.Name).Take(game.Teams.Count).SequenceEqual(game.Teams.OrderBy(t => t.Index).Select(t => t.Name)),
            "offline: the team names are the player names");
        Check(game.Teams.Count == 3 && vm.Players.Count == 3 && vm.QueueSlots.Count == 3,
            $"offline: a 3-player game has 3 players and 3 queue lamps (got {vm.Players.Count})");
        Check(vm.SelectedPlayerIndex == -1 && vm.SelectedPlayer.Name == "None", $"offline: fewer players drop the selection (got {vm.SelectedPlayerIndex})");

        // The spare Yellow button of a 3-player game queues nobody.
        vm.PlayerSelectionMode = PlayerSelectionModeEnum.Auto;
        vm.Buttons.Receive("1;8;0;0;0");
        await Step(300);
        Check(vm.AnswerQueue.Count == 0 && vm.Players.All(p => !p.isInQueue && !p.isSelected), "offline: a press of the spare Yellow button queues nobody");
        vm.Buttons.Receive("1;8;1;0;0");
        await Step(300);
        Check(vm.AnswerQueue.Select(e => e.Name).SequenceEqual([vm.Players[0].Name]) && vm.Players[0].isInQueue,
            $"offline: Red after the spare button is queued (got {string.Join(", ", vm.AnswerQueue.Select(e => e.Name))})");
        Check(vm.AnswerQueue.All(e => !e.IsCurrent) && vm.SelectedPlayerIndex == -1, "offline: the spare button selected by the server lights no lamp");
        vm.Buttons.Receive("2;8;1;0;0");
        await Step(300);
        Check(vm.AnswerQueue.Single().IsCurrent && vm.SelectedPlayerIndex == 0, "offline: Red selected by the server after the spare button is lit");
        vm.Buttons.Receive("2;1;8;2;0");
        await Step(300);
        Check(vm.AnswerQueue.All(e => !e.IsCurrent) && vm.SelectedPlayerIndex == -1, "offline: the spare button selected after Red lights no lamp, not Green's");
        vm.Buttons.Receive(ButtonMessageDecoder.EmptyMessage);
        vm.PlayerSelectionMode = PlayerSelectionModeEnum.Manual;
        var mediaRoot = Environment.GetEnvironmentVariable("MultimediaStore__RootPath")!;
        var withMedia = game.Cells.FirstOrDefault(c => c.MultimediaId != "00000000-0000-0000-0000-000000000000");
        if (withMedia != null)
            Check(Directory.Exists(Path.Combine(mediaRoot, withMedia.MultimediaId.ToLowerInvariant(), "Question")), "offline: the media are in the local folder");

        vm.OpenPresentScreenCommand.Execute(null); // the intro videos play there, as in the online run
        await Step(800);
        vm.Players[0].DraftName = "Smoke Away Red";
        vm.UpdateNamesCommand.Execute(null);
        vm.StartGameCommand.Execute(null);
        await Step(2000);
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FirstRound);
        await Step(1500);
        var q = vm.AllRoundsQuestions[0][1].Questions[0];
        vm.OpenQuestionCommand.Execute(q);
        await Step(2500);
        Check(vm.GamePhase == (int)GamePhaseEnum.Question, "offline: a question opens");
        vm.ShowNoteCommand.Execute(null);
        vm.NoteText = "Smoke away note";
        vm.SaveNoteCommand.Execute(null);
        vm.CloseQuestionCommand.Execute(null);
        await Step(1000);
        Correct(vm, 1, 200);
        await Step(500);

        var patchCell = setup.Tree[1].Topics[0].Cells[0];
        await setup.SelectNodeAsync(patchCell);
        setup.PatchText = Program.PatchFor("Smoke away patch", patchCell);
        await setup.SaveTextAsync();
        await Step(1000);
        Check(vm.AllRoundsQuestions[1][0].Questions[0].QuestionText.StartsWith("Smoke away patch"), $"offline: a text patch reaches the game ({setup.SetupMessage})");

        // The final of 3 players: strike to one topic and open it (its cell goes to the journal as played).
        int? finalOrder = null;
        if (vm.Final.HasTopics)
        {
            vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FinalRound);
            await Step(1500);
            Check(vm.IsFinalStrikePhase && vm.Final.Topics.Count == game.Cells.Count(c => c.Round == 4),
                $"offline: the strike screen has the package's final topics ({vm.Final.Topics.Count})");
            while (vm.Final.TopicsLeft > 1)
            {
                vm.Final.StrikeCommand.Execute(vm.Final.Topics.First(t => !t.IsStruck));
                await Step(200);
            }
            finalOrder = vm.Final.Topics.Single(t => !t.IsStruck).TopicOrder;
            vm.Final.OpenCommand.Execute(null);
            await Step(1500);
            Check(vm.IsFinalQuestionOpen && vm.Final.Bets.Count == 3, $"offline: the final opens with a bets row per player (got {vm.Final.Bets.Count})");
        }

        // "Crash": a fresh service reads the journal, then Continue loads the game again.
        var fresh = new OfflineSessionSetupService(services.GetRequiredService<OfflineGames>());
        var journalBoard = await fresh.GetBoardAsync(id);
        Check(journalBoard.Single(c => c.Key == new CellKey(q.Round, q.TopicOrder, q.Level)).PlayedAt != null, "offline: the played cell is in the journal");
        Check((await fresh.GetSessionAsync(id))!.Status == SessionStatus.Playing, "offline: the journal says playing");
        var scores = vm.Players.Select(p => p.Score).ToList();
        await setup.ContinueSessionAsync(id);
        await Step(1500);
        Check(!vm.AllRoundsQuestions[0][1].Questions[0].NotYetAsked && vm.Players.Select(p => p.Score).SequenceEqual(scores),
            $"offline: Continue brings back the played cell and the scores ({setup.SetupMessage})");
        if (finalOrder != null)
        {
            Check(journalBoard.Single(c => c.Key.IsFinal && c.Key.TopicOrder == finalOrder).PlayedAt != null, "offline: the opened final is played in the journal");
            Check(vm.Final.Question?.TopicOrder == finalOrder && !vm.Final.CanStrike && vm.Final.CanOpen,
                $"offline: Continue keeps the final that was opened (got topic {vm.Final.Question?.TopicOrder})");
        }

        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.Results);
        await Step(1500);
        setup.SaveFileAsk = (_, extension) => extension == ResultsPackageFile.Extension ? resultsOut : null;
        Check(setup.ExportResultsCommand.CanExecute(null), "offline: Export results is on");
        await setup.ExportResultsAsync();
        Check(File.Exists(resultsOut), $"offline: the results are saved ({setup.SetupMessage})");
        if (!File.Exists(resultsOut)) return;
        var results = ResultsPackageFile.Read(resultsOut);
        Check(results.Journal.StartedAt != null && results.Journal.FinishedAt != null && results.Journal.Notes.Count >= 2 && results.Journal.Patches.Count == 1,
            "offline: the results package has the journal");
        Check(results.Results?.Events.Count > 0 && results.Log?.Contains("Smoke away note") == true, "offline: the results package has the scores and the log");
        Check(results.Results?.Players.Count == 3, $"offline: the results file has the 3 players (got {results.Results?.Players.Count})");
    }

    private static Task OfflineStartup()
    {
        var services = App.ServiceProvider;
        Check(services.GetRequiredService<ISessionSetupService>() is OfflineSessionSetupService, "offline: the session service is the away journal");
        Check(services.GetService<IAwayService>() == null && services.GetService<IGameService>() == null, "offline: no database services");
        Check(services.GetRequiredService<QuestionsSetupViewModel>().IsOffline, "offline: the setup knows the game is away");
        Check(services.GetRequiredService<GameViewModel>() != null, "offline: the game view model starts");
        Check(Application.Current.Windows.Cast<Window>().Any(w => w.GetType().Name == "CockpitWindow"), "offline: the cockpit opens");
        return Task.CompletedTask;
    }
}
