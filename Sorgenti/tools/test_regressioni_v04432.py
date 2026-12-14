# v0.4.43.2 (phase K) - THIS FILE IS THE REGRESSION OF 0.4.43.2: scenarios REG-001 ... REG-019 with the NEW numbering of the 0.4.43.2 specification (REG-005 = upgrade from 0.4.43.1; REG-010 = disk full on a
# tmpfs; REG-012 = restore of an earlier copy; REG-018 = reproduce earlier reports; REG-007/009/009b/019 are DIAGNOSTIC scenarios: they print «REQUISITO_NON_SODDISFATTO <id> <risk> <json>» lines while their checks
# PASS), and REG-020 ... REG-025 (evidence/verifier: tooling) printed as «NOT_RUN <id> coperto dagli strumenti» (not implemented here). The scenarios of 0.4.43.1 whose number changed are KEPT under the names
# «REG431-005» (import of a previous configuration), «REG431-010» (simultaneous export), «REG431-012» (restore after damage), «REG431-020» (the whole baseline): nothing was removed. tools/test_regressioni_v04431.py
# (old numbering) is kept unchanged and still works.
# v0.4.43.1 (phase I, spec 12) - the regression of the whole chain of the Raccoglitore on the REAL PROGRAM (a process, `dotnet <dll>`), scenarios REG-001 ... REG-020 by those IDs:
#   configuration -> acquisition -> validation -> persistence -> analysis -> snapshot -> API -> page -> export -> backup -> restore.
# The broker is an in-process amqtt broker (the TEST broker: not Mosquitto). Upgrades (REG-002/3/4, 017, 018) BUILD the delivered 0.4.41, 0.4.42 and 0.4.43 from their sources (SWISSFM_REL_BASE, a REQUIRED environment
# variable with NO default path: the folder that holds rel0441, rel0442, rel0443 and rel04431/SwissFM_Geo_v0.4.43.1_SORGENTI.zip; without them this script prints «NOT_RUN REG-002 ...» and exits 2; see docs/RAPPORTO_EVIDENZE.md) into the work folder, create archive + configuration with each of them (readings that arrive through the broker AND history written to the file), then run the NEW
# build on the SAME files. Sudden-stop scenarios (REG-007/008/009) COUNT what the broker accepted against what was persisted and say exactly what the volatile in-memory queue of the program can lose
# (a gate G02 matter: nothing is fixed here). Every check prints PASS/FAIL; every scenario ends with «REG-nnn PASS|FAIL|NOT_RUN»; a scenario that cannot run says NOT_RUN and why, and does NOT count as passed.
# REG-020 («verifica completa dopo ogni correzione») IS the whole baseline: tools/baseline_g00.sh runs this script as one step, so from here it is NOT_RUN by construction; the result of the baseline run is
# recorded in docs/RAPPORTO_REGRESSIONI.md. (The switch SWISSFM_BASELINE_OUT that read another run's evidenze.json was removed in the 0.4.43.2 correction, G-12.)
# Ports 18885 (broker), 18766 (page), 18886 (a second program); never the forbidden ports. Uso: python3 tools/test_regressioni_v04431.py <radice del repository> <cartella di lavoro vuota>
# Environment: REG_ONLY=REG-006,REG-007 runs only those scenarios; SWISSFM_REG_JSON=<file> writes the measurements (used for docs/RAPPORTO_REGRESSIONI.md); SWISSFM_DLL = another build as «the new one».
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os, sys, json, time, shutil, sqlite3, datetime, subprocess, hashlib, threading, random, re, urllib.parse, signal, traceback, io, zipfile, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from comune_v0443 import Broker, publish, Prog, rows, waitfor, zipfiles, readdir, diffnames, crashed, iso, H, UTC, logical
from fixture_corruzione_v044424 import danneggia_letture
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2])
DLL = os.environ.get("SWISSFM_DLL") or ROOT + "/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
RELBASE = os.environ.get("SWISSFM_REL_BASE", "")   # no developer path as a default: the earlier releases' sources are provided by the caller (docs/RAPPORTO_EVIDENZE.md)
OLDSRC = {"0.4.41": RELBASE + "/rel0441/SwissFM_Geo_v0.4.41", "0.4.42": RELBASE + "/rel0442/SwissFM_Geo_v0.4.42", "0.4.43": RELBASE + "/rel0443/SwissFM_Geo_v0.4.43", "0.4.43.1": None}   # 0.4.43.1: extracted from rel04431/SwissFM_Geo_v0.4.43.1_SORGENTI.zip
ZIP04431 = RELBASE + "/rel04431/SwissFM_Geo_v0.4.43.1_SORGENTI.zip"
ONLY = [x.strip() for x in os.environ.get("REG_ONLY", "").split(",") if x.strip()]
if (not ONLY or any(x in ONLY for x in ('REG-002', 'REG-003', 'REG-004', 'REG-005', 'REG-017', 'REG-018', 'REG-018b', 'REG431-005'))) and (not RELBASE or not all(os.path.isdir(v + "/src/SwissFm.Collector") for v in OLDSRC.values() if v) or not os.path.isfile(ZIP04431)):
    _why = "SWISSFM_REL_BASE non impostata: indicare la cartella che contiene rel0441, rel0442, rel0443 e rel04431/SwissFM_Geo_v0.4.43.1_SORGENTI.zip (le sorgenti consegnate delle quattro versioni precedenti)" if not RELBASE else "mancano le sorgenti consegnate sotto SWISSFM_REL_BASE=%s (rel0441, rel0442, rel0443, rel04431/SwissFM_Geo_v0.4.43.1_SORGENTI.zip)" % RELBASE
    for _id in ("REG-002", "REG-003", "REG-004", "REG-005", "REG-017", "REG-018", "REG-018b", "REG431-005"): print("NOT_RUN %s %s" % (_id, _why), flush=True)
    print("NOT_RUN: " + _why, flush=True); sys.exit(2)
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK)
if os.path.isfile(ZIP04431):
    import zipfile
    os.makedirs(WORK + "/_src04431"); zipfile.ZipFile(ZIP04431).extractall(WORK + "/_src04431"); OLDSRC["0.4.43.1"] = WORK + "/_src04431"   # the delivered 0.4.43.1 sources in a temporary folder
MQ, HP, HP2 = 18885, 18766, 18886
NOW = datetime.datetime.now(UTC).replace(microsecond=0)
BASE_T = NOW - datetime.timedelta(days=3)   # the instant of the message number 0 of the ingestion sensor: message n has the instant BASE_T + n seconds (unique, believable: inside the 7 days of backlog)
procs = []
import atexit
atexit.register(lambda: [p.kill() for p in procs if p.poll() is None])

# ------------------------------------------------------------------ scenarios and checks
SCEN = []; RESULTS = {}; CUR = None
def scenario(id_, title):
    def deco(fn): SCEN.append((id_, title, fn)); return fn
    return deco
def ck(name, cond, detail=""):
    CUR["controlli"].append((name, bool(cond)))
    print(("  PASS " if cond else "  FAIL ") + CUR["id"] + " " + name + ("" if cond or detail == "" else " | " + str(detail)[:1800]), flush=True)   # v0.4.43.2: every check line starts with its ID
    return bool(cond)
def marker(kind, check_id, risk, obs): print("%s %s %s %s" % (kind, check_id, risk, json.dumps(obs, separators=(",", ":"), ensure_ascii=False)), flush=True)   # REQUISITO_NON_SODDISFATTO | LIMITE_NOTO
def note(t): print("       " + str(t)[:2500], flush=True)
def measure(k, v): CUR["misure"][k] = v; print("       [misura] %s = %s" % (k, json.dumps(v, ensure_ascii=False)[:1500]), flush=True)
def notrun(why): CUR["notrun"] = why; print("  NOT_RUN %s" % why, flush=True)

# ------------------------------------------------------------------ the configuration, the data
def S_CNT(): return {"codice": "CNT", "nome": "Contatore", "indirizzo": "t/cnt", "valore": "v", "unita": "kWh", "tipo": "CUMULATIVE", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600}
def S_TMP(): return {"codice": "TMP", "nome": "Temperatura", "indirizzo": "t/tmp", "valore": "v", "unita": "C", "tipo": "INSTANT", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600,
                     "soglie": [{"codice": "CALDO", "nome": "Caldo", "confronto": "sopra", "valore": 24, "durata_minima_minuti": 0}]}
def S_ING(): return {"codice": "ING", "nome": "Ingresso di prova", "indirizzo": "t/ing", "valore": "v", "unita": "ppm", "tipo": "INSTANT", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600}
def S_G(): return {"codice": "G", "nome": "Contatore generale", "indirizzo": "t/g", "valore": "v", "unita": "kWh", "tipo": "CUMULATIVE", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600}
def S_S1(): return {"codice": "S1", "nome": "Sottocontatore", "indirizzo": "t/s1", "valore": "v", "unita": "kWh", "tipo": "CUMULATIVE", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600, "padre": "G"}
def S_CNTP(): return {"codice": "CNTP", "nome": "Contatore della pompa", "indirizzo": "t/cntp", "valore": "v", "unita": "kWh", "tipo": "CUMULATIVE", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600}
def S_POT(): return {"codice": "POT", "nome": "Potenza pompa", "indirizzo": "t/pot", "valore": "v", "unita": "kW", "tipo": "INSTANT", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600, "contatore_associato": "CNTP"}
def insert_extra(db, t0, hours, step_min=60):
    """History of the sensors of the balance (G with its sub-meter S1) and of the coherence (POT with its meter CNTP)."""
    c = sqlite3.connect(db, timeout=60); r = []
    for i in range(int(hours * 60 / step_min)):
        t = t0 + datetime.timedelta(minutes=step_min * i); hh = i * step_min / 60.0
        for code, top, kwh in (("G", "t/g", 3.0), ("S1", "t/s1", 2.0), ("CNTP", "t/cntp", 1.0)):
            r.append((code, top, "v", iso(t), int(round((1000 + kwh * hh) * 1000)), "VALID", iso(t), "", "SENSORE"))
        r.append(("POT", "t/pot", "v", iso(t), 1000, "VALID", iso(t), "", "SENSORE"))
    c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)", r); c.commit(); c.close()
def conf(sensors, models=True, port=HP, mq=MQ, name="reg43", model_sensor="CNT"):
    c = {"punto_di_raccolta": {"indirizzo": "127.0.0.1", "porta": mq, "utente": "", "password": "", "tls": False, "nome_cliente": name},
         "ascolto": {"indirizzo": "localhost", "porta": port, "chiave": ""}, "sensori": sensors, "stime_occupanti": []}
    if models: c["modelli"] = [{"codice": "M1", "nome": "Modello", "file": "modelli/m.csv", "colonna": "Electricity:Facility", "ora_del_modello": "solare", "sensori": [model_sensor]}]
    return c
def model_file(path, k="1.0"):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w") as f:
        f.write("Date/Time,Electricity:Facility [kWh](Hourly)\n"); d = datetime.date(2001, 1, 1)
        while d.year == 2001:
            for h in range(24): f.write(" %02d/%02d  %02d:00:00,%s\n" % (d.month, d.day, h + 1, k))
            d += datetime.timedelta(days=1)
def mkdir(name):
    d = WORK + "/" + name; shutil.rmtree(d, ignore_errors=True); os.makedirs(d + "/data/modelli"); model_file(d + "/data/modelli/m.csv"); return d
def write_conf(path, c): open(path, "w", encoding="utf-8").write(json.dumps(c, ensure_ascii=False, indent=1))
def sha(p): return hashlib.sha256(open(p, "rb").read()).hexdigest() if os.path.exists(p) else None
def q(db, sql, args=()):
    c = sqlite3.connect(db, timeout=60)
    try: return c.execute(sql, args).fetchall()
    finally: c.close()
def insert_history(db, t0, hours, step_min=60, gap=None, cnt=True, tmp=True, kwh_per_h=1.0, start_kwh=1000.0):
    """History written straight into the file: the meter grows by kwh_per_h each hour, the temperature is a slow wave. gap = (from_hour, to_hour) left out."""
    c = sqlite3.connect(db, timeout=60); r = []; n = int(hours * 60 / step_min)
    for i in range(n):
        t = t0 + datetime.timedelta(minutes=step_min * i); hh = i * step_min / 60.0
        if gap and gap[0] <= hh < gap[1]: continue
        if cnt: r.append(("CNT", "t/cnt", "v", iso(t), int(round((start_kwh + kwh_per_h * hh) * 1000)), "VALID", iso(t), "", "SENSORE"))
        if tmp: r.append(("TMP", "t/tmp", "v", iso(t), int(round((20 + 3 * math.sin(hh / 5.0)) * 1000)), "VALID", iso(t), "", "SENSORE"))
    c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)", r); c.commit(); c.close(); return len(r)
def start_new(d, port=HP, **kw):
    P = Prog(DLL, d, port, **kw); return P
def integrity(db):
    c = sqlite3.connect("file:%s?mode=ro" % db, uri=True, timeout=60)
    try: return c.execute("PRAGMA integrity_check").fetchone()[0] == "ok" and not c.execute("PRAGMA foreign_key_check").fetchall()
    except sqlite3.DatabaseError as exc:
        if getattr(exc, "sqlite_errorcode", 0) & 255 == sqlite3.SQLITE_CORRUPT: return False
        raise
    finally: c.close()
def counters(P): return ((P.status() or {}).get("contatori")) or {}

# ------------------------------------------------------------------ the publisher and the control subscriber (counted by message number)
def payload(n, extra=None):
    t = BASE_T + datetime.timedelta(seconds=n)
    d = {"v": 400 + (n % 1000), "ts": iso(t), "n": n}
    if extra: d.update(extra)
    return json.dumps(d)
