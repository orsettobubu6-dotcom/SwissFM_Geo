#!/usr/bin/env python3
"""v0.4.43.1 (correction cycle 1, F-2a/F-2b) - RE-DERIVING the result of a step from the LOG FILES it points to. Python 3.10+, standard library only.

WHAT THIS PROVES, HONESTLY. A program that reads a log can only prove that an evidence file is CONSISTENT with that log (counts, step status lines, exit status, platform lines, skip lines). It cannot prove that the
log is genuine: whoever can write an evidence file can in principle write a matching log. The authority is the CI run that produced the logs (on a machine the author does not control); this module makes a
hand-written «PASS» without a log, or a PASS that the log contradicts, impossible to pass unnoticed. It is NOT a tamper-proof seal.

Log format (written by tools/baseline_g00.sh, tools/stress_v04431.py and scrivi_sezione() below):
  log file      «== HH:MM:SS <step name>» heading, the step output, then «   -> PASS|FAIL|NOT_RUN (Ns)»
  exit file     one line «<step name><TAB><exit code>» per step (the exit status that the shell saw)
Correction cycle 2 (G-2, G-3): every section of the log (every step, and the «piattaforma» section) carries two marker lines written by the run itself, «RUN_ID <token>» (the same token for the whole run) and
«HASH_SORGENTE <64 hex>» (the evaluation hash of the tree the run tested, the content of tree.hash); a section whose name appears twice is refused. The verifier binds the evidence to these lines: the hash of the evidence
must be the one written in the log, the run id of the evidence must be the one of every step, and the platform proof must be a section of the SAME log file, of the same run. A fabricated log folder that is coherent
in every part stays outside what can be detected (the authority is the CI run).
A file reference in an evidence file is {"file": "<name inside the log folder>", "sha256": "<64 hex>", "ruolo": "log" | "esiti" | "piattaforma"}; a path that leaves the folder is refused.
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import hashlib
import os
import re

RE_INTESTAZIONE = re.compile(r"^== (\d\d:\d\d:\d\d) (.+)$")
RE_ESITO = re.compile(r"^   -> (PASS|FAIL|NOT_RUN) \((\d+)s\)\s*$")
RE_SKIP = re.compile(r"^SKIP (.*): ([^:]*)$")
RE_ID_CORSA = re.compile(r"^RUN_ID ([A-Za-z0-9_.-]{8,64})$")
RE_HASH_RIGA = re.compile(r"^HASH_SORGENTE ([0-9a-f]{64})$")
RUOLI = ("log", "esiti", "piattaforma", "hash")
SEZIONE_PIATTAFORMA = "piattaforma"


def sha256_bytes(b):
    return hashlib.sha256(b).hexdigest()


def testo_di_log(b):
    """R0 REV9 · the text of a log file for the derivation: UTF-8. A log whose lines ALL end with CR LF (written in text mode on Windows) is read as the same log with LF;
    a log with LF lines is left exactly as it is (a CR inside it stays). The sha256 of a reference stays the one of the BYTES (leggi_ref checks it before this)."""
    t = b.decode("utf-8", errors="replace")
    return t.replace("\r\n", "\n") if "\n" in t and t.count("\r\n") == t.count("\n") else t


def sha256_del_log(cartella, nome, testo):
    """R0 REV9 · the sha256 a reference declares for a log file is the one of the FILE (its bytes), which is what the manifest and the verifier compute: the text read from it
    differs where the lines end with CR LF. A file with a byte that is not UTF-8 keeps the hash of the text read, as before: it does not match the manifest and the evidence
    is refused. Only a file that is not there (a caller that has the text alone) gives the hash of the text."""
    try:
        with open(os.path.join(cartella, nome), "rb") as fh:
            b = fh.read()
    except FileNotFoundError:
        return sha256_bytes(testo.encode("utf-8"))
    try:
        b.decode("utf-8")
    except UnicodeDecodeError:
        return sha256_bytes(testo.encode("utf-8"))
    return sha256_bytes(b)


def percorso_dentro(cartella, rel):
    """The real path of «rel» inside «cartella»; ValueError when it is absolute, climbs out, or goes through a link that leaves the folder."""
    if not isinstance(rel, str) or not rel or os.path.isabs(rel) or "\x00" in rel:
        raise ValueError("nome di file non ammesso: %r" % (rel,))
    base = os.path.realpath(cartella)
    p = os.path.realpath(os.path.join(base, rel))
    if p != base and not p.startswith(base + os.sep):
        raise ValueError("il file %r esce dalla cartella dei log" % rel)
    if p == base:
        raise ValueError("il file %r e' la cartella stessa" % rel)
    return p


def leggi_ref(cartella, ref):
    """The bytes of the file that a reference points to, after checking the folder, the name and the SHA-256. Raises ValueError with a sentence."""
    if not isinstance(ref, dict) or not isinstance(ref.get("file"), str):
        raise ValueError("riferimento al log senza «file»")
    h = ref.get("sha256")
    if not isinstance(h, str) or not re.match(r"^[0-9a-f]{64}$", h):
        raise ValueError("riferimento al log %r senza sha256 valido" % ref.get("file"))
    p = percorso_dentro(cartella, ref["file"])
    try:
        with open(p, "rb") as fh:
            dati = fh.read()
    except OSError as e:
        raise ValueError("il log %r non si legge: %s" % (ref["file"], e.strerror or e))
    if sha256_bytes(dati) != h:
        raise ValueError("lo sha256 del log %r non e' quello dichiarato (%s...): il file e' cambiato o l'evidenza e' sbagliata" % (ref["file"], h[:12]))
    return dati


def sezioni(testo, nomi=None):
    """{name: (start time, lines of the section, status of the «-> STATUS» line or None)}. With «nomi», only headings with EXACTLY those names count (suites print «== ...» lines of their own)."""
    righe = testo.split("\n")
    pos = []
    for i, r in enumerate(righe):
        m = RE_INTESTAZIONE.match(r)
        if m and (nomi is None or m.group(2) in nomi):
            pos.append((i, m.group(1), m.group(2)))
    out = {}
    for k, (i, ora, nome) in enumerate(pos):
        fine = pos[k + 1][0] if k + 1 < len(pos) else len(righe)
        sez = righe[i + 1:fine]
        stato = None
        for r in reversed(sez):
            m = RE_ESITO.match(r)
            if m:
                stato = m.group(1)
                break
        out[nome] = (ora, sez, stato)
    return out


def conta_intestazioni(testo, nome):
    """How many times the heading «== HH:MM:SS <nome>» appears in the log (a section that is there twice is a conflicting or pasted one)."""
    return sum(1 for r in testo.split("\n") if (lambda m: bool(m) and m.group(2) == nome)(RE_INTESTAZIONE.match(r)))


def marcatori(righe):
    """([run ids], [source hashes]) of the marker lines «RUN_ID x» / «HASH_SORGENTE h» of a section."""
    ids, hs = [], []
    for r in righe:
        m = RE_ID_CORSA.match(r.rstrip("\r"))
        if m:
            ids.append(m.group(1))
        m = RE_HASH_RIGA.match(r.rstrip("\r"))
        if m:
            hs.append(m.group(1))
    return ids, hs


def marcatori_unici(righe, dove):
    """(run id, source hash, errors): exactly one of each, or a sentence."""
    ids, hs = marcatori(righe)
    err = []
    if len(set(ids)) != 1 or len(ids) != 1:
        err.append("%s: serve esattamente una riga «RUN_ID <identificativo della corsa>» (trovate %d%s)" % (dove, len(ids), ", diverse" if len(set(ids)) > 1 else ""))
    if len(set(hs)) != 1 or len(hs) != 1:
        err.append("%s: serve esattamente una riga «HASH_SORGENTE <sha256>» (trovate %d%s)" % (dove, len(hs), ", diverse" if len(set(hs)) > 1 else ""))
    return (ids[0] if len(ids) == 1 else None), (hs[0] if len(hs) == 1 else None), err


def conteggi(sezione):
    """(totale, passate, fallite, saltate) from the LAST recognisable summary line of a step section, or None."""
    trovato = None
    for r in sezione:
        s = r.strip()
        m = re.search(r"TOTAL PASSED=(\d+) FAILED=(\d+) SKIPPED=(\d+)", s)
        if m:
            p, f, k = map(int, m.groups())
            trovato = (p + f + k, p, f, k)
            continue
        m = re.search(r"^TOTALE ok=(\d+) FAIL=(\d+)(?: LIMITE_NOTO=(\d+))?", s)
        if m:
            p, f = int(m.group(1)), int(m.group(2))
            trovato = (p + f, p, f, 0)
            continue
        m = re.search(r"^TOTALE: (\d+) superati, (\d+) falliti", s)
        if m:
            p, f = int(m.group(1)), int(m.group(2))
            trovato = (p + f, p, f, 0)
            continue
        m = re.search(r"^TOTALE: (\d+) controlli, (\d+) riusciti, (\d+) FAIL", s)
        if m:
            t, p, f = map(int, m.groups())
            trovato = (t, p, f, t - p - f)
            continue
        m = re.search(r"^TOTALE PASS=(\d+) FAIL=(\d+)", s)
        if m:
            p, f = int(m.group(1)), int(m.group(2))
            trovato = (p + f, p, f, 0)
            continue
        m = re.search(r"^PASS TOTAL (\d+) SQL/schema checks", s)
        if m:
            trovato = (int(m.group(1)), int(m.group(1)), 0, 0)
            continue
        m = re.search(r"^PASS: (\d+)/(\d+) checks", s)
        if m:
            trovato = (int(m.group(2)), int(m.group(1)), int(m.group(2)) - int(m.group(1)), 0)
            continue
        m = re.search(r"^Ran (\d+) tests? in ", s)
        if m:
            n = int(m.group(1))
            ok = any(x.strip() == "OK" for x in sezione)
            trovato = (n, n if ok else 0, 0 if ok else n, 0) if ok else None
    return trovato


def limite_noto(righe):
    """The number of KNOWN LIMITS that a section reports (the last «TOTALE ... LIMITE_NOTO=K» line). They are neither PASS nor FAIL: a documented limit of the product, observed and not solved (correction 1)."""
    n = 0
    for r in righe:
        m = re.search(r"^TOTALE ok=\d+ FAIL=\d+(?: [A-Z_]+=\d+)*? LIMITE_NOTO=(\d+)", r.strip())
        if m:
            n = int(m.group(1))
    return n


def saltati_da_righe(sezione):
    """[(name, reason)] of the «SKIP <name>: <reason>» lines of a section."""
    out = []
    for r in sezione:
        m = RE_SKIP.match(r)
        if m:
            out.append((m.group(1), m.group(2).strip()))
    return out


def esiti_uscita(testo):
    """{step name: exit code} from an exit file («name<TAB>code» per line). A malformed line is ignored."""
    out = {}
    for r in testo.split("\n"):
        if "\t" in r:
            nome, _, rc = r.rpartition("\t")
            if re.match(r"^-?\d+$", rc.strip()) and nome:
                out[nome] = int(rc.strip())
    return out


def stato_da(codice, prove):
    """The state that an exit code and counts support (the same rule as tools/verifica_roadmap.py deriva_passo). codice: int or None; prove: (totale, passate, fallite, saltate) or None."""
    fallite = prove[2] if prove else 0
    if (codice is not None and codice != 0) or fallite > 0:
        return "FAIL"
    if prove is not None and prove[1] == 0 and prove[3] == 0:
        return "NOT_RUN"
    if prove is not None and prove[1] == 0:
        return "SKIP"
    return "PASS"


# v0.4.43.2 · the ids that a suite prints but that are NOT required checks of the roadmap: kept and reported (see `ids_non_obbligatori`), never required, never folded into the required id that looks like them.
# The data are in tools/roadmap/supplementari_v04433.json, key «non_obbligatori»: «id_esatti» (e.g. REG-018b, which must NOT count for REG-018) and «prefissi» (REG431-, MAT431-: the checks the 0.4.43.1 scenarios
# keep under their own numbers). A prefix such as «REG431-» never matches a required id («REG-nnn») anyway; it is listed so that the report can name them.
FILE_NON_OBBLIGATORI = os.path.join(os.path.dirname(os.path.abspath(__file__)), "roadmap", "supplementari_v04433.json")
_NON_OBB = None


def non_obbligatori():
    """({exact ids}, [prefixes]) of the non-required supplementary ids, read from the data file (empty if the file or the key is missing)."""
    global _NON_OBB
    if _NON_OBB is None:
        try:
            import json
            with open(FILE_NON_OBBLIGATORI, "rb") as fh:
                d = json.loads(fh.read().decode("utf-8")).get("non_obbligatori") or {}
            _NON_OBB = (set(d.get("id_esatti") or []), list(d.get("prefissi") or []))
        except (OSError, ValueError, AttributeError):
            _NON_OBB = (set(), [])
    return _NON_OBB


RE_STATO_PAROLA = r"(PASS|FAIL|NOT_RUN|NOT_APPLICABLE|SKIP)"


def stato_id(righe, cid):
    """The state that the lines of a log give to one check id (ENG-001, DET-007, MAT-004, DB-012, REG-009, SEC-003, VIS-002...): the worst over the lines that START with a status word and name the id
    («PASS CONTRACT v0.4.43.1 DET-001 ...», «  PASS DB-003 ...», «  PASS SEC-001 [Geo] ...», «  NOT_RUN DB-019 | ...», «NOT_RUN REG-021 ...», «REG-007 PASS (21/21 controlli, 51 s)», «ENG-005 PASS (3 test)»;
    a lower-case letter after the id folds the line into it, REG-009b counts for REG-009, EXCEPT the ids of the data «non_obbligatori» (REG-018b does NOT count for REG-018)).
    FAIL > NOT_RUN > SKIP > PASS. «NOT_APPLICABLE <id> <reason>» (the product does not have the item, e.g. the Collector has no users) never proves anything by itself: next to a PASS line of the same id it is
    ignored (the id is proved by the PASS lines of what exists), alone it is NOT_RUN (a claim of non-applicability does not close a required check). None when no line names the id (nothing was proved)."""
    esatti, _prefissi = non_obbligatori()
    escl = [e[len(cid):] for e in esatti if e.startswith(cid) and len(e) == len(cid) + 1 and e[len(cid)].isalpha()]
    nega = (r"(?!(?:%s)(?![A-Za-z0-9]))" % "|".join(re.escape(x) for x in escl)) if escl else ""
    rx_a = re.compile(r"^\s*" + RE_STATO_PAROLA + r"(?: CONTRACT v\d[\d.]*)? " + re.escape(cid) + r"(?![0-9])" + nega)
    rx_b = re.compile(r"^" + re.escape(cid) + r"(?![0-9])" + nega + r"[a-z]? " + RE_STATO_PAROLA + r"\b")
    visti = set()
    for r in righe:
        m = rx_a.match(r) or rx_b.match(r)
        if m:
            visti.add(m.group(1))
    for s in ("FAIL", "NOT_RUN", "SKIP", "PASS"):
        if s in visti:
            return s
    if "NOT_APPLICABLE" in visti:
        return "NOT_RUN"
    return None


def ids_non_obbligatori(righe):
    """{id: state} of the NON-required supplementary ids that the lines of a log name (the exact ids and the prefixes of the data «non_obbligatori»: REG-018b, REG431-005, MAT431-003...): kept and
    reported (state worst-wins, same rule as stato_id), never required: an id missing from the log is simply not there, it is not NOT_RUN."""
    esatti, prefissi = non_obbligatori()
    rx_a = re.compile(r"^\s*" + RE_STATO_PAROLA + r" (\S+)")
    rx_b = re.compile(r"^(\S+) " + RE_STATO_PAROLA + r"\b")
    per = {}
    for r in righe:
        m = rx_a.match(r)
        if m:
            st, i = m.group(1), m.group(2)
        else:
            m = rx_b.match(r)
            if not m:
                continue
            i, st = m.group(1), m.group(2)
        if i in esatti or any(i.startswith(p) for p in prefissi):
            per.setdefault(i, set()).add(st)
    out = {}
    for i, sts in per.items():
        out[i] = next((s for s in ("FAIL", "NOT_RUN", "SKIP", "NOT_APPLICABLE", "PASS") if s in sts), "PASS")
    return dict(sorted(out.items()))


RE_GEO_USCITA = re.compile(r"^\(suite di Geo: uscita (-?\d+) in (\d+) s")
RE_GEO_RIGA = re.compile(r"^\s*(PASS|FAIL) (SEC-\d{3}) \[Geo\] ")


def suite_geo(righe):
    """What the log of tools/test_cybersecurity_v04432.py says about the run of tools/test_api_security_v0443.py that it contains (it runs there, in a private network namespace, with `--rete-privata`): the
    lines «(suite di Geo: uscita N in S s ...)» and «  PASS|FAIL SEC-nnn [Geo] ...». Returns None when the section has no such line (the suite did not run there: nothing is attributed), otherwise
    {uscita, secondi, pass, fail, per_id {SEC-nnn: [pass, fail]}}. Only lines are read: it proves consistency with the log, not that the log is genuine."""
    uscita = None
    per_id = {}
    for r in righe:
        m = RE_GEO_USCITA.match(r.rstrip("\r"))
        if m:
            uscita = (int(m.group(1)), int(m.group(2)))
            continue
        m = RE_GEO_RIGA.match(r.rstrip("\r"))
        if m:
            c = per_id.setdefault(m.group(2), [0, 0])
            c[0 if m.group(1) == "PASS" else 1] += 1
    if uscita is None:
        return None
    return {"uscita": uscita[0], "secondi": uscita[1], "pass": sum(v[0] for v in per_id.values()), "fail": sum(v[1] for v in per_id.values()), "per_id": dict(sorted(per_id.items()))}


RE_MARCATORE_ID = re.compile(r"^\s*(?:REQUISITO_NON_SODDISFATTO|LIMITE_NOTO) (\S+?):? (?:RR-\d{2}|NESSUNO) \{")   # v0.4.43.2 correction (G-9): the colon after the id is optional (both printed forms)
RE_MARCATORE_LIBERO = re.compile(r"^\s*(?:REQUISITO_NON_SODDISFATTO|LIMITE_NOTO) (\S+?):\s")   # the older form `LIMITE_NOTO <id>: <free text>` (tools/comune_v0443.py, test_riserve_v04431 before 0.4.43.2)


def ha_marcatore(righe, cid):
    """True when a section holds a marker line `REQUISITO_NON_SODDISFATTO <id> <risk> <json>` or `LIMITE_NOTO <id> <risk> <json>` for the id (a lower-case letter after the id folds into it, as in stato_id).
    A marker is not a status line: a step that prints the marker of a check that ANOTHER step proves (DB-006: «PASS DB-006» in test_sqlite_v04431, «LIMITE_NOTO DB-006 RR-05 ...» in test_riserve_v04431) must be cited
    by the check too, or the defect it documents never reaches the check's requirement dimension."""
    for r in righe:
        m = RE_MARCATORE_ID.match(r) or RE_MARCATORE_LIBERO.match(r)
        if m and (m.group(1) == cid or re.fullmatch(re.escape(cid) + r"[a-z]", m.group(1))):
            return True
    return False


