using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using SvoyaIgra.GameSmoke;
using SvoyaIgra.ImportCSV.Sets;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.QuestionTool.View;
using SvoyaIgra.QuestionTool.ViewModel;
using SvoyaIgra.Shared.Entities;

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
        Assert.Empty(WpfTrace.Messages());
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
        var state = new BankState(_bank, store, _errors);
        var navigator = new Navigator();
        var questions = new QuestionsViewModel(state, _bank.Card(state, store, _errors), _errors);
        var import = new ImportViewModel(state, _bank, new SetImporter(_bank, store), navigator, new FakeDialogs(), _errors);
        var main = new MainViewModel(navigator, _errors, new SummaryViewModel(state, _bank, navigator, _errors), questions,
            new TopicsViewModel(state, _bank, navigator, _errors), new AuthorsViewModel(state, _bank, navigator, _errors), import);
        var window = new MainWindow(main) { Left = -5000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        foreach (var item in main.Menu)
        {
            Wait(((AsyncRelayCommand<MenuItemViewModel>)main.ShowCommand).ExecuteAsync(item));
            Assert.Null(_errors.Text);
            Wait(state.MediaCheck);
            if (questions.Topics.Count > 0) questions.Topics[0].IsExpanded = true;
            Picture(window, item.Screen.ToString());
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
        Click<Button>(window, b => b.ToolTip as string == "Играть", node: questions.Topics[0].Questions.First(q => q.Question.Type == QuestionType.Musical));
        Assert.Contains(All<MediaPreview>(window), p => p.IsOpen);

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

        // The arrow of a topic and its name change the same thing.
        var topic = questions.Topics[0];
        var arrow = All<TreeViewItem>(window).First(i => i.DataContext == topic);
        Assert.True(topic.IsExpanded);
        arrow.IsExpanded = false;
        Assert.False(topic.IsExpanded);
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
        window.Close();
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
