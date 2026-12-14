#!/usr/bin/env python3
"""v0.4.43.2 (phase D) - STATIC tests of the CI workflow .github/workflows/build-net10.yml: CI-001..CI-020 by those ids. The workflow is PARSED (YAML) and its structure and text are checked against the rules; it is
NEVER executed here (no GitHub Actions, no runner, no network, no program, no port). What these tests prove is that the file says what the rules ask; they do not prove that a run on GitHub would pass.
docs/RAPPORTO_CI.md states it: this workflow has never been executed on GitHub by its author.

  python3 tools/test_ci_v04432.py        run everything, print one line per CI id («CI-nnn PASS|FAIL|NOT_RUN (n test)»), exit 1 if a test fails

PyYAML is needed (tools/requirements-ci.txt). Without it every test that reads the workflow is reported NOT_RUN, never PASS."""
import os as _os_g10
import sys as _sys_g10
_sys_g10.dont_write_bytecode = True   # v0.4.43.2 correction (G-10): these tests run the tools as programs (which refuse to start when a __pycache__ is under tools/): they must not leave bytecode, nor their child processes
_os_g10.environ["PYTHONDONTWRITEBYTECODE"] = "1"
import os
import re
import sys
import unittest

AQUI = os.path.dirname(os.path.abspath(__file__))
RADICE = os.path.dirname(AQUI)
sys.path.insert(0, AQUI)
WORKFLOW = os.path.join(RADICE, ".github", "workflows", "build-net10.yml")
try:
    import yaml  # noqa: E402
except ImportError:
    yaml = None

TESTO = open(WORKFLOW, encoding="utf-8").read() if os.path.isfile(WORKFLOW) else ""
WF = yaml.safe_load(TESTO) if (yaml and TESTO) else None
JOBS = (WF or {}).get("jobs", {})
QUALIFICA = ("qualifica-linux", "qualifica-windows", "qualifica-evidenze")
QUALIFICA_NUOVI = ("verifica-indipendente", "qualifica-finale")   # v0.4.43.3: the independent verification and the final job (CI provenance + strict verifier)
ORDINARI = ("strumenti", "autonomous", "windows", "collector-linux", "collector-windows")


def trigger(wf):
    return wf.get("on", wf.get(True))   # PyYAML (YAML 1.1) reads the key `on` as the boolean True


def passi(job):
    return JOBS[job].get("steps", [])


def corpo(job):
    """All the shell text of a job."""
    return "\n".join(p.get("run", "") for p in passi(job))


def tutti_i_run():
    return [(j, p) for j in JOBS for p in passi(j) if "run" in p]


def usa(job, azione):
    return [p for p in passi(job) if str(p.get("uses", "")).startswith(azione)]


def indice(job, frammento):
    for i, p in enumerate(passi(job)):
        if frammento in p.get("run", "") or frammento in p.get("name", ""):
            return i
    return None


class Base(unittest.TestCase):
    def setUp(self):
        if yaml is None:
            self.skipTest("NOT_RUN: PyYAML non e' installato (python -m pip install -r tools/requirements-ci.txt): il workflow non si puo' leggere, non si dichiara nessun PASS")
        self.assertTrue(TESTO, "manca %s" % WORKFLOW)
        self.assertIsInstance(WF, dict)


class TestStruttura(Base):
    def test_il_workflow_e_YAML_valido_e_distingue_CI_ordinaria_e_qualifica_di_rilascio(self):
        self.assertTrue(set(ORDINARI + QUALIFICA + QUALIFICA_NUOVI + ("rilascio-candidato",)) <= set(JOBS), sorted(JOBS))
        t = trigger(WF)
        self.assertIn("push", t)
        self.assertIn("pull_request", t)
        self.assertIn("qualifica", t["workflow_dispatch"]["inputs"])
        # the qualification runs only when asked (input or tag v*): never on an ordinary push of a branch
        for j in QUALIFICA:
            cond = str(JOBS[j].get("if", ""))
            self.assertIn("qualifica", cond + str(JOBS["qualifica-evidenze"].get("needs", "")), j)
        for j in ("qualifica-linux", "qualifica-windows"):
            self.assertIn("inputs.qualifica", JOBS[j]["if"])
            self.assertIn("refs/tags/v", JOBS[j]["if"])
        for j in ORDINARI:
            self.assertNotIn("qualifica", str(JOBS[j].get("if", "")))

    def test_ogni_comando_del_workflow_esiste_nel_repository(self):
        for j, p in tutti_i_run():
            for m in re.finditer(r"(?:python3?|bash|pwsh -File|powershell -ExecutionPolicy Bypass -File)\s+(?:-I\s+)?(tools/[A-Za-z0-9_./-]+\.(?:py|sh|ps1))", p["run"]):
                self.assertTrue(os.path.isfile(os.path.join(RADICE, m.group(1))), "%s: %s non esiste" % (j, m.group(1)))
        for f in ("tools/requirements-ci.txt", "tools/requirements-collector.txt", "tools/requirements-fixture.txt", "global.json"):
            self.assertTrue(os.path.isfile(os.path.join(RADICE, f)), f)


