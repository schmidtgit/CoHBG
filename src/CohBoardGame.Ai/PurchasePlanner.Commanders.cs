using CohBoardGame.Model.Content;

namespace CohBoardGame.Ai;

/// <summary>
/// The universal commanders at the purchase step (docs/RULES.md CMD-5 to CMD-13):
/// <list type="bullet">
/// <item>Picking one, once the team has the XP for a first tier: the commander whose tiers are worth more to the army on
/// the board (and, by <see cref="AiWeights.CommanderRoster"/>, the vehicles the faction can still buy), per XP.</item>
/// <item>Unlocking the next tier: what it does for the units on the board over the next rounds
/// (<see cref="AiWeights.CommanderHorizon"/>), and its free unit, per XP, against XP upgrades (an XP upgrade worth less
/// per XP waits while the team saves for the tier).</item>
/// <item>Placing a tier's free unit right away (it costs nothing, and the rest of the purchases see it).</item>
/// <item>Elite Vehicles: a vehicle swaps its Speed Dice for a Defense die once it is in position (its speed no longer
/// gets it anywhere that matters) and in danger; one without Speed Dice always does.</item>
/// <item>Paid healing and repair: a damaged unit that will not heal for free at the end of the round, by what the Health
/// is worth and the danger it is in, against 2 Munitions.</item>
/// <item>With every tier unlocked, 2 XP for the resource the team needs most.</item>
/// </list>
/// </summary>
public sealed partial class PurchasePlanner
{
    private static readonly UpgradeEffect DefenseDie = new() { Name = "commander defense die", AddDefenseDice = 1 };

    /// <summary>Picking a commander or placing a free unit, before any purchase (neither is a purchase turn).</summary>
    private GameAction? CommanderFirst(BoardRead board)
    {
        var game = board.Game;
        var team = board.Team;
        if (game.State.CommanderOf(team) is not { } commander)
        {
            var cheapest = Commanders.Universal.Min(c => c.Tier(1).Cost);
            return game.EconomyOf(team).Experience >= cheapest ? new ChooseCommander(team, PickCommander(board).Name) : null;
        }
        foreach (var tier in commander.FreeUnits.Order())
        {
            if (FreeUnit(board, tier) is { } spawn)
                return spawn;
        }
        return null;
    }

    /// <summary>The commander whose tiers are worth more to this army, per XP (later tiers count less: they come later).</summary>
    public Commander PickCommander(Game game, TeamId team)
    {
        w = _weights.ForGame(game);
        return PickCommander(new BoardRead(game, team, w));
    }

    private Commander PickCommander(BoardRead board) =>
        CommanderWorth(board, Commanders.InfantryDoctrine) * w.InfantryDoctrine >= CommanderWorth(board, Commanders.EliteVehicleDoctrine) * w.EliteDoctrine
            ? Commanders.InfantryDoctrine
            : Commanders.EliteVehicleDoctrine;

    private double CommanderWorth(BoardRead board, Commander commander) =>
        commander.Tiers.Sum(t => TierValue(board, commander, t.Number, picking: true) / Math.Max(1, t.Cost) * Math.Pow(w.CommanderTierDecay, t.Number - 1));

    /// <summary>Unlocking, Elite Vehicles, paid healing and trading XP, each with its score (when the team can pay).</summary>
    private IEnumerable<(double Score, GameAction? Action)> CommanderOptions(BoardRead board)
    {
        var game = board.Game;
        var team = board.Team;
        if (game.State.CommanderOf(team) is not { } commander)
            yield break;
        var economy = game.EconomyOf(team);

        if (commander.Next is { } next && CommanderRules.WhyCannotUnlock(game, team) is null && economy.Experience >= next.Cost)
            yield return (UnlockScore(board, commander.Commander, next), new UnlockCommanderTier(team, next.Number));

        foreach (var unit in board.Own)
        {
            if (CommanderRules.WhyCannotMakeElite(game.State, unit) is null)
                yield return (w.UpgradePerCost * w.EliteSwap * SwapGain(board, unit), new MakeEliteVehicle(unit.Id));
            if (economy.Stockpile.Munitions >= CommanderRules.HealCost && CommanderRules.WhyCannotHeal(game.State, unit) is null
                && !HealsAnyway(game.State, unit))
            {
                yield return (w.UpgradePerCost * w.HealValue * HealGain(board, unit) / (CommanderRules.HealCost * UnitValues.MunitionsWorth * board.Prices.Munitions),
                    new CommanderHeal(unit.Id));
            }
        }

        if (commander.IsComplete && economy.Experience >= CommanderRules.TradeCost)
        {
            var needs = board.Needs;
            var (resource, worth) = new[]
            {
                (ResourceType.Manpower, needs.Manpower), (ResourceType.Fuel, UnitValues.FuelWorth * needs.Fuel),
                (ResourceType.Munitions, UnitValues.MunitionsWorth * needs.Munitions),
            }.MaxBy(r => r.Item2);
            yield return (w.UpgradePerCost * w.ExperienceTrade * worth / (CommanderRules.TradeCost * UnitValues.ExperienceWorth),
                new TradeExperience(team, resource));
        }
    }

