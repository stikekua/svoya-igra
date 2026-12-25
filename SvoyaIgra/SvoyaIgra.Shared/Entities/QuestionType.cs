namespace SvoyaIgra.Shared.Entities;

public enum QuestionType
{
    Text = 1,
    Picture = 2,
    PictureSeries = 3,
    Musical = 4,
    Video = 5,
    /// <summary>A text with 3 or 4 options to choose from; how they are written: <see cref="ChoiceQuestion"/>.</summary>
    Choice = 6,
}
