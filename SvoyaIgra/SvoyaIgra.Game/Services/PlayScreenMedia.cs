using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Game.Services;

/// <summary>The places of the play screen that play something. A view gives its player with <c>play:Media.Role</c>.</summary>
public enum MediaRole
{
    /// <summary>The intro of the game, of a round or of the final.</summary>
    Intro,
    /// <summary>The intro of a Cat or an Auction.</summary>
    Special,
    Music,
    Video,
    /// <summary>The sound or the video of an answer.</summary>
    Answer,
}

/// <summary>Sound and video on the play screen. Without a play screen the game goes on and the log says what was not played.</summary>
public interface IPlayScreenMedia
{
    void Play(MediaRole role, string path);

    /// <summary>These, or without any all of them and the music of the final.</summary>
    void Stop(params MediaRole[] roles);

    /// <summary>Stops it and takes the file away, so that nothing of it is left on the screen.</summary>
    void Clear(MediaRole role);

    void PlayFinalMusic();

    /// <summary>The play screen was closed.</summary>
    void Release();

    /// <summary>A line for the game log.</summary>
    event Action<string> Said;

    /// <summary>A file could not be played, not at the second try either.</summary>
    event Action<MediaRole> GaveUp;
}

public sealed class PlayScreenMedia : IPlayScreenMedia
{
    /// <summary>What a role should be playing now.</summary>
    private sealed class Wanted(string path)
    {
        public string Path { get; } = path;
        public bool TriedAgain { get; set; }
    }

    private readonly Dictionary<MediaRole, MediaElement> _elements = [];
    private readonly Dictionary<MediaRole, Wanted> _wanted = [];
    private SoundPlayer _finalMusic;

    public event Action<string> Said;
    public event Action<MediaRole> GaveUp;

    /// <summary>The player of a role, null without a play screen; for GameSmoke.</summary>
    public MediaElement Element(MediaRole role) => _elements.GetValueOrDefault(role);

    /// <summary>The file of the final's music once it was played; for GameSmoke.</summary>
    public string FinalMusicFile => _finalMusic?.SoundLocation;

    /// <summary>A view of the play screen has loaded its player. In the middle of an intro it plays the intro.</summary>
    public void Attach(MediaRole role, MediaElement element)
    {
        if (_elements.TryGetValue(role, out var old)) old.MediaFailed -= OnMediaFailed; // the same one is loaded again when its view comes back
        element.MediaFailed += OnMediaFailed;
        _elements[role] = element;
        if (role is MediaRole.Intro or MediaRole.Special && element.Source == null && _wanted.TryGetValue(role, out var wanted)) Start(element, wanted);
    }

    public void Play(MediaRole role, string path)
    {
        var wanted = _wanted[role] = new Wanted(path);
        if (_elements.TryGetValue(role, out var element)) Start(element, wanted);
        else Said?.Invoke($"The play screen is closed: {Path.GetFileName(path)} is not played");
    }

    public void Stop(params MediaRole[] roles)
    {
        if (roles.Length == 0) _finalMusic?.Stop();
        foreach (var role in roles.Length > 0 ? roles : Enum.GetValues<MediaRole>())
        {
            _wanted.Remove(role);
            if (_elements.TryGetValue(role, out var element)) element.Stop();
        }
    }

    public void Clear(MediaRole role)
    {
        Stop(role);
        if (_elements.TryGetValue(role, out var element)) element.Source = null;
    }

    public void PlayFinalMusic()
    {
        _finalMusic = new SoundPlayer(GameFiles.FinalMusic);
        _finalMusic.Play();
    }

    public void Release()
    {
        // Its players would go on with the sound. What was wanted stays: opened again during the same intro it plays on.
        foreach (var element in _elements.Values)
        {
            element.MediaFailed -= OnMediaFailed;
            element.Stop();
        }
        _elements.Clear();
    }

    private static void Start(MediaElement element, Wanted wanted)
    {
        element.Source = new Uri(wanted.Path, UriKind.RelativeOrAbsolute);
        element.Play();
    }

    private async void OnMediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        var (role, element) = _elements.FirstOrDefault(x => x.Value == sender);
        // The failure of a file already taken away or stopped.
        if (element?.Source == null || !_wanted.TryGetValue(role, out var wanted)) return;
        var reason = e.ErrorException?.Message;
        if (wanted.TriedAgain)
        {
            GiveUp(role, wanted, reason);
            return;
        }
        // The Windows player sometimes fails on a good file: once more, a moment later, before giving up.
        wanted.TriedAgain = true;
        Said?.Invoke($"{Path.GetFileName(wanted.Path)}: the player failed, once more");
        element.Source = null;
        await Task.Delay(300);
        if (!IsStill(role, wanted)) return; // stopped, or something else plays meanwhile
        Start(element, wanted);
        await Task.Delay(2500); // the second failure is not always told
        if (IsStill(role, wanted) && !element.NaturalDuration.HasTimeSpan) GiveUp(role, wanted, reason);
    }

    private bool IsStill(MediaRole role, Wanted wanted) => _wanted.TryGetValue(role, out var now) && now == wanted && _elements.ContainsKey(role);

    private void GiveUp(MediaRole role, Wanted wanted, string reason)
    {
        Said?.Invoke($"{Path.GetFileName(wanted.Path)} cannot be played: {reason}");
        Clear(role);
        GaveUp?.Invoke(role);
    }
}

/// <summary>The videos and the sound that come with the Game, next to the exe (Content in the .csproj).</summary>
public static class GameFiles
{
    public static string FinalMusic => Path.Combine(AppContext.BaseDirectory, "Resources", "Sounds", "FinalTime.wav");

    /// <summary>The intro video of a phase, or null.</summary>
    public static string IntroOf(GamePhaseEnum phase) => phase switch
    {
        GamePhaseEnum.GameIntro => Video("Intro.wmv"),
        GamePhaseEnum.FirstRoundIntro => Video("FirstRound.wmv"),
        GamePhaseEnum.SecondRoundIntro => Video("SecondRound.wmv"),
        GamePhaseEnum.ThirdRoundIntro => Video("ThirdRound.wmv"),
        GamePhaseEnum.FinalRoundIntro => Video("FinalRound.wmv"),
        _ => null,
    };

    /// <summary>The intro video of a Cat or an Auction, or null; a Daily Double has none.</summary>
    public static string IntroOf(SpecialityTypesEnum special) => special switch
    {
        SpecialityTypesEnum.Cat => Video("Cat.wmv"),
        SpecialityTypesEnum.Auction => Video("Auction.wmv"),
        _ => null,
    };

    private static string Video(string name) => Path.Combine(AppContext.BaseDirectory, "Resources", "Videos", name);
}
