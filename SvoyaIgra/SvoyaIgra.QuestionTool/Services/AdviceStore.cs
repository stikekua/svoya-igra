using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>What an agent said about a question of the bot.</summary>
/// <param name="Version">Of the question it looked at (<see cref="SubmissionCheck.VersionOf"/>): it says nothing about another one.</param>
/// <param name="Correction">The whole question as it should be; null: as it is.</param>
public sealed record Advice(Guid QuestionId, string Version, AdviceVerdict Verdict, string Note, Correction? Correction, IReadOnlyList<Claim> Claims, DateTime At);

/// <summary>The advices that wait for the reviewer: a file of this user on this PC, because looking the facts up takes long. Belongs to the thread of the window.</summary>
public sealed class AdviceStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() } };

    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SvoyaIgra", "submission-advice.json");

    private readonly string _path;
    private readonly Dictionary<Guid, Advice> _advices = [];

    public AdviceStore(string path)
    {
        _path = path;
        try
        {
            foreach (var advice in JsonSerializer.Deserialize<List<Advice?>>(File.ReadAllText(path), Json) ?? [])
                if (advice is { Version: not null, Note: not null, Claims: not null }) _advices[advice.QuestionId] = advice;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Without them the questions are only not looked at yet.
        }
    }

    /// <summary>An advice came, was replaced or went.</summary>
    public event Action<Guid>? Changed;

    /// <summary>Null: there is none for the question as it is now.</summary>
    public Advice? Of(BotQuestion question) =>
        _advices.TryGetValue(question.Id, out var advice) && advice.Version == SubmissionCheck.VersionOf(question) && SubmissionCheck.IsOpen(question) ? advice : null;

    public void Put(Advice advice)
    {
        _advices[advice.QuestionId] = advice;
        Save();
        Changed?.Invoke(advice.QuestionId);
    }

    public void Remove(Guid questionId)
    {
        if (!_advices.Remove(questionId)) return;
        Save();
        Changed?.Invoke(questionId);
    }

    /// <summary>What was said about questions that are decided, changed or gone is not wanted any more.</summary>
    public void Sweep(IReadOnlyList<BotTopic> topics)
    {
        var wanted = topics.Where(t => SubmissionCheck.IsWaiting(t.State)).SelectMany(t => t.Questions).Where(q => Of(q) != null).Select(q => q.Id).ToHashSet();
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
