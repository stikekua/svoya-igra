using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Shared.Rules;

/// <summary>
/// The rule of a special question in words, for the host to tell the players: in Russian, the language of the game. It names
/// who opened the question until a player is chosen, then that player.
/// </summary>
public static class SpecialRule
{
    /// <param name="opener">Whose turn it was; null when it is not known.</param>
    /// <param name="player">Who plays the question; null until the host has chosen.</param>
    public static string Text(SpecialBid bid, string? opener, string? player) => bid.Kind switch
    {
        SpecialKind.Auction => player == null
            ? $"Торги начинает {opener ?? "тот, кто открыл вопрос"}, ставка от {bid.Lowest}. Дальше повышают или пасуют, можно поставить все свои очки. Играет тот, кто поставил больше всех."
            : $"{player} играет за свою ставку, от {bid.Lowest}. Отвечает только {player}. Неверный ответ отнимает ставку.",
        SpecialKind.DailyDouble =>
            $"Играет только {player ?? opener ?? "тот, кто открыл вопрос"}. Ставка от {bid.Lowest} до {bid.Highest}, даже если очков меньше. Неверный ответ отнимает ставку.",
        _ => player == null
            ? $"{opener ?? "Кто открыл вопрос,"} отдаёт кота сопернику, себе оставить нельзя. Кто получил кота, выбирает цену: {bid.Lowest} или {bid.Highest}. Отвечает только этот игрок."
            : $"{player} выбирает цену: {bid.Lowest} или {bid.Highest}. Отвечает только {player}. Неверный ответ отнимает эту цену.",
    };
}
