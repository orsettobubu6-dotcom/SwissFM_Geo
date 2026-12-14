# v0.4.31 - the two REAL programs together: the sensor collector (Raccoglitore) and SwissFM Geo, with a real MQTT broker (amqtt).
# The scenario the collector exists for: readings arrive while SwissFM Geo is CLOSED, and SwissFM Geo fetches them when it opens.
# Usage (needs a pty, both programs built in Release, `pip install amqtt paho-mqtt`):
#   python3 tools/test_insieme_v0431.py <repo root> <empty work folder>
# Ports 8765 (SwissFM Geo), 18766 (collector) and 18885 (broker) must be free. Exit code 1 if any check fails. Takes about ten minutes.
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
PORT=18885;CPORT=18766
env=dict(os.environ,SWISSFM_COLLECTOR_URL=f"http://127.0.0.1:{CPORT}",SWISSFM_COLLECTOR_KEY="chiave-di-prova-lunga-abbastanza-0431",SWISSFM_GPKG=WORK+"/nessun.gpkg",SWISSFM_DB=DB,NO_PROXY="localhost,127.0.0.1",HTTPS_PROXY="http://127.0.0.1:9",https_proxy="http://127.0.0.1:9",TMPDIR=WORK+"/tmp")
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
    seq[0]+=1;return "v0430-test-key-%012d"%seq[0]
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
log=open(WORK+"/api.log","ab");server=None
def start():
    global server
    server=subprocess.Popen(["dotnet",DLL],env=env,cwd=SITE,stdout=log,stderr=log,stdin=subprocess.DEVNULL)
    for _ in range(60):
        time.sleep(0.5)
        if raw("GET","/api/health")[0]==200:break
def stop():
    if server is None:return
    server.terminate()
    try:server.wait(15)
    except Exception:server.kill()
import atexit;atexit.register(stop)
start()
check("programma avviato",raw("GET","/api/health")[0]==200)
def srvlog():
    log.flush();return open(WORK+"/api.log",encoding="utf-8",errors="replace").read()
capo=S("capo",PW["capo"]);check("accesso amministratore",capo.status==200)
T=datetime.date.today();D=lambda n:(T+datetime.timedelta(days=n)).isoformat();Y=T.year


# ---- v0.4.31: the two real programs together ----
import asyncio,threading
from amqtt.broker import Broker
import paho.mqtt.client as mqtt
class BrokerT:
    def __init__(s,port):s.port=port;s.down=True
    def start(s):
        s.ready=threading.Event();s.t=threading.Thread(target=s._run,daemon=True);s.t.start();assert s.ready.wait(15);s.down=False
    def _run(s):
        s.loop=asyncio.new_event_loop();asyncio.set_event_loop(s.loop)
        s.b=Broker({"listeners":{"default":{"type":"tcp","bind":f"127.0.0.1:{s.port}"}},"plugins":{"amqtt.plugins.authentication.AnonymousAuthPlugin":{"allow_anonymous":True}}},loop=s.loop)
        s.loop.run_until_complete(s.b.start());s.ready.set();s.loop.run_forever()
    def stop(s):
        if s.down:return
        s.down=True;asyncio.run_coroutine_threadsafe(s.b.shutdown(),s.loop).result(15);s.loop.call_soon_threadsafe(s.loop.stop);s.t.join(10)
def publish(msgs):
    p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",PORT);p.loop_start()
    for topic,payload in msgs:p.publish(topic,payload,qos=1).wait_for_publish(5)
    p.loop_stop();p.disconnect()
def wait(cond,seconds=40):
    end=time.time()+seconds
    while time.time()<end:
        if cond():return True
        time.sleep(0.4)
    return False
def iso(dt):return dt.strftime("%Y-%m-%dT%H:%M:%SZ")
NOW=datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0)
def msg(v,minutes_ago,key="value"):return json.dumps({key:v,"ts":iso(NOW-datetime.timedelta(minutes=minutes_ago))})
def count(point):return sql("SELECT count(*) FROM fm_telemetry_samples_v031 WHERE point_id=?",(point,))[0][0]
def conn():
    c,j=capo.get(f"/api/fm/{P1}/telemetry/live/building/{B1}");return j["connection"] if c==200 else {"state":"?"+str(c)}
KEY="chiave-di-prova-lunga-abbastanza-0431"
RDLL=ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll";RW=WORK+"/raccoglitore";os.makedirs(RW+"/data")
json.dump({"punto_di_raccolta":{"indirizzo":"127.0.0.1","porta":PORT,"utente":"","password":"","tls":False,"nome_cliente":"raccoglitore-prova"},
 "ascolto":{"indirizzo":"localhost","porta":CPORT,"chiave":KEY},
 "sensori":[{"codice":"CO2-SALA","nome":"CO2 sala","indirizzo":"edificio/sala/co2","valore":"","unita":"ppm","tipo":"INSTANT","intervallo_minimo_secondi":60},
            {"codice":"T-SALA","nome":"Temperatura sala","indirizzo":"edificio/sala/clima","valore":"t","unita":"C","tipo":"INSTANT","intervallo_minimo_secondi":60}],
 "stime_occupanti":[]},open(RW+"/data/sensori.json","w"))
