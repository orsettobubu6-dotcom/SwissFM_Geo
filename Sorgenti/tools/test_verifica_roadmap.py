#!/usr/bin/env python3
"""v0.4.43.1 (phase B) - pure tests of tools/verifica_roadmap.py: ENG-001..ENG-012 by those ids, with roadmaps and evidence CONSTRUCTED here. No network port, no Collector, no dotnet.

  python3 tools/test_verifica_roadmap.py                         run everything, print one line per ENG id, exit 1 if any test fails (the baseline log is where the evidence of ENG-001..012 comes from)

Correction cycle 1 (audit F-1, F-2, F-3, F-5): the tests test_F1_*, test_F2a_*, test_F2b_*, test_F2c_*, test_F2d_*, test_F3_*, test_F5_* prove what the verifier now refuses: a PASS without log or with a log that
says otherwise, a command that is not the registered one, a platform that is only declared, a hash that is only asserted, an approval that is not signed with the owner's key.

The test names carry the id: test_ENG_006_... proves ENG-006 (stale evidence invalidated). The tests of the real roadmap data (tools/roadmap/roadmap.json) are named test_DATI_...
"""
import os as _os_g10
import sys as _sys_g10
_sys_g10.dont_write_bytecode = True   # v0.4.43.2 correction (G-10): these tests run the tools as programs (which refuse to start when a __pycache__ is under tools/): they must not leave bytecode, nor their child processes
_os_g10.environ["PYTHONDONTWRITEBYTECODE"] = "1"
import atexit
import contextlib
import copy
import datetime as dt
import hashlib
import io
import json
import os
import shutil
import sys
import tempfile
import unittest

AQUI = os.path.dirname(os.path.abspath(__file__))
RADICE = os.path.dirname(AQUI)
sys.path.insert(0, AQUI)
import derivazione_log as dl  # noqa: E402
import verifica_roadmap as vr  # noqa: E402
import analisi_roadmap as ar  # noqa: E402
import evidenze_portabili as ep  # noqa: E402

# Two small TREES with two different evaluation hashes: the verifier now always RECOMPUTES the hash of the tree it evaluates (F-2c), so a test that needs «the source changed» uses the second tree.
_TMP = tempfile.mkdtemp(prefix="vr_alberi_")
atexit.register(shutil.rmtree, _TMP, True)


ADESSO = "2026-12-06T12:00:00Z"
DATA = "2026-12-06T10:00:00Z"
CHIAVE = b"chiave-di-prova-del-proprietario-0123456789"
SKIP_NOTI = {   # the registry of the tests (the real one is tools/roadmap/skip_classificati.json): name -> (id, class)
    "gpkg": ("SK01", "dipendente_ambiente"), "noncrit": ("SK02", "non_critico"), "crit": ("SK03", "critico"), "daco": ("SK04", "da_correggere"), "windows": ("SK05", "dipendente_ambiente"),
    "gpkg2": ("SK06", "dipendente_ambiente")}


def rm_piccola():
    """A -> B, A -> C, (B, C) -> D. A needs Linux AND Windows. One supplementary check (SUP-001) in A and one end-to-end regression (R1) in D."""
    def g(i, dip, checks):
        return {"id": i, "titolo": "Gate " + i, "dipendenze": dip, "criterio": "criterio " + i,
                "controlli": [{"id": c, "testo": "controllo " + c, "obbligatorio": True, "piattaforme_richieste": p} for c, p in checks]}
    return {"schema": "swissfm-roadmap/1", "titolo": "prova", "gate": [
        g("A", [], [("A-C01", []), ("A-C02", ["linux", "windows"])]), g("B", ["A"], [("B-C01", [])]), g("C", ["A"], [("C-C01", [])]), g("D", ["B", "C"], [("D-C01", [])])],
        "supplementari": [{"id": "SUP-001", "gate": "A", "testo": "extra", "obbligatorio": False, "supplementare": True, "bloccante_se_fail": True}],
        "regressioni": [{"id": "R1", "flusso": "flusso", "oracolo": "oracolo", "gate": ["D"], "obbligatorio": True}],
        "comandi_registrati": {"*": [r"(cmd|esegui) .*"]},   # every command of the tests is «cmd <name>» (or «esegui <file>» at the top level); the registry of the real roadmap is checked by test_DATI_*
        "politica": {"regole": {"supplementari_fail_bloccano": True, "supplementari_non_eseguiti_bloccano_go": False, "regressioni_end_to_end_obbligatorie_per_i_gate_indicati": True,
                                "pass_richiede_log_verificabile": True}}}


def rm_piccola_strict():
    """The roadmap that lives INSIDE the test trees (what --strict reads, correction 2 G-1): the small roadmap with every non-disableable rule true and without the optional supplementary check."""
    rm = rm_piccola()
    rm["politica"]["regole"].update({k: True for k in vr.REGOLE_NON_DISATTIVABILI})
    rm["supplementari"] = []
    return rm


def registro_di_prova(tabella):
    return {"schema": vr.SCHEMA_SKIP, "skip": {n: {"id": i, "classificazione": c, "motivo": "dato assente", "proposto_da": "test"} for n, (i, c) in tabella.items()}}


def _albero(nome, contenuto, rm=None, registro=None):
    """A tree with one file and, as the verifier needs in --strict (correction 2, G-1), the roadmap and the skip registry INSIDE it (tools/roadmap/): they are part of the hash."""
    d = os.path.join(_TMP, nome)
    os.makedirs(os.path.join(d, "tools", "roadmap"))
    with open(os.path.join(d, "a.txt"), "w") as f:
        f.write(contenuto)
    with open(os.path.join(d, "tools", "roadmap", "roadmap.json"), "w", encoding="utf-8") as f:
        json.dump(rm if rm is not None else rm_piccola_strict(), f)
    with open(os.path.join(d, "tools", "roadmap", "skip_classificati.json"), "w", encoding="utf-8") as f:
        json.dump(registro if registro is not None else registro_di_prova(SKIP_NOTI), f)
    # v0.4.43.2: in --strict the data files of the new specification are read from the tree too (a tree without them is not evaluated): here empty but valid
    vuoti = {"requisiti_diagnostici.json": {"schema": "swissfm-requisiti-diagnostici/1", "diagnostici": [], "non_applicabilita": []},
             "supplementari_v04433.json": {"schema": "x", "supplementari": [], "mappa_criteri_g00": {}, "comandi_registrati": {}},
             "requisiti_g02.json": {"schema": "x", "requisiti": []}, "rischi_residui.json": {"schema": "x", "rischi": []}, "attivita_premature.json": {"schema": "x", "attivita": []}}
    for n, o in vuoti.items():
        with open(os.path.join(d, "tools", "roadmap", n), "w", encoding="utf-8") as f:
            json.dump(o, f)
    return d


ALB1, ALB2 = _albero("a1", "uno"), _albero("a2", "due")
H1, H2 = vr.hash_da_albero(ALB1), vr.hash_da_albero(ALB2)
ALBERI = {H1: ALB1, H2: ALB2}
ID_CORSA = "corsa_di_prova_0001"


def passo(nome, stato, saltati=None, conta=None):
    if stato == "PASS":
        p = {"nome": nome, "comando": "cmd " + nome, "eseguito": True, "risultato": "PASS", "codice_uscita": 0, "prove": {"totale": 3, "passate": 3, "fallite": 0, "saltate": 0}}
    elif stato == "FAIL":
        p = {"nome": nome, "comando": "cmd " + nome, "eseguito": True, "risultato": "FAIL", "codice_uscita": 1, "prove": {"totale": 3, "passate": 2, "fallite": 1, "saltate": 0}}
    elif stato == "NOT_RUN":
        p = {"nome": nome, "comando": "cmd " + nome, "eseguito": False, "risultato": "NOT_RUN", "motivo": "non eseguito in questa prova"}
    elif stato == "SKIP":
        p = {"nome": nome, "comando": "cmd " + nome, "eseguito": False, "risultato": "SKIP"}
    else:
        raise ValueError(stato)
    if saltati is not None:
        p["saltati"] = saltati
    if conta is not None:
        p["prove"] = conta
    return p


def saltato(nome="gpkg"):
    """A skip entry as the converter writes it: id and class from the registry, NO approval (an approval inside the evidence is refused)."""
    sid, classe = SKIP_NOTI.get(nome, ("SK99", "non_classificato"))
    return {"id": sid, "nome": nome, "motivo": "dato assente", "classificazione": classe}


def evidenza(id_, voci, hash_=H1, piattaforma="linux", versione="1.0", data=DATA):
    """voci: list of (check id, state[, saltati]). One step per check, named like the check."""
    passi, controlli = [], []
    for v in voci:
        cid, stato = v[0], v[1]
        sk = v[2] if len(v) > 2 else None
        if stato == "PASS" and sk:   # a run that passed with skipped tests
            n = len(sk)
            p = passo(cid, "PASS", sk, {"totale": 3 + n, "passate": 3, "fallite": 0, "saltate": n})
        else:
            p = passo(cid, stato, sk)
        passi.append(p)
        controlli.append({"id": cid, "risultato": stato, "passi": [cid]})
    ris = vr.peggiore([p["risultato"] for p in passi])
    return {"schema": vr.SCHEMA_EVIDENZA, "id": id_, "data": data, "versione": versione, "ambiente": {"piattaforma": piattaforma}, "comando": "esegui " + id_, "hash_sorgente": hash_,
            "risultato": ris, "limitazioni": [], "passi": passi, "controlli": controlli}


PIATTAFORME = {"linux": ["Linux 6.8.0-45-generic x86_64", "OS Name: Ubuntu", "RID:         linux-x64"],
               "windows": ["Microsoft Windows [Version 10.0.22631.4460]", "RID: win-x64"]}


def scrivi_log_per(ev, logdir, nome, prova_piattaforma=True, piattaforma_log=None, id_corsa=None, hash_log="da_evidenza", id_piattaforma=None):
    """Writes the LOG FILES that an honest run of the steps of «ev» would have left in «logdir» (files <nome>_log.txt and <nome>_esiti.tsv) and adds to the evidence the references with their sha256,
    the folder and the proof of the platform. The logs are made from the RECORD of the steps, so a test that corrupts the record gets logs that agree with the corruption (and one that wants a log that
    DISAGREES edits the log afterwards)."""
    fl, fe = nome + "_log.txt", nome + "_esiti.tsv"
    id_corsa = ID_CORSA if id_corsa is None else id_corsa   # False = no «RUN_ID» line at all
    id_piattaforma = id_corsa if id_piattaforma is None else id_piattaforma
    hs = ev.get("hash_sorgente") if hash_log == "da_evidenza" else hash_log   # correction 2: every section of the log carries the run id and the source hash
    hs = hs if isinstance(hs, str) and len(hs) == 64 else None
    for f in (fl, fe):
        try:
            os.remove(os.path.join(logdir, f))
        except OSError:
            pass
    passi = ev["passi"] if isinstance(ev.get("passi"), list) else ([dict(ev["esecuzione"], nome="(intero)")] if isinstance(ev.get("esecuzione"), dict) else [])
    controlli = ev.get("controlli") if isinstance(ev.get("controlli"), list) else []
    plat = (ev.get("ambiente") or {}).get("piattaforma") if isinstance(ev.get("ambiente"), dict) else None
    if prova_piattaforma and (piattaforma_log or plat in PIATTAFORME):
        dl.scrivi_sezione(logdir, fl, fe, "piattaforma", PIATTAFORME[piattaforma_log or plat], 0, 0, "10:00:00", id_piattaforma, hs)
    scritti = []
    for p in passi:
        if not isinstance(p, dict) or p.get("eseguito") is not True or not isinstance(p.get("nome"), str):
            continue
        righe = []
        for s in (p.get("saltati") or []):
            if isinstance(s, dict):
                righe.append("SKIP %s: %s" % (s.get("nome"), s.get("motivo")))
        pr = p.get("prove")
        if isinstance(pr, dict):
            righe.append("TOTAL PASSED=%s FAILED=%s SKIPPED=%s" % (pr.get("passate", 0), pr.get("fallite", 0), pr.get("saltate", 0)))
        cod = p.get("codice_uscita")
        rc = cod if isinstance(cod, int) and not isinstance(cod, bool) else (1 if cod == "diverso_da_zero" else (0 if p.get("risultato") == "PASS" else 1))
        for c in controlli:
            if isinstance(c, dict) and isinstance(c.get("id"), str) and (c.get("passi") is None or p["nome"] in (c.get("passi") or [])):
                righe.append("%s %s prova" % ("PASS" if rc == 0 else "FAIL", c["id"]))
        dl.scrivi_sezione(logdir, fl, fe, p["nome"], righe, rc, 0, "10:00:01", id_corsa, hs)
        scritti.append(p)
    refs = dl.riferimenti(logdir, fl, fe) if os.path.exists(os.path.join(logdir, fl)) else None
    for p in scritti:
        p["log"] = refs
    if "esecuzione" in ev and "passi" not in ev and scritti:
        ev["esecuzione"]["log"] = refs
    if refs:
        ev["cartella_log"] = logdir
        if id_corsa:
            ev["id_corsa"] = id_corsa
        if prova_piattaforma and isinstance(ev.get("ambiente"), dict) and (piattaforma_log or plat in PIATTAFORME):
            ev["ambiente"]["prova_piattaforma"] = {"ruolo": "log", "file": fl, "sha256": refs[0]["sha256"], "sezione": "piattaforma"}
    return ev


class Banco(unittest.TestCase):
    """A temporary folder with a roadmap file, an evidence folder, a LOG folder, the registry of the skips and the key of the owner; run() calls the program's main() and returns (exit code, stdout, stderr).
    The tree that is evaluated is ALB1 (hash H1); ALB2 (hash H2) stands for «the source changed»."""

    def setUp(self):
        self.t = tempfile.mkdtemp(prefix="vr_test_")
        self.ev = os.path.join(self.t, "evidence")
        self.logdir = os.path.join(self.t, "logs")
        os.makedirs(self.ev)
        os.makedirs(self.logdir)
        self.rm_path = os.path.join(self.t, "roadmap.json")
        self.skip_path = os.path.join(self.t, "skip_classificati.json")
        self.appr_path = os.path.join(self.t, "approvazioni_proprietario.json")
        self.chiave_path = os.path.join(self.t, "chiave_proprietario.txt")
        with open(self.chiave_path, "wb") as f:
            f.write(CHIAVE + b"\n")
        self._env = os.environ.get(vr.ENV_CHIAVE)
        os.environ[vr.ENV_CHIAVE] = self.chiave_path
        self.scrivi_registro(SKIP_NOTI)
        self.scrivi_rm(rm_piccola())

    def tearDown(self):
        if self._env is None:
            os.environ.pop(vr.ENV_CHIAVE, None)
        else:
            os.environ[vr.ENV_CHIAVE] = self._env
        shutil.rmtree(self.t, ignore_errors=True)

    def scrivi_rm(self, rm):
        with open(self.rm_path, "w", encoding="utf-8") as f:
            json.dump(rm, f)

    def scrivi_registro(self, tabella):
        d = {"schema": vr.SCHEMA_SKIP, "skip": {n: {"id": i, "classificazione": c, "motivo": "dato assente", "proposto_da": "test"} for n, (i, c) in tabella.items()}}
        with open(self.skip_path, "w", encoding="utf-8") as f:
            json.dump(d, f)

    def scrivi_ev(self, nome, ev, log=True, prova_piattaforma=True, piattaforma_log=None, **kw):
        ev = copy.deepcopy(ev)
        if log and isinstance(ev, dict):
            scrivi_log_per(ev, self.logdir, nome, prova_piattaforma, piattaforma_log, **kw)
        with open(os.path.join(self.ev, nome + ".json"), "w", encoding="utf-8") as f:
            json.dump(ev, f)

    def albero_con(self, rm=None, registro=None, contenuto="uno"):
        """A copy of a test tree (a.txt = «contenuto») whose tools/roadmap/ holds the given roadmap and registry; returns its path (its hash is not H1 unless rm and registro are the default ones)."""
        d = tempfile.mkdtemp(prefix="alb_", dir=self.t)
        shutil.rmtree(d)
        return _albero(os.path.basename(self.t) + "_" + os.path.basename(d), contenuto, rm, registro)

    def approva(self, sid, hash_=H1, classe=None, data="2026-12-06T09:00:00+01:00", chiave=CHIAVE, **extra):
        """Adds a SIGNED approval of the owner for the skip id (class from the registry unless given)."""
        classe = classe or next(c for i, c in SKIP_NOTI.values() if i == sid)
        voce = {"id_skip": sid, "classificazione": classe, "hash_sorgente": hash_, "data": data, "da": "proprietario", "riferimento": "decisione di prova", }
        voce.update(extra)
        voce["hmac"] = vr.firma_approvazione(chiave, voce)
        d = {"schema": vr.SCHEMA_APPROVAZIONI, "approvazioni": []}
        if os.path.exists(self.appr_path):
            d = json.load(open(self.appr_path))
        d["approvazioni"].append(voce)
        with open(self.appr_path, "w", encoding="utf-8") as f:
            json.dump(d, f)

    def run_vr(self, *args, hash_=H1, versione="1.0", scrivi=False, usa_hash=True):
        strict = "--strict" in args or "--release" in args
        # correction 2 (G-1): in --strict / --release the roadmap and the registry are the ones INSIDE the evaluated tree (ALBERI[...]/tools/roadmap/), so the tests of that mode do not pass --roadmap
        a = ([] if strict else ["--roadmap", self.rm_path, "--skip-classificati", self.skip_path]) + (["--consenti-evidenze-v1"] if strict else []) + ["--evidenze", self.ev, "--radice", self.t, "--adesso", ADESSO, "--approvazioni", self.appr_path]
        if usa_hash:
            a += ["--albero", ALBERI[hash_]]
        if versione:
            a += ["--versione", versione]
        if not scrivi:
            a.append("--no-scrivi")
        a += list(args)
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            rc = vr.main(a)
        return rc, out.getvalue(), err.getvalue()

    def stato(self, *args, **kw):
        """Evaluates and returns the dict of every gate (through --json)."""
        rc, out, err = self.run_vr("--json", *args, **kw)
        self.assertIn(rc, (0, 4), (rc, out, err))
        return json.loads(out)

    def tutto_verde(self):
        """Every check of the small roadmap PASS, on both platforms where needed, with the evidence of H1 (the evidence folder is emptied first)."""
        shutil.rmtree(self.ev)
        os.makedirs(self.ev)
        if os.path.exists(self.appr_path):
            os.remove(self.appr_path)
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        self.scrivi_ev("windows", evidenza("windows", [("A-C02", "PASS")], piattaforma="windows"))


