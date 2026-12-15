#!/usr/bin/env python3
"""Development run, never gate evidence: the Python suites of tools/baseline_g00.sh, one by one,
on a Windows runner. The baseline script itself is bash + Linux network namespaces and is not
run here. Each suite is started exactly as the baseline starts it; its exit code is recorded
(0 PASS, 2 NOT_RUN by the kit's convention, anything else FAIL) and a failing suite never stops
the others. The names of the suites are READ from baseline_g00.sh, never copied here.
Usage: suite_windows.py <Sorgenti> <copy of Sorgenti> <out folder>
"""
import os, pathlib, re, subprocess, sys, time

LIMIT_S = 1500


def names(script, var):
    m = re.search(r'^%s="([^"]*)"' % var, script, re.M)
    if not m:
        raise SystemExit("baseline_g00.sh: %s not found" % var)
    return m.group(1).split()


def main():
    root, copy, out = (pathlib.Path(a).resolve() for a in sys.argv[1:4])
    out.mkdir(parents=True, exist_ok=True)
    script = (root / "tools" / "baseline_g00.sh").read_text(encoding="utf-8")
    plan = [("Puro " + t, [t], []) for t in names(script, "PURE_SUITES")]
    plan += [("SQL " + t, [t], []) for t in names(script, "SQL_SUITES")]
    plan += [("Python " + t, [t], None) for t in names(script, "PYTHON_SUITES")]
    env = dict(os.environ, PYTHONDONTWRITEBYTECODE="1", PYTHONUTF8="1", PYTHONIOENCODING="utf-8")
    rows = []
    for label, (t,), extra in plan:
        args = extra if extra is not None else [str(copy), str(out / ("w_" + t))]
        log = out / (t + ".log")
        t0 = time.monotonic()
        with open(log, "wb") as fh:
            try:
                rc = subprocess.run([sys.executable, "-B", "tools/" + t + ".py"] + args, cwd=copy, env=env,
                                    stdout=fh, stderr=subprocess.STDOUT, timeout=LIMIT_S).returncode
            except subprocess.TimeoutExpired:
                rc = "timeout"
        secs = int(time.monotonic() - t0)
        state = "PASS" if rc == 0 else "NOT_RUN" if rc == 2 else "FAIL"
        text = log.read_bytes().decode("utf-8", errors="replace").replace("\r\n", "\n").rstrip().split("\n")
        last = text[-1][:160] if text else ""
        rows.append((label, state, rc, secs, last))
        print("%-8s %-40s rc=%s %ss | %s" % (state, label, rc, secs, last), flush=True)
    with open(out / "esiti.tsv", "w", encoding="utf-8", newline="\n") as fh:
        for r in rows:
            fh.write("%s\t%s\t%s\t%s\n" % r[:4])
    count = {s: sum(1 for r in rows if r[1] == s) for s in ("PASS", "FAIL", "NOT_RUN")}
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as fh:
            fh.write("| Suite | Esito | Uscita | s |\n|---|---|---|---|\n")
            for r in rows:
                fh.write("| %s | %s | %s | %s |\n" % r[:4])
    print("TOTALE SUITE: %(PASS)d PASS, %(FAIL)d FAIL, %(NOT_RUN)d NOT_RUN" % count)
    return 1 if count["FAIL"] else 0


if __name__ == "__main__":
    sys.exit(main())
