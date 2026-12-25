using SvoyaIgra.Shared;

namespace SvoyaIgra.Tests;

public class ErrorStripTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 25, 20, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly ErrorStrip _strip;

    public ErrorStripTests() => _strip = new ErrorStrip(_clock);

    [Fact]
    public void Nothing_is_shown_before_the_first_error() => Assert.Equal("", _strip.Text);

    [Fact]
    public void The_same_error_soon_again_counts_up_and_is_logged_once()
    {
        Assert.True(_strip.Report("no file"));
        for (var i = 0; i < 20; i++)
        {
            _clock.Now += TimeSpan.FromSeconds(9); // each soon after the one before
            Assert.False(_strip.Report("no file"));
        }

        Assert.Equal("no file  (21x)", _strip.Text);
    }

    [Fact]
    public void The_same_error_much_later_is_a_new_one()
    {
        _strip.Report("no file");
        _clock.Now += ErrorStrip.Soon;

        Assert.True(_strip.Report("no file"));
        Assert.Equal("no file", _strip.Text);
    }

    [Fact]
    public void Another_error_takes_the_place()
    {
        _strip.Report("no file");
        _strip.Report("no file");

        Assert.True(_strip.Report("no server"));
        Assert.Equal("no server", _strip.Text);
    }

    [Fact]
    public void Put_away_it_comes_back_with_the_next_error()
    {
        _strip.Report("no file");
        _strip.Dismiss();
        Assert.Equal("", _strip.Text);

        Assert.False(_strip.Report("no file"));
        Assert.Equal("no file  (2x)", _strip.Text);
    }
}
