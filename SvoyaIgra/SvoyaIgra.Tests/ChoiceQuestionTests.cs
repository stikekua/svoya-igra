using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Tests;

public sealed class ChoiceQuestionTests
{
    private const string Rivers = "Самая длинная река?\nA) Нил\nB) Амазонка\nC) Волга\nD) Янцзы";

    [Theory]
    [InlineData("Амазонка")]
    [InlineData("  амазонка ")]
    [InlineData("Амазонка.")]
    [InlineData("B")]
    [InlineData("b)")]
    [InlineData("B) Амазонка")]
    public void The_answer_is_the_text_of_an_option_or_its_mark(string answer)
    {
        var choice = ChoiceQuestion.Parse(Rivers, answer, out var problem);

        Assert.Null(problem);
        Assert.Equal("Самая длинная река?", choice!.Text);
        Assert.Equal(["Нил", "Амазонка", "Волга", "Янцзы"], choice.Options);
        Assert.Equal(1, choice.RightIndex);
    }

    [Theory]
    [InlineData("Вопрос\r\nв две строки\r\n\r\nА. Нил\r\nБ. Амазонка\r\nВ. Волга\r\n")]
    [InlineData("Вопрос\nв две строки\n1) Нил\n2)Амазонка\n3) Волга")]
    [InlineData("Вопрос\nв две строки\n- Нил\n- Амазонка\n- Волга\n\n")]
    public void Marks_may_be_letters_digits_or_dashes(string text)
    {
        var choice = ChoiceQuestion.Parse(text, "Амазонка", out var problem);

        Assert.Null(problem);
        Assert.Equal("Вопрос\nв две строки", choice!.Text);
        Assert.Equal(["Нил", "Амазонка", "Волга"], choice.Options);
    }

    [Fact]
    public void Look_alike_letters_are_not_mixed_up()
    {
        // The Cyrillic В is the third mark; a Latin B is none of them, not the second.
        const string text = "Вопрос\nА) Нил\nБ) Амазонка\nВ) Волга";
        Assert.Equal(2, ChoiceQuestion.Parse(text, "В", out _)!.RightIndex);
        Assert.Null(ChoiceQuestion.Parse(text, "B", out var problem));
        Assert.Contains("none of the options", problem);
    }

    [Fact]
    public void A_number_that_is_an_option_and_a_mark_needs_the_whole_line()
    {
        const string text = "Сколько?\n1) 3\n2) 1\n3) 7";
        Assert.Null(ChoiceQuestion.Parse(text, "1", out var problem));
        Assert.Contains("two options", problem);
        Assert.Equal(1, ChoiceQuestion.Parse(text, "2) 1", out _)!.RightIndex);
        Assert.Equal(2, ChoiceQuestion.Parse(text, "7", out _)!.RightIndex);
    }

    [Fact]
    public void A_decimal_number_or_a_sentence_is_not_an_option()
    {
        var choice = ChoiceQuestion.Parse("Высота\n3.5 метра. Что это?\nA) Дом\nB) Дерево\nC) Жираф", "C", out _);
        Assert.Equal("Высота\n3.5 метра. Что это?", choice!.Text);
        Assert.Equal(3, choice.Options.Count);
    }

    [Theory]
    [InlineData("Только текст", "it has 0")]
    [InlineData("Вопрос\nA) Нил\nB) Амазонка", "it has 2")]
    [InlineData("Вопрос\nA) 1\nB) 2\nC) 3\nD) 4\nE) 5", "it has 5")]
    [InlineData("A) Нил\nB) Амазонка\nC) Волга", "no question text")]
    [InlineData("Вопрос\nA) Нил\nB) нил\nC) Амазонка", "the same")]
    [InlineData("Вопрос\nA) Нил\nB) Обь\nC) Волга", "none of the options")]
    [InlineData(null, "it has 0")]
    public void What_cannot_be_played_says_why(string? text, string expected)
    {
        Assert.Null(ChoiceQuestion.Parse(text, "Амазонка", out var problem));
        Assert.Contains(expected, problem);
        Assert.Equal(problem, ChoiceQuestion.ProblemOf(QuestionType.Choice, text, "Амазонка"));
        Assert.Null(ChoiceQuestion.ProblemOf(QuestionType.Text, text, "Амазонка"));
    }
}
