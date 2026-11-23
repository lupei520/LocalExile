"""Recover function and class names from MSVC RTTI type-descriptor strings.

The build has no export table, no PDB and no RTTI locators (`rtti.py` proves the
last one), so the usual "read the name off the vtable" route is closed.  But the
type-descriptor *strings* are still present -- 5,433 of them -- and MSVC mangles
every lambda's **enclosing function and its class chain** into the lambda's own
descriptor:

    .?AV<lambda_1>@?BC@??SimulationEventReceived@ClientPlayer@Components@Game@@UEAAX…
                  ^^^^^ ^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^ ^^^^^^^^^
                  lambda's own   enclosing function + class chain     mangled code

That is the only place in this binary where a real name survives, and it is how
the `Actions` module's function list (820 names over 53 modules) was obtained.

Two facts worth knowing before using it:

* **The descriptors are in `.data`, not `.rdata`.**  A scan that only reads
  `.rdata` finds none and concludes, wrongly, that there are no names at all.
* **No code references them.**  `xrefs.py vtable`-style scanning of `.text` finds
  zero RIP-relative references to any descriptor, so a name cannot be tied to an
  address: the names have a module and a class, not a location.  Treat them as
  vocabulary for reading pseudocode, not as symbols.

Anchor rule: an MSVC function atom is `Name@Scope@…@@<code>` where `<code>` is
4+ characters of the mangled convention (`QEAA`, `AEAA`, `YAX`, `MEEA`, `PEAA`…).
Anchoring on that suffix recovers 92.8% of lambda descriptors; a
component-by-component grammar parse recovers only 30% because the lambda's own
code marker (`?0???`, `?BC`, `?4???$Show@…`) has too many shapes.

    python scripts/re/static/names.py --scan           # coverage + per-module tallies
    python scripts/re/static/names.py --module Actions
    python scripts/re/static/names.py --grep beam
    python scripts/re/static/names.py --all
"""
import re
import sys

import pe as P
import rtti as T
import xrefs as R

FUNC = re.compile(r"([A-Za-z_][A-Za-z0-9_]*)@((?:[A-Za-z_][A-Za-z0-9_]*@)*)@([A-Z_][A-Z0-9_]{3,})")
ATOM = re.compile(r"[A-Za-z_][A-Za-z0-9_]*\Z")


def descriptors(pe):
    """Every distinct `.?A` descriptor string, in address order."""
    table = T.descriptor_map(pe)
    out = []
    seen = set()
    for va in sorted(table):
        t = table[va]
        if t not in seen:
            seen.add(t)
            out.append(t)
    return out


def xrefs(pe):
    """How many descriptors does code actually reference?  (Answer: none.)"""
    table = T.descriptor_map(pe)
    hits = R.rip_targets(pe, want=set(table))
    print("descriptor strings: %d" % len(table))
    print("RIP-relative references from .text: %d" % len(hits))
    for site, tgt in hits[:20]:
        print("  %#x -> %#x %s" % (site, tgt, table[tgt][:70]))
    if not hits:
        print("=> the names carry no address: vocabulary for reading pseudocode, not symbols")
    return len(hits)


def class_chain(body):
    """Scope atoms of a descriptor that names a class and nothing else.

    `PlayerClass@Components@Game@@` lists the innermost atom first, so the atoms
    are collected from the end until one no longer looks like an identifier --
    a template argument or a mangled marker (`$Show`, `?1??`) stops the walk.
    The leaf itself is not part of the chain: for a class descriptor the atoms
    *after* the first one are its scopes, and the first one is the class.
    """
    if not body.endswith("@@"):
        return None
    atoms = body[:-2].split("@")
    keep = []
    for a in reversed(atoms[1:]):
        if not ATOM.match(a):
            break
        keep.append(a)
    keep.reverse()
    return [atoms[0]] + keep if ATOM.match(atoms[0]) else keep


def analyse(desc):
    body = desc[4:] if desc.startswith(".?A") else desc
    leaf = body.split("@", 1)[0]
    m = FUNC.search(body)
    if m:
        atoms = [a for a in m.group(2).split("@") if a]
        return {"leaf": leaf, "func": m.group(1), "code": m.group(3),
                "module": atoms[-1] if atoms else "",
                "scope": "::".join(reversed(atoms[:-1])) if atoms else "",
                "how": "function"}
    chain = class_chain(body)
    if chain:
        # The first atom is the class itself, the last its outermost scope, so
        # the module is the tail and anything between is the scope around it.
        return {"leaf": leaf, "func": None, "code": None,
                "module": chain[-1] if len(chain) > 1 else "",
                "scope": "::".join(reversed(chain[1:-1])) if len(chain) > 2 else "",
                "how": "class-member"}
    return {"leaf": leaf, "func": None, "code": None, "module": "", "scope": "", "how": "unknown"}


def collect(pe):
    table = {}
    stats = {"function": 0, "class-member": 0, "unknown": 0}
    for s in descriptors(pe):
        d = analyse(s)
        stats[d["how"]] += 1
        if d["func"]:
            table.setdefault(d["module"], {}).setdefault(d["func"], set()).add(d["scope"])
    return table, stats


def main(argv):
    exe, argv = P.pick_exe(argv)
    if not argv or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 2
    pe = P.load(exe)
    table, stats = collect(pe)

    if argv[0] == "--scan":
        total = sum(stats.values())
        print("descriptors: %d" % total)
        for k in ("function", "class-member", "unknown"):
            print("  %-13s %5d  %.1f%%" % (k, stats[k], 100.0 * stats[k] / max(1, total)))
        names = {f for fns in table.values() for f in fns}
        print("distinct enclosing functions: %d across %d modules" % (len(names), len(table)))
        for m in sorted(table, key=lambda k: -len(table[k])):
            print("  %-20s %d" % (m or "(none)", len(table[m])))
        return 0

    if argv[0] == "--xrefs":
        xrefs(pe)
        return 0

    if argv[0] == "--module":
        want = argv[1]
        fns = table.get(want, {})
        print("module %s: %d functions" % (want, len(fns)))
        for f in sorted(fns):
            print("  %-46s %s" % (f, "; ".join(sorted(x for x in fns[f] if x))))
        return 0

    if argv[0] == "--grep":
        pat = re.compile(argv[1], re.I)
        for m in sorted(table):
            for f in sorted(table[m]):
                if pat.search(f) or pat.search(m):
                    print("  %-22s %-46s %s" % (m, f, "; ".join(sorted(table[m][f]))))
        return 0

    if argv[0] == "--all":
        for m in sorted(table, key=lambda k: -len(table[k])):
            print("== %s (%d)" % (m or "(none)", len(table[m])))
            for f in sorted(table[m]):
                print("  " + f)
        return 0

    for s in argv:
        d = analyse(s)
        print(s[:110])
        for k in ("leaf", "func", "code", "module", "scope", "how"):
            print("   %-7s %s" % (k, d[k]))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))