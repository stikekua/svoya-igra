using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Shared.Rules;

/// <summary>Which files a question and its answer have, by the type of the question: what the game shows and plays.</summary>
public static class QuestionFiles
{
    /// <summary>A series shows no more pictures than that.</summary>
    public const int MaxPictures = 4;

    /// <summary>The kind of the question's file; null: a question of this type shows none.</summary>
    public static MediaType? QuestionKind(QuestionType type) => type switch
    {
        QuestionType.Picture or QuestionType.PictureSeries or QuestionType.Choice => MediaType.Image,
        QuestionType.Musical => MediaType.Audio,
        QuestionType.Video => MediaType.Video,
        _ => null,
    };

    /// <summary>Without a file the question cannot be played. The picture of a Choice is optional.</summary>
    public static bool NeedsQuestionFile(QuestionType type) => type != QuestionType.Choice && QuestionKind(type) != null;

    public static int MaxFiles(QuestionType type, MultimediaForEnum place) =>
        place == MultimediaForEnum.Answer ? 1
        : type == QuestionType.PictureSeries ? MaxPictures
        : QuestionKind(type) == null ? 0 : 1;

    /// <summary>An answer has a kind of its own, whatever the question is.</summary>
    public static bool Accepts(QuestionType type, MultimediaForEnum place, MediaType kind) =>
        kind != MediaType.None && (place == MultimediaForEnum.Answer || kind == QuestionKind(type));

    /// <summary>The names the game shows, in its order.</summary>
    public static IReadOnlyList<string> Shown(QuestionType type, MultimediaForEnum place, IEnumerable<(string Name, MediaType Kind)> files) =>
        files.Where(f => Accepts(type, place, f.Kind)).Select(f => f.Name).Order(StringComparer.Ordinal).Take(MaxFiles(type, place)).ToList();
}
