using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Rules;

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
//           out, machine guns, damage and kills by unit; and per commander: drawn, picked, won, tiers and abilities.
//   picks:  dotnet run --project src/CohBoardGame.Arena -c Release -- picks --games 2 --out picks
//           Pick study: each seed is played with both sides picking their commander as usual, then once for each card
//           of each side's hand forced (same map, hands and dice). Reports how the AI's pick compares with a random
//           card and the best one, and each commander's advantage over the rest of its hands, overall and per map.
//   bench:  dotnet run --project src/CohBoardGame.Arena -c Release -- bench --log games/game-001-....json --search deep
//           Times the AI's Maneuver decisions at every turn start in a log.
//   explain: dotnet run --project src/CohBoardGame.Arena -c Release -- explain --log games/game-001-....json --at 57
//           How the AI scores its candidate steps just before action 57 of the log (a Maneuver step): the best
//           --top steps, and how each changes the evaluator's terms.
//
// Options: --factions US,Wehrmacht,Soviet,British  --games N  --seed S  --out DIR  --weights-dir DIR (default
// src/CohBoardGame.Ai/Weights; missing files use the built-in weights)  --max-rounds R  --parallel P  --dice-seed D
// --first-game (4 turns a round, First Game Rules; default: the Operations Deck sets each round's turns)
// --commander NAME (every side whose commander deck has it plays it, e.g. --commander "Spearhead Doctrine"; otherwise each
// side is dealt a hand of 3 fully Modelled commanders from the game seed and picks one)
// --mirrors  --generations G  --reps R  --spread X  --share X  --margin X  --vs-dir DIR  --with-defaults  --no-styles
// --checkpoint N  --bench-games N  --bench-margin X  --reset-below X  --bench-search S (default turn) (training; see Train)
// --search greedy|turn|deep (how hard the AI thinks about a Maneuver turn; default greedy)  --vs-search (league side B)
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
    case "bench":
        Bench(options);
        break;
    case "picks":
        Picks(options);
        break;
    default:
        Console.Error.WriteLine($"Unknown command {command}: use play, train, league, stats, explain, bench or picks.");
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
    var records = new ConcurrentDictionary<int, string>();
    Parallel.For(0, games.Count, new ParallelOptions { MaxDegreeOfParallelism = options.Parallel }, i =>
    {
        var (left, right) = games[i];
        var seed = options.Seed * 1000 + i;
        var map = options.MapFor(i / 2); // a side-swapped pair on the same map
        var fight = Fight(map, left, right, weights[left.Name], weights[right.Name], seed, options.MaxRounds, options.DiceSeed + i, !options.FirstGame,
            options.Search, options.Search, options.Commander);
        var file = Path.Combine(options.Out, $"game-{i + 1:000}-{left.Name}-vs-{right.Name}-{map.Id}-seed{seed}.json".ToLowerInvariant());
        var json = fight.Match.History.ToJson();
        File.WriteAllText(file, json);
        records[i] = json;
        results[i] = ($"game {i + 1:000}: {fight.Line}", left, right, fight.Winner);
        Console.WriteLine(results[i].Line);
    });

    var summary = new StringBuilder();
    summary.AppendLine(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm}: {games.Count} games on {options.MapNames}, seed {options.Seed}");
    foreach (var (_, r) in results.OrderBy(p => p.Key))
        summary.AppendLine(r.Line);
    summary.AppendLine();
    summary.Append(WinTable(options.Factions, results.Values.Select(r => (r.Left.Name, r.Right.Name, r.Winner))));
    var commanders = BehaviourStats.CommanderReport(records.OrderBy(r => r.Key).Select(r => GameRecord.FromJson(r.Value)));
    summary.AppendLine();
    summary.Append(commanders);
    File.WriteAllText(Path.Combine(options.Out, "summary.txt"), summary.ToString());
    Console.WriteLine();
    Console.Write(WinTable(options.Factions, results.Values.Select(r => (r.Left.Name, r.Right.Name, r.Winner))));
    Console.WriteLine();
    Console.Write(commanders);
    Console.WriteLine($"Summary written to {Path.Combine(options.Out, "summary.txt")}");
}

