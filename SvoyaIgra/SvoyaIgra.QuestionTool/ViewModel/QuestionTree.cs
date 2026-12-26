using CommunityToolkit.Mvvm.ComponentModel;
using FontAwesome.Sharp;
using SvoyaIgra.Dal.Dto;
using SvoyaIgra.QuestionTool.Services;
using SvoyaIgra.Shared.Entities;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.QuestionTool.ViewModel;

public partial class TopicNode(BankTopicDto topic, IReadOnlyList<QuestionNode> questions) : ObservableObject
{
    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Its name, language or rounds are changed and not saved.</summary>
    [ObservableProperty]
    private bool _hasDraft;

    public int Id { get; } = topic.Id;
    public string Name { get; } = QuestionEditViewModel.NameOf(topic);
    /// <summary>Not in the bank yet.</summary>
    public bool IsNew { get; } = topic.Id < 0;
    public string Counter { get; } = topic.Id < 0 ? "новая" : topic.Difficulty == TopicDifficulty.Final
        ? BankCounts.KindName(topic.Difficulty) : $"{BankCounts.LevelsWithQuestions(topic)} / {BoardRules.LevelsCount}";
    public bool IsIncomplete { get; } = BankCounts.IsIncomplete(topic);

    /// <summary>Those the filters leave.</summary>
    public IReadOnlyList<QuestionNode> Questions { get; } = questions;
}

public partial class QuestionNode(BankQuestionDto question, string topicName) : ObservableObject
{
    [ObservableProperty]
    private bool _lacksMedia;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Something is written and not saved.</summary>
    [ObservableProperty]
    private bool _hasDraft;

    /// <summary>What is not saved was written by an agent.</summary>
    [ObservableProperty]
    private bool _isFromAgent;

    /// <summary>Not in the bank yet.</summary>
    public bool IsNew => Question.Id < 0;

    /// <summary>Only for the tree.</summary>
    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private BankQuestionDto _question = question;

    public string TopicName { get; } = topicName;
    public string Price { get; } = BankCounts.PriceOf(question.Difficulty);
    public string TypeName { get; } = BankCounts.TypeName(question.Type);
    public IconChar TypeIcon { get; } = IconOf(question.Type);

    public static IconChar IconOf(QuestionType type) => type switch
    {
        QuestionType.Picture => IconChar.Image,
        QuestionType.PictureSeries => IconChar.Images,
        QuestionType.Musical => IconChar.Music,
        QuestionType.Video => IconChar.Film,
        QuestionType.Choice => IconChar.ListOl,
        _ => IconChar.AlignLeft,
    };
}
