using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Tests.Infrastructure;

namespace SvoyaIgra.Tests;

public sealed class S3MultimediaStoreTests : IAsyncLifetime
{
    private readonly TestS3 _s3 = new();

    public ValueTask InitializeAsync() => _s3.InitializeAsync();

    public ValueTask DisposeAsync() => _s3.DisposeAsync();

    [Fact]
    public async Task Saved_file_is_in_the_bucket_under_a_lower_case_id_and_in_the_cache()
    {
        using var store = _s3.CreateStore();
        var id = Guid.NewGuid().ToString().ToUpperInvariant(); // old Ids in the database are upper case

        await store.SaveMultimedia(id, MultimediaForEnum.Question, "q.jpg", Content("picture"));

        var key = $"{id.ToLowerInvariant()}/Question/q.jpg";
        using (var stored = await _s3.Client.GetObjectAsync(_s3.Bucket, key))
        using (var reader = new StreamReader(stored.ResponseStream))
        {
            Assert.Equal("picture", await reader.ReadToEndAsync());
        }
        Assert.Equal([(MultimediaForEnum.Question, "q.jpg")], store.ListMultimedia(id));
        var path = store.GetMultimediaPath(id, MultimediaForEnum.Question, "q.jpg");
        Assert.Equal(Path.Combine(_s3.CacheRoot, id.ToLowerInvariant(), "Question", "q.jpg"), path);
        Assert.Equal("picture", await File.ReadAllTextAsync(path!));
    }

    [Fact]
    public async Task Prefetch_downloads_once_and_reports_media_without_question_files()
    {
        var full = Guid.NewGuid().ToString();
        var answerOnly = Guid.NewGuid().ToString();
        var missing = Guid.NewGuid().ToString();
        await _s3.PutAsync($"{full}/Question/q.png", "question");
        await _s3.PutAsync($"{full}/Answer/a.png", "answer");
        await _s3.PutAsync($"{answerOnly}/Answer/a.png", "answer");
        await _s3.PutAsync($"{full}/Question/deeper/not-media.png", "ignored");
        using var store = _s3.CreateStore();

        var first = await store.PrefetchAsync([full, full.ToUpperInvariant(), answerOnly, missing, MultimediaIds.Empty]);
        var second = await store.PrefetchAsync([full, answerOnly]);

        Assert.Equal(3, first.Files);
        Assert.Equal(3, first.Downloaded);
        Assert.Equal(new[] { answerOnly, missing }.Order(), first.Empty);
        Assert.Empty(first.Failed);
        Assert.Equal(0, second.Downloaded);
        Assert.Equal("question", await File.ReadAllTextAsync(Path.Combine(_s3.CacheRoot, full, "Question", "q.png")));
        Assert.False(Directory.Exists(Path.Combine(_s3.CacheRoot, full, "Question", "deeper")));
    }

    [Fact]
    public async Task A_fetched_file_is_the_one_of_the_server_or_an_error_but_never_an_old_copy()
    {
        var id = Guid.NewGuid().ToString();
        await _s3.PutAsync($"{id}/Question/q.png", "old content");
        using var store = _s3.CreateStore();
        Assert.Equal("old content", await File.ReadAllTextAsync((await store.FetchAsync(id, MultimediaForEnum.Question, "q.png"))!));
        Assert.Null(await store.FetchAsync(id, MultimediaForEnum.Answer, "q.png"));

        await Task.Delay(1100); // S3 times have whole seconds
        await _s3.PutAsync($"{id}/Question/q.png", "new content");
        using (File.Open(Path.Combine(_s3.CacheRoot, id, "Question", "q.png"), FileMode.Open, FileAccess.Read, FileShare.Read)) // it is being played
            await Assert.ThrowsAnyAsync<Exception>(() => store.FetchAsync(id, MultimediaForEnum.Question, "q.png"));
        Assert.Equal("new content", await File.ReadAllTextAsync((await store.FetchAsync(id, MultimediaForEnum.Question, "q.png"))!));

        using var offline = _s3.CreateOfflineStore();
        await Assert.ThrowsAnyAsync<Exception>(() => offline.FetchAsync(id, MultimediaForEnum.Question, "q.png"));
    }

