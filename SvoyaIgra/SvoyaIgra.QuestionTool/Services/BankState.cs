using System.Collections.Concurrent;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Services;

/// <summary>The bank as it was read last and which of its questions lack media; one for all screens.</summary>
public sealed class BankState(IQuestionBankService bank, IAuthorService authors, IMultimediaStore store, ErrorStripViewModel errors)
{
    private int _check;
    private readonly Dictionary<int, BankQuestionDto?> _changedSince = []; // questions changed since the bank was asked for; null: deleted
    private int _similarSearch;
    private ILookup<int, QuestionUseDto> _uses = Array.Empty<QuestionUseDto>().ToLookup(u => u.QuestionId);
    private IReadOnlyDictionary<Guid, BankGameDto> _games = new Dictionary<Guid, BankGameDto>();
    private readonly Dictionary<int, bool> _changed = []; // questions changed while a check runs: does it lack media now

    public IReadOnlyList<BankTopicDto> Topics { get; private set; } = [];

    /// <summary>The bank was read at least once.</summary>
    public bool IsRead { get; private set; }

    public IEnumerable<BankQuestionDto> Questions => Topics.SelectMany(t => t.Questions);

    /// <summary>By name.</summary>
    public IReadOnlyList<AuthorDto> Authors { get; private set; } = [];

    public BankGamesDto Games { get; private set; } = BankGamesDto.Empty;

    /// <summary>For every question that has some: those like it. Empty until they are found.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<SimilarQuestion>> Similar { get; private set; } = new Dictionary<int, IReadOnlyList<SimilarQuestion>>();

    public event Action? SimilarFound;

    public Task SimilarCheck { get; private set; } = Task.CompletedTask;

    /// <summary>Questions a game had another text for, which the bank does not have.</summary>
    public IReadOnlySet<int> Patched { get; private set; } = new HashSet<int>();

    /// <summary>Ids of the questions without a file the game can show; null until the first check ends and after one failed. While a new one runs it is what the last one found.</summary>
    public IReadOnlySet<int>? WithoutMedia { get; private set; }

    public bool MediaCheckFailed { get; private set; }

    /// <summary>The check of the media has ended, well or not.</summary>
    public event Action? MediaChecked;

    /// <summary>A question was saved, also in another topic, or created or deleted: its Id before, and what it is now.</summary>
    public event Action<int, BankQuestionDto?>? QuestionStored;

    /// <summary>A question got other files.</summary>
    public event Action<BankQuestionDto>? QuestionChanged;

    /// <summary>The check that runs; nobody has to wait for it.</summary>
    public Task MediaCheck { get; private set; } = Task.CompletedTask;

    /// <summary>Reads the bank and starts the check of its media.</summary>
    public async Task LoadAsync()
    {
        _changed.Clear();
        _changedSince.Clear();
        var topics = await bank.GetBankAsync();
        var games = await bank.GetGamesAsync();
        Authors = (await authors.GetAllAuthorsAsync()).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        (Topics, IsRead) = (topics, true);
        SetGames(games);
        foreach (var (id, question) in _changedSince.ToList()) Replace(id, question); // changed after it was read
        FindPatched();
        SimilarCheck = FindSimilarAsync(++_similarSearch);
        MediaCheckFailed = false; // what was found before stays until the new check knows better
        MediaCheck = CheckMediaAsync(++_check, Questions.Where(q => QuestionFiles.NeedsQuestionFile(q.Type)).ToList());
    }

    /// <summary>Asked for now: whether a question of the bank has these media.</summary>
    public async Task<bool> IsUsedAsync(string multimediaId) => (await bank.GetUsedMultimediaIdsAsync()).Contains(multimediaId.ToLowerInvariant());

    public BankQuestionDto? Find(int questionId) => Questions.FirstOrDefault(q => q.Id == questionId);

    /// <summary>The boards as they are now: another program may have prepared a game since the bank was read.</summary>
    public async Task LoadGamesAsync() => SetGames(await bank.GetGamesAsync());

    private void SetGames(BankGamesDto games)
    {
        Games = games;
        _games = games.Games.ToDictionary(g => g.Id);
        _uses = games.Uses.ToLookup(u => u.QuestionId);
        FindPatched();
    }

    /// <summary>The questions of one topic are in another now.</summary>
    public event Action<int, int>? TopicMoved;

    public void MovedTopic(int fromId, int intoId) => TopicMoved?.Invoke(fromId, intoId);

    /// <summary>How many questions of a topic are written and not saved; set by who keeps them.</summary>
    public Func<int, int> UnsavedIn { get; set; } = _ => 0;

