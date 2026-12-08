using System.Collections.Concurrent;
using CohBoardGame.Model.Content;

namespace CohBoardGame.Ai;

/// <summary>
/// How near the end the game is, as the AI estimates it: how many Supply Phases until a team reaches the VP target,
/// from its VP, its Victory flag income and the VP kills bring (<see cref="AiWeights.KillsPerRound"/>). This round's
/// Supply Phase counts while it is still to come.
/// </summary>
/// <param name="RoundsLeft">Supply Phases until the game probably ends, at least 1 (fractional: 1.5 means it may end in
/// the next one, but more likely in the one after).</param>
/// <param name="Endgame">0..1: how much the coming Supply Phase is the last (1: VP are all that is left to play for).</param>
/// <param name="ResourceShare">0..1: what resources are still worth (0: the game ends before they can be used).</param>
public readonly record struct GamePhase(double RoundsLeft, double Endgame, double ResourceShare)
{
    /// <summary>Far from the end: nothing adjusted.</summary>
    public static GamePhase Early { get; } = new(double.PositiveInfinity, 0, 1);

    public static GamePhase Of(Game game, AiWeights w)
    {
        if (game.VictoryTarget <= 0 || game.IsOver)
            return Early;
        var left = double.PositiveInfinity;
        foreach (var team in game.Setup.Teams)
        {
            var need = Math.Max(0, game.VictoryTarget - game.VictoryPoints(team.Team));
            var rate = Math.Max(0.25, game.Income(team.Team).Victory + Math.Max(0, w.KillsPerRound));
            left = Math.Min(left, need / rate);
        }
        var rounds = Math.Max(1, left);
        var endgame = w.EndgameRamp <= 0 ? (rounds <= 1 ? 1 : 0) : Math.Clamp(1 - (rounds - 1) / w.EndgameRamp, 0, 1);
        var share = w.ResourceHorizon <= 0 ? 1 : Math.Clamp((rounds - 1) / w.ResourceHorizon, 0, 1);
        return new GamePhase(rounds, endgame, share);
    }
}

/// <summary>
/// How much a team needs each resource, as multipliers on what its income is worth: a resource its faction spends much
/// of (by the prices of what it can buy) but that it collects little of is worth more to it, and taking that flag from
/// it hurts it more; one it has plenty of is worth less. All 1 when <see cref="AiWeights.ResourceNeed"/> is 0.
/// </summary>
public readonly record struct ResourceNeeds(double Manpower, double Fuel, double Munitions)
{
    public static ResourceNeeds None { get; } = new(1, 1, 1);

    private static readonly ConcurrentDictionary<Faction, (double Manpower, double Fuel, double Munitions)> Demand = new();

    public static ResourceNeeds Of(Game game, TeamId team, AiWeights w)
    {
        if (w.ResourceNeed <= 0)
            return None;
        var demand = Demand.GetOrAdd(game.Setup[team].Faction, DemandOf);
        var economy = game.EconomyOf(team);
        var income = game.Income(team);

        // What the team will have to spend over the next rounds: its income and half its stockpile, in resource points.
        double Supply(int perRound, int stock, double worth) => worth * (Math.Max(0, perRound) + 0.5 * Math.Max(0, stock));
        var m = Supply(income.Manpower, economy.Stockpile.Manpower, 1);
        var f = Supply(income.Fuel, economy.Stockpile.Fuel, UnitValues.FuelWorth);
        var u = Supply(income.Munitions, economy.Stockpile.Munitions, UnitValues.MunitionsWorth);
        var total = m + f + u;
        if (total <= 0)
            return None;
        double Need(double wanted, double had) =>
            1 + w.ResourceNeed * (Math.Clamp(wanted / Math.Max(0.02, had / total), 0.5, 2) - 1);
        return new ResourceNeeds(Need(demand.Manpower, m), Need(demand.Fuel, f), Need(demand.Munitions, u));
    }

    /// <summary>The value of a flag's income to a team with these needs.</summary>
    public double ValueOf(ResourceAmounts income, AiWeights w) =>
        w.VictoryIncome * income.Victory + w.ManpowerIncome * income.Manpower * Manpower
        + w.FuelIncome * income.Fuel * Fuel + w.MunitionsIncome * income.Munitions * Munitions;

    /// <summary>
    /// The share of each resource in what the faction buys (units, Tier Buildings, upgrades), in resource points.
    /// </summary>
    private static (double Manpower, double Fuel, double Munitions) DemandOf(Faction faction)
    {
        double m = 0, f = 0, u = 0;
        void Add(ResourceAmounts cost)
        {
            m += cost.Manpower;
            f += UnitValues.FuelWorth * cost.Fuel;
            u += UnitValues.MunitionsWorth * cost.Munitions;
        }
        foreach (var profile in faction.Units)
        {
            Add(profile.Cost);
            foreach (var upgrade in profile.Upgrades)
            {
                if (upgrade.Kind != UpgradeKind.Experience)
                    u += UnitValues.MunitionsWorth * upgrade.Cost;
            }
        }
        foreach (var building in faction.Buildings)
            Add(building.Cost);
        var total = m + f + u;
        return total <= 0 ? (1 / 3.0, 1 / 3.0, 1 / 3.0) : (m / total, f / total, u / total);
    }
}
