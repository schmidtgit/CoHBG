using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using CohBoardGame.Model.Log;

// Headless AI fights. Every game played with "play" is saved as a log the viewer can load ("Load a game file" on its
// setup screen) and step through.
//
//   play:   dotnet run --project src/CohBoardGame.Arena -c Release -- play --games 4 --out games
//           Every pairing of the factions (and with --mirrors, each faction against itself), sides alternating.
//   train:  dotnet run --project src/CohBoardGame.Arena -c Release -- train --generations 30
//           Per-faction self-play tuning (see Train below). Writes the best weights to --weights-dir.
//   league: dotnet run --project src/CohBoardGame.Arena -c Release -- league --games 4 --vs-dir old-weights
//           Each faction's weights from --weights-dir against every faction's weights from --vs-dir (default: the
//           untrained defaults), both sides: how much better the trained AIs are.
//   stats:  dotnet run --project src/CohBoardGame.Arena -c Release -- stats --out games
//           Replays the logs in --out and counts what each faction did: units bought, transports and passengers firing
//           out, machine guns, damage and kills by unit.
//   explain: dotnet run --project src/CohBoardGame.Arena -c Release -- explain --log games/game-001-....json --at 57
//           How the AI scores its candidate steps just before action 57 of the log (a Maneuver step): the best
//           --top steps, and how each changes the evaluator's terms.
//
// Options: --factions US,Wehrmacht,Soviet,British  --games N  --seed S  --out DIR  --weights-dir DIR (default
// src/CohBoardGame.Ai/Weights; missing files use the built-in weights)  --max-rounds R  --parallel P  --dice-seed D
// --first-game (4 turns a round, First Game Rules; default: the Operations Deck sets each round's turns)
// --mirrors  --generations G  --reps R  --spread X  --share X  --margin X  --vs-dir DIR
// --map all|ID[,ID...] (default all: games rotate through every map in Maps.All, both sides of a pairing on the same
// map; or one or more ids or names, e.g. --map moro-river).
// Dice are real (operating system randomness, rolled after both sides commit their targets) unless --dice-seed is
// given; training seeds them so the candidate and the incumbent face the same rolls (a fairer comparison).

//   human:  dotnet run --project src/CohBoardGame.Arena -c Release -- human new --file my.json --me US --ai Wehrmacht
//           Play against the AI by commands, one step at a time; the file loads in the viewer (see HumanPlay.cs).

if (args.Length > 0 && args[0] == "human")
    return HumanPlay.Run(args[1..]);

var command = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal) ? args[0] : "play";
var options = Options.Parse(command == "play" && (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal)) ? args : args[1..]);
Directory.CreateDirectory(options.Out);

switch (command)
{
    case "play":
        Play(options);
        break;
    case "train":
        Train(options);
        break;
    case "league":
        League(options);
        break;
    case "stats":
        Console.Write(BehaviourStats.Run(options.Out));
        break;
    case "explain":
        Explain(options);
        break;
    default:
        Console.Error.WriteLine($"Unknown command {command}: use play, train, league, stats or explain.");
        return 1;
}
return 0;

static AiWeights Load(string? dir, Faction faction)
{
    var file = dir is null ? null : Path.Combine(dir, AiWeights.FileName(faction.Name));
    return file is not null && File.Exists(file) ? AiWeights.FromJson(File.ReadAllText(file)) : AiWeights.ForFaction(faction.Name);
}