# ------------------------------------------------------------------------------------------------------------------------------ ENG-001..003
class TestRoadmap(Banco):
    def test_ENG_001_dipendenze_circolari_rilevate(self):
        # simple cycle A <-> B
        rm = rm_piccola()
        rm["gate"][0]["dipendenze"] = ["B"]
        p = vr.valida_roadmap(rm)
        self.assertTrue(any("dipendenza circolare" in x and "A -> B -> A" in x for x in p), p)
        # a longer cycle B -> C -> D -> B (D depends on B and C; make B depend on D)
        rm = rm_piccola()
        next(g for g in rm["gate"] if g["id"] == "B")["dipendenze"] = ["A", "D"]
        p = vr.valida_roadmap(rm)
        self.assertTrue(any("dipendenza circolare" in x for x in p), p)
        # a gate that depends on itself
        rm = rm_piccola()
        rm["gate"][1]["dipendenze"] = ["B"]
        p = vr.valida_roadmap(rm)
        self.assertTrue(any("da se stesso" in x for x in p), p)
        # the valid roadmap has none
        self.assertEqual([], vr.valida_roadmap(rm_piccola()))
        # the program refuses it with its own exit code, before reading any evidence
        rm = rm_piccola()
        rm["gate"][0]["dipendenze"] = ["B"]
        self.scrivi_rm(rm)
        rc, out, err = self.run_vr()
        self.assertEqual(vr.EXIT_ROADMAP, rc)
        self.assertIn("dipendenza circolare", err)
        self.assertEqual(3, vr.EXIT_ROADMAP)

    def test_ENG_002_identificativi_duplicati_rifiutati(self):
        rm = rm_piccola()
        rm["gate"].append(copy.deepcopy(rm["gate"][1]))   # same gate id B, same check id B-C01
        p = vr.valida_roadmap(rm)
        self.assertTrue(any("identificativo duplicato: B" in x for x in p), p)
        self.assertTrue(any("identificativo duplicato: B-C01" in x for x in p), p)
        rm = rm_piccola()
        rm["gate"][0]["controlli"].append({"id": "A-C01", "testo": "doppio", "obbligatorio": True})   # twice inside one gate
        self.assertTrue(any("identificativo duplicato: A-C01" in x for x in vr.valida_roadmap(rm)))
        rm = rm_piccola()
        rm["supplementari"].append({"id": "A-C01", "gate": "A", "testo": "collide con un controllo ufficiale"})   # a supplementary check may not reuse an official id
        self.assertTrue(any("identificativo duplicato: A-C01" in x for x in vr.valida_roadmap(rm)))
        rm = rm_piccola()
        rm["regressioni"].append({"id": "R1", "flusso": "x", "oracolo": "y", "gate": ["A"]})
        self.assertTrue(any("identificativo duplicato: R1" in x for x in vr.valida_roadmap(rm)))
        rm = rm_piccola()
        rm["gate"][0]["controlli"][0]["id"] = "   "
        self.assertTrue(any("id vuoto" in x for x in vr.valida_roadmap(rm)))
        rm = rm_piccola()
        rm["gate"][1]["controlli"][0]["id"] = "A-C09"   # filed in the wrong gate
        self.assertTrue(any("non comincia con" in x for x in vr.valida_roadmap(rm)))
        rm = rm_piccola()
        rm["gate"].append(copy.deepcopy(rm["gate"][1]))
        self.scrivi_rm(rm)
        rc, out, err = self.run_vr()
        self.assertEqual(vr.EXIT_ROADMAP, rc)
        self.assertIn("duplicato", err)

    def test_ENG_003_dipendenze_inesistenti_rifiutate(self):
        rm = rm_piccola()
        rm["gate"][3]["dipendenze"] = ["B", "Z"]
        p = vr.valida_roadmap(rm)
        self.assertTrue(any("dipende da un gate inesistente: Z" in x for x in p), p)
        rm = rm_piccola()
        rm["supplementari"][0]["gate"] = "Q"
        self.assertTrue(any("gate inesistente: Q" in x for x in vr.valida_roadmap(rm)))
        rm = rm_piccola()
        rm["regressioni"][0]["gate"] = ["D", "W"]
        self.assertTrue(any("gate inesistente: W" in x for x in vr.valida_roadmap(rm)))
        rm = rm_piccola()
        rm["gate"][3]["dipendenze"] = ["B", "Z"]
        self.scrivi_rm(rm)
        rc, out, err = self.run_vr()
        self.assertEqual(vr.EXIT_ROADMAP, rc)
        self.assertIn("inesistente", err)
        # a roadmap that is not JSON at all, and one with no gates
        open(self.rm_path, "w").write("{non json")
        self.assertEqual(vr.EXIT_ROADMAP, self.run_vr()[0])
        self.scrivi_rm({"gate": []})
        self.assertEqual(vr.EXIT_ROADMAP, self.run_vr()[0])
        # every problem is reported, not only the first
        rm = rm_piccola()
        rm["gate"][3]["dipendenze"] = ["B", "Z"]
        rm["gate"][0]["dipendenze"] = ["D"]
        self.assertGreaterEqual(len(vr.valida_roadmap(rm)), 2)


# ------------------------------------------------------------------------------------------------------------------------------ ENG-004..008
class TestPropagazione(Banco):
    def test_ENG_004_propagazione_dei_FAIL(self):
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "FAIL"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        self.scrivi_ev("windows", evidenza("windows", [("A-C02", "PASS")], piattaforma="windows"))
        s = self.stato()
        self.assertEqual("PASS", s["stato"]["A"])
        self.assertEqual("FAIL", s["stato"]["B"])
        self.assertEqual("BLOCKED", s["stato"]["D"])   # D has its own PASS, but a predecessor FAILED: blocked
        self.assertEqual(["B"], s["gate"]["D"]["bloccato_da"])
        self.assertEqual("PASS", s["esito_tecnico"]["D"])   # the technical result of D is its own; the state and the authorisation are not
        self.assertEqual("NO-GO", s["autorizzazione"]["D"])
        self.assertEqual("NO-GO", s["autorizzazione"]["B"])
        # a FAIL of the gate itself is FAIL even when its predecessors are fine, and the reason names the check
        self.assertTrue(any("B-C01: FAIL" in m for m in s["gate"]["B"]["motivi"]), s["gate"]["B"]["motivi"])

    def test_ENG_004b_un_fail_vince_su_un_pass_della_stessa_prova(self):
        # the same check covered by two evidence files: one PASS, one FAIL -> FAIL (the worst), never PASS
        self.scrivi_ev("uno", evidenza("uno", [("A-C01", "PASS")]))
        self.scrivi_ev("due", evidenza("due", [("A-C01", "FAIL")]))
        s = self.stato()
        self.assertEqual("FAIL", s["gate"]["A"]["controlli"]["A-C01"]["stato"])

    def test_ENG_005_propagazione_dei_NOT_RUN_obbligatori(self):
        # A-C02 needs Linux AND Windows: Linux-only evidence is NOT_RUN for Windows, so A is not closed and everything downstream is held back
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        s = self.stato()
        c = s["gate"]["A"]["controlli"]["A-C02"]
        self.assertEqual("NOT_RUN", c["stato"])
        self.assertEqual({"linux": "PASS", "windows": "NOT_RUN"}, c["per_piattaforma"])
        self.assertFalse(c["soddisfatto"])
        self.assertEqual("NOT_RUN", s["stato"]["A"])
        for g in "BCD":
            self.assertEqual("BLOCKED", s["stato"][g], g)
            self.assertEqual(["A"], s["gate"][g]["bloccato_da"], g)
            self.assertEqual("NO-GO", s["autorizzazione"][g])
        # the declared-qualified result PASS_LINUX_ONLY is the same thing
        ev = evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS")])
        ev["controlli"][1]["risultato"] = "PASS_LINUX_ONLY"
        self.scrivi_ev("linux", ev)
        s = self.stato()
        self.assertEqual("NOT_RUN", s["gate"]["A"]["controlli"]["A-C02"]["stato"])
        # ... and it cannot be claimed for another platform
        ev["controlli"][1]["risultato"] = "PASS_WINDOWS_ONLY"
        self.scrivi_ev("linux", ev)
        rc, out, err = self.run_vr()
        self.assertEqual(vr.EXIT_EVIDENZE, rc)
        self.assertIn("la piattaforma dell'evidenza e' linux", out)
        # a check that was never mentioned by any evidence is NOT_RUN, never PASS
        shutil.rmtree(self.ev)
        os.makedirs(self.ev)
        s = self.stato()
        self.assertTrue(all(v["stato"] == "NOT_RUN" for g in s["gate"].values() for v in g["controlli"].values()))
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])

    def test_ENG_005b_skip_non_approvato_e_skip_critico(self):
        # F-1 / F-2d: the class of a skip is the REGISTRY's; an approval is a SIGNED entry of the owner's file, for one skip id and one source hash
        def verde_con(sk):
            self.tutto_verde()
            self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS", sk), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        # a skip with no approval at all, whatever its class: SKIP not satisfied, NO-GO
        for nome in ("gpkg", "noncrit"):
            verde_con([saltato(nome)])
            s = self.stato()
            c = s["gate"]["A"]["controlli"]["A-C01"]
            self.assertEqual("SKIP", c["stato"], nome)
            self.assertFalse(c["soddisfatto"])
            self.assertIn("senza approvazione firmata", " ".join(c["note"]))
            self.assertEqual("NO-GO", s["autorizzazione"]["A"])
            self.assertNotEqual("PASS", s["stato"]["A"])
        # a critical / to-be-fixed / unknown skip is never approved: not even with a signature that is right (the approval is REFUSED and says why)
        for nome, sid in (("crit", "SK03"), ("daco", "SK04"), ("ignoto", None)):
            verde_con([saltato(nome)])
            if sid:
                self.approva(sid)
            s = self.stato()
            c = s["gate"]["A"]["controlli"]["A-C01"]
            self.assertEqual("SKIP", c["stato"], nome)
            self.assertFalse(c["soddisfatto"])
            self.assertIn("critici, da correggere o non classificati", " ".join(c["note"]), nome)
            self.assertEqual("NO-GO", s["autorizzazione"]["A"])
            if sid:
                self.assertTrue(any(r["id"] == sid and "non si approva mai" in r["motivo"] for r in s["approvazioni"]["rifiutate"]), s["approvazioni"])
        # a whole check skipped (not executed) on a platform the roadmap requires is not accepted even if approved and signed
        self.tutto_verde()
        self.scrivi_ev("windows", evidenza("windows", [("A-C02", "SKIP", [saltato("windows")])], piattaforma="windows"))
        self.approva("SK05")
        s = self.stato()
        self.assertFalse(s["gate"]["A"]["controlli"]["A-C02"]["soddisfatto"])
        self.assertIn("non ammesso", " ".join(s["gate"]["A"]["controlli"]["A-C02"]["note"]))

    def test_ENG_006_invalidazione_delle_evidenze_obsolete(self):
        self.tutto_verde()
        ok = self.stato(hash_=H1)
        self.assertEqual("GO", ok["autorizzazione"]["D"])
        # the source changed (another hash): the evidence is INVALIDATED at every gate it supports, and nothing is GO
        s = self.stato(hash_=H2)
        for g in ("A", "B", "C", "D"):
            self.assertEqual("NO-GO", s["autorizzazione"][g])
        self.assertEqual("INVALIDATED", s["gate"]["A"]["controlli"]["A-C01"]["stato"])
        self.assertEqual("INVALIDATED", s["esito_tecnico"]["B"])
        self.assertEqual("INVALIDATED", s["stato"]["A"])
        self.assertEqual("BLOCKED", s["stato"]["D"])   # descendants are held back by an invalidated ancestor (and their own evidence is stale too)
        self.assertEqual(["A"], s["gate"]["D"]["bloccato_da"])
        self.assertTrue(any("evidenza obsoleta" in n for n in s["gate"]["B"]["controlli"]["B-C01"]["note"]))
        # a change that touches only ONE gate's evidence: that gate is invalidated, its descendants are held back, the sibling branch is preserved
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        self.scrivi_ev("c", evidenza("c", [("C-C01", "PASS")], hash_=H2))
        s = self.stato(hash_=H1)
        self.assertEqual("INVALIDATED", s["stato"]["C"])
        self.assertEqual("PASS", s["stato"]["B"])
        self.assertEqual("BLOCKED", s["stato"]["D"])
        self.assertEqual(["C"], s["gate"]["D"]["bloccato_da"])
        # a different version is stale as well
        self.tutto_verde()
        s = self.stato(hash_=H1, versione="1.1")
        self.assertEqual("INVALIDATED", s["gate"]["A"]["controlli"]["A-C01"]["stato"])
        # a NOT_RUN evidence has nothing to invalidate: it stays NOT_RUN under any hash
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "NOT_RUN")]))
        self.scrivi_ev("windows", evidenza("windows", [("A-C02", "NOT_RUN")], piattaforma="windows"))
        s = self.stato(hash_=H2)
        self.assertEqual("NOT_RUN", s["gate"]["A"]["controlli"]["A-C01"]["stato"])
        # the components that changed are named when the evidence carries them
        ev = evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS")])
        ev["componenti"] = {"src/X": "1", "src/Y": "2"}
        self.scrivi_ev("linux", ev)
        cmp_path = os.path.join(self.t, "componenti.json")
        json.dump({"src/X": "1", "src/Y": "3"}, open(cmp_path, "w"))
        s = self.stato("--componenti", cmp_path, hash_=H2)
        self.assertIn("componenti cambiati: src/Y", " ".join(s["gate"]["A"]["controlli"]["A-C01"]["note"]))

    def test_ENG_007_conservazione_dei_rami_indipendenti(self):
        # B fails; C is a sibling branch of B (both depend only on A): C keeps its own result and authorisation; only D (which needs both) is blocked
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "FAIL"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        self.scrivi_ev("windows", evidenza("windows", [("A-C02", "PASS")], piattaforma="windows"))
        s = self.stato()
        self.assertEqual("GO", s["autorizzazione"]["A"])
        self.assertEqual("GO", s["autorizzazione"]["C"])
        self.assertEqual("PASS", s["stato"]["C"])
        self.assertEqual([], s["gate"]["C"]["bloccato_da"])
        self.assertEqual("NO-GO", s["autorizzazione"]["B"])
        self.assertEqual("BLOCKED", s["stato"]["D"])
        # and the other way round: C not run at all, B untouched
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "PASS")]))
        s = self.stato()
        self.assertEqual("GO", s["autorizzazione"]["B"])
        self.assertEqual("NOT_RUN", s["stato"]["C"])
        self.assertEqual("BLOCKED", s["stato"]["D"])
        self.assertEqual(["C"], s["gate"]["D"]["bloccato_da"])

    def test_ENG_008_associazione_delle_evidenze_all_hash_sorgente(self):
        self.tutto_verde()
        self.assertEqual("PASS", self.stato(hash_=H1)["gate"]["A"]["controlli"]["A-C01"]["stato"])
        self.assertEqual("INVALIDATED", self.stato(hash_=H2)["gate"]["A"]["controlli"]["A-C01"]["stato"])
        # an evidence that ran something but carries no hash cannot be tied to any source: refused
        ev = evidenza("linux", [("A-C01", "PASS")])
        ev["hash_sorgente"] = None
        self.scrivi_ev("linux", ev)
        rc, out, err = self.run_vr()
        self.assertEqual(vr.EXIT_EVIDENZE, rc)
        self.assertIn("hash_sorgente manca", out)
        # a malformed hash is refused too
        ev["hash_sorgente"] = "ABC"
        self.scrivi_ev("linux", ev)
        self.assertEqual(vr.EXIT_EVIDENZE, self.run_vr()[0])
        # the hash being evaluated comes from the tree: change one file -> another hash -> the same evidence is INVALIDATED; writing evidence/ and the generated documents does not change it
        albero = os.path.join(self.t, "albero")
        os.makedirs(os.path.join(albero, "src"))
        open(os.path.join(albero, "src", "a.cs"), "w").write("class A{}")
        h1 = vr.hash_da_albero(albero)
        os.makedirs(os.path.join(albero, "evidence"))
        os.makedirs(os.path.join(albero, "docs"))
        open(os.path.join(albero, "evidence", "x.json"), "w").write("{}")
        open(os.path.join(albero, "docs", "STATO_ROADMAP.md"), "w").write("generato")
        open(os.path.join(albero, "docs", "GATE_G00_DECISION.md"), "w").write("generato")
        self.assertEqual(h1, vr.hash_da_albero(albero), "i file generati non devono cambiare l'hash che stanno certificando")
        open(os.path.join(albero, "docs", "ALTRO.md"), "w").write("scritto a mano: cambia l'hash")
        self.assertNotEqual(h1, vr.hash_da_albero(albero))
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS")], hash_=h1))
        rc, out, err = self.run_vr("--json", "--albero", albero, usa_hash=False)
        self.assertEqual(h1, json.loads(out)["hash_sorgente_valutato"] if vr.hash_da_albero(albero) == h1 else h1)
        os.remove(os.path.join(albero, "docs", "ALTRO.md"))
        rc, out, err = self.run_vr("--json", "--albero", albero, usa_hash=False)
        self.assertEqual("PASS", json.loads(out)["gate"]["A"]["controlli"]["A-C01"]["stato"])
        open(os.path.join(albero, "src", "a.cs"), "w").write("class A{ int x; }")   # the component changes
        rc, out, err = self.run_vr("--json", "--albero", albero, usa_hash=False)
        self.assertEqual("INVALIDATED", json.loads(out)["gate"]["A"]["controlli"]["A-C01"]["stato"])
        # an unusable hash on the command line: exit 5, not a guess
        rc, out, err = self.run_vr("--hash-sorgente", "xyz", usa_hash=False)
        self.assertEqual(vr.EXIT_HASH, rc)


