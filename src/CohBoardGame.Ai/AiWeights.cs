using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CohBoardGame.Ai;

/// <summary>
/// The knobs of the heuristic AI. Every number the AI uses to judge a position or a purchase is here, so they can be
/// tuned by hand or by self-play (see <c>CohBoardGame.Arena tune</c>). Values are in "resource points": roughly one
/// Manpower.
/// </summary>
public sealed record AiWeights
{
    // --------------------------------------------------------------- position (Evaluator)

    /// <summary>
    /// Value of one VP, however it comes: already scored, for a kill (either side's), from a Victory flag
    /// (<see cref="VictoryIncome"/>) or the Victory flag bonus. Every VP counts the same: it is what wins the game.
    /// </summary>
    public double VictoryPoint { get; init; } = 6;

    /// <summary>
    /// How much each later Supply Phase's VP from a Victory flag counts, against the one before: the chance the flag is
    /// still ours by then (1/3: the next round's VP counts a third, the one after a ninth; a flag taken early in the game
    /// is then worth 1.5 VP).
    /// </summary>
    [Share]
    public double FlagHold { get; init; } = 1 / 3.0;

    /// <summary>
    /// Not a knob: the value of +1 VP per round (a Victory flag): the VP it scores at the coming Supply Phase, and at
    /// each later one until the game probably ends (<see cref="GamePhase.RoundsLeft"/>) as likely as <see cref="FlagHold"/>
    /// makes it, each at <see cref="VictoryPoint"/>. In the last round a Victory flag is worth the 1 VP it scores.
    /// </summary>
    [JsonIgnore]
    public double VictoryIncome
    {
        get
        {
            var hold = Math.Clamp(FlagHold, 0, 0.99);
            var rounds = Math.Max(1, Phase?.RoundsLeft ?? double.PositiveInfinity);
            return VictoryPoint * (1 - Math.Pow(hold, rounds)) / (1 - hold);
        }
    }

    /// <summary>Value of +1 Manpower / Fuel / Munitions income per round.</summary>
    public double ManpowerIncome { get; init; } = 3;
    public double FuelIncome { get; init; } = 3.5;
    public double MunitionsIncome { get; init; } = 2;

    /// <summary>How much of a unit's value counts as board strength (its cost is the base).</summary>
    public double Material { get; init; } = 1;

    /// <summary>Share of a unit's value that depends on its health (the rest is kept while it lives).</summary>
    [Share]
    public double HealthShare { get; init; } = 0.6;

    /// <summary>Unspent resources, relative to their price in units (below 1 so the AI spends).</summary>
    [Share]
    public double Stockpile { get; init; } = 0.4;

    /// <summary>Pull of flags the team does not hold on its capturing units, scaled by the flag's income value.</summary>
    public double FlagPressure { get; init; } = 0.6;

    /// <summary>
    /// Each capturing unit can take one flag a round, so in the pull (<see cref="FlagPressure"/>) each pulls towards one
    /// flag: a unit standing on a flag it is taking pulls no other, and the rest are matched to the flags they draw
    /// the most to, best first. A flag left without a unit of its own still pulls the nearest one at this share (1: every
    /// unit pulls every flag near it, as before, so two squads would head for one flag and leave another).
    /// </summary>
    [Share]
    public double SharedFlagPull { get; init; } = 0.5;

    /// <summary>
    /// In the pull (<see cref="FlagPressure"/>), a capturing unit that cannot get onto the flag before this round's
    /// captures (its CP left, and turns left for the enemy) pulls it at this share. A flag taken this round beats standing
    /// a hex from a better one with no CP left: squads walked past a flag they could take to stop next to the Victory
    /// flag, and took nothing (as <see cref="SpawnLater"/> does for new units).
    /// </summary>
    [Share]
    public double LaterPull { get; init; } = 0.5;

    /// <summary>
    /// How much a flag counts by where it lies for the team (<see cref="FlagZone"/>): within
    /// <see cref="MapKnowledge.ZoneReach"/> steps of our Spawn Area (home), of the enemy's (enemy), or between them
    /// (contested). It multiplies what the flag is worth when holding it, its pull on capturers and the fight over it, for
    /// both teams alike (it is what the flag matters to us): home flags above the others make the AI defend, enemy flags
    /// above them make it raid. All 1: every flag by its income alone.
    /// </summary>
    [Bounds(0.25, 4)]
    public double HomeFlags { get; init; } = 1;

    /// <inheritdoc cref="HomeFlags"/>
    [Bounds(0.25, 4)]
    public double ContestedFlags { get; init; } = 1;

    /// <inheritdoc cref="HomeFlags"/>
    [Bounds(0.25, 4)]
    public double EnemyFlags { get; init; } = 1;

    /// <summary>The <see cref="HomeFlags"/>, <see cref="ContestedFlags"/> or <see cref="EnemyFlags"/> weight of a zone.</summary>
    public double FlagsIn(FlagZone zone) => zone switch
    {
        FlagZone.Home => HomeFlags,
        FlagZone.Enemy => EnemyFlags,
        _ => ContestedFlags,
    };

    /// <summary>Weight of the damage each side expects to deal if the Damage Phase came now.</summary>
    public double ExpectedExchange { get; init; } = 0.8;

    /// <summary>Extra worry about our own losses in that exchange (above 1: cautious).</summary>
    public double LossAversion { get; init; } = 1.15;

    /// <summary>
    /// Share of a unit's value counted as lost when the enemy can reach its hex before the next Damage Phase with
    /// enough dice to destroy it (less if the dice would only hurt it).
    /// </summary>
    public double Exposure { get; init; } = 0.45;

    /// <summary>
    /// How the score changes caution: <see cref="Exposure"/> and <see cref="LossAversion"/> are multiplied by
    /// e^(LeadCaution × lead), the lead being our VP margin over the VP the leader still needs to win (between -1 and 1).
    /// Ahead, the AI risks less; behind, it takes the chances it needs. 0: the score does not change caution.
    /// </summary>
    [Bounds(0, 3)]
    public double LeadCaution { get; init; } = 0.7;

