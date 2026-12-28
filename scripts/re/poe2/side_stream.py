"""Writes data/poe2/side-stream.json: how the client makes the key of its messages' second cipher stream.

    python scripts/re/poe2/side_stream.py

The answer to the client's heartbeat ends in 4 bytes of a stream of its own (Agents/docs/poe2-client-messages.md, "The heartbeat's
answer"). Its key is the connection's 64 bytes, each with a byte of a table in the client XORed in, and some of them exchanged
(0x1425f4bd0, build 27491293). The table is the client's, so it is read from the installation and never committed.

{"mask": the 64 bytes in hexadecimal, "swaps": [[index, index], ...] in the client's order}
"""
import json
import os
import re
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
OUT = os.path.join(REPO, "data", "poe2", "side-stream.json")

# lea rcx, [table]; lea r8, [its end]; padding; then: movzx eax, [rcx]; xor [rdx], al; lea rdx, [rdx+1]; inc rcx; cmp rcx, r8; jne
MASK = re.compile(rb"\x48\x8d\x0d(.{4})\x4c\x8d\x05(.{4}).{0,16}?\x0f\xb6\x01\x30\x02\x48\x8d\x52\x01\x48\xff\xc1\x49\x3b\xc8\x75.", re.S)
# movzx ecx, [r14+a]; movzx eax, [r14+b]; mov [r14+a], al; mov [r14+b], cl (without an offset for byte 0)
SWAP = re.compile(rb"\x41\x0f\xb6(?:\x0e|\x4e(.))\x41\x0f\xb6(?:\x06|\x46(.))\x41\x88(?:\x06|\x46(.))\x41\x88(?:\x0e|\x4e(.))", re.S)


def sections(image):
    """(address, bytes) of each section of a PE file, addresses from the image's start."""
    header = struct.unpack_from("<I", image, 0x3C)[0]
    count, optional = struct.unpack_from("<H", image, header + 6)[0], struct.unpack_from("<H", image, header + 20)[0]
    for i in range(count):
        size, address, raw, at = struct.unpack_from("<IIII", image, header + 24 + optional + 40 * i + 8)
        yield address, image[at:at + min(raw, size)]


def find(parts):
    """The table and the exchanged bytes. Stops when the client's code is not the one known: a wrong key ends the connection."""
    def read(address, length):
        for start, data in parts:
            if start <= address and address + length <= start + len(data):
                return data[address - start:address - start + length]
        raise SystemExit("The table's address is in no section of the client. Nothing was written.")

    found = [(start, data, m) for start, data in parts for m in MASK.finditer(data)
             if struct.unpack("<i", m[2])[0] + 7 - struct.unpack("<i", m[1])[0] == 64]
    if len(found) != 1:
        raise SystemExit(f"{len(found)} places in the client make a key this way, not 1. Nothing was written.")
    start, data, m = found[0]
    mask = read(start + m.start() + 7 + struct.unpack("<i", m[1])[0], 64)
    swaps, at = [], m.end()
    while swap := SWAP.match(data, at):
        a, b, to_a, to_b = (g[0] if g else 0 for g in swap.groups())
        if (a, b) != (to_a, to_b) or max(a, b) > 63:
            raise SystemExit("The client exchanges the key's bytes in another way. Nothing was written.")
        swaps.append([a, b])
        at = swap.end()
    if not swaps:
        raise SystemExit("The client exchanges no bytes of the key here. Nothing was written.")
    return {"mask": mask.hex(), "swaps": swaps}


def main():
    sys.path.insert(0, HERE)
    from extractor import DEFAULT_BUNDLES
    client = os.environ.get("POE2_EXE") or os.path.join(os.path.dirname(str(DEFAULT_BUNDLES).rstrip("\\/")), "PathOfExileSteam.exe")
    with open(client, "rb") as f:
        made = find(list(sections(f.read())))
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    # Beside the file and then in its place: other checkouts may have the same file by a hard link.
    with open(OUT + ".new", "w", encoding="utf-8", newline="\n") as f:
        json.dump(made, f)
        f.write("\n")
    os.replace(OUT + ".new", OUT)
    print(f"{len(made['swaps'])} exchanges -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
