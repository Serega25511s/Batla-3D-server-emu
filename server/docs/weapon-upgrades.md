# Weapon-upgrade audit

Owning an upgrade, receiving its ID in `CreateRobot`, and seeing its add-on
mesh in the hangar are three different things. None of them proves that an
authoritative gameplay effect is running. This document records the recovered
execution boundary for every upgrade shipped by the final Steam client.

## Evidence boundary

The audit compares:

- the current Steam `Assembly-CSharp.dll`;
- the unobfuscated WebPlayer client captured on 14 May 2017;
- earlier 2016 and v139 WebPlayer clients where the upgrade existed;
- the current serialized prefabs, `sharedassets3.assets`, weapon XML, shop
  catalogue, and Russian/English localization.

The 2017 bundle and managed assembly used for readable cross-checking are:

```text
WebPlayer:
https://web.archive.org/web/20170514092936id_/http://batla-st0.geim.pro:80/test/clients/client_kLq7E6SI82rHb2ep2lwa4iW.unity3d
SHA-256 63BE7609026A5B6A59E18E12C3332026C660469655052EE9E6E1FCA8D44CFEBC

Assembly-CSharp.dll:
SHA-256 35591862E21BBE3A135CF2AA172E10D95A36A6EC73A9697C181015B7CF5200E8
```

No original dedicated-server executable or server formula table is present in
those artifacts. Consequently, a radius, damage multiplier, duration, pull
force, target count, or tick rate is not labelled “original” unless it occurs
in recovered code or data. Unknown values are not silently invented.

## Complete 19-upgrade matrix

Runtime types in this table are the IDs used by opcodes `19`/`20`, not shop
product IDs. Shop IDs are `100000 + short ID`.

| ID | Class / runtime weapon | Localized effect | Recovered execution | Current emulator status |
|---:|---|---|---|---|
| 1 | Soldier / `1` machine gun | Silencer | Client changes the add-on, muzzle presentation, and sound. It does not alter authoritative damage. | Working when the active ID is sent. |
| 2 | Soldier / `11` lightning | Polarizer; lightning strikes nearby targets | Client only tests a radius-`1` sphere along the beam to select an extra hit particle. That value is a visual beam test, not a recovered chain radius or damage formula. Chain target/damage belonged to the old server. | Implemented as explicit emulator policy: enemy-only chain around the accepted primary hit, `6 m`, `50%` of rolled base damage, at most two additional targets. These values are configurable and are not claimed original. |
| 3 | Scout / `3` | Flash Suppressor; ricochet bullets | Client performs exactly one additional reflected world ray and reports the resulting actor hit. | Working through the stock client hit report and normal server damage path. |
| 4 | Scout / `5` | Defragmenter; debris at explosion | Client enables the add-on and extra explosion debris. | Working as the recovered presentation-only effect. |
| 5 | Soldier / `13` mine | Filter; nearly invisible laser | Client sets mine beam `max_alpha` to `0.05`. | Working when the active ID is sent. |
| 6 | Scout / `13` mine | Filter; nearly invisible laser | Client sets mine beam `max_alpha` to `0.2`. | Working when the active ID is sent. |
| 7 | Soldier / `7` rail gun | Fazer; shoots down ELIUM shots | Client helper tests active type-`15` projectiles against a radius-`0.5` sphere, but its returned projectile-ID list is never serialized. The closed server therefore had to repeat this calculation. | Implemented server-side: tracked ELIUM position, recovered intersection guard, reliable opcode `23`, and BFG explosion attribution to the Fazer shooter. Damage inside the recovered BFG outer radius uses the emulator's existing full-damage policy because original distance falloff is unavailable. |
| 8 | Scout / `11` arrows | Fire Arrows; arrows burn the target | Client only enables weapon add-on `8`. It has an `ActorFireState` visual receiver, but contains no recovered burn duration, tick, or damage formula. | Implemented as explicit emulator policy: accepted arrow hits burn for `4 s`, tick every `1 s` for `5` base damage with `65%` armor penetration, including the recovered fire-state visual lifecycle. |
| 10 | Scout / `14` projectile | Sprayer; gas cloud after projectile explosion | Client only enables weapon add-on `10`. Serialized particle durations and shape values are visual data, not an authoritative cloud hitbox or damage formula. | Implemented as explicit emulator policy: exact/reconstructable accepted impact creates a `4 m` enemy-only cloud for `6 s`, ticking every `1 s` for `4` base damage with `34%` penetration, at most eight targets per tick. |
| 12 | Soldier / `1` machine gun | Another Bullets; ricochet | Client performs exactly one additional reflected world ray and reports the resulting actor hit. | Working through the stock client hit report and normal server damage path. |
| 14 | Soldier / `3` shotgun | Tracers; explosive bullets | Client enables add-on `14` and an extra hit-effect prefab. The nearby `5`/`100` physics values in `BulletHitEffect` run for ordinary scenery hits too and are not upgrade damage/radius. | Implemented as explicit emulator policy: enemy-only `3 m` splash around each distinct accepted primary actor, `35%` of rolled pellet damage, at most four additional targets per shot/primary pair. |
| 15 | Tank / `11` magnet | Amplified Magnet; pulls the enemy | Client only enables add-on `15`. Its fallback beam length `32` is presentation geometry, not a recovered pull range or force. Pulling was server-owned movement logic. | Implemented as explicit emulator policy: an accepted enemy hit pulls the target `2 m` toward the shooter, never closer than `2.5 m`, with a `0.2 s` per-target cooldown and authoritative owner resync. |
| 16 | Tank / `13` mine | Filter; removes mine glow | Client sets `invisible_line = true`. | Working when the active ID is sent. |
| 17 | Tank / `14` RPG | Smoke Charge; smoke after shell explosion | Client sets `cluster_smoke = true` on the spawned shell/grenade presentation. | Working when the active ID is sent. |
| 18 | Scout / `1` laser | Accelerant; projectile speed `+20%` | `WeaponPrototype.GetSpeed` multiplies by `1.2`, but the shipped method mistakenly returned the unmodified backing field. An archived 2017 fallback shop row mislabeled it as class `3`; the final Steam row and executable logic both use Scout class `2`. | Server profile applies `×1.2`; guarded client patch now returns the calculated value. |
| 19 | Tank / `7` projectile | EMP coil; projectile speed `+100%` | `WeaponPrototype.GetSpeed` multiplies by `2`, then suffers the same bad return. | Server profile applies `×2`; guarded client patch now returns the calculated value. |
| 20 | Soldier / `5` rocket | Nitro; projectile speed `+10%` | `WeaponPrototype.GetSpeed` multiplies by `1.1`, then suffers the same bad return. | Server profile applies `×1.1`; guarded client patch now returns the calculated value. |
| 21 | Scout / `10` disc | Accelerator; one extra bounce | Client adds exactly one to the selected weapon row's `ricochet_count`. | Working; server snapshot profile and client both add exactly one. |
| 24 | Shared / `15` ELIUM | Instability Generator; damages nearby enemies | The final client has no active-upgrade read for ID `24`; only the upgrade metadata/add-on asset remains. Radius, damage, cadence, and target rules were entirely server-side. | Implemented as explicit emulator policy for all three classes: active ELIUM projectiles pulse in a `6 m` enemy-only radius every `0.5 s` for `5` base damage with `65%` penetration, at most eight targets per pulse. |

