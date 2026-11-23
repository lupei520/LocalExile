"""Composite check: vtable -> the code that registers it -> the ActionTypes row.

Answers the two questions a class name cannot: *which function builds an object
of this class*, and *which data row does that class implement*.  With no RTTI the
chain is

    vtable  --RIP lea-->  a site inside a .pdata function
            --mov r32, imm32 in that body-->  HASH16  -->  ActionTypes row

    python scripts/re/static/vt_owner.py 0x1434d5df8 0x1433a1110
    python scripts/re/static/vt_owner.py --hash 0x9aa0

Each vtable is referenced by **one or two** sites, and every one of them is a
construction site: a factory (component probes, allocation, base constructor,
vptr write) or a copy constructor (`sub_1419E5750()`, vptr write, field copies).
"The second reference is the destructor" is wrong for this program.

`--hash` inverts the search and is noisy by construction: it reports every
function that moves that hash into a register, and a function that forwards to
two different constructors will surface an unrelated vtable.  Use
`actctors.py --row` to locate and this tool to confirm, not the other way round.
"""
import bisect
import os
import sqlite3
import struct
import sys

import pe as P
import xdata as X

REG32 = "eax ecx edx ebx esp ebp esi edi".split()
PAIR_WINDOW = 64


def lea_sites(pe):
    """[(site, target)] for `(48|4C) 8D modrm(rip)`, sorted by site."""
    blob, base = pe.scan_section(".text")
    out = []
    for i in range(len(blob) - 7):
        if blob[i] in (0x48, 0x4C) and blob[i + 1] == 0x8D and (blob[i + 2] & 0xC7) == 0x05:
            disp = struct.unpack_from("<i", blob, i + 3)[0]
            out.append((base + i, base + i + 7 + disp))
    return out


def mov_imms(pe, lo, hi):
    """[(site, reg, value)] for `(41) B8..BF imm32` in [lo, hi)."""
    blob, base = pe.scan_section(".text")
    out = []
    for j in range(max(0, lo - base), min(hi - base, len(blob) - 6)):
        k = j
        if blob[j] in range(0x40, 0x50):
            k = j + 1
        elif j > 0 and blob[j - 1] in range(0x40, 0x50):
            # the REX-prefixed form of the instruction already counted at j-1
            continue
        if k >= len(blob) or not (0xB8 <= blob[k] <= 0xBF):
            continue
        out.append((base + j, REG32[blob[k] - 0xB8], struct.unpack_from("<I", blob, k + 1)[0]))
    return out


def rows_by_hash(db):
    if not os.path.exists(db):
        return {}
    cur = sqlite3.connect(db).execute("select _row, Id, HASH16 from ActionTypes")
    return {h: (row, ident) for row, ident, h in cur if isinstance(h, int)}


def row_in(pe, rows, f):
    if not f:
        return []
    return [m for m in mov_imms(pe, f[0], f[1]) if m[2] in rows]


def main(argv):
    exe, argv = P.pick_exe(argv)
    db = os.path.join(P.repo_root(), "data", "client.db")
    args = []
    i = 0
    while i < len(argv):
        if argv[i] == "--db":
            db = argv[i + 1]
            i += 2
        elif argv[i] in ("-h", "--help"):
            print(__doc__)
            return 2
        else:
            args.append(argv[i])
            i += 1
    if not args:
        print(__doc__)
        return 2

    pe = P.load(exe)
    funcs = X.Functions(pe)
    rows = rows_by_hash(db)
    if not rows:
        print("no ActionTypes at %s (run scripts/dev/client-sql.ps1 first)" % db, file=sys.stderr)
        return 2

    if args[0] == "--hash":
        want = int(args[1], 16)
        leas = lea_sites(pe)
        lea_at = [s for s, _ in leas]
        hits = [m for m in mov_imms(pe, 0x140001000, 0x140001000 + 0x2f4bb6e) if m[2] == want]
        print("mov-imm sites carrying %#x: %d" % (want, len(hits)))
        for site, reg, _ in hits:
            f = funcs.of(site)
            print("  %#x in %s" % (site, ("%#x..%#x (%d B)" % (f[0], f[1], f[1] - f[0])) if f else "no function"))
            same = [m for m in row_in(pe, rows, f) if m[2] != want]
            for m in same[:3]:
                row, ident = rows[m[2]]
                print("      also carries row %d %s (%#x) -- shared helper?" % (row, ident, m[2]))
            k = bisect.bisect_left(lea_at, site + 2)
            while k < len(leas) and leas[k][0] - site <= PAIR_WINDOW:
                print("      nearest lea -> %#x" % leas[k][1])
                k += 1
                break
        return 0

    for a in args:
        vt = int(a, 16)
        sites = [s for s, t in lea_sites(pe) if t == vt]
        print("%#x: %d reference(s)%s" % (vt, len(sites), "" if len(sites) in (1, 2) else "  <-- unexpected"))
        for site in sites:
            f = funcs.of(site)
            if not f:
                print("  %#x not inside a .pdata function" % site)
                continue
            print("  %#x in %#x..%#x (%d B)" % (site, f[0], f[1], f[1] - f[0]))
            found = row_in(pe, rows, f)
            if not found:
                print("      no ActionTypes hash in this body -- copy constructor?")
            for _, reg, val in found:
                row, ident = rows[val]
                print("      mov %s, %#x -> row %d %s" % (reg, val, row, ident))
        print()
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))