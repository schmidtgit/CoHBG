# DAK commanders (core set)

Faction: `Factions.Dak` ("DAK"). Images: `data/commanders/dak/`. Code: `Content/Commanders/DakCommanders.cs`.
The strategy guide predates DAK: these come from the card images alone.

## Armored Airpower Support — Modelled

Source: `data/commanders/dak/Armored_Airpowe_Support.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Armored Airpower Support | 1 | 1 | Salvage Kits: You may spend 2 Munitions in place of 1 Fuel during the Purchase Phase. | – | `Ability` Exchange (2 Munitions → 1 Fuel; Supply Phase) |
| 2 | Panzer Storm | 4 | 2 | When spending a first CP cube on a Vehicle, you can pay 2 Munitions to Move it again for free as if it is spending a Speed die. One StuG D spawns for free. | StuG III D | `Ability` SpeedBoost (Vehicles; 2 Munitions); `FreeUnit` |
| 3 | Stuka JU-87 Anti-Tank Loiter | 1 | 1 | At the start of your Maneuver Phase spend your very first 2 CP and 2 Munitions to target 3 consecutive hexes. In the Damage Phase, each hex takes 2 AP damage. | – | `Ability` Strike (2 CP + 2 Munitions; 3 hexes; 2 AP) |
| 4 | Veteran Panzer IIIs | 4 | 3 | All Panzer IIIs gain their Muntions AI upgrades and a Defense die for free. One spawns for free. | Panzer III | `FreeUpgrade` (Panzer III: both Munitions AI); `StatChange` (Panzer III +1 Defense); `FreeUnit` |

## Armored Warfare Support — Table-only (tier 3)

Source: `data/commanders/dak/Armored_Warfare_Support.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Armored Warfare Support | 1 | 1 | Superior Fire Drills: All Flakvierlings and Panzer III AI Munitions damage upgrades cost 1 less Munitions. | – | `UpgradeChange` (Flakvierling and Panzer III Munitions AI slots −1) |
| 2 | Flammpanzer IIIs | 1 | 3 | Panzer IIIs may spawn as a Flammpanzer III, losing their AP damage to gain a Flame Damage instead. Uses the Panzer III Chassis. | – | `UnitAccess` Flammpanzer III |
| 3 | Battlefield Salvage | 4 | 1 | Whenever you lose a unit, you may choose to gain a resource in place of an XP. One Flammpanzer III spawns for free. | Flammpanzer III | `TableOnly`; `FreeUnit` |
| 4 | Veteran Gunners | 4 | 3 | All 88mm FLAK Guns gain their Muntions Health upgrade, remove Slow, and their AP damage upgrade for free. One spawns for free. | 88mm Flak 36 | `FreeUpgrade` (88mm: all); `FreeUnit` |

Units:

- **Flammpanzer III** (Heavy Vehicle, Tier 3, Panzer III chassis): the Panzer III with Flame instead of AP; its cost and
  upgrades.

## Defensive Warfare — Modelled

