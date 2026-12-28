"""side_stream.py on made-up code: the table, the exchanges and the stops (no game needed)."""
import os
import struct
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import side_stream  # noqa: E402

TABLE = bytes(range(100, 164))
LOOP = bytes.fromhex("0fb6013002488d520148ffc1493bc875ec")
SWAPS = bytes.fromhex("410fb60e" "410fb64615" "418806" "41884e15" "410fb64e04" "410fb64602" "41884604" "41884e02")


def client(table_length=64, swaps=SWAPS, copies=1):
    code = b""
    for _ in range(copies):
        at = 0x1000 + len(code)
        code += b"\x48\x8d\x0d" + struct.pack("<i", 0x9000 - at - 7) + b"\x4c\x8d\x05" + struct.pack("<i", 0x9000 + table_length - at - 14)
        code += b"\x0f\x1f\x00" + LOOP + swaps + b"\xb9\x10\x00\x00\x00"
    return [(0x1000, code), (0x9000, TABLE)]


class SideStreamTests(unittest.TestCase):
    def test_the_table_and_the_exchanges_are_read(self):
        self.assertEqual(side_stream.find(client()), {"mask": TABLE.hex(), "swaps": [[0, 0x15], [4, 2]]})

    def test_other_code_stops_it(self):
        crossed = bytes.fromhex("410fb64e04" "410fb64602" "41884602" "41884e04")
        for parts, message in ((client(copies=0), "0 places"), (client(copies=2), "2 places"), (client(table_length=32), "0 places"),
                               (client(swaps=b""), "exchanges no bytes"), (client(swaps=crossed), "another way"), (client()[:1], "no section")):
            with self.subTest(message), self.assertRaisesRegex(SystemExit, message):
                side_stream.find(parts)


if __name__ == "__main__":
    unittest.main()
