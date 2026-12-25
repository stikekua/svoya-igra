using Amazon.S3;
using Amazon.S3.Model;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using SvoyaIgra.MultimediaProvider.Stores;

namespace SvoyaIgra.Tests.Infrastructure;

/// <summary>
/// A bucket of its own and an empty local cache folder, both removed afterwards. The S3 server is a
/// container shared by the whole test run (needs Docker): Versity S3 Gateway, the same image as
/// docker/s3-dev, because open-source MinIO no longer ships images.
/// </summary>
public sealed class TestS3 : IAsyncLifetime
{
    private const string AccessKey = "svoyaigra-tests";
    private static readonly string SecretKey = Guid.NewGuid().ToString("N");

    private static readonly Lazy<Task<IContainer>> Container = new(async () =>
    {
        var container = new ContainerBuilder("versity/versitygw:v1.9.0")
            .WithCommand("posix", "/tmp")
            .WithEnvironment("ROOT_ACCESS_KEY", AccessKey)
            .WithEnvironment("ROOT_SECRET_KEY", SecretKey)
            .WithPortBinding(7070, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("listening on"))
            .Build();
        await container.StartAsync();
        return container;
    });

    public string Bucket { get; } = $"svoyaigra-tests-{Guid.NewGuid():N}"[..32];

    public string CacheRoot { get; } = Path.Combine(Path.GetTempPath(), $"svoyaigra-tests-{Guid.NewGuid():N}");

    public MultimediaStoreOptions Options { get; private set; } = null!;

    /// <summary>A client of the test bucket, for arranging and checking objects behind the store's back.</summary>
    public IAmazonS3 Client { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var container = await Container.Value;
        Options = new MultimediaStoreOptions
        {
            Provider = MultimediaStoreProvider.S3,
            RootPath = CacheRoot,
            S3 = new S3StoreOptions
            {
                ServiceUrl = $"http://{container.Hostname}:{container.GetMappedPublicPort(7070)}",
                Bucket = Bucket,
                AccessKey = AccessKey,
                SecretKey = SecretKey,
            },
        };
        Client = S3MultimediaStore.CreateClient(Options.S3);
        await Client.PutBucketAsync(new PutBucketRequest { BucketName = Bucket });
    }

    public S3MultimediaStore CreateStore() => new(Options);

    /// <summary>The same cache, but the server cannot be reached.</summary>
    public S3MultimediaStore CreateOfflineStore() => new(new MultimediaStoreOptions
    {
        Provider = MultimediaStoreProvider.S3,
        RootPath = CacheRoot,
        S3 = new S3StoreOptions { ServiceUrl = "http://127.0.0.1:1", Bucket = Bucket, AccessKey = AccessKey, SecretKey = SecretKey, TimeoutSeconds = 2 },
    });

    public async Task PutAsync(string key, string content) =>
        await Client.PutObjectAsync(new PutObjectRequest { BucketName = Bucket, Key = key, ContentBody = content });

    public async ValueTask DisposeAsync()
    {
        var objects = await Client.ListObjectsV2Async(new ListObjectsV2Request { BucketName = Bucket });
        foreach (var o in objects.S3Objects ?? []) await Client.DeleteObjectAsync(Bucket, o.Key);
        await Client.DeleteBucketAsync(Bucket);
        Client.Dispose();
        if (Directory.Exists(CacheRoot)) Directory.Delete(CacheRoot, recursive: true);
    }
}
