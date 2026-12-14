"""v0.4.43 (G00-C04) - the inventory of the SKIPPED contract checks, GENERATED from the output of the contract checks (never written by hand).

  python3 tools/inventario_skip.py <contract-checks-output.txt> <docs/INVENTARIO_SKIP_G00.md> [--solo-problemi] [--registro tools/roadmap/skip_classificati.json]

Input: the text printed by `dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks` (lines «SKIP <name>: <reason>» and the last line «TOTAL PASSED=n FAILED=n SKIPPED=n»).
Output: a table (id, name, reason, class, critical yes/no, why) in Markdown. Rules:
  * no check may be skipped silently: the number of «SKIP» lines MUST be the «SKIPPED» of the TOTAL line (otherwise exit 1);
  * every skip has a reason after the colon (empty: exit 1);
  * v0.4.43.1 correction 1 (F-1) the class of EACH skip comes from tools/roadmap/skip_classificati.json (check name -> class, reason, proposed-by), the single source of truth shared with the verifier and the
    converter; a skip that the registry does not know is «non_classificato» and counts as CRITICAL (a new skip can never pass unnoticed). There is no classification by reason text any more;
  * a FAILED count above zero, or any «FAIL ...» line, is a problem too: the exit code is 1 (the inventory is not evidence of a green run);
  * exit 0 only if there is no critical skip and no problem, 1 otherwise (the table is written in every case). With --solo-problemi the exit code is 1 only for PROBLEMS (silent skips, failures): it is the form
    that tools/baseline_g00.sh runs, because the judgement on the critical skips is the verifier's (a critical skip is reported in the table and blocks G00-C04 there), not a failure of this step.
"""
# v0.4.43.2 correction (G-10): no bytecode is written, and none is trusted. A __pycache__ or a *.pyc under tools/ is code that the source hash does NOT cover (Python runs an «unchecked» .pyc without looking at its source,
# even with `python3 -I`): when this file is run as a program it REFUSES to start if there is one (this block is copied, on purpose, into every entry point that imports its sibling modules: it must run BEFORE those imports).
import os as _os
import sys as _sys
_sys.dont_write_bytecode = True
if __name__ == "__main__":
    for _r, _ds, _fs in _os.walk(_os.path.dirname(_os.path.abspath(__file__))):
        if "__pycache__" in _ds or any(_f.endswith((".pyc", ".pyo")) for _f in _fs):
            print("Rifiutato: sotto tools/ c'e' bytecode Python (%s): non e' coperto dall'hash sorgente e verrebbe eseguito senza guardare il sorgente. Toglierlo (find tools -name __pycache__ -prune -exec rm -r {} +): gli strumenti non ne scrivono piu' (-B non e' piu' necessario, resta consigliato)." % ", ".join(_os.path.join(_r, _x) for _x in (["__pycache__"] if "__pycache__" in _ds else []) + [_f for _f in _fs if _f.endswith((".pyc", ".pyo"))]), file=_sys.stderr)
            _sys.exit(2)
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import verifica_roadmap as vr  # noqa: E402

BLOCCANTI = vr.CLASSIFICAZIONI_CHE_BLOCCANO


def main(argv):
    a = list(argv[1:])
    solo_problemi = "--solo-problemi" in a
    a = [x for x in a if x != "--solo-problemi"]
    registro_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), vr.FILE_SKIP)
    if "--registro" in a:
        i = a.index("--registro")
        if i + 1 >= len(a):
            print(__doc__)
            return 2
        registro_path = a[i + 1]
        del a[i:i + 2]
    if len(a) != 2:
        print(__doc__)
        return 2
    try:
        registro = vr.carica_skip_classificati(registro_path)
    except ValueError as e:
        print("registro degli skip non valido: %s" % e, file=sys.stderr)
        return 2
    text = open(a[0], encoding="utf-8", errors="replace").read()
    skips = []
    for line in text.splitlines():
        m = re.match(r"^SKIP (.*): ([^:]*)$", line)   # the name may hold «: » (Building dossier: ...), the reason is what follows the LAST one
        if m:
            skips.append((m.group(1), m.group(2).strip()))
    total = re.search(r"^TOTAL PASSED=(\d+) FAILED=(\d+) SKIPPED=(\d+)", text, re.M)
    problems = []
    if not total:
        problems.append("manca la riga TOTAL: l'output non e' quello dei controlli di contratto")
    elif int(total.group(3)) != len(skips):
        problems.append("la riga TOTAL dice %s saltati ma ci sono %d righe SKIP: un controllo e' saltato senza dirlo" % (total.group(3), len(skips)))
    if total and int(total.group(2)) != 0:
        problems.append("%s controlli di contratto sono FALLITI (riga TOTAL: FAILED=%s)" % (total.group(2), total.group(2)))
    fail_lines = [l for l in text.splitlines() if l.startswith("FAIL ")]
    if fail_lines and not (total and int(total.group(2)) != 0):
        problems.append("ci sono %d righe FAIL ma la riga TOTAL non dice FAILED: l'output non e' coerente" % len(fail_lines))
    rows = []
    critical = 0
    for name, reason in skips:
        if not reason:
            problems.append("il controllo «%s» e' saltato senza motivo" % name)
        reg = registro.get(name)
        classe = reg["classificazione"] if reg else "non_classificato"
        crit = classe in BLOCCANTI
        why = ("%s (proposto da: %s)" % (reg["motivo"], reg["proposto_da"])) if reg else "controllo saltato non presente in skip_classificati.json: va classificato prima di dire che il gate passa"
        if crit:
            critical += 1
        rows.append((reg["id"] if reg else "-", name, reason, classe, crit, why))
    out = ["# Inventario dei controlli di contratto saltati (G00-C04)", "",
           "Generato da `tools/inventario_skip.py` dall'output dei controlli di contratto e da `tools/roadmap/skip_classificati.json`; non si scrive a mano. "
           "Saltati: **%d**; critici: **%d**%s." % (len(rows), critical, "" if not total else " (riga TOTAL: passati %s, falliti %s, saltati %s)" % total.groups()), ""]
    if problems:
        out += ["**PROBLEMI**: " + "; ".join(problems), ""]
    out += ["| Id | Controllo | Motivo | Classe | Critico | Perche' |", "|---|---|---|---|---|---|"]
    for sid, name, reason, classe, crit, why in rows:
        out.append("| %s | %s | %s | %s | %s | %s |" % (sid, name.replace("|", "/"), reason.replace("|", "/"), classe, "SI" if crit else "no", why.replace("|", "/")))
    out.append("")
    open(a[1], "w", encoding="utf-8").write("\n".join(out) + "\n")
    print("saltati %d, critici %d%s" % (len(rows), critical, "; PROBLEMI: " + "; ".join(problems) if problems else ""))
    if solo_problemi:
        return 1 if problems else 0
    return 1 if (critical or problems) else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