    /// <summary>
    /// Next round's reach: enemy value our units could hit after moving, minus ours the enemy could (per resource point).
    /// Gets idle units and loaded transports moving towards the fight.
    /// </summary>
    public double Engagement { get; init; } = 0.015;

    /// <summary>
    /// Enemy units that can move into range of a hex per remaining enemy turn (a team has only 3 CP a turn): the strongest
    /// this many per turn count towards the danger there.
    /// </summary>
    public double ThreatMovers { get; init; } = 1;

    /// <summary>
    /// How much an enemy that must move to hit a heavy vehicle, and now stands in its front arc, counts as firing into its
    /// Frontal Armor (it may drive round to the flank). Enemies that can fire from where they stand count in full.
    /// </summary>
    [Share]
    public double FrontFromMovers { get; init; } = 0.5;

    /// <summary>How much weapon teams count as flag capturers (they belong behind the line, set up).</summary>
    public double WeaponTeamCapture { get; init; } = 0.3;

    /// <summary>Value of a weapon team being set up with something worth shooting in its arc (per resource point of targets).</summary>
    public double ArcCoverage { get; init; } = 0.15;

    /// <summary>
    /// The same for a heavy vehicle's fixed guns (they fire only into its front arc; its turret fires all round): enemy
    /// value inside their arc and range, per resource point of targets.
    /// </summary>
    public double FixedGunArc { get; init; } = 0.15;

    /// <summary>Bonus for Infantry standing in cover against the enemy (per static cover die).</summary>
    public double Cover { get; init; } = 0.6;

    /// <summary>
    /// <see cref="Cover"/> for Infantry in an intact bunker (BLD-8), per cover die: it starts as a house's, and the bunker's
    /// +1 AP die counts in the expected fire. Training may find a bunker worth more.
    /// </summary>
    [NeedsMap(MapFeature.Bunkers)]
    public double BunkerCover { get; init; } = 0.6;

    /// <summary>A passenger near the enemy counts as standing in this many cover dice (it cannot be targeted at all).</summary>
    public double PassengerCover { get; init; } = 2;

    /// <summary>
    /// Chance an enemy unit that can still act this round moves out of our fire before the Damage Phase (it discounts
    /// the damage we expect to deal it).
    /// </summary>
    [Share]
    public double Evasion { get; init; } = 0.4;

    /// <summary>Chance enemy Infantry escapes our fire in the final retreat step (they can always retreat for free, at a price).</summary>
    [Share]
    public double RetreatEvasion { get; init; } = 0.15;

    /// <summary>The same for our own units that we can still move later this round (kept small: dodging costs CP).</summary>
    [Share]
    public double OwnEvasion { get; init; } = 0.15;

    /// <summary>Value of each action our units can still use later this round (keeps options open, splits moves).</summary>
    public double Flexibility { get; init; } = 0.1;

    /// <summary>
    /// While more turns may follow this round, the cost of putting several CP into one unit rather than spreading them
    /// (per unit, CP spent × (CP spent − 1): the first CP of each unit is free, a third costs 4 more). Moving many units
    /// a little keeps each of them able to follow up later in the round, and gives the enemy more to answer.
    /// </summary>
    [Bounds(0, 0.5)]
    public double Spread { get; init; } = 0.05;

    /// <summary>
    /// Not a knob: in the game's first this many rounds <see cref="Spread"/> is off. The opening is a race for the flags:
    /// a squad three hexes from one needs all of a turn's CP, and spreading them left squads a hex short when the round
    /// ended. A turn's CP then go into one unit until it gets where it is going, the rest (if it has CP to spare) to the next.
    /// </summary>
    public int OpeningRounds { get; init; } = 2;

    /// <summary>Value of a set-up machine gun covering a flag (per point of the flag's income value): Overwatch and pins deny it.</summary>
    public double MachineGunDenial { get; init; } = 0.5;

    /// <summary>
    /// Value of any other set-up weapon (mortar, AT gun, emplacement) covering a flag, per point of its income value: set
    /// up early where it can stay and cover the fight.
    /// </summary>
    public double WeaponFlagCover { get; init; } = 0.2;

    /// <summary>Value per hex a set-up machine gun covers (area denial against infantry).</summary>
    public double MachineGunArea { get; init; } = 0.03;

    /// <summary>
    /// Value of barbed wire (against infantry) or a tank trap (against vehicles) on a flag we hold, per point of its income
    /// value: the enemy must assault and put 2 damage on the hex to take it.
    /// </summary>
    public double Fortify { get; init; } = 0.35;

    /// <summary>When the game will likely end this round, units count this much (VP are all that is left).</summary>
    [Share]
    public double EndgameMaterial { get; init; } = 0.5;

    // --------------------------------------------------------------- game phase (GamePhase, AtPhase)

    /// <summary>
    /// VP each team is expected to score per round from kills, on top of its Victory flag income (to estimate how many
    /// rounds the game has left).
    /// </summary>
    public double KillsPerRound { get; init; } = 1.5;

    /// <summary>
    /// How many rounds before the last one the endgame mode starts to take over (it is full in the round the game will
    /// likely end; with 1, half of it applies when the end is 1.5 rounds away).
    /// </summary>
    public double EndgameRamp { get; init; } = 1;

    /// <summary>
    /// Over how many rounds before the end resources lose their value: a resource collected now buys a unit in this
    /// Supply Phase that fights the next round, so in the last round resources (income, stockpiles, XP) are worthless.
    /// </summary>
    public double ResourceHorizon { get; init; } = 2;

    /// <summary>In the endgame a VP (from a kill, a Victory flag or the Victory flag bonus) is worth this many times more.</summary>
    public double EndgameVictory { get; init; } = 2;

