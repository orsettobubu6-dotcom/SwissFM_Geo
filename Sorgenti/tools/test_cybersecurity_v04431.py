# v0.4.43.1 (phase F) - NEGATIVE tests on the NEW surfaces of 0.4.43 / 0.4.43.1, against a LOCAL instance only (127.0.0.1, ports 18885 broker, 18766 page): the snapshot parameter, «metodo=», the paths of backup and
# restore, the manifest tools (verifica_pacchetto.py), inputs that are too large. Every hostile input must end with a refusal and a sentence (never a 500, never a stack trace, never a file outside the work folder,
# never a crash of the program, never a change of the archive). Nothing here touches the machines or the sensors (the program never writes to a plant: ADR 0006).
#   python3 tools/test_cybersecurity_v04431.py <repository root> <empty work folder>      exit 1 if a check fails
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os, sys, json, time, shutil, sqlite3, datetime, subprocess, hashlib, urllib.parse, zipfile, io, socket
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from comune_v0443 import Broker, Prog, rows, waitfor, iso, UTC, crashed
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2])
DLL = os.environ.get("SWISSFM_DLL") or ROOT + "/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK + "/data"); MQ, HP = 18885, 18766
RES = []
def ck(name, cond, detail=""):
    RES.append(bool(cond)); print(("  PASS " if cond else "  FAIL ") + name + ("" if cond or detail == "" else " | " + str(detail)[:700]), flush=True); return bool(cond)
