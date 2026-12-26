using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.ImportCSV.Dto;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.ImportCSV.Services;

public class ImportService : IImportService
{
    readonly string _appPath = Directory.GetCurrentDirectory();
    readonly string _importFolder = "Import";

    public async Task<IEnumerable<string>> GetFilesInImportFolder()
    {
        DirectoryInfo dir = new DirectoryInfo(Path.Combine(_appPath, _importFolder));
        var files = dir.GetFiles();
        return files.Select(f=>f.Name);
    }

    public async Task<IEnumerable<TopicDto>?> ParseCsvFile(string fileName)
    {
        using var reader = new StreamReader(Path.Combine(_appPath, _importFolder, fileName));
        try
        {
            return ParseTopics(reader);
        }
        catch (InvalidDataException e)
        {
            Console.WriteLine(e.Message);
            return null;
        }
        catch (CsvHelperException e)
        {
            //TODO rewrite to log
            Console.WriteLine($"{e.Message} " + (e.InnerException == null ? string.Empty : e.InnerException.Message));
            var parser = e.Context?.Parser;
            var contextReader = e.Context?.Reader;
            Console.WriteLine($"Row: {parser?.Row}; RawLine: {parser?.RawRecord}");
            if (contextReader?.HeaderRecord is { } header &&
                contextReader.CurrentIndex >= 0 &&
                contextReader.CurrentIndex < header.Length)
            {
                Console.WriteLine($"Column: {contextReader.CurrentIndex}; ColumnName: {header[contextReader.CurrentIndex]}");
            }
            return null;
        }
    }

    /// <summary>The topics of a CSV with their questions; nothing is written anywhere.</summary>
    /// <exception cref="InvalidDataException">The rounds of a topic are none, or not the same in all its rows.</exception>
    public static IReadOnlyList<TopicDto> ParseTopics(TextReader reader)
    {
        using var csvReader = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture) { Delimiter = ";" });
        return csvReader.GetRecords<CsvQuestion>().ToList().GroupBy(x => x.Topic).Select(topic =>
        {
            var difficulty = (TopicDifficulty)topic.First().Round;
            return new TopicDto
            {
                Name = topic.Key,
                Difficulty = difficulty,
                Rounds = RoundsOf(topic.Key, difficulty, topic),
                Questions = topic.Select(question => new QuestionDto
                {
                    Type = Enum.Parse<QuestionType>(question.QuestionType),
                    Difficulty = (QuestionDifficulty)question.QuestionDifficulty,
                    Text = question.Question,
                    Answer = question.Answer,
                    MultimediaId = String.IsNullOrWhiteSpace(question.MultimediaId) ? MultimediaIds.Empty : question.MultimediaId,
                }).ToList(),
            };
        }).ToList();
    }

    /// <summary>It is enough to write them in one row of the topic.</summary>
    private static TopicRounds RoundsOf(string topic, TopicDifficulty difficulty, IEnumerable<CsvQuestion> rows)
    {
        var written = rows.Select(r => r.Rounds?.Trim()).Where(r => !string.IsNullOrEmpty(r)).Distinct().ToList();
        if (written.Count == 0) return TopicRounds.Any;
        if (written.Count > 1) throw new InvalidDataException($"{topic}: its rows have different Rounds ({string.Join(", ", written)}).");
        if (!int.TryParse(written[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || !Enum.IsDefined((TopicRounds)number))
            throw new InvalidDataException($"{topic}: Rounds is '{written[0]}'; it can be 1, 2, 3, 12, 23 or empty.");
        if (difficulty == TopicDifficulty.Final && number != 0) throw new InvalidDataException($"{topic} is a final topic: it has no Rounds.");
        return (TopicRounds)number;
    }
}
