using CommunityToolkit.Mvvm.ComponentModel;
using FontAwesome.Sharp;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <summary>Why the files of a question cannot be had from the store of the bot; empty: they can, or there are none.</summary>
public sealed record SubmissionFiles(string QuestionProblem, string AnswerProblem);

/// <summary>A question of the bot; its fields can be corrected before it goes to the bank.</summary>
public partial class SubmissionRow : ObservableObject
{
    [ObservableProperty] private bool _isExpanded; // for the tree, which asks every row
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _text;
    [ObservableProperty] private string _answer;

    /// <summary>For the author: what to correct, or why not.</summary>
    [ObservableProperty] private string _note = "";

    /// <summary>What the bot has; another one after a mark.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusName), nameof(Comment))]
    private BotQuestion _question;

    /// <summary>What an agent thinks of it; null: nothing, or it was another question then.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdviceView))]
    private Advice? _advice;

    private Option<QuestionType> _type;
    private Option<QuestionDifficulty> _level;
    private (string, string, string, QuestionType, QuestionDifficulty) _before;

    /// <summary>What an advice has to be about.</summary>
    public string Version { get; init; } = "";
    public SubmissionTopic Topic { get; }
    public SubmissionFiles Files { get; }
    public IReadOnlyList<string> Similar { get; }

    public SubmissionRow(SubmissionTopic topic, BotQuestion question, SubmissionFiles files, IReadOnlyList<string> similar)
    {
        (Topic, _question, Files, Similar) = (topic, question, files, similar);
        var now = SubmissionCheck.NowOf(question);
        (_text, _answer) = (now.Text, now.Answer);
        _type = SubmissionsViewModel.AllTypes.FirstOrDefault(t => t.Value == now.Type) ?? new Option<QuestionType>(now.Type, BankCounts.TypeName(now.Type));
        _level = SubmissionsViewModel.AllLevels.FirstOrDefault(l => l.Value == now.Level) ?? new Option<QuestionDifficulty>(now.Level, BankCounts.PriceOf(now.Level));
        _before = Now;
    }

    /// <summary>What is in the fields, if its author sent something else.</summary>
    public Correction? Correction => new Correction(Type.Value, Level.Value, Text.Trim(), Answer.Trim()) is var now && now == SubmissionCheck.AsSent(Question) ? null : now;

    /// <summary>The bot has the mark and, with a good one, the correction.</summary>
    public void Marked(QuestionMark mark, string? note, Correction? correction)
    {
        Note = "";
        Question = Question with { Mark = mark, Note = note, Correction = correction };
        // Only a good one keeps what was corrected.
        var sent = SubmissionCheck.AsSent(Question);
        _before = mark == QuestionMark.Good ? Now : (sent.Text, sent.Answer, "", sent.Type, sent.Level);
    }

    public AdviceView? AdviceView => Advice == null ? null : new AdviceView(Advice, SubmissionCheck.NowOf(Question));

    /// <summary>The fields as the agent would have them; the user marks the question.</summary>
    public void TakeAdvice()
    {
        if (Advice is not { } advice) return;
        // All of it: something of an earlier advice may be in the fields.
        var c = advice.Correction ?? SubmissionCheck.NowOf(Question);
        (Text, Answer) = (c.Text, c.Answer);
        Type = SubmissionsViewModel.AllTypes.FirstOrDefault(t => t.Value == c.Type) ?? new Option<QuestionType>(c.Type, BankCounts.TypeName(c.Type));
        Level = SubmissionsViewModel.AllLevels.FirstOrDefault(l => l.Value == c.Level) ?? Level;
        // The other notes are for the reviewer, not for the author.
        Note = advice.Verdict is AdviceVerdict.Fix or AdviceVerdict.Reject ? advice.Note : "";
    }

    private (string, string, string, QuestionType, QuestionDifficulty) Now => (Text, Answer, Note, Type.Value, Level.Value);

    /// <summary>The user corrected something or wrote to the author, and did not mark the question.</summary>
    public bool HasEdits => Now != _before;

    public Option<QuestionType> Type
    {
        get => _type;
        set
        {
            if (value != null && SetProperty(ref _type, value)) OnPropertyChanged(nameof(Problems)); // a combo box that goes away sets null
        }
    }