    /// <summary>
    /// In the endgame, how much a unit's exposure also counts the VP the enemy scores for destroying it (so units are
    /// only risked for a better VP trade).
    /// </summary>
    public double ExposureKillVp { get; init; } = 1;

    /// <summary>
    /// Our share of the threat both teams put on each flag (dice against the Infantry that would take it, or the army
    /// the enemy has: <see cref="ThreatMix"/>), by what the
    /// flag is worth to both: units with a flag in range (MGs, snipers, mortars covering Victory flags) make it hard for
    /// the enemy to take, and units far behind add little until they move up.
    /// </summary>
    public double Presence { get; init; } = 0.25;

    /// <summary>How much a unit that must move before the flag is in range counts towards it, divided by rounds² past one.</summary>
    public double ThreatMove { get; init; } = 0.5;

    /// <summary>Extra threat of a machine gun on a flag (its pins and Overwatch stop Infantry taking it), as a share.</summary>
    public double ThreatPins { get; init; } = 0.5;

    /// <summary>
    /// How much a unit's threat on a flag follows the enemy army it faces (0: its dice against Infantry only, the units
    /// that take flags; 1: against the enemy's units as they are, each type by its share of their value). An anti-tank
    /// unit facing an army of vehicles then counts for what it can do to them, and moves up instead of idling at its spawn.
    /// </summary>
    [Share]
    public double ThreatMix { get; init; } = 1;

    /// <summary>
    /// The Victory flag bonus (3 VP to the team holding the most Victory flags when the game ends), as the endgame nears:
    /// how much the AI fights for the majority.
    /// </summary>
    public double FlagMajority { get; init; } = 1;

    // --------------------------------------------------------------- flags: speed, need, denial

    /// <summary>
    /// How much a capturing unit's speed shortens its way to a flag (0: steps count alike for all; 1: a unit moving
    /// twice as far per round is half as far away). A passenger rides its transport's moves, then walks its own.
    /// </summary>
    public double SpeedPressure { get; init; } = 1;

    /// <summary>
    /// For flags the enemy holds, how much of their value to the enemy adds to the pull on our capturers (taking a flag
    /// gives us its income and takes it from them).
    /// </summary>
    public double PressureDenial { get; init; } = 1;

    /// <summary>
    /// How much a resource's value to a team follows its need for it (0: fixed values; 1: fully): a resource the team's
    /// faction spends much of but collects little of is worth more to it, and taking that flag from it hurts it more.
    /// </summary>
    [Share]
    public double ResourceNeed { get; init; } = 0.5;

    /// <summary>
    /// How much wire and tank traps on a flag count by the enemy units that could actually come for it soon (0: by the
    /// share of the enemy army they stop, wherever it is).
    /// </summary>
    [Share]
    public double FortifyReach { get; init; } = 1;

    /// <summary>
    /// Purchases: how much a capturing unit is worth more for its speed (Kubelwagen, Jeep, a fast transport for
    /// Infantry): the capture value scales with (moves per round / 3) to this power, and a speed upgrade on a capturer
    /// counts the flags it brings into one round's reach.
    /// </summary>
    public double CapturerSpeed { get; init; } = 1;

    /// <summary>
    /// Purchases: how much a new unit's spawn hex is chosen by the flags it can reach in the next round (its full moves,
    /// for a passenger its transport's too), worth up to this many steps closer for the most valuable one.
    /// </summary>
    public double SpawnReach { get; init; } = 3;

    /// <summary>Not a knob: the phase these weights were adjusted for by <see cref="AtPhase"/> (null: not adjusted).</summary>
    [JsonIgnore]
    public GamePhase? Phase { get; init; }

    /// <summary>
    /// Not a knob: the share of a unit's price its damage counts for, set by <see cref="AtPhase"/> (less in the endgame;
    /// a kill still scores its VP in full).
    /// </summary>
    [JsonIgnore]
    public double UnitWorth { get; init; } = 1;

    /// <summary>The weights adjusted for how near the end this game is (unchanged if already adjusted).</summary>
    public AiWeights ForGame(Game game) => Phase is null ? AtPhase(GamePhase.Of(game, this)) : this;

    /// <summary>
    /// The weights adjusted for how near the end the game is: resources (income, stockpiles, XP, and saving instead of
    /// buying) lose their value over the last rounds; in the endgame VP count more (all of them alike: scored, from kills,
    /// from Victory flags) and units count less for themselves.
    /// </summary>
    public AiWeights AtPhase(GamePhase phase)
    {
        var e = Math.Clamp(phase.Endgame, 0, 1);
        var r = Math.Clamp(phase.ResourceShare, 0, 1);
        if (e <= 0 && r >= 1)
            return this with { Phase = phase };
        var vp = VictoryPoint * (1 + (Math.Max(1, EndgameVictory) - 1) * e);
        var worth = 1 - (1 - Math.Clamp(EndgameMaterial, 0, 1)) * e;
        return this with
        {
            Phase = phase,
            ManpowerIncome = ManpowerIncome * r,
            FuelIncome = FuelIncome * r,
            MunitionsIncome = MunitionsIncome * r,
            Stockpile = Stockpile * r,
            ExperienceGain = ExperienceGain * r,
            PurchaseThreshold = PurchaseThreshold * r,
            VictoryPoint = vp,
            Material = Material * worth,
            UnitWorth = worth,
        };
    }

    // --------------------------------------------------------------- damage (Targeting)

    /// <summary>
    /// What a sure kill is worth, on top of what the exchange counts it for: the unit (and any passenger) off the board
    /// and its VP, times its kill chance and the chance it stays to be shot (it can no longer move away or retreat),
    /// squared, so a sure kill counts in full and a coin flip a quarter. Ours count against. A sure kill is banked; a
    /// possible one the enemy can still deny.
    /// </summary>
    public double SureKill { get; init; } = 0.5;

    /// <summary>Value of the 1 XP for each different enemy unit damaged.</summary>
    public double ExperienceGain { get; init; } = 0.7;

