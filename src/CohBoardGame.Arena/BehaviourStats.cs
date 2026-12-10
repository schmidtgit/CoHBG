using System.Globalization;
using System.Text;
using CohBoardGame.Model.Dice;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

/// <summary>
/// Replays saved games and counts what each faction's AI actually did with the tools the game gives it: units bought,
/// Tier Buildings (when, rebuilt, OKW trucks converted), transports (spawning into them, at a discount, getting in and
/// out, passengers firing out), machine guns (set-ups, pins, overwatch) and who dealt the damage. Damage and kills on a
/// target are shared between its attackers by dice placed.
/// </summary>
internal static class BehaviourStats
{
    private sealed class Tally
    {
        public int Games;
        public int Wins;
        public readonly Dictionary<string, int> Bought = [];
        public readonly Dictionary<string, int> SpawnedInto = [];   // passenger profile spawned into a transport
        public int DiscountedSpawns;                                 // ... paying less than its printed cost (SdKfz 250)
        public int DiscountManpower;                                 // ... Manpower saved that way
        public readonly List<(int Tier, int Round, bool Rebuilt, bool Truck)> TierBuilds = [];
        public readonly Dictionary<string, int> GotIn = [];         // passenger profile moved into a transport
        public int GotOut;
        public readonly Dictionary<string, int> PassengerPhases = []; // passenger profile present at a damage phase
        public int PassengersWithTargets;                              // ... with an enemy it could hit
        public double PassengerEnemyDistance;                          // ... summed distance to the nearest enemy
        public readonly Dictionary<string, int> PassengerShots = [];  // passenger profile that placed dice
        public double PassengerDamage;
        public double PassengerKills;
        public int TransportsLostLoaded;
        public int MgSetUps;
        public int Pins;
        public int OverwatchDamage;
        public readonly Dictionary<string, double> Damage = [];
        public readonly Dictionary<string, double> Kills = [];
        public readonly Dictionary<string, int> Lost = [];
        public double TotalDamage;
        public readonly Dictionary<string, int> Commanders = [];    // commander picked
        public readonly List<(int Tier, int Round)> Unlocks = [];
        public int FreeUnits;
        public int ProductionOn;
        public int Producing;                                        // producing units counted at each income step
        public int EliteSwaps;
        public int Heals;
        public int Advances;
        public int Trades;
        public readonly Dictionary<string, int> Abilities = [];      // paid abilities used, by kind
    }

    /// <summary>What happened to one commander over many games.</summary>
    private sealed class CommanderTally
    {
        public int Drawn;
        public int Picked;
        public int PickedWhenDrawn;
        public int Won;
        public readonly int[] Unlocked = new int[5];
        public int Abilities;
    }

    /// <summary>
    /// Per commander: how often it was drawn, picked (and picked when drawn), won when picked, each tier unlocked, and the
    /// abilities used, over the games' logs.
    /// </summary>
    public static string CommanderReport(IEnumerable<GameRecord> records)
    {
        var tallies = new SortedDictionary<string, CommanderTally>(StringComparer.Ordinal);
        var games = 0;
        foreach (var record in records)
        {
            games++;
            CountCommanders(record, tallies);
        }
        return CommanderText(tallies, games);
    }

