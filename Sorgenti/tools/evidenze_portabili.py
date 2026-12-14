#!/usr/bin/env python3
"""v0.4.43.2 (phases B and C) - the PORTABLE evidence tree and the three independent dimensions of a result. A pure module (standard library only, no port, no product): tools/raccogli_evidenze.py writes
the tree with it and tools/verifica_roadmap.py reads it back with it, so that both apply the same rules. The rules are written in tools/roadmap/SCHEMA_EVIDENZE.md (section 9) and docs/RAPPORTO_EVIDENZE.md.

THE TREE (relative paths only, POSIX separators):
  manifest_sha256.json   every collected file with its sha256 (`file`), and the names of the files that the VERIFIER writes afterwards (`uscite_verificatore`: not evidence, rewritten at every run, no hash)
  index.json             the evidence records: unique ids, their file, the category, what each one depends on (acyclic)
  provenance.json        which software version, which source hash, which test session, which machine and tools produced the tree; the limit of what the hashes prove
  linux/ windows/ contract_checks/ sql_checks/ browser_checks/ api_security/ backup_restore/ regression_checks/ stress_tests/ mathematical_checks/ roadmap/   the records (*.json) and the logs they point to
  gate_g00.json          written by the verifier (an output)

THE THREE DIMENSIONS (never one «PASS» that says everything): execution_status (EXECUTED, NOT_RUN, SKIPPED, BLOCKED, ERROR), test_status (TEST_PASS, TEST_FAIL, NOT_EVALUATED), requirement_status
(REQUIREMENT_PASS, REQUIREMENT_FAIL, REQUIREMENT_UNKNOWN, NOT_APPLICABLE). A diagnostic test that passes while it documents a defect of the product is TEST_PASS + REQUIREMENT_FAIL. Which log lines mean
«requirement not met» is DATA (tools/roadmap/requisiti_diagnostici.json), read from the logs' own markers; without a marker the requirement of a diagnostic check is REQUIREMENT_UNKNOWN, never PASS.

INTEGRITY IS NOT AUTHENTICITY: the manifest proves that the files are the ones listed (nobody changed a byte after the collection); it does not prove that the results are genuine: whoever can write a
log and a manifest can write a coherent pair. The authority is the CI run (or the coordinator's machine) that produced the tree. Nothing here is a signature.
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
import hashlib
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import verifica_pacchetto as vp  # noqa: E402  (unsafe(): the path rules of the package verifier, one definition)

SCHEMA_EVIDENZA_2 = "swissfm-evidenza/2"
SCHEMA_MANIFEST = "swissfm-evidenze-manifest/1"
SCHEMA_INDICE = "swissfm-evidenze-indice/1"
SCHEMA_PROVENIENZA = "swissfm-evidenze-provenienza/1"
CATEGORIE = ("linux", "windows", "contract_checks", "sql_checks", "browser_checks", "api_security", "backup_restore", "regression_checks", "stress_tests", "mathematical_checks", "roadmap")
FILE_MANIFEST, FILE_INDICE, FILE_PROVENIENZA, FILE_GATE = "manifest_sha256.json", "index.json", "provenance.json", "gate_g00.json"
FILE_DI_RADICE = (FILE_MANIFEST, FILE_INDICE, FILE_PROVENIENZA, FILE_GATE)
STATI_ESECUZIONE = ("EXECUTED", "NOT_RUN", "SKIPPED", "BLOCKED", "ERROR")
STATI_TEST = ("TEST_PASS", "TEST_FAIL", "NOT_EVALUATED")
STATI_REQUISITO = ("REQUIREMENT_PASS", "REQUIREMENT_FAIL", "REQUIREMENT_UNKNOWN", "NOT_APPLICABLE")
GRAVITA = ("CRITICAL", "HIGH", "MEDIUM", "LOW")
RE_HASH = re.compile(r"^[0-9a-f]{64}$")
RE_ID = re.compile(r"^[A-Za-z0-9][A-Za-z0-9_.:@+-]{2,127}$")
RE_RISCHIO = re.compile(r"^RR-\d{2}$")
RE_GATE = re.compile(r"^G\d{2}$")
RE_UTC = re.compile(r"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?Z$")
# the fields every evidence record must carry (specification 0.4.43.2, phase B). A value may be null ONLY where the field is in NULLABILI and then the reason is in `motivi_null`.
CAMPI_OBBLIGATORI = ("schema", "schema_versione", "id", "versione", "git_commit", "hash_sorgente", "id_sessione", "ambiente", "comando", "codice_uscita", "execution_status", "test_status", "requirement_status",
                     "data", "durata_secondi", "cartella_log", "percorso_log", "hash_log", "limitazioni", "condizioni_non_applicabilita", "passi", "controlli")
# v0.4.43.3 (phase B): the PROVENANCE OF A CI RUN. A CI requirement is proved by a record that the workflow itself writes (tools/ci_provenienza.py) and that sits in the tree (ci/ci_run.json): see valuta_ci.
SCHEMA_CI_RUN = "swissfm-ci-run/1"
SCHEMA_CI_JOB = "swissfm-ci-job/1"
FILE_CI_RUN = "ci/ci_run.json"
FILE_CI_MANIFEST_VERIFICATO = "ci/manifest_albero_verificato.json"
JOB_QUALIFICA = ("qualifica-linux", "qualifica-windows", "qualifica-evidenze")
JOB_INDIPENDENTE = "verifica-indipendente"
OS_DEL_JOB = {"qualifica-linux": "Linux", "qualifica-windows": "Windows", "qualifica-evidenze": "Linux", JOB_INDIPENDENTE: "Linux"}
CONCLUSIONI_CI = ("success", "failure", "cancelled")
SBLOCCHI = ("altra_macchina", "provenienza_ci")
RE_CI_PROVA = re.compile(r"^CI_PROVA (CI-\d{3}|INDIPENDENTE) (\S+) (PASS|FAIL)(?: (.*))?$")
RE_NUMERO = re.compile(r"^\d{1,20}$")
RE_REPOSITORY = re.compile(r"^[A-Za-z0-9_.-]{1,100}/[A-Za-z0-9_.-]{1,100}$")
RE_COMMIT = re.compile(r"^[0-9a-f]{40}([0-9a-f]{24})?$")
# TESTS ONLY: a provenance marked `sintetico` (built inside a test to prove the derivation) is refused by every program (the collector refuses it too, always). The tests of tools/test_ci_v04433.py set this to True
# in THEIR OWN process to prove that a complete record leads G00 to PASS; no command line, no environment variable, no file can switch it on.
AMMETTI_SINTETICO = False

CAMPI_AMBIENTE = ("piattaforma", "sistema_operativo", "architettura", "versione_sdk", "dipendenze")
NULLABILI = ("git_commit", "hash_sorgente", "codice_uscita", "durata_secondi", "percorso_log", "hash_log", "ambiente.sistema_operativo", "ambiente.architettura", "ambiente.versione_sdk")
CHIAVI_OPERATIVE = ("cartella_log", "percorso_log", "file", "dipende_da", "riferimenti", "percorso")   # a value under one of these keys is a reference the verifier FOLLOWS: it must be a safe relative path


def sha256_bytes(b):
    return hashlib.sha256(b).hexdigest()


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for blocco in iter(lambda: fh.read(1 << 20), b""):
            h.update(blocco)
    return h.hexdigest()


# ------------------------------------------------------------------------------------------------------------------------------ paths
def percorso_non_sicuro(p):
    """The reason a reference is not a safe RELATIVE path, or None. Absolute paths (POSIX, drive letter, UNC), «..», backslashes, control characters, Windows-reserved names: all refused (EVD-005, EVD-006)."""
    if not isinstance(p, str) or not p:
        return "riferimento vuoto o non testuale"
    if p.startswith("//") or p.startswith("\\\\"):
        return "percorso di rete (UNC)"
    r = vp.unsafe(p)
    return r


def riferimenti_operativi(obj, dove=""):
    """[(where, value)] of every string under an operative key (CHIAVI_OPERATIVE) anywhere in a JSON value: lists of strings count one by one. Free text (limitazioni, note, ultime_righe) is NOT an operative reference."""
    out = []
    if isinstance(obj, dict):
        for k, v in obj.items():
            q = "%s.%s" % (dove, k) if dove else k
            if k == "motivi_null":
                continue   # free text that explains a null value: not a reference
            if k in CHIAVI_OPERATIVE:
                for s in (v if isinstance(v, list) else [v]):
                    if isinstance(s, str):
                        out.append((q, s))
                    elif s is not None:
                        out.append((q, s))
            if isinstance(v, (dict, list)):
                out += riferimenti_operativi(v, q)
    elif isinstance(obj, list):
        for i, v in enumerate(obj):
            if isinstance(v, (dict, list)):
                out += riferimenti_operativi(v, "%s[%d]" % (dove, i))
    return out


# ------------------------------------------------------------------------------------------------------------------------------ the three dimensions
def combinazione_incoerente(ex, te, rq, motivo_na=None, atomico=True):
    """The sentences that say why (execution, test, requirement) cannot be true together (RES-011). The rules, for ONE atomic result:
      * a value outside the three vocabularies is refused;
      * what was not EXECUTED has no test outcome (NOT_EVALUATED) and its requirement is only UNKNOWN or NOT_APPLICABLE: a check that did not run proves nothing (RES-004);
      * TEST_FAIL: the requirement is UNKNOWN or FAIL (the failure may be of the test, not of the product), never PASS and never NOT_APPLICABLE;
      * REQUIREMENT_PASS needs EXECUTED + TEST_PASS;
      * NOT_APPLICABLE needs a stated reason and nothing executed (RES-006)."""
    err = []
    if ex not in STATI_ESECUZIONE:
        err.append("execution_status %r non ammesso (%s)" % (ex, ", ".join(STATI_ESECUZIONE)))
    if te not in STATI_TEST:
        err.append("test_status %r non ammesso (%s)" % (te, ", ".join(STATI_TEST)))
    if rq not in STATI_REQUISITO:
        err.append("requirement_status %r non ammesso (%s)" % (rq, ", ".join(STATI_REQUISITO)))
    if err or not atomico:
        return err
    if ex != "EXECUTED":
        if te != "NOT_EVALUATED":
            err.append("%s ma test_status %s: cio' che non e' stato eseguito non ha un esito di prova" % (ex, te))
        if rq not in ("REQUIREMENT_UNKNOWN", "NOT_APPLICABLE"):
            err.append("%s ma requirement_status %s: una prova non eseguita non puo' dire nulla del requisito (solo REQUIREMENT_UNKNOWN o NOT_APPLICABLE)" % (ex, rq))
    else:
        if te == "NOT_EVALUATED" and rq not in ("REQUIREMENT_UNKNOWN", "NOT_APPLICABLE"):
            err.append("EXECUTED con test_status NOT_EVALUATED ma requirement_status %s: senza un esito della prova il requisito e' REQUIREMENT_UNKNOWN" % rq)
        if rq == "NOT_APPLICABLE":
            err.append("NOT_APPLICABLE ma la prova risulta EXECUTED: cio' che non si applica non si esegue")
    if te == "TEST_FAIL" and rq in ("REQUIREMENT_PASS", "NOT_APPLICABLE"):
        err.append("TEST_FAIL con %s: una prova fallita non puo' attestare il requisito (REQUIREMENT_UNKNOWN o REQUIREMENT_FAIL)" % rq)
    if rq == "REQUIREMENT_PASS" and (ex != "EXECUTED" or te != "TEST_PASS"):
        if not any("REQUIREMENT_PASS" in e for e in err):
            err.append("REQUIREMENT_PASS richiede EXECUTED e TEST_PASS (qui %s, %s)" % (ex, te))
    if rq == "NOT_APPLICABLE" and not (isinstance(motivo_na, str) and motivo_na.strip()):
        err.append("NOT_APPLICABLE senza motivo (motivo_non_applicabilita): la non applicabilita' va motivata")
    return err


def dimensioni_da_stato(stato):
    """(execution_status, test_status) for the derived state of a check or step: PASS, FAIL, NOT_RUN, SKIP (the states of tools/verifica_roadmap.py). SKIP and NOT_RUN were not evaluated."""
    if stato == "PASS":
        return "EXECUTED", "TEST_PASS"
    if stato == "FAIL":
        return "EXECUTED", "TEST_FAIL"
    if stato == "SKIP":
        return "SKIPPED", "NOT_EVALUATED"
    return "NOT_RUN", "NOT_EVALUATED"


def carica_diagnostici(raw_o_path):
    """The diagnostics data (tools/roadmap/requisiti_diagnostici.json) as {id: entry}; accepts bytes or a path. ValueError with a sentence when it is not valid."""
    if isinstance(raw_o_path, (bytes, bytearray)):
        d = json.loads(bytes(raw_o_path).decode("utf-8"))
    else:
        with open(raw_o_path, "rb") as fh:
            d = json.loads(fh.read().decode("utf-8"))
    if not isinstance(d, dict) or d.get("schema") != "swissfm-requisiti-diagnostici/1" or not isinstance(d.get("diagnostici"), list):
        raise ValueError("requisiti_diagnostici.json: schema mancante o sconosciuto")
    out = {}
    for e in d["diagnostici"]:
        if not isinstance(e, dict) or not isinstance(e.get("id"), str) or e["id"] in out:
            raise ValueError("requisiti_diagnostici.json: voce senza id o con id doppio")
        if e.get("severity") not in GRAVITA or not RE_RISCHIO.match(str(e.get("risk_id"))) or not RE_GATE.match(str(e.get("target_gate"))):
            raise ValueError("requisiti_diagnostici.json: %s senza severity, risk_id o target_gate validi" % e["id"])
        if "rischio_per_nessuno" in e and not (isinstance(e["rischio_per_nessuno"], str) and RE_RISCHIO.match(e["rischio_per_nessuno"])):
            raise ValueError("requisiti_diagnostici.json: %s ha un rischio_per_nessuno che non e' del tipo RR-nn" % e["id"])
        pl = e.get("prova_limitata")
        if pl is not None:   # v0.4.43.3 (QUA-012): a limited proof is never a PERMANENT block: unless the test proves the whole requirement it names the evidence that unlocks it (and that evidence must be one the verifier knows)
            if not isinstance(pl, dict):
                raise ValueError("requisiti_diagnostici.json: %s ha una prova_limitata che non e' un oggetto" % e["id"])
            if pl.get("requisito_provato") is not True:
                if pl.get("sblocco") not in SBLOCCHI:
                    raise ValueError("requisiti_diagnostici.json: %s ha una prova_limitata senza uno `sblocco` noto (%s): un requisito che nessuna evidenza puo' mai provare sarebbe un blocco permanente artificiale" % (e["id"], ", ".join(SBLOCCHI)))
                if pl["sblocco"] == "provenienza_ci" and not (isinstance(pl.get("job_richiesti"), list) and pl["job_richiesti"] and all(j in JOB_QUALIFICA for j in pl["job_richiesti"])):
                    raise ValueError("requisiti_diagnostici.json: %s sblocco provenienza_ci senza `job_richiesti` fra %s" % (e["id"], ", ".join(JOB_QUALIFICA)))
        for r in e.get("regole", []):
            if r.get("tipo") == "riga":
                re.compile(r["espressione"])
            elif r.get("tipo") == "misura":
                if r.get("operatore") not in (">", ">=", "<", "<=", "==", "!="):
                    raise ValueError("requisiti_diagnostici.json: %s regola con operatore non valido" % e["id"])
            else:
                raise ValueError("requisiti_diagnostici.json: %s regola di tipo sconosciuto %r" % (e["id"], r.get("tipo")))
        out[e["id"]] = e
    na = {}
    for n in d.get("non_applicabilita", []):
        na[(n["check_id"], n["piattaforma"])] = n["motivo"]
    return out, na


# v0.4.43.2 correction cycle 1 (G-9): BOTH printed forms of both markers, with and without the colon after the id: `LIMITE_NOTO <id> <risk or NESSUNO> <json>`, `REQUISITO_NON_SODDISFATTO <id> <risk or NESSUNO> <json>`
# (the form the 0.4.43.2 suites print), the same with `<id>:`, and the older free-text form `LIMITE_NOTO <id>: <text>` (tools/comune_v0443.py, test_riserve_v04431 before 0.4.43.2).
# DECISION (to be confirmed by the owner): a marker of either kind DOCUMENTS AN UNMET REQUIREMENT that the test observed while it passed, so it is never REQUIREMENT_PASS: REQUIREMENT_FAIL when a risk id is known (an explicit RR-nn, or
# NESSUNO mapped by the data `rischio_per_nessuno`, or the risk of the check's own entry in requisiti_diagnostici.json), otherwise REQUIREMENT_UNKNOWN with the reason «da assegnare un rischio» (never a made-up id, never PASS).
RE_MARCATORE = re.compile(r"^\s*REQUISITO_NON_SODDISFATTO (\S+?):? (RR-\d{2}|NESSUNO) (\{.*\})\s*$")
RE_LIMITE_MARCATORE = re.compile(r"^\s*LIMITE_NOTO (\S+?):? (RR-\d{2}|NESSUNO) (\{.*\})\s*$")
RE_LIMITE = re.compile(r"^\s*LIMITE_NOTO (\S+?):(?:\s|$)")   # free text after the colon (no risk, no json)
RE_REQUISITO_LIBERO = re.compile(r"^\s*REQUISITO_NON_SODDISFATTO (\S+?):(?:\s|$)")
RE_MISURA = re.compile(r"^\s*\[misura\] (.+?) = (\{.*\})\s*$")


def _confronta(a, op, b):
    try:
        return {">": a > b, ">=": a >= b, "<": a < b, "<=": a <= b, "==": a == b, "!=": a != b}[op]
    except TypeError:
        return False


def deriva_requisito(check_id, righe, diagnostici, esecuzione, test, altra_macchina=False):
    """(requirement_status, info) of ONE check, from the log lines of the steps that prove it. info: {risk_id, target_gate, severity, observations, requisiti_g02, motivo, marcatore}.
    Rules (tools/roadmap/requisiti_diagnostici.json; never code about the product):
      * not EXECUTED, or the test did not pass: REQUIREMENT_UNKNOWN (nothing was proved);
      * a `REQUISITO_NON_SODDISFATTO <id> <rischio> <json>` line for the id, or a `LIMITE_NOTO <id>:` line the data lists, or a data rule that fires: REQUIREMENT_FAIL (a diagnostic that passed and documents a defect);
      * a check that is NOT a diagnostic: its passing test is its requirement (REQUIREMENT_PASS);
      * a diagnostic with no marker and no rule that fires: REQUIREMENT_PASS only if a `misura` rule found its measurement and it does NOT violate the condition; otherwise REQUIREMENT_UNKNOWN."""
    info = {}
    if esecuzione != "EXECUTED" or test != "TEST_PASS":
        return "REQUIREMENT_UNKNOWN", {"motivo": "la prova non e' stata eseguita o non e' superata: il requisito non e' valutabile"}
    d = diagnostici.get(check_id)
    # markers written by the test itself: the id is the check id, or the id plus a lower-case letter («REG-009b» counts for «REG-009»). Two forms, the same meaning (a documented defect or known limit of the
    # product that the test OBSERVED while it passed): `REQUISITO_NON_SODDISFATTO <id> <risk> <json>` and `LIMITE_NOTO <id> <risk> <json>`. The risk is «RR-nn», or «NESSUNO» when the suite does not know one:
    # then the risk register entry comes from the DATA (the key `rischio_per_nessuno` of the check's entry in requisiti_diagnostici.json: the mapping (check id, NESSUNO) -> RR-nn); without a mapping the
    # requirement stays UNKNOWN and says so (a defect with no risk id is not turned into a made-up one).
    for r in righe:
        for rx, nome_marcatore in ((RE_MARCATORE, "REQUISITO_NON_SODDISFATTO"), (RE_LIMITE_MARCATORE, "LIMITE_NOTO")):
            m = rx.match(r)
            if not (m and (m.group(1) == check_id or re.fullmatch(re.escape(check_id) + r"[a-z]", m.group(1)))):
                continue
            rischio = m.group(2)
            if rischio == "NESSUNO":
                rischio = (d or {}).get("rischio_per_nessuno")
                if not rischio:
                    return "REQUIREMENT_UNKNOWN", {"motivo": "il marcatore %s di %s dice rischio NESSUNO e i dati non lo mappano su un RR-nn (rischio_per_nessuno): il requisito non e' valutabile" % (nome_marcatore, check_id)}
            if not (d or {}).get("target_gate"):   # v0.4.43.2 correction cycle 1 (G-9): a FAIL needs the gate that owns it; an id the data do not list has none: UNKNOWN with the reason, never a PASS and never a record the verifier would refuse
                return "REQUIREMENT_UNKNOWN", {"motivo": "il marcatore %s di %s esiste ma il controllo non e' in requisiti_diagnostici.json (nessun gate competente): aggiungerlo ai dati; il requisito non e' valutabile" % (nome_marcatore, check_id)}
            try:
                oss = json.loads(m.group(3))
            except ValueError:
                oss = {"marcatore_non_leggibile": m.group(3)}
            base = {"risk_id": rischio, "target_gate": (d or {}).get("target_gate"), "severity": (d or {}).get("severity", "HIGH"), "observations": oss, "requisiti_g02": (d or {}).get("requisiti_g02", []),
                    "motivo": "marcatore %s nel log" % nome_marcatore, "marcatore": nome_marcatore}
            return "REQUIREMENT_FAIL", base
    # the free-text forms (`LIMITE_NOTO <id>: <text>`, `REQUISITO_NON_SODDISFATTO <id>: <text>`) for THIS check: a documented unmet requirement without a json; the risk comes from the check's entry in the data, else it is to be assigned
    for r in righe:
        for rx, nome_marcatore in ((RE_LIMITE, "LIMITE_NOTO"), (RE_REQUISITO_LIBERO, "REQUISITO_NON_SODDISFATTO")):
            m = rx.match(r)
            if not (m and (m.group(1) == check_id or re.fullmatch(re.escape(check_id) + r"[a-z]", m.group(1)))):
                continue
            rischio = (d or {}).get("risk_id") or (d or {}).get("rischio_per_nessuno")
            if not rischio:
                return "REQUIREMENT_UNKNOWN", {"motivo": "la riga %s di %s documenta un requisito non soddisfatto ma non ha un rischio (RR-nn) e i dati non ne danno uno: da assegnare un rischio; il requisito non e' soddisfatto ne' valutabile" % (nome_marcatore, check_id)}
            return "REQUIREMENT_FAIL", {"risk_id": rischio, "target_gate": d.get("target_gate"), "severity": d.get("severity", "HIGH"), "requisiti_g02": d.get("requisiti_g02", []), "observations": {"riga": r.strip()[:300]},
                                         "motivo": "riga %s %s nel log (limite noto non risolto)" % (nome_marcatore, check_id), "marcatore": nome_marcatore}
    # v0.4.43.2 correction cycle 2 (H-3): a check whose test cannot prove its whole requirement says so IN DATA (`prova_limitata`): «requisito_provato» false = the executed, passed test leaves the requirement UNKNOWN with the
    # limitation (CI flows never run on GitHub; «another machine» proved on the same machine) unless the evidence itself unlocks it (`sblocco`: «altra_macchina» = the provenance records a host hash different from the baseline's);
    # true = PASS, and the limitation is carried as the METHOD of the proof (static check of the YAML). A defect marker above still wins (REQUIREMENT_FAIL).
    pl = (d or {}).get("prova_limitata")
    if pl:
        info = {"risk_id": d["risk_id"], "target_gate": d["target_gate"], "severity": d["severity"], "requisiti_g02": d.get("requisiti_g02", []), "observations": {}, "metodo": pl.get("metodo"), "limitazione": pl.get("limitazione")}
        if pl.get("requisito_provato"):
            info["motivo"] = "requisito provato con il metodo %s: %s" % (pl.get("metodo"), pl.get("limitazione"))
            return "REQUIREMENT_PASS", info
        if pl.get("sblocco") == "altra_macchina" and altra_macchina:
            info["motivo"] = "la provenienza registra un host diverso da quello della baseline: l'altra macchina e' provata"
            info["metodo"], info["limitazione"] = "altra_macchina", None
            return "REQUIREMENT_PASS", info
        info["motivo"] = pl.get("limitazione")
        return "REQUIREMENT_UNKNOWN", info
    if d is None:
        return "REQUIREMENT_PASS", {"motivo": "controllo non diagnostico: la prova superata e' la prova del requisito"}
    base = {"risk_id": d["risk_id"], "target_gate": d["target_gate"], "severity": d["severity"], "requisiti_g02": d.get("requisiti_g02", []), "observations": {}}
    misura_trovata = False
    for regola in d.get("regole", []):
        if regola["tipo"] == "riga":
            rx = re.compile(regola["espressione"])
            for r in righe:
                if rx.search(r):
                    base.update(motivo="riga del log che dice da se' che il limite e' aperto (%s)" % regola["espressione"], marcatore="riga", observations={"riga": r.strip()[:300]})
                    return "REQUIREMENT_FAIL", base
        else:
            for r in righe:
                m = RE_MISURA.match(r)
                if m and m.group(1) == regola["nome"]:
                    try:
                        j = json.loads(m.group(2))
                    except ValueError:
                        continue
                    if regola["campo"] not in j:
                        continue
                    misura_trovata = True
                    if _confronta(j[regola["campo"]], regola["operatore"], regola["valore"]):
                        base.update(motivo="misura «%s»: %s %s %s" % (regola["nome"], regola["campo"], regola["operatore"], regola["valore"]), marcatore="misura",
                                    observations={k: j.get(v) for k, v in (regola.get("osservazioni") or {regola["campo"]: regola["campo"]}).items()})
                        return "REQUIREMENT_FAIL", base
    if misura_trovata and not any(x["tipo"] == "riga" for x in d.get("regole", [])):
        base["motivo"] = "la misura prevista c'e' e non viola la condizione"
        return "REQUIREMENT_PASS", base
    base["motivo"] = "prova diagnostica senza marcatore ne' regola che scatti: non si puo' dire che il requisito sia soddisfatto"
    return "REQUIREMENT_UNKNOWN", base


def dimensioni_controllo(cid, stato, righe, diagnostici, non_applicabilita, piattaforma, altra_macchina=False):
    """The three dimensions (plus the facts of a defect) of ONE check entry, from the state the logs give it (PASS, FAIL, NOT_RUN, SKIP) and from the log lines of the steps that prove it. The collector writes
    this and the verifier RECOMPUTES it from the logs: a record that says something else is refused. non_applicabilita: {(check id, platform): reason} (data)."""
    ex, te = dimensioni_da_stato(stato)
    motivo_na = (non_applicabilita or {}).get((cid, piattaforma))
    if motivo_na and ex != "EXECUTED":
        return {"execution_status": ex, "test_status": te, "requirement_status": "NOT_APPLICABLE", "motivo_non_applicabilita": motivo_na}
    rq, info = deriva_requisito(cid, righe, diagnostici, ex, te, altra_macchina)
    out = {"execution_status": ex, "test_status": te, "requirement_status": rq}
    if rq != "REQUIREMENT_FAIL" and (info.get("metodo") or info.get("limitazione")):   # H-3: the method of the proof and its limitation travel with the check (data `prova_limitata`)
        out["metodo_prova"] = info.get("metodo")
        out["limitazione"] = info.get("limitazione")
    if rq == "REQUIREMENT_FAIL":
        for k in ("risk_id", "target_gate", "severity", "observations", "requisiti_g02", "marcatore", "motivo"):
            if k in info:
                out[k] = info[k]
        out["risolto"] = False
    return out


def aggrega_dimensioni(voci):
    """The record-level triple from the atomic ones (worst wins; the triple of a record is an AGGREGATE and is not subject to the per-result contradiction rules)."""
    esec = [v["execution_status"] for v in voci] or ["NOT_RUN"]
    test = [v["test_status"] for v in voci] or ["NOT_EVALUATED"]
    req = [v["requirement_status"] for v in voci] or ["REQUIREMENT_UNKNOWN"]
    e = next((s for s in ("ERROR", "BLOCKED", "NOT_RUN", "SKIPPED") if s in esec), "EXECUTED")
    t = "TEST_FAIL" if "TEST_FAIL" in test else ("NOT_EVALUATED" if "NOT_EVALUATED" in test else "TEST_PASS")
    if t == "TEST_FAIL" and e in ("NOT_RUN", "SKIPPED"):
        e = "EXECUTED"   # H-6 (correction cycle 2): a failed test proves that something RAN; a record never reads «NOT_RUN» and «TEST_FAIL» together (the checks that did not run stay NOT_RUN in `controlli`, one by one)
    reali = [s for s in req if s != "NOT_APPLICABLE"]
    r = "NOT_APPLICABLE" if not reali else ("REQUIREMENT_FAIL" if "REQUIREMENT_FAIL" in reali else ("REQUIREMENT_UNKNOWN" if "REQUIREMENT_UNKNOWN" in reali else "REQUIREMENT_PASS"))
    return e, t, r


# ------------------------------------------------------------------------------------------------------------------------------ one record
def contraddizioni_di_stato(obj):
    """H-6 (correction cycle 2) · the sentences for a record whose states contradict each other: a record that did not run (execution_status NOT_RUN) cannot carry the result PASS, nor TEST_FAIL; a check with REQUIREMENT_FAIL
    cannot be declared `soddisfatto` (true) or `risolto` (true). Pure, on one record dict; the verifier and `valida_record` both use it."""
    err = []
    if not isinstance(obj, dict):
        return err
    if obj.get("execution_status") == "NOT_RUN":
        if obj.get("risultato") == "PASS":
            err.append("record NOT_RUN con risultato PASS: cio' che non e' stato eseguito non puo' avere superato")
        if obj.get("test_status") == "TEST_FAIL":
            err.append("record NOT_RUN con test_status TEST_FAIL: cio' che non e' stato eseguito non puo' essere fallito")
    for c in obj.get("controlli") or []:
        if isinstance(c, dict) and c.get("requirement_status") == "REQUIREMENT_FAIL" and (c.get("soddisfatto") is True or c.get("risolto") is True):
            err.append("controllo %s: REQUIREMENT_FAIL ma dichiarato soddisfatto o risolto: un requisito non soddisfatto non lo e' (RES-011)" % c.get("id"))
        if isinstance(c, dict) and c.get("execution_status") == "NOT_RUN" and c.get("risultato") == "PASS":
            err.append("controllo %s: NOT_RUN con risultato PASS" % c.get("id"))
    return err


def valida_record(obj, nome="(record)"):
    """The structural errors of ONE schema-2 evidence record: fields, vocabularies, null only with a reason, operative references, atomic dimensions. The cross-checks with the logs belong to the verifier."""
    err = []
    if not isinstance(obj, dict):
        return ["%s: non e' un oggetto JSON" % nome]
    for c in CAMPI_OBBLIGATORI:
        if c not in obj:
            err.append("campo obbligatorio mancante: %s" % c)
    if err:
        return err
    if obj["schema"] != SCHEMA_EVIDENZA_2:
        err.append("schema %r diverso da %r" % (obj["schema"], SCHEMA_EVIDENZA_2))
    if obj["schema_versione"] != 2:
        err.append("schema_versione deve essere 2")
    err += contraddizioni_di_stato(obj)
    if not isinstance(obj["id"], str) or not RE_ID.match(obj["id"]):
        err.append("id non valido (lettere, cifre e . _ : @ + -, almeno 3 caratteri)")
    if not isinstance(obj["versione"], str) or not re.match(r"^\d+(\.\d+)+$", obj["versione"]):
        err.append("versione non valida")
    nulli = obj.get("motivi_null") or {}
    if not isinstance(nulli, dict):
        err.append("motivi_null deve essere un oggetto {campo: motivo}")
        nulli = {}
    cu = obj["codice_uscita"]
    if not (cu is None or cu == "diverso_da_zero" or (isinstance(cu, int) and not isinstance(cu, bool))):
        err.append("codice_uscita deve essere un intero, «diverso_da_zero» o null con motivo")
    for campo in ("git_commit", "hash_sorgente", "codice_uscita", "durata_secondi", "percorso_log", "hash_log", "cartella_log"):
        if obj[campo] is None and not (isinstance(nulli.get(campo), str) and nulli[campo].strip()):
            err.append("%s e' null senza motivo (motivi_null.%s): un valore che manca va spiegato" % (campo, campo))
    gc = obj["git_commit"]
    if gc is not None and not (isinstance(gc, str) and re.match(r"^[0-9a-f]{40}([0-9a-f]{24})?$", gc)):
        err.append("git_commit non e' un identificativo Git (40 o 64 cifre esadecimali) ne' null")
    for campo in ("hash_sorgente", "hash_log"):
        v = obj[campo]
        if v is not None and not (isinstance(v, str) and RE_HASH.match(v)):
            err.append("%s non e' uno SHA-256 in minuscolo" % campo)
    if not isinstance(obj["id_sessione"], str) or not obj["id_sessione"].strip():
        err.append("id_sessione mancante")
    if not (isinstance(obj["data"], str) and RE_UTC.match(obj["data"])):
        err.append("data deve essere UTC con la Z finale (2026-12-07T10:00:00Z)")
    amb = obj["ambiente"]
    if not isinstance(amb, dict):
        err.append("ambiente non e' un oggetto")
    else:
        for c in CAMPI_AMBIENTE:
            if c not in amb:
                err.append("ambiente.%s mancante" % c)
        for c in ("sistema_operativo", "architettura", "versione_sdk"):
            if c in amb and amb[c] is None and not (isinstance(nulli.get("ambiente." + c), str) and nulli["ambiente." + c].strip()):
                err.append("ambiente.%s e' null senza motivo (motivi_null.ambiente.%s)" % (c, c))
        if "dipendenze" in amb and not isinstance(amb["dipendenze"], dict):
            err.append("ambiente.dipendenze deve essere un oggetto {nome: versione o null}")
        elif amb.get("dipendenze") == {} and not (isinstance(nulli.get("ambiente.dipendenze"), str) and nulli["ambiente.dipendenze"].strip()):
            err.append("ambiente.dipendenze e' vuoto senza motivo (motivi_null.ambiente.dipendenze)")
    for c in ("limitazioni", "condizioni_non_applicabilita"):
        if not isinstance(obj[c], list) or not all(isinstance(x, str) for x in obj[c]):
            err.append("%s deve essere una lista di frasi (anche vuota)" % c)
    # references that are followed: relative, safe (EVD-005, EVD-006)
    for dove, v in riferimenti_operativi(obj):
        r = percorso_non_sicuro(v) if isinstance(v, str) else "non e' un percorso testuale"
        if r:
            err.append("riferimento operativo non ammesso in %s (%r): %s" % (dove, v, r))
    # the three dimensions of the record (aggregate) and of every atomic result
    e0 = combinazione_incoerente(obj["execution_status"], obj["test_status"], obj["requirement_status"], atomico=False)
    err += ["record: " + x for x in e0]
    voci = []
    for i, c in enumerate(obj.get("controlli") or []):
        if isinstance(c, dict):
            voci.append(("controllo %s" % c.get("id", i), c))
    for i, c in enumerate(obj.get("diagnostici") or []):
        if isinstance(c, dict):
            voci.append(("diagnostico %s" % c.get("check_id", i), c))
    for etichetta, c in voci:
        if "execution_status" not in c or "test_status" not in c or "requirement_status" not in c:
            err.append("%s: mancano le tre dimensioni (execution_status, test_status, requirement_status)" % etichetta)
            continue
        e1 = combinazione_incoerente(c["execution_status"], c["test_status"], c["requirement_status"], c.get("motivo_non_applicabilita"))
        err += ["%s: %s" % (etichetta, x) for x in e1]
        if c["requirement_status"] == "REQUIREMENT_FAIL":
            for k in ("risk_id", "target_gate", "severity", "observations"):
                if c.get(k) in (None, "", {}):
                    err.append("%s: REQUIREMENT_FAIL senza %s (un requisito non soddisfatto dice quale rischio, quale gate, quanto e' grave e che cosa si e' osservato)" % (etichetta, k))
            if c.get("risk_id") and not RE_RISCHIO.match(str(c["risk_id"])):
                err.append("%s: risk_id non valido" % etichetta)
            if c.get("target_gate") and not RE_GATE.match(str(c["target_gate"])):
                err.append("%s: target_gate non valido" % etichetta)
            if c.get("severity") and c["severity"] not in GRAVITA:
                err.append("%s: severity non ammessa (%s)" % (etichetta, ", ".join(GRAVITA)))
            if c.get("risolto") is True:
                err.append("%s: un difetto noto non si dichiara risolto in un'evidenza (RES-007): la chiusura e' una prova REQUIREMENT_PASS successiva o una decisione del proprietario" % etichetta)
    return err


# ------------------------------------------------------------------------------------------------------------------------------ the tree
def e_giunzione(path):
    """v0.4.43.3 correction cycle 1 (H-5) · True for an NTFS junction («mklink /J»): `os.path.islink` is False for it, and a walk would follow it out of the tree. `os.path.isjunction` (Python 3.12+) is the only test; elsewhere False."""
    f = getattr(os.path, "isjunction", None)
    try:
        return bool(f and f(path))
    except OSError:
        return False


def e_collegamento(path):
    return os.path.islink(path) or e_giunzione(path)


def sha256_o_errore(path, rel, err):
    """The sha256 of a file, or None with a sentence in `err` when it cannot be read (no permission, locked: a defect of the tree to REPORT, never a crash)."""
    try:
        return sha256_file(path)
    except OSError as e:
        err.append("il file %s non si legge (%s): permessi o file bloccato" % (rel, e.strerror or e))
        return None


def elenca_file(radice):
    """(files [relative POSIX paths], errors): every regular file under the root; a symbolic link (to a file or a folder) is an error and is not followed (EVD-013)."""
    files, err = [], []
    for d, dirs, fs in os.walk(radice, followlinks=False):
        for n in list(dirs):
            if e_collegamento(os.path.join(d, n)):
                err.append("collegamento simbolico a una cartella (anche una giunzione NTFS: non ammesso, non si segue): %s" % os.path.relpath(os.path.join(d, n), radice).replace(os.sep, "/"))
                dirs.remove(n)
        for f in fs:
            p = os.path.join(d, f)
            rel = os.path.relpath(p, radice).replace(os.sep, "/")
            if e_collegamento(p):
                err.append("collegamento simbolico (non ammesso, non si segue): %s" % rel)
            elif os.path.isfile(p):
                files.append(rel)
            else:
                err.append("file speciale (non ammesso): %s" % rel)
    return sorted(files), err


def _json(radice, rel, err):
    try:
        with open(os.path.join(radice, *rel.split("/")), "rb") as fh:
            return json.loads(fh.read().decode("utf-8"))
    except (OSError, ValueError, UnicodeDecodeError) as e:
        err.append("%s non si legge come JSON: %s" % (rel, e))
        return None


def cicli_nel_grafo(dip):
    """The ids of a cycle in {id: [ids]} or [] (iterative depth-first search)."""
    stato = {}
    for r in dip:
        if stato.get(r):
            continue
        pila = [(r, iter(dip.get(r, [])))]
        stato[r] = 1
        cammino = [r]
        while pila:
            n, it = pila[-1]
            avanti = False
            for m in it:
                if m not in dip:
                    continue
                if stato.get(m) == 1:
                    return cammino[cammino.index(m):] + [m]
                if not stato.get(m):
                    stato[m] = 1
                    pila.append((m, iter(dip.get(m, []))))
                    cammino.append(m)
                    avanti = True
                    break
            if not avanti:
                stato[n] = 2
                pila.pop()
                cammino.pop()
    return []


def host_hash():
    """sha256 of «<hostname>\n<machine-id>» (hex), the identity of the machine as far as a file can say it (v0.4.43.2 correction cycle 2, H-3). The machine-id is /etc/machine-id (or /var/lib/dbus/machine-id); without one the
    hostname alone is hashed and the text says so (`host_descrizione`). It is recorded by baseline_g00.sh (ambiente.txt, `host_hash`) and by the collector (provenance.json, `host`): two different values mean two machines."""
    import platform   # (not socket: the verification modules import no network module, EVD-016)
    mid = ""
    for p in ("/etc/machine-id", "/var/lib/dbus/machine-id"):
        try:
            with open(p, encoding="utf-8") as fh:
                mid = fh.read().strip()
            if mid:
                break
        except OSError:
            continue
    return hashlib.sha256(("%s\n%s" % (platform.node(), mid)).encode("utf-8")).hexdigest()


def altra_macchina(host):
    """True only when the provenance `host` has two valid SHA-256 values, the baseline's and the collector's, and they DIFFER (recomputed here: the declared flag is not trusted). Anything else: False."""
    if not isinstance(host, dict):
        return False
    a, b = host.get("hash_baseline"), host.get("hash_raccolta")
    return all(isinstance(x, str) and RE_HASH.match(x) for x in (a, b)) and a != b


def ids_dinamici_ci(diagnostici):
    """{check id: [required jobs]} of the requirements that only the provenance of a real CI run can prove (data `prova_limitata.sblocco == "provenienza_ci"`)."""
    return {i: list(e["prova_limitata"]["job_richiesti"]) for i, e in (diagnostici or {}).items() if isinstance(e.get("prova_limitata"), dict) and e["prova_limitata"].get("sblocco") == "provenienza_ci"}


def ids_altra_macchina(diagnostici):
    return sorted(i for i, e in (diagnostici or {}).items() if isinstance(e.get("prova_limitata"), dict) and e["prova_limitata"].get("sblocco") == "altra_macchina")


def righe_di_prova_ci(testo, job):
    """[(line number, id, job, PASS|FAIL, {key: value}, line)] of the `CI_PROVA <id> <job> <PASS|FAIL> k=v ...` lines of ONE job's prove file; (rows, problems). A line of another job in this file is a problem."""
    righe, prob = [], []
    for n, r in enumerate(testo.split("\n"), 1):
        m = RE_CI_PROVA.match(r.strip())
        if not m:
            continue
        if m.group(2) != job:
            prob.append("riga %d: nomina il job %r in un file del job %r" % (n, m.group(2), job))
            continue
        kv = {}
        for tok in (m.group(4) or "").split():
            if "=" in tok:
                k, _, v = tok.partition("=")
                kv[k] = v
        righe.append((n, m.group(1), m.group(2), m.group(3), kv, r.strip()))
    return righe, prob