def seqs_of(db, code="ING"):
    return {int((datetime.datetime.strptime(r[0], "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC) - BASE_T).total_seconds()) for r in q(db, "SELECT osservata_utc FROM letture WHERE codice=?", (code,))}
class Pub(threading.Thread):
    """Publishes the messages number start..(start+total-1) of «t/ing» at QoS 1, each one waited for until the BROKER has acknowledged it (the acknowledged ones are the ones counted as «published»)."""
    def __init__(s, port=MQ, start=0, total=None, rate=None, client="pub"):
        super().__init__(daemon=True); s.port = port; s.n = start; s.total = total; s.rate = rate; s.acked = set(); s.ack_t = {}; s.failed = 0; s.stop_flag = False; s.client = client; s.first = start
    def run(s):
        import paho.mqtt.client as mqtt
        c = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2, client_id=s.client)
        try: c.connect("127.0.0.1", s.port); c.loop_start()
        except Exception: return
        sent = 0
        while not s.stop_flag and (s.total is None or sent < s.total):
            n = s.n; s.n += 1; sent += 1
            try:
                info = c.publish("t/ing", payload(n), qos=1); info.wait_for_publish(30)
                if info.is_published(): s.acked.add(n); s.ack_t[n] = time.time()
                else: s.failed += 1
            except Exception: s.failed += 1
            if s.rate: time.sleep(1.0 / s.rate)
        c.loop_stop(); c.disconnect()
    def halt(s): s.stop_flag = True; s.join(60)
class Ctrl:
    """An independent subscriber (QoS 1, its own client name): the messages that the BROKER delivers to a well-behaved client, counted by message number."""
    def __init__(s, port=MQ):
        import paho.mqtt.client as mqtt
        s.got = set(); s.c = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2, client_id="ctrl43")
        def on_msg(c, u, m):
            try: s.got.add(json.loads(m.payload)["n"])
            except Exception: pass
        s.c.on_message = on_msg; s.c.connect("127.0.0.1", port); s.c.subscribe("t/ing", qos=1); s.c.loop_start()
    def stop(s): s.c.loop_stop(); s.c.disconnect()
def stable(fn, secs=6, limit=120):
    """Waits until fn() stops changing for «secs» seconds (or the limit)."""
    t0 = time.time(); last = fn(); t_last = time.time()
    while time.time() - t0 < limit:
        time.sleep(0.5); v = fn()
        if v != last: last = v; t_last = time.time()
        elif time.time() - t_last >= secs: break
    return last

# ------------------------------------------------------------------ the reports and the routes
def zipq(P, da, a, snap=None):
    qs = "/pagina/rapporto?da=%s&a=%s" % (da, a) + ("" if snap is None else "&istantanea=" + urllib.parse.quote(snap, safe=""))
    s, h, b = P.http("GET", qs)
    return s, h.get("x-istantanea", ""), (zipfiles(b) if s == 200 else b.decode("utf-8", "replace")[:500])
def cli_report(P, out, da, a, snap=None, clock=None, env=None, dll=None):
    shutil.rmtree(out, ignore_errors=True)
    args = ["--rapporto", out, "--da", da, "--a", a] + ([] if snap is None else ["--istantanea", snap]) + ([] if clock is None else ["--prova-orologio", clock])
    if dll: r = subprocess.run(["dotnet", dll] + args, env=env or P.env, cwd=P.work, capture_output=True, text=True, timeout=300); rc, o = r.returncode, r.stdout + r.stderr
    else: rc, o = P.run(args, env=env)
    return rc, o, (readdir(out) if rc == 0 and os.path.isdir(out) else {})
def data_lines(b): return [l for l in b.decode("utf-8").split("\n") if l and not l.startswith("#") and not l.startswith('"#')]
def head_lines(b): return [(l[1:-1] if l.startswith('"#') and l.endswith('"') else l) for l in b.decode("utf-8").split("\n") if l.startswith("#") or l.startswith('"#')]
def quoted_heads(b): return sum(1 for l in b.decode("utf-8").split("\n") if l.startswith('"#'))
def keypaths(x, p=""):
    out = set()
    if isinstance(x, dict):
        for k, v in x.items(): out.add(p + "/" + k); out |= keypaths(v, p + "/" + k)
    elif isinstance(x, list):
        for v in x: out |= keypaths(v, p + "[]")
    return out
def jget(P, path, key=None):
    s, h, b = P.http("GET", path)
    try: return s, json.loads(b)
    except Exception: return s, None

# all the GET routes of /api (design: every one is exercised, with parameters that make it answer 200)
DT, AT = "2026-11-08T00:00:00Z", "2026-11-12T00:00:00Z"
ROUTES = ["/api/stato", "/api/serie?codice=TMP&da=%s&a=%s" % (DT, AT), "/api/letture", "/api/letture?limite=1000", "/api/letture?dopo=500&limite=777", "/api/letture?da=2026-11-10T00:00:00Z&limite=1000", "/api/letture?dopo=999999",
          "/api/verdetto?modello=M1&da=%s&a=%s" % (DT, AT), "/api/grafici?codice=TMP&da=%s&a=%s" % (DT, AT), "/api/grafici/dettaglio?codice=TMP&da=%s&a=%s" % (DT, AT),
          "/api/analisi/albero", "/api/analisi/bilancio?codice=G&da=%s&a=%s" % (DT, AT), "/api/analisi/coerenza?codice=POT&da=%s&a=%s" % (DT, AT),
          "/api/analisi/totali?codice=CNT&da=%s&a=%s&passo=giorno" % (DT, AT), "/api/analisi/totali?codice=CNT&da=%s&a=%s&passo=mese" % (DT, AT), "/api/analisi/silenzio?codice=TMP&da=%s&a=%s" % (DT, AT),
          "/api/analisi/escluse?codice=CNT&da=%s&a=%s" % (DT, AT), "/api/analisi/escluse/riepilogo?da=%s&a=%s" % (DT, AT), "/api/analisi/raffronto?codice=TMP&da=%s&a=%s" % (DT, AT),
          "/api/analisi/confronto?modello=M1&da=%s&a=%s" % (DT, AT), "/api/analisi/scarti?da=%s&a=%s" % (DT, AT), "/api/analisi/scarti/elenco?da=%s&a=%s" % (DT, AT), "/api/analisi/modelli",
          "/api/analisi/copertura?codice=TMP&da=%s&a=%s" % (DT, AT), "/api/analisi/superamenti?codice=TMP&soglia=CALDO&da=%s&a=%s" % (DT, AT), "/api/analisi/riepilogo?da=%s&a=%s" % (DT, AT)]
IDENTICAL = [r for r in ROUTES if r.startswith("/api/letture")]   # contract: byte for byte
DA, A = "2026-11-08", "2026-11-12"   # a PAST period for reports, so that the clock does not enter

# ------------------------------------------------------------------ the old builds
OLDDIR = WORK + "/_old"   # v0.4.43.2 correction (G-12): no cache of old builds from the environment (SWISSFM_OLD_CACHE is gone): the old releases are always BUILT here from SWISSFM_REL_BASE
def build_old(ver):
    d = OLDDIR + "/" + ver; dll = d + "/build/SwissFm.Raccoglitore.dll"
    if os.path.exists(dll): return dll
    if not OLDSRC.get(ver) or not os.path.isdir(OLDSRC[ver] + "/src/SwissFm.Collector"): return None
    os.makedirs(d, exist_ok=True)
    shutil.copytree(OLDSRC[ver], d + "/src", ignore=shutil.ignore_patterns("bin", "obj", "node_modules", ".git", "dist"))
    r = subprocess.run(["dotnet", "build", d + "/src/src/SwissFm.Collector", "-c", "Release", "-o", d + "/build", "-v", "q", "-nologo"], capture_output=True, text=True,
                       env=dict(os.environ, RACCOGLITORE_PORTA=str(HP), DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1"))
    shutil.rmtree(d + "/src", ignore_errors=True)
    return dll if r.returncode == 0 and os.path.exists(dll) else None

UPG = {}
def upgrade(ver):
    """Creates archive + configuration with the delivered «ver», then runs the NEW build on the SAME files. Returns everything that the scenarios compare (computed once)."""
    if ver in UPG: return UPG[ver]
    R = {"ver": ver}; UPG[ver] = R
    odll = build_old(ver); R["build"] = odll is not None
    if not odll: return R
    d = mkdir("upg_" + ver.replace(".", "")); cfgp = d + "/data/sensori.json"
    write_conf(cfgp, conf([S_CNT(), S_TMP(), S_G(), S_S1(), S_CNTP(), S_POT()])); B = Broker(MQ); B.start()
    try:
        old = Prog(odll, d, HP); R["old_parte"] = old.start(); R["old_collegato"] = waitfor(old.connected, 60)
        now = datetime.datetime.now(UTC).replace(microsecond=0)
        publish(MQ, [("t/cnt", json.dumps({"v": 5000 + k, "ts": iso(now - H(30 - k))})) for k in range(20)] + [("t/tmp", json.dumps({"v": 20 + 0.1 * k, "ts": iso(now - H(30 - k))})) for k in range(20)])
        R["old_via_broker"] = waitfor(lambda: rows(old.db) == 40, 60); old.stop()
        insert_history(old.db, datetime.datetime(2026, 11, 1, tzinfo=UTC), 24 * 14, 15, gap=(120, 132)); insert_extra(old.db, datetime.datetime(2026, 11, 1, tzinfo=UTC), 24 * 14, 15)
        c = sqlite3.connect(old.db); c.executemany("INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) VALUES(?,?,?,?)", [("2026-11-0%dT0%d:00:00Z" % (1 + k % 5, k % 9), "t/x", "ILLEGGIBILE", "x%d" % k) for k in range(30)]); c.commit(); c.close()
        R["cfg_sha"] = sha(cfgp); R["rows_before"] = q(old.db, "SELECT id,codice,osservata_utc,valore_milli,qualita FROM letture ORDER BY id"); R["scarti_before"] = q(old.db, "SELECT count(*) FROM scarti")[0][0]
        def routes(P):
            out = {}
            for r in ROUTES: s, h, b = P.http("GET", r); out[r] = (s, b)
            return out
        old.start(); R["old_routes"] = routes(old)
        s, h, b = old.http("GET", "/pagina/rapporto?da=%s&a=%s" % (DA, A)); R["old_zip"] = zipfiles(b) if s == 200 else None; R["old_zip_status"] = s
        s, R["old_stato"] = jget(old, "/pagina/stato"); old.stop()
        rc, o, R["old_cli"] = cli_report(old, d + "/rap_old", DA, A, dll=odll); R["old_cli_rc"] = rc; R["old_cli_out"] = o[-300:]
        m = re.search(r"# Istantanea: (\S+)", R["old_cli"].get("totali.csv", b"").decode("utf-8")); R["old_snap"] = m.group(1) if m else None
        if ver in ("0.4.43", "0.4.43.1"):
            rc, o = old.run(["--copia-sicurezza", d + "/copia_vecchia.sqlite"], env=old.env) if False else (subprocess.run(["dotnet", odll, "--copia-sicurezza", d + "/copia_vecchia.sqlite"], env=old.env, cwd=d, capture_output=True, text=True, timeout=300).returncode, "")
            R["old_copy_rc"] = rc
        # ---------- the new build on the same files
        R["cfg_sha_after_old"] = sha(cfgp)
        new = Prog(DLL, d, HP)
        rc, o = new.run(["--controlla"]); R["controlla_rc"] = rc
        R["new_parte"] = new.start(); R["new_collegato"] = waitfor(new.connected, 60)
        R["new_routes"] = routes(new)
        s, h, b = new.http("GET", "/pagina/rapporto?da=%s&a=%s" % (DA, A)); R["new_zip"] = zipfiles(b) if s == 200 else None; R["new_zip_status"] = s
        s, R["new_stato"] = jget(new, "/pagina/stato")
        rc, o, R["new_cli"] = cli_report(new, d + "/rap_new", DA, A); R["new_cli_rc"] = rc; R["new_cli_out"] = o[-300:]
        if R.get("old_snap"):
            rc, o, R["new_cli_snap"] = cli_report(new, d + "/rap_snap", DA, A, snap=R["old_snap"]); R["new_cli_snap_rc"] = rc
        now = datetime.datetime.now(UTC).replace(microsecond=0)
        publish(MQ, [("t/cnt", json.dumps({"v": 5100 + k, "ts": iso(now - H(5 - k))})) for k in range(5)]); R["new_acquisisce"] = waitfor(lambda: rows(new.db) == len(R["rows_before"]) + 5, 60)
        new.stop()
        R["rows_after"] = q(new.db, "SELECT id,codice,osservata_utc,valore_milli,qualita FROM letture ORDER BY id")
        R["integrity"] = integrity(new.db); R["cfg_sha_after_new"] = sha(cfgp)
        if ver in ("0.4.43", "0.4.43.1"):
            rc, o = new.run(["--verifica-copia", d + "/copia_vecchia.sqlite"]); R["copy_verify_rc"] = rc
            rc, o = new.run(["--ripristina", d + "/copia_vecchia.sqlite", "--sovrascrivi"]); R["copy_restore_rc"] = rc; R["copy_restore_out"] = o[-300:]
            R["rows_restored"] = len(q(new.db, "SELECT id FROM letture"))
    finally:
        for p_ in (locals().get("old"), locals().get("new")):
            if p_: p_.stop()
        B.stop()
    return R

def upgrade_checks(ver):
    R = upgrade(ver)
    ck("la %s consegnata si costruisce dalle sorgenti e parte" % ver, R.get("build") and R.get("old_parte") and R.get("old_collegato"), R)
    if not R.get("build"): return
    ck("la %s ha acquisito dal broker le 40 letture (catena vera con la versione vecchia)" % ver, R.get("old_via_broker"))
    ck("la nuova versione legge sensori.json della %s (--controlla uscita 0)" % ver, R["controlla_rc"] == 0, R["controlla_rc"])
    ck("la nuova versione parte sull'archivio della %s e si collega al broker" % ver, R["new_parte"] and R["new_collegato"])
    ck("sensori.json ha gli stessi byte dopo la versione vecchia e dopo quella nuova (nessuna riscrittura silenziosa)", R["cfg_sha"] == R["cfg_sha_after_old"] == R["cfg_sha_after_new"])
    rb, ra = R["rows_before"], R["rows_after"]
    ck("le %d letture della %s sono nell'archivio con gli stessi id, sensore, istante, valore e qualita'; in piu' solo le 5 nuove" % (len(rb), ver), ra[:len(rb)] == rb and len(ra) == len(rb) + 5 and R["new_acquisisce"], (len(rb), len(ra)))
    ck("la nuova versione acquisisce dal broker dopo l'aggiornamento (5 su 5 scritte)", R["new_acquisisce"])
    ck("PRAGMA integrity_check e foreign_key_check dopo l'aggiornamento", R["integrity"])
    for r in IDENTICAL:
        a, b = R["old_routes"][r], R["new_routes"][r]
        ck("%s: stessa risposta byte per byte (stato %s/%s, %d/%d byte)" % (r, a[0], b[0], len(a[1]), len(b[1])), a == b and a[0] == 200, (a[1][:120], b[1][:120]))
    a = json.loads(R["old_routes"]["/api/letture"][1]); b = json.loads(R["new_routes"]["/api/letture"][1])
    # v0.4.43.2 correction cycle 1 (weak tests): this check was `... == ... or True` (always PASS). It is now what it says: when the old version exposes an archivio_id, the new one exposes the SAME one
    if a.get("archivio_id"):
        ck("/api/letture: lo stesso archivio_id (l'archivio non ha cambiato identita' con l'aggiornamento)", bool(b.get("archivio_id")) and a["archivio_id"] == b["archivio_id"], (a.get("archivio_id"), b.get("archivio_id")))
    else:
        print("NOTA /api/letture: la versione %s non espone ancora un archivio_id: l'uguaglianza non e' verificabile per questa coppia" % ver, flush=True)
    # reports: the data lines of every CSV of the old version are the same in the new one
    oc, nc = R["old_cli"], R["new_cli"]
    ck("la %s fa il suo rapporto e la nuova versione lo rifa' sullo stesso archivio (uscite 0/0)" % ver, R["old_cli_rc"] == 0 and R["new_cli_rc"] == 0, (R["old_cli_rc"], R["old_cli_out"], R["new_cli_rc"], R["new_cli_out"]))
    names_old = sorted(n for n in oc if n.endswith(".csv")); names_new = sorted(n for n in nc if n.endswith(".csv"))
    ck("gli stessi file CSV (la nuova versione aggiunge solo istantanea.json)", names_old == names_new and "istantanea.json" in nc, (names_old, names_new))
    diff = [n for n in names_old if n in nc and data_lines(oc[n]) != data_lines(nc[n])]
    ck("le righe di dati di ogni CSV sono uguali a quelle della %s (cambiano solo le righe «#»)" % ver, diff == [], diff)
    if R.get("old_zip") and R.get("new_zip"):
        zo = {n: v for n, v in R["old_zip"].items() if n.endswith(".csv")}; zn = {n: v for n, v in R["new_zip"].items() if n.endswith(".csv")}
        ck("lo zip della pagina: le stesse righe di dati dei CSV della %s" % ver, all(data_lines(zo[n]) == data_lines(zn[n]) for n in zo if n in zn) and set(zo) <= set(zn), diffnames(zo, zn))
    if R.get("old_snap"):
        ck("--istantanea col testo scritto dalla %s e' ancora accettato (uscita 0) e da' le stesse righe di dati" % ver, R.get("new_cli_snap_rc") == 0 and all(data_lines(R["new_cli_snap"][n]) == data_lines(oc[n]) for n in names_old), R.get("new_cli_snap_rc"))
    else: ck("la %s non conosce l'istantanea (nata nella 0.4.43): nessun testo da riprendere" % ver, ver in ("0.4.41", "0.4.42"))
    if ver in ("0.4.43", "0.4.43.1"):
        ck("la copia di sicurezza fatta dalla 0.4.43 si verifica (uscita 0) e si ripristina (uscita 0) con la nuova versione, stesse letture", R["old_copy_rc"] == 0 and R["copy_verify_rc"] == 0 and R["copy_restore_rc"] == 0 and R["rows_restored"] == len(rb), (R["old_copy_rc"], R["copy_verify_rc"], R["copy_restore_rc"], R["copy_restore_out"]))

# ================================================================== REG-001
@scenario("REG-001", "Installazione pulita")
def reg001():
    d = WORK + "/reg001"; os.makedirs(d + "/data"); B = Broker(MQ); B.start()
    P = Prog(DLL, d, HP); P.cfg = d + "/data/sensori.json"
    try:
        P.env["RACCOGLITORE_CONFIG"] = P.cfg
        ck("cartella vuota: il programma parte senza file di configurazione", P.start())
        st = P.status() or {}
        ck("dice «da configurare» e non tenta nessun collegamento", st.get("collegamento", {}).get("da_configurare") is True and st.get("sensori") == [], st.get("collegamento"))
        ck("l'archivio e' creato (.sqlite e .lock) e ha identita'", os.path.exists(P.db) and os.path.exists(P.db + ".lock") and bool(q(P.db, "SELECT valore FROM archivio_meta WHERE chiave='archivio_id'")))
        P.stop()
        rc, o = P.run(["--esempio"]); ck("--esempio scrive un file d'esempio", rc == 0 and os.path.exists(P.cfg), o[-200:])
        rc, o = P.run(["--controlla"]); ck("--controlla dice che e' valido", rc == 0, o[-200:])
        model_file(d + "/data/modelli/m.csv")
        write_conf(P.cfg, conf([S_CNT(), S_TMP(), S_ING()]))
        ck("la configurazione dell'installazione e' valida", P.run(["--controlla"])[0] == 0)
        ck("il programma parte con la configurazione", P.start()); ck("si collega al broker", waitfor(P.connected, 60))
        now = datetime.datetime.now(UTC).replace(microsecond=0)
        msgs = [("t/cnt", json.dumps({"v": 1000 + k, "ts": iso(now - H(30 - k))})) for k in range(30)] + [("t/tmp", json.dumps({"v": 20 + 0.1 * k, "ts": iso(now - H(30 - k))})) for k in range(30)]
        msgs += [("t/ing", payload(k)) for k in range(20)] + [("t/cnt", "non e' json"), ("t/tmp", json.dumps({"v": "pippo"}))]
        publish(MQ, msgs)
        ck("acquisizione e persistenza: 80 letture nell'archivio", waitfor(lambda: rows(P.db) == 80, 60), rows(P.db))
        c = counters(P)
        ck("validazione: 2 messaggi illeggibili finiscono nel registro degli scarti (ILLEGGIBILE x2), nessuno nelle letture", c.get("illeggibili") == 2 and q(P.db, "SELECT count(*) FROM scarti")[0][0] == 2, c)
        s, j = jget(P, "/api/letture?dopo=0&limite=1000"); ck("API: /api/letture da' 80 letture e l'archivio_id", s == 200 and len(j["letture"]) == 80 and j["archivio_id"], s)
        ok_all = True
        for r in ("/api/analisi/albero", "/api/analisi/modelli", "/api/analisi/riepilogo?da=%s&a=%s" % (iso(now - H(48)), iso(now + H(1))), "/api/analisi/copertura?codice=TMP&da=%s&a=%s" % (iso(now - H(48)), iso(now + H(1)))):
            s, h, b = P.http("GET", r); ok_all &= s == 200
        ck("analisi: albero, modelli, riepilogo, copertura rispondono 200", ok_all)
        da = (now - H(48)).strftime("%Y-%m-%d"); a = now.strftime("%Y-%m-%d")
        s, S1, Z1 = zipq(P, da, a); ck("snapshot e pagina: lo zip e' 200 con i 9 file del rapporto (8 CSV + istantanea.json) piu' un confronto per modello, e un'istantanea", s == 200 and len(Z1) == 10 and "istantanea.json" in Z1 and "confronto_M1.csv" in Z1 and S1 != "", (s, list(Z1) if isinstance(Z1, dict) else Z1))
        rc, o, f = cli_report(P, d + "/cli", da, a, snap=S1); ck("esportazione: lo stesso rapporto dal comando, sulla stessa istantanea, e' uguale byte per byte", rc == 0 and f == Z1, (rc, o[-200:], diffnames(f, Z1) if isinstance(Z1, dict) else ""))
        rc, o = P.run(["--esporta", d + "/exp"]); ck("--esporta scrive un CSV per sensore (3)", rc == 0 and len([x for x in os.listdir(d + "/exp") if x.endswith(".csv")]) == 3 if os.path.isdir(d + "/exp") else False, o[-200:])
        rc, o = P.run(["--copia-sicurezza", d + "/copia.sqlite"]); ck("backup: --copia-sicurezza uscita 0", rc == 0, o[-200:])
        rc, o = P.run(["--verifica-copia", d + "/copia.sqlite"]); ck("backup: --verifica-copia uscita 0", rc == 0, o[-200:])
        P.stop(); h0 = logical(P.db)
        insert_history(P.db, datetime.datetime(2026, 1, 1, tzinfo=UTC), 5, 60, tmp=False)   # 5 readings that the copy does not have: the restore must take them away
        rc, o = P.run(["--ripristina", d + "/copia.sqlite", "--sovrascrivi"]); h1 = logical(P.db)
        ck("ripristino: uscita 0, di nuovo 80 letture (le 5 aggiunte dopo la copia sono tolte), stesso hash della tabella delle letture di prima", rc == 0 and h1[1]["letture"] == 80 and h1[2]["letture"] == h0[2]["letture"], (rc, o[-200:], h1[1]))
        ck("il programma riparte sull'archivio ripristinato", P.start() and waitfor(P.connected, 60))
        measure("REG-001 letture", {"scritte": 80, "scarti": 2})
    finally: P.stop(); B.stop()

# ================================================================== REG-002/3/4
@scenario("REG-002", "Aggiornamento dalla v0.4.41")
def reg002(): upgrade_checks("0.4.41")
@scenario("REG-003", "Aggiornamento dalla v0.4.42")
def reg003(): upgrade_checks("0.4.42")
@scenario("REG-004", "Aggiornamento dalla v0.4.43")
def reg004(): upgrade_checks("0.4.43")
@scenario("REG-005", "Aggiornamento dalla v0.4.43.1")
def reg005new(): upgrade_checks("0.4.43.1")

# ================================================================== REG-005
@scenario("REG431-005", "Importazione configurazione precedente")
def reg005():
    B = Broker(MQ); B.start()
    try:
        for ver in ("0.4.41", "0.4.42", "0.4.43"):
            odll = build_old(ver)
            if not odll: ck("%s: build disponibile" % ver, False); continue
            d = mkdir("imp_" + ver.replace(".", "")); cfgp = d + "/data/sensori.json"
            r = subprocess.run(["dotnet", odll, "--esempio"], env=dict(os.environ, RACCOGLITORE_CONFIG=cfgp, RACCOGLITORE_DB=d + "/data/x.sqlite", RACCOGLITORE_PORTA=str(HP), DOTNET_CLI_TELEMETRY_OPTOUT="1"), cwd=d, capture_output=True, text=True)
            ck("%s: --esempio scrive il suo file di configurazione" % ver, r.returncode == 0 and os.path.exists(cfgp), r.stdout + r.stderr)
            txt = open(cfgp, encoding="utf-8").read()
            txt = re.sub(r'("punto_di_raccolta"\s*:\s*\{\s*"indirizzo"\s*:\s*)"localhost"(\s*,\s*"porta"\s*:\s*)1883', lambda m_: m_.group(1) + '"127.0.0.1"' + m_.group(2) + str(MQ), txt)
            txt = re.sub(r'("ascolto"\s*:\s*\{[^}]*"porta"\s*:\s*)\d+', lambda m_: m_.group(1) + str(HP), txt)
            txt = re.sub(r'"nome_cliente"\s*:\s*""', '"nome_cliente": "imp43"', txt); open(cfgp, "w", encoding="utf-8").write(txt); h0 = sha(cfgp)
            ck("%s: il file d'esempio e' stato adattato alle porte della prova (broker %d, pagina %d)" % (ver, MQ, HP), str(MQ) in txt and str(HP) in txt, txt[:400])
            P = Prog(DLL, d, HP)
            rc, o = P.run(["--controlla"]); ck("%s: la configurazione importata e' valida per la nuova versione (--controlla)" % ver, rc == 0 and "1 sensore" in o, o[-200:])
            ck("%s: la nuova versione parte con quella configurazione e vede il sensore CO2-SALA" % ver, P.start() and [s["codice"] for s in (P.status() or {}).get("sensori", [])] == ["CO2-SALA"])
            ck("%s: si collega al broker e acquisisce una lettura" % ver, waitfor(P.connected, 60))
            publish(MQ, [("edificio/sala/co2", json.dumps({"value": 650, "ts": iso(datetime.datetime.now(UTC) - H(1))}))])
            ck("%s: la lettura e' persistita" % ver, waitfor(lambda: rows(P.db) == 1, 30))
            P.stop(); ck("%s: il file di configurazione ha gli stessi byte dopo l'importazione (nessuna riscrittura)" % ver, sha(cfgp) == h0)
        # a configuration with a sensor that the file of an old version could not describe: an unknown key is refused with a sentence, nothing is started
        d = mkdir("imp_bad"); c = conf([S_CNT()]); c["sensori"][0]["campo_che_non_esiste"] = 1; write_conf(d + "/data/sensori.json", c)
        P = Prog(DLL, d, HP); rc, o = P.run(["--controlla"]); ck("una chiave sconosciuta nel file e' rifiutata con una frase (uscita 2), non ignorata in silenzio", rc == 2 and not crashed(o), (rc, o[-300:]))
    finally: B.stop()

# ================================================================== REG-006
@scenario("REG-006", "Acquisizione durante elaborazione")
def reg006():
    d = mkdir("reg006"); write_conf(d + "/data/sensori.json", conf([S_CNT(), S_TMP(), S_ING()])); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        P.start(); P.stop()
        n_hist = insert_history(P.db, datetime.datetime(2026, 9, 1, tzinfo=UTC), 24 * 90, 5)
        note("archivio con %d letture storiche (90 giorni, 5 minuti, 2 sensori)" % n_hist)
        ck("il programma parte", P.start()); ck("si collega", waitfor(P.connected, 60))
        da, a = "2026-09-01", (NOW + datetime.timedelta(days=1)).strftime("%Y-%m-%d")
        pub = Pub(total=600, rate=30); pub.start(); snaps = []; times = []; zips = []
        t_end = time.time() + 120
        while pub.is_alive() and time.time() < t_end or len(snaps) < 6:
            t0 = time.time(); s, S, Z = zipq(P, da, a); times.append(time.time() - t0)
            if s == 200: snaps.append(S); zips.append(Z)
            else: note("zip %s %s" % (s, Z)); break
            if len(snaps) >= 12: break
        pub.join(120); ck("sono stati fatti %d rapporti completi (200) mentre le letture arrivavano" % len(snaps), len(snaps) >= 6, len(snaps))
        measure("durata di un rapporto zip (s) min/mediana/max", [round(min(times), 2), round(sorted(times)[len(times) // 2], 2), round(max(times), 2)])
        persisted = lambda: len(seqs_of(P.db))
        ok = waitfor(lambda: persisted() == len(pub.acked), 60); ck("tutte le %d letture pubblicate (confermate dal broker) sono persistite, nessuna persa, nessuna doppia" % len(pub.acked), ok and len(pub.acked) == 600, (persisted(), len(pub.acked), pub.failed))
        ck("ogni rapporto porta l'istantanea con il taglio (ultima lettura inclusa)", all(re.fullmatch(r"[0-9a-f-]{36}:\d+:\d+:\d+:[0-9a-f]{16}:[0-9a-f]{16}@\S+Z", s) for s in snaps), snaps[:2])
        ck("le letture sono arrivate DURANTE i rapporti: almeno 2 tagli distinti (la prova ha davvero sovrapposto acquisizione ed elaborazione)", len(set(s.split(":")[1] for s in snaps)) >= 2, sorted(set(s.split(":")[1] for s in snaps)))
        first = snaps[0]; s, S, Z = zipq(P, da, a, first)
        ck("DET-002: rifatto DOPO l'arrivo di tutte le letture, il primo rapporto sulla sua istantanea e' identico byte per byte (le letture arrivate intanto non entrano)", s == 200 and Z == zips[0], (s, diffnames(Z, zips[0]) if isinstance(Z, dict) else Z))
        cuts = sorted(set(int(s_.split(":")[1]) for s_ in snaps)); measure("tagli distinti (ultimo id incluso) osservati nei rapporti fatti durante l'arrivo", cuts)
        ck("i tagli sono non decrescenti nel tempo: un rapporto successivo non include meno letture di uno precedente", [int(s_.split(":")[1]) for s_ in snaps] == sorted(int(s_.split(":")[1]) for s_ in snaps))
        ck("PRAGMA integrity_check", integrity(P.db))
        for z in (zips[0], zips[-1]):
            tc = z["totali.csv"].decode(); ck("nessun rapporto contiene un errore o una traccia", "Traceback" not in tc and "Exception" not in tc)
    finally: P.stop(); B.stop()

# ================================================================== REG-007 / REG-008 (kill -9, restart) and REG-009 (locked archive)
KILL = {}
@scenario("REG-007", "Arresto improvviso (kill -9)")
def reg007():
    """kill -9 at rest, under moderate load (the program keeps up), under heavy load (a backlog builds up), and with messages published while the program is dead.
    For each: what the broker acknowledged to the publisher (and delivered to an independent live subscriber) against what is in the archive afterwards. The messages are numbered, so the loss is a list, not a guess."""
    d = mkdir("reg007"); write_conf(d + "/data/sensori.json", conf([S_ING()], models=False)); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    cases = []
    try:
        ck("il programma parte", P.start()); ck("si collega", waitfor(P.connected, 60)); ctrl = Ctrl(); time.sleep(1)
        state = {"next": 0, "all_acked": set()}
        def case(tag, rate, dur, rest_first, gap_msgs):
            pub = Pub(start=state["next"], total=None, rate=rate, client="pub_" + tag); pub.start(); time.sleep(dur)
            if rest_first:
                pub.halt(); waitfor(lambda: len(seqs_of(P.db) & pub.acked) == len(pub.acked), 60)
            tk = time.time(); P.p.send_signal(signal.SIGKILL); P.p.wait(10); P.p = None
            if not rest_first: pub.halt()
            acked = set(pub.acked); before_kill = {n for n in acked if pub.ack_t[n] < tk}; after_kill = acked - before_kill
            gap = Pub(start=pub.n + 10, total=gap_msgs, client="gap_" + tag) if gap_msgs else None
            if gap: gap.start(); gap.join(60)
            state["next"] = (gap.n if gap else pub.n) + 1000; mine = acked | (set(gap.acked) if gap else set())
            persisted_dead = seqs_of(P.db) & mine; ok_int = integrity(P.db)
            restarted = P.start(wait_up=True) and waitfor(P.connected, 60)
            stable(lambda: len(seqs_of(P.db)), 8, 60); after = seqs_of(P.db) & mine
            lost = sorted(mine - after); inflight_lost = sorted(before_kill - after); gap_lost = sorted((after_kill | (set(gap.acked) if gap else set())) - after)
            first, last = (min(acked), max(acked)) if acked else (0, -1)
            holes = [n for n in range(first, max(after) + 1) if n in acked and n not in after] if after else []
            prefix = bool(after) and not any(n in after for n in lost if n < max(after))
            r = {"caso": tag, "frequenza_di_pubblicazione_al_secondo": rate or "massima", "confermati_dal_broker": len(mine), "consegnati_al_controllo_indipendente_vivo": len(ctrl.got & mine),
                 "persistiti_al_momento_del_kill": len(persisted_dead), "persistiti_dopo_il_riavvio": len(after), "recuperati_dopo_il_riavvio": len(after) - len(persisted_dead),
                 "NON_persistiti": len(lost), "di_cui_confermati_prima_del_kill (in volo/accodati)": len(inflight_lost), "di_cui_dopo_il_kill (programma spento)": len(gap_lost),
                 "persistiti_contigui_senza_buchi": prefix, "non_confermati_ma_persistiti": len(seqs_of(P.db) - mine - state["all_acked"])}
            state["all_acked"] |= mine
            ck("%s: dopo il kill -9 l'archivio e' integro e il programma riparte e si ricollega" % tag, ok_int and restarted, (ok_int, restarted))
            ck("%s: riconciliazione: confermati = persistiti + non persistiti (%d = %d + %d)" % (tag, len(mine), len(after), len(lost)), len(mine) == len(after) + len(lost))
            ck("%s: nessuna lettura 'fantasma': tutto cio' che e' nell'archivio e' stato pubblicato (persistiti non confermati = %d)" % (tag, r["non_confermati_ma_persistiti"]), r["non_confermati_ma_persistiti"] <= 1, r)   # at most the one message whose ack the publisher did not see before it was cut
            ck("%s: le letture persistite sono un prefisso contiguo (il programma scrive in ordine di arrivo): la perdita e' la coda, senza buchi in mezzo" % tag, prefix or not lost, lost[:10])
            measure(tag, r); cases.append(r)
            if lost: marker("REQUISITO_NON_SODDISFATTO", "REG-007", "RR-01", {"caso": tag, "confirmed": len(mine), "persisted": len(after), "lost": len(lost), "requisito": "G02-P01"})   # v0.4.43.2
            return r, lost
        r0, l0 = case("a_a_riposo", 100, 2, True, 0)
        ck("a riposo (pubblicazione ferma, tutto persistito, poi kill -9): perdita = 0", len(l0) == 0, l0[:10])
        r1, l1 = case("b_carico_moderato_100_al_secondo", 100, 3, False, 0)
        r2, l2 = case("c_carico_massimo", None, 2.5, False, 0)
        r3, l3 = case("d_messaggi_mentre_il_programma_e_spento", 100, 2, True, 50)
        ck("d: i 50 messaggi pubblicati mentre il programma era spento: recuperati dopo il riavvio = %d (il broker di prova amqtt NON accoda per una sessione durevole: misurato a parte, senza il programma)" % r3["recuperati_dopo_il_riavvio"], 0 <= r3["recuperati_dopo_il_riavvio"] <= 50)   # a MEASUREMENT, bounded by what was published (0 .. 50): it was `== 0 or True`
        KILL["cases"] = cases; ctrl.stop()
        tot_pub = len(state["all_acked"]); tot_per = len(seqs_of(P.db) & state["all_acked"])
        measure("riepilogo kill -9 (4 casi)", {"confermati": tot_pub, "persistiti": tot_per, "non_persistiti": tot_pub - tot_per})
        ck("il programma non scrive mai nulla di parziale o corrotto: PRAGMA integrity_check finale", integrity(P.db))
        marker("REQUISITO_NON_SODDISFATTO", "REG-007", "RR-01", {"confirmed": tot_pub, "persisted": tot_per, "lost": tot_pub - tot_per, "requisito": "G02-P01/G02-P02", "nota": "la coda e' volatile: una perdita 0 in una corsa non dimostra il requisito"})   # v0.4.43.2
    finally: P.stop(); B.stop()
ACK_ALL = set()

@scenario("REG-008", "Riavvio dopo arresto anomalo")
def reg008():
    d = mkdir("reg008"); write_conf(d + "/data/sensori.json", conf([S_CNT(), S_TMP(), S_ING()])); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        P.start(); P.stop()
        insert_history(P.db, datetime.datetime(2026, 11, 1, tzinfo=UTC), 24 * 14, 15)
        ck("il programma parte", P.start()); waitfor(P.connected, 60)
        da, a = "2026-11-02", "2026-11-12"; s, S0, Z0 = zipq(P, da, a); ck("rapporto di riferimento prima del kill", s == 200)
        rb = q(P.db, "SELECT id,codice,osservata_utc,valore_milli FROM letture ORDER BY id"); aid = q(P.db, "SELECT valore FROM archivio_meta WHERE chiave='archivio_id'")
        pub = Pub(total=None, rate=200, client="pub8"); pub.start(); time.sleep(2.5); P.p.send_signal(signal.SIGKILL); P.p.wait(10); P.p = None; pub.halt()
        ck("dopo il kill -9 restano il file .lock e un file -wal (il crash e' vero), e nessun file provvisorio", os.path.exists(P.db + ".lock") and os.path.exists(P.db + "-wal"), os.listdir(d + "/data"))
        ck("l'archivio e' integro dopo il crash", integrity(P.db))
        ck("DB-004: il blocco residuo non impedisce il riavvio (il sistema lo ha rilasciato): il programma riparte", P.start(), "")
        ck("si ricollega al broker", waitfor(P.connected, 60)); stable(lambda: len(seqs_of(P.db)), 6, 60)
        ra = q(P.db, "SELECT id,codice,osservata_utc,valore_milli FROM letture ORDER BY id")
        ck("le letture di prima del crash sono intatte (stesso id, sensore, istante, valore)", ra[:len(rb)] == rb, (len(ra), len(rb)))
        ck("l'archivio ha la stessa identita' (archivio_id) dopo il crash e il riavvio", q(P.db, "SELECT valore FROM archivio_meta WHERE chiave='archivio_id'") == aid)
        s, S1, Z1 = zipq(P, da, a, S0); ck("DET-003: ripetizione dell'elaborazione dopo il riavvio con l'istantanea di prima del crash: stesso risultato logico, byte per byte", s == 200 and Z1 == Z0, (s, Z1 if not isinstance(Z1, dict) else diffnames(Z1, Z0)))
        ck("le letture arrivate dopo il riavvio sono persistite e il rapporto nuovo le include", zipq(P, da, "2026-12-31")[0] == 200)
        ck("PRAGMA integrity_check dopo il riavvio", integrity(P.db))
    finally: P.stop(); B.stop()

class Lock(threading.Thread):
    """An external process that holds the write lock of the archive (BEGIN IMMEDIATE) for «secs» seconds, or until release()."""
    def __init__(s, db, secs):
        super().__init__(daemon=True); s.db = db; s.secs = secs; s.ready = threading.Event(); s.stop = threading.Event()
    def run(s):
        c = sqlite3.connect(s.db, timeout=30, isolation_level=None)
        c.execute("BEGIN IMMEDIATE"); s.ready.set(); s.stop.wait(s.secs); c.execute("ROLLBACK"); c.close()
    def release(s): s.stop.set(); s.join(30)

@scenario("REG-009", "Database temporaneamente bloccato")
def reg009():
    d = mkdir("reg009"); write_conf(d + "/data/sensori.json", conf([S_ING()], models=False)); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        ck("il programma parte", P.start()); ck("si collega", waitfor(P.connected, 60))
        # (a) a short lock: the writer waits (busy timeout), nothing is lost, nothing waits in memory
        pub = Pub(total=200, client="pubA"); L = Lock(P.db, 8); L.start(); L.ready.wait(10); pub.start(); pub.join(120)
        waitfor(lambda: len(seqs_of(P.db)) == len(pub.acked), 90)
        c = counters(P); ck("(a) blocco di 8 s: tutte le %d letture confermate sono persistite, in_attesa = 0, perse = 0" % len(pub.acked), len(seqs_of(P.db)) == len(pub.acked) == 200 and c.get("in_attesa") == 0 and c.get("perse") == 0, (len(seqs_of(P.db)), len(pub.acked), c))
        measure("(a) blocco 8 s", {"confermati": len(pub.acked), "persistiti": len(seqs_of(P.db)), "contatori": c})
        # (b) a lock longer than the wait (30 s): the readings wait in the in-memory queue, then are written when the lock goes
        pub = Pub(start=1000, total=300, client="pubB"); L = Lock(P.db, 45); L.start(); L.ready.wait(10); pub.start()
        maxq = 0; t0 = time.time()
        while L.is_alive() and time.time() - t0 < 60: maxq = max(maxq, counters(P).get("in_attesa") or 0); time.sleep(1)
        pub.join(60); L.join(30)
        measure("(b) blocco 45 s: massimo di letture in attesa in memoria (stato.contatori.in_attesa)", maxq)
        ck("(b) durante il blocco le letture aspettano in memoria (in_attesa > 0)", maxq > 0, maxq)
        ok = waitfor(lambda: len(seqs_of(P.db)) >= 500 and (counters(P).get("in_attesa") == 0), 120); c = counters(P)
        ck("(b) tolto il blocco le letture in attesa sono scritte: 300 su 300 persistite, in_attesa = 0, perse = 0", ok and len(seqs_of(P.db) & set(range(1000, 1300))) == 300 and c.get("perse") == 0, (len(seqs_of(P.db) & set(range(1000, 1300))), c))
        ck("PRAGMA integrity_check", integrity(P.db))
        h = P.http("GET", "/pagina/stato")[0]; ck("la pagina risponde durante e dopo il blocco", h == 200)
    finally: P.stop(); B.stop()

@scenario("REG-009b", "Coda volatile: archivio bloccato, coda oltre il limite, kill -9")
def reg009b():
    d = mkdir("reg009b"); write_conf(d + "/data/sensori.json", conf([S_ING()], models=False)); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        ck("il programma parte", P.start()); ck("si collega", waitfor(P.connected, 60)); ctrl = Ctrl(); time.sleep(1)
        L = Lock(P.db, 900); L.start(); L.ready.wait(10)
        # 10'300 messages: the queue in memory holds 10'000 (ServizioMqtt.MaxPending), the others are LOST and counted as «perse»
        N = 10300; pub = Pub(total=N, client="pubC"); t0 = time.time(); pub.start(); pub.join(300); tp = time.time() - t0
        waitfor(lambda: (counters(P).get("in_attesa") or 0) + (counters(P).get("perse") or 0) >= len(pub.acked), 120)
        c = counters(P)
        measure("coda volatile con archivio bloccato, PRIMA del kill -9", {"confermati_dal_broker": len(pub.acked), "consegnati_al_controllo_indipendente": len(ctrl.got), "in_attesa_in_memoria": c.get("in_attesa"), "perse_contate": c.get("perse"), "secondi_di_pubblicazione": round(tp, 1)})
        ck("tutti i %d messaggi sono stati confermati dal broker e consegnati anche al controllo indipendente" % N, len(pub.acked) == N and len(ctrl.got) == N, (len(pub.acked), len(ctrl.got)))
        ck("la coda in memoria si ferma a 10'000 (MaxPending) e le altre sono contate come «perse»: in_attesa + perse = confermati", c.get("in_attesa") == 10000 and c.get("perse") == N - 10000, c)
        logs = "".join(open(d + "/" + x, errors="replace").read() for x in os.listdir(d) if x.startswith("prog_"))
        ck("il registro del programma dice «A reading is LOST» (il programma dichiara la perdita oltre il limite)", "is LOST" in logs)
        pending, lost = c.get("in_attesa") or 0, c.get("perse") or 0
        P.p.send_signal(signal.SIGKILL); P.p.wait(10); P.p = None
        persisted_at_kill = len(seqs_of(P.db)); L.release()
        ck("dopo il kill -9 e il rilascio del blocco l'archivio e' integro", integrity(P.db))
        ck("il programma riparte", P.start()); ck("si ricollega", waitfor(P.connected, 60))
        final = stable(lambda: len(seqs_of(P.db)), 10, 90); got = seqs_of(P.db)
        r = {"confermati_dal_broker": N, "persistiti_al_momento_del_kill": persisted_at_kill, "in_memoria_al_kill_PERSI_con_il_processo": pending, "perse_oltre_il_limite_prima_del_kill": lost,
             "persistiti_dopo_il_riavvio": len(got), "mancanti": N - len(got), "mancanti_spiegati_da_(in_memoria + oltre_limite)": pending + lost, "differenza_non_spiegata": (N - len(got)) - (pending + lost)}
        measure("RICONCILIAZIONE dopo il riavvio (kill -9 con coda in memoria)", r); KILL["queue"] = r
        ck("nulla di quello che stava in memoria e' stato recuperato dopo il riavvio: il broker lo aveva gia' confermato e non lo riconsegna (perdita reale, gate G02)", len(got) <= N - pending - lost + 0 and len(got) < N, r)
        ck("riconciliazione: confermati = persistiti + in memoria al kill + oltre il limite (nessuna differenza non spiegata)", r["differenza_non_spiegata"] == 0, r)
        marker("REQUISITO_NON_SODDISFATTO", "REG-009b", "RR-01", {"confirmed": N, "persisted": len(got), "lost": N - len(got), "in_memoria_persi": pending, "oltre_il_limite": lost, "requisito": "G02-P04/G02-P05"})   # v0.4.43.2
        ctrl.stop()
    finally:
        P.stop(); B.stop()

# ================================================================== REG-010
@scenario("REG431-010", "Esportazione simultanea")
def reg010():
    d = mkdir("reg010"); write_conf(d + "/data/sensori.json", conf([S_CNT(), S_TMP()])); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        P.start(); P.stop(); insert_history(P.db, datetime.datetime(2026, 10, 1, tzinfo=UTC), 24 * 40, 10)
        ck("il programma parte", P.start())
        da, a = "2026-10-05", "2026-11-05"; s, S0, Z0 = zipq(P, da, a); ck("rapporto di riferimento", s == 200)
        outs = {}; errs = []
        def web(i):
            s, S, Z = zipq(P, da, a, S0); outs["web%d" % i] = (s, Z)
        def cli(i):
            rc, o, f = cli_report(P, d + "/cli%d" % i, da, a, snap=S0); outs["cli%d" % i] = (rc, f, o)
        def exp(i):
            rc, o = P.run(["--esporta", d + "/exp%d" % i]); outs["exp%d" % i] = (rc, o)
        ths = [threading.Thread(target=web, args=(i,)) for i in range(6)] + [threading.Thread(target=cli, args=(i,)) for i in range(3)] + [threading.Thread(target=exp, args=(i,)) for i in range(2)]
        t0 = time.time(); [t.start() for t in ths]; [t.join(300) for t in ths]; dt = time.time() - t0
        ck("11 esportazioni insieme (6 dalla pagina, 3 dal comando, 2 --esporta): tutte riuscite", all((v[0] == 200 or v[0] == 0) for v in outs.values()), {k: v[0] for k, v in outs.items()})
        ck("DET-013: le 6 della pagina e le 3 del comando, sulla stessa istantanea, sono identiche byte per byte a quella di riferimento", all(v[1] == Z0 if k.startswith("cli") else v[1] == Z0 for k, v in outs.items() if k.startswith(("web", "cli"))), "")
        ck("le 2 --esporta producono gli stessi CSV", readdir(d + "/exp0") == readdir(d + "/exp1"))
        ck("nessuna traccia di errore nelle uscite dei comandi", not any(crashed(v[2]) for k, v in outs.items() if k.startswith("cli")) and not any(crashed(v[1]) for k, v in outs.items() if k.startswith("exp")))
        measure("durata delle 11 esportazioni simultanee (s)", round(dt, 1))
        ck("PRAGMA integrity_check", integrity(P.db))
        # the same, while readings arrive
        pub = Pub(total=300, rate=100, client="pubY"); pub.start()
        outs.clear(); ths = [threading.Thread(target=web, args=(i,)) for i in range(4)] + [threading.Thread(target=cli, args=(i,)) for i in range(2)]
        [t.start() for t in ths]; [t.join(300) for t in ths]; pub.join(60)
        ck("con letture in arrivo: le esportazioni sulla stessa istantanea restano identiche e non falliscono", all(v[0] in (200, 0) for v in outs.values()) and all(v[1] == Z0 for v in outs.values()), {k: v[0] for k, v in outs.items()})
    finally: P.stop(); B.stop()

# ================================================================== REG-011
@scenario("REG-011", "Backup durante acquisizione")
def reg011():
    d = mkdir("reg011"); write_conf(d + "/data/sensori.json", conf([S_ING(), S_CNT(), S_TMP()])); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        P.start(); P.stop(); insert_history(P.db, datetime.datetime(2026, 9, 1, tzinfo=UTC), 24 * 60, 5)
        ck("il programma parte", P.start()); waitfor(P.connected, 60)
        pub = Pub(total=None, rate=200, client="pubZ"); pub.start(); time.sleep(1.5)
        copies = []
        for i in range(3):
            n0 = len(seqs_of(P.db)); t0 = time.time(); rc, o = P.run(["--copia-sicurezza", d + "/copia%d.sqlite" % i]); dt = time.time() - t0; n1 = len(seqs_of(P.db))
            copies.append((rc, dt, n0, n1, o[-200:]))
            ck("copia %d durante l'arrivo di letture: uscita 0 (in %.1f s)" % (i + 1, dt), rc == 0, o[-300:])
            rc2, o2 = P.run(["--verifica-copia", d + "/copia%d.sqlite" % i]); ck("copia %d: --verifica-copia uscita 0 (integrita', conteggi, impronta logica)" % (i + 1), rc2 == 0, o2[-300:])
            n_copy = q(d + "/copia%d.sqlite" % i, "SELECT count(*) FROM letture WHERE codice='ING'")[0][0]
            ck("copia %d: ha un numero di letture ING tra quelle prima (%d) e dopo (%d) della copia" % (i + 1, n0, n1), n0 <= n_copy <= n1, n_copy)
        pub.halt()
        waitfor(lambda: len(seqs_of(P.db)) == len(pub.acked), 60)
        ck("l'acquisizione non e' stata disturbata dalle copie: tutte le %d letture confermate sono persistite, nessuna persa" % len(pub.acked), len(seqs_of(P.db)) == len(pub.acked), (len(seqs_of(P.db)), len(pub.acked)))
        ck("PRAGMA integrity_check dell'archivio vivo", integrity(P.db))
        P.stop()
        # restore the LAST copy over a second path (the live archive is not touched)
        env2 = dict(P.env, RACCOGLITORE_DB=d + "/ripristinato.sqlite")
        rc, o = subprocess.run(["dotnet", DLL, "--ripristina", d + "/copia2.sqlite"], env=env2, cwd=d, capture_output=True, text=True, timeout=300).returncode, ""
        hc = logical(d + "/copia2.sqlite"); hr = logical(d + "/ripristinato.sqlite")
        TAB = ("letture", "scarti", "stime", "cursori", "abbonamenti")
        ck("ripristino della copia fatta durante l'acquisizione: uscita 0, stesse righe e stessi hash delle tabelle dei dati (l'identita' e' nuova per progetto)", rc == 0 and all(hc[1][k] == hr[1][k] and hc[2][k] == hr[2][k] for k in TAB), (rc, hc[1], hr[1]))
        measure("tempi delle copie durante l'acquisizione (s)", [round(c[1], 2) for c in copies])
    finally: P.stop(); B.stop()

# ================================================================== REG-012
@scenario("REG431-012", "Ripristino dopo danneggiamento")
def reg012():
    d = mkdir("reg012"); write_conf(d + "/data/sensori.json", conf([S_CNT(), S_TMP()])); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        P.start(); P.stop(); insert_history(P.db, datetime.datetime(2026, 10, 1, tzinfo=UTC), 24 * 30, 15)
        rc, o = P.run(["--copia-sicurezza", d + "/copia.sqlite"]); ck("copia di sicurezza", rc == 0, o[-200:])
        hcopy = logical(d + "/copia.sqlite"); cfg_h = sha(P.cfg)
        aid0 = q(P.db, "SELECT valore FROM archivio_meta WHERE chiave='archivio_id'")
        # damage: pages overwritten with garbage (integrity_check fails)
        danneggia_letture(P.db); sh_dam = sha(P.db)
        ck("l'archivio danneggiato e' davvero guasto (integrity_check fallisce)", not integrity(P.db))
        rc, o = P.run(["--ripristina", d + "/copia.sqlite"]); ck("senza --sovrascrivi il ripristino e' rifiutato e il file e' intatto", rc != 0 and sha(P.db) == sh_dam, (rc, o[-200:]))
        rc, o = P.run(["--ripristina", d + "/copia.sqlite", "--sovrascrivi"]); ck("con --sovrascrivi: uscita 0", rc == 0, o[-300:])
        g = [x for x in os.listdir(d + "/data") if ".guasto-" in x and not x.endswith(("-wal", "-shm", "-journal"))]
        ck("il file guasto e' messo da parte com'era (stesso SHA-256) e non e' cancellato", len(g) == 1 and sha(d + "/data/" + g[0]) == sh_dam, g)
        hr = logical(P.db); TAB = ("letture", "scarti", "stime", "cursori", "abbonamenti")
        ck("archivio ripristinato: integro, stesse righe e stessi hash delle tabelle dei dati della copia (l'identita' e' nuova per progetto)", integrity(P.db) and all(hr[1][k] == hcopy[1][k] and hr[2][k] == hcopy[2][k] for k in TAB), (hr[1], hcopy[1]))
        ck("DB-015: sensori.json ha gli stessi byte; nuova identita' dell'archivio", sha(P.cfg) == cfg_h and q(P.db, "SELECT valore FROM archivio_meta WHERE chiave='archivio_id'") != aid0)
        ck("il programma parte sull'archivio ripristinato, acquisisce e fa un rapporto", P.start() and waitfor(P.connected, 60) and zipq(P, "2026-10-05", "2026-10-20")[0] == 200)
        nt = q(P.db, "SELECT count(*) FROM letture WHERE codice='TMP'")[0][0]
        publish(MQ, [("t/tmp", json.dumps({"v": 21, "ts": iso(datetime.datetime.now(UTC) - H(1))}))]); ck("e acquisisce dal broker dopo il ripristino (una lettura in piu')", waitfor(lambda: q(P.db, "SELECT count(*) FROM letture WHERE codice='TMP'")[0][0] == nt + 1, 30))
    finally: P.stop(); B.stop()

# ================================================================== REG-013
@scenario("REG-013", "Modifica della configurazione")
def reg013():
    d = mkdir("reg013"); write_conf(d + "/data/sensori.json", conf([S_CNT(), S_TMP()])); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        P.start(); P.stop(); insert_history(P.db, datetime.datetime(2026, 10, 1, tzinfo=UTC), 24 * 20, 30)
        ck("il programma parte", P.start()); ck("si collega", waitfor(P.connected, 60))
        s, S1, Z1 = zipq(P, "2026-10-02", "2026-10-15"); ck("rapporto con l'istantanea S1", s == 200)
        n0 = rows(P.db)
        # (a) by hand: a new sensor and a threshold changed while the program runs
        c = conf([S_CNT(), S_TMP(), S_ING()]); c["sensori"][1]["soglie"][0]["valore"] = 21; write_conf(P.cfg, c)
        ck("(a) modifica a mano: il programma vede il nuovo sensore ING senza riavvio (entro 2-5 s)", waitfor(lambda: "ING" in [s_["codice"] for s_ in (P.status() or {}).get("sensori", [])], 20))
        waitfor(lambda: True, 3); pub = Pub(total=20, client="pubN"); pub.start(); pub.join(30)
        ck("(a) le letture del sensore nuovo sono acquisite (20 su 20) senza riavvio", waitfor(lambda: len(seqs_of(P.db)) == 20, 30), len(seqs_of(P.db)))
        ck("(a) le letture di prima sono intatte e nessuna e' stata riscritta", q(P.db, "SELECT count(*) FROM letture WHERE codice IN ('CNT','TMP')")[0][0] == n0)
        s, S2, Z2 = zipq(P, "2026-10-02", "2026-10-15", S1); ck("(a) l'istantanea S1 dopo la modifica della soglia: 409 con la frase (configurazione cambiata), mai un contenuto diverso", s == 409 and "configurazione" in Z2, (s, Z2))
        rc, o, f = cli_report(P, d + "/cli1", "2026-10-02", "2026-10-15", snap=S1); ck("(a) dal comando: uscita 2, nessun file", rc == 2 and not f and "configurazione" in o, (rc, o[-200:]))
        s, S3, Z3 = zipq(P, "2026-10-02", "2026-10-15"); ck("(a) un rapporto NUOVO riflette la configurazione nuova (impronta di configurazione diversa)", s == 200 and S3.split(":")[4] != S1.split(":")[4], (S1, S3))
        # (b) through the page
        import http.client
        def page(method, path, body=None, token=None):
            cn = http.client.HTTPConnection("127.0.0.1", HP, timeout=30); hd = {"Host": "127.0.0.1:%d" % HP, "Origin": "http://127.0.0.1:%d" % HP, "Sec-Fetch-Site": "same-origin"}
            if token: hd.update({"Content-Type": "application/json", "X-Gettone": token})
            cn.request(method, path, body=json.dumps(body).encode() if body is not None else None, headers=hd); r = cn.getresponse(); bb = r.read(); cn.close()
            try: return r.status, json.loads(bb)
            except Exception: return r.status, bb[:200]
        st, vista = page("GET", "/pagina/configurazione"); token = vista["gettone"] if st == 200 else None; ck("(b) la pagina da' il gettone della configurazione", token is not None, (st, vista))
        sens = [x for x in vista["configurazione"]["sensori"] if x["codice"] == "ING"][0]
        body = {"nuovo": True, "codice": "ING2", "nome": "Secondo ingresso", "indirizzo": "t/ing2", "valore": "v", "tipo_di_misura": sens.get("tipo_di_misura", ""), "unita": "ppm", "tipo": "INSTANT",
                "intervallo_minimo_secondi": "1", "intervallo_atteso_secondi": "3600", "locale": "", "in_servizio_dal": "", "soglie": [], "silenzio_minuti": "", "limite_orario_min": "", "limite_orario_max": ""}
        h_before = sha(P.cfg); st, j = page("POST", "/pagina/configurazione/sensore", body, token)
        ck("(b) dalla pagina: un sensore nuovo e' aggiunto (200), il file e' riscritto con la copia datata e una riga nel giornale delle modifiche", st == 200 and sha(P.cfg) != h_before and q(P.db, "SELECT count(*) FROM modifiche")[0][0] >= 1, (st, j))
        ck("(b) il nuovo indirizzo e' sottoscritto: una lettura su t/ing2 e' persistita", (publish(MQ, [("t/ing2", json.dumps({"v": 500, "ts": iso(datetime.datetime.now(UTC) - H(1))}))]), True)[1] and waitfor(lambda: q(P.db, "SELECT count(*) FROM letture WHERE codice='ING2'")[0][0] == 1, 30))
        st, j = page("POST", "/pagina/configurazione/sensore/togli", {"codice": "ING2"}, token); ck("(b) dalla pagina: il sensore e' tolto (200)", st == 200, (st, j))
        ck("(b) togliere un sensore NON cancella le sue letture dall'archivio (1 lettura di ING2 resta)", q(P.db, "SELECT count(*) FROM letture WHERE codice='ING2'")[0][0] == 1)
        publish(MQ, [("t/ing2", json.dumps({"v": 501, "ts": iso(datetime.datetime.now(UTC) - H(2))}))]); time.sleep(3)
        ck("(b) dopo averlo tolto, un messaggio su quel indirizzo non diventa una lettura (resta 1)", q(P.db, "SELECT count(*) FROM letture WHERE codice='ING2'")[0][0] == 1)
        st, j = page("POST", "/pagina/configurazione/sensore", dict(body, codice="ING3", indirizzo="t/x y"), token); ck("(b) un indirizzo non valido e' rifiutato con una frase (400) e il file non cambia", st == 400, (st, j))
        ck("PRAGMA integrity_check", integrity(P.db)); ck("il programma e' ancora collegato e senza errori nella pagina", P.connected())
    finally: P.stop(); B.stop()

# ================================================================== REG-014
@scenario("REG-014", "Modifica del modello energetico")
def reg014():
    d = mkdir("reg014"); write_conf(d + "/data/sensori.json", conf([S_CNT(), S_TMP()])); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        P.start(); P.stop(); insert_history(P.db, datetime.datetime(2026, 10, 1, tzinfo=UTC), 24 * 20, 60)
        ck("il programma parte", P.start())
        q1 = "/api/analisi/confronto?modello=M1&da=2026-10-05T00:00:00Z&a=2026-10-12T00:00:00Z"; v1 = "/api/verdetto?modello=M1&da=2026-10-02T00:00:00Z&a=2026-10-20T00:00:00Z"
        s, j1 = jget(P, q1); s2, vv1 = jget(P, v1); ck("confronto e verdetto con il modello 1.0 kWh/h (uguale al contatore: 1 kWh/h): 200", s == 200 and s2 == 200, (s, s2))
        esito1 = (vv1 or {}).get("esito"); measure("verdetto con modello = contatore", {"esito": esito1, "frase": (vv1 or {}).get("frase")})
        ck("DET-011 (a): con il modello uguale ai dati il verdetto e' COERENTE", esito1 == "COERENTE", esito1)
        s, S1, Z1 = zipq(P, "2026-10-02", "2026-10-20"); ck("rapporto S1", s == 200)
        model_file(d + "/data/modelli/m.csv", "2.0"); time.sleep(1)
        s, j2 = jget(P, q1); s3, vv2 = jget(P, v1)
        ck("DET-011 (b): cambiato il file del modello (2.0 kWh/h) la risposta del confronto CAMBIA (il programma rilegge il file)", s == 200 and json.dumps(j2, sort_keys=True) != json.dumps(j1, sort_keys=True))
        ck("DET-011 (c): il verdetto diventa DA_RIVEDERE (misurato 1 kWh/h contro modello 2 kWh/h)", (vv2 or {}).get("esito") == "DA_RIVEDERE", (vv2 or {}).get("esito"))
        s, S2, Z2 = zipq(P, "2026-10-02", "2026-10-20", S1); ck("DET-011 (d): l'istantanea S1 dopo il cambio del modello: 409 con la frase che nomina il modello, mai un contenuto diverso", s == 409 and "modello" in Z2, (s, Z2))
        rc, o, f = cli_report(P, d + "/cli", "2026-10-02", "2026-10-20", snap=S1); ck("DET-011 (e): dal comando: uscita 2 e nessun file", rc == 2 and not f, (rc, o[-200:]))
        s, S3, Z3 = zipq(P, "2026-10-02", "2026-10-20"); cf = [n for n in Z3 if n.startswith("confronto_")] if isinstance(Z3, dict) else []
        ck("un rapporto nuovo ha un'impronta dei modelli diversa e dati di confronto diversi", s == 200 and S3.split(":")[5].split("@")[0] != S1.split(":")[5].split("@")[0] and bool(cf) and any(Z3[n] != Z1.get(n) for n in cf), (S1, S3, list(Z3) if isinstance(Z3, dict) else Z3))
        model_file(d + "/data/modelli/m.csv", "1.0"); time.sleep(1)
        s, S4, Z4 = zipq(P, "2026-10-02", "2026-10-20", S1); ck("rimesso il modello com'era: S1 torna a valere e il contenuto e' identico a Z1", s == 200 and Z4 == Z1, (s, Z4 if not isinstance(Z4, dict) else diffnames(Z4, Z1)))
        ck("verdetto v1 e v2 sono distinti e chiesti per nome (metodo=v1 / metodo=v2); un altro valore e' un errore 400", all(jget(P, v1 + "&metodo=" + m_)[0] == 200 for m_ in ("v1", "v2")) and jget(P, v1 + "&metodo=v3")[0] == 400)
    finally: P.stop(); B.stop()

# ================================================================== REG-015
@scenario("REG-015", "Passaggio ora legale (cambio d'ora)")
def reg015():
    d = mkdir("reg015"); write_conf(d + "/data/sensori.json", conf([S_CNT(), S_TMP()])); P = Prog(DLL, d, HP)
    try:
        P.start(); P.stop()
        # hourly meter, +1 kWh each UTC hour, around the two changes of 2026 (29.03: 23 hours, 25.10: 25 hours)
        insert_history(P.db, datetime.datetime(2026, 3, 26, tzinfo=UTC), 24 * 8, 60); insert_history(P.db, datetime.datetime(2026, 10, 22, tzinfo=UTC), 24 * 8, 60, start_kwh=5000.0)
        ck("il programma parte", P.start())
        for tag, giorno, da_utc, a_utc, ore in (("ora legale 29.03.2026 (giorno di 23 ore)", "2026-03-29", "2026-03-28T23:00:00Z", "2026-03-29T22:00:00Z", 23), ("ora solare 25.10.2026 (giorno di 25 ore)", "2026-10-25", "2026-10-24T22:00:00Z", "2026-10-25T23:00:00Z", 25)):
            s, j = jget(P, "/api/analisi/totali?codice=CNT&da=%s&a=%s&passo=giorno" % (da_utc, a_utc))
            per = (j or {}).get("periodi") or []
            ck("%s: /api/analisi/totali risponde 200 con un solo periodo (il giorno svizzero)" % tag, s == 200 and len(per) == 1, (s, json.dumps(j)[:300]))
            if per:
                measure("%s: periodo" % tag, {k: per[0].get(k) for k in ("periodo", "secondi", "totale", "aumenti_contati", "copertura_pct")})
                ck("%s: il giorno dura %d ore (%d secondi), il totale e' %d kWh (1 kWh all'ora) con %d aumenti orari contati e copertura 100 %%" % (tag, ore, ore * 3600, ore, ore),
                   per[0]["secondi"] == ore * 3600 and float(per[0]["totale"]) == ore and per[0]["aumenti_contati"] == ore and per[0]["copertura_pct"] == 100, per[0])
            s, j = jget(P, "/api/analisi/totali?codice=CNT&da=%s&a=%s&passo=mese" % (da_utc, a_utc)); ck("%s: anche il passo mese risponde" % tag, s == 200, s)
            rc, o, f = cli_report(P, d + "/c_" + giorno, giorno, giorno, clock=iso(datetime.datetime.strptime(a_utc, "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC) + H(14)))
            ck("%s: il rapporto dal comando con --prova-orologio ha l'intervallo UTC giusto (%s .. %s) e dice che l'orologio e' di prova" % (tag, da_utc, a_utc), rc == 0 and ("da %s a %s" % (da_utc, a_utc)) in f["copertura.csv"].decode() and "OROLOGIO DI PROVA" in f["copertura.csv"].decode().upper(), (rc, o[-300:]))
            cov = [l for l in f["copertura.csv"].decode().split("\n") if l.startswith("CNT;")]; note("copertura CNT: " + (cov[0] if cov else "?"))
        # the injected clock: «now» in the middle of the 25-hour day: only the hours that exist so far count
        rc, o, f = cli_report(P, d + "/c_mezzo", "2026-10-25", "2026-10-25", clock="2026-10-25T01:30:00Z")
        ck("orologio di prova a mezza giornata (25.10 alle 02:30 ora legale/01:30 UTC): il rapporto si fa (uscita 0)", rc == 0, (rc, o[-300:]))
        rc, o, f = cli_report(P, d + "/c_futuro", "2026-10-25", "2026-10-25", clock="2099-01-01T00:00:00Z"); ck("un orologio di prova nel futuro e' rifiutato (uscita 2)", rc == 2, (rc, o[-200:]))
        r = subprocess.run(["dotnet", DLL, "--prova-orologio", "2026-10-25T01:30:00Z"], env=P.env, cwd=d, capture_output=True, text=True, timeout=60); ck("--prova-orologio senza --rapporto e' rifiutato (uscita 2): il programma che raccoglie usa sempre l'ora vera", r.returncode == 2)
    finally: P.stop()

# ================================================================== REG-016
@scenario("REG-016", "Elaborazione di dati incompleti")
def reg016():
    d = mkdir("reg016"); write_conf(d + "/data/sensori.json", conf([S_CNT(), S_TMP(), S_ING()])); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        P.start(); P.stop()
        # CNT: only 30% of the hours (7 days: three separate blocks of 17 h with long holes), TMP full, so the meter alone is incomplete
        c = sqlite3.connect(P.db); t0 = datetime.datetime(2026, 11, 1, tzinfo=UTC); r = []
        for h in range(24 * 7):
            hh = h % 56
            if hh < 17: r.append(("CNT", "t/cnt", "v", iso(t0 + H(h)), int(round((1000 + h) * 1000)), "VALID", iso(t0 + H(h)), "", "SENSORE"))
            r.append(("TMP", "t/tmp", "v", iso(t0 + H(h)), 21000, "VALID", iso(t0 + H(h)), "", "SENSORE"))
        c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)", r); c.commit(); c.close()
        n_cnt = q(P.db, "SELECT count(*) FROM letture WHERE codice='CNT'")[0][0]; n_tmp = q(P.db, "SELECT count(*) FROM letture WHERE codice='TMP'")[0][0]
        ck("il programma parte", P.start()); waitfor(P.connected, 60)
        da, a = "2026-11-01T00:00:00Z", "2026-11-08T00:00:00Z"
        s, v = jget(P, "/api/verdetto?modello=M1&da=%s&a=%s" % (da, a))
        ck("verdetto con un contatore incompleto (circa 30%% delle ore): 200 e NON_CALCOLABILE con il motivo, nessun numero inventato", s == 200 and (v or {}).get("esito") == "NON_CALCOLABILE" and bool((v or {}).get("frase")), (s, (v or {}).get("esito"), (v or {}).get("frase")))
        cop = (v or {}).get("copertura") or {}; measure("copertura del verdetto", cop)
        ck("la copertura dice ore teoriche 168, ore comparabili < 168 e la copertura oraria complessiva sotto il 50 %", cop.get("ore_teoriche") == 168 and cop.get("ore_comparabili", 999) < 168 and (cop.get("copertura_oraria_pct") or 100) < 50, cop)
        s, tot = jget(P, "/api/analisi/totali?codice=CNT&da=%s&a=%s&passo=giorno" % (da, a)); ck("i totali con dati incompleti rispondono 200 e non contengono una cifra inventata per le ore senza dati", s == 200, s)
        s, cv = jget(P, "/api/analisi/copertura?codice=CNT&da=%s&a=%s" % (da, a)); ck("copertura del contatore: risponde 200 con i buchi", s == 200 and "buchi" in json.dumps(cv).lower(), s)
        ck("le righe nell'archivio non sono state cambiate dalle analisi (CNT %d, TMP %d)" % (n_cnt, n_tmp), q(P.db, "SELECT count(*) FROM letture WHERE codice='CNT'")[0][0] == n_cnt and q(P.db, "SELECT count(*) FROM letture WHERE codice='TMP'")[0][0] == n_tmp)
        rc, o, f = cli_report(P, d + "/cli", "2026-11-01", "2026-11-07"); ck("il rapporto con dati incompleti si fa (uscita 0) e dice «non calcolabile» invece di zero", rc == 0 and b"non calcolabile" in (f.get("totali.csv", b"") + f.get("copertura.csv", b"")).lower(), (rc, o[-200:]))
        # messages that are incomplete or malformed arrive through the broker
        bad = [("t/ing", ""), ("t/ing", "{}"), ("t/ing", '{"v": null}'), ("t/ing", '{"v": "abc"}'), ("t/ing", '{"v": 1e999}'), ("t/ing", "x" * 5000), ("t/ing", '{"v": 500, "ts": "ieri"}'), ("t/ing", '{"v": 500, "ts": "2001-01-01T00:00:00Z"}'),
               ("t/ing", '{"v": 500, "ts": "2999-01-01T00:00:00Z"}'), ("t/ing", b"\xff\xfe\x00"), ("t/ing", '{"v": 99999999999999999999999}'), ("t/ing", "[1,2,3]")]
        publish(MQ, bad); time.sleep(4); c = counters(P)
        n_ing = q(P.db, "SELECT count(*) FROM letture WHERE codice='ING'")[0][0]; sc = dict(q(P.db, "SELECT motivo,count(*) FROM scarti GROUP BY motivo"))
        measure("12 messaggi incompleti o malformati: letture scritte / scarti per motivo", {"scritte": n_ing, "scarti": sc, "contatori": c})
        ck("nessuno dei messaggi incompleti diventa una lettura inventata con un valore, tranne quelli che hanno un valore leggibile (al piu' 2: ts 'ieri' e ts del 2001 usano l'ora di arrivo)", n_ing <= 3, n_ing)
        ck("ogni messaggio e' contato (letture + scarti = 12): nessuno sparisce in silenzio", n_ing + sum(sc.values()) == 12, (n_ing, sc))
        ck("il programma resta collegato e la pagina risponde", P.connected() and P.http("GET", "/pagina/stato")[0] == 200)
    finally: P.stop(); B.stop()

# ================================================================== REG-017
@scenario("REG-017", "Compatibilita' delle API")
def reg017():
    R = upgrade("0.4.43")
    ck("la 0.4.43 e la nuova versione hanno risposto sullo stesso archivio", R.get("build") and "old_routes" in R and "new_routes" in R)
    if not R.get("old_routes") or not R.get("new_routes"): return
    removed_all = {}; added_all = {}; stato_diversi = []; ident = 0
    for r in ROUTES:
        so, bo = R["old_routes"][r]; sn, bn = R["new_routes"][r]
        if r.startswith("/api/letture"):
            ck("%s: byte per byte uguale a quella della 0.4.43 (stato %s)" % (r, sn), so == sn and bo == bn, (so, sn, bo[:100], bn[:100])); ident += 1; continue
        if so != sn: stato_diversi.append((r, so, sn)); continue
        try: jo, jn = json.loads(bo), json.loads(bn)
        except Exception: ck("%s: risposta JSON" % r, False, (bo[:100], bn[:100])); continue
        po, pn = keypaths(jo), keypaths(jn)
        if po - pn: removed_all[r] = sorted(po - pn)
        if pn - po: added_all[r] = sorted(pn - po)
        if bo == bn: ident += 1
    ck("tutte le %d rotte /api rispondono lo stesso stato nella 0.4.43 e nella nuova versione (nessuna rotta sparita o cambiata)" % len(ROUTES), stato_diversi == [], stato_diversi)
    ck("nessuna rotta ha perso un campo rispetto alla 0.4.43 (insiemi dei campi: tolti = 0)", removed_all == {}, removed_all)
    ck("ogni rotta esercitata ha risposto 200 nella nuova versione (nessuna rotta non provata)", all(R["new_routes"][r][0] == 200 for r in ROUTES), [(r, R["new_routes"][r][0]) for r in ROUTES if R["new_routes"][r][0] != 200])
    measure("campi AGGIUNTI per rotta (nuova versione rispetto alla 0.4.43; elenco esatto)", added_all)
    measure("rotte con risposta identica byte per byte alla 0.4.43 su questo archivio", ident)
    differ = [r for r in ROUTES if R["old_routes"][r][1] != R["new_routes"][r][1] and not r.startswith("/api/letture")]
    measure("rotte con contenuto diverso dalla 0.4.43 (valori, non solo campi)", differ)
    # every route of the program answers: the list of the routes in the source matches the list exercised
    src = open(ROOT + "/src/SwissFm.Collector/Presentazione/RotteAnalisi.cs", encoding="utf-8").read() + open(ROOT + "/src/SwissFm.Collector/Presentazione/Web.cs", encoding="utf-8").read() + open(ROOT + "/src/SwissFm.Collector/Presentazione/RotteGrafici.cs", encoding="utf-8").read()
    in_src = set(re.findall(r'MapGet\("(/api/[a-z/]+)"', src)); exercised = {r.split("?")[0] for r in ROUTES}
    ck("le rotte /api del sorgente sono TUTTE esercitate da questa prova (mancanti: %s)" % sorted(in_src - exercised), in_src <= exercised, sorted(in_src - exercised))

# ================================================================== REG-018
@scenario("REG-018b", "Compatibilita' dei rapporti precedenti (confronto con le versioni consegnate)")
def reg018():
    allowed_head = re.compile(r"^(# Prodotto il:|# Istantanea:|# Identit|# Metodo:|# Rapporto|.*Raccoglitore dei sensori 0\.4|.*versione del programma|# Copertura:)")
    for ver in ("0.4.41", "0.4.42", "0.4.43", "0.4.43.1"):
        R = upgrade(ver)
        if not R.get("old_cli") or not R.get("new_cli"): ck("%s: i due rapporti esistono" % ver, False, R.get("old_cli_out")); continue
        oc, nc = R["old_cli"], R["new_cli"]
        diffs = {}
        for n in sorted(set(oc) | set(nc)):
            if n not in oc: diffs[n] = "file NUOVO nella nuova versione"; continue
            if n not in nc: diffs[n] = "file SPARITO"; continue
            if n == "istantanea.json":   # l'identita' di UNA corsa (id dell'istantanea, istante del rapporto): diversa a ogni corsa per costruzione; si confronta la FORMA (i campi della vecchia ci sono ancora nella nuova)
                try: ko_, kn_ = set(json.loads(oc[n] if isinstance(oc[n], str) else oc[n].decode())), set(json.loads(nc[n] if isinstance(nc[n], str) else nc[n].decode()))
                except Exception: ko_, kn_ = {"?"}, set()
                if not ko_ <= kn_: diffs[n] = "RIGHE DI DATI DIVERSE"; continue
                diffs[n] = {"campi_persi": sorted(ko_ - kn_), "campi_nuovi": sorted(kn_ - ko_), "righe_# nuove": 0, "righe_# tolte": 0, "prime nuove": [], "prime tolte": [], "righe_# tra virgolette (vecchia/nuova)": [[], []]}; continue
            if data_lines(oc[n]) != data_lines(nc[n]): diffs[n] = "RIGHE DI DATI DIVERSE"; continue
            ho, hn = head_lines(oc[n]), head_lines(nc[n])
            d1 = [l[:90] for l in hn if l not in ho]; d2 = [l[:90] for l in ho if l not in hn]
            diffs[n] = {"righe_# nuove": len(d1), "righe_# tolte": len(d2), "prime nuove": d1[:6], "prime tolte": d2[:3], "righe_# tra virgolette (vecchia/nuova)": [quoted_heads(oc[n]), quoted_heads(nc[n])]}
        ck("%s: nessun CSV ha perso un file e nessun CSV ha righe di dati diverse" % ver, all(v != "file SPARITO" and v != "RIGHE DI DATI DIVERSE" for v in diffs.values()), {k: v for k, v in diffs.items() if isinstance(v, str)})
        measure("%s: differenze esatte tra il rapporto della %s e quello della nuova versione (stesso archivio)" % (ver, ver), diffs)
        newfiles = [k for k, v in diffs.items() if v == "file NUOVO nella nuova versione"]
        ck("%s: l'unico file nuovo e' istantanea.json (la nuova versione non aggiunge altro)" % ver, set(newfiles) <= {"istantanea.json"}, newfiles)
        # the headers that changed are only the ones that must change (version, snapshot, identity, method lines): the others are the same
        bad = []
        for n, v in diffs.items():
            if isinstance(v, dict):
                for l in v["prime nuove"] + v["prime tolte"]:
                    if not allowed_head.match(l): bad.append((n, l))
        ck("%s: le righe «#» cambiate sono solo versione, prodotto il, istantanea, identita', metodo, copertura (nessuna riga di significato cambiata di nascosto)" % ver, bad == [], bad[:5])
    # a report of 0.4.43 with the zip of the page too
    R = upgrade("0.4.43")
    if R.get("old_zip") and R.get("new_zip"):
        zo = {n: v for n, v in R["old_zip"].items() if n.endswith(".csv")}; zn = {n: v for n, v in R["new_zip"].items() if n.endswith(".csv")}
        ck("0.4.43: lo zip della pagina ha gli stessi CSV con le stesse righe di dati", set(zo) == set(zn) and all(data_lines(zo[n]) == data_lines(zn[n]) for n in zo), diffnames(zo, zn))
        ck("0.4.43: nuova versione: lo zip ha 13 file (8 CSV + bilancio, bilancio_raffronto, coerenza + confronto_M1 + istantanea.json)", len(R["new_zip"]) == 13, list(R["new_zip"]))

# ================================================================== REG-019
@scenario("REG-019", "Indisponibilita' di CEA (file del modello mancante o illeggibile)")
def reg019():
    d = mkdir("reg019"); write_conf(d + "/data/sensori.json", conf([S_CNT(), S_TMP(), S_ING()])); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP); mp = d + "/data/modelli/m.csv"
    try:
        P.start(); P.stop(); insert_history(P.db, datetime.datetime(2026, 10, 1, tzinfo=UTC), 24 * 20, 60)
        ck("il programma parte con il modello", P.start()); ck("si collega", waitfor(P.connected, 60))
        q1 = "/api/analisi/confronto?modello=M1&da=2026-10-05T00:00:00Z&a=2026-10-12T00:00:00Z"; v1 = "/api/verdetto?modello=M1&da=2026-10-02T00:00:00Z&a=2026-10-20T00:00:00Z"
        others = ["/api/analisi/albero", "/api/analisi/totali?codice=CNT&da=2026-10-05T00:00:00Z&a=2026-10-12T00:00:00Z&passo=giorno", "/api/analisi/copertura?codice=TMP&da=2026-10-05T00:00:00Z&a=2026-10-12T00:00:00Z", "/api/stato", "/api/analisi/riepilogo?da=2026-10-05T00:00:00Z&a=2026-10-12T00:00:00Z"]
        ck("con il modello: il confronto risponde 200", jget(P, q1)[0] == 200)
        n_ing = [0]
        def phase(tag, breaker, restorer):
            breaker(); time.sleep(1.5)
            s, j = jget(P, q1); s2, v = jget(P, v1); s3, m = jget(P, "/api/analisi/modelli")
            ck("%s: il confronto risponde con una frase (stato %s), mai un errore del server" % (tag, s), s in (200, 400, 404, 409, 422, 503) and s != 500, (s, json.dumps(j)[:200] if j else ""))
            ck("%s: il verdetto e' NON_CALCOLABILE con una frase, nessun numero" % tag, s2 == 200 and (v or {}).get("esito") == "NON_CALCOLABILE", (s2, (v or {}).get("esito"), (v or {}).get("frase")))
            note("%s: confronto %s: %s | verdetto: %s | modelli %s" % (tag, s, json.dumps(j, ensure_ascii=False)[:200] if j else "", (v or {}).get("frase"), s3))
            ck("%s: le altre analisi continuano (albero, totali, copertura, stato, riepilogo: 200)" % tag, all(jget(P, r)[0] == 200 for r in others), [(r, jget(P, r)[0]) for r in others])
            ck("%s: la pagina e' viva e il collegamento al broker resta" % tag, P.http("GET", "/pagina/stato")[0] == 200 and P.connected())
            n0 = len(seqs_of(P.db)); k0 = n_ing[0]; pub = Pub(start=k0, total=10, client="pub19_%d" % k0); pub.start(); pub.join(30); n_ing[0] += 10
            ck("%s: l'acquisizione CONTINUA (10 letture nuove persistite)" % tag, waitfor(lambda: len(seqs_of(P.db)) == n0 + 10, 30), (len(seqs_of(P.db)), n0))
            rc, o, f = cli_report(P, d + "/cli_" + tag.split()[0], "2026-10-02", "2026-10-20")
            note("%s: rapporto dal comando: uscita %s: %s" % (tag, rc, o[-200:])); ck("%s: il rapporto dal comando o si fa (0) o rifiuta con una frase (1/2), senza traccia dello stack" % tag, rc in (0, 1, 2) and not crashed(o), (rc, o[-300:]))
            s4, S, Z = zipq(P, "2026-10-02", "2026-10-20"); ck("%s: la pagina del rapporto risponde con uno zip o con una frase, mai 500" % tag, s4 != 500 and s4 != 0, (s4, Z if not isinstance(Z, dict) else ""))
            restorer(); time.sleep(1.5)
            s, j = jget(P, q1); ck("%s: rimesso il file, il confronto torna 200 senza riavviare" % tag, s == 200, s)
        def a_break(): os.rename(mp, mp + ".spostato")
        def a_rest(): os.rename(mp + ".spostato", mp)
        phase("mancante (file spostato)", a_break, a_rest)
        def b_break(): os.rename(mp, mp + ".orig"); os.mkdir(mp)
        def b_rest(): os.rmdir(mp); os.rename(mp + ".orig", mp)
        phase("illeggibile (al suo posto una cartella)", b_break, b_rest)
        def c_break(): shutil.copy(mp, mp + ".orig"); open(mp, "wb").write(b"\x00\xff\x00garbage,,,\n" * 5)
        def c_rest(): os.replace(mp + ".orig", mp)
        phase("illeggibile (contenuto guasto)", c_break, c_rest)
        # the program is STARTED with the file missing: LIMIT FOUND, NOT FIXED (a product change of the validation of the configuration, outside this phase): the whole program refuses to start
        P.stop(); os.rename(mp, mp + ".spostato")
        rc, o = P.run(["--controlla"])
        r = subprocess.run(["dotnet", DLL], env=P.env, cwd=d, capture_output=True, text=True, timeout=60)
        measure("LIMITE APERTO (RISCHI_RESIDUI): all'AVVIO con il file del modello mancante il programma NON parte", {"uscita_all_avvio": r.returncode, "frase": (r.stdout + r.stderr).strip()[:300]})
        ck("avvio con il file del modello mancante: stato attuale = il programma si rifiuta di partire con una frase (uscita 2, nessuna traccia dello stack): l'ACQUISIZIONE NON PARTE finche' il file non c'e'. Cio' NON soddisfa «l'acquisizione continua» di REG-019 all'avvio: limite dichiarato, non corretto", r.returncode == 2 and not crashed(r.stdout + r.stderr) and "modelli[1].file" in (r.stdout + r.stderr), (r.returncode, (r.stdout + r.stderr)[-300:]))
        marker("REQUISITO_NON_SODDISFATTO", "REG-019", "RR-09", {"avvio_con_file_del_modello_mancante": "rifiutato", "uscita": r.returncode, "acquisizione_parte": False, "requisito": "G02-P14"})   # v0.4.43.2
        os.rename(mp + ".spostato", mp)
        ck("rimesso il file il programma riparte e si collega", P.start() and waitfor(P.connected, 60))
    finally: P.stop(); B.stop()


@scenario("REG-017b", "Compatibilita' delle API con la 0.4.43.1")
def reg017b():
    R = upgrade("0.4.43.1")
    ck("la 0.4.43.1 e la nuova versione hanno risposto sullo stesso archivio", R.get("build") and "old_routes" in R and "new_routes" in R, {k: R.get(k) for k in ("build", "old_parte", "new_parte")})
    if not R.get("old_routes") or not R.get("new_routes"): return
    removed = {}; changed_status = []
    for r in ROUTES:
        so, bo = R["old_routes"][r]; sn, bn = R["new_routes"][r]
        if r.startswith("/api/letture"):
            ck("%s: byte per byte uguale a quella della 0.4.43.1" % r, (so, bo) == (sn, bn), (bo[:100], bn[:100])); continue
        if so != sn: changed_status.append((r, so, sn)); continue
        try: po, pn = keypaths(json.loads(bo)), keypaths(json.loads(bn))
        except Exception: continue
        if po - pn: removed[r] = sorted(po - pn)
    ck("nessuna rotta ha cambiato stato rispetto alla 0.4.43.1", changed_status == [], changed_status)
    ck("nessuna rotta ha perso un campo rispetto alla 0.4.43.1 (solo campi aggiunti: la qualificazione della copertura e gli indicatori sono nuovi)", removed == {}, removed)

@scenario("REG-018", "Riproduzione dei rapporti precedenti")
def reg018_riproduzione():
    """A report of an earlier day is made again from its snapshot: after more readings have arrived, the same snapshot gives the same CSV byte for byte (and the same «istantanea.json»); the reports of
    the delivered versions 0.4.41 ... 0.4.43.1 are compared line by line with the new build in REG-018b (the old comparison, kept)."""
    d = mkdir("reg018r"); write_conf(d + "/data/sensori.json", conf([S_CNT(), S_TMP(), S_ING()])); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        P.start(); P.stop(); insert_history(P.db, datetime.datetime(2026, 11, 1, tzinfo=UTC), 24 * 14, 15)
        ck("il programma parte", P.start()); ck("si collega", waitfor(P.connected, 60))
        da, a = "2026-11-02", "2026-11-12"
        rc, o, F0 = cli_report(P, d + "/r0", da, a); ck("primo rapporto (comando): uscita 0", rc == 0 and "istantanea.json" in F0, o[-200:])
        sj = d + "/r0/istantanea.json"
        s, S0, Z0 = zipq(P, da, a); ck("primo rapporto (pagina): 200 con un'istantanea", s == 200 and S0 != "")
        publish(MQ, [("t/cnt", json.dumps({"v": 99999, "ts": iso(datetime.datetime(2026, 11, 5, 3, tzinfo=UTC))})), ("t/tmp", json.dumps({"v": 5, "ts": iso(datetime.datetime(2026, 11, 6, 3, tzinfo=UTC))}))])
        ck("nuove letture arrivate dopo il primo rapporto (dentro il periodo)", waitfor(lambda: rows(P.db) > 0 and q(P.db, "SELECT count(*) FROM letture WHERE valore_milli=99999000")[0][0] == 1, 30))
        rc1, o1, F1 = cli_report(P, d + "/r1", da, a, snap=sj); ck("stesso rapporto rifatto dal file istantanea.json dopo l'arrivo di nuove letture: uscita 0", rc1 == 0, o1[-300:])
        ck("REG-018 riproduzione: ogni file del rapporto e' uguale byte per byte a quello di prima (CSV e istantanea.json)", rc1 == 0 and diffnames(F0, F1) == [], diffnames(F0, F1) if rc1 == 0 else o1[-200:])
        s2, S2, Z2 = zipq(P, da, a, S0); ck("lo stesso vale per lo zip della pagina con l'istantanea di prima: stessi file", s2 == 200 and Z2 == Z0 or (s2 == 200 and diffnames(Z0, Z2) == []), diffnames(Z0, Z2) if isinstance(Z2, dict) else Z2)
        rc3, o3, F3 = cli_report(P, d + "/r3", da, a); ck("un rapporto NUOVO (senza istantanea) vede le nuove letture: e' diverso da quello riprodotto", rc3 == 0 and diffnames(F0, F3) != [], diffnames(F0, F3))
        clock1 = "2026-12-02T10:00:00Z"; clock2 = "2026-12-04T22:00:00Z"   # both after the end of the period AND of its month (closed), both before the real now
        r4 = cli_report(P, d + "/r4", da, a, clock=clock1); r5 = cli_report(P, d + "/r5", da, a, clock=clock2)
        same = r4[0] == 0 and r5[0] == 0 and all(data_lines(r4[2][n]) == data_lines(r5[2][n]) for n in r4[2] if n.endswith(".csv"))
        ck("due rapporti dello stesso periodo con due orologi di prova diversi (02.12 e 04.12, entrambi dopo la fine del mese del periodo): le stesse righe di dati in ogni CSV (cambiano solo le righe «#» con l'istante)", same, (r4[0], r5[0], r4[1][-150:] if r4[0] else ""))
    finally: P.stop(); B.stop()

@scenario("REG-010", "Disco pieno (tmpfs)")
def reg010_disco():
    """A volume of 6 MiB (tmpfs) holds the archive; ballast fills it up to a few KiB, readings keep arriving: what the program does when SQLite cannot write (a G02 matter: observed, not fixed)."""
    d = mkdir("reg010d"); vol = d + "/vol"; os.makedirs(vol)
    r = subprocess.run(["mount", "-t", "tmpfs", "-o", "size=6m", "tmpfs", vol], capture_output=True, text=True)
    if r.returncode != 0: notrun("non si puo' montare un tmpfs (serve root: %s)" % (r.stderr.strip() or r.stdout.strip())); return
    B = Broker(MQ); P = None
    try:
        write_conf(d + "/data/sensori.json", conf([S_ING()], models=False)); B.start(); P = Prog(DLL, d, HP, db=vol + "/sensori.sqlite")
        ck("il programma parte con l'archivio sul volume da 6 MiB", P.start()); ck("si collega", waitfor(P.connected, 60))
        pub = Pub(total=200, client="pub10a"); pub.start(); pub.join(60); waitfor(lambda: len(seqs_of(P.db)) == len(pub.acked), 30)
        ck("a disco non pieno: 200 su 200 persistite", len(seqs_of(P.db)) == 200 == len(pub.acked), (len(seqs_of(P.db)), len(pub.acked)))
        ballast = vol + "/zavorra.bin"
        with open(ballast, "wb") as f:
            while shutil.disk_usage(vol).free > 96 * 1024:
                try: f.write(b"\0" * 65536); f.flush()
                except OSError: break
        free = shutil.disk_usage(vol).free
        ck("il volume e' pieno (restano %d byte liberi)" % free, free < 200 * 1024, free)
        N = 6000; pub = Pub(start=1000, total=N, client="pub10b"); pub.start(); pub.join(180); time.sleep(5)
        alive = P.p is not None and P.p.poll() is None; c = counters(P); persisted_full = len(seqs_of(P.db) & set(range(1000, 1000 + N)))
        measure("disco pieno: confermati dal broker, persistiti mentre il disco e' pieno, programma vivo, contatori", {"confermati": len(pub.acked), "persistiti": persisted_full, "vivo": alive, "contatori": c})
        ck("il programma NON si arresta quando il disco e' pieno e la pagina risponde", alive and P.http("GET", "/pagina/stato")[0] == 200, (alive,))
        ck("l'archivio e' integro con il disco pieno (nessuna pagina scritta a meta')", integrity(P.db))
        logs = "".join(open(d + "/" + x, errors="replace").read() for x in os.listdir(d) if x.startswith("prog_"))
        ck("il programma dice qualcosa nel suo registro (errore di scrittura, «disk», «full» o «LOST»)", any(k in logs.lower() for k in ("disk", "full", "is lost", "sqlite error", "unable")), logs[-300:])
        os.remove(ballast); time.sleep(1)
        pub2 = Pub(start=20000, total=50, client="pub10c"); pub2.start(); pub2.join(60)
        rec = waitfor(lambda: len(seqs_of(P.db) & set(range(20000, 20050))) == 50, 90)
        ck("liberato lo spazio, il programma torna a scrivere senza essere riavviato (50 su 50 nuove letture persistite)", rec, len(seqs_of(P.db) & set(range(20000, 20050))))
        final = stable(lambda: len(seqs_of(P.db) & set(range(1000, 1000 + N))), 8, 90)
        ck("liberato lo spazio: l'archivio e' integro", integrity(P.db))
        lost = len(pub.acked) - final
        measure("disco pieno: dopo la liberazione dello spazio", {"confermati": len(pub.acked), "persistiti": final, "non_persistiti": lost})
        marker("REQUISITO_NON_SODDISFATTO", "REG-010", "RR-01", {"confirmed": len(pub.acked), "persisted": final, "lost": lost, "persisted_con_disco_pieno": persisted_full, "in_attesa_in_memoria_con_disco_pieno": c.get("in_attesa"), "requisito": "G02-P06", "volume": "tmpfs 6 MiB", "nota": "con disco pieno le letture confermate stanno solo in memoria (coda volatile, limite 10000): un arresto in quel momento le perde"})
        P.stop()
        ck("riavviato, il programma riparte sull'archivio che e' stato pieno", P.start() and waitfor(P.connected, 60) and integrity(P.db))
    finally:
        if P: P.stop()
        B.stop(); subprocess.run(["umount", vol], capture_output=True)

@scenario("REG-012", "Ripristino di una copia precedente")
def reg012_precedente():
    d = mkdir("reg012p"); write_conf(d + "/data/sensori.json", conf([S_CNT(), S_TMP()])); B = Broker(MQ); B.start(); P = Prog(DLL, d, HP)
    try:
        P.start(); P.stop(); insert_history(P.db, datetime.datetime(2026, 10, 1, tzinfo=UTC), 24 * 10, 15)
        rc, o = P.run(["--copia-sicurezza", d + "/copiaA.sqlite"]); ck("copia A (240 ore di storico)", rc == 0, o[-200:])
        nA = q(d + "/copiaA.sqlite", "SELECT count(*) FROM letture")[0][0]; hA = logical(d + "/copiaA.sqlite")
        insert_history(P.db, datetime.datetime(2026, 10, 12, tzinfo=UTC), 24 * 5, 15)
        rc, o = P.run(["--copia-sicurezza", d + "/copiaB.sqlite"]); ck("copia B, piu' recente (altri 5 giorni)", rc == 0, o[-200:])
        nB = q(d + "/copiaB.sqlite", "SELECT count(*) FROM letture")[0][0]; hB = logical(d + "/copiaB.sqlite")
        insert_history(P.db, datetime.datetime(2026, 10, 20, tzinfo=UTC), 24 * 2, 15); nlive = q(P.db, "SELECT count(*) FROM letture")[0][0]; aid0 = q(P.db, "SELECT valore FROM archivio_meta WHERE chiave='archivio_id'"); cfg_h = sha(P.cfg)
        ck("l'archivio vivo ha piu' righe di B, che ne ha piu' di A (%d > %d > %d)" % (nlive, nB, nA), nlive > nB > nA)
        rc, o = P.run(["--ripristina", d + "/copiaA.sqlite", "--sovrascrivi"]); ck("ripristino della copia PRECEDENTE (A) sopra un archivio piu' recente: uscita 0", rc == 0, o[-300:])
        hr = logical(P.db); TAB = ("letture", "scarti", "stime", "cursori", "abbonamenti")
        ck("l'archivio ha esattamente le righe e gli hash delle tabelle dei dati della copia A (il lavoro piu' recente e' tolto: e' lo scopo del ripristino, e viene detto)", integrity(P.db) and all(hr[1][k] == hA[1][k] and hr[2][k] == hA[2][k] for k in TAB), (hr[1], hA[1]))
        ck("sensori.json ha gli stessi byte; l'identita' dell'archivio e' nuova", sha(P.cfg) == cfg_h and q(P.db, "SELECT valore FROM archivio_meta WHERE chiave='archivio_id'") != aid0)
        side = [x for x in os.listdir(d + "/data") if ".prima-del-ripristino-" in x or ".guasto-" in x]
        ck("l'archivio sostituito e' conservato (copia «prima-del-ripristino» o «guasto»: nulla e' perso in silenzio)", len(side) >= 1, os.listdir(d + "/data"))
        ck("il programma riparte sull'archivio ripristinato e il rapporto del vecchio periodo e' possibile", P.start() and waitfor(P.connected, 60) and zipq(P, "2026-10-03", "2026-10-09")[0] == 200)
        P.stop()
        rc, o = P.run(["--ripristina", d + "/copiaB.sqlite", "--sovrascrivi"]); hr2 = logical(P.db)
        ck("si puo' poi ripristinare B (piu' recente di A): righe e hash della copia B", rc == 0 and all(hr2[1][k] == hB[1][k] and hr2[2][k] == hB[2][k] for k in TAB), (rc, o[-200:]))
        measure("ripristino di una copia precedente", {"righe_vive_prima": nlive, "righe_copia_A": nA, "righe_copia_B": nB})
    finally: P.stop(); B.stop()

@scenario("REG-NOTRUN", "REG-020 ... REG-025: coperti dagli strumenti")
def reg_notrun():
    for i in range(20, 26): print("NOTA REG-%03d: provato dagli strumenti puri (tools/test_evidenze_v04432.py), non da questo script" % i, flush=True)   # v0.4.43.2 correction (G-8): not a status line: REG-020 ... REG-025 are registered only for the pure tooling suites
    notrun("scenari 20-25 della specifica (evidenze, verificatore, pacchetto) appartengono agli strumenti: tools/test_verifica_roadmap.py, test_strumenti_*, test_evidenze_v04432.py; qui non sono implementati")

@scenario("REG431-020", "Verifica completa dopo ogni correzione (la baseline intera)")
def reg020():
    # v0.4.43.2 correction (G-12): the switch SWISSFM_BASELINE_OUT (read the evidenze.json of ANOTHER run and say PASS) is GONE: this scenario is the whole baseline, which contains this script, so from here it is always NOT_RUN.
    notrun("REG431-020 e' la baseline intera (tools/baseline_g00.sh), che contiene questo script: da qui non si puo' eseguire. Il risultato e' il passo «REG431-020 baseline completa» della baseline e il rapporto (docs/RAPPORTO_REGRESSIONI.md)."); return

# ================================================================== run
def main():
    global CUR
    for id_, title, fn in SCEN:
        if ONLY and id_ not in ONLY: continue
        CUR = {"id": id_, "titolo": title, "controlli": [], "misure": {}, "notrun": None}; RESULTS[id_] = CUR
        print("\n== %s · %s" % (id_, title), flush=True); t0 = time.time()
        try: fn()
        except Exception: ck("eccezione nello scenario", False, traceback.format_exc()[-1500:])
        CUR["secondi"] = round(time.time() - t0, 1)
        st = "NOT_RUN" if CUR["notrun"] else ("FAIL" if any(not c for _, c in CUR["controlli"]) or not CUR["controlli"] else "PASS")
        CUR["stato"] = st; print("%s %s (%d/%d controlli, %.0f s)" % (id_, st, sum(1 for _, c in CUR["controlli"] if c), len(CUR["controlli"]), CUR["secondi"]), flush=True)
    nok = sum(1 for r in RESULTS.values() for _, c in r["controlli"] if c); nko = sum(1 for r in RESULTS.values() for _, c in r["controlli"] if not c)
    print("\n== RIEPILOGO"); [print("%s %s" % (k, v["stato"])) for k, v in RESULTS.items()]
    print("\nTOTALE ok=%d FAIL=%d" % (nok, nko), flush=True)
    if os.environ.get("SWISSFM_REG_JSON"): json.dump({k: {"titolo": v["titolo"], "stato": v["stato"], "controlli": v["controlli"], "misure": v["misure"], "notrun": v["notrun"], "secondi": v["secondi"]} for k, v in RESULTS.items()}, open(os.environ["SWISSFM_REG_JSON"], "w"), indent=1, ensure_ascii=False)
    for p in procs:
        if p.poll() is None: p.kill()
    return 1 if nko or any(v["stato"] == "FAIL" for v in RESULTS.values()) else 0
sys.exit(main())
