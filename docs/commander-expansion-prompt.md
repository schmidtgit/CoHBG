# Prompt: scale the commanders from 2 to the full card set

Copy everything below the line into a new agent session started in `/home/schmidt/Projects/CohBoardGame`.
Before you start it, fill in `<IMAGES_ROOT>` (default: the repository root).

---

You are working on CohBoardGame, a C# model of the Company of Heroes Board Game (2nd edition). It has:

- a rules engine: `src/CohBoardGame.Model`
- a Blazor WebAssembly table companion: `src/CohBoardGame.Viewer`
- a heuristic AI with tuned weights: `src/CohBoardGame.Ai`
- a console runner for self-play, training and stats: `src/CohBoardGame.Arena`
- tests: `tests/`

Read `CLAUDE.md` and `docs/RULES.md` §8 ("Commanders and expansions") first. Follow them throughout.

## The task

Today the tool models only two universal commanders (Chris's Infantry Doctrine, Elite Vehicle Doctrine). Prepare it
for every commander of every faction, and for the real draft rule:

- Each player draws 3 random commanders from their faction's deck and may pick ONE of them at any time. They cannot
  switch later.
- Tournament play: draw 4, and each player bans 1 of the opponent's.

Commanders can unlock units the faction normally can't buy, and some add special rules.

The main goal is that **adding a commander is mostly data entry**. The rules engine and the AI should handle new
commanders without new code or new AI weights for each one. Training must stay workable.

## Inputs: card images

Images of the commander cards and their unique units are in `<IMAGES_ROOT>`:

- `commanders/<team>/`: commander cards, one or more images per commander
- `units/<team>/` **or** `<team>/units/`: unit cards for units that only a commander unlocks. Check both layouts.

`<team>` is a faction folder: US, Wehrmacht, Soviet, British, OKW, DAK, or a folder for the universal commanders.
Match folder names to `Factions` in `Content/Library.cs`, ignoring case and spelling variants. List any folder you
can't match.

Transcription rules:

- **Rough is fine.** The owner fixes details by hand. Don't spend long zooming in to verify every number.
- **Never invent.** Mark every guess `UNVERIFIED` in code and in RULES.md, and add it to the owner's question list.
- **Record the source.** For each commander and unit, record the image path it came from.
- **Use the printed tier names.** The two existing commanders use descriptive labels because their names weren't
  known. If the images show the printed names, replace those labels.
- **Command Panther:** if `units/` has its card, replace the stats currently copied from the OKW Panther and remove its
  UNVERIFIED note.

Before you change any code, write `docs/commanders/<team>.md`. For each commander list:

- name and faction
- each tier: number, printed name, XP cost, Tier Building needed, full text, free unit if any
- the units it unlocks, with their full stats and upgrades
- the effect type you plan to give each tier (step 1 below)

Your list of questions for the owner starts here.

## Current code to build on

- `Content/Commanders.cs`: `Commander`, `CommanderTier`, `FreeUnitKind`, the two universal commanders, the Command
  Panther
- `State/CommanderState.cs`
- `Rules/CommanderRules.cs`
- `Units/CommanderBonus.cs`
- Hooks in `CommandPoints`, `Combat.PoolAgainst`, `Attacks.CanFire`, `Game.Income`, `Purchasing.Spawn`, `Upgrades`
- Actions in `Log/GameAction.cs`: `chooseCommander`, `unlockCommanderTier`, `spawnCommanderUnit`,
  `toggleProduction`, `eliteVehicle`, `commanderHeal`, `pantherAdvance`, `tradeExperience`
- AI:
  - `PurchasePlanner.Commanders.cs`. `TierValue` has a hand-written `switch` for each commander and each tier, and
    `PickCommander` chooses only between the two universal commanders. This is what doesn't scale.
  - `ManeuverPlanner.CommanderSteps`
  - the Evaluator's "production" term
  - the commander weights in `AiWeights`. `InfantryDoctrine` and `EliteDoctrine` are tied to one commander each.
- Viewer:
  - `Board/BoardSession.Commanders.cs`
  - the Commanders card in `BoardView`
  - `CommanderViewerTests`
- Arena:
  - `BehaviourStats` commander lines
  - `HumanPlay`, which has no commander commands yet

## Steps

### 1. Commanders built from effect types (Model)

Change `CommanderTier` so each tier is a list of typed **effects** instead of commander-specific code. Start with
these types. Add a type only when two or more cards need it.

- **Team stat change**, for a unit type or filter: CP limit, Defense dice in cover, range, Speed Dice, sight,
  cheaper units. Reuse `UpgradeEffect` and the stat pipeline where you can.
- **Unit access:** unlocks `UnitProfile`s. Generalize `CommanderRules.UnitsFor` and `UnitsTier`.
- **Free unit when the tier unlocks:** the existing `FreeUnitKind`, extended as the cards need.
- **Paid ability:** a cost plus what it does, such as heal, repair, an off-map strike, smoke, recon, mines or
  reinforce. Note when it can be used: the Supply Phase, a unit activation, or at any time. CMD-3 says damage
  abilities need no vision, give no XP, and don't trigger non-building cover or Frontal Armor.
- **Unit action or toggle:** for example No Fire production.
- **Economy change:** income or trades.
- **Special rule:** custom code, behind a named hook, only when nothing above fits.

Give every tier a **support level**:

- **Modelled:** the rules engine enforces it.
- **Table-only:** the tool shows the card text, and the player applies it with Adjust (sandbox). CMD-3 already
  describes this.

Enter every commander from the images. Make a tier Modelled when it uses only the generic effect types. Otherwise
leave it Table-only and list it in the report.

Rebuild the two universal commanders on this design. Their behaviour must not change: the existing `CommanderTests`,
`CommanderAiTests` and `CommanderViewerTests` must pass without edits, unless a test only checks internals.

### 2. Decks, the draw and banning (Model)

- Each faction has a commander deck. Keep each team's **hand** in `GameState`: 3 cards, or 4 in tournament mode, plus
  the ban.
- New logged `GameAction`s with new JSON names. Never rename existing ones.
  - Set the hand: human players type in the cards they drew from the physical deck.
  - Draw a hand: the tool draws for a computer player. Put the drawn cards in the action, so a replay doesn't depend
    on the random generator.
  - Ban a card (tournament mode).
- `chooseCommander`:
  - When a team has a hand, it must pick from it.
  - With no hand, it works as it does today, so old saved games and free boards keep working.
  - The sandbox can always override.
- The AI must not see the opponent's hand before the pick, unless the owner says hands are open.

### 3. Commander units (Model, Viewer)

- Add each unique unit as a `UnitProfile` in `Content`, with the stats from the images.
- When the commander's tier unlocks it, it appears in the buy menu, like the Command Panther does now.
- Unit special rules follow the same Modelled / Table-only split.

### 4. AI

- Replace `TierValue`'s switch on each commander with valuation by effect type:
  - Stat changes: through the existing `UpgradeGain` on the units on the board and the units the faction can still
    buy.
  - Unit access: through `UnitValues` against the current roster.
  - Free units: through `FreeUnitWorth`.
  - Paid abilities: per resource spent, like upgrades.
  - Toggles and economy changes: like production now.
- **AI weights are per effect type, never per commander.** Fold `InfantryDoctrine` and `EliteDoctrine` into generic
  weights. The trained weights files in `all-factions/weights/*.json` already contain the commander weights, so check
  that `AiWeights.FromJson` still loads them: removed weights are ignored, new ones fall back to their defaults.
- `PickCommander` picks the best card in the team's hand. In tournament mode, the ban removes the opponent's card the
  AI rates highest for that opponent.
- Computer players are only dealt fully Modelled commanders. If a hand typed in by a human gives the computer a
  Table-only tier, the AI values that tier at 0.
- Keep the existing ability use (production, heal and repair, Elite Vehicle, Panther Advance, XP trades). Make it
  driven by effect type where that is natural.
- New paid abilities need planner support. Give each paid-ability effect type one generic way to pick its target and
  timing, not one per commander.

### 5. Training and the arena

- In every arena and training game, draw hands for both sides. In matches against a computer, the hands are drawn the
  same way.
- **Training:** draw the hands from the game seed (`Program.cs`, the training seeds), so the candidate and the
  current best weights face the same hands, as they face the same dice now.
- **Stats per commander:** times drawn, times picked when drawn, win rate when picked, tiers unlocked, abilities used.
  Add these to `stats` and the play summary.
- **Options:**
  - `--commander <name>`: forces a commander for one or both sides, to test a new one.
  - `--tournament`: draw 4 and ban.
- **`HumanPlay`:** add commands for picking from the hand and for the commander actions.

### 6. Viewer

- The Commanders card shows:
  - the team's hand, with a way to enter the cards drawn from the physical deck, and the ban in tournament mode
  - every tier's text
  - Table-only tiers marked as such, with a pointer to Adjust (sandbox)
- Buy menu: commander units appear once unlocked.
- It must still work at 375px phone width.
- Don't copy the card images into the viewer or ship them, unless the owner says to (the viewer is hosted
  statically).

