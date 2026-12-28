"""Runs the client's monster walk speed roll (Steam build 26744644) under unicorn and prints the vectors of
tests/GameServer.Core.Tests/MonsterSpeedRollPoe2Tests.cs (PORTING-POE2.md, "The monster speed roll").

The Actor setup (0x141e4cbd7) seeds a TinyMT32 with init_by_array 0x1418994c0 over the key [object id (entity +0x88),
the object type's u32 at its type data +8]; 0x1404ff0d0 draws a uniform integer in [min, max] (the actor data
+0xc8 / +0xcc, MonsterVarieties _75 / _76); the walk factor is percent / 100 + 1. The type data's +8 is written by the
type data's base constructor 0x1426377a0 with 0x142637730 over the type's path: the same hash the GameObjectRegister
files the type under (0x1426dea0e), so the type word is the 0x2f7 create message's type hash. This script also runs
0x142637730 on a few paths to show it is InstanceEntities.ObjectTypeHash.

    python scripts/re/poe2/speed_roll_vectors.py
"""
import json
import os
import struct

import pefile
from unicorn import Uc, UC_ARCH_X86, UC_MODE_64
from unicorn.x86_const import *

EXE = os.environ['POE2_EXE']  # the unpatched PathOfExileSteam.exe
BASE = 0x140000000
pe = pefile.PE(EXE, fast_load=True)
mu = Uc(UC_ARCH_X86, UC_MODE_64)
mu.mem_map(BASE, (pe.OPTIONAL_HEADER.SizeOfImage + 0xfff) & ~0xfff)
mu.mem_write(BASE, pe.header)
for s in pe.sections:
    data = s.get_data()
    mu.mem_write(BASE + s.VirtualAddress, data[:max(0, min(len(data), s.Misc_VirtualSize or len(data)))])
STACK, HEAP, RET = 0x10000000, 0x20000000, 0x30000000
mu.mem_map(STACK, 0x100000)
mu.mem_map(HEAP, 0x100000)
mu.mem_map(RET, 0x1000)
mu.mem_write(RET, b'\xc3')
mu.mem_write(0x142bbf100, b'\xc3')   # __chkstk reads the TEB's stack limit; the stack here is committed


def call(fn, rcx=0, rdx=0, r8=0, r9=0):
    sp = (STACK + 0x80000) & ~0xf
    mu.mem_write(sp, struct.pack('<Q', RET))
    mu.reg_write(UC_X86_REG_RSP, sp)
    for reg, v in ((UC_X86_REG_RCX, rcx), (UC_X86_REG_RDX, rdx), (UC_X86_REG_R8, r8), (UC_X86_REG_R9, r9)):
        mu.reg_write(reg, v & 0xffffffffffffffff)
    mu.emu_start(fn, RET, timeout=10_000_000)
    return mu.reg_read(UC_X86_REG_RAX)


STATE, KEY, TEXT = HEAP, HEAP + 0x100, HEAP + 0x200


def roll(object_id, type_word, lo, hi):
    """The percent the client draws (0 for an empty range: 0x141e4cbf3 skips the draw), as the Actor setup does."""
    mu.mem_write(STATE, b'\0' * 0x20)
    mu.mem_write(KEY, struct.pack('<2I', object_id, type_word))
    call(0x1418994c0, STATE, KEY)
    if lo == hi:
        return lo
    v = call(0x1404ff0d0, lo, STATE, lo, hi) & 0xffffffff
    return v - (1 << 32) if v >= 1 << 31 else v


def type_hash(path):
    w = path.encode('utf-16le') + b'\0\0'
    mu.mem_write(TEXT, w)
    return call(0x142637730, TEXT, len(path)) & 0xffffffff


paths = ['Metadata/Characters/Int/Int', 'Metadata/Characters/Str/Str',
         'Metadata/Monsters/Zombies/Farmer/FarmerZombieMedium@1', 'Metadata/Monsters/Urchins/MeleeUrchin1@3']
out = {'hashes': {p: type_hash(p) for p in paths}, 'rolls': []}
for path in paths[2:]:
    t = out['hashes'][path]
    for oid in (0x1000, 0x1001, 0x1234, 0x20005):
        for lo, hi in ((-5, 5), (-10, 10), (-5, 10), (-30, 15)):
            out['rolls'].append({'objectId': oid, 'type': t, 'min': lo, 'max': hi, 'percent': roll(oid, t, lo, hi)})
print(json.dumps(out, indent=1))
