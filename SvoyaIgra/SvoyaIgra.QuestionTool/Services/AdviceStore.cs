using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>What an agent said about a question of the bot.</summary>
/// <param name="Version">Of the question it looked at (<see cref="SubmissionCheck.VersionOf"/>): it says nothing about another one.</param>
/// <param name="Note">For the author of the question; the reviewer may send it.</param>
/// <param name="Remark">For the reviewer alone.</param>
/// <param name="Correction">The whole question as it should be; null: as it is.</param>
public sealed record Advice(Guid QuestionId, string Version, AdviceVerdict Verdict, string Note, string Remark, Correction? Correction, IReadOnlyList<Claim> Claims, DateTime At);

/// <summary>The advices that wait for the reviewer: a file of this user on this PC, because looking the facts up takes long. Belongs to the thread of the window.</summary>
public sealed class AdviceStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() } };

    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SvoyaIgra", "submission-advice.json");

    private readonly string _path;
    private Dictionary<Guid, Advice> _advices = [];

    public AdviceStore(string path)
    {
        _path = path;
        Read();
    }

    /// <summary>The file is common to all copies of the program: each change is made on what it says now. Without a readable one what is known here stays.</summary>
    private void Read()
    {
        try
        {
            var read = new Dictionary<Guid, Advice>();
            foreach (var advice in JsonSerializer.Deserialize<List<Advice?>>(File.ReadAllText(_path), Json) ?? [])
                if (advice is { Version: not null, Note: not null, Remark: not null, Claims: not null }) read[advice.QuestionId] = advice;
            _advices = read;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Without them the questions are only not looked at yet.
        }
    }

    /// <summary>An advice came, was replaced or went.</summary>
    public event Action<Guid>? Changed;

    /// <summary>Null: there is none for this version of the question, or the reviewer has marked it.</summary>
    public Advice? Of(BotQuestion question, string version) =>
        _advices.TryGetValue(question.Id, out var advice) && advice.Version == version && SubmissionCheck.IsOpen(question) ? advice : null;

    public void Put(Advice advice)
    {
        Read();
        _advices[advice.QuestionId] = advice;
        Save();
        Changed?.Invoke(advice.QuestionId);
    }

    public void Remove(Guid questionId)
    {
        Read();
        if (_advices.Remove(questionId)) Save();
        Changed?.Invoke(questionId);
    }

    /// <summary>What was said about questions that are decided, changed or gone is not wanted any more. Without the files of the bot nobody knows which have changed.</summary>
    public void Sweep(SubmissionReading reading)
    {
        Read();
        if (reading.MediaFailure != null) return;
        var wanted = reading.Topics.Where(t => SubmissionCheck.IsWaiting(t.State)).SelectMany(t => t.Questions).Where(q => Of(q, reading.Versions[q.Id]) != null).Select(q => q.Id).ToHashSet();
        var gone = _advices.Keys.Where(id => !wanted.Contains(id)).ToList();
        foreach (var id in gone) _advices.Remove(id);
        if (gone.Count > 0) Save();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            var temp = _path + ".part";
            File.WriteAllText(temp, JsonSerializer.Serialize(_advices.Values.OrderBy(a => a.At), Json));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // They are here until the program ends.
        }
    }
}