class TestCI(Base):
    def test_CI_001_checkout_pulito(self):
        for j in JOBS:
            for p in usa(j, "actions/checkout"):
                self.assertEqual(False, p["with"].get("persist-credentials"), j)
                self.assertEqual(True, p["with"].get("clean"), j)
        self.assertTrue(usa("qualifica-evidenze", "actions/checkout"))
        self.assertNotIn("actions/cache", TESTO)   # nothing restored from a previous run

    def test_CI_002_dipendenze_riproducibili(self):
        for f in ("requirements-ci.txt", "requirements-collector.txt", "requirements-fixture.txt"):
            righe = [r.strip() for r in open(os.path.join(AQUI, f), encoding="utf-8") if r.strip() and not r.startswith("#")]
            self.assertTrue(righe, f)
            for r in righe:
                self.assertRegex(r, r"^[A-Za-z0-9_.-]+==[0-9][0-9A-Za-z.]*$", "%s: %r non e' una versione esatta" % (f, r))
        for j, p in tutti_i_run():
            if j == "geodata":
                continue   # manual job on a different, older repository layout (not part of the qualification)
            for m in re.finditer(r"pip install([^\n]*)", p["run"]):
                self.assertRegex(m.group(1), r"-r tools/requirements-", "%s: pip install senza file con versioni esatte: %s" % (j, m.group(0)))
            self.assertNotRegex(p["run"], r"npm install(?! --prefix \"\$RUNNER_TEMP/puppeteer\" puppeteer-core)", j)   # `npm ci` from the lock file; the only `npm install` is the Chrome driver, below
        # the ONE dependency that is not pinned, said out loud: puppeteer-core (RR-20) - the test lists it so that a second one cannot slip in
        non_fissati = {m.group(0) for _, p in tutti_i_run() for m in re.finditer(r"npm install[^\n]*", p["run"])}
        self.assertTrue(all("puppeteer-core" in x for x in non_fissati), non_fissati)
        self.assertIn("npm ci", TESTO)

    def test_CI_003_SDK_identificato(self):
        for j in JOBS:
            for p in usa(j, "actions/setup-dotnet"):
                self.assertEqual("global.json", p["with"].get("global-json-file"), j)
                self.assertNotIn("dotnet-version", p["with"], j)
        import json
        sdk = json.load(open(os.path.join(RADICE, "global.json")))["sdk"]["version"]
        self.assertRegex(sdk, r"^10\.")
        for j in ("qualifica-linux", "autonomous", "collector-linux"):
            self.assertIn("dotnet --info", corpo(j), j)   # the SDK that was really used is in the log

    def test_CI_004_compilazione_con_warnaserror(self):
        n = 0
        for j, p in tutti_i_run():
            for m in re.finditer(r"dotnet build[^\n|]*", p["run"]):
                n += 1
                self.assertIn("-warnaserror", m.group(0), "%s: %s" % (j, m.group(0)))
            for m in re.finditer(r"windows_log\.py passo[^\n]*-- dotnet build[^\n]*", p["run"]):
                self.assertIn("-warnaserror", m.group(0))
        self.assertGreaterEqual(n, 6)
        self.assertIn("-c Release", corpo("qualifica-windows"))

    def test_CI_005_errori_non_nascosti_da_pipe_o_tee(self):
        self.assertEqual("bash", WF["defaults"]["run"]["shell"])   # explicit bash = `bash -eo pipefail`
        for j, v in JOBS.items():
            self.assertNotIn("defaults", v, "%s ridefinisce la shell" % j)
            for p in passi(j):
                self.assertIn(p.get("shell", "bash"), ("bash", "pwsh"), "%s: shell %r" % (j, p.get("shell")))
                # pwsh: GitHub runs it with $ErrorActionPreference='stop'; the one step that runs a native program and must still do something after it reads $LASTEXITCODE itself (CI-006)
        for j, p in tutti_i_run():
            self.assertNotRegex(p["run"], r"\|\|\s*true", "%s: «|| true» nasconde un errore" % j)
            self.assertNotIn("set +e", p["run"], j)
            self.assertNotIn("continue-on-error", str(p), j)
        self.assertNotIn("continue-on-error", str(WF))
        self.assertTrue(any("| tee" in p["run"] for _, p in tutti_i_run()))   # tee IS used: safe only because of pipefail (this test is the guard)

    def test_CI_006_corretta_propagazione_degli_exit_code(self):
        s = corpo("qualifica-linux")
        self.assertIn('bash tools/baseline_g00.sh "$PWD" "$RUNNER_TEMP/g00" || rc=$?', s)
        self.assertIn('exit "$rc"', s)
        for j in ("collector-linux",):
            self.assertIn("exit $fail", corpo(j))
            self.assertIn("fail=1", corpo(j))
        w = corpo("qualifica-windows")
        self.assertIn("$rc = $LASTEXITCODE", w)
        self.assertIn("exit $rc", w)
        # the steps that must still run after a failure say so with `if`, never by swallowing the code
        for p in passi("qualifica-windows"):
            if "windows_log.py passo" in p.get("run", "") and "build Release" not in p["run"]:
                self.assertIn("!cancelled()", str(p.get("if", "")), p.get("name"))
        gate = next(p for p in passi("qualifica-finale") if "--strict" in p.get("run", ""))
        self.assertNotIn("||", gate["run"])
        self.assertNotIn("continue-on-error", gate)

    def test_CI_007_pubblicazione_dei_log_anche_in_caso_di_errore(self):
        for j in QUALIFICA:
            up = usa(j, "actions/upload-artifact")
            self.assertTrue(up, j)
            self.assertTrue(any("always()" in str(p.get("if", "")) for p in up), "%s: il caricamento dei log non e' `if: always()`" % j)
        for j in ("qualifica-linux", "qualifica-windows"):
            for p in usa(j, "actions/upload-artifact"):
                self.assertEqual("error", p["with"].get("if-no-files-found"), "%s: senza log il caricamento deve fallire" % j)
        # the steps after the one that can fail (the baseline) run `always()`, so the trace and the upload are not skipped
        tr = next(p for p in passi("qualifica-linux") if "ci_sessione" in p.get("run", ""))
        self.assertIn("always()", str(tr["if"]))

    def test_CI_008_timeout_controllati(self):
        for j, v in JOBS.items():
            self.assertIsInstance(v.get("timeout-minutes"), int, "%s senza timeout-minutes" % j)
            self.assertLessEqual(v["timeout-minutes"], 240, j)
        for j, frag in (("qualifica-linux", "baseline_g00.sh"), ("qualifica-linux", "stress_v04431"), ("strumenti", "test_verifica_roadmap")):
            p = next(p for p in passi(j) if frag in p.get("run", ""))
            self.assertIsInstance(p.get("timeout-minutes"), int, "%s: il passo «%s» non ha un timeout proprio" % (j, p.get("name")))
            self.assertLess(p["timeout-minutes"], JOBS[j]["timeout-minutes"], j)

    def test_CI_009_verifica_dei_test_saltati(self):
        self.assertIn("tools/inventario_skip.py", corpo("collector-linux"))
        sh = open(os.path.join(AQUI, "baseline_g00.sh"), encoding="utf-8").read()
        self.assertIn("inventario_skip.py", sh)   # the baseline of the qualification runs the same inventory
        self.assertIn("--strict", corpo("qualifica-finale"))   # and the strict verifier classifies every skip with the registry of the tree: a critical or unclassified skip never closes the gate
        self.assertTrue(os.path.isfile(os.path.join(AQUI, "roadmap", "skip_classificati.json")))

    def test_CI_010_raccolta_delle_evidenze_Linux(self):
        s = corpo("qualifica-linux")
        self.assertIn("tools/baseline_g00.sh", s)
        up = [p for p in usa("qualifica-linux", "actions/upload-artifact") if p["with"]["name"] == "qualifica-linux-log"]
        self.assertTrue(up)
        self.assertIn("/artefatto/", up[0]["with"]["path"])   # v0.4.43.3: the artifact is a staging folder (g00/, stress_log/, ci_job/), one deterministic root
        self.assertIn('cp -a "$RUNNER_TEMP/g00" "$st/g00"', s)
        self.assertIn("always()", str(up[0]["if"]))

    def test_CI_011_raccolta_delle_evidenze_Windows(self):
        s = corpo("qualifica-windows")
        for frammento in ("windows_log.py piattaforma", 'windows_log.py passo "$RUNNER_TEMP/artefatto/win" "build Release -warnaserror"', "windows_log.py aggiungi-ps1", '"NTFS sonda"', "tools/windows_ntfs_sonda.py", "smoke_collector_windows.ps1"):
            self.assertIn(frammento, s, frammento)
        # the step names are the ones the collector reads (raccogli_evidenze.costruisci_windows)
        col = open(os.path.join(AQUI, "raccogli_evidenze.py"), encoding="utf-8").read()
        for nome in ("build Release -warnaserror", "Smoke Windows", "NTFS sonda", "Evidenze Windows"):
            self.assertIn('"%s"' % nome, col, nome)
        # the source hash is computed BEFORE any build; line endings are kept as committed so that the hash is the one of Linux
        self.assertLess(indice("qualifica-windows", "manifest_sorgente.py"), indice("qualifica-windows", "windows_log.py passo"))
        self.assertLess(indice("qualifica-windows", "manifest_sorgente.py"), indice("qualifica-windows", "npm ci"))
        self.assertIn("core.autocrlf false", corpo("qualifica-windows"))
        self.assertLess(indice("qualifica-windows", "core.autocrlf false"), next(i for i, p in enumerate(passi("qualifica-windows")) if str(p.get("uses", "")).startswith("actions/checkout")))
        self.assertEqual("windows-2022", JOBS["qualifica-windows"]["runs-on"])
        # the Windows log is uploaded as the artifact the aggregation reads
        self.assertTrue(any(p["with"]["name"] == "qualifica-windows-log" for p in usa("qualifica-windows", "actions/upload-artifact")))

    def test_CI_012_verifica_della_corrispondenza_del_commit(self):
        for j in QUALIFICA:
            self.assertIn('git rev-parse HEAD', corpo(j), j)
            self.assertIn('"$GITHUB_SHA"', corpo(j), j)
        self.assertIn('--git-commit "$GITHUB_SHA"', corpo("qualifica-evidenze"))
        # the real collector accepts that flag and requires a 40-hex commit
        col = open(os.path.join(AQUI, "raccogli_evidenze.py"), encoding="utf-8").read()
        self.assertIn('"--git-commit"', col)

    def test_CI_013_aggregazione_delle_evidenze(self):
        j = JOBS["qualifica-evidenze"]
        self.assertEqual(["qualifica-linux", "qualifica-windows"], j["needs"])
        self.assertEqual(["qualifica-linux", "qualifica-windows", "qualifica-evidenze", "verifica-indipendente"], JOBS["qualifica-finale"]["needs"])
        self.assertIn("tools/ci_provenienza.py assembla", corpo("qualifica-finale"))
        self.assertTrue(usa("qualifica-evidenze", "actions/download-artifact"))
        s = corpo("qualifica-evidenze")
        self.assertIn("tools/raccogli_evidenze.py", s)
        col = open(os.path.join(AQUI, "raccogli_evidenze.py"), encoding="utf-8").read()
        usate = set(re.findall(r"(--[a-z][a-z-]+)", next(p["run"] for p in passi("qualifica-evidenze") if "raccogli_evidenze.py" in p.get("run", ""))))
        for flag in usate:
            self.assertIn('"%s"' % flag, col, "%s non e' un argomento del collettore" % flag)
        for flag in ("--baseline", "--windows", "--versione", "--pacchetto", "--git-commit", "--sessione", "--out"):
            self.assertIn(flag, usate)
        # the aggregation runs even when a platform job failed (its logs show the failure), but a MISSING artifact fails it
        self.assertIn("always()", str(j["if"]))
        self.assertNotIn("continue-on-error", str(j))
        self.assertTrue(any("evidenze-qualifica" == p["with"].get("name") for p in usa("qualifica-finale", "actions/upload-artifact")))

    def test_CI_014_blocco_della_release_in_caso_di_NO_GO(self):
        gate = next(p for p in passi("qualifica-finale") if "--strict" in p.get("run", ""))
        self.assertIn('python3 -I tools/verifica_roadmap.py --strict --gate G00 --versione "$VERSION"', gate["run"])
        # the only extra argument is documented (the default evidence folder is evidence/ in the repository)
        extra = gate["run"].split('--versione "$VERSION"')[1].strip()
        self.assertEqual('--evidenze "$RUNNER_TEMP/evidence"', extra)
        rel = JOBS["rilascio-candidato"]
        self.assertEqual(["qualifica-finale"], rel["needs"])
        self.assertIn("needs.qualifica-finale.result == 'success'", rel["if"])
        self.assertNotRegex(TESTO, r"gh release (create|upload|edit|delete)")   # `gh release download` (read-only, the sources of the earlier releases) is the one use of `gh release`
        for frag in ("create-release", "softprops", "git push", "git tag", "twine", "nuget push", "npm publish", "docker push"):
            self.assertNotIn(frag, TESTO, "il workflow non pubblica nulla: %s" % frag)
        # the verifier's own flags are real
        import verifica_roadmap as vr
        self.assertEqual((0, 2, 3, 4, 5, 64), (vr.EXIT_OK, vr.EXIT_NOGO, vr.EXIT_ROADMAP, vr.EXIT_EVIDENZE, vr.EXIT_HASH, vr.EXIT_USO))
        src = open(os.path.join(AQUI, "verifica_roadmap.py"), encoding="utf-8").read()
        for flag in ("--strict", "--gate", "--versione", "--evidenze"):
            self.assertIn('"%s"' % flag, src)

    def test_CI_015_rifiuto_delle_evidenze_di_altre_versioni(self):
        s = corpo("qualifica-evidenze")
        self.assertIn("<VersionPrefix>", s)
        self.assertIn('${GITHUB_REF#refs/tags/v}', s)
        self.assertIn('--versione "$VERSION"', s)
        # the collector writes the version in provenance.json and the verifier refuses a tree of another one
        import evidenze_portabili as ep
        src = open(os.path.join(AQUI, "evidenze_portabili.py"), encoding="utf-8").read()
        self.assertIn("evidenze di un'altra versione non si usano", src)
        self.assertTrue(callable(ep.verifica_albero))

    def test_CI_016_protezione_delle_credenziali(self):
        self.assertNotIn("pull_request_target", TESTO)
        self.assertNotRegex(TESTO, r"set -x|ACTIONS_STEP_DEBUG|ACTIONS_RUNNER_DEBUG")
        for j, p in tutti_i_run():
            self.assertNotRegex(p["run"], r"\$\{\{\s*secrets\.", "%s: un segreto interpolato nel testo del comando" % j)
            self.assertNotRegex(p["run"], r"echo[^\n]*\$\{?CHIAVE", j)
        con_segreto = [(j, p) for j in JOBS for p in passi(j) if "secrets." in str(p.get("env", ""))]
        self.assertEqual([("qualifica-finale", "Owner key (only if the repository has the secret; only its PATH is exported, the value is never printed)")], [(j, p["name"]) for j, p in con_segreto])
        run = con_segreto[0][1]["run"]
        self.assertIn("umask 077", run)
        self.assertIn('echo "SWISSFM_CHIAVE_PROPRIETARIO=$RUNNER_TEMP/chiave_proprietario"', run)   # the PATH, never the value
        self.assertNotIn("echo \"$CHIAVE\"", run)
        for j in JOBS:
            for p in usa(j, "actions/checkout"):
                self.assertEqual(False, p["with"]["persist-credentials"], j)

    def test_CI_017_permessi_minimi_della_pipeline(self):
        self.assertEqual({"contents": "read"}, WF["permissions"])
        for j, v in JOBS.items():
            if "permissions" in v:
                self.assertTrue(all(x == "read" for x in v["permissions"].values()), j)
        self.assertNotRegex(TESTO, r"(contents|packages|id-token|actions|pull-requests|checks|statuses|deployments):\s*write")

    def test_CI_018_verifica_del_pacchetto_prodotto(self):
        s = corpo("qualifica-evidenze")
        i1, i2 = s.index("verifica_pacchetto.py --crea"), s.index('verifica_pacchetto.py "$RUNNER_TEMP/artefatto/rilascio')
        self.assertLess(i1, i2)   # build it, then verify the file that was built
        self.assertIn('--versione "$VERSION"', s[i2:i2 + 200])
        self.assertIn('--pacchetto "$RUNNER_TEMP/artefatto/rilascio/SwissFM_Geo_v${VERSION}_SORGENTI.zip"', s)
        self.assertIn("prova \"$st/ci_job\" pacchetto", s)   # the proof CI-018 is written by the job that made the package
        self.assertLess(indice("qualifica-evidenze", "verifica_pacchetto.py --crea"), indice("qualifica-evidenze", "raccogli_evidenze.py"))

    def test_CI_019_tracciabilita_della_sessione_CI(self):
        self.assertIn('SESSIONE=ci-${GITHUB_RUN_ID}-${GITHUB_RUN_ATTEMPT}', corpo("qualifica-evidenze"))
        self.assertIn('--sessione "$SESSIONE"', corpo("qualifica-evidenze"))
        tr = next(p for p in passi("qualifica-linux") if "ci_sessione" in p.get("run", ""))["run"]
        for v in ("GITHUB_RUN_ID", "GITHUB_RUN_ATTEMPT", "GITHUB_SHA", "GITHUB_REPOSITORY", "GITHUB_WORKFLOW", "GITHUB_REF", "RUNNER_OS"):
            self.assertIn(v, tr, v)
        self.assertIn("GITHUB_RUN_ID", corpo("qualifica-windows"))
        self.assertIn("GITHUB_STEP_SUMMARY", corpo("qualifica-finale"))

    def test_CI_020_esecuzione_da_ambiente_pulito(self):
        for j in QUALIFICA + ("rilascio-candidato",):
            self.assertNotIn("latest", JOBS[j]["runs-on"], "%s: immagine non fissata" % j)
            self.assertNotIn("self-hosted", str(JOBS[j]["runs-on"]), j)
        for j in ORDINARI:
            self.assertNotIn("latest", JOBS[j]["runs-on"], j)
        self.assertNotIn("actions/cache", TESTO)
        # the qualification writes its files in the runner's temporary folder, never in the repository (so the source hash is not touched)
        for j in QUALIFICA:
            for p in passi(j):
                for m in re.finditer(r"(?:--out|>|mkdir -p)\s+\"?([^\s\"]+)", p.get("run", "")):
                    d = m.group(1)
                    if d.startswith(("$RUNNER_TEMP", "\"$RUNNER_TEMP", "$rel", "$zips", "$gp", "$st", "$GITHUB_ENV", "$GITHUB_STEP_SUMMARY", "\"$d/", "$d/", "/dev/null", "&")) or d in ("&2",):
                        continue
                    self.fail("%s: scrive fuori da RUNNER_TEMP: %s" % (j, m.group(0)))


