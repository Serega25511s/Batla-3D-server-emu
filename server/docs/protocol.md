# Batla 3D: verified client/server protocol notes

This document records facts recovered from the unmodified Steam build of Batla 3D.
It is intended as the compatibility contract for a clean-room HTTP and game-server
emulator. Names such as `Game.iDUAV...` are retained where symbols are obfuscated so
that every claim can be traced back to the loaded assembly.

## Status and evidence rules

- **Verified** means observed directly in file metadata, string literals, C#
  decompilation, or CIL.
- **Likely/test required** means the client parser accepts the proposed shape, but
  it has not yet completed a live session against an emulator.
- **Unknown** means the client contains a consumer, but the original server-side
  meaning or validation rule has not yet been recovered.
- The initial protocol recovery in dnSpy was read-only. The runnable project now
  applies a separate, hash-guarded set of surgical compatibility edits: verified
  host-URL operands, three missing level-catalog records, and the narrowly scoped
  packet/gameplay hooks documented below (including position and mine placement).
  It does not perform whole-assembly deobfuscation or renaming.

### Current emulator architecture

The original client contract and the current emulator implementation are
separate kinds of evidence. The emulator now uses:

- SQLite/WAL accounts, progression, currencies, purchases, loadouts,
  consumables, DLC audit records, combat results, and idempotent match rewards;
- a level-1 starter profile with Soldier, Scout, and Tank base loadouts;
- a server-owned 408-product shop catalogue and validated class/slot loadouts;
- server-trusted DLC ownership audit records; DLC no longer gates the three
  starter robot classes;
- expiring, single-use central and UDP admission capabilities bound to account
  and room;
- a distinct live runtime per room ID for actors, randomized spawn bags, pickables,
  flags, mines, droids, effects, scores, clocks, and rewards;
- only the original or physically shipped hidden map/mode pairs for advertised
  and custom rooms.

These are implementation decisions unless a later section explicitly labels the
same behavior as recovered from the original client/server protocol.

## Reproducible build fingerprint

Install root:

```text
C:\Program Files (x86)\Steam\steamapps\common\Batla
```

The inventory contains 96 files totaling 2,639,339,065 bytes. Steam AppID is
`338180`; the installed Steam manifest reports build ID `1087328`.

Unity and product metadata:

| Item | Verified value |
|---|---|
| Unity version in `Batla_Data\mainData` | `4.6.9f1` |
| Unity build string embedded in the player | `4.6.9f1 (44099fd26189)` |
| `Batla.exe` File/ProductVersion | `4.6.9.4458911` |
| PE architecture | x86 / machine `0x014C` |
| Company | `GEIM.PRO` |
| Product | `BATLA` |
| Bundle ID | `com.HomeComp.Batla` |
| Managed runtime metadata | I386, CLR `v2.0.50727` |

The Unity version can be reproduced from the first printable version string in:

```text
C:\Program Files (x86)\Steam\steamapps\common\Batla\Batla_Data\mainData
```

SHA-256 fingerprints:

| File, relative to install root | Bytes | SHA-256 |
|---|---:|---|
| `Batla.exe` | 11,631,104 | `103D2B3179CA4FDED40D4D7E3ADE47FBC2550312C96BC2828896B39DDC469DA4` |
| `Batla_Data\mainData` | 55,392 | `A62C30CFC074F4CC5F22ED0437B5BD0CB47D18A6011E71438FA79487481E56A8` |
| `Batla_Data\Managed\Assembly-CSharp.dll` | 1,683,968 | `4661A11AF0922FA86CB3593EF73DA2ED933EB4416B8AA2650716C779549E121C` |
| `Batla_Data\Managed\Assembly-CSharp-firstpass.dll` | 431,616 | `3AFD987DD703997437B546C3E1B60681954196AF136A48BEC005DD0E5265E05F` |
| `Batla_Data\Managed\Assembly-UnityScript.dll` | 15,360 | `0A3B7ABB8DC705181163B2FD44558EFA56802F78EF9C4E04E78D1736C2E0CD90` |
| `Batla_Data\Managed\Assembly-UnityScript-firstpass.dll` | 94,208 | `9C40AE7281B4248327540091EA189D4718E749B0FE288D6B4AB80AFD7D0C5A5D` |
| `Batla_Data\Managed\UnityEngine.dll` | 614,912 | `95A23FCB319A53C799864F33CA5CC4FD4A07041121D703D08A00CDF7C5C761D5` |
| `steam_api.dll` and `Batla_Data\Plugins\steam_api.dll` | 186,560 each | `0BDBA265A140A963464B4FAD889D7A8DEDE05ABA8C914AB2E83026255B6A2F41` |
| `Batla_Data\Plugins\CSteamworks.dll` | 132,608 | `CDDA95F5ABCD39C4A9FA0A27F8D983D77899230ABD8A4715214DB0B2E90B434C` |

## Verified architecture

```text
Steamworks.NET identity/ticket
          |
          v
central HTTP login and account API
  batla-steam.geim.pro
          |
          v
/ref.php matchmaking -> room host IPv4 + central sig
          |
          v
HTTP POST http://<room IPv4>/ -> UDP port + game token
          |
          v
Lidgren UDP connection -> application auth opcode 0 -> game packets
```

### Where the logic resides

- `Assembly-CSharp.dll` contains the central HTTP client, the embedded
  `Lidgren.Network` implementation (55 namespace types), packet serialization,
  packet parsing, and the game state machine.
- `Assembly-CSharp-firstpass.dll` contains Steamworks.NET/native bindings and
  SharpZipLib. Its 27 non-library game/global types and 128 method bodies contain
  no network calls.
- Every method of `Steamworks.SteamNetworking`, `SteamMatchmaking`,
  `SteamMatchmakingServers`, and `SteamHTTP` was checked: 102 wrapper methods,
  with zero validated references from `Assembly-CSharp`, including nested iterator
  types. There are also no reflection strings naming those APIs.
- `Assembly-UnityScript.dll` (20 non-module types, 78 bodies) and
  `Assembly-UnityScript-firstpass.dll` (62 non-module types, 286 bodies) have zero
  IL references to System.Net sockets, Unity `WWW`/legacy networking, Steamworks,
  or Lidgren.
- Steam is used for identity, persona/friends, DLC ownership, and the auth ticket.
  Gameplay is not Steam P2P and does not use Steam lobbies or SteamHTTP.

The IP-looking literal `02.89.45.04` is not an endpoint. It is the expected file
version checked by `Steamworks.DllCheck.CheckSteamAPIDLL` (token `0x06000163`).

### Obfuscation status

The build uses aggressive symbol renaming while leaving important literals intact.
The obfuscator vendor is unknown. Control-flow analysis did **not** identify a
flattened dispatcher in these high-value methods:

| Method | Token |
|---|---:|
| `Game.Update` | `0x06001898` |
| `Game.db4GCS...` packet parser | `0x06001894` |
| `Game.iDUAV...` UDP auth writer | `0x0600189E` |
| `ServerCom.ru5g...` central login | `0x06001A68` |
| `SteamLogin.<Login>...MoveNext` | `0x060015AF` |
| `GUIManager.SetStartParameters` | `0x06001758` |

This favors targeted semantic renaming and protocol extraction over a destructive
whole-assembly deobfuscation pass.

## Hosts and URL construction

`ITmGPZGD0EmRBWbYip..cctor` (token `0x06001723`) initializes:

| Obfuscated field | Initial literal | Verified use/status |
|---|---|---|
| `OwKhUHHNVKbkfEXCccTSl` | `batla-steam.geim.pro` | central API host/base |
| `xrdAkcgVFvlz9Z4` | `batla-steam.geim.pro` | asset host/base |
| `mAH9jxhbBdxVS7YfTVK` | `batla-px.geim.pro` | payment/proxy host; schema not decoded |
| `PH9QP6phGXc6ELIkH` | `80` | port-like static value; **not proven to be the UDP port** |

Other exact hosts are `batla.geim.pro` and the legacy `batla.ru`.

`GUIManager.SetStartParameters` prepends `https://` when
`Application.absoluteURL` begins with `https`; otherwise it prepends `http://` to
the API and asset host fields. Matchmaking must return the room host as a numeric
IP string: the UDP path ultimately calls `IPAddress.Parse`, not DNS resolution.

For local redirection, either:

1. map the legacy hostnames to `127.0.0.1` and serve central HTTP on port 80; or
2. patch/runtime-override the host fields and make `/ref.php` return
   `127.0.0.1` as `server_host_ip`.

The current patcher replaces the three verified API/asset host string operands
with the local HTTP endpoint and injects level-catalog records for shipped hidden
scenes `15`, `26`, and `34`, then writes a separate assembly artifact. It also
contains the targeted compatibility hooks described in the gameplay sections;
those hooks must not be confused with a general deobfuscation pass. The initial
Steam login coroutine literally concatenates that base and `/steam_login.php`.
The patched client has completed this request successfully in a live local run.

## End-to-end session flow

1. Initialize Steamworks and obtain the Steam ID, persona name, DLC state, and an
   auth-session ticket.
2. POST the ticket and identity to `/steam_login.php`.
3. Parse the five login fields and call `SetStartParameters`.
4. Use `/ref.php` to join, find, or create a room. The central response supplies
   the room/round identifiers, numeric room-host IP, level/mode, and `sig`.
5. Load the level, then POST `join_game` to `http://<server_host_ip>/`.
6. Parse `udp_port` and `game_token` from the room-host response.
7. Connect a Lidgren `NetClient` to `<server_host_ip>:<udp_port>`.
8. Send application auth opcode `0`, including both central `sig` and the room
   `game_token`.
9. Process the exact server bootstrap order: opcode `1` `EnterToRoom`, opcode `25`
   `UserShortInfo`, opcode `26` `UsersStats`, and opcode `5`
   `PlayerInvitation`.
10. Choose a team with client opcode `2`, then receive server opcode `6`
    `CreateRobot`.

The original service's generation rules for `sig` and `game_token` are unknown,
but their transport chain is exact: central API -> room HTTP -> UDP auth. The
emulator uses cryptographically random, short-lived values: `sig` is exchanged
once for `game_token`, and `game_token` is consumed once by UDP opcode `0`.
Both are bound to the authenticated public UID, internal ID, and room. HTTP room
selection does not count as presence; occupancy is confirmed only after
successful UDP admission.

## HTTP protocol

### Transport and pipe parsing

The client uses legacy `UnityEngine.WWW` and `WWWForm`. Request field order should
not be treated as significant; an emulator should address fields by name.

`Request.MakeRequest` (iterator token `0x06001574`) POSTs a `WWWForm` to
`<api-base>/ref.php`. Its response parser, `Request.GetSubString` (token
`0x0600156F`), only appends a field when it encounters `|`. It never appends the
remaining buffer at end of string.

Consequently, **every response consumed through `Request` must end in `|`**:

```text
1|42|Alice|     -> ["1", "42", "Alice"]
1|42|Alice      -> ["1", "42"]       # final field silently lost
```

This rule is specifically proven for `/ref.php` and other consumers using
`Request.GetSubString`. The Steam login, room-list, room-host join, and user-stats
parsers use `String.Split('|')`; a trailing pipe is compatible but is not required
to retain their final field.

`Request.Md5Sum` exists but the shown `/ref.php` request path does not call it.
Do not invent a required MD5 signature for these requests.

### Steam login

Source: `SteamLogin.<Login>c__Iterator30.MoveNext`, token `0x060015AF`.

```http
POST <api-base>/steam_login.php
```

`WWWForm` fields:

| Field | Value |
|---|---|
| `steam_id` | decimal Steam ID |
| `steam_name` | Steam persona name |
| `dlc_installed` | comma-separated installed DLC AppIDs, or empty |
| `lang` | `1` Russian, `2` Ukrainian, `3` any other Steam language |
| `auth_ticket` | Base64 of the exact Steam auth-ticket bytes |

Known DLC IDs initialized by the client are `353570`, `353571`, `365840`, and
`372470`.

The `dlc_installed` field above is a recovered client field, not trusted proof of
ownership. The emulator ignores it, and `/steam_dlc_event.php` is a parse-safe
no-op. In `Development`, supported ownership may be emulated only through the
server's `DevelopmentOwnedDlcAppIds` setting (default empty). That loopback-only
mode validates the claimed SteamID but accepts the empty legacy ticket observed
from this client under AppID `480`. In `SteamWebApi`, the server instead
validates the ticket strictly and independently checks DLC AppIDs `353570` and
`353571`; failures grant nothing.

