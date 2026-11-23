"""Cross-reference scans over `.text` without a disassembler.

The RIP-relative trick is the whole point: a x64 `lea rax,[rip+X]` stores the
distance, not the address, so a naive "search for the vtable's 8 bytes" finds
nothing.  Decoding `modrm.mod == 00 && modrm.rm == 101` and adding the
instruction end recovers the target with two `struct.unpack`s -- no capstone, no
build step, fast enough on a 79 MB image.

Origins: the `match_imm` semantics ("read int32 at match+1, add 5") are the same
idea as the 52pojie feature-scan threads (thread-2138991 / thread-2134785); the
scan here is byte-level instead of SIMD.

Commands
    vtable <va> [...]      every site that loads a vtable address (RIP-relative)
    imm <value> [...]      `.text` sites of `mov r32, imm32`
    bytes <hex pattern>    raw signature, `??` = wildcard byte, `?4` = low nibble
    callers <va> [...]     direct `E8 rel32` callers only (no tails, no imports)

Every reported site is a virtual address.  Pair it with `xdata.py func` to find
the function it belongs to.

Note: this scans bytes, not instructions, so a match can in principle start
inside another instruction's operand.  For the call sites this matters in theory
only; the numbers quoted in the notes were each confirmed by decompiling the
owning function.
"""
import re
import struct
import sys

import pe as P
import xdata as X

REX = set(range(0x40, 0x50))
RIP_OPS = {0x8B, 0x8D, 0x89, 0x8A, 0x8C}


def rip_targets(pe, want=None, text_lo=None, text_hi=None):
    """Yield (site_va, target_va) for RIP-relative memory operands in `.text`."""
    blob, base = pe.scan_section(".text")
    n = len(blob)
    out = []
    i = 0
    while i < n - 8:
        b = blob[i]
        j = i
        if b in REX:
            j = i + 1
            if j >= n:
                break
            b = blob[j]
        elif i > 0 and blob[i - 1] in REX:
            # already reported as the REX-prefixed form of the same instruction
            i += 1
            continue
        if b not in RIP_OPS:
            i += 1
            continue
        modrm = blob[j + 1]
        if (modrm & 0xC7) != 0x05:
            i += 1
            continue
        rel = struct.unpack_from("<i", blob, j + 2)[0]
        tgt = base + (j + 6) + rel
        if want is None or tgt in want:
            if (text_lo is None or text_lo <= tgt < text_hi) if text_hi else True:
                out.append((base + i, tgt))
        i += 1
    return out


def callers(pe, target):
    blob, base = pe.scan_section(".text")
    out = []
    i = blob.find(b"\xe8")
    while i >= 0:
        if i + 5 <= len(blob):
            rel = struct.unpack_from("<i", blob, i + 1)[0]
            if base + i + 5 + rel == target:
                out.append(base + i)
        i = blob.find(b"\xe8", i + 1)
    return out


def imm_sites(pe, value):
    """`mov r32, imm32` sites (B8..BF, with optional REX.B prefix)."""
    blob, base = pe.scan_section(".text")
    pat = struct.pack("<I", value & 0xFFFFFFFF)
    out = []
    for i in range(len(blob) - 6):
        if blob[i] in REX and blob[i + 1] in range(0xB8, 0xC0):
            if blob[i + 2:i + 6] == pat:
                out.append(base + i)
        elif blob[i] in range(0xB8, 0xC0) and blob[i + 1:i + 5] == pat:
            out.append(base + i)
    return out


def parse_pattern(text):
    parts = text.split()
    out = b""
    mask = b""
    for p in parts:
        if p == "??":
            out += b"\0"
            mask += b"\0"
        elif "?" in p:
            v = 0
            m = 0
            for ch in p:
                v <<= 4
                m <<= 4
                if ch not in "?":
                    v |= int(ch, 16)
                    m |= 0xF
            out += bytes([v])
            mask += bytes([m])
        else:
            v = int(p, 16)
            out += bytes([v])
            mask += b"\xff"
    return out, mask


def bytes_sites(pe, pattern, mask):
    blob, base = pe.scan_section(".text")
    out = []
    for i in range(len(blob) - len(pattern)):
        ok = True
        for k in range(len(pattern)):
            if blob[i + k] & mask[k] != pattern[k]:
                ok = False
                break
        if ok:
            out.append(base + i)
    return out


def main(argv):
    exe, argv = P.pick_exe(argv)
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 2
    pe = P.load(exe)
    funcs = X.Functions(pe)
    cmd = argv[0]

    def show(site, extra=""):
        f = funcs.of(site)
        if f:
            print("    %#x  in %#x..%#x (%d B)%s" % (site, f[0], f[1], f[1] - f[0], extra))
        else:
            print("    %#x  (outside .pdata)%s" % (site, extra))

    if cmd == "vtable":
        want = {int(a, 16) for a in argv[1:]}
        hits = rip_targets(pe, want)
        for site, tgt in hits:
            print("%#x <- %#x" % (tgt, site))
        print("%d site(s)" % len(hits))
        return 0

    if cmd == "imm":
        for a in argv[1:]:
            v = int(a, 16)
            sites = imm_sites(pe, v)
            print("imm %#x: %d site(s)" % (v, len(sites)))
            for s in sites[:40]:
                show(s)
        return 0

    if cmd == "bytes":
        pat, mask = parse_pattern(argv[1])
        sites = bytes_sites(pe, pat, mask)
        print("%d site(s)" % len(sites))
        for s in sites[:40]:
            show(s)
        return 0

    if cmd == "callers":
        for a in argv[1:]:
            t = int(a, 16)
            sites = callers(pe, t)
            print("callers of %#x: %d" % (t, len(sites)))
            for s in sites[:40]:
                show(s)
        return 0

    print("unknown command %r" % cmd, file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))