#!/usr/bin/env python3
"""v0.4.43.3 (phase B and D) - the PROVENANCE OF A CI RUN, written BY THE WORKFLOW ITSELF (.github/workflows/build-net10.yml). Pure Python (standard library), no port, no network, no product.

A CI requirement (CI-006 ... CI-020 that a run can show) is no longer «unknown forever»: it is derived by tools/evidenze_portabili.py (`valuta_ci`) from what this program writes:
  ci/<job>/ci_job.json          the facts of ONE job: run id and attempt, repository, commit, event, ref, workflow file and its sha256, runner OS, the job's conclusion, the digest of the artifact it uploaded
  ci/<job>/ci_prove.txt         the proof lines `CI_PROVA <id> <job> PASS|FAIL key=value ...` that the job's own steps wrote after REALLY checking something on that runner
  ci/<job>/artefatto_elenco.txt the sha256 listing of the artifact as the aggregator received it (its sha256 is the digest)
  ci/ci_run.json                the aggregate (this program, command `assembla`): run, workflow + sha256, commit, source hash, every job (conclusion as GITHUB reports it: `needs.<job>.result`), the mapping requirement -> log lines
  ci/manifest_albero_verificato.json   the manifest of the tree that the independent job verified (it must be unchanged in the final tree)

HONEST LIMIT: the verifier checks that this record is CONSISTENT with the logs and the hashes of the tree. It cannot prove that the record comes from GitHub: whoever can write the tree can write a coherent record.
Authenticity is verifying the run on GitHub itself (`gh run view <id>`, the artifact digests, docs/RAPPORTO_CI.md, section «Come verificare che la corsa sia vera»).

Commands (each prints what it did; exit 0 = written, 1 = a proof line says FAIL (written all the same), 2 = wrong usage or unusable input):
  python3 tools/ci_provenienza.py prova <ci_job folder> <proof> --job <job> [options]
        proofs: canarino (CI-006) · log-caricati (CI-007) · baseline (CI-009, CI-010) · windows (CI-011) · commit (CI-012) · sessione (CI-019) · pulito (CI-020) · aggregazione (CI-013) ·
                nogo (CI-014) · versione (CI-015) · pacchetto (CI-018) · indipendente (the independent verification, «another machine»)
  python3 tools/ci_provenienza.py job <ci_job folder> --job <job> --conclusione success|failure|cancelled --artefatto <name> --base <dir> --radici <r1> [<r2> ...]
        writes ci_job.json and artefatto_elenco.txt (digest over the files under <base>/<radice>, except ci_job.json itself)
  python3 tools/ci_provenienza.py assembla <evidence tree> --versione V --artefatti <folder with the downloaded artifacts> --esito <job>=<needs result> [...] [--radice <repository root>]
        copies the per-job files into <tree>/ci/, recomputes every artifact digest, writes ci/ci_run.json and rewrites the manifest of the tree
"""
import os as _os
import sys as _sys
_sys.dont_write_bytecode = True
if __name__ == "__main__":
    for _r, _ds, _fs in _os.walk(_os.path.dirname(_os.path.abspath(__file__))):
        if "__pycache__" in _ds or any(_f.endswith((".pyc", ".pyo")) for _f in _fs):
            print("Rifiutato: sotto tools/ c'e' bytecode Python: non e' coperto dall'hash sorgente. Toglierlo (find tools -name __pycache__ -prune -exec rm -r {} +).", file=_sys.stderr)
            _sys.exit(2)
import datetime as dt
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile

AQUI = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, AQUI)
import evidenze_portabili as ep  # noqa: E402

ARTEFATTO_DI = {"qualifica-linux": "qualifica-linux-log", "qualifica-windows": "qualifica-windows-log", "qualifica-evidenze": "qualifica-evidenze-prove", "verifica-indipendente": "verifica-indipendente-log"}
FILE_WORKFLOW = ".github/workflows/build-net10.yml"


