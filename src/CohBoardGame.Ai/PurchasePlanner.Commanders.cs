using CohBoardGame.Model.Content;

namespace CohBoardGame.Ai;

/// <summary>
/// Commanders at the purchase step, valued by what their tiers' effects do, never by which commander it is
/// (docs/RULES.md CMD-1 to CMD-5):
/// <list type="bullet">
/// <item>Picking one from the team's hand (with no hand: the universal commanders), once the team has the XP for a first
/// tier: the commander whose tiers are worth most to the army on the board and the units the faction can still buy, per
/// XP, later tiers counting less.</item>
/// <item>Unlocking the next tier: each effect valued by its type (<see cref="TierValue"/>), per XP, against XP upgrades
/// (an XP upgrade worth less per XP waits while the team saves for the tier). Table-only tiers are worth nothing to the
/// computer: it cannot apply them.</item>
/// <item>Placing a tier's free unit right away (it costs nothing, and the rest of the purchases see it).</item>
/// <item>Supply Phase abilities: Elite Vehicles, paid healing and repair, resource exchanges and purchase discounts, each
/// by what it gains against what it costs; XP trades once every tier is unlocked.</item>
/// <item>Maneuver Phase abilities used at the start of the phase (strikes, recon, group moves, round buffs):
/// <see cref="OpeningAbility"/>.</item>
/// </list>
/// </summary>
public sealed partial class PurchasePlanner
{
    private static readonly UpgradeEffect DefenseDie = new() { Name = "commander defense die", AddDefenseDice = 1 };
    private static readonly UpgradeEffect SpeedDie = new() { Name = "a free move", AddSpeedDice = 1 };

    /// <summary>Picking a commander or placing a free unit, before any purchase (neither is a purchase turn).</summary>
    private GameAction? CommanderFirst(BoardRead board)
    {
        var game = board.Game;
        var team = board.Team;
        if (game.State.CommanderOf(team) is not { } commander)
        {
            var candidates = Candidates(game, team);
            if (candidates.Count == 0)
                return null;
            var cheapest = candidates.Min(c => c.Tier(1).Cost);
            return game.EconomyOf(team).Experience >= cheapest ? new ChooseCommander(team, PickCommander(board).Name) : null;
        }
        foreach (var tier in CommanderRules.DueFreeUnits(game, team).Select(d => d.Tier).Distinct().Order())
        {
            if (FreeUnit(board, tier) is { } spawn)
                return spawn;
        }
        return null;
    }

    /// <summary>The commanders the team may pick: its hand, or (with none, as before hands) the universal ones.</summary>
    private static IReadOnlyList<Commander> Candidates(Game game, TeamId team) =>
        game.State.HandOf(team) is { } hand ? hand.Cards : Commanders.Universal;

    /// <summary>The commander of the team's hand (or the universal ones) whose tiers are worth most to this army.</summary>
    public Commander PickCommander(Game game, TeamId team)
    {
        w = _weights.ForGame(game);
        return PickCommander(new BoardRead(game, team, w));
    }

    /// <summary>What each commander the team may pick is worth to it (for the arena's reports and tests).</summary>
    public IReadOnlyList<(Commander Commander, double Worth)> CommanderWorths(Game game, TeamId team)
    {
        w = _weights.ForGame(game);
        var board = new BoardRead(game, team, w);
        var enemy = EnemyMix(board);
        return [.. Candidates(game, team).Select(c => (c, CommanderWorth(board, c, enemy, null)))];
    }

    private Commander PickCommander(BoardRead board)
    {
        var candidates = Candidates(board.Game, board.Team);
        var enemy = EnemyMix(board);
        var best = candidates[0];
        var bestWorth = CommanderWorth(board, best, enemy, null);
        foreach (var other in candidates.Skip(1))
        {
            var worth = CommanderWorth(board, other, enemy, null);
            if (worth > bestWorth)
                (best, bestWorth) = (other, worth);
        }
        return best;
    }

    /// <summary>
    /// What a commander is worth to the team over the rest of the game, judged against what the team can expect
    /// (<see cref="GameProjection"/>: the map's income, the rounds left, the army it buys). Each tier in order, from the
    /// round it is expected to unlock (its XP gathered at <see cref="GameProjection.XpPerRound"/> a round, its Tier
    /// Building up <see cref="AiWeights.RoundsPerBuilding"/> rounds a building later): its one-off effects once and its
    /// lasting ones each round left, everything a round ahead counting <see cref="AiWeights.CommanderDiscount"/> as much,
    /// less what its XP would buy as XP upgrades instead (<see cref="AiWeights.CommanderXpCost"/>). Tiers unlock in
    /// order, so the worth is the best total of the first tiers: a poor tier counts against a good one behind it.
    /// </summary>
    private double CommanderWorth(BoardRead board, Commander commander, IReadOnlyDictionary<UnitType, double>? enemy, List<string>? detail)
    {
        var projection = GameProjection.Of(board.Game, board.Team, w, commander.Units);
        var at = 0.0;
        var xp = 0;
        var total = 0.0;
        var best = 0.0;
        foreach (var tier in commander.Tiers)
        {
            xp += tier.Cost;
            var xpRounds = Math.Max(0, xp - projection.Experience) / projection.XpPerRound;
            var buildRounds = Math.Max(0, tier.RequiresBuilding - projection.BuildingTier) * w.RoundsPerBuilding;
            at = Math.Max(at, Math.Max(xpRounds, buildRounds));
            var rounds = projection.RoundsLeft - at;
            if (rounds <= 0)
                break;
            var (once, perRound) = tier.Support == SupportLevel.TableOnly ? (0.0, 0.0) : PickValue(board, commander, tier, projection, at, enemy);
            var net = Math.Pow(w.CommanderDiscount, at) * (once + perRound * RoundsWorth(rounds)) - tier.Cost * UnitValues.ExperienceWorth * w.CommanderXpCost;
            total += net;
            best = Math.Max(best, total);
            detail?.Add(FormattableString.Invariant($"tier {tier.Number} {tier.Name}: from round +{at:0.0}, {rounds:0.0} rounds, once {once:0.0}, a round {perRound:0.00}, net {net:+0.0;-0.0}"));
        }
        return best;
    }

