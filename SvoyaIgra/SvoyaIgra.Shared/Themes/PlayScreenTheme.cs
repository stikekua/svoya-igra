namespace SvoyaIgra.Shared.Themes;

public enum ThemeBackground { Solid, Radial, Linear }

/// <summary>The fonts of the play screen: Segoe UI of Windows, the rest embedded in the Game.</summary>
public enum ThemeFont { SegoeUi, FiraSansCondensed, Oswald, Montserrat }

/// <summary>
/// How the play screen looks. Colours are "#RRGGBB"; no WPF here, so a theme is plain JSON and its contrast is testable.
/// Sizes are not part of a theme: a cell of the board has the same size in every one.
/// </summary>
public sealed record PlayScreenTheme
{
    /// <summary>The right option of a question with options and the text on it, in every theme.</summary>
    public const string Right = "#15803D", RightText = "#FFFFFF";

    public required string Name { get; init; }

    public ThemeBackground BackgroundKind { get; init; } = ThemeBackground.Solid;
    /// <summary>One colour, or the stops of the gradient: from the middle to the edges, or from left to right.</summary>
    public required IReadOnlyList<string> Background { get; init; }

    /// <summary>The whole screen behind the picture of a question, one colour or a gradient from top to bottom; null: the background.</summary>
    public IReadOnlyList<string>? PictureBackground { get; init; }

    /// <summary>The panel behind the tiles, one colour or a gradient from left to right; null: none.</summary>
    public IReadOnlyList<string>? Board { get; init; }
    /// <summary>The colour of a cell and of the panel under a question; null: they lie on the background.</summary>
    public string? Tile { get; init; }
    public string? TileBorder { get; init; }
    /// <summary>Taken from inside the cell, so it does not change its size.</summary>
    public double TileGap { get; init; }
    /// <summary>Lines between the cells; null: none.</summary>
    public string? GridLine { get; init; }

    public required string Topic { get; init; }
    public required string Price { get; init; }
    public required string Question { get; init; }
    /// <summary>Text straight on the background: topics preview, final strike, results, history.</summary>
    public required string Text { get; init; }

    /// <summary>
    /// The colour that picks out one topic (an auction's, the final). A theme with it shows pictograms on cubes: the
    /// final, an auction, a cat in a bag and a musical question; null: the old picture and videos.
    /// </summary>
    public string? Accent { get; init; }

    public ThemeFont BoardFont { get; init; }
    public ThemeFont QuestionFont { get; init; }
    /// <summary>A question lies straight on the board panel (or on the background, without a panel), not on a tile.</summary>
    public bool QuestionOnBoard { get; init; }
    /// <summary>A hard black shadow under the text of the board.</summary>
    public bool TextShadow { get; init; }
    /// <summary>The same under a question.</summary>
    public bool QuestionShadow { get; init; }
    /// <summary>Topic names on the board in capitals (a question never is: long text reads worse).</summary>
    public bool UppercaseTopics { get; init; }
    /// <summary>The board stands: topics are columns with their prices under them; false: topics are rows.</summary>
    public bool TopicsInColumns { get; init; }

    /// <summary>A studio around the board: beam, columns of light, steps. The board and the players are smaller to make room.</summary>
    public bool StudioFrame { get; init; }

    /// <summary>The intros of the game, the rounds, a cat and an auction are drawn and move; their videos play only for the sound.</summary>
    public bool DrawnIntros { get; init; }

    /// <summary>My theme: the ready theme it was made from; Reset goes back to it.</summary>
    public string? BasedOn { get; init; }

    /// <summary>What must be readable on what: the worst ratio of each pair (a gradient is as bad as its worst colour).</summary>
    public IReadOnlyList<(string What, double Ratio)> Contrasts()
    {
        IReadOnlyList<string> under = Tile == null ? Background : [Tile];
        IReadOnlyList<(string, double)> accent = Accent == null ? [] : [("Topics on the accent", ThemeColor.Contrast(Topic, Accent))];
        return
        [
            ("Topics", ThemeColor.WorstContrast(Topic, under)),
            ("Prices", ThemeColor.WorstContrast(Price, under)),
            ("Question", ThemeColor.WorstContrast(Question, QuestionOnBoard ? Board ?? Background : under)),
            ("Other text", ThemeColor.WorstContrast(Text, Background)),
            .. accent,
        ];
    }

    /// <summary>False for a theme read from a file somebody edited by hand: a colour that is not one, no background.</summary>
    public bool IsValid() =>
        Background is { Count: > 0 } && TileGap is >= 0 and <= 40
        && Enum.IsDefined(BackgroundKind) && Enum.IsDefined(BoardFont) && Enum.IsDefined(QuestionFont)
        && Background.Concat([Topic, Price, Question, Text]).All(ThemeColor.IsColor)
        && Board is null or { Count: > 0 } && (Board ?? []).All(ThemeColor.IsColor)
        && PictureBackground is null or { Count: > 0 } && (PictureBackground ?? []).All(ThemeColor.IsColor)
        && new[] { Tile, TileBorder, GridLine, Accent }.All(c => c == null || ThemeColor.IsColor(c));
}
