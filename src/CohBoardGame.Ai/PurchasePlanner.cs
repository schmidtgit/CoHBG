using CohBoardGame.Model.Content;

namespace CohBoardGame.Ai;

/// <summary>
/// Picks one purchase at a time in the Supply Phase (the match alternates purchases between the teams, so each pick
/// sees the enemy's latest one). Everything is judged against the board as it is now:
/// <list type="bullet">
/// <item>Units: how much they add to our ability to deal with the enemy units on the board (diminishing once a
/// target is already well covered), how long they would last against the enemy's dice, and whether we need more units
/// to take flags. Vehicles the enemy could field soon count a little, so anti-tank is not worthless before tanks show.</item>
/// <item>Upgrades: only what helps this unit next round: new dice against enemies by how sure they are to meet
/// (in range now, after its move, only if both move, further; less if we already bring plenty against them), health,
/// defense or camouflage where the enemy can hit it (enemies that must move first count less), speed when it is far
/// from the action, splash against clustered enemies.</item>
/// <item>The next Tier Building: when its units would be better buys than what is unlocked now. OKW converts a supply
/// truck into it: the truck whose hex makes the best site (<see cref="TierBuildings.SiteValue"/>), preferably an empty
/// one; a destroyed one is rebuilt when a good site makes up for its unlocked tier; with no truck to convert, a new
/// truck counts what the building would.</item>
/// <item>Emplacements (British, OKW Flak Guns): built next to a wrench unit, on the hex that covers the most enemy value,
/// best on a flag (it captures it), away from enemy fire.</item>
/// <item>Prices are those of the spawn hex: Infantry spawned into a discounting transport (SdKfz 250) cost less, so the
/// transport counts the saving when Infantry can follow it this round, and is bought first.</item>
/// </list>
/// Order follows the strategy guide: inconspicuous purchases first (upgrades, tiers), units last so their type and
/// spawn hex react to the enemy's; a transport before the Infantry that can ride in it. Machine guns are valued for
/// denying ground to enemy Infantry, the three starting Infantry get at most one weapon team, and late in the game fast
/// units and flag takers count more. It never spends into negative stockpiles and saves when nothing scores above the
/// threshold.
/// </summary>
public sealed partial class PurchasePlanner(AiWeights weights, Random random)
{
    private readonly AiWeights _weights = weights;

    /// <summary>The weights for the game being decided (adjusted for how near its end is).</summary>
    private AiWeights w = weights;

    /// <summary>The best purchase now, or null to stop buying this round.</summary>
    public GameAction? Next(Game game, TeamId team, bool freeOnly = false)
    {
        w = _weights.ForGame(game);
        var board = new BoardRead(game, team, w);
        // Picking a commander and placing its free units are not purchases: done first.
        if (!freeOnly && CommanderFirst(board) is { } commander)
            return commander;
        var options = Options(board, freeOnly).Where(o => o.Action is not null).OrderByDescending(o => o.Score).ToList();
        if (freeOnly)
            return options.FirstOrDefault().Action;
        // Saving XP for the next commander tier: XP upgrades worth less per XP wait.
        var saving = SavingFor(board);
        if (saving > 0)
            options.RemoveAll(o => o.Action is BuyUpgrade up && IsExperienceUpgrade(game, up) && o.Score < saving);
        var worth = options.Where(o => o.Score >= w.PurchaseThreshold).ToList();
        if (worth.Count == 0)
            return null;
        var bestUnit = worth.FirstOrDefault(o => o.Action is BuyUnit);

        // Inconspicuous first: upgrades and commander tiers never compete with units for resources; a tier only if the
        // best unit stays affordable.
        var quiet = worth.FirstOrDefault(o => o.Action is BuyUpgrade or UnlockCommanderTier or MakeEliteVehicle or CommanderHeal or TradeExperience
                or UseCommanderAbility
            || (o.Action is BuildTier tier && (bestUnit.Action is null || o.Score >= bestUnit.Score
                || StillAffordable(board, Purchasing.BuildingPrice(game, team, game.Setup[team].Faction.Building(tier.Tier)), (BuyUnit)bestUnit.Action!))));
        if (quiet.Action is not null)
            return quiet.Action;
        if (bestUnit.Action is not BuyUnit unit)
            return worth[0].Action;

        // A transport before the Infantry that could spawn into it (and ride to the front).
        var profile = ProfileNamed(game, team, unit.Unit);
        if (profile.Type == UnitType.Infantry && !board.HasEmptyTransportInSpawn
            && worth.FirstOrDefault(o => o.Action is BuyUnit t && ProfileNamed(game, team, t.Unit).BaseStats.Has(UnitTraits.Transport)) is { Action: BuyUnit transport }
            && ProfileNamed(game, team, transport.Unit) is var carrier
            && StillAffordable(board, carrier.Cost, unit, carrier.PassengerSpawnDiscount))
        {
            return transport;
        }
        return unit;
    }

    /// <summary>A unit the team can buy, by name: its faction's, or one its commander gives (the Command Panther).</summary>
    private static UnitProfile ProfileNamed(Game game, TeamId team, string name) =>
        game.Setup[team].Faction.Units.FirstOrDefault(p => p.Name == name) ?? CommanderRules.UnitsFor(game.State, team).First(p => p.Name == name);

    private static bool IsExperienceUpgrade(Game game, BuyUpgrade upgrade) =>
        game.State.TryGetUnit(upgrade.Unit, out var unit) && upgrade.Slot < unit.Upgrades.Length && unit.Upgrades[upgrade.Slot].Kind == UpgradeKind.Experience;

    /// <summary>
    /// Whether the unit is still affordable after first paying <paramref name="cost"/> (for a transport whose passengers
    /// spawn cheaper, Infantry pay <paramref name="discount"/> less).
    /// </summary>
    private static bool StillAffordable(BoardRead board, ResourceAmounts cost, BuyUnit unit, ResourceAmounts discount = default)
    {
        var profile = ProfileNamed(board.Game, board.Team, unit.Unit);
        var price = Purchasing.PriceOf(board.Game, board.Team, profile, unit.Hex);
        if (profile.Type == UnitType.Infantry && price != default)
            price -= discount;
        return Affordable(board.Game.EconomyOf(board.Team).Stockpile - cost, price);
    }

    /// <summary>Every affordable purchase with its score (for tests and for explaining choices).</summary>
    public IReadOnlyList<(double Score, GameAction Action)> Scores(Game game, TeamId team)
    {
        w = _weights.ForGame(game);
        return Options(new BoardRead(game, team, w), freeOnly: false).Where(o => o.Action is not null).Select(o => (o.Score, o.Action!)).ToList();
    }

