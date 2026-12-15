#!/usr/bin/env python3
"""v0.4.43.1 (phase B) - verifier of the engineering roadmap: gates, dependencies, evidence, technical result and engineering authorisation (GO / NO-GO).

HONEST NOTE ON ORIGIN. The file `verifica_roadmap.py` that the roadmap package announced («Eseguire il verificatore») and its `evidence.json` were NEVER delivered to us. This
program is NEW: it was written from the TEXT of the roadmap (tools/roadmap/ROADMAP.md, gate policy, gates G00-G11, checks, dependencies, regressions E01-E12) and from the owner's
specification of v0.4.43.1 (phase B, checks ENG-001..ENG-012). It is not the original verifier and makes no claim to behave like it where the text says nothing. Where the text left room, the
choice is written in tools/roadmap/SCHEMA_EVIDENZE.md («Decisioni di interpretazione»). The verifier proves the STRUCTURAL coherence of the roadmap and of the evidence and applies the
gate policy; it NEVER runs the application checks itself (as the roadmap says): a check is PASS only if a valid evidence file, produced by a real execution, says so.

  python3 tools/verifica_roadmap.py [--gate G00 ...] [--strict | --release] [--hash-sorgente HEX | --pacchetto ZIP | --albero DIR]
         [--roadmap tools/roadmap/roadmap.json] [--evidenze evidence] [--radice .] [--versione 0.4.43.1] [--adesso 2026-12-06T12:00:00Z] [--cartella-log DIR]
         [--approvazioni approvazioni_proprietario.json] [--skip-classificati tools/roadmap/skip_classificati.json] [--componenti componenti.json] [--no-scrivi] [--solo-roadmap] [--json]

Correction cycle 1 (audit of v0.4.43.1) - what the verifier now refuses:
  * a PASS without LOG: every executed step that did not fail points to its log files (inside the log folder, with sha256); the verifier re-reads them and RE-DERIVES the counts, the step status line, the exit
    code, the skips and the platform (tools/derivazione_log.py); a declared result that is not the derived one makes the evidence INVALID (exit 4); so does a command that is not the one registered for the check
    in roadmap.json («comandi_registrati»). This proves CONSISTENCY WITH THE LOGS, not that the logs are genuine: the authority is the CI run that produced them. It is not a tamper-proof seal.
  * a declared platform: a check that needs Windows AND Linux needs one log per platform whose own content shows it (uname, ver, RID of dotnet --info); a platform merely declared is NOT_RUN for that platform.
  * a source hash that is asserted: the verifier ALWAYS recomputes the hash of the tree (--albero, default the root) or of the package (--pacchetto) it evaluates; --hash-sorgente can only confirm it (exit 5 if it differs).
  * an approval that is not the owner's: skips are classified by tools/roadmap/skip_classificati.json (the registry wins over the evidence; an unknown skip is «non_classificato» and blocks; a critical skip is NEVER
    approvable); approvals come only from approvazioni_proprietario.json, per skip id, each with an HMAC-SHA256 over (skip id, source hash, classification, date) made with a key that is NOT in the repository (the
    file named by the environment variable SWISSFM_CHIAVE_PROPRIETARIO; tools/firma_approvazione.py is the owner's tool). Without the key the approvals count as ABSENT. This distinguishes only who holds the key.
  * mandatory checks not run: with the policy «supplementari_non_eseguiti_bloccano_go» (true) the checks ENG, DET, MAT, DB, REG that are NOT_RUN or FAIL block the GO of G00.

Correction cycle 2: in --strict/--release the roadmap and the skip registry are the in-tree files (an alternative: exit 64; policy rules cannot be disabled: exit 3); their path and sha256 are
written in the status and decision files; the evidence hash is bound to RUN_ID/HASH_SORGENTE lines in the logs; the platform proof must come from the same log as the steps (a fabricated, internally
consistent log folder is NOT detectable); every writing run rewrites or removes the gate decision files; the approval HMAC covers the whole entry (canonical JSON minus hmac).

Two distinct results, never mixed:
  * ESITO TECNICO of each gate: what the executed checks say (PASS, FAIL, SKIP, NOT_RUN, INVALIDATED; BLOCKED when a predecessor gate is not PASS).
  * AUTORIZZAZIONE of each gate: GO only if every requirement holds (all checks PASS or SKIP approved and not critical, valid evidence tied to the source hash being evaluated, every
    predecessor GO, nothing invalid); otherwise NO-GO with the reasons.
States: PASS, FAIL, SKIP, NOT_RUN, BLOCKED, INVALIDATED. A check that was not executed is never PASS. A PASS without verifiable evidence is refused. A declared result that the execution
record does not support is refused (ENG-010). Evidence whose source hash differs from the one being evaluated is INVALIDATED (ENG-006/008).

Exit codes (always the same, so that a CI step can rely on them):
  0   default mode: roadmap and evidence are structurally valid (this does NOT authorise a release).  --strict / --release: every requested gate is GO.
  2   --strict / --release only: at least one requested gate is NO-GO (the roadmap text: «--release restituisce exit 2 finché tutti i gate non sono PASS»).
  3   the roadmap is not valid (circular dependency, duplicate id, missing dependency, ...).
  4   an evidence file is not valid (incomplete, declared result not supported by the execution, unknown check, ...).
  5   the source hash being evaluated cannot be determined (bad package, unreadable tree, bad --hash-sorgente).
  64  wrong usage.
Precedence when several apply: 3, then 5, then 4, then 2.

Files written (unless --no-scrivi): <evidenze>/roadmap_status.json, <evidenze>/gate_<id>.json and <radice>/docs/GATE_<id>_DECISION.md (with an EMPTY signature section of the owner) for each requested gate (G00 when none),
<radice>/docs/STATO_ROADMAP.md. These files are generated, never written by hand.
Python 3.10+, standard library only.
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
            _sys.exit(5)
import datetime as dt
import glob
import hashlib
import hmac
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))   # «python3 -I» does not put the script folder on the path
import derivazione_log as dl  # noqa: E402
import evidenze_portabili as ep  # noqa: E402   (v0.4.43.2: portable evidence, the three dimensions)
import analisi_roadmap as ar  # noqa: E402   (v0.4.43.2: phases M and N)

NOME = "verifica_roadmap.py"
VERSIONE_VERIFICATORE = "1.1 (v0.4.43.1 correzione 1, scritto da zero: l'originale non e' mai stato fornito)"
STATI = ("PASS", "FAIL", "SKIP", "NOT_RUN", "BLOCKED", "INVALIDATED")
STATI_PASSO = ("PASS", "FAIL", "SKIP", "NOT_RUN")
CLASSIFICAZIONI = ("critico", "non_critico", "dipendente_ambiente", "dipendente_hardware", "obsoleto", "da_correggere", "non_classificato")
# a skip of one of these classes can NEVER be approved and never closes a gate: «non_classificato» is a skip that tools/roadmap/skip_classificati.json does not know (a new skip is judged before it can pass)
CLASSIFICAZIONI_CHE_BLOCCANO = ("critico", "da_correggere", "non_classificato")
APPROVAZIONI = ("approvato", "in_attesa", "negato")
SCHEMA_EVIDENZA = "swissfm-evidenza/1"
SCHEMA_STATO = "swissfm-roadmap-status/1"
SCHEMA_GATE = "swissfm-gate/1"
EXIT_OK, EXIT_NOGO, EXIT_ROADMAP, EXIT_EVIDENZE, EXIT_HASH, EXIT_USO = 0, 2, 3, 4, 5, 64
RE_HASH = re.compile(r"^[0-9a-f]{64}$")
RE_VERSIONE = re.compile(r"^\d+(?:\.\d+)+$")
SCHEMA_APPROVAZIONI = "swissfm-approvazioni/1"
SCHEMA_SKIP = "swissfm-skip-classificati/1"
ENV_CHIAVE = "SWISSFM_CHIAVE_PROPRIETARIO"   # path of the owner's key file: the key is NEVER in the repository
FILE_APPROVAZIONI = "approvazioni_proprietario.json"
FILE_SKIP = os.path.join("roadmap", "skip_classificati.json")
FILE_ROADMAP = os.path.join("roadmap", "roadmap.json")
FILE_SUPPL = os.path.join("roadmap", "supplementari_v04433.json")   # v0.4.43.2: the supplementary checks of the new specification and the MAP of every supplementary check on its G00 criterion
FILE_DATI = {"diagnostici": os.path.join("roadmap", "requisiti_diagnostici.json"), "g02": os.path.join("roadmap", "requisiti_g02.json"),
             "rischi": os.path.join("roadmap", "rischi_residui.json"), "premature": os.path.join("roadmap", "attivita_premature.json")}
# correction 2 (G-1): policy rules that NO roadmap file can switch off in --strict / --release (the in-tree roadmap must say true for every one of them, and the verifier applies them as true whatever the file says)
REGOLE_NON_DISATTIVABILI = ("pass_richiede_log_verificabile", "supplementari_non_eseguiti_bloccano_go", "supplementari_fail_bloccano", "skip_critico_non_chiude_mai_il_gate",
                            "regressioni_end_to_end_obbligatorie_per_i_gate_indicati")
USCITE_NON_EVIDENZE = ("roadmap_status.json",)   # plus gate_*.json: these are OUTPUTS of this program, not evidence
# rank for «the worst of» (lower = worse). SKIP is split by whether the skip is satisfied (approved and not critical).
RANGO = {"FAIL": 0, "INVALIDATED": 1, "NOT_RUN": 2, "SKIP": 3, "SKIP_OK": 4, "PASS": 5}


# ------------------------------------------------------------------------------------------------------------------------------ roadmap
class RoadmapNonValida(Exception):
    def __init__(self, problemi):
        super().__init__("; ".join(problemi))
        self.problemi = problemi


def carica_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def valida_roadmap(data):
    """Returns the list of problems (empty = valid). ENG-001 (cycles), ENG-002 (duplicate ids), ENG-003 (missing dependencies) live here; every problem is reported, not only the first."""
    p = []
    if not isinstance(data, dict):
        return ["la roadmap non e' un oggetto JSON"]
    gates = data.get("gate")
    if not isinstance(gates, list) or not gates:
        return ["la roadmap non ha nessun gate"]
    ids_gate, visti = [], {}

    def registra(i, dove):
        if not isinstance(i, str) or not i.strip():
            p.append("id vuoto o non testuale in %s" % dove)
            return
        if i in visti:
            p.append("identificativo duplicato: %s (in %s e in %s)" % (i, visti[i], dove))
        else:
            visti[i] = dove
    for g in gates:
        if not isinstance(g, dict):
            p.append("un gate non e' un oggetto")
            continue
        gid = g.get("id")
        registra(gid, "gate")
        ids_gate.append(gid)
        if not isinstance(g.get("dipendenze", []), list):
            p.append("le dipendenze di %s non sono una lista" % gid)
        controlli = g.get("controlli", [])
        if not isinstance(controlli, list) or not controlli:
            p.append("il gate %s non ha controlli" % gid)
            continue
        for c in controlli:
            cid = c.get("id") if isinstance(c, dict) else None
            registra(cid, "controlli di %s" % gid)
            if isinstance(cid, str) and isinstance(gid, str) and not cid.startswith(gid + "-"):
                p.append("il controllo %s e' nel gate %s ma il suo id non comincia con «%s-»" % (cid, gid, gid))
            if isinstance(c, dict) and not isinstance(c.get("piattaforme_richieste", []), list):
                p.append("piattaforme_richieste di %s non e' una lista" % cid)
    for s in data.get("supplementari", []):
        registra(s.get("id"), "supplementari")
        if s.get("gate") not in ids_gate:
            p.append("il controllo supplementare %s indica un gate inesistente: %s" % (s.get("id"), s.get("gate")))
    for r in data.get("regressioni", []):
        registra(r.get("id"), "regressioni")
        for gid in r.get("gate", []):
            if gid not in ids_gate:
                p.append("la regressione %s indica un gate inesistente: %s" % (r.get("id"), gid))
    # dependencies: they must exist (ENG-003) and must not form a cycle (ENG-001)
    dip = {}
    for g in gates:
        if not isinstance(g, dict) or not isinstance(g.get("id"), str):
            continue
        d = g.get("dipendenze", []) if isinstance(g.get("dipendenze", []), list) else []
        dip[g["id"]] = d
        for x in d:
            if x not in ids_gate:
                p.append("il gate %s dipende da un gate inesistente: %s" % (g["id"], x))
            if x == g["id"]:
                p.append("il gate %s dipende da se stesso" % x)
    p.extend(trova_cicli(dip))
    return p


def unisci_supplementari(rm, raw):
    """v0.4.43.2 · merges the supplementary data file into the roadmap IN MEMORY: the checks of the new specification (an id already there takes the new text and phase), the registered commands (lists are
    extended) and the MAP of each supplementary check on its G00 criterion. The gates, their dependencies and the official criteria are NEVER touched. Returns the list of problems (empty = fine)."""
    try:
        d = json.loads(raw.decode("utf-8"))
    except (ValueError, UnicodeDecodeError) as e:
        return ["supplementari_v04433.json non si legge: %s" % e]
    if not isinstance(d, dict) or not isinstance(d.get("supplementari"), list) or not isinstance(d.get("mappa_criteri_g00"), dict):
        return ["supplementari_v04433.json: servono `supplementari` e `mappa_criteri_g00`"]
    gia = {s["id"]: s for s in rm.get("supplementari", [])}
    for s in d["supplementari"]:
        if s.get("id") in gia:
            gia[s["id"]].update({k: s[k] for k in ("testo", "fase") if k in s})
        else:
            rm.setdefault("supplementari", []).append(s)
    reg = rm.setdefault("comandi_registrati", {})
    for k, v in (d.get("comandi_registrati") or {}).items():
        reg[k] = list(reg.get(k, [])) + [x for x in v if x not in reg.get(k, [])]
    rm["mappa_criteri_g00"] = d["mappa_criteri_g00"]
    rm["prerequisiti_esterni"] = d.get("prerequisiti_esterni") or []   # v0.4.43.3 (K): what only the owner can supply; the decision text names it and says which blockers are NOT among them
    rm["id_windows"] = d.get("id_windows") or []
    rm["passi_non_bloccanti"] = d.get("passi_non_bloccanti") or []   # v0.4.43.3 correction cycle 1 (H-2): steps registered as diagnostic / non blocking, each WITH its reason
    pr = problemi_passi_non_bloccanti(rm["passi_non_bloccanti"]) + problemi_registro_passi(d.get("registro_passi"), rm)   # v0.4.43.2 correction (G-8, G-11): which steps may prove each id and which must be there
    if not pr and d.get("registro_passi") is not None:
        rm["registro_passi"] = d["registro_passi"]
    ra = [] if (d.get("record_attesi") is None and not rm.get("supplementari")) else problemi_record_attesi(d.get("record_attesi"), d.get("esiti_baseline"))   # a roadmap with no supplementary check (the small ones of the tests) has nothing to expect
    if not ra and d.get("record_attesi") is not None:
        rm["record_attesi"], rm["esiti_baseline"] = d["record_attesi"], d.get("esiti_baseline")
    return pr + ra + problemi_mappa(rm)


def problemi_record_attesi(attesi, esiti):
    """v0.4.43.2 correction cycle 2 (H-1) · the data `record_attesi` (the records a portable tree must have, per criterion and platform) and `esiti_baseline` (the baseline's own exit-code file, copied in the tree) must be well formed."""
    if attesi is None and esiti is None:
        return ["supplementari_v04433.json: manca `record_attesi` (i record che l'albero delle evidenze deve avere): senza, togliere un record toglierebbe anche gli obblighi che esigeva"]
    p = []
    if not isinstance(esiti, str) or not esiti or esiti.startswith("/") or ".." in esiti.split("/"):
        p.append("esiti_baseline: serve un percorso relativo dentro l'albero")
    if not isinstance(attesi, list) or not attesi:
        return p + ["record_attesi: serve un elenco non vuoto"]
    visti = set()
    for i, a in enumerate(attesi):
        if not isinstance(a, dict) or not isinstance(a.get("file"), str) or not a["file"].endswith(".json") or a["file"].count("/") != 1 or not isinstance(a.get("criteri"), list) or a.get("piattaforma") not in ("linux", "windows", "macos"):
            p.append("record_attesi[%d]: servono `file` (<categoria>/<nome>.json), `piattaforma` e `criteri` (lista)" % i)
            continue
        if a["file"] in visti:
            p.append("record_attesi: %s compare due volte" % a["file"])
        visti.add(a["file"])
    return p


def problemi_registro_passi(registro, rm):
    """The registry of the steps that prove each check id (supplementari_v04433.json, `registro_passi`) must be well formed and cover EVERY supplementary id and the criteria G00-C01..C08; every mandatory step is also an allowed one."""
    if registro is None and not rm.get("supplementari"):
        return []   # a roadmap with no supplementary check (the small ones of the tests) has nothing to register
    if not isinstance(registro, list) or not registro:
        return ["supplementari_v04433.json: manca `registro_passi` (quali passi della baseline provano ogni controllo): senza, un id puo' essere provato da qualunque passo"]
    p = []
    for i, v in enumerate(registro):
        if not isinstance(v, dict) or not isinstance(v.get("id"), str) or not isinstance(v.get("passi"), list) or not v["passi"] or not isinstance(v.get("obbligatori"), list):
            p.append("registro_passi[%d]: servono `id`, `passi` (non vuoto) e `obbligatori`" % i)
            continue
        try:
            for rx in [v["id"]] + v["passi"] + v["obbligatori"]:
                re.compile(rx)
        except (re.error, TypeError) as e:
            p.append("registro_passi[%d]: espressione non valida (%s)" % (i, e))
            continue
        for rx in v["obbligatori"]:
            if rx not in v["passi"]:
                p.append("registro_passi[%d] (%s): il passo obbligatorio /%s/ non e' tra i passi ammessi" % (i, v["id"], rx))
    if p:
        return p
    ufficiali = [c["id"] for g in rm["gate"] if g["id"] == "G00" for c in g["controlli"]]
    ids = [s["id"] for s in rm.get("supplementari", [])] + ufficiali
    for cid in ids:
        if dl.voce_registro(registro, cid) is None:
            p.append("registro_passi: nessuna voce per il controllo %s (ogni id deve avere i suoi passi registrati)" % cid)
    return p


def problemi_passi_non_bloccanti(lista):
    """v0.4.43.3 correction cycle 1 (H-2) · every step registered as non blocking (`passi_non_bloccanti` of supplementari_v04433.json) needs a valid name expression and a reason: a failed step is blocking unless the data say otherwise AND why."""
    if not isinstance(lista, list):
        return ["passi_non_bloccanti: serve un elenco"]
    p = []
    for i, v in enumerate(lista):
        if not isinstance(v, dict) or not isinstance(v.get("passo"), str) or not isinstance(v.get("motivo"), str) or not v["motivo"].strip():
            p.append("passi_non_bloccanti[%d]: servono `passo` (espressione del nome) e `motivo` (non vuoto)" % i)
            continue
        try:
            re.compile(v["passo"])
        except re.error as e:
            p.append("passi_non_bloccanti[%d]: espressione non valida (%s)" % (i, e))
    return p


def problemi_mappa(rm):
    """Every supplementary check must be mapped on a G00 criterion of the roadmap, or declared «trasversale» WITH the reason (phase N: each supplementary check is tied to the pertinent requirement)."""
    p = []
    ufficiali = {c["id"] for g in rm["gate"] for c in g["controlli"] if g["id"] == "G00"}
    mappa = rm.get("mappa_criteri_g00") or {}
    for s in rm.get("supplementari", []):
        m = mappa.get(s["id"])
        if not isinstance(m, dict):
            p.append("il controllo supplementare %s non e' nella mappa dei criteri G00" % s["id"])
            continue
        if m.get("criteri"):
            for c in m["criteri"]:
                if c not in ufficiali:
                    p.append("la mappa di %s indica un criterio che non e' di G00: %s" % (s["id"], c))
        elif not (isinstance(m.get("trasversale"), str) and m["trasversale"].strip()):
            p.append("%s: nessun criterio G00 e nessuna motivazione di «trasversale»" % s["id"])
    for sid in mappa:
        if sid not in {s["id"] for s in rm.get("supplementari", [])}:
            p.append("la mappa nomina un controllo che non esiste: %s" % sid)
    return p


def problemi_politica_strict(rm):
    """Correction 2 (G-1): in --strict / --release the policy rules REGOLE_NON_DISATTIVABILI must be present and true in the roadmap (a roadmap that tries to switch one off is invalid, exit 3)."""
    regole = rm.get("politica", {}).get("regole") if isinstance(rm, dict) and isinstance(rm.get("politica"), dict) else None
    if not isinstance(regole, dict):
        return ["la roadmap non ha «politica.regole»: in --strict le regole %s sono obbligatorie e non disattivabili" % ", ".join(REGOLE_NON_DISATTIVABILI)]
    return ["la regola «%s» non e' true nella roadmap (%r): in --strict / --release non si puo' disattivare" % (k, regole.get(k)) for k in REGOLE_NON_DISATTIVABILI if regole.get(k) is not True]


def trova_cicli(dip):
    """Cycles of the dependency graph, one message per cycle found (iterative DFS, deterministic order)."""
    cicli, stato = [], {}
    for radice in sorted(dip):
        if stato.get(radice):
            continue
        pila = [(radice, iter(sorted(x for x in dip.get(radice, []) if x in dip)))]
        stato[radice] = 1
        percorso = [radice]
        while pila:
            nodo, it = pila[-1]
            avanti = next(it, None)
            if avanti is None:
                stato[nodo] = 2
                pila.pop()
                percorso.pop()
                continue
            if stato.get(avanti) == 1:
                ciclo = percorso[percorso.index(avanti):] + [avanti]
                if avanti != nodo or len(ciclo) > 2:
                    cicli.append("dipendenza circolare: " + " -> ".join(ciclo))
                continue
            if not stato.get(avanti):
                stato[avanti] = 1
                percorso.append(avanti)
                pila.append((avanti, iter(sorted(x for x in dip.get(avanti, []) if x in dip))))
    return cicli


def ordine_topologico(gates):
    dip = {g["id"]: list(g.get("dipendenze", [])) for g in gates}
    ordine, fatti = [], set()
    while len(ordine) < len(dip):
        pronti = sorted(g for g in dip if g not in fatti and all(d in fatti for d in dip[g]))
        if not pronti:
            raise RoadmapNonValida(["dipendenza circolare"])
        for g in pronti:
            ordine.append(g)
            fatti.add(g)
    return ordine


def ids_della_roadmap(rm):
    """{id: ('controllo'|'supplementare'|'regressione', gate id or list of gate ids)}"""
    m = {}
    for g in rm["gate"]:
        for c in g["controlli"]:
            m[c["id"]] = ("controllo", [g["id"]])
    for s in rm.get("supplementari", []):
        m[s["id"]] = ("supplementare", [s["gate"]])
    for r in rm.get("regressioni", []):
        m[r["id"]] = ("regressione", list(r["gate"]))
    return m


# ------------------------------------------------------------------------------------------------------------------------------ evidence
def leggi_data(s):
    if not isinstance(s, str) or not s:
        return None, "data mancante"
    try:
        d = dt.datetime.fromisoformat(s[:-1] + "+00:00" if s.endswith("Z") else s)   # 3.10 does not read «Z»
    except ValueError:
        return None, "data non leggibile (serve ISO 8601 con fuso orario): %r" % s
    if d.tzinfo is None:
        return None, "data senza fuso orario: %r" % s
    return d, None


def peggiore(stati):
    """The worst of a list of step states: FAIL > NOT_RUN > SKIP > PASS."""
    for s in ("FAIL", "NOT_RUN", "SKIP", "PASS"):
        if s in stati:
            return s
    return "NOT_RUN"


class Contesto:
    """What the validation of an evidence file needs besides the file: the classification of every known skip (F-1), the registered commands of the checks and whether a log is required (F-2a),
    and the folder of the logs when the caller wants to override the one written in the evidence (--cartella-log)."""

    def __init__(self, rm=None, skip=None, richiedi_log=True, cartella_log=None, diagnostici=None, na=None, portabile=False):
        self.registro_comandi = (rm or {}).get("comandi_registrati", {}) if isinstance(rm, dict) else {}
        self.registro_passi = (rm or {}).get("registro_passi") if isinstance(rm, dict) else None   # v0.4.43.2 (G-8, G-11): None = the roadmap was not merged with the data (older tests): no binding
        self.record_attesi = (rm or {}).get("record_attesi") if isinstance(rm, dict) else None   # v0.4.43.2 correction cycle 2 (H-1): the records a portable tree must have (None: data not merged, no check)
        self.esiti_baseline = (rm or {}).get("esiti_baseline") if isinstance(rm, dict) else None
        self.passi_non_bloccanti = (rm or {}).get("passi_non_bloccanti") or [] if isinstance(rm, dict) else []   # v0.4.43.3 correction cycle 1 (H-2): [{passo, motivo}] of the steps whose failure does not hold anything back
        self.altra_macchina = False   # H-3: set from the provenance of a portable tree (two different host hashes); False = the other machine is not proved
        self.ci = None                # v0.4.43.3 (phase B): the result of ep.valuta_ci for a portable tree (None: not computed); `valuta` turns it into the conformity of the CI requirements
        self.skip = skip or {}
        self.richiedi_log = richiedi_log
        self.cartella_log = cartella_log
        self.diagnostici = diagnostici   # v0.4.43.2: {id: entry} of tools/roadmap/requisiti_diagnostici.json, or None (the three dimensions are not computed)
        self.na = na or {}
        self.portabile = portabile       # evidence of schema 2: the declared dimensions are compared with the ones the logs give

    def passo_ammesso(self, cid, nome_passo, piattaforma="linux"):
        """True when the step may prove the id: no registry (older data) or an id with no entry for this platform = no binding; otherwise the step name must match one of the entry's `passi`."""
        if self.registro_passi is None:
            return True
        v = dl.voce_registro(self.registro_passi, cid, piattaforma)
        return True if v is None else dl.passo_ammesso(v, nome_passo)

    def comandi_di(self, cid):
        """The regular expressions of the commands registered for a check id: exact key, plus the keys that end with «*» and are a prefix of the id («DET-*»)."""
        out = list(self.registro_comandi.get(cid, []))
        for k, v in self.registro_comandi.items():
            if k.endswith("*") and cid.startswith(k[:-1]):
                out += v
        return out


def carica_skip_classificati(path):
    """tools/roadmap/skip_classificati.json -> {check name: {id, classificazione, motivo, proposto_da}}. Raises ValueError with a sentence when the file is not valid.
    This file is the single source of truth of the classification of the skipped checks (docs/INVENTARIO_SKIP_V04431.md shows it; a test keeps the two equal)."""
    try:
        with open(path, "rb") as fh:
            raw = fh.read()
    except OSError as e:
        raise ValueError("il registro degli skip non si legge (%s): %s" % (path, e))
    return carica_skip_da_byte(raw, path)


def carica_skip_da_byte(raw, origine):
    """The registry from its bytes (a file of the tree or an entry of a package). Raises ValueError with a sentence."""
    try:
        d = json.loads(raw.decode("utf-8"))
    except (ValueError, UnicodeDecodeError) as e:
        raise ValueError("il registro degli skip non si legge (%s): %s" % (origine, e))
    if not isinstance(d, dict) or d.get("schema") != SCHEMA_SKIP or not isinstance(d.get("skip"), dict):
        raise ValueError("il registro degli skip non ha lo schema %s" % SCHEMA_SKIP)
    out, ids = {}, {}
    for nome, v in d["skip"].items():
        if not isinstance(v, dict):
            raise ValueError("skip %r: non e' un oggetto" % nome)
        for k in ("id", "classificazione", "motivo", "proposto_da"):
            if not isinstance(v.get(k), str) or not v[k].strip():
                raise ValueError("skip %r: manca «%s»" % (nome, k))
        if v["classificazione"] not in CLASSIFICAZIONI or v["classificazione"] == "non_classificato":
            raise ValueError("skip %r: classificazione non valida (%r)" % (nome, v["classificazione"]))
        if v["id"] in ids:
            raise ValueError("id di skip duplicato: %s (%r e %r)" % (v["id"], ids[v["id"]], nome))
        ids[v["id"]] = nome
        out[nome] = v
    return out


def messaggio_approvazione(voce):
    """The bytes that the owner's HMAC covers (correction 2, G-7): the CANONICAL JSON (sorted keys, no spaces, UTF-8) of the WHOLE approval entry minus its signature «hmac» - so id_skip, classificazione, hash_sorgente,
    data, da, riferimento and any other field: changing or adding anything after the signature invalidates it. Never a wildcard, never a reason text standing in for an id."""
    corpo = {k: v for k, v in voce.items() if k != "hmac"}
    return ("swissfm-approvazione/2\n" + json.dumps(corpo, sort_keys=True, separators=(",", ":"), ensure_ascii=False)).encode("utf-8")


def firma_approvazione(chiave, voce):
    """HMAC-SHA256 hex of the approval entry (a dict with or without «hmac»: the signature itself is never part of what is signed)."""
    return hmac.new(chiave, messaggio_approvazione(voce), hashlib.sha256).hexdigest()


def leggi_chiave(env=None):
    """(key bytes or None, sentence). The key is read from the file whose path is in SWISSFM_CHIAVE_PROPRIETARIO; without it the approvals are treated as ABSENT."""
    env = os.environ if env is None else env
    p = env.get(ENV_CHIAVE)
    if not p:
        return None, "la variabile %s non e' impostata: le approvazioni non si possono verificare e valgono come assenti" % ENV_CHIAVE
    try:
        with open(p, "rb") as fh:
            k = fh.read().strip()
    except OSError as e:
        return None, "la chiave del proprietario non si legge (%s): le approvazioni valgono come assenti" % (e.strerror or e)
    if len(k) < 16:
        return None, "la chiave del proprietario e' troppo corta (almeno 16 byte): le approvazioni valgono come assenti"
    return k, "chiave del proprietario letta da %s (il contenuto non e' mai scritto)" % ENV_CHIAVE


def carica_approvazioni(path, hash_corrente, registro, env=None):
    """The signed approvals of the owner. Returns {"valide": {skip id: entry}, "rifiutate": [{id, motivo}], "chiave": bool, "nota": str, "file": path or None}.
    An approval counts only if: the key is available, the HMAC over the WHOLE entry (canonical JSON minus the signature: skip id, source hash, class, date, who, reference, ...) is right, the source hash is the one being evaluated (otherwise it is STALE), the skip id is
    in the registry, the class in the approval is the registry's one and that class is not critical / to-be-fixed / unclassified (those can NEVER be approved, signed or not).
    WHAT THIS DISTINGUISHES: only who holds the key. It does not prove who that person is, nor that the decision was wise."""
    r = {"valide": {}, "rifiutate": [], "chiave": False, "nota": "", "file": path if path and os.path.exists(path) else None}
    chiave, frase = leggi_chiave(env)
    r["chiave"], r["nota"] = chiave is not None, frase
    if not r["file"]:
        r["nota"] += "; nessun file di approvazioni (%s): nessuna approvazione" % (path or FILE_APPROVAZIONI)
        return r
    try:
        with open(path, encoding="utf-8") as fh:
            d = json.load(fh)
    except (OSError, ValueError) as e:
        r["rifiutate"].append({"id": "(file)", "motivo": "il file delle approvazioni non e' leggibile: %s" % e})
        return r
    voci = d.get("approvazioni") if isinstance(d, dict) and d.get("schema") == SCHEMA_APPROVAZIONI else None
    if not isinstance(voci, list):
        r["rifiutate"].append({"id": "(file)", "motivo": "il file non ha lo schema %s e una lista «approvazioni»" % SCHEMA_APPROVAZIONI})
        return r
    per_id = {v["id"]: v for v in registro.values()}
    for e in voci:
        sid = e.get("id_skip") if isinstance(e, dict) else None
        def no(m):
            r["rifiutate"].append({"id": sid if isinstance(sid, str) else "(senza id)", "motivo": m})
        if not isinstance(e, dict) or not isinstance(sid, str):
            no("voce senza id_skip")
            continue
        manca = [k for k in ("classificazione", "hash_sorgente", "data", "da", "riferimento", "hmac") if not isinstance(e.get(k), str) or not e[k].strip()]
        if manca:
            no("manca %s" % ", ".join(manca))
            continue
        if sid not in per_id:
            no("lo skip %s non e' nel registro" % sid)
            continue
        cl = per_id[sid]["classificazione"]
        if cl in CLASSIFICAZIONI_CHE_BLOCCANO:
            no("lo skip %s e' %s: non si approva mai (nemmeno con una firma giusta)" % (sid, cl))
            continue
        if e["classificazione"] != cl:
            no("la classe dell'approvazione (%s) non e' quella del registro (%s)" % (e["classificazione"], cl))
            continue
        if leggi_data(e["data"])[0] is None:
            no("data non leggibile")
            continue
        if chiave is None:
            no("firma non verificabile: manca la chiave del proprietario")
            continue
        if not hmac.compare_digest(e["hmac"].lower(), firma_approvazione(chiave, e)):
            no("firma HMAC non valida")
            continue
        if hash_corrente is not None and e["hash_sorgente"] != hash_corrente:
            no("approvazione STANTIA: firmata per l'hash sorgente %s..., si valuta %s..." % (e["hash_sorgente"][:12], hash_corrente[:12]))
            continue
        r["valide"][sid] = e
    return r


def valida_saltati(saltati, dove, ctx=None):
    ctx = ctx or Contesto()
    err = []
    if not isinstance(saltati, list):
        return ["%s: saltati non e' una lista" % dove]
    for i, s in enumerate(saltati):
        w = "%s, saltato %d" % (dove, i + 1)
        if not isinstance(s, dict):
            err.append("%s: non e' un oggetto" % w)
            continue
        for k in ("nome", "motivo"):
            if not isinstance(s.get(k), str) or not s.get(k).strip():
                err.append("%s: manca «%s» (uno skip senza motivo non e' ammesso)" % (w, k))
        if s.get("classificazione") not in CLASSIFICAZIONI:
            err.append("%s: classificazione non valida (%r; ammesse: %s)" % (w, s.get("classificazione"), ", ".join(CLASSIFICAZIONI)))
        if "approvazione" in s:
            err.append("%s: un'approvazione non puo' stare nell'evidenza (chi scrive l'evidenza si auto-approverebbe): le approvazioni sono nel file firmato %s" % (w, FILE_APPROVAZIONI))
        reg = ctx.skip.get(s.get("nome")) if isinstance(s.get("nome"), str) else None
        if reg:
            if s.get("classificazione") != reg["classificazione"]:
                err.append("%s: classificazione dichiarata %r ma il registro degli skip dice %r (il registro vale)" % (w, s.get("classificazione"), reg["classificazione"]))
            if s.get("id") != reg["id"]:
                err.append("%s: id %r diverso da quello del registro (%s)" % (w, s.get("id"), reg["id"]))
        elif isinstance(s.get("nome"), str) and s.get("classificazione") != "non_classificato":
            err.append("%s: lo skip non e' nel registro degli skip: puo' essere solo «non_classificato» (dichiarato %r)" % (w, s.get("classificazione")))
    return err


def deriva_passo(p, dove, ctx=None):
    """What the execution record of ONE step supports, whatever the step says about itself. Returns (derived state, errors). ENG-010 lives here: the declared result is compared with this."""
    err = []
    if not isinstance(p, dict):
        return "NOT_RUN", ["%s: non e' un oggetto" % dove]
    dich = p.get("risultato")
    if dich not in STATI_PASSO:
        err.append("%s: risultato non valido (%r; ammessi %s)" % (dove, dich, ", ".join(STATI_PASSO)))
    if not isinstance(p.get("eseguito"), bool):
        err.append("%s: «eseguito» deve essere true o false" % dove)
        return "NOT_RUN", err
    saltati = p.get("saltati")
    if saltati is not None:
        err += valida_saltati(saltati, dove, ctx)
    if not p["eseguito"]:
        if dich in ("PASS", "FAIL"):
            err.append("%s: dichiarato %s ma NON eseguito (un risultato dichiarato non e' un risultato eseguito)" % (dove, dich))
        der = "SKIP" if dich == "SKIP" else "NOT_RUN"
        if der == "NOT_RUN" and not (isinstance(p.get("motivo"), str) and p["motivo"].strip()):
            err.append("%s: NOT_RUN senza motivo" % dove)
        if der == "SKIP" and not (isinstance(saltati, list) and saltati):
            err.append("%s: SKIP senza l'elenco di cio' che e' stato saltato (con motivo, classificazione, approvazione)" % dove)
        return der, err
    codice, prove = p.get("codice_uscita"), p.get("prove")
    if codice is None and prove is None:
        err.append("%s: eseguito ma senza codice di uscita ne' conteggio delle prove: non e' verificabile" % dove)
        return "NOT_RUN", err
    if codice is not None and not (codice == "diverso_da_zero" or (isinstance(codice, int) and not isinstance(codice, bool))):
        err.append("%s: codice_uscita deve essere un intero o «diverso_da_zero»" % dove)
        return "NOT_RUN", err
    fallite = 0
    passate = saltate = totale = None
    if prove is not None:
        if not isinstance(prove, dict) or not all(isinstance(prove.get(k), int) and not isinstance(prove.get(k), bool) and prove.get(k) >= 0 for k in ("totale", "passate", "fallite")):
            err.append("%s: «prove» deve avere totale, passate, fallite (interi >= 0) e, se ci sono, saltate" % dove)
            return "NOT_RUN", err
        totale, passate, fallite, saltate = prove["totale"], prove["passate"], prove["fallite"], prove.get("saltate", 0)
        if not isinstance(saltate, int) or isinstance(saltate, bool) or saltate < 0 or passate + fallite + saltate != totale:
            err.append("%s: i conteggi non tornano (passate %s + fallite %s + saltate %s != totale %s)" % (dove, passate, fallite, saltate, totale))
            return "NOT_RUN", err
        if saltate and not (isinstance(saltati, list) and len(saltati) == saltate):
            err.append("%s: %d prove saltate ma %d descritte: uno skip silenzioso non e' ammesso" % (dove, saltate, len(saltati) if isinstance(saltati, list) else 0))
    if (codice is not None and codice != 0) or fallite > 0:
        der = "FAIL"
    elif prove is not None and passate == 0 and saltate == 0:
        der = "NOT_RUN"   # exit 0 but nothing was proved: a suite that ran zero tests proves nothing
    elif prove is not None and passate == 0:
        der = "SKIP"
    else:
        der = "PASS"
    if der == "NOT_RUN" and dich == "NOT_RUN":
        pass
    elif dich in STATI_PASSO and dich != der:
        err.append("%s: dichiarato %s ma l'esecuzione registrata dice %s (codice di uscita %s, prove %s)" % (dove, dich, der, codice, prove))
    return der, err


def cartella_dei_log(obj, ctx):
    return ctx.cartella_log or obj.get("cartella_log")


def verifica_log_passo(p, nome, der, obj, ctx):
    """F-2a. Re-reads the logs of ONE executed step and compares what they say with what the step declares. Returns (errors, info). The comparison covers: the file sha256 and the folder, the exit code
    (declared integer = the exit file; «diverso_da_zero» = not zero), the counts (declared = the ones the log prints), the «-> STATUS» line against the exit code, the state the record supports against the state
    the log supports, and the skipped checks (declared names = the SKIP lines). It proves CONSISTENCY with the logs, not that the logs are genuine (see tools/derivazione_log.py)."""
    pre = "passo «%s»: " % nome
    cart = cartella_dei_log(obj, ctx)
    if not isinstance(cart, str) or not cart:
        return [pre + "nessuna cartella dei log (campo «cartella_log» o --cartella-log): un risultato senza log non e' verificabile"], {}
    if not os.path.isdir(cart):
        return [pre + "la cartella dei log non esiste: %s" % cart], {}
    d = dl.deriva(cart, p.get("log"), p.get("sezione") or nome)
    if d["errori"]:
        return [pre + "log: " + e for e in d["errori"]], {}
    err = []
    sd = dl.stato_da(d["codice"], d["prove"])
    atteso = "PASS" if d["codice"] == 0 else ("NOT_RUN" if d["codice"] == 2 else "FAIL")
    if d["stato_log"] != atteso:
        err.append(pre + "la riga «-> %s» del log contraddice il codice di uscita %s del file degli esiti (atteso %s)" % (d["stato_log"], d["codice"], atteso))
    if d["codice"] == 2:
        sd = "NOT_RUN"
    cod = p.get("codice_uscita")
    if isinstance(cod, int) and not isinstance(cod, bool) and cod != d["codice"]:
        err.append(pre + "codice di uscita dichiarato %s ma il file degli esiti dice %s" % (cod, d["codice"]))
    if cod == "diverso_da_zero" and d["codice"] == 0:
        err.append(pre + "dichiarato «diverso_da_zero» ma il file degli esiti dice 0")
    pr = p.get("prove")
    if isinstance(pr, dict):
        dich = (pr.get("totale"), pr.get("passate"), pr.get("fallite"), pr.get("saltate", 0))
        if d["prove"] is None:
            err.append(pre + "conteggi dichiarati %s ma nel log non c'e' nessuna riga di riepilogo dei conteggi" % (dich,))
        elif tuple(d["prove"]) != dich:
            err.append(pre + "conteggi dichiarati (totale, passate, fallite, saltate) %s ma il log dice %s" % (dich, tuple(d["prove"])))
    if der in ("PASS", "FAIL", "SKIP", "NOT_RUN") and der != sd:
        err.append(pre + "il record dichiara/supporta %s ma i log derivano %s (codice %s, conteggi %s)" % (der, sd, d["codice"], d["prove"]))
    ln = dl.limite_noto(d["righe"])
    if (p.get("limite_noto") or 0) != ln:
        err.append(pre + "limiti noti dichiarati %s ma il log ne riporta %d" % (p.get("limite_noto") or 0, ln))
    dichiarati = sorted((s.get("nome"), (s.get("motivo") or "").strip()) for s in (p.get("saltati") or []) if isinstance(s, dict))
    if dichiarati != sorted(d["saltati"]):
        err.append(pre + "gli skip dichiarati (%d) non sono quelli del log (%d righe SKIP)" % (len(dichiarati), len(d["saltati"])))
    return err, {"righe": d["righe"], "derivato_log": sd, "id_corsa": d["id_corsa"], "hash_log": d["hash_log"], "ref_log": d["ref_log"]}


def valida_evidenza(obj, ids_noti, nome, ctx=None):
    """(normalised evidence or None, errors). Completeness (ENG-009) and declared-vs-executed (ENG-010) are decided here; the source hash is compared later (ENG-006/008).
    With ctx.richiedi_log (the default) every executed step that did not fail must point to its LOG FILES (with sha256, inside the log folder): the verifier re-reads them and re-derives the exit code, the counts,
    the step status line and the skips, and refuses the evidence when the declared result is not the derived one (F-2a); the platform counts as proved only if a log shows it (F-2b)."""
    ctx = ctx or Contesto()
    err = []
    if not isinstance(obj, dict):
        return None, ["%s: non e' un oggetto JSON" % nome]
    if obj.get("schema") != SCHEMA_EVIDENZA:
        err.append("schema mancante o sconosciuto (serve %r, c'e' %r)" % (SCHEMA_EVIDENZA, obj.get("schema")))
    data, e = leggi_data(obj.get("data"))
    if e:
        err.append(e)
    if not isinstance(obj.get("versione"), str) or not RE_VERSIONE.match(obj.get("versione", "")):
        err.append("versione mancante o non valida (serve per esempio 0.4.43.1)")
    amb = obj.get("ambiente")
    piattaforma = amb.get("piattaforma") if isinstance(amb, dict) else None
    if not isinstance(piattaforma, str) or not piattaforma.strip():
        err.append("ambiente mancante o senza «piattaforma» (linux, windows, ...)")
    else:
        piattaforma = piattaforma.strip().lower()
    if not isinstance(obj.get("comando"), str) or not obj["comando"].strip():
        err.append("comando mancante (il comando eseguito, o per un NOT_RUN quello previsto)")
    if "limitazioni" not in obj or not isinstance(obj.get("limitazioni"), list) or not all(isinstance(x, str) for x in obj["limitazioni"]):
        err.append("limitazioni mancanti (una lista di frasi, anche vuota)")
    if obj.get("risultato") not in STATI_PASSO:
        err.append("risultato mancante o non valido (%r; ammessi %s)" % (obj.get("risultato"), ", ".join(STATI_PASSO)))
    hs = obj.get("hash_sorgente")
    if "hash_sorgente" not in obj or not (hs is None or (isinstance(hs, str) and RE_HASH.match(hs))):
        err.append("hash_sorgente mancante o non valido (64 cifre esadecimali minuscole)")
    # steps: the atomic executed units. Without «passi» the file is ONE step described by «esecuzione».
    passi_raw = obj.get("passi")
    if passi_raw is None:
        es = obj.get("esecuzione")
        if not isinstance(es, dict):
            err.append("manca «esecuzione» (o «passi»): senza non si sa se la prova e' stata eseguita")
            es = {}
        passi_raw = [dict({"comando": obj.get("comando")}, **dict(es, nome="(intero)", risultato=obj.get("risultato")))]
    if not isinstance(passi_raw, list) or not passi_raw:
        err.append("«passi» deve essere una lista non vuota")
        passi_raw = []
    passi, derivati, info_log = {}, {}, {}
    for i, p in enumerate(passi_raw):
        nm = p.get("nome") if isinstance(p, dict) else None
        if not isinstance(nm, str) or not nm.strip():
            err.append("passo %d senza nome" % (i + 1))
            continue
        if nm in passi:
            err.append("passo duplicato: %s" % nm)
            continue
        der, e2 = deriva_passo(p, "passo «%s»" % nm, ctx)
        err += e2
        passi[nm], derivati[nm] = p, der
        if ctx.richiedi_log and isinstance(p, dict) and p.get("eseguito") is True and (der in ("PASS", "SKIP") or p.get("log") is not None):
            e3, info_log[nm] = verifica_log_passo(p, nm, der, obj, ctx)
            err += e3
    if ctx.richiedi_log and info_log:
        # correction 2 (G-2): the source hash and the run id of the evidence are the ones the LOGS carry (the lines «HASH_SORGENTE» / «RUN_ID» that the run wrote in each step section), not only a field that whoever
        # writes the JSON can change; correction 2 (G-3): all the steps are of ONE run
        ids_corsa = {i.get("id_corsa") for i in info_log.values() if i.get("id_corsa")}
        for nm, i in info_log.items():
            if i.get("hash_log") and hs != i["hash_log"]:
                err.append("passo «%s»: l'hash_sorgente dell'evidenza (%s...) non e' quello scritto nel log della corsa (%s...): un'evidenza non si rilega a un albero diverso da quello che la corsa ha provato" % (nm, (hs or "assente")[:12], i["hash_log"][:12]))
        if len(ids_corsa) > 1:
            err.append("i passi non sono della stessa corsa: identificativi diversi nei log (%s)" % ", ".join(sorted(ids_corsa)))
        dich_id = obj.get("id_corsa")
        if len(ids_corsa) == 1:
            if not isinstance(dich_id, str) or not dich_id:
                err.append("manca «id_corsa»: l'evidenza deve dire di quale corsa e' (quello scritto nei log: %s)" % next(iter(ids_corsa)))
            elif dich_id not in ids_corsa:
                err.append("id_corsa dichiarato %r ma i log sono della corsa %s" % (dich_id, next(iter(ids_corsa))))
        prova_h = amb.get("prova_hash") if isinstance(amb, dict) else None
        if prova_h is not None:
            cart_h = cartella_dei_log(obj, ctx)
            try:
                righe_h = [r.strip() for r in dl.leggi_ref(cart_h, prova_h).decode("utf-8", errors="replace").split("\n") if r.strip()]
                if not righe_h or righe_h[-1] != hs:
                    err.append("tree.hash della cartella dei log (%s...) diverso dall'hash_sorgente dell'evidenza (%s...)" % ((righe_h[-1] if righe_h else "vuoto")[:12], (hs or "assente")[:12]))
            except (ValueError, TypeError, AttributeError) as e:
                err.append("prova dell'hash (tree.hash): %s" % e)
    if passi and any(derivati[n] in ("PASS", "FAIL") for n in passi) and not (isinstance(hs, str) and RE_HASH.match(hs)):
        err.append("un passo e' stato eseguito ma l'hash_sorgente manca: non si puo' legare la prova ai sorgenti")
    if passi and not ctx.portabile and obj.get("risultato") in STATI_PASSO and peggiore(list(derivati.values())) != obj["risultato"] and not any("non e' verificabile" in x for x in err):
        err.append("il risultato del file (%s) non e' quello che dicono i passi eseguiti (%s)" % (obj["risultato"], peggiore(list(derivati.values()))))
    piattaforma_provata = False
    prova = amb.get("prova_piattaforma") if isinstance(amb, dict) else None
    if ctx.richiedi_log and prova is not None:
        cart = cartella_dei_log(obj, ctx)
        if not isinstance(cart, str) or not os.path.isdir(cart or ""):
            err.append("prova della piattaforma: la cartella dei log manca o non esiste")
        else:
            pl, id_p, h_p, e4 = dl.deriva_piattaforma_corsa(cart, prova if isinstance(prova, dict) else {})
            err += ["prova della piattaforma: " + e for e in e4]
            if pl is not None and pl != piattaforma:
                err.append("la piattaforma dichiarata e' %s ma il log mostra %s" % (piattaforma, pl))
            elif pl is not None and not e4:
                piattaforma_provata = True
            # correction 2 (G-3): the platform proof is a section of the SAME log file (same sha256) as the steps and of the SAME run: one build log cannot be paired with the platform capture of another run
            for nm, i in info_log.items():
                if i.get("ref_log") and isinstance(prova, dict) and (prova.get("file"), prova.get("sha256")) != i["ref_log"]:
                    err.append("prova della piattaforma: non e' nello stesso file di log (stesso sha256) del passo «%s»: la piattaforma deve essere provata dalla stessa corsa dei passi" % nm)
                    piattaforma_provata = False
                if i.get("id_corsa") and id_p and i["id_corsa"] != id_p:
                    err.append("prova della piattaforma: la corsa del log della piattaforma (%s) non e' quella del passo «%s» (%s)" % (id_p, nm, i["id_corsa"]))
                    piattaforma_provata = False
                if i.get("hash_log") and h_p and i["hash_log"] != h_p:
                    err.append("prova della piattaforma: l'hash dei sorgenti della sezione piattaforma non e' quello del passo «%s»" % nm)
                    piattaforma_provata = False
    controlli = []
    raw_controlli = obj.get("controlli")
    if not isinstance(raw_controlli, list):
        err.append("«controlli» mancante: un'evidenza deve dire quali controlli della roadmap copre")
        raw_controlli = []
    visti = set()
    for i, c in enumerate(raw_controlli):
        if not isinstance(c, dict) or not isinstance(c.get("id"), str):
            err.append("controllo %d senza id" % (i + 1))
            continue
        cid = c["id"]
        if cid not in ids_noti:
            err.append("controllo inesistente nella roadmap: %s" % cid)
            continue
        plat = (c.get("piattaforma") or piattaforma or "")
        plat = plat.strip().lower() if isinstance(plat, str) else ""
        if (cid, plat) in visti:
            err.append("controllo %s elencato due volte per la piattaforma %s" % (cid, plat))
        visti.add((cid, plat))
        dich = c.get("risultato")
        m = re.match(r"^PASS_([A-Z0-9]+)_ONLY$", dich) if isinstance(dich, str) else None
        solo = m.group(1).lower() if m else None
        base = "PASS" if m else dich
        if base not in STATI_PASSO:
            err.append("controllo %s: risultato non valido (%r; ammessi %s e PASS_<PIATTAFORMA>_ONLY)" % (cid, dich, ", ".join(STATI_PASSO)))
            continue
        if solo and solo != plat:
            err.append("controllo %s: %s ma la piattaforma dell'evidenza e' %s" % (cid, dich, plat))
        nomi = c.get("passi")
        if nomi is None:
            nomi = list(passi)
        if not isinstance(nomi, list) or not nomi or any(n not in passi for n in nomi):
            err.append("controllo %s: «passi» cita passi che non ci sono" % cid)
            continue
        der = peggiore([derivati[n] for n in nomi])
        if ctx.richiedi_log and ids_noti[cid][0] == "supplementare" and der != "NOT_RUN":
            # a supplementary check (ENG, DET, MAT, DB, REG) is proved by the lines of the logs that name its id, not by the state of the whole suite (F-3)
            if ctx.registro_passi is not None and plat == "linux":
                # v0.4.43.2 correction (G-8, G-11): ONLY the steps REGISTERED for this id may prove it (the lines of any other step are ignored), and the MANDATORY steps must be there: fewer steps = NOT_RUN
                stato_r, _usati, _pb = dl.valuta_id(ctx.registro_passi, cid, {n: info_log.get(n, {}).get("righe", []) for n in nomi}, plat)
                der = stato_r or "NOT_RUN"
            else:
                righe = [r for n in nomi for r in info_log.get(n, {}).get("righe", [])]
                der = dl.stato_id(righe, cid) or "NOT_RUN"
        if base != der:
            err.append("controllo %s: dichiarato %s ma i passi eseguiti dicono %s (un risultato dichiarato non e' un risultato eseguito)" % (cid, base, der))
        if ctx.richiedi_log:   # F-2a: the command of an executed step must be the one REGISTERED for the check (roadmap.json, «comandi_registrati»)
            reg = ctx.comandi_di(cid)
            for n in nomi:
                if derivati[n] in ("PASS", "SKIP") and passi[n].get("eseguito") is True:
                    cmd = passi[n].get("comando")
                    if not reg:
                        err.append("controllo %s: nessun comando registrato nella roadmap per questo controllo: il passo «%s» non puo' provarlo" % (cid, n))
                    elif not isinstance(cmd, str) or not any(re.fullmatch(rx, cmd) for rx in reg):
                        err.append("controllo %s: il comando del passo «%s» (%r) non e' uno di quelli registrati per questo controllo" % (cid, n, cmd))
        saltati = []
        for n in nomi:
            if ids_noti.get(cid, ("", ""))[0] == "supplementare":   # a supplementary check is proved by ITS OWN log lines: the skips of the step that prints them belong to the official check G00-C04
                break
            for s in (passi[n].get("saltati") or []):
                if isinstance(s, dict):
                    reg_s = ctx.skip.get(s.get("nome"))   # the registry wins: the class of a skip is never taken from the evidence
                    saltati.append(dict(s, classificazione=reg_s["classificazione"] if reg_s else "non_classificato", id=reg_s["id"] if reg_s else s.get("id")))
        dimensioni = None
        if ctx.diagnostici is not None:
            # v0.4.43.2 (phase C): the THREE dimensions of this check, recomputed from the log lines of the steps that prove it; a record of schema 2 that declares something else is refused (RES-011)
            righe_c = [r for n in nomi if ctx.passo_ammesso(cid, n, plat) for r in info_log.get(n, {}).get("righe", [])]   # v0.4.43.2 (G-8): the lines of steps not registered for the id do not count
            dimensioni = ep.dimensioni_controllo(cid, der, righe_c, ctx.diagnostici, ctx.na, plat, ctx.altra_macchina)
            if ctx.portabile:
                for k in ("execution_status", "test_status", "requirement_status"):
                    if c.get(k) != dimensioni[k]:
                        err.append("controllo %s: %s dichiarato %s ma i log derivano %s (la conformita' del requisito non si dichiara: si deriva dai marcatori del log)" % (cid, k, c.get(k), dimensioni[k]))
                if dimensioni["requirement_status"] == "REQUIREMENT_FAIL":
                    for k in ("risk_id", "target_gate", "severity"):
                        if c.get(k) != dimensioni.get(k):
                            err.append("controllo %s: %s dichiarato %r ma i log e i dati derivano %r" % (cid, k, c.get(k), dimensioni.get(k)))
                err += ["controllo %s: %s" % (cid, x) for x in ep.combinazione_incoerente(c.get("execution_status"), c.get("test_status"), c.get("requirement_status"), c.get("motivo_non_applicabilita"))]
        controlli.append({"id": cid, "piattaforma": plat, "dichiarato": dich, "derivato": der, "saltati": saltati, "passi": nomi, "note": c.get("note"), "dimensioni": dimensioni})
    requisiti, diag_derivati = [], []
    if ctx.diagnostici is not None:
        ids_ctrl = {c["id"] for c in controlli}
        voci_dim = [c["dimensioni"] for c in controlli]
        for nm, inf in info_log.items():
            if derivati.get(nm) != "PASS" or not inf:
                continue
            for dname in ctx.diagnostici:
                if dname in ids_ctrl:
                    continue
                if not ctx.passo_ammesso(dname, nm, piattaforma or "linux"):
                    continue   # v0.4.43.2 (G-8): a defect marker counts only from a step registered for that id
                dd = ep.dimensioni_controllo(dname, "PASS", inf["righe"], ctx.diagnostici, ctx.na, piattaforma or "")
                if dd["requirement_status"] == "REQUIREMENT_FAIL":
                    diag_derivati.append((dname, nm, dd))
        if ctx.portabile:
            dichiarati = {(d.get("check_id"), d.get("passo")): d for d in (obj.get("diagnostici") or []) if isinstance(d, dict)}
            for dname, nm, dd in diag_derivati:
                d = dichiarati.get((dname, nm))
                if d is None:
                    err.append("diagnostico non dichiarato: il log del passo «%s» documenta il difetto %s (requisito non soddisfatto) ma il record non lo dichiara: un difetto noto non si omette (RES-007)" % (nm, dname))
                    continue
                for k in ("execution_status", "test_status", "requirement_status", "risk_id", "target_gate", "severity"):
                    if d.get(k) != dd.get(k):
                        err.append("diagnostico %s: %s dichiarato %r ma i log derivano %r" % (dname, k, d.get(k), dd.get(k)))
            visti = {(a, b) for a, b, _ in diag_derivati}
            for k in dichiarati:
                if k not in visti:
                    err.append("diagnostico %s dichiarato per il passo %r ma il suo log non lo mostra" % (k[0], k[1]))
        voci_dim += [dd for _, _, dd in diag_derivati]
        if not controlli:
            for nm in passi:
                e_, t_ = ep.dimensioni_da_stato(derivati[nm])
                voci_dim.append({"execution_status": e_, "test_status": t_, "requirement_status": "REQUIREMENT_UNKNOWN"})
        if ctx.portabile:
            # H-6: the result of a portable record = the worst of its steps and of its checks as the logs derive them; the contradictions of state are refused
            atteso = peggiore(list(derivati.values()) + [c["derivato"] for c in controlli])
            if passi and obj.get("risultato") in STATI_PASSO and obj["risultato"] != atteso and not any("non e' verificabile" in x for x in err):
                err.append("il risultato del file (%s) non e' quello che dicono i passi eseguiti e i controlli derivati dai log (%s)" % (obj["risultato"], atteso))
            err += ["record: %s" % x for x in ep.contraddizioni_di_stato(obj)]
            agg = ep.aggrega_dimensioni(voci_dim)
            dich = (obj.get("execution_status"), obj.get("test_status"), obj.get("requirement_status"))
            if dich != agg:
                err.append("le tre dimensioni del record %s non sono quelle che i suoi controlli e i suoi log danno (%s)" % (dich, agg))
        for c in controlli:
            d = c["dimensioni"]
            if d["requirement_status"] == "REQUIREMENT_FAIL":
                requisiti.append({"id": c["id"], "tipo": "controllo", "evidenza": nome, "piattaforma": c["piattaforma"], "risk_id": d.get("risk_id"), "severity": d.get("severity"), "observations": d.get("observations"),
                                  "target_gate": d.get("target_gate") or (ids_noti[c["id"]][1][0] if ids_noti[c["id"]][1] else None), "requisiti_g02": d.get("requisiti_g02", [])})
        for dname, nm, dd in diag_derivati:
            requisiti.append({"id": dname, "tipo": "diagnostico", "evidenza": nome, "passo": nm, "piattaforma": piattaforma, "risk_id": dd.get("risk_id"), "severity": dd.get("severity"), "observations": dd.get("observations"),
                              "target_gate": dd.get("target_gate"), "requisiti_g02": dd.get("requisiti_g02", [])})
    if err:
        return None, err
    passi_info = {n: {"comando": passi[n].get("comando"), "log": passi[n].get("log")} for n in passi}
    return {"file": nome, "id": obj.get("id"), "versione": obj["versione"], "data": data, "piattaforma": piattaforma, "comando": obj["comando"], "hash_sorgente": hs,
            "risultato": obj["risultato"], "derivato": peggiore(list(derivati.values())), "limitazioni": obj["limitazioni"], "componenti": obj.get("componenti") or {},
            "piattaforma_provata": piattaforma_provata, "controlli": controlli, "passi": derivati, "passi_info": passi_info, "requisiti": requisiti, "percorso_log": obj.get("percorso_log"), "hash_log": obj.get("hash_log")}, []


def carica_evidenze(cartella, ids_noti, ctx=None):
    """Reads evidence/*.json. Returns (valid evidences, report per file). The outputs of this program (roadmap_status.json, gate_*.json) are not evidence."""
    validi, rapporto = [], {}
    if not os.path.isdir(cartella):
        return validi, rapporto
    for path in sorted(glob.glob(os.path.join(cartella, "*.json"))):
        nome = os.path.basename(path)
        if nome in USCITE_NON_EVIDENZE or (nome.startswith("gate_") and nome.endswith(".json")):
            continue
        with open(path, "rb") as fh:
            raw = fh.read()
        voce = {"sha256": hashlib.sha256(raw).hexdigest(), "valida": False, "errori": [], "gate_toccati": None}
        rapporto[nome] = voce
        try:
            obj = json.loads(raw.decode("utf-8"))
        except (ValueError, UnicodeDecodeError) as e:
            voce["errori"] = ["JSON non leggibile: %s" % e]
            continue
        if isinstance(obj, dict) and isinstance(obj.get("controlli"), list):   # best effort: which gates would this file have touched
            gt = set()
            for c in obj["controlli"]:
                if isinstance(c, dict) and c.get("id") in ids_noti:
                    gt.update(ids_noti[c["id"]][1])
            voce["gate_toccati"] = sorted(gt) or None
        ev, errori = valida_evidenza(obj, ids_noti, nome, ctx)
        voce["errori"] = errori
        if ev:
            voce["valida"] = True
            validi.append(ev)
    return validi, rapporto


def carica_evidenze_portabili(radice, ids_noti, ctx, versione, hash_corrente=None, workflow_sha=None):
    """v0.4.43.2 (phase B) · an evidence tree of schema 2 (manifest_sha256.json, index.json, provenance.json, category folders), checked OFFLINE with nothing but its own files. Returns (valid evidences, report).
    A global defect of the tree (a file that is not in the manifest, an altered file, a path that leaves the tree, an evidence of another version...) is reported under the key «(albero)» and holds back EVERY gate;
    a defect of one file is reported under its path and holds back the gates that file would have touched. Every record is then validated as schema 1 is (logs re-read) plus the three dimensions re-derived."""
    validi, rapporto = [], {}
    v = ep.verifica_albero(radice, versione)
    ctx.altra_macchina = ep.altra_macchina(v.get("host"))   # H-3: recomputed from the two host hashes of the provenance, never from a declared flag
    if ctx.diagnostici is not None and not v["errori"]:
        # v0.4.43.3 (phase B): the provenance of a real CI run (ci/ci_run.json), if the tree has it, decides the CI requirements; a record that does not hold together is a defect of the tree (exit 4), a stale one INVALIDATES them
        ctx.ci = ep.valuta_ci(radice, ctx.diagnostici, versione, hash_corrente, v.get("git_commit"), v.get("id_sessione"), v.get("hash_sorgente"), workflow_sha, v.get("host"))
        if ctx.ci["errori"]:
            rapporto[ep.FILE_CI_RUN] = {"sha256": "0" * 64, "valida": False, "errori": list(ctx.ci["errori"]), "gate_toccati": ["G00"]}
    if v["errori"]:
        rapporto["(albero)"] = {"sha256": v["manifest_sha256"] or "0" * 64, "valida": False, "errori": list(v["errori"]), "gate_toccati": None}
    for rel, errs in sorted(v["per_file"].items()):
        if rel not in v["record"]:
            rapporto[rel] = {"sha256": "0" * 64, "valida": False, "errori": list(errs), "gate_toccati": None}
    for rel in v["record"]:
        path = os.path.join(radice, *rel.split("/"))
        voce = {"sha256": "0" * 64, "valida": False, "errori": list(v["per_file"].get(rel, [])), "gate_toccati": None}
        rapporto[rel] = voce
        try:
            with open(path, "rb") as fh:
                raw = fh.read()
            voce["sha256"] = hashlib.sha256(raw).hexdigest()
            obj = json.loads(raw.decode("utf-8"))
        except (OSError, ValueError, UnicodeDecodeError) as e:
            voce["errori"].append("non leggibile: %s" % e)
            continue
        if isinstance(obj, dict) and isinstance(obj.get("controlli"), list):
            gt = set()
            for c in obj["controlli"]:
                if isinstance(c, dict) and c.get("id") in ids_noti:
                    gt.update(ids_noti[c["id"]][1])
            voce["gate_toccati"] = sorted(gt) or None
        if voce["errori"]:
            continue
        o2 = dict(obj, schema=SCHEMA_EVIDENZA)
        cl = obj.get("cartella_log")
        if isinstance(cl, str):
            o2["cartella_log"] = os.path.join(radice, *cl.split("/"))
        ev, errori = valida_evidenza(o2, ids_noti, rel, ctx)
        voce["errori"] = errori
        if ev:
            voce["valida"] = True
            ev["categoria"] = rel.split("/")[0]
            validi.append(ev)
    mancanze_attese(radice, validi, rapporto, ids_noti, ctx)
    return validi, rapporto


PASSO_DEL_CONVERTITORE = "verifica_pacchetto"


def mancanze_attese(radice, validi, rapporto, ids_noti, ctx):
    """v0.4.43.2 correction cycle 2 (H-1) · what a portable tree must have, from the DATA (record_attesi, esiti_baseline, registro_passi), added to `rapporto` as entries that carry `mancante: True` and the ids (criteria and supplementary
    checks) they hold back; `valuta` turns every such id into NOT_RUN. (1) every expected record that is not a VALID evidence in the tree: «evidenza mancante» (a record taken out of the tree, with the index and the manifest rewritten, is
    caught here); (2) the baseline's own esiti.tsv: it must be in the tree (its sha256 is then in the manifest, checked by ep.verifica_albero), and every MANDATORY step of the registry must be one of its steps: a mandatory step that the baseline
    never ran holds back the checks that require it (a step absent = NOT_RUN, never «not required»)."""
    if getattr(ctx, "record_attesi", None):
        presenti = {e["file"] for e in validi}
        for a in ctx.record_attesi:
            f = a["file"]
            if f in presenti:
                continue
            gt = sorted({g for c in a.get("criteri", []) for g in ids_noti.get(c, ({}, []))[1]}) or None
            voce = rapporto.get(f)
            if voce is None:
                voce = rapporto[f] = {"sha256": "0" * 64, "valida": False, "errori": ["evidenza mancante: l'albero non ha il record atteso %s (piattaforma %s, criteri %s): i criteri che esso serve sono NOT_RUN" % (f, a.get("piattaforma"), ", ".join(a.get("criteri", [])) or "nessuno in particolare"
                                                                                                                  )], "gate_toccati": gt}
            voce["mancante"] = True
            voce["ids"] = list(a.get("criteri", []))
    if getattr(ctx, "esiti_baseline", None) and ctx.registro_passi is not None:
        percorso = os.path.join(radice, *ctx.esiti_baseline.split("/"))
        nomi = None
        codici = {}
        try:
            with open(percorso, "rb") as fh:
                raw = fh.read()
            codici = dl.esiti_uscita(raw.decode("utf-8", errors="replace"))
            nomi = set(codici)
        except OSError:
            raw = b""
        # v0.4.43.3 correction cycle 1 (H-2): a step with an exit code other than 0 (PASS) and 2 (NOT_RUN, the documented convention) FAILED. The verifier never ignores it: it is a blocking failed step unless the DATA register it
        # as non blocking (with a reason); valuta() turns it into FAIL of every check whose registered steps include it, and a step that no registry entry claims makes the whole run «con passi falliti» (G00 never GO)
        falliti, ignorati = {}, {}
        for n, c in codici.items():
            if c in (0, 2):
                continue
            nb = next((x["motivo"] for x in getattr(ctx, "passi_non_bloccanti", []) if re.fullmatch(x["passo"], n)), None)
            (ignorati if nb is not None else falliti)[n] = c
        if falliti or ignorati:
            rapporto[ctx.esiti_baseline] = {"sha256": hashlib.sha256(raw).hexdigest(), "valida": True, "gate_toccati": None, "errori": [], "passi_falliti": falliti, "passi_non_bloccanti_falliti": ignorati}
        if nomi is None:   # the missing file is also an error of the tree (ep.verifica_albero); here every id that needs a mandatory step is held back
            nomi = set()
        assenti = {}   # regex of a mandatory step -> ids it holds back
        for v in ctx.registro_passi:
            if v.get("piattaforma", "linux") != "linux":
                continue
            ids = [i for i in ids_noti if re.fullmatch(v["id"], i)]
            for rx in v.get("obbligatori", []):
                if rx == PASSO_DEL_CONVERTITORE:
                    continue   # the package step is written by the converter (--pacchetto), never by baseline_g00.sh: it is not in esiti.tsv by design (G00-C01 is NOT_RUN without a package record)
                if not any(re.fullmatch(rx, n) for n in nomi):
                    assenti.setdefault(rx, set()).update(ids)
        if assenti:
            ids_f = sorted({i for s in assenti.values() for i in s})
            gt = sorted({g for i in ids_f for g in ids_noti.get(i, ({}, []))[1]}) or None
            rapporto[ctx.esiti_baseline] = {"sha256": hashlib.sha256(raw).hexdigest(), "valida": True, "gate_toccati": gt, "mancante": True, "ids": ids_f, "passi_falliti": falliti,
                                            "errori": [], "passi_assenti": sorted(x.replace("\\", "") for x in assenti),
                                            "nota": "passi obbligatori del registro che esiti.tsv della baseline non ha: i controlli che li esigono sono NOT_RUN"}


def requisiti_per_gate(evidenze, ids_noti, hash_corrente, versione_corrente):
    """The non-conformities (REQUIREMENT_FAIL) and the executed-but-unknown checks of the evidence that is NOT stale, by gate. A record of another hash or version never counts (it is INVALIDATED elsewhere)."""
    nc, sconosciuti = {}, {}
    for ev in evidenze:
        if hash_corrente is not None and ev["hash_sorgente"] != hash_corrente:
            continue
        if versione_corrente is not None and ev["versione"] != versione_corrente:
            continue
        for r in ev.get("requisiti", []):
            gate = r.get("target_gate")
            if gate:
                lista = nc.setdefault(gate, [])
                dove = "%s%s" % (r["evidenza"], (" [%s]" % r["passo"]) if r.get("passo") else "")
                gia = next((x for x in lista if x["id"] == r["id"]), None)
                if gia is None:   # one non-conformity per defect: the places that show it are listed
                    lista.append(dict(r, evidenze=[dove]))
                elif dove not in gia["evidenze"]:
                    gia["evidenze"].append(dove)
        for c in ev["controlli"]:
            d = c.get("dimensioni") or {}
            if d.get("execution_status") == "EXECUTED" and d.get("requirement_status") == "REQUIREMENT_UNKNOWN":
                for gate in ids_noti.get(c["id"], ({}, []))[1]:
                    sconosciuti.setdefault(gate, []).append({"id": c["id"], "evidenza": ev["file"], "piattaforma": c["piattaforma"]})
    return nc, sconosciuti


# ------------------------------------------------------------------------------------------------------------------------------ evaluation
def stato_record(ev, c, rm_controllo_piattaforme, hash_corrente, versione_corrente, componenti_correnti, approvazioni=None, richiedi_log=True):
    """The state that ONE check entry of ONE evidence file has now. Returns dict(stato, rango, soddisfatto, note).
    approvazioni: {skip id: signed approval valid for the hash being evaluated} (see carica_approvazioni); without it nothing is approved."""
    note = []
    approvazioni = approvazioni or {}
    der = c["derivato"]
    plat = c["piattaforma"]
    if der == "NOT_RUN":
        return {"stato": "NOT_RUN", "rango": "NOT_RUN", "soddisfatto": False, "note": ["non eseguito (%s)" % ev["file"]]}
    # stale evidence (ENG-006, ENG-008): the hash (and the version) must be the one being evaluated
    obsoleta = []
    if hash_corrente is not None and ev["hash_sorgente"] != hash_corrente:
        obsoleta.append("hash sorgente dell'evidenza %s diverso da quello valutato %s" % ((ev["hash_sorgente"] or "assente")[:12], hash_corrente[:12]))
        if componenti_correnti and ev["componenti"]:
            cambiati = sorted(k for k in set(ev["componenti"]) | set(componenti_correnti) if ev["componenti"].get(k) != componenti_correnti.get(k))
            if cambiati:
                obsoleta.append("componenti cambiati: " + ", ".join(cambiati))
    if versione_corrente is not None and ev["versione"] != versione_corrente:
        obsoleta.append("versione dell'evidenza %s diversa da quella valutata %s" % (ev["versione"], versione_corrente))
    if obsoleta:
        return {"stato": "INVALIDATED", "rango": "INVALIDATED", "soddisfatto": False, "note": ["evidenza obsoleta (%s): %s" % (ev["file"], "; ".join(obsoleta))]}
    if der == "FAIL":
        return {"stato": "FAIL", "rango": "FAIL", "soddisfatto": False, "note": ["fallito (%s)" % ev["file"]]}
    # F-2b: a check that needs a platform is proved for it only by a log whose own content shows that platform; a platform that is merely declared is NOT_RUN
    if richiedi_log and plat in rm_controllo_piattaforme and not (ev.get("piattaforma_provata") and plat == ev["piattaforma"]):
        return {"stato": "NOT_RUN", "rango": "NOT_RUN", "soddisfatto": False,
                "note": ["la piattaforma %s e' solo dichiarata (%s): nessun log ne mostra il contenuto (uname, ver, RID di dotnet --info): NOT_RUN per questa piattaforma" % (plat, ev["file"])]}
    # skips: motivated, classified by the REGISTRY and approved by a SIGNED approval for this very skip id and this source hash (a critical / unclassified skip can never be approved)
    bloccanti, in_attesa, approvati = [], [], []
    for s in c["saltati"]:
        if s["classificazione"] in CLASSIFICAZIONI_CHE_BLOCCANO:
            bloccanti.append("%s %s (%s)" % (s.get("id") or "?", s["nome"], s["classificazione"]))
        elif s.get("id") not in approvazioni:
            in_attesa.append("%s %s" % (s.get("id") or "?", s["nome"]))
        else:
            approvati.append(s["nome"])
    if bloccanti:
        return {"stato": "SKIP", "rango": "SKIP", "soddisfatto": False,
                "note": ["%d skip critici, da correggere o non classificati: non si approvano e non chiudono il gate (%s)" % (len(bloccanti), "; ".join(bloccanti[:3]) + ("..." if len(bloccanti) > 3 else ""))]}
    if in_attesa:
        return {"stato": "SKIP", "rango": "SKIP", "soddisfatto": False,
                "note": ["%d skip senza approvazione firmata del proprietario valida per questo hash: NOT_RUN o SKIP non approvato non e' PASS (%s)" % (len(in_attesa), "; ".join(in_attesa[:3]) + ("..." if len(in_attesa) > 3 else ""))]}
    if der == "SKIP":
        if plat in rm_controllo_piattaforme:
            return {"stato": "SKIP", "rango": "SKIP", "soddisfatto": False, "note": ["skip non ammesso sulla piattaforma obbligatoria %s: va eseguito (NOT_RUN finche' non lo e')" % plat]}
        return {"stato": "SKIP", "rango": "SKIP_OK", "soddisfatto": True, "note": ["saltato con approvazione firmata (%d)" % len(approvati)]}
    if approvati:
        note.append("%d skip approvati con firma, non critici" % len(approvati))
    return {"stato": "PASS", "rango": "PASS", "soddisfatto": True, "note": note}


def aggrega_controllo(records, piattaforme_richieste):
    """records: list of (platform, record). The state of one check: the worst over the platforms it needs; a missing required platform is NOT_RUN (PASS_LINUX_ONLY is not PASS for Windows)."""
    per = {}
    for plat, r in records:
        per.setdefault(plat, []).append(r)
    richieste = [p.lower() for p in piattaforme_richieste] or sorted(per)
    risultato, note, evidenze = {}, [], []
    for plat in richieste:
        rs = per.get(plat)
        if not rs:
            risultato[plat] = {"stato": "NOT_RUN", "rango": "NOT_RUN", "soddisfatto": False}
            note.append("%s: nessuna evidenza valida" % plat)
            continue
        peggio = min(rs, key=lambda r: RANGO[r["rango"]])
        risultato[plat] = {"stato": peggio["stato"], "rango": peggio["rango"], "soddisfatto": all(r["soddisfatto"] for r in rs)}
        for r in rs:
            note += ["%s: %s" % (plat, n) for n in r["note"]]
    if not risultato:
        return {"stato": "NOT_RUN", "rango": "NOT_RUN", "soddisfatto": False, "per_piattaforma": {}, "note": ["nessuna evidenza"]}
    peggio = min(risultato.values(), key=lambda r: RANGO[r["rango"]])
    return {"stato": peggio["stato"], "rango": peggio["rango"], "soddisfatto": all(r["soddisfatto"] for r in risultato.values()),
            "per_piattaforma": {p: r["stato"] for p, r in risultato.items()}, "note": note}


def passi_obbligatori_del_criterio(registro, cid, voci, ag):
    """v0.4.43.2 correction cycle 1 (G-11) · an official criterion is not PASS with fewer steps than the DATA require (`registro_passi`, `obbligatori`): the steps its Linux entries cite, over ALL the evidence files
    (G00-C07 lives in three: regression_checks, api_security, browser_checks), must include every mandatory step; a baseline that genuinely ran only some suites proves only what it ran. A result that is not PASS stays as it is."""
    if not registro or not voci or ag.get("stato") != "PASS" and ag.get("rango") != "SKIP_OK":
        return ag
    citati = sorted({n for plat, r in voci if plat == "linux" for n in r.get("passi_citati", [])})
    manc = dl.passi_mancanti(registro, cid, citati, "linux", tutte=True)   # v0.4.43.2 correction cycle 2 (H-1): EVERY entry of the criterion applies to the UNION of the cited steps, whichever record cites them
    if not manc:
        return ag
    ag = dict(ag)
    ag.update(stato="NOT_RUN", rango="NOT_RUN", soddisfatto=False)
    ag["per_piattaforma"] = dict(ag.get("per_piattaforma", {}), linux="NOT_RUN")
    ag["note"] = list(ag.get("note", [])) + ["linux: passi obbligatori assenti dall'evidenza (la baseline ha eseguito solo una parte delle suite dovute; il criterio non e' provato): " + "; ".join(x.replace("\\", "") for x in manc[:6]) + ("..." if len(manc) > 6 else "")]
    return ag


def valuta(rm, evidenze, rapporto_evidenze, hash_corrente, versione_corrente=None, componenti_correnti=None, approvazioni=None, richiedi_log=True, strict=False, ids_noti=None, ci=None):
    """The whole evaluation. Returns the result dict (technical state and authorisation of every gate). strict=True (--strict / --release): the rules REGOLE_NON_DISATTIVABILI are applied as true whatever the roadmap says."""
    ids = ids_della_roadmap(rm)
    pol = dict(rm.get("politica", {}).get("regole", {}))
    if strict:
        pol.update({k: True for k in REGOLE_NON_DISATTIVABILI})
    # entries of the evidence per check id
    per_controllo = {}
    for ev in evidenze:
        for c in ev["controlli"]:
            d_na = c.get("dimensioni") or {}
            if d_na.get("requirement_status") == "NOT_APPLICABLE" and c.get("derivato") == "NOT_RUN":
                continue   # v0.4.43.3 (QUA-012): a check the DATA declare not applicable on this platform (NTFS on Linux...) and that did not run there is not an entry of the check: it can never become PASS and must not hold back the platform that CAN prove it
            req = []
            for g in rm["gate"]:
                for cc in g["controlli"]:
                    if cc["id"] == c["id"]:
                        req = cc.get("piattaforme_richieste", [])
            rec = stato_record(ev, c, [x.lower() for x in req], hash_corrente, versione_corrente, componenti_correnti, approvazioni, richiedi_log)
            rec["evidenza"] = ev["file"]
            rec["passi_citati"] = [n for n in (c.get("passi") or []) if isinstance(n, str)]
            rec["requisito"] = (c.get("dimensioni") or {}).get("requirement_status")   # H-6: the requirement dimension of this entry (None when the evidence has no dimensions: schema 1)
            rec["prova_limitata"] = bool((c.get("dimensioni") or {}).get("limitazione"))   # H-3: the data (`prova_limitata`) say that this proof cannot prove the whole requirement
            per_controllo.setdefault(c["id"], []).append((c["piattaforma"], rec))
    # evidence files that are not valid: they never count, and they hold back the gates they would have touched (or all of them when that is unknown)
    non_valide = {n: v for n, v in rapporto_evidenze.items() if not v["valida"]}
    nc_per_gate, sconosciuti_per_gate = requisiti_per_gate(evidenze, ids_noti or ids, hash_corrente, versione_corrente)
    ordine = ordine_topologico(rm["gate"])
    gate = {g["id"]: g for g in rm["gate"]}
    out_gate = {}
    mancanti = {n: v for n, v in rapporto_evidenze.items() if v.get("mancante")}   # H-1 (correction cycle 2): records and mandatory steps the tree does not have (see mancanze_attese)

    def senza_prova(ag, id_):
        """The check `id_` NOT_RUN when a record it needs, or a mandatory step it requires, is missing from the tree: never «not required»."""
        quali = ["%s (%s)" % (n, "; ".join(v["errori"][:1]) if v.get("errori") else "passi obbligatori assenti da esiti.tsv: " + ", ".join(v.get("passi_assenti", [])[:6])) for n, v in sorted(mancanti.items()) if id_ in v.get("ids", [])]
        if not quali:
            return ag
        ag = dict(ag)
        ag.update(stato="NOT_RUN", rango="NOT_RUN", soddisfatto=False)
        ag["note"] = list(ag.get("note", [])) + ["evidenza mancante, il controllo non e' provato: " + " | ".join(quali)]
        return ag
    falliti = {}   # v0.4.43.3 correction cycle 1 (H-2): the steps of the baseline's esiti.tsv with an exit code other than 0 / 2 that the data do not register as non blocking
    for v in rapporto_evidenze.values():
        falliti.update(v.get("passi_falliti") or {})
    registro_p = rm.get("registro_passi")

    def con_passi_falliti(ag, id_):
        """The check `id_` FAIL when a step the registry allows for it failed in the baseline (an exit code other than 0 and 2), whatever the evidence records say."""
        nomi = dl.passi_che_provano(registro_p, id_, sorted(falliti))
        if not nomi or ag.get("stato") == "FAIL":
            return ag
        ag = dict(ag)
        ag.update(stato="FAIL", rango="FAIL", soddisfatto=False)
        ag["per_piattaforma"] = dict(ag.get("per_piattaforma", {}), linux="FAIL")
        ag["note"] = list(ag.get("note", [])) + ["passo della baseline fallito (uscita diversa da 0 e da 2 in esiti.tsv): " + "; ".join("%s uscita %s" % (n, falliti[n]) for n in nomi[:4])]
        return ag
    senza_reclamo = sorted(n for n in falliti if not dl.passo_reclamato(registro_p, n))   # default-deny: a failed step that no registry entry claims
    for gid in ordine:
        g = gate[gid]
        controlli = {}
        for c in g["controlli"]:
            ag = aggrega_controllo(per_controllo.get(c["id"], []), c.get("piattaforme_richieste", []))
            ag = passi_obbligatori_del_criterio(rm.get("registro_passi"), c["id"], per_controllo.get(c["id"], []), ag)
            ag = senza_prova(ag, c["id"])
            ag = con_passi_falliti(ag, c["id"])
            ag["testo"] = c["testo"]
            ag["piattaforme_richieste"] = c.get("piattaforme_richieste", [])
            controlli[c["id"]] = ag
        regress = {}
        for r in rm.get("regressioni", []):
            if gid in r["gate"]:
                ag = con_passi_falliti(senza_prova(aggrega_controllo(per_controllo.get(r["id"], []), []), r["id"]), r["id"])
                ag["testo"] = r["flusso"]
                regress[r["id"]] = ag
        suppl = {}
        for s in rm.get("supplementari", []):
            if s["gate"] == gid:
                ag = con_passi_falliti(senza_prova(aggrega_controllo(per_controllo.get(s["id"], []), []), s["id"]), s["id"])
                # H-6 (correction cycle 2): `soddisfatto` of a supplementary check is the test AND the requirement: a REQUIREMENT_FAIL is never «soddisfatto» (the defect belongs to its target gate, which is where it is routed:
                # it does not hold back G00 for being «not run»); H-3: an EXECUTED check whose requirement stays REQUIREMENT_UNKNOWN (a static proof of a flow never run on GitHub, «another machine» proved on the same one)
                # is NOT satisfied and holds the GO back exactly as a NOT_RUN mandatory check does (owner decision, DA CONFERMARE DAL PROPRIETARIO)
                reqs = {r.get("requisito") for _p, r in per_controllo.get(s["id"], [])} - {None}
                if "REQUIREMENT_UNKNOWN" in reqs and not any(r.get("prova_limitata") and r.get("requisito") == "REQUIREMENT_UNKNOWN" for _p, r in per_controllo.get(s["id"], [])):
                    reqs.discard("REQUIREMENT_UNKNOWN")   # an UNKNOWN that the data do not declare as a limited proof (a diagnostic with no marker or measure) keeps its earlier treatment: reported as «sconosciuti_eseguiti», not blocking
                vc = ((ci or {}).get("per_id") or {}).get(s["id"])
                if vc is not None and ag["stato"] == "PASS" and "REQUIREMENT_UNKNOWN" in reqs:
                    # v0.4.43.3 (phase B): a CI requirement the test (a static check of the workflow) cannot prove alone: the conformity is DERIVED from the provenance of a real CI run (ci/ci_run.json); never declared
                    if vc["stato"] == "PASS":
                        ag = dict(ag, requisito="REQUIREMENT_PASS", note=list(ag.get("note", [])) + ["requisito coerente con la provenienza CI dell'albero (log, hash e record dei job concordano; l'autenticita' si verifica sulla corsa su GitHub, non qui): " + vc["motivo"]])
                        reqs.discard("REQUIREMENT_UNKNOWN")
                    elif vc["stato"] == "FAIL":
                        ag = dict(ag, soddisfatto=False, requisito="REQUIREMENT_FAIL", note=list(ag.get("note", [])) + ["requisito non soddisfatto secondo la provenienza CI: " + vc["motivo"]])
                        reqs = {"REQUIREMENT_FAIL"}
                        nc_per_gate.setdefault("G00", []).append({"id": s["id"], "tipo": "controllo", "evidenza": ep.FILE_CI_RUN, "piattaforma": "ci", "risk_id": "RR-18", "severity": "MEDIUM", "target_gate": "G00",
                                                                   "observations": {"provenienza_ci": vc["motivo"]}, "requisiti_g02": [], "evidenze": [ep.FILE_CI_RUN]})
                    elif vc["stato"] == "INVALIDATED":
                        ag = dict(ag, stato="INVALIDATED", rango="INVALIDATED", soddisfatto=False, note=list(ag.get("note", [])) + ["provenienza CI obsoleta (INVALIDATED): " + vc["motivo"]])
                        reqs = set()
                    else:   # NOT_RUN: no record, a missing or cancelled job, no proof line: stays REQUIREMENT_UNKNOWN and blocks the GO like a check that did not run
                        ag = dict(ag, note=list(ag.get("note", [])) + ["provenienza CI: " + vc["motivo"]])
                if ci and ci.get("presente") and s["id"] in (ci.get("ids_altra_macchina") or []) and ci.get("indipendente_ok") and ag["stato"] == "PASS" and reqs == {"REQUIREMENT_UNKNOWN"}:
                    # v0.4.43.3 (phase B): «another machine» DERIVED from the provenance of the independent job (a fresh runner, a host hash different from the baseline's and the collector's, the verified manifest unchanged)
                    ag = dict(ag, requisito="REQUIREMENT_PASS", note=list(ag.get("note", [])) + ["altra macchina coerente con la provenienza CI (log del job indipendente con la propria impronta, diversa da quella della baseline; l'autenticita' si verifica su GitHub): " + ci.get("indipendente_motivo", "")])
                    reqs = set()
                if ci and ci.get("presente") and s["id"] in (ci.get("ids_altra_macchina") or []) and not ci.get("indipendente_ok") and ag["stato"] == "PASS" and "REQUIREMENT_FAIL" not in reqs:
                    # a CI tree proves «another machine» only with the independent job (a fresh runner that downloaded the two zips and verified them)
                    ag = dict(ag, soddisfatto=False, requisito="REQUIREMENT_UNKNOWN", note=list(ag.get("note", [])) + ["altra macchina non provata dalla provenienza CI: " + ci.get("indipendente_motivo", "")])
                    reqs = {"REQUIREMENT_UNKNOWN"}
                if ag["stato"] == "PASS" and "REQUIREMENT_FAIL" in reqs and ag.get("requisito") != "REQUIREMENT_FAIL":
                    ag = dict(ag, soddisfatto=False, requisito="REQUIREMENT_FAIL", note=list(ag.get("note", [])) + ["requisito non soddisfatto (REQUIREMENT_FAIL): la prova e' riuscita ma documenta un difetto; e' un difetto del gate competente, non di questa prova"])
                elif ag["stato"] == "PASS" and "REQUIREMENT_UNKNOWN" in reqs:
                    ag = dict(ag, soddisfatto=False, requisito="REQUIREMENT_UNKNOWN", note=list(ag.get("note", [])) + ["requisito non provato (REQUIREMENT_UNKNOWN): eseguito e superato ma la prova non basta per il requisito (vedi la limitazione nell'evidenza); blocca il GO come un controllo non eseguito (decisione DA CONFERMARE DAL PROPRIETARIO)"])
                ag["testo"] = s["testo"]
                ag["bloccante_se_fail"] = s.get("bloccante_se_fail", True)
                suppl[s["id"]] = ag
        obbligatori = dict(controlli)
        if pol.get("regressioni_end_to_end_obbligatorie_per_i_gate_indicati", True):
            obbligatori.update(regress)
        motivi = []
        rangi = [v["rango"] for v in obbligatori.values()]
        tecnico = "PASS"
        if any(not v["soddisfatto"] for v in obbligatori.values()):
            tecnico = {"FAIL": "FAIL", "INVALIDATED": "INVALIDATED", "NOT_RUN": "NOT_RUN", "SKIP": "SKIP"}[min((r for r in rangi if r not in ("PASS", "SKIP_OK")), key=lambda r: RANGO[r], default="NOT_RUN")]
        for cid, v in obbligatori.items():
            if not v["soddisfatto"]:
                motivi.append("%s: %s%s" % (cid, v["stato"], (" - " + "; ".join(v["note"][:2])) if v["note"] else ""))
        for sid, v in suppl.items():
            if v["bloccante_se_fail"] and pol.get("supplementari_fail_bloccano", True) and v["stato"] in ("FAIL", "INVALIDATED"):
                motivi.append("%s (supplementare): %s" % (sid, v["stato"]))
                if v["stato"] == "FAIL":
                    tecnico = "FAIL"
                elif tecnico in ("PASS", "SKIP"):
                    tecnico = "INVALIDATED"
        if pol.get("supplementari_non_eseguiti_bloccano_go", False):
            # F-3: the «Check obbligatori» of the specification (ENG, DET, MAT, DB, REG) block the GO when they are NOT_RUN (or SKIP not satisfied) as they do when they FAIL; one that is NOT_RUN for a
            # missing platform keeps the gate NO-GO as well. The technical result of a gate whose official checks passed but whose mandatory checks did not run is NOT_RUN, never PASS.
            non_eseguiti = [sid for sid, v in suppl.items() if not v["soddisfatto"] and v["stato"] not in ("FAIL", "INVALIDATED") and v.get("requisito") != "REQUIREMENT_FAIL"]
            for sid in non_eseguiti:
                motivi.append("%s (supplementare obbligatorio): %s" % (sid, suppl[sid]["stato"] if not suppl[sid].get("requisito") else "%s con %s (eseguito, requisito non provato)" % (suppl[sid]["stato"], suppl[sid]["requisito"])))
            if non_eseguiti and tecnico in ("PASS", "SKIP"):
                tecnico = "NOT_RUN"
        if senza_reclamo and gid == "G00":
            motivi.append("PASSI-FALLITI: FAIL - corsa con passi falliti che nessun controllo del registro reclama: %s (uscita diversa da 0 e da 2 in esiti.tsv)" % "; ".join("%s uscita %s" % (n, falliti[n]) for n in senza_reclamo[:6]))
            tecnico = "FAIL"
        for n, v in sorted(non_valide.items()):
            if v["gate_toccati"] is None or gid in v["gate_toccati"]:
                motivi.append("evidenza non valida: %s (%s)" % (n, v["errori"][0] if v["errori"] else "?"))
        # phase C: a requirement that is NOT met (REQUIREMENT_FAIL) is a defect of the COMPETENT gate (its target_gate), even when every test passed; the test result is not touched, the gate's technical result is
        nc_g = nc_per_gate.get(gid, [])
        for r in nc_g:
            motivi.append("requisito non soddisfatto %s (%s, gravita' %s, rischio %s): %s" % (r["id"], r["evidenza"], r.get("severity"), r.get("risk_id"), str(r.get("observations"))[:160]))
        if nc_g and tecnico in ("PASS", "SKIP", "NOT_RUN", "INVALIDATED"):
            tecnico = "FAIL"
        out_gate[gid] = {"id": gid, "titolo": g["titolo"], "dipendenze": list(g.get("dipendenze", [])), "criterio": g.get("criterio", ""), "esito_tecnico": tecnico,
                         "controlli": controlli, "regressioni": regress, "supplementari": suppl, "motivi": motivi,
                         "requisiti": {"non_conformi": nc_g, "sconosciuti_eseguiti": [x for x in sconosciuti_per_gate.get(gid, []) if ((ci or {}).get("per_id") or {}).get(x["id"], {}).get("stato") != "PASS"]},
                         "supplementari_riepilogo": riepilogo_stati(suppl), "con_skip_approvati": any((v["stato"] == "SKIP" and v["soddisfatto"]) or any("skip approvati" in n or "con approvazione" in n for n in v["note"]) for v in obbligatori.values())}
    # dependencies: FAIL blocks every successor; a predecessor that is not PASS holds the gate back; independent branches are untouched (ENG-004, ENG-005, ENG-007)
    for gid in ordine:
        o = out_gate[gid]
        cattivi = [d for d in o["dipendenze"] if out_gate[d]["stato"] != "PASS"]
        radici = []
        for d in cattivi:
            radici += out_gate[d]["bloccato_da"] if out_gate[d]["stato"] == "BLOCKED" else [d]
        o["bloccato_da"] = sorted(set(radici))
        if o["esito_tecnico"] == "FAIL":
            o["stato"] = "FAIL"
        elif cattivi:
            o["stato"] = "BLOCKED"
        else:
            o["stato"] = o["esito_tecnico"]
        for d in cattivi:
            o["motivi"].append("predecessore %s non chiuso (%s)" % (d, out_gate[d]["stato"]))
        # engineering authorisation (ENG-011): GO only when every requirement holds
        o["autorizzazione"] = "GO" if (o["stato"] == "PASS" and not o["motivi"] and all(out_gate[d]["autorizzazione"] == "GO" for d in o["dipendenze"])) else "NO-GO"
        if o["autorizzazione"] == "NO-GO" and not o["motivi"]:
            o["motivi"].append("requisiti non soddisfatti (stato %s)" % o["stato"])
    return out_gate


def riepilogo_stati(suppl):
    r = {}
    for v in suppl.values():
        r[v["stato"]] = r.get(v["stato"], 0) + 1
    return r


# ------------------------------------------------------------------------------------------------------------------------------ hashes
def hash_da_albero(albero, rifiuta_bytecode=False):
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import manifest_sorgente as ms
    from verifica_pacchetto import hash_valutazione, bytecode_nell_albero   # v0.4.43.2: the ONE definition of the source hash
    if rifiuta_bytecode:   # v0.4.43.2 correction (G-10): the hash leaves bytecode out and Python runs an unchecked .pyc without looking at its source: such a tree is not evaluated
        bc = bytecode_nell_albero(albero)
        if bc:
            raise ValueError("l'albero contiene bytecode Python (%d: %s%s): non e' coperto dall'hash sorgente e verrebbe eseguito senza guardare il sorgente; toglierlo (find . -name __pycache__ -prune -exec rm -r {} +) e lanciare Python con -B" % (len(bc), ", ".join(bc[:3]), "..." if len(bc) > 3 else ""))
    return hash_valutazione(ms.scan(albero, skip_rel=(ms.manifest_corrente(albero),), skip_prefix=ms.GENERATI), ms.manifest_corrente(albero))


def _voci_pacchetto(zip_path, versione):
    """(manifest entries {path: sha256}, folder prefix inside the zip, full package hash). The package is verified first (CRC, manifest, SHA-256)."""
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import zipfile
    import verifica_pacchetto as vp
    ok, linee, h = vp.verify(zip_path, versione)
    if not ok:
        raise ValueError("pacchetto non verificato: " + " | ".join(linee[-3:]))
    usato = [l.split("manifest usato: ", 1)[1] for l in linee if l.startswith("manifest usato: ")][0]
    prefisso = usato[: len(usato) - len(os.path.basename(usato))]
    with zipfile.ZipFile(zip_path) as z:
        voci = {}
        for riga in z.read(usato).decode("utf-8").split("\n"):
            m = vp.LINE.match(riga.rstrip("\r"))
            if m:
                voci[m.group(2)] = m.group(1)
    return voci, prefisso, h


def hash_da_pacchetto(zip_path, versione):
    """The evaluation hash of a source package: the package is verified first (CRC, manifest, SHA-256), then the hash of the manifest lines that count (manifest_sorgente.conteggiato: no generated evidence,
    no *.sqlite files) is computed: the same rule scan() applies to a folder, so the hash of a package and the hash of the tree it was made from agree. Returns (evaluation hash, full package hash)."""
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import manifest_sorgente as ms
    import verifica_pacchetto as vp
    voci, _prefisso, h = _voci_pacchetto(zip_path, versione)   # v0.4.43.2: verify() already returns the unified hash; «h» is it
    return vp.hash_valutazione(voci), vp.source_hash(voci)


def file_da_pacchetto(zip_path, versione, rel):
    """Correction 2 (G-1): the bytes of «rel» (for instance tools/roadmap/roadmap.json) INSIDE a verified package, checked against the sha256 of the package manifest. ValueError with a sentence if it is not there."""
    import zipfile
    voci, prefisso, _h = _voci_pacchetto(zip_path, versione)
    if rel not in voci:
        raise ValueError("%s non e' nel manifesto del pacchetto" % rel)
    with zipfile.ZipFile(zip_path) as z:
        raw = z.read(prefisso + rel)
    if hashlib.sha256(raw).hexdigest() != voci[rel]:
        raise ValueError("%s nel pacchetto non corrisponde al suo sha256 del manifesto" % rel)
    return raw


FILE_WORKFLOW = ".github/workflows/build-net10.yml"


def workflow_sha_valutato(pacchetto, versione, albero):
    """v0.4.43.3 (phase B) · sha256 of the workflow file as it is in the EVALUATED tree or package (what the CI provenance must name), or None when it cannot be read: then the provenance does not prove the tree."""
    try:
        if pacchetto:
            return hashlib.sha256(file_da_pacchetto(pacchetto, versione, FILE_WORKFLOW)).hexdigest()
        with open(os.path.join(albero, *FILE_WORKFLOW.split("/")), "rb") as fh:
            return hashlib.sha256(fh.read()).hexdigest()
    except (OSError, ValueError):
        return None


def versione_della_radice(radice):
    p = os.path.join(radice, "src", "SwissFm.Collector", "SwissFm.Collector.csproj")
    try:
        m = re.search(r"<VersionPrefix>([0-9.]+)</VersionPrefix>", open(p, encoding="utf-8").read())
        return m.group(1) if m else None
    except OSError:
        return None


# ------------------------------------------------------------------------------------------------------------------------------ outputs
def analisi_stato(rm, out_gate, rapporto, evidenze, dati, stato_prec, richiesti, portabile_ok, versione, hash_corrente):
    """The v0.4.43.2 analyses of the status (phases M and N), all computed from the evaluation and from DATA files: the original criteria, the dependencies, regressions against a previous status, non-conforming
    requirements, stale evidence, premature activities, blocking risks, independent branches, the decision for the next phase, the six distinct facts, the supplementary G02 requirements."""
    criteri = ar.stati_criteri(rm, out_gate)
    nc_tot = [r for g in out_gate.values() for r in g["requisiti"]["non_conformi"]]
    requisiti_ora = {}
    for ev in evidenze:
        for c in ev["controlli"]:
            d = c.get("dimensioni") or {}
            if d.get("requirement_status"):
                requisiti_ora[c["id"]] = d["requirement_status"]
        for r in ev.get("requisiti", []):
            requisiti_ora[r["id"]] = "REQUIREMENT_FAIL"
    rami = ar.rami_sviluppabili(out_gate)
    obsolete = []
    for gid, g in out_gate.items():
        for sezione in ("controlli", "regressioni", "supplementari"):
            for cid, v in g[sezione].items():
                if v["stato"] == "INVALIDATED":
                    obsolete.append({"id": cid, "gate": gid, "note": v["note"][:2]})
    return {
        "criteri_originali": {"numero": len(criteri), "riepilogo": ar.riepilogo_criteri(criteri), "elenco": criteri},
        "dipendenze": ar.dipendenze_gate(out_gate),
        "regressioni_rilevate": ar.regressioni_rilevate(out_gate, requisiti_ora, stato_prec),
        "requisiti_non_conformi": nc_tot,
        "evidenze_obsolete": obsolete,
        "attivita_premature": ar.attivita_premature((dati.get("premature") or {}).get("attivita", []), out_gate),
        "rischi_bloccanti": ar.rischi_bloccanti((dati.get("rischi") or {}).get("rischi", []), richiesti),
        "rami_indipendenti_sviluppabili": rami,
        "decisione_fase_successiva": ar.decisione_fase_successiva(rm, out_gate, richiesti, rami),
        "sei_fatti": {gid: ar.sei_fatti(gid, out_gate, True, rapporto, portabile_ok) for gid in richiesti},
        "requisiti_g02": ar.requisiti_g02(dati.get("g02"), nc_tot, None),
        "requisiti_stato": requisiti_ora,
    }


def costruisci_stato(rm, rm_path, out_gate, rapporto, hash_corrente, hash_fonte, versione, adesso, approvazioni=None, fonti=None, extra=None):
    gate_ids = [g["id"] for g in rm["gate"]]
    return dict({
        "schema": SCHEMA_STATO,
        "verificatore": {"nome": NOME, "versione": VERSIONE_VERIFICATORE,
                         "nota": "Scritto da zero dal testo della roadmap: il verifica_roadmap.py annunciato nel pacchetto della roadmap e il suo evidence.json non sono mai stati forniti."},
        "generato": adesso.astimezone(dt.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "versione_valutata": versione,
        "hash_sorgente_valutato": hash_corrente,
        "hash_sorgente_fonte": hash_fonte,
        "modo": "strict" if (fonti or {}).get("strict") else "normale",
        "roadmap": {"file": rm_path, "titolo": rm.get("titolo"), "gate": len(gate_ids), "origine": rm.get("origine"), "sha256": (fonti or {}).get("rm_sha256"),
                    "dentro_l_albero_valutato": bool((fonti or {}).get("rm_nell_albero"))},
        "registro_skip": {"file": (fonti or {}).get("skip_etichetta"), "sha256": (fonti or {}).get("skip_sha256"), "dentro_l_albero_valutato": bool((fonti or {}).get("skip_nell_albero"))},
        "regole_non_disattivabili": list(REGOLE_NON_DISATTIVABILI) if (fonti or {}).get("strict") else [],
        "esito_tecnico": {g: out_gate[g]["esito_tecnico"] for g in gate_ids},
        "stato": {g: out_gate[g]["stato"] for g in gate_ids},
        "autorizzazione": {g: out_gate[g]["autorizzazione"] for g in gate_ids},
        "rilascio_autorizzato": all(out_gate[g]["autorizzazione"] == "GO" for g in gate_ids),
        "approvazioni": {"chiave_disponibile": bool((approvazioni or {}).get("chiave")), "valide": sorted((approvazioni or {}).get("valide", {})), "rifiutate": (approvazioni or {}).get("rifiutate", []),
                         "nota": (approvazioni or {}).get("nota", ""), "limite": LIMITE_APPROVAZIONI},
        "limite_delle_evidenze": LIMITE_EVIDENZE,
        "evidenze": rapporto,
        "gate": {g: {k: v for k, v in out_gate[g].items()} for g in gate_ids},
    }, **(extra or {}))


LIMITE_EVIDENZE = ("Il verificatore dimostra che le evidenze sono COERENTI con i log a cui puntano (conteggi, righe di esito, codici di uscita, piattaforma, skip, sha256 dei file). NON dimostra che i log siano autentici: "
                   "chi puo' scrivere un'evidenza puo' in linea di principio scrivere anche un log che le corrisponde. L'autorita' e' la corsa della CI (log prodotti su una macchina che chi sviluppa non controlla): "
                   "questo non e' un sigillo antimanomissione. In particolare NON rileva una cartella di log scritta a mano per intero e coerente in ogni sua parte (righe, sha256, identificativo della corsa, hash): "
                   "cio' che lega l'evidenza alla corsa e ai sorgenti e' scritto nei log stessi e la corsa vera resta quella della CI.")
LIMITE_APPROVAZIONI = ("Un'approvazione e' valida solo con una firma HMAC-SHA256 calcolata con la chiave del proprietario (letta dal file indicato in %s, mai nel repository). Questo distingue SOLO chi possiede "
                       "la chiave: non prova chi sia quella persona ne' che la decisione sia saggia." % ENV_CHIAVE)


def scrivi_json(path, obj):
    """Writes the JSON and returns the sha256 of the bytes written."""
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    raw = (json.dumps(obj, ensure_ascii=False, indent=1) + "\n").encode("utf-8")
    with open(path, "wb") as f:
        f.write(raw)
    return hashlib.sha256(raw).hexdigest()


def costruisci_gate(stato, gid):
    g = stato["gate"][gid]
    return {"schema": SCHEMA_GATE, "gate": gid, "titolo": g["titolo"], "generato": stato["generato"], "versione_valutata": stato["versione_valutata"],
            "hash_sorgente_valutato": stato["hash_sorgente_valutato"], "esito_tecnico": g["esito_tecnico"], "stato": g["stato"], "autorizzazione": g["autorizzazione"],
            "motivi": g["motivi"], "bloccato_da": g["bloccato_da"], "controlli": {k: {"stato": v["stato"], "soddisfatto": v["soddisfatto"], "per_piattaforma": v["per_piattaforma"], "note": v["note"]} for k, v in g["controlli"].items()},
            "supplementari_riepilogo": g["supplementari_riepilogo"], "con_skip_approvati": g["con_skip_approvati"],
            "evidenze": {n: {"sha256": v["sha256"], "valida": v["valida"]} for n, v in stato["evidenze"].items()},
            "verificatore": stato["verificatore"]["nome"] + " " + stato["verificatore"]["versione"],
            "modo": stato["modo"], "roadmap": stato["roadmap"], "registro_skip": stato["registro_skip"],
            "nota": "Autorizzazione ingegneristica calcolata dalle evidenze; NON e' l'approvazione formale del proprietario."}


def righe_fonti(stato):
    """Correction 2 (G-1): the roadmap and the skip registry that were used, with their path and sha256 (so that a GO can never hide which policy produced it)."""
    r, k = stato["roadmap"], stato["registro_skip"]
    frase = ("Roadmap usata: `%s` (sha256 `%s`, %s). Registro degli skip usato: `%s` (sha256 `%s`, %s)."
             % (r["file"], r["sha256"], "dentro l'albero valutato" if r["dentro_l_albero_valutato"] else "FUORI dall'albero valutato",
                k["file"], k["sha256"], "dentro l'albero valutato" if k["dentro_l_albero_valutato"] else "FUORI dall'albero valutato"))
    if stato["modo"] == "strict":
        frase += " In --strict / --release la roadmap e il registro sono quelli dell'albero (o del pacchetto) valutato e le regole %s non si disattivano." % ", ".join(stato["regole_non_disattivabili"])
    else:
        frase += " Modo normale: questo risultato NON autorizza un rilascio (solo --strict / --release usa la roadmap e il registro dell'albero e rende le regole non disattivabili)."
    return frase


def scrivi_markdown(stato):
    L = ["# Stato della roadmap", "",
         "**Generato** da `tools/verifica_roadmap.py` (non si scrive a mano). Versione valutata: **%s**. Hash sorgente valutato: `%s` (fonte: %s). Generato il %s."
         % (stato["versione_valutata"] or "non indicata", stato["hash_sorgente_valutato"], stato["hash_sorgente_fonte"], stato["generato"]), "",
         "Il verificatore e' **nuovo**: il `verifica_roadmap.py` annunciato nel pacchetto della roadmap non e' mai stato fornito. Dimostra la coerenza strutturale e applica la politica dei gate; "
         "non esegue i controlli applicativi. L'**esito tecnico** (cosa dicono le prove eseguite) e l'**autorizzazione** (GO / NO-GO) sono due risultati distinti; l'autorizzazione non e' l'approvazione formale del proprietario.", "",
         "Rilascio autorizzato: **%s**." % ("SI" if stato["rilascio_autorizzato"] else "NO"), "",
         "Modo: **%s**. %s" % (stato["modo"], righe_fonti(stato)), "",
         "**Limite delle evidenze.** " + stato["limite_delle_evidenze"], "",
         "**Approvazioni del proprietario.** %s Valide: %s. Rifiutate: %s. %s" % (stato["approvazioni"]["nota"] + ".", ", ".join(stato["approvazioni"]["valide"]) or "nessuna",
                                                                                   "; ".join("%s (%s)" % (r["id"], r["motivo"]) for r in stato["approvazioni"]["rifiutate"]) or "nessuna", stato["approvazioni"]["limite"]), "",
         "| Gate | Titolo | Dipendenze | Esito tecnico | Stato | Autorizzazione | Bloccato da |", "|---|---|---|---|---|---|---|"]
    for gid, g in stato["gate"].items():
        L.append("| %s | %s | %s | %s | %s | **%s** | %s |" % (gid, g["titolo"], ", ".join(g["dipendenze"]) or "-", g["esito_tecnico"], g["stato"], g["autorizzazione"], ", ".join(g["bloccato_da"]) or "-"))
    if "criteri_originali" in stato:
        ci = stato["criteri_originali"]
        L += ["", "## Analisi (v0.4.43.2)", "", "Criteri originali della roadmap: **%d** (%s). Evidenze in formato %s." % (ci["numero"], ", ".join("%s %d" % kv for kv in ci["riepilogo"].items()), "portabile (schema 2)" if stato.get("evidenze_portabili") else "piatto (schema 1)"), ""]
        L += ["| Gate | Dipendenze soddisfatte | Dipendenze mancanti |", "|---|---|---|"]
        for gid, d in stato["dipendenze"].items():
            L.append("| %s | %s | %s |" % (gid, ", ".join(d["soddisfatte"]) or "-", ", ".join("%s (%s)" % (m["gate"], m["stato"]) for m in d["mancanti"]) or "-"))
        L += ["", "Regressioni: %s." % (stato["regressioni_rilevate"]["confronto"] if not stato["regressioni_rilevate"]["elenco"] else "; ".join("%s %s->%s" % (r["id"], r["prima"], r["ora"]) for r in stato["regressioni_rilevate"]["elenco"])), ""]
        L += ["Requisiti non conformi (REQUIREMENT_FAIL, **dimensione distinta** dall'esito dei test): %d." % len(stato["requisiti_non_conformi"]), ""]
        for r in stato["requisiti_non_conformi"]:
            L.append("- `%s` rischio %s gravita' %s -> gate competente %s (%s)" % (r["id"], r.get("risk_id"), r.get("severity"), r.get("target_gate"), "; ".join(r.get("evidenze", [])[:2])))
        L += ["", "Evidenze obsolete: %s." % (", ".join("%s (%s)" % (o["id"], o["gate"]) for o in stato["evidenze_obsolete"]) or "nessuna"),
              "Rischi aperti che bloccano i gate richiesti: %s." % (", ".join("%s (%s)" % (r["id"], ", ".join(r["blocca"])) for r in stato["rischi_bloccanti"]) or "nessuno"),
              "Attivita' premature registrate: %s." % (", ".join("%s (%s, %s)" % (a["id"], a["gate"], a["versione"]) for a in stato["attivita_premature"]) or "nessuna"),
              "Rami indipendenti sviluppabili ora: %s." % (", ".join(stato["rami_indipendenti_sviluppabili"]) or "nessuno"), ""]
        for d in stato["decisione_fase_successiva"]:
            L.append("Decisione %s: %s" % (d["gate"], d["decisione"]))
            if d.get("stato_esplicito"):
                L.append("Stato esplicito: %s" % d["stato_esplicito"])
        L += ["", "### Sei fatti distinti", "", "| Gate | Struttura valida | Evidenze formalmente valide | Evidenze disponibili | Requisiti conformi | Gate approvato | Avanzamento autorizzato |", "|---|---|---|---|---|---|---|"]
        for gid, f in stato["sei_fatti"].items():
            L.append("| %s | %s | %s | %s/%s | %s | %s | %s |" % (gid, f["struttura_roadmap_valida"]["valore"], f["evidenze_formalmente_valide"]["valore"], f["evidenze_effettivamente_disponibili"]["disponibili"],
                                                               f["evidenze_effettivamente_disponibili"]["richieste"], f["requisiti_conformi"]["valore"], f["gate_approvato"]["valore"], f["autorizzazione_avanzamento"]["valore"]))
        L += ["", "Requisiti G02-P01..P15: " + ", ".join("%s=%s" % (r["id"], r["stato"]) for r in stato["requisiti_g02"]) + "."]
    L += ["", "## Evidenze lette", ""]
    if stato["evidenze"]:
        L += ["| File | Valida | SHA-256 | Errori |", "|---|---|---|---|"]
        for n, v in stato["evidenze"].items():
            L.append("| %s | %s | `%s` | %s |" % (n, "si" if v["valida"] else "**NO**", v["sha256"][:16], "; ".join(v["errori"][:2]).replace("|", "/") or "-"))
    else:
        L.append("Nessun file di evidenza trovato: ogni controllo e' NOT_RUN.")
    for gid, g in stato["gate"].items():
        L += ["", "## %s - %s" % (gid, g["titolo"]), "", "Criterio: %s" % (g["criterio"] or "-"), "", "| Controllo | Stato | Piattaforme | Note |", "|---|---|---|---|"]
        for cid, c in g["controlli"].items():
            pp = ", ".join("%s=%s" % (k, v) for k, v in c["per_piattaforma"].items()) or "-"
            L.append("| `%s` %s | %s | %s | %s |" % (cid, c["testo"].replace("|", "/"), c["stato"], pp, "; ".join(c["note"][:3]).replace("|", "/") or "-"))
        if g["regressioni"]:
            L.append("")
            L.append("Regressioni end-to-end del gate: " + ", ".join("%s=%s" % (k, v["stato"]) for k, v in g["regressioni"].items()))
        if g["supplementari"]:
            L.append("")
            L.append("Controlli supplementari (non sostituiscono i criteri ufficiali): " + ", ".join("%s %d" % (k, n) for k, n in sorted(g["supplementari_riepilogo"].items())))
        if g["motivi"]:
            L += ["", "Motivi del NO-GO:"] + ["- " + m for m in g["motivi"]]
    L.append("")
    return "\n".join(L)


def scrivi_decisione(stato, gid, sha_stato=None):
    """docs/GATE_<id>_DECISION.md: GENERATED by this program from the evaluation (never written by hand). The section of the owner's signature is EMPTY: the formal decision is the owner's, not the program's."""
    g = stato["gate"][gid]
    L = ["# Decisione del gate %s - %s" % (gid, g["titolo"]), "",
         "**Documento GENERATO** da `tools/verifica_roadmap.py` dalla valutazione sotto indicata; non si scrive a mano. Generato il %s." % stato["generato"], "",
         "- Versione valutata: **%s**" % (stato["versione_valutata"] or "non indicata"),
         "- Hash sorgente valutato: `%s` (fonte: %s)" % (stato["hash_sorgente_valutato"], stato["hash_sorgente_fonte"]),
         "- Modo: **%s**" % stato["modo"],
         "- Roadmap usata: `%s` (sha256 `%s`, %s)" % (stato["roadmap"]["file"], stato["roadmap"]["sha256"], "dentro l'albero valutato" if stato["roadmap"]["dentro_l_albero_valutato"] else "FUORI dall'albero valutato"),
         "- Registro degli skip usato: `%s` (sha256 `%s`, %s)" % (stato["registro_skip"]["file"], stato["registro_skip"]["sha256"], "dentro l'albero valutato" if stato["registro_skip"]["dentro_l_albero_valutato"] else "FUORI dall'albero valutato"),
         "- sha256 del `roadmap_status.json` della STESSA corsa: `%s`" % (sha_stato or "non scritto"),
         "- Esito tecnico: **%s**" % g["esito_tecnico"], "- Stato del gate: **%s**" % g["stato"],
         "- Autorizzazione ingegneristica (calcolata): **%s**" % g["autorizzazione"], "",
         "L'autorizzazione e' un calcolo sulle evidenze, **non** l'approvazione formale del proprietario." + ("" if stato["modo"] == "strict" else " Calcolato in modo NORMALE: non autorizza un rilascio."), "",
         "## Limite di questa valutazione", "", stato["limite_delle_evidenze"], "", "## Criteri ufficiali", "", "| Criterio | Stato | Piattaforme | Note |", "|---|---|---|---|"]
    for cid, c in g["controlli"].items():
        pp = ", ".join("%s=%s" % (k, v) for k, v in c["per_piattaforma"].items()) or "-"
        L.append("| `%s` %s | %s | %s | %s |" % (cid, c["testo"].replace("|", "/"), c["stato"], pp, "; ".join(c["note"][:3]).replace("|", "/") or "-"))
    L += ["", "## Controlli obbligatori supplementari (ENG, DET, MAT, DB, REG)", "",
          "Riepilogo: " + (", ".join("%s %d" % (k, n) for k, n in sorted(g["supplementari_riepilogo"].items())) or "nessuno"), ""]
    nr = [sid for sid, v in g["supplementari"].items() if v["stato"] != "PASS"]
    if nr:
        L.append("Non PASS: " + ", ".join("%s=%s" % (sid, g["supplementari"][sid]["stato"]) for sid in nr))
    else:
        L.append("Tutti PASS.")
    L += ["", "## Approvazioni degli skip", "", stato["approvazioni"]["nota"] + ".", "",
          "Valide: %s." % (", ".join(stato["approvazioni"]["valide"]) or "nessuna"),
          "Rifiutate: %s." % ("; ".join("%s (%s)" % (r["id"], r["motivo"]) for r in stato["approvazioni"]["rifiutate"]) or "nessuna"), "", stato["approvazioni"]["limite"], ""]
    for dd in stato.get("decisione_fase_successiva", []):   # v0.4.43.3 (K): the four things never to confuse, the explicit state, and who supplies what is missing
        if dd["gate"] != gid or "distinzione" not in dd:
            continue
        qv = dd.get("quattro_voci")
        if qv:   # v0.4.43.3 (qualification tools): the outcome and the four statements, apart
            L += ["## Esito e stato di %s" % gid, "", "- **Esito %s: %s** (uno tra PASS, FAIL, BLOCKED, NOT_RUN). Autorizzazione ingegneristica calcolata: %s." % (gid, dd["esito"], dd["autorizzazione"]),
                  "- **Sviluppo software**: %s." % qv["sviluppo_software"]["testo"],
                  "- **Qualificazione tecnica**: %s." % qv["qualificazione_tecnica"]["testo"],
                  "- **Prerequisiti esterni mancanti**: %s." % qv["prerequisiti_esterni_mancanti"]["testo"],
                  "- **Azioni richieste al proprietario**:"] + ["  - " + x for x in qv["azioni_proprietario"]["elenco"]] + [""]
        L += ["## Che cosa e' stato fatto, che cosa e' provato (quattro cose distinte)", "", dd["stato_esplicito"], ""]
        nomi = (("implementato", "Implementato"), ("verificato_da_test", "Verificato da test"), ("qualificato_da_evidenza_reale", "Qualificato da evidenza reale"), ("approvato", "Approvato"))
        for k, nome in nomi:
            v = dd["distinzione"][k]
            L.append("- **%s**: %s. %s" % (nome, {True: "si'", False: "NO", None: "non verificabile da qui"}[v["valore"]], v["nota"]))
        if dd["prerequisiti_esterni"]:
            L += ["", "Prerequisiti ESTERNI che ancora mancano (nessuna modifica del codice li sblocca):", ""]
            for p in dd["prerequisiti_esterni"]:
                L.append("- **%s** %s - %s Per risolverlo: %s." % (p["id"], p["titolo"], p["perche_esterno"], p["come_si_risolve"]))
        L += ["", "Motivi non spiegati da un prerequisito esterno: %s." % (", ".join(dd["blocchi_non_esterni"]) or "nessuno"), ""]
    L += ["## Motivi del NO-GO" if g["autorizzazione"] != "GO" else "## Motivi", ""]
    L += ["- " + m for m in g["motivi"]] if g["motivi"] else ["Nessuno."]
    L += ["", "## Firma del proprietario", "", "Decisione formale (approvato / non approvato): ______________________", "", "Nome: ______________________  Data: ____________  Firma: ______________________", "",
          "(Sezione vuota di proposito: la firma e la decisione sono del proprietario.)", ""]
    return "\n".join(L)


# ------------------------------------------------------------------------------------------------------------------------------ command line
def main(argv=None):
    a = list(sys.argv[1:] if argv is None else argv)
    opt = {"gate": [], "strict": False, "no_scrivi": False, "solo_roadmap": False, "json": False, "consenti_v1": False}
    valori = {"--roadmap": None, "--evidenze": None, "--radice": None, "--versione": None, "--adesso": None, "--hash-sorgente": None, "--fonte-hash": None, "--pacchetto": None, "--albero": None, "--componenti": None, "--approvazioni": None, "--skip-classificati": None, "--cartella-log": None, "--stato-precedente": None}
    i = 0
    while i < len(a):
        x = a[i]
        if x in ("--strict", "--release"):
            opt["strict"] = True
            if x == "--release":
                opt["release"] = True
        elif x == "--no-scrivi":
            opt["no_scrivi"] = True
        elif x == "--solo-roadmap":
            opt["solo_roadmap"] = True
        elif x == "--json":
            opt["json"] = True
        elif x == "--consenti-evidenze-v1":
            opt["consenti_v1"] = True   # only for the tests of the verifier itself: lets --strict read flat schema-1 evidence
        elif x == "--gate" and i + 1 < len(a):
            i += 1
            opt["gate"].append(a[i])
        elif x in valori and i + 1 < len(a):
            i += 1
            valori[x] = a[i]
        elif x in ("-h", "--help"):
            print(__doc__)
            return EXIT_OK
        else:
            print("Uso errato: argomento sconosciuto o senza valore: %s\n(vedi --help)" % x, file=sys.stderr)
            return EXIT_USO
        i += 1
    aqui = os.path.dirname(os.path.abspath(__file__))
    radice = os.path.abspath(valori["--radice"] or os.path.dirname(aqui))
    strict = bool(opt["strict"])
    alb_valutato = os.path.abspath(valori["--albero"] or radice)
    evid_dir = valori["--evidenze"] or os.path.join(radice, "evidence")
    adesso = dt.datetime.now(dt.timezone.utc)
    if valori["--adesso"]:
        adesso, e = leggi_data(valori["--adesso"])
        if e:
            print("Uso errato: --adesso: " + e, file=sys.stderr)
            return EXIT_USO
    # 0 · correction 2 (G-1): in --strict / --release the roadmap and the skip registry are the ones INSIDE the evaluated tree (or package): another file is a usage error
    rm_raw = skip_raw = None
    rm_etichetta = skip_etichetta = None
    rm_dentro = skip_dentro = False
    if strict:
        for opz, rel in (("--roadmap", FILE_ROADMAP), ("--skip-classificati", FILE_SKIP)):
            if valori[opz] is None:
                continue
            if valori["--pacchetto"]:
                print("Uso errato: con --pacchetto in --strict / --release la roadmap e il registro degli skip sono quelli DENTRO il pacchetto valutato: %s non e' ammesso." % opz, file=sys.stderr)
                return EXIT_USO
            dentro = os.path.realpath(os.path.join(alb_valutato, "tools", rel))
            if os.path.realpath(valori[opz]) != dentro:
                print("Uso errato: in --strict / --release la roadmap e il registro degli skip sono quelli DENTRO l'albero valutato (%s): %s %s e' un altro file, non e' ammesso." % (dentro, opz, valori[opz]), file=sys.stderr)
                return EXIT_USO
        try:
            if valori["--pacchetto"]:
                rm_raw = file_da_pacchetto(valori["--pacchetto"], valori["--versione"], "tools/roadmap/roadmap.json")
                skip_raw = file_da_pacchetto(valori["--pacchetto"], valori["--versione"], "tools/roadmap/skip_classificati.json")
                rm_etichetta = "%s!tools/roadmap/roadmap.json" % os.path.basename(valori["--pacchetto"])
                skip_etichetta = "%s!tools/roadmap/skip_classificati.json" % os.path.basename(valori["--pacchetto"])
            else:
                rm_etichetta = os.path.join(alb_valutato, "tools", FILE_ROADMAP)
                skip_etichetta = os.path.join(alb_valutato, "tools", FILE_SKIP)
                with open(rm_etichetta, "rb") as fh:
                    rm_raw = fh.read()
                with open(skip_etichetta, "rb") as fh:
                    skip_raw = fh.read()
            rm_dentro = skip_dentro = True
        except (OSError, ValueError) as e:
            print("ROADMAP NON VALIDA: la roadmap o il registro degli skip dell'albero/pacchetto valutato non si leggono: %s" % e, file=sys.stderr)
            return EXIT_ROADMAP
    else:
        rm_etichetta = valori["--roadmap"] or os.path.join(aqui, FILE_ROADMAP)
        skip_etichetta = valori["--skip-classificati"] or os.path.join(aqui, FILE_SKIP)
        rm_dentro = os.path.realpath(rm_etichetta) == os.path.realpath(os.path.join(alb_valutato, "tools", FILE_ROADMAP))
        skip_dentro = os.path.realpath(skip_etichetta) == os.path.realpath(os.path.join(alb_valutato, "tools", FILE_SKIP))
        try:
            with open(rm_etichetta, "rb") as fh:
                rm_raw = fh.read()
        except OSError as e:
            print("ROADMAP NON VALIDA: non si legge %s: %s" % (rm_etichetta, e), file=sys.stderr)
            return EXIT_ROADMAP
    rm_path = rm_etichetta
    # 1 · the roadmap itself (ENG-001..003)
    try:
        rm = json.loads(rm_raw.decode("utf-8"))
    except (ValueError, UnicodeDecodeError) as e:
        print("ROADMAP NON VALIDA: non si legge %s: %s" % (rm_path, e), file=sys.stderr)
        return EXIT_ROADMAP
    problemi = valida_roadmap(rm)
    if not problemi and strict:
        problemi = problemi_politica_strict(rm)
    if problemi:
        print("ROADMAP NON VALIDA (%d problemi):" % len(problemi), file=sys.stderr)
        for p in problemi:
            print("  - " + p, file=sys.stderr)
        return EXIT_ROADMAP
    # v0.4.43.2: the data files of the new specification, read from the SAME place as the roadmap (the evaluated tree or package in --strict); merged in memory only for the in-tree roadmap
    dati, dati_raw = {}, {}
    uso_dati = True   # in --strict the files are required in the tree/package; otherwise those beside the roadmap file are used when they exist
    if uso_dati:
        try:
            for chiave, rel in list(FILE_DATI.items()) + [("suppl", FILE_SUPPL)]:
                try:
                    if strict and valori["--pacchetto"]:
                        raw = file_da_pacchetto(valori["--pacchetto"], valori["--versione"], "tools/" + rel.replace(os.sep, "/"))
                    else:
                        percorso = os.path.join(alb_valutato, "tools", rel) if strict else os.path.join(os.path.dirname(os.path.abspath(rm_etichetta)), os.path.basename(rel))
                        with open(percorso, "rb") as fh:
                            raw = fh.read()
                except (OSError, ValueError):
                    if strict:
                        raise
                    continue
                dati_raw[chiave] = raw
        except (OSError, ValueError) as e:
            print("ROADMAP NON VALIDA: un file di dati della specifica 0.4.43.2 dell'albero/pacchetto valutato non si legge: %s" % e, file=sys.stderr)
            return EXIT_ROADMAP
        if "suppl" in dati_raw:
            pb = unisci_supplementari(rm, dati_raw["suppl"])
            if pb:
                print("ROADMAP NON VALIDA (%d problemi nei controlli supplementari):" % len(pb), file=sys.stderr)
                for x in pb:
                    print("  - " + x, file=sys.stderr)
                return EXIT_ROADMAP
        for chiave in FILE_DATI:
            if chiave in dati_raw:
                try:
                    dati[chiave] = json.loads(dati_raw[chiave].decode("utf-8"))
                except (ValueError, UnicodeDecodeError) as e:
                    print("ROADMAP NON VALIDA: %s non si legge: %s" % (FILE_DATI[chiave], e), file=sys.stderr)
                    return EXIT_ROADMAP
    diagnostici = na = None
    if "diagnostici" in dati_raw:
        try:
            diagnostici, na = ep.carica_diagnostici(dati_raw["diagnostici"])
        except (ValueError, KeyError, TypeError) as e:
            print("ROADMAP NON VALIDA: %s non e' valido: %s" % (FILE_DATI["diagnostici"], e), file=sys.stderr)
            return EXIT_ROADMAP
    gate_ids = [g["id"] for g in rm["gate"]]
    for g in opt["gate"]:
        if g not in gate_ids:
            print("Uso errato: il gate %s non esiste nella roadmap (%s)" % (g, ", ".join(gate_ids)), file=sys.stderr)
            return EXIT_USO
    if opt["solo_roadmap"]:
        print("Roadmap valida: %d gate, %d controlli, nessun ciclo, nessun id doppio, nessuna dipendenza mancante." % (len(gate_ids), sum(len(g["controlli"]) for g in rm["gate"])))
        return EXIT_OK
    # 2 · the source hash being evaluated. F-2c: the verifier ALWAYS computes it from the tree or the package it evaluates; --hash-sorgente can only ASSERT it (an arbitrary hash is refused)
    try:
        if valori["--pacchetto"]:
            hash_corrente, h_pieno = hash_da_pacchetto(valori["--pacchetto"], valori["--versione"])
            fonte = "pacchetto %s (verificato; hash completo del pacchetto %s)" % (os.path.basename(valori["--pacchetto"]), h_pieno)
        else:
            alb = alb_valutato
            hash_corrente, fonte = hash_da_albero(alb, rifiuta_bytecode=strict), "albero %s (senza evidence/, documenti generati e approvazioni)" % alb
        if valori["--hash-sorgente"]:
            if not RE_HASH.match(valori["--hash-sorgente"]):
                raise ValueError("--hash-sorgente non e' un SHA-256 in minuscolo")
            if valori["--hash-sorgente"] != hash_corrente:
                raise ValueError("--hash-sorgente %s... e' diverso dall'hash %s... che il verificatore calcola da %s: un hash non si puo' dichiarare, si ricalcola" % (valori["--hash-sorgente"][:12], hash_corrente[:12], fonte))
            fonte += "; --hash-sorgente indicato e CONFERMATO dal ricalcolo"
    except (ValueError, OSError) as e:
        print("HASH SORGENTE NON DETERMINABILE: %s" % e, file=sys.stderr)
        return EXIT_HASH
    versione = valori["--versione"] or versione_della_radice(radice)
    componenti = None
    if valori["--componenti"]:
        try:
            componenti = carica_json(valori["--componenti"])
        except (OSError, ValueError) as e:
            print("Uso errato: --componenti non si legge: %s" % e, file=sys.stderr)
            return EXIT_USO
    # 3 · evidence and evaluation
    ids = ids_della_roadmap(rm)
    try:
        if skip_raw is None:
            with open(skip_etichetta, "rb") as fh:
                skip_raw = fh.read()
        registro_skip = carica_skip_da_byte(skip_raw, skip_etichetta)
    except (OSError, ValueError) as e:
        print("Uso errato: %s" % e, file=sys.stderr)
        return EXIT_USO
    richiedi_log = True if strict else bool(rm.get("politica", {}).get("regole", {}).get("pass_richiede_log_verificabile", True))
    portabile = os.path.isfile(os.path.join(evid_dir, ep.FILE_MANIFEST))
    ctx = Contesto(rm, registro_skip, richiedi_log, valori["--cartella-log"], diagnostici, na, portabile)
    approvazioni = carica_approvazioni(valori["--approvazioni"] or os.path.join(radice, FILE_APPROVAZIONI), hash_corrente, registro_skip)
    stato_prec = None
    if valori["--stato-precedente"]:
        try:
            stato_prec = carica_json(valori["--stato-precedente"])
        except (OSError, ValueError) as e:
            print("Uso errato: --stato-precedente non si legge: %s" % e, file=sys.stderr)
            return EXIT_USO
    if portabile:
        evidenze, rapporto = carica_evidenze_portabili(evid_dir, ids, ctx, versione, hash_corrente, workflow_sha_valutato(valori["--pacchetto"], versione, alb_valutato))
    else:
        evidenze, rapporto = carica_evidenze(evid_dir, ids, ctx)
        if strict and not opt["consenti_v1"] and rapporto:
            for n, v in rapporto.items():
                v["valida"] = False
                v["errori"].insert(0, "evidenza piatta di schema 1 non ammessa in --strict: la cartella delle evidenze deve essere portabile (schema 2: manifest_sha256.json, index.json, provenance.json); la raccoglie tools/raccogli_evidenze.py")
            evidenze = []
    for ev in evidenze:   # an evidence dated after «now» cannot be trusted
        if ev["data"] > adesso + dt.timedelta(minutes=5):
            rapporto[ev["file"]]["valida"] = False
            rapporto[ev["file"]]["errori"].append("data nel futuro rispetto a %s" % adesso.isoformat())
    evidenze = [ev for ev in evidenze if rapporto[ev["file"]]["valida"]]
    out_gate = valuta(rm, evidenze, rapporto, hash_corrente, versione, componenti, approvazioni["valide"], richiedi_log, strict, ids, ctx.ci)
    fonti = {"strict": strict, "rm_sha256": hashlib.sha256(rm_raw).hexdigest(), "skip_sha256": hashlib.sha256(skip_raw).hexdigest(), "rm_nell_albero": rm_dentro, "skip_nell_albero": skip_dentro,
             "skip_etichetta": skip_etichetta if not skip_etichetta.startswith(radice + os.sep) else os.path.relpath(skip_etichetta, radice)}
    richiesti = list(opt["gate"] or (["G00"] if "G00" in gate_ids else gate_ids))
    extra = analisi_stato(rm, out_gate, rapporto, evidenze, dati, stato_prec, richiesti, not any(not v["valida"] for v in rapporto.values()), versione, hash_corrente) if uso_dati else None
    if extra is not None:
        extra["evidenze_portabili"] = portabile
    stato = costruisci_stato(rm, os.path.relpath(rm_path, radice) if rm_path.startswith(radice + os.sep) else rm_path, out_gate, rapporto, hash_corrente, fonte, versione, adesso, approvazioni, fonti, extra)
    if not opt["no_scrivi"] and portabile:
        # the verifier's outputs of a portable tree: named in the manifest as «uscite_verificatore» (no hash: they are not evidence), never read back as evidence
        sha_stato = scrivi_json(os.path.join(evid_dir, "roadmap", "roadmap_status.json"), stato)
        for g in gate_ids:
            percorso = os.path.join(evid_dir, ep.FILE_GATE) if g == "G00" else os.path.join(evid_dir, "roadmap", "gate_%s.json" % g.lower())
            scrivi_json(percorso, costruisci_gate(stato, g))
        docs = os.path.join(os.path.dirname(os.path.abspath(evid_dir)), "docs")
        os.makedirs(docs, exist_ok=True)
        with open(os.path.join(docs, "STATO_ROADMAP.md"), "w", encoding="utf-8", newline="\n") as f:
            f.write(scrivi_markdown(stato))
        with open(os.path.join(docs, "GATE_G00_DECISION.md"), "w", encoding="utf-8", newline="\n") as f:
            f.write(scrivi_decisione(stato, "G00", sha_stato))
        if extra is not None and rm.get("mappa_criteri_g00"):
            righe = ar.righe_matrice(rm, evidenze, dati.get("g02"), rm["mappa_criteri_g00"], ("G00",))
            nc_id = {}
            for r in extra["requisiti_non_conformi"]:
                nc_id.setdefault(r["id"], []).append(r)
            with open(os.path.join(docs, "MATRICE_TRACCIABILITA.md"), "w", encoding="utf-8", newline="\n") as f:
                f.write(ar.markdown_matrice(righe, stato, nc_id))
    elif not opt["no_scrivi"]:
        sha_stato = scrivi_json(os.path.join(evid_dir, "roadmap_status.json"), stato)
        # correction 2 (G-4): G00 is always rewritten (also when another gate is asked for); a gate_<id>.json or GATE_<id>_DECISION.md left by an EARLIER run for another gate is removed, so that no generated
        # file can say something different from the roadmap_status.json written now
        da_scrivere = sorted({g for g in richiesti if g in stato["gate"]} | ({"G00"} if "G00" in stato["gate"] else set()))
        for vecchio in glob.glob(os.path.join(evid_dir, "gate_*.json")):
            if os.path.basename(vecchio) not in ["gate_%s.json" % g.lower() for g in da_scrivere]:
                os.remove(vecchio)
        for g in da_scrivere:
            scrivi_json(os.path.join(evid_dir, "gate_%s.json" % g.lower()), costruisci_gate(stato, g))
        # correction 2 (G-4): the .md files sit next to the JSON they reflect (the folder «docs» beside the evidence folder), and EVERY decision document is rewritten or removed by every run that writes:
        # G00 is always regenerated (also when another gate is asked for), the ones of the gates asked for too, any other GATE_*_DECISION.md left by an earlier run is deleted
        docs = os.path.join(os.path.dirname(os.path.abspath(evid_dir)), "docs")
        os.makedirs(docs, exist_ok=True)
        with open(os.path.join(docs, "STATO_ROADMAP.md"), "w", encoding="utf-8", newline="\n") as f:
            f.write(scrivi_markdown(stato))
        for vecchio in glob.glob(os.path.join(docs, "GATE_*_DECISION.md")):
            if os.path.basename(vecchio) not in ["GATE_%s_DECISION.md" % g for g in da_scrivere]:
                os.remove(vecchio)
        for g in da_scrivere:
            with open(os.path.join(docs, "GATE_%s_DECISION.md" % g), "w", encoding="utf-8", newline="\n") as f:
                f.write(scrivi_decisione(stato, g, sha_stato))
    if opt["json"]:
        print(json.dumps(stato, ensure_ascii=False, indent=1))
    else:
        print("Roadmap: %s (%d gate) valida. Versione valutata: %s. Hash sorgente valutato: %s" % (rm_path, len(gate_ids), versione or "non indicata", hash_corrente))
        print("Evidenze: %d file (%s), %d non valide" % (len(rapporto), "albero portabile schema 2" if portabile else "piatte schema 1", sum(1 for v in rapporto.values() if not v["valida"])))
        for n, v in sorted(rapporto.items()):
            if not v["valida"]:
                print("  EVIDENZA NON VALIDA %s:" % n)
                for e in v["errori"][:6]:
                    print("    - " + e)
        print("%-4s %-13s %-12s %-14s %s" % ("Gate", "Esito tecnico", "Stato", "Autorizzazione", "Bloccato da / motivi"))
        for gid in gate_ids:
            g = stato["gate"][gid]
            print("%-4s %-13s %-12s %-14s %s" % (gid, g["esito_tecnico"], g["stato"], g["autorizzazione"], ", ".join(g["bloccato_da"]) or (g["motivi"][0] if g["motivi"] else "")))
        if extra is not None:
            ci = extra["criteri_originali"]
            print("Criteri originali: %d (%s)" % (ci["numero"], ", ".join("%s %d" % kv for kv in ci["riepilogo"].items())))
            print("Requisiti non conformi: %d. Evidenze obsolete: %d. Rischi bloccanti aperti: %d. Attivita' premature registrate: %d." % (len(extra["requisiti_non_conformi"]), len(extra["evidenze_obsolete"]),
                  len(extra["rischi_bloccanti"]), len(extra["attivita_premature"])))
            print("Regressioni: %s" % (extra["regressioni_rilevate"]["confronto"] if not extra["regressioni_rilevate"]["elenco"] else "%d" % len(extra["regressioni_rilevate"]["elenco"])))
            print("Rami sviluppabili ora: %s" % (", ".join(extra["rami_indipendenti_sviluppabili"]) or "nessuno"))
            for d in extra["decisione_fase_successiva"]:
                print("Decisione %s: %s" % (d["gate"], d["decisione"]))
                if d.get("stato_esplicito"):
                    print("Stato esplicito %s" % d["stato_esplicito"])
                if d.get("quattro_voci"):   # v0.4.43.3 (qualification tools): the outcome and the four statements, one per line
                    qv = d["quattro_voci"]
                    print("Esito %s: %s" % (d["gate"], d["esito"]))
                    print("  Sviluppo software: %s" % qv["sviluppo_software"]["testo"])
                    print("  Qualificazione tecnica: %s" % qv["qualificazione_tecnica"]["testo"])
                    print("  Prerequisiti esterni mancanti: %s" % qv["prerequisiti_esterni_mancanti"]["testo"])
                    for x in qv["azioni_proprietario"]["elenco"]:
                        print("  Azione richiesta al proprietario: %s" % x)
    # 4 · the exit code
    non_valide = [n for n, v in rapporto.items() if not v["valida"]]
    if opt["strict"]:
        if non_valide:
            return EXIT_EVIDENZE
        voluti = opt["gate"] or gate_ids
        if any(stato["gate"][g]["autorizzazione"] != "GO" for g in voluti):
            return EXIT_NOGO
        return EXIT_OK
    return EXIT_EVIDENZE if non_valide else EXIT_OK


if __name__ == "__main__":
    # R0 REV11 · the output is UTF-8 whatever the console says, as every reader of the kit expects (windows_log.py and ci_provenienza.py decode it as UTF-8). On Windows a redirected output takes the code page of the
    # system (cp1252), which python -I does not let the environment change: «--json» then stopped on the first character outside it («→») and a parent that reads UTF-8 could not decode «…». Nothing changes on Linux.
    for _f in (sys.stdout, sys.stderr):
        if hasattr(_f, "reconfigure"):
            _f.reconfigure(encoding="utf-8", errors="backslashreplace")
    sys.exit(main())
