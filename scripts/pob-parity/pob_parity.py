"""Expected values for the server's PoB comparison (tests/GameServer.Core.Tests/PobParityPoe2Tests.cs).

python scripts/pob-parity/pob_parity.py expected --pob <PathOfBuilding-PoE2 checkout> [--out expected.json]
    works the cases of cases.lua and guides.lua out in headless PoB and writes the fixture the tests read.
python scripts/pob-parity/pob_parity.py guides build1.xml [build2.xml ...]
    writes guides.lua: the skill groups and passives of PoB build files as cases.
python scripts/pob-parity/pob_parity.py report [--all]
    runs the comparison on the server and prints its table (needs dotnet, not PoB).

The checkout may also come from POB2_ROOT. Windows only (PoB's own lua51.dll). See README.md.
"""
import argparse, concurrent.futures, ctypes, json, os, pathlib, subprocess, sys, tempfile
import xml.etree.ElementTree as ET

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parent.parent
FIXTURE = ROOT / "tests/GameServer.Core.Tests/PobParity/expected.json"

BOOT = r'''
package.path="./?.lua;./?/init.lua;@RT@/lua/?.lua;@RT@/lua/?/init.lua;"..package.path
package.cpath="@RT@/?.dll;"..package.cpath
arg={}
local ffi=require("ffi")
ffi.cdef[[
typedef struct { const uint8_t* next_in; unsigned avail_in; unsigned long total_in; uint8_t* next_out; unsigned avail_out; unsigned long total_out; const char* msg; void* state; void* a; void* b; void* c; int d; unsigned long e; unsigned long f; } zs;
int inflateInit2_(zs*,int,const char*,int); int inflate(zs*,int); int inflateEnd(zs*);
int deflateInit2_(zs*,int,int,int,int,int,const char*,int); int deflate(zs*,int); int deflateEnd(zs*);
]]
local z=ffi.load("@RT@/zlib1.dll")
local function run(init,step,fin,data)
 local st=ffi.new("zs"); if init(st)~=0 then return nil end
 st.next_in=ffi.cast("const uint8_t*",data); st.avail_in=#data
 local buf=ffi.new("uint8_t[65536]"); local out={}
 while true do
  st.next_out=buf; st.avail_out=65536
  local r=step(st); out[#out+1]=ffi.string(buf,65536-st.avail_out)
  if r~=0 or (st.avail_out~=0 and st.avail_in==0) then break end
 end
 fin(st); return table.concat(out)
end
local dofile0=dofile
function dofile(n)
 local r=dofile0(n)
 if n:match("_SimpleGraphic") then
  function Inflate(d) return run(function(s) return z.inflateInit2_(s,47,"1.2.11",ffi.sizeof("zs")) end,function(s) return z.inflate(s,0) end,z.inflateEnd,d) end
  function Deflate(d) return run(function(s) return z.deflateInit2_(s,9,8,15,8,0,"1.2.11",ffi.sizeof("zs")) end,function(s) return z.deflate(s,4) end,z.deflateEnd,d) end
  function GetUserPath() return "@USER@/" end
  function ConPrintf() end
 end
 return r
end
dofile("HeadlessWrapper.lua")
if not build then error("PoB did not start") end
dofile("@SCRIPT@")
'''


def slashed(path):
    return str(path).replace("\\", "/")


def run_pob(checkout, script, user):
    """Runs a Lua script against a loaded, empty PoB (HeadlessWrapper.lua) in this process."""
    runtime = checkout / "runtime"
    os.add_dll_directory(str(runtime))
    os.chdir(checkout / "src")
    lua = ctypes.CDLL(str(runtime / "lua51.dll"))
    pointer = ctypes.c_void_p
    lua.luaL_newstate.restype = pointer
    lua.luaL_openlibs.argtypes = [pointer]
    lua.luaL_loadstring.argtypes = [pointer, ctypes.c_char_p]
    lua.lua_pcall.argtypes = [pointer, ctypes.c_int, ctypes.c_int, ctypes.c_int]
    lua.lua_tolstring.argtypes = [pointer, ctypes.c_int, pointer]
    lua.lua_tolstring.restype = ctypes.c_char_p
    state = lua.luaL_newstate()
    lua.luaL_openlibs(state)
    code = BOOT.replace("@RT@", slashed(runtime)).replace("@USER@", slashed(user)).replace("@SCRIPT@", slashed(script))
    if lua.luaL_loadstring(state, code.encode()) or lua.lua_pcall(state, 0, 0, 0):
        sys.exit("Lua: " + (lua.lua_tolstring(state, -1, None) or b"?").decode(errors="replace"))
    sys.stdout.flush()