# v0.4.43.3 correction cycle 1 (H-3): the provenance of a CI run is BOUND to the logs the tree itself holds. Every section of the baseline log (tools/baseline_g00.sh) and of the Windows log (tools/windows_log.py) of a CI job carries,
# next to its «RUN_ID» and «HASH_SORGENTE» markers, ONE line «CI_ENV GITHUB_RUN_ID=.. GITHUB_RUN_ATTEMPT=.. GITHUB_SHA=.. GITHUB_WORKFLOW_REF=.. RUNNER_OS=.. RUNNER_NAME=..» copied from the environment GitHub gives the step (spaces in a value become «_»);
# outside CI there is no such line. The workflow also writes `ci_sessione.txt` in the baseline folder. valuta_ci reads them and compares them with ci/ci_run.json: a provenance written by hand over local logs has nothing to match.
CHIAVI_CI_ENV = ("GITHUB_RUN_ID", "GITHUB_RUN_ATTEMPT", "GITHUB_SHA", "GITHUB_WORKFLOW_REF", "RUNNER_OS", "RUNNER_NAME")
RE_CI_ENV = re.compile(r"^CI_ENV((?: [A-Z_]+=\S*)+)$")
RE_SEZIONE_LOG = re.compile(r"^== \d\d:\d\d:\d\d .+$")
RE_HASH_SORGENTE_RIGA = re.compile(r"^HASH_SORGENTE ([0-9a-f]{64})$")
PASSI_WINDOWS = ("build Release -warnaserror", "Smoke Windows", "NTFS sonda", "Evidenze Windows")   # the steps of the Windows job that must have run and passed for the job to be a complete «success»
FILE_LOG_INDIPENDENTE = "ci/verifica-indipendente/log.txt"
RIGA_HOST = "HOST_HASH"