    private static void CountCommanders(GameRecord record, SortedDictionary<string, CommanderTally> tallies)
    {
        CommanderTally Of(string name) => tallies.TryGetValue(name, out var t) ? t : tallies[name] = new CommanderTally();
        var history = new GameHistory(record.ToSetup());
        var hands = new Dictionary<TeamId, IReadOnlyList<string>>();
        foreach (var logged in record.Actions)
        {
            var action = logged.Action;
            try
            {
                history.Do(action);
            }
            catch (InvalidOperationException)
            {
                break;
            }
            var state = history.Game.State;
            string? CommanderOf(TeamId team) => state.CommanderOf(team)?.Commander.Name;
            switch (action)
            {
                case DrawCommanderHand draw:
                    hands[draw.Team] = draw.Cards;
                    foreach (var card in draw.Cards)
                        Of(card).Drawn++;
                    break;
                case SetCommanderHand set:
                    hands[set.Team] = set.Cards;
                    foreach (var card in set.Cards)
                        Of(card).Drawn++;
                    break;
                case ChooseCommander choose:
                    Of(choose.Commander).Picked++;
                    if (hands.TryGetValue(choose.Team, out var hand) && hand.Contains(choose.Commander))
                        Of(choose.Commander).PickedWhenDrawn++;
                    break;
                case UnlockCommanderTier unlock when CommanderOf(unlock.Team) is { } name && unlock.Tier is >= 1 and <= 4:
                    Of(name).Unlocked[unlock.Tier]++;
                    break;
                case UseCommanderAbility use when CommanderOf(use.Team) is { } name:
                    Of(name).Abilities++;
                    break;
                case CommanderHeal or MakeEliteVehicle or PantherAdvance or ToggleProduction or TradeExperience:
                    var team = action switch
                    {
                        TradeExperience t => t.Team,
                        CommanderHeal h when state.TryGetUnit(h.Unit, out var u) => u.Team,
                        MakeEliteVehicle e when state.TryGetUnit(e.Unit, out var u) => u.Team,
                        PantherAdvance a when state.TryGetUnit(a.Unit, out var u) => u.Team,
                        ToggleProduction p when state.TryGetUnit(p.Unit, out var u) => u.Team,
                        _ => (TeamId?)null,
                    };
                    if (team is { } owner && CommanderOf(owner) is { } user)
                        Of(user).Abilities++;
                    break;
            }
        }
        if (history.Game.Winner is { } winner && history.Game.State.CommanderOf(winner) is { } won)
            Of(won.Commander.Name).Won++;
    }

    private static string CommanderText(SortedDictionary<string, CommanderTally> tallies, int games)
    {
        var c = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        text.AppendLine(c, $"Commanders ({games} games, {tallies.Values.Count(t => t.Picked > 0)} different ones picked):");
        foreach (var (name, t) in tallies.OrderByDescending(p => p.Value.Picked).ThenByDescending(p => p.Value.Drawn).ThenBy(p => p.Key, StringComparer.Ordinal))
        {
            var pickRate = t.Drawn == 0 ? "" : string.Create(c, $" ({100.0 * t.PickedWhenDrawn / t.Drawn:0}% of draws)");
            var winRate = t.Picked == 0 ? "" : string.Create(c, $", won {t.Won} of {t.Picked} ({100.0 * t.Won / t.Picked:0}%)");
            text.AppendLine(c, $"  {name}: drawn {t.Drawn}, picked {t.Picked}{pickRate}{winRate}, tiers unlocked " +
                $"{t.Unlocked[1]}/{t.Unlocked[2]}/{t.Unlocked[3]}/{t.Unlocked[4]}, abilities used {t.Abilities}");
        }
        return text.ToString();
    }

    public static string Run(string directory)
    {
        var tallies = new SortedDictionary<string, Tally>(StringComparer.Ordinal);
        var commanders = new SortedDictionary<string, CommanderTally>(StringComparer.Ordinal);
        var files = Directory.GetFiles(directory, "game-*.json").OrderBy(f => f, StringComparer.Ordinal).ToList();
        var problems = new List<string>();
        foreach (var file in files)
        {
            var record = GameRecord.FromJson(File.ReadAllText(file));
            CountCommanders(record, commanders);
            var history = new GameHistory(record.ToSetup());
            Tally Of(TeamId team) => Get(tallies, history.Setup[team].Faction.Name);
            foreach (var team in history.Setup.Teams)
                Of(team.Team).Games++;
            for (var i = 0; i < record.Actions.Count; i++)
            {
                var action = record.Actions[i].Action;
                var before = history.Game;
                try
                {
                    Observe(before, action, Of);
                    history.Do(action);
                }
                catch (InvalidOperationException e)
                {
                    problems.Add($"{Path.GetFileName(file)}: action {i + 1}: {e.Message}");
                    break;
                }
                Observed(before, history.Game, action, Of);
            }
            if (history.Game.Winner is { } winner)
                Of(winner).Wins++;
        }
        return Report(tallies, files.Count, problems) + Environment.NewLine + CommanderText(commanders, files.Count);
    }

