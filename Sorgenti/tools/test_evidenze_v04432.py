#!/usr/bin/env python3
"""v0.4.43.2 (phase B) - pure tests of the PORTABLE EVIDENCE: tools/raccogli_evidenze.py (the collector), tools/evidenze_portabili.py (the offline checks of a tree) and the way tools/verifica_roadmap.py reads it.
EVD-001..EVD-020 by those ids. No network port, no Collector, no dotnet, no Windows: every tree is built here from a synthetic baseline folder (the same helper as tools/test_strumenti_v04432.py) by the REAL collector.

  python3 tools/test_evidenze_v04432.py        run everything, print one line per EVD id («EVD-nnn PASS|FAIL|NOT_RUN (n test)»), exit 1 if a test fails

NOT_RUN by nature: EVD-014 («Verifica Windows») can only be run on Windows. Here it is reported NOT_RUN, never PASS; the Windows-specific NAME rules that can be checked on any system are tested separately
(test_regole_dei_nomi_di_windows_valgono_anche_su_linux) and are not claimed as the Windows verification.
The tests prove CONSISTENCY and INTEGRITY, not authenticity (EVD-020 says so with a counter-example)."""
import os as _os_g10
import sys as _sys_g10
_sys_g10.dont_write_bytecode = True   # v0.4.43.2 correction (G-10): these tests run the tools as programs (which refuse to start when a __pycache__ is under tools/): they must not leave bytecode, nor their child processes
_os_g10.environ["PYTHONDONTWRITEBYTECODE"] = "1"
import ast
import contextlib
import copy
import io
import json
import ntpath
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
import derivazione_log as dl  # noqa: E402
import evidenze_portabili as ep  # noqa: E402
import raccogli_evidenze as rc  # noqa: E402
import verifica_roadmap as vr  # noqa: E402
from test_strumenti_v04432 import baseline, passi_buoni  # noqa: E402  (helpers only: no test class is imported)

VERSIONE = "0.4.43.1"
RM = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
assert vr.unisci_supplementari(RM, open(os.path.join(AQUI, vr.FILE_SUPPL), "rb").read()) == []   # the roadmap the verifier reads = roadmap.json + supplementari_v04433.json; the collector derives every id of both
IDS = vr.ids_della_roadmap(RM)
_BASE = tempfile.mkdtemp(prefix="evd_base_")
FIXTURE = {}


def _costruisci_fixture():
    """ONE small tree of evidence made by the collector (kept in _BASE, copied by every test) and the source tree it refers to."""
    alb = os.path.join(_BASE, "sorgenti")
    os.makedirs(os.path.join(alb, "src", "SwissFm.Collector"))
    with open(os.path.join(alb, "src", "SwissFm.Collector", "SwissFm.Collector.csproj"), "w") as f:
        f.write("<Project><PropertyGroup><VersionPrefix>%s</VersionPrefix></PropertyGroup></Project>" % VERSIONE)
    with open(os.path.join(alb, "a.txt"), "w") as f:
        f.write("sorgente di prova\n")
    h = vr.hash_da_albero(alb)
    d = baseline(_BASE, passi_buoni(), None, tree=h)
    out = os.path.join(_BASE, "evidenze")
    buf = io.StringIO()
    with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
        r = rc.main(["x", "--baseline", d, "--versione", VERSIONE, "--out", out, "--sessione", "sessione_di_prova_0001"])
    FIXTURE.update(albero=alb, hash=h, evidenze=out, esito=r, testo=buf.getvalue())


_costruisci_fixture()


def tutti_gli_errori(r):
    return list(r["errori"]) + [e for v in r["per_file"].values() for e in v]


def riscrivi_manifest(radice):
    """After a deliberate change: rewrites the manifest so that it is consistent with the files (what an attacker who can write the tree would do)."""
    ep.scrivi_manifest(radice, [ep.FILE_GATE, "roadmap/roadmap_status.json"] + ["roadmap/gate_g%02d.json" % n for n in range(1, 12)])


def jl(path):
    return json.load(open(path, encoding="utf-8"))


def js(path, obj):
    with open(path, "w", encoding="utf-8") as f:
        json.dump(obj, f, ensure_ascii=False, indent=1)


class Base(unittest.TestCase):
    def setUp(self):
        self.t = tempfile.mkdtemp(prefix="evd_test_")
        self.ev = self.copia(FIXTURE["evidenze"], "evidence")

    def tearDown(self):
        shutil.rmtree(self.t, ignore_errors=True)

    def copia(self, sorgente, nome):
        d = os.path.join(self.t, nome)
        shutil.copytree(sorgente, d, symlinks=True)
        return d

    def verifica(self, radice=None, versione=VERSIONE):
        return ep.verifica_albero(radice or self.ev, versione)

    def valuta(self, radice=None, hash_=None, versione=VERSIONE):
        """(gates, report) as the verifier computes them from the tree (no write)."""
        ctx = vr.Contesto(RM, vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP)), True, None, *ep.carica_diagnostici(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json")), True)
        evid, rapporto = vr.carica_evidenze_portabili(radice or self.ev, IDS, ctx, versione)
        return vr.valuta(RM, evid, rapporto, hash_ or FIXTURE["hash"], versione, None, {}, True, True, IDS), rapporto

    def record(self, rel="regression_checks/regression_checks.json"):
        return jl(os.path.join(self.ev, *rel.split("/")))

    def scrivi_record(self, rel, obj):
        js(os.path.join(self.ev, *rel.split("/")), obj)

    def un_log(self):
        return os.path.join(self.ev, "linux", "log", "log.txt")


# ------------------------------------------------------------------------------------------------------------------------------ EVD-014: what the Windows verification covers (v0.4.43.3 correction cycle 1, H-5)
# The data (tools/roadmap/requisiti_diagnostici.json) say EVD-014 covers: paths (relative ones too), separators, case-insensitive collisions, junctions, NTFS permissions, extraction, hash, the strict verifier. Each item is a small function below.
# The PURE parts (argument builders, ntpath name rules, the reading of an exit code) are tested on any system; the parts that need Windows (junction, icacls) run only on win32 and are NOT_RUN elsewhere (exit 2), never a PASS.
SID_TUTTI = "*S-1-1-0"   # «Everyone» by SID: the localized names (Everyone, Tutti, Jeder) are never used


def argomenti_giunzione(link, destinazione):
    """The command that makes an NTFS junction `link` -> `destinazione` (no administrator rights needed)."""
    return ["cmd", "/c", "mklink", "/J", link, destinazione]


def argomenti_nega_lettura(percorso):
    """icacls: deny READING THE DATA to Everyone (by SID) on `percorso`. R0 REV9 · (RD), not (R): the generic read right also takes away the right to read the
    attributes and the permissions of the file, and then icacls itself cannot remove the entry again (exit 5, seen on a GitHub Windows runner)."""
    return ["icacls", percorso, "/deny", "%s:(RD)" % SID_TUTTI]


def argomenti_ripristina_permessi(percorso):
    """icacls: remove the DENY entries of Everyone (by SID) from `percorso`: the file is readable and deletable again."""
    return ["icacls", percorso, "/remove:d", SID_TUTTI]


def chiave_ntfs(rel):
    """The key under which NTFS sees a relative name: separators folded to «\\», «.» and «..» resolved, case folded (ntpath rules, the same on any system)."""
    return ntpath.normcase(ntpath.normpath(rel.replace("/", "\\")))


def collisioni_ntfs(chiavi):
    """[[names]] of the groups of names that NTFS would merge into ONE file (they differ only by case or by a «.»/«..» segment)."""
    gruppi = {}
    for k in chiavi:
        gruppi.setdefault(chiave_ntfs(k), []).append(k)
    return [sorted(v) for v in gruppi.values() if len(v) > 1]


def problemi_percorsi_relativi(chiavi):
    """The manifest keys must be RELATIVE paths inside the tree: no drive («C:x»), no root («\\x»), no «..» that leaves it (ntpath rules)."""
    p = []
    for k in chiavi:
        n = ntpath.normpath(k.replace("/", "\\"))
        if ntpath.splitdrive(n)[0] or n.startswith("\\") or n == ".." or n.startswith("..\\"):
            p.append("la chiave del manifest non e' un percorso relativo dentro l'albero: %s" % k)
    return p


def relativo_da(cwd, albero):
    """`albero` as a path relative to the folder `cwd` (ntpath on Windows paths): what a person types when the evidence folder is next to where they stand."""
    return ntpath.relpath(albero, cwd) if ntpath.splitdrive(albero)[0] else os.path.relpath(albero, cwd)


def problemi_verificatore_severo(rc, uscita):
    """The strict verifier run on an extracted tree: exit 0 (GO) or 2 (NO-GO: the tree is READ and judged) are fine; 3, 4, 5, 64 (roadmap or evidence invalid, hash not determinable, usage) or a stack trace are problems."""
    p = []
    if rc not in (0, 2):
        p.append("il verificatore severo sull'albero estratto ha dato l'uscita %s (attese 0 o 2): %s" % (rc, uscita.strip()[-300:]))
    if "Traceback" in uscita:
        p.append("il verificatore severo sull'albero estratto ha stampato una traccia dello stack")
    return p


def prova_verificatore_severo(albero, versione=VERSIONE):
    """Runs `verifica_roadmap.py --strict --gate G00` (a child process, python -B -I) on the extracted tree and reads the exit code."""
    argv = [sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_roadmap.py"), "--strict", "--gate", "G00", "--versione", versione, "--radice", os.path.dirname(AQUI), "--evidenze", albero, "--no-scrivi"]
    pr = subprocess.run(argv, capture_output=True, text=True, encoding="utf-8", timeout=300)   # R0 REV11 · the verifier writes UTF-8 whatever the console is, and it is read as UTF-8: with text=True alone a Windows runner in UTF-8 mode could not decode the cp1252 of this python -I child, and the output was None
    return problemi_verificatore_severo(pr.returncode, pr.stdout + pr.stderr)


def prova_percorsi_relativi(albero, versione=VERSIONE):
    """The portable check, in a child process, with the tree given as a RELATIVE path («estratta»), as «.\\estratta»-like and from a sibling folder («..\\x\\estratta»): same result (exit 0) whatever the way it is written."""
    padre = os.path.dirname(albero)
    fratello = os.path.join(padre, "fratello")
    os.makedirs(fratello, exist_ok=True)
    p = []
    for cwd in (padre, fratello):
        rel = relativo_da(cwd, albero)
        pr = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "evidenze_portabili.py"), rel, "--versione", versione], capture_output=True, text=True, timeout=120, cwd=cwd)
        if pr.returncode != 0:
            p.append("il controllo portabile con il percorso relativo %r (da %s) ha dato l'uscita %s: %s" % (rel, cwd, pr.returncode, (pr.stdout + pr.stderr).strip()[-200:]))
    return p


def prova_giunzione(radice, lavoro, versione=VERSIONE):
    """WINDOWS ONLY · a junction (`cmd /c mklink /J`) to the tree, and a junction inside a copy of it, are REFUSED by name (a walk would follow them out of the tree). The junctions are removed with `os.rmdir` (the target is not touched)."""
    p = []
    link = os.path.join(lavoro, "giunzione evidenze")
    copia = os.path.join(lavoro, "albero con giunzione")
    interno = os.path.join(copia, "giunzione interna")
    try:
        r = subprocess.run(argomenti_giunzione(link, radice), capture_output=True, text=True, timeout=60)
        if r.returncode != 0:
            return ["mklink /J non e' riuscito (uscita %s): %s" % (r.returncode, (r.stdout + r.stderr).strip()[-200:])]
        if not ep.e_giunzione(link):
            p.append("la giunzione e' stata creata ma os.path.isjunction non la riconosce: la prova non prova nulla")
        if not any("collegamento simbolico" in e for e in ep.verifica_albero(link, versione)["errori"]):
            p.append("la cartella delle evidenze data come giunzione NON e' rifiutata")
        shutil.copytree(radice, copia)
        r = subprocess.run(argomenti_giunzione(interno, radice), capture_output=True, text=True, timeout=60)
        if r.returncode != 0:
            p.append("mklink /J dentro l'albero non e' riuscito (uscita %s)" % r.returncode)
        elif not any("collegamento simbolico a una cartella" in e for e in ep.verifica_albero(copia, versione)["errori"]):
            p.append("una giunzione DENTRO l'albero non e' rifiutata")
    finally:
        for g in (link, interno):
            if os.path.lexists(g):
                try:
                    os.rmdir(g)
                except OSError:
                    pass
        shutil.rmtree(copia, ignore_errors=True)
    return p