def rounded(value):
    if isinstance(value, float):
        return int(value) if value == int(value) else round(value, 4)
    if isinstance(value, dict):
        return {k: rounded(v) for k, v in value.items()}
    return [rounded(v) for v in value] if isinstance(value, list) else value


def part(args):
    """One process's share of the cases (it loads PoB in itself); `expected` starts them."""
    with tempfile.TemporaryDirectory() as user:
        run_pob(pathlib.Path(args.pob), HERE / "oracle.lua", user)
        os.chdir(HERE)


def expected(args):
    root = args.pob or os.environ.get("POB2_ROOT")
    if not root:
        sys.exit("give the PathOfBuilding-PoE2 checkout with --pob or POB2_ROOT")
    checkout = pathlib.Path(root).resolve()
    out = pathlib.Path(args.out).resolve()
    version = ET.parse(checkout / "manifest.xml").getroot().find("Version").get("number")
    commit = subprocess.run(["git", "-C", str(checkout), "rev-parse", "--short", "HEAD"], capture_output=True, text=True).stdout.strip()
    with tempfile.TemporaryDirectory() as folder:
        def share(job):
            result = pathlib.Path(folder) / f"{job}.json"
            env = dict(os.environ, PARITY_CASES=slashed(pathlib.Path(args.cases).resolve()), PARITY_DIR=slashed(HERE), PARITY_OUT=slashed(result),
                       PARITY_JOB=str(job), PARITY_JOBS=str(args.jobs))
            done = subprocess.run([sys.executable, __file__, "part", "--pob", str(checkout)], env=env, capture_output=True, text=True)
            if done.returncode:
                sys.exit(done.stdout + done.stderr)
            return json.loads(result.read_text(encoding="utf-8"))
        with concurrent.futures.ThreadPoolExecutor(args.jobs) as pool:
            parts = list(pool.map(share, range(1, args.jobs + 1)))
    data = parts[0]
    problems = [p for each in parts for p in each["problems"] or []]
    cases = []
    for case in rounded(sorted((c for each in parts for c in each["cases"]), key=lambda c: c["order"])):
        del case["order"]
        # Lua's empty tables come as [] whatever they stand for.
        case["want"] = dict(sorted((case["want"] or {}).items()))
        cases.append({k: v for k, v in case.items() if v not in (None, [], {})})
    head = {"pob": f"{version} {commit}".strip(), "class": data["class"], "level": data["level"]}
    lines = ",\n".join("  " + json.dumps(c, ensure_ascii=False) for c in cases)
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(head)[:-1] + ', "cases": [\n' + lines + "\n]}\n", encoding="utf-8", newline="\n")
    print(f"PoB {head['pob']}: {len(cases)} cases, {sum(len(c.get('want', {})) for c in cases)} values -> {out}")
    for p in problems:
        print("PROBLEM", p)
    if problems:
        sys.exit(1)


# The skills of a guide the comparison can measure, and what of each.
GUIDE_WANT = {
    "Essence Drain": ["hit", "dot", "seconds", "mana", "time", "chained"],
    "Contagion": ["dot", "seconds", "mana", "time", "radius"],
    "Despair": ["seconds", "mana", "radius", "curseDelay"],
    "Soul Extraction": ["dot", "manaPerSecond"],
}


# What the comparison leaves out of a guide: Wither Away withers enemies for as long as they stand near, which PoB leaves to
# its configuration; Decaying Hex on the curse of a damage case adds a damage over time of its own to the measured one.
GUIDE_WITHOUT_NODES = {"44373"}
GUIDE_WITHOUT_ON_CURSE = {"Decaying Hex"}


