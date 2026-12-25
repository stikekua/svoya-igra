using System;
using System.Windows.Threading;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.Game.ViewModels;

/// <summary>A <see cref="Countdown"/> that runs on the screens: started, stopped, or run out.</summary>
public class CountdownViewModel : ViewModelBase
{
    private readonly TimeProvider _clock;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private Countdown _countdown;
    private long _startedAt;

    public CountdownViewModel(TimeProvider clock)
    {
        _clock = clock;
        _timer.Tick += (_, _) => Update();
    }

    /// <summary>The time is up; not raised when it was stopped.</summary>
    public event Action RanOut;

    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        private set { if (_isRunning == value) return; _isRunning = value; OnPropertyChanged(); }
    }

    private double _fraction = 1;
    /// <summary>What is left as a share of the whole; a stopped countdown keeps it.</summary>
    public double Fraction
    {
        get => _fraction;
        private set { if (_fraction == value) return; _fraction = value; OnPropertyChanged(); OnPropertyChanged(nameof(Color)); }
    }

    private int _secondsLeft;
    public int SecondsLeft
    {
        get => _secondsLeft;
        private set { if (_secondsLeft == value) return; _secondsLeft = value; OnPropertyChanged(); }
    }

    /// <summary>Green, then amber, red for the last fifth.</summary>
    public string Color => Fraction > 0.5 ? "#22C55E" : Fraction > 0.2 ? "#F59E0B" : "#EF4444";

    /// <summary>From the beginning, also when it runs already.</summary>
    public void Start(int seconds)
    {
        _countdown = new Countdown(TimeSpan.FromSeconds(seconds));
        _startedAt = _clock.GetTimestamp();
        Show(TimeSpan.Zero);
        _timer.Start();
        IsRunning = true;
    }

    public void Stop()
    {
        _timer.Stop();
        IsRunning = false;
    }

    /// <summary>What is left now; the timer asks for it ten times a second.</summary>
    public void Update()
    {
        if (!IsRunning) return;
        var passed = _clock.GetElapsedTime(_startedAt);
        Show(passed);
        if (!_countdown.IsOver(passed)) return;
        Stop();
        RanOut?.Invoke();
    }

    private void Show(TimeSpan passed)
    {
        Fraction = _countdown.Fraction(passed);
        SecondsLeft = _countdown.SecondsLeft(passed);
    }
}