    /// <summary>The question was switched to other media, which are these files. Its texts are those it has now.</summary>
    public void SetMedia(int questionId, string? multimediaId, IReadOnlyList<MediaFile> files)
    {
        if (Find(questionId) is not { } current) return;
        var question = current with { MultimediaId = multimediaId };
        var lacks = QuestionFiles.NeedsQuestionFile(question.Type) && QuestionFiles.Shown(question.Type, MultimediaForEnum.Question,
            files.Where(f => f.For == MultimediaForEnum.Question).Select(f => (f.Name, f.Kind))).Count == 0;
        _changed[question.Id] = lacks;
        if (WithoutMedia != null) WithoutMedia = WithoutMedia.Where(id => id != question.Id).Concat(lacks ? [question.Id] : Array.Empty<int>()).ToHashSet();
        _changedSince[question.Id] = question;
        Replace(question.Id, question);
        QuestionChanged?.Invoke(question);
    }

    /// <summary>A question was saved or, with a negative <paramref name="oldId"/>, created.</summary>
    public async Task PutAsync(int oldId, BankQuestionDto question)
    {
        // Its files may be changed while this waits for the store, and the store may not answer: the texts are saved all the same.
        var before = Find(question.Id) is { } known ? known.MultimediaId : question.MultimediaId;
        bool? lacks = null;
        try
        {
            var checkedNow = question with { MultimediaId = before };
            lacks = (await Task.Run(() => FindWithoutMediaAsync(QuestionFiles.NeedsQuestionFile(question.Type) ? [checkedNow] : []))).Count > 0;
        }
        catch (Exception)
        {
            // The mark stays as it was; the next check of the whole bank says what is wrong with the store.
        }
        var media = Find(question.Id) is { } current ? current.MultimediaId : question.MultimediaId;
        if (lacks is { } isWithout && media == before)
        {
            _changed[question.Id] = isWithout;
            if (WithoutMedia != null) WithoutMedia = WithoutMedia.Where(id => id != question.Id).Concat(isWithout ? [question.Id] : Array.Empty<int>()).ToHashSet();
        }
        Changed(oldId, question with { MultimediaId = media });
    }

    public void Remove(int questionId)
    {
        _changed[questionId] = false;
        if (WithoutMedia != null) WithoutMedia = WithoutMedia.Where(id => id != questionId).ToHashSet();
        Changed(questionId, null);
    }

    private void Changed(int oldId, BankQuestionDto? question)
    {
        _changedSince[question?.Id ?? oldId] = question;
        Replace(question?.Id ?? oldId, question);
        FindPatched();
        SimilarCheck = FindSimilarAsync(++_similarSearch);
        QuestionStored?.Invoke(oldId, question);
    }

    private void Replace(int id, BankQuestionDto? question) => Topics = Topics.Select(t =>
    {
        var others = t.Questions.Where(q => q.Id != id);
        if (question?.TopicId == t.Id) return t with { Questions = others.Append(question).OrderBy(q => q.Difficulty).ThenBy(q => q.Id).ToList() };
        return t.Questions.Any(q => q.Id == id) ? t with { Questions = others.ToList() } : t;
    }).ToList();

    private async Task FindSimilarAsync(int search)
    {
        var items = Topics.SelectMany(t => t.Questions.Select(q => new BankItem(q.Id, t.Lang, q.Type, q.Text, q.Answer))).ToList();
        var similar = await Task.Run(() => SimilarQuestions.Find(items));
        if (search != _similarSearch) return;
        Similar = similar;
        SimilarFound?.Invoke();
    }

    private void FindPatched() => Patched = Questions.Where(q => PatchesOf(q).Any()).Select(q => q.Id).ToHashSet();

    /// <summary>The boards that had the question, the latest game first.</summary>
    public IEnumerable<(BankGameDto Game, QuestionUseDto Use)> UsesOf(int questionId) =>
        _uses[questionId].Where(u => _games.ContainsKey(u.GameId)).Select(u => (_games[u.GameId], u)).OrderByDescending(u => u.Item1.Date);

    /// <summary>Games that are not over and have the question on their board.</summary>
    public IReadOnlyList<BankGameDto> OpenGamesOf(int questionId) => UsesOf(questionId).Select(u => u.Game).Where(g => !g.IsFinished).Distinct().ToList();

    /// <summary>The text of the last game that had one of its own, if the bank does not have it. The earlier ones were replaced by it.</summary>
    public IEnumerable<(BankGameDto Game, QuestionUseDto Use)> PatchesOf(BankQuestionDto question) =>
        UsesOf(question.Id).Where(u => u.Use.TextPatch != null || u.Use.AnswerPatch != null).Take(1).Where(u => !u.Use.IsPatchDismissed && ((u.Use.TextPatch ?? question.Text) != question.Text || (u.Use.AnswerPatch ?? question.Answer) != question.Answer));

    public IEnumerable<string> NotesOf(int questionId) =>
        Games.Notes.Where(n => n.QuestionId == questionId && _games.ContainsKey(n.GameId)).Select(n => $"{_games[n.GameId].Name}: {n.Text}");

