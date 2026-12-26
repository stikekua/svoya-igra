using SvoyaIgra.Shared.Themes;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>The themes of the play screen on this PC, for the preview.</summary>
/// <param name="Path">The file of the Game (its Theme:Path); without it the Game shows the Classic theme.</param>
public sealed record GameThemes(string Path)
{
    public PlayScreenThemeSettings Load() => PlayScreenThemeStore.Load(Path).Settings;
}
