#!/usr/bin/env python3
"""Development run, never gate evidence: the browser scripts of tools/baseline_g00.sh, one by one, on a
Windows runner, started as the baseline starts them (node tools/<name>.mjs with SWISSFM_SHOTS and
SWISSFM_WORK), from the copy of the sources that was built there. The names are READ from
baseline_g00.sh. Exit code 0 PASS, anything else FAIL; a failing script never stops the others.
browser_visiva_v04432 is run as it is, NEVER with --aggiorna.
Usage: browser_windows.py <Sorgenti> <copy of Sorgenti> <out folder>   (SWISSFM_PUPPETEER and SWISSFM_CHROME set)
"""
import os, pathlib, subprocess, sys, time
sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from suite_windows import leftovers, names

LIMIT_S = 1500


def main():
    root, copy, out = (pathlib.Path(a).resolve() for a in sys.argv[1:4])
    out.mkdir(parents=True, exist_ok=True)
    script = (root / "tools" / "baseline_g00.sh").read_text(encoding="utf-8")
    rows = []
    for t in names(script, "BROWSER_SCRIPTS"):
        env = dict(os.environ, SWISSFM_SHOTS=str(out / ("shots_" + t)), SWISSFM_WORK=str(out / ("bw_" + t)))
        (out / ("shots_" + t)).mkdir(exist_ok=True)
        log = out / (t + ".log"); t0 = time.monotonic()
        with open(log, "wb") as fh:
            try:
                rc = subprocess.run(["node", "tools/" + t + ".mjs"], cwd=copy, env=env, stdout=fh, stderr=subprocess.STDOUT, timeout=LIMIT_S).returncode
            except subprocess.TimeoutExpired:
                rc = "timeout"
        secs = int(time.monotonic() - t0)
        state = "PASS" if rc == 0 else "FAIL"
        text = log.read_bytes().decode("utf-8", errors="replace").replace("\r\n", "\n").rstrip().split("\n")
        fails = sum(1 for l in text if l.lstrip().startswith("FAIL"))
        left = leftovers(copy)
        rows.append((t, state, rc, secs, fails))
        print("%-8s %-32s rc=%s %ss FAIL lines=%s left=%s | %s" % (state, t, rc, secs, fails, left, (text[-1][:150] if text else "")), flush=True)
    with open(out / "esiti.tsv", "w", encoding="utf-8", newline="\n") as fh:
        for r in rows:
            fh.write("%s\t%s\t%s\t%s\t%s\n" % r)
    n_fail = sum(1 for r in rows if r[1] == "FAIL")
    print("TOTALE BROWSER: %d PASS, %d FAIL" % (len(rows) - n_fail, n_fail))
    return 1 if n_fail else 0


if __name__ == "__main__":
    sys.exit(main())
