#!/usr/bin/env python3
"""v0.4.43.1 (phase B, correction cycle 1) - turns the output folder of tools/baseline_g00.sh into the structured evidence files that tools/verifica_roadmap.py reads.

  python3 tools/evidenze_da_baseline.py <baseline folder g00_...> [--evidenze evidence] [--versione 0.4.43.1] [--pacchetto <SwissFM_Geo_v..._SORGENTI.zip>]

Input (what baseline_g00.sh writes): evidenze.json (or evidenze.jsonl: one entry per step), log.txt, esiti.tsv (the exit code of every step), contract.txt, tree.hash, skip_inventario.txt.
Output, in <evidenze> (default: evidence/): build_linux.json, contract_checks.json, sql_checks.json, browser_checks.json, regression_checks.json, backup_restore.json, supplementari.json (ENG, DET, MAT, DB, REG),
stress_tests.json (only when there is none from a real run: tools/stress_v04431.py writes it), build_windows.json (always NOT_RUN: there is no Windows run), pacchetto.json (G00-C01: --pacchetto RUNS
tools/verifica_pacchetto.py here and now and keeps its output as a log; without it: NOT_RUN). Schema: tools/roadmap/SCHEMA_EVIDENZE.md.

Rules, so that nothing is ever invented:
  * a file is generated ONLY from logs that exist; a missing input (no log, no exit file, no hash) makes the step NOT_RUN with the reason, never PASS;
  * every executed step points to its log files inside the baseline folder, WITH their sha256 (the verifier re-reads them and re-derives the result: tools/derivazione_log.py). This proves consistency with the
    logs, not that the logs are genuine: the authority is the CI run that produced them;
  * a step that says PASS or FAIL must be found in log.txt (its heading «== HH:MM:SS name» and its «   -> STATUS» line, the same status) and in esiti.tsv (exit code 0 / 2 / other);
  * counts (passed / failed / skipped) are read from the step's own log section; the exact exit code is the one in esiti.tsv;
  * an unexpected count is a FAIL, never a PASS: the three SQL suites must have exactly 23, 16 and 21 checks (G00-C03); the SKIP lines of the contract output must be as many as the TOTAL line says;
  * skips are written with the id and the class that tools/roadmap/skip_classificati.json gives them (a skip it does not know is «non_classificato»), WITHOUT any approval: this program CANNOT approve and has no
    option for it. Approvals exist only as the owner's signed file (approvazioni_proprietario.json, tools/firma_approvazione.py), read by the verifier;
  * the mandatory supplementary checks (ENG, DET, MAT, DB, REG) are derived from the log lines that name their id (derivazione_log.stato_id); an id with no line is NOT_RUN;
  * the platform is the one the log SHOWS (the «piattaforma» section: uname, RID of dotnet --info); without that section it stays only a declaration and the checks that need a platform are NOT_RUN for it;
  * the source hash is the one in tree.hash, which baseline_g00.sh computes with tools/manifest_sorgente.py on the clean copy (without evidence/ and the generated documents);
  * correction 2 (G-2, G-3): the run id (run.id) and the source hash must ALSO be written in the section of every executed step and in the platform section of the log («RUN_ID», «HASH_SORGENTE» lines, written by
    baseline_g00.sh): a step whose section does not carry exactly the run id of run.id and the hash of tree.hash is NOT_RUN, never PASS; the evidence records «id_corsa» and the sha256 of tree.hash
    (ambiente.prova_hash), and the verifier re-reads both from the log folder. A platform section that appears twice is not used (the platform stays a declaration).
Exit code: 0 files written, 2 wrong arguments or nothing readable at all.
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
import glob
import json
import os
import re
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import derivazione_log as dl  # noqa: E402
import verifica_roadmap as vr  # noqa: E402

ATTESI_SQL = {"SQL test_fm_v030_sql": 23, "SQL test_telemetry_v031_sql": 16, "SQL test_alarm_energy_v033_sql": 21}
FILE_PASSI = (
    # (evidence id, regex of the step names, checks covered)
    ("build_linux", r"^build (Debug|Release) -warnaserror$", ["G00-C02"]),
    ("build_linux", r"^Smoke Linux", ["G00-C06"]),
    ("contract_checks", r"^(ContractChecks|inventario dei controlli saltati)$", ["G00-C04"]),
    ("sql_checks", r"^SQL ", ["G00-C03"]),
    ("browser_checks", r"^Browser ", ["G00-C07"]),
    ("regression_checks", r"^(Python |Geo \+ archivio|test_api_security)", ["G00-C07"]),
    ("regression_checks", r"^Python (test_correzioni_v0443|test_analisi_v0439)$", ["G00-C05"]),
    ("backup_restore", r"^(Python (test_base_v0443|test_correzioni_v0443|test_riserve_v04431)|Geo \+ archivio ripristinato|Smoke Linux)", ["G00-C08"]),
)
ORDINE_FILE = ["build_linux", "contract_checks", "sql_checks", "browser_checks", "regression_checks", "backup_restore", "stress_tests"]
PASSI_DI_SERVIZIO = ("piattaforma",)   # steps of the baseline that prove nothing by themselves (the platform capture)
PASSO_REG020 = "REG431-020 baseline completa"   # v0.4.43.2 (G-8): the closing step of the baseline keeps the 0.4.43.1 scenario under its OWN id; REG-020 (0.4.43.2) is «verification from a second machine»
NOTE_NOTE = {   # facts known from the documents of v0.4.43, labelled as notes of this converter: they never change a result
    "Python test_analisi_v0433": "nota del convertitore (non un risultato): docs/VERIFICA_RACCOGLITORE_V0443.md registra questo FAIL come PRE-ESISTENTE, una corsa della sola prova a cavallo dell'ora; la prova e' stata ripetuta altrove con 204/204, ma QUELLA ripetizione non e' in questa cartella.",
    "test_api_security_v0443 (API di Geo)": "nota del convertitore: la prova chiede la porta fissa di Geo, che questo ambiente non puo' usare.",
}
sezioni_log = dl.sezioni   # kept for the callers that used the old names
conteggi = dl.conteggi


def comando_di(nome):
    if nome.startswith("build "):
        return "dotnet build SwissFm.sln -c %s -warnaserror" % nome.split()[1]
    if nome == "ContractChecks":
        return "dotnet run -c Release --no-build --project tests/SwissFm.ContractChecks"
    if nome.startswith("inventario"):
        return "python3 tools/inventario_skip.py contract.txt skip_inventario.txt --solo-problemi"
    if nome.startswith("SQL "):
        return "python3 tools/%s.py" % nome[4:]
    if nome.startswith("Python "):
        return "python3 tools/%s.py <copia pulita> <cartella di lavoro>" % nome[7:]
    if nome.startswith("Puro "):
        return "python3 tools/%s.py" % nome[5:]
    if nome.startswith("Browser "):
        return "node tools/%s.mjs" % nome[8:]
    if nome.startswith("Geo + archivio"):
        return "python3 tools/test_geo_ripristino_v0443.py <copia pulita> <cartella di lavoro>"
    if nome.startswith("Smoke Linux"):
        return "bash tools/smoke_collector_linux.sh <copia pulita> <cartella di lavoro>"
    if nome.startswith("test_api_security"):
        return "python3 tools/test_api_security_v0443.py <radice> <cartella temporanea>"
    if nome == PASSO_REG020:
        return "bash -c <controllo dei passi falliti della baseline>"
    return nome


def leggi_passi(cartella):
    """The step entries of the baseline: evidenze.json (a list) or evidenze.jsonl (one JSON per line)."""
    pj = os.path.join(cartella, "evidenze.json")
    pl = os.path.join(cartella, "evidenze.jsonl")
    if os.path.exists(pj):
        with open(pj, encoding="utf-8") as fh:
            d = json.load(fh)
        if not isinstance(d, list):
            raise ValueError("evidenze.json non e' una lista")
        return d
    if os.path.exists(pl):
        with open(pl, encoding="utf-8") as fh:
            return [json.loads(r) for r in fh.read().split("\n") if r.strip()]
    return None


def saltati_da_contract(contract, registro=None):
    """The SKIP lines of the contract output as skip entries. The id and the class come from the registry tools/roadmap/skip_classificati.json by the EXACT check name; a skip that is not in it is
    «non_classificato» (it blocks). There is NO approval here: this converter cannot approve (the verifier reads the owner's signed file)."""
    registro = registro or {}
    out = []
    for nome, motivo in dl.saltati_da_righe(contract.split("\n")):
        reg = registro.get(nome)
        out.append({"id": reg["id"] if reg else "SKnc%02d" % (len(out) + 1), "nome": nome, "motivo": motivo, "classificazione": reg["classificazione"] if reg else "non_classificato"})
    return out


def costruisci_passi(cartella, passi_raw, log, esiti, contract, registro, note=None, id_corsa=None, hash_s=None):
    """{step name: passo dict} - only what the logs support. With id_corsa and hash_s (correction 2) a step whose log section does not carry exactly that run id and that source hash is NOT_RUN."""
    nomi = [p.get("passo") for p in passi_raw if isinstance(p, dict)]
    sez = dl.sezioni(log, set(nomi)) if log is not None else {}
    rc_di = dl.esiti_uscita(esiti) if esiti is not None else {}
    refs = None
    if log is not None and esiti is not None:
        refs = [{"ruolo": "log", "file": "log.txt", "sha256": dl.sha256_del_file_o_testo(cartella, "log.txt", log)}, {"ruolo": "esiti", "file": "esiti.tsv", "sha256": dl.sha256_del_file_o_testo(cartella, "esiti.tsv", esiti)}]
    out = {}
    for p in passi_raw:
        nome = p.get("passo")
        esito = p.get("esito")
        ultime = [str(x) for x in (p.get("ultime_righe") or [])][-3:]
        base = {"nome": nome, "comando": comando_di(nome), "secondi": p.get("secondi"), "ultime_righe": ultime}
        if nome in NOTE_NOTE:
            base["nota"] = NOTE_NOTE[nome]
        if esito == "NOT_RUN" and nome not in sez:
            base.update(eseguito=False, risultato="NOT_RUN", motivo=" ".join(ultime) or "non eseguito (nessun motivo registrato)")
            out[nome] = base
            continue
        if esito not in ("PASS", "FAIL", "NOT_RUN"):
            base.update(eseguito=False, risultato="NOT_RUN", motivo="esito sconosciuto nel registro dei passi: %r" % (esito,))
            out[nome] = base
            continue
        if log is None:
            base.update(eseguito=False, risultato="NOT_RUN", motivo="log.txt assente: l'esito non si puo' verificare")
            out[nome] = base
            continue
        if esiti is None or nome not in rc_di:
            base.update(eseguito=False, risultato="NOT_RUN", motivo="esiti.tsv assente o senza questo passo: il codice di uscita non si puo' derivare (baseline di una versione precedente dello script?)")
            out[nome] = base
            continue
        if nome not in sez or sez[nome][2] != esito:
            base.update(eseguito=False, risultato="NOT_RUN", motivo="esito %s non riscontrato nel log (intestazione «== ora %s» e riga «-> %s»)" % (esito, nome, esito))
            out[nome] = base
            continue
        rc = rc_di[nome]
        if (esito == "PASS") != (rc == 0) or (esito == "NOT_RUN") != (rc == 2):
            base.update(eseguito=False, risultato="NOT_RUN", motivo="il codice di uscita %d di esiti.tsv contraddice l'esito %s del log" % (rc, esito))
            out[nome] = base
            continue
        if id_corsa is not None or hash_s is not None:
            i_s, h_s, e_m = dl.marcatori_unici(sez[nome][1], "la sezione «%s»" % nome)
            if e_m or (id_corsa is not None and i_s != id_corsa) or (hash_s is not None and h_s != hash_s) or dl.conta_intestazioni(log, nome) > 1:
                base.update(eseguito=False, risultato="NOT_RUN", motivo="la sezione del passo non e' della corsa %s o non porta l'hash dei sorgenti di tree.hash (o compare piu' volte): non si lega ai sorgenti. %s" % (id_corsa, "; ".join(e_m)))
                out[nome] = base
                continue
        if esito == "NOT_RUN":   # rc 2 = the step said «not run here» itself
            base.update(eseguito=False, risultato="NOT_RUN", motivo=" ".join(ultime) or "il passo ha risposto «non eseguito qui» (uscita 2)")
            out[nome] = base
            continue
        base["inizio_locale"] = sez[nome][0]
        base["log"] = refs
        base["sezione"] = nome
        cn = dl.conteggi(sez[nome][1])
        base["eseguito"] = True
        problemi = []
        if cn is not None:
            t, pa, fa, sa = cn
            base["prove"] = {"totale": t, "passate": pa, "fallite": fa, "saltate": sa}
        if nome in ATTESI_SQL:
            if cn is None or cn[1] != ATTESI_SQL[nome] or cn[2] != 0:
                problemi.append("attese %d prove tutte superate (G00-C03), lette %s" % (ATTESI_SQL[nome], cn[1:3] if cn else "nessun conteggio"))
        ln = dl.limite_noto(sez[nome][1])
        if ln:
            base["limite_noto"] = ln   # documented, observed and NOT solved limits: neither PASS nor FAIL, counted apart
        sk = dl.saltati_da_righe(sez[nome][1])
        if nome == "ContractChecks":
            if contract is None:
                problemi.append("contract.txt assente: i saltati non sono verificabili")
            else:
                tot = re.search(r"^TOTAL PASSED=(\d+) FAILED=(\d+) SKIPPED=(\d+)", contract, re.M)
                if not tot:
                    problemi.append("contract.txt senza la riga TOTAL")
                elif int(tot.group(3)) != len(sk) or (cn is not None and cn[3] != len(sk)):
                    problemi.append("la riga TOTAL dice %s saltati, il log del passo %s, ma le righe SKIP sono %d: skip silenzioso" % (tot.group(3), cn[3] if cn else "?", len(sk)))
                    base.pop("prove", None)
                if cn is None:
                    problemi.append("nessun conteggio nel log del passo")
        if sk:   # the skips of the step, from the SKIP lines of ITS section (the same ones the verifier re-reads)
            base["saltati"] = saltati_da_contract("\n".join(sez[nome][1]), registro)
        if esito == "FAIL" or problemi or (cn is not None and cn[2] > 0):
            base["codice_uscita"] = rc if rc != 0 else "diverso_da_zero"
        else:
            base["codice_uscita"] = 0
        if problemi:
            base["nota_convertitore"] = "; ".join(problemi)
        # the declared result is what the record supports (the same rule the verifier applies): never more
        der, _err = vr.deriva_passo(dict(base, risultato=esito), nome)
        base["risultato"] = der
        if problemi and der in ("PASS", "FAIL") and esito != "FAIL":
            base["risultato"] = "FAIL"
            base["codice_uscita"] = "diverso_da_zero"
            for k in ("log", "sezione"):   # the converter turns a PASS of the log into a FAIL (an unexpected count, a silent skip): a FAIL needs no log, and the log would contradict it
                base.pop(k, None)
        out[nome] = base
    return out


def evidenza(id_, cartella_nome, versione, data, hash_s, piattaforma, passi, controlli, limitazioni, comando, ambiente_extra=None, cartella_log=None, id_corsa=None):
    ris = vr.peggiore([p["risultato"] for p in passi]) if passi else "NOT_RUN"
    amb = {"piattaforma": piattaforma}
    amb.update(ambiente_extra or {})
    ev = {"schema": vr.SCHEMA_EVIDENZA, "id": id_, "data": data, "versione": versione, "ambiente": amb, "comando": comando, "hash_sorgente": hash_s,
          "risultato": ris, "limitazioni": limitazioni, "origine": cartella_nome, "passi": passi, "controlli": controlli}
    if cartella_log:
        ev["cartella_log"] = cartella_log
    if id_corsa:
        ev["id_corsa"] = id_corsa
    return ev


def passo_assente(motivo):
    return {"nome": "(assente)", "comando": "-", "eseguito": False, "risultato": "NOT_RUN", "motivo": motivo}


def scrivi(path, obj):
    vr.scrivi_json(path, obj)


def supplementari(rm, passi):
    """F-3: the evidence of the mandatory checks (ENG, DET, MAT, DB, REG, EVD, RES, CI, SEC, VIS). One control per id of the (merged) roadmap; its state is the one the log LINES that name the id give
    (derivazione_log.stato_id), cited with the steps that contain such lines. An id with no line is NOT_RUN. v0.4.43.2 correction (G-8): ONLY the steps registered for the id (`registro_passi`) count, and its
    mandatory steps must be there. Returns (steps in use, controls)."""
    righe = {n: p.get("_righe", []) for n, p in passi.items() if p.get("eseguito") and p.get("log")}   # a step the converter turned into a FAIL has no log refs: it proves nothing
    usati, ctrl = [], []
    registro = rm.get("registro_passi")
    for s in rm.get("supplementari", []):
        sid = s["id"]
        # v0.4.43.2 correction (G-8, G-11): ONLY the steps registered for the id may prove it (`registro_passi`: an id never means two things) and its mandatory steps must be there. Without the registry (older data) every step counts.
        if registro is None:
            trovati = [n for n in righe if dl.stato_id(righe[n], sid)]
            if trovati:
                trovati += [n for n in righe if n not in trovati and dl.ha_marcatore(righe[n], sid)]
            stato = dl.stato_id([r for n in trovati for r in righe[n]], sid) if trovati else None
            problemi = []
        else:
            stato, trovati, problemi = dl.valuta_id(registro, sid, righe)
        if stato is None:
            ctrl.append({"id": sid, "risultato": "NOT_RUN", "passi": ["(assente)"], "note": ("nessuna riga dei passi registrati nomina questo controllo" + ("; " + "; ".join(problemi[:2]) if problemi else "")) if registro is not None else "nessuna riga dei log nomina questo controllo"})
            continue
        ctrl.append({"id": sid, "risultato": stato, "passi": trovati})
        usati += [n for n in trovati if n not in usati]
    return usati, ctrl


def note_derivazione(passi):
    """Sentences for `limitazioni` that the log LINES support and no check id carries: (1) the NON-required supplementary ids the suites print (REG-018b, REG431-nnn, MAT431-nnn: reported, never required, derivazione_log.ids_non_obbligatori);
    (2) what the log of tools/test_cybersecurity_v04432.py says about the run of tools/test_api_security_v0443.py inside it (derivazione_log.suite_geo; it has no step of its own in tools/baseline_g00.sh)."""
    righe = {n: p.get("_righe", []) for n, p in passi.items() if p.get("eseguito") and p.get("log")}
    out = []
    extra = {}
    for n, r in righe.items():
        for i, st in dl.ids_non_obbligatori(r).items():
            extra[i] = st if extra.get(i) in (None, st) else next(x for x in ("FAIL", "NOT_RUN", "SKIP", "NOT_APPLICABLE", "PASS") if x in (extra[i], st))
    if extra:
        out.append("Id non obbligatori stampati dalle suite (riportati, mai richiesti, mai contati per l'id obbligatorio che somiglia): %s." % ", ".join("%s %s" % (i, extra[i]) for i in sorted(extra)))
    for n, r in righe.items():
        if "test_cybersecurity_v04432" not in n:
            continue
        g = dl.suite_geo(r)
        if g is None:
            out.append("tools/test_api_security_v0443.py: nel log del passo «%s» non c'e' la riga «(suite di Geo: uscita N ...)»: la suite di Geo NON risulta eseguita li' dentro (NOT_RUN)." % n)
        else:
            out.append("tools/test_api_security_v0443.py e' eseguita DENTRO il passo «%s» (spazio di rete privato, --rete-privata): uscita %d in %d s, %d righe «[Geo]» PASS e %d FAIL su %d controlli SEC (derivato dalle righe del log)%s." % (n, g["uscita"], g["secondi"], g["pass"], g["fail"], len(g["per_id"]), "; uscita 2 = NOT_RUN (serve root e unshare)" if g["uscita"] == 2 else ""))
    return out


def verifica_ora(zip_path, versione, cartella, id_corsa=None):
    """G00-C01 executed NOW: tools/verifica_pacchetto.py is RUN on the package (a subprocess), its output is kept as a log in the baseline folder (files pacchetto_log.txt and pacchetto_esiti.tsv: new files,
    the log of the baseline is not touched) and the evaluation hash of the package is computed. Never raises: a bad package is a FAIL with the sentences."""
    nome_zip = os.path.basename(zip_path)
    cmd = "python3 tools/verifica_pacchetto.py %s --versione %s" % (nome_zip, versione)
    data = dt.datetime.now().astimezone().isoformat(timespec="seconds")
    t0 = dt.datetime.now()
    aqui = os.path.dirname(os.path.abspath(__file__))
    r = subprocess.run([sys.executable, "-B", "-I", os.path.join(aqui, "verifica_pacchetto.py"), zip_path, "--versione", versione], capture_output=True, text=True, timeout=600)
    righe = (r.stdout + r.stderr).rstrip("\n").split("\n")
    for f in ("pacchetto_log.txt", "pacchetto_esiti.tsv"):
        try:
            os.remove(os.path.join(cartella, f))
        except OSError:
            pass
    h = pieno = None
    if r.returncode == 0:
        try:
            h, pieno = vr.hash_da_pacchetto(zip_path, versione)
        except (ValueError, OSError):
            h = None
    # correction 2 (G-2): the log of the package check carries the run id and the evaluation hash of the PACKAGE it verified (the evidence's hash_sorgente)
    refs = dl.scrivi_sezione(cartella, "pacchetto_log.txt", "pacchetto_esiti.tsv", "verifica_pacchetto", righe, r.returncode, (dt.datetime.now() - t0).total_seconds(), t0.strftime("%H:%M:%S"), id_corsa, h)
    ok = r.returncode == 0 and h is not None
    passo = {"nome": "verifica_pacchetto", "comando": cmd, "eseguito": True, "codice_uscita": 0 if ok else (r.returncode or "diverso_da_zero"), "risultato": "PASS" if ok else "FAIL",
             "log": refs, "sezione": "verifica_pacchetto", "ultime_righe": righe[-3:]}
    if r.returncode == 0 and h is None:
        passo["codice_uscita"] = "diverso_da_zero"
        passo["risultato"] = "FAIL"
        passo["nota_convertitore"] = "il pacchetto e' verificato ma l'hash di valutazione non si calcola"
        # the log says PASS (exit 0): the record must say what the log says, so this case is reported as a FAIL of the converter, not as an inconsistency
        passo["codice_uscita"] = 1
        passo.pop("log")
        passo.pop("sezione")
    if not ok:   # a FAIL needs no log (and its log would carry no hash of a package that did not verify)
        passo.pop("log", None)
        passo.pop("sezione", None)
    return {"data": data, "hash": h, "passo": passo, "ok": ok, "pieno": pieno}


def main(argv):
    a = list(argv[1:])
    valori = {"--evidenze": "evidence", "--versione": None, "--pacchetto": None}
    pos = []
    i = 0
    while i < len(a):
        if a[i] in valori and i + 1 < len(a):
            valori[a[i]] = a[i + 1]
            i += 2
        elif a[i].startswith("--"):
            if a[i] in ("--approvazioni", "--pacchetto-log", "--pacchetto-comando"):
                print("%s non esiste piu': le approvazioni sono SOLO il file firmato del proprietario (tools/firma_approvazione.py, letto dal verificatore) e il pacchetto si verifica con --pacchetto." % a[i], file=sys.stderr)
            else:
                print("Argomento sconosciuto o senza valore: %s" % a[i], file=sys.stderr)
            return 2
        else:
            pos.append(a[i])
            i += 1
    if len(pos) != 1 or not os.path.isdir(pos[0]):
        print(__doc__)
        return 2
    cartella = os.path.abspath(pos[0])
    out_dir = valori["--evidenze"]
    try:
        passi_raw = leggi_passi(cartella)
    except (ValueError, OSError) as e:
        print("evidenze.json illeggibile: %s" % e, file=sys.stderr)
        return 2
    aqui = os.path.dirname(os.path.abspath(__file__))
    try:
        registro = vr.carica_skip_classificati(os.path.join(aqui, vr.FILE_SKIP))
        rm = vr.carica_json(os.path.join(aqui, "roadmap", "roadmap.json"))
        # v0.4.43.2: the roadmap the verifier reads is roadmap.json MERGED with tools/roadmap/supplementari_v04433.json (EVD, RES, CI, SEC, VIS, the new text of MAT and REG, the registered commands). The converter must
        # derive the state of EVERY required supplementary id from the logs, so it merges the same data (vr.unisci_supplementari: the gates and the official criteria are never touched).
        with open(os.path.join(aqui, vr.FILE_SUPPL), "rb") as fh:
            pb = vr.unisci_supplementari(rm, fh.read())
        if pb:
            print("supplementari_v04433.json non e' valido: %s" % "; ".join(pb[:3]), file=sys.stderr)
            return 2
    except (ValueError, OSError) as e:
        print("registro degli skip o roadmap illeggibili: %s" % e, file=sys.stderr)
        return 2

    def leggi(n):
        q = os.path.join(cartella, n)
        if not os.path.exists(q):
            return None
        with open(q, encoding="utf-8", errors="replace") as fh:
            return fh.read()
    log, esiti, contract, tree = leggi("log.txt"), leggi("esiti.tsv"), leggi("contract.txt"), leggi("tree.hash")
    run_id = (leggi("run.id") or "").strip() or None
    if run_id is not None and not dl.RE_ID_CORSA.match("RUN_ID " + run_id):
        print("run.id non contiene un identificativo di corsa valido (%r): i passi non si legano a una corsa e saranno NOT_RUN" % run_id, file=sys.stderr)
        run_id = None
    prova_hash = None
    if tree is not None and os.path.exists(os.path.join(cartella, "tree.hash")):
        with open(os.path.join(cartella, "tree.hash"), "rb") as fh:
            prova_hash = {"ruolo": "hash", "file": "tree.hash", "sha256": dl.sha256_bytes(fh.read())}
    hash_s = tree.strip().split("\n")[-1].strip() if tree else None
    if hash_s is not None and not vr.RE_HASH.match(hash_s):
        print("tree.hash non contiene un SHA-256 (%r): l'hash sorgente resta assente e ogni passo eseguito sara' NOT_RUN" % hash_s, file=sys.stderr)
        hash_s = None
    versione = valori["--versione"]
    if versione is None and log:
        m = re.search(r"dice la versione (\d+(?:\.\d+)+)", log)
        versione = m.group(1) if m else None
    if not versione:
        print("La versione non e' nel log: indicarla con --versione.", file=sys.stderr)
        return 2
    mtime_ref = os.path.join(cartella, "evidenze.json" if os.path.exists(os.path.join(cartella, "evidenze.json")) else "evidenze.jsonl")
    data = dt.datetime.fromtimestamp(os.path.getmtime(mtime_ref)).astimezone().isoformat(timespec="seconds") if os.path.exists(mtime_ref) else dt.datetime.now(dt.timezone.utc).isoformat(timespec="seconds")
    nome_cart = os.path.basename(cartella)
    if passi_raw is None:
        print("Nessun evidenze.json/evidenze.jsonl in %s: ogni evidenza sara' NOT_RUN." % cartella, file=sys.stderr)
        passi_raw = []
    # the platform: only what the log SHOWS (section «piattaforma»); otherwise a declaration, which proves nothing
    piattaforma, prova_pl, nota_piattaforma = "linux", None, "piattaforma presunta Linux (baseline_g00.sh e' uno script bash): nessuna sezione «piattaforma» nel log, quindi i controlli che richiedono una piattaforma restano NOT_RUN"
    if log is not None:
        pl_ref = {"ruolo": "log", "file": "log.txt", "sha256": dl.sha256_del_file_o_testo(cartella, "log.txt", log), "sezione": dl.SEZIONE_PIATTAFORMA}
        pl, id_pl, h_pl, errp = dl.deriva_piattaforma_corsa(cartella, pl_ref)
        if pl and not errp and run_id is not None and id_pl == run_id and (hash_s is None or h_pl == hash_s):
            piattaforma, prova_pl, nota_piattaforma = pl, pl_ref, None
        elif pl:
            nota_piattaforma = "la sezione «piattaforma» del log non e' provata come parte di questa corsa (run.id %s, sezione: corsa %s): %s" % (run_id, id_pl, "; ".join(errp) or "identificativo o hash diversi")
        elif any(p.get("passo") == dl.SEZIONE_PIATTAFORMA for p in passi_raw):
            nota_piattaforma = "la sezione «piattaforma» del log non mostra una piattaforma: %s" % "; ".join(errp)
    passi = costruisci_passi(cartella, passi_raw, log, esiti, contract, registro, None, run_id if run_id else "(run.id assente)", hash_s)
    if log is not None:   # the lines of each executed step, for the derivation of the supplementary checks (not written in the evidence)
        sez_all = dl.sezioni(log)
        for n, p in passi.items():
            if p.get("eseguito") and n in sez_all:
                p["_righe"] = sez_all[n][1]
    if hash_s is None:   # without the hash nothing executed can be tied to the sources: nothing is PASS
        for p in passi.values():
            if p["eseguito"]:
                p.update(eseguito=False, risultato="NOT_RUN", motivo="tree.hash assente o non valido: la prova non si lega ai sorgenti")
                for k in ("codice_uscita", "prove", "saltati", "log", "sezione", "_righe"):
                    p.pop(k, None)
    cmd = "bash tools/baseline_g00.sh <radice> <uscita>   (cartella %s)" % nome_cart
    comuni = ["Dati dalla cartella %s del coordinatore: l'ambiente (versione di .NET, di Python, di Chrome) non e' registrato dallo script e qui non si inventa." % nome_cart,
              "Windows NON e' stato eseguito: vedi build_windows.json.",
              "Questa evidenza e' COERENTE con i log a cui punta (sha256 e derivazione del verificatore); non prova che i log siano autentici: l'autorita' e' la corsa della CI che li ha prodotti."]
    if nota_piattaforma:
        comuni.append(nota_piattaforma)
    amb_extra = {"prova_piattaforma": prova_pl} if prova_pl else {}
    if prova_hash:
        amb_extra["prova_hash"] = prova_hash
    scritti, usati = [], set()
    per_file = {}
    for id_, rx, checks in FILE_PASSI:
        sel = [n for n in passi if re.search(rx, n)]
        usati.update(sel)
        per_file.setdefault(id_, []).append((sel, checks))

    def pulisci(ps):   # the lines kept for the derivation are not part of the evidence
        return [{k: v for k, v in p.items() if k != "_righe"} for p in ps]
    for id_ in ORDINE_FILE:
        spec = per_file.get(id_, [])
        nomi_file = []
        for sel, _c in spec:
            for n in sel:
                if n not in nomi_file:
                    nomi_file.append(n)
        lim = list(comuni)
        if not nomi_file:
            lim.append("Nessun passo di questo tipo nella cartella del coordinatore (baseline_g00.sh non esegue stress test ne' fault injection): nessun risultato, NOT_RUN." if id_ == "stress_tests"
                       else "Nessun passo corrispondente nella cartella del coordinatore: NOT_RUN.")
            ps = [passo_assente("nessun passo corrispondente nei log della baseline")]
            ctrl = []
            if id_ != "stress_tests":
                for _sel, checks in spec:
                    for c in checks:
                        ctrl.append({"id": c, "risultato": "NOT_RUN", "passi": ["(assente)"]})
        else:
            ps = [passi[n] for n in nomi_file]
            ctrl = []
            for sel, checks in spec:
                if not sel and not any(p["nome"] == "(assente)" for p in ps):
                    ps.append(passo_assente("nessun passo corrispondente per %s" % ", ".join(checks)))
                for c in checks:
                    nomi_c = sel or ["(assente)"]
                    # v0.4.43.2 correction (G-11): the steps the DATA require for this criterion (registro_passi, `obbligatori`) must all be in the baseline: with fewer the criterion is NOT_RUN, never PASS
                    manc = dl.passi_mancanti(rm.get("registro_passi"), c, sel) if sel else []
                    if manc:
                        mot = "passi obbligatori per %s assenti dalla baseline (una corsa ridotta prova solo cio' che ha eseguito): %s" % (c, "; ".join(x.replace("\\", "") for x in manc))
                        pa = next((p for p in ps if p["nome"] == "(assente)"), None)
                        if pa is None:
                            ps.append(passo_assente(mot))
                        else:
                            pa["motivo"] += " | " + mot
                        nomi_c = list(sel) + ["(assente)"]
                    der = vr.peggiore([next(p for p in ps if p["nome"] == n)["risultato"] for n in nomi_c])
                    ctrl.append({"id": c, "risultato": der, "passi": nomi_c})
        for p in ps:
            if p["nome"] in NOTE_NOTE:
                lim.append("%s: %s" % (p["nome"], NOTE_NOTE[p["nome"]]))
        if id_ == "contract_checks" and any(p.get("saltati") for p in ps):
            lim.append("I %d controlli saltati sono classificati da tools/roadmap/skip_classificati.json (quelli critici o non classificati non si approvano mai); nessuno e' approvato in questa evidenza: l'approvazione e' il file firmato del proprietario, letto dal verificatore." % sum(len(p.get("saltati", [])) for p in ps))
        ev = evidenza(id_, nome_cart, versione, data, hash_s, piattaforma, pulisci(ps), ctrl, lim, cmd, amb_extra, cartella, run_id)
        if id_ == "stress_tests" and not nomi_file:
            # v0.4.43.1 (phase L) · the stress run is a SEPARATE command (tools/stress_v04431.py) that writes this file itself: a file of a real run is never replaced by this «NOT_RUN»
            try:
                prev = json.load(open(os.path.join(out_dir, "stress_tests.json"), encoding="utf-8"))
                if prev.get("id") == "stress_tests" and any(x.get("eseguito") for x in prev.get("passi", [])):
                    scritti.append((id_, prev.get("risultato", "?") + " (file della corsa di stress, non toccato)"))
                    continue
            except Exception:
                pass
        scrivi(os.path.join(out_dir, id_ + ".json"), ev)
        scritti.append((id_, ev["risultato"]))
    # the mandatory supplementary checks (ENG, DET, MAT, DB, REG), derived from the lines of the logs
    usati_s, ctrl_s = supplementari(rm, passi)
    ps_s = [passi[n] for n in usati_s] or []
    if any(c["passi"] == ["(assente)"] for c in ctrl_s) or not ps_s:
        ps_s.append(passo_assente("nessuna riga dei log nomina questi controlli (per esempio ENG-001..012 senza il passo «Puro test_verifica_roadmap» nella baseline; DB-019 serve Windows)"))
    nr = [c["id"] for c in ctrl_s if c["risultato"] != "PASS"]
    lim_s = list(comuni) + note_derivazione(passi) + ["%d controlli obbligatori su %d non sono PASS in questa corsa (%s): bloccano il GO di G00 (specifica 17: «Test obbligatori non eseguiti»)." % (len(nr), len(ctrl_s), ", ".join(nr[:12]) + ("..." if len(nr) > 12 else ""))]
    es = evidenza("supplementari", nome_cart, versione, data, hash_s, piattaforma, pulisci(ps_s), ctrl_s, lim_s, cmd, amb_extra, cartella, run_id)
    scrivi(os.path.join(out_dir, "supplementari.json"), es)
    scritti.append(("supplementari", es["risultato"]))
    # Windows: never executed, said so
    wp = passo_assente("Nessun ambiente Windows disponibile: il lavoro «collector-windows» della CI e gli script tools/smoke_collector_windows.ps1 non sono mai stati eseguiti. Non si simula Windows con la compilazione Linux.")
    wp["nome"] = "windows"
    wp["comando"] = "dotnet build -c Release -warnaserror; dotnet publish -r win-x64; pwsh tools/smoke_collector_windows.ps1 (lavoro «collector-windows» di .github/workflows/build-net10.yml)"
    ew = {"schema": vr.SCHEMA_EVIDENZA, "id": "build_windows", "data": data, "versione": versione, "ambiente": {"piattaforma": "windows"}, "comando": wp["comando"], "hash_sorgente": hash_s,
          "risultato": "NOT_RUN", "limitazioni": ["NOT_RUN: nessuna evidenza reale su Windows (build, pubblicazione, avvio del Collector pubblicato)."], "origine": nome_cart,
          "passi": [wp], "controlli": [{"id": "G00-C02", "risultato": "NOT_RUN", "passi": ["windows"]}, {"id": "G00-C06", "risultato": "NOT_RUN", "passi": ["windows"]}]}
    scrivi(os.path.join(out_dir, "build_windows.json"), ew)
    scritti.append(("build_windows", "NOT_RUN"))
    # G00-C01: the package is verified here and now (the output of tools/verifica_pacchetto.py is the log)
    id_pacchetto = run_id or "pacchetto_%s" % dt.datetime.now().strftime("%Y%m%d_%H%M%S")
    pk = verifica_ora(valori["--pacchetto"], versione, cartella, id_pacchetto) if valori["--pacchetto"] else None
    if pk is None:
        mot = "nessun pacchetto indicato (--pacchetto): la verifica CRC / manifest / SHA-256 non e' stata eseguita"
        pp = passo_assente(mot)
        pp["nome"] = "verifica_pacchetto"
        ep = {"schema": vr.SCHEMA_EVIDENZA, "id": "pacchetto", "data": data, "versione": versione, "ambiente": {"piattaforma": piattaforma}, "comando": "python3 tools/verifica_pacchetto.py <pacchetto.zip> --versione %s" % versione,
              "hash_sorgente": None, "risultato": "NOT_RUN", "limitazioni": ["NOT_RUN: %s." % mot], "passi": [pp], "controlli": [{"id": "G00-C01", "risultato": "NOT_RUN", "passi": ["verifica_pacchetto"]}]}
    else:
        pa = pk["passo"]
        ep = {"schema": vr.SCHEMA_EVIDENZA, "id": "pacchetto", "data": pk["data"], "versione": versione, "ambiente": {"piattaforma": piattaforma}, "comando": pa["comando"], "hash_sorgente": pk["hash"],
              "risultato": pa["risultato"], "cartella_log": cartella, "id_corsa": id_pacchetto,
              "limitazioni": (["L'hash e' quello di VALUTAZIONE del pacchetto (senza evidence/, documenti generati e *.sqlite; il pacchetto intero ha hash %s)." % pk["pieno"]] if pk.get("pieno") else []) +
                             ["La verifica riguarda il pacchetto indicato nel comando, non l'albero di lavoro: un albero che e' cambiato dopo il pacchetto ha un altro hash e questa evidenza risulta obsoleta.",
                              "Coerente con il log (pacchetto_log.txt): non prova che il log sia autentico."],
              "passi": [pa], "controlli": [{"id": "G00-C01", "risultato": pa["risultato"], "passi": ["verifica_pacchetto"]}]}
    scrivi(os.path.join(out_dir, "pacchetto.json"), ep)
    scritti.append(("pacchetto", ep["risultato"]))
    for n, r in scritti:
        print("%-18s %s" % (n + ".json", r))
    nonmap = sorted(set(passi) - usati - set(usati_s) - set(PASSI_DI_SERVIZIO))
    if nonmap:
        print("Passi non associati a nessun controllo: " + "; ".join(nonmap))
    print("Scritti %d file in %s (hash sorgente %s)." % (len(scritti), out_dir, hash_s or "ASSENTE"))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
