# QuestionTool, step 1: Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `QuestionTool` becomes the one program for the question bank: summary, tree of questions with their media, topics, authors and CSV import; `MultimediaViewer` is gone.

**Architecture:** What decides something has no WPF and no window: rules in `Shared/Rules`, media changes in `MultimediaProvider/QuestionMedia`, reading and planning an import in `ImportCSV`, writing in `Dal/IQuestionBankService`. The screens are thin CommunityToolkit view models over them. A change of media never edits a folder: it builds a new one and switches the question to its Id.

**Tech Stack:** .NET 10, EF Core (SQL Server + Npgsql), CsvHelper, WPF with CommunityToolkit.Mvvm, xUnit v3 + Testcontainers.

**Spec:** `docs/plans/2026-12-26-question-tool.md`

## Global Constraints

- No change of the model and no migration. `TestClient`, `ImportService`, the Game and `Btn.*` are not changed.
- A Dal task is done only when its tests pass on `_SqlServer` and `_PostgreSql`. Services return materialized DTOs, a short-lived context per call, names compared with `ToLower()` on both sides.
- Package versions only in `SvoyaIgra/Directory.Packages.props`; no new packages are needed.
- UI text and messages the user sees are in Russian; code, comments and commits in English.
- No `MessageBox` in `QuestionTool`: every error goes to the red strip.
- Names of topics and authors: at most `DbConstants.StringLength` (50). Languages: `Language.SupportedLangs`.
- Media Ids are compared ignoring case; new ones are lower-case GUIDs. "No media" in the database is `MultimediaIds.Empty`; the DTOs give `null`.
- Files in the store: `question.<ext>`, `answer.<ext>`, `question-1.<ext>` … `question-4.<ext>`; `<ext>` in lower case.
- Unselected menu items `#2F4B4D`; the ground behind media `#223638`; the other colours from `Theme/UiColors.xaml`.
- Tests on SQL Server use a LocalDB instance of this worktree (`sqllocaldb create SvoyaIgraTool`, `SVOYAIGRA_TESTS_SQLSERVER=(localDb)\SvoyaIgraTool`), so they do not meet a running game. Never Azure, never the real `SvoyaIgra` database.

## Review Focus

1. **Quickly moving through questions** while media are still loading: a late result must not appear on another question's card. Pinned in Task 7.
2. **The S3 server cannot be reached** when a file is replaced: the change is refused with a message, the question keeps its files; an old cache must not pass for the list of files. Pinned in Task 2.
3. **The CSV is open in Excel**: it is read anyway. Pinned in Task 4.
4. **Import clicked twice**, or the file changed after the preview: one import runs, exactly what was previewed is written. Pinned in Task 8.
5. **Several files, a folder or a link dropped** on a place for one file: refused with a message, nothing half done. Pinned in Task 7.

---

### Task 1: Rules: which files a question shows, which questions are the same

**Files:**
- Create: `SvoyaIgra.Shared/Rules/QuestionFiles.cs`, `SvoyaIgra.Shared/Rules/QuestionKey.cs`
- Test: `SvoyaIgra.Tests/QuestionFilesTests.cs`

**Interfaces (produces):**

```csharp
public static class QuestionFiles
{
    public const int MaxPictures = 4;
    /// <summary>The kind of the question's file; null: a question of this type shows none (Text).</summary>
    public static MediaType? QuestionKind(QuestionType type);
    /// <summary>Picture, PictureSeries, Musical, Video. Not Choice: its picture is optional.</summary>
    public static bool NeedsQuestionFile(QuestionType type);
    /// <summary>0 for Text, 4 for PictureSeries, else 1; 1 for every answer.</summary>
    public static int MaxFiles(QuestionType type, MultimediaForEnum place);
    public static bool Accepts(QuestionType type, MultimediaForEnum place, MediaType kind);
    /// <summary>The names the game shows, in its order (ordinal by name, the right kind only, at most MaxFiles).</summary>
    public static IReadOnlyList<string> Shown(QuestionType type, MultimediaForEnum place, IEnumerable<(string Name, MediaType Kind)> files);
}

public static class QuestionKey
{
    /// <summary>Text and answer without case and extra white space: two questions with one key are the same question.</summary>
    public static string Of(string text, string answer);
    public static string OfText(string text);
}
```

