#!/usr/bin/env python3
"""v0.4.43.2 (phase B) - the COLLECTOR of the portable evidence: takes the output folder of tools/baseline_g00.sh, the folder of the stress logs (and the evidence that tools/stress_v04431.py wrote), optionally the log
of the Windows job and the source package, and writes the WHOLE evidence tree (evidence/{manifest_sha256.json, index.json, provenance.json, linux, windows, contract_checks, sql_checks, browser_checks, api_security,
backup_restore, regression_checks, stress_tests, mathematical_checks, roadmap}). Every log that a verification needs is COPIED into the tree and referred to by a RELATIVE path, with its sha256 in the manifest;
nothing in the tree points to a folder of the machine that produced it. Pure Python, no port, no network.

  python3 tools/raccogli_evidenze.py --baseline <g00_... folder> --versione 0.4.43.2 --out <evidence folder>
         [--stress <folder with stress_log.txt, stress_esiti.tsv> [--stress-evidenza <stress_tests.json of the stress run>]]
         [--windows <folder written by tools/windows_log.py>] [--pacchetto <SwissFM_Geo_v..._SORGENTI.zip>]
         [--git-commit <40 hex> | --senza-git "<reason>"] [--sessione <id>]

Rules (nothing is invented, nothing is reconstructed):
  * the evidence of the baseline is derived by tools/evidenze_da_baseline.py (unchanged rules: a step that cannot be found in the log is NOT_RUN, never PASS) in a PRIVATE COPY of the baseline folder, then every
    record is rewritten as schema 2 (tools/roadmap/SCHEMA_EVIDENZE.md, section 9): unique id, session, software version, git commit (or null with the reason), source hash, OS, architecture, SDK, dependencies,
    command, exit code, the three dimensions, UTC date, duration, relative log path, log hash, limitations, non-applicability conditions;
  * a log that is not there is NOT recovered: its step is NOT_RUN (missing evidence). The stress evidence is used ONLY if it is of this software version and this source hash and its log folder is given and
    complete; otherwise the stress record is NOT_RUN with the reason;
  * the Windows record comes ONLY from a Windows log (tools/windows_log.py); without one it is NOT_RUN with the reason: Linux never stands for Windows;
  * the requirement dimension comes from the log markers (tools/roadmap/requisiti_diagnostici.json): without a marker a diagnostic check is REQUIREMENT_UNKNOWN, never PASS;
  * the output folder must not exist or be empty; the tree is checked at the end with tools/evidenze_portabili.py (exit 1 if it is not valid).
Exit: 0 tree written and valid, 1 written but not valid (the sentences are printed), 2 wrong usage or unusable input (nothing written).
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
import contextlib
import datetime as dt
import io
import json
import os
import re
import secrets
import shutil
import sys
import tempfile
import zipfile

AQUI = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, AQUI)
import derivazione_log as dl  # noqa: E402
import evidenze_da_baseline as edb  # noqa: E402
import evidenze_portabili as ep  # noqa: E402
import verifica_roadmap as vr  # noqa: E402

CATEGORIA_DI = {"build_linux": "linux", "contract_checks": "contract_checks", "sql_checks": "sql_checks", "browser_checks": "browser_checks", "regression_checks": "regression_checks",
                "backup_restore": "backup_restore", "stress_tests": "stress_tests", "build_windows": "windows", "pacchetto": "roadmap"}
CATEGORIA_SUPPLEMENTARI = {"MAT": "mathematical_checks", "DB": "backup_restore", "REG": "regression_checks", "DET": "regression_checks", "ENG": "roadmap", "EVD": "roadmap", "RES": "roadmap", "CI": "roadmap", "SEC": "api_security", "VIS": "browser_checks"}
RE_PASSO_API = re.compile(r"api_security|cybersecurity")
MOTIVO_GIT = "i sorgenti sono consegnati come archivio ZIP senza cartella .git: nessun commit disponibile (in CI e' github.sha)"
LIMITE_AUTENTICITA = ("Il manifest SHA-256 dimostra l'INTEGRITA' dei file rispetto all'elenco (nessun byte e' cambiato dopo la raccolta); NON dimostra l'AUTENTICITA' dei risultati: chi puo' scrivere un log e un manifest "
                      "coerenti li scrive entrambi. L'autorita' e' la corsa che ha prodotto i log (CI o macchina del coordinatore); nessuna firma e' apposta da questo strumento.")


def passi_dello_script():
    """The step names that tools/baseline_g00.sh would run (`bash tools/baseline_g00.sh --elenca-passi`: it prints them and runs nothing), or None when bash or the script cannot be used here (H-2, correction cycle 2)."""
    import subprocess
    try:
        r = subprocess.run(["bash", os.path.join(AQUI, "baseline_g00.sh"), "--elenca-passi"], capture_output=True, text=True, timeout=60)
    except (OSError, subprocess.SubprocessError):
        return None
    return [x for x in r.stdout.split("\n") if x] if r.returncode == 0 else None


def passi_registrati_non_nello_script(registro, nomi):
    """The mandatory step patterns of the registry (`registro_passi`, Linux entries) that no step of the script matches: the registry asks for a step the script does not run (renamed or removed). The package step is the converter's."""
    return sorted({rx for v in registro or [] if v.get("piattaforma", "linux") == "linux" for rx in v.get("obbligatori", []) if rx != "verifica_pacchetto" and not any(re.fullmatch(rx, n) for n in nomi)})