    private static Tally Get(SortedDictionary<string, Tally> tallies, string faction)
    {
        if (!tallies.TryGetValue(faction, out var tally))
            tallies[faction] = tally = new Tally();
        return tally;
    }

    private static void Add<TKey>(Dictionary<TKey, int> counts, TKey key, int amount = 1) where TKey : notnull =>
        counts[key] = counts.GetValueOrDefault(key) + amount;

    private static void Add<TKey>(Dictionary<TKey, double> counts, TKey key, double amount) where TKey : notnull =>
        counts[key] = counts.GetValueOrDefault(key) + amount;

    /// <summary>Before the action: the damage phase is resolved on a copy to see who hit what.</summary>
    private static void Observe(Game game, GameAction action, Func<TeamId, Tally> of)
    {
        if (action is not ResolveDamage damage)
            return;
        var state = game.State;
        var seen = state.Units.Select(u => u.Team).Distinct().ToDictionary(t => t, t => Visibility.SeenByTeam(state, t));
        foreach (var passenger in state.Units.Where(u => u.CarriedBy is not null))
        {
            var tally = of(passenger.Team);
            Add(tally.PassengerPhases, passenger.Profile.Name);
            var enemies = state.Units.Where(u => u.Team != passenger.Team && u.Hex is not null).ToList();
            if (enemies.Any(e => Combat.DiceAgainst(state, passenger, e, seen[passenger.Team]).Count > 0))
                tally.PassengersWithTargets++;
            var at = state.LocationOf(passenger);
            tally.PassengerEnemyDistance += enemies.Count == 0 ? 0 : enemies.Min(e => e.Hex!.Value.DistanceTo(at));
        }
        foreach (var shot in damage.Attacks.DistinctBy(a => a.Attacker))
        {
            if (state.TryGetUnit(shot.Attacker, out var attacker) && attacker.CarriedBy is not null)
                Add(of(attacker.Team).PassengerShots, attacker.Profile.Name);
        }

        var report = DamagePhase.Resolve(game.Clone(), damage.Attacks, new RecordedDice(damage.Dice));
        foreach (var target in report.Targets)
        {
            var dice = target.Attackers.Count;
            if (dice == 0)
                continue;
            foreach (var group in target.Attackers.GroupBy(a => a.Id))
            {
                var attacker = group.First();
                var share = (double)group.Count() / dice;
                var tally = of(attacker.Team);
                var passenger = state.TryGetUnit(attacker.Id, out var now) && now.CarriedBy is not null;
                Add(tally.Damage, attacker.Profile.Name, share * target.Roll.Damage);
                tally.TotalDamage += share * target.Roll.Damage;
                if (passenger)
                    tally.PassengerDamage += share * target.Roll.Damage;
                if (target.Destroyed)
                {
                    Add(tally.Kills, attacker.Profile.Name, share);
                    if (passenger)
                        tally.PassengerKills += share;
                }
            }
        }
        foreach (var pinned in report.Pinned)
            of(game.Other(pinned.Team)).Pins++;
    }

