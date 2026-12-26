using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public class SpecialRuleTests
{
    private static string Text(SpecialKind kind, string? opener, string? player) =>
        SpecialRule.Text(new SpecialBid(kind, Price: 300, RoundPrices: [100, 200, 300, 400, 500]), opener, player);

    [Theory]
    [InlineData(SpecialKind.Cat, "Саша отдаёт кота сопернику, себе оставить нельзя. Кто получил кота, выбирает цену: 100 или 500. Отвечает только этот игрок.")]
    [InlineData(SpecialKind.Auction, "Торги начинает Саша, ставка от 300. Дальше повышают или пасуют, можно поставить все свои очки. Играет тот, кто поставил больше всех.")]
    [InlineData(SpecialKind.DailyDouble, "Играет только Саша. Ставка от 100 до 1500, даже если очков меньше. Неверный ответ отнимает ставку.")]
    public void Before_a_player_is_chosen_the_rule_names_who_opened_the_question(SpecialKind kind, string text) => Assert.Equal(text, Text(kind, "Саша", null));

    [Theory]
    [InlineData(SpecialKind.Cat, "Кто открыл вопрос, отдаёт кота сопернику, себе оставить нельзя. Кто получил кота, выбирает цену: 100 или 500. Отвечает только этот игрок.")]
    [InlineData(SpecialKind.Auction, "Торги начинает тот, кто открыл вопрос, ставка от 300. Дальше повышают или пасуют, можно поставить все свои очки. Играет тот, кто поставил больше всех.")]
    [InlineData(SpecialKind.DailyDouble, "Играет только тот, кто открыл вопрос. Ставка от 100 до 1500, даже если очков меньше. Неверный ответ отнимает ставку.")]
    public void When_it_is_not_known_who_opened_the_question_the_rule_has_no_name(SpecialKind kind, string text) => Assert.Equal(text, Text(kind, null, null));

    [Theory]
    [InlineData(SpecialKind.Cat, "Аня выбирает цену: 100 или 500. Отвечает только Аня. Неверный ответ отнимает эту цену.")]
    [InlineData(SpecialKind.Auction, "Аня играет за свою ставку, от 300. Отвечает только Аня. Неверный ответ отнимает ставку.")]
    [InlineData(SpecialKind.DailyDouble, "Играет только Аня. Ставка от 100 до 1500, даже если очков меньше. Неверный ответ отнимает ставку.")]
    public void Once_a_player_is_chosen_the_rule_is_about_that_player(SpecialKind kind, string text) => Assert.Equal(text, Text(kind, "Саша", "Аня"));
}