    /// <summary>A tier's value per XP, scaled like an upgrade's per resource spent.</summary>
    private double UnlockScore(BoardRead board, Commander commander, CommanderTier tier) =>
        w.UpgradePerCost * w.CommanderTier * TierValue(board, commander, tier.Number, picking: false)
        / Math.Max(0.5, tier.Cost * UnitValues.ExperienceWorth);

    /// <summary>
    /// The score of the next tier while the team is still short of its XP (and has its building), or 0: XP upgrades
    /// worth less per XP wait for it (<see cref="AiWeights.CommanderSaving"/>).
    /// </summary>
    private double SavingFor(BoardRead board)
    {
        var game = board.Game;
        if (game.State.CommanderOf(board.Team) is not { Next: { } next } commander || CommanderRules.WhyCannotUnlock(game, board.Team) is not null
            || game.EconomyOf(board.Team).Experience >= next.Cost)
        {
            return 0;
        }
        var score = UnlockScore(board, commander.Commander, next);
        return score >= w.PurchaseThreshold ? w.CommanderSaving * score : 0;
    }

    /// <summary>Rounds a tier's lasting effect counts for: <see cref="AiWeights.CommanderHorizon"/>, at most the rounds left.</summary>
    private double Horizon => Math.Max(1, Math.Min(w.CommanderHorizon, w.Phase?.RoundsLeft ?? double.PositiveInfinity));

    /// <summary>
    /// What a tier is worth to the team now, in resource points: its lasting effect on the units on the board over the
    /// <see cref="Horizon"/>, plus its free unit. <paramref name="picking"/>: judged before the commander is picked, so
    /// tiers whose building is not up yet count partly, and so do vehicles the faction can still buy.
    /// </summary>
    private double TierValue(BoardRead board, Commander commander, int tier, bool picking)
    {
        var game = board.Game;
        var state = game.State;
        var h = Horizon;
        var infantry = board.Own.Where(u => u.Type == UnitType.Infantry && !u.Has(UnitStatus.Retreating)).ToList();
        var vehicles = board.Own.Where(u => u.Type.IsVehicle() && !u.Has(UnitStatus.Retreating)).ToList();
        var built = game.EconomyOf(board.Team).Tier;
        var waiting = picking && commander.Tier(tier).RequiresBuilding > built ? w.CommanderWaiting : 1;

        if (commander == Commanders.InfantryDoctrine)
        {
            return tier switch
            {
                // One more move a round for each Infantry unit, worth part of a Speed Die (no CP for the team).
                1 => h * w.FourCpValue * infantry.Sum(u => UpgradeGain(board, u, new UpgradeEffect { Name = "4 CP", AddSpeedDice = 1 })),
                // Producing on the flags we hold where our Infantry stands (or can step onto), half the time.
                2 => h * w.ProductionValue * w.ProductionShare * ProductionSites(board),
                // A Defense die for Infantry in cover where the enemy can reach it; a free Infantry unit.
                3 => h * infantry.Where(u => InCover(state, u)).Sum(u => UpgradeGain(board, u, DefenseDie))
                    + w.FreeUnitValue * FreeUnitWorth(board, FreeUnitKind.Infantry, picking),
                // Healing hurt Infantry for Munitions; a free Infantry unit with all its upgrades.
                _ => h * w.HealValue * w.PaidHealShare * infantry.Where(u => u.Health < u.Stats.MaxHealth && !HealsAnyway(state, u)).Sum(u => HealGain(board, u))
                    + w.FreeUnitValue * FreeUnitWorth(board, FreeUnitKind.UpgradedInfantry, picking),
            } * waiting;
        }

        return tier switch
        {
            // A Defense die for each vehicle once it is in position (and for those the faction can still field).
            1 => h * w.EliteSwap * (vehicles.Sum(v => Math.Max(0, SwapGain(board, v))) + (picking ? RosterVehicles(board) : 0)),
            // Repairs for Munitions; a free vehicle from the Tier 1 or 2 building.
            2 => h * w.HealValue * w.PaidHealShare * vehicles.Where(v => v.Health < v.Stats.MaxHealth && !HealsAnyway(state, v)).Sum(v => HealGain(board, v))
                + w.FreeUnitValue * FreeUnitWorth(board, FreeUnitKind.Vehicle, picking),
            // The Command Panther: worth having when it can be paid for soon.
            3 => w.CommandPantherAccess * UnitValues.Of(Commanders.CommandPanther) * (AffordableSoon(board, Commanders.CommandPanther.Cost) ? 1 : w.CommanderLater),
            // Panther Advance: only with the Command Panther in play.
            _ => h * w.AdvanceValue * (board.Own.Any(u => u.Profile == Commanders.CommandPanther) ? 1 : w.CommanderLater),
        } * waiting;
    }