# ---------------------------------------------------------------------------------------------------------------------------------------------------------------- v0.4.43.2 correction cycle 1 (G-8, G-11)
# AN ID NEVER MEANS TWO THINGS. The data file tools/roadmap/supplementari_v04433.json, key «registro_passi», REGISTERS for every check id the steps of the baseline whose log lines may prove it:
#   {"id": <regular expression, whole-id match>, "piattaforma": "linux", "passi": [<regular expression of a step NAME, whole-name match>...], "obbligatori": [<step-name regex>...]}
# «passi»       the steps that are ALLOWED to prove the id: a line «PASS REG-010 ...» printed by any other step (an older suite that numbers its scenarios differently, say) is not evidence for REG-010, whatever it says;
# «obbligatori» the steps that MUST be in the record, executed, and print a line that names the id: a reduced baseline that genuinely ran only some of the suites does not prove the check (NOT_RUN, never PASS).
# The first entry whose «id» matches wins. The same rule serves the converter (tools/evidenze_da_baseline.py) and the verifier (tools/verifica_roadmap.py): ONE function, `valuta_id`.
def voce_registro(registro, cid, piattaforma="linux"):
    """The first entry of the registry for the check id (and platform), or None. registro: the list of entries (rm['registro_passi'])."""
    for v in registro or []:
        if v.get("piattaforma", "linux") == piattaforma and re.fullmatch(v["id"], cid):
            return v
    return None