static void Play(Options options)
{
    var weights = options.Factions.ToDictionary(f => f.Name, f => Load(options.WeightsDir, f));
    var pairings = Pairings(options.Factions, options.Mirrors).ToList();
    var games = pairings.SelectMany(p => Enumerable.Range(0, options.Games).Select(i => i % 2 == 0 ? p : (p.B, p.A))).ToList();
    Console.WriteLine($"{games.Count} games ({string.Join(", ", options.Factions.Select(f => f.Name))}) on {options.MapNames}, seed {options.Seed}, logs in {Path.GetFullPath(options.Out)}");

    var results = new ConcurrentDictionary<int, (string Line, Faction Left, Faction Right, string? Winner)>();
    Parallel.For(0, games.Count, new ParallelOptions { MaxDegreeOfParallelism = options.Parallel }, i =>
    {
        var (left, right) = games[i];
        var seed = options.Seed * 1000 + i;
        var map = options.MapFor(i / 2); // a side-swapped pair on the same map
        var fight = Fight(map, left, right, weights[left.Name], weights[right.Name], seed, options.MaxRounds, options.DiceSeed + i, !options.FirstGame);
        var file = Path.Combine(options.Out, $"game-{i + 1:000}-{left.Name}-vs-{right.Name}-{map.Id}-seed{seed}.json".ToLowerInvariant());
        File.WriteAllText(file, fight.Match.History.ToJson());
        results[i] = ($"game {i + 1:000}: {fight.Line}", left, right, fight.Winner);
        Console.WriteLine(results[i].Line);
    });

    var summary = new StringBuilder();
    summary.AppendLine(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm}: {games.Count} games on {options.MapNames}, seed {options.Seed}");
    foreach (var (_, r) in results.OrderBy(p => p.Key))
        summary.AppendLine(r.Line);
    summary.AppendLine();
    summary.Append(WinTable(options.Factions, results.Values.Select(r => (r.Left.Name, r.Right.Name, r.Winner))));
    File.WriteAllText(Path.Combine(options.Out, "summary.txt"), summary.ToString());
    Console.WriteLine();
    Console.Write(WinTable(options.Factions, results.Values.Select(r => (r.Left.Name, r.Right.Name, r.Winner))));
    Console.WriteLine($"Summary written to {Path.Combine(options.Out, "summary.txt")}");
}

