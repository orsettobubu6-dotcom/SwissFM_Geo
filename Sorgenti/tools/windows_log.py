#!/usr/bin/env python3
"""v0.4.43.2 (phase D, CI-011) - writes the LOG of a Windows (or any) job in the format that tools/derivazione_log.py, tools/evidenze_da_baseline.py and tools/raccogli_evidenze.py read: log.txt (sections
«== HH:MM:SS name» ... «   -> PASS|FAIL|NOT_RUN (Ns)»), esiti.tsv (name<TAB>exit code), run.id and tree.hash, with the lines «RUN_ID» and «HASH_SORGENTE» in EVERY section. Pure Python, no port, standard library only.

This closes the gap of v0.4.43.1: the converter of the baseline read only the log of tools/baseline_g00.sh (Linux); nothing could turn a Windows run into evidence. The Windows job of the CI (.github/workflows/build-net10.yml)
writes its steps with this program and the collector reads them.

  python3 tools/windows_log.py piattaforma <dir> --id-corsa ID --hash HEX
        the «piattaforma» section: what THIS machine shows (`Microsoft Windows [Version ...]` and `RID: win-x64` on Windows; `Linux ...` elsewhere: the log shows what it shows, it is never declared)
  python3 tools/windows_log.py passo <dir> "<step name>" --id-corsa ID --hash HEX [--cwd DIR] -- <command and arguments>
        runs the command (no shell), keeps its whole output as the section, its exit code in esiti.tsv. Exit code of this program: the one of the command (0 PASS; 2 means NOT_RUN by the convention of the baseline)
  python3 tools/windows_log.py aggiungi-ps1 <dir> <ps1 dir> --id-corsa ID --hash HEX
        appends the section «Smoke Windows» that tools/smoke_collector_windows.ps1 -LogDir wrote in <ps1 dir> (a log without the run markers), adding the markers; the ORIGINAL log is kept in <dir>/originali_ps1/
        (the collector copies both: nothing is rewritten silently). The «piattaforma» section of the script is not used (this program writes its own, once).
Exit: 0 written, 2 wrong usage or unreadable input.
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
import datetime as dt
import os
import platform
import re
import shutil
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import derivazione_log as dl  # noqa: E402

FILE_LOG, FILE_ESITI = "log.txt", "esiti.tsv"


def riga_piattaforma():
    """The lines that show the platform: Windows -> `Microsoft Windows [Version ...]` and the runtime identifier; elsewhere `uname -srm`-like (what the machine is, never what we wish)."""
    if platform.system() == "Windows":
        arch = platform.machine().lower()
        rid = {"amd64": "win-x64", "x86_64": "win-x64", "arm64": "win-arm64", "x86": "win-x86"}.get(arch, "win-" + arch)
        return ["Microsoft Windows [Version %s]" % platform.version(), "RID: %s" % rid]
    return ["%s %s %s" % (platform.system(), platform.release(), platform.machine())]


def _scrivi_id(cartella, id_corsa, hash_sorgente):
    os.makedirs(cartella, exist_ok=True)
    p_id, p_h = os.path.join(cartella, "run.id"), os.path.join(cartella, "tree.hash")
    if os.path.exists(p_id):
        if open(p_id, encoding="utf-8").read().strip() != id_corsa:
            raise ValueError("run.id esiste gia' con un altro identificativo di corsa: una cartella di log e' di UNA corsa")
    else:
        with open(p_id, "w", encoding="utf-8", newline="\n") as f:
            f.write(id_corsa + "\n")
    if os.path.exists(p_h):
        if open(p_h, encoding="utf-8").read().strip().split("\n")[-1] != hash_sorgente:
            raise ValueError("tree.hash esiste gia' con un altro hash dei sorgenti")
    else:
        with open(p_h, "w", encoding="utf-8", newline="\n") as f:
            f.write(hash_sorgente + "\n")


def _controlla(id_corsa, hash_sorgente):
    if not dl.RE_ID_CORSA.match("RUN_ID %s" % (id_corsa or "")):
        raise ValueError("--id-corsa non valido (8-64 caratteri: lettere, cifre, . _ -)")
    if not re.match(r"^[0-9a-f]{64}$", hash_sorgente or ""):
        raise ValueError("--hash non e' uno SHA-256 in minuscolo")


def sezione_piattaforma(cartella, id_corsa, hash_sorgente):
    _controlla(id_corsa, hash_sorgente)
    _scrivi_id(cartella, id_corsa, hash_sorgente)
    dl.scrivi_sezione(cartella, FILE_LOG, FILE_ESITI, dl.SEZIONE_PIATTAFORMA, riga_piattaforma(), 0, 0, dt.datetime.now().strftime("%H:%M:%S"), id_corsa, hash_sorgente)


def esegui_passo(cartella, nome, comando, id_corsa, hash_sorgente, cwd=None):
    """Runs the command, writes its section. Returns the exit code of the command (a command that cannot start is 127, with the reason as the section)."""
    _controlla(id_corsa, hash_sorgente)
    _scrivi_id(cartella, id_corsa, hash_sorgente)
    t0 = dt.datetime.now()
    try:
        r = subprocess.run(comando, cwd=cwd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL, timeout=7200)
        rc, out = r.returncode, r.stdout.decode("utf-8", errors="replace")
    except (OSError, subprocess.TimeoutExpired) as e:
        rc, out = 127, "il comando non si e' potuto eseguire: %s" % e
    righe = out.replace("\r\n", "\n").replace("\r", "\n").rstrip("\n").split("\n") if out.strip() else []
    righe = [x for x in righe if not dl.RE_INTESTAZIONE.match(x)]   # an output line that looks like a heading would split the section
    dl.scrivi_sezione(cartella, FILE_LOG, FILE_ESITI, nome, righe, rc, (dt.datetime.now() - t0).total_seconds(), t0.strftime("%H:%M:%S"), id_corsa, hash_sorgente)
    return rc


def aggiungi_ps1(cartella, cartella_ps1, id_corsa, hash_sorgente):
    """Appends the «Smoke Windows» section of the script's own log, with the run markers; keeps the original files."""
    _controlla(id_corsa, hash_sorgente)
    _scrivi_id(cartella, id_corsa, hash_sorgente)
    try:
        testo = open(os.path.join(cartella_ps1, FILE_LOG), encoding="utf-8", errors="replace").read()
        esiti = dl.esiti_uscita(open(os.path.join(cartella_ps1, FILE_ESITI), encoding="utf-8", errors="replace").read())
    except OSError as e:
        raise ValueError("il log dello script non si legge: %s" % e)
    sez = dl.sezioni(testo)
    nome = "Smoke Windows"
    if nome not in sez:
        raise ValueError("nel log dello script non c'e' la sezione «%s»" % nome)
    if nome not in esiti:
        raise ValueError("nel file degli esiti dello script non c'e' «%s»" % nome)
    ora, righe, stato = sez[nome]
    righe = [r for r in righe if not dl.RE_ID_CORSA.match(r) and not dl.RE_HASH_RIGA.match(r)]
    orig = os.path.join(cartella, "originali_ps1")
    os.makedirs(orig, exist_ok=True)
    for f in (FILE_LOG, FILE_ESITI):
        shutil.copyfile(os.path.join(cartella_ps1, f), os.path.join(orig, f))
    dl.scrivi_sezione(cartella, FILE_LOG, FILE_ESITI, nome, righe, esiti[nome], 0, ora, id_corsa, hash_sorgente)
    return esiti[nome]


