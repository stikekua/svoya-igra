using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.ImportCSV.Services;
using SvoyaIgra.TestClient.Actions;

namespace SvoyaIgra.TestClient;

static class DiConfiguration
{
    public static IServiceCollection AddDiRegistration(this IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<IImportService, ImportService>();
        services.AddTransient<IAuthorActions, AuthorActions>();
        services.AddTransient<ITopicActions, TopicActions>();
        services.AddTransient<IQuestionActions, QuestionActions>();
        services.AddTransient<IImportActions, ImportActions>();
        return services;
    }
}