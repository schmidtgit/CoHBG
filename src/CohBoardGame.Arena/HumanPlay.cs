using System.Globalization;
using System.Text;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

/// <summary>
/// Play against the AI from the command line, one command at a time (play by correspondence): the game lives in a file
/// the viewer can load. Every command runs the same <see cref="MatchFlow"/> as the viewer: after your command the AI
/// plays until it is your decision again, and the board is printed.
/// <code>
///   human new  --file my.json --me US --ai Wehrmacht      start (you play Team 1; --map moro-river or trois-ponts for another map)
///   human show --file my.json                             the board and whose move it is
///   human do   --file my.json "move 3 4,5; end"           one or more commands, separated by ';'
/// </code>
/// Commands: place NAME C,R [DIR] | buy NAME C,R [DIR] | move ID C,R | setup ID DIR | pack ID | rotate ID +1/-1 |
/// wire ID | trap ID | sandbags ID DIR | toggle ID | retreat ID C,R | upgrade ID SLOT [OPTION] | tier | end |
/// mg A>T ... | fire A>T ... (T: a unit id, or @C,R for a hex or building; A:AP to fire one damage type) | resolve C,R | leave [C,R] |
/// suggest | range ID | targets ID | op top|bottom (pick the Operation when you go first). Directions: E NE NW W SW SE.
/// Hexes are printed board positions "column,row".
/// </summary>
internal static class HumanPlay
{
    public static int Run(string[] args)
    {
        if (args.Length == 0)
            return Usage();
        string? file = null, me = null, ai = null, commands = null, weightsDir = "src/CohBoardGame.Ai/Weights";
        var map = Maps.AcrossTheDon;
        for (var i = 1; i < args.Length; i++)
        {
            string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--file": file = Value(); break;
                case "--me": me = Value(); break;
                case "--ai": ai = Value(); break;
                case "--weights-dir": weightsDir = Value(); break;
                case "--map": map = Maps.Named(Value()); break;
                default: commands = commands is null ? args[i] : commands + ";" + args[i]; break;
            }
        }
        if (file is null)
            return Usage();

        switch (args[0])
        {
            case "new":
            {
                var mine = Faction(me ?? "US");
                var theirs = Faction(ai ?? "Wehrmacht");
                var setup = GameSetup.Create(map, mine, theirs);
                var session = new Session(new GameHistory(setup), [setup.Team2.Team], weightsDir);
                session.Run();
                var board = session.Board();
                session.Save(file);
                Console.Write(board);
                return 0;
            }
            case "show":
            {
                var session = Session.Load(file, weightsDir);
                Console.Write(session.Board());
                return 0;
            }
            case "do":
            {
                var session = Session.Load(file, weightsDir);
                var ok = true;
                foreach (var command in (commands ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var result = session.Command(command, file);
                    Console.WriteLine($"> {command}: {result ?? "ok"}");
                    if (result is not null && !result.StartsWith("note:", StringComparison.Ordinal))
                    {
                        ok = false;
                        break;
                    }
                    session.Run();
                }
                var board = session.Board();
                session.Save(file);
                Console.Write(board);
                return ok ? 0 : 2;
            }
            default:
                return Usage();
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("""
            human new  --file FILE --me US --ai Wehrmacht [--map moro-river|trois-ponts]   start (you play Team 1)
            human show --file FILE                          the board and whose move it is
            human do   --file FILE "command; command"       one or more commands
            Commands: place NAME C,R [DIR] | buy NAME C,R [DIR] | move ID C,R | setup ID DIR | pack ID | rotate ID +1/-1 |
            wire ID | trap ID | sandbags ID DIR | toggle ID | retreat ID C,R | upgrade ID SLOT [OPTION] | tier | end |
            mg A>T ... | fire A>T ... (T: a unit id, or @C,R for a hex or building; A:AP to fire one damage type) | resolve C,R | leave [C,R] |
            suggest | range ID | targets ID | op top|bottom (pick the Operation when you go first) |
            repair M>T ... (each Wrench of mechanic M on target T, ends the round; end: each on the most damaged).
            Commanders: hand NAME, NAME, NAME (the cards you drew) | deal (draw 3 for you) | commander NAME (pick) |
            unlock | free TIER NAME C,R [DIR] | ability TIER [ID] [C,R ...] [option N] | heal ID | elite ID | advance ID |
            produce ID [Manpower|Fuel|Munitions] | trade Manpower|Fuel|Munitions.
            Directions: E NE NW W SW SE. Hexes are printed board positions "column,row".
            """);
        return 1;
    }

    private static Faction Faction(string name) =>
        Factions.All.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"Unknown faction {name}");