def prova_permessi_ntfs(radice, lavoro, versione=VERSIONE):
    """WINDOWS ONLY · a file of a copy of the tree with READ denied to Everyone (`icacls <file> /deny *S-1-1-0:(R)`): opening it fails, and the verifier REPORTS it as an error of the tree (no crash). Then `/remove:d` restores it and the tree is valid again."""
    copia = os.path.join(lavoro, "albero con permessi")
    shutil.copytree(radice, copia)
    rel = next(f for f in sorted(ep.elenca_file(copia)[0]) if f != ep.FILE_MANIFEST)
    file = os.path.join(copia, *rel.split("/"))
    p, negato = [], False
    try:
        r = subprocess.run(argomenti_nega_lettura(file), capture_output=True, text=True, timeout=60)
        if r.returncode != 0:
            return ["icacls /deny non e' riuscito (uscita %s): %s" % (r.returncode, (r.stdout + r.stderr).strip()[-200:])]
        negato = True
        try:
            open(file, "rb").close()
            p.append("il permesso negato non ha effetto (il file si apre ancora): la prova non prova nulla")
        except PermissionError:
            try:
                errori = ep.verifica_albero(copia, versione)["errori"]
            except Exception as e:  # noqa: BLE001
                return ["il verificatore ha FALLITO con un'eccezione davanti a un file illeggibile: %s" % e]
            if not any(rel in e and "non si legge" in e for e in errori):
                p.append("un file senza permesso di lettura non e' segnalato dal verificatore (errori: %s)" % errori[:2])
    finally:
        if negato:
            r = subprocess.run(argomenti_ripristina_permessi(file), capture_output=True, text=True, timeout=60)
            if r.returncode != 0:
                p.append("icacls /remove:d non e' riuscito (uscita %s): il permesso non e' stato ripristinato" % r.returncode)
        shutil.rmtree(copia, ignore_errors=True)
    return p


def prova_windows(radice, lavoro, solo_portabili=False):
    """The checks of EVD-014 (verification on Windows). Returns the list of problems found (empty = none).
    Portable part (also run on Linux by the helper's own test, never claimed as the Windows verification): the manifest keys are relative, use only «/», no two keys NTFS would merge (ntpath rules), bytes are bytes (no newline conversion), the
    tree is valid, and, on a copy extracted from a zip, the portable check works with relative paths and the strict verifier reads the tree.
    Windows part (only when sys.platform == win32 and solo_portabili is False): the tree is copied under a path with spaces and non-ASCII letters, verified there with the real verifier, extracted from a zip with Python's zipfile, the verifier
    in a child process (python -B -I) gives the same manifest hash; junctions are refused; a file with read denied by icacls is reported, not a crash."""
    problemi = []
    mp = os.path.join(radice, "manifest_sha256.json")
    try:
        m = json.load(open(mp, encoding="utf-8"))
    except Exception as e:  # noqa: BLE001
        return ["manifest_sha256.json illeggibile: %s" % e]
    chiavi = list(m.get("file", {}))
    for k in chiavi:
        if "\\" in k:
            problemi.append("la chiave del manifest usa il separatore «\\» invece di «/»: %s" % k)
    for g in collisioni_ntfs(chiavi):
        problemi.append("due nomi differiscono solo per le maiuscole (su NTFS sono lo stesso file): %s" % ", ".join(g))
    problemi += problemi_percorsi_relativi(chiavi)
    r = ep.verifica_albero(radice, VERSIONE)
    for e in tutti_gli_errori(r):
        problemi.append("verifica_albero: %s" % e)
    z = os.path.join(lavoro, "evidenze_windows.zip")
    with zipfile.ZipFile(z, "w", zipfile.ZIP_DEFLATED) as zf:
        for dp, _dn, fn in os.walk(radice):
            for f in fn:
                p = os.path.join(dp, f)
                zf.write(p, os.path.relpath(p, radice).replace(os.sep, "/"))
    estr = os.path.join(lavoro, "estratta windows")
    with zipfile.ZipFile(z) as zf:
        zf.extractall(estr)
    problemi += prova_percorsi_relativi(estr)
    problemi += prova_verificatore_severo(estr)
    if solo_portabili or sys.platform != "win32":
        return problemi
    dest = os.path.join(lavoro, "cartella con spazi e \u00e8\u00fc\u4e16\u754c", "evidenze portate")
    shutil.copytree(radice, dest)
    for e in tutti_gli_errori(ep.verifica_albero(dest, VERSIONE)):
        problemi.append("dopo la copia in un percorso con spazi e lettere non ASCII: %s" % e)
    for e in tutti_gli_errori(ep.verifica_albero(estr, VERSIONE)):
        problemi.append("dopo l'estrazione dello zip: %s" % e)
    codice = "import sys; sys.path.insert(0, %r); import evidenze_portabili as ep; r = ep.verifica_albero(%r, %r); print(r['manifest_sha256'], len(r['errori']))" % (AQUI, estr, VERSIONE)
    pr = subprocess.run([sys.executable, "-B", "-I", "-c", codice], capture_output=True, text=True, timeout=120)
    if pr.returncode != 0 or not pr.stdout.strip().endswith(" 0"):
        problemi.append("il verificatore in un processo isolato non ha dato zero errori: %s %s" % (pr.stdout.strip(), pr.stderr.strip()[-300:]))
    elif pr.stdout.split()[0] != ep.verifica_albero(radice, VERSIONE)["manifest_sha256"]:
        problemi.append("l'impronta del manifest dopo l'estrazione e' diversa da quella dell'originale")
    problemi += prova_giunzione(radice, lavoro)
    problemi += prova_permessi_ntfs(radice, lavoro)
    return problemi


class TestFondamenta(Base):
    def test_la_raccolta_di_prova_e_valida_e_ha_la_struttura_prevista(self):
        self.assertEqual(0, FIXTURE["esito"], FIXTURE["testo"])
        for n in ("manifest_sha256.json", "index.json", "provenance.json"):
            self.assertTrue(os.path.isfile(os.path.join(self.ev, n)), n)
        for c in ep.CATEGORIE:
            self.assertTrue(os.path.isdir(os.path.join(self.ev, c)), c)
        man = jl(os.path.join(self.ev, "manifest_sha256.json"))
        self.assertNotIn("manifest_sha256.json", man["file"])   # a file cannot hold its own hash
        self.assertEqual([], tutti_gli_errori(self.verifica()))

    def test_i_record_non_contengono_nessun_percorso_della_macchina_che_li_ha_prodotti(self):
        for dp, dn, fn in os.walk(self.ev):
            for f in fn:
                if not f.endswith(".json"):
                    continue
                testo = open(os.path.join(dp, f), encoding="utf-8").read()
                self.assertNotIn(_BASE, testo, f)
                self.assertNotIn("/tmp/", testo, f)
                self.assertNotIn("/home/", testo, f)

    def test_l_hash_e_uno_solo_per_cartella_pacchetto_e_manifest(self):
        import manifest_sorgente as ms
        import verifica_pacchetto as vp
        a = FIXTURE["albero"]
        h = vr.hash_da_albero(a)
        entries = ms.scan(a, skip_prefix=vp.GENERATI) if hasattr(ms, "scan") else None
        self.assertIsNotNone(entries)
        self.assertEqual(h, vp.hash_valutazione(entries, vp.manifest_corrente_di(a) if hasattr(vp, "manifest_corrente_di") else None))
        self.assertEqual(FIXTURE["hash"], h)

    def test_la_raccolta_rifiuta_una_cartella_d_uscita_non_vuota(self):
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "raccogli_evidenze.py"), "--baseline", self.t, "--versione", VERSIONE, "--out", self.ev], capture_output=True, text=True)
        self.assertEqual(2, r.returncode)
        self.assertIn("non e' vuota", r.stderr)

    def test_regole_dei_nomi_di_windows_valgono_anche_su_linux(self):
        for p in ("CON", "linux/aux.txt", "linux/log/nul", "linux/log/a:b.txt", "linux\\log\\x", "C:/x", "//server/share/x", "linux/log/fine.", "linux/log/spazio ", "linux/log/a?b", "linux/log/COM1.log"):
            self.assertIsNotNone(ep.percorso_non_sicuro(p), p)
        for p in ("linux/log/log.txt", "linux/log/file con spazi.txt", "linux/log/è_ü_世界.txt"):
            self.assertIsNone(ep.percorso_non_sicuro(p), p)