/// <summary>
/// Per-faction tuning by self-play, so each faction's AI becomes good against everyone rather than against one
/// opponent. Every generation, for each faction: mutate its best weights (a few knobs, log-normal steps), then play the
/// candidate and the incumbent through the same games (same seeds and dice) against the current best weights of every
/// other faction, on both sides, plus candidate against incumbent in the mirror. The candidate replaces the incumbent
/// when it scores clearly more (--margin). Step sizes grow after a success and shrink after a failure. With
/// --with-defaults every other game against an opponent uses that opponent's untrained weights instead of its current
/// best, so the AIs keep beating a fixed reference too instead of only adapting to each other.
/// </summary>
static void Train(Options options)
{
    // Ctrl+C (or SIGTERM) stops gracefully: the generation being played is dropped, the best weights so far are saved
    // (they are also saved whenever they change). A second Ctrl+C quits at once.
    using var stop = new CancellationTokenSource();
    void Stop(System.Runtime.InteropServices.PosixSignalContext context)
    {
        if (stop.IsCancellationRequested)
            return;
        context.Cancel = true;
        Console.Error.WriteLine("Stopping: saving the best weights so far (Ctrl+C again to quit at once).");
        stop.Cancel();
    }
    using var sigint = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGINT, Stop);
    using var sigterm = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, Stop);

    Directory.CreateDirectory(options.WeightsDir!);
    var best = Path.Combine(options.Out, "weights");
    Directory.CreateDirectory(best);
    var random = new Random(options.Seed);
    var factions = options.Factions;
    var champions = factions.ToDictionary(f => f.Name, f => Load(options.WeightsDir, f));
    var spread = factions.ToDictionary(f => f.Name, _ => options.Spread);
    var log = Path.Combine(options.Out, "training.txt");
    void Write(string line)
    {
        Console.WriteLine(line);
        File.AppendAllText(log, line + Environment.NewLine);
    }
    Write($"{DateTime.Now:yyyy-MM-dd HH:mm}: training {string.Join(", ", factions.Select(f => f.Name))}: " +
          $"{options.Generations} generations, {options.Reps} games per side per opponent, margin {options.Margin}, maps {options.MapNames}");
    if (options.Reps < options.MapPool.Count)
        Write($"  ({options.Reps} reps for {options.MapPool.Count} maps: each generation plays {options.Reps} of them, rotating; --reps {options.MapPool.Count} plays all)");

    var played = 0;
    for (var generation = 1; generation <= options.Generations && !stop.IsCancellationRequested; generation++)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var candidates = factions.ToDictionary(f => f.Name, f => champions[f.Name].Mutate(random, spread[f.Name], options.Share));
        var jobs = new List<(Faction F, Faction Opponent, bool Left, int Seed, string Who, MapEntry Map)>();
        var seedBase = options.Seed * 1_000_000 + generation * 1000; // a multiple of 4
        var slot = 0;
        foreach (var f in factions)
        {
            foreach (var g in factions)
            {
                for (var rep = 0; rep < options.Reps; rep++)
                {
                    // Each rep of a pairing on the next map, both sides on it; the rotation moves on every generation,
                    // so with fewer reps than maps each generation still plays a different one.
                    var map = options.MapFor(generation + rep);
                    foreach (var left in new[] { true, false })
                    {
                        // Unique per game slot; seed % 4 == 2 marks the odd reps (played against the defaults with --with-defaults).
                        var seed = seedBase + 4 * slot++ + (rep % 2) * 2;
                        if (g == f)
                        {
                            jobs.Add((f, g, left, seed, "mirror", map));
                            continue;
                        }
                        jobs.Add((f, g, left, seed, "candidate", map));
                        jobs.Add((f, g, left, seed, "incumbent", map)); // same seed and map: same dice and AI noise
                    }
                }
            }
        }

        var points = new ConcurrentBag<(string Faction, string Who, double Points)>();
        try
        {
        Parallel.ForEach(Partitioner.Create(jobs, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = options.Parallel, CancellationToken = stop.Token }, job =>
        {
            var mine = job.Who == "incumbent" ? champions[job.F.Name] : candidates[job.F.Name];
            var reference = options.WithDefaults && job.Who != "mirror" && job.Seed % 4 == 2; // half the cross games
            var theirs = job.Who == "mirror" ? champions[job.F.Name] : reference ? AiWeights.Default : champions[job.Opponent.Name];
            var (left, right) = job.Left ? (job.F, job.Opponent) : (job.Opponent, job.F);
            var (wl, wr) = job.Left ? (mine, theirs) : (theirs, mine);
            var fight = Fight(job.Map, left, right, wl, wr, job.Seed, options.MaxRounds, job.Seed, !options.FirstGame);
            var team = job.Left ? MapLibrary.Team1 : MapLibrary.Team2;
            var winner = fight.Match.History.Game.Winner;
            points.Add((job.F.Name, job.Who, winner is null ? 0.5 : winner == team ? 1 : 0));
        });
        }
        catch (OperationCanceledException)
        {
            Write($"gen {generation,3} stopped after {points.Count} of {jobs.Count} games: not counted");
            break;
        }
        played = generation;

        foreach (var f in factions)
        {
            var mine = points.Where(p => p.Faction == f.Name).ToList();
            var cand = mine.Where(p => p.Who == "candidate").Sum(p => p.Points);
            var inc = mine.Where(p => p.Who == "incumbent").Sum(p => p.Points);
            var mirror = mine.Where(p => p.Who == "mirror").ToList();
            var mirrorEdge = mirror.Sum(p => p.Points) - mirror.Sum(p => 1 - p.Points);
            var crossGames = mine.Count(p => p.Who == "candidate");
            var edge = cand - inc + mirrorEdge / 2;
            var accepted = edge >= options.Margin;
            if (accepted)
            {
                champions[f.Name] = candidates[f.Name];
                File.WriteAllText(Path.Combine(options.WeightsDir!, AiWeights.FileName(f.Name)), champions[f.Name].ToJson());
                File.WriteAllText(Path.Combine(best, AiWeights.FileName(f.Name)), champions[f.Name].ToJson());
                spread[f.Name] = Math.Min(0.6, spread[f.Name] * 1.25);
            }
            else
            {
                spread[f.Name] = Math.Max(0.05, spread[f.Name] * 0.93);
            }
            Write($"gen {generation,3} {f.Name,-10} candidate {cand,4:0.#}/{crossGames} vs incumbent {inc,4:0.#}/{crossGames}, " +
                  $"mirror {mirror.Sum(p => p.Points):0.#}/{mirror.Count}: edge {edge,5:0.#}{(accepted ? "  NEW BEST" : "")}  (spread {spread[f.Name]:0.00})");
        }
        Write($"gen {generation,3} done in {clock.Elapsed.TotalSeconds:0}s, {jobs.Count} games");
    }
    foreach (var f in factions)
    {
        File.WriteAllText(Path.Combine(options.WeightsDir!, AiWeights.FileName(f.Name)), champions[f.Name].ToJson());
        File.WriteAllText(Path.Combine(best, AiWeights.FileName(f.Name)), champions[f.Name].ToJson());
    }
    Write($"{DateTime.Now:yyyy-MM-dd HH:mm}: {(stop.IsCancellationRequested ? "stopped" : "done")} after {played} generations. " +
          $"Best weights in {Path.GetFullPath(options.WeightsDir!)} and {Path.GetFullPath(best)}");
}

