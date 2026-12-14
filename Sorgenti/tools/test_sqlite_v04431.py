# v0.4.43.1 (fase E, design 26.4) - SQLite, concorrenza e backup sul programma VERO (processi): DB-003, DB-004, DB-005 (e R-2), DB-006, DB-007, DB-008, DB-009, DB-019 (NOT_RUN),
# e le prove «expected-current» del rapporto Collector-Geo dopo un ripristino (GEO-1 … GEO-5: documentano com'e' ORA, NON dicono che il problema e' risolto: «Trasferito a G02», design 26.5).
# Le altre prove DB (integrity_check, foreign_key_check, copie incomplete o corrotte, ripristino interrotto in ogni punto, versione precedente, configurazioni, conteggi, hash logici, percorsi Unicode,
# filesystem Linux) sono nei controlli di contratto V04431Checks3.cs (stesso processo, guasti provocati con Copia.PuntoDiGuasto).
# Il programma costruito come processo (`dotnet <dll>`), porte 18766 e 18885 (mai le porte vietate), RACCOGLITORE_SENZA_BROWSER=1. DB-008 gira come utente «nobody» (serve root: setpriv);
# DB-009 usa un file system tmpfs montato qui (serve root e mount): dove non si puo', la prova stampa «NOT_RUN <motivo>» e NON conta come superata.
# Uso: python3 tools/test_sqlite_v04431.py <radice del repository> <cartella di lavoro vuota>      Esce con 1 se un controllo fallisce.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import http.client as _hc
import os, sys, time, subprocess, json, shutil, sqlite3, datetime, signal, hashlib, glob
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2])
DLL = os.environ.get("SWISSFM_DLL") or ROOT + "/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK + "/data")
DATA = WORK + "/data"; CFG = DATA + "/sensori.json"; DB = DATA + "/sensori.sqlite"; LOG = WORK + "/raccoglitore.log"
P1, P2 = 18766, 18885; KEY = "chiave-di-prova-04431-sqlite-abcdefgh"
UTC = datetime.timezone.utc
def env_for(port, db=DB, cfg=CFG): return dict(os.environ, RACCOGLITORE_CONFIG=cfg, RACCOGLITORE_DB=db, RACCOGLITORE_SENZA_BROWSER="1", RACCOGLITORE_PORTA=str(port), NO_PROXY="*", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
ok = fail = notrun = 0
def sec(t): print("\n== " + t, flush=True)
def check(name, cond, detail=""):
    global ok, fail
    if cond: ok += 1
    else: fail += 1
    print(("  PASS " if cond else "  FAIL ") + name + ((" | " + str(detail)[:1500]) if (detail != "" and not cond) else ""), flush=True)
def not_run(name, why):
    global notrun
    notrun += 1; print("  NOT_RUN " + name + " | " + why, flush=True)
logf = open(LOG, "ab"); procs = []
def start(port=P1, db=DB, cfg=CFG, out=None):
    p = subprocess.Popen(["dotnet", DLL], env=env_for(port, db, cfg), cwd=WORK, stdout=out or logf, stderr=out or logf, stdin=subprocess.DEVNULL); procs.append(p); return p
def stop(p, limit=30):
    if p is None or p.poll() is not None: return
    p.send_signal(signal.SIGTERM)
    try: p.wait(limit)
    except Exception: p.kill()
import atexit
def _cleanup():
    for p in procs:
        try:
            if p.poll() is None: p.kill()
        except Exception: pass
    subprocess.call(["umount", WORK + "/tmpfs"], stderr=subprocess.DEVNULL) if os.path.ismount(WORK + "/tmpfs") else None
atexit.register(_cleanup)
def http(path, port=P1, key=True):
    c = _hc.HTTPConnection("127.0.0.1", port, timeout=20)
    try:
        c.request("GET", path, headers={"Host": "127.0.0.1:%d" % port, **({"X-Chiave": KEY} if key else {})}); r = c.getresponse(); b = r.read(); return r.status, b
    except Exception as e: return 0, repr(e).encode()
    finally: c.close()
def getj(path, port=P1):
    s, b = http(path, port)
    try: return s, json.loads(b)
    except Exception: return s, None
def wait_up(port=P1, secs=40):
    t = time.time()
    while time.time() - t < secs:
        if http("/api/stato", port)[0] == 200: return True
        time.sleep(0.3)
    return False
DLL_USER = DLL   # replaced in DB-008: a copy of the build that «nobody» can read (the clean copy of the baseline is in a folder only its owner can enter)
def cli(args, db=DB, cfg=CFG, user=None, timeout=120):
    cmd = ["dotnet", (DLL_USER if user else DLL)] + args
    if user: cmd = ["setpriv", "--reuid=%d" % user, "--regid=%d" % user, "--clear-groups"] + cmd
    t0 = time.time()
    r = subprocess.run(cmd, env=env_for(0, db, cfg), cwd=("/tmp" if user else WORK), capture_output=True, text=True, timeout=timeout)
    return r.returncode, (r.stdout + r.stderr), time.time() - t0
def sha(p): return hashlib.sha256(open(p, "rb").read()).hexdigest()
def count(db, t="letture"):
    c = sqlite3.connect("file:%s?mode=ro" % db, uri=True); n = c.execute("SELECT COUNT(*) FROM " + t).fetchone()[0]; c.close(); return n
def integrity(db):
    c = sqlite3.connect("file:%s?mode=ro" % db, uri=True); r = c.execute("PRAGMA integrity_check").fetchone()[0]; f = c.execute("PRAGMA foreign_key_check").fetchall(); c.close(); return r == "ok" and not f
def iso(dt): return dt.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
def append(db, n, start_dt, v0=1000000, step_min=15):
    c = sqlite3.connect(db, timeout=60); rows = []; t = start_dt; v = v0
    for i in range(n): rows.append(("CNT", "vero/cnt", "v", iso(t), v, "VALID", iso(t), "", "SENSORE")); t += datetime.timedelta(minutes=step_min); v += 250
    c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)", rows); c.commit(); c.close()
