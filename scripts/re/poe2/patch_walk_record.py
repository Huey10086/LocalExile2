#!/usr/bin/env python3
"""Makes a prepared COPY of the PoE2 client 1.0.1 (Steam build 27643583) report its cell in every frame of a held walk.

For the server's walk contract (Game_POE2_WALK_RECORDS; PORTING-POE2.md, "The held walk as a contract"). Optional: the server
walks a client without it by itself. Only for a copy that `GameServer.Auth patch` and patch_position.py have prepared, never
for the install's exe; any other file is refused and left as it is.

The sender of the walk message (0x14250d310, C->S code 0x63) skips a direction equal to the last one, and anything within
1/30 s of the last message. Changed in it:
  repeat  an unchanged direction other than 0, 0 goes on to the message, past the start of the walk (rbp = 0 marks it)
  signal  a repeat does not fire the "she moves" signal (+0xe90), whose listener closes the open panels; no 1/30 s timer
and in the sender of a skill use (0x142508d00):
  use     sends the held direction once more, with her present cell, right before the use (code in .text's file padding)

  python -B scripts/re/poe2/patch_walk_record.py <copy.exe> [--check | --undo]

The first run keeps the copy as it was in <copy.exe>.before-walk-record. --undo puts back these four places only, so a patch
made after this one stays.
"""
import argparse
import os
from pathlib import Path
import re
import struct
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import patch_position  # noqa: E402

BUILD = "27643583"
# The sender, where it makes the message, its end; the signal; the padding of .text (its code ends at 0x14334481e).
SENDER, QUEUE, DONE = 0x14250D310, 0x14250D480, 0x14250D561
SIGNAL = 0x14014F900
CAVE = 0x143344860


def rel32(at, size, target):
    """The displacement of a jump or call of `size` bytes at `at`."""
    return struct.pack("<i", target - (at + size))


def join(at, *parts):
    """Bytes of the parts one after the other; a part (opcode, target) gets its rel32."""
    out = b""
    for part in parts:
        if isinstance(part, tuple):
            op, target = bytes.fromhex(part[0]), part[1]
            out += op + rel32(at + len(out), len(op) + 4, target)
        else:
            out += bytes.fromhex(part)
    return out


def padded(code, size):
    assert len(code) <= size
    return code + b"\x90" * (size - len(code))


REPEAT, AFTER_SEND, USE = 0x14250D3E0, 0x14250D53A, 0x142508D9F

SITES = [
    # cmp [rdi+7cf8h],esi; jne +13h; mov rax,rsi; shr rax,20h; cmp [rdi+7cfch],eax; je done
    ("repeat", REPEAT, bytes.fromhex("39b7f87c00007513488bc648c1e8203987fc7c00000f8466010000"),
     # cmp [rdi+7cf8h],rsi; jne +12h; test rsi,rsi; je done; xor ebp,ebp; jmp to the message
     padded(join(REPEAT, "4839b7f87c0000", "7512", "4885f6", ("0f84", DONE), "31ed", ("e9", QUEUE)), 27)),
    # test esi,esi; jne; cmp [rsp+64h],esi; je; lea rcx,[rdi+0e90h]; call signal; mov byte [rdi+7922h],1;
    # mov dword [rdi+8f40h],1/30
    ("signal", AFTER_SEND, bytes.fromhex("85f675063974246474" "13" "488d8f900e0000" "e8b023c4fd" "c6872279000001"
                                         "c787408f00008988083d"),
     # test rbp,rbp; je done; test rsi,rsi; je done; lea rcx,[rdi+0e90h]; call signal; mov byte [rdi+7922h],1
     padded(join(AFTER_SEND, "4885ed", "7422", "4885f6", "741d", "488d8f900e0000", ("e8", SIGNAL), "c6872279000001"), 39)),
    # lea rcx,[rsi+0e90h]; call signal
    ("use", USE, bytes.fromhex("488d8e900e0000" "e8556bc4fd"), padded(join(USE, ("e8", CAVE)), 12)),
    # sub rsp,38h; movq xmm0,[rsi+7cf8h]; cvtdq2ps xmm0,xmm0; movq [rsp+28h],xmm0; lea rdx,[rsp+28h]; xor r8d,r8d;
    # mov rcx,rsi; call sender; lea rcx,[rsi+0e90h]; call signal; add rsp,38h; ret
    ("use-code", CAVE, bytes(54),
     join(CAVE, "4883ec38", "f30f7e86f87c0000", "0f5bc0", "660fd6442428", "488d542428", "4533c0", "488bce", ("e8", SENDER),
          "488d8e900e0000", ("e8", SIGNAL), "4883c438", "c3")),
]


