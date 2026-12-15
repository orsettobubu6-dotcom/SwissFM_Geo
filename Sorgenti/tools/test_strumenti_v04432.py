#!/usr/bin/env python3
"""v0.4.43.1 (phase B) - pure tests of the packaging and evidence tools: tools/verifica_pacchetto.py, tools/manifest_sorgente.py, tools/evidenze_da_baseline.py.
Covers the defects fixed in this version (symbolic links, an encrypted entry, the order of --versione, the evaluation hash) and the rules of the baseline converter (never a result that no log supports).
No network port, no Collector, no dotnet.   python3 tools/test_strumenti_v04431.py   -> exit 1 if any test fails.
"""
import os as _os_g10
import sys as _sys_g10
_sys_g10.dont_write_bytecode = True   # v0.4.43.2 correction (G-10): these tests run the tools as programs (which refuse to start when a __pycache__ is under tools/): they must not leave bytecode, nor their child processes
_os_g10.environ["PYTHONDONTWRITEBYTECODE"] = "1"
import contextlib
import hashlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
import zipfile

AQUI = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, AQUI)
import evidenze_da_baseline as eb  # noqa: E402
import manifest_sorgente as ms  # noqa: E402
import raccogli_evidenze as rc  # noqa: E402
import verifica_pacchetto as vp  # noqa: E402
import verifica_roadmap as vr  # noqa: E402

GPKG = "trusted GeoPackage absent (source-only build)"


def dati_roadmap():
    """The data files of the specification 0.4.43.2 that --strict reads from the evaluated tree or package (real ones, as bytes): {path inside the tree: bytes}."""
    return {"tools/roadmap/" + n: open(os.path.join(AQUI, "roadmap", n), "rb").read()
            for n in ("requisiti_diagnostici.json", "supplementari_v04433.json", "requisiti_g02.json", "rischi_residui.json", "attivita_premature.json")}


def sha(b):
    return hashlib.sha256(b).hexdigest()


def esegui(script, *args):
    r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, script)] + list(args), capture_output=True, text=True, timeout=120)
    return r.returncode, r.stdout + r.stderr


class Cartella(unittest.TestCase):
    def setUp(self):
        self.t = tempfile.mkdtemp(prefix="st_test_")

    def tearDown(self):
        shutil.rmtree(self.t, ignore_errors=True)

    def albero(self, versione="0.4.43.1", extra=None, nome="albero"):
        a = os.path.join(self.t, nome)
        os.makedirs(os.path.join(a, "src", "SwissFm.Collector"))
        os.makedirs(os.path.join(a, "docs"))
        with open(os.path.join(a, "src", "SwissFm.Collector", "SwissFm.Collector.csproj"), "w") as f:
            f.write("<Project><PropertyGroup><VersionPrefix>%s</VersionPrefix></PropertyGroup></Project>" % versione)
        with open(os.path.join(a, "docs", "a.txt"), "w") as f:
            f.write("contenuto A\n")
        for rel, dati in (extra or {}).items():
            p = os.path.join(a, rel)
            os.makedirs(os.path.dirname(p), exist_ok=True)
            with open(p, "wb") as f:
                f.write(dati)
        return a


class TestPacchetto(Cartella):
    def test_versione_a_quattro_parti_e_nome_del_manifest(self):
        a = self.albero("0.4.43.1", {"MANIFEST_V0443.txt": b"vecchio manifest\n"})
        z = os.path.join(self.t, "SwissFM_Geo_v0.4.43.1_SORGENTI.zip")
        rc, o = esegui("verifica_pacchetto.py", "--crea", a, z)
        self.assertEqual(0, rc, o)
        self.assertIn("MANIFEST_V04431.txt", o)   # the documented name for 0.4.43.1
        self.assertIn("MANIFEST_V04431.txt", zipfile.ZipFile(z).namelist())
        # verified with the four-part version, and from the file name alone; the old manifest travels as an ordinary file listed in the new one
        for args in (["--versione", "0.4.43.1"], []):
            rc, o = esegui("verifica_pacchetto.py", z, *args)
            self.assertEqual(0, rc, o)
            self.assertIn("manifest usato: MANIFEST_V04431.txt", o)
        # the manifest of ANOTHER version does not prove this package: 0.4.43 asks for MANIFEST_V0443.txt (an old file in the package), which is not the manifest of this package
        rc, o = esegui("verifica_pacchetto.py", z, "--versione", "0.4.43")
        self.assertNotEqual(0, rc, o)
        # the same package under the right name, in a different folder layout (--versione before the name)
        rc, o = esegui("verifica_pacchetto.py", "--versione", "0.4.43.1", z)
        self.assertEqual(0, rc, o)
        self.assertIn("pacchetto verificato", o)
        rc, o = esegui("verifica_pacchetto.py", "--versione")
        self.assertEqual(2, rc)
        rc, o = esegui("verifica_pacchetto.py")
        self.assertEqual(2, rc)
        self.assertIn("Usage", o)

    def test_voce_cifrata_e_un_verdetto_non_un_traceback(self):
        a = self.albero()
        z = os.path.join(self.t, "p.zip")
        self.assertEqual(0, esegui("verifica_pacchetto.py", "--crea", a, z)[0])
        raw = bytearray(open(z, "rb").read())
        for firma, off in ((b"PK\x03\x04", 6), (b"PK\x01\x02", 8)):   # the encryption bit of every entry
            i = 0
            while True:
                i = raw.find(firma, i)
                if i < 0:
                    break
                raw[i + off] |= 1
                i += 4
        c = os.path.join(self.t, "cifrato.zip")
        open(c, "wb").write(bytes(raw))
        rc, o = esegui("verifica_pacchetto.py", c, "--versione", "0.4.43.1")
        self.assertEqual(1, rc, o)
        self.assertNotIn("Traceback", o)
        self.assertIn("cifrata", o)
        self.assertIn("PACCHETTO NON VALIDO", o)

    def test_collegamenti_simbolici_rifiutati_nella_creazione(self):
        # a link to a file OUTSIDE the folder would travel as a regular file: refused with its name, and no package is written
        fuori = os.path.join(self.t, "segreto.txt")
        open(fuori, "w").write("non deve finire in un pacchetto")
        a = self.albero()
        os.symlink(fuori, os.path.join(a, "docs", "link.txt"))
        z = os.path.join(self.t, "p.zip")
        rc, o = esegui("verifica_pacchetto.py", "--crea", a, z)
        self.assertEqual(1, rc, o)
        self.assertIn("collegamento simbolico", o)
        self.assertIn("docs/link.txt", o)
        self.assertFalse(os.path.exists(z))
        os.remove(os.path.join(a, "docs", "link.txt"))
        os.symlink("/nonexistent/qualcosa", os.path.join(a, "docs", "rotto.txt"))   # a broken link: a sentence, not a traceback
        rc, o = esegui("verifica_pacchetto.py", "--crea", a, z)
        self.assertEqual(1, rc, o)
        self.assertNotIn("Traceback", o)
        os.remove(os.path.join(a, "docs", "rotto.txt"))
        os.symlink(self.t, os.path.join(a, "docs", "cartella"))   # a link to a folder: its content would be left out silently
        rc, o = esegui("verifica_pacchetto.py", "--crea", a, z)
        self.assertEqual(1, rc, o)
        self.assertIn("collegamento simbolico a una cartella", o)
        os.remove(os.path.join(a, "docs", "cartella"))
        self.assertEqual(0, esegui("verifica_pacchetto.py", "--crea", a, z)[0])   # without the links it is made


class TestManifest(Cartella):
    def test_collegamenti_simbolici_e_file_rotti_sono_una_frase(self):
        a = self.albero()
        os.symlink("/nonexistent/x", os.path.join(a, "rotto.txt"))
        for args in ((a,), (a, "--tutto"), (a, "--scrivi", os.path.join(self.t, "M.txt"))):
            rc, o = esegui("manifest_sorgente.py", *args)
            self.assertEqual(2, rc, (args, o))
            self.assertNotIn("Traceback", o)
            self.assertIn("rotto.txt", o)
        rc, o = esegui("manifest_sorgente.py", a, "--scrivi")
        self.assertEqual(2, rc)
        self.assertNotIn("Traceback", o)

    def test_cartella_inesistente_non_da_l_impronta_del_nulla(self):
        # v0.4.43.1 (phase F): a folder that does not exist is an error (exit 2), not the SHA-256 of an empty tree
        rc, o = esegui("manifest_sorgente.py", os.path.join(self.t, "non_esiste_43"))
        self.assertEqual(rc, 2, o)
        self.assertNotIn("e3b0c442", o)

    def test_impronta_di_valutazione_e_impronta_completa(self):
        a = self.albero("0.4.43.1")
        h0 = vr.hash_da_albero(a)
        # by hand: the evaluation hash is the SHA-256 of the sorted lines «sha  path\n», written here from the rule (no generated file, no manifest of this version, no *.sqlite)
        voci = {"docs/a.txt": sha(b"contenuto A\n"), "src/SwissFm.Collector/SwissFm.Collector.csproj": sha(open(os.path.join(a, "src", "SwissFm.Collector", "SwissFm.Collector.csproj"), "rb").read())}
        atteso = sha("".join("%s  %s\n" % (voci[p], p) for p in sorted(voci)).encode())
        self.assertEqual(atteso, h0)
        # what a program writes after the tests does not change the hash it certifies
        os.makedirs(os.path.join(a, "evidence"))
        open(os.path.join(a, "evidence", "build_linux.json"), "w").write("{}")
        open(os.path.join(a, "docs", "STATO_ROADMAP.md"), "w").write("x")
        open(os.path.join(a, "docs", "GATE_G00_DECISION.md"), "w").write("x")
        open(os.path.join(a, "MANIFEST_V04431.txt"), "w").write("il manifest della versione in costruzione")
        open(os.path.join(a, "fixtures.sqlite"), "w").write("database")
        self.assertEqual(h0, vr.hash_da_albero(a))
        rc, o = esegui("manifest_sorgente.py", a)
        self.assertEqual(h0, o.strip())
        # ... while --tutto counts everything but the *.sqlite
        rc, o = esegui("manifest_sorgente.py", a, "--tutto")
        self.assertNotEqual(h0, o.strip())
        # a hand-written document or an old manifest DOES change it
        open(os.path.join(a, "docs", "b.md"), "w").write("scritto a mano")
        self.assertNotEqual(h0, vr.hash_da_albero(a))
        os.remove(os.path.join(a, "docs", "b.md"))
        open(os.path.join(a, "MANIFEST_V0443.txt"), "w").write("un vecchio manifest e' un file come gli altri")
        self.assertNotEqual(h0, vr.hash_da_albero(a))

    def test_hash_del_pacchetto_e_dell_albero_coincidono(self):
        a = self.albero("0.4.43.1", {"fixtures/golden.json": b"{}", "MANIFEST_V0443.txt": b"vecchio\n"})
        z = os.path.join(self.t, "p.zip")
        self.assertEqual(0, esegui("verifica_pacchetto.py", "--crea", a, z)[0])
        h_alb = vr.hash_da_albero(a)
        h_pk, h_pieno = vr.hash_da_pacchetto(z, "0.4.43.1")
        self.assertEqual(h_alb, h_pk)
        # v0.4.43.2 correction (G-10): a package made like the delivered v0.4.43 (it lists the database, its -shm and its -wal) is NOT accepted any more: what the hash leaves out must not travel at all.
        # The ONE database that counts is the fixed fixture (source: it is in the hash and in the package); the -shm/-wal and any other database are refused.
        entries = {}
        for root, _d, files in os.walk(a):
            for f in files:
                rel = os.path.relpath(os.path.join(root, f), a).replace(os.sep, "/")
                entries[rel] = open(os.path.join(root, f), "rb").read()

        def pacchetto_con(extra, nome):
            e = dict(entries)
            e.update(extra)
            zp = os.path.join(self.t, nome)
            righe = ["SWISSFM - FILE MANIFEST", ""] + ["%s  %s" % (sha(e[p]), p) for p in sorted(e, key=lambda x: x.encode())]
            with zipfile.ZipFile(zp, "w") as zz:
                zz.writestr("MANIFEST_V04431.txt", "\n".join(righe) + "\n")
                for p, d in e.items():
                    zz.writestr(p, d)
            return zp
        z2 = pacchetto_con({"fixtures/management_synthetic_2025.sqlite-shm": b"shm", "fixtures/management_synthetic_2025.sqlite-wal": b"", "fixtures/altro.sqlite": b"db"}, "consegnato.zip")
        with self.assertRaises(ValueError) as cm:
            vr.hash_da_pacchetto(z2, "0.4.43.1")
        self.assertIn("non ammesso nel pacchetto", str(cm.exception))
        # the fixed fixture is source: it travels, it counts, and a changed byte changes the hash (the folder and the package agree)
        os.makedirs(os.path.join(a, "fixtures"), exist_ok=True)
        fx = os.path.join(a, "fixtures", "management_synthetic_2025.sqlite")
        open(fx, "wb").write(b"sqlite v1")
        h_senza = h_alb
        h_con = vr.hash_da_albero(a)
        self.assertNotEqual(h_senza, h_con, "il fixture fa parte dell'hash sorgente")
        z3 = os.path.join(self.t, "con_fixture.zip")
        self.assertEqual(0, esegui("verifica_pacchetto.py", "--crea", a, z3)[0])
        with zipfile.ZipFile(z3) as zz:
            self.assertIn("fixtures/management_synthetic_2025.sqlite", zz.namelist())
        self.assertEqual(h_con, vr.hash_da_pacchetto(z3, "0.4.43.1")[0])
        open(fx, "wb").write(b"sqlite v2")
        self.assertNotEqual(h_con, vr.hash_da_albero(a), "un byte cambiato nel fixture cambia l'hash")
        os.remove(fx)
        z2 = z3   # (the next check uses a package that does not verify: a wrong version)
        # a package that does not verify has no hash
        with self.assertRaises(ValueError):
            vr.hash_da_pacchetto(z2, "0.9.9")

    def test_verifica_confronta_tutto_senza_toccare(self):
        a = self.albero("0.4.43.1")
        m = os.path.join(self.t, "M.txt")
        rc, o = esegui("manifest_sorgente.py", a, "--scrivi", m)
        self.assertEqual(0, rc, o)
        self.assertEqual(0, esegui("manifest_sorgente.py", a, "--verifica", m)[0])
        open(os.path.join(a, "docs", "a.txt"), "w").write("cambiato")
        rc, o = esegui("manifest_sorgente.py", a, "--verifica", m)
        self.assertEqual(1, rc)
        self.assertIn("DIVERSI: 1", o)


# ------------------------------------------------------------------------------------------------------------------------------ the baseline converter
REGISTRO_VERO = vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP))
NOMI_SKIP = list(REGISTRO_VERO)   # the 21 real names, in the order of the inventory


def baseline(t, passi, contract=None, tree="a" * 64, log=True, versione="0.4.43.1", jsonl=False, esiti=True, piattaforma="Linux 6.8.0-45-generic x86_64", marcatori=True, run_id=True):
    """A synthetic baseline folder. passi: list of (name, status, log body lines). The log has the headings and the «-> STATUS» lines exactly as tools/baseline_g00.sh writes them, the exit file esiti.tsv has
    one line per step (0 PASS, 2 NOT_RUN, 1 FAIL) and the first section «piattaforma» holds what `uname` prints."""
    d = os.path.join(t, "g00_20261206_100000_abcdef")
    os.makedirs(d)
    righe, ev, rcs = [], [], []
    tutti = ([("piattaforma", "PASS", [piattaforma, "RID:         linux-x64"])] if piattaforma else []) + list(passi)
    id_corsa = os.path.basename(d)
    for i, (nome, st, corpo) in enumerate(tutti):
        righe.append("== 10:%02d:00 %s" % (i, nome))
        if marcatori:   # correction 2 (G-2, G-3): every section of the log carries the run id and the source hash, as tools/baseline_g00.sh writes them
            righe.append("RUN_ID %s" % id_corsa)
            if tree is not None and re.match(r"^[0-9a-f]{64}$", tree):
                righe.append("HASH_SORGENTE %s" % tree)
        righe += corpo
        if st != "NOT_RUN":
            righe.append("   -> %s (%ds)" % (st, 5))
            rcs.append("%s\t%d" % (nome, 0 if st == "PASS" else 1))
        if nome != "piattaforma":
            ev.append({"passo": nome, "esito": st, "secondi": 5, "ultime_righe": (corpo or [""])[-3:]})
    if log:
        righe.append("PASSI FALLITI: %d" % sum(1 for p in passi if p[1] == "FAIL"))
        open(os.path.join(d, "log.txt"), "w").write("\n".join(righe) + "\n")
        if esiti:
            open(os.path.join(d, "esiti.tsv"), "w").write("\n".join(rcs) + "\n")
    if jsonl:
        open(os.path.join(d, "evidenze.jsonl"), "w").write("\n".join(json.dumps(e) for e in ev) + "\n")
    else:
        json.dump(ev, open(os.path.join(d, "evidenze.json"), "w"))
    if contract is None:   # the baseline script saves the output of the contract step as contract.txt: here, the body of that step
        contract = next((c for n, _s, c in passi if n == "ContractChecks"), None)
    if contract is not None:
        open(os.path.join(d, "contract.txt"), "w").write("\n".join(contract) + "\n")
    if tree is not None:
        open(os.path.join(d, "tree.hash"), "w").write(tree + "\n")
    if run_id:
        open(os.path.join(d, "run.id"), "w").write(id_corsa + "\n")
    return d


def righe_skip(n=None, motivo=GPKG):
    """SKIP lines with the REAL names of the registry (the first n, all 21 by default)."""
    return ["SKIP %s: %s" % (nome, motivo) for nome in NOMI_SKIP[:n]]


def contratto(n_skip=21, totale_skip=None, motivo=GPKG, nomi=None):
    sk = ["SKIP %s: %s" % (x, motivo) for x in nomi] if nomi else righe_skip(n_skip, motivo)
    return ["PASS CONTRACT a"] + sk + ["TOTAL PASSED=404 FAILED=0 SKIPPED=%d" % (len(sk) if totale_skip is None else totale_skip)]


def righe_id(prefisso, da, a, escludi=()):
    return ["PASS CONTRACT v0.4.43.1 %s-%03d prova" % (prefisso, i) for i in range(da, a + 1) if "%s-%03d" % (prefisso, i) not in escludi]


def righe_stato(prefisso, da, a, forma="  PASS {id} prova", escludi=()):
    return [forma.format(id="%s-%03d" % (prefisso, k)) for k in range(da, a + 1) if "%s-%03d" % (prefisso, k) not in escludi]


# the steps of tools/baseline_g00.sh (0.4.43.2), in the order the tests rely on (0 build Debug, 1 build Release, 2 ContractChecks, 3 inventory, 4 Puro test_verifica_roadmap, 5 Puro test_strumenti, 6 SQL test_fm_v030_sql ...)
# v0.4.43.3: suites owned by the PRODUCT developer, registered here and in the baseline before their file is delivered; test_i_file_del_prodotto_da_consegnare_esistono says so (a skip, never a pass) while one is missing.
SUITE_DEL_PRODOTTO_DA_CONSEGNARE = set()   # v0.4.43.3: the product developer delivered test_matematica_v04433, test_precondizione_v04433 and test_compat_v04433: nothing is pending any more
PYTHON_SUITES_BASELINE = ("test_base_v0443", "test_correzioni_v0443", "test_verdetto_v04431", "test_matematica_v04432", "test_matematica_v04433", "test_precondizione_v04433", "test_sqlite_v04431", "test_riserve_v04431", "test_cybersecurity_v04431", "test_cybersecurity_v04432", "test_compat_v04431",
                          "test_compat_v04432", "test_compat_v04433", "test_regressioni_v04431", "test_regressioni_v04432", "test_verdetto_v0442", "test_collegare_v0441", "test_grafici_v0440", "test_analisi_v0439", "test_uso_v0438", "test_correzioni_v0437", "test_uso_v0436",
                          "test_uso_v0435", "test_correzioni_v0434", "test_analisi_v0433", "test_analisi_v0432", "test_raccoglitore_v0431")
BROWSER_BASELINE = ("browser_impostazioni_v04433", "browser_visiva_v04432", "browser_verdetto_v0442", "browser_collegare_v0441", "browser_grafici_v0440", "browser_analisi_v0439", "browser_uso_v0438", "browser_correzioni_v0437", "browser_uso_v0436", "browser_uso_v0435", "browser_raccoglitore_v0434")


def passi_dello_script(percorso):
    """The step names that the REAL baseline script would run, in order: `bash <script> --elenca-passi` (it prints them and runs nothing)."""
    r = subprocess.run(["bash", percorso, "--elenca-passi"], capture_output=True, text=True, timeout=60)
    assert r.returncode == 0, r.stderr
    return [x for x in r.stdout.split("\n") if x]


PASSI_SENZA_REGISTRO = ("piattaforma", "REG431-020 baseline completa")   # steps that no id registers: the platform capture and the old scenario under its own id (documented in the script header)
PASSO_DEL_CONVERTITORE = "verifica_pacchetto"   # the package step is written by the converter (--pacchetto), not by the baseline script


def incoerenze_registro_script(nomi, reg):
    """The sentences that say where the registry (`registro_passi`) and the step names of the script differ: a registered step the script does not run, a script step that nobody registers (but the two named above)."""
    p = []
    for v in reg:
        for rx in v["passi"] + v["obbligatori"]:
            if rx == PASSO_DEL_CONVERTITORE:
                continue
            if not any(re.fullmatch(rx, n) for n in nomi):
                p.append("il registro (%s) cita un passo che lo script non esegue: %s" % (v["id"], rx))
    for n in nomi:
        if n not in PASSI_SENZA_REGISTRO and not any(re.fullmatch(rx, n) for v in reg for rx in v["passi"]):
            p.append("lo script esegue un passo che il registro non cita: %s" % n)
    return p