class TestEVD(Base):
    # ---- EVD-001 .. EVD-004: the tree travels
    def test_EVD_001_pacchetto_trasferito_su_un_altra_macchina(self):
        altra = os.path.join(self.t, "altra_macchina", "destinazione")
        shutil.copytree(FIXTURE["evidenze"], altra, symlinks=True)
        # the original is gone: the copy must verify with nothing else
        shutil.rmtree(self.ev)
        r = self.verifica(altra)
        self.assertEqual([], tutti_gli_errori(r))
        g, rapporto = self.valuta(altra)
        self.assertTrue(all(v["valida"] for v in rapporto.values()), {k: v["errori"] for k, v in rapporto.items() if not v["valida"]})
        self.assertEqual("PASS", g["G00"]["controlli"]["G00-C03"]["stato"])

    def test_EVD_001_i_due_file_dell_albero_hanno_gli_stessi_byte_dopo_il_trasferimento(self):
        altra = os.path.join(self.t, "trasferita")
        shutil.copytree(FIXTURE["evidenze"], altra)
        self.assertEqual(jl(os.path.join(FIXTURE["evidenze"], "manifest_sha256.json")), jl(os.path.join(altra, "manifest_sha256.json")))
        self.assertEqual(self.verifica(altra)["manifest_sha256"], self.verifica(FIXTURE["evidenze"])["manifest_sha256"])

    def test_EVD_002_estrazione_in_una_cartella_differente(self):
        z = os.path.join(self.t, "evidenze.zip")
        with zipfile.ZipFile(z, "w", zipfile.ZIP_DEFLATED) as zf:
            for dp, dn, fn in os.walk(self.ev):
                for f in fn:
                    p = os.path.join(dp, f)
                    zf.write(p, os.path.relpath(p, self.ev).replace(os.sep, "/"))
        for nome in ("estratta_qui", os.path.join("un'altra", "profondita", "estratta")):
            dest = os.path.join(self.t, nome)
            with zipfile.ZipFile(z) as zf:
                zf.extractall(dest)
            self.assertEqual([], tutti_gli_errori(self.verifica(dest)), nome)
            self.assertEqual(self.verifica(dest)["manifest_sha256"], self.verifica(self.ev)["manifest_sha256"])

    def test_EVD_003_percorsi_contenenti_spazi(self):
        dest = os.path.join(self.t, "cartella con   spazi", "e ancora  spazi", "evidenze portate")
        shutil.copytree(self.ev, dest)
        self.assertEqual([], tutti_gli_errori(self.verifica(dest)))
        # a file whose NAME has spaces, inside the tree and named by the manifest
        extra = os.path.join(dest, "linux", "log", "nota con spazi.txt")
        open(extra, "w").write("nota\n")
        riscrivi_manifest(dest)
        self.assertEqual([], tutti_gli_errori(self.verifica(dest)))
        self.assertIn("linux/log/nota con spazi.txt", jl(os.path.join(dest, "manifest_sha256.json"))["file"])
        g, rapporto = self.valuta(dest)
        self.assertTrue(all(v["valida"] for v in rapporto.values()), {k: v["errori"] for k, v in rapporto.items() if not v["valida"]})

    def test_EVD_004_percorsi_contenenti_caratteri_unicode(self):
        dest = os.path.join(self.t, "perché_è_ünïcode_世界", "évidenze_Ω")
        shutil.copytree(self.ev, dest)
        self.assertEqual([], tutti_gli_errori(self.verifica(dest)))
        extra = os.path.join(dest, "linux", "log", "è_ü_世界.txt")
        open(extra, "w", encoding="utf-8").write("nota unicode\n")
        riscrivi_manifest(dest)
        self.assertEqual([], tutti_gli_errori(self.verifica(dest)))
        self.assertIn("linux/log/è_ü_世界.txt", jl(os.path.join(dest, "manifest_sha256.json"))["file"])
        g, rapporto = self.valuta(dest)
        self.assertTrue(all(v["valida"] for v in rapporto.values()))

    # ---- EVD-005, EVD-006: references that the verifier FOLLOWS must be relative and stay inside
    def test_EVD_005_percorsi_assoluti_come_riferimenti_operativi_sono_rifiutati(self):
        for assoluto in ("/etc/passwd", "C:\\Windows\\system.ini", "C:/Windows/system.ini", "\\\\server\\share\\log.txt", "//server/share/log.txt", "/tmp/qualcosa/log.txt"):
            r = self.record()
            r["percorso_log"] = assoluto
            self.scrivi_record("regression_checks/regression_checks.json", r)
            riscrivi_manifest(self.ev)
            e = tutti_gli_errori(self.verifica())
            self.assertTrue(any("riferimento operativo non ammesso" in x for x in e), (assoluto, e[:3]))
            g, rapporto = self.valuta()
            self.assertFalse(rapporto["regression_checks/regression_checks.json"]["valida"], assoluto)
            self.assertEqual("NO-GO", g["G00"]["autorizzazione"])
            shutil.copyfile(os.path.join(FIXTURE["evidenze"], "regression_checks", "regression_checks.json"), os.path.join(self.ev, "regression_checks", "regression_checks.json"))

    def test_EVD_005_anche_la_cartella_dei_log_e_i_riferimenti_nei_passi_sono_verificati(self):
        r = self.record()
        r["cartella_log"] = "/var/log"
        self.scrivi_record("regression_checks/regression_checks.json", r)
        riscrivi_manifest(self.ev)
        self.assertTrue(any("riferimento operativo non ammesso" in x for x in tutti_gli_errori(self.verifica())))
        r = jl(os.path.join(FIXTURE["evidenze"], "regression_checks", "regression_checks.json"))
        r["passi"][0]["log"][0]["file"] = "/etc/hostname"
        self.scrivi_record("regression_checks/regression_checks.json", r)
        riscrivi_manifest(self.ev)
        self.assertTrue(tutti_gli_errori(self.verifica()))

    def test_EVD_006_path_traversal_rifiutato(self):
        for p in ("../fuori.txt", "linux/../../fuori.txt", "linux/log/../../../fuori.txt", "..", "linux/./log/log.txt", "linux//log/log.txt"):
            self.assertIsNotNone(ep.percorso_non_sicuro(p), p)
        r = self.record()
        r["percorso_log"] = "linux/log/../../../../etc/passwd"
        self.scrivi_record("regression_checks/regression_checks.json", r)
        riscrivi_manifest(self.ev)
        self.assertTrue(any("riferimento operativo non ammesso" in x for x in tutti_gli_errori(self.verifica())))
        g, rapporto = self.valuta()
        self.assertFalse(rapporto["regression_checks/regression_checks.json"]["valida"])

    def test_EVD_006_il_manifest_non_puo_nominare_un_file_fuori_dall_albero(self):
        man = jl(os.path.join(self.ev, "manifest_sha256.json"))
        man["file"]["../fuori.txt"] = "0" * 64
        js(os.path.join(self.ev, "manifest_sha256.json"), man)
        e = tutti_gli_errori(self.verifica())
        self.assertTrue(any("percorso non ammesso nel manifest" in x for x in e), e[:3])

    # ---- EVD-007, EVD-008, EVD-009: missing, altered, mismatching
    def test_EVD_007_log_mancanti_sono_rifiutati(self):
        os.remove(self.un_log())
        e = tutti_gli_errori(self.verifica())
        self.assertTrue(any("mancante" in x for x in e), e[:3])
        g, rapporto = self.valuta()
        self.assertTrue(any(not v["valida"] for v in rapporto.values()))
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])

    def test_EVD_007_log_mancante_anche_dopo_aver_riscritto_il_manifest(self):
        os.remove(self.un_log())
        riscrivi_manifest(self.ev)   # the manifest now agrees, but the RECORDS still name that log with its sha256
        g, rapporto = self.valuta()
        self.assertTrue(any(not v["valida"] for v in rapporto.values()), "i record che puntano al log mancante devono essere non validi")
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])

    def test_EVD_008_log_alterati_sono_rifiutati(self):
        with open(self.un_log(), "a") as f:
            f.write("PASS riga aggiunta a mano\n")
        e = tutti_gli_errori(self.verifica())
        self.assertTrue(any("alterato" in x for x in e), e[:3])
        g, rapporto = self.valuta()
        self.assertTrue(any(not v["valida"] for v in rapporto.values()))
        self.assertNotEqual("GO", g["G00"]["autorizzazione"])

    def test_EVD_008_log_alterato_con_manifest_riscritto_e_rifiutato_dai_sha256_dei_record(self):
        with open(self.un_log(), "a") as f:
            f.write("PASS riga aggiunta a mano\n")
        riscrivi_manifest(self.ev)   # integrity check now passes; the sha256 that every record states for its log no longer does
        e = tutti_gli_errori(self.verifica())
        self.assertTrue(any("sha256" in x for x in e), e[:3])
        g, rapporto = self.valuta()
        self.assertTrue(any(not v["valida"] for v in rapporto.values()))

    def test_EVD_009_hash_non_corrispondenti_sono_rifiutati(self):
        r = self.record("sql_checks/sql_checks.json")
        r["hash_sorgente"] = "f" * 64
        self.scrivi_record("sql_checks/sql_checks.json", r)
        riscrivi_manifest(self.ev)
        e = tutti_gli_errori(self.verifica())
        self.assertTrue(any("hash_sorgente" in x for x in e), e[:3])
        g, rapporto = self.valuta()
        self.assertFalse(rapporto["sql_checks/sql_checks.json"]["valida"])

    def test_EVD_009_l_hash_della_provenienza_non_e_quello_dei_record(self):
        p = jl(os.path.join(self.ev, "provenance.json"))
        p["hash_sorgente"] = "e" * 64
        js(os.path.join(self.ev, "provenance.json"), p)
        riscrivi_manifest(self.ev)
        self.assertTrue(any("hash_sorgente" in x for x in tutti_gli_errori(self.verifica())))

    def test_EVD_009_evidenza_di_un_altro_albero_e_obsoleta_non_valida(self):
        g, rapporto = self.valuta(hash_="d" * 64)   # the tree being evaluated is another one
        self.assertEqual("INVALIDATED", g["G00"]["controlli"]["G00-C03"]["stato"])
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])

    # ---- EVD-010 .. EVD-013: refusals of the structure
    def test_EVD_010_evidenze_di_versioni_precedenti_sono_rifiutate(self):
        e = tutti_gli_errori(self.verifica(versione="0.4.43.2"))
        self.assertTrue(any("evidenze della versione 0.4.43.1" in x for x in e), e[:3])
        r = self.record("sql_checks/sql_checks.json")
        r["versione"] = "0.4.43"
        self.scrivi_record("sql_checks/sql_checks.json", r)
        riscrivi_manifest(self.ev)
        e = tutti_gli_errori(self.verifica())
        self.assertTrue(any("un'altra versione" in x or "versione" in x for x in e), e[:3])
        g, rapporto = self.valuta(versione="0.4.43.2")
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])

    def test_EVD_011_identificativi_duplicati_sono_rifiutati(self):
        idx = jl(os.path.join(self.ev, "index.json"))
        idx["record"][1]["id"] = idx["record"][0]["id"]
        js(os.path.join(self.ev, "index.json"), idx)
        riscrivi_manifest(self.ev)
        e = tutti_gli_errori(self.verifica())
        self.assertTrue(any("identificativo duplicato" in x for x in e), e[:3])
        g, rapporto = self.valuta()
        self.assertTrue("(albero)" in rapporto and not rapporto["(albero)"]["valida"])
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])

    def test_EVD_012_riferimenti_circolari_sono_rifiutati(self):
        self.assertFalse(ep.cicli_nel_grafo({"a": ["b"], "b": []}))
        self.assertTrue(ep.cicli_nel_grafo({"a": ["b"], "b": ["c"], "c": ["a"]}))
        self.assertTrue(ep.cicli_nel_grafo({"a": ["a"]}))
        idx = jl(os.path.join(self.ev, "index.json"))
        a, b = idx["record"][0]["id"], idx["record"][1]["id"]
        idx["record"][0]["dipende_da"] = [b]
        idx["record"][1]["dipende_da"] = [a]
        js(os.path.join(self.ev, "index.json"), idx)
        riscrivi_manifest(self.ev)
        e = tutti_gli_errori(self.verifica())
        self.assertTrue(any("circolare" in x for x in e), e[:3])

    def test_EVD_013_gestione_sicura_dei_link_simbolici(self):
        fuori = os.path.join(self.t, "segreto.txt")
        open(fuori, "w").write("fuori dall'albero\n")
        try:
            os.symlink(fuori, os.path.join(self.ev, "linux", "log", "collegamento.txt"))
        except (OSError, NotImplementedError):
            self.skipTest("collegamenti simbolici non creabili in questo ambiente")
        e = tutti_gli_errori(self.verifica())
        self.assertTrue(any("collegamento simbolico" in x for x in e), e[:3])
        # also after a manifest that names it: the link is still refused, never followed
        riscrivi_manifest_ok = False
        try:
            riscrivi_manifest(self.ev)
        except ValueError:
            riscrivi_manifest_ok = True   # the manifest writer itself refuses a link
        self.assertTrue(riscrivi_manifest_ok or any("collegamento simbolico" in x for x in tutti_gli_errori(self.verifica())))
        # the root as a link
        link = os.path.join(self.t, "radice_link")
        os.symlink(FIXTURE["evidenze"], link)
        e = tutti_gli_errori(self.verifica(link))
        self.assertTrue(any("collegamento simbolico" in x for x in e), e[:3])

    def test_EVD_013_la_raccolta_rifiuta_un_collegamento_nella_cartella_dei_log(self):
        d = baseline(self.t, passi_buoni(), None, tree=FIXTURE["hash"])
        fuori = os.path.join(self.t, "x.txt")
        open(fuori, "w").write("x\n")
        try:
            os.symlink(fuori, os.path.join(d, "collegamento.txt"))
        except (OSError, NotImplementedError):
            self.skipTest("collegamenti simbolici non creabili")
        out = os.path.join(self.t, "raccolta")
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
            r = rc.main(["x", "--baseline", d, "--versione", VERSIONE, "--out", out])
        self.assertEqual(2, r, buf.getvalue())
        self.assertIn("collegamento simbolico", buf.getvalue())

    # ---- R0 REV9: a log with CR LF lines (a Windows runner writing in text mode) is the same log; the declared hash is the one of the file
    def test_REV9_un_log_con_righe_CRLF_si_deriva_come_lo_stesso_log_con_LF(self):
        import derivazione_log as dl
        lf = b"== 10:00:00 passo uno\nRUN_ID x\n   -> PASS (1s)\n"
        self.assertEqual(dl.testo_di_log(lf), dl.testo_di_log(lf.replace(b"\n", b"\r\n")))
        misto = b"== 10:00:00 passo uno\nHost: a\r\n   -> PASS (1s)\n"
        self.assertEqual(misto.decode("utf-8"), dl.testo_di_log(misto), "a log with LF lines is left as it is, a CR inside it included")

    def test_REV9_l_impronta_dichiarata_per_un_log_e_quella_dei_byte_del_file(self):
        import derivazione_log as dl
        d = os.path.join(self.t, "log_rev9")
        os.makedirs(d)
        crlf = b"riga uno\r\nriga due\r\n"
        open(os.path.join(d, "log.txt"), "wb").write(crlf)
        letto = open(os.path.join(d, "log.txt"), encoding="utf-8").read()   # universal newlines: the text has LF
        self.assertEqual(dl.sha256_bytes(crlf), dl.sha256_del_log(d, "log.txt", letto))
        self.assertNotEqual(dl.sha256_bytes(letto.encode("utf-8")), dl.sha256_del_log(d, "log.txt", letto))
        open(os.path.join(d, "rotto.txt"), "wb").write(b"riga \xff\n")
        rotto = open(os.path.join(d, "rotto.txt"), encoding="utf-8", errors="replace").read()
        self.assertNotEqual(dl.sha256_bytes(b"riga \xff\n"), dl.sha256_del_log(d, "rotto.txt", rotto), "a byte that is not UTF-8: the hash stays the one of the text, the manifest will not match")
        self.assertEqual(dl.sha256_bytes(b"solo testo"), dl.sha256_del_log(d, "assente.txt", "solo testo"))

    # ---- EVD-014: Windows. NOT_RUN by nature.
    def test_EVD_014_verifica_windows(self):
        """v0.4.43.3 (C): on a Windows runner this is a REAL test (it is the one that the Windows job of the workflow runs with --solo-windows); anywhere else it is NOT_RUN (a skip), never a PASS, never simulated."""
        if sys.platform != "win32":
            self.skipTest("NOT_RUN: la verifica delle evidenze su Windows richiede una macchina Windows (sys.platform=%s); si esegue nel job qualifica-windows del flusso di lavoro (docs/RAPPORTO_CI.md). Non si simula." % sys.platform)
        problemi = prova_windows(self.ev, self.t)
        self.assertEqual([], problemi)

    def test_controlli_di_windows_collaudati_su_un_albero_vero_senza_dichiararsi_Windows(self):   # (not an EVD_014 test: on Linux EVD-014 is NOT_RUN, only the real run on Windows counts)
        """The helper that runs on Windows is itself tested here, on the tree of this machine: it must find nothing wrong in a good tree, and it must name each of the manipulations below. This is NOT the Windows verification (EVD-014 stays NOT_RUN on Linux)."""
        self.assertEqual([], prova_windows(self.ev, self.t, solo_portabili=True))
        # a log stored with CRLF line ends (what a Windows editor or git autocrlf does) changes the bytes: the manifest must catch it
        lp = self.un_log()
        dati = open(lp, "rb").read()
        open(lp, "wb").write(dati.replace(b"\n", b"\r\n"))
        p = prova_windows(self.ev, self.t, solo_portabili=True)
        self.assertTrue(any("log.txt" in x for x in p), p)
        open(lp, "wb").write(dati)
        self.assertEqual([], prova_windows(self.ev, self.t, solo_portabili=True))
        # a manifest key written with a backslash (a Windows tool) is refused by name
        m = jl(os.path.join(self.ev, "manifest_sha256.json"))
        k = next(iter(m["file"]))
        m["file"][k.replace("/", "\\")] = m["file"].pop(k)
        js(os.path.join(self.ev, "manifest_sha256.json"), m)
        p = prova_windows(self.ev, self.t, solo_portabili=True)
        self.assertTrue(any("\\" in x or "separat" in x for x in p), p)
        # two names that differ only by case collide on NTFS
        ev2 = self.copia(FIXTURE["evidenze"], "evidenze_caso")
        m = jl(os.path.join(ev2, "manifest_sha256.json"))
        k = next(iter(m["file"]))
        m["file"][k.upper() if k.upper() != k else k.lower() + "x"] = m["file"][k]
        m["file"][k.upper() + ".bis"] = m["file"][k]
        m["file"][k.lower() + ".BIS"] = m["file"][k]
        js(os.path.join(ev2, "manifest_sha256.json"), m)
        p = prova_windows(ev2, self.t, solo_portabili=True)
        self.assertTrue(any("maiuscole" in x for x in p), p)

    # ---- H-5 (v0.4.43.3 correction cycle 1): what EVD-014 declares it covers, as small functions with a pure core. NOT EVD_014 tests: they prove the helpers on any system; EVD-014 itself is only the real run on Windows.
    def test_windows_gli_argomenti_di_junction_e_permessi_usano_mklink_icacls_e_i_SID(self):
        self.assertEqual(["cmd", "/c", "mklink", "/J", "C:\\w\\giunzione", "C:\\w\\albero"], argomenti_giunzione("C:\\w\\giunzione", "C:\\w\\albero"))
        nega = argomenti_nega_lettura("C:\\w\\a b\\log.txt")
        self.assertEqual(["icacls", "C:\\w\\a b\\log.txt", "/deny", "*S-1-1-0:(RD)"], nega)
        ripristina = argomenti_ripristina_permessi("C:\\w\\a b\\log.txt")
        self.assertEqual(["icacls", "C:\\w\\a b\\log.txt", "/remove:d", "*S-1-1-0"], ripristina)
        for argv in (nega, ripristina):
            for nome in ("Everyone", "Tutti", "Jeder", "Tout le monde"):
                self.assertNotIn(nome, " ".join(argv), "mai i nomi localizzati: solo il SID")
        self.assertTrue(all(isinstance(x, str) for x in nega + ripristina))

    def test_windows_collisioni_e_percorsi_relativi_con_le_regole_di_ntpath(self):
        self.assertEqual([["Linux/Log.txt", "linux/log.txt"]], collisioni_ntfs(["linux/log.txt", "Linux/Log.txt", "linux/altro.txt"]))
        self.assertEqual([["a/../B.txt", "b.txt"]], collisioni_ntfs(["a/../B.txt", "b.txt", "c.txt"]), "un segmento «..» porta allo stesso file")
        self.assertEqual([], collisioni_ntfs(["linux/a.txt", "linux/b.txt"]))
        self.assertEqual("linux\\log.txt", chiave_ntfs("Linux/./LOG.txt"))
        self.assertEqual([], problemi_percorsi_relativi(["linux/log/log.txt", "index.json", "a b/c.txt"]))
        for cattivo in ("C:/x", "C:x", "/etc/passwd", "\\\\server\\share\\x", "../fuori.txt", "a/../../fuori.txt", "..\\fuori"):
            self.assertTrue(problemi_percorsi_relativi([cattivo]), cattivo)
        self.assertEqual("..\\estratta windows", relativo_da("C:\\w\\fratello", "C:\\w\\estratta windows"))
        self.assertEqual("estratta windows", relativo_da("C:\\w", "C:\\w\\estratta windows"))

    def test_windows_il_verificatore_severo_si_legge_dall_uscita_0_o_2(self):
        self.assertEqual([], problemi_verificatore_severo(0, ""))
        self.assertEqual([], problemi_verificatore_severo(2, "G00: NO-GO"))
        for rc_ in (1, 3, 4, 5, 64):
            self.assertTrue(problemi_verificatore_severo(rc_, "x"), rc_)
        self.assertTrue(problemi_verificatore_severo(2, "Traceback (most recent call last):"))

    def test_windows_percorsi_relativi_e_verificatore_severo_girano_davvero_su_un_albero_estratto(self):
        """The two pieces that need no Windows run for real here, on the tree extracted from a zip: the portable check with relative paths (from the parent and from a sibling folder) and the strict verifier."""
        self.assertEqual([], prova_windows(self.ev, self.t, solo_portabili=True))   # (includes both)
        estr = os.path.join(self.t, "estratta windows")
        self.assertTrue(os.path.isdir(estr))
        self.assertEqual([], prova_percorsi_relativi(estr))
        self.assertEqual([], prova_verificatore_severo(estr))
        # a tree that is not valid is NOT hidden: the strict verifier gives 4 on it
        with open(os.path.join(estr, "linux", "log", "log.txt"), "ab") as f:
            f.write(b"manomesso\n")
        p = prova_verificatore_severo(estr)
        self.assertTrue(p and "uscita 4" in p[0], p)

    def test_windows_una_giunzione_e_rifiutata_dal_controllo_portabile(self):
        """The refusal is exercised on any system by making os.path.isjunction say True for one path (a junction cannot be made here): on Windows the same code path is run for real by prova_giunzione."""
        orig = getattr(os.path, "isjunction", None)
        bersaglio = os.path.join(self.ev, "linux")
        os.path.isjunction = lambda p: os.path.normpath(p) == os.path.normpath(bersaglio)
        try:
            e = self.verifica()["errori"]
            self.assertTrue(any("giunzione" in x and "linux" in x for x in e), e[:3])
            os.path.isjunction = lambda p: os.path.normpath(p) == os.path.normpath(self.ev)
            e = self.verifica()["errori"]
            self.assertTrue(any("la cartella delle evidenze e' un collegamento simbolico o una giunzione" in x for x in e), e[:3])
        finally:
            if orig is None:
                del os.path.isjunction
            else:
                os.path.isjunction = orig
        self.assertEqual([], tutti_gli_errori(self.verifica()))

    def test_windows_un_file_illeggibile_e_un_errore_dell_albero_non_un_crash(self):
        """The reading error is simulated (no permission model is needed): the verifier names the file, it does not raise. On Windows prova_permessi_ntfs makes the error with `icacls /deny`."""
        rel = "linux/log/log.txt"
        bersaglio = os.path.join(self.ev, *rel.split("/"))
        vera = ep.sha256_file

        def finta(p):
            if os.path.normpath(p) == os.path.normpath(bersaglio):
                raise PermissionError(13, "Permission denied", p)
            return vera(p)
        ep.sha256_file = finta
        try:
            r = self.verifica()
        finally:
            ep.sha256_file = vera
        self.assertTrue(any(rel in e and "non si legge" in e for e in r["errori"]), r["errori"][:3])
        self.assertIn(rel, r["per_file"])
        self.assertEqual([], tutti_gli_errori(self.verifica()))

    def test_windows_su_Linux_le_parti_che_servono_Windows_non_si_eseguono_e_non_diventano_PASS(self):
        if sys.platform == "win32":
            self.skipTest("su Windows queste parti girano per davvero")
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "test_evidenze_v04432.py"), "--solo-windows"], capture_output=True, text=True, timeout=120)
        self.assertEqual(2, r.returncode, r.stdout + r.stderr)
        self.assertIn("EVD-014 NOT_RUN", r.stdout)
        self.assertNotIn("PASS", r.stdout)
        with open(os.path.join(AQUI, "test_evidenze_v04432.py"), encoding="utf-8") as fh:
            sorgente = fh.read()
        for parte in ("prova_giunzione(radice, lavoro)", "prova_permessi_ntfs(radice, lavoro)"):
            self.assertIn(parte, sorgente.split("    if solo_portabili or sys.platform != \"win32\":")[1], "%s sta dopo l'uscita anticipata: gira solo su Windows" % parte)

    def test_windows_cio_che_i_dati_dichiarano_per_EVD_014_e_cio_che_la_prova_copre(self):
        dich = [d for d in json.load(open(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json"), encoding="utf-8"))["non_applicabilita"] if d.get("check_id") == "EVD-014"][0]["motivo"]
        coperto = {"percorsi": "problemi_percorsi_relativi", "separatori": "usa il separatore", "junction": "argomenti_giunzione", "permessi NTFS": "argomenti_nega_lettura", "relativ": "prova_percorsi_relativi",
                   "maiuscole": "collisioni_ntfs", "estrazione": "zipfile.ZipFile", "hash": "manifest_sha256", "verificatore severo": "prova_verificatore_severo"}
        with open(os.path.join(AQUI, "test_evidenze_v04432.py"), encoding="utf-8") as fh:
            sorgente = fh.read()
        for parola, cosa in coperto.items():
            self.assertIn(cosa, sorgente, parola)
        for parola in ("junction", "permessi NTFS", "estrazione", "verificatore severo"):
            self.assertIn(parola, dich, "i dati dichiarano %s: e' coperto da una funzione" % parola)

    def test_SEC_015_la_manipolazione_dei_manifest_e_rilevata_dagli_strumenti(self):
        """SEC-015 (manipulation of manifests): the three manifests of the toolchain each refuse a manipulation: the evidence manifest (manifest_sha256.json), the source manifest (manifest_sorgente.py / hash of the tree) and the package manifest (verifica_pacchetto.py)."""
        # 1) evidence tree: a changed byte; a changed manifest hash; an extra file the manifest does not name; a file removed
        lp = self.un_log()
        dati = open(lp, "rb").read()
        open(lp, "wb").write(dati + b"x")
        self.assertTrue(tutti_gli_errori(self.verifica()), "un byte cambiato in un log")
        open(lp, "wb").write(dati)
        self.assertEqual([], tutti_gli_errori(self.verifica()))
        mp = os.path.join(self.ev, "manifest_sha256.json")
        m = jl(mp)
        k = next(iter(m["file"]))
        m["file"][k] = "0" * 64
        js(mp, m)
        self.assertTrue(tutti_gli_errori(self.verifica()), "un'impronta cambiata nel manifest")
        ev2 = self.copia(FIXTURE["evidenze"], "evidenze_extra")
        open(os.path.join(ev2, "linux", "log", "extra.txt"), "w").write("non nel manifest\n")
        self.assertTrue(tutti_gli_errori(self.verifica(ev2)), "un file in piu' che il manifest non cita")
        ev3 = self.copia(FIXTURE["evidenze"], "evidenze_meno")
        os.remove(os.path.join(ev3, *k.split("/")))
        self.assertTrue(tutti_gli_errori(self.verifica(ev3)), "un file citato e tolto")
        # 2) source tree: the evaluation hash follows the content, not the manifest file that a program writes
        alb = os.path.join(self.t, "sorgenti_copia")
        shutil.copytree(FIXTURE["albero"], alb)
        h0 = vr.hash_da_albero(alb)
        self.assertEqual(FIXTURE["hash"], h0)
        open(os.path.join(alb, "a.txt"), "a").write("riga in piu'\n")
        self.assertNotEqual(h0, vr.hash_da_albero(alb), "un sorgente cambiato cambia l'impronta")
        # 3) package: a member changed after the manifest was written is refused
        z = os.path.join(self.t, "p.zip")
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_pacchetto.py"), "--crea", FIXTURE["albero"], z], capture_output=True, text=True, timeout=120)
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_pacchetto.py"), z, "--versione", VERSIONE], capture_output=True, text=True, timeout=120)
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        z2 = os.path.join(self.t, "p_manomesso.zip")
        with zipfile.ZipFile(z) as zi, zipfile.ZipFile(z2, "w", zipfile.ZIP_DEFLATED) as zo:
            for it in zi.infolist():
                b = zi.read(it.filename)
                if it.filename.endswith("a.txt"):
                    b = b + b"manomesso\n"
                zo.writestr(it.filename, b)
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_pacchetto.py"), z2, "--versione", VERSIONE], capture_output=True, text=True, timeout=120)
        self.assertNotEqual(0, r.returncode, r.stdout + r.stderr)

    # ---- EVD-015: Linux
    def test_EVD_015_verifica_linux(self):
        if not sys.platform.startswith("linux"):
            self.skipTest("NOT_RUN: questa prova gira su Linux; piattaforma attuale %s" % sys.platform)
        r = self.verifica()
        self.assertEqual([], tutti_gli_errori(r))
        self.assertTrue(r["record"])
        g, rapporto = self.valuta()
        self.assertTrue(all(v["valida"] for v in rapporto.values()))
        # the platform the evidence PROVES is what its own log shows
        ev = self.record("linux/build_linux.json")
        self.assertEqual("linux", ev["ambiente"]["piattaforma"])
        self.assertTrue(ev["ambiente"]["sistema_operativo"].startswith("Linux"))

    # ---- EVD-016, EVD-017, EVD-018: offline, independent
    def test_EVD_016_verifica_offline(self):
        codice = ("import socket, sys\n"
                  "def vieta(*a, **k): raise RuntimeError('rete vietata')\n"
                  "socket.socket = vieta; socket.create_connection = vieta; socket.getaddrinfo = vieta\n"
                  "sys.path.insert(0, %r)\nimport evidenze_portabili as ep\nr = ep.verifica_albero(%r, %r)\n"
                  "print(len(r['errori']) + sum(len(v) for v in r['per_file'].values()), len(r['record']))\n" % (AQUI, self.ev, VERSIONE))
        r = subprocess.run([sys.executable, "-B", "-I", "-c", codice], capture_output=True, text=True, timeout=60)
        self.assertEqual(0, r.returncode, r.stderr)
        self.assertTrue(r.stdout.startswith("0 "), r.stdout)

    def test_EVD_016_i_moduli_di_verifica_non_importano_nessun_modulo_di_rete(self):
        vietati = {"socket", "urllib", "http", "requests", "ftplib", "smtplib", "ssl", "asyncio", "xmlrpc", "websockets", "aiohttp", "urllib3", "telnetlib"}
        for nome in ("evidenze_portabili.py", "verifica_roadmap.py", "raccogli_evidenze.py", "derivazione_log.py", "analisi_roadmap.py", "verifica_pacchetto.py"):
            albero = ast.parse(open(os.path.join(AQUI, nome), encoding="utf-8").read())
            trovati = set()
            for n in ast.walk(albero):
                if isinstance(n, ast.Import):
                    trovati.update(a.name.split(".")[0] for a in n.names)
                elif isinstance(n, ast.ImportFrom) and n.module:
                    trovati.add(n.module.split(".")[0])
            self.assertEqual(set(), trovati & vietati, nome)

    def test_EVD_017_verifica_senza_accesso_all_ambiente_originario(self):
        # the tree travels to a clean folder; the original folders are deleted; the verifier runs with an EMPTY environment, from an empty working folder, isolated (-I)
        pulita = os.path.join(self.t, "ambiente pulito", "evidenze")
        shutil.copytree(self.ev, pulita)
        shutil.rmtree(self.ev)
        lavoro = os.path.join(self.t, "lavoro_vuoto")
        os.makedirs(lavoro)
        env = {"PATH": os.environ.get("PATH", "/usr/bin:/bin"), "LANG": "C.UTF-8"}
        cmd = [sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_roadmap.py"), "--roadmap", os.path.join(AQUI, "roadmap", "roadmap.json"), "--skip-classificati", os.path.join(AQUI, vr.FILE_SKIP),
               "--albero", FIXTURE["albero"], "--evidenze", pulita, "--radice", os.path.join(self.t, "radice"), "--versione", VERSIONE, "--no-scrivi", "--json"]
        r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", cwd=lavoro, env=env, timeout=120)   # R0 REV11 · UTF-8, as the verifier writes it on every system
        self.assertIn(r.returncode, (0, 2), r.stderr[-500:])   # 0 or NO-GO (G00 is not closed here): never 4 (invalid evidence) and never a crash
        st = json.loads(r.stdout)
        self.assertTrue(st["evidenze_portabili"])
        self.assertEqual([], [n for n, v in st["evidenze"].items() if not v["valida"]])
        self.assertEqual(FIXTURE["hash"], st["hash_sorgente_valutato"])

    def test_EVD_018_verifica_indipendente_del_pacchetto_finale(self):
        # the package is verified (CRC, manifest, hash) by the collector itself and by a SEPARATE command on the zip; a tampered package is FAIL
        a = os.path.join(self.t, "alb_pacchetto")
        shutil.copytree(FIXTURE["albero"], a)
        z = os.path.join(self.t, "SwissFM_Geo_v%s_SORGENTI.zip" % VERSIONE)
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_pacchetto.py"), "--crea", a, z], capture_output=True, text=True)
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_pacchetto.py"), z, "--versione", VERSIONE], capture_output=True, text=True)
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        self.assertIn(FIXTURE["hash"], r.stdout)   # the package gives the SAME source hash as the folder it was made from
        d = baseline(self.t, passi_buoni(), None, tree=FIXTURE["hash"])
        out = os.path.join(self.t, "raccolta_pk")
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
            codice = rc.main(["x", "--baseline", d, "--versione", VERSIONE, "--out", out, "--pacchetto", z])
        self.assertEqual(0, codice, buf.getvalue())
        pk = jl(os.path.join(out, "roadmap", "pacchetto.json"))
        self.assertEqual("EXECUTED", pk["execution_status"])
        self.assertEqual("TEST_PASS", pk["test_status"])
        self.assertEqual(FIXTURE["hash"], pk["hash_sorgente"])
        # tampered package: a byte of a file changes
        rotto = os.path.join(self.t, "rotto.zip")
        with zipfile.ZipFile(z) as zin, zipfile.ZipFile(rotto, "w", zipfile.ZIP_DEFLATED) as zout:
            for it in zin.infolist():
                dati = zin.read(it.filename)
                if it.filename.endswith("a.txt"):
                    dati += b"alterato\n"
                zout.writestr(it, dati)
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_pacchetto.py"), rotto, "--versione", VERSIONE], capture_output=True, text=True)
        self.assertNotEqual(0, r.returncode)

    # ---- EVD-019, EVD-020
    def test_EVD_019_evidenze_incomplete_non_sono_approvate(self):
        # a record missing from the tree: the manifest and the index still name it
        os.remove(os.path.join(self.ev, "sql_checks", "sql_checks.json"))
        g, rapporto = self.valuta()
        self.assertTrue(any(not v["valida"] for v in rapporto.values()))
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])
        # even a COMPLETE and valid tree does not close G00 here: Windows was never run, the critical skips stand, the stress and API records are NOT_RUN
        shutil.rmtree(self.ev)
        self.ev = self.copia(FIXTURE["evidenze"], "evidence")
        g, rapporto = self.valuta()
        self.assertTrue(all(v["valida"] for v in rapporto.values()))
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])
        self.assertEqual("NOT_RUN", g["G00"]["controlli"]["G00-C02"]["per_piattaforma"].get("windows"))
        self.assertTrue(g["G00"]["motivi"])

    def test_EVD_019_un_passo_non_eseguito_resta_NOT_RUN_nel_record(self):
        r = self.record("windows/build_windows.json")
        self.assertEqual("NOT_RUN", r["execution_status"])
        self.assertEqual("NOT_EVALUATED", r["test_status"])
        self.assertNotEqual("REQUIREMENT_PASS", r["requirement_status"])
        self.assertIsNone(r["hash_log"])
        self.assertTrue(r["motivi_null"]["hash_log"])   # a null always has its reason

    def test_EVD_020_distinzione_tra_integrita_e_autenticita(self):
        p = jl(os.path.join(self.ev, "provenance.json"))
        self.assertIn("INTEGRITA'", p["limite_autenticita"])
        self.assertIn("AUTENTICITA'", p["limite_autenticita"])
        man = jl(os.path.join(self.ev, "manifest_sha256.json"))
        self.assertIn("INTEGRITA'", man["nota"])
        self.assertIn("NON dimostra l'autenticita'", man["nota"])
        # integrity IS detected: one changed byte
        with open(self.un_log(), "ab") as f:
            f.write(b"x")
        self.assertTrue(tutti_gli_errori(self.verifica()))
        # authenticity is NOT proven: whoever can write the whole tree can re-label it consistently (a new session id everywhere, a new manifest): the check passes. The limit is stated, not hidden.
        shutil.rmtree(self.ev)
        self.ev = self.copia(FIXTURE["evidenze"], "evidence")
        nuova = "sessione_riscritta_da_chi_scrive_tutto"
        for rel in ("provenance.json", "index.json"):
            o = jl(os.path.join(self.ev, rel))
            o["id_sessione"] = nuova
            js(os.path.join(self.ev, rel), o)
        for rel in jl(os.path.join(self.ev, "index.json"))["record"]:
            o = self.record(rel["file"])
            o["id_sessione"] = nuova
            self.scrivi_record(rel["file"], o)
        riscrivi_manifest(self.ev)
        self.assertEqual([], tutti_gli_errori(self.verifica()))
        # and the documentation says it
        doc = os.path.join(os.path.dirname(AQUI), "docs", "RAPPORTO_EVIDENZE.md")
        if os.path.isfile(doc):
            t = open(doc, encoding="utf-8").read()
            self.assertIn("integrita'", t.lower())
            self.assertIn("autenticita'", t.lower())


