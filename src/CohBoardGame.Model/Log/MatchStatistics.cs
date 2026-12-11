using CohBoardGame.Model.Dice;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.Rules;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Log;

/// <summary>
/// One team's match in numbers, worked out from the log (a saved game has everything needed): what it earned and spent,
/// the dice it placed and the damage it did and took, its units, flags and VP.
/// </summary>
public sealed class TeamStatistics(TeamId team)
{
    public TeamId Team { get; } = team;

    /// <summary>Manpower, Fuel and Munitions gained (income, production, refunds) and spent (units, upgrades, buildings, abilities).</summary>
    public ResourceAmounts Earned { get; internal set; }
    public ResourceAmounts Spent { get; internal set; }

    public int ExperienceEarned { get; internal set; }
    public int ExperienceSpent { get; internal set; }

    /// <summary>Attack dice it placed on enemy units in the Damage Phases (HE included; commander strikes count for the striker).</summary>
    public int DicePlaced { get; internal set; }

    /// <summary>Health its fire (Damage Phase, Overwatch, strikes) took off enemy units; a destroyed unit counts the health it had left.</summary>
    public int DamageDealt { get; internal set; }

    /// <summary>Health its own units lost to the enemy.</summary>
    public int DamageTaken { get; internal set; }

    /// <summary>Damage its units' defense dice blocked in the Damage Phases.</summary>
    public int DamageBlocked { get; internal set; }

    /// <summary>Units it put on the board: bought, starting Infantry, commander units.</summary>
    public int UnitsFielded { get; internal set; }

    /// <summary><see cref="UnitsFielded"/> by type (Weapon Teams are Infantry).</summary>
    public IReadOnlyDictionary<UnitType, int> FieldedByType => _fielded;
    internal readonly Dictionary<UnitType, int> _fielded = Enum.GetValues<UnitType>().ToDictionary(t => t, _ => 0);

    /// <summary>Its units destroyed (removed by hand, or a truck turned into a building, does not count).</summary>
    public int UnitsLost { get; internal set; }

    /// <summary>Enemy units destroyed.</summary>
    public int UnitsDestroyed { get; internal set; }

    /// <summary>Flags it took in Supply Phases (from neutral or from the enemy).</summary>
    public int FlagsCaptured { get; internal set; }

    public int Assaults { get; internal set; }
    public int AbilitiesUsed { get; internal set; }

    /// <summary>Victory Points at the end of each round played (and at the end of the log, for a round still going).</summary>
    public List<int> VictoryByRound { get; } = [];

    public int VictoryPoints { get; internal set; }

    /// <summary>VP from flags it held in the Supply Phases.</summary>
    public int VictoryFromFlags { get; internal set; }

    /// <summary>VP for enemy units it destroyed (Damage Phase, Overwatch, strikes).</summary>
    public int VictoryFromKills { get; internal set; }

    /// <summary>The bonus for holding the most Victory flags when the game ended.</summary>
    public int VictoryBonus { get; internal set; }

    /// <summary>VP from anything else (a commander ability, say).</summary>
    public int VictoryOther { get; internal set; }
}

/// <summary>The statistics of a whole match, both teams, from its log (see <see cref="Of"/>).</summary>
public sealed class MatchStatistics
{
    private MatchStatistics(IReadOnlyList<TeamStatistics> teams, int rounds, TeamId? winner)
    {
        Teams = teams;
        Rounds = rounds;
        Winner = winner;
    }

    public IReadOnlyList<TeamStatistics> Teams { get; }

    public TeamStatistics this[TeamId team] => Teams.First(t => t.Team == team);

    /// <summary>Rounds played (the round the log ends in counts).</summary>
    public int Rounds { get; }

    public TeamId? Winner { get; }

