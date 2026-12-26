using CommunityToolkit.Mvvm.ComponentModel;
using FontAwesome.Sharp;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <summary>What is known of the files of a question in the store of the bot.</summary>
/// <param name="QuestionProblem">Why the file of the question cannot be had; empty: it can, or there is none.</param>
/// <param name="AreNew">The bank does not have them as they are now.</param>
/// <param name="Date">Of the newest one; null: none, or not known.</param>
public sealed record SubmissionFiles(string QuestionProblem, string AnswerProblem, bool AreNew, DateTime? Date);

/// <summary>A question of the bot; its fields can be corrected before it goes to the bank.</summary>
public partial class SubmissionRow : ObservableObject
{
    [ObservableProperty] private bool _isExpanded; // for the tree, which asks every row
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _text;
    [ObservableProperty] private string _answer;
    [ObservableProperty] private string _note;
    private Option<QuestionType> _type;
    private Option<QuestionDifficulty> _level;

    public SubmissionTopic Topic { get; }
    public SubmittedQuestion Source { get; }
    public SubmissionStatus Status { get; }
    public SubmissionFiles Files { get; }

    /// <summary>The question it is in the bank already; approving it again changes that one.</summary>
    public BankQuestionDto? InBank { get; }

    public IReadOnlyList<string> Similar { get; }

    public SubmissionRow(SubmissionTopic topic, SubmittedQuestion source, SubmissionStatus status, BankQuestionDto? inBank, string bankTopic, SubmissionFiles files, IReadOnlyList<string> similar)
    {
        (Topic, Source, Status, InBank, Files, Similar) = (topic, source, status, inBank, files, similar);
        var q = source.Question;
        // Where the author changed nothing but a file, the texts the user corrected are those of the bank.
        (_text, _answer, var type) = inBank != null && source.Status == SubmissionStatus.Approved ? (inBank.Text, inBank.Answer, inBank.Type)
            : (string.IsNullOrWhiteSpace(q.Text) ? inBank?.Text ?? "" : q.Text, q.Answer, q.Type);
        _note = source.Note ?? "";
        _type = SubmissionsViewModel.AllTypes.FirstOrDefault(t => t.Value == type) ?? new Option<QuestionType>(type, BankCounts.TypeName(type));
        var level = inBank?.Difficulty ?? (QuestionDifficulty)q.Level;
        _level = SubmissionsViewModel.AllLevels.FirstOrDefault(l => l.Value == level) ?? new Option<QuestionDifficulty>(level, BankCounts.PriceOf(level));
        BankVersion = inBank == null ? "" : $"Сейчас в базе, «{bankTopic}», {BankCounts.PriceOf(inBank.Difficulty)}:\n{inBank.Text}\nОтвет: {inBank.Answer}";
        _before = Now;
    }

    private readonly (string, string, string, QuestionType, QuestionDifficulty) _before;

    private (string, string, string, QuestionType, QuestionDifficulty) Now => (Text, Answer, Note, Type.Value, Level.Value);

    /// <summary>The user corrected something or wrote a reason.</summary>
    public bool HasEdits => Now != _before;

    /// <summary>Approving it puts another text or type over the one of the bank.</summary>
    public bool ReplacesText => InBank != null && (Text.Trim(), Answer.Trim(), Type.Value) != (InBank.Text.Trim(), InBank.Answer.Trim(), InBank.Type);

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

    public string BankVersion { get; }
    public bool IsUpdate => InBank != null;
    public bool IsWaiting => Status is SubmissionStatus.New or SubmissionStatus.Changed;
    public string Price => BankCounts.PriceOf((QuestionDifficulty)Source.Question.Level);
    public IconChar TypeIcon => QuestionNode.IconOf(Source.Question.Type);

    public string StatusName => Status switch
    {
        SubmissionStatus.New => "новый",
        SubmissionStatus.Changed => "изменён",
        SubmissionStatus.Rejected => "отклонён",
        _ => InBank == null ? "одобрен, потом удалён из базы" : "одобрен",
    };

    /// <summary>Why it cannot be approved; empty: it can.</summary>
    public string Problems
    {
        get
        {
            var problems = QuestionCheck.ProblemsOf(TopicDifficulty.Round, Type.Value, Level.Value, Text, Answer).ToList();
            if (QuestionFiles.MaxFiles(Type.Value, MultimediaForEnum.Question) > 0)
            {
                if (Files.QuestionProblem.Length > 0) problems.Add(Files.QuestionProblem);
                else if (Source.Question.File == null && QuestionFiles.NeedsQuestionFile(Type.Value)) problems.Add("в боте нет файла вопроса");
                if (Source.Question.File is { } file && !QuestionFiles.Accepts(Type.Value, MultimediaForEnum.Question, QuestionMedia.KindOf(file.Name)))
                    problems.Add($"файл {file.Name} не подходит к этому типу вопроса");
            }
            if (Source.Question.AnswerFile is { } answer && !QuestionFiles.Accepts(Type.Value, MultimediaForEnum.Answer, QuestionMedia.KindOf(answer.Name)))
                problems.Add($"игра не покажет файл ответа {answer.Name}");
            return string.Join("; ", problems);
        }
    }