MARCATORE = 'REQUISITO_NON_SODDISFATTO REG-007 RR-01 {"confermati": 10300, "persistiti": 0, "non_persistiti": 10300}'
FIXTURE_NC = {}


class TestRegressioniDelleEvidenze(Base):
    """REG-020 ... REG-025 of the specification (phase K), proved by this PURE suite and printed with those ids. They are not the scenarios of the old suite (test_regressioni_v04431 prints REG431-nnn)."""

    def test_REG_020_verifica_da_una_seconda_macchina(self):
        # the tree is copied to a folder with spaces and non-ASCII letters, as another machine would receive it: it verifies there, with the same hash and the same gate
        nuova = os.path.join(self.t, "seconda macchina \u00e8", "evidenze copia")
        shutil.copytree(self.ev, nuova)
        self.assertEqual([], tutti_gli_errori(self.verifica(nuova)))
        g1, _r1 = self.valuta()
        g2, _r2 = self.valuta(nuova)
        self.assertEqual(g1["G00"]["autorizzazione"], g2["G00"]["autorizzazione"])
        self.assertEqual(g1["G00"]["controlli"].keys(), g2["G00"]["controlli"].keys())
        self.assertEqual(jl(os.path.join(self.ev, "manifest_sha256.json")), jl(os.path.join(nuova, "manifest_sha256.json")))

    def test_REG_021_evidenze_alterate(self):
        with open(self.un_log(), "a") as f:
            f.write("PASS riga aggiunta a mano\n")
        riscrivi_manifest(self.ev)   # the manifest is made consistent: the sha256 of every record for its log still refuses it
        self.assertTrue(any("sha256" in x for x in tutti_gli_errori(self.verifica())))
        g, rapporto = self.valuta()
        self.assertTrue(any(not v["valida"] for v in rapporto.values()))
        self.assertNotEqual("GO", g["G00"]["autorizzazione"])

    def test_REG_022_evidenze_mancanti(self):
        os.remove(os.path.join(self.ev, "regression_checks", "regression_checks.json"))
        self.assertTrue(tutti_gli_errori(self.verifica()))
        g, rapporto = self.valuta()
        self.assertTrue(any(not v["valida"] for v in rapporto.values()))
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])

    def test_REG_023_build_windows_assente(self):
        g, _r = self.valuta()
        self.assertEqual("NOT_RUN", g["G00"]["controlli"]["G00-C02"]["per_piattaforma"].get("windows"))
        self.assertEqual("NOT_RUN", g["G00"]["controlli"]["G00-C02"]["stato"])
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])
        self.assertNotEqual("REQUIREMENT_PASS", self.record("windows/build_windows.json")["requirement_status"])

    def test_REG_024_test_critico_saltato(self):
        g, _r = self.valuta()
        c = g["G00"]["controlli"]["G00-C04"]
        self.assertEqual("SKIP", c["stato"])
        self.assertFalse(c["soddisfatto"])
        self.assertIn("skip critici", " ".join(c["note"]))
        self.assertEqual("NO-GO", g["G00"]["autorizzazione"])

    def test_REG_025_pacchetto_sorgente_modificato(self):
        a = os.path.join(self.t, "alb_mod")
        shutil.copytree(FIXTURE["albero"], a)
        z = os.path.join(self.t, "ok.zip")
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_pacchetto.py"), "--crea", a, z], capture_output=True, text=True)
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        mod = os.path.join(self.t, "modificato.zip")
        with zipfile.ZipFile(z) as zin, zipfile.ZipFile(mod, "w", zipfile.ZIP_DEFLATED) as zout:
            for it in zin.infolist():
                dati = zin.read(it.filename)
                if it.filename.endswith("a.txt"):
                    dati += b"modificato dopo il manifest\n"
                zout.writestr(it, dati)
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_pacchetto.py"), mod, "--versione", VERSIONE], capture_output=True, text=True)
        self.assertEqual(1, r.returncode, r.stdout + r.stderr)
        self.assertNotIn(FIXTURE["hash"], r.stdout)


