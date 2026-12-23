using System.Text.Json;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Shared.Themes;

/// <summary>The play screen settings of this PC: the chosen theme by name, and the host's own theme if there is one.</summary>
public sealed record PlayScreenThemeSettings(string Selected, PlayScreenTheme? Mine = null)
{
    public static PlayScreenThemeSettings Default { get; } = new(PlayScreenThemes.Classic.Name);

    /// <summary>The chosen theme; Classic if there is none of that name.</summary>
    public PlayScreenTheme Current =>
        Selected == PlayScreenThemes.MyTheme && Mine != null ? Mine
        : PlayScreenThemes.Ready.FirstOrDefault(t => t.Name == Selected) ?? PlayScreenThemes.Classic;
}

/// <summary>Reads and writes the settings as one JSON file; copy it to another PC to take My theme there.</summary>
public static class PlayScreenThemeStore
{
    /// <summary>Never throws: no file is the default, a damaged one is the default and the reason.</summary>
    public static (PlayScreenThemeSettings Settings, string? Error) Load(string path)
    {
        if (!File.Exists(path)) return (PlayScreenThemeSettings.Default, null);
        try
        {
            var settings = JsonSerializer.Deserialize<PlayScreenThemeSettings>(File.ReadAllText(path), GameResultsStore.JsonOptions);
            if (settings?.Selected == null) return (PlayScreenThemeSettings.Default, $"{path} is empty");
            if (settings.Mine is { } mine && !mine.IsValid())
                return (new PlayScreenThemeSettings(settings.Selected), $"{path}: my theme has a value that cannot be used");
            return (settings, null);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return (PlayScreenThemeSettings.Default, $"{path}: {e.Message}");
        }
    }

    public static void Save(string path, PlayScreenThemeSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, GameResultsStore.JsonOptions));
        File.Move(temp, path, overwrite: true);
    }
}
