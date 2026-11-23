"""Run an IDAPython script inside idalib: no GUI, no `idat -A -S` batch run.

The database stays open for the whole script, so one run may decompile hundreds
of functions; the `-S` form reopens the database for every invocation and its
`print()` output only reaches `-L <logfile>`, which makes iteration painful.

    python scripts/re/static/idarun.py <db.i64> <script.py> [args...]

The script sees the usual IDA modules (`idc`, `ida_*`, `ida_hexrays`) and an
extra global `ARGS` holding the remaining command line words.

Requires the `idapro` module (IDA 9.4+ ships it; `idapro` in the system Python is
enough -- `uv` is not needed). Opening a 1.1 GB database takes about 9 s, then
each script runs in seconds.

Two failures seen on this machine:

* `open_database` returns 1 and prints `FATAL ERROR: Oops! internal error 1228
  occurred.` for a database that was copied while IDA had it open, or that IDA
  wrote with a different version. Copy a database IDA closed cleanly, or open it
  once in the GUI and let it rewrite the `.id0/.id1/.id2/.nam/.til` set.
* A script that prints non-ASCII to a Windows console raises
  `UnicodeEncodeError: 'gbk' codec can't encode character ...`. Write UTF-8 to a
  file and read that instead of printing.
"""
import pathlib
import sys
import time

import idapro


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        return 2
    db = sys.argv[1]
    script = pathlib.Path(sys.argv[2])
    args = sys.argv[3:]
    t0 = time.time()
    if idapro.open_database(db, False) != 0:
        print("open failed: %s" % db, file=sys.stderr)
        return 1
    print("[idalib] opened in %.1fs: %s" % (time.time() - t0, db))
    try:
        code = compile(script.read_text(encoding="utf-8"), str(script), "exec")
        exec(code, {"__name__": "__main__", "ARGS": args})
    finally:
        idapro.close_database(False)
        print("[idalib] total %.1fs" % (time.time() - t0))
    return 0


if __name__ == "__main__":
    sys.exit(main())