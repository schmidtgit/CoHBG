# CohBoardGame

C# model of the *Company of Heroes Board Game* (2nd edition rules), aimed at a combat calculator and later an AI.
The rules as implemented, the owner's rulings and what is still missing are in [docs/RULES.md](docs/RULES.md).

```
src/CohBoardGame.Model          the rules model (no dependencies)
src/CohBoardGame.Ai             heuristic AI and the match runner (depends only on the model; runs headless)
src/CohBoardGame.Arena          console app: AI vs AI fights and self-play tuning, saving replayable logs
src/CohBoardGame.Viewer         Blazor WebAssembly viewer (static site); also replays AI game logs
src/CohBoardGame.Server         relay for games over the internet (knows nothing of the rules; docs/MULTIPLAYER.md)
tests/CohBoardGame.Model.Tests  xunit tests for the rules
tests/CohBoardGame.Ai.Tests     xunit tests for the AI (one full game)
tests/CohBoardGame.Viewer.Tests bUnit tests that drive the viewer (games online through an in-process relay)
tests/CohBoardGame.Server.Tests tests for the relay
```

```bash
dotnet test
dotnet run --project src/CohBoardGame.Viewer      # http://localhost:5280
dotnet run --project src/CohBoardGame.Server      # the relay for games over the internet, http://localhost:5390
                                                  # (hosted at https://relay.302.name: deploy/relay/README.md)
dotnet publish src/CohBoardGame.Viewer -c Release -o publish   # static site in publish/wwwroot
```

`dotnet publish` compiles the viewer to WebAssembly ahead of time (AOT): the computer opponent thinks about 7 times
faster than in `dotnet run`, which interprets .NET in the browser, for twice the download (about 6 MB compressed). It
needs the build tools once: `dotnet workload install wasm-tools` (without `sudo`: this SDK keeps workloads per user;
if the build still says the workload is missing, `dotnet workload repair`). Publish with `-p:RunAOTCompilation=false`
to skip it. Builds, tests and `dotnet run` are unaffected.

To host under a sub-path (e.g. GitHub Pages `/repo/`), change `<base href="/">` in `wwwroot/index.html`.

## Viewer

Pick the map, each team's faction and who plays them:

- **Over the internet**: *Invite* as a team's player makes the game on the relay and gives a link (`/?join=…`) to send;
  whoever opens it plays that team on their own device. See [docs/MULTIPLAYER.md](docs/MULTIPLAYER.md).

- **Two people at the table**: both teams take turns on one device, and the board runs the rulebook's round
  (`MatchFlow` with no AI). The header across the top shows the round, the phase (Setup, Maneuver, Damage,
  Supply), whose turn it is with its 3 CP as pips (hover for the step in full), and the step's
  buttons: the Operations
  card's **Top** / **Bottom**, **End turn**, **Done retreating**, **Next** in the Damage Phase, **Done buying**, plus
  **↶ Undo** for the last thing a person did (a purchase with the computer's picks after it: it picks again; the buy
  panel has **↶ Undo** too). Moves outside a team's turn or over its 3 CP are refused with the
  reason. Tapping a destination for a heavy vehicle shows an arrow for each way it can end facing there: straight on
  or turned one tick either side, as each step may turn once, before or after it moves, for the same CP (turning
  further is **Turn left** / **Turn right**, 1 CP a tick); tapping the hex again takes the cheapest way. A heavy
  vehicle's turret fires all round but its fixed guns only into its front arc: the unit card says which dice are which
  (framed dice are fixed), and with it selected that arc is hatched on the board, turned to show where it would point
  while the pointer is on an arrow or a turn button. Both teams assign their damage (machine guns first), then **Next** rolls; a step where no unit has anything
  to shoot at rolls by itself. The dice sit next to the units, as on the table: the attack dice placed on a unit and
  the defense dice it rolls, then (for the rest of the round, with *Round history*) the damage it took and the
  defense dice that blocked. Buildings take HE and Flame damage: a pip per point of health on each building hex, and
  a building no enemy you can target stands in can be shot directly (tap it with a gun aimed). When a building falls,
  the unit inside retreats out of it once the phase is over (*Pick where it retreats*, one hex out of the building),
  before failed assaults. The Supply Phase runs by itself, one log line per step (flags captured, each team's
  income, the VP check), then the teams buy one pick at a time: **Buy unit** lists the units by tier under their
  Tier Building (with its **Build** button), and a yellow die with a question mark marks each unit with an upgrade
  left to buy. A team spends only what it has: units, upgrades, buildings and paid abilities it cannot pay for are
  greyed out. *Sandbox tools* brings back the hand tools, and with them a stockpile may go negative.
- **Smoke**: a team whose commander lets its units smoke their hex (Defensive Smoke and the like) gets a smoke step at
  the beginning of the Damage Phase, before any target is picked: the units that may smoke carry a small smoke cloud;
  tap one, then **Smoke**, and **Done with smoke** when finished. A smoked hex is greyed over until the round ends: no
  sight into it or through it (as with a building, a line that only touches it is not blocked), and a unit in it attacks, and is attacked by,
  adjacent units only; indirect fire goes over smoke but not into it. The computer smokes a unit when it saves more
  than it costs. With the full tools, the hex card has **Smoke this hex** / **Clear smoke**.
- **Free board (sandbox)**: no turns or phases. Copy the table onto the board while you play; normal actions follow
  the rules, but you can also set up situations the rules model can't produce yet (e.g. faction commander abilities), and
  **End round** collects income by hand.
