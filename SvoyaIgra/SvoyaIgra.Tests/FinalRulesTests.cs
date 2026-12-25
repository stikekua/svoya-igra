using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public class FinalRulesTests
{
    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(-300, false)]
    public void Only_a_player_with_points_bets(int score, bool can) => Assert.Equal(can, FinalRules.CanBet(score));

    [Theory]
    [InlineData(null, false)]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void A_bet_is_from_1_to_the_score(int? bet, bool valid) => Assert.Equal(valid, FinalRules.IsBet(bet, 500));

    [Fact]
    public void The_question_waits_for_every_bet()
    {
        Assert.False(FinalRules.CanGo(FinalStage.Bets, FinalStage.Question, betsMissing: true));
        Assert.True(FinalRules.CanGo(FinalStage.Bets, FinalStage.Question, betsMissing: false));
    }

    [Theory]
    [InlineData(FinalStage.Time)]
    [InlineData(FinalStage.Answer)]
    public void The_time_and_the_answer_wait_for_the_question(FinalStage to)
    {
        Assert.False(FinalRules.CanGo(FinalStage.Bets, to, betsMissing: false));
        Assert.True(FinalRules.CanGo(FinalStage.Question, to, betsMissing: false));
    }

    [Theory]
    [InlineData(FinalStage.Question)]
    [InlineData(FinalStage.Time)]
    [InlineData(FinalStage.Answer)]
    public void After_the_question_every_step_is_open_also_when_a_correction_gives_somebody_points(FinalStage from) =>
        Assert.All(Enum.GetValues<FinalStage>(), to => Assert.True(FinalRules.CanGo(from, to, betsMissing: true)));

    [Fact]
    public void Nobody_is_right_or_wrong_during_the_bets() =>
        Assert.Equal([FinalStage.Question, FinalStage.Time, FinalStage.Answer], Enum.GetValues<FinalStage>().Where(FinalRules.CanScore));
}