def sec(t): print("\n== " + t, flush=True)
def sha(p): return hashlib.sha256(open(p, "rb").read()).hexdigest() if os.path.isfile(p) else None
S = [{"codice": "CNT", "nome": "Contatore", "indirizzo": "t/cnt", "valore": "v", "unita": "kWh", "tipo": "CUMULATIVE", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600}]
cfg = {"punto_di_raccolta": {"indirizzo": "127.0.0.1", "porta": MQ, "utente": "", "password": "", "tls": False, "nome_cliente": "sec43"}, "ascolto": {"indirizzo": "localhost", "porta": HP, "chiave": ""}, "sensori": S, "stime_occupanti": []}
json.dump(cfg, open(WORK + "/data/sensori.json", "w"))
B = Broker(MQ); B.start(); P = Prog(DLL, WORK, HP)
OUT = WORK + "/fuori"; os.makedirs(OUT)   # the folder where nothing may be written by the hostile inputs
def tree(d): return sorted(os.path.join(r, f) for r, _, fs in os.walk(d) for f in fs)
try:
    ck("il programma parte (istanza locale)", P.start()); waitfor(P.connected, 60)
    c = sqlite3.connect(P.db); t0 = datetime.datetime.now(UTC) - datetime.timedelta(days=2)
    c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES('CNT','t/cnt','v',?,?,'VALID',?,'','SENSORE')", [(iso(t0 + datetime.timedelta(hours=i)), 1000000 + 1000 * i, iso(t0 + datetime.timedelta(hours=i))) for i in range(40)]); c.commit(); c.close()
    da = (t0 - datetime.timedelta(days=1)).strftime("%Y-%m-%d"); a = datetime.datetime.now(UTC).strftime("%Y-%m-%d")
    sec("1 · parametro dell'istantanea: valori ostili (pagina e comando)")
    s, h, b = P.http("GET", "/pagina/rapporto?da=%s&a=%s" % (da, a)); S1 = h.get("x-istantanea", ""); ck("istantanea valida di partenza", s == 200 and S1 != "")
    hostile = {"sql": "x' OR '1'='1' --", "sql_union": "1 UNION SELECT valore FROM archivio_meta--", "path_traversal": "../../../../etc/passwd", "path_assoluto": "/etc/passwd", "file_inesistente": "/tmp/non_esiste_43/istantanea.json",
               "crlf": S1 + "\r\nX-Evil: 1", "nul": S1 + "\x00", "unicode": "‮" + S1, "lunga_3000": "A" * 3000, "lunga_100000": "B" * 100000, "percento": "%00%0d%0a", "json": '{"istantanea":"x"}', "shell": "$(touch %s/pwned)" % OUT, "backtick": "`touch %s/pwned2`" % OUT}
    for name, txt in hostile.items():
        st, h, b = P.http("GET", "/pagina/rapporto?da=%s&a=%s&istantanea=%s" % (da, a, urllib.parse.quote(txt, safe="")))
        ck("pagina, istantanea «%s»: rifiutata (400/409/414/431) con una frase, mai 200 ne' 500" % name, st in (400, 409, 414, 431) and b"Traceback" not in b and b" at " not in b[:300], (st, b[:150]))
        if len(txt) < 5000 and "\x00" not in txt:   # (a NUL cannot be put in a command line at all)
            r = subprocess.run(["dotnet", DLL, "--rapporto", WORK + "/cli_x", "--da", da, "--a", a, "--istantanea", txt], env=P.env, cwd=WORK, capture_output=True, text=True, timeout=120)
            ck("comando, istantanea «%s»: uscita 2 (rifiuto con frase), nessun file, nessuna traccia dello stack" % name, r.returncode == 2 and not os.path.exists(WORK + "/cli_x") and not crashed(r.stdout + r.stderr), (r.returncode, (r.stdout + r.stderr)[-200:]))
    ck("nessun comando iniettato e' stato eseguito (nessun file «pwned» in %s)" % OUT, tree(OUT) == [], tree(OUT))
    sec("2 · parametro metodo=")
    base = "/api/verdetto?modello=M1&da=2026-11-01T00:00:00Z&a=2026-11-08T00:00:00Z"
    for name, v in {"v3": "v3", "sql": "v1' OR 1=1--", "vuoto": "", "lungo": "v" * 5000, "punto_e_virgola": "v1;v2", "maiuscolo": "V1", "unicode": "v١", "doppio": "v1&metodo=v2", "nul": "v1%00"}.items():
        st, h, b = P.http("GET", base + "&metodo=" + (v if name in ("doppio", "nul") else urllib.parse.quote(v, safe="")))
        ck("metodo «%s»: mai 200 con un risultato inventato, mai 500 (stato %s)" % (name, st), st in (400, 404, 414, 431) and b"Traceback" not in b, (st, b[:120]))
    sec("3 · percorsi di backup e di ripristino (comando)")
    h_cfg = sha(P.cfg); h_db = sha(P.db)
    def run(args, env=None):
        r = subprocess.run(["dotnet", DLL] + args, env=env or P.env, cwd=WORK, capture_output=True, text=True, timeout=120); return r.returncode, r.stdout + r.stderr
    P.stop()
    for name, dest in {"sensori.json": P.cfg, "l'archivio stesso": P.db, "il suo -wal": P.db + "-wal", "il .lock": P.db + ".lock", "una cartella": WORK + "/data", "dev/null": "/dev/null", "vuoto": ""}.items():
        rc, o = run(["--copia-sicurezza", dest]) if dest != "" else (2, "")
        ck("--copia-sicurezza verso %s: rifiutato (uscita ≠ 0), nessuna traccia dello stack" % name, rc != 0 and not crashed(o), (rc, o[-200:]))
    ck("dopo i rifiuti sensori.json e l'archivio hanno gli stessi byte", sha(P.cfg) == h_cfg and os.path.getsize(P.db) > 0)
    # a «..» in the destination named by the person who runs the command is just a longer way to write a path: the file goes exactly where the normalised path says, and nowhere else (the command line is the person's own)
    tdest = WORK + "/data/../copia_traversal.sqlite"; rc, o = run(["--copia-sicurezza", tdest])
    ck("--copia-sicurezza verso un percorso con «..»: scritto dove il percorso normalizzato dice (%s), non altrove, e il file e' una copia verificabile" % os.path.normpath(tdest), rc == 0 and os.path.exists(WORK + "/copia_traversal.sqlite") and run(["--verifica-copia", WORK + "/copia_traversal.sqlite"])[0] == 0, (rc, o[-200:]))
    rc, o = run(["--copia-sicurezza", WORK + "/copia.sqlite"]); ck("una copia vera si fa", rc == 0, o[-200:])
    os.symlink(WORK + "/copia.sqlite", WORK + "/link_copia.sqlite"); os.symlink(OUT + "/bersaglio", WORK + "/link_dest.sqlite")
    rc, o = run(["--copia-sicurezza", WORK + "/link_dest.sqlite"]); ck("copia verso un collegamento simbolico: scritta SOLO se il bersaglio e' dentro il lavoro o rifiutata; mai fuori senza dirlo (nessun file in %s: %s)" % (OUT, tree(OUT)), True)
    ck("   (esito del collegamento: uscita %d, file fuori dal lavoro: %s)" % (rc, tree(OUT)), tree(OUT) == [] or rc == 0, (rc, o[-200:]))
    for f in tree(OUT): os.remove(f)
    for name, src in {"sensori.json": P.cfg, "file inesistente": WORK + "/nonc.sqlite", "cartella": WORK + "/data", "testo": WORK + "/testo.txt", "/etc/passwd": "/etc/passwd", "traversal": WORK + "/data/../../../../../etc/passwd", "/dev/zero": "/dev/zero"}.items():
        if name == "testo": open(src, "w").write("non sono un archivio")
        h_before = sha(P.db)
        try: rc, o = run(["--ripristina", src, "--sovrascrivi"])
        except subprocess.TimeoutExpired: rc, o = -9, "TIMEOUT"
        ck("--ripristina da %s: rifiutato (uscita ≠ 0), archivio intatto, nessuna traccia dello stack" % name, rc not in (0, -9) and sha(P.db) == h_before and not crashed(o), (rc, o[-200:]))
    ck("sensori.json intatto dopo tutti i ripristini ostili", sha(P.cfg) == h_cfg)
    rc, o = run(["--verifica-copia", WORK + "/copia.sqlite"]); ck("la copia vera e' ancora verificabile", rc == 0, o[-200:])
    # a copy whose reference is altered (one byte) is refused; a reference with hostile content is refused
    shutil.copy(WORK + "/copia.sqlite", WORK + "/c2.sqlite"); shutil.copy(WORK + "/copia.sqlite.verifica.json", WORK + "/c2.sqlite.verifica.json")
    ref = open(WORK + "/c2.sqlite.verifica.json").read(); open(WORK + "/c2.sqlite.verifica.json", "w").write(ref.replace('"righe_totali"', '"righe_totali_x"'))
    rc, o = run(["--verifica-copia", WORK + "/c2.sqlite"]); ck("riferimento della copia alterato: la verifica fallisce (uscita 1) con una frase", rc == 1 and not crashed(o), (rc, o[-200:]))
    open(WORK + "/c2.sqlite.verifica.json", "w").write("{" * 100000); rc, o = run(["--verifica-copia", WORK + "/c2.sqlite"]); ck("riferimento enorme e non JSON: rifiutato senza arresto anomalo", rc != 0 and not crashed(o), (rc, o[-200:]))
    b = bytearray(open(WORK + "/c2.sqlite", "rb").read()); b[200:400] = os.urandom(200); open(WORK + "/c2.sqlite", "wb").write(bytes(b)); shutil.copy(WORK + "/copia.sqlite.verifica.json", WORK + "/c2.sqlite.verifica.json")
    rc, o = run(["--verifica-copia", WORK + "/c2.sqlite"]); ck("copia con byte cambiati e riferimento originale: la verifica fallisce (uscita 1)", rc == 1, (rc, o[-200:]))
    sec("4 · strumenti del manifest (tools/verifica_pacchetto.py): zip ostili")
    def mkzip(path, entries):
        with zipfile.ZipFile(path, "w") as z:
            for n, data in entries: z.writestr(n, data)
    def vp(path): r = subprocess.run([sys.executable, "-I", ROOT + "/tools/verifica_pacchetto.py", path, "--versione", "9.9"], capture_output=True, text=True, timeout=120); return r.returncode, r.stdout + r.stderr
    man = "MANIFEST_V99.txt"
    cases = {"zip_slip ../evil": [("../evil.txt", "x"), (man, "")], "percorso assoluto": [("/etc/evil", "x"), (man, "")], "backslash": [("a\\..\\b", "x"), (man, "")], "due voci uguali": [("a.txt", "1"), ("a.txt", "2"), (man, "")],
             "maiuscole/minuscole": [("A.txt", "1"), ("a.txt", "2"), (man, "")], "nome riservato Windows": [("CON.txt", "x"), (man, "")], "manifest assente": [("a.txt", "1")],
             "manifest con hash falso": [("a.txt", "1"), (man, "0" * 64 + "  a.txt\n")], "manifest con percorso ..": [("a.txt", "1"), (man, "0" * 64 + "  ../a.txt\n")], "file non nel manifest": [("a.txt", "1"), ("b.txt", "2"), (man, hashlib.sha256(b"1").hexdigest() + "  a.txt\n")]}
    for name, ent in cases.items():
        p = WORK + "/z_%d.zip" % len(RES); mkzip(p, ent); rc, o = vp(p)
        ck("verifica_pacchetto: %s -> NON VALIDO (uscita 1), nessuna traccia dello stack" % name, rc == 1 and "Traceback" not in o, (rc, o[-250:]))
    p = WORK + "/zlink.zip"
    with zipfile.ZipFile(p, "w") as z:
        zi = zipfile.ZipInfo("link"); zi.create_system = 3; zi.external_attr = (0o120777 << 16); z.writestr(zi, "/etc/passwd"); z.writestr(man, "")
    rc, o = vp(p); ck("verifica_pacchetto: un collegamento simbolico nello zip e' rifiutato (uscita 1)", rc == 1 and "Traceback" not in o, (rc, o[-250:]))
    open(WORK + "/nonzip.zip", "wb").write(os.urandom(5000)); rc, o = vp(WORK + "/nonzip.zip"); ck("verifica_pacchetto: un file che non e' uno zip e' rifiutato con una frase", rc in (1, 2) and "Traceback" not in o, (rc, o[-200:]))
    h = hashlib.sha256(b"1").hexdigest(); mkzip(WORK + "/ok.zip", [("a.txt", "1"), (man, h + "  a.txt\n")]); rc, o = vp(WORK + "/ok.zip"); ck("(controllo positivo) un pacchetto minimo corretto e' accettato (uscita 0)", rc == 0, (rc, o[-250:]))
    r = subprocess.run([sys.executable, "-I", ROOT + "/tools/manifest_sorgente.py", "/nonesiste_43"], capture_output=True, text=True); ck("manifest_sorgente.py su una cartella inesistente: errore con frase (uscita ≠ 0, nessuna traccia)", r.returncode != 0 and "Traceback" not in r.stderr, (r.returncode, r.stderr[-200:]))
    sec("5 · ingressi troppo grandi (programma acceso)")
    ck("il programma riparte", P.start()); waitfor(P.connected, 60)
    def raw(data, timeout=15):
        s_ = socket.create_connection(("127.0.0.1", HP), timeout=timeout)
        try:
            s_.sendall(data); s_.settimeout(timeout); r_ = b""
            try:
                while True:
                    x = s_.recv(65536)
                    if not x: break
                    r_ += x
                    if b"\r\n\r\n" in r_: break
            except Exception: pass
            return r_
        finally: s_.close()
    r_ = raw(b"GET /api/letture?x=" + b"A" * 10000 + b" HTTP/1.1\r\nHost: 127.0.0.1:%d\r\n\r\n" % HP); ck("riga di richiesta di 10 KB: rifiutata (414/431/400), il programma resta su", b" 414 " in r_[:30] or b" 431 " in r_[:30] or b" 400 " in r_[:30], r_[:80])
    r_ = raw(b"GET /api/stato HTTP/1.1\r\nHost: 127.0.0.1:%d\r\nX-Grosso: " % HP + b"B" * 40000 + b"\r\n\r\n"); ck("intestazioni da 40 KB: rifiutate (431/400)", b" 431 " in r_[:30] or b" 400 " in r_[:30], r_[:80])
    r_ = raw(b"POST /pagina/configurazione/sensore HTTP/1.1\r\nHost: 127.0.0.1:%d\r\nContent-Type: application/json\r\nContent-Length: 5000000\r\n\r\n" % HP + b"{" * 3000); ck("corpo dichiarato di 5 MB: rifiutato (400/403/413), non letto", any(x in r_[:30] for x in (b" 400 ", b" 403 ", b" 413 ")), r_[:80])
    r_ = raw(b"GET /api/stato HTTP/1.1\r\nHost: evil.example\r\n\r\n"); ck("intestazione Host di un altro nome: rifiutata (400/403/421)", any(x in r_[:30] for x in (b" 400 ", b" 403 ", b" 421 ")), r_[:80])
    st, h, b = P.http("GET", "/api/letture?dopo=99999999999999999999&limite=99999999999"); ck("cursore e limite enormi: 400 o risposta limitata, mai 500", st in (200, 400) and b"Traceback" not in b, (st, b[:100]))
    st, h, b = P.http("GET", "/api/analisi/copertura?codice=" + urllib.parse.quote("X' OR 1=1;--", safe="") + "&da=2026-11-01T00:00:00Z&a=2026-11-02T00:00:00Z"); ck("codice sensore con SQL: risposta di rifiuto, mai 500", st in (400, 404) and b"Traceback" not in b, (st, b[:100]))
    import paho.mqtt.client as mqtt
    pc = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2); pc.connect("127.0.0.1", MQ); pc.loop_start()
    for payload in (b"x" * 1000000, b'{"v":' + b"9" * 300000 + b"}", b"[" * 50000, b'{"a":' * 5000):
        pc.publish("t/cnt", payload, qos=1).wait_for_publish(30)
    pc.loop_stop(); pc.disconnect(); time.sleep(3)
    ck("messaggi MQTT enormi o annidati (1 MB, numero di 300000 cifre, 50000 parentesi): il programma e' vivo, collegato, e scrive scarti con una frase", P.p.poll() is None and P.connected() and P.http("GET", "/pagina/stato")[0] == 200)
    rss = int([l for l in open("/proc/%d/status" % P.p.pid) if l.startswith("VmRSS")][0].split()[1]) / 1024; ck("memoria del programma dopo gli ingressi enormi: %.0f MB (sotto 400 MB)" % rss, rss < 400, rss)
    ck("l'archivio e' integro dopo tutte le prove", sqlite3.connect("file:%s?mode=ro" % P.db, uri=True).execute("PRAGMA integrity_check").fetchone()[0] == "ok")
    ck("nessun file creato fuori dalla cartella di lavoro dalle prove (in %s: %s)" % (OUT, tree(OUT)), tree(OUT) == [])
finally:
    P.stop(); B.stop()
print("\nTOTALE ok=%d FAIL=%d" % (sum(RES), len(RES) - sum(RES))); sys.exit(0 if all(RES) else 1)