- [ ] **Step 1: Tests.**
  - `Each_type_takes_its_kind_of_file` (theory over all six types): `Text → null`, `Picture → Image`, `PictureSeries → Image`, `Musical → Audio`, `Video → Video`, `Choice → Image`; `NeedsQuestionFile` false for `Text` and `Choice` only.
  - `An_answer_takes_any_known_kind`: `Accepts(t, Answer, k)` true for Image, Audio, Video and false for `None`, for every type.
  - `A_series_shows_four_pictures_in_the_order_of_their_names`: files `b.jpg, a.jpg, c.mp3, e.jpg, d.jpg, f.jpg` → `[a.jpg, b.jpg, d.jpg, e.jpg]`.
  - `A_picture_question_shows_the_first_picture`: `a.mp3, c.png, b.jpg` → `[b.jpg]`; only `a.mp3` → `[]`.
  - `The_same_question_differs_only_in_case_and_spaces`: `Of(" Назовите  игрушку\n", "Тамагочи") == Of("назовите игрушку", "тамагочи ")`; another answer gives another key.
- [ ] **Step 2: Run** `dotnet test SvoyaIgra/SvoyaIgra.Tests --filter "FullyQualifiedName~QuestionFilesTests"` → does not build.
- [ ] **Step 3: Implement** both classes.
- [ ] **Step 4: Run** the same filter → PASS.
- [ ] **Step 5: Commit** `Rules: the files of a question and equal questions`.

### Task 2: Media changes that never touch a folder in use

**Files:**
- Modify: `SvoyaIgra.MultimediaProvider/Stores/IMultimediaStore.cs`, `MultimediaStore.cs`, `S3MultimediaStore.cs`
- Create: `SvoyaIgra.MultimediaProvider/Services/QuestionMedia.cs`; register it as a singleton in `MultimediaStoreServiceExtension`
- Test: `SvoyaIgra.Tests/QuestionMediaTests.cs`, `SvoyaIgra.Tests/S3MultimediaStoreTests.cs`

**Interfaces:**
- Consumes: `QuestionFiles` (Task 1).
- Produces:

```csharp
// IMultimediaStore
/// <summary>The files as the store has them now. Unlike ListMultimedia it never answers from the cache: a server that cannot be reached is an exception.</summary>
Task<IReadOnlyList<(MultimediaForEnum For, string Name)>> ListAsync(string multimediaId, CancellationToken cancellationToken = default);

public sealed record MediaFile(MultimediaForEnum For, string Name, MediaType Kind);

/// <summary>A change that cannot be made; the message is for the user, in Russian.</summary>
public sealed class MediaRefusedException(string message) : Exception(message);

/// <summary>Every change builds a new folder and returns its Id; the old one stays as it was. The caller switches the question to it.</summary>
public sealed class QuestionMedia(IMultimediaStore store)
{
    public Task<IReadOnlyList<MediaFile>> ListAsync(string? multimediaId, CancellationToken ct = default);   // no Id → empty
    public Task<string> WithFilesAsync(QuestionType type, string? multimediaId, MultimediaForEnum place, IReadOnlyList<string> sourcePaths, CancellationToken ct = default);
    /// <summary>Returns MultimediaIds.Empty when no file is left.</summary>
    public Task<string> WithoutFileAsync(QuestionType type, string? multimediaId, MultimediaForEnum place, string fileName, CancellationToken ct = default);
    public Task<string> CopyAsync(string multimediaId, CancellationToken ct = default);
}
```

- [ ] **Step 1: Tests** in an abstract `QuestionMediaTests` with a factory of the store, one subclass over `MultimediaStore` in a temp folder (as in `ChooseMultimediaTests`), one over `TestS3` (its name contains `S3Multimedia`, so the usual filters split it off). "Old folder unchanged" means: the same names and contents as before.
  - `A_new_file_replaces_the_old_one_in_a_new_folder`: Id with `Question/a.jpg`, `Question/b.mp3`, `Answer/x.png`; put `D.PNG` at Question → new Id, files `question.png` (content of D) and `Answer/x.png`; old folder unchanged.
  - `A_question_without_media_gets_its_first_folder` (`null` and `MultimediaIds.Empty`).
  - `A_series_grows_to_four_pictures_and_refuses_the_fifth`: series with `a.jpg`, `b.jpg` plus one → `question-1.jpg`, `question-2.jpg`, `question-3.<ext>` in that order; two more to three pictures → `MediaRefusedException` "В серии может быть не больше 4 картинок", no new folder.
  - `Removing_a_picture_renumbers_the_series`; `Removing_the_last_file_leaves_no_media` → `MultimediaIds.Empty`.
  - `A_file_of_the_wrong_kind_is_refused` (mp3 on Picture, any file on the question place of Text, `.txt` on an answer) and `Two_files_for_one_place_are_refused`.
  - `A_missing_source_changes_nothing`: the exception leaves the old folder unchanged; no Id is returned.
  - `The_files_own_folder_can_be_the_source`: the source path is the current file of the same question.
  - S3 only: `Without_the_server_nothing_is_replaced`: prefetch, then `CreateOfflineStore()` → `ListAsync` and `WithFilesAsync` throw although the cache has the files.
  - Local store: `SaveMultimedia_creates_the_folder`; `A_failed_save_keeps_the_old_file` (a stream that throws in the middle: the old content stays, no other file is listed).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~QuestionMedia|FullyQualifiedName~S3Multimedia"` → does not build.
