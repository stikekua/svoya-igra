using SvoyaIgra.MultimediaProvider.Entities;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.MultimediaProvider.Services;

public interface IMultimediaService
{
    MultimediaConfig GetMultimediaConfig(string multimediaId);
    (Stream stream, MediaType mediaType) GetMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName);
    (string? path, MediaType mediaType) GetMultimediaPath(string multimediaId, MultimediaForEnum multimediaFor, string fileName);

    string CreateMultimedia();

    Task SaveMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName, Stream fileStream);

    string[] GetMultimedias();

    Task<PrefetchReport> PrefetchAsync(IEnumerable<string> multimediaIds, CancellationToken cancellationToken = default);

    Task<int> UploadFolderAsync(string multimediaId, CancellationToken cancellationToken = default);
}