namespace SvoyaIgra.MultimediaProvider.Stores;

public enum MultimediaStoreProvider
{
    Local,
    S3,
}

public class MultimediaStoreOptions
{
    public MultimediaStoreProvider Provider { get; set; } = MultimediaStoreProvider.Local;

    /// <summary>Local: the store itself. S3: the local cache that WPF plays files from.</summary>
    public string RootPath { get; set; }

    public S3StoreOptions S3 { get; set; } = new();
}

/// <summary>
/// S3-compatible storage (MinIO or any other). Address and keys come from .env
/// (MultimediaStore__S3__ServiceUrl and so on), never from appsettings.json.
/// </summary>
public class S3StoreOptions
{
    public string? ServiceUrl { get; set; }
    public string? Bucket { get; set; }
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }
    public string Region { get; set; } = "us-east-1";
    /// <summary>Per request. The game waits on the UI thread only for media that were not prefetched.</summary>
    public int TimeoutSeconds { get; set; } = 5;
}
