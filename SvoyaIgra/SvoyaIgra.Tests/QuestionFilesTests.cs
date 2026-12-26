using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public sealed class QuestionFilesTests
{
    [Theory]
    [InlineData(QuestionType.Text, null, 0, false)]
    [InlineData(QuestionType.Picture, MediaType.Image, 1, true)]
    [InlineData(QuestionType.PictureSeries, MediaType.Image, 4, true)]
    [InlineData(QuestionType.Musical, MediaType.Audio, 1, true)]
    [InlineData(QuestionType.Video, MediaType.Video, 1, true)]
    [InlineData(QuestionType.Choice, MediaType.Image, 1, false)]
    public void Each_type_takes_its_kind_of_file(QuestionType type, MediaType? kind, int most, bool needed)
    {
        Assert.Equal(kind, QuestionFiles.QuestionKind(type));
        Assert.Equal(most, QuestionFiles.MaxFiles(type, MultimediaForEnum.Question));
        Assert.Equal(needed, QuestionFiles.NeedsQuestionFile(type));
        foreach (var k in Enum.GetValues<MediaType>())
            Assert.Equal(k == kind, QuestionFiles.Accepts(type, MultimediaForEnum.Question, k));
    }

    [Fact]
    public void An_answer_takes_one_file_of_any_known_kind()
    {
        foreach (var type in Enum.GetValues<QuestionType>())
        {
            Assert.Equal(1, QuestionFiles.MaxFiles(type, MultimediaForEnum.Answer));
            foreach (var kind in Enum.GetValues<MediaType>())
                Assert.Equal(kind != MediaType.None, QuestionFiles.Accepts(type, MultimediaForEnum.Answer, kind));
        }
    }

    [Fact]
    public void A_series_shows_four_pictures_in_the_order_of_their_names()
    {
        var shown = QuestionFiles.Shown(QuestionType.PictureSeries, MultimediaForEnum.Question,
            [("b.jpg", MediaType.Image), ("a.jpg", MediaType.Image), ("c.mp3", MediaType.Audio),
             ("e.jpg", MediaType.Image), ("d.jpg", MediaType.Image), ("f.jpg", MediaType.Image)]);

        Assert.Equal(["a.jpg", "b.jpg", "d.jpg", "e.jpg"], shown);
    }

    [Fact]
    public void A_picture_question_shows_the_first_picture()
    {
        Assert.Equal(["b.jpg"], QuestionFiles.Shown(QuestionType.Picture, MultimediaForEnum.Question,
            [("a.mp3", MediaType.Audio), ("c.png", MediaType.Image), ("b.jpg", MediaType.Image)]));
        Assert.Empty(QuestionFiles.Shown(QuestionType.Picture, MultimediaForEnum.Question, [("a.mp3", MediaType.Audio)]));
    }

    [Fact]
    public void An_answer_shows_the_first_file_of_a_known_kind()
    {
        Assert.Equal(["b.mp3"], QuestionFiles.Shown(QuestionType.Text, MultimediaForEnum.Answer,
            [("c.jpg", MediaType.Image), ("a.db", MediaType.None), ("b.mp3", MediaType.Audio)]));
    }

    [Fact]
    public void The_same_question_differs_only_in_case_and_spaces()
    {
        var key = QuestionKey.Of("назовите игрушку", "тамагочи ");

        Assert.Equal(key, QuestionKey.Of(" Назовите  игрушку\n", "Тамагочи"));
        Assert.NotEqual(key, QuestionKey.Of("назовите игрушку", "Бакуган"));
        Assert.NotEqual(QuestionKey.Of("a b", "c"), QuestionKey.Of("a", "b c"));
        Assert.Equal(QuestionKey.OfText("Назовите  игрушку"), QuestionKey.OfText("назовите игрушку "));
    }
}