    /// <summary>How much damage to our own units (HE Splash) counts against a target choice, relative to enemy damage.</summary>
    public double FriendlyFire { get; init; } = 1.2;

    /// <summary>Value of pinning an enemy, per attack die it then cannot use.</summary>
    public double Pin { get; init; } = 1.2;

    /// <summary>
    /// Value per point of expected HE or Flame damage to a building an enemy stands in (BLD-5): its cover goes sooner.
    /// Against our own building (HE Splash), times <see cref="FriendlyFire"/>.
    /// </summary>
    [NeedsMap(MapFeature.Buildings)]
    public double BuildingDamage { get; init; } = 0.5;

    /// <summary>
    /// Value of bringing down a building an enemy stands in (BLD-6), scaled by how sure the damage is to reach its health:
    /// the unit retreats out of it (it cannot capture this round) and loses the building's cover.
    /// </summary>
    [NeedsMap(MapFeature.Buildings)]
    public double BuildingFall { get; init; } = 3;

    /// <summary>
    /// Shooting down an empty building (BLD-5, BLD-6) the enemy is likelier to use than we are: its cover drops to a
    /// destroyed building's (3 dice to 1; a bunker also loses its AP die). Per cover die lost, valued as
    /// <see cref="Cover"/> (<see cref="BunkerCover"/>) against <see cref="ExpectedExchange"/>, times how much nearer the
    /// enemy's Infantry are to it than ours (0 to 1), credited per point of its health the shots take. Destroyed buildings
    /// still block sight (LOS-1), so it opens no lines.
    /// </summary>
    [NeedsMap(MapFeature.Buildings)]
    public double BuildingDenial { get; init; } = 1;

    /// <summary>Value of clearing enemy wire or tank traps from a flag we want (per point of its income value), or from a hex we assault.</summary>
    public double DefenseRemoval { get; init; } = 0.4;

    /// <summary>
    /// Value of shooting away wire or tank traps that lengthen our units' way to the flags we want: per point of a
    /// flag's income value, by how much closer our nearest unit gets to it, less what it opens up for the enemy. 1
    /// values it as the Evaluator values that pull (<see cref="FlagPressure"/> against <see cref="ExpectedExchange"/>).
    /// </summary>
    public double RouteClearing { get; init; } = 1;

    /// <summary>
    /// Extra steps a hex with wire or a tank trap that stops the unit costs on its way to a flag (<see cref="Routes"/>):
    /// about a round to assault or shoot it clear.
    /// </summary>
    public double DefenseDetour { get; init; } = 3;

    // --------------------------------------------------------------- moves (Maneuver)

    /// <summary>
    /// A move must improve the position by this much, or the unit keeps its CP. Capped at 0.5: self-play pushed the
    /// Wehrmacht's to 1.9, and it then passed turn after turn with its reserves at home. Against another AI waiting pays;
    /// against people, units that move out put pressure on them (and bait mistakes).
    /// </summary>
    [Bounds(0, 0.5)]
    public double MinimumGain { get; init; } = 0.15;

    /// <summary>Random noise added to each move's score, so games differ.</summary>
    public double Noise { get; init; } = 0.1;

    /// <summary>Infantry at or below this share of health may retreat when threatened.</summary>
    [Share]
    public double RetreatHealth { get; init; } = 0.34;

    /// <summary>
    /// Picking an Operation: the option closest to this times the turns the team wants (above 1 asks for more turns
    /// than it needs, below 1 for fewer).
    /// </summary>
    public double OperationTurns { get; init; } = 1;

    // --------------------------------------------------------------- purchases

    /// <summary>
    /// Weight of the enemy value a new unit helps deal with (on the board now, with diminishing returns), per resource
    /// spent.
    /// </summary>
    public double PowerPerCost { get; init; } = 14;

    /// <summary>How much vehicles the enemy could field soon count, as a share of their value.</summary>
    [Share]
    public double FutureThreat { get; init; } = 0.35;

    /// <summary>Bonus for units that can capture flags while the team has few of them for the flags it lacks.</summary>
    public double Capturers { get; init; } = 1.5;

    /// <summary>Desire for the next Tier Building, scaled by how much better its units are than what is unlocked.</summary>
    public double NextTier { get; init; } = 7;

    /// <summary>
    /// How much a Tier Building's desire drops per round of income its best unit would still need once the building is
    /// paid for: desire / (1 + TierWait × rounds). Keeps a Tier 3 from going up on 1 fuel a round.
    /// </summary>
    public double TierWait { get; init; } = 0.5;

    /// <summary>
    /// How much a unit's dice count against an enemy, by how sure it is they will meet: already in range, in range
    /// after our move, only if both move towards each other, or further.
    /// </summary>
    public double ReachNow { get; init; } = 1;
    public double ReachOneMove { get; init; } = 0.6;
    public double ReachBothMove { get; init; } = 0.3;
    public double ReachLater { get; init; } = 0.1;

    /// <summary>Weight of what an upgrade does for the unit next round, per resource spent.</summary>
    public double UpgradePerCost { get; init; } = 8;

    /// <summary>
    /// How much the enemy's reach on a unit (expected damage over its health, at most 1) cuts what an upgrade adds to
    /// it: a unit likely to die before it fires again gets little from more guns. Upgrades that protect it don't drop.
    /// </summary>
    public double UpgradeRisk { get; init; } = 0.7;

    /// <summary>Extra fighting power per point of range above 2.</summary>
    public double RangeValue { get; init; } = 0.08;

    /// <summary>
    /// Weapon teams' power is scaled by this: they need CP to set up, fire only into an arc and are fragile.
    /// </summary>
    public double WeaponTeamPower { get; init; } = 0.7;

    /// <summary>Extra value of a machine gun per enemy Infantry share, halved for each MG we already have (area denial, pins).</summary>
    public double MachineGunValue { get; init; } = 2;

