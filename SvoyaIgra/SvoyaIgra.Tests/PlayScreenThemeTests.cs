using SvoyaIgra.Shared.Themes;

namespace SvoyaIgra.Tests;

public sealed class PlayScreenThemeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"svoyaigra-themes-{Guid.NewGuid():N}");
    private string FilePath => Path.Combine(_folder, "theme.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData("#000000", "#FFFFFF", 21)]
    [InlineData("#FFFFFF", "#000000", 21)]
    [InlineData("#1477DC", "#1477DC", 1)]
    [InlineData("#FFF900", "#1477DC", 4.0)]
    public void Contrast_is_the_WCAG_ratio(string a, string b, double expected) =>
        Assert.Equal(expected, ThemeColor.Contrast(a, b), 1);

    [Fact]
    public void Every_ready_theme_is_valid_and_has_its_own_name()
    {
        Assert.Equal(["Classic", "TV studio", "Jeopardy", "2024"], PlayScreenThemes.Ready.Select(t => t.Name));
        Assert.All(PlayScreenThemes.Ready, t => Assert.True(t.IsValid(), t.Name));
        Assert.True(ThemeColor.Contrast(PlayScreenTheme.Right, PlayScreenTheme.RightText) >= 4.5);
        Assert.Equal(["Jeopardy"], PlayScreenThemes.Ready.Where(t => t.TopicsInColumns).Select(t => t.Name));
        Assert.Equal(["Jeopardy"], PlayScreenThemes.Ready.Where(t => t.StudioFrame).Select(t => t.Name));
        Assert.False((PlayScreenThemes.Classic with { PictureBackground = ["blue"] }).IsValid());
        Assert.False((PlayScreenThemes.Classic with { PictureBackground = [] }).IsValid());
        Assert.DoesNotContain(PlayScreenThemes.MyTheme, PlayScreenThemes.Ready.Select(t => t.Name));
    }

    [Fact]
    public void Every_new_theme_is_readable()
    {
        foreach (var theme in PlayScreenThemes.Ready.Where(t => t != PlayScreenThemes.Classic))
            Assert.All(theme.Contrasts(), c => Assert.True(c.Ratio >= ThemeColor.GoodContrast, $"{theme.Name}: {c.What} {c.Ratio:0.0}"));
    }

    [Fact]
    public void A_gradient_counts_by_its_worst_color_and_tiles_hide_the_background()
    {
        var theme = PlayScreenThemes.Classic with { Background = ["#000000", "#FFFFFF"], Topic = "#FFFFFF", Text = "#FFFFFF" };
        Assert.Equal(1, theme.Contrasts().Single(c => c.What == "Topics").Ratio, 1);

        theme = theme with { Tile = "#000000" };
        Assert.Equal(21, theme.Contrasts().Single(c => c.What == "Topics").Ratio, 1);
        Assert.Equal(1, theme.Contrasts().Single(c => c.What == "Other text").Ratio, 1);

        theme = theme with { Question = "#FFFFFF", Board = ["#000000", "#FFFFFF"], QuestionOnBoard = true };
        Assert.Equal(1, theme.Contrasts().Single(c => c.What == "Question").Ratio, 1);
    }

    [Fact]
    public void Settings_come_back_from_the_file()
    {
        var mine = PlayScreenThemes.Ready[3] with { Name = PlayScreenThemes.MyTheme, BasedOn = "2024", Topic = "#123456" };
        PlayScreenThemeStore.Save(FilePath, new PlayScreenThemeSettings(PlayScreenThemes.MyTheme, mine));

        var (settings, error) = PlayScreenThemeStore.Load(FilePath);

        Assert.Null(error);
        Assert.Equal(PlayScreenThemes.MyTheme, settings.Current.Name);
        Assert.Equal(mine.Background, settings.Mine!.Background);
        Assert.Equal(mine.Board, settings.Mine.Board);
        Assert.Equal(mine, settings.Mine with { Background = mine.Background, Board = mine.Board });
    }

    [Fact]
    public void No_file_is_Classic_without_an_error()
    {
        var (settings, error) = PlayScreenThemeStore.Load(FilePath);
        Assert.Null(error);
        Assert.Same(PlayScreenThemes.Classic, settings.Current);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"selected\": \"Jeop")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{ \"selected\": \"My theme\", \"mine\": { \"name\": \"My theme\" } }")]
    [InlineData("{ \"selected\": \"My theme\", \"mine\": { \"name\": \"My theme\", \"background\": [\"red\"], \"topic\": \"#FFFFFF\", \"price\": \"#FFFFFF\", \"question\": \"#FFFFFF\", \"text\": \"#FFFFFF\" } }")]
    public void A_damaged_file_is_Classic_with_the_reason(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, content);

        var (settings, error) = PlayScreenThemeStore.Load(FilePath);

        Assert.NotNull(error);
        Assert.Same(PlayScreenThemes.Classic, settings.Current);
    }

    [Fact]
    public void An_unknown_theme_name_is_Classic()
    {
        PlayScreenThemeStore.Save(FilePath, new PlayScreenThemeSettings("Gone"));
        Assert.Same(PlayScreenThemes.Classic, PlayScreenThemeStore.Load(FilePath).Settings.Current);
    }
}