- [ ] **Step 3: Implement.** Local `SaveMultimedia`: create the folder, write to `.<guid>.part` beside the target (`PhysicalFileProvider` does not list names that start with a dot), move over the target, delete the temp file in `finally`. S3 `ListAsync` = `ListRemoteAsync` mapped, which also refreshes the index. `QuestionMedia` checks everything before the first write; other files are read through `GetMultimediaPath`, a `null` path is an exception.
- [ ] **Step 4: Run** the filter → PASS (Docker running).
- [ ] **Step 5: Commit** `Media: a change builds a new folder, the old one stays`.

### Task 3: The bank in one read, an import in one transaction

**Files:**
- Create: `SvoyaIgra.Dal/Dto/BankDtos.cs`, `SvoyaIgra.Dal/Services/IQuestionBankService.cs`, `QuestionBankService.cs`
- Modify: `SvoyaIgra.Dal/DatabaseConfiguration.cs` (singleton), `SvoyaIgra.Tests/Infrastructure/DalServices.cs` (`Bank`)
- Test: `SvoyaIgra.Tests/QuestionBankServiceTests.cs`

**Interfaces:**
- Consumes: `QuestionKey` (Task 1).
- Produces:

```csharp
public sealed record BankQuestionDto(int Id, int TopicId, QuestionType Type, QuestionDifficulty Difficulty, string Text, string Answer,
    int AuthorId, string AuthorName, string? MultimediaId);
public sealed record BankTopicDto(int Id, string Name, string Lang, TopicDifficulty Difficulty, IReadOnlyList<BankQuestionDto> Questions);

public sealed record BankImport(string AuthorName, string Lang, IReadOnlyList<BankImportTopic> Topics);
public sealed record BankImportTopic(int? TopicId, string Name, TopicDifficulty Difficulty, IReadOnlyList<BankImportQuestion> Questions); // no TopicId: a new topic
public sealed record BankImportQuestion(QuestionType Type, QuestionDifficulty Difficulty, string Text, string Answer, string? MultimediaId);
public sealed record BankImportResult(int Added, int Skipped, int MediaAdded, int TopicsCreated);

public interface IQuestionBankService
{
    /// <summary>Topics by name, their questions by level, then Id.</summary>
    Task<IReadOnlyList<BankTopicDto>> GetBankAsync();
    /// <summary>All or nothing. A question the topic has already is skipped; if it has no media and the imported one has an Id, it gets that Id.</summary>
    Task<BankImportResult> ImportAsync(BankImport import);
    /// <summary>In lower case, without the empty one.</summary>
    Task<IReadOnlySet<string>> GetUsedMultimediaIdsAsync();
    Task<bool> IsMultimediaSharedAsync(int questionId);
}
```

- [ ] **Step 1: Tests** (`QuestionBankServiceTests<TDb>` + two subclasses).
  - `The_bank_has_topics_with_questions_and_authors`: an empty topic is there too; a question without media has `MultimediaId == null`.
  - `An_import_adds_to_an_existing_topic_and_creates_a_new_one`: `Added`, `TopicsCreated` and rows; the language of the new topic is the import's.
  - `The_author_is_found_ignoring_case_or_created`.
  - `The_same_import_again_adds_nothing`: second result `Added == 0`, `TopicsCreated == 0`. The second import of a new topic names it with `TopicId == null`, so a topic of that name (ignoring case), language and kind is found, not doubled.
  - `A_repeat_inside_the_import_is_skipped`.
  - `A_known_question_without_media_gets_them_and_keeps_its_own_otherwise`: `MediaAdded == 1`; a question that has an Id keeps it.
  - `A_failing_import_leaves_nothing`: second topic has an unknown `TopicId` → exception, no author, topic or question of the import in the database.
  - `A_shared_Id_is_found_ignoring_case`: one question with the Id in upper, another in lower case → `IsMultimediaSharedAsync` true for both; false for a single one and for two questions without media.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~QuestionBankServiceTests"` → does not build.
