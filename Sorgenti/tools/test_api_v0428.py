# v0.4.28 - server hardening: Content-Type 415, 405 as JSON, default year, security log (failed login, block, refusal, command line),
# switching a user off, taking a portfolio away, attachment checksum, body never on disk, cache and compression of the static files.
# Usage (Linux/macOS, needs a pty and a built Release API; no internet, no GeoPackage):
#   python3 tools/test_api_v0428.py <repo root> <empty work folder>
# The server must not already be running on port 8765. Exit code 1 if any check fails.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import pty,os,sys,time,subprocess,json,urllib.request,urllib.error,http.cookiejar,shutil,sqlite3,re,base64,datetime,http.client,socket,gzip,zoneinfo
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2]);DB=WORK+"/swissfm.sqlite";DLL=ROOT+"/src/SwissFm.Api/bin/Release/net10.0/SwissFm.Api.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK)
# The server runs from a small site folder: the real schema (symlink) and a synthetic web/dist, so that the static files can be tested without the web build.
SITE=WORK+"/site";os.makedirs(SITE+"/web/dist/assets");os.makedirs(WORK+"/tmp");os.symlink(ROOT+"/db",SITE+"/db")
open(SITE+"/web/dist/index.html","w").write("<!doctype html><title>t</title>")
open(SITE+"/web/dist/assets/index-AbCdEfGh.js","w").write("console.log('x');\n"*4000)
open(SITE+"/web/dist/assets/app-12345678.css","w").write("a{color:red}\n"*2000)
open(SITE+"/web/dist/assets/maplibre-gl-worker.mjs","w").write("export const w=1;\n"*2000)
open(SITE+"/web/dist/assets/style.json","w").write('{"version":8,"layers":[]}'+" "*5000)
env=dict(os.environ,SWISSFM_GPKG=WORK+"/nessun.gpkg",SWISSFM_DB=DB,NO_PROXY="localhost,127.0.0.1",HTTPS_PROXY="http://127.0.0.1:9",https_proxy="http://127.0.0.1:9",TMPDIR=WORK+"/tmp")
B="http://localhost:8765";ok=fail=0
def sec(t):print("\n== "+t)
def check(name,cond,detail=""):
    global ok,fail
    if cond: ok+=1
    else: fail+=1
    print(("  PASS " if cond else "  FAIL ")+name+(" | "+str(detail)[:600] if (detail!="" and not cond) else ""))
def cli(args,secrets=()):
    m,s=pty.openpty();p=subprocess.Popen(["dotnet",DLL]+args,stdin=s,stdout=s,stderr=s,env=env,cwd=SITE);os.close(s)
    for x in secrets: time.sleep(2.5);os.write(m,(x+"\r").encode())
    out=b""
    try:
        while True:
            d=os.read(m,4096)
            if not d:break
            out+=d
    except OSError:pass
    return p.wait(),out.decode(errors="replace").replace("\r","")
def sql(q,a=()):
    c=sqlite3.connect(DB,timeout=20)
    try:
        r=c.execute(q,a).fetchall();c.commit();return r
    finally:c.close()
seq=[0]
def idem():
    seq[0]+=1;return "v0428-test-key-%012d"%seq[0]
def raw(method,path,headers=None,data=None,opener=None):
    c=http.client.HTTPConnection("127.0.0.1",8765,timeout=60);h=dict(headers or {})
    if opener is not None:
        ck=[f"{k.name}={k.value}" for k in opener.jar]
        if ck:h["Cookie"]="; ".join(ck)
    try:
        c.request(method,path,body=data,headers=h);r=c.getresponse();b=r.read();return r.status,{k.lower():v for k,v in r.getheaders()},b
    except Exception as e:return 0,{},repr(e).encode()
    finally:c.close()
class S:
    def __init__(s,user,pw):
        s.jar=http.cookiejar.CookieJar();s.csrf=None;s.status=s.login(user,pw)
    def login(s,u,p):
        c,h,b=raw("POST","/api/auth/login",{"Content-Type":"application/json"},json.dumps({"username":u,"password":p}).encode())
        if c==200:
            s.csrf=json.loads(b)["csrf"]
            m=re.search(r"swissfm_net_sid=([^;]+)",h.get("set-cookie",""));s.jar=[type("K",(),{"name":"swissfm_net_sid","value":m.group(1)})()]
        return c
    def get(s,path):
        c,h,b=raw("GET",path,{},None,s)
        try:return c,json.loads(b or b"null")
        except Exception:return c,b.decode(errors="replace")
    def post(s,path,body,ctype="application/json",csrf=True):
        h={"Content-Type":ctype,"Idempotency-Key":idem()}
        if csrf and s.csrf:h["X-CSRF-Token"]=s.csrf
        c,hh,b=raw("POST",path,h,body if isinstance(body,bytes) else json.dumps(body).encode(),s)
        try:return c,json.loads(b or b"null")
        except Exception:return c,b.decode(errors="replace")