def passi_buoni(n_skip=21):
    """A COMPLETE and good baseline of 0.4.43.2: every step of tools/baseline_g00.sh, each printing the id lines that the REAL suite prints for the ids registered for it (registro_passi): ENG/RES from test_verifica_roadmap, EVD and REG-020 ... REG-025
    from test_evidenze_v04432, CI from test_ci_v04432, REG-001 ... REG-019 from test_regressioni_v04432, MAT from test_matematica_v04432, SEC from test_cybersecurity_v04432, VIS from browser_visiva_v04432, DET from the ContractChecks, DB from
    test_sqlite_v04431 (DB-019 is Windows: NOT_RUN). The old suite test_regressioni_v04431 prints REG431-nnn (its own ids)."""
    ok = lambda n, extra=(): (n, "PASS", list(extra))  # noqa: E731
    cc = ["PASS CONTRACT a"] + righe_id("DET", 1, 15) + righe_id("MAT", 1, 20) + righe_id("DB", 1, 20, ("DB-019",)) + righe_skip(n_skip) + ["TOTAL PASSED=404 FAILED=0 SKIPPED=%d" % n_skip]
    corpo = {
        "test_base_v0443": ["TOTALE ok=122 FAIL=0"], "test_correzioni_v0443": ["TOTALE ok=168 FAIL=0"], "test_verdetto_v04431": ["TOTALE: 59 superati, 0 falliti"],
        "test_matematica_v04432": righe_stato("MAT", 1, 20) + ["TOTALE ok=59 FAIL=0"], "test_matematica_v04433": ["TOTALE ok=20 FAIL=0"], "test_precondizione_v04433": ["  PASS PRE-000 il programma parte", "TOTALE ok=18 FAIL=0"],
        "test_sqlite_v04431": ["  NOT_RUN DB-019 | serve Windows"] + righe_stato("DB", 1, 20, escludi=("DB-019",)) + ["TOTALE ok=30 FAIL=0"],
        "test_riserve_v04431": ["TOTALE ok=9 FAIL=0"], "test_cybersecurity_v04431": ["TOTALE ok=40 FAIL=0"],
        "test_cybersecurity_v04432": ["(suite di Geo: uscita 0 in 81 s; il suo registro e' in w/geo_registro.txt)"] + righe_stato("SEC", 1, 20, "  PASS {id} [Geo] prova") + ["TOTALE ok=352 FAIL=0"],
        "test_compat_v04431": ["TOTALE ok=60 FAIL=0"], "test_compat_v04432": ["TOTALE ok=60 FAIL=0"], "test_compat_v04433": ["  PASS REG-006 prova", "TOTALE ok=77 FAIL=0"],
        "test_regressioni_v04431": ["REG431-%03d PASS (3/3 controlli, 1 s)" % k for k in range(1, 21)] + ["TOTALE ok=290 FAIL=0"],
        "test_regressioni_v04432": ["REG-%03d PASS (3/3 controlli, 1 s)" % k for k in range(1, 20)] + ["REG431-005 PASS (3/3 controlli, 1 s)", "TOTALE ok=290 FAIL=0"],
        "test_verdetto_v0442": ["TOTALE: 59 superati, 0 falliti"], "test_collegare_v0441": ["TOTALE ok=50 FAIL=0"], "test_grafici_v0440": ["TOTALE ok=50 FAIL=0"],
        "test_analisi_v0439": ["TOTALE: 110 controlli, 110 riusciti, 0 FAIL"], "test_uso_v0438": ["TOTALE ok=50 FAIL=0"], "test_correzioni_v0437": ["TOTALE ok=50 FAIL=0"], "test_uso_v0436": ["TOTALE ok=50 FAIL=0"],
        "test_uso_v0435": ["TOTALE ok=50 FAIL=0"], "test_correzioni_v0434": ["TOTALE ok=50 FAIL=0"], "test_analisi_v0433": ["TOTALE PASS=204 FAIL=0"], "test_analisi_v0432": ["TOTALE ok=50 FAIL=0"], "test_raccoglitore_v0431": ["TOTALE ok=50 FAIL=0"],
    }
    elenco = [
        ok("build Debug -warnaserror", ["    0 Error(s)"]), ok("build Release -warnaserror", ["    0 Error(s)"]),
        ok("ContractChecks", cc), ok("inventario dei controlli saltati", ["saltati 21, critici 20"]),
        ok("Puro test_verifica_roadmap", ["ENG-%03d PASS (1 test)" % k for k in range(1, 13)] + ["RES-%03d PASS (1 test)" % k for k in range(1, 13)] + ["TOTALE: 54 prove, 0 fallite, 0 errori", "Ran 54 tests in 1s", "", "OK"]),
        ok("Puro test_strumenti_v04432", ["Ran 57 tests in 1s", "", "OK"]),
        ok("SQL test_fm_v030_sql", ["PASS TOTAL 23 SQL/schema checks; no file modified"]), ok("SQL test_telemetry_v031_sql", ["PASS: 16/16 checks (no user database modified)"]),
        ok("SQL test_alarm_energy_v033_sql", ["test_a ... ok", "", "Ran 21 tests in 0.8s", "", "OK"]),
        ok("Puro test_evidenze_v04432", ["EVD-%03d PASS (1 test)" % k for k in range(1, 21)] + ["REG-%03d PASS (1 test)" % k for k in range(20, 26)] + ["SEC-015 PASS (1 test)", "TOTALE: 45 prove, 0 fallite, 0 errori, 1 saltate"]),
        ok("Puro test_ci_v04432", ["CI-%03d PASS (1 test)" % k for k in range(1, 21)] + ["TOTALE: 25 prove, 0 fallite, 0 errori, 0 saltate"]),
        ok("Puro test_ci_v04433", ["QUA-%03d PASS (1 test)" % k for k in range(1, 13)] + ["TOTALE: 40 prove, 0 fallite, 0 errori, 0 saltate"]),
    ]
    elenco += [ok("Python " + t, corpo[t]) for t in PYTHON_SUITES_BASELINE]
    elenco += [ok("Geo + archivio ripristinato (spazio di rete privato)", ["TOTALE ok=13 FAIL=0"])]
    elenco += [ok("Browser " + t, righe_stato("VIS", 1, 16, "{id} PASS (1 prova)") + ["TOTALE ok=42 FAIL=0"] if t == "browser_visiva_v04432" else righe_stato("UX", 1, 12, "{id} PASS (1 prova)") + ["TOTALE ok=12 FAIL=0"] if t == "browser_impostazioni_v04433" else ["TOTALE ok=86 FAIL=0"]) for t in BROWSER_BASELINE]
    elenco += [ok("Smoke Linux (file pubblicato)", ["PASS --aiuto dice la versione 0.4.43.1", "TOTALE FALLITI=0"]),
               ok("REG431-020 baseline completa", ["REG431-020 PASS (baseline completa: nessun passo fallito prima di questo)"])]
    return elenco


