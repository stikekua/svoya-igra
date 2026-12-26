using CommunityToolkit.Mvvm.ComponentModel;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <summary>What drafts have besides their texts: files, topics that are not in the bank yet, and agents that write them.</summary>
public partial class QuestionEditViewModel
{
    /// <summary>How many drafts of agents can wait: the user has to look at each of them.</summary>
    public const int MaxAgentDrafts = 50;

    /// <param name="ProposedName">The name it came with: who proposed it asks for it by that one, also after the user changed it.</param>
    private sealed record NewTopic(BankTopicDto Topic, string ProposedName);

    private readonly SemaphoreSlim _writing = new(1);
    private readonly HashSet<int> _changingFiles = [];
    private readonly Dictionary<int, NewTopic> _newTopics = []; // negative Ids; one without drafts is nowhere to be seen
    private readonly Dictionary<int, int> _storedTopics = [];   // new topics that are in the bank by now
    private readonly HashSet<int> _cameNew = [];                // those of the bank they went into; a merge takes them nowhere else
    private int _newTopicId;

    /// <summary>An agent wrote a draft or changed its own, or a new topic got another name.</summary>
    public event Action? DraftProposed;

    /// <summary>The draft has other files now.</summary>
    public event Action<int>? FilesChanged;

    public bool IsFromAgent(int questionId) => _drafts.TryGetValue(questionId, out var draft) && draft.IsFromAgent;

    /// <summary>Those the user has neither saved nor thrown away nor touched.</summary>
    public IEnumerable<BankQuestionDto> AgentDrafts => _drafts.Values.Where(d => d.IsFromAgent).Select(NowOf);

    // ---- topics that are not in the bank yet ----

    private int StoredTopic(int id) => _storedTopics.GetValueOrDefault(id, id);

    private BankQuestionDto NowOf(Draft draft) => draft.Now with { TopicId = StoredTopic(draft.Now.TopicId) };

    /// <summary>A topic of the bank, or a new one that has a negative Id until its first question is saved.</summary>
    public BankTopicDto? FindTopic(int id)
    {
        id = StoredTopic(id);
        return _bank.Topics.FirstOrDefault(t => t.Id == id) ?? _newTopics.GetValueOrDefault(id)?.Topic;
    }

