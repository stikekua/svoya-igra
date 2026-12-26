using System.Collections.Concurrent;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.MultimediaProvider.Stores;

/// <summary>
/// Media in an S3 bucket (MinIO or any S3-compatible server), keys "&lt;id&gt;/Question|Answer/&lt;file&gt;"
/// with the Id in lower case. WPF plays files from disk, so every file goes through a local cache
/// (RootPath) with the same layout; a cached file carries the object's LastModified as its write time.
///
/// When the server cannot be reached, listing and reading fall back to the cache, so a game whose
/// media were prefetched keeps running.
/// </summary>
public sealed class S3MultimediaStore : IMultimediaStore, IDisposable
{
    private readonly IAmazonS3 _s3;       // listing and metadata: short timeout, the game may be waiting
    private readonly IAmazonS3 _transfer; // file bodies: a video over Wi-Fi takes longer
    private readonly string _bucket;
    private readonly string _cacheRoot;
    private readonly ConcurrentDictionary<string, IReadOnlyList<RemoteFile>> _index = new();

    private sealed record RemoteFile(MultimediaForEnum For, string Name, string Key, long Size, DateTime LastModifiedUtc);

    public S3MultimediaStore(MultimediaStoreOptions options)
    {
        _s3 = CreateClient(options.S3);
        _transfer = CreateClient(options.S3, TimeSpan.FromMinutes(10));
        _bucket = options.S3.Bucket ?? throw new ArgumentException("MultimediaStore:S3:Bucket is not set");
        _cacheRoot = options.RootPath;
        Directory.CreateDirectory(_cacheRoot);
    }

    public static IAmazonS3 CreateClient(S3StoreOptions options, TimeSpan? timeout = null)
    {
        var config = new AmazonS3Config
        {
            ServiceURL = options.ServiceUrl,
            ForcePathStyle = true, // MinIO: bucket in the path, not in the host name
            AuthenticationRegion = options.Region,
            // Older MinIO releases reject the CRC trailers newer SDKs add by default.
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            Timeout = timeout ?? TimeSpan.FromSeconds(options.TimeoutSeconds),
            MaxErrorRetry = 1,
        };
        return new AmazonS3Client(new BasicAWSCredentials(options.AccessKey, options.SecretKey), config);
    }