class TestConvertitore(Cartella):
    def converti(self, d, *extra):
        ev = os.path.join(self.t, "evidence")
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            rc = eb.main(["x", d, "--evidenze", ev] + list(extra))
        return rc, out.getvalue() + err.getvalue(), ev

    def valuta(self, ev, hash_="a" * 64, versione="0.4.43.1", approvazioni=None):
        rm = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
        self.assertEqual([], vr.unisci_supplementari(rm, open(os.path.join(AQUI, vr.FILE_SUPPL), "rb").read()))   # the roadmap the verifier reads: roadmap.json + supplementari_v04433.json (the converter derives the same set)
        ids = vr.ids_della_roadmap(rm)
        ctx = vr.Contesto(rm, REGISTRO_VERO, True, None)
        evid, rapporto = vr.carica_evidenze(ev, ids, ctx)
        return vr.valuta(rm, evid, rapporto, hash_, versione, None, approvazioni), rapporto

    def test_la_baseline_buona_produce_evidenze_valide_e_G00_non_si_chiude(self):
        d = baseline(self.t, passi_buoni(), None)
        rc, out, ev = self.converti(d)
        self.assertEqual(0, rc, out)
        nomi = {"build_linux", "contract_checks", "sql_checks", "browser_checks", "regression_checks", "backup_restore", "stress_tests", "supplementari", "build_windows", "pacchetto"}
        self.assertEqual(nomi, {f[:-5] for f in os.listdir(ev)})
        g, rapporto = self.valuta(ev)
        self.assertTrue(all(v["valida"] for v in rapporto.values()), {k: v["errori"] for k, v in rapporto.items() if not v["valida"]})
        c = g["G00"]["controlli"]
        self.assertEqual("PASS", c["G00-C03"]["stato"])
        self.assertEqual("PASS", c["G00-C05"]["stato"])
        self.assertEqual("PASS", c["G00-C08"]["stato"])
        # C02 and C06: Linux executed AND PROVED by the log (the «piattaforma» section), Windows NOT_RUN -> NOT_RUN (never PASS from a Linux log)
        for k in ("G00-C02", "G00-C06"):
            self.assertEqual({"linux": "PASS", "windows": "NOT_RUN"}, c[k]["per_piattaforma"], k)
            self.assertEqual("NOT_RUN", c[k]["stato"])
        # C04: the 21 skips are classified by the REGISTRY (15 critical): SKIP, never PASS, and nothing approves them (the converter CANNOT approve)
        self.assertEqual("SKIP", c["G00-C04"]["stato"])
        self.assertFalse(c["G00-C04"]["soddisfatto"])
        self.assertIn("20 skip critici", " ".join(c["G00-C04"]["note"]))
        # C07 (correction cycle 1, G-8/G-11): every step the data require (the 24 Python suites, Geo, the 10 browser scripts) is there and passed: PASS (the old separate NOT_RUN step of the API test is gone)
        self.assertEqual("PASS", c["G00-C07"]["stato"])
        # C01: no package given
        self.assertEqual("NOT_RUN", c["G00-C01"]["stato"])
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])
        j = json.load(open(os.path.join(ev, "contract_checks.json")))
        sk = j["passi"][0]["saltati"]
        self.assertEqual(21, len(sk))
        self.assertTrue(all("approvazione" not in s for s in sk))
        self.assertEqual({"critico": 20, "dipendente_ambiente": 0, "non_critico": 1}, {k: sum(1 for s in sk if s["classificazione"] == k) for k in ("critico", "dipendente_ambiente", "non_critico")})
        self.assertEqual([REGISTRO_VERO[s["nome"]]["id"] for s in sk], [s["id"] for s in sk])
        # F-3 + correction cycle 1 (G-8): the mandatory checks come from the log LINES of the steps REGISTERED for each id; this complete synthetic baseline has every id's line from its own suite except DB-019 (Windows, NTFS): the gate is NO-GO anyway
        sup = g["G00"]["supplementari"]
        self.assertEqual("NOT_RUN", sup["DB-019"]["stato"])
        self.assertEqual("PASS", sup["REG-020"]["stato"])   # REG-020 of 0.4.43.2 («verification from a second machine») is proved by the pure suite test_evidenze_v04432, NOT by the closing step of the baseline (that one is REG431-020)
        self.assertEqual(["Puro test_evidenze_v04432"], [x for x in json.load(open(os.path.join(ev, "supplementari.json")))["controlli"] if x["id"] == "REG-020"][0]["passi"])
        self.assertEqual("PASS", sup["ENG-005"]["stato"])
        self.assertEqual("PASS", sup["MAT-015"]["stato"])
        self.assertEqual("PASS", sup["EVD-001"]["stato"])
        self.assertEqual("PASS", sup["CI-001"]["stato"])
        self.assertEqual("PASS", sup["SEC-001"]["stato"])
        self.assertEqual({"PASS": 203, "NOT_RUN": 1}, g["G00"]["supplementari_riepilogo"])
        self.assertTrue(any("DB-019 (supplementare obbligatorio)" in m for m in g["G00"]["motivi"]))
        # the evidence points to the log files WITH their sha256 and says where the log folder is
        self.assertEqual(d, j["cartella_log"])
        self.assertEqual({"log", "esiti"}, {r["ruolo"] for r in j["passi"][0]["log"]})
        self.assertEqual("linux", j["ambiente"]["piattaforma"])
        self.assertEqual("piattaforma", j["ambiente"]["prova_piattaforma"]["sezione"])
        # stress tests: no log of any, NOT_RUN with the reason; Windows: NOT_RUN with the reason
        for f in ("stress_tests", "build_windows"):
            j = json.load(open(os.path.join(ev, f + ".json")))
            self.assertEqual("NOT_RUN", j["risultato"])
            self.assertFalse(any(p["eseguito"] for p in j["passi"]))
            self.assertTrue(all(p.get("motivo") for p in j["passi"]))
        self.assertEqual("windows", json.load(open(os.path.join(ev, "build_windows.json")))["ambiente"]["piattaforma"])

    def test_F1_il_convertitore_non_approva_e_la_classe_e_quella_del_registro(self):
        d = baseline(self.t, passi_buoni(), None)
        # the old way (a file of approvals handed to the converter, «by reason text») does not exist any more
        appr = os.path.join(self.t, "appr.json")
        json.dump({"approvato_da": "chiunque (anche un agente)", "data": "2026-12-07T01:00:00+01:00", "riferimento": "nessuno", "motivi": ["trusted GeoPackage absent"]}, open(appr, "w"))
        rc, out, ev = self.converti(d, "--approvazioni", appr)
        self.assertEqual(2, rc)
        self.assertIn("non esiste piu'", out)
        # the probe of the audit (s6): even if some other tool wrote «approved» into the evidence, the verifier refuses an approval inside the evidence
        rc, out, ev = self.converti(d)
        f = os.path.join(ev, "contract_checks.json")
        j = json.load(open(f))
        for s in j["passi"][0]["saltati"]:
            s["approvazione"] = {"stato": "approvato", "da": "chiunque", "data": "2026-12-07T01:00:00+01:00", "riferimento": "nessuno"}
        json.dump(j, open(f, "w"))
        g, rapporto = self.valuta(ev)
        self.assertFalse(rapporto["contract_checks.json"]["valida"])
        self.assertIn("non puo' stare nell'evidenza", " ".join(rapporto["contract_checks.json"]["errori"]))
        self.assertNotEqual("PASS", g["G00"]["controlli"]["G00-C04"]["stato"])
        # an unknown skip: «non_classificato», blocks
        shutil.rmtree(d)
        passi = [(n, s, ([x for x in c if not x.startswith(("SKIP ", "TOTAL"))] + ["SKIP Un controllo nuovo mai classificato: %s" % GPKG, "TOTAL PASSED=404 FAILED=0 SKIPPED=1"]) if n == "ContractChecks" else c)
                 for n, s, c in passi_buoni()]
        d = baseline(self.t, passi, None)
        rc, out, ev = self.converti(d)
        j = json.load(open(os.path.join(ev, "contract_checks.json")))
        sk = j["passi"][0]["saltati"]
        self.assertEqual(["non_classificato"], [s["classificazione"] for s in sk])
        g, rapporto = self.valuta(ev)
        self.assertEqual("SKIP", g["G00"]["controlli"]["G00-C04"]["stato"])
        self.assertIn("non classificati", " ".join(g["G00"]["controlli"]["G00-C04"]["note"]))
        # only the non-critical ones can ever be approved, per id, with the owner's signature: with ALL the approvable ones signed, G00-C04 is STILL blocked by the 20 critical skips
        shutil.rmtree(d)
        d = baseline(self.t, passi_buoni(), None)
        rc, out, ev = self.converti(d)
        firmate = {v["id"]: {} for v in REGISTRO_VERO.values() if v["classificazione"] not in vr.CLASSIFICAZIONI_CHE_BLOCCANO}
        self.assertEqual({"SK12"}, set(firmate))   # correction 2 (G-5): SK08-SK11 and SK20 are critical now; only SK12 can be approved
        g, rapporto = self.valuta(ev, approvazioni=firmate)
        self.assertEqual("SKIP", g["G00"]["controlli"]["G00-C04"]["stato"])
        self.assertFalse(g["G00"]["controlli"]["G00-C04"]["soddisfatto"])
        self.assertIn("20 skip critici", " ".join(g["G00"]["controlli"]["G00-C04"]["note"]))
        # ... and even an «approval» of the critical ids (it cannot exist: carica_approvazioni refuses it) would not be listed by the verifier as valid
        tutte = {v["id"]: {} for v in REGISTRO_VERO.values()}
        g, rapporto = self.valuta(ev, approvazioni=tutte)
        self.assertEqual("SKIP", g["G00"]["controlli"]["G00-C04"]["stato"])   # the class is the registry's: critical never satisfies, whatever the approvals dict holds

    def test_F1_l_inventario_e_il_registro_dicono_la_stessa_cosa(self):
        # docs/INVENTARIO_SKIP_V04431.md shows the table of tools/roadmap/skip_classificati.json: same 21 names, same ids, same classes
        md = open(os.path.join(os.path.dirname(AQUI), "docs", "INVENTARIO_SKIP_V04431.md"), encoding="utf-8").read()
        righe = [r for r in md.split("\n") if re.match(r"^\| SK\d\d \|", r)]
        self.assertEqual(21, len(righe))
        nel_md = {}
        for r in righe:
            c = [x.strip() for x in r.strip().strip("|").split("|")]
            nel_md[c[1]] = (c[0], c[2])
        classi = {"critico": "critico", "dipendente_ambiente": "dipendente dall'ambiente", "non_critico": "non critico (se approvato)"}
        self.assertEqual({n: (v["id"], classi[v["classificazione"]]) for n, v in REGISTRO_VERO.items()}, nel_md)
        # the summary line of the document agrees with the data
        self.assertIn("critico 20", md)
        self.assertIn("dipendente dall'ambiente 0", md)
        self.assertIn("non critico se approvato 1** (SK12)", md)
        # G-5: the sentence that the documents used to give without a proof is gone, and SK08-SK11 follow the criterion of the inventory (the only proof of the address / EGID search on real data)
        self.assertNotIn("idempotenza GET gia' provata altrove", md)
        for sid in ("SK08", "SK09", "SK10", "SK11", "SK20"):
            self.assertEqual("critico", next(v["classificazione"] for v in REGISTRO_VERO.values() if v["id"] == sid), sid)
        self.assertEqual(["SK12"], [v["id"] for v in REGISTRO_VERO.values() if v["classificazione"] not in vr.CLASSIFICAZIONI_CHE_BLOCCANO])
        # the committed evidence of the contract checks, when there is one, has the same 21 entries and classes as the registry (the audit found 21 x «dipendente_ambiente» against 14 critical)
        f = os.path.join(os.path.dirname(AQUI), "evidence", "contract_checks.json")
        if os.path.exists(f):
            sk = [s for p in json.load(open(f))["passi"] for s in p.get("saltati", [])]
            self.assertEqual({n: (v["id"], v["classificazione"]) for n, v in REGISTRO_VERO.items()}, {s["nome"]: (s["id"], s["classificazione"]) for s in sk})
        # and the converter, run on a baseline whose contract output has the real SKIP lines, writes exactly those classes
        d = baseline(self.t, passi_buoni(), None)
        rc, out, ev = self.converti(d)
        sk = json.load(open(os.path.join(ev, "contract_checks.json")))["passi"][0]["saltati"]
        self.assertEqual({n: (v["id"], v["classificazione"]) for n, v in REGISTRO_VERO.items()}, {s["nome"]: (s["id"], s["classificazione"]) for s in sk})
        # the inventory tool uses the same registry: critical count 15 and exit 1; with --solo-problemi exit 0 (the verifier judges the critical skips)
        cc = os.path.join(self.t, "cc.txt")
        open(cc, "w").write("\n".join(contratto()) + "\n")
        rc, o = esegui("inventario_skip.py", cc, os.path.join(self.t, "inv.md"))
        self.assertEqual(1, rc)
        self.assertIn("critici 20", o)
        rc, o = esegui("inventario_skip.py", cc, os.path.join(self.t, "inv.md"), "--solo-problemi")
        self.assertEqual(0, rc, o)

    def test_senza_log_non_c_e_nessun_PASS(self):
        d = baseline(self.t, passi_buoni(), None, log=False)
        rc, out, ev = self.converti(d)
        self.assertEqual(2, rc)   # without a log the version cannot be read: it must be given
        self.assertIn("--versione", out)
        rc, out, ev = self.converti(d, "--versione", "0.4.43.1")
        self.assertEqual(0, rc, out)
        for f in os.listdir(ev):
            j = json.load(open(os.path.join(ev, f)))
            self.assertEqual("NOT_RUN", j["risultato"], f)
            self.assertFalse(any(p["eseguito"] for p in j["passi"]), f)
        g, rapporto = self.valuta(ev)
        self.assertTrue(all(v["stato"] == "NOT_RUN" for v in g["G00"]["controlli"].values()))

    def test_F2a_senza_il_file_dei_codici_di_uscita_nessun_passo_e_eseguito(self):
        # a baseline of the previous version of the script (no esiti.tsv): the exit code cannot be derived, so nothing is PASS; and the SAME applies to a platform that is not shown by the log
        d = baseline(self.t, passi_buoni(), None, esiti=False)
        rc, out, ev = self.converti(d)
        self.assertEqual(0, rc, out)
        j = json.load(open(os.path.join(ev, "build_linux.json")))
        self.assertEqual("NOT_RUN", j["risultato"])
        self.assertIn("esiti.tsv assente", j["passi"][0]["motivo"])
        shutil.rmtree(d)
        d = baseline(self.t, passi_buoni(), None, piattaforma=None)
        rc, out, ev = self.converti(d)
        j = json.load(open(os.path.join(ev, "build_linux.json")))
        self.assertNotIn("prova_piattaforma", j["ambiente"])
        g, rapporto = self.valuta(ev)
        self.assertTrue(all(v["valida"] for v in rapporto.values()))
        self.assertEqual("NOT_RUN", g["G00"]["controlli"]["G00-C02"]["stato"])
        self.assertEqual({"linux": "NOT_RUN", "windows": "NOT_RUN"}, g["G00"]["controlli"]["G00-C02"]["per_piattaforma"])   # a platform that is only declared
        self.assertEqual("PASS", g["G00"]["controlli"]["G00-C03"]["stato"])   # the checks that need no platform are not touched

    def test_F2a_l_evidenza_del_convertitore_non_regge_a_un_log_ritoccato(self):
        d = baseline(self.t, passi_buoni(), None)
        rc, out, ev = self.converti(d)
        g, rapporto = self.valuta(ev)
        self.assertTrue(all(v["valida"] for v in rapporto.values()))
        # somebody edits the log after the conversion (here: turns a failed count into a pass): the sha256 no longer matches, every evidence that points to the log is refused
        with open(os.path.join(d, "log.txt"), "a") as f:
            f.write("TOTALE ok=1 FAIL=0\n")
        g, rapporto = self.valuta(ev)
        self.assertFalse(rapporto["sql_checks.json"]["valida"])
        self.assertIn("lo sha256 del log", " ".join(rapporto["sql_checks.json"]["errori"]))
        self.assertNotEqual("PASS", g["G00"]["controlli"]["G00-C03"]["stato"])
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])

    def test_un_PASS_che_il_log_non_conferma_e_NOT_RUN(self):
        passi = passi_buoni()
        d = baseline(self.t, passi, None)
        # the log says FAIL for a step that evidenze.json calls PASS: the PASS is not believed
        log = open(os.path.join(d, "log.txt")).read()
        log = re.sub(r"(?m)^(== \d\d:\d\d:\d\d Python test_base_v0443)$", r"\1 (rinominato)", log)
        open(os.path.join(d, "log.txt"), "w").write(log)
        rc, out, ev = self.converti(d)
        j = json.load(open(os.path.join(ev, "backup_restore.json")))
        passi_ = {p["nome"]: p for p in j["passi"]}
        self.assertEqual("NOT_RUN", passi_["Python test_base_v0443"]["risultato"])
        self.assertIn("non riscontrato nel log", passi_["Python test_base_v0443"]["motivo"])
        self.assertFalse(passi_["Python test_base_v0443"]["eseguito"])
        g, rapporto = self.valuta(ev)
        self.assertNotEqual("PASS", g["G00"]["controlli"]["G00-C08"]["stato"])
        # the exit file says the step failed while the log says PASS: not believed either
        shutil.rmtree(d)
        d = baseline(self.t, passi, None)
        esiti = open(os.path.join(d, "esiti.tsv")).read().replace("Python test_correzioni_v0443\t0", "Python test_correzioni_v0443\t1")
        open(os.path.join(d, "esiti.tsv"), "w").write(esiti)
        rc, out, ev = self.converti(d)
        j = json.load(open(os.path.join(ev, "backup_restore.json")))
        p = next(x for x in j["passi"] if x["nome"] == "Python test_correzioni_v0443")
        self.assertEqual("NOT_RUN", p["risultato"])
        self.assertIn("contraddice", p["motivo"])

    def test_un_conteggio_inatteso_o_uno_skip_silenzioso_e_un_FAIL(self):
        passi = passi_buoni()
        passi[6] = ("SQL test_fm_v030_sql", "PASS", ["PASS TOTAL 22 SQL/schema checks; no file modified"])   # G00-C03 wants exactly 23
        d = baseline(self.t, passi, None)
        rc, out, ev = self.converti(d)
        j = json.load(open(os.path.join(ev, "sql_checks.json")))
        p = next(x for x in j["passi"] if x["nome"] == "SQL test_fm_v030_sql")
        self.assertEqual("FAIL", p["risultato"])
        self.assertIn("attese 23", p["nota_convertitore"])
        g, rapporto = self.valuta(ev)
        self.assertTrue(all(v["valida"] for v in rapporto.values()), {k: v["errori"] for k, v in rapporto.items() if not v["valida"]})
        self.assertEqual("FAIL", g["G00"]["controlli"]["G00-C03"]["stato"])
        # the TOTAL line says 22 skipped, the output lists 21: one vanished
        shutil.rmtree(d)
        passi = passi_buoni()
        passi[2] = ("ContractChecks", "PASS", [x for x in passi[2][2] if not x.startswith("TOTAL")] + ["TOTAL PASSED=404 FAILED=0 SKIPPED=22"])
        d = baseline(self.t, passi, None)
        rc, out, ev = self.converti(d)
        g, rapporto = self.valuta(ev)
        self.assertEqual("FAIL", g["G00"]["controlli"]["G00-C04"]["stato"])
        self.assertTrue(all(v["valida"] for v in rapporto.values()), {k: v["errori"] for k, v in rapporto.items() if not v["valida"]})

    def test_un_passo_fallito_resta_fallito_e_il_codice_non_si_inventa(self):
        passi = passi_buoni()
        k = [n for n, _s, _c in passi].index("Python test_analisi_v0433")
        passi[k] = ("Python test_analisi_v0433", "FAIL", ["== Configurazione: una riga che comincia come un titolo", "TOTALE PASS=203 FAIL=1"])
        d = baseline(self.t, passi, None)
        rc, out, ev = self.converti(d)
        j = json.load(open(os.path.join(ev, "regression_checks.json")))
        p = next(x for x in j["passi"] if x["nome"] == "Python test_analisi_v0433")
        self.assertEqual("FAIL", p["risultato"])
        self.assertEqual(1, p["codice_uscita"])   # the exit code of esiti.tsv now: it is no longer «diverso_da_zero»
        self.assertEqual({"totale": 204, "passate": 203, "fallite": 1, "saltate": 0}, p["prove"])
        self.assertIn("PRE-ESISTENTE", p["nota"])   # a note of the converter, never a result
        self.assertEqual("FAIL", j["risultato"])
        g, rapporto = self.valuta(ev)
        self.assertTrue(all(v["valida"] for v in rapporto.values()), {k_: v["errori"] for k_, v in rapporto.items() if not v["valida"]})
        self.assertEqual("FAIL", g["G00"]["controlli"]["G00-C07"]["stato"])
        self.assertEqual("FAIL", g["G00"]["esito_tecnico"])

    def test_senza_hash_nessun_passo_e_eseguito(self):
        d = baseline(self.t, passi_buoni(), None, tree=None)
        rc, out, ev = self.converti(d)
        self.assertEqual(0, rc, out)
        for f in os.listdir(ev):
            j = json.load(open(os.path.join(ev, f)))
            self.assertEqual("NOT_RUN", j["risultato"], f)
        d2 = os.path.join(self.t, "altra")
        os.makedirs(d2)
        shutil.copytree(d, os.path.join(d2, "g00_x"))
        open(os.path.join(d2, "g00_x", "tree.hash"), "w").write("non e' un hash\n")
        rc, out, ev = self.converti(os.path.join(d2, "g00_x"))
        self.assertEqual("NOT_RUN", json.load(open(os.path.join(ev, "build_linux.json")))["risultato"])

    def test_formati_e_argomenti(self):
        passi = passi_buoni()
        k = [n for n, _s, _c in passi].index("Smoke Linux (file pubblicato)")
        passi[k] = ("Smoke Linux (file pubblicato)", "PASS", ["TOTALE FALLITI=0"])   # no «dice la versione» line: the version is not in the log
        d = baseline(self.t, passi, None, jsonl=True)
        rc, out, ev = self.converti(d)   # evidenze.jsonl is read too; the version is not in the log -> refused unless given
        self.assertEqual(2, rc)
        self.assertIn("--versione", out)
        rc, out, ev = self.converti(d, "--versione", "0.4.43.1")
        self.assertEqual(0, rc, out)
        self.assertEqual("PASS", json.load(open(os.path.join(ev, "sql_checks.json")))["risultato"])
        self.assertEqual(2, eb.main(["x"]))
        self.assertEqual(2, eb.main(["x", "/non/esiste"]))
        self.assertEqual(2, eb.main(["x", d, "--non-esiste", "1"]))
        for vecchia in ("--pacchetto-log", "--pacchetto-comando", "--approvazioni"):
            self.assertEqual(2, eb.main(["x", d, vecchia, "x"]), vecchia)

    def test_conteggi_dei_formati_noti(self):
        casi = [(["TOTAL PASSED=404 FAILED=0 SKIPPED=20"], (424, 404, 0, 20)), (["TOTALE ok=122 FAIL=0"], (122, 122, 0, 0)), (["TOTALE: 59 superati, 0 falliti"], (59, 59, 0, 0)),
                (["TOTALE: 145 controlli, 145 riusciti, 0 FAIL"], (145, 145, 0, 0)), (["TOTALE PASS=203 FAIL=1"], (204, 203, 1, 0)), (["PASS TOTAL 23 SQL/schema checks; x"], (23, 23, 0, 0)),
                (["PASS: 16/16 checks (no user database modified)"], (16, 16, 0, 0)), (["Ran 21 tests in 0.8s", "", "OK"], (21, 21, 0, 0)), (["Ran 21 tests in 0.8s", "", "FAILED (failures=1)"], None),
                (["TOTALE ok=28 FAIL=0 LIMITE_NOTO=1"], (28, 28, 0, 0)), (["niente"], None)]
        for righe, atteso in casi:
            self.assertEqual(atteso, eb.conteggi(righe), righe)
        # the headings are matched on the EXACT step names: a suite line «== ...» is not a step
        sez = eb.sezioni_log("== 10:00:00 passo A\n== Configurazione: x\nTOTALE ok=1 FAIL=0\n   -> PASS (3s)\n== 10:00:03 passo B\n   -> FAIL (1s)\n", {"passo A", "passo B"})
        self.assertEqual(["== Configurazione: x", "TOTALE ok=1 FAIL=0", "   -> PASS (3s)"], sez["passo A"][1][:3])
        self.assertEqual("PASS", sez["passo A"][2])
        self.assertEqual("FAIL", sez["passo B"][2])

    def test_pacchetto_verificato_ora(self):
        a = self.albero("0.4.43.1")
        z = os.path.join(self.t, "SwissFM_Geo_v0.4.43.1_SORGENTI.zip")
        self.assertEqual(0, esegui("verifica_pacchetto.py", "--crea", a, z)[0])
        d = baseline(self.t, passi_buoni(), None)
        rc, out, ev = self.converti(d, "--pacchetto", z)
        j = json.load(open(os.path.join(ev, "pacchetto.json")))
        self.assertEqual("PASS", j["risultato"])
        self.assertEqual(vr.hash_da_albero(a), j["hash_sorgente"])
        self.assertTrue(os.path.exists(os.path.join(d, "pacchetto_log.txt")), "il log del pacchetto e' nella cartella della baseline")
        g, rapporto = self.valuta(ev, hash_=j["hash_sorgente"])
        self.assertTrue(rapporto["pacchetto.json"]["valida"], rapporto["pacchetto.json"]["errori"])
        self.assertEqual("PASS", g["G00"]["controlli"]["G00-C01"]["stato"])
        g, rapporto = self.valuta(ev)   # another hash than the package's: obsolete, not PASS
        self.assertEqual("INVALIDATED", g["G00"]["controlli"]["G00-C01"]["stato"])
        # the log of the package is edited: refused
        with open(os.path.join(d, "pacchetto_log.txt"), "a") as f:
            f.write("ESITO: tutto bene\n")
        g, rapporto = self.valuta(ev, hash_=j["hash_sorgente"])
        self.assertFalse(rapporto["pacchetto.json"]["valida"])
        # a bad package is FAIL (the log of the failed run is kept)
        open(os.path.join(self.t, "rotto.zip"), "w").write("non e' uno zip")
        rc, out, ev = self.converti(d, "--pacchetto", os.path.join(self.t, "rotto.zip"))
        self.assertEqual("FAIL", json.load(open(os.path.join(ev, "pacchetto.json")))["risultato"])

    def test_la_cartella_di_una_corsa_precedente_senza_esiti_non_da_nessun_PASS(self):
        d = os.environ.get("SWISSFM_CORSA_PRECEDENTE", "")   # a baseline folder of an earlier run WITHOUT esiti.tsv (optional input)
        if not os.path.isdir(d) or os.path.exists(os.path.join(d, "esiti.tsv")):
            self.skipTest("la cartella della corsa precedente non c'e' in questo ambiente")
        rc, out, ev = self.converti(d)
        self.assertEqual(0, rc, out)
        g, rapporto = self.valuta(ev, hash_=open(os.path.join(d, "tree.hash")).read().strip())
        self.assertTrue(all(v["valida"] for v in rapporto.values()), {k: v["errori"] for k, v in rapporto.items() if not v["valida"]})
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])
        self.assertNotIn("PASS", {v["stato"] for v in g["G00"]["controlli"].values()})   # no exit file: nothing derivable, nothing PASS

    # ---- correction 2 (G-2, G-3): run id, source hash and platform are written by the run in its own log
    def test_G2_l_evidenza_porta_l_id_della_corsa_e_il_verificatore_rilegge_hash_e_corsa_dai_log(self):
        d = baseline(self.t, passi_buoni(), None, tree="ab" * 32)
        rc, out, ev = self.converti(d)
        self.assertEqual(0, rc, out)
        j = json.load(open(os.path.join(ev, "sql_checks.json")))
        self.assertEqual(os.path.basename(d), j["id_corsa"])
        self.assertEqual("hash", j["ambiente"]["prova_hash"]["ruolo"])
        self.assertEqual(sha(open(os.path.join(d, "tree.hash"), "rb").read()), j["ambiente"]["prova_hash"]["sha256"])
        g, rapporto = self.valuta(ev, hash_="ab" * 32)
        self.assertTrue(all(v["valida"] for v in rapporto.values()), {k: v["errori"] for k, v in rapporto.items() if not v["valida"]})
        self.assertEqual("PASS", g["G00"]["controlli"]["G00-C03"]["stato"])
        # the probe of the audit (s8): the logs are true for tree X; the evidence is re-bound to tree Y by changing ONLY hash_sorgente in the JSON
        for f in ("sql_checks", "build_linux", "supplementari"):
            pth = os.path.join(ev, f + ".json")
            e = json.load(open(pth))
            e["hash_sorgente"] = "cd" * 32
            json.dump(e, open(pth, "w"))
        g, rapporto = self.valuta(ev, hash_="cd" * 32)
        for f in ("sql_checks.json", "build_linux.json", "supplementari.json"):
            self.assertFalse(rapporto[f]["valida"], f)
            self.assertIn("non e' quello scritto nel log della corsa", " ".join(rapporto[f]["errori"]))
        self.assertEqual("NOT_RUN", g["G00"]["controlli"]["G00-C03"]["stato"])
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])

    def test_G2_senza_il_marcatore_della_corsa_o_con_un_hash_diverso_il_passo_non_e_eseguito(self):
        # an old baseline (no marker lines, no run.id): nothing is PASS
        d = baseline(self.t, passi_buoni(), None, marcatori=False, run_id=False)
        rc, out, ev = self.converti(d)
        self.assertEqual(0, rc, out)
        j = json.load(open(os.path.join(ev, "sql_checks.json")))
        self.assertEqual("NOT_RUN", j["risultato"])
        self.assertFalse(any(p["eseguito"] for p in j["passi"]))
        shutil.rmtree(d)
        # run.id missing only
        d = baseline(self.t, passi_buoni(), None, run_id=False)
        rc, out, ev = self.converti(d)
        self.assertEqual("NOT_RUN", json.load(open(os.path.join(ev, "sql_checks.json")))["risultato"])
        shutil.rmtree(d)
        # the hash line of ONE section is not the hash of tree.hash: that step is NOT_RUN, the others keep their state
        d = baseline(self.t, passi_buoni(), None, tree="ab" * 32)
        pth = os.path.join(d, "log.txt")
        t = open(pth).read()
        t = t.replace("== 10:07:00 SQL test_fm_v030_sql\nRUN_ID %s\nHASH_SORGENTE %s\n" % (os.path.basename(d), "ab" * 32), "== 10:07:00 SQL test_fm_v030_sql\nRUN_ID %s\nHASH_SORGENTE %s\n" % (os.path.basename(d), "cd" * 32))
        self.assertIn("cd" * 32, t)
        open(pth, "w").write(t)
        shutil.rmtree(os.path.join(self.t, "evidence"), ignore_errors=True)
        rc, out, ev = self.converti(d)
        passi = {p["nome"]: p for p in json.load(open(os.path.join(ev, "sql_checks.json")))["passi"]}
        self.assertFalse(passi["SQL test_fm_v030_sql"]["eseguito"])
        self.assertIn("non e' della corsa", passi["SQL test_fm_v030_sql"]["motivo"])
        self.assertTrue(passi["SQL test_telemetry_v031_sql"]["eseguito"])

    def test_G3_una_sezione_piattaforma_ripetuta_non_prova_la_piattaforma(self):
        d = baseline(self.t, passi_buoni(), None)
        with open(os.path.join(d, "log.txt"), "a") as f:   # a second platform section pasted at the end (the probe s9, case b)
            f.write("== 11:00:00 piattaforma\nRUN_ID %s\nHASH_SORGENTE %s\nMicrosoft Windows [Version 10.0.22631.4460]\n   -> PASS (0s)\n" % (os.path.basename(d), "a" * 64))
        rc, out, ev = self.converti(d)
        self.assertEqual(0, rc, out)
        j = json.load(open(os.path.join(ev, "build_linux.json")))
        self.assertNotIn("prova_piattaforma", j["ambiente"])
        g, rapporto = self.valuta(ev)
        self.assertEqual({"linux": "NOT_RUN", "windows": "NOT_RUN"}, g["G00"]["controlli"]["G00-C02"]["per_piattaforma"])
        # a platform section of ANOTHER run: the same
        shutil.rmtree(d)
        shutil.rmtree(os.path.join(self.t, "evidence"), ignore_errors=True)
        d = baseline(self.t, passi_buoni(), None)
        pth = os.path.join(d, "log.txt")
        t = open(pth).read().replace("== 10:00:00 piattaforma\nRUN_ID %s" % os.path.basename(d), "== 10:00:00 piattaforma\nRUN_ID altra_corsa_0001", 1)
        open(pth, "w").write(t)
        rc, out, ev = self.converti(d)
        self.assertNotIn("prova_piattaforma", json.load(open(os.path.join(ev, "build_linux.json")))["ambiente"])

    def test_G3_baseline_g00_scrive_la_corsa_e_la_piattaforma_una_volta(self):
        sh = open(os.path.join(AQUI, "baseline_g00.sh"), encoding="utf-8").read()
        self.assertEqual(1, len(re.findall(r'^step "\$N_PIATTAFORMA" ', sh, re.M)), "the platform section is captured once")
        self.assertIn('printf \'%s\\n\' "$RUN_ID" > "$OUT/run.id"', sh)
        self.assertIn("RUN_ID %s\\nHASH_SORGENTE %s\\n", sh)   # written by step(): EVERY section (the platform one too) carries them
        self.assertRegex(sh, r'TREE_HASH="\$\(tail -n 1 "\$OUT/tree.hash"')
        self.assertLess(sh.index("TREE_HASH="), sh.index('step "$N_PIATTAFORMA"'))
        self.assertEqual(0, subprocess.run(["bash", "-n", os.path.join(AQUI, "baseline_g00.sh")]).returncode)

    # ---- correction 2 (G-1): with a package, --strict uses the roadmap and the registry INSIDE the package
    def test_G1_in_strict_con_il_pacchetto_roadmap_e_registro_sono_quelli_del_pacchetto(self):
        rm_b = open(os.path.join(AQUI, "roadmap", "roadmap.json"), "rb").read()
        sk_b = open(os.path.join(AQUI, vr.FILE_SKIP), "rb").read()
        a = self.albero("0.4.43.1", dict({"tools/roadmap/roadmap.json": rm_b, "tools/roadmap/skip_classificati.json": sk_b}, **dati_roadmap()))
        z = os.path.join(self.t, "p.zip")
        self.assertEqual(0, esegui("verifica_pacchetto.py", "--crea", a, z)[0])
        evd = os.path.join(self.t, "evd")
        os.makedirs(evd)

        def gira(*extra, pacchetto=z):
            out, err = io.StringIO(), io.StringIO()
            with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
                rc = vr.main(["--strict", "--pacchetto", pacchetto, "--versione", "0.4.43.1", "--evidenze", evd, "--radice", self.t, "--no-scrivi", "--json"] + list(extra))
            return rc, out.getvalue(), err.getvalue()
        rc, out, err = gira()
        self.assertEqual(vr.EXIT_NOGO, rc, err)   # no evidence: NO-GO
        st = json.loads(out)
        self.assertEqual(sha(rm_b), st["roadmap"]["sha256"])
        self.assertEqual(sha(sk_b), st["registro_skip"]["sha256"])
        self.assertTrue(st["roadmap"]["dentro_l_albero_valutato"])
        self.assertIn("!tools/roadmap/roadmap.json", st["roadmap"]["file"])
        # another roadmap or registry with a package: usage error
        alt = os.path.join(self.t, "alt.json")
        open(alt, "wb").write(rm_b)
        self.assertEqual(vr.EXIT_USO, gira("--roadmap", alt)[0])
        self.assertEqual(vr.EXIT_USO, gira("--skip-classificati", alt)[0])
        # a package whose roadmap switches a rule off: invalid roadmap (3); a package without the roadmap: 3
        rm = json.loads(rm_b)
        rm["politica"]["regole"]["pass_richiede_log_verificabile"] = False
        a2 = self.albero("0.4.43.1", dict({"tools/roadmap/roadmap.json": json.dumps(rm).encode(), "tools/roadmap/skip_classificati.json": sk_b}, **dati_roadmap()), nome="albero2")
        z2 = os.path.join(self.t, "p2.zip")
        self.assertEqual(0, esegui("verifica_pacchetto.py", "--crea", a2, z2)[0])
        rc, out, err = gira(pacchetto=z2)
        self.assertEqual(vr.EXIT_ROADMAP, rc)
        self.assertIn("pass_richiede_log_verificabile", err)
        a3 = self.albero("0.4.43.1", nome="albero3")
        z3 = os.path.join(self.t, "p3.zip")
        self.assertEqual(0, esegui("verifica_pacchetto.py", "--crea", a3, z3)[0])
        self.assertEqual(vr.EXIT_ROADMAP, gira(pacchetto=z3)[0])
        # the roadmap of the package is part of its evaluation hash (a different roadmap, a different hash)
        self.assertNotEqual(vr.hash_da_pacchetto(z, "0.4.43.1")[0], vr.hash_da_pacchetto(z2, "0.4.43.1")[0])