    private IEnumerable<(double Score, GameAction? Action)> Options(BoardRead board, bool freeOnly)
    {
        var game = board.Game;
        var team = board.Team;
        var faction = game.Setup[team].Faction;
        var economy = game.EconomyOf(team);

        foreach (var profile in faction.Units.Concat(CommanderRules.UnitsFor(game.State, team)))
        {
            if (!Purchasing.IsUnlocked(game, team, profile) || !Purchasing.WithinLimits(game, team, profile)
                || (profile.Type == UnitType.Emplacement && freeOnly))
            {
                continue;
            }
            var free = Purchasing.IsFreeStartingUnit(game, team, profile);
            if (freeOnly && !free)
                continue;
            // Where it may appear and we can pay for it there (Infantry spawned into a discounting transport cost less; a
            // commander's drop has its own price).
            var offers = Purchasing.SpawnOffers(game, team, profile);
            IReadOnlySet<HexCoord> hexes = free ? offers.Keys.ToHashSet() : offers.Where(o => Affordable(economy.Stockpile, o.Value)).Select(o => o.Key).ToHashSet();
            if (hexes.Count == 0)
                continue;
            if (profile.Type == UnitType.Emplacement)
            {
                var (hex, score) = hexes.Select(h => (Hex: h, Score: UnitScore(board, profile, free, h))).MaxBy(x => x.Score);
                var builder = Purchasing.BuildersFor(game, team, profile, hex).FirstOrDefault();
                if (builder is not null)
                    yield return (score, new BuyUnit(team, profile.Name, hex, null, builder.Id));
                continue;
            }
            var spawn = SpawnHex(board, profile, hexes);
            yield return (UnitScore(board, profile, free, price: offers[spawn]),
                new BuyUnit(team, profile.Name, spawn, Sandbox.StartFacing(game.State.Map, team, profile)));
        }
        if (freeOnly)
            yield break;

        if (Purchasing.NextBuilding(game, team) is { Emplacement: null } next && Affordable(economy.Stockpile, Purchasing.BuildingPrice(game, team, next)))
            yield return (TierScore(board, next.Tier, Purchasing.BuildingPrice(game, team, next)), new BuildTier(team, next.Tier));
        foreach (var conversion in TruckConversions(board))
        {
            if (Affordable(economy.Stockpile, conversion.Building.Cost))
                yield return (conversion.Score, new BuildTier(team, conversion.Building.Tier, conversion.Truck.Id, conversion.UnloadTo));
        }

        foreach (var unit in board.Own)
        {
            for (var slot = 0; slot < unit.Upgrades.Length; slot++)
            {
                if (unit.WhyCannotPurchase(slot) is not null)
                    continue;
                var upgrade = unit.Upgrades[slot];
                var xp = upgrade.Kind == UpgradeKind.Experience;
                if ((xp ? economy.Experience : economy.Stockpile.Munitions) < upgrade.Cost)
                    continue;
                for (var option = 0; option < upgrade.Options.Length; option++)
                {
                    if (upgrade.Given.Contains(option))
                        continue;
                    if (Purchasing.PassengerDisplacedBy(game, unit.Id, slot, option) is not null || CostsTheDiscountSeat(game, unit, upgrade.Options[option]))
                        continue;
                    var gain = UpgradeGain(board, unit, upgrade.Options[option]);
                    var cost = upgrade.Cost * (xp ? UnitValues.ExperienceWorth : UnitValues.MunitionsWorth * board.Prices.Munitions);
                    yield return (w.UpgradePerCost * gain / Math.Max(0.5, cost), new BuyUpgrade(unit.Id, slot, option));
                }
            }
        }

        foreach (var option in CommanderOptions(board))
            yield return option;
    }

    internal static bool Affordable(ResourceAmounts stock, ResourceAmounts cost) =>
        stock.Manpower >= cost.Manpower && stock.Fuel >= cost.Fuel && stock.Munitions >= cost.Munitions;

    /// <summary>
    /// Whether a team at <paramref name="tier"/> could field <paramref name="unit"/> with <paramref name="budget"/>: it is
    /// unlocked, or one tier up with the resources for both the next Tier Building and the unit (and, for a building made
    /// by converting a truck, OKW's, with a truck: <paramref name="hasTruck"/>).
    /// </summary>
    public static bool WithinReach(Faction faction, int tier, ResourceAmounts budget, UnitProfile unit, bool hasTruck) =>
        unit.Tier <= tier
        || (unit.Tier == tier + 1 && faction.Buildings.FirstOrDefault(b => b.Tier == tier + 1) is { } next
            && (next.Emplacement is null || hasTruck) && Affordable(budget, next.Cost + unit.Cost));

    /// <summary>Whether the team has a unit that converts into a Tier Building (OKW's SWS Supply Truck).</summary>
    internal static bool HasTruck(GameState state, TeamId team) =>
        state.Units.Any(u => u.Team == team && u.Stats.Has(UnitTraits.ConvertsIntoTierBuilding));

    /// <summary>
    /// An upgrade that would end a transport's Transport in the round it spawned with a passenger discount (the SdKfz 250
    /// mortar): it waits until the discounted Infantry had its chance to spawn in.
    /// </summary>
    private static bool CostsTheDiscountSeat(Game game, Unit unit, UpgradeEffect effect) =>
        (effect.RemoveTraits & UnitTraits.Transport) != 0 && unit.Stats.Has(UnitTraits.Transport)
        && unit.Profile.PassengerSpawnDiscount != default && unit.SpawnedInRound == game.Round;

    // ------------------------------------------------------------------------------------------------ OKW Tier Buildings

    /// <summary>Converting one truck into one building: its score and where the truck's passenger goes.</summary>
    private readonly record struct Conversion(double Score, TierBuilding Building, Unit Truck, HexCoord? UnloadTo);

