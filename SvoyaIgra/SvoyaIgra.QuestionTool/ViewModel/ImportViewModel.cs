using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Constants;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <summary>A topic of the file; the user can send it to another one.</summary>
public sealed class ImportRow(ImportPlanTopic plan, Action<ImportRow, ImportTarget> choose)
{
    public ImportPlanTopic Plan { get; } = plan;

    public string Kind { get; } = BankCounts.KindName(plan.Kind);

    public ImportTarget Target
    {
        get => Plan.Target;
        set
        {
            // A combo box that goes away sets null.
            if (value != null && value != Plan.Target) choose(this, value);
        }
    }
}

/// <summary>Import of a CSV set: the plan is on the screen before anything is written, and then exactly it is written.</summary>
public partial class ImportViewModel(BankState bank, IAuthorService authors, SetImporter importer, INavigator navigator, IToolDialogs dialogs,
    ErrorStripViewModel errors) : ScreenViewModel(errors)
{
    private readonly Dictionary<string, int?> _targets = new(StringComparer.OrdinalIgnoreCase); // topics the user sent elsewhere
    private CsvSet? _set;
    private SetFiles? _files;
    private ImportPlan? _plan;
    private string? _importedBy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReloadCommand))]
    private string _filePath = "";

    [ObservableProperty]
    private IReadOnlyList<string> _authorNames = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WhyNot))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private string _author = "";

    [ObservableProperty]
    private string _lang = Language.LangCode_Ru;

    [ObservableProperty]
    private IReadOnlyList<ImportRow> _topics = [];

    [ObservableProperty]
    private IReadOnlyList<ImportProblem> _problems = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    private string _result = "";

    /// <summary>Questions changed in the bank and in the file: take the text of the file.</summary>
    [ObservableProperty]
    private bool _takeConflicts;

    public int Conflicts => _plan?.Conflicts ?? 0;

    public bool HasConflicts => Conflicts > 0;

    public IReadOnlyList<string> Languages => Language.SupportedLangs;

    public bool HasResult => Result.Length > 0;

    public string ImportLabel => _plan switch
    {
        { NewQuestions: 0, Updated: > 0 } => $"Обновить {BankCounts.Questions(_plan.Updated)}",
        { NewQuestions: > 0 } => $"Импортировать {BankCounts.Questions(_plan.NewQuestions)}",
        { MediaAdded: > 0 } => $"Добавить медиа: {_plan.MediaAdded}",
        _ => "Импортировать",
    };

    /// <summary>Why the import is off; empty when it is on or there is no file yet.</summary>
    public string WhyNot => _plan == null ? ""
        : Problems.Count(p => p.IsError) is > 0 and var count ? $"Ошибок в файле: {count}. Исправьте его и нажмите «Перечитать»"
        : !_plan.CanImport && HasConflicts ? "Новое в файле есть только у вопросов, изменённых и в базе"
        : !_plan.CanImport ? "Всё из этого файла уже есть в базе"
        : !_plan.NeedsAuthor ? ""
        : string.IsNullOrWhiteSpace(Author) ? "Укажите автора"
        : !IsName(Author) ? $"Имя автора длиннее {DbConstants.StringLength} символов" : "";

    public override Task OpenAsync() => RunAsync(LoadBankAsync);

    private async Task LoadBankAsync()
    {
        AuthorNames = (await authors.GetAllAuthorsAsync()).Select(a => a.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        await bank.LoadAsync();
        MakePlan();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task PickAsync()
    {
        if (dialogs.PickFile("Набор вопросов", "CSV|*.csv") is { } path) await LoadAsync(path);
    }

    private bool IsIdle() => !IsBusy;

    private bool CanReload() => !IsBusy && FilePath.Length > 0;

    [RelayCommand(CanExecute = nameof(CanReload))]
    private Task ReloadAsync() => LoadAsync(FilePath);

    public async Task LoadAsync(string path)
    {
        if (IsBusy) Errors.Show("Экран занят: выберите файл ещё раз, когда он закончит");
        else await RunAsync(() => ReadAsync(path));
    }

    private async Task ReadAsync(string path)
    {
        await bank.LoadAsync(); // a plan against a bank that was not read would call everything new
        var set = await Task.Run(() => CsvSetReader.ReadFile(path));
        var files = await Task.Run(() => importer.ListFilesAsync(set, SetImporter.MediaFolderOf(path)));
        if (path != FilePath) _targets.Clear();
        TakeConflicts = false;
        (_set, _files, FilePath, Result) = (set, files, path, "");
        MakePlan();
    }

    partial void OnLangChanged(string value) => MakePlan();
    partial void OnTakeConflictsChanged(bool value) => MakePlan();

    private void Choose(ImportRow row, ImportTarget target)
    {
        _targets[ImportPlan.TargetKey(row.Plan.Name, row.Plan.Kind)] = target.TopicId;
        MakePlan();
    }

    private void MakePlan()
    {
        if (_set == null) return;
        _plan = ImportPlan.Build(_set, bank.Topics, Lang, _files!, _targets, TakeConflicts);
        Problems = _plan.Problems;
        Topics = _plan.Topics.Select(t => new ImportRow(t, Choose)).ToList();
        OnPropertyChanged(nameof(ImportLabel));
        OnPropertyChanged(nameof(Conflicts));
        OnPropertyChanged(nameof(HasConflicts));
        OnPropertyChanged(nameof(WhyNot));
        ImportCommand.NotifyCanExecuteChanged();
    }

    private bool CanImport() => !IsBusy && _plan?.CanImport == true && (!_plan.NeedsAuthor || IsName(Author));

    [RelayCommand(CanExecute = nameof(CanImport))]
    private Task ImportAsync() => RunAsync(async () =>
    {
        var (plan, author, media) = (_plan!, Author.Trim(), SetImporter.MediaFolderOf(FilePath));
        var result = await Task.Run(() => importer.RunAsync(plan, author, media));
        _importedBy = author;
        // Files put where an Id had none are nothing the bank knows of: it counts such a question as skipped.
        var skipped = plan.Topics.Sum(t => t.Existing) + result.Skipped + result.MediaAdded - plan.MediaAdded;
        Result = $"Добавлено {result.Added}, {(result.Updated > 0 ? $"обновлено {result.Updated}, " : "")}пропущено {skipped}, медиа добавлено {plan.MediaAdded}";
        var path = FilePath;
        _files = await Task.Run(() => importer.ListFilesAsync(_set!, SetImporter.MediaFolderOf(path))); // the store has them now
        await LoadBankAsync();
    });

    [RelayCommand]
    private Task ShowInQuestionsAsync() => navigator.OpenAsync(Screen.Questions,
        bank.Questions.FirstOrDefault(q => _importedBy != null && SameName(q.AuthorName, _importedBy)) is { } own
            ? new QuestionFilter(AuthorId: own.AuthorId, AuthorName: own.AuthorName) : new QuestionFilter());

    protected override void OnBusyChanged()
    {
        PickCommand.NotifyCanExecuteChanged();
        ReloadCommand.NotifyCanExecuteChanged();
        ImportCommand.NotifyCanExecuteChanged();
    }
}
