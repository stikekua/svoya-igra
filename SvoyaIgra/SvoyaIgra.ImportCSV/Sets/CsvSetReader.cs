using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.ImportCSV.Sets;

/// <param name="Line">The line of the file the record starts at; null: the whole file or a topic.</param>
/// <param name="IsError">An error closes the import, a warning does not.</param>
/// <param name="Topic">The topic of the record, if it has one.</param>
public sealed record ImportProblem(int? Line, bool IsError, string Message, string? Topic = null);

/// <summary>A question of the bank as it was exported: its Id and what <see cref="QuestionKey.Fingerprint"/> it had.</summary>
public sealed record CsvSetKey(int QuestionId, string Fingerprint)
{
    public override string ToString() => $"{QuestionId}-{Fingerprint}";

    public static CsvSetKey? Parse(string text) =>
        text.Split('-') is [var id, { Length: 8 } print] && int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && print.All(Uri.IsHexDigit) ? new CsvSetKey(number, print.ToLowerInvariant()) : null;
}

/// <param name="Rounds">The rounds its topic is for; null: not written in this row.</param>
public sealed record CsvSetRow(int Line, string Topic, TopicDifficulty Kind, QuestionDifficulty Level, QuestionType Type, string Text, string Answer,
    string? MultimediaId, TopicRounds? Rounds = null, CsvSetKey? Key = null);

/// <param name="Rows">Only the rows without an error.</param>
public sealed record CsvSet(IReadOnlyList<CsvSetRow> Rows, IReadOnlyList<ImportProblem> Problems);

/// <summary>
/// Reads a set of questions, UTF-8 with ";": Round;TopicNo;Topic;QuestionDifficulty;QuestionType;Question;Answer;MultimediaId[;Rounds][;Key].
/// Unlike <see cref="Services.ImportService"/> it goes on after an error and names the line of each. Messages are for the user, in Russian.
/// </summary>
public static class CsvSetReader
{
    private const string Round = "Round", Topic = "Topic", Level = "QuestionDifficulty", Type = "QuestionType", Question = "Question",
        Answer = "Answer", Media = "MultimediaId", Rounds = "Rounds", Key = "Key";
    private static readonly string[] Required = [Round, Topic, Level, Type, Question, Answer];

    /// <summary>Reads the file also while another program, usually Excel, has it open.</summary>
    public static CsvSet ReadFile(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Read(file);
    }

