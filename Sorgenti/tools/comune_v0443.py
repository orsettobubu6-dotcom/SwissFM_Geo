# v0.4.43, correction cycle 1 · helpers shared by tools/test_correzioni_v0443.py and tools/test_geo_ripristino_v0443.py: the program as a real process, an amqtt broker,
# the logical hash of the archive written again from the definition (design 25.3), a writer that publishes readings without end. Written from the probes of the independent audit.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os, sys, time, json, subprocess, signal, sqlite3, hashlib, threading, asyncio, datetime, http.client, io, zipfile, shutil
from decimal import Decimal
UTC = datetime.timezone.utc
RES = []

def check(name, cond, detail=""):
    RES.append((name, bool(cond)))
    print(("  PASS " if cond else "  FAIL ") + name + ("" if cond or detail == "" else " | " + str(detail)[:1500]), flush=True)
    return cond

LIMITI = []   # known limits: documented, observed, NOT solved. They are not PASS and are counted apart (correction 1: a documented limit must not inflate the number of passed checks).

def limite(name, cond, detail=""):
    """A KNOWN LIMIT of the product. cond True = the limit is observed as documented: reported as «LIMITE_NOTO», never as PASS, counted apart. cond False = the documented behaviour is gone (the limit was
    solved or changed): a FAIL, so that the documentation is brought up to date."""
    if cond:
        LIMITI.append(name)
        print("  LIMITE_NOTO " + name, flush=True)
    else:
        RES.append((name, False))
        print("  FAIL " + name + " | il limite documentato non si osserva piu' (risolto o cambiato): aggiornare la documentazione e il test " + str(detail)[:1200], flush=True)
    return bool(cond)

def sec(t): print("\n== " + t, flush=True)
def note(t): print("       " + str(t)[:1500], flush=True)
def iso(dt): return dt.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
def H(n): return datetime.timedelta(hours=n)

def summary():
    ko = [n for n, c in RES if not c]
    print("\nTOTALE ok=%d FAIL=%d" % (len(RES) - len(ko), len(ko)) + (" LIMITE_NOTO=%d" % len(LIMITI) if LIMITI else ""), flush=True)
    return 1 if ko else 0

# ---------------- the logical hash, from the definition of the design (25.3) ----------------
DEFN = [("letture", ["id", "codice", "indirizzo", "valore_chiave", "osservata_utc", "valore_milli", "qualita", "ricevuta_utc", "motivo", "ora_fonte"], "id"),
        ("scarti", ["id", "ricevuto_utc", "indirizzo", "motivo", "contenuto"], "id"),
        ("stime", ["codice_co2", "osservata_utc", "persone"], "codice_co2,osservata_utc"),
        ("cursori", ["nome", "ultimo_id"], "nome"), ("abbonamenti", ["indirizzo"], "indirizzo"),
        ("archivio_meta", ["chiave", "valore"], "chiave"), ("modifiche", ["id", "quando_utc", "cosa"], "id")]

def real_text(x):
    t = format(Decimal(repr(float(x))), "f")
    return t if "." in t else t + ".0"

def field(v):
    if v is None: return b"N0:"
    if isinstance(v, int): b = str(v).encode(); return b"I" + str(len(b)).encode() + b":" + b
    if isinstance(v, bytes): return b"B" + str(len(v)).encode() + b":" + v
    if isinstance(v, float): b = real_text(v).encode(); return b"R" + str(len(b)).encode() + b":" + b
    b = v.encode("utf-8"); return b"T" + str(len(b)).encode() + b":" + b

def logical(path):
    """(hash, rows per table, hash per table) of the archive at «path»"""
    c = sqlite3.connect("file:" + path + "?mode=ro", uri=True, timeout=60)
    try:
        lines = ["impronta logica v1\n"]; counts = {}; tabs = {}
        for name, cols, order in DEFN:
            h = hashlib.sha256(); h.update(("tabella %s\n" % name).encode()); n = 0
            if c.execute("select 1 from sqlite_master where type='table' and name=?", (name,)).fetchone():
                have = {r[1] for r in c.execute("pragma table_info(%s)" % name)}
                for row in c.execute("select %s from %s order by %s" % (",".join(k if k in have else "''" for k in cols), name, order)):
                    h.update(b"".join(field(v) for v in row) + b"\n"); n += 1
            h.update(("fine %s %d\n" % (name, n)).encode())
            lines.append("%s %d %s\n" % (name, n, h.hexdigest())); counts[name] = n; tabs[name] = h.hexdigest()
        return hashlib.sha256("".join(lines).encode()).hexdigest(), counts, tabs
    finally:
        c.close()

