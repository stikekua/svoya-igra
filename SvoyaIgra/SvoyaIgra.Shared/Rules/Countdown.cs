namespace SvoyaIgra.Shared.Rules;

/// <summary>A time that runs down, without a clock of its own: what is left once so much of it has passed.</summary>
public readonly record struct Countdown(TimeSpan Whole)
{
    public bool IsOver(TimeSpan passed) => passed >= Whole;

    /// <summary>What is left as a share of the whole: 1 at the start, 0 when the time is up.</summary>
    public double Fraction(TimeSpan passed) => IsOver(passed) ? 0 : 1 - passed / Whole;

    /// <summary>Whole seconds as they are counted aloud: the last one is 1, and 0 only when the time is up.</summary>
    public int SecondsLeft(TimeSpan passed) => IsOver(passed) ? 0 : (int)Math.Ceiling((Whole - passed).TotalSeconds);
}
