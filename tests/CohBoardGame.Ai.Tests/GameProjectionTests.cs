using Xunit.Abstractions;

namespace CohBoardGame.Ai.Tests;

/// <summary>
/// What a team can expect from the rest of the game (<see cref="GameProjection"/>), and picking a commander against it:
/// the map's income, the army it buys, scarcity, and the default for a map without resource points.
/// </summary>
public class GameProjectionTests(ITestOutputHelper output)
{
    private static readonly AiWeights W = AiWeights.Default with { Noise = 0 };

    private static Game New(MapEntry map, Faction left, Faction right)
    {
        var game = new Game(GameSetup.Create(map, left, right));
        foreach (var team in game.Setup.Teams)
            game.UpdateEconomy(team.Team, e => e with { FreeSpawns = 0 });
        return game;
    }

    [Fact]
    public void Each_map_s_income_and_army_by_side()
    {
        foreach (var map in Maps.All)
        {
            var game = New(map, Factions.Us, Factions.Wehrmacht);
            foreach (var team in game.Setup.Teams)
            {
                var p = GameProjection.Of(game, team.Team, W);
                output.WriteLine($"{map.Name} {team.Faction.Name}: income {p.Income.Manpower:0.0}/{p.Income.Fuel:0.0}/{p.Income.Munitions:0.0}, " +
                                 $"scarcity {p.Scarcity.Manpower:0.00}/{p.Scarcity.Fuel:0.00}/{p.Scarcity.Munitions:0.00}, slack {p.MunitionsSlack:0.0}, rounds {p.RoundsLeft}, " +
                                 $"heavies {p.ToCome.Where(c => c.Key.Type == UnitType.HeavyVehicle).Sum(c => c.Value):0.0}, other fuel units {p.ToCome.Where(c => c.Key.Cost.Fuel > 0 && c.Key.Type != UnitType.HeavyVehicle).Sum(c => c.Value):0.0}, others {p.ToCome.Where(c => c.Key.Cost.Fuel == 0).Sum(c => c.Value):0.0}");
                Assert.InRange(p.Income.Fuel, Game.BaseIncome.Fuel, 10);
            }
        }
    }

    [Fact]
    public void A_point_is_held_more_the_nearer_it_is_to_the_team_s_spawn()
    {
        Assert.Equal(0.5, GameProjection.HoldShare(5, 5, 1.5));
        Assert.True(GameProjection.HoldShare(2, 8, 1.5) > 0.75);
        Assert.Equal(1, GameProjection.HoldShare(2, 8, 1.5) + GameProjection.HoldShare(8, 2, 1.5), 6);
        Assert.Equal(0.5, GameProjection.HoldShare(2, 8, 0));
    }

    [Fact]
    public void A_map_with_less_fuel_gives_fewer_heavies_less_munitions_slack_and_scarcer_fuel()
    {
        var rich = New(Maps.Named("across-the-don"), Factions.Us, Factions.Wehrmacht);
        var poor = New(Maps.Named("trois-ponts"), Factions.Us, Factions.Wehrmacht);
        var team = rich.Setup.Team1.Team;
        // Trois Ponts has 4 Fuel icons, Across the Don 6.
        var a = GameProjection.Of(rich, team, W);
        var b = GameProjection.Of(poor, team, W);
        double Heavies(GameProjection p) => p.ToCome.Where(c => c.Key.Type == UnitType.HeavyVehicle).Sum(c => c.Value);
        Assert.True(b.Income.Fuel + b.Income.Munitions < a.Income.Fuel + a.Income.Munitions);
        Assert.True(GameProjection.MapIncome(poor, team, W).Fuel + GameProjection.MapIncome(poor, poor.Setup.Team2.Team, W).Fuel
                    < GameProjection.MapIncome(rich, team, W).Fuel + GameProjection.MapIncome(rich, rich.Setup.Team2.Team, W).Fuel);
        Assert.True(Heavies(b) < Heavies(a));
        Assert.True(b.Scarcity.Fuel > a.Scarcity.Fuel);
        Assert.True(b.MunitionsSlack < a.MunitionsSlack);
    }

