namespace SvoyaIgra.Shared.Themes;

/// <summary>The ready themes, in the order the cockpit lists them.</summary>
public static class PlayScreenThemes
{
    /// <summary>The name of the host's own theme.</summary>
    public const string MyTheme = "My theme";

    /// <summary>The look of the game before themes; the default.</summary>
    public static PlayScreenTheme Classic { get; } = new()
    {
        Name = "Classic",
        Background = ["#1477DC"],
        GridLine = "#FFF900",
        Topic = "#FFF900", Price = "#FFF900", Question = "#FFF900", Text = "#FFF900",
        BoardFont = ThemeFont.SegoeUi, QuestionFont = ThemeFont.SegoeUi,
    };

    public static IReadOnlyList<PlayScreenTheme> Ready { get; } =
    [
        Classic,
        new()
        {
            Name = "TV studio",
            BackgroundKind = ThemeBackground.Radial, Background = ["#0109AA", "#010451"],
            GridLine = "#8F8568",
            Topic = "#F8E49C", Price = "#F8E49C", Question = "#F8E49C", Text = "#F8E49C",
            BoardFont = ThemeFont.FiraSansCondensed, QuestionFont = ThemeFont.FiraSansCondensed,
            DrawnIntros = true,
        },
        new()
        {
            Name = "Jeopardy",
            BackgroundKind = ThemeBackground.Linear, Background = ["#0B0F3A", "#05060F", "#05060F", "#0B0F3A"],
            PictureBackground = ["#0A70DB", "#1E8EFB", "#016DDC", "#0058C7", "#0146B2", "#02389E"],
            Tile = "#04128F", TileGap = 10,
            Topic = "#FFFFFF", Price = "#FFA440", Question = "#FFFFFF", Text = "#FFFFFF",
            BoardFont = ThemeFont.Oswald, QuestionFont = ThemeFont.FiraSansCondensed,
            TextShadow = true, QuestionShadow = true, UppercaseTopics = true, TopicsInColumns = true, StudioFrame = true,
        },
        new()
        {
            Name = "2024",
            BackgroundKind = ThemeBackground.Linear, Background = ["#000F18", "#02404B", "#1F5563"],
            Tile = "#AD9AA3", TileBorder = "#DEB6CD", TileGap = 12,
            Topic = "#0E0713", Price = "#0E0713", Question = "#FFBF67", Text = "#FFFFFF", Accent = "#FF8A1E",
            BoardFont = ThemeFont.Montserrat, QuestionFont = ThemeFont.Montserrat,
            QuestionOnBoard = true, QuestionShadow = true, UppercaseTopics = true,
        },
    ];
}