    /// <summary>
    /// Extra lifetime of a camouflaged unit (a share of its normal one): it can only be shot by enemies next to it or by
    /// Spots-Camo units.
    /// </summary>
    [Bounds(0, 3)]
    public double CamouflageLife { get; init; } = 0.8;

    /// <summary>
    /// Extra lifetime of a unit with more range than much of the enemy army (a share of its normal one, times the share
    /// of enemy dice on units of shorter range): a sniper or a mortar fires from where most guns cannot fire back.
    /// </summary>
    [Bounds(0, 3)]
    public double Standoff { get; init; } = 0.5;

    /// <summary>
    /// Value of a unit that sees further than most (per hex of Sight above 2, at most <see cref="SpotterSight"/>) for each
    /// point of our fire that needs a spotter: the dice of our units that reach past what they see themselves (mortars, a
    /// Major), each by the share of its range beyond its own sight.
    /// </summary>
    public double SpotterValue { get; init; } = 0.5;

    /// <summary>How many hexes of Sight above 2 count for <see cref="SpotterValue"/> at most.</summary>
    public double SpotterSight { get; init; } = 2;

    /// <summary>
    /// For <see cref="Standoff"/>: the share of the enemy's fire a longer-ranged unit is taken to outrange while the enemy
    /// has no units on the board to tell.
    /// </summary>
    [Share]
    public double OutrangedUnknown { get; init; } = 0.5;

    /// <summary>
    /// Extra lifetime of a unit the enemy can barely hurt, now or with the best answer it can buy by next round (a tank
    /// while the enemy has no anti-tank weapon unlocked or affordable): times how much less the enemy's fire, with that
    /// answer, does to its type than to Infantry.
    /// </summary>
    [Bounds(0, 3)]
    public double Unanswered { get; init; } = 0.5;

    /// <summary>
    /// Extra lifetime of Infantry that will spawn into one of our empty transports (a share of its normal one): a passenger
    /// cannot be targeted, yet fires out, and rides fast.
    /// </summary>
    [Bounds(0, 3)]
    public double PassengerLife { get; init; } = 0.6;

    /// <summary>
    /// Value of a transport for each of our Infantry that could ride in it (no free transport yet): it protects the
    /// passenger and turns it into a fast firing platform. Ranged Infantry (snipers) count more.
    /// </summary>
    public double TransportValue { get; init; } = 0.8;

    /// <summary>
    /// When choosing a spawn hex, a flag the unit cannot reach in the coming round counts this much (times (moves/steps)²):
    /// a flag taken this round beats creeping towards a better one (the starting squads take the flags near the Spawn
    /// Area in round 1, not the Victory flag one step too far).
    /// </summary>
    public double SpawnLater { get; init; } = 0.35;

    /// <summary>A second weapon team among the three starting Infantry counts this much (one is usually right).</summary>
    [Share]
    public double StartingWeaponTeams { get; init; } = 0.35;

    /// <summary>
    /// Penalty for an emplacement the enemy can reach (it cannot move or retreat, so it is picked off over the rounds:
    /// its price plus a VP for them), relative to its price.
    /// </summary>
    public double EmplacementRisk { get; init; } = 2;

    /// <summary>How much that risk also shortens an emplacement's useful life (scales down its fighting value; 0 to 1).</summary>
    [Share]
    public double EmplacementFragility { get; init; } = 0.3;

    /// <summary>Value of building an emplacement on a flag (it captures it), per point of the flag's income value.</summary>
    public double EmplacementOnFlag { get; init; } = 0.8;

    /// <summary>Late in the game, fast units and flag takers gain this share of their score (slow ones lose it).</summary>
    [Share]
    public double LateGameMobility { get; init; } = 0.3;

    /// <summary>Do not buy anything that scores below this; save instead.</summary>
    public double PurchaseThreshold { get; init; } = 2.5;

    /// <summary>
    /// How much cheaper a resource the team has piled up counts when buying (<see cref="ResourcePrices"/>; 0: always its
    /// worth). A team short of Manpower but rich in Munitions then spends them on upgrades instead of hoarding them, and
    /// picks the units that cost what it has spare.
    /// </summary>
    public double SurplusPricing { get; init; } = 1;

    /// <summary>Each unit of the same kind already owned makes another one less attractive by this factor.</summary>
    [Share]
    public double Variety { get; init; } = 0.85;

    // --------------------------------------------------------------- OKW Tier Buildings, spawn discounts (OKW, DAK)

    /// <summary>
    /// OKW Tier Buildings are a supply truck converted into an emplacement on its hex: how much the site counts (the
    /// emplacement's own guns, a flag it holds, the risk of losing it, how far forward its units spawn) next to the
    /// desire for the tier itself.
    /// </summary>
    public double TierSite { get; init; } = 1;

    /// <summary>
    /// Value of a forward spawn point (an OKW Tier Building) per step it saves the units of its tier on their way to the
    /// flags we want, after their Slowed first round (counted up to 4 steps).
    /// </summary>
    public double TierForward { get; init; } = 0.6;

    /// <summary>
    /// Desire to rebuild a destroyed OKW Tier Building. Its tier stays unlocked, so the site counts on top of this: a
    /// rebuild needs a good one.
    /// </summary>
    public double TierRebuild { get; init; } = 1.5;

    /// <summary>
    /// A supply truck bought to become a Tier Building: this share of the building's desire (truck included in its cost)
    /// is added to the truck, less what converting a truck already on the map would score.
    /// </summary>
    [Share]
    public double TierTruck { get; init; } = 0.8;

    /// <summary>
    /// Maneuver: pull of the best-placed supply truck towards a better site for the Tier Building the team can pay for at
    /// the coming Supply Phase (per point of site value).
    /// </summary>
    public double TierSitePull { get; init; } = 0.5;

    /// <summary>Cost of converting a truck that carries a passenger (it is forced out and retreats), against an empty one.</summary>
    public double TierUnload { get; init; } = 1;

