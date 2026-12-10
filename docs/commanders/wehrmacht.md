# Wehrmacht commanders (core set)

Faction: `Factions.Wehrmacht`. Images: `data/commanders/wehrmacht/`. Code: `Content/Commanders/WehrmachtCommanders.cs`.

## Elite Troops Doctrine — Modelled

Source: `data/commanders/wehrmacht/Elite_Troops_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Elite Troops Doctrine | 1 | 1 | LMG-42: The Grenadiers HE Munitions upgrade in addition now also gives a +1 Range upgrade when purchased. | – | `UpgradeChange` (Grenadiers Munitions HE slot: also +1 Range) |
| 2 | Stormtroopers | 2 | 1 | Stormtroopers: These spawn adjacent to any standard empty building with Slow the first round. Limit one per round. | – | `UnitAccess` Stormtroopers (they spawn only that way: `SpawnOption`) |
| 3 | G43 Rifles | 3 | 2 | Grenadiers, Stormtroopers, and Panzer Grenadiers can gain an AI Damage upgrade for 2 Munitions. One Grenadier spawns with this upgrade for free. | Grenadiers with +1 AI | `ExtraUpgrade` (Grenadiers, Stormtroopers, Panzer Grenadiers: Munitions 2, +1 AI); `FreeUnit` |
| 4 | Veteran Panzer Grenadiers | 4 | 2 | All Panzer Grenadiers gain their XP Defense die upgrade and both of their AP Munitions upgrades for free. One spawns for free. | Panzer Grenadiers | `FreeUpgrade` (Panzer Grenadiers: all); `FreeUnit` |

Units:

- **Stormtroopers** (Infantry, Tier 1): Health 4, range 2, 1 AI + 1 Close Range Firepower. Cost 5 Manpower + 1
  Munitions. Spawn only next to an empty standard building, Slowed, one a round.

## Festung Armor Doctrine — Modelled

Source: `data/commanders/wehrmacht/Festung_Armor_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Festung Armor Doctrine | 1 | 1 | MG Bunker: Grenadiers, Osttruppen, and Panzer Grenadiers may construct MG Bunkers for 2 Munitions. | – | `UnitAccess` MG Bunker |
| 2 | Osttruppen | 3 | 1 | Osttruppen Squads: Two separate squads spawn for each one purchased. One pair spawns for free. | Osttruppen ×2 | `UnitAccess` Osttruppen (a pair); `FreeUnit` ×2 |
| 3 | Pak 43 Emplacement | 1 | 1 | Grenadiers, Osttruppen, and Panzer Grenadiers can construct a Pak 43 Emplacement. | – | `UnitAccess` Pak 43 Emplacement |
| 4 | Tiger Call-In | 5 | 3 | (unit) One spawns for free. | Tiger | `UnitAccess`, `FreeUnit` |

Units:

- **MG Bunker** (Emplacement, built next to wrench Infantry): Health 2, range 2, 1 AI, machine gun (pins), spawns packed
  up. Cost 2 Munitions.
- **Osttruppen** (Infantry, Tier 1): Health 3, range 2, 1 AI, 1 Wrench, Heroic Sacrifice, 1 Speed Die. Cost 4 Manpower
  + 1 Munitions for the pair.
- **Pak 43 Emplacement** (Emplacement, built next to wrench Infantry): Health 3, range 4, 3 AP, spawns packed up. Cost 4
  Manpower (UNVERIFIED: olive circle).
- **Tiger** (Heavy Vehicle, Tier 3): Health 6, range 2, 1 Defense die, 3 AP + 1 AI, turreted. Cost 3 Manpower + 5 Fuel.
  (Shared with Spearhead.)

## Jaeger Infantry Doctrine — Table-only (tier 3)

