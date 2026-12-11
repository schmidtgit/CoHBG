using CohBoardGame.Model.Content;
using CohBoardGame.Model.Dice;
using CohBoardGame.Model.Log;

namespace CohBoardGame.Model.Tests;

/// <summary>
/// Commanders built from typed effects (docs/RULES.md CMD-1 to CMD-5 and the per-commander entries): each effect type,
/// the hand, and one Modelled commander per faction with its unique unit.
/// </summary>
public class CommanderEffectTests
{
    private static readonly TeamId T1 = MapLibrary.Team1;
    private static readonly TeamId T2 = MapLibrary.Team2;

    private static Game NewGame(Faction one, Faction two, MapEntry? map = null) => new(GameSetup.Create(map ?? Maps.AcrossTheDon, one, two));

    private static HexCoord SpawnHex(Game game, TeamId team, int index = 0) =>
        game.State.Map.SpawnArea(team).OrderBy(h => h.R).ThenBy(h => h.Q).ElementAt(index);

    private static Unit Add(Game game, TeamId team, UnitProfile profile, HexCoord hex, HexDirection? facing = null) =>
        game.State.AddUnit(profile, game.Setup[team].Player, team, hex, facing ?? (profile.Type.HasPermanentFacing() ? HexDirection.East : null));

    /// <summary>Picks the commander and unlocks its first <paramref name="tiers"/> tiers (with the XP and buildings they need).</summary>
    private static void Command(Game game, TeamId team, Commander commander, int tiers)
    {
        CommanderRules.Choose(game, team, commander);
        game.UpdateEconomy(team, e => e with { Tier = Math.Max(e.Tier, commander.Tiers.Take(tiers).Select(t => t.RequiresBuilding).DefaultIfEmpty(1).Max()) });
        for (var tier = 1; tier <= tiers; tier++)
        {
            game.UpdateEconomy(team, e => e with { Experience = e.Experience + commander.Tier(tier).Cost });
            CommanderRules.Unlock(game, team, tier);
        }
    }

    private static ResourceAmounts Stock(Game game, TeamId team) => game.EconomyOf(team).Stockpile;

    // ------------------------------------------------------------------ the cards

    [Fact]
    public void Every_faction_has_its_core_commanders_with_four_tiers_and_an_image()
    {
        var root = FindRoot();
        foreach (var faction in Factions.All)
        {
            var own = Commanders.OfFaction(faction.Name);
            Assert.Equal(faction == Factions.Dak ? 8 : 6, own.Count);
            Assert.All(own, c => Assert.Equal(4, c.Tiers.Length));
            Assert.All(own, c => Assert.True(File.Exists(Path.Combine(root, c.Source)), c.Source));
            Assert.All(own.SelectMany(c => c.Units), u => Assert.True(File.Exists(Path.Combine(root, u.Source)), u.Source));
            Assert.Contains(own, c => c.IsModelled); // computer players are dealt these
            var deck = Commanders.DeckFor(faction);
            Assert.Equal(own.Count + 2, deck.Count);
            Assert.Equal(deck.SelectMany(c => c.Units).Concat(faction.Units).Select(u => u.Name).Distinct().Count(),
                deck.SelectMany(c => c.Units).Concat(faction.Units).Distinct().Count()); // names identify units
        }
        Assert.True(Commanders.InfantryDoctrine.IsModelled && Commanders.EliteVehicleDoctrine.IsModelled);
        Assert.Equal(SupportLevel.Modelled, UsCommanders.Armor.Tier(2).Support); // smoke (SMK-2)
        Assert.True(UsCommanders.Armor.IsModelled);
        Assert.Equal(SupportLevel.TableOnly, BritishCommanders.AdvancedEmplacements.Tier(1).Support); // a defense die once targeted
        Assert.Equal(SupportLevel.TableOnly, DakCommanders.DesertSkorpion.Tier(1).Support); // the Guastatori's rule
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CohBoardGame.slnx")))
            dir = dir.Parent;
        return dir!.FullName;
    }

    // ------------------------------------------------------------------ the hand (CMD-1)

    [Fact]
    public void A_hand_holds_three_different_cards_of_the_faction_s_deck_and_the_pick_comes_from_it()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        Assert.Throws<InvalidOperationException>(() => CommanderRules.SetHand(game, T1, [UsCommanders.Ranger, UsCommanders.Airborne], drawn: false));
        Assert.Throws<InvalidOperationException>(() => CommanderRules.SetHand(game, T1, [UsCommanders.Ranger, UsCommanders.Ranger, UsCommanders.Airborne], drawn: false));
        Assert.Throws<InvalidOperationException>(() => CommanderRules.SetHand(game, T1, [UsCommanders.Ranger, WehrmachtCommanders.Festung, UsCommanders.Airborne], drawn: false));

        var hand = CommanderRules.SetHand(game, T1, [UsCommanders.Ranger, UsCommanders.Airborne, Commanders.EliteVehicleDoctrine], drawn: false);

