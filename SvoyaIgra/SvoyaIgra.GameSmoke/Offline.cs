// Offline modes of the smoke: the Game as it runs on an away PC, with no database at all.
//
//   --offline-startup                 the Game starts in offline mode; any database access fails the run
using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Dal.Offline;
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
        setup.SetupStep = QuestionsSetupViewModel.BoardStep;
        setup.Confirm = _ => true;
        setup.FillRandomCommand.Execute(false);
        await Step(3000);
        setup.SetupStep = QuestionsSetupViewModel.CheckStep;
        await setup.RefreshChecksAsync();
        Check(setup.ExportPackageCommand.CanExecute(null), $"away: Export package is on for a checked board ({setup.SetupMessage})");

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
        Check(!setup.LoadIntoGameCommand.CanExecute(null) && !setup.ExportPackageCommand.CanExecute(null) && setup.CancelAwayCommand.CanExecute(null),
            "away: at home no Load into game and no new export, only Cancel away");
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
        if (!UseGameBin()) return 3;
        StartWatchdog();

        App app;
        try
        {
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
            Fail($"unhandled {e.Exception.GetType().Name}: {e.Exception.Message}");
            e.Handled = true;
        };
        app.Startup += (_, _) => app.Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await Task.Delay(1500);
                await OfflineStartup();
            }
            catch (Exception ex) { Fail($"offline smoke crashed: {ex}"); }
            app.Shutdown();
        });
        app.Run();
        try { Directory.Delete(OfflineRoot, recursive: true); } catch (IOException) { }
        return Report();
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
