using System.Text.Json;
using ModelContextProtocol.Client;
using SvoyaIgra.Agents;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>What an agent leaves in one go: questions with their files, also in a topic the bank does not have.</summary>
public sealed class AgentDraftsTests : IAsyncLifetime
{
    private readonly FakeBank _bank = new();
    private readonly TempStore _store = new();
    private readonly ErrorStripViewModel _errors = new();
    private readonly BankState _state;
    private readonly DraftMedia _drafts;
    private readonly QuestionsViewModel _questions;
    private readonly AgentServer _server;
    private McpClient _agent = null!;

    private QuestionCardViewModel Card => _questions.Card;
    private QuestionEditViewModel Edit => Card.Edit;

    public AgentDraftsTests()
    {
        _state = new BankState(_bank, _bank, _store, _errors);
        _drafts = new DraftMedia(_store, Path.Combine(_store.Root, "drafts"));
        _questions = new QuestionsViewModel(_state, _bank, _bank.Card(_state, _store, _errors, drafts: _drafts), new SetExporter(_store), new FakeDialogs(), _errors);
        _server = new AgentServer(new AgentBank(_state, Edit, new SetImporter(_bank, _store), _drafts, new SameThread()), _ => { });
        _bank.Topic("Кино", questions: _bank.Question("Q1", 1, answer: "A1"));
    }

    public async ValueTask InitializeAsync()
    {
        await _questions.OpenAsync();
        await _server.StartAsync(new AgentServerOptions(0, "key"));
        _agent = await AgentServerTests.ConnectAsync(_server, "key");
    }

    public async ValueTask DisposeAsync()
    {
        await _agent.DisposeAsync();
        await _server.DisposeAsync();
        _drafts.Dispose();
        _store.Dispose();
    }

    private static readonly object Guinness = new { name = "Гиннесс", lang = "ru", rounds = new[] { 3, 2 } };

    private static object[] Files(params (string Place, string Path)[] files) => files.Select(f => (object)new { place = f.Place, path = f.Path }).ToArray();

    private async Task<string> AskAsync(string tool, bool isRefused, params (string Name, object? Value)[] arguments)
    {
        var result = await _agent.CallToolAsync(tool, arguments.ToDictionary(a => a.Name, a => a.Value));
        Assert.True(isRefused == (result.IsError == true), AgentServerTests.TextOf(result));
        return AgentServerTests.TextOf(result);
    }

    private async Task<(int Id, int TopicId, string[] Files)> DraftAsync(string tool, params (string Name, object? Value)[] arguments)
    {
        var draft = JsonDocument.Parse(await AskAsync(tool, false, arguments)).RootElement;
        return (draft.GetProperty("id").GetInt32(), draft.GetProperty("topicId").GetInt32(), draft.GetProperty("files").EnumerateArray().Select(f => f.GetString()!).ToArray());
    }

    private static (string, object?)[] Question(string text, int level, params (string, object?)[] more) =>
        [("type", "Text"), ("level", level), ("text", text), ("answer", $"{text} answer"), .. more];

    private QuestionNode Node(int id) => _questions.Topics.SelectMany(t => t.Questions).Single(q => q.Question.Id == id);

    private async Task SelectAsync(int id)
    {
        _questions.Selected = Node(id);
        await Card.Loading;
    }

    private async Task SaveAsync()
    {
        await Edit.SaveCommand.ExecuteAsync(null);
        await Card.Loading;
    }

    private BankQuestionDto InBank(string text) => _bank.Topics.SelectMany(t => t.Questions).Single(q => q.Text == text);
    private string[] Stored(string? multimediaId) => _store.ListMultimedia(multimediaId!).Select(f => $"{f.Item1}/{f.Item2}").ToArray();
    private int DraftFolders => Directory.Exists(_drafts.Folder) ? Directory.GetDirectories(_drafts.Folder).Length : 0;

