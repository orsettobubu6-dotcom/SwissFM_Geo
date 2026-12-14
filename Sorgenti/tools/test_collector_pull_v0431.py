# v0.4.31 - the sensor collector as a second source, end to end: the built program as a real process on 8765 and a FAKE collector
# (a small HTTP server on 127.0.0.1:18766 that implements the agreed contract with a list of readings in memory and a key).
# Covers: SwissFM started before the collector, backlog and paging (more than 1000 readings), wrong key, rows that are not readings,
# restart without duplicates, 500 / broken JSON / huge answer, a database that cannot be written during a round, a reinstalled collector.
# Usage (Linux/macOS, needs a pty and a built Release API):
#   python3 tools/test_collector_pull_v0431.py <repo root> <empty work folder>
# Ports 8765 (program) and 18766 (fake collector; another one can be chosen with SWISSFM_TEST_COLLECTOR_PORT) must be free. Exit code 1 if any check fails. Takes about ten minutes (the program asks every 60 s).
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import pty,os,sys,time,subprocess,json,http.cookiejar,shutil,sqlite3,re,datetime,http.client,threading,urllib.parse,uuid
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2]);DB=WORK+"/swissfm.sqlite";DLL=ROOT+"/src/SwissFm.Api/bin/Release/net10.0/SwissFm.Api.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK)
# The server runs from a small site folder: the real schema (symlink) and a synthetic web/dist, so that the static files can be tested without the web build.
SITE=WORK+"/site";os.makedirs(SITE+"/web/dist/assets");os.makedirs(WORK+"/tmp");os.symlink(ROOT+"/db",SITE+"/db")
open(SITE+"/web/dist/index.html","w").write("<!doctype html><title>t</title>")
open(SITE+"/web/dist/assets/index-AbCdEfGh.js","w").write("console.log('x');\n"*4000)
open(SITE+"/web/dist/assets/app-12345678.css","w").write("a{color:red}\n"*2000)
open(SITE+"/web/dist/assets/maplibre-gl-worker.mjs","w").write("export const w=1;\n"*2000)
open(SITE+"/web/dist/assets/style.json","w").write('{"version":8,"layers":[]}'+" "*5000)
CPORT=int(os.environ.get("SWISSFM_TEST_COLLECTOR_PORT","18766"));SECRET="chiave-segreta-0431-xyz"
env=dict(os.environ,SWISSFM_COLLECTOR_URL=f"http://127.0.0.1:{CPORT}",SWISSFM_COLLECTOR_KEY=SECRET,SWISSFM_GPKG=WORK+"/nessun.gpkg",SWISSFM_DB=DB,NO_PROXY="localhost,127.0.0.1",HTTPS_PROXY="http://127.0.0.1:9",https_proxy="http://127.0.0.1:9",TMPDIR=WORK+"/tmp")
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
    seq[0]+=1;return "v0431-test-key-%012d"%seq[0]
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
    def post(s,path,body,ctype="application/json",csrf=True,key=None):
        h={"Content-Type":ctype,"Idempotency-Key":key or idem()}
        if csrf and s.csrf:h["X-CSRF-Token"]=s.csrf
        c,hh,b=raw("POST",path,h,body if isinstance(body,bytes) else json.dumps(body).encode(),s)
        try:return c,json.loads(b or b"null")
        except Exception:return c,b.decode(errors="replace")
PW={"capo":"Passw0rd-lunga-capo!","anna":"Passw0rd-lunga-anna!","lea":"Passw0rd-lunga-lea!!","bruno":"Passw0rd-lunga-bruno!"}

sec("Preparazione")
c,o=cli(["--prepare"]);check("banca dati nuova",c==0,o)
c,o=cli(["--prepare"]);check("banca dati nuova",c==0,o)
c,o=cli(["--bootstrap-admin","capo"],[PW["capo"],PW["capo"]]);check("amministratore creato",c==0,o)
for u,role in(("lea","ANALYST"),):
    c,o=cli(["--add-user",u,role],[PW[u],PW[u]]);check(f"utente {u} ({role})",c==0,o)

def start_server():
    global log,server
    log=open(WORK+"/api.log","ab");server=subprocess.Popen(["dotnet",DLL],env=env,cwd=SITE,stdout=log,stderr=log,stdin=subprocess.DEVNULL)
    for _ in range(80):
        time.sleep(0.5)
        if raw("GET","/api/health")[0]==200:return True
    return False
def stop():
    try:
        server.terminate();server.wait(15)
    except Exception:
        server.kill()
