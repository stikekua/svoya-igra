using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Game.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.WebSocketProvider.Client;
using System;

namespace SvoyaIgra.Game;

static class DiConfiguration
{
    public static IServiceCollection AddDiRegistration(this IServiceCollection services, IConfiguration config)
    {

        services.AddScoped<IMultimediaService, MultimediaService>();
        services.AddMultimediaStore(config);
        services.AddSingleton<GameResultsRecorder>();
        services.AddSingleton<PlayScreenThemeService>();
        services.AddSingleton<HostMessages>();
        services.AddSingleton<IGameWindows, GameWindows>();
        services.AddSingleton<Func<string, IWebSocketClient>>(address => new WebSocketClientProvider(address));
        services.AddSingleton<PlayScreenMedia>();
        services.AddSingleton<IPlayScreenMedia>(s => s.GetRequiredService<PlayScreenMedia>());
        services.AddSingleton<IHostMessages>(s => s.GetRequiredService<HostMessages>());
        return services;
    }
}