- **Me against the computer**: you play one team, the AI the other (any of the six factions). The match
  runs the rulebook's round (`MatchFlow`): turn order, your free starting Infantry, four Maneuver turns each with
  3 CP per turn (the card shows what is left; **End turn**), final retreats (tap your Infantry, then where it goes; **Done
  retreating**; assaulting Infantry cannot retreat), the smoke step, the Damage Phase, supply, purchases one at a time (**Done buying**) and the end of the round, where
  your Wrenches repair (when they could go more than one way, a **Repairs** card lists each Wrench with the damaged
  vehicles and emplacements next to it, filled in with the AI's pick and marked 🔧+1 on the board; **Next** ends the
  round). In the
  Damage Phase you tap your unit (one with nothing it can hit is greyed out in the list), then its target (while it is aimed, a hex it can't shoot at shows a blocked pointer
  and a tap there does nothing), or **Suggest targets** for the units still without one (it never shoots the defenses on a flag you hold): the AI's
  targeting with the standard weights, searching harder than in play (groups of shots that make a sure kill, each damage type moved to
  where it works best), on top of what you already assigned and the machine guns' fire. The card lists your guns with the expected damage and kill chance,
  and **Kill odds** (on by default) puts a small dot in the tray of dice placed on each unit: green, it survives whatever is
  rolled; yellow, orange, red as its chance to be destroyed grows; a red cross, destroyed whatever is rolled (hover
  for the percentage). Only damage already assigned counts, never a shot you are still aiming. HE Splash puts its dice on
  every unit the blast hits (your own too; enemies only where your side can see them, camouflaged ones only when
  spotted), and its area is outlined. A unit immune to all of a gun's damage can't be its target (DMG-7: no
  Riflemen at a tank). A heavy vehicle aims each damage type on its
  own (tap it again for the next one): the list tags each *turret* or *fixed · front arc*, a fixed die is framed on
  the board, and aiming a fixed gun shades its front arc. Set-up machine guns fire first (**Next**; pins
  are shown). Then **Next** locks your other targets in and the computer shows its own (its shots in its colour, its
  dice next to your units, the kill chances in the card); **Next** again rolls the dice. Your targets are assigned for
  you when none of your units has anything to shoot at, and the roll happens at once when nobody fires. Its moves are highlighted (yellow ring) and drawn as arrows;
  it plays on by itself, with a short pause before each move. In each Maneuver turn the computer thinks for up to a
  minute and a half (*Thinking… 12s*, in the header's button row, with **Undo** beside it), in the background, so the page stays usable; undoing or moving something by hand meanwhile
  makes it think again. Moves outside your step are refused with the reason. *Sandbox tools* brings back the hand
  tools. Saved games remember which side the computer plays.
- **Watch the computer play itself**: both teams are AIs; each **Next** (in the header) plays its next move.

- **Select**: tap a unit to see its movement (green, CP cost; ⚡ marks a free Speed Die, gold when the move is all
  free), transports it can get into (blue ring), assaults (orange) and what it can attack this round (red); in a
  match, hexes that need more CP than the turn has left are faded. Tap a highlighted hex to move by the rules. Tap
  again to cycle between units on a hex (vehicle / passenger). In the Damage Phase, tapping your aimed unit's hex
  targets the enemy it shares the hex with in an Assault, or the wire or tank traps of the hex it assaults. When an
  assault fails, the unit that falls back is ringed and labelled "Retreats", with arrows to the hexes one step back.
- **Header**: a full-width bar over the board, as in an RTS: team 1 on the left and team 2 on the right (crest,
  stockpiles with income, XP, VP; the team whose step it is lit up), the round, phase and step in the middle, with
  one row for the step's buttons or the computer's thinking; it keeps its size as the steps go by. The round's
  Operation is in the match card. Once a
  team's commander is complete, its side offers **2 XP → 1** Manpower, Fuel or Munitions (CMD-2). Below it the map
  fills the window and the controls scroll on the right; on phones the page scrolls under the header.
- **Units** show their health inside a heart in their type's colour (green Infantry, yellow light vehicle, red heavy
  vehicle, purple emplacement), one icon per attack die along the bottom (sorted AI, AP, HE, Flame, as are the dice placed on a unit in the
  Damage Phase), status icons top left (ready / not ready for units that must set up to fire, assaulting, pinned,
  retreating, camouflage, defense dice, veteran),
  and down the left their range when it is more than the usual 2 and HE Splash. Icons are in `wwwroot/icons`.
- **Move arrows** show the round's moves in each team's colour, from a dot where the unit started to an arrowhead
  where it stopped (a unit's moves one after another in a turn are one arrow): this turn's bold, earlier turns'
  thin, dotted and faint, so the whole round reads at a glance without crowding the map. In the same style, a
  struck-through assault icon on the edge it fell back across marks a failed assault; the hex's tooltip names it.
  *Round history* switches these off.
- **Destroyed units** stay on the board until the round ends: their counter, faded, under a red cross, where they
  fell (smaller, above the counter of a unit that stands on the hex now).
- **Sight** shades what each team sees (Off, either team, or Both); it starts Off.
- **End of the game**: once a team has won, **Statistics** in the header opens a screen with the winner and the score,
  the board as it ended (flags in their owners' colours, the units where they stand) and the match in numbers for both
  teams: VP (from flags, from kills, and the bonus for the most Victory flags) and flags captured; Manpower, Fuel,
  Munitions and XP earned and spent; attack dice placed, damage dealt, taken and blocked, units destroyed and lost,
  assaults; units fielded (Infantry, light and heavy vehicles, emplacements) and commander abilities used. *Back to the
  board* closes it. The numbers are worked out from the log (`MatchStatistics`), so a
  loaded game file gets them too; changes made with the sandbox tools are left out.
- **Buy unit** lists the faction's units with their price, board stats as icons (health, attack dice, range, sight,
  defense, Speed Dice, slow, traits) and what the team has; locked tiers, prices the team cannot pay and units at
  their in-play limit (shown as "in play / limit", e.g. the US Major's 1/1) are marked.
  **← Back** leaves it. The selected unit's card shows the same icons, and its upgrade buttons the icon of what
  they add (splash, range, a die, health, sight...).
- **Add unit**: pick the side and a unit. *Buy* follows the rules (highlighted spawn hexes, unlocked tier, pays; the
  first three Tier 1 infantry are free). *Free placement* puts it anywhere it can stand, to match the table.
- **Economy** card: stockpiles with income per round, XP, built tier and "Build" for the next Tier Building; ± buttons
  to correct anything by hand. **End round** collects income and restores CP.
- **Commanders** card: enter the 3 commander cards you drew from your faction's deck (or **Draw for me**; the computer
  is dealt its own), pick one of them (any time; without a hand, a universal commander), see every tier's text (✓
  unlocked, 🔒 locked, UNVERIFIED notes, **Table-only** parts to apply with Adjust), **Unlock tier N** for XP (a
  purchase in a match), place each tier's **Free unit** on a highlighted spawn hex, use the team's abilities (strikes
  and recon are aimed by tapping hexes) and trade 2 XP for a resource after tier 4. Commander units appear in the buy
  menu once unlocked. The selected unit shows its abilities: No Fire production on a point, paid heal or repair, a
  free move, going prone, Speed Dice → +1 Defense (★ on the token) and Panther Advance; in a match each is allowed
  only in the team's own step (the button's tooltip says why not).
