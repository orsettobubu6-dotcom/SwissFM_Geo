# v0.4.43.2 (phase G) - API SECURITY by the IDs SEC-001 ... SEC-020 of the 0.4.43.2 specification, over the two programs:
#   * SwissFM Geo (the API with users, sessions, portfolios): tools/test_api_security_v0443.py is RUN FOR REAL in a private network namespace (`unshare -n`, loopback up; Geo listens ONLY on 8765, hard-coded, and the 8765 of the
#     computer must never be touched) and every one of its check lines is mapped, by section and by words of the check, to ONE SEC id: «  PASS SEC-003 [Geo] <the check>». The suite itself is unchanged (no assertion weakened);
#   * the Collector (Raccoglitore dei sensori): a local instance on 127.0.0.1:18766 (broker of the test on 18885), with an API key, a password for the collection point and sensors with hostile names.
# An item that the product does not have is «NOT_APPLICABLE <id> <reason>» (never PASS); an item that belongs to the tooling is «NOT_RUN <id> coperto da test_strumenti/test_evidenze» (the manifest tools are tested there).
# Known limits are «LIMITE_NOTO <id> <risk> <json>». The absence of findings is not a security certification.
#   python3 tools/test_cybersecurity_v04432.py <repository root> <empty work folder>      exit 1 if a check fails (NOT_RUN and NOT_APPLICABLE do not fail)
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os, sys, json, time, shutil, sqlite3, datetime, subprocess, hashlib, urllib.parse, socket, re, stat, http.client, platform
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from comune_v0443 import Broker, waitfor, iso, UTC, crashed
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2])
DLL = os.environ.get("SWISSFM_DLL") or ROOT + "/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK + "/data")
MQ, HP = 18885, 18766
KEY = "chiave-sec-04432-abcdefghijklmnopqrstuv"; PW = "segretissima-pw-04432-xyz"
RES = []; NA = []; NR = []; LIM = []
def ck(sid, name, cond, detail=""):
    RES.append((sid, bool(cond))); print(("  PASS " if cond else "  FAIL ") + sid + " " + name + ("" if cond or detail == "" else " | " + str(detail)[:900]), flush=True); return bool(cond)
def na(sid, why): NA.append(sid); print("NOT_APPLICABLE %s %s" % (sid, why), flush=True)
def nr(sid, why): NR.append(sid); print("NOT_RUN %s %s" % (sid, why), flush=True)
def lim(sid, risk, obs): LIM.append(sid); print("LIMITE_NOTO %s %s %s" % (sid, risk, json.dumps(obs, separators=(",", ":"), ensure_ascii=False)), flush=True)
def sec(t): print("\n== " + t, flush=True)

# ======================================================================== PART 1: Geo, by mapping the real suite
sec("Parte 1 · SwissFM Geo: tools/test_api_security_v0443.py eseguita in una rete privata (porta 8765 del computer mai toccata)")
GEO = WORK + "/geo"; geo_lines = []
t0 = time.time()
# v0.4.43.2 correction (G-12): the switch SEC_GEO_REGISTRO (read a SAVED register instead of running Geo, and say exit 0) is GONE: the suite of Geo always runs, here and now, in the private network namespace. A register of another run can never stand for this one.
r = subprocess.run([sys.executable, ROOT + "/tools/test_api_security_v0443.py", ROOT, GEO, "--rete-privata"], capture_output=True, text=True, timeout=1500)
geo_out = r.stdout + r.stderr; geo_rc = r.returncode
print("(suite di Geo: uscita %d in %.0f s; il suo registro e' in %s/geo_registro.txt)" % (geo_rc, time.time() - t0, WORK), flush=True)
open(WORK + "/geo_registro.txt", "w", encoding="utf-8").write(geo_out)
RULES = [  # (section regex, check regex, SEC id): the first rule that matches a line decides; a line that matches none is counted under SEC-011 (input validation) if it is in «Richieste malevole», otherwise under its section's default
    (None, r"password salvate|nessuna password in chiaro|registro del programma: nessuna password|le credenziali non si passano|impronta del identificativo|solo l'impronta|messaggi d'errore non mostrano|intestazioni di protezione", "SEC-013"),
    (None, r"sessione scaduta|durata 8 ore", "SEC-005"),
    (None, r"dopo l'uscita|permesso tolto|ruolo abbassato|utente disattivato|cambio password: tutte|l'altra sessione|^uscita$|non si può far uscire", "SEC-006"),
    (None, r"corpo da 20 MB|annidato 5000|di 5000 caratteri|di 300 caratteri|password di 5000", "SEC-012"),
    (None, r"codice HTML|allegato pagina\.html|allegato disegno\.svg|come file e non come pagina", "SEC-010"),
    (None, r"non espone file|allegato \.\.|allegato \.\.\\\\|attraversamento", "SEC-009"),
    (None, r"iniezion|SQL", "SEC-008"),
    (None, r"il programma ascolta solo|intestazione Host", "SEC-020"),
    (None, r"errore interno|500|non si è mai arrestato|risponde ancora|traccia", "SEC-019"),
    (r"CSRF", r".", "SEC-007"),
    (r"^Ruoli", r"altro utente|nome visualizzato", "SEC-004"),
    (r"^Ruoli", r".", "SEC-002"),
    (r"^Isolamento", r"allegato di A|fattura|chiave di idempotenza|fornitori e contratti|avviso di doppione|lavoro di B|non assegna|diagnostica", "SEC-004"),
    (r"^Isolamento", r".", "SEC-003"),
    (r"^Autenticazione", r".", "SEC-001"),
    (r"^Sessioni", r"cookie|identificativo|sessione", "SEC-001"),
    (r"^Richieste malevole", r".", "SEC-011"),
    (r"^Aggiungere edifici", r"MANAGER|ANALYST|portafoglio|senza accesso", "SEC-002"),
    (r"^Aggiungere edifici", r".", "SEC-011"),
    (r"^(Preparazione|Inventario)", r".", None)]
