# v0.4.43.1 (phase I step 1) - the three REAL open reservations of v0.4.43 (docs/VERIFICA_RACCOGLITORE_V0443.md), each checked against the CURRENT code with a behavioural test on the real program:
#   R-1  a damaged archive with a «-wal» beside it is set aside byte for byte (main file AND -wal), before SQLite can open it;
#   R-2  (a) «.lock» deleted + first program without configuration: a second program must not start; (b) an external process with a read transaction open on an archive in DELETE mode is seen;
#        (c) KNOWN LIMIT («LIMITE_NOTO», counted apart, never a PASS): an external connection that is open but IDLE on an archive in DELETE mode holds no lock and is NOT seen (the test states the limit, it does not claim it is solved);
#   R-4  the cleanup of leftovers does not remove a name that ends with a newline («\z», not «$»), and removes the exact name.
# Ports 18766 (page), 18886 (second program). Uso: python3 tools/test_riserve_v04431.py <radice del repository> <cartella di lavoro vuota>      Esce con 1 se un controllo fallisce.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os, sys, json, time, shutil, sqlite3, subprocess, hashlib, signal, tempfile
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from comune_v0443 import *
from fixture_corruzione_v044424 import pagina_letture, danneggia_letture
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2])
DLL = os.environ.get("SWISSFM_DLL") or ROOT + "/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK + "/data")
HP = 18766; HP2 = 18886
P = Prog(DLL, WORK, HP)
CFG = {"ascolto": {"indirizzo": "localhost", "porta": HP, "chiave": ""},
       "sensori": [{"codice": "TMP", "nome": "T", "indirizzo": "t/tmp", "valore": "v", "unita": "C", "tipo": "INSTANT", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 60}]}
json.dump(CFG, open(P.cfg, "w"))
def sha(p): return hashlib.sha256(open(p, "rb").read()).hexdigest() if os.path.exists(p) else None
NOW = datetime.datetime.now(UTC).replace(microsecond=0)
procs = []
import atexit
atexit.register(lambda: [p.kill() for p in procs if p.poll() is None])