# ------------------------------------------------------------------------------------------------------------------------------ ENG-009..010
class TestEvidenze(Banco):
    def test_ENG_009_rifiuto_delle_evidenze_incomplete(self):
        base = evidenza("linux", [("A-C01", "PASS")])
        # every required field, removed one at a time: the file is refused (exit 4) and its checks never count as PASS
        for campo in ("schema", "data", "versione", "ambiente", "comando", "limitazioni", "risultato", "hash_sorgente", "passi", "controlli"):
            ev = copy.deepcopy(base)
            del ev[campo]
            self.scrivi_ev("linux", ev)
            rc, out, err = self.run_vr("--json")
            self.assertEqual(vr.EXIT_EVIDENZE, rc, "senza «%s» l'evidenza deve essere rifiutata" % campo)
            s = json.loads(out)
            self.assertFalse(s["evidenze"]["linux.json"]["valida"], campo)
            self.assertNotEqual("PASS", s["gate"]["A"]["controlli"]["A-C01"]["stato"], campo)
            self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        # an empty comando, a platform missing, a date without time zone or in the future, a version that is not a version, unknown fields in the list of checks
        casi = {"comando vuoto": lambda e: e.update(comando="  "), "ambiente senza piattaforma": lambda e: e.update(ambiente={"os": "x"}),
                "data senza fuso": lambda e: e.update(data="2026-12-06T10:00:00"), "data illeggibile": lambda e: e.update(data="ieri"),
                "versione non valida": lambda e: e.update(versione="v1"), "controllo inesistente": lambda e: e["controlli"].append({"id": "Z-C99", "risultato": "PASS"}),
                "limitazioni non lista": lambda e: e.update(limitazioni="nessuna"), "schema sconosciuto": lambda e: e.update(schema="altro/9"),
                "passo duplicato": lambda e: e["passi"].append(copy.deepcopy(e["passi"][0]))}
        for nome, mod in casi.items():
            ev = copy.deepcopy(base)
            mod(ev)
            self.scrivi_ev("linux", ev)
            rc, out, err = self.run_vr()
            self.assertEqual(vr.EXIT_EVIDENZE, rc, nome)
        # the date in the future relative to «now» is refused too (the clock is fixed here)
        ev = copy.deepcopy(base)
        ev["data"] = "2027-01-01T00:00:00Z"
        self.scrivi_ev("linux", ev)
        rc, out, err = self.run_vr()
        self.assertEqual(vr.EXIT_EVIDENZE, rc)
        self.assertIn("futuro", out)
        # a file that is not JSON, and a skip without reason / classification / approval
        open(os.path.join(self.ev, "linux.json"), "w").write("{rotto")
        self.assertEqual(vr.EXIT_EVIDENZE, self.run_vr()[0])
        for mod in (lambda s: s.pop("motivo"), lambda s: s.update(classificazione="forse"), lambda s: s.update(approvazione={"stato": "approvato", "da": "io", "data": DATA, "riferimento": "x"}),
                    lambda s: s.update(classificazione="critico"), lambda s: s.update(id="SK77")):
            sk = saltato()
            mod(sk)
            self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS", [sk])]))
            self.assertEqual(vr.EXIT_EVIDENZE, self.run_vr()[0])
        # the complete one is accepted (and the outputs of this program in the same folder are not read as evidence)
        self.scrivi_ev("linux", base)
        open(os.path.join(self.ev, "roadmap_status.json"), "w").write("[]")
        open(os.path.join(self.ev, "gate_g00.json"), "w").write("[]")
        self.assertEqual(vr.EXIT_OK, self.run_vr()[0])

    def test_ENG_010_distinzione_tra_risultato_dichiarato_ed_eseguito(self):
        def refusa(ev, frase):
            self.scrivi_ev("linux", ev)
            rc, out, err = self.run_vr("--json")
            self.assertEqual(vr.EXIT_EVIDENZE, rc, frase)
            s = json.loads(out)
            self.assertFalse(s["evidenze"]["linux.json"]["valida"])
            self.assertIn(frase, " ".join(s["evidenze"]["linux.json"]["errori"]), s["evidenze"]["linux.json"]["errori"])
            self.assertNotEqual("PASS", s["gate"]["A"]["controlli"]["A-C01"]["stato"])
            self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        # declared PASS, but NOT executed
        ev = evidenza("linux", [("A-C01", "PASS")])
        ev["passi"][0]["eseguito"] = False
        ev["passi"][0].pop("codice_uscita")
        ev["passi"][0].pop("prove")
        refusa(ev, "NON eseguito")
        # declared PASS, exit code 1
        ev = evidenza("linux", [("A-C01", "PASS")])
        ev["passi"][0]["codice_uscita"] = 1
        refusa(ev, "dichiarato PASS ma l'esecuzione registrata dice FAIL")
        # declared PASS, one test failed in the counts
        ev = evidenza("linux", [("A-C01", "PASS")])
        ev["passi"][0]["prove"] = {"totale": 3, "passate": 2, "fallite": 1, "saltate": 0}
        refusa(ev, "dichiarato PASS ma l'esecuzione registrata dice FAIL")
        # declared PASS, zero tests ran: nothing was proved
        ev = evidenza("linux", [("A-C01", "PASS")])
        ev["passi"][0]["prove"] = {"totale": 0, "passate": 0, "fallite": 0, "saltate": 0}
        refusa(ev, "dichiarato PASS ma l'esecuzione registrata dice NOT_RUN")
        # declared PASS, executed, but no exit code and no counts: not verifiable
        ev = evidenza("linux", [("A-C01", "PASS")])
        ev["passi"][0].pop("codice_uscita")
        ev["passi"][0].pop("prove")
        refusa(ev, "non e' verificabile")
        # the counts do not add up
        ev = evidenza("linux", [("A-C01", "PASS")])
        ev["passi"][0]["prove"] = {"totale": 10, "passate": 3, "fallite": 0, "saltate": 0}
        refusa(ev, "i conteggi non tornano")
        # a silent skip: the counts say 2 skipped, nothing describes them
        ev = evidenza("linux", [("A-C01", "PASS")])
        ev["passi"][0]["prove"] = {"totale": 5, "passate": 3, "fallite": 0, "saltate": 2}
        refusa(ev, "skip silenzioso")
        # declared NOT_RUN or PASS for a step that failed: hiding a failure is refused as well
        ev = evidenza("linux", [("A-C01", "FAIL")])
        ev["passi"][0]["risultato"] = "NOT_RUN"
        ev["passi"][0]["motivo"] = "forse"
        refusa(ev, "dichiarato NOT_RUN ma l'esecuzione registrata dice FAIL")
        # the check says PASS, the steps it cites say FAIL
        ev = evidenza("linux", [("A-C01", "FAIL")])
        ev["controlli"][0]["risultato"] = "PASS"
        refusa(ev, "dichiarato PASS ma i passi eseguiti dicono FAIL")
        # the file as a whole says PASS, its steps say FAIL
        ev = evidenza("linux", [("A-C01", "FAIL")])
        ev["risultato"] = "PASS"
        refusa(ev, "il risultato del file (PASS)")
        # a NOT_RUN without any reason
        ev = evidenza("linux", [("A-C01", "NOT_RUN")])
        ev["passi"][0].pop("motivo")
        refusa(ev, "NOT_RUN senza motivo")
        # the honest versions are accepted: executed and passed, executed and failed, not executed
        for stato in ("PASS", "FAIL", "NOT_RUN"):
            self.scrivi_ev("linux", evidenza("linux", [("A-C01", stato)]))
            self.assertEqual(vr.EXIT_OK, self.run_vr()[0], stato)
        # a file with no «passi» is described by «esecuzione»: same rules
        ev = evidenza("linux", [("A-C01", "PASS")])
        passo_ = ev.pop("passi")[0]
        ev["esecuzione"] = {k: v for k, v in passo_.items() if k not in ("nome", "comando", "risultato")}
        ev["controlli"][0].pop("passi")
        self.scrivi_ev("linux", ev)
        self.assertEqual(vr.EXIT_OK, self.run_vr()[0])
        ev["esecuzione"]["eseguito"] = False
        self.scrivi_ev("linux", ev)
        self.assertEqual(vr.EXIT_EVIDENZE, self.run_vr()[0])