    public Stream GetMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName)
    {
        var path = GetMultimediaPath(multimediaId, multimediaFor, fileName);
        return path == null ? null! : File.OpenRead(path);
    }

    public string? GetMultimediaPath(string multimediaId, MultimediaForEnum multimediaFor, string fileName)
    {
        var id = MultimediaIds.Normalize(multimediaId);
        var path = CachePath(id, multimediaFor, fileName);
        _index.TryGetValue(id, out var files);
        var remote = files?.FirstOrDefault(f => f.For == multimediaFor && f.Name == fileName);
        if (File.Exists(path) && (remote == null || IsCurrent(path, remote))) return path;

        try
        {
            remote ??= Run(ct => HeadAsync(id, multimediaFor, fileName, ct));
            if (remote == null) return null;
            Run(ct => DownloadAsync(remote, path, ct));
            return path;
        }
        catch (Exception) when (File.Exists(path))
        {
            return path; // server unreachable: an older cached copy beats nothing
        }
        catch (Exception)
        {
            return null;
        }
    }

    public string CreateMultimedia()
    {
        var id = Guid.NewGuid().ToString();
        Directory.CreateDirectory(CacheFolder(id, MultimediaForEnum.Question));
        Directory.CreateDirectory(CacheFolder(id, MultimediaForEnum.Answer));
        return id;
    }

    public async Task SaveMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName, Stream fileStream)
    {
        var id = MultimediaIds.Normalize(multimediaId);
        var path = CachePath(id, multimediaFor, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".part";
        await using (var file = new FileStream(temp, FileMode.Create))
        {
            await fileStream.CopyToAsync(file);
        }
        File.Move(temp, path, overwrite: true);
        await UploadAsync(id, multimediaFor, fileName, path, CancellationToken.None);
    }

    public IEnumerable<(MultimediaForEnum, string)> ListMultimedia(string multimediaId)
    {
        var id = MultimediaIds.Normalize(multimediaId);
        try
        {
            // After a prefetch the game lists from memory and never waits for the server mid-question.
            var files = _index.TryGetValue(id, out var known) ? known : Run(ct => ListRemoteAsync(id, ct));
            return files.Select(f => (f.For, f.Name)).ToList();
        }
        catch (Exception)
        {
            return ListCache(id);
        }
    }

    public async Task<IReadOnlyList<(MultimediaForEnum For, string Name)>> ListAsync(string multimediaId, CancellationToken cancellationToken = default) =>
        (await ListRemoteAsync(MultimediaIds.Normalize(multimediaId), cancellationToken)).Select(f => (f.For, f.Name)).ToList();

    public async Task<string?> FetchAsync(string multimediaId, MultimediaForEnum multimediaFor, string fileName, CancellationToken cancellationToken = default)
    {
        var id = MultimediaIds.Normalize(multimediaId);
        var path = CachePath(id, multimediaFor, fileName);
        if ((await ListRemoteAsync(id, cancellationToken)).FirstOrDefault(f => f.For == multimediaFor && f.Name == fileName) is not { } remote) return null;
        if (!File.Exists(path) || !IsCurrent(path, remote)) await DownloadAsync(remote, path, cancellationToken);
        return path;
    }

    public async Task<IReadOnlyList<StoredFolder>> ListFoldersAsync(CancellationToken cancellationToken = default)
    {
        var files = new List<(string Id, RemoteFile File)>();
        var request = new ListObjectsV2Request { BucketName = _bucket };
        ListObjectsV2Response response;
        do
        {
            response = await _s3.ListObjectsV2Async(request, cancellationToken);
            foreach (var o in response.S3Objects ?? [])
                if (o.Key.Split('/') is [var id, var place, { Length: > 0 } name] && Guid.TryParse(id, out _) && Enum.TryParse<MultimediaForEnum>(place, true, out var multimediaFor))
                    files.Add((id, new RemoteFile(multimediaFor, name, o.Key, o.Size ?? 0, o.LastModified?.ToUniversalTime() ?? DateTime.MinValue)));
            request.ContinuationToken = response.NextContinuationToken;
        } while (response.IsTruncated == true);
        return files.GroupBy(f => f.Id, f => f.File).Select(g => new StoredFolder(g.Key.ToLowerInvariant(),
            g.OrderBy(f => f.For).ThenBy(f => f.Name, StringComparer.Ordinal).Select(f => (f.For, f.Name)).ToList(), g.Sum(f => f.Size), g.Max(f => f.LastModifiedUtc))).ToList();
    }

    public async Task DeleteAsync(string multimediaId, CancellationToken cancellationToken = default)
    {
        var id = MultimediaIds.Checked(multimediaId);
        foreach (var file in await ListRemoteAsync(id, cancellationToken)) await _s3.DeleteObjectAsync(_bucket, file.Key, cancellationToken);
        _index.TryRemove(id, out _);
        var cached = Path.Combine(_cacheRoot, id);
        if (Directory.Exists(cached)) Directory.Delete(cached, recursive: true);
    }

    public string? GetFolderPath(string multimediaId) => Path.Combine(_cacheRoot, MultimediaIds.Normalize(multimediaId));

    public string[] GetMultimedias()
    {
        var cached = Directory.GetDirectories(_cacheRoot).Select(d => Path.GetFileName(d).ToLowerInvariant());
        try
        {
            return Run(ListIdsAsync).Union(cached).Order().ToArray();
        }
        catch (Exception)
        {
            return cached.Order().ToArray();
        }
    }

    public async Task<PrefetchReport> PrefetchAsync(IEnumerable<string> multimediaIds, CancellationToken cancellationToken = default)
    {
        var ids = multimediaIds.Where(i => !MultimediaIds.IsEmpty(i)).Select(MultimediaIds.Normalize).Distinct().ToList();
        var files = 0;
        var downloaded = 0;
        var empty = new ConcurrentBag<string>();
        var failed = new ConcurrentBag<string>();

        await Parallel.ForEachAsync(ids, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken }, async (id, ct) =>
        {
            try
            {
                var remote = await ListRemoteAsync(id, ct);
                if (!remote.Any(f => f.For == MultimediaForEnum.Question)) empty.Add(id);
                foreach (var file in remote)
                {
                    var path = CachePath(id, file.For, file.Name);
                    if (!File.Exists(path) || !IsCurrent(path, file))
                    {
                        await DownloadAsync(file, path, ct);
                        Interlocked.Increment(ref downloaded);
                    }
                    Interlocked.Increment(ref files);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                failed.Add($"{id}: {e.Message}");
            }
        });

        return new PrefetchReport(files, downloaded, empty.Order().ToList(), failed.Order().ToList());
    }

    public async Task<int> UploadFolderAsync(string multimediaId, CancellationToken cancellationToken = default)
    {
        var id = MultimediaIds.Normalize(multimediaId);
        var remote = await ListRemoteAsync(id, cancellationToken);
        var uploaded = 0;
        foreach (var multimediaFor in Enum.GetValues<MultimediaForEnum>())
        {
            var folder = CacheFolder(id, multimediaFor);
            if (!Directory.Exists(folder)) continue;
            foreach (var path in Directory.GetFiles(folder).Where(p => !p.EndsWith(".part")))
            {
                var name = Path.GetFileName(path);
                var current = remote.FirstOrDefault(f => f.For == multimediaFor && f.Name == name);
                var local = new FileInfo(path);
                if (current != null && current.Size == local.Length && local.LastWriteTimeUtc <= current.LastModifiedUtc)
                    continue;
                await UploadAsync(id, multimediaFor, name, path, cancellationToken);
                uploaded++;
            }
        }
        return uploaded;
    }

    public void Dispose()
    {
        _s3.Dispose();
        _transfer.Dispose();
    }

    private static string Key(string id, MultimediaForEnum multimediaFor, string fileName) => $"{id}/{multimediaFor}/{fileName}";

    private string CacheFolder(string id, MultimediaForEnum multimediaFor) => Path.Combine(_cacheRoot, id, multimediaFor.ToString());

    private string CachePath(string id, MultimediaForEnum multimediaFor, string fileName)
    {
        if (fileName.IndexOfAny(['/', '\\']) >= 0 || fileName is "." or "..")
            throw new ArgumentException($"Bad media file name '{fileName}'");
        return Path.Combine(CacheFolder(id, multimediaFor), fileName);
    }

    private static bool IsCurrent(string path, RemoteFile remote)
    {
        var local = new FileInfo(path);
        // Exact: the cached copy was stamped with this very time when it was downloaded or uploaded.
        return local.Length == remote.Size && local.LastWriteTimeUtc == remote.LastModifiedUtc;
    }

    private List<(MultimediaForEnum, string)> ListCache(string id) =>
        Enum.GetValues<MultimediaForEnum>()
            .Where(f => Directory.Exists(CacheFolder(id, f)))
            .SelectMany(f => Directory.GetFiles(CacheFolder(id, f)).Where(p => !p.EndsWith(".part")).Select(p => (f, Path.GetFileName(p))))
            .ToList();

    private async Task<IReadOnlyList<RemoteFile>> ListRemoteAsync(string id, CancellationToken ct)
    {
        var files = new List<RemoteFile>();
        var request = new ListObjectsV2Request { BucketName = _bucket, Prefix = id + "/" };
        ListObjectsV2Response response;
        do
        {
            response = await _s3.ListObjectsV2Async(request, ct);
            foreach (var o in response.S3Objects ?? [])
            {
                // Only "<id>/<Question|Answer>/<file>"; anything deeper or else is not media.
                var parts = o.Key.Split('/');
                if (parts.Length == 3 && parts[2].Length > 0 && Enum.TryParse<MultimediaForEnum>(parts[1], true, out var multimediaFor))
                    files.Add(new RemoteFile(multimediaFor, parts[2], o.Key, o.Size ?? 0, o.LastModified?.ToUniversalTime() ?? DateTime.MinValue));
            }
            request.ContinuationToken = response.NextContinuationToken;
        } while (response.IsTruncated == true);

        var ordered = files.OrderBy(f => f.For).ThenBy(f => f.Name, StringComparer.Ordinal).ToList();
        _index[id] = ordered;
        return ordered;
    }

    private async Task<string[]> ListIdsAsync(CancellationToken ct)
    {
        var ids = new List<string>();
        var request = new ListObjectsV2Request { BucketName = _bucket, Delimiter = "/" };
        ListObjectsV2Response response;
        do
        {
            response = await _s3.ListObjectsV2Async(request, ct);
            ids.AddRange((response.CommonPrefixes ?? []).Select(p => p.TrimEnd('/')));
            request.ContinuationToken = response.NextContinuationToken;
        } while (response.IsTruncated == true);
        return ids.ToArray();
    }

    private async Task<RemoteFile?> HeadAsync(string id, MultimediaForEnum multimediaFor, string fileName, CancellationToken ct)
    {
        var key = Key(id, multimediaFor, fileName);
        try
        {
            var head = await _s3.GetObjectMetadataAsync(_bucket, key, ct);
            return new RemoteFile(multimediaFor, fileName, key, head.ContentLength, head.LastModified?.ToUniversalTime() ?? DateTime.MinValue);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private async Task DownloadAsync(RemoteFile remote, string path, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Guid.NewGuid():N}.part"; // parallel prefetches never share a temp file
        try
        {
            using (var response = await _transfer.GetObjectAsync(_bucket, remote.Key, ct))
            await using (var file = new FileStream(temp, FileMode.CreateNew))
            {
                await response.ResponseStream.CopyToAsync(file, ct);
            }
            File.SetLastWriteTimeUtc(temp, remote.LastModifiedUtc);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private async Task UploadAsync(string id, MultimediaForEnum multimediaFor, string fileName, string path, CancellationToken ct)
    {
        var key = Key(id, multimediaFor, fileName);
        await _transfer.PutObjectAsync(new PutObjectRequest { BucketName = _bucket, Key = key, FilePath = path }, ct);
        // Stamp the cached copy with the server's time so it counts as current.
        var head = await _s3.GetObjectMetadataAsync(_bucket, key, ct);
        if (head.LastModified is { } modified) File.SetLastWriteTimeUtc(path, modified.ToUniversalTime());
        _index.TryRemove(id, out _);
    }

    // WPF calls the store synchronously on the UI thread; running the SDK on the thread pool keeps
    // its continuations off the dispatcher, so waiting here cannot deadlock.
    private static T Run<T>(Func<CancellationToken, Task<T>> action) => Task.Run(() => action(CancellationToken.None)).GetAwaiter().GetResult();

    private static void Run(Func<CancellationToken, Task> action) => Task.Run(() => action(CancellationToken.None)).GetAwaiter().GetResult();
}