- **Reposition**: move a unit anywhere for free, to match the table.
- Barbed wire, tank traps, sandbags, flag owners, remove; line of sight per team; New round restores CP.
- **Adjust (sandbox)** on the selected unit: health, extra actions this round, sight, range, attack dice, pinned,
  retreating; marked "adjusted" until reset to its board stats.
- **Log**: every change (rule-following or sandbox) is a numbered line with its round. *◀ Back* / *Forward ▶* (or
  tapping a line) show the board at that point, which is also undo: a new action continues from there and drops the
  later ones (against the computer too: the match picks up from wherever the log is). *Save file* downloads the whole
  game; *Load a game file* on the setup screen replays it, and the game is also kept in the browser (*Continue last
  game*).

## Representation

| Concept | Type | Notes |
|---|---|---|
| Hex position | `HexCoord(Q, R)` | Axial coordinates, **pointy-top** hexes (flat sides E/W), so map rows are horizontal. `FromOffset(col,row)` uses odd-r layout. |
| Direction / facing | `HexDirection` | E, NE, NW, W, SW, SE. +1 = one "hex tick" counter-clockwise. A facing always points at a flat side. |
| Static board | `GameMap` of `Tile` | Immutable, built with `MapBuilder`, shared by every state and clone. |
| Hex side lines | `Tile.Edges` → `HexEdges` | Per side: a `CoverLevel` (None, Light +1, Heavy +2) drawn **inside this hex**, protecting only it; and an impassable flag for red lines, which always block both hexes and so are always set on both sides (`MapBuilder.SetImpassable` mirrors them, `Build()` rejects one-sided ones). A side can have both, e.g. heavy cover facing a river. |
| Hex contents | `Tile` | `Terrain` (Open/Water; a footbridge is an open hex with a permanent tank trap), `Structure` + `BuildingId` (same id = one multi-hex building), permanent tank trap, ice, flag (`ControlPoint`), spawn area. |
| Flags | `ControlPoint.Income` → `ResourceAmounts` | One of each resource icon on the hex (Manpower yellow, Munitions red, Fuel green, Victory blue), so two Fuel icons = 2 Fuel. Owner in `HexState.Controller`; `GameState.FlagIncome(team)` sums a team's flags. |
| Changing hex state | `HexState` | Barbed wire, built tank trap, sandbag sides, structure damage/destroyed, control-point owner. Stored sparsely: `default` = untouched. |
| Unit kind | `UnitProfile` | Name, short name, faction, tier, cost, `UnitType`, `IsWeaponTeam`, base `UnitStats`, upgrades (`UnitUpgrade`: XP or Munitions, cost, one or more `UpgradeEffect` options). |
| Unit numbers | `UnitStats` | Health, sight, range/min range, `AttackDie` list (type, fixed, indirect, close range), traits, wrenches, slow, speed dice, defense dice. |
| Unit on board | `Unit` (immutable record) | Owner, team, current stats (upgrades applied), health, hex *or* transport, facing, status flags (`NoFire`, `Pinned`, `Retreating`, `Assaulting`), CP spent, speed dice used, upgrades bought. |
| Whole state | `GameState` | Map + units + hex states. `Put` checks invariants (one holder and one assaulter per hex, transport rules, heavy vehicles have a facing). `Clone()` is a cheap shallow copy. |

Unit types and damage types: `UnitType` (Infantry, LightVehicle, HeavyVehicle, Emplacement) with their movement/combat
traits in `UnitTypeRules`; `DamageType` (AI, AP, HE, Flame) with the Resistance and Ice matrices in `DefenseMatrix`;
the white die in `DamageDie`.

## Queries (`Rules`)

- `Movement.CanStep`: terrain-level legality of a one-hex move (water, red lines, structures, barbed wire, tank traps).
- `Movement.CanAssault`: moving onto an enemy-held hex, or onto built barbed wire / tank traps that stop the unit type.
- `Movement.RangeOf`: every destination (with CP cost and path) and assault target for the CP left (+ Speed Die);
  units pass through others but don't end on them; heavy vehicles follow their facing rules. `Movement.Move` applies it,
  including heavy vehicles crushing barbed wire and sandbags.
