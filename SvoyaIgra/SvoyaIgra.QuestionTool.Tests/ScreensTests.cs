using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.GameSmoke;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.MultimediaProvider.Services;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.View;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;
using SvoyaIgra.Shared.Themes;

namespace SvoyaIgra.QuestionTool.Tests;

/// <summary>Every screen is laid out with rows in it; what WPF tells only a debugger (a failed binding, a missing resource) fails the test.</summary>
public sealed class ScreensTests
{
    private readonly FakeBank _bank = new();
    private readonly ErrorStripViewModel _errors = new();

    [Fact]
    public void Every_screen_opens_without_a_failed_binding()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                WpfTrace.Start();
                new App().InitializeComponent();
                ShowAll();
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)), "the screens hang");

        if (failure != null) Assert.Fail(failure.ToString());
        Assert.True(WpfTrace.Messages().Count == 0, string.Join("\n", WpfTrace.Messages()));
    }

    private void ShowAll()
    {
        using var store = new TempStore();
        _bank.Topic("Кино", questions: [.. _bank.Levels("Вопрос о кино", 1, 2, 3), .. Enum.GetValues<QuestionType>().Select(t => _bank.Question($"{t}", 4, t, t switch
        {
            QuestionType.Picture => store.Folder("Question/question.bmp", "Question/z.mp3"),
            QuestionType.PictureSeries => store.Folder("Question/question-1.bmp", "Question/question-2.bmp"),
            QuestionType.Musical => store.Folder("Question/question.mp3", "Answer/answer.bmp"),
            QuestionType.Choice => store.Folder("Question/question.jpg"), // not a picture: the card says so
            _ => null,
        }))]);
        _bank.Topic("Финал", kind: TopicDifficulty.Final, questions: _bank.Question("Вопрос финала", 6));
        store.Folder("Question/old.bmp"); // for the screen of the media nobody uses
        // Something for every block of the card: a game, a patch, a note and a question like another one.
        var first = _bank.Topics[0].Questions[0];
        _bank.Remark(_bank.Game("Пятница", isFinished: false, (first, true)), first, "Спорный ответ");
        _bank.Patch(first, "Вопрос о кино, исправленный на игре", null);
        _bank.Topic("Ещё кино", questions: _bank.Question("Совсем другой вопрос", answer: first.Answer));
        using var drafts = new DraftMedia(store, Path.Combine(store.Root, "drafts"));
        var state = new BankState(_bank, _bank, store, _errors);
        var navigator = new Navigator();
        var questions = new QuestionsViewModel(state, _bank, _bank.Card(state, store, _errors, drafts: drafts), new SetExporter(store), new FakeDialogs(), _errors);
        var import = new ImportViewModel(state, _bank, new SetImporter(_bank, store), navigator, new FakeDialogs(), _errors);
        var (topics, authors) = (new TopicsViewModel(state, _bank, navigator, _errors), new AuthorsViewModel(state, _bank, navigator, _errors));
        // Something for every block of the screen: a question that was corrected, with files, one with a problem and one like another.
        var bot = new FakeSubmissions();
        var files = store.Folder("Question/question.bmp", "Answer/answer.mp3");
        bot.Topic("Кино", FakeSubmissions.Question("Вопрос о кино 1", 1, QuestionType.Picture, first.Answer, files, files, QuestionMark.Fixed, "Картинка слишком тёмная"),
            FakeSubmissions.Question(null, 2), FakeSubmissions.Question("Ещё вопрос", 3));
        bot.Topic("Море", TopicState.Submitted, FakeSubmissions.Question("Самое солёное море?", 1));
        var advices = FakeBank.NoAdvices();
        void Advise(BotQuestion q, AdviceVerdict verdict, string note, string remark, Correction? correction) => advices.Put(new Advice(q.Id, SubmissionCheck.VersionOf(q), verdict, note, remark, correction,
        [
            new Claim(ClaimKind.Answer, "Самое солёное из морей — Красное: 41 промилле", ClaimResult.Confirmed,
                [new ClaimSource("https://ru.wikipedia.org/wiki/x", "Красное море является самым солёным морем Мирового океана", QuoteCheck.Found), new ClaimSource("https://www.britannica.com/x", "the saltiest sea of the world ocean", QuoteCheck.Unreachable)]),
            new Claim(ClaimKind.OnlyAnswer, "Мёртвое море — озеро, но его назовут: стоит уточнить", ClaimResult.Unclear, []),
            new Claim(ClaimKind.Fact, "Мёртвое море солонее", ClaimResult.Refuted, [new ClaimSource("https://example.org/y", "такой цитаты на странице нет совсем", QuoteCheck.Missing)]),
        ], DateTime.Now));
        Advise(bot.Topics[1].Questions[0], AdviceVerdict.Unsure, "", "Проверьте, примем ли «Мёртвое море»", null);
        Advise(bot.Topics[0].Questions[2], AdviceVerdict.Fix, "Уточните вопрос, пожалуйста", "Источники спорят о дате", new Correction(QuestionType.Text, QuestionDifficulty.Level4, "Ещё вопрос, но понятнее?", bot.Topics[0].Questions[2].Answer));
        var submissions = new SubmissionsViewModel(bot, new BotMedia(store), new QuestionMedia(store), state, _bank, advices, new FakeDialogs(), _errors);
        var dialogs = new FakeDialogs();
        var prepared = new FakeGames();
        var games = prepared.Screen(state, _errors);
        var agents = _bank.Agents(state, store, _errors, questions.Card.Edit, new UiThread(Dispatcher.CurrentDispatcher), dialogs, drafts);
        var main = new MainViewModel(navigator, _errors, new SummaryViewModel(state, _bank, navigator, FakeGames.NoSettings(), _errors), questions,
            topics, authors, import, new MediaViewModel(_bank, store, new FakeDialogs(), new StoreKind(false), _errors), submissions, agents, games);
        // A game with every mark a board can have.
        var (anna, boris) = (prepared.Person("Анна"), prepared.Person("Борис"));
        var game = prepared.Game("Новый год", host: prepared.Person("Ведущий"), teams: [[anna], [boris], [prepared.Person("Самат")]]);
        prepared.Person("Дина");
        for (var i = 0; i < 6; i++) prepared.Row(game, 1, i, i == 2 ? "Тема с очень длинным именем, которое не помещается в свой ряд доски целиком" : $"Тема {i + 1}", without: i == 3 ? 4 : null);
        prepared.Row(game, 4, 0, "Тема финала");
        prepared.Heard.Add(new HeardCellDto(new CellKey(1, 1, 3), [new HeardDto(new DateTime(2024, 10, 31), ["Анна", "Борис"])], false));
        prepared.Topics.AddRange([new FreshTopicDto(5, "Свежая", TopicRounds.Any, true, [], false), new FreshTopicDto(6, "Старая", TopicRounds.Third, false, [new HeardDto(new DateTime(2024, 10, 31), ["Анна"])], true)]);
        prepared.Stock = new StockDto(19, 55, 16, 18, 1, 3, 3, 100, 333, [new StockWithoutDto(boris.Id, "Борис", 30), new StockWithoutDto(anna.Id, "Анна", 19)]);
        prepared.Found.AddRange([new(new CellKey(1, 3, 4), true, "", SetupProblemKind.EmptyCell), new(null, false, "", SetupProblemKind.FinalCount)]);
        var window = new MainWindow(main) { Left = -5000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        // An agent works while the window is open: its calls come from other threads.
        Wait(((AsyncRelayCommand)agents.ToggleCommand).ExecuteAsync(null));
        agents.CopyCommandCommand.Execute(null);
        _errors.Close();
        var command = dialogs.Copied!;
        Wait(Task.Run(async () =>
        {
            await using var agent = await AgentServerTests.ConnectAsync(command);
            foreach (var arguments in new Dictionary<string, object?>[]
                     { new() { ["topicId"] = _bank.Topics[2].Id, ["type"] = "Text", ["level"] = 2, ["text"] = "Вопрос агента", ["answer"] = "Ответ агента" }, new() { ["topicId"] = 5, ["type"] = "Text", ["level"] = 2, ["text"] = "Q", ["answer"] = "A" } })
                await agent.CallToolAsync("draft_question", arguments);
        }));
        Assert.Equal([true, false], agents.Calls.Select(c => c.IsError));
        foreach (var item in main.Menu)
        {
            Wait(((AsyncRelayCommand<MenuItemViewModel>)main.ShowCommand).ExecuteAsync(item));
            Assert.Null(_errors.Text);
            Wait(state.MediaCheck);
            Wait(state.SimilarCheck);
            topics.Selected = topics.Topics.FirstOrDefault();
            authors.Selected = authors.Authors.FirstOrDefault();
            topics.Edit.MergeTarget = topics.Edit.MergeTargets.FirstOrDefault();
            if (topics.Edit.MergeCommand.CanExecute(null)) topics.Edit.MergeCommand.Execute(null);
            if (submissions.Topics.Count > 0)
            {
                submissions.Selected = submissions.Topics[0].Rows[0];
                Wait(submissions.Loading);
            }
            if (questions.Topics.Count > 0) questions.Topics[0].IsExpanded = true;
            Picture(window, item.Screen.ToString());
            if (item.Screen == Screen.Media)
            {
                // A column can be there and be too narrow for its button, or out of the table.
                var (table, buttons) = (All<DataGrid>(window).Single(), All<Button>(window).Where(b => b.DataContext is MediaFolderRow).ToList());
                Assert.NotEmpty(buttons);
                Assert.All(buttons, b => Assert.True(b.ActualWidth >= 28 && b.TransformToAncestor(table).Transform(new Point(b.ActualWidth, 0)).X <= table.ActualWidth, "the button is cut off"));
            }
            // Without a template the name of the class would be shown.
            AssertNoObjectAsText(window);
            Assert.Equal($"{item.Screen}View", Views(window).Single().GetType().Name);
        }
        Wait(((AsyncRelayCommand<MenuItemViewModel>)main.ShowCommand).ExecuteAsync(main.Menu.Single(m => m.Screen == Screen.Questions)));
        foreach (var node in questions.Topics[0].Questions)
        {
            questions.Selected = node;
            Wait(questions.Card.Loading);
            Assert.Null(_errors.Text);
            Picture(window, $"Card-{node.Question.Text}");
            AssertNoObjectAsText(window);
        }
        // The fields of the bot's questions follow the selection and lose nothing on the way.
        Wait(((AsyncRelayCommand<MenuItemViewModel>)main.ShowCommand).ExecuteAsync(main.Menu.Single(m => m.Screen == Screen.Submissions)));
        foreach (var row in submissions.Topics.SelectMany(t => t.Rows).ToList())
        {
            var (target, author, type, level) = (row.Topic.Target, row.Topic.Author, row.Type, row.Level);
            submissions.Selected = row;
            Wait(submissions.Loading);
            Picture(window, $"Submission-{row.Topic.Name}-{row.Price}");
            Assert.Equal((target, author, type, level), (row.Topic.Target, row.Topic.Author, row.Type, row.Level));
            Assert.Equal(new object[] { submissions.Show, target, author, level, type }, All<ComboBox>(window).Where(c => c.IsVisible).Select(c => c.SelectedItem));
        }
        // A game is put together: people, a row, a cell, a Cat, the check.
        Wait(((AsyncRelayCommand<MenuItemViewModel>)main.ShowCommand).ExecuteAsync(main.Menu.Single(m => m.Screen == Screen.Games)));
        games.Selected = games.Games.Single();
        Wait(games.Loading);
        Picture(window, "Games-people");
        // The lists show who is chosen, and showing them changes nothing.
        Assert.Contains(All<ComboBox>(window), c => c.IsVisible && c.SelectedItem is PersonDto { Name: "Ведущий" });
        Assert.Contains(All<ComboBox>(window), c => c.IsVisible && c.SelectedItem is 3);
        Assert.Empty(prepared.Calls);
        // Somebody would have to leave: the list shows the old number until that is confirmed.
        var count = All<ComboBox>(window).Single(c => c.SelectedItem is 3);
        count.SelectedItem = 2;
        Settle();
        Assert.Equal((true, 3), (games.Confirmation.IsOpen, (int)count.SelectedItem));
        games.Confirmation.CancelCommand.Execute(null);
        // The wheel over a closed list scrolls and chooses nothing.
        count.Focus();
        var page = All<ScrollViewer>(Views(window).Single()).First(s => s.ScrollableHeight > 0);
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
        page.ScrollToVerticalOffset(60);
        Settle();
        count.RaiseEvent(wheel);
        Settle();
        Assert.Equal((true, 3), (wheel.Handled, (int)count.SelectedItem));
        Assert.True(page.VerticalOffset < 60);
        Assert.Empty(prepared.Calls);
        Wait(games.OpenRowCommand.ExecuteAsync(games.Rounds[0].Rows[1]));
        Picture(window, "Games-row");
        AssertInSight(games.Rounds[0].Rows[1]);
        Wait(games.OpenCellCommand.ExecuteAsync(games.Rounds[0].Rows[1].Cells[2]));
        Wait(games.SetSpecialCommand.ExecuteAsync(SpecialKind.Cat));
        Picture(window, "Games-cat");
        Assert.Contains(All<ComboBox>(window), c => c.IsVisible && c.SelectedItem is 300);
        Wait(games.CheckCommand.ExecuteAsync(null));
        Wait(games.GoToCommand.ExecuteAsync(new GameProblem("", true, new CellKey(4, 3, 6))));
        Picture(window, "Games-check");
        AssertInSight(games.Rounds[3].Rows[3]);
        AssertNoObjectAsText(window);
        // Somebody is chosen in the list of a team, as with the mouse.
        All<ScrollViewer>(Views(window).Single()).First(s => s.ScrollableHeight > 0).ScrollToTop();
        Settle();
        All<ComboBox>(window).First(c => c.DataContext is GameTeam).SelectedItem = games.Teams[0].Free[0];
        Wait(games.Loading);
        Settle();
        Assert.Equal("team 0: 1,5", prepared.Calls[^1]);

        void AssertInSight(BoardRow row)
        {
            var (button, board) = (All<Button>(window).First(b => b.DataContext == row), All<ScrollViewer>(Views(window).Single()).First(s => s.ScrollableHeight > 0));
            var top = button.TransformToAncestor(board).Transform(new Point()).Y;
            Assert.InRange(top, 0, board.ViewportHeight - button.ActualHeight);
        }
        Assert.Null(_errors.Text);
        Wait(((AsyncRelayCommand<MenuItemViewModel>)main.ShowCommand).ExecuteAsync(main.Menu.Single(m => m.Screen == Screen.Submissions)));
        // The buttons act on the topic that is highlighted, also when its name was clicked.
        submissions.Selected = submissions.Topics[0].Rows[1];
        Settle();
        var sea = All<TreeViewItem>(window).Single(i => i.DataContext == submissions.Topics[1]);
        sea.IsSelected = true;
        Settle();
        Assert.Same(submissions.Topics[1], submissions.Current);
        sea.IsExpanded = false;
        submissions.Selected = submissions.Topics[0].Rows[1];
        Settle();
        sea.IsSelected = true;
        Settle();
        Assert.Same(submissions.Topics[1], submissions.Current);
        Wait(((AsyncRelayCommand<MenuItemViewModel>)main.ShowCommand).ExecuteAsync(main.Menu.Single(m => m.Screen == Screen.Questions)));
        Click<Button>(window, b => b.ToolTip as string == "Играть", node: questions.Topics[0].Questions.First(q => q.Question.Type == QuestionType.Musical));
        Assert.Contains(All<MediaPreview>(window), p => p.IsOpen);

        questions.OnlyFromAgent = true;
        questions.Selected = questions.Topics.Single().Questions.Single();
        Picture(window, "Card-from-agent");
        Assert.Contains(All<FontAwesome.Sharp.IconImage>(window), i => i.IsVisible && i.ToolTip as string == "Черновик агента, не сохранён" && i.Icon == FontAwesome.Sharp.IconChar.Robot);
        // A topic the bank does not have, its question with a picture and a sound.
        var edit = questions.Card.Edit;
        var proposed = edit.ProposeNewAsync(edit.ProposeTopic("Гиннесс", "ru", TopicDifficulty.Round, TopicRounds.Any), QuestionType.Picture, QuestionDifficulty.Level1, "Какой рекорд?", "Самый длинный",
            [new SourceFile(MultimediaForEnum.Question, store.Source("record.bmp")), new SourceFile(MultimediaForEnum.Answer, store.Source("record.mp3"))]);
        Wait(proposed);
        questions.Selected = questions.Topics[0].Questions.Single();
        Wait(questions.Card.Loading);
        Picture(window, "Card-new-topic");
        AssertNoObjectAsText(window);
        Assert.Equal([MediaType.Image, MediaType.Audio], All<MediaPreview>(window).Where(p => p.IsVisible).Select(p => p.File!.Kind));
        var name = All<TextBox>(window).Single(t => t.IsVisible && t.Text == "Гиннесс");
        name.Text = "Рекорды"; // as it is typed
        Settle();
        Assert.Equal(("Рекорды", "Рекорды — новая", false), (questions.Topics[0].Name, edit.Topic!.Name, edit.IsFromAgent(proposed.Result.Id) && edit.Problems.Length > 0));
        edit.CancelCommand.Execute(null);
        Assert.DoesNotContain(questions.Topics, t => t.IsNew);
        questions.OnlyFromAgent = false;

        questions.Selected = questions.Topics[0].Questions[0];
        Wait(questions.Card.Loading);
        // "New topic" is chosen in the list, as with the mouse: the list shows the topic, and its name can be written at once.
        var topicBox = All<ComboBox>(window).Single(c => c.IsVisible && c.ToolTip as string == "Тема");
        topicBox.SelectedItem = QuestionEditViewModel.WantsNewTopic;
        Settle();
        Assert.Equal(("Без имени — новая", true), (((TopicOption)topicBox.SelectedItem).Name, edit.IsTopicNew));
        Assert.Contains(All<TextBox>(window), t => t.IsVisible && t.Text == "" && FocusManager.GetFocusedElement(window) == t);
        Picture(window, "Card-to-new-topic");
        edit.CancelCommand.Execute(null);
        Settle();
        Assert.Equal((edit.Topic, false), ((TopicOption)topicBox.SelectedItem, edit.IsTopicNew));
        Assert.DoesNotContain(questions.Topics, t => t.IsNew);
        questions.Card.Edit.Answer = "";
        questions.Card.Edit.DeleteCommand.Execute(null);
        Picture(window, "Card-edited");
        questions.NewQuestionCommand.Execute(questions.Topics[0]);
        Picture(window, "Card-new");
        AssertNoObjectAsText(window);
        questions.Card.Edit.CancelCommand.Execute(null);
        questions.Selected = questions.Topics[0].Questions.Last();
        Wait(questions.Card.Loading);

        store.Folder("Question/free.bmp", "Answer/free.mp3");
        Wait(((AsyncRelayCommand)questions.Card.ShowFreeFoldersCommand).ExecuteAsync(null));
        questions.Card.SelectedFolder = questions.Card.FreeFolders[0];
        Wait(questions.Card.Loading);
        Picture(window, "FreeFolders");
        Assert.DoesNotContain(All<MediaPreview>(window), p => p.IsOpen); // the sound of the card does not go on under the list
        Click<Button>(window, b => b.ToolTip as string == "Играть" && b.IsVisible);
        var free = All<MediaPreview>(window).Single(p => p.IsOpen);
        questions.Card.CloseFreeFoldersCommand.Execute(null);
        Settle();
        Assert.False(free.IsOpen);

        ShowPreviews(store);

        // A click on a topic shows it instead of the question; its card changes nothing by being shown.
        var clicked = All<TreeViewItem>(window).First(i => i.DataContext == questions.Topics[0]);
        void ClickName()
        {
            clicked.IsSelected = true; // what the mouse going down does
            var name = All<TextBlock>(clicked).First(t => t.Text == questions.Topics[0].Name);
            name.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.MouseUpEvent }); // WPF makes MouseLeftButtonUp of it on the way up
            Settle();
        }
        questions.Topics[0].IsExpanded = true;
        ClickName();
        Assert.Equal((true, true, null), (questions.Topic.HasTopic, questions.Topics[0].IsExpanded, questions.Selected)); // open stays open the first time
        Picture(window, "Topic");
        AssertNoObjectAsText(window);
        Assert.False(questions.Topic.SaveCommand.CanExecute(null));
        Assert.False(All<QuestionCard>(window).Single().IsVisible);
        ClickName();
        Assert.False(questions.Topics[0].IsExpanded);
        ClickName();
        questions.Selected = questions.Topics[0].Questions[0];
        Wait(questions.Card.Loading);
        Settle();
        Assert.Equal((false, true), (questions.Topic.HasTopic, All<QuestionCard>(window).Single().IsVisible));

        // The arrow of a topic and its name change the same thing.
        var topic = questions.Topics[0];
        var arrow = All<TreeViewItem>(window).First(i => i.DataContext == topic);
        Assert.True(topic.IsExpanded);
        var onCard = questions.Selected;
        Assert.Contains(onCard, topic.Questions);
        arrow.IsExpanded = false; // WPF selects the topic then
        Settle();
        Assert.False(topic.IsExpanded);
        Assert.Equal((onCard, false), (questions.Selected, questions.Topic.HasTopic));
        ClickName(); // now it is wanted
        Assert.Equal((true, true), (questions.Topic.HasTopic, topic.IsExpanded));
        questions.Topic.Name = "Кино и книги";
        Settle();
        Picture(window, "Topic-changed");
        Assert.Contains(All<FontAwesome.Sharp.IconImage>(window), i => i.IsVisible && i.ToolTip as string == "Тема изменена, не сохранена");
        questions.Topic.CancelCommand.Execute(null);
        questions.Selected = onCard;
        Wait(questions.Card.Loading);
        topic.IsExpanded = true;
        Assert.True(arrow.IsExpanded);

        // A picture edited under the same name is read again.
        var path = store.Source("edited.bmp");
        var preview = new MediaPreview { File = new ShownFile("edited.bmp", path, MediaType.Image) };
        var before = PixelOf(preview);
        var bytes = File.ReadAllBytes(path);
        (bytes[^4], bytes[^2]) = (bytes[^2], bytes[^4]);
        File.WriteAllBytes(path, bytes);
        preview.File = null;
        preview.File = new ShownFile("edited.bmp", path, MediaType.Image);
        Assert.NotEqual(before, PixelOf(preview));

        var csv = Path.Combine(store.Root, "set.csv");
        File.WriteAllText(csv, "Round;Topic;QuestionDifficulty;QuestionType;Question;Answer\r\n1;Кино;1;Text;Новый;A\r\n1;Кино;9;Text;Q;A\r\n1;Музыка;1;Musical;Q;A\r\n");
        Wait(import.LoadAsync(csv));
        Assert.Null(_errors.Text);
        Wait(((AsyncRelayCommand<MenuItemViewModel>)main.ShowCommand).ExecuteAsync(main.Menu.Single(m => m.Screen == Screen.Import)));
        Picture(window, "Import");
        AssertNoObjectAsText(window);
        _errors.ShowError("Ошибка для примера: сервер не отвечает");
        Picture(window, "Error");
        window.Close(); // a draft is left: the first time it only says so
        Assert.True(window.IsVisible);
        window.Close();
        Assert.False(window.IsVisible);
    }

    /// <summary>The screens of the game outside the game, in every theme.</summary>
    private static void ShowPreviews(TempStore store)
    {
        ShownFile File(string name, MediaType kind) => new(name, store.Source(name), kind);
        BankQuestionDto Question(QuestionType type, string text = "Самая длинная река?\nA) Нил\nB) Амазонка\nC) Волга") =>
            new(1, 1, type, QuestionDifficulty.Level1, text, "Нил", 1, "Me", null);
        PreviewViewModel[] previews =
        [
            new(Question(QuestionType.Text, "Самая длинная река?"), "Кино", null, File("answer.bmp", MediaType.Image), PlayScreenThemeSettings.Default),
            new(Question(QuestionType.Picture), "Кино", File("question.bmp", MediaType.Image), null, PlayScreenThemeSettings.Default),
            new(Question(QuestionType.Choice), "Кино", File("choice.bmp", MediaType.Image), null, PlayScreenThemeSettings.Default),
            new(Question(QuestionType.Musical), "Кино", File("q.mp3", MediaType.Audio), File("a.mp3", MediaType.Audio), PlayScreenThemeSettings.Default),
        ];
        foreach (var preview in previews)
        {
            var window = new PreviewWindow(preview) { Left = -5000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
            window.Show();
            foreach (var theme in preview.Themes)
            {
                preview.Theme = theme;
                foreach (var isAnswer in new[] { false, true })
                {
                    preview.IsAnswer = isAnswer;
                    Picture(window, $"Preview-{preview.CurrentQuestion.QuestionType}-{theme.Name}-{(isAnswer ? "answer" : "question")}");
                }
            }
            window.Close();
        }
    }

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static IEnumerable<T> All<T>(DependencyObject parent) where T : DependencyObject =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).Select(i => VisualTreeHelper.GetChild(parent, i))
            .SelectMany(c => (c is T found ? new[] { found } : []).Concat(All<T>(c)));

    /// <summary>Clicks a button, first on the card of a question if one is given.</summary>
    private static void Click<T>(MainWindow window, Func<T, bool> which, QuestionNode? node = null) where T : Button
    {
        if (node != null)
        {
            var questions = (QuestionsViewModel)((MainViewModel)window.DataContext).Current.View;
            questions.Selected = node;
            Wait(questions.Card.Loading);
            Settle();
        }
        All<T>(window).First(which).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    private static string PixelOf(MediaPreview preview)
    {
        var picture = new FormatConvertedBitmap((BitmapSource)All<Image>(Laid(preview)).First().Source, PixelFormats.Bgr32, null, 0);
        var pixel = new byte[4];
        picture.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
        return Convert.ToHexString(pixel);
    }

    private static MediaPreview Laid(MediaPreview preview)
    {
        preview.Measure(new Size(100, 100));
        preview.Arrange(new Rect(0, 0, 100, 100));
        return preview;
    }

    private static IEnumerable<UserControl> Views(DependencyObject parent) =>
        parent is UserControl view ? [view]
            : Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(parent)).SelectMany(i => Views(VisualTreeHelper.GetChild(parent, i)));

    /// <summary>What a list or a template without a text shows: the name of a class or a record with its fields.</summary>
    private static void AssertNoObjectAsText(DependencyObject parent)
    {
        if (parent is TextBlock text) Assert.DoesNotMatch(@"SvoyaIgra\.|^\w+ \{ ", text.Text);
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) AssertNoObjectAsText(VisualTreeHelper.GetChild(parent, i));
    }

    /// <summary>Lays the window out and saves it to %TEMP%\svoyaigra-questiontool, to look at after a change of a view.</summary>
    private static void Picture(Window window, string name)
    {
        Settle();
        var content = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        using var file = File.Create(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "svoyaigra-questiontool")).FullName, $"{name}.png"));
        encoder.Save(file);
    }

    private static void Wait(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
        if (!task.IsCompleted) Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }
}
