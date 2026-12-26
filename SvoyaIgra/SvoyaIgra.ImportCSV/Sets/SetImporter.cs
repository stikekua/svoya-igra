using System.Collections.Concurrent;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.ImportCSV.Sets;

/// <summary>Writes a planned import with the media beside the CSV: media/&lt;Id&gt;/&lt;Question|Answer&gt;/&lt;file&gt;.</summary>
public sealed class SetImporter(IQuestionBankService bank, IMultimediaStore store)
{
    public static string MediaFolderOf(string csvPath) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(csvPath))!, "media");

    public async Task<SetFiles> ListFilesAsync(CsvSet set, string mediaFolder, CancellationToken cancellationToken = default)
    {
        var files = new ConcurrentDictionary<string, IReadOnlyList<MediaFile>>();
        var ids = set.Rows.Select(r => r.MultimediaId?.ToLowerInvariant()).OfType<string>().Distinct();
        var notStored = new ConcurrentDictionary<string, bool>();
        await Parallel.ForEachAsync(ids, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken }, async (id, ct) =>
        {
            var stored = await store.ListAsync(id, ct);
            var beside = FilesOf(mediaFolder, id);
            if (beside.Any(f => stored.All(s => s.For != f.For))) notStored[id] = true;
            files[id] = stored.Concat(beside.Select(f => (f.For, Name: Path.GetFileName(f.Path))))
                .DistinctBy(f => (f.For, f.Name.ToLowerInvariant())).Select(f => new MediaFile(f.For, f.Name, QuestionMedia.KindOf(f.Name))).ToList();
        });
        return new SetFiles(files, notStored.Keys.ToHashSet());
    }

    /// <summary>
    /// Media first, then the bank: a failure leaves the bank as it was, files without a question do no harm, and the next run
    /// completes them. Nothing is overwritten; for an Id the bank uses, a place that has a file is left alone.
    /// </summary>
    public async Task<BankImportResult> RunAsync(ImportPlan plan, string authorName, string mediaFolder, CancellationToken cancellationToken = default)
    {
        var used = await bank.GetUsedMultimediaIdsAsync();
        foreach (var id in plan.MediaIds.Select(i => i.ToLowerInvariant()))
        {
            var files = FilesOf(mediaFolder, id);
            if (files.Count == 0) continue;
            var stored = await store.ListAsync(id, cancellationToken);
            foreach (var (place, path) in files)
            {
                var there = stored.Where(f => f.For == place).Select(f => f.Name).ToList();
                if (there.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase) || (used.Contains(id) && there.Count > 0)) continue;
                cancellationToken.ThrowIfCancellationRequested();
                await using var file = File.OpenRead(path);
                await store.SaveMultimedia(id, place, Path.GetFileName(path), file);
            }
        }
        return await bank.ImportAsync(plan.ToImport(authorName));
    }

    private static List<(MultimediaForEnum For, string Path)> FilesOf(string mediaFolder, string id) =>
        Enum.GetValues<MultimediaForEnum>().Select(place => (Place: place, Folder: Path.Combine(mediaFolder, id, place.ToString())))
            .Where(f => Directory.Exists(f.Folder))
            .SelectMany(f => Directory.GetFiles(f.Folder).Where(p => !File.GetAttributes(p).HasFlag(FileAttributes.Hidden)).Order(StringComparer.Ordinal).Select(p => (f.Place, p)))
            .ToList();
}