    /// <summary>A folder is deleted beside the work.</summary>
    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++) await Task.Delay(20);
        Assert.True(condition());
    }

    [Fact]
    public async Task A_new_topic_with_questions_and_files_comes_in_one_go_and_into_the_bank_with_the_first_saved_question()
    {
        var first = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness), ("files", Files(("Answer", _store.Source("record.bmp"))))));
        var second = await DraftAsync("draft_question", [("type", "Video"), ("level", 2), ("text", "T2"), ("answer", "A"), ("topicId", first.TopicId),
            ("files", Files(("Question", _store.Source("clip.mp4")), ("Answer", _store.Source("sound.mp3"))))]);
        var third = await DraftAsync("draft_question", Question("T3", 3, ("newTopic", Guinness))); // by its name again

        Assert.True(first.TopicId < 0);
        Assert.Equal((first.TopicId, first.TopicId), (second.TopicId, third.TopicId));
        Assert.Equal(["Answer/answer.bmp"], first.Files);
        Assert.Equal(["Question/question.mp4", "Answer/answer.mp3"], second.Files);
        var topic = _questions.Topics[0]; // before those of the bank
        Assert.Equal(("Гиннесс", true, "новая", 3), (topic.Name, topic.IsNew, topic.Counter, topic.Questions.Count));
        Assert.Contains($"\"id\":{first.TopicId},\"name\":\"Гиннесс\",\"lang\":\"ru\",\"kind\":\"Round\",\"rounds\":[2,3]", await AskAsync("bank_overview", false));

        // Seen before it is saved; neither the bank nor its store has anything yet.
        await SelectAsync(second.Id);
        Assert.Equal((MediaType.Video, MediaType.Audio), (Assert.Single(Card.QuestionPlace.Shown).Kind, Assert.Single(Card.AnswerPlace.Shown).Kind));
        await SelectAsync(first.Id);
        Assert.StartsWith(_drafts.Folder, Assert.Single(Card.AnswerPlace.Shown).Path);
        Assert.True(File.Exists(Card.AnswerPlace.Shown[0].Path));
        Assert.True(Edit.IsTopicNew);
        Assert.Equal("Гиннесс · 100", Card.Title);
        Assert.Empty(_store.GetMultimedias());
        Assert.Single(_bank.Topics);

        await SaveAsync();

        Assert.Null(_errors.Text);
        var stored = _bank.Topics.Single(t => t.Name == "Гиннесс");
        Assert.Equal((TopicRounds.SecondOrThird, "T1"), (stored.Rounds, Assert.Single(stored.Questions).Text));
        Assert.Equal(["Answer/answer.bmp"], Stored(InBank("T1").MultimediaId));
        Assert.Equal((false, stored.Id), (Edit.IsTopicNew, Card.Question!.TopicId));
        Assert.True(Card.HasBankFiles);
        Assert.Equal("answer.bmp", Assert.Single(Card.AnswerPlace.Shown).Name);
        Assert.Equal([third.Id, second.Id], _questions.Topics.Single(t => t.Id == stored.Id).Questions.Where(q => q.IsNew).Select(q => q.Question.Id).Order()); // they followed
        Assert.DoesNotContain(_questions.Topics, t => t.IsNew);

        await SelectAsync(second.Id);
        await SaveAsync();
        Assert.Equal(["Question/question.mp4", "Answer/answer.mp3"], Stored(InBank("T2").MultimediaId));
        Assert.Equal(stored.Id, (await DraftAsync("draft_question", Question("T4", 4, ("topicId", first.TopicId)))).TopicId); // the agent still has the old Id
        Assert.Equal(["Кино", "Гиннесс"], _bank.Topics.Select(t => t.Name));
        await UntilAsync(() => DraftFolders == 0);
    }

    [Fact]
    public async Task Thrown_away_it_leaves_no_topic_and_no_file()
    {
        var one = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness), ("files", Files(("Answer", _store.Source("a.bmp"))))));
        var two = await DraftAsync("draft_question", Question("T2", 2, ("topicId", one.TopicId), ("files", Files(("Answer", _store.Source("b.bmp"))))));

        foreach (var id in new[] { one.Id, two.Id })
        {
            await SelectAsync(id);
            Edit.CancelCommand.Execute(null);
        }

        Assert.Equal("Кино", Assert.Single(_questions.Topics).Name);
        Assert.Equal("Кино", Assert.Single(_bank.Topics).Name);
        Assert.DoesNotContain("Гиннесс", await AskAsync("bank_overview", false));
        Assert.Empty(_store.GetMultimedias());
        await UntilAsync(() => DraftFolders == 0);
    }

    [Fact]
    public async Task A_failed_write_leaves_no_file_in_the_store_and_the_draft_as_it_was()
    {
        var draft = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness), ("files", Files(("Answer", _store.Source("a.bmp"))))));
        await SelectAsync(draft.Id);
        _bank.CreateWaits = Task.FromException(new IOException("no database"));

        await SaveAsync();

        Assert.Contains("no database", _errors.Text);
        Assert.Empty(_store.GetMultimedias());
        Assert.Single(_bank.Topics);
        Assert.True(Edit.IsDirty);
        Assert.Single(Card.AnswerPlace.Shown);

        _bank.CreateWaits = Task.CompletedTask;
        await SaveAsync();
        Assert.Equal(["Answer/answer.bmp"], Stored(InBank("T1").MultimediaId));
    }

    [Fact]
    public async Task Two_questions_saved_at_once_make_one_topic()
    {
        var one = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness)));
        var two = await DraftAsync("draft_question", Question("T2", 2, ("topicId", one.TopicId)));
        var gate = new TaskCompletionSource();
        _bank.CreateWaits = gate.Task;

        await SelectAsync(one.Id);
        var first = Edit.SaveCommand.ExecuteAsync(null);
        await SelectAsync(two.Id);
        Edit.Text += " и ещё";
        var second = Edit.SaveCommand.ExecuteAsync(null);
        gate.SetResult();
        await Task.WhenAll(first, second);

        Assert.Null(_errors.Text);
        Assert.Equal(["T1", "T2 и ещё"], _bank.Topics.Single(t => t.Name == "Гиннесс").Questions.Select(q => q.Text));
        Assert.Single(_bank.NewTopics); // the second one knew the topic by then
        Assert.Equal(0, Edit.DraftCount);
        Assert.Equal("Гиннесс · 200", Card.Title);
    }

    [Fact]
    public async Task A_new_topic_stays_in_its_place_while_its_questions_are_saved()
    {
        _bank.Topic("Аисты", questions: _bank.Question("Q2", 1));
        await _questions.OpenAsync();
        var one = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness)));
        var two = await DraftAsync("draft_question", Question("T2", 2, ("topicId", one.TopicId)));
        await DraftAsync("draft_question", Question("T9", 1, ("newTopic", new { name = "Абрикосы", lang = "ru" })));
        string[] Names() => _questions.Topics.Select(t => t.Name).ToArray();
        Assert.Equal(["Абрикосы", "Гиннесс", "Кино", "Аисты"], Names()); // the fake bank does not sort

        await SelectAsync(one.Id);
        await SaveAsync();
        Assert.Equal(["Абрикосы", "Гиннесс", "Кино", "Аисты"], Names());
        Assert.True(_questions.Topics[1] is { IsNew: false, IsExpanded: true });
        await _questions.OpenAsync(); // another screen and back: there is still one to go
        Assert.Equal("Гиннесс", Names()[1]);

        await SelectAsync(two.Id);
        await SaveAsync();
        Assert.Equal("Гиннесс", Names()[1]); // not under the hand
        await _questions.OpenAsync();
        Assert.Equal(["Абрикосы", "Кино", "Аисты", "Гиннесс"], Names());
    }

    [Fact]
    public async Task A_question_proposed_for_a_topic_of_the_bank_can_go_to_a_new_one()
    {
        var kino = _bank.Topics[0].Id;
        var one = await DraftAsync("draft_question", Question("T1", 1, ("topicId", kino), ("files", Files(("Answer", _store.Source("a.bmp"))))));
        var two = await DraftAsync("draft_question", Question("T2", 2, ("topicId", kino)));
        await SelectAsync(one.Id);

        Edit.Topic = QuestionEditViewModel.WantsNewTopic;
        Assert.Equal((true, "", "Без имени — новая"), (Edit.IsTopicNew, Edit.NewTopicName, Edit.Topic!.Name));
        Assert.False(Edit.SaveCommand.CanExecute(null)); // it needs a name
        Assert.Equal(("Без имени", true, one.Id), (_questions.Topics[0].Name, _questions.Topics[0].IsExpanded, _questions.Topics[0].Questions.Single().Question.Id));
        Assert.Equal(one.Id, _questions.Selected!.Question.Id);
        Assert.DoesNotContain("\"name\":\"\"", await AskAsync("bank_overview", false)); // agents see it once it has a name
        Edit.Topic = QuestionEditViewModel.WantsNewTopic; // again: the same one
        Assert.Single(Edit.NewTopics);

        Edit.NewTopicName = "Рекорды";
        await SaveAsync();
        Assert.Null(_errors.Text);
        Assert.Equal(["Кино", "Рекорды"], _bank.Topics.Select(t => t.Name));
        Assert.Equal(["Answer/answer.bmp"], Stored(InBank("T1").MultimediaId));

        // The next one goes there as to any topic of the bank.
        await SelectAsync(two.Id);
        Edit.Topic = Edit.Topics.Single(t => t.Name == "Рекорды");
        await SaveAsync();
        Assert.Equal(["T1", "T2"], _bank.Topics.Single(t => t.Name == "Рекорды").Questions.Select(q => q.Text));
    }

    [Fact]
    public async Task A_question_of_the_bank_can_go_to_a_new_topic_and_back()
    {
        var question = _bank.Topics[0].Questions[0];
        await SelectAsync(question.Id);

        Edit.Topic = QuestionEditViewModel.WantsNewTopic;
        Edit.NewTopicName = "Рекорды";
        Edit.CancelCommand.Execute(null);
        Assert.Equal(("Кино", false, 0), (Edit.Topic!.Name, Edit.IsTopicNew, Edit.DraftCount));
        Assert.Equal(["Кино"], _questions.Topics.Select(t => t.Name));

        Edit.Topic = QuestionEditViewModel.WantsNewTopic;
        Edit.NewTopicName = "Рекорды";
        await SaveAsync();
        Assert.Equal("Рекорды", _bank.Topics.Single(t => t.Questions.Any(q => q.Id == question.Id)).Name);
        Assert.True(_questions.Topics.Single(t => t.Name == "Рекорды").IsExpanded);
        Assert.Equal(question.Id, _questions.Selected!.Question.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_topic_the_bank_has_is_not_made_again(bool isThereBefore)
    {
        if (isThereBefore) _bank.Topic("ГИННЕСС");
        await _questions.OpenAsync();
        var draft = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness)));
        Assert.Equal(isThereBefore, draft.TopicId > 0);
        await DraftAsync("draft_question", Question("T2", 2, ("topicId", draft.TopicId)));
        if (!isThereBefore)
        {
            _bank.Topic("ГИННЕСС"); // an import meanwhile
            await _questions.OpenAsync();
        }

        await SelectAsync(draft.Id);
        if (!isThereBefore) Assert.Contains("уже есть в базе", Edit.NewTopicRemark);
        await SaveAsync();

        Assert.Equal(["Кино", "ГИННЕСС"], _bank.Topics.Select(t => t.Name));
        Assert.Empty(_bank.NewTopics);
        Assert.Equal(["T1", "T2"], _questions.Topics.Single(t => t.Name == "ГИННЕСС").Questions.Select(q => q.Question.Text));
    }

    [Fact]
    public async Task The_user_names_the_new_topic()
    {
        var draft = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness)));
        await SelectAsync(draft.Id);

        Edit.NewTopicName = "";
        Assert.False(Edit.SaveCommand.CanExecute(null));
        Edit.NewTopicName = new string('x', 51);
        Assert.Contains("длиннее", Edit.Problems);
        Edit.NewTopicName = "Рекорды";

        Assert.Equal(("Рекорды", "Рекорды · 100"), (_questions.Topics[0].Name, Card.Title));
        Assert.Equal(draft.Id, _questions.Selected!.Question.Id);
        Assert.Equal("Рекорды — новая", Edit.Topic!.Name);
        Assert.Equal(draft.TopicId, (await DraftAsync("draft_question", Question("T2", 2, ("newTopic", Guinness)))).TopicId); // it asks by the name it knows
        await SaveAsync();
        Assert.Equal(["Кино", "Рекорды"], _bank.Topics.Select(t => t.Name));
    }

    [Fact]
    public async Task The_user_adds_to_a_new_topic_and_changes_its_files()
    {
        var draft = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness), ("files", Files(("Answer", _store.Source("a.bmp"))))));
        await SelectAsync(draft.Id);

        await Card.AnswerPlace.DropAsync([_store.Source("better.mp3")]);
        await Card.Loading;
        Assert.Equal("answer.mp3", Assert.Single(Card.AnswerPlace.Shown).Name);
        Assert.False(Edit.IsFromAgent(draft.Id)); // theirs now
        await Card.AnswerPlace.RemoveCommand.ExecuteAsync(Card.AnswerPlace.Shown[0]);
        await Card.Loading;
        Assert.Empty(Card.AnswerPlace.Shown);

        // A question of one's own can have its files before it is saved too.
        _questions.NewQuestionCommand.Execute(_questions.Topics[0]);
        (Edit.Text, Edit.Answer) = ("Моё", "О");
        Edit.Type = Edit.Types.Single(t => t.Value == QuestionType.Picture);
        await Card.QuestionPlace.DropAsync([_store.Source("own.bmp")]);
        await Card.Loading;
        Assert.Equal("question.bmp", Assert.Single(Card.QuestionPlace.Shown).Name);
        Assert.Empty(_store.GetMultimedias());
        await SaveAsync();

        Assert.Null(_errors.Text);
        Assert.Equal(["Question/question.bmp"], Stored(InBank("Моё").MultimediaId));
        await SelectAsync(draft.Id);
        await SaveAsync();
        Assert.Null(InBank("T1").MultimediaId);
    }

    [Fact]
    public async Task A_change_brings_a_file_for_one_place_and_leaves_the_other()
    {
        var folder = _store.Folder("Question/question.bmp", "Answer/answer.bmp");
        _bank.Topic("Море", questions: _bank.Question("P", 1, QuestionType.Picture, folder, answer: "A"));
        await _questions.OpenAsync();
        var id = InBank("P").Id;
        var version = JsonDocument.Parse(await AskAsync("find_questions", false, ("text", "P"), ("topicId", InBank("P").TopicId))).RootElement.GetProperty("questions")[0].GetProperty("version").GetString();
        await SelectAsync(id);
        Assert.True(Card.HasBankFiles);

        // The question is open and untouched: its card shows what is proposed.
        var draft = await DraftAsync("draft_change", ("id", id), ("version", version), ("files", Files(("Answer", _store.Source("new.mp3")))));
        await Card.Loading;
        Assert.Equal(["Question/question.bmp", "Answer/answer.mp3"], draft.Files);
        Assert.Equal(("question.bmp", "answer.mp3"), (Card.QuestionPlace.Shown[0].Name, Card.AnswerPlace.Shown[0].Name));
        Assert.EndsWith("в базе другие файлы", Edit.Remark);
        Assert.Equal((true, false), (Card.HasDraftFiles, Card.OpenFolderCommand.CanExecute(null)));
        Assert.Equal(folder, InBank("P").MultimediaId);

        Edit.CancelCommand.Execute(null);
        await Card.Loading;
        Assert.Equal("answer.bmp", Card.AnswerPlace.Shown[0].Name); // those of the bank again

        await SelectAsync(InBank("Q1").Id);
        await DraftAsync("draft_change", ("id", id), ("version", version), ("files", Files(("Answer", _store.Source("new.mp3")))));
        await DraftAsync("draft_change", ("id", id), ("version", version), ("text", "P лучше")); // the files stay with the draft
        await SelectAsync(id);
        await SaveAsync();

        Assert.Null(_errors.Text);
        Assert.NotEqual(folder, InBank("P лучше").MultimediaId);
        Assert.Equal(["Question/question.bmp", "Answer/answer.mp3"], Stored(InBank("P лучше").MultimediaId));
        Assert.Equal(["Question/question.bmp", "Answer/answer.bmp"], Stored(folder)); // a game may be playing from it
        Assert.Equal("answer.mp3", Card.AnswerPlace.Shown[0].Name);
        Assert.Equal(InBank("P лучше").MultimediaId, Card.Question!.MultimediaId);
    }

    [Fact]
    public async Task A_file_that_is_being_copied_is_not_lost_by_a_save()
    {
        var draft = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness), ("files", Files(("Answer", _store.Source("a.bmp"))))));
        await SelectAsync(draft.Id);
        var gate = new TaskCompletionSource<string>();
        var drop = Card.ChangeAsync(async (media, id) => await media.WithFilesAsync(QuestionType.Text, id, MultimediaForEnum.Answer, [await gate.Task]));

        Assert.False(Edit.SaveCommand.CanExecute(null));
        await Edit.SaveCommand.ExecuteAsync(null); // as by a confirmation that was open
        Assert.Contains("копируются", _errors.Text);
        await SelectAsync(InBank("Q1").Id);
        Assert.Contains("меняет пользователь", await AskAsync("draft_change", true, ("id", draft.Id), ("files", Files(("Answer", _store.Source("agent.bmp"))))));
        gate.SetResult(_store.Source("mine.mp3"));
        await drop;

        await SelectAsync(draft.Id);
        await SaveAsync();
        Assert.Equal(["Answer/answer.mp3"], Stored(InBank("T1").MultimediaId));
    }

    [Fact]
    public async Task What_is_being_saved_cannot_be_thrown_away_and_what_is_typed_meanwhile_stays_with_it()
    {
        var draft = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness), ("files", Files(("Answer", _store.Source("a.bmp"))))));
        await SelectAsync(draft.Id);
        var (written, read) = (new TaskCompletionSource(), new TaskCompletionSource());
        _bank.CreateWaits = written.Task;
        var save = Edit.SaveCommand.ExecuteAsync(null);
        Assert.False(Edit.CancelCommand.CanExecute(null));
        _bank.BankWaits = read.Task; // for the new topic the bank is read again
        written.SetResult();
        await UntilAsync(() => _bank.Topics.Count == 2);

        Edit.Text = "T1 и ещё"; // the card still has the new question
        read.SetResult();
        await save;
        await Card.Loading;

        Assert.Equal(("T1 и ещё", true, false), (Edit.Text, Edit.IsDirty, Edit.IsNew));
        Assert.Equal((1, "T1"), (Edit.DraftCount, InBank("T1").Text));
        await SaveAsync();
        Assert.Equal("T1 и ещё", Assert.Single(_bank.Topics.Single(t => t.Name == "Гиннесс").Questions).Text);
        Assert.Equal(["Answer/answer.bmp"], Stored(InBank("T1 и ещё").MultimediaId));
    }

    [Fact]
    public async Task Files_the_bank_got_meanwhile_are_not_replaced_unnoticed()
    {
        _bank.Topic("Море", questions: _bank.Question("P", 1, QuestionType.Picture, answer: "A"));
        await _questions.OpenAsync();
        var (id, version) = (InBank("P").Id, Shared.Rules.QuestionKey.Fingerprint(QuestionType.Picture, QuestionDifficulty.Level1, "P", "A"));
        await DraftAsync("draft_change", ("id", id), ("version", version), ("files", Files(("Answer", _store.Source("a.mp3")))));
        await _bank.SetQuestionMultimediaIdAsync(id, _store.Folder("Question/question.bmp")); // an import
        await _questions.OpenAsync();

        await SelectAsync(id);
        Assert.Contains("изменился уже после", Edit.Remark);

        await SelectAsync(InBank("Q1").Id);
        var again = await DraftAsync("draft_change", ("id", id), ("version", version), ("files", Files(("Answer", _store.Source("a.mp3")))));
        Assert.Equal(["Question/question.bmp", "Answer/answer.mp3"], again.Files); // begun anew on what the bank has
    }

    [Fact]
    public async Task The_list_of_free_folders_is_not_for_a_draft()
    {
        var folder = _store.Folder("Answer/answer.bmp");
        _bank.Topic("Море", questions: _bank.Question("P", 1, media: folder, answer: "A"));
        await _questions.OpenAsync();
        var id = InBank("P").Id;
        await SelectAsync(id);
        _store.Folder("Answer/free.bmp");
        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)Card.ShowFreeFoldersCommand).ExecuteAsync(null);
        Card.SelectedFolder = Card.FreeFolders[0];
        Assert.True(Card.TakeFolderCommand.CanExecute(null));

        await DraftAsync("draft_change", ("id", id), ("version", Shared.Rules.QuestionKey.Fingerprint(QuestionType.Text, QuestionDifficulty.Level1, "P", "A")), ("files", Files(("Answer", _store.Source("a.mp3")))));

        Assert.False(Card.AreFreeFoldersOpen);
        Assert.False(Card.TakeFolderCommand.CanExecute(null));
    }

    [Fact]
    public async Task Lost_files_of_a_draft_do_not_take_those_of_the_question_away()
    {
        var folder = _store.Folder("Answer/answer.bmp");
        _bank.Topic("Море", questions: _bank.Question("P", 1, media: folder, answer: "A"));
        await _questions.OpenAsync();
        var id = InBank("P").Id;
        await DraftAsync("draft_change", ("id", id), ("version", Shared.Rules.QuestionKey.Fingerprint(QuestionType.Text, QuestionDifficulty.Level1, "P", "A")), ("files", Files(("Answer", _store.Source("a.mp3")))));
        await SelectAsync(id);
        await UntilAsync(() => DraftFolders == 1); // what the copying needed is deleted beside the work
        foreach (var draft in Directory.GetDirectories(_drafts.Folder)) Directory.Delete(draft, recursive: true); // somebody cleaned the temporary files

        await SaveAsync();

        Assert.Contains("пропали", _errors.Text);
        Assert.Equal(folder, InBank("P").MultimediaId);
        Assert.True(Edit.IsDirty);
    }

    [Fact]
    public async Task A_folder_that_is_open_for_editing_is_not_read_for_a_draft()
    {
        var folder = _store.Folder("Answer/answer.bmp");
        _bank.Topic("Море", questions: _bank.Question("P", 1, media: folder, answer: "A"));
        await _questions.OpenAsync();
        _drafts.IsOpened = id => id == folder; // with S3, by the card

        Assert.Contains("открыта у пользователя", await AskAsync("draft_change", true, ("id", InBank("P").Id),
            ("version", Shared.Rules.QuestionKey.Fingerprint(QuestionType.Text, QuestionDifficulty.Level1, "P", "A")), ("files", Files(("Answer", _store.Source("a.mp3"))))));
    }

    [Fact]
    public async Task A_save_that_was_declined_leaves_the_new_topic_to_be_renamed()
    {
        var draft = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness)));
        _bank.Topic("Гиннесс"); // an import meanwhile
        await _questions.OpenAsync();
        await SelectAsync(draft.Id);
        _bank.CreateWaits = Task.FromException(new IOException("no database"));
        await SaveAsync();
        _bank.CreateWaits = Task.CompletedTask;

        foreach (var name in new[] { "Гиннесс 2", "Гиннесс 20", "Рекорды" }) Edit.NewTopicName = name;
        Assert.Equal(("", "Рекорды — новая"), (Edit.Problems, Edit.Topic!.Name));
        await SaveAsync();

        Assert.Equal(["Кино", "Гиннесс", "Рекорды"], _bank.Topics.Select(t => t.Name));
    }

    [Fact]
    public async Task A_topic_nobody_wrote_for_is_proposed_anew_with_its_own_rounds()
    {
        await AskAsync("draft_question", true, Question("T1", 6, ("newTopic", Guinness))); // a wrong level
        var draft = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", new { name = "Гиннесс", lang = "ru", rounds = new[] { 1 } })));
        await SelectAsync(draft.Id);
        Assert.EndsWith("Только для раундов 1", Edit.NewTopicRemark);
        await SaveAsync();
        var stored = _bank.Topics.Single(t => t.Name == "Гиннесс");
        Assert.Equal(TopicRounds.First, stored.Rounds);

        _bank.Topics.RemoveAll(t => t.Id == stored.Id); // deleted again
        await _questions.OpenAsync();
        Assert.True((await DraftAsync("draft_question", Question("T2", 1, ("newTopic", Guinness)))).TopicId < 0);
    }

    [Fact]
    public async Task Files_of_a_question_that_was_stored_after_all_are_kept()
    {
        var draft = await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness), ("files", Files(("Answer", _store.Source("a.bmp"))))));
        await SelectAsync(draft.Id);
        _bank.FailsAfterWriting = new IOException("the connection broke");

        await SaveAsync();

        Assert.Contains("connection", _errors.Text);
        Assert.Equal(["Answer/answer.bmp"], Stored(InBank("T1").MultimediaId));
    }

    [Fact]
    public async Task A_file_the_game_could_not_show_is_refused_by_its_name_only()
    {
        var topic = _bank.Topics[0].Id;
        var (picture, sound, empty) = (_store.Source("p.bmp"), _store.Source("s.mp3"), Path.Combine(_store.Root, "empty.jpg"));
        File.WriteAllBytes(empty, []);

        var refusals = new List<string>();
        foreach (var (place, path) in new[]
                 {
                     ("Answer", @"\\server\share\a.jpg"), ("Answer", @"\\?\C:\a.jpg"), ("Answer", "//server/share/a.jpg"), ("Answer", "a.jpg"), ("Answer", @"C:a.jpg"), ("Answer", ""),
                     ("Answer", Path.Combine(_store.Root, "missing.jpg")), ("Answer", _store.Source("secrets.txt")), ("Answer", empty), ("Question", picture),
                 })
            refusals.Add(await AskAsync("draft_question", true, Question("T", 1, ("topicId", topic), ("files", Files((place, path))))));
        refusals.Add(await AskAsync("draft_question", true, ("type", "Musical"), ("level", 1), ("text", "T"), ("answer", "A"), ("topicId", topic), ("files", Files(("Question", picture)))));
        refusals.Add(await AskAsync("draft_question", true, Question("T", 1, ("topicId", topic), ("files", Files(("Answer", picture), ("Answer", sound))))));

        Assert.All(refusals.Take(6), r => Assert.Contains("полный путь", r));
        Assert.All(refusals, r => Assert.DoesNotContain(_store.Root, r, StringComparison.OrdinalIgnoreCase));
        Assert.All(refusals, r => Assert.DoesNotContain("An error occurred invoking 'draft_question'.", r)); // each says why
        Assert.Equal(0, Edit.DraftCount);
        await UntilAsync(() => DraftFolders == 0);
    }

    [Fact]
    public async Task A_topic_is_named_once_and_one_way()
    {
        Assert.Contains("одно из двух", await AskAsync("draft_question", true, Question("T", 1)));
        Assert.Contains("одно из двух", await AskAsync("draft_question", true, Question("T", 1, ("topicId", _bank.Topics[0].Id), ("newTopic", Guinness))));
        Assert.Contains("раундов", await AskAsync("draft_question", true, Question("T", 1, ("newTopic", new { name = "X", lang = "ru", rounds = new[] { 1, 3 } }))));
        Assert.Contains("ru, en", await AskAsync("draft_question", true, Question("T", 1, ("newTopic", new { name = "X", lang = "de" }))));
        Assert.Contains("нет имени", await AskAsync("draft_question", true, Question("T", 1, ("newTopic", new { name = " ", lang = "ru" }))));
        Assert.Contains("финала нет цены", await AskAsync("draft_question", true, Question("T", 1, ("newTopic", new { name = "X", lang = "ru", isFinal = true }))));
        Assert.Equal("Кино", Assert.Single(_questions.Topics).Name);
    }

    [Fact]
    public async Task The_folder_of_drafts_goes_with_the_program_and_one_left_behind_with_the_next()
    {
        var parent = Path.Combine(_store.Root, "drafts");
        await DraftAsync("draft_question", Question("T1", 1, ("newTopic", Guinness), ("files", Files(("Answer", _store.Source("a.bmp"))))));
        var left = Directory.CreateDirectory(Path.Combine(parent, "left", "x")).Parent!;
        foreach (var folder in new[] { left.FullName, _drafts.Folder }) Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddHours(-1));

        new DraftMedia(_store, parent).Sweep(); // another copy of the program starts

        Assert.False(left.Exists && Directory.Exists(left.FullName));
        Assert.Equal(1, DraftFolders); // that of the running one is in use
        _drafts.Dispose();
        Assert.False(Directory.Exists(_drafts.Folder));
    }
}
