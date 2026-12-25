using System.Text.Json;
using System.Text.Json.Serialization;

namespace SvoyaIgra.Shared.GameResults;

/// <summary>Reads and writes results files: one JSON file per game, named by start time and session Id.</summary>
public static class GameResultsStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, // a closed question has no player or score
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string FileName(GameResultsFile results) =>
        $"{results.StartedAt.ToLocalTime():yyyy-MM-dd_HHmm}_{results.SessionId}.json";

    /// <summary>The cockpit log of a game: next to its results file, same name, ".log.txt" instead of ".json".</summary>
    public static string LogFileName(GameResultsFile results) => FileName(results)[..^".json".Length] + ".log.txt";

    /// <summary>
    /// Writes the whole file through a temporary one, so a crash in the middle of a write leaves the
    /// previous version intact. Returns the path.
    /// </summary>
    public static string Save(string folder, GameResultsFile results)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, FileName(results));
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(results, JsonOptions));
        File.Move(temp, path, overwrite: true);
        return path;
    }

    public static GameResultsFile Load(string path) => Parse(File.ReadAllText(path), path);

    /// <param name="path">Where it is from, for the message when it cannot be read.</param>
    public static GameResultsFile Parse(string json, string path)
    {
        var results = JsonSerializer.Deserialize<GameResultsFile>(json, JsonOptions)
            ?? throw new InvalidDataException($"{path} is empty");
        if (results.Format > GameResultsFile.CurrentFormat)
            throw new InvalidDataException($"{path} has results format {results.Format}; this version reads up to {GameResultsFile.CurrentFormat}");
        return results;
    }

    /// <summary>Board cells (round, topic row, level) of every question in the file that has its cell; none for format 1.</summary>
    public static IEnumerable<(int Round, int TopicOrder, int Level)> PlayedCells(this GameResultsFile results) =>
        results.Events
            .Where(e => e.Question is { TopicOrder: not null, Level: not null })
            .Select(e => (e.Round, e.Question!.TopicOrder!.Value, e.Question.Level!.Value))
            .Distinct();

    /// <summary>The newest results file of a session in the folder, or null.</summary>
    public static GameResultsFile? FindSession(string folder, Guid sessionId)
    {
        if (!Directory.Exists(folder)) return null;
        var path = Directory.EnumerateFiles(folder, $"*_{sessionId}.json")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        return path == null ? null : Load(path);
    }
}
