# 31. The client messages the Gateway cannot frame

**S:** these are the messages the client sends that the Gateway has no length for, so it cannot find
the end of one. Each row is what the client's own writer emits, read from its instructions: the id,
the fields in the order they go on the wire, and the byte count where the always-written prefix has
one. A server that wants to read one of these has to read the same bytes in the same order.

The layouts come from the 2026-11-27 naming run
([`re/cloud-naming-2026-11-27/names.jsonl`](../re/cloud-naming-2026-11-27/names.jsonl)); every code
address in it was checked against `3.29.3c` by comparing the two executables' `.text` sections. What
was accepted, rejected or left open is in [`REVIEW.md`](../re/cloud-naming-2026-11-27/REVIEW.md).

Three conventions a reader needs to parse any of them:

* The id goes first: a **byte-swapped `u16`** on the instance and login connections, a plain `u8` on
  the patch connection.
* A **wide string** is a `u16` character count then that many UTF-16LE units. A writer's
  `cmp QWORD PTR [this+off], 0x7` / `0xf` is the small-string-optimisation threshold, not a field.
* `BE` in a layout means byte-swapped on the wire; a field without it is written as it sits in memory.

## Instance (26)

| id | what the client's code does |
|---|---|
| `0x000e` | C→S 0x000e writer: u16 id, an 8-byte reference, three u32s and a packed byte; 20 bytes<br>send opening 0x0F + 0x0E, state 2<br>0x000e message class vtable slot 2: reads back the 8-byte reference, the three u32s and the packed byte |
| `0x000f` | C→S 0x000f writer: byte-swapped u16 id and byte-swapped u32 at +0x10; 6 bytes |
| `0x0038` | C→S 0x0038 writer: byte-swapped u16 id and nothing else; 2 bytes<br>C→S 0x0038 sender: sends 0x41 then 0x38, then flushes |
| `0x0059` | C→S 0x0059 writer: 16 bytes including opcode<br>C→S 0x0059 sender; fixed 4/2/2/4/1/1-byte fields<br>C→S 0x0059 reader: swapped u32 at +0x10, swapped u16 at +0x14 and +0x18, swapped u32 at +0x1c, u8, flag; 16 bytes |
| `0x00e4` | C→S 0x00e4 writer: u32, 2 flag bits, u8, u8, a flag bit with a 7-bit value, u16 of the +0x10 object; 12 bytes<br>C→S 0x00e4 sender: keeps the object handle at +0xe160, sends it with a u32, 4 bytes and a u16, then tells +0xa178<br>0x00e4 message class vtable slot 2: reads u32, 3 bytes, a packed byte, then an AtlasNode object reference |
| `0x00e6` | C→S 0x00e6 writer: u16 id, a conditional u16, a hashed byte and a flag byte; 6 bytes<br>C→S 0x00e6 sender: detach and send 0x00e6, then flush<br>C→S 0x00e6 reader: u16 AtlasNode ref at +0x10, u8 MapDeviceRecipes index at +0x20, u8 at +0x30; 4 bytes |
| `0x0121` | C→S 0x0121 writer: u16 id, a 32-byte block, two flag bytes, two conditional wide strings; 36 bytes<br>C→S 0x0121 sender: builds and sends 0x0121, then flushes<br>0x0121 class vtable slot 2: 32 raw bytes at +0x12, u8 at +0x10, u8 at +0x11, wide string at +0x38, wide string at +0x58 |
| `0x012f` | C→S 0x012f writer: byte-swapped u16 id and three conditional wide strings; 2 bytes<br>C→S 0x012f sender: builds and sends 0x012f, then flushes<br>C→S 0x012f reader: three u16-prefixed wide strings into +0x10, +0x30 and +0x50; 2 fixed bytes |
| `0x0130` | C→S 0x0130 and 0x0138 writer: u16 id, four u16 lengths, four conditional wide-string writes; 10 bytes<br>C→S 0x0130 sender: builds and sends 0x0130, then flushes<br>C→S 0x0130 and 0x0138 reader: four u16 BE length-prefixed strings into +0x10, +0x30, +0x50, +0x70 |
| `0x0138` | C→S 0x0138 sender: builds and sends 0x0138, then flushes |
| `0x01a1` | C→S 0x01a1 writer: u16 id, two u32s and a conditional wide string; 10 bytes<br>C→S 0x01a1 sender: builds and sends 0x01a1, then flushes<br>C→S 0x01a1 reader: ntohl u32 at +0x10, u32 at +0x14 with bit 31 as a flag at +0x38, then a wstring; 8 fixed bytes |
| `0x01a2` | C→S 0x01a2 writer: u16 id, two flag bytes, two u32s, a wide string and two more flags; 13 bytes<br>C→S 0x01a2 sender: builds and sends 0x01a2, then flushes<br>C→S 0x01a2 reader: u8 +0x10, ntohl u32 +0x14, wstring +0x18, ntohl u32 +0x38, u8 +0x3c/+0x3d; 11 bytes after the id |
| `0x01e2` | C→S 0x01e2 writer: a compact-int difference then a raw block of that length<br>C→S 0x01e2 sender: builds and sends 0x01e2, then flushes<br>C→S 0x01e2 reader: u8 at +0x10, ntohl u32 at +0x18, compact-int count then that many bytes into +0x20 vector |
| `0x01e4` | C→S 0x01e4 writer: a compact int, a raw block, a u16 and a conditional wide string; 2 bytes<br>C→S 0x01e4 sender: builds and sends 0x01e4, then flushes<br>C→S 0x01e4 reader: u8, ntohl u32, compact-int count and bytes into +0x20, then u16-length-prefixed string at +0x38 |
| `0x01e6` | C→S 0x01e6 writer: byte-swapped u16 and a conditional wide string; 2 bytes<br>C→S 0x01e6 sender: builds and sends 0x01e6, then flushes |
| `0x01e8` | C→S 0x01e8 and 0x01ea writer: byte-swapped u16, a conditional wide string and a flag byte; 3 bytes<br>C→S 0x01e8 sender: builds and sends 0x01e8, then flushes |
| `0x01ea` | C→S 0x01ea sender: builds and sends 0x01ea, then flushes |
| `0x0208` | C→S 0x0208 writer: u16 id, three u32s and a conditional wide string; 14 bytes<br>C→S 0x0208 sender: builds and sends 0x0208, then flushes<br>C→S 0x0208 reader: three BE u32 at +0x10, +0x14, +0x18 then a u16 wide string at +0x20; 14 bytes |
| `0x020d` | C→S 0x020d writer: u16 id, a u32 and a conditional byte/wide-string tail; 7 bytes<br>C→S 0x020d sender: builds and sends 0x020d, then flushes<br>C→S 0x020d reader: BE u32 at +0x10 and a u8 Data/StatisticTrackingMicrotransactionCounterType index at +0x18; 7 bytes |
| `0x0213` | C→S 0x0213 writer: u16 id, three u16s and a byte; 7 bytes<br>C→S 0x0213 sender: builds and sends 0x0213, then flushes<br>C→S 0x0213 reader: BE u16 at +0x10 and +0x12, u8 at +0x14, then a BE u16 count of 12-byte records at +0x18; 7 bytes |
| `0x021f` | C→S 0x021f writer: byte-swapped u16 id only; 2 bytes<br>C→S 0x021f sender: builds and sends 0x021f, then flushes |
| `0x0279` | C→S 0x0279 writer: byte-swapped u16 id only; 2 bytes<br>C→S 0x0279 sender: builds and sends 0x0279, then flushes |
| `0x027f` | C→S 0x027f writer: byte-swapped u16 id and a byte; 3 bytes<br>C→S 0x027f sender: builds and sends 0x027f, then flushes<br>0x27f message class vtable slot 2: u8 at +0x10, then a u8-counted vector of HeistNPC indices at +0x18 |
| `0x0290` | C→S 0x0290 writer: u16 id, a byte, three u32s and a conditional tail; 16 bytes<br>C→S 0x0290 sender: builds and sends 0x0290, then flushes |
| `0x02a5` | C→S 0x02a5 writer: u16 id, a u32, a byte and a step-0x10 loop; 20 bytes<br>C→S 0x02a5 sender: builds and sends 0x02a5, then flushes<br>0x2a5 message class vtable slot 2: BE u32 at +0x10, then a u8 count of 16-byte entries at +0x18 |
| `0x02c4` | C→S 0x02c4 writer: u16 id, a u32 and a u16; 8 bytes<br>C→S 0x02c4 sender: builds and sends 0x02c4, then flushes<br>0x02c4 message class vtable slot 2: BE u32 at +0x10, BE u16 at +0x14, then a blob16 at +0x18 |