def main(argv):
    a = list(argv[1:])
    if not a or a[0] not in ("piattaforma", "passo", "aggiungi-ps1"):
        print(__doc__)
        return 2
    cmd = a.pop(0)
    comando = None
    if "--" in a:
        i = a.index("--")
        comando, a = a[i + 1:], a[:i]
    val = {"--id-corsa": None, "--hash": None, "--cwd": None}
    pos = []
    i = 0
    while i < len(a):
        if a[i] in val and i + 1 < len(a):
            val[a[i]] = a[i + 1]
            i += 2
        elif a[i].startswith("--"):
            print("Argomento sconosciuto o senza valore: %s" % a[i], file=sys.stderr)
            return 2
        else:
            pos.append(a[i])
            i += 1
    try:
        if cmd == "piattaforma" and len(pos) == 1:
            sezione_piattaforma(pos[0], val["--id-corsa"], val["--hash"])
            return 0
        if cmd == "passo" and len(pos) == 2 and comando:
            return esegui_passo(pos[0], pos[1], comando, val["--id-corsa"], val["--hash"], val["--cwd"])
        if cmd == "aggiungi-ps1" and len(pos) == 2:
            aggiungi_ps1(pos[0], pos[1], val["--id-corsa"], val["--hash"])
            return 0
    except ValueError as e:
        print("Rifiutato: %s" % e, file=sys.stderr)
        return 2
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
