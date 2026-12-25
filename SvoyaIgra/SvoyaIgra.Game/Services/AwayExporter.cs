using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Offline;

namespace SvoyaIgra.Game.Services;

/// <summary>Makes the game package of a session at home: freezes it (away) and packs its board with every media file.</summary>
public sealed class AwayExporter(IAwayService away, IMultimediaStore store)
{
    /// <summary>Writes the package to <paramref name="path"/>; returns the cells whose media are missing or may be incomplete (the package is made anyway).</summary>
    public async Task<IReadOnlyList<string>> ExportAsync(Guid sessionId, string path)
    {
        var export = await away.GoAwayAsync(sessionId);
        var ids = export.Game.Cells.Select(c => c.MultimediaId).Where(id => !MultimediaIds.IsEmpty(id))
            .Select(MultimediaIds.Normalize).Distinct().ToList();
        var report = await store.PrefetchAsync(ids);

        var media = new List<PackageMediaFile>();
        // "<id>: <reason>": the server did not give the list or a file, so what is in the cache may be old or not all.
        var incomplete = report.Failed.Select(f => f.Split(':')[0]).ToHashSet();
        foreach (var id in ids)
        {
            var files = store.ListMultimedia(id).ToList();
            foreach (var (multimediaFor, name) in files)
                if (store.GetMultimediaPath(id, multimediaFor, name) is { } file && File.Exists(file))
                    media.Add(new PackageMediaFile(id, multimediaFor.ToString(), name, file));
                else incomplete.Add(id);
            if (!media.Any(m => m.MultimediaId == id && m.For == "Question")) incomplete.Add(id);
        }

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "";
        GamePackageFile.Write(path, export.PackageId, sessionId, export.Name, export.Lang, version, export.Game, media);
        return export.Game.Cells
            .Where(c => incomplete.Contains(MultimediaIds.Normalize(c.MultimediaId)))
            .Select(c => BoardRules.CellName(c.Round, c.Level, c.TopicName))
            .ToList();
    }
}
