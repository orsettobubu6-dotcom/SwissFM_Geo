#!/usr/bin/env python3
"""v0.4.43.1 (correction cycle 1, F-2d) - the OWNER'S tool: signs the approval of ONE skipped check and appends it to approvazioni_proprietario.json.

  SWISSFM_CHIAVE_PROPRIETARIO=<path of the key file> python3 tools/firma_approvazione.py --id SK12 --hash <64 hex source hash being approved> --da "Nome Cognome" --riferimento "decisione del ..." \
         [--file approvazioni_proprietario.json] [--data 2026-12-07T10:00:00+01:00] [--registro tools/roadmap/skip_classificati.json]

What it does: checks that the skip id is in tools/roadmap/skip_classificati.json and that its class can be approved (a CRITICAL, TO-BE-FIXED or unclassified skip is REFUSED: it can never be approved, with or without
a key), reads the key from the file named by the environment variable SWISSFM_CHIAVE_PROPRIETARIO (the key is NEVER in the repository and is never printed), computes HMAC-SHA256 over the WHOLE entry (canonical JSON of {id_skip, classificazione, hash_sorgente, data, da, riferimento}, correction 2 G-7:
who approves and the reference are signed too) and appends {id_skip, classificazione, hash_sorgente, data, da, riferimento, hmac} to the file (schema swissfm-approvazioni/1).
The verifier (tools/verifica_roadmap.py) re-computes the HMAC with the same key: without the key the approvals are treated as ABSENT (the non-critical and environment skips stay unapproved: NO-GO for G00-C04);
an approval for another source hash is STALE and ignored.
WHAT THIS PROVES, HONESTLY: only that whoever signed holds the key. It does not prove who that person is, nor that the decision is wise. Approvals are per skip id: there is no wildcard and no «by reason text».
The tools and agents of the project never have the key and never run this program for the owner.
Exit code: 0 written, 2 wrong usage or a refused approval.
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
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import verifica_roadmap as vr  # noqa: E402


def main(argv):
    a = list(argv[1:])
    v = {"--id": None, "--hash": None, "--da": None, "--riferimento": None, "--file": vr.FILE_APPROVAZIONI, "--data": None,
         "--registro": os.path.join(os.path.dirname(os.path.abspath(__file__)), vr.FILE_SKIP)}
    i = 0
    while i < len(a):
        if a[i] in v and i + 1 < len(a):
            v[a[i]] = a[i + 1]
            i += 2
        else:
            print(__doc__)
            return 2
    for k in ("--id", "--hash", "--da", "--riferimento"):
        if not v[k] or not v[k].strip():
            print("Manca %s.\n" % k, file=sys.stderr)
            print(__doc__)
            return 2
    if not vr.RE_HASH.match(v["--hash"]):
        print("--hash non e' un SHA-256 in minuscolo (64 cifre esadecimali).", file=sys.stderr)
        return 2
    try:
        registro = vr.carica_skip_classificati(v["--registro"])
    except ValueError as e:
        print("Registro degli skip non valido: %s" % e, file=sys.stderr)
        return 2
    per_id = {x["id"]: x for x in registro.values()}
    if v["--id"] not in per_id:
        print("Lo skip %s non e' nel registro: non si approva." % v["--id"], file=sys.stderr)
        return 2
    cl = per_id[v["--id"]]["classificazione"]
    if cl in vr.CLASSIFICAZIONI_CHE_BLOCCANO:
        print("RIFIUTATO: lo skip %s e' «%s»: uno skip critico, da correggere o non classificato non si approva MAI (la regola del gate). Si esegue il controllo, non si approva il salto." % (v["--id"], cl), file=sys.stderr)
        return 2
    chiave, frase = vr.leggi_chiave()
    if chiave is None:
        print("Nessuna chiave: %s" % frase, file=sys.stderr)
        return 2
    data = v["--data"] or vr.dt.datetime.now().astimezone().isoformat(timespec="seconds")
    if vr.leggi_data(data)[0] is None:
        print("--data non e' una data ISO 8601 con fuso orario.", file=sys.stderr)
        return 2
    voce = {"id_skip": v["--id"], "classificazione": cl, "hash_sorgente": v["--hash"], "data": data, "da": v["--da"].strip(), "riferimento": v["--riferimento"].strip()}
    voce["hmac"] = vr.firma_approvazione(chiave, voce)   # correction 2 (G-7): the signature covers the WHOLE entry (canonical JSON minus «hmac»), so «da» and «riferimento» too
    d = {"schema": vr.SCHEMA_APPROVAZIONI, "nota": "Approvazioni firmate dal proprietario (HMAC-SHA256 con una chiave che non e' nel repository). Distinguono solo chi possiede la chiave.", "approvazioni": []}
    if os.path.exists(v["--file"]):
        try:
            with open(v["--file"], encoding="utf-8") as fh:
                d = json.load(fh)
            if d.get("schema") != vr.SCHEMA_APPROVAZIONI or not isinstance(d.get("approvazioni"), list):
                raise ValueError("schema non riconosciuto")
        except (OSError, ValueError) as e:
            print("Il file %s esiste ma non e' un file di approvazioni (%s): non lo tocco." % (v["--file"], e), file=sys.stderr)
            return 2
    d["approvazioni"] = [x for x in d["approvazioni"] if not (x.get("id_skip") == voce["id_skip"] and x.get("hash_sorgente") == voce["hash_sorgente"])] + [voce]
    vr.scrivi_json(v["--file"], d)
    print("Approvazione di %s (%s) per l'hash %s... scritta in %s." % (voce["id_skip"], cl, voce["hash_sorgente"][:12], v["--file"]))
    return 0


if __name__ == "__main__":
    # R0 REV11 · the output is UTF-8 whatever the console says, as every reader of the kit expects (windows_log.py and ci_provenienza.py decode it as UTF-8). On Windows a redirected output takes the code page of the
    # system (cp1252), which python -I does not let the environment change: the refusals (they quote with «…») reached a parent that reads UTF-8 as bytes it could not decode. Nothing changes on Linux.
    for _f in (sys.stdout, sys.stderr):
        if hasattr(_f, "reconfigure"):
            _f.reconfigure(encoding="utf-8", errors="backslashreplace")
    sys.exit(main(sys.argv))