Steam's current documentation describes
[AuthenticateUserTicket](https://partner.steamgames.com/doc/webapi/isteamuserauth),
[session tickets and ownership](https://partner.steamgames.com/doc/features/auth),
and
[CheckAppOwnership](https://partner.steamgames.com/doc/webapi/isteamuser).
The publisher key is read from the configured environment-variable name and
must not be stored in this repository or logged. The shipped client obtains the
older auth-session ticket type, while the current web-API guidance uses a web-API
ticket; live `SteamWebApi` compatibility remains a test gate.

Response, split directly on `|`:

```text
internal_id|uid|name|settings|lang
```

| Index | Meaning |
|---:|---|
| 0 | internal numeric account ID; later serialized to UDP as `Int64` |
| 1 | public/backend `uid` string |
| 2 | display name |
| 3 | settings/config string; may be empty |
| 4 | language code (`1` -> `ru`, `2` -> `ua`, otherwise `en`) |

The stock coroutine indexed fields `0`, `1`, and `4` without checking the
response. The hash-guarded client patch now requires at least five fields and
positive numeric values at indices `0` and `1`; otherwise it clears
`isLoginned` and ends the coroutine. This makes the emulator's short `0|`
failure response safe, although the old UI still has no dedicated login-error
dialog.

The Steam path then constructs this `SetStartParameters` input:

```text
internal_id|uid|batla-steam.geim.pro|batla-steam.geim.pro|lang|0|steam_id|steam|direct|name||yyyy-MM-dd HH:mm:ss|0
```

`SetStartParameters` field indices are:

| Index | Meaning |
|---:|---|
| 0 | internal `Int64` account ID |
| 1 | `uid` |
| 2 | API host, before scheme is prepended |
| 3 | asset host, before scheme is prepended |
| 4 | language |
| 5 | region |
| 6 | Steam/viewer ID |
| 7 | platform |
| 8 | login type |
| 9 | normally display name |
| 10 | normally picture/avatar value |
| 11 | server/client date string `yyyy-MM-dd HH:mm:ss` |
| 12 | reserved/extra in the Steam-built string; not consumed in the normal Steam branch |

The Facebook branches alter how indices 9-12 are consumed; those paths are not
required for the initial Steam-only emulator.

Additional Steam endpoints:

| Request | Fields | Response use |
|---|---|---|
| `POST /steam_dlc_event.php` | `steam_id`, `dlc_installed` | body ignored; cannot mutate emulator entitlements |
| `GET /server_ref.php?method=get_user_devices&uid=<uid>` | query string | parse-safe `UserDevices` XML; catalogue, loadout, upgrade, and inventory details are documented below |

### Central `/ref.php`

All responses in this subsection require a trailing `|`.

#### Direct login

Source request token `0x06001A68`, callback token `0x06001A69`.

Request fields:

```text
method=login
login=<login>
pass=<password>
```

Success response:

```text
1|user_id|user_name|
```

The exact non-success response schema is unknown.

#### Join an existing room

Source token `0x06001A6C`.

```text
method=join_game
uid=<uid>
room_id=<room_id>
game_name=<name>
game_pass=<password>
level=<level_id>
gm=<game_mode>
v=3
```

#### Find a room

Source token `0x06001A6E`.

```text
method=find_game
uid=<uid>
level=<level_id>
gm=<game_mode>
v=3
```

#### Create a room

Source token `0x06001A70`.

```text
method=create_game
uid=<uid>
game_name=<name>
game_pass=<password>
level=<level_id>
gm=<game_mode>
v=3
```

Join/find/create use the same eight-field success body:

```text
1|room_id|round_id|server_name|server_host_ip|level|gm|sig|
```

`server_host_ip` must be parseable by `IPAddress.Parse`. Join and create explicitly
recognize the alternate result `3|`; its precise server-side meaning is unknown.
`room_id` must also be a decimal `Int32` of at least `1024`. The stock projectile
builder adds a local counter to `Int32.Parse(cur_room_id)` and uses that value as
the deterministic spread seed, while the shipped `Rnd.SetSeed` silently ignores
every seed below `1024`. A textual ID breaks firing outright; a smaller numeric ID
lets different clients reconstruct different trajectories. The emulator maps
local aliases `1..1023` to `1025..2047` by adding `1024` and falls back to `1025`.

### Room list

Source parser token `0x060011F8`, iterator token `0x06001200`.

```http
GET <api-base>/test/cache/get_rooms_list.php?region_id=<region>&user_level=<level>
```

Pipe layout:

```text
room_count|
  (room_id|room_name|closed|level|gm|current_players|max_players|
   user_id repeated current_players times|) repeated room_count times
ignored|total_player_count
```

`closed` and `gm` are parsed as bytes; level/current/max player counts are parsed
as integers. The semantic meaning of the field labeled `ignored` has not yet been
recovered.

The exact wire-mode IDs consumed by the client are:

| ID | Mode |
|---:|---|
| `1` | DM |
| `2` | TDM |
| `3` | CTF |
| `4` | KOTH |

The stock level catalog advertises these 26 original map/mode pairs:

| Mode | Level IDs |
|---|---|
| DM (`1`) | `5`, `6`, `7`, `11`, `13`, `23`, `25`, `27`, `29`, `40`, `45` |
| TDM (`2`) | `7`, `13`, `23`, `25`, `27`, `29`, `40`, `45` |
| CTF (`3`) | `8`, `12`, `17`, `18` |
| KOTH (`4`) | `14`, `30`, `31` |

The emulator additionally accepts four QA pairs for physically shipped but
hidden scenes: `15`/CTF, `26`/CTF, `34`/DM, and `34`/TDM. Together with the 26
original pairs this gives 30 valid choices when a player creates a room. These
map/mode definitions are templates and are not emitted as pre-created lobby
servers: an idle lobby returns zero rooms. The stock catalog lacks entries for
those three level IDs, so the client patch injects them before the exact lookup
used by the matchmaking callbacks. `max_players=12` for all hidden rooms is an
emulator policy, not a recovered original value. Level `15` is unfinished: its
scene has no `SpawnPoint`, so the emulator uses a safe central spawn for QA
inspection.

The emulator now keeps room selection separate from confirmed presence.
Selecting a room issues an admission but does not increment occupancy; successful
UDP auth confirms the account in that exact room ID, and disconnect removes it.
Each room ID has independent spawn bags, actors, clocks, flags, pickables,
mines, droids, effects, scores, and rewards, even when two rooms use the same
level/mode.

Player-created rooms use numeric IDs beginning at `2000`. They are the only
entries emitted by the lobby list. They may select only one of the 30
original/shipped-hidden pairs above, cannot exceed the catalogue's player cap,
show only UDP-confirmed players in `current_players`, and are removed when the
last confirmed player leaves. This intentionally rejects invented map/mode
combinations that the stock client was never built to load.

### Per-room HTTP admission

Source coroutine token `0x06001796`, iterator token `0x0600184B`.

```http
POST http://<server_host_ip>/
```

`WWWForm` fields:

```text
method=join_game
uid=<uid>
game_id=<room_id>
game_round=<round_id>
game_host=<server_host_ip>
game_level_id=<level_id>
game_mode=<gm>
sig=<central sig>
```

Success response:

```text
1|udp_port|game_token
```

This response uses `String.Split('|')`; a trailing pipe is optional. `udp_port` is
parsed as an integer. `game_token` is stored globally and sent as the last string
of UDP application auth.

The HTTP room service is addressed without an explicit port, so the stock flow
expects HTTP port 80 at `server_host_ip`. The UDP port is independent and comes
only from this response.

### `get_user_stats` response vector

Consumer: `GUIManager.rmc5kFSLHXiE7yptvif`, token `0x060017A4`. The endpoint is:

```text
/server_ref.php?method=get_user_stats&uid=<uid>
```

The response is a positional pipe vector with no leading status field. Most
numeric values are parsed directly; malformed or missing values can abort setup.

| Index | Field / parser expectation |
|---:|---|
| 0 | `user_level` (must be greater than zero for a useful account) |
| 1 | experience |
| 2 | gold |
| 3 | diamond |
| 4 | current energy |
| 5 | maximum energy; use a nonzero value |
| 6-13 | premium timers 1-8 (`Double`) |
| 14 | clan |
| 15 | clan rights |
| 16 | clan number |
| 17 | day-bonus flag |
| 18 | current day bonus |
| 19 | first-payment flag |
| 20 | maps, colon-separated list |
| 21 | achievements, colon-separated list |
| 22 | achievement time |
| 23 | achievement frags |
| 24 | achievement damage |
| 25 | flags delivered |
| 26 | flags rescued |
| 27-30 | kill-chain counters for 2, 3, 4, and 5 kills |
| 31 | enemies killed around flags |
| 32 | banned flag |
| 33 | tested maps, colon-separated list |
| 34-36 | grenade 00, 01, and 02 counters |
| 37 | HP-box counter |
| 38 | armor counter |
| 39-48 | machinegun, shotgun, rocket, rail, plasma, elektro, flamethrower, lasermine, grenade launcher, BFG counters |
| 49 | super-quad counter |
| 50 | super-regen counter |
| 51 | jumper counter |
| 52 | in-head counter |
| 53 | in-gibs counter |
| 54 | punishments, semicolon-separated triples |
| 55 | critical-hit counter |
| 56 | dodge counter |
| 57 | KOTH grant |
| 58 | KOTH kill |
| 59 | KOTH recharge |
| 60 | enemy mines |
| 61 | water balloon |
| 62-67 | premium timers 9-14 (`Double`) |
| 68 | presents count |
| 69 | action type |
| 70 | action subtype |
| 71 | action expiry (`Single`, invariant culture) |
| 72 | preroll-disable flag |
| 73 | average score (`Single`) |
| 74 | maximum score (`Single`) |
| 75 | user place (`Int32`) |
| 76 | rating |
| 77 | kills on jumper |
| 78 | kills with fire |
| 79 | kills by grenade |
| 80 | damage by premium bomb |
| 81 | snowballs |
| 82-90 | scout laser, shotgun, rocket, sniper, disco, crossbow, freezer, mine, acid counters |
| 91 | enemy scout mines |
| 92 | `send_presents_cnt` |
| 93 through `92 + send_presents_cnt` | that many `Int32` present IDs |

Let `B = 93 + send_presents_cnt`. The tail is:

| Relative index | Field |
|---:|---|
| `B+0` | grenade03 |
| `B+1` | cheetos current |
| `B+2` | cheetos maximum |
| `B+3` | cheetos daily |
| `B+4..B+7` | quest 0 type string, current, maximum, money |
| `B+8..B+11` | quest 1 type string, current, maximum, money |
| `B+12..B+15` | quest 2 type string, current, maximum, money |
| `B+16` | can-replace flag |
| `B+17..B+25` | tank handgun, shotgun, rocket, gauss, minigun, magnet, acid gun, mine, RPG counters |
| `B+26` | enemy tank mines |

With `send_presents_cnt=0`, `B=93`, the tail occupies indices 93-119 and the
response has exactly 120 required fields. Empty quest-type strings are accepted.

Important safe-stub constraints:

- punishment field 54 must contain a triple such as `1;0;x`; `0;0;x` opens the
  ban/punishment window because the parser treats the first value `0` as active;
- use invariant decimal text for the float fields;
- `send_presents_cnt=0` avoids dynamic present IDs;
- an empty maps field at index 20 is parseable but is **not** known to be
  gameplay-complete because map access is derived from it.

### Device inventory, upgrades, and weapon families

The client's embedded metadata catalogue contains 220 `<Device>` IDs.
Cross-checking the metadata against the runtime/static object tables gives this
exact client boundary:

- 199 of the 220 IDs have a corresponding runtime/static object;
- 34 metadata entries are head/body mods;
- only 13 of those 34 mods are present in `StaticData.mods` and therefore usable
  without a client patch: `100033`, `100037`, `100038`, `100040`, `100041`,
  `100042`, `100043`, `100044`, `100046`, `100047`, `100060`, `100061`, and
  `100062`;
- the other 21 metadata-only mod IDs have no matching runtime/static object and
  are ignored by the stock client.

The current emulator does **not** report all 220 rows as owned. The server keeps
the complete catalogue for validation and shopping, while `<Device>` ownership
is account-specific. A new account owns the 18 first-level parts for Soldier,
Scout, and Tank:

```text
100001, 110000, 120001,
200001, 210001, 220001,
300001, 310000, 320001,
400001, 410000, 420001,
510000, 620001, 700001,
900001, 910000, 9920000
```

Additional rows appear only after a validated purchase.
Loadout saves reject unowned parts, wrong-class or wrong-slot parts, duplicated
physical IDs, unsupported classes, and non-zero legacy mod slots for which no
real shop product has been recovered.

The catalogue contains these 19 embedded `<WeaponUpgrade>` short IDs:

```text
1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 14, 15, 16, 17, 18, 19, 20, 21, 24
```

In this schema, presence means the account owns the upgrade and `active` means
it is equipped. A new account owns none. The stock client exposes no recovered
separate activation selector, so the current shop path marks a purchased
weapon upgrade active and opcode `6` includes only the account's active IDs.
This matters because upgrades alter runtime physics such as ricochet count.
The complete per-ID execution audit, including the distinction between a
visible add-on and a working server mechanic, is maintained in
[`docs/weapon-upgrades.md`](weapon-upgrades.md).

Across all classes, the base catalogue contains these 28 configuration
families:

```text
1|2|3|4|6|7|9|13|14|15|
1001|1002|1003|1004|1006|1007|1009|1013|1014|
2001|2002|2003|2004|2006|2007|2009|2013|2014
```

The stock shop builds a fixed 28-entry family array and dereferences every entry
without a null check. Every account therefore owns one base configuration for
all 28 families. Schema migration 5 added those rows to existing accounts;
migration 6 adds the Scout/Tank starter classes, loadouts, and devices without
overwriting customized data. The opcode `6` array is still always exactly ten
entries for the selected class, in original runtime order
`1,3,2,4,6,7,9,13,14,15` (with the class offset except for shared ID `15`). If
several purchased tiers belong to one family, the server selects the highest
owned tier rather than serializing every owned configuration.

The shipped `sharedassets3.assets` TextAsset named `weapons` contains 169
unique rows: 28 six-level weapon families plus `Punch00`. Each star level is an
independent row, not a value generated from a formula. The extracted source is
kept in `artifacts/analysis/weapon-configurations.original.json` and `.csv`;
the server embeds the normalized copy at
`src/Batla.Server/Data/weapon-configurations.json`.

The session snapshots the highest owned configuration for every runtime weapon
type. Its exact row controls authoritative damage range, headshot multiplier,
minimum firing interval, projectile/pellet limit, initial and maximum
ammunition, mine damage/radii, ricochet limit, and Tank RPG child-impact
reports. Scout runtime type `10` receives one additional ricochet only while
active weapon upgrade `21` is equipped. Active upgrades `18`, `19`, and `20`
multiply the selected projectile speed by exactly `1.2`, `2`, and `1.1` for
Scout type `1`, Tank type `7`, and Soldier type `5`. The shipped client
calculated those three values but returned the unmodified field; the guarded
client patch repairs that final return. Projectile speed and scatter drive the
stock client's local projectile representation. XML `power` is
retained for audit but has no managed-client read reference and is not the UI's
“Blast power” value.

The `UserRobot` palette is either a procedural texture filename or a named
style. The earlier placeholder `black` produced black robot silhouettes. The
hangar's two sliders generate exactly 25 free filenames from `0_0.png` through
`4_4.png`; those palettes require no purchase and give no statistics. A save is
accepted only when both numeric `pallet_color`/`pallet_scheme` fields are in
`0..4` and match the two filename indices. Longer, out-of-range, mismatched, and
lookalike filenames are rejected.

Named styles are shop products. Ownership is account-wide, while the equipped
`pallet` is stored independently in each class loadout. Buying a style therefore
does not activate its bonus, but the same purchase may be equipped on Soldier,
Scout, and Tank without being bought again. The shipped localization defines
these exact additive bonuses:

| Named style | Equipped bonus |
|---|---|
| `gansta` | Damage +2% |
| `glamur` | Speed +2% |
| `silver` | Defence +2% |
| `violet` | Damage +2%, Defence +2%, Speed +1% |
| `ninja` | Defence +5% |
| `military` | Damage +5% |
| `tan` | Speed +5% |
| `metalic` | Critical chance +5%, Ammo +1% |
| `matovaya` | Dodge +5%, Ammo +1% |

Only an owned named style can be saved. Unknown names and filename variants do
not fall back to the free palette path. The server accepts the client's
historical `pallete` spelling and emits the stored value as the `pallet` XML
attribute and opcode `6` string.

### Device- and style-derived robot statistics

`RobotDeviceStats` reproduces the additive bonuses from the embedded
`device_*_tooltip` data for all 186 normal parts and adds the equipped named
style from the table above. It sums physical configuration slots 0 through 5
(head, body, battery/turbine, arms, legs, and the class-specific additional
device). Cosmetic head/body mod slots and procedural palettes do not affect
statistics.

The detailed `/test/get_user_info.php` response now fills its numeric attributes
from that aggregate rather than returning zero placeholders:

| `UserInfo` attribute | Device aggregate |
|---|---|
| `defence` | `Defence` |
| `damage` | `DamagePercent` |
| `speed` | `SpeedPercent` |
| `crit` | `CriticalPercent` |
| `dodge` | `DodgePercent` |
| `fov` | `Zoom` |

`AmmoPercent` and `ShieldEnergy` are also aggregated. The opcode `6` horizontal
speed multiplier is `1 + SpeedPercent / 100`; the client's base horizontal speed
remains `8 * multiplier`. Opcode `6` special energy is the Scout aggregate's
`ShieldEnergy`, clamped to `Int16`; Soldier and Tank send zero for that field.

The shipped default local loadouts demonstrate the mapping. Speed below
includes `RobotDeviceStats.LegSpeedBonus`, a flat operator addition of 15
points to every pair of legs; the recovered values are 15 lower wherever the
loadout has legs at all:

| Class/loadout | Defence | Damage | Speed | Crit | Dodge | FOV | Ammo | Shield | Speed multiplier | Special energy |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Soldier default | 8 | 3 | 15 | 0 | 0 | 35 | 15 | 0 | 1.15 | 0 |
| Scout default | 0 | 0 | 30 | 0 | 0 | 25 | 0 | 50 | 1.30 | 50 |
| Tank default | 0 | 0 | 0 | 0 | 1 | 25 | 0 | 0 | 1.00 | 0 |
| Tank tier-10 smoke loadout | 28 | 10 | 20 | 0 | 30 | 50 | 0 | 0 | 1.20 | 0 |

The Tank has no leg family, so it is unaffected by that bonus and is now the
slowest class by a wider margin than the recovered values give it.

### Tank modules and combat-droid lifecycle

The Tank's seventh device family uses IDs `9920000` through `9920006`. The
following split is recovered from client metadata and constructors, not inferred
from the current emulator:

| ID | Verified client role |
|---:|---|
| `9920000` | empty/no-module selection |
| `9920001` | gunner combat droid; runtime shot type `150` |
| `9920002` | radar module |
| `9920003` | repair module; tooltip specifies `+1` HP and `+1` armor per second |
| `9920004` | cluster-on-death module; consumes opcode `48` visual data |
| `9920005` | rocket combat droid; runtime shot type `152` |
| `9920006` | white-noise module |

For physical droids `9920001` and `9920005`, opcode `6` contains a mandatory
`Int32` droid HP immediately after the droid ID. Omitting those four bytes shifts
the rest of `CreateRobot`; in this client that corrupts the Tank's movement/view
initialization and can leave W/A/S/D inactive while jumping still works. The
emulator therefore sends the selected combat-droid ID and its HP rather than
substituting `9920000`.

The exact server-to-client droid packets recovered from the stock parser are:

| Opcode | Payload after opcode | Verified recipient constraint |
|---:|---|---|
| `48` `LevelTankDronCluter` | `Int32 owner_id`, position vector, `Int32 seed` | room visual; the seed must be at least `1024` because the client ignores `0..1023` before applying modulo 1024 |
| `49` `UpdateDron` | `Int32 owner_id`, `Int32 hp`, position vector, aim vector | room state update; aim must remain finite and normalized because the client applies `Asin(aim.y)` |
| `50` `DronDamage` | no payload | owner-only hit cue |
| `51` `DronDead` | `Int32 owner_id` | owner-only; sending it to peers triggers a stock-client bug that overwrites their local droid HP |

No client writer was found for opcodes `48`-`51` or shot types `150`/`152`; these
events are server-authored. Their exact static client configurations are:

| Module | Shot type | Damage | Interval | Scatter | Speed | Inner/outer radius | Armor penetration | Physics power |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `9920001` | `150` | `8..16` | 640 ms | `3` | `150` | `2 / 3` m | `34%` | `2` |
| `9920005` | `152` | `7..13` | 750 ms | `0` | `50` | `2 / 3.5` m | `34%` | `3` |

Original droid HP, follow offset, target range, line-of-sight rule, and
target-selection algorithm are absent from the client build.

Current **emulator policy**, pending original-server evidence, defaults to:
`100` droid HP; a position `1.4` m to the owner's right and `1.2` m above the
owner; nearest enemy selection within `45` m for `9920001` and `55` m for
`9920005`; a `1` m actor hit envelope; and opcode `49` updates at 20 Hz. These
numbers are explicit `Gameplay:Tuning:CombatDroids` settings. Recovered walk-map
geometry is only an optional coarse compatibility gate and is disabled by
default. The default LOS gate uses the recovered static Unity scene-collider
catalogue. Damage uses the recovered type-`150`/`152` cadence, inclusive damage
range and armor penetration, and kills are credited to the Tank owner.
Broadcasting those exact shot types selects the client's recovered
speed/presentation. The separate incoming empty-target droid-ray compatibility
path intentionally has no scene-LOS proof.

Type `150` also reproduces the exact scatter calculation used by
`Game.spYxnrjselGL7nMTZf35Uu`: the 1,024-entry table decoded from the shipped
`Resources/random` TextAsset, `Rnd`'s step-by-three cursor, the deliberately
discarded first sample, and the following three spread samples. The opcode-`20`
unique ID is `dron-<owner>-<sequence>_<seed>`; the numeric suffix is the seed used
by the server and is always `>=1024`, because the client ignores smaller values
before taking modulo 1024. Type `152` has recovered scatter `0`, so neither the
client nor the server perturbs its normalized aim. The resulting server hit test
still uses a policy 1 m actor envelope and does not reconstruct projectile
flight, scene occlusion, or the configured inner/outer explosion radii.

The stock hit records have no droid object kind. For a one-projectile direct shot
with an empty opcode-`19` hit list, or a tracked shot whose accepted opcode `22`
contains an empty actor list, the emulator performs a policy ray test from that
shot's current origin/direction. It selects the nearest eligible enemy droid
inside a `0.4` m enclosing sphere derived from the shipped collider, capped at
300 m. Non-empty actor lists and multi-projectile direct shots are not reinterpreted.
The collider sphere, distance cap, empty-target inference, and absence of scene
LOS are emulator rules, not recovered original-server behavior.

Module `9920003` applies its exact tooltip rate once per second. Its old server
caps are unavailable and default to 100 HP/100 armor under
`Gameplay:Tuning:CombatDroids`. Module `9920004` broadcasts the exact
opcode-`48` shape on owner death. Its client-side presentation is deterministic:
the supplied seed creates exactly 18 bombs, each with normalized
`(1-2r, r, 1-2r)` direction, speed `9..12`, lifetime `2..4` seconds, gravity
`-7.8`, collision reflection damping `0.7`, and horizontal drag `0.1` per
second. Soldier, Scout, and Tank actor collision radii in that simulation are
`1.1`, `1.0`, and `1.341` metres. The client marks those bombs exploded but
does not emit a damage packet, so original damage geometry and values remain
unrecoverable. The emulator now applies a separately labelled, configurable
radial policy (`RadiusMeters`, maximum/minimum falloff damage, armor
penetration, and ally inclusion) after sending the exact visual packet.

Radar `9920002` and white noise `9920006` require no dedicated server opcode:
the selected module ID already travels in `CreateRobot`, while ordinary pose
replication supplies the changing actor/camera geometry. The recovered local
radar path lets its owner see enemy labels through level geometry, but not
through a live smoke sphere. The recovered local white-noise path affects a
viewer when a remote enemy carrying `9920006` is inside the viewer's 25-degree
forward cone; strength is `1 - angle/25`, and both scene LOS and smoke can
suppress it. The focused combat-effects smoke verifies both module IDs and the
absence of invented server status/damage packets. These paths are compatibility
reconstruction, not a claim that the configurable cluster damage is an
original-server formula.

The real-wire Tank-droid smoke selects `9920005` and verifies its unchanged
opcode-`6` ID plus mandatory HP, initial/ongoing room opcode `49`, type-`152`
opcode `20` and authoritative actor damage, repeated empty direct-hit rays down
to zero droid HP, owner-only opcodes `50`/`51`, a late-join zero-HP tombstone, and
the absence of ghost shots after death. The protocol-only suite independently
verifies known `Resources/random` values and an exact type-`150` spread vector;
the live-wire droid phase does not currently select `9920001`.

### Other exact backend path literals

Unless shown as an absolute URL, these are relative to the configured API/asset
base. Their presence and spelling are verified; response schemas not described
above remain unknown.

Server/account API:

```text
/server_ref.php
/server_ref.php?method=get_user_stats&uid=<uid>
/server_ref.php?method=get_user_stats&cheetos_get_dayli_bonus=1&uid=<uid>
/server_ref.php?method=get_user_devices&uid=<uid>
/server_ref.php?method=get_gamedata_xml
/server_ref.php?method=get_user_presents&uid=<uid>
/server_ref.php?method=check_preroll&uid=<uid>
/server_ref.php?method=cheetos_get_promo_present&uid=<uid>
/server_ref.php?method=cheetos_get_state&uid=<uid>
/server_ref.php?method=get_user_energy&uid=<uid>
/server_ref.php?method=get_users_info&ids=<ids>
/ref.php?method=check_pass&id=<room_id>
```

Profile, clan, rating, and persistence paths:

```text
/test/save_config.php?uid=<uid>
/test/save_class.php?uid=<uid>
/email_ac.php?change_email
/email_ac.php?get_email
/test/change_user_name.php
/test/get_clan_info.php?clan_id=<clan_id>
/test/cache/get_clan_rating_data.php?page=<page>
/upload_img.php
/test/cache/get_rating_data.php?league=<league>
/test/cache/get_rating_data.php?filter_name=<name>
/test/reg_new_user.php
/test/save_user_settings.php
/test/get_user_info.php?user_id=<user_id>
/test/mb_combat_results.php?user_id=<user_id>
/test/exp.php?uid=<uid>
/test/fb_login.php?id=<id>
/test/save_user_pic.php
/test/save_user_lang.php
/test/server_log_tmp.php
/testr.php
/test/cache/get_news.php?lang=<lang>
/test/xigsl.php
```

Legacy cheat logging is a direct absolute request:

```http
POST http://batla.ru/clien_cheat_log_v4.php
id=<user_id>
cheat=<text>
```

Static configuration literals used by `SteamStatic.UpdateXML`:

```text
http://batla-steam.geim.pro/test/xml/weapons.v
http://batla-steam.geim.pro/test/xml/levels.v
http://batla-steam.geim.pro/test/xml/devices.v
http://batla.geim.pro/test/xml/badwords.v
http://batla-steam.geim.pro/test/lang_ru.v
http://batla-steam.geim.pro/test/lang_ua.v
http://batla-steam.geim.pro/test/lang_en.v
```

## Lidgren UDP game protocol

### Client transport configuration

Source: `Game.hQfT69...`, token `0x060018A8`; connection entry point
`Game.d8eA2...`, token `0x060018A7`.

| Setting | Value |
|---|---:|
| Peer type | `Lidgren.Network.NetClient` |
| Application identifier | `unittests` |
| Maximum transmission unit | 512 bytes |
| Receive buffer | 262,144 bytes |
| Send buffer | 262,144 bytes |
| Connection timeout | 10 seconds |
| Accept incoming connections | `false` |
| Remote address | `IPAddress.Parse(server_host_ip)` |
| Remote UDP port | integer returned by room-host HTTP join |

The application byte layouts below are carried inside Lidgren messages. They are
not raw UDP payloads: Lidgren connection/framing, delivery channels, string length
encoding, and reliability must also match. The safest server implementation is to
reuse a compatible Lidgren build, preferably the implementation embedded in this
client, rather than hand-coding datagrams.

### Application auth: client -> server

Source: `Game.iDUAV...`, token `0x0600189E`. Delivery method is
`ReliableOrdered`.

| Order | Lidgren write | Meaning |
|---:|---|---|
| 0 | `Byte 0` | direction-specific auth opcode |
| 1 | `Int64` | internal account ID from Steam-login response index 0 |
| 2 | `String` | backend `uid` from login response index 1 |
| 3 | `Byte` | selected robot class |
| 4 | `String` | opaque global `Zkgwfl...`; default empty |
| 5 | `String` | opaque global `Hudn3...`; default empty |
| 6 | `String` | central matchmaking `sig` |
| 7 | `String` | room HTTP `game_token` |

The two empty strings, signature validation, and game-token validation are
unknown. Opcode `0` shares its numeric value with `NetFlag.TryEnterToRoom`; packet
meaning is direction/state dependent.

### Minimal server bootstrap packets

The client packet processor `Game.db4GCS...` (token `0x06001894`) begins every
application message with `ReadByte()` cast to `NetFlag`.

| Direction | Opcode | Exact payload after opcode | Status |
|---|---:|---|---|
| server -> client | 1 `EnterToRoom` | `Int32 network_id`, `Single server_time` | verified parser |
| server -> client | 25 `UserShortInfo` | `Int32 network_id`, `String display_name`, `String clan_name`, `String smile`, `Byte team/color`, `Byte joined` | verified parser and owner/remote wire smoke |
| server -> client | 26 `UsersStats` | `Single server_time`, `Byte player_count`, rows of `Int16 network_id`, three `Int16` stats, `Byte team`, `Single average_score`, `Int16 ping`; modes 2/3/4 then append two `Int16` team scores | verified parser; required to enable join buttons |
| server -> client | 5 `PlayerInvitation` | `Byte rob_fov`, `Byte robot_class` | verified parser |
| client -> server | 2 `TryEnterToGame` | `Byte team`: `0` neutral/DM, `1` blue, `2` red | verified writer, `ReliableOrdered` |
| server -> client | 6 `CreateRobot` | structure below | verified parser |
| client -> server | 29 `TryRespawn` | no payload | `ReliableOrdered`; accepted only while dead |
| client -> server | 30 `TryChangeTeam` | no payload | `ReliableOrdered`; modes 2/3/4, team 1/2 |
| server -> client | 31 `TeamChanged` | `Int32 network_id` | room broadcast; replacement opcode 6 applies the team |
| server -> client | 40 `EndGame` | no payload | exactly one `ReliableOrdered` packet per in-game session, including a late entrant before delayed disconnect |
| client -> server | 28 `LiveSignal` | no additional application fields observed | verified writer, `Unreliable` |

Each opcode `26` player row carries `frags`, `deaths`, and elapsed `time` in that
order. `StatsGUI.SetStat` (token `0x06000D75`) stores them as `player_frags`,
`player_death`, and `player_time`, and sorts the table by frags descending,
deaths ascending, then time. Its full signature is
`SetStat(name, clan_name, byte level, frags, deaths, time, ping, team,
average_score, id, robot_class)`: only `frags`, `deaths`, `time`, `ping`,
`team`, and `average_score` come from this packet - the name, clan, **level**,
id, and class are read from the client's existing actor object, so a row can
only appear for a network ID the client already has an actor for (that is, one
it has received `CreateRobot` for), and the level shown is `CreateRobot`
field 7. `player_death` is also the ascending tie-breaker after frags. The shipped English localization
mistakenly labels that death column `Kills` (`lang_en` key
`unity_st_death`), while the Russian localization correctly says `Смерти`.
The client patch changes only the English label to `Deaths`; the wire order and
self-death accounting remain unchanged.

Sending opcodes 1, 25, 26, and 5 before accepting opcode 2 is the verified minimal
bootstrap plan. Opcode 26 must precede the invitation: its handler sets the private
client-ready flag checked by all three join-button methods. A successfully decoded
local opcode 6 sets the client join state to 2; no server opcode 3 is required on
this path.

The round clock starts on the first accepted opcode `2` `TryEnterToGame`. Room
selection, transport connection, application auth, and invitation alone do not
start it.

Actor creation is scoped by the emulator's room ID, not merely by a shared
level/mode pair. The joining actor's
`UserShortInfo`/`CreateRobot` is broadcast to all active peers, and the new peer
receives the same pair for every existing actor. A valid post-death respawn
broadcasts the replacement `CreateRobot` to owner and remote peers; the owner
alone receives its local inventory initialization. Opcode `32` removes the actor
from remote clients when its Lidgren connection leaves. The `smile` string comes
from the selected class loadout rather than a server default.

### `CreateRobot` payload

The packet processor consumes `network_id`, then calls
`tZgGRKsU81rn9578C7N9DtZ5zNj60.jOgt...` (token `0x06001944`) for the remaining
fields.

| Order | Type | Meaning/status |
|---:|---|---|
| 0 | `Byte` | opcode `6` |
| 1 | `Int32` | network ID |
| 2 | `Int32` | random-table seed; must be in `0..1023` because client `Rnd` indexes a 1024-value table directly |
| 3 | `Int64` | robot/account object ID |
| 4 | `Byte` | robot class |
| 5a | `Int32` | only when class is 3: selected Tank module/droid ID `9920000..9920006` |
| 5b | `Int32` | only when the wire droid ID is `9920001` or `9920005`: mandatory droid HP; current emulator initial value `100` is policy, not a recovered original maximum |
| 6 | `Byte` | opaque `tJv...` field |
| 7 | `Byte` | **player level.** The packet parser copies this actor field straight into the `byte level` parameter of `StatsGUI.SetStat` (token `0x06000D75`), which stores it as `StatsGUIUser.player_level` for the scoreboard row |
| 8 | `String` | visual configuration |
| 9 | `String` | palette/texture value |
| 10 | `Int32` | upgrade count `N` |
| 11 | `N * Int32` | upgrade/device IDs |
| 12 | `String` | third opaque text/config field |
| 13 | `Int16` | HP |
| 14 | `Int16` | armor |
| 15 | `Int16` | Scout `ShieldEnergy` from equipped devices; zero for Soldier/Tank |
| 16 | `Byte` | current weapon |
| 17 | `Byte` | current shooting state |
| 18 | `10 * Int32` | weapon IDs for slots 1, 3, 5, 7, 10, 11, 12, 13, 14, 15 |
| 19 | `Single` | horizontal speed multiplier `1 + device SpeedPercent / 100`; base speed is `8 * value` |
| 20 | `Byte` | quick-respawn flag (`0` uses the normal delay) |
| 21 | `Byte` | enables reduced air steering after an external jump/burst |
| 22 | `Byte` | team |
| 23 | `Byte` | active super bonus (`0` Quad, `1` Regen, `255` none) |
| 24 | `Single` | remaining super-bonus time |
| 25 | `Byte` | second-machinegun flag/value |
| 26 | `Byte` | only when class is 2: Scout shield state |
| 27 | `Single` | energy-shield start-time anchor |
| 28 | snapshot | format below |

These ten values are weapon-configuration IDs, not the fixed pickup/shot-type
byte. The base class-aware arrays, in the parser's runtime slot order
`1, 3, 5, 7, 10, 11, 12, 13, 14, 15`, are:

| Robot class | Ten `CreateRobot` weapon-configuration IDs |
|---:|---|
| 1 Soldier | `1, 3, 2, 4, 6, 7, 9, 13, 14, 15` |
| 2 Scout | `1001, 1003, 1002, 1004, 1006, 1007, 1009, 1013, 1014, 15` |
| 3 Tank | `2001, 2003, 2002, 2004, 2006, 2007, 2009, 2013, 2014, 15` |

Reusing the Soldier configuration IDs for Scout or Tank selects the wrong
projectile/cadence implementations even though all three classes share the same
ten wire slots. For every slot the current emulator selects the highest
account-owned tier in that class family and always keeps shared BFG configuration
`15` in the tenth slot. Serializing every owned tier changes the array length and
shifts the following physics fields. Active upgrade ownership/equipment is
documented in the HTTP device section above.

After each owner-local `CreateRobot` (initial join, team switch, or respawn), the
server sends four opcode `8` records with absolute runtime counts and
`auto_switch=0`. The values for runtime IDs `50`, `51`, `52`, and `55` come from
the account's persistent inventory; all are zero on a new account and accepted
use decrements the stored count atomically. Remote actor copies do not receive
these owner-only packets.

Snapshot decoder `Game.jetd...` (token `0x060018AB`) consumes:

```text
Int32 tick
Byte bit_state
Single inverse_view_x, inverse_view_y, inverse_view_z
Single position_x, position_y, position_z
```

For the initial server snapshot, `tick = floor(serverGameSeconds * 20)`. The same
monotonic game clock supplies the `server_time` values in opcodes 1 and 26. The
client negates the first vector before assigning the camera forward direction, so
the server writes the inverse of the scene spawn view vector.

It is followed by the component list decoder `Game.mFK...` (token `0x060018AC`):

```text
Byte component_count
repeat component_count times:
    Byte NetTypes discriminator
    discriminator-specific payload
```

The initial bootstrap uses `bit_state=0` and one component with discriminator `0`
(`DAbsZouox8HsnVBoZ8cG`):

```text
Single velocity_x, velocity_y, velocity_z = 0, 0, 0
Byte external_jumper_state = 0
Single tank_burst_cooldown = 6
Single airborne_time = 0
```

This component applies gravity (`velocity_y -= 0.7` per 50 ms tick), jumping
(`velocity_y = 7 * class_jump_multiplier`), air control, landing, and jump pads.
Every predicted snapshot clones the previous component list, so component type
`0` is mandatory in the initial snapshot. Omitting it permanently disables the
client's vertical-physics path. The corrected bootstrap has been live-tested for
falling and jumping on level 5.

### Initial spawn catalog

The shipped `physics_bytes` payloads contain 393 serialized `SpawnPoint` records
across the 21 gameplay scenes. The emulator preserves every recovered position,
team byte, and world-space transform-right vector instead of choosing one point
per map. `BatlaWorld.Load/GetRandomSP` raises each scene marker by one metre, so
the catalog stores `(x, y + 1, z)` and uses the right vector as the scene view.
The server negates that view on the wire as described above.

Exact transforms are present for level IDs `5`, `6`, `7`, `8`, `11`, `12`, `13`,
`14`, `17`, `18`, `23`, `25`, `26`, `27`, `29`, `30`, `31`, `34`, `40`, and
`45`. Hidden level `15` is unfinished and contains no `SpawnPoint`; its QA room
uses a safe inferred central spawn. Other unknown IDs use a conservative
`(0, 6, 0)` wire-position fallback: its synthetic source position is `(0, 5, 0)`
and receives the same `Y + 1`, with view `(0, 0, -1)`.

Each live `(room, level, mode, effective team)` pool owns a randomized shuffled
bag. Every eligible point is used once before reshuffling, and the first point of
a new bag cannot equal the previous bag's last point. DM selects neutral team-0
records. For TDM, CTF, and KOTH, a requested team-1/team-2 pool is used only if
the scene contains at least one record for both teams; otherwise both teams use
one shared neutral bag. If malformed/custom data has no eligible neutral record,
the compatibility fallback considers all records. Room teardown discards its
bags.

Level 23, `City on the Table 2`, illustrates why the complete-pair rule matters:
its 29 records contain 28 neutral points and one unmatched blue point. DM and
TDM therefore both draw from all 28 neutral points rather than repeatedly
starting at the single blue marker.

The live-tested level-5 entry is:

```text
physics_bytes position = (11.340953, 11.044346, 27.424112)
wire position          = (11.340953, 12.044346, 27.424112)
view     = (0, 0, -1)
wire inverse_view = (0, 0, 1)
```

### Recovered static Unity scene colliders

The coarse `physics_bytes` walk map is not the geometry queried by
`BatlaWorld.Raytrace`. A separate reproducible extractor now reads every
enabled, non-trigger `MeshCollider` and `BoxCollider` from all 21 shipped
playable scenes, follows the complete active Transform hierarchy, retains the
Unity layer, resolves external mesh references, applies non-uniform scale, and
cooks convex sources to their geometric convex hull.

The generated static catalogue contains 3,975 collider instances, 268 mesh
variants, 125,218 vertices, and 124,175 triangles. It includes the 55
`BoxCollider` components used by hidden level 15 and skips 28 `MeshCollider`
components whose serialized `sharedMesh` is null. Per-mesh and per-level BVHs
provide finite segment and Unity-style ray queries. Gameplay raycasts use the
recovered mask `1` (Unity layer zero).

This geometry is exact for the scenes' serialized initial transforms. A small
number of colliders have an `Animation` ancestor; the emulator does not
simulate their time-varying transforms, so only their initial pose is
authoritative.

The real-wire smoke checks distinct level-5 neutral points for two simultaneous
DM actors and the exact level-8 blue/red pools. It also boots level 34 in TDM,
switches team through opcodes `30`/`31`, and confirms that both teams use one
shared neutral bag because the scene does not provide complete team pools.

### Client `UserSnapshot` and pickup claims

The unmodified client opcode `52` writer uses `UnreliableSequenced` delivery and
writes:

```text
Byte 52
Int32 tick
Byte input_state
Single view_x, view_y, view_z
Byte pickup_count
repeat pickup_count times:
    Int32 object_id
    Int32 previous_tick
    Int32 current_tick
```

The verified input bits are `0x01` forward, `0x02` backward, `0x04` left,
`0x08` right, and `0x10` jump. The final byte is a count of pickup-crossing
records, not a movement-component count. Each record says that the client's
predicted segment from `previous_tick` to `current_tick` crossed the one-metre
pickup sphere for `object_id`. The client retries an unacknowledged crossing only
after more than one second.

The hash-guarded client patch optionally appends the local actor position as
three `Single` values after the stock pickup loop. The server accepts either the
legacy empty tail or exactly this finite 12-byte extension; any other trailing
shape is rejected. The extension is an emulator compatibility channel used for
mine/shield/droid headless geometry and death-plane checks, not an
original-server field. Only a strictly newer tick may replace the stored pose;
pickup claims are still evaluated independently so a retried same-tick claim is
not lost.

For every strictly newer finite extended pose from a live in-game actor, the
emulator sends opcode `54` `SnapshotSync` to every other in-game connection
with the same room ID. Delivery is `UnreliableSequenced`, sequence channel `0`:

```text
Byte 54
Int32 network_id
Int32 tick
Byte input_state
Single view_x
Single view_y
Single view_z
Single position_x
Single position_y
Single position_z
```

The owner is excluded. Stale snapshots, legacy packets without the position
extension, dead actors, and an out-of-bounds pose that causes death are not
relayed. During spawn grace the accepted stored spawn position is relayed
instead of a delayed invalid pose. Movement remains client-predicted rather
than input-simulated, but the server validates its timeline, horizontal and
vertical budgets, and straight-line crossing of the recovered static Unity
colliders before relaying or granting geometry-dependent authority.

The stock client initializes its movement clock from the `EnterToRoom`
`server_time`, advances/smooths that client-side value, and serializes
`floor(time * 20)` as the movement tick. It can therefore begin sending
slightly ahead of or behind the authoritative room clock while entering the
scene. When the server sends `EnterToRoom`, it stores the exact client-clock
seed from that packet together with the monotonic server send time. On the
session's first `TryEnterToGame`, after starting the room match clock, it
extrapolates the seed by the elapsed loading time and installs the result as a
provisional client-minus-match offset. The seed is trusted, but the derived
offset cannot yet be final: packet delivery latency and any Unity pause during
scene loading are not observable at the server. A legacy snapshot has no
physical pose with which to validate the estimate, so it may use the
provisional offset temporarily for stock-client pickup claims.

The initial `CreateRobot` snapshot and the authoritative spawn inserted into
pose history use the same raw client-clock basis,
`floor((match_time + offset) * 20)`, rather than mixing match-clock ticks with
later client ticks. Respawn and team-change resets preserve both the current
offset and its confirmed/provisional state because neither operation resets
the stock client's clock.

The first physically accepted extended pose derives its own candidate offset,
`snapshot_time - current_match_time`. The candidate is eligible only if it is
within `MaximumSnapshotAgeSeconds` of the provisional estimate or, as the
ordinary no-anchor fallback, within that same window of zero. It is committed
and marked confirmed only after the pose passes finite-coordinate,
death-plane, horizontal/vertical budget, and static-collider checks. This lets
the physical packet boundedly correct delivery/pause error in the provisional
estimate. A malformed or huge tick fails the candidate bounds, while a
timeline-plausible but physically rejected pose never confirms the offset.
Both provisional and confirmed alignment retain the configured past-age and
future-lead checks; neither tolerance is widened.

A confirmed offset is additionally **not permanent**, because the stock client
does not keep a fixed clock relationship. Live-session log analysis on
2026-07-24 recovered two behaviors: the client continuously smooths its
movement clock toward the `server_time` values it receives (observed at
roughly `0.07-0.11 s/s`; both drifting sessions converged monotonically to a
raw client-minus-match delta of zero), and an engine pause (focus loss, load
hitch) shifts the clock by the pause duration. Either eventually moves the
real offset past the combat rewind bound (damage to/from that actor silently
fails closed) and then past the snapshot-age window (the actor freezes for
everyone else until rejoin). The emulator therefore re-anchors: every
extended pose - accepted or out-of-timeline - reports its candidate offset,
and once `ClockPauseReanchorConsecutivePoses` consecutive candidates leave the
arming envelope while agreeing within
`ClockPauseReanchorMaximumStepSeconds` (default `0.15 s`) of the previous
candidate, the offset is re-bound to the newest of them and logged.

The arming envelope is deliberately asymmetric, matching the window it
protects. A candidate arms a run when it is more than
`ClockReanchorErrorThresholdSeconds` (default `1 s`) in the past or more than
`ClockReanchorFutureErrorThresholdSeconds` (default `0.1 s`) in the future.
The 2026-07-25 live incident showed why: combat allows `1.5 s` of rewind but
only `SnapshotEndpointToleranceSeconds` of future lead, so a client clock
running ahead by anything between that tolerance and the symmetric one-second
threshold dropped `51` of `58` shots as implausible origin - with no
hit-registration line at all - while the symmetric gate cleared the re-anchor
run on every pose, making the state unrecoverable. The per-step bound replaced
a run-wide spread bound for the same class of reason: while the client clock
catches up, its candidate ramps monotonically, so any fixed span is exceeded
and the run restarts forever. One 20 Hz tick per emitter iteration is the
recovered fact that bounds a legitimate per-pose step; the configured value is
three tick periods of jitter allowance and is emulator policy.

The age/future acceptance windows are
unchanged; a forged one-off huge tick cannot sustain the consistent run, and
a re-bound session still passes every movement-budget/collider/death-plane
check before any pose is accepted or relayed. The smoothing rate and exact
client smoothing mechanism remain a log-recovered observation, not yet a
decompiled client constant.

After alignment, a live pose is accepted only when its 20 Hz tick is within the
configured past age/future-lead bounds and strictly newer than the last
accepted tick. The horizontal allowance is
`min(HardViolationDistance, InstantAllowance + NormalHorizontalSpeed * elapsed)`;
the vertical allowance uses the corresponding
`VerticalHardViolationDistance`, `VerticalInstantAllowance`, and
`NormalVerticalSpeed` values. Elapsed time is capped at `MaxElapsed`. Rejected
movement poses consume their transport tick, but an out-of-timeline tick
(including `Int32.MaxValue`) is not consumed and therefore cannot poison the
session permanently. Rejected poses are neither relayed nor allowed to claim
pickups or KOTH occupancy. The death-plane test runs first, preventing a
horizontally displaced fall packet from evading environmental death.

After the configured number of consecutive violations (three by default), the
server sends the owner one reliable ordered opcode `55` `OwnerResync` using the
last accepted pose:

```text
Byte 55
Int32 network_id
Single match_time
Int32 tick
Byte input_state
Single view_x
Single view_y
Single view_z
Single position_x
Single position_y
Single position_z
Byte component_count = 1
Byte component_type = 0
Single velocity_x = 0
Single velocity_y = 0
Single velocity_z = 0
Byte external_jumper = 0
Single tank_jerk_cooldown = 6
Single airborne_time = 0
```

The client decoder semantics and component-0 layout above were recovered from
the shipped assembly. Opcode `53` `PosSync` is intentionally not emitted:
its decoder clears and replays historical movement-component state, which
cannot be reconstructed safely without an authoritative physics history.

The emulator accepts a pickup record only for an active object in the player's
level, with `previous_tick >= 0`, `current_tick > previous_tick`, and
`current_tick` within one tick of the enclosing packet tick. Legacy snapshots
still provide no position, so their pickup claims receive monotonic-tick rather
than authoritative distance validation. The current patched-position path also
does **not** compare the accepted player position/segment with the marker before
granting a claim. Consequently an authenticated modified client that knows an
active object ID can request it remotely; server-side proximity/segment
authority remains a concrete hardening TODO. Full input/rigidbody simulation
and historical movement-component reconstruction are still unavailable for
safe opcode `53` correction; static-scene crossing validation and opcode `55`
resync semantics are implemented.
No standalone opcode `39` pickup writer was found in this Steam build even
though `TryPick` remains in the enum.

The focused `--movement-sync` UDP smoke deliberately waits 650 ms between
`EnterToRoom` and `TryEnterToGame`, then makes a legacy opcode-`52` weapon
pickup (without the optional position tail) the first post-entry action. The
test requires ownership, initial ammo, and opcode `35` `PickableDel` on both
peers within 500 ms using the provisional entry offset. It also verifies that
the initial `CreateRobot` tick is on that raw client-clock basis. A forged huge
tick and a timeline-plausible but physically invalid pose must not confirm the
estimate. After an additional delay, a physically valid pose whose candidate
is far from the provisional estimate but still inside the normal fallback-age
window corrects and confirms it. With `MaximumSnapshotAgeSeconds` narrowed to
0.50 s for this smoke, the next tick relays only if that correction persisted;
retaining the original provisional estimate would reject it as stale.

### Recovered per-scene death planes

Every decoded `physics_bytes` blob stores one `BatlaWorld.dp_y` immediately
before its optional walk-map data. On 20 scenes its IEEE-754 value is bit-identical
to the root `DeathPlane` transform Y. These objects have no collider or trigger;
the old client loads `dp_y` but never reads it, which makes the death decision an
original server responsibility. Level 15 has no `DeathPlane` and stores a NaN
sentinel.

| Level | `dp_y` | Level | `dp_y` |
|---:|---:|---:|---:|
| 5 | `4.108284` | 6 | `1.82885742` |
| 7 | `-12.8167419` | 8 | `-6.53495026` |
| 11 | `-25.8475075` | 12 | `-22.2166595` |
| 13 | `-6.45108414` | 14 | `-4.85931396` |
| 15 | `NaN` (disabled) | 17 | `-158.226166` |
| 18 | `-64` | 23 | `-12.3447571` |
| 25 | `-22.1772232` | 26 | `-25` |
| 27 | `-39.1172485` | 29 | `-75` |
| 30 | `6` | 31 | `-25` |
| 34 | `-31.6000004` | 40 | `15.5692673` |
| 45 | `-13.3000002` |  |  |

For a finite extended opcode-52 pose, the emulator applies the strict policy
`player_y < dp_y`. The boundary itself is safe; unknown levels and the level-15
NaN fail open. Entry, team replacement, and respawn initialize the server pose
to the chosen spawn and grant a one-second death-plane grace. Older pose ticks
cannot kill a newly respawned actor.

Environmental death bypasses weapon modifiers, shield, armor, and dodge: HP
becomes zero, deaths increase once, frags/team score do not change, owned
transients and a carried flag are cleaned up, and normal respawn remains
available. The lost service's fall-specific cause fields were not recoverable,
so `killer_id = victim_id`, shot type `0`, and zero impact impulse are documented
emulator policy. `UsersStats` is deliberately sent before `Death` for a
self-death because the stock client checks `IsFirstBlood()` before checking
`killer == victim`; this prevents a false First Blood cue without suppressing a
real enemy First Blood.

### Pickable object lifecycle

Server opcode `33` `PickableAdd` uses `ReliableOrdered` delivery:

```text
Byte 33
Byte type
Int32 object_id
Single position_x, position_y, position_z
if type == 4 (Weapon):
    Byte weapon_id
    Int16 ammo
else if type == 5 (SuperBonus):
    Byte variant              # 0 Quad, 1 Regen
```

The type values consumed by this client are `0` None, `1` HP box, `2` armor box,
`3` flag, `4` weapon, and `5` super bonus. Opcode `34`
`PickableUpdatePosition` is `Int32 object_id` followed by three position
`Single`s.

The stock parser resolves the collector only when the picker network ID is not
`-1`: `if (picker != -1) { marker.collector = FindActor(picker); }` before the
removal call. `-1` is therefore the client's own "removed without a collector"
sentinel, and the emulator uses it when a transient combat drop expires. Any
other value would either attach a live robot to the marker and fire a phantom
pickup effect, or resolve to null.

Server opcode `35` `PickableDel`, also `ReliableOrdered`, removes the shared
object and identifies its collector:

```text
Byte 35
Int32 object_id
Int32 picker_network_id
if the object is a SuperBonus:
    Byte variant
    Single remaining_duration
```

For a pickup effect, the client then consumes these server updates:

| Opcode | Payload after opcode | Scope in the emulator |
|---:|---|---|
| 7 `UpdateWeapons` | `Byte weapon_id`, `Byte ownership_or_count` | collector only |
| 8 `UpdateAmmo` | `Byte runtime_id`, `Int16 amount`, `Byte auto_switch` | collector/owner only; weapon values are deltas, runtime IDs >= 50 are absolute counts |
| 9 `UpdateHP` | `Int32 player_id`, absolute `Int16 hp`, `Int16 armor`, `Int16 special_energy`, `Byte damage_fx` | broadcast |

HP and armor use opcode `9`; a weapon pickup uses opcode `7` when ownership is
new and opcode `8` for its ammo delta. A super bonus carries its variant and
remaining effect time directly in opcode `35`, so sending opcode `10` as well is
not required for this pickup path. The emulator retains that variant and its
server-side expiry while the player session is alive. A later `CreateRobot`
therefore carries the same variant and the actual remaining time, so late
joiners reconstruct the effect instead of seeing `255 / 0`. This is state
synchronization plus an explicit emulator balance policy, not a claim about
the lost server. By default Quad multiplies the owner's final authoritative
outgoing damage by `2`, after ordinary equipment/critical/defence resolution.
Regen broadcasts absolute opcode-`9` updates for `+5 HP` once per second,
capped at `100 HP`; cause `0` avoids hit effects. Duration (`30 s`), marker
respawn (`60 s`), initial variant, multiplier, healing amount/cadence, and HP
cap are configurable under `BatlaServer:Gameplay:SuperBonus`. Expiry is
canonicalized to variant `255`, remaining time `0`, and no pending Regen tick.

For weapon markers, scene `ammo == 0` means a whole weapon. The first successful
whole-weapon pickup sends ownership opcode `7` followed by the selected robot
class's embedded `bullets_cur` value in opcode `8`. The corresponding base
`bullets_cur / bullets_max` rows are:

| Runtime type | Soldier | Scout | Tank |
|---:|---:|---:|---:|
| 1 | 0 / 0 | 0 / 0 | 0 / 0 |
| 3 | 20 / 50 | 30 / 60 | 10 / 20 |
| 5 | 15 / 50 | 50 / 100 | 30 / 50 |
| 7 | 15 / 50 | 10 / 30 | 30 / 80 |
| 10 | 50 / 150 | 25 / 50 | 80 / 240 |
| 11 | 75 / 150 | 10 / 40 | 50 / 100 |
| 12 | 50 / 200 | 50 / 200 | 50 / 150 |
| 13 | 5 / 15 | 5 / 15 | 5 / 15 |
| 14 | 15 / 50 | 20 / 60 | 2 / 4 |
| 15 | 3 / 5 | 3 / 5 | 3 / 5 |

This pairing is required because ownership alone does not make a finite-ammo
weapon selectable while its ammo remains zero. If that weapon is already owned,
the whole-weapon marker is still collectible and sends only opcode `8`. Its
delta is 90% of the regular scene ammo-box amount, rounded down:

| Runtime type | Regular box | Repeated whole weapon |
|---:|---:|---:|
| 3 | 10 | 9 |
| 5 | 10 | 9 |
| 7 | 5 | 4 |
| 10 | 25 | 22 |
| 11 | 35 | 31 |
| 12 | 25 | 22 |
| 13 | no scene box; initial load 5 | 4 |
| 14 | 10 | 9 |
| 15 | no scene box; initial load 3 | 2 |

The original service-side repeat table is unavailable; this is the emulator's
explicit reconstruction policy. The uncommon type-3 scene boxes containing 25
rounds do not change its regular-box baseline of 10.

A marker with `ammo > 0` is an ammo box: the server accepts it only when that
weapon is already owned, caps its delta at the class-specific `bullets_max`, and
sends only opcode `8`. Ammo can never unlock a weapon. Any ammo or whole-weapon
marker remains available instead of being consumed when the player's
class/device-adjusted maximum has already been reached.

On a combat death, the emulator also creates a transient whole-weapon marker
for the weapon that the victim was holding. It uses opcode `33`, type `4`,
`ammo = 0`, a per-room unique object ID allocated from `9_000_000`, and the
victim's last accepted finite in-bounds position. The stock client therefore
renders the weapon model through the same `WeaponInGame.CreateVisualModel`
branch as a scene whole-weapon marker.
The ammunition-free starter (runtime type `1`) is not dropped. A death caused
by crossing a scene death plane also produces no weapon marker, because the
reported position is outside the reachable play space.

The dropped marker is room-authoritative and is replayed to players who join
before it is collected. It is one-shot rather than a scene respawn marker:
successful collection broadcasts opcode `35` and removes it permanently from
that room. An uncollected drop remains until collection or world reset. Its
inventory effect deliberately reuses the whole-weapon rules above: a player who
does not own the weapon receives ownership plus the class-specific initial
load, while an existing owner receives the reconstructed 90%-of-a-box delta.
The stock death message does not create this object by itself; the separate
opcode-`33` marker is required. The drop lifetime and ammo policy are explicit
emulator policy because the discontinued service implementation is unavailable.

The same recovered initial/maximum table is enforced when opcode `19` is
accepted. The ammunition-free starter succeeds without a counter; every other
owned weapon consumes one unit per accepted trigger packet, not once per pellet,
and an empty or unowned weapon is rejected before relay/damage. The stock client
already decrements its local HUD on firing, so the server does not echo an opcode
`8` for each shot. The ammo values and opcode layouts are recovered facts;
trigger-level server enforcement is the emulator's authority policy because the
original service implementation is unavailable.

Four standard handheld inventory entries are present in `UserDevices` and map to
the runtime wire:

| HTTP `Inv item_id` | Runtime opcode-8 ID | Meaning | New-account count |
|---:|---:|---|---:|
| `10000` | `50` | fragmentation | 0 |
| `10001` | `51` | flash | 0 |
| `10002` | `52` | smoke | 0 |
| `10003` | `55` | cocktail | 0 |
| `10004` | none | disabled special slot | 0 |
| `10005` | none | disabled special slot | 0 |

Counts are persistent account inventory, not per-spawn constants. An accepted
runtime use of `50`, `51`, `52`, or `55` atomically consumes one corresponding
item. `CreateRobot`, respawn, and rejoin send the stored remaining amounts, so a
server restart does not refill them. Shop purchases add the server-catalogue
quantity.

The guarded client patch hooks the owner-only type-50 explosion wrapper and
emits versioned opcode `58` with the exact impact position and actors selected
inside its 6-unit sphere. The server enforces the two-second cadence, a non-empty
unique ID, exact-once impact, inventory consumption, base damage `50`, and `34%`
armor penetration. If the server has a target pose it independently rejects
targets beyond 6 metres; a legacy target without a pose retains the explicit-list
compatibility path. Fragmentation includes the owner and allies and has no
recovered team or line-of-sight exclusion. The stock projectile detonates on a
collision or its 2.5-second fuse.

Types `51`, `52`, and `55` also require unique IDs and consume their persistent
inventory once, but correctly produce no HP/status packet. Their authoritative
network responsibility ends at the ordinary opcode-`20` shot relay:

- flash `51` is fully client-local. Its recovered test uses a 32-metre radius,
  a 60-degree view gate with an inner 30-degree branch, and a scene linecast
  mask of `~40144896`; the local blindness accumulator is multiplied by `1.4`
  and capped at 7 seconds;
- smoke `52` is fully client-local. Its sphere radius is
  `min(age / 25 * 26, 26)` and it becomes inactive at age 26 seconds; that same
  live sphere occludes label/aim/radar presentation;
- cocktail `55` instantiates `grenade_55_exp` and selects/plays its glass
  sound. No stock HP, status, or fire-lifetime writer exists, so the emulator
  deliberately does not fabricate one.

The stock type-55 classifier and remote opcode-20 gate omitted the cocktail; the
hash-guarded patch repairs both, so its ID and visual relay remain aligned
without inventing fire damage. Scene-only runtime types `53` and `54` are not
inventory grenades and are rejected instead of becoming free shots. The
`--grenade-matrix` UDP test buys all four products, checks depletion/rejoin
counts, replay rejection, the exact type-50 radius and damage, and the three
no-damage rows. The focused `--combat-effects` test additionally checks
51/52/55 propagation together with radar/white-noise module IDs. Type-13 mines
use the separate server-owned lifecycle documented below.

The Unity scene catalog contains 1,083 markers across all 21 shipped gameplay
scenes: 291 HP boxes, 218 armor boxes, 553 weapon markers, and 21 neutral
super-bonus markers. Scene object IDs are the marker `MonoBehaviour` path IDs.

| Level ID | HP | Armor | Weapon | Super | Total |
|---:|---:|---:|---:|---:|---:|
| 5 | 4 | 5 | 12 | 1 | 22 |
| 6 | 8 | 4 | 6 | 1 | 19 |
| 7 | 24 | 26 | 60 | 1 | 111 |
| 8 | 10 | 6 | 23 | 1 | 40 |
| 11 | 7 | 8 | 12 | 1 | 28 |
| 12 | 22 | 16 | 22 | 1 | 61 |
| 13 | 18 | 12 | 37 | 1 | 68 |
| 14 | 8 | 8 | 26 | 1 | 43 |
| 15 | 6 | 6 | 10 | 1 | 23 |
| 17 | 34 | 19 | 66 | 1 | 120 |
| 18 | 18 | 20 | 50 | 1 | 89 |
| 23 | 32 | 34 | 85 | 1 | 152 |
| 25 | 12 | 4 | 19 | 1 | 36 |
| 26 | 0 | 1 | 0 | 1 | 2 |
| 27 | 10 | 8 | 15 | 1 | 34 |
| 29 | 14 | 12 | 8 | 1 | 35 |
| 30 | 0 | 0 | 0 | 1 | 1 |
| 31 | 14 | 6 | 29 | 1 | 50 |
| 34 | 28 | 8 | 37 | 1 | 74 |
| 40 | 6 | 5 | 13 | 1 | 25 |
| 45 | 16 | 10 | 23 | 1 | 50 |
| **Total** | **291** | **218** | **553** | **21** | **1,083** |

HP (`+25`) and armor (`+50`) values and their 30-second respawn come from scene
data. The emulator currently applies a 30-second weapon respawn and a 60-second
super-marker respawn as policy; a respawned super marker alternates Quad/Regen,
and its effect duration is currently 30 seconds.

The real-wire UDP smoke test has completed the level-5 sequence: all 22 opcode
`33` objects were decoded, a whole rocket-launcher crossing was sent in opcode
`52`, and the test received matching opcode `35`, opcode `7`, and the exact
15-round opcode `8` initial load. A live client renders the scene objects and
sends HP/weapon crossings; collected objects disappear and respawn.

The current UDP smoke also parses all three class `CreateRobot` payloads. It
checks `N = 0`, the exact weapon-configuration array and `0_0.png` palette for
each class; Soldier speed/special `1.00/0`; Scout `1.15/50`; and a saved tier-10
Tank retaining selected wire ID `9920005`, followed by its mandatory HP `100`,
speed `1.20`, and special energy zero. The HTTP smoke independently checks that
this Tank loadout produces `UserInfo` stats `28/10/20/0/30/50`. Separate
two-client regressions verify that procedural `4_3.png` and named `gansta`
palettes reach both their owners and remote peers in opcode `6`, and that a
non-default equipped smile reaches both perspectives in opcode `25`.

### CTF flag lifecycle

Each CTF `FlagPoint` is exposed through two coordinated reliable-ordered server
messages. Opcode `17` carries logical/display state:

```text
Byte 17
Byte team                  # 1 blue, 2 red
Byte state                 # 0 at base, 1 carried; state 2 is not emitted
Byte forced_return_cue     # 1 forced return, otherwise 0
Int64 carrier_internal_id  # nonzero only while state == 1
Single position_x, position_y, position_z
```

The same base position is an opcode `33` `PickableAdd` marker with type `3` and
no type-specific trailing fields. Initial join sends both flags at state `0`
with cue/carrier zero, followed by their active type-3 markers.

Flag contact uses the ordinary pickup records embedded in client opcode `52`;
there is no separate CTF pickup request. A valid enemy-marker claim performs the
following broadcast sequence:

1. opcode `35` `PickableDel` removes the marker and names the picker network ID;
2. opcode `17` state `1` attaches the flag to the carrier internal user ID;
3. a later opcode `52` claim against the carrier's own active base captures the
   enemy flag, provided the own flag is still at base;
4. opcode `17` state `0`, cue `0`, and a restored opcode `33` marker return the
   captured flag to its base;
5. the carrier's team score increments and opcode `26` `UsersStats` is sent to
   the room with the updated two `Int16` team scores.

When the last connection leaves a room ID, the emulator treats that as the match
boundary and releases/resets that room's pickables, flags, team scores, mines,
droids, effects, spawn bags, and match clock. Other rooms using the same
level/mode are unaffected. A later visit to the CTF room therefore begins at
`0:0` instead of inheriting the previous in-memory match.

Opcode `30` `TryChangeTeam` forces a carried flag to state `0` at its base, sends
`forced_return_cue=1`, clears the carrier, and restores the type-3 marker; this
path is covered by the CTF wire smoke. Carrier death now transitions the flag
to state `2` at the last accepted finite pose, recreates its world-space type-3
marker, replays it to late joiners, and accepts ordinary opcode-`52` pickup.
After the configurable 20-second emulator timeout, opcode `34` moves the
existing marker back to base and state `0` is broadcast. Team change,
disconnect while carrying, explicit respawn, and an unreachable/out-of-bounds
drop return the flag immediately.

Opcode `30` has no payload. In modes 2/3/4 the server toggles team 1/2, clears
transient combat state, chooses the next eligible spawn, broadcasts opcode `31`
with the actor network ID, then broadcasts a replacement `CreateRobot` and fresh
`UsersStats`. The shipped opcode-31 handler consumes the ID but does not recolor
the actor itself; the replacement `CreateRobot` applies the team. In CTF this
path first performs the forced flag return described above.

The real-wire CTF smoke runs level 8 once as blue and once as red. It verifies
the exact team-specific spawn, both recovered flag/base positions, initial
`FlagInfo` and type-3 markers, enemy pickup (`52` -> `35`), carried state, own-base
capture, marker restoration, and the expected one-point `UsersStats` team-score
increment, plus carried-flag return and actor replacement on team change.

### KOTH objective and scoring policy

KOTH is entirely server-driven in this client. No client writer for opcode
`38`, `53`, or `55` exists; capture presence is derived from fresh finite
extended opcode-`52` poses, the actor's current team, and alive state. The
three serialized `BatlaWorld.control_point_pos` values are:

| Level | X | Y | Z |
|---:|---:|---:|---:|
| 14 | `0` | `11.56638336` | `0` |
| 30 | `77.32200623` | `13.72360420` | `-72.29146576` |
| 31 | `0` | `27.88222885` | `-0.000001893` |

The scene visual has no collider and the physics payload stores no radius.
Capture volume and timing were therefore lost with the service and are explicit
emulator balance, not recovered constants. Defaults use an `8 m` horizontal
cylinder, `±4 m` vertical tolerance, a five-second activation delay, and a
five-second one-player capture. Extra players add `50%` each, capped at `2x`.
Opposing occupants freeze progress. An empty partial capture waits two seconds
and then decays toward neutral at half speed; full ownership remains until an
enemy contests or decaptures it.

Opcode `38` is exactly:

```text
Byte 38
Single signed_progress
```

Blue progress is negative and red progress positive. The client clamps the HUD
at absolute value `1`, changes the material near `0.98`, but announces control
only for the strict conditions `< -1` or `> 1`; the emulator therefore uses
the terminal sentinels `-1.01` and `+1.01`. The first packet is exact zero and
activates the point. A late joiner receives the current value after
`CreateRobot`.

A fully owned point awards one team point per second while no enemy is inside.
Opcode `26` carries the updated blue/red scores. Reaching `100` ends the match
through the same one-shot opcode-`40`, result persistence, and delayed
disconnect path as the round timer. The self-hosted KOTH scenario covers
activation, capture, scoring, contested freeze, late join, and empty decay.

### Per-life SecondMachineGun reward

Opcode `24` contains exactly `Byte 24 + Int32 actor_network_id`. The client sets
that actor's `second_machingun` flag and, if runtime weapon `1` is selected,
rebuilds it. There is no deactivation or duration packet. `CreateRobot` carries
a separate replay byte after the active-super-bonus variant/time fields.

The client does not duplicate a projectile. It halves the firing interval only
for Soldier type `1` (`150 -> 75 ms`), Scout type `1` (`250 -> 125 ms`), and
Tank type `10` (`50 -> 25 ms`). Each shot keeps normal damage and consumes one
round. The activation condition belonged to the lost service, so the emulator
uses a documented rule: three enemy kills in one life. The transition is
broadcast once, reliable-ordered, to the owner and same-room peers. Death,
environmental death, team change, and respawn reset it; late joiners reconstruct
an active life from `CreateRobot`. Self-kills and team kills do not advance the
counter.

### Combat-event and weapon-state relay

The emulator now parses class-aware client shooting packets and relays the visual
state to other authenticated players in the same room ID. Client opcode `19`
`ShootEvent` is:

```text
Byte 19
Single shot_time
Byte shot_type
Single origin_x, origin_y, origin_z
Single direction_x, direction_y, direction_z
[Int32 random_seed]       # shot type 1 or 3 only
[String unique_id]        # present for the tracked type/class combinations below
Byte hit_count
repeat hit_count times:
    Byte hit_number
    Byte object_type
    if object_type == 0:
        Int32 target_network_id
        Single target_snapshot_time
    else if object_type == 1:
        String mine_id
    else if object_type == 5:        # hit on a Tank combat DROID
        Int32 target_network_id      # the droid OWNER's actor id
        Single target_snapshot_time  # payload added by the client patch
    else if object_type == 2:
        # no type-specific payload
```

The reported `origin` is the client's **eye point, never the weapon muzzle**.
`RobotNetUpdate.IDzuOhl5m9igAI3WIkW` (token `0x06001954`) recomputes one shared
field each frame:

```text
origin = actor_root + eye_offset[robot_class] + horizontal_aim * 0.55
eye_offset = { -, Soldier (0,1.0,0), Scout (0,0.9,0), Tank (0,1.1,0) }
```

The constants live in `w1dPE4SFAJnjifgFZu3J..cctor` (token `0x0600170F`), and
the same value is assigned to `weapon_camera_g.transform.position`, so it is
literally the camera. Every hitscan and projectile branch writes that field as
`h_spoint`, with `h_dir` the raw aim vector. The muzzle transforms
(`GetFirePoint`/`GetRandomFirePoint`) are used only to spawn the cosmetic
tracer and re-aim it at the eye ray's hit point, so exposing just the barrel
around a corner does nothing while exposing the head is enough to shoot. The
largest legitimate `|origin - root|` is therefore about `1.14 m` Soldier,
`1.06 m` Scout, `1.23 m` Tank.

Two deviations are recovered:

- hand grenades `50`, `51`, `52`, and `55` send `eye - lateral_right * 0.4` on
  Soldier and Scout, and the bare eye on Tank;
- **mines (`13`) do not send an eye at all.** The client raytraces from the eye
  out to the mine range (Scout uses a hardcoded `9` m) and sends the resolved
  surface point lifted `0.09` m along the surface normal, with `h_dir` set to
  that normal. A mine origin is therefore legitimately many metres from the
  placer, which is why the emulator validates it against a separate
  `MaximumMinePlacementOffsetMeters` bound; using the ordinary allowance
  silently dropped the entire placement packet.

The unique ID is present for common shot types `5`, `10`, `13`, `14`, `15`, `50`,
`51`, `52`, `53`, `54`, patched type `55`, `150`, and `152`; additionally for
Scout types `1` and `11`, and Tank types `1`, `7`, and `11`. Type `55` uses its ID
only to reproduce the remote prefab and never enters the delayed-impact table;
Tank Minigun/Magnet types `10`/`11` likewise carry an empty wire ID while
remaining direct hitscan weapons. Other tracked IDs are retained for up to 30
seconds. Accepted shots are sent as opcode `20` `ShootEventServer` to the other
players:

```text
Byte 20
Int32 shooter_network_id
Single origin_x, origin_y, origin_z
Single direction_x, direction_y, direction_z
Byte shot_type
Single shot_time
[String unique_id]
```

Delayed-projectile handling is:

| Direction/opcode | Payload after opcode | Current action |
|---|---|---|
| client `21` `DelayedShootRicochet` | `String unique_id`, `Single time`, position vector, direction vector | updates the tracked shot's time/origin/direction; no separate opcode `21` broadcast |
| client `22` `DelayedShootDamage` | legacy layout: `String unique_id`, `Single collision_time`, `Byte target_count`, then either an 8-byte `Int32 target_network_id`, `Single target_snapshot_time` target or the patched 9-byte form with a trailing flags byte | remains parse-compatible for unmodified/older clients; positive-speed shots use the reconstructed finite ray, while a zero-speed physical impact without a position cannot grant actor/mine damage |
| client `58` `DelayedShootDamageExactV1` | `Byte version=1`, `String unique_id`, `Single collision_time`, exact impact vector, `Byte target_count`, then fixed 9-byte `Int32 target_network_id`, `Single target_snapshot_time`, `Byte flags` targets; bit `0` is headshot and all other bits must be zero | accepts one known, unexpired tracked ID/report, validates the explicit position, applies targets, resolves nearby mines from that point, and sends the matching remote termination opcode |
| server `23` `DelayedShootExp` | `String unique_id` | terminates a normal tracked remote projectile visual; it is deliberately not echoed to its owner |
| server `37` `GRDel` | `String unique_id` | terminates one physical type-`14` entry in `GrenadeScript.list_grl`; Tank cluster children share the ID and receive one termination per accepted child impact |

The patched `Game.MghNGNVd8KZUtFMzH` delayed-projectile writer and
`GrenadeScript.BatlaOfflineReportFragmentation` physical-projectile writer both
emit opcode `58`, version `1`; neither retains an opcode-`22` write. The fixed
9-byte target record removes the zero-target and 8/9-byte stride ambiguity.
Positive-speed tracked shots use absolute client Game time. Their impact time
must match the server-observed age of the current ray segment within `0.25` s,
and their explicit point must be within `0.5` m of that segment; opcode `21`
resets both clocks for a ricochet. The fragmentation compatibility hook is
different: type `14`/`50` writes the local age of its physical `GrenadeScript`,
so zero-speed profiles validate that finite nonnegative age against the active
shot's server lifetime without subtracting opcode-`19` `shot_time`. Their exact
point must remain within the 300 m physical-projectile plausibility bound from
the reported origin. Invalid versions, reserved flags, packet lengths, timing,
or positions are rejected before the tracked ID is consumed, opcode `23` is
broadcast, or any target damage is applied.

Non-mine tracked projectile types never apply their opcode `19` hit list: only
the matching opcode `22`/`58` may resolve them, preventing one projectile from
dealing the same damage twice. Their IDs are unique within the shooter's active
set, expire after 30 seconds, and are normally consumed by the first accepted
impact. Tank RPG keeps the ID for the selected profile's child count: `16` at
tier zero, `14` at tier one, and `12` at tiers two through five. Scout Disco
excludes its owner before the first accepted ricochet and permits self-damage
afterward. Type `13` is the persistent placed-mine exception documented below;
a client-authored opcode `22`/`58` cannot remove or detonate it.
Direct/untracked hits deduplicate hit numbers and respect the recovered
projectiles-per-shot cap. Unknown class/type profiles do zero damage rather
than using a guessed fallback.

For radial types `5`, `14`, and `15`, the exact impact point drives damage
falloff and death-force placement. Every accepted extended pose is retained on
that actor's exact raw client 20 Hz timeline. Shot timestamps use the shooter's
clock, while a target timestamp copied from the stock interpolation cursor uses
the target's clock. Historical checks normalize the timestamp through room time
and then into each actor's raw timeline, including nearer-actor occlusion; one
client's bootstrap offset is never applied directly to another client's pose
history. **A direct hit report carries no headshot marker.** The stock hit builder
(`BatlaWorldHelper` token `0x06001708`) stores the head/body result in
`BatlaHit.robot_part` (`1` head, `0` body, `5` droid), and the serializer never
writes that field; `hit_object_type` becomes `5` only for the droid case. Object
type `5` is therefore a **combat-droid hit, not a headshot**, and the client
patch merely extends it to carry the same target id/snapshot payload. The
server consequently resolves head versus body for direct hits from its own
reconstruction of the recovered spheres against the lag-compensated pose.
Delayed impacts are different: opcode `58` carries an explicit headshot bit,
which the client does compute and send, so that path uses the reported flag.

Direct and delayed target records enforce the recovered class-specific
head/body geometry, reject actors hidden behind a nearer actor, and reject
static-scene occlusion. The direct head/body spheres are now verified against
the decompiled client hit test (`BatlaWorldHelper` token `0x06001705`):
Soldier head radius `0.32` at `+1.0` and body `0.8` at `+0.205`; Scout
`0.28`/`+1.0` and `0.7`/`+0.205`; Tank `0.6`/`+1.24` and `1.1`/`+0.42`. The
body sphere is deliberately low - the region above the head sphere's top is
not hittable in the stock client either, so upper-chest shots missing on all
classes is original client behavior, not an emulator regression. The per-shot
pellet loop (token `0x06001708`) confirms the reported seed's four-sample
stride (one discarded value, then tangent/bitangent/radial scales) that
`ClientSpreadRandom.ApplyReportedPelletSpread` replays.

A client-reported direct hit is now accepted on **any** actor intersection
(head OR body), rather than requiring the server-reconstructed ray to strike
the exact sphere the client claimed. The head/body resolution now only decides
the headshot multiplier, which still requires the server to independently
resolve a head intersection AND the client to have claimed one. Requiring an
exact head/body kind match previously dropped a legitimate direct hit entirely
whenever the server's lag-compensated pose disagreed with the client's local
raycast on the small head sphere, so fast hitscan weapons (machine gun,
shotgun) intermittently passed "through" a moving target. Tracked projectiles
were unaffected because they resolve through the delayed-impact path.

To keep hit registration crisp under normal jitter, the actor hit spheres (both
direct and delayed) are inflated by the configurable
`Gameplay:CombatValidation:LagCompensationToleranceMeters` (default `0.25 m`,
`0` restores exact spheres) before the ray test. This absorbs the residual
between the client's interpolated view and the server's reconstructed pose (a
dropped opcode-`54` relay, sub-tick timing, a small not-yet-re-anchored clock
offset) so a hit the shooter saw is not lost. It is emulator policy, not a
recovered client constant. Nearer-actor occlusion and static-scene line of
sight are still enforced, so the wider sphere cannot grant wall hits. A missing, stale, or future-poisoned shooter history
fails closed. If a current target timestamp falls just outside that target's
available interpolation window, geometry is validated against its last
server-accepted pose rather than accepted blindly. This is server-authoritative
lag compensation using recovered client contracts; the original lost server's
interpolation policy remains unknowable.

The client patch also assigns the selected type-`14` weapon profile to Soldier
and Scout grenade parents and copies the Tank parent's profile to every RPG
child. Physical actor selection therefore uses the equipped profile's outer
damage radius instead of the former fixed `7`/`5`/`6` m compatibility constants.

### Type-13 mines: recovered facts and emulator policy

All three class mines use runtime shot type `13`, a 1000 ms trigger interval,
initial ammo `5`, and maximum ammo `15`. The shipped local placement code casts
up to 9 m and positions the visual at `hit.point + hit.normal * 0.09`. The remote
opcode-`20` constructors interpret the packet origin and direction as the final
mine position and normalized surface direction. The client patch therefore
replaces the type-13 outgoing camera/ray values with that already-resolved local
position and normal; this is a compatibility correction, not a newly invented
placement algorithm. The stock Soldier normal-mine spawner also indexes weapon
slot `12` at its arming-configuration call site even though the mine is slot
`13`; the patch changes that single literal to `13`. Scout and Tank already use
their mine configuration at the equivalent path.

The mine prefabs contain no trigger collider or Rigidbody that could perform
authoritative proximity detection. Their client code supplies visuals and waits
for server lifecycle data. Exact recovered client behavior includes:

- visual arming cues after 3 seconds for Soldier/Tank and 1 second for Scout;
- no client-side time-to-live/automatic expiration;
- hitscan mine selection by a manual sphere test of radius `0.25`, reported in
  opcode `19` as object type `1` plus the mine string ID;
- positive-speed projectiles in the shared tracked helper advance in fixed
  `0.0625` s slices and select mines around their final collision point. The
  radius is the weapon's configured outer damage distance, with an explicit
  `1` m override for type `10`, Scout types `1`/`10`/`11`, and Tank types
  `1`/`7`;
- legacy opcode `22` reports the tracked shot ID, collision time, and actor
  targets, but omits both the collision position and selected mine IDs;
- patched opcode `58` version `1` adds the exact collision position. Physical
  type-`14` projectiles still omit mine IDs, but the server can safely select
  mines around that exact point even though their XML bullet speed is zero;
- opcode `36` `MineDel` payload `String mine_id`, which removes the remote world
  object;
- Tank owner/team safety checks in its client deactivation path, strongly
  indicating enemy-triggered traps; the original Soldier/Scout server rule is
  not present in this build.

The exact per-class content/configuration is:

| Class | Recovered mine effect |
|---|---|
| Soldier | damage `100`, armor penetration `34%`, full-density radius `7` m, outer radius `10` m, physics power `35` |
| Scout | `16` pellets at damage `9` each, armor penetration `25%`, scatter value `8` (`0.08` in the direction calculation); the prefab's 5 m `OverlapSphere`/force `100` is a physics impulse, not proof of the actor-damage radius |
| Tank | damage `100`, armor penetration `10%`, full-density radius `7` m, outer radius `10` m, physics power `25`; proximity-flare presentation rather than a trip beam |

The following rules are current **emulator policy** because the old server's
trigger geometry and explosive falloff function are not encoded in the client.
Their numerical geometry and owner/ally switches are exposed under
`Gameplay:Tuning:Mines`:

- mines arm on the exact visual-cue delays above, persist without a TTL, and
  trigger only for enemies; the owner is safe, and teammates are safe in team
  modes;
- Tank defaults to a 3 m spherical proximity trigger;
- Soldier/Scout default to a 10 m ray along the stored surface normal with a 1 m
  actor-width radius; the recovered static Unity scene-collider catalogue is
  the default occlusion gate, while the coarse walk-map gate is optional and
  disabled by default;
- Soldier/Tank use `damage_max` through the configured inner radius and
  interpolate to `damage_min` at the inclusive outer radius. This endpoint
  interpretation is the strongest reconstruction from the XML families, but
  the old server's exact rounding mode remains unavailable. Self/allied actors
  inside the explosion can still receive damage even though they cannot trigger
  the mine;
- Scout emits the selected profile's pellet count/damage/scatter (`16/9/0.08`
  at tier zero; later tiers reach `20` pellets and `0.09` scatter), while the
  headless target test defaults to a 1 m actor sphere and a 300 m ray cap;
- for patched opcode `58`, the exact point selects a single mine-radius cluster.
  A legacy positive-speed opcode-`22` impact still reconstructs the final
  `0.0625` s ray segment from tracked origin, direction, speed, and client
  times; because that packet omits the point, it chooses the latest compatible
  anchor and only the radius cluster around it. The latter segment/anchor path
  remains compatibility policy for unmodified clients.

A direct object-type-`1` weapon hit, a reconstructed tracked-projectile impact,
or an accepted armed trigger detonates a mine once, removes its active shot, and
broadcasts opcode `36`. Owner death, respawn, team replacement, or disconnect
removes that owner's mines. These lifecycle and geometry paths are implemented
but are not a claim of parity with the original server; the 3 m/10 m/1 m
trigger dimensions, delayed-impact segment choice, radial rounding, and Scout
ray geometry require calibration or original-server evidence.

When a player enters an already active room, every retained mine is replayed
after its owner actor with the exact opcode-`20` type-`13` placement layout:
owner network ID, position, normalized surface direction, original client shot
time, and mine ID. A late joiner therefore sees the same persistent lethal
objects that the room runtime will later trigger or delete.

### Scout shield packets and damage policy

The direction-specific shield layouts recovered from the unmodified client are:

| Direction/opcode | Payload after opcode | Verified client action |
|---|---|---|
| client `46` `ScoutShieldState` | `Byte state` | asks to raise/lower the local Scout shield |
| server `46` `ScoutShieldState` | `Int32 actor_id`, `Byte state` | changes a remote Scout's shield presentation |
| server `47` `ScoutDamageBlocked` | `Int32 actor_id` | plays the shield-block cue; it does not carry damage or energy |

The client exposes shield capacity through equipped device statistics but does
not authoritatively drain or regenerate it. Recovered Scout left-arm values run
from `50` to `100`, and the accumulator contributes up to another `20`; opcode
`6` and opcode `9` carry the resulting current special-energy value. No original
front-arc angle, energy-to-damage coefficient, recovery delay, or regeneration
rate was found client-side.

Current **emulator policy** accepts state `1` only for a living Scout with
positive energy. A shot is shield-facing when its source lies in the open front
hemisphere (normalized `view dot direction-to-source > 0`); the optional patched
opcode-`52` position is used when present, otherwise the inverse shot direction
is the legacy fallback. One point of post-modifier damage consumes one energy
point, overflow continues to armor/HP, opcode `47` is broadcast for a block, and
a zero-energy result forces the shield down through server opcode `46`. While
down, energy regenerates by 1 every 0.2 seconds after two seconds without a
shield hit, up to the loadout-derived maximum. The dot threshold, absorption
coefficient, delay, tick interval, and amount are explicit
`Gameplay:Tuning:ScoutShield` settings with these former emulator values as
defaults; none is presented as recovered original-server data.

### Type-12 actor and level status presentation

The stock parser has active handlers for these server packets:

| Opcode | Payload after opcode | Verified client action |
|---:|---|---|
| `11` `ActorFireState` | `Int32 actor_id`, `Byte state` | toggles the actor fire presentation |
| `12` `ActorFreezeState` | `Int32 actor_id`, `Byte state` | toggles the actor freeze presentation |
| `42` `AddLevelFire` | position vector, `Byte moving`; when moving is `1`, start vector and direction vector follow | creates stationary or moving level fire |
| `43` `AddLevelFreeze` | position vector | creates the level-freeze prefab |
| `44` `AddLevelTankAcid` | position vector | creates the Tank-acid prefab |

`ActorAcidTankState` remains enum value `13`, but no corresponding branch was
found in the loaded stock packet parser. The current server therefore does not
invent an actor-acid payload.

For an accepted type-`12` actor hit, current **emulator policy** broadcasts
Soldier opcode `11` or Scout opcode `12` state `1`, refreshes a four-second
expiry, and broadcasts state `0` when it expires; death, team replacement, and
disconnect clear the tracked state. For an object-type-`2` world hit, it emits
the class-matched opcode `42`/`43`/`44` at the selected weapon profile's
`FullDamageDistance` along the normalized shot direction: 24 units for the base
tiers and 27 for the later recovered tiers. Presentation is throttled to one
effect per shooter every 0.5 seconds, and opcode `42` uses the stationary
`moving=0` form. Non-finite origins/directions and degenerate direction vectors
are rejected. The four-second actor duration, throttle, and absence of periodic
damage, movement slowing, area collision, and Tank actor-acid state are
compatibility policy/known gaps. Consequently the wire presentation is
implemented, but full weapon/grenade status parity is not established.

### Base weapon profiles and cadence

The following base-tier values come from the shipped `weapons` TextAsset, except
Tank droid types `150`/`152`, which are static client configurations. Direct and
tracked-hit damage is currently sampled uniformly from each recovered inclusive
range; the original server's PRNG sequence/distribution is unknown. Server-owned
mine explosions instead use the recovered inner/outer radii: maximum damage
inside the inner radius, minimum damage on the inclusive outer boundary, and
linear interpolation with midpoint-to-even rounding between them. The exact old
server rounding remains unknown. The server keeps cadence independently per
shot type and rejects an interval shorter than 90% of the recovered value to
tolerate transport jitter.

| Class | Runtime shot type | Configuration | Damage min-max | Interval ms | Projectiles |
|---|---:|---:|---:|---:|---:|
| Soldier | 1 | 1 | 7-7 | 150 | 1 |
| Soldier | 3 | 3 | 10-10 | 1000 | 11 |
| Soldier | 5 | 2 | 65-65 | 800 | 1 |
| Soldier | 7 | 4 | 100-100 | 2000 | 1 |
| Soldier | 10 | 6 | 14-15 | 100 | 1 |
| Soldier | 11 | 7 | 7-8 | 75 | 1 |
| Soldier | 12 | 9 | 5-5 | 100 | 1 |
| Soldier | 13 | 13 | 100-100 | 1000 | 0 |
| Soldier | 14 | 14 | 100-100 | 800 | 1 |
| Soldier | 15 | 15 | 150-150 | 4000 | 1 |
| Scout | 1 | 1001 | 10-11 | 250 | 1 |
| Scout | 3 | 1003 | 11-14 | 600 | 5 |
| Scout | 5 | 1002 | 35-40 | 400 | 1 |
| Scout | 7 | 1004 | 100-110 | 2500 | 1 |
| Scout | 10 | 1006 | 20-22 | 300 | 1 |
| Scout | 11 | 1007 | 35-50 | 700 | 1 |
| Scout | 12 | 1009 | 2-2 | 100 | 1 |
| Scout | 13 | 1013 | 9-9 | 1000 | 16 |
| Scout | 14 | 1014 | 50-65 | 400 | 1 |
| Scout | 15 | 15 | 150-150 | 4000 | 1 |
| Tank | 1 | 2001 | 11-13 | 150 | 1 |
| Tank | 3 | 2003 | 9-9 | 1500 | 16 |
| Tank | 5 | 2002 | 25-30 | 200 | 1 |
| Tank | 7 | 2004 | 80-120 | 1500 | 1 |
| Tank | 10 | 2006 | 10-15 | 50 | 1 |
| Tank | 11 | 2007 | 8-16 | 250 | 1 |
| Tank | 12 | 2009 | 6-6 | 80 | 1 |
| Tank | 13 | 2013 | 100-100 | 1000 | 0 |
| Tank | 14 | 2014 | 24-32 | 1200 | 16 |
| Tank | 15 | 15 | 150-150 | 4000 | 1 |
| Tank droid | 150 | 150 | 8-16 | 640 | 1 |
| Tank droid | 152 | 152 | 7-13 | 750 | 1 |

### Authoritative damage packets

For an accepted explicit actor target, the current preservation policy first
applies the literal device percentages (dodge, attacker damage, defence, and a
2x critical roll), then the Scout shield policy above. Armor absorbs
`min(current_armor, round(resolved_damage * (100 - penetration) / 100))`; the
remainder reduces HP. These modifier formulas are emulator policy because the
original service code is unavailable, while each base weapon's penetration
value is recovered client data. Damage is broadcast only inside the same
level/mode room:

| Opcode | Exact payload after opcode | Recipient/meaning |
|---:|---|---|
| 14 `Damage` | `Int32 victim_id`, `Int16 displayed_damage`, `Byte result` | shooter only; emulator uses result `0` normal, `1` critical, `2` dodge |
| 15 `DamageAccept` | `Int32 victim_id`, `Int16 damage`, `Byte shot_type` | room broadcast, EXCEPT `shot_type` 11, which goes to the victim alone (see below) |
| 9 `UpdateHP` | `Int32 victim_id`, absolute `Int16 hp`, `Int16 armor`, `Int16 special_energy`, `Byte cause` | room broadcast; damage cause is `1` |
| 16 `Death` | `Int32 killer_id`, `Int32 victim_id`, `Int16 victim_hp`, `Byte shot_type`, three `Single` impact-position values, `Int16 effect/body_part` | room broadcast; the server now supplies the tracked impact, mine position, or victim/root fallback so the client runs its recovered 10 m / force 500 death impulse; effect override remains zero |

### Recovered: opcode 15 with `shot_type` 11 must reach the victim alone

`DamageAccept` does exactly one thing in the stock client: `Game`'s handler
reads the actor id, damage and shot type, and calls the stun setter **only when
`shot_type == 11`** - Soldier electro, Scout crossbow and Tank magnet, which
share that normalized runtime type. Nothing else in the packet is consumed;
remote health arrives through `UpdateHP`, and the shooter's own confirmation is
opcode 14.

The stun draws a full-screen darkening texture in `RobotNetUpdate.OnGUI`, and
that draw carries **no `isOwner` guard** - unlike the white-noise block a few
lines below it in the same method, which does. `RobotNetUpdate` lives on every
actor, so setting the flag on any robot blacks out the local screen. A
correctly addressed packet delivered to the wrong people therefore still blinds
them, which is what a room broadcast did: one player hit, everyone dark.

The emulator narrows **only** `shot_type` 11. For every other type the packet is
inert on the client, so narrowing those as well would change behaviour that no
recovered evidence covers.

A lethal hit increments victim deaths. A non-self enemy kill increments shooter
frags; TDM also increments only the killer's team score, so self/friendly deaths
do not award a frag or team point. Delayed explicit targets may be the shooter,
which enables splash self-damage. For a self-kill the authoritative
`0-frag/+1-death` `UsersStats` update precedes `Death`; this works around the
stock client's premature First Blood check. Enemy kills retain `Death` followed
by `UsersStats`, preserving the real First Blood cue. Opcode `29` is accepted
once after death, resets vitals/transient inventory and broadcasts
`CreateRobot`; another request while alive has no effect.

The original ricochet calculation is a perfect mirror:
`Vector3.Reflect(direction, surface_normal)`. There is no post-reflection damping
or `0.7` multiplier on this projectile path, so direction magnitude is preserved.
For the Scout Disco weapon (configuration ID `1006`), the `MTrail` visual starts
at 100 units/second, waits 0.1 seconds, then accelerates to 300 units/second over
0.3 seconds. Its baseline `ricochet_count` is 3; equipped upgrade `21` raises it
to 4. The earlier extra-ricochet behavior came from treating every catalogue
upgrade as owned/equipped. The current server sends only upgrades purchased by
that account and recorded active; a new account therefore retains the unmodified
baseline.

Weapon-state relays use direction-specific layouts:

| Opcode | Client -> server | Server -> other players | Delivery used by server |
|---:|---|---|---|
| 56 `WeaponChange` | `Byte weapon_id` | `Int32 player_id`, `Byte weapon_id` | `ReliableOrdered` |
| 57 `WeaponCurShooting` | `Byte state` | `Int32 player_id`, `Byte state` | `Unreliable` |

Base-profile cadence, ammo consumption, explicit-target damage, device modifiers,
armor/HP, death, and score are server-owned as documented above. Scout shield,
type-13 mines, type-12 actor/level status presentation, combat droids, repair,
and cluster presentation plus configurable radial damage now have explicit
emulator implementations, but several formula/geometric/timing rules are policy
rather than recovered facts. Direct and tracked empty-target droid rays are
implemented as the policy described above. Flash, smoke, cocktail, radar, and
white noise use their recovered client-local semantics and therefore need no
second server effect protocol. Static scene collision/line of sight, bounded
20 Hz pose history, recovered direct/delayed hit geometry, and lag-compensated
target validation are now server-owned. Full rigidbody/input simulation,
animated-collider state, and calibration of explicitly labelled policy values
against original-server observations remain outside exact parity.

### Round end and combat results

The client displays `600 - floor(server_time)` but does not initiate round end
when that reaches zero. The server owns the transition, and its clock begins only
when the first client completes an actual opcode `2` `TryEnterToGame`; HTTP room
selection, UDP auth, and invitation do not consume round time. At the configured
duration (600 seconds by default) the server marks the match ended and sends each
in-game session exactly one reliable opcode `40` with no payload. A client that
finishes entering during the result delay receives its own single `EndGame` before
disconnect. After `EndGameDisconnectDelaySeconds` (1 second by default), the
server disconnects the active room. Opcode `40` moves the client to post-match
state; the later Lidgren disconnect exposes Continue and the results flow.

The results coroutine performs:

```text
GET /test/mb_combat_results.php?user_id=<user_id>
```

The response contains exactly 21 fields and no trailing pipe. Generic
DM/TDM/CTF placement sorts active participants by frags descending, deaths
ascending, then network ID. KOTH first places members of the winning team, then
uses that ordering. TDM/CTF winning team does not currently change placement or
the first-place reward; that is current emulator policy, not recovered original
behavior. The implemented non-zero reward fields are:

| Index | Meaning |
|---:|---|
| `0` | placement |
| `1` | experience earned in this match |
| `2` | deaths |
| `3` | frags |
| `6` | intentionally empty achievement-ID/level list |
| `17` | quest paperclips |
| `18` | achievement paperclips |
| `19` | level-up paperclips |
| `20` | combat paperclips |

```text
<place>|<xp>|<deaths>|<frags>|0|0||0|0|0|0|0|0|0|0|0|0|<quest>|<achievement>|<level>|<combat>
```

The default emulator policy awards 100 base XP, 25 XP per frag, 100 first-place
XP, 10 base combat paperclips, 1 per frag, 5 for first place, and 10 level
paperclips per level gained. Gold defaults to zero. The values are configurable
under `BatlaServer:Economy`. With the default
`ExperiencePerLevel = 1000`, the stored level is
`max(old_level, 1 + floor(total_experience / 1000))`, so levels never decrease.
Profile XP/level/currencies and the latest result are persisted in SQLite. A
room match reward ID is claimed in an idempotency ledger, so duplicate end
processing cannot credit the same account twice.

No map-vote UI, vote writer, or vote packet handler was found in this shipped
Steam client. The original-compatible flow is therefore results followed by
Play Again/rejoin, not a map vote; adding voting would require a client UI/protocol
extension rather than another undocumented server opcode.

`GUIWindowResult.BtnPlayAgain` sends `join_game` for the previous `cur_room_id`.
After a timer-completed custom match the emulator therefore advances the round
ID and keeps that empty room hidden from the lobby for five minutes by default.
A direct rejoin by a previous participant revives it; ordinary empty-room
disconnects still remove the room immediately. The KOTH score-limit completion
path currently does not call `PreserveCompletedRoomForReplay`, so an early-ended
custom KOTH room can be removed before Play Again. This is a confirmed
common-end-path bug, not an unknown original behavior.

### Other verified client-originated opcodes

Only the opcode/name is documented here unless a payload was explicitly decoded:

| Opcode | Name |
|---:|---|
| 19 | `ShootEvent` (complete layout documented above) |
| 21 | `DelayedShootRicochet` (complete layout documented above) |
| 22 | `DelayedShootDamage` (complete layout documented above) |
| 29 | `TryRespawn` |
| 30 | `TryChangeTeam` |
| 32 | `Disconnect` |
| 41 | `ChatMessage`: client sends `String(channel_digit + text)` using `ReliableOrdered`; the server relays `Int32 sender_network_id` plus that string to other room players (`0` global, `1` same-team), without echoing the sender |
| 46 | `ScoutShieldState` (direction-specific layouts documented above) |
| 52 | `UserSnapshot` (complete layout documented above) |
| 56 | `WeaponChange` (direction-specific layouts documented above) |
| 57 | `WeaponCurShooting` (direction-specific layouts documented above) |

Delivery method and complete payload for entries not detailed above still require
per-writer documentation. Opcodes `29`, `30`, and `41` are implemented as
documented; the remaining bare entries in this table should not be read as full
support.

### Complete `NetFlag` numeric map

The enum is sequential and contains values 0 through 57 exactly as follows. The
same byte may have direction-specific meaning.

| Value | Name | Value | Name |
|---:|---|---:|---|
| 0 | `TryEnterToRoom` | 29 | `TryRespawn` |
| 1 | `EnterToRoom` | 30 | `TryChangeTeam` |
| 2 | `TryEnterToGame` | 31 | `TeamChanged` |
| 3 | `EnterToGame` | 32 | `Disconnect` |
| 4 | `NeedRestart` | 33 | `PickableAdd` |
| 5 | `PlayerInvitation` | 34 | `PickableUpdatePosition` |
| 6 | `CreateRobot` | 35 | `PickableDel` |
| 7 | `UpdateWeapons` | 36 | `MineDel` |
| 8 | `UpdateAmmo` | 37 | `GRDel` |
| 9 | `UpdateHP` | 38 | `UpdateKoth` |
| 10 | `UpdateSP` | 39 | `TryPick` |
| 11 | `ActorFireState` | 40 | `EndGame` |
| 12 | `ActorFreezeState` | 41 | `ChatMessage` |
| 13 | `ActorAcidTankState` | 42 | `AddLevelFire` |
| 14 | `Damage` | 43 | `AddLevelFreeze` |
| 15 | `DamageAccept` | 44 | `AddLevelTankAcid` |
| 16 | `Death` | 45 | `EnterToGameFailed` |
| 17 | `FlagInfo` | 46 | `ScoutShieldState` |
| 18 | `MoveEvent` | 47 | `ScoutDamageBlocked` |
| 19 | `ShootEvent` | 48 | `LevelTankDronCluter` |
| 20 | `ShootEventServer` | 49 | `UpdateDron` |
| 21 | `DelayedShootRicochet` | 50 | `DronDamage` |
| 22 | `DelayedShootDamage` | 51 | `DronDead` |
| 23 | `DelayedShootExp` | 52 | `UserSnapshot` |
| 24 | `TwoMachingun` | 53 | `PosSync` |
| 25 | `UserShortInfo` | 54 | `SnapshotSync` |
| 26 | `UsersStats` | 55 | `OwnerResync` |
| 27 | `ServerTime` | 56 | `WeaponChange` |
| 28 | `LiveSignal` | 57 | `WeaponCurShooting` |
| — | — | 58 | `DelayedShootDamageExactV1` (emulator extension) |

Typos such as `TwoMachingun` and `LevelTankDronCluter` are the original enum names.

## Auxiliary TCP helper is not the gameplay transport

`ServerNetCom` contains a small `TcpClient`/`TcpListener` helper. Strings are
encoded as:

```text
Int32 byte_length (BitConverter/native little-endian on this Windows build)
byte[byte_length] encoded text
```

No callers were found for `ConnectToServer`, `CreateServer`, or `Accept` in
`Assembly-CSharp`. The verified live game path is the dynamic Lidgren UDP endpoint,
so this helper should not drive the initial emulator design.

## Remaining unknowns and runtime test gates

1. Semantic names of the two normally empty strings in UDP auth.
2. Original validation/generation rules for central `sig` and room `game_token`.
3. Exact response schemas for presents, economy, clan, and most secondary
   endpoints beyond the implemented device/energy compatibility payloads.
4. Whether opcode 3 `EnterToGame` is required in any bootstrap edge path.
5. The server-side Lidgren package/version identity beyond compatibility with the
   client-embedded implementation.
6. The original meaning of several obfuscated `CreateRobot` fields.
7. Map IDs required in stats field 20 for a fully playable account.
8. The role, if any, of opaque static strings `WV9vtTuxThB6bza6` and
    `m9H7x83nbs1nd`; they must not be assumed to be keys without call-site proof.
9. Full authoritative input/rigidbody simulation, time-varying animated
    colliders, and the historical movement-component state required for safe
    opcode-`53` correction. Same-room opcode-`52` to opcode-`54` replication,
    horizontal/vertical budgets, static Unity-collider crossing checks,
    recovered owner-only opcode-`55` resync, 20 Hz historical poses, hit
    geometry, and lag compensation are implemented and tested.
10. Original combat PRNG and damage/defence/critical/dodge formula; mine trigger
    geometry, beam thickness, map occlusion, and exact radial rounding; Scout
    shield front arc, drain and regeneration coefficients; combat-droid maximum
    HP, follow/target/LOS rules and original projectile/collision rules; the
    original cluster-module damage geometry/values; and remaining status
    behavior. Flash, smoke, cocktail, radar, and white-noise semantics are
    recovered client-local behavior, while cluster damage now has an explicit
    configurable emulator policy. The original KOTH radius/timing values remain
    unrecoverable, but the objective has an explicit tested emulator policy.
    No bot actor, prefab, or protocol path exists in the shipped game, so bot
    behavior is not an emulator gap. Stock opcode `22` does not
    carry the collision position; the patched opcode-`58` version-`1` extension
    now supplies it for both ordinary delayed and physical projectiles. Exact
    historical target placement now resolves the packet's snapshot time from a
    bounded 20 Hz pose history. Current implementations for several values are
    documented policy, not recovered answers.
11. The original CTF dropped-flag timeout is unrecoverable. State `2`, the
    world marker, late-join replay, pickup, and timed return are implemented
    with a configurable 20-second emulator default.

## Current implementation coverage and next steps

1. **Implemented:** SQLite/WAL Steam and development accounts; persistent
   progression, currencies, purchases, validated loadouts, consumables, trusted
   DLC audit records, combat results, and idempotent match rewards. New accounts
   have all three level-1 starter classes, with Soldier selected and zero
   currencies and consumables. Steam accounts use a random public UID distinct
   from the internal database ID. The persistent HTTP smoke synthesizes a
   schema-5 account and verifies that migration 6 grants missing starter
   content while preserving its selected class, edited loadout, currencies,
   purchases, owned items, weapon upgrades, and consumable counts.
2. **Implemented and wire-tested:** compatible Lidgren server using application
   ID `unittests`, auth opcode 0, bootstrap opcodes 1/25/26/5, team opcode 2,
   room-ID-scoped actor broadcast/existing-actor sync, opcode 6, remote respawn,
   global/team opcode-`41` chat, and one-time admission replay rejection.
   Existing-actor bootstrap restores the latest pose, selected/firing weapon,
   active fire/freeze status, active mines, shield, droid, flags, and pickables.
   Central and game admissions are short-lived and bound to both account and room.
3. **Implemented:** valid `0..1023` seed, synchronized 20 Hz tick, the full
   393-record `physics_bytes` spawn catalog with `Y + 1`, and neutral/team-aware
   per-room shuffled-bag selection without immediate repeats.
   **Observed/wire-tested:** the exact level-5 DM and level-8 blue/red subsets,
   horizontal movement, falling, jumping, valid `0_0.png` Scout rendering, and
   local firing effects.
4. **Implemented and wire-tested:** stock opcode `52` layout, all 1,083 scene
   markers, opcode `33`/`35` lifecycle, timed respawn, whole-weapon opcode `7` plus
   exact opcode `8` initial ammo, ammo-only ownership gating, combat-death
   active-weapon drops with late-join replay/one-shot collection, and opcode `9`
   stats.
   **Implemented compatibility extension:** an optional finite position vector at
   the end of opcode `52` for headless geometry and exact same-room opcode-`54`
   replication; owner echo, stale/no-position packets, and cross-room leakage are
   regression-tested. Gross horizontal teleport claims are rejected, and three
   consecutive violations produce the recovered owner-only full opcode-`55`
   reset; opcode `53` remains deliberately unused. Legacy empty-tail packets
   remain accepted. The same pose
   drives the bit-exact 21-entry `dp_y` death-plane
   catalogue; the fall E2E verifies strict boundary handling, `0-frag/+1-death`,
   Stats-before-Death ordering, stale-pose rejection, and respawn grace.
5. **Implemented and wire-tested baseline:** account-owned active
   `CreateRobot` upgrade lists, fixed ten-slot class-specific weapon arrays with
   the highest owned tier per family and shared BFG slot, and device-derived
   movement/special energy. **Implemented and wire-tested for selected
   `9920005`:** combat droids
   retain `9920001`/`9920005` rather than being substituted, and physical IDs are
   followed by the mandatory HP field. The UDP smoke checks HP `100` and a late
   join after death at HP `0`.
6. **Implemented and wire-tested:** opcode `19` -> `20`, `22` -> `23`, `56`, and
   `57` relay for all 30 class/runtime-weapon rows; opcode `21` tracked ricochet
   state, including Scout-Disco self-hit-after-first-ricochet; base per-type
   cadence and trigger-based ammo enforcement; duplicate/expired tracked-ID
   rejection; Tank Shotgun/Gauss/RPG/BFG burst and channel cadence; type-`12`
   actor/level presentation, refresh, throttle, normalization, and upgraded
   range; exact opcode `9`/`14`/`15`/`16` damage/death with nonzero impact
   position; self splash; frags/deaths; TDM enemy-kill score; and death-only
   local/remote respawn. **Implemented policy with protocol tests:** device
   damage/defence/critical/dodge semantics, ammo-capacity handling, and
   server-owned mine radial interpolation. **Implemented and wire-tested:**
   per-life SecondMachineGun activation after three enemy kills, exact
   opcode-`24` room broadcast/replay, and half-cadence validation for the
   client's three affected weapons.
7. **Implemented and wire-tested:** CTF opcode `17` plus type-3 opcode `33`
   markers, opcode `52`/`35` pickup, carried/base state, capture, marker restore,
   opcode `26` team-score update, empty-room score reset to `0:0`, and opcode
   `30`/`31` team switching with forced return cue `1` and replacement actor.
   Carrier death produces state `2` at the last accepted finite pose, restores
   the world marker, replays it to late joiners, and auto-returns it with opcode
   `34` after the configured timeout. Disconnect/team change and an unreachable
   out-of-bounds drop return immediately. **Implemented and
   wire-tested:** all three KOTH control points, signed opcode-`38` capture,
   contested/decay policy, opcode-`26` scoring, late join, and score-limit match
   completion.
8. **Implemented:** full 220-row device and 408-product server catalogues with
   per-account ownership; purchases, prerequisites, currencies, quantities, and
   validated class/slot loadouts; all 19 upgrade definitions; all 28 base weapon
   families; and loadout-derived `UserInfo` statistics. Exact passive-upgrade
   execution is audited separately: IDs `2`, `8`, `10`, `14`, `15`, and `24`
   use explicit configurable emulator policies because the lost server's
   numeric formulas are unavailable; ID `7` Fazer/ELIUM interception and the
   recoverable client-side effects are implemented. The
   stock client still has only 199 runtime objects and therefore supports only
   13 of the 34 historical visual modules. Those 13 head modules are accepted
   in configuration slot `6` only when account-owned, remain separate from the
   physical head in slot `0`, and do not contribute combat statistics. Body
   module slot `7` remains closed because no compatible body product exists in
   the recovered current-client shop.
9. **Implemented and wire-tested:** persistent owner grenade inventory for
   runtime IDs `50`, `51`, `52`, and `55`, all zero for a new account and
   atomically consumed; first-EnterGame-started match timing; exactly one opcode
   `40` per in-game session (including late entrants); delayed disconnect; and
   the 21-field place/XP/deaths/frags/paperclip results endpoint with
   idempotent persistent rewards. The shipped client has no map-vote UI/protocol.
   **Implemented and matrix-tested:** the guarded owner-only type-50 client hook
   emits versioned opcode `58` with the exact impact point; the server enforces
   exact-once use, a 6-unit target radius, damage `50`, and `34%` penetration.
   **Implemented and wire-tested compatibility repair:** type `55` carries its
   unique ID through opcodes `19`/`20` and instantiates the stock remote cocktail
   visual without a fabricated opcode-22, HP-damage, or status lifecycle.
10. **Implemented, with explicitly non-original policy values:** server-owned
    type-13 mine arming/trigger/damage/deletion, Scout front-shield absorption and
    regeneration, type-12 actor/level status presentation, combat-droid opcodes
    `49`-`51`, type-`150`/`152` attacks, direct/tracked empty-target droid rays,
    repair module `9920003`, and cluster opcode-`48` presentation plus
    configurable radial damage for `9920004`. **Recovered client-local and
    propagation-tested:** flash `51`, smoke `52`, cocktail `55`, radar
    `9920002`, and white noise `9920006`.
    The exact `Resources/random` type-`150` spread is protocol-tested; the UDP
    smoke covers the `9920005`/type-`152` damage/death/late-join lifecycle. The
    exact-versus-policy boundary is documented in their sections above; none of
    these entries is a claim of original-server parity.
11. **Implemented:** independent room-ID runtimes for randomized spawn bags,
    actors, pickables, flags, KOTH control, mines, droids, statuses/effects,
    team scores, clocks, and reward IDs. Custom rooms accept only the
    original/shipped-hidden map/mode pairs, enforce scene capacity, and are
    removed when empty.
12. **Implemented and IL-verified:** both patched delayed-impact writers emit
    opcode `58`, version `1`, exact `x/y/z`, and fixed 9-byte target records;
    neither writer retains opcode `22`. Soldier/Scout type-`14` parents and
    every Tank RPG child receive the selected runtime weapon profile, so outer
    radii and the `16`/`14`/`12` child count follow the equipped tier.
    **Implemented and tested:** static Unity scene geometry/LOS, bounded
    historical poses and lag compensation, strict shot/tick timelines, CTF
    dropped-state lifecycle, and configurable mine/shield/droid/fragmentation
    policy. Remaining uncertainty is original-value calibration, animated
    collider simulation, and full authoritative rigidbody/input simulation.
13. **Known concrete follow-up, not covered by the green acceptance claim:**
    add authoritative proximity/segment validation to patched pickup claims;
    route KOTH score-limit completion through the same replay-preservation path
    as timer completion; add freshness gates for silent mine/droid targets and a
    lifecycle policy for transient weapon drops. These are emulator hardening
    or integration defects, not missing client-protocol discoveries.

## High-value token index

| Purpose | Type/method | Token |
|---|---|---:|
| static host configuration | `ITmGPZGD0EmRBWbYip..cctor` | `0x06001723` |
| startup pipe consumer | `GUIManager.SetStartParameters` | `0x06001758` |
| Steam login coroutine body | `SteamLogin.<Login>...MoveNext` | `0x060015AF` |
| DLC event coroutine | `SteamLogin.<IOnDlcInstalled>...MoveNext` | `0x060015B5` |
| Steam device request coroutine | `SteamLogin.<IGetUserDevices>...MoveNext` | `0x060015BB` |
| `/ref.php` request iterator | `Request.<MakeRequest>...MoveNext` | `0x06001574` |
| trailing-pipe parser | `Request.GetSubString` | `0x0600156F` |
| central login writer | `ServerCom.ru5g...` | `0x06001A68` |
| central join writer | `ServerCom.TQja...` | `0x06001A6C` |
| central find writer | `ServerCom.O915...` | `0x06001A6E` |
| central create writer | `ServerCom.a44B...` | `0x06001A70` |
| room-list parser | `GUIBlockGameList.ParseData` | `0x060011F8` |
| room-list iterator | `GUIBlockGameList.<MakeRequest>...MoveNext` | `0x06001200` |
| stats parser | `GUIManager.rmc5...` | `0x060017A4` |
| room HTTP join coroutine | `GUIManager.gNtf...` | `0x06001796` |
| room HTTP join iterator | `GUIManager.<HTTPConnectRequest>...MoveNext` | `0x0600184B` |
| game connection entry | `Game.d8eA...` | `0x060018A7` |
| Lidgren client configuration | `Game.hQfT...` | `0x060018A8` |
| UDP auth writer | `Game.iDUAV...` | `0x0600189E` |
| inbound packet processor | `Game.db4GCS...` | `0x06001894` |
| robot payload decoder | `tZgGRKs...jOgt...` | `0x06001944` |
| snapshot decoder | `Game.jetd...` | `0x060018AB` |
| component-list decoder | `Game.mFK...` | `0x060018AC` |