    /// <summary>Site penalty for a Tier Building on one of our Spawn Area hexes: new units cannot appear there any more.</summary>
    public double TierSpawnBlock { get; init; } = 1;

    /// <summary>
    /// A truck is not converted yet when it could drive to a site this much better (in site value) next round and the
    /// building's units cannot be bought this round anyway (it is converted at the next Supply Phase instead).
    /// </summary>
    public double TierPatience { get; init; } = 1;

    /// <summary>
    /// Purchases: value of each resource point a transport's spawn discount saves (SdKfz 250: Infantry spawned into it
    /// cost less), added to the transport when Infantry can follow it this round, and to the spawn hex inside it.
    /// </summary>
    public double SpawnDiscount { get; init; } = 1;

    // --------------------------------------------------------------- commanders (CMD-1 to CMD-5): one knob per effect type

    /// <summary>Weight of a commander tier's value per XP, against XP upgrades (which count by <see cref="UpgradePerCost"/>).</summary>
    public double CommanderTier { get; init; } = 1;

    /// <summary>Rounds a tier's lasting effect is counted for (at most the rounds the game probably has left).</summary>
    public double CommanderHorizon { get; init; } = 2;

    /// <summary>
    /// Saving XP for the next commander tier: an XP upgrade waits while it scores below this share of the tier (per XP),
    /// until the tier is bought.
    /// </summary>
    public double CommanderSaving { get; init; } = 1;

    /// <summary>
    /// A stat change that raises a unit's CP limit (4 CP Infantry, Ranger Endurance Training): what an extra CP a round is
    /// worth to the unit, as a share of a Speed Die's mobility (it adds no CP to the team's turns).
    /// </summary>
    public double FourCpValue { get; init; } = 0.6;

    /// <summary>
    /// No Fire production (a <c>Production</c> effect): value of a producing unit's extra resource this Supply Phase (per
    /// point of its income value), against the fire it gives up and the flags it could neutralize instead.
    /// </summary>
    public double ProductionValue { get; init; } = 1;

    /// <summary>Lasting stat changes and free upgrades (<c>StatChange</c>, <c>FreeUpgrade</c>): weight of what they do for the units.</summary>
    public double CommanderStatValue { get; init; } = 1;

    /// <summary>New and changed upgrades (<c>ExtraUpgrade</c>, <c>UpgradeChange</c>): weight of what they offer the units on the board.</summary>
    public double CommanderUpgradeValue { get; init; } = 0.5;

    /// <summary>Cheaper units and Tier Buildings (<c>PriceChange</c>): weight of the expected saving.</summary>
    public double CommanderPriceValue { get; init; } = 1;

    /// <summary>Situational Defense dice (<c>SituationalDefense</c>): weight of the dice for the units in that situation now.</summary>
    public double CommanderDefenseValue { get; init; } = 1;

    /// <summary>Access to commander units (<c>UnitAccess</c>), as a share of the best one's price, when it can be paid for soon.</summary>
    public double CommanderUnitAccess { get; init; } = 0.4;

    /// <summary>Spawning elsewhere (<c>SpawnOption</c>, e.g. paratroopers), as a share of the best unit's price.</summary>
    public double CommanderSpawnValue { get; init; } = 0.3;

    /// <summary>Paid ability <c>SpeedBoost</c>: weight of the move it gives a unit (its two best uses a round).</summary>
    public double SpeedBoostValue { get; init; } = 1;

    /// <summary>Paid ability <c>GroupMove</c>: weight of the move it gives every unit of the kind.</summary>
    public double GroupMoveValue { get; init; } = 1;

    /// <summary>Paid ability <c>Strike</c>: weight of the enemy value its dice are expected to take.</summary>
    public double StrikeValue { get; init; } = 1;

    /// <summary>Strikes: the chance a unit that can move is still on the targeted hex in the Damage Phase.</summary>
    [Share]
    public double StrikeStayChance { get; init; } = 0.4;

    /// <summary>Paid ability <c>Recon</c>: weight of the hidden enemy value it reveals to units that can reach it.</summary>
    public double ReconValue { get; init; } = 1;

    /// <summary>Paid ability <c>RoundBuff</c>: weight of the Defense and Camouflage it gives the units of the kind for the round.</summary>
    public double RoundBuffValue { get; init; } = 1;

    /// <summary>Paid ability <c>Prone</c>: weight of the heavy cover for units in danger.</summary>
    public double ProneValue { get; init; } = 1;

    /// <summary>
    /// Paid ability <c>Smoke</c>: weight of how much better the Damage Phase goes with a unit's hex smoked (the enemy's fire
    /// it stops, less our own); 0: never smoke. Also weighs the tier when unlocking it.
    /// </summary>
    public double SmokeValue { get; init; } = 1;

    /// <summary>Paid ability <c>Smoke</c>, when unlocking its tier: the share of a unit's danger a round that smoke is expected to stop.</summary>
    [Share]
    public double SmokeShare { get; init; } = 0.3;

    /// <summary>Paid ability <c>Exchange</c>: weight of a trade's gain by the team's resource needs.</summary>
    public double ExchangeValue { get; init; } = 1;

    /// <summary>Paid ability <c>PurchaseDiscount</c>: weight of the expected saving on this Supply Phase's purchases.</summary>
    public double PurchaseDiscountValue { get; init; } = 1;

    /// <summary>What one team CP spent on an ability is worth (it is not spent on a move), in resource points.</summary>
    public double AbilityCpWorth { get; init; } = 1;

    /// <summary>What one point of a unit's Health spent on an ability (Emergency War Speed) is worth, in resource points.</summary>
    public double AbilityHealthWorth { get; init; } = 2;

    /// <summary>Paid ability <c>SpeedBoost</c>: how many units a round it is expected to boost (its best uses count).</summary>
    [Bounds(1, 4)]
    public double SpeedBoostUses { get; init; } = 2;

