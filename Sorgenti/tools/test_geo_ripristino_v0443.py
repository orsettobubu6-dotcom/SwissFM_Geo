# v0.4.43, correction cycle 1 (audit SP-2): what the REAL SwissFM program does when the collector's archive_id changes after a restore.
# The real Geo program (src/SwissFm.Api, its real CollectorPullHostedService and ingestion) is started as a process and pulls from a FAKE collector that keeps the agreed
# contract of GET /api/letture (same JSON, same cursor rule «dopo», same archivio_id). The fake collector is used, not the real one, because the scenario needs ids that are
# REUSED after a restore with exact control of instants; the real collector's restore (new archivio_id, ids kept from the copy) is proved by test_correzioni_v0443.py.
# Geo listens ONLY on port 8765 (hard-coded, ListenLocalhost(8765)). To never touch a program of the user that may already use 8765, this script runs itself in a PRIVATE network
# namespace (`unshare -n`, needs root, Linux): inside it 8765 is a different port from the host's. It says so when it starts. The host's 8765 is never opened or probed.
# Use:  python3 tools/test_geo_ripristino_v0443.py <repository root> <empty work folder>      (about 5 minutes: Geo pulls every 60 seconds)
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os, sys, subprocess
if "--dentro" not in sys.argv:
    if os.geteuid() != 0 or not os.path.exists("/usr/bin/unshare"):
        print("NOT RUN: serve root e `unshare` per isolare la porta 8765 (Geo la usa sempre).", flush=True); sys.exit(2)
    print("(isolamento: la prova gira in uno spazio di rete privato; la porta 8765 del computer non viene toccata)", flush=True)
    sys.exit(subprocess.call(["unshare", "-n", "--kill-child", sys.executable, os.path.abspath(__file__)] + sys.argv[1:] + ["--dentro"]))
sys.argv.remove("--dentro")
import json, time, shutil, sqlite3, datetime, threading, http.client, http.cookiejar, re, uuid, urllib.parse, fcntl, socket, struct
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
# bring the loopback interface up (no `ip` tool needed): SIOCSIFFLAGS
s_ = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
fl = struct.unpack("16sH14x", fcntl.ioctl(s_.fileno(), 0x8913, struct.pack("16sH14x", b"lo", 0)))[1]
fcntl.ioctl(s_.fileno(), 0x8914, struct.pack("16sH14x", b"lo", fl | 1)); s_.close()
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2]); DB = WORK + "/swissfm.sqlite"
DLL = ROOT + "/src/SwissFm.Api/bin/Release/net10.0/SwissFm.Api.dll"
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK + "/tmp")
SITE = WORK + "/site"; os.makedirs(SITE + "/web/dist/assets"); os.symlink(ROOT + "/db", SITE + "/db")
open(SITE + "/web/dist/index.html", "w").write("<!doctype html><title>t</title>")
CPORT = 18766
env = dict(os.environ, SWISSFM_COLLECTOR_URL="http://127.0.0.1:%d" % CPORT, SWISSFM_COLLECTOR_KEY="chiave-0443", SWISSFM_GPKG=WORK + "/nessun.gpkg", SWISSFM_DB=DB,
           NO_PROXY="localhost,127.0.0.1", TMPDIR=WORK + "/tmp", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
ok = fail = 0
def sec(t): print("\n== " + t, flush=True)
def check(name, cond, detail=""):
    global ok, fail
    if cond: ok += 1
    else: fail += 1
    print(("  PASS " if cond else "  FAIL ") + name + (" | " + str(detail)[:600] if detail != "" and not cond else ""), flush=True)
def note(t): print("       " + str(t), flush=True)
import pty
def cli(args, secrets=()):
    m, s = pty.openpty(); p = subprocess.Popen(["dotnet", DLL] + args, stdin=s, stdout=s, stderr=s, env=env, cwd=SITE); os.close(s)
    for x in secrets: time.sleep(2.5); os.write(m, (x + "\r").encode())
    out = b""
    try:
        while True:
            d = os.read(m, 4096)
            if not d: break
            out += d
    except OSError: pass
    return p.wait(), out.decode(errors="replace").replace("\r", "")
def sql(q, a=()):
    c = sqlite3.connect(DB, timeout=20)
    try: r = c.execute(q, a).fetchall(); c.commit(); return r
    finally: c.close()
seq = [0]
def raw(method, path, headers=None, data=None, cookie=None):
    c = http.client.HTTPConnection("127.0.0.1", 8765, timeout=60); h = dict(headers or {})
    if cookie: h["Cookie"] = cookie
    try:
        c.request(method, path, body=data, headers=h); r = c.getresponse(); b = r.read(); return r.status, {k.lower(): v for k, v in r.getheaders()}, b
    except Exception as e: return 0, {}, repr(e).encode()
    finally: c.close()
class S:
    def __init__(s, u, p):
        c, h, b = raw("POST", "/api/auth/login", {"Content-Type": "application/json"}, json.dumps({"username": u, "password": p}).encode())
        s.status = c; s.csrf = json.loads(b)["csrf"] if c == 200 else None
        m = re.search(r"swissfm_net_sid=([^;]+)", h.get("set-cookie", "")); s.cookie = "swissfm_net_sid=" + m.group(1) if m else None
    def post(s, path, body):
        seq[0] += 1
        c, hh, b = raw("POST", path, {"Content-Type": "application/json", "Idempotency-Key": "v0443-geo-%012d" % seq[0], "X-CSRF-Token": s.csrf}, json.dumps(body).encode(), s.cookie)
        try: return c, json.loads(b or b"null")
        except Exception: return c, b.decode(errors="replace")
PW = "Passw0rd-lunga-capo!"
sec("Preparazione (programma vero, banca dati nuova)")
c, o = cli(["--prepare"]); check("banca dati preparata", c == 0, o)
c, o = cli(["--bootstrap-admin", "capo"], [PW, PW]); check("amministratore creato", c == 0, o)
log = open(WORK + "/api.log", "ab"); server = subprocess.Popen(["dotnet", DLL], env=env, cwd=SITE, stdout=log, stderr=log, stdin=subprocess.DEVNULL)
import atexit
def stop():
    try: server.terminate(); server.wait(15)
    except Exception: server.kill()
atexit.register(stop)
def iso(dt): return dt.strftime("%Y-%m-%dT%H:%M:%SZ")
NOW = datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0)
def ago(minutes): return iso(NOW - datetime.timedelta(minutes=minutes))
class Fake:
    def __init__(s): s.rows = []; s.archive_id = str(uuid.uuid4()); s.requests = []; s.lock = threading.Lock()
    def page(s, dopo, limite):
        sel = [r for r in s.rows if r["id"] > dopo]; out = sel[:limite]; top = out[-1]["id"] if out else dopo
        return {"letture": out, "ultimo_id": top, "altre": len(sel) > limite, "archivio_id": s.archive_id}