def adesso_utc():
    return dt.datetime.now(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def esegui(argv, **kw):
    """(exit code, output text) of a command run without a shell; 127 when it cannot start."""
    try:
        r = subprocess.run(argv, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL, timeout=kw.get("timeout", 600), cwd=kw.get("cwd"), env=kw.get("env"))
        return r.returncode, r.stdout.decode("utf-8", errors="replace")
    except (OSError, subprocess.SubprocessError) as e:
        return 127, "il comando non si e' potuto eseguire: %s" % e


def python_senza_bytecode(*argv):
    return [sys.executable, "-B", "-I"] + list(argv)


# ------------------------------------------------------------------------------------------------------------------------------ digest of an artifact
def elenco_artefatto(base, radici):
    """The listing of an artifact: sorted lines «<sha256>  <path relative to base>» of every file under <base>/<radice> (a root may be a file), except any `ci_job.json`. Returns (text, number of files).
    A symbolic link is not followed and not listed (it is not a file of the artifact)."""
    righe = []
    for r in radici:
        p = os.path.join(base, r) if r != "." else base
        if os.path.isfile(p) and not os.path.islink(p):
            righe.append((r.replace(os.sep, "/"), ep.sha256_file(p)))
        elif os.path.isdir(p):
            for d, dirs, fs in os.walk(p, followlinks=False):
                dirs.sort()
                for f in sorted(fs):
                    q = os.path.join(d, f)
                    if f == "ci_job.json" or os.path.islink(q) or not os.path.isfile(q):
                        continue
                    righe.append((os.path.relpath(q, base).replace(os.sep, "/"), ep.sha256_file(q)))
    righe = sorted(set(righe), key=lambda x: x[0].encode("utf-8"))
    return "".join("%s  %s\n" % (h, rel) for rel, h in righe), len(righe)


# ------------------------------------------------------------------------------------------------------------------------------ the facts of a run (from the environment GitHub gives every step)
def fatti_della_corsa(env=None):
    e = os.environ if env is None else env
    wf_ref = e.get("GITHUB_WORKFLOW_REF", "")
    m = re.match(r"^[^/]+/[^/]+/(.+?)@", wf_ref)
    return {"run_id": e.get("GITHUB_RUN_ID", ""), "run_attempt": e.get("GITHUB_RUN_ATTEMPT", ""), "repository": e.get("GITHUB_REPOSITORY", ""), "commit": e.get("GITHUB_SHA", ""), "event_name": e.get("GITHUB_EVENT_NAME", ""),
            "ref": e.get("GITHUB_REF", ""), "workflow": e.get("GITHUB_WORKFLOW", ""), "workflow_file": m.group(1) if m else FILE_WORKFLOW, "runner_os": e.get("RUNNER_OS", ""),
            "runner_environment": e.get("RUNNER_ENVIRONMENT", "")}


def sessione_di(f):
    return "ci-%s-%s" % (f["run_id"], f["run_attempt"])


def riga_prova(id_, job, esito, **kv):
    return "CI_PROVA %s %s %s%s" % (id_, job, esito, "".join(" %s=%s" % (k, str(v).replace(" ", "_")) for k, v in kv.items() if v not in (None, "")))


def scrivi_riga(cartella, riga):
    os.makedirs(cartella, exist_ok=True)
    with open(os.path.join(cartella, "ci_prove.txt"), "a", encoding="utf-8", newline="\n") as fh:
        fh.write(riga + "\n")
    print(riga)


def comuni(f, hash_sorgente, versione):
    return {"sessione": sessione_di(f), "commit": f["commit"], "versione": versione, "hash": hash_sorgente}


# ------------------------------------------------------------------------------------------------------------------------------ the proofs (each REALLY checks something on this runner)
def prova_canarino(job, f, cm, opz):
    """CI-006 · a command that exits with 7 is seen as 7 through THIS runner's shell (the one every step uses): the exit code travels."""
    # R0 REV9 · Windows starts a bare «bash» from System32 (the WSL launcher, which fails without a distribution) before looking at PATH:
    # the shell of the steps is the first «bash» of PATH, so that one is asked.
    rc, _o = esegui([shutil.which("bash") or "bash", "-c", "exit 7"])
    return [("CI-006", "PASS" if rc == 7 else "FAIL", dict(cm, canarino_exit=rc, os=f["runner_os"]))]


def prova_log_caricati(job, f, cm, opz):
    """CI-007 · the folders that the next step uploads exist and are not empty, at the moment of the upload (the step runs with `if: always()`)."""
    cart = opz.get("cartelle") or []
    n = sum(1 for c in cart for d, _s, fs in os.walk(c) for _x in fs) if cart else 0
    ok = bool(cart) and all(os.path.isdir(c) for c in cart) and n > 0
    return [("CI-007", "PASS" if ok else "FAIL", dict(cm, cartelle=len(cart), file=n))]


def prova_baseline(job, f, cm, opz):
    """CI-009 and CI-010 · the baseline's own folder: the inventory of the skipped checks WAS executed (a code 0 or 1 in esiti.tsv), the folder has the run id, the source hash and the exit codes."""
    d = opz.get("cartella") or ""
    out = []
    try:
        esiti = {}
        for r in open(os.path.join(d, "esiti.tsv"), encoding="utf-8").read().split("\n"):
            if "\t" in r:
                n, _t, c = r.rpartition("\t")
                esiti[n] = c.strip()
        run_id = open(os.path.join(d, "run.id"), encoding="utf-8").read().strip()
        h = open(os.path.join(d, "tree.hash"), encoding="utf-8").read().strip().split("\n")[-1].strip()
    except OSError:
        return [("CI-010", "FAIL", dict(cm, motivo="la_cartella_della_baseline_non_ha_esiti.tsv_run.id_tree.hash"))]
    inv = esiti.get("inventario dei controlli saltati")
    if inv in ("0", "1"):
        out.append(("CI-009", "PASS", dict(cm, inventario_exit=inv)))
    ok = bool(esiti) and bool(run_id) and ep.RE_HASH.match(h) is not None
    out.append(("CI-010", "PASS" if ok else "FAIL", dict(cm, passi=len(esiti), run_id=run_id, baseline_hash=h)))
    return out


def prova_windows(job, f, cm, opz):
    """CI-011 · the Windows log folder of tools/windows_log.py: log.txt, esiti.tsv, run.id, tree.hash, and the «piattaforma» section."""
    d = opz.get("cartella") or ""
    try:
        log = open(os.path.join(d, "log.txt"), encoding="utf-8", errors="replace").read()
        esiti = [r for r in open(os.path.join(d, "esiti.tsv"), encoding="utf-8").read().split("\n") if "\t" in r]
        run_id = open(os.path.join(d, "run.id"), encoding="utf-8").read().strip()
        h = open(os.path.join(d, "tree.hash"), encoding="utf-8").read().strip().split("\n")[-1].strip()
    except OSError:
        return [("CI-011", "FAIL", dict(cm, motivo="il_log_Windows_non_ha_log.txt_esiti.tsv_run.id_tree.hash"))]
    ok = bool(esiti) and "piattaforma" in log and ep.RE_HASH.match(h) is not None and bool(run_id)
    return [("CI-011", "PASS" if ok else "FAIL", dict(cm, passi=len(esiti), run_id=run_id, windows_hash=h))]


def prova_commit(job, f, cm, opz):
    """CI-012 · HEAD of the checkout is the commit that triggered the run, and no tracked file is modified."""
    cwd = opz.get("radice") or "."
    rc, head = esegui(["git", "rev-parse", "HEAD"], cwd=cwd)
    head = head.strip() if rc == 0 else ""
    rc2, st = esegui(["git", "status", "--porcelain", "--untracked-files=no"], cwd=cwd)
    ok = rc == 0 and rc2 == 0 and head == f["commit"] and st.strip() == "" and ep.RE_COMMIT.match(head) is not None
    return [("CI-012", "PASS" if ok else "FAIL", dict(cm, head=head or "?"))]


def prova_sessione(job, f, cm, opz):
    """CI-019 · the run identifies itself: run id, attempt, repository and commit are present and well formed."""
    ok = all((ep.RE_NUMERO.match(f["run_id"]) is not None, ep.RE_NUMERO.match(f["run_attempt"]) is not None, ep.RE_REPOSITORY.match(f["repository"]) is not None, ep.RE_COMMIT.match(f["commit"]) is not None))
    return [("CI-019", "PASS" if ok else "FAIL", dict(cm, repository=f["repository"], evento=f["event_name"]))]


def prova_pulito(job, f, cm, opz):
    """CI-020 · the runner is hosted by GitHub (RUNNER_ENVIRONMENT) and the working tree has NO file besides the committed ones (run right after the checkout, before any build)."""
    cwd = opz.get("radice") or "."
    rc, st = esegui(["git", "status", "--porcelain", "--ignored"], cwd=cwd)
    ok = f["runner_environment"] == "github-hosted" and rc == 0 and st.strip() == ""
    return [("CI-020", "PASS" if ok else "FAIL", dict(cm, runner_environment=f["runner_environment"] or "?", git_status_righe=len([x for x in st.split("\n") if x.strip()])))]


def prova_aggregazione(job, f, cm, opz):
    """CI-013 · the aggregator downloaded the artifacts of the platform jobs and the digest it RECOMPUTES for each is the one the job wrote."""
    dl = opz.get("artefatti") or ""
    visti, ok = 0, True
    for jid in ("qualifica-linux", "qualifica-windows"):
        base = os.path.join(dl, ARTEFATTO_DI[jid])
        cj = trova_ci_job(base)
        if cj is None:
            continue
        try:
            rec = json.load(open(os.path.join(cj, "ci_job.json"), encoding="utf-8"))
            testo, _n = elenco_artefatto(base, rec["artefatto"]["radici"])
        except (OSError, ValueError, KeyError, TypeError):
            ok = False
            continue
        visti += 1
        if hashlib.sha256(testo.encode("utf-8")).hexdigest() != rec["artefatto"]["sha256"]:
            ok = False
    return [("CI-013", "PASS" if (ok and visti > 0) else "FAIL", dict(cm, artefatti=visti))]


def prova_nogo(job, f, cm, opz):
    """CI-014 · the STRICT verifier of G00, run on an EMPTY evidence folder, exits with a code that is not 0: a NO-GO stops the job (and with it the release candidate)."""
    vuota = tempfile.mkdtemp(prefix="evidenze_vuote_")
    try:
        rc, _o = esegui(python_senza_bytecode(os.path.join(AQUI, "verifica_roadmap.py"), "--strict", "--gate", "G00", "--versione", opz.get("versione") or "0.0.0.1", "--radice", opz.get("radice") or os.path.dirname(AQUI),
                                              "--evidenze", vuota, "--no-scrivi"))
    finally:
        shutil.rmtree(vuota, ignore_errors=True)
    return [("CI-014", "PASS" if rc not in (0, 127) else "FAIL", dict(cm, verificatore_exit=rc))]


def prova_versione(job, f, cm, opz):
    """CI-015 · the evidence tree is accepted for ITS version and REFUSED for another one."""
    albero, v = opz.get("albero") or "", opz.get("versione") or ""
    rc_ok, _a = esegui(python_senza_bytecode(os.path.join(AQUI, "evidenze_portabili.py"), albero, "--versione", v))
    rc_no, _b = esegui(python_senza_bytecode(os.path.join(AQUI, "evidenze_portabili.py"), albero, "--versione", "0.0.0.1"))
    return [("CI-015", "PASS" if (rc_ok == 0 and rc_no == 1) else "FAIL", dict(cm, accettata_exit=rc_ok, altra_versione_exit=rc_no))]


def prova_pacchetto(job, f, cm, opz):
    """CI-018 · the source package made in this run passes tools/verifica_pacchetto.py (CRC, manifest, hash)."""
    z = opz.get("zip") or ""
    rc, _o = esegui(python_senza_bytecode(os.path.join(AQUI, "verifica_pacchetto.py"), z, "--versione", opz.get("versione") or ""))
    return [("CI-018", "PASS" if rc == 0 else "FAIL", dict(cm, pacchetto_sha256=ep.sha256_file(z) if os.path.isfile(z) else "?", verifica_exit=rc))]


def prova_indipendente(job, f, cm, opz):
    """The INDEPENDENT verification (job «verifica-indipendente», a fresh runner): it received the two zips as artifacts and verifies them: the source package (CRC, manifest, hash), the evidence zip extracted in a NEW folder
    (offline integrity), the same source hash in both. It records the machine (host hash) and the manifest of the tree it verified."""
    import verifica_roadmap as vr
    zs, ze, v = opz.get("zip") or "", opz.get("zip_evidenze") or "", opz.get("versione") or ""
    motivi = []
    rc, _o = esegui(python_senza_bytecode(os.path.join(AQUI, "verifica_pacchetto.py"), zs, "--versione", v))
    if rc != 0:
        motivi.append("verifica_pacchetto_exit_%d" % rc)
    dest = tempfile.mkdtemp(prefix="evidenze_estratte_")
    man_sha = ""
    try:
        try:
            with zipfile.ZipFile(ze) as zf:
                zf.extractall(dest)
            albero = None   # the folder that holds manifest_sha256.json and index.json: the zip root, or one folder down (`python -m zipfile -c e.zip evidence` stores «evidence/...»)
            for livello in (dest,) + tuple(os.path.join(dest, x) for x in sorted(os.listdir(dest))):
                if os.path.isfile(os.path.join(livello, "manifest_sha256.json")) and os.path.isfile(os.path.join(livello, "index.json")):
                    albero = livello
                    break
            if albero is None:
                raise ValueError("lo zip delle evidenze non contiene un albero con manifest_sha256.json e index.json")
            rc2, _o2 = esegui(python_senza_bytecode(os.path.join(AQUI, "evidenze_portabili.py"), albero, "--versione", v))
            if rc2 != 0:
                motivi.append("evidenze_portabili_exit_%d" % rc2)
            man_sha = ep.sha256_file(os.path.join(albero, "manifest_sha256.json"))
            prov = json.load(open(os.path.join(albero, "provenance.json"), encoding="utf-8"))
            h_pacchetto, _pieno = vr.hash_da_pacchetto(zs, v)
            if prov.get("hash_sorgente") != h_pacchetto:
                motivi.append("hash_sorgente_del_pacchetto_diverso_da_quello_delle_evidenze")
            os.makedirs(opz["cartella"], exist_ok=True)
            shutil.copyfile(os.path.join(albero, "manifest_sha256.json"), os.path.join(opz["cartella"], "manifest_albero_verificato.json"))
        except (OSError, ValueError, zipfile.BadZipFile, KeyError) as e:
            motivi.append("errore_%s" % type(e).__name__)
    finally:
        shutil.rmtree(dest, ignore_errors=True)
    host = ep.host_hash()
    if opz.get("log"):   # v0.4.43.3 correction cycle 1 (H-3): the job's OWN log: the run it belongs to (CI_ENV) and the host hash COMPUTED here, which the verifier compares with the record of the job and the proof line
        os.makedirs(os.path.dirname(os.path.abspath(opz["log"])), exist_ok=True)
        with open(opz["log"], "w", encoding="utf-8", newline="\n") as fh:
            fh.write("== %s verifica indipendente\n" % dt.datetime.now().strftime("%H:%M:%S"))
            if ep.riga_ci_env():
                fh.write(ep.riga_ci_env() + "\n")
            fh.write("%s %s\n" % (ep.RIGA_HOST, host))
            fh.write("pacchetto %s\nevidenze %s\nmotivi %s\n" % (zs, ze, ",".join(motivi) or "nessuno"))
    return [("INDIPENDENTE", "PASS" if not motivi else "FAIL", dict(cm, host=host, pacchetto=ep.sha256_file(zs) if os.path.isfile(zs) else "?", albero=man_sha or "?", evidenze=ep.sha256_file(ze) if os.path.isfile(ze) else "?",
                                                                    motivi=",".join(motivi)))]


PROVE = {"canarino": prova_canarino, "log-caricati": prova_log_caricati, "baseline": prova_baseline, "windows": prova_windows, "commit": prova_commit, "sessione": prova_sessione, "pulito": prova_pulito,
         "aggregazione": prova_aggregazione, "nogo": prova_nogo, "versione": prova_versione, "pacchetto": prova_pacchetto, "indipendente": prova_indipendente}


# ------------------------------------------------------------------------------------------------------------------------------ the job record
def scrivi_job(cartella, job, conclusione, artefatto, base, radici, f=None, root=".", sintetico=False, host=None):
    """ci_job.json and artefatto_elenco.txt of ONE job. Returns the record."""
    f = f or fatti_della_corsa()
    testo, n = elenco_artefatto(base, radici)
    os.makedirs(cartella, exist_ok=True)
    with open(os.path.join(cartella, "artefatto_elenco.txt"), "w", encoding="utf-8", newline="\n") as fh:
        fh.write(testo)
    try:
        with open(os.path.join(root, *f["workflow_file"].split("/")), "rb") as fh:
            wf_sha = ep.sha256_bytes(fh.read())
    except OSError:
        wf_sha = ""
    rec = {"schema": ep.SCHEMA_CI_JOB, "sintetico": bool(sintetico), "job": job, "runner_os": f["runner_os"], "runner_environment": f["runner_environment"], "conclusione": conclusione,
           "run_id": f["run_id"], "run_attempt": f["run_attempt"], "workflow": f["workflow"], "workflow_file": f["workflow_file"], "workflow_sha256": wf_sha, "repository": f["repository"], "commit": f["commit"],
           "event_name": f["event_name"], "ref": f["ref"], "host_hash": host or ep.host_hash(), "generato_utc": adesso_utc(),
           "artefatto": {"nome": artefatto, "sha256": hashlib.sha256(testo.encode("utf-8")).hexdigest(), "file": n, "radici": list(radici)}}
    ep.scrivi_json(os.path.join(cartella, "ci_job.json"), rec)
    return rec


def trova_ci_job(base):
    """The folder named `ci_job` inside a downloaded artifact folder (a single one), or None."""
    for d, ds, _fs in os.walk(base):
        if "ci_job" in ds:
            return os.path.join(d, "ci_job")
    return None


# ------------------------------------------------------------------------------------------------------------------------------ the aggregate
def assembla(albero, versione, artefatti, esiti, radice, f=None, adesso=None, ammetti_sintetico=False):
    """Writes <albero>/ci/** and rewrites the manifest. `esiti`: {job: needs.<job>.result} as GitHub reports them (success, failure, cancelled, skipped). A job whose artifact is not there is left out (missing or cancelled:
    the verifier says NOT_RUN for what needs it) or, when GitHub says it FAILED, kept with `senza_artefatto` (the verifier says FAIL). Returns (ci_run dict, [sentences of problems])."""
    f = f or fatti_della_corsa()
    prob = []
    prov = json.load(open(os.path.join(albero, "provenance.json"), encoding="utf-8"))
    man_vecchio = json.load(open(os.path.join(albero, "manifest_sha256.json"), encoding="utf-8"))
    ci_dir = os.path.join(albero, "ci")
    os.makedirs(ci_dir, exist_ok=True)
    jobs = []
    wf_sha = None
    sintetico_visto = False
    prove_per_job = {}
    for jid in ("qualifica-linux", "qualifica-windows", "qualifica-evidenze", ep.JOB_INDIPENDENTE):
        base = os.path.join(artefatti, ARTEFATTO_DI[jid])
        esito = esiti.get(jid)
        cj = trova_ci_job(base) if os.path.isdir(base) else None
        if cj is None or not os.path.isfile(os.path.join(cj, "ci_job.json")):
            if esito == "failure":
                jobs.append({"id": jid, "runner_os": ep.OS_DEL_JOB[jid], "conclusione": "failure", "senza_artefatto": True})
            elif esito not in (None, "skipped", "cancelled"):
                prob.append("il job %s risulta %s ma il suo artefatto %s non c'e' o non ha ci_job.json" % (jid, esito, ARTEFATTO_DI[jid]))
            continue
        with open(os.path.join(cj, "ci_job.json"), "rb") as fh:
            rec = json.loads(fh.read().decode("utf-8"))
        if rec.get("sintetico") is True:
            if not ammetti_sintetico:   # `ammetti_sintetico` is a parameter of the FUNCTION, used only by tools/test_ci_v04433.py; the command line never sets it
                prob.append("il record del job %s e' SINTETICO: la raccolta lo rifiuta sempre (mai evidenza reale)" % jid)
                continue
            sintetico_visto = True
        wf_sha = wf_sha or rec.get("workflow_sha256")
        dest = os.path.join(ci_dir, jid)
        os.makedirs(dest, exist_ok=True)
        shutil.copyfile(os.path.join(cj, "ci_job.json"), os.path.join(dest, "ci_job.json"))
        pr = os.path.join(cj, "ci_prove.txt")
        shutil.copyfile(pr, os.path.join(dest, "ci_prove.txt")) if os.path.isfile(pr) else open(os.path.join(dest, "ci_prove.txt"), "w").close()
        testo, _n = elenco_artefatto(base, rec["artefatto"]["radici"])
        with open(os.path.join(dest, "artefatto_elenco.txt"), "w", encoding="utf-8", newline="\n") as fh:
            fh.write(testo)
        ricalcolato = hashlib.sha256(testo.encode("utf-8")).hexdigest()
        concl = esito or rec.get("conclusione")
        if esito == "success" and rec.get("conclusione") not in ("success", None):
            concl = rec["conclusione"]   # the job itself says it failed: the worst wins
        if concl == "skipped":
            continue
        jobs.append({"id": jid, "runner_os": rec.get("runner_os"), "conclusione": concl, "conclusione_dichiarata_dal_job": rec.get("conclusione"), "file": "ci/%s/ci_job.json" % jid,
                     "artefatto": {"nome": rec["artefatto"]["nome"], "sha256": rec["artefatto"]["sha256"], "sha256_ricalcolato": ricalcolato}})
        prove_per_job[jid] = open(os.path.join(dest, "ci_prove.txt"), encoding="utf-8", errors="replace").read()
        if jid == ep.JOB_INDIPENDENTE:   # H-3: the independent job's own log goes into the tree (ci/verifica-indipendente/log.txt): the verifier reads the run id and the host hash computed there
            for d_, _ds_, fs_ in os.walk(base):
                if "log.txt" in fs_ and os.path.basename(d_) == "verifica":
                    shutil.copyfile(os.path.join(d_, "log.txt"), os.path.join(dest, "log.txt"))
    vi = None
    d_ind = os.path.join(artefatti, ARTEFATTO_DI[ep.JOB_INDIPENDENTE])
    cj_ind = trova_ci_job(d_ind) if os.path.isdir(d_ind) else None
    if cj_ind is not None and ep.JOB_INDIPENDENTE in prove_per_job:
        mf = None
        for d, _ds, fs in os.walk(d_ind):
            if "manifest_albero_verificato.json" in fs:
                mf = os.path.join(d, "manifest_albero_verificato.json")
        righe, _p = ep.righe_di_prova_ci(prove_per_job[ep.JOB_INDIPENDENTE], ep.JOB_INDIPENDENTE)
        ind = [r for r in righe if r[1] == "INDIPENDENTE" and r[3] == "PASS"]
        if mf and ind:
            shutil.copyfile(mf, os.path.join(albero, *ep.FILE_CI_MANIFEST_VERIFICATO.split("/")))
            kv = ind[0][4]
            vi = {"job": ep.JOB_INDIPENDENTE, "manifest_albero_verificato_sha256": ep.sha256_file(mf), "zip_sorgenti_sha256": kv.get("pacchetto"), "zip_evidenze_sha256": kv.get("evidenze")}
    derivato = {}
    for jid, testo in prove_per_job.items():
        righe, _p = ep.righe_di_prova_ci(testo, jid)
        for (n, cid, _j, _e, _kv, riga) in righe:
            if cid.startswith("CI-"):
                derivato.setdefault(cid, []).append({"job": jid, "file": "ci/%s/ci_prove.txt" % jid, "riga_numero": n, "riga": riga})
    if not wf_sha:   # every job failed before writing its record: the workflow file of the checkout is what ran
        try:
            with open(os.path.join(radice or ".", *f["workflow_file"].split("/")), "rb") as fh:
                wf_sha = ep.sha256_bytes(fh.read())
        except OSError:
            wf_sha = None
    run = {"schema": ep.SCHEMA_CI_RUN, "sintetico": sintetico_visto, "run_id": f["run_id"], "run_attempt": f["run_attempt"], "sessione": sessione_di(f), "repository": f["repository"], "commit": f["commit"],
           "event_name": f["event_name"], "ref": f["ref"], "versione": versione, "hash_sorgente": prov.get("hash_sorgente"),
           "workflow": {"nome": f["workflow"], "file": f["workflow_file"], "sha256": wf_sha or ""}, "generato_utc": adesso or adesso_utc(), "jobs": jobs,
           "requisiti": [{"id": i, "prove": derivato[i]} for i in sorted(derivato)]}
    if vi:
        run["verifica_indipendente"] = vi
    ep.scrivi_json(os.path.join(ci_dir, "ci_run.json"), run)
    ep.scrivi_manifest(albero, man_vecchio.get("uscite_verificatore", []))
    return run, prob


# ------------------------------------------------------------------------------------------------------------------------------ command line
def opzioni(a, nomi_valore, nomi_lista=()):
    """Splits `a` into ({name: value}, {name: [values]}, positional). A list option takes every value up to the next option."""
    val, lst, pos = {}, {}, []
    i = 0
    while i < len(a):
        x = a[i]
        if x in nomi_valore and i + 1 < len(a):
            val[x] = a[i + 1]
            i += 2
        elif x in nomi_lista:
            i += 1
            lst[x] = []
            while i < len(a) and not a[i].startswith("--"):
                lst[x].append(a[i])
                i += 1
        elif x.startswith("--"):
            raise ValueError("argomento sconosciuto o senza valore: %s" % x)
        else:
            pos.append(x)
            i += 1
    return val, lst, pos


def main(argv):
    a = list(argv[1:])
    if not a or a[0] not in ("prova", "job", "assembla"):
        print(__doc__)
        return 2
    cmd = a.pop(0)
    try:
        if cmd == "prova":
            val, lst, pos = opzioni(a, ("--job", "--cartella", "--radice", "--versione", "--hash", "--hash-da", "--albero", "--artefatti", "--zip", "--zip-evidenze", "--log"), ("--cartelle",))
            if len(pos) != 2 or pos[1] not in PROVE or not val.get("--job"):
                print("uso: prova <cartella ci_job> <%s> --job <job> [opzioni]" % "|".join(PROVE), file=sys.stderr)
                return 2
            cart, nome = pos
            f = fatti_della_corsa()
            h = val.get("--hash")
            if val.get("--hash-da"):
                h = open(val["--hash-da"], encoding="utf-8").read().strip().split("\n")[-1].strip()
            cm = comuni(f, h if (h and ep.RE_HASH.match(h)) else None, val.get("--versione"))
            opz = {"cartella": val.get("--cartella") or cart, "radice": val.get("--radice"), "versione": val.get("--versione"), "albero": val.get("--albero"), "artefatti": val.get("--artefatti"), "zip": val.get("--zip"),
                   "zip_evidenze": val.get("--zip-evidenze"), "cartelle": lst.get("--cartelle"), "log": val.get("--log")}
            ris = PROVE[nome](val["--job"], f, cm, opz)
            peggio = 0
            for (id_, esito, kv) in ris:
                scrivi_riga(cart, riga_prova(id_, val["--job"], esito, **kv))
                peggio = 1 if esito == "FAIL" else peggio
            return peggio
        if cmd == "job":
            val, lst, pos = opzioni(a, ("--job", "--conclusione", "--artefatto", "--base", "--radice"), ("--radici",))
            if len(pos) != 1 or not all(val.get(k) for k in ("--job", "--conclusione", "--artefatto", "--base")) or not lst.get("--radici"):
                print("uso: job <cartella ci_job> --job J --conclusione C --artefatto N --base D --radici R...", file=sys.stderr)
                return 2
            if val["--conclusione"] not in ep.CONCLUSIONI_CI:
                print("--conclusione deve essere success, failure o cancelled", file=sys.stderr)
                return 2
            rec = scrivi_job(pos[0], val["--job"], val["--conclusione"], val["--artefatto"], val["--base"], lst["--radici"], root=val.get("--radice") or ".")
            print("ci_job.json scritto: job %s, conclusione %s, artefatto %s (%d file, sha256 %s)" % (rec["job"], rec["conclusione"], rec["artefatto"]["nome"], rec["artefatto"]["file"], rec["artefatto"]["sha256"]))
            return 0
        val, lst, pos = opzioni(a, ("--versione", "--artefatti", "--radice"), ("--esito",))
        if len(pos) != 1 or not val.get("--versione") or not val.get("--artefatti"):
            print("uso: assembla <albero> --versione V --artefatti <cartella> --esito job=risultato ...", file=sys.stderr)
            return 2
        esiti = {}
        for x in lst.get("--esito", []):
            j, _s, r = x.partition("=")
            esiti[j] = r
        run, prob = assembla(os.path.abspath(pos[0]), val["--versione"], os.path.abspath(val["--artefatti"]), esiti, val.get("--radice") or ".")
        for p in prob:
            print("PROBLEMA: " + p, file=sys.stderr)
        print("ci/ci_run.json scritto: corsa %s, tentativo %s, commit %s, %d job (%s)" % (run["run_id"], run["run_attempt"], run["commit"][:12], len(run["jobs"]), ", ".join("%s=%s" % (j["id"], j["conclusione"]) for j in run["jobs"])))
        return 2 if prob else 0
    except (ValueError, OSError, KeyError) as e:
        print("Errore: %s" % e, file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