    /// <summary>
    /// Before the pick: what the Elite Vehicle swap would be worth to the vehicles the faction can field soon (unlocked
    /// or one tier away), each <see cref="AiWeights.CommanderRoster"/> of a vehicle on the board with a tenth of its
    /// value protected.
    /// </summary>
    private double RosterVehicles(BoardRead board)
    {
        var game = board.Game;
        var tier = game.EconomyOf(board.Team).Tier;
        return w.CommanderRoster * game.Setup[board.Team].Faction.Units
            .Where(p => p.Type.IsVehicle() && p.Tier <= tier + 1)
            .Sum(p => 0.1 * UnitValues.Of(p));
    }

    /// <summary>The value of the resource a unit could produce, summed over the flags we hold with our Infantry on or next to them.</summary>
    private static double ProductionSites(BoardRead board)
    {
        var state = board.Game.State;
        var w = board.Weights;
        var total = 0.0;
        foreach (var flag in MapKnowledge.For(state.Map).Flags)
        {
            var resources = CommanderRules.ProducibleAt(state, board.Team, flag);
            if (resources.Count == 0 || !board.Own.Any(u => u.Type == UnitType.Infantry && state.LocationOf(u).DistanceTo(flag) <= 1))
                continue;
            total += resources.Max(r => board.Needs.ValueOf(ResourceAmounts.Of(r), w));
        }
        return total;
    }

    /// <summary>Standing where cover gives it dice against the nearest enemy (within 6 hexes).</summary>
    private static bool InCover(GameState state, Unit unit)
    {
        if (unit.Hex is not { } hex)
            return false;
        var enemy = state.Units.Where(e => e.Team != unit.Team && e.Hex is not null).MinBy(e => e.Hex!.Value.DistanceTo(hex));
        return enemy is not null && enemy.Hex!.Value.DistanceTo(hex) <= 6 && Combat.CoverDice(state, hex, enemy.Hex.Value) > 0;
    }

    /// <summary>
    /// The price of the best free unit of this kind the team could place (its upgrades too for the fully upgraded one).
    /// <paramref name="picking"/>: also units one tier up, at <see cref="AiWeights.CommanderWaiting"/>.
    /// </summary>
    private static double FreeUnitWorth(BoardRead board, FreeUnitKind kind, bool picking)
    {
        var game = board.Game;
        var faction = game.Setup[board.Team].Faction;
        var tier = game.EconomyOf(board.Team).Tier;
        var best = 0.0;
        foreach (var profile in faction.Units)
        {
            var fits = kind == FreeUnitKind.Vehicle ? profile.Type.IsVehicle() && profile.Tier <= 2 : profile.Type == UnitType.Infantry;
            if (!fits || !Purchasing.WithinLimits(game, board.Team, profile) || profile.Tier > tier + (picking ? 1 : 0))
                continue;
            var value = UnitValues.Of(profile);
            if (kind == FreeUnitKind.UpgradedInfantry)
            {
                value += profile.Upgrades.Sum(u => u.Cost * (u.Kind == UpgradeKind.Experience ? UnitValues.ExperienceWorth : UnitValues.MunitionsWorth));
            }
            best = Math.Max(best, profile.Tier > tier ? board.Weights.CommanderWaiting * value : value);
        }
        return best;
    }

    /// <summary>Whether the stockpile plus two rounds of income pays for it.</summary>
    private static bool AffordableSoon(BoardRead board, ResourceAmounts cost)
    {
        var game = board.Game;
        var soon = game.EconomyOf(board.Team).Stockpile + game.Income(board.Team) + game.Income(board.Team);
        return soon.Manpower >= cost.Manpower && soon.Fuel >= cost.Fuel && soon.Munitions >= cost.Munitions;
    }

