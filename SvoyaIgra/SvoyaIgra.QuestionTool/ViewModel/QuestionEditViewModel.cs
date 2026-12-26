using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

public sealed record Option<T>(T Value, string Name);

public sealed record TopicOption(int Id, string Name);

public sealed record AuthorOption(int Id, string Name);

/// <summary>
/// The texts and the place of the question on the card. What is written and not saved is a draft of its question: it waits
/// while the user looks at others. A question that is not in the bank yet is a draft with a negative Id.
/// </summary>
public partial class QuestionEditViewModel : ObservableObject
{
    /// <param name="Original">The question the draft was begun on.</param>
    /// <param name="IsFromAgent">An agent wrote it and the user has not touched it.</param>
    /// <param name="MediaId">All files the question will have, in <see cref="DraftMedia"/>; null: those it has in the bank.</param>
    private sealed record Draft(BankQuestionDto Original, BankQuestionDto Now, bool IsFromAgent = false, string? MediaId = null);

    private readonly BankState _bank;
    private readonly IQuestionService _questions;
    private readonly ErrorStripViewModel _errors;
    private readonly DraftMedia _media;
    private readonly Dictionary<int, Draft> _drafts = [];
    private readonly HashSet<int> _saving = [];
    private readonly Dictionary<int, BankQuestionDto> _settling = []; // written, and the bank here does not have it yet
    private BankQuestionDto? _question;
    private bool _isFilling;
    private int _newId;
    private int? _lastAuthor;

    [ObservableProperty] private string _text = "";
    [ObservableProperty] private string _answer = "";
    [ObservableProperty] private Option<QuestionType>? _type;
    [ObservableProperty] private Option<QuestionDifficulty>? _level;
    [ObservableProperty] private AuthorOption? _author;
    [ObservableProperty] private TopicOption? _topic;