    /// <summary>Games that are not over in which the author plays and which have the topic on their board: with a question of theirs in it the topic has to go.</summary>
    public IReadOnlyList<BankGameDto> OpenGamesSpoiledBy(int authorId, int topicId) =>
        Games.Games.Where(g => !g.IsFinished && g.TopicIds?.Contains(topicId) == true && g.PlayerAuthorIds?.Contains(authorId) == true).ToList();

    public bool WasPlayed(int questionId) => UsesOf(questionId).Any(u => u.Use.PlayedAt != null);

    /// <summary>What no game has opened yet.</summary>
    public Stock Unheard(IReadOnlyCollection<int> unwantedAuthors) => new(
        Topics.Select(t => new StockTopic(t.Id, t.Name, t.Difficulty == TopicDifficulty.Final, t.Rounds, t.Questions.Select(q => new StockQuestion(q.Id, (int)q.Difficulty, q.AuthorId)).ToList())).ToList(),
        Games.Uses.Where(u => u.PlayedAt != null).Select(u => new Hearing(u.QuestionId, u.PlayedAt!.Value, [])), players: null, new HashSet<int>(), unwantedAuthors.ToHashSet());

    /// <summary>Played or hosted a game in which the question was opened.</summary>
    public bool WasHeardBy(int questionId, int personId) => UsesOf(questionId).Any(u => u.Use.PlayedAt != null && u.Game.People.Any(p => p.Id == personId));

    private async Task CheckMediaAsync(int check, IReadOnlyList<BankQuestionDto> questions)
    {
        IReadOnlySet<int>? without = null;
        Exception? failure = null;
        try
        {
            // Off this thread: a store on a disk answers at once and would do all of it right here.
            without = await Task.Run(() => FindWithoutMediaAsync(questions));
        }
        catch (Exception e)
        {
            failure = e;
        }
        if (check != _check) return; // the bank was read again meanwhile
        WithoutMedia = without == null ? null
            : without.Where(id => !_changed.ContainsKey(id)).Concat(_changed.Where(c => c.Value).Select(c => c.Key)).ToHashSet();
        MediaCheckFailed = failure != null;
        if (failure != null) errors.ShowError($"Медиа не проверены: {failure.GetBaseException().Message}");
        MediaChecked?.Invoke();
    }

    private async Task<IReadOnlySet<int>> FindWithoutMediaAsync(IReadOnlyList<BankQuestionDto> questions)
    {
        var files = new ConcurrentDictionary<string, IReadOnlyList<(string Name, MediaType Kind)>>();
        await Parallel.ForEachAsync(questions.Select(q => q.MultimediaId?.ToLowerInvariant()).OfType<string>().Distinct(),
            new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (id, ct) =>
                files[id] = (await store.ListAsync(id, ct)).Where(f => f.For == MultimediaForEnum.Question)
                    .Select(f => (f.Name, QuestionMedia.KindOf(f.Name))).ToList());
        return questions.Where(q => q.MultimediaId == null
                || QuestionFiles.Shown(q.Type, MultimediaForEnum.Question, files[q.MultimediaId.ToLowerInvariant()]).Count == 0)
            .Select(q => q.Id).ToHashSet();
    }
}

public static class BankCounts
{
    /// <summary>How many of the levels 1–5 have a question.</summary>
    public static int LevelsWithQuestions(BankTopicDto topic) =>
        topic.Questions.Select(q => (int)q.Difficulty).Where(l => l is >= 1 and <= BoardRules.LevelsCount).Distinct().Count();

    /// <summary>A round topic that cannot fill its row of the board.</summary>
    public static bool IsIncomplete(BankTopicDto topic) =>
        topic.Difficulty == TopicDifficulty.Round && LevelsWithQuestions(topic) < BoardRules.LevelsCount;

    public static string KindName(TopicDifficulty kind) => kind == TopicDifficulty.Final ? "финал" : "раунд";

    /// <summary>"1 вопрос", "3 вопроса", "11 вопросов".</summary>
    public static string Questions(int count) => $"{count} " + (count % 100 is >= 11 and <= 14 ? "вопросов" : (count % 10) switch
    {
        1 => "вопрос",
        2 or 3 or 4 => "вопроса",
        _ => "вопросов",
    });

    /// <summary>What the question costs in the first round.</summary>
    public static string PriceOf(QuestionDifficulty level) =>
        level == QuestionDifficulty.LevelFinal ? "финал" : BoardRules.Price(1, (int)level).ToString();

    public static string TypeName(QuestionType type) => type switch
    {
        QuestionType.Text => "Текст",
        QuestionType.Picture => "Картинка",
        QuestionType.PictureSeries => "Серия картинок",
        QuestionType.Musical => "Музыка",
        QuestionType.Video => "Видео",
        QuestionType.Choice => "С вариантами",
        _ => type.ToString(),
    };
}
