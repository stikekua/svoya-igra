using System.Text.RegularExpressions;

namespace SvoyaIgra.Shared.Themes;

public static partial class ThemeColor
{
    /// <summary>WCAG AA for normal text; below it the cockpit warns.</summary>
    public const double GoodContrast = 4.5;

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex ColorPattern();

    public static bool IsColor(string? color) => color != null && ColorPattern().IsMatch(color);

    /// <summary>WCAG contrast ratio of two colours: 1 (the same) to 21 (black on white).</summary>
    public static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    public static double WorstContrast(string text, IEnumerable<string> under) => under.Min(u => Contrast(text, u));

    /// <summary>Relative luminance: 0 black, 1 white.</summary>
    public static double Luminance(string color)
    {
        double Channel(int at)
        {
            var c = Convert.ToInt32(color.Substring(at, 2), 16) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }
}
