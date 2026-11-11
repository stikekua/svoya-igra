using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Dal.Services;

namespace SvoyaIgra.Dal.Offline;

public static class OfflineConfiguration
{
    /// <summary>
    /// The Game on an away PC: no database (no context factory, no bank services); the session service works on the
    /// packages unpacked into <see cref="OfflineOptions.Folder"/> and their away journals.
    /// </summary>
    public static IServiceCollection AddOfflineGame(this IServiceCollection services, OfflineOptions options)
    {
        services.AddSingleton(options);
        services.AddSingleton<OfflineGames>();
        services.AddSingleton<ISessionSetupService, OfflineSessionSetupService>();
        return services;
    }
}
