using System.Text.RegularExpressions;
using SvoyaIgra.MultimediaProvider.Helpers;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.MultimediaProvider.Services;

public sealed record MediaFile(MultimediaForEnum For, string Name, MediaType Kind);

/// <summary>A change that cannot be made; the message is for the user, in Russian.</summary>
public sealed class MediaRefusedException(string message) : Exception(message);

/// <summary>
/// Changes the files of a question. Every change builds a new folder and returns its Id, the old one stays as it was: another
/// question may use it, a game may be playing from it, and a failure half way changes nothing. The caller switches the
/// question to the new Id.
/// </summary>
public sealed partial class QuestionMedia(IMultimediaStore store)
{
    /// <param name="Name">The name in the new folder.</param>
    private sealed record Part(MultimediaForEnum For, string Name, Func<Stream> Open);

    public static MediaType KindOf(string fileName) =>
        new FileExtensionMediaTypeProvider().TryGetMediaType(fileName, out var kind) ? kind : MediaType.None;

    public async Task<IReadOnlyList<MediaFile>> ListAsync(string? multimediaId, CancellationToken cancellationToken = default) =>
        MultimediaIds.IsEmpty(multimediaId) ? []
            : (await store.ListAsync(multimediaId!, cancellationToken)).Select(f => new MediaFile(f.For, f.Name, KindOf(f.Name))).ToList();

    /// <summary>The files take the place of the one that is there; in a series of pictures they come after it.</summary>
    /// <param name="replaces">Also in a series what is there goes, and the files come in the order they are given in.</param>
    public async Task<string> WithFilesAsync(QuestionType type, string? multimediaId, MultimediaForEnum place,
        IReadOnlyList<string> sourcePaths, CancellationToken cancellationToken = default, bool replaces = false)
    {
        var most = QuestionFiles.MaxFiles(type, place);
        if (most == 0) throw new MediaRefusedException("У текстового вопроса нет файла вопроса: игра его не покажет");
        if (sourcePaths.Count == 0) throw new MediaRefusedException("Это не файл");
        if (sourcePaths.FirstOrDefault(p => !File.Exists(p)) is { } missing)
            throw new MediaRefusedException($"Это не файл: {Path.GetFileName(missing)}");
        if (most == 1 && sourcePaths.Count > 1) throw new MediaRefusedException("Перетащите один файл");
        if (sourcePaths.FirstOrDefault(p => !QuestionFiles.Accepts(type, place, KindOf(p))) is { } wrong)
            throw new MediaRefusedException($"{Path.GetFileName(wrong)}: сюда нужен файл другого вида ({Expected(type, place)})");

        var files = await ListAsync(multimediaId, cancellationToken);
        var kept = most > 1 && !replaces ? Shown(type, place, files) : [];
        if (kept.Count + sourcePaths.Count > most) throw new MediaRefusedException($"В серии может быть не больше {most} картинок");

        var parts = kept.Select(name => (Name: name, Open: Stored(multimediaId!, place, name)))
            .Concat((replaces ? sourcePaths : InOrder(sourcePaths)).Select(path => (Name: path, Open: (Func<Stream>)(() => File.OpenRead(path))))).ToList();
        return await BuildAsync([.. OtherPlace(multimediaId, place, files), .. Named(type, place, parts)], cancellationToken);
    }

    /// <summary>Windows gives dropped files with the one under the mouse first; people number them: 2 comes before 10.</summary>
    private static IEnumerable<string> InOrder(IEnumerable<string> paths) =>
        paths.OrderBy(p => Digits().Replace(Path.GetFileName(p).ToLowerInvariant(), m => m.Value.PadLeft(12, '0')), StringComparer.Ordinal);

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <summary>A picture of a series changes places with the one before it.</summary>
    public async Task<string> WithFileAheadAsync(QuestionType type, string? multimediaId, MultimediaForEnum place, string fileName, CancellationToken cancellationToken = default)
    {
        var files = await ListAsync(multimediaId, cancellationToken);
        var names = Shown(type, place, files).ToList();
        var index = names.IndexOf(fileName);
        if (index < 1) throw new MediaRefusedException($"{fileName} и так первая");
        (names[index - 1], names[index]) = (names[index], names[index - 1]);
        var parts = names.Select(name => (Name: name, Open: Stored(multimediaId!, place, name))).ToList();
        return await BuildAsync([.. OtherPlace(multimediaId, place, files), .. Named(type, place, parts)], cancellationToken);
    }

