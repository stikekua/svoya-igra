using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace SvoyaIgra.QuestionTool.Services;

/// <param name="Key">What an agent has to bring with every request.</param>
/// <param name="IsReviewOn">Agents see the questions of the bot too, while the access is on.</param>
public sealed record AgentSettings(bool IsOn, string Key, bool IsReviewOn = false)
{
    public static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
}

/// <summary>The access of agents as the user left it: a file of this user on this PC, because it holds the key.</summary>
public sealed class AgentSettingsStore(string path)
{
    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SvoyaIgra", "question-tool-agents.json");

    /// <summary>Without a readable file the access is off and the key is new.</summary>
    public AgentSettings Load()
    {
        try
        {
            if (JsonSerializer.Deserialize<AgentSettings>(File.ReadAllText(path)) is { Key.Length: > 0 } settings) return settings;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Off is always safe; turning it on writes the file again.
        }
        return new AgentSettings(false, AgentSettings.NewKey());
    }

    public void Save(AgentSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(settings));
    }
}

/// <param name="Value">Where agents find the program on this PC.</param>
public sealed record AgentPort(int Value)
{
    public const int Default = 5391;
}