import atexit;atexit.register(stop)
def srvlog():
    log.flush();return open(WORK+"/api.log",encoding="utf-8",errors="replace").read()
check("programma avviato (senza il raccoglitore)",start_server())
def login():
    global capo,lea
    capo=S("capo",PW["capo"]);lea=S("lea",PW["lea"])
T=datetime.date.today();Y=T.year
def wait(cond,seconds=40):
    end=time.time()+seconds
    while time.time()<end:
        try:
            if cond():return True
        except Exception:pass
        time.sleep(0.5)
    return False
def iso(dt):return dt.strftime("%Y-%m-%dT%H:%M:%SZ")
NOW=datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0)
def ago(minutes):return iso(NOW-datetime.timedelta(minutes=minutes))
def count(point):return sql("SELECT count(*) FROM fm_telemetry_samples_v031 WHERE point_id=?",(point,))[0][0]
def total():return sql("SELECT count(*) FROM fm_telemetry_samples_v031")[0][0]

# ---- the fake collector: the contract of the real one, nothing more ----
class Fake:
    def __init__(s):
        s.rows=[];s.next=1;s.key=SECRET;s.mode="ok";s.requests=[];s.lock=threading.Lock();s.ignore_da=True;s.t=None;s.archive_id=str(uuid.uuid4())
    def add(s,topic,value,minutes_ago,key="",quality="VALID",**extra):
        r={"id":s.next,"indirizzo":topic,"valore_chiave":key,"osservata_utc":ago(minutes_ago),"valore":value,"qualita":quality};r.update(extra)
        for k,v in list(r.items()):
            if v is None:del r[k]
        s.rows.append(r);s.next+=1
    def add_raw(s,**f):
        s.rows.append(f);s.next+=1
    def reset(s):s.rows=[];s.next=1;s.archive_id=str(uuid.uuid4())
    def page(s,dopo,limite):
        sel=[r for r in s.rows if isinstance(r.get("id"),int) and r["id"]>dopo]
        out=sel[:limite];more=len(sel)>limite
        # Exactly like the real collector: an empty page returns the requested cursor, not the maximum remaining ID.
        top=out[-1]["id"] if out else dopo
        return {"letture":out,"ultimo_id":top,"altre":more,"archivio_id":s.archive_id}
FAKE=Fake()
class H(BaseHTTPRequestHandler):
    def log_message(s,*a):pass
    def send(s,code,body,length=True):
        s.send_response(code);s.send_header("Content-Type","application/json")
        if length:s.send_header("Content-Length",str(len(body)))
        s.end_headers();s.wfile.write(body)
    def do_GET(s):
        u=urllib.parse.urlparse(s.path);q=urllib.parse.parse_qs(u.query)
        try:
            if u.path!="/api/letture":return s.send(404,b"{}")
            rec={"t":time.time(),"dopo":int(q.get("dopo",["-1"])[0]),"da":q.get("da",[None])[0],"limite":int(q.get("limite",["0"])[0]),"key":s.headers.get("X-Chiave"),"mode":FAKE.mode}
            with FAKE.lock:FAKE.requests.append(rec)
            if s.headers.get("X-Chiave")!=FAKE.key:return s.send(401,b'{"errore":"chiave"}')
            m=FAKE.mode
            if m=="500":return s.send(500,b'{"errore":"guasto"}')
            if m=="broken":return s.send(200,b'{"letture":[{"id":1,"indirizzo":"a/b","va')
            if m=="shape":return s.send(200,b'[1,2,3]')
            if m=="huge":return s.send(200,b'{"letture":[],"ultimo_id":0,"altre":false,"x":"'+b"x"*(3*1024*1024)+b'"}')
            if m=="huge_nolen":return s.send(200,b'{"letture":[],"ultimo_id":0,"altre":false,"x":"'+b"x"*(3*1024*1024)+b'"}',False)
            if rec["limite"]<1 or rec["limite"]>1000:return s.send(400,b"{}")
            s.send(200,json.dumps(FAKE.page(rec["dopo"],rec["limite"])).encode())
        except (BrokenPipeError,ConnectionResetError):pass
def start_fake():
    FAKE.srv=ThreadingHTTPServer(("127.0.0.1",CPORT),H);FAKE.srv.daemon_threads=True
    FAKE.t=threading.Thread(target=FAKE.srv.serve_forever,daemon=True);FAKE.t.start()
def stop_fake():FAKE.srv.shutdown();FAKE.srv.server_close()
def reqs(since=0.0):
    with FAKE.lock:return [r for r in FAKE.requests if r["t"]>=since]