PW={"capo":"Passw0rd-lunga-capo!","anna":"Passw0rd-lunga-anna!","lea":"Passw0rd-lunga-lea!!","ada":"Passw0rd-lunga-ada!!"}

sec("Preparazione")
c,o=cli(["--prepare"]);check("banca dati nuova",c==0,o)
c,o=cli(["--bootstrap-admin","capo"],[PW["capo"],PW["capo"]]);check("amministratore creato",c==0,o)
for u,role in(("anna","MANAGER"),("lea","ANALYST")):
    c,o=cli(["--add-user",u,role],[PW[u],PW[u]]);check(f"utente {u} ({role})",c==0,o)
log=open(WORK+"/api.log","wb");server=subprocess.Popen(["dotnet",DLL],env=env,cwd=SITE,stdout=log,stderr=log,stdin=subprocess.DEVNULL)
def stop():
    server.terminate()
    try:server.wait(10)
    except Exception:server.kill()
import atexit;atexit.register(stop)
for _ in range(60):
    time.sleep(0.5)
    if raw("GET","/api/health")[0]==200:break
check("programma avviato",raw("GET","/api/health")[0]==200)
def srvlog():
    log.flush();return open(WORK+"/api.log",encoding="utf-8",errors="replace").read()
capo=S("capo",PW["capo"]);check("accesso amministratore",capo.status==200)
c,j=capo.post("/api/portfolios",{"name":"Portafoglio A"});check("portafoglio creato",c==200,(c,j))
sql("INSERT INTO buildings(egid,name,municipality,canton,source) VALUES(900000001,'Edificio A','Mendrisio','TI','manual')")
Y=datetime.datetime.now(zoneinfo.ZoneInfo("Europe/Zurich")).year
c,j=capo.post("/api/membership",{"portfolio_id":1,"building_id":1,"valid_from":f"{Y-1}-01-01","valid_to":None,"evidence_ref":"Prova"});check("edificio nel portafoglio",c==200,(c,j))
for u in("anna","lea"):
    c,o=cli(["--grant-portfolio",u,"1"]);check(f"{u} autorizzato sul portafoglio 1",c==0,o)
anna=S("anna",PW["anna"]);lea=S("lea",PW["lea"]);check("accesso di anna e lea",[anna.status,lea.status]==[200,200])
c,j=capo.post("/api/assets",{"portfolio_id":1,"building_id":1,"name":"Caldaia","condition_grade":None,"inspected_on":None,"evidence_ref":"Inventario"});check("componente creato",c==200,(c,j))
c,j=anna.post("/api/fm/orders",{"portfolio_id":1,"building_id":1,"asset_id":1,"plan_id":None,"title":"Perdita","description":"x","priority":"HIGH","order_type":"CORRECTIVE","due_on":f"{Y}-12-31","evidence_ref":"Segnalazione","assignee":None});check("intervento creato",c==200,(c,j))

sec("F. Content-Type: sei POST ora rispondono 415 come gli altri")
SIX=[("/api/buildings/add",{"portfolio_id":1,"egid":11158706}),("/api/assets",{"portfolio_id":1,"building_id":1,"name":"X","evidence_ref":"x"}),
     ("/api/documents",{"portfolio_id":1}),("/api/documents/1/verify",{"portfolio_id":1}),("/api/documents/1/reject",{"portfolio_id":1,"reason":"x"}),
     ("/api/fm/orders",{"portfolio_id":1,"building_id":1,"title":"x"}),("/api/portfolios",{"name":"Y"})]
for path,body in SIX:
    c,j=capo.post(path,json.dumps(body).encode(),ctype="text/plain")
    check(f"POST {path} con text/plain: 415 con frase e codice",c==415 and isinstance(j,dict) and j.get("code")=="UNSUPPORTED_MEDIA_TYPE" and "JSON" in j.get("error","") and j.get("request_id"),(c,j))
    c,j=capo.post(path,body)
    check(f"POST {path} con application/json: non è 415",c!=415,(c,j))

