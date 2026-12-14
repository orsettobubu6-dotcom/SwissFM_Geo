#!/usr/bin/env python3
"""v0.4.43.3 (phase B) - PURE tests of the DYNAMIC CI DERIVATION and of the path of G00 to PASS/GO: QUA-001..QUA-012 by those ids. No network, no port, no Collector, no dotnet, no Windows, no GitHub.

What it proves (and what it does not):
  * the RULES that turn the provenance of a CI run (tools/ci_provenienza.py: ci/ci_run.json, ci/<job>/ci_job.json, ci_prove.txt) into the requirement states CI-006 ... CI-020 and into «another machine» (EVD-001, REG-020);
  * that a COMPLETE evidence (Linux baseline as the real one prints, Windows log, source package, CI provenance of all four jobs) leads G00 to PASS and GO with no code change: the complete evidence is SYNTHETIC, built here
    only, marked `sintetico: true` in every record, and REFUSED by every program (the collector's assembler, the verifier, the portable check) because `evidenze_portabili.AMMETTI_SINTETICO` is switched on only inside these tests,
    in this process;
  * that nothing but the three EXTERNAL prerequisites (a real run on GitHub, Windows, the GeoPackage) holds G00 back: with the baseline modelled on what the REAL 0.4.43.2 baseline printed (tools/roadmap/osservato_reale_v04432.json)
    every reason that keeps G00 at NO-GO is attributed to one of them (QUA-012).
It does NOT prove that a run happened on GitHub (the record is checked for CONSISTENCY, not authenticity: docs/RAPPORTO_CI.md, «Come verificare che la corsa sia vera»), nor the product.

  python3 tools/test_ci_v04433.py        run everything, print one line per QUA id («QUA-nnn PASS|FAIL|NOT_RUN (n test)»), exit 1 if a test fails
"""
import os as _os_g10
import sys as _sys_g10
_sys_g10.dont_write_bytecode = True
_os_g10.environ["PYTHONDONTWRITEBYTECODE"] = "1"
import collections
import contextlib
import copy
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

AQUI = os.path.dirname(os.path.abspath(__file__))
RADICE = os.path.dirname(AQUI)
sys.path.insert(0, AQUI)
import analisi_roadmap as ar  # noqa: E402
import ci_provenienza as cp  # noqa: E402
import derivazione_log as dl  # noqa: E402
import evidenze_portabili as ep  # noqa: E402
import raccogli_evidenze as rc  # noqa: E402
import verifica_roadmap as vr  # noqa: E402
from test_strumenti_v04432 import baseline, passi_buoni, passi_dello_script  # noqa: E402  (helpers only: no test class is imported)

VERSIONE = "0.4.43.1"   # the version of the SYNTHETIC source tree below (the collector and the verifier are asked for this one); the real one is in the csproj of the repository
COMMIT = "0123456789abcdef0123456789abcdef01234567"
ALTRO_COMMIT = "fedcba9876543210fedcba9876543210fedcba98"
RUN_ID, TENTATIVO = "9876543210", "1"
SESSIONE = "ci-%s-%s" % (RUN_ID, TENTATIVO)
SCRIPT = os.path.join(AQUI, "baseline_g00.sh")
RM = json.load(open(os.path.join(AQUI, "roadmap", "roadmap.json"), encoding="utf-8"))
assert vr.unisci_supplementari(RM, open(os.path.join(AQUI, vr.FILE_SUPPL), "rb").read()) == []
IDS = vr.ids_della_roadmap(RM)
DIAG_PATH = os.path.join(AQUI, "roadmap", "requisiti_diagnostici.json")
DIAGNOSTICI = ep.carica_diagnostici(DIAG_PATH)[0]
DINAMICI = ep.ids_dinamici_ci(DIAGNOSTICI)   # {CI id: [required jobs]}
ALTRA_MACCHINA = ep.ids_altra_macchina(DIAGNOSTICI)
MODELLO = json.load(open(os.path.join(AQUI, "roadmap", "osservato_reale_v04432.json"), encoding="utf-8"))["tabella"]
FILE_WORKFLOW = os.path.join(RADICE, ".github", "workflows", "build-net10.yml")
_BASE = tempfile.mkdtemp(prefix="qua_base_")
HOST_BASELINE = "b" * 64        # the machine that ran the baseline: set to the collector's own hash below so that, with no CI, «another machine» is NOT proved
HOST_INDIPENDENTE = "c" * 64    # the fresh runner of the independent job
GATE = {}


def jl(p):
    return json.load(open(p, encoding="utf-8"))


def js(p, o):
    with open(p, "w", encoding="utf-8", newline="\n") as f:
        json.dump(o, f, ensure_ascii=False, indent=1)


@contextlib.contextmanager
def sintetico_ammesso():
    """TESTS ONLY: in this process the verifier accepts a synthetic provenance, to prove what it would derive from a complete one. Restored in every case."""
    vecchio = ep.AMMETTI_SINTETICO
    ep.AMMETTI_SINTETICO = True
    try:
        yield
    finally:
        ep.AMMETTI_SINTETICO = vecchio


# ------------------------------------------------------------------------------------------------------------------------------ the baseline, as the REAL one prints
ID_RE = re.compile(r"^\s*(?:(?:PASS|FAIL|NOT_RUN|SKIP|NOT_APPLICABLE)(?: CONTRACT v\d[\d.]*)? [A-Z]{2,5}\d*-\d{3}|[A-Z]{2,5}\d*-\d{3}[a-z]? (?:PASS|FAIL|NOT_RUN|SKIP))")


def riga_modello(passo, cid, stato):
    """The line a step prints for an id, in the form that step REALLY uses (the same forms as tools/test_strumenti_v04432.py::passi_buoni, which copies them from the real logs)."""
    if passo == "ContractChecks":
        return "%s CONTRACT v0.4.43.1 %s prova" % (stato, cid) if stato == "PASS" else "NOT_RUN %s prova" % cid
    if passo.startswith(("Puro test_evidenze", "Puro test_ci", "Puro test_verifica")):
        return "%s %s (1 test)" % (cid, stato)
    if passo == "Python test_cybersecurity_v04432":
        return "  %s %s [Geo] prova" % (stato, cid) if stato == "PASS" else "  NOT_RUN %s coperto da altri strumenti" % cid
    if passo.startswith("Browser"):
        return "%s %s (1 prova)" % (cid, stato)
    if stato == "NOT_RUN":
        return "  NOT_RUN %s | serve Windows" % cid
    return "  %s %s prova" % (stato, cid)


def passi_dal_modello(n_skip=21, nuovi=True, stato_forzato=None):
    """A COMPLETE baseline (every step `tools/baseline_g00.sh --elenca-passi` prints) whose id lines are exactly the ones the real 0.4.43.2 baseline printed (the table in tools/roadmap/osservato_reale_v04432.json): which step
    printed which id and with which state. The ids new in 0.4.43.3 (SEC-015 by the tool tests, QUA by test_ci_v04433, UX by browser_impostazioni_v04433) are added as PASS (`nuovi`). `stato_forzato`: {(step, id): state}."""
    per_passo = collections.defaultdict(list)
    for cid, passi in MODELLO.items():
        for passo, st in passi.items():
            if st is not None:
                per_passo[passo].append((cid, st))
    if nuovi:
        per_passo["Puro test_evidenze_v04432"].append(("SEC-015", "PASS"))
        per_passo["Puro test_ci_v04433"] += [("QUA-%03d" % k, "PASS") for k in range(1, 13)]
        per_passo["Browser browser_impostazioni_v04433"] += [("UX-%03d" % k, "PASS") for k in range(1, 13)]
    for (passo, cid), st in (stato_forzato or {}).items():
        per_passo[passo] = [(c, s) for c, s in per_passo[passo] if c != cid] + [(cid, st)]
    ideale = {n: (st, corpo) for n, st, corpo in passi_buoni(n_skip)}
    out = []
    for nome in passi_dello_script(SCRIPT):
        if nome == "piattaforma":
            continue
        st, corpo = ideale.get(nome, ("PASS", ["TOTALE ok=1 FAIL=0"]))   # the non-id lines (totals, «0 Error(s)», the skip lines of the ContractChecks) of the idealized helper
        corpo = [r for r in corpo if not ID_RE.match(r)]
        righe = [riga_modello(nome, cid, s) for cid, s in sorted(per_passo.get(nome, []))]
        stato = "PASS"
        if nome == "ContractChecks":
            corpo = [r for r in corpo if not r.startswith("TOTAL ")]
            skip = [r for r in corpo if r.startswith("SKIP ")]
            corpo = [r for r in corpo if not r.startswith("SKIP ")] + righe + skip + ["TOTAL PASSED=404 FAILED=0 SKIPPED=%d" % len(skip)]
        else:
            corpo = righe + corpo
        out.append((nome, stato, corpo))
    return out


# ------------------------------------------------------------------------------------------------------------------------------ a complete tree, built from real components
WORKFLOW_REF = "proprietario/swissfm/.github/workflows/build-net10.yml@refs/heads/main"


def env_ci(commit=COMMIT, run_id=RUN_ID, tentativo=TENTATIVO, sistema="Linux", runner="GitHub_Actions_7"):
    """The environment GitHub gives a step (the keys evidenze_portabili.CHIAVI_CI_ENV), for the synthetic runs of these tests."""
    return {"GITHUB_RUN_ID": run_id, "GITHUB_RUN_ATTEMPT": tentativo, "GITHUB_SHA": commit, "GITHUB_WORKFLOW_REF": WORKFLOW_REF, "RUNNER_OS": sistema, "RUNNER_NAME": runner}


def segna_baseline_ci(cartella, env):
    """What baseline_g00.sh and the workflow write in a CI run: the line CI_ENV after the HASH_SORGENTE line of EVERY section of log.txt, and ci_sessione.txt in the folder."""
    p = os.path.join(cartella, "log.txt")
    riga = ep.riga_ci_env(env)
    out = []
    for r in open(p, encoding="utf-8").read().split("\n"):
        out.append(r)
        if r.startswith("HASH_SORGENTE "):
            out.append(riga)
    open(p, "w", encoding="utf-8", newline="\n").write("\n".join(out))
    open(os.path.join(cartella, "ci_sessione.txt"), "w", encoding="utf-8", newline="\n").write("\n".join([
        "ci_sessione=ci-%s-%s" % (env["GITHUB_RUN_ID"], env["GITHUB_RUN_ATTEMPT"]), "repository=proprietario/swissfm", "workflow=Build", "workflow_ref=%s" % env["GITHUB_WORKFLOW_REF"], "runner_name=%s" % env["RUNNER_NAME"],
        "ref=refs/heads/main", "commit=%s" % env["GITHUB_SHA"], "runner_os=%s" % env["RUNNER_OS"], "runner_image=ubuntu24-test", "baseline_exit_code=0"]) + "\n")


def scrivi_windows(cartella, hash_sorgente, id_corsa="win_sintetica_0001", forma="complete", ci_env=True, commit=COMMIT):
    """A Windows log folder as tools/windows_log.py writes it: the section «piattaforma» shows `Microsoft Windows`, then the build, the smoke, the NTFS probe and the real EVD-014 test, every section with the run markers."""
    os.makedirs(cartella)
    sez = [("piattaforma", ["Microsoft Windows [Version 10.0.22631.4460]", "RID:         win-x64"]), ("build Release -warnaserror", ["    0 Error(s)"]),
           ("Smoke Windows", ["PASS --aiuto dice la versione", "TOTALE FALLITI=0"]),
           ("NTFS sonda", ["  PASS DB-018 percorso con spazi", "  PASS DB-019 NTFS maiuscole", "TOTALE ok=2 FAIL=0"]),
           ("Evidenze Windows", ["EVD-014 PASS (1 test, Windows)"])]
    for i, (nome, righe) in enumerate(sez):
        dl.scrivi_sezione(cartella, "log.txt", "esiti.tsv", nome, righe, 0, secondi=3, ora="10:%02d:00" % i, id_corsa=id_corsa, hash_sorgente=hash_sorgente,
                          ci_env=(ep.riga_ci_env(env_ci(commit, sistema="Windows")) if ci_env else ""))
    open(os.path.join(cartella, "run.id"), "w").write(id_corsa + "\n")
    open(os.path.join(cartella, "tree.hash"), "w").write(hash_sorgente + "\n")
    return cartella


