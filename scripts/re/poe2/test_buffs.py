"""buffs.py and buff_impls.py without a client or game files.

Guard: a buff list that fits neither the installed client nor its buff definitions, or leaves an implementation out, stops
buffs.py with nothing written. ListReads and Registrations: how buff_impls.py reads client code, which is made up below; pe2
(it opens the exe and needs capstone) and numpy are stand-ins.

    python scripts/re/poe2/test_buffs.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")
"""
from collections import namedtuple
import contextlib
import hashlib
import importlib
import io
import json
import os
from pathlib import Path
import struct
import sys
import tempfile
from types import ModuleType
import unittest
from unittest import mock
from unittest.mock import patch

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import buffs  # noqa: E402


def row(k, name, impl="", **more):
    return {"_row": k, "Id": name, "Invisible": False, "BuffVisual": None, "GrantedStats": [], "IsRecovery": False,
            "Stats": [0], "Implementation": impl, "BuffCategory": 0, buffs.EXTRA: False, **more}


ROWS = [row(0, "plain"), row(1, "contagion", "ContagionDebuff"), row(2, "chilled", "Chill", GrantedStats=[0, 0], IsRecovery=True, **{buffs.EXTRA: True}), row(3, "no_length", "ByAnIndex")]
RAW = b"the file of the definitions"
CLIENT = "6a1b2c3d-5000000"
MADE = {"client": CLIENT, "definitions": hashlib.sha256(RAW).hexdigest()[:16], "none": ["Chill"], "lists": {"ContagionDebuff": 8, "ByAnIndex": None}}


def exe(client):
    """The head of an exe that client_of reads: the linker's time and the image size."""
    time, size = (int(p, 16) for p in client.split("-"))
    head = bytearray(4096)
    struct.pack_into("<I", head, 0x3c, 0x80)
    struct.pack_into("<I", head, 0x80 + 8, time)
    struct.pack_into("<I", head, 0x80 + 24 + 56, size)
    return bytes(head)


class Guard(unittest.TestCase):
    def run_with(self, made, installed=CLIENT):
        """(what buffs.py stopped with or None, the file it wrote or None) for a buff-lists.json."""
        with tempfile.TemporaryDirectory() as folder:
            def path(name, content=None):
                full = os.path.join(folder, name)
                if content is not None:
                    with open(full, "wb") as f:
                        f.write(content)
                return full
            if installed:
                path("PathOfExileSteam.exe", exe(installed))
            lists, out = path("buff-lists.json", json.dumps(made).encode()), path("buffs.json")
            table = {"BuffDefinitions": ROWS, "Stats": [{"Id": "some_stat"}]}
            raw = path("definitions", RAW)
            stopped = None
            with mock.patch.multiple(buffs, LISTS=lists, OUT=out), mock.patch.object(sys, "argv", ["buffs.py"]), \
                    mock.patch.multiple(buffs.dat, BUNDLES=path("Bundles2"), table=table.__getitem__, cached=lambda _: raw), \
                    contextlib.redirect_stderr(io.StringIO()):
                try:
                    buffs.main()
                except SystemExit as e:
                    stopped = str(e)
            if not os.path.exists(out):
                return stopped, None
            with open(out, encoding="utf-8") as f:
                return stopped, json.load(f)

    def assert_stops(self, made, why, installed=CLIENT):
        stopped, wrote = self.run_with(made, installed)
        self.assertIsNotNone(stopped)
        self.assertIn(why, stopped)
        self.assertIsNone(wrote)

    def test_a_list_that_fits_gives_each_row_its_length(self):
        for installed in (CLIENT, None):   # without an exe beside the bundles the definitions decide alone
            stopped, wrote = self.run_with(MADE, installed)
            self.assertIsNone(stopped)
            self.assertEqual((CLIENT, len(ROWS)), (wrote["client"], wrote["checked"]))
            # None: no length is safe. Not 0, which would let the buff out with an empty list.
            self.assertEqual([("plain", 0), ("contagion", 8), ("chilled", 0), ("no_length", None)], [(r["id"], r["list"]) for r in wrote["rows"]])
            self.assertEqual([(0, False), (0, False), (2, True), (0, False)], [(r["values"], r["extra"]) for r in wrote["rows"]])

    def test_an_empty_measurement_stops_it(self):
        for missing in ("lists", "none", "client"):
            with self.subTest(missing):
                self.assert_stops({**MADE, missing: type(MADE[missing])()}, "does not say which client")
                self.assert_stops({k: v for k, v in MADE.items() if k != missing}, "does not say which client")

    def test_another_clients_measurement_stops_it(self):
        self.assert_stops({**MADE, "definitions": "0" * 16}, "other buff definitions")
        self.assert_stops(MADE, "installed is 6a1b2c3e-5000000", installed="6a1b2c3e-5000000")

    def test_an_implementation_nobody_measured_stops_it_and_is_named(self):
        self.assert_stops({**MADE, "lists": {"ContagionDebuff": 8}}, "nothing about ByAnIndex")