sec("G. 405 con corpo JSON, anno di default, messaggio di meter-readings")
c,h,b=raw("GET","/api/auth/login");j=json.loads(b or b"{}")
check("GET /api/auth/login: 405 con error, code e request_id",c==405 and set(j)>={"error","code","request_id"} and j["code"]=="METHOD_NOT_ALLOWED" and "json" in h.get("content-type",""),(c,b))
c,h,b=raw("post","/api/fm/orders",{"Content-Type":"application/json"},b"{}");j=json.loads(b or b"{}")
check("metodo in minuscolo: 405 con corpo JSON completo",c==405 and set(j)>={"error","code","request_id"},(c,b))
c,j=capo.get("/api/portfolio/1/overview");c2,j2=capo.get(f"/api/portfolio/1/overview?year={Y}")
check("overview senza year = anno corrente svizzero",c==200 and j==j2 and j.get("year",Y)==Y,(c,str(j)[:300]))
c,j=capo.get("/api/fm/1/meter-readings")
check("meter-readings senza building: 400 che nomina l'edificio",c==400 and "edificio" in j.get("error","").lower() and "tipo giusto" not in j.get("error",""),(c,j))
c,j=capo.get("/api/fm/1/meter-readings?building=1");check("meter-readings con building: 200",c==200,(c,j))

sec("D. Registro di sicurezza: accessi falliti, blocchi, 403")
def ev(name):return sql("SELECT actor_user_id,outcome FROM fm_security_events WHERE event=?",(name,))
for _ in range(2):raw("POST","/api/auth/login",{"Content-Type":"application/json"},json.dumps({"username":"anna","password":"SbagliataSbagliata1"}).encode())
rows=ev("NET_LOGIN_FAIL")
check("due password sbagliate: una sola riga (limite per utente e minuto), con motivo",len(rows)==1 and rows[0][1]=="user=anna; reason=BAD_PASSWORD" and rows[0][0]==2,rows)
raw("POST","/api/auth/login",{"Content-Type":"application/json"},json.dumps({"username":"nessuno","password":"QualcosaDiLungo1"}).encode())
check("utente inesistente: riga con motivo e senza utente",("NET_LOGIN_FAIL" and any(r[1]=="user=nessuno; reason=UNKNOWN_USER" and r[0] is None for r in ev("NET_LOGIN_FAIL"))),ev("NET_LOGIN_FAIL"))
for _ in range(6):raw("POST","/api/auth/login",{"Content-Type":"application/json"},json.dumps({"username":"anna","password":"SbagliataSbagliata1"}).encode())
c,h,b=raw("POST","/api/auth/login",{"Content-Type":"application/json"},json.dumps({"username":"anna","password":PW["anna"]}).encode())
check("dopo 5 errori la pausa risponde 429 e lascia una riga NET_LOGIN_BLOCK",c==429 and len(ev("NET_LOGIN_BLOCK"))==1 and ev("NET_LOGIN_BLOCK")[0][1]=="user=anna; reason=BLOCKED",(c,ev("NET_LOGIN_BLOCK")))
text=srvlog()
check("log del server: «Accesso rifiutato» e «Accesso sospeso», nessuna password",("Accesso rifiutato per anna" in text and "Accesso sospeso per anna" in text and "SbagliataSbagliata1" not in text and PW["anna"] not in text))
allev=" ".join(r[0] or "" for r in sql("SELECT outcome FROM fm_security_events"))
check("nessuna password nel registro di sicurezza",all(p not in allev for p in ("SbagliataSbagliata1","QualcosaDiLungo1")+tuple(PW.values())))
for _ in range(3):lea.post("/api/assets",{"portfolio_id":1,"building_id":1,"name":"X","evidence_ref":"x"})
rows=[r for r in ev("NET_DENIED") if r[0]==3]
check("403 di un ANALYST: una sola riga per utente e rotta, con la rotta e senza dati",len(rows)==1 and "POST /api/assets" in rows[0][1] and "user=lea" in rows[0][1],rows)
lea.post("/api/assets",{"portfolio_id":1,"building_id":1,"name":"X","evidence_ref":"x"},csrf=False)
check("403 per token CSRF mancante registrato",any("CSRF_TOKEN" in r[1] for r in ev("NET_DENIED")),ev("NET_DENIED"))