    /// <summary>After the action: what changed on the board.</summary>
    private static void Observed(Game before, Game after, GameAction action, Func<TeamId, Tally> of)
    {
        switch (action)
        {
            case BuyUnit buy:
            {
                if (before.Setup[buy.Team].Faction.Units.FirstOrDefault(p => p.Name == buy.Unit) is { } profile
                    && !Purchasing.IsFreeStartingUnit(before, buy.Team, profile)
                    && Purchasing.PriceOf(before, buy.Team, profile, buy.Hex) is var price && price != profile.Cost)
                {
                    of(buy.Team).DiscountedSpawns++;
                    of(buy.Team).DiscountManpower += profile.Cost.Manpower - price.Manpower;
                }
                var added = after.State.Units.Where(u => !before.State.TryGetUnit(u.Id, out _)).ToList();
                foreach (var unit in added)
                {
                    Add(of(unit.Team).Bought, unit.Profile.Name);
                    if (unit.CarriedBy is not null)
                        Add(of(unit.Team).SpawnedInto, unit.Profile.Name);
                }
                break;
            }
            case MoveUnit move when before.State.TryGetUnit(move.Unit, out var unit):
            {
                after.State.TryGetUnit(move.Unit, out var moved);
                if (unit.CarriedBy is null && moved?.CarriedBy is not null)
                    Add(of(unit.Team).GotIn, unit.Profile.Name);
                if (unit.CarriedBy is not null && moved is not null && moved.CarriedBy is null)
                    of(unit.Team).GotOut++;
                var lost = unit.Health - (moved?.Health ?? 0);
                if (lost > 0)
                    of(before.Other(unit.Team)).OverwatchDamage += lost;
                break;
            }
            case SetUpUnit setUp when before.State.TryGetUnit(setUp.Unit, out var unit) && unit.Stats.Has(UnitTraits.MachineGun):
                of(unit.Team).MgSetUps++;
                break;
            case BuildTier build:
                of(build.Team).TierBuilds.Add((build.Tier, before.Round, build.Tier <= before.EconomyOf(build.Team).Tier, build.Truck is not null));
                break;
            case ChooseCommander choose:
                Add(of(choose.Team).Commanders, choose.Commander);
                break;
            case UnlockCommanderTier unlock:
                of(unlock.Team).Unlocks.Add((unlock.Tier, before.Round));
                break;
            case SpawnCommanderUnit spawn:
                of(spawn.Team).FreeUnits++;
                foreach (var unit in after.State.Units.Where(u => !before.State.TryGetUnit(u.Id, out _)))
                    Add(of(unit.Team).Bought, unit.Profile.Name + " (free)");
                break;
            case ToggleProduction toggle when after.State.TryGetUnit(toggle.Unit, out var producer) && producer.Production is not null:
                of(producer.Team).ProductionOn++;
                break;
            case MakeEliteVehicle elite when after.State.TryGetUnit(elite.Unit, out var vehicle):
                of(vehicle.Team).EliteSwaps++;
                break;
            case CommanderHeal heal when after.State.TryGetUnit(heal.Unit, out var healed):
                of(healed.Team).Heals++;
                break;
            case PantherAdvance advance when after.State.TryGetUnit(advance.Unit, out var panther):
                of(panther.Team).Advances++;
                break;
            case TradeExperience trade:
                of(trade.Team).Trades++;
                break;
            case UseCommanderAbility use when CommanderRules.AbilityOf(before.State, use.Team, use.Tier) is { } ability:
                Add(of(use.Team).Abilities, ability.Kind.ToString());
                break;
            case CollectIncome income:
                of(income.Team).Producing += CommanderRules.Production(before.State, income.Team) is var made ? made.Manpower + made.Fuel + made.Munitions : 0;
                break;
        }

        foreach (var gone in before.State.Units.Where(u => !after.State.TryGetUnit(u.Id, out _)))
        {
            if (action is RemoveUnit)
                continue;
            Add(of(gone.Team).Lost, gone.Profile.Name);
            if (gone.Stats.Has(UnitTraits.Transport) && before.State.PassengerOf(gone.Id) is not null)
                of(gone.Team).TransportsLostLoaded++;
        }
    }