    public Option<QuestionDifficulty> Level
    {
        get => _level;
        set
        {
            if (value != null && SetProperty(ref _level, value)) OnPropertyChanged(nameof(Problems));
        }
    }

    partial void OnTextChanged(string value) => OnPropertyChanged(nameof(Problems));
    partial void OnAnswerChanged(string value) => OnPropertyChanged(nameof(Problems));

    public string Price => BankCounts.PriceOf((QuestionDifficulty)Question.Level);
    public IconChar TypeIcon => QuestionNode.IconOf(Question.Type);

    public string StatusName => Question.Mark switch
    {
        QuestionMark.Good => "хорошо",
        QuestionMark.Fix => "исправить",
        QuestionMark.Fixed => "исправлен",
        QuestionMark.Rejected => "не берём",
        _ => "",
    };

    /// <summary>What was written to the author about it.</summary>
    public string Comment => Question.Note == null ? "" : Question.Mark switch
    {
        QuestionMark.Fixed => "Просили исправить: ",
        QuestionMark.Rejected => "Причина: ",
        _ => "Автору: ",
    } + Question.Note;

    /// <summary>Why the bank cannot take it; empty: it can.</summary>
    public string Problems => string.Join("; ", SubmissionCheck.ProblemsOf(new Correction(Type.Value, Level.Value, Text, Answer), Question, Files));

    /// <summary>What the user corrected stays when the screen is read again, unless the bot has something else now.</summary>
    public void TakeFrom(SubmissionRow old)
    {
        var (was, now) = (old.Question, Question);
        if (!Topic.IsInReview || !old.HasEdits || (was.Type, was.Level, was.Text, was.Answer, was.Correction) != (now.Type, now.Level, now.Text, now.Answer, now.Correction)) return;
        (Text, Answer, Note, Type, Level) = (old.Text, old.Answer, old.Note, old.Type, old.Level);
    }
}

/// <summary>A topic of the bot and where its questions go in the bank.</summary>
public partial class SubmissionTopic : ObservableObject
{
    private Option<int?> _target;
    private Option<int?> _author;
    private readonly int? _defaultTarget, _defaultAuthor;

    [ObservableProperty] private bool _isExpanded = true;
    [ObservableProperty] private bool _isSelected;