def riga_ci_env(env=None):
    """The line «CI_ENV K=V ...» for the environment `env` (default: the process environment), or None when it is not a GitHub run (no GITHUB_RUN_ID)."""
    e = os.environ if env is None else env
    if not e.get("GITHUB_RUN_ID"):
        return None
    return "CI_ENV " + " ".join("%s=%s" % (k, re.sub(r"\s", "_", str(e.get(k, "")))) for k in CHIAVI_CI_ENV)


def leggi_ci_env(testo):
    """([{key: value} of every «CI_ENV» line], number of sections «== HH:MM:SS name») of a log text."""
    envs, n_sez = [], 0
    for r in testo.split("\n"):
        r = r.rstrip("\r")
        m = RE_CI_ENV.match(r)
        if m:
            envs.append(dict(t.split("=", 1) for t in m.group(1).split()))
        elif RE_SEZIONE_LOG.match(r):
            n_sez += 1
    return envs, n_sez


def coppie_chiave_valore(testo):
    """{key: value} of the lines «key=value» (ci_sessione.txt)."""
    return dict(r.split("=", 1) for r in (x.rstrip("\r") for x in testo.split("\n")) if "=" in r and not r.startswith("#"))


def passi_obbligatori_linux():
    """The step-name expressions the registry (data `registro_passi`) marks MANDATORY on Linux, except the package step that the converter writes; [] when the data are not there."""
    try:
        with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "roadmap", "supplementari_v04433.json"), "rb") as fh:
            d = json.loads(fh.read().decode("utf-8"))
        return sorted({rx for v in d.get("registro_passi", []) if v.get("piattaforma", "linux") == "linux" for rx in v.get("obbligatori", []) if rx != "verifica_pacchetto"})
    except (OSError, ValueError):
        return []


