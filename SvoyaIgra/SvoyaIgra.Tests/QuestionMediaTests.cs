using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Tests.Infrastructure;
using static SvoyaIgra.Shared.Entities.MultimediaForEnum;

namespace SvoyaIgra.Tests;

/// <summary>The changes of a question's files, the same on a folder and on S3: a new folder each time, the old one stays.</summary>
public abstract class QuestionMediaTests : IAsyncLifetime
{
    private readonly string _sources = Directory.CreateTempSubdirectory("svoyaigra-sources-").FullName;

    protected IMultimediaStore Store { get; private set; } = null!;
    protected QuestionMedia Media { get; private set; } = null!;

    protected abstract Task<IMultimediaStore> CreateStoreAsync();
    protected abstract Task CleanUpAsync();

    public async ValueTask InitializeAsync()
    {
        Store = await CreateStoreAsync();
        Media = new QuestionMedia(Store);
    }

    public async ValueTask DisposeAsync()
    {
        await CleanUpAsync();
        Directory.Delete(_sources, recursive: true);
    }

    protected string Source(string name)
    {
        var path = Path.Combine(_sources, name);
        File.WriteAllText(path, name);
        return path;
    }

    /// <summary>A folder in the store; every file holds its own name.</summary>
    protected async Task<string> FolderAsync(params string[] files)
    {
        var id = Guid.NewGuid().ToString();
        foreach (var file in files)
        {
            var (place, name) = (Enum.Parse<MultimediaForEnum>(file.Split('/')[0]), file.Split('/')[1]);
            await Store.SaveMultimedia(id, place, name, new MemoryStream(System.Text.Encoding.UTF8.GetBytes(name)));
        }
        return id;
    }

    /// <summary>"Question/question.png=D.PNG": the name in the store and what is in the file.</summary>
    protected async Task<string[]> ContentAsync(string id) =>
        (await Store.ListAsync(id)).Select(f => $"{f.For}/{f.Name}={File.ReadAllText(Store.GetMultimediaPath(id, f.For, f.Name)!)}")
            .Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task Files_that_replace_a_series_come_in_the_order_given()
    {
        var old = await FolderAsync("Question/question-1.png", "Question/question-2.png", "Answer/answer.png");

        var id = await Media.WithFilesAsync(QuestionType.PictureSeries, old, MultimediaForEnum.Question, [Source("b.png"), Source("a.png")], replaces: true);

        Assert.Equal(["Answer/answer.png=answer.png", "Question/question-1.png=b.png", "Question/question-2.png=a.png"], await ContentAsync(id));
    }

    [Fact]
    public async Task A_change_that_fails_half_way_leaves_no_folder()
    {
        var before = (await Store.ListFoldersAsync()).Count;
        var (first, locked) = (Source("1.png"), Source("2.png"));
        await using var held = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None);

        await Assert.ThrowsAsync<IOException>(() => Media.WithFilesAsync(QuestionType.PictureSeries, null, MultimediaForEnum.Question, [first, locked]));

