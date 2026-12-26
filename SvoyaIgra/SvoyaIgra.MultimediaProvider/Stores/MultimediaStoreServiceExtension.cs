using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using SvoyaIgra.MultimediaProvider.Services;

namespace SvoyaIgra.MultimediaProvider.Stores;

public static class MultimediaStoreServiceExtension
{
    /// <summary>
    /// Registers the store chosen by MultimediaStore:Provider (Local by default, or S3).
    /// </summary>
    public static IServiceCollection AddMultimediaStore(this IServiceCollection services, IConfiguration config)
    {
        var section = config.GetSection("MultimediaStore");
        var options = section.Get<MultimediaStoreOptions>()
            ?? throw new InvalidOperationException("The MultimediaStore section is missing from appsettings.json");
        if (string.IsNullOrWhiteSpace(options.RootPath))
            throw new InvalidOperationException("MultimediaStore:RootPath is not set");
        services.Configure<MultimediaStoreOptions>(section);
        Directory.CreateDirectory(options.RootPath);

        switch (options.Provider)
        {
            case MultimediaStoreProvider.Local:
                services.AddSingleton<IFileProvider>(new PhysicalFileProvider(options.RootPath));
                services.AddSingleton<IMultimediaStore, MultimediaStore>();
                break;
            case MultimediaStoreProvider.S3:
                CheckS3(options, "MultimediaStore");
                services.AddSingleton<IMultimediaStore>(new S3MultimediaStore(options));
                break;
            default:
                throw new InvalidOperationException($"Unknown MultimediaStore:Provider '{options.Provider}'");
        }
        services.AddSingleton<QuestionMedia>();
        return services;
    }

    /// <summary>Another store with the same settings in a section of its own, for example that of the Telegram bot; null: the section is not there.</summary>
    public static IMultimediaStore? CreateStore(IConfiguration config, string section)
    {
        var options = config.GetSection(section).Get<MultimediaStoreOptions>();
        if (options == null || string.IsNullOrWhiteSpace(options.RootPath)) return null;
        if (options.Provider == MultimediaStoreProvider.Local) return new MultimediaStore(new PhysicalFileProvider(options.RootPath), Options.Create(options));
        CheckS3(options, section);
        return new S3MultimediaStore(options);
    }

    private static void CheckS3(MultimediaStoreOptions options, string section)
    {
        var missing = new[]
        {
            (nameof(S3StoreOptions.ServiceUrl), options.S3.ServiceUrl),
            (nameof(S3StoreOptions.Bucket), options.S3.Bucket),
            (nameof(S3StoreOptions.AccessKey), options.S3.AccessKey),
            (nameof(S3StoreOptions.SecretKey), options.S3.SecretKey),
        }.Where(o => string.IsNullOrWhiteSpace(o.Item2)).Select(o => $"{section}__S3__{o.Item1}").ToList();
        if (missing.Count > 0) throw new InvalidOperationException($"{section}:Provider is S3 but {string.Join(", ", missing)} is not set (.env)");
    }
}