    public static CsvSet Read(Stream stream)
    {
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes.GetBuffer(), 0, (int)bytes.Length).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return OnlyError("Файл не в UTF-8: сохраните его как «CSV UTF-8»");
        }

        var badLines = new HashSet<int>();
        var configuration = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = ";",
            MissingFieldFound = null,
            PrepareHeaderForMatch = a => a.Header.Trim(),
            BadDataFound = a => badLines.Add(FirstLine(a.Context.Parser!)),
        };
        using var csv = new CsvReader(new StringReader(text), configuration);
        if (!csv.Read() || !csv.ReadHeader()) return OnlyError("Файл пустой");
        var missing = Required.Except(csv.HeaderRecord!.Select(h => h.Trim())).ToList();
        if (missing.Count > 0) return OnlyError($"Нет колонки: {string.Join(", ", missing)}");

        var rows = new List<CsvSetRow>();
        var problems = new List<ImportProblem>();
        while (csv.Read())
        {
            string Field(string name) => csv.TryGetField<string>(name, out var value) ? value?.Trim() ?? "" : "";
            if (csv.Parser.Record!.All(string.IsNullOrWhiteSpace)) continue; // Excel leaves such rows at the end
            var line = FirstLine(csv.Parser);
            var topic = Field(Topic);
            var errors = new List<string>();
            var row = badLines.Contains(line) ? null : ReadRow(line, Field, errors);
            if (badLines.Contains(line)) errors.Add("лишняя кавычка: поле с кавычками пишется в кавычках, а кавычки внутри удваиваются");
            problems.AddRange(errors.Select(e => new ImportProblem(line, true, e, topic.Length == 0 ? null : topic)));
            if (row != null) rows.Add(row);
        }

        CheckKeys(rows, problems);
        foreach (var topic in rows.Where(r => r.Rounds != null).GroupBy(r => r.Topic, StringComparer.OrdinalIgnoreCase))
            foreach (var other in topic.Where(r => r.Rounds != topic.First().Rounds).DistinctBy(r => r.Rounds))
                problems.Add(new ImportProblem(other.Line, true, $"у темы «{topic.Key}» в разных строках разные {Rounds}", topic.Key));
        if (rows.Count == 0 && problems.Count == 0) return OnlyError("В файле нет вопросов");
        return new CsvSet(rows, problems.OrderBy(p => p.Line).ToList());
    }

    /// <summary>
    /// A row copied as a template for another question brings its Key along, and would be written over the question it was
    /// copied from. The row that is still as it was exported keeps the Key.
    /// </summary>
    private static void CheckKeys(List<CsvSetRow> rows, List<ImportProblem> problems)
    {
        foreach (var same in rows.Where(r => r.Key != null).GroupBy(r => r.Key!.QuestionId).Where(g => g.Count() > 1).ToList())
        {
            var original = same.FirstOrDefault(r => r.Key!.Fingerprint == QuestionKey.Fingerprint(r.Type, r.Level, r.Text, r.Answer));
            foreach (var copy in same.Where(r => r.Key!.Fingerprint != QuestionKey.Fingerprint(r.Type, r.Level, r.Text, r.Answer)).Skip(original == null ? 1 : 0))
            {
                if (original != null)
                {
                    rows[rows.IndexOf(copy)] = copy with { Key = null };
                    problems.Add(new ImportProblem(copy.Line, false, $"{Key} скопирован со строки {original.Line}: это будет новый вопрос", copy.Topic));
                }
                else problems.Add(new ImportProblem(copy.Line, true, $"{Key} тот же, что в строке {same.First().Line}: оставьте его у одного вопроса, у другого очистите", copy.Topic));
            }
        }
    }

    private static CsvSet OnlyError(string message) => new([], [new ImportProblem(null, true, message)]);

    /// <summary>The parser knows the last line of a record; its text says how many there are.</summary>
    private static int FirstLine(IParser parser) => parser.RawRow - parser.RawRecord.TrimEnd('\r', '\n').Count(c => c == '\n');

    private static CsvSetRow? ReadRow(int line, Func<string, string> field, List<string> errors)
    {
        TopicDifficulty? kind = field(Round) switch { "1" => TopicDifficulty.Round, "2" => TopicDifficulty.Final, _ => null };
        if (kind == null) errors.Add($"{Round} «{field(Round)}»: нужно 1 (раунд) или 2 (финал)");

        var level = int.TryParse(field(Level), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
        if (kind == TopicDifficulty.Round && level is < 1 or > 5) errors.Add($"{Level} «{field(Level)}»: в раунде нужно от 1 до 5");
        if (kind == TopicDifficulty.Final && level != (int)QuestionDifficulty.LevelFinal) errors.Add($"{Level} «{field(Level)}»: в финале нужно 6");

        var isType = Enum.TryParse<QuestionType>(field(Type), ignoreCase: true, out var type) && Enum.IsDefined(type);
        if (!isType) errors.Add($"{Type} «{field(Type)}»: нужно {string.Join(", ", Enum.GetNames<QuestionType>())}");

        var (topic, text, answer) = (field(Topic), field(Question), field(Answer));
        if (topic.Length == 0) errors.Add("нет темы");
        if (topic.Length > DbConstants.StringLength) errors.Add($"имя темы длиннее {DbConstants.StringLength} символов: «{topic}»");
        if (text.Length == 0) errors.Add("нет вопроса");
        if (answer.Length == 0) errors.Add("нет ответа");
        if (isType && text.Length > 0 && answer.Length > 0 && QuestionCheck.ChoiceProblem(type, text, answer) is { } problem)
            errors.Add(problem);

        string? media = null;
        if (!MultimediaIds.IsEmpty(field(Media)))
        {
            if (Guid.TryParse(field(Media), out var id)) media = id.ToString();
            else errors.Add($"{Media} «{field(Media)}»: это не GUID");
        }

        TopicRounds? rounds = null;
        if (field(Rounds) is { Length: > 0 } written)
        {
            if (!int.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out var digits) || !Enum.IsDefined((TopicRounds)digits))
                errors.Add($"{Rounds} «{written}»: нужно 1, 2, 3, 12, 23 или пусто");
            else if (kind == TopicDifficulty.Final && digits != 0) errors.Add($"{Rounds}: у темы финала нет раундов");
            else rounds = (TopicRounds)digits;
        }

        CsvSetKey? key = null;
        if (field(Key) is { Length: > 0 } exported && (key = CsvSetKey.Parse(exported)) == null)
            errors.Add($"{Key} «{exported}»: его пишет экспорт, оставьте как было или очистите");

        return errors.Count > 0 ? null : new CsvSetRow(line, topic, kind!.Value, (QuestionDifficulty)level, type, text, answer, media, rounds, key);
    }
}