- `Movement.HeavyVehicleSteps`: the 12 poses a heavy vehicle can reach for 1 CP; `Movement.Rotate` turns one tick in place.
- `CommandPoints`: actions left (CP up to the limit plus unused Speed Dice, which are spent first).
- `WeaponTeams.SetUp` / `PackUp`: 1 CP each; setting up fixes the Firing Arc; some teams cannot set up in buildings.
- `unit.Purchase(slot, option)`: buys an upgrade once and applies it to the unit's stats.
- `Game`: setup + board + round + each team's `Economy` (stockpiles, XP, built tier, free starting spawns).
  `EndRound` collects income (1 Manpower/Fuel/Munitions + flags), heals (`Supply.ReinforceAndRepair`: infantry in
  their spawn area or next to Reinforce, vehicles and emplacements next to a wrench, one per Wrench, as the
  `FinishRound` action's repairs say or each to the most damaged) and restores CP.
- `Purchasing`: three free Tier 1 Infantry in the first round, then units cost their price; spawn in the Spawn Area
  (infantry also into an own empty transport there, or next to a veteran Major, Slowed for their first round);
  Tier Buildings in order unlock units; upgrades cost XP or Munitions. Stockpiles may go negative (in a match the
  viewer allows it only with Sandbox tools).
- `Movement.ResolveAssault`: a won Assault (target gone) takes the hex, and `Game.EndRound` does this automatically;
  a failed one retreats to a hex the player picks from `Retreat.Destinations` (up to six legal steps, may pass through
  defenses, never across water or red lines). `EndRound` also removes Pins and Retreats.
- `Transport`: one Infantry unit rides in its owner's transport. Getting in is a move onto the transport's hex
  (`MovementRange.Embarks`), getting out a move to an adjacent hex; infantry can spawn inside (`GameState.AddPassenger`).
  Passengers can't be targeted, fire out and spot from the transport's hex (weapon teams can't set up inside), and are
  destroyed with it (`Transport.Destroy`).
- `Defenses`: barbed wire (stops Infantry, crushed by heavy vehicles), tank traps (stop vehicles), sandbags (heavy cover
  on two adjacent sides, crushed by heavy vehicles).
- `Visibility.SeenByTeam`: hexes any unit of a team sees (sight range, not past buildings).
- `Attacks.InRangeFrom` / `ThreatRange`: what a unit can attack from a hex, and this round (range, minimum range,
  buildings, Firing Arcs of weapon teams and fixed guns, set-up/pack-up costs).

## Action log (`Log`)

Every change to a game is a `GameAction` record (`BuyUnit`, `MoveUnit`, `EndRound`, `RepositionUnit`, `AdjustHealth`,
`SetFlag`, …) applied through `GameHistory.Do`, which runs it on a copy of the game and logs it with a readable line.
Actions carry the player's choices (where a forced-out passenger goes, where a failed assault retreats, which truck is
converted), so replaying the list from the setup rebuilds the game exactly, unit ids included. `GameHistory` keeps the
game after every action, so `Seek` is instant.

A saved game (`GameRecord`, format `coh-board-game-log` version 1) is JSON: the map id and faction names, then each
action with its round and log text. Hexes are written as printed on the board, `"column,row"` (`MapLibrary.At`);
units by their id, unit kinds by their Building Board name. Only the actions are used when loading; if one no longer
replays (the map transcription or a rule changed since), `GameHistory.FromRecord` loads everything before it and says
which action stopped it.

```json
{ "round": 1, "text": "US Riflemen moved (0,1) → (1,1) (1 CP).", "action": { "type": "moveUnit", "unit": 1, "to": "1,1" } }
```

## AI (`CohBoardGame.Ai`) and the arena

Not an LLM: a heuristic player with tunable weights (`AiWeights`, all in resource points), one set per faction
(all six: US, Wehrmacht, Soviet, British, OKW and DAK). The search space (every unit, every
hex, every turn, dice) is too big to search, so it is cut down:

- **Steps.** In each Maneuver turn (3 CP) the `ManeuverPlanner` lists every single step for one unit (a move; an
  assault; move and set up; pack up, move, set up; set up or turn an emplacement; turn; build wire, a tank trap or
  sandbags; switch a T-70 to capturing; retreat) and applies each to a copy of the game.
- **How hard it thinks** (`SearchLimits`, not a weight). *Greedy* plays the best single step while one beats doing
  nothing (the fastest: training). *Turn* searches whole turns: a beam of the best partial turns, plus each unit's
  best, carried step by step (up to 4 steps, then planned again), so one unit can make way or screen for another.
  *Deep* (play against people) also plays the best twelve turns against the enemy's likely reply, its next turn as
  the AI would play its faction, and weighs the position after it half as much as the position after ours. The reply
  is what makes the difference: in the arena, with the same weights, *deep* with six replies won 59–68% of its games
  against *greedy* (three leagues, 360 games), while *turn* alone won 43–49% (planning harder on the forecast alone
  mostly finds its blind spots); twelve replies won 57% against six (216 games), while weighing the reply more or
  adding our own counter-turn did not help. A plan is played
  step by step and made again when the board is not what it expected. With a time limit (the viewer: 90 seconds a
  turn) the search is anytime: half the time for planning, the rest for replies, best plan first, then single steps.
- **A forecast instead of look-ahead.** The `Evaluator` scores a position by VP, unit value (by health), the Damage
  Phase if it came now (machine guns pin first; exact odds from `Combat.Odds`), who holds each flag after this
  round's Supply Phase, pull towards other flags, exposure to what the enemy can still reach, and cover.
- **Turn awareness.** An enemy with turns left can still dodge, flank or close in: damage we expect to deal to units
  that can still move counts less, and the threat map allows each enemy turn 3 CP. An enemy with no turns left cannot
  move at all, so the last turn of the round can safely pick off what is in range. Unspent actions that can still be
  used this round have a little value (split moves, keep options open), and while more turns follow, CP poured into
  one unit cost a little (`Spread`): many units moved a little can each still follow up, and give the enemy more to
  answer. Not in the first `OpeningRounds` (2): the opening is a race for the flags, and a turn's CP go into one squad
  until it gets there. A step must gain `MinimumGain`, capped at 0.5: self-play pushed the Wehrmacht's to 1.9, and against people
  it then passed its turns with its reserves at home.
- **Flags as the Supply Phase will see them.** A unit on an enemy flag neutralizes it (even if it then dies) unless
  the hex is assaulted or the unit is pinned, survivors capture, and an assaulter that destroys the defender takes the
  hex. That is why the AI assaults (to save a flag from neutralizing, and to take one a round early), and why machine
  guns covering flags are valued: their Overwatch and pins deny the ground to Infantry. Other set-up weapons (mortars,
  AT guns, emplacements) covering flags count a little too, so mortars set up early where they can stay.
- **Routes.** Distances to flags (`Routes`) follow the unit's terrain (vehicles go round buildings and printed tank
  traps) and count built wire or tank traps that stop it as a few extra steps (`AiWeights.DefenseDetour`, about the
  round it takes to shoot them away), so a vehicle parked behind a tank trap no longer thinks the flag beyond is next
  door.
- **Fast capturers.** Units count towards a flag by the rounds it takes them to get there at their moves per round
  (3 CP, at most 3 per unit, plus Speed Dice; passengers move with their transport), so a Kubelwagen or Jeep, faster
  still with its speed upgrade and with a squad inside, reaches flags far away. New units spawn on the hex from which
  they reach the most valuable flag next round.
- **One flag per squad, this round first.** A squad can take one flag a round, so in the pull towards flags each squad
  pulls one: a squad on a flag it is taking pulls no other, the others are matched one to a flag, and a flag left
  without one feels the nearest at `SharedFlagPull`. A squad that cannot get onto a flag before the round's captures
  (no CP left for it) pulls it at `LaterPull`: before, squads walked past a flag they could take to stop next to the
  Victory flag, and took nothing that round.
- **Home, contested and enemy flags.** A flag within 3 steps of our Spawn Area is a home flag, within 3 of the enemy's
  an enemy flag, the rest contested; `HomeFlags`, `ContestedFlags` and `EnemyFlags` (all 1 to start, 0.25 to 4)
  multiply what each counts for (holding it, the pull, the fight over it), so training can make a faction defend or
  raid.