class TestDocumento(unittest.TestCase):
    def test_il_rapporto_dichiara_che_il_workflow_non_e_mai_stato_eseguito_su_GitHub(self):
        p = os.path.join(RADICE, "docs", "RAPPORTO_CI.md")
        if not os.path.isfile(p):
            self.skipTest("docs/RAPPORTO_CI.md non c'e' ancora")
        t = open(p, encoding="utf-8").read().lower()
        self.assertIn("mai eseguito su github", t)
        self.assertIn("not_run", t)
        self.assertNotRegex(t, r"\d+\s?%")   # no success percentage

    def test_il_workflow_stesso_dichiara_di_non_essere_mai_stato_eseguito(self):
        self.assertIn("NEVER been executed on GitHub", TESTO)

    def test_la_patch_della_CI_della_0_4_43_1_e_dichiarata_superata(self):
        p = os.path.join(RADICE, "docs", "patch_ci_verifica_roadmap.yml.txt")
        if os.path.isfile(p):
            self.assertIn("SUPERATA", open(p, encoding="utf-8").read())


class Risultato(unittest.TextTestResult):
    def __init__(self, *a, **k):
        super().__init__(*a, **k)
        self.esiti = {}

    def _id(self, test):
        m = test.id().split(".")[-1]
        return "CI-" + m.split("_")[2] if m.startswith("test_CI_") else m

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
    suite = unittest.defaultTestLoader.loadTestsFromModule(sys.modules[__name__])
    res = unittest.TextTestRunner(resultclass=Risultato, verbosity=0, stream=sys.stderr).run(suite)
    print()
    for i in range(1, 21):
        k = "CI-%03d" % i
        v = res.esiti.get(k)
        if v is None:
            print("%s NOT_RUN (nessun test)" % k)
        else:
            print("%s %s (%d test)" % (k, "FAIL" if False in v else ("NOT_RUN" if all(x is None for x in v) else "PASS"), len(v)))
    print("Altri test: %d" % sum(1 for k in res.esiti if not k.startswith("CI-")))
    print("TOTALE: %d prove, %d fallite, %d errori, %d saltate" % (res.testsRun, len(res.failures), len(res.errors), len(res.skipped)))
    return 0 if res.wasSuccessful() else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