def valuta_ci(radice, diagnostici, versione, hash_corrente, git_commit, id_sessione, hash_prov, workflow_sha, host=None):
    """v0.4.43.3 (phase B) · the CONFORMITY OF THE CI REQUIREMENTS, derived from the provenance of a real CI run that the workflow itself wrote in the tree (ci/ci_run.json + ci/<job>/ci_job.json + ci/<job>/ci_prove.txt).
    Returns {presente, errori, invalidata, per_id: {id: {stato: PASS|FAIL|NOT_RUN|INVALIDATED, motivo}}, indipendente_ok, indipendente_motivo, ids_altra_macchina, ids_dinamici}.
      * no record: every dynamic requirement is NOT_RUN (it stays REQUIREMENT_UNKNOWN in the evidence: nothing was proved);
      * a record that does not hold together (fields, jobs, files, artifact digests, declared mapping) is NOT a valid evidence: `errori` (the verifier refuses it, exit 4); a record marked synthetic is refused unless AMMETTI_SINTETICO;
      * a valid record of ANOTHER release, commit, session, source hash, or of another workflow file than the one in the evaluated tree: INVALIDATED (stale: it proves nothing about this tree);
      * per requirement and per REQUIRED job (data `job_richiesti`): job missing or cancelled = NOT_RUN; job failed = FAIL; job succeeded: the job's prove file must hold a `CI_PROVA <id> <job> PASS` line (a FAIL line = FAIL, no line = NOT_RUN);
        the worst over the jobs wins (FAIL, NOT_RUN, PASS);
      * `indipendente_ok`: the job «verifica-indipendente» (a separate job on a fresh runner that downloaded the two zips and verified them) succeeded on a host different from the baseline's and the collector's, and what it verified (the manifest
        of the tree) is unchanged in this tree.
    LIMIT (stated in the schema and in docs/RAPPORTO_CI.md): this checks the CONSISTENCY of the record with the logs and the hashes of the tree; it cannot prove that the record comes from GitHub. Authenticity is verifying the run on GitHub itself."""
    dinamici = ids_dinamici_ci(diagnostici)
    out = {"presente": False, "errori": [], "invalidata": None, "per_id": {}, "indipendente_ok": False, "indipendente_motivo": "nessuna provenienza CI", "ids_altra_macchina": ids_altra_macchina(diagnostici), "ids_dinamici": sorted(dinamici), "run": None}
    p_run = os.path.join(radice, *FILE_CI_RUN.split("/"))
    if not os.path.isfile(p_run):
        for i in dinamici:
            out["per_id"][i] = {"stato": "NOT_RUN", "motivo": "nessuna provenienza CI (%s): il requisito si prova solo con una corsa vera del workflow" % FILE_CI_RUN}
        return out
    out["presente"] = True
    err = out["errori"]
    man_err = []
    man = _json(radice, FILE_MANIFEST, man_err)
    elencati = man.get("file", {}) if isinstance(man, dict) and isinstance(man.get("file"), dict) else {}

    def leggi(rel):
        """The bytes of a tree file, only if the manifest lists it with the sha256 it has now (None and a sentence in `err` otherwise)."""
        mot = percorso_non_sicuro(rel)
        if mot:
            err.append("%s: percorso non ammesso (%s): %r" % (FILE_CI_RUN, mot, rel))
            return None
        if rel not in elencati:
            err.append("%s: il file %s non e' nel manifest" % (FILE_CI_RUN, rel))
            return None
        try:
            with open(os.path.join(radice, *rel.split("/")), "rb") as fh:
                b = fh.read()
        except OSError as e:
            err.append("%s: %s non si legge: %s" % (FILE_CI_RUN, rel, e.strerror or e))
            return None
        if sha256_bytes(b) != elencati[rel]:
            err.append("%s: %s e' stato alterato (sha256 diverso dal manifest)" % (FILE_CI_RUN, rel))
            return None
        return b

    raw = leggi(FILE_CI_RUN)
    ci = None
    if raw is not None:
        try:
            ci = json.loads(raw.decode("utf-8"))
        except (ValueError, UnicodeDecodeError) as e:
            err.append("%s non si legge come JSON: %s" % (FILE_CI_RUN, e))
    if not isinstance(ci, dict):
        err.append("%s non e' un oggetto" % FILE_CI_RUN)
        return out
    if ci.get("schema") != SCHEMA_CI_RUN:
        err.append("%s: schema mancante o sconosciuto" % FILE_CI_RUN)
        return out
    if ci.get("sintetico") not in (True, False):
        err.append("%s: `sintetico` deve essere true o false (una provenienza dice se e' costruita da una prova)" % FILE_CI_RUN)
    elif ci["sintetico"] and not AMMETTI_SINTETICO:
        err.append("%s: provenienza CI SINTETICA (costruita da una prova): non e' mai un'evidenza reale di qualificazione" % FILE_CI_RUN)
    out["run"] = {k: ci.get(k) for k in ("run_id", "run_attempt", "sessione", "repository", "commit", "event_name", "ref", "versione")}
    for k, rx in (("run_id", RE_NUMERO), ("run_attempt", RE_NUMERO), ("repository", RE_REPOSITORY), ("commit", RE_COMMIT), ("hash_sorgente", RE_HASH)):
        if not (isinstance(ci.get(k), str) and rx.match(ci[k])):
            err.append("%s: %s mancante o non valido" % (FILE_CI_RUN, k))
    for k in ("event_name", "ref", "generato_utc"):
        if not (isinstance(ci.get(k), str) and ci[k].strip()):
            err.append("%s: %s mancante" % (FILE_CI_RUN, k))
    if isinstance(ci.get("run_id"), str) and isinstance(ci.get("run_attempt"), str) and ci.get("sessione") != "ci-%s-%s" % (ci["run_id"], ci["run_attempt"]):
        err.append("%s: sessione %r non e' ci-<corsa>-<tentativo>" % (FILE_CI_RUN, ci.get("sessione")))
    if not (isinstance(ci.get("versione"), str) and re.match(r"^\d+(\.\d+)+$", ci["versione"])):
        err.append("%s: versione mancante o non valida" % FILE_CI_RUN)
    wf = ci.get("workflow")
    if not (isinstance(wf, dict) and isinstance(wf.get("nome"), str) and wf["nome"].strip() and isinstance(wf.get("file"), str) and not percorso_non_sicuro(wf["file"]) and isinstance(wf.get("sha256"), str) and RE_HASH.match(wf["sha256"])):
        err.append("%s: `workflow` deve avere nome, file (percorso relativo sicuro) e sha256" % FILE_CI_RUN)
        wf = {}
    # the jobs: per job the aggregator's file, the job's own record, the prove file, the artifact digests
    jobs = {}
    prove = {}   # job -> rows
    righe_job = ci.get("jobs")
    if not isinstance(righe_job, list) or not righe_job:
        err.append("%s: nessun job" % FILE_CI_RUN)
        righe_job = []
    for j in righe_job:
        if not isinstance(j, dict) or j.get("id") not in OS_DEL_JOB:
            err.append("%s: job sconosciuto o senza id (%r)" % (FILE_CI_RUN, (j or {}).get("id") if isinstance(j, dict) else j))
            continue
        jid = j["id"]
        if jid in jobs:
            err.append("%s: il job %s compare due volte" % (FILE_CI_RUN, jid))
            continue
        jobs[jid] = j
        if j.get("runner_os") != OS_DEL_JOB[jid]:
            err.append("%s: il job %s dichiara il sistema %r, ma gira su %s" % (FILE_CI_RUN, jid, j.get("runner_os"), OS_DEL_JOB[jid]))
        if j.get("conclusione") not in CONCLUSIONI_CI:
            err.append("%s: il job %s ha una conclusione non ammessa (%r): success, failure, cancelled" % (FILE_CI_RUN, jid, j.get("conclusione")))
        if j.get("senza_artefatto") is True:   # a job GitHub reports as failed that left no artifact at all: it has no files to check, and it can only be a failure
            if j.get("conclusione") != "failure":
                err.append("%s: il job %s e' senza artefatto ma non e' fallito (%r): un job riuscito lascia sempre i suoi file" % (FILE_CI_RUN, jid, j.get("conclusione")))
            continue
        base = "ci/%s/" % jid
        b_job = leggi(base + "ci_job.json")
        b_pr = leggi(base + "ci_prove.txt")
        if b_job is not None:
            try:
                cj = json.loads(b_job.decode("utf-8"))
            except (ValueError, UnicodeDecodeError):
                cj = None
            if not isinstance(cj, dict) or cj.get("schema") != SCHEMA_CI_JOB:
                err.append("%s: %sci_job.json non e' un record di job" % (FILE_CI_RUN, base))
            else:
                if cj.get("sintetico") is True and not AMMETTI_SINTETICO:
                    err.append("%s: %sci_job.json e' SINTETICO: mai evidenza reale" % (FILE_CI_RUN, base))
                for k_ci, k_job in (("run_id", "run_id"), ("run_attempt", "run_attempt"), ("repository", "repository"), ("commit", "commit"), ("event_name", "event_name"), ("ref", "ref")):
                    if cj.get(k_job) != ci.get(k_ci):
                        err.append("%s: il job %s dice %s=%r, la corsa dice %r (due corse mescolate)" % (FILE_CI_RUN, jid, k_job, cj.get(k_job), ci.get(k_ci)))
                if cj.get("job") != jid or cj.get("runner_os") != j.get("runner_os") or cj.get("workflow_sha256") != wf.get("sha256"):
                    err.append("%s: il record del job %s non coincide con quello della corsa (job, sistema, sha256 del workflow)" % (FILE_CI_RUN, jid))
                if cj.get("conclusione") in CONCLUSIONI_CI and j.get("conclusione") == "success" and cj["conclusione"] != "success":
                    err.append("%s: il job %s dichiara %s ma la corsa lo dà come success" % (FILE_CI_RUN, jid, cj["conclusione"]))
                j["_host_hash"] = cj.get("host_hash")   # the machine of the job, from the job's own record (used for «another machine»)
                art = cj.get("artefatto") or {}
                a_run = j.get("artefatto") or {}
                if not (isinstance(a_run.get("nome"), str) and isinstance(a_run.get("sha256"), str) and RE_HASH.match(a_run["sha256"]) and a_run.get("nome") == art.get("nome")):
                    err.append("%s: il job %s non ha un artefatto con nome e sha256 coerenti con il record del job" % (FILE_CI_RUN, jid))
                elif a_run["sha256"] != art.get("sha256") or a_run.get("sha256_ricalcolato") != art.get("sha256"):
                    err.append("%s: l'artefatto %s del job %s e' stato ALTERATO fra il caricamento (%s...) e l'aggregazione (%s...)" % (FILE_CI_RUN, art.get("nome"), jid, str(art.get("sha256"))[:12], str(a_run.get("sha256_ricalcolato"))[:12]))
                b_el = leggi(base + "artefatto_elenco.txt")
                if b_el is not None and sha256_bytes(b_el) != a_run.get("sha256"):
                    err.append("%s: l'elenco dei file dell'artefatto del job %s non da' lo sha256 dichiarato" % (FILE_CI_RUN, jid))
        if b_pr is not None:
            righe, prob = righe_di_prova_ci(b_pr.decode("utf-8", errors="replace"), jid)
            prove[jid] = righe
            err += ["%s: %s" % (FILE_CI_RUN, x) for x in prob]
            for (n, cid, _j, esito, kv, riga) in righe:
                for chiave, atteso in (("commit", ci.get("commit")), ("sessione", ci.get("sessione")), ("versione", ci.get("versione")), ("hash", ci.get("hash_sorgente"))):
                    if chiave in kv and kv[chiave] != atteso:
                        err.append("%s: la riga %d di %sci_prove.txt dice %s=%s, la corsa dice %s" % (FILE_CI_RUN, n, base, chiave, kv[chiave], atteso))
    # the declared mapping requirement -> job/step log lines must be what the files say
    derivato = {}
    for jid, righe in prove.items():
        for (n, cid, _j, esito, kv, riga) in righe:
            if cid.startswith("CI-"):
                derivato.setdefault(cid, []).append({"job": jid, "file": "ci/%s/ci_prove.txt" % jid, "riga_numero": n, "riga": riga})
    dichiarato = {}
    for r in ci.get("requisiti") or []:
        if isinstance(r, dict) and isinstance(r.get("id"), str):
            dichiarato[r["id"]] = r.get("prove")
    if sorted(dichiarato) != sorted(derivato) or any(sorted(json.dumps(x, sort_keys=True) for x in (dichiarato[i] or [])) != sorted(json.dumps(x, sort_keys=True) for x in derivato[i]) for i in derivato if i in dichiarato):
        err.append("%s: la corrispondenza requisito -> righe di log dichiarata non e' quella che i file dei job mostrano" % FILE_CI_RUN)

    # ---- v0.4.43.3 correction cycle 1 (H-3): the provenance must match the LOGS of the tree. A CONTRADICTION (another run, commit, source hash, workflow, system) is an error of the tree; a MISSING proof (a log with no CI_ENV lines,
    # no log of the job, a mandatory step that did not pass) leaves the requirements that need that job NOT_RUN: nothing is proved by a record that nothing in the tree confirms
    def contraddice(dove, e, attesi):
        for k, v in attesi.items():
            if e.get(k) != v:
                err.append("%s: %s dice %s=%r, la provenienza dice %r (due corse mescolate, o una provenienza che non e' quella di questi log)" % (FILE_CI_RUN, dove, k, e.get(k), v))
        m = re.match(r"^([^/]+/[^/]+)/(.+?)@(.+)$", e.get("GITHUB_WORKFLOW_REF", ""))
        if not m or m.group(1) != ci.get("repository") or m.group(2) != wf.get("file"):
            err.append("%s: %s dice GITHUB_WORKFLOW_REF=%r, la provenienza dice %s/%s" % (FILE_CI_RUN, dove, e.get("GITHUB_WORKFLOW_REF"), ci.get("repository"), wf.get("file")))

    def intestazioni(rel, jid, hash_atteso=True):
        """(motive or None, text) of a log of the tree: its CI_ENV lines (one per section, all equal) must match the run."""
        if rel not in elencati:
            return "il job %s e' dichiarato success ma l'albero non ha il suo log (%s)" % (jid, rel), None
        b = leggi(rel)
        if b is None:
            return "il log %s del job %s non si legge (vedi gli errori)" % (rel, jid), None
        testo = b.decode("utf-8", errors="replace")
        envs, n_sez = leggi_ci_env(testo)
        if not envs:
            return "il log %s non ha nessuna riga CI_ENV: non e' il log di una corsa CI (il job %s non si lega al log dell'albero)" % (rel, jid), testo
        if any(e != envs[0] for e in envs):
            err.append("%s: le righe CI_ENV di %s non sono tutte uguali (un log di piu' corse)" % (FILE_CI_RUN, rel))
            return "il log %s mescola piu' corse" % rel, testo
        if n_sez and len(envs) != n_sez:
            return "il log %s ha %d sezioni ma %d righe CI_ENV: ogni sezione deve avere la sua" % (rel, n_sez, len(envs)), testo
        contraddice("il log %s" % rel, envs[0], {"GITHUB_RUN_ID": ci.get("run_id"), "GITHUB_RUN_ATTEMPT": ci.get("run_attempt"), "GITHUB_SHA": ci.get("commit"), "RUNNER_OS": OS_DEL_JOB[jid]})
        if not envs[0].get("RUNNER_NAME"):
            return "il log %s non dice su quale runner e' girato (RUNNER_NAME)" % rel, testo
        if hash_atteso:
            hs = {m.group(1) for m in (RE_HASH_SORGENTE_RIGA.match(r.rstrip("\r")) for r in testo.split("\n")) if m}
            if hs != {ci.get("hash_sorgente")}:
                err.append("%s: l'hash dei sorgenti delle righe HASH_SORGENTE di %s (%s) non e' quello della provenienza (%s)" % (FILE_CI_RUN, rel, ", ".join(sorted(x[:12] for x in hs)) or "nessuno", str(ci.get("hash_sorgente"))[:12]))
        return None, testo

    def passi_del_log(cartella, jid):
        """{step: exit code} of the job's esiti.tsv; a step with a code other than 0 and 2 in a job declared success is a CONTRADICTION."""
        b = leggi(cartella + "/esiti.tsv") if (cartella + "/esiti.tsv") in elencati else None
        codici = {}
        for r in (b or b"").decode("utf-8", errors="replace").split("\n"):
            nome, _t, c = r.rstrip("\r").rpartition("\t")
            if nome and re.match(r"^-?\d+$", c.strip()):
                codici[nome] = int(c.strip())
        for n, c in sorted(codici.items()):
            if c not in (0, 2):
                err.append("%s: il job %s e' dichiarato success ma %s/esiti.tsv ha il passo %r con uscita %d (un passo fallito)" % (FILE_CI_RUN, jid, cartella, n, c))
        return b is not None, codici

    legami = {}   # job -> sentence (the job is not confirmed by the tree) or None
    hb, hr = (host or {}).get("hash_baseline"), (host or {}).get("hash_raccolta")
    for jid, cartella in (("qualifica-linux", "linux/log"), ("qualifica-windows", "windows/log")):
        j = jobs.get(jid)
        if jid == "qualifica-windows" and (j is None or j.get("conclusione") != "success" or j.get("senza_artefatto")):
            continue
        if j is not None and (j.get("conclusione") != "success" or j.get("senza_artefatto")):
            continue   # a failed or cancelled job has its own outcome (FAIL, NOT_RUN): its log is not asked to confirm a success
        mot, _testo = intestazioni(cartella + "/log.txt", jid)
        if mot is None and j is not None:   # the log and the exit file of the tree are the ones the job UPLOADED: their sha256 is in the artifact listing that the aggregator recomputed from the downloaded artifact
            b_el = leggi("ci/%s/artefatto_elenco.txt" % jid)
            nel = {}
            for r_ in (b_el or b"").decode("utf-8", errors="replace").split("\n"):
                h_, _sep, rel_ = r_.partition("  ")
                if rel_:
                    nel.setdefault(rel_.rsplit("/", 1)[-1], set()).add(h_)
            for f_ in ("log.txt", "esiti.tsv"):
                if b_el is not None and elencati.get(cartella + "/" + f_) not in nel.get(f_, set()):
                    err.append("%s: %s/%s non e' tra i file dell'artefatto che il job %s ha caricato (elenco ci/%s/artefatto_elenco.txt): il log dell'albero non e' quello del job" % (FILE_CI_RUN, cartella, f_, jid, jid))
        if mot is None and jid == "qualifica-linux":
            rel_s = cartella + "/ci_sessione.txt"
            if rel_s not in elencati:
                mot = "l'albero non ha %s (il file che il workflow scrive nella cartella della baseline)" % rel_s
            else:
                b_s = leggi(rel_s)
                kv_s = coppie_chiave_valore(b_s.decode("utf-8", errors="replace")) if b_s is not None else {}
                for k, atteso in (("ci_sessione", ci.get("sessione")), ("commit", ci.get("commit")), ("repository", ci.get("repository")), ("runner_os", "Linux")):
                    if kv_s.get(k) != atteso:
                        err.append("%s: %s dice %s=%r, la provenienza dice %r" % (FILE_CI_RUN, rel_s, k, kv_s.get(k), atteso))
        if mot is None and j is not None:
            presente, codici = passi_del_log(cartella, jid)
            if not presente:
                mot = "il job %s e' dichiarato success ma l'albero non ha %s/esiti.tsv" % (jid, cartella)
            elif jid == "qualifica-linux":
                manca = [rx for rx in passi_obbligatori_linux() if codici.get(next((n for n in codici if re.fullmatch(rx, n)), None)) != 0]
                if manca:
                    mot = "il job qualifica-linux e' dichiarato success ma i passi obbligatori della baseline non sono tutti superati (assenti o non PASS: %s)" % ", ".join(x.replace("\\", "") for x in manca[:4])
            else:
                manca = [n for n in PASSI_WINDOWS if codici.get(n) != 0]
                if manca or any(c != 0 for c in codici.values()):
                    mot = "il job qualifica-windows e' dichiarato success ma i suoi passi non sono tutti superati (assenti o non PASS: %s)" % (", ".join(manca) or "altri")
            if mot is None and jid == "qualifica-linux" and isinstance(j.get("_host_hash"), str) and isinstance(hb, str) and RE_HASH.match(hb) and j["_host_hash"] != hb:
                err.append("%s: l'impronta della macchina del job qualifica-linux non e' quella che la baseline ha scritto nella provenienza delle evidenze (host.hash_baseline)" % FILE_CI_RUN)
        legami[jid] = mot
    log_ind = None   # (text of the independent job's own log) when it is there and consistent
    ji = jobs.get(JOB_INDIPENDENTE)
    if ji is not None and ji.get("conclusione") == "success" and not ji.get("senza_artefatto"):
        mot_i, testo_i = intestazioni(FILE_LOG_INDIPENDENTE, JOB_INDIPENDENTE, hash_atteso=False)
        legami[JOB_INDIPENDENTE] = mot_i
        log_ind = testo_i if mot_i is None else None
    if err:
        return out
    # ---- stale? (valid record, other tree): INVALIDATED
    prima = None
    for etichetta, mio, atteso in (("la versione", ci.get("versione"), versione), ("il commit Git", ci.get("commit"), git_commit), ("la sessione", ci.get("sessione"), id_sessione),
                                   ("l'hash dei sorgenti della provenienza delle evidenze", ci.get("hash_sorgente"), hash_prov), ("l'hash dei sorgenti valutato", ci.get("hash_sorgente"), hash_corrente)):
        if atteso is None and etichetta == "il commit Git":
            prima = prima or "le evidenze non dichiarano un commit Git (provenance.json): la corsa CI non si lega a nessun commit"
        elif atteso is not None and mio != atteso:
            prima = prima or "la corsa CI ha %s %s, ma l'albero valutato ha %s" % (etichetta, str(mio)[:16] if etichetta != "la versione" else mio, str(atteso)[:16] if etichetta != "la versione" else atteso)
    if workflow_sha is not None and wf.get("sha256") != workflow_sha:
        prima = prima or "il workflow dell'albero valutato (sha256 %s...) non e' quello che ha girato (%s...): i sorgenti sono cambiati dopo la corsa" % (workflow_sha[:12], wf.get("sha256", "")[:12])
    out["invalidata"] = prima
    mancante = None if workflow_sha is not None else "il workflow dell'albero valutato non e' leggibile: non si puo' dire che sia quello che ha girato"
    for cid, richiesti in dinamici.items():
        if prima:
            out["per_id"][cid] = {"stato": "INVALIDATED", "motivo": "provenienza CI obsoleta: " + prima}
            continue
        if mancante:
            out["per_id"][cid] = {"stato": "NOT_RUN", "motivo": mancante}
            continue
        esiti = []
        for jid in richiesti:
            j = jobs.get(jid)
            if j is None:
                esiti.append(("NOT_RUN", "il job %s non c'e' nella provenienza (%s mancante)" % (jid, "Windows" if "windows" in jid else "Linux" if "linux" in jid else jid)))
            elif j["conclusione"] == "cancelled":
                esiti.append(("NOT_RUN", "il job %s e' stato annullato" % jid))
            elif j["conclusione"] == "failure":
                esiti.append(("FAIL", "il job %s e' fallito" % jid))
            elif legami.get(jid):
                esiti.append(("NOT_RUN", legami[jid]))
            else:
                mie = [x for x in prove.get(jid, []) if x[1] == cid]
                if not mie:
                    esiti.append(("NOT_RUN", "il job %s e' riuscito ma il suo ci_prove.txt non ha una riga CI_PROVA %s" % (jid, cid)))
                elif any(x[3] == "FAIL" for x in mie):
                    esiti.append(("FAIL", "il job %s documenta che %s NON e' soddisfatto (riga %d)" % (jid, cid, next(x[0] for x in mie if x[3] == "FAIL"))))
                else:
                    esiti.append(("PASS", "%s: riga %d" % (jid, mie[0][0])))
        if legami.get("qualifica-linux") and "qualifica-linux" not in richiesti:
            esiti.append(("NOT_RUN", "la provenienza non si lega al log della baseline dell'albero: " + legami["qualifica-linux"]))   # the baseline log is the anchor of the whole run
        peggio = "FAIL" if any(s == "FAIL" for s, _ in esiti) else ("NOT_RUN" if any(s == "NOT_RUN" for s, _ in esiti) else "PASS")
        out["per_id"][cid] = {"stato": peggio, "motivo": "; ".join(m for s, m in esiti if s == peggio) if peggio != "PASS" else "provato dai job %s (corsa %s, tentativo %s, commit %s...)" % (", ".join(richiesti), ci["run_id"], ci["run_attempt"], ci["commit"][:12])}
    # ---- the independent job («another machine»)
    ij = jobs.get(JOB_INDIPENDENTE)
    vi = ci.get("verifica_indipendente")
    if prima:
        out["indipendente_motivo"] = "provenienza CI obsoleta"
    elif ij is None:
        out["indipendente_motivo"] = "il job verifica-indipendente non c'e' nella provenienza"
    elif ij["conclusione"] != "success":
        out["indipendente_motivo"] = "il job verifica-indipendente non e' riuscito (%s)" % ij["conclusione"]
    elif not isinstance(vi, dict):
        out["indipendente_motivo"] = "manca il blocco `verifica_indipendente` (manifest dell'albero verificato, sha256 dei due zip)"
    else:
        mie = [x for x in prove.get(JOB_INDIPENDENTE, []) if x[1] == "INDIPENDENTE" and x[3] == "PASS"]
        host_job = ij.get("_host_hash")
        hb, hr = (host or {}).get("hash_baseline"), (host or {}).get("hash_raccolta")
        b_man = leggi(FILE_CI_MANIFEST_VERIFICATO) if FILE_CI_MANIFEST_VERIFICATO in elencati else None
        motivi = []
        if not mie:
            motivi.append("nessuna riga CI_PROVA INDIPENDENTE PASS nel job")
        if not (isinstance(host_job, str) and RE_HASH.match(host_job)):
            motivi.append("il job non registra l'impronta della macchina")
        elif host_job in (hb, hr, (jobs.get("qualifica-linux") or {}).get("_host_hash")):
            motivi.append("la macchina del job e' la stessa della baseline o della raccolta: non e' un'altra macchina")
        if legami.get(JOB_INDIPENDENTE):
            motivi.append(legami[JOB_INDIPENDENTE])
        elif log_ind is not None:   # the host hash must be COMPUTED in the job's own log (a line «HOST_HASH <sha256>»), not only typed in the provenance
            h_log = [r.split(" ", 1)[1].strip() for r in log_ind.split("\n") if r.startswith(RIGA_HOST + " ")]
            if len(h_log) != 1 or h_log[0] != host_job or (mie and mie[0][4].get("host") != host_job):
                motivi.append("l'impronta della macchina non e' quella calcolata nel log del job (una sola riga %s uguale a quella del record del job e della riga di prova)" % RIGA_HOST)
        if b_man is None:
            motivi.append("manca %s (il manifest dell'albero che il job ha verificato)" % FILE_CI_MANIFEST_VERIFICATO)
        else:
            if sha256_bytes(b_man) != vi.get("manifest_albero_verificato_sha256") or (mie and mie[0][4].get("albero") != vi.get("manifest_albero_verificato_sha256")):
                motivi.append("il manifest dell'albero verificato non e' quello che il job ha dichiarato di aver verificato")
            try:
                verificato = json.loads(b_man.decode("utf-8")).get("file", {})
            except (ValueError, UnicodeDecodeError, AttributeError):
                verificato = {}
            cambiati = sorted(r for r, h in verificato.items() if elencati.get(r) != h)
            if cambiati or not verificato:
                motivi.append("l'albero e' cambiato dopo la verifica indipendente: %s" % (", ".join(cambiati[:3]) or "nessun file verificato"))
        for k in ("zip_sorgenti_sha256", "zip_evidenze_sha256"):
            if not (isinstance(vi.get(k), str) and RE_HASH.match(vi[k])):
                motivi.append("%s mancante" % k)
        if mie and (mie[0][4].get("pacchetto") != vi.get("zip_sorgenti_sha256") or mie[0][4].get("evidenze") != vi.get("zip_evidenze_sha256")):
            motivi.append("gli sha256 dei due zip nel log del job non sono quelli della provenienza")
        out["indipendente_ok"] = not motivi
        out["indipendente_motivo"] = "; ".join(motivi) if motivi else "il job verifica-indipendente (runner nuovo) ha scaricato e verificato i due zip su una macchina diversa"
    return out


