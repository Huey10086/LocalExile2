"""Takes files out of the PoE2 Steam bundles through scripts/re/poe2/steamdump, for dat.py and monster_varieties.py.

One steamdump process stays open (`--serve`) and answers every request: opening the bundle index takes seconds, and the
generators ask for thousands of files in small batches. POE2_STEAMDUMP names a built steamdump.exe; without it this
checkout's own is built first, once a run. A file comes into the cache only when it is whole: steamdump writes into a folder
of this process there, and each file is moved from it."""
import atexit
import os
import shutil
import subprocess
import threading

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_BUNDLES = (os.getenv("POE2_BUNDLES") or os.getenv("Game_POE2_BUNDLES")
                   or r"C:\Program Files (x86)\Steam\steamapps\common\Path of Exile 2\Bundles2")
_open = {}
_built = None


def _steamdump():
    """The built steamdump: POE2_STEAMDUMP's, or this checkout's own, brought up to date once."""
    global _built
    if exe := os.environ.get("POE2_STEAMDUMP"):
        return exe
    if not _built:
        project = os.path.join(HERE, "steamdump")
        r = subprocess.run([os.environ.get("LE2_DOTNET", "dotnet"), "build", project, "-c", "Release"], capture_output=True,
                           text=True, encoding="utf-8", errors="replace")
        if r.returncode:
            raise SystemExit(f"steamdump's build failed ({r.returncode}): {r.stdout[-2000:]}{r.stderr[-2000:]}")
        _built = os.path.join(project, "bin", "Release", "net10.0", "SteamDump" + (".exe" if os.name == "nt" else ""))
    return _built


def _part(cache):
    return os.path.join(os.path.abspath(cache), f".part-{os.getpid()}")


def close():
    while _open:
        (_, _, cache), p = _open.popitem()
        try:
            p.stdin.close()
        except BrokenPipeError:
            pass
        try:
            p.wait(10)
        except subprocess.TimeoutExpired:
            p.kill()
            p.wait()
        finally:
            p.stdout.close()
            shutil.rmtree(_part(cache), ignore_errors=True)


def _server(exe, bundles, cache):
    key = (exe, bundles, os.path.abspath(cache))
    if key not in _open or _open[key].poll() is not None:
        if not _open:
            atexit.register(close)
        _open[key] = subprocess.Popen([exe, bundles, _part(cache), "--serve"], stdin=subprocess.PIPE,
                                      stdout=subprocess.PIPE, text=True, encoding="utf-8", bufsize=1)
    return _open[key]


def dump(bundles, cache, paths):
    """Writes each path to the cache; returns steamdump's lines ("<path>: not found" for the missing ones)."""
    # SteamDump flattens forward slashes. Backslashes, drives and protocol delimiters are unsafe.
    for path in paths:
        if not path or path in (".", "..") or any(c in path for c in "\\:\r\n\0"):
            raise ValueError(f"Invalid bundle path: {path!r}")
    p = _server(_steamdump(), bundles, cache)

    def ask():
        try:
            for path in paths:
                p.stdin.write(path + "\n")
            p.stdin.write("\n")
            p.stdin.flush()
        except BrokenPipeError:
            pass  # The reader reports the extractor's exit.

    writer = threading.Thread(target=ask)
    writer.start()
    out = []
    while True:
        line = p.stdout.readline()
        if not line:
            raise SystemExit("steamdump closed")
        if line.strip() == "#done":
            break
        out.append(line.rstrip("\r\n"))
    writer.join()
    for name in {path.replace("/", "_") for path in paths}:
        if os.path.exists(whole := os.path.join(_part(cache), name)):
            os.replace(whole, os.path.join(cache, name))
    return out