def _fixture_con_marcatore():
    """A tree whose regression log carries the marker of a requirement that is NOT met (the way tools/test_regressioni prints it): built once, lazily."""
    if FIXTURE_NC:
        return FIXTURE_NC["evidenze"]
    passi = []
    for n, st, corpo in passi_buoni():
        if n == "Python test_regressioni_v04432":   # correction cycle 1 (G-8): REG-007 is proved, and its defect marker counts, ONLY from the suite registered for it
            corpo = list(corpo) + [MARCATORE]
        passi.append((n, st, corpo))
    os.makedirs(os.path.join(_BASE, "nc"))
    d = baseline(os.path.join(_BASE, "nc"), passi, None, tree=FIXTURE["hash"])
    out = os.path.join(_BASE, "evidenze_nc")
    buf = io.StringIO()
    with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
        r = rc.main(["x", "--baseline", d, "--versione", VERSIONE, "--out", out, "--sessione", "sessione_nc_0001"])
    FIXTURE_NC.update(evidenze=out, esito=r, testo=buf.getvalue())
    return out


class TestRequisitiNelleEvidenze(Base):
    def setUp(self):
        self.t = tempfile.mkdtemp(prefix="evd_test_")
        self.ev = self.copia(_fixture_con_marcatore(), "evidence")

    def test_il_marcatore_del_log_diventa_REQUIREMENT_FAIL_nel_record_e_blocca_il_gate_competente(self):
        self.assertEqual(0, FIXTURE_NC["esito"], FIXTURE_NC["testo"])
        r = self.record("regression_checks/supplementari_regression_checks.json")
        c = next(x for x in r["controlli"] if x["id"] == "REG-007")
        self.assertEqual(("EXECUTED", "TEST_PASS", "REQUIREMENT_FAIL"), (c["execution_status"], c["test_status"], c["requirement_status"]))
        self.assertEqual(("RR-01", "G02", "CRITICAL"), (c["risk_id"], c["target_gate"], c["severity"]))
        self.assertFalse(c["risolto"])
        g, rapporto = self.valuta()
        self.assertTrue(all(v["valida"] for v in rapporto.values()), {k: v["errori"] for k, v in rapporto.items() if not v["valida"]})
        self.assertEqual("FAIL", g["G02"]["esito_tecnico"])
        self.assertIn("REG-007", [x["id"] for x in g["G02"]["requisiti"]["non_conformi"]])
        self.assertEqual("NO-GO", g["G02"]["autorizzazione"])

    def test_un_difetto_noto_non_si_omette_dal_record(self):
        rel = "regression_checks/regression_checks.json"
        r = self.record(rel)
        self.assertTrue(r.get("diagnostici"), "il record deve dichiarare il difetto che il suo log documenta")
        r.pop("diagnostici")
        self.scrivi_record(rel, r)
        riscrivi_manifest(self.ev)
        g, rapporto = self.valuta()
        self.assertFalse(rapporto[rel]["valida"])
        self.assertTrue(any("diagnostico non dichiarato" in x for x in rapporto[rel]["errori"]), rapporto[rel]["errori"][:3])

    def test_il_requisito_non_si_dichiara_conforme_se_i_log_dicono_il_contrario(self):
        rel = "regression_checks/supplementari_regression_checks.json"
        r = self.record(rel)
        c = next(x for x in r["controlli"] if x["id"] == "REG-007")
        c["requirement_status"] = "REQUIREMENT_PASS"
        for k in ("risk_id", "target_gate", "severity", "observations", "risolto"):
            c.pop(k, None)
        self.scrivi_record(rel, r)
        riscrivi_manifest(self.ev)
        g, rapporto = self.valuta()
        self.assertFalse(rapporto[rel]["valida"])
        self.assertTrue(any("requirement_status dichiarato REQUIREMENT_PASS" in x for x in rapporto[rel]["errori"]), rapporto[rel]["errori"][:3])

    def test_un_requisito_dichiarato_risolto_nell_evidenza_e_rifiutato(self):
        rel = "regression_checks/supplementari_regression_checks.json"
        r = self.record(rel)
        next(x for x in r["controlli"] if x["id"] == "REG-007")["risolto"] = True
        self.scrivi_record(rel, r)
        riscrivi_manifest(self.ev)
        self.assertTrue(any("non si dichiara risolto" in x for x in tutti_gli_errori(self.verifica())))