def passo_ammesso(voce, nome, chiave="passi"):
    return any(re.fullmatch(rx, nome) for rx in voce.get(chiave, []))


def valuta_id(registro, cid, righe_per_passo, piattaforma="linux"):
    """(state or None, steps used, problems) for ONE check id, from {step name: log lines} of the steps the record cites.
    * no entry in the registry for the id: None and a problem (an id nobody registered cannot be proved);
    * the lines of a step that is not registered for the id are IGNORED and reported as a problem (the id is not proved by a suite that was not registered for it);
    * the state is stato_id() over the lines of the registered steps (worst wins); None when none names the id;
    * a MANDATORY step that is not cited, or does not print a line that names the id, makes the state None (NOT_RUN): the check is not proved by fewer steps than the data require.
    «steps used» are the registered steps that name the id (a status line or a marker line)."""
    voce = voce_registro(registro, cid, piattaforma)
    if voce is None:
        return None, [], ["nessuna suite e' registrata per il controllo %s (registro_passi): non si puo' provare" % cid]
    problemi, usati, righe = [], [], []
    for n, r in righe_per_passo.items():
        nomina = stato_id(r, cid) is not None or ha_marcatore(r, cid)
        if not passo_ammesso(voce, n):
            if nomina:
                problemi.append("il passo «%s» nomina %s ma non e' registrato per questo controllo: le sue righe non lo provano" % (n, cid))
            continue
        if nomina:
            usati.append(n)
            righe += r
    stato = stato_id(righe, cid)
    for rx in voce.get("obbligatori", []):
        if not any(re.fullmatch(rx, n) and stato_id(righe_per_passo[n], cid) is not None for n in righe_per_passo):
            problemi.append("manca il passo obbligatorio /%s/ (eseguito e con una riga che nomina %s): il controllo non e' provato da meno passi di quelli dovuti" % (rx, cid))
            stato = None
    return stato, usati, problemi