rlog=open(WORK+"/raccoglitore.log","ab");racc=None
def racc_start():
    global racc
    racc=subprocess.Popen(["dotnet",RDLL],env=dict(os.environ,RACCOGLITORE_CONFIG=RW+"/data/sensori.json",RACCOGLITORE_DB=RW+"/data/sensori.sqlite"),cwd=RW,stdout=rlog,stderr=rlog,stdin=subprocess.DEVNULL)
def racc_stop():
    if racc is None:return
    racc.terminate()
    try:racc.wait(15)
    except Exception:racc.kill()
atexit.register(racc_stop)
def racc_get(path,key=KEY):
    c=http.client.HTTPConnection("127.0.0.1",CPORT,timeout=20)
    try:
        c.request("GET",path,headers={"X-Chiave":key} if key else {});r=c.getresponse();b=r.read();return r.status,(json.loads(b) if r.status==200 else b)
    except Exception as e:return 0,repr(e)
    finally:c.close()
def racc_count():
    c,j=racc_get("/api/letture?dopo=0&limite=1000");return len(j["letture"]) if c==200 else -1

sec("Dati di partenza in SwissFM Geo")
c,j=capo.post("/api/portfolios",{"name":"Portafoglio sensori"});P1=j["id"]
sql("INSERT INTO buildings(egid,name,municipality,canton,source) VALUES(900000001,'Edificio Uno Via Prova 1','Mendrisio','TI','manual')");B1=sql("SELECT id FROM buildings WHERE egid=900000001")[0][0]
c,j=capo.post("/api/membership",{"portfolio_id":P1,"building_id":B1,"valid_from":f"{Y-1}-01-01","valid_to":None,"evidence_ref":"Prova"});check("edificio nel portafoglio",c==200,(c,j))
c,j=capo.post("/api/fm/telemetry/devices",{"portfolio_id":P1,"building_id":B1,"asset_id":None,"device_code":"GW-01","protocol":"MQTT","manufacturer":"","model":"","serial_number":"","status":"ACTIVE","commissioned_on":None,"evidence_ref":"Verbale posa"});DEV=j.get("id")
def point(code,unit):
    c,j=capo.post("/api/fm/telemetry/points",{"portfolio_id":P1,"building_id":B1,"asset_id":None,"device_id":DEV,"channel_code":code,"label":"Canale "+code,"sensor_family":13,"metric_code":code.lower(),"unit_code":unit,"reading_kind":"INSTANT","origin":"SENSOR","sampling_seconds":300,"privacy_class":"BUILDING","evidence_ref":"Verbale posa"})
    check("canale "+code,c==200,(c,j));return j.get("id")
CO2=point("CO2-SALA","ppm");TEMP=point("T-SALA","C")
for p,topic,key in((CO2,"edificio/sala/co2",""),(TEMP,"edificio/sala/clima","t")):
    c,j=capo.post("/api/fm/telemetry/live/bindings",{"portfolio_id":P1,"point_id":p,"topic":topic,"value_key":key,"min_interval_seconds":60,"evidence_ref":"Verbale posa"});check("collegamento "+topic,c==200,(c,j))
check("SwissFM Geo aspetta il raccoglitore, che non e' ancora acceso",conn()["state"]=="WAITING" and "raccoglitore" in conn()["sentence"],conn())

sec("Il raccoglitore lavora da solo: SwissFM Geo e' CHIUSO")
stop();server=None
broker=BrokerT(PORT);broker.start();atexit.register(broker.stop);racc_start()
check("il raccoglitore si collega al punto di raccolta",wait(lambda:racc_get("/api/stato")[0]==200 and racc_get("/api/stato")[1]["collegamento"]["stato"]=="CONNECTED",60),racc_get("/api/stato"))
time.sleep(1.5)
publish([("edificio/sala/co2","680")])  # senza ora del sensore, subito dopo il collegamento: ORA_INCERTA reale
publish([("edificio/sala/co2",msg(640,50)),("edificio/sala/co2",msg(700,45)),("edificio/sala/clima",msg(21.5,50,"t")),("edificio/sala/co2",msg(760,40)),("edificio/sala/clima",msg(999,40,"t"))])
check("il raccoglitore ha conservato le 6 letture (una rifiutata e una con ora incerta, ma scritte)",wait(lambda:racc_count()==6),racc_count())
c,j=racc_get("/api/letture?dopo=0&limite=1000");old_archive_id=j.get("archivio_id") if c==200 else None
check("il raccoglitore reale espone identità, motivo e origine dell'ora",isinstance(old_archive_id,str) and any(r.get("valore")=="680" and r.get("qualita")=="SUSPECT" and r.get("motivo")=="ORA_INCERTA" and r.get("ora_fonte")=="ARRIVO" for r in j.get("letture",[])),j)
check("senza chiave il raccoglitore non risponde alle letture (401)",racc_get("/api/letture?dopo=0",key="")[0]==401)
check("SwissFM Geo era chiuso: nei suoi canali non c'e' nulla",count(CO2)==0 and count(TEMP)==0,(count(CO2),count(TEMP)))

