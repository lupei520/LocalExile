"""Is RTTI present in this build?  Two independent falsifiable tests.

The answer decides whether a class name can be read from a vtable at all, so it
is worth answering with evidence rather than with the build flag guess.

Test 1 -- read `*(vtable - 8)`.  With `/GR` (MSVC x64) that qword is the VA of a
`_RTTICompleteObjectLocator` in `.rdata`.  With `/GR-` it is a code address (the
compiler still emits a slot there, but it no longer points at a locator).

Test 2 -- scan **every section** for a locator: `signature == 1`, a plausible
class-hierarchy offset, and a `pTypeDescriptor` that resolves to a real `.?AV…`
string.  The string table matters: on this client the descriptors are NOT in
`.rdata` (measured: 0 of 5,320 `. ?AV` occurrences), they are in `.data`.  A scan
that only looks at `.rdata` therefore reports "no RTTI" for the wrong reason.

    python scripts/re/static/rtti.py probe 0x1434d5df8 0x14323e928
    python scripts/re/static/rtti.py scan

Result on `Client/Game.patched.exe`: 16,286 `signature == 1` candidates (mostly
integer coincidences), **0** with a type-descriptor that names a string, and
every probed `vtable - 8` pointing into `.text` -- so the build has no usable
type information, and the descriptor *strings* that do exist are never referenced
from code either (see `names.py`).
"""
import struct
import sys

import pe as P

LOCATOR_SIG = 1


def descriptor_map(pe):
    """{va: string} for every `.?A` string in the image."""
    out = {}
    for s in pe.sections:
        blob = pe.data[s.rawptr:s.rawptr + s.rawsize]
        pos = 0
        while True:
            i = blob.find(b".?A", pos)
            if i < 0:
                break
            pos = i + 1
            j = blob.find(b"\0", i)
            if j < 0 or j - i > 800:
                continue
            out[s.va + i] = blob[i:j].decode("latin1")
    return out


def probe(pe, va):
    q = pe.u64(va - 8)
    sec = pe.section_of(q) if q is not None else None
    print("%#x: *(vt-8) = %s  in %s  -> %s" % (
        va, ("%#x" % q) if q is not None else "?", sec.name if sec else "no section",
        "RTTI OBJECT (locator expected)" if sec and sec.name == ".rdata" else "NO RTTI (code, not a locator)"))
    return sec is not None and sec.name == ".rdata"


def scan(pe):
    strings = descriptor_map(pe)
    print("type-descriptor strings: %d (%d unique)" % (len(strings), len(set(strings.values()))))
    total = 0
    confirmed = []
    for s in pe.sections:
        blob = pe.data[s.rawptr:s.rawptr + s.rawsize]
        for i in range(0, len(blob) - 20, 4):
            if blob[i:i + 4] != b"\x01\x00\x00\x00":
                continue
            total += 1
            off, cd, ptd, pcd = struct.unpack_from("<iiii", blob, i + 4)
            if not (0 <= off < 0x200000 and 0 <= cd < 0x200000):
                continue
            name = strings.get(ptd)
            if name is None:
                continue
            confirmed.append((s.va + i, name))
    print("signature==1 candidates in all sections: %d" % total)
    print("... of which a type-descriptor string resolves: %d" % len(confirmed))
    for va, name in confirmed[:10]:
        print("  %#x %s" % (va, name[:90]))
    return len(confirmed)


def main(argv):
    exe, argv = P.pick_exe(argv)
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 2
    pe = P.load(exe)
    if argv[0] == "probe":
        hits = [probe(pe, int(a, 16)) for a in argv[1:]]
        return 0 if not any(hits) else 0
    if argv[0] == "scan":
        n = scan(pe)
        return 0 if n else 0
    print("unknown command %r" % argv[0], file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))