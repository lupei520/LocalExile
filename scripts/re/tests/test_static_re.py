"""Tests for `scripts/re/static/` -- the byte-level client readers.

Two groups:

* **Synthetic** -- a PE built here in a temporary file, so the address
  arithmetic, the function table and the unwind decoder are pinned without the
  client present.  These run everywhere, including CI, where `Client/` is absent.
* **Client** -- skipped unless `Client/Game.patched.exe` exists.  These assert
  invariants that must hold for any build (a vtable ends where its slots stop
  being code; no type information) rather than fixed addresses, because a patch
  legitimately moves every address in the file.

Run with `python -m unittest discover -s scripts/re/tests`.
"""
import contextlib
import importlib.util
import io
import os
import struct
import sys
import tempfile
import unittest

STATIC = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "static")
if STATIC not in sys.path:
    sys.path.insert(0, STATIC)


def load(name):
    spec = importlib.util.spec_from_file_location(name, os.path.join(STATIC, name + ".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


settings = load("settings") if os.path.exists(os.path.join(STATIC, "settings.py")) else None
P = load("pe")
X = load("xdata")
R = load("xrefs")
N = load("names")
T = load("rtti")

IMAGE_BASE = 0x140000000
TEXT_VA, TEXT_RVA, TEXT_SIZE, TEXT_RAW = 0x1000, 0x1000, 0x200, 0x400
RDATA_RVA, RDATA_SIZE, RDATA_RAW = 0x2000, 0x200, 0x600
PDATA_RVA, PDATA_SIZE, PDATA_RAW = 0x3000, 0x40, 0x800


def build_pe():
    """A PE32+ with .text, .rdata (a 3-slot vtable) and .pdata (one function)."""
    e = 0x80
    opt = e + 24
    optsize = 0xF0
    secat = opt + optsize
    total = 0x900
    d = bytearray(total)

    struct.pack_into("<H", d, 0, 0x5A4D)                 # MZ
    struct.pack_into("<I", d, 0x3C, e)                  # e_lfanew
    d[e:e + 4] = b"PE\0\0"
    struct.pack_into("<H", d, e + 4, 0x8664)            # machine amd64
    struct.pack_into("<H", d, e + 6, 3)                 # NumberOfSections
    struct.pack_into("<H", d, e + 20, optsize)          # SizeOfOptionalHeader

    struct.pack_into("<H", d, opt, 0x20B)               # PE32+
    struct.pack_into("<Q", d, opt + 24, IMAGE_BASE)     # ImageBase
    struct.pack_into("<I", d, opt + 60, 0x400)          # SizeOfHeaders
    struct.pack_into("<I", d, opt + 108, 16)            # NumberOfRvaAndSizes
    struct.pack_into("<II", d, opt + 112 + 8 * 3, PDATA_RVA, 12)   # Exception directory

    for i, (name, rva, vsize, raw, rawsize) in enumerate((
            (b".text", TEXT_RVA, TEXT_SIZE, TEXT_RAW, TEXT_SIZE),
            (b".rdata", RDATA_RVA, RDATA_SIZE, RDATA_RAW, RDATA_SIZE),
            (b".pdata", PDATA_RVA, PDATA_SIZE, PDATA_RAW, PDATA_SIZE))):
        s = secat + 40 * i
        d[s:s + 8] = name.ljust(8, b"\0")
        struct.pack_into("<IIII", d, s + 8, vsize, rva, rawsize, raw)

    d[TEXT_RAW:TEXT_RAW + TEXT_SIZE] = b"\xcc" * TEXT_SIZE
    d[TEXT_RAW + 0x10:TEXT_RAW + 0x13] = b"\x48\x8d\x05"     # lea rax, [rip+...]
    d[TEXT_RAW + 0x20:TEXT_RAW + 0x23] = b"\x48\x8d\x05"

    for i in range(3):                                        # vtable slots = code
        struct.pack_into("<Q", d, RDATA_RAW + 8 * i, IMAGE_BASE + TEXT_VA + 0x10 * i)
    struct.pack_into("<Q", d, RDATA_RAW + 24, 0)               # terminator

    struct.pack_into("<III", d, PDATA_RAW, TEXT_RVA, TEXT_RVA + 0x100, PDATA_RVA + 0x10)
    u = PDATA_RAW + 0x10                                       # UNWIND_INFO
    d[u] = 0x01                                                # version 1, no flags
    d[u + 1] = 0x0F                                            # prolog size
    d[u + 2] = 1                                               # count of codes
    d[u + 3] = 0x00                                            # no frame register
    d[u + 4] = 0x0A                                            # offset in prolog
    d[u + 5] = (3 << 4) | 2                                    # ALLOC_SMALL, info 3
    return bytes(d)


class SyntheticPeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        fd, cls.path = tempfile.mkstemp(suffix=".exe")
        with os.fdopen(fd, "wb") as f:
            f.write(build_pe())
        cls.pe = P.Pe(cls.path)

    @classmethod
    def tearDownClass(cls):
        os.unlink(cls.path)

    def test_section_addresses_carry_the_image_base(self):
        # The section table stores an RVA; every helper compares VAs.  Reading
        # the RVA directly is the bug that silently returns zero bytes.
        self.assertEqual(self.pe.image_base, IMAGE_BASE)
        self.assertEqual([s.name for s in self.pe.sections], [".text", ".rdata", ".pdata"])
        text = self.pe.section(".text")
        self.assertEqual(text.va, IMAGE_BASE + TEXT_RVA)
        self.assertIs(self.pe.section_of(IMAGE_BASE + TEXT_VA), text)
        # A bare RVA must NOT match: this is the trap the helpers exist to avoid.
        self.assertIsNone(self.pe.section_of(TEXT_VA))
        self.assertTrue(self.pe.in_code(IMAGE_BASE + TEXT_VA))
        self.assertFalse(self.pe.in_code(IMAGE_BASE + RDATA_RVA))

    def test_read_is_bounded_by_the_raw_data(self):
        self.assertEqual(self.pe.read(IMAGE_BASE + TEXT_VA, 4), b"\xcc" * 4)
        self.assertIsNone(self.pe.read(IMAGE_BASE + TEXT_VA + TEXT_SIZE - 2, 4))
        self.assertIsNone(self.pe.read(IMAGE_BASE + 0x9000, 4))
        self.assertEqual(self.pe.u64(IMAGE_BASE + RDATA_RVA), IMAGE_BASE + TEXT_VA)

    def test_vtable_stops_at_the_first_non_code_pointer(self):
        slots = self.pe.vtable(IMAGE_BASE + RDATA_RVA)
        self.assertEqual([t for _, t in slots],
                         [IMAGE_BASE + TEXT_VA, IMAGE_BASE + TEXT_VA + 0x10, IMAGE_BASE + TEXT_VA + 0x20])
        # and it must not run into the next table in .rdata
        self.assertEqual(len(slots), 3)

    def test_exception_directory_becomes_a_function_table(self):
        funcs = X.Functions(self.pe)
        self.assertEqual(funcs.entries,
                         [(IMAGE_BASE + TEXT_RVA, IMAGE_BASE + TEXT_RVA + 0x100, PDATA_RVA + 0x10)])
        self.assertEqual(funcs.of(IMAGE_BASE + TEXT_RVA + 0x80)[0], IMAGE_BASE + TEXT_RVA)
        self.assertIsNone(funcs.of(IMAGE_BASE + RDATA_RVA))

    def test_unwind_info_decodes_the_prolog_codes(self):
        funcs = X.Functions(self.pe)
        info = funcs.unwind(PDATA_RVA + 0x10)
        self.assertEqual(info["version"], 1)
        self.assertEqual(info["flags"], 0)
        self.assertEqual(info["prolog"], 0x0F)
        self.assertEqual(info["codes"], [(0x0A, 2, 3)])
        self.assertIsNone(info["handler"])
        self.assertIsNone(info["chained_to"])
        kind, _ = X.classify(self.pe, funcs.of(IMAGE_BASE + TEXT_RVA), funcs.unwind)
        self.assertEqual(kind, "real")

    def test_a_function_without_unwind_is_a_leaf_not_a_crash(self):
        kind, info = X.classify(
            self.pe, (IMAGE_BASE + TEXT_RVA, IMAGE_BASE + TEXT_RVA + 4, PDATA_RVA), lambda rva: None)
        self.assertEqual((kind, info), ("leaf(no unwind)", None))


class PatternTests(unittest.TestCase):
    def test_wildcards_only_mask_the_nibbles_they_cover(self):
        pat, mask = R.parse_pattern("48 8b ?? 0? ?0 ff")
        self.assertEqual(pat, bytes([0x48, 0x8B, 0x00, 0x00, 0x00, 0xFF]))
        # `0?` fixes the HIGH nibble (mask 0xF0), `?0` the low one (mask 0x0F)
        self.assertEqual(mask, bytes([0xFF, 0xFF, 0x00, 0xF0, 0x0F, 0xFF]))

    def test_a_masked_pattern_matches_on_the_named_nibbles(self):
        class Fake:
            def scan_section(self, name):
                return bytes([0x48, 0x8B, 0x7C, 0x05, 0x10, 0xFF, 0x00]), 0x1000
        pat, mask = R.parse_pattern("48 8b ?? 0? ?0 ff")
        self.assertEqual(R.bytes_sites(Fake(), pat, mask), [0x1000])


class NameTests(unittest.TestCase):
    def test_a_lambda_descriptor_yields_its_enclosing_function_and_module(self):
        d = N.analyse(".?AV<lambda_1>@?BC@??SimulationEventReceived@ClientPlayer@Components@Game@@UEAAXXZ")
        self.assertEqual(d["how"], "function")
        self.assertEqual(d["func"], "SimulationEventReceived")
        self.assertEqual(d["module"], "Game")
        self.assertEqual(d["scope"], "Components::ClientPlayer")

    def test_a_lambda_used_as_a_member_type_only_keeps_its_own_leaf(self):
        # Known limitation: a lambda passed as a template argument still matches
        # the function anchor against the TEMPLATE's signature, so `func` can be
        # a template parameter rather than the enclosing function.  Only the leaf
        # is trustworthy for these; do not cite their `func` as an enclosing name.
        d = N.analyse(".?AV<lambda_2>@?1???R<lambda_1>@?4???$Show@$$V@YAXPEBD@Z@?$Style@V?$Layout@VWidgetContext@@UBAAXXZ")
        self.assertEqual(d["leaf"], "<lambda_2>")
        self.assertIn(d["how"], ("function", "class-member"))

    def test_a_plain_class_descriptor_has_no_function(self):
        d = N.analyse(".?AVPlayerClass@Components@Game@@")
        self.assertIsNone(d["func"])
        self.assertEqual(d["how"], "class-member")
        self.assertEqual(d["module"], "Game")
        self.assertEqual(d["scope"], "Components")


CLIENT = P.default_exe()


def find_a_vtable(pe, want=8):
    """VA of a `.rdata` position followed by `want` code pointers.

    A real vtable also has a code pointer in the qword *before* it (with `/GR-`
    that slot is a marker function, not a locator), so requiring that keeps the
    tests off plain runs of function-pointer data.
    """
    blob, base = pe.scan_section(".rdata")
    for i in range(8, len(blob) - 8 * want, 8):
        vts = [base + i + 8 * k for k in range(want)]
        if pe.in_code(pe.u64(base + i - 8)) and all(pe.in_code(pe.u64(v)) for v in vts):
            return base + i
    return None


@unittest.skipUnless(os.path.exists(CLIENT), "Client/Game.patched.exe is not checked out")
class ClientTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.pe = P.load(CLIENT)

    def test_the_image_parses_with_the_documented_skeleton(self):
        self.assertEqual(self.pe.image_base, IMAGE_BASE)
        for name in (".text", ".rdata", ".data", ".pdata"):
            self.assertIsNotNone(self.pe.section(name), name)
        self.assertEqual(self.pe.dir_rva(0), (0, 0))       # no export table

    def test_a_vtable_ends_where_its_slots_stop_being_code(self):
        vt = find_a_vtable(self.pe)
        self.assertIsNotNone(vt, "no 8-slot vtable found in .rdata")
        slots = self.pe.vtable(vt)
        self.assertGreaterEqual(len(slots), 8)
        self.assertTrue(all(self.pe.in_code(t) for _, t in slots))

    def test_it_has_no_rtti_and_no_code_reference_to_the_descriptors(self):
        vt = find_a_vtable(self.pe)
        quiet = io.StringIO()
        with contextlib.redirect_stdout(quiet):
            probe = T.probe(self.pe, vt)                   # *(vt-8) is code, not a locator
            locators = T.scan(self.pe)                     # locators resolving to a name
            refs = N.xrefs(self.pe)                        # code referring to a descriptor
        self.assertFalse(probe)
        self.assertEqual(locators, 0)
        self.assertEqual(refs, 0)


if __name__ == "__main__":
    unittest.main()