BASE, TEXT, RDATA, UNWIND = 0x140000000, 0x140001000, 0x140200000, 0x140300000   # the tool's NOP is in the text
Insn = namedtuple("Insn", "address mnemonic op_str target", defaults=(None,))


class Client:
    """Functions of (mnemonic, operands[, rip target]) at TEXT + 0x100 * n, one address per instruction; .rdata bytes."""

    def __init__(self):
        self.functions, self.chained, self.rdata = {}, set(), {}

    def add(self, start, *code, chained=False):
        self.functions[start] = [Insn(start + i, *c) for i, c in enumerate(code)]
        if chained:
            self.chained.add(start)
        return start

    def vtable(self, at, *slots):
        self.rdata.update({at + 8 * k: struct.pack("<Q", slot) for k, slot in enumerate(slots)})
        return at

    def string(self, at, text):
        self.rdata[at] = (text + "\0").encode("utf-16le")
        return at

    def bounds(self, a):
        return next(((s, s + len(f)) for s, f in self.functions.items() if s <= a < s + len(f)), None)

    def tool(self):
        """buff_impls.py on this client."""
        starts = sorted(self.functions)
        pe2 = ModuleType("pe2")
        pe2.BASE, pe2._text, pe2._tv, pe2._tvs, pe2.md = BASE, b"", TEXT - BASE, RDATA - TEXT, None
        pe2.data, pe2.va = b"", None
        pe2.SECTIONS = {".text": (TEXT - BASE, RDATA - TEXT, 0, 0), ".rdata": (RDATA - BASE, 0x10000, 0, 0)}
        pe2._begins = [s - BASE for s in starts]
        pe2._pd = {(i, k): v for i, s in enumerate(starts) for k, v in enumerate((s - BASE, self.bounds(s)[1] - BASE, UNWIND - BASE + i))}
        pe2.func_bounds = self.bounds
        pe2.disasm = lambda start, end: [x for x in self.functions[self.bounds(start)[0]] + self.after(start, end) if start <= x.address < end]
        pe2.rip_target = lambda x: x.target
        pe2.confirm = lambda d, a: True
        pe2.rip_refs = lambda lo, hi: [(x.address, 0, x.target) for f in self.functions.values() for x in f if x.target and lo <= x.target < hi]

        def read(a, n):
            if a >= UNWIND:   # version 1, UNW_FLAG_CHAININFO
                return bytes([1 | (4 << 3 if starts[a - UNWIND] in self.chained else 0)])
            return self.rdata.get(a, b"\0" * n)[:n]
        pe2.read = read
        with patch.dict(sys.modules, pe2=pe2, numpy=ModuleType("numpy")):
            sys.modules.pop("buff_impls", None)
            tool = importlib.import_module("buff_impls")
            sys.modules.pop("buff_impls")
        tool.REGISTER, tool.NOP = TEXT + 0xe00, TEXT + 0xf00
        tool._calls_to = lambda t: [x.address for f in self.functions.values() for x in f if x.mnemonic == "call" and x.op_str == hex(t)]
        return tool

    def after(self, start, end):
        return [x for s, f in sorted(self.functions.items()) if start < s < end and s != self.bounds(start)[0] for x in f]


LIST = ("mov", "rax, qword ptr [rcx + 0xa0]")
END = ("mov", "rdx, qword ptr [rcx + 0xa8]")
F, G, H = TEXT + 0x100, TEXT + 0x200, TEXT + 0x300