    [Fact]
    public void More_fuel_buys_heavier_vehicles_and_less_makes_fuel_scarce()
    {
        var game = New(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var team = game.Setup.Team1.Team;
        game.UpdateEconomy(team, e => e with { Stockpile = new ResourceAmounts(Manpower: 6, Fuel: 0, Munitions: 6) });
        var low = GameProjection.Of(game, team, W);
        game.UpdateEconomy(team, e => e with { Stockpile = new ResourceAmounts(Manpower: 6, Fuel: 30, Munitions: 6) });
        var high = GameProjection.Of(game, team, W);
        double Heavies(GameProjection p) => p.ToCome.Where(c => c.Key.Type == UnitType.HeavyVehicle).Sum(c => c.Value);
        Assert.True(Heavies(high) > Heavies(low));
        Assert.True(low.Scarcity.Fuel > high.Scarcity.Fuel);
        Assert.True(low.ScarcityOf(UsForces.Sherman.Cost) > high.ScarcityOf(UsForces.Sherman.Cost));
    }

    [Fact]
    public void A_vehicle_commander_gains_on_an_infantry_one_as_fuel_grows()
    {
        var game = New(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var team = game.Setup.Team1.Team;
        game.UpdateEconomy(team, e => e with { Experience = 2 });
        var ai = new PurchasePlanner(W, new Random(1));
        double Edge()
        {
            CommanderRules.SetHand(game, team, [Commanders.EliteVehicleDoctrine, Commanders.InfantryDoctrine, UsCommanders.Ranger], drawn: true);
            var worths = ai.CommanderWorths(game, team).ToDictionary(c => c.Commander, c => c.Worth);
            game.State.SetHand(team, null);
            output.WriteLine(string.Join(", ", worths.Select(c => $"{c.Key.Name} {c.Value:0.0}")));
            return worths[Commanders.EliteVehicleDoctrine] - worths[Commanders.InfantryDoctrine];
        }
        game.UpdateEconomy(team, e => e with { Stockpile = new ResourceAmounts(Manpower: 6, Fuel: 0, Munitions: 6) });
        var poor = Edge();
        game.UpdateEconomy(team, e => e with { Stockpile = new ResourceAmounts(Manpower: 6, Fuel: 40, Munitions: 6) });
        var rich = Edge();
        Assert.True(rich > poor, $"{rich} > {poor}");
    }

    [Fact]
    public void A_map_without_resource_points_gets_the_library_average()
    {
        var known = Maps.All.SelectMany(m =>
        {
            var g = New(m, Factions.Us, Factions.Wehrmacht);
            return g.Setup.Teams.Select(t => GameProjection.MapIncome(g, t.Team, W).Fuel);
        }).Average();
        var test = TestBoard.New(); // one point, Victory only
        Assert.Equal(known, GameProjection.MapIncome(test, TestBoard.Us, W).Fuel, 6);
        Assert.True(known > Game.BaseIncome.Fuel);
    }

    [Fact]
    public void Every_commander_has_a_finite_worth_built_tier_by_tier_on_a_round_one_board()
    {
        foreach (var faction in new[] { Factions.Us, Factions.Wehrmacht, Factions.Soviet })
        {
            var game = New(Maps.All[0], faction, Factions.Okw);
            var team = game.Setup.Team1.Team;
            var spawn = game.State.Map.Tiles.Where(t => t.SpawnArea == team).Select(t => t.Coord).Take(3).ToList();
            var infantry = faction.Units.First(u => u.Type == UnitType.Infantry && u.Tier == 1 && !u.IsWeaponTeam);
            foreach (var hex in spawn)
                game.State.AddUnit(infantry, game.Setup[team].Player, team, hex);
            game.UpdateEconomy(team, e => e with { Experience = 2 });
            var ai = new PurchasePlanner(W, new Random(1));
            foreach (var commander in Commanders.DeckFor(faction).Where(c => c.IsModelled))
            {
                var detail = ai.CommanderWorthDetail(game, team, commander);
                output.WriteLine(detail);
                Assert.Contains("tier 1 ", detail);
            }
            var worths = ai.CommanderWorths(game, team);
            Assert.All(worths, c => Assert.True(c.Worth >= 0 && double.IsFinite(c.Worth)));
            output.WriteLine("");
        }
    }

    [Fact]
    public void Ap_dice_match_a_tank_army_and_ai_dice_an_infantry_one()
    {
        var tanks = new Dictionary<UnitType, double> { [UnitType.HeavyVehicle] = 0.7, [UnitType.Infantry] = 0.3 };
        var infantry = new Dictionary<UnitType, double> { [UnitType.Infantry] = 1 };
        Assert.Equal(1, GameProjection.AverageMix.Values.Sum(), 6);
        Assert.True(GameProjection.Matchup(DamageType.ArmorPiercing, tanks) > 1);
        Assert.True(GameProjection.Matchup(DamageType.ArmorPiercing, infantry) < GameProjection.Matchup(DamageType.ArmorPiercing, tanks));
        Assert.True(GameProjection.Matchup(DamageType.AntiInfantry, infantry) > GameProjection.Matchup(DamageType.AntiInfantry, tanks));
        Assert.Equal(1, GameProjection.Matchup(UsForces.Riflemen, new Dictionary<UnitType, double>()));
    }

    [Fact]
    public void The_enemy_s_commander_units_join_its_projected_army()
    {
        var game = New(Maps.All[0], Factions.Us, Factions.Wehrmacht);
        var enemy = game.Setup.Team2.Team;
        var tiger = WehrmachtCommanders.Festung.Units.Where(u => u.Type == UnitType.HeavyVehicle).ToList();
        Assert.NotEmpty(tiger);
        var plain = GameProjection.Of(game, enemy, W);
        var festung = GameProjection.Of(game, enemy, W, WehrmachtCommanders.Festung.Units);
        Assert.True(festung.Army.Keys.Intersect(tiger).Any());
        Assert.False(plain.Army.Keys.Intersect(tiger).Any());

        // The enemy's pick shows in how we see its army.
        var ai = new PurchasePlanner(W, new Random(1));
        CommanderRules.Choose(game, enemy, WehrmachtCommanders.Festung);
        Assert.Contains("enemy army", ai.CommanderWorthDetail(game, game.Setup.Team1.Team, UsCommanders.Ranger));
    }
}
