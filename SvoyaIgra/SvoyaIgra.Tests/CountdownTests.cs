using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Tests;

public class CountdownTests
{
    private readonly Countdown _countdown = new(TimeSpan.FromSeconds(20));

    [Theory]
    [InlineData(0, 1, 20)]
    [InlineData(0.1, 0.995, 20)]
    [InlineData(1, 0.95, 19)]
    [InlineData(10, 0.5, 10)]
    [InlineData(19.9, 0.005, 1)]
    [InlineData(20, 0, 0)]
    [InlineData(25, 0, 0)]
    public void It_runs_down_to_nothing_and_not_below(double passed, double fraction, int seconds)
    {
        Assert.Equal(fraction, _countdown.Fraction(TimeSpan.FromSeconds(passed)), 6);
        Assert.Equal(seconds, _countdown.SecondsLeft(TimeSpan.FromSeconds(passed)));
        Assert.Equal(seconds == 0, _countdown.IsOver(TimeSpan.FromSeconds(passed)));
    }

    [Fact]
    public void No_time_at_all_is_over_at_once()
    {
        var none = new Countdown(TimeSpan.Zero);

        Assert.True(none.IsOver(TimeSpan.Zero));
        Assert.Equal(0, none.Fraction(TimeSpan.Zero));
    }
}