    /// <summary>
    /// Every way to put up an OKW Tier Building now with a truck on the map (whether or not we can pay for it): the desire
    /// for the building plus the truck's site, less the passenger it would force out. A truck that could drive to a much
    /// better site next round (<see cref="AiWeights.TierPatience"/>) waits for it, unless a unit of the new tier could be
    /// bought right after converting it.
    /// </summary>
    private IEnumerable<Conversion> TruckConversions(BoardRead board)
    {
        var game = board.Game;
        var state = game.State;
        var stock = game.EconomyOf(board.Team).Stockpile;
        var faction = game.Setup[board.Team].Faction;
        foreach (var building in TierBuildings.Buildable(game, board.Team))
        {
            if (building.Emplacement is not { } emplacement)
                continue;
            var desire = Desire(board, building, default);
            var usedNow = building.Tier > game.EconomyOf(board.Team).Tier
                && faction.Units.Any(p => p.Tier == building.Tier && p.Type != UnitType.Emplacement && Affordable(stock - building.Cost, p.Cost));
            foreach (var truck in TierBuildings.Trucks(state, board.Team))
            {
                var hex = truck.Hex!.Value;
                HexCoord? unload = null;
                var passenger = state.PassengerOf(truck.Id);
                if (passenger is not null && (unload = TierBuildings.UnloadHex(board, passenger, hex)) is null)
                    continue;
                var site = TierBuildings.SiteValue(board, w, emplacement, hex);
                if (!usedNow && TierBuildings.BestSiteWithin(board, w, emplacement, truck) - site > w.TierPatience)
                    continue;
                var score = desire + w.TierSite * site - (passenger is null ? 0 : w.TierUnload);
                yield return new Conversion(score, building, truck, unload);
            }
        }
    }

    /// <summary>
    /// How much the team wants the building, before its site: the next tier as any Tier Building
    /// (<see cref="TierScore"/>, its cost plus <paramref name="extra"/>), a destroyed one <see cref="AiWeights.TierRebuild"/>
    /// (its tier is still unlocked).
    /// </summary>
    private double Desire(BoardRead board, TierBuilding building, ResourceAmounts extra) =>
        building.Tier > board.Game.EconomyOf(board.Team).Tier ? TierScore(board, building.Tier, building.Cost + extra) : w.TierRebuild;

    /// <summary>
    /// What a new supply truck adds as a Tier Building to be: converting it (bought now, in the Spawn Area) would score
    /// this much more than converting the best truck already on the map.
    /// </summary>
    private double TruckForTier(BoardRead board, UnitProfile truck)
    {
        var game = board.Game;
        var spawns = Purchasing.SpawnHexes(game, board.Team, truck);
        if (spawns.Count == 0)
            return 0;
        var fresh = TierBuildings.Buildable(game, board.Team)
            .Where(b => b.Emplacement is not null)
            .Select(b => Desire(board, b, truck.Cost) + w.TierSite * spawns.Max(h => TierBuildings.SiteValue(board, w, b.Emplacement!, h)))
            .DefaultIfEmpty(0)
            .Max();
        var existing = TruckConversions(board).Select(c => c.Score).DefaultIfEmpty(0).Max();
        return Math.Max(0, fresh - Math.Max(0, existing));
    }

    // ------------------------------------------------------------------------------------------------ units

    /// <summary>
    /// Whether Infantry worth buying (at least <see cref="AiWeights.PurchaseThreshold"/>) could spawn into this transport
    /// right after it, for its passenger discount (SdKfz 250, FAC-7).
    /// </summary>
    private bool FollowedAtDiscount(BoardRead board, UnitProfile transport, bool free, HexCoord? at, ResourceAmounts? price)
    {
        var discount = transport.PassengerSpawnDiscount;
        if (discount == default || free || at is not null || w.SpawnDiscount == 0)
            return false;
        var game = board.Game;
        var left = game.EconomyOf(board.Team).Stockpile - (price ?? transport.Cost);
        return game.Setup[board.Team].Faction.Units.Any(p => p.Type == UnitType.Infantry
            && Purchasing.IsUnlocked(game, board.Team, p) && Purchasing.WithinLimits(game, board.Team, p)
            && Affordable(left, p.Cost - discount)
            && UnitScore(board, p, free: false, price: p.Cost - discount) >= w.PurchaseThreshold);
    }