def costruisci_pre_albero(nome, passi=None, con_windows=True, con_pacchetto=True, commit=COMMIT, sessione=SESSIONE, host_baseline=None, ci_env=True):
    """The evidence tree BEFORE the CI provenance (what the job qualifica-evidenze writes and the independent job verifies), made by the REAL collector from: a synthetic baseline folder, a Windows log folder, a source package.
    Returns {albero, hash, sorgenti, zip, windows}."""
    base = os.path.join(_BASE, nome)
    os.makedirs(base)
    alb = os.path.join(base, "sorgenti")
    os.makedirs(os.path.join(alb, "src", "SwissFm.Collector"))
    open(os.path.join(alb, "src", "SwissFm.Collector", "SwissFm.Collector.csproj"), "w").write("<Project><PropertyGroup><VersionPrefix>%s</VersionPrefix></PropertyGroup></Project>" % VERSIONE)
    open(os.path.join(alb, "a.txt"), "w").write("sorgente di prova\n")
    os.makedirs(os.path.join(alb, ".github", "workflows"))
    shutil.copyfile(FILE_WORKFLOW, os.path.join(alb, ".github", "workflows", "build-net10.yml"))
    h = vr.hash_da_albero(alb)
    sub = os.path.join(base, "baseline")
    os.makedirs(sub)
    d = baseline(sub, passi if passi is not None else passi_dal_modello(0), None, tree=h, versione=VERSIONE)
    open(os.path.join(d, "ambiente.txt"), "w", encoding="utf-8").write("# prova\nsistema_operativo=Linux 6.8\nhost_hash=%s\n" % (host_baseline or ep.host_hash()))
    if ci_env:   # a baseline of a GitHub run (H-3); ci_env=False is the baseline of a LOCAL run: genuine logs with no trace of any CI run; "solo_linux": the Windows log has no CI_ENV lines
        segna_baseline_ci(d, env_ci(commit))
    arg = ["x", "--baseline", d, "--versione", VERSIONE, "--out", os.path.join(base, "evidence"), "--sessione", sessione, "--git-commit", commit]
    res = {"albero": os.path.join(base, "evidence"), "hash": h, "sorgenti": alb, "zip": None, "windows": None, "host": host_baseline or ep.host_hash()}
    if con_windows:
        res["windows"] = scrivi_windows(os.path.join(base, "windows"), h, ci_env=(ci_env is True), commit=commit)
        arg += ["--windows", res["windows"]]
    if con_pacchetto:
        z = os.path.join(base, "SwissFM_Geo_v%s_SORGENTI.zip" % VERSIONE)
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_pacchetto.py"), "--crea", alb, z], capture_output=True, text=True, timeout=120)
        assert r.returncode == 0, r.stdout + r.stderr
        res["zip"] = z
        arg += ["--pacchetto", z]
    buf = io.StringIO()
    with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
        r = rc.main(arg)
    assert r == 0, buf.getvalue()
    return res


def fatti(commit=COMMIT, run_id=RUN_ID, tentativo=TENTATIVO, repository="proprietario/swissfm"):
    return cp.fatti_della_corsa({"GITHUB_RUN_ID": run_id, "GITHUB_RUN_ATTEMPT": tentativo, "GITHUB_REPOSITORY": repository, "GITHUB_SHA": commit, "GITHUB_EVENT_NAME": "workflow_dispatch", "GITHUB_REF": "refs/heads/main",
                                "GITHUB_WORKFLOW": "Build", "GITHUB_WORKFLOW_REF": "%s/.github/workflows/build-net10.yml@refs/heads/main" % repository, "RUNNER_OS": "Linux", "RUNNER_ENVIRONMENT": "github-hosted"})


def prepara_artefatti(pre, dest, jobs=("qualifica-linux", "qualifica-windows", "qualifica-evidenze", ep.JOB_INDIPENDENTE), conclusioni=None, commit=COMMIT, versione=VERSIONE, prove_fail=(), prove_assenti=(),
                      host_indipendente=HOST_INDIPENDENTE, ids=None, host_indipendente_log=None, sintetico=True, log_indipendente=True):
    """The artifacts the four jobs would upload, built here: per job the files of the artifact, ci_job/ci_job.json (cp.scrivi_job, marked synthetic), ci_job/ci_prove.txt with a PASS line for every requirement the job
    is required for (data `job_richiesti`). `prove_fail`: [(job, id)] written as FAIL; `prove_assenti`: [(job, id)] left out. The independent job also gets the manifest of the tree it «verified» and the INDIPENDENTE line."""
    f = dict(fatti(commit))
    h = pre["hash"]
    os.makedirs(dest)
    comuni = {"sessione": SESSIONE, "commit": commit, "versione": versione, "hash": h}
    conclusioni = conclusioni or {}
    for jid in jobs:
        base = os.path.join(dest, cp.ARTEFATTO_DI[jid])
        os.makedirs(os.path.join(base, "log"))
        open(os.path.join(base, "log", "log.txt"), "w").write("log del job %s\n" % jid)
        radici = ["log"]
        if jid == "qualifica-linux":   # the artifact holds the baseline folder as the workflow stages it: g00/<g00_...>/
            shutil.copytree(os.path.join(pre["albero"], "linux", "log"), os.path.join(base, "g00", "g00_20261206_100000_abcdef"))
            radici = ["g00"]
        elif jid == "qualifica-windows" and os.path.isdir(os.path.join(pre["albero"], "windows", "log")):
            shutil.copytree(os.path.join(pre["albero"], "windows", "log"), os.path.join(base, "win"))
            radici = ["win"]
        elif jid == ep.JOB_INDIPENDENTE:   # the job's OWN log: the run (CI_ENV) and the host hash computed in it
            os.makedirs(os.path.join(base, "verifica"))
            if not log_indipendente:
                open(os.path.join(base, "verifica", "riepilogo.txt"), "w").write("solo un riepilogo\n")
            else:
                open(os.path.join(base, "verifica", "log.txt"), "w", encoding="utf-8").write("== 10:00:00 verifica indipendente\n%s\n%s %s\npacchetto x\n" % (ep.riga_ci_env(env_ci(commit)), ep.RIGA_HOST, host_indipendente_log or host_indipendente))
            radici = ["log", "verifica"]
        cj = os.path.join(base, "ci_job")
        fj = dict(f, runner_os=ep.OS_DEL_JOB[jid])
        righe = []
        for cid, richiesti in sorted((ids or DINAMICI).items()):
            if jid in richiesti and (jid, cid) not in prove_assenti:
                righe.append(cp.riga_prova(cid, jid, "FAIL" if (jid, cid) in prove_fail else "PASS", **comuni))
        if jid == ep.JOB_INDIPENDENTE:
            man = os.path.join(pre["albero"], "manifest_sha256.json")
            shutil.copyfile(man, os.path.join(base, "manifest_albero_verificato.json"))
            righe.append(cp.riga_prova("INDIPENDENTE", jid, "PASS", host=host_indipendente, pacchetto=ep.sha256_file(pre["zip"]), albero=ep.sha256_file(man), evidenze="d" * 64, **comuni))
        os.makedirs(cj)
        open(os.path.join(cj, "ci_prove.txt"), "w").write("\n".join(righe) + ("\n" if righe else ""))
        cp.scrivi_job(cj, jid, conclusioni.get(jid, "success"), cp.ARTEFATTO_DI[jid], base, radici, f=fj, root=RADICE, sintetico=sintetico, host=host_indipendente if jid == ep.JOB_INDIPENDENTE else pre["host"])
    return dest


def costruisci_con_ci(pre, nome, esiti=None, **kw):
    """The final tree: a copy of `pre` plus ci/ written by cp.assembla (the real assembler, with the parameter that admits synthetic records). Returns the tree path."""
    base = os.path.join(_BASE, nome)
    os.makedirs(base)
    alb = os.path.join(base, "evidence")
    shutil.copytree(pre["albero"], alb)
    jobs = kw.pop("jobs", ("qualifica-linux", "qualifica-windows", "qualifica-evidenze", ep.JOB_INDIPENDENTE))
    commit = kw.get("commit", COMMIT)
    art = prepara_artefatti(pre, os.path.join(base, "artefatti"), jobs=jobs, **kw)
    esiti = esiti if esiti is not None else {j: kw.get("conclusioni", {}).get(j, "success") for j in jobs}
    # the independent job verified the tree as it is BEFORE ci/ was added; the assembler copies its manifest into ci/
    run, prob = cp.assembla(alb, kw.get("versione", VERSIONE), art, esiti, RADICE, f=fatti(commit), ammetti_sintetico=True)
    assert not prob, prob
    return alb


def workflow_sha(pre=None):
    return ep.sha256_file(FILE_WORKFLOW)


def valuta_albero(radice, pre, hash_=None, versione=VERSIONE, workflow=None, solo_ci=False):
    """(G00 result, report, ctx) as the verifier computes them from the tree, in THIS process with the synthetic provenance admitted."""
    ctx = vr.Contesto(RM, vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP)), True, None, *ep.carica_diagnostici(DIAG_PATH), True)
    with sintetico_ammesso():
        evid, rap = vr.carica_evidenze_portabili(radice, IDS, ctx, versione, hash_ if hash_ is not None else pre["hash"], workflow if workflow is not None else workflow_sha())
        gates = vr.valuta(RM, evid, rap, hash_ if hash_ is not None else pre["hash"], versione, None, {}, True, True, IDS, ctx.ci)
    return gates, rap, ctx


def stato_di(g00, cid):
    return (g00["supplementari"].get(cid) or {}).get("stato")


def requisito_di(g00, cid):
    v = g00["supplementari"].get(cid) or {}
    return v.get("requisito") or ("REQUIREMENT_PASS" if v.get("stato") == "PASS" and v.get("soddisfatto") else None)


def sono_pass(g00, ids):
    return {i: (stato_di(g00, i), requisito_di(g00, i)) for i in ids}


def costruisci_tutto():
    GATE["pre"] = costruisci_pre_albero("pre")
    GATE["completo"] = costruisci_con_ci(GATE["pre"], "completo")


class Base(unittest.TestCase):
    pre = property(lambda self: GATE["pre"])

    def setUp(self):
        self.t = tempfile.mkdtemp(prefix="qua_test_")

    def tearDown(self):
        shutil.rmtree(self.t, ignore_errors=True)

    def copia(self, sorgente, nome="evidence"):
        d = os.path.join(self.t, nome)
        shutil.copytree(sorgente, d, symlinks=True)
        return d

    def nuovo(self, nome, **kw):
        """A tree with ci/ made from the shared pre-tree with the given options (jobs, conclusions, proof lines ...)."""
        return costruisci_con_ci(self.pre, "%s_%s" % (nome, next(_CONTATORE)), **kw)

    def g00(self, radice, **kw):
        gates, rap, ctx = valuta_albero(radice, self.pre, **kw)
        return gates["G00"], rap, ctx

    def dinamici_stati(self, g00):
        return {i: requisito_di(g00, i) for i in DINAMICI}


_CONTATORE = iter(range(10 ** 6))