- **Buildings.** HE and Flame on an enemy in a building count what they do to the building (`BuildingDamage`,
  `BuildingFall`). Infantry in a bunker count its cover by `BunkerCover` (as a house's to start) and its AP die in the
  damage forecast. In the Damage Phase the AI also shoots down empty buildings the enemy's Infantry are nearer to than
  ours (`BuildingDenial`): the cover they lose, 3 dice to 1 (a bunker also its AP die). A destroyed building still
  blocks sight, so it opens no lines.
- **Taking from the enemy.** An enemy flag counts twice a neutral one (they lose the income, we gain it), and more
  when the enemy is short of that resource (`ResourceNeed`); stealing a Victory flag swings the VP race both ways.
- **Fortifying.** Wire (against Infantry) and tank traps (against vehicles) on its own flags count for the team
  holding them, so a wrench unit standing on a flag uses spare actions to fortify it. Sandbags facing the enemy count
  through the cover they add to the damage forecast.
- **Final retreats.** After the last turn each side, in turn order, retreats Infantry that would die for nothing
  (positions are final, so the forecast is exact). A retreat the AI chooses during its turns waits for this step: the
  unit stays where the enemy has to spend moves and fire on it, the rest of the round is planned as if it had gone
  (`ManeuverPlanner.Retreats`), and it leaves here unless staying has turned out better. It retreats at once only
  when another of its units is to end on its hex. (An early "forward" retreat to a Major is not planned.)
- **Transports.** A passenger cannot be targeted and fires out from its transport's hex, so a loaded half-track or
  scout car is a mobile, protected firing position (a sniper inside is the classic). The AI counts the passenger's
  reach from wherever the transport can drive, values the cover it gets inside, counts passengers towards flag
  pressure, and values killing a loaded transport as killing both. The enemy's threat map expects only one enemy
  mover per remaining turn to come for any one hex (3 CP a turn are shared by the team), which keeps fragile vehicles
  from looking doomed everywhere. Purchases value an empty transport by the Infantry that could ride in it, and
  Infantry more when an empty transport waits in the Spawn Area.
- **Engagement.** A small pull towards having every unit able to reach something worth shooting next round, so
  units do not idle at the back.
- **Frontal Armor.** A heavy vehicle's moves include each facing it can end with for the same CP (MOV-5), and the
  threat map takes its Frontal Armor off the danger from enemies with AP dice in its front arc (no more than their
  damage: the enemy may fire with its flankers alone). Enemies that must move to fire count `FrontFromMovers` as much,
  as they may drive round to the flank; the Damage Phase forecast already used each unit's real facing. Fixed guns
  fire only into the front arc (the turret all round): an enemy's fixed guns count outside it only as a move (it
  must turn first), and enemies inside our own fixed guns' arc and range pull their front round (`FixedGunArc`).
