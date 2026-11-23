"""Verify the ActionTypes -> constructor table against the code it points at.

A pairing table is only worth publishing if its entries can be falsified.  This
checker decompiles nothing; it applies three byte-level tests that a genuine
"constructor for row N" satisfies and a lucky `lea` pairing does not:

1. the immediate site lies inside a `.pdata` function (a real function, not data);
2. that function writes the paired vtable address -- a RIP-relative `lea` of the
   vtable target exists **inside the same function** (a constructor sets its own
   vptr, `mov [rcx], rax`);
3. the vtable's slot 0 points into `.text` and sits in `.rdata`.

    python scripts/re/static/verify_ctors.py                 # all rows in the table
    python scripts/re/static/verify_ctors.py --row 547 --row 544
    python scripts/re/static/verify_ctors.py --json PATH
"""
import json
import os
import pathlib
import sys

import pe as P
import xdata as X
import xrefs as R


def main(argv):
    exe, argv = P.pick_exe(argv)
    path = os.path.join(P.repo_root(), "Tools", "re", "out", "shaper", "notes", "actiontype-ctors.json")
    want = []
    i = 0
    while i < len(argv):
        if argv[i] == "--json":
            path = argv[i + 1]
            i += 2
        elif argv[i] == "--row":
            want.append(int(argv[i + 1]))
            i += 2
        elif argv[i] in ("-h", "--help"):
            print(__doc__)
            return 2
        else:
            i += 1
    if not os.path.exists(path):
        print("no table at %s -- run actctors.py first" % path, file=sys.stderr)
        return 2

    pe = P.load(exe)
    funcs = X.Functions(pe)
    table = json.load(open(path, encoding="utf-8"))

    # every vtable target cited anywhere in the table, in one pass
    targets = {s["vtable"] for f in table for s in f["sites"]}
    refs = R.rip_targets(pe, targets)
    ref_by_target = {}
    for site, tgt in refs:
        ref_by_target.setdefault(tgt, []).append(site)

    tested = in_func = vptr_ok = slot_ok = 0
    bad = []
    for f in table:
        if want and f["row"] not in want:
            continue
        for s in f["sites"]:
            tested += 1
            fn = funcs.of(s["imm_at"])
            if fn is None:
                bad.append((f["row"], s["vtable"], "imm site outside .pdata"))
                continue
            in_func += 1
            ok_vptr = any(fn[0] <= site < fn[1] for site in ref_by_target.get(s["vtable"], ()))
            if not ok_vptr:
                bad.append((f["row"], s["vtable"], "function does not load its own vtable"))
                continue
            vptr_ok += 1
            sec = pe.section_of(s["vtable"])
            if sec is None or sec.name != ".rdata" or not pe.in_code(pe.u64(s["vtable"])):
                bad.append((f["row"], s["vtable"], "vtable not in .rdata / slot0 not code"))
                continue
            slot_ok += 1
            if want:
                print("row %-5d %-30s imm %#x  func %#x..%#x  vtable %#x  slot0 %#x  OK"
                      % (f["row"], f["id"], s["imm_at"], fn[0], fn[1], s["vtable"], s["ctor_slot0"]))
    print("entries tested: %d" % tested)
    print("  inside a .pdata function:          %d (%.1f%%)" % (in_func, 100.0 * in_func / max(1, tested)))
    print("  that function loads the vtable:    %d (%.1f%%)" % (vptr_ok, 100.0 * vptr_ok / max(1, tested)))
    print("  vtable in .rdata, slot0 is code:   %d (%.1f%%)" % (slot_ok, 100.0 * slot_ok / max(1, tested)))
    if bad:
        print("\nfailures: %d" % len(bad))
        for row, vt, why in bad[:15]:
            print("  row %-5d vtable %#x  %s" % (row, vt, why))
    return 0 if not bad else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))