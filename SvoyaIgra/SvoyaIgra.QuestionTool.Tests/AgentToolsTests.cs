using System.Text.Json;
using System.Windows.Threading;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using SvoyaIgra.Agents;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Constants;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>The commands as an agent calls them: through the server, on a bank in memory.</summary>
public sealed class AgentToolsTests : IAsyncLifetime
{
    private const string Header = "Round;TopicNo;Topic;QuestionDifficulty;QuestionType;Question;Answer;MultimediaId\r\n";
    private readonly FakeBank _bank = new();
    private readonly FakeStore _store = new();
    private readonly ErrorStripViewModel _errors = new();
    private readonly BankState _state;
    private readonly DraftMedia _drafts;
    private readonly QuestionCardViewModel _card;
    private readonly AgentServer _server;
    private McpClient _agent = null!;

    public AgentToolsTests()
    {
        _state = new BankState(_bank, _bank, _store, _errors);
        _drafts = new DraftMedia(_store);
        _card = _bank.Card(_state, _store, _errors, drafts: _drafts);
        _server = new AgentServer(new AgentBank(_state, _card.Edit, new SetImporter(_bank, _store), _drafts, new SameThread()), _ => { });
    }

    public async ValueTask InitializeAsync()
    {
        await _server.StartAsync(new AgentServerOptions(0, "key"));
        _agent = await AgentServerTests.ConnectAsync(_server, "key");
    }

