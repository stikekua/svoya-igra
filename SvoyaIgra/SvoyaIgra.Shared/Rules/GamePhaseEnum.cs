namespace SvoyaIgra.Shared.Rules;

public enum GamePhaseEnum
{
    PreGame = -1,
    GameIntro = 0,
    FirstRoundIntro = 1,
    FirstRound = 2,
    SecondRoundIntro = 3,
    SecondRound = 4,
    ThirdRoundIntro = 5,
    ThirdRound = 6,
    FinalRoundIntro = 7,
    FinalRound = 8,
    Results = 9,

    Question = 10,

    // Values must stay unique: the screens pick their view by comparing the int value.
    TopicsPreview = 11,

}