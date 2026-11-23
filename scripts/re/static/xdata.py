"""x64 exception directory: `.pdata` boundaries and `.xdata` unwind info.

`.pdata` is an array of `RUNTIME_FUNCTION { DWORD begin; DWORD end; DWORD unwind; }`
(RVAs), sorted by `begin`.  On this client it holds **148,967** entries, which is
the cheapest complete function map available without a disassembler: leaf
functions that touch no non-volatile register have no entry, so the count is a
lower bound, not a total.

`.xdata` is what makes the map *useful* rather than merely complete:

* `size of prolog` -- a byte-pattern scanner can skip the register-save block, so
  a `mov edx, imm32` search cannot match inside it.
* `UNW_FLAG_CHAININFO` -- the entry is a **thunk or a split function body**: its
  prologue belongs to another function. This client has **44,271** chained
  entries, so "one function = one contiguous .text range" is not safe to assume.
* `UNW_FLAG_EHANDLER/UHANDLER` -- a try/catch boundary lives there.

    python scripts/re/static/xdata.py stats
    python scripts/re/static/xdata.py func 0x1419b0ca0 0x1412bb160
"""
import bisect
import struct
import sys

import pe as P

UNW_FLAG_EHANDLER = 0x1
UNW_FLAG_UHANDLER = 0x2
UNW_FLAG_CHAININFO = 0x4

UWOP = {
    0: "PUSH_NONVOL", 1: "ALLOC_LARGE", 2: "ALLOC_SMALL", 3: "SET_FPREG",
    4: "SAVE_NONVOL", 5: "SAVE_NONVOL_FAR", 6: "EPILOG(6)", 7: "EPILOG(7)",
    8: "SAVE_XMM128", 9: "SAVE_XMM128_FAR", 10: "PUSH_MACHFRAME",
}


class Functions:
    def __init__(self, pe):
        self.pe = pe
        rva, size = pe.dir_rva(3)          # IMAGE_DIRECTORY_ENTRY_EXCEPTION
        blob = pe.read(pe.image_base + rva, size) if rva else None
        self.entries = []
        if blob:
            for i in range(0, len(blob) - 11, 12):
                b, e, u = struct.unpack_from("<III", blob, i)
                if b == 0 and e == 0:
                    continue
                self.entries.append((pe.image_base + b, pe.image_base + e, u))
        self.entries.sort()
        self.begins = [b for b, _, _ in self.entries]

    def of(self, va):
        i = bisect.bisect_right(self.begins, va) - 1
        if i >= 0:
            t = self.entries[i]
            if t[0] <= va < t[1]:
                return t
        # a split/chained body can start above an address that sits in the
        # parent; fall back to a containing-range search
        for t in self.entries[max(0, i - 4):i + 2]:
            if t[0] <= va < t[1]:
                return t
        return None

    def unwind(self, rva):
        pe = self.pe
        head = pe.read(pe.image_base + rva, 4)
        if head is None or len(head) < 4:
            return None
        version = head[0] & 0x7
        flags = head[0] >> 3
        prolog = head[1]
        ncode = head[2]
        frame_reg = head[3] & 0xF
        frame_off = head[3] >> 4
        raw = pe.read(pe.image_base + rva + 4, ncode * 2) or b""
        codes = [(raw[i], raw[i + 1] & 0xF, raw[i + 1] >> 4) for i in range(0, len(raw) - 1, 2)]
        info = {
            "version": version, "flags": flags, "prolog": prolog, "codes": codes,
            "frame_reg": frame_reg, "frame_off": frame_off,
            "chained_to": None, "handler": None,
        }
        tail = rva + 4 + ncode * 2
        if flags & UNW_FLAG_CHAININFO:
            tail = (tail + 3) & ~3
            ch = pe.read(pe.image_base + tail, 12)
            if ch:
                b, e, u = struct.unpack_from("<III", ch, 0)
                info["chained_to"] = (pe.image_base + b, pe.image_base + e, u)
        elif flags & (UNW_FLAG_EHANDLER | UNW_FLAG_UHANDLER):
            h = pe.read(pe.image_base + tail, 4)
            if h:
                info["handler"] = pe.image_base + struct.unpack_from("<I", h, 0)[0]
        return info


def classify(pe, fn, unwinder):
    b, e, u = fn
    body = pe.read(b, 4) or b""
    if info := unwinder(u):
        if info["flags"] & UNW_FLAG_CHAININFO:
            return "chained", info
        return "real", info
    if body[:1] == b"\xe9" or body[:3] == b"\x48\xff\x25":
        return "jmp-thunk(no unwind)", None
    return "leaf(no unwind)", None


def main(argv):
    exe, argv = P.pick_exe(argv)
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 2
    pe = P.load(exe)
    funcs = Functions(pe)

    if argv[0] == "stats":
        kinds = {}
        for fn in funcs.entries:
            k, _ = classify(pe, fn, funcs.unwind)
            kinds[k] = kinds.get(k, 0) + 1
        print(".pdata entries: %d" % len(funcs.entries))
        for k in sorted(kinds):
            print("  %-20s %d" % (k, kinds[k]))
        return 0

    if argv[0] == "func":
        for a in argv[1:]:
            va = int(a, 16)
            fn = funcs.of(va)
            if fn is None:
                print("%#x  not inside any .pdata function" % va)
                continue
            kind, info = classify(pe, fn, funcs.unwind)
            print("%#x -> %#x..%#x (%d B)  %s" % (va, fn[0], fn[1], fn[1] - fn[0], kind))
            if info:
                print("    version %d flags %#x prolog %d frame R%d/%d handler %s chained_to %s"
                      % (info["version"], info["flags"], info["prolog"], info["frame_reg"],
                         info["frame_off"],
                         ("%#x" % info["handler"]) if info["handler"] else "-",
                         ("%#x..%#x" % (info["chained_to"][0], info["chained_to"][1]))
                         if info["chained_to"] else "-"))
                for op, opinfo, extra in info["codes"]:
                    print("    prolog offset %3d  %-16s info %d" % (op, UWOP.get(opinfo, opinfo), extra))
        return 0

    print("unknown command %r" % argv[0], file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))