    /// <summary>
    /// Empties the place, or takes one picture out of a series: a file the game did not show must not come up instead.
    /// Returns <see cref="MultimediaIds.Empty"/> when nothing is left.
    /// </summary>
    public async Task<string> WithoutFileAsync(QuestionType type, string? multimediaId, MultimediaForEnum place, string fileName,
        CancellationToken cancellationToken = default)
    {
        var files = await ListAsync(multimediaId, cancellationToken);
        var kept = QuestionFiles.MaxFiles(type, place) > 1 ? Shown(type, place, files).Where(name => name != fileName) : [];
        var parts = kept.Select(name => (Name: name, Open: Stored(multimediaId!, place, name))).ToList();
        return await BuildAsync([.. OtherPlace(multimediaId, place, files), .. Named(type, place, parts)], cancellationToken);
    }

    public async Task<string> CopyAsync(string multimediaId, CancellationToken cancellationToken = default) =>
        await BuildAsync((await ListAsync(multimediaId, cancellationToken)).Select(f => new Part(f.For, f.Name, Stored(multimediaId, f.For, f.Name))).ToList(),
            cancellationToken);

    /// <summary>Files of another store in a new folder of this one. A question that shows no file does not get one.</summary>
    /// <returns><see cref="MultimediaIds.Empty"/> when there is none.</returns>
    public async Task<string> CopyFromAsync(IMultimediaStore source, QuestionType type, IReadOnlyList<(string MultimediaId, MultimediaForEnum For, string Name)> files,
        CancellationToken cancellationToken = default)
    {
        var parts = new List<Part>();
        foreach (var place in files.Where(f => QuestionFiles.MaxFiles(type, f.For) > 0).GroupBy(f => f.For))
        {
            var fetched = new List<(string Name, Func<Stream> Open)>();
            foreach (var (id, _, name) in place)
            {
                if (!QuestionFiles.Accepts(type, place.Key, KindOf(name))) throw new MediaRefusedException($"{name}: сюда нужен файл другого вида ({Expected(type, place.Key)})");
                var path = await Task.Run(() => source.FetchAsync(id, place.Key, name, cancellationToken), cancellationToken) ?? throw new IOException($"Файла {name} нет в хранилище, откуда он берётся");
                fetched.Add((name, () => File.OpenRead(path)));
            }
            parts.AddRange(Named(type, place.Key, fetched));
        }
        return await BuildAsync(parts, cancellationToken);
    }

    private static IReadOnlyList<string> Shown(QuestionType type, MultimediaForEnum place, IEnumerable<MediaFile> files) =>
        QuestionFiles.Shown(type, place, files.Where(f => f.For == place).Select(f => (f.Name, f.Kind)));

    private IEnumerable<Part> OtherPlace(string? multimediaId, MultimediaForEnum place, IEnumerable<MediaFile> files) =>
        files.Where(f => f.For != place).Select(f => new Part(f.For, f.Name, Stored(multimediaId!, f.For, f.Name)));

    /// <summary>"question.jpg", in a series "question-1.jpg" and so on: the game shows them in the order of their names.</summary>
    private static IEnumerable<Part> Named(QuestionType type, MultimediaForEnum place, IReadOnlyList<(string Name, Func<Stream> Open)> parts) =>
        parts.Select((p, i) => new Part(place,
            place.ToString().ToLowerInvariant() + (QuestionFiles.MaxFiles(type, place) > 1 ? $"-{i + 1}" : "") + Path.GetExtension(p.Name).ToLowerInvariant(),
            p.Open));

    private Func<Stream> Stored(string multimediaId, MultimediaForEnum place, string name) => () =>
        store.GetMultimediaPath(multimediaId, place, name) is { } path && File.Exists(path) ? File.OpenRead(path)
            : throw new IOException($"Файл {name} не читается из хранилища");

    private async Task<string> BuildAsync(IReadOnlyList<Part> parts, CancellationToken cancellationToken)
    {
        if (parts.Count == 0) return MultimediaIds.Empty;
        // Off the caller's thread: with S3 the store waits for the server inside its synchronous calls.
        return await Task.Run(async () =>
        {
            var id = store.CreateMultimedia();
            try
            {
                foreach (var part in parts)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await using var stream = part.Open();
                    await store.SaveMultimedia(id, part.For, part.Name, stream);
                }
                return id;
            }
            catch
            {
                // Nobody has heard of this Id yet.
                try { await store.DeleteAsync(id, CancellationToken.None); }
                catch (Exception) { /* the first failure says more */ }
                throw;
            }
        }, cancellationToken);
    }

    private static string Expected(QuestionType type, MultimediaForEnum place) =>
        place == MultimediaForEnum.Answer ? "картинка, звук или видео" : QuestionFiles.QuestionKind(type) switch
        {
            MediaType.Audio => "звук",
            MediaType.Video => "видео",
            _ => "картинка",
        };
}