F = Fake()
def rd(i, minutes, value): return {"id": i, "indirizzo": "edificio/sala/co2", "valore_chiave": "", "osservata_utc": ago(minutes), "valore": value, "qualita": "VALID"}
class H(BaseHTTPRequestHandler):
    def log_message(s, *a): pass
    def do_GET(s):
        u = urllib.parse.urlparse(s.path); q = urllib.parse.parse_qs(u.query)
        if u.path != "/api/letture": s.send_response(404); s.end_headers(); return
        with F.lock: F.requests.append({"t": time.time(), "dopo": int(q.get("dopo", ["-1"])[0]), "da": q.get("da", [None])[0]})
        if s.headers.get("X-Chiave") != "chiave-0443": s.send_response(401); s.end_headers(); return
        body = json.dumps(F.page(int(q["dopo"][0]), int(q["limite"][0]))).encode()
        s.send_response(200); s.send_header("Content-Type", "application/json"); s.send_header("Content-Length", str(len(body))); s.end_headers(); s.wfile.write(body)
srv = ThreadingHTTPServer(("127.0.0.1", CPORT), H); srv.daemon_threads = True; threading.Thread(target=srv.serve_forever, daemon=True).start()
def wait(cond, seconds=150):
    end = time.time() + seconds
    while time.time() < end:
        try:
            if cond(): return True
        except Exception: pass
        time.sleep(1)
    return False