    [Fact]
    public async Task Prefetch_replaces_a_cached_file_that_changed_in_the_bucket()
    {
        var id = Guid.NewGuid().ToString();
        await _s3.PutAsync($"{id}/Question/q.png", "old content"); // same length: only the time tells
        using var store = _s3.CreateStore();
        await store.PrefetchAsync([id]);

        await Task.Delay(1100); // S3 times have whole seconds
        await _s3.PutAsync($"{id}/Question/q.png", "new content");
        var report = await store.PrefetchAsync([id]);

        Assert.Equal(1, report.Downloaded);
        Assert.Equal("new content", await File.ReadAllTextAsync(Path.Combine(_s3.CacheRoot, id, "Question", "q.png")));
    }

    [Fact]
    public async Task Prefetched_media_play_when_the_server_is_unreachable()
    {
        var id = Guid.NewGuid().ToString();
        await _s3.PutAsync($"{id}/Question/q.mp3", "music");
        using (var online = _s3.CreateStore()) await online.PrefetchAsync([id]);

        using var offline = _s3.CreateOfflineStore();

        Assert.Equal([(MultimediaForEnum.Question, "q.mp3")], offline.ListMultimedia(id));
        Assert.Equal("music", await File.ReadAllTextAsync(offline.GetMultimediaPath(id, MultimediaForEnum.Question, "q.mp3")!));
        Assert.Null(offline.GetMultimediaPath(id, MultimediaForEnum.Answer, "nothing.mp3"));
        var report = await offline.PrefetchAsync([id]);
        Assert.Equal(id, Assert.Single(report.Failed).Split(':')[0]);
    }

    [Fact]
    public async Task Uploading_a_folder_sends_only_new_and_changed_files()
    {
        using var store = _s3.CreateStore();
        var id = store.CreateMultimedia();
        Assert.Equal(id.ToLowerInvariant(), id);
        var folder = store.GetFolderPath(id)!;
        await File.WriteAllTextAsync(Path.Combine(folder, "Question", "q.jpg"), "question");
        await File.WriteAllTextAsync(Path.Combine(folder, "Answer", "a.jpg"), "answer");

        Assert.Equal(2, await store.UploadFolderAsync(id));
        Assert.Equal(0, await store.UploadFolderAsync(id));

        await File.WriteAllTextAsync(Path.Combine(folder, "Answer", "a.jpg"), "better answer");
        Assert.Equal(1, await store.UploadFolderAsync(id));
        Assert.Contains(id, store.GetMultimedias());
        Assert.Equal(
            [(MultimediaForEnum.Question, "q.jpg"), (MultimediaForEnum.Answer, "a.jpg")],
            _s3.CreateStore().ListMultimedia(id));
    }

    [Fact]
    public void S3_provider_without_keys_names_the_missing_settings()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MultimediaStore:Provider"] = "S3",
            ["MultimediaStore:RootPath"] = _s3.CacheRoot,
            ["MultimediaStore:S3:ServiceUrl"] = "http://127.0.0.1:1",
        }).Build();

        var error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddMultimediaStore(config));

        Assert.Contains("MultimediaStore__S3__Bucket", error.Message);
        Assert.Contains("MultimediaStore__S3__SecretKey", error.Message);
        Assert.DoesNotContain("ServiceUrl", error.Message);
    }

    [Fact]
    public async Task Local_store_prefetch_reports_media_without_question_files()
    {
        var root = _s3.CacheRoot; // removed with the test
        var services = new ServiceCollection().AddMultimediaStore(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["MultimediaStore:RootPath"] = root }).Build());
        var store = services.BuildServiceProvider().GetRequiredService<IMultimediaStore>();
        var id = store.CreateMultimedia();
        await store.SaveMultimedia(id, MultimediaForEnum.Answer, "a.jpg", Content("answer"));

        var report = await store.PrefetchAsync([id, MultimediaIds.Empty]);

        Assert.IsType<MultimediaStore>(store);
        Assert.Equal([id], report.Empty);
        Assert.Equal(1, report.Files);
    }

    private static MemoryStream Content(string text) => new(System.Text.Encoding.UTF8.GetBytes(text));
}
