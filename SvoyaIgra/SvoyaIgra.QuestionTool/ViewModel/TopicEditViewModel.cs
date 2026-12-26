using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

public sealed record RoundsOption(TopicRounds Rounds, string Name);

/// <summary>What the screen that shows the topic does for it.</summary>
/// <param name="Run">One thing at a time, errors to the strip.</param>
/// <param name="Reload">Reads the bank again; if the first topic is still the one that is shown, the second one is shown now, null: none.</param>
/// <param name="ChangeNew">For a topic that is not in the bank yet; null: the screen shows none.</param>
public sealed record TopicHost(Func<Func<Task>, Task> Run, Func<int, int?, Task> Reload, Action<int, string, string, TopicRounds>? ChangeNew = null);

/// <summary>
/// The name, the language and the rounds of a topic; deleting it, and moving its questions to another one. What is written and
/// not saved waits while the user looks at something else, as in a question.
/// </summary>
public partial class TopicEditViewModel(BankState bank, ITopicService topics, ErrorStripViewModel errors, TopicHost host) : ObservableObject
{
    private readonly Dictionary<int, (string Name, string Lang, TopicRounds Rounds)> _unsaved = [];
    private bool _isFilling;

    /// <summary>Something is written in the topic, or not any more.</summary>
    public event Action<int>? UnsavedChanged;

    public int UnsavedCount => _unsaved.Count;