def dati_attesi():
    """(records the tree must have, path of the baseline's esiti.tsv) from tools/roadmap/supplementari_v04433.json (`record_attesi`, `esiti_baseline`); ([], None) when the data are not there (a stand-alone copy of this module)."""
    try:
        with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "roadmap", "supplementari_v04433.json"), "rb") as fh:
            d = json.loads(fh.read().decode("utf-8"))
        return [a for a in d.get("record_attesi", []) if isinstance(a, dict) and isinstance(a.get("file"), str)], d.get("esiti_baseline")
    except (OSError, ValueError):
        return [], None


def verifica_albero(radice, versione_attesa=None, attesi=None):
    """Checks an evidence tree OFFLINE, with nothing but its own files. Returns {errori: [sentences], per_file: {rel: [sentences]}, record: [rel of the records], versione, hash_sorgente, id_sessione, manifest_sha256}.
    A sentence in `errori` is global (the tree as a whole is not usable); `per_file` are about one file (that record does not count). Checked: root and symbolic links, manifest (schema, safe paths, sha256 of
    every file, no file that is not listed, no listed file missing), index (unique ids, the file of every record, ids that match, acyclic dependencies), provenance (version, hash, session), every record
    (valida_record) and its coherence with the provenance (same version and source hash: an evidence of another version is refused), the paths of the logs (inside the tree, existing, sha256)."""
    r = {"errori": [], "per_file": {}, "record": [], "versione": None, "hash_sorgente": None, "id_sessione": None, "manifest_sha256": None, "host": None, "git_commit": None}
    err = r["errori"]
    if not os.path.isdir(radice):
        err.append("la cartella delle evidenze non esiste: %s" % radice)
        return r
    if e_collegamento(radice.rstrip("/\\") or radice):
        err.append("la cartella delle evidenze e' un collegamento simbolico o una giunzione: non si segue (si indica la cartella vera)")
        return r
    files, e0 = elenca_file(radice)
    err += e0
    for rel in files:
        if percorso_non_sicuro(rel):
            err.append("nome di file non portabile nella cartella delle evidenze (%s): %r" % (percorso_non_sicuro(rel), rel))
    for need in (FILE_MANIFEST, FILE_INDICE, FILE_PROVENIENZA):
        if need not in files:
            err.append("manca %s: la cartella non e' un albero di evidenze portabile" % need)
    if FILE_MANIFEST not in files:
        return r
    r["manifest_sha256"] = sha256_o_errore(os.path.join(radice, FILE_MANIFEST), FILE_MANIFEST, err)
    if r["manifest_sha256"] is None:
        return r
    man = _json(radice, FILE_MANIFEST, err)
    if not isinstance(man, dict) or man.get("schema") != SCHEMA_MANIFEST or not isinstance(man.get("file"), dict):
        err.append("%s: schema mancante o sconosciuto, o senza l'elenco `file`" % FILE_MANIFEST)
        return r
    elencati = man["file"]
    uscite = man.get("uscite_verificatore", [])
    if not isinstance(uscite, list) or not all(isinstance(x, str) for x in uscite):
        err.append("%s: `uscite_verificatore` deve essere una lista di percorsi" % FILE_MANIFEST)
        uscite = []
    for rel, h in elencati.items():
        mot = percorso_non_sicuro(rel)
        if mot:
            err.append("%s: percorso non ammesso nel manifest (%s): %r" % (FILE_MANIFEST, mot, rel))
            continue
        if rel == FILE_MANIFEST:
            err.append("%s elenca se stesso: un file non puo' contenere il proprio hash" % FILE_MANIFEST)
            continue
        if not (isinstance(h, str) and RE_HASH.match(h)):
            err.append("%s: sha256 non valido per %s" % (FILE_MANIFEST, rel))
            continue
        if rel not in files:
            r["per_file"].setdefault(rel, []).append("elencato nel manifest ma mancante (log o evidenza non recuperabile)")
            err.append("file elencato nel manifest ma mancante: %s" % rel)
            continue
        h_reale = sha256_o_errore(os.path.join(radice, *rel.split("/")), rel, err)
        if h_reale is None:
            r["per_file"].setdefault(rel, []).append("il file non si legge: non si puo' dire che sia quello del manifest")
        elif h_reale != h:
            r["per_file"].setdefault(rel, []).append("lo sha256 del file non e' quello del manifest: il file e' stato alterato dopo la raccolta")
            err.append("sha256 diverso da quello del manifest (file alterato): %s" % rel)
    for rel in files:
        if rel == FILE_MANIFEST or rel in elencati or rel in uscite:
            continue
        err.append("file nell'albero ma non nel manifest (ne' fra le uscite del verificatore): %s" % rel)
    # provenance
    prov = _json(radice, FILE_PROVENIENZA, err) if FILE_PROVENIENZA in files else None
    if isinstance(prov, dict):
        if prov.get("schema") != SCHEMA_PROVENIENZA:
            err.append("%s: schema mancante o sconosciuto" % FILE_PROVENIENZA)
        r["versione"], r["hash_sorgente"], r["id_sessione"] = prov.get("versione"), prov.get("hash_sorgente"), prov.get("id_sessione")
        r["host"] = prov.get("host") if isinstance(prov.get("host"), dict) else None
        r["git_commit"] = prov.get("git_commit") if isinstance(prov.get("git_commit"), str) else None
        if not isinstance(r["versione"], str) or not re.match(r"^\d+(\.\d+)+$", r["versione"] or ""):
            err.append("%s: versione mancante o non valida" % FILE_PROVENIENZA)
        elif versione_attesa and r["versione"] != versione_attesa:
            err.append("evidenze della versione %s, ma si valuta la %s: evidenze di un'altra versione non si usano" % (r["versione"], versione_attesa))
        if r["hash_sorgente"] is not None and not (isinstance(r["hash_sorgente"], str) and RE_HASH.match(r["hash_sorgente"])):
            err.append("%s: hash_sorgente non e' uno SHA-256" % FILE_PROVENIENZA)
        for c in ("id_sessione", "generato_utc", "limite_autenticita"):
            if not isinstance(prov.get(c), str) or not prov[c].strip():
                err.append("%s: manca %s" % (FILE_PROVENIENZA, c))
        if "git_commit" not in prov or (prov["git_commit"] is None and not (isinstance(prov.get("git_commit_motivo"), str) and prov["git_commit_motivo"].strip())):
            err.append("%s: git_commit assente, o null senza git_commit_motivo" % FILE_PROVENIENZA)
    elif FILE_PROVENIENZA in files:
        err.append("%s non e' un oggetto" % FILE_PROVENIENZA)
    if FILE_CI_RUN in files and not AMMETTI_SINTETICO:   # v0.4.43.3 correction cycle 1 (H-7): the portable check refuses a tree whose CI provenance is marked synthetic too (the verifier and the assembler already did)
        ci_marcato = _json(radice, FILE_CI_RUN, [])
        if isinstance(ci_marcato, dict) and ci_marcato.get("sintetico") is True:
            err.append("%s: provenienza CI SINTETICA (costruita da una prova): non e' mai un'evidenza reale di qualificazione" % FILE_CI_RUN)
    # index
    idx = _json(radice, FILE_INDICE, err) if FILE_INDICE in files else None
    ids, dip, per_id = {}, {}, {}
    if isinstance(idx, dict) and idx.get("schema") == SCHEMA_INDICE and isinstance(idx.get("record"), list):
        if prov and isinstance(prov, dict) and idx.get("id_sessione") != prov.get("id_sessione"):
            err.append("%s e %s dicono sessioni diverse (%r, %r)" % (FILE_INDICE, FILE_PROVENIENZA, idx.get("id_sessione"), prov.get("id_sessione")))
        for v in idx["record"]:
            if not isinstance(v, dict) or not isinstance(v.get("id"), str) or not isinstance(v.get("file"), str):
                err.append("%s: voce senza id o file" % FILE_INDICE)
                continue
            if v["id"] in ids:
                err.append("identificativo duplicato nell'indice: %s (nei file %s e %s)" % (v["id"], ids[v["id"]], v["file"]))
                continue
            mot = percorso_non_sicuro(v["file"])
            if mot:
                err.append("%s: percorso non ammesso per %s (%s): %r" % (FILE_INDICE, v["id"], mot, v["file"]))
                continue
            if v["file"].split("/")[0] not in CATEGORIE or not v["file"].endswith(".json") or v["file"].count("/") != 1:
                err.append("%s: %s non sta in una cartella di categoria (%s)" % (FILE_INDICE, v["file"], ", ".join(CATEGORIE)))
                continue
            if v["file"] not in elencati:
                err.append("il record %s (%s) non e' elencato nel manifest" % (v["id"], v["file"]))
                continue
            ids[v["id"]] = v["file"]
            per_id[v["id"]] = v
            dip[v["id"]] = [x for x in (v.get("dipende_da") or []) if isinstance(x, str)]
    else:
        err.append("%s: schema mancante o sconosciuto, o senza l'elenco `record`" % FILE_INDICE)
    for i, ds in dip.items():
        for d in ds:
            if d not in ids:
                err.append("%s dipende da %s, che non e' nell'indice" % (i, d))
    ciclo = cicli_nel_grafo(dip)
    if ciclo:
        err.append("riferimento circolare fra le evidenze: %s" % " -> ".join(ciclo))
    # the record files that exist in the manifest but are not in the index are not accepted silently
    for rel in elencati:
        if rel.endswith(".json") and rel.count("/") == 1 and rel.split("/")[0] in CATEGORIE and rel not in ids.values():
            err.append("record nel manifest ma non nell'indice: %s" % rel)
    # v0.4.43.2 correction cycle 2 (H-1): the tree must have every record the DATA expect (record_attesi) and the baseline's own exit-code file (esiti_baseline, whose sha256 is then in the manifest checked above):
    # a record taken out with the index and the manifest rewritten is an INCOMPLETE tree, not a valid one
    attesi, esiti_rel = dati_attesi() if attesi is None else attesi
    for a_ in attesi:
        if a_["file"] not in ids.values():
            err.append("albero incompleto: manca il record atteso %s (piattaforma %s, criteri %s): evidenza mancante" % (a_["file"], a_.get("piattaforma"), ", ".join(a_.get("criteri", [])) or "nessuno in particolare"))
    if esiti_rel and esiti_rel not in elencati:
        err.append("albero incompleto: manca %s, il file dei codici di uscita della baseline (con il suo sha256 nel manifest): senza, i passi eseguiti non si possono controllare" % esiti_rel)
    # the records
    for i, rel in sorted(ids.items()):
        if rel in r["per_file"]:
            continue   # missing or altered: already said
        e = []
        o = _json(radice, rel, e)
        if o is not None:
            e += valida_record(o, rel)
            if isinstance(o, dict):
                if o.get("id") != i:
                    e.append("l'id del file (%r) non e' quello dell'indice (%r)" % (o.get("id"), i))
                if r["versione"] and o.get("versione") != r["versione"]:
                    e.append("evidenza della versione %s: la provenienza dice %s (evidenza di un'altra versione, rifiutata)" % (o.get("versione"), r["versione"]))
                if r["id_sessione"] and o.get("id_sessione") != r["id_sessione"]:
                    e.append("id_sessione %r diverso da quello della provenienza (%r)" % (o.get("id_sessione"), r["id_sessione"]))
                if o.get("hash_sorgente") is not None and r["hash_sorgente"] and o["hash_sorgente"] != r["hash_sorgente"]:
                    e.append("hash_sorgente %s... diverso da quello della provenienza %s...: evidenza di un altro albero" % (o["hash_sorgente"][:12], r["hash_sorgente"][:12]))
                # the log folder: inside the tree, and every file the record names exists with its sha256
                cl = o.get("cartella_log")
                if isinstance(cl, str) and not percorso_non_sicuro(cl):
                    pref = cl.rstrip("/") + "/"
                    if not any(f.startswith(pref) for f in elencati):
                        e.append("cartella_log %r non contiene nessun file del manifest" % cl)
                    pl, hl = o.get("percorso_log"), o.get("hash_log")
                    if pl is not None:
                        if pl not in elencati:
                            e.append("percorso_log %r non e' nel manifest" % pl)
                        elif hl is not None and elencati[pl] != hl:
                            e.append("hash_log %s... diverso dallo sha256 del manifest per %s" % (hl[:12], pl))
                    for p in o.get("passi") or []:
                        for ref in (p.get("log") or []) if isinstance(p, dict) else []:
                            f = ref.get("file") if isinstance(ref, dict) else None
                            if isinstance(f, str) and not percorso_non_sicuro(f):
                                full = pref + f
                                if full not in elencati:
                                    e.append("passo %r: il log %s non e' nel manifest (log non recuperabile)" % (p.get("nome"), full))
                                elif elencati[full] != ref.get("sha256"):
                                    e.append("passo %r: lo sha256 dichiarato per %s non e' quello del manifest" % (p.get("nome"), full))
        if e:
            r["per_file"].setdefault(rel, []).extend(e)
        r["record"].append(rel)
    return r