    /// <summary>What the user corrected stays when the screen is read again, unless the bot has something else now.</summary>
    public void TakeFrom(SubmissionRow old)
    {
        if (!old.HasEdits || old.Source.Question.Hash != Source.Question.Hash || old.Status != Status) return;
        (Text, Answer, Note, Type) = (old.Text, old.Answer, old.Note, old.Type);
        if (!IsUpdate) Level = old.Level;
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

    /// <summary>The questions the filter lets through.</summary>
    [ObservableProperty] private IReadOnlyList<SubmissionRow> _shown = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem))]
    private string _newName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem))]
    private string _newAuthorName;

    public BotTopic Topic { get; }
    public IReadOnlyList<SubmissionRow> Rows { get; set; } = [];

    /// <summary>A new topic and those of the bank in its language.</summary>
    public IReadOnlyList<Option<int?>> Targets { get; }
    public IReadOnlyList<Option<int?>> Authors { get; }

    public SubmissionTopic(SubmittedTopic source, IReadOnlyList<BankTopicDto> bank, IReadOnlyList<AuthorDto> authors)
    {
        Topic = source.Topic;
        (_newName, _newAuthorName) = (Topic.Name.Trim(), Topic.AuthorName.Trim());
        Targets = [new(null, "Новая тема"), .. bank.Where(t => t.Difficulty == TopicDifficulty.Round && t.Lang == Topic.Lang).Select(t => new Option<int?>(t.Id, t.Name))];
        Authors = [new(null, "Новый автор"), .. authors.Select(a => new Option<int?>(a.Id, a.Name))];
        // Another person of the same name has another Telegram Id.
        var namesakes = authors.Where(a => a.ExternalId is { } id && id != Topic.AuthorTelegramId).Select(a => a.Id).ToHashSet();
        _target = Default(Targets, source.BankTopicId, NewName);
        _author = Default([Authors[0], .. Authors.Where(a => a.Value != null && !namesakes.Contains(a.Value.Value))], source.BankAuthorId, NewAuthorName);
        (_defaultTarget, _defaultAuthor) = (_target.Value, _author.Value);
    }

    private static Option<int?> Default(IReadOnlyList<Option<int?>> options, int? known, string name) =>
        options.FirstOrDefault(o => known != null && o.Value == known)
        ?? options.Skip(1).FirstOrDefault(o => string.Equals(o.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)) ?? options[0];

    public Option<int?> Target
    {
        get => _target;
        set
        {
            if (value == null || !SetProperty(ref _target, value)) return;
            OnPropertyChanged(nameof(IsNewTopic));
            OnPropertyChanged(nameof(Problem));
        }
    }

    public Option<int?> Author
    {
        get => _author;
        set
        {
            if (value == null || !SetProperty(ref _author, value)) return;
            OnPropertyChanged(nameof(IsNewAuthor));
            OnPropertyChanged(nameof(Problem));
        }
    }

    public bool IsNewTopic => Target.Value == null;
    public bool IsNewAuthor => Author.Value == null;
    public string Name => Topic.Name;
    public string Counter => $"{Topic.AuthorName} · {Shown.Count}";
    public string Subtitle => $"{Topic.AuthorName} · {Topic.Lang}{(Topic.Rounds == TopicRounds.Any ? "" : $" · раунд {(int)Topic.Rounds}")} · цены: {string.Join(", ", Topic.Questions.Select(q => BankCounts.PriceOf((QuestionDifficulty)q.Level)).Distinct())}";

    partial void OnShownChanged(IReadOnlyList<SubmissionRow> value) => OnPropertyChanged(nameof(Counter));

    /// <summary>Why nothing of it can go to the bank as something new; empty: it can.</summary>
    public string Problem => string.Join("; ", new[]
    {
        Language.SupportedLangs.Contains(Topic.Lang) ? "" : $"языка «{Topic.Lang}» в банке нет",
        IsNewTopic ? NameProblem(NewName, "имя темы") : "",
        IsNewAuthor ? NameProblem(NewAuthorName, "имя автора") : "",
    }.Where(p => p.Length > 0));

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
        if (old.Target.Value != old._defaultTarget) Target = Targets.FirstOrDefault(t => t.Value == old.Target.Value)!;
        if (old.Author.Value != old._defaultAuthor) Author = Authors.FirstOrDefault(a => a.Value == old.Author.Value)!;
        if (old.Topic.Name == Topic.Name) NewName = old.NewName;
        if (old.Topic.AuthorName == Topic.AuthorName) NewAuthorName = old.NewAuthorName;
    }
}