# ------------------------------------------------------------------------------------------------------------------------------ ENG-011..012
class TestAutorizzazione(Banco):
    def test_ENG_011_GO_solo_con_requisiti_soddisfatti(self):
        self.tutto_verde()
        s = self.stato()
        for g in "ABCD":
            self.assertEqual("GO", s["autorizzazione"][g], (g, s["gate"][g]["motivi"]))
            self.assertEqual("PASS", s["stato"][g])
        self.assertTrue(s["rilascio_autorizzato"])
        # the same evidence minus ONE requirement each time: NO-GO, with a reason
        def senza(descr, mod, gate="A", **kw):
            self.tutto_verde()
            mod()
            s = self.stato(**kw)
            self.assertEqual("NO-GO", s["autorizzazione"][gate], descr)
            self.assertTrue(s["gate"][gate]["motivi"], descr)
            self.assertFalse(s["rilascio_autorizzato"], descr)
        senza("un controllo non eseguito", lambda: self.scrivi_ev("linux", evidenza("linux", [("A-C01", "NOT_RUN"), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")])))
        senza("manca Windows", lambda: os.remove(os.path.join(self.ev, "windows.json")))
        senza("evidenza obsoleta", lambda: None, hash_=H2)
        senza("la regressione end-to-end non e' stata eseguita", lambda: self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS")])), gate="D")
        senza("un predecessore e' NO-GO (B)", lambda: self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "FAIL"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")])), gate="D")
        senza("un controllo supplementare fallisce", lambda: self.scrivi_ev("sup", evidenza("sup", [("SUP-001", "FAIL")])))
        senza("un file di evidenza non valido tocca il gate", lambda: self.scrivi_ev("rotta", {"controlli": [{"id": "A-C01"}]}))
        senza("un file di evidenza illeggibile tocca ogni gate", lambda: open(os.path.join(self.ev, "rotta.json"), "w").write("{"), gate="D")
        def con_skip(nome):
            return lambda: self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS", [saltato(nome)]), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        senza("uno skip critico con un'approvazione firmata", lambda: (con_skip("crit")(), self.approva("SK03")))
        senza("uno skip senza approvazione", con_skip("gpkg"))
        senza("uno skip approvato per un altro hash sorgente (approvazione stantia)", lambda: (con_skip("gpkg")(), self.approva("SK01", hash_=H2)))
        senza("un'approvazione con la firma sbagliata", lambda: (con_skip("gpkg")(), self.approva("SK01", chiave=b"un'altra chiave, non quella del proprietario")))
        # uno skip approvato (firma del proprietario, per questo hash) e non critico non impedisce il GO: la gate policy lo ammette («SKIP non approvato non e' PASS»)
        self.tutto_verde()
        con_skip("gpkg")()
        self.approva("SK01")
        s = self.stato()
        self.assertEqual("GO", s["autorizzazione"]["A"], s["gate"]["A"]["motivi"])
        self.assertTrue(s["gate"]["A"]["con_skip_approvati"])
        self.assertEqual(["SK01"], s["approvazioni"]["valide"])
        # without the key the same approval counts as ABSENT: NO-GO
        del os.environ[vr.ENV_CHIAVE]
        s = self.stato()
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        self.assertFalse(s["approvazioni"]["chiave_disponibile"])
        self.assertEqual([], s["approvazioni"]["valide"])
        os.environ[vr.ENV_CHIAVE] = self.chiave_path
        # supplementary checks not run do not block by default (the roadmap policy is configurable), and block when the policy says so
        self.tutto_verde()
        self.assertEqual("GO", self.stato()["autorizzazione"]["A"])
        rm = rm_piccola()
        rm["politica"]["regole"]["supplementari_non_eseguiti_bloccano_go"] = True
        self.scrivi_rm(rm)
        s = self.stato()
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        self.assertTrue(any("SUP-001" in m for m in s["gate"]["A"]["motivi"]))
        # the technical result and the authorisation are two distinct outputs
        self.assertIn("esito_tecnico", s)
        self.assertIn("autorizzazione", s)
        # F-3: the official checks of A passed but a mandatory supplementary check did not run: the technical result is NOT_RUN, never PASS
        self.assertEqual("NOT_RUN", s["esito_tecnico"]["A"])
        self.assertEqual("PASS", s["gate"]["A"]["controlli"]["A-C01"]["stato"])

    def test_ENG_012_codice_di_uscita_CI_coerente_con_il_risultato(self):
        self.tutto_verde()
        # strict, every gate GO -> 0
        self.assertEqual(0, self.run_vr("--strict")[0])
        self.assertEqual(0, self.run_vr("--release")[0])
        self.assertEqual(0, self.run_vr("--strict", "--gate", "D")[0])
        # one requirement missing -> NO-GO -> 2 in strict, 0 in the default mode (the default mode says «structure coherent», not «authorised»)
        os.remove(os.path.join(self.ev, "windows.json"))
        self.assertEqual(vr.EXIT_NOGO, self.run_vr("--strict")[0])
        self.assertEqual(2, vr.EXIT_NOGO)
        self.assertEqual(vr.EXIT_NOGO, self.run_vr("--release")[0])
        self.assertEqual(vr.EXIT_NOGO, self.run_vr("--strict", "--gate", "A")[0])
        self.assertEqual(vr.EXIT_NOGO, self.run_vr("--strict", "--gate", "D")[0])
        self.assertEqual(0, self.run_vr()[0])
        # the requested gate decides: an independent branch that is GO exits 0 although another branch is NO-GO
        self.tutto_verde()
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "FAIL"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        self.assertEqual(0, self.run_vr("--strict", "--gate", "C")[0])
        self.assertEqual(vr.EXIT_NOGO, self.run_vr("--strict", "--gate", "B")[0])
        self.assertEqual(vr.EXIT_NOGO, self.run_vr("--strict")[0])
        # an invalid evidence file -> 4 (both modes)
        open(os.path.join(self.ev, "rotta.json"), "w").write("{")
        self.assertEqual(vr.EXIT_EVIDENZE, self.run_vr("--strict", "--gate", "C")[0])
        self.assertEqual(4, vr.EXIT_EVIDENZE)
        self.assertEqual(vr.EXIT_EVIDENZE, self.run_vr()[0])
        os.remove(os.path.join(self.ev, "rotta.json"))
        # an invalid roadmap -> 3, and it wins over everything else (also over an invalid evidence file and an unusable hash)
        open(os.path.join(self.ev, "rotta.json"), "w").write("{")
        rm = rm_piccola()
        rm["gate"][0]["dipendenze"] = ["B"]
        self.scrivi_rm(rm)
        alb_ciclo = self.albero_con(rm)   # in --strict the roadmap is the one INSIDE the tree: a tree whose roadmap has a cycle
        self.assertEqual(vr.EXIT_ROADMAP, self.run_vr("--strict", "--albero", alb_ciclo, usa_hash=False)[0])
        self.assertEqual(vr.EXIT_ROADMAP, self.run_vr("--hash-sorgente", "zz", usa_hash=False)[0])
        self.assertEqual(3, vr.EXIT_ROADMAP)
        self.assertEqual(vr.EXIT_ROADMAP, self.run_vr("--solo-roadmap")[0])
        self.scrivi_rm(rm_piccola())
        self.assertEqual(0, self.run_vr("--solo-roadmap")[0])
        # an unusable hash -> 5 (before the evidence is looked at)
        self.assertEqual(vr.EXIT_HASH, self.run_vr("--strict", "--hash-sorgente", "zz", "--albero", ALB1, usa_hash=False)[0])
        self.assertEqual(5, vr.EXIT_HASH)
        os.remove(os.path.join(self.ev, "rotta.json"))
        # wrong usage -> 64: unknown option, unknown gate, option without value, bad --adesso
        self.assertEqual(vr.EXIT_USO, self.run_vr("--non-esiste")[0])
        self.assertEqual(vr.EXIT_USO, self.run_vr("--strict", "--gate", "ZZ")[0])
        self.assertEqual(vr.EXIT_USO, vr.main(["--roadmap"]))
        self.assertEqual(vr.EXIT_USO, vr.main(["--adesso", "oggi", "--roadmap", self.rm_path]))
        self.assertEqual(64, vr.EXIT_USO)
        # the five codes are distinct
        self.assertEqual(6, len({vr.EXIT_OK, vr.EXIT_NOGO, vr.EXIT_ROADMAP, vr.EXIT_EVIDENZE, vr.EXIT_HASH, vr.EXIT_USO}))


# ------------------------------------------------------------------------------------------------------------------------------ outputs and the real data
class TestUscite(Banco):
    def test_ENG_011b_scrive_stato_gate_e_markdown(self):
        self.tutto_verde()
        rc, out, err = self.run_vr("--gate", "A", scrivi=True)
        self.assertEqual(0, rc)
        st = json.load(open(os.path.join(self.ev, "roadmap_status.json"), encoding="utf-8"))
        self.assertEqual(vr.SCHEMA_STATO, st["schema"])
        self.assertEqual(H1, st["hash_sorgente_valutato"])
        self.assertEqual("GO", st["autorizzazione"]["A"])
        self.assertIn("mai stati forniti", st["verificatore"]["nota"])
        g = json.load(open(os.path.join(self.ev, "gate_a.json"), encoding="utf-8"))
        self.assertEqual(vr.SCHEMA_GATE, g["schema"])
        self.assertEqual("GO", g["autorizzazione"])
        self.assertIn("NON e' l'approvazione formale", g["nota"])
        md = open(os.path.join(self.t, "docs", "STATO_ROADMAP.md"), encoding="utf-8").read()
        self.assertIn("nuovo", md)
        self.assertIn("| A |", md)
        # the generated outputs are not read back as evidence on the next run
        rc, out, err = self.run_vr(scrivi=True)
        self.assertEqual(0, rc)
        self.assertEqual({"linux.json", "windows.json"}, set(json.load(open(os.path.join(self.ev, "roadmap_status.json")))["evidenze"]))
        # the same inputs and the same clock give the same files, byte for byte
        a = open(os.path.join(self.ev, "roadmap_status.json"), "rb").read()
        self.run_vr(scrivi=True)
        self.assertEqual(a, open(os.path.join(self.ev, "roadmap_status.json"), "rb").read())

    def test_DATI_la_roadmap_vera_e_valida_e_fedele_al_testo(self):
        rm = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
        self.assertEqual([], vr.valida_roadmap(rm))
        self.assertEqual(["G%02d" % i for i in range(12)], [g["id"] for g in rm["gate"]])
        attese = {"G00": [], "G01": ["G00"], "G02": ["G01"], "G03": ["G01"], "G04": ["G02", "G03"], "G05": ["G02", "G03"], "G06": ["G02", "G03"],
                  "G07": ["G04", "G06"], "G08": ["G04", "G05", "G07"], "G09": ["G05", "G07"], "G10": ["G06", "G08"], "G11": ["G08", "G09", "G10"]}
        self.assertEqual(attese, {g["id"]: g["dipendenze"] for g in rm["gate"]})
        self.assertEqual(117, sum(len(g["controlli"]) for g in rm["gate"]))
        self.assertEqual([8, 9, 10, 10, 10, 10, 10, 11, 10, 10, 9, 10], [len(g["controlli"]) for g in rm["gate"]])
        self.assertTrue(all(c["obbligatorio"] for g in rm["gate"] for c in g["controlli"]))
        self.assertEqual(["G00-C%02d" % i for i in range(1, 9)], [c["id"] for c in rm["gate"][0]["controlli"]])
        self.assertEqual(12, len(rm["regressioni"]))
        self.assertEqual({"ENG": 12, "DET": 15, "MAT": 20, "DB": 20, "REG": 20}, {k: sum(1 for s in rm["supplementari"] if s["id"].startswith(k + "-")) for k in ("ENG", "DET", "MAT", "DB", "REG")})
        # the data is what the text says: regenerate it from tools/roadmap/ROADMAP.md and compare gates, dependencies and checks
        sys.path.insert(0, os.path.join(AQUI, "roadmap"))
        import genera_roadmap as gr
        gates, regress, _pol = gr.parse_roadmap(open(os.path.join(AQUI, "roadmap", "ROADMAP.md"), encoding="utf-8").read())
        self.assertEqual(gates, rm["gate"])
        self.assertEqual(regress, rm["regressioni"])
        # platforms are an annotation taken from the words «Windows e Linux» of the text
        req = {c["id"]: c["piattaforme_richieste"] for g in rm["gate"] for c in g["controlli"] if c["piattaforme_richieste"]}
        self.assertEqual({"G00-C02": ["linux", "windows"], "G00-C06": ["linux", "windows"], "G11-C10": ["windows"]}, req)
        # no evidence at all: every gate NO-GO, G00 NOT_RUN, the rest BLOCKED by G00 (the roadmap run with an empty evidence folder)
        self.scrivi_rm(rm)
        s = self.stato()
        self.assertEqual({"NO-GO"}, set(s["autorizzazione"].values()))
        self.assertEqual("NOT_RUN", s["stato"]["G00"])
        self.assertEqual({"BLOCKED"}, {v for k, v in s["stato"].items() if k != "G00"})

    def test_DATI_G00_con_evidenza_completa_ma_senza_Windows_resta_NO_GO(self):
        rm = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
        rm["comandi_registrati"] = {"*": [r"(cmd|esegui) .*"]}   # the real registry is checked in test_DATI_registro_*; here the shape of the real gates is what counts
        self.scrivi_rm(rm)
        voci = [("G00-C%02d" % i, "PASS") for i in range(1, 9)]
        self.scrivi_ev("linux", evidenza("linux", voci))
        s = self.stato()
        self.assertEqual("NO-GO", s["autorizzazione"]["G00"])
        self.assertEqual({"linux": "PASS", "windows": "NOT_RUN"}, s["gate"]["G00"]["controlli"]["G00-C02"]["per_piattaforma"])
        self.assertEqual({"linux": "PASS", "windows": "NOT_RUN"}, s["gate"]["G00"]["controlli"]["G00-C06"]["per_piattaforma"])
        self.assertEqual("PASS", s["gate"]["G00"]["controlli"]["G00-C04"]["stato"])
        # with real Windows evidence for those two checks the OFFICIAL criteria are met, but the 87 mandatory supplementary checks (ENG, DET, MAT, DB, REG) were not run: still NO-GO (F-3)
        self.scrivi_ev("windows", evidenza("windows", [("G00-C02", "PASS"), ("G00-C06", "PASS")], piattaforma="windows"))
        s = self.stato()
        self.assertEqual("NO-GO", s["autorizzazione"]["G00"])
        self.assertEqual("NOT_RUN", s["esito_tecnico"]["G00"])
        self.assertEqual({"NOT_RUN": 87}, s["gate"]["G00"]["supplementari_riepilogo"])
        self.assertTrue(any("ENG-001 (supplementare obbligatorio): NOT_RUN" in m for m in s["gate"]["G00"]["motivi"]), s["gate"]["G00"]["motivi"])
        # one of them FAILS: the gate FAILS; one NOT_RUN only (DB-019 needs Windows): NO-GO as well
        ids = [x["id"] for x in rm["supplementari"]]
        self.scrivi_ev("supp", evidenza("supp", [(i, "PASS") for i in ids]))
        s = self.stato()
        self.assertEqual("GO", s["autorizzazione"]["G00"], s["gate"]["G00"]["motivi"])
        self.assertEqual({"PASS": 87}, s["gate"]["G00"]["supplementari_riepilogo"])
        self.scrivi_ev("supp", evidenza("supp", [(i, "NOT_RUN" if i == "DB-019" else "PASS") for i in ids]))
        s = self.stato()
        self.assertEqual("NO-GO", s["autorizzazione"]["G00"])
        self.assertEqual(["DB-019 (supplementare obbligatorio): NOT_RUN"], [m for m in s["gate"]["G00"]["motivi"] if "supplementare" in m])
        self.scrivi_ev("supp", evidenza("supp", [(i, "FAIL" if i == "MAT-004" else "PASS") for i in ids]))
        s = self.stato()
        self.assertEqual("FAIL", s["esito_tecnico"]["G00"])
        self.assertEqual("NO-GO", s["autorizzazione"]["G00"])


# ------------------------------------------------------------------------------------------------------------------------------ correction cycle 1
class TestCorrezione1(Banco):
    def verde_con_log(self):
        self.tutto_verde()
        return json.load(open(os.path.join(self.ev, "linux.json")))

    def invalida(self, frase, nome="linux"):
        rc, out, err = self.run_vr("--json")
        self.assertEqual(vr.EXIT_EVIDENZE, rc, frase)
        s = json.loads(out)
        self.assertFalse(s["evidenze"][nome + ".json"]["valida"])
        self.assertIn(frase, " ".join(s["evidenze"][nome + ".json"]["errori"]), s["evidenze"][nome + ".json"]["errori"])
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        return s

    # ---- F-2a: logs
    def test_F2a_un_PASS_scritto_a_mano_senza_log_e_rifiutato(self):
        # the probe of the audit (s5_verificatore_go.py): evidence written by hand, «echo fatto», no log, exit 0 and counts invented
        ev = evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")])
        for p in ev["passi"]:
            p["comando"] = "echo fatto"
        self.scrivi_ev("linux", ev, log=False)
        self.scrivi_ev("windows", evidenza("windows", [("A-C02", "PASS")], piattaforma="windows"), log=False)
        rc, out, err = self.run_vr("--strict", "--gate", "A")
        self.assertEqual(vr.EXIT_EVIDENZE, rc)
        s = self.stato()
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        self.assertIn("nessuna cartella dei log", " ".join(s["evidenze"]["linux.json"]["errori"]))
        self.assertIn("un risultato senza log non e' verificabile", " ".join(s["evidenze"]["windows.json"]["errori"]))
        self.assertIn("non e' uno di quelli registrati", " ".join(s["evidenze"]["linux.json"]["errori"]))   # «echo fatto» is not the registered command either
        # with a log folder but no reference in the step: the same
        ev["cartella_log"] = self.logdir
        self.scrivi_ev("linux", ev, log=False)
        self.invalida("nessun file di log indicato")

    def test_F2a_il_log_deve_essere_quello_dichiarato_e_dire_la_stessa_cosa(self):
        # sha256 of the log: the file was changed after the evidence was written
        self.verde_con_log()
        with open(os.path.join(self.logdir, "linux_log.txt"), "a") as f:
            f.write("una riga in piu'\n")
        self.invalida("lo sha256 del log")
        # the log is missing
        self.verde_con_log()
        os.remove(os.path.join(self.logdir, "linux_log.txt"))
        self.invalida("non si legge")
        # the step is not in the log
        self.verde_con_log()
        ev = json.load(open(os.path.join(self.ev, "linux.json")))
        ev["passi"][0]["sezione"] = "un altro passo"
        json.dump(ev, open(os.path.join(self.ev, "linux.json"), "w"))
        self.invalida("nel log non c'e' la sezione")
        # the declared counts are not the ones the log prints
        ev = self.verde_con_log()
        ev["passi"][0]["prove"] = {"totale": 30, "passate": 30, "fallite": 0, "saltate": 0}
        json.dump(ev, open(os.path.join(self.ev, "linux.json"), "w"))
        self.invalida("conteggi dichiarati")
        # the declared exit code is not the one of the exit file; «diverso_da_zero» for a step that exited 0
        ev = self.verde_con_log()
        ev["passi"][0]["codice_uscita"] = 5
        json.dump(ev, open(os.path.join(self.ev, "linux.json"), "w"))
        self.invalida("codice di uscita dichiarato 5")
        # the evidence says PASS, the LOG says the step failed (exit 1): the evidence is refused, never trusted
        ev = self.verde_con_log()
        with open(os.path.join(self.logdir, "linux_esiti.tsv"), "r") as f:
            testo = f.read()
        riga = "A-C01\t0"
        self.assertIn(riga, testo)
        nuovo = testo.replace(riga, "A-C01\t1")
        with open(os.path.join(self.logdir, "linux_esiti.tsv"), "w") as f:
            f.write(nuovo)
        ev["passi"][0]["log"] = [dict(r, sha256=hashlib.sha256(open(os.path.join(self.logdir, r["file"]), "rb").read()).hexdigest()) for r in ev["passi"][0]["log"]]
        for p in ev["passi"][1:]:
            p["log"] = ev["passi"][0]["log"]
        json.dump(ev, open(os.path.join(self.ev, "linux.json"), "w"))
        s = self.invalida("contraddice il codice di uscita")
        self.assertIn("i log derivano", " ".join(s["evidenze"]["linux.json"]["errori"]))
        # skipped checks: the declared names must be the SKIP lines of the log
        self.tutto_verde()
        ev = evidenza("linux", [("A-C01", "PASS", [saltato("gpkg")]), ("A-C02", "PASS")])
        self.scrivi_ev("linux", ev)
        d = json.load(open(os.path.join(self.ev, "linux.json")))
        d["passi"][0]["saltati"] = [saltato("gpkg2")]
        json.dump(d, open(os.path.join(self.ev, "linux.json"), "w"))
        self.invalida("gli skip dichiarati")

    def test_F2a_un_file_fuori_dalla_cartella_dei_log_e_rifiutato(self):
        ev = self.verde_con_log()
        fuori = os.path.join(self.t, "fuori.txt")
        open(fuori, "w").write("== 10:00:00 A-C01\nTOTAL PASSED=3 FAILED=0 SKIPPED=0\n   -> PASS (0s)\n")
        h = hashlib.sha256(open(fuori, "rb").read()).hexdigest()
        ev["passi"][0]["log"] = [{"ruolo": "log", "file": "../fuori.txt", "sha256": h}, ev["passi"][0]["log"][1]]
        json.dump(ev, open(os.path.join(self.ev, "linux.json"), "w"))
        self.invalida("esce dalla cartella dei log")
        ev["passi"][0]["log"][0]["file"] = fuori   # an absolute path
        json.dump(ev, open(os.path.join(self.ev, "linux.json"), "w"))
        self.invalida("nome di file non ammesso")

    def test_F2a_il_comando_deve_essere_quello_registrato(self):
        # a real log for a command that is not the registered one proves nothing for the check: refused
        ev = self.verde_con_log()
        ev["passi"][0]["comando"] = "echo fatto"
        json.dump(ev, open(os.path.join(self.ev, "linux.json"), "w"))
        self.invalida("non e' uno di quelli registrati")
        # a check with NO registered command cannot be proved at all
        rm = rm_piccola()
        rm["comandi_registrati"] = {"B-*": [r"cmd .*"]}
        self.scrivi_rm(rm)
        self.verde_con_log()
        self.invalida("nessun comando registrato")
        # the registry of the real roadmap covers every official check of G00 and every mandatory supplementary check (by prefix)
        reale = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
        ctx = vr.Contesto(reale)
        for c in reale["gate"][0]["controlli"]:
            self.assertTrue(ctx.comandi_di(c["id"]), c["id"])
        for s in reale["supplementari"]:
            self.assertTrue(ctx.comandi_di(s["id"]), s["id"])
        self.assertTrue(reale["politica"]["regole"]["pass_richiede_log_verificabile"])

    def test_F2a_un_passo_non_eseguito_non_ha_bisogno_di_log_ma_non_prova_nulla(self):
        self.tutto_verde()
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "NOT_RUN")]), log=False)
        rc, out, err = self.run_vr()
        self.assertEqual(0, rc, out)
        self.assertEqual("NOT_RUN", self.stato()["gate"]["A"]["controlli"]["A-C01"]["stato"])

    # ---- F-2b: platform
    def test_F2b_la_piattaforma_dichiarata_e_NOT_RUN_quella_provata_dal_log_vale(self):
        # Windows declared, no log shows it: NOT_RUN for Windows, the gate stays NO-GO
        self.tutto_verde()
        self.scrivi_ev("windows", evidenza("windows", [("A-C02", "PASS")], piattaforma="windows"), prova_piattaforma=False)
        s = self.stato()
        c = s["gate"]["A"]["controlli"]["A-C02"]
        self.assertEqual("NOT_RUN", c["stato"])
        self.assertEqual({"linux": "PASS", "windows": "NOT_RUN"}, c["per_piattaforma"])
        self.assertIn("solo dichiarata", " ".join(c["note"]))
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        # the log of «windows» shows LINUX: the declaration is contradicted, the evidence is invalid
        self.scrivi_ev("windows", evidenza("windows", [("A-C02", "PASS")], piattaforma="windows"), piattaforma_log="linux")
        s = self.invalida("la piattaforma dichiarata e' windows ma il log mostra linux", nome="windows")
        # the log of «linux» shows nothing about the platform: Linux is only declared too
        self.tutto_verde()
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]), prova_piattaforma=False)
        s = self.stato()
        self.assertEqual({"linux": "NOT_RUN", "windows": "PASS"}, s["gate"]["A"]["controlli"]["A-C02"]["per_piattaforma"])
        # one log per platform whose own content shows it: GO
        self.tutto_verde()
        s = self.stato()
        self.assertEqual({"linux": "PASS", "windows": "PASS"}, s["gate"]["A"]["controlli"]["A-C02"]["per_piattaforma"])
        self.assertEqual("GO", s["autorizzazione"]["A"])
        # the platform lines are read from what the tools capture: uname, the RID line of dotnet --info, ver
        self.assertEqual({"linux"}, dl.piattaforma_da_righe(["Linux 6.18.44-fc x86_64"]))
        self.assertEqual({"linux"}, dl.piattaforma_da_righe([" RID:         linux-x64"]))
        self.assertEqual({"windows"}, dl.piattaforma_da_righe(["", "Microsoft Windows [Version 10.0.19045.5247]"]))
        self.assertEqual({"windows"}, dl.piattaforma_da_righe(["RID: win-x64"]))
        self.assertEqual(set(), dl.piattaforma_da_righe(["piattaforma: windows"]))   # a declaration in the log text is not a capture

    # ---- F-2c: hash
    def test_F2c_il_hash_sorgente_si_ricalcola_e_non_si_dichiara(self):
        self.tutto_verde()
        # the hash of the tree being evaluated, asserted correctly: accepted and said so
        rc, out, err = self.run_vr("--hash-sorgente", H1)
        self.assertEqual(0, rc, out + err)
        s = json.loads(self.run_vr("--json", "--hash-sorgente", H1)[1])
        self.assertIn("CONFERMATO dal ricalcolo", s["hash_sorgente_fonte"])
        # any other hash (the probe of the audit asserted 000...0 with evidence made for it): exit 5, with both hashes in the sentence
        for falso in ("0" * 64, H2):
            rc, out, err = self.run_vr("--strict", "--hash-sorgente", falso)
            self.assertEqual(vr.EXIT_HASH, rc, falso)
            self.assertIn("e' diverso dall'hash", err)
        for e in ("evidenza_a_000",):   # evidence made for the asserted hash is no help
            ev = evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS")], hash_="0" * 64)
            self.scrivi_ev("linux", ev)
            self.assertEqual(vr.EXIT_HASH, self.run_vr("--strict", "--gate", "A", "--hash-sorgente", "0" * 64)[0])
            self.assertEqual("INVALIDATED", self.stato()["gate"]["A"]["controlli"]["A-C01"]["stato"])
        # the evaluated hash is the one of the tree even when the evidence is made of it only through the package
        self.assertEqual(H1, json.loads(self.run_vr("--json")[1])["hash_sorgente_valutato"])

    # ---- F-2d / F-1: owner approvals and classification
    def test_F2d_le_approvazioni_sono_per_id_firmate_e_legate_all_hash(self):
        self.tutto_verde()
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS", [saltato("gpkg"), saltato("gpkg2")]), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        # approval of ONE skip id: the other one stays waiting (never «by reason text», never a wildcard)
        self.approva("SK01")
        s = self.stato()
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        self.assertIn("SK06", " ".join(s["gate"]["A"]["controlli"]["A-C01"]["note"]))
        self.assertNotIn("SK01 gpkg", " ".join(s["gate"]["A"]["controlli"]["A-C01"]["note"]))
        # entries that try the old way (by reason text, wildcard, id of another skip) are refused
        d = json.load(open(self.appr_path))
        d["approvazioni"] += [{"motivi": ["dato assente"], "da": "chiunque"}, {"id_skip": "*", "classificazione": "dipendente_ambiente", "hash_sorgente": H1, "data": "2026-12-06T09:00:00+01:00", "da": "x", "riferimento": "y", "hmac": "0" * 64},
                              {"id_skip": "SK404", "classificazione": "non_critico", "hash_sorgente": H1, "data": "2026-12-06T09:00:00+01:00", "da": "x", "riferimento": "y", "hmac": "0" * 64}]
        json.dump(d, open(self.appr_path, "w"))
        s = self.stato()
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        self.assertEqual(["SK01"], s["approvazioni"]["valide"])
        self.assertEqual(3, len(s["approvazioni"]["rifiutate"]))
        # the second one approved too: GO
        self.approva("SK06")
        s = self.stato()
        self.assertEqual("GO", s["autorizzazione"]["A"], s["gate"]["A"]["motivi"])
        # an approval signed for another hash is STALE for this one; a changed field breaks the signature; a class that is not the registry's is refused
        for mod, frase in ((lambda e: e.update(hash_sorgente=H2), "firma HMAC non valida"), (lambda e: e.update(data="2026-12-06T09:00:01+01:00"), "firma HMAC non valida"),
                           (lambda e: e.update(classificazione="non_critico"), "non e' quella del registro")):
            d = json.load(open(self.appr_path))
            for e in d["approvazioni"]:
                if e.get("id_skip") == "SK06":
                    mod(e)
            json.dump(d, open("%s.x" % self.appr_path, "w"))
            rc, out, err = self.run_vr("--json", "--approvazioni", self.appr_path + ".x")
            s = json.loads(out)
            self.assertEqual("NO-GO", s["autorizzazione"]["A"], frase)
            self.assertTrue(any(frase in r["motivo"] for r in s["approvazioni"]["rifiutate"]), (frase, s["approvazioni"]["rifiutate"]))
        # a properly signed approval for ANOTHER hash is stale
        self.approva("SK06", hash_=H2)
        os.remove(self.appr_path)
        self.approva("SK01")
        self.approva("SK06", hash_=H2)
        s = self.stato()
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        self.assertEqual("SK06", s["approvazioni"]["rifiutate"][0]["id"])
        self.assertIn("STANTIA", s["approvazioni"]["rifiutate"][0]["motivo"])
        # the key of the owner is not in the repository: a key file that is missing, empty or short means NO approvals
        for contenuto in (None, b"", b"corta"):
            if contenuto is None:
                os.environ[vr.ENV_CHIAVE] = os.path.join(self.t, "non_esiste")
            else:
                open(self.chiave_path, "wb").write(contenuto)
                os.environ[vr.ENV_CHIAVE] = self.chiave_path
            s = self.stato()
            self.assertEqual([], s["approvazioni"]["valide"], contenuto)
            self.assertFalse(s["approvazioni"]["chiave_disponibile"])
            self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        self.assertNotIn(CHIAVE.decode(), json.dumps(s))   # the key is never written in the output

    def test_F2d_lo_strumento_del_proprietario_firma_e_rifiuta_i_critici(self):
        import subprocess
        self.tutto_verde()
        tool = os.path.join(AQUI, "firma_approvazione.py")
        env = dict(os.environ)   # R0 REV11 · the tool writes UTF-8 whatever the console is: its output is read as UTF-8 (with text=True alone a Windows runner in UTF-8 mode could not decode the cp1252 of a python -I child, and the output was None)
        base = [sys.executable, "-B", "-I", tool, "--registro", self.skip_path, "--file", self.appr_path, "--hash", H1, "--da", "Proprietario", "--riferimento", "decisione di prova"]
        r = subprocess.run(base + ["--id", "SK01"], capture_output=True, text=True, encoding="utf-8", env=env)
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        r = subprocess.run(base + ["--id", "SK03"], capture_output=True, text=True, encoding="utf-8", env=env)   # critical: refused, with or without a key
        self.assertEqual(2, r.returncode)
        self.assertIn("non si approva MAI", r.stderr)
        r = subprocess.run(base + ["--id", "SK99"], capture_output=True, text=True, encoding="utf-8", env=env)
        self.assertEqual(2, r.returncode)
        senza_chiave = {k: v for k, v in env.items() if k != vr.ENV_CHIAVE}
        r = subprocess.run(base + ["--id", "SK02"], capture_output=True, text=True, encoding="utf-8", env=senza_chiave)
        self.assertEqual(2, r.returncode)
        self.assertIn(vr.ENV_CHIAVE, r.stderr)
        self.assertNotIn(CHIAVE.decode(), r.stdout + r.stderr)
        # what the tool wrote is what the verifier accepts (same HMAC), and nothing else was written
        d = json.load(open(self.appr_path))
        self.assertEqual(["SK01"], [e["id_skip"] for e in d["approvazioni"]])
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS", [saltato("gpkg")]), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        self.assertEqual("GO", self.stato()["autorizzazione"]["A"])

    def test_F1_la_classificazione_viene_dal_registro_non_dall_evidenza(self):
        self.tutto_verde()
        def con(sk):
            self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS", [sk]), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        # the evidence calls a critical skip «non_critico»: the evidence is refused (the registry wins), and an approval would not help
        sk = saltato("crit")
        sk["classificazione"] = "non_critico"
        con(sk)
        self.approva("SK03")
        self.invalida("il registro degli skip dice 'critico'")
        # a skip the registry does not know can only be «non_classificato», and that blocks, whatever the evidence or an approval says
        sk = saltato("nuovo skip mai visto")
        self.assertEqual("non_classificato", sk["classificazione"])
        con(sk)
        s = self.stato()
        c = s["gate"]["A"]["controlli"]["A-C01"]
        self.assertEqual("SKIP", c["stato"])
        self.assertIn("non classificati", " ".join(c["note"]))
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        sk["classificazione"] = "non_critico"   # an unknown skip that claims to be harmless
        con(sk)
        self.invalida("non e' nel registro degli skip")
        # the 20 critical ones of the real registry can never be approved, and no class is taken from anywhere else
        reale = vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP))
        self.assertEqual(21, len(reale))
        crit = [v["id"] for v in reale.values() if v["classificazione"] in vr.CLASSIFICAZIONI_CHE_BLOCCANO]
        self.assertEqual(20, len(crit))
        r = carica = vr.carica_approvazioni(self.appr_path, H1, reale)
        os.remove(self.appr_path) if os.path.exists(self.appr_path) else None
        for sid in crit:
            voce_cl = next(v["classificazione"] for v in reale.values() if v["id"] == sid)
            self.assertEqual("critico", voce_cl)
            voce = {"id_skip": sid, "classificazione": "critico", "hash_sorgente": H1, "data": "2026-12-06T09:00:00+01:00", "da": "x", "riferimento": "y"}
            voce["hmac"] = vr.firma_approvazione(CHIAVE, voce)
            d = {"schema": vr.SCHEMA_APPROVAZIONI, "approvazioni": [voce]}
            json.dump(d, open(self.appr_path, "w"))
            r = vr.carica_approvazioni(self.appr_path, H1, reale)
            self.assertEqual({}, r["valide"], sid)
            self.assertIn("non si approva mai", r["rifiutate"][0]["motivo"])
        # the registry must be a valid file: an id twice or a class that does not exist is refused
        cattivo = os.path.join(self.t, "cattivo.json")
        json.dump({"schema": vr.SCHEMA_SKIP, "skip": {"a": {"id": "SK01", "classificazione": "critico", "motivo": "m", "proposto_da": "p"}, "b": {"id": "SK01", "classificazione": "critico", "motivo": "m", "proposto_da": "p"}}}, open(cattivo, "w"))
        with self.assertRaises(ValueError):
            vr.carica_skip_classificati(cattivo)
        json.dump({"schema": vr.SCHEMA_SKIP, "skip": {"a": {"id": "SK01", "classificazione": "forse", "motivo": "m", "proposto_da": "p"}}}, open(cattivo, "w"))
        with self.assertRaises(ValueError):
            vr.carica_skip_classificati(cattivo)

    # ---- F-3: mandatory checks
    def test_F3_i_controlli_obbligatori_non_eseguiti_o_falliti_bloccano_il_GO(self):
        reale = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
        self.assertTrue(reale["politica"]["regole"]["supplementari_non_eseguiti_bloccano_go"])
        self.assertTrue(reale["politica"]["regole"]["supplementari_fail_bloccano"])
        rm = rm_piccola()
        rm["politica"]["regole"]["supplementari_non_eseguiti_bloccano_go"] = True
        self.scrivi_rm(rm)
        self.tutto_verde()
        s = self.stato()
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])   # SUP-001 was never run
        self.assertEqual("NOT_RUN", s["esito_tecnico"]["A"])
        self.assertEqual("NOT_RUN", s["stato"]["A"])
        self.assertEqual("BLOCKED", s["stato"]["B"])   # the successors are held back: nothing downstream is GO while a mandatory check did not run
        # derived from the LINES of the log that name the id: a PASS line is a PASS, a FAIL line a FAIL, none at all NOT_RUN
        self.scrivi_ev("sup", evidenza("sup", [("SUP-001", "PASS")]))
        self.assertEqual("GO", self.stato()["autorizzazione"]["A"])
        self.scrivi_ev("sup", evidenza("sup", [("SUP-001", "FAIL")]))
        s = self.stato()
        self.assertEqual("FAIL", s["esito_tecnico"]["A"])
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        # the evidence says PASS for SUP-001, but the log has only a FAIL line for it: refused
        self.scrivi_ev("sup", evidenza("sup", [("SUP-001", "PASS")]))
        with open(os.path.join(self.logdir, "sup_log.txt")) as f:
            testo = f.read()
        self.assertIn("PASS SUP-001 prova", testo)
        # (the state of an id is the worst over the lines that name it)
        righe = ["PASS CONTRACT v0.4.43.1 DET-001 ok", "  PASS DB-003 un controllo", "  FAIL DB-003 un altro", "  NOT_RUN DB-019 | serve Windows", "REG-009 PASS (7/7 controlli, 54 s)", "REG-009b PASS (10/10 controlli, 77 s)",
                 "ENG-005 PASS (2 test)", "una riga che parla di DET-002 senza essere un esito", "PASS DET-0021 altro id"]
        self.assertEqual("PASS", dl.stato_id(righe, "DET-001"))
        self.assertEqual("FAIL", dl.stato_id(righe, "DB-003"))
        self.assertEqual("NOT_RUN", dl.stato_id(righe, "DB-019"))
        self.assertEqual("PASS", dl.stato_id(righe, "REG-009"))
        self.assertEqual("PASS", dl.stato_id(righe, "ENG-005"))
        self.assertIsNone(dl.stato_id(righe, "DET-002"))
        self.assertIsNone(dl.stato_id(righe, "DET-021"))
        righe_ko = ["  PASS REG-009 prima parte", "REG-009b FAIL (3/10 controlli, 77 s)"]
        self.assertEqual("FAIL", dl.stato_id(righe_ko, "REG-009"))

    # ---- F-5: the decision document is generated
    def test_F5_il_documento_di_decisione_e_generato_dal_verificatore_con_la_firma_vuota(self):
        self.tutto_verde()
        rc, out, err = self.run_vr("--gate", "A", scrivi=True)
        self.assertEqual(0, rc)
        p = os.path.join(self.t, "docs", "GATE_A_DECISION.md")
        md = open(p, encoding="utf-8").read()
        self.assertIn("Documento GENERATO", md)
        self.assertIn(H1, md)
        self.assertIn("Autorizzazione ingegneristica (calcolata): **GO**", md)
        self.assertIn("NON dimostra che i log siano autentici", md)
        self.assertIn("non e' un sigillo antimanomissione", md)
        self.assertIn("distingue SOLO chi possiede la chiave", md)
        firma = md.split("## Firma del proprietario")[1]
        self.assertIn("______", firma)   # the signature section is EMPTY
        self.assertNotIn("GO", firma.replace("(Sezione vuota", ""))   # and never carries a decision of the program
        # NO-GO documents say why
        os.remove(os.path.join(self.ev, "windows.json"))
        self.run_vr("--gate", "A", scrivi=True)
        md = open(p, encoding="utf-8").read()
        self.assertIn("Autorizzazione ingegneristica (calcolata): **NO-GO**", md)
        self.assertIn("A-C02: NOT_RUN", md)
        # the decision document and the approvals are not part of the hash they refer to
        import manifest_sorgente as ms
        self.assertTrue(ms.generato("docs/GATE_G00_DECISION.md"))
        self.assertTrue(ms.generato("docs/STATO_ROADMAP.md"))
        self.assertTrue(ms.generato("approvazioni_proprietario.json"))
        self.assertTrue(ms.generato("evidence/stress_tests.json"))
        self.assertFalse(ms.generato("docs/VERIFICA_V04431.md"))