    /// <summary>Those that have a draft, by name.</summary>
    public IReadOnlyList<BankTopicDto> NewTopics
    {
        get
        {
            var used = _drafts.Values.Select(d => d.Now.TopicId).ToHashSet();
            return _newTopics.Values.Select(t => t.Topic).Where(t => used.Contains(t.Id) && !_storedTopics.ContainsKey(t.Id)).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    /// <summary>The topic of the bank was a new one here, or has taken the questions of one.</summary>
    public bool WasNew(int topicId) => _cameNew.Contains(topicId);

    private BankTopicDto TopicOf(int topicId) => FindTopic(topicId) ?? throw new BankRuleException("Этой темы больше нет в базе");

    private static bool IsSame(BankTopicDto topic, string name, string lang, TopicDifficulty kind) =>
        topic.Lang == lang && topic.Difficulty == kind && string.Equals(topic.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase);

    private BankTopicDto? InBank(BankTopicDto topic) => _bank.Topics.Where(t => IsSame(t, topic.Name, topic.Lang, topic.Difficulty)).MinBy(t => t.Id);

    /// <summary>The bank may have got a topic of that name meanwhile: a second one would only hide it.</summary>
    private int TopicToStoreIn(int id) => FindTopic(id) is { Id: < 0 } topic && InBank(topic) is { } known ? known.Id : StoredTopic(id);

    private static string? ProblemOfName(string name) => name.Trim().Length switch
    {
        0 => "у новой темы нет имени",
        > DbConstants.StringLength => $"имя темы длиннее {DbConstants.StringLength} символов",
        _ => null,
    };

    /// <summary>The Id of a topic for new questions: that of the bank, one that was proposed before, or a new one.</summary>
    /// <exception cref="BankRuleException">It could not be stored.</exception>
    public int ProposeTopic(string name, string lang, TopicDifficulty kind, TopicRounds rounds)
    {
        if (ProblemOfName(name) is { } problem) throw new BankRuleException(problem);
        if (!Language.SupportedLangs.Contains(lang)) throw new BankRuleException($"Языка «{lang}» нет, есть {string.Join(", ", Language.SupportedLangs)}");
        if (!Enum.IsDefined(rounds)) throw new BankRuleException($"Таких раундов нет: {(int)rounds}");
        if (kind == TopicDifficulty.Final && rounds != TopicRounds.Any) throw new BankRuleException("У темы финала нет раундов");

        var topic = new BankTopicDto(_newTopicId - 1, name.Trim(), lang, kind, [], rounds);
        if (InBank(topic) is { } known) return known.Id;
        // One that has no draft left, or was deleted from the bank again, is not there any more: this one has its own rounds.
        var alive = NewTopics.Select(t => t.Id).ToHashSet();
        if (_newTopics.Values.LastOrDefault(t => (alive.Contains(t.Topic.Id) || _bank.Topics.Any(b => b.Id == StoredTopic(t.Topic.Id)))
                && (IsSame(t.Topic, name, lang, kind) || IsSame(t.Topic with { Name = t.ProposedName }, name, lang, kind))) is { } before)
            return StoredTopic(before.Topic.Id);
        _newTopics[--_newTopicId] = new NewTopic(topic, topic.Name);
        return topic.Id;
    }

    /// <summary>The question on the card goes into a topic that is not in the bank yet.</summary>
    [ObservableProperty] private bool _isTopicNew;

    /// <summary>Its name, which all its questions share.</summary>
    [ObservableProperty] private string _newTopicName = "";

    [ObservableProperty] private string _newTopicRemark = "";

    /// <summary>Not a topic: whoever chooses it gets a new one to name.</summary>
    public static readonly TopicOption WantsNewTopic = new(0, "＋ Новая тема…");

    /// <summary>For the user to see: a new topic has no name before one is written.</summary>
    public static string NameOf(BankTopicDto topic) => string.IsNullOrWhiteSpace(topic.Name) ? "Без имени" : topic.Name;

    /// <summary>The question on the card leaves its topic for a new one of the same language and kind.</summary>
    private void BeginTopic(TopicOption? from)
    {
        var before = FindTopic(from?.Id ?? _question!.TopicId);
        var id = before is { Id: < 0, Name: "" } ? before.Id : --_newTopicId;
        if (id != before?.Id) _newTopics[id] = new NewTopic(new BankTopicDto(id, "", before?.Lang ?? Language.LangCode_Ru, before?.Difficulty ?? TopicDifficulty.Round, []), "");
        _isFilling = true;
        Topics = OptionsOf(_newTopics[id].Topic.Difficulty, id);
        Topic = Topics.First(t => t.Id == id);
        _isFilling = false;
    }

    private IReadOnlyList<TopicOption> OptionsOf(TopicDifficulty kind, int topicId)
    {
        var added = NewTopics.ToList();
        // The last question of a new topic may be on its way out of it: it can go back.
        if (FindTopic(topicId) is { Id: < 0 } own && added.All(t => t.Id != own.Id)) added.Add(own);
        return [WantsNewTopic, .. added.Where(t => t.Difficulty == kind).Select(t => new TopicOption(t.Id, $"{NameOf(t)} — новая")),
            .. _bank.Topics.Where(t => t.Difficulty == kind).Select(t => new TopicOption(t.Id, t.Name))];
    }

    private void ShowNewTopic()
    {
        var wasFilling = _isFilling;
        _isFilling = true;
        var topic = Topic?.Id < 0 ? FindTopic(Topic.Id) : null;
        IsTopicNew = topic?.Id < 0;
        if (topic != null && NewTopicName.Trim() != topic.Name) NewTopicName = topic.Name;
        ShowTopicRemark(topic);
        _isFilling = wasFilling;
    }

    private void ShowTopicRemark(BankTopicDto? topic) => NewTopicRemark = topic == null ? ""
        : InBank(topic) is { } known ? $"Тема «{known.Name}» уже есть в базе: вопросы попадут в неё" : "Темы ещё нет в базе: она появится вместе с первым сохранённым вопросом"
            + (topic.Rounds == TopicRounds.Any ? "" : $". Только для раундов {TopicRoundRules.Text(topic.Rounds)}");

    partial void OnNewTopicNameChanged(string value)
    {
        if (_isFilling || Topic is not { Id: < 0 } option || !_newTopics.TryGetValue(option.Id, out var topic)) return;
        ChangeNewTopic(option.Id, value, topic.Topic.Lang, topic.Topic.Rounds);
    }

    /// <summary>A topic that is not in the bank yet; all its drafts go with it.</summary>
    public void ChangeNewTopic(int id, string name, string lang, TopicRounds rounds)
    {
        if (_storedTopics.ContainsKey(id) || !_newTopics.TryGetValue(id, out var topic)) throw new BankRuleException("Эта тема уже в базе: откройте её ещё раз");
        _newTopics[id] = topic with { Topic = topic.Topic with { Name = name.Trim(), Lang = lang, Rounds = rounds } };
        if (_question != null)
        {
            _isFilling = true;
            var chosen = Topic?.Id;
            Topics = OptionsOf(FindTopic(chosen ?? _question.TopicId)?.Difficulty ?? TopicDifficulty.Round, chosen ?? _question.TopicId);
            Topic = Topics.FirstOrDefault(t => t.Id == chosen);
            _isFilling = false;
            ShowNewTopic();
            Update();
        }
        DraftProposed?.Invoke();
    }

    /// <summary>The bank here learns of the topic, and its other drafts follow by <see cref="StoredTopic"/>.</summary>
    private async Task TopicIsStoredAsync(int? newTopic, int stored)
    {
        if (newTopic == null || _bank.Topics.Any(t => t.Id == stored)) return;
        try
        {
            await _bank.LoadAsync();
        }
        catch (Exception e)
        {
            _errors.Show(e); // the question is stored: the next reading shows it
        }
    }

    // ---- files ----

    /// <summary>The files on the card are those of the draft, not of the bank.</summary>
    public bool HasDraftFiles(int questionId) => questionId < 0 || _drafts.GetValueOrDefault(questionId)?.MediaId != null;

    /// <summary>The files of the question in the bank are being changed by the user; set by who changes them.</summary>
    public Func<int, bool> AreBankFilesChanging { get; set; } = _ => false;

    /// <summary>Null: it has none.</summary>
    public string? DraftFilesOf(int questionId) => _drafts.GetValueOrDefault(questionId)?.MediaId is { } id && !MultimediaIds.IsEmpty(id) ? id : null;

    /// <summary>The type its files have to fit.</summary>
    public QuestionType TypeOf(BankQuestionDto question) => HasDraftFiles(question.Id) && _drafts.TryGetValue(question.Id, out var draft) ? draft.Now.Type : question.Type;

    /// <summary>The user changes the files of a draft; the bank does not hear of it before the question is saved.</summary>
    /// <param name="build">Gets the Id of the draft's files, null if it has none, and returns the new one.</param>
    public async Task ChangeFilesAsync(int questionId, Func<QuestionMedia, string?, Task<string>> build)
    {
        if (_saving.Contains(questionId)) throw new MediaRefusedException("Вопрос как раз сохраняется");
        if (!_drafts.ContainsKey(questionId) || !_changingFiles.Add(questionId)) return;
        SaveCommand.NotifyCanExecuteChanged();
        try
        {
            var before = _drafts[questionId].MediaId;
            var id = await build(_media.Files, DraftFilesOf(questionId));
            if (!_drafts.TryGetValue(questionId, out var draft) || draft.MediaId != before)
            {
                _media.Forget(id); // thrown away meanwhile
                return;
            }
            _drafts[questionId] = draft with { MediaId = id, IsFromAgent = false };
            _media.Forget(before);
        }
        finally
        {
            _changingFiles.Remove(questionId);
            SaveCommand.NotifyCanExecuteChanged();
        }
        DraftChanged?.Invoke(questionId);
        FilesChanged?.Invoke(questionId);
    }

    // ---- agents ----

    /// <summary>A new question of an agent waits as a draft; what the user looks at does not change.</summary>
    /// <exception cref="BankRuleException">It could not be saved, or too many wait already.</exception>
    public BankQuestionDto ProposeNew(int topicId, QuestionType type, QuestionDifficulty level, string text, string answer) =>
        ProposeNew(topicId, type, level, text, answer, mediaId: null);

    /// <exception cref="MediaRefusedException">A file is not one the game could show there.</exception>
    public async Task<BankQuestionDto> ProposeNewAsync(int topicId, QuestionType type, QuestionDifficulty level, string text, string answer, IReadOnlyList<SourceFile> files)
    {
        CheckProposal(TopicOf(topicId), type, level, text, answer);
        CheckRoom();
        var mediaId = files.Count == 0 ? null : await _media.WithAsync(type, null, files);
        try
        {
            return ProposeNew(topicId, type, level, text, answer, mediaId); // checked again: the copying took its time
        }
        catch
        {
            _media.Forget(mediaId);
            throw;
        }
    }

    private BankQuestionDto ProposeNew(int topicId, QuestionType type, QuestionDifficulty level, string text, string answer, string? mediaId)
    {
        CheckProposal(TopicOf(topicId), type, level, text, answer);
        CheckRoom();
        var question = Begin(StoredTopic(topicId), type, level, text.Trim(), answer.Trim(), isFromAgent: true, mediaId);
        DraftProposed?.Invoke();
        return question;
    }

    /// <summary>A change of a question of the bank, or of a draft the agent wrote before; null: that part stays as it is.</summary>
    /// <exception cref="BankRuleException">The user is writing there or reading the draft, or it could not be saved so.</exception>
    public BankQuestionDto ProposeChange(int questionId, QuestionType? type, QuestionDifficulty? level, string? text, string? answer)
    {
        var (before, draft, stored) = ChangeableNow(questionId);
        return Propose(Changed(before, type, level, text, answer), before, draft, stored, draft?.MediaId);
    }

    public async Task<BankQuestionDto> ProposeChangeAsync(int questionId, QuestionType? type, QuestionDifficulty? level, string? text, string? answer, IReadOnlyList<SourceFile> files)
    {
        if (files.Count == 0) return ProposeChange(questionId, type, level, text, answer);
        var (before, draft, stored) = ChangeableNow(questionId);
        var now = Changed(before, type, level, text, answer);
        if (!_drafts.ContainsKey(questionId)) CheckRoom();

        // The place that is not named keeps what it has: in the draft, or in the bank.
        var own = draft?.MediaId ?? (stored == null ? null : await _media.TakeAsync(now.Type, stored.MultimediaId));
        string? mediaId = null;
        try
        {
            mediaId = await _media.WithAsync(now.Type, own, files);
            var (_, draftNow, storedNow) = ChangeableNow(questionId);
            if (draftNow != draft || storedNow != stored) throw new BankRuleException("Пока копировались файлы, вопрос изменился: прочитайте его ещё раз");
            return Propose(now, before, draft, stored, mediaId);
        }
        catch
        {
            _media.Forget(mediaId);
            throw;
        }
        finally
        {
            if (own != draft?.MediaId) _media.Forget(own);
        }
    }

    /// <summary>What a change of an agent starts from; a draft begun on an older text of the bank would bring that text back and does not count.</summary>
    private (BankQuestionDto Before, Draft? Draft, BankQuestionDto? Stored) ChangeableNow(int questionId)
    {
        var stored = _bank.Find(questionId);
        var draft = _drafts.GetValueOrDefault(questionId);
        if (draft is { IsFromAgent: false }) throw new BankRuleException("Этот вопрос сейчас правит пользователь");
        if (_saving.Contains(questionId)) throw new BankRuleException("Этот вопрос как раз сохраняется");
        if (_changingFiles.Contains(questionId) || AreBankFilesChanging(questionId)) throw new BankRuleException("Файлы этого вопроса сейчас меняет пользователь");
        // The text must not change between the look of the user and the click on "Сохранить".
        if (draft != null && _question?.Id == questionId) throw new BankRuleException("Этот черновик сейчас открыт у пользователя: он решает, что с ним делать");
        if (draft != null && stored != null && IsOutdated(draft, stored)) draft = null;
        var before = draft != null ? NowOf(draft) : stored ?? throw new BankRuleException(questionId < 0 ? "Этого черновика больше нет: его сохранили или отменили" : "Этого вопроса нет в базе");
        return (before, draft, stored);
    }

    private BankQuestionDto Changed(BankQuestionDto before, QuestionType? type, QuestionDifficulty? level, string? text, string? answer)
    {
        var now = before with { Type = type ?? before.Type, Difficulty = level ?? before.Difficulty, Text = text?.Trim() ?? before.Text, Answer = answer?.Trim() ?? before.Answer };
        CheckProposal(TopicOf(now.TopicId), now.Type, now.Difficulty, now.Text, now.Answer);
        return now;
    }

    private BankQuestionDto Propose(BankQuestionDto now, BankQuestionDto before, Draft? draft, BankQuestionDto? stored, string? mediaId)
    {
        if (stored != null && mediaId == null && !Differs(stored, now)) throw new BankRuleException("В базе вопрос уже такой");
        var replaced = _drafts.GetValueOrDefault(now.Id);
        if (replaced == null) CheckRoom();
        _drafts[now.Id] = new Draft(draft?.Original ?? before, now, IsFromAgent: true, mediaId);
        if (replaced?.MediaId != mediaId) _media.Forget(replaced?.MediaId);
        if (_question is { } shown && shown.Id == now.Id) Show(shown);
        DraftProposed?.Invoke();
        if (mediaId != null) FilesChanged?.Invoke(now.Id);
        return now;
    }

    private void CheckRoom()
    {
        if (_drafts.Values.Count(d => d.IsFromAgent) >= MaxAgentDrafts)
            throw new BankRuleException($"Черновиков уже {MaxAgentDrafts}: сначала пользователь должен их разобрать. Большой набор — это CSV и импорт");
    }

    private static void CheckProposal(BankTopicDto topic, QuestionType type, QuestionDifficulty level, string text, string answer)
    {
        if (QuestionCheck.ProblemsOf(topic.Difficulty, type, level, text, answer) is { Count: > 0 } problems) throw new BankRuleException(string.Join("; ", problems));
    }
}
