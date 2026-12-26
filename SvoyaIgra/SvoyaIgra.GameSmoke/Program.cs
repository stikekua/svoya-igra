// Plays a whole game in-process, without mouse or keyboard: starts the real Game app, drives the
// cockpit commands, presses buzzers through an in-process copy of Btn.WSTestServer, and checks
// what the play screen shows after each step. Exit code: 0 = all checks passed, 1 = a check
// failed, 2 = stuck (usually a MessageBox), 3 = bad arguments.
//
//   dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- [--connection "<cs>"] [--provider SqlServer]
//                                                          [--lang ru|en] [--allow-azure] [--stuck-after 60]
//   dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- --offline-startup     (Offline.cs: no database)
//   dotnet run --project SvoyaIgra/SvoyaIgra.GameSmoke -- --themes              (Themes.cs: the play screen in every theme, no database)
//   ... -- --parallel              every part below at the same time, and --themes: the whole coverage in the time of the longest part
//   ... -- --part <name>           one part (Parts.cs): setup, board, rounds, specials, bids, final, away
//   ... -- --offline-game <package.sgpack> --results-out <results.sgresult>        (Offline.cs; the run starts it itself)
//
// Default connection: LocalDB database SvoyaIgra. Creates one game session per run in that database.
// Media come from the store the Game is configured with; for S3 set MultimediaStore__Provider=S3 and
// MultimediaStore__S3__* (and a cache folder in MultimediaStore__RootPath) in the environment.
using System.IO;
using System.Media;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Dal;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.Btn.WSTestServer;
using SvoyaIgra.Game;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Shared.Rules;
using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Game.Services;
using SvoyaIgra.Game.ViewModels;
using SvoyaIgra.Shared.Themes;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.GameResults;
using SvoyaIgra.WebSocketProvider.Client;
using SvoyaIgra.WebSocketProvider.Entities;
using SvoyaIgra.WebSocketProvider.Server;

namespace SvoyaIgra.GameSmoke;

public static partial class Program
{
    private const string DefaultConnection = @"Server=(localDb)\MSSQLLocalDB;Database=SvoyaIgra;Trusted_Connection=True;MultipleActiveResultSets=True";

    private static readonly List<string> Failures = new();
    private static readonly SortedSet<string> Warnings = new(); // data problems, not code failures
    private static DateTime _lastProgress = DateTime.Now;
    private static TimeSpan _stuckAfter = TimeSpan.FromSeconds(60);

    // Results files of this run go to a temporary folder; counted against what the run did.
    private static readonly string ResultsFolder = Path.Combine(Path.GetTempPath(), $"svoyaigra-smoke-results-{Guid.NewGuid():N}");
    private static int _scoreChanges, _questionsPlayed, _corrections;
    private static bool _textAnswerShot;

    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var options = ParseArgs(args);
        if (options == null) return 3;
        if (options.Mode == "parallel") return RunParallel(args);
        if (options.Mode != "") return RunOffline(options);
        Environment.SetEnvironmentVariable("Logging__LogLevel__Default", "Warning"); // no EF command log

        // Real environment variables win over .env (DotNetEnv NoClobber), so this pins the database.
        Environment.SetEnvironmentVariable("ConnectionStrings__SvoyaIgraDbContext", options.Connection);
        Environment.SetEnvironmentVariable("Database__Provider", options.Provider);
        Environment.SetEnvironmentVariable("GameResults__Path", ResultsFolder);
        Environment.SetEnvironmentVariable("Theme__Path", Path.Combine(ResultsFolder, "theme.json")); // never the theme of this PC
        if (!UseGameBin()) return 3;

        _part = options.Part;
        var server = StartButtonServer($"ws://localhost:{options.Port}");
        StartWatchdog();