    /// <summary>For the author: about the topic as a whole.</summary>
    [ObservableProperty] private string _note = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WhyNotAccepted))]
    private string _newName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WhyNotAccepted))]
    private string _newAuthorName;

    public BotTopic Topic { get; }
    public IReadOnlyList<SubmissionRow> Rows { get; set; } = [];

    /// <summary>A new topic and those of the bank in its language.</summary>
    public IReadOnlyList<Option<int?>> Targets { get; }
    public IReadOnlyList<Option<int?>> Authors { get; }

    public SubmissionTopic(BotTopic topic, IReadOnlyList<BankTopicDto> bank, IReadOnlyList<AuthorDto> authors)
    {
        Topic = topic;
        (_newName, _newAuthorName) = (Topic.Name.Trim(), Topic.AuthorName.Trim());
        Targets = [new(null, "Новая тема"), .. bank.Where(t => t.Difficulty == TopicDifficulty.Round && t.Lang == Topic.Lang).Select(t => new Option<int?>(t.Id, t.Name))];
        Authors = [new(null, "Новый автор"), .. authors.Select(a => new Option<int?>(a.Id, a.Name))];
        _target = Default(Targets, NewName);
        _author = Default(Authors, NewAuthorName);
        (_defaultTarget, _defaultAuthor) = (_target.Value, _author.Value);
    }

    private static Option<int?> Default(IReadOnlyList<Option<int?>> options, string name) =>
        options.Skip(1).FirstOrDefault(o => string.Equals(o.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)) ?? options[0];

    public Option<int?> Target
    {
        get => _target;
        set
        {
            if (value == null || !SetProperty(ref _target, value)) return;
            OnPropertyChanged(nameof(IsNewTopic));
            OnPropertyChanged(nameof(WhyNotAccepted));
        }
    }

    public Option<int?> Author
    {
        get => _author;
        set
        {
            if (value == null || !SetProperty(ref _author, value)) return;
            OnPropertyChanged(nameof(IsNewAuthor));
            OnPropertyChanged(nameof(WhyNotAccepted));
        }
    }

    public bool IsNewTopic => Target.Value == null;
    public bool IsNewAuthor => Author.Value == null;
    public string Name => Topic.Name;
    public string Counter => $"{Topic.AuthorName} · {StateName}" + (Rows.Count(r => r.Advice != null) is > 0 and var advised ? $" · совет: {advised} из {Rows.Count(r => SubmissionCheck.IsOpen(r.Question))}" : "");

    public string StateName => Topic.State switch
    {
        TopicState.Submitted => "к ревизии",
        TopicState.InReview => "ревизия",
        TopicState.Returned => "к доработке",
        _ => "принято",
    };

    /// <summary>As the bot should have it, with the marks made on the screen.</summary>
    public BotTopic WithMarks => Topic with { Questions = Rows.Select(r => r.Question).ToList() };

    /// <summary>It is ours: marks and corrections can be made.</summary>
    public bool IsInReview => Topic.State == TopicState.InReview;
    public bool IsWaiting => SubmissionCheck.IsWaiting(Topic.State);
    public bool CanTake => Topic.State is TopicState.Submitted or TopicState.Returned;

    /// <summary>What goes to the bank with it.</summary>
    public IEnumerable<SubmissionRow> Wanted => Rows.Where(r => r.Question.Mark != QuestionMark.Rejected);

    public string Subtitle
    {
        get
        {
            var missing = SubmissionsViewModel.AllLevels.Where(l => Wanted.All(r => r.Level.Value != l.Value)).Select(l => l.Name).ToList();
            return $"{Topic.AuthorName} · {Topic.Lang}{(Topic.Rounds == TopicRounds.Any ? "" : $" · раунд {(int)Topic.Rounds}")} · {StateName}{(missing.Count == 0 ? "" : $" · нет цен: {string.Join(", ", missing)}")}";
        }
    }

    /// <summary>What its author was told the last time.</summary>
    public string Comment => Topic.StateNote == null ? "" : $"Автору о теме: {Topic.StateNote}";

    /// <summary>Why it cannot go to the bank now; empty: it can.</summary>
    public string WhyNotAccepted => !IsInReview ? "" : string.Join("; ", new[]
    {
        Language.SupportedLangs.Contains(Topic.Lang) ? "" : $"языка «{Topic.Lang}» в банке нет",
        IsNewTopic ? NameProblem(NewName, "имя темы") : "",
        IsNewAuthor ? NameProblem(NewAuthorName, "имя автора") : "",
        Rows.Count(r => r.Question.Mark == QuestionMark.Fix) is > 0 and var fix ? $"нужно исправить: {fix}" : "",
        Wanted.Where(r => r.Question.Mark != QuestionMark.Fix && r.Problems.Length > 0).Select(r => r.Price).Distinct().ToList() is { Count: > 0 } prices ? $"с замечаниями: {string.Join(", ", prices)}" : "",
        Wanted.Any() ? "" : "ни одного вопроса не берём",
    }.Where(p => p.Length > 0));

    /// <summary>A mark or a field of a question has changed.</summary>
    public void OnRowChanged()
    {
        OnPropertyChanged(nameof(WhyNotAccepted));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(Counter));
    }

    private static string NameProblem(string? name, string what) => name?.Trim().Length switch
    {
        null or 0 => $"нужно {what}",
        > DbConstants.StringLength => $"{what} длиннее {DbConstants.StringLength} символов",
        _ => "",
    };

    /// <summary>What the user chose stays; what was only suggested is suggested anew.</summary>
    public void TakeFrom(SubmissionTopic old)
    {
        IsExpanded = old.IsExpanded;
        if (IsInReview && old.Topic.State == TopicState.Returned) Note = old.Topic.StateNote ?? ""; // taken back: it is to be sent again
        else if (IsWaiting) Note = old.Note; // otherwise it was sent
        if (old.Target.Value != old._defaultTarget) Target = Targets.FirstOrDefault(t => t.Value == old.Target.Value)!;
        if (old.Author.Value != old._defaultAuthor) Author = Authors.FirstOrDefault(a => a.Value == old.Author.Value)!;
        if (old.Topic.Name == Topic.Name) NewName = old.NewName;
        if (old.Topic.AuthorName == Topic.AuthorName) NewAuthorName = old.NewAuthorName;
    }
}