        Assert.Equal(before, (await Store.ListFoldersAsync()).Count);
    }

    [Fact]
    public async Task A_series_is_copied_from_another_store_whole()
    {
        var other = await FolderAsync("Question/question-1.png", "Question/question-2.png", "Question/question-3.png", "Answer/answer.png");

        var id = await Media.CopyFromAsync(Store, QuestionType.PictureSeries, (await Store.ListAsync(other)).Select(f => (other, f.For, f.Name)).ToList());

        Assert.NotEqual(other, id);
        Assert.Equal(await ContentAsync(other), await ContentAsync(id));
    }

    [Fact]
    public async Task A_new_file_replaces_the_old_one_in_a_new_folder()
    {
        var old = await FolderAsync("Question/a.jpg", "Question/b.mp3", "Answer/x.png");
        var before = await ContentAsync(old);

        var id = await Media.WithFilesAsync(QuestionType.Picture, old, Question, [Source("D.PNG")]);

        Assert.NotEqual(old, id);
        Assert.Equal(id.ToLowerInvariant(), id);
        Assert.Equal(["Answer/x.png=x.png", "Question/question.png=D.PNG"], await ContentAsync(id));
        Assert.Equal(before, await ContentAsync(old));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(MultimediaIds.Empty)]
    public async Task A_question_without_media_gets_its_first_folder(string? none)
    {
        var id = await Media.WithFilesAsync(QuestionType.Text, none, Answer, [Source("sound.mp3")]);

        Assert.Equal(["Answer/answer.mp3=sound.mp3"], await ContentAsync(id));
        Assert.Empty(await Media.ListAsync(none));
    }

    [Fact]
    public async Task A_series_grows_to_four_pictures_and_refuses_the_fifth()
    {
        var two = await FolderAsync("Question/b.jpg", "Question/a.jpg");

        var three = await Media.WithFilesAsync(QuestionType.PictureSeries, two, Question, [Source("c.png")]);

        Assert.Equal(["Question/question-1.jpg=a.jpg", "Question/question-2.jpg=b.jpg", "Question/question-3.png=c.png"], await ContentAsync(three));
        var refused = await Assert.ThrowsAsync<MediaRefusedException>(() =>
            Media.WithFilesAsync(QuestionType.PictureSeries, three, Question, [Source("d.png"), Source("e.png")]));
        Assert.Equal("В серии может быть не больше 4 картинок", refused.Message);
        var four = await Media.WithFilesAsync(QuestionType.PictureSeries, three, Question, [Source("d.png")]);
        Assert.Equal(4, (await Store.ListAsync(four)).Count);
    }

    [Fact]
    public async Task Pictures_dropped_together_come_in_the_order_of_their_names_as_people_count()
    {
        var id = await Media.WithFilesAsync(QuestionType.PictureSeries, null, Question, [Source("photo 10.jpg"), Source("photo 2.jpg"), Source("Photo 1.jpg")]);

        Assert.Equal(["Question/question-1.jpg=Photo 1.jpg", "Question/question-2.jpg=photo 2.jpg", "Question/question-3.jpg=photo 10.jpg"], await ContentAsync(id));
    }

    [Fact]
    public async Task A_picture_of_a_series_goes_one_place_ahead()
    {
        var old = await FolderAsync("Question/question-1.jpg", "Question/question-2.png", "Question/question-3.jpg", "Answer/answer.jpg");

        var id = await Media.WithFileAheadAsync(QuestionType.PictureSeries, old, Question, "question-3.jpg");

        Assert.Equal(["Answer/answer.jpg=answer.jpg", "Question/question-1.jpg=question-1.jpg", "Question/question-2.jpg=question-3.jpg", "Question/question-3.png=question-2.png"],
            await ContentAsync(id));
        await Assert.ThrowsAsync<MediaRefusedException>(() => Media.WithFileAheadAsync(QuestionType.PictureSeries, old, Question, "question-1.jpg"));
    }

    [Fact]
    public async Task All_folders_are_listed_with_their_size_and_one_is_deleted_for_good()
    {
        var one = await FolderAsync("Question/a.jpg", "Answer/bb.jpg");
        var two = await FolderAsync("Question/c.jpg");

        var folders = (await Store.ListFoldersAsync()).Where(f => f.Id == one || f.Id == two).ToDictionary(f => f.Id);

        Assert.Equal(["a.jpg", "bb.jpg"], folders[one].Files.Select(f => f.Name));
        Assert.Equal(11, folders[one].Size); // each file holds its name
        Assert.InRange(folders[two].LastModifiedUtc, DateTime.UtcNow.AddMinutes(-10), DateTime.UtcNow.AddMinutes(10));

        await Store.DeleteAsync(one.ToUpperInvariant());

        Assert.Empty(await Store.ListAsync(one));
        Assert.Single(await Store.ListAsync(two));
        Assert.DoesNotContain(await Store.ListFoldersAsync(), f => f.Id == one);
        Assert.False(Directory.Exists(Store.GetFolderPath(one)));
        await Store.DeleteAsync(one); // gone already: nothing to do
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("not-an-id")]
    [InlineData(MultimediaIds.Empty)]
    public async Task Only_a_folder_of_an_Id_can_be_deleted(string id) => await Assert.ThrowsAsync<ArgumentException>(() => Store.DeleteAsync(id));

    [Fact]
    public async Task Removing_a_picture_renumbers_the_series()
    {
        var old = await FolderAsync("Question/question-1.jpg", "Question/question-2.jpg", "Question/question-3.jpg", "Answer/answer.jpg");

        var id = await Media.WithoutFileAsync(QuestionType.PictureSeries, old, Question, "question-2.jpg");

        Assert.Equal(["Answer/answer.jpg=answer.jpg", "Question/question-1.jpg=question-1.jpg", "Question/question-2.jpg=question-3.jpg"],
            await ContentAsync(id));
        Assert.Equal(4, (await Store.ListAsync(old)).Count);
    }

    [Fact]
    public async Task Removing_the_file_that_is_shown_does_not_bring_up_another_one()
    {
        var old = await FolderAsync("Question/a.jpg", "Question/b.jpg", "Answer/x.png");

        var id = await Media.WithoutFileAsync(QuestionType.Picture, old, Question, "a.jpg");

        Assert.Equal(["Answer/x.png=x.png"], await ContentAsync(id));
    }

    [Fact]
    public async Task Removing_the_last_file_leaves_no_media()
    {
        var old = await FolderAsync("Answer/x.png");

        Assert.Equal(MultimediaIds.Empty, await Media.WithoutFileAsync(QuestionType.Text, old, Answer, "x.png"));
        Assert.Equal(["Answer/x.png=x.png"], await ContentAsync(old));
    }

    [Theory]
    [InlineData(QuestionType.Picture, Question, "a.mp3")]
    [InlineData(QuestionType.Musical, Question, "a.mp4")]
    [InlineData(QuestionType.Text, Question, "a.jpg")]
    [InlineData(QuestionType.Picture, Answer, "a.txt")]
    public async Task A_file_of_the_wrong_kind_is_refused(QuestionType type, MultimediaForEnum place, string name)
    {
        var old = await FolderAsync("Question/q.jpg");

        await Assert.ThrowsAsync<MediaRefusedException>(() => Media.WithFilesAsync(type, old, place, [Source(name)]));
    }

    [Fact]
    public async Task Two_files_for_one_place_a_folder_and_nothing_are_refused()
    {
        await Assert.ThrowsAsync<MediaRefusedException>(() => Media.WithFilesAsync(QuestionType.Picture, null, Question, [Source("a.jpg"), Source("b.jpg")]));
        await Assert.ThrowsAsync<MediaRefusedException>(() => Media.WithFilesAsync(QuestionType.Picture, null, Question, [_sources]));
        await Assert.ThrowsAsync<MediaRefusedException>(() => Media.WithFilesAsync(QuestionType.Picture, null, Question, []));
        await Assert.ThrowsAsync<MediaRefusedException>(() =>
            Media.WithFilesAsync(QuestionType.Picture, null, Question, [Path.Combine(_sources, "not-there.jpg")]));
    }

    [Fact]
    public async Task The_file_that_is_shown_can_be_the_source()
    {
        var old = await FolderAsync("Question/question.jpg");

        var id = await Media.WithFilesAsync(QuestionType.Picture, old, Question, [Store.GetMultimediaPath(old, Question, "question.jpg")!]);

        Assert.Equal(["Question/question.jpg=question.jpg"], await ContentAsync(id));
    }

    [Fact]
    public async Task A_copy_has_every_file_under_its_name()
    {
        var old = await FolderAsync("Question/a.jpg", "Question/b.txt", "Answer/x.png");

        var id = await Media.CopyAsync(old);

        Assert.NotEqual(old, id);
        Assert.Equal(await ContentAsync(old), await ContentAsync(id));
    }

    [Fact]
    public async Task Files_are_listed_with_their_kind()
    {
        var id = await FolderAsync("Question/a.jpg", "Question/b.txt", "Answer/x.mp3");

        Assert.Equal([new(Question, "a.jpg", MediaType.Image), new(Question, "b.txt", MediaType.None), new(Answer, "x.mp3", MediaType.Audio)],
            await Media.ListAsync(id.ToUpperInvariant()));
    }
}