def msg(path, port=P1): return open(path, errors="replace").read()
cfg = {"ascolto": {"indirizzo": "localhost", "porta": P1, "chiave": KEY},
       "sensori": [{"codice": "CNT", "nome": "Contatore", "indirizzo": "vero/cnt", "valore": "v", "unita": "kWh", "tipo": "CUMULATIVE", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 900}]}
json.dump(cfg, open(CFG, "w"), indent=2)
cfg2 = dict(cfg, ascolto=dict(cfg["ascolto"], porta=P2)); CFG2 = DATA + "/sensori-2.json"; json.dump(cfg2, open(CFG2, "w"), indent=2)   # the second program has its own port: it must be stopped by the archive, not by the port
T0 = datetime.datetime(2026, 11, 1, tzinfo=UTC)

# ------------------------------------------------------------------------------------------------------------------------
sec("Preparazione: il programma crea l'archivio, 400 letture scritte a programma fermo")
p = start(); check("il programma parte", wait_up()); stop(p)
append(DB, 400, T0)
check("archivio con 400 letture", count(DB) == 400, count(DB))

sec("DB-003 apertura simultanea di due processi")
p1 = start(); check("il primo processo e' su", wait_up())
before = count(DB)
out2 = open(WORK + "/p2.log", "wb"); p2 = start(P2, cfg=CFG2, out=out2); t0 = time.time()
try: rc = p2.wait(20)
except Exception: rc = None; p2.kill()
out2.close(); dt = time.time() - t0; text = msg(WORK + "/p2.log")
check("DB-003 il secondo processo si ferma con uscita 4 entro 15 s e dice perche'", rc == 4 and dt < 15 and "sta già usando questo archivio" in text, (rc, dt, text[:300]))
check("DB-003 il primo processo risponde ancora e l'archivio e' integro e invariato", http("/api/stato")[0] == 200 and integrity(DB) and count(DB) == before)
sec("DB-005 / R-2 il file .lock cancellato (con configurazione)")
os.remove(DB + ".lock")
out2 = open(WORK + "/p2.log", "wb"); p2 = start(P2, cfg=CFG2, out=out2); t0 = time.time()
try: rc = p2.wait(25)
except Exception: rc = None; p2.kill()
out2.close(); dt = time.time() - t0; text = msg(WORK + "/p2.log")
check("DB-005 con il .lock cancellato il secondo processo si ferma con 4 in meno di 15 s (prima: 30 s di attesa, il processo sembrava avviato)", rc == 4 and dt < 15 and "anche se il file «.lock» non c'è più" in text, (rc, dt, text[:300]))
rc, out, dt = cli(["--ripristina", WORK + "/nonc.sqlite", "--sovrascrivi"])
check("DB-005 il ripristino col programma acceso e il .lock cancellato non parte (copia inesistente: nessun tocco)", rc != 0 and integrity(DB))
stop(p1)

