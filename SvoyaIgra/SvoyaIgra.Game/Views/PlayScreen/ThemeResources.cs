using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using SvoyaIgra.Shared.Themes;

namespace SvoyaIgra.Game.Views.PlayScreen;

/// <summary>
/// A theme as resources of the play screen (and of the cockpit's preview): the views take every colour and font by
/// these keys with DynamicResource, so a new theme shows at once. The application has the Classic theme as a fallback, for
/// a view that looks for its colours before it is in a window; in a window the nearest theme wins.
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

    /// <summary>For views not in a window yet: without it each of them reports every missing key to the debugger.</summary>
    public static void AddFallback(Application application) => application.Resources.MergedDictionaries.Add(Of(PlayScreenThemes.Classic));

    private static ThemeDictionary Of(PlayScreenTheme t)
    {
        var line = t.GridLine == null ? 0 : 1; // two cells side by side: 2 px
        var border = t.TileBorder == null ? 0 : 4;
        var onBoard = t.QuestionOnBoard;
        return new ThemeDictionary
        {
            ["PlayBackground"] = Background(t),
            ["PlayPictureBackground"] = t.PictureBackground == null ? Brushes.Transparent
                : Freeze(new LinearGradientBrush(Stops(t.PictureBackground), new Point(0.5, 0), new Point(0.5, 1))),
            ["PlayBoard"] = t.Board == null ? Brushes.Transparent : LeftToRight(t.Board),
            ["PlayTile"] = Brush(t.Tile),
            ["PlayTileMargin"] = new Thickness(t.TileGap / 2),
            ["PlayTileBorder"] = Brush(t.TileBorder),
            ["PlayTileInnerBorder"] = t.TileBorder == null || t.Tile == null ? Brushes.Transparent : Freeze(new SolidColorBrush(Darker(ColorOf(t.Tile)))),
            ["PlayTileBorderThickness"] = new Thickness(border),
            // The panel of a question: a large tile, or the board itself.
            ["PlayQuestionTile"] = Brush(onBoard ? null : t.Tile),
            ["PlayQuestionTileBorderThickness"] = new Thickness(onBoard ? 0 : border),
            ["PlayAccent"] = Brush(t.Accent),
            ["PlayPictogramVisibility"] = t.Accent == null ? Visibility.Collapsed : Visibility.Visible,
            ["PlayPlainVisibility"] = t.Accent == null ? Visibility.Visible : Visibility.Collapsed,
            // The video of a Cat or an Auction keeps playing for its sound under the pictogram, without a place of its own.
            ["PlaySpecialVideoOpacity"] = t.Accent == null && !t.DrawnIntros ? 1.0 : 0.0,
            ["PlaySpecialVideoMaxHeight"] = t.Accent == null && !t.DrawnIntros ? double.PositiveInfinity : 1.0,
            ["PlayFlatIntroVisibility"] = t.DrawnIntros && t.Accent == null ? Visibility.Collapsed : Visibility.Visible,
            ["PlayIntroVideoOpacity"] = t.DrawnIntros ? 0.0 : 1.0,
            ["PlayDrawnIntroVisibility"] = t.DrawnIntros && t.Accent == null ? Visibility.Visible : Visibility.Collapsed,
            ["PlayGridLine"] = Brush(t.GridLine),
            ["PlayGridLineThickness"] = new Thickness(line),
            ["PlayTopic"] = Brush(t.Topic),
            ["PlayPrice"] = Brush(t.Price),
            ["PlayQuestion"] = Brush(t.Question),
            ["PlayIntroTopic"] = Brush(onBoard ? t.Question : t.Topic),
            ["PlayIntroPrice"] = Brush(onBoard ? t.Question : t.Price),
            ["PlayText"] = Brush(t.Text),
            // The right option of a question with options: the same green in every theme, white on it.
            ["PlayRight"] = Brush(PlayScreenTheme.Right),
            ["PlayRightText"] = Brush(PlayScreenTheme.RightText),
            // The zero line of the history: not the text colour, which may be a player's yellow.
            ["PlayAxis"] = t.Background.Average(ThemeColor.Luminance) < 0.4 ? Brushes.White : Brushes.Black,
            // The edge of a player's plate, bar and history line: a blue player must not sink into a dark blue background.
            ["PlayPlayerEdge"] = t.Background.Average(ThemeColor.Luminance) < 0.12 ? Brushes.White : Brushes.Black,
            ["PlayShadowVisibility"] = t.TextShadow ? Visibility.Visible : Visibility.Collapsed,
            ["PlayQuestionShadowVisibility"] = t.QuestionShadow ? Visibility.Visible : Visibility.Collapsed,
            ["PlayUppercaseTopics"] = t.UppercaseTopics,
            ["PlayRowsVisibility"] = t.TopicsInColumns ? Visibility.Collapsed : Visibility.Visible,
            ["PlayColumnsVisibility"] = t.TopicsInColumns ? Visibility.Visible : Visibility.Collapsed,
            // The studio around the board: the cells keep one size, the whole board is scaled into the frame; the players above
            // it get smaller on every screen, so they stay in one place when a question opens.
            ["PlayStudioFrameVisibility"] = t.StudioFrame ? Visibility.Visible : Visibility.Collapsed,
            ["PlayBoardTransform"] = t.StudioFrame ? Scaled(0.86, -19) : Transform.Identity,
            ["PlayPlayersTransform"] = t.StudioFrame ? Scaled(0.86, -27) : Transform.Identity,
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

    /// <summary>Around the middle of the element (its RenderTransformOrigin), then moved down by <paramref name="dy"/>.</summary>
    private static Transform Scaled(double scale, double dy)
    {
        var transform = new MatrixTransform(scale, 0, 0, scale, 0, dy);
        transform.Freeze();
        return transform;
    }

    private static FontFamily Embedded(string family) =>
        new(new Uri("pack://application:,,,/SvoyaIgra.Game;component/"), $"./Resources/Fonts/#{family}");

    private static Brush Background(PlayScreenTheme t)
    {
        if (t.BackgroundKind == ThemeBackground.Solid || t.Background.Count == 1) return Brush(t.Background[0]);
        var stops = Stops(t.Background);
        return Freeze(t.BackgroundKind == ThemeBackground.Radial
            ? new RadialGradientBrush(stops) { RadiusX = 0.7, RadiusY = 0.7 }
            : new LinearGradientBrush(stops, new Point(0, 0), new Point(1, 0.2)));
    }

    public static Brush LeftToRight(IReadOnlyList<string> colors) =>
        colors.Count == 1 ? Brush(colors[0]) : Freeze(new LinearGradientBrush(Stops(colors), new Point(0, 0.5), new Point(1, 0.4)));

    private static GradientStopCollection Stops(IReadOnlyList<string> colors) =>
        new(colors.Select((c, i) => new GradientStop(ColorOf(c), (double)i / Math.Max(1, colors.Count - 1))));

    private static Brush Brush(string? color) => color == null ? Brushes.Transparent : Freeze(new SolidColorBrush(ColorOf(color)));

    private static Color ColorOf(string color) => (Color)ColorConverter.ConvertFromString(color);

    private static Color Darker(Color c) => Color.FromRgb((byte)(c.R * 0.84), (byte)(c.G * 0.84), (byte)(c.B * 0.84));

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