    private sealed class Session
    {
        private readonly MatchFlow _flow;
        private readonly IReadOnlyList<TeamId> _aiTeams;
        private readonly TeamId _me;
        private int _shown;

        public Session(GameHistory history, IReadOnlyList<TeamId> aiTeams, string weightsDir, int shown = 0)
        {
            History = history;
            _aiTeams = aiTeams;
            _me = history.Setup.Teams.First(t => !aiTeams.Contains(t.Team)).Team;
            var ais = aiTeams.ToDictionary(t => t, t => (IGameAi)new HeuristicAi(Weights(weightsDir, history.Setup[t].Faction), Random.Shared.Next(), search: SearchLimits.Deep));
            _flow = new MatchFlow(history, ais);
            _shown = shown;
        }

        public GameHistory History { get; }

        private Game Game => History.Game;

        private static AiWeights Weights(string dir, Faction faction)
        {
            var file = Path.Combine(dir, AiWeights.FileName(faction.Name));
            return File.Exists(file) ? AiWeights.FromJson(File.ReadAllText(file)) : AiWeights.ForFaction(faction.Name);
        }

        public static Session Load(string file, string weightsDir)
        {
            var record = GameRecord.FromJson(File.ReadAllText(file));
            var history = GameHistory.FromRecord(record, out var problem);
            if (problem is not null)
                throw new InvalidDataException(problem);
            var shown = File.Exists(file + ".shown") ? int.Parse(File.ReadAllText(file + ".shown"), CultureInfo.InvariantCulture) : 0;
            return new Session(history, record.AiTeams ?? [history.Setup.Team2.Team], weightsDir, shown);
        }