sec("R-2 il primo programma SENZA configurazione, il .lock cancellato, un secondo programma")
os.makedirs(WORK + "/noc", exist_ok=True); NDB = WORK + "/noc/sensori.sqlite"; NCFG = WORK + "/noc/non-c-e.json"; NCFG2 = WORK + "/noc/non-c-e-2.json"
pa = start(P1, NDB, NCFG); check("il programma senza configurazione parte", wait_up())
time.sleep(1.0); os.path.exists(NDB + ".lock") and os.remove(NDB + ".lock")
out2 = open(WORK + "/p2.log", "wb"); p2 = start(P2, NDB, NCFG, out=out2); t0 = time.time()
try: rc = p2.wait(25)
except Exception: rc = None; p2.kill()
out2.close(); dt = time.time() - t0; text = msg(WORK + "/p2.log")
check("R-2 senza configurazione e con il .lock cancellato il secondo processo si ferma con 4 in meno di 15 s", rc == 4 and dt < 15, (rc, dt, text[:300]))
stop(pa)

sec("DB-004 lock residuo dopo un crash: kill -9, il file .lock resta, il programma riparte e l'archivio e' integro")
p = start(); check("parte", wait_up())
c = sqlite3.connect(DB, timeout=30); c.execute("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES('CNT','vero/cnt','v','2026-12-01T00:00:00Z',9,'VALID','2026-12-01T00:00:00Z','','SENSORE')"); c.commit(); c.close()
n = count(DB); p.send_signal(signal.SIGKILL); p.wait(); time.sleep(0.5)
check("DB-004 dopo il kill -9 il file .lock c'e' ancora (ma il blocco no)", os.path.exists(DB + ".lock"))
p = start(); up = wait_up()
check("DB-004 il programma riparte con il .lock residuo, nessun falso «un altro programma»", up and integrity(DB) and count(DB) == n, (up, n))
check("DB-004 la riga confermata prima del kill c'e' (il WAL e' stato ripreso)", count(DB) == 401, count(DB))
stop(p)

sec("DB-006 / R-2 processo esterno: lettore in WAL, lettore con transazione in modo DELETE, lettore fermo")
p = start(); wait_up()
rdr = sqlite3.connect("file:%s?mode=ro" % DB, uri=True); rdr.execute("BEGIN"); rdr.execute("SELECT COUNT(*) FROM letture").fetchone()
rc, out, dt = cli(["--copia-sicurezza", WORK + "/c1.sqlite"])
check("DB-006 con un lettore esterno in WAL e il programma acceso la copia riesce (nessun blocco)", rc == 0 and os.path.exists(WORK + "/c1.sqlite") and "Copia scritta" in out, (rc, out[:300]))
rdr.close(); stop(p)
c = sqlite3.connect(DB, timeout=30); c.execute("PRAGMA journal_mode=DELETE"); c.close()
holder = subprocess.Popen([sys.executable, "-c", "import sqlite3,sys,time;c=sqlite3.connect('file:%s?mode=ro',uri=True);c.execute('BEGIN');c.execute('SELECT COUNT(*) FROM letture').fetchone();print('pronto',flush=True);time.sleep(60)" % DB], stdout=subprocess.PIPE, text=True)
holder.stdout.readline(); h0 = sha(DB)
rc, out, dt = cli(["--ripristina", WORK + "/c1.sqlite", "--sovrascrivi"])
check("R-2 un processo esterno con una transazione aperta su un archivio in modo DELETE: il ripristino e' rifiutato con 4 e l'archivio e' com'era", rc == 4 and sha(DB) == h0 and "ha ancora aperto l'archivio" in out and not glob.glob(DB + ".*ripristino-*") and not glob.glob(DB + ".preimmagine-*"), (rc, out[:300]))
holder.kill(); holder.wait()
holder2 = subprocess.Popen([sys.executable, "-c", "import sqlite3,time;c=sqlite3.connect('file:%s?mode=ro',uri=True);print('pronto',flush=True);time.sleep(60)" % DB], stdout=subprocess.PIPE, text=True)
holder2.stdout.readline()
rc, out, dt = cli(["--ripristina", WORK + "/c1.sqlite", "--sovrascrivi"])
check("R-2 LIMITE dichiarato (expected-current, design 26.4.3): un lettore esterno con la connessione aperta ma FERMA su un archivio in modo DELETE non si vede, il ripristino riesce (nessun danno: il lettore resta sul vecchio file)", rc == 0 and integrity(DB), (rc, out[:300]))
holder2.kill(); holder2.wait()

