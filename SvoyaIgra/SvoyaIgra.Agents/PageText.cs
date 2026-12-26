using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SvoyaIgra.Agents;

/// <summary>The words of a page, to look for a quote in them.</summary>
public static partial class PageText
{
    /// <summary>With less than that the page is made by scripts, or is a "prove that you are human".</summary>
    private const int FewestLetters = 200;

    [GeneratedRegex(@"<!--.*?-->|<(script|style|noscript|template|svg|head)\b[^>]*>.*?</\1\s*>|<sup\b[^>]*reference[^>]*>.*?</sup\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 2000)]
    private static partial Regex NotText();

    [GeneratedRegex(@"<[^<>]*>", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Tag();

    [GeneratedRegex(@"charset\s*=\s*[""']?([\w-]+)", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Charset();

    static PageText() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // windows-1251

    /// <summary>
    /// Only letters and digits, without accents: neither the spaces nor the quotation marks, dashes, stresses and tags of a page
    /// say whether the quote is there. Null: the page has no text.
    /// </summary>
    public static string? OfHtml(string html)
    {
        var letters = Letters(WebUtility.HtmlDecode(Tag().Replace(NotText().Replace(html, " "), " ")));
        return letters.Length < FewestLetters ? null : letters;
    }

    public static string? OfPlain(string text) => Letters(text) is { Length: >= FewestLetters } letters ? letters : null;

    public static string Letters(string text)
    {
        var letters = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) letters.Append(char.ToLowerInvariant(c)); // "й" and "ё" lose their marks too, here and there
        return letters.ToString();
    }

    /// <param name="charset">Of the header; the page may say it itself.</param>
    public static string Decode(byte[] page, string? charset)
    {
        charset ??= Charset().Match(Encoding.Latin1.GetString(page, 0, Math.Min(page.Length, 4096))) is { Success: true } said ? said.Groups[1].Value : null;
        try
        {
            return (charset == null ? Encoding.UTF8 : Encoding.GetEncoding(charset.Trim('"', '\''))).GetString(page);
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8.GetString(page);
        }
    }
}