    /// <param name="at">For an emplacement: the hex it would be built on (it never moves).</param>
    /// <param name="price">What it costs on its spawn hex (less inside a discounting transport); null: its printed cost.</param>
    private double UnitScore(BoardRead board, UnitProfile profile, bool free, HexCoord? at = null, ResourceAmounts? price = null)
    {
        var stats = profile.BaseStats;
        // Weapon teams and vehicles that set up like them (88mm Flak, Flakvierling) need CP to set up and fire into an arc.
        var setsUp = profile.IsWeaponTeam || stats.Has(UnitTraits.SetsUp);
        var power = (setsUp ? w.WeaponTeamPower : 1) * (1 + w.RangeValue * (stats.Range - 2));
        var gain = board.OffenseGain(t => (at is { } hex ? board.ReachFrom(hex, profile, t) : board.ReachFromSpawn(profile, t))
            * power * BoardRead.Capacity(stats.Attacks, t.Type), includeLikely: true);

        // How long it would last against what the enemy shoots with.
        var incoming = board.EnemyDice.Count == 0 ? 0.8 : board.EnemyDice.Average(d => UnitValues.DieAgainst(d.Type, profile.Type));
        var lifetime = Math.Clamp(stats.MaxHealth * (1 + 0.4 * stats.DefenseDice) * (1.4 - incoming) / 4, 0.3, 2);
        if (stats.Has(UnitTraits.Camouflage))
            lifetime *= 1 + w.CamouflageLife * (1 - board.EnemySpotterShare);
        // Out of reach of much of what the enemy shoots with (a sniper, a mortar): it fires and is rarely fired back at.
        if (stats.Range > 2)
            lifetime *= 1 + w.Standoff * board.OutrangedShare(stats.Range, w.OutrangedUnknown);
        // Hard for the enemy to hurt, even with what it can buy by next round (a tank before it has anti-tank weapons).
        if (w.Unanswered != 0)
            lifetime *= 1 + w.Unanswered * board.Unanswered(profile.Type);
        var rider = profile.Type == UnitType.Infantry && !profile.IsWeaponTeam;
        if (rider && board.HasEmptyTransportInSpawn)
            lifetime *= 1 + w.PassengerLife;

        // An emplacement never moves: count what can hit it next round, and half of what can get there the round after.
        // A likely loss shortens its useful life and hands the enemy a VP.
        var risk = at is { } built
            ? Math.Min(1, (board.DangerAt(built, profile.Type) + 0.5 * board.LaterDangerAt(built, profile.Type)) / Math.Max(1, stats.MaxHealth))
            : 0;
        lifetime *= 1 - Math.Min(1, w.EmplacementFragility) * risk;

        // Paid in resources we have piled up, it costs less (ResourcePrices).
        var cost = free ? 1.5
            : price is { } paid ? Math.Max(1.5, UnitValues.Of(paid) * board.Prices.Share(paid))
            : UnitValues.Of(profile) * board.Prices.Share(profile.Cost);
        var score = w.PowerPerCost * gain * lifetime / cost + 0.15 * stats.SpeedDice;
        // Flag takers when we need them; fast ones (Kubelwagen, Jeep) get to the flags sooner.
        var capturer = IsCapturer(profile);
        if (capturer)
            score += w.Capturers * board.CaptureNeed * Math.Pow(Math.Max(1, board.OwnMoves(profile)) / (double)UnitStats.MaxCpPerRound, w.CapturerSpeed);

        // A transport protects an Infantry unit and makes it a fast firing platform (a sniper in a half-track): worth
        // more for each rider without a seat, ranged ones most.
        if (stats.Has(UnitTraits.Transport))
        {
            // Infantry spawned into it this round cost less (SdKfz 250): if one worth buying at that price can follow it
            // now, the two are one purchase, so the saving counts and so does that Infantry as its rider. Otherwise the
            // half-track is bought for what it is, not for a discount never used.
            var followed = FollowedAtDiscount(board, profile, free, at, price);
            var seats = board.Own.Count(u => u.Stats.Has(UnitTraits.Transport) && board.Game.State.PassengerOf(u.Id) is null);
            var riders = board.Own
                .Where(u => u.Type == UnitType.Infantry && !u.Profile.IsWeaponTeam && u.CarriedBy is null && !u.Has(UnitStatus.Retreating))
                .Select(u => 1 + w.RangeValue * 4 * Math.Max(0, u.Stats.Range - 2) + (u.Stats.Has(UnitTraits.Camouflage) ? 0.5 : 0))
                .OrderByDescending(v => v)
                .Skip(seats)
                .Take(2)
                .ToList();
            if (followed && riders.Count == 0)
                riders.Add(1);
            score += w.TransportValue * riders.Sum();
            if (followed)
                score += w.SpawnDiscount * UnitValues.Of(profile.PassengerSpawnDiscount);
        }

        // OKW: a supply truck may become the next Tier Building (not while that building's own desire is being worked out).
        if (stats.Has(UnitTraits.ConvertsIntoTierBuilding) && !_scoringTier && w.TierTruck > 0)
            score += w.TierTruck * TruckForTier(board, profile);

        // A spotter (more sight than most) lets our long-range guns (mortars, a Major) fire at what they cannot see.
        if (stats.Sight > UnitStats.DefaultSight)
            score += w.SpotterValue * Math.Min(w.SpotterSight, stats.Sight - UnitStats.DefaultSight) * board.BlindFire;

        // Machine guns deny ground to enemy Infantry (Overwatch, pins): worth more the more Infantry the enemy has.
        if (stats.Has(UnitTraits.MachineGun))
            score += w.MachineGunValue * board.EnemyInfantryShare * Math.Pow(0.5, board.Own.Count(u => u.Stats.Has(UnitTraits.MachineGun)));

        // An emplacement on a flag captures it; one the enemy can hit is an easy VP for them.
        if (at is { } site)
        {
            if (board.Game.State.Map[site].ControlPoint is { } flag && board.Game.State.FlagAt(site) != board.Team)
                score += w.EmplacementOnFlag * Evaluator.IncomeValue(flag.Income, w) / 3;
            score -= w.EmplacementRisk * risk * (UnitValues.Of(profile) + w.VictoryPoint) / UnitValues.Of(profile);
        }

        // Starting Infantry: one weapon team is usually right, two rarely.
        if (free && profile.IsWeaponTeam && board.Own.Any(u => u.Profile.IsWeaponTeam))
            score *= w.StartingWeaponTeams;

        // Late in the game only what reaches the flags in time matters.
        var progress = board.GameProgress;
        if (progress > 0)
        {
            var quick = board.OwnMoves(profile) >= 4 || stats.Has(UnitTraits.Transport) || capturer;
            score *= 1 + w.LateGameMobility * progress * (quick ? 1 : -1);
        }

        var same = board.Own.Count(u => u.Profile == profile);
        return score * Math.Pow(w.Variety, same) * (1 + 0.05 * random.NextDouble());
    }

    /// <summary>
    /// Any unit that can capture a flag: weapon teams too (rarely worth it, but in round 1 a starting MG or mortar can
    /// take one of the flags near the Spawn Area).
    /// </summary>
    private static bool TakesFlags(UnitProfile profile) => profile.Type == UnitType.Infantry || IsCapturer(profile);

    /// <summary>Infantry (not weapon teams) and vehicles that capture: the units bought to take flags.</summary>
    private static bool IsCapturer(UnitProfile profile) =>
        (profile.Type == UnitType.Infantry && !profile.IsWeaponTeam)
        || profile.BaseStats.Has(UnitTraits.Capture) || profile.BaseStats.Has(UnitTraits.FireCaptureToggle);

    /// <summary>
    /// Worth building when the next tier's best unit beats what we can already buy, and less the more rounds of income it
    /// would take to afford that unit once the building is paid for (a Tier 3 with no fuel coming in waits for nothing).
    /// </summary>
    private double TierScore(BoardRead board, int tier, ResourceAmounts buildingCost)
    {
        var outer = _scoringTier;
        _scoringTier = true;
        try
        {
            return TierScoreOf(board, tier, buildingCost);
        }
        finally
        {
            _scoringTier = outer;
        }
    }

    /// <summary>Set while a Tier Building's desire is worked out: a truck's own tier value is left out of it.</summary>
    private bool _scoringTier;

    private double TierScoreOf(BoardRead board, int tier, ResourceAmounts buildingCost)
    {
        var game = board.Game;
        var faction = game.Setup[board.Team].Faction;
        var scored = faction.Units.Where(p => p.Type != UnitType.Emplacement && p.Tier <= tier)
            .Select(p => (Profile: p, Score: UnitScore(board, p, free: false))).ToList();
        var now = scored.Where(s => s.Profile.Tier < tier).Select(s => s.Score).DefaultIfEmpty(0).Max();
        var best = scored.Where(s => s.Profile.Tier == tier).DefaultIfEmpty().MaxBy(s => s.Score);
        var score = w.NextTier * Math.Clamp(best.Score / Math.Max(0.5, now), 0.5, 2);
        if (best.Profile is { } unit && w.TierWait > 0)
        {
            var left = game.EconomyOf(board.Team).Stockpile - buildingCost;
            var income = game.Income(board.Team);
            static double Rounds(int need, int have, int perRound) => Math.Max(0, need - have) / Math.Max(0.5, perRound);
            var rounds = Math.Max(Rounds(unit.Cost.Manpower, left.Manpower, income.Manpower),
                Math.Max(Rounds(unit.Cost.Fuel, left.Fuel, income.Fuel), Rounds(unit.Cost.Munitions, left.Munitions, income.Munitions)));
            score /= 1 + w.TierWait * rounds;
        }
        return score;
    }

