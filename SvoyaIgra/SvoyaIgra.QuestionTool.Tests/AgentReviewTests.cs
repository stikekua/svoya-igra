using System.Text.Json;
using System.Windows.Media.Imaging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using SvoyaIgra.Agents;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>Pages as the test says they are.</summary>
public sealed class FakeSources : ISourceChecker
{
    public HashSet<string> Without { get; } = [];
    public HashSet<string> Closed { get; } = [];
    public List<string> Opened { get; } = [];

    public Task<IReadOnlyList<Claim>> CheckAsync(IReadOnlyList<Claim> claims) => Task.FromResult<IReadOnlyList<Claim>>(claims.Select(c => c with
    {
        Sources = c.Sources.Select(s =>
        {
            Opened.Add(s.Url);
            return s with { Check = Without.Contains(s.Url) ? QuoteCheck.Missing : Closed.Contains(s.Url) ? QuoteCheck.Unreachable : QuoteCheck.Found };
        }).ToList(),
    }).ToList());
}

/// <summary>An agent looks at the questions of the bot, through the server.</summary>
public sealed class AgentReviewTests : IAsyncLifetime
{
    private const string A = "https://a.com/nile", B = "https://b.org/nile";
    private readonly FakeBank _bank = new();
    private readonly FakeSubmissions _bot = new();
    private readonly TempStore _store = new();
    private readonly FakeSources _sources = new();
    private readonly string _path;
    private readonly AdviceStore _advices;
    private readonly AgentServer _server;
    private readonly SubmissionReview _review;
    private readonly AgentBank _agentBank;
    private McpClient _agent = null!;

    public AgentReviewTests()
    {
        _path = Path.Combine(_store.Root, "advice", "advice.json");
        _advices = new AdviceStore(_path);
        var (errors, media) = (new ErrorStripViewModel(), new BotMedia(_store));
        var state = new BankState(_bank, _bank, _store, errors);
        var drafts = new DraftMedia(_store, Path.Combine(_store.Root, "drafts"));
        _review = new SubmissionReview(new SubmissionReader(_bot, media), media, state, _advices, _sources, new SameThread());
        _agentBank = new AgentBank(state, _bank.Card(state, _store, errors, drafts: drafts).Edit, new ImportCSV.Sets.SetImporter(_bank, _store), drafts, new SameThread());
        _server = new AgentServer(_agentBank, _ => { });
    }

    public async ValueTask InitializeAsync()
    {
        await _server.StartAsync(new AgentServerOptions(0, "key"), _review);
        _agent = await AgentServerTests.ConnectAsync(_server, "key");
    }