# ------------------------------------------------------------------------------------------------------------------------------ QUA-001 ... QUA-012
class TestQUA(Base):
    # QUA-001 · evidenza reale conforme: una corsa completa porta G00 a PASS e a GO senza cambiare il codice
    def test_QUA_001_una_evidenza_conforme_porta_G00_a_PASS_e_a_GO(self):
        g, rap, ctx = self.g00(GATE["completo"])
        self.assertEqual([], [(k, v["errori"]) for k, v in rap.items() if not v["valida"]])
        self.assertTrue(ctx.ci["presente"])
        self.assertEqual([], ctx.ci["errori"])
        self.assertTrue(ctx.ci["indipendente_ok"], ctx.ci["indipendente_motivo"])
        self.assertEqual({i: "PASS" for i in DINAMICI}, {i: v["stato"] for i, v in ctx.ci["per_id"].items()})
        for i in DINAMICI:
            self.assertEqual("REQUIREMENT_PASS", requisito_di(g, i), i)
        for i in ALTRA_MACCHINA:
            self.assertEqual("REQUIREMENT_PASS", requisito_di(g, i), "%s: «altra macchina» derivata dal job indipendente" % i)
        self.assertEqual([], g["motivi"])
        self.assertEqual("PASS", g["stato"])
        self.assertEqual("PASS", g["esito_tecnico"])
        self.assertEqual("GO", g["autorizzazione"])
        for cid, c in g["controlli"].items():
            self.assertEqual("PASS", c["stato"], cid)
        # the 21 skips are NOT in this synthetic baseline (G00-C04 passes only because the GeoPackage tests ran): the complete evidence of the owner has the same shape
        self.assertEqual({}, {k: v for k, v in g["supplementari_riepilogo"].items() if k != "PASS"})

    def test_QUA_001_l_evidenza_sintetica_e_rifiutata_da_ogni_programma(self):
        radice = GATE["completo"]
        # the verifier, as a program (no synthetic admitted): exit 4, and it says why
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_roadmap.py"), "--strict", "--gate", "G00", "--versione", VERSIONE, "--radice", RADICE, "--evidenze", radice, "--no-scrivi"],
                           capture_output=True, text=True, timeout=120)
        self.assertNotEqual(0, r.returncode)
        self.assertIn("SINTETIC", r.stdout + r.stderr)
        self.assertNotIn("Traceback", r.stdout + r.stderr)
        # the portable check, as a program
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "evidenze_portabili.py"), radice, "--versione", VERSIONE], capture_output=True, text=True, timeout=120)
        self.assertNotEqual(0, r.returncode, r.stdout + r.stderr)   # H-7: the portable check refuses a synthetic provenance as well (it used to say 0)
        self.assertIn("SINTETIC", r.stdout + r.stderr)
        self.assertNotIn("Traceback", r.stdout + r.stderr)
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "evidenze_portabili.py"), self.pre["albero"], "--versione", VERSIONE], capture_output=True, text=True, timeout=120)
        self.assertEqual(0, r.returncode, "senza provenienza CI il controllo portabile non cambia: " + r.stdout + r.stderr)
        # the assembler of the workflow (`ci_provenienza.py assembla`): a synthetic job record is a PROBLEM (exit 2) and no ci/ is written for it
        art = prepara_artefatti(self.pre, os.path.join(self.t, "art"))
        alb = self.copia(self.pre["albero"], "evidence_pre")
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "ci_provenienza.py"), "assembla", alb, "--versione", VERSIONE, "--artefatti", art, "--esito", "qualifica-linux=success"], capture_output=True, text=True, timeout=120)
        self.assertEqual(2, r.returncode, r.stdout + r.stderr)
        self.assertIn("SINTETICO", r.stderr)
        self.assertFalse(os.path.exists(os.path.join(alb, "ci", "qualifica-linux", "ci_job.json")))
        # the flag is not reachable from the outside: no option and no environment variable switches it on
        testo = open(os.path.join(AQUI, "evidenze_portabili.py"), encoding="utf-8").read() + open(os.path.join(AQUI, "ci_provenienza.py"), encoding="utf-8").read() + open(os.path.join(AQUI, "verifica_roadmap.py"), encoding="utf-8").read()
        self.assertNotIn("os.environ.get(\"AMMETTI", testo)
        self.assertEqual(1, len(re.findall(r"^AMMETTI_SINTETICO = False$", open(os.path.join(AQUI, "evidenze_portabili.py"), encoding="utf-8").read(), re.M)))
        self.assertFalse(ep.AMMETTI_SINTETICO)

    # QUA-002 · assenza di evidenza
    def test_QUA_002_senza_provenienza_CI_i_dodici_restano_sconosciuti_e_G00_e_NO_GO(self):
        radice = self.copia(self.pre["albero"])
        g, rap, ctx = self.g00(radice)
        self.assertFalse(ctx.ci["presente"])
        self.assertEqual({i: "NOT_RUN" for i in DINAMICI}, {i: v["stato"] for i, v in ctx.ci["per_id"].items()})
        for i in DINAMICI:
            self.assertEqual("REQUIREMENT_UNKNOWN", requisito_di(g, i), i)
        for i in ALTRA_MACCHINA:
            self.assertEqual("REQUIREMENT_UNKNOWN", requisito_di(g, i), "stessa macchina e nessun job indipendente: «altra macchina» NON provata (%s)" % i)
        self.assertEqual("NO-GO", g["autorizzazione"])
        self.assertTrue(all(any(m.startswith("%s " % i) for m in g["motivi"]) for i in DINAMICI), g["motivi"][:5])

    def test_QUA_002_una_cartella_di_evidenze_vuota_o_inesistente_e_NO_GO_non_un_errore_del_programma(self):
        vuota = os.path.join(self.t, "vuota")
        os.makedirs(vuota)
        for cart in (vuota, os.path.join(self.t, "non_esiste")):
            r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "verifica_roadmap.py"), "--strict", "--gate", "G00", "--versione", VERSIONE, "--radice", RADICE, "--evidenze", cart, "--no-scrivi"],
                               capture_output=True, text=True, timeout=120)
            self.assertNotEqual(0, r.returncode, cart)
            self.assertNotIn("Traceback", r.stdout + r.stderr)
            self.assertIn("NO-GO", r.stdout + r.stderr)

    # QUA-003 · evidenza appartenente a un altro commit
    def test_QUA_003_una_corsa_di_un_altro_commit_invalida_i_dodici(self):
        # (a) the provenance is of ANOTHER commit than the tree it is evaluated for: valid, stale: INVALIDATED (the commit the tree declares is passed in)
        with sintetico_ammesso():
            ci = ep.valuta_ci(GATE["completo"], DIAGNOSTICI, VERSIONE, self.pre["hash"], ALTRO_COMMIT, SESSIONE, self.pre["hash"], workflow_sha(), {"hash_baseline": self.pre["host"], "hash_raccolta": "e" * 64})
        self.assertEqual([], ci["errori"], "e' un record coerente: invalidato, non rotto")
        self.assertIn("commit", ci["invalidata"])
        self.assertEqual({i: "INVALIDATED" for i in DINAMICI}, {i: v["stato"] for i, v in ci["per_id"].items()})
        self.assertFalse(ci["indipendente_ok"])
        # (b) H-3: a provenance of another commit over the logs of THIS tree is not stale, it is a mix of two runs: the tree is refused
        radice = self.nuovo("altro_commit", commit=ALTRO_COMMIT)
        g, rap, ctx = self.g00(radice)
        self.assertTrue(any("GITHUB_SHA" in e and "due corse mescolate" in e for e in ctx.ci["errori"]), ctx.ci["errori"])
        self.assertEqual("NO-GO", g["autorizzazione"])
        for i in DINAMICI:
            self.assertNotEqual("REQUIREMENT_PASS", requisito_di(g, i), i)

    # QUA-004 · evidenza appartenente a un'altra release
    def test_QUA_004_una_corsa_di_un_altra_release_invalida_i_dodici(self):
        radice = self.nuovo("altra_release", versione="0.4.43.0")
        g, rap, ctx = self.g00(radice)
        self.assertEqual([], ctx.ci["errori"])
        self.assertIn("versione", ctx.ci["invalidata"])
        self.assertEqual({i: "INVALIDATED" for i in DINAMICI}, {i: v["stato"] for i, v in ctx.ci["per_id"].items()})
        self.assertEqual("NO-GO", g["autorizzazione"])
        # the tree itself claims another release than the one asked: the portable check refuses the whole tree
        r = ep.verifica_albero(self.pre["albero"], "0.4.43.9")
        self.assertTrue(r["errori"] or any(r["per_file"].values()))

    # QUA-005 · workflow fallito
    def test_QUA_005_un_job_fallito_da_FAIL_ai_requisiti_che_lo_chiedono_e_nessun_GO(self):
        for job in ("qualifica-windows", "qualifica-linux"):
            with self.subTest(job=job):
                radice = self.nuovo("fallito_" + job, conclusioni={job: "failure"})
                g, rap, ctx = self.g00(radice)
                richiesti = [i for i, js_ in DINAMICI.items() if job in js_]
                self.assertTrue(richiesti)
                for i in richiesti:
                    self.assertEqual("FAIL", ctx.ci["per_id"][i]["stato"], i)
                self.assertEqual("NO-GO", g["autorizzazione"])
                self.assertNotEqual("GO", g["autorizzazione"])

    def test_QUA_005_un_job_fallito_senza_artefatto_e_un_FAIL_non_un_buco(self):
        radice = self.nuovo("senza_artefatto", jobs=("qualifica-linux", "qualifica-evidenze", ep.JOB_INDIPENDENTE), esiti={"qualifica-linux": "success", "qualifica-evidenze": "success", ep.JOB_INDIPENDENTE: "success", "qualifica-windows": "failure"})
        g, rap, ctx = self.g00(radice)
        self.assertEqual([], ctx.ci["errori"])
        self.assertEqual("FAIL", ctx.ci["per_id"]["CI-011"]["stato"])
        self.assertEqual("NO-GO", g["autorizzazione"])

    def test_QUA_005_un_job_che_dichiara_di_essere_fallito_vince_su_un_success_della_corsa(self):
        radice = self.nuovo("dichiarato_fallito", conclusioni={"qualifica-linux": "failure"}, esiti={j: "success" for j in ("qualifica-linux", "qualifica-windows", "qualifica-evidenze", ep.JOB_INDIPENDENTE)})
        run = jl(os.path.join(radice, "ci", "ci_run.json"))
        self.assertEqual("failure", next(j for j in run["jobs"] if j["id"] == "qualifica-linux")["conclusione"])

    def test_QUA_005_una_riga_di_prova_FAIL_e_un_FAIL_anche_se_il_job_e_riuscito(self):
        radice = self.nuovo("riga_fail", prove_fail=[("qualifica-windows", "CI-006")])
        g, rap, ctx = self.g00(radice)
        self.assertEqual("FAIL", ctx.ci["per_id"]["CI-006"]["stato"])
        self.assertEqual("NO-GO", g["autorizzazione"])

    # QUA-006 · workflow annullato
    def test_QUA_006_un_job_annullato_non_e_ne_PASS_ne_FAIL_ma_NOT_RUN(self):
        radice = self.nuovo("annullato", jobs=("qualifica-linux", "qualifica-evidenze", ep.JOB_INDIPENDENTE), esiti={"qualifica-linux": "success", "qualifica-evidenze": "success", ep.JOB_INDIPENDENTE: "success", "qualifica-windows": "cancelled"})
        g, rap, ctx = self.g00(radice)
        richiesti = [i for i, js_ in DINAMICI.items() if "qualifica-windows" in js_]
        for i in richiesti:
            self.assertEqual("NOT_RUN", ctx.ci["per_id"][i]["stato"], i)
            self.assertIn("Windows", ctx.ci["per_id"][i]["motivo"])
        self.assertEqual("NO-GO", g["autorizzazione"])

    def test_QUA_006_un_artefatto_che_dice_cancelled_e_NOT_RUN(self):
        radice = self.nuovo("cancelled_job", conclusioni={"qualifica-linux": "cancelled"}, esiti={j: "cancelled" if j == "qualifica-linux" else "success" for j in ("qualifica-linux", "qualifica-windows", "qualifica-evidenze", ep.JOB_INDIPENDENTE)})
        g, rap, ctx = self.g00(radice)
        richiesti = [i for i, js_ in DINAMICI.items() if "qualifica-linux" in js_]
        for i in richiesti:
            self.assertEqual("NOT_RUN", ctx.ci["per_id"][i]["stato"], i)
        self.assertEqual("NO-GO", g["autorizzazione"])

    # QUA-007 · job Windows mancante
    def test_QUA_007_senza_il_job_Windows_i_requisiti_che_lo_chiedono_sono_NOT_RUN(self):
        radice = self.nuovo("senza_windows", jobs=("qualifica-linux", "qualifica-evidenze", ep.JOB_INDIPENDENTE))
        g, rap, ctx = self.g00(radice)
        self.assertEqual([], ctx.ci["errori"])
        con_win = [i for i, js_ in DINAMICI.items() if "qualifica-windows" in js_]
        senza_win = [i for i in DINAMICI if i not in con_win]
        self.assertTrue(con_win)
        for i in con_win:
            self.assertEqual("NOT_RUN", ctx.ci["per_id"][i]["stato"], i)
        for i in senza_win:
            self.assertEqual("PASS", ctx.ci["per_id"][i]["stato"], "%s non chiede Windows: non e' toccato dall'assenza" % i)
        self.assertEqual("NO-GO", g["autorizzazione"])

    # QUA-008 · job Linux mancante
    def test_QUA_008_senza_il_job_Linux_i_requisiti_che_lo_chiedono_sono_NOT_RUN(self):
        radice = self.nuovo("senza_linux", jobs=("qualifica-windows", "qualifica-evidenze", ep.JOB_INDIPENDENTE))
        g, rap, ctx = self.g00(radice)
        con_lin = [i for i, js_ in DINAMICI.items() if "qualifica-linux" in js_]
        self.assertTrue(con_lin)
        for i in con_lin:
            self.assertEqual("NOT_RUN", ctx.ci["per_id"][i]["stato"], i)
        self.assertEqual("NO-GO", g["autorizzazione"])

    def test_QUA_008_senza_il_job_indipendente_l_altra_macchina_non_e_provata_e_G00_non_da_GO(self):
        radice = self.nuovo("senza_indipendente", jobs=("qualifica-linux", "qualifica-windows", "qualifica-evidenze"))
        g, rap, ctx = self.g00(radice)
        self.assertFalse(ctx.ci["indipendente_ok"])
        for i in ALTRA_MACCHINA:
            self.assertEqual("REQUIREMENT_UNKNOWN", requisito_di(g, i), i)
        self.assertEqual("NO-GO", g["autorizzazione"])
        self.assertEqual({i: "REQUIREMENT_PASS" for i in DINAMICI}, self.dinamici_stati(g), "i dodici sono provati dai tre job; manca solo la verifica indipendente")

    def test_QUA_008_la_stessa_macchina_per_il_job_indipendente_non_e_un_altra_macchina(self):
        radice = self.nuovo("indipendente_stessa", host_indipendente=ep.host_hash())
        g, rap, ctx = self.g00(radice)
        self.assertFalse(ctx.ci["indipendente_ok"])
        self.assertIn("stessa", ctx.ci["indipendente_motivo"])
        self.assertEqual("NO-GO", g["autorizzazione"])

    def test_QUA_008_altra_macchina_si_deriva_anche_dai_due_hash_della_provenienza_senza_la_CI(self):
        pre2 = costruisci_pre_albero("altro_host", host_baseline="e" * 64)
        self.assertNotEqual("e" * 64, ep.host_hash())
        radice = self.copia(pre2["albero"])
        ctx = vr.Contesto(RM, vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP)), True, None, *ep.carica_diagnostici(DIAG_PATH), True)
        evid, rap = vr.carica_evidenze_portabili(radice, IDS, ctx, VERSIONE, pre2["hash"], workflow_sha())
        g = vr.valuta(RM, evid, rap, pre2["hash"], VERSIONE, None, {}, True, True, IDS, ctx.ci)["G00"]
        for i in ALTRA_MACCHINA:
            self.assertEqual("REQUIREMENT_PASS", requisito_di(g, i), "due hash diversi nella provenienza (baseline e raccolta): un'altra macchina, ricalcolata, non dichiarata (%s)" % i)

    # QUA-009 · evidenza alterata
    def test_QUA_009_un_byte_cambiato_in_un_file_della_provenienza_rompe_l_albero(self):
        for rel in ("ci/ci_run.json", "ci/qualifica-linux/ci_prove.txt", "ci/qualifica-windows/ci_job.json", "ci/verifica-indipendente/artefatto_elenco.txt"):
            with self.subTest(file=rel):
                radice = self.copia(GATE["completo"], "alt_" + rel.replace("/", "_"))
                p = os.path.join(radice, *rel.split("/"))
                open(p, "ab").write(b" ")
                g, rap, ctx = self.g00(radice)
                self.assertTrue(((ctx.ci or {}).get("errori")) or any(not v["valida"] for v in rap.values()), rel)
                self.assertNotEqual("GO", g["autorizzazione"])
                self.assertEqual("NO-GO", g["autorizzazione"])

    def test_QUA_009_riscrivere_il_manifest_dopo_aver_cambiato_una_riga_di_prova_non_basta(self):
        radice = self.copia(GATE["completo"], "riscritto")
        p = os.path.join(radice, "ci", "qualifica-windows", "ci_prove.txt")
        t = open(p, encoding="utf-8").read()
        open(p, "w", encoding="utf-8").write(t.replace("CI_PROVA CI-006 qualifica-windows PASS", "CI_PROVA CI-006 qualifica-windows FAIL", 1))
        ep.scrivi_manifest(radice, jl(os.path.join(radice, "manifest_sha256.json")).get("uscite_verificatore", []))   # the attacker rewrites the manifest too
        g, rap, ctx = self.g00(radice)
        self.assertTrue(ctx.ci["errori"], "la corrispondenza dichiarata requisito -> riga non e' piu' quella che il file mostra")
        self.assertEqual("NO-GO", g["autorizzazione"])

    def test_QUA_009_un_file_dell_artefatto_cambiato_dopo_il_caricamento_e_un_errore(self):
        art = prepara_artefatti(self.pre, os.path.join(self.t, "art"))
        open(os.path.join(art, cp.ARTEFATTO_DI["qualifica-windows"], "win", "log.txt"), "a").write("riga aggiunta dopo il caricamento\n")   # the aggregator recomputes the digest and finds it different
        alb = self.copia(self.pre["albero"], "evidence_art")
        run, prob = cp.assembla(alb, VERSIONE, art, {j: "success" for j in ("qualifica-linux", "qualifica-windows", "qualifica-evidenze", ep.JOB_INDIPENDENTE)}, RADICE, f=fatti(), ammetti_sintetico=True)
        g, rap, ctx = self.g00(alb)
        self.assertTrue(any("ALTERATO" in e for e in ctx.ci["errori"]), ctx.ci["errori"])
        self.assertEqual("NO-GO", g["autorizzazione"])

    def test_QUA_009_il_limite_onesto_e_scritto_nei_programmi_e_nei_documenti(self):
        for nome in ("ci_provenienza.py", "evidenze_portabili.py"):
            self.assertIn("authentic", open(os.path.join(AQUI, nome), encoding="utf-8").read().lower(), nome)
        doc = open(os.path.join(RADICE, "docs", "RAPPORTO_CI.md"), encoding="utf-8").read()
        self.assertIn("Come verificare che la corsa sia vera", doc)
        self.assertIn("gh run view", doc)

    # QUA-010 · requisito statico correttamente rivalutato
    def test_QUA_010_un_requisito_statico_che_non_regge_e_REQUIREMENT_FAIL_e_si_rivaluta_a_PASS(self):
        statici = sorted(i for i, e in DIAGNOSTICI.items() if i.startswith("CI-") and isinstance(e.get("prova_limitata"), dict) and e["prova_limitata"].get("requisito_provato"))
        self.assertEqual(8, len(statici))
        for cid in statici[:3]:
            with self.subTest(id=cid):
                passi = passi_dal_modello(0, stato_forzato={("Puro test_ci_v04432", cid): "FAIL"})
                pre = costruisci_pre_albero("statico_%s" % cid, passi=passi)
                gates, rap, ctx = valuta_albero(pre["albero"], pre)
                g = gates["G00"]
                self.assertNotEqual("PASS", stato_di(g, cid), cid)
                self.assertEqual("NO-GO", g["autorizzazione"])
        ok = valuta_albero(GATE["pre"]["albero"], GATE["pre"])[0]["G00"]
        for cid in statici:
            self.assertEqual(("PASS", "REQUIREMENT_PASS"), (stato_di(ok, cid), requisito_di(ok, cid)), cid)

    def test_QUA_010_il_file_del_flusso_di_lavoro_vero_passa_le_venti_prove_statiche(self):
        try:
            import yaml  # noqa: F401
        except ImportError:
            self.skipTest("NOT_RUN: serve PyYAML (tools/requirements-ci.txt)")
        r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "test_ci_v04432.py")], capture_output=True, text=True, timeout=300)
        self.assertEqual(0, r.returncode, (r.stdout + r.stderr)[-1500:])
        for k in range(1, 21):
            self.assertRegex(r.stdout, r"CI-%03d PASS" % k)

    # QUA-011 · invalidazione dopo modifica dei sorgenti
    def test_QUA_011_un_sorgente_cambiato_dopo_la_corsa_invalida_i_dodici_e_l_altra_macchina(self):
        gates, rap, ctx = valuta_albero(GATE["completo"], self.pre, hash_="9" * 64)
        self.assertIn("hash", ctx.ci["invalidata"])
        self.assertEqual({i: "INVALIDATED" for i in DINAMICI}, {i: v["stato"] for i, v in ctx.ci["per_id"].items()})
        self.assertFalse(ctx.ci["indipendente_ok"])
        self.assertEqual("NO-GO", gates["G00"]["autorizzazione"])

    def test_QUA_011_un_flusso_di_lavoro_cambiato_dopo_la_corsa_invalida_i_dodici(self):
        gates, rap, ctx = valuta_albero(GATE["completo"], self.pre, workflow="8" * 64)
        self.assertIn("workflow", ctx.ci["invalidata"])
        self.assertEqual({i: "INVALIDATED" for i in DINAMICI}, {i: v["stato"] for i, v in ctx.ci["per_id"].items()})
        self.assertEqual("NO-GO", gates["G00"]["autorizzazione"])

    def test_QUA_011_il_flusso_di_lavoro_non_leggibile_non_prova_nulla(self):
        ctx = vr.Contesto(RM, vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP)), True, None, *ep.carica_diagnostici(DIAG_PATH), True)
        with sintetico_ammesso():
            vr.carica_evidenze_portabili(GATE["completo"], IDS, ctx, VERSIONE, self.pre["hash"], None)
        self.assertEqual({i: "NOT_RUN" for i in DINAMICI}, {i: v["stato"] for i, v in ctx.ci["per_id"].items()})

    def test_QUA_011_il_commit_non_dichiarato_dalle_evidenze_non_lega_la_corsa(self):
        pre = costruisci_pre_albero("senza_commit", commit=COMMIT)
        prov = jl(os.path.join(pre["albero"], "provenance.json"))
        self.assertEqual(COMMIT, prov["git_commit"])

    # QUA-012 · assenza di blocchi permanenti artificiali
    def test_QUA_012_con_la_baseline_come_la_stampa_quella_vera_ogni_motivo_di_NO_GO_e_un_prerequisito_esterno(self):
        passi = passi_dal_modello(21)
        pre = costruisci_pre_albero("modello_reale", passi=passi, con_windows=False, con_pacchetto=False)
        gates, rap, ctx = valuta_albero(pre["albero"], pre)
        g = gates["G00"]
        self.assertEqual("NO-GO", g["autorizzazione"])
        esterni, non_esterni = ar.classifica_blocchi(RM, g)
        self.assertEqual([], non_esterni, "motivi che nessun prerequisito esterno spiega: sarebbero blocchi permanenti artificiali")
        self.assertEqual({"EXT-CORSA", "EXT-GITHUB", "EXT-ALTRA-MACCHINA", "EXT-WINDOWS", "EXT-GEOPACKAGE"}, set(esterni), esterni)   # EXT-CORSA: the package of the sources (G00-C01) is a step of the run, not of GitHub
        # the ordinary ids of the real baseline are NOT among the reasons
        dei_passi = [m.split(":")[0].split(" ")[0] for m in g["motivi"]]
        for cid in ("MAT-010", "MAT-012", "MAT-013", "DB-001", "DB-002", "DB-010", "DB-016", "DB-020", "SEC-015", "QUA-001", "UX-001"):
            self.assertNotIn(cid, dei_passi, cid)
        # what stays is exactly: the package and Windows (absent here), the 21 skips (G00-C04), the 12 CI requirements and «another machine»
        self.assertEqual({"G00-C01", "G00-C02", "G00-C04", "G00-C06", "DB-019", "EVD-014"} | set(DINAMICI) | set(ALTRA_MACCHINA), set(dei_passi))

    def test_QUA_012_con_Windows_e_il_pacchetto_restano_solo_i_dodici_l_altra_macchina_e_gli_skip(self):
        passi = passi_dal_modello(21)
        pre = costruisci_pre_albero("modello_reale_win", passi=passi)
        gates, rap, ctx = valuta_albero(pre["albero"], pre)
        g = gates["G00"]
        esterni, non_esterni = ar.classifica_blocchi(RM, g)
        self.assertEqual([], non_esterni)
        self.assertEqual({"EXT-GITHUB", "EXT-ALTRA-MACCHINA", "EXT-GEOPACKAGE"}, set(esterni), esterni)
        dei_passi = {m.split(":")[0].split(" ")[0] for m in g["motivi"]}
        self.assertEqual({"G00-C04"} | set(DINAMICI) | set(ALTRA_MACCHINA), dei_passi)

    def test_QUA_012_con_la_corsa_e_senza_skip_G00_e_GO_e_con_i_21_skip_resta_solo_G00_C04(self):
        passi = passi_dal_modello(21)
        pre = costruisci_pre_albero("modello_reale_skip", passi=passi)
        radice = costruisci_con_ci(pre, "modello_skip")
        gates, rap, ctx = valuta_albero(radice, pre)
        g = gates["G00"]
        self.assertEqual({"G00-C04"}, {m.split(":")[0].split(" ")[0] for m in g["motivi"]}, g["motivi"])
        self.assertEqual("NO-GO", g["autorizzazione"])
        esterni, non_esterni = ar.classifica_blocchi(RM, g)
        self.assertEqual({"EXT-GEOPACKAGE": ["G00-C04"]}, esterni)
        self.assertEqual([], non_esterni)
        self.assertEqual("SKIP", g["controlli"]["G00-C04"]["stato"])
        self.assertFalse(g["controlli"]["G00-C04"]["soddisfatto"])   # and nothing here approves the 20 critical skips

    def test_QUA_012_nessun_dato_chiede_una_prova_che_nessun_passo_stampa(self):
        """For every id of the real baseline: the FIRST registry entry that matches it (the rule of the verifier) lists mandatory steps, and each of them must be a step that REALLY printed the id (the table of the real log)."""
        reg = [v for v in RM["registro_passi"] if v.get("piattaforma", "linux") == "linux"]
        mancano = []
        for cid in sorted(MODELLO):
            voce = next((v for v in reg if re.fullmatch(v["id"], cid)), None)
            if voce is None or cid == "SEC-015":   # SEC-015 is proved, since 0.4.43.3, by the tool tests (checked below); in the 0.4.43.2 log only the product suite printed it, as NOT_RUN
                continue
            for obb in voce["obbligatori"]:
                if obb in ("verifica_pacchetto",):
                    continue
                if not any(re.fullmatch(obb, p) and s is not None for p, s in MODELLO[cid].items()):
                    mancano.append((cid, obb))
        self.assertEqual([], mancano[:10], "il registro esige che un passo stampi un id che il passo vero non stampa")
        nomi = passi_dello_script(SCRIPT)
        for v in reg:
            for rx in v["obbligatori"]:
                if rx != "verifica_pacchetto":
                    self.assertTrue(any(re.fullmatch(rx, n) for n in nomi), rx)
        # the ids that did not exist in 0.4.43.2 and are required now are printed by a step that the baseline runs and that this repository owns
        for cid, passo in (("SEC-015", "Puro test_evidenze_v04432"), ("QUA-001", "Puro test_ci_v04433")):
            voce = next(v for v in reg if re.fullmatch(v["id"], cid))
            self.assertTrue(any(re.fullmatch(rx, passo) for rx in voce["obbligatori"]), cid)
            self.assertIn(passo, nomi)

    def test_QUA_012_nessun_requisito_diagnostico_e_senza_una_via_per_sbloccarsi(self):
        # every entry of the data that is limited (an UNKNOWN that blocks GO) names HOW it is unblocked: `sblocco` is altra_macchina or provenienza_ci, or the requirement is proved (requisito_provato)
        for e in json.load(open(DIAG_PATH, encoding="utf-8"))["diagnostici"]:
            pl = e.get("prova_limitata")
            if isinstance(pl, dict):
                self.assertTrue(pl.get("requisito_provato") or pl.get("sblocco") in ep.SBLOCCHI, e["id"])
                if pl.get("sblocco") == "provenienza_ci":
                    self.assertTrue(set(pl["job_richiesti"]) <= set(ep.JOB_QUALIFICA), e["id"])
        self.assertEqual(12, len(DINAMICI))
        self.assertEqual(["EVD-001", "REG-020"], ALTRA_MACCHINA)

    def test_QUA_012_gli_skip_non_si_approvano_da_soli_e_restano_21_con_20_critici(self):
        sk = vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP))
        self.assertEqual(21, len(sk))
        self.assertEqual(20, sum(1 for s in sk.values() if s.get("classificazione") == "critico") if isinstance(sk, dict) else sum(1 for s in sk if s.get("classificazione") == "critico"))


