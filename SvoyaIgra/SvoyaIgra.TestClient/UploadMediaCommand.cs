using System.Net;
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Configuration;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.TestClient;

/// <summary>
/// Non-interactive: copy a local MultimediaStore folder into the S3 bucket, then compare.
///
///   dotnet run --project SvoyaIgra/SvoyaIgra.TestClient -- upload-media --from C:\SvoyaIgra\MultimediaStore
///       [--create-bucket] [--verify-only]
///
/// The bucket and keys come from MultimediaStore__S3__* (.env or real environment variables).
/// Keys are "&lt;id&gt;/Question|Answer/&lt;file&gt;" with the Id in lower case; anything else in the folder is
/// listed and skipped. A file already in the bucket with the same size and MD5 is not uploaded again.
/// The check compares every file's size and MD5 with the object's ETag (single-part uploads only).
/// Exit code 0 = every file is in the bucket, 1 = mismatch, 2 = error, 3 = bad arguments.
/// </summary>
static class UploadMediaCommand
{
    public const string Name = "upload-media";

    private sealed record LocalFile(string Path, string Key, long Size);

    public static int Run(string[] args)
    {
        string? from = null;
        var createBucket = false;
        var verifyOnly = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--from" when i + 1 < args.Length: from = args[++i]; break;
                case "--create-bucket": createBucket = true; break;
                case "--verify-only": verifyOnly = true; break;
                default:
                    Console.Error.WriteLine($"Unknown argument {args[i]}.");
                    return 3;
            }
        }
        if (from == null || !Directory.Exists(from))
        {
            Console.Error.WriteLine("Usage: upload-media --from <local MultimediaStore folder> [--create-bucket] [--verify-only]");
            return 3;
        }

        DotNetEnv.Env.NoClobber().TraversePath().Load(); // real environment variables win over .env
        var config = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var options = config.GetSection("MultimediaStore:S3").Get<S3StoreOptions>() ?? new S3StoreOptions();
        if (string.IsNullOrWhiteSpace(options.ServiceUrl) || string.IsNullOrWhiteSpace(options.Bucket)
            || string.IsNullOrWhiteSpace(options.AccessKey) || string.IsNullOrWhiteSpace(options.SecretKey))
        {
            Console.Error.WriteLine("Set MultimediaStore__S3__ServiceUrl, __Bucket, __AccessKey and __SecretKey (.env).");
            return 3;
        }
        options.TimeoutSeconds = Math.Max(options.TimeoutSeconds, 120); // videos

        try
        {
            using var s3 = S3MultimediaStore.CreateClient(options);
            return RunAsync(s3, options.Bucket, from, createBucket, verifyOnly).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"upload-media failed: {e.Message}");
            return 2;
        }
    }

    private static async Task<int> RunAsync(IAmazonS3 s3, string bucket, string from, bool createBucket, bool verifyOnly)
    {
        var (files, skipped) = Scan(from);
        foreach (var s in skipped) Console.WriteLine($"skipped (not <id>/Question|Answer/<file>): {s}");
        Console.WriteLine($"{files.Count} files, {files.Sum(f => f.Size) / 1024 / 1024} MB in {from} -> bucket {bucket}");

        if (createBucket && !verifyOnly)
        {
            try
            {
                await s3.PutBucketAsync(new PutBucketRequest { BucketName = bucket });
                Console.WriteLine($"created bucket {bucket}");
            }
            catch (AmazonS3Exception e) when (e.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
            {
            }
        }

        var uploaded = 0;
        var mismatches = 0;
        foreach (var file in files)
        {
            var md5 = Md5(file.Path);
            var remote = await HeadAsync(s3, bucket, file.Key);
            var same = remote != null && remote.Value.Size == file.Size && remote.Value.ETag == md5;
            if (!same && !verifyOnly)
            {
                await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = file.Key, FilePath = file.Path });
                uploaded++;
                remote = await HeadAsync(s3, bucket, file.Key);
                same = remote != null && remote.Value.Size == file.Size && remote.Value.ETag == md5;
            }
            if (!same)
            {
                mismatches++;
                Console.WriteLine($"MISMATCH {file.Key}: local {file.Size} {md5}, bucket {(remote == null ? "missing" : $"{remote.Value.Size} {remote.Value.ETag}")}");
            }
        }

        Console.WriteLine($"{files.Count - mismatches} of {files.Count} files match, uploaded {uploaded}, mismatches {mismatches}");
        return mismatches == 0 ? 0 : 1;
    }

    private static (List<LocalFile> Files, List<string> Skipped) Scan(string root)
    {
        var files = new List<LocalFile>();
        var skipped = new List<string>();
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var parts = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar);
            if (parts.Length == 3 && Guid.TryParse(parts[0], out _) && Enum.TryParse<MultimediaForEnum>(parts[1], true, out var multimediaFor))
                files.Add(new LocalFile(path, $"{MultimediaIds.Normalize(parts[0])}/{multimediaFor}/{parts[2]}", new FileInfo(path).Length));
            else
                skipped.Add(path);
        }
        return (files, skipped);
    }

    private static string Md5(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(MD5.HashData(stream));
    }

    private static async Task<(long Size, string ETag)?> HeadAsync(IAmazonS3 s3, string bucket, string key)
    {
        try
        {
            var head = await s3.GetObjectMetadataAsync(bucket, key);
            return (head.ContentLength, head.ETag.Trim('"').ToLowerInvariant());
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }
}
