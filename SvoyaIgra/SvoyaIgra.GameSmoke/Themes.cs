// The play screen in every theme, on test questions without a database (about a minute):
//
//   --themes [1|2]    (or a half of them) checks and a screenshot of every screen per theme, in %TEMP%\svoyaigra-smoke-themes
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using SvoyaIgra.Game;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Shared.Rules;
using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Game.Services;
using SvoyaIgra.Game.ViewModels;
using SvoyaIgra.Game.Views.PlayScreen;
using SvoyaIgra.Game.Views.Questions;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Themes;

namespace SvoyaIgra.GameSmoke;

public static partial class Program
{
    private static readonly string ThemeShots = Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-themes");

    private const string LongTopic = "Персонаж русской классической литературы по очень подробному описанию внешности";
    private const string LongQuestion = "Этот город был основан в 1703 году, сменил название трижды, а столицей Российской империи "
        + "стал в 1712 году; назовите его и реку, на которой он стоит, а также царя, при котором его заложили";

    private static async Task Themes()
    {
        Directory.CreateDirectory(ThemeShots);
        var vm = App.ServiceProvider.GetRequiredService<GameViewModel>();
        var setup = App.ServiceProvider.GetRequiredService<QuestionsSetupViewModel>();
        setup.ViewModelLocator ??= new ViewModelLocator();
        if (_part != "1")
        {
            await ErrorsAreShown(vm);
            await NoPlayScreen(vm, setup);
            await WhoChooses(vm, setup);
        }
        vm.OpenPresentScreenCommand.Execute(null);
        setup.GameId = Guid.NewGuid(); // as if a game had been loaded before
        setup.GetTestQuestionsCommand.Execute(null);
        Check(setup.MediaStatus.StartsWith("Test questions loaded") && setup.GameId == Guid.Empty && vm.StartGameCommand.CanExecute(null),
            $"Test questions says that they are loaded, and the game can start (got '{setup.MediaStatus}', '{setup.SetupMessage}')");
        vm.QuestionIntroSeconds = 0;
        string[] names = ["Фильмы", LongTopic, "50 на 50", "Пути-дороги", "Памятники и статуи", "От Я до А"];
        foreach (var round in vm.AllRoundsQuestions)
            for (var t = 0; t < round.Count; t++)
            {
                round[t].Name = names[t];
                foreach (var q in round[t].Questions) q.TopicName = names[t];
            }
        vm.Players[0].Name = "Анна"; vm.Players[1].Name = "Борис"; vm.Players[2].Name = "Вера"; vm.Players[3].Name = "Константин-Александр";
        vm.StartGameCommand.Execute(null);
        await Step(300);

        var text = vm.AllRoundsQuestions[0][1].Questions.First(q => q.QuestionType == QuestionTypeEnum.Text);
        text.QuestionText = LongQuestion;
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FirstRound);
        // Some history: scores and closed questions.
        foreach (var (player, delta) in new[] { (0, 300), (1, 500), (2, -200), (3, 100), (0, 900), (1, -400) })
        {
            vm.OpenQuestionCommand.Execute(vm.CurrentRoundQuestions[3].Questions[0]);
            vm.PlayerSelectionMode = PlayerSelectionModeEnum.Manual;
            vm.SelectPlayerCommand.Execute(player);
            vm.ScoreBoardText = Math.Abs(delta).ToString();
            vm.AutoCloseQuestionOnPositiveAnswer = false;
            vm.ChangePlayerScoreCommand.Execute(delta < 0 ? "-" : "+");
            vm.CloseQuestionCommand.Execute(null);
        }
        if (_part != "1") await SameTypeTwice(vm);
        foreach (var topic in vm.Final.Topics) topic.Question.TopicName = $"Финальная тема {topic.TopicOrder + 1}";
        var themes = App.ServiceProvider.GetRequiredService<PlayScreenThemeService>();
        // --themes 1 and --themes 2 are its halves, for --parallel.
        foreach (var theme in PlayScreenThemes.Ready.Where((_, i) => _part == "" || i / 2 == int.Parse(_part) - 1))
        {
            themes.Select(theme.Name);
            await ThemeScreens(vm, text, theme.Name);
            await Intros(vm, theme.Name);
        }
        if (_part == "2") return;
        CheckFonts();
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FirstRound);
        await BadAnswerFiles(vm);
        await IntrosHideTheQuestion(vm);
        await MyTheme(vm, themes);
    }

    /// <summary>
    /// The cells never float: on the 1920x1080 stage a topic is a row (640x145 and five prices of 240x145) or, in Jeopardy,
    /// a column (306x195 and five prices of 306x135), at the same places whatever is in them; every text stays inside.
    /// </summary>
    private static void CheckCells(string where)
    {
        var stage = Descendants<Grid>(PlayScreen()).First(g => g.IsVisible && g is { ActualWidth: 1920, ActualHeight: 1080 });
        var cells = Descendants<BoardCell>(stage).Where(c => c.IsVisible).ToList();
        var theme = App.ServiceProvider.GetRequiredService<PlayScreenThemeService>().Current;
        var columns = theme.TopicsInColumns;
        // In the studio frame the whole board is smaller, around its middle, and a little higher.
        Point InFrame(double x, double y) => theme.StudioFrame ? new Point(960 + (x - 960) * 0.86, 586 + (y - 605) * 0.86) : new Point(x, y);
        Check(Descendants<StudioFrame>(stage).Any(f => f.IsVisible) == theme.StudioFrame, $"{where}: the studio frame is {(theme.StudioFrame ? "" : "not ")}there");
        Check(cells.Count == 36, $"{where}: 36 cells (got {cells.Count})");
        var wrong = cells.Select((c, i) =>
        {
            // The cells come topic by topic: the topic, then its prices.
            var (topic, price) = (i / 6, i % 6);
            var at = c.TransformToAncestor(stage).Transform(new Point());
            var expected = columns
                ? new Rect(42 + 306 * topic, price == 0 ? 170 : 230 + 135 * price, 306, price == 0 ? 195 : 135)
                : new Rect(price == 0 ? 40 : 440 + 240 * price, 170 + 145 * topic, price == 0 ? 640 : 240, 145);
            var outside = Descendants<TextBlock>(c).Where(t => t.ActualWidth > c.ActualWidth || t.ActualHeight > c.ActualHeight).Any();
            var place = InFrame(expected.X, expected.Y);
            var right = Math.Abs(at.X - place.X) < 0.01 && Math.Abs(at.Y - place.Y) < 0.01 && new Size(c.ActualWidth, c.ActualHeight) == expected.Size;
            return right && !outside ? null : $"topic {topic + 1} cell {price + 1}: {at} {c.ActualWidth}x{c.ActualHeight}{(outside ? ", text outside" : "")}";
        }).Where(w => w != null).ToList();
        Check(wrong.Count == 0, $"{where}: every cell has its size and place ({string.Join("; ", wrong)})");
    }

    /// <summary>The fonts of the themes come out of the program, not from Windows, and have every letter a question needs.</summary>
    private static void CheckFonts()
    {
        const string letters = "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя"
            + "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789«»„“—–−№…!?.,:;()%+-/'\"";
        foreach (var font in Enum.GetValues<ThemeFont>().Where(f => f != ThemeFont.SegoeUi))
        {
            GlyphTypeface? glyphs = null;
            Check(ThemeResources.FontOf(font).GetTypefaces().Any(t => t.TryGetGlyphTypeface(out glyphs)) && glyphs!.FontUri.ToString().Contains("resources/fonts/", StringComparison.OrdinalIgnoreCase),
                $"{font} is embedded (got {glyphs?.FontUri})");
            var missing = glyphs == null ? letters : string.Concat(letters.Where(c => !glyphs.CharacterToGlyphMap.ContainsKey(c)));
            Check(missing == "", $"{font} has every letter (missing '{missing}')");
        }
    }

    /// <summary>The Look step: choosing, My theme with good and bad colours, the file, and a play screen opened again.</summary>
    private static async Task MyTheme(GameViewModel vm, PlayScreenThemeService themes)
    {
        var look = App.ServiceProvider.GetRequiredService<ThemeViewModel>();
        string Color(string key) => PlayScreen().TryFindResource(key) is SolidColorBrush b ? $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2}" : "";
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FirstRound);
        vm.ShowSetupCommand.Execute(null);
        await Step(500);
        Check(Views().Contains("LookPanel") && Texts("SetupPanel").Contains("7. Look"), "the setup has the Look step");
        Check(look.Names.SequenceEqual(["Classic", "TV studio", "Jeopardy", "2024"]), $"four ready themes (got {string.Join(", ", look.Names)})");

        look.Selected = "Jeopardy";
        await Step(300);
        Check(Color("PlayPrice") == "#FFA440", $"a theme chosen in the cockpit is on the play screen at once (got {Color("PlayPrice")})");
        SaveScreenshot("CockpitWindow", Path.Combine(ThemeShots, "cockpit-look.png"));

        look.EditCommand.Execute(null);
        var background = look.Fields.Single(f => f.Label == "Background");
        var topics = look.Fields.Single(f => f.Label == "Topics");
        Check(look.Selected == PlayScreenThemes.MyTheme && look.IsEditing && look.Fields.Any(f => f.Label == "Tiles") && look.Fields.All(f => f.Label != "Lines"),
            $"Edit makes my theme with the colours of its base ({string.Join(", ", look.Fields.Select(f => f.Label))})");
        topics.Text = "#1B2";
        Check(!topics.IsValid && Color("PlayTopic") == "#FFFFFF", "a colour half typed changes nothing");
        topics.Text = "#1b2a9a";
        background.Text = "#202020, #404040";
        look.QuestionFont = ThemeFont.Montserrat;
        await Step(500);
        Check(topics.IsValid && Color("PlayTopic") == "#1B2A9A" && PlayScreen().TryFindResource("PlayBackground") is LinearGradientBrush, "good colours are on the play screen at once");
        Check(look.Warning.Contains("topics"), $"dark on dark is warned about (got '{look.Warning}')");
        CheckCells("my theme");
        SaveScreenshot("CockpitWindow", Path.Combine(ThemeShots, "cockpit-my-theme.png"));
        vm.HideSetupCommand.Execute(null);

        vm.ClosePresentScreenCommand.Execute(null);
        await Step(300);
        vm.OpenPresentScreenCommand.Execute(null);
        await Step(800);
        Check(Color("PlayTopic") == "#1B2A9A", "a play screen opened again has the theme");
        var (saved, error) = PlayScreenThemeStore.Load(Environment.GetEnvironmentVariable("Theme__Path")!);
        Check(error == null && saved.Selected == PlayScreenThemes.MyTheme && saved.Mine is { Topic: "#1B2A9A", BasedOn: "Jeopardy", QuestionFont: ThemeFont.Montserrat }, $"my theme is in the file ({error})");

        look.Selected = "Classic";
        look.Confirm = _ => false;
        look.EditCommand.Execute(null);
        Check(look.Selected == "Classic" && themes.Settings.Mine?.Topic == "#1B2A9A", "my theme is not replaced without a yes");
        look.Selected = PlayScreenThemes.MyTheme;
        look.ResetCommand.Execute(null);
        Check(look.Current is { Topic: "#FFFFFF", TileGap: 10, Name: PlayScreenThemes.MyTheme } && look.Warning == "", "Reset brings back the base");
        await Step(300);
    }

    /// <summary>
    /// No start without the play screen. Closed during the game: nothing plays, but no phase and no question stops on it (a
    /// MessageBox is a failure of the run); opened again in the middle of an intro it plays this intro.
    /// </summary>
    private static async Task NoPlayScreen(GameViewModel vm, QuestionsSetupViewModel setup)
    {
        setup.GetTestQuestionsCommand.Execute(null);
        vm.QuestionIntroSeconds = 0;
        Check(vm.QuestionsArePrepared && !vm.StartGameCommand.CanExecute(null), "no start while the play screen is not open");
        vm.OpenPresentScreenCommand.Execute(null);
        await Step(800);
        Check(vm.StartGameCommand.CanExecute(null), "with the play screen open the game can start");
        vm.PlayScreenLocked = true;
        Check(PlayScreen() is { Topmost: true, WindowStyle: WindowStyle.None, WindowState: WindowState.Maximized }, "locked, the play screen is over everything and has no frame");
        vm.PlayScreenLocked = false;
        Check(PlayScreen() is { Topmost: false, WindowStyle: WindowStyle.SingleBorderWindow }, "unlocked, it is a window like any other");
        vm.PlayScreenLocked = true;
        vm.StartGameCommand.Execute(null);
        var intro = Player(MediaRole.Intro)!;
        await WaitFor(() => intro.Position > TimeSpan.Zero, "the intro of the game plays");
        var played = intro.Position;
        vm.ClosePresentScreenCommand.Execute(null);
        await Step(500);
        Check(!vm.PlayScreenRunning && !vm.PlayScreenLocked, "closed, it is no longer locked");
        Check(played > TimeSpan.Zero && intro.Position == TimeSpan.Zero, $"the intro stops with the play screen (it was at {played}, is at {intro.Position})");
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FirstRoundIntro);
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FirstRound);
        await Questions("play screen closed");

        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.SecondRoundIntro);
        vm.OpenPresentScreenCommand.Execute(null);
        await Step(800);
        Check(Player(MediaRole.Intro)!.Source?.OriginalString.EndsWith("SecondRound.wmv") == true && Player(MediaRole.Intro)!.IsVisible,
            $"a play screen opened during an intro plays it (got {Player(MediaRole.Intro)!.Source})");
        vm.ClosePresentScreenCommand.Execute(null);
        await Step(300);
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.ThirdRoundIntro);
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FirstRound);
        await Questions("play screen closed again");

        // The final with nobody above 0: the host is told why there is nowhere to write a bet, and what helps.
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FinalRound);
        while (vm.Final.TopicsLeft > 1) vm.Final.Strike(vm.Final.Topics.First(t => !t.IsStruck).TopicOrder);
        vm.Final.Open();
        Check(vm.Final.Bets.All(r => !r.IsPlaying) && vm.Final.Hint.StartsWith("Nobody can bet"), $"the final with nobody above 0 says that nobody can bet (got '{vm.Final.Hint}')");
        Correct("+");
        Check(vm.Final.Bets[0].IsPlaying && vm.Final.Hint.EndsWith(vm.Players[0].Name), $"after a correction the player can bet (got '{vm.Final.Hint}')");
        Check(!vm.Final.GoStepCommand.CanExecute(FinalStage.Question), "the question waits for this bet");
        Correct("-");
        Check(vm.Final.GoStepCommand.CanExecute(FinalStage.Question), "with nobody who can bet the question is not held back");
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.PreGame);
        await Step(300);

        void Correct(string sign)
        {
            vm.SelectCorrectionPlayerCommand.Execute(0);
            vm.SetCorrectionAmountCommand.Execute(300);
            vm.ApplyCorrectionCommand.Execute(sign);
        }

        async Task Questions(string when)
        {
            foreach (var special in new[] { SpecialityTypesEnum.Cat, SpecialityTypesEnum.Auction, SpecialityTypesEnum.NotSpecial })
                foreach (var type in new[] { QuestionTypeEnum.Text, QuestionTypeEnum.Musical, QuestionTypeEnum.Video })
                {
                    var q = vm.CurrentRoundQuestions[0].Questions.First(x => x.QuestionType == type);
                    var (link, id) = (q.MediaLink, Guid.NewGuid());
                    foreach (var part in new[] { "Question", "Answer" })
                    {
                        var folder = Path.Combine(OfflineRoot, "Media", id.ToString(), part);
                        Directory.CreateDirectory(folder);
                        File.Copy(Path.Combine(AppContext.BaseDirectory, "Resources", "Videos", "Cat.wmv"), Path.Combine(folder, "a.wmv"));
                    }
                    (q.MediaLink, q.SpecialityType) = (id.ToString(), special);
                    vm.OpenQuestionCommand.Execute(q);
                    Check(vm.IsQuestion && vm.CurrentQuestion == q, $"{when}: a {special} {type} question opens");
                    vm.CloseSpecialIntroCommand.Execute(null);
                    if (type != QuestionTypeEnum.Text) vm.PlayMediaInQuestionCommand.Execute(MultimediaForEnum.Question);
                    vm.ShowAnswerCommand.Execute(null);
                    Check(vm.IsAnswerShown, $"{when}: a {special} {type} question shows its answer");
                    vm.CloseQuestionCommand.Execute(null);
                    (q.MediaLink, q.SpecialityType) = (link, SpecialityTypesEnum.NotSpecial);
                }
            await Step(300);
        }
    }

    /// <summary>
    /// Two questions of the same type one after the other keep the same view: nothing of the first one, neither its sound nor
    /// its picture, may be in the second, which has no file of its own yet when it opens.
    /// </summary>
    private static async Task SameTypeTwice(GameViewModel vm)
    {
        var resources = Path.Combine(AppContext.BaseDirectory, "Resources");
        foreach (var (type, view, role, file) in new (QuestionTypeEnum, Type, MediaRole?, string)[]
                 {
                     (QuestionTypeEnum.Musical, typeof(MusicalQuestion), MediaRole.Music, Path.Combine(resources, "Sounds", "FinalTime.wav")),
                     (QuestionTypeEnum.Video, typeof(VideoQuestion), MediaRole.Video, Path.Combine(resources, "Videos", "Cat.wmv")),
                     (QuestionTypeEnum.Picture, typeof(PictureQuestion), null, ""), (QuestionTypeEnum.Text, typeof(TextQuestion), null, ""),
                 })
        {
            var (first, second) = (Of(0), Of(1));
            Question Of(int topic) => vm.CurrentRoundQuestions[topic].Questions.First(q => q.QuestionType == type);
            var links = (first.MediaLink, second.MediaLink);
            first.MediaLink = Guid.NewGuid().ToString();
            second.MediaLink = Guid.NewGuid().ToString(); // no files
            var folder = Directory.CreateDirectory(Path.Combine(OfflineRoot, "Media", first.MediaLink, "Question")).FullName;
            if (role != null) File.Copy(file, Path.Combine(folder, "first" + Path.GetExtension(file)));
            if (type == QuestionTypeEnum.Picture)
            {
                var pixels = new RenderTargetBitmap(80, 60, 96, 96, PixelFormats.Pbgra32);
                using var picture = File.Create(Path.Combine(folder, "first.png"));
                new PngBitmapEncoder { Frames = { BitmapFrame.Create(pixels) } }.Save(picture);
            }

            vm.OpenQuestionCommand.Execute(first);
            await Step(200);
            Check(Views().Contains(view.Name), $"{type}: its view is on the play screen (got {Views()})");
            if (role is { } r)
            {
                vm.PlayMediaInQuestionCommand.Execute(MultimediaForEnum.Question);
                await WaitFor(() => Player(r) is { Source: not null, NaturalDuration.HasTimeSpan: true }, $"{type}: the first one plays");
            }
            if (type == QuestionTypeEnum.Picture) Check(vm.ImageSourceQuestion != null, "the first picture is shown");
            vm.CloseQuestionCommand.Execute(null);

            vm.OpenQuestionCommand.Execute(second);
            await Step(400);
            Check(Views().Contains(view.Name), $"{type} again: its view is on the play screen (got {Views()})");
            if (role is { } again) Check(Player(again)?.Source == null, $"{type} again: nothing of the question before (got {Player(again)?.Source})");
            Check(vm.ImageSourceQuestion == null, $"{type} again: no picture of the question before");
            if (type == QuestionTypeEnum.Text) Check(Texts("TextQuestion").Contains(second.QuestionText) && !Texts("TextQuestion").Contains(first.QuestionText), "the second text, not the first");
            vm.CloseQuestionCommand.Execute(null);
            (first.MediaLink, second.MediaLink, first.NotYetAsked, second.NotYetAsked) = (links.Item1, links.Item2, true, true);
        }
    }

    /// <summary>What nobody expected fails in the middle of the game, once and then again and again: the host sees it, no box, the game goes on.</summary>
    private static async Task ErrorsAreShown(GameViewModel vm)
    {
        _expectedError = "an error made by the smoke run";
        _ = Application.Current.Dispatcher.BeginInvoke(new Action(() => throw new InvalidOperationException(_expectedError)));
        await Step(300);
        var strip = Texts("ErrorStripPanel");
        Check(strip.Any(t => t.EndsWith(_expectedError)), $"an unexpected error is on the strip of the cockpit (got {string.Join(" | ", strip)})");
        Check(vm.GameLog.Count(e => e.Text.Contains(_expectedError)) == 1, "and in the game log");
        SaveScreenshot("CockpitWindow", Path.Combine(ThemeShots, "cockpit-error.png"));

        Check(strip.Any(t => t.Contains("ErrorsAreShown") && !t.Contains('<')), $"with the name of the method it happened in (got {string.Join(" | ", strip)})");

        // The same place fails again and again, in a command this time.
        var broken = new SvoyaIgra.Game.ViewModels.Helpers.RelayCommand(_ => throw new InvalidOperationException(_expectedError));
        for (var i = 0; i < 5; i++) _ = Application.Current.Dispatcher.BeginInvoke(new Action(() => broken.Execute(null)));
        await Step(300);
        Check(Texts("ErrorStripPanel").Any(t => t.EndsWith("x)")) && vm.GameLog.Count(e => e.Text.Contains(_expectedError)) == 1,
            $"what keeps failing counts up and does not flood the log (got {string.Join(" | ", Texts("ErrorStripPanel"))}, {vm.GameLog.Count} lines)");

        App.ServiceProvider.GetRequiredService<HostMessages>().DismissCommand.Execute(null);
        await Step(200);
        Check(Texts("ErrorStripPanel").Count == 0, "✕ puts the strip away");
        _expectedError = null;
    }

    /// <summary>The cockpit's hint who chooses the next question, through a round and into the next one.</summary>
    private static async Task WhoChooses(GameViewModel vm, QuestionsSetupViewModel setup)
    {
        const int red = 0, green = 1, blue = 2, yellow = 3;
        setup.GetTestQuestionsCommand.Execute(null);
        vm.OpenPresentScreenCommand.Execute(null);
        await Step(500);
        vm.StartGameCommand.Execute(null);
        var mode = vm.PlayerSelectionMode;
        vm.PlayerSelectionMode = PlayerSelectionModeEnum.Manual;
        vm.AutoCloseQuestionOnPositiveAnswer = false;
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FirstRound);
        await Expect("a new game, nobody has points", "you decide", red, green, blue, yellow);

        await Play(SpecialityTypesEnum.NotSpecial, (green, "+"));
        await Expect("the right answer", "answered last", green);
        await Play(SpecialityTypesEnum.NotSpecial);
        await Expect("nobody answered", "answered last", green);
        await Play(SpecialityTypesEnum.NotSpecial, (blue, "-"), (yellow, "-"));
        await Expect("two wrong answers", "answered last", yellow);
        await Play(SpecialityTypesEnum.DailyDouble, (yellow, "-"));
        await Expect("a wrong answer to a Daily Double", "answered last", yellow);
        await Play(SpecialityTypesEnum.Cat, (red, ""));
        await Expect("a Cat closed without a score", "answered last", red);
        vm.SelectCorrectionPlayerCommand.Execute(blue);
        vm.SetCorrectionAmountCommand.Execute(5000);
        vm.ApplyCorrectionCommand.Execute("-");
        await Expect("a correction", "answered last", red);
        SaveScreenshot("CockpitWindow", Path.Combine(ThemeShots, "cockpit-chooser.png"));
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.SecondRound);
        await Expect("round 2", "starts the round", blue);

        vm.PlayerSelectionMode = mode;
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.PreGame);
        vm.ClosePresentScreenCommand.Execute(null);
        await Step(300);

        async Task Play(SpecialityTypesEnum special, params (int Player, string Sign)[] answers)
        {
            var q = vm.CurrentRoundQuestions.SelectMany(t => t.Questions).First(x => x.NotYetAsked && x.QuestionType == QuestionTypeEnum.Text);
            q.SpecialityType = special;
            vm.OpenQuestionCommand.Execute(q);
            Check(!vm.IsChooserShown, "no hint who chooses while a question is open");
            if (special == SpecialityTypesEnum.DailyDouble) Check(vm.SpecialTitle.Contains(vm.Players[yellow].Name), $"a Daily Double names whose turn it was (got '{vm.SpecialTitle}')");
            vm.CloseSpecialIntroCommand.Execute(null);
            foreach (var (player, sign) in answers)
            {
                if (special == SpecialityTypesEnum.NotSpecial) vm.SelectPlayerCommand.Execute(player);
                else vm.ChooseSpecialPlayerCommand.Execute(player);
                if (sign != "") vm.ChangePlayerScoreCommand.Execute(sign);
            }
            await Step(100);
            vm.CloseQuestionCommand.Execute(null);
            q.SpecialityType = SpecialityTypesEnum.NotSpecial;
        }

        async Task Expect(string when, string reason, params int[] players)
        {
            await Step(200);
            var cue = Texts("ChooserCue");
            var names = players.Select(p => vm.Players[p].Name).ToList();
            Check(vm.Players.Select(p => p.Name).Where(cue.Contains).SequenceEqual(names) && cue.Any(t => t.Contains(reason)),
                $"who chooses after {when}: {string.Join(", ", names)} ({reason}); got {string.Join(" | ", cue)}");
        }
    }

    private static Window PlayScreen() => Application.Current.Windows.Cast<Window>().Single(w => w.GetType().Name == "PlayScreenWindow");

    private static IEnumerable<T> Descendants<T>(DependencyObject d) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var child = VisualTreeHelper.GetChild(d, i);
            if (child is T hit) yield return hit;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }

    /// <summary>
    /// The answer has a kind of its own: a text question answered with a picture, a picture with a sound, a musical one with a
    /// video, a video with nothing but text. The files are made in the store of this run.
    /// </summary>
    private static async Task AnswerScreens(GameViewModel vm, Func<string, Task> shot, string theme)
    {
        var picture = Path.Combine(OfflineRoot, "answer.png");
        if (!File.Exists(picture))
        {
            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen()) dc.DrawRectangle(new LinearGradientBrush(Colors.Bisque, Colors.SeaGreen, 60), null, new Rect(0, 0, 1000, 700));
            var pixels = new RenderTargetBitmap(1000, 700, 96, 96, PixelFormats.Pbgra32);
            pixels.Render(drawing);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(pixels) } };
            using var file = File.Create(picture);
            png.Save(file);
        }
        var resources = Path.Combine(AppContext.BaseDirectory, "Resources");
        foreach (var (type, answerFile, media, screen) in new[]
                 {
                     (QuestionTypeEnum.Text, picture, MediaType.Image, "answer-picture"),
                     (QuestionTypeEnum.Picture, Path.Combine(resources, "Sounds", "FinalTime.wav"), MediaType.Audio, "answer-sound"),
                     (QuestionTypeEnum.Musical, Path.Combine(resources, "Videos", "Cat.wmv"), MediaType.Video, "answer-video"),
                     (QuestionTypeEnum.Video, null, MediaType.None, "answer-text"),
                 })
        {
            var q = vm.CurrentRoundQuestions[2].Questions.First(x => x.QuestionType == type);
            var (link, answer) = (q.MediaLink, q.QuestionAnswer);
            q.MediaLink = Guid.NewGuid().ToString();
            q.QuestionAnswer = media == MediaType.None ? "Нева" : "Санкт-Петербург, Нева, Пётр Первый"; // one word must not fill the screen
            if (answerFile != null)
            {
                var folder = Directory.CreateDirectory(Path.Combine(OfflineRoot, "Media", q.MediaLink, "Answer")).FullName;
                File.Copy(answerFile, Path.Combine(folder, "answer" + Path.GetExtension(answerFile)));
            }
            vm.OpenQuestionCommand.Execute(q);
            await Step(200);
            Check(!Views().Contains("AnswerScreen") && vm.AnswerMedia == media, $"{theme}: a {type} question whose answer is {media} (got {vm.AnswerMedia})");
            vm.ShowAnswerCommand.Execute(null);
            // The Windows player sometimes fails on a good file and the game tries once more: within 6 s it must play. A position
            // alone says nothing, for a moment it is the one of the file before: it has to move on, twice, in a file that is open.
            var (at, moves) = (TimeSpan.Zero, 0);
            for (var i = 0; i < 30 && media is MediaType.Audio or MediaType.Video && moves < 2; i++)
            {
                await Step(200);
                var now = Player(MediaRole.Answer) is { Source: not null, NaturalDuration.HasTimeSpan: true } player ? player.Position : TimeSpan.Zero;
                moves = now > at && at > TimeSpan.Zero ? moves + 1 : 0;
                at = now;
            }
            await Step(200);
            await shot(screen);
            for (var i = 0; i < 25 && media is MediaType.Audio or MediaType.Video && !(Player(MediaRole.Answer) is { Source: not null } p && p.Position > TimeSpan.Zero); i++) await Step(200); // failed only now: once more, too
            var texts = Texts("AnswerScreen");
            Check(texts.Contains(q.QuestionAnswer) && (vm.AnswerImage != null) == (media == MediaType.Image)
                  && (Player(MediaRole.Answer)?.Source != null) == media is MediaType.Audio or MediaType.Video, $"{theme}, {screen}: the text and the file of the answer (got {string.Join(" | ", texts)}; {string.Join(" | ", vm.GameLog.Take(4).Select(e => e.Text))})");
            if (media is MediaType.Audio or MediaType.Video)
                Check(Player(MediaRole.Answer)!.NaturalDuration.HasTimeSpan && Player(MediaRole.Answer)!.Position > TimeSpan.Zero, $"{theme}, {screen}: it plays (at {Player(MediaRole.Answer)!.Position})");
            var panel = Descendants<AnswerScreen>(PlayScreen()).First();
            Check(Descendants<FittedTextBlock>(panel).All(t => t.FontSize <= 96), $"{theme}, {screen}: a short answer keeps a normal size");
            var cut = Descendants<FrameworkElement>(panel).Where(e => e.IsVisible && e is Image or MediaElement or FittedTextBlock
                && e.TransformToAncestor(panel).TransformBounds(new Rect(e.RenderSize)) is var r && (r.Top < 0 || r.Bottom > 874)).Select(e => e.GetType().Name).ToList();
            Check(cut.Count == 0, $"{theme}, {screen}: everything stays inside (outside: {string.Join(", ", cut)})");
            vm.CloseQuestionCommand.Execute(null);
            (q.MediaLink, q.QuestionAnswer, q.NotYetAsked) = (link, answer, true);
        }
    }

    /// <summary>
    /// A Cat and an Auction of every type: only the intro and the players are on the screen, from the first moment to after
    /// the end of the video, and nothing of the question.
    /// </summary>
    private static async Task IntrosHideTheQuestion(GameViewModel vm)
    {
        foreach (var special in new[] { SpecialityTypesEnum.Cat, SpecialityTypesEnum.Auction })
            foreach (var q in vm.CurrentRoundQuestions[5].Questions.Concat(vm.CurrentRoundQuestions[4].Questions.Take(1)).ToList())
            {
                q.SpecialityType = special;
                vm.OpenQuestionCommand.Execute(q);
                var seen = new HashSet<string>();
                async Task Look()
                {
                    await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
                    var names = vm.Players.SelectMany(p => new[] { p.Name, p.Score.ToString() }).ToHashSet();
                    foreach (var t in Descendants<TextBlock>(PlayScreen()).Where(t => t.IsVisible && t.Text != "" && !names.Contains(t.Text))) seen.Add(t.Text);
                }
                for (var i = 0; i < 8; i++) { await Look(); await Step(40); }
                if (q.QuestionType == QuestionTypeEnum.Text)
                {
                    await WaitFor(() => Player(MediaRole.Special)!.NaturalDuration.HasTimeSpan, "the intro video opens");
                    Player(MediaRole.Special)!.Position = Player(MediaRole.Special)!.NaturalDuration.TimeSpan;
                    await Step(400);
                    await Look();
                }
                Check(seen.Count == 0, $"{special}/{q.QuestionType}: no text on the screen during the intro (got {string.Join(" | ", seen)})");
                vm.CloseQuestionCommand.Execute(null);
                q.SpecialityType = SpecialityTypesEnum.NotSpecial;
                q.NotYetAsked = true;
            }
    }

    /// <summary>
    /// Bad files of an answer: damaged ones and unknown kinds. The text is shown alone, the log says why, no message box
    /// comes over the game (the watchdog of the smoke counts one as a failure).
    /// </summary>
    private static async Task BadAnswerFiles(GameViewModel vm)
    {
        foreach (var (type, name, said) in new[]
                 {
                     (QuestionTypeEnum.Text, "damaged.png", "cannot be read"), (QuestionTypeEnum.Picture, "damaged.mp4", "cannot be played"),
                     (QuestionTypeEnum.Musical, "damaged.mp3", "cannot be played"), (QuestionTypeEnum.Text, "notes.psd", "unknown kind of file"),
                 })
        {
            var q = vm.CurrentRoundQuestions[2].Questions.First(x => x.QuestionType == type);
            var link = q.MediaLink;
            q.MediaLink = Guid.NewGuid().ToString();
            var folder = Directory.CreateDirectory(Path.Combine(OfflineRoot, "Media", q.MediaLink, "Answer")).FullName;
            File.WriteAllText(Path.Combine(folder, name), "this is not what the name says");
            vm.OpenQuestionCommand.Execute(q);
            await Step(200);
            vm.ShowAnswerCommand.Execute(null);
            await WaitFor(() => vm.GameLog.Any(e => e.Text.Contains(name) && e.Text.Contains(said)), $"{name}: the log says why the file is not shown");
            await Step(300);
            Check(vm.IsAnswerShown && vm.AnswerMedia == MediaType.None && Texts("AnswerScreen").Contains(q.QuestionAnswer), $"{name}: the answer is its text alone (got {vm.AnswerMedia}, {string.Join(" | ", Texts("AnswerScreen"))})");
            vm.CloseQuestionCommand.Execute(null);
            (q.MediaLink, q.NotYetAsked) = (link, true);
        }
        await Step(2500); // the watchdog looks for message boxes every 2 s
    }

    /// <summary>
    /// The intros of the game, the rounds, a Cat and an Auction: the videos, or in a theme with drawn intros the scenes,
    /// which move, while the video plays unseen for its sound (without the sponsor of the first two).
    /// </summary>
    private static async Task Intros(GameViewModel vm, string theme)
    {
        var drawn = App.ServiceProvider.GetRequiredService<PlayScreenThemeService>().Current.DrawnIntros;
        StudioIntro? Scene() => Descendants<StudioIntro>(PlayScreen()).FirstOrDefault(i => i.IsVisible);
        byte[] Pixels()
        {
            var screen = PlayScreen();
            var bitmap = new RenderTargetBitmap((int)screen.ActualWidth, (int)screen.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(screen);
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            return pixels;
        }
        async Task Look(StudioIntroKind kind, MediaElement video, double sponsor)
        {
            await Step(700);
            Check((video.Source != null || kind == StudioIntroKind.DailyDouble) && (Scene()?.Kind == kind) == drawn && (Scene() == null) == !drawn, $"{theme}: {kind}: {(drawn ? "the drawn intro" : "the video")} (got {Scene()?.Kind})");
            if (!drawn) return;
            for (var i = 0; i < 25 && video.Position.TotalSeconds < sponsor; i++) await Step(200); // opened and moved past the sponsor
            Check(video.Position.TotalSeconds >= sponsor, $"{theme}: {kind}: its sound plays{(sponsor > 0 ? ", without the sponsor" : "")} (at {video.Position})");
            var before = Pixels();
            for (var i = 1; i <= 4; i++)
            {
                SaveScreenshot("PlayScreenWindow", Path.Combine(ThemeShots, $"{theme}-intro-{kind}-{i}.png"));
                await Step(650);
            }
            Check(!Pixels().SequenceEqual(before), $"{theme}: {kind}: it moves");
        }
        foreach (var (phase, kind, sponsor) in new[]
                 {
                     (GamePhaseEnum.GameIntro, StudioIntroKind.Game, 5.0), (GamePhaseEnum.FirstRoundIntro, StudioIntroKind.Round1, 0), (GamePhaseEnum.SecondRoundIntro, StudioIntroKind.Round2, 0),
                     (GamePhaseEnum.ThirdRoundIntro, StudioIntroKind.Round3, 0), (GamePhaseEnum.FinalRoundIntro, StudioIntroKind.Final, 4.5),
                 })
        {
            vm.ChangeGamePhaseCommand.Execute(phase);
            await Look(kind, Player(MediaRole.Intro)!, sponsor);
        }
        vm.ChangeGamePhaseCommand.Execute(GamePhaseEnum.FirstRound);
        foreach (var (special, kind) in new[] { (SpecialityTypesEnum.Cat, StudioIntroKind.Cat), (SpecialityTypesEnum.Auction, StudioIntroKind.Auction), (SpecialityTypesEnum.DailyDouble, StudioIntroKind.DailyDouble) })
        {
            var q = vm.CurrentRoundQuestions[4].Questions[0];
            q.SpecialityType = special;
            vm.OpenQuestionCommand.Execute(q);
            await Look(kind, Player(MediaRole.Special)!, 0);
            vm.CloseQuestionCommand.Execute(null);
            (q.SpecialityType, q.NotYetAsked) = (SpecialityTypesEnum.NotSpecial, true);
        }
        await Step(200);
        Check(Scene() == null, $"{theme}: no scene is left behind");
    }

    /// <summary>A picture question: the colour behind it is there only with the picture, not under the topic and price or the board.</summary>
    private static async Task PictureScreen(GameViewModel vm, Func<string, Task> shot, string theme)
    {
        Border Behind() => Descendants<Border>(PlayScreen()).First(b => b.Name == "BehindPicture");
        var q = vm.CurrentRoundQuestions[4].Questions.First(x => x.QuestionType == QuestionTypeEnum.Picture);
        var pixels = new RenderTargetBitmap(1000, 700, 96, 96, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen()) dc.DrawRectangle(new LinearGradientBrush(Colors.Bisque, Colors.SaddleBrown, 60), null, new Rect(0, 0, 1000, 700));
        pixels.Render(drawing);
        vm.QuestionIntroSeconds = 1;
        vm.OpenQuestionCommand.Execute(q);
        vm.ImageSourceQuestion = pixels;
        await Step(200);
        Check(!Behind().IsVisible, $"{theme}: nothing of the picture under its topic and price");
        await WaitFor(() => !vm.IntroTime.IsRunning, "the topic and price give way to the picture");
        await shot("picture");
        Check(Behind().IsVisible && (Behind().Background is LinearGradientBrush) == (theme == "Jeopardy"), $"{theme}: {(theme == "Jeopardy" ? "a gradient" : "the background of the theme")} behind the picture (got {Behind().Background})");
        vm.CloseQuestionCommand.Execute(null);
        vm.QuestionIntroSeconds = 0;
        q.NotYetAsked = true;
        await Step(100);
        Check(!Behind().IsVisible, $"{theme}: the board has its own background again");
    }

    /// <summary>
    /// A question with 4 and with 3 options, long ones, one struck out, the right one lit, and with a picture: the options
    /// have one size and place whatever is in them, and every text stays inside.
    /// </summary>
    private static async Task OptionsScreens(GameViewModel vm, Func<string, Task> shot, string theme)
    {
        var q = vm.CurrentRoundQuestions[5].Questions[0];
        var (text, answer) = (q.QuestionText, q.QuestionAnswer);
        Check(q.QuestionType == QuestionTypeEnum.Choice, "the test questions have one with options");
        async Task Open(string questionText, string right, int count, string screen, ImageSource? picture = null)
        {
            (q.QuestionText, q.QuestionAnswer) = (questionText, right);
            vm.OpenQuestionCommand.Execute(q);
            if (picture != null) vm.ImageSourceQuestion = picture;
            await shot(screen);
            var panel = Descendants<ContentControl>(PlayScreen()).First(c => c.IsVisible && c is { ActualWidth: 1840, ActualHeight: 870 });
            var boxes = Descendants<Border>(panel).Where(b => b.IsVisible && b.DataContext is ChoiceOption && b.Width == 720).ToList();
            var tops = boxes.Select(b => b.TransformToAncestor(panel).Transform(new Point())).ToList();
            Check(boxes.Count == count && boxes.All(b => b is { ActualWidth: 720, ActualHeight: 172 }) && tops.All(p => p.X == tops[0].X && p.Y >= 0 && p.Y + 172 <= 870),
                $"{theme}, {screen}: {count} options of one size in a column (got {string.Join("; ", tops)})");
            var outside = Descendants<FittedTextBlock>(panel).Where(t => t.IsVisible && (t.ActualHeight > t.BoxHeight + 1
                || t.TransformToAncestor(panel).TransformBounds(new Rect(t.RenderSize)) is var r && (r.Top < 0 || r.Bottom > 874 || r.Right > 1840))).Select(t => t.Text).ToList();
            Check(outside.Count == 0, $"{theme}, {screen}: every text stays inside (outside: {string.Join(" | ", outside)})");
        }
        await Open("Самая длинная река?\nA) Нил\nB) Амазонка\nC) Волга\nD) Янцзы", "Амазонка", 4, "options");
        vm.PlayerSelectionMode = PlayerSelectionModeEnum.Manual;
        vm.SelectPlayerCommand.Execute(0);
        vm.ScoreBoardText = "100";
        vm.ChooseOption(2);
        await Step(200);
        var places = Descendants<Border>(PlayScreen()).Where(b => b is { IsVisible: true, Width: 720, DataContext: ChoiceOption }).Select(b => ((ChoiceOption)b.DataContext).Letter).ToList();
        Check(vm.ChoiceOptions[2].IsStruck && places.Count == 3 && !places.Contains(vm.ChoiceOptions[2].Letter), $"{theme}: a wrong option is no longer on the play screen (got {string.Join(" ", places)})");
        vm.ShowChoiceAnswerCommand.Execute(null);
        await shot("options-answer");
        Check(vm.ChoiceOptions[1].IsRevealed, $"{theme}: Show answer lights the right option up");
        vm.CloseQuestionCommand.Execute(null);
        await Open($"{LongQuestion}\n1) {LongTopic}\n2) Рождественские и новогодние традиции\n3) Нет", "Нет", 3, "options-long");
        vm.CloseQuestionCommand.Execute(null);
        var drawing = new DrawingImage(new GeometryDrawing(Brushes.SeaGreen, new Pen(Brushes.White, 6), new RectangleGeometry(new Rect(0, 0, 800, 600))));
        await Open("Чей это флаг, если посмотреть на него очень внимательно?\nA) Чехия\nB) Польша\nC) Австрия\nD) Словакия", "A", 4, "options-picture", drawing);
        vm.CloseQuestionCommand.Execute(null);
        vm.PlayerSelectionMode = PlayerSelectionModeEnum.Auto;
        (q.QuestionText, q.QuestionAnswer, q.NotYetAsked) = (text, answer, true);
    }

    /// <summary>A series of three pictures: one after another, then all of them together with their numbers, and no fourth place.</summary>
    private static async Task SeriesScreen(GameViewModel vm, Func<string, Task> shot, string theme)
    {
        var q = vm.CurrentRoundQuestions[2].Questions.First(x => x.QuestionType == QuestionTypeEnum.PictureSeries);
        var link = q.MediaLink;
        q.MediaLink = Guid.NewGuid().ToString();
        var folder = Directory.CreateDirectory(Path.Combine(OfflineRoot, "Media", q.MediaLink, "Question")).FullName;
        foreach (var (color, i) in new[] { Colors.IndianRed, Colors.SeaGreen, Colors.SteelBlue }.Select((c, i) => (c, i + 1)))
        {
            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, 800, 600));
            var pixels = new RenderTargetBitmap(800, 600, 96, 96, PixelFormats.Pbgra32);
            pixels.Render(drawing);
            using var file = File.Create(Path.Combine(folder, $"{i}.png"));
            new PngBitmapEncoder { Frames = { BitmapFrame.Create(pixels) } }.Save(file);
        }
        vm.OpenQuestionCommand.Execute(q);
        await Step(200);
        Check(vm.PictureSeriesBitmaps.Count == 3 && vm.CurrentInPictureSeries == vm.PictureSeriesBitmaps[0], $"{theme}: a series of three pictures starts with the first");
        for (var i = 0; i < 3; i++) vm.NextInPictureSeriesCommand.Execute(null);
        await shot("series-end");
        var view = Descendants<PictureSeriesQuestion>(PlayScreen()).First(v => v.IsVisible);
        var pictures = Descendants<Image>(view).Where(i => i is { IsVisible: true, Source: not null }).ToList();
        var numbers = Descendants<TextBlock>(view).Where(t => t.IsVisible).Select(t => t.Text).ToList();
        var places = pictures.Select(i => i.TransformToAncestor(view).Transform(new Point())).ToList();
        Check(pictures.Count == 3 && numbers.SequenceEqual(["1", "2", "3"]) && places.Distinct().Count() == 3 && pictures.All(i => i.ActualWidth == pictures[0].ActualWidth),
            $"{theme}: at the end the three pictures of one size with their numbers (got {pictures.Count}, {string.Join(" ", numbers)}, {string.Join("; ", places)})");
        // From the end of a room: at least 40 of the 1080 lines of the screen.
        var heights = Descendants<TextBlock>(view).Where(t => t.IsVisible).Select(t => t.TransformToAncestor(PlayScreen()).TransformBounds(new Rect(t.RenderSize)).Height / PlayScreen().ActualHeight * 1080).ToList();
        Check(heights.All(h => h >= 40), $"{theme}: the numbers of the pictures can be read (heights {string.Join(", ", heights.Select(h => h.ToString("0")))})");
        vm.CloseQuestionCommand.Execute(null);
        (q.MediaLink, q.NotYetAsked) = (link, true);
    }

    private static async Task ThemeScreens(GameViewModel vm, Question text, string theme)
    {
        async Task Shot(string screen)
        {
            await Step(350);
            SaveScreenshot("PlayScreenWindow", Path.Combine(ThemeShots, $"{theme}-{screen}.png"));
        }
        void Go(GamePhaseEnum phase) => vm.ChangeGamePhaseCommand.Execute(phase);

        Go(GamePhaseEnum.PreGame); await Shot("pregame");
        Go(GamePhaseEnum.FirstRound); await Shot("board");
        CheckCells($"{theme}, round 1");
        Go(GamePhaseEnum.ThirdRound); await Shot("board3");
        CheckCells($"{theme}, round 3");
        Go(GamePhaseEnum.FirstRound);
        vm.QuestionIntroSeconds = 3;
        vm.OpenQuestionCommand.Execute(text);
        await Step(300);
        var from = vm.IntroTime.SecondsLeft;
        SaveScreenshot("CockpitWindow", Path.Combine(ThemeShots, "cockpit-wait.png"));
        await Shot("intro");
        await WaitFor(() => !vm.IntroTime.IsRunning || vm.IntroTime.SecondsLeft < from, "the cockpit counts the seconds down");
        await WaitFor(() => !vm.IntroTime.IsRunning, "the topic and price give way to the question");
        Check(vm.IsTimeToRead, $"{theme}: the cockpit says to read the question");
        await Shot("question");
        SaveScreenshot("CockpitWindow", Path.Combine(ThemeShots, "cockpit-read.png"));
        vm.DismissQuestionPanelCommand.Execute(null);
        await Step(200);
        Check(Texts("ReadingCue").Contains("▶ Read the question"), $"{theme}: also with the question panel hidden");
        SaveScreenshot("CockpitWindow", Path.Combine(ThemeShots, "cockpit-read-no-panel.png"));
        vm.ShowQuestionPanelCommand.Execute(null);
        vm.SetReadyForAnswersCommand.Execute(null); await Shot("ready");
        Check(!vm.IsTimeToRead && vm.HasReadingCue, $"{theme}: after Ready there is nothing more to read");
        vm.CloseQuestionCommand.Execute(null);
        vm.QuestionIntroSeconds = 0;
        text.NotYetAsked = true;
        // Two special questions and a musical one.
        foreach (var (special, screen, price) in new[] { (SpecialityTypesEnum.Cat, "cat", 0), (SpecialityTypesEnum.Auction, "auction", 1) })
        {
            var q = vm.CurrentRoundQuestions[4].Questions[price];
            q.SpecialityType = special;
            vm.OpenQuestionCommand.Execute(q); await Shot(screen);
            var shown = Texts("SpecialQuestionIntro").Where(t => t != "").ToList();
            Check(theme != "2024" ? shown.Count == 0 : special == SpecialityTypesEnum.Cat ? shown.Count == 0 : shown.Count == 1,
                $"{theme}: a cat hides its topic, an auction shows it beside the pictogram (got {string.Join(", ", shown)})");
            Check(Player(MediaRole.Special)!.Source != null, $"{theme}: the {screen} plays its video, at least for the sound");
            vm.CloseQuestionCommand.Execute(null);
            q.SpecialityType = SpecialityTypesEnum.NotSpecial;
            q.NotYetAsked = true;
        }
        var daily = vm.CurrentRoundQuestions[4].Questions[1];
        daily.SpecialityType = SpecialityTypesEnum.DailyDouble;
        vm.OpenQuestionCommand.Execute(daily); await Step(900); await Shot("daily-double");
        var words = Texts("SpecialQuestionIntro").Where(t => t != "").ToList();
        Check(words.SequenceEqual(theme == "TV studio" ? [] : ["DAILY DOUBLE"]), // there the name is drawn
            $"{theme}: a daily double shows its name only (got {string.Join(", ", words)})");
        vm.CloseQuestionCommand.Execute(null);
        daily.SpecialityType = SpecialityTypesEnum.NotSpecial;
        daily.NotYetAsked = true;
        var music = vm.CurrentRoundQuestions[4].Questions.First(q => q.QuestionType == QuestionTypeEnum.Musical);
        vm.OpenQuestionCommand.Execute(music);
        await Shot("music");
        // The clef turns, in a theme with pictograms the record: seen at two moments.
        var turning = Descendants<Canvas>(PlayScreen()).First(c => c.IsVisible && c.Name is "Clef" or "Record").RenderTransform;
        Check((turning is RotateTransform) == (theme == "2024"), $"{theme}: {(theme == "2024" ? "a record" : "a clef")} for a musical question (got {turning.GetType().Name})");
        var then = turning.Value;
        await Step(700);
        Check(turning.Value != then, $"{theme}: it turns ({then} -> {turning.Value})");
        await Shot("music-later");
        vm.CloseQuestionCommand.Execute(null);
        music.NotYetAsked = true;
        await PictureScreen(vm, Shot, theme);
        await SeriesScreen(vm, Shot, theme);
        await AnswerScreens(vm, Shot, theme);
        await OptionsScreens(vm, Shot, theme);
        Go(GamePhaseEnum.TopicsPreview); await Step(3500); await Shot("preview");
        Go(GamePhaseEnum.FinalRound);
        if (vm.Final.Topics.All(t => !t.IsStruck)) vm.Final.Strike(1);
        await Shot("strike");
        CheckTopics();
        var struck = vm.Final.Topics.Where(t => !t.IsStruck).Skip(1).Select(t => t.TopicOrder).ToList();
        foreach (var topic in struck) vm.Final.Strike(topic);
        await Shot("last");
        CheckTopics();
        // The final's steps: the topic, the question, the answer. Then every topic back for the next theme.
        var finals = vm.Final.Topics.Select(t => t.Question).ToList();
        vm.Final.Open(); await Shot("final-topic");
        foreach (var row in vm.Final.Bets.Where(r => r.IsPlaying)) row.Bet = row.Score;
        vm.Final.GoStep(FinalStage.Question); await Shot("final-question");
        vm.Final.GoStep(FinalStage.Time); await Shot("final-time");
        vm.Final.GoStep(FinalStage.Answer); await Shot("final-answer");
        Go(GamePhaseEnum.PreGame);
        foreach (var final in finals) final.NotYetAsked = true;
        vm.Final.Reset();
        vm.Final.SetTopics(finals);
        Go(GamePhaseEnum.Results); await Shot("results");
        vm.History.ToggleCommand.Execute(null); await Shot("history");
        vm.History.ToggleCommand.Execute(null);
        Go(GamePhaseEnum.FirstRound);
        vm.StartButtonTestCommand.Execute(null); await Shot("buttontest");
        vm.EndButtonTestCommand.Execute(null);
        await Step(200);

        void CheckTopics()
        {
            var shown = Descendants<TextBlock>(PlayScreen()).Where(t => t.IsVisible && t.DataContext is FinalTopic).Select(t => (FinalTopic)t.DataContext).Distinct().ToList();
            Check(shown.Count > 0 && shown.SequenceEqual(vm.Final.Topics.Where(t => !t.IsStruck)), $"{theme}: only the final topics that are left are on the play screen (got {string.Join(", ", shown.Select(t => t.Name))})");
        }
    }
}
