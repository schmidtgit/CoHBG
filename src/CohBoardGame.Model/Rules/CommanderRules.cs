using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Universal commanders (docs/RULES.md CMD-5 to CMD-13): picking one, unlocking its tiers with XP, the free units, and
/// each ability. Prices are paid even into negative stockpiles (P-1); what the rules forbid throws
/// <see cref="InvalidOperationException"/>.
/// </summary>
public static class CommanderRules
{
    /// <summary>Bonuses a team's commander gives all its units of a type (as opposed to per-unit ones).</summary>
    public const CommanderBonus TeamWide = CommanderBonus.FourCp | CommanderBonus.CoverDefense;

    /// <summary>Munitions per Health healed (Infantry Doctrine tier 4) or repaired (Elite Vehicle Doctrine tier 2).</summary>
    public const int HealCost = 2;

    /// <summary>Munitions for the Command Panther's advance (Elite Vehicle Doctrine tier 4).</summary>
    public const int AdvanceCost = 2;

    /// <summary>XP per resource once every tier is unlocked (CMD-2).</summary>
    public const int TradeCost = 2;

    /// <summary>The team-wide bonuses the commander gives a unit of this type (Infantry Doctrine tiers 1 and 3).</summary>
    public static CommanderBonus TeamBonuses(CommanderState? commander, UnitType type)
    {
        if (commander is null || type != UnitType.Infantry || !commander.Is(Commanders.InfantryDoctrine))
            return CommanderBonus.None;
        var bonuses = CommanderBonus.None;
        if (commander.Has(1))
            bonuses |= CommanderBonus.FourCp;
        if (commander.Has(3))
            bonuses |= CommanderBonus.CoverDefense;
        return bonuses;
    }

    /// <summary>Whether the team has unlocked this tier of this commander.</summary>
    public static bool Has(GameState state, TeamId team, Commander commander, int tier) =>
        state.CommanderOf(team) is { } c && c.Is(commander) && c.Has(tier);

    // ------------------------------------------------------------------ picking and unlocking

    /// <summary>The commanders the team may pick in this game (CMD-1): the universal ones, and its core ones if they are dealt.</summary>
    public static IEnumerable<Commander> Available(Game game, TeamId team) =>
        Commanders.For(game.Setup[team].Faction, game.CoreCommanders);

    /// <summary>The team picks its commander. Once picked it cannot switch (CMD-1).</summary>
    public static CommanderState Choose(Game game, TeamId team, Commander commander)
    {
        _ = game.Setup[team];
        if (!Commanders.Universal.Contains(commander) && !Commanders.Core(game.Setup[team].Faction).Contains(commander))
            throw new InvalidOperationException($"{commander.Name} is not a commander this tool knows.");
        if (!Available(game, team).Contains(commander))
            throw new InvalidOperationException($"{commander.Name} is a core commander, and this game deals only the universal commanders.");
        if (game.State.CommanderOf(team) is { } current)
        {
            throw new InvalidOperationException(current.Is(commander)
                ? $"{game.Setup[team].Faction.Name} already commands with {commander.Name}."
                : $"{game.Setup[team].Faction.Name} picked {current.Commander.Name} and cannot switch.");
        }
        var state = new CommanderState(commander);
        game.State.SetCommander(team, state);
        return state;
    }

    /// <summary>Why the team cannot unlock its next tier now (a commander, an unlocked tier left, its Tier Building), or null.</summary>
    public static string? WhyCannotUnlock(Game game, TeamId team)
    {
        if (game.State.CommanderOf(team) is not { } commander)
            return "Choose a commander first.";
        if (commander.Next is not { } next)
            return $"Every tier of {commander.Commander.Name} is unlocked.";
        if (game.EconomyOf(team).Tier < next.RequiresBuilding)
            return $"Tier {next.Number} needs the {game.Setup[team].Faction.Building(next.RequiresBuilding).Name} (Tier {next.RequiresBuilding}).";
        return null;
    }

    /// <summary>
    /// Unlocks the commander's next tier (left to right) for its XP. A tier with a free unit leaves it to be placed with
    /// <see cref="SpawnFreeUnit"/>.
    /// </summary>
    public static CommanderTier Unlock(Game game, TeamId team, int tier)
    {
        if (WhyCannotUnlock(game, team) is { } why)
            throw new InvalidOperationException(why);
        var commander = game.State.CommanderOf(team)!;
        var next = commander.Next!;
        if (tier != next.Number)
            throw new InvalidOperationException($"Unlock tier {next.Number} first: tiers are unlocked left to right.");
        game.State.SetCommander(team, commander with
        {
            Unlocked = tier,
            FreeUnits = next.FreeUnit is null ? commander.FreeUnits : commander.FreeUnits.Add(tier),
        });
        game.UpdateEconomy(team, e => e with { Experience = e.Experience - next.Cost });
        return next;
    }