### 7. Rules and docs

- Update RULES.md:
  - CMD-1: drawing, banning and the hand
  - CMD-3: the Modelled / Table-only split
  - CMD-5: generalized
- Add one entry for each commander, with its status and code references, like CMD-6 to CMD-13 now.
- Add every UNVERIFIED item to "Open questions".

## Constraints

- Work in a git worktree on a new branch `commanders-at-scale`. Commit there. Don't merge into main and don't push.
  The main checkout has uncommitted changes (weights files, RULES.md, README): don't touch them.
- Every change is a logged `GameAction` with a stable JSON name. The viewer never mutates `Game` or `GameState`
  directly.
- Old saved games, AI game logs and weights files must still load.
- AI code depends only on the model.
- If in doubt about a rule, let the player resolve it: a pending choice or Table-only, never a silent guess.

## Done when

- `dotnet test` passes: Model, AI and Viewer. New xunit tests cover:
  - effect types
  - the draw, ban and hand rules
  - picking from a hand
  - at least one new Modelled commander per faction that has one
  - its unique unit, if it has one

  There are new bUnit tests for entering a hand and for a Table-only tier.
- `dotnet run --project src/CohBoardGame.Arena -c Release -- play --games 4` runs with no crashes, refused actions or
  replay mismatches. Every faction is dealt hands and picks commanders. The per-commander stats show several different
  commanders being picked.
- A short training smoke run works with drawn hands, for example `train --generations 3`. Don't start a long training
  run: the owner starts it.

## Report back

- Branch and commits.
- Each faction's commanders: Modelled, partly Modelled or Table-only, and why.
- The new effect types, and the AI weights added and removed.
- The arena per-commander stats.
- The owner's questions, including at least:
  - Are the universal commanders shuffled into every faction's deck?
  - Are hands secret until the pick?
  - Is tournament mode (draw 4, ban 1) needed?
  - Should the card images be shown in the viewer?
  - Every UNVERIFIED number from the images.
