using CohBoardGame.Model.Content;

namespace CohBoardGame.Ai;

/// <summary>
/// OKW Tier Buildings (FAC-4): a building is an emplacement made by converting one of the team's supply trucks on the
/// truck's hex, and units of its tier may then spawn next to it (Slowed for their first round). If it is destroyed its
/// tier stays unlocked and another truck may rebuild it. What the AI needs to decide which truck, where and when: the
/// buildings a truck could become, the trucks that can be converted, how good a hex is for a building, and where a
/// passenger forced out of a converted truck goes.
/// </summary>
internal static class TierBuildings
{
    /// <summary>Whether the faction builds its tiers by converting supply trucks (OKW).</summary>
    public static bool ByTruck(Faction faction) => faction.Buildings.Any(b => b.Emplacement is not null);

    /// <summary>What a truck could become now: the next tier (if it is an emplacement), then destroyed buildings to rebuild.</summary>
    public static IEnumerable<TierBuilding> Buildable(Game game, TeamId team)
    {
        if (Purchasing.NextBuilding(game, team) is { Emplacement: not null } next)
            yield return next;
        foreach (var lost in Purchasing.RebuildableBuildings(game, team))
            yield return lost;
    }

    /// <summary>The team's trucks that can be converted now: on the map, holding their hex alone, with no Assault on it.</summary>
    public static IEnumerable<Unit> Trucks(GameState state, TeamId team) =>
        state.Units.Where(u => u.Team == team && u.Stats.Has(UnitTraits.ConvertsIntoTierBuilding) && u.Hex is { } hex
            && !u.Has(UnitStatus.Assaulting) && state.HolderAt(hex)?.Id == u.Id && state.AssaulterAt(hex) is null);

    /// <summary>
    /// How good <paramref name="hex"/> is for the building's emplacement, in purchase-score points: its guns (the Schwerer
    /// Panzer HQ's AP) against the enemy within reach, a flag under it (held while it stands: nobody else can stand there),
    /// the steps the units of its tier save by spawning next to it (<see cref="StepsSaved"/>, only as long as it stands),
    /// less the risk of losing it (it never moves, so what can hit it next round and half of what can get there the round
    /// after count, and a loss costs the truck, the building and a VP for the enemy) and less a Spawn Area hex it would
    /// take from new units.
    /// </summary>
    public static double SiteValue(BoardRead board, AiWeights w, UnitProfile emplacement, HexCoord hex)
    {
        var stats = emplacement.BaseStats;
        var value = UnitValues.Of(emplacement);
        var danger = board.DangerAt(hex, UnitType.Emplacement) + 0.5 * board.LaterDangerAt(hex, UnitType.Emplacement);
        var risk = Math.Min(1, danger / Math.Max(1, stats.MaxHealth));
        var score = -w.EmplacementRisk * risk * (value + w.VictoryPoint * w.KillBonus) / value;
        if (!stats.Attacks.IsEmpty)
        {
            var gain = board.OffenseGain(t => board.ReachFrom(hex, emplacement, t) * BoardRead.Capacity(stats.Attacks, t.Type), includeLikely: true);
            score += w.PowerPerCost * gain * (1 - Math.Min(1, w.EmplacementFragility) * risk) / value;
        }
        var tile = board.Game.State.Map[hex];
        if (tile.ControlPoint is not null)
            score += w.EmplacementOnFlag * board.FlagWorth(hex) / 3;
        if (tile.SpawnArea == board.Team)
            score -= w.TierSpawnBlock;
        return score + w.TierForward * Math.Min(4, StepsSaved(board, hex)) * (1 - risk);
    }