def cli(*argv, env=None, cwd=None):
    """A tools/ci_provenienza.py command run AS A PROGRAM (what the workflow does), with a controlled GitHub environment. Returns (exit code, output)."""
    e = {"PATH": os.environ.get("PATH", ""), "HOME": os.environ.get("HOME", "/tmp"), "PYTHONDONTWRITEBYTECODE": "1"}
    e.update(env or {})
    r = subprocess.run([sys.executable, "-B", "-I", os.path.join(AQUI, "ci_provenienza.py")] + list(argv), capture_output=True, text=True, timeout=300, env=e, cwd=cwd or RADICE)
    return r.returncode, r.stdout + r.stderr


def ambiente_github(commit, runner_os="Linux", ambiente="github-hosted"):
    return {"GITHUB_RUN_ID": RUN_ID, "GITHUB_RUN_ATTEMPT": TENTATIVO, "GITHUB_REPOSITORY": "proprietario/swissfm", "GITHUB_SHA": commit, "GITHUB_EVENT_NAME": "workflow_dispatch", "GITHUB_REF": "refs/heads/main",
            "GITHUB_WORKFLOW": "Build", "GITHUB_WORKFLOW_REF": "proprietario/swissfm/.github/workflows/build-net10.yml@refs/heads/main", "RUNNER_OS": runner_os, "RUNNER_ENVIRONMENT": ambiente, "RUNNER_NAME": "GitHub Actions 7"}


