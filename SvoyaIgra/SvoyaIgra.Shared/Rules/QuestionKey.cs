namespace SvoyaIgra.Shared.Rules;

/// <summary>Two questions with one key are the same question: the case and extra white space do not count.</summary>
public static class QuestionKey
{
    /// <summary>With the answer, because questions with a picture often share their text ("Name the toy").</summary>
    public static string Of(string text, string answer) => $"{OfText(text)}\n{OfText(answer)}";

    public static string OfText(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}
