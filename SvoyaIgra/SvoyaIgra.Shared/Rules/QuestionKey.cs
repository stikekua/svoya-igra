using System.Security.Cryptography;
using System.Text;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Shared.Rules;

/// <summary>Two questions with one key are the same question: the case and extra white space do not count.</summary>
public static class QuestionKey
{
    /// <summary>With the answer, because questions with a picture often share their text ("Name the toy").</summary>
    public static string Of(string text, string answer) => $"{OfText(text)}\n{OfText(answer)}";

    /// <summary>Exactly this question: eight digits that change with its type, level, text or answer. Two databases have hardly ever the same Id with it.</summary>
    public static string Fingerprint(QuestionType type, QuestionDifficulty level, string text, string answer) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('\u001f', (int)type, (int)level, text.ReplaceLineEndings("\n").Trim(), answer.ReplaceLineEndings("\n").Trim()))))[..8];

    public static string OfText(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}
