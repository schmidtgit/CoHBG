# British commanders (core set)

Faction: `Factions.British`. Images: `data/commanders/british/`. Code: `Content/Commanders/BritishCommanders.cs`.
`Mobile_Assault.jpg` shows the card printed "Lend Lease Assault Tactics".

## Advanced Emplacements — Table-only (tiers 1 and 3)

Source: `data/commanders/british/Advanced_Emplacement_regiment.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Advanced Emplacements | 1 | 1 | When targeted during the Damage Phase, each Emplacement may spend 1 Munitions to gain +1 Defense die this round. | – | `TableOnly` (a choice once targets are known: the Damage Phase has no such window in the tool) |
| 2 | Forward Emplacement | 2 | 1 | Constructed by Infantry Sections. Infantry can spawn adjacent but have Slow the first round. Spots Camo. | – | `UnitAccess` Forward Emplacement |
| 3 | Smoke Emplacement | 4 | 2 | Each Emplacement can pay 1 Munitions to Smoke their hex at the beginning of the Damage Phase. One Mortar Emplacement spawns next to any Infantry Section for free. | Mortar Emplacement | `TableOnly` (smoke); `FreeUnit` |
| 4 | 17 Pounder Emplacement | 3 | 1 | Constructed by Infantry Sections. One spawns next to any Infantry Section for free. | 17 Pounder Emplacement | `UnitAccess`, `FreeUnit` |

Units:

- **Forward Emplacement** (Emplacement, built next to an Infantry Section): Health 3, no attack, +2 Sight (Sight 4),
  Spots Camo, Reinforce, Retreat Point; Infantry may spawn next to it, Slowed for their first round. Cost 2 Manpower.
  (Shared by Advanced Emplacements, Commando and Special Weapons.)
- **17 Pounder Emplacement** (Emplacement, built next to an Infantry Section): Health 4, range 4, 4 AP, 1 Defense die,
  spawns packed up. Cost 5 Manpower.

## Commando Regiment — Table-only (tier 4)

Source: `data/commanders/british/Commando_Regiment.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Commando Regiment | 3 | 1 | Covert Training: Infantry can upgrade to Camouflage. (3 Munitions) One Infantry Section or Vickers MG spawns with Camouflage for free. | Infantry Section or Vickers MG, with Camouflage | `ExtraUpgrade` (Infantry: Munitions 3, Camouflage); `FreeUnit` |
| 2 | Forward Emplacement | 2 | 1 | (as above) | – | `UnitAccess` Forward Emplacement |
| 3 | Staghound Call-In | 4 | 2 | (unit) One spawns for free. | Staghound | `UnitAccess`, `FreeUnit` |
| 4 | Commando Glider | 3 | 1 | Spawn a Forward Emplacement and any 1 Infantry with Slow the first round adjacent to it on any 2 visible adjacent non-building hexes. Limit one per round. (5 Manpower + 3 Munitions) | – | `TableOnly` (two units in one drop) |

Units:

- **Staghound** (Light Vehicle, Tier 2): Health 4, range 3, 2 AP, 1 Speed Die. Cost 2 Manpower + 3 Fuel.

## Infantry Support Regiment — Modelled

Source: `data/commanders/british/Infantry_Support_Regiment.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Infantry Support Regiment | 1 | 1 | Universal Carriers can gain Reinforce for 2 Munitions. Track with green Veteran die side. | – | `ExtraUpgrade` (Universal Carrier: Munitions 2, Reinforce) |
| 2 | WASP Flamethrower | 4 | 1 | Universal Carriers Flame Munitions upgrades each cost 1 less Munitions. WASP Flamethrower Universal Carriers can still Reinforce with the Reinforce upgrade. One WASP with both Flame upgrades spawns for free. | Universal Carrier with both Flame upgrades | `UpgradeChange` (Universal Carrier Flame slots −1 each); `FreeUnit` |
| 3 | Bolster Infantry Squads | 2 | 1 | All Infantry Sections and Vickers MGs with their +1 Health upgrade also gain a Defense die upgrade for free. | – | `UpgradeChange` (Infantry Section and Vickers Health upgrades also give +1 Defense) |
| 4 | Veteran Cromwells | 4 | 3 | All Cromwells gain their XP Speed die upgrade and both of their AP Munitions upgrades for free. One spawns for free. | Cromwell | `FreeUpgrade` (Cromwell: all); `FreeUnit` |

## Lend Lease Assault Tactics — Modelled

Source: `data/commanders/british/Mobile_Assault.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Lend Lease Assault Tactics | 2 | 1 | Thompson SMGs Upgrade: Infantry Sections can pay 4 Munitions to gain 2 Close Range Firepower. | – | `ExtraUpgrade` (Infantry Section: Munitions 4, 2 Close Range Firepower) |
| 2 | Staghound Call-In | 4 | 2 | (unit) One spawns for free. | Staghound | `UnitAccess`, `FreeUnit` |
| 3 | Infiltration Commandos | 2 | 1 | Infantry Sections can spawn adjacent to any empty standard building, but have Slow the first Round. Limit one per round. (5 Manpower + 1 Munitions) | – | `SpawnOption` (Infantry Section: next to an empty standard building, 5 Manpower + 1 Munitions, Slow, 1 a round) |
| 4 | Veteran Staghounds | 4 | 2 | All Staghounds gain a +1 AP Damage upgrade. One spawns for free. | Staghound | `StatChange` (Staghound +1 AP); `FreeUnit` |