    private static string Report(SortedDictionary<string, Tally> tallies, int games, List<string> problems)
    {
        var text = new StringBuilder();
        var c = CultureInfo.InvariantCulture;
        text.AppendLine(c, $"{games} games");
        foreach (var (faction, t) in tallies)
        {
            static string List<T>(Dictionary<string, T> counts, Func<T, string> show) where T : IComparable<T> =>
                counts.Count == 0 ? "none" : string.Join(", ", counts.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {show(p.Value)}"));
            static string Int(int v) => v.ToString(CultureInfo.InvariantCulture);
            static string Dec(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

            text.AppendLine();
            text.AppendLine(c, $"{faction}: {t.Games} games, {t.Wins} won");
            text.AppendLine(c, $"  bought (per game): {string.Join(", ", t.Bought.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {(double)p.Value / t.Games:0.0}"))}");
            text.AppendLine(c, $"  tier buildings: {Tiers(t)}");
            text.AppendLine(c, $"  spawned into a transport: {List(t.SpawnedInto, Int)}; {t.DiscountedSpawns} at a discount ({t.DiscountManpower} Manpower saved)");
            text.AppendLine(c, $"  got into a transport: {List(t.GotIn, Int)}; got out {t.GotOut}");
            var phases = t.PassengerPhases.Values.Sum();
            text.AppendLine(c, $"  passengers at damage phases: {List(t.PassengerPhases, Int)}; {t.PassengersWithTargets} with a target, " +
                $"nearest enemy {(phases == 0 ? 0 : t.PassengerEnemyDistance / phases):0.0} hexes away on average");
            text.AppendLine(c, $"  passengers firing out: {List(t.PassengerShots, Int)}; damage {t.PassengerDamage:0.#} " +
                $"({(t.TotalDamage == 0 ? 0 : 100 * t.PassengerDamage / t.TotalDamage):0}% of all), kills {t.PassengerKills:0.#}");
            text.AppendLine(c, $"  transports lost with a passenger: {t.TransportsLostLoaded}");
            text.AppendLine(c, $"  MG set-ups {t.MgSetUps}, pins {t.Pins}, overwatch damage {t.OverwatchDamage}");
            text.AppendLine(c, $"  commander: {List(t.Commanders, Int)}; {CommanderTiers(t)}");
            text.AppendLine(c, $"  commander abilities: {t.FreeUnits} free units, {t.ProductionOn} production toggles ({t.Producing} resources produced), " +
                $"{t.EliteSwaps} elite vehicles, {t.Heals} paid heals/repairs, {t.Advances} Panther advances, {t.Trades} XP trades, " +
                $"{List(t.Abilities, Int)}");
            text.AppendLine(c, $"  damage by unit: {List(t.Damage, Dec)}");
            text.AppendLine(c, $"  kills by unit: {List(t.Kills, Dec)}");
            text.AppendLine(c, $"  lost: {List(t.Lost, Int)}");
        }
        foreach (var problem in problems)
            text.AppendLine(c, $"REPLAY PROBLEM {problem}");
        return text.ToString();
    }

    /// <summary>For each commander tier: how often it was unlocked and the average round.</summary>
    private static string CommanderTiers(Tally t)
    {
        var c = CultureInfo.InvariantCulture;
        var parts = t.Unlocks.GroupBy(u => u.Tier).OrderBy(g => g.Key)
            .Select(g => string.Create(c, $"tier {g.Key} {g.Count()}x (round {g.Average(u => u.Round):0.0})"))
            .ToList();
        return parts.Count == 0 ? "no tiers unlocked" : string.Join(", ", parts);
    }

    /// <summary>For each tier: in how many games it was built and the average round; rebuilds and trucks converted (OKW).</summary>
    private static string Tiers(Tally t)
    {
        var c = CultureInfo.InvariantCulture;
        var first = t.TierBuilds.Where(b => !b.Rebuilt).ToList();
        var parts = first.GroupBy(b => b.Tier).OrderBy(g => g.Key)
            .Select(g => string.Create(c, $"Tier {g.Key} in {g.Count()} of {t.Games} games (round {g.Average(b => b.Round):0.0} on average)"))
            .ToList();
        var rebuilt = t.TierBuilds.Count(b => b.Rebuilt);
        var trucks = t.TierBuilds.Count(b => b.Truck);
        if (rebuilt > 0)
            parts.Add(string.Create(c, $"{rebuilt} rebuilt"));
        if (trucks > 0)
            parts.Add(string.Create(c, $"{trucks} by converting a truck"));
        return parts.Count == 0 ? "none" : string.Join(", ", parts);
    }
}