def scrivi_json(path, obj):
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    raw = (json.dumps(obj, ensure_ascii=False, indent=1, sort_keys=False) + "\n").encode("utf-8")
    with open(path, "wb") as f:
        f.write(raw)
    return sha256_bytes(raw)


def scrivi_manifest(radice, uscite=()):
    """Writes manifest_sha256.json: every regular file of the tree except the manifest itself and the verifier's outputs (`uscite`, listed by name without a hash). Returns the manifest dict."""
    files, e = elenca_file(radice)
    if e:
        raise ValueError("; ".join(e))
    uscite = sorted(set(uscite))
    voci = {f: sha256_file(os.path.join(radice, *f.split("/"))) for f in files if f != FILE_MANIFEST and f not in uscite}
    man = {"schema": SCHEMA_MANIFEST, "algoritmo": "sha256", "nota": "Dimostra l'INTEGRITA' dei file elencati rispetto a questo elenco; NON dimostra l'autenticita' dei risultati (vedi provenance.json: limite_autenticita).",
           "file": dict(sorted(voci.items(), key=lambda kv: kv[0].encode("utf-8"))), "uscite_verificatore": uscite}
    scrivi_json(os.path.join(radice, FILE_MANIFEST), man)
    return man


def main(argv):
    """python3 -I tools/evidenze_portabili.py <evidence folder> [--versione V]: checks the tree OFFLINE (structure, manifest, index, provenance, records, logs) and prints every problem; exit 0 valid, 1 not valid, 2 usage.
    It does NOT judge the gates (that is tools/verifica_roadmap.py)."""
    a = list(argv[1:])
    if a == ["--host-hash"]:
        print(host_hash())
        return 0
    versione = None
    if "--versione" in a:
        i = a.index("--versione")
        if i + 1 >= len(a):
            print(main.__doc__)
            return 2
        versione = a[i + 1]
        del a[i:i + 2]
    if len(a) != 1:
        print(main.__doc__)
        return 2
    r = verifica_albero(a[0], versione)
    n = len(r["errori"]) + sum(len(v) for v in r["per_file"].values())
    print("Albero %s: versione %s, hash sorgente %s, sessione %s, %d record, manifest sha256 %s" % (a[0], r["versione"], r["hash_sorgente"], r["id_sessione"], len(r["record"]), r["manifest_sha256"]))
    for e in r["errori"]:
        print("  - " + e)
    for f, es in sorted(r["per_file"].items()):
        for e in es:
            print("  - %s: %s" % (f, e))
    print("ESITO: %s" % ("albero valido (integrita' e coerenza: NON l'autenticita')" if not n else "albero NON valido (%d problemi)" % n))
    return 0 if not n else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv))
