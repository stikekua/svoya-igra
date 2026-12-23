using System;
using Microsoft.Extensions.Options;
using SvoyaIgra.Shared.Themes;

namespace SvoyaIgra.Game.Services;

public sealed class PlayScreenThemeOptions
{
    /// <summary>The play screen settings of this PC (Theme:Path); copy the file to take My theme to another PC.</summary>
    public string Path { get; set; } = @"C:\SvoyaIgra\playscreen-theme.json";
}

/// <summary>The theme of the play screen: chosen in the cockpit, applied at once, kept in a file of this PC.</summary>
public sealed class PlayScreenThemeService
{
    private readonly string _path;

    public PlayScreenThemeService(IOptions<PlayScreenThemeOptions> options)
    {
        _path = options.Value.Path;
        (Settings, Error) = PlayScreenThemeStore.Load(_path);
    }

    public PlayScreenThemeSettings Settings { get; private set; }
    public PlayScreenTheme Current => Settings.Current;

    /// <summary>Why the file could not be read or written; the game goes on without it.</summary>
    public string? Error { get; private set; }

    public event Action? Changed;

    public void Select(string name)
    {
        if (name != Settings.Selected) Set(Settings with { Selected = name });
    }

    /// <summary>Keeps the host's own theme and shows it.</summary>
    public void SaveMine(PlayScreenTheme mine) =>
        Set(new PlayScreenThemeSettings(PlayScreenThemes.MyTheme, mine with { Name = PlayScreenThemes.MyTheme }));

    private void Set(PlayScreenThemeSettings settings)
    {
        Settings = settings;
        try
        {
            PlayScreenThemeStore.Save(_path, settings);
            Error = null;
        }
        catch (Exception e) { Error = $"The theme is not saved: {e.Message}"; }
        Changed?.Invoke();
    }
}