def offsets(data):
    """A function from an address to its offset in the file, for addresses inside a section's file part."""
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    count, optional = struct.unpack_from("<H", data, pe + 6)[0], struct.unpack_from("<H", data, pe + 20)[0]
    base = struct.unpack_from("<Q", data, pe + 24 + 24)[0]
    table = [struct.unpack_from("<IIII", data, pe + 24 + optional + 40 * i + 8) for i in range(count)]

    def offset(address):
        for _, start, size, raw in table:
            if start <= address - base < start + size:
                return raw + address - base - start
        raise ValueError(f"0x{address:x} is not in the file")
    return offset


def locate(data):
    """[(name, offset, original, replacement, already patched)], or exits when it is not a prepared copy of this build."""
    try:
        offset, found = offsets(data), []
        for name, address, old, new in SITES:
            assert len(old) == len(new)
            at = offset(address)
            now = data[at:at + len(old)]
            if now not in (old, new):
                raise ValueError(f"the {name} code at 0x{address:x} is another: {now.hex()}")
            found.append((name, at, old, new, now == new))
    except (ValueError, struct.error) as e:
        sys.exit(f"not client build {BUILD}: {e}")
    # Without it the client leaves its cell out of the message, and a record would say nothing.
    try:
        sites = [site for site in patch_position.BUILDS[BUILD] if site[0] == "position"]
        ready = all(done for *_, done in patch_position.locate_sites(data, sites))
    except ValueError as e:
        sys.exit(f"not a prepared copy: {e}")
    if not ready:
        sys.exit("not a prepared copy: run patch_position.py on it first")
    return found


def places(data):
    """{name: what the update check reports}: how often the code of each place is in any build's program, wherever it calls or jumps to."""
    far = {"repeat": [23], "signal": [18], "use": [8]}      # where a distance of four bytes is, which moves with every build
    out = {}
    for name, address, old, new in SITES:
        if name not in far:
            continue
        pattern = b"".join(b"...." if i in far[name] else re.escape(old[i:i + 1])
                           for i in range(len(old)) if not any(at < i < at + 4 for at in far[name]))
        hits = [m.start() for m in re.finditer(pattern, data, re.S)]
        try:
            here = offsets(data)(address)
        except (ValueError, struct.error):
            here = None
        if here is not None and data[here:here + len(old)] == new:
            out[name] = "found once, already patched"
        elif len(hits) != 1:
            out[name] = f"{len(hits)} matches"
        else:
            out[name] = "found once" if hits[0] == here else f"moved to file offset 0x{hits[0]:x}"
    return out


def keep(backup, data):
    """Writes the copy as it is into a new file; one that is there must hold the same."""
    if not os.path.exists(backup):
        with open(backup, "xb") as f:
            f.write(data)
    elif Path(backup).read_bytes() != data:
        sys.exit(f"existing backup differs: {backup}. Use a separate copy.")


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("exe", help="the prepared client copy to change in place")
    does = ap.add_mutually_exclusive_group()
    does.add_argument("--check", action="store_true", help="only say which places are patched")
    does.add_argument("--undo", action="store_true", help="put the original code back")
    args = ap.parse_args()
    if os.path.basename(os.path.realpath(args.exe)).lower() in ("pathofexilesteam.exe", "pathofexile.exe"):
        sys.exit("refusing the install's own exe: give the prepared copy")
    data = Path(args.exe).read_bytes()
    sites = locate(data)
    for name, at, _, _, done in sites:
        print(f"{name}: {'patched' if done else 'unpatched'} at file offset 0x{at:x}")
    todo = [(at, old if args.undo else new) for _, at, old, new, done in sites if done == args.undo]
    if args.check or not todo:
        return
    backup = args.exe + ".before-walk-record"
    if not args.undo:
        if len(todo) != len(sites):
            sys.exit("only some of the places are patched: run it with --undo first")
        keep(backup, data)
    expected = bytearray(data)
    for at, code in todo:
        expected[at:at + len(code)] = code
    with open(args.exe, "r+b") as f:
        for at, code in todo:
            f.seek(at)
            f.write(code)
    if Path(args.exe).read_bytes() != bytes(expected):
        with open(args.exe, "wb") as f:
            f.write(data)
        sys.exit("the file did not change as expected; restored")
    print("original code back" if args.undo else f"patched {len(todo)} places; the copy without them is {backup}")


if __name__ == "__main__":
    main()