def cx(s=None):
    c,j=(s or capo).get(f"/api/fm/{P1}/telemetry/live/building/{B1}");return j["connection"] if c==200 else {"state":"?"+str(c),"collector":{}}
WAITING_S="Il raccoglitore dei sensori non risponde: il programma riprova da solo. Le letture restano conservate nel raccoglitore."
CONNECTED_S="Collegato al raccoglitore dei sensori: le letture arrivano da sole."

login()
sec("Dati di partenza")
c,j=capo.post("/api/portfolios",{"name":"Portafoglio raccoglitore"});P1=j["id"]
sql("INSERT INTO buildings(egid,name,municipality,canton,source) VALUES(900000002,'Edificio Due Via Prova 2','Mendrisio','TI','manual')");B1=sql("SELECT id FROM buildings WHERE egid=900000002")[0][0]
c,j=capo.post("/api/membership",{"portfolio_id":P1,"building_id":B1,"valid_from":f"{Y-1}-01-01","valid_to":None,"evidence_ref":"Prova"});check("edificio nel portafoglio",c==200,(c,j))
c,j=capo.post("/api/fm/telemetry/devices",{"portfolio_id":P1,"building_id":B1,"asset_id":None,"device_code":"GW-02","protocol":"MQTT","manufacturer":"","model":"","serial_number":"","status":"ACTIVE","commissioned_on":None,"evidence_ref":"Verbale posa"});DEV=j.get("id");check("dispositivo",c==200,(c,j))
def point(code,unit,fam=13):
    c,j=capo.post("/api/fm/telemetry/points",{"portfolio_id":P1,"building_id":B1,"asset_id":None,"device_id":DEV,"channel_code":code,"label":"Canale "+code,"sensor_family":fam,"metric_code":code.lower(),"unit_code":unit,"reading_kind":"INSTANT","origin":"SENSOR","sampling_seconds":300,"privacy_class":"BUILDING","evidence_ref":"Verbale posa"})
    check("canale "+code,c==200,(c,j));return j.get("id")
def bind(pt,topic,key,gap):
    c,j=capo.post("/api/fm/telemetry/live/bindings",{"portfolio_id":P1,"point_id":pt,"topic":topic,"value_key":key,"min_interval_seconds":gap,"evidence_ref":"Verbale posa"});check("collegamento "+topic,c==200,(c,j))
CO2=point("CO2-SALA","ppm");TEMP=point("T-SALA","C");PAGE=point("P-SALA","kW",fam=1)
bind(CO2,"edificio/sala/co2","",60);bind(TEMP,"edificio/sala/clima","t",60);bind(PAGE,"edificio/sala/potenza","",1)
c,o=cli(["--grant-portfolio","lea",str(P1)]);check("analista autorizzata sul portafoglio",c==0,o)

sec("SwissFM parte PRIMA del raccoglitore")
check("stato «in attesa» con la frase giusta (solo raccoglitore configurato)",wait(lambda:cx()["state"]=="WAITING" and cx()["sentence"]==WAITING_S,40),cx())
j=cx();check("il raccoglitore risulta «in attesa», mai interrogato con successo",j["collector"]["state"]=="WAITING" and j["collector"]["last_pull_utc"] is None,j)
check("l'amministratore vede l'indirizzo del raccoglitore (senza chiave)",j["collector"]["address"]==f"http://127.0.0.1:{CPORT}" and SECRET not in json.dumps(j),j)
check("un'analista non vede indirizzo né errore",cx(lea)["collector"]["address"]=="" and cx(lea)["collector"]["last_error"]=="",cx(lea))