    /// <summary>Paid ability <c>Prone</c>: the share of the round's danger a prone unit is expected to sit out.</summary>
    [Share]
    public double ProneShare { get; init; } = 0.3;

    /// <summary>Paid ability <c>PurchaseDiscount</c>: units of the kind expected to be bought in a Supply Phase it is used in.</summary>
    public double DiscountBuys { get; init; } = 1.5;

    /// <summary>Paid ability <c>PurchaseDiscount</c>: at most this many purchases counted towards using it now.</summary>
    [Bounds(1, 6)]
    public double DiscountMaxBuys { get; init; } = 3;

    /// <summary>Paid ability <c>Recon</c>: the share of a hidden enemy unit's value that seeing it is worth.</summary>
    [Share]
    public double ReconShare { get; init; } = 0.25;

    /// <summary>A recurring free unit ("whenever you do not have one in play") counts this many times a one-off free unit.</summary>
    public double RecurringFreeUnit { get; init; } = 1.5;

    /// <summary>Share of a free commander unit's price that its tier counts.</summary>
    [Share]
    public double FreeUnitValue { get; init; } = 0.8;

    /// <summary>Paid ability <c>Heal</c> (healing and repair for Munitions): weight against Munitions upgrades.</summary>
    public double HealValue { get; init; } = 1;

    /// <summary>
    /// How much the health our Wrenches will restore at the end of the round counts (SUP-12), as a share of the unit value
    /// it brings back: a damaged vehicle next to an engineer, or an engineer next to it. Below 1: the round may still move
    /// them apart, or the Damage Phase destroy one.
    /// </summary>
    [Share]
    public double RepairValue { get; init; } = 0.5;

    /// <summary>
    /// Choosing repairs (SUP-12): how much more a Wrench counts on a unit the enemy can reach, by the share of its health
    /// that reach would take (0: only the unit's value decides).
    /// </summary>
    [Bounds(0, 3)]
    public double RepairThreat { get; init; } = 1;

    /// <summary>Special rule Elite Vehicle (Elite Vehicle Doctrine tier 1): weight of the Defense die a vehicle gains for its Speed Dice.</summary>
    public double EliteSwap { get; init; } = 1;

    /// <summary>
    /// How much the Speed Dice an Elite Vehicle loses count against the swap (their mobility value: nothing once the
    /// vehicle is in position near the fighting).
    /// </summary>
    public double EliteMobilityLoss { get; init; } = 1;

    /// <summary>Special rule Panther Advance (Elite Vehicle Doctrine tier 4): value per round with the Command Panther in play.</summary>
    public double AdvanceValue { get; init; } = 1;

    /// <summary>No Fire production: the share of the time an Infantry unit on a flag is expected to produce rather than fight.</summary>
    [Share]
    public double ProductionShare { get; init; } = 0.5;

    /// <summary>Paid healing and repair tiers: the share of the hurt units' healing the team is expected to buy.</summary>
    [Share]
    public double PaidHealShare { get; init; } = 0.5;

    /// <summary>
    /// Unit access when the unit cannot be paid for within two rounds, and Panther Advance without the Command Panther in
    /// play: the share of their value that counts.
    /// </summary>
    [Share]
    public double CommanderLater { get; init; } = 0.3;

    /// <summary>The Elite Vehicle swap for a vehicle without Speed Dice (it loses nothing): this share of its value.</summary>
    [Share]
    public double EliteNoSpeedGain { get; init; } = 0.05;

    /// <summary>With every tier unlocked: weight of trading 2 XP for the resource the team needs most.</summary>
    public double ExperienceTrade { get; init; } = 1;

    public static AiWeights Default { get; } = new();

    /// <summary>The file name trained weights for a faction are saved under, e.g. "wehrmacht.json".</summary>
    public static string FileName(string faction) => faction.ToLowerInvariant().Replace(' ', '-') + ".json";

    /// <summary>
    /// The trained weights for a faction (embedded from <c>Weights/</c> in this library), or <see cref="Default"/> if
    /// it has not been trained. Knobs added after training keep their default values.
    /// </summary>
    public static AiWeights ForFaction(string faction) => Trained.GetOrAdd(FileName(faction), static file =>
    {
        using var stream = typeof(AiWeights).Assembly.GetManifestResourceStream("Weights." + file);
        if (stream is null)
            return Default;
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    });

    /// <summary>The embedded weights, read once (a turn search asks for the enemy's every turn).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, AiWeights> Trained = new();

    public string ToJson() => JsonSerializer.Serialize(this, AiWeightsJson.Default.AiWeights);

    /// <summary>
    /// Reads saved weights; knobs missing from the file keep their default values. (The file is laid over the defaults
    /// first: the source-generated reader would set every init-only property the file leaves out to 0.)
    /// </summary>
    public static AiWeights FromJson(string json)
    {
        var merged = JsonSerializer.SerializeToNode(Default, AiWeightsJson.Default.AiWeights)!.AsObject();
        if (JsonNode.Parse(json) is JsonObject saved)
        {
            foreach (var (name, value) in saved)
                merged[name] = value?.DeepClone();
            // Saved before every VP counted the same: a Victory flag's income had its own knob, and a scored VP, which
            // never changes during a turn, drifted to almost nothing in training (0.8 against 40 per flag). What was
            // trained is the flag's worth: a VP takes the value that keeps it (early in the game, when it counted most).
            if (saved["VictoryIncome"]?.GetValue<double>() is { } flag)
            {
                var hold = Math.Clamp(merged[nameof(FlagHold)]!.GetValue<double>(), 0, 0.99);
                merged[nameof(VictoryPoint)] = flag * (1 - hold);
            }
        }
        return (merged.Deserialize(AiWeightsJson.Default.AiWeights) ?? Default).Bounded();
    }