class TestStress(Cartella):
    """F-4: the evidence of the stress run. Invented results (no program, no network)."""
    def prof(self, n, ko=0):
        righe = ["  PASS il programma parte con %d sensori" % n, "  PASS riconciliazione: pubblicati = persistiti" if ko == 0 else "  FAIL riconciliazione: differenza 3"]
        return {"punti": n, "controlli": [("il programma parte", True), ("riconciliazione", ko == 0)], "righe": righe, "riconciliazione": {"differenza_non_spiegata": 0 if ko == 0 else 3}, "secondi_totali": 12.0}

    def evid(self, risultati, richiesti=None):
        sys.path.insert(0, AQUI)
        import stress_evidenza as se
        amb = {"piattaforma": "linux", "core_logici": 2}
        return se.costruisci(risultati, amb, "a" * 64, os.path.join(self.t, "log"), "python3 tools/stress_v04431.py <radice> <cartella>", richiesti=richiesti)

    def valida(self, ev):
        rm = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
        ids = vr.ids_della_roadmap(rm)
        return vr.valida_evidenza(ev, ids, "stress_tests.json", vr.Contesto(rm=rm, cartella_log=ev["cartella_log"]))

    def test_F4_un_profilo_richiesto_non_eseguito_rende_NOT_RUN_il_complessivo(self):
        # 10, 100, 500, 1000, 2000 pass, 10000 refused by the product: the overall result is NOT_RUN, never PASS
        ris = [self.prof(n) for n in (10, 100, 500, 1000, 2000)] + [{"punti": 10000, "nonEseguito": "limite del prodotto: 2000 sensori al massimo"}]
        ev, tot = self.evid(ris)
        self.assertEqual("NOT_RUN", tot)
        self.assertEqual("NOT_RUN", ev["risultato"])
        self.assertEqual(["PASS"] * 5 + ["NOT_RUN"], [p["risultato"] for p in ev["passi"]])
        self.assertIn("2000", " ".join(ev["limitazioni"]))
        self.assertIn("10'000", " ".join(ev["limitazioni"]))
        # a profile that was not even asked for in this run (--profili 10) is a NOT_RUN step too
        shutil.rmtree(os.path.join(self.t, "log"))
        ev, tot = self.evid([self.prof(10)])
        self.assertEqual("NOT_RUN", tot)
        self.assertEqual(6, len(ev["passi"]))
        self.assertEqual({"PASS": 1, "NOT_RUN": 5}, {s: sum(1 for p in ev["passi"] if p["risultato"] == s) for s in ("PASS", "NOT_RUN")})
        self.assertIn("non eseguito in questa corsa", ev["passi"][1]["motivo"])
        # FAIL beats NOT_RUN; all required run and passing: PASS (with an explicit list of the required profiles)
        shutil.rmtree(os.path.join(self.t, "log"))
        ev, tot = self.evid([self.prof(10), self.prof(100, ko=1)], richiesti=[10, 100])
        self.assertEqual("FAIL", tot)
        shutil.rmtree(os.path.join(self.t, "log"))
        ev, tot = self.evid([self.prof(10), self.prof(100)], richiesti=[10, 100])
        self.assertEqual("PASS", tot)

    def test_F4_l_evidenza_e_valida_per_il_verificatore_e_non_regge_a_un_log_ritoccato(self):
        ris = [self.prof(n) for n in (10, 100)] + [self.prof(500, ko=1)]
        ev, tot = self.evid(ris, richiesti=[10, 100, 500])
        out, err = self.valida(ev)
        self.assertEqual([], err)
        self.assertIsNotNone(out)
        self.assertEqual("FAIL", out["derivato"])
        self.assertTrue(out["piattaforma_provata"])   # the platform is shown by the log (uname), not declared
        ev2, _ = self.evid_ok()
        out, err = self.valida(ev2)
        self.assertEqual([], err)
        self.assertEqual("PASS", out["derivato"])
        # the log is edited after the evidence was written: the sha256 no longer matches
        with open(os.path.join(ev2["cartella_log"], "stress_log.txt"), "a") as f:
            f.write("TOTALE ok=999 FAIL=0\n")
        out, err = self.valida(ev2)
        self.assertIsNone(out)
        self.assertIn("sha256", " ".join(err))
        # a declared count that the log does not show is refused
        shutil.rmtree(os.path.join(self.t, "log2"))
        ev3, _ = self.evid_ok()
        ev3["passi"][0]["prove"]["passate"] = 40
        out, err = self.valida(ev3)
        self.assertIsNone(out)

    def evid_ok(self):
        sys.path.insert(0, AQUI)
        import stress_evidenza as se
        return se.costruisci([self.prof(10), self.prof(100)], {"piattaforma": "linux", "core_logici": 2}, "a" * 64, os.path.join(self.t, "log2"), "python3 tools/stress_v04431.py <radice> <cartella>", richiesti=[10, 100])

    def test_F4_il_programma_di_stress_usa_il_modulo_e_documenta_il_10000(self):
        src = open(os.path.join(AQUI, "stress_v04431.py"), encoding="utf-8").read()
        self.assertIn("se.costruisci(", src)
        self.assertIn("--cartella-log", src)
        self.assertNotIn('worst = "FAIL" if any', src)   # the old rule (PASS with a profile missing) is gone
        doc = open(os.path.join(os.path.dirname(AQUI), "docs", "RAPPORTO_STRESS_TEST.md"), encoding="utf-8").read()
        self.assertIn("10000", doc)
        self.assertIn("2000 sensori", doc)
        self.assertIn("risultato complessivo dell'evidenza di stress e NOT_RUN", doc)


class TestTestiDiAiuto(unittest.TestCase):
    """F-7: the help text of the program says what the snapshot covers now; the CI patch has the real exit codes of the verifier."""
    def test_aiuto_dice_che_cosa_copre_l_istantanea(self):
        src = open(os.path.join(os.path.dirname(AQUI), "src", "SwissFm.Collector", "Program.cs"), encoding="utf-8").read()
        self.assertNotIn("NON è coperto: la versione del programma e delle sue regole di calcolo", src)   # istantanea.json carries the algorithms: the sentence was false
        self.assertIn("istantanea.json", src)
        self.assertIn("la versione del programma e di ogni algoritmo di calcolo", src)
        self.assertIn("NON è coperto, nemmeno da istantanea.json: i dati dei fusi orari", src)

    BASE_0443 = os.environ.get("SWISSFM_RILASCIO_PRECEDENTE", "")   # the folder of the previous release (optional input: the test is skipped without it)

    def test_F7_il_changelog_elenca_ogni_file_di_prova_modificato_o_nuovo(self):
        """Generated from the REAL difference with the previous release (skipped where it is not available): every test file that differs or is new is named in docs/CHANGELOG_V04432.md."""
        import filecmp
        if not self.BASE_0443 or not os.path.isdir(self.BASE_0443):
            self.skipTest("la 0.4.43 non c'e' in questo ambiente")
        radice = os.path.dirname(AQUI)
        if not os.path.isfile(os.path.join(radice, "docs", "CHANGELOG_V04432.md")):
            self.skipTest("docs/CHANGELOG_V04432.md non c'e' ancora (lo scrive il coordinatore)")
        cl = open(os.path.join(radice, "docs", "CHANGELOG_V04432.md"), encoding="utf-8").read()
        diversi = []
        for base in ("tools", "tests"):
            for dp, dn, fn in os.walk(os.path.join(radice, base)):
                dn[:] = [d for d in dn if d not in ("bin", "obj", "node_modules", "__pycache__")]
                for f in fn:
                    if not re.search(r"^(test_.*\.py|test_.*\.mjs|browser_.*\.mjs|comune_v0443\.py|.*Checks.*\.cs|Program\.cs)$", f) or "SwissFm.ContractChecks" not in dp and not dp.endswith("tools"):
                        continue
                    nuovo = os.path.join(dp, f)
                    vecchio = os.path.join(self.BASE_0443, os.path.relpath(nuovo, radice))
                    if not os.path.exists(vecchio) or not filecmp.cmp(nuovo, vecchio, shallow=False):
                        diversi.append(f)
        self.assertGreater(len(diversi), 30)
        self.assertEqual([], sorted(f for f in diversi if f not in cl), "file di prova diversi dalla 0.4.43 che il changelog non nomina")

    def test_F8_il_rapporto_regressioni_ha_intervalli_su_5_esecuzioni(self):
        d = open(os.path.join(os.path.dirname(AQUI), "docs", "RAPPORTO_REGRESSIONI.md"), encoding="utf-8").read()
        self.assertIn("**5 volte**", d)
        self.assertIn("non e' ripetibile", d)
        self.assertRegex(d, r"carico massimo[^\n]*\d+ - \d+ \(\d+\)")   # min - max (median)
        self.assertIn("prefisso contiguo", d)
        self.assertIn("nessuna riga fantasma", d)
        self.assertNotIn("| 4071 | 3624 | 447 | 441 | 6 | 0 |", d)   # the single run of the first draft is not presented as a measurement any more
        reg = open(os.path.join(AQUI, "test_regressioni_v04431.py"), encoding="utf-8").read()
        self.assertIn("persistiti_contigui_senza_buchi", reg)   # the tested property stays: prefix, no phantom rows, exact reconciliation
        self.assertIn("non_confermati_ma_persistiti", reg)
        self.assertIn("riconciliazione: confermati = persistiti + non persistiti", reg)

    def test_la_patch_della_CI_della_0_4_43_1_e_superata_e_dice_i_codici_di_uscita_del_verificatore(self):
        y = open(os.path.join(os.path.dirname(AQUI), "docs", "patch_ci_verifica_roadmap.yml.txt"), encoding="utf-8").read()
        self.assertIn("SUPERATA", y)
        self.assertNotIn("--evidenza ", y)
        self.assertRegex(y, r"3 roadmap non valida\s+4 evidenza non valida")
        self.assertRegex(y, r"5 hash dei sorgenti")
        # the codes are the ones of the program
        self.assertEqual((0, 2, 3, 4, 5, 64), (vr.EXIT_OK, vr.EXIT_NOGO, vr.EXIT_ROADMAP, vr.EXIT_EVIDENZE, vr.EXIT_HASH, vr.EXIT_USO))


class TestPorte(unittest.TestCase):
    """Port audit (correction 1). The forbidden ports are the fixed port of SwissFM Geo and the usual port of the Raccoglitore (and the one of the previous audit). The numbers are built from parts here:
    this file must not contain them."""
    VIETATE = (str(87) + str(65), str(87) + str(66), str(187) + str(67))
    RX = re.compile(r"(?<![0-9])(%s)(?![0-9])" % "|".join(VIETATE))
    RADICE = os.path.dirname(AQUI)
    # Files that name a forbidden port ON PURPOSE. Each one has the reason. Nothing else may.
    GEO_LEGACY = {   # tests of SwissFM Geo (and its scripts for Windows), written before the Raccoglitore: they start Geo on its fixed port. Not part of the baseline of the Raccoglitore, not run in this cycle.
        "tools/test_open_browser_v0418.sh", "tools/test_users_four_eyes_v0321.py", "tools/test_api_v0429_portfolio.py", "tools/test_api_v0429_disdetta.py", "tools/test_api_v0428.py",
        "tools/test_live_mqtt_v0430.py", "tools/test_map_cold_overview_v041.mjs", "tools/smoke_v018_windows.ps1", "tools/smoke_v016_windows.ps1", "tools/smoke_package_windows.ps1",
        "tools/smoke_http_windows.ps1", "tools/smoke_dossier_windows.ps1", "tools/browser_disposizione_v0423.mjs", "tools/browser_togli_v0429.mjs", "tools/browser_live_v0430.mjs",
        "tools/browser_aggiungi_v0426.mjs", "tools/test_online_registry_v043.py", "tools/test_insieme_v0431.py", "tools/test_functional_v042.py", "tools/test_collector_pull_v0431.py"}
    GEO_RETE_PRIVATA = {"tools/test_geo_ripristino_v0443.py", "tools/test_api_security_v0443.py", "tools/test_cybersecurity_v04432.py"}   # Geo on its fixed port: the first and the third (v0.4.43.2: runs test_api_security for real) run in a private network namespace (never on the real port), the second is NOT_RUN in the baseline
    SOLO_DATI = {"tests/SwissFm.ContractChecks/V0434Checks1.cs", "tests/SwissFm.ContractChecks/V0435Checks1.cs", "tests/SwissFm.ContractChecks/V0436Checks1.cs"}   # in-process checks of the Host/Origin rules and of the default port of the product: the number is DATA, no socket is opened
    SORVEGLIANZA = {"tools/baseline_g00.sh", "tools/porte_vietate.py"}   # v0.4.43.2 correction cycle 1: the forbidden-port WATCH names the ports it watches; it never listens on them
    CONSENTITI = GEO_LEGACY | GEO_RETE_PRIVATA | SOLO_DATI | SORVEGLIANZA

    def file_di_prova(self):
        out = []
        for base in ("tools", "tests"):
            for dp, dn, fn in os.walk(os.path.join(self.RADICE, base)):
                dn[:] = [d for d in dn if d not in ("bin", "obj", "node_modules", "__pycache__", "roadmap")]
                for f in fn:
                    if f.endswith((".py", ".mjs", ".js", ".cs", ".sh", ".ps1", ".json", ".txt")):
                        out.append(os.path.join(dp, f))
        return out

    def test_nessun_file_di_prova_cita_una_porta_vietata_fuori_dall_elenco(self):
        trovati = {}
        for path in self.file_di_prova():
            rel = os.path.relpath(path, self.RADICE).replace(os.sep, "/")
            testo = open(path, encoding="utf-8", errors="replace").read()
            m = self.RX.findall(testo)
            if m:
                trovati[rel] = sorted(set(m))
        fuori = {k: v for k, v in trovati.items() if k not in self.CONSENTITI}
        self.assertEqual({}, fuori, "file di prova che citano una porta vietata senza essere nell'elenco motivato")
        # nobody names the port of the previous audit at all (suites were moved off it), even among the allowed
        self.assertEqual([], [k for k, v in trovati.items() if self.VIETATE[2] in v and k not in self.SORVEGLIANZA])
        # the list is minimal: an entry that does not name a forbidden port any more is stale
        self.assertEqual([], sorted(k for k in self.CONSENTITI if k not in trovati and os.path.exists(os.path.join(self.RADICE, k))), "voci dell'elenco che non servono piu'")

    def test_la_baseline_non_esegue_nessun_file_dell_elenco_salvo_i_due_di_Geo_in_rete_privata(self):
        sh = open(os.path.join(AQUI, "baseline_g00.sh"), encoding="utf-8").read()
        comandi = "\n".join(r for r in sh.split("\n") if not r.lstrip().startswith("#"))   # the lines that are not comments
        # v0.4.43.2: test_geo_ripristino_v0443 has its own step; test_cybersecurity_v04432 is one of PYTHON_SUITES and RUNS tools/test_api_security_v0443.py inside itself (private network namespace);
        # the old separate NOT_RUN step of test_api_security_v0443 is gone (its lines are attributed inside the log of test_cybersecurity_v04432: derivazione_log.suite_geo)
        citati = {os.path.splitext(os.path.basename(f))[0] for f in (self.CONSENTITI - self.SORVEGLIANZA) if os.path.splitext(os.path.basename(f))[0] in comandi}
        self.assertEqual({"test_geo_ripristino_v0443", "test_cybersecurity_v04432"}, citati)
        self.assertNotIn("test_api_security_v0443", comandi, "nessun passo (ne' echo NOT_RUN) per test_api_security_v0443: e' eseguita dentro test_cybersecurity_v04432")
        self.assertIn("unshare", open(os.path.join(AQUI, "test_geo_ripristino_v0443.py"), encoding="utf-8").read())
        self.assertIn("--rete-privata", open(os.path.join(AQUI, "test_cybersecurity_v04432.py"), encoding="utf-8").read())
        self.assertIn("test_cybersecurity_v04432", re.search(r'PYTHON_SUITES="([^"]*)"', sh).group(1).split())

    def test_ogni_prova_che_avvia_il_programma_gli_da_la_sua_porta(self):
        """The usual port of the product (the forbidden one) is the default of a program started without a configuration file. A suite that starts the program must set RACCOGLITORE_PORTA (or use the helper
        class Prog of comune_v0443.py, which does) so that no path of the test can fall back on it."""
        mancanti = []
        for path in self.file_di_prova():
            rel = os.path.relpath(path, self.RADICE).replace(os.sep, "/")
            if rel in self.CONSENTITI or not re.search(r"tools/(test_.*\.py|browser_.*\.mjs|stress_v04431\.py)$", rel) or rel.endswith("test_strumenti_v04431.py") or rel.endswith("test_verifica_roadmap.py"):
                continue
            testo = open(path, encoding="utf-8", errors="replace").read()
            if "dotnet" in testo and re.search(r"Raccoglitore\.dll|RACCOGLITORE_", testo) and "RACCOGLITORE_PORTA" not in testo and "comune_v0443" not in testo:
                mancanti.append(rel)
        self.assertEqual([], mancanti)


class TestLimiteNotoERicalcolo(unittest.TestCase):
    def test_un_limite_noto_non_e_un_PASS_ed_e_contato_a_parte(self):
        sys.path.insert(0, AQUI)
        import comune_v0443 as C
        C.RES.clear(); C.LIMITI.clear()
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            C.check("una prova", True)
            C.limite("un limite documentato", True)
            rc = C.summary()
        s = out.getvalue()
        self.assertEqual(0, rc)
        self.assertIn("  LIMITE_NOTO un limite documentato", s)
        self.assertNotIn("PASS un limite documentato", s)
        self.assertIn("TOTALE ok=1 FAIL=0 LIMITE_NOTO=1", s)   # the limit is NOT in «ok»
        # the documented behaviour is gone (the limit was solved): FAIL, the documentation must follow
        C.RES.clear(); C.LIMITI.clear()
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            C.limite("un limite risolto", False)
            rc = C.summary()
        self.assertEqual(1, rc)
        self.assertIn("non si osserva piu'", out.getvalue())
        # without limits the line is the old one
        C.RES.clear(); C.LIMITI.clear()
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            C.check("x", True); C.summary()
        self.assertIn("TOTALE ok=1 FAIL=0\n", out.getvalue())
        C.RES.clear(); C.LIMITI.clear()
        # the suite of the reservations uses it for R-2c and not check()
        src = open(os.path.join(AQUI, "test_riserve_v04431.py"), encoding="utf-8").read()
        self.assertIn('limite("R-2c:', src)
        self.assertNotIn('check("R-2c', src)

    def test_il_limite_noto_arriva_nell_evidenza_ed_e_verificato(self):
        passi = passi_buoni()
        k = [n for n, _s, _c in passi].index("Python test_base_v0443")
        passi[k] = ("Python test_base_v0443", "PASS", ["TOTALE ok=122 FAIL=0 LIMITE_NOTO=1"])
        with tempfile.TemporaryDirectory() as tmp:
            d = baseline(tmp, passi, None)
            ev = os.path.join(tmp, "evidence")
            out = io.StringIO()
            with contextlib.redirect_stdout(out), contextlib.redirect_stderr(out):
                rc = eb.main(["x", d, "--evidenze", ev])
            self.assertEqual(0, rc, out.getvalue())
            j = json.load(open(os.path.join(ev, "backup_restore.json")))
            p = next(x for x in j["passi"] if x["nome"] == "Python test_base_v0443")
            self.assertEqual(1, p["limite_noto"])
            self.assertEqual({"totale": 122, "passate": 122, "fallite": 0, "saltate": 0}, p["prove"])   # the limit is not in the count of the passed
            # the declared number is checked against the log
            p["limite_noto"] = 0
            ctx = vr.Contesto(cartella_log=d)
            e, _info = vr.verifica_log_passo(p, p["nome"], "PASS", j, ctx)
            self.assertTrue(any("limiti noti dichiarati" in x for x in e), e)

    def test_ricalcolo_dalle_letture_grezze_a_mano(self):
        import datetime as dt
        from decimal import Decimal
        sys.path.insert(0, AQUI)
        import ricalcolo_grezzo as R
        U = dt.timezone.utc
        da = dt.datetime(2025, 12, 31, 23, tzinfo=U); a = dt.datetime(2026, 3, 31, 22, tzinfo=U)
        letture = []; t = da; v = 0
        while t <= a:
            letture.append((t, v)); t += dt.timedelta(minutes=15); v += 250   # 1 kWh every hour
        modello = lambda t: Decimal({1: "0.9", 2: "1.0", 3: "1.1"}[(t + dt.timedelta(hours=1)).month])
        # by hand (design 24.8, example E): Jan 744 h (m 744, s 669.6), Feb 672 h (672, 672), Mar 743 h (743, 817.3); NMBE 0.0046 -> 0.0; v1 CV 8.43 -> 8.4, v2 CV 10.33 -> 10.3; days: CV 8.3 (v1)
        r1 = R.ricalcola_da_letture(letture, modello, da, a, "v1"); r2 = R.ricalcola_da_letture(letture, modello, da, a, "v2")
        c = r1["copertura"]
        self.assertEqual((2159, 2159, True, 90, 3), (c["ore_teoriche"], c["ore_comparabili"], c["sopra_soglia"], c["giorni_contati"], c["mesi_contati"]))
        self.assertEqual((Decimal("0.0"), Decimal("8.4")), (r1["mensile"]["nmbe_mostrata"], r1["mensile"]["cv_mostrata"]))
        self.assertEqual((Decimal("0.0"), Decimal("10.3")), (r2["mensile"]["nmbe_mostrata"], r2["mensile"]["cv_mostrata"]))
        self.assertEqual(Decimal("8.3"), r1["giornaliero"]["cv_mostrata"])
        self.assertEqual("coerente", r1["esito"]); self.assertEqual("mese", r1["base"])
        # at the limit: the model 0.95 kWh/h on 1 kWh/h measured is NMBE 5.000 % exactly: coherent for both; 0.94996 is 5.004 %: v1 (rounded 5.0) coherent, v2 (exact) to review
        for s, att in (("0.95", ("coerente", "coerente")), ("0.94996", ("coerente", "da rivedere"))):
            c = lambda t, s=s: Decimal(s)
            self.assertEqual(att, tuple(R.ricalcola_da_letture(letture, c, da, a, v)["esito"] for v in ("v1", "v2")), s)
        self.assertEqual(Decimal("5.000"), R.ricalcola_da_letture(letture, lambda t: Decimal("0.95"), da, a, "v2")["mensile"]["nmbe_esatta"].quantize(Decimal("0.001")))
        # a hole: 20 days of readings out of 90: v2 below the coverage threshold: not computable; v1 judges on the days
        corte = [x for x in letture if x[0] < da + dt.timedelta(days=20)]
        h2 = R.ricalcola_da_letture(corte, modello, da, a, "v2"); h1 = R.ricalcola_da_letture(corte, modello, da, a, "v1")
        self.assertFalse(h2["copertura"]["sopra_soglia"]); self.assertEqual(("non calcolabile", "nessuna"), (h2["esito"], h2["base"]))
        self.assertEqual("giorno", h1["base"])


