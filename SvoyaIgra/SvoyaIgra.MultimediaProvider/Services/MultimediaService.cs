using SvoyaIgra.MultimediaProvider.Entities;
using SvoyaIgra.MultimediaProvider.Helpers;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.MultimediaProvider.Services;

public class MultimediaService : IMultimediaService
{
    private readonly IMultimediaStore _multimediaStore;
    public MultimediaService(IMultimediaStore multimediaStore)
    {
        _multimediaStore = multimediaStore;
    }

    public MultimediaConfig GetMultimediaConfig(string multimediaId)
    {
        var folderPath = _multimediaStore.GetFolderPath(multimediaId) ?? "";
        var files = _multimediaStore.ListMultimedia(multimediaId).ToList();
        return new MultimediaConfig
        {
            FolderPath = folderPath,
            QuestionFiles = files.Where(f=>f.Item1 == MultimediaForEnum.Question).Select(x=>x.Item2),
            AnswerFiles = files.Where(f => f.Item1 == MultimediaForEnum.Answer).Select(x => x.Item2),
        };
    }

    public (Stream stream, MediaType mediaType) GetMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName)
    {
        var provider = new FileExtensionMediaTypeProvider();
        if (!provider.TryGetMediaType(fileName, out var mediaType))
        {
            throw new Exception($"Unknown media type for multimedia {multimediaId}/{multimediaFor}/{fileName}");
        }
        var stream = _multimediaStore.GetMultimedia(multimediaId, multimediaFor, fileName);
        return (stream, mediaType);
    }

    public (string? path, MediaType mediaType) GetMultimediaPath(string multimediaId, MultimediaForEnum multimediaFor, string fileName)
    {
        var provider = new FileExtensionMediaTypeProvider();
        if (!provider.TryGetMediaType(fileName, out var mediaType))
        {
            throw new Exception($"Unknown media type for multimedia {multimediaId}/{multimediaFor}/{fileName}");
        }
        var path = _multimediaStore.GetMultimediaPath(multimediaId, multimediaFor, fileName);
        if (path == null)
        {
            return (path, MediaType.None);
        }

        return (path, mediaType);
    }

    public MultimediaChoice ChooseMultimedia(string multimediaId, MultimediaForEnum multimediaFor, MediaType preferred = MediaType.None)
    {
        var provider = new FileExtensionMediaTypeProvider();
        var files = _multimediaStore.ListMultimedia(multimediaId).Where(f => f.Item1 == multimediaFor).Select(f => f.Item2)
            .OrderBy(name => name, StringComparer.Ordinal)
            .Select(name => (Name: name, Type: provider.TryGetMediaType(name, out var type) ? type : MediaType.None)).ToList();
        var skipped = files.Where(f => f.Type == MediaType.None).Select(f => f.Name).ToList();
        foreach (var (name, type) in files.Where(f => f.Type != MediaType.None).OrderByDescending(f => f.Type == preferred))
            if (_multimediaStore.GetMultimediaPath(multimediaId, multimediaFor, name) is { } path) return new MultimediaChoice(path, type, skipped);
        return new MultimediaChoice(null, MediaType.None, skipped);
    }

    public Task SaveMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName, Stream fileStream)
    {
        return _multimediaStore.SaveMultimedia(multimediaId, multimediaFor, fileName, fileStream);
    }

    public string CreateMultimedia()
    {
        return _multimediaStore.CreateMultimedia();
    }

    public string[] GetMultimedias()
    {
        return _multimediaStore.GetMultimedias();
    }

    public Task<PrefetchReport> PrefetchAsync(IEnumerable<string> multimediaIds, CancellationToken cancellationToken = default)
    {
        return _multimediaStore.PrefetchAsync(multimediaIds, cancellationToken);
    }

    public Task<int> UploadFolderAsync(string multimediaId, CancellationToken cancellationToken = default)
    {
        return _multimediaStore.UploadFolderAsync(multimediaId, cancellationToken);
    }
}