    // ------------------------------------------------------------------ free units

    /// <summary>
    /// Whether the unit can be a tier's free unit: from the team's faction and a Tier Building it has built (UNVERIFIED
    /// for Infantry Doctrine), Infantry for the Infantry Doctrine, a Tier 1 or 2 vehicle for the Elite Vehicle Doctrine.
    /// </summary>
    public static bool IsFreeUnitChoice(Game game, TeamId team, FreeUnitKind kind, UnitProfile profile) =>
        game.Setup[team].Faction.Units.Contains(profile) && Purchasing.IsUnlocked(game, team, profile) && kind switch
        {
            FreeUnitKind.Vehicle => profile.Type.IsVehicle() && profile.Tier <= 2,
            _ => profile.Type == UnitType.Infantry,
        };

    /// <summary>The units the team may pick for the free unit of <paramref name="tier"/> now (within the in-play limits).</summary>
    public static IEnumerable<UnitProfile> FreeUnitChoices(Game game, TeamId team, int tier)
    {
        if (game.State.CommanderOf(team) is not { } commander || !commander.FreeUnits.Contains(tier)
            || commander.Commander.Tier(tier).FreeUnit is not { } kind)
        {
            return [];
        }
        return game.Setup[team].Faction.Units.Where(p => IsFreeUnitChoice(game, team, kind, p) && Purchasing.WithinLimits(game, team, p));
    }

    /// <summary>
    /// Places the free unit of an unlocked tier, for free, on a hex where it could be bought (<see cref="Purchasing.SpawnHexes"/>).
    /// The Infantry Doctrine's tier 4 unit comes with all its upgrades: <paramref name="options"/> picks the option of
    /// each "OR" upgrade, by slot (default: the first).
    /// </summary>
    public static Unit SpawnFreeUnit(Game game, TeamId team, int tier, UnitProfile profile, HexCoord hex,
        HexDirection? facing = null, IReadOnlyList<int>? options = null)
    {
        if (game.State.CommanderOf(team) is not { } commander || !commander.FreeUnits.Contains(tier))
            throw new InvalidOperationException($"There is no free unit of a tier {tier} to place.");
        var kind = commander.Commander.Tier(tier).FreeUnit!.Value;
        if (!IsFreeUnitChoice(game, team, kind, profile))
        {
            throw new InvalidOperationException(kind == FreeUnitKind.Vehicle
                ? $"The free unit must be a vehicle from your Tier 1 or Tier 2 building, not the {profile.Name}."
                : $"The free unit must be infantry from a Tier Building you have built, not the {profile.Name}.");
        }
        var upgrades = kind == FreeUnitKind.UpgradedInfantry ? profile.Upgrades.Length : 0;
        for (var slot = 0; slot < upgrades; slot++)
        {
            var option = options is not null && slot < options.Count ? options[slot] : 0;
            if (option < 0 || option >= profile.Upgrades[slot].Options.Length)
                throw new InvalidOperationException($"The {profile.Name}'s upgrade {slot + 1} has no option {option + 1}.");
        }

        // Spawned like a purchase (faction, built tier, limits, spawn hexes), then the price is given back: it is free.
        var economy = game.EconomyOf(team);
        var unit = Purchasing.Spawn(game, team, profile, hex, facing ?? Sandbox.StartFacing(game.State.Map, team, profile));
        game.SetEconomy(team, economy);
        for (var slot = 0; slot < upgrades; slot++)
            unit = unit.Purchase(slot, options is not null && slot < options.Count ? options[slot] : 0);
        game.State.Put(unit);
        game.State.SetCommander(team, commander with { FreeUnits = commander.FreeUnits.Remove(tier) });
        return game.State[unit.Id];
    }

    // ------------------------------------------------------------------ commander units

    /// <summary>Units the team may buy through its commander: the Command Panther from Elite Vehicle Doctrine tier 3.</summary>
    public static IEnumerable<UnitProfile> UnitsFor(GameState state, TeamId team) =>
        state.CommanderOf(team) is { } commander && commander.Has(commander.Commander.UnitsTier) ? commander.Commander.Units : [];

    // ------------------------------------------------------------------ Infantry Doctrine tier 2: No Fire production