- **Presence.** Per flag, our share of the fighting power both teams can bring onto it next round (a unit more than a
  round's moves away counts 1/rounds² as much), times what the flag is worth to both teams: tanks and other units that
  never take flags move up to the contested flags instead of waiting in the Spawn Area (`AiWeights.Presence`). A
  unit's fighting power is its dice against the enemy army as it is, each unit type by its share of the army's value
  (`ThreatMix`; 0 counts only dice against Infantry), so a tank destroyer facing tanks moves up as readily as a squad.
- **The endgame.** `GamePhase` estimates the Supply Phases left from each team's VP, Victory flag income and expected
  kills. Over the last rounds resources lose their value (in the last round income, stockpiles and XP are worth
  nothing and the AI stops saving); in the round the game will likely end VP count double, units count less for
  themselves, and an exposed unit also risks the VP the enemy would score for it, so units are only risked for a
  better VP trade.
- **One value per VP.** Every VP is worth `VictoryPoint`, however it comes: a kill (ours or the enemy's, outside the
  weight of the damage exchange), the Victory flag bonus, or a Victory flag's income, which is worth
  the VP it scores at the coming Supply Phase plus those of the rounds left, each counted `FlagHold` times as much as
  the one before (the chance the flag is still ours): 1.5 VP early on, 1 VP in the last round. Weights saved when a
  Victory flag had its own value (`VictoryIncome`) load with the VP valued so that their flags keep that worth.
- **Sure kills and the score.** A kill the target cannot avoid (it has no move or retreat left and cannot survive the
  dice) counts on top of the expected exchange as the unit off the board plus its VP (`SureKill`), scaled by the kill
  chance squared: a sure kill counts in full, a coin flip a quarter. Units of ours that would surely die count against.
  Caution follows the score (`LeadCaution`): ahead, exposure and losses weigh more; behind, less, more so as the
  leader nears the VP target.
- **Greedy targeting.** `Targeting` adds one assignment at a time by expected value (kills are worth the unit plus the
  VP, so focus fire comes naturally; MGs value pins; heavy vehicles aim each damage type on its own, for XP or where
  it counts). HE Splash units consider every hex next to enemies and weigh everything in the blast, own units
  counting against; a heavy one (Sturmtiger, StuG III D) shells with its HE and aims its other dice elsewhere. Spare dice clear enemy wire or tank
  traps from a flag it wants or a hex it assaults (2 damage removes them), and any that lengthen its units' way to
  the flags it wants more than they slow the enemy (`AiWeights.RouteClearing`), such as a tank trap sealing a road.
  HE and Flame on an enemy in a building also count what they do to the building (BLD-5): progress towards its fall
  (`AiWeights.BuildingDamage`) and the chance it falls and the unit has to retreat out of it (`AiWeights.BuildingFall`);
  against a building its own units stand in, they count against. Infantry in a bunker get its AP die (BLD-8) in every
  forecast, so the evaluator values holding one. A unit whose building fell retreats to the safest hex towards home.
- **Purchases against the board.** One purchase at a time, alternating with the enemy, in the guide's order:
  upgrades and tiers first, units last (they reveal intent), a transport before the Infantry that can spawn into it.
  Units score by how much more of the enemy's current army they help deal with (diminishing once a target is covered;
  vehicles the enemy could field soon count a little), how long they would last against the enemy's dice (longer for
  units that outrange much of the enemy army, such as snipers and mortars: `Standoff`; longer for a type the enemy can
  hurt much less than Infantry, even with the best unit it can afford by next round, such as a tank before it has
  anti-tank weapons: `Unanswered`), the need for flag takers, for
  machine guns the share of enemy Infantry, and for units that see further than most (a sniper's Sight 3) the fire of
  ours that needs a spotter, such as mortars shooting past their own sight (`SpotterValue`). Upgrades score by what they do next round: new
  dice against enemies by how sure they are to meet (in range now, after our move, only if both move, further), health,
  defense or camouflage only where the enemy can hit the unit, speed when it is far from the action. British
  emplacements go next to a wrench unit on the hex that covers most, best on a flag, and count less where the enemy
  can reach them (they cannot move or retreat: easy VP for the enemy). The three starting Infantry get at most one
  weapon team; late in the game fast units and flag takers count more. A Tier Building counts less the more rounds of
  income its best unit would still need once the building is paid for (`TierWait`), and what an upgrade adds counts
  less on a unit the enemy is likely to kill first (`UpgradeRisk`). Prices follow the stockpile (`ResourcePrices`):
  a resource that would last several times longer than the scarcest one (at the faction's usual mix of prices) costs
  that many times less, at most 4 (`SurplusPricing`), so a team short of Manpower spends its spare Munitions on
  upgrades and picks units that cost the Fuel it has.
- **OKW Tier Buildings and the DAK half-track.** OKW builds a tier by converting a supply truck where it stands
  (`TierBuildings`): a site scores by the steps the tier's units save by spawning there (as long as the building
  is likely to stand), its guns, a flag under it, less the risk of losing it (truck, building and a VP) and a
  Spawn Area hex it would block. A truck that could drive to a much better site waits a round unless a unit of the
  new tier can be bought at once (`TierPatience`); a loaded truck counts less (its passenger must get out); a
  destroyed building is rebuilt; a new truck counts for the building it could become. In the Maneuver Phase the
  `Evaluator` pulls trucks towards good sites when the building is affordable at the coming Supply Phase. DAK buys
  an SdKfz 250 together with Infantry that spawns into it for 2 Manpower less (FAC-7) when that Infantry is worth
  buying at the lower price; the half-track's score counts the saving and its rider.
- **Commanders.** It is dealt 3 fully Modelled commanders of its faction's deck and, with XP for a tier 1, picks the
  card whose tiers are worth most to its army. Every tier is valued by its effect types, one weight per type
  (`CommanderStatValue`, `CommanderUnitAccess`, `StrikeValue`, `GroupMoveValue`, ...; a Table-only tier is worth
  nothing), never per commander. A tier competes with XP upgrades by what it adds over the next rounds
  (`CommanderTier`, `CommanderHorizon`), and a good tier it cannot yet afford holds back cheaper XP upgrades
  (`CommanderSaving`). Free units are picked and placed like purchases. In its moves, Infantry count the 4th CP; a
  squad on a point it can produce on takes the No Fire die when the income (`ProductionValue`, scored by the
  `Evaluator`) beats its lost fire; paid heal and repair go to units that would not heal anyway; free repairs
  (`RepairPlanner`) put each Wrench where 1 health brings back the most value, more on units the enemy can reach
  (`RepairThreat`), and the `Evaluator` counts the repairs to come (`RepairValue`), so engineers and damaged vehicles
  end the round side by side; a vehicle becomes an
  Elite Vehicle once its Speed Dice matter less than the Defense die where it stands; the Command Panther advances
  with the infantry next to it; after tier 4 spare XP is traded for the resource it needs most.

Many of these come from the community strategy guide (`coh-guide`). `MatchFlow` runs a game by the rulebook's
structure (turn-order roll, setup, the Operations card the first team draws and picks 2–5 turns from (or 4 turns,
First Game Rules, with `--first-game`), 3 CP a turn per team, final retreats, smoke, Damage Phase with MGs first, Supply
with capture, income, 21 VP game end, alternating purchases, end of round) step by step, for any mix of AI and human
teams; where the match stands is read off the log (`EndTurn`/`EndRetreats`/`EndSmoke` markers close turns, retreat
and smoke steps), so
stepping back and playing on works. `Match` runs it for two AIs and logs every action, dice rolls included, so the
viewer can replay it.

**Fair play.** The AI plans with odds (`Combat.Odds`), never with rolls. The match runner gives each AI a copy of the
game, so the only way an AI changes the real game is by committing actions, and it checks them as it checks a person's
(`MatchFlow.WhyNot`: whose step it is, the turn's 3 CP). A Maneuver step (a move with what goes with it, such as a
Panther Advance) is logged all or nothing. Dice are rolled from the operating
system's randomness only after both teams have committed their Damage Phase targets (`RandomDice`); `--dice-seed`
exists only to reproduce a game while debugging (training seeds dice so candidates are compared on the same rolls).

**Training.** `train` tunes each faction's weights by self-play, a (1+1) evolution strategy. Every generation a
mutated copy of each faction's current weights (the champion) plays the same games as the champion (same seeds, maps
and dice) against every faction, on both sides, plus a mirror match. Playing all opponents keeps each faction good
overall instead of good against one. A single game is mostly luck, so the run guards against keeping lucky changes:

- **Confirmed acceptance.** A candidate that scores clearly more (`--margin`, default 2) plays a second batch on
  fresh seeds and replaces the champion only if it clears the margin again. Step sizes grow after a success and
  shrink slowly after a failure.
- **Fixed opponents.** Every other rep is against an *anchor* of the opponent faction (the weights the run started
  from, the opponent styles, then its past bests; `--with-defaults` adds the untrained defaults) instead of its current
  champion, so the factions cannot just adapt to each other's drift.
- **Opponent styles.** `AiStyles` are the untrained defaults with one leaning each: a *hunter* that goes for kills and
  closes in on what cannot get away, a *cautious* player that keeps out of reach, and a *rusher* that races for the
  flags. They are anchors and take turns with the starting weights in the benchmark (`--no-styles` leaves them out),
  so a faction cannot keep a habit no AI of its own kind punishes (the trained Soviets ignored danger).
- **Best checkpoint, not the last.** Every `--checkpoint` generations (25) the champions play a fixed benchmark
  against every faction's starting weights and the styles, `--bench-games` per pairing (12), each style on every map
  in turn, thinking at `--bench-search` (default *turn*: the generations play greedy for speed, but the weights kept are
  the ones that play best with a turn search, as people face). Games replay exactly from their seeds,
  so the benchmark is the same games every time and an unchanged champion ties its best exactly. A champion that beats
  its best by `--bench-margin` (0.03) then plays fresh benchmark games, and so does the best; if it wins those by the
  margin too it becomes the best: saved to `--weights-dir` and `OUT/weights`, and added to the anchors. A champion that
  falls `--reset-below` (0.15) under its best goes back to the best. The saved weights are never the result of drift,
  and a run never ends worse than it started.

