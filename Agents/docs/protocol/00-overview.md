# 00 — End-to-end overview: from launch to the in-game HUD

Client: Path of Exile **3.29.3c**, `Client/Game.exe` (image base `0x140000000`), run as the patched copy
`Client/Game.patched.exe`. Every address in these documents is a Ghidra VA in that image. State of 2026-10-16: the
patched client logs in to our servers, lists characters, connects to our instance server, generates Lioneye's Watch,
creates the local player and shows the in-game HUD.

![first in-game frame](../re/evidence/2026-10-16-first-in-game.jpg)

## Processes and ports

| Our process | Port | Role | Client side |
|---|---|---|---|
| `GameServer.Patch` | tcp/12995 + http/8080 | patching protocol (version 7) and a web root that serves only `gateway_list.txt` | started with `--patching-server 127.0.0.1:12995` |
| `GameServer.Auth serve` | tcp/20493 | login server: key exchange, account login, character list, instance assignment | host:port from `gateway_list.txt` |
| `GameServer.Gateway` | tcp/6112 | instance (game) server: area, player, inventories, enter area | host:port from login message 0x14 |
| `GameServer.Host` | tcp/7000 | separate JSON-lines dev protocol (not the official client) | Waypoint's Accounts tab |

Auth and Gateway share `data/instance-secret.bin`. The instance key for a session is
`HMAC-SHA512(secret, ticket)`, and the ticket travels in login 0x14 (see [01](01-login.md) and [02](02-instance-connection.md)).

## The whole conversation

```mermaid
sequenceDiagram
    participant C as Client (Game.patched.exe)
    participant P as Patch :12995
    participant A as Auth :20493
    participant G as Gateway :6112
    C->>P: hello v7
    P->>C: welcome (root hash of local GGPK, web roots = http://127.0.0.1:8080/)
    Note over C: "No patching required" → login screen
    C->>A: 0x0002 ephemeral DH key (plaintext)
    A->>C: 0x0002 server key + DSA signature (plaintext)
    Note over C,A: Salsa20 from here (key = SHA-512(DH2 secret))
    C->>A: 0x03 account login (SHA-256 of UTF-16LE password)
    A->>C: 0x04 result 0, flags 0x20 (verified)
    A->>C: 0x1b character list push (empty)
    C->>A: 0x18 (character screen opened)
    A->>C: 0x15 character entries
    C->>A: 0x0e (Play)
    A->>C: 0x14 instance: host, port, address, area hash, ticket, 64-byte key
    C->>G: 0x0F ticket, 0x0E hello (plaintext)
    G->>C: 0x11 start encryption (plaintext)
    Note over C,G: Salsa20 from here (key = the 64 bytes from 0x14)
    G->>C: 0x1d area (instance id, area hash, seed, level)
    Note over C: generates 1_1_town
    C->>G: 0x7d tile hash, doodad hash
    G->>C: 0x22 local player id
    G->>C: 0x2bb create object (the Witch, component blob)
    G->>C: 117 × 0xc0 add inventory (one per Inventories.dat row)
    G->>C: 0x3d Atlas tree presets, 0x33 Passive Skill Tree
    G->>C: 0x21 enter area
    G->>C: 0x1a9 player enters wake zone (drawn, updates)
    Note over C: world activation, player bound, state 3, HUD
    loop every 100–500 ms
        C->>G: 0x1b tick
        G->>C: 0x1c ack (u32 = idle HNC bytes)
    end
    C->>G: 0x25 use skill at location (Move, on click)
    G->>C: 0x1ab action started (echo; client walks)
```

## Documents

