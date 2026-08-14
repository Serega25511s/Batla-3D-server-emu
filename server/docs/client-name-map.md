# Obfuscated → real name map

The Steam build this project targets is obfuscated at the member level. A later
web build of the same game is not, so the two can be aligned and the real names
written down once instead of being re-derived by behaviour every time.

## How to read it

Every row was confirmed **structurally** — same class, same role, same
surrounding logic in both builds — not by guessing from spelling. Where a row
is inferred rather than matched, it says so.

Reminder from the provenance doc: **names from 2017, values from 2015**. A name
here is safe to use in comments and discussion. A *constant* seen next to it in
the 2017 source is not automatically true of the build our players run.

## Types

| Steam 2015 (obfuscated) | 2017 real name | Role |
|---|---|---|
| `BatlaWorldHelper.lltbhZ1mUdCPAfTfMhd` | `BatlaWorldHelper.ShootHelper` | Authoritative hit builder: ray vs actor spheres, mine and level hits |
| `tZgGRKsU81rn9578C7N9DtZ5zNj60` | `SharedActor` | Per-actor replicated state as every client sees it |
| `CJ7hM1jM5tXCy7Fqnp0GjfiAUom` | (actor snapshot/physics holder) | 20 Hz snapshot ring plus the local physics step — matched by role, name not yet pinned |
| `DAbsZouox8HsnVBoZ8cG` | (character mover) | Airborne/grounded movement branch, jumper launch — matched by role |
| `bMNavaluOJWfvAxvC` | (thrown-object trajectory) | Deterministic flight sampler ported in `ThrownProjectileTrajectory` |

## Members

| Steam 2015 (obfuscated) | 2017 real name | What it is |
|---|---|---|
| `wzvPhyaUlwdQe0xhGv2fKcZ` | `SharedActor.air_control_perk` | Premium slot 13. Only exception that lets a jumper-launched actor steer in mid-air, at half strength |
| `SVtVQXb59J8fLn3q` | `resp_time_sec` | Premium slot 12. Zero gives the stock 8 s respawn wait; anything else gives none |
| `F42sStqX1yRTUyJQ` | `robot_intencity_stun` | Type-11 screen darkening intensity, drawn full-screen with the `gui_stun` texture |
| `wtTOeBz0vycAGbNCYMnZzAPBiDZ` | `SharedActor.off_ground_timer_res` | Seconds spent airborne, compared against 2 s for a hard landing |
| `CPB5XdTbDIRWV21MgCKAIgGySH` | `SharedActor.GetSnapshotValues(time, out position, out forward)` | Interpolated historical pose — the basis of both hit spheres and the visible model root |
| `RgxsvR7A9DPeTNYVS8uuYfjnH68X` | (CreateRobot byte feeding `air_control_perk`) | Wire byte; 1 enables air control |
| `zGgiIqLprtONa5RTKNr` | (snapshot position field) | The Vector3 the patch appends to opcode 52 and the hit test reads |

`gui_stun` carries the same name in both builds and needed no mapping.

## Confirmed unchanged between 2015 and 2017

Useful because it tells us which of our findings survive the version gap.

- **Type-12 reach.** `wp.type == 12 && dist <= wp.max_damage_dist` still emits
  only `hit_object_type = 2`, the level-hit marker. The actor branch still has
  no distance test. Our reading of this was right, and the server-side reach
  enforcement remains emulator policy rather than a restored rule.
- **`min_damage_dist`** is a blast *inclusion* radius — actors within it are
  added to the area list — not a per-distance falloff curve. There is no
  falloff curve in the client to recover.
- **Spread table.** The 1,024-float `random` asset is byte-identical across
  builds, independently confirming `ClientSpreadRandom`.

## Confirmed absent in both builds

Three mechanics this project had to invent numbers for really are absent
client-side, so the "emulator policy" labels on them were correct rather than
lazy:

- **Molotov cocktail.** The type-55 branch instantiates `grenade_55_exp` and
  plays one of two glass sounds. No damage, no pool, no network call.
- **Tank landing wave.** Above `off_ground_timer_res >= 2f` the Tank plays a
  sound and instantiates `fall_down_effect`. No damage, no targets, no packet.
  The 2 s threshold is recovered; everything else was server-side.
- **Weapon-config damage for the event throwables**, which the web build does
  not ship at all — it fetched weapon data from the server rather than
  embedding it.