The current champions are in `OUT/current`, the log in `OUT/training.txt`. Games that crash (scored as draws), have AI
actions refused or do not replay the same are counted after each generation and benchmark, with the first few named
(map, factions, seed), so a bug cannot quietly skew a long run. Ctrl+C stops gracefully (the generation
being played is dropped). Trained weights are saved in `src/CohBoardGame.Ai/Weights/` and embedded in the AI library
(`AiWeights.ForFaction`); `league` measures them against the defaults or another set. A knob missing from a saved
file (added after it was saved) keeps its default. Knobs are held within bounds when weights are loaded and after
every mutation: a share, a chance or a fading factor (`[Share]`, such as `Variety`, `Evasion` and `Stockpile`) to 0..1,
since past 1 its formula turns upside down (a `Variety` of 11.6 made each Conscript the Soviets owned make the next
one more attractive, so they bought nothing else); a knob with `[Bounds]` to those (the lifetime bonuses such as
`CamouflageLife` to 0..3: at 72 camouflage was worth 70 times a unit's price); every other knob to a tenth to ten
times its default (`AiWeights.DefaultRange`). A knob set to exactly 0 stays 0: the term is switched off.

**Maps.** `play`, `train` and `league` rotate through every map in `Maps.All` by default, so the weights are not tuned
to one board. Both sides of a pairing play the same map, and in training the candidate and the incumbent always play
the same map, seed and dice. Each training rep of a pairing is on the next map and the rotation moves on every
generation, so `--reps` at least the number of maps plays every map each generation. `--map moro-river` (or a
comma-separated list) restricts the pool. The game lines, logs (`game-001-us-vs-wehrmacht-moro-river-seed1000.json`)
and headers name the map. Knobs that only matter on some maps (`[NeedsMap]`: `BunkerCover` on maps with bunkers;
`BuildingDamage`, `BuildingFall`, `BuildingDenial` on maps with buildings that take damage) are mutated only in a
generation that plays such a map, and an accepted candidate keeps its change to them only if its games on those maps
(both batches) are no worse than the champion's; otherwise they go back ("Bunkers knobs kept back" in the log). Games
on other maps cannot tell a better bunker weight from a worse one, so they no longer move it at random.

```bash
# Every faction pairing, 4 games each (sides alternate); logs and summary.txt (with a win table) in games/
dotnet run --project src/CohBoardGame.Arena -c Release -- play --games 4 --out games
# Train all six factions' weights (writes src/CohBoardGame.Ai/Weights/*.json; rebuild to embed them)
dotnet run --project src/CohBoardGame.Arena -c Release -- train --generations 25 --reps 2 --out tuning
# Trained weights against the defaults, every pairing and mirror, both sides
dotnet run --project src/CohBoardGame.Arena -c Release -- league --games 4 --out tuning
# ... or against another set of weights
dotnet run --project src/CohBoardGame.Arena -c Release -- league --games 8 --vs-dir tuning/weights-round4 --out tuning
# Behaviour per faction over a folder of game logs: purchases, transports and passengers firing out, MG pins, damage by unit
dotnet run --project src/CohBoardGame.Arena -c Release -- stats --out games
# Why the AI did something: the position before action 120 of a log, the best steps and how each score term changed
dotnet run --project src/CohBoardGame.Arena -c Release -- explain --log games/game-001.json --at 120 --top 8
# How long the AI thinks: every Maneuver turn of a log played again at a search level, timed and compared with greedy
dotnet run --project src/CohBoardGame.Arena -c Release -- bench --log games/game-001.json --search deep
# Search levels against each other (--search for side A, --vs-search for B): greedy, turn, deep or beam,per-unit,replies
dotnet run --project src/CohBoardGame.Arena -c Release -- league --games 4 --search deep --vs-search greedy --out tuning
```

`play`, `train` and `league` think at `--search greedy` unless told otherwise (deep games take about ten times as
long; training's benchmark thinks at `--bench-search`, default *turn*); `human` plays *deep*. In the arena a turn
search plays the enemy's replies with the weights the enemy actually plays with; in the viewer and `human`, with
that faction's trained weights.

**Playing the AI from the command line.** `human` plays by correspondence: the game lives in a file the viewer can
load, and every command runs the same `MatchFlow` as the viewer (after your commands the AI plays until it is your
decision again, then the board is printed). `human` alone lists the commands (`op top|bottom` picks the Operation
when you go first).

```bash
dotnet run --project src/CohBoardGame.Arena -c Release -- human new --file my.json --me US --ai Wehrmacht
dotnet run --project src/CohBoardGame.Arena -c Release -- human do --file my.json "op bottom; move 3 4,5; end"
```

To watch a game, open the viewer, choose **Load a game file** on the setup screen, and step through the log. Not
modelled yet: building damage and the Table-only commander tiers (see RULES.md CMD-3).

The arena deals both sides a commander hand from each game's seed (so in training the candidate and the champion get
the same hands); `--commander NAME` makes every side whose deck has it play that commander. The play summary and
`stats` list, per commander, how often it was drawn, picked, won with, its tiers unlocked and abilities used.

**Operations Deck.** The AI that draws the card counts the turns of 3 CP it wants this round (each unit with a step
worth taking wants that step's CP; a set-up mortar or MG in position wants none), and picks the option closest to it,
the fewer turns on a tie: going first, it should not hand the other team, which moves last, a turn it cannot use
itself (`AiWeights.OperationTurns` scales the count). The AI that did not pick knows only short (2–4) or long (3–5):
it weighs the chance of another turn from the cards it has not seen (the discard pile is public) and the turns already
played.

## Units

Six factions from the core set and expansions (their core-set commanders are in `Content/Commanders/*`, the two
universal ones in `Commanders`; see docs/commanders): `UsForces`, `Wehrmacht`, `British`, `Soviet`, `Okw`
and `Dak`, registered in `Factions`, each with 3 Tier Buildings (Tier 2 costs 1 Manpower + 2 Fuel, Tier 3 costs
1 Manpower + 3 Fuel for everyone).

- A black shield in the Bonus column is a built-in defense die (`UnitStats.DefenseDice`).
- "Has Firing Arc and Setup like a Weapon Team" is `UnitTraits.SetsUp` (88mm Flak, Flakvierling, mortar half-track).
- Emplacements (purple) are built next to an own Infantry unit with a Wrench: one per Wrench per round, not in the
  round the builder spawned, not across red lines or onto water, buildings, barbed wire or units.
- OKW builds Tier 2/3 by converting an SWS Supply Truck into the building's emplacement; units of that tier may spawn
  next to it (Slow their first round); if it is destroyed the tier stays and another truck can rebuild it.
  Sturmpioneers build Flak Guns (4 Munitions each, one per wrench per round).
- When a vehicle stops being a transport (an upgrade) or a truck is converted, its passenger gets out and retreats to
  a hex the player picks (`Purchasing.UnloadHexes`: empty hexes within six).
- Printed abilities the rules don't apply yet (Strafing Fire, Command Tiger's capture order, anti-aircraft) are shown
  as notes or traits.

## Rules settled

- Cover lines belong to one hex side; red (impassable) lines always affect both hexes.
- Only Infantry enter Buildings, including Destroyed Buildings.
- Sight is blocked by crossing **two** building lines: you can see into a building, not out the other side.
  Touching a building (at a corner, or along its outer edge) crosses nothing. Running along the inner edge of
  a multi-hex building counts as inside it, and so does a line that enters a building through a corner and
  leaves through the far side.
- Bunkers and the Cathedral give Infantry 3 static Defense Dice, like a standard Building. Infantry in a bunker add an
  AP die against units outside it; a destroyed bunker is a destroyed building.
- A multi-hex building is one building for sight and cover (no building cover against an attacker inside it), but each
  hex has its own health and is destroyed on its own (then it becomes a separate destroyed building).
- Footbridges are open hexes with a permanent tank trap. Sandbags always cover two adjacent sides.

## Across the Don transcription

`across-the-don.json` (in `Content/Maps`, like every map; it began as code, `MapLibrary.AcrossTheDon()`) was read from a
photo of the board. `MapLibrary.At(column, row)` addresses it the way it
looks: rows from the top (0–10), columns from the left of each row; even rows have 12 hexes and start half a hex in,
odd rows have 13. Half hexes cut by the board edge are not part of the map. The two barns, (3,4)+(4,5) and (8,5)+(8,6), are each one 2-hex building. The footbridges at (5,4) and (6,6) carry
permanent tank traps. The rest is a best-effort reading of the photo.

## Moro River transcription

`moro-river.json` is the same printed panels as Across the Don (its image matches pixel for pixel apart from the
flags and spawn labels), so both maps use the same `At(column, row)` positions. Team 1 spawns in
(4,0)–(11,0) under the "TEAM 1 SPAWN" banner, Team 2 in (0,10)–(7,10). Its 12 flags total 6 of each resource and are
point-symmetric except Team 2's Fuel + Munitions flag at (4,7) (the mirror of Team 1's (7,2) would be (4,8)). It also
has light cover in (0,3), (0,7), (12,5) and (12,7), which Across the Don's spawn labels hide. The arena plays it in its
map rotation; `--map moro-river` plays only it.

