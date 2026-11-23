"""Minimal PE reader for the static reverse-engineering helpers.

Deliberately dependency-free: `pefile` would do the same job, but these helpers
are meant to run on a bare Python and to keep the section table's two address
spaces (`RVA` in the table, `VA` in the disassembly) from being confused -- that
confusion silently reads zero bytes, which is the failure mode the helpers were
written to avoid.

    from pe import load
    pe = load()                  # Client/Game.patched.exe
    pe.read(0x1400F1180, 16)     # bytes at a VA
    pe.section_of(0x1400F1180)   # '.text'

The default binary is `Client/Game.patched.exe` because every address quoted in
the notes was taken from it; `Client/Game.exe` is a different file (different
hash) and its data addresses are not interchangeable.
"""
import os
import struct
import sys

IMAGE_BASE_FALLBACK = 0x140000000


def repo_root():
    here = os.path.dirname(os.path.abspath(__file__))
    # scripts/re/static/pe.py -> <repo>
    return os.path.dirname(os.path.dirname(os.path.dirname(here)))


def default_exe():
    return os.path.join(repo_root(), "Client", "Game.patched.exe")


class Section:
    __slots__ = ("name", "va", "vsize", "rawptr", "rawsize")

    def __init__(self, name, va, vsize, rawptr, rawsize):
        self.name = name
        self.va = va            # VA, with the image base already added
        self.vsize = vsize
        self.rawptr = rawptr
        self.rawsize = rawsize

    @property
    def span(self):
        return max(self.vsize, self.rawsize)

    def __contains__(self, va):
        return self.va <= va < self.va + self.span

    def __repr__(self):
        return "<%s %#x..%#x>" % (self.name, self.va, self.va + self.span)


class Pe:
    def __init__(self, path):
        self.path = path
        with open(path, "rb") as f:
            self.data = f.read()
        d = self.data
        e = struct.unpack_from("<I", d, 0x3C)[0]
        assert d[e:e + 4] == b"PE\0\0", "not a PE file"
        nsec = struct.unpack_from("<H", d, e + 6)[0]
        optsize = struct.unpack_from("<H", d, e + 20)[0]
        opt = e + 24
        magic = struct.unpack_from("<H", d, opt)[0]
        if magic == 0x20B:
            self.image_base = struct.unpack_from("<Q", d, opt + 24)[0]
        else:
            self.image_base = struct.unpack_from("<I", d, opt + 28)[0]
        self.size_of_headers = struct.unpack_from("<I", d, opt + 60)[0]
        # data directories: index -> (rva, size)
        ndir = struct.unpack_from("<I", d, opt + 108)[0] if magic == 0x20B else struct.unpack_from("<I", d, opt + 92)[0]
        dirs_at = opt + 112 if magic == 0x20B else opt + 96
        self.dirs = []
        for i in range(min(ndir, 16)):
            rva, size = struct.unpack_from("<II", d, dirs_at + 8 * i)
            self.dirs.append((rva, size))

        self.sections = []
        off = opt + optsize
        for i in range(nsec):
            s = off + 40 * i
            name = d[s:s + 8].rstrip(b"\0").decode("latin1")
            vsize, va, rawsize, rawptr = struct.unpack_from("<IIII", d, s + 8)
            self.sections.append(Section(name, self.image_base + va, vsize, rawptr, rawsize))
        self.sections.sort(key=lambda x: x.va)
        self._by_name = {s.name: s for s in self.sections}

    # ---- address helpers -------------------------------------------------
    def section(self, name):
        return self._by_name.get(name)

    def section_of(self, va):
        for s in self.sections:
            if va in s:
                return s
        return None

    def contains(self, va):
        return self.section_of(va) is not None

    def in_code(self, va):
        s = self.section_of(va)
        return s is not None and s.name == ".text"

    def read(self, va, n):
        """Bytes at a VA, or None when any part is outside a section's raw data."""
        s = self.section_of(va)
        if s is None:
            return None
        dd = va - s.va
        if dd < 0 or dd + n > s.rawsize:
            return None
        return self.data[s.rawptr + dd:s.rawptr + dd + n]

    def u32(self, va):
        b = self.read(va, 4)
        return None if b is None else struct.unpack("<I", b)[0]

    def i32(self, va):
        b = self.read(va, 4)
        return None if b is None else struct.unpack("<i", b)[0]

    def u64(self, va):
        b = self.read(va, 8)
        return None if b is None else struct.unpack("<Q", b)[0]

    def f32(self, va):
        b = self.read(va, 4)
        return None if b is None else struct.unpack("<f", b)[0]

    def vtable(self, va, limit=512):
        """Qwords at `va` until the first one that is not code.

        Returns [(slot, target)].  A vtable in this binary always ends where a
        slot no longer points into `.text`; entries past that belong to the next
        table in `.rdata`, which is why the caller must not assume a slot count.
        """
        out = []
        for i in range(limit):
            q = self.u64(va + 8 * i)
            if q is None or not self.in_code(q):
                break
            out.append((i, q))
        return out

    # ---- raw scanning ----------------------------------------------------
    def scan_section(self, name):
        s = self.section(name)
        if s is None:
            return None, 0
        return self.data[s.rawptr:s.rawptr + s.rawsize], s.va

    def dir_rva(self, index):
        return self.dirs[index] if index < len(self.dirs) else (0, 0)


_all = {}


def load(exe=None):
    path = exe or default_exe()
    key = os.path.abspath(path)
    if key not in _all:
        _all[key] = Pe(key)
    return _all[key]


def pick_exe(argv):
    """Strip a leading `--exe PATH` from argv and return (exe, rest)."""
    if argv[:1] == ["--exe"]:
        return argv[1], argv[2:]
    return None, argv


def main_guard():
    """Shared `--exe` handling note for the CLI help of the callers."""
    print("  --exe PATH   binary to read (default: Client/Game.patched.exe)", file=sys.stderr)