sec("Preparazione: archivio vero con 5000 letture e una copia di sicurezza")
try:
    check("il programma crea l'archivio", P.start()); P.stop()
    con = sqlite3.connect(P.db); t = NOW - H(48)
    con.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",
                    [("TMP", "t/tmp", "v", iso(t + datetime.timedelta(seconds=i)), i, "VALID", iso(t + datetime.timedelta(seconds=i)), "", "SENSORE") for i in range(5000)]); con.commit(); con.close()
    COPY = WORK + "/copia.sqlite"
    rc, o = P.run(["--copia-sicurezza", COPY]); check("copia di sicurezza fatta", rc == 0, o[-300:])

    # ---------------------------------------------------------------- R-1
    sec("R-1 · archivio guasto con -wal accanto: messo da parte byte per byte (file principale e -wal)")
    WAL_WRITER = ("import sqlite3,os,sys;c=sqlite3.connect(sys.argv[1]);c.execute('pragma journal_mode=wal');c.execute('pragma wal_autocheckpoint=0');"
                  "c.execute('create table if not exists qa(x)');c.execute(\"insert into qa values('solo nel wal')\");c.commit();os._exit(0)")
    def run_case(name, prep):
        G = WORK + "/" + name; os.makedirs(G); gdb = G + "/sensori.sqlite"; prep(gdb)
        bdb, bw, bs = sha(gdb), sha(gdb + "-wal"), sha(gdb + "-shm")
        r = subprocess.run(["dotnet", DLL, "--ripristina", COPY, "--sovrascrivi"], env=dict(P.env, RACCOGLITORE_DB=gdb), cwd=WORK, capture_output=True, text=True, timeout=120)
        o = r.stdout + r.stderr; files = sorted(os.listdir(G))
        g = [x for x in files if ".guasto-" in x and not x.endswith(("-wal", "-shm", "-journal"))]
        note("%s: wal prima=%s shm prima=%s; uscita %d; file: %s" % (name, bw is not None, bs is not None, r.returncode, files))
        if not g: check("%s: l'archivio e' messo da parte come .guasto" % name, False, o[-400:]); return
        a = G + "/" + g[0]
        check("%s: uscita 0 (il ripristino va avanti)" % name, r.returncode == 0, o[-300:])
        check("%s: il file principale del .guasto ha lo SHA-256 dell'originale" % name, sha(a) == bdb, (sha(a), bdb))
        check("%s: il -wal e' messo da parte byte per byte accanto al .guasto" % name, bw is None or sha(a + "-wal") == bw, (sha(a + "-wal"), bw))
        la, lb = logical(gdb), logical(COPY)   # the restored archive has a NEW identity (archivio_meta differs by design): every other table must be equal
        check("%s: l'archivio ripristinato ha le stesse righe e lo stesso hash di ogni tabella della copia (tranne l'identita')" % name, la[1] == lb[1] and all(la[2][k] == lb[2][k] for k in la[2] if k != "archivio_meta"), (la[1], lb[1]))
        return bw
    def p_random(gdb):
        open(gdb, "wb").write(b"SQLite format 3\x00" + os.urandom(8192)); open(gdb + "-wal", "wb").write(os.urandom(4096))
    run_case("r1_intestazione_e_wal_casuali", p_random)
    def p_inside(gdb):
        shutil.copy(P.db, gdb); c = sqlite3.connect(gdb); c.execute("pragma journal_mode=delete"); c.close()
        layout = pagina_letture(gdb)
        subprocess.run([sys.executable, "-c", WAL_WRITER, gdb], check=True)
        danneggia_letture(gdb, layout, require_wal=True)
    bw = run_case("r1_danneggiato_dentro_con_wal_valido", p_inside)
    check("r1: nel caso realistico il -wal c'era davvero e non era vuoto", bw is not None and bw != hashlib.sha256(b"").hexdigest())
    def p_broken_hdr(gdb):
        shutil.copy(P.db, gdb); c = sqlite3.connect(gdb); c.execute("pragma journal_mode=delete"); c.close()
        subprocess.run([sys.executable, "-c", WAL_WRITER, gdb])
        b = bytearray(open(gdb, "rb").read()); b[16:18] = b"\x00\x03"; b[100:200] = os.urandom(100); open(gdb, "wb").write(bytes(b))
    # a broken header whose page 1 is in the valid WAL is REPAIRED by SQLite: the archive is healthy, not «guasto» (a verified «prima-del-ripristino» copy is kept): the test states which of the two happened
    G = WORK + "/r1_hdr_wal"; os.makedirs(G); p_broken_hdr(G + "/sensori.sqlite")
    r = subprocess.run(["dotnet", DLL, "--ripristina", COPY, "--sovrascrivi"], env=dict(P.env, RACCOGLITORE_DB=G + "/sensori.sqlite"), cwd=WORK, capture_output=True, text=True, timeout=120)
    names = os.listdir(G)
    check("r1: intestazione rotta con pagina 1 nel -wal valido: SQLite lo ripara, e' tenuta una copia verificata 'prima-del-ripristino' (nessun dato perso), ripristino riuscito",
          r.returncode == 0 and any(".prima-del-ripristino-" in n for n in names) and logical(G + "/sensori.sqlite")[1] == logical(COPY)[1], (r.returncode, names))
    def p_shm(gdb):
        p_inside(gdb); open(gdb + "-shm", "wb").write(os.urandom(32768))
    run_case("r1_con_wal_e_shm", p_shm)
    def p_journal(gdb):   # a hot rollback journal beside a damaged file
        shutil.copy(P.db, gdb); c = sqlite3.connect(gdb); c.execute("pragma journal_mode=delete"); c.close()
        danneggia_letture(gdb); open(gdb + "-journal", "wb").write(os.urandom(2048))
    G = WORK + "/r1_journal"; os.makedirs(G); p_journal(G + "/sensori.sqlite"); bj = sha(G + "/sensori.sqlite-journal"); bm = sha(G + "/sensori.sqlite")
    r = subprocess.run(["dotnet", DLL, "--ripristina", COPY, "--sovrascrivi"], env=dict(P.env, RACCOGLITORE_DB=G + "/sensori.sqlite"), cwd=WORK, capture_output=True, text=True, timeout=120)
    gg = [x for x in os.listdir(G) if ".guasto-" in x and not x.endswith(("-wal", "-shm", "-journal"))]
    check("r1: con un -journal accanto il file e il -journal sono messi da parte byte per byte", r.returncode == 0 and len(gg) == 1 and sha(G + "/" + gg[0]) == bm and sha(G + "/" + gg[0] + "-journal") == bj, (r.returncode, os.listdir(G), (r.stdout + r.stderr)[-300:]))

    # ---------------------------------------------------------------- R-2
    sec("R-2a · .lock cancellato e primo programma SENZA configurazione: il secondo non deve partire")
    W2 = WORK + "/r2a"; os.makedirs(W2 + "/data")
    P1 = Prog(DLL, W2, HP, cfg=W2 + "/nessuna.json")   # the file does not exist: the program starts «da configurare»
    check("il primo programma parte senza configurazione", P1.start())
    os.remove(P1.db + ".lock")
    e2 = dict(P1.env, RACCOGLITORE_PORTA=str(HP2))
    p2 = subprocess.Popen(["dotnet", DLL], env=e2, cwd=W2, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL); procs.append(p2)
    try: o2 = p2.communicate(timeout=15)[0].decode(errors="replace"); rc2 = p2.returncode
    except subprocess.TimeoutExpired:
        rc2 = None; p2.send_signal(signal.SIGTERM)
        try: p2.communicate(timeout=20)
        except Exception: p2.kill()
        o2 = ""
    check("R-2a: il secondo programma esce con 4 (archivio gia' aperto) anche con il .lock cancellato e il primo senza configurazione", rc2 == 4, (rc2, o2[-300:]))
    P1.stop()
    sec("R-2a' · con una configurazione vera (controllo di base)")
    W2b = WORK + "/r2a2"; os.makedirs(W2b + "/data"); json.dump(dict(CFG), open(W2b + "/data/sensori.json", "w"))
    P1 = Prog(DLL, W2b, HP); check("il primo parte con configurazione", P1.start()); os.remove(P1.db + ".lock")
    p2 = subprocess.Popen(["dotnet", DLL], env=dict(P1.env, RACCOGLITORE_PORTA=str(HP2), RACCOGLITORE_CONFIG=W2b + "/data/sensori2.json"), cwd=W2b, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL); procs.append(p2)
    json.dump(dict(CFG, ascolto=dict(CFG["ascolto"], porta=HP2)), open(W2b + "/data/sensori2.json", "w"))
    try: o2 = p2.communicate(timeout=15)[0].decode(errors="replace"); rc2 = p2.returncode
    except subprocess.TimeoutExpired: rc2 = None; p2.kill()
    check("R-2a': con configurazione il secondo esce con 4", rc2 == 4, (rc2,)); P1.stop()

    sec("R-2b/c · un altro processo con l'archivio aperto, archivio in modo DELETE e in modo WAL")
    def holder(gdb, mode, kind):
        code = ("import sqlite3,time,sys;c=sqlite3.connect(sys.argv[1]);c.execute('pragma journal_mode=%s').fetchone();" % mode) + \
               ("c.execute('begin');c.execute('select count(*) from letture').fetchone();" if kind == "read" else "c.execute('select count(*) from letture').fetchone();c.commit();") + \
               "print('ok',flush=True);time.sleep(60)"
        h = subprocess.Popen([sys.executable, "-c", code, gdb], stdout=subprocess.PIPE); procs.append(h); h.stdout.readline(); return h
    def case(tag, mode, kind):
        G = WORK + "/" + tag; os.makedirs(G); gdb = G + "/sensori.sqlite"; shutil.copy(P.db, gdb)
        c = sqlite3.connect(gdb); c.execute("pragma journal_mode=" + mode).fetchone(); c.close()
        h = holder(gdb, mode, kind); b = sha(gdb)
        r = subprocess.run(["dotnet", DLL, "--ripristina", COPY, "--sovrascrivi"], env=dict(P.env, RACCOGLITORE_DB=gdb), cwd=WORK, capture_output=True, text=True, timeout=120)
        h.kill(); h.wait(); return r.returncode, sha(gdb) == b, r.stdout + r.stderr
    rc, same, o = case("r2b_delete_lettura", "delete", "read"); check("R-2b: DELETE + transazione di lettura aperta: ripristino rifiutato (uscita 4), archivio non toccato", rc == 4 and same, (rc, same, o[-250:]))
    rc, same, o = case("r2b_wal_inattivo", "wal", "idle"); check("R-2b': WAL + connessione ferma: ripristino rifiutato (uscita 4), archivio non toccato", rc == 4 and same, (rc, same, o[-250:]))
    rc, same, o = case("r2c_delete_inattivo", "delete", "idle")
    note("R-2c (LIMITE DICHIARATO) DELETE + connessione aperta ma ferma, nessuna transazione: uscita %d, archivio cambiato=%s" % (rc, not same))
    limite("R-2c: LIMITE NOTO, non risolto (e non contato fra i PASS): una connessione ferma su un archivio DELETE non si vede, il ripristino riesce (uscita 0) e non crea errori", rc == 0, (rc, o[-250:]))
    print("LIMITE_NOTO DB-006 RR-05 " + json.dumps({"caso": "R-2c", "uscita_ripristino": rc, "connessione_ferma_vista": rc != 0}, separators=(",", ":")), flush=True)   # v0.4.43.2: marker read by the evidence tools

    # ---------------------------------------------------------------- R-4
    sec("R-4 · pulizia dei residui: «\\z», non «$»")
    W4 = WORK + "/r4"; os.makedirs(W4 + "/data"); json.dump(dict(CFG), open(W4 + "/data/sensori.json", "w"))
    P4 = Prog(DLL, W4, HP); db4 = P4.db; hx = "0123456789abcdef0123456789abcdef"
    open(db4 + ".ripristino-" + hx + "\n", "wb").write(b"utente"); open(db4 + ".ripristino-" + hx, "wb").write(b"residuo")
    open(db4 + ".preimmagine-" + hx + "\n", "wb").write(b"utente"); open(db4 + ".analisi-" + hx + "-wal\n", "wb").write(b"utente")
    open(db4 + ".analisi-" + hx + "-wal", "wb").write(b"residuo")
    check("R-4: il programma parte", P4.start()); P4.stop()
    left = sorted(os.listdir(W4 + "/data"))
    check("R-4: il nome esatto e' tolto", ("sensori.sqlite.ripristino-" + hx) not in left and ("sensori.sqlite.analisi-" + hx + "-wal") not in left, left)
    check("R-4: i nomi che finiscono con un a-capo restano intatti (3 su 3)", all(n in left for n in ("sensori.sqlite.ripristino-" + hx + "\n", "sensori.sqlite.preimmagine-" + hx + "\n", "sensori.sqlite.analisi-" + hx + "-wal\n")), left)
    check("R-4: il contenuto dei file a-capo non e' cambiato", open(db4 + ".ripristino-" + hx + "\n", "rb").read() == b"utente")
finally:
    P.stop()
    for p in procs:
        if p.poll() is None: p.kill()
sys.exit(summary())