- [ ] **Step 3: Implement.** One context, `BeginTransactionAsync`; equal questions are found in memory by `QuestionKey.Of` over the questions of the topic. An Id is stored in lower case, none as `Guid.Empty`.
- [ ] **Step 4: Run** the filter → PASS on both providers.
- [ ] **Step 5: Commit** `Dal: the whole bank in one read, an import in one transaction`.

### Task 4: A CSV set: read, planned, written

**Files:**
- Create in `SvoyaIgra.ImportCSV/Sets/`: `CsvSetReader.cs`, `ImportPlan.cs`, `SetImporter.cs`
- Modify: `SvoyaIgra.ImportCSV.csproj` (reference `SvoyaIgra.MultimediaProvider`), `SvoyaIgra.Tests.csproj` (reference `SvoyaIgra.ImportCSV`)
- Test: `SvoyaIgra.Tests/CsvSetReaderTests.cs`, `ImportPlanTests.cs`, `SetImporterTests.cs`

**Interfaces:**
- Consumes: `QuestionFiles`, `QuestionKey`, `IMultimediaStore.ListAsync`, `IQuestionBankService`, `ChoiceQuestion.ProblemOf`.
- Produces:

```csharp
public sealed record ImportProblem(int? Line, bool IsError, string Message);           // Line: the first line of the record in the file
public sealed record CsvSetRow(int Line, string Topic, TopicDifficulty Kind, QuestionDifficulty Level, QuestionType Type, string Text, string Answer, string? MultimediaId);
public sealed record CsvSet(IReadOnlyList<CsvSetRow> Rows, IReadOnlyList<ImportProblem> Problems);

public static class CsvSetReader
{
    public static CsvSet Read(Stream stream);
    /// <summary>Opens the file also while Excel has it open.</summary>
    public static CsvSet ReadFile(string path);
}

/// <summary>The files of each Id, in the set's media folder and in the store together.</summary>
public sealed record SetFiles(IReadOnlyDictionary<string, IReadOnlyList<MediaFile>> ById);

public sealed record ImportTarget(int? TopicId, string Label);                          // no TopicId: "новая тема"
public sealed record ImportPlanTopic(string Name, TopicDifficulty Kind, ImportTarget Target, IReadOnlyList<ImportTarget> Choices,
    int New, int Existing, int MediaAdded, IReadOnlyList<ImportProblem> Problems);

public sealed class ImportPlan
{
    /// <param name="targets">Topics the user sent elsewhere, by name in the file (ignoring case).</param>
    public static ImportPlan Build(CsvSet set, IReadOnlyList<BankTopicDto> bank, string lang, SetFiles files, IReadOnlyDictionary<string, int?> targets);
    public IReadOnlyList<ImportPlanTopic> Topics { get; }
    public IReadOnlyList<ImportProblem> Problems { get; }   // of the whole file, by line, errors first
    public int NewQuestions { get; }
    public bool CanImport { get; }                          // no error and something to write
    public BankImport ToImport(string authorName);          // only what is new and what gets media
    public IReadOnlyList<string> MediaIds { get; }          // the Ids of ToImport; RunAsync copies those the set has a folder for
}

public sealed class SetImporter(IQuestionBankService bank, IMultimediaStore store)
{
    public static string MediaFolderOf(string csvPath);     // "media" beside the file
    public Task<SetFiles> ListFilesAsync(CsvSet set, string mediaFolder, CancellationToken ct = default);
    /// <summary>Media first, then the bank.</summary>
    public Task<BankImportResult> RunAsync(ImportPlan plan, string authorName, string mediaFolder, CancellationToken ct = default);
}
```