section = ""; geo_n = {}; geo_fail = []
for ln in geo_out.split("\n"):
    m = re.match(r"^== (.*)$", ln)
    if m: section = m.group(1); continue
    m = re.match(r"^  (PASS|FAIL) (.*)$", ln)
    if not m: continue
    st, text = m.groups(); sid = None
    for sr, cr, s in RULES:
        if (sr is None or re.search(sr, section)) and re.search(cr, text): sid = s; break
    if sid is None: continue
    geo_n[sid] = geo_n.get(sid, 0) + 1
    print(("  PASS " if st == "PASS" else "  FAIL ") + sid + " [Geo] " + text[:230], flush=True); RES.append((sid, st == "PASS"))
    if st != "PASS": geo_fail.append((sid, text[:100]))
tot = re.search(r"TOTALE PASS=(\d+) FAIL=(\d+)", geo_out)
ck("SEC-019", "[Geo] la suite di sicurezza di Geo e' stata eseguita davvero: uscita %d, %s; isolata in uno spazio di rete privato" % (geo_rc, tot.group(0) if tot else "nessun totale"), geo_rc == 0 and tot is not None and tot.group(2) == "0" and "isolamento: la prova gira in uno spazio di rete privato" in geo_out, geo_out[-400:])
print("(righe di Geo per SEC: %s)" % json.dumps(dict(sorted(geo_n.items())), ensure_ascii=False), flush=True)
for sid in ("SEC-001", "SEC-002", "SEC-003", "SEC-004", "SEC-005", "SEC-006", "SEC-007", "SEC-008", "SEC-009", "SEC-010", "SEC-011", "SEC-012", "SEC-013", "SEC-019", "SEC-020"):
    ck(sid, "[Geo] la suite di Geo copre %s con %d controlli, tutti superati" % (sid, geo_n.get(sid, 0)), geo_n.get(sid, 0) > 0 and not [f for f in geo_fail if f[0] == sid], [f for f in geo_fail if f[0] == sid])

# ======================================================================== PART 2: the Collector
sec("Parte 2 · Raccoglitore: istanza locale con chiave, password del punto di raccolta e sensori con nomi ostili")
S = [{"codice": "CNT", "nome": "Contatore", "indirizzo": "t/cnt", "valore": "v", "unita": "kWh", "tipo": "CUMULATIVE", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600},
     {"codice": "XSS", "nome": "<script>alert(1)</script><img src=x onerror=alert(2)>", "indirizzo": "t/xss", "valore": "v", "unita": "kW", "tipo": "INSTANT", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600}]