## Login (17)

| id | what the client's code does |
|---|---|
| `0x0001` | C→S 0x0001 sender: sends the byte-swapped 2-byte keepalive id alone, then flushes<br>Patch C→S 0x0001 writer: u8 id then one raw byte; 2 bytes, the whole message |
| `0x0002` | C→S 0x0002 writer: byte-swapped u16 id, two u16s and two conditional wide strings; 6 bytes<br>login connect, sends 0x0002<br>patch S→C 0x02 writer: raw id byte, 32-byte root hash, web root and backup web root wide strings; 37+ bytes |
| `0x0006` | C→S 0x0006/0x0007 writer: u16 id, u16 + wstr, byte, two 32-byte blocks, byte<br>C→S 0x0006 sender: builds and sends 0x0006, then flushes |
| `0x0007` | C→S 0x0007 sender: builds and sends 0x0007, then flushes<br>patch S→C 0x07 writer: id byte, u16 +0x10, u16 count and the string bytes at +0x18; 5+ bytes |
| `0x000c` | C→S 0x000c writer: byte-swapped u16 id, a conditional wide string and a byte; 3 bytes<br>C→S 0x000c sender: builds and sends 0x000c, then flushes |
| `0x0018` | character screen → 0x18<br>instance S→C 0x18 writer: id, tagged u16 +0x10, u16 +0x18, raw u16 +0x1a, u32 +0x1c, raw u32 +0x20, args at +0x28 |
| `0x0019` | C→S 0x0019 sender: sends the byte-swapped id and flushes<br>instance S→C 0x19 writer: id, then a wstr at +0x20 (short-string branch); 4+ bytes |
| `0x0021` | C→S 0x0021 sender: sends the byte-swapped id and flushes |
| `0x0023` | C→S 0x0023 sender: sends the byte-swapped id and flushes |
| `0x002a` | C→S 0x002a sender: sends the byte-swapped id and flushes<br>C→S 0x002a reader: three swapped u32, then bytes at +0x1d, +0x1c, +0x1e and +0x1f in that order; 16 bytes |
| `0x002b` | C→S 0x002b sender: sends the byte-swapped id and flushes<br>C→S 0x002b instance writer: u8 +0x10, u16 BE +0x12, raw 8 bytes +0x18, u32 BE +0x20, u32 BE +0x24; 21 bytes<br>C→S 0x002b reader: u8, swapped u16, eight raw bytes at +0x18, swapped u32 at +0x20 and +0x24; 19 bytes |
| `0x0039` | C→S 0x0039 sender: sends the byte-swapped id and flushes |
| `0x003a` | C→S 0x003a sender: sends the byte-swapped id and flushes |
| `0x003f` | C→S 0x003f sender: sends the byte-swapped id and flushes |
| `0x0040` | C→S 0x0040 sender: sends the byte-swapped id and flushes |
| `0x0042` | C→S 0x0042 sender: sends the byte-swapped id and a byte, then jumps to flush |
| `0x0046` | C→S 0x0046 sender: sends the byte-swapped id and flushes |