def deposito_git(dest):
    """A real git repository with the workflow file committed: the checkout the proofs `commit` and `pulito` look at. Returns (folder, HEAD)."""
    os.makedirs(os.path.join(dest, ".github", "workflows"))
    shutil.copyfile(FILE_WORKFLOW, os.path.join(dest, ".github", "workflows", "build-net10.yml"))
    open(os.path.join(dest, "a.txt"), "w").write("x\n")
    g = {"PATH": os.environ.get("PATH", ""), "HOME": dest, "GIT_AUTHOR_NAME": "t", "GIT_AUTHOR_EMAIL": "t@example.org", "GIT_COMMITTER_NAME": "t", "GIT_COMMITTER_EMAIL": "t@example.org"}
    for c in (["init", "-q"], ["add", "-A"], ["commit", "-q", "-m", "prova"]):
        subprocess.run(["git"] + c, cwd=dest, env=g, check=True, capture_output=True)
    return dest, subprocess.run(["git", "rev-parse", "HEAD"], cwd=dest, env=g, check=True, capture_output=True, text=True).stdout.strip()


class TestProveDelFlusso(Base):
    """The programs the workflow runs (tools/ci_provenienza.py prova|job|assembla), run as programs here: each proof really checks something, a FAIL is written (exit 1) and never turned into a PASS."""

    def setUp(self):
        super().setUp()
        self.repo, self.head = deposito_git(os.path.join(self.t, "repo"))
        self.env = ambiente_github(self.head)
        self.cj = os.path.join(self.t, "ci_job")

    def prova(self, nome, *extra, env=None, job="qualifica-linux", cwd=None):
        return cli("prova", self.cj, nome, "--job", job, "--versione", VERSIONE, *extra, env=env or self.env, cwd=cwd or self.repo)

    def righe(self):
        return open(os.path.join(self.cj, "ci_prove.txt"), encoding="utf-8").read().split("\n")

    def test_canarino_commit_sessione_e_pulito_passano_in_un_checkout_pulito(self):
        for nome, cid in (("canarino", "CI-006"), ("sessione", "CI-019"), ("commit", "CI-012"), ("pulito", "CI-020")):
            rc, o = self.prova(nome, "--radice", self.repo)
            self.assertEqual(0, rc, (nome, o))
            self.assertRegex(o, r"CI_PROVA %s qualifica-linux PASS" % cid)
        righe, prob = ep.righe_di_prova_ci("\n".join(self.righe()), "qualifica-linux")
        self.assertEqual([], prob)
        self.assertEqual(["CI-006", "CI-012", "CI-019", "CI-020"], sorted(r[1] for r in righe))
        for r in righe:
            self.assertEqual(SESSIONE, r[4]["sessione"])
            self.assertEqual(self.head, r[4]["commit"])

    def test_un_commit_diverso_un_file_estraneo_e_un_runner_non_ospitato_danno_FAIL_con_uscita_1(self):
        rc, o = self.prova("commit", "--radice", self.repo, env=ambiente_github(ALTRO_COMMIT))
        self.assertEqual(1, rc, o)
        self.assertIn("CI_PROVA CI-012 qualifica-linux FAIL", o)
        rc, o = self.prova("pulito", "--radice", self.repo, env=ambiente_github(self.head, ambiente="self-hosted"))
        self.assertEqual(1, rc, o)
        self.assertIn("CI_PROVA CI-020 qualifica-linux FAIL", o)
        open(os.path.join(self.repo, "estraneo.txt"), "w").write("x")
        rc, o = self.prova("pulito", "--radice", self.repo)
        self.assertEqual(1, rc, o)
        os.remove(os.path.join(self.repo, "estraneo.txt"))
        open(os.path.join(self.repo, "a.txt"), "a").write("modificato\n")
        rc, o = self.prova("commit", "--radice", self.repo)
        self.assertEqual(1, rc, "un file tracciato modificato: l'albero non e' quello del commit")
        # a FAIL line is in the file: it is never replaced by a later PASS (the verifier says FAIL when any line of the id says FAIL)
        self.assertTrue(any(r.startswith("CI_PROVA CI-012 qualifica-linux FAIL") for r in self.righe()))
        env_vuoto = {k: v for k, v in self.env.items() if k != "GITHUB_RUN_ID"}
        rc, o = self.prova("sessione", env=env_vuoto)
        self.assertEqual(1, rc, "senza identificativo di corsa la sessione non e' provata")

    def test_baseline_windows_e_log_caricati(self):
        pre = GATE["pre"]
        d = os.path.join(os.path.dirname(pre["albero"]), "baseline", os.listdir(os.path.join(os.path.dirname(pre["albero"]), "baseline"))[0])
        rc, o = self.prova("baseline", "--cartella", d, "--hash", pre["hash"])
        self.assertEqual(0, rc, o)
        self.assertIn("CI_PROVA CI-009 qualifica-linux PASS", o)
        self.assertIn("CI_PROVA CI-010 qualifica-linux PASS", o)
        rc, o = self.prova("windows", "--cartella", pre["windows"], "--hash", pre["hash"], job="qualifica-windows")
        self.assertEqual(0, rc, o)
        self.assertIn("CI_PROVA CI-011 qualifica-windows PASS", o)
        rc, o = self.prova("log-caricati", "--cartelle", d)
        self.assertEqual(0, rc, o)
        vuota = os.path.join(self.t, "vuota")
        os.makedirs(vuota)
        rc, o = self.prova("log-caricati", "--cartelle", vuota)
        self.assertEqual(1, rc, "una cartella di log vuota al momento del caricamento")
        self.assertIn("CI_PROVA CI-007 qualifica-linux FAIL", o)
        rc, o = self.prova("baseline", "--cartella", vuota)
        self.assertEqual(1, rc, o)
        self.assertIn("CI-010 qualifica-linux FAIL", o)
        rc, o = self.prova("windows", "--cartella", vuota, job="qualifica-windows")
        self.assertEqual(1, rc, o)

    def test_pacchetto_versione_nogo_e_indipendente(self):
        pre = GATE["pre"]
        rc, o = self.prova("pacchetto", "--zip", pre["zip"], job="qualifica-evidenze")
        self.assertEqual(0, rc, o)
        self.assertIn("CI_PROVA CI-018 qualifica-evidenze PASS", o)
        rc, o = self.prova("pacchetto", "--zip", os.path.join(self.t, "non_esiste.zip"), job="qualifica-evidenze")
        self.assertEqual(1, rc, o)
        rc, o = self.prova("versione", "--albero", pre["albero"], job="qualifica-evidenze")
        self.assertEqual(0, rc, o)
        self.assertIn("CI_PROVA CI-015 qualifica-evidenze PASS", o)
        rc, o = self.prova("nogo", "--radice", RADICE, job="qualifica-evidenze")
        self.assertEqual(0, rc, o)
        self.assertIn("CI_PROVA CI-014 qualifica-evidenze PASS", o)
        # the independent verification: the evidence zip as `python -m zipfile -c evidence_zip/evidenze.zip evidence` makes it («evidence/...» one folder down)
        zdir = os.path.join(self.t, "zdir")
        os.makedirs(os.path.join(zdir, "evidence_zip"))
        shutil.copytree(pre["albero"], os.path.join(zdir, "evidence"))
        r = subprocess.run([sys.executable, "-B", "-I", "-m", "zipfile", "-c", "evidence_zip/evidenze.zip", "evidence"], cwd=zdir, capture_output=True, text=True)
        self.assertEqual(0, r.returncode, r.stderr)
        rc, o = self.prova("indipendente", "--zip", pre["zip"], "--zip-evidenze", os.path.join(zdir, "evidence_zip", "evidenze.zip"), job=ep.JOB_INDIPENDENTE)
        self.assertEqual(0, rc, o)
        self.assertIn("CI_PROVA INDIPENDENTE verifica-indipendente PASS", o)
        self.assertIn("host=%s" % ep.host_hash(), o)
        self.assertEqual(ep.sha256_file(os.path.join(pre["albero"], "manifest_sha256.json")), ep.sha256_file(os.path.join(self.cj, "manifest_albero_verificato.json")))
        # an evidence zip that has been changed after the manifest was written is a FAIL
        z2 = os.path.join(self.t, "manomesso.zip")
        import zipfile
        with zipfile.ZipFile(os.path.join(zdir, "evidence_zip", "evidenze.zip")) as zi, zipfile.ZipFile(z2, "w") as zo:
            for it in zi.infolist():
                b = zi.read(it.filename)
                zo.writestr(it.filename, b + b" " if it.filename.endswith("linux/build_linux.json") else b)
        cj2 = os.path.join(self.t, "ci_job2")
        rc, o = cli("prova", cj2, "indipendente", "--job", ep.JOB_INDIPENDENTE, "--versione", VERSIONE, "--zip", pre["zip"], "--zip-evidenze", z2, env=self.env, cwd=self.repo)
        self.assertEqual(1, rc, o)
        self.assertIn("CI_PROVA INDIPENDENTE verifica-indipendente FAIL", o)

    def test_una_corsa_scritta_con_i_comandi_veri_ha_il_formato_che_il_verificatore_legge_ma_la_coerenza_non_e_autenticita(self):
        """The whole chain with the real commands (prova, job, assembla) in a simulated GitHub environment: every file has the format the verifier reads and the 12 requirements come out PASS. On ONE machine the independent job
        is NOT another machine (same host hash): «another machine» stays unproved. And a coherent record written by anybody is accepted as coherent: that is the stated limit (authenticity = verify the run on GitHub)."""
        pre = costruisci_pre_albero("chain", commit=self.head)
        art = os.path.join(self.t, "art")
        h = pre["hash"]
        base_dir = os.path.join(os.path.dirname(pre["albero"]), "baseline")
        d = os.path.join(base_dir, os.listdir(base_dir)[0])
        zip_ev = os.path.join(self.t, "zev", "evidence_zip")
        os.makedirs(zip_ev)
        shutil.copytree(pre["albero"], os.path.join(self.t, "zev", "evidence"))
        subprocess.run([sys.executable, "-B", "-I", "-m", "zipfile", "-c", "evidence_zip/evidenze.zip", "evidence"], cwd=os.path.join(self.t, "zev"), check=True, capture_output=True)

        def job(jid, prove, radici, extra_files=None):
            base = os.path.join(art, cp.ARTEFATTO_DI[jid])
            os.makedirs(os.path.join(base, radici[0]))
            if radici[0] == "g00":   # the artifact holds the logs the tree holds (H-3): the baseline folder as the workflow stages it, the Windows folder
                shutil.copytree(os.path.join(pre["albero"], "linux", "log"), os.path.join(base, "g00", "g00_chain"))
            elif radici[0] == "win":
                shutil.rmtree(os.path.join(base, "win"))
                shutil.copytree(os.path.join(pre["albero"], "windows", "log"), os.path.join(base, "win"))
            else:
                open(os.path.join(base, radici[0], "log.txt"), "w").write("log %s\n" % jid)
            cj = os.path.join(base, "ci_job")
            os.makedirs(cj)
            env = ambiente_github(self.head, runner_os=ep.OS_DEL_JOB[jid])
            for nome, extra in prove:
                rc, o = cli("prova", cj, nome, "--job", jid, "--versione", VERSIONE, "--hash", h, *extra, env=env, cwd=self.repo)
                self.assertEqual(0, rc, (jid, nome, o))
            rc, o = cli("job", cj, "--job", jid, "--conclusione", "success", "--artefatto", cp.ARTEFATTO_DI[jid], "--base", base, "--radice", self.repo, "--radici", *radici, env=env, cwd=self.repo)
            self.assertEqual(0, rc, o)

        comuni_ = [("commit", ["--radice", self.repo]), ("sessione", []), ("canarino", [])]
        job("qualifica-linux", comuni_ + [("pulito", ["--radice", self.repo]), ("baseline", ["--cartella", d]), ("log-caricati", ["--cartelle", os.path.join(art, "qualifica-linux-log", "g00")])], ["g00"])
        job("qualifica-windows", comuni_ + [("pulito", ["--radice", self.repo]), ("windows", ["--cartella", pre["windows"]]), ("log-caricati", ["--cartelle", os.path.join(art, "qualifica-windows-log", "win")])], ["win"])
        job("qualifica-evidenze", [("commit", ["--radice", self.repo]), ("sessione", []), ("aggregazione", ["--artefatti", art]), ("nogo", ["--radice", RADICE]), ("versione", ["--albero", pre["albero"]]),
                                   ("pacchetto", ["--zip", pre["zip"]])], ["evidence"])
        job(ep.JOB_INDIPENDENTE, [("indipendente", ["--zip", pre["zip"], "--zip-evidenze", os.path.join(self.t, "zev", "evidence_zip", "evidenze.zip"), "--log", os.path.join(art, "verifica-indipendente-log", "verifica", "log.txt")])], ["verifica"])
        albero = self.copia(pre["albero"], "evidence_chain")
        rc, o = cli("assembla", albero, "--versione", VERSIONE, "--artefatti", art, "--radice", self.repo, "--esito", "qualifica-linux=success", "qualifica-windows=success", "qualifica-evidenze=success", "verifica-indipendente=success",
                    env=self.env, cwd=self.repo)
        self.assertEqual(0, rc, o)
        run = jl(os.path.join(albero, "ci", "ci_run.json"))
        self.assertFalse(run["sintetico"])
        self.assertEqual(SESSIONE, run["sessione"])
        self.assertEqual({"qualifica-linux", "qualifica-windows", "qualifica-evidenze", "verifica-indipendente"}, {j["id"] for j in run["jobs"]})
        ci = ep.valuta_ci(albero, DIAGNOSTICI, VERSIONE, h, self.head, SESSIONE, h, ep.sha256_file(os.path.join(self.repo, ".github", "workflows", "build-net10.yml")),
                          {"hash_baseline": ep.host_hash(), "hash_raccolta": ep.host_hash()})
        self.assertEqual([], ci["errori"])
        self.assertEqual({i: "PASS" for i in DINAMICI}, {i: v["stato"] for i, v in ci["per_id"].items()}, {i: v["motivo"] for i, v in ci["per_id"].items() if v["stato"] != "PASS"})
        self.assertFalse(ci["indipendente_ok"])
        self.assertIn("stessa", ci["indipendente_motivo"])
        self.assertEqual([], ep.verifica_albero(albero, VERSIONE)["errori"])

    def test_job_e_assembla_rifiutano_gli_argomenti_sbagliati_senza_traccia_dello_stack(self):
        for argv in (["job", self.cj], ["job", self.cj, "--job", "j", "--conclusione", "forse", "--artefatto", "a", "--base", self.t, "--radici", "x"], ["assembla", self.t], ["prova", self.cj, "inesistente", "--job", "j"], ["prova"], []):
            rc, o = cli(*argv)
            self.assertIn(rc, (2,), (argv, o))
            self.assertNotIn("Traceback", o)