/// <summary>
/// The pick study (<see cref="PickStudy"/>): per pairing and game index one trial (a seed, a map, sides alternating), played
/// once as usual and once for each card of each side's hand forced for that side. The dice come from the trial's seed in
/// every game of it, so the games differ only by the picks and what follows from them. No game logs are kept.
/// </summary>
static void Picks(Options options)
{
    var weights = options.Factions.ToDictionary(f => f.Name, f => Load(options.WeightsDir, f));
    var trials = Pairings(options.Factions, mirrors: false)
        .SelectMany(p => Enumerable.Range(0, options.Games).Select(i => i % 2 == 0 ? p : (p.B, p.A)))
        .Select((p, i) => (Index: i, Left: p.Item1, Right: p.Item2, Seed: options.Seed * 1000 + i, Map: options.MapFor(i / 2)))
        .ToList();
    var hands = trials.ToDictionary(t => t.Index, t =>
    {
        var setup = GameSetup.Create(t.Map, t.Left, t.Right);
        return (IReadOnlyDictionary<string, IReadOnlyList<string>>)setup.Teams.ToDictionary(team => team.Faction.Name,
            team => (IReadOnlyList<string>)[.. CommanderRules.Deal(team.Faction, new Random(t.Seed * 31 + team.Team.Value), modelledOnly: true).Select(c => c.Name)]);
    });
    var jobs = trials.SelectMany(t => new (string? Faction, string? Card)[] { (null, null) }
            .Concat(hands[t.Index].SelectMany(h => h.Value.Select(card => (Faction: (string?)h.Key, Card: (string?)card))))
            .Select(f => (Trial: t, Faction: f.Faction, Card: f.Card)))
        .ToList();
    Console.WriteLine($"Pick study: {trials.Count} trials, {jobs.Count} games ({string.Join(", ", options.Factions.Select(f => f.Name))}) on {options.MapNames}, seed {options.Seed}");

    var games = new ConcurrentBag<PickStudy.Game>();
    var done = 0;
    Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = options.Parallel }, job =>
    {
        var t = job.Trial;
        var faction = job.Faction;
        var card = job.Card;
        var setup = GameSetup.Create(t.Map, t.Left, t.Right);
        var forced = faction is null ? null : new Dictionary<TeamId, Commander>
        {
            [setup.Teams.First(team => team.Faction.Name == faction).Team] = Commanders.Named(card!)!,
        };
        var fight = Fight(t.Map, t.Left, t.Right, weights[t.Left.Name], weights[t.Right.Name], t.Seed, options.MaxRounds, t.Seed, !options.FirstGame,
            options.Search, options.Search, forcedCommanders: forced);
        var game = fight.Match.History.Game;
        games.Add(new PickStudy.Game(t.Index, t.Map.Name, t.Left.Name, t.Right.Name, card, faction,
            setup.Teams.ToDictionary(team => team.Faction.Name, team => game.VictoryPoints(team.Team)), fight.Winner,
            setup.Teams.ToDictionary(team => team.Faction.Name, team => game.State.CommanderOf(team.Team)?.Commander.Name), fight.Trouble is not null));
        var n = Interlocked.Increment(ref done);
        if (fight.Trouble is not null)
            Console.WriteLine($"  trouble in trial {t.Index} ({t.Left.Name} vs {t.Right.Name}, {card ?? "as usual"}): {fight.Trouble.Detail}");
        if (n % 25 == 0 || n == jobs.Count)
            Console.WriteLine($"  {n}/{jobs.Count} games");
    });

    var report = PickStudy.Report([.. games.OrderBy(g => g.Trial)], hands);
    File.WriteAllText(Path.Combine(options.Out, "picks.txt"), report);
    Console.WriteLine();
    Console.Write(report);
    Console.WriteLine($"Written to {Path.Combine(options.Out, "picks.txt")}");
}

