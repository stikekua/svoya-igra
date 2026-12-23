using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using SvoyaIgra.Shared.Themes;

namespace SvoyaIgra.Game.Views.PlayScreen;

/// <summary>
/// A theme as resources of the play screen (and of the cockpit's preview): the views take every colour and font by
/// these keys with DynamicResource, so a new theme shows at once. Nothing of it is in the application's resources.
/// </summary>
public static class ThemeResources
{
    private sealed class ThemeDictionary : ResourceDictionary;

    /// <summary>Replaces the theme of an element and everything in it.</summary>
    public static void Apply(FrameworkElement element, PlayScreenTheme theme)
    {
        var merged = element.Resources.MergedDictionaries;
        var old = merged.OfType<ThemeDictionary>().FirstOrDefault();
        var next = Of(theme);
        if (old == null) merged.Add(next);
        else merged[merged.IndexOf(old)] = next; // one change, one refresh
    }

    private static ThemeDictionary Of(PlayScreenTheme t)
    {
        var line = t.GridLine == null ? 0 : 1; // two cells side by side: 2 px
        var border = t.TileBorder == null ? 0 : 4;
        return new ThemeDictionary
        {
            ["PlayBackground"] = Background(t),
            ["PlayBoard"] = Brush(t.Board),
            ["PlayTile"] = Brush(t.Tile),
            ["PlayTileMargin"] = new Thickness(t.TileGap / 2),
            ["PlayTileBorder"] = Brush(t.TileBorder),
            ["PlayTileInnerBorder"] = t.TileBorder == null || t.Tile == null ? Brushes.Transparent : Freeze(new SolidColorBrush(Darker(ColorOf(t.Tile)))),
            ["PlayTileBorderThickness"] = new Thickness(border),
            ["PlayGridLine"] = Brush(t.GridLine),
            ["PlayGridLineThickness"] = new Thickness(line),
            ["PlayTopic"] = Brush(t.Topic),
            ["PlayPrice"] = Brush(t.Price),
            ["PlayQuestion"] = Brush(t.Question),
            ["PlayText"] = Brush(t.Text),
            // The zero line of the history: not the text colour, which may be a player's yellow.
            ["PlayAxis"] = t.Background.Average(ThemeColor.Luminance) < 0.4 ? Brushes.White : Brushes.Black,
            // The edge of a player's plate, bar and history line: a blue player must not sink into a dark blue background.
            ["PlayPlayerEdge"] = t.Background.Average(ThemeColor.Luminance) < 0.12 ? Brushes.White : Brushes.Black,
            ["PlayShadowVisibility"] = t.TextShadow ? Visibility.Visible : Visibility.Collapsed,
            ["PlayUppercaseTopics"] = t.UppercaseTopics,
            ["PlayBoardFont"] = FontOf(t.BoardFont),
            ["PlayBoardWeight"] = WeightOf(t.BoardFont, board: true),
            ["PlayQuestionFont"] = FontOf(t.QuestionFont),
            ["PlayQuestionWeight"] = WeightOf(t.QuestionFont, board: false),
        };
    }

    /// <summary>The embedded fonts have one weight each; it is asked for by its name, so WPF never thickens a letter itself.</summary>
    private static FontWeight WeightOf(ThemeFont font, bool board) => font switch
    {
        ThemeFont.SegoeUi => board ? FontWeights.Bold : FontWeights.Normal,
        ThemeFont.FiraSansCondensed => FontWeights.SemiBold,
        _ => FontWeights.Bold,
    };

    public static FontFamily FontOf(ThemeFont font) => font switch
    {
        ThemeFont.FiraSansCondensed => Embedded("Fira Sans Condensed"),
        ThemeFont.Oswald => Embedded("Oswald"),
        ThemeFont.Montserrat => Embedded("Montserrat"),
        _ => new FontFamily("Segoe UI"),
    };

    private static FontFamily Embedded(string family) =>
        new(new Uri("pack://application:,,,/SvoyaIgra.Game;component/"), $"./Resources/Fonts/#{family}");

    private static Brush Background(PlayScreenTheme t)
    {
        if (t.BackgroundKind == ThemeBackground.Solid || t.Background.Count == 1) return Brush(t.Background[0]);
        var stops = new GradientStopCollection(t.Background.Select((c, i) => new GradientStop(ColorOf(c), (double)i / (t.Background.Count - 1))));
        return Freeze(t.BackgroundKind == ThemeBackground.Radial
            ? new RadialGradientBrush(stops) { RadiusX = 0.7, RadiusY = 0.7 }
            : new LinearGradientBrush(stops, new Point(0, 0), new Point(1, 0.2)));
    }

    private static Brush Brush(string? color) => color == null ? Brushes.Transparent : Freeze(new SolidColorBrush(ColorOf(color)));

    private static Color ColorOf(string color) => (Color)ColorConverter.ConvertFromString(color);

    private static Color Darker(Color c) => Color.FromRgb((byte)(c.R * 0.84), (byte)(c.G * 0.84), (byte)(c.B * 0.84));

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
