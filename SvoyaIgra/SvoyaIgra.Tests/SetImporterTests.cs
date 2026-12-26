using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Dal.Services;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.MultimediaProvider.Stores;
using SvoyaIgra.Shared.Entities;
using static SvoyaIgra.Shared.Entities.MultimediaForEnum;

namespace SvoyaIgra.Tests;

public sealed class SetImporterTests : IDisposable
{
    private const string Id = "abcdef01-0000-0000-0000-000000000001";
    private readonly string _root = Directory.CreateTempSubdirectory("svoyaigra-import-").FullName;
    private readonly PhysicalFileProvider _files;
    private readonly MultimediaStore _store;
    private readonly FakeBank _bank;
    private readonly SetImporter _importer;

    private string MediaFolder => Path.Combine(_root, "set", "media");

    public SetImporterTests()
    {
        var storeRoot = Directory.CreateDirectory(Path.Combine(_root, "store")).FullName;
        _files = new PhysicalFileProvider(storeRoot);
        _store = new MultimediaStore(_files, Options.Create(new MultimediaStoreOptions { RootPath = storeRoot }));
        _bank = new FakeBank(() => _store.ListMultimedia(Id).Count());
        _importer = new SetImporter(_bank, _store);
    }

    public void Dispose()
    {
        _files.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private void InSet(MultimediaForEnum place, params string[] names)
    {
        // The folder of a set may be written in upper case, as old Ids are.
        var folder = Directory.CreateDirectory(Path.Combine(MediaFolder, Id.ToUpperInvariant(), place.ToString())).FullName;
        foreach (var name in names) File.WriteAllText(Path.Combine(folder, name), $"set {name}");
    }

    private Task InStore(MultimediaForEnum place, string name) => _store.SaveMultimedia(Id, place, name, new MemoryStream("store"u8.ToArray()));

    private string[] Stored() => _store.ListMultimedia(Id).Select(f => $"{f.Item1}/{f.Item2}").Order(StringComparer.Ordinal).ToArray();

    private static CsvSet Set(QuestionType type = QuestionType.PictureSeries) =>
        new([new CsvSetRow(2, "A", TopicDifficulty.Round, QuestionDifficulty.Level1, type, "Q", "A", Id)], []);

    private async Task<BankImportResult> RunAsync(params BankTopicDto[] bank)
    {
        var files = await _importer.ListFilesAsync(Set(), MediaFolder);
        return await _importer.RunAsync(ImportPlan.Build(Set(), bank, "ru", files, new Dictionary<string, int?>()), "Me", MediaFolder);
    }

    [Fact]
    public void The_media_are_beside_the_file() => Assert.Equal(@"D:\sets\media", SetImporter.MediaFolderOf(@"D:\sets\new.csv"));

    [Fact]
    public async Task Files_are_in_the_store_before_the_bank_is_written()
    {
        InSet(Question, "question-1.jpg", "question-2.jpg");
        InSet(Answer, "answer.jpg");

        await RunAsync();

        Assert.Equal(["Answer/answer.jpg", "Question/question-1.jpg", "Question/question-2.jpg"], Stored());
        Assert.Equal([3], _bank.FilesAtImport);
        Assert.Equal("Me", _bank.Imports.Single().AuthorName);
    }

    [Fact]
    public async Task A_failed_copy_writes_nothing_to_the_bank_and_the_second_run_completes_the_folder()
    {
        InSet(Question, "question-1.jpg", "question-2.jpg", "question-3.jpg");
        using (new FileStream(Path.Combine(MediaFolder, Id, "Question", "question-2.jpg"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => RunAsync());
        }
        Assert.Empty(_bank.Imports);
        Assert.Equal(["Question/question-1.jpg"], Stored());

        await RunAsync();

        Assert.Equal(["Question/question-1.jpg", "Question/question-2.jpg", "Question/question-3.jpg"], Stored());
        Assert.Single(_bank.Imports);
    }

    [Fact]
    public async Task A_place_of_an_Id_the_bank_uses_is_left_alone()
    {
        _bank.Used.Add(Id);
        await InStore(Question, "question.png");
        InSet(Question, "question.jpg");
        InSet(Answer, "answer.jpg");

        await RunAsync();

        Assert.Equal(["Answer/answer.jpg", "Question/question.png"], Stored());
    }

    [Fact]
    public async Task A_file_that_is_there_is_not_overwritten()
    {
        await InStore(Question, "question-1.jpg");
        InSet(Question, "question-1.jpg");

        await RunAsync();

        Assert.Equal("store", File.ReadAllText(_store.GetMultimediaPath(Id, Question, "question-1.jpg")!));
    }

    [Fact]
    public async Task Known_questions_copy_nothing()
    {
        InSet(Question, "question-1.jpg");
        var known = new BankQuestionDto(1, 1, QuestionType.PictureSeries, QuestionDifficulty.Level1, "Q", "A", 1, "Me", "abcdef01-0000-0000-0000-000000000009");

        await RunAsync(new BankTopicDto(1, "A", "ru", TopicDifficulty.Round, [known]));

        Assert.Empty(Stored());
    }

    [Fact]
    public async Task A_set_without_a_media_folder_is_imported()
    {
        await RunAsync();

        Assert.Single(_bank.Imports);
    }

    [Fact]
    public async Task The_files_of_the_set_and_of_the_store_are_listed_together()
    {
        InSet(Question, "question-1.jpg", "same.jpg");
        await InStore(Question, "same.jpg");
        await InStore(Answer, "answer.mp3");

        var files = (await _importer.ListFilesAsync(Set(), MediaFolder)).ById[Id];

        Assert.Equal(["Answer/answer.mp3", "Question/question-1.jpg", "Question/same.jpg"],
            files.Select(f => $"{f.For}/{f.Name}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_exported_set_reads_back_as_the_same_questions()
    {
        await InStore(Question, "question-1.jpg");
        await InStore(Answer, "answer.mp3");
        BankQuestionDto Bank(int id, int level, string text, QuestionType type = QuestionType.Text, string? media = null) =>
            new(id, 1, type, (QuestionDifficulty)level, text, "A \"quoted\"; with a semicolon", 1, "Me", media);
        var options = Bank(3, 2, "Река?\r\nA) Нил\r\nB) Дон\r\nC) Обь", QuestionType.Choice) with { Answer = "Нил" };
        BankTopicDto[] bank =
        [
            new(1, "Кино", "ru", TopicDifficulty.Round, [Bank(1, 1, "Q", QuestionType.PictureSeries, Id.ToUpperInvariant()), Bank(2, 1, "Q2", QuestionType.Picture, Id), options], TopicRounds.FirstOrSecond),
            new(2, "Финал", "ru", TopicDifficulty.Final, [Bank(4, 6, "Последний")]),
        ];
        var path = Path.Combine(_root, "out", "export.csv");

        var result = await new SetExporter(_store).WriteAsync(path, bank);
        var set = CsvSetReader.ReadFile(path);
        var plan = ImportPlan.Build(set, bank, "ru", await _importer.ListFilesAsync(set, SetImporter.MediaFolderOf(path)), new Dictionary<string, int?>());

        Assert.Equal(new ExportResult(4, 2, []), result);
        Assert.Empty(set.Problems);
        Assert.Equal((0, 0, 4), (plan.NewQuestions, plan.Topics.Sum(t => t.Updated), plan.Topics.Sum(t => t.Existing)));
        Assert.Equal(TopicRounds.FirstOrSecond, set.Rows[0].Rounds);
        Assert.Equal("store", File.ReadAllText(Path.Combine(_root, "out", "media", Id, "Question", "question-1.jpg")));
        Assert.Equal(4, ImportPlan.Build(set, [], "ru", new SetFiles(new Dictionary<string, IReadOnlyList<SvoyaIgra.MultimediaProvider.Services.MediaFile>>()), new Dictionary<string, int?>()).NewQuestions);
    }

    [Fact]
    public async Task A_failed_export_keeps_the_file_that_was_there()
    {
        var path = Path.Combine(_root, "export.csv");
        File.WriteAllText(path, "old");
        await InStore(Question, "q.jpg");
        using var held = new FileStream(_store.GetMultimediaPath(Id, Question, "q.jpg")!, FileMode.Open, FileAccess.Read, FileShare.None);

        await Assert.ThrowsAnyAsync<IOException>(() => new SetExporter(_store).WriteAsync(path,
            [new(1, "A", "ru", TopicDifficulty.Round, [new(1, 1, QuestionType.Picture, QuestionDifficulty.Level1, "Q", "A", 1, "Me", Id)])]));

        Assert.Equal("old", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(_root, "*.part"));
    }

    private sealed class FakeBank(Func<int> filesInStore) : IQuestionBankService
    {
        public List<BankImport> Imports { get; } = [];
        public List<int> FilesAtImport { get; } = [];
        public HashSet<string> Used { get; } = [];

        public Task<IReadOnlyList<BankTopicDto>> GetBankAsync() => throw new NotSupportedException();

        public Task<BankImportResult> ImportAsync(BankImport import)
        {
            Imports.Add(import);
            FilesAtImport.Add(filesInStore());
            return Task.FromResult(new BankImportResult(import.Topics.Sum(t => t.Questions.Count), 0, 0, 0));
        }

        public Task<IReadOnlySet<string>> GetUsedMultimediaIdsAsync() => Task.FromResult<IReadOnlySet<string>>(Used);
        public Task<bool> IsMultimediaSharedAsync(int questionId) => throw new NotSupportedException();
        public Task<BankGamesDto> GetGamesAsync() => throw new NotSupportedException();
        public Task DismissPatchAsync(Guid gameId, int questionId) => throw new NotSupportedException();
    }
}
