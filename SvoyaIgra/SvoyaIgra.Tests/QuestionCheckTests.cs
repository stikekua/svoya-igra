using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public sealed class QuestionCheckTests
{
    private static IReadOnlyList<string> Problems(QuestionType type = QuestionType.Text, int level = 1, string text = "Q", string answer = "A",
        TopicDifficulty kind = TopicDifficulty.Round) => QuestionCheck.ProblemsOf(kind, type, (QuestionDifficulty)level, text, answer);

    [Fact]
    public void A_whole_question_has_no_problems()
    {
        Assert.Empty(Problems());
        Assert.Empty(Problems(level: 6, kind: TopicDifficulty.Final));
        Assert.Empty(Problems(QuestionType.Choice, text: "Q\nA) a\nB) b\nC) c", answer: "b"));
    }

    [Fact]
    public void Every_problem_is_named_in_Russian()
    {
        Assert.Equal(["нет вопроса", "нет ответа", "в раунде цена от 100 до 500"], Problems(level: 6, text: " ", answer: ""));
        Assert.Equal(["у вопроса финала нет цены"], Problems(level: 5, kind: TopicDifficulty.Final));
    }

    [Theory]
    [InlineData("A) a\nB) b\nC) c", "a", "над вариантами нет текста вопроса")]
    [InlineData("Q\nA) a\nB) b", "a", "вариантов 2, нужно от 3 до 4, каждый с новой строки: «A) …»")]
    [InlineData("Q\nA) a\nB) a\nC) c", "a", "два варианта одинаковые")]
    [InlineData("Q\nA) a\nB) b\nC) c", "d", "ответ «d» не совпадает ни с одним вариантом")]
    [InlineData("Q\nA) B\nB) b2\nC) c", "B", "ответ «B» подходит к двум вариантам: напишите строку правильного целиком")]
    public void Options_that_cannot_be_played_say_why(string text, string answer, string expected) =>
        Assert.Equal([expected], Problems(QuestionType.Choice, text: text, answer: answer));

    [Fact]
    public void The_fingerprint_changes_with_everything_a_CSV_can_change()
    {
        var print = QuestionKey.Fingerprint(QuestionType.Text, QuestionDifficulty.Level1, "Q\r\nA", "a");

        Assert.Equal(8, print.Length);
        Assert.Equal(print, QuestionKey.Fingerprint(QuestionType.Text, QuestionDifficulty.Level1, " Q\nA ", "a "));
        Assert.Equal(5, new[]
        {
            print, QuestionKey.Fingerprint(QuestionType.Choice, QuestionDifficulty.Level1, "Q\nA", "a"),
            QuestionKey.Fingerprint(QuestionType.Text, QuestionDifficulty.Level2, "Q\nA", "a"),
            QuestionKey.Fingerprint(QuestionType.Text, QuestionDifficulty.Level1, "q\nA", "a"),
            QuestionKey.Fingerprint(QuestionType.Text, QuestionDifficulty.Level1, "Q\nA", "b"),
        }.Distinct().Count());
    }
}
