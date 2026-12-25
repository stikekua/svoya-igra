using SvoyaIgra.MultimediaProvider.Entities;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.MultimediaProvider.Services;

/// <summary>A file and its kind by extension; no path when there is nothing to show. Skipped: files the game cannot show.</summary>
public sealed record MultimediaChoice(string? Path, MediaType Type, IReadOnlyList<string> Skipped);

public interface IMultimediaService
{
    MultimediaConfig GetMultimediaConfig(string multimediaId);
    (Stream stream, MediaType mediaType) GetMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName);
    (string? path, MediaType mediaType) GetMultimediaPath(string multimediaId, MultimediaForEnum multimediaFor, string fileName);

    /// <summary>
    /// The file to show for a question or its answer: the first by name of a preferred kind, else the first of any known
    /// kind. Files of an unknown kind (a stray Thumbs.db, a format the game cannot show) are skipped and named.
    /// </summary>
    MultimediaChoice ChooseMultimedia(string multimediaId, MultimediaForEnum multimediaFor, MediaType preferred = MediaType.None);

    string CreateMultimedia();

    Task SaveMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName, Stream fileStream);

    string[] GetMultimedias();

    Task<PrefetchReport> PrefetchAsync(IEnumerable<string> multimediaIds, CancellationToken cancellationToken = default);

    Task<int> UploadFolderAsync(string multimediaId, CancellationToken cancellationToken = default);
}