def utc_da_iso(s):
    """ISO 8601 with offset (or Z) -> «YYYY-MM-DDTHH:MM:SSZ» in UTC; None if it is not a date."""
    try:
        d = dt.datetime.fromisoformat(s.replace("Z", "+00:00"))
    except (ValueError, AttributeError):
        return None
    if d.tzinfo is None:
        return None
    return d.astimezone(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def leggi_ambiente(cartella):
    """{key: value} of ambiente.txt (lines «key=value») written by baseline_g00.sh; {} when there is none."""
    p = os.path.join(cartella, "ambiente.txt")
    out = {}
    if os.path.isfile(p):
        for r in open(p, encoding="utf-8", errors="replace").read().split("\n"):
            if "=" in r and not r.startswith("#"):
                k, _, v = r.partition("=")
                out[k.strip()] = v.strip()
    return out


def parse_piattaforma(log_testo):
    """(operating system sentence, architecture) from the «piattaforma» section of a log, or (None, None)."""
    sez = dl.sezioni(log_testo or "")
    if dl.SEZIONE_PIATTAFORMA not in sez:
        return None, None
    righe = [r.strip() for r in sez[dl.SEZIONE_PIATTAFORMA][1] if r.strip() and not dl.RE_ID_CORSA.match(r.strip()) and not dl.RE_HASH_RIGA.match(r.strip())]
    for r in righe:
        m = re.match(r"^(Linux|Darwin)\s+(\S+)\s+(\S+)$", r)
        if m:
            return "%s %s" % (m.group(1), m.group(2)), m.group(3)
        if r.startswith("Microsoft Windows"):
            rid = next((x for x in righe if x.startswith("RID:")), "")
            arch = {"win-x64": "x86_64", "win-arm64": "arm64", "win-x86": "x86"}.get(rid.split(":", 1)[-1].strip())
            return r, arch
    return None, None


class Contesto:
    def __init__(self, out, versione, id_sessione, git_commit, git_motivo, hash_prov, diagnostici, na, ambiente_txt, adesso):
        self.out, self.versione, self.id_sessione, self.git_commit, self.git_motivo = out, versione, id_sessione, git_commit, git_motivo
        self.hash_prov, self.diagnostici, self.na, self.ambiente_txt, self.adesso = hash_prov, diagnostici, na, ambiente_txt, adesso
        self._log = {}
        self.registro = None   # rm['registro_passi'] (None: data without registry, no binding)
        self.host = {"hash_baseline": (ambiente_txt or {}).get("host_hash"), "hash_raccolta": ep.host_hash()}   # H-3: the machine that ran the baseline and the one that collects
        self.altra_macchina = ep.altra_macchina(self.host)

    def ammesso(self, cid, nome, piattaforma="linux"):
        if self.registro is None:
            return True
        voci = [v for v in self.registro if v.get("piattaforma", "linux") == piattaforma and re.fullmatch(v["id"], cid)]
        return not voci or any(dl.passo_ammesso(v, nome) for v in voci)

    def righe_del_passo(self, cartella_log, passo):
        """The lines of the section of ONE executed step, read from the COPIED log (the tree itself), or []."""
        if not passo.get("eseguito") or not passo.get("log"):
            return []
        rl = next((r for r in passo["log"] if r.get("ruolo") == "log"), None)
        if not rl:
            return []
        chiave = (cartella_log, rl["file"])
        if chiave not in self._log:
            try:
                self._log[chiave] = dl.sezioni(open(os.path.join(self.out, *cartella_log.split("/"), rl["file"]), encoding="utf-8", errors="replace").read())
            except OSError:
                self._log[chiave] = {}
        s = self._log[chiave].get(passo.get("sezione") or passo["nome"])
        return s[1] if s else []


def ambiente_v2(ev_amb, platform_testo, ctx, motivi):
    """The environment block: platform, OS, architecture, SDK, dependencies. What cannot be recovered is null WITH its reason in `motivi` (never invented)."""
    amb = dict(ev_amb)
    t = ctx.ambiente_txt
    so, arch = parse_piattaforma(platform_testo)
    so = t.get("sistema_operativo") or so
    arch = t.get("architettura") or arch
    sdk = t.get("dotnet")
    amb["sistema_operativo"], amb["architettura"], amb["versione_sdk"] = so, arch, sdk
    if so is None:
        motivi["ambiente.sistema_operativo"] = "nessuna sezione «piattaforma» leggibile nel log e nessun ambiente.txt: non registrato"
    if arch is None:
        motivi["ambiente.architettura"] = "nessuna sezione «piattaforma» leggibile nel log e nessun ambiente.txt: non registrata"
    if sdk is None:
        motivi["ambiente.versione_sdk"] = "la cartella della baseline non ha ambiente.txt (baseline_g00.sh precedente alla 0.4.43.2 o log non fornito): la versione di .NET non e' stata registrata e non si inventa"
    dip = {k: v for k, v in t.items() if k not in ("sistema_operativo", "architettura", "dotnet", "uname", "host_hash")}
    amb["dipendenze"] = dip
    if not dip:
        motivi["ambiente.dipendenze"] = "ambiente.txt assente: le versioni di Python, Node, amqtt, paho-mqtt, Chrome non sono state registrate e non si inventano"
    return amb


def a_v2(ev, categoria, nome, ctx, cartella_rel, platform_testo, id_record=None):
    """One schema-1 evidence dict (already with a RELATIVE `cartella_log`) -> a schema-2 record. Returns the record."""
    rec = {"schema": ep.SCHEMA_EVIDENZA_2, "schema_versione": 2}
    hs = ev.get("hash_sorgente")
    rec["id"] = id_record or "%s@%s+%s" % (nome, ctx.versione, (hs or "senza-hash")[:12])
    rec["versione"] = ev["versione"]
    motivi = {}
    rec["git_commit"] = ctx.git_commit
    if ctx.git_commit is None:
        motivi["git_commit"] = ctx.git_motivo
    rec["hash_sorgente"] = hs
    if hs is None:
        motivi["hash_sorgente"] = "nessun passo eseguito: la prova non si lega a un albero (NOT_RUN)"
    rec["id_sessione"] = ctx.id_sessione
    rec["ambiente"] = ambiente_v2(ev.get("ambiente", {}), platform_testo, ctx, motivi)
    rec["comando"] = ev["comando"]
    passi = ev.get("passi", [])
    codici = [p.get("codice_uscita") for p in passi if p.get("eseguito")]
    if not codici:
        rec["codice_uscita"] = None
        motivi["codice_uscita"] = "nessun passo eseguito: nessun codice di uscita"
    elif any(isinstance(c, int) and c != 0 for c in codici):
        rec["codice_uscita"] = next(c for c in codici if isinstance(c, int) and c != 0)
    elif any(c == "diverso_da_zero" for c in codici):
        rec["codice_uscita"] = "diverso_da_zero"
    else:
        rec["codice_uscita"] = 0
    # per-check dimensions, from the steps' log lines (the verifier recomputes exactly this)
    voci = []
    piatt = (ev.get("ambiente") or {}).get("piattaforma", "")
    by_name = {p["nome"]: p for p in passi}
    controlli = []
    for c in ev.get("controlli", []):
        stato = "PASS" if c["risultato"].startswith("PASS_") else c["risultato"]
        # v0.4.43.2 correction cycle 1 (G-8): the lines of a step that is not REGISTERED for the id never feed its dimensions (the same registry the converter and the verifier use)
        righe = [r for n in c.get("passi", []) if n in by_name and ctx.ammesso(c["id"], n, c.get("piattaforma") or piatt) for r in ctx.righe_del_passo(cartella_rel, by_name[n])]
        dims = ep.dimensioni_controllo(c["id"], stato, righe, ctx.diagnostici, ctx.na, c.get("piattaforma") or piatt, ctx.altra_macchina)
        controlli.append(dict(c, **dims))
        voci.append(dims)
    ids_controlli = {c["id"] for c in ev.get("controlli", [])}
    diag = []
    for dname, d in ctx.diagnostici.items():
        if dname in ids_controlli:
            continue
        for p in passi:
            if p.get("eseguito") and p.get("risultato") == "PASS" and ctx.ammesso(dname, p["nome"], piatt or "linux"):   # same binding as the verifier (G-8): a defect marker counts only from a step registered for that id
                dims = ep.dimensioni_controllo(dname, "PASS", ctx.righe_del_passo(cartella_rel, p), ctx.diagnostici, ctx.na, piatt)
                if dims["requirement_status"] == "REQUIREMENT_FAIL":
                    diag.append(dict({"check_id": dname, "passo": p["nome"]}, **dims))
                    voci.append(dims)
    for p in passi:   # steps that no check maps: executed or not, their requirement is not evaluated here
        if not ev.get("controlli"):
            e, t = ep.dimensioni_da_stato(p.get("risultato"))
            voci.append({"execution_status": e, "test_status": t, "requirement_status": "REQUIREMENT_UNKNOWN"})
    e, t, r = ep.aggrega_dimensioni(voci)
    rec["execution_status"], rec["test_status"], rec["requirement_status"] = e, t, r
    rec["data"] = utc_da_iso(ev["data"]) or ctx.adesso
    sec = [p.get("secondi") for p in passi if isinstance(p.get("secondi"), (int, float))]
    rec["durata_secondi"] = round(float(sum(sec)), 1) if sec else None
    if not sec:
        motivi["durata_secondi"] = "nessuna durata registrata per i passi"
    # the log: the primary file of the log folder, relative
    refs = [rr for p in passi for rr in (p.get("log") or []) if rr.get("ruolo") == "log"]
    rec["cartella_log"] = cartella_rel if refs else None
    if not refs:   # no log, so no proof of platform or hash that points into a log folder (a reference to nothing would be refused)
        rec["ambiente"].pop("prova_piattaforma", None)
        rec["ambiente"].pop("prova_hash", None)
        motivi["cartella_log"] = "nessun passo eseguito con un log: nessuna cartella di log da indicare"
    if refs:
        rec["percorso_log"] = "%s/%s" % (cartella_rel, refs[0]["file"])
        rec["hash_log"] = refs[0]["sha256"]
    else:
        rec["percorso_log"], rec["hash_log"] = None, None
        motivi["percorso_log"] = "nessun passo eseguito con un log: nessun log da indicare"
        motivi["hash_log"] = "nessun log"
    lim = list(ev.get("limitazioni", []))
    rec["limitazioni"] = lim
    cna = []
    if categoria not in ("windows",) and piatt == "linux":
        cna.append("I controlli che richiedono Windows (G00-C02, G00-C06 su Windows, DB-019 NTFS) non si applicano a questa evidenza Linux: li prova il record windows/ (NOT_RUN senza un log Windows).")
    if not any(p.get("eseguito") for p in passi):
        cna.append("Nessun passo e' stato eseguito: l'evidenza e' NOT_RUN e non vale come prova di nessun controllo.")
    rec["condizioni_non_applicabilita"] = cna
    rec["motivi_null"] = motivi
    rec["origine"] = ev.get("origine")
    rec["passi"] = passi
    rec["controlli"] = controlli
    if diag:
        rec["diagnostici"] = diag
    if ev.get("id_corsa"):
        rec["id_corsa"] = ev["id_corsa"]
    rec["dipende_da"] = []
    if "componenti" in ev:
        rec["componenti"] = ev["componenti"]
    # the verifier's reading: the check against the logs is the one of schema 1 (tools/verifica_roadmap.py): these keys keep it identical
    # H-6 (correction cycle 2): the result of a record is the worst of its steps AND of its checks as the logs derive them (a supplementary record whose steps passed but one of whose ids did not run is NOT_RUN, never PASS)
    stati_c = [("PASS" if c["risultato"].startswith("PASS_") else c["risultato"]) for c in ev.get("controlli", [])]
    rec["risultato"] = vr.peggiore([p["risultato"] for p in passi] + stati_c) if (passi or stati_c) else ev["risultato"]
    return rec


def sessione_dei_log(cartella, id_sessione, git_commit):
    """v0.4.43.3 correction cycle 1 (H-3) · None when the baseline folder is consistent with the session and commit the tree is collected for (or is not the folder of a CI run); otherwise a sentence. A baseline of a GitHub run says WHICH
    run (`ci_sessione.txt` written by the workflow, the «CI_ENV» line of every section of log.txt): the collector refuses to put it in a tree of another session or another commit."""
    kv, envs = {}, []
    try:
        p = os.path.join(cartella, "ci_sessione.txt")
        if os.path.isfile(p):
            kv = ep.coppie_chiave_valore(open(p, encoding="utf-8", errors="replace").read())
        p = os.path.join(cartella, "log.txt")
        if os.path.isfile(p):
            envs = ep.leggi_ci_env(open(p, encoding="utf-8", errors="replace").read())[0]
    except OSError:
        return None
    dichiarati = [("ci_sessione.txt", kv.get("ci_sessione"), kv.get("commit"))] if kv else []
    dichiarati += [("la riga CI_ENV del log", "ci-%s-%s" % (e.get("GITHUB_RUN_ID"), e.get("GITHUB_RUN_ATTEMPT")), e.get("GITHUB_SHA")) for e in envs[:1]]
    for dove, sess, commit in dichiarati:
        if id_sessione and sess != id_sessione:
            return "%s dice la sessione %r, la raccolta e' per %r" % (dove, sess, id_sessione)
        if git_commit and commit != git_commit:
            return "%s dice il commit %r, la raccolta e' per %r" % (dove, commit, git_commit)
    return None


def passo_assente(motivo, nome="(assente)", comando="-"):
    return {"nome": nome, "comando": comando, "eseguito": False, "risultato": "NOT_RUN", "motivo": motivo}


def evidenza_vuota(id_, versione, data, piattaforma, passo, controlli, lim, comando=None):
    return {"schema": vr.SCHEMA_EVIDENZA, "id": id_, "data": data, "versione": versione, "ambiente": {"piattaforma": piattaforma}, "comando": comando or passo["comando"], "hash_sorgente": None,
            "risultato": "NOT_RUN", "limitazioni": lim, "passi": [passo], "controlli": controlli}


def copia_cartella_log(sorgente, destinazione, escludi=()):
    """Copies the FILES of a log folder (not sub-folders, except the preserved originals of the Windows script) into the tree. Symbolic links are refused."""
    os.makedirs(destinazione, exist_ok=True)
    for n in sorted(os.listdir(sorgente)):
        p = os.path.join(sorgente, n)
        if os.path.islink(p):
            raise ValueError("collegamento simbolico nella cartella dei log (non ammesso): %s" % n)
        if n in escludi:
            continue
        if os.path.isfile(p):
            shutil.copyfile(p, os.path.join(destinazione, n))
        elif os.path.isdir(p) and n == "originali_ps1":
            for m in sorted(os.listdir(p)):
                q = os.path.join(p, m)
                if os.path.isfile(q) and not os.path.islink(q):
                    os.makedirs(os.path.join(destinazione, n), exist_ok=True)
                    shutil.copyfile(q, os.path.join(destinazione, n, m))


def costruisci_windows(cartella_win, versione, registro, ctx_data, id_windows=None):
    """The Windows evidence, from a log written by tools/windows_log.py: steps «build Release -warnaserror», «Smoke Windows», «NTFS sonda» (the ones that are in the log), platform proved by the log.
    Returns (schema-1 dict, run id, hash) or raises ValueError when the folder is not a usable Windows log."""
    try:
        log = open(os.path.join(cartella_win, "log.txt"), encoding="utf-8", errors="replace").read()
        esiti = open(os.path.join(cartella_win, "esiti.tsv"), encoding="utf-8", errors="replace").read()
        run_id = open(os.path.join(cartella_win, "run.id"), encoding="utf-8").read().strip()
        hash_s = open(os.path.join(cartella_win, "tree.hash"), encoding="utf-8").read().strip().split("\n")[-1].strip()
    except OSError as e:
        raise ValueError("la cartella Windows non e' un log valido (servono log.txt, esiti.tsv, run.id, tree.hash): %s" % e)
    if not vr.RE_HASH.match(hash_s):
        raise ValueError("tree.hash della cartella Windows non contiene uno SHA-256")
    sez = dl.sezioni(log)
    passi_raw = []
    for nome, (ora, righe, stato) in sez.items():
        secondi = 0
        m = re.search(r"\((\d+)s\)", "   -> %s (0s)" % stato) if stato else None
        passi_raw.append({"passo": nome, "esito": stato or "NOT_RUN", "secondi": secondi, "ultime_righe": [r for r in righe if r.strip()][-3:]})
    passi = edb.costruisci_passi(cartella_win, passi_raw, log, esiti, None, registro, None, run_id, hash_s)
    comandi = {"build Release -warnaserror": "dotnet build SwissFm.sln -c Release -warnaserror", "build Debug -warnaserror": "dotnet build SwissFm.sln -c Debug -warnaserror",
               "Smoke Windows": "pwsh tools/smoke_collector_windows.ps1 -Exe publish-collector/SwissFm.Raccoglitore.exe -LogDir <cartella di log>",
               "NTFS sonda": "python3 tools/windows_ntfs_sonda.py <cartella di lavoro>",
               "Evidenze Windows": "python3 tools/test_evidenze_v04432.py --solo-windows"}
    for n, p in passi.items():
        if n in comandi:
            p["comando"] = comandi[n]
    pl_ref = {"ruolo": "log", "file": "log.txt", "sha256": dl.sha256_del_file_o_testo(cartella_win, "log.txt", log), "sezione": dl.SEZIONE_PIATTAFORMA}
    pl, id_pl, h_pl, errp = dl.deriva_piattaforma_corsa(cartella_win, pl_ref)
    amb = {"piattaforma": pl or "windows"}
    lim = ["Questa evidenza viene da un log Windows scritto da tools/windows_log.py: coerente con il log a cui punta, non prova che il log sia autentico (RR-17, RR-19).",
           "Il log dello script PowerShell e' conservato in windows/originali_ps1/ (senza i marcatori della corsa, aggiunti da tools/windows_log.py): vedi RR-21."]
    if pl == "windows" and not errp and id_pl == run_id and h_pl == hash_s:
        amb["prova_piattaforma"] = pl_ref
    else:
        lim.append("la piattaforma Windows NON e' provata dal log (%s): i controlli che la richiedono restano NOT_RUN" % ("; ".join(errp) or "sezione assente o di un'altra corsa"))
    amb["prova_hash"] = {"ruolo": "hash", "file": "tree.hash", "sha256": dl.sha256_bytes(open(os.path.join(cartella_win, "tree.hash"), "rb").read())}
    ctrl = []
    for cid, nomi in (("G00-C02", [n for n in passi if re.match(r"^build (Debug|Release) -warnaserror$", n)]), ("G00-C06", [n for n in passi if n == "Smoke Windows"])):
        if nomi:
            ctrl.append({"id": cid, "risultato": vr.peggiore([passi[n]["risultato"] for n in nomi]), "passi": nomi, "piattaforma": "windows"})
        else:
            ctrl.append({"id": cid, "risultato": "NOT_RUN", "passi": ["(assente)"], "piattaforma": "windows"})
    righe_per = {n: p.get("_righe", []) for n, p in passi.items() if p.get("eseguito") and p.get("log")}
    sez_all = dl.sezioni(log)
    for n, p in passi.items():
        if p.get("eseguito") and n in sez_all:
            righe_per[n] = sez_all[n][1]
    ids_db = list(id_windows) if id_windows else ["DB-018", "DB-019"]   # v0.4.43.3: the ids a Windows log can prove come from the data (`id_windows` of tools/roadmap/supplementari_v04433.json): DB-018, DB-019 (NTFS probe), EVD-014 (the real test)
    for cid in ids_db:
        trovati = [n for n, r in righe_per.items() if dl.stato_id(r, cid)]
        if trovati:
            ctrl.append({"id": cid, "risultato": dl.stato_id([x for n in trovati for x in righe_per[n]], cid), "passi": trovati, "piattaforma": "windows"})
    ps = list(passi.values())
    if not any(c["passi"] != ["(assente)"] for c in ctrl):
        ps.append(passo_assente("nessun passo di build o di smoke nel log Windows"))
    for p in ps:
        p.pop("_righe", None)
    ev = {"schema": vr.SCHEMA_EVIDENZA, "id": "build_windows", "data": ctx_data, "versione": versione, "ambiente": amb, "comando": "python3 tools/windows_log.py (job «collector-windows» di .github/workflows/build-net10.yml)",
          "hash_sorgente": hash_s, "risultato": vr.peggiore([p["risultato"] for p in ps]), "limitazioni": lim, "origine": "windows", "passi": ps, "controlli": ctrl, "id_corsa": run_id}
    if any(p["nome"] == "(assente)" for p in ps) and not any(p.get("eseguito") for p in ps):
        ev["hash_sorgente"] = None if not any(p.get("eseguito") for p in ps) else hash_s
    return ev, run_id, hash_s


def spezza_supplementari(ev):
    """The stage evidence «supplementari» split into disjoint evidence by category (MAT -> mathematical_checks, DB -> backup_restore, ...): every check id lives in ONE record. Returns {file name: schema-1 dict}."""
    gruppi = {}
    for c in ev["controlli"]:
        gruppi.setdefault(CATEGORIA_SUPPLEMENTARI.get(c["id"].split("-")[0], "roadmap"), []).append(c)
    out = {}
    by = {p["nome"]: p for p in ev["passi"]}
    for cat, ctrl in gruppi.items():
        nomi = []
        for c in ctrl:
            for n in c["passi"]:
                if n not in nomi:
                    nomi.append(n)
        ps = [by[n] for n in nomi if n in by]
        if any(n not in by for n in nomi):
            ps.append(by["(assente)"] if "(assente)" in by else passo_assente("nessuna riga dei log nomina questi controlli"))
        e2 = dict(ev)
        e2["passi"] = ps
        e2["controlli"] = [dict(c, passi=[n if n in by else "(assente)" for n in c["passi"]]) for c in ctrl]
        e2["risultato"] = vr.peggiore([p["risultato"] for p in ps])
        e2["id"] = "supplementari_" + cat
        out[(cat, "supplementari_" + cat)] = e2
    return out


def main(argv):
    a = list(argv[1:])
    val = {"--baseline": None, "--stress": None, "--stress-evidenza": None, "--windows": None, "--pacchetto": None, "--versione": None, "--out": None, "--git-commit": None, "--senza-git": None, "--sessione": None}
    i = 0
    while i < len(a):
        if a[i] in val and i + 1 < len(a):
            val[a[i]] = a[i + 1]
            i += 2
        else:
            print("Argomento sconosciuto o senza valore: %s" % a[i], file=sys.stderr)
            print(__doc__)
            return 2
    if not val["--baseline"] or not val["--versione"] or not val["--out"]:
        print(__doc__)
        return 2
    versione = val["--versione"]
    if not re.match(r"^\d+(\.\d+)+$", versione):
        print("--versione non valida: %s" % versione, file=sys.stderr)
        return 2
    base = os.path.abspath(val["--baseline"])
    out = os.path.abspath(val["--out"])
    if not os.path.isdir(base):
        print("La cartella della baseline non esiste: %s" % base, file=sys.stderr)
        return 2
    if os.path.exists(out) and (not os.path.isdir(out) or os.listdir(out)):
        print("Rifiutato: la cartella d'uscita esiste e non e' vuota (non si sovrascrive una raccolta): %s" % out, file=sys.stderr)
        return 2
    # v0.4.43.2 correction cycle 1 (G-15): every input is checked BEFORE anything is written: a missing package or Windows folder is a sentence and exit 2 («nothing written», as documented), never a traceback after a partial tree
    if val["--pacchetto"] and not os.path.isfile(val["--pacchetto"]):
        print("Il pacchetto indicato con --pacchetto non esiste o non e' un file: %s (nessuna raccolta scritta)" % val["--pacchetto"], file=sys.stderr)
        return 2
    if val["--windows"] and not os.path.isdir(val["--windows"]):
        print("La cartella indicata con --windows non esiste o non e' una cartella: %s (nessuna raccolta scritta)" % val["--windows"], file=sys.stderr)
        return 2
    if val["--stress"] and not os.path.isdir(val["--stress"]):
        print("La cartella indicata con --stress non esiste o non e' una cartella: %s (nessuna raccolta scritta)" % val["--stress"], file=sys.stderr)
        return 2
    if val["--stress-evidenza"] and not os.path.isfile(val["--stress-evidenza"]):
        print("Il file indicato con --stress-evidenza non esiste: %s (nessuna raccolta scritta)" % val["--stress-evidenza"], file=sys.stderr)
        return 2
    if val["--git-commit"] and val["--senza-git"]:
        print("--git-commit e --senza-git si escludono", file=sys.stderr)
        return 2
    if val["--git-commit"] and not re.match(r"^[0-9a-f]{40}([0-9a-f]{24})?$", val["--git-commit"]):
        print("--git-commit non e' un identificativo Git", file=sys.stderr)
        return 2
    git_commit, git_motivo = val["--git-commit"], (val["--senza-git"] or MOTIVO_GIT)
    try:
        registro = vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP))
        rm_raw = open(os.path.join(AQUI, vr.FILE_ROADMAP), "rb").read()
        diagnostici, na = ep.carica_diagnostici(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json"))
    except (OSError, ValueError) as e:
        print("dati della roadmap illeggibili: %s" % e, file=sys.stderr)
        return 2
    # H-2 (correction cycle 2): the registry of the steps and the script that runs them must name the same steps: a mandatory step that the script does not run (it was renamed or removed) would make every check that needs it NOT_RUN without a word
    try:
        reg_dati = json.loads(open(os.path.join(AQUI, "roadmap", "supplementari_v04433.json"), encoding="utf-8").read()).get("registro_passi")
    except (OSError, ValueError):
        reg_dati = None
    nomi_script = passi_dello_script()
    if nomi_script is not None and reg_dati:
        manca = passi_registrati_non_nello_script(reg_dati, nomi_script)
        if manca:
            print("Rifiutato: il registro dei passi (tools/roadmap/supplementari_v04433.json, `registro_passi`) esige passi che tools/baseline_g00.sh non esegue (`--elenca-passi`): %s. Correggere lo script o il registro (nessuna raccolta scritta)." % "; ".join(x.replace("\\", "") for x in manca), file=sys.stderr)
            return 2
    adesso = dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    id_sessione = val["--sessione"] or "sessione_%s_%s" % (dt.datetime.now(dt.timezone.utc).strftime("%Y%m%d_%H%M%S"), secrets.token_hex(3))
    tmp = tempfile.mkdtemp(prefix="raccolta_")
    # v0.4.43.2 correction cycle 1 (G-15): the tree is written in a TEMPORARY SIBLING of the output folder and renamed at the end; any failure (a refusal, an exception) removes it: a partial tree is never left behind
    out_finale = out
    try:
        os.makedirs(os.path.dirname(out_finale), exist_ok=True)
        out = tempfile.mkdtemp(prefix=".%s.in-corso-" % os.path.basename(out_finale), dir=os.path.dirname(out_finale))
    except OSError as e:
        print("Non riesco a preparare la cartella d'uscita %s: %s" % (out_finale, e.strerror or e), file=sys.stderr)
        shutil.rmtree(tmp, ignore_errors=True)
        return 2
    completa = False
    try:
        # 1 · private copy of the baseline folder (the converter writes pacchetto_log.txt in it)
        copia = os.path.join(tmp, "base")
        os.makedirs(copia)
        for n in sorted(os.listdir(base)):
            p = os.path.join(base, n)
            if os.path.islink(p):
                print("Rifiutato: collegamento simbolico nella cartella della baseline: %s" % n, file=sys.stderr)
                return 2
            if os.path.isfile(p):
                shutil.copyfile(p, os.path.join(copia, n))
        stage = os.path.join(tmp, "stage")
        argv_b = ["x", copia, "--evidenze", stage, "--versione", versione]
        if val["--pacchetto"]:
            argv_b += ["--pacchetto", os.path.abspath(val["--pacchetto"])]
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            rc = edb.main(argv_b)
        if rc != 0:
            print("La conversione della baseline e' fallita (uscita %s): %s" % (rc, buf.getvalue()[-400:]), file=sys.stderr)
            return 2
        stage_ev = {}
        for n in os.listdir(stage):
            if n.endswith(".json"):
                stage_ev[n[:-5]] = json.load(open(os.path.join(stage, n), encoding="utf-8"))
        hash_prov = next((e["hash_sorgente"] for k, e in stage_ev.items() if k != "pacchetto" and e.get("hash_sorgente")), None)
        if "pacchetto" in stage_ev and stage_ev["pacchetto"].get("hash_sorgente") and hash_prov and stage_ev["pacchetto"]["hash_sorgente"] != hash_prov:
            print("Rifiutato: il pacchetto (hash %s...) e la baseline (hash %s...) sono di sorgenti DIVERSI: la raccolta metterebbe insieme prove di due alberi." % (stage_ev["pacchetto"]["hash_sorgente"][:12], hash_prov[:12]), file=sys.stderr)
            return 2
        mot_ci = sessione_dei_log(copia, id_sessione, git_commit)
        if mot_ci:
            print("Rifiutato: la cartella della baseline e' di un'altra corsa: %s" % mot_ci, file=sys.stderr)
            return 2
        platform_testo = open(os.path.join(copia, "log.txt"), encoding="utf-8", errors="replace").read() if os.path.isfile(os.path.join(copia, "log.txt")) else ""
        ctx = Contesto(out, versione, id_sessione, git_commit, git_motivo, hash_prov, diagnostici, na, leggi_ambiente(copia), adesso)
        try:
            ctx.registro = json.loads(open(os.path.join(AQUI, "roadmap", "supplementari_v04433.json"), encoding="utf-8").read()).get("registro_passi")
        except (OSError, ValueError):
            ctx.registro = None
        # 2 · the tree: logs first (the records read them), then the records
        os.makedirs(out, exist_ok=True)
        copia_cartella_log(copia, os.path.join(out, "linux", "log"), escludi=("evidenze.json",))   # logs under <category>/log/: a *.json in the category folder itself is a record
        records = []   # (categoria, nome, schema-1 dict, cartella_log relative, platform text)
        for k, e in stage_ev.items():
            if k in ("stress_tests", "build_windows"):
                continue
            e = dict(e)
            if e.get("cartella_log"):
                e["cartella_log"] = "linux/log"
            if k == "supplementari":
                for (cat, nome), e2 in spezza_supplementari(e).items():
                    records.append((cat, nome, e2, "linux/log", platform_testo))
                continue
            if k == "regression_checks":   # the API / cybersecurity suites live in api_security/
                api = [p for p in e["passi"] if RE_PASSO_API.search(p["nome"])]
                resto = [p for p in e["passi"] if p not in api]
                nomi_api = {p["nome"] for p in api}
                e_api = dict(e, id="api_security", passi=api or [passo_assente("nessun passo della sicurezza dell'API (tools/test_api_security_v0443.py) nella baseline: NOT_RUN")],
                             controlli=[{"id": "G00-C07", "risultato": vr.peggiore([p["risultato"] for p in api]) if api else "NOT_RUN", "passi": [p["nome"] for p in api] or ["(assente)"]}])
                e_api["risultato"] = vr.peggiore([p["risultato"] for p in e_api["passi"]])
                if not api:
                    e_api["hash_sorgente"] = None
                    e_api.pop("cartella_log", None)
                    e_api.pop("id_corsa", None)
                records.append(("api_security", "api_security", e_api, "linux/log", platform_testo))
                res_di = {p["nome"]: p["risultato"] for p in resto}
                nuovi = []
                for c in e["controlli"]:
                    rimasti = [n for n in c["passi"] if n not in nomi_api]
                    if rimasti:   # the result of a check that loses its API steps is recomputed from the steps that remain (the API steps are judged in api_security/)
                        nuovi.append(dict(c, passi=rimasti, risultato=vr.peggiore([res_di.get(n, "NOT_RUN") for n in rimasti])))
                e = dict(e, passi=resto, controlli=nuovi)
                e["risultato"] = vr.peggiore([p["risultato"] for p in resto]) if resto else "NOT_RUN"
            records.append((CATEGORIA_DI.get(k, "roadmap"), k, e, "linux/log", platform_testo))
        # stress
        stress_dir = os.path.abspath(val["--stress"]) if val["--stress"] else None
        stress_json = val["--stress-evidenza"] or (os.path.join(stress_dir, "stress_tests.json") if stress_dir and os.path.isfile(os.path.join(stress_dir, "stress_tests.json")) else None)
        motivo_stress = None
        es = None
        if not stress_dir:
            motivo_stress = "nessuna cartella dei log dello stress indicata (--stress): evidenza mancante"
        elif not stress_json or not os.path.isfile(stress_json):
            motivo_stress = "i log dello stress ci sono ma manca l'evidenza della corsa (stress_tests.json): non si ricostruisce da soli log"
        elif not all(os.path.isfile(os.path.join(stress_dir, f)) for f in ("stress_log.txt", "stress_esiti.tsv")):
            motivo_stress = "la cartella dello stress non ha stress_log.txt e stress_esiti.tsv: log non recuperabile"
        else:
            try:
                es = json.load(open(stress_json, encoding="utf-8"))
            except (OSError, ValueError) as e:
                motivo_stress = "stress_tests.json illeggibile: %s" % e
            if es is not None:
                if es.get("versione") != versione:
                    motivo_stress = "l'evidenza dello stress e' della versione %s, si raccoglie la %s: evidenza di un'altra versione, non usata" % (es.get("versione"), versione)
                elif hash_prov and es.get("hash_sorgente") != hash_prov:
                    motivo_stress = "l'evidenza dello stress e' di un altro albero (hash %s... contro %s...): non usata" % ((es.get("hash_sorgente") or "assente")[:12], hash_prov[:12])
        if motivo_stress is None:
            copia_cartella_log(stress_dir, os.path.join(out, "stress_tests", "log"), escludi=("stress_tests.json",))
            es["cartella_log"] = "stress_tests/log"
            # the log folder is the one the evidence says: its files must be the ones the references name (checked by the verifier)
            records.append(("stress_tests", "stress_tests", es, "stress_tests/log", open(os.path.join(stress_dir, "stress_log.txt"), encoding="utf-8", errors="replace").read()))
        else:
            es0 = evidenza_vuota("stress_tests", versione, stage_ev["pacchetto"]["data"] if "pacchetto" in stage_ev else adesso, "linux",
                                 passo_assente(motivo_stress, "stress", "python3 tools/stress_v04431.py <radice> <cartella di lavoro>"), [],
                                 ["NOT_RUN: " + motivo_stress, "Il profilo da 10'000 punti non e' eseguibile in ogni caso (limite del prodotto di 2'000 sensori, RR-10): resta NOT_RUN / requisito non soddisfatto."])
            records.append(("stress_tests", "stress_tests", es0, None, ""))
        # windows
        win = None
        id_windows_dati = json.loads(open(os.path.join(AQUI, "roadmap", "supplementari_v04433.json"), encoding="utf-8").read()).get("id_windows")
        if val["--windows"]:
            wd = os.path.abspath(val["--windows"])
            try:
                win, _rid, hwin = costruisci_windows(wd, versione, registro, adesso, id_windows_dati)
                if hash_prov and hwin != hash_prov:
                    print("Rifiutato: il log Windows (hash %s...) e' di sorgenti diversi dalla baseline (%s...)." % (hwin[:12], hash_prov[:12]), file=sys.stderr)
                    return 2
                copia_cartella_log(wd, os.path.join(out, "windows", "log"))
                win["cartella_log"] = "windows/log"
                records.append(("windows", "build_windows", win, "windows/log", open(os.path.join(wd, "log.txt"), encoding="utf-8", errors="replace").read()))
            except ValueError as e:
                print("Rifiutato: %s" % e, file=sys.stderr)
                return 2
        else:
            ew = stage_ev.get("build_windows")
            ew = dict(ew)
            for p in ew["passi"]:
                p["motivo"] = "Nessun log Windows fornito (--windows): il job «collector-windows» non e' stato eseguito o il suo log non e' stato raccolto. NOT_RUN: non si simula Windows con la compilazione Linux."
            records.append(("windows", "build_windows", ew, None, ""))
        # 3 · records -> schema 2, written
        indice = []
        scritti = {}
        for cat, nome, e, cart, ptxt in records:
            rec = a_v2(e, cat, nome, ctx, cart or "linux/log", ptxt, None)
            rel = "%s/%s.json" % (cat, nome)
            if rel in scritti:
                print("Errore interno: due record per %s" % rel, file=sys.stderr)
                return 2
            ep.scrivi_json(os.path.join(out, cat, nome + ".json"), rec)
            scritti[rel] = rec
            indice.append({"id": rec["id"], "file": rel, "categoria": cat, "dipende_da": rec["dipende_da"], "execution_status": rec["execution_status"], "test_status": rec["test_status"], "requirement_status": rec["requirement_status"]})
        os.makedirs(os.path.join(out, "roadmap"), exist_ok=True)
        for c in ep.CATEGORIE:
            os.makedirs(os.path.join(out, c), exist_ok=True)
        ep.scrivi_json(os.path.join(out, ep.FILE_INDICE), {"schema": ep.SCHEMA_INDICE, "versione": versione, "id_sessione": id_sessione, "record": sorted(indice, key=lambda v: v["file"])})
        amb_prov = ambiente_v2({}, platform_testo, ctx, {})
        prov = {"schema": ep.SCHEMA_PROVENIENZA, "versione": versione, "hash_sorgente": hash_prov, "regola_hash": "hash di valutazione: verifica_pacchetto.hash_valutazione (definizione unica; vedi tools/manifest_sorgente.py)",
                "id_sessione": id_sessione, "generato_utc": adesso, "git_commit": git_commit, "git_commit_motivo": None if git_commit else git_motivo,
                "generatore": "tools/raccogli_evidenze.py", "baseline": os.path.basename(base), "ambiente": amb_prov,
                "pacchetto": {"nome": os.path.basename(val["--pacchetto"]), "sha256": ep.sha256_file(val["--pacchetto"])} if val["--pacchetto"] else None,
                "roadmap_sha256": ep.sha256_bytes(rm_raw), "limite_autenticita": LIMITE_AUTENTICITA,
                "host": dict(ctx.host, nota="sha256 di «nome host + machine-id»: baseline_g00.sh lo scrive in ambiente.txt, il collettore lo calcola dove gira. Due valori diversi = due macchine (EVD-001, REG-020 provati); uguali o assenti = la stessa macchina o nessuna prova: REQUIREMENT_UNKNOWN. Registrato, non autenticato (RR-17, RR-19).")}
        ep.scrivi_json(os.path.join(out, ep.FILE_PROVENIENZA), prov)
        uscite = [ep.FILE_GATE, "roadmap/roadmap_status.json"] + ["roadmap/gate_g%02d.json" % n for n in range(1, 12)]
        ep.scrivi_manifest(out, uscite)
        completa = True
    except ValueError as e:
        print("Rifiutato: %s" % e, file=sys.stderr)
        return 2
    except OSError as e:
        print("Raccolta interrotta: %s (nessuna raccolta scritta)" % (("%s: %s" % (e.filename, e.strerror)) if getattr(e, "filename", None) else (e.strerror or e)), file=sys.stderr)
        return 2
    finally:
        shutil.rmtree(tmp, ignore_errors=True)
        if not completa:
            shutil.rmtree(out, ignore_errors=True)
    try:
        if os.path.isdir(out_finale):
            os.rmdir(out_finale)   # it exists and is empty (checked at the start)
        os.rename(out, out_finale)
    except OSError as e:
        shutil.rmtree(out, ignore_errors=True)
        print("Non riesco a mettere la raccolta in %s: %s (nessuna raccolta scritta)" % (out_finale, e.strerror or e), file=sys.stderr)
        return 2
    out = out_finale
    r = ep.verifica_albero(out, versione)
    n_err = len(r["errori"]) + sum(len(v) for v in r["per_file"].values())
    print("Raccolta in %s: %d record, sessione %s, hash sorgente %s" % (out, len(indice), id_sessione, hash_prov or "ASSENTE"))
    for v in sorted(indice, key=lambda v: v["file"]):
        print("  %-48s %-9s %-13s %s" % (v["file"], v["execution_status"], v["test_status"], v["requirement_status"]))
    if n_err:
        print("L'ALBERO NON E' VALIDO (%d problemi):" % n_err)
        for e in r["errori"][:20]:
            print("  - " + e)
        for f, es_ in sorted(r["per_file"].items()):
            for e in es_[:5]:
                print("  - %s: %s" % (f, e))
        return 1
    print("Albero delle evidenze valido (struttura, manifest, indice, provenienza, record). Il verificatore (tools/verifica_roadmap.py) giudica il resto.")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
