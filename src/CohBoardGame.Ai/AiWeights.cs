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

    /// <summary>Value of one Victory Point already scored.</summary>
    public double VictoryPoint { get; init; } = 6;

    /// <summary>Value of +1 VP income per round (Victory flags), per remaining round of a typical game.</summary>
    public double VictoryIncome { get; init; } = 9;

    /// <summary>Value of +1 Manpower / Fuel / Munitions income per round.</summary>
    public double ManpowerIncome { get; init; } = 3;
    public double FuelIncome { get; init; } = 3.5;
    public double MunitionsIncome { get; init; } = 2;

    /// <summary>How much of a unit's value counts as board strength (its cost is the base).</summary>
    public double Material { get; init; } = 1;

    /// <summary>Share of a unit's value that depends on its health (the rest is kept while it lives).</summary>
    public double HealthShare { get; init; } = 0.6;

    /// <summary>Unspent resources, relative to their price in units (below 1 so the AI spends).</summary>
    public double Stockpile { get; init; } = 0.4;

    /// <summary>Pull of flags the team does not hold on its capturing units, scaled by the flag's income value.</summary>
    public double FlagPressure { get; init; } = 0.6;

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
    /// Next round's reach: enemy value our units could hit after moving, minus ours the enemy could (per resource point).
    /// Gets idle units and loaded transports moving towards the fight.
    /// </summary>
    public double Engagement { get; init; } = 0.015;

    /// <summary>
    /// Enemy units that can move into range of a hex per remaining enemy turn (a team has only 3 CP a turn): the strongest
    /// this many per turn count towards the danger there.
    /// </summary>
    public double ThreatMovers { get; init; } = 1;

    /// <summary>How much weapon teams count as flag capturers (they belong behind the line, set up).</summary>
    public double WeaponTeamCapture { get; init; } = 0.3;

    /// <summary>Value of a weapon team being set up with something worth shooting in its arc (per resource point of targets).</summary>
    public double ArcCoverage { get; init; } = 0.15;

    /// <summary>Bonus for Infantry standing in cover against the enemy (per static cover die).</summary>
    public double Cover { get; init; } = 0.6;

    /// <summary>A passenger near the enemy counts as standing in this many cover dice (it cannot be targeted at all).</summary>
    public double PassengerCover { get; init; } = 2;

    /// <summary>
    /// Chance an enemy unit that can still act this round moves out of our fire before the Damage Phase (it discounts
    /// the damage we expect to deal it).
    /// </summary>
    public double Evasion { get; init; } = 0.4;

    /// <summary>Chance enemy Infantry escapes our fire in the final retreat step (they can always retreat for free, at a price).</summary>
    public double RetreatEvasion { get; init; } = 0.15;

    /// <summary>The same for our own units that we can still move later this round (kept small: dodging costs CP).</summary>
    public double OwnEvasion { get; init; } = 0.15;

    /// <summary>Value of each action our units can still use later this round (keeps options open, splits moves).</summary>
    public double Flexibility { get; init; } = 0.1;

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
    public double ResourceNeed { get; init; } = 0.5;

    /// <summary>
    /// How much wire and tank traps on a flag count by the enemy units that could actually come for it soon (0: by the
    /// share of the enemy army they stop, wherever it is).
    /// </summary>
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
    /// buying) lose their value over the last rounds; in the endgame VP count more (scored, from kills, from Victory
    /// flags: at least the VP it scores), a kill scores a full VP, and units count less for themselves.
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
            // A Victory flag is worth at least the VP it scores now; never less than before (weights that value scored
            // VP little would otherwise stop caring about Victory flags just when they decide the game).
            VictoryIncome = VictoryIncome + Math.Max(0, vp - VictoryIncome) * e,
            KillBonus = KillBonus + (1 - KillBonus) * e,
            Material = Material * worth,
            UnitWorth = worth,
        };
    }

    // --------------------------------------------------------------- damage (Targeting)

    /// <summary>Value of destroying a unit on top of the damage (it scores a VP).</summary>
    public double KillBonus { get; init; } = 0.6;

    /// <summary>Value of the 1 XP for each different enemy unit damaged.</summary>
    public double ExperienceGain { get; init; } = 0.7;

    /// <summary>How much damage to our own units (HE Splash) counts against a target choice, relative to enemy damage.</summary>
    public double FriendlyFire { get; init; } = 1.2;

    /// <summary>Value of pinning an enemy, per attack die it then cannot use.</summary>
    public double Pin { get; init; } = 1.2;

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

    /// <summary>A move must improve the position by this much, or the unit keeps its CP.</summary>
    public double MinimumGain { get; init; } = 0.15;

    /// <summary>Random noise added to each move's score, so games differ.</summary>
    public double Noise { get; init; } = 0.1;

    /// <summary>Infantry at or below this share of health may retreat when threatened.</summary>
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
    public double CamouflageLife { get; init; } = 0.8;

    /// <summary>
    /// Extra lifetime of Infantry that will spawn into one of our empty transports (a share of its normal one): a passenger
    /// cannot be targeted, yet fires out, and rides fast.
    /// </summary>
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
    public double StartingWeaponTeams { get; init; } = 0.35;

    /// <summary>
    /// Penalty for an emplacement the enemy can reach (it cannot move or retreat, so it is picked off over the rounds:
    /// its price plus a VP for them), relative to its price.
    /// </summary>
    public double EmplacementRisk { get; init; } = 2;

    /// <summary>How much that risk also shortens an emplacement's useful life (scales down its fighting value; 0 to 1).</summary>
    public double EmplacementFragility { get; init; } = 0.3;

    /// <summary>Value of building an emplacement on a flag (it captures it), per point of the flag's income value.</summary>
    public double EmplacementOnFlag { get; init; } = 0.8;

    /// <summary>Late in the game, fast units and flag takers gain this share of their score (slow ones lose it).</summary>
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

    // --------------------------------------------------------------- universal commanders (CMD-5 to CMD-13)

    /// <summary>Picking a commander: weight on what Chris's Infantry Doctrine's tiers are worth to the army.</summary>
    public double InfantryDoctrine { get; init; } = 1;

    /// <summary>Picking a commander: weight on what the Elite Vehicle Doctrine's tiers are worth to the army.</summary>
    public double EliteDoctrine { get; init; } = 1;

    /// <summary>
    /// Picking a commander: how much the units the faction can still buy count next to those on the board (each vehicle
    /// the roster offers stands in for this share of one on the board), so a vehicle army can pick vehicles before its
    /// first vehicle arrives.
    /// </summary>
    public double CommanderRoster { get; init; } = 0.5;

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
    /// Infantry Doctrine tier 1 (4 CP Infantry): what a 4th CP a round is worth to an Infantry unit, as a share of a
    /// Speed Die's mobility (it adds no CP to the team's turns).
    /// </summary>
    public double FourCpValue { get; init; } = 0.6;

    /// <summary>
    /// Infantry Doctrine tier 2: value of a producing unit's extra resource this Supply Phase (per point of its income
    /// value), against the fire it gives up and the flags it could neutralize instead.
    /// </summary>
    public double ProductionValue { get; init; } = 1;

    /// <summary>Share of a free commander unit's price that its tier counts.</summary>
    public double FreeUnitValue { get; init; } = 0.8;

    /// <summary>Weight of paid healing and repair (2 Munitions for 1 Health), against Munitions upgrades.</summary>
    public double HealValue { get; init; } = 1;

    /// <summary>Elite Vehicle Doctrine tier 1: weight of the Defense die a vehicle gains for its Speed Dice.</summary>
    public double EliteSwap { get; init; } = 1;

    /// <summary>
    /// How much the Speed Dice an Elite Vehicle loses count against the swap (their mobility value: nothing once the
    /// vehicle is in position near the fighting).
    /// </summary>
    public double EliteMobilityLoss { get; init; } = 1;

    /// <summary>Elite Vehicle Doctrine tier 3: access to the Command Panther, as a share of its price, when it can be paid for soon.</summary>
    public double CommandPantherAccess { get; init; } = 0.4;

    /// <summary>Elite Vehicle Doctrine tier 4: value of Panther Advance per round with the Command Panther in play.</summary>
    public double AdvanceValue { get; init; } = 1;

    /// <summary>Picking a commander: each later tier counts this much less than the one before (it comes later, if at all).</summary>
    public double CommanderTierDecay { get; init; } = 0.8;

    /// <summary>
    /// Picking a commander: the share a tier counts while the Tier Building it needs is not up yet; also a free unit one
    /// tier above what the team has built.
    /// </summary>
    public double CommanderWaiting { get; init; } = 0.5;

    /// <summary>No Fire production: the share of the time an Infantry unit on a flag is expected to produce rather than fight.</summary>
    public double ProductionShare { get; init; } = 0.5;

    /// <summary>Paid healing and repair tiers: the share of the hurt units' healing the team is expected to buy.</summary>
    public double PaidHealShare { get; init; } = 0.5;

    /// <summary>
    /// The Command Panther tier when the Panther cannot be paid for within two rounds, and Panther Advance without the
    /// Panther in play: the share of their value that counts.
    /// </summary>
    public double CommanderLater { get; init; } = 0.3;

    /// <summary>The Elite Vehicle swap for a vehicle without Speed Dice (it loses nothing): this share of its value.</summary>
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
    public static AiWeights ForFaction(string faction)
    {
        using var stream = typeof(AiWeights).Assembly.GetManifestResourceStream("Weights." + FileName(faction));
        if (stream is null)
            return Default;
        using var reader = new StreamReader(stream);
        return FromJson(reader.ReadToEnd());
    }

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
        }
        return merged.Deserialize(AiWeightsJson.Default.AiWeights) ?? Default;
    }

    /// <summary>The numeric knobs by name (for tuning). <see cref="Noise"/> and <see cref="ReachNow"/> (the scale) are left alone.</summary>
    public static IReadOnlyList<PropertyInfo> Knobs { get; } =
        typeof(AiWeights).GetProperties()
            .Where(p => p.PropertyType == typeof(double) && p.CanWrite && p.Name is not (nameof(Noise) or nameof(ReachNow) or nameof(UnitWorth)))
            .ToList();

    /// <summary>
    /// A copy with some knobs (each with chance <paramref name="share"/>, at least one) multiplied by e^(spread·N(0,1)):
    /// a log-normal step, so weights stay positive and small and large values move alike.
    /// </summary>
    public AiWeights Mutate(Random random, double spread, double share = 1)
    {
        var copy = this with { };
        var changed = false;
        foreach (var knob in Knobs)
        {
            if (random.NextDouble() >= share)
                continue;
            knob.SetValue(copy, (double)knob.GetValue(this)! * Math.Exp(spread * Gaussian(random)));
            changed = true;
        }
        if (!changed)
        {
            var knob = Knobs[random.Next(Knobs.Count)];
            knob.SetValue(copy, (double)knob.GetValue(this)! * Math.Exp(spread * Gaussian(random)));
        }
        return copy;
    }

    private static double Gaussian(Random random) =>
        Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
}

/// <summary>Source-generated JSON for the weights (works when the viewer is trimmed for the browser).</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AiWeights))]
internal sealed partial class AiWeightsJson : JsonSerializerContext;