    /// <summary>
    /// The values a knob may take: its <see cref="BoundsAttribute"/>; 0 to 1 for a share, chance or fading factor
    /// (<see cref="ShareAttribute"/>), past which its formula stops making sense; for the others within
    /// <see cref="DefaultRange"/> times their default either way (in <see cref="Bounded"/>, 0 stays 0: a term switched
    /// off). Self-play tuning moves knobs without limit (a log-normal step each time), and a knob it pushed far enough can
    /// take over the AI's choices against people (a Variety above 1 had the Soviets buy nothing but Conscripts; a
    /// CamouflageLife of 72 made camouflage worth 70 times a unit's price).
    /// </summary>
    public static (double Min, double Max) Bounds(PropertyInfo knob)
    {
        if (knob.GetCustomAttribute<BoundsAttribute>() is { } bounds)
            return (bounds.Min, bounds.Max);
        if (knob.IsDefined(typeof(ShareAttribute)))
            return (0, 1);
        var standard = (double)knob.GetValue(Default)!;
        return standard > 0 ? (standard / DefaultRange, standard * DefaultRange) : (double.NegativeInfinity, double.PositiveInfinity);
    }

    /// <summary>How far training may take a knob with no bounds of its own from its default: this many times either way.</summary>
    public const double DefaultRange = 10;

    /// <summary>A copy with every knob within its <see cref="Bounds"/> (trained weights are loaded and mutated through this).</summary>
    public AiWeights Bounded()
    {
        var copy = this with { };
        foreach (var knob in Knobs)
        {
            var (min, max) = Bounds(knob);
            var value = (double)knob.GetValue(this)!;
            // Exactly 0 switches a term off (set by hand: a log-normal step never gets there, nor away): it stays off.
            knob.SetValue(copy, value == 0 && min > 0 ? 0 : Math.Clamp(value, min, max));
        }
        return copy;
    }

    /// <summary>The numeric knobs by name (for tuning). <see cref="Noise"/> and <see cref="ReachNow"/> (the scale) are left alone.</summary>
    public static IReadOnlyList<PropertyInfo> Knobs { get; } =
        typeof(AiWeights).GetProperties()
            .Where(p => p.PropertyType == typeof(double) && p.CanWrite && p.Name is not (nameof(Noise) or nameof(ReachNow) or nameof(UnitWorth)))
            .ToList();

    /// <summary>
    /// A copy with some knobs (each with chance <paramref name="share"/>, at least one) multiplied by e^(spread·N(0,1)):
    /// a log-normal step, so weights stay positive and small and large values move alike; then held within their
    /// <see cref="Bounds"/>. A knob that only matters on some maps (<see cref="NeedsMapAttribute"/>) is left alone
    /// unless <paramref name="features"/> (what the maps it will be tried on have; null: everything) has what it needs:
    /// games on maps without bunkers cannot tell a better bunker weight from a worse one.
    /// </summary>
    public AiWeights Mutate(Random random, double spread, double share = 1, IReadOnlySet<MapFeature>? features = null)
    {
        var copy = this with { };
        var changed = false;
        var knobs = features is null ? Knobs : Knobs.Where(k => NeedsMapAttribute.Of(k) is not { } need || features.Contains(need)).ToList();
        foreach (var knob in knobs)
        {
            if (random.NextDouble() >= share)
                continue;
            knob.SetValue(copy, (double)knob.GetValue(this)! * Math.Exp(spread * Gaussian(random)));
            changed = true;
        }
        if (!changed)
        {
            var knob = knobs[random.Next(knobs.Count)];
            knob.SetValue(copy, (double)knob.GetValue(this)! * Math.Exp(spread * Gaussian(random)));
        }
        return copy.Bounded();
    }

    /// <summary>A copy with the knobs that need <paramref name="feature"/> taken from <paramref name="other"/>.</summary>
    public AiWeights WithKnobsFor(MapFeature feature, AiWeights other)
    {
        var copy = this with { };
        foreach (var knob in Knobs.Where(k => NeedsMapAttribute.Of(k) == feature))
            knob.SetValue(copy, knob.GetValue(other));
        return copy;
    }

    private static double Gaussian(Random random) =>
        Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
}

/// <summary>What a map has that some knobs only matter with (<see cref="NeedsMapAttribute"/>).</summary>
public enum MapFeature
{
    /// <summary>A building that takes damage: a house or a bunker (BLD-4).</summary>
    Buildings,

    /// <summary>A bunker (BLD-8).</summary>
    Bunkers,
}

/// <summary>The <see cref="MapFeature"/>s of a map.</summary>
public static class MapFeatures
{
    public static IReadOnlySet<MapFeature> Of(GameMap map)
    {
        var features = new HashSet<MapFeature>();
        foreach (var tile in map.Tiles)
        {
            if (tile.Structure.DefaultHealth() is not null)
                features.Add(MapFeature.Buildings);
            if (tile.Structure == StructureKind.Bunker)
                features.Add(MapFeature.Bunkers);
        }
        return features;
    }
}

/// <summary>
/// Marks a knob that only matters on maps with <see cref="Feature"/>: training mutates it only when it plays such maps,
/// and keeps a change only if the games on them bear it out (games elsewhere would move it at random).
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class NeedsMapAttribute(MapFeature feature) : Attribute
{
    public MapFeature Feature { get; } = feature;

    /// <summary>The feature the knob needs, or null if it matters on every map.</summary>
    public static MapFeature? Of(PropertyInfo knob) => knob.GetCustomAttribute<NeedsMapAttribute>()?.Feature;
}

/// <summary>
/// Marks a knob that is a share, a chance or a factor that fades something (0 to 1): training keeps it within 0..1.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ShareAttribute : Attribute;

/// <summary>
/// The values a knob may take, for one whose trained value can turn against play with people (training keeps it within
/// them, and saved weights are read through them).
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class BoundsAttribute(double min, double max) : Attribute
{
    public double Min { get; } = min;
    public double Max { get; } = max;
}

/// <summary>Source-generated JSON for the weights (works when the viewer is trimmed for the browser).</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AiWeights))]
internal sealed partial class AiWeightsJson : JsonSerializerContext;