- [ ] **Step 1: Reader tests.** Header `Round;TopicNo;Topic;QuestionDifficulty;QuestionType;Question;Answer;MultimediaId`, UTF-8 with and without BOM.
  - `Rows_have_the_line_they_start_at`: a quoted Choice text over four lines, then another row; lines 2 and 6.
  - `Every_error_is_reported_at_once` (one file, one row per error, exact lines): `Round` 3; `Round` "x"; level 6 with `Round` 1; level 5 with `Round` 2; type "Foto"; empty topic, question, answer; topic of 51 characters; `MultimediaId` "123"; a Choice with two options (the message contains `ChoiceQuestion.ProblemOf`'s text).
  - `One_topic_in_two_rounds_is_an_error`; `A_missing_column_is_named`; `An_empty_file_is_an_error`.
  - `A_file_that_is_not_UTF8_is_one_error`: bytes of Windows-1251 → exactly one problem, "Файл не в UTF-8: сохраните его как «CSV UTF-8»".
  - `The_empty_guid_means_no_media`; `A_file_open_in_another_program_is_read`: held with `FileAccess.ReadWrite, FileShare.ReadWrite`.
- [ ] **Step 2: Plan tests** (bank DTOs made in the test).
  - `A_topic_goes_to_the_one_of_the_same_name_language_and_kind` (other case, spaces at the ends); there "новая тема" is not among the `Choices`.
  - `A_name_taken_in_another_language_or_kind_gives_a_new_topic_and_a_warning`.
  - `The_user_can_send_a_topic_elsewhere`: counts follow the chosen topic; `Choices` are the topics of the same language and kind.
  - `A_known_question_is_counted_not_added`; `The_same_text_with_another_answer_is_new_with_a_warning`; `A_repeat_in_the_file_is_skipped`.
  - `A_known_question_without_media_gets_them_only_if_the_Id_has_files`.
  - Warnings: `Picture_without_files`, `File_of_the_wrong_kind`, `Topic_without_all_levels` (counts bank and file together; not for a final). A Choice without a picture gives none.
  - `An_error_closes_the_import`; `Nothing_new_closes_it_too`.
- [ ] **Step 3: Importer tests** (a temp set folder, `MultimediaStore` in another, a fake `IQuestionBankService` that remembers its calls).
  - `Files_are_in_the_store_before_the_bank_is_written`; `A_failed_copy_writes_nothing_to_the_bank`; `After_a_failure_the_second_run_completes_the_folder`: a series with one of three files copied gets the other two.
  - `A_place_of_an_Id_the_bank_uses_is_left_alone`: the store has `question.png` for an Id in `GetUsedMultimediaIdsAsync`, the set has `question.jpg` → not copied; the empty `Answer` place is filled.
  - `Known_questions_copy_nothing`; `A_set_without_a_media_folder_is_imported`.
- [ ] **Step 4: Run** `--filter "FullyQualifiedName~CsvSetReader|FullyQualifiedName~ImportPlan|FullyQualifiedName~SetImporter"` → does not build. Then **implement** until PASS. The first line of a record is `Parser.RawRow` of the one before + 1.
- [ ] **Step 5: Try the real sets** by a throwaway test, not committed: every CSV of the local question sets reads without an error that `ImportService` does not have; look at each reported problem.
- [ ] **Step 6: Commit** `Import: a CSV set is read, planned and written with its media`.

### Task 5: The shell, authors and topics

**Files:**
- Create: `SvoyaIgra.QuestionTool/ViewModel/ScreenViewModel.cs`, `ErrorStripViewModel.cs`, `Theme/Screens.xaml` (every dictionary and the DataTemplates, used by `App.xaml` and the tests), `Theme/InputsTheme.xaml` (text box, combo box, secondary button)
- Modify: `App.xaml(.cs)`, `MainWindow.xaml(.cs)`, `ViewModel/MainViewModel.cs`, `AuthorsViewModel.cs`, `TopicsViewModel.cs`, `View/AuthorsView.xaml`, `TopicsView.xaml`, `Theme/*.xaml`
- Create: `SvoyaIgra.QuestionTool.Tests/` (csproj like `Game.Tests`, added to the solution; links `GameSmoke/WpfTrace.cs`): `Fakes.cs`, `ScreensTests.cs`, `AuthorsAndTopicsTests.cs`

**Interfaces:**
- Consumes: `IQuestionBankService`, `IAuthorService`, `ITopicService`.
- Produces:

```csharp
public abstract partial class ScreenViewModel(ErrorStripViewModel errors) : ObservableObject
{
    [ObservableProperty] private bool _isBusy;
    /// <summary>Called every time the screen is opened and by «Обновить».</summary>
    public abstract Task OpenAsync();
    /// <summary>Busy while it runs; an exception goes to the strip. False if it failed or another one is running.</summary>
    protected Task<bool> RunAsync(Func<Task> action);
}
public partial class ErrorStripViewModel : ObservableObject { string? Text; void Show(string text); void Show(Exception e); CloseCommand }

public enum Screen { Summary, Questions, Topics, Authors, Import }
public sealed record QuestionFilter(string? Topic = null, int? AuthorId = null, bool WithoutMedia = false, bool Incomplete = false);
public interface INavigator { Task OpenAsync(Screen screen, QuestionFilter? filter = null); }   // MainViewModel
```

- Views take their view model from the DataTemplate; the `DataContext="{Binding Source={StaticResource Locator} …}"` of the views goes away, the locator stays for `MainWindow`.

- [ ] **Step 1: Tests.** View models with fakes, no window:
  - `Authors_are_listed_with_their_question_counts`; `A_taken_name_selects_the_existing_author` ("kuanysh" for "Kuanysh": nothing created, `Selected` is the existing row, message "Автор уже есть"); `An_empty_or_too_long_name_cannot_be_created` (51 characters: the command is off).
  - `Topics_show_the_questions_of_each_level`; `The_same_name_language_and_kind_is_not_created`; `Another_language_is_created_with_a_warning`.
  - `Opening_an_author_goes_to_the_questions_with_the_filter`.
  - `An_error_goes_to_the_strip_and_the_screen_works_on`: the fake throws once, the second `OpenAsync` fills the list and the strip is closed.
  - `ScreensTests.Every_screen_opens_without_a_failed_binding`: one STA thread, `new Application()` with `Screens.xaml` merged, each view model with test rows in a `ContentPresenter` measured at 1200x700; `WpfTrace.Messages()` is empty.
- [ ] **Step 2: Run** `dotnet test SvoyaIgra/SvoyaIgra.QuestionTool.Tests` → does not build.
- [ ] **Step 3: Implement.** Window: resizable (`WindowChrome`, `ResizeMode="CanResize"`, minimum 1000x650) and still with its own bar; the menu follows the current screen, also when another screen opened it. `App`: `DispatcherUnhandledException` → strip, `Handled = true` once the window is open. Texts of the menu: Сводка, Вопросы, Темы, Авторы, Импорт. Until Tasks 6–8 the other screens stay empty.
- [ ] **Step 4: Run** the tests → PASS. Start the program on a copy of the database and look at both screens.
- [ ] **Step 5: Commit** `QuestionTool: shell with an error strip, authors and topics`.

### Task 6: The tree of questions and the summary

**Files:**
- Create: `SvoyaIgra.QuestionTool/Services/BankState.cs`, `ViewModel/QuestionTree.cs`, `SvoyaIgra.QuestionTool.Tests/QuestionsTests.cs`, `SummaryTests.cs`
- Modify: `ViewModel/QuestionsViewModel.cs`, `View/QuestionsView.xaml`; rename `DashboardViewModel` / `DashboardView` to `SummaryViewModel` / `SummaryView`

**Interfaces:**
- Consumes: Tasks 1–3 and 5.
- Produces:

```csharp
/// <summary>The bank and which of its questions lack media; one for all screens.</summary>
public sealed class BankState(IQuestionBankService bank, IMultimediaStore store)
{
    public IReadOnlyList<BankTopicDto> Topics { get; }
    /// <summary>Ids of questions without a file the game can show; null while the check runs or if it failed.</summary>
    public IReadOnlySet<int>? WithoutMedia { get; }
    public event Action? MediaChecked;
    public Task LoadAsync();        // reads the bank; starts the check, does not wait for it
    public Task MediaCheck { get; } // for the tests
}
public static class BankCounts { static bool IsIncomplete(BankTopicDto topic); /* a round topic without all of levels 1–5 */ }
```
  `QuestionsViewModel`: `Search`, `Kind`, `AuthorId`, `Lang`, `OnlyWithoutMedia`, `OnlyIncomplete`, `Topics` (`TopicNode` with `Questions` of `QuestionNode`), `Selected` (`QuestionNode?`), `Apply(QuestionFilter)`.

- [ ] **Step 1: Tests.**
  - `A_round_topic_counts_its_levels`: levels 1, 1, 2, 5 → "3 / 5", incomplete; a final topic → "финал", never incomplete.
  - `A_question_shows_the_price_of_round_one`: level 4 → 400.
  - `Search_finds_topic_question_and_answer_ignoring_case`: a hit in the topic's name keeps all its questions, a hit in a question keeps only the hits, opened.
  - `Filters_work_together`; `A_filter_from_another_screen_replaces_the_filters`.
  - `Types_without_a_file_are_marked`: Picture without an Id, Picture with only an mp3, Musical with an mp3 (fine), Text and Choice without files (fine). `The_check_does_not_hold_up_the_tree`: a store that has not answered yet, the tree is full and nothing is marked. `A_failed_check_goes_to_the_strip_and_marks_nothing`.
  - Summary: `The_numbers_of_the_bank` (topics round / final, questions per language, authors, average rounded, incomplete, types in falling order, only those with questions); `Without_media_is_dots_until_checked` ("…", then the number); `An_empty_bank_is_all_zeros` (no division by zero); `A_tile_opens_its_screen` (all five).
- [ ] **Step 2: Run** the test project → does not build. **Implement** until PASS. The check: `ListAsync` for every question that needs a file and has an Id, at most 8 at a time, each Id once, off the UI thread. A virtualizing `TreeView`; the search waits 250 ms after the last key (the delay is in the binding, the tests set the property).
- [ ] **Step 3: Add** both screens to `ScreensTests` with rows. **Run** → PASS. Start the program on a copy of the real bank: the tree opens in under a second.
- [ ] **Step 4: Commit** `QuestionTool: the bank as a tree and the summary`.

### Task 7: The card of a question and its files

**Files:**
- Create: `ViewModel/QuestionCardViewModel.cs`, `View/QuestionCard.xaml(.cs)`, `View/MediaPreview.xaml(.cs)`, `View/FreeFolders.xaml(.cs)`, `Services/IToolDialogs.cs`, `ToolDialogs.cs`; `SvoyaIgra.QuestionTool.Tests/QuestionCardTests.cs`
- Modify: `ViewModel/QuestionsViewModel.cs`, `View/QuestionsView.xaml`

**Interfaces:**
- Consumes: `QuestionMedia` (Task 2), `IQuestionService.SetQuestionMultimediaIdAsync`, `IsMultimediaSharedAsync`, `GetUsedMultimediaIdsAsync`, `IMultimediaStore`.
- Produces:

```csharp
public interface IToolDialogs { string? PickFile(string title, string filter); void OpenFolder(string path); void CopyText(string text); }

public sealed partial class MediaPlaceViewModel   // Card.Question (null for Text) and Card.Answer
{
    IReadOnlyList<ShownFile> Shown;      // ShownFile(string Name, string Path, MediaType Kind)
    IReadOnlyList<string> NotShown;
    Task DropAsync(IReadOnlyList<string> paths);
    ReplaceCommand; RemoveCommand /* parameter: ShownFile */;
}
// QuestionCardViewModel: ShowAsync(BankQuestionDto), UndoCommand («Вернуть прежние файлы»), OpenFolderCommand, UploadFolderCommand (IsS3 only),
// CopyIdCommand, FreeFolders (list + preview), TakeFolderCommand
```

- [ ] **Step 1: Tests** (real `MultimediaStore` in a temp folder, fake Dal and dialogs).
  - `The_card_shows_what_the_game_shows` and names the rest under "игра не покажет"; `A_text_question_has_no_place_for_a_question_file`.
  - `A_dropped_file_switches_the_question_to_a_new_Id`: the Dal got the new Id, the old folder is unchanged, the mark ⚠ in the tree is gone.
  - `Undo_returns_the_former_Id`; `Undo_is_gone_after_leaving_the_card`.
  - `A_wrong_file_changes_nothing`: mp3 on Picture → text in the strip, no call of the Dal.
  - `Several_files_a_folder_or_a_link_are_refused` (Review Focus 5): two paths on a Picture; a folder; an empty list (what a dropped link gives) → "Перетащите один файл" / "Это не файл".
  - `If_the_database_fails_the_question_keeps_its_files`: the Dal throws → the card still shows the old files.
  - `A_late_answer_does_not_change_another_card` (Review Focus 1): a store that holds the listing of question 1; `ShowAsync(1)`, `ShowAsync(2)`, release → the card shows question 2. The same for a replace that ends after the card moved on: question 1 is switched, card 2 stays.
  - `A_shared_folder_is_copied_before_it_is_opened`: the opened path is the new Id's, message "Файлы общие с другим вопросом: открыта своя копия"; an own folder is opened as it is.
  - `Free_folders_are_those_no_question_uses` (Ids compared ignoring case); `Taking_one_switches_the_question_to_it`.
- [ ] **Step 2: Run** → does not build. **Implement** until PASS. `MediaPreview`: pictures with `BitmapCacheOption.OnLoad`; `MediaElement` with Play / Pause / Stop, closed when the file changes or the view unloads; a damaged file is a line in its place, not an error. S3 calls off the UI thread.
- [ ] **Step 3: Add** the card (Picture, Musical, PictureSeries, Text) to `ScreensTests` → PASS.
- [ ] **Step 4: Look at it** in the program: drop a picture, a sound and a video, play them, undo, switch quickly between questions.
- [ ] **Step 5: Commit** `QuestionTool: the files of a question by drag and drop`.

### Task 8: The import screen

**Files:**
- Modify: `ViewModel/ImportViewModel.cs`, `View/ImportView.xaml(.cs)`
- Test: `SvoyaIgra.QuestionTool.Tests/ImportTests.cs`

**Interfaces:**
- Consumes: `CsvSetReader`, `ImportPlan`, `SetImporter` (Task 4), `BankState` (Task 6), `INavigator`, `IToolDialogs`.
- Produces: `ImportViewModel` with `FilePath`, `Author` (chosen or typed), `Lang` ("ru"), `Topics` (rows with a `Target` to choose), `Problems`, `PickCommand`, `ReloadCommand`, `ImportCommand`, `Result`, `ShowInQuestionsCommand`.

- [ ] **Step 1: Tests.**
  - `Choosing_a_file_shows_the_plan`; `Choosing_another_target_or_language_counts_again`.
  - `Without_an_author_or_with_an_error_import_is_off`; a typed author of 51 characters too.
  - `Reload_reads_the_corrected_file`; a target chosen before stays for a topic that is still in the file.
  - `A_second_click_does_not_import_again` (Review Focus 4): an import that is held; `ImportCommand.CanExecute` is false, one call of the Dal.
  - `What_was_previewed_is_written` (Review Focus 4): the file changes after the preview → the plan on the screen is imported.
  - `After_the_import_the_result_and_the_new_bank_are_shown`: "Добавлено 11, пропущено 5, медиа добавлено 1"; the plan is made again and has nothing new; Show in questions opens `Screen.Questions`.
  - `A_failed_import_keeps_the_plan`.
- [ ] **Step 2: Run** → does not build. **Implement** until PASS. The button: "Импортировать N вопросов" (with "+ медиа" alone: "Добавить медиа"), under it the reason while it is off. A CSV can also be dropped on the screen.
- [ ] **Step 3: Add** the screen with problems to `ScreensTests` → PASS.
- [ ] **Step 4: Commit** `QuestionTool: import of a CSV set with a preview`.

### Task 9: MultimediaViewer goes, everything is checked

**Files:**
- Delete: `SvoyaIgra.MultimediaViewer/` and its entry in `SvoyaIgra.sln`
- Modify: `CLAUDE.md` (commands, tests, app wiring, other projects, configuration; "4 apps" → 3), `deploy/postgresql/README.md` (table of roles), `docs/plans/2026-12-26-question-tool.md` (status)

- [ ] **Step 1: Compare** the commands of `ViewerViewModel` and `EditorViewModel` one by one with the card: view, play / pause / stop, create, open folder, upload folder, copy Id, set Id. Something missing is done first.
- [ ] **Step 2: The way of the user, by hand**, on a copy of the database and a copy of the media folder: import a prepared set with `media`, replace a picture of one of two questions that share an Id, play the topic in the Game: the new picture is shown, the other question has the old one.
- [ ] **Step 3: Delete** the project, update the documents. `git grep -n MultimediaViewer` finds only old plans.
- [ ] **Step 4: Run everything**: `dotnet build SvoyaIgra/SvoyaIgra.sln`; `SvoyaIgra.Tests` (both providers and S3), `Game.Tests`, `QuestionTool.Tests`, and `GameSmoke -- --parallel --lang ru` on a copy of the database, because the media store has changed. All pass, exit 0.
- [ ] **Step 5: Commit** `MultimediaViewer is part of QuestionTool`.
