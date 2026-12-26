using System.Text;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Tests;

public sealed class CsvSetReaderTests
{
    private const string Header = "Round;TopicNo;Topic;QuestionDifficulty;QuestionType;Question;Answer;MultimediaId\r\n";
    private const string Id = "ABCDEF01-0000-0000-0000-000000000001";

    private static CsvSet Read(string rows, Encoding? encoding = null) => ReadRaw(Header + rows, encoding);

    private static CsvSet ReadRaw(string text, Encoding? encoding = null)
    {
        encoding ??= new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        return CsvSetReader.Read(new MemoryStream([.. encoding.GetPreamble(), .. encoding.GetBytes(text)]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_row_is_read_with_all_it_has(bool bom)
    {
        var set = Read($"1;2; Кино ;3;picture;Назовите фильм;Титаник;{Id}\r\n2;1;Финал;6;Text;Вопрос;Ответ;\r\n", new UTF8Encoding(bom));

        Assert.Empty(set.Problems);
        Assert.Equal(
        [
            new CsvSetRow(2, "Кино", TopicDifficulty.Round, QuestionDifficulty.Level3, QuestionType.Picture, "Назовите фильм", "Титаник", Id.ToLowerInvariant()),
            new CsvSetRow(3, "Финал", TopicDifficulty.Final, QuestionDifficulty.LevelFinal, QuestionType.Text, "Вопрос", "Ответ", null),
        ], set.Rows);
    }

    [Fact]
    public void Rows_have_the_line_they_start_at()
    {
        var set = Read("1;1;A;1;Choice;\"Река?\r\nA) Нил\r\nB) Волга\r\nC) Дон\";Нил;\r\n1;1;A;2;Text;Q;A;\r\n\r\n1;1;A;3;Text;Q3;A;");

        Assert.Empty(set.Problems);
        Assert.Equal([2, 6, 8], set.Rows.Select(r => r.Line));
        Assert.Equal(4, set.Rows[0].Text.ReplaceLineEndings("\n").Split('\n').Length);
    }

    [Fact]
    public void Every_error_is_reported_at_once()
    {
        var set = Read(string.Join("\r\n",
            "3;1;A;1;Text;Q;A;",
            "x;1;A;1;Text;Q;A;",
            "1;1;A;6;Text;Q;A;",
            "2;1;B;5;Text;Q;A;",
            "1;1;A;1;Foto;Q;A;",
            "1;1;;1;Text;Q;A;",
            "1;1;A;1;Text;;A;",
            "1;1;A;1;Text;Q; ;",
            $"1;1;{new string('я', 51)};1;Text;Q;A;",
            "1;1;A;1;Text;Q;A;123",
            "1;1;A;1;Choice;\"Q\r\nA) one\r\nB) two\";one;",
            "1;1;A;2;Text;fine;A;"));

        Assert.Equal([2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], set.Problems.Select(p => p.Line!.Value));
        Assert.All(set.Problems, p => Assert.True(p.IsError));
        Assert.Equal("fine", Assert.Single(set.Rows).Text);
    }

    [Fact]
    public void A_round_topic_and_a_final_one_can_have_one_name() => Assert.Empty(Read("1;1;A;1;Text;Q;A;\r\n2;1;a;6;Text;Q;A;\r\n").Problems);

    [Fact]
    public void A_missing_column_is_named()
    {
        var set = ReadRaw("Round;TopicNo;Topic;QuestionType;Question\r\n1;1;A;Text;Q\r\n");

        Assert.Empty(set.Rows);
        Assert.Contains("QuestionDifficulty", Assert.Single(set.Problems).Message);
        Assert.Contains("Answer", set.Problems[0].Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData(Header)]
    [InlineData(Header + ";;;;;;;\r\n")]
    public void A_file_without_questions_is_an_error(string text)
    {
        Assert.True(Assert.Single(ReadRaw(text).Problems).IsError);
    }

    [Fact]
    public void The_columns_can_be_in_any_order_and_the_Id_is_optional()
    {
        var set = ReadRaw("Answer;Question;QuestionType;QuestionDifficulty;Topic;Round\r\nA;Q;Text;1;T;1\r\n");

        Assert.Empty(set.Problems);
        Assert.Equal(("T", "Q", "A"), (set.Rows[0].Topic, set.Rows[0].Text, set.Rows[0].Answer));
    }

    [Fact]
    public void A_file_that_is_not_UTF8_is_one_error()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        var set = Read("1;1;Кино;1;Text;Вопрос;Ответ;\r\n", Encoding.GetEncoding(1251));

        Assert.Equal("Файл не в UTF-8: сохраните его как «CSV UTF-8»", Assert.Single(set.Problems).Message);
    }

    [Fact]
    public void The_empty_guid_means_no_media()
    {
        Assert.Null(Read($"1;1;A;1;Text;Q;A;{Guid.Empty}\r\n").Rows.Single().MultimediaId);
    }

    [Fact]
    public void A_stray_quote_is_an_error_and_the_rest_is_read()
    {
        var set = Read("1;1;A;1;Text;Ансамбль \"Мираж;A;\r\n1;1;A;2;Text;Q;A;\r\n");

        Assert.Equal(2, Assert.Single(set.Problems).Line);
        Assert.Equal(3, Assert.Single(set.Rows).Line);
    }

    [Fact]
    public void A_file_open_in_another_program_is_read()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, Header + "1;1;A;1;Text;Q;A;\r\n");
            using var excel = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

            Assert.Single(CsvSetReader.ReadFile(path).Rows);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private const string Wide = "Round;TopicNo;Topic;QuestionDifficulty;QuestionType;Question;Answer;MultimediaId;Rounds;Key\r\n";

    [Fact]
    public void The_rounds_of_a_topic_are_enough_in_one_row()
    {
        var set = ReadRaw(Wide + "1;1;A;1;Text;Q1;A;;;\r\n1;1;A;2;Text;Q2;A;; 23 ;\r\n1;1;B;1;Text;Q;A;;0;\r\n");

        Assert.Empty(set.Problems);
        Assert.Equal([null, TopicRounds.SecondOrThird, TopicRounds.Any], set.Rows.Select(r => r.Rounds));
    }

    [Fact]
    public void Wrong_rounds_and_keys_are_errors()
    {
        var set = ReadRaw(Wide + "1;1;A;1;Text;Q;A;;13;\r\n2;1;F;6;Text;Q;A;;2;\r\n1;1;B;1;Text;Q;A;;1;\r\n1;1;B;2;Text;Q;A;;2;\r\n1;1;C;1;Text;Q;A;;;abc\r\n");

        Assert.Equal([2, 3, 5, 6], set.Problems.Select(p => p.Line!.Value));
        Assert.All(set.Problems, p => Assert.True(p.IsError));
    }

    [Fact]
    public void The_key_is_an_Id_and_a_fingerprint()
    {
        Assert.Equal(new CsvSetKey(123, "0a1b2c3d"), ReadRaw(Wide + "1;1;A;1;Text;Q;A;;;123-0A1B2C3D\r\n").Rows.Single().Key);
        Assert.Equal("123-0a1b2c3d", new CsvSetKey(123, "0a1b2c3d").ToString());
    }

    [Fact]
    public void The_options_of_a_question_are_explained_in_Russian() =>
        Assert.Contains("вариантов 2", Read("1;1;A;1;Choice;\"Q\r\nA) one\r\nB) two\";one;").Problems.Single().Message);

    private static string KeyOf(string text) => $"7-{SvoyaIgra.Shared.Rules.QuestionKey.Fingerprint(QuestionType.Text, QuestionDifficulty.Level1, text, "A")}";

    [Fact]
    public void A_row_copied_with_its_key_is_a_question_of_its_own()
    {
        var set = ReadRaw(Wide + $"1;1;A;1;Text;Copy;A;;;{KeyOf("Q")}\r\n1;1;A;1;Text;Q;A;;;{KeyOf("Q")}\r\n");

        Assert.Equal([null, 7], set.Rows.Select(r => r.Key?.QuestionId));
        var problem = Assert.Single(set.Problems);
        Assert.Equal((2, false), (problem.Line, problem.IsError));
        Assert.Contains("3", problem.Message); // the row it was copied from
    }

    [Fact]
    public void Two_changed_rows_with_one_key_are_an_error()
    {
        var set = ReadRaw(Wide + $"1;1;A;1;Text;One;A;;;{KeyOf("Q")}\r\n1;1;A;1;Text;Two;A;;;{KeyOf("Q")}\r\n");

        var problem = Assert.Single(set.Problems);
        Assert.Equal((3, true), (problem.Line, problem.IsError));
        Assert.Contains("2", problem.Message);
    }

    [Fact]
    public void Spaces_around_a_column_name_do_not_matter() =>
        Assert.Equal("T", ReadRaw("Round; Topic ;QuestionDifficulty;QuestionType;Question;Answer\r\n1;T;1;Text;Q;A\r\n").Rows.Single().Topic);
}