    /// <summary>How a commander's worth adds up, tier by tier (for the arena's reports and tests).</summary>
    public string CommanderWorthDetail(Game game, TeamId team, Commander commander)
    {
        w = _weights.ForGame(game);
        var lines = new List<string>();
        var board = new BoardRead(game, team, w);
        var enemy = EnemyMix(board);
        var worth = CommanderWorth(board, commander, enemy, lines);
        var mix = string.Join(", ", enemy.OrderByDescending(p => p.Value).Select(p => FormattableString.Invariant($"{p.Key} {p.Value:P0}")));
        return $"{commander.Name}: {worth:0.0} (enemy army: {mix})\n  " + string.Join("\n  ", lines);
    }

    /// <summary>
    /// The make-up of the army the enemy is expected to field (<see cref="GameProjection"/> for its side): its faction's
    /// units and its commander's, the one it picked or, before its pick, the card of its hand it would most likely take
    /// (judged as this AI would judge its own, without the enemy). Hands are open (CMD-1).
    /// </summary>
    private IReadOnlyDictionary<UnitType, double> EnemyMix(BoardRead board)
    {
        var game = board.Game;
        var enemy = game.Setup.Teams.First(t => t.Team != board.Team).Team;
        var commander = game.State.CommanderOf(enemy)?.Commander;
        if (commander is null && game.State.HandOf(enemy) is { Cards.Length: > 0 } hand)
        {
            var theirs = new BoardRead(game, enemy, w);
            commander = hand.Cards.MaxBy(c => CommanderWorth(theirs, c, null, null));
        }
        return GameProjection.Of(game, enemy, w, commander?.Units).Mix;
    }

    /// <summary>Rounds of a lasting effect, each a round later counting <see cref="AiWeights.CommanderDiscount"/> as much.</summary>
    private double RoundsWorth(double rounds) =>
        w.CommanderDiscount >= 1 ? rounds : (1 - Math.Pow(w.CommanderDiscount, rounds)) / (1 - w.CommanderDiscount);

