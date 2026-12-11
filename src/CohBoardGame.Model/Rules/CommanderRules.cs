using System.Collections.Immutable;
using CohBoardGame.Model.Content;
using CohBoardGame.Model.Hexes;
using CohBoardGame.Model.Map;
using CohBoardGame.Model.State;
using CohBoardGame.Model.Units;

namespace CohBoardGame.Model.Rules;

/// <summary>
/// Commanders (docs/RULES.md CMD-1 to CMD-13 and the per-commander entries): the hand, picking one, unlocking its tiers
/// with XP, and what each kind of <see cref="CommanderEffect"/> does. Nothing here knows a particular commander, except
/// the two named special rules (<see cref="SpecialRule"/>). Prices are paid even into negative stockpiles (P-1); what the
/// rules forbid throws <see cref="InvalidOperationException"/>.
/// </summary>
public static class CommanderRules
{
    /// <summary>Bonuses a team's commander stamps on all its units of a kind (as opposed to per-unit ones).</summary>
    public const CommanderBonus TeamWide = CommanderBonus.FourCp | CommanderBonus.CoverDefense;

    /// <summary>Munitions per Health healed or repaired by the universal commanders (their Heal abilities).</summary>
    public const int HealCost = 2;

    /// <summary>Munitions for the Command Panther's advance (Elite Vehicle Doctrine tier 4).</summary>
    public const int AdvanceCost = 2;

    /// <summary>XP per resource once every tier is unlocked (CMD-2).</summary>
    public const int TradeCost = 2;

    /// <summary>Commander cards a player draws (CMD-1).</summary>
    public const int HandSize = 3;

    /// <summary>Whether the team has unlocked this tier of this commander.</summary>
    public static bool Has(GameState state, TeamId team, Commander commander, int tier) =>
        state.CommanderOf(team) is { } c && c.Is(commander) && c.Has(tier);

    private static bool Has(GameState state, TeamId team, SpecialRule rule) =>
        state.CommanderOf(team) is { } c && c.Active<Special>().Any(s => s.Effect.Rule == rule);

    /// <summary>The commanders the team may be dealt and pick in this game (CMD-1): its deck, or only the universal ones.</summary>
    public static IReadOnlyList<Commander> Available(Game game, TeamId team) =>
        Commanders.For(game.Setup[team].Faction, game.CoreCommanders);

    // ------------------------------------------------------------------ the hand and the pick

    /// <summary>
    /// The team's hand (CMD-1): the cards it drew from its faction's deck (<see cref="Commanders.DeckFor"/>), all
    /// different. Set before the pick: once picked, it cannot switch.
    /// </summary>
    public static CommanderHand SetHand(Game game, TeamId team, IReadOnlyList<Commander> cards, bool drawn)
    {
        var faction = game.Setup[team].Faction;
        if (game.State.CommanderOf(team) is { } picked)
            throw new InvalidOperationException($"{faction.Name} already picked {picked.Commander.Name}.");
        if (game.State.HandOf(team) is not null)
            throw new InvalidOperationException($"{faction.Name} already has its hand (undo to enter another).");
        // A dealt hand may be short when the deck it is dealt from is (a computer player's, of Modelled cards only).
        if (drawn ? cards.Count is < 1 or > HandSize : cards.Count != HandSize)
            throw new InvalidOperationException($"A hand has {HandSize} commander cards, not {cards.Count}.");
        if (cards.Distinct().Count() != cards.Count)
            throw new InvalidOperationException("The deck has each commander once.");
        var deck = Available(game, team);
        if (cards.FirstOrDefault(c => !deck.Contains(c)) is { } stranger)
            throw new InvalidOperationException(NotDealt(game, team, stranger));
        var hand = new CommanderHand([.. cards], drawn);
        game.State.SetHand(team, hand);
        return hand;
    }

    /// <summary>
    /// Deals a hand from the faction's deck (only the universal commanders without <paramref name="core"/>):
    /// <paramref name="random"/> picks the cards; with <paramref name="modelledOnly"/> only fully Modelled commanders (what
    /// a computer player is dealt). Changes nothing: the cards go into a logged action.
    /// </summary>
    public static IReadOnlyList<Commander> Deal(Faction faction, Random random, bool modelledOnly, bool core = true)
    {
        var deck = Commanders.For(faction, core).Where(c => !modelledOnly || c.IsModelled).ToList();
        var hand = new List<Commander>();
        while (hand.Count < HandSize && deck.Count > 0)
        {
            var i = random.Next(deck.Count);
            hand.Add(deck[i]);
            deck.RemoveAt(i);
        }
        return hand;
    }

    /// <summary>
    /// The team picks its commander. Once picked it cannot switch (CMD-1). With a hand it must be one of its cards; without
    /// one (old saved games, a free board) any commander of its faction's deck. <paramref name="sandbox"/> overrides all
    /// three (P-1): it may also switch, and the new commander starts with no tier unlocked.
    /// </summary>
    public static CommanderState Choose(Game game, TeamId team, Commander commander, bool sandbox = false)
    {
        var faction = game.Setup[team].Faction;
        if (!Commanders.All.Contains(commander))
            throw new InvalidOperationException($"{commander.Name} is not a commander this tool knows.");
        if (game.State.CommanderOf(team) is { } current)
        {
            if (current.Is(commander))
                throw new InvalidOperationException($"{faction.Name} already commands with {commander.Name}.");
            if (!sandbox)
                throw new InvalidOperationException($"{faction.Name} picked {current.Commander.Name} and cannot switch.");
        }
        if (!sandbox)
        {
            if (game.State.HandOf(team) is { } hand && !hand.Contains(commander))
                throw new InvalidOperationException($"{commander.Name} is not in {faction.Name}'s hand ({string.Join(", ", hand.Cards.Select(c => c.Name))}).");
            if (!Available(game, team).Contains(commander))
                throw new InvalidOperationException(NotDealt(game, team, commander));
        }
        var state = new CommanderState(commander);
        game.State.SetCommander(team, state);
        return state;
    }