/// <summary>Weights from --weights-dir ("A") against weights from --vs-dir ("B"), every faction pairing and mirror, both sides.</summary>
static void League(Options options)
{
    var a = options.Factions.ToDictionary(f => f.Name, f => Load(options.WeightsDir, f));
    var b = options.Factions.ToDictionary(f => f.Name, f => options.VsDir is null ? AiWeights.Default : Load(options.VsDir, f));
    var jobs = new List<(Faction A, Faction B, bool ALeft, int Seed, MapEntry Map)>();
    foreach (var fa in options.Factions)
    {
        foreach (var fb in options.Factions)
        {
            for (var i = 0; i < options.Games; i++)
                jobs.Add((fa, fb, i % 2 == 0, options.Seed * 100_000 + jobs.Count, options.MapFor(jobs.Count / 2))); // both sides on a map
        }
    }
    var points = new ConcurrentBag<(string Faction, string Opponent, double Points)>();
    Parallel.ForEach(Partitioner.Create(jobs, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = options.Parallel }, job =>
    {
        var (left, right) = job.ALeft ? (job.A, job.B) : (job.B, job.A);
        var (wl, wr) = job.ALeft ? (a[job.A.Name], b[job.B.Name]) : (b[job.B.Name], a[job.A.Name]);
        var fight = Fight(job.Map, left, right, wl, wr, job.Seed, options.MaxRounds, options.DiceSeed is { } d ? d + job.Seed : null, !options.FirstGame);
        var team = job.ALeft ? MapLibrary.Team1 : MapLibrary.Team2;
        var winner = fight.Match.History.Game.Winner;
        points.Add((job.A.Name, job.B.Name, winner is null ? 0.5 : winner == team ? 1 : 0));
    });

    var report = new StringBuilder();
    report.AppendLine(CultureInfo.InvariantCulture,
        $"{DateTime.Now:yyyy-MM-dd HH:mm}: league, {options.WeightsDir ?? "built-in"} (A) vs {options.VsDir ?? "defaults"} (B), {jobs.Count} games on {options.MapNames}");
    report.AppendLine($"{"A \\ vs B",-12}" + string.Concat(options.Factions.Select(f => $"{f.Name,11}")) + "      total");
    foreach (var fa in options.Factions)
    {
        var row = points.Where(p => p.Faction == fa.Name).ToList();
        report.Append(CultureInfo.InvariantCulture, $"{fa.Name,-12}");
        foreach (var fb in options.Factions)
        {
            var cell = row.Where(p => p.Opponent == fb.Name).ToList();
            report.Append(CultureInfo.InvariantCulture, $"{cell.Sum(p => p.Points),6:0.#}/{cell.Count,-4}");
        }
        report.AppendLine(CultureInfo.InvariantCulture, $"  {100 * row.Sum(p => p.Points) / row.Count,5:0}%");
    }
    report.AppendLine(CultureInfo.InvariantCulture, $"A scores {100 * points.Sum(p => p.Points) / points.Count:0.0}% overall.");
    File.AppendAllText(Path.Combine(options.Out, "league.txt"), report + Environment.NewLine);
    Console.Write(report);
}