Source: `data/commanders/wehrmacht/Jaeger_Infantry_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Jaeger Infantry Doctrine | 3 | 1 | Ambush Training: Infantry can upgrade to Camouflage. (3 Munitions) One Grenadier or MG42 spawns with Camouflage for free. | Grenadiers or MG42 Team, with Camouflage | `ExtraUpgrade` (Infantry: Munitions 3, Camouflage); `FreeUnit` |
| 2 | Panzerwerfer Light Barrage | 1 | 1 | At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions to target any 1 hex for 1 HE in the Damage Phase. | – | `Ability` Strike (1 CP + 1 Munitions; 1 hex; 1 HE) |
| 3 | Hull Down | 1 | 1 | Grenadiers, Osttruppen, and Panzer Grenadiers may spend 1 CP to surround an adjacent Vehicle in sandbags, giving the vehicle 2 Defense dice until the vehicle moves. When it moves, the sandbags are destroyed. | – | `TableOnly` |
| 4 | Veteran Ostwinds | 4 | 3 | Ostwinds gain their XP and Muntions upgrades. One spawns for free. | Flakpanzer Ostwind | `FreeUpgrade` (Ostwind: all); `FreeUnit` |

## Mechanized Doctrine — Table-only (tier 3)

Source: `data/commanders/wehrmacht/Mechanized_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Mechanized Doctrine | 1 | 1 | Mechanized Infantry: Grenadiers, and Panzer Grenadiers can upgrade to gain a +1 Speed die. (2 Munitions) | – | `ExtraUpgrade` (Grenadiers, Panzer Grenadiers: Munitions 2, Speed Die) |
| 2 | MG42 Armored Cars | 4 | 2 | All Sd.Kfz. 222s gain their Munitions AI Damage upgrade and may still purchase their Munitions Defense die upgrade. One spawns for free. | SdKfz 222 | `FreeUpgrade` (SdKfz 222: Munitions slot, AI option; Defense still buyable); `FreeUnit` |
| 3 | Smoke Canisters | 2 | 1 | Vehicles may pay 2 Munitions to Smoke their hex at the beginning of the Damage Phase. | – | `TableOnly` (smoke) |
| 4 | Mechanized 222 Surge | 5 | 2 | One Sd.Kfz. 222 and One Panzer Grenadier spawn for free. | SdKfz 222, Panzer Grenadiers | `FreeUnit` ×2 |

## Panzerkorps Doctrine — Table-only (tier 2)

Source: `data/commanders/wehrmacht/Panzer_Korp_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Panzerkorps Doctrine | 3 | 1 | German Industry: The Panzer Korp Building costs 2 less fuel. (Tier 3) One Kubelwagen spawns for free. | Kubelwagen | `PriceChange` (Tier 3 building −2 Fuel); `FreeUnit` |
| 2 | Smoke Canisters | 2 | 1 | Vehicles may pay 2 Munitions to Smoke their hex at the beginning of the Damage Phase. | – | `TableOnly` (smoke) |
| 3 | Armor Blitzkrieg | 1 | 1 | At the start of your Maneuver Phase spend your very first 1 CP and 3 Munitions for all Vehicles to make an immediate free Move as if they were spending a Speed die. | – | `Ability` GroupMove (Vehicles) |
| 4 | Elite Sturmpanzer | 5 | 3 | Sturmpanzers no longer have slow. One spawns for free. | Sturmpanzer Brummbar | `StatChange` (Brummbar −1 Slow); `FreeUnit` |

## Spearhead Doctrine — Modelled

Source: `data/commanders/wehrmacht/Spearhead_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Spearhead Doctrine | 1 | 1 | Recon in Force: Light Vehicles can gain +2 Sight and Spot Camo for 2 Munitions. | – | `ExtraUpgrade` (Light Vehicles: Munitions 2, +2 Sight and Spots Camo) |
| 2 | Incendiary Mortars | 3 | 2 | Mortar XP Flame upgrade now only costs 1 XP. One spawns for free. | Mortar Team | `UpgradeChange` (Mortar Team XP slot −1); `FreeUnit` |
| 3 | Fragmentation Bomb | 1 | 1 | At the start of your Maneuver Phase spend your very first 2 CP and 2 Munitions to target 3 consecutive hexes. In the Damage Phase, each hex takes 2 HE damage. | – | `Ability` Strike (2 CP + 2 Munitions; 3 hexes; 2 HE) |
| 4 | Tiger Call-In | 5 | 3 | (unit) One spawns for free. | Tiger | `UnitAccess`, `FreeUnit` |

## Questions for the owner (Wehrmacht)

1. Pak 43 Emplacement: is the olive "4" its Manpower cost?
2. Osttruppen: is "4 + 1" the price of the pair (the tool) or of each squad?
3. Elite Troops tier 1 "when purchased": does a Grenadier that bought the HE upgrade earlier get the range too (the
   tool: yes)?
4. Stormtroopers: may they also spawn normally in the Spawn Area (the tool: no)?