/// <summary>
/// Per-faction tuning by self-play, so each faction's AI becomes good against everyone rather than against one
/// opponent. A game's result is mostly luck, so the run guards against keeping lucky changes and against drifting:
/// <list type="bullet">
/// <item>Every generation, for each faction: mutate its current weights (the champion; a few knobs, log-normal steps),
/// then play the candidate and the champion through the same games (same seeds, maps and dice) against every faction,
/// on both sides, plus candidate against champion in the mirror. Every other rep is against a fixed opponent (an
/// anchor: the weights the run started from, the opponent styles of <see cref="AiStyles"/> unless --no-styles, or a
/// past best) instead of that faction's current champion, so the factions cannot just adapt to each other's drift, nor
/// keep habits no AI of their own kind punishes.</item>
/// <item>A candidate that scores clearly more (--margin) plays a second batch on fresh seeds and replaces the champion
/// only if it clears the margin again. Step sizes grow after a success and shrink slowly after a failure.</item>
/// <item>Every --checkpoint generations the champions play a fixed benchmark against the starting weights of every
/// faction (and, unless --no-styles, in turn against each opponent style): the same games every time (seeds, maps, dice), and games replay exactly from their seeds, so the best
/// weights' score on it is known and an unchanged champion ties it exactly. A champion that beats the best's score by
/// --bench-margin then plays fresh benchmark games, and so does the best, on the same seeds; if it beats the best
/// there by the margin too, it becomes the faction's best: saved to --weights-dir and OUT/weights and added to the
/// anchors. A champion that fell below the best's score by --reset-below goes back to the best. So the saved weights
/// are never the result of drift, and the run never ends worse than it started.</item>
/// </list>
/// The current champions are saved in OUT/current (to inspect, or to resume with --weights-dir OUT/current).
/// </summary>
static void Train(Options options)
{
    // Ctrl+C (or SIGTERM) stops gracefully: the generation or benchmark being played is dropped; the best weights were
    // saved when they were found and the champions are saved now. A second Ctrl+C quits at once.
    using var stop = new CancellationTokenSource();
    void Stop(System.Runtime.InteropServices.PosixSignalContext context)
    {
        if (stop.IsCancellationRequested)
            return;
        context.Cancel = true;
        Console.Error.WriteLine("Stopping: saving the weights (Ctrl+C again to quit at once).");
        stop.Cancel();
    }
    using var sigint = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGINT, Stop);
    using var sigterm = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, Stop);

    Directory.CreateDirectory(options.WeightsDir!);
    var bestDir = Path.Combine(options.Out, "weights");
    var currentDir = Path.Combine(options.Out, "current");
    Directory.CreateDirectory(bestDir);
    Directory.CreateDirectory(currentDir);
    var random = new Random(options.Seed);
    var factions = options.Factions;
    var start = factions.ToDictionary(f => f.Name, f => Load(options.WeightsDir, f));
    var champions = new Dictionary<string, AiWeights>(start);
    var best = new Dictionary<string, AiWeights>(start);
    var bestScore = new Dictionary<string, double>(); // the best weights' score on the fixed benchmark (set 0)
    var startScore = new Dictionary<string, double>();
    // Fixed opponents: the starting weights (and the untrained defaults with --with-defaults), the opponent styles, then
    // each new best.
    var styles = options.Styles ? AiStyles.All.Select(s => s.Weights).ToList() : [];
    var anchors = factions.ToDictionary(f => f.Name, f => new List<AiWeights> { start[f.Name] }
        .Concat(options.WithDefaults ? [AiWeights.Default] : [])
        .Concat(styles)
        .ToList());
    var fixedAnchors = anchors.Values.First().Count;
    var spread = factions.ToDictionary(f => f.Name, _ => options.Spread);
    var log = Path.Combine(options.Out, "training.txt");
    void Write(string line)
    {
        Console.WriteLine(line);
        File.AppendAllText(log, line + Environment.NewLine);
    }
    void Save(string dir, IReadOnlyDictionary<string, AiWeights> weights, Faction f) =>
        File.WriteAllText(Path.Combine(dir, AiWeights.FileName(f.Name)), weights[f.Name].ToJson());

    // Games that crashed (scored as draws), had AI actions refused or do not replay: counted and logged after each
    // generation and benchmark, with the first few, so a bug cannot quietly skew a long run.
    var troubles = new ConcurrentQueue<string>();
    void Note(Trouble? trouble, MapEntry map, Faction left, Faction right, int seed)
    {
        if (trouble is not null)
            troubles.Enqueue($"{(trouble.Crashed ? "CRASH" : trouble.Mismatch ? "MISMATCH" : "REFUSED")} {map.Id} {left.Name} vs {right.Name} seed {seed}: {trouble.Detail}");
    }
    void ReportTroubles(string when)
    {
        var all = new List<string>();
        while (troubles.TryDequeue(out var t))
            all.Add(t);
        if (all.Count == 0)
            return;
        int Count(string kind) => all.Count(t => t.StartsWith(kind, StringComparison.Ordinal));
        Write($"  {when}: {all.Count} games with problems ({Count("CRASH")} crashed and scored as draws, {Count("REFUSED")} with refused AI actions, " +
              $"{Count("MISMATCH")} replay mismatches)");
        foreach (var t in all.Take(3))
            Write($"    {t}");
    }

    Write($"{DateTime.Now:yyyy-MM-dd HH:mm}: training {string.Join(", ", factions.Select(f => f.Name))}: " +
          $"{options.Generations} generations, {options.Reps} games per side per opponent, margin {options.Margin} (confirmed on fresh seeds), " +
          $"maps {options.MapNames}; benchmark every {options.Checkpoint} generations, {options.BenchGames} games per pairing, " +
          $"bench margin {options.BenchMargin:0.00}, reset below best -{options.ResetBelow:0.00}; search {options.Search}, benchmark search {options.BenchSearch}; " +
          (options.Styles ? $"opponent styles {string.Join(", ", AiStyles.All.Select(s => s.Name))}" : "no opponent styles"));
    if (options.Reps < options.MapPool.Count)
        Write($"  ({options.Reps} reps for {options.MapPool.Count} maps: each generation plays {options.Reps} of them, rotating; --reps {options.MapPool.Count} plays all)");

    // One batch of candidate-vs-champion games for the factions being tested: per faction the candidate's and the
    // champion's points in the cross games, and the candidate's points in the mirror. Null if stopped.
    Dictionary<string, (double Cand, double Inc, int Cross, double Mirror, int MirrorGames)>? Batch(
        int generation, int batch, IReadOnlyList<Faction> testing, IReadOnlyDictionary<string, AiWeights> candidates)
    {
        var jobs = new List<(Faction F, Faction Opponent, bool Left, int Seed, string Who, MapEntry Map, AiWeights Theirs)>();
        var slot = 0;
        foreach (var f in testing)
        {
            foreach (var g in factions)
            {
                for (var rep = 0; rep < options.Reps; rep++)
                {
                    // Each rep of a pairing on the next map, both sides on it; the rotation moves on every generation
                    // (and batch), so with fewer reps than maps each generation still plays a different one.
                    var map = options.MapFor(generation + batch + rep);
                    // Odd reps against one of the opponent's anchors (rotating), the rest against its current champion.
                    var pool = anchors[g.Name];
                    var theirs = rep % 2 == 1 ? pool[(generation + batch + rep / 2 + slot) % pool.Count] : champions[g.Name];
                    foreach (var left in new[] { true, false })
                    {
                        var seed = GameSeed(options.Seed, generation, batch, slot++);
                        if (g == f)
                        {
                            jobs.Add((f, g, left, seed, "mirror", map, champions[f.Name]));
                            continue;
                        }
                        jobs.Add((f, g, left, seed, "candidate", map, theirs));
                        jobs.Add((f, g, left, seed, "incumbent", map, theirs)); // same seed, map and opponent: same dice and AI noise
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
                var (left, right) = job.Left ? (job.F, job.Opponent) : (job.Opponent, job.F);
                var (wl, wr) = job.Left ? (mine, job.Theirs) : (job.Theirs, mine);
                var fight = Fight(job.Map, left, right, wl, wr, job.Seed, options.MaxRounds, job.Seed, !options.FirstGame, options.Search, options.Search);
                Note(fight.Trouble, job.Map, left, right, job.Seed);
                var team = job.Left ? MapLibrary.Team1 : MapLibrary.Team2;
                var winner = fight.Match.History.Game.Winner;
                points.Add((job.F.Name, job.Who, winner is null ? 0.5 : winner == team ? 1 : 0));
            });
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        return testing.ToDictionary(f => f.Name, f =>
        {
            var mine = points.Where(p => p.Faction == f.Name).ToList();
            var mirror = mine.Where(p => p.Who == "mirror").ToList();
            return (mine.Where(p => p.Who == "candidate").Sum(p => p.Points), mine.Where(p => p.Who == "incumbent").Sum(p => p.Points),
                mine.Count(p => p.Who == "candidate"), mirror.Sum(p => p.Points), mirror.Count);
        });
    }

    // The candidate's edge: cross points over the champion's, plus half its mirror margin (wins minus losses).
    static double Edge((double Cand, double Inc, int Cross, double Mirror, int MirrorGames) r) =>
        r.Cand - r.Inc + (r.Mirror - (r.MirrorGames - r.Mirror)) / 2;

    // The benchmark: each tested faction's weights against every faction's starting weights, both sides, --bench-games
    // per pairing; with the opponent styles, each pair of games (both sides) in turn against the starting weights or
    // one of the styles, and each of those on the maps in turn (so every style meets every map, not one style one map).
    // It plays with --bench-search (default turn: the planner people face, not the greedy one the generations use).
    // Set 0 is the fixed one (the same games every checkpoint); a generation's number gives that checkpoint's fresh
    // games. Score = share of points. Null if stopped.
    Dictionary<string, double>? Benchmark(IReadOnlyDictionary<string, AiWeights> weights, IReadOnlyList<Faction> testing, int set)
    {
        var jobs = new List<(Faction F, Faction Opponent, bool Left, int Seed, MapEntry Map, int Pair)>();
        var index = 0;
        var opponents = styles.Count + 1;
        foreach (var f in factions)
        {
            var game = 0; // this faction's games, over all its pairings
            foreach (var g in factions)
            {
                for (var i = 0; i < options.BenchGames; i++, index++, game++)
                {
                    // Seeds and maps depend only on the position in the full benchmark, so a subset plays the same games.
                    // Pair p meets opponent p % opponents, on the map one further along for each round of opponents.
                    var pair = game / 2;
                    var map = options.MapFor(pair / opponents + pair % opponents);
                    if (testing.Contains(f))
                        // Set 0 is the same for every --seed (fixed); a checkpoint's fresh set depends on the run.
                        jobs.Add((f, g, i % 2 == 0, GameSeed(set == 0 ? 0 : options.Seed, set, -1, index), map, pair));
                }
            }
        }
        var points = new ConcurrentBag<(string Faction, double Points)>();
        try
        {
            Parallel.ForEach(Partitioner.Create(jobs, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = options.Parallel, CancellationToken = stop.Token }, job =>
            {
                var (mine, theirs) = (weights[job.F.Name], BenchOpponent(job.Opponent, job.Pair));
                var (left, right) = job.Left ? (job.F, job.Opponent) : (job.Opponent, job.F);
                var (wl, wr) = job.Left ? (mine, theirs) : (theirs, mine);
                var fight = Fight(job.Map, left, right, wl, wr, job.Seed, options.MaxRounds, job.Seed, !options.FirstGame, options.BenchSearch, options.BenchSearch);
                Note(fight.Trouble, job.Map, left, right, job.Seed);
                var team = job.Left ? MapLibrary.Team1 : MapLibrary.Team2;
                var winner = fight.Match.History.Game.Winner;
                points.Add((job.F.Name, winner is null ? 0.5 : winner == team ? 1 : 0));
            });
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        return testing.ToDictionary(f => f.Name, f => points.Where(p => p.Faction == f.Name).Average(p => p.Points));
    }

    // The benchmark opponent for a pair of games: the faction's starting weights, then each style in turn.
    AiWeights BenchOpponent(Faction faction, int pair) =>
        pair % (styles.Count + 1) is var k and > 0 ? styles[k - 1] : start[faction.Name];
    if (styles.Count > 0 && factions.Count * options.BenchGames / 2 % (styles.Count + 1) != 0)
        Write($"  ({factions.Count * options.BenchGames / 2} benchmark pairs per faction do not split evenly over the starting weights and {styles.Count} styles: " +
              $"use a --bench-games that makes {factions.Count} x bench-games / 2 a multiple of {styles.Count + 1})");

    // A checkpoint: benchmark the champions; the ones that beat their best play fresh games against it; keep or reset.
    // False if stopped.
    bool Checkpoint(int generation)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // Unchanged champions score exactly what their best scored: only the changed ones need playing.
        var changed = factions.Where(f => !ReferenceEquals(champions[f.Name], best[f.Name])).ToList();
        if (Benchmark(champions, changed, 0) is not { } fixedScores)
            return false;
        var hopefuls = changed.Where(f => fixedScores[f.Name] > bestScore[f.Name] + options.BenchMargin).ToList();
        Dictionary<string, double>? freshChampion = [], freshBest = [];
        if (hopefuls.Count > 0 && ((freshChampion = Benchmark(champions, hopefuls, generation)) is null || (freshBest = Benchmark(best, hopefuls, generation)) is null))
            return false;
        foreach (var f in factions)
        {
            if (!fixedScores.TryGetValue(f.Name, out var score))
            {
                Write($"checkpoint {generation,3} {f.Name,-10} champion unchanged since the best ({100 * bestScore[f.Name]:0}% on the benchmark)");
                continue;
            }
            var line = $"checkpoint {generation,3} {f.Name,-10} champion {100 * score,3:0}% on the benchmark, best {100 * bestScore[f.Name]:0}%";
            if (freshChampion.TryGetValue(f.Name, out var mine) && freshBest.TryGetValue(f.Name, out var theirs))
            {
                line += $"; fresh games: champion {100 * mine:0}%, best {100 * theirs:0}%";
                if (mine >= theirs + options.BenchMargin)
                {
                    best[f.Name] = champions[f.Name];
                    bestScore[f.Name] = score;
                    Save(options.WeightsDir!, best, f);
                    Save(bestDir, best, f);
                    var pool = anchors[f.Name];
                    pool.Add(best[f.Name]);
                    if (pool.Count > fixedAnchors + 4) // the fixed ones and the last 4 bests
                        pool.RemoveAt(fixedAnchors);
                    line += "  NEW BEST (saved)";
                }
            }
            else if (score < bestScore[f.Name] - options.ResetBelow)
            {
                champions[f.Name] = best[f.Name];
                Save(currentDir, champions, f);
                spread[f.Name] = options.Spread;
                line += "  drifted: reset to the best";
            }
            Write(line);
        }
        Write($"checkpoint {generation,3} done in {clock.Elapsed.TotalSeconds:0}s");
        ReportTroubles($"checkpoint {generation}");
        return true;
    }

    // The starting weights' score on the fixed benchmark: the bar a champion has to clear.
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (Benchmark(start, factions, 0) is not { } startScores)
        {
            Write("stopped before training");
            return;
        }
        foreach (var f in factions)
            bestScore[f.Name] = startScore[f.Name] = startScores[f.Name];
        Write($"benchmark of the starting weights ({(styles.Count > 0 ? "against themselves and the styles, " : "")}{options.BenchGames} games per pairing, {clock.Elapsed.TotalSeconds:0}s): " +
              string.Join(", ", factions.Select(f => $"{f.Name} {100 * bestScore[f.Name]:0}%")));
        ReportTroubles("starting benchmark");
    }

    var played = 0;
    for (var generation = 1; generation <= options.Generations && !stop.IsCancellationRequested; generation++)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var candidates = factions.ToDictionary(f => f.Name, f => champions[f.Name].Mutate(random, spread[f.Name], options.Share));
        if (Batch(generation, 0, factions, candidates) is not { } results)
        {
            Write($"gen {generation,3} stopped: not counted");
            break;
        }
        var passed = factions.Where(f => Edge(results[f.Name]) >= options.Margin).ToList();
        Dictionary<string, (double Cand, double Inc, int Cross, double Mirror, int MirrorGames)>? confirm = [];
        if (passed.Count > 0 && (confirm = Batch(generation, 1, passed, candidates)) is null)
        {
            Write($"gen {generation,3} stopped while confirming: not counted");
            break;
        }
        played = generation;

        foreach (var f in factions)
        {
            var r = results[f.Name];
            var edge = Edge(r);
            var line = $"gen {generation,3} {f.Name,-10} candidate {r.Cand,4:0.#}/{r.Cross} vs champion {r.Inc,4:0.#}/{r.Cross}, " +
                       $"mirror {r.Mirror:0.#}/{r.MirrorGames}: edge {edge,5:0.#}";
            var accepted = false;
            if (confirm.TryGetValue(f.Name, out var again))
            {
                accepted = Edge(again) >= options.Margin;
                line += $", confirm {Edge(again),5:0.#}{(accepted ? "  ACCEPTED" : "")}";
            }
            if (accepted)
            {
                champions[f.Name] = candidates[f.Name];
                Save(currentDir, champions, f);
                spread[f.Name] = Math.Min(0.6, spread[f.Name] * 1.25);
            }
            else
            {
                // About one success in ten keeps the step size steady (a confirmed success is rarer than a lucky one).
                spread[f.Name] = Math.Max(0.05, spread[f.Name] * 0.975);
            }
            Write($"{line}  (spread {spread[f.Name]:0.00})");
        }
        var games = results.Values.Sum(r => 2 * r.Cross + r.MirrorGames) + confirm.Values.Sum(r => 2 * r.Cross + r.MirrorGames);
        Write($"gen {generation,3} done in {clock.Elapsed.TotalSeconds:0}s, {games} games");
        ReportTroubles($"gen {generation}");

        var last = generation == options.Generations;
        if ((generation % options.Checkpoint == 0 || last) && !Checkpoint(generation))
            Write($"checkpoint {generation,3} stopped: not counted");
    }
    foreach (var f in factions)
        Save(currentDir, champions, f);
    Write($"{DateTime.Now:yyyy-MM-dd HH:mm}: {(stop.IsCancellationRequested ? "stopped" : "done")} after {played} generations. " +
          $"Best weights on the fixed benchmark ({string.Join(", ", factions.Select(f => $"{f.Name} {100 * bestScore[f.Name]:0}% (start {100 * startScore[f.Name]:0}%)"))}) in " +
          $"{Path.GetFullPath(options.WeightsDir!)} and {Path.GetFullPath(bestDir)}; current champions in {Path.GetFullPath(currentDir)}");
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
        var vsSearch = options.VsSearch ?? options.Search;
        var (sl, sr) = job.ALeft ? (options.Search, vsSearch) : (vsSearch, options.Search);
        var fight = Fight(job.Map, left, right, wl, wr, job.Seed, options.MaxRounds, options.DiceSeed is { } d ? d + job.Seed : null, !options.FirstGame, sl, sr);
        var team = job.ALeft ? MapLibrary.Team1 : MapLibrary.Team2;
        var winner = fight.Match.History.Game.Winner;
        points.Add((job.A.Name, job.B.Name, winner is null ? 0.5 : winner == team ? 1 : 0));
    });

    var report = new StringBuilder();
    var searches = options.Search == SearchLimits.Greedy && options.VsSearch is null ? "" : $"; search {options.Search} (A) vs {options.VsSearch ?? options.Search} (B)";
    report.AppendLine(CultureInfo.InvariantCulture,
        $"{DateTime.Now:yyyy-MM-dd HH:mm}: league, {options.WeightsDir ?? "built-in"} (A) vs {options.VsDir ?? "defaults"} (B), {jobs.Count} games on {options.MapNames}{searches}");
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

