using SvoyaIgra.Agents;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>A bank in memory; what was asked of it is remembered.</summary>
public sealed class FakeBank : IQuestionBankService, IAuthorService, ITopicService, IQuestionService
{
    public List<BankTopicDto> Topics { get; } = [];
    public List<AuthorDto> Authors { get; } = [];
    public List<BankImport> Imports { get; } = [];

    /// <summary>Thrown by the next call, once.</summary>
    public Exception? Fails { get; set; }

    /// <summary>Which imports fail.</summary>
    public Func<BankImport, Exception?> ImportFails { get; set; } = _ => null;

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

    /// <summary>As the real bank does; most tests want their own order.</summary>
    public bool SortsTopics { get; set; }

    /// <summary>The bank is being read.</summary>
    public Action? Asked { get; set; }

    public async Task<IReadOnlyList<BankTopicDto>> GetBankAsync()
    {
        Asked?.Invoke();
        Check();
        var topics = Topics.ToList(); // as it was when the database was asked
        if (SortsTopics) topics = topics.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        await BankWaits;
        return topics;
    }

    public async Task<BankImportResult> ImportAsync(BankImport import)
    {
        if (ImportFails(import) is { } e) throw e;
        Imports.Add(import);
        await ImportWaits;
        Check();
        var (added, skipped, updated) = (0, 0, 0);
        foreach (var topic in import.Topics)
        {
            var known = Topics.Where(t => t.Name == topic.Name).SelectMany(t => t.Questions).Select(q => (q.Text, q.Answer)).ToHashSet();
            foreach (var q in topic.Questions.Where(q => q.UpdateId != null))
            {
                var old = Topics.SelectMany(t => t.Questions).Single(o => o.Id == q.UpdateId);
                Remove(old.Id);
                Put(old with { Type = q.Type, Difficulty = q.Difficulty, Text = q.Text, Answer = q.Answer });
                updated++;
            }
            var questions = topic.Questions.Where(q => q.UpdateId == null && !known.Contains((q.Text, q.Answer)))
                .Select(q => Question(q.Text, (int)q.Difficulty, q.Type, q.MultimediaId, import.AuthorName, q.Answer)).ToArray();
            (added, skipped) = (added + questions.Length, skipped + topic.Questions.Count(q => q.UpdateId == null) - questions.Length);
            if (questions.Length > 0) Topic(topic.Name, import.Lang, topic.Difficulty, questions);
        }
        return new BankImportResult(added, skipped, 0, import.Topics.Count, updated);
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

    public Task<TopicDto?> CreateTopicAsync(string name, TopicDifficulty difficulty, string lang, TopicRounds rounds = TopicRounds.Any)
    {
        Check();
        Topic(name, lang, difficulty);
        var topic = Topics[^1] = Topics[^1] with { Rounds = rounds };
        return Task.FromResult<TopicDto?>(new TopicDto { Id = topic.Id, Name = name, Lang = lang, Difficulty = difficulty, Rounds = rounds });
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

    /// <summary>A change of a question waits for it.</summary>
    public Task UpdateWaits { get; set; } = Task.CompletedTask;

    public async Task<QuestionDto?> UpdateQuestionAsync(UpdateQuestionRequestDto r)
    {
        await UpdateWaits;
        Check();
        if (Topics.SelectMany(t => t.Questions).FirstOrDefault(q => q.Id == r.Id) is not { } old) return null;
        Remove(r.Id);
        var topicId = r.NewTopic is { } topic ? NewTopicId(topic) : r.TopicId;
        Put(old with { MultimediaId = r.MultimediaId == null ? old.MultimediaId : MultimediaIds.IsEmpty(r.MultimediaId) ? null : r.MultimediaId, TopicId = topicId, AuthorId = r.AuthorId, AuthorName = Authors.Single(a => a.Id == r.AuthorId).Name, Type = r.Type, Difficulty = r.Difficulty, Text = r.Text.Trim(), Answer = r.Answer.Trim() });
        return new QuestionDto { Id = r.Id, TopicId = topicId };
    }

    public Task CreateWaits { get; set; } = Task.CompletedTask;

    /// <summary>The question is stored, and nobody hears of it.</summary>
    public Exception? FailsAfterWriting { get; set; }

    public async Task<QuestionDto?> CreateQuestionAsync(CreateQuestionRequestDto r)
    {
        await CreateWaits;
        Check();
        var topicId = r.NewTopic is { } topic ? NewTopicId(topic) : r.TopicId;
        var id = ++_id;
        Put(new BankQuestionDto(id, topicId, r.Type, r.Difficulty, r.Text.Trim(), r.Answer.Trim(), r.AuthorId, Authors.Single(a => a.Id == r.AuthorId).Name,
            MultimediaIds.IsEmpty(r.MultimediaId) ? null : r.MultimediaId));
        if (FailsAfterWriting is { } broken) throw broken;
        return new QuestionDto { Id = id, TopicId = topicId, Text = r.Text.Trim(), Answer = r.Answer.Trim() };
    }

    /// <summary>The new topics that were asked for; one that is there already was not looked for before.</summary>
    public List<NewTopicDto> NewTopics { get; } = [];

    private int NewTopicId(NewTopicDto topic)
    {
        NewTopics.Add(topic);
        if (Topics.Find(t => t.Name.Equals(topic.Name, StringComparison.OrdinalIgnoreCase) && t.Lang == topic.Lang && t.Difficulty == topic.Difficulty) is { } known) return known.Id;
        Topic(topic.Name, topic.Lang, topic.Difficulty);
        Topics[^1] = Topics[^1] with { Rounds = topic.Rounds };
        return Topics[^1].Id;
    }

    public Task<QuestionDto?> DeleteQuestionAsync(int id)
    {
        Check();
        Remove(id);
        return Task.FromResult<QuestionDto?>(new QuestionDto { Id = id });
    }

    private void Remove(int id)
    {
        for (var i = 0; i < Topics.Count; i++) Topics[i] = Topics[i] with { Questions = Topics[i].Questions.Where(q => q.Id != id).ToList() };
    }

    private void Put(BankQuestionDto q)
    {
        var i = Topics.FindIndex(t => t.Id == q.TopicId);
        Topics[i] = Topics[i] with { Questions = [.. Topics[i].Questions, q] };
    }

    public Task UpdateTopicAsync(int id, string name, string lang, TopicRounds rounds)
    {
        Check();
        var i = Topics.FindIndex(t => t.Id == id);
        if (Topics.Any(t => t.Id != id && t.Name == name && t.Lang == lang)) throw new BankRuleException($"Тема «{name}» уже есть");
        Topics[i] = Topics[i] with { Name = name, Lang = lang, Rounds = rounds };
        return Task.CompletedTask;
    }

    public Task SetRoundsAsync(int id, TopicRounds rounds) => throw new NotSupportedException();

    public Task DeleteTopicAsync(int id)
    {
        Check();
        Topics.RemoveAll(t => t.Id == id);
        return Task.CompletedTask;
    }

    public Task MergeTopicsAsync(int fromId, int intoId)
    {
        Check();
        foreach (var q in Topics.Single(t => t.Id == fromId).Questions) Put(q with { TopicId = intoId });
        return DeleteTopicAsync(fromId);
    }

    public Task UpdateAuthorAsync(int id, string name)
    {
        Check();
        Authors.Single(a => a.Id == id).Name = name;
        return Task.CompletedTask;
    }

    public Task DeleteAuthorAsync(int id)
    {
        Check();
        Authors.RemoveAll(a => a.Id == id);
        return Task.CompletedTask;
    }

    // ---- games ----

    public List<BankGameDto> Games { get; } = [];
    public List<QuestionUseDto> Uses { get; } = [];
    public List<QuestionRemarkDto> Remarks { get; } = [];

    public Task<BankGamesDto> GetGamesAsync() => Task.FromResult(new BankGamesDto(Games.AsEnumerable().Reverse().ToList(), Uses.ToList(), Remarks.ToList()));

    /// <summary>A game with "Ведущий" and "Игрок"; true: the question was opened there.</summary>
    public BankGameDto Game(string name, bool isFinished, params (BankQuestionDto Question, bool IsPlayed)[] board)
    {
        var game = new BankGameDto(Guid.NewGuid(), name, new DateTime(2026, 12, 25).AddDays(Games.Count), isFinished, [new GamePersonDto(1, "Ведущий"), new GamePersonDto(2, "Игрок")]);
        Games.Add(game);
        Uses.AddRange(board.Select(b => new QuestionUseDto(game.Id, b.Question.Id, b.IsPlayed ? new DateTime(2026, 12, 25) : null, null, null)));
        return game;
    }

    public Task DismissPatchAsync(Guid gameId, int questionId)
    {
        Check();
        var i = Uses.FindIndex(u => u.GameId == gameId && u.QuestionId == questionId);
        Uses[i] = Uses[i] with { IsPatchDismissed = true };
        return Task.CompletedTask;
    }

    /// <summary>The question had another text in the game it was put into last.</summary>
    public void Patch(BankQuestionDto question, string? text, string? answer)
    {
        var i = Uses.FindLastIndex(u => u.QuestionId == question.Id);
        Uses[i] = Uses[i] with { TextPatch = text, AnswerPatch = answer };
    }

    public void Remark(BankGameDto game, BankQuestionDto question, string text) => Remarks.Add(new QuestionRemarkDto(game.Id, question.Id, DateTime.Now, text));

    /// <summary>Advices of nobody.</summary>
    public static AdviceStore NoAdvices() => new(Path.Combine(Path.GetTempPath(), $"advice-{Guid.NewGuid()}.json"));

    /// <summary>A card on this bank, for the tests that are not about it.</summary>
    public QuestionCardViewModel Card(BankState state, IMultimediaStore store, ErrorStripViewModel errors, FakeDialogs? dialogs = null, bool isS3 = false, DraftMedia? drafts = null)
    {
        drafts ??= new DraftMedia(store, Path.Combine(Path.GetTempPath(), "svoyaigra-drafts-tests"));
        return new(state, this, this, store, new QuestionMedia(store), dialogs ?? new FakeDialogs(), new StoreKind(isS3),
            new QuestionEditViewModel(state, this, drafts, errors), drafts, new GameThemes(Path.Combine(Path.GetTempPath(), "no-theme-here.json")), errors);
    }

    /// <summary>The screen of the agents on a free port, with settings nobody has saved.</summary>
    public AgentsViewModel Agents(BankState state, IMultimediaStore store, ErrorStripViewModel errors, QuestionEditViewModel? edit = null, IUiThread? ui = null, FakeDialogs? dialogs = null, DraftMedia? drafts = null)
    {
        ui ??= new SameThread();
        drafts ??= new DraftMedia(store, Path.Combine(Path.GetTempPath(), "svoyaigra-drafts-tests"));
        return new AgentsViewModel(new AgentBank(state, edit ?? new QuestionEditViewModel(state, this, drafts, errors), new SetImporter(this, store), drafts, ui), new NoReview(),
            new AgentSettingsStore(Path.Combine(Path.GetTempPath(), $"agents-{Guid.NewGuid()}.json")), new AgentPort(0), dialogs ?? new FakeDialogs(), ui, errors);
    }

    Task<QuestionDto?> IQuestionService.GetQuestionAsync(int id) => throw new NotSupportedException();
    Task<IEnumerable<QuestionDto>?> IQuestionService.GetQuestionsByAuthorAsync(int authorId) => throw new NotSupportedException();
    Task<IEnumerable<QuestionDto>?> IQuestionService.GetQuestionsByTopicAsync(int topicId) => throw new NotSupportedException();
    Task<AuthorDto?> IAuthorService.GetAuthorAsync(int id) => throw new NotSupportedException();
    Task<AuthorDto?> IAuthorService.GetAuthorAsync(string name) => throw new NotSupportedException();
    Task<TopicDto?> ITopicService.GetTopicAsync(int id) => throw new NotSupportedException();
    Task<TopicDto?> ITopicService.GetTopicAsync(string name) => throw new NotSupportedException();
    Task<TopicDto?> ITopicService.CreateTopicAsync(string name, TopicDifficulty difficulty) => throw new NotSupportedException();
    IEnumerable<TopicDto> ITopicService.GetAllTopics() => throw new NotSupportedException();
}

/// <summary>A PC that does not know the bot.</summary>
public sealed class NoReview : IAgentReview
{
    public bool IsConfigured => false;
    public Task<IReadOnlyList<AgentSubmission>> ListAsync() => throw new NotSupportedException();
    public Task<IReadOnlyList<AgentSubmissionQuestion>> ReadAsync(Guid topicId) => throw new NotSupportedException();
    public Task<byte[]> PictureAsync(Guid questionId, MultimediaForEnum place) => throw new NotSupportedException();
    public Task<AgentAdviceTaken> AdviseAsync(Guid questionId, string version, AdviceVerdict verdict, string? note, string? forReviewer, AgentCorrection? correction, IReadOnlyList<AgentClaim> claims) => throw new NotSupportedException();
    public Task<IReadOnlyList<ClaimSource>> TryAsync(IReadOnlyList<AgentSource> sources) => throw new NotSupportedException();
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
