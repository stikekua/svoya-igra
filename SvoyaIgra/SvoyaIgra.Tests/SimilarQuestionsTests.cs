using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public sealed class SimilarQuestionsTests
{
    private int _id;

    private BankItem Item(string text, string answer, QuestionType type = QuestionType.Text, string lang = "ru") => new(++_id, lang, type, text, answer);

    private static string[] Found(params BankItem[] items) =>
        SimilarQuestions.Find(items).SelectMany(p => p.Value.Where(s => s.Id > p.Key).Select(s => $"{p.Key}-{s.Id} {s.Reason}")).Order().ToArray();

    [Fact]
    public void The_same_answer_is_similar_whatever_the_case_the_marks_and_the_remark_in_brackets()
    {
        Assert.Equal(["1-2 Answer", "1-3 Answer", "2-3 Answer"],
            Found(Item("Первый", "Денди (Dendy)"), Item("Второй", "«денди»."), Item("Третий", " ДЕНДИ ")));
        Assert.Equal(["4-5 Answer"], Found(Item("Q", "Ёлка"), Item("W", "елка")));
    }

    [Fact]
    public void Each_of_the_two_knows_the_other()
    {
        var found = SimilarQuestions.Find([Item("Q", "Прага"), Item("W", "Прага"), Item("E", "Рим")]);

        Assert.Equal([1, 2], found.Keys.Order());
        Assert.Equal(new SimilarQuestion(1, SimilarReason.Answer), Assert.Single(found[2]));
    }

    [Theory]
    [InlineData("5")]
    [InlineData("да")]
    [InlineData("Нет.")]
    public void An_answer_that_says_nothing_is_no_likeness(string answer) => Assert.Empty(Found(Item("Q", answer), Item("W", answer)));

    [Fact]
    public void Nearly_the_same_text_is_similar()
    {
        Assert.Equal(["1-2 Text"], Found(
            Item("Этот город каналов и гондол стоит на островах", "Венеция"),
            Item("Город каналов и гондол, который стоит на острове", "Венеция, Италия"),
            Item("Этот город стоит на семи холмах", "Рим")));
    }

    [Fact]
    public void Questions_with_files_often_share_their_text()
    {
        const string text = "Назовите эту игрушку из вашего детства";
        Assert.Empty(Found(Item(text, "Тамагочи", QuestionType.Picture), Item(text, "Бакуган", QuestionType.Picture)));
        Assert.Equal(["3-4 Answer"], Found(Item(text, "Тамагочи", QuestionType.Picture), Item("Q", "Тамагочи")));
    }

    [Fact]
    public void Another_language_is_another_question() => Assert.Empty(Found(Item("Q", "Nokia"), Item("Q", "Nokia", lang: "en")));

    [Fact]
    public void The_options_of_a_question_do_not_make_it_similar()
    {
        const string options = "\nA) Красное яблоко\nB) Зелёное яблоко\nC) Жёлтое яблоко";
        Assert.Empty(Found(Item("Что выпадет на рулетке сегодня?" + options, "Красное яблоко", QuestionType.Choice),
            Item("Какого цвета кровь дракона?" + options, "Зелёное яблоко", QuestionType.Choice)));
    }

    [Fact]
    public void One_question_asked_of_many_things_is_not_one_question()
    {
        Assert.Empty(Found(Item("Как называется столица Франции?", "Париж"), Item("Как называется столица Италии?", "Рим"),
            Item("В каком году родился Пушкин?", "1799"), Item("В каком году родился Гагарин?", "1934")));
        Assert.Equal(["5-6 Text"], Found(Item("Монетка в воздухе. Что сейчас выпадет?", "Орёл"), Item("Монетка в воздухе. Что сейчас выпадет?", "Решка")));
    }
}