sec("SwissFM Geo si apre e recupera cio' che e' arrivato nel frattempo")
start();capo=S("capo",PW["capo"])
check("le letture arretrate arrivano nei canali giusti (4 CO2, 2 temperatura)",wait(lambda:count(CO2)==4 and count(TEMP)==2,90),(count(CO2),count(TEMP),conn()))
check("lo stato dice che il raccoglitore e' collegato",conn()["state"]=="CONNECTED" and "raccoglitore" in conn()["sentence"],conn())
rows=sql("SELECT observed_at_utc,value_milli,quality FROM fm_telemetry_samples_v031 WHERE point_id=? AND value_milli<>680000 ORDER BY observed_at_utc",(CO2,))
check("con l'ora del sensore e il valore esatto",rows==[(iso(NOW-datetime.timedelta(minutes=m)),v*1000,"VALID") for m,v in((50,640),(45,700),(40,760))],rows)
ora=sql("SELECT quality,evidence_ref FROM fm_telemetry_samples_v031 WHERE point_id=? AND value_milli=680000",(CO2,))
check("ORA_INCERTA sopravvive nel programma reale come SUSPECT e nella prova",len(ora)==1 and ora[0][0]=="SUSPECT" and ora[0][1].endswith("; ORA_INCERTA"),ora)
q=sql("SELECT value_milli,quality FROM fm_telemetry_samples_v031 WHERE point_id=? ORDER BY observed_at_utc",(TEMP,))
check("la qualita' la decide SwissFM Geo: 999 gradi e' «rifiutata»",q==[(21500,"VALID"),(999000,"REJECTED")],q)

sec("A programmi accesi le letture nuove arrivano entro un minuto circa")
publish([("edificio/sala/co2",msg(820,30))])
check("lettura nuova nel canale",wait(lambda:count(CO2)==5,100),count(CO2))

sec("SwissFM Geo si chiude e si riapre: nessun doppione, solo le letture nuove")
stop();server=None
publish([("edificio/sala/co2",msg(880,20)),("edificio/sala/co2",msg(900,10))]);time.sleep(3)
start();capo=S("capo",PW["capo"])
check("le due letture arrivate a programma chiuso vengono recuperate",wait(lambda:count(CO2)==7,90),count(CO2))
time.sleep(5);check("e niente e' stato scritto due volte",count(CO2)==7 and count(TEMP)==2,(count(CO2),count(TEMP)))

sec("Il raccoglitore si ferma e riparte")
racc_stop();check("SwissFM Geo dice che il raccoglitore non risponde",wait(lambda:conn()["state"]=="WAITING",150),conn())
racc_start();time.sleep(6);publish([("edificio/sala/co2",msg(940,5))])
check("alla ripartenza le letture riprendono, senza perdere quelle conservate",wait(lambda:count(CO2)==8 and conn()["state"]=="CONNECTED",400),(count(CO2),conn()))

sec("Reinstallazione reale del raccoglitore: nuovo archivio, ID da 1")
nco2=count(CO2);racc_stop();racc=None
for suffix in ("","-wal","-shm"):
    try:os.remove(RW+"/data/sensori.sqlite"+suffix)
    except FileNotFoundError:pass
racc_start()
check("il nuovo archivio ha un'identità diversa e riparte senza letture",wait(lambda:racc_get("/api/stato")[0]==200 and racc_get("/api/stato")[1]["collegamento"]["stato"]=="CONNECTED",60) and racc_count()==0 and racc_get("/api/letture?dopo=0")[1].get("archivio_id")!=old_archive_id,racc_get("/api/letture?dopo=0"))
for m,v in((3,970),(2,980),(1,990)):publish([("edificio/sala/co2",msg(v,m))])
check("SwissFM azzera il cursore al cambio di identità e importa i nuovi ID 1, 2, 3",wait(lambda:count(CO2)==nco2+3,150),(count(CO2),nco2,conn(),srvlog()[-500:]))
check("i valori importati dopo la reinstallazione sono esatti",sql("SELECT value_milli FROM fm_telemetry_samples_v031 WHERE point_id=? AND value_milli IN(970000,980000,990000) ORDER BY value_milli",(CO2,))==[(970000,),(980000,),(990000,)])

sec("Chiusura")
check("nessun errore 500 ne' eccezione non gestita nel registro di SwissFM Geo",not re.search(r"Unhandled|Request failed| 500 ",srvlog()),srvlog()[-600:])
rl=open(WORK+"/raccoglitore.log",encoding="utf-8",errors="replace").read()
check("nessuna eccezione non gestita nel registro del raccoglitore",not re.search(r"Unhandled|fail:",rl),rl[-600:])
check("la chiave non compare in nessun registro",KEY not in srvlog() and KEY not in rl)
print(f"\nTOTALE PASS={ok} FAIL={fail}");sys.exit(1 if fail else 0)