    /// <summary>
    /// The spawn hex closest to a flag we do not hold, avoiding hexes the enemy can reach; Infantry prefer an empty
    /// transport of ours (it saves getting in), more so one they spawn into cheaper. A flag taker heads for valuable flags
    /// (a flag worth less counts as further away) and prefers the hex from which the most valuable flag is within its next
    /// round's moves (a Kubelwagen, or Infantry spawning into a transport, reaches far). A unit spawned next to a spawn
    /// point (an OKW Tier Building, a veteran Major) is Slowed for its first round: one move less.
    /// </summary>
    private HexCoord SpawnHex(BoardRead board, UnitProfile profile, IReadOnlySet<HexCoord> hexes)
    {
        var state = board.Game.State;
        var knowledge = MapKnowledge.For(state.Map);
        var targets = knowledge.Flags.Where(f => state.FlagAt(f) != board.Team).ToList();
        // A flag another of our flag takers reaches this round is taken care of: spread out over the others (the three
        // starting squads each take one of the flags near the Spawn Area in round 1).
        foreach (var own in board.Own.Where(u => TakesFlags(u.Profile) && !u.Has(UnitStatus.Retreating)).OrderBy(u => u.Id.Value))
        {
            var at = state.LocationOf(own);
            var claim = targets.Where(f => knowledge.DistanceToFlag(f, at) <= BoardRead.Moves(own.Profile))
                .OrderByDescending(board.FlagWorth).Select(f => (HexCoord?)f).FirstOrDefault(); // (0,0) is a real hex
            if (claim is { } claimed && targets.Count > 1)
                targets.Remove(claimed);
        }
        if (targets.Count == 0)
            targets = knowledge.Flags.ToList();
        var player = board.Game.Setup[board.Team].Player;
        var worth = targets.ToDictionary(f => f, board.FlagWorth);
        var best = worth.Values.DefaultIfEmpty(0).Max();
        var reaches = TakesFlags(profile) && best > 0 && w.SpawnReach != 0;
        var listed = Purchasing.IsFreeStartingUnit(board.Game, board.Team, profile) ? 0 : UnitValues.Of(profile.Cost);
        int Slowed(HexCoord hex) => profile.Type != UnitType.Emplacement && state.Map[hex].SpawnArea != board.Team ? 1 : 0;
        double Saving(HexCoord hex) => listed <= 0 ? 0 : listed - UnitValues.Of(Purchasing.PriceOf(board.Game, board.Team, profile, hex));
        double Reach(HexCoord hex, Unit? transport)
        {
            if (!reaches)
                return 0;
            var pace = board.OwnMoves(profile) + (transport is null ? 0 : BoardRead.Moves(transport)) - Slowed(hex);
            return targets.Max(f =>
            {
                var steps = knowledge.DistanceToFlag(f, hex);
                return worth[f] * (steps <= pace ? 1 : w.SpawnLater * Math.Pow(pace / (double)steps, 2));
            }) / best;
        }
        // Steps to the nearest flag worth taking; for a flag taker a flag worth a quarter as much counts as twice as far.
        double Steps(HexCoord hex) => reaches
            ? targets.Where(f => worth[f] > 0).Min(f => knowledge.DistanceToFlag(f, hex) * Math.Sqrt(best / worth[f]))
            : targets.Min(f => knowledge.DistanceToFlag(f, hex));
        // In round 1 a flag taker starts where it takes a flag no other of ours takes this round, the most valuable one
        // first: taking the flags near the Spawn Area in round 1 is almost always right (each may be in reach of a single
        // spawn hex only).
        var candidates = hexes.AsEnumerable();
        if (reaches && board.Game.Round <= 1)
        {
            var now = hexes.Select(h => (Hex: h, Worth: targets.Where(f => knowledge.DistanceToFlag(f, h) <= board.OwnMoves(profile))
                .Select(f => worth[f]).DefaultIfEmpty(0).Max())).Where(x => x.Worth > 0).ToList();
            if (now.Count > 0)
            {
                // ... or inside a transport it spawns into cheaper (SdKfz 250), which drives it there.
                candidates = now.Where(x => x.Worth >= now.Max(y => y.Worth) - 1e-9).Select(x => x.Hex)
                    .Concat(hexes.Where(h => Saving(h) > 0)).Distinct();
            }
        }
        return candidates
            .Select(h => (Hex: h, Transport: profile.Type == UnitType.Infantry ? Sandbox.OwnEmptyTransport(state, h, player) : null))
            .OrderBy(x => Steps(x.Hex) + Slowed(x.Hex) + 0.5 * board.DangerAt(x.Hex) + random.NextDouble() * 0.5
                - (x.Transport is not null ? 3 : 0) - w.SpawnReach * Reach(x.Hex, x.Transport) - w.SpawnDiscount * Saving(x.Hex))
            .First().Hex;
    }

    // ------------------------------------------------------------------------------------------------ upgrades

