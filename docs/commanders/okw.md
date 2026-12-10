# OKW commanders (core set)

Faction: `Factions.Okw` ("OKW"). Images: `data/commanders/okw/`. Code: `Content/Commanders/OkwCommanders.cs`.
Building column: the Tier Building a tier needs ("Requires and Spawns at Tier N"); 1 = none.

## Breakthrough Doctrine — Modelled

Source: `data/commanders/okw/Breakthrough_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Breakthrough Doctrine | 1 | 1 | They will not die old: Pay 3 Munitions to upgrade an Infantry with Heroic Sacrifice. All Infantry with Heroic Sacrifice gain +1 Defense die when Assaulting. | – | `ExtraUpgrade` (Infantry: Munitions 3, Heroic Sacrifice); `SituationalDefense` (Infantry with Heroic Sacrifice, assaulting, +1) |
| 2 | Panzerfüsilier | 3 | 1 | (unit) One spawns for free. | Panzerfüsilier | `UnitAccess`, `FreeUnit` |
| 3 | Breakthrough Tactics | 3 | 1 | At the start of your Maneuver Phase spend your very first 1 CP and 3 Munitions for all Infantry to make an immediate free Move as if they were spending a Speed die. One Volksgrenadier spawns for free. | Volksgrenadiers | `Ability` GroupMove (Infantry; 1 CP + 3 Munitions; start of Maneuver); `FreeUnit` |
| 4 | Panther Reinforcements | 2 | 3 | Panthers cost 1 less manpower and 1 less fuel. | – | `PriceChange` (Panther −1 Manpower −1 Fuel) |

Units:

- **Panzerfüsilier** (Infantry, Tier 1): Health 4, range 3 with minimum range 2 (one grey, two red crosshairs;
  UNVERIFIED), 2 AP, 1 Speed Die. Cost 4 Manpower + 1 Munitions (UNVERIFIED: red circle read as Munitions). No upgrades.

## Elite Armored Doctrine — Modelled

Source: `data/commanders/okw/Elite_Armored_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Elite Armored Doctrine | 1 | 1 | Kettenkrad: (unit) | – | `UnitAccess` Kettenkrad |
| 2 | Heavy Luchs | 4 | 2 | All Luchs tanks gain their Defense die Munitions upgrade and may still purchase their Munitions Speed die upgrade. One spawns for free. | Luchs | `FreeUpgrade` (Luchs: Munitions slot, Defense option; Speed still buyable); `FreeUnit` |
| 3 | Grand Assault | 4 | 1 | At the start of your Maneuver Phase spend your very first 1 CP and 3 Munitions for all Vehicles to make an immediate free Move as if they were spending a Speed die. One Kettenkrad spawns for free. | Kettenkrad | `Ability` GroupMove (Vehicles); `FreeUnit` |
| 4 | Sturmtiger Reinforcements | 2 | 3 | Sturmtigers cost 2 less fuel. | – | `PriceChange` (Sturmtiger −2 Fuel) |

Units:

- **Kettenkrad** (Light Vehicle, Tier 1): Health 1, no attack, Camouflage, Heroic Sacrifice, Capture, 2 Speed Dice.
  Cost 2 Manpower + 1 Fuel. No upgrades. (Shared by Elite Armored, Firestorm and Grand Offense.)

## Firestorm Doctrine — Modelled

Source: `data/commanders/okw/Firestorm_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Firestorm Doctrine | 2 | 1 | Flammenwerfer 35: Equip a Sturmpioneer squad with a flamethrower. (4 Munitions, Flame) | – | `ExtraUpgrade` (Sturmpioneers: Munitions 4, +1 Flame) |
| 2 | Kettenkrad Call-In | 1 | 1 | (unit) | – | `UnitAccess` Kettenkrad |
| 3 | Puma Call-In | 4 | 2 | (unit) One spawns for free. | Puma | `UnitAccess`, `FreeUnit` |
| 4 | Rocket Support | 4 | 2 | Stuka Halftracks gain their XP and Munitions upgrades for free. One spawns for free. | Stuka Halftrack | `FreeUpgrade` (Stuka Halftrack: all); `FreeUnit` |

Units:

- **Puma** (Light Vehicle, Tier 2): Health 3, range 3, 2 AP + 1 AI, 1 Speed Die. Cost 2 Manpower + 3 Fuel. No upgrades
  (HEAT Shells, Grand Offense tier 4, adds one). (Shared by Firestorm, Grand Offense, Scavenge.)

## Fortifications Doctrine — Modelled

Source: `data/commanders/okw/Fortifications_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Fortifications Doctrine | 1 | 1 | At the start of your Maneuver Phase spend your very first 1 CP and 1 Munitions for all of your Flak, Pak 43, and LeFH 18 Artillery Emplacements to gain Camouflage this round. | – | `Ability` RoundBuff (Flak Gun, Pak 43s, LeFH 18s: Camouflage; 1 CP + 1 Munitions; start of Maneuver) |
| 2 | LeFH 18 Artillery | 1 | 1 | Sturmpioneers can construct an artillery emplacement for 4 Munitions. | – | `UnitAccess` LeFH 18 |
| 3 | Scout Luchs | 4 | 2 | All Luchs tanks gain their Speed die Munitions upgrade and may still purchase their Munitions Defense die upgrade. One spawns for free. | Luchs | `FreeUpgrade` (Luchs: Munitions slot, Speed option; Defense still buyable); `FreeUnit` |
| 4 | Veteran Pak 43 | 4 | 1 | Sturmpioneers can construct a Veteran Pak 43 Emplacement, which has an AP upgrade. One spawns for free adjacent to a Sturmpioneer. | Veteran Pak 43 | `UnitAccess`, `FreeUnit` |

