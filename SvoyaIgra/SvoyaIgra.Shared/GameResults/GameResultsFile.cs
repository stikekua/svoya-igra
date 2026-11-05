using System.Text.Json.Serialization;

namespace SvoyaIgra.Shared.GameResults;

/// <summary>
/// Everything that happened to the scores of one game, written by the Game as JSON after every event.
/// It is also the results pack of an away game: it can be imported into the database later, keyed by
/// <see cref="SessionId"/> (the GameSession Id), so importing it twice adds nothing.
/// </summary>
public sealed class GameResultsFile
{
    public const int CurrentFormat = 1;

    /// <summary>Round number of the final in <see cref="ResultsEvent.Round"/>; 1–3 are the normal rounds, 0 is before the first.</summary>
    public const int FinalRound = 4;

    public int Format { get; set; } = CurrentFormat;
    public Guid SessionId { get; set; }
    public DateTime StartedAt { get; set; }
    public List<ResultsPlayer> Players { get; set; } = [];
    public List<ResultsEvent> Events { get; set; } = [];
}

public sealed class ResultsPlayer
{
    public int Index { get; set; }
    public string Name { get; set; } = "";

    /// <summary>Colour the game shows the player in, as "#RRGGBB".</summary>
    public string Color { get; set; } = "";
}

public enum ResultsEventKind
{
    /// <summary>A player's score changed: an answer if <see cref="ResultsEvent.Question"/> is set, otherwise a manual correction.</summary>
    Score,

    /// <summary>The host closed a question, answered or not. One step on the history chart.</summary>
    QuestionClosed,
}

public sealed class ResultsEvent
{
    public int Seq { get; set; }
    public DateTime At { get; set; }
    public ResultsEventKind Kind { get; set; }
    public int Round { get; set; }
    public int? Player { get; set; }

    /// <summary>Score change of a Score event; left out of the file when 0 (a closed question).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Delta { get; set; }
    public int? ScoreAfter { get; set; }
    public ResultsQuestion? Question { get; set; }
}

public sealed class ResultsQuestion
{
    public string Topic { get; set; } = "";
    public int Price { get; set; }
    public string Type { get; set; } = "";
    public string Special { get; set; } = "";
}