## Royal Engineer Regiment — Table-only (tier 2)

Source: `data/commanders/british/Royal_Engineer_Regiment.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Royal Engineer Regiment | 3 | 1 | Infantry Sections can spawn as Royal Engineers, with no base AI damage. Track with Green Veteran die side. One spawns for free. | Royal Engineers | `UnitAccess`, `FreeUnit` |
| 2 | Vehicle Crew Repairs | 2 | 1 | Vehicles may pay 3 Munitions to Smoke their current hex at the beginning of the Damage Phase, then Repair 1 during the Supply Phase. | – | `TableOnly` (smoke) |
| 3 | Churchill AVRE | 1 | 3 | Uses the Churchill Chassis. | – | `UnitAccess` Churchill AVRE |
| 4 | Emergency War Speed | 5 | 3 | When spending your first CP cube on a Vehicle, it may spend 1 Health to immediately Move again for free as if it is spending a Speed die. One Churchill AVRE spawns for free. | Churchill AVRE | `Ability` SpeedBoost (Vehicles; 1 Health); `FreeUnit` |

Units:

- **Royal Engineers** (Infantry, Tier 1): the Infantry Section without its AI die: Health 4, range 2, 2 Close Range
  Firepower, 2 Wrenches; its cost and upgrades (UNVERIFIED).
- **Churchill AVRE** (Heavy Vehicle, Tier 3, Churchill chassis): Health 6, Slow, 1 Defense die, range 2, 2 fixed AI
  and 3 HE with HE Splash (UNVERIFIED: dice row hard to read). Cost 3 Manpower + 5 Fuel.

## Special Weapons Doctrine — Modelled

Source: `data/commanders/british/Special_Weapons_Regiment.jpg`

| Tier | Printed name | XP | Building | Card text | Free unit | Effects |
|---|---|---|---|---|---|---|
| 1 | Special Weapons Doctrine | 3 | 1 | .55 cal Armor Piercing Sniper: (unit) One spawns for free. | .55 cal AP Sniper | `UnitAccess`, `FreeUnit` |
| 2 | Hold the Line | 1 | 1 | Infantry gain +2 Defense dice when within 1 hex of an ally Controlled Point, including when Assaulted or Assaulting. (Does not apply in buildings, or stack with other cover.) | – | `SituationalDefense` (Infantry within 1 hex of an own point, +2) |
| 3 | Forward Emplacement | 2 | 1 | (as above) | – | `UnitAccess` Forward Emplacement |
| 4 | Operation Crocodile | 4 | 3 | Churchills may spawn with a forward mounted flamethrower dealing 2 Flame damage and without Slow. This replaces all Anti-infantry damage on the Churchill. One spawns for free. | Churchill Crocodile | `UnitAccess` Churchill Crocodile, `FreeUnit` |

Units:

- **.55 cal AP Sniper** (Infantry, Tier 1): Health 3, Sight 3, Camouflage, range 3 (minimum 3), 2 AI + 1 AP. Cost 3
  Manpower + 2 Munitions.
- **Churchill Crocodile** (Heavy Vehicle, Tier 3, Churchill chassis): the Churchill with 2 fixed Flame instead of its AI
  and no Slow; cost 2 Manpower + 4 Fuel and XP Defense upgrade as the Churchill (UNVERIFIED; its Munitions AI upgrade
  is dropped, as the flamethrower "replaces all Anti-infantry damage").

## Questions for the owner (British)

1. Forward Emplacement: is the "!" icon a Retreat Point? Which Infantry may spawn next to it (the tool: any)?
2. 17 Pounder: is the shield a Defense die?
3. Churchill AVRE dice; Churchill Crocodile cost and upgrades.
4. Bolster Infantry Squads: Infantry Sections that bought +1 Health before the tier get the Defense die too (the tool:
   yes)?
5. Infiltration Commandos: "standard building" = any intact building hex that is not a bunker or the cathedral (the
   tool)?
