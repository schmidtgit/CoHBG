# Soviet commanders (core set)

Faction: `Factions.Soviet`. Images: `data/commanders/soviet/`. Code: `Content/Commanders/SovietCommanders.cs`.

## Armored Assault Tactics — Table-only (tier 3)

Source: `data/commanders/soviet/Armored_Assault_Tactics.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Armored Assault Tactics | 1 | 1 | Recon Mode: When spending a first CP cube on a Vehicle, you can pay 2 Munitions to Move it again for free as if it is spending a Speed die. | – | `Ability` SpeedBoost (Vehicles; 2 Munitions) |
| 2 | T-70 Infantry Tank | 4 | 2 | All T-70s tanks gain a Defense die upgrade. One spawns for free. | T-70 | `StatChange` (T-70 +1 Defense); `FreeUnit` |
| 3 | Smoke Ambush | 2 | 1 | Vehicles may pay 2 Munitions to deploy Smoke onto their hex at the beginning of the Damage Phase. | – | `TableOnly` (smoke) |
| 4 | T-80 Two Man Turret | 4 | 2 | All T-70s tanks gain a +1 Health upgrade and an AI Damage upgrade. One spawns for free. | T-70 | `StatChange` (T-70 +1 Health, +1 AI); `FreeUnit` |

## Assault Tactics — Table-only (tier 4)

Source: `data/commanders/soviet/Assault_Tactics.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Assault Tactics | 1 | 1 | For 1 CP Scout Cars can toggle 'No Fire' mode during the Maneuver Phase to generate +1 of a Capture Point resource hex that it is on during the collection step of the Supply Phase. | – | `Production` (M3A1 Scout Car) |
| 2 | Supply Recon | 3 | 1 | Scout Cars may be purchased for 3 Munitions. One Spawns for free. | M3A1 Scout Car | `UnitAccess` Scout Car (3 Munitions); `FreeUnit` |
| 3 | T-34 Wave | 4 | 3 | All T-34s gain their Munitions AI upgrade and a Speed die for free. One spawns for free. | T-34 | `FreeUpgrade` (T-34 Munitions AI); `StatChange` (T-34 +1 Speed Die); `FreeUnit` |
| 4 | Ramming Maneuver | 1 | 1 | Assaulting T-34s deal 2 AP damage to any enemy on the Assaulted hex during the Damage Phase. Assaulting T-34s may pick a different target with their AP turret damage. | – | `TableOnly` |

Units:

- **M3A1 Scout Car (3 Munitions)** (Light Vehicle, Tier 1): the Scout Car bought for 3 Munitions instead of its price;
  shares the Scout Car's limit.

## Conscript Support Tactics — Table-only (tier 3)

Source: `data/commanders/soviet/Conscript_Support_Tactics.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Conscript Support Tactics | 3 | 1 | Conscripts now spawn with their 2 extra squad member Munitions Upgrades. One spawns for free. | Conscripts | `FreeUpgrade` (Conscripts: both Munitions Health upgrades, only those spawned from now on); `FreeUnit` |
| 2 | Hit The Dirt | 1 | 1 | Conscripts may spend 1 CP to drop to the ground, gaining Heavy Cover this round even if Assaulted. The unit cannot spend CP, Move or Retreat this round. (Cannot be used in a building.) | – | `Ability` Prone (Conscripts; 1 CP) |
| 3 | Rapid Conscription | 2 | 1 | At the start of your Maneuver Phase spend your very first 2 CP and 1 Munitions. This round for each damage dealt to your Infantry units gain 1 Manpower. | – | `TableOnly` |
| 4 | T-34-85 Medium Tank | 4 | 3 | Uses the T34 Chassis. One spawns for free. | T-34-85 | `UnitAccess`, `FreeUnit` |

Units:

- **T-34-85** (Heavy Vehicle, Tier 3, T-34 chassis): Health 4, range 3, 2 AI + 3 AP, turreted (UNVERIFIED). Cost 3
  Manpower + 4 Fuel.

## Elite Artillery Tactics — Modelled

Source: `data/commanders/soviet/Elite_Artillery_Tactics.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Elite Artillery Tactics | 1 | 1 | At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions to place an EYE die on any hex. That hex, and all adjacent hexes, are visible to your team this round. Spots Camo. | – | `Ability` Recon (1 CP + 1 Munitions) |
| 2 | Veteran Mortars | 3 | 1 | Mortar Teams HE damage Munitions upgrade now costs 2 less Munitions. One Mortar Spawns for free. | Mortar Team | `UpgradeChange` (Mortar Team Munitions slot −2); `FreeUnit` |
| 3 | T-34 Wave | 2 | 3 | All T-34s gain their Munitions AI upgrade and a Speed die for free. | – | `FreeUpgrade` (T-34 Munitions AI); `StatChange` (T-34 +1 Speed Die) |
| 4 | Wave and Shell | 5 | 3 | One Mortar and one T-34 spawns for free. | Mortar Team, T-34 | `FreeUnit` ×2 |