    /// <summary>
    /// Picking: a tier's effects by type against the projection, as a one-off worth and a worth per round. Units in play
    /// count as they are; units still to come (<see cref="GameProjection.ToCome"/>, so few tanks on a map with little Fuel)
    /// by <see cref="ProfileShare"/>, <see cref="AiWeights.CommanderArmy"/> as much. A free unit is worth more when its
    /// price is in resources the team is short of, and access to a unit less (<see cref="AiWeights.ScarcityPremium"/>); a
    /// paid ability, or a new upgrade bought with Munitions, only as often as the Munitions left after the army's own
    /// upgrades pay for it. Units and added dice that match the enemy's expected army (<paramref name="enemy"/>: AP against
    /// a tank army) count more, poor matches less (<see cref="GameProjection.Matchup(UnitProfile, IReadOnlyDictionary{UnitType, double})"/>
    /// to the power <see cref="AiWeights.CounterWeight"/>).
    /// </summary>
    private (double Once, double PerRound) PickValue(BoardRead board, Commander commander, CommanderTier tier, GameProjection p, double at,
        IReadOnlyDictionary<UnitType, double>? enemy)
    {
        // Everything here is in resource points (a unit's price, shares of it), so no term can outgrow the others with
        // the trained weights of the in-game evaluator.
        double Counter(UnitProfile unit) => enemy is null ? 1 : Math.Pow(GameProjection.Matchup(unit, enemy), w.CounterWeight);
        double Share(UnitProfile unit, UpgradeEffect e) => ProfileShare(unit, e, enemy);
        var state = board.Game.State;
        var own = board.Own.Where(u => !u.Has(UnitStatus.Retreating)).ToList();
        // Units of a kind: those in play now, and those to come (CommanderArmy as much).
        double Army(UnitFilter units, Func<UnitProfile, double> each, bool newOnly = false) =>
            (newOnly ? 0 : own.Where(units.Matches).Sum(u => each(u.Profile)))
            + w.CommanderArmy * p.ToCome.Where(c => units.Matches(c.Key)).Sum(c => c.Value * each(c.Key));
        double Premium(ResourceAmounts cost) => Math.Pow(p.ScarcityOf(cost), w.ScarcityPremium);
        var once = 0.0;
        var perRound = 0.0;
        foreach (var effect in tier.Effects)
        {
            switch (effect)
            {
                case StatChange change:
                    perRound += w.CommanderStatValue * Army(change.Units, x => Share(x, change.Change), change.NewOnly);
                    break;
                case FreeUpgrade free:
                    perRound += w.CommanderStatValue * Army(free.Units, x => Granted(x, free).Sum(e => Share(x, e)), free.NewOnly);
                    break;
                case ExtraUpgrade extra:
                {
                    // Bought with Munitions: only as many as the Munitions left after the army's own upgrades pay for.
                    var takers = Army(extra.Units, _ => 1);
                    var paid = extra.Upgrade.Kind == UpgradeKind.Munitions && extra.Upgrade.Cost > 0
                        ? Math.Min(1, p.MunitionsSlack * p.RoundsLeft / Math.Max(1, takers * extra.Upgrade.Cost))
                        : 1;
                    once += paid * w.CommanderUpgradeValue * Army(extra.Units, x => extra.Upgrade.Options.Max(o => Share(x, o)));
                    break;
                }
                case UpgradeChange change:
                    once += w.CommanderUpgradeValue * Army(change.Units, x => (change.Slot < x.Upgrades.Length ? -change.CostDelta * UpgradeCostWorth(board, x, change.Slot) : 0)
                        + (change.Adds is { } adds ? Share(x, adds) : 0));
                    break;
                case PriceChange price:
                    once += w.CommanderPriceValue * (price.BuildingTier is { } cheaper
                        ? (p.BuildingTier < cheaper ? -UnitValues.Of(price.Delta) : 0)
                        : -UnitValues.Of(price.Delta) * p.ToCome.Where(c => price.Units?.Matches(c.Key) == true).Sum(c => c.Value));
                    break;
                case SituationalDefense defense:
                {
                    var dice = new UpgradeEffect { Name = "situational defense", AddDefenseDice = defense.Dice };
                    perRound += w.CommanderDefenseValue * (own.Where(defense.Units.Matches)
                            .Sum(u => Share(u.Profile, dice) * (InSituation(state, u, defense.When) ? 1 : w.SituationShare))
                        + w.SituationShare * w.CommanderArmy * p.ToCome.Where(c => defense.Units.Matches(c.Key)).Sum(c => c.Value * Share(c.Key, dice)));
                    break;
                }
                case Production production:
                    perRound += w.ProductionValue * w.ProductionShare * PickProduction(board, production.Units, p);
                    break;
                case UnitAccess access:
                    once += w.CommanderUnitAccess * access.Units.Where(u => u.TableOnlyRule.Length == 0)
                        .Select(u => UnitValues.Of(u) * Counter(u) / Premium(u.Cost)).DefaultIfEmpty(0).Max();
                    break;
                case FreeUnit free:
                {
                    // Its building may be up by the time the tier unlocks.
                    var building = Math.Min(3, p.BuildingTier + (int)(at / Math.Max(0.5, w.RoundsPerBuilding)));
                    var best = 0.0;
                    foreach (var profile in board.Game.Setup[board.Team].Faction.Units.Concat(commander.Units).Distinct())
                    {
                        if (free.Units.Matches(profile) && Purchasing.WithinLimits(board.Game, board.Team, profile)
                            && profile.Tier <= Math.Max(building, tier.RequiresBuilding))
                        {
                            best = Math.Max(best, FreeProfileWorth(profile, free) * Premium(profile.Cost) * Counter(profile));
                        }
                    }
                    once += w.FreeUnitValue * best * (free.Recurring ? w.RecurringFreeUnit : 1);
                    break;
                }
                case SpawnOption spawn:
                    once += w.CommanderSpawnValue * board.Game.Setup[board.Team].Faction.Units.Concat(commander.Units)
                        .Where(spawn.Units.Matches).Select(u => UnitValues.Of(u) * Counter(u)).DefaultIfEmpty(0).Max();
                    break;
                case Ability ability:
                {
                    var munitions = ability.Cost.Resources.Munitions;
                    perRound += PickAbility(board, ability, p, enemy, Army) * (munitions > 0 ? Math.Min(1, p.MunitionsSlack / munitions) : 1);
                    break;
                }
                case Special { Rule: SpecialRule.EliteVehicle }:
                    perRound += w.EliteSwap * Army(UnitFilter.Vehicles, x => x.BaseStats.SpeedDice > 0
                        ? Math.Max(0, Share(x, DefenseDie) - w.EliteMobilityLoss * Share(x, new UpgradeEffect { Name = "speed", AddSpeedDice = x.BaseStats.SpeedDice }))
                        : 0);
                    break;
                case Special { Rule: SpecialRule.PantherAdvance }:
                    // The Panther and the infantry next to it move a hex each round.
                    perRound += w.AdvanceValue * (p.Army.GetValueOrDefault(Commanders.CommandPanther) > 0 ? 1 : w.CommanderLater)
                        * Math.Max(0, 2 * Share(Commanders.CommandPanther, SpeedDie) - UnitValues.MunitionsWorth * CommanderRules.AdvanceCost);
                    break;
            }
        }
        return (once, perRound);
    }

