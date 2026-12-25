using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public class AnswerRulesTests
{
    private static readonly AnswerSituation Right = new(IsRight: true, AutoNext: true);
    private static readonly AnswerSituation Wrong = new(IsRight: false, AutoClose: true, AutoNext: true);

    [Fact]
    public void Right_the_question_stays_open_and_a_second_plus_gives_nothing() =>
        Assert.Equal(new AnswerOutcome(ClearAmount: true), AnswerRules.After(Right));

    [Fact]
    public void Right_with_auto_close_the_question_closes() =>
        Assert.Equal(new AnswerOutcome(Close: true, ClearAmount: true), AnswerRules.After(Right with { AutoClose = true }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Right_with_options_the_answer_is_shown_and_the_question_stays_open_with_its_price(bool special) =>
        Assert.Equal(new AnswerOutcome(RevealRight: true, Deselect: true),
            AnswerRules.After(Right with { HasOptions = true, AutoClose = true, IsSpecial = special }));

    [Fact]
    public void Wrong_the_next_in_the_queue_answers() => Assert.Equal(new AnswerOutcome(AskNext: true), AnswerRules.After(Wrong));

    [Fact]
    public void Wrong_and_last_in_the_queue_nobody_is_selected_any_more() =>
        Assert.Equal(new AnswerOutcome(AskNext: true, Deselect: true), AnswerRules.After(Wrong with { IsLastInQueue = true }));

    [Fact]
    public void Wrong_without_auto_next_the_host_goes_on() => Assert.Equal(new AnswerOutcome(), AnswerRules.After(Wrong with { AutoNext = false }));

    [Fact]
    public void Wrong_with_options_left_the_next_one_answers() => Assert.True(AnswerRules.After(Wrong with { HasOptions = true }).AskNext);

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void Wrong_in_a_special_question_or_with_one_option_left_nobody_else_answers(bool special, bool decided, bool manual) =>
        Assert.Equal(new AnswerOutcome(StopTimer: true, Deselect: true),
            AnswerRules.After(Wrong with { IsSpecial = special, HasOptions = decided, IsDecided = decided, IsManual = manual, IsLastInQueue = true }));

    [Fact]
    public void In_manual_mode_the_host_picks_the_next_one()
    {
        Assert.Equal(new AnswerOutcome(Deselect: true), AnswerRules.After(Wrong with { IsManual = true }));
        Assert.Equal(new AnswerOutcome(ClearAmount: true, Deselect: true), AnswerRules.After(Right with { IsManual = true }));
    }
}
