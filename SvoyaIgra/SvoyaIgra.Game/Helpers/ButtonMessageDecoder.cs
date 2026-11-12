using System;
using System.Collections.Generic;
using System.Linq;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Game.Helpers;

public static class ButtonMessageDecoder
{
    public const string EmptyMessage = "1;0;0;0;0";

    /// <summary>The player of the selected slot; Nobody for an empty slot or a button above the game's players.</summary>
    public static PlayerIndexEnum GetSelectedPlayerIndex(string message, int playerCount)
    {
        var (queue, selected) = Parse(message);
        return ToPlayer(queue[selected - 1], playerCount);
    }

    /// <summary>
    /// Players in the order they pressed, and the 1-based position in that list of the one selected now (0: nobody).
    /// A button above the game's players (a spare button in a 2- or 3-player game) is left out; when the server has
    /// selected it, nobody is selected.
    /// </summary>
    public static (IReadOnlyList<PlayerIndexEnum> Players, int Selected) GetQueue(string message, int playerCount)
    {
        var (queue, selected) = Parse(message);
        var all = queue.Select(b => ToPlayer(b, playerCount)).ToList();
        var current = selected >= 1 && selected <= all.Count ? all[selected - 1] : PlayerIndexEnum.Nobody;
        var players = all.Where(p => p != PlayerIndexEnum.Nobody).ToList();
        return (players, current == PlayerIndexEnum.Nobody ? 0 : players.IndexOf(current) + 1);
    }

    private static (ButtonEnum[] Queue, int Selected) Parse(string message)
    {
        const char separator = ';';
        var buttonsIndexes = message.Split(separator);

        var qIndex = Convert.ToInt32(buttonsIndexes[0]);

        var queue = buttonsIndexes
            .Skip(1).Take(4)
            .Select(Enum.Parse<ButtonEnum>).ToArray();
        return (queue, qIndex);
    }

    private static PlayerIndexEnum ToPlayer(ButtonEnum button, int playerCount)
    {
        var player = button switch
        {
            ButtonEnum.Red => PlayerIndexEnum.Red,
            ButtonEnum.Green => PlayerIndexEnum.Green,
            ButtonEnum.Blue => PlayerIndexEnum.Blue,
            ButtonEnum.Yellow => PlayerIndexEnum.Yellow,
            _ => PlayerIndexEnum.Nobody,
        };
        return (int)player < playerCount ? player : PlayerIndexEnum.Nobody;
    }
}