def passi_mancanti(registro, cid, nomi_passi, piattaforma="linux", tutte=False):
    """The MANDATORY step-name patterns that no name in `nomi_passi` matches, for the criterion `cid` (the official criteria G00-C0n, whose state is the one of their steps, not of log lines). An id may have SEVERAL entries (G00-C07: the
    Python suites and Geo in one record, the browser scripts in another): with tutte=False an entry applies to a record when the record cites at least one step the entry allows (an entry with none of its steps in the record is that of
    another record). v0.4.43.2 correction cycle 2 (H-1): the verifier calls it with tutte=True and the names of the steps of the UNION of the records of the criterion: EVERY entry of the criterion applies, whichever record cites it, so that a record
    taken out of the tree does not take its mandatory steps with it (a mandatory step that nobody cites is missing)."""
    out = []
    for v in registro or []:
        if v.get("piattaforma", "linux") != piattaforma or not re.fullmatch(v["id"], cid):
            continue
        if not tutte and not any(passo_ammesso(v, n) for n in nomi_passi):
            continue
        out += [rx for rx in v.get("obbligatori", []) if not any(re.fullmatch(rx, n) for n in nomi_passi)]
    return out


def passi_che_provano(registro, cid, nomi, piattaforma="linux"):
    """v0.4.43.3 correction cycle 1 (H-2) · the step names among `nomi` that the registry lists as ALLOWED (`passi`) for the check `cid`: a failed step of that list is a failed step of the check."""
    out = []
    for v in registro or []:
        if v.get("piattaforma", "linux") != piattaforma or not re.fullmatch(v["id"], cid):
            continue
        out += [n for n in nomi if n not in out and any(re.fullmatch(rx, n) for rx in v["passi"])]
    return out