Source: `data/commanders/dak/Defensive_Warfare.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Defensive Warfare | 1 | 1 | Panzerpioneer: (unit) May construct MG Bunkers for 2 Munitions. | – | `UnitAccess` Panzerpioneer, MG Bunker |
| 2 | Recon Tractor | 3 | 1 | SdKfz 250 Half-Tracks can gain +2 Sight and Spot Camo for 2 Munitions. (Cannot be purchased with the Mortar Conversion.) One Panzerpioneer spawns for free. | Panzerpioneer | `ExtraUpgrade` (SdKfz 250: Munitions 2, +2 Sight and Spots Camo; not with the mortar upgrade); `FreeUnit` |
| 3 | 105 Howitzer Support | 1 | 3 | Has Firing Arc and Setup like a Weapon Team. | – | `UnitAccess` 105 Howitzer |
| 4 | Prepared Positions | 3 | 3 | At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions for all of your Emplacements and Vehicle Weapon Teams to gain Camouflage and a Defense die this round. One 105 Howitzer spawns for free. | 105 Howitzer | `Ability` RoundBuff (Emplacements and vehicles that set up: Camouflage, +1 Defense; 1 CP + 1 Munitions); `FreeUnit` |

Units:

- **Panzerpioneer** (Infantry, Tier 1): Health 5, range 3, 1 indirect HE, 2 Wrenches. Cost 4 Manpower + 1 Munitions.
- **MG Bunker** (Emplacement, built by the Panzerpioneers; the tool: any wrench Infantry): Health 2, range 2, 1 AI,
  machine gun, spawns packed up. Cost 2 Munitions.
- **105 Howitzer** (Light Vehicle, Tier 3): Health 4, range 5, 3 indirect HE, 1 Speed Die, Slow, sets up like a weapon
  team. Cost 4 Manpower. (Shared by Defensive Warfare, Desert Skorpion, Italian Combined Arms.)

## Desert Skorpion — Table-only (tiers 1 and 3)

Source: `data/commanders/dak/Desert_Skorpion.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Desert Skorpion | 3 | 1 | Guastatori: (unit) When targeting an Emplacement or Infantry in a Building, its AI damage becomes Flame damage, except during Assaults. One spawns for free. | Guastatori | `UnitAccess`, `FreeUnit` (the Guastatori's rule is table-only) |
| 2 | Nebelwerfer Light Barrage | 1 | 1 | At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions to target any 1 hex for 1 HE in the Damage Phase. | – | `Ability` Strike (1 CP + 1 Munitions; 1 hex; 1 HE) |
| 3 | 250/3 Funkpanzerwagen | 4 | 1 | SdKfz 250 Half-Tracks can now Spawn Infantry inside but have no Manpower discount and Slow the first round if not in the Spawn Area. (Not compatible with the Mortar Conversion.) One spawns for free. | SdKfz 250 | `TableOnly`; `FreeUnit` |
| 4 | 105 Howitzer Support | 1 | 3 | (unit) | – | `UnitAccess` 105 Howitzer |

Units:

- **Guastatori** (Infantry, Tier 1): Health 4, range 2, 2 AI, 2 Wrenches. Cost 4 Manpower + 1 Munitions. Rule (table
  only): against an Emplacement or Infantry in a building its AI is Flame, except in Assaults.

## Italian Coastal — Table-only (tiers 1 and 2)

Source: `data/commanders/dak/Italian_Coastal.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Italian Coastal | 1 | 1 | Coastal Wall: All Infantry gain a Defense die when in a hex with a barricade, even when Assaulted. This stacks with barricade cover providing +1 additional Defense die. (This does not apply when Assaulting). | – | `TableOnly` (which defenses are "barricades" is not settled) |
| 2 | Semovente Assault Gun | 1 | 2 | Picks either damage type each attack. | – | `UnitAccess` Semovente (its damage choice is table-only) |
| 3 | Coastal Reserves | 3 | 1 | Panzerjaegers can now purchase a +2 Health upgrade for 3 Munitions. One Panzerjaeger with the +2 Health upgrade spawns for free. | Panzerjaeger with +2 Health | `ExtraUpgrade` (Panzerjaeger: Munitions 3, +2 Health); `FreeUnit` |
| 4 | 210/22 Artillery Emplacement | 3 | 1 | Constructed by Panzerjaegers, Guastatori, and Panzerpioneers. One spawns next to any of these Infantry for free. | 210/22 | `UnitAccess`, `FreeUnit` |

Units:

- **Semovente Assault Gun** (Heavy Vehicle, Tier 2): Health 2, range 3, 2 fixed AP, or 2 fixed HE (picked each attack;
  the tool gives the AP dice, the player swaps them by hand). Cost 2 Manpower + 3 Fuel.
- **210/22 Artillery Emplacement** (Emplacement, built next to wrench Infantry): Health 4, range 6, 3 indirect HE,
  spawns packed up. Cost 5 Manpower.

## Italian Combined Armor — Table-only (tiers 2 and 3)

Source: `data/commanders/dak/Italian_Combined_Armor.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Italian Combined Armor | 1 | 1 | Transfer Depots: Pay 1 Fuel for Vehicles to cost 1 less Manpower this Supply Phase. | – | `Ability` PurchaseDiscount (Vehicles −1 Manpower this Supply Phase; 1 Fuel) |
| 2 | Kradschützen Call-In | 3 | 1 | When moving at 2 Health, it may lose 1 Health to place 1 Infantry on the hex it is leaving with Heroic Sacrifice. It spots, but cannot spend CP or fire. One spawns for free. | Kradschützen | `UnitAccess`, `FreeUnit` (the drop is table-only) |
| 3 | Semovente Assault Gun | 1 | 2 | Picks either damage type each attack. | – | `UnitAccess` Semovente |
| 4 | Camouflage Netting | 5 | 2 | All Semovente gain Camouflage for free. One Kradschützen and Semovente spawn for free. | Kradschützen, Semovente | `StatChange` (Semovente: Camouflage); `FreeUnit` ×2 |

Units:

- **Kradschützen** (Light Vehicle, Tier 1): Health 2, range 2, 1 AI, Capture, 2 Speed Dice. Cost 2 Manpower + 1 Fuel.
  Its dropped infantry (Health 1, no tray, Heroic Sacrifice, spots, no CP or fire) is placed by hand.

## Italian Combined Arms — Table-only (tiers 1 and 2)

Source: `data/commanders/dak/Italian_Combined_Arms.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Italian Combined Arms | 1 | 1 | Kradschützen: (unit, as above) | – | `UnitAccess` Kradschützen |
| 2 | Bersaglieri Squad | 3 | 1 | When spending a first CP cube, it may Move for free as if it is spending a Speed die if it is leaving a Transport or Spawn area. One spawns for free. | Bersaglieri | `UnitAccess`, `FreeUnit` (the free move is table-only) |
| 3 | Breda and Bolster | 1 | 1 | Bersaglieri can pay 4 Munitions to gain 2 Health and a Sight die. | – | `ExtraUpgrade` (Bersaglieri: Munitions 4, +2 Health, +1 Sight) |
| 4 | 105 Howitzer Support | 4 | 3 | One Bersaglieri spawns with the Breda and Bolster upgrade for free. | Bersaglieri with Breda and Bolster | `UnitAccess` 105 Howitzer; `FreeUnit` |

Units:

- **Bersaglieri Squad** (Infantry, Tier 1): Health 3, range 3, 2 AI, 1 Defense die. Cost 4 Manpower + 1 Munitions.

## Italian Field Engineers — Table-only (tiers 1 and 3)

Source: `data/commanders/dak/Italian_FIeld_Engineers.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Italian Field Engineers | 1 | 1 | Guastatori: (unit, as above) | – | `UnitAccess` Guastatori |
| 2 | Hold the Line | 3 | 1 | Infantry gain +2 Defense dice when within 1 hex of an ally Controlled Point, including when Assaulted or Assaulting. (Does not apply in buildings, or stack with other cover.) One Guastatori spawns for free. | Guastatori | `SituationalDefense` (Infantry within 1 hex of an own point, +2); `FreeUnit` |
| 3 | Smoke and Cover | 1 | 1 | All Guastatori gain a Defense die, and during the Damage Phase after they are the target of a Machine Gun Pin they can choose to Smoke their hex instead of attacking. (Breaks pin if smoke blocks MG line of sight) | – | `StatChange` (Guastatori +1 Defense); `TableOnly` (smoke) |
| 4 | Counter Offensive | 5 | 3 | Command Tigers gain their +2 Sight Spots Camo upgrade for free. Whenever you do not have a Command Tiger in play, one Spawns for free during the purchase step. | Command Tiger (again whenever none is in play) | `FreeUpgrade` (Command Tiger Munitions slot); `FreeUnit` (recurring) |

## Questions for the owner (DAK)

1. Panzerpioneer: is its HE die indirect? May only Panzerpioneers build the MG Bunker (the tool: any wrench Infantry)?
2. Coastal Wall: which defenses are "barricades" (sandbags, tank traps, barbed wire)?
3. 105 Howitzer: Light Vehicle (yellow heart) with a Speed Die and Slow, as read?
4. Veteran Gunners: "remove Slow" is part of the 88's Munitions upgrade already; anything more?
5. Flammpanzer III: one Flame die in place of its one AP die (the tool)?
