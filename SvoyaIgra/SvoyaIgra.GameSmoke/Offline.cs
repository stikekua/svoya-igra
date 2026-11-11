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

namespace SvoyaIgra.GameSmoke;

public static partial class Program
{
    private static readonly string OfflineRoot = Path.Combine(Path.GetTempPath(), $"svoyaigra-smoke-offline-{Guid.NewGuid():N}");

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