def passo_reclamato(registro, nome, piattaforma="linux"):
    """True when ANY registry entry lists the step `nome` among its allowed steps (a failed step that nobody claims makes the whole run «con passi falliti»: default-deny)."""
    return any(v.get("piattaforma", "linux") == piattaforma and any(re.fullmatch(rx, nome) for rx in v["passi"]) for v in registro or [])


def piattaforma_da_righe(righe):
    """The platform that the captured output of the platform section shows: a set among linux, windows, macos. Sources: the .NET «RID: linux-x64 / win-x64 / osx-arm64» line of `dotnet --info`,
    `uname` («Linux 6.x ...», «Darwin ...»), `ver` («Microsoft Windows [Version 10...]»). Whatever is DECLARED elsewhere does not count."""
    out = set()
    for r in righe:
        s = r.strip()
        m = re.match(r"^RID:\s*(linux|win|osx)\b", s)
        if m:
            out.add({"linux": "linux", "win": "windows", "osx": "macos"}[m.group(1)])
        elif re.match(r"^Linux\b", s):
            out.add("linux")
        elif re.match(r"^Darwin\b", s):
            out.add("macos")
        elif re.match(r"^Microsoft Windows\b", s):
            out.add("windows")
    return out


def deriva(cartella, refs, nome_sezione):
    """Everything the logs say about ONE step. refs: list of file references (ruolo «log» required, «esiti» required). Returns a dict:
    {errori, stato_log (from the «-> STATUS» line), codice (int|None), prove (tuple|None), saltati [(name, reason)], righe (the section lines)}. Never raises: a problem is a sentence in «errori»."""
    r = {"errori": [], "stato_log": None, "codice": None, "prove": None, "saltati": [], "righe": [], "id_corsa": None, "hash_log": None, "ref_log": None}
    if not isinstance(refs, list) or not refs:
        r["errori"].append("nessun file di log indicato")
        return r
    contenuti = {}
    for ref in refs:
        ruolo = ref.get("ruolo") if isinstance(ref, dict) else None
        if ruolo not in RUOLI:
            r["errori"].append("ruolo del file di log non valido: %r (ammessi %s)" % (ruolo, ", ".join(RUOLI)))
            continue
        try:
            contenuti[ruolo] = testo_di_log(leggi_ref(cartella, ref))
        except ValueError as e:
            r["errori"].append(str(e))
    if "log" not in contenuti:
        r["errori"].append("manca il file di log (ruolo «log»)")
        return r
    sez = sezioni(contenuti["log"])   # all the headings: a section ends at the NEXT heading, whichever step it is
    if nome_sezione not in sez:
        r["errori"].append("nel log non c'e' la sezione «== ora %s»" % nome_sezione)
        return r
    if conta_intestazioni(contenuti["log"], nome_sezione) > 1:
        r["errori"].append("la sezione «%s» compare piu' di una volta nel log: una sezione ripetuta o in conflitto non e' ammessa" % nome_sezione)
        return r
    _ora, righe, stato = sez[nome_sezione]
    r["righe"], r["stato_log"] = righe, stato
    for ref in refs:
        if isinstance(ref, dict) and ref.get("ruolo") == "log":
            r["ref_log"] = (ref.get("file"), ref.get("sha256"))
    r["id_corsa"], r["hash_log"], e_m = marcatori_unici(righe, "sezione «%s» del log" % nome_sezione)
    r["errori"] += e_m
    if stato is None:
        r["errori"].append("la sezione «%s» non ha la riga finale «-> PASS|FAIL|NOT_RUN (Ns)»" % nome_sezione)
    r["prove"] = conteggi(righe)
    r["saltati"] = saltati_da_righe(righe)
    if "esiti" not in contenuti:
        r["errori"].append("manca il file dei codici di uscita (ruolo «esiti»): senza non si deriva l'uscita del passo")
    else:
        rc = esiti_uscita(contenuti["esiti"])
        if nome_sezione not in rc:
            r["errori"].append("il file dei codici di uscita non ha il passo «%s»" % nome_sezione)
        else:
            r["codice"] = rc[nome_sezione]
    return r