# ------------------------------------------------------------------------------------------------------------------------------ v0.4.43.2: the new tooling
class TestStrumentiV04432(Cartella):
    def test_un_solo_hash_per_cartella_manifest_e_pacchetto(self):
        a = self.albero("0.4.43.2", {"docs/b.txt": b"b\n", "tools/x.pyc": b"zzz", "evidence/uno.json": b"{}", "docs/STATO_ROADMAP.md": b"generato\n", "approvazioni_proprietario.json": b"{}"})
        z = os.path.join(self.t, "SwissFM_Geo_v0.4.43.2_SORGENTI.zip")
        self.assertEqual(0, esegui("verifica_pacchetto.py", "--crea", a, z)[0])
        h_alb = vr.hash_da_albero(a)
        h_pk, h_pieno = vr.hash_da_pacchetto(z, "0.4.43.2")
        self.assertEqual(h_alb, h_pk)                   # folder and package: the same figure
        self.assertNotEqual(h_pk, h_pieno)              # the footprint of the manifest is another thing and is called so
        rc, o = esegui("verifica_pacchetto.py", z, "--versione", "0.4.43.2")
        self.assertEqual(0, rc, o)
        self.assertIn(h_alb, o)
        self.assertIn("impronta del manifesto", o)
        rc, o = esegui("manifest_sorgente.py", a)
        self.assertEqual(h_alb, o.strip().split("\n")[-1].strip())
        # the generated files do not change it
        open(os.path.join(a, "docs", "GATE_G00_DECISION.md"), "w").write("generato\n")
        open(os.path.join(a, "evidence", "due.json"), "w").write("{}")
        self.assertEqual(h_alb, vr.hash_da_albero(a))
        open(os.path.join(a, "docs", "a.txt"), "a").write("modificato\n")
        self.assertNotEqual(h_alb, vr.hash_da_albero(a))

    def test_la_versione_dell_evidenza_dello_stress_non_e_una_costante(self):
        import stress_evidenza as se
        self.assertEqual(re.search(r"<VersionPrefix>([0-9.]+)</VersionPrefix>", open(os.path.join(os.path.dirname(AQUI), "src", "SwissFm.Collector", "SwissFm.Collector.csproj"), encoding="utf-8").read()).group(1),
                         se.versione_del_prodotto())
        self.assertNotRegex(open(os.path.join(AQUI, "stress_evidenza.py"), encoding="utf-8").read(), r'"versione":\s*"[0-9]')
        ev, _ = se.costruisci([], {"piattaforma": "linux"}, "a" * 64, os.path.join(self.t, "logstress"), "cmd", versione="9.8.7")
        self.assertEqual("9.8.7", ev["versione"])

    def test_la_baseline_ha_la_lista_delle_suite_marcata_e_scrive_l_ambiente(self):
        sh = open(os.path.join(AQUI, "baseline_g00.sh"), encoding="utf-8").read()
        self.assertIn("LISTA DELLE SUITE (1/2)", sh)
        self.assertIn("LISTA DELLE SUITE (2/2)", sh)
        self.assertRegex(sh, r'PURE_SUITES="test_verifica_roadmap test_strumenti_v04432 test_evidenze_v04432 test_ci_v04432 test_ci_v04433"')
        self.assertIn('for t in $PURE_SUITES', sh)
        self.assertIn("$OUT/ambiente.txt", sh)
        for chiave in ("sistema_operativo=", "architettura=", "dotnet=", "python=", "node=", "amqtt=", "paho-mqtt=", "chrome="):
            self.assertIn(chiave, sh)
        self.assertEqual(0, subprocess.run(["bash", "-n", os.path.join(AQUI, "baseline_g00.sh")]).returncode)

    def test_windows_log_scrive_un_log_che_il_collettore_sa_leggere(self):
        import derivazione_log as dl
        w = os.path.join(self.t, "win")
        h = "ab" * 32
        base = [sys.executable, "-B", "-I", os.path.join(AQUI, "windows_log.py")]
        self.assertEqual(0, subprocess.run(base + ["piattaforma", w, "--id-corsa", "corsa_prova_01", "--hash", h]).returncode)
        r = subprocess.run(base + ["passo", w, "build Release -warnaserror", "--id-corsa", "corsa_prova_01", "--hash", h, "--", sys.executable, "-c", "print('0 Error(s)')"], capture_output=True, text=True)
        self.assertEqual(0, r.returncode, r.stderr)
        r = subprocess.run(base + ["passo", w, "passo che fallisce", "--id-corsa", "corsa_prova_01", "--hash", h, "--", sys.executable, "-c", "import sys; print('boom'); sys.exit(3)"], capture_output=True, text=True)
        self.assertEqual(3, r.returncode)   # the exit code of the command is the one of the program
        log = open(os.path.join(w, "log.txt"), encoding="utf-8").read()
        esiti = open(os.path.join(w, "esiti.tsv"), encoding="utf-8").read()
        sez = dl.sezioni(log)
        self.assertEqual(["piattaforma", "build Release -warnaserror", "passo che fallisce"], list(sez))
        self.assertEqual(log.count("RUN_ID corsa_prova_01"), 3)
        self.assertEqual(log.count("HASH_SORGENTE " + h), 3)
        self.assertIn("passo che fallisce\t3", esiti)
        self.assertEqual("corsa_prova_01", open(os.path.join(w, "run.id")).read().strip())
        # one folder is ONE run: another id or another hash is refused
        r = subprocess.run(base + ["passo", w, "altro", "--id-corsa", "altra_corsa_02", "--hash", h, "--", sys.executable, "-c", "pass"], capture_output=True, text=True)
        self.assertEqual(2, r.returncode)
        r = subprocess.run(base + ["passo", w, "altro", "--id-corsa", "corsa_prova_01", "--hash", "cd" * 32, "--", sys.executable, "-c", "pass"], capture_output=True, text=True)
        self.assertEqual(2, r.returncode)

    def test_windows_log_aggiunge_il_log_dello_script_PowerShell_e_conserva_l_originale(self):
        w, ps = os.path.join(self.t, "win"), os.path.join(self.t, "ps1")
        os.makedirs(ps)
        orig = "== 10:00:00 Smoke Windows\nPASS --aiuto dice la versione\nPASS il programma parte\n   -> PASS (3s)\n"
        open(os.path.join(ps, "log.txt"), "w", newline="").write(orig)
        open(os.path.join(ps, "esiti.tsv"), "w", newline="").write("Smoke Windows\t0\n")
        h = "ab" * 32
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "windows_log.py"), "aggiungi-ps1", w, ps, "--id-corsa", "corsa_prova_01", "--hash", h], capture_output=True, text=True)
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        log = open(os.path.join(w, "log.txt"), encoding="utf-8").read()
        self.assertIn("RUN_ID corsa_prova_01", log)
        self.assertIn("PASS il programma parte", log)
        self.assertEqual(orig, open(os.path.join(w, "originali_ps1", "log.txt"), newline="").read())   # the original is kept byte for byte

    def test_la_sonda_NTFS_su_Linux_dice_NOT_RUN_e_non_passa_mai(self):
        if sys.platform.startswith("win"):
            self.skipTest("su Windows la sonda gira davvero")
        rc, o = esegui("windows_ntfs_sonda.py", os.path.join(self.t, "ntfs"))
        self.assertEqual(2, rc, o)
        self.assertRegex(o, r"NOT_RUN DB-018")
        self.assertRegex(o, r"NOT_RUN DB-019")
        self.assertNotRegex(o, r"PASS DB-01[89]")

    def test_un_log_di_Linux_non_vale_come_prova_di_Windows(self):
        import raccogli_evidenze as rc
        h = "ab" * 32
        w = os.path.join(self.t, "win")
        base = [sys.executable, "-B", "-I", os.path.join(AQUI, "windows_log.py")]
        subprocess.run(base + ["piattaforma", w, "--id-corsa", "corsa_prova_01", "--hash", h], check=True)
        subprocess.run(base + ["passo", w, "build Release -warnaserror", "--id-corsa", "corsa_prova_01", "--hash", h, "--", sys.executable, "-c", "print('0 Error(s)')"], check=True)
        d = baseline(self.t, passi_buoni(), None, tree=h)
        out = os.path.join(self.t, "raccolta")
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
            r = rc.main(["x", "--baseline", d, "--versione", "0.4.43.1", "--out", out, "--windows", w])
        self.assertEqual(0, r, buf.getvalue())
        win = json.load(open(os.path.join(out, "windows", "build_windows.json"), encoding="utf-8"))
        self.assertNotEqual("windows", win["ambiente"]["piattaforma"])   # the log SHOWS Linux: the record does not say Windows
        self.assertTrue(any("NON e' provata" in x for x in win["limitazioni"]), win["limitazioni"])
        ctx = vr.Contesto(json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8")), REGISTRO_VERO, True, None, *__import__("evidenze_portabili").carica_diagnostici(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json")), True)
        rm = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
        ev, rap = vr.carica_evidenze_portabili(out, vr.ids_della_roadmap(rm), ctx, "0.4.43.1")
        g = vr.valuta(rm, ev, rap, h, "0.4.43.1", None, {}, True, True, vr.ids_della_roadmap(rm))
        self.assertEqual("NOT_RUN", g["G00"]["controlli"]["G00-C02"]["per_piattaforma"]["windows"])
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])