    /// <summary>
    /// Picking: a paid ability's worth a round in resource points, by its kind: what it gives the units it reaches (in
    /// play and to come), less what a use costs; a strike by its dice against the enemy's expected army.
    /// </summary>
    private double PickAbility(BoardRead board, Ability ability, GameProjection p, IReadOnlyDictionary<UnitType, double>? enemy,
        Func<UnitFilter, Func<UnitProfile, double>, bool, double> army)
    {
        var units = ability.Units ?? new UnitFilter("units");
        var cost = ability.Cost.Cp * w.AbilityCpWorth + UnitValues.Of(ability.Cost.Resources) + ability.Cost.Health * w.AbilityHealthWorth;
        double Scarce(ResourceAmounts r) => r.Manpower * Math.Pow(p.Scarcity.Manpower, w.ScarcityPremium)
            + UnitValues.FuelWorth * r.Fuel * Math.Pow(p.Scarcity.Fuel, w.ScarcityPremium)
            + UnitValues.MunitionsWorth * r.Munitions * Math.Pow(p.Scarcity.Munitions, w.ScarcityPremium);
        switch (ability.Kind)
        {
            case AbilityKind.Heal:
            {
                // About one heal a round (each is a purchase turn): a point of Health of an average unit it reaches, its
                // share of the unit and HealthShare more for keeping it alive, less the price.
                var count = army(units, _ => 1, false);
                if (count <= 0)
                    return 0;
                var gain = army(units, x => Math.Max(0, UnitValues.Of(x) * (1 + w.HealthShare) / Math.Max(1, x.BaseStats.MaxHealth) - cost), false) / count;
                return w.HealValue * w.PaidHealShare * Math.Min(1, count) * gain;
            }
            case AbilityKind.SpeedBoost:
            {
                var gains = board.Game.Setup[board.Team].Faction.Units.Where(units.Matches).Select(x => ProfileShare(x, SpeedDie) - cost).Where(g => g > 0);
                return w.SpeedBoostValue * gains.OrderByDescending(g => g).Take((int)Math.Round(w.SpeedBoostUses)).Sum();
            }
            case AbilityKind.GroupMove:
                return w.GroupMoveValue * Math.Max(0, army(units, x => ProfileShare(x, SpeedDie), false) - cost);
            case AbilityKind.RoundBuff:
                return w.RoundBuffValue * Math.Max(0, army(units, x => ProfileShare(x, ability.Buff!), false) - cost);
            case AbilityKind.Prone:
                return w.ProneValue * w.ProneShare * army(units, x => ProfileShare(x, new UpgradeEffect { Name = "prone", AddDefenseDice = 2 }), false);
            case AbilityKind.Strike:
            {
                var mix = enemy is { Count: > 0 } ? enemy : GameProjection.AverageMix;
                var damage = ability.Dice.Sum(d => mix.Sum(t => t.Value * UnitValues.DieAgainst(d.Type, t.Key)));
                return w.StrikeValue * Math.Max(0, ability.Hexes * w.StrikeStayChance * damage * GameProjection.ValuePerHealth - cost);
            }
            case AbilityKind.Recon:
                return w.ReconValue * Math.Max(0, ReconTarget(board.Game.State, board.Team, w.ReconShare).Value - cost);
            case AbilityKind.Exchange:
                return w.ExchangeValue * Math.Max(0, ability.Trades.Max(t => Scarce(t.Get) - Scarce(t.Give)));
            case AbilityKind.PurchaseDiscount:
                return w.PurchaseDiscountValue * Math.Max(0, w.DiscountBuys * UnitValues.Of(ability.Discount) - cost);
            default:
                return 0;
        }
    }

    /// <summary>
    /// Picking: what producing units would add a round, in resource points: for each flag the team holds with one of
    /// them on or next to it, the resource it would raise (the scarcest one counting most).
    /// </summary>
    private double PickProduction(BoardRead board, UnitFilter units, GameProjection p)
    {
        var state = board.Game.State;
        var total = 0.0;
        foreach (var flag in MapKnowledge.For(state.Map).Flags)
        {
            var resources = CommanderRules.ProducibleAt(state, board.Team, flag);
            if (resources.Count == 0 || !board.Own.Any(u => units.Matches(u) && state.LocationOf(u).DistanceTo(flag) <= 1))
                continue;
            total += resources.Max(r => r switch
            {
                ResourceType.Fuel => UnitValues.FuelWorth * Math.Pow(p.Scarcity.Fuel, w.ScarcityPremium),
                ResourceType.Munitions => UnitValues.MunitionsWorth * Math.Pow(p.Scarcity.Munitions, w.ScarcityPremium),
                _ => Math.Pow(p.Scarcity.Manpower, w.ScarcityPremium),
            });
        }
        return total;
    }