    /// <summary>Why the unit cannot take or drop its No Fire production die now, or null.</summary>
    public static string? WhyCannotToggleProduction(GameState state, Unit unit)
    {
        if (!Has(state, unit.Team, Commanders.InfantryDoctrine, 2))
            return $"No Fire production needs tier 2 of {Commanders.InfantryDoctrine.Name}.";
        if (unit.Type != UnitType.Infantry)
            return "Only infantry can take a No Fire die for production.";
        if (unit.Hex is null)
            return "Get out of the transport first.";
        if (unit.Has(UnitStatus.Retreating) || unit.Has(UnitStatus.Assaulting))
            return $"The {unit.Profile.Name} cannot do that while retreating or assaulting.";
        if (CommandPoints.Available(unit) < 1)
            return $"The {unit.Profile.Name} has no actions left.";
        return null;
    }

    /// <summary>The resources a producing unit on <paramref name="hex"/> could raise: those of a flag the team holds there.</summary>
    public static IReadOnlyList<ResourceType> ProducibleAt(GameState state, TeamId team, HexCoord hex)
    {
        if (!state.Map.TryGetTile(hex, out var tile) || tile.ControlPoint is not { } flag || state.FlagAt(hex) != team)
            return [];
        return [.. new[] { ResourceType.Manpower, ResourceType.Fuel, ResourceType.Munitions }.Where(r => flag.Income[r] > 0)];
    }

    /// <summary>
    /// The unit takes a No Fire die to raise production by one (it cannot fire while it has it), or drops it; 1 action
    /// either way (UNVERIFIED). Turning it on, <paramref name="resource"/> defaults to the resource of the flag it stands on.
    /// </summary>
    public static Unit ToggleProduction(GameState state, UnitId id, ResourceType? resource = null)
    {
        var unit = state[id];
        if (WhyCannotToggleProduction(state, unit) is { } why)
            throw new InvalidOperationException(why);
        Unit toggled;
        if (unit.Production is not null)
        {
            toggled = unit with { Production = null };
        }
        else
        {
            var here = ProducibleAt(state, unit.Team, unit.Hex!.Value);
            var choice = resource ?? (here.Count == 1 ? here[0]
                : throw new InvalidOperationException(here.Count == 0
                    ? "Stand on a resource point your team holds (or say which resource to raise)."
                    : "Say which of the point's resources to raise."));
            if (choice == ResourceType.Victory)
                throw new InvalidOperationException("Production raises Manpower, Fuel or Munitions, not Victory Points.");
            toggled = unit with { Production = choice };
        }
        toggled = CommandPoints.Spend(toggled, 1);
        state.Put(toggled);
        return toggled;
    }

    /// <summary>
    /// Extra income from producing units (Supply step 2): +1 of its resource for each one standing, not Retreating, on a
    /// flag its team holds that gives that resource.
    /// </summary>
    public static ResourceAmounts Production(GameState state, TeamId team)
    {
        var total = default(ResourceAmounts);
        foreach (var unit in state.Units)
        {
            if (unit.Team == team && unit.Production is { } resource && unit.Hex is { } hex && !unit.Has(UnitStatus.Retreating)
                && ProducibleAt(state, team, hex).Contains(resource))
            {
                total += ResourceAmounts.Of(resource);
            }
        }
        return total;
    }

    // ------------------------------------------------------------------ Elite Vehicle Doctrine tier 1: Speed for Defense

    /// <summary>Why the vehicle cannot swap its Speed Dice for a Defense die, or null.</summary>
    public static string? WhyCannotMakeElite(GameState state, Unit unit)
    {
        if (!Has(state, unit.Team, Commanders.EliteVehicleDoctrine, 1))
            return $"Needs tier 1 of the {Commanders.EliteVehicleDoctrine.Name}.";
        if (!unit.Type.IsVehicle())
            return "Only vehicles can do that.";
        if (unit.Has(CommanderBonus.EliteArmor))
            return $"The {unit.Profile.Name} has already done it.";
        return null;
    }

    /// <summary>A free purchase: the vehicle loses all Speed Dice for good and gains a Defense die.</summary>
    public static Unit MakeElite(GameState state, UnitId id)
    {
        var unit = state[id];
        if (WhyCannotMakeElite(state, unit) is { } why)
            throw new InvalidOperationException(why);
        var elite = unit with { Bonuses = unit.Bonuses | CommanderBonus.EliteArmor, Stats = UnitUpgrades.Elite(unit.Stats) };
        state.Put(elite);
        return elite;
    }

    // ------------------------------------------------------------------ paid healing (Infantry tier 4) and repair (Elite tier 2)

