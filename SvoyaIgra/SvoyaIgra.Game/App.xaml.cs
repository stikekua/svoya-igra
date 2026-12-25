using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SvoyaIgra.Dal;
using SvoyaIgra.Dal.Offline;
using SvoyaIgra.Game.ViewModels;
using SvoyaIgra.Game.Views;
using SvoyaIgra.Game.Views.Questions;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace SvoyaIgra.Game
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private static IConfiguration _config;

        public static IServiceProvider ServiceProvider { get; private set; }

        private readonly IHost host;

        public App()
        {
            DotNetEnv.Env.NoClobber().TraversePath().Load(); // real environment variables win over .env
            var builder = new ConfigurationBuilder()
                .SetBasePath(Directory.GetCurrentDirectory())
                .AddJsonFile("appsettings.json", false, true)
                .AddEnvironmentVariables();
            _config = builder.Build();

            // Offline (an away game, Offline:Enabled): no database at all, and the media are the package's local files.
            var offline = _config.GetSection(OfflineOptions.Section).Get<OfflineOptions>() ?? new OfflineOptions();
            if (offline.Enabled)
                _config = new ConfigurationBuilder()
                    .AddConfiguration(_config)
                    .AddInMemoryCollection(new Dictionary<string, string> { ["MultimediaStore:Provider"] = "Local" })
                    .Build();

            host = Host.CreateDefaultBuilder().ConfigureServices((hostContext, services) =>
            {
                if (offline.Enabled) services.AddOfflineGame(offline);
                else
                {
                    services.AddSvoyaIgraDb(_config);
                    services.AddSingleton<Services.AwayExporter>();
                }

                services.ConfigureAppOptions(_config);
                services.AddDiRegistration(_config);

                // Register all ViewModels.
                services.AddSingleton<ButtonsViewModel>();
                services.AddSingleton(TimeProvider.System);
                services.AddSingleton<GameViewModel>();
                services.AddSingleton<QuestionsSetupViewModel>();
                services.AddSingleton<ThemeViewModel>();

                // Register all the Windows of the applications.
                services.AddTransient<CockpitWindow>();
                services.AddTransient<PlayScreenWindow>();
                services.AddTransient<QuestionsSetupWindow>();

            }).Build();

            ServiceProvider = host.Services;
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            await host.StartAsync();

            // A command, a timer or an async void that fails: the host sees it, the game goes on. Before there is a window it still ends the start.
            DispatcherUnhandledException += (_, args) =>
            {
                if (MainWindow is not { IsVisible: true }) return;
                ServiceProvider.GetRequiredService<Services.IHostMessages>().Error(null, args.Exception);
                args.Handled = true;
            };
            Views.PlayScreen.ThemeResources.AddFallback(this);
            var window = ServiceProvider.GetRequiredService<CockpitWindow>();
            window.Show();

            base.OnStartup(e);
        }
        protected override async void OnExit(ExitEventArgs e)
        {
            await host.StopAsync();
            base.OnExit(e);
        }
    }
}