class TestDecisione(Base):
    def test_il_testo_di_decisione_distingue_le_quattro_cose_e_dice_lo_stato_di_G00(self):
        passi = passi_dal_modello(21)
        pre = costruisci_pre_albero("decisione", passi=passi, con_windows=False, con_pacchetto=False)
        gates, rap, ctx = valuta_albero(pre["albero"], pre)
        dec = ar.decisione_fase_successiva(RM, {"G00": gates["G00"]}, ["G00"], [])[0]
        self.assertEqual({"implementato", "verificato_da_test", "qualificato_da_evidenza_reale", "approvato"}, set(dec["distinzione"]))
        self.assertIsNone(dec["distinzione"]["implementato"]["valore"])
        self.assertTrue(dec["distinzione"]["verificato_da_test"]["valore"])
        self.assertFalse(dec["distinzione"]["qualificato_da_evidenza_reale"]["valore"])
        self.assertFalse(dec["distinzione"]["approvato"]["valore"])
        self.assertIn("G00: NO-GO", dec["stato_esplicito"])
        self.assertEqual([], dec["blocchi_non_esterni"])
        self.assertEqual({"EXT-CORSA", "EXT-GITHUB", "EXT-ALTRA-MACCHINA", "EXT-WINDOWS", "EXT-GEOPACKAGE"}, {p["id"] for p in dec["prerequisiti_esterni"]})
        stato = {"gate": {"G00": gates["G00"]}, "decisione_fase_successiva": [dec]}
        self.assertIn("quattro cose distinte", " ".join(x for x in [vr_decisione_testo(gates, dec)]))

    def test_con_l_evidenza_completa_il_testo_dice_GO_ma_non_approvato(self):
        gates, rap, ctx = valuta_albero(GATE["completo"], self.pre)
        dec = ar.decisione_fase_successiva(RM, {"G00": gates["G00"]}, ["G00"], [])[0]
        self.assertIn("G00: GO", dec["stato_esplicito"])
        self.assertTrue(dec["distinzione"]["qualificato_da_evidenza_reale"]["valore"])
        self.assertFalse(dec["distinzione"]["approvato"]["valore"], "nessuno strumento approva: la firma e' del proprietario")
        self.assertEqual({}, dec["blocchi_esterni"])
        self.assertEqual([], dec["prerequisiti_esterni"])


def vr_decisione_testo(gates, dec):
    """The text of docs/GATE_G00_DECISION.md the verifier writes for this evaluation (the section added in 0.4.43.3)."""
    stato = {"generato": "2026-01-01T00:00:00Z", "versione_valutata": VERSIONE, "hash_sorgente_valutato": "0" * 64, "hash_sorgente_fonte": "prova", "modo": "strict", "roadmap": {"file": "r", "sha256": "0" * 64, "dentro_l_albero_valutato": True},
             "registro_skip": {"file": "s", "sha256": "0" * 64, "dentro_l_albero_valutato": True}, "limite_delle_evidenze": "prova",
             "approvazioni": {"nota": "n", "valide": [], "rifiutate": [], "limite": "l"}, "gate": {"G00": dict(gates["G00"], titolo="G00")}, "decisione_fase_successiva": [dec]}
    return vr.scrivi_decisione(stato, "G00", None)


# ------------------------------------------------------------------------------------------------------------------------------ v0.4.43.3 (qualification tools): the official criteria are judged on the evidence of the run, whatever its origin
UFFICIALI = ["G00-C0%d" % k for k in range(1, 9)]
REGEX_CI = r"CI-0(?:06|07|09|10|11|12|13|14|15|18|19|20)"


def passi_con(nr=(), fail=()):
    """The modelled baseline (passi_dal_modello) with some steps NOT_RUN (the environment lacks what they need: exit 2) or FAIL. `nr`/`fail`: step names or prefixes."""
    out = []
    for n, st, c in passi_dal_modello(21):
        if any(n == x or n.startswith(x) for x in fail):
            out.append((n, "FAIL", ["FAIL passo di prova"]))
        elif any(n == x or n.startswith(x) for x in nr):
            out.append((n, "NOT_RUN", ["NOT_RUN: ambiente mancante"]))
        else:
            out.append((n, st, c))
    return out


def stati_ufficiali(g):
    return {c: g["controlli"][c]["stato"] for c in UFFICIALI}


class TestQualificazioneLocale(Base):
    """Point 3 of the integration of 0.4.43.3: nothing in the data may make a criterion that could pass on a LOCAL run (Linux, no GitHub) depend on a CI provenance record."""

    def valuta_locale(self, nome, passi, **kw):
        pre = costruisci_pre_albero(nome, passi=passi, **kw)
        gates, rap, ctx = valuta_albero(pre["albero"], pre)
        self.assertFalse(ctx.ci["presente"], "nessuna provenienza CI in una corsa locale")
        return gates, gates["G00"], ctx

    def test_QUA_012_corsa_locale_completa_Linux_con_pacchetto_C01_C03_C05_C07_C08_PASS_C02_C06_NOT_RUN_C04_SKIP_NO_GO_solo_per_motivi_esterni(self):
        gates, g, ctx = self.valuta_locale("locale_completa", passi_dal_modello(21), con_windows=False, con_pacchetto=True)
        st = stati_ufficiali(g)
        for c in ("G00-C01", "G00-C03", "G00-C05", "G00-C07", "G00-C08"):
            self.assertEqual("PASS", st[c], "%s deve poter passare in locale (Linux): %s" % (c, g["controlli"][c]["note"]))
        for c in ("G00-C02", "G00-C06"):   # Windows parts: NOT_RUN without a Windows log; the Linux half is proved
            self.assertEqual("NOT_RUN", st[c], c)
            self.assertEqual({"linux": "PASS", "windows": "NOT_RUN"}, g["controlli"][c]["per_piattaforma"], c)
        self.assertEqual("SKIP", st["G00-C04"])   # critical skips (the GeoPackage is absent): never approved by a tool
        self.assertFalse(g["controlli"]["G00-C04"]["soddisfatto"])
        self.assertEqual("NO-GO", g["autorizzazione"])
        esterni, non_esterni = ar.classifica_blocchi(RM, g)
        self.assertEqual([], non_esterni, "ogni motivo del NO-GO e' esterno")
        self.assertNotIn("EXT-CORSA", esterni, "la corsa c'e': nessun criterio ufficiale resta per mancanza di corsa")
        ufficiali_per = {k: sorted(i for i in v if i.startswith("G00")) for k, v in esterni.items()}
        self.assertEqual({"EXT-WINDOWS": ["G00-C02", "G00-C06"], "EXT-GEOPACKAGE": ["G00-C04"]}, {k: v for k, v in ufficiali_per.items() if v})
        self.assertEqual(set(DINAMICI), set(esterni["EXT-GITHUB"]), "GitHub serve ai soli dodici CI-nnn dinamici")
        self.assertEqual(set(ALTRA_MACCHINA), set(esterni["EXT-ALTRA-MACCHINA"]))
        self.assertEqual({"G00-C02", "G00-C06", "G00-C04", "DB-019", "EVD-014"} | set(DINAMICI) | set(ALTRA_MACCHINA), {m.split(":")[0].split(" ")[0] for m in g["motivi"]})

    def test_QUA_012_nessun_prerequisito_esterno_chiede_GitHub_per_un_criterio_ufficiale(self):
        pre = {p["id"]: p for p in RM["prerequisiti_esterni"]}
        for c in UFFICIALI:
            self.assertEqual([], [p for p in pre if any(re.fullmatch(rx, c) for rx in pre[p]["id_bloccati"]) and p == "EXT-GITHUB"], "%s non dipende dalla provenienza CI" % c)
        self.assertEqual([REGEX_CI], pre["EXT-GITHUB"]["id_bloccati"], "EXT-GITHUB blocca i soli CI-nnn dinamici")
        self.assertEqual({i for i in DINAMICI}, {i for i in DINAMICI if re.fullmatch(REGEX_CI, i)})
        self.assertFalse([p for p in pre if "G00-C05" in pre[p]["id_bloccati"]], "G00-C05 non legge le release precedenti")
        self.assertIn("NON richiede GitHub", pre["EXT-CORSA"]["perche_esterno"])
        self.assertIn("NON blocca i criteri ufficiali", pre["EXT-GITHUB"]["perche_esterno"])
        self.assertIn("Non serve GitHub", pre["EXT-ALTRA-MACCHINA"]["perche_esterno"])
        self.assertIn("Non serve GitHub", pre["EXT-REL-BASE"]["perche_esterno"])
        self.assertIn("0.4.43.2", pre["EXT-REL-BASE"]["titolo"])   # test_compat_v04433 (REG-006) reads the delivered 0.4.43.2
        self.assertEqual("EXT-CORSA", RM["prerequisiti_esterni"][0]["id"], "il primo prerequisito e' quello della corsa stessa (e' il punto di attribuzione quando la baseline non e' mai girata)")

    def test_QUA_012_gli_ambienti_che_mancano_lasciano_NOT_RUN_solo_i_criteri_che_li_esigono_e_non_sono_GitHub(self):
        browser = tuple("Browser " + b for b in ("browser_impostazioni_v04433", "browser_visiva_v04432", "browser_verdetto_v0442", "browser_collegare_v0441", "browser_grafici_v0440", "browser_analisi_v0439", "browser_uso_v0438",
                                                 "browser_correzioni_v0437", "browser_uso_v0436", "browser_uso_v0435", "browser_raccoglitore_v0434"))
        senza_rel = ("Python test_compat_v04431", "Python test_compat_v04432", "Python test_compat_v04433", "Python test_regressioni_v04431", "Python test_regressioni_v04432")
        casi = [("senza_rel_base", senza_rel, {"G00-C07"}), ("senza_chrome", browser, {"G00-C07"}), ("senza_root", ("Geo + archivio", "Python test_cybersecurity_v04432"), {"G00-C07", "G00-C08"})]
        for nome, nr, attesi in casi:
            gates, g, ctx = self.valuta_locale("amb_" + nome, passi_con(nr=nr), con_windows=False, con_pacchetto=True)
            st = stati_ufficiali(g)
            self.assertEqual({"G00-C01": "PASS", "G00-C03": "PASS", "G00-C05": "PASS"}, {c: st[c] for c in ("G00-C01", "G00-C03", "G00-C05")}, "%s: C05 non dipende dalle release precedenti" % nome)
            for c in ("G00-C07", "G00-C08"):
                self.assertEqual("NOT_RUN" if c in attesi else "PASS", st[c], (nome, c))
            esterni, non_esterni = ar.classifica_blocchi(RM, g)
            self.assertEqual([], non_esterni, nome)
            for c in attesi:
                self.assertIn(c, esterni["EXT-CORSA"], (nome, c))
                self.assertNotIn(c, esterni.get("EXT-GITHUB", []), "%s: un ambiente mancante non e' GitHub" % nome)

    def test_QUA_012_senza_pacchetto_G00_C01_e_NOT_RUN_ed_e_la_corsa_non_GitHub(self):
        gates, g, ctx = self.valuta_locale("locale_senza_pacchetto", passi_dal_modello(21), con_windows=False, con_pacchetto=False)
        self.assertEqual("NOT_RUN", g["controlli"]["G00-C01"]["stato"])
        esterni, non_esterni = ar.classifica_blocchi(RM, g)
        self.assertEqual({"EXT-CORSA": ["G00-C01"]}, {"EXT-CORSA": [i for i in esterni["EXT-CORSA"]]})
        self.assertNotIn("G00-C01", esterni["EXT-GITHUB"])

    def test_QUA_012_un_criterio_che_fallisce_non_e_mai_un_prerequisito_esterno(self):
        gates, g, ctx = self.valuta_locale("locale_fail", passi_con(fail=("Python test_base_v0443",)), con_windows=False, con_pacchetto=True)
        self.assertEqual("FAIL", g["controlli"]["G00-C07"]["stato"])
        self.assertEqual("FAIL", g["controlli"]["G00-C08"]["stato"])
        esterni, non_esterni = ar.classifica_blocchi(RM, g)
        self.assertIn("G00-C07", non_esterni)
        self.assertIn("G00-C08", non_esterni)
        self.assertTrue(all("G00-C07" not in v and "G00-C08" not in v for v in esterni.values()))
        dec = ar.decisione_fase_successiva(RM, {"G00": g}, ["G00"], [])[0]
        self.assertEqual("FAIL", dec["esito"])
        self.assertFalse(dec["quattro_voci"]["sviluppo_software"]["completato"])
        self.assertIn("G00-C07", dec["quattro_voci"]["sviluppo_software"]["testo"])