    /// <summary>What an upgrade is worth to this unit next round, in resource points.</summary>
    private double UpgradeGain(BoardRead board, Unit unit, UpgradeEffect effect)
    {
        var state = board.Game.State;
        var value = UnitValues.Of(unit);
        var stats = unit.Stats;
        var hex = state.LocationOf(unit);
        var danger = board.DangerAt(hex, unit.Type);
        var risk = Math.Min(1, danger / Math.Max(1, unit.Health));
        var gain = 0.0;
        var protection = 0.0;

        // New dice: only against enemies that can meet it next round (it moves, they move, then it fires), and less
        // where we already bring plenty against them.
        if (!effect.AddAttacks.IsEmpty)
            gain += board.OffenseGain(t => board.ReachOf(unit, t) * BoardRead.Capacity(effect.AddAttacks, t.Type), includeLikely: false);

        // Toughness where the enemy can hit it.
        if (effect.AddHealth > 0)
            protection += value * (risk - Math.Min(1, danger / (unit.Health + effect.AddHealth)));
        if (effect.AddDefenseDice > 0)
            protection += value * (risk - Math.Min(1, Math.Max(0, danger - Combat.BlockChance * effect.AddDefenseDice) / Math.Max(1, unit.Health)));
        if (Gains(effect, stats, UnitTraits.Camouflage) && !board.EnemySpotsCamoNear(hex))
            protection += 0.8 * value * risk;

        // Mobility when it is far from the fighting; range when targets sit just out of reach.
        var mobility = effect.AddSpeedDice - effect.AddSlow;
        if (mobility > 0)
        {
            gain += 0.12 * value * mobility * Math.Clamp((board.DistanceToAction(hex) - stats.Range) / 4.0, 0, 1);
            if (w.CapturerSpeed > 0)
                gain += w.CapturerSpeed * 0.15 * board.NewlyInReach(unit, mobility);
        }
        if (effect.AddRange > 0)
        {
            gain += 0.25 * board.Enemies
                .Where(e => e.Hex is { } at && at.DistanceTo(hex) > stats.Range && at.DistanceTo(hex) <= stats.Range + effect.AddRange + 1)
                .Sum(UnitValues.Of) / 4;
        }
        if (effect.AddSight > 0 && stats.Range > stats.Sight)
            gain += 0.05 * value * effect.AddSight;
        if (Gains(effect, stats, UnitTraits.SpotsCamo))
            gain += 0.4 * board.Enemies.Where(e => e.Stats.Has(UnitTraits.Camouflage)).Sum(UnitValues.Of) / 4;

        // Support abilities.
        if (Gains(effect, stats, UnitTraits.Reinforce))
        {
            gain += 0.3 + 0.5 * board.Own
                .Where(u => u.Type == UnitType.Infantry && u.Id != unit.Id && state.LocationOf(u).DistanceTo(hex) <= 2)
                .Sum(u => (u.Stats.MaxHealth - u.Health) * UnitValues.Of(u) / Math.Max(1, u.Stats.MaxHealth));
        }
        if (Gains(effect, stats, UnitTraits.HeSplash))
        {
            var he = stats.Attacks.Count(a => a.Type == DamageType.HighExplosive);
            var clustered = board.Enemies.Count(e => e.Hex is { } at && at.DistanceTo(hex) <= stats.Range + 2
                && board.Enemies.Any(o => o.Id != e.Id && o.Hex is { } other && other.DistanceTo(at) == 1));
            gain += 0.5 * he * clustered;
        }
        if (Gains(effect, stats, UnitTraits.SpawnPoint))
            gain += MapKnowledge.For(state.Map).DistanceToSpawn(unit.Team, hex) >= 4 ? 1.5 : 0.3;
        if (Gains(effect, stats, UnitTraits.RetreatPoint))
            gain += 0.3;

        // A badly hurt unit may not live to use it, less still where the enemy can reach it: what the upgrade adds (not
        // what protects it) counts by the unit's chance to last.
        var lasts = 1 - Math.Clamp(w.UpgradeRisk, 0, 1) * risk;
        return (gain * lasts + protection) * (0.4 + 0.6 * unit.Health / Math.Max(1.0, stats.MaxHealth));
    }

    private static bool Gains(UpgradeEffect effect, UnitStats stats, UnitTraits trait) =>
        (effect.AddTraits & trait) != 0 && !stats.Has(trait);
}

/// <summary>What the purchase planner reads off the board for one team, once per decision.</summary>
internal sealed class BoardRead
{
    /// <summary>A unit to deal with: an enemy on the board, or a vehicle the enemy could field soon (no hex).</summary>
    public sealed record Target(UnitType Type, double Value, int Health, HexCoord? Hex, int Moves);

    /// <summary>
    /// Hexes a unit can move in a round: its CP limit (less Slow) plus Speed Dice; weapon teams lose one to setting up,
    /// emplacements never move.
    /// </summary>
    public static int Moves(UnitType type, UnitStats stats, bool setsUp) =>
        type == UnitType.Emplacement ? 0 : Math.Max(0, stats.CpLimit + stats.SpeedDice - (setsUp ? 1 : 0));

    /// <summary>A unit on the board: its own round limit, so the Infantry Doctrine's 4 CP Infantry (CMD-6) move further.</summary>
    public static int Moves(Unit unit) =>
        unit.Type == UnitType.Emplacement ? 0 : Math.Max(0, CommandPoints.RoundLimit(unit) + unit.Stats.SpeedDice - (unit.RequiresSetUp ? 1 : 0));

    public static int Moves(UnitProfile profile) => Moves(profile.Type, profile.BaseStats, profile.RequiresSetUp);

    /// <summary>A unit we could buy: more moves while our commander raises its CP limit or gives it a Speed Die (CMD-6).</summary>
    public int OwnMoves(UnitProfile profile) =>
        Moves(profile) + (profile.Type == UnitType.Emplacement ? 0
            : Game.State.CommanderOf(Team)?.Active<StatChange>().Where(s => s.Effect.Units.Matches(profile))
                .Sum(s => s.Effect.Change.AddCp + s.Effect.Change.AddSpeedDice - s.Effect.Change.AddSlow) ?? 0);

    /// <summary>
    /// How sure a unit is to fire at a target next round: already in range (neither has to move), in range after its
    /// own move, only if both move towards each other, or further. Each counts by its weight.
    /// </summary>
    public double ReachFactor(int distance, int range, int ownMoves, int targetMoves) =>
        distance <= range ? _w.ReachNow
        : distance <= range + ownMoves ? _w.ReachOneMove
        : distance <= range + ownMoves + targetMoves ? _w.ReachBothMove
        : _w.ReachLater;

    private static readonly Dictionary<UnitType, UnitProfile> Probes = Enum.GetValues<UnitType>()
        .ToDictionary(t => t, t => new UnitProfile { Name = "probe", Type = t, BaseStats = new UnitStats { MaxHealth = 1, Range = 0 } });

    private readonly AiWeights _w;

    /// <summary>The weights this board was read with.</summary>
    public AiWeights Weights => _w;

    private readonly ResourceNeeds _needMine;
    private readonly ResourceNeeds _needTheirs;
    private readonly ThreatMap _danger;
    private readonly GameState _fresh;
    private readonly Dictionary<Target, double> _coverage = [];
    private readonly List<HexCoord> _spawns;

