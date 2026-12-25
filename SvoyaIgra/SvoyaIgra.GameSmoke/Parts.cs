// The whole game cut into parts that need nothing of each other: each prepares its own session, jumps to its phases and
// has its own button server, so they can run at the same time.
//
//   --part <name>   one part, e.g. after a change of the final: --part final
//   --parallel      all of them and --themes at once, one line per part; exit 0 = every part passed
//
// Without either the parts run as one game, phase after phase: slower, and the only run that goes through every Next.
using System.Diagnostics;
using System.IO;
using SvoyaIgra.Game.Enums;
using SvoyaIgra.Shared.Rules;

namespace SvoyaIgra.GameSmoke;

public static partial class Program
{
    private static class Part
    {
        /// <summary>The Question setup, the setup screen, the button test, Start and the way to round 1.</summary>
        public const string Setup = "setup";
        /// <summary>Round 1: the round board, a question of every type, buttons, timer, corrections, a replace during the game.</summary>
        public const string Board = "board";
        /// <summary>Rounds 2 and 3 with their intros: a question of every type they have.</summary>
        public const string Rounds = "rounds";
        /// <summary>Round 1: a Cat, an Auction, a Daily Double and questions with options.</summary>
        public const string Specials = "specials";
        /// <summary>The Auctions and the Daily Double of rounds 2 and 3: other prices.</summary>
        public const string Bids = "bids";
        /// <summary>Strikes, bets, the final's steps, Results, the results file, History, Continue after a crash.</summary>
        public const string Final = "final";
        /// <summary>A package out, the game away without a database, the results back.</summary>
        public const string Away = "away";

        public static readonly string[] All = [Setup, Board, Rounds, Specials, Bids, Final, Away];
    }

    /// <summary>The part this process runs; "" = the whole game.</summary>
    private static string _part = "";

    private static bool Covers(string part) => _part == "" || _part == part;

    private static bool InPart(GamePhaseEnum phase) => _part switch
    {
        "" => true,
        Part.Setup => phase is GamePhaseEnum.PreGame or GamePhaseEnum.GameIntro or GamePhaseEnum.TopicsPreview or GamePhaseEnum.FirstRoundIntro,
        Part.Board or Part.Specials => phase is GamePhaseEnum.PreGame or GamePhaseEnum.GameIntro or GamePhaseEnum.FirstRound,
        Part.Rounds => phase is GamePhaseEnum.PreGame or GamePhaseEnum.GameIntro or GamePhaseEnum.SecondRoundIntro or GamePhaseEnum.SecondRound or GamePhaseEnum.ThirdRoundIntro or GamePhaseEnum.ThirdRound,
        Part.Bids => phase is GamePhaseEnum.PreGame or GamePhaseEnum.GameIntro or GamePhaseEnum.SecondRound or GamePhaseEnum.ThirdRound,
        Part.Final => phase is GamePhaseEnum.PreGame or GamePhaseEnum.GameIntro or GamePhaseEnum.FirstRound
            or GamePhaseEnum.FinalRoundIntro or GamePhaseEnum.FinalRound or GamePhaseEnum.Results,
        _ => false,
    };

    /// <summary>Every part in a process of its own, all at once; their logs go to files, here only the result and the failures.</summary>
    private static int RunParallel(string[] args)
    {
        var passed = args.Where(a => a != "--parallel").ToArray(); // --connection, --provider, --lang… go to every part
        var logs = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "svoyaigra-smoke-parts")).FullName;
        var clock = Stopwatch.StartNew();
        var runs = Part.All.Select((part, i) => (Name: part, Args: (string[])[.. passed, "--part", part, "--port", $"{8101 + i}"]))
            .Append((Name: "themes 1", Args: ["--themes", "1"])).Append((Name: "themes 2", Args: ["--themes", "2"]))
            .Select(run => Task.Run(() => RunPart(run.Name, run.Args, Path.Combine(logs, $"{run.Name}.log"), clock))).ToArray();
        Task.WaitAll(runs);
        var failed = runs.Count(r => r.Result != 0);
        Console.WriteLine(failed == 0 ? $"ALL {runs.Length} PARTS PASSED in {clock.Elapsed.TotalSeconds:0} s" : $"{failed} OF {runs.Length} PARTS FAILED in {clock.Elapsed.TotalSeconds:0} s");
        return failed == 0 ? 0 : 1;
    }

    private static int RunPart(string name, string[] args, string logFile, Stopwatch clock)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        var lines = new List<string>();
        void Add(string? line) { if (line != null) lock (lines) lines.Add(line); }
        using var process = Process.Start(start)!;
        process.OutputDataReceived += (_, e) => Add(e.Data);
        process.ErrorDataReceived += (_, e) => Add(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(TimeSpan.FromMinutes(6))) process.Kill(entireProcessTree: true);
        process.WaitForExit(); // the last lines too
        File.WriteAllLines(logFile, lines);
        lock (Console.Out)
        {
            Console.WriteLine($"{(process.ExitCode == 0 ? "passed" : $"FAILED ({process.ExitCode})"),-10} {name,-9} {clock.Elapsed.TotalSeconds,4:0} s   {logFile}");
            foreach (var line in lines.Where(l => l.Contains(" FAIL ") || l.Contains("SMOKE STUCK") || l.StartsWith("data warning"))) Console.WriteLine($"    {line}");
        }
        return process.ExitCode;
    }
}
