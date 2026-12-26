using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>A bank in memory; what was asked of it is remembered.</summary>
public sealed class FakeBank : IQuestionBankService, IAuthorService, ITopicService, IQuestionService
{
    public List<BankTopicDto> Topics { get; } = [];
    public List<AuthorDto> Authors { get; } = [];
    public List<BankImport> Imports { get; } = [];

    /// <summary>Thrown by the next call, once.</summary>
    public Exception? Fails { get; set; }

    /// <summary>An import waits for it.</summary>
    public Task ImportWaits { get; set; } = Task.CompletedTask;

    /// <summary>The question whether media are shared waits for it, reading the bank for the other one.</summary>
    public Task SharedWaits { get; set; } = Task.CompletedTask;
    public Task BankWaits { get; set; } = Task.CompletedTask;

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

    public async Task<IReadOnlyList<BankTopicDto>> GetBankAsync()
    {
        Check();
        var topics = Topics.ToList(); // as it was when the database was asked
        await BankWaits;
        return topics;
    }

    public async Task<BankImportResult> ImportAsync(BankImport import)
    {
        Imports.Add(import);
        await ImportWaits;
        Check();
        var (added, skipped) = (0, 0);
        foreach (var topic in import.Topics)
        {
            var known = Topics.Where(t => t.Name == topic.Name).SelectMany(t => t.Questions).Select(q => (q.Text, q.Answer)).ToHashSet();
            var questions = topic.Questions.Where(q => !known.Contains((q.Text, q.Answer)))
                .Select(q => Question(q.Text, (int)q.Difficulty, q.Type, q.MultimediaId, import.AuthorName, q.Answer)).ToArray();
            (added, skipped) = (added + questions.Length, skipped + topic.Questions.Count - questions.Length);
            if (questions.Length > 0) Topic(topic.Name, import.Lang, topic.Difficulty, questions);
        }
        return new BankImportResult(added, skipped, 0, import.Topics.Count);
    }

    public Task<IReadOnlySet<string>> GetUsedMultimediaIdsAsync() =>
        Task.FromResult<IReadOnlySet<string>>(Topics.SelectMany(t => t.Questions).Select(q => q.MultimediaId?.ToLowerInvariant()).OfType<string>().ToHashSet());

    public async Task<bool> IsMultimediaSharedAsync(int questionId)
    {
        await SharedWaits;
        var all = Topics.SelectMany(t => t.Questions).ToList();
        var id = all.Single(q => q.Id == questionId).MultimediaId;
        return id != null && all.Any(q => q.Id != questionId && string.Equals(q.MultimediaId, id, StringComparison.OrdinalIgnoreCase));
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

    public Task<QuestionDto?> SetQuestionMultimediaIdAsync(int id, string multimediaId)
    {
        Check();
        var topic = Topics.FindIndex(t => t.Questions.Any(q => q.Id == id));
        if (topic < 0) return Task.FromResult<QuestionDto?>(null);
        var stored = Guid.Parse(multimediaId) == Guid.Empty ? null : multimediaId;
        Topics[topic] = Topics[topic] with { Questions = Topics[topic].Questions.Select(q => q.Id == id ? q with { MultimediaId = stored } : q).ToList() };
        return Task.FromResult<QuestionDto?>(new QuestionDto { Id = id, MultimediaId = stored! });
    }

    /// <summary>A card on this bank, for the tests that are not about it.</summary>
    public QuestionCardViewModel Card(BankState state, IMultimediaStore store, ErrorStripViewModel errors) =>
        new(state, this, this, store, new QuestionMedia(store), new FakeDialogs(), new StoreKind(IsS3: false), errors);

    Task<QuestionDto?> IQuestionService.GetQuestionAsync(int id) => throw new NotSupportedException();
    Task<QuestionDto?> IQuestionService.CreateQuestionAsync(CreateQuestionRequestDto request) => throw new NotSupportedException();
    Task<QuestionDto?> IQuestionService.UpdateQuestionAsync(UpdateQuestionRequestDto request) => throw new NotSupportedException();
    Task<QuestionDto?> IQuestionService.DeleteQuestionAsync(int id) => throw new NotSupportedException();
    Task<IEnumerable<QuestionDto>?> IQuestionService.GetQuestionsByAuthorAsync(int authorId) => throw new NotSupportedException();
    Task<IEnumerable<QuestionDto>?> IQuestionService.GetQuestionsByTopicAsync(int topicId) => throw new NotSupportedException();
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
