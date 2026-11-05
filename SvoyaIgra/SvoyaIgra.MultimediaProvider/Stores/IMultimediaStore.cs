using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.MultimediaProvider.Stores;

public interface IMultimediaStore
{
    Stream GetMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName);
    string? GetMultimediaPath(string multimediaId, MultimediaForEnum multimediaFor, string fileName);

    string CreateMultimedia();

    Task SaveMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName, Stream fileStream);

    IEnumerable<(MultimediaForEnum, string)> ListMultimedia(string multimediaId);

    string? GetFolderPath(string multimediaId);

    string[] GetMultimedias();

    /// <summary>
    /// Makes the files of these multimedias available locally before the game, and reports the ones
    /// that have no question files or could not be fetched.
    /// </summary>
    Task<PrefetchReport> PrefetchAsync(IEnumerable<string> multimediaIds, CancellationToken cancellationToken = default);

    /// <summary>Uploads files added or changed in the local folder of a multimedia; returns how many.</summary>
    Task<int> UploadFolderAsync(string multimediaId, CancellationToken cancellationToken = default);
}

/// <param name="Files">Files available locally after the prefetch.</param>
/// <param name="Downloaded">Files fetched by this prefetch (the rest were already cached).</param>
/// <param name="Empty">Multimedia Ids without any question file.</param>
/// <param name="Failed">"&lt;id&gt;: &lt;reason&gt;" for every multimedia that could not be fetched.</param>
public record PrefetchReport(int Files, int Downloaded, IReadOnlyList<string> Empty, IReadOnlyList<string> Failed)
{
    public bool IsComplete => Empty.Count == 0 && Failed.Count == 0;
}

public static class MultimediaIds
{
    public const string Empty = "00000000-0000-0000-0000-000000000000";

    /// <summary>S3 keys are case-sensitive: Ids are stored and looked up in lower case.</summary>
    public static string Normalize(string multimediaId) => multimediaId.Trim().ToLowerInvariant();

    public static bool IsEmpty(string? multimediaId) =>
        string.IsNullOrWhiteSpace(multimediaId) || Guid.TryParse(multimediaId, out var id) && id == Guid.Empty;
}