    public BoardRead(Game game, TeamId team, AiWeights w)
    {
        Game = game;
        Team = team;
        _w = w;
        var state = game.State;
        Own = state.Units.Where(u => u.Team == team).ToList();
        _spawns = state.Map.SpawnArea(team).ToList();
        Enemies = state.Units.Where(u => u.Team != team).ToList();
        EnemyDice = Enemies.SelectMany(e => e.Stats.Attacks).ToList();

        // Where the enemy can hit next round: its units with their CP back. Hexes it can hit only after moving count less.
        _fresh = state.Clone();
        foreach (var enemy in Enemies)
            _fresh.Put(CommandPoints.Refresh(enemy).With(UnitStatus.Pinned, false));
        _danger = ThreatMap.Against(_fresh, team, afterMoving: w.ReachOneMove, moversPerTurn: w.ThreatMovers);

        Targets = Enemies.Where(e => e.Hex is not null)
            .Select(e => new Target(e.Type, UnitValues.Alive(e, w.HealthShare), Math.Max(1, e.Health), e.Hex, Moves(e)))
            .ToList();
        Likely = LikelyArrivals(game, game.Other(team), w).ToList();
        foreach (var target in Targets.Concat(Likely))
            _coverage[target] = Own.Where(u => !u.Has(UnitStatus.Retreating)).Sum(u => ReachOf(u, target) * Capacity(u.Stats.Attacks, target.Type));

        var flags = MapKnowledge.For(state.Map).Flags;
        var capturers = Own.Count(u => !u.Profile.IsWeaponTeam && Evaluator.CouldCapture(u, game.Round));
        _needMine = ResourceNeeds.Of(game, team, w);
        _needTheirs = ResourceNeeds.Of(game, game.Other(team), w);
        Prices = ResourcePrices.Of(game, team, w);
        var notHeld = flags.Count(f => state.FlagAt(f) != team);
        CaptureNeed = Math.Clamp((double)notHeld / (capturers + 1) / 2, 0, 1);

        var mobile = Enemies.Where(e => e.Type.CanMove()).ToList();
        EnemyInfantryShare = mobile.Count == 0 ? 0.75 : mobile.Count(e => e.Type == UnitType.Infantry) / (double)mobile.Count;
        var leader = game.Setup.Teams.Max(t => game.VictoryPoints(t.Team));
        GameProgress = Math.Clamp((leader - game.VictoryTarget / 2.0) / (game.VictoryTarget / 2.0), 0, 1);
        var player = game.Setup[team].Player;
        HasEmptyTransportInSpawn = _spawns.Any(h => Sandbox.OwnEmptyTransport(state, h, player) is not null);
    }

    public Game Game { get; }
    public TeamId Team { get; }
    public List<Unit> Own { get; }
    public List<Unit> Enemies { get; }
    public List<AttackDie> EnemyDice { get; }
    public List<Target> Targets { get; }

    /// <summary>Vehicles the enemy has unlocked (or nearly) but not fielded, weighted down because they are not here yet.</summary>
    public List<Target> Likely { get; }

    /// <summary>0..1: how much the team needs more units to take flags.</summary>
    public double CaptureNeed { get; }

    /// <summary>Share of the enemy's mobile units that are Infantry (what machine guns and wire stop).</summary>
    public double EnemyInfantryShare { get; }

    /// <summary>0 early on, rising to 1 as a team nears the VP target.</summary>
    public double GameProgress { get; }

    /// <summary>One of our transports in the Spawn Area is empty (new Infantry can spawn into it).</summary>
    public bool HasEmptyTransportInSpawn { get; }

    /// <summary>Unprotected damage the enemy could put on a unit of this type standing on this hex next round.</summary>
    public double DangerAt(HexCoord hex, UnitType type = UnitType.Infantry) =>
        _danger.DangerTo(_fresh, new Unit { Id = new UnitId(-1), Owner = default, Team = Team, Profile = Probes[type], Stats = Probes[type].BaseStats, Health = 1, Hex = hex });

    /// <summary>
    /// Unprotected damage enemy units could put on a unit of this type on this hex within two rounds (two rounds of
    /// moving, then their range), for things that can never move away.
    /// </summary>
    public double LaterDangerAt(HexCoord hex, UnitType type) =>
        Enemies.Where(e => e.Hex is { } at && at.DistanceTo(hex) <= e.Stats.Range + 2 * Moves(e) && Combat.CanAttack(e) | e.RequiresSetUp)
            .Sum(e => Capacity(e.Stats.Attacks, type));

    /// <summary>Expected damage of these dice against an unprotected target of this type.</summary>
    public static double Capacity(IEnumerable<AttackDie> dice, UnitType target) => dice.Sum(d => UnitValues.DieAgainst(d.Type, target));

    /// <summary>How much this unit's dice count against the target, by how soon they can meet.</summary>
    public double ReachOf(Unit unit, Target target) =>
        target.Hex is { } at
            ? ReachFactor(Game.State.LocationOf(unit).DistanceTo(at), unit.Stats.Range, Moves(unit), target.Moves)
            : _w.ReachBothMove;

    /// <summary>The same for an emplacement built on <paramref name="hex"/> (it never moves).</summary>
    public double ReachFrom(HexCoord hex, UnitProfile profile, Target target) =>
        target.Hex is { } at ? ReachFactor(hex.DistanceTo(at), profile.BaseStats.Range, 0, target.Moves) : _w.ReachBothMove;

    /// <summary>The same for a unit we could buy, measured from our nearest spawn hex.</summary>
    public double ReachFromSpawn(UnitProfile profile, Target target)
    {
        if (target.Hex is not { } at || _spawns.Count == 0)
            return _w.ReachBothMove;
        return ReachFactor(_spawns.Min(h => h.DistanceTo(at)), profile.BaseStats.Range, OwnMoves(profile), target.Moves);
    }

    /// <summary>
    /// Extra enemy value we could deal with if we had these dice: each target counts with diminishing returns on the
    /// damage we can already bring against it (1 - e^(-damage/health)).
    /// </summary>
    public double OffenseGain(Func<Target, double> added, bool includeLikely)
    {
        var gain = 0.0;
        foreach (var target in includeLikely ? Targets.Concat(Likely) : Targets)
        {
            var extra = added(target);
            if (extra <= 0)
                continue;
            var have = _coverage[target];
            gain += target.Value * (Math.Exp(-have / target.Health) - Math.Exp(-(have + extra) / target.Health));
        }
        return gain;
    }

    /// <summary>How much we need each resource (multipliers on its income value).</summary>
    public ResourceNeeds Needs => _needMine;

    /// <summary>What spending each resource costs us now: less for one we have piled up.</summary>
    public ResourcePrices Prices { get; }

