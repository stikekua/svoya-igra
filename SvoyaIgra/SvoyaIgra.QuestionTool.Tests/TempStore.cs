using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>A real store in a temporary folder; listing or saving can be made to wait, as with a slow server.</summary>
public sealed class TempStore : IMultimediaStore, IDisposable
{
    private readonly PhysicalFileProvider _files;
    private readonly MultimediaStore _store;

    public string Root { get; } = Directory.CreateTempSubdirectory("svoyaigra-tool-").FullName;

    /// <summary>The list of the files of an Id waits for the task.</summary>
    public Dictionary<string, Task> ListWaits { get; } = [];
    public Task SaveWaits { get; set; } = Task.CompletedTask;
    public List<string> Uploaded { get; } = [];

    /// <summary>What S3 does when a file here differs from the server's: it is fetched again, over the one that is here.</summary>
    public Action<string>? Fetches { get; set; }
    public IReadOnlyList<string> PrefetchFailures { get; set; } = [];

    public TempStore()
    {
        _files = new PhysicalFileProvider(Directory.CreateDirectory(Path.Combine(Root, "store")).FullName);
        _store = new MultimediaStore(_files, Options.Create(new MultimediaStoreOptions { RootPath = _files.Root }));
    }

    public void Dispose()
    {
        _files.Dispose();
        Directory.Delete(Root, recursive: true);
    }

    /// <summary>A file outside the store; a bmp is a real picture, anything else holds its name.</summary>
    public string Source(string name)
    {
        var path = Path.Combine(Root, name);
        if (Path.GetExtension(name) == ".bmp") File.WriteAllBytes(path, Convert.FromBase64String("Qk06AAAAAAAAADYAAAAoAAAAAQAAAAEAAAABABgAAAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAA/wAAAA=="));
        else File.WriteAllText(path, name);
        return path;
    }

    public string Folder(params string[] files)
    {
        var id = Guid.NewGuid().ToString();
        Directory.CreateDirectory(Path.Combine(_files.Root, id));
        foreach (var file in files)
        {
            var path = Path.Combine(_files.Root, id, file.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(Source(Path.GetFileName(file)), path);
        }
        return id;
    }

    public string[] FilesOf(string id) => _store.ListMultimedia(id).Select(f => $"{f.Item1}/{f.Item2}").Order(StringComparer.Ordinal).ToArray();

    public int Folders => Directory.GetDirectories(_files.Root).Length;

    public async Task<IReadOnlyList<(MultimediaForEnum For, string Name)>> ListAsync(string multimediaId, CancellationToken cancellationToken = default)
    {
        await ListWaits.GetValueOrDefault(multimediaId, Task.CompletedTask);
        return await _store.ListAsync(multimediaId, cancellationToken);
    }

    public async Task SaveMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName, Stream fileStream)
    {
        await SaveWaits;
        await _store.SaveMultimedia(multimediaId, multimediaFor, fileName, fileStream);
    }

    public Task<int> UploadFolderAsync(string multimediaId, CancellationToken cancellationToken = default)
    {
        Uploaded.Add(multimediaId);
        return Task.FromResult(2);
    }

    public Task<IReadOnlyList<StoredFolder>> ListFoldersAsync(CancellationToken cancellationToken = default) => _store.ListFoldersAsync(cancellationToken);
    public Task DeleteAsync(string multimediaId, CancellationToken cancellationToken = default) => _store.DeleteAsync(multimediaId, cancellationToken);
    public Stream GetMultimedia(string multimediaId, MultimediaForEnum multimediaFor, string fileName) => _store.GetMultimedia(multimediaId, multimediaFor, fileName);
    public string? GetMultimediaPath(string multimediaId, MultimediaForEnum multimediaFor, string fileName)
    {
        Fetches?.Invoke(multimediaId);
        return _store.GetMultimediaPath(multimediaId, multimediaFor, fileName);
    }
    /// <summary>The server does not send the files, though it lists them.</summary>
    public Exception? FetchFails { get; set; }
    public Task<string?> FetchAsync(string multimediaId, MultimediaForEnum multimediaFor, string fileName, CancellationToken cancellationToken = default) =>
        FetchFails != null ? throw FetchFails : _store.FetchAsync(multimediaId, multimediaFor, fileName, cancellationToken);

    public string CreateMultimedia() => _store.CreateMultimedia();
    public IEnumerable<(MultimediaForEnum, string)> ListMultimedia(string multimediaId) => _store.ListMultimedia(multimediaId);
    public string? GetFolderPath(string multimediaId) => _store.GetFolderPath(multimediaId);
    public string[] GetMultimedias() => _store.GetMultimedias();
    public Task<PrefetchReport> PrefetchAsync(IEnumerable<string> multimediaIds, CancellationToken cancellationToken = default)
    {
        foreach (var id in multimediaIds) Fetches?.Invoke(id);
        return Task.FromResult(new PrefetchReport(0, 0, [], PrefetchFailures));
    }
}

public sealed class FakeDialogs : IToolDialogs
{
    public string? Picks { get; set; }
    public string? Filter { get; private set; }
    public List<string> OpenedFolders { get; } = [];
    public string? Copied { get; private set; }

    public PreviewViewModel? Preview { get; private set; }
    public void ShowPreview(PreviewViewModel preview) => Preview = preview;

    /// <summary>The same path as for reading.</summary>
    public string? SaveFile(string title, string filter, string name) => Picks;

    public string? PickFile(string title, string filter)
    {
        Filter = filter;
        return Picks;
    }

    /// <summary>Folders sent to the recycle bin; they are really gone here.</summary>
    public List<string> Recycled { get; } = [];

    public void RecycleFolder(string path)
    {
        Recycled.Add(Path.GetFileName(path));
        Directory.Delete(path, recursive: true);
    }

    public void OpenFolder(string path) => OpenedFolders.Add(path);
    public void CopyText(string text) => Copied = text;
    public List<string> Pages { get; } = [];
    public void OpenPage(string url) => Pages.Add(url);
}