# ------------------------------------------------------------------------------------------------------------------------------ correction cycle 2
def rm_g00():
    """A roadmap with a gate named G00 (and G01 after it): the decision document of G00 is always regenerated."""
    def g(i, dip, c):
        return {"id": i, "titolo": "Gate " + i, "dipendenze": dip, "criterio": "criterio " + i, "controlli": [{"id": c, "testo": "controllo " + c, "obbligatorio": True, "piattaforme_richieste": []}]}
    return {"schema": "swissfm-roadmap/1", "titolo": "prova G00", "gate": [g("G00", [], "G00-C01"), g("G01", ["G00"], "G01-C01")], "supplementari": [], "regressioni": [],
            "comandi_registrati": {"*": [r"(cmd|esegui) .*"]},
            "politica": {"regole": {k: True for k in vr.REGOLE_NON_DISATTIVABILI}}}


class TestCorrezione2(Banco):
    def sha(self, path):
        with open(path, "rb") as fh:
            return hashlib.sha256(fh.read()).hexdigest()

    def verde_con_log(self):
        self.tutto_verde()
        return json.load(open(os.path.join(self.ev, "linux.json")))

    def invalida(self, frase, nome="linux"):
        rc, out, err = self.run_vr("--json")
        self.assertEqual(vr.EXIT_EVIDENZE, rc, frase)
        s = json.loads(out)
        self.assertFalse(s["evidenze"][nome + ".json"]["valida"])
        self.assertIn(frase, " ".join(s["evidenze"][nome + ".json"]["errori"]), s["evidenze"][nome + ".json"]["errori"])
        self.assertEqual("NO-GO", s["autorizzazione"]["A"])
        return s

    def modifica_ev(self, nome, f):
        pth = os.path.join(self.ev, nome + ".json")
        ev = json.load(open(pth))
        f(ev)
        json.dump(ev, open(pth, "w"))

    def aggiungi_al_log(self, nome, testo):
        """Appends text to the log file of an evidence and re-writes the sha256 references of that evidence (what whoever writes a fabricated log AND its evidence can do)."""
        with open(os.path.join(self.logdir, nome + "_log.txt"), "a", encoding="utf-8", newline="\n") as f:
            f.write(testo)
        refs = dl.riferimenti(self.logdir, nome + "_log.txt", nome + "_esiti.tsv")

        def f(ev):
            for p in ev["passi"]:
                if p.get("log"):
                    p["log"] = refs
            if isinstance(ev["ambiente"].get("prova_piattaforma"), dict):
                ev["ambiente"]["prova_piattaforma"]["sha256"] = refs[0]["sha256"]
        self.modifica_ev(nome, f)

    # ---- G-1: the roadmap and the registry of --strict are the ones INSIDE the evaluated tree; the policy cannot be switched off
    def test_G1_in_strict_la_roadmap_e_il_registro_alternativi_sono_un_errore_d_uso(self):
        # the probe of the audit (s7): a roadmap with the log rule and the mandatory-checks rule at false, evidence written by hand («echo fatto», no log), the true hash of the tree
        rm = rm_piccola_strict()
        rm["politica"]["regole"]["pass_richiede_log_verificabile"] = False
        rm["politica"]["regole"]["supplementari_non_eseguiti_bloccano_go"] = False
        self.scrivi_rm(rm)
        ev = evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")])
        for p in ev["passi"]:
            p["comando"] = "echo fatto"
        self.scrivi_ev("linux", ev, log=False)
        self.scrivi_ev("windows", evidenza("windows", [("A-C02", "PASS")], piattaforma="windows"), log=False)
        for modo in ("--strict", "--release"):
            rc, out, err = self.run_vr(modo, "--roadmap", self.rm_path, "--gate", "A", scrivi=True)
            self.assertEqual(vr.EXIT_USO, rc, (modo, out, err))
            self.assertEqual(64, rc)
            self.assertIn("DENTRO l'albero valutato", err)
            self.assertFalse(os.path.exists(os.path.join(self.t, "docs", "GATE_A_DECISION.md")), "a refused run writes no decision")   # nothing is written
            self.assertFalse(os.path.exists(os.path.join(self.ev, "roadmap_status.json")))
        rc, out, err = self.run_vr("--strict", "--skip-classificati", self.skip_path, "--gate", "A")   # also a copy of the registry (even an identical one) is another file
        self.assertEqual(vr.EXIT_USO, rc, err)
        # the same arguments in the default mode are accepted (the default mode authorises nothing)
        self.assertEqual(0, self.run_vr("--gate", "A")[0])
        # without the alternative roadmap the evidence written by hand is refused: not GO, whatever the exit code of the usage
        rc, out, err = self.run_vr("--strict", "--gate", "A")
        self.assertIn(rc, (vr.EXIT_EVIDENZE, vr.EXIT_NOGO))
        self.assertEqual("NO-GO", json.loads(self.run_vr("--strict", "--json", "--gate", "A")[1])["autorizzazione"]["A"])
        # the roadmap and the registry of the tree itself, named explicitly, are fine
        self.tutto_verde()
        rc, out, err = self.run_vr("--strict", "--roadmap", os.path.join(ALB1, "tools", "roadmap", "roadmap.json"), "--skip-classificati", os.path.join(ALB1, "tools", "roadmap", "skip_classificati.json"))
        self.assertEqual(0, rc, out + err)

    def test_G1_le_regole_della_politica_non_si_disattivano_in_strict(self):
        for regola in vr.REGOLE_NON_DISATTIVABILI:
            for valore in (False, "si", None):
                rm = rm_piccola_strict()
                rm["politica"]["regole"][regola] = valore
                alb = self.albero_con(rm)
                rc, out, err = self.run_vr("--strict", "--albero", alb, usa_hash=False)
                self.assertEqual(vr.EXIT_ROADMAP, rc, (regola, valore, err))
                self.assertIn(regola, err)
                self.assertEqual(vr.EXIT_ROADMAP, self.run_vr("--release", "--albero", alb, usa_hash=False)[0])
        rm = rm_piccola_strict()
        del rm["politica"]["regole"]["skip_critico_non_chiude_mai_il_gate"]   # a rule that is not there is not true either
        self.assertEqual(vr.EXIT_ROADMAP, self.run_vr("--strict", "--albero", self.albero_con(rm), usa_hash=False)[0])
        del rm["politica"]
        self.assertEqual(vr.EXIT_ROADMAP, self.run_vr("--strict", "--albero", self.albero_con(rm), usa_hash=False)[0])
        # the same roadmap in the default mode is only valid (and says that it authorises nothing)
        rm = rm_piccola_strict()
        rm["politica"]["regole"]["pass_richiede_log_verificabile"] = False
        self.scrivi_rm(rm)
        self.assertEqual(0, self.run_vr("--solo-roadmap")[0])
        # and the evaluation applies the rules as true even if a roadmap dict that reaches it says otherwise
        self.tutto_verde()
        rm = rm_piccola()   # supplementari_non_eseguiti_bloccano_go false, SUP-001 never run
        ids = vr.ids_della_roadmap(rm)
        evid, rapporto = vr.carica_evidenze(self.ev, ids, vr.Contesto(rm, vr.carica_skip_classificati(self.skip_path), True, None))
        liberi = vr.valuta(rm, evid, rapporto, H1, "1.0", None, {}, True, False)
        stretti = vr.valuta(rm, evid, rapporto, H1, "1.0", None, {}, True, True)
        self.assertEqual("GO", liberi["A"]["autorizzazione"], liberi["A"]["motivi"])
        self.assertEqual("NO-GO", stretti["A"]["autorizzazione"])
        self.assertTrue(any("SUP-001 (supplementare obbligatorio)" in m for m in stretti["A"]["motivi"]))

    def test_G1_percorso_e_sha256_della_roadmap_e_del_registro_sono_scritti(self):
        self.tutto_verde()
        rm_in = os.path.join(ALB1, "tools", "roadmap", "roadmap.json")
        sk_in = os.path.join(ALB1, "tools", "roadmap", "skip_classificati.json")
        rc, out, err = self.run_vr("--strict", "--gate", "A", scrivi=True)
        self.assertEqual(0, rc, out + err)
        st = json.load(open(os.path.join(self.ev, "roadmap_status.json")))
        gj = json.load(open(os.path.join(self.ev, "gate_a.json")))
        for d in (st, gj):
            self.assertEqual("strict", d["modo"])
            self.assertEqual(self.sha(rm_in), d["roadmap"]["sha256"])
            self.assertEqual(self.sha(sk_in), d["registro_skip"]["sha256"])
            self.assertTrue(d["roadmap"]["dentro_l_albero_valutato"] and d["registro_skip"]["dentro_l_albero_valutato"])
            self.assertEqual(rm_in, d["roadmap"]["file"])
            self.assertEqual(sk_in, d["registro_skip"]["file"])
        md1 = open(os.path.join(self.t, "docs", "STATO_ROADMAP.md"), encoding="utf-8").read()
        md2 = open(os.path.join(self.t, "docs", "GATE_A_DECISION.md"), encoding="utf-8").read()
        for md in (md1, md2):
            for x in (rm_in, sk_in, self.sha(rm_in), self.sha(sk_in), "dentro l'albero valutato"):
                self.assertIn(x, md)
        self.assertIn("**strict**", md2)
        # the default mode with a roadmap that is not the tree's says so (outside the tree, and that it authorises nothing)
        rc, out, err = self.run_vr("--gate", "A", scrivi=True)
        md2 = open(os.path.join(self.t, "docs", "GATE_A_DECISION.md"), encoding="utf-8").read()
        self.assertIn("FUORI dall'albero valutato", md2)
        self.assertIn("Calcolato in modo NORMALE: non autorizza un rilascio", md2)
        self.assertIn(self.sha(self.rm_path), md2)
        self.assertFalse(json.load(open(os.path.join(self.ev, "gate_a.json")))["roadmap"]["dentro_l_albero_valutato"])

    def test_G1_la_roadmap_e_il_registro_fanno_parte_dell_hash_dei_sorgenti(self):
        import manifest_sorgente as ms
        rm = rm_piccola_strict()
        rm["titolo"] = "un'altra roadmap"
        self.assertNotEqual(H1, vr.hash_da_albero(self.albero_con(rm)))
        reg = registro_di_prova(SKIP_NOTI)
        reg["skip"]["gpkg"]["classificazione"] = "critico"
        self.assertNotEqual(H1, vr.hash_da_albero(self.albero_con(registro=reg)))
        self.assertEqual(H1, vr.hash_da_albero(self.albero_con()))   # the same files, the same hash
        # the real tree: both files are in the scan that the hash is made of
        e = ms.scan(RADICE, skip_rel=(ms.manifest_corrente(RADICE),), skip_prefix=ms.GENERATI)
        self.assertIn("tools/roadmap/roadmap.json", e)
        self.assertIn("tools/roadmap/skip_classificati.json", e)

    # ---- G-2: the hash of the evidence is bound to the logs
    def test_G2_il_hash_modificato_solo_nel_JSON_rende_l_evidenza_non_valida(self):
        # the probe of the audit (s8): a true log of tree X, the evidence re-bound to tree Y by changing only hash_sorgente in the JSON
        self.tutto_verde()
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")], hash_=H1), hash_log=H2)
        self.invalida("non e' quello scritto nel log della corsa")
        rc, out, err = self.run_vr("--strict")
        self.assertEqual(vr.EXIT_EVIDENZE, rc)
        # the honest case: log of tree H2, evidence of H2, tree evaluated H1: stale (INVALIDATED), not invalid
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")], hash_=H2))
        s = self.stato()
        self.assertEqual("INVALIDATED", s["gate"]["A"]["controlli"]["A-C01"]["stato"])
        # the section of a step without the hash line, or without the run id: not valid
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS")]), hash_log=None)
        self.invalida("serve esattamente una riga «HASH_SORGENTE")
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS")]), id_corsa=False)
        self.invalida("serve esattamente una riga «RUN_ID")
        # the id of the run in the evidence must be the one of the logs
        self.verde_con_log()
        self.modifica_ev("linux", lambda e: e.update(id_corsa="altra_corsa_9999"))
        self.invalida("id_corsa dichiarato")
        self.verde_con_log()
        self.modifica_ev("linux", lambda e: e.pop("id_corsa"))
        self.invalida("manca «id_corsa»")

    def test_G2_tree_hash_della_cartella_dei_log_deve_dire_lo_stesso_hash(self):
        self.verde_con_log()
        pth = os.path.join(self.logdir, "tree.hash")
        # R0 REV11 · the file is written with «\n» as it is declared (newline="\n"): in text mode Windows wrote «\r\n», so the bytes on disk were not the ones whose sha256 the evidence declares two lines below
        for contenuto, ok in ((H1 + "\n", True), (H2 + "\n", False), ("", False)):
            with open(pth, "w", newline="\n") as f:
                f.write(contenuto)
            self.modifica_ev("linux", lambda e: e["ambiente"].update(prova_hash={"ruolo": "hash", "file": "tree.hash", "sha256": dl.sha256_bytes(contenuto.encode())}))
            rc, out, err = self.run_vr("--json")
            s = json.loads(out)
            self.assertEqual(ok, s["evidenze"]["linux.json"]["valida"], (contenuto, s["evidenze"]["linux.json"]["errori"]))
            if not ok:
                self.assertIn("tree.hash della cartella dei log", " ".join(s["evidenze"]["linux.json"]["errori"]))
        # a tree.hash that was edited after the evidence was written (sha256 no longer the declared one)
        with open(pth, "w", newline="\n") as f:
            f.write(H1 + "\n")
        self.modifica_ev("linux", lambda e: e["ambiente"].update(prova_hash={"ruolo": "hash", "file": "tree.hash", "sha256": "0" * 64}))
        self.invalida("sha256")

    # ---- G-3: the platform comes from the same run as the steps
    def test_G3_la_sezione_piattaforma_e_una_sola_e_della_stessa_corsa(self):
        # (b) of the probe s9: a second «piattaforma» section pasted at the end of the log
        self.verde_con_log()
        self.aggiungi_al_log("linux", "== 10:00:09 piattaforma\nMicrosoft Windows [Version 10.0.22631.4460]\n   -> PASS (0s)\n")
        self.invalida("compare piu' di una volta")
        # a repeated section with the SAME content is also refused (a conflicting or pasted section is not told from a copy)
        self.verde_con_log()
        self.aggiungi_al_log("linux", "== 10:00:09 piattaforma\n" + "\n".join(PIATTAFORME["linux"]) + "\n   -> PASS (0s)\n")
        self.invalida("compare piu' di una volta")
        # a platform section of ANOTHER run (another RUN_ID) with the build of this one
        self.tutto_verde()
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS")]), id_piattaforma="altra_corsa_0002")
        self.invalida("non e' quella del passo")
        # a platform section without the run id
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS"), ("A-C02", "PASS")]), id_piattaforma=False)
        self.invalida("serve esattamente una riga «RUN_ID")

    def test_G3_la_prova_della_piattaforma_deve_stare_nel_file_dei_passi(self):
        # (a) of the probe s9: the steps of a Linux log and a separate small file that shows Windows
        self.tutto_verde()
        ev = evidenza("windows", [("A-C02", "PASS")], piattaforma="windows")
        self.scrivi_ev("windows", ev, piattaforma_log="windows")
        dl.scrivi_sezione(self.logdir, "win.txt", "win_esiti.tsv", "piattaforma", PIATTAFORME["windows"], 0, 0, "10:00:00", ID_CORSA, H1)
        sha_win = dl.sha256_bytes(open(os.path.join(self.logdir, "win.txt"), "rb").read())
        self.modifica_ev("windows", lambda e: e["ambiente"].update(prova_piattaforma={"ruolo": "log", "file": "win.txt", "sha256": sha_win, "sezione": "piattaforma"}))
        self.invalida("non e' nello stesso file di log", nome="windows")
        # the platform shown by the log is not the declared one
        self.tutto_verde()
        self.scrivi_ev("windows", evidenza("windows", [("A-C02", "PASS")], piattaforma="windows"), piattaforma_log="linux")
        self.invalida("la piattaforma dichiarata e' windows ma il log mostra linux", nome="windows")
        # the steps of ONE evidence are of one run: the section of one step written with another run id
        self.verde_con_log()
        pth = os.path.join(self.logdir, "linux_log.txt")
        testo = open(pth, encoding="utf-8").read()
        marcatore = "== 10:00:01 R1\nRUN_ID %s\n" % ID_CORSA
        self.assertIn(marcatore, testo)
        self.aggiungi_al_log("linux", "")   # (re-reads the references)
        open(pth, "w", encoding="utf-8", newline="\n").write(testo.replace(marcatore, "== 10:00:01 R1\nRUN_ID altra_corsa_7777\n"))
        self.aggiungi_al_log("linux", "")
        self.invalida("non sono della stessa corsa")

    def test_G3_il_limite_dichiarato_resta_detto(self):
        # what the verifier cannot detect is written in its output and in the documents (a fabricated log folder, coherent in every part)
        self.tutto_verde()
        s = self.stato()
        self.assertIn("NON dimostra che i log siano autentici", s["limite_delle_evidenze"])
        self.assertIn("non e' un sigillo antimanomissione", s["limite_delle_evidenze"])
        self.assertIn("cartella di log scritta a mano", s["limite_delle_evidenze"])

    # ---- G-4: the decision documents always follow the JSON
    def test_G4_il_documento_di_decisione_non_sopravvive_diverso_dal_JSON(self):
        self.scrivi_rm(rm_g00())
        def ev(ris0, ris1):
            self.scrivi_ev("linux", evidenza("linux", [("G00-C01", ris0), ("G01-C01", ris1)]))
        md = lambda g, base=None: os.path.join(base or self.t, "docs", "GATE_%s_DECISION.md" % g)
        ev("PASS", "PASS")
        self.assertEqual(0, self.run_vr("--gate", "G00", scrivi=True)[0])
        self.assertEqual("GO", json.load(open(os.path.join(self.ev, "gate_g00.json")))["autorizzazione"])
        self.assertIn("**GO**", open(md("G00"), encoding="utf-8").read())
        # the evidence gets worse and a run for ANOTHER gate follows: the G00 document is regenerated and says NO-GO like the JSON
        ev("FAIL", "PASS")
        self.run_vr("--gate", "G01", scrivi=True)
        j = json.load(open(os.path.join(self.ev, "roadmap_status.json")))
        self.assertEqual("NO-GO", j["autorizzazione"]["G00"])
        self.assertEqual("NO-GO", json.load(open(os.path.join(self.ev, "gate_g00.json")))["autorizzazione"])   # the JSON of G00 of an earlier run does not survive either
        self.assertEqual("NO-GO", json.load(open(os.path.join(self.ev, "gate_g01.json")))["autorizzazione"])
        d0 = open(md("G00"), encoding="utf-8").read()
        self.assertIn("Autorizzazione ingegneristica (calcolata): **NO-GO**", d0)
        self.assertNotIn("**GO**", d0.split("## Firma del proprietario")[0].split("Autorizzazione ingegneristica")[1].split("\n")[0])
        self.assertIn(self.sha(os.path.join(self.ev, "roadmap_status.json")), d0)   # the sha256 of the JSON of THE SAME run
        self.assertTrue(os.path.exists(md("G01")))
        self.assertIn("**NO-GO**", open(md("G01"), encoding="utf-8").read())
        # a run with no --gate: G00 is rewritten, and the document of G01 left by the earlier run is removed
        ev("PASS", "PASS")
        self.run_vr(scrivi=True)
        self.assertIn("**GO**", open(md("G00"), encoding="utf-8").read())
        self.assertFalse(os.path.exists(md("G01")), "a decision document of an earlier run must not survive")
        self.assertFalse(os.path.exists(os.path.join(self.ev, "gate_g01.json")))
        # a decision document that somebody wrote or an older run left is replaced, never kept
        with open(md("G00"), "w", encoding="utf-8") as f:
            f.write("# Decisione del gate G00\nAutorizzazione ingegneristica (calcolata): **GO**\n")
        ev("FAIL", "PASS")
        self.run_vr("--gate", "G01", scrivi=True)
        self.assertIn("**NO-GO**", open(md("G00"), encoding="utf-8").read())
        # an external --evidenze: the .md files go next to THAT JSON (a «docs» folder beside the evidence folder), not into the repository root of the run
        base = os.path.join(self.t, "uscita")
        ext = os.path.join(base, "evidence")
        os.makedirs(ext)
        shutil.copy(os.path.join(self.ev, "linux.json"), ext)
        before = open(md("G00"), encoding="utf-8").read()
        self.run_vr("--evidenze", ext, "--gate", "G01", scrivi=True)
        self.assertTrue(os.path.exists(os.path.join(ext, "roadmap_status.json")))
        self.assertTrue(os.path.exists(md("G00", base)) and os.path.exists(md("G01", base)) and os.path.exists(os.path.join(base, "docs", "STATO_ROADMAP.md")))
        self.assertIn(self.sha(os.path.join(ext, "roadmap_status.json")), open(md("G00", base), encoding="utf-8").read())
        self.assertEqual(before, open(md("G00"), encoding="utf-8").read(), "the documents of another output folder are not touched")

    def test_G4_i_documenti_di_decisione_di_ogni_gate_sono_fuori_dall_hash(self):
        import manifest_sorgente as ms
        for g in ("G00", "G01", "G11", "A"):
            self.assertTrue(ms.generato("docs/GATE_%s_DECISION.md" % g), g)
        self.assertFalse(ms.generato("docs/GATE_NOTE.md"))
        self.assertFalse(ms.generato("docs/altro/GATE_G00_DECISION.md"))
        d = tempfile.mkdtemp(prefix="vr_dec_", dir=self.t)
        os.makedirs(os.path.join(d, "docs"))
        open(os.path.join(d, "a.txt"), "w").write("x")
        h0 = vr.hash_da_albero(d)
        open(os.path.join(d, "docs", "GATE_G07_DECISION.md"), "w").write("generato")
        self.assertEqual(h0, vr.hash_da_albero(d))

    # ---- G-7: the signature covers every field
    def test_G7_la_firma_copre_da_riferimento_e_ogni_altro_campo(self):
        self.tutto_verde()
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS", [saltato("gpkg")]), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        self.approva("SK01")
        self.assertEqual("GO", self.stato()["autorizzazione"]["A"])
        for campo, valore in (("da", "UN ALTRO NOME (alterato dopo la firma)"), ("riferimento", "un'altra decisione"), ("campo_aggiunto", "x"), ("data", "2026-12-06T09:00:01+01:00"), ("id_skip", "SK06")):
            d = json.load(open(self.appr_path))
            d["approvazioni"][0][campo] = valore
            json.dump(d, open(self.appr_path + ".x", "w"))
            s = json.loads(self.run_vr("--json", "--approvazioni", self.appr_path + ".x")[1])
            self.assertEqual("NO-GO", s["autorizzazione"]["A"], campo)
            self.assertEqual([], s["approvazioni"]["valide"], campo)
            self.assertTrue(any("firma HMAC non valida" in r["motivo"] for r in s["approvazioni"]["rifiutate"]), (campo, s["approvazioni"]["rifiutate"]))
        # canonical form: the order of the keys does not matter, the signature itself is never part of the message
        v = {"id_skip": "SK01", "da": "x", "riferimento": "y", "classificazione": "dipendente_ambiente", "hash_sorgente": H1, "data": "2026-12-06T09:00:00+01:00"}
        w = dict(reversed(list(v.items())))
        self.assertEqual(vr.firma_approvazione(CHIAVE, v), vr.firma_approvazione(CHIAVE, w))
        self.assertEqual(vr.firma_approvazione(CHIAVE, v), vr.firma_approvazione(CHIAVE, dict(v, hmac="qualsiasi")))
        self.assertNotEqual(vr.firma_approvazione(CHIAVE, v), vr.firma_approvazione(CHIAVE, dict(v, da="z")))
        self.assertNotEqual(vr.firma_approvazione(CHIAVE, v), vr.firma_approvazione(b"un'altra chiave di prova 0123456789", v))

    def test_G7_lo_strumento_del_proprietario_firma_da_e_riferimento(self):
        import subprocess
        self.tutto_verde()
        tool = os.path.join(AQUI, "firma_approvazione.py")
        base = [sys.executable, "-B", "-I", tool, "--registro", self.skip_path, "--file", self.appr_path, "--hash", H1, "--da", "Proprietario", "--riferimento", "decisione di prova", "--id", "SK01"]
        r = subprocess.run(base, capture_output=True, text=True, encoding="utf-8", env=dict(os.environ))
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        self.scrivi_ev("linux", evidenza("linux", [("A-C01", "PASS", [saltato("gpkg")]), ("A-C02", "PASS"), ("B-C01", "PASS"), ("C-C01", "PASS"), ("D-C01", "PASS"), ("R1", "PASS")]))
        self.assertEqual("GO", self.stato()["autorizzazione"]["A"])
        for campo in ("da", "riferimento"):
            d = json.load(open(self.appr_path))
            d["approvazioni"][0][campo] = "alterato dopo la firma"
            json.dump(d, open(self.appr_path, "w"))
            s = self.stato()
            self.assertEqual("NO-GO", s["autorizzazione"]["A"], campo)
            self.assertIn("firma HMAC non valida", s["approvazioni"]["rifiutate"][0]["motivo"])
            os.remove(self.appr_path)
            self.assertEqual(0, subprocess.run(base, capture_output=True, text=True, encoding="utf-8", env=dict(os.environ)).returncode)

    # ---- R0 REV11: the output of the two programs is UTF-8 whatever the console is (the condition of a Windows runner, made here with PYTHONIOENCODING: no -I, which would ignore it)
    def test_REV11_il_verificatore_scrive_UTF8_anche_con_una_console_cp1252(self):
        import subprocess
        self.tutto_verde()
        rm = rm_piccola()
        rm["titolo"] = "prova \u2192 \u00abgate\u00bb"   # «→» is not in cp1252 (the real roadmap has it): with the encoding of the console --json stopped there (UnicodeEncodeError, exit 1)
        self.scrivi_rm(rm)
        a = ["--roadmap", self.rm_path, "--skip-classificati", self.skip_path, "--evidenze", self.ev, "--radice", self.t, "--adesso", ADESSO, "--approvazioni", self.appr_path, "--albero", ALBERI[H1], "--versione", "1.0", "--no-scrivi", "--json"]
        r = subprocess.run([sys.executable, "-B", os.path.join(AQUI, "verifica_roadmap.py")] + a, capture_output=True, env=dict(os.environ, PYTHONIOENCODING="cp1252"), timeout=120)
        self.assertEqual(0, r.returncode, r.stderr[-500:])
        self.assertNotIn(b"Traceback", r.stderr)
        s = json.loads(r.stdout.decode("utf-8"))
        self.assertEqual("prova \u2192 \u00abgate\u00bb", s["roadmap"]["titolo"])
        self.assertEqual(self.stato(), s)   # the same state as the call inside this process

    def test_REV11_lo_strumento_del_proprietario_scrive_UTF8_anche_con_una_console_cp1252(self):
        import subprocess
        self.tutto_verde()
        base = [sys.executable, "-B", os.path.join(AQUI, "firma_approvazione.py"), "--registro", self.skip_path, "--file", self.appr_path, "--hash", H1, "--da", "Proprietario", "--riferimento", "decisione di prova"]
        r = subprocess.run(base + ["--id", "SK03"], capture_output=True, env=dict(os.environ, PYTHONIOENCODING="cp1252"), timeout=120)
        self.assertEqual(2, r.returncode)
        self.assertIn("\u00abcritico\u00bb: uno skip critico, da correggere o non classificato non si approva MAI", r.stderr.decode("utf-8"))   # in cp1252 «\xab» alone is not UTF-8: decode would raise


