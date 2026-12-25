using System.IO;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Microsoft.Extensions.Options;
using SvoyaIgra.Game.Metadata;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Game.Services;

public sealed class GameResultsOptions
{
    /// <summary>Folder of the results files, one JSON per game (GameResults:Path).</summary>
    public string Path { get; set; } = @"C:\SvoyaIgra\Results";
}

/// <summary>
/// Writes every score change and every closed question of the game to its results file, right away,
/// so the history survives a crash or a restart. Always on; failing to write never stops the game.
/// </summary>
public sealed class GameResultsRecorder
{
    private bool _errorShown;

    public GameResultsRecorder(IOptions<GameResultsOptions> options)
    {
        Folder = options.Value.Path;
    }

    public string Folder { get; }

    /// <summary>The game being recorded, or null before the first event of a game without a session.</summary>
    public GameResultsFile? Current { get; private set; }

    /// <summary>
    /// Switches to a session from the database. If its file exists (the game was restarted), recording
    /// continues in it and the caller restores names and scores from it.
    /// </summary>
    public GameResultsFile Begin(Guid sessionId)
    {
        if (Current?.SessionId == sessionId) return Current;
        GameResultsFile? existing = null;
        try { existing = GameResultsStore.FindSession(Folder, sessionId); }
        catch (Exception e) { Report(e); }
        Current = existing ?? new GameResultsFile { SessionId = sessionId, StartedAt = DateTime.UtcNow };
        FlushLog();
        return Current;
    }

    private readonly object _logGate = new();
    private readonly List<string> _pendingLog = [];

    /// <summary>The cockpit log of the current game: next to its results file, ".log.txt" instead of ".json".</summary>
    public string? LogPath => Current == null ? null : Path.Combine(Folder, GameResultsStore.LogFileName(Current));

    /// <summary>
    /// Appends a line of the cockpit log to the game's log file. Lines before a game has a results file (no questions
    /// loaded, no score yet) wait in memory and go to the file of the game that comes next.
    /// </summary>
    public void AppendLog(DateTime at, string? playerName, string text)
    {
        var line = playerName == null ? $"{at:HH:mm:ss}  {text}" : $"{at:HH:mm:ss}  [{playerName}]  {text}";
        lock (_logGate) _pendingLog.Add(line);
        FlushLog();
    }

    private void FlushLog()
    {
        lock (_logGate)
        {
            if (Current == null || _pendingLog.Count == 0) return;
            try
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllLines(LogPath!, _pendingLog);
                _pendingLog.Clear();
            }
            catch (Exception e)
            {
                _pendingLog.Clear(); // reported once; the game goes on without its log file
                Report(e);
            }
        }
    }

    public void UpdatePlayers(IReadOnlyList<Player> players)
    {
        if (Current == null) return;
        SyncPlayers(players);
        Save();
    }

    public void RecordScore(int round, int player, int delta, int scoreAfter, ResultsQuestion? question, IReadOnlyList<Player> players) =>
        Add(new ResultsEvent
        {
            Kind = ResultsEventKind.Score,
            Round = round,
            Player = player,
            Delta = delta,
            ScoreAfter = scoreAfter,
            Question = question,
        }, players);

    /// <param name="playedBy">Who played a Cat, an Auction or a Daily Double; null for any other question.</param>
    public void RecordQuestionClosed(int round, ResultsQuestion question, IReadOnlyList<Player> players, int? playedBy = null) =>
        Add(new ResultsEvent { Kind = ResultsEventKind.QuestionClosed, Round = round, Player = playedBy, Question = question }, players);

    private void Add(ResultsEvent e, IReadOnlyList<Player> players)
    {
        // A game played on test questions has no session in the database; it still gets its own file.
        Current ??= new GameResultsFile { SessionId = Guid.NewGuid(), StartedAt = DateTime.UtcNow };
        FlushLog();
        e.Seq = Current.Events.Count == 0 ? 1 : Current.Events[^1].Seq + 1;
        e.At = DateTime.UtcNow;
        Current.Events.Add(e);
        SyncPlayers(players);
        Save();
    }

    private void SyncPlayers(IReadOnlyList<Player> players) =>
        Current!.Players = players.Select((p, i) => new ResultsPlayer { Index = i, Name = p.Name, Color = p.ColorCode }).ToList();

    private void Save()
    {
        try { GameResultsStore.Save(Folder, Current!); }
        catch (Exception e) { Report(e); }
    }

    private void Report(Exception e)
    {
        if (_errorShown) return; // once per run: the host has a game to play
        _errorShown = true;
        MessageBox.Show($"Game results cannot be written to {Folder}: {e.Message}{Environment.NewLine}The game goes on, but its history may be incomplete.",
            "Game results", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
