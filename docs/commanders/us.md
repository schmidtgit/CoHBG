# US Forces commanders (core set)

Faction: `Factions.Us` ("US Forces"). Images: `data/commanders/us/`. Code: `Content/Commanders/UsCommanders.cs`.

## Airborne Company — Modelled

Source: `data/commanders/us/Airborne_Company.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Airborne Company | 2 | 1 | Paratroopers: Spawn a Riflemen squad on any visible non-building hex, but it has Double Slow the first round. Limit one Paratrooper per round. (5 Manpower + 1 Munitions) | – | `SpawnOption` (Riflemen: any visible non-building hex, 5 Manpower + 1 Munitions, Double Slow, 1 a round) |
| 2 | Raid Point | 4 | 1 | When spending a first CP cube on an Infantry, you can pay 1 Munitions to Move it again for free as if it is spending a Speed die. One Paratrooper spawns for free, counts towards one limit. | Riflemen, always as a Paratrooper | `Ability` SpeedBoost (Infantry; 1 Munitions; when it is first activated); `FreeUnit` (a drop) |
| 3 | Paradrop Equipment | 2 | 2 | Spawn a weapon team on any visible non-building hex, but it has Double Slow the first round. Limit one Paradrop per round. (1 Manpower + 5 Munitions) | – | `SpawnOption` (weapon teams: any visible non-building hex, 1 Manpower + 5 Munitions, Double Slow, 1 a round) |
| 4 | P-47 Anti-Tank Rocket Strike | 3 | 1 | At the start of your Maneuver Phase spend your very first 2 CP and 2 Munitions to target 3 consecutive hexes. In the Damage Phase, each hex takes 2 AP damage. One Paratrooper spawns for free, counts towards one limit. | Riflemen (Paratrooper) | `Ability` Strike (2 CP + 2 Munitions; 3 hexes in a line; 2 AP each); `FreeUnit` |

## Armor Company — Table-only (tier 2)

Source: `data/commanders/us/Armor_Company.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Armor Company | 3 | 1 | Riflemen may spawn as Assault Engineers with no base AI damage. Track with Green Veteran die side. One spawns for free. | Assault Engineers | `UnitAccess`, `FreeUnit` |
| 2 | Defensive Smoke | 2 | 1 | Vehicles may pay 2 Munitions to deploy Smoke onto their hex at the beginning of the Damage Phase. | – | `TableOnly` (smoke is not in the rules engine) |
| 3 | Armor Tactician | 1 | 1 | Infantry gain +2 Defense dice when adjacent to Heavy Vehicles, including during Assaults if the assaulted hex is adjacent. (Does not apply in buildings, or stack with other cover.) | – | `SituationalDefense` (Infantry next to an own Heavy Vehicle, +2, not in buildings, not stacking with cover) |
| 4 | Sherman Easy Eight | 4 | 3 | Uses the Sherman Chassis. One spawns for free. | Sherman Easy Eight | `UnitAccess`, `FreeUnit` |

Units:

- **Assault Engineers** (Infantry, Tier 1): Riflemen without their AI die: Health 4, range 2, 2 Close Range
  Firepower, 2 Wrenches; the Riflemen's cost and upgrades.
- **Sherman Easy Eight** (Heavy Vehicle, Tier 3, Sherman chassis): Health 4, range 3, 2 AP + 3 AI, all turreted. Cost 3 Manpower + 4 Fuel.

## Mechanized Company — Table-only (tier 3)