    /// <summary>
    /// Works the statistics out action by action: what changed between the game before and after each logged action.
    /// Sandbox adjustments (stockpiles, health, units placed or removed by hand) are left out, so the numbers are the
    /// match as played.
    /// </summary>
    public static MatchStatistics Of(GameHistory history)
    {
        var teams = history.Setup.Teams.Select(t => new TeamStatistics(t.Team)).ToList();
        TeamStatistics Of(TeamId team) => teams.First(t => t.Team == team);
        TeamStatistics Enemy(TeamId team) => teams.First(t => t.Team != team);
        var log = history.Log;
        for (var i = 0; i < log.Count; i++)
        {
            var action = log[i].Action;
            if (IsSandbox(action))
                continue;
            var before = history.GameAt(i);
            var after = history.GameAt(i + 1);

            foreach (var stats in teams)
            {
                var (was, now) = (before.EconomyOf(stats.Team), after.EconomyOf(stats.Team));
                var gained = new ResourceAmounts(
                    Math.Max(0, now.Stockpile.Manpower - was.Stockpile.Manpower),
                    Math.Max(0, now.Stockpile.Fuel - was.Stockpile.Fuel),
                    Math.Max(0, now.Stockpile.Munitions - was.Stockpile.Munitions));
                var paid = new ResourceAmounts(
                    Math.Max(0, was.Stockpile.Manpower - now.Stockpile.Manpower),
                    Math.Max(0, was.Stockpile.Fuel - now.Stockpile.Fuel),
                    Math.Max(0, was.Stockpile.Munitions - now.Stockpile.Munitions));
                stats.Earned += gained;
                stats.Spent += paid;
                stats.ExperienceEarned += Math.Max(0, now.Experience - was.Experience);
                stats.ExperienceSpent += Math.Max(0, was.Experience - now.Experience);
            }

            // Where VP came from: flags (Supply), the end-of-game bonus, or destroyed enemy units.
            foreach (var stats in teams)
            {
                var vp = after.VictoryPoints(stats.Team) - before.VictoryPoints(stats.Team);
                if (vp == 0)
                    continue;
                if (action is CollectIncome)
                    stats.VictoryFromFlags += vp;
                else if (action is CheckVictory)
                    stats.VictoryBonus += vp;
                else if (before.State.Units.Any(u => u.Team != stats.Team && !after.State.TryGetUnit(u.Id, out _)))
                    stats.VictoryFromKills += vp;
                else
                    stats.VictoryOther += vp;
            }

            // Health lost, and units destroyed, by any action of the match: the Damage Phase, Overwatch, strikes.
            var removes = action is BuildTier; // an OKW truck becoming a building is not a loss
            foreach (var unit in before.State.Units)
            {
                if (after.State.TryGetUnit(unit.Id, out var still))
                {
                    var lost = unit.Health - still.Health;
                    if (lost > 0)
                    {
                        Of(unit.Team).DamageTaken += lost;
                        Enemy(unit.Team).DamageDealt += lost;
                    }
                }
                else if (!removes)
                {
                    Of(unit.Team).DamageTaken += unit.Health;
                    Of(unit.Team).UnitsLost++;
                    Enemy(unit.Team).DamageDealt += unit.Health;
                    Enemy(unit.Team).UnitsDestroyed++;
                }
            }
            foreach (var unit in after.State.Units.Where(u => !before.State.TryGetUnit(u.Id, out _)))
            {
                Of(unit.Team).UnitsFielded++;
                Of(unit.Team)._fielded[unit.Type]++;
            }

            switch (action)
            {
                case ResolveDamage resolve:
                    CountDice(before, resolve, Of, Enemy);
                    break;
                case CaptureFlag capture when after.State.FlagAt(capture.Hex) is { } taker && before.State.FlagAt(capture.Hex) != taker:
                    Of(taker).FlagsCaptured++;
                    break;
                case MoveUnit move when after.State.TryGetUnit(move.Unit, out var mover) && mover.Has(UnitStatus.Assaulting)
                                        && before.State.TryGetUnit(move.Unit, out var was) && !was.Has(UnitStatus.Assaulting):
                    Of(mover.Team).Assaults++;
                    break;
                case UseCommanderAbility use:
                    Of(use.Team).AbilitiesUsed++;
                    break;
            }

            var roundEnds = i + 1 == log.Count || log[i + 1].Round != log[i].Round;
            if (roundEnds)
            {
                foreach (var stats in teams)
                    stats.VictoryByRound.Add(after.VictoryPoints(stats.Team));
            }
        }
        var end = history.GameAt(log.Count);
        foreach (var stats in teams)
            stats.VictoryPoints = end.VictoryPoints(stats.Team);
        return new MatchStatistics(teams, log.Count == 0 ? 0 : log[^1].Round, end.Winner);
    }

    /// <summary>The Damage Phase replayed from its logged dice: the attack dice placed on each unit and what its defense blocked.</summary>
    private static void CountDice(Game before, ResolveDamage resolve, Func<TeamId, TeamStatistics> of, Func<TeamId, TeamStatistics> enemy)
    {
        DamageReport report;
        try
        {
            report = DamagePhase.Resolve(before.Clone(), resolve.Attacks, new RecordedDice(resolve.Dice));
        }
        catch (InvalidOperationException)
        {
            return;
        }
        foreach (var target in report.Targets)
        {
            var pool = target.Pool;
            enemy(target.Target.Team).DicePlaced += pool.Flame + pool.Direct + pool.HeDice;
            of(target.Target.Team).DamageBlocked += target.Roll.Blocked;
        }
    }

    /// <summary>Changes made by hand (the sandbox tools), which the statistics leave out.</summary>
    private static bool IsSandbox(GameAction action) => action is AdjustStockpile or AdjustExperience or AdjustHealth or SetTier
        or PlaceUnit or RemoveUnit or RepositionUnit or SetFlag or RestartGame or DestroyBuilding;
}