## Patch (3)

| id | what the client's code does |
|---|---|
| `0x0003` | C→S 0x0003 writer: byte id and a conditional wide string; 1 byte<br>C→S 0x0003 sender: sends the 0x0003 patch request and flushes<br>C→S 0x0003 writer: u32, u16-length string, 32-byte blobs at +0x54/+0x34/+0x74, four bytes; 108 bytes fixed |
| `0x0005` | C→S 0x0005 writer: byte id only; 1 byte<br>C→S 0x0005 writer: u8, blobs at +0x28/+0x48 (32 bytes each), u8, u16-length byte string; 70 bytes fixed |
| `0x0008` | C→S 0x0008 writer: byte id, a u16 length and conditional bytes; 3 bytes<br>C→S 0x0005 and 0x0008 sender: builds and sends the patch requests, then flushes<br>C→S 0x0008 sender: swapped u32 (+0xa3c), raw u64 (+0xa40), flush, clears +0xa3c; dl==0 calls slot 0xb60 with a string |

## The seventeen messages with no class object

Sixteen login messages and one instance message have no message class: the sender writes the id
inline and there is no writer method. What each sender emits, read from its send calls:

| connection | id | what the sender puts on the wire |
|---|---|---|
| login | `0x0001` | the swapped id alone (keepalive) |
| login | `0x0008` | swapped u32 (at `+0xa3c`), raw 8 bytes, then more |
| login | `0x0018` | the swapped id alone (character screen; the sender is 3.9 KB, the message is not) |
| login | `0x0019` | the swapped id alone |
| login | `0x001c` | id, a u16 (the caller's, or the one at `+0xe58`), a byte |
| login | `0x0021` | the swapped id alone |
| login | `0x0023` | the swapped id alone |
| login | `0x002a` | id, one byte, one counted wide string |
| login | `0x002b` | id, one byte, one counted wide string |
| login | `0x0039` | the swapped id alone |
| login | `0x003a` | id, one byte |
| login | `0x003f` | id, one counted wide string |
| login | `0x0040` | id, one counted wide string |
| login | `0x0042` | id, one byte |
| login | `0x0045` | id, two u16s |
| login | `0x0046` | id, a u32 (character-create path) |
| instance | `0x0085` | built around a caller-supplied wide string (the sender is 314 lines) |

## What this page does not say

It gives the bytes and their order, not what they mean. Turning `u32 at +0x10` into a field a server
can act on takes a client run with a known input (the live testing notes describe how) or a reader of
that message's own class. What it does say is enough to find the end of a message and to check a
field width against the writer that produced it.