/// <summary>
/// Times the AI's Maneuver decisions on a log: at the start of every turn in it, the side to move plans its first step
/// (with the --search level), and the time and positions scored are summed per turn.
/// </summary>
static void Bench(Options options)
{
    var record = GameRecord.FromJson(File.ReadAllText(options.Log ?? throw new ArgumentException("bench needs --log")));
    var history = new GameHistory(record.ToSetup());
    var times = new List<(double Seconds, long Scored)>();
    var gains = new List<double>();
    static string PlayTurn(ManeuverPlanner planner, Game game, TeamId team, EvalContext context, out Game end)
    {
        var steps = new List<string>();
        var cp = ManeuverPlanner.CpPerTurn;
        for (var i = 0; i < 12 && planner.Next(game.Clone(), team, cp, context) is { } step; i++)
        {
            var before = ManeuverPlanner.CpSpent(game, team);
            var texts = step.Select(a => { try { return a.Apply(game).Text; } catch (Exception e) when (e is InvalidOperationException or ArgumentException) { return "refused"; } });
            steps.Add(string.Join(" ", texts));
            cp -= ManeuverPlanner.CpSpent(game, team) - before;
        }
        end = game;
        return string.Join(" | ", steps);
    }
    foreach (var logged in record.Actions)
    {
        history.Do(logged.Action);
        if (logged.Action is not BeginTurn begin)
            continue;
        var game = history.Game.Clone();
        var w = Load(options.WeightsDir, game.Setup[begin.Team].Faction);
        var context = new EvalContext(game, begin.Team, TurnContext.Known(game, begin.Team, begin.Turn), w);
        var planner = new ManeuverPlanner(w, new Random(1))
        {
            Search = options.Search,
            ReplyWeights = Load(options.WeightsDir, game.Setup[game.Other(begin.Team)].Faction), // as the arena plays the enemy
        };
        var scored = Evaluator.Scored;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var played = PlayTurn(planner, game.Clone(), begin.Team, context, out var end);
        times.Add((clock.Elapsed.TotalSeconds, Evaluator.Scored - scored));
        var greedy = PlayTurn(new ManeuverPlanner(w, new Random(1)), game.Clone(), begin.Team, context, out var greedyEnd);
        var gain = Evaluator.Score(end, begin.Team, w, context) - Evaluator.Score(greedyEnd, begin.Team, w, context);
        gains.Add(gain);
        var (seconds, positions) = times[^1];
        Console.WriteLine($"round {game.Round} {game.Setup[begin.Team].Faction.Name} turn {begin.Turn}: {seconds:0.000}s, {positions} positions"
            + (played == greedy ? ", as greedy" : $", score {gain:+0.00;-0.00} against greedy\n  greedy: {greedy}\n  search: {played}"));
    }
    Console.WriteLine($"Different turns: {gains.Count(g => Math.Abs(g) > 1e-9)} of {gains.Count}, score gain {gains.Average():0.00} on average, {gains.Min():0.00} to {gains.Max():0.00}");
    Console.WriteLine($"{times.Count} turns, search {options.Search}: {times.Average(t => t.Seconds):0.000}s a turn on average, " +
        $"{times.Max(t => t.Seconds):0.000}s at most; {times.Average(t => t.Scored):0} positions scored a turn " +
        $"({1000 * times.Sum(t => t.Seconds) / Math.Max(1, times.Sum(t => t.Scored)):0.00} ms each)");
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

/// <summary>
/// A training game's seed from its parts (run seed, generation or benchmark set, batch, slot): the same in every run,
/// mixed in 64 bits (SplitMix64) and folded to a non-negative int, so no --seed overflows and runs do not share games.
/// </summary>
static int GameSeed(long run, long generation, long batch, long slot)
{
    var h = 0x9E3779B97F4A7C15UL;
    foreach (var part in new[] { run, generation, batch, slot })
    {
        h = (h ^ (ulong)part) + 0x9E3779B97F4A7C15UL;
        h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL;
        h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL;
        h ^= h >> 31;
    }
    return (int)(h & 0x3FFF_FFFF);
}

// A game between two AIs; Trouble says what went wrong, if anything (a crash scores as a draw).
static (string Line, Match Match, string? Winner, Trouble? Trouble) Fight(MapEntry map, Faction left, Faction right, AiWeights wLeft, AiWeights wRight, int seed, int maxRounds,
    int? diceSeed, bool operationsDeck, SearchLimits searchLeft, SearchLimits searchRight, string? commander = null,
    IReadOnlyDictionary<TeamId, Commander>? forcedCommanders = null)
{
    var setup = GameSetup.Create(map, left, right);
    // Commander hands come from the game seed (CMD-1): in training the candidate and the champion are dealt the same
    // hands, as they roll the same dice. Computer players are only dealt fully Modelled commanders.
    var hands = setup.Teams.ToDictionary(t => t.Team, t => CommanderRules.Deal(t.Faction, new Random(seed * 31 + t.Team.Value), modelledOnly: true));
    var forced = forcedCommanders ?? (commander is null ? null : setup.Teams
        .Where(t => Commanders.DeckFor(t.Faction).Any(c => c.Name.Equals(commander, StringComparison.OrdinalIgnoreCase)))
        .ToDictionary(t => t.Team, t => Commanders.DeckFor(t.Faction).First(c => c.Name.Equals(commander, StringComparison.OrdinalIgnoreCase))));
    // Each side's turn search plays the other's replies with the weights it actually plays with.
    var match = new Match(setup, new HeuristicAi(wLeft, seed * 7 + 1, search: searchLeft, opponent: wRight),
        new HeuristicAi(wRight, seed * 7 + 2, search: searchRight, opponent: wLeft), diceSeed)
    {
        MaxRounds = maxRounds,
        OperationsDeck = operationsDeck,
        Hands = hands,
        Commanders = forced,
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
        string? mismatch = null;
        if (replayProblem is not null || replay.Game.Winner != match.History.Game.Winner
            || setup.Teams.Any(t => replay.Game.VictoryPoints(t.Team) != match.History.Game.VictoryPoints(t.Team)))
        {
            mismatch = replayProblem ?? "different result";
            line += $"\n    REPLAY MISMATCH: {mismatch}";
        }
        var trouble = result.Problems.Count > 0 || mismatch is not null
            ? new Trouble(false, result.Problems.Count, mismatch is not null, mismatch is not null ? $"replay mismatch: {mismatch}" : result.Problems[0])
            : null;
        return (line, match, winner, trouble);
    }
    catch (Exception e)
    {
        var where = e.StackTrace?.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        return ($"{map.Name}: {left.Name} vs {right.Name}: CRASHED after {match.History.Log.Count} actions: {e}", match, null,
            new Trouble(true, 0, false, $"crashed after {match.History.Log.Count} actions: {e.GetType().Name}: {e.Message} {where}"));
    }
}

/// <summary>What went wrong in a game: it crashed, the rules refused AI actions, or its log does not replay the same.</summary>
internal sealed record Trouble(bool Crashed, int Refused, bool Mismatch, string Detail);

internal sealed record Options(
    IReadOnlyList<Faction> Factions, int Games, int Seed, string Out, string? WeightsDir, string? VsDir, int MaxRounds, int Parallel,
    int? DiceSeed, bool Mirrors, int Generations, int Reps, double Spread, double Share, double Margin, bool WithDefaults = false,
    string? Log = null, int At = 0, int Top = 8, bool FirstGame = false)
{
    /// <summary>A commander every side whose deck has it plays (--commander NAME), to test a new one.</summary>
    public string? Commander { get; init; }

    /// <summary>How hard the AI thinks about a Maneuver turn (--search greedy|turn|deep; default greedy, the fastest).</summary>
    public SearchLimits Search { get; init; } = SearchLimits.Greedy;

    /// <summary>League: how hard side B thinks (--vs-search; default the same as --search).</summary>
    public SearchLimits? VsSearch { get; init; }

    /// <summary>
    /// Training: how hard the AI thinks in the benchmark that picks the best weights (--bench-search; default turn).
    /// The generations play greedy for speed, but people face a turn search (the viewer's deep), so the weights kept are
    /// the ones that play best with it.
    /// </summary>
    public SearchLimits BenchSearch { get; init; } = SearchLimits.Turn;

    /// <summary>Training: also play the opponent styles of <see cref="AiStyles"/> (on by default; --no-styles).</summary>
    public bool Styles { get; init; } = true;

    public static readonly IReadOnlyList<Faction> AiFactions = HeuristicAi.Factions;

    /// <summary>Training: generations between benchmark checkpoints (--checkpoint).</summary>
    public int Checkpoint { get; init; } = 25;

    /// <summary>Training: benchmark games per faction pairing, sides alternating (--bench-games).</summary>
    public int BenchGames { get; init; } = 12;

    /// <summary>Training: how much more than the best a champion must score on the benchmark to become the best (--bench-margin).</summary>
    public double BenchMargin { get; init; } = 0.03;

    /// <summary>Training: a champion this far below the best on the benchmark goes back to the best (--reset-below).</summary>
    public double ResetBelow { get; init; } = 0.15;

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
                "--no-styles" => o with { Styles = false },
                "--search" => o with { Search = SearchLimits.Named(Value()) },
                "--vs-search" => o with { VsSearch = SearchLimits.Named(Value()) },
                "--bench-search" => o with { BenchSearch = SearchLimits.Named(Value()) },
                "--first-game" => o with { FirstGame = true },
                "--commander" => o with { Commander = Value() },
                "--map" => o with { MapPool = ParseMaps(Value()) },
                "--log" => o with { Log = Value() },
                "--at" => o with { At = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--top" => o with { Top = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--generations" => o with { Generations = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--reps" => o with { Reps = int.Parse(Value(), CultureInfo.InvariantCulture) },
                "--spread" => o with { Spread = double.Parse(Value(), CultureInfo.InvariantCulture) },
                "--share" => o with { Share = double.Parse(Value(), CultureInfo.InvariantCulture) },
                "--margin" => o with { Margin = double.Parse(Value(), CultureInfo.InvariantCulture) },
                "--checkpoint" => o with { Checkpoint = Math.Max(1, int.Parse(Value(), CultureInfo.InvariantCulture)) },
                "--bench-games" => o with { BenchGames = Math.Max(1, int.Parse(Value(), CultureInfo.InvariantCulture)) },
                "--bench-margin" => o with { BenchMargin = double.Parse(Value(), CultureInfo.InvariantCulture) },
                "--reset-below" => o with { ResetBelow = double.Parse(Value(), CultureInfo.InvariantCulture) },
                _ => throw new ArgumentException($"Unknown option {args[i]}"),
            };
        }
        return o;
    }
}
