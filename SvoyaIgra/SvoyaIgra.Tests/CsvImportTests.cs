using SvoyaIgra.Dal.Dto;
using SvoyaIgra.ImportCSV.Services;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Tests;

public class CsvImportTests
{
    private const string Header = "Round;TopicNo;Topic;QuestionDifficulty;QuestionType;Question;Answer;MultimediaId";

    private static IReadOnlyList<TopicDto> Parse(params string[] lines) => ImportService.ParseTopics(new StringReader(string.Join("\n", lines)));

    [Fact]
    public void A_file_without_the_column_is_read_as_before()
    {
        var topics = Parse(Header,
            "1;1;Films;1;Text;Who?;He;",
            "1;1;Films;2;Picture;What?;It;0f8fad5b-d9cb-469f-a165-70867728950e",
            "2;1;Last;6;Text;Why?;Because;");

        Assert.Equal([("Films", TopicDifficulty.Round, TopicRounds.Any), ("Last", TopicDifficulty.Final, TopicRounds.Any)],
            topics.Select(t => (t.Name, t.Difficulty, t.Rounds)));
        Assert.Equal([(QuestionType.Text, QuestionDifficulty.Level1, "Who?", "He", MultimediaIds.Empty),
                (QuestionType.Picture, QuestionDifficulty.Level2, "What?", "It", "0f8fad5b-d9cb-469f-a165-70867728950e")],
            topics[0].Questions!.Select(q => (q.Type, q.Difficulty, q.Text, q.Answer, q.MultimediaId)));
    }

    [Theory]
    [InlineData("1", TopicRounds.First)]
    [InlineData("2", TopicRounds.Second)]
    [InlineData("3", TopicRounds.Third)]
    [InlineData("12", TopicRounds.FirstOrSecond)]
    [InlineData(" 23 ", TopicRounds.SecondOrThird)]
    [InlineData("", TopicRounds.Any)]
    [InlineData("0", TopicRounds.Any)]
    public void The_rounds_are_written_as_their_number(string written, TopicRounds rounds) =>
        Assert.Equal(rounds, Parse(Header + ";Rounds", $"1;1;Films;1;Text;Who?;He;;{written}").Single().Rounds);

    [Fact]
    public void One_row_of_the_topic_is_enough() =>
        Assert.Equal(TopicRounds.SecondOrThird, Parse(Header + ";Rounds", "1;1;Films;1;Text;Who?;He;;23", "1;1;Films;2;Text;What?;It;;").Single().Rounds);

    [Theory]
    [InlineData("13")]
    [InlineData("123")]
    [InlineData("21")]
    [InlineData("1, 2")]
    [InlineData("-1")]
    [InlineData("First")]
    public void What_is_no_choice_of_rounds_stops_the_import_and_names_the_topic(string written) =>
        Assert.StartsWith("Films: Rounds is ", Assert.Throws<InvalidDataException>(() => Parse(Header + ";Rounds", $"1;1;Films;1;Text;Who?;He;;{written}")).Message);

    [Fact]
    public void Different_rounds_in_one_topic_and_rounds_of_a_final_topic_stop_the_import()
    {
        Assert.Throws<InvalidDataException>(() => Parse(Header + ";Rounds", "1;1;Films;1;Text;Who?;He;;1", "1;1;Films;2;Text;What?;It;;2"));
        Assert.Throws<InvalidDataException>(() => Parse(Header + ";Rounds", "2;1;Last;6;Text;Why?;Because;;3"));
    }
}
