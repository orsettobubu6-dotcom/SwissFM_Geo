# v0.4.43.1 (correction cycle 1, F-4) - the EVIDENCE of the stress run, built from the results of the profiles. A pure module (no network, no program): tools/stress_v04431.py calls it, and a test
# (tools/test_strumenti_v04432.py) calls it with invented results to prove the rules:
#   * a profile that is REQUIRED and was not run (not in --profili, out of the time budget, refused by the product) is a step NOT_RUN with the reason, and the OVERALL result is NOT_RUN: the evidence never says
#     PASS while a required profile is missing (the first version said PASS with the 10'000 profile NOT_RUN);
#   * the worst state wins: FAIL > NOT_RUN > PASS;
#   * every executed profile points to its LOG (a section of stress_log.txt, the exit code in stress_esiti.tsv, both with sha256, in the log folder), so that the verifier (tools/verifica_roadmap.py) can re-read it and
#     re-derive the counts and the status: the evidence is VALID for the verifier. As everywhere, this proves consistency with the logs, not that they are genuine;
#   * the platform is proved by a log section («piattaforma», the output of uname), not declared.
# THE 10'000 PROFILE: the product accepts at most 2'000 sensors in a configuration (--controlla refuses more): the profile of 10'000 points cannot run, whatever the machine. It stays REQUIRED by the stress plan
# and stays NOT_RUN with that reason, so the overall result of the stress evidence is NOT_RUN until the product limit is lifted (a decision of the owner) or the plan is changed by the owner. See docs/RAPPORTO_STRESS_TEST.md.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import datetime as dt
import os
import re
import platform
import secrets
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import derivazione_log as dl  # noqa: E402

PROFILI_RICHIESTI = [10, 100, 500, 1000, 2000, 10000]
LIMITE_PRODOTTO_SENSORI = 2000
FILE_LOG, FILE_ESITI = "stress_log.txt", "stress_esiti.tsv"


def peggiore(stati):
    for s in ("FAIL", "NOT_RUN", "PASS"):
        if s in stati:
            return s
    return "NOT_RUN"


def nome_passo(n):
    return "stress %d punti" % n


def righe_di(r):
    """The log lines of one profile: the checks as printed, then the total line the verifier counts."""
    righe = list(r.get("righe", []))
    ok = sum(1 for _, c in r.get("controlli", []) if c)
    ko = len(r.get("controlli", [])) - ok
    righe.append("TOTALE ok=%d FAIL=%d" % (ok, ko))
    return righe, ok, ko


def riga_piattaforma():
    """The platform line of the log, in the form `piattaforma_da_righe` recognises on every system (`uname -srm` on Linux/macOS, the `ver` form on Windows)."""
    if platform.system() == "Windows":
        return "Microsoft Windows [Version %s]" % platform.version()
    return "%s %s %s" % (platform.system(), platform.release(), platform.machine())


def nuovo_id_corsa():
    return "stress_%s_%s" % (dt.datetime.now().strftime("%Y%m%d_%H%M%S"), secrets.token_hex(3))


def scrivi_log(cartella, risultati, richiesti, id_corsa=None, hash_sorgente=None):
    """Writes the log folder: the platform section, then one section per profile (executed or not), NOT_RUN ones with exit code 2. Returns the references [log, esiti] of the FINAL files (the sha256 is of the
    complete files: it is computed after the last section)."""
    os.makedirs(cartella, exist_ok=True)
    ora = dt.datetime.now().strftime("%H:%M:%S")
    dl.scrivi_sezione(cartella, FILE_LOG, FILE_ESITI, dl.SEZIONE_PIATTAFORMA, [riga_piattaforma()], 0, 0, ora, id_corsa, hash_sorgente)
    for r in risultati:
        n = r["punti"]
        if "nonEseguito" in r:
            dl.scrivi_sezione(cartella, FILE_LOG, FILE_ESITI, nome_passo(n), ["NOT_RUN: " + r["nonEseguito"]], 2, 0, ora, id_corsa, hash_sorgente)
            continue
        righe, ok, ko = righe_di(r)
        dl.scrivi_sezione(cartella, FILE_LOG, FILE_ESITI, nome_passo(n), righe, 0 if ko == 0 and ok > 0 else 1, r.get("secondi_totali") or 0, ora, id_corsa, hash_sorgente)
    return dl.riferimenti(cartella, FILE_LOG, FILE_ESITI)


def completa(risultati, richiesti):
    """The results plus a NOT_RUN entry for every REQUIRED profile that is not among them."""
    visti = {r["punti"] for r in risultati}
    out = list(risultati)
    for n in richiesti:
        if n not in visti:
            out.append({"punti": n, "nonEseguito": "profilo richiesto dal piano di stress non eseguito in questa corsa (non incluso in --profili)"})
    return sorted(out, key=lambda r: r["punti"])