        WpfTrace.Start();
        var app = new App();
        app.InitializeComponent();
        app.DispatcherUnhandledException += (_, e) =>
        {
            if (IsExpected(e.Exception)) return; // the Game shows it to the host
            Fail($"unhandled {e.Exception.GetType().Name}: {e.Exception.Message}");
            e.Handled = true;
        };
        app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
        {
            WatchErrors();
            try { await Run(options.Lang, $"ws://localhost:{options.Port}"); }
            catch (Exception ex) { Fail($"smoke run crashed: {ex}"); }
            app.Shutdown();
        });
        app.Run();
        server.Stop();
        if (Directory.Exists(ResultsFolder)) Directory.Delete(ResultsFolder, recursive: true);
        return Report();
    }

    /// <summary>
    /// The Game reads appsettings.json and its Resources folder relative to the working directory, which must be the
    /// Game's own output folder (bin/&lt;config&gt;/&lt;tfm&gt;).
    /// </summary>
    private static bool UseGameBin()
    {
        var gameBin = AppContext.BaseDirectory.Replace(
            $"{Path.DirectorySeparatorChar}SvoyaIgra.GameSmoke{Path.DirectorySeparatorChar}",
            $"{Path.DirectorySeparatorChar}SvoyaIgra.Game{Path.DirectorySeparatorChar}");
        if (!File.Exists(Path.Combine(gameBin, "appsettings.json")))
        {
            Console.Error.WriteLine($"Game output not found at {gameBin}; build SvoyaIgra.Game first.");
            return false;
        }
        Environment.CurrentDirectory = gameBin;
        return true;
    }

    /// <summary>The message of the error a check makes on purpose (<see cref="ErrorsAreShown"/>).</summary>
    private static string? _expectedError;
    private static bool IsExpected(Exception e) => _expectedError != null && e.Message == _expectedError;

    /// <summary>An error the Game caught and showed to the host is a failure of the run too.</summary>
    private static void WatchErrors() => App.ServiceProvider.GetRequiredService<HostMessages>().Reported += (line, e) => { if (!IsExpected(e)) Fail($"the game reported an error: {line}"); };

    private static int Report()
    {
        foreach (var message in WpfTrace.Messages()) Fail($"WPF: {message}");
        foreach (var w in Warnings) Console.WriteLine($"data warning: {w}");
        Console.WriteLine(Failures.Count == 0 ? "SMOKE PASSED" : $"SMOKE FAILED ({Failures.Count}):");
        lock (Failures) Failures.ForEach(f => Console.WriteLine($"  - {f}"));
        return Failures.Count == 0 ? 0 : 1;
    }

    /// <summary>The whole game, or one part of it (<see cref="Part"/>): a part prepares its own session and jumps to its phases.</summary>
    private static async Task Run(string lang, string buttons)
    {
        await Task.Delay(2000);
        var vm = App.ServiceProvider.GetRequiredService<GameViewModel>();
        var setup = App.ServiceProvider.GetRequiredService<QuestionsSetupViewModel>();
        var media = App.ServiceProvider.GetRequiredService<IMultimediaService>();

        // What QuestionsSetupWindow does when the host opens it.
        setup.ViewModelLocator ??= new ViewModelLocator();
        _ = setup.Languages;
        setup.CurrentLanguage = lang;

        if (_part == Part.Away)
        {
            await AwayGame(setup);
            return;
        }
        Check(!vm.StartGameCommand.CanExecute(null), "Start game needs questions");
        if (Covers(Part.Setup))
        {
        // Button test before any server connection: says so, no MessageBox.
        vm.StartButtonTestCommand.Execute(null);
        await Step(500);
        Check(vm.IsButtonTestRunning && !vm.Buttons.IsConnected, "button test runs without a buttons server");
        Check(Texts("ButtonTestPanel").Contains("Connect"), "the test without a server offers Connect");
        vm.EndButtonTestCommand.Execute(null);
        await Step(300);
        Check(!vm.IsButtonTestRunning, "button test ends without a buttons server");
        }

        vm.Buttons.Address = buttons;
        vm.Buttons.ConnectCommand.Execute(null);
        var dal = App.ServiceProvider.GetRequiredService<ISessionSetupService>();
        var playingAuthor = await PrepareSession(setup, dal, lang);
        var sessionId = setup.GameId;
        Check(setup.LoadIntoGameCommand.CanExecute(null), "a filled board without errors can be loaded into the game");
        await setup.LoadIntoGameAsync();
        await WaitFor(() => vm.AllRoundsQuestions.Sum(r => r.Count) > 0, "round questions loaded");
        if (Covers(Part.Setup)) await CheckLoadedBoard(vm, dal, sessionId, playingAuthor);
        await setup.SelectNodeAsync(setup.Tree[2].Topics[0].Cells[0]);
        await setup.SetSpecialAsync(SpecialKind.Auction);
        Check(vm.AllRoundsQuestions[2][0].Questions[0].SpecialityType == SpecialKind.Auction,
            $"a change after Load into game, before Start, reaches the game (got {vm.AllRoundsQuestions[2][0].Questions[0].SpecialityType}; {setup.SetupMessage})");
        await Task.Delay(1500);
        Log($"game {setup.GameId}: rounds [{string.Join(",", vm.AllRoundsQuestions.Select(r => r.Count))}], final questions {setup.FinalQuestions?.Count ?? 0}");
        await WaitFor(() => setup.MediaStatus.Length > 0 && !setup.MediaStatus.EndsWith("fetching..."), "media prefetched");
        Log(setup.MediaStatus.Split(Environment.NewLine)[0]);
        Check(!setup.MediaStatus.Contains("prefetch failed"), "media prefetch ran");
        Check(vm.AllRoundsQuestions.Count == 3 && vm.AllRoundsQuestions.All(r => r.Count == 6), "3 rounds of 6 topics");
        Check(vm.QuestionsArePrepared && !vm.StartGameCommand.CanExecute(null), "Start game needs the play screen, too");

        vm.OpenPresentScreenCommand.Execute(null);
        Check(vm.StartGameCommand.CanExecute(null), "Start game is enabled once questions are loaded and the play screen is open");
        await Step(800);
        using var buzzer = new WebSocketClientProvider(buttons);
        Check(buzzer.Connect(), "test buzzer connects to the button server");
        if (Covers(Part.Setup))
        {
        await ButtonTest(vm, buzzer, "PreGame");

        // Setup: a typed name reaches the play screen only on Update names; the Setup overlay is for a running game.
        var name0 = vm.Players[0].Name;
        Check(!vm.UpdateNamesCommand.CanExecute(null) && Texts("SetupPanel").Contains("Update names"), "Update names: the button is there, off while nothing is typed");
        vm.Players[0].DraftName = "";
        Check(vm.Players[0].DraftName == "", $"a cleared name stays empty while typing (got '{vm.Players[0].DraftName}')");
        vm.Players[0].DraftName = "Anna Q";
        await Step(300);
        Check(vm.Players[0].Name == name0 && !Texts("PreGame").Contains("Anna Q"), "a typed name is not on the play screen before Update names");
        Check(vm.UpdateNamesCommand.CanExecute(null), "Update names is on once a name is typed");
        vm.UpdateNamesCommand.Execute(null);
        await Step(300);
        Check(Texts("PreGame").Contains("Anna Q") && !vm.UpdateNamesCommand.CanExecute(null), $"Update names puts the name on the play screen (got {string.Join(", ", Texts("PreGame"))})");
        vm.Players[0].DraftName = "  ";
        vm.UpdateNamesCommand.Execute(null);
        Check(vm.Players[0].Name == "Anna Q" && vm.Players[0].DraftName == "Anna Q", $"an empty name is not taken (got '{vm.Players[0].Name}')");
        vm.Players[0].DraftName = new string('W', 80);
        vm.UpdateNamesCommand.Execute(null);
        await Step(300);
        var (pregameWidth, screenWidth) = Widths("PlayScreenWindow", "PreGame");
        Check(pregameWidth <= screenWidth, $"a long name stays on the play screen ({pregameWidth:0} of {screenWidth:0} px)");
        Check(vm.Players[0].Name.Length == 50, $"a name is no longer than the database takes (got {vm.Players[0].Name.Length})");
        var nameBoxes = Application.Current.Windows.Cast<Window>().Where(w => w.GetType().Name == "CockpitWindow").SelectMany(Descendants<TextBox>).Where(t => t.DataContext is Player).ToList();
        Check(nameBoxes.Count == vm.Players.Count && nameBoxes.All(t => t.MaxLength == 50), $"the name boxes take no more either (got {string.Join(", ", nameBoxes.Select(t => t.MaxLength))})");
        vm.Players[0].DraftName = name0;
        vm.UpdateNamesCommand.Execute(null);
        Check(!vm.ShowSetupCommand.CanExecute(null), "no Setup overlay before the game (Setup is the screen)");
        Check(vm.QuestionTimerSeconds == 20 && Texts("SetupPanel").Contains("6. Times"), $"question timer: 20 s by default, set in the setup (got {vm.QuestionTimerSeconds})");
        Check(vm.QuestionIntroSeconds == 3 && Texts("SetupPanel").Any(t => t.Contains("topic and price")), $"topic and price: 3 s by default, set in the setup (got {vm.QuestionIntroSeconds})");
        Check(Views().Contains("SetupPanel"), "the cockpit shows the setup screen in PreGame");
        SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-setup.png"));
        }

        var opened = new HashSet<QuestionType>();
        var phases = new (GamePhaseEnum Phase, string View, string? IntroVideo)[]
        {
            (GamePhaseEnum.PreGame, "PreGame", null),
            (GamePhaseEnum.GameIntro, "IntroPhase", "Intro.wmv"),
            (GamePhaseEnum.TopicsPreview, "TopicsPreview", null),
            (GamePhaseEnum.FirstRoundIntro, "IntroPhase", "FirstRound.wmv"),
            (GamePhaseEnum.FirstRound, "NormalRound", null),
            (GamePhaseEnum.SecondRoundIntro, "IntroPhase", "SecondRound.wmv"),
            (GamePhaseEnum.SecondRound, "NormalRound", null),
            (GamePhaseEnum.ThirdRoundIntro, "IntroPhase", "ThirdRound.wmv"),
            (GamePhaseEnum.ThirdRound, "NormalRound", null),
            (GamePhaseEnum.FinalRoundIntro, "IntroPhase", "FinalRound.wmv"),
            (GamePhaseEnum.FinalRound, "FinalRound", null),
            (GamePhaseEnum.Results, "Results", null),
        };

        var themes = App.ServiceProvider.GetRequiredService<PlayScreenThemeService>();
        var themeNumber = 0;
        var before = GamePhaseEnum.PreGame;
        foreach (var (phase, view, introVideo) in phases)
        {
            if (!InPart(phase)) continue;
            var jumps = phase != GamePhaseEnum.PreGame && phases[Array.FindIndex(phases, p => p.Phase == phase) - 1].Phase != before;
            before = phase;
            // The rounds in different themes: the look must not matter to the game.
            if (phase is GamePhaseEnum.FirstRoundIntro or GamePhaseEnum.SecondRoundIntro or GamePhaseEnum.ThirdRoundIntro or GamePhaseEnum.FinalRoundIntro
                || (jumps && phase is GamePhaseEnum.FirstRound or GamePhaseEnum.SecondRound or GamePhaseEnum.ThirdRound))
            {
                themes.Select(PlayScreenThemes.Ready[^(++themeNumber)].Name);
                Log($"theme: {themes.Current.Name}");
            }
            if (phase == GamePhaseEnum.FinalRound && !vm.Final.HasTopics)
            {
                Log("final round skipped: the database has no final questions for this language");
                continue;
            }
            if (phase == GamePhaseEnum.PreGame) continue;
            if (phase == GamePhaseEnum.GameIntro)
            {
                vm.StartGameCommand.Execute(null);
                Check(vm.GamePhase == (int)GamePhaseEnum.GameIntro && vm.IsGameStarted, "Start game goes to Game Intro");
            }
            else if (jumps) vm.ChangeGamePhaseCommand.Execute(phase); // the phases between are another part's
            else
            {
                Check(vm.NextPhase == phase && vm.NextPhaseLabel.Contains(PhaseNames[phase]),
                    $"Next leads to {phase} (got {vm.NextPhase}, '{vm.NextPhaseLabel}')");
                vm.NextPhaseCommand.Execute(null);
            }
            await Step(jumps || phase == GamePhaseEnum.GameIntro && !Covers(Part.Setup) ? 1000 : 3000);
            Log($"phase {phase}: {Views()}");
            Check(Views().Contains(view), $"{phase} shows {view}");
            Check(CheckedPhaseRadio() == PhaseNames[phase], $"{phase}: its phase radio is checked (got '{CheckedPhaseRadio()}')");
            CheckCockpitLayout(vm, phase);
            if (phase == GamePhaseEnum.GameIntro)
                Check(vm.BackPhase == null && !vm.BackPhaseCommand.CanExecute(null), "no Back from Game Intro");
            if (phase == GamePhaseEnum.FirstRoundIntro)
            {
                Check(vm.BackPhaseLabel.Contains(PhaseNames[GamePhaseEnum.TopicsPreview]), $"Back label names Topics preview (got '{vm.BackPhaseLabel}')");
                vm.BackPhaseCommand.Execute(null);
                await Step(800);
                Check(vm.GamePhase == (int)GamePhaseEnum.TopicsPreview, "Back returns to Topics preview");
                vm.NextPhaseCommand.Execute(null);
                await Step(1500);
                Check(vm.GamePhase == (int)GamePhaseEnum.FirstRoundIntro, "Next goes forward again");
            }
            if (phase == GamePhaseEnum.FinalRound)
            {
                await FinalStrike(vm, dal, sessionId);
                Check(!vm.QuestionTime.IsRunning, "no question timer in the final");
                Check(vm.IsFinalQuestionOpen && vm.NextPhase == GamePhaseEnum.Results && vm.BackPhase == GamePhaseEnum.FinalRound,
                    $"in the final Next goes to Results and Back to the strike screen (got {vm.NextPhase} / {vm.BackPhase})");
                CheckCockpitLayout(vm, GamePhaseEnum.Question);
                _questionsPlayed++; // Next from the final records its close
            }
            if (phase == GamePhaseEnum.Results && vm.Final.HasTopics)
            {
                // Back to the strike screen: the final stays chosen; Next opens it again, then Results; closed only once.
                Check(vm.BackPhase == GamePhaseEnum.FinalRound, $"Back from Results leads to the final (got {vm.BackPhase})");
                vm.BackPhaseCommand.Execute(null);
                await Step(1500);
                Check(vm.IsFinalStrikePhase && vm.Final.CanOpen && !vm.Final.CanStrike, "Back from Results shows the strike screen with the final chosen, no more strikes");
                vm.NextPhaseCommand.Execute(null);
                await Step(1500);
                Check(vm.IsFinalQuestionOpen, "Next opens the final again");
                vm.NextPhaseCommand.Execute(null);
                await Step(1500);
                Check(vm.GamePhase == (int)GamePhaseEnum.Results, "Next from the final goes to Results again");

                // The "Final round" radio from anywhere (also after a reload): the strike screen, then the same final question.
                var chosen = vm.Final.Question;
                vm.CurrentQuestion = vm.CurrentRoundQuestions[0].Questions[0];
                vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FinalRound);
                await Step(1500);
                Check(vm.IsFinalStrikePhase && Views().Contains("FinalRound"), "the Final round radio shows the strike screen");
                vm.NextPhaseCommand.Execute(null);
                await Step(1500);
                Check(vm.IsFinalQuestionOpen && vm.CurrentQuestion == chosen, "from it Next opens the same final question");
                vm.NextPhaseCommand.Execute(null);
                await Step(1500);
                // Without final topics the radio lands on Results, not on an empty final.
                var topics = vm.Final.Topics.Select(t => t.Question).ToList();
                vm.Final.SetTopics([]);
                vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FinalRound);
                await Step(1000);
                Check(vm.GamePhase == (int)GamePhaseEnum.Results && !Views().Contains("TextQuestion"), $"the Final round radio without final topics goes to Results (got {(GamePhaseEnum)vm.GamePhase})");
                vm.Final.SetTopics(topics);
                Check(vm.Final.Question == chosen && !vm.Final.CanStrike, "the played final stays the final");
            }
            if (phase == GamePhaseEnum.FinalRoundIntro)
            {
                // Without final topics (taken away for a moment if the database has them).
                var topics = vm.Final.Topics.Select(t => t.Question).ToList();
                vm.Final.SetTopics([]);
                Check(vm.NextPhase == GamePhaseEnum.Results, $"without final topics Next skips to Results (got {vm.NextPhase})");
                vm.NextPhaseCommand.Execute(null);
                await Step(1500);
                Check(vm.GamePhase == (int)GamePhaseEnum.Results && !Views().Contains("TextQuestion"), "no empty final on the play screen");
                // The strike order needs at least three topics: made up in memory if the database has fewer.
                if (topics.Count < 3)
                    topics = Enumerable.Range(0, 3).Select(i => new Question($"Smoke final {i + 1}", $"Final text {i + 1}", $"Final answer {i + 1}", 0) { Round = 4, TopicOrder = i, Level = 6 }).ToList();
                vm.Final.SetTopics(topics);
                vm.BackPhaseCommand.Execute(null); // with final topics back: the strike screen, Back once more
                await Step(800);
                Check(vm.IsFinalStrikePhase, $"Back from Results with final topics is the strike screen (got {(GamePhaseEnum)vm.GamePhase})");
                vm.BackPhaseCommand.Execute(null);
                await Step(800);
                Check(vm.GamePhase == (int)GamePhaseEnum.FinalRoundIntro, "Back returns to Final round Intro");
                Check(vm.NextPhase == GamePhaseEnum.FinalRound, $"with final topics Next goes to the final (got {vm.NextPhase})");
                Correct(vm, (int)PlayerIndexEnum.Green, 1000);
                Correct(vm, (int)PlayerIndexEnum.Yellow, 500);
                if (vm.Players[(int)PlayerIndexEnum.Red].Score > 0) Correct(vm, (int)PlayerIndexEnum.Red, -vm.Players[(int)PlayerIndexEnum.Red].Score);
            }
            if (introVideo != null) CheckMedia(Player(MediaRole.Intro), introVideo, $"{phase} intro video");
            if (phase == GamePhaseEnum.TopicsPreview)
            {
                var expected = vm.AllRoundsQuestions.SelectMany(r => r).Select(t => t.Name).ToList();
                var (names, y1) = TopicsRoll();
                Check(names.Order().SequenceEqual(expected.Order()), $"all {expected.Count} topics in the roll (got {names.Count})");
                if (expected.Count > 3) Check(!names.SequenceEqual(expected), "topics shuffled");
                await Step(1000);
                var y2 = TopicsRoll().Offset;
                Check(y2 < y1, $"topics roll up ({y1:0} -> {y2:0})");
            }

            if (phase == GamePhaseEnum.FinalRound)
            {
                vm.PlayFinalMusicCommand.Execute(null);
                await Step(1000);
                Check(File.Exists(App.ServiceProvider.GetRequiredService<PlayScreenMedia>().FinalMusicFile), "final music file found");
                vm.StopMediaInQuestionCommand.Execute("Play");
                await FinalBets(vm);
            }

            if (phase is not (GamePhaseEnum.FirstRound or GamePhaseEnum.SecondRound or GamePhaseEnum.ThirdRound)) continue;
            if (phase == GamePhaseEnum.FirstRound && Covers(Part.Board))
            {
                await ButtonTest(vm, buzzer, "round board");
                Check(vm.ShowSetupCommand.CanExecute(null), "Setup overlay available on a round board");
                Check(!Views().Contains("SetupPanel"), "no setup screen once the game runs");
                vm.ShowSetupCommand.Execute(null);
                await Step(500);
                Check(vm.IsSetupOverlayShown && Views().Contains("SetupPanel"), "Setup overlay opens");
                Check(Texts("SetupPanel").Contains("Open Questions setup"), "Questions setup stays reachable during the game");
                SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-setup-overlay.png"));
                vm.HideSetupCommand.Execute(null);
                Check(!vm.IsSetupOverlayShown, "Setup overlay closes");

                // PreGame clicked by mistake during the game: no setup screen, no Questions setup; one click back.
                vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.PreGame);
                await Step(800);
                Check(vm.IsGameStarted && !Views().Contains("SetupPanel"), "PreGame during the game does not bring the setup screen back");
                vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FirstRound);
                await Step(1500);
                Check(vm.GamePhase == (int)GamePhaseEnum.FirstRound, "back on the round board");
                await ScoreCorrectionOnBoard(vm);
            }

            var roundQuestions = vm.CurrentRoundQuestions.SelectMany(t => t.Questions).ToList();
            var toOpen = new List<Question>();
            // One question of each type not played yet, skipping ones whose media files are missing
            // (a data problem the game reports with a MessageBox; listed as a warning instead).
            var regular = _part == "" ? roundQuestions : roundQuestions.Where(q => !q.IsSpecial);
            if (_part == Part.Final) regular = regular.Where(q => q.QuestionType == QuestionType.Text); // one question for the log and the history
            if (_part is Part.Specials or Part.Bids) regular = [];
            foreach (var group in regular.GroupBy(q => q.QuestionType).Where(g => !opened.Contains(g.Key)))
            {
                foreach (var q in group.Where(q => !HasMedia(media, q)))
                    Warnings.Add($"{q.QuestionType} '{q.TopicName}' {q.Price}: no media files for {q.MediaLink}");
                if (group.FirstOrDefault(q => HasMedia(media, q)) is not { } playable) continue;
                opened.Add(group.Key);
                toOpen.Add(playable);
            }
            // The Cats and Auctions placed in the setup, where their media are there.
            foreach (var sq in roundQuestions.Where(q => (Covers(Part.Specials) || Covers(Part.Bids)) && q.IsSpecial && !toOpen.Contains(q)))
            {
                if (HasMedia(media, sq)) toOpen.Add(sq);
                else Warnings.Add($"{sq.SpecialityType} '{sq.TopicName}': no media files for {sq.MediaLink}");
            }
            foreach (var q in toOpen) await PlayQuestion(vm, buzzer, q);
            // Questions with options, made of questions of this board without files: the bank may have none yet.
            var texts = roundQuestions.Where(q => q is { QuestionType: QuestionType.Text or QuestionType.Choice, IsSpecial: false, NotYetAsked: true }).ToList();
            if (phase == GamePhaseEnum.FirstRound && Covers(Part.Specials))
            {
                Check(texts.Count >= 2, "two questions without files left for the questions with options");
                await PlayOptions(vm, buzzer, texts[0], lastOneLeft: false);
                await PlayOptions(vm, buzzer, texts[1], lastOneLeft: true);
            }
            if (phase == GamePhaseEnum.FirstRound && toOpen.Count > 0 && Covers(Part.Board))
            {
                var status = (await dal.GetSessionAsync(sessionId))!.Status;
                Check(status == SessionStatus.Playing, $"the session is Playing once the game started (got {status})");
                var cell = (await dal.GetBoardAsync(sessionId)).Single(c => c.Key == new CellKey(1, toOpen[0].TopicOrder, toOpen[0].Level));
                Check(cell.PlayedAt != null, "an opened question's cell is marked played in the database");
                await ReplaceDuringTheGame(vm, setup, dal, sessionId, toOpen[0]);
            }
            if (phase == GamePhaseEnum.FirstRound && toOpen.Count > 0 && Covers(Part.Board)) await RoundBoard(vm, toOpen[0]);
        }

        var allTypes = Enum.GetValues<QuestionType>();
        Log($"question types played: {string.Join(", ", opened)}; not in this game: {string.Join(", ", allTypes.Except(opened))}");
        if (!Covers(Part.Final)) return;

        // The game log: every kind of event, newest first.
        var log = vm.GameLog.ToList();
        var blueName = vm.Players[(int)PlayerIndexEnum.Blue].Name;
        var redName = vm.Players[(int)PlayerIndexEnum.Red].Name;
        Log($"game log: {log.Count} entries, newest: {(log.Count > 0 ? log[0].Text : "-")}");
        bool Has(Func<GameLogEntry, bool> what) => log.Any(what);
        Check(Has(e => e.Text == "Phase: 1st round"), "log: phase change");
        Check(Has(e => e.Text.EndsWith(" opened")) && Has(e => e.Text.EndsWith(" closed")), "log: question opened and closed");
        Check(Has(e => e.PlayerName == blueName && (e.Text.StartsWith('+') || e.Text.StartsWith('−'))), "log: Blue's score change with Blue's name");
        Check(Has(e => e.Text == "Ready (RCA)") && Has(e => e.Text == "Reset"), "log: Ready and Reset");
        Check(Has(e => e.Text == $"Queue: {blueName}, {redName}"), "log: the queue by names in press order");
        Check(Has(e => e.Text == "Buttons connected"), "log: buttons connected");
        if (_part == "") Check(Has(e => e.Text == "Button test started") && Has(e => e.Text == "Button test ended"), "log: button test");
        Check(log.Zip(log.Skip(1)).All(p => p.First.At >= p.Second.At), "log: newest first");

        // Still in Results: the results file of this game, then the History screen.
        var resultsFile = Directory.Exists(ResultsFolder) ? Directory.GetFiles(ResultsFolder, $"*_{setup.GameId}.json").SingleOrDefault() : null;
        Check(resultsFile != null, "results file written for the game");
        if (resultsFile != null)
        {
            var results = GameResultsStore.Load(resultsFile);
            var scores = results.Events.Count(e => e.Kind == ResultsEventKind.Score);
            var closed = results.Events.Count(e => e.Kind == ResultsEventKind.QuestionClosed);
            Log($"results file: {scores} score changes, {closed} closed questions");
            var logFile = Path.Combine(ResultsFolder, GameResultsStore.LogFileName(results));
            var logText = File.Exists(logFile) ? File.ReadAllText(logFile) : "";
            Check(logText.Contains("Phase: 1st round") && logText.Contains($"[{blueName}]"),
                $"the cockpit log goes to {Path.GetFileName(logFile)}, with player names ({logText.Length} chars)");
            var corrections = results.Events.Count(e => e.Kind == ResultsEventKind.Score && e.Question == null);
            Check(corrections == _corrections, $"score corrections are recorded without a question ({corrections} of {_corrections})");
            Check(scores == _scoreChanges && closed == _questionsPlayed,
                $"results file matches the run ({_scoreChanges} score changes, {_questionsPlayed} questions)");
            Check(results.Players.Count == 4 && results.Players.All(p => p.Color.StartsWith('#')), "results file lists the 4 players with colours");
        }
        vm.History.ToggleCommand.Execute(null);
        await Step(1500);
        Log($"history: {Views()}; {vm.History.Summary}");
        Check(Views().Contains("ScoreHistory") && Visible<System.Windows.Shapes.Polyline>("ScoreHistory") == 8, "History shows a score line (and its dark edge) per player");
        Check(Visible<System.Windows.Shapes.Rectangle>("ScoreHistory") == 4, "History table header has a colour per player");
        SaveScreenshot("PlayScreenWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-history.png"));
        vm.History.ToggleCommand.Execute(null);
        await Step(800);
        Check(!Views().Contains("ScoreHistory"), "History toggles back to the score bars");

        var finished = (await dal.GetSessionAsync(sessionId))!.Status;
        Check(finished == SessionStatus.Played, $"the session is Played once Results was reached (got {finished})");
        if (resultsFile != null)
        {
            var results = GameResultsStore.Load(resultsFile);
            Check(results.Format == 2 && results.Events.Where(e => e.Kind == ResultsEventKind.QuestionClosed)
                    .All(e => e.Question?.TopicOrder != null && e.Question.Level != null),
                "results file format 2: every closed question has its board cell");
        }
        await ContinueAfterCrash(vm, setup, dal, sessionId);
        setup.GetTestQuestionsCommand.Execute(null);
        await Step(800);
        Check(vm.SessionId == Guid.Empty, "test questions are not the session's game: no start, names or played cells go to it");
        if (_part == "") await AwayGame(setup);
    }

    private static async Task AwayGame(QuestionsSetupViewModel setup)
    {
        var (awayId, awayPackage) = await AwayExport(setup);
        if (File.Exists(awayPackage)) await AwayTrip(setup, awayId, awayPackage);
    }

    /// <summary>
    /// A new session the way the host prepares one: the author with the fewest topics of the language plays in Red,
    /// a host, a random board, then a Cat and an Auction in round 1 and an Auction in round 2.
    /// Returns the playing author.
    /// </summary>
    private static async Task<int> PrepareSession(QuestionsSetupViewModel setup, ISessionSetupService dal, string lang)
    {
        var factory = App.ServiceProvider.GetRequiredService<IDbContextFactory<SvoyaIgraDbContext>>();
        int author;
        await using (var db = await factory.CreateDbContextAsync())
        {
            author = (await db.Set<SvoyaIgra.Dal.Bo.Question>()
                    .Where(q => db.Set<SvoyaIgra.Dal.Bo.Topic>().Any(t => t.Id == q.TopicId && t.Lang == lang))
                    .Select(q => new { q.AuthorId, q.TopicId }).Distinct().ToListAsync())
                .GroupBy(x => x.AuthorId).OrderBy(g => g.Count()).First().Key;
        }
        // One part at a time: the first run in a database creates these two people, and must not create them twice.
        PersonDto player, host;
        using (var onePart = new Semaphore(1, 1, "SvoyaIgra.GameSmoke.People"))
        {
            onePart.WaitOne(TimeSpan.FromSeconds(30));
            try
            {
                var people = await dal.GetPeopleAsync();
                player = people.FirstOrDefault(p => p.AuthorId == author) ?? await dal.CreatePersonAsync("Smoke player", author);
                host = people.FirstOrDefault(p => p.Name == "Smoke host" && p.AuthorId == null) ?? await dal.CreatePersonAsync("Smoke host", null);
            }
            finally { onePart.Release(); }
        }

        await setup.NewSessionAsync("Smoke");
        Check(setup.GameId != Guid.Empty && setup.SelectedSession?.Status == SessionStatus.Prepared, "a new session is prepared");
        await setup.RefreshPeopleAsync();
        await setup.SetHostAsync(setup.People.Single(p => p.Id == host.Id));
        await setup.AddMemberAsync(setup.Teams[0], setup.People.Single(p => p.Id == player.Id));
        await setup.RenameTeamAsync(setup.Teams[0], "Smoke Red");
        Check(setup.Teams[0].Members.Any(m => m.Id == player.Id), "the player is in Red");
        await setup.AddMemberAsync(setup.Teams[1], setup.People.Single(p => p.Id == player.Id)); // already in Red
        Check(setup.SetupMessage.Contains("one team") && setup.Teams[1].Members.Count == 0, $"a refused team change says why, no crash (got '{setup.SetupMessage}')");
        Check(setup.ExcludedSummary.Contains("excluded"), $"the people step tells how many topics are excluded (got '{setup.ExcludedSummary}')");

        var id = setup.GameId;
        if (Covers(Part.Setup)) await AddPersonKeepsTheHost(setup, dal, id, host.Id);
        await dal.FillRandomAsync(id, onlyEmpty: false);
        var cat = await dal.RandomCatQuestionAsync(id);
        Check(cat != null, "a free topic for the Cat");
        await dal.SetSpecialAsync(id, new CellKey(1, 5, 1), SpecialKind.Cat, cat!.Id, 100);
        await dal.SetSpecialAsync(id, new CellKey(1, 4, 2), SpecialKind.Auction);
        await dal.SetSpecialAsync(id, new CellKey(2, 5, 1), SpecialKind.Auction);
        await dal.SetSpecialAsync(id, new CellKey(1, 3, 5), SpecialKind.DailyDouble);
        await dal.SetSpecialAsync(id, new CellKey(2, 3, 5), SpecialKind.DailyDouble);
        var errors = (await dal.CheckAsync(id)).Where(p => p.IsError).ToList();
        Check(errors.Count == 0, $"the prepared board has no errors ({string.Join("; ", errors.Select(e => e.Text))})");
        await setup.OpenSessionAsync(id);
        if (Covers(Part.Setup)) await BoardSteps(setup, dal, id);
        return author;
    }

    /// <summary>
    /// Add person with the People step on the screen: its boxes are bound to the list of people, so a list built anew
    /// would empty the Host box and store "no host". The added person is deleted again.
    /// </summary>
    private static async Task AddPersonKeepsTheHost(QuestionsSetupViewModel setup, ISessionSetupService dal, Guid id, int hostId)
    {
        setup.SetupStep = QuestionsSetupViewModel.PeopleStep;
        var window = new SvoyaIgra.Game.Views.Questions.QuestionsSetupWindow { Width = 1280, Height = 860 };
        window.Show();
        await Step(1000);
        var name = $"Smoke guest {Guid.NewGuid():N}";
        setup.NewPersonName = name;
        setup.CreatePersonCommand.Execute(null);
        await WaitFor(() => setup.People.Any(p => p.Name == name), "the added person is in the list");
        await Step(800);
        var stored = (await dal.GetSessionAsync(id))!.Host?.Id;
        Check(setup.Host?.Id == hostId && stored == hostId, $"Add person keeps the chosen host (box {setup.Host?.Id}, stored {stored}, expected {hostId})");
        Check(setup.People.Select(p => p.Id).SequenceEqual((await dal.GetPeopleAsync()).Select(p => p.Id)), "the list of people is the one of the database, in its order");
        window.Close();
        var factory = App.ServiceProvider.GetRequiredService<IDbContextFactory<SvoyaIgraDbContext>>();
        await using (var db = await factory.CreateDbContextAsync())
            await db.Set<SvoyaIgra.Dal.Bo.Person>().Where(p => p.Name == name).ExecuteDeleteAsync();
        await setup.RefreshPeopleAsync();
        await setup.SetHostAsync(setup.People.Single(p => p.Id == hostId));
    }

    /// <summary>
    /// The Board and Final steps the way the host uses them: the tree with counts, a replace from the bank, a second Cat
    /// (a third is refused), a topic moved to another round, a text patch, the final chosen; then the window fits.
    /// </summary>
    private static async Task BoardSteps(QuestionsSetupViewModel setup, ISessionSetupService dal, Guid id)
    {
        setup.SetupStep = QuestionsSetupViewModel.BoardStep;
        await setup.RefreshBoardAsync();
        var boardBefore = (await dal.GetBoardAsync(id)).Select(c => c.Question?.Id).ToList();
        string? asked = null;
        setup.Confirm = q => { asked = q; return false; };
        setup.FillRandomCommand.Execute(false);
        await Step(1500);
        Check(asked != null && (await dal.GetBoardAsync(id)).Select(c => c.Question?.Id).SequenceEqual(boardBefore),
            "Fill at random asks first; No keeps the board");
        setup.Confirm = _ => true;
        Check(setup.Tree.Count == 3 && setup.Tree.All(r => r.Topics.Count == 6 && r.Topics.All(t => t.Cells.Count == 5)), "the board tree has 3 rounds of 6 topics of 5 cells");
        Check(setup.Tree[0].Counts == "🐱 1/2 · 🔨 1/2 · ⚡ 1/2" && setup.Tree[1].Counts == "🐱 0/2 · 🔨 1/2 · ⚡ 1/2", $"round counts of Cats and Auctions (got '{setup.Tree[0].Counts}', '{setup.Tree[1].Counts}')");

        // A cell: its options are questions of the same topic and level; another one replaces it.
        var cell = setup.Tree[0].Topics[3].Cells[2];
        await setup.SelectNodeAsync(cell);
        Check(setup.QuestionOptions != null && setup.QuestionOptions.Options.All(o => o.Question.TopicId == cell.Cell.TopicId && (int)o.Question.Difficulty == 3),
            "a cell offers questions of its topic and level");
        if (setup.QuestionOptions!.Options.FirstOrDefault(o => o.Question.Id != cell.Cell.Question!.Id) is { } other)
        {
            await setup.ReplaceQuestionAsync(other);
            Check(setup.Tree[0].Topics[3].Cells[2].Cell.Question!.Id == other.Question.Id, "the tree shows the replaced question");
        }

        // A second Cat in round 1 is fine, a third is refused with the reason.
        await setup.SelectNodeAsync(setup.Tree[0].Topics[1].Cells[1]);
        await setup.SetSpecialAsync(SpecialKind.Cat);
        Check(setup.Tree[0].Counts.StartsWith("🐱 2/2"), $"a second Cat in round 1 (got '{setup.Tree[0].Counts}', '{setup.SetupMessage}')");
        await setup.SelectNodeAsync(setup.Tree[0].Topics[2].Cells[3]);
        await setup.SetSpecialAsync(SpecialKind.Cat);
        Check(setup.SetupMessage.Length > 0 && setup.Tree[0].Counts.StartsWith("🐱 2/2"), $"a third Cat is refused with a reason (got '{setup.SetupMessage}')");

        // A topic moves from round 1 to round 2 (swapped with the one there).
        var moved = setup.Tree[0].Topics[0].TopicId;
        await setup.MoveTopicAsync(setup.Tree[0].Topics[0], 2, 0);
        Check(setup.Tree[1].Topics[0].TopicId == moved, "the topic moved to round 2");

        // Its rounds, stored in the bank at once; put back at the end, for the database may be the real one.
        var bank = App.ServiceProvider.GetRequiredService<ITopicService>();
        await setup.SelectNodeAsync(setup.Tree[1].Topics[0]);
        var roundsBefore = setup.SelectedRounds.Value;
        setup.SelectedRounds.Value = TopicRounds.First;
        await WaitFor(() => setup.Problems.Any(p => p.Text.EndsWith("is for round 1, not 2.")), "a topic of round 1 in round 2 is a warning");
        Check((await bank.GetTopicAsync(moved))!.Rounds == TopicRounds.First && setup.Problems.All(p => !p.IsError), "the rounds are in the bank, and the board can still be played");
        await SetupWindowOfATopic(setup);
        setup.SelectedRounds.Value = roundsBefore;
        await WaitFor(() => !setup.Problems.Any(p => p.Text.EndsWith("is for round 1, not 2.")), "put back, the warning is gone");
        Check((await bank.GetTopicAsync(moved))!.Rounds == roundsBefore, "the bank is as it was");

        // A typo fixed in a cell: marked in the tree, the bank keeps its text.
        await setup.SelectNodeAsync(setup.Tree[0].Topics[2].Cells[0]);
        setup.PatchText = PatchFor("Smoke patched text", setup.Tree[0].Topics[2].Cells[0]);
        await setup.SaveTextAsync();
        Check(setup.Tree[0].Topics[2].Cells[0].Icons.Contains('✎'), "a patched cell is marked ✎");

        // The final: its topics; which one is played is struck out in the game.
        setup.SetupStep = QuestionsSetupViewModel.FinalStep;
        Check(setup.SelectedNode == null, "a step starts without the selection of another step");
        Check(setup.FinalTree.Single().Topics.All(t => t.Cells.All(c => c.PriceText == "")), "final cells show no price");
        var finals = setup.FinalTree.Single().Topics;
        Check(finals.Count >= 1, "the final step lists the final topics");
        Check(finals.Count is >= 1 and <= 5, $"the final of 4 players has up to 5 topics, as many as the bank has (got {finals.Count})");

        // The window with the Board step: everything fits; a screenshot.
        setup.SetupStep = QuestionsSetupViewModel.BoardStep;
        await setup.SelectNodeAsync(setup.Tree[0].Topics[1].Cells[1]);
        var window = new SvoyaIgra.Game.Views.Questions.QuestionsSetupWindow { Width = 1280, Height = 860 };
        window.Show();
        await Step(1500);
        var clipped = ClippedIn(window);
        Check(clipped.Count == 0, $"Question setup: every button and text fits (cut: {string.Join(", ", clipped)})");
        SaveScreenshot("QuestionsSetupWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-question-setup.png"));
        setup.SetupStep = QuestionsSetupViewModel.FinalStep;
        await Step(800);
        SaveScreenshot("QuestionsSetupWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-question-setup-final.png"));
        window.Close();
        Check((await dal.CheckAsync(id)).All(p => !p.IsError), "the board is still without errors");
        await CheckStep(setup, dal, id);
    }

    /// <summary>The Board step with a topic selected: its rounds, and those of the topics that can replace it.</summary>
    private static async Task SetupWindowOfATopic(QuestionsSetupViewModel setup)
    {
        var window = new SvoyaIgra.Game.Views.Questions.QuestionsSetupWindow { Width = 1280, Height = 860 };
        window.Show();
        await Step(1500);
        var boxes = Descendants<SvoyaIgra.Game.Views.QuestionsSetup.RoundsBox>(window).Where(b => b.IsVisible)
            .Select(b => Descendants<System.Windows.Controls.ComboBox>(b).Single()).ToList();
        Check(boxes.Count > 0 && boxes[0].Items.Count == 6 && boxes[0].Text == "1", $"the box says for which round the topic is (got {boxes.Count} boxes, '{boxes.FirstOrDefault()?.Text}')");
        Check(boxes.Count > 1 || setup.TopicRows.Count == 0, "every topic of the list has its box");
        var clipped = ClippedIn(window);
        Check(clipped.Count == 0, $"Question setup, a topic: every button and text fits (cut: {string.Join(", ", clipped)})");
        SaveScreenshot("QuestionsSetupWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-question-setup-topic.png"));
        window.Close();
    }

    /// <summary>The Check step: an emptied cell is an error that keeps the board out of the game, until it is filled again.</summary>
    private static async Task CheckStep(QuestionsSetupViewModel setup, ISessionSetupService dal, Guid id)
    {
        setup.SetupStep = QuestionsSetupViewModel.CheckStep;
        await setup.RefreshChecksAsync();
        Check(setup.Problems.All(p => !p.IsError) && setup.LoadIntoGameCommand.CanExecute(null), "Check: the prepared board has no errors");
        Check(setup.Problems.Any(p => !p.IsError), "Check: warnings are listed too (e.g. teams without players)");

        var factory = App.ServiceProvider.GetRequiredService<IDbContextFactory<SvoyaIgraDbContext>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            var cell = await db.Set<SvoyaIgra.Dal.Bo.GameSessionCell>().SingleAsync(c => c.SessionId == id && c.Round == 3 && c.TopicOrder == 1 && c.Level == 4);
            cell.QuestionId = null;
            await db.SaveChangesAsync();
        }
        await setup.RefreshChecksAsync();
        var error = setup.Problems.FirstOrDefault(p => p.IsError);
        Check(error?.Cell == new CellKey(3, 1, 4) && !setup.LoadIntoGameCommand.CanExecute(null), "Check: an empty cell is an error and the board cannot be loaded");
        setup.GoToProblemCommand.Execute(error);
        await Step(500);
        Check(setup.SetupStep == QuestionsSetupViewModel.BoardStep && setup.SelectedCell?.Cell.Key == new CellKey(3, 1, 4), "Check: a problem leads to its cell");
        setup.FillRandomCommand.Execute(true);
        await WaitFor(() => setup.LoadIntoGameCommand.CanExecute(null), "the empty cell is filled again");
        setup.SetupStep = QuestionsSetupViewModel.CheckStep;
    }

    /// <summary>Visible buttons and texts of a window that are cut by its right or bottom edge.</summary>
    private static List<string> ClippedIn(Window window)
    {
        var root = (FrameworkElement)window.Content;
        var clipped = new List<string>();
        foreach (var e in VisibleIn(root).Where(e => e is ButtonBase or TextBlock or Label))
        {
            if (HasScrollingAncestor(e, root)) continue; // inside a list or a scroll viewer: scrolled, not cut
            var r = e.TransformToAncestor(root).TransformBounds(new Rect(e.RenderSize));
            if (r.Right > root.ActualWidth + 1 || r.Bottom > root.ActualHeight + 1)
                clipped.Add(e is ContentControl { Content: string s } ? $"'{s}'" : e is TextBlock t ? $"'{t.Text}'" : e.GetType().Name);
        }
        return clipped;

        static bool HasScrollingAncestor(DependencyObject e, DependencyObject root)
        {
            for (var p = VisualTreeHelper.GetParent(e); p != null && p != root; p = VisualTreeHelper.GetParent(p))
                if (p is ScrollViewer) return true;
            return false;
        }

        static IEnumerable<FrameworkElement> VisibleIn(DependencyObject d)
        {
            if (d is FrameworkElement { IsVisible: false } or ScrollBar) yield break;
            if (d is FrameworkElement fe) yield return fe;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                foreach (var c in VisibleIn(VisualTreeHelper.GetChild(d, i))) yield return c;
        }
    }

    /// <summary>The game got the board of the session: no topic of the player in Red, the specials where they were put, team names.</summary>
    private static async Task CheckLoadedBoard(GameViewModel vm, ISessionSetupService dal, Guid sessionId, int playingAuthor)
    {
        var board = await dal.GetBoardAsync(sessionId);
        Check(board.All(c => !c.AuthorPlays), "no topic on the board has a question by the player in Red");
        var factory = App.ServiceProvider.GetRequiredService<IDbContextFactory<SvoyaIgraDbContext>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            var topics = board.Select(c => c.TopicId).Distinct().ToList();
            var cats = board.Where(c => c.Special == SpecialKind.Cat).Select(c => c.Question!.TopicId).ToList();
            Check(!await db.Set<SvoyaIgra.Dal.Bo.Question>().AnyAsync(q => q.AuthorId == playingAuthor && (topics.Contains(q.TopicId) || cats.Contains(q.TopicId))),
                "the player's author has no question in any board or Cat topic");
        }
        var catCell = board.Single(c => c.Key == new CellKey(1, 5, 1));
        var catQuestion = vm.AllRoundsQuestions[0][5].Questions[0];
        Check(catQuestion.SpecialityType == SpecialKind.Cat && catQuestion.SpecialityCatPrice == 100 && catQuestion.TopicName == catCell.SourceTopicName,
            $"the Cat is where the setup put it, with its own topic and price (got {catQuestion.SpecialityType} {catQuestion.TopicName} {catQuestion.SpecialityCatPrice})");
        Check(vm.AllRoundsQuestions[0][4].Questions[1].SpecialityType == SpecialKind.Auction &&
              vm.AllRoundsQuestions[1][5].Questions[0].SpecialityType == SpecialKind.Auction, "the Auctions are where the setup put them");
        Check(vm.AllRoundsQuestions.SelectMany(r => r).SelectMany(t => t.Questions).All(q => q.QuestionId != null && q.Level is >= 1 and <= 5),
            "every round question knows its cell and question");
        Check(vm.AllRoundsQuestions[2][3].Questions[4].Price == 1500, "prices are level x 100 x round");
        Check(vm.Players[0].Name == "Smoke Red" && vm.Players[0].DraftName == "Smoke Red", $"team names become the player names (got '{vm.Players[0].Name}')");
        vm.Players[0].DraftName = "Smoke Red 2";
        await App.ServiceProvider.GetRequiredService<QuestionsSetupViewModel>().LoadIntoGameAsync();
        Check(vm.Players[0].DraftName == "Smoke Red 2", $"the same game loaded again (any change of its board does it) leaves the name being typed (got '{vm.Players[0].DraftName}')");
        await Step(1500);
        Check((await dal.GetSessionAsync(sessionId))!.Teams[0].Name == "Smoke Red", "a name typed in the cockpit is not saved before Update names");
        vm.UpdateNamesCommand.Execute(null);
        // Saved in the background: with every part running at once it can take more than a moment.
        var savedName = "";
        for (var i = 0; i < 40 && savedName != "Smoke Red 2"; i++)
        {
            await Step(250);
            savedName = (await dal.GetSessionAsync(sessionId))!.Teams[0].Name;
        }
        Check(savedName == "Smoke Red 2", $"Update names saves the team name of the session (got '{savedName}'; log: {string.Join(" | ", vm.GameLog.Take(4).Select(e => e.Text))})");
        vm.Players[0].DraftName = "Smoke Red";
        vm.UpdateNamesCommand.Execute(null);
        await Step(1000);
        Check(vm.AllRoundsQuestions[0][2].Questions[0].QuestionText.StartsWith("Smoke patched text"), "the game gets the patched text, not the bank's");
        Check(vm.AllRoundsQuestions[0][1].Questions[1].SpecialityType == SpecialKind.Cat, "the second Cat set in the tree is in the game");
    }

    /// <summary>
    /// The game crashed: the host opens the same session again. Played cells come back grey, from the results file and
    /// from the database (a question opened but never closed), and the scores are the same.
    /// </summary>
    private static async Task ContinueAfterCrash(GameViewModel vm, QuestionsSetupViewModel setup, ISessionSetupService dal, Guid sessionId)
    {
        var scores = vm.Players.Select(p => p.Score).ToList();
        int? finalChosen = vm.Final.Topics.Any(t => !t.Question.NotYetAsked) && vm.Final.Question?.QuestionId != null ? vm.Final.Question.TopicOrder : null;
        var played = vm.AllRoundsQuestions.SelectMany(r => r).SelectMany(t => t.Questions).Where(q => !q.NotYetAsked)
            .Select(q => (q.Round, q.TopicOrder, q.Level)).ToHashSet();
        var openedOnly = vm.AllRoundsQuestions[2].SelectMany(t => t.Questions).First(q => q.NotYetAsked);
        await dal.MarkPlayedAsync(sessionId, new CellKey(openedOnly.Round, openedOnly.TopicOrder, openedOnly.Level));
        played.Add((openedOnly.Round, openedOnly.TopicOrder, openedOnly.Level));

        await setup.ContinueSessionAsync(sessionId);
        await Step(1500);

        var after = vm.AllRoundsQuestions.SelectMany(r => r).SelectMany(t => t.Questions).Where(q => !q.NotYetAsked)
            .Select(q => (q.Round, q.TopicOrder, q.Level)).ToHashSet();
        Check(after.SetEquals(played), $"Continue: played cells are grey again ({after.Count} of {played.Count})");
        Check(vm.Players.Select(p => p.Score).SequenceEqual(scores), "Continue: the scores are the same");
        Check(vm.Players[0].Name == "Smoke Red", "Continue: the names are the same");
        if (finalChosen != null)
            Check(vm.Final.Question?.TopicOrder == finalChosen && !vm.Final.CanStrike && vm.Final.CanOpen,
                $"Continue: the final played before the crash is the final again, no strikes (got topic {vm.Final.Question?.TopicOrder})");
    }

    /// <summary>The cockpit's round board: legend of the icons; a played question is grey and opens again.</summary>
    private static async Task RoundBoard(GameViewModel vm, Question played)
    {
        Check(Views().Contains("RoundBoard"), "the cockpit shows the round board");
        var texts = Texts("RoundBoard");
        foreach (var word in new[] { "Picture", "Picture series", "Musical", "Video", "Options", "no icon = Text", "Cat in a bag", "Auction", "Daily Double", "played" })
            Check(texts.Contains(word), $"round board legend has '{word}'");
        Check(!played.NotYetAsked, "a played question is marked played");
        SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-round-board.png"));
        vm.OpenQuestionCommand.Execute(played);
        await Step(2500);
        Check(vm.GamePhase == (int)GamePhaseEnum.Question && vm.CurrentQuestion == played, "a played question opens again from the board");
        await HostNote(vm, played);
        vm.CloseQuestionCommand.Execute(null);
        await Step(1000);
        _questionsPlayed++; // closed a second time: one more closed question in the results file
        Check(vm.GamePhase == (int)GamePhaseEnum.FirstRound, "back on the board");
    }

    /// <summary>
    /// During the game the host replaces an unplayed cell from the setup: the game shows the new question, the log and the
    /// session notes say so; a played cell cannot be replaced.
    /// </summary>
    private static async Task ReplaceDuringTheGame(GameViewModel vm, QuestionsSetupViewModel setup, ISessionSetupService dal, Guid sessionId, Question played)
    {
        await setup.OpenSessionAsync(sessionId);
        setup.SetupStep = QuestionsSetupViewModel.BoardStep;
        Check(setup.IsReadOnly, "during the game the setup is read-only except replaces and patches");

        SetupCellNode? target = null;
        foreach (var node in setup.Tree[0].Topics.SelectMany(t => t.Cells).Where(c => c.Cell.PlayedAt == null && c.Cell.Special == SpecialKind.None))
        {
            await setup.SelectNodeAsync(node);
            if (setup.QuestionOptions?.Options.Count > 1) { target = node; break; }
        }
        if (target == null) Warnings.Add("no round 1 cell with two questions of its level: replace during the game not tried");
        else
        {
            var option = setup.QuestionOptions!.Options.First(o => o.Question.Id != target.Cell.Question!.Id);
            await setup.ReplaceQuestionAsync(option);
            var key = target.Cell.Key;
            var inGame = vm.AllRoundsQuestions[0][key.TopicOrder].Questions[key.Level - 1];
            Check(inGame.QuestionId == option.Question.Id && inGame.QuestionText == option.Question.Text, "the game shows the question replaced during the game");
            Check(vm.GameLog.Any(e => e.Text.Contains($"→ {option.Question.Id}")), "the game log has the replace");
            Check((await dal.GetNotesAsync(sessionId)).Any(n => n.Kind == NoteKind.Auto && n.QuestionId == option.Question.Id), "the session notes have the replace");
        }

        var playedNode = setup.Tree[0].Topics[played.TopicOrder].Cells[played.Level - 1];
        await setup.SelectNodeAsync(playedNode);
        if (setup.QuestionOptions?.Options.FirstOrDefault() is { } any) await setup.ReplaceQuestionAsync(any);
        Check(setup.SetupMessage.Contains("played"), $"a played cell cannot be replaced (got '{setup.SetupMessage}')");
        setup.SetupStep = QuestionsSetupViewModel.GameStep;
    }

    /// <summary>A note by the host while a question is open: N, text, Enter. It points to the question.</summary>
    private static async Task HostNote(GameViewModel vm, Question open)
    {
        var cockpit = Application.Current.Windows.Cast<Window>().First(w => w.GetType().Name == "CockpitWindow");
        PressKey(Key.N, cockpit);
        await Step(500);
        Check(vm.IsNoteShown && Views().Contains("NotePanel"), "N in the question panel opens the note box");
        vm.NoteText = "Smoke note";
        vm.SaveNoteCommand.Execute(null);
        await Step(1000);
        Check(!vm.IsNoteShown, "saving a note closes the box");
        Check(vm.GameLog.Any(e => e.Text == "📝 Smoke note"), "the note is in the game log");
        var dal = App.ServiceProvider.GetRequiredService<ISessionSetupService>();
        var note = (await dal.GetNotesAsync(vm.SessionId)).LastOrDefault(n => n.Kind == NoteKind.Host);
        Check(note?.Text == "Smoke note" && note.Cell == new CellKey(open.Round, open.TopicOrder, open.Level) && note.QuestionId == open.QuestionId,
            "the note is stored with the open question's cell");
        var setup = App.ServiceProvider.GetRequiredService<QuestionsSetupViewModel>();
        await setup.OpenSessionAsync(vm.SessionId);
        Check(setup.SessionNotes.Any(n => n.Text == "Smoke note"), "the Game step lists the session's notes");
    }

    /// <summary>A score correction through the overlay (counted for the results file check).</summary>
    private static void Correct(GameViewModel vm, int player, int delta)
    {
        vm.ShowScoreCorrectionCommand.Execute(null);
        vm.SelectCorrectionPlayerCommand.Execute(player);
        vm.SetCorrectionAmountCommand.Execute(Math.Abs(delta));
        vm.ApplyCorrectionCommand.Execute(delta < 0 ? "-" : "+");
        vm.HideScoreCorrectionCommand.Execute(null);
        _scoreChanges++; _corrections++;
    }

    /// <summary>Everybody's name and score are on the play screen, in full colour in the final.</summary>
    private static void CheckScoresOnScreen(GameViewModel vm, string where)
    {
        var plates = Texts("ScoreBoard");
        Check(vm.Players.All(p => plates.Contains(p.Name) && plates.Contains(p.Score.ToString())), $"{where}: every name and score is on the play screen (got {string.Join(" | ", plates)})");
    }

    /// <summary>The final after its topic: topic and bets, question, time, answer; then the bets table: ✓ adds the bet, ✗ takes it, rows lock, and stay locked when the final opens again.</summary>
    private static async Task FinalBets(GameViewModel vm)
    {
        FinalBetRow Row(PlayerIndexEnum p) => vm.Final.Bets.Single(r => r.PlayerIndex == (int)p);
        Check(vm.Final.Bets.Count == vm.Players.Count, $"a bets row per player (got {vm.Final.Bets.Count})");
        var red = Row(PlayerIndexEnum.Red);
        Check(!red.IsPlaying && !vm.Final.CorrectCommand.CanExecute(red), $"a player with {red.Score} does not play the final");

        // The topic first, the question only after the bets.
        var name = vm.CurrentQuestion.TopicName;
        Check(vm.Final.Stage == FinalStage.Bets && vm.Final.IsTopicOnScreen && Texts("QuestionPlaceHolder").Contains(name) && !Views().Contains("TextQuestion"),
            $"the final opens with its topic, not with the question (got {Views()}; {string.Join(" | ", Texts("QuestionPlaceHolder"))})");
        CheckScoresOnScreen(vm, "the bets");
        Check(!vm.Final.GoStepCommand.CanExecute(FinalStage.Time) && !vm.Final.GoStepCommand.CanExecute(FinalStage.Answer), "no time and no answer before the question");
        var green = Row(PlayerIndexEnum.Green);
        var greenBefore = vm.Players[(int)PlayerIndexEnum.Green].Score;
        green.Bet = greenBefore / 2;
        Check(!vm.Final.CorrectCommand.CanExecute(green) && !vm.Final.Hint.Contains(green.Name) && vm.Final.Hint.Contains(vm.Players[(int)PlayerIndexEnum.Yellow].Name),
            $"during the bets nothing is scored, the hint says who has no bet yet (got '{vm.Final.Hint}')");
        // Back to the strikes and again: the bet written down is still there.
        vm.BackPhaseCommand.Execute(null);
        await Step(500);
        vm.NextPhaseCommand.Execute(null);
        await Step(800);
        green = Row(PlayerIndexEnum.Green);
        red = Row(PlayerIndexEnum.Red);
        Check(green.Bet == greenBefore / 2 && vm.Final.Stage == FinalStage.Bets, $"Back and Next keep the bets (got {green.Bet})");
        SaveScreenshot("PlayScreenWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-final-topic.png"));

        // The question waits for every bet: 0 or more than the score is none.
        var waiting = Row(PlayerIndexEnum.Yellow);
        bool CanShow() => vm.Final.GoStepCommand.CanExecute(FinalStage.Question);
        Check(!CanShow(), "no question while a bet is missing");
        foreach (var bet in new[] { 0, waiting.Score + 1 })
        {
            waiting.Bet = bet;
            Check(!CanShow() && waiting.IsBetWrong && vm.Final.Hint.Contains($"{waiting.Name} from 1 to {waiting.Score}"), $"a bet of {bet} with {waiting.Score} is none (hint '{vm.Final.Hint}')");
        }
        foreach (var row in vm.Final.Bets.Where(r => r.IsPlaying && !r.IsBetMade)) row.Bet = 1;
        Check(CanShow() && vm.Final.Hint.StartsWith("All bets"), $"with every bet written down the question can be shown (hint '{vm.Final.Hint}')");
        var cockpit = Application.Current.Windows.Cast<Window>().Single(w => w.GetType().Name == "CockpitWindow");
        var box = Descendants<System.Windows.Controls.TextBox>(cockpit).Single(t => t.IsVisible && t.DataContext == waiting);
        box.Text = "";
        Check(waiting.Bet == null && !CanShow(), "a bet rubbed out in its box is missing again");
        waiting.Bet = 1;
        vm.Final.GoStepCommand.Execute(FinalStage.Question);
        await Step(500);
        Check(!vm.Final.IsTopicOnScreen && (vm.IsChoiceQuestionOpen ? Texts("OptionsQuestion").Contains(vm.ChoiceText) : Texts("TextQuestion").Contains(vm.CurrentQuestion.QuestionText)) && !vm.QuestionTime.IsRunning, "Show question: the question, no time yet");
        Check(vm.GameLog.Any(e => e.Text.StartsWith("Final bets:") && e.Text.Contains($"{green.Name} {green.Bet}")), "the bets are in the log");
        CheckScoresOnScreen(vm, "the final question");
        vm.Final.TimerSeconds = 5;
        vm.Final.GoStepCommand.Execute(FinalStage.Time);
        await Step(700);
        Check(vm.QuestionTime.IsRunning && vm.QuestionTime.SecondsLeft is > 0 and <= 5 && Views().Contains("QuestionTimerBars"), $"the final has its own time (left {vm.QuestionTime.SecondsLeft})");
        SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-cockpit-final-time.png"));
        await WaitFor(() => !vm.QuestionTime.IsRunning, "the time of the final runs out");
        Check(vm.Final.Hint.Contains("Time is up"), $"the hint says that the time is up (got '{vm.Final.Hint}')");
        vm.Final.GoStepCommand.Execute(FinalStage.Answer);
        await Step(500);
        Check(vm.IsChoiceQuestionOpen ? vm.IsChoiceDecided : Texts("AnswerScreen").Contains(vm.CurrentQuestion.QuestionAnswer), "Show answer: the right answer on the play screen");
        CheckScoresOnScreen(vm, "the final answer");
        vm.Final.TimerSeconds = 90;
        var clippedFinal = ClippedInCockpit();
        Check(clippedFinal.Count == 0, $"the final: every button and text fits (cut: {string.Join(", ", clippedFinal)})");

        green.Bet = greenBefore + 1;
        Check(!vm.Final.CorrectCommand.CanExecute(green), "a bet above the score is refused");
        green.Bet = greenBefore / 2;
        vm.Final.CorrectCommand.Execute(green);
        await Step(300);
        _scoreChanges++;
        Check(vm.Players[(int)PlayerIndexEnum.Green].Score == greenBefore + greenBefore / 2 && green.IsLocked
              && green.ResultText.Contains((greenBefore + greenBefore / 2).ToString()),
            $"✓ adds the bet and locks the row ('{green.ResultText}')");
        Check(!vm.Final.WrongCommand.CanExecute(green), "a locked row takes no second click");

        var yellow = Row(PlayerIndexEnum.Yellow);
        var yellowBefore = vm.Players[(int)PlayerIndexEnum.Yellow].Score;
        yellow.Bet = yellowBefore; // all in
        vm.Final.WrongCommand.Execute(yellow);
        await Step(300);
        _scoreChanges++;
        Check(vm.Players[(int)PlayerIndexEnum.Yellow].Score == 0 && yellow.IsLocked, "✗ takes the bet and locks the row");
        Check(yellow.IsPlaying && yellow.ResultText.EndsWith("→ 0"), $"all in and wrong: the row shows the result, not 'does not play' ('{yellow.ResultText}', playing {yellow.IsPlaying})");

        // A correction during the final shows in the bets table at once.
        var redBefore = red.Score;
        Correct(vm, (int)PlayerIndexEnum.Red, 300);
        await Step(300);
        Check(red.Score == redBefore + 300 && red.IsPlaying, $"a correction in the final updates the bets row (score {red.Score}, playing {red.IsPlaying})");

        var blue = Row(PlayerIndexEnum.Blue);
        if (blue.IsPlaying)
        {
            blue.Bet = 0;
            Check(!vm.Final.CorrectCommand.CanExecute(blue), "a bet of 0 cannot be scored");
            blue.Bet = 1;
            vm.Final.CorrectCommand.Execute(blue);
            _scoreChanges++;
            Check(blue.IsLocked, "a bet of 1 is scored");
        }

        // Open the final again: the rows come back locked from the results file.
        vm.BackPhaseCommand.Execute(null);
        await Step(800);
        vm.NextPhaseCommand.Execute(null);
        await Step(1500);
        Check(vm.IsFinalQuestionOpen, "the final opens again");
        Check(Row(PlayerIndexEnum.Green).IsLocked && Row(PlayerIndexEnum.Yellow).IsLocked && (!blue.IsPlaying || Row(PlayerIndexEnum.Blue).IsLocked),
            "applied bets stay locked when the final opens again");
    }

    /// <summary>
    /// The final round: the topics on the play screen, strikes by turn (lowest score first), Undo, one left lit up, Next opens it
    /// and marks its cell played (when the topics are the session's).
    /// </summary>
    private static async Task FinalStrike(GameViewModel vm, ISessionSetupService dal, Guid sessionId)
    {
        var count = vm.Final.Topics.Count;
        Check(vm.IsFinalStrikePhase && count >= 2 && vm.Final.TopicsLeft == count, $"the final starts with every topic ({vm.Final.TopicsLeft} of {count})");
        var screen = Texts("FinalRound");
        Check(vm.Final.Topics.All(t => screen.Contains(t.Name)), $"the play screen lists the final topics (got {string.Join(" | ", screen)})");
        CheckScoresOnScreen(vm, "the strike screen");
        Check(vm.NextPhase == null && !vm.Final.OpenCommand.CanExecute(null), "no final question before the strikes");
        var lowest = vm.Players.Select((p, i) => (p, i)).OrderBy(x => x.p.Score).ThenBy(x => x.i).First().p;
        Check(vm.Final.StrikeTurn == lowest && vm.Final.StrikeHint.Contains(lowest.Name), $"the lowest score strikes first (got {vm.Final.StrikeTurn?.Name}, '{vm.Final.StrikeHint}')");

        var order = vm.Players.Select((p, i) => (p, i)).OrderBy(x => x.p.Score).ThenBy(x => x.i).Select(x => x.p).ToList();
        var first = vm.Final.Topics[0];
        vm.Final.StrikeCommand.Execute(first);
        await Step(300);
        Check(first.IsStruck && first.StruckBy == lowest.Name, $"a click strikes the topic on the player whose turn it is (got {first.StruckBy})");
        Check(vm.GameLog.Any(e => e.Text.Contains($"struck {first.Name}")), "the strike is in the game log");
        vm.Final.UndoCommand.Execute(null);
        await Step(300);
        Check(!first.IsStruck && vm.Final.StrikeTurn == lowest, "Undo brings the topic back and the turn too");
        if (count >= 3)
        {
            vm.Final.StrikeCommand.Execute(first);
            var lowestIndex = vm.Players.IndexOf(lowest);
            Correct(vm, lowestIndex, 5000); // the first striker now leads: the order of the strikes stays
            await Step(300);
            Check(vm.Final.StrikeTurn == order[1] && vm.Final.StrikeHint.Contains(order[1].Name),
                $"a correction during the strikes keeps the order and the hint follows (got {vm.Final.StrikeTurn?.Name}, '{vm.Final.StrikeHint}')");
            Correct(vm, lowestIndex, -5000);
            vm.Final.UndoCommand.Execute(null);
        }
        while (vm.Final.TopicsLeft > 1)
        {
            vm.Final.StrikeCommand.Execute(vm.Final.Topics.First(t => !t.IsStruck));
            await Step(200);
        }
        var last = vm.Final.Topics.Single(t => !t.IsStruck);
        Check(last.IsLast && vm.Final.CanOpen && vm.Final.Question == last.Question, "one topic left: it is the final");
        Check(vm.NextPhase == GamePhaseEnum.Question && vm.NextPhaseLabel.Contains("Final question"), $"Next opens the final question (got '{vm.NextPhaseLabel}')");
        Check(vm.Final.Topics.Where(t => t.IsStruck).Select(t => t.StruckBy).Distinct().Count() == Math.Min(count - 1, vm.Players.Count),
            "each strike is on the next player in turn");
        SaveScreenshot("PlayScreenWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-final-strike.png"));

        vm.NextPhaseCommand.Execute(null);
        await Step(1500);
        Check(vm.IsFinalQuestionOpen && vm.CurrentQuestion == last.Question, "Next opens the topic left as the final question");
        Check(!vm.Final.StrikeCommand.CanExecute(vm.Final.Topics.FirstOrDefault()) && !vm.Final.UndoCommand.CanExecute(null), "no strikes after the final is open");
        if (last.Question.QuestionId != null)
        {
            await Step(1000);
            var cell = (await dal.GetBoardAsync(sessionId)).Single(c => c.Key.IsFinal && c.Key.TopicOrder == last.TopicOrder);
            Check(cell.PlayedAt != null, "opening the final marks its cell played");
        }
    }

    /// <summary>Score correction on the round board: quick amounts are the board's prices, + and − change the score.</summary>
    private static async Task ScoreCorrectionOnBoard(GameViewModel vm)
    {
        Check(vm.ShowScoreCorrectionCommand.CanExecute(null), "Score correction available on the round board");
        vm.ShowScoreCorrectionCommand.Execute(null);
        await Step(500);
        Check(vm.IsScoreCorrectionShown && Views().Contains("ScoreCorrectionPanel"), "Score correction overlay opens");
        var prices = vm.CurrentRoundQuestions[0].Questions.Select(q => q.Price).ToList();
        Check(vm.CorrectionQuickAmounts.SequenceEqual(prices), $"quick amounts are the board's prices ({string.Join(",", vm.CorrectionQuickAmounts)} vs {string.Join(",", prices)})");
        var green = (int)PlayerIndexEnum.Green;
        var before = vm.Players[green].Score;
        vm.SelectCorrectionPlayerCommand.Execute(green);
        vm.SetCorrectionAmountCommand.Execute(prices[1]);
        Check(vm.CorrectionPreview.Contains($"{before} → {before + prices[1]}"), $"preview shows the new score (got '{vm.CorrectionPreview}')");
        await Step(300);
        SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-score-correction.png"));
        vm.ApplyCorrectionCommand.Execute("+");
        await Step(300);
        Check(vm.Players[green].Score == before + prices[1], $"+ adds the amount to Green ({vm.Players[green].Score})");
        // Focus stays on +: Enter or Space must not apply the correction again.
        var plus = FindButton("ScoreCorrectionPanel", "+");
        Check(plus != null, "the correction overlay has a + button");
        if (plus != null) { PressKey(Key.Enter, plus); PressKey(Key.Space, plus); }
        await Step(300);
        Check(vm.Players[green].Score == before + prices[1], $"Enter / Space over the correction do not repeat it ({vm.Players[green].Score})");
        vm.ApplyCorrectionCommand.Execute("-");
        await Step(300);
        Check(vm.Players[green].Score == before, $"− takes it back ({vm.Players[green].Score})");
        _scoreChanges += 2; _corrections += 2;
        Check(vm.SelectedPlayerIndex == -1, "a correction selects nobody");
        vm.HideScoreCorrectionCommand.Execute(null);
        await Step(300);
        Check(!vm.IsScoreCorrectionShown && !Views().Contains("ScoreCorrectionPanel"), "Score correction overlay closes");
    }

    /// <summary>Score correction in an open question: after hiding the panel; the selected player and the queue stay.</summary>
    private static async Task ScoreCorrectionInQuestion(GameViewModel vm, string name)
    {
        Check(!vm.ShowScoreCorrectionCommand.CanExecute(null), $"{name}: no Score correction over the question panel");
        vm.DismissQuestionPanelCommand.Execute(null);
        await Step(300);
        Check(vm.ShowScoreCorrectionCommand.CanExecute(null), $"{name}: Score correction once the panel is hidden");
        var selected = vm.SelectedPlayerIndex;
        var queue = string.Join(",", vm.AnswerQueue.Select(e => e.Name));
        var yellow = (int)PlayerIndexEnum.Yellow;
        var before = vm.Players[yellow].Score;
        vm.ShowScoreCorrectionCommand.Execute(null);
        vm.SelectCorrectionPlayerCommand.Execute(yellow);
        vm.SetCorrectionAmountCommand.Execute(100);
        vm.ApplyCorrectionCommand.Execute("+");
        await Step(300);
        _scoreChanges++; _corrections++;
        Check(vm.Players[yellow].Score == before + 100, $"{name}: Yellow corrected by +100");
        Check(vm.SelectedPlayerIndex == selected && string.Join(",", vm.AnswerQueue.Select(e => e.Name)) == queue,
            $"{name}: the correction keeps the answering player and the queue");
        vm.HideScoreCorrectionCommand.Execute(null);
        vm.ShowQuestionPanelCommand.Execute(null);
        await Step(300);
    }

    /// <summary>The host's button test: presses fill the queue in order, nothing is scored or selected.</summary>
    private static async Task ButtonTest(GameViewModel vm, WebSocketClientProvider buzzer, string where)
    {
        string NameOf(PlayerIndexEnum p) => vm.Players[(int)p].Name;
        bool QueueIs(params PlayerIndexEnum[] players) =>
            vm.AnswerQueue.Select(e => e.Name).SequenceEqual(players.Select(NameOf)) && (players.Length == 0 || vm.AnswerQueue[0].IsCurrent);
        var scores = vm.Players.Select(p => p.Score).ToList();

        Check(vm.CanStartButtonTest, $"{where}: button test can start");
        vm.StartButtonTestCommand.Execute(null);
        await Step(800);
        Check(vm.IsButtonTestRunning && vm.Buttons.IsConnected, $"{where}: button test runs with buttons connected");
        Check(Views().Contains("ButtonTestPanel") && Views().Contains("ButtonTestScreen"), $"{where}: the test shows in the cockpit and on the play screen");
        buzzer.Send("Green");
        await Step(1200);
        buzzer.Send("Red");
        await Step(1200);
        Check(QueueIs(PlayerIndexEnum.Green, PlayerIndexEnum.Red), $"{where}: test queue Green, Red (got {string.Join(", ", vm.AnswerQueue.Select(e => e.Name))})");
        var onScreen = Texts("ButtonTestScreen");
        Check(onScreen.Contains(NameOf(PlayerIndexEnum.Green)) && onScreen.Contains(NameOf(PlayerIndexEnum.Red)), $"{where}: the play screen lists who pressed");
        if (where == "PreGame") SaveScreenshot("PlayScreenWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-button-test.png"));
        Check(vm.SelectedPlayerIndex == -1, $"{where}: button test selects nobody");

        vm.ResetButtonTestCommand.Execute(null);
        await Step(1200);
        Check(QueueIs(), $"{where}: reset empties the test queue");
        buzzer.Send("Blue");
        await Step(1200);
        Check(QueueIs(PlayerIndexEnum.Blue), $"{where}: after reset the queue is Blue");

        vm.PlayerSelectionMode = PlayerSelectionModeEnum.Manual;
        vm.ResetButtonTestCommand.Execute(null);
        await Step(1200);
        buzzer.Send("Yellow");
        await Step(1200);
        Check(QueueIs(PlayerIndexEnum.Yellow), $"{where}: the test reads the buttons in Manual mode too");

        vm.EndButtonTestCommand.Execute(null);
        vm.PlayerSelectionMode = PlayerSelectionModeEnum.Auto;
        await Step(1200);
        Check(!vm.IsButtonTestRunning && vm.AnswerQueue.Count == 0 && vm.SelectedPlayerIndex == -1 && vm.Players.All(p => !p.isInQueue),
            $"{where}: the test leaves no queue and no selected player");
        Check(!Views().Contains("ButtonTestPanel") && !Views().Contains("ButtonTestScreen"), $"{where}: the test overlays close");
        Check(vm.Players.Select(p => p.Score).SequenceEqual(scores), $"{where}: the test changes no score");
    }

    /// <summary>A question with options keeps them: without them the patch is refused.</summary>
    internal static string PatchFor(string text, SetupCellNode node) =>
        node.Cell.Question is { Type: QuestionType.Choice } q && ChoiceQuestion.Parse(q.Text, q.Answer, out _) is { } choice
            ? $"{text}\n{string.Join("\n", choice.Options.Select((o, i) => $"{ChoiceQuestion.Letter(i)}) {o}"))}" : text;

    private static bool HasMedia(IMultimediaService media, Question q)
    {
        if (q.QuestionType == QuestionType.Text) return true;
        try { return media.GetMultimediaConfig(q.MediaLink).QuestionFiles.Any(); }
        catch (Exception) { return false; }
    }

    /// <summary>The answer of any question, whatever it is itself: the text always, with the file of its Answer folder if it has one.</summary>
    private static async Task ShowAnswerAndBack(GameViewModel vm, Question q, string name, string expectedView)
    {
        if (q.QuestionType == QuestionType.Text)
            Check(!vm.IsAnswerShown && Texts("TextQuestion").Contains(q.QuestionText), $"{name}: the play screen shows the question text");
        vm.ShowAnswerCommand.Execute(null);
        await Step(500);
        var shown = Texts("AnswerScreen");
        Check(vm.IsAnswerShown && shown.Contains(q.QuestionAnswer) && !Views().Contains(expectedView), $"{name}: Show answer puts the answer in place of the question (got {string.Join(" | ", shown)}; {Views()})");
        Check((vm.AnswerImage != null) == (vm.AnswerMedia == MediaType.Image)
              && (Player(MediaRole.Answer)?.Source != null) == vm.AnswerMedia is MediaType.Audio or MediaType.Video, $"{name}: with its file ({vm.AnswerMediaText})");
        Log($"  answer: {vm.AnswerMediaText}");
        if (!_textAnswerShot) { SaveScreenshot("PlayScreenWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-text-answer.png")); _textAnswerShot = true; }
        vm.ShowQuestionCommand.Execute(null);
        await Step(500);
        Check(!vm.IsAnswerShown && Views().Contains(expectedView) && !Views().Contains("AnswerScreen"), $"{name}: Back to question brings it back");
        if (q.QuestionType == QuestionType.Text) vm.ShowAnswerCommand.Execute(null); // left shown: the next question must open with itself
    }

    private static async Task ShowRightOption(GameViewModel vm, string name)
    {
        vm.ShowAnswerCommand.Execute(null);
        await Step(500);
        Check(vm.IsQuestion && vm.IsChoiceDecided && vm.ChoiceOptions.Count(o => o.IsRevealed) == 1 && Views().Contains("OptionsQuestion") && !Views().Contains("AnswerScreen"),
            $"{name}: Show answer lights the right option up in its place");
    }

    private static async Task PlayQuestion(GameViewModel vm, WebSocketClientProvider buzzer, Question q)
    {
        var name = $"{q.QuestionType}{(q.IsSpecial ? $"/{q.SpecialityType}" : "")} '{q.TopicName}' {q.Price}";
        Log($"  opening {name}");
        var first = _questionsPlayed == 0 && Covers(Part.Board); // the long checks, once
        vm.QuestionIntroSeconds = 2; // keeps the run short
        if (first) vm.QuestionTimerSeconds = 5; // the timer runs out in this question
        vm.OpenQuestionCommand.Execute(q);
        await Step(500);
        if (!q.IsSpecial)
        {
            var intro = Texts("QuestionIntro");
            Check(vm.IntroTime.IsRunning && intro.Contains(q.TopicName) && intro.Contains(q.Price.ToString()),
                $"{name}: the play screen shows the topic and price first (got {string.Join(", ", intro)})");
            Check(!Views().Contains("TextQuestion") && !Views().Contains("PictureQuestion"), $"{name}: the question waits behind the topic and price");
            if (first) SaveScreenshot("PlayScreenWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-question-intro.png"));
            var cue = Texts("ReadingCue");
            Check(!vm.IntroTime.IsRunning || (vm.IntroTime.SecondsLeft is 1 or 2 && !vm.IsTimeToRead && cue.Any(t => t.StartsWith("Wait")) && !cue.Any(t => t.Contains("Read the question"))),
                $"{name}: the cockpit counts down to the question (left {vm.IntroTime.SecondsLeft}, got {string.Join(" | ", cue)})");
            await WaitFor(() => !vm.IntroTime.IsRunning && !Views().Contains("QuestionIntro"), $"{name}: the topic and price give way to the question");
            Check(vm.IsTimeToRead && Texts("ReadingCue") is var read && read.Any(t => t.Contains("Read the question")) && !read.Any(t => t.StartsWith("Wait")), $"{name}: then the cockpit says to read it");
        }
        else Check(!vm.IntroTime.IsRunning, $"{name}: a special question keeps its own intro, no topic and price");
        await Step(1500);
        Log($"  opened: {Views()}");
        Check(vm.GamePhase == (int)GamePhaseEnum.Question, $"{name}: question phase");
        Check(!Views().Contains("TopicsPreview"), $"{name}: topics preview hidden");
        Check(!vm.CanStartButtonTest && !vm.StartButtonTestCommand.CanExecute(null), $"{name}: no button test during a question");
        Check(!vm.ShowSetupCommand.CanExecute(null), $"{name}: no Setup overlay during a question");
        Check(!vm.NextPhaseCommand.CanExecute(null) && !vm.BackPhaseCommand.CanExecute(null), $"{name}: no Back / Next while a round question is open");
        Check(vm.SelectedPlayerIndex == -1 && vm.AnswerQueue.Count == 0, $"{name}: starts with nobody selected and an empty queue");

        if (q.IsSpecial)
        {
            Check(Views().Contains("SpecialQuestionIntro"), $"{name}: special intro shown");
            if (q.SpecialityType == SpecialKind.DailyDouble)
            {
                var intro = Texts("SpecialQuestionIntro");
                Check((intro.Contains("DAILY DOUBLE") || Descendants<SvoyaIgra.Game.Views.PlayScreen.StudioIntro>(PlayScreen()).Any(i => i.IsVisible && i.Kind == SvoyaIgra.Game.Views.PlayScreen.StudioIntroKind.DailyDouble)) && !intro.Contains(q.TopicName) && Player(MediaRole.Special)?.Source == null, $"{name}: its name before the question, the topic is for the host to say (got {string.Join(" | ", intro)})");
            }
            else CheckMedia(Player(MediaRole.Special), q.SpecialityType == SpecialKind.Cat ? "Cat.wmv" : "Auction.wmv", $"{name}: special intro video");
            vm.CloseSpecialIntroCommand.Execute(null);
            await Step(1500);
        }

        // Without options that can be played it is a text question.
        var hasOptions = vm.IsChoiceQuestionOpen;
        var expectedView = hasOptions ? "OptionsQuestion" : q.QuestionType switch
        {
            QuestionType.Picture => "PictureQuestion",
            QuestionType.PictureSeries => "PictureSeriesQuestion",
            QuestionType.Musical => "MusicalQuestion",
            QuestionType.Video => "VideoQuestion",
            _ => "TextQuestion",
        };
        Check(Views().Contains(expectedView), $"{name}: shows {expectedView}");
        Check(!vm.QuestionTime.IsRunning && !Views().Contains("QuestionTimerBars"), $"{name}: no timer before Ready (RCA)");
        string[] expectedBlocks = hasOptions ? ["Options"] : q.QuestionType switch
        {
            QuestionType.PictureSeries => ["Picture series", "Answer"],
            QuestionType.Musical => ["Music", "Answer"],
            QuestionType.Video => ["Video", "Answer"],
            _ => ["Answer"],
        };
        var blocks = CockpitHeaders().Intersect(TypeBlocks).ToList();
        Check(blocks.SequenceEqual(expectedBlocks), $"{name}: only the blocks {string.Join(", ", expectedBlocks)} show (got {string.Join(", ", blocks)})");
        var clipped = ClippedInCockpit();
        Check(clipped.Count == 0, $"{name}: every button and text fits in the cockpit (cut: {string.Join(", ", clipped)})");
        if (first)
        {
            Check(!Texts("CockpitWindow").Any(t => t.Contains("None")), $"{name}: a regular question does not say None");
            vm.DismissQuestionPanelCommand.Execute(null); // the screenshots show the middle column, not the panel over it
            // A smaller screen: the cockpit at 1280 x 800 must still fit.
            var cockpit = Application.Current.Windows.Cast<Window>().First(w => w.GetType().Name == "CockpitWindow");
            var (width, height) = (cockpit.Width, cockpit.Height);
            (cockpit.Width, cockpit.Height) = (1280, 800);
            await Step(800);
            clipped = ClippedInCockpit();
            Check(clipped.Count == 0, $"{name}: at 1280 x 800 every button and text fits (cut: {string.Join(", ", clipped)})");
            SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-cockpit-question-1280.png"));
            (cockpit.Width, cockpit.Height) = (width, height);
            await Step(800);
            SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-cockpit-question.png"));
            vm.ShowQuestionPanelCommand.Execute(null);
            await Step(300);
        }

        // Showing the answer of a question with options decides it, so that comes after somebody has answered.
        if (!hasOptions) await ShowAnswerAndBack(vm, q, name, expectedView);

        if (q.QuestionType is QuestionType.Picture or QuestionType.PictureSeries)
        {
            vm.ShowPictureInQuestionCommand.Execute(MultimediaForEnum.Question);
            await Step(1000);
            Check(vm.ImageSourceQuestion != null, $"{name}: picture loaded");
        }
        if (q.QuestionType is QuestionType.Musical or QuestionType.Video)
        {
            vm.PlayMediaInQuestionCommand.Execute(MultimediaForEnum.Question);
            await Step(2000);
            var element = Player(q.QuestionType == QuestionType.Musical ? MediaRole.Music : MediaRole.Video);
            Check(element?.Source != null, $"{name}: media element got its file (behaviors work)");
            vm.StopMediaInQuestionCommand.Execute(null);
        }

        if (q.IsSpecial)
        {
            await PlaySpecial(vm, buzzer, q, name);
            return;
        }

        vm.SetReadyForAnswersCommand.Execute(null);
        await Step(800);
        Check(vm.QuestionTime.IsRunning && Views().Contains("QuestionTimerBars"), $"{name}: Ready (RCA) starts the timer");
        var fraction = vm.QuestionTime.Fraction;
        await Step(1000);
        Check(vm.QuestionTime.Fraction < fraction, $"{name}: the timer bars shrink ({fraction:0.00} -> {vm.QuestionTime.Fraction:0.00})");
        if (first)
        {
            SaveScreenshot("PlayScreenWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-timer.png"));
            await WaitFor(() => !vm.QuestionTime.IsRunning, $"{name}: the timer runs out");
            Check(!Views().Contains("QuestionTimerBars") && vm.GameLog.Any(e => e.Text.StartsWith("Time is up")), $"{name}: time up: bars gone, logged");
            vm.SetReadyForAnswersCommand.Execute(null);
            await Step(500);
            Check(!vm.QuestionTime.IsRunning, $"{name}: Ready again after time is up does not restart the timer");
            vm.QuestionTimerSeconds = 20;
        }
        else
        {
            var running = vm.QuestionTime.Fraction;
            vm.SetReadyForAnswersCommand.Execute(null);
            await Step(300);
            Check(vm.QuestionTime.IsRunning && vm.QuestionTime.Fraction < running, $"{name}: Ready again keeps the running timer ({running:0.00} -> {vm.QuestionTime.Fraction:0.00})");
        }
        buzzer.Send("Blue");
        await Step(1200);
        buzzer.Send("Red");
        await Step(1200);
        Check(vm.SelectedPlayerIndex == (int)PlayerIndexEnum.Blue, $"{name}: first buzzer (Blue) is selected, got {vm.SelectedPlayer.Name}");
        if (first) await ScoreCorrectionInQuestion(vm, name);
        var lamps = Texts("QueueLamps");
        Check(lamps.Contains($"1. {vm.Players[(int)PlayerIndexEnum.Blue].Name}") && lamps.Contains($"2. {vm.Players[(int)PlayerIndexEnum.Red].Name}") && lamps.Contains("—"),
            $"{name}: the lamps show the queue in press order (got {string.Join(" | ", lamps)})");

        // Blue answers wrong on every other question, right on the rest (the score board holds the price).
        if (vm.ScoreBoardText == "0") vm.ScoreBoardText = "100"; // a Cat made up by the smoke has no price
        var before = vm.Players[(int)PlayerIndexEnum.Blue].Score;
        var right = _questionsPlayed % 2 == 0;
        vm.ChangePlayerScoreCommand.Execute(right ? "+" : "-");
        await Step(1000);
        _scoreChanges++;
        Check(vm.Players[(int)PlayerIndexEnum.Blue].Score != before, $"{name}: Blue's score changed ({(right ? "right" : "wrong")})");
        _questionsPlayed++;
        if (hasOptions) await ShowRightOption(vm, name);

        vm.CloseQuestionCommand.Execute(null);
        await Step(1500);
        Check(vm.GamePhase != (int)GamePhaseEnum.Question, $"{name}: closes back to the round");
        Check(!vm.QuestionTime.IsRunning, $"{name}: closing stops the timer");
    }

    /// <summary>
    /// A Cat or an Auction: the host sees every score, clicks who plays and for how much; the buttons choose nobody;
    /// the answer is scored for that amount, with the question, and nobody else answers after a wrong one.
    /// </summary>
    private static async Task PlaySpecial(GameViewModel vm, WebSocketClientProvider buzzer, Question q, string name)
    {
        var daily = q.SpecialityType == SpecialKind.DailyDouble;
        var bid = daily || q.SpecialityType == SpecialKind.Auction;
        const int green = (int)PlayerIndexEnum.Green;
        var texts = Texts("SpecialPanel");
        Check(vm.Players.All(p => texts.Contains(p.Name) && texts.Contains(p.Score.ToString())), $"{name}: the panel shows every player with the score (got {string.Join(" | ", texts)})");
        Check(FindButton("CockpitWindow", "Ready to collect answers  (Space)") == null, $"{name}: no Ready to collect answers");

        vm.SetReadyForAnswersCommand.Execute(null);
        buzzer.Send("Blue");
        await Step(1000);
        Check(!vm.QuestionTime.IsRunning && vm.SelectedPlayerIndex == -1 && vm.AnswerQueue.Count == 0, $"{name}: nobody plays until the host says who, whoever presses");

        vm.Players[green].Score = 5000; // enough to bid
        var others = vm.Players.Where((_, i) => i != green).Select(p => p.Score).ToList();
        PressSpecialButton(o => o is int i && i == green);
        await Step(300);
        Check(vm.SelectedPlayerIndex == green, $"{name}: a click chooses who plays (got {vm.SelectedPlayer.Name})");

        var prices = vm.CurrentRoundQuestions.SelectMany(t => t.Questions).Select(x => x.Price).ToList();
        var expected = daily ? [prices.Min(), 1500] : bid ? new[] { q.Price, 5000 } : [prices.Min(), prices.Max()];
        var offered = vm.SpecialAmountOptions.Select(o => o.Amount).ToList();
        Check(offered.SequenceEqual(expected), $"{name}: offers {string.Join(" and ", expected)} (got {string.Join(", ", offered)})");
        vm.SetSpecialAmountCommand.Execute(offered[^1]);
        await Step(300);
        Check(vm.ScoreBoardText == expected[^1].ToString() && vm.SpecialAmountOptions[^1].IsChosen, $"{name}: a click sets the amount (got {vm.ScoreBoardText})");
        var amount = expected[^1];
        if (bid)
        {
            foreach (var wrong in new[] { "", "0", "-5", "abc" })
            {
                vm.ScoreBoardText = wrong;
                Check(!vm.IsSpecialAmountValid && !vm.IsAvailableForScoreChange && !vm.CanStartSpecialAnswer, $"{name}: a bid of '{wrong}' cannot be played");
            }
            vm.ScoreBoardText = "5001";
            Check(vm.SpecialHint.Contains(daily ? "above 1500" : "more than the player has"), $"{name}: a bid above the score or the highest one is pointed out (got '{vm.SpecialHint}')");
            amount = daily ? 1300 : q.Price + 1300;
            vm.ScoreBoardText = amount.ToString();
        }
        await Step(500);
        Check(vm.SpecialRuleText.Contains(vm.Players[green].Name) && Texts("SpecialPanel").Contains(vm.SpecialRuleText), $"{name}: the panel tells the rule with the player's name (got '{vm.SpecialRuleText}')");
        SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), $"svoyaigra-smoke-{q.SpecialityType}.png".ToLowerInvariant()));
        var clipped = ClippedInCockpit();
        Check(clipped.Count == 0, $"{name}: every button and text of the panel fits (cut: {string.Join(", ", clipped)})");

        if (bid)
        {
            // The host has just typed the bid: Space in that box starts the time, it is not typed.
            var box = Application.Current.Windows.Cast<Window>().SelectMany(Descendants<SvoyaIgra.Game.Views.Cockpit.SpecialPanel>).Where(p => p.IsVisible)
                .SelectMany(Descendants<TextBox>).First(t => t.IsVisible);
            box.Focus();
            PressKey(Key.Space, box);
        }
        else vm.SetReadyForAnswersCommand.Execute(null);
        await Step(800);
        Check(vm.QuestionTime.IsRunning && Views().Contains("QuestionTimerBars"), $"{name}: the player's time starts");
        Check(vm.SelectedPlayerIndex == green && vm.IsAvailableForScoreChange, $"{name}: the chosen player stays chosen");
        Check(vm.GameLog.Any(e => e.Text == $"{q.SpecialityType}: plays for {amount}" && e.PlayerName == vm.Players[green].Name), $"{name}: the log says who plays and for how much");

        var right = _questionsPlayed % 2 == 0;
        vm.ChangePlayerScoreCommand.Execute(right ? "+" : "-");
        await Step(800);
        _scoreChanges++;
        Check(vm.Players[green].Score == 5000 + (right ? amount : -amount), $"{name}: {(right ? "+" : "−")}{amount} for the player (score {vm.Players[green].Score})");
        Check(vm.Players.Where((_, i) => i != green).Select(p => p.Score).SequenceEqual(others), $"{name}: nobody else's score changes");
        var recorded = GameResultsStore.Load(Directory.GetFiles(ResultsFolder, $"*_{vm.SessionId}.json").Single()).Events.Last(e => e.Kind == ResultsEventKind.Score);
        Check(recorded.Player == green && recorded.Delta == (right ? amount : -amount) && recorded.Question?.Special == q.SpecialityType.ToString()
              && recorded.Question.Price == (bid ? q.Price : amount), $"{name}: recorded with its question (got {recorded.Delta} on {recorded.Question?.Topic} {recorded.Question?.Price})");
        if (!right)
            Check(vm.IsQuestion && vm.SelectedPlayerIndex == -1 && !vm.QuestionTime.IsRunning && !vm.IsAvailableForScoreChange,
                $"{name}: after a wrong answer the question waits to be closed, nobody else answers");
        _questionsPlayed++;
        if (vm.IsChoiceQuestionOpen) await ShowRightOption(vm, name);

        if (vm.IsQuestion) vm.CloseQuestionCommand.Execute(null);
        await Step(1200);
        Check(vm.GamePhase != (int)GamePhaseEnum.Question && !Views().Contains("SpecialPanel"), $"{name}: closes back to the round");
        Check(vm.SelectedPlayerIndex == -1, $"{name}: nobody stays chosen");
    }

    /// <summary>
    /// A question with options: a wrong one is struck out and the next in the queue answers; the right one lights up and the
    /// question stays open; when only the right one is left, it is shown and nobody gets it.
    /// </summary>
    private static async Task PlayOptions(GameViewModel vm, WebSocketClientProvider buzzer, Question q, bool lastOneLeft)
    {
        string[] options = lastOneLeft ? ["Нил", "Амазонка", "Волга"] : ["Нил", "Амазонка", "Волга", "Янцзы"];
        q.QuestionType = QuestionType.Choice;
        q.QuestionText = "Самая длинная река?\n" + string.Join("\n", options.Select((o, i) => $"{(char)('A' + i)}) {o}"));
        q.QuestionAnswer = "Амазонка";
        var name = $"Options '{q.TopicName}' {q.Price}";
        const int blue = (int)PlayerIndexEnum.Blue, red = (int)PlayerIndexEnum.Red;
        Log($"  opening {name}");
        vm.OpenQuestionCommand.Execute(q);
        await WaitFor(() => Views().Contains("OptionsQuestion"), $"{name}: the play screen shows the question with its options");
        await Step(300);
        var shown = Texts("OptionsQuestion");
        Check(options.All(shown.Contains) && shown.Contains("Самая длинная река?") && !shown.Any(t => t.Contains("A) ")), $"{name}: text at the left, options at the right (got {string.Join(" | ", shown)})");
        Check(CockpitHeaders().Intersect(TypeBlocks).SequenceEqual(["Options"]), $"{name}: only the Options block shows");
        vm.ChooseOption(1);
        Check(vm.ChoiceOptions.All(o => !o.IsStruck && !o.IsRevealed) && !vm.CanChooseOption, $"{name}: nothing to choose before somebody answers");

        var (blueBefore, redBefore) = (vm.Players[blue].Score, vm.Players[red].Score);
        vm.SetReadyForAnswersCommand.Execute(null);
        await Step(600);
        buzzer.Send("Blue");
        await Step(800);
        buzzer.Send("Red");
        await Step(800);
        Check(vm.SelectedPlayerIndex == blue && vm.CanChooseOption, $"{name}: Blue answers");
        var cockpit = Application.Current.Windows.Cast<Window>().First(w => w.GetType().Name == "CockpitWindow");
        SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-options.png"));
        var clipped = ClippedInCockpit();
        Check(clipped.Count == 0, $"{name}: every button and text fits (cut: {string.Join(", ", clipped)})");
        PressKey(Key.D3, cockpit); // C, wrong
        await Step(1000);
        _scoreChanges++;
        Check(vm.Players[blue].Score == blueBefore - q.Price && vm.ChoiceOptions[2].IsStruck && !vm.IsChoiceDecided, $"{name}: a wrong option is struck out and takes {q.Price}");
        Check(vm.SelectedPlayerIndex == red, $"{name}: then Red answers (got {vm.SelectedPlayer.Name})");
        vm.ChooseOption(2);
        Check(vm.Players[red].Score == redBefore, $"{name}: a struck option cannot be chosen again");

        vm.ChooseOption(lastOneLeft ? 0 : 1);
        await Step(800);
        _scoreChanges++;
        Check(vm.Players[red].Score == redBefore + (lastOneLeft ? -q.Price : q.Price), $"{name}: Red {(lastOneLeft ? "loses" : "gets")} {q.Price} (score {redBefore} -> {vm.Players[red].Score})");
        Check(vm.IsQuestion && vm.ChoiceOptions[1].IsRevealed && vm.SelectedPlayerIndex == -1 && !vm.QuestionTime.IsRunning, $"{name}: the right option lights up, the time stops, the question stays open");
        vm.SetReadyForAnswersCommand.Execute(null);
        buzzer.Send("Green");
        await Step(800);
        Check(vm.SelectedPlayerIndex == -1 && !vm.IsWaitingForButtons, $"{name}: nobody answers any more");
        vm.CloseQuestionCommand.Execute(null);
        _questionsPlayed++;
        await Step(1000);
        Check(vm.GamePhase != (int)GamePhaseEnum.Question && !vm.IsChoiceQuestionOpen && vm.Buttons.Queue.EndsWith("0;0;0;0"), $"{name}: closes back to the round, the queue is empty");
    }

    /// <summary>Clicks the button of the visible Cat / Auction panel with that command parameter: the bindings are checked too.</summary>
    private static void PressSpecialButton(Func<object?, bool> parameter)
    {
        var panel = Application.Current.Windows.Cast<Window>().SelectMany(Descendants<SvoyaIgra.Game.Views.Cockpit.SpecialPanel>).First(p => p.IsVisible);
        var button = Descendants<Button>(panel).First(b => parameter(b.CommandParameter));
        button.Command.Execute(button.CommandParameter);
    }

    /// <summary>A visible button with the given text inside a view.</summary>
    private static Button? FindButton(string view, string content)
    {
        Button? found = null;
        foreach (Window w in Application.Current.Windows) Walk(w, false);
        return found;

        void Walk(DependencyObject d, bool inView)
        {
            if (found != null || d is FrameworkElement { IsVisible: false }) return;
            inView |= d.GetType().Name == view;
            if (inView && d is Button { Content: string c } b && c == content) { found = b; return; }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i), inView);
        }
    }

    /// <summary>A key press on an element (as if it had the focus): the window's preview first, then the key itself if not handled.</summary>
    private static void PressKey(Key key, UIElement target)
    {
        // The real keyboard is the user's: Ctrl, Shift or Alt held there would make this another key for the cockpit.
        if (Keyboard.Modifiers != ModifierKeys.None)
        {
            Log($"  {Keyboard.Modifiers} is held on the keyboard: not for this key");
            Win32.ReleaseKeysForThisThread();
        }
        var window = Application.Current.Windows.Cast<Window>().First(w => w.GetType().Name == "CockpitWindow");
        var source = PresentationSource.FromVisual(window)!;
        var preview = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(preview);
        if (preview.Handled) return;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyUpEvent });
    }

    private static readonly string[] TypeBlocks = ["Options", "Picture series", "Music", "Video", "Answer", "Final round music"];

    /// <summary>Headers of the visible group boxes in the cockpit.</summary>
    private static List<string> CockpitHeaders()
    {
        var headers = new List<string>();
        Walk(Application.Current.Windows.Cast<Window>().First(w => w.GetType().Name == "CockpitWindow"));
        return headers;

        void Walk(DependencyObject d)
        {
            if (d is FrameworkElement { IsVisible: false }) return;
            if (d is GroupBox { Header: string h }) headers.Add(h);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
    }

    /// <summary>Visible buttons and texts of the cockpit that do not fit: cut by the middle column's right edge,
    /// or phase radios cut by the row's edge or hidden under the Back / Next buttons.</summary>
    private static List<string> ClippedInCockpit()
    {
        var window = Application.Current.Windows.Cast<Window>().First(w => w.GetType().Name == "CockpitWindow");
        var clipped = new List<string>();

        var middle = (ScrollViewer)window.FindName("MiddleColumn");
        foreach (var e in Visible(middle).Where(e => e is ButtonBase or TextBlock or Label))
            if (BoundsIn(e, middle).Right > middle.ViewportWidth + 1) clipped.Add(Describe(e));

        var phases = (FrameworkElement)window.FindName("GamePhases");
        var row = Visible(phases).ToList();
        var buttons = row.OfType<Button>().Select(b => BoundsIn(b, phases)).ToList();
        foreach (var radio in row.OfType<RadioButton>())
        {
            var r = BoundsIn(radio, phases);
            if (r.Right > phases.ActualWidth + 1 || r.Bottom > phases.ActualHeight + 1 || buttons.Any(b => b.IntersectsWith(r)))
                clipped.Add(Describe(radio));
        }
        return clipped;

        static Rect BoundsIn(FrameworkElement e, Visual ancestor) => e.TransformToAncestor(ancestor).TransformBounds(new Rect(e.RenderSize));

        static string Describe(FrameworkElement e) => e switch
        {
            ContentControl { Content: string s } => $"'{s}'",
            TextBlock t => $"'{t.Text}'",
            _ => e.GetType().Name,
        };

        static IEnumerable<FrameworkElement> Visible(DependencyObject d)
        {
            if (d is FrameworkElement { IsVisible: false } or ScrollBar) yield break; // a scroll bar sits outside the viewport by design
            if (d is FrameworkElement fe) yield return fe;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                foreach (var c in Visible(VisualTreeHelper.GetChild(d, i))) yield return c;
        }
    }

    /// <summary>Whether a visible text box in the cockpit is bound to the given view model property.</summary>
    private static bool CockpitTextBoxBoundTo(string path)
    {
        return Walk(Application.Current.Windows.Cast<Window>().First(w => w.GetType().Name == "CockpitWindow"));

        bool Walk(DependencyObject d)
        {
            if (d is FrameworkElement { IsVisible: false }) return false;
            if (d is TextBox box && System.Windows.Data.BindingOperations.GetBinding(box, TextBox.TextProperty)?.Path.Path == path) return true;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                if (Walk(VisualTreeHelper.GetChild(d, i))) return true;
            return false;
        }
    }

    /// <summary>What the cockpit shows in each phase: the board and lamps on a round, only the log on display phases.</summary>
    private static void CheckCockpitLayout(GameViewModel vm, GamePhaseEnum phase)
    {
        var views = Views();
        var headers = CockpitHeaders();
        Check(views.Contains("GameLogPanel"), $"{phase}: the game log is visible");
        var clipped = ClippedInCockpit();
        Check(clipped.Count == 0, $"{phase}: every button and text fits in the cockpit (cut: {string.Join(", ", clipped)})");
        Check(!CockpitTextBoxBoundTo("ButtonsMessageText"), $"{phase}: no raw button message in the cockpit");
        if (phase is GamePhaseEnum.FirstRound or GamePhaseEnum.SecondRound or GamePhaseEnum.ThirdRound)
        {
            Check(views.Contains("RoundBoard") && views.Contains("QueueLamps"), $"{phase}: board and queue lamps");
            Check(!headers.Intersect(TypeBlocks).Any(), $"{phase}: no question blocks on the board (got {string.Join(", ", headers.Intersect(TypeBlocks))})");
        }
        else if (phase == GamePhaseEnum.FinalRound)
        {
            Check(views.Contains("FinalStrikePanel") && !views.Contains("FinalBetsPanel") && !headers.Contains("Standard control"),
                $"final strike: the strike panel, no bets, no Standard control (got {string.Join(", ", headers)})");
            Check(!views.Contains("RoundBoard") && !views.Contains("QueueLamps"), "final strike: no board, no lamps");
            SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-cockpit-strike.png"));
        }
        else if (phase == GamePhaseEnum.Question && vm.IsFinalQuestionOpen)
        {
            Check(views.Contains("FinalBetsPanel") && !views.Contains("FinalStrikePanel") && headers.Contains("Final round music") && !headers.Contains("Standard control"),
                $"final: bets, final music, no Standard control (got {string.Join(", ", headers)})");
            Check(!views.Contains("RoundBoard") && !views.Contains("QueueLamps"), "final: no board, no lamps");
            SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-cockpit-final.png"));
        }
        else
        {
            Check(!views.Contains("RoundBoard") && !views.Contains("QueueLamps") && !views.Contains("FinalBetsPanel"),
                $"{phase}: display only, no board, lamps or bets");
        }
        if (phase == GamePhaseEnum.FirstRound) SaveScreenshot("CockpitWindow", Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-cockpit-board.png"));
    }

    private static readonly Dictionary<GamePhaseEnum, string> PhaseNames = new()
    {
        [GamePhaseEnum.GameIntro] = "Game Intro",
        [GamePhaseEnum.TopicsPreview] = "Topics preview",
        [GamePhaseEnum.FirstRoundIntro] = "1st round Intro",
        [GamePhaseEnum.FirstRound] = "1st round",
        [GamePhaseEnum.SecondRoundIntro] = "2nd round Intro",
        [GamePhaseEnum.SecondRound] = "2nd round",
        [GamePhaseEnum.ThirdRoundIntro] = "3rd round Intro",
        [GamePhaseEnum.ThirdRound] = "3rd round",
        [GamePhaseEnum.FinalRoundIntro] = "Final round Intro",
        [GamePhaseEnum.FinalRound] = "Final round",
        [GamePhaseEnum.Results] = "Results",
    };

    /// <summary>Content of the checked phase radio button in the cockpit, or null.</summary>
    private static string? CheckedPhaseRadio()
    {
        var window = Application.Current.Windows.Cast<Window>().First(w => w.GetType().Name == "CockpitWindow");
        return Find(window);

        static string? Find(DependencyObject d)
        {
            if (d is RadioButton { IsChecked: true, Content: string text } && PhaseNames.ContainsValue(text)) return text;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                if (Find(VisualTreeHelper.GetChild(d, i)) is { } hit) return hit;
            return null;
        }
    }

    private static string Views()
    {
        var names = new SortedSet<string>();
        foreach (Window w in Application.Current.Windows) Walk(w);
        return string.Join(",", names);

        void Walk(DependencyObject d)
        {
            if (d is FrameworkElement { IsVisible: false }) return;
            var t = d.GetType();
            if (t.Namespace?.StartsWith("SvoyaIgra.Game.Views") == true && d is not Window) names.Add(t.Name);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
    }

    /// <summary>Topic names in the visible topics preview, top to bottom, and how far the roll has moved.</summary>
    private static (List<string> Names, double Offset) TopicsRoll()
    {
        var names = new List<string>();
        var offset = double.NaN;
        foreach (Window w in Application.Current.Windows) Walk(w, false);
        return (names, offset);

        void Walk(DependencyObject d, bool inPreview)
        {
            if (d is FrameworkElement { IsVisible: false }) return;
            inPreview |= d.GetType().Name == "TopicsPreview";
            if (inPreview && d is ItemsControl { RenderTransform: TranslateTransform roll }) offset = roll.Y;
            if (inPreview && d is TextBlock text) names.Add(text.Text);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i), inPreview);
        }
    }

    /// <summary>Renders a window of the game to a PNG for a look by eye; logs where.</summary>
    private static void SaveScreenshot(string windowType, string path)
    {
        var window = Application.Current.Windows.Cast<Window>().FirstOrDefault(w => w.GetType().Name == windowType);
        if (window?.Content is not FrameworkElement content || content.ActualWidth < 1) return;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        try
        {
            using var file = File.Create(path);
            encoder.Save(file);
            Log($"screenshot: {path}");
        }
        catch (IOException e) { Log($"no screenshot, another part writes it: {e.Message}"); }
    }

    /// <summary>How many visible elements of type T are inside the visible view of the given name.</summary>
    /// <summary>How wide a view wants to be (unclipped) and how wide its window's content is.</summary>
    private static (double View, double Window) Widths(string windowType, string view)
    {
        var window = Application.Current.Windows.Cast<Window>().First(w => w.GetType().Name == windowType);
        var found = Find(window);
        found?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return (found?.DesiredSize.Width ?? 0, ((FrameworkElement)window.Content).ActualWidth);

        FrameworkElement? Find(DependencyObject d)
        {
            if (d is FrameworkElement f && d.GetType().Name == view) return f;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                if (Find(VisualTreeHelper.GetChild(d, i)) is { } hit) return hit;
            return null;
        }
    }

    /// <summary>Texts of the visible TextBlocks and OutlinedTextBlocks inside a visible view, in any window.</summary>
    private static List<string> Texts(string view)
    {
        var texts = new List<string>();
        foreach (Window w in Application.Current.Windows) Walk(w, false);
        return texts;

        void Walk(DependencyObject d, bool inView)
        {
            if (d is FrameworkElement { IsVisible: false }) return;
            inView |= d.GetType().Name == view;
            if (inView && d is TextBlock text) texts.Add(text.Text);
            if (inView && d is SvoyaIgra.Game.ViewModels.Helpers.OutlinedTextBlock outlined) texts.Add(outlined.Text); // names and scores of the players
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i), inView);
        }
    }

    private static int Visible<T>(string view) where T : DependencyObject
    {
        var count = 0;
        foreach (Window w in Application.Current.Windows) Walk(w, false);
        return count;

        void Walk(DependencyObject d, bool inView)
        {
            if (d is FrameworkElement { IsVisible: false }) return;
            inView |= d.GetType().Name == view;
            if (inView && d is T) count++;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i), inView);
        }
    }

    /// <summary>The player of the play screen for a role; null while it is closed.</summary>
    private static MediaElement? Player(MediaRole role) => App.ServiceProvider.GetRequiredService<PlayScreenMedia>().Element(role);

    private static void CheckMedia(MediaElement? element, string expectedFile, string what)
    {
        var source = element?.Source?.OriginalString;
        Check(source != null && Path.GetFileName(source) == expectedFile && File.Exists(source),
            $"{what}: {expectedFile} (got {source ?? "nothing"})");
    }

    private static WebSocketServerProvider StartButtonServer(string address)
    {
        var server = new WebSocketServerProvider(address);
        server.Received += message =>
        {
            var msg = JsonSerializer.Deserialize<Message>(message);
            if (msg?.Data == null) return;
            QueueOperator.ProcessMessage(msg.Data);
            server.Broadcast(QueueOperator.MakeWsMessage());
        };
        server.Start();
        return server;
    }

    /// <summary>
    /// Closes the game's MessageBoxes (recording their text as failures) so the run continues,
    /// and stops the run when nothing happens for too long.
    /// </summary>
    private static void StartWatchdog() => new Thread(() =>
    {
        while (true)
        {
            Thread.Sleep(2000);
            foreach (var (hwnd, text) in Win32.MessageBoxes())
            {
                Fail($"game showed a message box: {text}");
                Win32.Close(hwnd);
            }
            if (DateTime.Now - _lastProgress < _stuckAfter) continue;
            Console.WriteLine($"SMOKE STUCK: no progress for {_stuckAfter.TotalSeconds} s.");
            Failures.ForEach(f => Console.WriteLine($"  - {f}"));
            Environment.Exit(2);
        }
    }) { IsBackground = true }.Start();

    private static async Task Step(int ms) { await Task.Delay(ms); _lastProgress = DateTime.Now; }

    private static async Task WaitFor(Func<bool> condition, string what)
    {
        for (var i = 0; i < 60 && !condition(); i++) await Step(500);
        Check(condition(), what);
    }

    private static void Check(bool ok, string what)
    {
        _lastProgress = DateTime.Now;
        if (!ok) Fail(what);
    }

    private static void Fail(string what) { lock (Failures) Failures.Add(what); Log($"FAIL {what}"); }

    private static void Log(string s) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {s}");

    /// <summary>Mode: "" the whole game on a database, "offline-startup" or "offline-game" (Offline.cs).</summary>
    private sealed record Options(string Connection, string Provider, string Lang, string Mode = "", string? Package = null, string? ResultsOut = null,
        string Part = "", int Port = 81);

    private static Options? ParseArgs(string[] args)
    {
        string connection = DefaultConnection, provider = "SqlServer", lang = "ru";
        var allowAzure = false;
        var mode = "";
        string? package = null, resultsOut = null;
        var part = "";
        var port = 81;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--connection" when i + 1 < args.Length: connection = args[++i]; break;
                case "--provider" when i + 1 < args.Length: provider = args[++i]; break;
                case "--lang" when i + 1 < args.Length: lang = args[++i]; break;
                case "--allow-azure": allowAzure = true; break;
                case "--offline-startup": mode = "offline-startup"; break;
                case "--themes":
                    mode = "themes";
                    if (i + 1 < args.Length && args[i + 1] is "1" or "2") _part = args[++i];
                    break;
                case "--parallel": mode = "parallel"; break;
                case "--part" when i + 1 < args.Length && Part.All.Contains(args[i + 1]): part = args[++i]; break;
                case "--port" when i + 1 < args.Length: port = int.Parse(args[++i]); break;
                case "--offline-game" when i + 1 < args.Length: mode = "offline-game"; package = args[++i]; break;
                case "--results-out" when i + 1 < args.Length: resultsOut = args[++i]; break;
                case "--stuck-after" when i + 1 < args.Length: _stuckAfter = TimeSpan.FromSeconds(int.Parse(args[++i])); break;
                default:
                    Console.Error.WriteLine($"Unknown argument {args[i]}. Use --connection, --provider, --lang, --allow-azure, --stuck-after <seconds>, --offline-startup, --themes, --parallel, --part {string.Join('|', Part.All)}, --port.");
                    return null;
            }
        }
        if (connection.Contains("database.windows.net", StringComparison.OrdinalIgnoreCase) && !allowAzure)
        {
            Console.Error.WriteLine("Refusing to run against Azure SQL (the run creates a game session). Pass --allow-azure to override.");
            return null;
        }
        if (mode == "offline-game" && resultsOut == null)
        {
            Console.Error.WriteLine("--offline-game needs --results-out <file.sgresult>.");
            return null;
        }
        return new Options(connection, provider, lang, mode, package, resultsOut, part, port);
    }
}
