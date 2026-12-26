using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.ImportCSV.Sets;

/// <param name="WithoutFiles">Ids of media that have no files in the store.</param>
public sealed record ExportResult(int Questions, int Files, IReadOnlyList<string> WithoutFiles)
{
    public bool Equals(ExportResult? other) => other != null && (Questions, Files) == (other.Questions, other.Files) && WithoutFiles.SequenceEqual(other.WithoutFiles);
    public override int GetHashCode() => HashCode.Combine(Questions, Files);
}

/// <summary>Writes questions as a set <see cref="CsvSetReader"/> reads, with their media beside it. The Key lets an import update them.</summary>
public sealed class SetExporter(IMultimediaStore store)
{
    public async Task<ExportResult> WriteAsync(string csvPath, IReadOnlyList<BankTopicDto> topics, CancellationToken cancellationToken = default)
    {
        var folder = Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(csvPath))!).FullName;
        var temp = Path.Combine(folder, $"{Guid.NewGuid():N}.part");
        try
        {
            var (files, without) = (0, new List<string>());
            foreach (var id in topics.SelectMany(t => t.Questions).Select(q => q.MultimediaId?.ToLowerInvariant()).OfType<string>().Distinct())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var stored = await store.ListAsync(id, cancellationToken);
                if (stored.Count == 0) without.Add(id);
                foreach (var (place, name) in stored)
                {
                    var source = store.GetMultimediaPath(id, place, name) ?? throw new IOException($"Файл {name} не читается из хранилища");
                    var target = Directory.CreateDirectory(Path.Combine(SetImporter.MediaFolderOf(csvPath), id, place.ToString())).FullName;
                    File.Copy(source, Path.Combine(target, name), overwrite: true);
                    files++;
                }
            }
            await using (var writer = new StreamWriter(temp, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true))) // for Excel
            await using (var csv = new CsvWriter(writer, new CsvConfiguration(CultureInfo.InvariantCulture) { Delimiter = ";" }))
            {
                Row(csv, "Round", "TopicNo", "Topic", "QuestionDifficulty", "QuestionType", "Question", "Answer", "MultimediaId", "Rounds", "Key");
                foreach (var (topic, number) in topics.Select((t, i) => (t, i + 1)))
                    foreach (var q in topic.Questions)
                        Row(csv, (int)topic.Difficulty, number, topic.Name, (int)q.Difficulty, q.Type, q.Text, q.Answer, q.MultimediaId?.ToLowerInvariant(),
                            topic.Rounds == TopicRounds.Any ? "" : (int)topic.Rounds, new CsvSetKey(q.Id, QuestionKey.Fingerprint(q.Type, q.Difficulty, q.Text, q.Answer)));
            }
            File.Move(temp, csvPath, overwrite: true); // whole or not at all
            return new ExportResult(topics.Sum(t => t.Questions.Count), files, without);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private static void Row(CsvWriter csv, params object?[] fields)
    {
        foreach (var field in fields) csv.WriteField(Convert.ToString(field, CultureInfo.InvariantCulture));
        csv.NextRecord();
    }
}
