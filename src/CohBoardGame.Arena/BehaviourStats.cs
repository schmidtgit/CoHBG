using System.Globalization;
using System.Text;
using CohBoardGame.Model.Dice;
using CohBoardGame.Model.Log;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

/// <summary>
/// Replays saved games and counts what each faction's AI actually did with the tools the game gives it: units bought,
/// transports (spawning into them, getting in and out, passengers firing out), machine guns (set-ups, pins, overwatch)
/// and who dealt the damage. Damage and kills on a target are shared between its attackers by dice placed.
/// </summary>
internal static class BehaviourStats
{
    private sealed class Tally
    {
        public int Games;
        public int Wins;
        public readonly Dictionary<string, int> Bought = [];
        public readonly Dictionary<string, int> SpawnedInto = [];   // passenger profile spawned into a transport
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
    }

    public static string Run(string directory)
    {
        var tallies = new SortedDictionary<string, Tally>(StringComparer.Ordinal);
        var files = Directory.GetFiles(directory, "game-*.json").OrderBy(f => f, StringComparer.Ordinal).ToList();
        var problems = new List<string>();
        foreach (var file in files)
        {
            var record = GameRecord.FromJson(File.ReadAllText(file));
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
        return Report(tallies, files.Count, problems);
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
            text.AppendLine(c, $"  spawned into a transport: {List(t.SpawnedInto, Int)}");
            text.AppendLine(c, $"  got into a transport: {List(t.GotIn, Int)}; got out {t.GotOut}");
            var phases = t.PassengerPhases.Values.Sum();
            text.AppendLine(c, $"  passengers at damage phases: {List(t.PassengerPhases, Int)}; {t.PassengersWithTargets} with a target, " +
                $"nearest enemy {(phases == 0 ? 0 : t.PassengerEnemyDistance / phases):0.0} hexes away on average");
            text.AppendLine(c, $"  passengers firing out: {List(t.PassengerShots, Int)}; damage {t.PassengerDamage:0.#} " +
                $"({(t.TotalDamage == 0 ? 0 : 100 * t.PassengerDamage / t.TotalDamage):0}% of all), kills {t.PassengerKills:0.#}");
            text.AppendLine(c, $"  transports lost with a passenger: {t.TransportsLostLoaded}");
            text.AppendLine(c, $"  MG set-ups {t.MgSetUps}, pins {t.Pins}, overwatch damage {t.OverwatchDamage}");
            text.AppendLine(c, $"  damage by unit: {List(t.Damage, Dec)}");
            text.AppendLine(c, $"  kills by unit: {List(t.Kills, Dec)}");
            text.AppendLine(c, $"  lost: {List(t.Lost, Int)}");
        }
        foreach (var problem in problems)
            text.AppendLine(c, $"REPLAY PROBLEM {problem}");
        return text.ToString();
    }
}