/// <summary>Replays a log up to just before action --at and shows how the AI to move scores its candidate steps.</summary>
static void Explain(Options options)
{
    var record = GameRecord.FromJson(File.ReadAllText(options.Log ?? throw new ArgumentException("explain needs --log")));
    var history = new GameHistory(record.ToSetup());
    var at = Math.Clamp(options.At, 1, record.Actions.Count);
    Game? turnStart = null;
    var turn = 0;
    TeamId? team = null;
    for (var i = 0; i < at - 1; i++)
    {
        var action = record.Actions[i].Action;
        history.Do(action);
        if (action is BeginTurn begin)
        {
            (team, turn, turnStart) = (begin.Team, begin.Turn, history.Game.Clone());
        }
    }
    var game = history.Game;
    if (team is not { } me || turnStart is null)
        throw new ArgumentException("No Maneuver turn has started before that action.");
    var faction = game.Setup[me].Faction;
    var w = Load(options.WeightsDir, faction);
    var context = new EvalContext(turnStart, me, TurnContext.Known(turnStart, me, turn), w);
    var cpLeft = ManeuverPlanner.CpPerTurn - (ManeuverPlanner.CpSpent(game, me) - ManeuverPlanner.CpSpent(turnStart, me));
    Console.WriteLine($"Round {game.Round}, {faction.Name} turn {turn}, {cpLeft} CP left. Next in the log: {record.Actions[at - 1].Text}");

    var baseTerms = new SortedDictionary<string, double>(StringComparer.Ordinal);
    var (baseline, steps) = new ManeuverPlanner(w, new Random(1)).Ranked(game, me, cpLeft, context);
    Evaluator.Score(game, me, w, context, baseTerms);
    Console.WriteLine($"Doing nothing: {baseline:0.00}  ({string.Join(", ", baseTerms.Select(t => $"{t.Key} {t.Value:0.00}"))})");
    foreach (var (step, score) in steps.Take(options.Top))
    {
        var trial = game.Clone();
        var text = string.Join(" ", step.Select(a => a.Apply(trial).Text));
        var terms = new SortedDictionary<string, double>(StringComparer.Ordinal);
        Evaluator.Score(trial, me, w, context, terms);
        var changes = terms.Keys.Union(baseTerms.Keys)
            .Select(k => (Key: k, Delta: terms.GetValueOrDefault(k) - baseTerms.GetValueOrDefault(k)))
            .Where(d => Math.Abs(d.Delta) >= 0.01)
            .OrderByDescending(d => Math.Abs(d.Delta));
        Console.WriteLine($"{score - baseline,+7:+0.00;-0.00}  {text}");
        Console.WriteLine($"         {string.Join(", ", changes.Select(d => $"{d.Key} {d.Delta:+0.00;-0.00}"))}");
    }
}

static IEnumerable<(Faction A, Faction B)> Pairings(IReadOnlyList<Faction> factions, bool mirrors)
{
    for (var i = 0; i < factions.Count; i++)
    {
        for (var j = mirrors ? i : i + 1; j < factions.Count; j++)
            yield return (factions[i], factions[j]);
    }
}

static string WinTable(IReadOnlyList<Faction> factions, IEnumerable<(string Left, string Right, string? Winner)> games)
{
    var list = games.ToList();
    var table = new StringBuilder("Wins (row vs column, either side; total leaves out mirror games):\n");
    table.Append($"{"",-12}" + string.Concat(factions.Select(f => $"{f.Name,11}")) + "      total\n");
    foreach (var f in factions)
    {
        table.Append($"{f.Name,-12}");
        foreach (var g in factions)
        {
            var played = list.Where(x => (x.Left == f.Name && x.Right == g.Name) || (x.Left == g.Name && x.Right == f.Name)).ToList();
            var won = played.Count(x => x.Winner == f.Name);
            table.Append(f == g ? $"{"-",11}" : $"{won,6}/{played.Count,-4}");
        }
        var mine = list.Where(x => (x.Left == f.Name || x.Right == f.Name) && x.Left != x.Right).ToList(); // mirrors don't count
        table.Append($"  {(mine.Count == 0 ? 0 : 100.0 * mine.Count(x => x.Winner == f.Name) / mine.Count),5:0}%\n");
    }
    return table.ToString();
}

