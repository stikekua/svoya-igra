using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.MultimediaProvider.Stores;

public interface IMultimediaStore
{
    Stream GetMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName);
    string? GetMultimediaPath(string multimediaId, MultimediaForEnum multimediaFor, string fileName);

    string CreateMultimedia();

    Task SaveMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName, Stream fileStream);

    IEnumerable<(MultimediaForEnum, string)> ListMultimedia(string multimediaId);

    /// <summary>
    /// The files as the store has them now, in the order question, answer, name. Unlike <see cref="ListMultimedia"/> it never
    /// answers from the cache: a server that cannot be reached is an exception.
    /// </summary>
    Task<IReadOnlyList<(MultimediaForEnum For, string Name)>> ListAsync(string multimediaId, CancellationToken cancellationToken = default);

    string? GetFolderPath(string multimediaId);

    string[] GetMultimedias();

    /// <summary>
    /// The path of the file as the store has it now, null if it has none. Unlike <see cref="GetMultimediaPath"/>, which would rather
    /// give the game an old copy than nothing, it throws when the file cannot be fetched.
    /// </summary>
    Task<string?> FetchAsync(string multimediaId, MultimediaForEnum multimediaFor, string fileName, CancellationToken cancellationToken = default);

    /// <summary>All folders of Ids with their files, also empty ones; like <see cref="ListAsync"/> never from the cache.</summary>
    Task<IReadOnlyList<StoredFolder>> ListFoldersAsync(CancellationToken cancellationToken = default);

    /// <summary>Deletes the folder of an Id with all its files, for good. Nothing happens if it is gone.</summary>
    /// <exception cref="ArgumentException">Not an Id.</exception>
    Task DeleteAsync(string multimediaId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the files of these multimedias available locally before the game, and reports the ones
    /// that have no question files or could not be fetched.
    /// </summary>
    Task<PrefetchReport> PrefetchAsync(IEnumerable<string> multimediaIds, CancellationToken cancellationToken = default);

    /// <summary>Uploads files added or changed in the local folder of a multimedia; returns how many.</summary>
    Task<int> UploadFolderAsync(string multimediaId, CancellationToken cancellationToken = default);
}

/// <param name="Id">In lower case.</param>
/// <param name="Files">Question first, then by name.</param>
public sealed record StoredFolder(string Id, IReadOnlyList<(MultimediaForEnum For, string Name)> Files, long Size, DateTime LastModifiedUtc);

/// <param name="Files">Files available locally after the prefetch.</param>
/// <param name="Downloaded">Files fetched by this prefetch (the rest were already cached).</param>
/// <param name="Empty">Multimedia Ids without any question file.</param>
/// <param name="Failed">"&lt;id&gt;: &lt;reason&gt;" for every multimedia that could not be fetched.</param>
public record PrefetchReport(int Files, int Downloaded, IReadOnlyList<string> Empty, IReadOnlyList<string> Failed)
{
    public bool IsComplete => Empty.Count == 0 && Failed.Count == 0;
}
