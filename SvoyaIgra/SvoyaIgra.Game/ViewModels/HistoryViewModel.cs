using SvoyaIgra.Shared.Rules;
using System.Collections.Generic;
using System.Linq;
using SvoyaIgra.Game.Services;
using SvoyaIgra.Game.ViewModels.Helpers;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Game.ViewModels;

/// <summary>The chart and the statistics of the game in the Results phase, in place of the score bars. It reads the results and changes nothing.</summary>
public class HistoryViewModel : ViewModelBase
{
    private readonly GameResultsRecorder _recorder;

    public HistoryViewModel(GameResultsRecorder recorder)
    {
        _recorder = recorder;
        ToggleCommand = new RelayCommand(_ => Toggle());
    }

    public RelayCommand ToggleCommand { get; }

    private bool _isShown;
    public bool IsShown
    {
        get => _isShown;
        private set
        {
            if (_isShown == value) return;
            _isShown = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsScoreBarsShown));
            OnPropertyChanged(nameof(ButtonText));
        }
    }

    public bool IsScoreBarsShown => !IsShown;
    public string ButtonText => IsShown ? "Scores" : "History";

    /// <summary>The recorded game, taken when the history is opened.</summary>
    public GameResultsFile? Results { get; private set; }
    public GameStatistics? Stats { get; private set; }
    public string Summary { get; private set; } = "";

    public void Hide() => IsShown = false;

    private void Toggle()
    {
        if (!IsShown)
        {
            Results = _recorder.Current;
            Stats = Results == null ? null : GameStatistics.From(Results);
            Summary = Results == null || Stats == null ? "No scores recorded yet" : SummaryOf(Results, Stats);
            OnPropertyChanged(nameof(Results));
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(Stats)); // last: the view redraws on it
        }
        IsShown = !IsShown;
    }

    /// <summary>The line under the table: what belongs to the whole game, not to one player.</summary>
    private static string SummaryOf(GameResultsFile results, GameStatistics stats)
    {
        string Name(int player) => results.Players.FirstOrDefault(p => p.Index == player)?.Name ?? $"Player {player + 1}";
        static string Round(int round) => round == BoardRules.FinalRound ? "the final" : $"round {round}";

        var parts = new List<string> { $"Lead changes: {stats.LeadChanges}" };
        if (stats.BiggestGain is { } gain && gain.Question != null)
            parts.Add($"biggest gain: {Name(gain.Player)} on {gain.Question.Topic} {gain.Question.Price}");
        if (stats.Comeback is { } comeback)
            parts.Add($"comeback: {Name(comeback.Player)} was {comeback.Deficit} behind in {Round(comeback.Round)}");
        return string.Join(" · ", parts);
    }
}