# ---------------------------------------------------------------------------------------------------------------------------------------------- v0.4.43.2 correction cycle 2 (H-1)
_GO = {}


def _albero_go():
    """A tree of a baseline with NO skipped test (the 21 skips of the real run are not in it), kept once and copied by the tests that need a G00 that CAN reach GO once the evidence that only another machine gives is added."""
    if not _GO:
        sub = os.path.join(_BASE, "base_go")
        os.makedirs(sub)
        d = baseline(sub, passi_buoni(0), None, tree=FIXTURE["hash"], versione=VERSIONE)
        out = os.path.join(_BASE, "evidenze_go")
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
            r = rc.main(["x", "--baseline", d, "--versione", VERSIONE, "--out", out, "--sessione", "sessione_di_prova_0002"])
        assert r == 0, buf.getvalue()
        _GO["dir"] = out
    return _GO["dir"]


def completa_costruita(evid):
    """Evidence the Linux run cannot give is added BY HAND here (Windows build, package, DB-019 on NTFS): the same construction as the QA probe s10. What it adds is never a real log: it only lets G00 reach GO, so that a missing element is the ONLY reason for a NO-GO."""
    e = copy.deepcopy(evid)
    for x in e:
        if x["file"] in ("roadmap/pacchetto.json", "windows/build_windows.json"):
            x["risultato"] = x["derivato"] = "PASS"
            x["piattaforma_provata"] = True
            x["hash_sorgente"] = FIXTURE["hash"]
            for c in x["controlli"]:
                c["dichiarato"] = c["derivato"] = "PASS"
                c["dimensioni"] = {"execution_status": "EXECUTED", "test_status": "TEST_PASS", "requirement_status": "REQUIREMENT_PASS"}
        for c in x["controlli"]:
            d_ = c.get("dimensioni") or {}
            if d_.get("requirement_status") == "REQUIREMENT_UNKNOWN" and d_.get("limitazione"):   # the real GitHub run and the second machine: stood for here, by hand
                c["dimensioni"] = {"execution_status": "EXECUTED", "test_status": "TEST_PASS", "requirement_status": "REQUIREMENT_PASS"}
            if c["id"] == "DB-019":
                c["dichiarato"] = c["derivato"] = "PASS"
                c["piattaforma"] = "windows"
                c["dimensioni"] = {"execution_status": "EXECUTED", "test_status": "TEST_PASS", "requirement_status": "REQUIREMENT_PASS"}
    return e


def togli_record_riscrivendo(radice, rel):
    """What an attacker who can write the tree does: the record file is removed and the index and the manifest are rewritten so that they agree (probe s11)."""
    ip = os.path.join(radice, "index.json")
    idx = jl(ip)
    idx["record"] = [r for r in idx["record"] if r["file"] != rel]
    js(ip, idx)
    os.remove(os.path.join(radice, *rel.split("/")))
    riscrivi_manifest(radice)