    /// <summary>Unlocking, Elite Vehicles, paid healing, exchanges, discounts and trading XP, each with its score (when the team can pay).</summary>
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
            if (CommanderRules.HealFor(game.State, unit) is { } heal && Affordable(economy.Stockpile, heal.Cost.Resources)
                && CommanderRules.WhyCannotHeal(game.State, unit) is null && !HealsAnyway(game.State, unit))
            {
                yield return (w.UpgradePerCost * w.HealValue * HealGain(board, unit) / Math.Max(0.5, ResourceWorth(board, heal.Cost.Resources)),
                    new CommanderHeal(unit.Id));
            }
        }

        foreach (var (tier, _, ability) in commander.Active<Ability>())
        {
            if (ability.Kind == AbilityKind.Exchange)
            {
                for (var option = 0; option < ability.Trades.Length; option++)
                {
                    var trade = ability.Trades[option];
                    if (!Affordable(economy.Stockpile, trade.Give))
                        continue;
                    var gain = board.Needs.ValueOf(trade.Get, w) - board.Needs.ValueOf(trade.Give, w);
                    if (gain > 0)
                        yield return (w.UpgradePerCost * w.ExchangeValue * gain / Math.Max(0.5, ResourceWorth(board, trade.Give)), new UseCommanderAbility(team, tier, Option: option));
                }
            }
            else if (ability.Kind == AbilityKind.PurchaseDiscount && CommanderRules.WhyCannotUse(game, team, tier) is null
                && Affordable(economy.Stockpile, ability.Cost.Resources))
            {
                var saving = DiscountSaving(board, ability);
                if (saving > 0)
                    yield return (w.UpgradePerCost * w.PurchaseDiscountValue * saving / Math.Max(0.5, ResourceWorth(board, ability.Cost.Resources)),
                        new UseCommanderAbility(team, tier));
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

    /// <summary>What resources cost the team, by its prices (what it has piled up costs less).</summary>
    private static double ResourceWorth(BoardRead board, ResourceAmounts resources) =>
        resources.Manpower * board.Prices.Manpower + UnitValues.FuelWorth * resources.Fuel * board.Prices.Fuel
        + UnitValues.MunitionsWorth * resources.Munitions * board.Prices.Munitions;

    /// <summary>
    /// What a purchase discount saves this Supply Phase: its discount on each unit of the kind the team would buy and can
    /// pay for (at most as many as the stockpile buys), less nothing when none would be bought.
    /// </summary>
    private double DiscountSaving(BoardRead board, Ability ability)
    {
        var game = board.Game;
        var team = board.Team;
        var stock = game.EconomyOf(team).Stockpile - ability.Cost.Resources;
        var wanted = game.Setup[team].Faction.Units.Concat(CommanderRules.UnitsFor(game.State, team))
            .Where(p => ability.Units?.Matches(p) != false && Purchasing.IsUnlocked(game, team, p) && Purchasing.WithinLimits(game, team, p)
                && Affordable(stock, p.Cost - ability.Discount) && UnitScore(board, p, free: false) >= w.PurchaseThreshold)
            .ToList();
        if (wanted.Count == 0)
            return 0;
        var price = wanted.Average(p => Math.Max(1, (p.Cost - ability.Discount).Manpower));
        var buys = Math.Min(w.DiscountMaxBuys, Math.Max(1, stock.Manpower / price));
        return buys * ResourceWorth(board, ability.Discount);
    }

    /// <summary>A tier's value per XP, scaled like an upgrade's per resource spent.</summary>
    private double UnlockScore(BoardRead board, Commander commander, CommanderTier tier) =>
        w.UpgradePerCost * w.CommanderTier * TierValue(board, commander, tier.Number)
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
    /// What a tier is worth to the team now, in resource points: the sum of its effects, each valued by its type. Lasting
    /// effects count over the <see cref="Horizon"/>. (Picking a commander values its tiers by <see cref="PickValue"/>.)
    /// A Table-only tier is worth nothing: the computer cannot apply it.
    /// </summary>
    private double TierValue(BoardRead board, Commander commander, int number)
    {
        var tier = commander.Tier(number);
        return tier.Support == SupportLevel.TableOnly ? 0 : tier.Effects.Sum(e => EffectValue(board, commander, e));
    }

    /// <summary>One effect's worth to the team, by its type (see the AI weights named after each type).</summary>
    private double EffectValue(BoardRead board, Commander commander, CommanderEffect effect)
    {
        var state = board.Game.State;
        var h = Horizon;
        var own = board.Own.Where(u => !u.Has(UnitStatus.Retreating)).ToList();
        return effect switch
        {
            StatChange change => h * w.CommanderStatValue * own.Where(change.Units.Matches).Sum(u => StatGain(board, u, change.Change)),
            FreeUpgrade free => h * w.CommanderStatValue * own.Where(free.Units.Matches).Sum(u => Granted(u.Profile, free).Sum(e => UpgradeGain(board, u, e))),
            ExtraUpgrade extra => w.CommanderUpgradeValue * own.Where(u => extra.Units.Matches(u.Profile))
                .Sum(u => extra.Upgrade.Options.Max(o => UpgradeGain(board, u, o))),
            UpgradeChange change => w.CommanderUpgradeValue * own.Where(u => change.Units.Matches(u.Profile)).Sum(u =>
                (change.Slot < u.Profile.Upgrades.Length && !u.HasPurchased(change.Slot) ? -change.CostDelta * UpgradeCostWorth(board, u.Profile, change.Slot) : 0)
                + (change.Adds is { } adds ? UpgradeGain(board, u, adds) : 0)),
            PriceChange price => w.CommanderPriceValue * PriceSaving(board, price),
            SituationalDefense defense => h * w.CommanderDefenseValue * own.Where(defense.Units.Matches)
                .Where(u => InSituation(state, u, defense.When))
                .Sum(u => UpgradeGain(board, u, new UpgradeEffect { Name = "situational defense", AddDefenseDice = defense.Dice })),
            Production production => h * w.ProductionValue * w.ProductionShare * ProductionSites(board, production.Units),
            UnitAccess access => w.CommanderUnitAccess * access.Units.Where(u => u.TableOnlyRule.Length == 0)
                .Select(u => UnitValues.Of(u) * (AffordableSoon(board, u.Cost) ? 1 : w.CommanderLater)).DefaultIfEmpty(0).Max(),
            FreeUnit free => w.FreeUnitValue * FreeUnitWorth(board, commander, free) * (free.Recurring ? w.RecurringFreeUnit : 1),
            SpawnOption spawn => w.CommanderSpawnValue * board.Game.Setup[board.Team].Faction.Units.Concat(commander.Units)
                .Where(spawn.Units.Matches).Select(UnitValues.Of).DefaultIfEmpty(0).Max(),
            Ability ability => h * AbilityValue(board, ability),
            Special { Rule: SpecialRule.EliteVehicle } => h * w.EliteSwap * (board.Own.Where(u => u.Type.IsVehicle() && !u.Has(UnitStatus.Retreating))
                .Sum(v => Math.Max(0, SwapGain(board, v)))),
            Special { Rule: SpecialRule.PantherAdvance } => h * w.AdvanceValue * (board.Own.Any(u => u.Profile == Commanders.CommandPanther) ? 1 : w.CommanderLater),
            _ => 0,
        };
    }

    /// <summary>A lasting stat change on one unit: as an upgrade would be, and a higher CP limit as part of a Speed Die.</summary>
    private double StatGain(BoardRead board, Unit unit, UpgradeEffect change)
    {
        var gain = UpgradeGain(board, unit, change with { AddCp = 0 });
        if (change.AddCp > 0)
            gain += w.ExtraCpValue * UpgradeGain(board, unit, new UpgradeEffect { Name = "more CP", AddSpeedDice = change.AddCp });
        return gain;
    }

    /// <summary>The upgrade options a free upgrade gives a unit of this profile.</summary>
    private static IEnumerable<UpgradeEffect> Granted(UnitProfile profile, FreeUpgrade free) =>
        (free.All ? Enumerable.Range(0, profile.Upgrades.Length).Select(s => new PurchasedUpgrade(s, 0)) : free.Upgrades)
        .Where(g => g.Slot < profile.Upgrades.Length && g.Option < profile.Upgrades[g.Slot].Options.Length)
        .Select(g => profile.Upgrades[g.Slot].Options[g.Option]);

    /// <summary>What an upgrade slot's price is worth to the team, per point of cost.</summary>
    private static double UpgradeCostWorth(BoardRead board, UnitProfile profile, int slot) =>
        slot >= profile.Upgrades.Length ? 0 : profile.Upgrades[slot].Kind == UpgradeKind.Experience ? UnitValues.ExperienceWorth : UnitValues.MunitionsWorth * board.Prices.Munitions;

    /// <summary>
    /// A rough share of a unit's value that a change gives it, for units not on the board yet (picking a commander):
    /// Health and Defense by the Health they protect, attack dice by the dice it has (and how they match the enemy's
    /// army, <paramref name="enemy"/>), mobility, Camouflage, sight and range.
    /// </summary>
    private double ProfileShare(UnitProfile p, UpgradeEffect e, IReadOnlyDictionary<UnitType, double>? enemy = null)
    {
        var stats = p.BaseStats;
        var dice = e.AddAttacks.Sum(d => enemy is null ? 1 : Math.Pow(GameProjection.Matchup(d.Type, enemy), w.CounterWeight));
        var share = (double)e.AddHealth / Math.Max(1, stats.MaxHealth) + 0.5 * e.AddDefenseDice / Math.Max(1, stats.MaxHealth)
            + 0.3 * dice / Math.Max(1, stats.Attacks.Length) + 0.1 * (e.AddSpeedDice + w.ExtraCpValue * e.AddCp - e.AddSlow)
            + ((e.AddTraits & UnitTraits.Camouflage) != 0 ? 0.2 : 0) + 0.05 * (e.AddSight + e.AddRange);
        return Math.Max(0, share) * UnitValues.Of(p);
    }

    /// <summary>What a price change saves on the units (or the Tier Building) the team is likely to buy next.</summary>
    private static double PriceSaving(BoardRead board, PriceChange price)
    {
        var saving = -UnitValues.Of(price.Delta);
        if (price.BuildingTier is { } building)
            return board.Game.EconomyOf(board.Team).Tier < building ? saving : 0;
        var game = board.Game;
        var tier = game.EconomyOf(board.Team).Tier;
        var faction = game.Setup[board.Team].Faction;
        var buyable = faction.Units.Count(p => price.Units?.Matches(p) == true && p.Tier <= tier + 1);
        return buyable == 0 ? 0 : 1.5 * saving;
    }

    /// <summary>Whether the unit is in the situation a situational Defense bonus asks for, now.</summary>
    private static bool InSituation(GameState state, Unit unit, DefenseSituation when) => when switch
    {
        DefenseSituation.InCover => InCover(state, unit),
        DefenseSituation.NextToOwnHeavyVehicle => unit.Hex is { } hex && state.Units.Any(u => u.Team == unit.Team && u.Id != unit.Id
            && u.Type == UnitType.HeavyVehicle && u.Hex is { } at && at.DistanceTo(hex) == 1),
        DefenseSituation.NearOwnPoint => unit.Hex is { } at2 && state.Map.ControlPoints.Any(t => state.FlagAt(t.Coord) == unit.Team && t.Coord.DistanceTo(at2) <= 1),
        DefenseSituation.InBarricade => unit.Hex is { } at3 && !unit.Has(UnitStatus.Assaulting) && state.HexAt(at3).Sandbags != HexDirectionSet.None,
        _ => unit.Has(UnitStatus.Assaulting),
    };

    /// <summary>
    /// A paid ability's worth to the team each round, by its kind: what it does for the units it reaches now, less what
    /// using it costs (<see cref="AbilityCostWorth"/>).
    /// </summary>
    private double AbilityValue(BoardRead board, Ability ability)
    {
        var state = board.Game.State;
        var units = board.Own.Where(u => !u.Has(UnitStatus.Retreating) && ability.Units?.Matches(u) != false).ToList();
        var cost = AbilityCostWorth(board, ability);
        return ability.Kind switch
        {
            AbilityKind.Heal => w.HealValue * w.PaidHealShare * units.Where(u => u.Health < u.Stats.MaxHealth && !HealsAnyway(state, u)).Sum(u => HealGain(board, u)),
            AbilityKind.SpeedBoost => w.SpeedBoostValue * units.Select(u => UpgradeGain(board, u, SpeedDie) - cost).Where(g => g > 0)
                .OrderByDescending(g => g).Take((int)Math.Round(w.SpeedBoostUses)).Sum(),
            AbilityKind.Prone => w.ProneValue * units.Sum(u => w.ProneShare * UpgradeGain(board, u, new UpgradeEffect { Name = "prone", AddDefenseDice = 2 })),
            AbilityKind.Exchange => w.ExchangeValue * Math.Max(0, ability.Trades.Max(t => board.Needs.ValueOf(t.Get, w) - board.Needs.ValueOf(t.Give, w))),
            AbilityKind.PurchaseDiscount => w.PurchaseDiscountValue * Math.Max(0, w.DiscountBuys * ResourceWorth(board, ability.Discount) - cost),
            _ => Math.Max(0, OpeningGain(board, ability).Gain - cost),
        };
    }

    /// <summary>What an ability's use costs the team: its CP (<see cref="AiWeights.AbilityCpWorth"/> each), resources and Health.</summary>
    private double AbilityCostWorth(BoardRead board, Ability ability) =>
        ability.Cost.Cp * w.AbilityCpWorth + ResourceWorth(board, ability.Cost.Resources) + ability.Cost.Health * w.AbilityHealthWorth;

    /// <summary>
    /// A start-of-Maneuver ability used now: what it gains (weighted by its kind's weight) and how (the hexes of a strike
    /// or the EYE die).
    /// </summary>
    private (double Gain, IReadOnlyList<HexCoord>? Hexes) OpeningGain(BoardRead board, Ability ability)
    {
        var state = board.Game.State;
        var team = board.Team;
        switch (ability.Kind)
        {
            case AbilityKind.GroupMove:
            {
                var gain = CommanderRules.AbilityUnits(state, team, ability).Where(u => u.Hex is not null)
                    .Sum(u => Math.Max(0, UpgradeGain(board, u, SpeedDie)));
                return (w.GroupMoveValue * gain, null);
            }
            case AbilityKind.RoundBuff:
            {
                var gain = CommanderRules.AbilityUnits(state, team, ability).Where(u => u.Hex is not null)
                    .Sum(u => Math.Max(0, UpgradeGain(board, u, ability.Buff!)));
                return (w.RoundBuffValue * gain, null);
            }
            case AbilityKind.Strike:
            {
                var (hexes, value) = StrikeTarget(state, team, ability);
                return (w.StrikeValue * value, hexes);
            }
            case AbilityKind.Recon:
            {
                var (hex, value) = ReconTarget(state, team, w.ReconShare);
                return (w.ReconValue * value, hex is { } h ? [h] : null);
            }
            default:
                return (0, null);
        }
    }

    /// <summary>
    /// The start-of-Maneuver ability (strike, recon, group move, round buff) worth using now, with its target, or null:
    /// each unlocked one the team can pay for, by its gain against its cost. The match only allows it before the team's
    /// first CP of the round.
    /// </summary>
    public UseCommanderAbility? OpeningAbility(Game game, TeamId team, int cpLeft)
    {
        if (game.State.CommanderOf(team) is not { } commander)
            return null;
        w = _weights.ForGame(game);
        BoardRead? board = null;
        UseCommanderAbility? best = null;
        var bestScore = 0.0;
        foreach (var (tier, _, ability) in commander.Active<Ability>())
        {
            if (ability.When != AbilityTiming.ManeuverStart || ability.Cost.Cp > cpLeft
                || !Affordable(game.EconomyOf(team).Stockpile, ability.Cost.Resources) || commander.UsedThisRound.Contains(tier))
            {
                continue;
            }
            board ??= new BoardRead(game, team, w);
            var (gain, hexes) = OpeningGain(board, ability);
            var score = gain - AbilityCostWorth(board, ability);
            var use = new UseCommanderAbility(team, tier, Hexes: hexes);
            if (score > bestScore && CommanderRules.WhyCannotUse(game, team, tier, null, hexes) is null)
                (best, bestScore) = (use, score);
        }
        return best;
    }

    /// <summary>
    /// The hexes a strike should target: the line (or hex) where its dice are expected to take the most enemy value, less
    /// what they would take of ours (strikes hit both sides). A unit that cannot move away (an emplacement, a set-up weapon
    /// team) counts in full, others by <see cref="AiWeights.StrikeStayChance"/>.
    /// </summary>
    internal (IReadOnlyList<HexCoord>? Hexes, double Value) StrikeTarget(GameState state, TeamId team, Ability ability)
    {
        double ValueAt(HexCoord hex) => state.UnitsOn(hex).Sum(u => (u.Team == team ? -1 : 1) * Loss(u));
        double Loss(Unit u)
        {
            var expected = ability.Dice.Sum(d => UnitValues.DieAgainst(d.Type, u.Type));
            var stays = u.Type == UnitType.Emplacement || u.IsSetUp ? 1 : w.StrikeStayChance;
            var share = Math.Min(1, expected / Math.Max(1, u.Health));
            // Its value lost to the damage, and (as likely as the damage is to finish it) the VP for a kill.
            var vp = u.Stats.Has(UnitTraits.HeroicSacrifice) ? 0 : w.VictoryPoint * share * share;
            return stays * (UnitValues.Of(u) * share + (u.Team == team ? 0 : vp));
        }
        IReadOnlyList<HexCoord>? best = null;
        var bestValue = 0.0;
        foreach (var enemy in state.Units.Where(u => u.Team != team && u.Hex is not null))
        {
            var at = enemy.Hex!.Value;
            var lines = ability.Hexes <= 1
                ? [(IReadOnlyList<HexCoord>)[at]]
                : HexDirections.All.SelectMany(d => Enumerable.Range(0, ability.Hexes)
                    .Select(k => (IReadOnlyList<HexCoord>)[.. Enumerable.Range(0, ability.Hexes).Select(i => Step(at, d, i - k))]));
            foreach (var line in lines)
            {
                if (line.Any(h => !state.Map.Contains(h)))
                    continue;
                var value = line.Sum(ValueAt);
                if (value > bestValue)
                    (best, bestValue) = (line, value);
            }
        }
        return (best, bestValue);
    }

    private static HexCoord Step(HexCoord from, HexDirection direction, int steps)
    {
        var hex = from;
        var d = steps >= 0 ? direction : direction.Opposite();
        for (var i = 0; i < Math.Abs(steps); i++)
            hex = hex.Neighbor(d);
        return hex;
    }

    /// <summary>
    /// The hex for a recon EYE die: where it shows the most enemy value our units could then reach and do not see (or
    /// cannot spot through camouflage) now.
    /// </summary>
    internal static (HexCoord? Hex, double Value) ReconTarget(GameState state, TeamId team, double share)
    {
        var seen = Visibility.SeenByTeam(state, team);
        var hidden = state.Units.Where(u => u.Team != team && u.Hex is { } hex
            && (!seen.Contains(hex) || !Combat.IsSpotted(state, u, team, seen))).ToList();
        if (hidden.Count == 0)
            return (null, 0);
        var shooters = state.Units.Where(u => u.Team == team && u.Hex is not null && !u.Stats.Attacks.IsEmpty).ToList();
        HexCoord? best = null;
        var bestValue = 0.0;
        foreach (var center in hidden.Select(u => u.Hex!.Value).Distinct())
        {
            var value = hidden.Where(u => u.Hex!.Value.DistanceTo(center) <= 1
                    && shooters.Any(s => s.Hex!.Value.DistanceTo(u.Hex!.Value) <= s.Stats.Range + BoardRead.Moves(s)))
                .Sum(u => share * UnitValues.Of(u));
            if (value > bestValue)
                (best, bestValue) = (center, value);
        }
        return (best, bestValue);
    }

    /// <summary>The value of the resource a unit could produce, summed over the flags we hold with a producing unit on or next to them.</summary>
    private static double ProductionSites(BoardRead board, UnitFilter units)
    {
        var state = board.Game.State;
        var w = board.Weights;
        var total = 0.0;
        foreach (var flag in MapKnowledge.For(state.Map).Flags)
        {
            var resources = CommanderRules.ProducibleAt(state, board.Team, flag);
            if (resources.Count == 0 || !board.Own.Any(u => units.Matches(u) && state.LocationOf(u).DistanceTo(flag) <= 1))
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
    /// The price of the best unit a free-unit effect could place now (its upgrades too when it comes with them).
    /// </summary>
    private static double FreeUnitWorth(BoardRead board, Commander commander, FreeUnit free)
    {
        var game = board.Game;
        var tier = game.EconomyOf(board.Team).Tier;
        var best = 0.0;
        foreach (var profile in game.Setup[board.Team].Faction.Units.Concat(commander.Units).Distinct())
        {
            if (free.Units.Matches(profile) && Purchasing.WithinLimits(game, board.Team, profile) && profile.Tier <= tier)
                best = Math.Max(best, FreeProfileWorth(profile, free));
        }
        return best;
    }

    /// <summary>A free unit's price, with the upgrades it comes with.</summary>
    private static double FreeProfileWorth(UnitProfile profile, FreeUnit free)
    {
        var slots = free.AllUpgrades ? Enumerable.Range(0, profile.Upgrades.Length) : free.Slots.Where(s => s < profile.Upgrades.Length);
        return UnitValues.Of(profile)
            + slots.Sum(s => profile.Upgrades[s].Cost * (profile.Upgrades[s].Kind == UpgradeKind.Experience ? UnitValues.ExperienceWorth : UnitValues.MunitionsWorth));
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
    /// A free unit of an unlocked tier: the best choice by <see cref="UnitScore"/> (as a free unit), on the spawn hex a
    /// purchase of it would take; one that comes with all its upgrades picks each "or" upgrade by what it does there.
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
        // A drop elsewhere (a commander's spawn option) costs nothing either: prefer the usual spawn hexes, where it is not Slowed.
        var usual = best.Hexes.Where(h => Purchasing.OptionFor(game, team, profile, h) is null).ToHashSet();
        var hex = SpawnHex(board, profile, usual.Count > 0 ? usual : best.Hexes);
        var facing = Sandbox.StartFacing(game.State.Map, team, profile);
        var allUpgrades = game.State.CommanderOf(team)!.Commander.Tier(tier).FreeUnits.Any(f => f.AllUpgrades);
        var options = allUpgrades && profile.Upgrades.Any(u => u.Options.Length > 1)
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