    private static string NotDealt(Game game, TeamId team, Commander commander)
    {
        var faction = game.Setup[team].Faction;
        return Commanders.DeckFor(faction).Contains(commander)
            ? $"{commander.Name} is a core commander, and this game deals only the universal commanders."
            : $"{commander.Name} is not in the {faction.Name} commander deck.";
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
    /// Unlocks the commander's next tier (left to right) for its XP. Its free units wait to be placed with
    /// <see cref="SpawnFreeUnit"/>; its lasting changes reach the team's units at once.
    /// </summary>
    public static CommanderTier Unlock(Game game, TeamId team, int tier)
    {
        if (WhyCannotUnlock(game, team) is { } why)
            throw new InvalidOperationException(why);
        var commander = game.State.CommanderOf(team)!;
        var next = commander.Next!;
        if (tier != next.Number)
            throw new InvalidOperationException($"Unlock tier {next.Number} first: tiers are unlocked left to right.");
        var due = next.Effects.Select((e, i) => (e, i)).Where(x => x.e is FreeUnit { Recurring: false }).Select(x => new FreeUnitDue(tier, x.i));
        game.State.SetCommander(team, commander with { Unlocked = tier, DueUnits = commander.DueUnits.AddRange(due) });
        game.UpdateEconomy(team, e => e with { Experience = e.Experience - next.Cost });
        return next;
    }

    // ------------------------------------------------------------------ what the commander changes on each unit

    /// <summary>
    /// The unit with what its team's commander changes on it: lasting stat changes and free upgrades (each applied once,
    /// remembered in <see cref="Unit.CommanderEffects"/>; those for new units only when it is <paramref name="spawning"/>),
    /// the upgrades it may buy (printed ones changed, extra ones added), and the team-wide bonus flags.
    /// </summary>
    public static Unit Stamp(CommanderState? commander, Unit unit, bool spawning)
    {
        if (commander is null)
            return unit.Bonuses == (unit.Bonuses & ~TeamWide) ? unit : unit with { Bonuses = unit.Bonuses & ~TeamWide };

        var bonuses = unit.Bonuses & ~TeamWide;
        var keys = unit.CommanderEffects;
        var slots = unit.Profile.Upgrades.ToBuilder();
        foreach (var (_, _, change) in commander.Active<UpgradeChange>())
        {
            if (change.Units.Matches(unit.Profile) && change.Slot < slots.Count)
                slots[change.Slot] = Changed(slots[change.Slot], change);
        }

        var stamped = unit;
        foreach (var (tier, index, effect) in commander.Active<CommanderEffect>())
        {
            var key = tier * 32 + index;
            switch (effect)
            {
                case StatChange change when change.Units.Matches(unit):
                    if (change.Change.AddCp > 0)
                        bonuses |= CommanderBonus.FourCp;
                    if (!keys.Contains(key) && (spawning || !change.NewOnly))
                    {
                        stamped = WithCommanderStat(stamped, change.Change);
                        keys = keys.Add(key);
                    }
                    break;
                case SituationalDefense { When: DefenseSituation.InCover } defense when defense.Units.Matches(unit):
                    bonuses |= CommanderBonus.CoverDefense;
                    break;
                case FreeUpgrade free when free.Units.Matches(unit):
                    if (keys.Contains(key) || (free.NewOnly && !spawning))
                        break;
                    foreach (var grant in Grants(free, unit.Profile).Where(g => g.Slot < slots.Count && g.Option < slots[g.Slot].Options.Length))
                    {
                        var option = slots[grant.Slot].Options[grant.Option];
                        if (free.OthersBuyable)
                        {
                            if (!stamped.PurchasedUpgrades.Any(p => p.Slot == grant.Slot && p.Option == grant.Option))
                                stamped = WithCommanderStat(stamped, option);
                        }
                        else if (!stamped.HasPurchased(grant.Slot))
                        {
                            stamped = stamped.Gain(grant.Slot, grant.Option, option);
                        }
                    }
                    keys = keys.Add(key);
                    break;
                case UpgradeChange { Adds: { } adds } change when change.Units.Matches(unit) && !keys.Contains(key):
                    // Units that bought the upgrade before get what it now gives too (owner: also for "when purchased").
                    var plain = unit.Profile.Upgrades.ElementAtOrDefault(change.Slot);
                    if (stamped.PurchasedUpgrades.Any(p => p.Slot == change.Slot && (change.Option is null || p.Option == change.Option)
                        && plain is not null && p.Option < plain.Options.Length && (p.Effect is null || p.Effect == plain.Options[p.Option])))
                    {
                        stamped = WithCommanderStat(stamped, adds);
                        keys = keys.Add(key);
                    }
                    break;
            }
        }

        // An option given for free while the others stay on sale is no longer on sale (it keeps its place in the slot).
        foreach (var (_, _, free) in commander.Active<FreeUpgrade>())
        {
            if (!free.OthersBuyable || !free.Units.Matches(unit))
                continue;
            foreach (var grant in Grants(free, unit.Profile).Where(g => g.Slot < slots.Count))
            {
                var slot = slots[grant.Slot];
                if (grant.Option < slot.Options.Length && !slot.Given.Contains(grant.Option))
                    slots[grant.Slot] = slot with { Given = slot.Given.Add(grant.Option) };
            }
        }
        foreach (var (_, _, extra) in commander.Active<ExtraUpgrade>())
        {
            if (extra.Units.Matches(unit.Profile))
                slots.Add(extra.Upgrade with { Excludes = extra.ExcludesSlot });
        }

        var upgrades = slots.ToImmutable();
        return stamped with
        {
            Bonuses = bonuses,
            CommanderEffects = keys,
            Upgrades = upgrades.SequenceEqual(unit.Profile.Upgrades) ? unit.Profile.Upgrades : upgrades,
        };
    }

    private static IEnumerable<PurchasedUpgrade> Grants(FreeUpgrade free, UnitProfile profile) =>
        free.All ? Enumerable.Range(0, profile.Upgrades.Length).Select(s => new PurchasedUpgrade(s, 0)) : free.Upgrades;

    private static UnitUpgrade Changed(UnitUpgrade slot, UpgradeChange change) => slot with
    {
        Cost = Math.Max(0, slot.Cost + change.CostDelta),
        Options = change.Adds is not { } adds
            ? slot.Options
            : [.. slot.Options.Select((o, i) => change.Option is null || change.Option == i ? o.Plus(adds) : o)],
    };

    /// <summary>The unit with a commander's stat change applied (and remembered for its board stats).</summary>
    private static Unit WithCommanderStat(Unit unit, UpgradeEffect change)
    {
        var stats = change.ApplyTo(unit.Stats);
        var changed = unit with
        {
            Stats = unit.Has(CommanderBonus.EliteArmor) ? stats with { SpeedDice = 0 } : stats,
            Health = Math.Clamp(unit.Health + change.AddHealth, 0, stats.MaxHealth),
            CommanderStats = unit.CommanderStats.Add(change),
        };
        return changed.RequiresSetUp && !unit.RequiresSetUp ? changed.With(UnitStatus.NoFire, true) : changed;
    }

    /// <summary>
    /// Defense dice the target's commander gives it here against this attack, beyond its own: <c>Extra</c> dice that add
    /// to cover, and <c>Cover</c> dice that count as cover (the better of them and other cover counts, also while
    /// assaulting or assaulted).
    /// </summary>
    public static (int Extra, int Cover) SituationalDefense(GameState state, Unit target, int cover)
    {
        if (state.CommanderOf(target.Team) is not { } commander || target.Hex is not { } hex)
            return (0, 0);
        var assaulting = target.Has(UnitStatus.Assaulting);
        int extra = 0, asCover = 0;
        foreach (var (_, _, defense) in commander.Active<SituationalDefense>())
        {
            if (!defense.Units.Matches(target) || (defense.NotInBuildings && state.StructureAt(hex) != StructureKind.None))
                continue;
            var applies = defense.When switch
            {
                DefenseSituation.InCover => cover > 0 && !assaulting,
                DefenseSituation.NextToOwnHeavyVehicle => state.Units.Any(u => u.Team == target.Team && u.Id != target.Id
                    && u.Type == UnitType.HeavyVehicle && u.Hex is { } at && at.DistanceTo(hex) == 1),
                DefenseSituation.NearOwnPoint => state.Map.ControlPoints.Any(t => state.FlagAt(t.Coord) == target.Team && t.Coord.DistanceTo(hex) <= 1),
                DefenseSituation.InBarricade => !assaulting && state.HexAt(hex).Sandbags != HexDirectionSet.None,
                _ => assaulting,
            };
            if (!applies)
                continue;
            if (defense.StacksWithCover)
                extra += defense.Dice;
            else
                asCover = Math.Max(asCover, defense.Dice);
        }
        return (extra, asCover);
    }

    // ------------------------------------------------------------------ free units

    /// <summary>The units a free-unit effect may be: the faction's and the commander's units that fit its filter.</summary>
    private static IEnumerable<UnitProfile> Candidates(Game game, TeamId team, CommanderState commander, FreeUnit free) =>
        game.Setup[team].Faction.Units.Concat(commander.Commander.Units).Where(free.Units.Matches);

    /// <summary>
    /// Free units the team may place now: those still due, and a recurring one ("whenever you do not have a Major in
    /// play") while none of it is in play.
    /// </summary>
    public static IReadOnlyList<FreeUnitDue> DueFreeUnits(Game game, TeamId team)
    {
        if (game.State.CommanderOf(team) is not { } commander)
            return [];
        var due = commander.DueUnits.ToList();
        foreach (var (tier, index, free) in commander.Active<FreeUnit>().Where(f => f.Effect.Recurring))
        {
            if (!game.State.Units.Any(u => u.Team == team && free.Units.Matches(u.Profile)) && !due.Any(d => d.Tier == tier && d.Effect == index))
                due.Add(new FreeUnitDue(tier, index));
        }
        return due;
    }

    private static FreeUnit? EffectOf(CommanderState commander, FreeUnitDue due) =>
        commander.Commander.Tier(due.Tier).Effects.ElementAtOrDefault(due.Effect) as FreeUnit;

    /// <summary>
    /// Whether <paramref name="profile"/> may be the unit for this due free unit now (ignoring limits and spawn hexes); a
    /// drop waits while the round's drop is used.
    /// </summary>
    private static bool Fits(Game game, TeamId team, CommanderState commander, FreeUnitDue due, UnitProfile profile) =>
        Purchasing.IsUnlocked(game, team, profile) && (due.Unit is { } exact
            ? exact == profile
            : EffectOf(commander, due) is { } free && Candidates(game, team, commander, free).Contains(profile)
                && (!free.Drop || DropFor(game.State, team, profile) is not null));

    /// <summary>The spawn option a free drop of this unit comes by, while it has a drop left this round (null: none).</summary>
    private static (int Tier, SpawnOption Option)? DropFor(GameState state, TeamId team, UnitProfile profile) =>
        SpawnOptions(state, team, profile).Where(o => SpawnsThisRound(state, team, o.Tier) < o.Option.PerRound)
            .Select(o => ((int Tier, SpawnOption Option)?)o).FirstOrDefault();

    /// <summary>The units the team may pick for a free unit of <paramref name="tier"/> now (within the in-play limits).</summary>
    public static IEnumerable<UnitProfile> FreeUnitChoices(Game game, TeamId team, int tier)
    {
        if (game.State.CommanderOf(team) is not { } commander)
            return [];
        var units = game.Setup[team].Faction.Units.Concat(commander.Commander.Units).Distinct();
        var due = DueFreeUnits(game, team).Where(d => d.Tier == tier).ToList();
        return units.Where(p => due.Any(d => Fits(game, team, commander, d, p)) && Purchasing.WithinLimits(game, team, p)).ToList();
    }

    /// <summary>
    /// Places a free unit of an unlocked tier, for free, on a hex where it could be bought (<see cref="Purchasing.SpawnHexes"/>).
    /// A unit that comes with all its upgrades takes <paramref name="options"/> for each "OR" upgrade, by slot (default: the first).
    /// </summary>
    public static Unit SpawnFreeUnit(Game game, TeamId team, int tier, UnitProfile profile, HexCoord hex,
        HexDirection? facing = null, IReadOnlyList<int>? options = null)
    {
        if (game.State.CommanderOf(team) is not { } commander || DueFreeUnits(game, team).All(d => d.Tier != tier))
            throw new InvalidOperationException($"There is no free unit of a tier {tier} to place.");
        var due = DueFreeUnits(game, team).Where(d => d.Tier == tier).FirstOrDefault(d => Fits(game, team, commander, d, profile));
        if (due is null)
        {
            var what = DueFreeUnits(game, team).Where(d => d.Tier == tier)
                .Select(d => d.Unit?.Name ?? EffectOf(commander, d)?.Units.Text ?? "?").Distinct();
            throw new InvalidOperationException($"The free unit must be {string.Join(" or ", what)} from a Tier Building you have built, not the {profile.Name}.");
        }
        var free = due.Unit is null ? EffectOf(commander, due) : null;
        // The upgrades it will have once spawned (its commander's extra ones included).
        var upgrades = Stamp(commander, new Unit
        {
            Id = default, Owner = game.Setup[team].Player, Team = team, Profile = profile, Stats = profile.BaseStats,
            Health = profile.BaseStats.MaxHealth, Hex = hex,
        }, spawning: true).Upgrades;
        var slots = free is null ? [] : free.AllUpgrades ? Enumerable.Range(0, upgrades.Length).ToList() : [.. free.Slots];
        foreach (var slot in slots)
        {
            var option = options is not null && slot < options.Count ? options[slot] : 0;
            if (slot >= upgrades.Length || option < 0 || option >= upgrades[slot].Options.Length)
                throw new InvalidOperationException($"The {profile.Name}'s upgrade {slot + 1} has no option {option + 1}.");
        }

        // Spawned like a purchase (faction, built tier, limits, spawn hexes), then the price is given back: it is free.
        // A drop (a free Paratrooper) is one wherever it lands: the option's Slow, and it counts towards its limit.
        var drop = free?.Drop == true ? DropFor(game.State, team, profile) : null;
        var dropped = drop is not null && Purchasing.OptionFor(game, team, profile, hex) is not null;
        var economy = game.EconomyOf(team);
        var unit = Purchasing.Spawn(game, team, profile, hex, facing ?? Sandbox.StartFacing(game.State.Map, team, profile), pairs: false);
        game.UpdateEconomy(team, e => e with { Stockpile = economy.Stockpile });
        if (drop is { } d && !dropped)
        {
            CountSpawn(game.State, team, d.Tier);
            unit = unit.With(d.Option.Slow >= 2 ? UnitStatus.DoubleSlowed : UnitStatus.Slowed, true);
        }
        foreach (var slot in slots.Where(s => !unit.HasPurchased(s)))
            unit = unit.Purchase(slot, options is not null && slot < options.Count ? options[slot] : 0);
        if (free?.Adds is { } adds)
            unit = WithCommanderStat(unit, adds);
        game.State.Put(unit);
        var now = game.State.CommanderOf(team)!;
        if (now.DueUnits.IndexOf(due) is var at and >= 0)
            game.State.SetCommander(team, now with { DueUnits = now.DueUnits.RemoveAt(at) });
        return game.State[unit.Id];
    }

    /// <summary>After buying a unit that comes as a pair, its second squad waits to be placed like a free unit.</summary>
    internal static void AddPairedSquad(GameState state, TeamId team, UnitProfile profile)
    {
        if (state.CommanderOf(team) is not { } commander)
            return;
        var tier = commander.Active<UnitAccess>().FirstOrDefault(a => a.Effect.Units.Contains(profile)).Tier;
        state.SetCommander(team, commander with { DueUnits = commander.DueUnits.Add(new FreeUnitDue(Math.Max(1, tier), -1, profile)) });
    }

    // ------------------------------------------------------------------ units, prices and spawning

    /// <summary>Units the team may buy through its commander (the unlocked tiers' <see cref="UnitAccess"/>).</summary>
    public static IEnumerable<UnitProfile> UnitsFor(GameState state, TeamId team) =>
        state.CommanderOf(team) is { } commander ? commander.Active<UnitAccess>().SelectMany(a => a.Effect.Units).Distinct() : [];

    /// <summary>
    /// What the team's commander changes on the price of a unit: lasting price changes, and this Supply Phase's discounts
    /// (<see cref="AbilityKind.PurchaseDiscount"/>). Negative: cheaper.
    /// </summary>
    public static ResourceAmounts PriceChange(GameState state, TeamId team, UnitProfile profile)
    {
        if (state.CommanderOf(team) is not { } commander)
            return default;
        var delta = default(ResourceAmounts);
        foreach (var (_, _, change) in commander.Active<PriceChange>())
        {
            if (change.BuildingTier is null && change.Units?.Matches(profile) == true)
                delta += change.Delta;
        }
        foreach (var (tier, _, ability) in commander.Active<Ability>())
        {
            if (ability.Kind == AbilityKind.PurchaseDiscount && commander.UsedThisRound.Contains(tier) && ability.Units?.Matches(profile) == true)
                delta -= ability.Discount;
        }
        return delta;
    }

    /// <summary>What the team's commander changes on a Tier Building's price (negative: cheaper).</summary>
    public static ResourceAmounts BuildingPriceChange(GameState state, TeamId team, int tier) =>
        state.CommanderOf(team) is not { } commander
            ? default
            : commander.Active<PriceChange>().Where(c => c.Effect.BuildingTier == tier)
                .Aggregate(default(ResourceAmounts), (sum, c) => sum + c.Effect.Delta);

    /// <summary>The team's ways to spawn this unit elsewhere (<see cref="SpawnOption"/>), with their tier.</summary>
    public static IEnumerable<(int Tier, SpawnOption Option)> SpawnOptions(GameState state, TeamId team, UnitProfile profile) =>
        state.CommanderOf(team) is { } commander
            ? commander.Active<SpawnOption>().Where(o => o.Effect.Units.Matches(profile)).Select(o => (o.Tier, o.Effect))
            : [];

    /// <summary>How many times the team used the spawn option of this tier this round.</summary>
    public static int SpawnsThisRound(GameState state, TeamId team, int tier) =>
        state.CommanderOf(team)?.UsedThisRound.Count(t => t == tier) ?? 0;

    internal static void CountSpawn(GameState state, TeamId team, int tier)
    {
        if (state.CommanderOf(team) is { } commander)
            state.SetCommander(team, commander with { UsedThisRound = commander.UsedThisRound.Add(tier) });
    }

    // ------------------------------------------------------------------ No Fire production

    private static Production? ProductionFor(GameState state, Unit unit) =>
        state.CommanderOf(unit.Team)?.Active<Production>().Select(p => p.Effect).FirstOrDefault(p => p.Units.Matches(unit));

    /// <summary>Why the unit cannot take or drop its No Fire production die now, or null.</summary>
    public static string? WhyCannotToggleProduction(GameState state, Unit unit)
    {
        if (ProductionFor(state, unit) is null)
        {
            return state.CommanderOf(unit.Team)?.Commander.Tiers.SelectMany(t => t.Effects.OfType<Production>().Select(p => (t, p)))
                .FirstOrDefault(x => x.p.Units.Matches(unit)) is { t: not null } locked
                ? $"No Fire production needs tier {locked.t.Number} of {state.CommanderOf(unit.Team)!.Commander.Name}."
                : $"The {unit.Profile.Name} cannot take a No Fire die for production.";
        }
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

    // ------------------------------------------------------------------ Elite Vehicle (special rule)

    /// <summary>Why the vehicle cannot swap its Speed Dice for a Defense die, or null.</summary>
    public static string? WhyCannotMakeElite(GameState state, Unit unit)
    {
        if (!Has(state, unit.Team, SpecialRule.EliteVehicle))
            return $"Needs tier 1 of the {Commanders.EliteVehicleDoctrine.Name}.";
        if (!unit.Type.IsVehicle())
            return "Only vehicles can do that.";
        if (unit.Has(CommanderBonus.EliteArmor))
            return $"The {unit.Profile.Name} has already done it.";
        if (unit.Stats.SpeedDice < 1)
            return $"Only a vehicle with a Speed Die can trade it (owner); the {unit.Profile.Name} has none.";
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

    // ------------------------------------------------------------------ paid healing and repair (Heal abilities)

    /// <summary>The team's unlocked Heal ability for this unit, if any.</summary>
    public static Ability? HealFor(GameState state, Unit unit) =>
        state.CommanderOf(unit.Team)?.Active<Ability>().Select(a => a.Effect)
            .FirstOrDefault(a => a.Kind == AbilityKind.Heal && a.Units?.Matches(unit) != false);

    /// <summary>Why the unit cannot be healed for Munitions now, or null.</summary>
    public static string? WhyCannotHeal(GameState state, Unit unit)
    {
        if (HealFor(state, unit) is null)
        {
            // The tier that would heal it: of the team's commander, or (before the pick) of the first one that has it.
            var candidates = state.CommanderOf(unit.Team) is { } picked ? [picked.Commander] : Commanders.Universal.Concat(Commanders.All);
            foreach (var commander in candidates)
            {
                if (commander.Tiers.FirstOrDefault(t => t.Effects.OfType<Ability>().Any(a => a.Kind == AbilityKind.Heal && a.Units?.Matches(unit) != false)) is { } tier)
                    return $"Healing the {unit.Profile.Name} needs tier {tier.Number} of {commander.Name}.";
            }
            return $"Your commander does not heal or repair the {unit.Profile.Name}.";
        }
        if (unit.Health >= unit.Stats.MaxHealth)
            return $"The {unit.Profile.Name} is at full health.";
        return null;
    }

    /// <summary>Health a paid heal gives a Retreating unit (owner: "a retreating unit next to heal gets +2 heal").</summary>
    public const int RetreatingHeal = 2;

    /// <summary>What one paid heal gives the unit: 1 Health, <see cref="RetreatingHeal"/> while it retreats, never past full.</summary>
    public static int HealAmount(Unit unit) =>
        Math.Min(unit.Has(UnitStatus.Retreating) ? RetreatingHeal : 1, Math.Max(0, unit.Stats.MaxHealth - unit.Health));

    /// <summary>Pays the Heal ability's price (2 Munitions) to heal (or repair) 1 Health (2 for a Retreating unit).</summary>
    public static Unit Heal(Game game, UnitId id)
    {
        var unit = game.State[id];
        if (WhyCannotHeal(game.State, unit) is { } why)
            throw new InvalidOperationException(why);
        var cost = HealFor(game.State, unit)!.Cost;
        var healed = unit with { Health = unit.Health + HealAmount(unit) };
        game.State.Put(healed);
        game.UpdateEconomy(unit.Team, e => e with { Stockpile = e.Stockpile - cost.Resources });
        return healed;
    }

    // ------------------------------------------------------------------ Panther Advance (special rule)

    /// <summary>Why the unit cannot lead an advance now, or null.</summary>
    public static string? WhyCannotAdvance(GameState state, Unit unit)
    {
        if (unit.Profile != Commanders.CommandPanther)
            return "Only the Command Panther leads an advance.";
        if (!Has(state, unit.Team, SpecialRule.PantherAdvance))
            return $"Needs tier 4 of the {Commanders.EliteVehicleDoctrine.Name}.";
        if (unit.Hex is null || unit.Has(UnitStatus.Retreating) || unit.Has(UnitStatus.Assaulting))
            return $"The {unit.Profile.Name} cannot advance now.";
        if (unit.Has(SpeedGrant.Advance))
            return $"The {unit.Profile.Name} has already advanced this round.";
        if (unit.CpSpent < 1)
            return $"Only once the {unit.Profile.Name} is activated: after its first CP this round (owner).";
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
    /// Pays <see cref="AdvanceCost"/> Munitions once the Command Panther spent its first CP of the round: it and every
    /// adjacent own Infantry unit get a Speed Die for this round, to move one hex each (once per round, owner). Returns the
    /// units that got one.
    /// </summary>
    public static IReadOnlyList<Unit> Advance(Game game, UnitId id)
    {
        var panther = game.State[id];
        if (WhyCannotAdvance(game.State, panther) is { } why)
            throw new InvalidOperationException(why);
        var group = AdvanceGroup(game.State, panther).Select(u => u with { GrantedSpeedDice = u.GrantedSpeedDice + 1, SpeedGrants = u.SpeedGrants | SpeedGrant.Advance }).ToList();
        foreach (var unit in group)
            game.State.Put(unit);
        game.UpdateEconomy(panther.Team, e => e with { Stockpile = e.Stockpile - ResourceAmounts.Of(ResourceType.Munitions, AdvanceCost) });
        return group;
    }

    // ------------------------------------------------------------------ paid abilities (UseCommanderAbility)

    /// <summary>The paid ability of an unlocked tier of the team's commander, or null.</summary>
    public static Ability? AbilityOf(GameState state, TeamId team, int tier) =>
        state.CommanderOf(team) is { } c && c.Has(tier) && tier >= 1 && tier <= c.Commander.Tiers.Length ? c.Commander.Tier(tier).Ability : null;

    /// <summary>Whether the hexes, in any order, are consecutive hexes of one straight line.</summary>
    public static bool InLine(IReadOnlyList<HexCoord> hexes)
    {
        if (hexes.Count <= 1)
            return true;
        if (hexes.Distinct().Count() != hexes.Count)
            return false;
        foreach (var start in hexes)
        {
            foreach (var direction in HexDirections.All)
            {
                var line = Enumerable.Range(0, hexes.Count).Select(i => Step(start, direction, i)).ToHashSet();
                if (line.SetEquals(hexes))
                    return true;
            }
        }
        return false;
    }

    /// <summary>The hex <paramref name="steps"/> steps from <paramref name="from"/> towards <paramref name="direction"/>.</summary>
    public static HexCoord Step(HexCoord from, HexDirection direction, int steps)
    {
        var hex = from;
        for (var i = 0; i < steps; i++)
            hex = hex.Neighbor(direction);
        return hex;
    }

    /// <summary>A strike line of <paramref name="length"/> hexes centred on <paramref name="center"/> (towards one of 3 axes).</summary>
    public static IReadOnlyList<HexCoord> LineThrough(HexCoord center, HexDirection axis, int length) =>
        [.. Enumerable.Range(0, length).Select(i => Step(Step(center, axis.Opposite(), length / 2), axis, i))];

    /// <summary>The units a team-wide ability (GroupMove, RoundBuff) reaches now.</summary>
    public static IReadOnlyList<Unit> AbilityUnits(GameState state, TeamId team, Ability ability) =>
        [.. state.Units.Where(u => u.Team == team && ability.Units?.Matches(u) != false && !u.Has(UnitStatus.Retreating))
            .OrderBy(u => u.Id.Value)];

    /// <summary>
    /// Why the team cannot use the ability of this tier now (with this unit, these hexes, this option), or null. When it
    /// may be used in a match (the very first CP, the purchase step) is the match's to check (Ai.MatchFlow).
    /// </summary>
    public static string? WhyCannotUse(Game game, TeamId team, int tier, UnitId? unitId = null, IReadOnlyList<HexCoord>? hexes = null, int option = 0)
    {
        var state = game.State;
        if (state.CommanderOf(team) is not { } commander)
            return "Choose a commander first.";
        if (tier < 1 || tier > commander.Commander.Tiers.Length || commander.Commander.Tier(tier).Ability is not { } ability)
            return $"{commander.Commander.Name} has no ability on tier {tier}.";
        if (!commander.Has(tier))
            return $"Unlock tier {tier} of {commander.Commander.Name} first.";
        Unit? unit = null;
        if (ability.Kind is AbilityKind.Heal or AbilityKind.SpeedBoost or AbilityKind.Prone or AbilityKind.Smoke)
        {
            if (unitId is not { } id || !state.TryGetUnit(id, out unit))
                return "Pick the unit.";
            if (unit.Team != team)
                return "Pick one of your own units.";
            if (ability.Units?.Matches(unit) == false)
                return $"{ability.Units.Text} only, not the {unit.Profile.Name}.";
        }
        switch (ability.Kind)
        {
            case AbilityKind.Heal:
                return WhyCannotHeal(state, unit!);
            case AbilityKind.SpeedBoost:
                if (unit!.Hex is null || unit.Has(UnitStatus.Retreating) || unit.Has(UnitStatus.Assaulting))
                    return $"The {unit.Profile.Name} cannot move now.";
                if (unit.CpSpent > 0)
                    return $"Only before the {unit.Profile.Name} spends its first CP this round.";
                if (unit.Has(SpeedGrant.Boost))
                    return $"The {unit.Profile.Name} already moved again this round.";
                if (ability.Cost.Health > 0 && unit.Health <= ability.Cost.Health)
                    return $"The {unit.Profile.Name} has too little Health left.";
                return null;
            case AbilityKind.Prone:
                if (unit!.Hex is not { } at || unit.Has(UnitStatus.Retreating) || unit.Has(UnitStatus.Prone))
                    return $"The {unit.Profile.Name} cannot drop to the ground now.";
                if (state.StructureAt(at) != StructureKind.None)
                    return "Not in a building.";
                return CommandPoints.Available(unit) < ability.Cost.Cp ? $"The {unit.Profile.Name} has no CP left." : null;
            case AbilityKind.Strike:
                if (hexes is null || hexes.Count != ability.Hexes)
                    return $"Pick {ability.Hexes} hex{(ability.Hexes == 1 ? "" : "es")}.";
                if (hexes.Any(h => !state.Map.Contains(h)))
                    return "Pick hexes on the map.";
                if (!InLine(hexes) || hexes.Distinct().Count() != hexes.Count)
                    return "The hexes must be consecutive, in a line.";
                return OnceARound(commander, tier);
            case AbilityKind.Recon:
                if (hexes is not { Count: 1 } || !state.Map.Contains(hexes[0]))
                    return "Pick one hex for the EYE die.";
                return OnceARound(commander, tier);
            case AbilityKind.GroupMove or AbilityKind.RoundBuff:
                return OnceARound(commander, tier);
            case AbilityKind.Exchange:
                return option < 0 || option >= ability.Trades.Length ? $"Pick a trade (1 to {ability.Trades.Length})." : null;
            case AbilityKind.PurchaseDiscount:
                return OnceARound(commander, tier);
            case AbilityKind.Smoke:
                if (unit!.Hex is not { } smoked)
                    return $"The {unit.Profile.Name} must be on the board.";
                return state.IsSmoked(smoked) ? $"The {unit.Profile.Name}'s hex is already smoked this round." : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// The smoke the team could deploy now (AbilityTiming.DamageStart): each tier with a smoke ability and each of its
    /// units that may smoke its hex, with the Munitions it costs. Whether it is the time for it is the match's to check.
    /// </summary>
    public static IReadOnlyList<(int Tier, Unit Unit, AbilityCost Cost)> SmokeChoices(Game game, TeamId team)
    {
        var choices = new List<(int, Unit, AbilityCost)>();
        if (game.State.CommanderOf(team) is not { } commander)
            return choices;
        foreach (var tier in commander.Commander.Tiers)
        {
            if (!commander.Has(tier.Number) || tier.Ability is not { Kind: AbilityKind.Smoke } ability)
                continue;
            foreach (var unit in game.State.Units.Where(u => u.Team == team && ability.Units?.Matches(u) != false).OrderBy(u => u.Id.Value))
            {
                if (WhyCannotUse(game, team, tier.Number, unit.Id) is null)
                    choices.Add((tier.Number, unit, ability.Cost));
            }
        }
        return choices;
    }

    private static string? OnceARound(CommanderState commander, int tier) =>
        commander.UsedThisRound.Contains(tier) ? $"{commander.Commander.Tier(tier).Name} was used this round." : null;

    /// <summary>
    /// Uses the ability of an unlocked tier: pays its cost (team CP are counted in <see cref="CommanderState.AbilityCp"/>,
    /// resources even into a negative stockpile, Health from the unit) and does it. Returns what it did, for the log.
    /// </summary>
    public static string Use(Game game, TeamId team, int tier, UnitId? unitId = null, IReadOnlyList<HexCoord>? hexes = null, int option = 0)
    {
        if (WhyCannotUse(game, team, tier, unitId, hexes, option) is { } why)
            throw new InvalidOperationException(why);
        var state = game.State;
        var ability = AbilityOf(state, team, tier)!;
        var name = state.CommanderOf(team)!.Commander.Tier(tier).Name;
        string done;
        switch (ability.Kind)
        {
            case AbilityKind.Heal:
            {
                var healed = Heal(game, unitId!.Value);
                return $"{name}: the {healed.Profile.Name} healed +1 (now {healed.Health}/{healed.Stats.MaxHealth}).";
            }
            case AbilityKind.SpeedBoost:
            {
                var unit = state[unitId!.Value];
                state.Put(unit with { GrantedSpeedDice = unit.GrantedSpeedDice + 1, SpeedGrants = unit.SpeedGrants | SpeedGrant.Boost, Health = unit.Health - ability.Cost.Health });
                done = $"the {unit.Profile.Name} moves again for free this round";
                break;
            }
            case AbilityKind.Prone:
            {
                var unit = CommandPoints.Spend(state[unitId!.Value], ability.Cost.Cp).With(UnitStatus.Prone, true);
                state.Put(unit);
                done = $"the {unit.Profile.Name} drops to the ground (heavy cover, no more CP this round)";
                break;
            }
            case AbilityKind.GroupMove:
            {
                var units = AbilityUnits(state, team, ability);
                foreach (var unit in units)
                    state.Put(unit with { GrantedSpeedDice = unit.GrantedSpeedDice + 1, ExpiringSpeedDice = unit.ExpiringSpeedDice + 1, SpeedGrants = unit.SpeedGrants | SpeedGrant.GroupMove });
                done = $"{units.Count} {ability.Units?.Text ?? "units"} get a free move to use this turn";
                break;
            }
            case AbilityKind.RoundBuff:
            {
                var units = AbilityUnits(state, team, ability);
                foreach (var unit in units)
                    state.Put(WithRoundBonus(unit, ability.Buff!));
                done = $"{units.Count} {ability.Units?.Text ?? "units"} gain {ability.Buff!.Name} this round";
                break;
            }
            case AbilityKind.Strike:
                foreach (var hex in hexes!)
                    state.AddStrike(new PendingStrike(team, hex, ability.Dice, name));
                done = $"{string.Join(", ", hexes.Select(Show))} take {ability.Dice.Length} {string.Join("/", ability.Dice.Select(d => d.Type).Distinct())} each in the Damage Phase";
                break;
            case AbilityKind.Recon:
                state.AddRecon(team, hexes![0]);
                done = $"{Show(hexes[0])} and the hexes around it are seen this round";
                break;
            case AbilityKind.Exchange:
            {
                var trade = ability.Trades[option];
                game.UpdateEconomy(team, e => e with { Stockpile = e.Stockpile - trade.Give + trade.Get });
                return $"{name}: {trade}.";
            }
            case AbilityKind.PurchaseDiscount:
                done = $"{ability.Units?.Text ?? "units"} cost {ResourcesText(ability.Discount)} less this Supply Phase";
                break;
            case AbilityKind.Smoke:
            {
                var unit = state[unitId!.Value];
                state.UpdateHex(unit.Hex!.Value, h => h with { Smoke = true });
                if (ability.Repair > 0)
                    state.Put(unit.With(UnitStatus.SmokeRepair, true));
                done = $"the {unit.Profile.Name} smokes {Show(unit.Hex.Value)} until the round ends" +
                    (ability.Repair > 0 ? $", and repairs {ability.Repair} at the end of the round" : "");
                break;
            }
            default:
                throw new InvalidOperationException($"{ability.Kind} is not an ability the tool can use.");
        }

        var commander = state.CommanderOf(team)!;
        state.SetCommander(team, commander with
        {
            UsedThisRound = ability.When == AbilityTiming.ManeuverStart || ability.Kind == AbilityKind.PurchaseDiscount
                ? commander.UsedThisRound.Add(tier)
                : commander.UsedThisRound,
            AbilityCp = commander.AbilityCp + (ability.Kind == AbilityKind.Prone ? 0 : ability.Cost.Cp),
        });
        game.UpdateEconomy(team, e => e with { Stockpile = e.Stockpile - ability.Cost.Resources });
        return $"{name} ({ability.Cost}): {done}.";
    }

    private static string Show(HexCoord hex)
    {
        var (column, row) = MapLibrary.BoardPosition(hex);
        return $"({column},{row})";
    }

    private static string ResourcesText(ResourceAmounts r) => new ResourceTrade(r, default).ToString().Replace(" for ", "");

    /// <summary>The unit with a round-long bonus: only what it adds (a trait it already has is not removed later).</summary>
    private static Unit WithRoundBonus(Unit unit, UpgradeEffect buff)
    {
        var added = buff with { AddTraits = buff.AddTraits & ~unit.Stats.Traits };
        var previous = unit.RoundBonus;
        var plain = previous is null ? unit : WithoutRoundBonus(unit);
        var bonus = previous is null ? added : previous.Plus(added);
        return plain with { Stats = bonus.ApplyTo(plain.Stats), RoundBonus = bonus };
    }

    /// <summary>
    /// The unit with this round's bonus taken off (Defense dice and traits it gave); a trait it has otherwise (an upgrade
    /// bought since, its commander) stays.
    /// </summary>
    public static Unit WithoutRoundBonus(Unit unit)
    {
        if (unit.RoundBonus is not { } bonus)
            return unit;
        var plain = unit with { RoundBonus = null };
        var kept = plain.BoardStats().Traits & bonus.AddTraits;
        return plain with
        {
            Stats = unit.Stats with
            {
                DefenseDice = Math.Max(0, unit.Stats.DefenseDice - bonus.AddDefenseDice),
                Traits = (unit.Stats.Traits & ~bonus.AddTraits) | kept,
                Sight = unit.Stats.Sight - bonus.AddSight,
            },
        };
    }

    // ------------------------------------------------------------------ the end of a turn and of the round

    /// <summary>
    /// The end of the team's Maneuver turn: Speed Dice a group move gave are gone (<see cref="CommandPoints.EndTurn"/>).
    /// Returns how many were left unused.
    /// </summary>
    public static int EndTurn(GameState state, TeamId team)
    {
        var lost = 0;
        foreach (var unit in state.Units.Where(u => u.Team == team && u.ExpiringSpeedDice > 0).ToList())
        {
            lost += unit.ExpiringSpeedDice - Math.Min(unit.ExpiringSpeedDice, unit.SpeedDiceUsed);
            state.Put(CommandPoints.EndTurn(unit));
        }
        return lost;
    }

    /// <summary>
    /// The end of the round for commanders: abilities and spawn options are back, recon, strikes and smoke are gone, units
    /// lose their round bonus and get up from the ground.
    /// </summary>
    public static void NewRound(GameState state, IEnumerable<TeamId> teams)
    {
        foreach (var team in teams)
        {
            if (state.CommanderOf(team) is { } commander)
                state.SetCommander(team, commander.NewRound());
        }
        state.ClearRecon();
        state.ClearStrikes();
        state.ClearSmoke();
        foreach (var unit in state.Units.Where(u => u.RoundBonus is not null || u.Has(UnitStatus.Prone)).ToList())
            state.Put(WithoutRoundBonus(unit).With(UnitStatus.Prone, false));
    }

    /// <summary>
    /// The end of the round: each unit that smoked its hex with a smoke that repairs (Vehicle Crew Repairs) repairs that
    /// much Health, up to its maximum. Returns the repairs.
    /// </summary>
    public static IReadOnlyList<Healing> SmokeRepairs(GameState state)
    {
        var healed = new List<Healing>();
        foreach (var unit in state.Units.Where(u => u.Has(UnitStatus.SmokeRepair)).ToList())
        {
            var repair = state.CommanderOf(unit.Team) is { } commander
                ? commander.Commander.Tiers.Where(t => commander.Has(t.Number)).Select(t => t.Ability)
                    .Where(a => a is { Kind: AbilityKind.Smoke } && a.Units?.Matches(unit) != false).Select(a => a!.Repair).DefaultIfEmpty(0).Max()
                : 0;
            var amount = Math.Min(repair, unit.Stats.MaxHealth - unit.Health);
            state.Put(unit.With(UnitStatus.SmokeRepair, false) with { Health = unit.Health + Math.Max(0, amount) });
            if (amount > 0)
                healed.Add(new Healing(unit.Id, amount));
        }
        return healed;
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
