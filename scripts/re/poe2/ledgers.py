"""Writes every PoE2 ledger page anew, in the order in which they depend on each other. After a merge: take either side of a
conflict in one of these pages, resolve the conflicts in their inputs (the marks and case files), and run this.

    python scripts/re/poe2/ledgers.py <results folder> [--gap gap.json] [--list]

The results come from one run of the Core suite on the merged state, which is also its full test run:

    Game_POE2_SURVEY_OUT=<folder>/survey.json Game_POE2_SUPPORT_LEDGER_OUT=<folder>/supports.json \\
    dotnet test tests/GameServer.Core.Tests -c Release --no-build \\
        --logger "trx;LogFileName=core.trx" --results-directory <folder>

Begin with an empty folder: the suite adds to supports.json.proofs. --gap is skill_survey.py's. --list prints the commands
and runs nothing. A generator that fails stops the script, so that no page is left half old without notice.
"""
import argparse
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))


def commands(folder, gap=None):
    """(script, arguments) in order: spirit_ledger.py writes the marks skill_survey.py reads, and gem_coverage.py writes the
    page in which support_ledger.py then replaces its own section."""
    at = lambda name: os.path.join(folder, name)
    return [("passive_stat_coverage.py", []), ("keystone_ledger.py", []), ("gear_stat_coverage.py", []),
            ("spirit_ledger.py", ["--results", at("core.trx")]),
            ("skill_survey.py", [at("survey.json"), "--out", os.path.join(ROOT, "Agents", "docs", "poe2-skill-survey.md")]
             + (["--gap", gap] if gap else [])),
            ("gem_coverage.py", []), ("support_ledger.py", [at("supports.json")])]


def missing(folder):
    return [n for n in ("core.trx", "survey.json", "supports.json", "supports.json.proofs") if not os.path.exists(os.path.join(folder, n))]


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("folder")
    ap.add_argument("--gap")
    ap.add_argument("--list", action="store_true")
    a = ap.parse_args()
    folder = os.path.abspath(a.folder)
    if not a.list and missing(folder):
        raise SystemExit(f"{folder} lacks {', '.join(missing(folder))}: run the Core suite first (see --help)")
    for script, args in commands(folder, a.gap):
        print(script, *args, flush=True)
        if not a.list and subprocess.run([sys.executable, os.path.join(HERE, script), *args], cwd=ROOT).returncode:
            raise SystemExit(f"{script} failed; the pages after it are still the old ones")


if __name__ == "__main__":
    main()
