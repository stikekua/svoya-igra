using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.Game.ViewModels;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;
using SvoyaIgra.Shared.Themes;

namespace SvoyaIgra.QuestionTool.ViewModel;

/// <summary>Which screen of the game is shown; Nothing: only the note.</summary>
public enum PreviewKind { Nothing, Text, Picture, Options, Music, Answer }

/// <summary>The question under the names the screens of the game bind to.</summary>
public sealed record PreviewQuestion(string TopicName, string QuestionText, string QuestionAnswer, QuestionType QuestionType);

/// <summary>
/// A question as the players will see it. The screens are those of the Game; this stands in for its GameViewModel, so the
/// names of the properties are given by them.
/// </summary>
public partial class PreviewViewModel : ObservableObject
{
    private readonly string? _choiceProblem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Kind), nameof(Note))]
    private bool _isAnswer;

    [ObservableProperty]
    private PlayScreenTheme _theme;

    public IReadOnlyList<PlayScreenTheme> Themes { get; }

    public PreviewQuestion CurrentQuestion { get; }
    public string ChoiceText { get; }
    public IReadOnlyList<ChoiceOption> ChoiceOptions { get; } = [];
    public BitmapImage? ImageSourceQuestion { get; }
    public BitmapImage? AnswerImage { get; }
    public MediaType AnswerMedia { get; }

    /// <param name="themes">Those of the Game on this PC; the chosen one is shown first.</param>
    public PreviewViewModel(BankQuestionDto question, string topicName, ShownFile? questionFile, ShownFile? answerFile, PlayScreenThemeSettings themes)
    {
        CurrentQuestion = new PreviewQuestion(topicName, question.Text, question.Answer, question.Type);
        ChoiceText = question.Text;
        if (question.Type == QuestionType.Choice)
        {
            _choiceProblem = QuestionCheck.ChoiceProblem(question.Type, question.Text, question.Answer);
            if (ChoiceQuestion.Parse(question.Text, question.Answer, out _) is { } choice)
            {
                ChoiceText = choice.Text;
                ChoiceOptions = choice.Options.Select((text, i) => new ChoiceOption(i, text, i == choice.RightIndex)).ToList();
            }
        }
        if (questionFile?.Kind == MediaType.Image) ImageSourceQuestion = Read(questionFile.Path);
        if (answerFile?.Kind == MediaType.Image) AnswerImage = Read(answerFile.Path);
        AnswerMedia = answerFile?.Kind == MediaType.Image && AnswerImage == null ? MediaType.None : answerFile?.Kind ?? MediaType.None;
        Themes = [.. PlayScreenThemes.Ready, .. themes.Mine is { } mine ? [mine] : Array.Empty<PlayScreenTheme>()];
        _theme = Themes.FirstOrDefault(t => t.Name == themes.Current.Name) ?? Themes[0];
    }

    public PreviewKind Kind => ChoiceOptions.Count > 0 ? PreviewKind.Options // the answer lights up among the options
        : IsAnswer ? PreviewKind.Answer
        : CurrentQuestion.QuestionType switch
        {
            QuestionType.Picture or QuestionType.PictureSeries => ImageSourceQuestion == null ? PreviewKind.Nothing : PreviewKind.Picture,
            QuestionType.Musical => PreviewKind.Music,
            QuestionType.Video => PreviewKind.Nothing,
            _ => PreviewKind.Text,
        };

    /// <summary>What the picture of the screen does not say.</summary>
    public string Note => IsAnswer ? AnswerMedia switch
        {
            MediaType.Audio => "Вместе с ответом играет звук",
            MediaType.Video => "Над ответом идёт видео",
            _ => "",
        }
        : CurrentQuestion.QuestionType switch
        {
            QuestionType.Picture => ImageSourceQuestion == null ? "Картинки нет: игроки увидят пустой экран" : "Текст вопроса читает ведущий, на экране его нет",
            QuestionType.PictureSeries => ImageSourceQuestion == null ? "Картинки нет: игроки увидят пустой экран" : "Первая картинка серии, остальные открывает ведущий",
            QuestionType.Musical => "Играет звук, текст вопроса читает ведущий",
            QuestionType.Video => "Видео идёт на весь экран, текст вопроса читает ведущий",
            _ => _choiceProblem == null ? "" : $"Варианты не покажутся: {_choiceProblem}",
        };

    partial void OnIsAnswerChanged(bool value)
    {
        foreach (var option in ChoiceOptions) option.IsRevealed = value && option.IsRight;
    }

    private static BitmapImage? Read(string path)
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            return null; // the card says what is wrong with the file
        }
    }
}