    public async ValueTask DisposeAsync()
    {
        await _agent.DisposeAsync();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task The_overview_names_the_levels_a_topic_lacks()
    {
        _bank.Topic("Кино", questions: _bank.Levels("Кино", 1, 2, 4));
        _bank.Topic("Море", questions: _bank.Levels("Море", 1, 2, 3, 4, 5));
        _bank.Topic("Cinema", "en");
        _bank.Topic("Финал", kind: TopicDifficulty.Final, questions: _bank.Question("Вопрос финала", 6));
        _bank.Topics[1] = _bank.Topics[1] with { Rounds = TopicRounds.SecondOrThird };

        var all = await Call("bank_overview");
        Assert.Equal(["Кино", "Море", "Cinema", "Финал"], all.EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        Assert.Equal([3, 5], Numbers(all[0].GetProperty("missingLevels")));
        Assert.Empty(Numbers(all[0].GetProperty("rounds")));
        Assert.Equal([2, 3], Numbers(all[1].GetProperty("rounds")));
        Assert.Equal("Final", all[3].GetProperty("kind").GetString());
        Assert.Empty(Numbers(all[3].GetProperty("missingLevels")));

        var incomplete = await Call("bank_overview", ("lang", "ru"), ("onlyIncomplete", true));
        Assert.Equal("Кино", Assert.Single(incomplete.EnumerateArray()).GetProperty("name").GetString());
        Assert.Contains("ru, en", await Refused("bank_overview", ("lang", "kz")));
    }

    [Fact]
    public async Task Questions_are_found_whatever_the_case_page_by_page()
    {
        var kino = _bank.Topic("Кино", questions: Enumerable.Range(1, 51).Select(i => _bank.Question($"Кто снял фильм {i}?", 1)).ToArray());
        _bank.Topic("Море", questions: _bank.Question("Самое солёное?", 2, answer: "Мёртвое"));

        var first = await Call("find_questions", ("text", "ФИЛЬМ"));
        Assert.Equal((51, 50), (first.GetProperty("total").GetInt32(), Rows(first).Count));
        Assert.Equal("Кто снял фильм 51?", Assert.Single(Rows(await Call("find_questions", ("text", "фильм"), ("offset", 50)))).GetProperty("text").GetString());

        var row = Assert.Single(Rows(await Call("find_questions", ("text", "мёртв"))));
        Assert.Equal(("Море", "Text", 2), (row.GetProperty("topic").GetString(), row.GetProperty("type").GetString(), row.GetProperty("level").GetInt32()));
        Assert.Equal(QuestionKey.Fingerprint(QuestionType.Text, QuestionDifficulty.Level2, "Самое солёное?", "Мёртвое"), row.GetProperty("version").GetString());

        Assert.Equal(51, (await Call("find_questions", ("topicId", kino.Id))).GetProperty("total").GetInt32());
        Assert.Contains("нет в базе", await Refused("find_questions", ("topicId", 5)));
    }

    [Fact]
    public async Task What_lacks_media_is_not_said_before_it_is_known()
    {
        var gate = new TaskCompletionSource();
        _store.Waits = gate.Task;
        _bank.Topic("Кино", questions: [_bank.Question("Без файла", 1, QuestionType.Picture, Guid.NewGuid().ToString()), _bank.Question("Текст", 2)]);

        Assert.Equal(JsonValueKind.Null, Rows(await Call("find_questions"))[0].GetProperty("lacksMedia").ValueKind);
        Assert.Contains("проверяются", await Refused("find_questions", ("onlyWithoutMedia", true)));

        gate.SetResult();
        await _state.MediaCheck;
        Assert.Equal("Без файла", Assert.Single(Rows(await Call("find_questions", ("onlyWithoutMedia", true)))).GetProperty("text").GetString());
    }

    [Fact]
    public async Task Played_questions_are_counted_and_left_out()
    {
        var topic = _bank.Topic("Кино", questions: _bank.Levels("Кино", 1, 2));
        _bank.Game("Первая", isFinished: true, (topic.Questions[0], true), (topic.Questions[1], false));
        _bank.Game("Вторая", isFinished: true, (topic.Questions[0], true));

        Assert.Equal([2, 0], Rows(await Call("find_questions")).Select(q => q.GetProperty("timesPlayed").GetInt32()));
        Assert.Equal("Кино 2", Assert.Single(Rows(await Call("find_questions", ("onlyNeverPlayed", true)))).GetProperty("text").GetString());
    }

    [Fact]
    public async Task A_question_is_checked_by_the_rules_of_the_editor()
    {
        var round = _bank.Topic("Кино", questions: [_bank.Question("Кто снял «Сталкера»?", 1, answer: "Тарковский"), _bank.Question("Автор «Соляриса» в кино", 2, answer: "Андрей Тарковский")]);
        var final = _bank.Topic("Финал", kind: TopicDifficulty.Final);

        Assert.Equal(["нет ответа", "в раунде цена от 100 до 500"], Texts((await Check(round.Id, "Text", 6, "Вопрос", " ")).GetProperty("problems")));
        Assert.Equal(["у вопроса финала нет цены"], Texts((await Check(final.Id, "Text", 5, "Вопрос", "Ответ")).GetProperty("problems")));
        Assert.Contains("вариантов 2", Texts((await Check(round.Id, "Choice", 3, "Река?\nA) Нил\nB) Обь", "Нил")).GetProperty("problems")).Single());

        var again = await Check(round.Id, "Text", 3, "кто  снял «сталкера»?", "ТАРКОВСКИЙ");
        Assert.Empty(Texts(again.GetProperty("problems"))); // a hint only
        Assert.Equal("same question", Assert.Single(again.GetProperty("alike").EnumerateArray()).GetProperty("why").GetString());

        var sameAnswer = await Check(round.Id, "Text", 3, "Режиссёр «Зеркала»", "Тарковский");
        Assert.Equal("same answer", Assert.Single(sameAnswer.GetProperty("alike").EnumerateArray()).GetProperty("why").GetString());

        // A new text of a question is not like the question itself.
        Assert.Empty((await Check(round.Id, "Text", 1, "Кто снял «Сталкера»?", "Тарковский", round.Questions[0].Id)).GetProperty("alike").EnumerateArray());
    }

    [Fact]
    public async Task A_set_is_checked_as_the_import_would_and_nothing_is_written()
    {
        _bank.Topic("Кино", questions: _bank.Question("Кто?", 1, answer: "Он"));

        var good = await Call("check_set", ("csv", Header + "1;1;Кино;1;Text;Кто?;Он;\r\n1;1;Кино;2;Text;Что?;Это;\r\n"), ("lang", "ru"));
        Assert.Equal((true, 1, 1), (good.GetProperty("canImport").GetBoolean(), good.GetProperty("new").GetInt32(), good.GetProperty("existing").GetInt32()));

        var bad = await Call("check_set", ("csv", Header + "1;1;Кино;2;Text;Что?;Это;\r\n1;1;Кино;9;Text;Где?;Там;\r\n"), ("lang", "ru"));
        Assert.False(bad.GetProperty("canImport").GetBoolean());
        Assert.Equal(3, bad.GetProperty("problems").EnumerateArray().First(p => p.GetProperty("isError").GetBoolean()).GetProperty("line").GetInt32());

        Assert.Empty(_bank.Imports);
    }

    [Fact]
    public async Task A_new_question_is_a_draft_until_the_user_saves_it()
    {
        var topic = _bank.Topic("Кино", questions: _bank.Levels("Кино", 1));

        var draft = await Call("draft_question", ("topicId", topic.Id), ("type", "Text"), ("level", 2), ("text", " Кто? "), ("answer", "Он"));
        var id = draft.GetProperty("id").GetInt32();
        Assert.True(id < 0);
        Assert.Equal(("Кино", "Кто?"), (draft.GetProperty("topic").GetString(), draft.GetProperty("text").GetString()));
        Assert.Single(_bank.Topics[0].Questions);

        await Call("draft_change", ("id", id), ("answer", "Она"));
        Assert.Equal("Она", Assert.Single((await Call("list_drafts")).EnumerateArray()).GetProperty("answer").GetString());

        await _card.ShowAsync(_card.Edit.AgentDrafts.Single());
        await _card.Edit.SaveCommand.ExecuteAsync(null);

        Assert.Null(_errors.Text);
        Assert.Equal(("Кто?", "Она", QuestionDifficulty.Level2), _bank.Topics[0].Questions.Select(q => (q.Text, q.Answer, q.Difficulty)).Last());
        Assert.Empty((await Call("list_drafts")).EnumerateArray());
        Assert.Contains("сохранили или отменили", await Refused("draft_change", ("id", id), ("answer", "Оно")));
    }

    [Fact]
    public async Task Agents_that_come_at_once_wait_for_one_reading_on_the_thread_of_the_window()
    {
        var gate = new TaskCompletionSource();
        _bank.BankWaits = gate.Task;
        _bank.Topic("Кино");
        var threads = new System.Collections.Concurrent.ConcurrentBag<int>();
        _bank.Asked = () => threads.Add(Environment.CurrentManagedThreadId);
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var window = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        window.Start();
        ready.Wait();
        var agents = new AgentBank(_state, _card.Edit, new SetImporter(_bank, _store), _drafts, new UiThread(dispatcher!));

        var asked = Enumerable.Range(0, 5).Select(_ => Task.Run(() => agents.GetTopicsAsync(null, false))).ToArray();
        await Task.Delay(300);
        Assert.DoesNotContain(asked, a => a.IsCompleted); // all of them wait
        gate.SetResult();

        Assert.All(await Task.WhenAll(asked).WaitAsync(TimeSpan.FromSeconds(5)), topics => Assert.Single(topics));
        Assert.Equal(window.ManagedThreadId, Assert.Single(threads));
        dispatcher!.InvokeShutdown();
    }

    [Fact]
    public async Task A_change_needs_the_version_the_agent_has_read()
    {
        var topic = _bank.Topic("Кино", questions: _bank.Question("Кто?", 1, answer: "Он"));
        var id = topic.Questions[0].Id;
        var version = Rows(await Call("find_questions"))[0].GetProperty("version").GetString();

        Assert.Contains("version", await Refused("draft_change", ("id", id), ("text", "Кто это?")));
        Assert.Contains("изменился", await Refused("draft_change", ("id", id), ("version", "00000000"), ("text", "Кто это?")));
        Assert.Contains("уже такой", await Refused("draft_change", ("id", id), ("version", version), ("text", "Кто?")));
        Assert.Contains("нет ответа", await Refused("draft_change", ("id", id), ("version", version), ("answer", "")));
        Assert.Contains("в раунде цена", await Refused("draft_change", ("id", id), ("version", version), ("level", 6)));

        var draft = await Call("draft_change", ("id", id), ("version", version), ("text", "Кто это?"));
        Assert.Equal((id, "Кто это?", "Он"), (draft.GetProperty("id").GetInt32(), draft.GetProperty("text").GetString(), draft.GetProperty("answer").GetString()));
        Assert.Equal("Кто?", _bank.Topics[0].Questions[0].Text);
        Assert.True(Rows(await Call("find_questions"))[0].GetProperty("hasDraft").GetBoolean());
    }

    [Fact]
    public async Task What_could_not_be_saved_is_not_taken()
    {
        var round = _bank.Topic("Кино", questions: _bank.Levels("Кино", 1));
        var final = _bank.Topic("Финал", kind: TopicDifficulty.Final);

        Assert.Contains("нет ответа", await Refused("draft_question", ("topicId", round.Id), ("type", "Text"), ("level", 1), ("text", "Кто?"), ("answer", " ")));
        Assert.Contains("у вопроса финала", await Refused("draft_question", ("topicId", final.Id), ("type", "Text"), ("level", 3), ("text", "Кто?"), ("answer", "Он")));
        Assert.Contains("вариантов 0", await Refused("draft_question", ("topicId", round.Id), ("type", "Choice"), ("level", 1), ("text", "Кто?"), ("answer", "Он")));
        Assert.Contains("нет в базе", await Refused("draft_question", ("topicId", 5), ("type", "Text"), ("level", 1), ("text", "Кто?"), ("answer", "Он")));
        Assert.Equal(0, _card.Edit.DraftCount);
    }

    [Fact]
    public async Task No_name_of_a_person_and_no_note_leaves_the_program()
    {
        var topic = _bank.Topic("Кино", questions: [_bank.Question("Кто?", 1, author: "Приметный Автор"), _bank.Question("Что?", 2, author: "Приметный Автор")]);
        var game = _bank.Game("Приметная игра", isFinished: false, (topic.Questions[0], true));
        _bank.Remark(game, topic.Questions[0], "Приметная заметка");

        var said = new List<string>
        {
            await Text("bank_overview"), await Text("find_questions"),
            await Text("check_question", ("topicId", topic.Id), ("type", "Text"), ("level", 1), ("text", "Кто?"), ("answer", "Кто? answer")),
            await Text("check_set", ("csv", Header + "1;1;Кино;1;Text;Кто?;Кто? answer;\r\n"), ("lang", "ru")),
            await Text("draft_question", ("topicId", topic.Id), ("type", "Text"), ("level", 3), ("text", "Где?"), ("answer", "Там")), await Text("list_drafts"),
        };

        foreach (var secret in new[] { "Примет", "Ведущий", "Игрок" }) Assert.All(said, s => Assert.DoesNotContain(secret, s, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_agent_is_told_the_rules_as_they_are()
    {
        var told = _agent.ServerInstructions!;

        foreach (var type in Enum.GetNames<QuestionType>()) Assert.Contains(type, told);
        Assert.Contains($"levels 1-{BoardRules.LevelsCount}", told);
        Assert.Contains("1, 2, 3, 12, 23", told);
        Assert.Contains($"at most {DbConstants.StringLength}", told);
        Assert.Contains("Picture, PictureSeries, Musical, Video need a file", told);

        var tools = await _agent.ListToolsAsync();
        Assert.All(tools, t => Assert.False(string.IsNullOrWhiteSpace(t.Description)));
        foreach (var tool in tools.Where(t => t.Name is "check_question" or "draft_question" or "draft_change"))
        {
            var arguments = tool.JsonSchema.GetProperty("properties");
            var type = arguments.GetProperty("type").GetProperty("description").GetString()!;
            Assert.All(Enum.GetNames<QuestionType>(), name => Assert.Contains(name, type));
            Assert.Equal($"1-{BoardRules.LevelsCount} in a round topic, {BoardRules.FinalLevel} in a final topic", arguments.GetProperty("level").GetProperty("description").GetString());
        }
    }

    private async Task<string> Text(string tool, params (string Name, object? Value)[] arguments)
    {
        var result = await _agent.CallToolAsync(tool, arguments.ToDictionary(a => a.Name, a => a.Value));
        Assert.False(result.IsError == true, AgentServerTests.TextOf(result));
        return AgentServerTests.TextOf(result);
    }

    private async Task<JsonElement> Call(string tool, params (string Name, object? Value)[] arguments) => JsonDocument.Parse(await Text(tool, arguments)).RootElement;

    private async Task<string> Refused(string tool, params (string Name, object? Value)[] arguments)
    {
        var result = await _agent.CallToolAsync(tool, arguments.ToDictionary(a => a.Name, a => a.Value));
        Assert.True(result.IsError);
        return AgentServerTests.TextOf(result);
    }

    private Task<JsonElement> Check(int topicId, string type, int level, string text, string answer, int? questionId = null) =>
        Call("check_question", ("topicId", topicId), ("type", type), ("level", level), ("text", text), ("answer", answer), ("questionId", questionId));

    private static List<JsonElement> Rows(JsonElement page) => page.GetProperty("questions").EnumerateArray().ToList();
    private static IEnumerable<int> Numbers(JsonElement list) => list.EnumerateArray().Select(n => n.GetInt32());
    private static IEnumerable<string> Texts(JsonElement list) => list.EnumerateArray().Select(n => n.GetString()!);
}

/// <summary>Without a window: one call after the other, wherever it comes from.</summary>
public sealed class SameThread : IUiThread
{
    private readonly SemaphoreSlim _one = new(1);

    public async Task<T> RunAsync<T>(Func<Task<T>> action)
    {
        await _one.WaitAsync();
        try { return await action(); }
        finally { _one.Release(); }
    }

    public void Post(Action action) => action();
}