sec("Il raccoglitore parte: arrivano le letture arretrate (paginazione, righe malformate)")
FAKE.add("edificio/sala/co2","640",50);FAKE.add("edificio/sala/co2","700",45,quality="INVALID")
FAKE.add("edificio/sala/co2","680",48,quality="SUSPECT",motivo="ORA_INCERTA",ora_fonte="ARRIVO")  # a fact SwissFM cannot reconstruct
FAKE.add("edificio/sala/co2","700",45)                       # same instant again: a repeat
FAKE.add("edificio/sala/clima","21.5",50,key="t");FAKE.add("argomento/sconosciuto","1",50)
FAKE.add_raw(id=FAKE.next,indirizzo="edificio/sala/co2",valore_chiave="",osservata_utc=ago(44))                      # no value
FAKE.add("edificio/sala/co2","abc",44);FAKE.add("edificio/sala/co2","1,5",44)                                         # not decimals
FAKE.add_raw(id=FAKE.next,indirizzo="edificio/sala/co2",valore_chiave="",osservata_utc="boh",valore="5")             # bad date
FAKE.add("x"*201,"5",44)                                                                                              # address too long
FAKE.rows.append({"id":FAKE.next,"indirizzo":"edificio/sala/co2","valore_chiave":"","osservata_utc":iso(NOW-datetime.timedelta(days=9)),"valore":"5.0","qualita":"VALID"});FAKE.next+=1  # older than a week
for i in range(2300):FAKE.rows.append({"id":FAKE.next,"indirizzo":"edificio/sala/potenza","valore_chiave":"","osservata_utc":iso(NOW-datetime.timedelta(hours=6)+datetime.timedelta(seconds=5*i)),"valore":"%d.%d"%(i%50,i%7),"qualita":"VALID"});FAKE.next+=1
FAKE.add("edificio/sala/co2","760",40)                       # after the bad rows: must still arrive
T_START=time.time();start_fake()
check("le letture arretrate arrivano nei canali collegati (CO2 4, temperatura 1, potenza 2300)",wait(lambda:count(CO2)==4 and count(TEMP)==1 and count(PAGE)==2300,120),(count(CO2),count(TEMP),count(PAGE),srvlog()[-500:]))
j=cx();check("stato «collegato» con la frase giusta",j["state"]=="CONNECTED" and j["sentence"]==CONNECTED_S and j["collector"]["state"]=="CONNECTED" and j["collector"]["last_pull_utc"],j)
first=reqs(T_START)
check("la prima richiesta è dopo=0 con da (ultima settimana), limite 1000 e la chiave giusta",first and first[0]["dopo"]==0 and first[0]["limite"]==1000 and first[0]["key"]==SECRET and first[0]["da"] and abs((NOW-datetime.datetime.strptime(first[0]["da"],"%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=datetime.timezone.utc)).total_seconds()-7*86400)<600,first[:1])
check("più pagine di seguito, subito (dopo=0, 1000, 2000)",[r["dopo"] for r in first[:3]]==[0,1000,2000] and first[2]["t"]-first[0]["t"]<15 and first[1]["da"] is None,[(r["dopo"],round(r["t"]-first[0]["t"],1)) for r in first[:5]])
rows=sql("SELECT value_milli,quality,evidence_ref FROM fm_telemetry_samples_v031 WHERE point_id=? ORDER BY observed_at_utc",(CO2,))
check("le qualità riproducibili sono ricalcolate (INVALID ignorato), ma ORA_INCERTA resta SUSPECT con il motivo nella prova",[r[0] for r in rows]==[640000,680000,700000,760000] and [r[1] for r in rows]==["VALID","SUSPECT","VALID","VALID"] and all(r[2].startswith("Lettura automatica, collegamento n. ") for r in rows) and rows[1][2].endswith("; ORA_INCERTA") and all("ORA_INCERTA" not in r[2] for i,r in enumerate(rows) if i!=1),rows)
check("la riga più vecchia di una settimana non diventa una lettura all'ora di arrivo",sql("SELECT count(*) FROM fm_telemetry_samples_v031 WHERE point_id=? AND value_milli=5000",(CO2,))[0][0]==0)
c,j=capo.get(f"/api/fm/{P1}/telemetry/live/building/{B1}");k=j["connection"]["counters"]
check("le righe malformate (5 + 1 troppo vecchia) sono contate come illeggibili, il doppione come doppione",k["unreadable"]==6 and k["duplicate"]==1 and k["stored"]==4+1+2300,k)

sec("Chiave sbagliata, 500, JSON rotto, risposta enorme: nessuna eccezione, ripresa al ritorno")
FAKE.add("edificio/sala/co2","800",36);FAKE.add("edificio/sala/co2","810",32)
def wait_new_request(mode):
    t=time.time();return wait(lambda:any(r["mode"]==mode for r in reqs(t)),90)
nco2=count(CO2)
FAKE.key="un-altra-chiave"
check("chiave sbagliata: nessuna lettura e stato «non risponde»",wait_new_request("ok") and wait(lambda:cx()["state"]=="WAITING" and cx()["sentence"]==WAITING_S,30),cx())
check("l'amministratore vede il motivo (chiave non accettata)","401" in cx()["collector"]["last_error"] or "chiave" in cx()["collector"]["last_error"],cx())
check("l'analista non vede il motivo",cx(lea)["collector"]["last_error"]=="",cx(lea))
for mode,why in(("500","500"),("broken","leggibile"),("shape","leggibile"),("huge","grande"),("huge_nolen","grande")):
    FAKE.key=SECRET;FAKE.mode=mode
    check(f"risposta «{mode}»: il programma la rifiuta e dice che non risponde",wait_new_request(mode) and wait(lambda:cx()["state"]=="WAITING" and why in cx()["collector"]["last_error"],40),cx())
check("durante i guasti nessuna lettura nuova",count(CO2)==nco2,(count(CO2),nco2))
FAKE.mode="ok"
check("quando il raccoglitore torna, le letture arrivano e lo stato torna «collegato»",wait(lambda:count(CO2)==nco2+2 and cx()["state"]=="CONNECTED",200),(count(CO2),cx()))

sec("Riavvio di SwissFM: nessun doppione")
before=(count(CO2),count(TEMP),count(PAGE),total())
stop();T_R=time.time();check("programma riavviato",start_server());login()
check("al riavvio si richiede l'ultima settimana da capo",wait(lambda:len([r for r in reqs(T_R) if r["mode"]=="ok"])>=3,120) and reqs(T_R)[0]["dopo"]==0 and reqs(T_R)[0]["da"],reqs(T_R)[:2])
time.sleep(4)
check("nessun doppione (stesse righe di prima)",(count(CO2),count(TEMP),count(PAGE),total())==before,((count(CO2),count(TEMP),count(PAGE),total()),before))

sec("Banca dati bloccata per ~15 secondi durante un giro")
nco2=count(CO2)
for m in (28,24,20,16,12):FAKE.add("edificio/sala/co2",str(900+m),m)
lock=sqlite3.connect(DB,timeout=1,isolation_level=None);lock.execute("BEGIN EXCLUSIVE");t_lock=time.time()
check("la scrittura fallisce e il programma lo dice nel registro",wait(lambda:"could not be stored" in srvlog(),120),srvlog()[-500:])
time.sleep(max(0,15-(time.time()-t_lock)));lock.execute("ROLLBACK");lock.close()
check("dopo lo sblocco le letture arrivano tutte (il cursore non ha saltato niente)",wait(lambda:count(CO2)==nco2+5,120),(count(CO2),nco2))
check("il raccoglitore non è stato dato per «non risponde» solo perché la banca dati era bloccata",cx()["collector"]["state"]=="CONNECTED",cx())

sec("Il raccoglitore viene reinstallato: stessa pagina vuota del programma reale, nuova identità e id da 1")
nco2=count(CO2);old_cursor=FAKE.next-1;T_RE=time.time();FAKE.reset()
for m in (8,6,4):FAKE.add("edificio/sala/co2",str(950+m),m)
check("le letture nuove arrivano anche se tutti gli id sono inferiori al vecchio cursore",wait(lambda:count(CO2)==nco2+3,150),(count(CO2),nco2,srvlog()[-300:]))
rr=reqs(T_RE)
check("prima la vecchia pagina vuota (ultimo_id=cursore nel simulatore), poi dopo=0 con la finestra grazie alla nuova identità",len(rr)>=2 and rr[0]["dopo"]==old_cursor and rr[1]["dopo"]==0 and rr[1]["da"],[(r["dopo"],r["da"]) for r in rr[:4]])

sec("Un indirizzo con uno schema non ammesso è rifiutato con un messaggio chiaro")
stop();stop_fake()
env["SWISSFM_COLLECTOR_URL"]=f"ftp://127.0.0.1:{CPORT}"
check("programma avviato con uno schema ftp",start_server());login()
check("messaggio chiaro nel registro e raccoglitore spento",wait(lambda:"must be an http or https address" in srvlog(),30) and cx()["collector"]["state"]=="OFF" and cx()["state"]=="OFF",cx())

sec("Chiusura")
L=srvlog()
check("la chiave non compare mai nel registro del programma",SECRET not in L and "altra-chiave" not in L)
# The errors the program logs on purpose while the database is locked or the address is wrong are handled ones ("fail:" lines with their
# sentence): what must never appear is an unhandled exception or a 500.
check("nessuna eccezione non gestita né errore 500 nel registro",not re.search(r"Unhandled|Request failed| 500 ",L),[l for l in L.splitlines() if re.search(r"Unhandled|Request failed| 500 ",l)][:5])
check("avvisi del raccoglitore presenti e leggibili (righe saltate, non risponde, banca dati)","row(s) skipped" in L and "does not answer correctly" in L and "could not be stored" in L)
t0=time.time();server.terminate()
try:rc=server.wait(15)
except Exception:rc=None
check("arresto pulito entro 15 secondi",rc in (0,143,-15) and time.time()-t0<15,rc)
print(f"\nTOTALE PASS={ok} FAIL={fail}");sys.exit(1 if fail else 0)
