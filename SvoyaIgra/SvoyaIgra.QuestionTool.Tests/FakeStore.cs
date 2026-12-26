using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>Only the lists of files, which can be made to wait or to fail.</summary>
public sealed class FakeStore : IMultimediaStore
{
    private readonly Dictionary<string, List<(MultimediaForEnum, string)>> _files = new(StringComparer.OrdinalIgnoreCase);
    private int _asked;

    public Task Waits { get; set; } = Task.CompletedTask;
    public Exception? Fails { get; set; }
    public int Asked => _asked;

    /// <summary>An Id with these files, "Question/a.jpg".</summary>
    public string Folder(params string[] files)
    {
        var id = Guid.NewGuid().ToString();
        _files[id] = files.Select(f => (Enum.Parse<MultimediaForEnum>(f.Split('/')[0]), f.Split('/')[1])).ToList();
        return id;
    }

    public async Task<IReadOnlyList<(MultimediaForEnum For, string Name)>> ListAsync(string multimediaId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _asked);
        await Waits;
        if (Fails != null) throw Fails;
        return _files.GetValueOrDefault(multimediaId, []);
    }

    public Task<IReadOnlyList<StoredFolder>> ListFoldersAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task DeleteAsync(string multimediaId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Stream GetMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName) => throw new NotSupportedException();
    public string? GetMultimediaPath(string multimediaId, MultimediaForEnum multimediaFor, string fileName) => fileName;
    public Task<string?> FetchAsync(string multimediaId, MultimediaForEnum multimediaFor, string fileName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public string CreateMultimedia() => throw new NotSupportedException();
    public Task SaveMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName, Stream fileStream) => throw new NotSupportedException();
    public IEnumerable<(MultimediaForEnum, string)> ListMultimedia(string multimediaId) => throw new NotSupportedException();
    public string? GetFolderPath(string multimediaId) => throw new NotSupportedException();
    public string[] GetMultimedias() => throw new NotSupportedException();
    public Task<PrefetchReport> PrefetchAsync(IEnumerable<string> multimediaIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<int> UploadFolderAsync(string multimediaId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