    [ObservableProperty] private IReadOnlyList<Option<QuestionDifficulty>> _levels = [];
    [ObservableProperty] private IReadOnlyList<AuthorOption> _authors = [];
    /// <summary>Those the question can go to: a question of a round has no place in a final.</summary>
    [ObservableProperty] private IReadOnlyList<TopicOption> _topics = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(CancelCommand))]
    private bool _isDirty;

    /// <summary>Why it cannot be saved; empty: it can.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _problems = "";

    /// <summary>What the user should know about the draft.</summary>
    [ObservableProperty] private string _remark = "";

    /// <summary>The games that are not over and have it on their board.</summary>
    [ObservableProperty] private string _gamesRemark = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private bool _isNew;

    public IReadOnlyList<Option<QuestionType>> Types { get; } =
        Enum.GetValues<QuestionType>().Select(t => new Option<QuestionType>(t, BankCounts.TypeName(t))).ToList();

    public ConfirmationViewModel Confirmation { get; } = new();

    public QuestionEditViewModel(BankState bank, IQuestionService questions, DraftMedia media, ErrorStripViewModel errors)
    {
        (_bank, _questions, _media, _errors) = (bank, questions, media, errors);
        _bank.UnsavedIn = topicId => _drafts.Values.Count(d => StoredTopic(d.Now.TopicId) == topicId);
        _bank.TopicMoved += (from, into) =>
        {
            BankQuestionDto Moved(BankQuestionDto q) => q.TopicId == from ? q with { TopicId = into } : q;
            foreach (var (id, draft) in _drafts.ToList()) _drafts[id] = draft with { Original = Moved(draft.Original), Now = Moved(draft.Now) };
            foreach (var (id, stored) in _storedTopics.ToList()) if (stored == from) _storedTopics[id] = into;
        };
        _bank.QuestionStored += SettleDraft; // before the card hears of it: this is made first
    }

    /// <summary>A draft came, changed or went.</summary>
    public event Action<int>? DraftChanged;

    public int DraftCount => _drafts.Count;

    public bool HasDraft(int questionId) => _drafts.ContainsKey(questionId);

    /// <summary>Questions that are not in the bank yet.</summary>
    public IEnumerable<BankQuestionDto> NewQuestions => _drafts.Values.Select(NowOf).Where(q => q.Id < 0);

    /// <summary>The question as it is in the fields, also unsaved. What is not chosen (its topic may be gone) is as it was.</summary>
    public BankQuestionDto? Current => _question == null ? null : _question with
    {
        Text = Text, Answer = Answer, Type = Type?.Value ?? _question.Type, Difficulty = Level?.Value ?? _question.Difficulty,
        TopicId = Topic?.Id ?? _question.TopicId, AuthorId = Author?.Id ?? _question.AuthorId, AuthorName = Author?.Name ?? _question.AuthorName,
    };

    /// <summary>A question for the first level the topic has none for, by the author used last.</summary>
    public BankQuestionDto AddNew(int topicId)
    {
        var topic = TopicOf(topicId);
        var taken = topic.Questions.Concat(NewQuestions.Where(q => q.TopicId == topicId)).Select(q => (int)q.Difficulty).ToHashSet();
        var level = topic.Difficulty == TopicDifficulty.Final ? BoardRules.FinalLevel : Enumerable.Range(1, BoardRules.LevelsCount).FirstOrDefault(l => !taken.Contains(l), 1);
        return Begin(topicId, QuestionType.Text, (QuestionDifficulty)level, "", "", isFromAgent: false);
    }

    private BankQuestionDto Begin(int topicId, QuestionType type, QuestionDifficulty level, string text, string answer, bool isFromAgent, string? mediaId = null)
    {
        var author = _bank.Authors.FirstOrDefault(a => a.Id == _lastAuthor)
            ?? _bank.Authors.MaxBy(a => _bank.Questions.Count(q => q.AuthorId == a.Id)) ?? throw new BankRuleException("Сначала создайте автора на экране «Авторы»");
        var question = new BankQuestionDto(--_newId, topicId, type, level, text, answer, author.Id, author.Name, null);
        _drafts[question.Id] = new Draft(question, question, isFromAgent, mediaId);
        return question;
    }

    public void Show(BankQuestionDto? question)
    {
        Confirmation.Cancel();
        _question = question;
        IsNew = question?.Id < 0;
        Remark = "";
        if (question == null)
        {
            (IsDirty, Problems, GamesRemark, IsTopicNew) = (false, "", "", false);
            return;
        }
        var shown = question;
        if (_drafts.TryGetValue(question.Id, out var draft))
        {
            shown = NowOf(draft);
            var isChanged = !IsNew && IsOutdated(draft, question);
            if (draft.IsFromAgent)
                Remark = IsNew ? "Вопрос предложил агент: проверьте его, прежде чем сохранить"
                    : $"Правку предложил агент. Сейчас в базе {DifferencesOf(question, draft)}" + (isChanged ? ". Вопрос изменился уже после этой правки: сохранение вернёт то, что в полях" : "");
            else if (isChanged)
            {
                _drafts[question.Id] = draft with { Original = question };
                Remark = Differs(draft.Original, question) ? $"Пока вы правили, вопрос изменился в базе: «{question.Text}» — «{question.Answer}». Сохранение запишет ваш вариант"
                    : "Пока вы правили, у вопроса в базе появились другие файлы. Сохранение поставит те, что здесь";
            }
        }
        ShowGames(question.Id);
        Fill(shown);
        Update();
    }

    /// <summary>Which open games have it, and what a change here does there.</summary>
    private void ShowGames(int questionId)
    {
        var lines = _bank.UsesOf(questionId).Where(u => !u.Game.IsFinished).DistinctBy(u => u.Game.Id).Select(u => $"«{u.Game.Name}»: " +
            (u.Game.IsAway ? "пакет уже выгружен, там останется старый текст"
            : u.Use.TextPatch != null || u.Use.AnswerPatch != null ? "там у вопроса свой текст"
            : u.Game.IsStarted ? "игра уже началась, новый текст появится, если загрузить её заново"
            : "новый текст попадёт и туда")).ToList();
        GamesRemark = lines.Count == 0 ? "" : $"Стоит на доске. {string.Join("; ", lines)}";
    }

    private void Fill(BankQuestionDto shown)
    {
        _isFilling = true;
        var kind = FindTopic(shown.TopicId)?.Difficulty ?? TopicDifficulty.Round;
        Levels = (kind == TopicDifficulty.Final ? [QuestionDifficulty.LevelFinal] : Enumerable.Range(1, BoardRules.LevelsCount).Select(l => (QuestionDifficulty)l))
            .Select(l => new Option<QuestionDifficulty>(l, BankCounts.PriceOf(l))).ToList();
        Topics = OptionsOf(kind, shown.TopicId);
        Authors = _bank.Authors.Select(a => new AuthorOption(a.Id, a.Name)).ToList();
        (Text, Answer) = (shown.Text, shown.Answer);
        Type = Types.First(t => t.Value == shown.Type);
        Level = Levels.FirstOrDefault(l => l.Value == shown.Difficulty);
        Topic = Topics.FirstOrDefault(t => t.Id == shown.TopicId);
        ShowNewTopic();
        Author = Authors.FirstOrDefault(a => a.Id == shown.AuthorId);
        _isFilling = false;
    }

    partial void OnTextChanged(string value) => OnEdited();
    partial void OnAnswerChanged(string value) => OnEdited();
    partial void OnTypeChanged(Option<QuestionType>? value) => OnEdited();
    partial void OnLevelChanged(Option<QuestionDifficulty>? value) => OnEdited();
    partial void OnAuthorChanged(AuthorOption? value) => OnEdited();
    partial void OnTopicChanged(TopicOption? oldValue, TopicOption? newValue)
    {
        if (_isFilling) return;
        var isWanted = newValue == WantsNewTopic;
        if (isWanted) BeginTopic(oldValue);
        ShowNewTopic();
        OnEdited();
        if (isWanted) DraftProposed?.Invoke();
    }

    private void OnEdited()
    {
        if (_isFilling || _question is not { } question || Current is not { } now) return;
        Confirmation.Cancel(); // it asked about something else
        var draft = _drafts.GetValueOrDefault(question.Id);
        if (IsNew || draft?.MediaId != null || Differs(question, now)) _drafts[question.Id] = new Draft(draft?.Original ?? question, now, MediaId: draft?.MediaId);
        else _drafts.Remove(question.Id);
        Update();
        DraftChanged?.Invoke(question.Id);
    }

    private void Update()
    {
        IsDirty = _question != null && _drafts.ContainsKey(_question.Id);
        var topic = Topic == null ? null : FindTopic(Topic.Id);
        var kind = topic?.Difficulty ?? TopicDifficulty.Round;
        Problems = Current is not { } now ? "" : string.Join("; ",
            [.. Topic == null ? ["выберите тему"] : Array.Empty<string>(), .. Level == null ? ["выберите цену"] : Array.Empty<string>(), .. Author == null ? ["выберите автора"] : Array.Empty<string>(),
             .. topic?.Id < 0 && ProblemOfName(topic.Name) is { } problem ? [problem] : Array.Empty<string>(),
             .. QuestionCheck.ProblemsOf(kind, now.Type, now.Difficulty, now.Text, now.Answer)]);
        SaveCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    /// <summary>What the question of the bank says where the draft says something else.</summary>
    private static string DifferencesOf(BankQuestionDto stored, Draft proposed)
    {
        var draft = proposed.Now;
        var differences = new List<string>();
        if (stored.Text.ReplaceLineEndings("\n") != draft.Text.ReplaceLineEndings("\n")) differences.Add($"вопрос «{stored.Text}»");
        if (stored.Answer.ReplaceLineEndings("\n") != draft.Answer.ReplaceLineEndings("\n")) differences.Add($"ответ «{stored.Answer}»");
        if (stored.Difficulty != draft.Difficulty) differences.Add($"цена {BankCounts.PriceOf(stored.Difficulty)}");
        if (stored.Type != draft.Type) differences.Add($"тип «{BankCounts.TypeName(stored.Type)}»");
        if (proposed.MediaId != null) differences.Add(stored.MultimediaId == null ? "нет файлов" : "другие файлы");
        return differences.Count == 0 ? "то же самое" : string.Join(", ", differences);
    }

    /// <summary>The bank has got something else since the draft was begun; files count only for a draft that has some.</summary>
    private static bool IsOutdated(Draft draft, BankQuestionDto stored) => Differs(draft.Original, stored)
        || (draft.MediaId != null && !string.Equals(draft.Original.MultimediaId, stored.MultimediaId, StringComparison.OrdinalIgnoreCase));

    private static bool Differs(BankQuestionDto a, BankQuestionDto b) => Content(a) != Content(b);

    private static string Content(BankQuestionDto q) =>
        (q.TopicId, q.Type, q.Difficulty, q.AuthorId, q.Text.ReplaceLineEndings("\n"), q.Answer.ReplaceLineEndings("\n")).ToString();

    private static string NamesOf(IEnumerable<BankGameDto> games) => string.Join(", ", games.Select(g => $"«{g.Name}»"));

    private bool CanSave() => IsDirty && Problems.Length == 0 && _question != null && !_saving.Contains(_question.Id) && !_changingFiles.Contains(_question.Id);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        var (question, now) = (_question!, Current!);
        var topicId = TopicToStoreIn(now.TopicId);
        var isMoved = question.Id > 0 && (topicId, now.Difficulty) != (question.TopicId, question.Difficulty);
        if (isMoved || question.Id < 0 || (now.AuthorId, topicId) != (question.AuthorId, question.TopicId))
        {
            if (await OpenGamesNowAsync(question) is not { } games || _question?.Id != question.Id) return;
            var warnings = new List<string>();
            if (isMoved && games.Count > 0) warnings.Add($"Вопрос стоит на доске: {NamesOf(games)}. Там он останется на старом месте, а в банке переедет.");
            if (_bank.OpenGamesSpoiledBy(now.AuthorId, topicId) is { Count: > 0 } spoiled)
                warnings.Add($"{now.AuthorName} играет в {NamesOf(spoiled)}, а тема стоит там на доске: с вопросом игрока её придётся заменить.");
            if (warnings.Count > 0)
            {
                Confirmation.Ask(string.Join(" ", warnings), "Всё равно сохранить", () => StoreAsync(question, now));
                return;
            }
        }
        await StoreAsync(question, now);
    }

    /// <summary>The open games that have the question, asked for now; null: they could not be read.</summary>
    private async Task<IReadOnlyList<BankGameDto>?> OpenGamesNowAsync(BankQuestionDto question)
    {
        try
        {
            await _bank.LoadGamesAsync();
            return _bank.OpenGamesOf(question.Id);
        }
        catch (Exception e)
        {
            _errors.Show(e);
            return null;
        }
    }

    private async Task StoreAsync(BankQuestionDto question, BankQuestionDto now)
    {
        if (_changingFiles.Contains(question.Id))
        {
            _errors.Show("Файлы вопроса ещё копируются: сохраните, когда они будут готовы");
            return;
        }
        if (!_saving.Add(question.Id)) return;
        Update();
        _errors.Close();
        try
        {
            now = now with { Text = now.Text.Trim(), Answer = now.Answer.Trim() };
            var (saved, files) = await WriteAsync(question, now);
            _lastAuthor = now.AuthorId;
            var newTopic = now.TopicId < 0 ? now.TopicId : (int?)null;
            now = now with { TopicId = saved.TopicId };
            // The files may have changed meanwhile, if they are not part of what was saved.
            var stored = now with { Id = saved.Id, MultimediaId = files == null ? _bank.Find(saved.Id)?.MultimediaId : files.Value.Id };
            _settling[question.Id] = now;
            await TopicIsStoredAsync(newTopic, saved.TopicId);
            if (files != null && question.Id > 0) _bank.SetMedia(stored.Id, stored.MultimediaId, files.Value.Files);
            await _bank.PutAsync(question.Id, stored);
            DraftChanged?.Invoke(stored.Id);
            // Another question of the same new topic may be on the card by now.
            if (newTopic != null && _question is { } shown && shown.Id != stored.Id) Show(shown);
        }
        catch (Exception e)
        {
            _errors.Show(e);
        }
        finally
        {
            _saving.Remove(question.Id);
            _settling.Remove(question.Id);
            Update();
        }
    }

    /// <summary>Files first, then one write into the bank: a failure leaves neither a question without its files nor files without a question.</summary>
    private async Task<(QuestionDto Saved, (string? Id, IReadOnlyList<MediaFile> Files)? Files)> WriteAsync(BankQuestionDto question, BankQuestionDto now)
    {
        // Two questions of one new topic, saved one right after the other, must not make it twice.
        await _writing.WaitAsync();
        try
        {
            var proposedTopic = now.TopicId;
            now = now with { TopicId = TopicToStoreIn(proposedTopic) };
            var newTopic = now.TopicId < 0 ? FindTopic(now.TopicId)! : null;
            var newTopicDto = newTopic == null ? null : new NewTopicDto(newTopic.Name.Trim(), newTopic.Lang, newTopic.Difficulty, newTopic.Rounds);
            var draftId = _drafts.GetValueOrDefault(question.Id)?.MediaId;
            var (storedId, files) = draftId == null ? (null, []) : await _media.StoreAsync(now.Type, draftId);
            try
            {
                var saved = question.Id < 0
                    ? await _questions.CreateQuestionAsync(new CreateQuestionRequestDto
                    {
                        TopicId = now.TopicId, NewTopic = newTopicDto, AuthorId = now.AuthorId, Type = now.Type, Difficulty = now.Difficulty, Text = now.Text, Answer = now.Answer,
                        MultimediaId = storedId ?? MultimediaIds.Empty,
                    })
                    : await _questions.UpdateQuestionAsync(new UpdateQuestionRequestDto
                    {
                        Id = now.Id, TopicId = now.TopicId, NewTopic = newTopicDto, AuthorId = now.AuthorId, Type = now.Type, Difficulty = now.Difficulty, Text = now.Text, Answer = now.Answer,
                        MultimediaId = storedId,
                    });
                if (saved == null) throw new BankRuleException("Этого вопроса больше нет в базе");
                if (proposedTopic < 0)
                {
                    _storedTopics[proposedTopic] = saved.TopicId; // its other drafts follow
                    _cameNew.Add(saved.TopicId);
                }
                return (saved, storedId == null ? null : (MultimediaIds.IsEmpty(storedId) ? null : storedId, files));
            }
            catch
            {
                await TakeBackAsync(storedId);
                throw;
            }
        }
        finally
        {
            _writing.Release();
        }
    }

    /// <summary>
    /// The saved question takes the place of its draft in one step with the card: until then the user may go on writing in it.
    /// What was written since the click is a draft on the new text.
    /// </summary>
    private void SettleDraft(int oldId, BankQuestionDto? stored)
    {
        if (!_settling.Remove(oldId, out var saved) || stored == null || !_drafts.Remove(oldId, out var draft)) return;
        _media.Forget(draft.MediaId);
        var left = NowOf(draft);
        if (Differs(left with { Text = left.Text.Trim(), Answer = left.Answer.Trim() }, saved))
            _drafts[stored.Id] = draft with { Original = stored, Now = left with { Id = stored.Id }, MediaId = null };
    }

    private bool CanCancel() => IsDirty && _question != null && !_saving.Contains(_question.Id); // what is being written cannot be thrown away

    /// <summary>Throws the draft away; a new question goes with it.</summary>
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        var question = _question!;
        if (_drafts.Remove(question.Id, out var draft)) _media.Forget(draft.MediaId);
        if (!IsNew) Show(question);
        DraftChanged?.Invoke(question.Id);
        if (draft?.MediaId != null) FilesChanged?.Invoke(question.Id);
    }

    /// <summary>The connection may have broken after the write: files a question has by now stay, and also when that cannot be asked.</summary>
    private async Task TakeBackAsync(string? storedId)
    {
        if (MultimediaIds.IsEmpty(storedId)) return;
        try
        {
            if (!await _bank.IsUsedAsync(storedId!)) await _media.TakeBackAsync(storedId!);
        }
        catch (Exception)
        {
            // The screen «Медиа» shows them if nobody uses them.
        }
    }

    private bool CanDelete() => _question != null && !IsNew && !_saving.Contains(_question.Id);

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        var question = _question!;
        if (await OpenGamesNowAsync(question) is not { } games || _question?.Id != question.Id) return;
        Confirmation.Ask($"Удалить вопрос «{question.Text}» — «{question.Answer}»? Вернуть его будет нельзя."
            + (games.Count == 0 ? "" : $" Он стоит на доске: {NamesOf(games)}, там клетка останется пустой."), "Удалить", async () =>
        {
            try
            {
                await _questions.DeleteQuestionAsync(question.Id);
                if (_drafts.Remove(question.Id, out var draft)) _media.Forget(draft.MediaId);
                _bank.Remove(question.Id);
            }
            catch (Exception e)
            {
                _errors.Show(e);
            }
        });
    }
}