        public void Save(string file)
        {
            File.WriteAllText(file, (History.ToRecord() with { AiTeams = _aiTeams }).ToJson());
            File.WriteAllText(file + ".shown", _shown.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Lets the AI and the bookkeeping run until it is our decision.</summary>
        public void Run()
        {
            for (var i = 0; i < 2000 && _flow.CanAdvance; i++)
                _flow.Advance();
        }

        // ------------------------------------------------------------------ commands

        public string? Command(string text, string file)
        {
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var p = _flow.Position;
            try
            {
                switch (words[0].ToLowerInvariant())
                {
                    case "hand":
                        return Do(new SetCommanderHand(_me, Commanders(text)));
                    case "deal":
                        return Do(new DrawCommanderHand(_me, [.. CommanderRules.Deal(Game.Setup[_me].Faction, Random.Shared, modelledOnly: false, Game.CoreCommanders).Select(c => c.Name)]));
                    case "commander":
                        return Do(new ChooseCommander(_me, Commanders(text).Single()));
                    case "unlock":
                        return Game.State.CommanderOf(_me)?.Next is { } nextTier ? Do(new UnlockCommanderTier(_me, nextTier.Number)) : "No tier left to unlock.";
                    case "free":
                    {
                        var (name, rest) = NameAndRest(words[2..]);
                        var facing = rest.Length > 1 ? Direction(rest[1]) : (HexDirection?)null;
                        return Do(new SpawnCommanderUnit(_me, int.Parse(words[1], CultureInfo.InvariantCulture), Profile(name).Name, Hex(rest[0]), facing));
                    }
                    case "ability":
                    {
                        UnitId? user = null;
                        var hexes = new List<HexCoord>();
                        var option = 0;
                        for (var i = 2; i < words.Length; i++)
                        {
                            if (words[i].Equals("option", StringComparison.OrdinalIgnoreCase))
                                option = int.Parse(words[++i], CultureInfo.InvariantCulture) - 1;
                            else if (words[i].Contains(','))
                                hexes.Add(Hex(words[i]));
                            else
                                user = Id(words[i]);
                        }
                        return Do(new UseCommanderAbility(_me, int.Parse(words[1], CultureInfo.InvariantCulture), user, hexes.Count > 0 ? hexes : null, option));
                    }
                    case "heal":
                        return Do(new CommanderHeal(Id(words[1])));
                    case "elite":
                        return Do(new MakeEliteVehicle(Id(words[1])));
                    case "advance":
                        return Do(new PantherAdvance(Id(words[1])));
                    case "produce":
                        return Do(new ToggleProduction(Id(words[1]), words.Length > 2 ? Enum.Parse<ResourceType>(words[2], ignoreCase: true) : null));
                    case "trade":
                        return Do(new TradeExperience(_me, Enum.Parse<ResourceType>(words[1], ignoreCase: true)));
                    case "place" or "buy":
                    {
                        var (name, rest) = NameAndRest(words[1..]);
                        var profile = Profile(name);
                        var facing = rest.Length > 1 ? Direction(rest[1]) : Sandbox.StartFacing(Game.State.Map, _me, profile);
                        return Do(new BuyUnit(_me, profile.Name, Hex(rest[0]), facing));
                    }
                    case "op":
                        return Do(new PickOperation(_me, words[1].ToLowerInvariant() is "top" or "short" ? OperationSide.Top
                            : words[1].ToLowerInvariant() is "bottom" or "long" ? OperationSide.Bottom
                            : throw new ArgumentException("op top (2–4 turns) or op bottom (3–5 turns).")));
                    case "move":
                        return Do(new MoveUnit(Id(words[1]), Hex(words[2])));
                    case "setup":
                        return Do(new SetUpUnit(Id(words[1]), Direction(words[2])));
                    case "pack":
                        return Do(new PackUpUnit(Id(words[1])));
                    case "rotate":
                        return Do(new RotateUnit(Id(words[1]), int.Parse(words[2], CultureInfo.InvariantCulture)));
                    case "wire":
                        return Do(new BuildDefenses(Id(words[1]), [new DefensePiece(DefenseKind.BarbedWire)]));
                    case "trap":
                        return Do(new BuildDefenses(Id(words[1]), [new DefensePiece(DefenseKind.TankTrap)]));
                    case "sandbags":
                        return Do(new BuildDefenses(Id(words[1]), [new DefensePiece(DefenseKind.Sandbags, Direction(words[2]))]));
                    case "toggle":
                        return Do(new ToggleCaptureMode(Id(words[1])));
                    case "retreat":
                        return Do(new RetreatUnit(Id(words[1]), Hex(words[2])));
                    case "upgrade":
                        return Do(new BuyUpgrade(Id(words[1]), int.Parse(words[2], CultureInfo.InvariantCulture),
                            words.Length > 3 ? int.Parse(words[3], CultureInfo.InvariantCulture) : 0));
                    case "tier":
                        return Purchasing.NextBuilding(Game, _me) is { } next ? Do(new BuildTier(_me, next.Tier)) : "No tier left to build.";
                    case "resolve":
                        return p.Step == MatchStep.FailedAssault && p.Unit is { } unit ? Do(new ResolveAssault(unit, Hex(words[1]))) : "No failed assault of yours.";
                    case "leave":
                        return p.Step == MatchStep.LeaveBuilding && p.Unit is { } inside
                            ? Do(new LeaveBuilding(inside, words.Length > 1 ? Hex(words[1]) : null))
                            : "No fallen building of yours to leave.";
                    case "end":
                        switch (p.Step)
                        {
                            case MatchStep.Maneuver:
                                _flow.CloseTurn(_me);
                                break;
                            case MatchStep.FinalRetreats:
                                _flow.CloseRetreats(_me);
                                break;
                            case MatchStep.Smoke:
                                _flow.CloseSmoke(_me);
                                break;
                            case MatchStep.Purchases:
                                _flow.ClosePurchases(_me);
                                break;
                            case MatchStep.Repairs:
                                _flow.CloseRepairs(Supply.AutoRepairs(Game.State, _me));
                                break;
                            default:
                                return $"Nothing to end in {p.Step}.";
                        }
                        return null;
                    case "repair":
                    {
                        if (p.Step != MatchStep.Repairs)
                            return $"Repairs are chosen at the end of the Supply Phase (now: {p.Step}).";
                        _flow.CloseRepairs(words[1..].Select(word => word.Split('>')).Select(m => new RepairOrder(Id(m[0]), Id(m[1]))).ToList());
                        return null;
                    }
                    case "mg":
                    {
                        var mine = Assignments(words[1..]);
                        File.WriteAllText(file + ".mg", string.Join(' ', words[1..]));
                        var pins = _flow.CommitMachineGuns(mine);
                        var ai = _flow.CommittedMachineGuns!.Where(a => Game.State.TryGetUnit(a.Attacker, out var gun) && gun.Team != _me).Select(Text);
                        return "note: machine guns committed; AI: " + string.Join(", ", ai.DefaultIfEmpty("none"))
                            + "; pinned: " + string.Join(", ", pins.Select(id => Name(Game.State[id])).DefaultIfEmpty("none"));
                    }
                    case "fire":
                    {
                        if (File.Exists(file + ".mg"))
                        {
                            _flow.CommitMachineGuns(Assignments(File.ReadAllText(file + ".mg").Split(' ', StringSplitOptions.RemoveEmptyEntries)));
                            File.Delete(file + ".mg");
                        }
                        var resolve = _flow.RollDamage(Assignments(words[1..]));
                        return "note: " + string.Join(", ", resolve.Attacks.Select(Text));
                    }
                    case "suggest":
                    {
                        var plan = Targeting.Plan(Game.State, _me, AiWeights.Default.ForGame(Game), Visibility.SeenByTeam(Game.State, _me));
                        return "note: " + string.Join(" ", plan.Assignments.Select(Short)) + $"  (worth {plan.ExpectedValue:0.0})";
                    }
                    case "range":
                    {
                        var u = Game.State[Id(words[1])];
                        var range = Movement.RangeOf(Game.State, u);
                        return "note: " + string.Join(" ", range.Destinations.Where(d => d.Value > 0).OrderBy(d => d.Value)
                            .Select(d => $"{Pos(d.Key)}:{d.Value}"))
                            + (range.Assaults.Count > 0 ? "  assault: " + string.Join(" ", range.Assaults.Select(d => $"{Pos(d.Key)}:{d.Value}")) : "")
                            + (range.Embarks.Count > 0 ? "  embark: " + string.Join(" ", range.Embarks.Select(d => $"{Pos(d.Key)}:{d.Value}")) : "");
                    }
                    case "targets":
                    {
                        var u = Game.State[Id(words[1])];
                        var seen = Visibility.SeenByTeam(Game.State, u.Team);
                        var lines = Game.State.Units.Where(e => e.Team != u.Team && e.Hex is not null)
                            .Select(e => (e, dice: Combat.DiceAgainst(Game.State, u, e, seen)))
                            .Where(x => x.dice.Count > 0)
                            .Select(x => $"{Name(x.e)}: {x.dice.Count} dice, kill {Combat.KillChance(Combat.Odds(Combat.PoolAgainst(Game.State, x.e, [new Hit(u, x.dice)])), x.e.Health):P0}");
                        return "note: " + string.Join("; ", lines.DefaultIfEmpty("nothing in range"));
                    }
                    default:
                        return $"Unknown command {words[0]}.";
                }
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException or IndexOutOfRangeException)
            {
                return e.Message;
            }
        }

        private string? Do(GameAction action)
        {
            if (_flow.WhyNot(action, _me) is { } why)
                return why;
            History.Do(action);
            return null;
        }

        /// <summary>A unit of our faction, or one our commander gives access to, by name (any case).</summary>
        private UnitProfile Profile(string name) =>
            Game.Setup[_me].Faction.Units.Concat(CohBoardGame.Model.Content.Commanders.DeckFor(Game.Setup[_me].Faction).SelectMany(c => c.Units))
                .FirstOrDefault(u => u.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"No unit called {name}.");

        /// <summary>Commanders named after the command word, separated by commas (any case).</summary>
        private static IReadOnlyList<string> Commanders(string text) =>
        [
            .. text[(text.IndexOf(' ') + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(n => CohBoardGame.Model.Content.Commanders.All.FirstOrDefault(c => c.Name.Equals(n, StringComparison.OrdinalIgnoreCase))?.Name
                    ?? throw new ArgumentException($"No commander called {n}.")),
        ];

        private static (string Name, string[] Tail) NameAndRest(string[] words)
        {
            var hex = Array.FindIndex(words, w => w.Contains(',', StringComparison.Ordinal));
            return (string.Join(' ', words[..hex]), words[hex..]);
        }

        private static UnitId Id(string text) => new(int.Parse(text.TrimStart('#'), CultureInfo.InvariantCulture));

        private static HexCoord Hex(string text)
        {
            var parts = text.TrimStart('@').Split(',');
            return MapLibrary.At(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
        }

        private static HexDirection Direction(string text) => text.ToUpperInvariant() switch
        {
            "E" => HexDirection.East,
            "NE" => HexDirection.NorthEast,
            "NW" => HexDirection.NorthWest,
            "W" => HexDirection.West,
            "SW" => HexDirection.SouthWest,
            "SE" => HexDirection.SouthEast,
            _ => throw new ArgumentException($"Direction {text}: use E NE NW W SW SE."),
        };

        private static List<Assignment> Assignments(string[] words) => words.Select(word =>
        {
            var parts = word.Split('>');
            var attacker = parts[0].Split(':');
            DamageType? only = attacker.Length > 1 ? Enum.Parse<DamageType>(attacker[1], ignoreCase: true) : null;
            return parts[1].StartsWith('@')
                ? new Assignment(Id(attacker[0]), Only: only, Hex: Hex(parts[1]))
                : new Assignment(Id(attacker[0]), Id(parts[1]), only);
        }).ToList();

        // ------------------------------------------------------------------ printing

        private static string Pos(HexCoord hex)
        {
            var (c, r) = MapLibrary.BoardPosition(hex);
            return $"{c},{r}";
        }

        private string Name(Unit u) => $"#{u.Id.Value} {u.Profile.Name}{(u.Team == _me ? "" : " (AI)")}";

        private string Name(UnitId id) => Game.State.TryGetUnit(id, out var unit) ? Name(unit) : $"#{id.Value} (destroyed)";

        private string Text(Assignment a) =>
            $"{Name(a.Attacker)}{(a.Only is { } t ? $" [{t}]" : "")} → "
            + (a.Target is { } target ? Name(target) : a.Hex is { } hex ? $"hex {Pos(hex)}" : "?");

        private static string Short(Assignment a) =>
            $"{a.Attacker.Value}{(a.Only is { } t ? ":" + t : "")}>{(a.Target is { } target ? target.Value.ToString(CultureInfo.InvariantCulture) : "@" + Pos(a.Hex!.Value))}";

        public string Board()
        {
            var game = Game;
            var state = game.State;
            var text = new StringBuilder();

            // What happened since the last look.
            var log = History.Log;
            for (var i = Math.Min(_shown, log.Count); i < log.Count; i++)
            {
                if (log[i].Action is not (BeginTurn or EndTurn or EndRetreats))
                    text.AppendLine($"  r{log[i].Round}: {log[i].Text}");
            }
            _shown = log.Count;

            // The map: each hex shows structure (B building, D destroyed, K other) or water (~), cover lines (,), Spawn
            // Area (A, B), flag (V M F U and owner a/b/-), wire (w), tank trap (t), units (team a/b and id, + loaded).
            var tiles = state.Map.Tiles.ToDictionary(t => MapLibrary.BoardPosition(t.Coord), t => t);
            var maxCol = tiles.Keys.Max(k => k.Column);
            var maxRow = tiles.Keys.Max(k => k.Row);
            text.Append("      ");
            for (var c = 0; c <= maxCol; c++)
                text.Append($"{c,-8}");
            text.AppendLine();
            for (var r = 0; r <= maxRow; r++)
            {
                text.Append($"{r,3} ");
                text.Append(r % 2 == 1 ? "" : "    ");
                for (var c = 0; c <= maxCol; c++)
                {
                    if (!tiles.TryGetValue((c, r), out var tile))
                    {
                        text.Append("        ");
                        continue;
                    }
                    text.Append($"{Cell(game, tile),-8}");
                }
                text.AppendLine();
            }

            // Units.
            foreach (var team in game.Setup.Teams)
            {
                var economy = game.EconomyOf(team.Team);
                var income = game.Income(team.Team);
                text.AppendLine($"{(team.Team == _me ? "YOU" : "AI ")} {team.Faction.Name} ({(team.Team == game.Setup.Team1.Team ? "a" : "b")}): "
                    + $"{economy.Stockpile.Victory} VP, {economy.Stockpile.Manpower}M {economy.Stockpile.Fuel}F {economy.Stockpile.Munitions}U {economy.Experience}XP, "
                    + $"income +{income.Victory}VP {income.Manpower}M {income.Fuel}F {income.Munitions}U, tier {economy.Tier}");
                if (state.HandOf(team.Team) is { } hand && state.CommanderOf(team.Team) is null)
                    text.AppendLine($"  hand: {string.Join(", ", hand.Cards.Select(c => c.Name))}");
                if (state.CommanderOf(team.Team) is { } commander)
                {
                    text.AppendLine($"  commander: {commander.Commander.Name}, {commander.Unlocked} of {commander.Commander.Tiers.Length} tiers" +
                        (commander.Next is { } next ? $", next: tier {next.Number} {next.Name} ({next.Cost} XP{(next.Support == SupportLevel.TableOnly ? ", table-only" : "")})" : "") +
                        (commander.FreeUnits.Length > 0 ? $", free units to place from tiers {string.Join(",", commander.FreeUnits)}" : ""));
                    foreach (var (tier, _, ability) in commander.Active<Ability>())
                        text.AppendLine($"    ability (tier {tier}): {ability.Kind} {ability.Units?.Text} for {ability.Cost}{(commander.UsedThisRound.Contains(tier) ? " (used this round)" : "")}");
                }
                foreach (var u in state.Units.Where(u => u.Team == team.Team).OrderBy(u => u.Id.Value))
                {
                    var where = u.CarriedBy is { } carrier ? $"in #{carrier.Value}" : Pos(u.Hex!.Value);
                    var status = new List<string>();
                    if (u.IsSetUp)
                        status.Add($"set up {u.Facing}");
                    else if (u.Type.HasPermanentFacing() && u.Facing is { } f)
                        status.Add($"facing {f}");
                    foreach (var s in new[] { UnitStatus.Pinned, UnitStatus.Retreating, UnitStatus.Assaulting, UnitStatus.Slowed, UnitStatus.NoFire })
                    {
                        if (u.Has(s))
                            status.Add(s.ToString().ToLowerInvariant());
                    }
                    if (u.PurchasedUpgrades.Length > 0)
                        status.Add("upgrades " + string.Join(",", u.PurchasedUpgrades.Select(b => b.Slot)));
                    var cp = $"{CommandPoints.Limit(u) - u.CpSpent}cp{(u.Stats.SpeedDice > 0 ? $"+{CommandPoints.SpeedDiceLeft(u)}sd" : "")}";
                    text.AppendLine($"   #{u.Id.Value,-3} {u.Profile.Name,-22} {where,-7} hp {u.Health}/{u.Stats.MaxHealth}  rng {u.Stats.Range}  {cp,-8} {string.Join(", ", status)}");
                }
            }

            var p = _flow.Position;
            var whose = p.Team is { } t ? (t == _me ? "YOUR" : "AI's") : "";
            var extra = p.Step == MatchStep.Maneuver && p.Team == _me ? $", {ManeuverPlanner.CpPerTurn - _flow.CpSpentThisTurn(_me)} CP left" : "";
            var of = p.Step == MatchStep.Maneuver ? $" of {Operations.KnownText(game, _me, p.Turn)}" : "";
            text.AppendLine($"Round {game.Round}: {whose} {p.Step}{(p.Turn > 0 ? $" turn {p.Turn}{of}" : "")}{extra}{(p.Unit is { } id ? $" (unit #{id.Value})" : "")}"
                + (game.IsOver ? $"  GAME OVER, winner {game.Setup[game.Winner!.Value].Faction.Name}" : ""));
            if (game.Operation is { } op)
            {
                text.AppendLine(op.Side is { } side
                    ? $"Operation: {(side == OperationSide.Top ? "short (2–4)" : "long (3–5)")} picked by {(op.Team == _me ? "you" : "the AI")}"
                      + (op.Team == _me ? $": {op.Card.Turns(side)} turns" : "")
                    : op.Team == _me ? $"Your Operations card: top {op.Card.Top} turns, bottom {op.Card.Bottom} turns. Pick: op top | op bottom" : "The AI is picking its Operation.");
            }
            if (game.UsesOperations && game.OperationsDiscard.Count > 0)
                text.AppendLine($"Operations discard: {string.Join(", ", game.OperationsDiscard.Select(c => $"{c.Top}/{c.Bottom}"))}");
            foreach (var problem in _flow.Problems)
                text.AppendLine($"  problem: {problem}");
            return text.ToString();
        }

        private string Cell(Game game, Tile tile)
        {
            var state = game.State;
            var hex = tile.Coord;
            var sb = new StringBuilder();
            sb.Append(tile.Terrain == Terrain.Water ? '~' : tile.Structure switch
            {
                StructureKind.Building => 'B',
                StructureKind.DestroyedBuilding => 'D',
                StructureKind.None => HexDirections.All.Any(d => tile.Edges.Cover(d) != CoverLevel.None) ? ',' : '.',
                _ => 'K',
            });
            if (tile.SpawnArea is { } spawn)
                sb.Append(spawn == game.Setup.Team1.Team ? 'A' : 'B');
            if (tile.ControlPoint is { } flag)
            {
                var kind = flag.Income.Victory > 0 ? 'V' : flag.Income.Fuel > 0 ? 'F' : flag.Income.Munitions > 0 ? 'U' : 'M';
                var owner = state.FlagAt(hex) is { } o ? (o == game.Setup.Team1.Team ? 'a' : 'b') : '-';
                sb.Append(kind).Append(owner);
            }
            var defenses = state.HexAt(hex);
            if (defenses.BarbedWire)
                sb.Append('w');
            if (state.HasTankTrap(hex))
                sb.Append('t');
            foreach (var u in state.UnitsOn(hex))
            {
                sb.Append(u.Team == game.Setup.Team1.Team ? 'a' : 'b').Append(u.Id.Value);
                if (state.PassengerOf(u.Id) is not null)
                    sb.Append('+');
            }
            return sb.ToString();
        }
    }
}