    public bool IsUnsaved(int topicId) => _unsaved.ContainsKey(topicId);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTopic), nameof(HasRounds), nameof(IsNew), nameof(IsStored), nameof(Title), nameof(Facts), nameof(SaveLabel))]
    private BankTopicDto? _topic;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _name = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _lang = Language.LangCode_Ru;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private TopicRounds _rounds;

    /// <summary>Topics the questions can go to.</summary>
    [ObservableProperty]
    private IReadOnlyList<TopicOption> _mergeTargets = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MergeCommand))]
    private TopicOption? _mergeTarget;

    public ConfirmationViewModel Confirmation { get; } = new();

    public bool HasTopic => Topic != null;
    /// <summary>A final topic has no rounds.</summary>
    public bool HasRounds => Topic?.Difficulty == TopicDifficulty.Round;
    /// <summary>Not in the bank yet: it comes there with its first question.</summary>
    public bool IsNew => Topic?.Id < 0;
    public bool IsStored => Topic?.Id > 0;
    public string Title => Topic == null ? "" : QuestionEditViewModel.NameOf(Topic);
    public string SaveLabel => IsNew ? "Применить" : "Сохранить";

    /// <summary>What it has, and what is missing for a row of the board.</summary>
    public string Facts
    {
        get
        {
            if (Topic is not { } topic) return "";
            if (IsNew) return "Темы ещё нет в базе: она появится вместе с первым сохранённым вопросом";
            var start = $"{BankCounts.KindName(topic.Difficulty)} · {topic.Lang} · {BankCounts.Questions(topic.Questions.Count)}";
            if (topic.Difficulty == TopicDifficulty.Final) return start;
            var missing = Enumerable.Range(1, BoardRules.LevelsCount).Where(l => topic.Questions.All(q => (int)q.Difficulty != l)).Select(l => BankCounts.PriceOf((QuestionDifficulty)l)).ToList();
            return missing.Count == 0 ? $"{start}, есть на каждую цену" : $"{start}, нет за {string.Join(", ", missing)}";
        }
    }

    /// <summary>In the order of the rounds.</summary>
    public static IReadOnlyList<RoundsOption> AllRounds { get; } = Enum.GetValues<TopicRounds>()
        .Select(r => new RoundsOption(r, r == TopicRounds.Any ? "любой раунд" : $"раунд {TopicRoundRules.Text(r)}"))
        .OrderBy(r => r.Rounds != TopicRounds.Any).ThenBy(r => r.Name, StringComparer.Ordinal).ToList();

    public IReadOnlyList<RoundsOption> RoundsOptions => AllRounds;
    public IReadOnlyList<string> Languages => Language.SupportedLangs;

    partial void OnNameChanged(string value) => OnEdited();
    partial void OnLangChanged(string value) => OnEdited();
    partial void OnRoundsChanged(TopicRounds value) => OnEdited();

    private void OnEdited()
    {
        if (_isFilling || Topic is not { } topic) return;
        Confirmation.Cancel(); // it asked about something else
        if ((Name, Lang, Rounds) != (topic.Name, topic.Lang, topic.Rounds)) _unsaved[topic.Id] = (Name, Lang, Rounds);
        else _unsaved.Remove(topic.Id);
        CancelCommand.NotifyCanExecuteChanged();
        UnsavedChanged?.Invoke(topic.Id);
    }

    /// <summary>The bank was read again: a new topic may be there under another Id by now, and what was written goes along; one that is gone takes it with it.</summary>
    public void Follow(Func<int, BankTopicDto?> find)
    {
        foreach (var id in _unsaved.Keys.ToList())
        {
            var now = find(id);
            if (now?.Id == id) continue;
            _unsaved.Remove(id, out var written);
            if (now != null) _unsaved.TryAdd(now.Id, written);
        }
        if (Topic is { } shown) Show(find(shown.Id));
    }

    /// <summary>The same topic again changes only what the bank says otherwise now: the user may be in the middle of something.</summary>
    public void Show(BankTopicDto? topic)
    {
        var isSame = Topic != null && topic != null && Topic.Id == topic.Id;
        if (!isSame || (Topic!.Name, Topic.Lang, Topic.Questions.Count) != (topic!.Name, topic.Lang, topic.Questions.Count)) Confirmation.Cancel();
        _isFilling = true;
        Topic = topic;
        (Name, Lang, Rounds) = topic == null ? ("", Language.LangCode_Ru, TopicRounds.Any) : _unsaved.GetValueOrDefault(topic.Id, (topic.Name, topic.Lang, topic.Rounds));
        IReadOnlyList<TopicOption> targets = topic is not { Id: > 0 } ? [] : bank.Topics.Where(t => t.Id != topic.Id && t.Lang == topic.Lang && t.Difficulty == topic.Difficulty)
            .Select(t => new TopicOption(t.Id, t.Name)).ToList();
        var target = isSame ? MergeTarget : null;
        if (!targets.SequenceEqual(MergeTargets)) MergeTargets = targets; // the list on the screen takes the choice away
        MergeTarget = targets.FirstOrDefault(t => t.Id == target?.Id);
        _isFilling = false;
        SaveCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    private bool CanCancel() => Topic is { } t && IsUnsaved(t.Id);

    /// <summary>Back to what the bank has.</summary>
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => Forget(Topic!.Id);

    private void Forget(int topicId)
    {
        _unsaved.Remove(topicId);
        if (Topic?.Id == topicId) Show(Topic);
        UnsavedChanged?.Invoke(topicId);
    }

    /// <summary>What was written since the click stays.</summary>
    private void ForgetSaved(int topicId, string name, string lang, TopicRounds rounds)
    {
        if (_unsaved.TryGetValue(topicId, out var now) && (now.Name.Trim(), now.Lang, now.Rounds) == (name, lang, rounds)) Forget(topicId);
    }

    private bool CanSave() => Topic is { } t && ScreenViewModel.IsName(Name) && (Name.Trim(), Lang, Rounds) != (t.Name, t.Lang, t.Rounds);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task SaveAsync()
    {
        var (id, name, lang, rounds) = (Topic!.Id, Name.Trim(), Lang, Rounds);
        return host.Run(async () =>
        {
            if (id < 0)
            {
                host.ChangeNew?.Invoke(id, name, lang, rounds);
                ForgetSaved(id, name, lang, rounds);
                return;
            }
            await topics.UpdateTopicAsync(id, name, lang, rounds);
            await host.Reload(id, id);
            ForgetSaved(id, name, lang, rounds);
        });
    }

    private bool CanDelete() => Topic is { Id: > 0, Questions.Count: 0 };

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        var topic = Topic!;
        if (HasDrafts()) return;
        Confirmation.Ask($"Удалить тему «{topic.Name}»? В ней нет вопросов.", "Удалить", async () =>
        {
            if (HasDrafts()) return; // an agent may have written one meanwhile
            await host.Run(async () =>
            {
                await topics.DeleteTopicAsync(topic.Id);
                await host.Reload(topic.Id, null);
            });
        });

        bool HasDrafts()
        {
            if (bank.UnsavedIn(topic.Id) == 0) return false;
            errors.Show($"В теме «{topic.Name}» есть вопрос, который не сохранён: сохраните или отмените его на экране «Вопросы»");
            return true;
        }
    }

    private bool CanMerge() => IsStored && MergeTarget != null;

    [RelayCommand(CanExecute = nameof(CanMerge))]
    private void Merge()
    {
        var (from, into) = (Topic!, MergeTarget!);
        IEnumerable<int> AuthorsOf(int topicId) => bank.Topics.Where(t => t.Id == topicId).SelectMany(t => t.Questions).Select(q => q.AuthorId).Distinct();
        var spoiled = AuthorsOf(from.Id).SelectMany(a => bank.OpenGamesSpoiledBy(a, into.Id)).Concat(AuthorsOf(into.Id).SelectMany(a => bank.OpenGamesSpoiledBy(a, from.Id)))
            .Select(g => $"«{g.Name}»").Distinct().ToList();
        Confirmation.Ask($"Перенести вопросов: {from.Questions.Count} из «{from.Name}» в «{into.Name}» и удалить тему «{from.Name}»? Разделить их обратно можно только по одному вопросу."
            + (spoiled.Count == 0 ? "" : $" На доске {string.Join(", ", spoiled)} в теме окажется вопрос того, кто там играет: тему придётся заменить."),
            "Влить", () => host.Run(async () =>
            {
                await topics.MergeTopicsAsync(from.Id, into.Id);
                bank.MovedTopic(from.Id, into.Id);
                await host.Reload(from.Id, into.Id);
                bank.MovedTopic(from.Id, into.Id); // what an agent wrote for the old topic while the bank was read
            }));
    }
}