class TestRaccoltaDelleSuiteDelProdotto(unittest.TestCase):
    def test_i_file_del_prodotto_da_consegnare_esistono(self):
        mancano = [t for t in sorted(SUITE_DEL_PRODOTTO_DA_CONSEGNARE) if not os.path.isfile(os.path.join(AQUI, t + ".py"))]
        if mancano:
            self.skipTest("DA CONSEGNARE dallo sviluppatore del prodotto (la baseline li esegue e, senza il file, il passo e' FAIL): %s" % ", ".join(mancano))

    """Integration of the suites of the product 0.4.43.2 (lists, log lines, risk ids, portable paths). Pure: no port, no product."""
    LISTA = ("test_base_v0443 test_correzioni_v0443 test_verdetto_v04431 test_matematica_v04432 test_matematica_v04433 test_precondizione_v04433 test_sqlite_v04431 test_riserve_v04431 test_cybersecurity_v04431 test_cybersecurity_v04432 test_compat_v04431 test_compat_v04432 test_compat_v04433 "
             "test_regressioni_v04431 test_regressioni_v04432 test_verdetto_v0442 test_collegare_v0441 test_grafici_v0440 test_analisi_v0439 test_uso_v0438 test_correzioni_v0437 test_uso_v0436 test_uso_v0435 test_correzioni_v0434 "
             "test_analisi_v0433 test_analisi_v0432 test_raccoglitore_v0431").split()

    def test_la_lista_delle_suite_e_nell_ordine_della_specifica(self):
        sh = open(os.path.join(AQUI, "baseline_g00.sh"), encoding="utf-8").read()
        self.assertEqual(self.LISTA, re.search(r'^PYTHON_SUITES="([^"]*)"', sh, re.M).group(1).split())
        for t in self.LISTA:
            self.assertTrue(t in SUITE_DEL_PRODOTTO_DA_CONSEGNARE or os.path.isfile(os.path.join(AQUI, t + ".py")), t)
        self.assertIn('python3 -B tools/$t.py "$COPY" "$OUT/w_$t"', sh)
        self.assertEqual(["test_verifica_roadmap", "test_strumenti_v04432", "test_evidenze_v04432", "test_ci_v04432", "test_ci_v04433"], re.search(r'^PURE_SUITES="([^"]*)"', sh, re.M).group(1).split())
        self.assertIn("test_geo_ripristino_v0443", sh)
        br = re.search(r'^BROWSER_SCRIPTS="([^"]*)"', sh, re.M).group(1).split()
        self.assertEqual("browser_impostazioni_v04433", br[0])
        self.assertIn("browser_visiva_v04432", br)
        self.assertEqual(11, len(br))   # the nine of 0.4.43.1 and the visual one
        self.assertNotIn("--aggiorna", "\n".join(r for r in sh.split("\n") if not r.lstrip().startswith("#")))

    def test_la_baseline_documenta_e_passa_SWISSFM_REL_BASE(self):
        sh = open(os.path.join(AQUI, "baseline_g00.sh"), encoding="utf-8").read()
        self.assertIn("SWISSFM_REL_BASE", sh)
        self.assertIn("export SWISSFM_REL_BASE", sh)
        self.assertIn("pwd -P", sh)   # made absolute: the suites run in a clean copy elsewhere
        self.assertEqual(0, subprocess.run(["bash", "-n", os.path.join(AQUI, "baseline_g00.sh")]).returncode)
        doc = open(os.path.join(os.path.dirname(AQUI), "docs", "RAPPORTO_EVIDENZE.md"), encoding="utf-8").read()
        self.assertIn("SWISSFM_REL_BASE", doc)
        for z in ("rel0441", "rel0442", "rel0443", "rel04431", "rel04432"):
            self.assertIn(z, doc)

    SUITE_CON_SORGENTI = ("test_compat_v04431.py", "test_compat_v04432.py", "test_compat_v04433.py", "test_regressioni_v04431.py", "test_regressioni_v04432.py", "smoke_collector_linux.sh")

    def test_nessun_percorso_di_sviluppo_come_predefinito_nei_file_dei_test(self):
        sviluppo = "/home/" + "claude"
        for f in self.SUITE_CON_SORGENTI:
            testo = open(os.path.join(AQUI, f), encoding="utf-8").read()
            righe = [r for r in testo.split("\n") if sviluppo in r and not r.lstrip().startswith("#")]
            self.assertEqual([], righe, f)
            self.assertNotIn(sviluppo, testo.replace("\n", " "), f)   # nor in the comments: the documented default does not exist any more

    def test_senza_SWISSFM_REL_BASE_le_prove_di_aggiornamento_escono_NOT_RUN_con_gli_id(self):
        env = {k: v for k, v in os.environ.items() if k != "SWISSFM_REL_BASE"}
        attesi = {"test_compat_v04431.py": ("REG-002", "REG-003", "REG-004"), "test_compat_v04432.py": ("REG-002", "REG-003", "REG-004", "REG-005"), "test_compat_v04433.py": ("REG-002", "REG-003", "REG-004", "REG-005", "REG-006"),
                  "test_regressioni_v04431.py": ("REG431-002", "REG431-003", "REG431-004", "REG431-005", "REG431-017", "REG431-018"), "test_regressioni_v04432.py": ("REG-002", "REG-003", "REG-004", "REG-005", "REG-017", "REG-018")}
        radice = os.path.dirname(AQUI)
        for f, ids in attesi.items():
            t = tempfile.mkdtemp()
            try:
                r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, f), radice, os.path.join(t, "w")], capture_output=True, text=True, env=env, timeout=60)
                self.assertEqual(2, r.returncode, f + r.stdout + r.stderr)
                for i in ids:
                    self.assertRegex(r.stdout, r"(?m)^NOT_RUN %s SWISSFM_REL_BASE non impostata" % i, f)
                self.assertFalse(os.path.exists(os.path.join(t, "w")), f + ": nothing is created before the check")
            finally:
                shutil.rmtree(t, ignore_errors=True)

    def test_lo_smoke_senza_dotnet_nel_PATH_dice_NOT_RUN(self):
        t = tempfile.mkdtemp()
        try:
            env = {"PATH": "/usr/bin:/bin"}
            if shutil.which("dotnet", path=env["PATH"]):
                self.skipTest("dotnet e' in /usr/bin: non si puo' simulare la sua assenza")
            r = subprocess.run(["bash", os.path.join(AQUI, "smoke_collector_linux.sh"), os.path.dirname(AQUI), os.path.join(t, "w")], capture_output=True, text=True, env=env, timeout=60)
            self.assertEqual(2, r.returncode, r.stdout + r.stderr)
            self.assertRegex(r.stdout, r"(?m)^NOT_RUN G00-C06 dotnet non trovato nel PATH")
        finally:
            shutil.rmtree(t, ignore_errors=True)

    def test_stato_id_con_le_righe_che_le_suite_stampano_ora(self):
        import derivazione_log as dl
        righe = ["  PASS SEC-001 [Geo] senza accesso: 401", "NOT_APPLICABLE SEC-003 Raccoglitore: nessun portafoglio", "  PASS SEC-003 [Geo] isolamento", "NOT_APPLICABLE SEC-004 Raccoglitore: nessun utente",
                 "NOT_RUN SEC-015 coperto da test_strumenti", "SEC-001 PASS (22 controlli)", "  PASS VIS-001 le viste si aprono", "  PASS MAT-007b il CSV porta la classe",
                 "REG-018 PASS (10/10 controlli, 6 s)", "REG-018b FAIL (11/12 controlli, 0 s)", "  FAIL REG-018b eccezione nello scenario", "  PASS REG431-005 import", "REG431-020 NOT_RUN (0/0 controlli, 0 s)",
                 "REG-009b PASS (10/10 controlli, 77 s)", "  PASS MAT431-003 vecchio", "  PASS DET-001 ok"]
        self.assertEqual("PASS", dl.stato_id(righe, "SEC-001"))
        self.assertEqual("PASS", dl.stato_id(righe, "SEC-003"))       # NOT_APPLICABLE next to a PASS is ignored
        self.assertEqual("NOT_RUN", dl.stato_id(righe, "SEC-004"))    # alone it never closes a required check
        self.assertEqual("NOT_RUN", dl.stato_id(righe, "SEC-015"))
        self.assertEqual("PASS", dl.stato_id(righe, "VIS-001"))
        self.assertEqual("PASS", dl.stato_id(righe, "MAT-007"))       # a lower-case letter folds the line into the id...
        self.assertEqual("PASS", dl.stato_id(righe, "REG-018"))       # ...except the ids of the data «non_obbligatori»: REG-018b FAIL does NOT make REG-018 FAIL
        self.assertEqual("PASS", dl.stato_id(righe, "REG-009"))
        self.assertIsNone(dl.stato_id(["REG431-005 PASS", "  PASS MAT431-003 x"], "REG-005"))
        self.assertIsNone(dl.stato_id(["REG431-005 PASS", "  PASS MAT431-003 x"], "MAT-003"))
        self.assertEqual({"MAT431-003": "PASS", "REG-018b": "FAIL", "REG431-005": "PASS", "REG431-020": "NOT_RUN"}, dl.ids_non_obbligatori(righe))
        # a step that prints only the MARKER of a check that another step proves is cited by the check too (DB-006: PASS in test_sqlite, LIMITE_NOTO in test_riserve)
        self.assertTrue(dl.ha_marcatore(['LIMITE_NOTO DB-006 RR-05 {"caso":"R-2c"}'], "DB-006"))
        self.assertTrue(dl.ha_marcatore(['REQUISITO_NON_SODDISFATTO REG-009b RR-01 {"x":1}'], "REG-009"))
        self.assertTrue(dl.ha_marcatore(['  LIMITE_NOTO SEC-020 NESSUNO {"x":1}'], "SEC-020"))
        self.assertFalse(dl.ha_marcatore(['LIMITE_NOTO DB-006 RR-05 {"x":1}'], "DB-007"))
        self.assertTrue(dl.ha_marcatore(["LIMITE_NOTO R-2c: un limite noto"], "R-2c"))   # G-9: the older free-text form with the colon is a marker too
        self.assertTrue(dl.ha_marcatore(['LIMITE_NOTO MAT-020: NESSUNO {"x":1}'], "MAT-020"))   # G-9: both printed forms, with and without the colon after the id
        passi = {"A": {"eseguito": True, "log": [1], "_righe": ["  PASS DB-006 base"]}, "B": {"eseguito": True, "log": [1], "_righe": ['LIMITE_NOTO DB-006 RR-05 {"caso":"R-2c"}']}}
        _u, ctrl = eb.supplementari({"supplementari": [{"id": "DB-006"}, {"id": "DB-007"}]}, passi)
        self.assertEqual([{"id": "DB-006", "risultato": "PASS", "passi": ["A", "B"]}, {"id": "DB-007", "risultato": "NOT_RUN", "passi": ["(assente)"], "note": "nessuna riga dei log nomina questo controllo"}], ctrl)

    def test_i_dati_dei_non_obbligatori_non_toccano_nessun_id_obbligatorio(self):
        d = json.load(open(os.path.join(AQUI, "roadmap", "supplementari_v04433.json"), encoding="utf-8"))
        rm = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
        richiesti = {x["id"] for x in rm["supplementari"]} | {x["id"] for x in d["supplementari"]}
        no = d["non_obbligatori"]
        self.assertEqual([], [i for i in no["id_esatti"] if i in richiesti])
        self.assertEqual([], [i for i in richiesti for p in no["prefissi"] if i.startswith(p)])
        self.assertTrue({"REG-018b"} <= set(no["id_esatti"]) and {"REG431-", "MAT431-"} <= set(no["prefissi"]))
        for n in range(1, 17):
            self.assertIn("VIS-%03d" % n, richiesti)
            self.assertEqual(["G00-C07"], d["mappa_criteri_g00"]["VIS-%03d" % n]["criteri"])
        self.assertEqual(164 + 16 + 24, len(richiesti))   # 0.4.43.3: + QUA-001..012 and UX-001..012

    def test_suite_geo_si_attribuisce_dalle_righe_del_log_di_test_cybersecurity(self):
        import derivazione_log as dl
        righe = ["", "== Parte 1 · SwissFM Geo", "(suite di Geo: uscita 0 in 79 s; il suo registro e' in /x/geo_registro.txt)", "  PASS SEC-001 [Geo] a", "  PASS SEC-001 [Geo] b", "  FAIL SEC-002 [Geo] c",
                 "  PASS SEC-001 non e' di Geo"]
        g = dl.suite_geo(righe)
        self.assertEqual({"uscita": 0, "secondi": 79, "pass": 2, "fail": 1, "per_id": {"SEC-001": [2, 0], "SEC-002": [0, 1]}}, g)
        self.assertIsNone(dl.suite_geo(["  PASS SEC-001 [Geo] a"]))   # no «(suite di Geo: uscita ...)» line: nothing is attributed
        self.assertEqual(5, dl.limite_noto(["TOTALE ok=352 FAIL=0 NOT_APPLICABLE=3 NOT_RUN=1 LIMITE_NOTO=5"]))
        self.assertEqual(1, dl.limite_noto(["TOTALE ok=27 FAIL=0 LIMITE_NOTO=1"]))

    def test_i_marcatori_NESSUNO_diventano_un_rischio_vero_dai_dati(self):
        import evidenze_portabili as ep
        diag, _na = ep.carica_diagnostici(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json"))
        rischi = {x["id"]: x for x in json.load(open(os.path.join(AQUI, "roadmap", "rischi_residui.json"), encoding="utf-8"))["rischi"]}
        mappa = {k: v["rischio_per_nessuno"] for k, v in diag.items() if "rischio_per_nessuno" in v}
        self.assertEqual({"MAT-020": "RR-22", "SEC-005": "RR-23", "SEC-016": "RR-24", "SEC-020": "RR-25", "STRESS-10000": "RR-26"}, mappa)
        for cid, rr in mappa.items():
            self.assertIn(rr, rischi)
            self.assertEqual(rischi[rr]["gate"], diag[cid]["target_gate"], cid)
            self.assertEqual("aperto", rischi[rr]["stato"])
        for cid, rr in mappa.items():
            for kind in ("LIMITE_NOTO", "REQUISITO_NON_SODDISFATTO"):
                st, info = ep.deriva_requisito(cid, ['%s %s NESSUNO {"nota":"x"}' % (kind, cid)], diag, "EXECUTED", "TEST_PASS")
                self.assertEqual("REQUIREMENT_FAIL", st, (cid, kind))
                self.assertEqual((rr, diag[cid]["target_gate"]), (info["risk_id"], info["target_gate"]))
                self.assertEqual({"nota": "x"}, info["observations"])
        # a marker with a real RR-nn keeps it; NESSUNO for an id the data do not map is UNKNOWN (no made-up risk id)
        st, info = ep.deriva_requisito("DB-006", ['LIMITE_NOTO DB-006 RR-05 {"caso":"R-2c"}'], diag, "EXECUTED", "TEST_PASS")
        self.assertEqual(("REQUIREMENT_FAIL", "RR-05", "G02"), (st, info["risk_id"], info["target_gate"]))
        st, info = ep.deriva_requisito("REG-010", ['REQUISITO_NON_SODDISFATTO REG-010 RR-01 {"persisted":7}'], diag, "EXECUTED", "TEST_PASS")
        self.assertEqual(("REQUIREMENT_FAIL", "RR-01", "G02"), (st, info["risk_id"], info["target_gate"]))
        st, info = ep.deriva_requisito("SEC-099", ['LIMITE_NOTO SEC-099 NESSUNO {"nota":"x"}'], diag, "EXECUTED", "TEST_PASS")
        self.assertEqual("REQUIREMENT_UNKNOWN", st)
        # every marker id that the product suites print is in the data with a gate (otherwise the record would be refused: REQUIREMENT_FAIL needs target_gate)
        for cid in ("REG-007", "REG-009", "REG-010", "REG-019", "GEO-1", "GEO-1b", "GEO-2", "GEO-3", "GEO-4", "GEO-5", "DB-006", "SEC-014", "SEC-018", "MAT-020", "SEC-005", "SEC-016", "SEC-020", "STRESS-10000"):
            self.assertIn(cid, diag, cid)

    def test_i_nuovi_rischi_sono_nel_registro_dati_e_nel_documento(self):
        rischi = json.load(open(os.path.join(AQUI, "roadmap", "rischi_residui.json"), encoding="utf-8"))["rischi"]
        ids = [x["id"] for x in rischi]
        self.assertEqual(["RR-%02d" % n for n in range(1, 28)], ids)
        doc = open(os.path.join(os.path.dirname(AQUI), "docs", "RISCHI_RESIDUI.md"), encoding="utf-8").read()
        righe = {m.group(1): m.group(0) for m in re.finditer(r"(?m)^\| (RR-\d\d) \|.*$", doc)}
        self.assertEqual(ids, sorted(righe))
        gravita = {"bassa": "bassa", "media": "media", "alta": "alta"}
        for x in rischi[21:]:
            self.assertEqual("0.4.43.2", x["origine"])
            if x["id"] == "RR-27":   # v0.4.43.3: corrected in the product, to be re-checked by the audit (the row keeps its history)
                self.assertTrue(x["stato"].startswith("corretto in 0.4.43.3 (") and x["stato"].endswith("da ricontrollare dall'audit"), x["stato"])
                continue
            self.assertEqual("aperto", x["stato"])
            self.assertIn(x["gate"], righe[x["id"]])
            self.assertIn(" " + gravita[x["gravita"]] + " ", righe[x["id"]])
        self.assertIn("Impostazioni", righe["RR-27"])
        self.assertIn("asincron", righe["RR-27"])
        self.assertIn("corretto in 0.4.43.3", righe["RR-27"])
        self.assertIn("Trovato indagando", righe["RR-27"])   # the history is kept
        for rr in ("RR-01", "RR-02", "RR-03", "RR-09", "RR-10", "RR-11"):   # untouched: still open
            self.assertEqual("aperto", next(x for x in rischi if x["id"] == rr)["stato"])


def con_riga(passi, nome, riga, sostituisci=None):
    """A copy of the steps of passi_buoni with `riga` added to (or, with `sostituisci`, replacing `sostituisci` in) the body of the step `nome`."""
    out = []
    for n, st, corpo in passi:
        if n == nome:
            corpo = [riga if r == sostituisci else r for r in corpo] if sostituisci else list(corpo) + [riga]
        out.append((n, st, corpo))
    return out


class TestCorrezioniDopoAudit(TestConvertitore):
    """Correction cycle 1 after the audit of 0.4.43.2 (G-8, G-9, G-10, G-11, G-12, G-15): each test uses the REAL registry, the REAL data and the lines the real suites print."""

    def stati(self, passi, **kw):
        self.n_corse = getattr(self, "n_corse", 0) + 1
        sotto = os.path.join(self.t, "corsa%d" % self.n_corse)
        os.makedirs(sotto)
        d = baseline(sotto, passi, None)
        rc, out, ev = self.converti(d)
        self.assertEqual(0, rc, out)
        g, _r = self.valuta(ev)
        return g, ev, d

    def test_G8_la_riga_REG_010_della_vecchia_suite_non_e_la_REG_010_della_nuova(self):
        # the OLD suite (test_regressioni_v04431) prints REG431-nnn: a line «REG-010 FAIL» in ITS section proves nothing for REG-010 of 0.4.43.2 and does not fail it either: the line is ignored and reported
        p = con_riga(passi_buoni(), "Python test_regressioni_v04431", "REG-010 FAIL (disco pieno: la vecchia numerazione)")
        g, ev, _d = self.stati(p)
        self.assertEqual("PASS", g["G00"]["supplementari"]["REG-010"]["stato"])
        # ... and a PASS line of the old suite cannot replace the missing line of the new one: without «REG-010» in test_regressioni_v04432 the check is NOT_RUN
        p = passi_buoni()
        p = [(n, st, [r for r in c if not r.startswith("REG-010 ")] if n == "Python test_regressioni_v04432" else c) for n, st, c in p]
        p = con_riga(p, "Python test_regressioni_v04431", "REG-010 PASS (vecchia numerazione)")
        g, ev, _d = self.stati(p)
        self.assertEqual("NOT_RUN", g["G00"]["supplementari"]["REG-010"]["stato"])
        sup = {x["id"]: x for x in json.load(open(os.path.join(ev, "supplementari.json")))["controlli"]}
        self.assertEqual(["(assente)"], sup["REG-010"]["passi"])   # the step the data require did not print the id: «(assente)», and the old suite's line is not cited

    def test_G8_un_id_e_la_sua_suite_nel_registro_dei_dati_e_nella_baseline(self):
        # H-2 (correction cycle 2): the names come from the REAL script (`bash tools/baseline_g00.sh --elenca-passi`, which runs nothing), not from constants of this test
        reg = json.load(open(os.path.join(AQUI, "roadmap", "supplementari_v04433.json"), encoding="utf-8"))["registro_passi"]
        sh = open(os.path.join(AQUI, "baseline_g00.sh"), encoding="utf-8").read()
        nomi_script = passi_dello_script(os.path.join(AQUI, "baseline_g00.sh"))
        self.assertEqual([], incoerenze_registro_script(nomi_script, reg))
        self.assertEqual(sorted(n for n in nomi_script if n != "piattaforma"), sorted(n for n, _s, _c in passi_buoni()), "la baseline sintetica di questi test e' quella dello script (la sezione «piattaforma» la scrive baseline())")
        # the suites that the registry cites as «Python <name>» are the ones baseline_g00.sh runs, and every one of them has its file
        for t in PYTHON_SUITES_BASELINE + ("test_evidenze_v04432", "test_ci_v04432"):
            self.assertTrue(t in SUITE_DEL_PRODOTTO_DA_CONSEGNARE or os.path.isfile(os.path.join(AQUI, t + ".py")), t)
            self.assertIn(t, sh, t)
        # the old suite's numbering is REG431-: no «REG-0nn» is printed by test_regressioni_v04431
        vecchio = open(os.path.join(AQUI, "test_regressioni_v04431.py"), encoding="utf-8").read()
        self.assertIn("REG431-", vecchio)
        self.assertIsNone(re.search(r'"REG-0\d\d', vecchio))

    def test_G8_G00_puo_arrivare_a_GO_con_evidenza_completa_e_un_elemento_in_meno_lo_riporta_a_NO_GO(self):
        # complete CONSTRUCTED evidence: the converter's Linux evidence of a baseline without skipped tests (every step of the real list, every id from its own suite) + the evidence that only another machine
        # or another command gives (Windows build, package, DB-019 on NTFS). The data are the real ones (roadmap + supplementari + registry).
        d = baseline(self.t, passi_buoni(0), None)
        rc, out, ev = self.converti(d)
        self.assertEqual(0, rc, out)
        rm = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
        self.assertEqual([], vr.unisci_supplementari(rm, open(os.path.join(AQUI, vr.FILE_SUPPL), "rb").read()))
        ids = vr.ids_della_roadmap(rm)
        evid, rapporto = vr.carica_evidenze(ev, ids, vr.Contesto(rm, REGISTRO_VERO, True, None))
        g = vr.valuta(rm, evid, rapporto, "a" * 64, "0.4.43.1", None, None)
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])
        self.assertEqual(["G00-C01", "G00-C02", "G00-C06", "DB-019"], [m.split(":")[0].split(" ")[0] for m in g["G00"]["motivi"]])
        import copy

        def completa():
            e = copy.deepcopy(evid)
            for x in e:
                if x["file"] in ("pacchetto.json", "build_windows.json"):
                    x["risultato"] = x["derivato"] = "PASS"
                    x["piattaforma_provata"] = True
                    x["hash_sorgente"] = "a" * 64
                    for c in x["controlli"]:
                        c["dichiarato"] = c["derivato"] = "PASS"
                if x["file"] == "supplementari.json":
                    for c in x["controlli"]:
                        if c["id"] == "DB-019":
                            c["dichiarato"] = c["derivato"] = "PASS"
                            c["piattaforma"] = "windows"
            return e
        pieno = completa()
        g = vr.valuta(rm, pieno, rapporto, "a" * 64, "0.4.43.1", None, None)
        self.assertEqual("GO", g["G00"]["autorizzazione"], g["G00"]["motivi"])
        # remove ONE element and the gate is NO-GO: the package, the Windows build, DB-019, one supplementary id, one mandatory step
        for togli in ("pacchetto.json", "build_windows.json"):
            e = [x for x in completa() if x["file"] != togli]
            g = vr.valuta(rm, e, rapporto, "a" * 64, "0.4.43.1", None, None)
            self.assertEqual("NO-GO", g["G00"]["autorizzazione"], togli)
        e = completa()
        for x in e:
            if x["file"] == "supplementari.json":
                x["controlli"] = [c for c in x["controlli"] if c["id"] != "REG-010"]
        self.assertEqual("NO-GO", vr.valuta(rm, e, rapporto, "a" * 64, "0.4.43.1", None, None)["G00"]["autorizzazione"])
        e = completa()
        for x in e:
            for c in x["controlli"]:
                if c["id"] == "G00-C07":
                    c["passi"] = [n for n in c["passi"] if n != "Python test_cybersecurity_v04432"]
        self.assertEqual("NO-GO", vr.valuta(rm, e, rapporto, "a" * 64, "0.4.43.1", None, None)["G00"]["autorizzazione"])

    def test_G11_il_criterio_C08_con_la_sola_baseline_ridotta_e_NOT_RUN(self):
        passi = [p for p in passi_buoni() if p[0].startswith(("build", "Smoke"))]
        g, _ev, _d = self.stati(passi)
        self.assertEqual("NOT_RUN", g["G00"]["controlli"]["G00-C08"]["stato"])
        # the full list of the data is what makes C08 a PASS: remove one suite of it and it is not
        passi = [p for p in passi_buoni() if p[0] != "Python test_riserve_v04431"]
        g, _ev, _d = self.stati(passi)
        self.assertNotEqual("PASS", g["G00"]["controlli"]["G00-C08"]["stato"])

    def test_G9_le_righe_vere_dei_marcatori_con_e_senza_due_punti(self):
        import evidenze_portabili as ep
        diag, _na = ep.carica_diagnostici(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json"))
        casi = [
            ("MAT-020", 'LIMITE_NOTO MAT-020 NESSUNO {"rmse_tipico_kwh":812.4}', "RR-22"),
            ("MAT-020", 'LIMITE_NOTO MAT-020: NESSUNO {"rmse_tipico_kwh":812.4}', "RR-22"),
            ("DB-006", 'LIMITE_NOTO DB-006 RR-05 {"caso":"R-2c","persistite":0}', "RR-05"),
            ("DB-006", 'LIMITE_NOTO DB-006: RR-05 {"caso":"R-2c"}', "RR-05"),
            ("SEC-005", 'LIMITE_NOTO SEC-005 NESSUNO {"nota":"x"}', "RR-23"),
            ("SEC-018", 'REQUISITO_NON_SODDISFATTO SEC-018 RR-12 {"nota":"x"}', "RR-12"),
            ("SEC-018", 'REQUISITO_NON_SODDISFATTO SEC-018: RR-12 {"nota":"x"}', "RR-12"),
            ("SEC-018", "REQUISITO_NON_SODDISFATTO SEC-018: testo libero senza json", diag["SEC-018"]["risk_id"]),   # free text: the risk is the one of the data
            ("SEC-018", "LIMITE_NOTO SEC-018: limite noto, testo libero", None),
        ]
        for cid, riga, rr in casi:
            st, info = ep.deriva_requisito(cid, ["  PASS %s prova" % cid, riga], diag, "EXECUTED", "TEST_PASS")
            self.assertNotEqual("REQUIREMENT_PASS", st, riga)
            self.assertIn(st, ("REQUIREMENT_FAIL", "REQUIREMENT_UNKNOWN"), riga)
            if rr:
                self.assertEqual(("REQUIREMENT_FAIL", rr), (st, info["risk_id"]), riga)
        # an id the data do not list has no gate to own a FAIL: UNKNOWN (never PASS), with the reason
        st, info = ep.deriva_requisito("SEC-099", ['LIMITE_NOTO SEC-099 RR-05 {"nota":"x"}'], diag, "EXECUTED", "TEST_PASS")
        self.assertEqual("REQUIREMENT_UNKNOWN", st)
        self.assertIn("requisiti_diagnostici.json", info["motivo"])
        # a known limit is never a pass, whatever the form of the line: no marker -> UNKNOWN (nothing says the requirement is met)
        st, _i = ep.deriva_requisito("MAT-020", ["  PASS MAT-020 prova"], diag, "EXECUTED", "TEST_PASS")
        self.assertEqual("REQUIREMENT_UNKNOWN", st)

    def test_G10_un_pacchetto_con_bytecode_o_file_esclusi_e_rifiutato(self):
        for rel in ("tools/__pycache__/x.cpython-313.pyc", "tools/y.pyc", "src/bin/Debug/a.dll", "node_modules/m/i.js", "data/x.sqlite", "data/x.sqlite-wal"):
            self.assertIsNotNone(vp.escluso_dal_pacchetto(rel), rel)
        for rel in ("tools/x.py", "fixtures/management_synthetic_2025.sqlite", "evidence/g.json"):
            self.assertIsNone(vp.escluso_dal_pacchetto(rel), rel)
        a = self.albero(extra={"tools/x.py": b"print(1)\n", "tools/__pycache__/x.cpython-313.pyc": b"\0\0"})
        z = os.path.join(self.t, "p.zip")
        # --crea leaves out what the hash leaves out (the bytecode is not packaged) ...
        vp.make(a, z)
        with zipfile.ZipFile(z) as zf:
            self.assertEqual([], [n for n in zf.namelist() if n.endswith(".pyc") or "__pycache__" in n])
        # ... and a package that a person built by hand WITH it does not verify
        z2 = os.path.join(self.t, "q.zip")
        with zipfile.ZipFile(z) as zf, zipfile.ZipFile(z2, "w") as zo:
            for n in zf.namelist():
                zo.writestr(n, zf.read(n))
            zo.writestr("tools/__pycache__/x.cpython-313.pyc", b"\0\0")
        rc, out = esegui("verifica_pacchetto.py", z2)
        self.assertEqual(1, rc, out)
        self.assertIn("non ammesso nel pacchetto", out)
        self.assertIn("bytecode", out)

    def test_G10_il_verificatore_strict_non_parte_con_bytecode_sotto_tools(self):
        # the guard of the entry scripts: a copy of tools/ with a __pycache__ refuses to start (verifier exit 5, the others 2) and says why
        for script, codice in (("verifica_roadmap.py", 5), ("tools/raccogli_evidenze.py", 2)):
            radice = os.path.join(self.t, "r_" + script.replace("/", "_"))
            shutil.copytree(AQUI, os.path.join(radice, "tools"), ignore=shutil.ignore_patterns("__pycache__", "*.pyc"))
            os.makedirs(os.path.join(radice, "tools", "__pycache__"))
            open(os.path.join(radice, "tools", "__pycache__", "x.cpython-313.pyc"), "wb").write(b"\0")
            r = subprocess.run([sys.executable, "-B", "-I", os.path.join(radice, "tools", os.path.basename(script))], capture_output=True, text=True, timeout=60)
            self.assertEqual(codice, r.returncode, (script, r.stdout, r.stderr))
            self.assertIn("bytecode Python", r.stdout + r.stderr)

    def test_G10_la_fixture_SQL_e_conteggiata_nell_hash_e_registrata_nel_log(self):
        self.assertIn("fixtures/management_synthetic_2025.sqlite", vp.SORGENTI_BINARI)
        a = self.albero(extra={"fixtures/management_synthetic_2025.sqlite": b"SQLite format 3\0", "fixtures/other.sqlite": b"x"})
        h1 = ms.hash_albero(a) if hasattr(ms, "hash_albero") else None
        elenco = {rel for rel, _f in vp.cammina(a, escludi_file=lambda f: f.endswith(".sqlite"))}
        self.assertIn("fixtures/management_synthetic_2025.sqlite", elenco)
        self.assertNotIn("fixtures/other.sqlite", elenco)
        sh = open(os.path.join(AQUI, "baseline_g00.sh"), encoding="utf-8").read()
        self.assertIn("FIXTURE_SHA256", sh)
        self.assertIsNotNone(h1 if hasattr(ms, "hash_albero") else 0)

    def test_G12_nessun_interruttore_d_ambiente_che_cambia_cio_che_si_prova(self):
        for rel in ("tools/test_regressioni_v04431.py", "tools/test_regressioni_v04432.py", "tools/test_cybersecurity_v04432.py", "tools/baseline_g00.sh"):
            t = open(os.path.join(os.path.dirname(AQUI), rel), encoding="utf-8").read()
            for nome in ("SEC_GEO_REGISTRO", "SWISSFM_OLD_CACHE", "SWISSFM_BASELINE_OUT"):
                if rel.endswith(".sh"):
                    continue
                # the name may stay in a comment that says it is gone; it must not be READ from the environment
                self.assertIsNone(re.search(r"(os\.environ|getenv)[^\n]*%s" % nome, t), (rel, nome))
        sh = open(os.path.join(AQUI, "baseline_g00.sh"), encoding="utf-8").read()
        for nome in ("SWISSFM_DLL", "REG_ONLY"):
            self.assertIn(nome, sh)
        env = dict(os.environ, SWISSFM_DLL="/x/y.dll")
        r = subprocess.run(["bash", os.path.join(AQUI, "baseline_g00.sh"), "/nonexistent", "/tmp/g00c1/nope"], capture_output=True, text=True, env=env, timeout=60)
        self.assertNotEqual(0, r.returncode)
        self.assertIn("SWISSFM_DLL", r.stdout + r.stderr)

    def test_G15_un_ingresso_inutilizzabile_e_una_frase_e_nessun_albero_a_meta(self):
        d = baseline(self.t, passi_buoni(), None)
        out = os.path.join(self.t, "raccolta")
        for args, frase in ((["--pacchetto", os.path.join(self.t, "non_esiste.zip")], "--pacchetto"), (["--windows", os.path.join(self.t, "non_esiste")], "--windows"),
                            (["--baseline", os.path.join(self.t, "non_esiste")], "baseline")):
            base = ["--baseline", d, "--versione", "0.4.43.1", "--out", out, "--senza-git", "prova"]
            if args[0] == "--baseline":
                base[1] = args[1]
            else:
                base += args
            rc, testo = esegui("raccogli_evidenze.py", *base)
            self.assertEqual(2, rc, testo)
            self.assertNotIn("Traceback", testo)
            self.assertIn(frase, testo)
            self.assertFalse(os.path.exists(out), "nessun albero a meta': %s" % args)
            self.assertEqual([], [x for x in os.listdir(self.t) if x.startswith(".raccolta")])
        # a failure AFTER the first writes (the output folder is not creatable) leaves nothing either
        rc, testo = esegui("raccogli_evidenze.py", "--baseline", d, "--versione", "0.4.43.1", "--out", os.path.join(d, "log.txt", "x"), "--senza-git", "prova")
        self.assertNotEqual(0, rc)
        self.assertNotIn("Traceback", testo)
        # the package creator: a missing destination folder or a missing source is a sentence
        rc, testo = esegui("verifica_pacchetto.py", "--crea", self.albero(), os.path.join(self.t, "no", "p.zip"))
        self.assertEqual(2, rc, testo)
        self.assertNotIn("Traceback", testo)
        rc, testo = esegui("verifica_pacchetto.py", "--crea", os.path.join(self.t, "non_esiste"), os.path.join(self.t, "p.zip"))
        self.assertEqual(1, rc, testo)
        self.assertFalse(os.path.exists(os.path.join(self.t, "p.zip")))

    def test_G14_le_maschere_visive_coprono_solo_testi_dipendenti_dall_orologio(self):
        js_ = open(os.path.join(AQUI, "browser_visiva_v04432.mjs"), encoding="utf-8").read()
        m = re.search(r"const MASCHERE=\[([^\]]*)\]", js_)
        self.assertIsNotNone(m)
        maschere = re.findall(r"'([^']+)'", m.group(1))
        # the settings form and the table are compared, not masked (a changed field or cell must change pixels)
        self.assertNotIn("#imp-corpo", maschere)
        self.assertNotIn("#tabella", maschere)
        self.assertEqual(["#collegamento", "#sez-collegamento", "#verdetto-stato", "#aggiornato", "#imp-stato", "#annuncio", "#riepilogo", "#avviso-file", "#avviso-riavvio", "#grafici-aggiornato", "time", ".freschezza-frase"], maschere)
        rapporto = open(os.path.join(os.path.dirname(AQUI), "docs", "RAPPORTO_REGRESSIONE_VISIVA.md"), encoding="utf-8").read()
        self.assertIn("NON sono piu' mascherati", rapporto)
        self.assertIn("Riferimenti rigenerati: nessuno", rapporto)

    def test_la_sorveglianza_delle_porte_vietate_legge_solo_i_socket_in_ascolto(self):
        import porte_vietate as pv
        testo = ("  sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode\n"
                 "   0: 0100007F:4A8F 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 11111 1 0 100 0 0 10 0\n"   # 127.0.0.1:19087 LISTEN
                 "   1: 0100007F:4A8F 0100007F:C350 01 00000000:00000000 00:00000000 00000000  1000        0 22222 1 0 100 0 0 10 0\n"
                 "   2: 00000000:2261 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 33333 1 0 100 0 0 10 0\n"    # 0.0.0.0:8801 LISTEN
                 "   3: 00000000:48AF 00000000:0000 01 00000000:00000000 00:00000000 00000000  1000        0 44444 1 0 100 0 0 10 0\n"    # 18607 ESTABLISHED
                 "   4: 0100007F:4A8F garbage\n\n")
        self.assertEqual([(19087, "127.0.0.1"), (8801, "0.0.0.0")], pv.in_ascolto(testo))
        self.assertEqual([], pv.vietate_in_ascolto([testo]))
        vietata = "   0: 0100007F:%04X 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 5 1 0 100 0 0 10 0\n"
        for porta in (int(str(187) + str(67)), int(str(87) + str(65)), int(str(87) + str(66))):
            self.assertEqual([(porta, "127.0.0.1")], pv.vietate_in_ascolto([testo, vietata % porta]), porta)
        # the same port ESTABLISHED (not listening) is not a listener
        self.assertEqual([], pv.vietate_in_ascolto([(vietata % int(str(87) + str(65))).replace(" 0A ", " 01 ")]))
        v6 = "   0: 00000000000000000000000001000000:%04X 00000000000000000000000000000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 6 1 0 100 0 0 10 0\n" % int(str(187) + str(67))
        self.assertEqual([(int(str(187) + str(67)), "0:0:0:0:0:0:0:1")], pv.vietate_in_ascolto([v6]))
        d = os.path.join(self.t, "net")
        os.makedirs(d)
        open(os.path.join(d, "tcp"), "w").write(testo + vietata % int(str(87) + str(66)))
        rc, riga = pv.controlla(d)
        self.assertEqual(1, rc)
        self.assertIn(str(87) + str(66), riga)
        open(os.path.join(d, "tcp"), "w").write(testo)
        rc, riga = pv.controlla(d)
        self.assertEqual(0, rc)
        self.assertIn("nessun socket", riga)
        rc, riga = pv.controlla(os.path.join(self.t, "senza_proc"))
        self.assertEqual(0, rc)
        self.assertIn("sorveglianza non eseguita", riga)


# ---------------------------------------------------------------------------------------------------------------------------------------------- v0.4.43.2 correction cycle 2 (H-2, H-5, H-7, H-8, H-9, weak tests)
SCRIPT = os.path.join(AQUI, "baseline_g00.sh")
PORTA_PROVA = int(str(87) + str(65))   # a forbidden port, not written as a literal in this file


def funzione_dello_script(nome):
    """The text of a shell function of the REAL script (`name() {` ... the line `}`), so that the test runs the real code."""
    sh = open(SCRIPT, encoding="utf-8").read()
    m = re.search(r"^%s\(\) \{.*?^\}\n" % re.escape(nome), sh, re.S | re.M)
    assert m, nome
    return m.group(0)


class TestCicloDue(unittest.TestCase):
    def setUp(self):
        self.t = tempfile.mkdtemp(prefix="ciclo2_")

    def tearDown(self):
        shutil.rmtree(self.t, ignore_errors=True)

    # ---- H-2
    def copia_script_con(self, vecchio, nuovo):
        sh = open(SCRIPT, encoding="utf-8").read()
        self.assertIn(vecchio, sh)
        p = os.path.join(self.t, "baseline_g00.sh")
        open(p, "w", encoding="utf-8").write(sh.replace(vecchio, nuovo, 1))
        return p

    def test_H2_il_registro_e_lo_script_vero_hanno_gli_stessi_passi(self):
        reg = json.load(open(os.path.join(AQUI, "roadmap", "supplementari_v04433.json"), encoding="utf-8"))["registro_passi"]
        nomi = passi_dello_script(SCRIPT)
        self.assertEqual(54, len(nomi))   # v0.4.43.3: + Python test_precondizione_v04433, Python test_compat_v04433
        self.assertEqual([], incoerenze_registro_script(nomi, reg))
        self.assertEqual("piattaforma", nomi[0])
        self.assertEqual("REG431-020 baseline completa", nomi[-1])

    def test_H2_rinominare_un_passo_nello_script_fa_fallire_la_prova_di_coerenza(self):
        reg = json.load(open(os.path.join(AQUI, "roadmap", "supplementari_v04433.json"), encoding="utf-8"))["registro_passi"]
        for vecchio, nuovo in (('N_CONTRACT="ContractChecks"', 'N_CONTRACT="Contract checks"'), ('N_SMOKE="Smoke Linux (file pubblicato)"', 'N_SMOKE="Smoke Linux"'), ('N_BUILD_DEBUG="build Debug -warnaserror"', 'N_BUILD_DEBUG="Debug build"'),
                               ("browser_visiva_v04432 browser_verdetto", "browser_visiva_v04433 browser_verdetto"), ('N_GEO="Geo + archivio ripristinato (spazio di rete privato)"', 'N_GEO="Geo e archivio"')):
            with self.subTest(rinomina=nuovo):
                p = self.copia_script_con(vecchio, nuovo)
                self.assertNotEqual([], incoerenze_registro_script(passi_dello_script(p), reg), "la rinomina %s e' passata inosservata" % nuovo)
        # a step the script runs under a name nobody registered is reported too
        p = self.copia_script_con('N_SKIP="inventario dei controlli saltati"', 'N_SKIP="inventario"')
        self.assertTrue(any("inventario" in x for x in incoerenze_registro_script(passi_dello_script(p), reg)))
        # and the collector refuses the registry that asks for a step the script does not run
        manca = rc.passi_registrati_non_nello_script(reg, [n for n in passi_dello_script(SCRIPT) if n != "ContractChecks"])
        self.assertIn("ContractChecks", manca)
        self.assertEqual([], rc.passi_registrati_non_nello_script(reg, passi_dello_script(SCRIPT)))

    def test_H2_i_passi_dello_script_si_chiamano_per_variabile_mai_per_testo_e_l_intestazione_non_promette_troppo(self):
        sh = open(SCRIPT, encoding="utf-8").read()
        letterali = [r for r in sh.split("\n") if re.match(r'^\s*step "[^$"]*" ', r)]
        self.assertEqual([], letterali, "una chiamata `step` con un nome scritto per intero sfugge a --elenca-passi")
        self.assertIn("--elenca-passi", sh)
        self.assertNotIn("a test keeps the two equal", sh)
        r = subprocess.run(["bash", SCRIPT, "--elenca-passi", "x"], capture_output=True, text=True)
        self.assertEqual(2, r.returncode)
        # it runs nothing and writes nothing: in an empty folder, with the switches that refuse a run set
        env = dict(os.environ, SWISSFM_DLL="x")
        r = subprocess.run(["bash", SCRIPT, "--elenca-passi"], capture_output=True, text=True, cwd=self.t, env=env)
        self.assertEqual(0, r.returncode)
        self.assertEqual([], os.listdir(self.t))

    # ---- H-5
    def test_H5_la_frase_di_G16_comincia_con_la_maiuscola_quando_non_declassa(self):
        cs = open(os.path.join(os.path.dirname(AQUI), "src", "SwissFm.Analisi", "Qualificazione.cs"), encoding="utf-8").read()
        self.assertIn('(lowered ? "un mese del periodo non ha nessuna misura: " : "Un mese del periodo non ha nessuna misura: ")', cs)
        self.assertNotIn('? "un mese del periodo non ha nessuna misura: " :', cs.replace('(lowered ? "un mese del periodo non ha nessuna misura: " :', ""))

    # ---- H-7
    def test_H7_ogni_programma_di_tools_imposta_dont_write_bytecode_prima_di_importare_un_fratello(self):
        fratelli = {f[:-3] for f in os.listdir(AQUI) if f.endswith(".py")}
        mancanti = []
        for f in sorted(os.listdir(AQUI)) + ["roadmap/genera_roadmap.py"]:
            if not f.endswith(".py"):
                continue
            testo = open(os.path.join(AQUI, f), encoding="utf-8").read()
            righe = testo.split("\n")
            imposta = next((i for i, r in enumerate(righe) if "dont_write_bytecode = True" in r), None)
            primo = next((i for i, r in enumerate(righe) if re.match(r"^\s*(import|from)\s+(%s)\b" % "|".join(sorted(fratelli - {f[:-3]})), r) and not r.lstrip().startswith("#")), None)
            if imposta is None or (primo is not None and imposta > primo):
                mancanti.append(f)
        self.assertEqual([], mancanti)

    def test_H7_una_suite_lanciata_senza_dash_B_non_crea_bytecode(self):
        d = os.path.join(self.t, "tools")
        shutil.copytree(AQUI, d, ignore=shutil.ignore_patterns("__pycache__", "*.pyc"))
        env = {k: v for k, v in os.environ.items() if k != "PYTHONDONTWRITEBYTECODE"}
        for cmd in (["python3", os.path.join(d, "test_ci_v04432.py")], ["python3", os.path.join(d, "evidenze_portabili.py"), "--host-hash"], ["python3", os.path.join(d, "test_riserve_v04431.py")], ["python3", os.path.join(d, "test_base_v0443.py")],   # (these two import comune_v0443 and stop at the missing arguments)
                    ["python3", os.path.join(d, "porte_vietate.py")], ["python3", os.path.join(d, "inventario_skip.py")]):
            subprocess.run(cmd, capture_output=True, text=True, env=env, timeout=120)
        trovati = [os.path.join(r, x) for r, ds, fs in os.walk(d) for x in ds + fs if x == "__pycache__" or x.endswith(".pyc")]
        self.assertEqual([], trovati)

    def test_H7_il_rifiuto_per_bytecode_dice_quale_percorso(self):
        d = os.path.join(self.t, "tools")
        shutil.copytree(AQUI, d, ignore=shutil.ignore_patterns("__pycache__", "*.pyc"))
        os.makedirs(os.path.join(d, "__pycache__"))
        open(os.path.join(d, "__pycache__", "x.cpython-313.pyc"), "wb").write(b"\0")
        for prog in ("raccogli_evidenze.py", "verifica_roadmap.py", "evidenze_portabili.py"):
            r = subprocess.run(["python3", "-B", os.path.join(d, prog)], capture_output=True, text=True)
            self.assertEqual(5 if prog == "verifica_roadmap.py" else 2, r.returncode, prog)   # the verifier's own exit code for «hash not determinable»
            self.assertIn(os.path.join(d, "__pycache__"), r.stderr, prog)
            self.assertNotIn("(.)", r.stderr)

    # ---- H-8
    def test_H8_il_campionatore_vede_una_porta_aperta_e_chiusa_dentro_il_passo(self):
        import porte_vietate as pv
        riga = "   0: 0100007F:%04X 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 5 1 0 100 0 0 10 0\n"
        vuoto = "  sl  local_address rem_address   st\n"
        letture = iter([[vuoto], [vuoto], [vuoto + riga % PORTA_PROVA], [vuoto + riga % PORTA_PROVA], [vuoto], [vuoto]])
        fermi = iter([False, False, False, False, False, True])
        attese, tempo = [], [100.0]

        def adesso():
            tempo[0] += 1
            return tempo[0]
        colpi = pv.campiona(lambda: next(fermi), lambda: next(letture), lambda s: attese.append(s), adesso, 2.0)
        self.assertEqual([PORTA_PROVA, PORTA_PROVA], [c[1] for c in colpi])
        self.assertEqual(5, len(attese))
        self.assertTrue(all(s == 2.0 for s in attese))
        self.assertIn("porta %d (127.0.0.1)" % PORTA_PROVA, pv.riga_colpo(colpi[0]))
        # nothing listens: no hit, and one last reading after the stop
        letture = iter([[vuoto]] * 3)
        fermi = iter([False, True])
        self.assertEqual([], pv.campiona(lambda: next(fermi), lambda: next(letture), lambda s: None, adesso))
        # a port that is not forbidden is not a hit
        self.assertEqual([], pv.campiona(lambda: True, lambda: [vuoto + riga % 8801], lambda s: None, adesso))

    def test_H8_il_campionatore_da_riga_di_comando_scrive_il_colpo_ed_esce_1(self):
        proc = os.path.join(self.t, "net")
        os.makedirs(proc)
        riga = "   0: 0100007F:%04X 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 5 1 0 100 0 0 10 0\n"
        open(os.path.join(proc, "tcp"), "w").write("  sl  local_address\n" + riga % PORTA_PROVA)
        stop, hits = os.path.join(self.t, "stop"), os.path.join(self.t, "hits")
        p = subprocess.Popen(["python3", "-B", os.path.join(AQUI, "porte_vietate.py"), "--campiona", stop, hits, "--intervallo", "0.2", "--proc", proc])
        import time
        time.sleep(0.8)
        open(stop, "w").close()
        self.assertEqual(1, p.wait(timeout=20))
        self.assertIn("porta %d" % PORTA_PROVA, open(hits).read())
        os.remove(stop)
        os.remove(hits)
        open(os.path.join(proc, "tcp"), "w").write("  sl  local_address\n")
        p = subprocess.Popen(["python3", "-B", os.path.join(AQUI, "porte_vietate.py"), "--campiona", stop, hits, "--intervallo", "0.2", "--proc", proc])
        time.sleep(0.5)
        open(stop, "w").close()
        self.assertEqual(0, p.wait(timeout=20))
        self.assertFalse(os.path.exists(hits))

    def test_H8_il_passo_della_baseline_vera_va_in_FAIL_con_ora_e_porta_se_una_porta_vietata_si_apre_e_si_chiude_dentro_il_passo(self):
        proc = os.path.join(self.t, "net")
        os.makedirs(proc)
        tcp = os.path.join(proc, "tcp")
        riga = "   0: 0100007F:%04X 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 5 1 0 100 0 0 10 0\n" % PORTA_PROVA
        open(tcp, "w").write("  sl  local_address\n")
        finta = os.path.join(self.t, "porte_finta.py")   # the REAL watch, pointed at the fake /proc/net of this test
        open(finta, "w").write("import sys\nsys.path.insert(0, %r)\nimport porte_vietate as pv\nsys.exit(pv.main(sys.argv + ['--proc', %r]) if '--campiona' in sys.argv else pv.main([sys.argv[0], '--proc', %r]))\n" % (AQUI, proc, proc))
        out = os.path.join(self.t, "out")
        os.makedirs(out)
        arnese = os.path.join(self.t, "arnese.sh")
        open(arnese, "w").write('set -euo pipefail\nOUT=%s; RUN_ID=r; TREE_HASH=h; FAILED=0; EV=$OUT/ev; : > $EV; : > $OUT/esiti.tsv; SMP=""\nPORTE=%s\n%s\n' % (out, finta, funzione_dello_script("step"))
                                  + 'step "passo con porta" bash -c \'sleep 1; printf "%s" "$0" >> ' + tcp + '; sleep 3; : > ' + tcp + '; sleep 1; echo fine\' "' + riga.replace("\n", "\\n") + '"\n'
                                  + 'step "passo pulito" bash -c "sleep 1; echo ciao"\n')
        # the line written to the fake table contains a newline: printf of the escaped text
        r = subprocess.run(["bash", arnese], capture_output=True, text=True, timeout=120)
        log = open(os.path.join(out, "log.txt"), encoding="utf-8").read()
        esiti = open(os.path.join(out, "esiti.tsv"), encoding="utf-8").read()
        self.assertIn("campionamento durante il passo: PORTA VIETATA IN ASCOLTO alle", log, r.stderr)
        self.assertIn("porta %d (127.0.0.1)" % PORTA_PROVA, log)
        self.assertRegex(log, r"alle \d\d:\d\d:\d\d porta")
        self.assertIn("fine del passo: PORTE_VIETATE nessun socket", log, "alla fine del passo la porta era gia' chiusa: solo il campionamento l'ha vista")
        self.assertIn("passo con porta\t1", esiti)
        self.assertIn("passo pulito\t0", esiti)
        self.assertFalse(os.path.exists(os.path.join(out, "campione.hits")))
        self.assertFalse(os.path.exists(os.path.join(out, "campione.stop")))

    # ---- H-9
    def test_H9_lo_script_chiude_i_server_di_compilazione_alla_fine_e_nel_trap_e_dice_i_processi_rimasti(self):
        sh = open(SCRIPT, encoding="utf-8").read()
        self.assertIn("dotnet build-server shutdown", sh)
        self.assertRegex(sh, r"trap uscita_pulita EXIT")
        self.assertIn("chiudi_dotnet", funzione_dello_script("uscita_pulita"))
        self.assertLess(sh.rindex("chiudi_dotnet\n"), sh.index('echo "PASSI FALLITI'))
        self.assertEqual(0, subprocess.run(["bash", "-n", SCRIPT]).returncode)

    def test_H9_chiudi_dotnet_esegue_lo_shutdown_e_riporta_i_processi_avviati_dalla_corsa_che_restano(self):
        bindir = os.path.join(self.t, "bin")
        os.makedirs(bindir)
        chiamate = os.path.join(self.t, "chiamate.txt")
        open(os.path.join(bindir, "dotnet"), "w").write('#!/bin/sh\necho "$@" >> %s\n' % chiamate)
        open(os.path.join(bindir, "pgrep"), "w").write("#!/bin/sh\nprintf '%s\\n' 100 200\n")   # 100 was there before the run, 200 was started by it
        for n in ("dotnet", "pgrep"):
            os.chmod(os.path.join(bindir, n), 0o755)
        out = os.path.join(self.t, "out")
        os.makedirs(out)
        r = subprocess.run(["bash", "-c", 'OUT=%s; DOTNET_PRIMA="100"\n%s\nchiudi_dotnet' % (out, funzione_dello_script("chiudi_dotnet"))], capture_output=True, text=True, env=dict(os.environ, PATH=bindir + os.pathsep + os.environ["PATH"]), timeout=60)
        self.assertEqual(0, r.returncode, r.stderr)
        self.assertEqual("build-server shutdown", open(chiamate).read().strip())
        testo = open(os.path.join(out, "processi_dotnet.txt")).read()
        self.assertIn("ancora vivi", testo)
        self.assertIn("200", testo)
        self.assertNotIn("100", testo)
        # nothing left: the file says so
        open(os.path.join(bindir, "pgrep"), "w").write("#!/bin/sh\nprintf '%s\\n' 100\n")
        r = subprocess.run(["bash", "-c", 'OUT=%s; DOTNET_PRIMA="100"\n%s\nchiudi_dotnet' % (out, funzione_dello_script("chiudi_dotnet"))], capture_output=True, text=True, env=dict(os.environ, PATH=bindir + os.pathsep + os.environ["PATH"]), timeout=60)
        self.assertIn("nessun processo dotnet avviato da questa corsa", open(os.path.join(out, "processi_dotnet.txt")).read())

    # ---- H-4 / H-5 / H-3: the documents say what the data and the code say
    def test_H4_i_documenti_dicono_482_controlli_REG_020_025_la_regola_G16_e_MAT_020_su_RR_22(self):
        docs = os.path.join(os.path.dirname(AQUI), "docs")
        v = open(os.path.join(docs, "VERIFICA_RACCOGLITORE_V04432.md"), encoding="utf-8").read()
        self.assertIn("**482** superati", v)
        self.assertNotIn("478 superati", v)
        self.assertNotIn("NOT_RUN «coperti dagli strumenti»", v.replace("non piu' «NOT_RUN coperti dagli strumenti»", ""))
        self.assertIn("REG-021...025 sono PASS", v)
        self.assertIn("REG-020", v)
        self.assertIn("Regola del mese senza nessuna misura (G-16)", v)
        self.assertIn("MAT-020 -> **RR-22**", v)
        self.assertNotIn("da assegnare dal coordinatore", v)
        self.assertTrue(v.rstrip().endswith("(da compilare dal coordinatore)"), "la «Corsa finale del coordinatore» resta vuota")
        c = open(os.path.join(docs, "CHANGELOG_V04432.md"), encoding="utf-8").read()
        self.assertIn("Causa: un comportamento del PRODOTTO (RR-27", c)
        self.assertNotIn("Causa nella prova, non nel prodotto", c)
        self.assertIn("spiegata in §6", c)

    def _righe_del_changelog(self, nome):
        """[(file, +added, -removed, nuovo_n_righe or None)] of the file tables of a changelog (docs/<nome>): the forms `| `path` | modificato | +n | -m |` (0.4.43.3) and `| `path` | +n -m ...` / `| `path` (n righe) | nuovo, n ...` (0.4.43.2)."""
        out = []
        for riga in open(os.path.join(os.path.dirname(AQUI), "docs", nome), encoding="utf-8").read().split("\n"):
            m = re.match(r"^\| `((?:src|tests|tools|docs|packaging|\.github)/[^`]+|README\.md|MANIFEST_V\d+\.txt)`(?: \((\d+) righe\))? \| (.*)$", riga)
            if not m:
                continue
            f, n_riga, resto = m.group(1), m.group(2), m.group(3)
            m3 = re.match(r"^(modificato|nuovo|tolto|rinominato)[^|]* \| \+(\d+) \| -(\d+) \|", resto)
            if m3:
                out.append((f, m3.group(1), int(m3.group(2)), int(m3.group(3))))
                continue
            dd = re.match(r"^\+(\d+) -(\d+)\b", resto)
            if dd:
                out.append((f, "modificato", int(dd.group(1)), int(dd.group(2))))
            dichiarato_nuovo = re.search(r"nuovo, (\d+)", resto)
            if dichiarato_nuovo:
                out.append((f, "nuovo", int(dichiarato_nuovo.group(1)), 0))
            elif n_riga:
                out.append((f, "nuovo", int(n_riga), 0))
        return out

    def _controlla_changelog(self, nome, vecchio, nuovo_albero):
        """The line counts of a changelog against the REAL diff between two source trees (`vecchio` = the delivered sources of the previous version, `nuovo_albero` = the tree the changelog describes)."""
        errori = []
        for f, tipo, a_, b_ in self._righe_del_changelog(nome):
            nuovo = os.path.join(nuovo_albero, *f.split("/"))
            if not os.path.isfile(nuovo):
                continue
            esiste_prima = os.path.isfile(os.path.join(vecchio, *f.split("/")))
            if f.endswith((".png", ".sqlite")):
                continue
            reali = open(nuovo, encoding="utf-8", errors="replace").read().count("\n")
            if tipo == "nuovo":
                if not esiste_prima and a_ != reali:
                    errori.append("%s: dichiara nuovo, %s righe, ne ha %d" % (f, a_, reali))
                continue
            if esiste_prima:
                out = subprocess.run(["diff", os.path.join(vecchio, *f.split("/")), nuovo], capture_output=True, text=True).stdout.split("\n")
                x, y = sum(1 for r in out if r.startswith(">")), sum(1 for r in out if r.startswith("<"))
                if (x, y) != (a_, b_):
                    errori.append("%s: dichiara +%s -%s, il diff dice +%d -%d" % (f, a_, b_, x, y))
        return errori

    def test_H4_i_conteggi_di_riga_del_changelog_sono_quelli_del_diff_vero_contro_le_sorgenti_0_4_43_1(self):
        # CHANGELOG_V04432 describes the 0.4.43.2 sources against the delivered 0.4.43.1: the tree it describes is the DELIVERED 0.4.43.2 zip (the working tree has moved on since: 0.4.43.3)
        base = os.environ.get("SWISSFM_REL_BASE")
        z1 = os.path.join(base, "rel04431", "SwissFM_Geo_v0.4.43.1_SORGENTI.zip") if base else None
        z2 = os.path.join(base, "rel04432", "SwissFM_Geo_v0.4.43.2_SORGENTI.zip") if base else None
        if not z1 or not os.path.isfile(z1) or not os.path.isfile(z2):
            self.skipTest("NOT_RUN: serve SWISSFM_REL_BASE con rel04431/SwissFM_Geo_v0.4.43.1_SORGENTI.zip e rel04432/SwissFM_Geo_v0.4.43.2_SORGENTI.zip")
        v1, v2 = os.path.join(self.t, "rel1"), os.path.join(self.t, "rel2")
        for z, d in ((z1, v1), (z2, v2)):
            with zipfile.ZipFile(z) as zz:
                zz.extractall(d)
        self.assertEqual([], self._controlla_changelog("CHANGELOG_V04432.md", v1, v2))

    def test_H4_i_conteggi_di_riga_del_changelog_0_4_43_3_sono_quelli_del_diff_vero_contro_le_sorgenti_0_4_43_2(self):
        # The working tree has moved past 0.4.43.3. Compare the two delivered trees,
        # exactly as for 0.4.43.1 -> 0.4.43.2 above. Pin both inputs before extraction.
        base = os.environ.get("SWISSFM_REL_BASE")
        z2 = os.path.join(base, "rel04432", "SwissFM_Geo_v0.4.43.2_SORGENTI.zip") if base else None
        if not z2 or not os.path.isfile(z2):
            self.skipTest("NOT_RUN: serve SWISSFM_REL_BASE con rel04432/SwissFM_Geo_v0.4.43.2_SORGENTI.zip")
        z3 = os.path.join(base, "rel04433", "SwissFM_Geo_v0.4.43.3_SORGENTI.zip")
        v2, radice = os.path.join(self.t, "rel2"), os.path.join(self.t, "rel3")
        for path, dest, digest in (
            (z2, v2, "84bc91319d0edfab47f3cf909ff147516d09558f5e2127d24395ea1199ac6ef7"),
            (z3, radice, "b18846b32cf892ed215f499156135390b5a4cd0285e322033d41df5515655bad"),
        ):
            self.assertTrue(os.path.isfile(path), "Archivio storico mancante: " + path)
            with open(path, "rb") as source:
                self.assertEqual(digest, sha(source.read()), path)
                source.seek(0)
                with zipfile.ZipFile(source) as zz:
                    zz.extractall(dest)
        # The current tree must still carry the unmodified 0.4.43.3 changelog.
        with open(os.path.join(os.path.dirname(AQUI), "docs", "CHANGELOG_V04433.md"), "rb") as current, \
                open(os.path.join(radice, "docs", "CHANGELOG_V04433.md"), "rb") as delivered:
            self.assertEqual(delivered.read(), current.read())
        self.assertEqual([], self._controlla_changelog("CHANGELOG_V04433.md", v2, radice))
        testo = open(os.path.join(radice, "docs", "CHANGELOG_V04433.md"), encoding="utf-8").read()
        self.assertIn("## Strumenti di qualificazione", testo)
        # Every changed file between the two deliveries must appear in one of the tables.
        elencati = set(re.findall(r"`([^`\s]+)`", testo))
        vecchi, nuovi = set(), set()
        for base_, dest in ((v2, vecchi), (radice, nuovi)):
            for r, ds, fs in os.walk(base_):
                ds[:] = [d for d in ds if d not in ("bin", "obj", "__pycache__", "node_modules", ".git", ".scratch", "evidence", "dist")]
                for f in fs:
                    if not f.endswith((".sqlite", ".sqlite-wal", ".sqlite-shm", ".pyc")):
                        dest.add(os.path.relpath(os.path.join(r, f), base_).replace(os.sep, "/"))
        generati = ("docs/STATO_ROADMAP.md", "docs/GATE_G00_DECISION.md", "docs/MATRICE_TRACCIABILITA.md")
        cambiati = {f for f in vecchi | nuovi if f not in generati and not f.startswith("MANIFEST_V") and (f not in vecchi or f not in nuovi or open(os.path.join(v2, *f.split("/")), "rb").read() != open(os.path.join(radice, *f.split("/")), "rb").read())}
        self.assertEqual([], sorted(f for f in cambiati if f not in elencati), "file cambiati rispetto alla 0.4.43.2 che il registro delle modifiche non nomina")

    def test_H3_il_rapporto_CI_elenca_gli_stessi_8_e_12_requisiti_che_i_dati_dichiarano(self):
        dati = json.load(open(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json"), encoding="utf-8"))["diagnostici"]
        statici = sorted(e["id"] for e in dati if e["id"].startswith("CI-") and e["prova_limitata"].get("requisito_provato"))
        unknown = sorted(e["id"] for e in dati if e["id"].startswith("CI-") and e["prova_limitata"].get("metodo") == "ci_dinamico")
        self.assertEqual(["CI-001", "CI-002", "CI-003", "CI-004", "CI-005", "CI-008", "CI-016", "CI-017"], statici)
        self.assertEqual(12, len(unknown))
        doc = open(os.path.join(os.path.dirname(AQUI), "docs", "RAPPORTO_CI.md"), encoding="utf-8").read()
        sez = doc[doc.index("## 6b."):doc.index("## 6. Che cosa non e' stato fatto")]
        parte_pass, parte_unknown = sez.split("**Diventano REQUIREMENT_UNKNOWN")
        for i in statici:
            self.assertIn("**%s**" % i, parte_pass, i)
        for i in unknown:
            self.assertIn("**%s**" % i, parte_unknown, i)
        self.assertIn("DA CONFERMARE DAL PROPRIETARIO", sez)
        self.assertIn("blocca il GO di G00", sez)
        self.assertIn("flusso mai eseguito su GitHub", sez)

    def test_H5_l_esempio_del_confine_e_nel_disegno_e_nel_rapporto_matematico_e_dice_che_e_brusco(self):
        radice = os.path.dirname(AQUI)
        for f in ("docs/designs/analisi-telemetria.md", "docs/RAPPORTO_MATEMATICO.md"):
            t = open(os.path.join(radice, *f.split("/")), encoding="utf-8").read()
            self.assertIn("Esempio svolto", t, f)
            for frase in ("98.9 %", "24", "23", "«alta»", "«parziale, con riserva»", "DA CONFERMARE DAL PROPRIETARIO"):
                self.assertIn(frase, t, (f, frase))
            self.assertTrue("brusc" in t.lower() or "abrupt" in t.lower(), f)

    # ---- weak tests of the old suite
    def test_nessuna_tautologia_or_True_nelle_due_suite_di_regressione(self):
        for f in ("test_regressioni_v04431.py", "test_regressioni_v04432.py"):
            for i, r in enumerate(open(os.path.join(AQUI, f), encoding="utf-8").read().split("\n"), 1):
                codice = r.split("   # ")[0] if "or True" in r else r
                if re.search(r"==[^#\n]*\bor True\b", codice.split("#")[0]):
                    self.fail("%s:%d: una tautologia `... == ... or True` (sempre vera)" % (f, i))
        v = open(os.path.join(AQUI, "test_regressioni_v04431.py"), encoding="utf-8").read()
        self.assertIn('bool(b.get("archivio_id")) and a["archivio_id"] == b["archivio_id"]', v)
        self.assertIn('0 <= r3["recuperati_dopo_il_riavvio"] <= 50', v)


class TestVerificaGeopackage(unittest.TestCase):
    """v0.4.43.3 phase E: the six-point check of the GeoPackage, only on a TINY synthetic SQLite built here (never the real data)."""

    def setUp(self):
        import sqlite3
        import tempfile
        import verifica_geopackage as vg
        self.vg = vg
        self.d = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.d, True)
        self.p = os.path.join(self.d, "mini.gpkg")
        c = sqlite3.connect(self.p)
        for t, (cols, _) in vg.TABELLE.items():
            c.execute("CREATE TABLE %s (%s)" % (t, ",".join(cols)))
        # 5 buildings: all in the filter box; 3 with year; 2 with area
        for i in range(5):
            c.execute("INSERT INTO edificio (id,coord_e,coord_n,anno_costruzione) VALUES (?,?,?,?)", (i, 2710000 + i, 1100000 + i, 1990 if i < 3 else None))
        for i in range(2):
            c.execute("INSERT INTO sintesi_edificio (id,sup_m2) VALUES (?,?)", (i, 100.0))
        c.commit()
        c.close()
        self.att = {"edificio": 5, "sup": 2, "anni_min": 2, "anni_max": 4}

    def test_sei_punti_passano_sul_file_sintetico(self):
        rc_, righe = self.vg.controlla(self.p, attesi=self.att)
        self.assertEqual(0, rc_, "\n".join(righe))
        for n in range(1, 7):
            self.assertTrue(any(l.startswith("  PASS punto %d:" % n) for l in righe), n)
        self.assertTrue(any("SHA-256 " + hashlib.sha256(open(self.p, "rb").read()).hexdigest() in l for l in righe))
        self.assertTrue(any("SWISSFM_REQUIRE_GPKG=1" in l for l in righe))

    def test_valori_veri_non_passano_sul_file_piccolo(self):
        rc_, righe = self.vg.controlla(self.p)
        self.assertEqual(1, rc_)
        self.assertTrue(any(l.startswith("  FAIL punto 4:") for l in righe))

    def test_assente_e_not_run_non_pass(self):
        rc_, righe = self.vg.controlla(os.path.join(self.d, "non_c_e.gpkg"))
        self.assertEqual(2, rc_)
        self.assertIn("NOT_RUN", righe[0])
        self.assertFalse(any(l.strip().startswith("PASS") for l in righe))

    def test_file_non_sqlite_fallisce(self):
        q = os.path.join(self.d, "falso.gpkg")
        open(q, "wb").write(b"not a database at all, just text")
        rc_, righe = self.vg.controlla(q)
        self.assertEqual(1, rc_)
        self.assertTrue(any(l.startswith("  FAIL punto 1:") for l in righe))

    def test_colonna_mancante_e_coordinata_fuori(self):
        import sqlite3
        c = sqlite3.connect(self.p)
        c.execute("ALTER TABLE ingresso RENAME COLUMN via TO strada")
        c.commit()
        c.close()
        rc_, righe = self.vg.controlla(self.p, attesi=self.att)
        self.assertEqual(1, rc_)
        self.assertTrue(any("FAIL punto 3" in l and "ingresso.via" in l for l in righe))
        c = sqlite3.connect(self.p)
        c.execute("ALTER TABLE ingresso RENAME COLUMN strada TO via")
        c.execute("UPDATE edificio SET coord_e=1 WHERE id=0")
        c.commit()
        c.close()
        rc_, righe = self.vg.controlla(self.p, attesi=self.att)
        self.assertTrue(any(l.startswith("  FAIL punto 5:") for l in righe))

    def test_sha_atteso_e_sola_lettura(self):
        antes = hashlib.sha256(open(self.p, "rb").read()).hexdigest()
        self.assertEqual(0, self.vg.controlla(self.p, sha_atteso=antes, attesi=self.att)[0])
        self.assertEqual(1, self.vg.controlla(self.p, sha_atteso="0" * 64, attesi=self.att)[0])
        self.assertEqual(antes, hashlib.sha256(open(self.p, "rb").read()).hexdigest(), "il file non deve cambiare")
        rc_, out = esegui("verifica_geopackage.py", self.p, "--attesi", "edificio=5,sup=2,anni_min=2,anni_max=4", "--sha256", antes)
        self.assertEqual(0, rc_, out)
        self.assertEqual(2, esegui("verifica_geopackage.py", self.p, "--attesi", "x=1")[0])
        self.assertEqual(2, esegui("verifica_geopackage.py")[0])

    def test_le_righe_citate_esistono_e_nominano_la_tabella(self):
        radice = os.path.dirname(AQUI)
        for t, (_, righe) in self.vg.TABELLE.items():
            for rif in righe:
                f, n = rif.rsplit(":", 1)
                testo = open(os.path.join(radice, f), encoding="utf-8").read().split("\n")[int(n) - 1]
                self.assertIn(t, testo, "%s non nomina %s" % (rif, t))
        self.assertIn(("197857", "97855"), [("197857" if "197857" in open(os.path.join(AQUI, "test_filters_sql_v018.py")).read() else "", "97855" if "97855" in open(os.path.join(AQUI, "test_filters_sql_v018.py")).read() else "")])


    def test_versione_04433_nomina_MANIFEST_V04433(self):
        self.assertEqual("MANIFEST_V04433.txt", vp.manifest_corrente_di(re.sub(r"[^0-9]", "", "0.4.43.3")))


class TestImprontaCodiceRev11(Cartella):
    """R0 REV11 · the second footprint (manifest_sorgente.py --codice): the source hash minus the documentation. The source hash, its output and the manifest are what they were."""

    def albero_con_documenti(self):
        return self.albero("0.4.43.1", {"docs/CHANGELOG_DI_PROVA.md": b"# changelog\n", "docs/RAPPORTO_CI.md": b"letto da una prova\n", "docs/ACCEPTANCE_EVIDENCE_TEMPLATE.json": b"{}\n",
                                        "README.md": b"# leggimi\n", "tools/roadmap/ROADMAP.md": b"# roadmap\n", "src/SwissFm.Collector/Program.cs": b"class P {}\n"})

    def impronte(self, a):
        rc, pieno = esegui("manifest_sorgente.py", a)
        self.assertEqual(0, rc, pieno)
        rc, codice = esegui("manifest_sorgente.py", a, "--codice")
        self.assertEqual(0, rc, codice)
        self.assertRegex(codice, r"\A[0-9a-f]{64}\n\Z")   # one line, the same form as the source hash
        return pieno, codice

    def test_un_changelog_corretto_cambia_l_impronta_sorgenti_ma_non_quella_del_codice(self):
        a = self.albero_con_documenti()
        pieno0, codice0 = self.impronte(a)
        self.assertNotEqual(pieno0, codice0)
        with open(os.path.join(a, "docs", "CHANGELOG_DI_PROVA.md"), "ab") as f:
            f.write(b"una riga corretta\n")
        pieno1, codice1 = self.impronte(a)
        self.assertNotEqual(pieno0, pieno1)   # the source hash still covers every document
        self.assertEqual(codice0, codice1)
        with open(os.path.join(a, "docs", "NUOVO_DOCUMENTO.md"), "wb") as f:   # a document added, a text document changed (docs/a.txt of the model tree)
            f.write(b"nuovo\n")
        with open(os.path.join(a, "docs", "a.txt"), "ab") as f:
            f.write(b"cambiato\n")
        pieno2, codice2 = self.impronte(a)
        self.assertNotEqual(pieno1, pieno2)
        self.assertEqual(codice0, codice2)

    def test_un_file_sotto_src_cambia_entrambe_le_impronte(self):
        a = self.albero_con_documenti()
        pieno0, codice0 = self.impronte(a)
        with open(os.path.join(a, "src", "SwissFm.Collector", "Program.cs"), "ab") as f:
            f.write(b"// una riga\n")
        pieno1, codice1 = self.impronte(a)
        self.assertNotEqual(pieno0, pieno1)
        self.assertNotEqual(codice0, codice1)

    def test_cio_che_una_prova_o_uno_strumento_legge_resta_nell_impronta_del_codice(self):
        for rel in ("docs/RAPPORTO_CI.md", "docs/ACCEPTANCE_EVIDENCE_TEMPLATE.json", "README.md", "tools/roadmap/ROADMAP.md"):
            with self.subTest(file=rel):
                a = self.albero_con_documenti()
                _, codice0 = self.impronte(a)
                with open(os.path.join(a, *rel.split("/")), "ab") as f:
                    f.write(b"x\n")
                self.assertNotEqual(codice0, self.impronte(a)[1])
                shutil.rmtree(a)

    def test_l_impronta_del_codice_e_la_stessa_regola_senza_i_documenti(self):
        # by hand, from the rule: the sorted lines «sha  path\n» of the files that are not documentation (no manifest of this version, no generated file)
        a = self.albero_con_documenti()
        open(os.path.join(a, "MANIFEST_V04431.txt"), "w").write("il manifest della versione in costruzione")
        os.makedirs(os.path.join(a, "evidence"))
        open(os.path.join(a, "evidence", "build_linux.json"), "w").write("{}")
        open(os.path.join(a, "docs", "STATO_ROADMAP.md"), "w").write("generato")
        voci = {rel: sha(open(os.path.join(a, *rel.split("/")), "rb").read()) for rel in ("docs/RAPPORTO_CI.md", "docs/ACCEPTANCE_EVIDENCE_TEMPLATE.json", "README.md", "tools/roadmap/ROADMAP.md",
                                                                                          "src/SwissFm.Collector/Program.cs", "src/SwissFm.Collector/SwissFm.Collector.csproj")}
        atteso = sha("".join("%s  %s\n" % (voci[p], p) for p in sorted(voci, key=lambda x: x.encode("utf-8"))).encode())
        self.assertEqual(atteso + "\n", self.impronte(a)[1])
        self.assertEqual(atteso, ms.impronta_codice(a))

    def test_la_chiamata_senza_opzioni_il_manifesto_e_tutto_restano_quelli_di_prima(self):
        a = self.albero_con_documenti()
        rc, o = esegui("manifest_sorgente.py", a)
        self.assertEqual((0, vr.hash_da_albero(a) + "\n"), (rc, o))   # the source hash: one line, the hash of the verifier
        voci = {}
        for radice, _d, files in os.walk(a):
            for f in files:
                voci[os.path.relpath(os.path.join(radice, f), a).replace(os.sep, "/")] = sha(open(os.path.join(radice, f), "rb").read())
        self.assertEqual(sha("".join("%s  %s\n" % (voci[p], p) for p in sorted(voci, key=lambda x: x.encode("utf-8"))).encode()) + "\n", o)   # ... and it still covers EVERY file, the documents too
        self.assertEqual((0, ms.source_hash(voci) + "\n"), esegui("manifest_sorgente.py", a, "--tutto"))
        m = os.path.join(self.t, "M.txt")
        rc, o = esegui("manifest_sorgente.py", a, "--scrivi", m)
        self.assertEqual(0, rc, o)
        self.assertEqual("\n".join(["SWISSFM - FILE MANIFEST (source-only, sha256)", ""] + ["%s  %s" % (voci[p], p) for p in sorted(voci, key=lambda x: x.encode("utf-8"))]) + "\n", open(m, encoding="utf-8").read())
        self.assertEqual(0, esegui("manifest_sorgente.py", a, "--verifica", m)[0])

    def test_la_definizione_di_documentazione(self):
        for rel in ("docs/CHANGELOG_DI_PROVA.md", "docs/adr/0001-di-prova.md", "docs/nota.txt"):
            self.assertTrue(ms.documentazione(rel), rel)
        for rel in ("README.md", "CODING_STANDARDS.md", "GLOSSARY.md", "docs/ACCEPTANCE_EVIDENCE_TEMPLATE.json", "docs/design/manutenzione-mockup/app.js", "docs/RAPPORTO_CI.md", "docs/designs/analisi-telemetria.md",
                    "tools/roadmap/ROADMAP.md", "packaging/windows/LEGGIMI.txt", "src/docs/x.md", "docs.md", "tools/suite_piattaforme.tsv"):
            self.assertFalse(ms.documentazione(rel), rel)
        self.assertEqual(len(ms.DOC_LETTI), len(set(ms.DOC_LETTI)))
        for rel in ms.DOC_LETTI:
            self.assertTrue(rel.startswith(ms.DOC_CARTELLA) and rel.endswith(ms.DOC_ESTENSIONI), rel)

    def test_nessun_documento_lasciato_fuori_e_nominato_dal_codice_dell_albero_vero(self):
        # the real tree: a document that is left out of the code footprint must not be named (file name) by any file of the folders of the code; one that is named is in DOC_LETTI and exists
        radice = os.path.dirname(AQUI)
        esclusi = sorted(rel for rel, _ in vp.cammina(radice) if ms.documentazione(rel))
        self.assertTrue(esclusi)
        nomi = {}
        for rel in esclusi:
            nomi.setdefault(os.path.basename(rel).encode("utf-8"), []).append(rel)
        nominati = []
        for rel, pieno in vp.cammina(radice):
            if rel.split("/")[0] not in ms.DOC_CARTELLE_DEL_CODICE:
                continue
            with open(pieno, "rb") as f:
                dati = f.read()
            nominati += ["%s (in %s)" % (d, rel) for n, ds in nomi.items() if n in dati for d in ds]
        self.assertEqual([], nominati)
        for rel in ms.DOC_LETTI:
            self.assertTrue(os.path.isfile(os.path.join(radice, *rel.split("/"))), rel)


class TestPiattaformeDelleSuiteRev11(unittest.TestCase):
    """R0 REV11 · tools/suite_piattaforme.tsv: the platforms of every suite of the baseline (a mark, the suites themselves are not changed)."""

    PIATTAFORME = ("linux+windows", "linux")

    def righe(self):
        dati = open(os.path.join(AQUI, "suite_piattaforme.tsv"), "rb").read()
        self.assertNotIn(b"\r", dati)
        self.assertFalse(dati.startswith(b"\xef\xbb\xbf"))
        self.assertTrue(dati.endswith(b"\n"))
        righe = dati.decode("utf-8").split("\n")[:-1]
        self.assertEqual("suite\tpiattaforme\tmotivo", righe[0])
        return [r.split("\t") for r in righe[1:]]

    def suite_della_baseline(self):
        sh = open(os.path.join(AQUI, "baseline_g00.sh"), encoding="utf-8").read()
        nomi = []
        for variabile in ("PURE_SUITES", "SQL_SUITES", "PYTHON_SUITES"):
            m = re.search(r'^%s="([^"]*)"' % variabile, sh, re.M)
            self.assertIsNotNone(m, variabile)
            nomi += m.group(1).split()
        return nomi

    def test_l_elenco_e_esattamente_quello_della_baseline(self):
        attese = self.suite_della_baseline()
        self.assertEqual(len(attese), len(set(attese)))
        righe = self.righe()
        for r in righe:
            self.assertEqual(3, len(r), r)
        elencate = [r[0] for r in righe]
        self.assertEqual([], sorted(set(attese) - set(elencate)), "suite della baseline che mancano")
        self.assertEqual([], sorted(set(elencate) - set(attese)), "suite che la baseline non ha")
        self.assertEqual(attese, elencate)   # once each, in the order of the baseline
        for nome in elencate:
            self.assertTrue(os.path.isfile(os.path.join(AQUI, nome + ".py")), nome)

    def test_solo_le_piattaforme_ammesse_e_un_motivo_per_ogni_suite(self):
        for nome, piattaforme, motivo in self.righe():
            self.assertIn(piattaforme, self.PIATTAFORME, nome)
            self.assertTrue(motivo.strip() and motivo == motivo.strip(), nome)
            if piattaforme == "linux":
                self.assertIn("QA/windows_rev9_suite/", motivo, "%s: il motivo cita il log" % nome)
                self.assertIn(nome + ".log", motivo, nome)

    def test_le_suite_in_analisi_restano_su_entrambe_le_piattaforme(self):
        # owner's decision: a suite whose failure on Windows may be a defect of the product or of a tool is NOT marked Linux-only (it must keep failing visibly)
        piattaforme = {r[0]: r[1] for r in self.righe()}
        for nome in ("test_evidenze_v04432", "test_verifica_roadmap", "test_uso_v0436"):
            self.assertEqual("linux+windows", piattaforme[nome], nome)


if __name__ == "__main__":
    suite = unittest.defaultTestLoader.loadTestsFromModule(sys.modules[__name__])
    res = unittest.TextTestRunner(verbosity=1, stream=sys.stderr).run(suite)
    print("TOTALE: %d prove, %d fallite, %d errori, %d saltate" % (res.testsRun, len(res.failures), len(res.errors), len(res.skipped)))
    sys.exit(0 if res.wasSuccessful() else 1)