class TestTestoDiDecisione(Base):
    """Point 4: the text of the decision keeps apart software development / technical qualification / missing external prerequisites / actions required of the owner, and says G00 PASS | FAIL | BLOCKED | NOT_RUN."""
    ETICHETTE = ("SVILUPPO SOFTWARE:", "QUALIFICAZIONE TECNICA:", "PREREQUISITI ESTERNI MANCANTI:", "AZIONI RICHIESTE AL PROPRIETARIO:")

    def decisione(self, g, gid="G00", gates=None):
        gates = gates or {gid: g}
        return ar.decisione_fase_successiva(RM, gates, [gid], [])[0]

    def test_QUA_012_il_testo_dice_esplicitamente_NOT_RUN_e_le_quattro_voci_per_una_corsa_locale(self):
        pre = costruisci_pre_albero("testo_locale", passi=passi_dal_modello(21), con_windows=False, con_pacchetto=True)
        gates, rap, ctx = valuta_albero(pre["albero"], pre)
        dec = self.decisione(gates["G00"])
        self.assertEqual("NOT_RUN", dec["esito"])
        for e in self.ETICHETTE:
            self.assertIn(e, dec["stato_esplicito"], e)
        self.assertIn("Esito G00: NOT_RUN", dec["stato_esplicito"])
        self.assertTrue(dec["quattro_voci"]["sviluppo_software"]["completato"], "nessun motivo e' un difetto del codice")
        self.assertFalse(dec["quattro_voci"]["qualificazione_tecnica"]["completa"])
        self.assertIn("INCOMPLETA", dec["quattro_voci"]["qualificazione_tecnica"]["testo"])
        self.assertEqual({"EXT-WINDOWS", "EXT-GEOPACKAGE", "EXT-ALTRA-MACCHINA", "EXT-GITHUB"}, {m["id"] for m in dec["quattro_voci"]["prerequisiti_esterni_mancanti"]["elenco"]})
        az = dec["quattro_voci"]["azioni_proprietario"]["elenco"]
        self.assertEqual(len(dec["prerequisiti_esterni"]) + 1, len(az))
        self.assertIn("firmare la decisione formale", az[-1])
        # the written document: the section, the outcome in one of the four words, the four statements apart
        testo = vr_decisione_testo(gates, dec)
        self.assertIn("## Esito e stato di G00", testo)
        self.assertRegex(testo, r"\*\*Esito G00: (PASS|FAIL|BLOCKED|NOT_RUN)\*\*")
        self.assertIn("**Esito G00: NOT_RUN**", testo)
        for voce in ("**Sviluppo software**", "**Qualificazione tecnica**", "**Prerequisiti esterni mancanti**", "**Azioni richieste al proprietario**"):
            self.assertIn(voce, testo)
        self.assertIn("quattro cose distinte", testo)

    def test_QUA_012_l_esito_e_sempre_una_delle_quattro_parole(self):
        pre = costruisci_pre_albero("testo_esiti", passi=passi_dal_modello(21), con_windows=False, con_pacchetto=True)
        gates, rap, ctx = valuta_albero(pre["albero"], pre)
        # BLOCKED: G01 depends on G00 that is not PASS
        self.assertEqual("BLOCKED", gates["G01"]["stato"])
        dec = ar.decisione_fase_successiva(RM, gates, ["G01"], [])[0]
        self.assertEqual("BLOCKED", dec["esito"])
        self.assertIn("Esito G01: BLOCKED", dec["stato_esplicito"])
        # GO with the complete evidence: PASS, development completed, qualification complete, nothing missing, only the signature
        gp, _r, _c = valuta_albero(GATE["completo"], self.pre)
        dec = self.decisione(gp["G00"])
        self.assertEqual("PASS", dec["esito"])
        self.assertTrue(dec["quattro_voci"]["sviluppo_software"]["completato"])
        self.assertTrue(dec["quattro_voci"]["qualificazione_tecnica"]["completa"])
        self.assertEqual([], dec["quattro_voci"]["prerequisiti_esterni_mancanti"]["elenco"])
        self.assertEqual(1, len(dec["quattro_voci"]["azioni_proprietario"]["elenco"]))
        self.assertIn("Esito G00: PASS", dec["stato_esplicito"])
        # SKIP and INVALIDATED prove nothing: NOT_RUN, said with the real state
        for stato in ("SKIP", "INVALIDATED", "NOT_RUN"):
            self.assertEqual("NOT_RUN", ar.esito_esplicito({"stato": stato}), stato)
        for stato in ("PASS", "FAIL", "BLOCKED"):
            self.assertEqual(stato, ar.esito_esplicito({"stato": stato}), stato)
        d2 = ar.decisione_fase_successiva(RM, {"G00": dict(gp["G00"], stato="SKIP", autorizzazione="NO-GO", motivi=["G00-C04: SKIP - x"], esito_tecnico="SKIP")}, ["G00"], [])[0]
        self.assertEqual("NOT_RUN", d2["esito"])
        self.assertIn("stato SKIP non prova il gate", d2["stato_esplicito"])

    def test_QUA_012_la_riga_della_riga_di_comando_stampa_esito_e_le_quattro_voci(self):
        pre = costruisci_pre_albero("testo_cli", passi=passi_dal_modello(21), con_windows=False, con_pacchetto=True)
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
            rc = vr.main(["--evidenze", pre["albero"], "--albero", pre["sorgenti"], "--versione", VERSIONE, "--gate", "G00", "--no-scrivi"])
        out = buf.getvalue()
        self.assertEqual(0, rc, out[-600:])   # not --strict: the exit code is about the files, the text is the same
        self.assertNotIn("Traceback", out)
        self.assertRegex(out, r"(?m)^Esito G00: (PASS|FAIL|BLOCKED|NOT_RUN)$")
        for e in ("Sviluppo software:", "Qualificazione tecnica:", "Prerequisiti esterni mancanti:", "Azione richiesta al proprietario:"):
            self.assertIn(e, out)


class TestPassiFalliti(Base):
    """v0.4.43.3 correction cycle 1 (H-2): the verifier never ignores a failed step of the baseline. Any exit code other than 0 and 2 in esiti.tsv fails the checks the step belongs to; a failed step no registry entry
    claims makes the run «con passi falliti» (G00 never GO); only a step registered in the data as non blocking, WITH a reason, is left out. (Probe s10 of the audit: complete evidence + two exit-1 steps was GO.)"""

    def valuta(self, nome, passi, rm=None, **kw):
        pre = costruisci_pre_albero(nome, passi=passi, **kw)
        if rm is None:
            gates, rap, ctx = valuta_albero(pre["albero"], pre)
            return gates["G00"], rap, ctx
        ctx = vr.Contesto(rm, vr.carica_skip_classificati(os.path.join(AQUI, vr.FILE_SKIP)), True, None, *ep.carica_diagnostici(DIAG_PATH), True)
        with sintetico_ammesso():
            evid, rap = vr.carica_evidenze_portabili(pre["albero"], IDS, ctx, VERSIONE, pre["hash"], workflow_sha())
            return vr.valuta(rm, evid, rap, pre["hash"], VERSIONE, None, {}, True, True, IDS, ctx.ci)["G00"], rap, ctx

    def test_H2_probe_s10_evidenza_completa_con_due_passi_a_uscita_1_e_NO_GO(self):
        nuovi = []
        for nome, st, corpo in passi_dal_modello(0):
            if nome in ("Puro test_strumenti_v04432", "REG431-020 baseline completa"):
                nuovi.append((nome, "FAIL", corpo))   # the evidence lines of the step stay PASS: only the exit code says FAILED
            else:
                nuovi.append((nome, st, corpo))
        pre = costruisci_pre_albero("h2_s10", passi=nuovi)
        alb = costruisci_con_ci(pre, "h2_s10_ci")
        esiti = open(os.path.join(alb, "linux", "log", "esiti.tsv")).read().split("\n")
        self.assertEqual(["Puro test_strumenti_v04432\t1", "REG431-020 baseline completa\t1"], [r for r in esiti if r.endswith("\t1")])
        gates, rap, ctx = valuta_albero(alb, pre)
        g = gates["G00"]
        self.assertNotEqual("GO", g["autorizzazione"])
        self.assertEqual("FAIL", g["stato"])
        self.assertTrue(any(m.startswith("PASSI-FALLITI: FAIL") and "REG431-020 baseline completa uscita 1" in m for m in g["motivi"]), g["motivi"][:6])
        self.assertTrue(any(m.startswith("RES-001") for m in g["motivi"]), "RES-001 e' provato dal passo fallito: e' FAIL")
        self.assertEqual("FAIL", g["supplementari"]["RES-001"]["stato"])
        self.assertIn("uscita diversa da 0 e da 2", " ".join(g["supplementari"]["RES-001"]["note"]))
        esterni, non_esterni = ar.classifica_blocchi(RM, g)
        self.assertIn("PASSI-FALLITI", non_esterni, "un FAIL non e' mai esterno")

    def test_H2_un_passo_fallito_che_nessun_registro_reclama_rende_la_corsa_con_passi_falliti(self):
        g, rap, ctx = self.valuta("h2_solo_reg431", passi_con(fail=("REG431-020",)), con_windows=True, con_pacchetto=True)
        self.assertEqual("FAIL", g["esito_tecnico"])
        self.assertNotEqual("GO", g["autorizzazione"])
        self.assertTrue(any(m.startswith("PASSI-FALLITI: FAIL") for m in g["motivi"]), g["motivi"])
        for cid, c in g["controlli"].items():
            self.assertNotEqual("FAIL", c["stato"], "nessun criterio e' colpito: il passo non e' di nessuno (%s)" % cid)

    def test_H2_un_passo_registrato_che_fallisce_da_FAIL_al_suo_criterio(self):
        g, rap, ctx = self.valuta("h2_c03", passi_con(fail=("SQL test_fm_v030_sql",)), con_windows=True, con_pacchetto=True)
        self.assertEqual("FAIL", g["controlli"]["G00-C03"]["stato"])
        self.assertFalse(g["controlli"]["G00-C03"]["soddisfatto"])
        self.assertEqual("PASS", g["controlli"]["G00-C05"]["stato"])
        self.assertFalse(any(m.startswith("PASSI-FALLITI") for m in g["motivi"]), "il passo e' reclamato: nessun «corsa con passi falliti»")
        self.assertNotEqual("GO", g["autorizzazione"])

    def test_H2_l_uscita_2_e_NOT_RUN_per_convenzione_non_un_passo_fallito(self):
        g, rap, ctx = self.valuta("h2_nr", passi_con(nr=("Browser browser_uso_v0435",)), con_windows=True, con_pacchetto=True)
        self.assertFalse(any(m.startswith("PASSI-FALLITI") for m in g["motivi"]))
        self.assertEqual("NOT_RUN", g["controlli"]["G00-C07"]["stato"])
        self.assertEqual({}, {k: v for k, v in rap.items() if v.get("passi_falliti")})

    def test_H2_un_passo_registrato_nei_dati_come_non_bloccante_con_il_motivo_non_blocca_ma_resta_nel_rapporto(self):
        rm = copy.deepcopy(RM)
        rm["passi_non_bloccanti"] = [{"passo": "REG431-020 baseline completa", "motivo": "prova: passo diagnostico"}]
        g, rap, ctx = self.valuta("h2_nb", passi_con(fail=("REG431-020",)), rm=rm, con_windows=True, con_pacchetto=True)
        self.assertFalse(any(m.startswith("PASSI-FALLITI") for m in g["motivi"]), g["motivi"])
        voce = [v for v in rap.values() if v.get("passi_non_bloccanti_falliti")]
        self.assertEqual([{"REG431-020 baseline completa": 1}], [v["passi_non_bloccanti_falliti"] for v in voce])
        # the registration needs a reason: without it the data are refused
        self.assertEqual([], vr.problemi_passi_non_bloccanti(rm["passi_non_bloccanti"]))
        self.assertTrue(vr.problemi_passi_non_bloccanti([{"passo": "x", "motivo": " "}]))
        self.assertTrue(vr.problemi_passi_non_bloccanti([{"passo": "("}]))
        self.assertEqual([], RM["passi_non_bloccanti"], "nei dati consegnati nessun passo e' non bloccante")