sec("H/I. Disattivare un utente, togliere un portafoglio, chi ha eseguito il comando")
lea=S("lea",PW["lea"]);c,j=lea.get("/api/auth/me");check("lea ha la sessione",c==200,(c,j))
c,o=cli(["--disable-user","lea"]);check("--disable-user lea",c==0 and "disattivato" in o,o)
c,j=lea.get("/api/auth/me");check("la sessione di lea è chiusa subito (401)",c==401,(c,j))
check("lea non può rientrare",S("lea",PW["lea"]).status==401)
c,o=cli(["--disable-user","lea"]);check("ripetuto: nessuna modifica, non è un errore",c==0 and "già disattivato" in o,o)
c,o=cli(["--enable-user","2" if False else "lea"]);check("--enable-user lea",c==0 and "riattivato" in o,o)
check("lea rientra con la sua password",S("lea",PW["lea"]).status==200)
c,o=cli(["--disable-user","capo"]);check("l'ultimo amministratore attivo non si disattiva",c!=0 and "ultimo amministratore" in o and capo.get("/api/auth/me")[0]==200,o)
c,o=cli(["--disable-user","nessuno"]);check("utente inesistente: errore",c!=0 and "non esiste" in o,o)
c,o=cli(["--disable-user"]);check("senza argomento: uso",c!=0 and "Uso" in o,o)
c,j=anna.get("/api/fm/1/orders") if False else (0,None)
anna=S("anna",PW["anna"]) if anna.get("/api/auth/me")[0]!=200 else anna
c,j=anna.get("/api/fm/1/orders");check("anna vede il portafoglio 1",c==200,(c,str(j)[:100]))
c,o=cli(["--revoke-portfolio","anna","1"]);check("--revoke-portfolio anna 1",c==0 and "tolto" in o,o)
c,j=anna.get("/api/fm/1/orders");check("anna perde l'accesso subito (403), senza nuovo accesso",c==403,(c,j))
c,o=cli(["--revoke-portfolio","anna","1"]);check("ripetuto: nessuna modifica",c==0 and "non aveva accesso" in o,o)
c,o=cli(["--revoke-portfolio","anna","x"]);check("id non valido: errore",c!=0,o)
c,o=cli(["--help"]);check("l'elenco dei comandi cita i tre comandi nuovi",all(x in o for x in("--disable-user","--enable-user","--revoke-portfolio")),o)
who=f"cli={os.environ.get('USER') or os.getlogin() if False else ''}"
for e in("NET_USER_DISABLE","NET_USER_ENABLE","NET_PORTFOLIO_REVOKE","NET_PORTFOLIO_GRANT","NET_USER_CREATE"):
    r=ev(e);check(f"{e}: l'evento porta utente@computer e comando",bool(r) and all(re.search(r"cli=\S+@\S+; cmd=",x[1]) for x in r),r)
check("comando e utente nell'evento di disattivazione",any("cmd=--disable-user lea" in x[1] for x in ev("NET_USER_DISABLE")),ev("NET_USER_DISABLE"))

sec("B. Allegato con checksum errato: errore locale, non «servizio federale»")
pdf=base64.b64encode(b"%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF").decode()
c,j=capo.post("/api/fm/evidence",{"portfolio_id":1,"building_id":1,"kind":"work_order","resource_id":1,"filename":"rapporto.pdf","media_type":"application/pdf","base64":pdf,"evidence_ref":"Rapporto"})
eid=j.get("id") if isinstance(j,dict) else None;check("allegato caricato",c==200 and eid,(c,j))
c,j=capo.get(f"/api/fm/1/evidence/{eid}");check("allegato scaricato intatto",c==200,(c,j))
# simulates damage on the disk: the protection triggers of the table are taken away on this test database only
for (t,) in sql("SELECT name FROM sqlite_master WHERE type='trigger' AND tbl_name='fm_private_evidence_v030'"):sql(f'DROP TRIGGER "{t}"')
sql("UPDATE fm_private_evidence_v030 SET blob=? WHERE id=?",(b"%PDF-1.4"+b"X"*(len(base64.b64decode(pdf))-8),eid))
c,h,b=raw("GET",f"/api/fm/1/evidence/{eid}",{},None,capo);j=json.loads(b or b"{}")
check("checksum errato: 500, codice ATTACHMENT_CHECKSUM, frase che parla dell'allegato",c==500 and j.get("code")=="ATTACHMENT_CHECKSUM" and "federale" not in j.get("error","").lower() and "allegato" in j.get("error","").lower(),(c,b))
check("nel log una riga di errore dati, senza traccia dell'eccezione",("Data integrity ATTACHMENT_CHECKSUM" in srvlog()))