RECORD_ATTESI = json.load(open(os.path.join(AQUI, "roadmap", "supplementari_v04433.json"), encoding="utf-8"))["record_attesi"]


class TestH1UnioneEObblighi(unittest.TestCase):
    def setUp(self):
        self.t = tempfile.mkdtemp(prefix="evd_h1_")

    def tearDown(self):
        shutil.rmtree(self.t, ignore_errors=True)

    def albero(self):
        d = os.path.join(self.t, "evidence")
        shutil.copytree(_albero_go(), d, symlinks=True)
        return d

    def g00(self, radice, forza=True):
        ctx = vr.Contesto(RM, vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP)), True, None, *ep.carica_diagnostici(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json")), True)
        evid, rapporto = vr.carica_evidenze_portabili(radice, IDS, ctx, VERSIONE)
        if forza:
            evid = completa_costruita(evid)
        return vr.valuta(RM, evid, rapporto, FIXTURE["hash"], VERSIONE, None, {}, True, True, IDS)["G00"], rapporto

    def test_H1_la_costruzione_arriva_a_GO_con_l_albero_intero(self):
        g, rap = self.g00(self.albero())
        self.assertEqual("GO", g["autorizzazione"], g["motivi"][:6])
        self.assertEqual([], [n for n, v in rap.items() if not v["valida"]])

    def test_H1_i_record_attesi_dei_dati_sono_quelli_che_il_collettore_scrive_davvero(self):
        idx = jl(os.path.join(_albero_go(), "index.json"))
        self.assertEqual(sorted(r["file"] for r in idx["record"]), sorted(a["file"] for a in RECORD_ATTESI))
        self.assertEqual("linux/log/esiti.tsv", json.load(open(os.path.join(AQUI, "roadmap", "supplementari_v04433.json"), encoding="utf-8"))["esiti_baseline"])
        self.assertTrue(os.path.isfile(os.path.join(_albero_go(), "linux", "log", "esiti.tsv")))

    def test_H1_togliendo_ogni_record_atteso_in_turno_l_albero_e_incompleto_e_G00_e_NO_GO(self):
        for a in RECORD_ATTESI:
            with self.subTest(record=a["file"]):
                shutil.rmtree(os.path.join(self.t, "evidence"), ignore_errors=True)
                d = self.albero()
                togli_record_riscrivendo(d, a["file"])
                self.assertTrue(any("albero incompleto" in e and a["file"] in e for e in ep.verifica_albero(d, VERSIONE)["errori"]), "l'albero senza %s non e' dichiarato incompleto" % a["file"])
                g, rap = self.g00(d)
                self.assertEqual("NO-GO", g["autorizzazione"], a["file"])
                self.assertTrue(rap[a["file"]].get("mancante"))
                self.assertIn("evidenza mancante", rap[a["file"]]["errori"][0])
                for cid in a["criteri"]:   # every criterion the record served is NOT_RUN, never «not required»
                    self.assertEqual("NOT_RUN", g["controlli"][cid]["stato"], (a["file"], cid))
                    self.assertTrue(any("evidenza mancante" in n for n in g["controlli"][cid]["note"]), (a["file"], cid, g["controlli"][cid]["note"]))

    def test_H1_sonda_s11_senza_il_record_dei_browser_con_indice_e_manifest_riscritti_e_NO_GO(self):
        d = self.albero()
        togli_record_riscrivendo(d, "browser_checks/browser_checks.json")
        g, rap = self.g00(d)
        self.assertEqual("NO-GO", g["autorizzazione"])
        self.assertEqual("NOT_RUN", g["controlli"]["G00-C07"]["stato"])
        self.assertTrue(any("browser_checks/browser_checks.json" in m for m in g["motivi"]) or any("G00-C07" in m for m in g["motivi"]), g["motivi"])

    def test_H1_sonda_s10_senza_il_record_dello_stress_con_indice_e_manifest_riscritti_e_NO_GO(self):
        d = self.albero()
        togli_record_riscrivendo(d, "stress_tests/stress_tests.json")
        g, rap = self.g00(d)
        self.assertEqual("NO-GO", g["autorizzazione"])
        self.assertTrue(any("stress_tests.json" in m for m in g["motivi"]), g["motivi"][:4])

    def test_H1_senza_esiti_tsv_l_albero_e_incompleto_e_G00_e_NO_GO(self):
        d = self.albero()
        os.remove(os.path.join(d, "linux", "log", "esiti.tsv"))
        riscrivi_manifest(d)
        self.assertTrue(any("esiti.tsv" in e and "incompleto" in e for e in ep.verifica_albero(d, VERSIONE)["errori"]))
        g, _ = self.g00(d)
        self.assertEqual("NO-GO", g["autorizzazione"])

    def test_H1_esiti_tsv_e_nel_manifest_con_il_suo_sha256_e_alterarlo_si_vede(self):
        d = self.albero()
        man = jl(os.path.join(d, "manifest_sha256.json"))
        self.assertEqual(ep.sha256_file(os.path.join(d, "linux", "log", "esiti.tsv")), man["file"]["linux/log/esiti.tsv"])
        with open(os.path.join(d, "linux", "log", "esiti.tsv"), "a") as f:
            f.write("passo inventato\t0\n")
        self.assertTrue(any("esiti.tsv" in e for e in tutti_gli_errori(ep.verifica_albero(d, VERSIONE))))

    def test_H1_ogni_passo_obbligatorio_del_registro_deve_stare_in_esiti_tsv_altrimenti_il_controllo_e_NOT_RUN(self):
        reg = RM["registro_passi"]
        obbl = sorted({rx for v in reg if v.get("piattaforma", "linux") == "linux" for rx in v["obbligatori"] if rx != "verifica_pacchetto"})
        for rx in obbl:
            with self.subTest(passo=rx):
                shutil.rmtree(os.path.join(self.t, "evidence"), ignore_errors=True)
                d = self.albero()
                ep_ = os.path.join(d, "linux", "log", "esiti.tsv")
                righe = open(ep_, encoding="utf-8").read().split("\n")
                nuove = [r for r in righe if not (r and re.fullmatch(rx, r.rpartition("\t")[0]))]
                self.assertLess(len(nuove), len(righe), rx)
                open(ep_, "w", encoding="utf-8").write("\n".join(nuove))
                riscrivi_manifest(d)   # the attacker rewrites the manifest too
                g, rap = self.g00(d)
                self.assertEqual("NO-GO", g["autorizzazione"], rx)

    def test_H1_gli_obblighi_si_valutano_sull_unione_dei_record_di_un_criterio(self):
        # without any record that cites the Browser steps, the Browser entry of G00-C07 still applies (the old rule applied an entry only to a record that cited one of its steps)
        citati = ["Python test_base_v0443", "Python test_cybersecurity_v04432"]
        vecchio = dl.passi_mancanti(RM["registro_passi"], "G00-C07", citati, "linux")
        nuovo = dl.passi_mancanti(RM["registro_passi"], "G00-C07", citati, "linux", tutte=True)
        self.assertFalse(any("Browser" in x for x in vecchio), "regressione documentata: la regola vecchia non chiedeva i passi Browser")
        self.assertEqual(11, sum(1 for x in nuovo if "Browser" in x))
        ag = vr.passi_obbligatori_del_criterio(RM["registro_passi"], "G00-C07", [("linux", {"passi_citati": citati})], {"stato": "PASS", "rango": "PASS", "soddisfatto": True, "note": []})
        self.assertEqual("NOT_RUN", ag["stato"])
        self.assertFalse(ag["soddisfatto"])

    def test_H1_un_albero_di_un_altra_versione_dei_dati_senza_record_attesi_non_cambia_le_roadmap_piccole(self):
        rm = {"gate": [], "supplementari": []}
        self.assertEqual([], vr.unisci_supplementari(rm, json.dumps({"supplementari": [], "mappa_criteri_g00": {}}).encode()))
        self.assertNotIn("record_attesi", rm)


# ---------------------------------------------------------------------------------------------------------------------------------------------- v0.4.43.2 correction cycle 2 (H-3, H-6)
CI_STATICI = ("CI-001", "CI-002", "CI-003", "CI-004", "CI-005", "CI-008", "CI-016", "CI-017")   # the 8 requirements that the YAML text can fully prove (docs/RAPPORTO_CI.md says why)
CI_DA_CORSA_VERA = tuple("CI-%03d" % i for i in range(1, 21) if "CI-%03d" % i not in CI_STATICI)


def albero_con_host(base_dir, host_hash, passi=None, nome="evidenze_host"):
    """A tree collected from a baseline whose ambiente.txt carries `host_hash` (None: the line is not written)."""
    sub = os.path.join(base_dir, "b_" + nome)
    os.makedirs(sub)
    d = baseline(sub, passi if passi is not None else passi_buoni(0), None, tree=FIXTURE["hash"], versione=VERSIONE)
    if host_hash is not None:
        open(os.path.join(d, "ambiente.txt"), "w", encoding="utf-8").write("# prova\nsistema_operativo=Linux 6.8\nhost_hash=%s\n" % host_hash)
    out = os.path.join(base_dir, nome)
    buf = io.StringIO()
    with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
        r = rc.main(["x", "--baseline", d, "--versione", VERSIONE, "--out", out, "--sessione", "sessione_di_prova_0003"])
    assert r == 0, buf.getvalue()
    return out


def dimensioni_di(radice, cid):
    idx = jl(os.path.join(radice, "index.json"))
    for r in idx["record"]:
        for c in jl(os.path.join(radice, *r["file"].split("/")))["controlli"]:
            if c["id"] == cid:
                return c
    return None


class TestH3H6(unittest.TestCase):
    def setUp(self):
        self.t = tempfile.mkdtemp(prefix="evd_h3_")

    def tearDown(self):
        shutil.rmtree(self.t, ignore_errors=True)

    def g00(self, radice, forza=False):
        ctx = vr.Contesto(RM, vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP)), True, None, *ep.carica_diagnostici(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json")), True)
        evid, rapporto = vr.carica_evidenze_portabili(radice, IDS, ctx, VERSIONE)
        if forza:
            evid = completa_costruita(evid)
        return vr.valuta(RM, evid, rapporto, FIXTURE["hash"], VERSIONE, None, {}, True, True, IDS)["G00"], rapporto

    # ---- H-3
    def test_H3_le_20_CI_sono_prove_statiche_8_PASS_e_12_UNKNOWN_con_la_limitazione(self):
        d = _albero_go()
        for cid in CI_STATICI:
            c = dimensioni_di(d, cid)
            self.assertEqual(("EXECUTED", "TEST_PASS", "REQUIREMENT_PASS"), (c["execution_status"], c["test_status"], c["requirement_status"]), cid)
            self.assertEqual("statico", c["metodo_prova"], cid)
            self.assertIn("prova statica del file YAML", c["limitazione"], cid)
        for cid in CI_DA_CORSA_VERA:
            c = dimensioni_di(d, cid)
            self.assertEqual(("EXECUTED", "TEST_PASS", "REQUIREMENT_UNKNOWN"), (c["execution_status"], c["test_status"], c["requirement_status"]), cid)
            self.assertIn("provenienza di una corsa vera del workflow", c["limitazione"], cid)   # v0.4.43.3: the limitation text of the dynamic CI derivation
        self.assertEqual(12, len(CI_DA_CORSA_VERA))
        self.assertEqual(20, len(CI_STATICI) + len(CI_DA_CORSA_VERA))

    def test_H3_evd_001_e_reg_020_sulla_stessa_macchina_sono_UNKNOWN_con_la_limitazione(self):
        d = albero_con_host(self.t, None)
        for cid in ("EVD-001", "REG-020"):
            c = dimensioni_di(d, cid)
            self.assertEqual(("EXECUTED", "TEST_PASS", "REQUIREMENT_UNKNOWN"), (c["execution_status"], c["test_status"], c["requirement_status"]), cid)
            self.assertIn("stessa macchina", c["limitazione"], cid)
        h = ep.host_hash()
        d2 = albero_con_host(self.t, h, nome="stesso")   # the baseline ran on THIS machine: the same hash
        self.assertEqual("REQUIREMENT_UNKNOWN", dimensioni_di(d2, "EVD-001")["requirement_status"])

    def test_H3_con_un_host_diverso_registrato_nella_provenienza_evd_001_e_reg_020_sono_PASS(self):
        d = albero_con_host(self.t, "b" * 64, nome="altro")
        for cid in ("EVD-001", "REG-020"):
            c = dimensioni_di(d, cid)
            self.assertEqual(("EXECUTED", "TEST_PASS", "REQUIREMENT_PASS"), (c["execution_status"], c["test_status"], c["requirement_status"]), cid)
            self.assertEqual("altra_macchina", c["metodo_prova"])
        prov = jl(os.path.join(d, "provenance.json"))
        self.assertEqual("b" * 64, prov["host"]["hash_baseline"])
        self.assertEqual(ep.host_hash(), prov["host"]["hash_raccolta"])
        self.assertEqual([], tutti_gli_errori(ep.verifica_albero(d, VERSIONE)))
        ctx = vr.Contesto(RM, vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP)), True, None, *ep.carica_diagnostici(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json")), True)
        evid, rap = vr.carica_evidenze_portabili(d, IDS, ctx, VERSIONE)
        self.assertEqual([], [n for n, v in rap.items() if not v["valida"]], [(n, v["errori"][:2]) for n, v in rap.items() if not v["valida"]])

    def test_H3_il_verificatore_ricalcola_l_altra_macchina_da_due_hash_e_non_si_fida_di_un_campo_dichiarato(self):
        d = albero_con_host(self.t, None, nome="senza")
        prov = jl(os.path.join(d, "provenance.json"))
        prov["host"] = {"hash_baseline": "c" * 64, "hash_raccolta": ep.host_hash(), "altra_macchina": True}   # an attacker who claims another machine and rewrites the manifest
        js(os.path.join(d, "provenance.json"), prov)
        riscrivi_manifest(d)
        ctx = vr.Contesto(RM, vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP)), True, None, *ep.carica_diagnostici(os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json")), True)
        evid, rap = vr.carica_evidenze_portabili(d, IDS, ctx, VERSIONE)
        # the records declare UNKNOWN (the collector saw the same host), the verifier now derives PASS from the altered provenance: the mismatch is refused
        self.assertTrue(any(not v["valida"] and any("EVD-001" in e for e in v["errori"]) for v in rap.values()), "un host dichiarato e riscritto non deve bastare")
        self.assertFalse(ep.altra_macchina({"hash_baseline": "x", "hash_raccolta": "y", "altra_macchina": True}))
        self.assertFalse(ep.altra_macchina({"hash_baseline": "a" * 64, "hash_raccolta": "a" * 64}))
        self.assertFalse(ep.altra_macchina(None))
        self.assertTrue(ep.altra_macchina({"hash_baseline": "a" * 64, "hash_raccolta": "b" * 64}))

    def test_H3_gli_id_supplementari_UNKNOWN_bloccano_il_GO_di_G00_come_i_NOT_RUN(self):
        d = _albero_go()
        g, _ = self.g00(d)   # as collected, with the construction that gives GO to everything else NOT added
        for cid in CI_DA_CORSA_VERA + ("EVD-001", "REG-020"):
            self.assertFalse(g["supplementari"][cid]["soddisfatto"], cid)
            self.assertEqual("REQUIREMENT_UNKNOWN", g["supplementari"][cid]["requisito"], cid)
            self.assertTrue(any(m.startswith("%s (supplementare obbligatorio)" % cid) for m in g["motivi"]), cid)
        for cid in CI_STATICI:
            self.assertTrue(g["supplementari"][cid]["soddisfatto"], cid)
        self.assertEqual("NO-GO", g["autorizzazione"])
        self.assertEqual("NOT_RUN", g["esito_tecnico"], "come un supplementare obbligatorio NOT_RUN")
        # the same gate, with a mandatory id that did NOT run instead of UNKNOWN, has the same technical result and the same authorisation
        gg, _ = self.g00(d, forza=True)
        self.assertEqual("GO", gg["autorizzazione"], gg["motivi"][:4])

    def test_H3_un_marcatore_di_difetto_vince_sulla_limitazione(self):
        passi = passi_buoni(0)
        passi = [(n, s, (list(c) + ["REQUISITO_NON_SODDISFATTO CI-007 RR-18 {\"x\": 1}"]) if n == "Puro test_ci_v04432" else c) for n, s, c in passi]
        d = albero_con_host(self.t, None, passi, nome="marcatore")
        self.assertEqual("REQUIREMENT_FAIL", dimensioni_di(d, "CI-007")["requirement_status"])

    # ---- H-6
    def test_H6_nessun_record_NOT_RUN_ha_risultato_PASS_o_TEST_FAIL(self):
        for d in (_albero_go(), albero_con_host(self.t, None, nome="h6a")):
            idx = jl(os.path.join(d, "index.json"))
            n = 0
            for r in idx["record"]:
                o = jl(os.path.join(d, *r["file"].split("/")))
                if o["execution_status"] == "NOT_RUN":
                    n += 1
                    self.assertNotEqual("PASS", o["risultato"], r["file"])
                    self.assertNotEqual("TEST_FAIL", o["test_status"], r["file"])
            self.assertGreater(n, 0)

    def test_H6_un_id_che_fallisce_non_da_un_record_NOT_RUN_con_TEST_FAIL(self):
        passi = [(n, s, (list(c) + ["FAIL REG-010 prova"]) if n == "Python test_regressioni_v04432" else c) for n, s, c in passi_buoni(0)]
        d = albero_con_host(self.t, None, passi, nome="h6b")
        o = jl(os.path.join(d, "regression_checks", "supplementari_regression_checks.json"))
        self.assertEqual("TEST_FAIL", o["test_status"])
        self.assertNotEqual("NOT_RUN", o["execution_status"], "un test fallito ha girato")
        self.assertEqual("FAIL", o["risultato"])
        self.assertEqual([], ep.contraddizioni_di_stato(o))

    def test_H6_il_validatore_rifiuta_i_record_contraddittori(self):
        o = jl(os.path.join(_albero_go(), "backup_restore", "supplementari_backup_restore.json"))
        self.assertEqual("NOT_RUN", o["execution_status"])
        self.assertEqual([], ep.valida_record(o))
        for campo, valore, frase in (("risultato", "PASS", "NOT_RUN con risultato PASS"), ("test_status", "TEST_FAIL", "NOT_RUN con test_status TEST_FAIL")):
            x = copy.deepcopy(o)
            x[campo] = valore
            self.assertTrue(any(frase in e for e in ep.valida_record(x)), (campo, ep.valida_record(x)))
        x = copy.deepcopy(o)
        x["controlli"][0].update(requirement_status="REQUIREMENT_FAIL", soddisfatto=True)
        self.assertTrue(any("dichiarato soddisfatto o risolto" in e for e in ep.contraddizioni_di_stato(x)))

    def test_H6_una_corsa_vera_con_il_marcatore_di_MAT_020_ha_soddisfatto_falso_e_non_blocca_G00_come_non_eseguito(self):
        passi = [(n, s, (list(c) + ["REQUISITO_NON_SODDISFATTO MAT-020 RR-22 {\"x\": 1}"]) if n == "Python test_matematica_v04432" else c) for n, s, c in passi_buoni(0)]
        d = albero_con_host(self.t, None, passi, nome="h6c")
        g, rap = self.g00(d, forza=True)
        self.assertEqual("REQUIREMENT_FAIL", g["supplementari"]["MAT-020"]["requisito"])
        self.assertFalse(g["supplementari"]["MAT-020"]["soddisfatto"])
        self.assertFalse(any(m.startswith("MAT-020 (supplementare obbligatorio)") for m in g["motivi"]), "il difetto e' del gate competente (G10), non un controllo non eseguito di G00")
        self.assertEqual([], [n for n, v in rap.items() if not v["valida"]])


class Risultato(unittest.TextTestResult):
    """Collects per EVD id: True (pass), False (fail/error), None (skipped = NOT_RUN)."""

    def __init__(self, *a, **k):
        super().__init__(*a, **k)
        self.esiti = {}

    def _id(self, test):
        m = test.id().split(".")[-1]
        if m.startswith("test_REG_"):   # v0.4.43.2 correction cycle 1 (G-8): REG-020 ... REG-025 of the specification are proved HERE (the pure suite), and printed as «REG-0nn PASS (n test)»
            return "REG-" + m.split("_")[2]
        if m.startswith("test_SEC_"):   # v0.4.43.3: SEC-015 (manipulation of manifests) is proved here and printed as «SEC-015 PASS (n test)»
            return "SEC-" + m.split("_")[2]
        return "EVD-" + m.split("_")[2] if m.startswith("test_EVD_") else m

    def addSuccess(self, test):
        super().addSuccess(test)
        self.esiti.setdefault(self._id(test), []).append(True)

    def addFailure(self, test, err):
        super().addFailure(test, err)
        self.esiti.setdefault(self._id(test), []).append(False)

    def addError(self, test, err):
        super().addError(test, err)
        self.esiti.setdefault(self._id(test), []).append(False)

    def addSkip(self, test, reason):
        super().addSkip(test, reason)
        self.esiti.setdefault(self._id(test), []).append(None)


def main(argv):
    if "--solo-windows" in argv:
        # v0.4.43.3 (C): the Windows job runs ONLY the real EVD-014 test; on any other system the answer is NOT_RUN (exit 2), never a PASS
        if sys.platform != "win32":
            print("EVD-014 NOT_RUN (serve Windows: sys.platform=%s; --solo-windows non simula)" % sys.platform)
            shutil.rmtree(_BASE, ignore_errors=True)
            return 2
        try:
            suite = unittest.defaultTestLoader.loadTestsFromName("TestEVD.test_EVD_014_verifica_windows", sys.modules[__name__])
            res = unittest.TextTestRunner(resultclass=Risultato, verbosity=0, stream=sys.stderr).run(suite)
        finally:
            shutil.rmtree(_BASE, ignore_errors=True)
        v = res.esiti.get("EVD-014", [])
        stato = "FAIL" if (False in v or not v) else ("NOT_RUN" if all(x is None for x in v) else "PASS")
        print("EVD-014 %s (%d test, Windows)" % (stato, len(v)))
        return 0 if stato == "PASS" else 1
    try:
        suite = unittest.defaultTestLoader.loadTestsFromModule(sys.modules[__name__])
        runner = unittest.TextTestRunner(resultclass=Risultato, verbosity=0, stream=sys.stderr)
        res = runner.run(suite)
    finally:
        shutil.rmtree(_BASE, ignore_errors=True)
    print()
    for k in sorted(res.esiti):
        if k.startswith(("EVD-", "REG-", "SEC-")):
            v = res.esiti[k]
            stato = "FAIL" if False in v else ("NOT_RUN" if v and all(x is None for x in v) else "PASS")
            print("%s %s (%d test)" % (k, stato, len(v)))
    mancanti = ["EVD-%03d" % i for i in range(1, 21) if "EVD-%03d" % i not in res.esiti] + ["REG-%03d" % i for i in range(20, 26) if "REG-%03d" % i not in res.esiti] + [x for x in ("SEC-015",) if x not in res.esiti]
    for k in mancanti:
        print("%s NOT_RUN (nessun test)" % k)
    print("Altri test: %d" % sum(1 for k in res.esiti if not k.startswith(("EVD-", "REG-", "SEC-"))))
    print("TOTALE: %d prove, %d fallite, %d errori, %d saltate" % (res.testsRun, len(res.failures), len(res.errors), len(res.skipped)))
    return 0 if res.wasSuccessful() else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
