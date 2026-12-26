using System.Globalization;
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
    /// Only letters and digits (<see cref="Letters"/>), without accents: neither the spaces nor the quotation marks, dashes, stresses and tags of a page
    /// say whether the quote is there. Null: the page has no text.
    /// </summary>
    public static string? OfHtml(string html)
    {
        var letters = Letters(WebUtility.HtmlDecode(Tag().Replace(NotText().Replace(html, " "), " ")));
        return letters.Length < FewestLetters ? null : letters;
    }

    public static string? OfPlain(string text) => Letters(text) is { Length: >= FewestLetters } letters ? letters : null;

    /// <summary>
    /// Between digits a point, a comma or a gap stays: "1,5" is not 15, and "1912, 15" not 191215. So does the minus of a number;
    /// only the spaces inside 1 500 000 go.
    /// </summary>
    public static string Letters(string text)
    {
        // The marks go first: long runs of them take minutes to normalize. What is no character cannot be normalized at all.
        var bare = new StringBuilder(text.Length);
        foreach (var c in text) if (IsCharacter(c)) bare.Append(c);
        text = bare.ToString().Normalize(NormalizationForm.FormD);

        var letters = new StringBuilder(text.Length);
        var last = -1; // the last letter or digit
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (!char.IsLetterOrDigit(c)) continue; // "й" and "ё" lose their marks too, here and there
            if (char.IsDigit(c))
            {
                var between = text.AsSpan(last + 1, i - last - 1);
                if (last >= 0 && char.IsDigit(text[last]))
                {
                    if (between is "." or ",") letters.Append('.');
                    else if (between.Length > 0 && !(between.IsWhiteSpace() && IsThousand(text, i))) letters.Append(' ');
                }
                else if (between.Length > 0 && between[^1] is '-' or '−' or '–' && (last < 0 || between.Length > 1)) letters.Append('-');
            }
            letters.Append(char.ToLowerInvariant(c));
            last = i;
        }
        return letters.ToString();
    }

    private static bool IsCharacter(char c) =>
        char.GetUnicodeCategory(c) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned);

    /// <summary>Three digits and no more.</summary>
    private static bool IsThousand(string text, int at) => at + 2 < text.Length && char.IsDigit(text[at + 1]) && char.IsDigit(text[at + 2]) && (at + 3 == text.Length || !char.IsDigit(text[at + 3]));

    /// <summary>Not in the middle of a number: "912" is not in "1912".</summary>
    public static bool Contains(string page, string quote)
    {
        static bool IsNumber(char c) => char.IsDigit(c) || c is '.' or '-';
        for (var at = page.IndexOf(quote, StringComparison.Ordinal); at >= 0; at = page.IndexOf(quote, at + 1, StringComparison.Ordinal))
            if (!(char.IsDigit(quote[0]) && at > 0 && IsNumber(page[at - 1])) && !(char.IsDigit(quote[^1]) && at + quote.Length < page.Length && IsNumber(page[at + quote.Length]))) return true;
        return false;
    }

    /// <param name="charset">Of the header; the page may say it itself.</param>
    public static string Decode(byte[] page, string? charset)
    {
        charset ??= Charset().Match(Encoding.Latin1.GetString(page, 0, Math.Min(page.Length, 4096))) is { Success: true } said ? said.Groups[1].Value : null;
        try
        {
            return (charset == null ? Encoding.UTF8 : Encoding.GetEncoding(charset.Trim('"', '\''))).GetString(page);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return Encoding.UTF8.GetString(page);
        }
    }
}