cfg = {"punto_di_raccolta": {"indirizzo": "127.0.0.1", "porta": MQ, "utente": "utente-prova", "password": PW, "tls": False, "nome_cliente": "sec43"}, "ascolto": {"indirizzo": "localhost", "porta": HP, "chiave": KEY}, "sensori": S, "stime_occupanti": []}
CFG = WORK + "/data/sensori.json"; DB = WORK + "/data/sensori.sqlite"
json.dump(cfg, open(CFG, "w"))
env = dict(os.environ, RACCOGLITORE_CONFIG=CFG, RACCOGLITORE_DB=DB, RACCOGLITORE_SENZA_BROWSER="1", RACCOGLITORE_PORTA=str(HP), NO_PROXY="*", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
procs = []
def start():
    lf = open(WORK + "/raccoglitore_%d.log" % int(time.time() * 1000), "ab")
    p = subprocess.Popen(["dotnet", DLL], env=env, cwd=WORK, stdout=lf, stderr=lf, stdin=subprocess.DEVNULL); procs.append(p); return p
def stop(p):
    if p and p.poll() is None:
        p.terminate()
        try: p.wait(30)
        except Exception: p.kill()
import atexit; atexit.register(lambda: [p.kill() for p in procs if p.poll() is None])
def http_(method, path, headers=None, body=None, host=None, timeout=60):
    h = {"Host": host or "localhost:%d" % HP}; h.update(headers or {})
    c = http.client.HTTPConnection("127.0.0.1", HP, timeout=timeout)
    try:
        c.request(method, path, body=body, headers=h); r = c.getresponse(); b = r.read(); return r.status, {k.lower(): v for k, v in r.getheaders()}, b
    except Exception as e: return 0, {}, repr(e).encode()
    finally: c.close()
K = {"X-Chiave": KEY}
def api(path, key=True, method="GET", **kw): return http_(method, path, headers=dict(K if key else {}, **kw.pop("headers", {})), **kw)
B = Broker(MQ); B.start(); prog = start()
ck("SEC-018", "il programma parte (istanza locale, chiave impostata)", waitfor(lambda: http_("GET", "/pagina/stato")[0] == 200, 60))
c = sqlite3.connect(DB); t_ = datetime.datetime.now(UTC) - datetime.timedelta(days=2)
c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES('CNT','t/cnt','v',?,?,'VALID',?,'','SENSORE')", [(iso(t_ + datetime.timedelta(hours=i)), 1000000 + 1000 * i, iso(t_ + datetime.timedelta(hours=i))) for i in range(30)]); c.commit(); c.close()
def snapshot_db():
    c = sqlite3.connect("file:%s?mode=ro" % DB, uri=True); r = (c.execute("select count(*) from letture").fetchone()[0], c.execute("select count(*) from scarti").fetchone()[0], tuple(c.execute("select type,name from sqlite_master order by 1,2").fetchall())); c.close(); return r
db0 = snapshot_db()
src = ""
for f in ("RotteAnalisi.cs", "Web.cs", "RotteGrafici.cs", "Collegare.cs"):
    p_ = ROOT + "/src/SwissFm.Collector/Presentazione/" + f
    if os.path.exists(p_): src += open(p_, encoding="utf-8").read()
API_ROUTES = sorted(set(re.findall(r'MapGet\("(/api/[a-z/]+)"', src)))
ALL500 = []

sec("SEC-001 autenticazione (chiave X-Chiave per /api; la pagina e' solo per questo computer)")
bad = [r_ for r_ in API_ROUTES if api(r_, key=False)[0] != 401]
ck("SEC-001", "senza chiave tutte le %d rotte /api del sorgente rispondono 401" % len(API_ROUTES), API_ROUTES and not bad, bad)
for name, hv in (("chiave sbagliata", "x" * len(KEY)), ("chiave vuota", ""), ("chiave piu' lunga", KEY + "x"), ("chiave piu' corta", KEY[:-1]), ("chiave con SQL", "' OR '1'='1"), ("chiave di 5000 caratteri", "A" * 5000), ("maiuscole cambiate", KEY.upper())):
    s, h, b = http_("GET", "/api/stato", headers={"X-Chiave": hv}); ck("SEC-001", "%s → 401, senza dettagli" % name, s == 401 and b"Traceback" not in b and KEY.encode() not in b, (s, b[:100]))
s, h, b = http_("GET", "/api/stato?chiave=" + KEY); ck("SEC-001", "la chiave non si passa per indirizzo (query) → 401", s == 401, s)
s, h, b = http_("GET", "/api/stato", headers={"Authorization": "Bearer " + KEY, "Cookie": "chiave=" + KEY}); ck("SEC-001", "la chiave in Authorization o in un cookie non vale → 401", s == 401, s)
ck("SEC-001", "con la chiave giusta: 200 (controllo positivo)", api("/api/stato")[0] == 200)
s, h, b = http_("GET", "/api/stato", headers={"X-Chiave": KEY, "X-Forwarded-For": "10.1.2.3"}); ck("SEC-001", "l'intestazione X-Forwarded-For non cambia la decisione (nessuna fiducia in un indirizzo scritto dal cliente)", s == 200, s)
sec("SEC-002 autorizzazioni (nessun ruolo: il programma e' di una persona sola; le scritture sono POST della pagina)")
for m in ("PUT", "DELETE", "PATCH", "TRACE", "OPTIONS"):
    for path in ("/api/stato", "/pagina/stato", "/pagina/configurazione/sensore"):
        s, h, b = http_(m, path, headers=K, body=b"{}"); ck("SEC-002", "%s %s → 405 (nessuna modifica o cancellazione per questa via)" % (m, path), s == 405, s)
s, h, b = api("/api/stato", method="POST", body=b"{}", headers={"Content-Type": "application/json"}); ck("SEC-002", "POST su una rotta di lettura (/api/stato) → 405", s == 405, s)
s, h, b = api("/pagina/configurazione/sensore"); ck("SEC-002", "GET su una rotta di scrittura → 405", s == 405 and "post" in h.get("allow", "").lower(), (s, h.get("allow")))
na("SEC-003", "Raccoglitore: un solo edificio e un solo archivio, nessun portafoglio e nessun utente (l'isolamento dei portafogli e' di Geo: righe [Geo] sopra)")
na("SEC-004", "Raccoglitore: nessun utente e nessuna risorsa di altri utenti (le righe [Geo] sopra coprono le risorse di altri utenti)")
na("SEC-005", "Raccoglitore: nessuna sessione, quindi nessuna scadenza di sessione (chiave statica per /api, gettone per avvio del programma per la pagina). Limite: il gettone non scade finche' il programma non si riavvia")
sec("SEC-006 revoca: il gettone di sicurezza della pagina vale fino al riavvio del programma")
PAGE = {"Origin": "http://localhost:%d" % HP, "Sec-Fetch-Site": "same-origin"}
s, h, b = http_("GET", "/pagina/configurazione", headers=PAGE); tok1 = json.loads(b)["gettone"] if s == 200 else None
ck("SEC-006", "la pagina riceve il gettone dal programma (GET della configurazione, dal computer, con Origin e Sec-Fetch-Site della pagina)", s == 200 and tok1 and len(tok1) >= 43, (s, b[:100]))
W = dict(PAGE, **{"Content-Type": "application/json", "X-Gettone": tok1 or ""})
s, h, b = http_("POST", "/pagina/configurazione/prova-indirizzo", headers=W, body=b"{}")
ck("SEC-006", "con il gettone giusto la richiesta arriva alla rotta (nessun 403: 400 o 200 con una frase)", s in (200, 400, 422) and s != 403, (s, b[:150]))
stop(prog); db_c = sqlite3.connect(DB); db_c.close(); prog = start(); waitfor(lambda: http_("GET", "/pagina/stato")[0] == 200, 60)
s, h, b = http_("GET", "/pagina/configurazione", headers=PAGE); tok2 = json.loads(b)["gettone"]
s2, h2, b2 = http_("POST", "/pagina/configurazione/prova-indirizzo", headers=W, body=b"{}")
ck("SEC-006", "dopo il riavvio il gettone e' un altro e quello vecchio e' rifiutato (403): una pagina vecchia non scrive", tok2 != tok1 and s2 == 403, (s2, b2[:120]))
lim("SEC-005", "NESSUNO", {"gettone_scade": False, "vale_fino_al_riavvio": True, "nota": "il gettone di una pagina aperta non ha scadenza a tempo: la protezione e' il ricevere solo da questo computer, con Origin e Sec-Fetch-Site"})
W = dict(PAGE, **{"Content-Type": "application/json", "X-Gettone": tok2})
sec("SEC-007 CSRF: scritture solo dalla pagina stessa")
for name, hd in (("senza gettone", {k: v for k, v in W.items() if k != "X-Gettone"}), ("gettone di zeri", dict(W, **{"X-Gettone": "0" * 43})), ("gettone vuoto", dict(W, **{"X-Gettone": ""})), ("gettone di 5000 caratteri", dict(W, **{"X-Gettone": "A" * 5000})),
                 ("Origin di un altro sito", dict(W, Origin="http://evil.example")), ("Origin null", dict(W, Origin="null")), ("Origin con la porta sbagliata", dict(W, Origin="http://localhost:9999")),
                 ("senza Origin", {k: v for k, v in W.items() if k != "Origin"}), ("Sec-Fetch-Site cross-site", dict(W, **{"Sec-Fetch-Site": "cross-site"})), ("senza Sec-Fetch-Site", {k: v for k, v in W.items() if k != "Sec-Fetch-Site"})):
    s, h, b = http_("POST", "/pagina/configurazione/prova-indirizzo", headers=hd, body=b"{}"); ck("SEC-007", "scrittura %s → 403, non eseguita" % name, s == 403, (s, b[:100]))
s, h, b = http_("POST", "/pagina/configurazione/prova-indirizzo", headers=dict(W, **{"Content-Type": "text/plain"}), body=b"{}"); ck("SEC-007", "gettone giusto ma Content-Type text/plain (modulo di un altro sito) → 415", s == 415, s)
s, h, b = http_("POST", "/pagina/configurazione/prova-indirizzo?gettone=" + tok2, headers={k: v for k, v in W.items() if k != "X-Gettone"}, body=b"{}"); ck("SEC-007", "gettone nell'indirizzo invece che nell'intestazione → 403", s == 403, s)
s, h, b = http_("POST", "/pagina/configurazione/prova-indirizzo", headers=W, body=b"{}", host="evil.example"); ck("SEC-007", "intestazione Host di un altro sito (DNS rebinding) → 400/403", s in (400, 403), s)
ck("SEC-007", "nessuna intestazione CORS: un altro sito non puo' leggere le risposte", "access-control-allow-origin" not in api("/api/stato")[1] and "access-control-allow-origin" not in http_("GET", "/pagina/stato", headers={"Origin": "http://evil.example"})[1])
sec("SEC-008 SQL injection")
payloads = ["x' OR '1'='1' --", "'; DROP TABLE letture; --", "1 UNION SELECT valore FROM archivio_meta--", "CNT' AND 1=(SELECT count(*) FROM letture)--", "%27%20OR%201=1", "\" OR \"\"=\""]
for pl in payloads:
    for path in ("/api/analisi/copertura?codice=%s&da=2026-11-01T00:00:00Z&a=2026-11-02T00:00:00Z", "/api/serie?codice=%s&da=2026-11-01T00:00:00Z&a=2026-11-02T00:00:00Z", "/api/letture?dopo=%s", "/api/verdetto?modello=%s&da=2026-11-01T00:00:00Z&a=2026-11-02T00:00:00Z"):
        s, h, b = api(path % urllib.parse.quote(pl, safe="")); ALL500.append(s); ck("SEC-008", "%s con «%s»: rifiuto o risposta vuota, mai 500, nessuna traccia" % (path.split("?")[0], pl[:24]), s in (200, 400, 404) and b"Traceback" not in b and b"SQLite" not in b, (s, b[:120]))
ck("SEC-008", "dopo tutte le iniezioni l'archivio e' identico (stesse righe, stesse tabelle: nulla cancellato, nulla aggiunto)", snapshot_db() == db0, (snapshot_db(), db0))
n_conc = sum(len(re.findall(r'(?:SELECT|INSERT INTO|UPDATE |DELETE FROM)[^;\n]*"\s*\+', open(os.path.join(r_, f), encoding="utf-8").read())) for r_, _, fs in os.walk(ROOT + "/src/SwissFm.Collector") if "/obj" not in r_ and "/bin" not in r_ for f in fs if f.endswith(".cs"))
print("       nota (NON e' un controllo): nel sorgente del Raccoglitore ci sono %d istruzioni SQL costruite con frammenti costanti (nome di colonna o di tabella, clausola di taglio); i valori sono sempre parametri @pN. La prova della parametrizzazione sono i controlli sopra, non questa riga" % n_conc, flush=True)
sec("SEC-009 attraversamento di percorso")
leaks = []
for p_ in ("/assets/..%2f..%2f..%2fdata%2fsensori.json", "/%2e%2e/%2e%2e/etc/passwd", "/..%2fsensori.json", "/assets/%2e%2e%5c%2e%2e%5csensori.json", "/data/sensori.sqlite", "/sensori.json", "/sensori.sqlite", "//etc/passwd", "/pagina/../sensori.json", "/api/../data/sensori.json", "/assets/..;/sensori.json", "/assets/pagina.js%00.json"):
    s, h, b = api(p_); ck("SEC-009", "GET %s non espone file (404/400)" % p_, s in (400, 404) and PW.encode() not in b and b"root:" not in b and b"punto_di_raccolta" not in b, (s, b[:80]))
sec("SEC-010 XSS")
s, h, b = api("/pagina/stato"); s2, h2, b2 = api("/api/stato")
ck("SEC-010", "i nomi con codice HTML (<script>, onerror) arrivano come testo JSON con Content-Type application/json e nosniff, mai come pagina", s == 200 and b"<script>" in b and h["content-type"].startswith("application/json") and h.get("x-content-type-options") == "nosniff", (s, h.get("content-type")))
csp = h.get("content-security-policy", ""); ck("SEC-010", "Content-Security-Policy: script-src 'self' (nessuno script in linea), object-src 'none', frame-ancestors 'none', form-action 'none'; X-Frame-Options DENY", "script-src 'self'" in csp and "'unsafe-inline'" not in csp.split("style-src")[0] and "object-src 'none'" in csp and "frame-ancestors 'none'" in csp and h.get("x-frame-options") == "DENY", csp)
js_dir = ROOT + "/src/SwissFm.Collector/Presentazione/Pagina"; bad_js = []
for f in sorted(os.listdir(js_dir)):
    if f.endswith((".js", ".html")):
        t = open(js_dir + "/" + f, encoding="utf-8").read()
        for pat in ("innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function"):
            if pat in t: bad_js.append((f, pat))
        if f.endswith(".html") and re.search(r"<script(?![^>]*src=)[^>]*>", t): bad_js.append((f, "script in linea"))
ck("SEC-010", "il codice della pagina non usa innerHTML, outerHTML, insertAdjacentHTML, document.write, eval, new Function e non ha script in linea (i dati entrano solo come testo)", bad_js == [], bad_js)
sec("SEC-011 validazione degli input")
for name, path in (("data non valida", "/api/verdetto?modello=M&da=ieri&a=oggi"), ("formato sconosciuto", "/api/verdetto?modello=M&da=2026-11-01T00:00:00Z&a=2026-11-02T00:00:00Z&formato=exe"), ("metodo sconosciuto", "/api/verdetto?modello=M&da=2026-11-01T00:00:00Z&a=2026-11-02T00:00:00Z&metodo=v9"),
                   ("cursore enorme", "/api/letture?dopo=99999999999999999999&limite=99999999999"), ("limite negativo", "/api/letture?limite=-5"), ("codice mancante", "/api/analisi/copertura?da=2026-11-01T00:00:00Z&a=2026-11-02T00:00:00Z")):
    s, h, b = api(path); ALL500.append(s); ck("SEC-011", "%s: 400/404 con una frase oppure risposta limitata, mai 500" % name, s in (200, 400, 404) and b"Traceback" not in b, (s, b[:100]))
for name, body in (("JSON troncato", b'{"codice":'), ("corpo vuoto", b""), ("lista al posto di oggetto", b"[]"), ("annidato 5000 livelli", b"[" * 5000), ("UTF-8 non valido", b"\xff\xfe\xfd{")):
    s, h, b = http_("POST", "/pagina/configurazione/prova-indirizzo", headers=W, body=body); ALL500.append(s); ck("SEC-011", "scrittura con %s → 400, non eseguita" % name, s == 400, (s, b[:100]))
sec("SEC-012 richieste eccessivamente grandi")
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
r_ = raw(b"GET /api/letture?x=" + b"A" * 10000 + b" HTTP/1.1\r\nHost: localhost:%d\r\n\r\n" % HP); ck("SEC-012", "riga di richiesta di 10 KB: 414/431/400", any(x in r_[:30] for x in (b" 414 ", b" 431 ", b" 400 ")), r_[:60])
r_ = raw(b"GET /api/stato HTTP/1.1\r\nHost: localhost:%d\r\nX-Grosso: " % HP + b"B" * 40000 + b"\r\n\r\n"); ck("SEC-012", "intestazioni da 40 KB: 431/400", any(x in r_[:30] for x in (b" 431 ", b" 400 ")), r_[:60])
s, h, b = http_("POST", "/pagina/configurazione/prova-indirizzo", headers=W, body=b'{"a":"' + b"x" * 70000 + b'"}'); ck("SEC-012", "corpo di 70 KB (oltre i 64 KiB ammessi) con gettone giusto → 413", s == 413, (s, b[:100]))
r_ = raw(b"POST /pagina/configurazione/sensore HTTP/1.1\r\nHost: localhost:%d\r\nContent-Type: application/json\r\nContent-Length: 5000000\r\n\r\n" % HP + b"{" * 3000); ck("SEC-012", "corpo dichiarato di 5 MB senza gettone: 400/403/413, non letto", any(x in r_[:30] for x in (b" 400 ", b" 403 ", b" 413 ")), r_[:60])
ck("SEC-012", "il programma e' ancora vivo e risponde dopo le richieste enormi", prog.poll() is None and api("/api/stato")[0] == 200)
sec("SEC-013 esposizione di credenziali")
bodies = {}
for p_ in ("/pagina/stato", "/api/stato", "/pagina/configurazione", "/pagina/analisi/modelli", "/api/analisi/albero"):
    s, h, b = http_("GET", p_, headers=dict(K, **PAGE)); bodies[p_] = (s, b)
leak = [p_ for p_, (s, b) in bodies.items() if PW.encode() in b or KEY.encode() in b]
ck("SEC-013", "la password del punto di raccolta e la chiave dell'interfaccia non compaiono in nessuna risposta di lettura (stato, configurazione, modelli, albero)", leak == [] and all(s == 200 for s, b in bodies.values()), (leak, {p_: s for p_, (s, b) in bodies.items()}))
logs = "".join(open(WORK + "/" + f, errors="replace").read() for f in os.listdir(WORK) if f.startswith("raccoglitore_"))
ck("SEC-013", "il registro del programma (uscita standard) non contiene la password, la chiave, il gettone", PW not in logs and KEY not in logs and tok1 not in logs and tok2 not in logs, "")
sec("SEC-014 accesso non autorizzato ai backup")
stop(prog); prog = None
rc = subprocess.run(["dotnet", DLL, "--copia-sicurezza", WORK + "/copie/copia.sqlite"], env=env, cwd=WORK, capture_output=True, text=True, timeout=120)
ck("SEC-014", "una copia di sicurezza si fa (uscita 0)", rc.returncode == 0, rc.stdout + rc.stderr)
modes = {f: stat.S_IMODE(os.stat(WORK + "/copie/" + f).st_mode) for f in os.listdir(WORK + "/copie")}
ck("SEC-014", "la copia e il suo riferimento (.verifica.json) sono leggibili e scrivibili dal solo proprietario (modo 0600, Linux): %s" % {k: oct(v) for k, v in modes.items()}, modes and all(m == 0o600 for m in modes.values()), modes)
os.makedirs(WORK + "/data/copie", exist_ok=True); shutil.copy(WORK + "/copie/copia.sqlite", WORK + "/data/copia.sqlite"); prog = start(); waitfor(lambda: http_("GET", "/pagina/stato")[0] == 200, 60)
ck("SEC-014", "nessuna rotta serve le copie o l'archivio (/copia.sqlite, /data/copia.sqlite, /copie/, /sensori.sqlite.lock): 404", all(api(p_)[0] in (400, 404) for p_ in ("/copia.sqlite", "/data/copia.sqlite", "/copie/copia.sqlite", "/sensori.sqlite.lock", "/pagina/copia", "/api/copia")))
rc = subprocess.run(["dotnet", DLL, "--ripristina", WORK + "/copie/copia.sqlite"], env=env, cwd=WORK, capture_output=True, text=True, timeout=120)
ck("SEC-014", "il ripristino non e' una rotta di rete ed e' rifiutato senza --sovrascrivi e con il programma acceso (uscita ≠ 0, nessuna traccia dello stack)", rc.returncode != 0 and not crashed(rc.stdout + rc.stderr), (rc.returncode, (rc.stdout + rc.stderr)[-200:]))
lim("SEC-014", "RR-06", {"riferimento_firmato": False, "nota": "il .verifica.json non e' firmato: chi scrive nella cartella delle copie rifa copia e riferimento insieme"})
nr("SEC-015", "coperto da test_strumenti/test_evidenze (manipolazione dei manifest: verifica_pacchetto.py, manifest_sorgente.py, verificatore delle evidenze; strumenti, non scritto qui)")
sec("SEC-016 accesso ai log")
ck("SEC-016", "nessuna rotta serve registri (/log, /logs, /pagina/log, /api/log, /data/prog.log): 404", all(api(p_)[0] in (400, 404) for p_ in ("/log", "/logs", "/pagina/log", "/api/log", "/api/logs", "/data/raccoglitore.log")))
files = sorted(f for f in os.listdir(WORK + "/data") if not os.path.isdir(WORK + "/data/" + f))
ck("SEC-016", "il programma non scrive nessun file di registro nella cartella dei dati (solo l'archivio, i suoi -wal/-shm/.lock e sensori.json): %s" % files, not [f for f in files if f.endswith((".log", ".txt"))], files)
lim("SEC-016", "NESSUNO", {"registro": "uscita standard del processo", "protezione": "quella del sistema operativo o del servizio che lo avvia", "nota": "il programma non ha un registro proprio da proteggere"})
sec("SEC-017 vulnerabilita delle dipendenze")
today = datetime.datetime.now(UTC).strftime("%Y-%m-%d")
dv = subprocess.run(["dotnet", "--version"], capture_output=True, text=True, env=dict(os.environ, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")).stdout.strip()
print("       strumento: dotnet %s, comando «dotnet list SwissFm.sln package --vulnerable --include-transitive», data %s, fonte https://api.nuget.org/v3/index.json (%s)" % (dv, today, platform.platform()), flush=True)
try:
    r = subprocess.run(["dotnet", "list", ROOT + "/SwissFm.sln", "package", "--vulnerable", "--include-transitive"], capture_output=True, text=True, timeout=600, env=dict(os.environ, DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")); o = r.stdout + r.stderr
    open(WORK + "/dotnet_vulnerable.txt", "w", encoding="utf-8").write(o)
    nvuln = len(re.findall(r"has no vulnerable packages", o)); bad_ = re.findall(r"has the following vulnerable packages", o); unreachable = re.search(r"Unable to load the service index|Failed to retrieve|error NU1301|could not be reached|Unable to find", o)
    if unreachable or (nvuln == 0 and not bad_): nr("SEC-017", "la fonte delle vulnerabilita' non e' raggiungibile da questa macchina (uscita %d): %s" % (r.returncode, o.strip()[-200:].replace("\n", " ")))
    else: ck("SEC-017", "dotnet list package --vulnerable --include-transitive (dotnet %s, %s): %d progetti senza pacchetti vulnerabili, %d con pacchetti vulnerabili" % (dv, today, nvuln, len(bad_)), r.returncode == 0 and nvuln >= 8 and not bad_, o[-600:])
except Exception as e: nr("SEC-017", "il comando non e' riuscito: %r" % (e,))
sec("SEC-018 permessi dei processi")
pid = prog.pid; status = open("/proc/%d/status" % pid).read(); uid = re.search(r"Uid:\s+(\d+)", status).group(1); capeff = re.search(r"CapEff:\s+(\w+)", status).group(1)
am = stat.S_IMODE(os.stat(DB).st_mode); cm = stat.S_IMODE(os.stat(CFG).st_mode)
ck("SEC-018", "i file creati dal programma non sono scrivibili da altri (archivio %s: gruppo e altri senza scrittura)" % oct(am), am & 0o022 == 0, oct(am))
ck("SEC-018", "il processo non ha bit setuid/setgid sul file eseguito e ascolta solo con i privilegi dell'utente che lo avvia (porta > 1024: %d)" % HP, HP > 1024 and not (os.stat(DLL).st_mode & (stat.S_ISUID | stat.S_ISGID)))
lim("SEC-018", "RR-16", {"uid_del_processo_in_prova": int(uid), "CapEff": capeff, "modo_archivio": oct(am), "modo_configurazione": oct(cm), "nota": "il programma non abbassa i privilegi, non rifiuta di girare da amministratore e non imposta il modo dell'archivio vivo (solo quello delle copie: 0600); chi lo avvia decide l'utente e la umask"})
sec("SEC-019 gestione delle eccezioni")
ck("SEC-019", "in tutte le richieste ostili del Raccoglitore nessuna risposta 500 (%d richieste controllate)" % len(ALL500), 500 not in ALL500 and len(ALL500) > 20, [x for x in ALL500 if x >= 500])
logs = "".join(open(WORK + "/" + f, errors="replace").read() for f in os.listdir(WORK) if f.startswith("raccoglitore_"))
ck("SEC-019", "il registro del programma non ha eccezioni non gestite ne' tracce dello stack dopo le richieste ostili", "Unhandled" not in logs and "   at SwissFm" not in logs, logs[-300:])
ck("SEC-019", "l'archivio e' integro dopo tutte le prove (PRAGMA integrity_check)", sqlite3.connect("file:%s?mode=ro" % DB, uri=True).execute("PRAGMA integrity_check").fetchone()[0] == "ok")
sec("SEC-020 isolamento delle reti tecniche (che cosa e' in ascolto, dove)")
def listening(pid_):
    inodes = set()
    for fd in os.listdir("/proc/%d/fd" % pid_):
        try:
            t = os.readlink("/proc/%d/fd/%s" % (pid_, fd))
            if t.startswith("socket:["): inodes.add(t[8:-1])
        except OSError: pass
    out = []
    for fn, v6 in (("/proc/net/tcp", False), ("/proc/net/tcp6", True)):
        if not os.path.exists(fn): continue
        for ln in open(fn).read().split("\n")[1:]:
            f = ln.split()
            if len(f) > 9 and f[3] == "0A" and f[9] in inodes:
                ip, port = f[1].split(":"); out.append(("::1" if ip == "00000000000000000000000001000000" else "::" if set(ip) == {"0"} else "?" + ip) if v6 else ".".join(str(int(ip[i:i + 2], 16)) for i in (6, 4, 2, 0)) + ":%d" % int(port, 16))
                if v6: out[-1] = out[-1] + ":%d" % int(port, 16)
    return out
from linux_qa_r3 import established_ipv4 as established
ls_ = listening(pid)
ck("SEC-020", "i socket in ascolto del Raccoglitore sono SOLO sul loopback e sulla sola porta della pagina (%s)" % ls_, ls_ != [] and all(x.startswith(("127.0.0.1:", "::1:")) and x.endswith(":%d" % HP) for x in ls_), ls_)
waitfor(lambda: ("127.0.0.1:%d" % MQ) in established(pid), 30)
ck("SEC-020", "verso la rete tecnica il programma e' solo CLIENTE: la sua connessione al punto di raccolta e' in uscita (127.0.0.1:%d), non apre nessuna porta MQTT" % MQ, ("127.0.0.1:%d" % MQ) in established(pid) and not [x for x in ls_ if x.endswith(":1883") or x.endswith(":%d" % MQ)], (established(pid), ls_))
ck("SEC-020", "il programma non scrive mai verso gli impianti (nessuna pubblicazione MQTT: ADR 0006): il codice non contiene chiamate di pubblicazione", not re.search(r"PublishAsync|\.Publish\(", "".join(open(os.path.join(r_, f), encoding="utf-8", errors="ignore").read() for r_, _, fs in os.walk(ROOT + "/src/SwissFm.Collector") if "/obj" not in r_ and "/bin" not in r_ for f in fs if f.endswith(".cs"))))
# a configuration that asks to listen on every interface WITHOUT a key must be refused
stop(prog); prog = None
cfg2 = json.loads(json.dumps(cfg)); cfg2["ascolto"] = {"indirizzo": "0.0.0.0", "porta": 18887, "chiave": ""}; json.dump(cfg2, open(WORK + "/cfg_rete.json", "w"))
env2 = dict(env, RACCOGLITORE_CONFIG=WORK + "/cfg_rete.json", RACCOGLITORE_DB=WORK + "/rete.sqlite", RACCOGLITORE_PORTA="18887")
r2 = subprocess.run(["dotnet", DLL, "--controlla"], env=env2, cwd=WORK, capture_output=True, text=True, timeout=60)
ck("SEC-020", "una configurazione che chiede di ascoltare su tutte le interfacce SENZA chiave e' rifiutata da --controlla (uscita 2, una frase): la rete tecnica non si espone per errore", r2.returncode == 2 and not crashed(r2.stdout + r2.stderr), (r2.returncode, (r2.stdout + r2.stderr)[-300:]))
cfg2["ascolto"]["chiave"] = KEY; json.dump(cfg2, open(WORK + "/cfg_rete.json", "w"))
r3 = subprocess.run(["dotnet", DLL, "--controlla"], env=env2, cwd=WORK, capture_output=True, text=True, timeout=60)
ck("SEC-020", "anche CON una chiave l'ascolto sulla rete e' rifiutato (uscita 2): la chiave viaggerebbe in chiaro, senza HTTPS", r3.returncode == 2 and "in chiaro" in (r3.stdout + r3.stderr), (r3.returncode, (r3.stdout + r3.stderr)[-300:]))
cfg2["consenti_ascolto_in_chiaro"] = True; json.dump(cfg2, open(WORK + "/cfg_rete.json", "w"))
r4 = subprocess.run(["dotnet", DLL, "--controlla"], env=env2, cwd=WORK, capture_output=True, text=True, timeout=60)
ck("SEC-020", "l'ascolto sulla rete e' possibile solo con la scelta scritta «consenti_ascolto_in_chiaro»: true (uscita %d)" % r4.returncode, r4.returncode == 0, (r4.returncode, (r4.stdout + r4.stderr)[-300:]))
lim("SEC-020", "NESSUNO", {"ascolto_in_rete_con_scelta_esplicita": r4.returncode == 0, "https": False, "nota": "con la scelta esplicita il programma ascolta sulla rete SENZA HTTPS: non e' provato qui; la separazione delle reti tecniche e' una decisione di installazione"})
B.stop()
# ======================================================================== summary
ko = [(s, ) for s, c in RES if not c]
print("\nRIEPILOGO per SEC:")
for i in range(1, 21):
    sid = "SEC-%03d" % i; n = [c for s, c in RES if s == sid]
    st = "FAIL" if any(not c for c in n) else ("PASS" if n else ("NOT_APPLICABLE" if sid in NA else "NOT_RUN" if sid in NR else "NON_COPERTO"))
    if sid in NA and not n: st = "NOT_APPLICABLE"
    print("%s %s (%d controlli%s%s)" % (sid, st, len(n), ", Raccoglitore: NOT_APPLICABLE" if sid in NA and n else "", ", limiti noti: %d" % LIM.count(sid) if sid in LIM else ""), flush=True)
print("\nTOTALE ok=%d FAIL=%d NOT_APPLICABLE=%d NOT_RUN=%d LIMITE_NOTO=%d" % (sum(1 for s, c in RES if c), len(ko), len(NA), len(NR), len(LIM)))
print("L'assenza di rilievi non e' una certificazione di sicurezza.")
sys.exit(1 if ko else 0)
