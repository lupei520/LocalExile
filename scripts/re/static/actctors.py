"""ActionTypes HASH16 -> the constructor that builds that action.

With no RTTI the only link between a data row and code is the hash literal.  The
client builds an ActionType as

    mov edx, <HASH16>        ; the hash is the second argument
    lea rax, [<vtable>]      ; the object's vtable follows within ~64 bytes

so a single pass over `.text` collecting `mov r32, imm32` and RIP-relative `lea`
is enough to pair them, and vtable slot 0 then names the class' own constructor.

    python scripts/re/static/actctors.py                  # all rows -> notes/
    python scripts/re/static/actctors.py --row 547 --row 544
    python scripts/re/static/actctors.py --out DIR --db PATH

Measured on this build: 1,351 `ActionTypes` rows, 1,232 located, 616 distinct
constructor bodies, 13.7 s.  (The first version walked all 228,352 `lea` sites per
row and took 3 m 40 s; pairing from the immediate side makes it linear.)

Two rules keep the pairing honest, both learned the hard way:

* **Pair with the NEAREST following `lea`, not with every `lea` within the
  window.** Every one of these constructors also loads the base-class this-adjust
  vtable (`0x14323e408`, slot 0 `0x14193de00`) a few bytes earlier; a "within 64
  bytes" window reports both and the base one is a false positive.
* **Slot 0 must be code and the table must have 3 code entries**, otherwise a
  `lea` into `.rdata` that merely happens to sit near the immediate is accepted.

The hash is also the *skill* id's high bits -- the client skill space is
`HASH16 & 0x3FFF`. Do not reverse that transformation here.
"""
import json
import os
import pathlib
import sqlite3
import struct
import sys

import pe as P
import xdata as X

REG32 = "eax ecx edx ebx esp ebp esi edi".split()
PAIR_WINDOW = 64


def mov_imm_sites(pe, wanted):
    """[(site, reg, value)] for `(41) B8..BF imm32` where value in wanted."""
    blob, base = pe.scan_section(".text")
    out = []
    n = len(blob)
    for i in range(n - 6):
        j = i
        if blob[i] in range(0x40, 0x50):
            j = i + 1
        elif i > 0 and blob[i - 1] in range(0x40, 0x50):
            # already counted as the REX-prefixed form of the same instruction
            continue
        if j >= n or not (0xB8 <= blob[j] <= 0xBF):
            continue
        if j + 5 > n:
            continue
        val = struct.unpack_from("<I", blob, j + 1)[0]
        if val in wanted:
            out.append((base + i, REG32[blob[j] - 0xB8], val))
    return out


def lea_sites(pe):
    """[(site, target)] for `(48|4C) 8D modrm(rip)` -- sorted by site."""
    blob, base = pe.scan_section(".text")
    out = []
    for i in range(len(blob) - 7):
        if blob[i] in (0x48, 0x4C) and blob[i + 1] == 0x8D and (blob[i + 2] & 0xC7) == 0x05:
            disp = struct.unpack_from("<i", blob, i + 3)[0]
            out.append((base + i, base + i + 7 + disp))
    return out


def read_vtable(pe, va, depth=3):
    ptrs = []
    for i in range(depth):
        p = pe.u64(va + 8 * i)
        if p is None or not pe.in_code(p):
            return None
        ptrs.append(p)
    return ptrs


def main(argv):
    exe, argv = P.pick_exe(argv)
    out_dir = pathlib.Path(os.path.join(P.repo_root(), "Tools", "re", "out", "shaper", "notes"))
    db = os.path.join(P.repo_root(), "data", "client.db")
    rows_wanted = []
    i = 0
    while i < len(argv):
        if argv[i] == "--out":
            out_dir = pathlib.Path(argv[i + 1])
            i += 2
        elif argv[i] == "--db":
            db = argv[i + 1]
            i += 2
        elif argv[i] == "--row":
            rows_wanted.append(int(argv[i + 1]))
            i += 2
        elif argv[i] in ("-h", "--help"):
            print(__doc__)
            return 2
        else:
            i += 1

    if not os.path.exists(db):
        print("no client database at %s (run scripts/dev/client-sql.ps1 first)" % db, file=sys.stderr)
        return 2

    pe = P.load(exe)
    funcs = X.Functions(pe)
    rows = sqlite3.connect(db).execute(
        "select _row, Id, HASH16 from ActionTypes order by _row").fetchall()
    hashes = {h for _, _, h in rows if isinstance(h, int)}
    print("ActionTypes rows: %d, distinct HASH16: %d" % (len(rows), len(hashes)))

    imm = mov_imm_sites(pe, hashes)
    leas = lea_sites(pe)
    leas.sort()
    lea_sites_at = [s for s, _ in leas]
    import bisect
    print("mov-imm sites: %d, rip-relative lea sites: %d" % (len(imm), len(leas)))

    def nearest_lea(site):
        k = bisect.bisect_left(lea_sites_at, site + 2)
        best = None
        while k < len(leas) and leas[k][0] - site <= PAIR_WINDOW:
            cand = leas[k]
            if read_vtable(pe, cand[1]):
                if best is None or cand[0] < best[0]:
                    best = cand
            k += 1
        return best

    by_hash = {}
    for site, reg, val in imm:
        by_hash.setdefault(val, []).append((site, reg))

    found = []
    for row, ident, h in rows:
        if not isinstance(h, int):
            continue
        if rows_wanted and row not in rows_wanted:
            continue
        hits = []
        for site, reg in by_hash.get(h, ()):
            pair = nearest_lea(site)
            if not pair:
                continue
            vt = read_vtable(pe, pair[1])
            f = funcs.of(site)
            hits.append({
                "hash": h, "id": ident, "row": row, "imm_at": site, "reg": reg,
                "vtable": pair[1], "ctor_slot0": vt[0],
                "func": ("%#x..%#x" % (f[0], f[1])) if f else None,
            })
        if hits:
            found.append({"row": row, "id": ident, "hash": h, "sites": hits})

    out_dir.mkdir(parents=True, exist_ok=True)
    (out_dir / "actiontype-ctors.json").write_text(json.dumps(found, indent=1), encoding="utf-8")

    ctors = {}
    for f in found:
        for s in f["sites"]:
            ctors.setdefault(s["ctor_slot0"], []).append(f["id"])
    lines = [
        "# ActionTypes -> constructor site (build has no RTTI)",
        "",
        "* rows in `ActionTypes`: %d" % len(rows),
        "* rows located: **%d**" % len(found),
        "* distinct constructor bodies: %d" % len(ctors),
        "* generated by `scripts/re/static/actctors.py`",
        "",
        "`imm site` is the `mov r32,<HASH16>`; `vtable` is the **nearest following**",
        "rip-relative `lea` (the base-class this-adjust table `0x14323e408` that every",
        "constructor also loads is deliberately skipped); `ctor` is vtable slot 0.",
        "",
        "| row | Id | HASH16 | imm site | reg | vtable | ctor |",
        "|---|---|---|---|---|---|---|",
    ]
    for f in found:
        for s in f["sites"]:
            lines.append("| %d | %s | %#x | %#x | %s | %#x | %#x |" % (
                f["row"], f["id"], f["hash"], s["imm_at"], s["reg"], s["vtable"], s["ctor_slot0"]))
    (out_dir / "actiontype-ctors.md").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("located %d rows, %d distinct ctors" % (len(found), len(ctors)))
    print("-> %s" % (out_dir / "actiontype-ctors.md"))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))