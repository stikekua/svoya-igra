using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SvoyaIgra.Shared.Offline;

/// <summary>
/// A fingerprint of the board: which question is in which cell, the specials, Cat prices and the chosen final.
/// Text patches and played times are left out: an import writes them, so a second import must still match.
/// </summary>
public static class BoardHash
{
    public static string Compute(IEnumerable<PackageCell> cells)
    {
        var text = new StringBuilder();
        foreach (var c in cells.OrderBy(c => c.Round).ThenBy(c => c.TopicOrder).ThenBy(c => c.Level))
            text.AppendJoin('\u001f', new object?[] { c.Round, c.TopicOrder, c.Level, c.QuestionId, c.Special, c.CatPrice, c.IsChosen }
                    .Select(v => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""))
                .Append('\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