        Assert.Equal(hand, game.State.HandOf(T1));
        Assert.Throws<InvalidOperationException>(() => CommanderRules.Choose(game, T1, UsCommanders.Armor)); // not in the hand
        Assert.Throws<InvalidOperationException>(() => CommanderRules.Choose(game, T2, UsCommanders.Armor)); // not its deck
        CommanderRules.Choose(game, T1, UsCommanders.Ranger);
        Assert.Throws<InvalidOperationException>(() => CommanderRules.SetHand(game, T1, [UsCommanders.Armor, UsCommanders.Airborne, UsCommanders.Ranger], drawn: false));
        var redraw = NewGame(Factions.Us, Factions.Wehrmacht);
        CommanderRules.SetHand(redraw, T1, [UsCommanders.Ranger, UsCommanders.Airborne, Commanders.EliteVehicleDoctrine], drawn: false);
        Assert.Throws<InvalidOperationException>(() => CommanderRules.SetHand(redraw, T1, [UsCommanders.Armor, UsCommanders.Airborne, UsCommanders.Ranger], drawn: true)); // no redraws
        CommanderRules.SetHand(redraw, T2, [WehrmachtCommanders.Festung, WehrmachtCommanders.Spearhead], drawn: true); // a short deck deals fewer
        Assert.Throws<InvalidOperationException>(() => CommanderRules.SetHand(NewGame(Factions.Us, Factions.Wehrmacht), T1, [UsCommanders.Ranger, UsCommanders.Airborne], drawn: false));
        // Without a hand any card of the deck may be picked (old games, free boards); the sandbox overrides the hand.
        CommanderRules.Choose(game, T2, WehrmachtCommanders.Spearhead);
        var other = NewGame(Factions.Us, Factions.Wehrmacht);
        CommanderRules.SetHand(other, T1, [UsCommanders.Ranger, UsCommanders.Airborne, Commanders.EliteVehicleDoctrine], drawn: false);
        CommanderRules.Choose(other, T1, UsCommanders.Armor, sandbox: true);
        Assert.True(other.State.CommanderOf(T1)!.Is(UsCommanders.Armor));
    }

    [Fact]
    public void A_dealt_hand_is_in_the_log_and_replays_without_the_random_generator()
    {
        var cards = CommanderRules.Deal(Factions.Dak, new Random(7), modelledOnly: true);
        Assert.Equal(CommanderRules.HandSize, cards.Distinct().Count());
        Assert.All(cards, c => Assert.True(c.IsModelled));
        Assert.All(Enumerable.Range(0, 50).SelectMany(s => CommanderRules.Deal(Factions.Us, new Random(s), modelledOnly: true)), c => Assert.True(c.IsModelled));

        var h = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Dak, Factions.Okw));
        h.Do(new DrawCommanderHand(T1, [.. cards.Select(c => c.Name)]));
        h.Do(new SetCommanderHand(T2, [OkwCommanders.Scavenge.Name, OkwCommanders.Firestorm.Name, Commanders.InfantryDoctrine.Name]));
        h.Do(new ChooseCommander(T1, cards[1].Name));
        Assert.Throws<InvalidOperationException>(() => h.Do(new ChooseCommander(T2, OkwCommanders.Breakthrough.Name)));
        h.Do(new ChooseCommander(T2, OkwCommanders.Breakthrough.Name, Sandbox: true));

        var json = h.ToJson();
        Assert.Contains("\"drawCommanderHand\"", json);
        Assert.Contains("\"setCommanderHand\"", json);
        var loaded = GameHistory.FromJson(json, out var problem);
        Assert.Null(problem);
        Assert.True(loaded.Game.State.HandOf(T1)!.Drawn);
        Assert.Equal(cards, loaded.Game.State.HandOf(T1)!.Cards);
        Assert.True(loaded.Game.State.CommanderOf(T1)!.Is(cards[1]));
        Assert.True(loaded.Game.State.CommanderOf(T2)!.Is(OkwCommanders.Breakthrough));
    }

    // ------------------------------------------------------------------ effect types

    [Fact]
    public void Stat_changes_reach_the_units_in_play_and_those_spawned_later()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        var before = Add(game, T1, UsForces.AtGun, MapLibrary.At(3, 5));
        Command(game, T1, UsCommanders.MobileSupport, 3);
        var after = Add(game, T1, UsForces.AtGun, MapLibrary.At(3, 6));

        foreach (var gun in new[] { game.State[before.Id], game.State[after.Id] })
        {
            Assert.Equal(UsForces.AtGun.BaseStats.MaxHealth + 1, gun.Stats.MaxHealth);
            Assert.Equal(gun.Stats.MaxHealth, gun.Health);
            Assert.Equal(1, gun.Stats.SpeedDice);
            Assert.False(gun.IsAdjusted()); // the commander's change is part of its board stats
        }
        // Applied once: unlocking the next tier does not apply it again.
        game.UpdateEconomy(T1, e => e with { Experience = 1, Tier = 3 });
        CommanderRules.Unlock(game, T1, 4);
        Assert.Equal(UsForces.AtGun.BaseStats.MaxHealth + 1, game.State[before.Id].Stats.MaxHealth);
    }

    [Fact]
    public void A_free_upgrade_may_leave_the_slot_s_other_option_on_sale()
    {
        var game = NewGame(Factions.Okw, Factions.Us);
        var luchs = Add(game, T1, Okw.Luchs, MapLibrary.At(3, 5));
        Command(game, T1, OkwCommanders.EliteArmored, 2);

        var heavy = game.State[luchs.Id];
        Assert.Equal(1, heavy.Stats.DefenseDice);
        Assert.Equal(["Speed Die", "+1 Defense"], heavy.Upgrades[1].Options.Select(o => o.Name)); // the options keep their places
        Assert.Equal([1], heavy.Upgrades[1].Given.ToArray());
        Assert.Throws<InvalidOperationException>(() => Purchasing.BuyUpgrade(game, luchs.Id, 1, 1)); // given: not on sale
        var fast = Purchasing.BuyUpgrade(game, luchs.Id, 1, 0);
        Assert.Equal((1, 1), (fast.Stats.DefenseDice, fast.Stats.SpeedDice));
        Assert.Throws<InvalidOperationException>(() => Purchasing.BuyUpgrade(game, luchs.Id, 1, 0));
        // A later unlock restamps the unit: the bought option still names the Speed Die.
        game.UpdateEconomy(T1, e => e with { Experience = 4 });
        CommanderRules.Unlock(game, T1, 3);
        var later = game.State[luchs.Id];
        Assert.Equal("Speed Die", later.Upgrades[1].Options[later.PurchasedUpgrades.Single(p => p.Slot == 1).Option].Name);
    }

    [Fact]
    public void Free_upgrades_with_all_slots_count_as_bought()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        var wolverine = Add(game, T1, UsForces.Wolverine, MapLibrary.At(3, 5));
        Command(game, T1, UsCommanders.Mechanized, 4);

        var veteran = game.State[wolverine.Id];
        Assert.Equal([0, 1], veteran.PurchasedUpgrades.Select(p => p.Slot));
        Assert.Equal(3, veteran.Stats.Attacks.Count(a => a.Type == DamageType.ArmorPiercing));
        Assert.Equal(2, veteran.Stats.SpeedDice);
        Assert.Throws<InvalidOperationException>(() => Purchasing.BuyUpgrade(game, wolverine.Id, 0));
        Assert.Single(CommanderRules.FreeUnitChoices(game, T1, 4)); // one Wolverine for free
    }

    [Fact]
    public void Changed_and_extra_upgrades_are_on_the_unit_s_upgrade_list()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        var jeep = Add(game, T1, UsForces.WillysJeep, MapLibrary.At(3, 5));
        Command(game, T1, UsCommanders.Mechanized, 1);
        Assert.Equal(UsForces.WillysJeep.Upgrades[1].Cost - 1, game.State[jeep.Id].Upgrades[1].Cost);
        var munitions = Stock(game, T1).Munitions;
        Purchasing.BuyUpgrade(game, jeep.Id, 1);
        Assert.Equal(munitions - (UsForces.WillysJeep.Upgrades[1].Cost - 1), Stock(game, T1).Munitions);

        // An extra upgrade that cannot go with the half-track's mortar (Recon Tractor).
        var dak = NewGame(Factions.Dak, Factions.Us);
        var halftrack = Add(dak, T1, Dak.SdKfz250, MapLibrary.At(3, 5));
        Command(dak, T1, DakCommanders.DefensiveWarfare, 2);
        var recon = dak.State[halftrack.Id];
        Assert.Equal(3, recon.Upgrades.Length);
        Purchasing.BuyUpgrade(dak, halftrack.Id, 2);
        Assert.Equal(4, dak.State[halftrack.Id].Stats.Sight);
        Assert.Throws<InvalidOperationException>(() => Purchasing.BuyUpgrade(dak, halftrack.Id, 1));

        // An upgrade that now gives more, also to a unit that bought it before (Elite Troops tier 1).
        var wehr = NewGame(Factions.Wehrmacht, Factions.Us);
        var grens = Add(wehr, T1, Wehrmacht.Grenadiers, MapLibrary.At(3, 5));
        Purchasing.BuyUpgrade(wehr, grens.Id, 1);
        Command(wehr, T1, WehrmachtCommanders.EliteTroops, 1);
        Assert.Equal(Wehrmacht.Grenadiers.BaseStats.Range + 1, wehr.State[grens.Id].Stats.Range);
        var later = Add(wehr, T1, Wehrmacht.Grenadiers, MapLibrary.At(3, 6));
        Assert.Equal(Wehrmacht.Grenadiers.BaseStats.Range + 1, Purchasing.BuyUpgrade(wehr, later.Id, 1).Stats.Range);
        CommanderRules.Choose(NewGame(Factions.Wehrmacht, Factions.Us), T1, WehrmachtCommanders.EliteTroops); // restamp is idempotent
        Assert.Equal(Wehrmacht.Grenadiers.BaseStats.Range + 1, wehr.State[later.Id].Stats.Range);
    }

    [Fact]
    public void Price_changes_make_units_and_tier_buildings_cheaper()
    {
        var okw = NewGame(Factions.Okw, Factions.Us);
        Command(okw, T1, OkwCommanders.Breakthrough, 4);
        Assert.Equal(Okw.Panther.Cost - new ResourceAmounts(1, 1), Purchasing.PriceOf(okw, T1, Okw.Panther));

        var wehr = NewGame(Factions.Wehrmacht, Factions.Us);
        Command(wehr, T1, WehrmachtCommanders.Panzerkorps, 1);
        Assert.Equal(Factions.Tier3Cost - new ResourceAmounts(Fuel: 2), Purchasing.BuildingPrice(wehr, T1, Factions.Wehrmacht.Building(3)));
        Purchasing.BuildNextTier(wehr, T1);
        var before = Stock(wehr, T1);
        Purchasing.BuildNextTier(wehr, T1);
        Assert.Equal(before - (Factions.Tier3Cost - new ResourceAmounts(Fuel: 2)), Stock(wehr, T1));
    }

    [Fact]
    public void Situational_defense_counts_as_cover_near_an_own_point_and_next_to_a_heavy_vehicle()
    {
        var built = TestData.Hexagon(4).SetControlPoint(TestData.H(1, 0), ResourceType.Manpower).Build();
        var game = new Game(GameSetup.Create(new MapEntry("test", "Test", () => built, default), Factions.British, Factions.Wehrmacht));
        var grens = Add(game, T2, Wehrmacht.Grenadiers, TestData.H(-2, 0));
        var near = Add(game, T1, British.InfantrySection, TestData.H(0, 0));
        game.State.UpdateHex(TestData.H(1, 0), h => h with { Controller = T1 });
        int Statics(Unit target) => Combat.PoolAgainst(game.State, game.State[target.Id],
            [new Hit(grens, [new AttackDie(DamageType.AntiInfantry)])]).StaticDice;
        Assert.Equal(0, Statics(near));

        Command(game, T1, BritishCommanders.SpecialWeapons, 2);

        Assert.Equal(2, Statics(near));
        Assert.Equal(2, Statics(game.State[near.Id].With(UnitStatus.Assaulting, true))); // also assaulting
        game.State.UpdateHex(TestData.H(1, 0), h => h with { Controller = T2 });
        Assert.Equal(0, Statics(near));

        var us = NewGame(Factions.Us, Factions.Wehrmacht);
        var enemy = Add(us, T2, Wehrmacht.Grenadiers, MapLibrary.At(6, 5));
        var rifles = Add(us, T1, UsForces.Riflemen, MapLibrary.At(3, 5));
        Command(us, T1, UsCommanders.Armor, 3);
        int UsStatics() => Combat.PoolAgainst(us.State, us.State[rifles.Id], [new Hit(enemy, [new AttackDie(DamageType.AntiInfantry)])]).StaticDice;
        var alone = UsStatics();
        Add(us, T1, UsForces.Sherman, MapLibrary.At(4, 5));
        Assert.Equal(Math.Max(alone, 2), UsStatics());
    }

    [Fact]
    public void Production_is_for_the_units_the_card_names()
    {
        var game = NewGame(Factions.Soviet, Factions.Wehrmacht);
        var flag = MapLibrary.At(3, 1);
        var car = Add(game, T1, Soviet.ScoutCar, flag);
        var conscripts = Add(game, T1, Soviet.Conscripts, MapLibrary.At(3, 5));
        game.State.UpdateHex(flag, h => h with { Controller = T1 });
        Command(game, T1, SovietCommanders.AssaultTactics, 1);

        Assert.NotNull(CommanderRules.WhyCannotToggleProduction(game.State, conscripts));
        var income = game.Income(T1);
        CommanderRules.ToggleProduction(game.State, car.Id);
        Assert.Equal(income + ResourceAmounts.Of(CommanderRules.ProducibleAt(game.State, T1, flag)[0]), game.Income(T1));
    }

    [Fact]
    public void A_spawn_option_drops_paratroopers_on_a_visible_hex_once_a_round()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        var spotter = Add(game, T1, UsForces.Riflemen, MapLibrary.At(6, 5));
        Command(game, T1, UsCommanders.Airborne, 1);
        var drop = Purchasing.SpawnHexes(game, T1, UsForces.Riflemen)
            .First(h => game.State.Map[h].SpawnArea != T1 && h.DistanceTo(spotter.Hex!.Value) <= 1);
        game.UpdateEconomy(T1, e => e with { FreeSpawns = 0, Stockpile = new ResourceAmounts(20, 20, 20) });

        Assert.Equal(new ResourceAmounts(5, Munitions: 1), Purchasing.PriceOf(game, T1, UsForces.Riflemen, drop));
        var para = Purchasing.Spawn(game, T1, UsForces.Riflemen, drop);

        Assert.True(para.Has(UnitStatus.DoubleSlowed));
        Assert.Equal(1, CommandPoints.Limit(para));
        Assert.Equal(new ResourceAmounts(15, 20, 19), Stock(game, T1));
        Assert.DoesNotContain(Purchasing.SpawnHexes(game, T1, UsForces.Riflemen), h => h.DistanceTo(drop) == 1 && game.State.Map[h].SpawnArea != T1);
        game.EndRound(); // bought at the end of a round: it is Double Slowed in the next one, as Slowed is (SUP rules)
        Assert.True(game.State[para.Id].Has(UnitStatus.DoubleSlowed));
        Assert.Contains(Purchasing.SpawnHexes(game, T1, UsForces.Riflemen), h => game.State.Map[h].SpawnArea != T1); // a new round's drop
        game.EndRound();
        Assert.False(game.State[para.Id].Has(UnitStatus.DoubleSlowed));
    }

    [Fact]
    public void A_free_paratrooper_is_one_wherever_it_lands()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        Command(game, T1, UsCommanders.Airborne, 2);
        Assert.Equal([2], CommanderRules.DueFreeUnits(game, T1).Select(d => d.Tier));

        var para = CommanderRules.SpawnFreeUnit(game, T1, 2, UsForces.Riflemen, SpawnHex(game, T1)); // in the Spawn Area

        Assert.True(para.Has(UnitStatus.DoubleSlowed));
        Assert.Equal(1, CommanderRules.SpawnsThisRound(game.State, T1, 1)); // the round's Paratrooper drop is used
        Assert.DoesNotContain(Purchasing.SpawnHexes(game, T1, UsForces.Riflemen), h => game.State.Map[h].SpawnArea != T1);
        // A second free one (P-47 tier) waits for the next round's drop.
        game.UpdateEconomy(T1, e => e with { Experience = 5, Tier = 2 });
        CommanderRules.Unlock(game, T1, 3);
        CommanderRules.Unlock(game, T1, 4);
        Assert.Empty(CommanderRules.FreeUnitChoices(game, T1, 4));
        game.EndRound();
        Assert.Contains(UsForces.Riflemen, CommanderRules.FreeUnitChoices(game, T1, 4));
    }

    [Fact]
    public void Coastal_wall_gives_infantry_on_sandbags_a_die_that_stacks_with_their_cover()
    {
        var game = NewGame(Factions.Dak, Factions.Us);
        var enemy = Add(game, T2, UsForces.Riflemen, MapLibrary.At(6, 5));
        var jaegers = Add(game, T1, Dak.Panzerjaeger, MapLibrary.At(4, 5));
        game.State.UpdateHex(MapLibrary.At(4, 5), h => h with { Sandbags = HexDirection.East.ToSet() | HexDirection.NorthEast.ToSet() });
        int Statics(Unit u) => Combat.PoolAgainst(game.State, u, [new Hit(enemy, [new AttackDie(DamageType.AntiInfantry)])]).StaticDice;
        var before = Statics(game.State[jaegers.Id]);

        Command(game, T1, DakCommanders.ItalianCoastal, 1);

        Assert.Equal(SupportLevel.Modelled, DakCommanders.ItalianCoastal.Tier(1).Support);
        Assert.Equal(before + 1, Statics(game.State[jaegers.Id]));
        Assert.Equal(0, Statics(game.State[jaegers.Id].With(UnitStatus.Assaulting, true))); // not while assaulting
    }

    [Fact]
    public void A_strike_alone_is_named_in_the_damage_log()
    {
        var game = NewGame(Factions.Dak, Factions.Us);
        var tank = Add(game, T2, UsForces.Sherman, MapLibrary.At(6, 5), HexDirection.West);
        Command(game, T1, DakCommanders.ArmoredAirpower, 3);
        new UseCommanderAbility(T1, 3, Hexes: [MapLibrary.At(5, 5), MapLibrary.At(6, 5), MapLibrary.At(7, 5)]).Apply(game);

        var text = new ResolveDamage([], "").Apply(game).Text;

        Assert.Contains("from a commander strike", text);
        Assert.Equal(UsForces.Sherman.BaseStats.MaxHealth - 2, game.State[tank.Id].Health);
    }

    [Fact]
    public void A_strike_hits_every_unit_on_its_hexes_in_the_damage_phase_with_no_xp_and_no_frontal_armor()
    {
        var game = NewGame(Factions.Dak, Factions.Us);
        var tank = Add(game, T2, UsForces.Sherman, MapLibrary.At(6, 5), HexDirection.West);
        var own = Add(game, T1, Dak.PanzerIII, MapLibrary.At(7, 5), HexDirection.West); // friendly fire (owner)
        Command(game, T1, DakCommanders.ArmoredAirpower, 3);
        var line = new[] { MapLibrary.At(5, 5), MapLibrary.At(6, 5), MapLibrary.At(7, 5) };
        Assert.True(CommanderRules.InLine(line));
        Assert.True(CommanderRules.InLine([line[1], line[2], line[0]])); // in any order
        Assert.Equal(line.ToHashSet(), CommanderRules.LineThrough(line[1], HexDirection.East, 3).ToHashSet());
        Assert.NotNull(CommanderRules.WhyCannotUse(game, T1, 3, hexes: [line[0], line[2]]));
        Assert.NotNull(CommanderRules.WhyCannotUse(game, T1, 3, hexes: [line[0], MapLibrary.At(6, 4), line[2]])); // not a line
        var before = Stock(game, T1);
        var xp = game.EconomyOf(T1).Experience;

        new UseCommanderAbility(T1, 3, Hexes: line).Apply(game);

        Assert.Equal(before - new ResourceAmounts(Munitions: 2), Stock(game, T1));
        Assert.Equal(2, game.State.CommanderOf(T1)!.AbilityCp);
        Assert.Equal(3, game.State.Strikes.Count);
        Assert.NotNull(CommanderRules.WhyCannotUse(game, T1, 3, hexes: line)); // once a round
        var report = DamagePhase.Resolve(game, [], new RecordedDice("")); // nothing to roll: no cover, no Frontal Armor

        Assert.Equal(UsForces.Sherman.BaseStats.MaxHealth - 2, game.State[tank.Id].Health);
        Assert.Equal(Dak.PanzerIII.BaseStats.MaxHealth - 2, game.State[own.Id].Health); // hit too
        Assert.True(report.Targets.Single(t => t.Target.Id == tank.Id).Struck);
        Assert.Equal(1, report.Experience[T1]); // the round's 1 XP only: none for the strike
        Assert.Empty(game.State.Strikes);
    }

    [Fact]
    public void A_group_move_s_speed_dice_are_gone_at_the_end_of_the_turn_a_speed_boost_s_last_the_round()
    {
        var h = new GameHistory(GameSetup.Create(Maps.AcrossTheDon, Factions.Okw, Factions.Us));
        var volks = h.Do(new PlaceUnit(T1, Okw.Volksgrenadiers.Name, MapLibrary.At(3, 5))).Unit!.Value;
        h.Do(new ChooseCommander(T1, OkwCommanders.Breakthrough.Name));
        h.Do(new AdjustExperience(T1, 7));
        for (var tier = 1; tier <= 3; tier++)
            h.Do(new UnlockCommanderTier(T1, tier));
        var fusiliers = h.Do(new PlaceUnit(T1, OkwCommanders.Panzerfusilier.Name, MapLibrary.At(3, 7))).Unit!.Value; // a Speed Die of its own
        h.Do(new UseCommanderAbility(T1, 3)); // a group move: a Speed Die for every infantry unit
        foreach (var id in new[] { volks, fusiliers })
            h.Do(new MoveUnit(id, Movement.RangeOf(h.Game.State, h.Game.State[id]).Destinations.First(d => d.Value == 1).Key));
        Assert.Equal(1, CommandPoints.SpeedDiceLeft(h.Game.State[fusiliers]));

        var end = h.Do(new EndTurn(T1, 1));

        Assert.Equal((0, 0), (h.Game.State[volks].GrantedSpeedDice, CommandPoints.SpeedDiceLeft(h.Game.State[volks])));
        Assert.Equal(1, CommandPoints.SpeedDiceLeft(h.Game.State[fusiliers])); // its own Speed Die stays for the round (given ones count as used first)
        Assert.DoesNotContain("gone", end.Text); // both used the one they were given
        Assert.NotNull(CommanderRules.WhyCannotUse(h.Game, T1, 3)); // once a round
        // An unused one is lost at the end of the turn.
        var game = NewGame(Factions.Okw, Factions.Us);
        var idle = Add(game, T1, Okw.Volksgrenadiers, MapLibrary.At(3, 5));
        Command(game, T1, OkwCommanders.Breakthrough, 3);
        new UseCommanderAbility(T1, 3).Apply(game);
        Assert.Contains("1 unused group-move Speed Die is gone", new EndTurn(T1, 1).Apply(game).Text);
        Assert.Equal(0, CommandPoints.SpeedDiceLeft(game.State[idle.Id]));

        // A speed boost's die (Emergency War Speed) lasts the round.
        var brits = NewGame(Factions.British, Factions.Us);
        var carrier = Add(brits, T1, British.UniversalCarrier, MapLibrary.At(3, 5));
        Command(brits, T1, BritishCommanders.RoyalEngineer, 4);
        new UseCommanderAbility(T1, 4, carrier.Id).Apply(brits);
        Assert.DoesNotContain("gone", new EndTurn(T1, 1).Apply(brits).Text);
        Assert.Equal(1, brits.State[carrier.Id].GrantedSpeedDice);
        Assert.Equal(SpeedGrant.Boost, brits.State[carrier.Id].SpeedGrants); // each ability once a round, on its own
    }

    [Fact]
    public void Recon_shows_a_hex_and_its_neighbours_and_spots_camouflage_there_this_round()
    {
        var game = NewGame(Factions.Soviet, Factions.Wehrmacht);
        Add(game, T1, Soviet.Conscripts, SpawnHex(game, T1));
        var hidden = Add(game, T2, Wehrmacht.Grenadiers, MapLibrary.At(8, 5));
        game.State.Put(game.State[hidden.Id] with { Stats = hidden.Stats with { Traits = UnitTraits.Camouflage } });
        Assert.DoesNotContain(hidden.Hex!.Value, Visibility.SeenByTeam(game.State, T1));
        Command(game, T1, SovietCommanders.EliteArtillery, 1);

        new UseCommanderAbility(T1, 1, Hexes: [MapLibrary.At(8, 4)]).Apply(game);

        var seen = Visibility.SeenByTeam(game.State, T1);
        Assert.Contains(hidden.Hex!.Value, seen);
        Assert.True(Combat.IsSpotted(game.State, game.State[hidden.Id], T1, seen));
        game.EndRound();
        Assert.DoesNotContain(hidden.Hex!.Value, Visibility.SeenByTeam(game.State, T1));
    }

    [Fact]
    public void Group_moves_round_buffs_speed_boosts_and_prone_last_one_round()
    {
        var okw = NewGame(Factions.Okw, Factions.Us);
        var volks = Add(okw, T1, Okw.Volksgrenadiers, MapLibrary.At(3, 5));
        var truck = Add(okw, T1, Okw.SupplyTruck, MapLibrary.At(3, 6));
        Command(okw, T1, OkwCommanders.Breakthrough, 3);
        new UseCommanderAbility(T1, 3).Apply(okw);
        Assert.Equal((1, 0), (okw.State[volks.Id].GrantedSpeedDice, okw.State[truck.Id].GrantedSpeedDice));
        Assert.Equal(1, okw.State.CommanderOf(T1)!.AbilityCp);

        var dak = NewGame(Factions.Dak, Factions.Us);
        var gun = Add(dak, T1, Dak.Flak88, MapLibrary.At(3, 5));
        var grens = Add(dak, T1, Dak.AssaultGrenadiers, MapLibrary.At(3, 6));
        Command(dak, T1, DakCommanders.DefensiveWarfare, 4);
        new UseCommanderAbility(T1, 4).Apply(dak);
        Assert.True(dak.State[gun.Id].Stats.Has(UnitTraits.Camouflage));
        Assert.Equal(1, dak.State[gun.Id].Stats.DefenseDice);
        Assert.False(dak.State[grens.Id].Stats.Has(UnitTraits.Camouflage));
        Assert.False(dak.State[gun.Id].IsAdjusted());
        dak.EndRound();
        Assert.False(dak.State[gun.Id].Stats.Has(UnitTraits.Camouflage));
        Assert.Equal(0, dak.State[gun.Id].Stats.DefenseDice);
        // A trait the unit got otherwise while the buff lasted stays when it ends.
        var pak = Add(dak, T1, Dak.Panzerjaeger, MapLibrary.At(3, 7)); // Panzerjaeger: Munitions 4, Camouflage (slot 2)
        dak.State.Put(dak.State[pak.Id] with { RoundBonus = new UpgradeEffect { Name = "buff", AddTraits = UnitTraits.Camouflage },
            Stats = pak.Stats with { Traits = pak.Stats.Traits | UnitTraits.Camouflage } });
        Purchasing.BuyUpgrade(dak, pak.Id, 2);
        dak.EndRound();
        Assert.True(dak.State[pak.Id].Stats.Has(UnitTraits.Camouflage));

        var brits = NewGame(Factions.British, Factions.Us);
        var carrier = Add(brits, T1, British.UniversalCarrier, MapLibrary.At(3, 5));
        Command(brits, T1, BritishCommanders.RoyalEngineer, 4);
        new UseCommanderAbility(T1, 4, carrier.Id).Apply(brits);
        Assert.Equal((carrier.Health - 1, 1), (brits.State[carrier.Id].Health, brits.State[carrier.Id].GrantedSpeedDice));
        Assert.NotNull(CommanderRules.WhyCannotUse(brits, T1, 4, carrier.Id)); // once a round

        var us = NewGame(Factions.Us, Factions.Wehrmacht);
        var rifles = Add(us, T1, UsForces.Riflemen, MapLibrary.At(3, 5));
        Command(us, T1, UsCommanders.Ranger, 2);
        Assert.Equal(4, CommandPoints.Limit(us.State[rifles.Id])); // Ranger Endurance Training
        new UseCommanderAbility(T1, 2, rifles.Id).Apply(us);
        var prone = us.State[rifles.Id];
        Assert.True(prone.Has(UnitStatus.Prone));
        Assert.Equal(0, CommandPoints.Available(prone));
        Assert.False(Retreat.CanRetreat(prone));
        var enemy = Add(us, T2, Wehrmacht.Grenadiers, MapLibrary.At(5, 5));
        Assert.Equal(2, Combat.PoolAgainst(us.State, prone, [new Hit(enemy, [new AttackDie(DamageType.AntiInfantry)])]).StaticDice);
        us.EndRound();
        Assert.False(us.State[rifles.Id].Has(UnitStatus.Prone));
    }

    [Fact]
    public void Exchanges_and_purchase_discounts_are_paid_for_in_the_supply_phase()
    {
        var okw = NewGame(Factions.Okw, Factions.Us);
        Command(okw, T1, OkwCommanders.Scavenge, 1);
        var before = Stock(okw, T1);
        new UseCommanderAbility(T1, 1, Option: 1).Apply(okw);
        Assert.Equal(before - new ResourceAmounts(2) + new ResourceAmounts(Munitions: 2), Stock(okw, T1));

        var us = NewGame(Factions.Us, Factions.Wehrmacht);
        Command(us, T1, UsCommanders.MobileSupport, 1);
        us.UpdateEconomy(T1, e => e with { FreeSpawns = 0 });
        Assert.Equal(UsForces.Riflemen.Cost, Purchasing.PriceOf(us, T1, UsForces.Riflemen));
        new UseCommanderAbility(T1, 1).Apply(us);
        Assert.Equal(UsForces.Riflemen.Cost - new ResourceAmounts(1), Purchasing.PriceOf(us, T1, UsForces.Riflemen));
        Assert.Equal(UsForces.WillysJeep.Cost, Purchasing.PriceOf(us, T1, UsForces.WillysJeep));
        us.EndRound();
        Assert.Equal(UsForces.Riflemen.Cost, Purchasing.PriceOf(us, T1, UsForces.Riflemen));
    }

    [Fact]
    public void Vehicles_on_one_chassis_share_its_limit()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        Command(game, T1, UsCommanders.Armor, 4);
        Add(game, T1, UsForces.Sherman, MapLibrary.At(3, 5));
        Assert.True(Purchasing.WithinLimits(game, T1, UsCommanders.EasyEight));
        Add(game, T1, UsCommanders.EasyEight, MapLibrary.At(3, 6));
        Assert.False(Purchasing.WithinLimits(game, T1, UsCommanders.EasyEight));
        Assert.False(Purchasing.WithinLimits(game, T1, UsForces.Sherman));
    }

    [Fact]
    public void A_recurring_free_unit_comes_back_whenever_none_is_in_play()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        Command(game, T1, UsCommanders.Ranger, 4);
        game.State.SetCommander(T1, game.State.CommanderOf(T1)! with { FreeUnits = [] });
        Assert.Equal([4], CommanderRules.DueFreeUnits(game, T1).Select(d => d.Tier));
        var major = CommanderRules.SpawnFreeUnit(game, T1, 4, UsForces.Major, SpawnHex(game, T1));
        Assert.Equal(2, major.PurchasedUpgrades.Length); // West Point Reserves: both upgrades
        Assert.Empty(CommanderRules.DueFreeUnits(game, T1));
        game.State.Remove(major.Id);
        Assert.Single(CommanderRules.DueFreeUnits(game, T1));
    }

    // ------------------------------------------------------------------ one Modelled commander per faction, with its unit

    [Fact]
    public void Okw_breakthrough_gives_panzerfusiliers_heroic_sacrifice_and_cheaper_panthers()
    {
        var game = NewGame(Factions.Okw, Factions.Us);
        var volks = Add(game, T1, Okw.Volksgrenadiers, MapLibrary.At(3, 5));
        Command(game, T1, OkwCommanders.Breakthrough, 2);

        Assert.Equal("Heroic Sacrifice", game.State[volks.Id].Upgrades[^1].Options[0].Name);
        var fusiliers = CommanderRules.SpawnFreeUnit(game, T1, 2, OkwCommanders.Panzerfusilier, SpawnHex(game, T1));
        Assert.Equal((4, 2, 1), (fusiliers.Stats.MaxHealth, fusiliers.Stats.MinRange, fusiliers.Stats.SpeedDice));
        Assert.Contains(OkwCommanders.Panzerfusilier, CommanderRules.UnitsFor(game.State, T1));
        // Heroic Sacrifice infantry get a Defense die when assaulting.
        Purchasing.BuyUpgrade(game, volks.Id, game.State[volks.Id].Upgrades.Length - 1);
        var assaulting = game.State[volks.Id].With(UnitStatus.Assaulting, true);
        var enemy = Add(game, T2, UsForces.Riflemen, MapLibrary.At(5, 5));
        Assert.Equal(assaulting.Stats.DefenseDice + 1, Combat.PoolAgainst(game.State, assaulting, [new Hit(enemy, [new AttackDie(DamageType.AntiInfantry)])]).StaticDice);
    }

    [Fact]
    public void Us_mobile_support_unlocks_the_priest()
    {
        var game = NewGame(Factions.Us, Factions.Wehrmacht);
        Command(game, T1, UsCommanders.MobileSupport, 4);
        Assert.Contains(UsCommanders.Priest, CommanderRules.UnitsFor(game.State, T1));
        var priest = Purchasing.Spawn(game, T1, UsCommanders.Priest, SpawnHex(game, T1), HexDirection.East);
        Assert.True(priest.Stats.Attacks.All(a => a.Indirect && a.Type == DamageType.HighExplosive));
        Assert.Contains(CommanderRules.FreeUnitChoices(game, T1, 1), p => p.IsWeaponTeam);
    }

    [Fact]
    public void British_special_weapons_unlocks_the_ap_sniper_and_the_crocodile()
    {
        var game = NewGame(Factions.British, Factions.Us);
        Command(game, T1, BritishCommanders.SpecialWeapons, 4);
        var sniper = CommanderRules.SpawnFreeUnit(game, T1, 1, BritishCommanders.ApSniper, SpawnHex(game, T1));
        Assert.True(sniper.Stats.Has(UnitTraits.Camouflage));
        Assert.Equal((3, 3), (sniper.Stats.MinRange, sniper.Stats.Range));
        var croc = CommanderRules.SpawnFreeUnit(game, T1, 4, BritishCommanders.Crocodile, SpawnHex(game, T1, 1), HexDirection.East);
        Assert.Equal(0, croc.Stats.Slow);
        Assert.Equal(2, croc.Stats.Attacks.Count(a => a.Type == DamageType.Flame && a.Fixed));
        Assert.Contains(BritishCommanders.ForwardEmplacement, CommanderRules.UnitsFor(game.State, T1));
    }

    [Fact]
    public void Soviet_ranged_tactics_gives_the_dshk_and_camouflaged_at_guns()
    {
        var game = NewGame(Factions.Soviet, Factions.Wehrmacht);
        var gun = Add(game, T1, Soviet.AtGun76, MapLibrary.At(3, 5));
        Command(game, T1, SovietCommanders.Ranged, 4);
        var dshk = CommanderRules.SpawnFreeUnit(game, T1, 2, SovietCommanders.DShK, SpawnHex(game, T1));
        Assert.True(dshk.Has(UnitStatus.NoFire)); // a weapon team spawns packed up
        Assert.True(dshk.Stats.Has(UnitTraits.MachineGun));
        Assert.True(game.State[gun.Id].Stats.Has(UnitTraits.Camouflage));
        Assert.Equal(Soviet.Sniper.Upgrades[1].Cost - 2, game.State.AddUnit(Soviet.Sniper, game.Setup[T1].Player, T1, SpawnHex(game, T1, 2)).Upgrades[1].Cost);
    }

    [Fact]
    public void Wehrmacht_festung_buys_osttruppen_in_pairs_and_the_tiger()
    {
        var game = NewGame(Factions.Wehrmacht, Factions.Us);
        Command(game, T1, WehrmachtCommanders.Festung, 2);
        Assert.Equal([2, 2], game.State.CommanderOf(T1)!.FreeUnits.ToArray());
        game.UpdateEconomy(T1, e => e with { FreeSpawns = 0 });

        var ost = Purchasing.Spawn(game, T1, WehrmachtCommanders.Osttruppen, SpawnHex(game, T1));

        Assert.Equal(3, game.State.CommanderOf(T1)!.FreeUnits.Length); // the second squad of the pair
        CommanderRules.SpawnFreeUnit(game, T1, 2, WehrmachtCommanders.Osttruppen, SpawnHex(game, T1, 1));
        Assert.True(ost.Stats.Has(UnitTraits.HeroicSacrifice));
        game.UpdateEconomy(T1, e => e with { Experience = 6, Tier = 3 });
        CommanderRules.Unlock(game, T1, 3);
        CommanderRules.Unlock(game, T1, 4);
        var tiger = CommanderRules.SpawnFreeUnit(game, T1, 4, WehrmachtCommanders.Tiger, SpawnHex(game, T1, 2), HexDirection.East);
        Assert.Equal((6, 1), (tiger.Stats.MaxHealth, tiger.Stats.DefenseDice));
    }

    [Fact]
    public void Dak_defensive_warfare_gives_panzerpioneers_bunkers_and_the_105_howitzer()
    {
        var game = NewGame(Factions.Dak, Factions.Us);
        Command(game, T1, DakCommanders.DefensiveWarfare, 4);
        Assert.Contains(DakCommanders.MgBunker, CommanderRules.UnitsFor(game.State, T1));
        var pio = CommanderRules.SpawnFreeUnit(game, T1, 2, DakCommanders.Panzerpioneer, SpawnHex(game, T1));
        Assert.Equal((5, 2), (pio.Stats.MaxHealth, pio.Stats.Wrenches));
        var howitzer = CommanderRules.SpawnFreeUnit(game, T1, 4, DakCommanders.Howitzer105, SpawnHex(game, T1, 1));
        Assert.True(howitzer.RequiresSetUp);
        Assert.True(howitzer.Has(UnitStatus.NoFire));
    }
}