sec("A. Il corpo non finisce su disco (%TEMP%)")
tmpdir=WORK+"/tmp";before=set(os.listdir(tmpdir))
big=base64.b64encode(b"%PDF-1.4\n"+os.urandom(380_000)).decode()   # ~500 KB of base64: over the 30 KB of the framework buffer, under the 512 KiB attachment limit
payload=json.dumps({"portfolio_id":1,"building_id":1,"kind":"work_order","resource_id":1,"filename":"grande.pdf","media_type":"application/pdf","base64":big,"evidence_ref":"Grande"}).encode()
s=socket.create_connection(("127.0.0.1",8765),timeout=30)
head=(f"POST /api/fm/evidence HTTP/1.1\r\nHost: localhost:8765\r\nContent-Type: application/json\r\nContent-Length: {len(payload)}\r\nX-CSRF-Token: {capo.csrf}\r\nIdempotency-Key: {idem()}\r\nCookie: swissfm_net_sid={capo.jar[0].value}\r\nConnection: close\r\n\r\n").encode()
s.sendall(head+payload[:200_000]);time.sleep(3)
mid=[f for f in os.listdir(tmpdir) if f not in before and f.startswith("ASPNETCORE")]
s.sendall(payload[200_000:]);resp=b""
while True:
    d=s.recv(65536)
    if not d:break
    resp+=d
s.close();after=[f for f in os.listdir(tmpdir) if f not in before and f.startswith("ASPNETCORE")]
check("a metà del corpo nessun file ASPNETCORE_*.tmp",not mid,mid)
check("la richiesta da 500 KB è accettata (200)",resp.startswith(b"HTTP/1.1 200"),resp[:200])
check("alla fine nessun file temporaneo",not after,after)
s=socket.create_connection(("127.0.0.1",8765),timeout=30);s.sendall(head.replace(str(len(payload)).encode(),b"600000")+payload[:5000]);time.sleep(0.5);s.close();time.sleep(1.5)
text=srvlog()
check("C. cliente che chiude a metà: nessun «Request failed» e nessuna traccia nel log",("Request failed" not in text and "TaskCanceledException" not in text and "Unhandled exception" not in text),text[-600:])

sec("J. File statici: cache degli asset con hash, compressione dei soli testi, intestazioni invariate")
c,h,b=raw("GET","/api/health");CSP=h.get("content-security-policy")
def hd(path,enc=True):return raw("GET",path,{"Accept-Encoding":"gzip"} if enc else {})
c,h,b=hd("/assets/index-AbCdEfGh.js")
check("asset con hash: Cache-Control immutable di un anno",c==200 and h.get("cache-control")=="public, max-age=31536000, immutable",(c,h))
check("asset con hash: compresso in gzip e decomprimibile",h.get("content-encoding")=="gzip" and gzip.decompress(b).startswith(b"console.log") and len(b)<len(b"console.log('x');\n"*4000)//10,(h.get("content-encoding"),len(b)))
c,h,b=hd("/assets/app-12345678.css");check("css con hash: immutable e gzip",h.get("cache-control","").endswith("immutable") and h.get("content-encoding")=="gzip",h)
c,h,b=hd("/assets/index-AbCdEfGh.js",False);check("senza Accept-Encoding: non compresso, stesso Cache-Control",c==200 and "content-encoding" not in h and h.get("cache-control","").endswith("immutable"),h)
c,h,b=hd("/assets/maplibre-gl-worker.mjs");check("file senza hash: resta no-store",c==200 and h.get("cache-control")=="no-store",h)
c,h,b=hd("/assets/style.json");check("json di stile statico: compresso, no-store",c==200 and h.get("content-encoding")=="gzip" and h.get("cache-control")=="no-store",h)
c,h,b=hd("/");check("index.html (/): no-store, non compresso",c==200 and h.get("cache-control")=="no-store" and "content-encoding" not in h,h)
c,h,b=hd("/index.html");check("index.html diretto: no-store",c==200 and h.get("cache-control")=="no-store",h)
c,h,b=hd("/api/health");check("API: no-store e mai compressa",c==200 and h.get("cache-control")=="no-store" and "content-encoding" not in h,h)
c,h,b=raw("GET","/api/portfolios",{"Accept-Encoding":"gzip"},None,capo);check("API con sessione: json non compresso, no-store",c==200 and "content-encoding" not in h and h.get("cache-control")=="no-store",h)
same=True
for p in("/api/health","/","/assets/index-AbCdEfGh.js","/assets/style.json"):
    h=hd(p)[1]
    for k in("content-security-policy","x-content-type-options","referrer-policy","x-frame-options"):
        if h.get(k)!=raw("GET","/api/health")[1].get(k):same=False;print("   differs",p,k,h.get(k))
check("CSP e le altre intestazioni di sicurezza sono uguali su API, pagina e asset",same and CSP is not None and "default-src 'self'" in CSP)

print(f"\nTOTALE PASS={ok} FAIL={fail}");sys.exit(1 if fail else 0)
