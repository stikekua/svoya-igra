using SvoyaIgra.Shared.Rules;
using SvoyaIgra.Shared.GameResults;

namespace SvoyaIgra.Tests;

/// <summary>Results file and the statistics of the History screen; no database involved.</summary>
public sealed class GameResultsTests : IDisposable
{
    private const int A = 0, B = 1;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"svoyaigra-results-{Guid.NewGuid():N}");
    private int _seq;

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// A and B. Round 1: A leads. Round 2: B overtakes with +1000, gets a +100 correction, A comes back
    /// but stays behind. Final (not closed): A +500, B −900, A wins.
    /// </summary>
    private GameResultsFile SampleGame() => Game(
        Score(1, A, 100, 100), Closed(1),
        Score(1, B, -200, -200), Score(1, A, 200, 300), Closed(1),
        Score(2, B, 1000, 800), Closed(2),
        Score(2, B, 100, 900, question: false), Score(2, A, 400, 700), Closed(2),
        Score(BoardRules.FinalRound, A, 500, 1200), Score(BoardRules.FinalRound, B, -900, 0));

    [Fact]
    public void Timeline_has_the_start_a_point_per_closed_question_and_one_for_the_unclosed_final()
    {
        var stats = GameStatistics.From(SampleGame());

        Assert.Equal(
            new[] { "1:0,0", "1:100,0", "1:300,-200", "2:300,800", "2:700,900", "4:1200,0" },
            stats.Timeline.Select(p => $"{p.Round}:{string.Join(",", p.Scores)}"));
    }

    [Fact]
    public void Biggest_gain_and_loss_name_the_player_round_and_question()
    {
        var stats = GameStatistics.From(SampleGame());

        Assert.Equal((B, 1000, 2), (stats.BiggestGain!.Player, stats.BiggestGain.Delta, stats.BiggestGain.Round));
        Assert.Equal("Topic 2", stats.BiggestGain.Question!.Topic);
        Assert.Equal((B, -900, BoardRules.FinalRound), (stats.BiggestLoss!.Player, stats.BiggestLoss.Delta, stats.BiggestLoss.Round));
    }

    [Fact]
    public void Lead_changes_count_swaps_of_the_sole_leader_and_the_longest_leader_wins_on_steps()
    {
        var stats = GameStatistics.From(SampleGame());

        Assert.Equal(2, stats.LeadChanges); // A -> B -> A
        Assert.Equal(A, stats.LongestLeader);
        Assert.Equal(3, stats.LongestLeadSteps);
    }

    [Fact]
    public void A_tie_at_the_top_is_no_leader_and_no_lead_change()
    {
        var stats = GameStatistics.From(Game(
            Score(1, A, 100, 100), Score(1, B, 100, 100), Closed(1), // tie
            Score(1, B, 100, 200), Closed(1),                        // B leads
            Score(1, A, 200, 300), Closed(1)));                      // A leads

        Assert.Equal(1, stats.LeadChanges);
    }

    [Fact]
    public void Accuracy_counts_answers_only_not_corrections()
    {
        var stats = GameStatistics.From(SampleGame());

        Assert.Equal((4, 0, 100), (stats.Accuracy[A].Right, stats.Accuracy[A].Wrong, stats.Accuracy[A].Percent));
        Assert.Equal((1, 2, 33), (stats.Accuracy[B].Right, stats.Accuracy[B].Wrong, stats.Accuracy[B].Percent));
    }

    [Fact]
    public void Best_round_is_the_round_with_the_highest_sum_per_player()
    {
        var stats = GameStatistics.From(SampleGame());

        Assert.Equal(
            new[] { (A, BoardRules.FinalRound, 500), (B, 2, 1100) },
            stats.BestRounds.Select(r => (r.Player, r.Round, r.Points)));
    }

    [Fact]
    public void Per_player_statistics_fill_one_table_column_each()
    {
        var stats = GameStatistics.From(SampleGame());

        Assert.Equal(
            new[] { "0:1200 4/0 r4 +500 - led3", "1:0 1/2 r2 +1000 -900 led2" },
            stats.Players.Select(p =>
                $"{p.Player}:{p.FinalScore} {p.Accuracy.Right}/{p.Accuracy.Wrong} r{p.BestRound?.Round} " +
                $"+{p.BiggestGain?.Delta} {(p.BiggestLoss == null ? "-" : p.BiggestLoss.Delta)} led{p.LedSteps}"));
    }

    [Fact]
    public void Comeback_is_the_largest_deficit_the_winner_overcame()
    {
        var stats = GameStatistics.From(SampleGame());

        Assert.Equal((A, 500, 2), (stats.Comeback!.Player, stats.Comeback.Deficit, stats.Comeback.Round));
    }

    [Fact]
    public void A_winner_who_was_never_behind_has_no_comeback()
    {
        var stats = GameStatistics.From(Game(Score(1, A, 100, 100), Closed(1), Score(1, B, -100, -100), Closed(1)));

        Assert.Null(stats.Comeback);
    }

    [Fact]
    public void A_game_without_events_has_an_empty_start_and_no_statistics()
    {
        var stats = GameStatistics.From(Game());

        Assert.Single(stats.Timeline);
        Assert.Null(stats.BiggestGain);
        Assert.Null(stats.LongestLeader);
        Assert.Empty(stats.BestRounds);
        Assert.All(stats.Accuracy, a => Assert.Null(a.Percent));
    }

    [Fact]
    public void Saved_file_loads_back_and_is_found_by_session()
    {
        var game = SampleGame();

        var path = GameResultsStore.Save(_folder, game);
        var found = GameResultsStore.FindSession(_folder, game.SessionId)!;

        Assert.EndsWith($"_{game.SessionId}.json", path);
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
        var json = File.ReadAllText(path);
        Assert.Contains("\"kind\": \"questionClosed\"", json);
        Assert.DoesNotContain("null", json);             // a closed question writes no player, score or question
        Assert.DoesNotContain("\"delta\": 0", json);
        Assert.Equal(game.Events.Count, found.Events.Count);
        Assert.Equal("Topic 2", found.Events.Single(e => e.Delta == 1000).Question!.Topic);
        Assert.Null(GameResultsStore.FindSession(_folder, Guid.NewGuid()));
    }

    [Fact]
    public void A_format_1_file_loads_without_cell_keys()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "old.json");
        File.WriteAllText(path, """
            {
              "format": 1,
              "sessionId": "6f1c0d4e-8a59-4d5e-9e43-0b6f1d3a2c11",
              "startedAt": "2026-11-05T18:00:00Z",
              "players": [ { "index": 0, "name": "A", "color": "#FF0000" }, { "index": 1, "name": "B", "color": "#00FF00" } ],
              "events": [
                { "seq": 1, "at": "2026-11-05T18:05:00Z", "kind": "score", "round": 1, "player": 0, "delta": 100, "scoreAfter": 100,
                  "question": { "topic": "Films", "price": 100, "type": "Text", "special": "NotSpecial" } },
                { "seq": 2, "at": "2026-11-05T18:06:00Z", "kind": "questionClosed", "round": 1,
                  "question": { "topic": "Films", "price": 100, "type": "Text", "special": "NotSpecial" } }
              ]
            }
            """);

        var results = GameResultsStore.Load(path);

        Assert.Equal(1, results.Format);
        Assert.Null(results.Events[0].Question!.TopicOrder);
        Assert.Empty(results.PlayedCells());
        Assert.Equal(100, GameStatistics.From(results).Timeline[^1].Scores[0]);
    }

    [Fact]
    public void Cell_keys_survive_save_and_load()
    {
        var game = SampleGame();
        game.Events[0].Question!.TopicOrder = 3;
        game.Events[0].Question!.Level = 1;
        game.Events[1].Question = new ResultsQuestion { Topic = "Topic 1", Price = 100, Type = "Text", Special = "NotSpecial", TopicOrder = 3, Level = 1 };
        game.Events[^1].Question!.TopicOrder = 2;
        game.Events[^1].Question!.Level = 6;

        var loaded = GameResultsStore.Load(GameResultsStore.Save(_folder, game));

        Assert.Equal(GameResultsFile.CurrentFormat, loaded.Format);
        Assert.Equal(2, GameResultsFile.CurrentFormat);
        Assert.Equal([(1, 3, 1), (BoardRules.FinalRound, 2, 6)], loaded.PlayedCells().Order());
    }

    [Fact]
    public void A_file_of_a_newer_format_is_refused()
    {
        var game = SampleGame();
        game.Format = GameResultsFile.CurrentFormat + 1;
        var path = GameResultsStore.Save(_folder, game);

        Assert.Throws<InvalidDataException>(() => GameResultsStore.Load(path));
    }

    private static GameResultsFile Game(params ResultsEvent[] events) => new()
    {
        SessionId = Guid.NewGuid(),
        StartedAt = new DateTime(2026, 11, 5, 18, 0, 0, DateTimeKind.Utc),
        Players = [new() { Index = A, Name = "A", Color = "#FF0000" }, new() { Index = B, Name = "B", Color = "#00FF00" }],
        Events = [.. events],
    };

    private ResultsEvent Score(int round, int player, int delta, int after, bool question = true) => new()
    {
        Seq = ++_seq,
        Kind = ResultsEventKind.Score,
        Round = round,
        Player = player,
        Delta = delta,
        ScoreAfter = after,
        Question = question ? new ResultsQuestion { Topic = $"Topic {round}", Price = Math.Abs(delta), Type = "Text", Special = "NotSpecial" } : null,
    };

    private ResultsEvent Closed(int round) => new() { Seq = ++_seq, Kind = ResultsEventKind.QuestionClosed, Round = round };
}
