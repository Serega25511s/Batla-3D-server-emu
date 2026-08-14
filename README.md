# Batla 3D — server emulator and client patcher

[*Batla 3D*](https://store.steampowered.com/app/338180/) is a Unity 4.6.9f1 arena
shooter that shipped on Steam in 2015 as AppID `338180`. Its
official servers are gone, and the client cannot start a match without one. This
repository is a from-scratch reimplementation of what the client expects: an HTTP
API for accounts, shop, rooms and match results, and a UDP game server for
combat. The shipped client talks to it unchanged except for one thing — the
address it dials, which is what the patcher rewrites.

Nothing here was decompiled from the server side, because no server binary ever
leaked. Every packet layout was recovered from the client and is written down,
with its evidence, in [`server/docs/protocol.md`](server/docs/protocol.md).

> **This is the old stack, and it is archived.** It targets the 2015 Steam build
> and it shows: the architecture, the protocol and the tooling all date from that
> client. A newer server, written against the current Unity 6 client, is far ahead
> of this one in every respect and is the sensible choice for new work. This
> repository exists for people who want to run the *original* game, and for
> anyone curious how the 2015 protocol actually works.
>
> **It will not be updated.** No further commits, no fixes, no answers to issues
> or pull requests — it is published as-is, at the state it was in, and left
> there. Fork it and do as you like: the MIT licence asks nothing of you but the
> copyright notice.

```
server/
  src/Batla.Server/     the emulator: HTTP API, UDP game server, combat, economy
  docs/                 protocol notes, name map, weapon-upgrade audit
client/
  Batla.Patcher/        rewrites the client assembly: server address and fixes
  scripts/              installer that swaps the assembly in and keeps a backup
```

## What you need

### .NET 10 SDK

Everything here is C# on .NET 10. Get the SDK from
<https://dotnet.microsoft.com/download>. Check it with:

```
dotnet --version
```

### The game itself

No game files are included, and none may be redistributed. You need your own
installed copy from Steam:

<https://store.steampowered.com/app/338180/>

The default install location is:

```
C:\Program Files (x86)\Steam\steamapps\common\Batla
```

Five files from it are used. Three are compiled against, one is patched, and two
are loaded at runtime only in strict Steam mode:

| File | Location inside the game folder | Used by |
|---|---|---|
| `Assembly-CSharp.dll` | `Batla_Data\Managed` | server (reference), patcher (input) |
| `Assembly-CSharp-firstpass.dll` | `Batla_Data\Managed` | server (reference) |
| `UnityEngine.dll` | `Batla_Data\Managed` | server (reference) |
| `CSteamworks.dll` | `Batla_Data\Plugins` | server, `SteamGameServer` mode only |
| `steam_api.dll` | `Batla_Data\Plugins` | server, `SteamGameServer` mode only |

The reference on `Assembly-CSharp.dll` is deliberate. The game embeds
Lidgren.Network inside its own assembly, and the server reuses that exact copy
rather than linking a separate build of the library — a different Lidgren version
would drift from the client's wire format in ways that only show up under packet
loss.

`CSteamworks.dll` and `steam_api.dll` are 32-bit Windows libraries. They are the
reason strict Steam validation only runs on Windows; see *Choosing an
authentication mode* below for the alternative.

### dnlib, for the patcher only

The patcher edits CIL with [dnlib](https://github.com/0xd4d/dnlib). The simplest
source is a [dnSpyEx](https://github.com/dnSpyEx/dnSpy/releases) download, which
ships `dnlib.dll` in its `bin` folder. Any recent build works.

## Building

The server builds with no arguments if the game sits in the default Steam path:

```
dotnet build server/src/Batla.Server -c Release
```

If it lives elsewhere, point the build at it:

```
dotnet build server/src/Batla.Server -c Release ^
  -p:BatlaManagedDirectory="D:\Games\Batla\Batla_Data\Managed" ^
  -p:BatlaPluginsDirectory="D:\Games\Batla\Batla_Data\Plugins"
```

The patcher needs the path to `dnlib.dll`:

```
dotnet build client/Batla.Patcher -c Release ^
  -p:BatlaDnlibPath="C:\tools\dnSpy\bin\dnlib.dll"
```

For a server you intend to leave running, publish it instead. Strict Steam mode
needs the 32-bit natives, so it has to be a `win-x86` publish:

```
dotnet publish server/src/Batla.Server -c Release -r win-x86 --self-contained false
```

The result lands in `server/src/Batla.Server/bin/Release/net10.0/win-x86/publish`
with the game assemblies and Steam libraries copied alongside `Batla.Server.exe`.

Without strict Steam mode the natives are pointless, and the server runs anywhere
.NET does:

```
dotnet publish server/src/Batla.Server -c Release -r linux-x64 ^
  --self-contained false -p:BatlaIncludeSteamNatives=false
```

## Patching the client

The client has the original server's address compiled into it as a string
literal. The patcher replaces that literal, and while it is in there it also
applies a set of fixes and protocol extensions the emulator relies on — exact
impact reporting, per-target headshot flags, the position field on pose packets,
mine placement data, and a handful of client bugs.

Run it from the `client` folder so the output lands where the installer expects:

```
cd client
dotnet run --project Batla.Patcher -c Release
```

With no arguments it reads the game's `Assembly-CSharp.dll` from the default
Steam path, targets `127.0.0.1`, and writes
`client/artifacts/client/Assembly-CSharp.dll`.

| Option | Default | Meaning |
|---|---|---|
| `--server-host` | `127.0.0.1` | address the patched client will dial |
| `--input` | game's `Assembly-CSharp.dll` | assembly to patch |
| `--output` | `artifacts/client/Assembly-CSharp.dll` | where to write the result |
| `--frag-radius` | `6` | fragmentation grenade blast radius, metres |
| `--grenade-launcher-radius` | `7` | grenade launcher blast radius, metres |

**`--server-host` must be a literal IPv4 address.** Not a hostname, not a port,
not an IPv6 address — the 2015 client parses the string itself and only handles
canonical dotted-quad IPv4. `--server-host 203.0.113.10` is fine;
`--server-host play.example.com` and `--server-host 203.0.113.10:80` are not.

The patcher only accepts the original Steam build as input, by SHA-256, so it
cannot be chained onto its own output by accident. If the installed assembly is
already patched it quietly reads `Assembly-CSharp.dll.batla-original.bak` beside
it instead, which means re-patching for a new address is a single command with
nothing to restore first. It prints the input and output SHA-256 and one line per
edit it made.

### Installing the patched assembly

```
client\scripts\Install-ClientPatch.ps1
```

It works with any patched assembly, whatever address you built it for. Before
overwriting anything it copies the stock file to
`Assembly-CSharp.dll.batla-original.bak`, and it guards that backup by hash: it
will only create one from the verified original Steam build, it refuses to
continue if an existing backup is not that build, and it refuses to restore one
that is not either. Losing the original is the one mistake it will not let you
make. To go back to the stock client:

```
client\scripts\Install-ClientPatch.ps1 -Restore
```

Useful switches: `-GameDirectory` for a non-default install, `-PatchedAssembly`
to install a specific file, `-WhatIf` to see what would happen without touching
anything.

## Running a server on your own machine

Publish it, then start it from the publish folder:

```
cd server\src\Batla.Server\bin\Release\net10.0\win-x86\publish
.\Batla.Server.exe
```

Out of the box it binds `127.0.0.1:80` for HTTP and `127.0.0.1:14242` for UDP,
and creates its SQLite database at `data\batla.db` next to the executable. That
database holds every account, purchase and match result; back it up, and do not
delete it unless you mean to reset the world.

**The HTTP port must be 80.** The client builds its URLs as `http://<address>`
with no port, so there is nowhere to put a different one. On Windows this means
nothing else may be listening on 80 — IIS and Skype are the usual offenders. On
Linux, binding 80 needs root or `setcap 'cap_net_bind_service=+ep'` on the
executable.

Patch the client for `127.0.0.1`, install it, then start the game. A successful
start looks like this in the server log:

```
Issued one-time UDP admission for account 1, room 2000
UDP client 127.0.0.1:50331: Connected
Authenticated UDP player <name> (account 1), network id 1001, room 2000, class 1
Started match timer for room 2000, level 5, mode 1; duration 600s
```

## Hosting for friends

Four things have to line up: the server listens publicly, the ports are
reachable, every player's client is patched for your address, and the
authentication mode is one your players can satisfy.

### 1. Listen publicly

`ListenAddress` is the interface the server binds; `PublicHost` is the address it
hands to clients. Set the first to `0.0.0.0` and the second to the address your
friends will reach you at:

```
set BatlaServer__ListenAddress=0.0.0.0
set BatlaServer__PublicHost=203.0.113.10
.\Batla.Server.exe
```

Any setting can be overridden this way — the key path with `__` between levels —
or edited directly in `appsettings.json`.

### 2. Open the ports

| Port | Protocol | Needed for |
|---|---|---|
| 80 | TCP | accounts, shop, room list, match results |
| 14242 | UDP | the match itself |
| 8766 | UDP | Steam, `SteamGameServer` mode only |
| 27016 | UDP | Steam query, `SteamGameServer` mode only |

Both the Windows firewall and your router need to allow them. Behind NAT, forward
all of them to the machine running the server. The two Steam ports are only
touched in strict mode; in the other modes nothing listens on them and forwarding
them does nothing.

### 3. Patch a client for your address

Each player needs an `Assembly-CSharp.dll` patched for *your* public address, so
build one and hand it out:

```
cd client
dotnet run --project Batla.Patcher -c Release -- --server-host 203.0.113.10
```

Send them the resulting file together with `client\scripts\Install-ClientPatch.ps1`,
or just tell them where to drop it: `Batla_Data\Managed`, keeping a copy of the
original. They still need to own and install the game themselves.

Because the address is baked into the assembly, changing servers means
re-patching. A dynamic home IP will therefore break every client the day it
changes; a static address or a cheap VPS is worth it if the server is meant to
last.

### 4. Choose an authentication mode

`Authentication.Mode` decides how a player's Steam ticket is checked. The client
always logs in through Steam, so every player needs Steam running and the game in
their library — what changes is how hard the server checks.

| Mode | What it does | Needs |
|---|---|---|
| `Development` | decodes the ticket, does not verify it with Steam | nothing |
| `SteamWebApi` | verifies through Steam's Web API | a publisher key |
| `SteamGameServer` | verifies through the Steam game-server SDK | Windows, Steam running |

`Development` is the practical choice for a private server among friends: it works
on any operating system, needs no key and no Steam infrastructure. It also means
the server takes the client's word for who it is, so do not run it that way on a
public address you care about.

`SteamWebApi` needs a Steam publisher key, which only the game's publisher can
issue. Put it in the environment variable named by
`Authentication.PublisherKeyEnvironmentVariable` (`BATLA_STEAM_WEB_API_KEY` by
default).

`SteamGameServer` is the strict mode and the one the shipped configuration uses.
It runs the 32-bit Steam SDK in-process, so the server must be a Windows x86
build with `CSteamworks.dll` and `steam_api.dll` beside it, Steam must be running
on the same machine, and a `steam_appid.txt` containing the configured
`Authentication.SteamAppId` must sit next to `Batla.Server.exe`. When it comes up
the log says:

```
Steam GameServer ticket validation initialized for AppID 480
```

**That `480` is not a mistake, and changing it to `338180` breaks every login.**
480 is Steam's SpaceWar test app. The 2015 client asks Steam for its session
ticket under that id, not under the game's own, and a ticket is only valid for
the app it was issued for — so the server has to check against the same 480 the
client used. Set `Authentication.SteamAppId` to the game's real id and every
player is refused, with nothing in the log to say why.

## Configuration reference

`server/src/Batla.Server/appsettings.json`, or the same keys as environment
variables with `__` between levels.

| Key | Default | Meaning |
|---|---|---|
| `ListenAddress` | `127.0.0.1` | interface for HTTP and UDP |
| `PublicHost` | `127.0.0.1` | address handed to clients |
| `HttpPort` | `80` | must stay 80; the client cannot use another |
| `UdpPort` | `14242` | game traffic |
| `EnableUdpServer` | `true` | turn off to run the web side alone |
| `MatchDurationSeconds` | `600` | length of a round |
| `Storage.DatabasePath` | `data/batla.db` | SQLite file with everything persistent |
| `Authentication.Mode` | `SteamGameServer` | see above |
| `Authentication.SteamAppId` | `480` | app id tickets are validated against |
| `Authentication.AdmissionLifetimeSeconds` | `120` | how long a UDP admission stays valid |

The rest of the file is gameplay tuning — movement limits, combat validation
tolerances, weapon upgrade effects, economy rates, capture rules. The names say
what they do, and the movement and combat-validation sections are the ones worth
reading before you loosen anything: they are what stops a modified client from
teleporting or shooting through walls.

## Troubleshooting

**The server exits immediately, "address already in use".** Something else holds
port 80. `netstat -ano | findstr :80` names the process.

**The installer says the assembly is not the supported original.** The game
updated, or the file is already patched. Restore from Steam ("Verify integrity of
game files") and run it again.

**The game starts but sits at the login screen.** The client is reaching nothing.
Check that the address it was patched for matches where the server actually
listens, that the server logs an HTTP request when the game starts, and that port
80 is open end to end.

**The client connects over HTTP but never enters a match.** HTTP works and UDP
does not — port 14242 is blocked or not forwarded. The server log shows the
admission being issued but no `Connected` line after it.

**Steam validation refuses everyone.** In `SteamGameServer` mode: Steam is not
running, `steam_appid.txt` is missing next to the executable, or its app id does
not match `Authentication.SteamAppId`. Tickets are issued for one app id and
checked against the same one.

## Documentation

- [`server/docs/protocol.md`](server/docs/protocol.md) — packet layouts, opcodes
  and client behaviour, with the evidence behind each claim. This is the
  compatibility contract.
- [`server/docs/client-name-map.md`](server/docs/client-name-map.md) — obfuscated
  member names mapped to real ones.
- [`server/docs/weapon-upgrades.md`](server/docs/weapon-upgrades.md) — which
  weapon upgrades have an authoritative effect and which are cosmetic.
