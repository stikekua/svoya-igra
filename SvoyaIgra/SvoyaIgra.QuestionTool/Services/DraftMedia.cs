using System.IO;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>A file on this PC for a place of a question.</summary>
public sealed record SourceFile(MultimediaForEnum Place, string Path);

/// <summary>
/// The files of questions that are not saved yet: a store of its own in a temporary folder of this run. The store of the bank
/// gets them only with the saved question, so a draft that is thrown away leaves nothing there.
/// </summary>
public sealed class DraftMedia : IDisposable
{
    private const string LockName = ".lock";

    private readonly IMultimediaStore _bank;
    private readonly string _parent;
    private readonly Lazy<(MultimediaStore Store, QuestionMedia Media, PhysicalFileProvider Files, FileStream Lock)> _drafts;

    /// <param name="parent">Where every run of the program has its folder.</param>
    public DraftMedia(IMultimediaStore bank, string? parent = null)
    {
        _bank = bank;
        _parent = parent ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "svoyaigra-drafts");
        Folder = System.IO.Path.Combine(_parent, Guid.NewGuid().ToString("N"));
        _drafts = new(() =>
        {
            Directory.CreateDirectory(Folder);
            // It says to another copy of the program that this folder is in use.
            var inUse = new FileStream(System.IO.Path.Combine(Folder, LockName), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            var files = new PhysicalFileProvider(Folder);
            var store = new MultimediaStore(files, Options.Create(new MultimediaStoreOptions { RootPath = Folder }));
            return (store, new QuestionMedia(store), files, inUse);
        });
    }

    public string Folder { get; }

    public IMultimediaStore Store => _drafts.Value.Store;

    /// <summary>Changes the files of drafts as <see cref="QuestionMedia"/> does those of questions: a new folder every time.</summary>
    public QuestionMedia Files => _drafts.Value.Media;

    /// <summary>With S3 the folder of these media is open in the Explorer and ahead of the server: what is read from the server would be written over it.</summary>
    public Func<string, bool> IsOpened { get; set; } = _ => false;

    /// <summary>The files a question of the bank has, to be changed in a draft.</summary>
    /// <returns><see cref="MultimediaIds.Empty"/> when it has none.</returns>
    public async Task<string> TakeAsync(QuestionType type, string? multimediaId)
    {
        if (MultimediaIds.IsEmpty(multimediaId)) return MultimediaIds.Empty;
        if (IsOpened(multimediaId!)) throw new MediaRefusedException("Папка с файлами этого вопроса открыта у пользователя и ещё не выгружена");
        return await Files.CopyFromAsync(_bank, type, ShownOf(type, await new QuestionMedia(_bank).ListAsync(multimediaId)).Select(f => (multimediaId!, f.For, f.Name)).ToList());
    }

    /// <summary>The files take the places they are for; a place that is not named keeps its own.</summary>
    /// <param name="draftId">What the draft has; it stays as it is.</param>
    public async Task<string> WithAsync(QuestionType type, string? draftId, IReadOnlyList<SourceFile> files)
    {
        var id = draftId;
        foreach (var place in files.GroupBy(f => f.Place))
        {
            var next = await Files.WithFilesAsync(type, id, place.Key, place.Select(f => f.Path).ToList(), replaces: true);
            if (id != draftId) Forget(id);
            id = next;
        }
        return id ?? MultimediaIds.Empty;
    }

    /// <summary>What the game shows of the draft goes into a new folder of the bank's store.</summary>
    public async Task<(string Id, IReadOnlyList<MediaFile> Files)> StoreAsync(QuestionType type, string draftId)
    {
        // An empty list must mean that there is nothing, not that it was lost: the question would lose its files with it.
        if (!MultimediaIds.IsEmpty(draftId) && !Directory.Exists(System.IO.Path.Combine(Folder, draftId))) throw new IOException("Файлы черновика пропали из временной папки: добавьте их ещё раз");
        var files = ShownOf(type, await Files.ListAsync(draftId)).ToList();
        return (await new QuestionMedia(_bank).CopyFromAsync(Store, type, files.Select(f => (draftId, f.For, f.Name)).ToList()), files);
    }

    /// <summary>The question was not saved after all: its new folder in the store of the bank goes away.</summary>
    public async Task TakeBackAsync(string storedId)
    {
        if (MultimediaIds.IsEmpty(storedId)) return;
        try
        {
            await Task.Run(() => _bank.DeleteAsync(storedId));
        }
        catch (Exception)
        {
            // Nobody uses it: the screen «Медиа» shows it.
        }
    }

    /// <summary>A file that is being played is locked; the folder of the whole run goes away later.</summary>
    public void Forget(string? draftId)
    {
        if (MultimediaIds.IsEmpty(draftId)) return;
        _ = Task.Run(() => Delete(System.IO.Path.Combine(Folder, MultimediaIds.Checked(draftId!))));
    }

    /// <summary>What a run that ended badly has left; a folder in use is locked, and a new one may not be locked yet.</summary>
    public void Sweep()
    {
        if (!Directory.Exists(_parent)) return;
        foreach (var folder in Directory.GetDirectories(_parent).Where(f => f != Folder && Directory.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddMinutes(-5)))
        {
            try
            {
                File.Delete(System.IO.Path.Combine(folder, LockName));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            Delete(folder);
        }
    }

    public void Dispose()
    {
        if (!_drafts.IsValueCreated) return;
        _drafts.Value.Files.Dispose();
        _drafts.Value.Lock.Dispose();
        Delete(Folder);
    }

    private static void Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next start sweeps it.
        }
    }

    private static IEnumerable<MediaFile> ShownOf(QuestionType type, IReadOnlyList<MediaFile> files) => files.GroupBy(f => f.For)
        .SelectMany(place => QuestionFiles.Shown(type, place.Key, place.Select(f => (f.Name, f.Kind))).Select(name => place.First(f => f.Name == name)));
}
