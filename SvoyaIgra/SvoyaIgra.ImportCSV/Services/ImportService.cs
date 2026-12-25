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
        var configuration = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = ";"
        };
        var topics = new List<TopicDto>();

        using (var reader = new StreamReader(Path.Combine(_appPath, _importFolder, fileName)))
        using (var csvReader = new CsvReader(reader, configuration))
        {
            try
            {
                var records = csvReader.GetRecords<CsvQuestion>().ToList();
                var groupedRecords = records.GroupBy(x => x.Topic);
                foreach (var record in groupedRecords)
                {
                    topics.Add(new TopicDto
                    {
                        Name = record.Key,
                        Difficulty = (TopicDifficulty)record.FirstOrDefault()!.Round,
                        Questions = record.Select(question => new QuestionDto
                        {
                            Type = Enum.Parse<QuestionType>(question.QuestionType),
                            Difficulty = (QuestionDifficulty)question.QuestionDifficulty,
                            Text = question.Question,
                            Answer = question.Answer,
                            MultimediaId = String.IsNullOrWhiteSpace(question.MultimediaId) ? Guid.Empty.ToString() : question.MultimediaId,
                        })
                    }); ;
                }
            }
            catch (CsvHelperException e)
            {
                //TODO rewrite to log
                Console.WriteLine($"{e.Message} " + (e.InnerException == null ? string.Empty : e.InnerException.Message));
                var parser = csvReader.Context.Parser;
                var contextReader = csvReader.Context.Reader;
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
        return topics;
    }
}