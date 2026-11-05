using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.ImportCSV.Services;
using SvoyaIgra.TestClient.Actions;
using SvoyaIgra.Dal;

namespace SvoyaIgra.TestClient;

class Program
{
    private static IConfiguration _config;
    private static IServiceProvider _serviceProvider;

    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == CopyDbCommand.Name) return CopyDbCommand.Run(args[1..]);
        if (args.Length > 0 && args[0] == UploadMediaCommand.Name) return UploadMediaCommand.Run(args[1..]);

        Ui.Write("Hello!");

        DotNetEnv.Env.NoClobber().TraversePath().Load(); // real environment variables win over .env
        var builder = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", false, true)
            .AddEnvironmentVariables();
        _config = builder.Build();
        var serviceCollection = new ServiceCollection();

        serviceCollection.AddSvoyaIgraDb(_config);

        serviceCollection.AddDiRegistration(_config);
        serviceCollection.AddSingleton(_config);
        _serviceProvider = serviceCollection.BuildServiceProvider();
        
        do
        {
            var index = Menu();
            switch (index)
            {
                case 0:
                    return 0;
                case 1:
                    var authorActions = _serviceProvider.GetService<IAuthorActions>();
                    authorActions.PerformAuthorAction();
                    break;
                case 2:
                    var topicActions = _serviceProvider.GetService<ITopicActions>();
                    topicActions.PerformTopicAction();
                    break;
                case 3:
                    var questionActions = _serviceProvider.GetService<IQuestionActions>();
                    questionActions.PerformQuestionAction();
                    break;
                case 4:
                    var importActions = _serviceProvider.GetService<IImportActions>();
                    importActions.PerformImportAction();
                    break;
                default:
                    continue;
            }
        } while (true);
        
    }

    private static int Menu()
    {
        Ui.Clear();
        Ui.Write("Select action:");
        Ui.Write("  1. Author");
        Ui.Write("  2. Topic");
        Ui.Write("  3. Question");
        Ui.Write("  4. Import");
        Ui.Write("  0. <- EXIT");
        return Ui.Choice(4);
    }
}

