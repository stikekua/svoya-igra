using System;

namespace SvoyaIgra.Game.Metadata
{
    /// <summary>One line of the cockpit's game log. A score line names its player apart, to show the name in the player's colour.</summary>
    public sealed record GameLogEntry(DateTime At, string Text, string PlayerName = null, string ColorCode = null);
}