def write_reference(copy_path, base_reference):
    """Rewrites the .verifica.json of a copy that someone changed, so that EVERYTHING in it agrees with the changed file (size, SHA-256, tables, hash): what an attacker who changes both files does."""
    h, counts, tabs = logical(copy_path)
    ref = json.load(open(base_reference))
    ref["impronta"] = h; ref["righe_totali"] = sum(counts.values())
    ref["tabelle"] = {k: {"righe": counts[k], "hash": tabs[k]} for k in counts}
    ref["file_sha256"] = hashlib.sha256(open(copy_path, "rb").read()).hexdigest(); ref["file_byte"] = os.path.getsize(copy_path)
    json.dump(ref, open(copy_path + ".verifica.json", "w"), indent=1)

# ---------------- broker amqtt ----------------
class Broker:
    def __init__(s, port): s.port = port; s.up = False
    def start(s):
        from amqtt.broker import Broker as B
        s.ev = threading.Event()
        def run():
            s.loop = asyncio.new_event_loop(); asyncio.set_event_loop(s.loop)
            s.b = B({"listeners": {"default": {"type": "tcp", "bind": "127.0.0.1:%d" % s.port}},
                     "plugins": {"amqtt.plugins.authentication.AnonymousAuthPlugin": {"allow_anonymous": True}}}, loop=s.loop)
            s.loop.run_until_complete(s.b.start()); s.ev.set(); s.loop.run_forever()
        s.t = threading.Thread(target=run, daemon=True); s.t.start(); assert s.ev.wait(20); s.up = True
    def stop(s):
        if not s.up: return
        s.up = False
        try: asyncio.run_coroutine_threadsafe(s.b.shutdown(), s.loop).result(15)
        except Exception: pass
        s.loop.call_soon_threadsafe(s.loop.stop); s.t.join(10)

def publish(port, msgs, qos=1):
    import paho.mqtt.client as mqtt
    p = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2); p.connect("127.0.0.1", port); p.loop_start()
    for t, pl in msgs: p.publish(t, pl, qos=qos).wait_for_publish(60)
    p.loop_stop(); p.disconnect()

# ---------------- the program ----------------
class Prog:
    def __init__(s, dll, work, port, cfg=None, db=None, extra_env=None):
        s.dll = dll; s.work = work; s.port = port
        s.cfg = cfg or work + "/data/sensori.json"; s.db = db or work + "/data/sensori.sqlite"; s.p = None
        s.env = dict(os.environ, RACCOGLITORE_CONFIG=s.cfg, RACCOGLITORE_DB=s.db, RACCOGLITORE_SENZA_BROWSER="1", RACCOGLITORE_PORTA=str(port),
                     NO_PROXY="*", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
        if extra_env: s.env.update(extra_env)
    def start(s, wait_up=True):
        s.log = open(s.work + "/prog_%d.log" % int(time.time() * 1000), "ab")
        s.p = subprocess.Popen(["dotnet", s.dll], env=s.env, cwd=s.work, stdout=s.log, stderr=s.log, stdin=subprocess.DEVNULL)
        if wait_up:
            t = time.time()
            while time.time() - t < 60:
                if s.http("GET", "/pagina/stato", timeout=3)[0] == 200: return True
                time.sleep(0.3)
            return False
        return True
    def stop(s):
        if s.p and s.p.poll() is None:
            s.p.send_signal(signal.SIGTERM)
            try: s.p.wait(30)
            except Exception: s.p.kill(); s.p.wait(10)
        s.p = None
    def run(s, args, env=None, timeout=300):
        r = subprocess.run(["dotnet", s.dll] + args, env=env or s.env, cwd=s.work, capture_output=True, text=True, timeout=timeout)
        return r.returncode, r.stdout + r.stderr
    def http(s, method, path, timeout=120):
        c = http.client.HTTPConnection("127.0.0.1", s.port, timeout=timeout)
        try:
            c.request(method, path, headers={"Host": "127.0.0.1:%d" % s.port}); r = c.getresponse(); b = r.read()
            return r.status, {k.lower(): v for k, v in r.getheaders()}, b
        except Exception as e: return 0, {}, repr(e).encode()
        finally: c.close()
    def status(s):
        st, h, b = s.http("GET", "/pagina/stato", timeout=5)
        return json.loads(b) if st == 200 else None
    def connected(s): return (s.status() or {}).get("collegamento", {}).get("stato") == "CONNECTED"

def rows(db):
    c = sqlite3.connect("file:%s?mode=ro" % db, uri=True, timeout=30)
    try: return c.execute("select count(*) from letture").fetchone()[0]
    finally: c.close()

def waitfor(fn, secs, step=0.3):
    t = time.time()
    while time.time() - t < secs:
        try:
            if fn(): return True
        except Exception: pass
        time.sleep(step)
    return False

def zipfiles(b):
    z = zipfile.ZipFile(io.BytesIO(b)); return {n: z.read(n) for n in z.namelist()}
def readdir(d): return {n: open(os.path.join(d, n), "rb").read() for n in sorted(os.listdir(d))}
def diffnames(a, b): return sorted(n for n in set(a) | set(b) if a.get(n) != b.get(n))
def ls(d): return sorted(os.listdir(d)) if os.path.isdir(d) else None
def crashed(o): return "Unhandled exception" in o or "   at " in o or "Exception:" in o
