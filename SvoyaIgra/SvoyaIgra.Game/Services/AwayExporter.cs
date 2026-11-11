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
    /// <summary>Writes the package to <paramref name="path"/>; returns the cells whose media were not found (the package is made anyway).</summary>
    public async Task<IReadOnlyList<string>> ExportAsync(Guid sessionId, string path)
    {
        var export = await away.GoAwayAsync(sessionId);
        var ids = export.Game.Cells.Select(c => c.MultimediaId).Where(id => !MultimediaIds.IsEmpty(id))
            .Select(MultimediaIds.Normalize).Distinct().ToList();
        await store.PrefetchAsync(ids);

        var media = new List<PackageMediaFile>();
        var withoutMedia = new HashSet<string>();
        foreach (var id in ids)
        {
            var files = store.ListMultimedia(id).ToList();
            foreach (var (multimediaFor, name) in files)
                if (store.GetMultimediaPath(id, multimediaFor, name) is { } file && File.Exists(file))
                    media.Add(new PackageMediaFile(id, multimediaFor.ToString(), name, file));
            if (!media.Any(m => m.MultimediaId == id && m.For == "Question")) withoutMedia.Add(id);
        }

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "";
        GamePackageFile.Write(path, export.PackageId, sessionId, export.Name, export.Lang, version, export.Game, media);
        return export.Game.Cells
            .Where(c => withoutMedia.Contains(MultimediaIds.Normalize(c.MultimediaId)))
            .Select(c => c.Round == 4 ? $"Final · {c.TopicName}" : $"Round {c.Round} · {c.TopicName} · {c.Level * 100 * c.Round}")
            .ToList();
    }
}
