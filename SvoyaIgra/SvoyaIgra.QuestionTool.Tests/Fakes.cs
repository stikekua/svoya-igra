using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>A bank in memory; what was asked of it is remembered.</summary>
public sealed class FakeBank : IQuestionBankService, IAuthorService, ITopicService
{
    public List<BankTopicDto> Topics { get; } = [];
    public List<AuthorDto> Authors { get; } = [];
    public List<BankImport> Imports { get; } = [];

    /// <summary>Thrown by the next call, once.</summary>
    public Exception? Fails { get; set; }

    /// <summary>An import waits for it.</summary>
    public Task ImportWaits { get; set; } = Task.CompletedTask;

    private int _id = 1000;

    private void Check()
    {
        if (Fails is not { } e) return;
        Fails = null;
        throw e;
    }

    public int Author(string name)
    {
        Authors.Add(new AuthorDto { Id = ++_id, Name = name });
        return _id;
    }

    public BankTopicDto Topic(string name, string lang = "ru", TopicDifficulty kind = TopicDifficulty.Round, params BankQuestionDto[] questions)
    {
        var id = ++_id;
        var topic = new BankTopicDto(id, name, lang, kind, questions.Select(q => q with { TopicId = id }).ToList());
        Topics.Add(topic);
        return topic;
    }

    public BankQuestionDto Question(string text, int level = 1, QuestionType type = QuestionType.Text, string? media = null, string author = "Kuanysh", string? answer = null)
    {
        var authorId = Authors.Find(a => a.Name == author)?.Id ?? Author(author);
        return new BankQuestionDto(++_id, 0, type, (QuestionDifficulty)level, text, answer ?? $"{text} answer", authorId, author, media);
    }

    public BankQuestionDto[] Levels(string text, params int[] levels) => levels.Select((l, i) => Question($"{text} {i + 1}", l)).ToArray();

    public Task<IReadOnlyList<BankTopicDto>> GetBankAsync()
    {
        Check();
        return Task.FromResult<IReadOnlyList<BankTopicDto>>(Topics.ToList());
    }

    public async Task<BankImportResult> ImportAsync(BankImport import)
    {
        Imports.Add(import);
        await ImportWaits;
        Check();
        foreach (var topic in import.Topics)
            Topic(topic.Name, import.Lang, topic.Difficulty, topic.Questions.Select(q => Question(q.Text, (int)q.Difficulty, q.Type, q.MultimediaId, import.AuthorName, q.Answer)).ToArray());
        return new BankImportResult(import.Topics.Sum(t => t.Questions.Count), 0, 0, import.Topics.Count);
    }

    public Task<IReadOnlySet<string>> GetUsedMultimediaIdsAsync() =>
        Task.FromResult<IReadOnlySet<string>>(Topics.SelectMany(t => t.Questions).Select(q => q.MultimediaId?.ToLowerInvariant()).OfType<string>().ToHashSet());

    public Task<bool> IsMultimediaSharedAsync(int questionId)
    {
        var all = Topics.SelectMany(t => t.Questions).ToList();
        var id = all.Single(q => q.Id == questionId).MultimediaId;
        return Task.FromResult(id != null && all.Any(q => q.Id != questionId && string.Equals(q.MultimediaId, id, StringComparison.OrdinalIgnoreCase)));
    }

    public Task<IEnumerable<AuthorDto>> GetAllAuthorsAsync() => Task.FromResult<IEnumerable<AuthorDto>>(Authors.ToList());

    public Task<AuthorDto?> CreateAuthorAsync(string name)
    {
        Check();
        Author(name);
        return Task.FromResult<AuthorDto?>(Authors[^1]);
    }

    public Task<TopicDto?> CreateTopicAsync(string name, TopicDifficulty difficulty, string lang)
    {
        Check();
        var topic = Topic(name, lang, difficulty);
        return Task.FromResult<TopicDto?>(new TopicDto { Id = topic.Id, Name = name, Lang = lang, Difficulty = difficulty });
    }

    Task<AuthorDto?> IAuthorService.GetAuthorAsync(int id) => throw new NotSupportedException();
    Task<AuthorDto?> IAuthorService.GetAuthorAsync(string name) => throw new NotSupportedException();
    Task<AuthorDto?> IAuthorService.UpdateAuthorAsync(int id, string name) => throw new NotSupportedException();
    Task<AuthorDto?> IAuthorService.DeleteAuthorAsync(int id) => throw new NotSupportedException();
    Task<TopicDto?> ITopicService.GetTopicAsync(int id) => throw new NotSupportedException();
    Task<TopicDto?> ITopicService.GetTopicAsync(string name) => throw new NotSupportedException();
    Task<TopicDto?> ITopicService.CreateTopicAsync(string name, TopicDifficulty difficulty) => throw new NotSupportedException();
    Task<TopicDto?> ITopicService.UpdateTopicAsync(int id, string name, TopicDifficulty difficulty) => throw new NotSupportedException();
    Task<TopicDto?> ITopicService.DeleteTopicAsync(int id) => throw new NotSupportedException();
    IEnumerable<TopicDto> ITopicService.GetAllTopics() => throw new NotSupportedException();
}

public sealed class FakeNavigator : INavigator
{
    public List<(Screen Screen, QuestionFilter? Filter)> Opened { get; } = [];

    public Task OpenAsync(Screen screen, QuestionFilter? filter = null)
    {
        Opened.Add((screen, filter));
        return Task.CompletedTask;
    }
}