def guides(args):
    """A build file's trees and skill sets, taken in pairs: the main tree with weapon set 1's nodes; no items."""
    cases = []
    quote = lambda s: json.dumps(s, ensure_ascii=False)
    for path in args.xml:
        root = ET.parse(path).getroot()
        stem = pathlib.Path(path).stem
        for spec, skills in zip(root.iter("Spec"), root.iter("SkillSet")):
            second = spec.find("WeaponSet2")
            dropped = set((second.get("nodes") or "").split(",")) if second is not None else set()
            nodes = [n for n in spec.get("nodes").split(",") if n and n not in dropped | GUIDE_WITHOUT_NODES]
            groups = [[(g.get("nameSpec"), int(g.get("level"))) for g in k] for k in skills if k.get("enabled") == "true"]
            title = f"guide {stem} {(spec.get('title') or '').split(' - ')[0]}".strip()
            curse = next((g for g in groups if g[0][0] == "Despair"), None)
            lua = lambda g: f"{{ gem = {quote(g[0][0])}, level = {g[0][1]}, supports = {{ {', '.join(quote(s) for s, _ in g[1:])} }} }}"
            tree = "{ " + ", ".join(nodes) + " }"
            for g in groups:
                want = GUIDE_WANT.get(g[0][0])
                if not want:
                    continue
                withs = f"with = {{ {lua([g for g in curse if g[0] not in GUIDE_WITHOUT_ON_CURSE])} }}, " if curse and g[0][0] in ("Essence Drain", "Contagion") else ""
                cases.append(f'add {{ name = {quote(title + ": " + g[0][0])}, skill = {lua(g)}, {withs}passives = {tree},\n    want = {{ {", ".join(map(quote, want))} }} }}')
            cases.append(f'add {{ name = {quote(title + ": character")}, skill = {{ gem = "Essence Drain", level = 1 }}, passives = {tree},\n    want = STATS }}')
    text = ("-- Written by pob_parity.py guides: the skill groups and trees of public guides' PoB builds, without their items, at the\n"
            "-- common level. The second weapon set's nodes are left out.\n"
            'local cases = {}\nlocal STATS = { "life", "maxMana", "energyShield", "manaRegen", "esRecharge", "esDelay", "curseLimit" }\n'
            'local function add(c) c.group = "guide builds"; cases[#cases + 1] = c end\n' + "\n".join(cases) + "\nreturn cases\n")
    (HERE / "guides.lua").write_text(text, encoding="utf-8", newline="\n")
    print(f"{len(cases)} cases -> {HERE / 'guides.lua'}")


def report(args):
    """Builds and runs the comparison; its table goes to a file, which is printed."""
    with tempfile.TemporaryDirectory() as folder:
        table = pathlib.Path(folder) / "report.txt"
        env = dict(os.environ, POB_PARITY="1", POB_PARITY_REPORT=str(table), POB_PARITY_ALL="1" if args.all else "")
        artifacts = ROOT / "artifacts/pob-parity"
        project = ROOT / "tests/GameServer.Core.Tests/GameServer.Core.Tests.csproj"
        built = subprocess.run(["dotnet", "build", str(project), "--artifacts-path", str(artifacts), "-nodeReuse:false", "-v", "q", "-nologo"],
                               capture_output=True, text=True, env=env)
        if built.returncode:
            sys.exit(built.stdout + built.stderr)
        dll = artifacts / "bin/GameServer.Core.Tests/debug/GameServer.Core.Tests.dll"
        ran = subprocess.run(["dotnet", "vstest", str(dll), "--TestCaseFilter:FullyQualifiedName~PobParityPoe2Tests.Report"],
                             capture_output=True, text=True, env=env)
        if not table.exists():
            sys.exit("no report: the data files (data/poe2, or POE2_TEST_DATA) are not there" if ran.returncode == 0 else ran.stdout + ran.stderr)
        sys.stdout.reconfigure(encoding="utf-8")
        print(table.read_text(encoding="utf-8"))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    e = commands.add_parser("expected")
    e.add_argument("--pob")
    e.add_argument("--out", default=str(FIXTURE))
    e.add_argument("--cases", default=str(HERE / "cases.lua"))
    e.add_argument("--jobs", type=int, default=3, help="PoB processes at a time")
    e.set_defaults(run=expected)
    p = commands.add_parser("part")
    p.add_argument("--pob")
    p.set_defaults(run=part)
    g = commands.add_parser("guides")
    g.add_argument("xml", nargs="+")
    g.set_defaults(run=guides)
    r = commands.add_parser("report")
    r.add_argument("--all", action="store_true", help="the matching rows too")
    r.set_defaults(run=report)
    args = parser.parse_args()
    args.run(args)


if __name__ == "__main__":
    main()
