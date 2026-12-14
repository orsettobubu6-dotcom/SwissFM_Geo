# v0.4.43.3 (fase J, REG-002 … REG-006) - la stessa prova della 0.4.43.2, estesa alla 0.4.43.2 consegnata (REG-006: aggiornamento dalla 0.4.43.2; REG-002 dalla 0.4.41, REG-003 dalla 0.4.42, REG-004 dalla 0.4.43, REG-005 dalla 0.4.43.1).
# Le sorgenti consegnate si cercano in SWISSFM_REL_BASE (OBBLIGATORIA): rel0441, rel0442, rel0443 (cartelle), rel04431/SwissFM_Geo_v0.4.43.1_SORGENTI.zip e rel04432/SwissFM_Geo_v0.4.43.2_SORGENTI.zip (estratti in cartelle della cartella di lavoro).
# Come nella 0.4.43.2: stesse prove (archivio, configurazione, letture, rapporti, istantanea, copia di sicurezza); la 0.4.43.3 non cambia ne' lo schema ne' sensori.json. Uso: python3 tools/test_compat_v04433.py <radice del repository> <cartella di lavoro vuota>
# v0.4.43.2 (fase K, REG-002 … REG-005) - la stessa prova della 0.4.43.1, estesa alla 0.4.43.1 consegnata (REG-005: aggiornamento dalla 0.4.43.1; REG-002 dalla 0.4.41, REG-003 dalla 0.4.42, REG-004 dalla 0.4.43).
# Originale: v0.4.43.1 (fase C, design 26.1) - compatibilita' con gli ARCHIVI e le CONFIGURAZIONI creati dalle versioni consegnate 0.4.41, 0.4.42 e 0.4.43: ognuna e' COSTRUITA qui (le sorgenti consegnate, in una cartella
# temporanea), usata come processo vero per creare l'archivio e per leggere i rapporti; poi lo STESSO archivio e lo STESSO sensori.json sono aperti dalla versione nuova. Si prova che:
#   - il file di configurazione ha gli stessi byte prima e dopo; l'archivio si apre senza errori e le letture (id, sensore, istante, valore, qualita') sono identiche (nulla perso, nulla cambiato);
#   - GET /api/letture da' le stesse letture e lo stesso archivio_id;
#   - il rapporto della versione nuova ha le stesse RIGHE DI DATI di quello della versione vecchia, file per file (cambiano solo le righe «#»: versione, identita' dell'istantanea);
#   - il parametro --istantanea della versione vecchia (il testo «archivio:…@istante») e' ancora accettato e da' le stesse righe;
#   - 0.4.43: una copia di sicurezza fatta dalla versione vecchia si verifica e si ripristina con la nuova (stesse righe).
# Le sorgenti consegnate si cercano in SWISSFM_REL_BASE (variabile d'ambiente OBBLIGATORIA, nessun percorso predefinito: la cartella che contiene rel0441, rel0442, rel0443; la 0.4.43.1 si ESTRAE da rel04431/SwissFM_Geo_v0.4.43.1_SORGENTI.zip in una cartella temporanea
# della cartella di lavoro; vedi docs/RAPPORTO_EVIDENZE.md); se non e' impostata o le sorgenti non ci sono, la prova stampa «NOT_RUN REG-002 ...» (REG-002 ... REG-005) e esce con 2 (NOT_RUN).
# Porte 18766 (mai le porte vietate). Uso: python3 tools/test_compat_v04431.py <radice del repository> <cartella di lavoro vuota>
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import http.client as _hc
import os, sys, time, subprocess, json, shutil, sqlite3, datetime, signal, hashlib, glob, re
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2])
BASE = os.environ.get("SWISSFM_REL_BASE", "")   # no developer path as a default: the earlier releases' sources are provided by the caller (docs/RAPPORTO_EVIDENZE.md)
OLD = {"0.4.41": BASE + "/rel0441/SwissFM_Geo_v0.4.41", "0.4.42": BASE + "/rel0442/SwissFM_Geo_v0.4.42", "0.4.43": BASE + "/rel0443/SwissFM_Geo_v0.4.43", "0.4.43.1": None, "0.4.43.2": None}
REG = {"0.4.41": "REG-002", "0.4.42": "REG-003", "0.4.43": "REG-004", "0.4.43.1": "REG-005", "0.4.43.2": "REG-006"}
ZIP4431 = BASE + "/rel04431/SwissFM_Geo_v0.4.43.1_SORGENTI.zip"; ZIP4432 = BASE + "/rel04432/SwissFM_Geo_v0.4.43.2_SORGENTI.zip"
if not BASE or not all(p is None or os.path.isdir(p + "/src/SwissFm.Collector") for p in OLD.values()) or not os.path.isfile(ZIP4431) or not os.path.isfile(ZIP4432):
    _why = "SWISSFM_REL_BASE non impostata: indicare la cartella che contiene rel0441, rel0442, rel0443 e rel04431/SwissFM_Geo_v0.4.43.1_SORGENTI.zip (le sorgenti consegnate delle quattro versioni precedenti)" if not BASE else "mancano le sorgenti consegnate (%s, %s)" % (", ".join(str(v) for v in OLD.values() if v), ZIP4431)
    for _id in ("REG-002", "REG-003", "REG-004", "REG-005", "REG-006"): print("NOT_RUN %s %s" % (_id, _why), flush=True)
    print("NOT_RUN: " + _why, flush=True); sys.exit(2)