sec("DB-007 database occupato (processo esterno con il blocco esclusivo): la copia da riga di comando e' rifiutata entro il tempo previsto")
c = sqlite3.connect(DB, timeout=30); c.execute("PRAGMA journal_mode=DELETE"); c.close()
ex = sqlite3.connect(DB, timeout=30, isolation_level=None); ex.execute("BEGIN EXCLUSIVE")
rc, out, dt = cli(["--copia-sicurezza", WORK + "/c2.sqlite"])
check("DB-007 copia con il file occupato: uscita diversa da zero entro 20 s, nessun file, nessun residuo, frase in italiano", rc != 0 and dt < 20 and not os.path.exists(WORK + "/c2.sqlite") and not glob.glob(WORK + "/c2.sqlite.parziale-*") and len(out.strip()) > 0, (rc, dt, out[:300]))
ex.execute("ROLLBACK"); ex.close()

sec("DB-008 permessi insufficienti (utente «nobody», serve root)")
if os.geteuid() != 0 or shutil.which("setpriv") is None: not_run("DB-008", "serve root e setpriv per eseguire il programma come un altro utente")
else:
    import tempfile
    ND = tempfile.mkdtemp(prefix="sq_nobody_", dir="/tmp"); os.makedirs(ND + "/ro"); os.makedirs(ND + "/rw")   # under /tmp, not under WORK: «nobody» must be able to reach it (WORK may be inside a folder it cannot enter); removed at the end
    import atexit as _ax; _ax.register(lambda: shutil.rmtree(ND, ignore_errors=True))
    shutil.copy(DB, ND + "/rw/sensori.sqlite"); shutil.copy(CFG, ND + "/rw/sensori.json")
    for d in (ND, ND + "/ro", ND + "/rw"): os.chmod(d, 0o755)
    for f in (ND + "/rw/sensori.sqlite", ND + "/rw/sensori.json"): os.chown(f, 65534, 65534)
    os.chown(ND + "/rw", 65534, 65534)   # the folder of the archive is the user's; the read-only one belongs to root
    shutil.copytree(os.path.dirname(DLL), ND + "/bin"); DLL_USER = ND + "/bin/" + os.path.basename(DLL)
    for f in (WORK + "/c1.sqlite", WORK + "/c1.sqlite.verifica.json"):
        if os.path.exists(f): shutil.copy(f, ND + "/" + os.path.basename(f))
    for r_, ds_, fs_ in os.walk(ND):
        os.chmod(r_, 0o755)
        for f_ in fs_: os.chmod(os.path.join(r_, f_), 0o644)
    os.chmod(ND + "/rw/sensori.sqlite", 0o644)
    probe, _, _ = cli(["--aiuto"], user=65534)
    if probe != 0: not_run("DB-008", "il programma non parte come «nobody» su questa macchina (percorsi non leggibili): uscita %s" % probe)
    else:
        a = ND + "/rw/sensori.sqlite"
        rc, out, dt = cli(["--copia-sicurezza", ND + "/ro/c.sqlite"], db=a, cfg=ND + "/rw/sensori.json", user=65534)
        check("DB-008 copia dentro una cartella dove l'utente non puo' scrivere: uscita diversa da zero, frase sul permesso, nessun file", rc != 0 and not os.path.exists(ND + "/ro/c.sqlite") and ("permess" in out.lower() or "accesso" in out.lower() or "scrivere" in out.lower() or "disco" in out.lower()), (rc, out[:300]))
        h = sha(a)
        os.chmod(a, 0o444); os.chmod(ND + "/rw", 0o555)
        rc, out, dt = cli(["--ripristina", ND + "/c1.sqlite", "--sovrascrivi"], db=a, cfg=ND + "/rw/sensori.json", user=65534)
        check("DB-008 ripristino di un archivio in una cartella non scrivibile: rifiutato, l'archivio ha gli stessi byte e non resta nessun file di lavoro", rc != 0 and sha(a) == h and not glob.glob(ND + "/rw/*.ripristino-*") and not glob.glob(ND + "/rw/*.preimmagine-*") and not glob.glob(ND + "/rw/*.analisi-*") and not glob.glob(ND + "/rw/*.sospeso-*"), (rc, out[:300], os.listdir(ND + "/rw")))
        os.chmod(ND + "/rw", 0o755)
        os.chmod(a, 0o000)
        rc, out, dt = cli(["--copia-sicurezza", ND + "/rw/c3.sqlite"], db=a, cfg=ND + "/rw/sensori.json", user=65534)
        check("DB-008 copia di un archivio che l'utente non puo' leggere: rifiutata con una frase", rc != 0 and not os.path.exists(ND + "/rw/c3.sqlite"), (rc, out[:300]))
        os.chmod(a, 0o644)