class TestLegameConIlLog(Base):
    """v0.4.43.3 correction cycle 1 (H-3): the CI provenance is BOUND to the logs the tree holds: the run id, attempt, commit, source hash and workflow of ci/ci_run.json must be in the header lines (CI_ENV) of the baseline log and of the Windows
    log copied in the tree and in ci_sessione.txt; a job declared success needs its esiti.tsv with every mandatory step passed; «another machine» needs the independent job's own log with a host hash computed in it. A provenance written
    by hand over the genuine logs of a LOCAL run (probe s1b of the audit) is therefore never 12/12."""

    def stati(self, ci):
        return {i: v["stato"] for i, v in ci["per_id"].items()}

    def valuta(self, radice, pre):
        g, rap, ctx = valuta_albero(radice, pre)
        return g["G00"], ctx.ci

    def test_H3_probe_s1b_provenienza_a_mano_su_log_locali_veri_non_da_mai_dodici_su_dodici(self):
        pre = costruisci_pre_albero("h3_locale", ci_env=False)   # genuine local logs: no CI_ENV, no ci_sessione.txt
        self.assertNotIn("CI_ENV", open(os.path.join(pre["albero"], "linux", "log", "log.txt")).read())
        alb = costruisci_con_ci(pre, "h3_locale_ci", sintetico=False)   # the REAL tools, no synthetic flag, a hand-written record (invented GITHUB_* values)
        self.assertFalse(jl(os.path.join(alb, "ci", "ci_run.json"))["sintetico"])
        g, ci = self.valuta(alb, pre)
        self.assertEqual([], ci["errori"], "e' coerente con se stessa: non e' un errore dell'albero, e' una provenienza che nulla conferma")
        self.assertEqual({"NOT_RUN"}, set(self.stati(ci).values()), self.stati(ci))
        self.assertTrue(all("CI_ENV" in v["motivo"] or "ci_sessione" in v["motivo"] or "log" in v["motivo"] for v in ci["per_id"].values()), [v["motivo"] for v in ci["per_id"].values()][:2])
        for i in DINAMICI:
            self.assertNotEqual("REQUIREMENT_PASS", requisito_di(g, i), i)
        self.assertNotEqual("GO", g["autorizzazione"])

    def baseline_marcata(self, nome, env):
        """(pre-tree of a LOCAL run, the baseline folder of it marked as the baseline of the run `env` says): what a collector would be given."""
        pre = costruisci_pre_albero(nome, ci_env=False)
        base = os.path.join(os.path.dirname(pre["albero"]), "baseline")
        cart = os.path.join(base, os.listdir(base)[0])
        segna_baseline_ci(cart, env)
        return pre, cart

    def raccogli(self, pre, cart, out, sessione, commit=COMMIT):
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf), contextlib.redirect_stderr(buf):
            r = rc.main(["x", "--baseline", cart, "--versione", VERSIONE, "--out", out, "--sessione", sessione, "--git-commit", commit, "--pacchetto", pre["zip"], "--windows", pre["windows"]])
        return r, buf.getvalue()

    def test_H3_il_collettore_rifiuta_una_baseline_di_un_altra_corsa_o_di_un_altro_commit(self):
        for nome, env in (("corsa", env_ci(run_id="1111111111")), ("tentativo", env_ci(tentativo="2")), ("commit", env_ci(commit=ALTRO_COMMIT))):
            with self.subTest(nome=nome):
                pre, cart = self.baseline_marcata("h3_coll_" + nome, env)
                r, o = self.raccogli(pre, cart, os.path.join(self.t, "ev_" + nome), SESSIONE)
                self.assertEqual(2, r, o)
                self.assertIn("altra corsa", o)
                self.assertFalse(os.path.exists(os.path.join(self.t, "ev_" + nome)), "nessun albero scritto")
        pre, cart = self.baseline_marcata("h3_coll_ok", env_ci())
        r, o = self.raccogli(pre, cart, os.path.join(self.t, "ev_ok"), SESSIONE)
        self.assertEqual(0, r, o)

    def test_H3_il_verificatore_rifiuta_i_log_che_non_sono_quelli_della_provenienza(self):
        for nome, env, sessione, parola in (("corsa", env_ci(run_id="3333333333"), "ci-3333333333-1", "GITHUB_RUN_ID"), ("sistema", env_ci(sistema="Windows"), SESSIONE, "RUNNER_OS")):
            with self.subTest(nome=nome):
                pre, cart = self.baseline_marcata("h3_ver_" + nome, env)
                r, o = self.raccogli(pre, cart, os.path.join(self.t, "ev_" + nome), sessione)   # the collector is told the run the log says: it accepts
                self.assertEqual(0, r, o)
                pre_x = dict(pre, albero=os.path.join(self.t, "ev_" + nome))
                alb = costruisci_con_ci(pre_x, "h3_ver_%s_ci" % nome)   # the provenance is of run 9876543210, on Linux
                g, ci = self.valuta(alb, pre_x)
                self.assertTrue(any(parola in e and "due corse mescolate" in e for e in ci["errori"]), ci["errori"])
                self.assertNotEqual("GO", g["autorizzazione"])

    def test_H3_un_job_dichiarato_success_con_un_passo_fallito_in_esiti_tsv_e_un_errore(self):
        pre = costruisci_pre_albero("h3_passo_fallito", passi=passi_con(fail=("Puro test_strumenti_v04432",)))
        alb = costruisci_con_ci(pre, "h3_passo_fallito_ci")
        g, ci = self.valuta(alb, pre)
        self.assertTrue(any("dichiarato success" in e and "Puro test_strumenti_v04432" in e for e in ci["errori"]), ci["errori"])
        self.assertNotEqual("GO", g["autorizzazione"])

    def test_H3_un_job_success_senza_tutti_i_passi_obbligatori_superati_non_prova_nulla(self):
        pre = costruisci_pre_albero("h3_obbligatorio_assente", passi=passi_con(nr=("Browser browser_uso_v0435",)))
        alb = costruisci_con_ci(pre, "h3_obbligatorio_assente_ci")
        g, ci = self.valuta(alb, pre)
        self.assertEqual([], ci["errori"])
        self.assertEqual({"NOT_RUN"}, set(self.stati(ci).values()), "il log della baseline e' l'àncora di tutta la corsa")
        self.assertTrue(all("passi obbligatori" in v["motivo"] for v in ci["per_id"].values()), [v["motivo"] for v in ci["per_id"].values()][:2])

    def test_H3_un_requisito_che_chiede_Windows_chiede_il_log_Windows_nell_albero_con_RUNNER_OS_Windows(self):
        # no Windows log in the tree but the provenance says the Windows job succeeded: CI-011 (and the others that need it) NOT_RUN; the Linux-only requirements are not touched
        pre = costruisci_pre_albero("h3_senza_log_windows", con_windows=False)
        alb = costruisci_con_ci(pre, "h3_senza_log_windows_ci")
        g, ci = self.valuta(alb, pre)
        stati = self.stati(ci)
        con_win = {i for i, js_ in DINAMICI.items() if "qualifica-windows" in js_}
        self.assertIn("CI-011", con_win)
        self.assertEqual({"NOT_RUN"}, {stati[i] for i in con_win}, stati)
        self.assertTrue(any("windows/log" in ci["per_id"][i]["motivo"] for i in con_win), ci["per_id"]["CI-011"])
        self.assertEqual({"PASS"}, {stati[i] for i in DINAMICI if i not in con_win}, stati)
        # a Windows log with no CI_ENV lines (a local run of tools/windows_log.py) does not prove it either
        pre2 = costruisci_pre_albero("h3_log_windows_locale", ci_env="solo_linux")
        g2, ci2 = self.valuta(costruisci_con_ci(pre2, "h3_log_windows_locale_ci"), pre2)
        self.assertEqual("NOT_RUN", ci2["per_id"]["CI-011"]["stato"])
        self.assertIn("CI_ENV", ci2["per_id"]["CI-011"]["motivo"])
        # with the Windows log of the run (RUNNER_OS=Windows, same run id) it is PASS
        g3, ci3 = self.valuta(GATE["completo"], self.pre)
        self.assertEqual("PASS", ci3["per_id"]["CI-011"]["stato"])

    def test_H3_altra_macchina_vuole_il_log_del_job_indipendente_con_l_impronta_calcolata_li_e_diversa(self):
        casi = (("senza_log", dict(log_indipendente=False), "non ha il suo log"), ("impronta_digitata", dict(host_indipendente_log="9" * 64), "calcolata nel log"), ("stessa_macchina", dict(host_indipendente=None), "stessa"))
        for nome, kw, parola in casi:
            with self.subTest(nome=nome):
                if kw.get("host_indipendente", 1) is None:
                    kw = dict(host_indipendente=self.pre["host"])
                alb = costruisci_con_ci(self.pre, "h3_ind_" + nome, **kw)
                g, ci = self.valuta(alb, self.pre)
                self.assertFalse(ci["indipendente_ok"], ci["indipendente_motivo"])
                self.assertIn(parola, ci["indipendente_motivo"])
                for i in ALTRA_MACCHINA:
                    self.assertNotEqual("REQUIREMENT_PASS", requisito_di(g, i), i)
        g, ci = self.valuta(GATE["completo"], self.pre)
        self.assertTrue(ci["indipendente_ok"], ci["indipendente_motivo"])

    def test_H3_la_nota_del_verificatore_dice_solo_coerenza_non_corsa_vera(self):
        gates, rap, ctx = valuta_albero(GATE["completo"], self.pre)
        note = " ".join(" ".join(v.get("note", [])) for v in gates["G00"]["supplementari"].values())
        self.assertNotIn("corsa CI vera", note)
        self.assertIn("coerente con la provenienza CI", note)
        self.assertIn("autenticita'", note)
        testo = open(os.path.join(RADICE, "docs", "RAPPORTO_CI.md"), encoding="utf-8").read()
        self.assertIn("autenticit", testo.split("## 8")[1][:3000].lower())   # the honest paragraph of section 8 stays

    def test_H3_il_workflow_scrive_le_righe_che_il_verificatore_legge(self):
        wf = open(FILE_WORKFLOW, encoding="utf-8").read()
        for k in ep.CHIAVI_CI_ENV:
            self.assertIn(k, wf.split("Baseline G00 from a clean copy")[1].split("- name:")[0], k)
        self.assertIn("--log \"$st/verifica/log.txt\"", wf)
        self.assertIn("ci_sessione.txt", wf)
        base = open(os.path.join(AQUI, "baseline_g00.sh"), encoding="utf-8").read()
        self.assertIn("CI_ENV", base)
        for k in ep.CHIAVI_CI_ENV:
            self.assertIn(k, base)
        # the baseline script and the Python writer produce the same line for the same environment
        env = dict(env_ci(), RUNNER_NAME="GitHub Actions 7")
        r = subprocess.run(["bash", "-c", "sed -n '/^CI_ENV=\"\"$/,/^fi$/p' \"$1\" > \"$2\"; . \"$2\"; printf '%s' \"$CI_ENV\"", "x", os.path.join(AQUI, "baseline_g00.sh"), os.path.join(self.t, "ci_env.sh")],
                           capture_output=True, text=True, env=dict(env, PATH=os.environ["PATH"]))
        self.assertEqual(ep.riga_ci_env(env), r.stdout, r.stderr)


class Risultato(unittest.TextTestResult):
    def __init__(self, *a, **k):
        super().__init__(*a, **k)
        self.esiti = {}

    def _id(self, test):
        m = test.id().split(".")[-1]
        return "QUA-" + m.split("_")[2] if m.startswith("test_QUA_") else m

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
    try:
        costruisci_tutto()
        suite = unittest.defaultTestLoader.loadTestsFromModule(sys.modules[__name__])
        res = unittest.TextTestRunner(resultclass=Risultato, verbosity=0, stream=sys.stderr).run(suite)
    finally:
        shutil.rmtree(_BASE, ignore_errors=True)
    print()
    for i in range(1, 13):
        k = "QUA-%03d" % i
        v = res.esiti.get(k)
        if v is None:
            print("%s NOT_RUN (nessun test)" % k)
        else:
            print("%s %s (%d test)" % (k, "FAIL" if False in v else ("NOT_RUN" if all(x is None for x in v) else "PASS"), len(v)))
    print("Altri test: %d" % sum(1 for k in res.esiti if not k.startswith("QUA-")))
    print("TOTALE: %d prove, %d fallite, %d errori, %d saltate" % (res.testsRun, len(res.failures), len(res.errors), len(res.skipped)))
    return 0 if res.wasSuccessful() else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