    /// <summary>What taking the flag is worth to us: its income at our needs, and for an enemy flag what losing it costs them.</summary>
    public double FlagWorth(HexCoord flag)
    {
        var income = Game.State.Map[flag].ControlPoint!.Income;
        return _needMine.ValueOf(income, _w)
            + (Game.State.FlagAt(flag) is { } owner && owner != Team ? _w.PressureDenial * _needTheirs.ValueOf(income, _w) : 0);
    }

    /// <summary>
    /// The most valuable flag we do not hold that <paramref name="extra"/> more moves a round would bring within one
    /// round's reach of this unit (or of the flag taker riding in it); 0 if it takes no flags.
    /// </summary>
    public double NewlyInReach(Unit unit, int extra)
    {
        var state = Game.State;
        var taker = Evaluator.CouldCapture(unit, Game.Round) ? unit
            : unit.Stats.Has(UnitTraits.Transport) && state.PassengerOf(unit.Id) is { } passenger && Evaluator.CouldCapture(passenger, Game.Round) ? passenger
            : null;
        if (taker is null || extra <= 0)
            return 0;
        var knowledge = MapKnowledge.For(state.Map);
        var at = state.LocationOf(unit);
        var pace = Evaluator.Pace(state, taker);
        return knowledge.Flags
            .Where(f => state.FlagAt(f) != Team && knowledge.DistanceToFlag(f, at) is var steps && steps > pace && steps <= pace + extra)
            .Select(FlagWorth)
            .DefaultIfEmpty(0)
            .Max();
    }

    /// <summary>
    /// 0..1: the share of the enemy's attack dice on units with less range than <paramref name="range"/>, which cannot
    /// fire back from where a unit of that range fires (<paramref name="unknown"/> when the enemy has no dice on the board).
    /// </summary>
    public double OutrangedShare(int range, double unknown)
    {
        var dice = Enemies.Sum(e => e.Stats.Attacks.Length);
        return dice == 0 ? unknown : Enemies.Where(e => e.Stats.Range < range).Sum(e => e.Stats.Attacks.Length) / (double)dice;
    }

    /// <summary>
    /// Our fire that needs a spotter: each unit's dice (against Infantry) times the share of its range beyond its own
    /// sight. A mortar (range 5, sight 2) brings most of its die; Infantry seeing as far as they shoot bring nothing.
    /// </summary>
    public double BlindFire =>
        Own.Where(u => !u.Has(UnitStatus.Retreating) && u.Stats.Range > u.Stats.Sight)
            .Sum(u => Capacity(u.Stats.Attacks, UnitType.Infantry) * (u.Stats.Range - u.Stats.Sight) / u.Stats.Range);

    /// <summary>
    /// 0..1: how much less the enemy can hurt a unit of this type than Infantry: its expected damage against the type
    /// from the units on the board plus the best unit it could buy by next round (unlocked, or one tier up with the
    /// resources for both; affordable with its stockpile and income), over the same against Infantry. 1 for a tank while the enemy
    /// has no anti-tank weapon and cannot afford one; 0 for Infantry, and once the enemy can answer the type.
    /// </summary>
    public double Unanswered(UnitType type)
    {
        var baseline = EnemyFireAgainst(UnitType.Infantry);
        return type == UnitType.Infantry || baseline <= 0 ? 0 : Math.Clamp(1 - EnemyFireAgainst(type) / baseline, 0, 1);
    }

    private readonly Dictionary<UnitType, double> _enemyFire = [];

    private double EnemyFireAgainst(UnitType type)
    {
        if (_enemyFire.TryGetValue(type, out var known))
            return known;
        double Fire(IEnumerable<AttackDie> dice) => dice.Sum(d => UnitValues.DieAgainst(d.Type, type));
        var enemy = Game.Other(Team);
        var economy = Game.EconomyOf(enemy);
        var budget = economy.Stockpile + Game.Income(enemy);
        var faction = Game.Setup[enemy].Faction;
        var answer = faction.Units
            .Where(p => PurchasePlanner.WithinReach(faction, economy.Tier, budget, p, PurchasePlanner.HasTruck(Game.State, enemy))
                && Purchasing.WithinLimits(Game, enemy, p) && PurchasePlanner.Affordable(budget, p.Cost))
            .Select(p => Fire(p.BaseStats.Attacks))
            .DefaultIfEmpty(0)
            .Max();
        return _enemyFire[type] = Enemies.Where(e => !e.Has(UnitStatus.Retreating)).Sum(e => Fire(e.Stats.Attacks)) + answer;
    }

    /// <summary>0..1: how much of the enemy army can spot camouflage (each Spots-Camo unit counts a third).</summary>
    public double EnemySpotterShare => Math.Min(1, Enemies.Count(e => e.Stats.Has(UnitTraits.SpotsCamo)) / 3.0);

    public bool EnemySpotsCamoNear(HexCoord hex) =>
        Enemies.Any(e => e.Stats.Has(UnitTraits.SpotsCamo) && Game.State.LocationOf(e).DistanceTo(hex) <= 5);

    /// <summary>Steps to the nearest enemy or flag we do not hold.</summary>
    public double DistanceToAction(HexCoord hex)
    {
        var points = Enemies.Where(e => e.Hex is not null).Select(e => e.Hex!.Value)
            .Concat(MapKnowledge.For(Game.State.Map).Flags.Where(f => Game.State.FlagAt(f) != Team));
        return points.Select(p => p.DistanceTo(hex)).DefaultIfEmpty(0).Min();
    }

    private static IEnumerable<Target> LikelyArrivals(Game game, TeamId enemy, AiWeights w)
    {
        var economy = game.EconomyOf(enemy);
        var faction = game.Setup[enemy].Faction;
        foreach (var type in new[] { UnitType.LightVehicle, UnitType.HeavyVehicle })
        {
            if (game.State.Units.Any(u => u.Team == enemy && u.Type == type))
                continue; // already on the board, counted for real
            // Within reach: unlocked, or one tier away with the resources for the building and the vehicle.
            var truck = PurchasePlanner.HasTruck(game.State, enemy);
            var soon = faction.Units.Where(p => p.Type == type && PurchasePlanner.WithinReach(faction, economy.Tier, economy.Stockpile, p, truck)).ToList();
            if (soon.Count == 0)
                continue;
            var typical = soon.MinBy(p => p.Tier)!;
            yield return new Target(type, w.FutureThreat * UnitValues.Of(typical), typical.BaseStats.MaxHealth, null, Moves(typical));
        }
    }
}