| Doc | Content |
|---|---|
| [01-login.md](01-login.md) | login connection: handshake, framing, message set, our login server, live flow |
| [02-instance-connection.md](02-instance-connection.md) | instance connect path, opening, encryption switch, read loop, handler groups, dispatcher, state machine |
| [03-area-and-world.md](03-area-and-world.md) | 0x1d area, 0x7d, world message queueing, 0x22, 0x21, enter-area handler, spatial index |
| [04-player-entity.md](04-player-entity.md) | object type register, MurmurHash2 key, 0x2bb, component blob, each component's serializer |
| [05-inventories-and-ui.md](05-inventories-and-ui.md) | inventory manager, 0xc0, Inventories.dat, 0x3d Atlas tree presets, UI prerequisites |
| [07-latency-visibility-movement.md](07-latency-visibility-movement.md) | tick/ack 0x1b/0x1c, the HNC side channel, wake zone 0x1a9 (visibility), movement 0x25/0x1ab, world object messages |
| [08-area-transitions.md](08-area-transitions.md) | exit objects (AreaTransition) placed in an area |
| [09-area-change.md](09-area-change.md) | changing area: 0x24 → 0x2b4 → 0x2cd → 0x27, instance chooser 0xae/0xaf, instance registry |
| [10-chat-and-commands.md](10-chat-and-commands.md) | chat input 0x15, server text (0x0d message box, 0x12d notices), stats update 0x1b3, dev slash commands |
| [06-debugging-log.md](06-debugging-log.md) | chronological log of every live run, crash and fix |
| [address-index.md](address-index.md) | every client address used, by area |
| [../re/tooling.md](../re/tooling.md) | Ghidra headless scripts, Python helpers, Frida via REA, GGPK dump tool |
| [../dev/live-testing.md](../dev/live-testing.md) | running a live test safely, env vars, what to expect, troubleshooting |

Older notes: `Agents/docs/re/003`–`004` predate the login work and contain errors (for example "login is HTTPS"). `Agents/docs/re/007`–`010`
are the working notes these documents were consolidated from. When they disagree, these documents are newer.

## The evidence files, and what their columns mean

`Agents/docs/protocol/c2s.json` and `schema.json` are generated from the client's own classes. Two of
`c2s.json`'s columns have a meaning that is not obvious from their names, and reading them the
obvious way is wrong:

**`vtable` is the message class's vtable *base*.** The class has four slots:

| slot | is |
|---|---|
| base + 0x00 | scalar deleting destructor |
| base + 0x08 | the **writer** (what goes on the wire) |
| base + 0x10 | the reader (what the client expects back) |
| base + 0x18 | copy factory |

So a writer's address is `vtable + 8`, not the column's value. Verified against 369 of 369 rows in the
2026-11-27 run.

**`fixed` counts bytes in code order, and counts a loop once.** It excludes a trailing compact integer
and a trailing wide string, whose length is in the message. It agrees with the writer for 63 of 68
messages; for the other five the writer's constant and the real size differ, and the reason is in each
case a count that the column does not multiply out:

| id | writer | `fixed` | real | why |
|---|---|---|---|---|
| `0x0015` | `0x141f97a10` | 7 | 5 | `u16 id`, a wide-string char count, an item count, then `2×chars + 4×count`; 7 counts the two count fields |
| `0x001b` | (writer A) | 7 | 7 | the last field is not a plain `u32`: 14 bits of `this+0x10` merged with 18 bits of HNC state, swapped as one word |
| `0x00d3` | `0x141f9d7d0` | 8 | 6 | `u16 id`, BE `u16`, two bytes, an element count, then 2 bytes per element; 8 = 6 + one element |
| `0x00e1` | `0x141f9e240` | 14 | 11 | `u16 id`, BE `u32`, a flag byte, two bytes, a count, then 3 bytes per element; 14 = 11 + one element |
| `0x028f` | `0x141fa49e0` | 6 | 7 | `u16 id`, a byte, two 1-byte array lengths, two bytes; the array lengths are what the column misses |

The layouts behind these numbers are in [31-unread-client-messages.md](31-unread-client-messages.md),
and the run that produced them is in [`../re/cloud-naming-2026-11-27/`](../re/cloud-naming-2026-11-27/).

## Conventions

- **Message framing** (login and instance): `u16 id` big-endian, then fields, no length prefix and no terminator. A
  reader has to know every layout. Field encodings are in [01-login.md](01-login.md#3-framing-and-field-encodings).
- **Message fields are big-endian. The 0x2bb component blob is little-endian** (it is read with memcpy).
- `+0x…` means a field offset inside the client object named in context (message object, component, instance client).
  Message objects store `u16 id` at `+8` and fields from `+0x10`.
- "Case N" means a case of the instance dispatcher's switch, which is not the message id. `F:/LocalExile-RE-Database/scripts/re/dispatch_ids.py`
  maps ids to cases.
- Code: `src/GameServer.Core/Protocol/Login/*`, `src/GameServer.Core/Protocol/Instance/*`,
  `src/GameServer.Core/Protocol/Patch/*`, servers in `src/GameServer.{Auth,Gateway,Patch}`. Tests in
  `tests/GameServer.Core.Tests`.
