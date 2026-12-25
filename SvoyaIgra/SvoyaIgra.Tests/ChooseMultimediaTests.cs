using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using SvoyaIgra.MultimediaProvider;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Tests;

public sealed class ChooseMultimediaTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("svoyaigra-media-").FullName;
    private readonly string _id = Guid.NewGuid().ToString();
    private readonly PhysicalFileProvider _files;
    private readonly MultimediaService _service;

    public ChooseMultimediaTests()
    {
        _files = new PhysicalFileProvider(_root);
        _service = new MultimediaService(new MultimediaStore(_files, Options.Create(new MultimediaStoreOptions { RootPath = _root })));
    }

    public void Dispose()
    {
        _files.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private void Put(MultimediaForEnum part, params string[] names)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, _id, part.ToString())).FullName;
        foreach (var name in names) File.WriteAllText(Path.Combine(folder, name), "x");
    }

    [Theory]
    [InlineData("a.jpg", MediaType.Image)]
    [InlineData("a.WEBP", MediaType.Image)]
    [InlineData("a.mp3", MediaType.Audio)]
    [InlineData("a.Mp4", MediaType.Video)]
    public void The_kind_of_an_answer_is_the_kind_of_its_file(string name, MediaType expected)
    {
        Put(MultimediaForEnum.Question, "q.png");
        Put(MultimediaForEnum.Answer, name);

        var choice = _service.ChooseMultimedia(_id, MultimediaForEnum.Answer);

        Assert.Equal((name, expected), (Path.GetFileName(choice.Path), choice.Type));
        Assert.Empty(choice.Skipped);
    }

    [Fact]
    public void Files_the_game_cannot_show_are_skipped_and_named()
    {
        Put(MultimediaForEnum.Answer, "Thumbs.db", "a.psd", "b.png", "noextension");

        var choice = _service.ChooseMultimedia(_id, MultimediaForEnum.Answer);

        Assert.Equal(("b.png", MediaType.Image), (Path.GetFileName(choice.Path), choice.Type));
        Assert.Equal(["Thumbs.db", "a.psd", "noextension"], choice.Skipped);
    }

    [Fact]
    public void Of_several_files_the_preferred_kind_wins_then_the_first_by_name()
    {
        Put(MultimediaForEnum.Question, "2.png", "1.png", "3.mp3");

        Assert.Equal("3.mp3", Path.GetFileName(_service.ChooseMultimedia(_id, MultimediaForEnum.Question, MediaType.Audio).Path));
        Assert.Equal("1.png", Path.GetFileName(_service.ChooseMultimedia(_id, MultimediaForEnum.Question, MediaType.Video).Path));
        Assert.Equal("1.png", Path.GetFileName(_service.ChooseMultimedia(_id, MultimediaForEnum.Question).Path));
    }

    [Fact]
    public void Nothing_to_show_is_no_error()
    {
        Assert.Equal((null, MediaType.None), Choice());
        Put(MultimediaForEnum.Answer, "only.txt");
        Assert.Equal((null, MediaType.None), Choice());

        (string?, MediaType) Choice() { var c = _service.ChooseMultimedia(_id, MultimediaForEnum.Answer); return (c.Path, c.Type); }
    }
}