check("Geo parte", wait(lambda: raw("GET", "/api/health")[0] == 200, 60))
capo = S("capo", PW); check("accesso come amministratore", capo.status == 200, capo.status)
Y = datetime.date.today().year
c, j = capo.post("/api/portfolios", {"name": "Portafoglio ripristino"}); P1 = j["id"]
sql("INSERT INTO buildings(egid,name,municipality,canton,source) VALUES(900000043,'Edificio Prova 43','Mendrisio','TI','manual')"); B1 = sql("SELECT id FROM buildings WHERE egid=900000043")[0][0]
c, j = capo.post("/api/membership", {"portfolio_id": P1, "building_id": B1, "valid_from": "%d-01-01" % (Y - 1), "valid_to": None, "evidence_ref": "Prova"}); check("edificio nel portafoglio", c == 200, (c, j))
c, j = capo.post("/api/fm/telemetry/devices", {"portfolio_id": P1, "building_id": B1, "asset_id": None, "device_code": "GW-43", "protocol": "MQTT", "manufacturer": "", "model": "", "serial_number": "", "status": "ACTIVE", "commissioned_on": None, "evidence_ref": "Verbale posa"}); DEV = j.get("id")
c, j = capo.post("/api/fm/telemetry/points", {"portfolio_id": P1, "building_id": B1, "asset_id": None, "device_id": DEV, "channel_code": "CO2-SALA", "label": "Canale CO2", "sensor_family": 13, "metric_code": "co2", "unit_code": "ppm", "reading_kind": "INSTANT", "origin": "SENSOR", "sampling_seconds": 300, "privacy_class": "BUILDING", "evidence_ref": "Verbale posa"}); PT = j.get("id"); check("canale", c == 200, (c, j))
c, j = capo.post("/api/fm/telemetry/live/bindings", {"portfolio_id": P1, "point_id": PT, "topic": "edificio/sala/co2", "value_key": "", "min_interval_seconds": 60, "evidence_ref": "Verbale posa"}); check("collegamento", c == 200, (c, j))
def instants(): return {r[0] for r in sql("SELECT observed_at_utc FROM fm_telemetry_samples_v031 WHERE point_id=?", (PT,))}
def n(): return len(instants())
def round_after(t0, extra=4):
    """Wait for a pull round that started after t0 and had time to finish."""
    ok_ = wait(lambda: any(r["t"] > t0 for r in F.requests), 150); time.sleep(extra); return ok_

sec("1 · Geo legge un archivio con 20 letture (ids 1-20, ogni 5 minuti)")
F.rows = [rd(i, 120 - 5 * i, 400 + i) for i in range(1, 21)]
check("Geo salva le 20 letture", wait(lambda: n() == 20, 120), n())
ORIG = instants()
sec("2 · RIPRISTINO con una copia di 10 letture e NUOVO archivio_id (come fa il raccoglitore dalla 0.4.43): ids 1-10 uguali, poi 5 letture nuove (ids 11-15) e una di 10 giorni fa (id 16)")
t0 = time.time(); F.archive_id = str(uuid.uuid4()); F.rows = [rd(i, 120 - 5 * i, 400 + i) for i in range(1, 11)]
check("Geo vede l'archivio cambiato e rilegge dall'inizio (richiesta con dopo=0 e da=)", wait(lambda: any(r["t"] > t0 and r["dopo"] == 0 and r["da"] for r in F.requests), 150))
time.sleep(4)
check("le letture 1-10 sono ignorate come duplicate dall'istante: restano 20 (non 30)", n() == 20, n())
note("LIMITE: le 10 letture 11-20 di Geo non sono piu' nell'archivio ripristinato; Geo le tiene (non le cancella mai): letture «fantasma» (ghost).")
t1 = time.time(); F.rows += [rd(11 + k, 12 - 2 * k, 700 + k) for k in range(5)] + [{"id": 16, "indirizzo": "edificio/sala/co2", "valore_chiave": "", "osservata_utc": iso(NOW - datetime.timedelta(days=10)), "valore": 555, "qualita": "VALID"}]
round_after(t1)
new = instants() - ORIG
check("le 5 letture NUOVE dopo il ripristino arrivano tutte in Geo (nessuna persa, grazie all'identita' nuova)", len(new) == 5 and n() == 25, (len(new), n()))
check("la lettura di 10 giorni fa non entra in Geo (Geo non prende letture piu' vecchie di 7 giorni): LIMITE DOCUMENTATO", ago(0)[:0] == "" and (iso(NOW - datetime.timedelta(days=10)) not in instants()), n())
sec("3 · CONTROLLO: lo stesso ripristino SENZA cambiare archivio_id (il comportamento della 0.4.42, che l'audit ha trovato)")
# cursor of Geo is now 16; the restored archive (same identity) has 10 old readings and 8 NEW ones with ids 11-18: Geo asks dopo=16 and never sees ids 11-15
before = instants(); t2 = time.time()
F.rows = [rd(i, 120 - 5 * i, 400 + i) for i in range(1, 11)] + [rd(11 + k, 200 - 10 * k, 900 + k) for k in range(8)]
round_after(t2)
got = instants() - before
check("senza cambio di identita' Geo prende solo gli ids oltre il suo cursore (2 su 8: gli ids 17 e 18): le altre 6 letture nuove sono PERSE per sempre", len(got) == 2, len(got))
note("e' il difetto che la nuova identita' al ripristino evita (sezione 2)")
sec("Esito")
print("\nTOTALE ok=%d FAIL=%d" % (ok, fail)); stop(); srv.shutdown()
sys.exit(1 if fail else 0)