## Trois Ponts transcription

`trois-ponts.json` was read from a picture of the board (its layout, `BoardLayout.TroisPonts`, fitted to the
printed grid lines). Its rows are the other way round from the Moro River panels: even rows have 13 hexes
from the left edge, odd rows 12 starting half a hex in. It keeps the shared `At(column, row)` positions (saved games
use them), so even rows are columns 0–12 and odd rows columns 1–12 (138 hexes). Team 1 spawns in (0,0)–(9,0) under the
"TEAM 1 SPAWN" banner, Team 2 in (3,10)–(12,10). Its 12 flags are point-symmetric and total 6 Manpower, 4 Fuel, 4
Munitions and 6 VP, counting each large single icon ((10,4), (2,6) Manpower; (5,5), (8,5) VP) as one (UNVERIFIED);
the starting stockpile is 6/4/4. The terrain is not symmetric. Water: (7,2), (7,3), (7,7), (7,8), (8,10); the three
bridges (8,2), (6,4) and (8,9) are ordinary hexes. Red lines: (9,1) SW and SE (pond), (6,2)–(7,1) and (6,3)–(6,4). No
tank traps. Cover lines were picked out by colour and checked by eye; lines under the spawn banners ((7,1) NE, (4,10) W
and SW) are guesses. The arena plays it in its map rotation; `--map trois-ponts` plays only it.

## Map editor and map files

The viewer has a map editor: *Map editor* under **Play** in a debug build (`dotnet run`), at `/map-editor`, and at
`/?map-editor` anywhere (the published site on the Bunny CDN has no fallback to `index.html`, so only the second works
there). It sets the map's name, its id (which names the file and saved games use; from the name unless set by hand), an
optional description for the setup screen, a theme (forest, winter or desert; not used in play yet), and the starting
Manpower, Fuel and Munitions, and draws the board as the game does: start from a blank board (a short or long first
row, or rows of equal length) or a printed map, pick which way the rows' stagger goes (*First row offset*: the first
row starts half a hex further left, and is the board's row 1; rows of 12 and 13 swap, so a short first row half a hex
in becomes a long one from the edge, each row gaining or losing its end hex), then add or remove hexes and set water, buildings,
bunkers (4 health; Infantry inside add an AP die against units outside) and destroyed buildings, joined into multi-hex buildings, flags (one icon per point of income),
each team's Spawn Area, printed tank traps, ice, light and heavy cover (inside a hex, per side) and red lines (on an
edge, for both hexes). It lists what keeps the map from being playable (a name, both Spawn Areas, at least one flag)
and **Download** writes `<id>.json`; *Open a map file* goes on with one.

A map file (`MapFile`, format `coh-board-game-map`) lists only what is on each hex, by its position on the board
("column,row", as saved games). Put it in `src/CohBoardGame.Model/Content/Maps/` and rebuild: it is built into the
model and joins `Maps.All` (every file in that folder, by file name: the printed maps are files too), so it shows on
the setup screen, saved games on it load, and the arena plays it (with `--map all`). `Maps.AcrossTheDon`, `MoroRiver`
and `TroisPonts` name the printed ones. A board for it is fitted to its hexes (`BoardLayout.Fit`). A file that is not a
playable map, or whose id is taken, is left out (`Maps.FileProblems`), and a test fails on it.