def deriva_piattaforma_corsa(cartella, ref):
    """(platform or None, run id or None, source hash or None, errors) from a «piattaforma» reference: {"file","sha256","ruolo":"log","sezione":"piattaforma"}. The section must be there ONCE, carry the run id and
    the source hash, and show one platform."""
    try:
        testo = testo_di_log(leggi_ref(cartella, ref))
    except ValueError as e:
        return None, None, None, [str(e)]
    sez = sezioni(testo)
    nome = ref.get("sezione") or SEZIONE_PIATTAFORMA
    if nome not in sez:
        return None, None, None, ["nel log non c'e' la sezione «%s»" % nome]
    if conta_intestazioni(testo, nome) > 1:
        return None, None, None, ["la sezione «%s» compare piu' di una volta nel log: una sezione ripetuta o in conflitto non e' ammessa" % nome]
    id_corsa, h, err = marcatori_unici(sez[nome][1], "sezione «%s»" % nome)
    ps = piattaforma_da_righe(sez[nome][1])
    if not ps:
        return None, id_corsa, h, err + ["la sezione «%s» non mostra nessuna piattaforma (serve `uname`, `ver` o la riga RID di `dotnet --info`)" % nome]
    if len(ps) > 1:
        return None, id_corsa, h, err + ["la sezione «%s» mostra piu' piattaforme (%s)" % (nome, ", ".join(sorted(ps)))]
    return next(iter(ps)), id_corsa, h, err