## NKVD Disruption Tactics — Table-only (tier 2)

Source: `data/commanders/soviet/NKVD_Disruption_Tactics.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | NKVD Disruption Tactics | 3 | 1 | Two Conscript squads can Spawn for 5 Munitions. One Conscript spawns for free. | Conscripts | `UnitAccess` Conscript pair (5 Munitions); `FreeUnit` |
| 2 | Forward HQ | 2 | 1 | Conscripts can convert an adjacent empty standard building to an emplacement. Infantry can Spawn adjacent to it with Slow the first round. (Limit 1 at a time.) (2 Manpower; Health 3, Reinforce, Retreat Point) | – | `TableOnly` (turning a building into an emplacement) |
| 3 | IL-2 Anti-Tank Strike | 1 | 1 | At the start of your Maneuver Phase spend your very first 2 CP and 2 Munitions to target 3 consecutive hexes. In the Damage Phase, each hex takes 2 AP damage. | – | `Ability` Strike (2 CP + 2 Munitions; 3 hexes; 2 AP) |
| 4 | Veteran SU-85s | 4 | 3 | All SU-85s gain their XP and Munitions upgrades, and no longer have slow. One spawns for free. | SU-85 | `FreeUpgrade` (SU-85: XP +1 AP, Munitions Sight); `StatChange` (SU-85 −1 Slow); `FreeUnit` |

Units:

- **Conscripts (NKVD pair)** (Infantry, Tier 1): two Conscript squads for 5 Munitions (the second is placed like a free
  unit).

## Soviet Ranged Tactics — Modelled

Source: `data/commanders/soviet/Ranged_Tactics.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Soviet Ranged Tactics | 1 | 1 | Sniper Munitions upgrade choice of AI or AP damage now cost 2 less Munitions. | – | `UpgradeChange` (Sniper Squad Munitions slot −2) |
| 2 | DShK 38 HMG | 3 | 1 | (unit) One spawns for free. | DShK 38 HMG | `UnitAccess`, `FreeUnit` |
| 3 | Anti-Tank Ambush Tactics | 4 | 2 | All Anti-Tank Guns gain Camouflage. One spawns for free. | 76mm AT Gun | `StatChange` (76mm AT Gun: Camouflage); `FreeUnit` |
| 4 | Veteran SU76 Assault Guns | 2 | 3 | All SU76s gain their XP Speed die and Munition Health upgrades. | – | `FreeUpgrade` (SU-76: all) |

Units:

- **DShK 38 HMG** (Infantry weapon team, Tier 1): Health 4, range 3, Sight 3, 2 AI, machine gun (pins), cannot set up
  in transports, spawns packed up. Cost 4 Manpower + 1 Munitions.

## Questions for the owner (Soviet)

1. T-34-85 dice (2 AI + 3 AP?).
2. Veteran SU-85s: the XP upgrade is "+1 AP or remove Slow"; the tool gives the AP die (Slow goes anyway). Right?
3. Conscript Support tier 1: only Conscripts spawned after the unlock get the Health upgrades (the tool)?
4. Assault Tactics production: same rules as the Infantry Doctrine's (1 CP each way, on an own resource point)?