Source: `data/commanders/us/Mechanized_Company.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Mechanized Company | 1 | 1 | .50 cal Jeeps: The Jeep Munitions AI damage costs 1 less Munitions. | – | `UpgradeChange` (Willys Jeep Munitions slot −1) |
| 2 | Veteran Greyhounds | 4 | 2 | All Greyhounds gain their Defense upgrade. One spawns for free. | M8 Greyhound | `FreeUpgrade` (Greyhound XP Defense); `FreeUnit` |
| 3 | Defensive Smoke | 2 | 1 | Vehicles may pay 2 Munitions to deploy Smoke onto their hex at the beginning of the Damage Phase. | – | `TableOnly` (smoke) |
| 4 | Veteran Wolverines | 4 | 3 | All Wolverines gain their XP and Munitions upgrades. One spawns for free. | M10 Wolverine | `FreeUpgrade` (Wolverine: all); `FreeUnit` |

## Mobile Support Company — Modelled

Source: `data/commanders/us/Mobile_Support_Company.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Mobile Support Company | 3 | 1 | US Breakthrough: Pay 1 Fuel for Infantry to cost 1 less Manpower this Supply Phase. One Weapon Team Infantry spawns for free. | a weapon team | `Ability` PurchaseDiscount (Infantry −1 Manpower this Supply Phase; 1 Fuel); `FreeUnit` |
| 2 | Combat Group Advance | 1 | 1 | At the start of your Maneuver Phase spend your very first 1 CP and 3 Munitions for all Infantry to make an immediate free Move as if they were spending a Speed die. | – | `Ability` GroupMove (Infantry) |
| 3 | Elite M1 57mm Crew | 4 | 2 | All Anti-Tank Guns gain a +1 Health upgrade and a Speed die upgrade. One spawns for free. | M1 57mm AT Gun | `StatChange` (M1 57mm AT Gun: +1 Health, +1 Speed Die); `FreeUnit` |
| 4 | Priest Call-In | 1 | 3 | (unit) | – | `UnitAccess` Priest |

Units:

- **Priest** (Heavy Vehicle, Tier 3): Health 2, range 4, 2 fixed indirect HE. Cost 1 Manpower + 3 Fuel. Indirect (fires over buildings) but
  turretless: only into its Firing Arc. No minimum range. Shared by Mobile Support, Ranger and Recon Support.

## Ranger Company — Modelled

Source: `data/commanders/us/Ranger_Company.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Ranger Company | 1 | 1 | Ranger Endurance Training: Riflemen may spend 4 CP per round and their Munitions upgrade costs 1 less Munitions. | – | `StatChange` (Riflemen +1 CP limit); `UpgradeChange` (Riflemen Munitions slot −1) |
| 2 | Defensive Stance | 1 | 1 | Riflemen may spend 1 CP to drop to the ground, gaining Heavy Cover this round even if Assaulted. The unit cannot spend CP, Move or Retreat this round. (Cannot be used in a building.) | – | `Ability` Prone (Riflemen; 1 CP) |
| 3 | Priest Call-In | 4 | 3 | (unit) One spawns for free. | Priest | `UnitAccess`, `FreeUnit` |
| 4 | West Point Reserves | 4 | 3 | Majors gain their XP and Munitions upgrades. Whenever you do not have a Major in play, one Spawns for free during the purchase step. | Major (again whenever none is in play) | `FreeUpgrade` (Major: all); `FreeUnit` (recurring) |

## Recon Support Company — Table-only (tier 4)

Source: `data/commanders/us/Recon_Support_Company.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Recon Support Company | 1 | 1 | M1919A6 LMG: The Riflemen AI Munitions upgrade in addition now also gives a +1 Range upgrade when purchased. | – | `UpgradeChange` (Riflemen Munitions slot, AI option: also +1 Range) |
| 2 | Recon Sweep | 1 | 1 | At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions to place an EYE die on any hex. That hex, and all adjacent hexes, are visible to your team this round. Spots Camo. | – | `Ability` Recon (1 CP + 1 Munitions) |
| 3 | Priest Call-In | 4 | 3 | (unit) One spawns for free. | Priest | `UnitAccess`, `FreeUnit` |
| 4 | Airdropped Group | 5 | 2 | Spawn any 2 weapon teams on any visible non-building adjacent hexes, they have Double Slow the first round. Limit one per round. One Group spawns for free, counts towards one limit. (3 Manpower + 6 Munitions) | two weapon teams | `TableOnly` (two units in one drop); `FreeUnit` ×2 (weapon teams) |

## Owner's answers

All questions answered on 2026-12-10: the guesses stand, except: a free Paratrooper (Raid Point, P-47) is always a
Paratrooper, wherever it is placed (Double Slow, and it uses up that round's drop); the Priest's HE is indirect but
turretless (it fires only into its Firing Arc).