def versione_del_prodotto():
    """The software version of the tree this module sits in (VersionPrefix of the Collector project): never a literal that goes stale at the next release. ValueError if it cannot be read (nothing is invented)."""
    p = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "src", "SwissFm.Collector", "SwissFm.Collector.csproj")
    try:
        m = re.search(r"<VersionPrefix>([0-9.]+)</VersionPrefix>", open(p, encoding="utf-8").read())
    except OSError as e:
        raise ValueError("la versione del prodotto non si legge (%s): l'evidenza dello stress non puo' dichiararla" % e)
    if not m:
        raise ValueError("VersionPrefix assente in %s" % p)
    return m.group(1)


def costruisci(risultati, ambiente, hash_sorgente, cartella_log, comando, richiesti=None, fermato=None, data=None, id_corsa=None, versione=None):
    """Returns (evidence dict, overall state). cartella_log: where the logs are written (created here)."""
    richiesti = list(PROFILI_RICHIESTI if richiesti is None else richiesti)
    risultati = completa(risultati, richiesti)
    id_corsa = id_corsa or nuovo_id_corsa()   # correction 2 (G-2, G-3): every section of the log carries the run id and the source hash; the evidence says which run it is
    refs = scrivi_log(cartella_log, risultati, richiesti, id_corsa, hash_sorgente if isinstance(hash_sorgente, str) and len(hash_sorgente) == 64 else None)
    passi = []
    for r in risultati:
        nome = nome_passo(r["punti"])
        cmd = "python3 tools/stress_v04431.py <radice> <cartella> --profili %d" % r["punti"]
        if "nonEseguito" in r:
            passi.append({"nome": nome, "comando": cmd, "eseguito": False, "risultato": "NOT_RUN", "motivo": r["nonEseguito"], "richiesto": r["punti"] in richiesti})
            continue
        ok = sum(1 for _, c in r["controlli"] if c)
        ko = len(r["controlli"]) - ok
        esito = "PASS" if ko == 0 and ok > 0 else "FAIL"
        p = {"nome": nome, "comando": cmd, "eseguito": True, "risultato": esito, "codice_uscita": 0 if esito == "PASS" else "diverso_da_zero",
             "prove": {"totale": ok + ko, "passate": ok, "fallite": ko, "saltate": 0}, "secondi": r.get("secondi_totali"),
             "ultime_righe": ["riconciliazione: %s" % r.get("riconciliazione")], "misure": {k: v for k, v in r.items() if k not in ("controlli", "passi", "righe")}}
        p["log"] = refs   # the log of the step (a section of stress_log.txt): the verifier re-derives the counts and the status from it
        p["sezione"] = nome
        if esito == "FAIL":
            p["codice_uscita"] = 1   # the exit code written in stress_esiti.tsv
        passi.append(p)
    totale = peggiore([p["risultato"] for p in passi])
    mancanti = [p["nome"] for p in passi if p["risultato"] == "NOT_RUN" and p.get("richiesto")]
    amb = dict(ambiente)
    amb["prova_piattaforma"] = {"ruolo": "log", "file": FILE_LOG, "sha256": refs[0]["sha256"], "sezione": dl.SEZIONE_PIATTAFORMA}
    lim = ["NON qualifica la scalabilita' (gate G09): una macchina da %s core, broker di prova amqtt in Python, pubblicatori Python e programma sugli stessi core, nessuna soglia di accettazione." % ambiente.get("core_logici"),
           "I tempi di backup e ripristino sono quelli di archivi piccoli (decine di MB al massimo); l'archivio di molti GB non e' provato.",
           "Il profilo da 10'000 punti NON e' eseguibile: il prodotto accetta al massimo %d sensori per configurazione (limite di --controlla). Resta RICHIESTO dal piano e resta NOT_RUN con questo motivo: il risultato complessivo e' NOT_RUN finche' il limite del prodotto non cambia per decisione del proprietario o il piano non e' modificato dal proprietario. Il profilo da 2000 e' il massimo accettato dal prodotto." % LIMITE_PRODOTTO_SENSORI,
           "Questa evidenza e' COERENTE con i log a cui punta (stress_log.txt, stress_esiti.tsv, con sha256); non prova che i log siano autentici.",
           "Un profilo richiesto e non eseguito e' NOT_RUN con il motivo, e rende NOT_RUN il risultato complessivo: mai PASS." + ((" " + fermato) if fermato else "")]
    if mancanti:
        lim.append("Profili richiesti non eseguiti: %s." % ", ".join(mancanti))
    ev = {"schema": "swissfm-evidenza/1", "id": "stress_tests", "data": data or dt.datetime.now().astimezone().isoformat(timespec="seconds"), "versione": versione or versione_del_prodotto(), "ambiente": amb, "comando": comando,
          "hash_sorgente": hash_sorgente, "risultato": totale, "limitazioni": lim, "passi": passi, "controlli": [], "cartella_log": os.path.abspath(cartella_log), "id_corsa": id_corsa}
    return ev, totale
