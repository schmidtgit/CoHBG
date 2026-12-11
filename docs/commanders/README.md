# Commander cards

Transcriptions of the core-set commander cards, one file per faction, made from the card images in
`data/commanders/<team>/` (and the strategy-guide notes in the same folders). They are rough: the owner fixes details
by hand. The owner answered every question on 2026-12-10; the answers are folded in (and in docs/RULES.md).

| Faction file | Image folder | Faction in `Content/Library.cs` |
|---|---|---|
| [okw.md](okw.md) | `data/commanders/okw/` | `Factions.Okw` ("OKW") |
| [us.md](us.md) | `data/commanders/us/` | `Factions.Us` ("US Forces") |
| [british.md](british.md) | `data/commanders/british/` | `Factions.British` |
| [soviet.md](soviet.md) | `data/commanders/soviet/` | `Factions.Soviet` |
| [wehrmacht.md](wehrmacht.md) | `data/commanders/wehrmacht/` | `Factions.Wehrmacht` |
| [dak.md](dak.md) | `data/commanders/dak/` | `Factions.Dak` ("DAK") |

Every folder matched a faction. The two universal commanders (Chris's Infantry Doctrine, Elite Vehicle Doctrine) have
no card image; they stay as the owner described them (RULES.md CMD-6 to CMD-13), and are shuffled into every
faction's deck.

## How to read a card

- Four tiers, left to right. The gold medal is the XP cost. "Requires (and Spawns at) Tier N (Building)" is the Tier
  Building needed to unlock it; units printed under such a tier are bought from (and spawn at) that building.
- Unit stats printed on a tier: heart = Health (green Infantry, yellow Light Vehicle, red Heavy Vehicle, purple
  Emplacement), crosshair = range (grey crosshairs = minimum range), soldier = AI, tank = AP, burst = HE, flame =
  Flame; an arrow over a die = turreted (curved) or fixed (straight); arc over HE = indirect. Cost circles: olive =
  Manpower, green = Fuel, red = Munitions.
- A red "no" square next to a unit's dice = it spawns packed up (No Fire), like a Weapon Team.
- "One spawns for free" = the tier's free unit, placed like a purchase but for nothing.
- The tier 4 corner icon "2 → 1" is the XP trade every complete commander has (CMD-2).

## Effect types

Each tier is a list of typed effects (`Content/Commanders/CommanderEffects.cs`). A tier is **Modelled** when the rules
engine enforces all of it, **Table-only** when some part is only shown: the tool applies what it can (units in the buy
menu, free units, stat changes) and the player applies the rest with *Adjust (sandbox)* (CMD-3).

| Effect | What it does | Example |
|---|---|---|
| `UnitAccess` | units the team may buy once the tier is unlocked | Puma Call-In |
| `FreeUnit` | a unit to place for free (from a list or a kind; optionally with upgrades; optionally again whenever none is in play) | "One spawns for free" |
| `StatChange` | a lasting change to the team's units of a kind: Health, Defense, Speed, Slow, sight, CP limit, traits | "All AT Guns gain Camouflage" |
| `FreeUpgrade` | printed upgrades the team's units of a kind get for free (optionally still buying the other option) | "All Greyhounds gain their Defense upgrade" |
| `ExtraUpgrade` | a new upgrade the team's units of a kind may buy | "Infantry can upgrade to Camouflage" |
| `UpgradeChange` | a printed upgrade costs less, or gives more | "The Jeep Munitions AI damage costs 1 less" |
| `PriceChange` | units or a Tier Building cost less | "Panthers cost 1 less Manpower and Fuel" |
| `SituationalDefense` | extra Defense dice for the team's units of a kind in a situation (in cover, next to a heavy vehicle, near an own point, assaulting) | Hold the Line |
| `Production` | a toggle: a unit on an own resource point takes No Fire to raise its income by 1 | Assault Tactics |
| `SpawnOption` | the team's units of a kind may also spawn elsewhere (any visible hex, next to a building), at a price, Slowed, a limit per round | Paratroopers |
| `Ability` | a paid ability (a group move's Speed Dice are gone at the end of the turn; strikes hit both sides, owner): a cost (CP, Munitions, Fuel, Health), when it may be used, and one of: Heal, SpeedBoost, GroupMove, Strike, Recon, RoundBuff, Prone, Exchange, PurchaseDiscount, Smoke (at the beginning of the Damage Phase, RULES SMK-2) | Recon Sweep |
| `Special` | a named rule with its own code (Elite Vehicle, Panther Advance) | Elite Vehicle Doctrine |
| `TableOnly` | text the tool only shows (ramming, a choice the Damage Phase has no window for, ...) | Advanced Emplacements tier 1 |
