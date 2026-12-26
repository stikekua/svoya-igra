using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>
/// The authors whose questions are not wanted in a game, by name: a setting of this user on this PC, because the bank itself
/// says nothing about it. Without one it is the author of the test topics.
/// </summary>
public sealed class BuilderSettings
{
    private sealed record Saved(IReadOnlyList<string>? UnwantedAuthors);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SvoyaIgra", "game-builder.json");

    private readonly string _path;

    public BuilderSettings(string path)
    {
        _path = path;
        try
        {
            if (JsonSerializer.Deserialize<Saved>(File.ReadAllText(path)) is { UnwantedAuthors: { } names }) UnwantedAuthors = names;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // As if nothing had been chosen yet.
        }
    }

    public IReadOnlyList<string> UnwantedAuthors { get; private set; } = ["Test"];

    public void Set(IEnumerable<string> unwantedAuthors)
    {
        UnwantedAuthors = unwantedAuthors.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        File.WriteAllText(_path, JsonSerializer.Serialize(new Saved(UnwantedAuthors), Json));
    }

    /// <summary>Those of this bank.</summary>
    public IReadOnlyCollection<int> IdsOf(IEnumerable<Dal.Dto.AuthorDto> authors) =>
        authors.Where(a => UnwantedAuthors.Contains(a.Name.Trim(), StringComparer.OrdinalIgnoreCase)).Select(a => a.Id).ToList();
}