NEW = os.environ.get("SWISSFM_DLL") or ROOT + "/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK)
import zipfile
os.makedirs(WORK + "/estratta_04431"); zipfile.ZipFile(ZIP4431).extractall(WORK + "/estratta_04431"); OLD["0.4.43.1"] = WORK + "/estratta_04431"
os.makedirs(WORK + "/estratta_04432"); zipfile.ZipFile(ZIP4432).extractall(WORK + "/estratta_04432"); OLD["0.4.43.2"] = WORK + "/estratta_04432"   # the delivered 0.4.43.1 sources, in a temporary folder
PORT = 18766; KEY = "chiave-di-prova-compat-0431-abcdefghijk"; UTC = datetime.timezone.utc
ok = fail = 0
CUR = None
def sec(t): print("\n== " + t, flush=True)
def check(name, cond, detail=""):
    global ok, fail
    if cond: ok += 1
    else: fail += 1
    print(("  PASS " if cond else "  FAIL ") + (REG.get(CUR, "REG") + " " if CUR else "") + name + ((" | " + str(detail)[:1200]) if (detail != "" and not cond) else ""), flush=True)
procs = []
def env_for(db, cfg): return dict(os.environ, RACCOGLITORE_CONFIG=cfg, RACCOGLITORE_DB=db, RACCOGLITORE_SENZA_BROWSER="1", RACCOGLITORE_PORTA=str(PORT), NO_PROXY="*", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
def start(dll, db, cfg):
    p = subprocess.Popen(["dotnet", dll], env=env_for(db, cfg), cwd=WORK, stdout=open(WORK + "/log.txt", "ab"), stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL); procs.append(p); return p
def stop(p):
    if p.poll() is None:
        p.send_signal(signal.SIGTERM)
        try: p.wait(30)
        except Exception: p.kill()
import atexit; atexit.register(lambda: [p.kill() for p in procs if p.poll() is None])
def get(path):
    c = _hc.HTTPConnection("127.0.0.1", PORT, timeout=30)
    try: c.request("GET", path, headers={"Host": "127.0.0.1:%d" % PORT, "X-Chiave": KEY}); r = c.getresponse(); return r.status, r.read()
    except Exception as e: return 0, repr(e).encode()
    finally: c.close()
def up(secs=40):
    t = time.time()
    while time.time() - t < secs:
        if get("/api/stato")[0] == 200: return True
        time.sleep(0.3)
    return False
def cli(dll, args, db, cfg): r = subprocess.run(["dotnet", dll] + args, env=env_for(db, cfg), cwd=WORK, capture_output=True, text=True, timeout=300); return r.returncode, r.stdout + r.stderr
def iso(dt): return dt.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
def sha(p): return hashlib.sha256(open(p, "rb").read()).hexdigest()
def rows_of(db):
    c = sqlite3.connect("file:%s?mode=ro" % db, uri=True); r = c.execute("SELECT id,codice,osservata_utc,valore_milli,qualita FROM letture ORDER BY id").fetchall(); c.close(); return r
def objects(db):
    c = sqlite3.connect("file:%s?mode=ro" % db, uri=True); r = {(t, n) for t, n in c.execute("SELECT type,name FROM sqlite_master WHERE name NOT LIKE 'sqlite_%'")}; c.close(); return r
def data_lines(path): return [l for l in open(path, encoding="utf-8").read().split("\n") if l and not l.startswith("#") and not l.startswith('"#')]
cfg = {"ascolto": {"indirizzo": "localhost", "porta": PORT, "chiave": KEY},
       "sensori": [{"codice": "CNT", "nome": "Contatore", "indirizzo": "vero/cnt", "valore": "v", "unita": "kWh", "tipo": "CUMULATIVE", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 900}]}
T0 = datetime.datetime(2026, 11, 1, tzinfo=UTC)
for ver, src in OLD.items():
    CUR = ver
    sec("Archivio e configurazione della %s, letti dalla versione nuova" % ver)
    d = WORK + "/" + ver; os.makedirs(d); build = d + "/build"
    shutil.copytree(src, d + "/src", ignore=shutil.ignore_patterns("bin", "obj", "node_modules", ".git", "dist"))
    r = subprocess.run(["dotnet", "build", d + "/src/src/SwissFm.Collector", "-c", "Release", "-o", build, "-v", "q", "-nologo"], capture_output=True, text=True, env=dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1"))
    odll = build + "/SwissFm.Raccoglitore.dll"
    check("la %s consegnata si costruisce da sorgenti" % ver, r.returncode == 0 and os.path.exists(odll), (r.stdout + r.stderr)[-400:])
    if not os.path.exists(odll): continue
    db = d + "/sensori.sqlite"; cf = d + "/sensori.json"; json.dump(cfg, open(cf, "w"), indent=2)
    p = start(odll, db, cf); check("la %s parte e crea l'archivio" % ver, up()); stop(p)
    c = sqlite3.connect(db, timeout=60)
    for i in range(300):
        t = T0 + datetime.timedelta(minutes=15 * i)
        c.execute("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES('CNT','vero/cnt','v',?,?,'VALID',?)", (iso(t), 1000000 + 250 * i, iso(t)))
    c.commit(); c.close()
    p = start(odll, db, cf); up()
    s, old_json = get("/api/letture?dopo=0&limite=1000"); stop(p); old_json = json.loads(old_json)
    rc, out = cli(odll, ["--rapporto", d + "/rapporto_old", "--da", "2026-11-01", "--a", "2026-11-02"], db, cf)
    check("la %s fa un rapporto" % ver, rc == 0, out[-300:])
    old_snap = re.search(r"# Istantanea: (\S+)", open(d + "/rapporto_old/totali.csv", encoding="utf-8").read())
    old_copy = None
    if ver in ("0.4.43", "0.4.43.1", "0.4.43.2"):
        old_copy = d + "/copia_vecchia.sqlite"; rc, out = cli(odll, ["--copia-sicurezza", old_copy], db, cf); check("la %s fa una copia di sicurezza" % ver, rc == 0, out[-300:])
    h_cfg = sha(cf); before_rows = rows_of(db); before_obj = objects(db)
    # the new program, on the same files
    rc, out = cli(NEW, ["--controlla"], db, cf); check("la versione nuova legge sensori.json della %s (--controlla)" % ver, rc == 0, out[-300:])
    p = start(NEW, db, cf); check("la versione nuova parte sull'archivio della %s" % ver, up())
    s, new_json = get("/api/letture?dopo=0&limite=1000"); new_json = json.loads(new_json)
    stop(p)
    check("GET /api/letture: le stesse letture, lo stesso ultimo id, lo stesso archivio_id", new_json["letture"] == old_json["letture"] and new_json["ultimo_id"] == old_json["ultimo_id"] and new_json["archivio_id"] == old_json["archivio_id"], (len(new_json["letture"]), len(old_json["letture"])))
    check("l'archivio: le righe delle letture sono identiche (id, sensore, istante, valore, qualita'), niente perso", rows_of(db) == before_rows and len(before_rows) == 300)
    check("l'archivio: gli oggetti della versione vecchia ci sono ancora (tabelle, indici, trigger)", before_obj <= objects(db), before_obj - objects(db))
    check("sensori.json ha gli stessi byte", sha(cf) == h_cfg)
    rc, out = cli(NEW, ["--rapporto", d + "/rapporto_new", "--da", "2026-11-01", "--a", "2026-11-02"], db, cf); check("la versione nuova fa il rapporto sullo stesso archivio", rc == 0, out[-300:])
    names_old = sorted(os.listdir(d + "/rapporto_old")); names_new = sorted(os.listdir(d + "/rapporto_new"))
    check("gli stessi file CSV, piu' istantanea.json (se la versione vecchia non la scriveva: la 0.4.41 e la 0.4.42)", [n for n in names_new if n != "istantanea.json"] == [n for n in names_old if n != "istantanea.json"] and "istantanea.json" in names_new, (names_old, names_new))
    # istantanea.json e' l'identita' di UNA corsa (id dell'istantanea, istante): per costruzione diversa da una corsa all'altra; si confrontano i CSV
    diff = [n for n in names_old if n != "istantanea.json" and data_lines(d + "/rapporto_old/" + n) != data_lines(d + "/rapporto_new/" + n)]
    check("le righe di dati di ogni CSV sono uguali a quelle della %s (cambiano solo le righe «#»)" % ver, diff == [], diff)
    if old_snap:
        rc, out = cli(NEW, ["--rapporto", d + "/rapporto_snap", "--da", "2026-11-01", "--a", "2026-11-02", "--istantanea", old_snap.group(1)], db, cf)
        same = rc == 0 and all(data_lines(d + "/rapporto_snap/" + n) == data_lines(d + "/rapporto_old/" + n) for n in names_old if n != "istantanea.json")
        check("il parametro --istantanea della %s (testo) e' ancora accettato e da' le stesse righe" % ver, same, (rc, out[-300:]))
    else: check("la %s non conosce l'istantanea (introdotta nella 0.4.43): nessuna riga da riprendere" % ver, ver in ("0.4.41", "0.4.42"), "nessuna riga Istantanea")
    if old_copy:
        rc, out = cli(NEW, ["--verifica-copia", old_copy], db, cf); check("la copia fatta dalla %s si verifica" % ver + " con la versione nuova", rc == 0, out[-300:])
        shutil.copy(db, d + "/archivio_prima.sqlite")
        rc, out = cli(NEW, ["--ripristina", old_copy, "--sovrascrivi"], db, cf)
        check("e si ripristina con la versione nuova: stesse righe, identita' nuova", rc == 0 and rows_of(db) == before_rows and "Nuova identità dell'archivio" in out, out[-300:])
        check("sensori.json ha ancora gli stessi byte dopo il ripristino", sha(cf) == h_cfg)
    shutil.rmtree(d + "/src", ignore_errors=True)
print("\nTOTALE: %d superati, %d falliti" % (ok, fail)); sys.exit(1 if fail else 0)
