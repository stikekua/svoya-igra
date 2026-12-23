
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Game.Services;
using SvoyaIgra.MultimediaProvider.Stores;

namespace SvoyaIgra.Game;

static class OptionsConfiguration
{
    public static IServiceCollection ConfigureAppOptions(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<MultimediaStoreOptions>(config.GetSection("MultimediaStore"));
        services.Configure<GameResultsOptions>(config.GetSection("GameResults"));
        services.Configure<PlayScreenThemeOptions>(config.GetSection("Theme"));
        return services;
    }
}