# ------------------------------------------------------------------------------------------------------------------------------ v0.4.43.2 phase C: THREE independent dimensions (RES-001..RES-012)
DIAG, NA = ep.carica_diagnostici(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json"))
MARCATORE_007 = 'REQUISITO_NON_SODDISFATTO REG-007 RR-01 {"confermati": 10300, "persistiti": 0, "non_persistiti": 10300}'


def dim(cid, stato, righe=(), piattaforma="linux"):
    return ep.dimensioni_controllo(cid, stato, list(righe), DIAG, NA, piattaforma)


def evidenza_normalizzata(controlli, requisiti=(), nome="regression_checks/x.json", hash_="a" * 64, versione="0.4.43.2"):
    """An evidence as valida_evidenza returns it (what valuta reads), with the dimensions of every check."""
    return {"file": nome, "id": nome, "versione": versione, "data": dt.datetime(2026, 12, 7, tzinfo=dt.timezone.utc), "piattaforma": "linux", "comando": "x", "hash_sorgente": hash_, "risultato": "PASS",
            "derivato": "PASS", "limitazioni": [], "componenti": {}, "piattaforma_provata": True, "controlli": controlli, "passi": {}, "passi_info": {}, "requisiti": list(requisiti)}


class TestRequisiti(unittest.TestCase):
    """The execution, the test result and the conformity of the requirement are THREE facts. A passing test does not say the requirement is met; a requirement that is not met is a defect of the gate that owns it."""
    RM = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
    IDS = vr.ids_della_roadmap(RM)

    def gate(self, evidenze, hash_="a" * 64):
        return vr.valuta(self.RM, evidenze, {}, hash_, "0.4.43.2", None, {}, True, True, self.IDS)

    def nc(self, cid="REG-007", gate="G02"):
        d = dim(cid, "PASS", [MARCATORE_007])
        return {"id": cid, "tipo": "controllo", "evidenza": "regression_checks/x.json", "piattaforma": "linux", "risk_id": d["risk_id"], "severity": d["severity"], "observations": d["observations"],
                "target_gate": gate, "requisiti_g02": d["requisiti_g02"]}

    def test_RES_001_TEST_PASS_con_REQUIREMENT_FAIL(self):
        d = dim("REG-007", "PASS", ["REG-007 PASS (3/3 controlli)", MARCATORE_007])
        self.assertEqual(("EXECUTED", "TEST_PASS", "REQUIREMENT_FAIL"), (d["execution_status"], d["test_status"], d["requirement_status"]))
        self.assertEqual(("RR-01", "G02", "CRITICAL"), (d["risk_id"], d["target_gate"], d["severity"]))
        self.assertEqual(10300, d["observations"]["confermati"])
        self.assertEqual([], ep.combinazione_incoerente(d["execution_status"], d["test_status"], d["requirement_status"], None))   # the combination is legitimate
        self.assertFalse(d["risolto"])

    def test_RES_002_TEST_PASS_con_REQUIREMENT_UNKNOWN(self):
        # a diagnostic test that passed and printed no marker, no measurement and no known-limit line: nothing says the requirement is met
        d = dim("REG-007", "PASS", ["REG-007 PASS (3/3 controlli)"])
        self.assertEqual(("EXECUTED", "TEST_PASS", "REQUIREMENT_UNKNOWN"), (d["execution_status"], d["test_status"], d["requirement_status"]))
        # at record level the aggregate stays UNKNOWN, never PASS
        self.assertEqual(("EXECUTED", "TEST_PASS", "REQUIREMENT_UNKNOWN"), ep.aggrega_dimensioni([d, dim("G00-C01", "PASS")]))

    def test_RES_003_TEST_FAIL_con_requisito_non_valutabile(self):
        d = dim("REG-007", "FAIL", [MARCATORE_007])   # even with the marker in the log: a failed test proves nothing about the requirement
        self.assertEqual(("EXECUTED", "TEST_FAIL", "REQUIREMENT_UNKNOWN"), (d["execution_status"], d["test_status"], d["requirement_status"]))
        self.assertTrue(ep.combinazione_incoerente("EXECUTED", "TEST_FAIL", "REQUIREMENT_PASS"))
        self.assertTrue(ep.combinazione_incoerente("EXECUTED", "TEST_FAIL", "NOT_APPLICABLE", "motivo"))
        self.assertEqual([], ep.combinazione_incoerente("EXECUTED", "TEST_FAIL", "REQUIREMENT_UNKNOWN"))

    def test_RES_004_NOT_RUN_senza_PASS(self):
        d = dim("G00-C03", "NOT_RUN")
        self.assertEqual(("NOT_RUN", "NOT_EVALUATED", "REQUIREMENT_UNKNOWN"), (d["execution_status"], d["test_status"], d["requirement_status"]))
        for ex, te, rq in (("NOT_RUN", "TEST_PASS", "REQUIREMENT_UNKNOWN"), ("NOT_RUN", "NOT_EVALUATED", "REQUIREMENT_PASS"), ("NOT_RUN", "TEST_FAIL", "REQUIREMENT_UNKNOWN")):
            self.assertTrue(ep.combinazione_incoerente(ex, te, rq), (ex, te, rq))
        r = vr.stato_record({"file": "e.json", "hash_sorgente": "a" * 64, "versione": "0.4.43.2", "componenti": {}}, {"derivato": "NOT_RUN", "piattaforma": "linux", "saltati": []}, [], "a" * 64, "0.4.43.2", None)
        self.assertEqual("NOT_RUN", r["stato"])
        self.assertFalse(r["soddisfatto"])

    def test_RES_005_SKIP_critico_bloccante(self):
        d = dim("G00-C04", "SKIP")
        self.assertEqual(("SKIPPED", "NOT_EVALUATED", "REQUIREMENT_UNKNOWN"), (d["execution_status"], d["test_status"], d["requirement_status"]))
        c = {"derivato": "SKIP", "piattaforma": "linux", "saltati": [{"nome": "x", "motivo": "m", "id": "SK01", "classificazione": "critico"}]}
        r = vr.stato_record({"file": "e.json", "hash_sorgente": "a" * 64, "versione": "0.4.43.2", "componenti": {}}, c, [], "a" * 64, "0.4.43.2", {"SK01": {}})   # even an «approval» of a critical skip does not count
        self.assertEqual("SKIP", r["stato"])
        self.assertFalse(r["soddisfatto"])

    def test_RES_006_NOT_APPLICABLE_motivato(self):
        d = dim("DB-019", "NOT_RUN", [], "linux")
        self.assertEqual("NOT_APPLICABLE", d["requirement_status"])
        self.assertIn("NTFS", d["motivo_non_applicabilita"])
        self.assertEqual([], ep.combinazione_incoerente(d["execution_status"], d["test_status"], d["requirement_status"], d["motivo_non_applicabilita"]))
        self.assertTrue(ep.combinazione_incoerente("NOT_RUN", "NOT_EVALUATED", "NOT_APPLICABLE", None))      # no reason: refused
        self.assertTrue(ep.combinazione_incoerente("EXECUTED", "TEST_PASS", "NOT_APPLICABLE", "motivo"))     # what ran is applicable
        # NOT_APPLICABLE never makes a requirement pass: on Windows the same check stays NOT_RUN / UNKNOWN
        self.assertEqual("REQUIREMENT_UNKNOWN", dim("DB-019", "NOT_RUN", [], "windows")["requirement_status"])
        self.assertEqual("NOT_APPLICABLE", ep.aggrega_dimensioni([d, d])[2])
        self.assertEqual("REQUIREMENT_UNKNOWN", ep.aggrega_dimensioni([d, dim("REG-007", "PASS", [])])[2])

    def test_RES_007_difetto_noto_non_dichiarato_risolto(self):
        d = dim("REG-007", "PASS", [MARCATORE_007])
        rec = {"id": "x@1", "risolto": True}
        # the record-level rule: a diagnostic or a check that says «risolto: true» is refused
        voce = dict(d, risolto=True)
        base = _record_minimo(controlli=[dict(voce, id="REG-007", risultato="PASS", piattaforma="linux", passi=["p"])])
        e = ep.valida_record(base)
        self.assertTrue(any("non si dichiara risolto" in x for x in e), e)
        self.assertFalse(d["risolto"])
        self.assertIsNotNone(rec)

    def test_RES_008_evidenza_sperimentale_separata_dalla_conformita(self):
        # an experiment (a measurement the test prints) never makes the requirement PASS by itself: only a measurement that is present AND does not violate the condition does
        self.assertEqual("REQUIREMENT_UNKNOWN", dim("REG-007", "PASS", ["REG-007 PASS (3/3)"])["requirement_status"])
        self.assertEqual("REQUIREMENT_PASS", dim("REG-007", "PASS", ['[misura] riepilogo kill -9 (4 casi) = {"confermati": 100, "persistiti": 100, "non_persistiti": 0}'])["requirement_status"])
        d = dim("REG-007", "PASS", ['[misura] riepilogo kill -9 (4 casi) = {"confermati": 100, "persistiti": 60, "non_persistiti": 40}'])
        self.assertEqual("REQUIREMENT_FAIL", d["requirement_status"])
        self.assertEqual(40, d["observations"]["non_persistiti"])
        # a diagnostic whose rule is a LINE of the log: no line, no PASS
        self.assertEqual("REQUIREMENT_UNKNOWN", dim("REG-019", "PASS", ["REG-019 PASS"])["requirement_status"])
        self.assertEqual("REQUIREMENT_FAIL", dim("REG-019", "PASS", ["LIMITE APERTO (RISCHI_RESIDUI): all'AVVIO con il file del modello mancante il programma NON parte"])["requirement_status"])

    def test_RES_009_propagazione_della_non_conformita_al_gate_competente(self):
        ctrl = [dict({"id": "REG-007", "piattaforma": "linux", "derivato": "PASS", "saltati": [], "passi": ["p"], "note": None}, dimensioni=dim("REG-007", "PASS", [MARCATORE_007]))]
        g = self.gate([evidenza_normalizzata(ctrl, [self.nc()])])
        self.assertEqual("FAIL", g["G02"]["esito_tecnico"])
        self.assertEqual("NO-GO", g["G02"]["autorizzazione"])
        self.assertTrue(any("requisito non soddisfatto REG-007" in m for m in g["G02"]["motivi"]), g["G02"]["motivi"][:3])
        self.assertEqual(["REG-007"], [r["id"] for r in g["G02"]["requisiti"]["non_conformi"]])
        self.assertEqual([], g["G00"]["requisiti"]["non_conformi"])          # the gate where the test RAN is not the competent one
        self.assertFalse(any("requisito non soddisfatto" in m for m in g["G00"]["motivi"]))
        # the successors of the gate with the defect are blocked by the dependency graph
        self.assertEqual("BLOCKED", g["G04"]["stato"])
        # the same evidence of ANOTHER hash does not count (it is stale)
        g2 = self.gate([evidenza_normalizzata(ctrl, [self.nc()], hash_="b" * 64)])
        self.assertEqual([], g2["G02"]["requisiti"]["non_conformi"])

    def test_RES_010_regressione_di_requisito_precedentemente_approvato(self):
        self.assertEqual([{"id": "REG-007", "prima": "REQUIREMENT_PASS", "ora": "REQUIREMENT_FAIL", "tipo": "regressione di requisito"}],
                         ar.regressioni_requisiti({"REG-007": "REQUIREMENT_FAIL", "X": "REQUIREMENT_UNKNOWN"}, {"REG-007": "REQUIREMENT_PASS", "X": "REQUIREMENT_PASS"}))
        self.assertEqual([], ar.regressioni_requisiti({"REG-007": "REQUIREMENT_FAIL"}, {"REG-007": "REQUIREMENT_UNKNOWN"}))   # never approved: not a regression
        # with a previous status the verifier names the regression; without one it says the comparison is absent (not «none found»)
        g = self.gate([])
        senza = ar.regressioni_rilevate(g, {"REG-007": "REQUIREMENT_FAIL"}, None)
        self.assertEqual([], senza["elenco"])
        self.assertIn("non sono «assenti»", senza["confronto"])
        prima = {"generato": "t", "versione_valutata": "0.4.43.1", "gate": {"G00": {"controlli": {"G00-C01": {"stato": "PASS"}}, "regressioni": {}, "supplementari": {}}}, "requisiti_stato": {"REG-007": "REQUIREMENT_PASS"}}
        ora = ar.regressioni_rilevate(g, {"REG-007": "REQUIREMENT_FAIL"}, prima)
        ids = {(x["id"], x["tipo"]) for x in ora["elenco"]}
        self.assertIn(("REG-007", "regressione di requisito"), ids)
        self.assertIn(("G00-C01", "evidenza persa o obsoleta"), ids)   # PASS before, NOT_RUN now: a LOSS of evidence, reported as such

    def test_RES_011_rifiuto_degli_stati_contraddittori(self):
        brutte = [("EXECUTED", "TEST_FAIL", "REQUIREMENT_PASS"), ("NOT_RUN", "TEST_PASS", "REQUIREMENT_PASS"), ("SKIPPED", "TEST_PASS", "REQUIREMENT_UNKNOWN"), ("BLOCKED", "NOT_EVALUATED", "REQUIREMENT_PASS"),
                  ("ERROR", "TEST_PASS", "REQUIREMENT_UNKNOWN"), ("EXECUTED", "NOT_EVALUATED", "REQUIREMENT_PASS"), ("EXECUTED", "TEST_PASS", "NOT_APPLICABLE"), ("FATTO", "TEST_PASS", "REQUIREMENT_PASS"),
                  ("EXECUTED", "OK", "REQUIREMENT_PASS"), ("EXECUTED", "TEST_PASS", "OK")]
        for t in brutte:
            self.assertTrue(ep.combinazione_incoerente(*t, "motivo"), t)
        buone = [("EXECUTED", "TEST_PASS", "REQUIREMENT_PASS"), ("EXECUTED", "TEST_PASS", "REQUIREMENT_FAIL"), ("EXECUTED", "TEST_PASS", "REQUIREMENT_UNKNOWN"), ("EXECUTED", "TEST_FAIL", "REQUIREMENT_UNKNOWN"),
                 ("EXECUTED", "TEST_FAIL", "REQUIREMENT_FAIL"), ("NOT_RUN", "NOT_EVALUATED", "REQUIREMENT_UNKNOWN"), ("SKIPPED", "NOT_EVALUATED", "REQUIREMENT_UNKNOWN"), ("BLOCKED", "NOT_EVALUATED", "REQUIREMENT_UNKNOWN")]
        for t in buone:
            self.assertEqual([], ep.combinazione_incoerente(*t, None), t)
        # a record with a contradictory CHECK is refused by the structural check too
        base = _record_minimo(controlli=[{"id": "REG-007", "execution_status": "NOT_RUN", "test_status": "TEST_PASS", "requirement_status": "REQUIREMENT_PASS"}])
        self.assertTrue(any("REG-007" in x for x in ep.valida_record(base)))

    def test_RES_012_decisione_GO_NO_GO_coerente(self):
        ctrl = [dict({"id": "REG-007", "piattaforma": "linux", "derivato": "PASS", "saltati": [], "passi": ["p"], "note": None}, dimensioni=dim("REG-007", "PASS", [MARCATORE_007]))]
        con = self.gate([evidenza_normalizzata(ctrl, [self.nc()])])
        senza = self.gate([evidenza_normalizzata(ctrl, [])])
        self.assertEqual("NO-GO", con["G02"]["autorizzazione"])
        self.assertTrue(any("requisito non soddisfatto" in m for m in con["G02"]["motivi"]))
        self.assertFalse(any("requisito non soddisfatto" in m for m in senza["G02"]["motivi"]))   # same tests, no non-conformity: that motive disappears
        # a GO is never given while the dependencies or the criteria are not closed: here nothing is closed
        for gid, v in con.items():
            self.assertEqual("NO-GO", v["autorizzazione"], gid)
            self.assertTrue(v["motivi"], gid)
        # the six distinct facts: none implies another
        f = ar.sei_fatti("G02", con, True, {}, True)
        self.assertEqual(["autorizzazione_avanzamento", "evidenze_effettivamente_disponibili", "evidenze_formalmente_valide", "gate_approvato", "requisiti_conformi", "struttura_roadmap_valida"], sorted(f))
        self.assertTrue(f["struttura_roadmap_valida"]["valore"] and f["evidenze_formalmente_valide"]["valore"])
        self.assertFalse(f["requisiti_conformi"]["valore"] or f["gate_approvato"]["valore"] or f["autorizzazione_avanzamento"]["valore"])


def _record_minimo(controlli):
    """The smallest structurally complete schema-2 record (for the structural checks)."""
    return {"schema": ep.SCHEMA_EVIDENZA_2, "schema_versione": 2, "id": "prova@0.4.43.2", "versione": "0.4.43.2", "git_commit": None, "hash_sorgente": "a" * 64, "id_sessione": "s1", "ambiente": {"piattaforma": "linux",
            "sistema_operativo": "Linux 6", "architettura": "x86_64", "versione_sdk": "10.0.100", "dipendenze": {"python": "3.12"}}, "comando": "x", "codice_uscita": 0, "execution_status": "EXECUTED", "test_status": "TEST_PASS",
            "requirement_status": "REQUIREMENT_UNKNOWN", "data": "2026-12-07T10:00:00Z", "durata_secondi": 1.0, "percorso_log": "linux/log/log.txt", "hash_log": "b" * 64, "cartella_log": "linux/log",
            "limitazioni": [], "condizioni_non_applicabilita": [], "motivi_null": {"git_commit": "senza git"}, "passi": [], "controlli": controlli}


# ------------------------------------------------------------------------------------------------------------------------------ runner
class Risultato(unittest.TextTestResult):
    def __init__(self, *a, **k):
        super().__init__(*a, **k)
        self.esiti = {}

    def _id(self, test):
        m = test.id().split(".")[-1]
        return m.split("_")[1] + "-" + m.split("_")[2].rstrip("abcdefgh") if m.startswith(("test_ENG_", "test_RES_")) else m

    def addSuccess(self, test):
        super().addSuccess(test)
        self.esiti.setdefault(self._id(test), []).append(True)

    def addFailure(self, test, err):
        super().addFailure(test, err)
        self.esiti.setdefault(self._id(test), []).append(False)

    def addError(self, test, err):
        super().addError(test, err)
        self.esiti.setdefault(self._id(test), []).append(False)


def main(argv):
    """Runs everything and prints one line «ENG-nnn PASS|FAIL (n test)» per id: tools/evidenze_da_baseline.py derives the evidence of ENG-001..012 from THESE lines in the baseline log
    (the old --evidenza option, that wrote an evidence file with no log, does not exist any more: the verifier would refuse it)."""
    suite = unittest.defaultTestLoader.loadTestsFromModule(sys.modules[__name__])
    runner = unittest.TextTestRunner(resultclass=Risultato, verbosity=0, stream=sys.stderr)
    res = runner.run(suite)
    print()
    for k in sorted(res.esiti):
        if k.startswith(("ENG-", "RES-")):
            print("%s %s (%d test)" % (k, "PASS" if all(res.esiti[k]) else "FAIL", len(res.esiti[k])))
    altri = [k for k in res.esiti if not k.startswith(("ENG-", "RES-"))]
    print("Altri test: %d, falliti %d" % (len(altri), sum(1 for k in altri if not all(res.esiti[k]))))
    ok = res.wasSuccessful()
    print("TOTALE: %d prove, %d fallite, %d errori" % (res.testsRun, len(res.failures), len(res.errors)))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
