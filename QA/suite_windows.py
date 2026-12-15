#!/usr/bin/env python3
"""Development run, never gate evidence: the Python suites of tools/baseline_g00.sh, one by one,
on a Windows runner. The baseline script itself is bash + Linux network namespaces and is not
run here. Each suite is started exactly as the baseline starts it; its exit code is recorded
(0 PASS, 2 NOT_RUN by the kit's convention, anything else FAIL) and a failing suite never stops
the others. The names of the suites are READ from baseline_g00.sh, never copied here.
Usage: suite_windows.py <Sorgenti> <copy of Sorgenti> <out folder>
R0 REV11 · tools/suite_piattaforme.tsv marks the suites written for Linux only. On Windows such a suite is not started: it is listed as NON_APPLICABILE with its
reason, and counts neither as PASS nor as FAIL. On every other system all the suites run, as before. To see the plan without running anything, on any system:
       suite_windows.py <Sorgenti> --prova-piattaforma win32      (the value is a sys.platform: win32, linux, ...)
"""
import os, pathlib, re, subprocess, sys, time

LIMIT_S = 1500


def names(script, var):
    m = re.search(r'^%s="([^"]*)"' % var, script, re.M)
    if not m:
        raise SystemExit("baseline_g00.sh: %s not found" % var)
    return m.group(1).split()


def platforms(root):
    """R0 REV11 · {suite: (platforms, reason)} from tools/suite_piattaforme.tsv (UTF-8, LF, one header line, three columns separated by tabs). A value that is not one of the two allowed stops the run."""
    path = pathlib.Path(root) / "tools" / "suite_piattaforme.tsv"
    marks = {}
    for n, line in enumerate(path.read_text(encoding="utf-8").split("\n")[1:], 2):
        if not line:
            continue
        cells = line.split("\t")
        if len(cells) != 3 or cells[1] not in ("linux+windows", "linux"):
            raise SystemExit("suite_piattaforme.tsv, riga %d: servono tre colonne e una piattaforma tra «linux+windows» e «linux»" % n)
        marks[cells[0]] = (cells[1], cells[2])
    return marks


def reason_not_applicable(marks, suite, platform):
    """R0 REV11 · the reason why the suite is not started on this platform (a sys.platform value), or None when it runs. Only Windows leaves out the suites marked «linux»;
    a suite that the file does not list runs (and so stays visible)."""
    mark = marks.get(suite)
    return mark[1] if platform == "win32" and mark and mark[0] == "linux" else None


def read_plan(root):
    """[(label, suite, extra arguments or None)] in the order of the baseline; the names are read from baseline_g00.sh."""
    script = (pathlib.Path(root) / "tools" / "baseline_g00.sh").read_text(encoding="utf-8")
    plan = [("Puro " + t, t, []) for t in names(script, "PURE_SUITES")]
    plan += [("SQL " + t, t, []) for t in names(script, "SQL_SUITES")]
    plan += [("Python " + t, t, None) for t in names(script, "PYTHON_SUITES")]
    return plan


def dry_run(root, platform):
    """R0 REV11 · prints what a run on `platform` would start and what it would leave out. Nothing is started, nothing is written."""
    marks = platforms(root)
    n = {"ESEGUE": 0, "NON_APPLICABILE": 0}
    for label, t, _extra in read_plan(root):
        why = reason_not_applicable(marks, t, platform)
        n["NON_APPLICABILE" if why else "ESEGUE"] += 1
        print("%-15s %-40s%s" % ("NON_APPLICABILE" if why else "ESEGUE", label, " | " + why if why else ""))
    print("PROVA PIATTAFORMA %s: %d suite da eseguire, %d NON_APPLICABILE (nessuna suite avviata)" % (platform, n["ESEGUE"], n["NON_APPLICABILE"]))
    return 0


def leftovers(copy):
    """A suite that stops half way leaves its programs running, and the next one finds the ports taken (first run on Windows: one crash
    made twenty suites fail). Only the processes whose command line names the copy of the sources are stopped: nothing else on the machine."""
    if os.name != "nt":
        return 0
    ps = ("$n=0; Get-CimInstance Win32_Process | Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -and $_.CommandLine.Contains($env:SUITE_COPY) "
          "-and $_.Name -ne 'python.exe' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue; $n++ }; $n")
    r = subprocess.run(["powershell", "-NoProfile", "-Command", ps], env=dict(os.environ, SUITE_COPY=str(copy)), capture_output=True, text=True, timeout=120)
    try:
        return int(r.stdout.strip().split()[-1])
    except (ValueError, IndexError):
        return -1


def main():
    if "--prova-piattaforma" in sys.argv:   # R0 REV11: the plan for a platform, without running anything
        i = sys.argv.index("--prova-piattaforma")
        if len(sys.argv) != 4 or i != 2:
            raise SystemExit("Uso: suite_windows.py <Sorgenti> --prova-piattaforma <win32|linux|...>")
        return dry_run(pathlib.Path(sys.argv[1]).resolve(), sys.argv[3])
    root, copy, out = (pathlib.Path(a).resolve() for a in sys.argv[1:4])
    out.mkdir(parents=True, exist_ok=True)
    plan = read_plan(root)
    marks = platforms(root)
    env = dict(os.environ, PYTHONDONTWRITEBYTECODE="1", PYTHONUTF8="1", PYTHONIOENCODING="utf-8")
    rows = []
    for label, t, extra in plan:
        why = reason_not_applicable(marks, t, sys.platform)
        if why:   # R0 REV11: a suite marked Linux-only is not started on Windows: neither PASS nor FAIL, listed with its reason
            rows.append((label, "NON_APPLICABILE", "-", 0, why))
            print("%-8s %-40s | %s" % ("NON_APPLICABILE", label, why), flush=True)
            continue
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
        left = leftovers(copy)
        rows.append((label, state, rc, secs, last))
        print("%-8s %-40s rc=%s %ss left=%s | %s" % (state, label, rc, secs, left, last), flush=True)
    with open(out / "esiti.tsv", "w", encoding="utf-8", newline="\n") as fh:
        for r in rows:
            fh.write("%s\t%s\t%s\t%s\n" % r[:4])
    count = {s: sum(1 for r in rows if r[1] == s) for s in ("PASS", "FAIL", "NOT_RUN", "NON_APPLICABILE")}
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as fh:
            fh.write("| Suite | Esito | Uscita | s |\n|---|---|---|---|\n")
            for r in rows:
                fh.write("| %s | %s | %s | %s |\n" % r[:4])
            if count["NON_APPLICABILE"]:   # R0 REV11: the suites left out, each with its reason
                fh.write("\n| Suite non applicabile su questo sistema | Motivo |\n|---|---|\n")
                for r in rows:
                    if r[1] == "NON_APPLICABILE":
                        fh.write("| %s | %s |\n" % (r[0], r[4].replace("|", "/")))
    print("TOTALE SUITE: %(PASS)d PASS, %(FAIL)d FAIL, %(NOT_RUN)d NOT_RUN, %(NON_APPLICABILE)d NON_APPLICABILE" % count)
    return 1 if count["FAIL"] else 0


if __name__ == "__main__":
    sys.exit(main())