class ListReads(unittest.TestCase):
    def reads(self, *code, client=None):
        client = client or Client()
        client.add(F, *code)
        return sorted(o // 4 for o in client.tool().list_reads(F))

    def test_every_kind_of_32_bit_read_counts_and_no_store(self):
        for op in (("mov", "ecx, dword ptr [rax + 8]"), ("movd", "xmm0, dword ptr [rax + 8]"), ("movss", "xmm0, dword ptr [rax + 8]"),
                   ("movsxd", "rbx, dword ptr [rax + 8]"), ("cmp", "dword ptr [rax + 8], 0"), ("cmp", "ecx, dword ptr [rax + 8]")):
            with self.subTest(op):
                self.assertEqual(self.reads(LIST, op, ("ret", "")), [2])
        for op in (("mov", "dword ptr [rax + 8], ecx"), ("movss", "dword ptr [rax + 8], xmm0"), ("lock dec", "dword ptr [rax + 0x3c]"),
                   ("mov", "rcx, qword ptr [rax + 8]"), ("mov", "ecx, dword ptr [rbx + 8]")):
            with self.subTest(op):
                self.assertEqual(self.reads(LIST, op, ("ret", "")), [])

    def test_a_register_holds_the_list_until_it_is_written_or_a_call_may_change_it(self):
        read = ("mov", "edx, dword ptr [rax]")
        self.assertEqual(self.reads(LIST, ("mov", "eax, 1"), read), [])
        self.assertEqual(self.reads(LIST, ("call", "qword ptr [r8]"), read), [])
        self.assertEqual(self.reads(("mov", "rbx, qword ptr [rcx + 0xa0]"), ("call", "qword ptr [r8]"), ("mov", "edx, dword ptr [rbx]")), [0])
        self.assertEqual(self.reads(("mov", "rax, qword ptr [rsp + 0xa0]"), read), [])

    def test_a_read_skipped_for_an_empty_list_is_no_need(self):
        past = hex(F + 7)
        size = [LIST, END, ("sub", "rdx, rax")]
        checks = {"at least 2": [*size, ("sar", "rdx, 2"), ("cmp", "rdx, 2"), ("jb", past)],
                  "16 bytes": [*size, ("and", "rdx, 0xfffffffffffffffc"), ("cmp", "rdx, 0x10"), ("jne", past)],
                  "not empty": [*size, ("sar", "rdx, 2"), ("test", "rdx, rdx"), ("je", past)],
                  "begin and end": [("nop", ""), ("nop", ""), ("nop", ""), LIST, ("cmp", "rax, qword ptr [rcx + 0xa8]"), ("je", past)]}
        for name, check in checks.items():
            with self.subTest(name):
                self.assertEqual(self.reads(*check, ("cmp", "dword ptr [rax + 4], 0"), ("mov", "ecx, dword ptr [rax]")), [0])

    def test_a_check_that_lets_an_empty_list_through_does_not_help(self):
        past = hex(F + 7)
        size = [LIST, END, ("sub", "rdx, rax"), ("sar", "rdx, 2")]
        read = ("cmp", "dword ptr [rax + 4], 0")
        for check in ([*size, ("cmp", "rdx, 2"), ("ja", past)], [*size, ("cmp", "rdx, 0"), ("jne", past)],
                      [*size, ("cmp", "rdx, 2"), ("jb", hex(F))], [*size[:3], ("mov", "rdx, rbx"), ("cmp", "rdx, 2"), ("jb", past)],
                      [LIST, ("cmp", "rbx, 2"), ("jb", past), ("nop", ""), ("nop", ""), ("nop", "")]):
            with self.subTest(check):
                self.assertEqual(self.reads(*check, read, ("ret", "")), [1])

    def test_fragments_tail_calls_and_vtables_are_followed(self):
        client = Client()
        client.add(F + 2, ("mov", "ecx, dword ptr [rax + 4]"), chained=True)          # goes on where F's entry ends
        client.add(F + 3, ("mov", "ecx, dword ptr [rax + 0x18]"), chained=True)
        client.add(F + 4, ("mov", "ecx, dword ptr [rax + 0x1c]"))                     # the next function
        self.assertEqual(self.reads(LIST, ("nop", ""), client=client), [1, 6])

        client = Client()
        client.add(G, LIST, ("mov", "ecx, dword ptr [rax + 0x10]"))
        self.assertEqual(self.reads(("jmp", hex(G)), client=client), [4])
        self.assertEqual(self.reads(("je", hex(G)), ("ret", ""), client=client), [4])

        client.add(H, LIST, ("mov", "ecx, dword ptr [rax + 0x14]"))
        client.vtable(RDATA, G, H)
        client.vtable(RDATA + 8, H)
        lea = ("lea", "rax, [rip + 0x10]", RDATA)
        self.assertEqual(self.reads(lea, ("ret", ""), client=client), [4, 5])
        self.assertEqual(self.reads(lea, ("lea", "rcx, [rip + 0x10]", RDATA + 0x1000), ("ret", ""), client=client), [4, 5])
        client.add(TEXT + 0x400, ("lea", "rax, [rip + 0x10]", RDATA + 8))             # another vtable begins there
        self.assertEqual(self.reads(lea, ("ret", ""), client=client), [4])


class Registrations(unittest.TestCase):
    def client(self):
        c, tool = Client(), Client().tool()
        register, nop = ("call", hex(tool.REGISTER)), ("lea", "rax, [rip + 1]", tool.NOP)
        names = [c.string(RDATA + 0x100 * i, n) for i, n in enumerate(("First", "Second", "FromTheCaller", "Own"))]
        c.add(F, ("lea", "rax, [rip + 1]", G), nop, ("lea", "rdx, [rip + 1]", names[0]), ("call", hex(H)), register,
              ("lea", "rax, [rip + 1]", H), nop, ("lea", "rdx, [rip + 1]", names[1]), ("call", hex(H)), register)
        # A helper: the name is its rcx. It registers one of its own before.
        c.add(G, ("lea", "rax, [rip + 1]", F), nop, ("lea", "rdx, [rip + 1]", names[3]), register, ("lea", "rax, [rip + 1]", G), nop, register)
        c.add(H, ("lea", "rcx, [rip + 1]", names[2]), ("call", hex(G)))
        c.functions = {k: [x._replace(address=k + i) for i, x in enumerate(f)] for k, f in c.functions.items()}
        return c

    def test_names_come_from_the_function_or_the_helpers_caller(self):
        tool = self.client().tool()
        with patch.object(tool, "MIN_REGISTRATIONS", 4):
            self.assertEqual(tool.registrations(), {"First": [G], "Second": [H], "FromTheCaller": [G], "Own": [F]})

    def test_a_client_of_another_build_is_an_error_and_not_an_empty_measurement(self):
        with self.assertRaisesRegex(SystemExit, "registers them another way"):
            self.client().tool().registrations()
        with self.assertRaisesRegex(SystemExit, "factory"):
            self.client().tool().needs("First", {"First": [None]})
        self.assertEqual(0, self.client().tool().needs("Unregistered", {"First": [G]}))   # the client makes no object

    def test_a_name_registered_twice_needs_what_the_longer_factory_reads(self):
        client = Client()
        client.add(F, LIST, ("mov", "ecx, dword ptr [rax]"))
        client.add(G, LIST, ("mov", "ecx, dword ptr [rax + 0xc]"))
        client.add(H, LIST, ("mov", "ecx, dword ptr [rax + rbx*4]"))
        tool = client.tool()
        self.assertEqual(4, tool.needs("Twice", {"Twice": [F, G]}))
        self.assertIsNone(tool.needs("ByAnIndex", {"ByAnIndex": [F, H]}))


class CheckedIn(unittest.TestCase):
    def test_the_checked_in_lengths(self):
        made = json.loads((HERE / "buff-lists.json").read_text(encoding="utf-8"))
        lists = {**dict.fromkeys(made["none"], 0), **made["lists"]}
        self.assertTrue(all(n is None or isinstance(n, int) and 0 <= n < 64 for n in lists.values()))
        self.assertGreater(len(lists), 400)
        self.assertEqual({k: lists[k] for k in ("ContagionDebuff", "LunarBlessingBuff", "Chill", "Ignite", "TempestBellComboTracker")},
                         {"ContagionDebuff": 8, "LunarBlessingBuff": 3, "Chill": 0, "Ignite": 0, "TempestBellComboTracker": 2})


if __name__ == "__main__":
    unittest.main()