public sealed class QuestionMediaTests_Local : QuestionMediaTests
{
    private readonly string _root = Directory.CreateTempSubdirectory("svoyaigra-media-").FullName;
    private PhysicalFileProvider _files = null!;

    protected override Task<IMultimediaStore> CreateStoreAsync()
    {
        _files = new PhysicalFileProvider(_root);
        return Task.FromResult<IMultimediaStore>(new MultimediaStore(_files, Options.Create(new MultimediaStoreOptions { RootPath = _root })));
    }

    protected override Task CleanUpAsync()
    {
        _files.Dispose();
        Directory.Delete(_root, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_failed_save_keeps_the_old_file()
    {
        var id = await FolderAsync("Question/q.jpg");

        await Assert.ThrowsAsync<IOException>(() => Store.SaveMultimedia(id, Question, "q.jpg", new BrokenStream()));

        Assert.Equal(["Question/q.jpg=q.jpg"], await ContentAsync(id));
        Assert.Single(Directory.GetFiles(Path.Combine(_root, id, "Question")));
    }

    /// <summary>Gives a few bytes, then fails, as a file on a stick that is pulled out.</summary>
    private sealed class BrokenStream : MemoryStream
    {
        private bool _given;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_given) throw new IOException("gone");
            _given = true;
            buffer.Span[0] = 1;
            return ValueTask.FromResult(1);
        }

        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(new byte[] { 1 }, cancellationToken);
            throw new IOException("gone");
        }
    }
}

public sealed class QuestionMediaTests_S3Multimedia : QuestionMediaTests
{
    private readonly TestS3 _s3 = new();
    private S3MultimediaStore _store = null!;

    protected override async Task<IMultimediaStore> CreateStoreAsync()
    {
        await _s3.InitializeAsync();
        return _store = _s3.CreateStore();
    }

    protected override async Task CleanUpAsync()
    {
        _store.Dispose();
        await _s3.DisposeAsync();
    }

    [Fact]
    public async Task Without_the_server_nothing_is_replaced()
    {
        var id = await FolderAsync("Question/q.jpg");
        await Store.PrefetchAsync([id]);
        using var offline = _s3.CreateOfflineStore();
        var media = new QuestionMedia(offline);

        await Assert.ThrowsAnyAsync<Exception>(() => offline.ListAsync(id));
        await Assert.ThrowsAnyAsync<Exception>(() => media.WithFilesAsync(QuestionType.Picture, id, Question, [Source("new.jpg")]));

        Assert.Equal(["Question/q.jpg=q.jpg"], await ContentAsync(id));
    }

    [Fact]
    public async Task Listing_sees_what_another_PC_changed()
    {
        var id = await FolderAsync("Question/q.jpg");
        await Store.ListAsync(id);

        await _s3.PutAsync($"{id}/Answer/a.jpg", "answer");

        Assert.Equal(2, (await Store.ListAsync(id)).Count);
    }
}
