using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.MultimediaProvider.Stores;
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
    private sealed record Draft(BankQuestionDto Original, BankQuestionDto Now);

    private readonly BankState _bank;
    private readonly IQuestionService _questions;
    private readonly ErrorStripViewModel _errors;
    private readonly Dictionary<int, Draft> _drafts = [];
    private readonly HashSet<int> _saving = [];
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

    public QuestionEditViewModel(BankState bank, IQuestionService questions, ErrorStripViewModel errors)
    {
        (_bank, _questions, _errors) = (bank, questions, errors);
        _bank.UnsavedIn = topicId => _drafts.Values.Count(d => d.Now.TopicId == topicId);
        _bank.TopicMoved += (from, into) =>
        {
            BankQuestionDto Moved(BankQuestionDto q) => q.TopicId == from ? q with { TopicId = into } : q;
            foreach (var (id, draft) in _drafts.ToList()) _drafts[id] = new Draft(Moved(draft.Original), Moved(draft.Now));
        };
    }

    /// <summary>A draft came, changed or went.</summary>
    public event Action<int>? DraftChanged;

    public int DraftCount => _drafts.Count;

    public bool HasDraft(int questionId) => _drafts.ContainsKey(questionId);

    /// <summary>Questions that are not in the bank yet.</summary>
    public IEnumerable<BankQuestionDto> NewQuestions => _drafts.Values.Select(d => d.Now).Where(q => q.Id < 0);

    /// <summary>The question as it is in the fields, also unsaved. What is not chosen (its topic may be gone) is as it was.</summary>
    public BankQuestionDto? Current => _question == null ? null : _question with
    {
        Text = Text, Answer = Answer, Type = Type?.Value ?? _question.Type, Difficulty = Level?.Value ?? _question.Difficulty,
        TopicId = Topic?.Id ?? _question.TopicId, AuthorId = Author?.Id ?? _question.AuthorId, AuthorName = Author?.Name ?? _question.AuthorName,
    };

    /// <summary>A question for the first level the topic has none for, by the author used last.</summary>
    public BankQuestionDto AddNew(int topicId)
    {
        var topic = _bank.Topics.FirstOrDefault(t => t.Id == topicId) ?? throw new BankRuleException("Этой темы больше нет в базе");
        var taken = topic.Questions.Concat(NewQuestions.Where(q => q.TopicId == topicId)).Select(q => (int)q.Difficulty).ToHashSet();
        var level = topic.Difficulty == TopicDifficulty.Final ? BoardRules.FinalLevel : Enumerable.Range(1, BoardRules.LevelsCount).FirstOrDefault(l => !taken.Contains(l), 1);
        var author = _bank.Authors.FirstOrDefault(a => a.Id == _lastAuthor)
            ?? _bank.Authors.MaxBy(a => _bank.Questions.Count(q => q.AuthorId == a.Id)) ?? throw new BankRuleException("Сначала создайте автора на экране «Авторы»");
        var question = new BankQuestionDto(--_newId, topicId, QuestionType.Text, (QuestionDifficulty)level, "", "", author.Id, author.Name, null);
        _drafts[question.Id] = new Draft(question, question);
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
            (IsDirty, Problems, GamesRemark) = (false, "", "");
            return;
        }
        var shown = question;
        if (_drafts.TryGetValue(question.Id, out var draft))
        {
            shown = draft.Now;
            if (!IsNew && Differs(draft.Original, question))
            {
                Remark = $"Пока вы правили, вопрос изменился в базе: «{question.Text}» — «{question.Answer}». Сохранение запишет ваш вариант";
                _drafts[question.Id] = draft with { Original = question };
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
        var kind = _bank.Topics.FirstOrDefault(t => t.Id == shown.TopicId)?.Difficulty ?? TopicDifficulty.Round;
        Levels = (kind == TopicDifficulty.Final ? [QuestionDifficulty.LevelFinal] : Enumerable.Range(1, BoardRules.LevelsCount).Select(l => (QuestionDifficulty)l))
            .Select(l => new Option<QuestionDifficulty>(l, BankCounts.PriceOf(l))).ToList();
        Topics = _bank.Topics.Where(t => t.Difficulty == kind).Select(t => new TopicOption(t.Id, t.Name)).ToList();
        Authors = _bank.Authors.Select(a => new AuthorOption(a.Id, a.Name)).ToList();
        (Text, Answer) = (shown.Text, shown.Answer);
        Type = Types.First(t => t.Value == shown.Type);
        Level = Levels.FirstOrDefault(l => l.Value == shown.Difficulty);
        Topic = Topics.FirstOrDefault(t => t.Id == shown.TopicId);
        Author = Authors.FirstOrDefault(a => a.Id == shown.AuthorId);
        _isFilling = false;
    }

    partial void OnTextChanged(string value) => OnEdited();
    partial void OnAnswerChanged(string value) => OnEdited();
    partial void OnTypeChanged(Option<QuestionType>? value) => OnEdited();
    partial void OnLevelChanged(Option<QuestionDifficulty>? value) => OnEdited();
    partial void OnAuthorChanged(AuthorOption? value) => OnEdited();
    partial void OnTopicChanged(TopicOption? value) => OnEdited();

    private void OnEdited()
    {
        if (_isFilling || _question is not { } question || Current is not { } now) return;
        Confirmation.Cancel(); // it asked about something else
        if (IsNew || Differs(question, now)) _drafts[question.Id] = new Draft(_drafts.GetValueOrDefault(question.Id)?.Original ?? question, now);
        else _drafts.Remove(question.Id);
        Update();
        DraftChanged?.Invoke(question.Id);
    }

    private void Update()
    {
        IsDirty = _question != null && _drafts.ContainsKey(_question.Id);
        var kind = _bank.Topics.FirstOrDefault(t => t.Id == Topic?.Id)?.Difficulty ?? TopicDifficulty.Round;
        Problems = Current is not { } now ? "" : string.Join("; ",
            [.. Topic == null ? ["выберите тему"] : Array.Empty<string>(), .. Level == null ? ["выберите цену"] : Array.Empty<string>(), .. Author == null ? ["выберите автора"] : Array.Empty<string>(),
             .. QuestionCheck.ProblemsOf(kind, now.Type, now.Difficulty, now.Text, now.Answer)]);
        SaveCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    private static bool Differs(BankQuestionDto a, BankQuestionDto b) => Content(a) != Content(b);

    private static string Content(BankQuestionDto q) =>
        (q.TopicId, q.Type, q.Difficulty, q.AuthorId, q.Text.ReplaceLineEndings("\n"), q.Answer.ReplaceLineEndings("\n")).ToString();

    private static string NamesOf(IEnumerable<BankGameDto> games) => string.Join(", ", games.Select(g => $"«{g.Name}»"));

    private bool CanSave() => IsDirty && Problems.Length == 0 && _question != null && !_saving.Contains(_question.Id);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        var (question, now) = (_question!, Current!);
        var isMoved = question.Id > 0 && (now.TopicId, now.Difficulty) != (question.TopicId, question.Difficulty);
        if (isMoved || question.Id < 0 || (now.AuthorId, now.TopicId) != (question.AuthorId, question.TopicId))
        {
            if (await OpenGamesNowAsync(question) is not { } games || _question?.Id != question.Id) return;
            var warnings = new List<string>();
            if (isMoved && games.Count > 0) warnings.Add($"Вопрос стоит на доске: {NamesOf(games)}. Там он останется на старом месте, а в банке переедет.");
            if (_bank.OpenGamesSpoiledBy(now.AuthorId, now.TopicId) is { Count: > 0 } spoiled)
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
        if (!_saving.Add(question.Id)) return;
        Update();
        _errors.Close();
        try
        {
            now = now with { Text = now.Text.Trim(), Answer = now.Answer.Trim() };
            var id = question.Id < 0
                ? (await _questions.CreateQuestionAsync(new CreateQuestionRequestDto
                {
                    TopicId = now.TopicId, AuthorId = now.AuthorId, Type = now.Type, Difficulty = now.Difficulty, Text = now.Text, Answer = now.Answer,
                    MultimediaId = MultimediaIds.Empty,
                }))?.Id
                : (await _questions.UpdateQuestionAsync(new UpdateQuestionRequestDto
                {
                    Id = now.Id, TopicId = now.TopicId, AuthorId = now.AuthorId, Type = now.Type, Difficulty = now.Difficulty, Text = now.Text, Answer = now.Answer,
                }))?.Id;
            _lastAuthor = now.AuthorId;
            // The files may have changed meanwhile: they are not part of what was saved.
            var stored = now with { Id = id ?? throw new BankRuleException("Этого вопроса больше нет в базе"), MultimediaId = _bank.Questions.FirstOrDefault(q => q.Id == id)?.MultimediaId };
            // What was written since the click is a draft on the new text.
            if (_drafts.Remove(question.Id, out var draft) && Differs(draft.Now with { Text = draft.Now.Text.Trim(), Answer = draft.Now.Answer.Trim() }, now))
                _drafts[stored.Id] = new Draft(stored, draft.Now with { Id = stored.Id });
            await _bank.PutAsync(question.Id, stored);
            DraftChanged?.Invoke(stored.Id);
        }
        catch (Exception e)
        {
            _errors.Show(e);
        }
        finally
        {
            _saving.Remove(question.Id);
            Update();
        }
    }

    private bool CanCancel() => IsDirty;

    /// <summary>Throws the draft away; a new question goes with it.</summary>
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        var question = _question!;
        _drafts.Remove(question.Id);
        if (!IsNew) Show(question);
        DraftChanged?.Invoke(question.Id);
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
                _drafts.Remove(question.Id);
                _bank.Remove(question.Id);
            }
            catch (Exception e)
            {
                _errors.Show(e);
            }
        });
    }
}