sec("DB-009 disco pieno (tmpfs piccolo montato qui, serve root e mount)")
TM = WORK + "/tmpfs"; os.makedirs(TM)
mounted = False
if os.geteuid() == 0:
    S = os.path.getsize(DB); size_k = max(64, int((S * 1.6) // 1024) // 4 * 4)
    if os.environ.get("SWISSFM_QA_TMPFS") == "dedicati":
        from linux_qa_r3 import qa_volume
        TM = qa_volume("sqlite", size_k)
        mounted = True
    else:
        r = subprocess.run(["mount", "-t", "tmpfs", "-o", "size=%dk" % size_k, "tmpfs", TM], capture_output=True, text=True)
        mounted = (r.returncode == 0)
if not mounted: not_run("DB-009", "serve root e il comando mount per montare un file system piccolo (tmpfs): " + ("non e' root" if os.geteuid() != 0 else r.stderr.strip()))
else:
    shutil.copy(DB, TM + "/sensori.sqlite"); h = sha(TM + "/sensori.sqlite")
    rc, out, dt = cli(["--copia-sicurezza", TM + "/copia.sqlite"], db=TM + "/sensori.sqlite")
    check("DB-009 la copia in un disco che si riempie: uscita diversa da zero, frase sul disco, nessun file parziale, l'archivio com'era", rc != 0 and not glob.glob(TM + "/*.parziale-*") and not os.path.exists(TM + "/copia.sqlite") and sha(TM + "/sensori.sqlite") == h and ("disco" in out.lower() or "spazio" in out.lower()), (rc, out[:300], os.listdir(TM)))
    rc, out, dt = cli(["--ripristina", WORK + "/c1.sqlite", "--sovrascrivi"], db=TM + "/sensori.sqlite")
    left = [f for f in os.listdir(TM) if f not in ("sensori.sqlite", "sensori.sqlite.lock", "copia.sqlite", "copia.sqlite.verifica.json")]
    check("DB-009 il ripristino in un disco che si riempie: rifiutato o riportato com'era, l'archivio ha gli stessi byte e non resta nessun file di lavoro", rc != 0 and sha(TM + "/sensori.sqlite") == h and left == [], (rc, out[:400], left))
    if TM == WORK + "/tmpfs": subprocess.check_call(["umount", TM])

sec("DB-019 comportamento NTFS")
not_run("DB-019", "serve Windows con un volume NTFS: qui c'e' solo Linux. Letto nel codice, NON provato: BloccoArchivio.Occupato (numeri 32 e 33 della violazione di condivisione), Copia.Same (confronto dei percorsi senza maiuscole), nomi riservati, collegamenti (design 26.4.4)")

# ------------------------------------------------------------------------------------------------------------------------
sec("Rapporto Collector - Geo dopo un ripristino (expected-current: com'e' ORA, non risolto: «Trasferito a G02»)")
GD = WORK + "/geo"; os.makedirs(GD); GDB = GD + "/sensori.sqlite"; GCFG = GD + "/sensori.json"; json.dump(cfg, open(GCFG, "w"), indent=2)
pg = start(P1, GDB, GCFG); wait_up(); stop(pg)
append(GDB, 100, T0)
rc, out, dt = cli(["--copia-sicurezza", GD + "/A.sqlite"], db=GDB, cfg=GCFG); check("copia A di 100 letture", rc == 0, out[:200])
append(GDB, 200, T0 + datetime.timedelta(minutes=15 * 100), v0=5000000)
pg = start(P1, GDB, GCFG); wait_up()
s, before = getj("/api/letture?dopo=0&limite=1000"); old_id = before["archivio_id"]
old_keys = [(r["indirizzo"], r["osservata_utc"]) for r in before["letture"]]; old101 = [r for r in before["letture"] if r["id"] == 101][0]
check("prima del ripristino: 300 letture, ultimo id 300", len(before["letture"]) == 300 and before["ultimo_id"] == 300)
stop(pg)
rc, out, dt = cli(["--ripristina", GD + "/A.sqlite", "--sovrascrivi"], db=GDB, cfg=GCFG); check("ripristino di A", rc == 0 and count(GDB) == 100, out[:300])
pg = start(P1, GDB, GCFG); wait_up()
s, after_cursor = getj("/api/letture?dopo=300&limite=1000")
check("GEO-1 letture fantasma (expected-current): dopo il ripristino l'archivio_id e' nuovo; chi aveva il cursore a 300 non riceve niente e il cursore resta 300; le letture 101…300 che aveva gia' preso non esistono piu' qui: nessuna cancellazione e' comunicata, l'unico segnale e' archivio_id", after_cursor["archivio_id"] != old_id and after_cursor["letture"] == [] and after_cursor["ultimo_id"] == 300)
print("REQUISITO_NON_SODDISFATTO GEO-1 RR-03 " + json.dumps({"cursore_precedente":300,"letture_oltre_il_cursore":len((after_cursor or {}).get("letture",[])),"ultimo_id":(after_cursor or {}).get("ultimo_id"),"requisito":"G02-P12"}, separators=(",", ":")), flush=True)   # v0.4.43.2: the check above PASSES while documenting current behaviour that does not meet the G02 requirement (not fixed here)
stop(pg)
append(GDB, 5, T0 + datetime.timedelta(days=30), v0=777000)
pg = start(P1, GDB, GCFG); wait_up()
s, reuse = getj("/api/letture?dopo=100&limite=1000"); new101 = [r for r in reuse["letture"] if r["id"] == 101][0]
check("GEO-1b gli id si riusano (expected-current): il primo id dopo il ripristino e' 101, lo stesso di una lettura che Geo aveva gia' preso, con un altro istante e un altro valore", new101["osservata_utc"] != old101["osservata_utc"] and new101["valore"] != old101["valore"] and [r["id"] for r in reuse["letture"]] == [101, 102, 103, 104, 105], (old101, new101))
print("REQUISITO_NON_SODDISFATTO GEO-1b RR-03 " + json.dumps({"id_riusato":101,"istante_diverso":new101["osservata_utc"]!=old101["osservata_utc"],"requisito":"G02-P12"}, separators=(",", ":")), flush=True)   # v0.4.43.2: the check above PASSES while documenting current behaviour that does not meet the G02 requirement (not fixed here)
s, again = getj("/api/letture?dopo=0&limite=1000"); new_keys = [(r["indirizzo"], r["osservata_utc"]) for r in again["letture"]][:100]
check("GEO-5 duplicati dopo il ripristino (expected-current): se Geo azzera il cursore perche' archivio_id e' cambiato, riceve di nuovo le 100 letture di prima, con le stesse chiavi naturali (indirizzo, istante) di quelle che aveva gia': la deduplicazione e' compito di Geo (provata da test_geo_ripristino_v0443.py)", new_keys == old_keys[:100] and again["archivio_id"] != old_id)
print("REQUISITO_NON_SODDISFATTO GEO-5 RR-03 " + json.dumps({"letture_ricevute_di_nuovo":len(new_keys),"requisito":"G02-P12"}, separators=(",", ":")), flush=True)   # v0.4.43.2: the check above PASSES while documenting current behaviour that does not meet the G02 requirement (not fixed here)
stop(pg)
append(GDB, 1, datetime.datetime.now(UTC) - datetime.timedelta(days=10), v0=1)
pg = start(P1, GDB, GCFG); wait_up()
since = iso(datetime.datetime.now(UTC) - datetime.timedelta(days=7))
s, withda = getj("/api/letture?dopo=105&limite=1000&da=" + since); s, noda = getj("/api/letture?dopo=105&limite=1000")
check("GEO-2 letture tardive oltre 7 giorni (expected-current): una lettura con l'istante di 10 giorni fa arrivata adesso ha un id nuovo; con il filtro «da» di 7 giorni NON viene consegnata (il filtro e' sull'istante della lettura, non sull'arrivo); senza «da» si'. Il limite di 7 giorni e' del chiamante, non del Collector", withda["letture"] == [] and len(noda["letture"]) == 1 and noda["letture"][0]["id"] == 106)
print("REQUISITO_NON_SODDISFATTO GEO-2 RR-03 " + json.dumps({"consegnate_con_filtro_da":len((withda or {}).get("letture",[])),"consegnate_senza_filtro":len((noda or {}).get("letture",[])),"requisito":"G02-P11"}, separators=(",", ":")), flush=True)   # v0.4.43.2: the check above PASSES while documenting current behaviour that does not meet the G02 requirement (not fixed here)
c = sqlite3.connect(GDB, timeout=30)
try:
    c.execute("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES('CNT','vero/cnt','v',?,12345,'VALID',?, '', 'SENSORE')", (iso(T0), iso(T0))); c.commit(); dup = False
except sqlite3.IntegrityError: dup = True
c.close()
check("GEO-3 correzione con lo stesso istante (expected-current): l'archivio rifiuta una seconda lettura dello stesso sensore con lo stesso istante (UNIQUE(codice, osservata_utc)): un valore corretto con lo stesso istante non puo' essere registrato e quindi non arriva a Geo", dup)
print("REQUISITO_NON_SODDISFATTO GEO-3 RR-03 " + json.dumps({"seconda_lettura_stesso_istante_rifiutata":bool(dup),"requisito":"G02-P13"}, separators=(",", ":")), flush=True)   # v0.4.43.2: the check above PASSES while documenting current behaviour that does not meet the G02 requirement (not fixed here)
stop(pg)
append(GDB, 1, datetime.datetime.now(UTC) - datetime.timedelta(days=400), v0=2)
pg = start(P1, GDB, GCFG); wait_up()
s, old = getj("/api/letture?dopo=106&limite=1000")
check("GEO-4 limite temporale della sincronizzazione (expected-current): il Collector serve OGNI lettura per id, anche una di 400 giorni fa; non ha una finestra di sincronizzazione: la finestra (7 giorni) e il suo effetto dopo un ripristino stanno in Geo", len(old["letture"]) == 1 and old["letture"][0]["osservata_utc"] < iso(datetime.datetime.now(UTC) - datetime.timedelta(days=399)))
print("REQUISITO_NON_SODDISFATTO GEO-4 RR-03 " + json.dumps({"letture_consegnate":len((old or {}).get("letture",[])),"requisito":"G02-P12"}, separators=(",", ":")), flush=True)   # v0.4.43.2: the check above PASSES while documenting current behaviour that does not meet the G02 requirement (not fixed here)
stop(pg)

sec("Chiusura")
log = open(LOG, errors="replace").read()
check("il log non ha eccezioni non gestite e non ha la chiave", "Unhandled" not in log and KEY not in log)
alive = [p.pid for p in procs if p.poll() is None]
check("nessun processo del programma rimasto acceso", not alive, alive)
print("\nTOTALE: %d superati, %d falliti, %d NOT_RUN" % (ok, fail, notrun)); sys.exit(1 if fail else 0)