def deriva_piattaforma(cartella, ref):
    """(platform or None, errors): see deriva_piattaforma_corsa. The marker lines of the section are NOT required here (the converter uses it to read what a log shows); the verifier requires them."""
    pl, _i, _h, err = deriva_piattaforma_corsa(cartella, ref)
    return pl, [e for e in err if "RUN_ID" not in e and "HASH_SORGENTE" not in e]


def scrivi_sezione(cartella, file_log, file_esiti, nome, righe, codice, secondi=0, ora="00:00:00", id_corsa=None, hash_sorgente=None, ci_env=None):
    """Appends one step to a log file and its exit file (used by the tools that do not run under baseline_g00.sh: tools/stress_v04431.py). Returns the two file references (sha256 of the CURRENT content)
    for the step. The status line is derived from the exit code (0 PASS, 2 NOT_RUN, else FAIL), the way baseline_g00.sh does."""
    os.makedirs(cartella, exist_ok=True)
    stato = "PASS" if codice == 0 else ("NOT_RUN" if codice == 2 else "FAIL")
    with open(os.path.join(cartella, file_log), "a", encoding="utf-8", newline="\n") as f:
        f.write("== %s %s\n" % (ora, nome))
        if id_corsa:   # correction 2: the marker lines of the run (see the head of this file)
            f.write("RUN_ID %s\n" % id_corsa)
        if hash_sorgente:
            f.write("HASH_SORGENTE %s\n" % hash_sorgente)
        if ci_env is None:   # v0.4.43.3 correction cycle 1 (H-3): in a GitHub run every section also says WHICH run (the line CI_ENV of evidenze_portabili.riga_ci_env); outside CI there is none. A string overrides, "" writes none
            import evidenze_portabili as _ep
            ci_env = _ep.riga_ci_env()
        if ci_env:
            f.write(ci_env + "\n")
        for r in righe:
            f.write(str(r).rstrip("\n") + "\n")
        f.write("   -> %s (%ds)\n" % (stato, int(secondi)))
    with open(os.path.join(cartella, file_esiti), "a", encoding="utf-8", newline="\n") as f:
        f.write("%s\t%d\n" % (nome, codice))
    return riferimenti(cartella, file_log, file_esiti)


def riferimenti(cartella, file_log, file_esiti):
    """The references [log, esiti] with the SHA-256 of the files as they are now."""
    out = []
    for ruolo, nome in (("log", file_log), ("esiti", file_esiti)):
        with open(os.path.join(cartella, nome), "rb") as fh:
            out.append({"ruolo": ruolo, "file": nome, "sha256": sha256_bytes(fh.read())})
    return out
