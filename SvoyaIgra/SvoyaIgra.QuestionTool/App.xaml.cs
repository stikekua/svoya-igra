using System.IO;
using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SvoyaIgra.Agents;
using SvoyaIgra.Dal;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;

namespace SvoyaIgra.QuestionTool
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        public static IServiceProvider ServiceProvider { get; private set; } = null!;

        private IHost? _host;

        // Not in the constructor: the tests take only the resources of the App and want no configuration.
        private static IHost CreateHost()
        {
            DotNetEnv.Env.NoClobber().TraversePath().Load(); // real environment variables win over .env
            var config = new ConfigurationBuilder()
                .SetBasePath(Directory.GetCurrentDirectory())
                .AddJsonFile("appsettings.json", false, true)
                .AddEnvironmentVariables()
                .Build();

            return Host.CreateDefaultBuilder().ConfigureServices((_, services) =>
            {
                services.AddSvoyaIgraDb(config);
                services.AddSubmissions(config);
                services.AddSingleton(_ => CreateBotMedia(config));

                services.ConfigureAppOptions(config);
                services.AddDiRegistration(config);

                services.AddSingleton<Navigator>();
                services.AddSingleton<INavigator>(p => p.GetRequiredService<Navigator>());
                services.AddSingleton<BankState>();
                services.AddSingleton(p => new DraftMedia(p.GetRequiredService<IMultimediaStore>()));
                services.AddSingleton<SetImporter>();
                services.AddSingleton<SetExporter>();
                services.AddSingleton(new GameThemes(config["Theme:Path"] ?? @"C:\SvoyaIgra\playscreen-theme.json"));
                services.AddSingleton<ErrorStripViewModel>();
                services.AddSingleton<IToolDialogs, ToolDialogs>();
                services.AddSingleton(p => new StoreKind(p.GetRequiredService<IOptions<MultimediaStoreOptions>>().Value.Provider == MultimediaStoreProvider.S3));

                services.AddSingleton(new BuilderSettings(config["GameBuilder:Path"] is { Length: > 0 } builder ? builder : BuilderSettings.DefaultPath));

                services.AddSingleton<IUiThread>(new UiThread(Current.Dispatcher));
                services.AddSingleton<IAgentBank, AgentBank>();
                services.AddSingleton<SubmissionReader>();
                services.AddSingleton(new AdviceStore(config["Agents:AdvicePath"] is { Length: > 0 } advice ? advice : AdviceStore.DefaultPath));
                services.AddSingleton<ISourceChecker>(_ => new SourceChecker());
                services.AddSingleton<IAgentReview, SubmissionReview>();
                services.AddSingleton(new AgentSettingsStore(config["Agents:Path"] is { Length: > 0 } path ? path : AgentSettingsStore.DefaultPath));
                services.AddSingleton(new AgentPort(config.GetValue("Agents:Port", AgentPort.Default)));

                // Register all ViewModels.
                services.AddSingleton<MainViewModel>();
                services.AddSingleton<SummaryViewModel>();
                services.AddSingleton<QuestionsViewModel>();
                services.AddSingleton<QuestionCardViewModel>();
                services.AddSingleton<QuestionEditViewModel>();
                services.AddSingleton<TopicsViewModel>();
                services.AddSingleton<AuthorsViewModel>();
                services.AddSingleton<ImportViewModel>();
                services.AddSingleton<MediaViewModel>();
                services.AddSingleton<SubmissionsViewModel>();
                services.AddSingleton<AgentsViewModel>();
                services.AddSingleton<GamesViewModel>();

                // Register all the Windows of the applications.
                services.AddTransient<MainWindow>();
            }).Build();
        }

        /// <summary>Only one screen needs them: a mistake in their settings is said there and does not stop the program.</summary>
        private static BotMedia CreateBotMedia(IConfiguration config)
        {
            try
            {
                return MultimediaStoreServiceExtension.CreateStore(config, "SibotMedia") is { } store ? new BotMedia(store)
                    : new BotMedia(null, "медиа бота не настроены (SibotMedia в .env)");
            }
            catch (Exception e)
            {
                return new BotMedia(null, $"медиа бота настроены неверно: {e.Message}");
            }
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            _host = CreateHost();
            ServiceProvider = _host.Services;
            _ = Task.Run(ServiceProvider.GetRequiredService<DraftMedia>().Sweep);
            await _host.StartAsync();

            var main = ServiceProvider.GetRequiredService<MainViewModel>();
            ServiceProvider.GetRequiredService<MainWindow>().Show();
            // Before the window is there an error ends the program, as a wrong configuration should.
            DispatcherUnhandledException += (_, args) =>
            {
                main.Errors.Show(args.Exception);
                args.Handled = true;
            };
            await main.Current.View.OpenAsync();
            await ServiceProvider.GetRequiredService<AgentsViewModel>().ResumeAsync();
        }

        protected override async void OnExit(ExitEventArgs e)
        {
            _host?.Services.GetRequiredService<DraftMedia>().Dispose();
            if (_host != null) await _host.StopAsync();
            base.OnExit(e);
        }
    }
}