    /// <summary>
    /// What the Elite Vehicle swap is worth to a vehicle now: the Defense die where the enemy can hit it, less the
    /// mobility its Speed Dice still give (none once it is in position). One without Speed Dice loses nothing and gains
    /// a little for good.
    /// </summary>
    private double SwapGain(BoardRead board, Unit vehicle)
    {
        var lost = vehicle.Stats.SpeedDice;
        var gain = UpgradeGain(board, vehicle, DefenseDie);
        if (lost == 0)
            return gain + w.EliteNoSpeedGain * UnitValues.Of(vehicle);
        return gain - w.EliteMobilityLoss * UpgradeGain(board, vehicle, new UpgradeEffect { Name = "speed", AddSpeedDice = lost });
    }

    /// <summary>What 1 Health is worth to a hurt unit: its share of the unit's value, and the danger it takes it out of.</summary>
    private double HealGain(BoardRead board, Unit unit)
    {
        var value = UnitValues.Of(unit);
        var danger = board.DangerAt(board.Game.State.LocationOf(unit), unit.Type);
        var risk = Math.Min(1, danger / Math.Max(1, unit.Health));
        var safer = Math.Min(1, danger / (unit.Health + 1));
        return value * w.HealthShare / Math.Max(1, unit.Stats.MaxHealth) + value * (risk - safer);
    }

    /// <summary>
    /// The unit heals for free at the end of the round (Supply step 5): Infantry in the Spawn Area or next to a Reinforce
    /// unit (or riding one), vehicles next to a Wrench.
    /// </summary>
    private static bool HealsAnyway(GameState state, Unit unit)
    {
        var at = state.LocationOf(unit);
        bool Near(Func<Unit, bool> helper) => state.Units.Any(o => o.Id != unit.Id && o.Team == unit.Team && !o.Has(UnitStatus.Retreating)
            && helper(o) && state.LocationOf(o).DistanceTo(at) == 1);
        if (unit.Type == UnitType.Infantry)
        {
            return state.Map[at].SpawnArea == unit.Team || Near(o => o.Stats.Has(UnitTraits.Reinforce))
                || (unit.CarriedBy is { } carrier && state[carrier].Stats.Has(UnitTraits.Reinforce));
        }
        return Near(o => o.Stats.Wrenches > 0 && o.Id != unit.CarriedBy);
    }

    /// <summary>
    /// The free unit of an unlocked tier: the best choice by <see cref="UnitScore"/> (as a free unit), on the spawn hex a
    /// purchase of it would take; the fully upgraded Infantry picks each "or" upgrade by what it does there.
    /// </summary>
    private GameAction? FreeUnit(BoardRead board, int tier)
    {
        var game = board.Game;
        var team = board.Team;
        var best = CommanderRules.FreeUnitChoices(game, team, tier)
            .Select(p => (Profile: p, Hexes: Purchasing.SpawnHexes(game, team, p)))
            .Where(c => c.Hexes.Count > 0)
            .Select(c => (c.Profile, c.Hexes, Score: UnitScore(board, c.Profile, free: true)))
            .OrderByDescending(c => c.Score)
            .FirstOrDefault();
        if (best.Profile is not { } profile)
            return null;
        var hex = SpawnHex(board, profile, best.Hexes);
        var facing = Sandbox.StartFacing(game.State.Map, team, profile);
        var kind = game.State.CommanderOf(team)!.Commander.Tier(tier).FreeUnit;
        var options = kind == FreeUnitKind.UpgradedInfantry && profile.Upgrades.Any(u => u.Options.Length > 1)
            ? UpgradeOptions(board, profile, hex, facing)
            : null;
        return new SpawnCommanderUnit(team, tier, profile.Name, hex, facing, options);
    }

    /// <summary>For each upgrade slot, the option that does most for the unit on that hex (tried on a copy of the game).</summary>
    private int[] UpgradeOptions(BoardRead board, UnitProfile profile, HexCoord hex, HexDirection? facing)
    {
        var picks = new int[profile.Upgrades.Length];
        try
        {
            var trial = board.Game.Clone();
            var probe = Purchasing.Spawn(trial, board.Team, profile, hex, facing);
            var there = new BoardRead(trial, board.Team, w);
            for (var slot = 0; slot < picks.Length; slot++)
            {
                var options = profile.Upgrades[slot].Options;
                picks[slot] = Enumerable.Range(0, options.Length).MaxBy(o => UpgradeGain(there, probe, options[o]));
            }
        }
        catch (InvalidOperationException)
        {
            // The first options, as the rules default to.
        }
        return picks;
    }
}