Units:

- **LeFH 18 Artillery** (Emplacement, Tier 1, built by Sturmpioneers): Health 3, range 5, 2 HE (UNVERIFIED: not marked
  indirect; the guide says it "cannot shoot over buildings"), spawns packed up. Cost 4 Munitions.
- **Veteran Pak 43** (Emplacement, Tier 1, built by Sturmpioneers): Health 3, range 4, 3 AP plus its AP upgrade
  (UNVERIFIED: read as a 4th AP die), spawns packed up. Cost 4 Manpower (UNVERIFIED: olive circle).

## Grand Offense Doctrine — Modelled

Source: `data/commanders/okw/Grand_Offense_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Grand Offense Doctrine | 1 | 1 | Volksgrenadiers can now spawn as StG44 Rifle Volksgrenadiers with 1 additional AI damage, but no longer have a Defense die. | – | `UnitAccess` StG44 Volksgrenadiers |
| 2 | Puma Call-In | 1 | 2 | (unit) | – | `UnitAccess` Puma |
| 3 | Kettenkrad Engineers | 3 | 1 | (Kettenkrad) Kettenkrads can Repair and build Battlefield Defenses. One spawns for free. | Kettenkrad | `UnitAccess` Kettenkrad; `StatChange` (Kettenkrad: +1 Wrench); `FreeUnit` |
| 4 | HEAT Shells | 5 | 3 | Pumas and Panthers may pay 3 Munitions for an AP damage upgrade. One Panther spawns for free. | Panther | `ExtraUpgrade` (Puma, Panther: Munitions 3, +1 AP); `FreeUnit` |

Units:

- **StG44 Volksgrenadiers** (Infantry, Tier 1): the Volksgrenadiers with 2 AI and no Defense die; same cost and
  upgrades (UNVERIFIED: the card only says "spawn as").

## Scavenge Doctrine — Modelled

Source: `data/commanders/okw/Scavenge_Doctrine.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Scavenge Doctrine | 1 | 1 | Thorough Salvage: You may spend 2 Manpower in the place of 1 Fuel or 2 Munitions during the Purchase Phase. | – | `Ability` Exchange (2 Manpower → 1 Fuel, or 2 Manpower → 2 Munitions; Supply Phase) |
| 2 | Jaeger Recon Squad | 3 | 1 | (unit) Spots Camo. One spawns for free. | Jaeger Recon Squad | `UnitAccess`, `FreeUnit` |
| 3 | Puma Call-In | 4 | 2 | (unit) One spawns for free. | Puma | `UnitAccess`, `FreeUnit` |
| 4 | Veteran LeFH 18 Artillery | 2 | 1 | Sturmpioneers can construct a veteran artillery emplacement with a HE upgrade. | – | `UnitAccess` Veteran LeFH 18 |

Units:

- **Jaeger Recon Squad** (Infantry, Tier 1): Health 4, range 2, 1 AI, Camouflage, +2 Sight, Spots Camo. Cost 3
  Manpower.
- **Veteran LeFH 18 Artillery** (Emplacement, built by Sturmpioneers): LeFH 18 with its HE upgrade (3 HE). Cost 4
  Munitions.

## Questions for the owner (OKW)

1. Panzerfüsilier: range 3 with minimum range 2, and cost 4 Manpower + 1 Munitions?
2. LeFH 18: are its HE dice direct (it cannot fire over buildings)?
3. Veteran Pak 43: is the boxed AP icon a 4th AP die, and is the olive "4" its Manpower cost?
4. StG44 Volksgrenadiers: same cost and upgrades as Volksgrenadiers?
5. GroupMove (Breakthrough Tactics, Grand Assault): the tool gives every unit of the kind a Speed Die this round; the
   player moves them at once in reading order. Is that right?