    public async ValueTask DisposeAsync()
    {
        await _agent.DisposeAsync();
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private async Task<string> AskAsync(string tool, bool isRefused, params (string Name, object? Value)[] arguments)
    {
        var result = await _agent.CallToolAsync(tool, arguments.ToDictionary(a => a.Name, a => a.Value));
        Assert.True(isRefused == (result.IsError == true), AgentServerTests.TextOf(result));
        return AgentServerTests.TextOf(result);
    }

    private async Task<JsonElement> CallAsync(string tool, params (string Name, object? Value)[] arguments) => JsonDocument.Parse(await AskAsync(tool, false, arguments)).RootElement;

    private static object Claimed(string kind = "Answer", string result = "Confirmed", params string[] urls) =>
        new { kind, text = $"{kind} claim", result, sources = urls.Select(u => new { url = u, quote = "the longest river of the world" }).ToArray() };

    private static readonly object[] Proved = [Claimed(urls: [A, B]), Claimed("OnlyAnswer")];

    private (string, object?)[] Advice(BotQuestion q, string verdict, object[] claims, string? note = null, object? correction = null, string? version = null) =>
        [("questionId", q.Id), ("version", version ?? SubmissionCheck.VersionOf(q)), ("verdict", verdict), ("claims", claims), ("note", note), ("forReviewer", verdict == "Unsure" ? note : null), ("correction", correction)];

    private BotQuestion Now(BotQuestion q) => _bot.Topics.SelectMany(t => t.Questions).Single(x => x.Id == q.Id);

    [Fact]
    public async Task Topics_that_wait_are_read_without_the_names_of_their_authors()
    {
        _bank.Topic("Реки", questions: _bank.Question("Самая длинная река?", answer: "Нил"));
        var asked = FakeSubmissions.Question("Длиннейшая река мира", 1, answer: "Нил", mark: QuestionMark.Fixed, note: "Уточните");
        var topic = _bot.Topic("Вода", TopicState.Submitted, asked, FakeSubmissions.Question("", 2, answer: "Море"), FakeSubmissions.Question("Q3", 2, mark: QuestionMark.Good));
        _bot.Set(topic, t => t with { StateNote = "Приметное замечание о теме" });
        _bot.Topic("Принятая", TopicState.Accepted, FakeSubmissions.Question("Q"));
        _bot.Topic("Возвращённая", TopicState.Returned, FakeSubmissions.Question("Q"));

        var listed = await AskAsync("list_submissions", false);
        var one = Assert.Single(JsonDocument.Parse(listed).RootElement.EnumerateArray());
        Assert.Equal(("Вода", "waiting", 3, 2), (one.GetProperty("name").GetString(), one.GetProperty("state").GetString(), one.GetProperty("questions").GetInt32(), one.GetProperty("toAdvise").GetInt32()));
        Assert.Equal([3, 4, 5], one.GetProperty("missingLevels").EnumerateArray().Select(l => l.GetInt32()));

        var read = await AskAsync("read_submission", false, ("topicId", topic.Id));
        var questions = JsonDocument.Parse(read).RootElement;
        Assert.Equal(("Fixed", "Уточните"), (questions[0].GetProperty("mark").GetString(), questions[0].GetProperty("earlierNote").GetString()));
        Assert.Contains("Реки", questions[0].GetProperty("alike")[0].GetString());
        Assert.Equal("нет вопроса", questions[1].GetProperty("problems")[0].GetString());

        Assert.All(new[] { listed, read }, said => Assert.DoesNotContain("Анна", said));
        Assert.All(new[] { listed, read }, said => Assert.DoesNotContain("777", said));
        Assert.All(new[] { listed, read }, said => Assert.DoesNotContain("Примет", said));
        Assert.Contains("не ждёт", await AskAsync("read_submission", true, ("topicId", _bot.Topics[1].Id)));
    }

    [Fact]
    public async Task A_proved_advice_is_kept_and_the_bot_hears_nothing()
    {
        var q = FakeSubmissions.Question("Самая длиная река?", 1, answer: "Нил");
        _bot.Topic("Вода", q);

        var taken = await CallAsync("advise_submission", Advice(q, "Good", Proved, correction: new { text = "Самая длинная река?" }));

        Assert.Equal("Good", taken.GetProperty("verdict").GetString());
        Assert.Equal("Found", taken.GetProperty("claims")[0].GetProperty("sources")[0].GetProperty("check").GetString());
        var advice = _advices.Of(q, SubmissionCheck.VersionOf(q))!;
        Assert.Equal((AdviceVerdict.Good, new Correction(QuestionType.Text, QuestionDifficulty.Level1, "Самая длинная река?", "Нил")), (advice.Verdict, advice.Correction));
        Assert.Equal(advice with { Claims = [] }, new AdviceStore(_path).Of(q, SubmissionCheck.VersionOf(q))! with { Claims = [] }); // also after a restart
        Assert.Equal(advice.Claims[0].Sources, new AdviceStore(_path).Of(q, SubmissionCheck.VersionOf(q))!.Claims[0].Sources);
        Assert.Empty(_bot.Marks);
        Assert.Empty(_bot.Moves);
        Assert.Equal(0, (await CallAsync("list_submissions"))[0].GetProperty("toAdvise").GetInt32());
    }

    [Fact]
    public async Task An_invented_source_makes_a_good_question_one_to_look_at()
    {
        var q = FakeSubmissions.Question("Река?", 1, answer: "Нил");
        _bot.Topic("Вода", q);
        _sources.Without.Add(B);

        var taken = await CallAsync("advise_submission", Advice(q, "Good", Proved));
        Assert.Equal(("Unsure", "Unclear", "Missing"), (taken.GetProperty("verdict").GetString(), taken.GetProperty("claims")[0].GetProperty("result").GetString(),
            taken.GetProperty("claims")[0].GetProperty("sources")[1].GetProperty("check").GetString()));

        // With a better source it is good after all.
        await CallAsync("advise_submission", Advice(q, "Good", [Claimed(urls: [A, "https://c.net/x"]), Claimed("OnlyAnswer")]));
        Assert.Equal(AdviceVerdict.Good, _advices.Of(q, SubmissionCheck.VersionOf(q))!.Verdict);
    }

    [Fact]
    public async Task Quotes_can_be_tried_without_an_advice()
    {
        _sources.Without.Add(B);

        var tried = await CallAsync("try_quotes", ("sources", new[] { new { url = A, quote = "one" }, new { url = B, quote = "two" } }));

        Assert.Equal(["Found", "Missing"], tried.EnumerateArray().Select(s => s.GetProperty("check").GetString()));
        Assert.Contains("https", await AskAsync("try_quotes", true, ("sources", new[] { new { url = "file:///c:/x", quote = "one" } })));
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public async Task What_is_not_proved_is_refused_before_a_page_is_opened()
    {
        var q = FakeSubmissions.Question("Река?", 1, answer: "Нил");
        _bot.Topic("Вода", q);

        Assert.Contains("разных сайтах", await AskAsync("advise_submission", true, Advice(q, "Good", [Claimed(urls: [A]), Claimed("OnlyAnswer")])));
        Assert.Contains("замечание", await AskAsync("advise_submission", true, Advice(q, "Fix", Proved)));
        Assert.Contains("https", await AskAsync("advise_submission", true, Advice(q, "Good", [Claimed(urls: ["http://localhost/x", B]), Claimed("OnlyAnswer")])));
        Assert.Contains("исправленный вопрос: нет ответа", await AskAsync("advise_submission", true, Advice(q, "Good", Proved, correction: new { answer = " " })));

        Assert.Empty(_sources.Opened);
        Assert.Null(_advices.Of(q, SubmissionCheck.VersionOf(q)));
    }

    [Fact]
    public async Task An_advice_is_for_the_question_as_it_was_read()
    {
        var q = FakeSubmissions.Question("Река?", 1, answer: "Нил");
        var topic = _bot.Topic("Вода", q);
        await CallAsync("advise_submission", Advice(q, "Good", Proved));

        _bot.Set(topic, t => t with { Questions = [q with { Text = "Другая река?" }] }); // its author changed it

        Assert.Contains("изменился", await AskAsync("advise_submission", true, Advice(q, "Good", Proved)));
        Assert.Null(_advices.Of(Now(q), SubmissionCheck.VersionOf(Now(q))));
        _advices.Sweep(await new SubmissionReader(_bot, new BotMedia(_store)).ReadAsync(null));
        Assert.Null(new AdviceStore(_path).Of(q, SubmissionCheck.VersionOf(q)));

        _bot.Set(topic, t => t with { Questions = [q with { Mark = QuestionMark.Good }] });
        Assert.Contains("уже отметил", await AskAsync("advise_submission", true, Advice(Now(q), "Good", Proved)));
        Assert.Contains("нет среди", await AskAsync("advise_submission", true, Advice(FakeSubmissions.Question("X"), "Good", Proved)));
    }

    [Fact]
    public async Task A_picture_is_seen_small_and_only_then_the_question_can_be_good()
    {
        var folder = _store.Folder("Question/question.bmp");
        var q = FakeSubmissions.Question("Что это?", 1, QuestionType.Picture, "Нил", media: folder);
        var film = FakeSubmissions.Question("Кто это?", 2, QuestionType.Text, "Он", answerMedia: folder); // a sound with the answer
        _bot.Topic("Вода", q, film);

        async Task<string[]> VersionsAsync() => (await CallAsync("read_submission", ("topicId", _bot.Topics[0].Id))).EnumerateArray().Select(x => x.GetProperty("version").GetString()!).ToArray();
        var versions = await VersionsAsync();
        Assert.Contains("файлы", await AskAsync("advise_submission", true, Advice(q, "Good", Proved, version: versions[0])));
        var seen = await _agent.CallToolAsync("see_submission_picture", new Dictionary<string, object?> { ["questionId"] = q.Id, ["place"] = "Question" });
        var picture = Assert.IsType<ImageContentBlock>(Assert.Single(seen.Content));
        Assert.Equal("image/jpeg", picture.MimeType);
        Assert.Equal(1, BitmapDecoder.Create(new MemoryStream(picture.DecodedData.ToArray()), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0].PixelWidth);
        await CallAsync("advise_submission", Advice(q, "Good", Proved, version: versions[0]));

        Assert.Contains("человек", await AskAsync("see_submission_picture", true, ("questionId", film.Id), ("place", "Answer")));
        Assert.Contains("файлы", await AskAsync("advise_submission", true, Advice(film, "Good", Proved, version: versions[1])));
        await CallAsync("advise_submission", Advice(film, "Unsure", Proved, "Звук не слышал", version: versions[1]));

        // Its author sends another picture: the bot stores it under the same name.
        File.SetLastWriteTimeUtc(_store.GetMultimediaPath(folder, MultimediaForEnum.Question, "question.bmp")!, DateTime.UtcNow.AddMinutes(1));
        Assert.Equal(2, (await CallAsync("list_submissions"))[0].GetProperty("toAdvise").GetInt32());
        Assert.Contains("изменился", await AskAsync("advise_submission", true, Advice(q, "Good", Proved, version: versions[0])));
        Assert.Contains("файлы", await AskAsync("advise_submission", true, Advice(q, "Good", Proved, version: (await VersionsAsync())[0])));
    }

    [Fact]
    public void Two_copies_of_the_program_keep_each_others_advices()
    {
        Advice Of(BotQuestion q) => new(q.Id, SubmissionCheck.VersionOf(q), AdviceVerdict.Good, "", "", null, [], DateTime.Now);
        var (one, two) = (FakeSubmissions.Question("Q1"), FakeSubmissions.Question("Q2"));
        var other = new AdviceStore(_path); // started before there was any
        _advices.Put(Of(one));

        other.Put(Of(two));
        other.Remove(two.Id);

        Assert.NotNull(other.Of(one, SubmissionCheck.VersionOf(one)));
        Assert.NotNull(new AdviceStore(_path).Of(one, SubmissionCheck.VersionOf(one)));
    }

    [Fact]
    public void A_picture_says_nothing_about_where_it_was_taken()
    {
        var path = Path.Combine(_store.Root, "photo.jpg");
        var metadata = new BitmapMetadata("jpg") { CameraModel = "Приметная камера", Comment = "Приметное место" };
        metadata.SetQuery("/app1/ifd/gps/{ushort=1}", "N");
        var pixels = BitmapSource.Create(3000, 1500, 96, 96, System.Windows.Media.PixelFormats.Bgr24, null, new byte[3000 * 1500 * 3], 9000);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(pixels, null, metadata, null));
        using (var file = File.Create(path)) encoder.Save(file);
        Assert.Contains("/app1", ((BitmapMetadata)BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0].Metadata).ToList());

        var copy = PictureCopy.Small(path, 1600);

        var frame = BitmapDecoder.Create(new MemoryStream(copy), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal((1600, 800), (frame.PixelWidth, frame.PixelHeight));
        Assert.DoesNotContain("/app1", ((BitmapMetadata?)frame.Metadata)?.ToList() ?? []);
        Assert.DoesNotContain("Примет", System.Text.Encoding.UTF8.GetString(copy));
    }

    [Fact]
    public async Task Without_the_switch_an_agent_does_not_hear_of_the_bot()
    {
        await _server.StopAsync();
        await _server.StartAsync(new AgentServerOptions(0, "key"));
        await using var agent = await AgentServerTests.ConnectAsync(_server, "key");

        Assert.DoesNotContain(await agent.ListToolsAsync(), t => t.Name.Contains("submission"));
        Assert.DoesNotContain("submission", agent.ServerInstructions);
    }

    [Fact]
    public async Task The_prompt_tells_how_to_check()
    {
        Assert.Contains("submission", _agent.ServerInstructions);
        Assert.Equal("check_submissions", Assert.Single(await _agent.ListPromptsAsync()).Name);

        var told = ((TextContentBlock)(await _agent.GetPromptAsync("check_submissions", new Dictionary<string, object?> { ["topic"] = "Вода" })).Messages[0].Content).Text;

        Assert.Contains("only the topic «Вода»", told);
        foreach (var name in Enum.GetNames<ClaimKind>().Concat(["advise_submission", "Unsure", "Reject"])) Assert.Contains(name, told);
    }

    [Fact]
    public async Task The_questions_of_the_bot_have_a_switch_of_their_own()
    {
        var settings = Path.Combine(_store.Root, "agents.json");
        var dialogs = new FakeDialogs();
        var errors = new ErrorStripViewModel();
        AgentsViewModel Start() => new(_agentBank, _review, new AgentSettingsStore(settings), new AgentPort(0), dialogs, new SameThread(), errors);
        async Task<bool> SeesAsync(AgentsViewModel screen)
        {
            screen.CopyCommandCommand.Execute(null);
            await using var agent = await AgentServerTests.ConnectAsync(dialogs.Copied!);
            return (await agent.ListToolsAsync()).Any(t => t.Name == "list_submissions");
        }

        var first = Start();
        Assert.False(first.ToggleReviewCommand.CanExecute(null)); // where no server runs another copy may have one
        await first.ToggleCommand.ExecuteAsync(null);
        Assert.False(await SeesAsync(first));
        await first.ToggleReviewCommand.ExecuteAsync(null);
        Assert.True(first is { IsReviewOn: true, IsOn: true });
        Assert.True(await SeesAsync(first));
        await first.StopAsync();

        var second = Start();
        await second.ResumeAsync();
        Assert.True(await SeesAsync(second));
        await second.ToggleReviewCommand.ExecuteAsync(null);
        Assert.False(await SeesAsync(second));
        await second.StopAsync();

        // Closed is closed, also when that cannot be kept.
        var third = Start();
        await third.ToggleCommand.ExecuteAsync(null);
        await third.ToggleReviewCommand.ExecuteAsync(null);
        await using (File.Open(settings, FileMode.Open, FileAccess.Read, FileShare.Read)) await third.ToggleReviewCommand.ExecuteAsync(null);
        Assert.True(errors.IsError);
        Assert.False(third.IsOn);
        await third.StopAsync();

        _bot.IsConfigured = false; // the bot was taken out of the settings
        var last = Start();
        await last.ToggleCommand.ExecuteAsync(null);
        Assert.False(last.ToggleReviewCommand.CanExecute(null));
        await last.StopAsync();
    }
}