static (string Line, Match Match, string? Winner) Fight(MapEntry map, Faction left, Faction right, AiWeights wLeft, AiWeights wRight, int seed, int maxRounds,
    int? diceSeed, bool operationsDeck)
{
    var setup = GameSetup.Create(map, left, right);
    var match = new Match(setup, new HeuristicAi(wLeft, seed * 7 + 1), new HeuristicAi(wRight, seed * 7 + 2), diceSeed)
    {
        MaxRounds = maxRounds,
        OperationsDeck = operationsDeck,
    };
    try
    {
        var result = match.Play();
        var winner = result.Winner is { } t ? setup[t].Faction.Name : null;
        var score = string.Join(" – ", setup.Teams.Select(t => $"{t.Faction.Name} {result.VictoryPoints[t.Team]}"));
        string Side(TeamSetup team) => map.Create().SpawnSide(team.Team).ToString().ToLowerInvariant();
        var line = $"{map.Name}: {left.Name} ({Side(setup.Team1)}) vs {right.Name} ({Side(setup.Team2)}): {winner ?? "nobody (round limit)"} wins, {score}, " +
                   $"{result.Rounds} rounds, {match.History.Log.Count} actions, {result.Duration.TotalSeconds:0}s" +
                   (result.Problems.Count > 0 ? $", {result.Problems.Count} refused AI actions" : "");
        foreach (var problem in result.Problems.Take(5))
            line += $"\n    {problem}";

        // The saved log must rebuild exactly the same game.
        var replay = GameHistory.FromJson(match.History.ToJson(), out var replayProblem);
        if (replayProblem is not null || replay.Game.Winner != match.History.Game.Winner
            || setup.Teams.Any(t => replay.Game.VictoryPoints(t.Team) != match.History.Game.VictoryPoints(t.Team)))
        {
            line += $"\n    REPLAY MISMATCH: {replayProblem ?? "different result"}";
        }
        return (line, match, winner);
    }
    catch (Exception e)
    {
        return ($"{map.Name}: {left.Name} vs {right.Name}: CRASHED after {match.History.Log.Count} actions: {e}", match, null);
    }
}

internal sealed record Options(
    IReadOnlyList<Faction> Factions, int Games, int Seed, string Out, string? WeightsDir, string? VsDir, int MaxRounds, int Parallel,
    int? DiceSeed, bool Mirrors, int Generations, int Reps, double Spread, double Share, double Margin, bool WithDefaults = false,
    string? Log = null, int At = 0, int Top = 8, bool FirstGame = false)
{
    public static readonly IReadOnlyList<Faction> AiFactions = HeuristicAi.Factions;

    /// <summary>The maps games rotate through (--map; default every map).</summary>
    public IReadOnlyList<MapEntry> MapPool { get; init; } = Maps.All;

    /// <summary>The map of the <paramref name="index"/>th game (or pair of games) in the rotation.</summary>
    public MapEntry MapFor(int index) => MapPool[index % MapPool.Count];

    /// <summary>The maps in the pool, for headers.</summary>
    public string MapNames => string.Join(", ", MapPool.Select(m => m.Name));

    /// <summary>"all", or a comma-separated list of map ids or names.</summary>
    private static IReadOnlyList<MapEntry> ParseMaps(string value) =>
        value.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? Maps.All
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Maps.Named).Distinct().ToList();

    public static Options Parse(string[] args)
    {
        var o = new Options(AiFactions, 4, 1, "games", "src/CohBoardGame.Ai/Weights", null, 40, Environment.ProcessorCount,
            null, false, 20, 2, 0.25, 0.35, 2);
        for (var i = 0; i < args.Length; i++)
        {
            string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            o = args[i] switch
            {
                "--factions" => o with
                {
                    Factions = Value().Split(',').Select(n => CohBoardGame.Model.Content.Factions.All.FirstOrDefault(f => f.Name.Equals(n.Trim(), StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException($"Unknown faction {n}")).ToList(),
                },
                "--games" => o with { Games = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--seed" => o with { Seed = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--out" => o with { Out = Value() },
                "--weights-dir" => o with { WeightsDir = Value() },
                "--vs-dir" => o with { VsDir = Value() },
                "--max-rounds" => o with { MaxRounds = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--parallel" => o with { Parallel = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--dice-seed" => o with { DiceSeed = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--mirrors" => o with { Mirrors = true },
                "--with-defaults" => o with { WithDefaults = true },
                "--first-game" => o with { FirstGame = true },
                "--map" => o with { MapPool = ParseMaps(Value()) },
                "--log" => o with { Log = Value() },
                "--at" => o with { At = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--top" => o with { Top = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--generations" => o with { Generations = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--reps" => o with { Reps = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--spread" => o with { Spread = double.Parse(Value(), CultureInfo.InvariantCulture) },
                "--share" => o with { Share = double.Parse(Value(), CultureInfo.InvariantCulture) },
                "--margin" => o with { Margin = double.Parse(Value(), CultureInfo.InvariantCulture) },
                _ => throw new ArgumentException($"Unknown option {args[i]}"),
            };
        }
        return o;
    }
}