    /// <summary>Why the unit cannot be healed for Munitions now, or null.</summary>
    public static string? WhyCannotHeal(GameState state, Unit unit)
    {
        if (unit.Type == UnitType.Infantry)
        {
            if (!Has(state, unit.Team, Commanders.InfantryDoctrine, 4))
                return $"Healing infantry needs tier 4 of {Commanders.InfantryDoctrine.Name}.";
        }
        else if (unit.Type.IsVehicle())
        {
            if (!Has(state, unit.Team, Commanders.EliteVehicleDoctrine, 2))
                return $"Repairing vehicles needs tier 2 of the {Commanders.EliteVehicleDoctrine.Name}.";
        }
        else
        {
            return "Only infantry (Infantry Doctrine) and vehicles (Elite Vehicle Doctrine) are healed this way.";
        }
        if (unit.Health >= unit.Stats.MaxHealth)
            return $"The {unit.Profile.Name} is at full health.";
        if (unit.Has(UnitStatus.Retreating))
            return "Retreating units cannot be reinforced.";
        return null;
    }

    /// <summary>Pays <see cref="HealCost"/> Munitions to heal (or repair) 1 Health.</summary>
    public static Unit Heal(Game game, UnitId id)
    {
        var unit = game.State[id];
        if (WhyCannotHeal(game.State, unit) is { } why)
            throw new InvalidOperationException(why);
        var healed = unit with { Health = unit.Health + 1 };
        game.State.Put(healed);
        game.UpdateEconomy(unit.Team, e => e with { Stockpile = e.Stockpile - ResourceAmounts.Of(ResourceType.Munitions, HealCost) });
        return healed;
    }

    // ------------------------------------------------------------------ Elite Vehicle Doctrine tier 4: the Panther's advance

    /// <summary>Why the unit cannot lead an advance now, or null.</summary>
    public static string? WhyCannotAdvance(GameState state, Unit unit)
    {
        if (unit.Profile != Commanders.CommandPanther)
            return "Only the Command Panther leads an advance.";
        if (!Has(state, unit.Team, Commanders.EliteVehicleDoctrine, 4))
            return $"Needs tier 4 of the {Commanders.EliteVehicleDoctrine.Name}.";
        if (unit.Hex is null || unit.Has(UnitStatus.Retreating) || unit.Has(UnitStatus.Assaulting))
            return $"The {unit.Profile.Name} cannot advance now.";
        if (unit.GrantedSpeedDice > 0)
            return $"The {unit.Profile.Name} has already advanced this round.";
        return null;
    }

    /// <summary>The units an advance moves: the Panther and each own Infantry unit on an adjacent hex (not passengers).</summary>
    public static IReadOnlyList<Unit> AdvanceGroup(GameState state, Unit panther)
    {
        var at = state.LocationOf(panther);
        return
        [
            panther,
            .. state.Units.Where(u => u.Team == panther.Team && u.Type == UnitType.Infantry && u.Hex is { } hex && hex.DistanceTo(at) == 1
                && !u.Has(UnitStatus.Retreating) && !u.Has(UnitStatus.Assaulting)).OrderBy(u => u.Id.Value),
        ];
    }

    /// <summary>
    /// Pays <see cref="AdvanceCost"/> Munitions: the Command Panther and every adjacent own Infantry unit get a Speed Die
    /// for this round, to move one hex each (once per round; UNVERIFIED). Returns the units that got one.
    /// </summary>
    public static IReadOnlyList<Unit> Advance(Game game, UnitId id)
    {
        var panther = game.State[id];
        if (WhyCannotAdvance(game.State, panther) is { } why)
            throw new InvalidOperationException(why);
        var group = AdvanceGroup(game.State, panther).Select(u => u with { GrantedSpeedDice = u.GrantedSpeedDice + 1 }).ToList();
        foreach (var unit in group)
            game.State.Put(unit);
        game.UpdateEconomy(panther.Team, e => e with { Stockpile = e.Stockpile - ResourceAmounts.Of(ResourceType.Munitions, AdvanceCost) });
        return group;
    }

    // ------------------------------------------------------------------ a full commander: XP for resources

    /// <summary>With every tier unlocked, 2 XP buy 1 Manpower, Fuel or Munitions, at any time (CMD-2).</summary>
    public static void TradeExperience(Game game, TeamId team, ResourceType resource)
    {
        if (game.State.CommanderOf(team) is not { IsComplete: true })
            throw new InvalidOperationException("Unlock every commander tier first.");
        if (resource == ResourceType.Victory)
            throw new InvalidOperationException("XP buy Manpower, Fuel or Munitions, not Victory Points.");
        if (game.EconomyOf(team).Experience < TradeCost)
            throw new InvalidOperationException($"Trading needs {TradeCost} XP.");
        game.UpdateEconomy(team, e => e with
        {
            Experience = e.Experience - TradeCost,
            Stockpile = e.Stockpile + ResourceAmounts.Of(resource),
        });
    }
}
