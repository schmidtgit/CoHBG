# Company of Heroes Board Game: rules reference for agents

The rules of the *Company of Heroes Board Game* (2nd edition rulebook 2.07, Full Game Rules) as this project
understands them, plus rulings the project owner confirmed. Use it to implement and check rules code.

## How to read this file

- Each rule has an ID (`MOV-3`), one statement, and a tag: `[source · status · code]`.
- **Source**: `R 4.1.2` = rulebook section; `Owner` = ruling confirmed by the project owner (it wins over the
  rulebook text where they differ); `Board` = printed on a Building Board.
- **Status**:
  - `done` – enforced by the model;
  - `partial` – enforced with a stated gap;
  - `user` – deliberately left to the player (the tool offers a choice or sandbox control);
  - `todo` – not implemented.
- **Code**: the main type or method, in `src/CohBoardGame.Model` unless it says `Viewer`.
- Terms in *italics* are defined in the [Glossary](#glossary).

## Project principles (apply to every rule)

- **P-1 Semi-sandbox.** Normal actions follow the rules. Players can still set up situations the rules can't
  produce: free placement, repositioning, hand-adjusted stats, negative stockpiles. Never block a sandbox edit
  because it breaks a rule. Owner: in a match, spending more than the team has (a purchase or paid ability that takes
  a stockpile or XP below zero) needs Sandbox tools ticked; otherwise the viewer greys it out. The free board always
  allows it. `[Owner · done · Viewer BoardSession, BoardSession.Overspends]`
- **P-2 If in doubt, let the user resolve.** When the model cannot know the outcome (dice not rolled, an ambiguous
  rule, "towards a Retreat Point"), leave the state pending and give the player an explicit choice. Do not guess
  and silently change the board. `[Owner · done]`
- **P-3 Board data is transcribed, not invented.** Unit stats come from the printed Building Boards. Mark
  uncertain values `UNVERIFIED` in code and ask the owner. `[Owner · done · Content/*]`
- **P-4 Always two teams.** Team 1 spawns on the left of Across the Don and along the top of Moro River and Trois
  Ponts, Team 2 on the opposite edge. Vehicles bought or placed start facing the other team's Spawn Area. `[Owner · done · GameSetup, GameMap.TowardsEnemySpawn]`
- **P-5 Every change is logged and replayable.** Each change to the board, rule-following or sandbox, is a
  `GameAction` that includes the player's choices; a game is its setup plus the action list, which replays exactly,
  can be stepped back (undo) and is saved as a file. `[Owner · done · Log/GameHistory]`

---

## 1. Board and geometry

- **MAP-1** The board is a grid of pointy-top hexes. Hexes cut in half by the board edge are not part of the map.
  `[Owner · done · HexCoord, MapLibrary]`
- **MAP-2** Range and distance are counted in hex steps; adjacent hexes are 1 apart. `[R 5.1 · done · HexCoord.DistanceTo]`
- **MAP-3** Each hex side can carry a printed *cover line*: light (+1 die) or heavy (+2 dice). The line is drawn inside
  one hex and protects only that hex. `[Owner · done · HexEdges.Cover]`
- **MAP-4** A red line marks an impassable edge. It blocks both hexes, so it is always stored on both sides. A side
  can have cover and a red line at the same time. `[Owner · done · HexEdges.IsImpassable, MapBuilder.SetImpassable]`
- **MAP-5** Units cannot move, spawn, repair, reinforce or build emplacements across a red line. Red lines do not
  block sight. `[R 4.1 · done · Movement.CanStep, Supply]`
- **MAP-6** Water hexes cannot be entered. A footbridge is an open hex with a permanent tank trap, so only Infantry
  cross it. `[R 4.1, Owner · done · Terrain.Water]`
- **MAP-7** A printed tank-trap symbol is a permanent tank trap: it blocks vehicles and cannot be destroyed.
  `[R 4.1.1 · done · Tile.PermanentTankTrap]`
- **MAP-8** Flags (control points) carry resource icons. Each icon gives +1 of that resource as income to the team
  holding it, so two Fuel icons give 2 Fuel. A dual-resource hex is captured as one. `[R 7.0, Owner · done · ControlPoint]`
- **MAP-9** Each team has a Spawn Area: on Across the Don, the hexes labelled 1 or 2; on Moro River and Trois Ponts, the
  hexes under the "TEAM 1 SPAWN" and "TEAM 2 SPAWN" banners. Every Spawn Area hex is also a
  *Retreat Point* and a reinforcement point for that team. `[R 2.4, 4.2, 7.6 · done (area) · Tile.SpawnArea]`

### Buildings

- **BLD-1** Building hexes have dark grey outlines; destroyed buildings have purple ones. Only Infantry may enter
  either kind. `[R 4.1.1, Owner · done · UnitTypeRules.CanEnterStructures]`
- **BLD-2** Adjacent building hexes form one multi-hex building. The barns on Across the Don are each one building over
  two hexes. `[R 10.2, Owner · done · Tile.BuildingId]`
- **BLD-3** Each hex of a multi-hex building has its own health and is destroyed on its own. A destroyed hex becomes
  a separate, single-hex destroyed building. `[R 10.2, Owner · done · GameState.BuildingAt]`
- **BLD-4** Standard building health is 2, bunkers have 4 (variant: 3 and 6). Each hex has its own health (BLD-3);
  the board shows a pip per point. The Cathedral is indestructible except its tower (not modelled: indestructible).
  Destroyed buildings are indestructible and count as Standard Buildings for every other rule (1 cover die).
  `[R 5.6.1, 10.1 · done · StructureKindExtensions, Buildings.HealthLeft]`
- **BLD-5** Only HE and Flame damage buildings (HE as rolled, Flame 1 a die). When a unit standing in a building is
  attacked, all HE and Flame placed on it also hits the building, whatever the unit's defense rolls; an assaulter on
  the hex is not inside. HE Splash hits each building in its area once, with the HE it rolled. A visible building can
  be targeted directly when no enemy the team could target stands in it (an unspotted Camouflaged one may: it takes no
  damage); the shot places all the unit's dice that reach it (they also count against battlefield defenses on the hex),
  and only its HE and Flame damage the building. A commander strike on an empty building hex hits the building.
  Buildings never roll defense. Games saved before building damage was modelled (log format 1) replay without it.
  `[R 5.6.1 · done · DamagePhase.Resolve, Buildings.DiceAt, GameSetup.BuildingDamage]`
- **BLD-6** When a building hex is destroyed, the unit standing in it retreats one hex, out of the building (not into
  another hex of the same building), towards an allied Retreat Point, and is Retreating for the rest of the round (it
  cannot capture). It still fights that phase from the building (damage is simultaneous). In the Damage Phase this
  happens once the phase is over, before failed Assaults retreat (match step Leave building); the player picks the
  hex, only if no neighbour is free the nearest free hexes out of the building, and the computer the safest one towards
  home. With nowhere to go it stays, for the player to move by hand. An assaulter on the hex is not standing in it:
  its Assault resolves as usual, and is won once the defender has left. The player can also destroy a hex by hand
  (Hex card: Destroy building). `[R 5.6.1, Owner · user (player picks the hex) · Buildings.Leave, LeaveBuilding,
  Buildings.Destroy, Retreat.OutOfBuilding, DestroyBuilding]`
- **BLD-7** A control point in a building that is destroyed is neutralized that round and cannot be captured that
  round. `[R 7.2 · todo]`
- **BLD-8** Bunkers are special buildings (4 health, BLD-4). Infantry stationed in a bunker (not assaulting) add one AP
  die when attacking a unit outside the bunker, with their usual range and line of sight. A destroyed bunker gives no
  bonus and the cover of a destroyed building. The board shows the AP die over Infantry in a bunker (where the spotted
  eye goes).
  `[R 10.1 · done · Combat.BunkerBonus, Combat.BunkerDie]`

---

## 2. Units

### Types

- **UNIT-1** There are four unit types, shown by the colour of the health heart: Infantry (green), Light Vehicle
  (yellow), Heavy Vehicle (red), Emplacement (purple). `[R 2.3 · done · UnitType]`
- **UNIT-2** Weapon Teams (mortars, MGs, AT guns, Raketenwerfer) are Infantry. They spawn packed up. They fire only
  when *set up* and move only when packed up. `[R 4.1.2 · done · UnitProfile.IsWeaponTeam, WeaponTeams]`
- **UNIT-3** "Has Firing Arc and Setup like a Weapon Team" on a vehicle means the same set-up rules apply: 88mm Flak,
  Flakvierling, and the SdKfz 250 after its mortar upgrade. `[Board · done · UnitTraits.SetsUp]`
- **UNIT-4** One unit per hex. Exceptions: an *Assault* puts a second unit on the hex, and a passenger rides inside
  its transport. `[R 4.1 · done · GameState.Put]`
- **UNIT-5** A Building Board row gives health, range (greyed icons are a minimum range), attack dice, bonus
  abilities, cost (Manpower and Fuel), and the XP and Munitions upgrades. `[R 2.2 · done · UnitProfile, UnitStats]`

### Building Board icon conventions

| Icon | Meaning | Model |
|---|---|---|
| curved arrow over a damage icon | turreted: fires in every direction | `AttackDie.Fixed = false` |
| straight arrow over a damage icon | fixed: only into the forward Firing Arc | `AttackDie.Fixed = true` |
| arc over HE or Flame | indirect: fires over buildings and smoke, still needs spotting | `AttackDie.Indirect` |
| soldier with sparks | Close Range Firepower: AI at range 1 and in Assaults, not changed by range upgrades | `AttackDie.CloseRange` |
| greyed range icons | cannot attack at those ranges | `UnitStats.MinRange` |
| eye (blue) | +1 sight; two eyes plus "Spots Camo" = +2 sight and spots camouflage | `Sight`, `SpotsCamo` |
| eye and crosshair | +1 sight and +1 range | `BoardIcons.SightAndRange` |
| shield (blue, white) | +1 static defense die every Damage Phase | `UnitStats.DefenseDice` |
| black shield in Bonus | built-in defense die, same as above; stacks with Frontal Armor (Brummbär from the front vs AP: 2 + 1 = 3 dice) | `DefenseDice` `[Owner]` |
| wrench | build defenses / emplacements, repair | `Wrenches` |
| runner (Speed) | Speed Die: a free action each round | `SpeedDice` (a count) |
| turtle (Slow) | −1 CP limit per icon; "Remove Slow" upgrades cancel one | `Slow` |
| veteran chevrons | an upgrade whose ability has no dice icon of its own (e.g. Reinforce, Major spawn point); the viewer marks a unit that bought one with the chevrons | named `UpgradeEffect`; Viewer `BoardView.IsSpecial` |
| OR between upgrade icons | choose one option | `UnitUpgrade.Options` |
| an upgrade printed twice | it can be bought twice | two upgrade slots |
| plane-target icon | anti-aircraft (only matters against commander air abilities) | `UnitTraits.AntiAircraft` |
| no-fire die on the portrait | spawns packed up (No Fire) | `UnitStatus.NoFire` |

### Factions

- **FAC-1** Six factions, each with three Tier Buildings. Tier 1 (HQ) is built at the start; Tier 2 must be built
  before Tier 3. `[R 7.4 · done · Factions, Purchasing.BuildNextTier]`
- **FAC-2** Every faction's Tier 2 costs 1 Manpower + 2 Fuel and Tier 3 costs 1 Manpower + 3 Fuel.
  `[Owner · done · Factions.Tier2Cost]`
- **FAC-3** British emplacements (Mortar, Bofors) are bought and then built next to an own Infantry unit with a wrench
  (EMP rules). `[Owner · done · Purchasing.SpawnHexes]`
- **FAC-4** OKW builds Tier 2 and 3 by converting an SWS Supply Truck into the building's emplacement on the truck's
  hex. Only one of each tier can be on the map at a time. If it is destroyed, the tier stays unlocked and another
  truck may rebuild it. Units of that tier may spawn adjacent to it with Slow for their first round (Double Slow if
  already Slow), or in the Spawn Area. Passengers in the converted truck get out and retreat (TRN-7). The AI picks
  the truck and site (`TierBuildings`, `PurchasePlanner.TruckConversions`).
  `[R 7.4, Board, Owner · done · Purchasing.Build]`
- **FAC-5** OKW Sturmpioneers build Flak Gun emplacements (their Munitions column). Each costs 4 Munitions, and they
  may keep building new ones as long as they can pay, one per wrench per round like any emplacement.
  `[Owner · done · Okw.FlakGun]`
- **FAC-6** US Major: only one at a time. Retreat Point and Reinforce. XP upgrade: Infantry may spawn adjacent to him
  with Slow for their first round. The limit holds for purchases, the AI and commander free units; the viewer's buy
  list shows each limited unit's "in play / limit" and greys it out at the limit.
  `[Board · done (spawn, limit) · UsForces.Major, Purchasing.WithinLimits, Viewer BoardView "in-play"]`
- **FAC-7** SdKfz 250: Infantry spawned into it in the round it spawned cost 2 Manpower less (the half-track must
  itself have spawned that round: "on the round it spawns" on the board, "spawned within the half-track that round"
  per the owner). The AI buys the half-track first and the Infantry into it in the same Supply Phase.
  `[Board, Owner · done · PassengerSpawnDiscount, Purchasing.PriceOf; tests FactionTests, OkwDakTests]`
- **FAC-8** Board abilities not applied by the model: Centaur Strafing Fire (targets two adjacent units), Command
  Tiger's capture order, "treat AP/HE as AI against planes". `[Board · user · UnitProfile.Notes]`
- **FAC-9** Fire/capture vehicles (Soviet T-70, DAK's toggle unit) fire by default; 1 CP switches them to capturing
  (No Fire: they cannot fire, but capture like a Capture vehicle) and 1 CP switches back.
  `[R 4.1.6 · done · Flags.ToggleCaptureMode, ToggleCaptureMode]`

---

## 3. Game flow

- **FLOW-1** Each round has three phases: Maneuver, Damage, Supply. A full game logs them as `BeginTurn` and
  `EndTurn` (per turn), `EndRetreats` (per team, after the final retreat step), `EndSmoke` (per team with smoke to
  deploy, SMK-2), `ResolveDamage`, the Supply Phase
  step by step (`CaptureFlag` per flag that changes, `CollectIncome` per team, `CheckVictory`; older logs have one
  `CollectSupply`), purchases and `EndPurchases`, `FinishRound`; where a match stands is read off these, so it can be
  stepped back and played on. Two people at the table, games against the computer and AI vs AI all run this
  structure (the viewer shows the round, the phase, whose turn it is and the CP left); only the free board (sandbox)
  has End round, which does income and the end of the round in one step.
  `[R 3.0 · done · Ai.MatchFlow, Game.CollectIncome, Game.CheckVictory, Game.FinishRound, Game.EndRound]`
- **FLOW-2** Turn order: in round 1, each team rolls 3 damage dice. Most green symbols goes first; black symbols break
  ties; re-roll if still tied. The first team then alternates every round.
  `[R 4.0 · done · Ai.MatchFlow (roll), Game.StartMatch, Game.FirstThisRound]`
- **FLOW-3** Setup: the team going second places all its starting units first.
  `[R 4.0 · done (matches with the computer) · Ai.MatchFlow]`
- **FLOW-4** Operations Deck (full game): at the start of the Maneuver Phase, the first team draws a card and secretly
  picks its top (2–4 turns) or bottom (3–5 turns) option; the other team is told only which side. It reveals the card
  once every team has had that many turns and discards it face up (the discard pile is public). The rulebook does not
  list the 14 cards; they are from the strategy guide (top/bottom: 4/5 ×2, 3/5 ×2, 2/5, 4/3 ×3, 3/4 ×3, 2/4 ×2, 2/3).
  When all 14 have been used the discard pile is shuffled back in (`UNVERIFIED`: the rulebook does not say). Matches
  with the computer use the deck unless started with 4 turns (First Game Rules); the drawn card is in the log action
  (so replays draw the same) but not in the log line. The AI that picks counts the turns of 3 CP it wants (each unit
  with a step worth taking wants that step's CP; units in position want none) and takes the closest option, the fewer
  turns on a tie (the other team moves last). The AI that did not pick weighs the turns it may still get by the cards
  it has not seen. `[R 4.0.1, guide · done · Game.DrawOperation, Game.PickOperation, Rules.Operations,
  Ai.MatchFlow, Ai.ManeuverPlanner.PickOperation, Ai.TurnContext.Known]`
- **FLOW-5** Game end: check in Supply step 3. 1 vs 1 thresholds are Short 18, Medium 21, Long 24 VP; team games 21 /
  24 / 27. The team with the most VP income from Victory flags gets +3 VP (none on a tie). Most VP wins; on a tie the
  team that started first wins. A normal game is 21 VP. `[R 2.2, 7.3, Owner · done · Game.CollectSupply]`

---

## 4. Maneuver Phase

### Command Points

- **CP-1** Teams alternate turns. In each turn every player on the team spends up to 3 CP on their own units; unused
  CP are lost. Speed Dice don't count towards the 3.
  `[R 4.1 · done (every match, at the table too: the Operation's turns, or 4, of 3 CP; sandbox edits cost no CP) · Ai.MatchFlow.WhyNot, CpSpentThisTurn]`
- **CP-2** A unit can receive at most 3 CP per round (`CpLimit`; 4 for Infantry under CMD-6). Each Slow icon lowers this by 1. *Slowed* lowers it
  by 1 more for one round. `[R 4.1, 4.1.6 · done · CommandPoints.Limit]`
- **CP-3** Speed Dice are free actions used before any CP, and they don't count towards the limit. A second Speed Die
  gives a second free action. `[R 4.1.5, Owner · done · CommandPoints.Spend]`
- **CP-4** End of round: CP and Speed Dice come back. `[R · done · CommandPoints.Refresh]`

### Movement

- **MOV-1** Each hex moved costs 1 CP. `[R 4.1 · done · Movement.RangeOf]`
- **MOV-2** Units may move through other units, allied or enemy, but not end on them. `[R 4.1 · done]`
- **MOV-3** No unit may enter water, cross a red line, or enter a building unless it is Infantry. `[R 4.1 · done · Movement.CanStep]`
- **MOV-4** Barbed wire stops Infantry. Tank traps (built or printed) stop all vehicles. A unit already on such a hex
  may leave it. `[R 4.1.1 · done]`
- **MOV-5** Heavy vehicles face a flat side. For 1 CP they may: move forward or back then rotate one tick; rotate one
  tick then move; move without rotating; or rotate in place. One tick per step, before or after moving, never both.
  A move may name the facing the vehicle ends with, among those its cheapest way there allows (its way of travel or a
  tick either side; the viewer shows an arrow for each); turning further is a rotation in place, 1 CP a tick. Without
  one it ends as its cheapest way there leaves it.
  `[R 4.1.7 · done · Movement.HeavyVehicleSteps, MovementRange.FacingsAt, MoveUnit.Facing]`
- **MOV-6** Emplacements never move. Set-up Weapon Teams (and SetsUp vehicles) must pack up before moving.
  `[R 4.1.2 · done]`
- **MOV-7** Entering a hex destroys its barbed wire and sandbags if the unit is a heavy vehicle. On an assaulted hex
  this happens only when the Assault resolves. `[R 4.1.1, 6.0 · done · Defenses.AfterEntry]`

### Set up and Firing Arcs

- **ARC-1** Setting up costs 1 CP and chooses a facing; packing up costs 1 CP. Changing the arc takes both (2 CP).
  `[R 4.1.2 · done · WeaponTeams]`
- **ARC-2** A Firing Arc is the unit's own hex, the hex in front, and a cone that widens from there along the forward
  three directions (2k − 1 hexes at range k). `[R 4.1.3 · done · FiringArc.Contains]`
- **ARC-3** Arc-limited units: set-up Weapon Teams, Emplacements, SetsUp vehicles, and fixed dice on heavy vehicles.
  Turreted dice fire in every direction. `[R 4.1.3, 4.1.7 · done · Attacks.UsesFiringArc]`
- **ARC-4** Some teams cannot set up in buildings (most mortars and AT guns). No Weapon Team can set up inside a
  transport. `[R 4.1.2 · done · WeaponTeams.CanSetUpAt, GameState.Validate]`

### Battlefield Defenses

- **DEF-1** A unit with wrenches may spend 1 CP to build that many defenses in its own hex. It cannot do so inside a
  building or on a hex with an active Assault. It can inside a transport (on the transport's hex). Building while
  moving through an ally is not modelled. Sandbox tools still place defenses for free.
  `[R 4.1.1 · done · Defenses.Build, BuildDefenses]`
- **DEF-2** Barbed wire stops Infantry and the building of emplacements on that hex. A heavy vehicle that enters
  destroys it. It does not affect light vehicles. `[R 4.1.1, Owner · done]`
- **DEF-3** Tank traps stop all vehicles. Infantry are not affected. `[R 4.1.1, Owner · done]`
- **DEF-4** A sandbag token gives heavy cover on two adjacent sides of its hex. Tokens can be combined to cover more
  sides, but cover does not stack. A heavy vehicle that enters destroys them. `[R 4.1.1, Owner · done · Defenses.SandbagSides]`
- **DEF-5** All battlefield defenses on a hex share 2 "flat" health. If 2 or more damage is assigned to anything on
  that hex in one Damage Phase (HE misses included), they are all removed at the end of that phase (before Assaults
  resolve). 1 damage does nothing. Any unit may target a hex with defenses directly (no XP), its own hex included
  (Owner; in the viewer, tap the aimed unit's hex again). Damage counts once per attacker per hex (an HE Splash die
  counts once for each hex it covers).
  `[R 4.1.1, Owner · done · DamagePhase.Resolve, Defenses.FlatHealth, Viewer BoardSession.DefensesTargetable]`

### Emplacements

- **EMP-1** In the Supply Phase, an Infantry unit may build one emplacement per wrench on an adjacent hex, whatever CP
  it spent. It cannot in the round it spawned: a unit bought in a Supply Phase cannot build in that one. Owner
  (2026-12-12): starting infantry are on the board before round 1, so they may build in round 1's Supply Phase.
  `[R 4.1.2, Owner · done · Purchasing.Spawn, Purchasing.Builders]`
- **EMP-2** Emplacements cannot be built on barbed wire, water, buildings or occupied hexes, or across red lines. They
  can be built from inside a building or a transport. `[R 4.1.2 · done]`
- **EMP-3** Emplacements spawn packed up; those that deal damage must set up to fire. `[R 4.1.2 · done]`
- **EMP-4** Emplacements capture flags, but one built this round captures only from the next round's capture step.
  `[R 4.1.2 · todo]`

### Transports

- **TRN-1** A Transport vehicle carries one Infantry unit, and only from its owner. `[R 4.1.2, Owner · done · Transport.CanCarry]`
- **TRN-2** Getting in is a move onto the transport's hex (1 CP of the passenger). Getting out is a move to an adjacent
  hex (1 CP), after which it may keep moving. `[Owner · done · MovementRange.Embarks]`
- **TRN-3** CP spent on the transport move both. Infantry may spawn inside a transport on a valid spawn hex.
  `[R 4.1.2 · done · GameState.AddPassenger]`
- **TRN-4** A passenger cannot be targeted; its transport can. If the transport is destroyed, so is the passenger (VP
  for both; XP only for damaging the vehicle). `[R 4.1.2, Owner · done · Transport.Destroy]`
- **TRN-5** A passenger fires out, and spots, as a separate unit on the transport's hex. Weapon Teams cannot set up
  inside, so they cannot fire. `[Owner · done]`
- **TRN-6** Passengers do not capture (unless the transport does), cannot retreat, and are not part of an Assault the
  transport makes; they may only get out to an adjacent hex. `[R 4.1.2, 6.0 · partial (capture/retreat todo)]`
- **TRN-7** A vehicle that loses Transport (upgrade) or is converted (OKW) drops its passenger. The passenger retreats
  to the nearest empty hex towards a Retreat Point. The player picks the hex from those of a full retreat (RET-2:
  within 6 legal steps, ending at the first Retreat Point reached). `[Board, Owner · user · Purchasing.UnloadHexes]`

### Machine guns and Overwatch

- **MG-1** A set-up MG has Overwatch in the Maneuver Phase. Each time enemy Infantry voluntarily moves onto a hex in
  range, sight and arc of it, that Infantry takes 1 guaranteed damage (2 if two arcs overlap). This does not pin.
  Destroying the unit gives VP but no XP. `[R 4.1.4 · done · Overwatch, MoveUnit]`
- **MG-2** Overwatch is not triggered by: retreating units; entering a transport; entering a building (unless it
  assaults the MG); leaving the arc. Cover does not prevent it. The MG needs line of sight, and a spotter for
  camouflaged units. `[R 4.1.4 · done · Overwatch, MoveUnit]`
- **MG-3** Assaulting an MG's hex triggers its Overwatch, even inside a building. `[R 4.1.4, 6.0 · done · Overwatch, MoveUnit]`

### Retreat

- **RET-1** A *Retreat Point* is any hex of the team's Spawn Area, or a non-building hex adjacent to an allied unit
  with the Retreat Point ability (on the board and not retreating itself). Which one a retreat heads for is the
  player's choice (P-2); the AI heads for the Spawn Area or the nearest one. `[R 4.2, Owner · done · Retreat.Points]`
- **RET-2** Infantry may retreat at any time in its team's turn, whatever CP it has spent, and in a final retreat
  step at the end of the Maneuver Phase, once a round. Not while it assaults, nor once dropped to the ground. It moves up to 6 hexes towards a chosen Retreat Point for free.
  The retreat ends when it reaches its team's Spawn Area or another Retreat Point: it never moves on past the first
  one it could stop on (it may pass through taken ones, and reach a hex beyond only by a way around). It may pass
  through, but not end on, defenses that would stop it. Set-up teams pack up for free.
  Matches with the computer have the final retreat step after the fourth turn, in turn order.
  `[R 4.2, Owner · user (player picks the hex) · RetreatUnit, Retreat.Destinations, Retreat.CanRetreat, Ai.MatchFlow]`
- **RET-3** Retreating units cannot attack, neutralize, capture, build, repair, reinforce, be reinforced, use
  abilities, spot or spend CP. Owner: a Retreating unit next to a Reinforce unit heals 2 from it (SUP-11), and a paid
  commander heal gives it 2 (CMD-9). They still get cover and take no Overwatch damage. `[R 4.2 · partial (spot, attack, move done)]`
- **RET-4** The retreat status is removed at the very end of the Supply Phase once the unit is on a Retreat Point.
  The tool removes it at End round and treats the retreat as finished. `[R 4.2, Owner · partial · Game.EndRound]`

---

## 5. Damage Phase

- **DMG-1** Steps: (1) MGs assign damage and pins; (2) neutralize flags, assign all other damage, collect XP; (3)
  defenders roll defense; (4) apply damage; (5) remove destroyed units, collect XP and VP, resolve Assaults. Step 2 is
  simultaneous; for disputes, follow turn order. Failed Assaults still wait for the player (ASL-6).
  `[R 5.0 · done · DamagePhase.Resolve, ResolveDamage]`
- **DMG-2** Each unit assigns all its damage dice to one target in sight and range. Heavy vehicles may assign each
  damage type to a different target. A heavy vehicle with HE Splash that splits shells with its HE only; its other
  types are aimed like anyone's, at a unit or a hex's defenses. `[R 5.0.1, 5.0.2 · done · Assignment,
  Combat.DiceAgainst, Combat.Shells]`
- **DMG-3** A unit needs sight of its target, its own or an ally's (*spotting*). Default sight is 2. Sight and range
  are separate stats. `[R 5.1 · done · Visibility]`
- **DMG-4** Camouflaged units can only be targeted if an enemy is adjacent, or if a Spots-Camo unit (up to 4 hexes)
  or a Recon Plane sees them. The viewer draws an eye over a camouflaged unit the enemy has spotted.
  `[R 5.1 · done (no planes) · Combat.IsSpotted; Viewer BoardSession.SpottedCamo]`
- **DMG-5** Smoke (commanders) blocks sight through and out of the smoked hex, except to adjacent hexes (SMK-1).
  `[R 5.1 · done · Smoke]`
- **DMG-6** All damage is simultaneous: a destroyed unit still deals its damage that phase. `[R 5.0.3 · done · DamagePhase.Resolve]`
- **DMG-7** A unit may not target a unit that is immune to all the damage it would place (for a heavy vehicle that
  splits, the type it aims): a unit with only AI dice, or a heavy vehicle aiming only its Flame, cannot shoot a heavy
  vehicle. Dice of an immune type in a mixed pool still go with the others and do nothing. This keeps harmless shots
  from farming XP (XP-1).
  `[Owner · done · Combat.DiceAgainst, Combat.IsImmune]`

### Line of sight

- **LOS-1** Draw a line from hex centre to hex centre. It is blocked when it fully crosses two building lines: you can
  see into a building but not out the other side. `[R 5.6.1, Owner · done · LineOfSight.IsBlockedByBuildings]`
- **LOS-2** Touching a building, at a corner or along an outer edge, crosses nothing. Running along the inner edge of
  a multi-hex building counts as inside it. Entering through a corner and leaving through the far side is blocked.
  `[Owner · done · HexGeometry.Trace]`
- **LOS-3** When firing out of a building, the first line of the unit's own building is ignored. `[R 5.6.1 · done]`
- **LOS-4** Indirect attacks ignore buildings and smoke on the way but still need spotting (not a unit inside smoke:
  SMK-1). A unit threatens hexes behind
  buildings if any of its dice is indirect. `[R 5.3 · done · Attacks.InRangeFrom]`

### Smoke

- **SMK-1** For the rest of the round a smoked hex obscures sight and fire. A unit in it cannot spot, attacks only
  adjacent units (and its own hex, in an Assault) and is attacked only by adjacent units, which need no spotting for
  it. An adjacent unit does not spot the smoked hex for its allies, and recon (EYE die) does not show it. Owner: smoke
  on the way blocks a sight or attack line as a building does (LOS-2): when it passes through a smoked hex, or runs
  along the edge between two smoked hexes; touching one at a corner or along its outer edge does not. Indirect fire
  goes over smoke on the way. Overwatch needs the same line of sight.
  `[R 5.1, Owner · done · Smoke, Visibility.SeenBy, Combat.DiceAgainst, Combat.DiceAt, Attacks.InRangeFrom, Overwatch]`
- **SMK-2** Commander smoke ("may pay N Munitions to Smoke their hex at the beginning of the Damage Phase") is a paid
  ability of a unit (`AbilityKind.Smoke`, `AbilityTiming.DamageStart`): its own hex, once a round per unit. In a match
  it has a step of its own after the final retreats, before any target is picked: each team that has smoke it can
  deploy and pay for, in turn order, closed by `EndSmoke`. The computer smokes a unit when both sides' planned fire
  says it saves more than the smoke costs (`AiWeights.SmokeValue`). `[Card · done · CommanderRules.SmokeChoices,
  Ai.MatchFlow (MatchStep.Smoke), Ai.SmokePlanner]`
- **SMK-3** Owner: smoke clears when the round ends (with the end of the round's commander effects), so it covers the
  Damage Phase it was deployed in and not the next Maneuver Phase. `[Owner · done · CommanderRules.NewRound, GameState.ClearSmoke]`
- **SMK-4** Vehicle Crew Repairs (Royal Engineer Regiment): a vehicle that smoked its hex repairs 1 at the end of the
  round. `[Card · done · AbilityKind.Smoke Repair, UnitStatus.SmokeRepair, CommanderRules.SmokeRepairs]`
- **SMK-5** Sandbox: smoke can be placed on or cleared from any hex by hand (the hex panel); it clears with the
  round like any smoke. The Italian Field Engineers' smoke after a machine-gun pin is Table-only: place it by hand.
  `[Owner · done · SetSmoke]`

### Damage types and the die

- **DIE-1** The white die has six faces: SpentSpeed and Flame (red), AI, AP, Speed (black), HE (green).
  `[R 5.3, 5.4 · done · DamageDie]`
- **DIE-2** HE is rolled by the attacker before defense: red = 0, black = 1, green = 2 damage. `[R 5.3 · done (data)]`
- **DIE-3** A defense die succeeds on black or green and blocks 1 damage. An HE crit needs 2 successes.
  `[R 5.4 · done (data)]`
- **DIE-4** Flame is guaranteed: defense dice cannot reduce it, but it still triggers cover. Heavy vehicles are
  immune to it. `[R 5.2 · done (matrix)]`

### Defense

- **DFN-1** Resistance Defense Matrix: one defense die per successful damage die of a resisted type. For HE, one per
  hit or crit result, not per point.

  | Target \ damage | AI | AP | HE | Flame |
  |---|---|---|---|---|
  | Infantry | – | resist | – | – |
  | Light Vehicle | resist | – | resist | – |
  | Heavy Vehicle | immune | Frontal Armor | resist | immune |
  | Emplacement | resist | resist | – | – |
  | Building | immune | immune | – | – |

  `[R 5.5 · done · DefenseMatrix]`
- **DFN-2** Static defenses roll a fixed number of dice once triggered, however much damage was assigned. All defense
  dice, resistance and static, are rolled together and may block damage from any source except Flame.
  HE dice are rolled first, then all defense dice together. Rolls are real (operating system randomness) and happen
  only after both teams have committed their targets; logs store every roll as letters (S F I A P H) so a game
  replays exactly; `Combat.Odds` gives the exact damage distribution (the combat calculator).
  `[R 5.4, 5.6 · done · Combat.PoolAgainst, Combat.Roll, Combat.Odds]`
- **DFN-3** Infantry benefit from only one cover source: building (3 dice; destroyed building 1), cover line or
  sandbags (light 1, heavy 2), or a commander ability. Take the best. `[R 5.6 · done (pieces) · LineOfSight.LineCover, BuildingCoverDice]`
- **DFN-4** A cover line triggers if at least one attack line touches it, even barely, on the target hex's own sides.
  `[R 5.6.2 · done · LineOfSight.LineCover]`
- **DFN-5** Building cover does not apply against an attacker in the same building, or from the same hex in an
  Assault. Bunkers and the Cathedral give 3 dice like a standard building; a destroyed one gives 1. `[R 10.2, Owner · done · BuildingCoverDice]`
- **DFN-6** Frontal Armor: a heavy vehicle hit by AP from inside its frontal arc rolls 2 static dice (not more, however
  much AP). It does not trigger from its own hex (Assault). `[R 5.7 · done · FiringArc.FrontalArmorApplies]`
- **DFN-7** Defense upgrades and black-shield bonuses add 1 static die each Damage Phase. They stack with cover and
  Frontal Armor. `[R 5.6, Owner · done · UnitStats.DefenseDice]`
- **DFN-8** HE Splash hits the target hex and every adjacent hex, including friendly units, defenses and buildings.
  It is rolled once and applied to each. It does not trigger non-building cover. Friendly splash does not trigger
  building cover for allies. Vehicles keep their matrix resistance. A splash unit may target a unit or any hex it
  sees in range and arc. VP only when the enemy kills: a unit destroyed only by its own side's splash scores no VP.
  Owner: enemy units in the blast are hit only where the attacking side could target them (DMG-3, DMG-4: in its
  sight, and camouflaged ones only when spotted); its own units always.
  `[R 5.3.1, Owner · done (units and buildings; damage to battlefield defenses is todo) · Combat.SplashVictims, DamagePhase]`
- **DFN-9** Ice tiles: when damage is assigned to a unit on ice, it rolls the Ice Matrix dice for the highest-rated
  type assigned. Any red result destroys it (the attacker gets VP, the owner gets XP). If HE Splash covers several ice
  hexes, each unit rolls on its own. `[R 10.4 · partial (matrix only) · DefenseMatrix.IceCheckDice]`

### Destruction, XP and VP

- **XP-1** Each player gains 1 XP in step 2 of every Damage Phase. They gain 1 bonus XP for each different enemy unit
  they assign relevant damage to (damage that could hurt it). Commander abilities never give XP.
  `[R 7.5, Owner · done · DamagePhase.Resolve]`
- **XP-2** Each destroyed enemy unit gives its destroyers' team 1 VP, unless it has Heroic Sacrifice. The owner of each
  destroyed unit gains 1 XP (not for units lost to Overwatch). `[R 5.0.3, 7.5, Owner · done · DamagePhase.Resolve]`
- **XP-3** XP is per player; VP are shared by the team. XP buys XP upgrades and commander tiers. `[R 7.5 · done (economy) · Economy.Experience]`

---

## 6. Assault

- **ASL-1** A unit Assaults by making a normal move onto an adjacent hex held by an enemy. It may also Assault an
  empty hex with built barbed wire or tank traps that stop its type, unless that hex is a flag its team holds. Only
  one unit may assault a hex. The move ends there, and the assaulter spends no more CP that round.
  `[R 6.0, Owner · done · Movement.CanAssault]`
- **ASL-2** The assaulter attacks from the assaulted hex and can be targeted. It may attack something other than the
  unit it assaulted. Units that cannot attack at range 1 (mortars, snipers) cannot attack their Assault opponent.
  `[R 6.0 · done · Combat.DiceAgainst]`
- **ASL-3** Assaulting Infantry get no cover from the hex. Other attacks against assaulted Infantry still trigger
  cover. Frontal Armor and cover do not trigger between units on the same hex. A heavy vehicle may rotate as part of
  the assault move. `[R 6.0 · partial]`
- **ASL-4** An active Assault prevents neutralizing that flag. A hex under Assault cannot get new battlefield defenses.
  `[R 6.0 · todo]`
- **ASL-5** Resolution (Damage step 5):
  - The target left or was destroyed (or the defense is gone): the assaulter takes the hex.
  - The target is still there: the assault failed, and the assaulter retreats one hex (not a full retreat) to an
    empty neighbour towards a Retreat Point, and is Retreating for the rest of the round. Vehicles retreat too. Only
    if every neighbour is taken or blocked, the nearest empty hexes.
  - The assaulter was destroyed: it is removed.

  An Assault on an empty hex with wire or tank traps is won by destroying them: the assaulter may shoot the defenses
  of the hex it assaults (DEF-5; in the viewer, tap its hex once it is aimed). In a match the viewer marks the unit
  that falls back (ring, "Retreats" label, arrows to the one-hex choices) and names the hex in the header.
  `[R 6.0, Owner · done/user (player picks the hex) · Movement.ResolveAssault, Retreat.AfterFailedAssault, Viewer BoardSession.DefensesTargetable, BoardSession.RetreatingFromAssault]`
- **ASL-6** The tool takes the hex automatically at End round when the target is gone. A failed Assault stays pending
  until the player presses "Failed: retreat…" and picks the hex, because the tool cannot tell a failed Assault from an
  unresolved one. `[Owner · user]`

---

## 7. Supply Phase

- **SUP-1** Step 1, neutralize and capture. Any unit except Pinned or Retreating Infantry neutralizes an enemy flag it
  stands on. Infantry (not Pinned, Retreating or carried), Emplacements, and vehicles with Capture (even when carrying
  Infantry, or switched to capturing: FAC-9) capture flags. A unit does not need to stay on a flag to keep it. Neutralizing also happens in Damage
  step 2. In a match each change is its own logged step, e.g. "Supply: US Riflemen (U1) captures (4,5)." (the free
  board sets flags by hand). `[R 7.1 · done · Flags.Neutralize, Flags.PendingChanges, CaptureFlag]`
- **SUP-2** Income for each player = 1 Manpower + 1 Fuel + 1 Munitions, plus the team's flags. VP income comes only from
  Victory flags. Producing Infantry add to it (CMD-7). `[R 2.2, 7.1 · done · Game.Income]`
- **SUP-3** Step 2: each player adds their income to their stockpile. Stockpiles have no cap. The tool allows negative
  stockpiles (P-1: in a match only with Sandbox tools). `[R 7.2, Owner · done · Game.EndRound]`
- **SUP-4** Step 3: check the game end (FLOW-5). `[R 7.3 · done · Game.CollectSupply]`
- **SUP-5** Step 4: purchases. Teams alternate one purchase at a time in turn order; a team that passes buys nothing
  more this round. Teammates buy simultaneously.
  `[R 7.4 · done (every match, at the table too; any order on the free board) · Ai.MatchFlow, EndPurchases]`
- **SUP-6** Units: pay the cost and place the unit on an empty Spawn Area hex. Infantry may also go into an empty own
  transport there, or next to a spawn point (Slow for their first round). Units must be from the player's faction
  and of an unlocked tier. At most 3 of each Tier 1/2 vehicle and 2 of each Tier 3 vehicle in play at a time;
  Infantry and Emplacements are unlimited; some units have their own limit. `[R 7.4, Owner · done · Purchasing.VehicleLimit, Purchasing.Spawn]`
- **SUP-7** Starting units: each player places three Tier 1 Infantry for free before round 1. Use two each when a
  2 vs 2 is played on a map smaller than recommended. `[R 2.4, Owner · done · Economy.FreeSpawns]`
- **SUP-8** Upgrades: pay XP or Munitions; each upgrade once per unit (twice if printed twice); units may be upgraded
  anywhere and in the purchase step they spawn. `[R 7.4 · done · Purchasing.BuyUpgrade]`
- **SUP-9** Tier Buildings: pay the cost; Tier 2 before Tier 3. `[R 7.4 · done · Purchasing.BuildNextTier]`
- **SUP-10** Step 5, cleanup: remove retreat dice from units that finished retreating, then all pin dice.
  `[R 7.6 · partial (all cleared at End round) · Game.EndRound]`
- **SUP-11** Reinforce: damaged Infantry heal 1 for each source, and sources stack:
  - standing in its own Spawn Area (starting locations);
  - each adjacent allied unit with Reinforce (heal);
  - a Reinforce transport it rides in.

  A unit never reinforces itself, and nothing heals past full health. A unit that retreated this round heals 2 from
  each adjacent Reinforce unit (owner; RET-3's "be reinforced" gives way).
  `[R 7.6, Owner · done · Supply.ReinforceAndRepair, Supply.RetreatedReinforce]`
- **SUP-12** Repair: for each Wrench on its card, a unit repairs one adjacent allied Light Vehicle, Heavy Vehicle or
  Emplacement by 1 health. Two Wrenches repair two different units by 1 each, or one unit by 2. A unit repairs from
  inside a building or a transport, but not the transport it rides in; building an emplacement that round does not
  stop it repairing. (Unlike Reinforce, SUP-11, which heals every adjacent allied Infantry.) Where the Wrenches can
  heal in more than one way, the player chooses: in a match the round ends with a **Repairs** step (a list with one
  choice per Wrench, filled in with the AI's pick, Next ends the round); the AI picks where 1 health is worth the most,
  more on units the enemy can reach; on a free board each Wrench goes to the most damaged unit. The choices are logged
  in `FinishRound`; games logged before put each Wrench on the most damaged unit.
  `[R 7.6, Owner · done · Supply.ReinforceAndRepair, Supply.HasRepairChoice, MatchFlow.CloseRepairs, RepairPlanner, Viewer BoardSession.Repairs]`
- **SUP-13** Healing never crosses a red line. `[R 4.1 · done]`

---

## 8. Commanders and expansions

- **CMD-1** Each player draws 3 commanders from their faction's deck (its core-set commanders and the two universal
  ones, which are shuffled into every deck, owner) and may pick one of them at any time; they cannot switch later. The
  hand is kept in the game: typed in from the physical deck (`SetCommanderHand`) or drawn by the tool
  (`DrawCommanderHand`, the cards in the action so a replay needs no random generator); hands are open (owner). With a
  hand the pick must be one of its cards; without one (old saved games, a free board) any card of the deck; the
  sandbox may take any card of the deck, and may switch: the new commander starts with no tier unlocked, and what the
  old one gave units already on the board stays for the player to adjust by hand (`ChooseCommander` with `Sandbox`;
  in a match it needs Sandbox tools, for either team). A hand is entered once (undo to enter another). Computer players are dealt only fully Modelled
  commanders (CMD-3); if their deck has fewer than 3, the hand is short. Tournament play (draw 4, ban 1 of the
  opponent's) is not modelled: the owner asked for the 3-card draw first.
  Owner (2026-12-11): the viewer deals each person's hand by itself when a game starts (and when it restarts), before
  the match's first step; the player then picks one of its cards (no hand entry, no "Draw for me"). The sandbox (the
  free board, or Sandbox tools in a match) sets any card of the faction's deck from a dropdown, for either team. A game
  saved without a hand still picks from the universal commanders.
  `[R 8.2, Owner · done (tournament ban: todo) · CommanderRules.SetHand, CommanderRules.Deal, CommanderRules.Choose, SetCommanderHand, DrawCommanderHand, ChooseCommander; Ai.MatchFlow deals the computer's hand; Viewer BoardSession.DealHands, "Commanders" card]`
  Setup option "Core Commanders" (on by default, logged in `StartMatch.CoreCommanders`): off, each deck holds only the
  universal commanders, so hands are dealt and picks made from those two (a hand drawn from them has 2 cards). The
  sandbox may still take any card of the faction's deck.
  `[user · done · Commanders.For, CommanderRules.Available, Game.CoreCommanders]`
- **CMD-2** Commander tiers unlock left to right by spending XP; some need a Tier Building. After tier 4, 2 XP may be
  traded for 1 Manpower, Fuel or Munitions at any time.
  `[R 8.0 · done (XP may go negative, P-1) · CommanderRules.Unlock, CommanderRules.TradeExperience]`
- **CMD-3** Commander abilities affect only the player's own units, except repair, reinforce, retreat and sight.
  Damage abilities need no vision, give no XP, and do not trigger non-building cover or Frontal Armor. The card wins
  over the rules. Each tier is a list of typed effects (CMD-14 to CMD-25) and is either **Modelled** (the rules engine
  enforces all of it) or **Table-only** (some part is not in the engine: ramming, a unit's special rule, a
  building turned into an emplacement, ...). A Table-only tier is still unlocked, and the tool applies what it can (its
  units, free units, stat changes); the viewer marks it and lists what is left, which the player applies with Adjust
  (sandbox) (P-1). The computer values a Table-only tier at nothing.
  `[R 8.1, Owner · done (Modelled tiers) / user (Table-only parts) · Content/Commanders/CommanderEffects (SupportLevel), Viewer "Adjust (sandbox)", Ai.PurchasePlanner.TierValue]`
- **CMD-4** Lost Brigades, variants (RTS, Purist, Sturdier Buildings, Advancing Spawn) and Terrain Packs 1–4 are not
  modelled. `[R 9–12 · todo]`

- **CMD-5** Picking and unlocking: a team picks one commander at any time (`ChooseCommander`, CMD-1), unlocks its
  tiers left to right for XP (`UnlockCommanderTier`; a purchase in matches with the computer, CMD-2), places each free
  unit like a purchase but for nothing (`SpawnCommanderUnit`, in the Supply Phase), and every ability is a logged
  action (`UseCommanderAbility` for paid abilities; the universal commanders' own actions stay). A free unit must come
  from a Tier Building the team has built and counts towards the in-play limits (owner). Nothing in the engine or
  the AI knows a particular commander: both work from the effect types (CMD-14 to CMD-25). The AI picks a random card of its
  hand (without a hand: a universal commander) once it can afford a tier 1 (owner, 2026-12-10: an arena study that
  played each seed with every card of the hand found no valuation of the cards, by the board, the map's economy, the
  army to come or the enemy's, that beat a random pick measurably; random picks also have the AI play every
  commander). It values each tier by its effects' types against XP upgrades (saving XP for a good one), with one
  weight per effect type, never per commander; places the free units; uses Supply Phase abilities as purchases, unit
  abilities as Maneuver steps the evaluator scores, and "start of the Maneuver Phase" abilities (strikes, recon, group
  moves, round buffs) at the start of its first turn when their gain beats their cost; and trades XP after tier 4. The
  viewer's header shows each team's commander with a pip per tier (filled: unlocked); its Commanders card picks from
  the dealt hand (or sets any card in the sandbox, CMD-1), unlocks, lists every tier's text (Table-only tiers marked), places free units, uses
  team abilities (aiming strikes and recon on the board) and trades XP; the selected unit shows its unit abilities,
  allowed in the team's step of a match and at any time on a free board.
  `[Owner · done · Content/Commanders, State/CommanderState, CommanderRules, Ai.MatchFlow.WhyNot, Ai.PurchasePlanner.Commanders, Ai.ManeuverPlanner.CommanderSteps, Ai.Evaluator "production", Viewer BoardSession.Commanders, BoardView "Commanders"]`

### Universal commanders

Two commanders any faction may pick, as the owner described them (no card image; the owner gave the printed tier
names and answered the open details on 2026-12-10).

**Chris's Infantry Doctrine**

- **CMD-6** Tier 1, Chris's Infantry Doctrine (2 XP): each own Infantry unit may receive 4 CP per round instead of 3 (CP-2; Slow
  and Slowed still lower it). The team's 3 CP per turn (CP-1) do not change.
  `[Owner · done · CommandPoints.RoundLimit, CommanderBonus.FourCp]`
- **CMD-7** Tier 2, Quartermasters (1 XP; owner: tiers always cost XP): an Infantry unit standing on a
  resource point its team holds may take a No Fire die (1 action) to raise that point's income by 1 of its resource (the
  player picks on a mixed point). It cannot fire until it drops the die (1 action). Retreating units, units off the
  point and points lost to the enemy produce nothing. Whether to produce or move on to neutralize is the player's call.
  `[Owner · done · CommanderRules.ToggleProduction, CommanderRules.Production, Game.Income]`
- **CMD-8** Tier 3, Hardened Soldiers (4 XP): own Infantry get one more Defense die whenever cover gives them dice (map
  cover, buildings, sandbags; none while assaulting, DEF rules). Also one free Infantry unit.
  `[Owner · done · Combat.PoolAgainst, CommanderRules.SpawnFreeUnit]`
- **CMD-9** Tier 4, Medic Training (4 XP): pay 2 Munitions to heal an own Infantry unit by 1, a Retreating one by 2
  (owner), never past full health; each heal is a purchase turn in the Supply Phase (owner). Also one free Infantry unit with all its
  upgrades (the player picks each "or").
  `[Owner · done · CommanderRules.Heal, CommanderHeal, SpawnCommanderUnit]`

**Elite Vehicle Doctrine**

- **CMD-10** Tier 1, Elite Vehicles Doctrine (2 XP): a free purchase that takes a purchase turn: a vehicle loses all
  its Speed Dice and gains one Defense die, for good; later upgrades never give it Speed Dice. Only a vehicle with a
  Speed Die may do it (owner).
  `[Owner · done · CommanderRules.MakeElite, MakeEliteVehicle, UnitUpgrades.Elite]`
- **CMD-11** Tier 2, Crew Self Repair (4 XP, needs the Tier 2 building): pay 2 Munitions to repair a vehicle by 1 in
  the Supply Phase (each repair a purchase turn, owner). Also one free vehicle from the Tier 1 or Tier 2 building.
  `[Owner · done · CommanderRules.Heal, CommanderHeal, SpawnCommanderUnit]`
- **CMD-12** Tier 3, Panther Command Tank (5 XP, needs the Tier 3 building): the team may buy the Command Panther, which only
  this commander gives; one in play at a time. No card for it is in the repo: its stats, cost and upgrades are
  Panther, so they are the OKW Panther's (5 Health, range 3, 3 AP + fixed AI, 3 Manpower + 5 Fuel; XP 1: Defense,
  Munitions 3: Sight; owner). `[Owner · done · Commanders.CommandPanther, Purchasing.Spawn]`
- **CMD-13** Tier 4, Command Maneuvers (1 XP): when activating the Command Panther, pay 2 Munitions: it and each own
  Infantry unit next to it get a Speed Die for this round, to move one hex (free, CP-3). It comes after the Panther's
  first CP of the round, so it is once per round, for its infantry partners too (owner). `[Owner · done · CommanderRules.Advance, PantherAdvance]`

### Effect types

What a commander tier can do, in the engine's terms (`Content/Commanders/CommanderEffects.cs`). Each applies to the
team's units of a kind (a `UnitFilter`: a type, weapon teams, named units, or a trait such as Heroic Sacrifice).

- **CMD-14** Unit access: the team may buy the tier's units (they appear in the buy menu under "Commander"). Commander
  units have no upgrades unless printed. A unit with a printed rule the engine lacks (`UnitProfile.TableOnlyRule`) makes
  its tier Table-only. `[Card · done · UnitAccess, CommanderRules.UnitsFor, Purchasing.Spawn]`
- **CMD-15** Free units: placed like a purchase but for nothing, from a list or a kind, optionally with upgrades (all,
  or named slots); a recurring one ("whenever you do not have a Major in play") may be placed in any purchase step
  while none is in play (owner). Emplacements are built next to a builder as usual. A free Paratrooper is one wherever
  it is placed (owner): Double Slowed, and it uses up that round's drop (so it waits while the drop is used).
  `[Card · done · FreeUnit, CommanderRules.DueFreeUnits, CommanderRules.SpawnFreeUnit]`
- **CMD-16** Lasting changes: a stat change (Health, Defense, Speed, Slow, Sight, CP limit, Wrenches, traits, dice) or
  printed upgrades given for free reach the team's units of the kind in play and those spawned later, once each
  (Health raised with the maximum); "for new units only" cards only the later ones. A free option of an "OR" slot may
  leave the other option on sale (the free one keeps its place in the slot, shown as given, and cannot be bought).
  They are part of the unit's board stats (not "adjusted").
  `[Card · done · StatChange, FreeUpgrade, CommanderRules.Stamp]`
- **CMD-17** Upgrades: a commander adds upgrades a unit may buy (after its printed ones; one may exclude a printed slot),
  or makes a printed one cheaper or give more; a unit that bought it before gets the extra too (owner, also for cards
  saying "when purchased"). `[Card · done · ExtraUpgrade, UpgradeChange, Unit.Upgrades, UnitUpgrades.WhyCannotPurchase]`
- **CMD-18** Prices: units or a Tier Building cost less (never below nothing); a Supply Phase discount paid for with an
  ability lasts until the round ends. `[Card · done · PriceChange, Purchasing.PriceOf, Purchasing.BuildingPrice]`
- **CMD-19** Situational Defense: extra dice in a situation (in cover, next to an own Heavy Vehicle, within 1 hex of an
  own point, assaulting, in a hex with a barricade: sandbags, owner). Unless the card says it stacks, it counts as cover: the better of it and other cover, also
  assaulting or assaulted, and with "not in buildings" none there.
  `[Card · done · SituationalDefense, CommanderRules.SituationalDefense, Combat.PoolAgainst]`
- **CMD-20** Spawn options: units of a kind may also appear on any hex the team sees that is not a building
  (paratroopers, paradrops) or next to an empty standard building (infiltration), for the card's price, Slowed or
  Double Slowed (two CP less) for their first round, at most one a round (a free unit dropped that way counts); a unit
  that spawns only this way (Stormtroopers) cannot use the Spawn Area. Hexes and price follow from where it is placed.
  `[Card · done · SpawnOption, Purchasing.SpawnHexes, Purchasing.OptionFor, UnitStatus.DoubleSlowed]`
- **CMD-21** Paid abilities (`UseCommanderAbility`): a cost (team CP, resources, the unit's Health) and a timing. "At
  the start of your Maneuver Phase, spend your very first CP" abilities are used once a round before the team spent
  any CP (in a match: in its own turn; their CP come out of that turn's 3); "when spending a first CP on a unit" ones
  once a round per unit before it spent a CP; Supply Phase ones as purchases. On a free board any time.
  `[Card · done · Ability, CommanderRules.Use, CommanderRules.WhyCannotUse, Ai.MatchFlow.WhyNotAbility]`
- **CMD-22** Strikes: the targeted hexes (1, or 3 in a line, given in any order; the viewer aims a line at its centre
  hex and turns it when the centre is tapped again) each take the card's dice in the Damage Phase, on every
  unit there, camouflaged or not, the striking team's own too (owner: hex-targeted off-map artillery causes friendly
  fire), with no vision needed, no XP, only building cover and no Frontal Armor (CMD-3); killing an enemy scores VP, an
  own unit destroyed only by its own strike gives no VP (as HE Splash, ruling 23); on an empty hex they hit its
  battlefield defenses. The strike's dice join the target's other damage: one roll per target.
  `[Card, Owner · done · AbilityKind.Strike, GameState.Strikes, DamagePhase.PlaceStrikes, Hit.OffMap]`
- **CMD-23** Recon: the EYE die's hex and its neighbours are seen by the team this round, and camouflage there is
  spotted. `[Card · done · AbilityKind.Recon, GameState.Recon, Visibility.SeenByTeam, Combat.IsSpotted]`
- **CMD-24** Moves and protection: a group move ("all Infantry make an immediate free Move") gives every unit of the
  kind a Speed Die that must be used in that turn, before or after the unit's CP: it is gone at the end of the team's
  turn (owner; `EndTurn` notes unused ones in the log; it counts as used before the unit's own Speed Dice). A speed
  boost gives one unit (paid in Munitions or its Health), and Panther Advance the Panther and the Infantry next to it, a
  Speed Die for the round. Each ability is once a round per unit, apart from the others (a group move does not use up a
  speed boost). A round buff gives the units of the kind Defense dice or Camouflage until the round
  ends (a trait the unit has otherwise stays); going prone costs 1 CP (a Speed Die may pay it, owner; in a match it
  counts towards the turn's 3) and gives heavy cover from every side (even assaulted, not in a building), no more CP,
  moves or retreats this round. Exchanges trade resources; production toggles No Fire for income (CMD-7).
  `[Card · done · AbilityKind, Unit.GrantedSpeedDice, Unit.RoundBonus, UnitStatus.Prone, Production]`
- **CMD-25** Pairs and chassis: a unit bought as a pair (Osttruppen, the NKVD Conscripts) leaves its second squad to be
  placed like a free unit; vehicles that "use the X chassis" share X's vehicle limit.
  `[Card · done · UnitProfile.Pair, UnitProfile.Chassis, Purchasing.ChassisInPlay]`

### Faction commanders

Transcribed from the card images in `data/commanders/<team>/` (full text, units and the effects of each tier:
[docs/commanders](commanders/README.md)). Modelled: every tier is enforced; otherwise the Table-only tiers are listed.
The owner confirmed the transcriptions on 2026-12-10.

OKW (`Content/Commanders/OkwCommanders.cs`, [okw.md](commanders/okw.md)):

- **CMD-26** Breakthrough Doctrine: Heroic Sacrifice upgrade (+1 Defense assaulting), the Panzerfüsilier, infantry
  group move, cheaper Panthers. `[Card · done · OkwCommanders.Breakthrough]`
- **CMD-27** Elite Armored Doctrine: Kettenkrad, Heavy Luchs, vehicle group move, cheaper Sturmtigers. `[Card · done · OkwCommanders.EliteArmored]`
- **CMD-28** Firestorm Doctrine: Sturmpioneer flamethrower, Kettenkrad, Puma, veteran Stukas. `[Card · done · OkwCommanders.Firestorm]`
- **CMD-29** Fortifications Doctrine: camouflaged emplacements for a round, LeFH 18, Scout Luchs, Veteran Pak 43.
  `[Card · done · OkwCommanders.Fortifications]`
- **CMD-30** Grand Offense Doctrine: StG44 Volksgrenadiers, Puma, Kettenkrad Engineers (a Wrench), HEAT shells.
  `[Card · done · OkwCommanders.GrandOffense]`
- **CMD-31** Scavenge Doctrine: Manpower for Fuel or Munitions, Jaeger Recon Squad, Puma, Veteran LeFH 18. `[Card · done · OkwCommanders.Scavenge]`

US Forces (`Content/Commanders/UsCommanders.cs`, [us.md](commanders/us.md)):

- **CMD-32** Airborne Company: paratroopers and paradropped weapon teams (CMD-20), Raid Point speed boost, P-47 strike. `[Card · done · UsCommanders.Airborne]`
- **CMD-33** Armor Company: Assault Engineers, Armor Tactician, the Sherman Easy Eight, Defensive Smoke (SMK-2).
  `[Card · done · UsCommanders.Armor]`
- **CMD-34** Mechanized Company: cheaper .50 cal Jeeps, veteran Greyhounds and Wolverines, Defensive Smoke (SMK-2). `[Card · done · UsCommanders.Mechanized]`
- **CMD-35** Mobile Support Company: infantry discount, infantry group move, elite AT guns, the Priest. `[Card · done · UsCommanders.MobileSupport]`
- **CMD-36** Ranger Company: 4 CP Riflemen and a cheaper Munitions upgrade, Defensive Stance (prone), Priest, West
  Point Reserves (recurring Major). `[Card · done · UsCommanders.Ranger]`
- **CMD-37** Recon Support Company: +1 range LMG, Recon Sweep, Priest; Table-only tier 4 (two weapon teams dropped
  together). `[Card · partial · UsCommanders.ReconSupport]`

British (`Content/Commanders/BritishCommanders.cs`, [british.md](commanders/british.md)):

- **CMD-38** Advanced Emplacements: Forward Emplacement, 17 Pounder; Smoke Emplacement (SMK-2); Table-only tier 1 (defense die once targeted). `[Card · partial · BritishCommanders.AdvancedEmplacements]`
- **CMD-39** Commando Regiment: Camouflage upgrade, Forward Emplacement, Staghound; Table-only tier 4 (glider). `[Card · partial · BritishCommanders.Commando]`
- **CMD-40** Infantry Support Regiment: Reinforcing carriers, cheaper WASP flamethrowers, Bolster (Defense with +1
  Health), veteran Cromwells. `[Card · done · BritishCommanders.InfantrySupport]`
- **CMD-41** Lend Lease Assault Tactics: Thompson SMGs, Staghound, Infiltration Commandos (CMD-20), veteran Staghounds. `[Card · done · BritishCommanders.LendLease]`
- **CMD-42** Royal Engineer Regiment: Royal Engineers, Churchill AVRE, Emergency War Speed, Vehicle Crew Repairs (smoke, then repair 1: SMK-4). `[Card · done · BritishCommanders.RoyalEngineer]`
- **CMD-43** Special Weapons Doctrine: .55 cal AP Sniper, Hold the Line, Forward Emplacement, Churchill Crocodile.
  `[Card · done · BritishCommanders.SpecialWeapons]`

Soviet (`Content/Commanders/SovietCommanders.cs`, [soviet.md](commanders/soviet.md)):

- **CMD-44** Armored Assault Tactics: Recon Mode, tougher T-70s, Smoke Ambush (SMK-2). `[Card · done · SovietCommanders.ArmoredAssault]`
- **CMD-45** Assault Tactics: Scout Car production, Scout Cars for 3 Munitions, T-34 Wave; Table-only tier 4 (ramming). `[Card · partial · SovietCommanders.AssaultTactics]`
- **CMD-46** Conscript Support Tactics: bigger Conscripts, Hit the Dirt (prone), the T-34-85; Table-only tier 3 (Rapid Conscription). `[Card · partial · SovietCommanders.ConscriptSupport]`
- **CMD-47** Elite Artillery Tactics: recon, cheaper mortar shells, T-34 Wave, free Mortar and T-34. `[Card · done · SovietCommanders.EliteArtillery]`
- **CMD-48** NKVD Disruption Tactics: Conscript pairs, IL-2 strike, veteran SU-85s; Table-only tier 2 (Forward HQ). `[Card · partial · SovietCommanders.Nkvd]`
- **CMD-49** Soviet Ranged Tactics: cheaper sniper rounds, DShK 38 HMG, camouflaged AT guns, veteran SU-76s. `[Card · done · SovietCommanders.Ranged]`

Wehrmacht (`Content/Commanders/WehrmachtCommanders.cs`, [wehrmacht.md](commanders/wehrmacht.md)):

- **CMD-50** Elite Troops Doctrine: LMG-42 range, Stormtroopers (spawn only next to a building), G43 rifles, veteran
  Panzer Grenadiers. `[Card · done · WehrmachtCommanders.EliteTroops]`
- **CMD-51** Festung Armor Doctrine: MG Bunker, Osttruppen pairs, Pak 43 Emplacement, Tiger. `[Card · done · WehrmachtCommanders.Festung]`
- **CMD-52** Jaeger Infantry Doctrine: Camouflage upgrade, Panzerwerfer barrage, veteran Ostwinds; Table-only tier 3 (Hull Down). `[Card · partial · WehrmachtCommanders.Jaeger]`
- **CMD-53** Mechanized Doctrine: Speed upgrade, MG42 armored cars, free 222 and Panzer Grenadiers, Smoke Canisters (SMK-2). `[Card · done · WehrmachtCommanders.Mechanized]`
- **CMD-54** Panzerkorps Doctrine: cheaper Panzer Korps building, vehicle group move, Elite Sturmpanzer, Smoke Canisters (SMK-2). `[Card · done · WehrmachtCommanders.Panzerkorps]`
- **CMD-55** Spearhead Doctrine: Recon in Force, Incendiary Mortars, Fragmentation Bomb, Tiger. `[Card · done · WehrmachtCommanders.Spearhead]`

DAK (`Content/Commanders/DakCommanders.cs`, [dak.md](commanders/dak.md)):

- **CMD-56** Armored Airpower Support: Salvage Kits, Panzer Storm, Stuka strike, veteran Panzer IIIs. `[Card · done · DakCommanders.ArmoredAirpower]`
- **CMD-57** Armored Warfare Support: cheaper AI upgrades, Flammpanzer III, veteran 88s; Table-only tier 3 (Battlefield Salvage). `[Card · partial · DakCommanders.ArmoredWarfare]`
- **CMD-58** Defensive Warfare: Panzerpioneer and MG Bunker, Recon Tractor, 105 Howitzer, Prepared Positions. `[Card · done · DakCommanders.DefensiveWarfare]`
- **CMD-59** Desert Skorpion: Guastatori, Nebelwerfer barrage, 105 Howitzer; Table-only tiers 1 (the Guastatori's flame rule) and 3 (Funkpanzerwagen). `[Card · partial · DakCommanders.DesertSkorpion]`
- **CMD-60** Italian Coastal: Coastal Wall (a die on sandbags, CMD-19), Panzerjaeger health upgrade, 210/22 artillery; Table-only tier 2 (the Semovente's damage choice). `[Card · partial · DakCommanders.ItalianCoastal]`
- **CMD-61** Italian Combined Armor: vehicle discount, camouflaged Semoventi; Table-only tiers 2 (the Kradschützen's drop) and 3 (the Semovente's choice). `[Card · partial · DakCommanders.ItalianCombinedArmor]`
- **CMD-62** Italian Combined Arms: Breda and Bolster, 105 Howitzer; Table-only tiers 1 (Kradschützen) and 2 (the Bersaglieri's free move). `[Card · partial · DakCommanders.ItalianCombinedArms]`
- **CMD-63** Italian Field Engineers: Hold the Line, tougher Guastatori, Command Tiger again whenever none is in play;
  Table-only tiers 1 (the Guastatori's rule) and 3 (smoke after a pin: place it by hand, SMK-5). `[Card · partial · DakCommanders.ItalianFieldEngineers]`

---

## Confirmed rulings (owner)

These settle questions the rulebook leaves open. They are folded into the rules above.

1. Cover belongs to one hex side. Red lines affect both hexes.
2. Only Infantry enter buildings, including destroyed ones.
3. Sight is blocked by two building lines; touching a building does not block.
4. Bunkers and the Cathedral give 3 cover dice.
5. Multi-hex building: one building for sight and cover (no cover against an attacker inside it), separate health per hex.
6. Footbridges are hexes with a permanent tank trap.
7. Sandbags always cover two adjacent sides.
8. A black shield bonus is a built-in defense die; it stacks with Frontal Armor.
9. Transports: TRN-1 to TRN-5.
10. Tier costs are the same for every faction.
11. British emplacements are built next to a wrench unit. OKW converts a truck into each tier building, which is an emplacement.
12. Command Tiger: 1 AI + 3 AP, all turreted. Centaur AA XP upgrade: +2 AI. Flak Gun: 4 Munitions each, buy as many
    as you can pay for.
13. Forced-out passengers: the player picks the hex.
14. End round clears Retreating. A failed Assault waits for the player. If in doubt, let the user resolve.
15. Map transcriptions are best-effort; the owner fixes details by hand.
16. Starting stockpile: 6 Manpower, 6 Fuel, 6 Munitions on Across the Don and on Moro River; 6 Manpower, 4 Fuel,
    4 Munitions on Trois Ponts.
17. Supply Phase: Infantry heal in the starting locations or next to a unit with heal; vehicles heal next to a unit
    with a wrench.
18. XP: 1 per round, plus 1 per enemy unit fired at; losing a unit gives its owner 1 XP. Killing a unit gives 1 VP.
19. A normal game is played to 21 VP.
20. Vehicle limits as in the rulebook: 2 of each Tier 3 vehicle, 3 of each Tier 2 vehicle. Infantry are unlimited.
21. Units destroyed by Overwatch give their owner no XP; units with Heroic Sacrifice give no VP.
22. Assault matters: it stops the defender neutralizing the flag in the Damage Phase, and a won Assault takes the hex
    (and captures it) in the same round.
23. VP only when the enemy kills: a unit destroyed only by its own side's HE Splash gives no VP.
24. Retreats: a failed Assault retreats only 1 hex; the unit in a destroyed building hex retreats 1 hex, out of the
    building (not into its other hexes); a full retreat moves up to 6 hexes and ends when it reaches the Spawn Area or
    another Retreat Point. When no neighbour is free, a 1-hex retreat goes to the nearest free hexes. After a 1-hex
    retreat the unit is Retreating for the rest of the round. A unit retreats once a round. Which Retreat Point to head
    for, and so the direction, is the player's choice: the model does not check it.

## Open questions

Commanders (CMD-14 to CMD-63): the owner answered every transcription question on 2026-12-10 (docs/commanders).

Universal commanders (CMD-5 to CMD-13): the owner answered every question on 2026-12-10.

## Glossary

- **Assault**: moving onto an enemy-held hex (or a blocking defense) and contesting it until the Damage Phase.
- **Firing Arc**: the hexes a unit with a facing can fire into (ARC-2).
- **Relevant damage**: damage that could hurt the target, i.e. not a type it is immune to.
- **Retreat Point**: RET-1.
- **Set up / packed up**: a Weapon Team (or SetsUp unit) that can fire / can move; packed up is the No Fire status.
- **Slowed**: temporary Slow for a unit's first round after spawning next to a spawn point.
- **Spotting**: allies share sight; a unit may attack what any ally sees.
- **Speed Die**: a free action each round, used before CP.