## What is exact and what is policy

Exact recovered behavior currently covers:

- all client-side presentation upgrades;
- the one-extra-ray rules for IDs `3` and `12`;
- the speed multipliers for IDs `18`, `19`, and `20`;
- the extra ricochet for ID `21`;
- ID `7` activation, moving-projectile calculation, type filter, intersection
  radius, and explosion opcode.

For ID `7`, the old client's hidden interception list is unusable on the wire.
The emulator chooses the nearest intersected projectile deterministically
(network ID and ordinal unique ID break ties), whereas the client's private
dictionary iteration was not a stable protocol rule. Explosion damage uses the
selected BFG weapon profile and the existing emulator damage model. That
damage model is explicitly policy, not a claim about the lost original server.

IDs `2`, `8`, `10`, `14`, `15`, and `24` cannot be made numerically original
from the preserved client alone. Recovering their original numbers still
requires either:

1. an original server binary/configuration;
2. recordings or measurements against a surviving original server; or
3. explicitly named emulator-policy values followed by playtesting and
   calibration.

The emulator now implements all six through the explicitly configurable
`BatlaServer:Gameplay:PassiveUpgrades` policy. Activation is constrained to the
recovered class/runtime-weapon pairs; target selection is deterministic
(distance, then network ID), enemy-only, and server authoritative. The defaults
above are playtestable preservation choices, not recovered original-server
constants.

The isolated `Batla.UdpSmoke --fazer-interception` scenario purchases ID `7`
through the real HTTP path, authenticates two Lidgren clients, checks the active
upgrade in `CreateRobot`, fires ELIUM and an intersecting Fazer ray, requires
exactly one opcode `23` at both clients, and proves that a late owner opcode
`22` cannot repeat the explosion or damage.

The isolated `Batla.UdpSmoke --passive-upgrades` scenario purchases each of IDs
`2`, `8`, `10`, `14`, `15`, and `24` through the same HTTP path, verifies each
active ID in `CreateRobot`, and exercises chain damage, burn
state/ticks/expiry, gas-cloud ticks, shotgun splash, magnet owner resync, and
live-projectile proximity damage. Its shortened durations are test-only
configuration overrides.