    /// <summary>
    /// Steps units save on their way to the flags we do not hold (all flags if we hold every one) by spawning next to
    /// <paramref name="hex"/> rather than in the Spawn Area, one less for their Slowed first round; averaged by what each
    /// flag is worth to us.
    /// </summary>
    public static double StepsSaved(BoardRead board, HexCoord hex)
    {
        var state = board.Game.State;
        var knowledge = MapKnowledge.For(state.Map);
        var spawns = state.Map.SpawnArea(board.Team).ToList();
        if (spawns.Count == 0)
            return 0;
        var flags = knowledge.Flags.Where(f => state.FlagAt(f) != board.Team).ToList();
        if (flags.Count == 0)
            flags = knowledge.Flags.ToList();
        double saved = 0, total = 0;
        foreach (var flag in flags)
        {
            var worth = Math.Max(0.1, board.FlagWorth(flag));
            var fromSpawn = spawns.Min(s => knowledge.DistanceToFlag(flag, s));
            saved += worth * Math.Max(0, fromSpawn - knowledge.DistanceToFlag(flag, hex) - 1);
            total += worth;
        }
        return total <= 0 ? 0 : saved / total;
    }

    /// <summary>The best site the truck could drive to in a round (its CP back), or its own hex.</summary>
    public static double BestSiteWithin(BoardRead board, AiWeights w, UnitProfile emplacement, Unit truck)
    {
        var state = board.Game.State;
        var here = SiteValue(board, w, emplacement, truck.Hex!.Value);
        var moves = Movement.RangeOf(state, CommandPoints.Refresh(truck).With(UnitStatus.Pinned, false));
        return moves.Destinations.Keys.Select(h => SiteValue(board, w, emplacement, h)).Append(here).Max();
    }

    /// <summary>
    /// Where a passenger goes when its truck is converted (it retreats, TRN-7): the hex least in danger, then the one
    /// nearest the truck; null if it has nowhere to go (the truck cannot be converted then).
    /// </summary>
    public static HexCoord? UnloadHex(BoardRead board, Unit passenger, HexCoord truck)
    {
        var options = Purchasing.UnloadHexes(board.Game.State, passenger);
        return options.Count == 0
            ? null
            : options.OrderBy(h => board.DangerAt(h)).ThenBy(h => h.DistanceTo(truck)).ThenBy(h => h.Q).ThenBy(h => h.R).First();
    }
}

/// <summary>
/// For the Maneuver Phase: how good each hex is for the Tier Building the team can pay for at the coming Supply Phase
/// (<see cref="TierBuildings.SiteValue"/>, worked out once per hex and turn), so the evaluator can drive a supply truck
/// to a good site before it is converted.
/// </summary>
internal sealed class TierSitePlan
{
    private readonly BoardRead _board;
    private readonly AiWeights _w;
    private readonly Dictionary<HexCoord, double> _sites = [];

    private TierSitePlan(BoardRead board, AiWeights w, UnitProfile emplacement)
    {
        _board = board;
        _w = w;
        Emplacement = emplacement;
    }

    /// <summary>The emplacement the next building would be.</summary>
    public UnitProfile Emplacement { get; }

    /// <summary>
    /// The plan for a team that converts trucks into its Tier Buildings, has a truck, and can pay for one at the coming
    /// Supply Phase (its stockpile plus this round's income); null otherwise.
    /// </summary>
    public static TierSitePlan? For(Game game, TeamId team, AiWeights w)
    {
        if (!TierBuildings.ByTruck(game.Setup[team].Faction) || !TierBuildings.Trucks(game.State, team).Any())
            return null;
        var coming = game.EconomyOf(team).Stockpile + game.Income(team);
        var building = TierBuildings.Buildable(game, team).FirstOrDefault(b =>
            coming.Manpower >= b.Cost.Manpower && coming.Fuel >= b.Cost.Fuel && coming.Munitions >= b.Cost.Munitions);
        return building?.Emplacement is { } emplacement ? new TierSitePlan(new BoardRead(game, team, w), w, emplacement) : null;
    }

    /// <summary>The site value of the hex.</summary>
    public double At(HexCoord hex)
    {
        if (!_sites.TryGetValue(hex, out var value))
            _sites[hex] = value = TierBuildings.SiteValue(_board, _w, Emplacement, hex);
        return value;
    }

    /// <summary>The best site among the team's trucks; a loaded one counts less, as its passenger would have to get out.</summary>
    public double Best(GameState state, TeamId team) =>
        TierBuildings.Trucks(state, team)
            .Select(t => At(t.Hex!.Value) - (state.PassengerOf(t.Id) is null ? 0 : _w.TierUnload / Math.Max(0.1, _w.TierSite)))
            .DefaultIfEmpty(0)
            .Max();
}
