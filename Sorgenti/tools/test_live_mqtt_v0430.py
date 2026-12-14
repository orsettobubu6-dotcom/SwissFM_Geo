# v0.4.30 - live telemetry end to end: the built program as a real process, a real MQTT broker (amqtt, in this process), real messages.
# Covers what the contract checks cannot: the network client (connection after the program, broker restart, new and retired links
# without a restart), a database that cannot be written (the reading is sent again, not lost), and the occupancy estimates.
# Usage (Linux/macOS, needs a pty, a built Release API, `pip install amqtt paho-mqtt`):
#   python3 tools/test_live_mqtt_v0430.py <repo root> <empty work folder>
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
PORT=18883
env=dict(os.environ,SWISSFM_MQTT_HOST="127.0.0.1",SWISSFM_MQTT_PORT=str(PORT),SWISSFM_MQTT_CLIENT_ID="swissfm-test",SWISSFM_GPKG=WORK+"/nessun.gpkg",SWISSFM_DB=DB,NO_PROXY="localhost,127.0.0.1",HTTPS_PROXY="http://127.0.0.1:9",https_proxy="http://127.0.0.1:9",TMPDIR=WORK+"/tmp")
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
T=datetime.date.today();D=lambda n:(T+datetime.timedelta(days=n)).isoformat();Y=T.year

# ---- v0.4.30: a real MQTT broker in this process (amqtt), the program as a real process ----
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
def conn(s=None):
    c,j=(s or capo).get(f"/api/fm/{P1}/telemetry/live/building/{B1}");return j["connection"] if c==200 else {"state":"?"+str(c)}

sec("Dati di partenza")
c,j=capo.post("/api/portfolios",{"name":"Portafoglio sensori"});P1=j["id"]
sql("INSERT INTO buildings(egid,name,municipality,canton,source) VALUES(900000001,'Edificio Uno Via Prova 1','Mendrisio','TI','manual')");B1=sql("SELECT id FROM buildings WHERE egid=900000001")[0][0]
c,j=capo.post("/api/membership",{"portfolio_id":P1,"building_id":B1,"valid_from":f"{Y-1}-01-01","valid_to":None,"evidence_ref":"Prova"});check("edificio nel portafoglio",c==200,(c,j))
c,j=capo.post("/api/fm/telemetry/devices",{"portfolio_id":P1,"building_id":B1,"asset_id":None,"device_code":"GW-01","protocol":"MQTT","manufacturer":"","model":"","serial_number":"","status":"ACTIVE","commissioned_on":None,"evidence_ref":"Verbale posa"});DEV=j.get("id");check("dispositivo MQTT",c==200,(c,j))
def point(code,unit,kind="INSTANT",fam=13):
    c,j=capo.post("/api/fm/telemetry/points",{"portfolio_id":P1,"building_id":B1,"asset_id":None,"device_id":DEV,"channel_code":code,"label":"Canale "+code,"sensor_family":fam,"metric_code":code.lower(),"unit_code":unit,"reading_kind":kind,"origin":"SENSOR","sampling_seconds":300,"privacy_class":"BUILDING","evidence_ref":"Verbale posa"})
    check("canale "+code,c==200,(c,j));return j.get("id")
CO2=point("CO2-SALA","ppm");TEMP=point("T-SALA","C")
c,o=cli(["--grant-portfolio","lea",str(P1)]);check("analista autorizzata sul portafoglio",c==0,o);lea=S("lea",PW["lea"])

sec("Collegamenti e stato, prima che il punto di raccolta esista")
check("il collegamento è configurato ma in attesa (il programma è partito senza punto di raccolta)",conn()["state"]=="WAITING",conn())
c,j=capo.post("/api/fm/telemetry/live/bindings",{"portfolio_id":P1,"point_id":CO2,"topic":"edificio/sala/co2","value_key":"","min_interval_seconds":60,"evidence_ref":"Verbale posa"});BIND=j.get("id");check("collegamento CO2",c==200,(c,j))
c,j=capo.post("/api/fm/telemetry/live/bindings",{"portfolio_id":P1,"point_id":TEMP,"topic":"edificio/sala/clima","value_key":"t","min_interval_seconds":60,"evidence_ref":"Verbale posa"});check("collegamento temperatura (valore «t» di un messaggio JSON)",c==200,(c,j))
c,j=capo.post("/api/fm/telemetry/live/bindings",{"portfolio_id":P1,"point_id":CO2,"topic":"edificio/+/co2","value_key":"","evidence_ref":"x"});check("argomento con il segno +: 400 con una frase",c==400 and "senza spazi" in json.dumps(j,ensure_ascii=False),(c,j))
c,j=capo.post("/api/fm/telemetry/live/bindings",{"portfolio_id":P1,"point_id":CO2,"topic":"altro/co2","value_key":"","evidence_ref":"x"});check("canale già collegato: 409 con codice stabile",c==409 and j.get("code")=="LIVE_ALREADY_BOUND",(c,j))
c,j=lea.post("/api/fm/telemetry/live/bindings",{"portfolio_id":P1,"point_id":TEMP,"topic":"x/y","value_key":"","evidence_ref":"x"});check("l'analista non collega: 403",c==403,(c,j))
check("senza sessione: 401",raw("GET",f"/api/fm/{P1}/telemetry/live/building/{B1}")[0]==401)

sec("Il punto di raccolta parte dopo il programma: il programma si collega da solo")
broker=BrokerT(PORT);broker.start();atexit.register(broker.stop)
check("collegato entro mezzo minuto",wait(lambda:conn()["state"]=="CONNECTED",45),conn())
time.sleep(1.5)
publish([("edificio/sala/co2",msg(640,50)),("edificio/sala/co2",msg(700,45)),("edificio/sala/clima",msg(21.5,50,"t")),("edificio/sala/co2","non un numero"),("edificio/sala/co2",msg(700,45)),("argomento/sconosciuto","1")])
check("letture arrivate nei canali (2 CO2, 1 temperatura)",wait(lambda:count(CO2)==2 and count(TEMP)==1),(count(CO2),count(TEMP)))
k=conn()["counters"];check("il doppione e il messaggio illeggibile sono contati, non scritti",k["duplicate"]==1 and k["unreadable"]==1 and k["stored"]==3,k)
c,j=capo.get(f"/api/fm/{P1}/telemetry/series?point_id={CO2}&from={iso(NOW-datetime.timedelta(hours=2))}&to={iso(NOW)}&limit=500");check("la serie del canale mostra le letture automatiche",c==200 and [x["value_milli"] for x in j["samples"]]==[640000,700000] and j["samples"][0]["evidence_ref"].startswith("Lettura automatica"),(c,j))

sec("La banca dati non si lascia scrivere: la lettura non va persa")
lock=sqlite3.connect(DB,timeout=1,isolation_level=None);lock.execute("BEGIN EXCLUSIVE")
publish([("edificio/sala/co2",msg(760,40))])
check("la scrittura fallisce e il programma lo dice (registro e pagina)",wait(lambda:"could not be stored" in srvlog() and conn()["counters"]["waiting"]==1,60),(conn(),srvlog()[-400:]))
lock.execute("ROLLBACK");lock.close()
check("appena la banca dati torna, la lettura tenuta in memoria viene scritta",wait(lambda:count(CO2)==3 and conn()["counters"]["waiting"]==0,60),(count(CO2),conn()))

sec("Il punto di raccolta si riavvia")
broker.stop();check("il programma se ne accorge",wait(lambda:conn()["state"]=="WAITING",60),conn())
broker=BrokerT(PORT);broker.start();atexit.register(broker.stop)
check("e si ricollega da solo",wait(lambda:conn()["state"]=="CONNECTED",90),conn())
time.sleep(1.5);publish([("edificio/sala/co2",msg(820,30))])
check("le letture riprendono (la sottoscrizione è stata rifatta)",wait(lambda:count(CO2)==4),count(CO2))

sec("Un messaggio trattenuto dal punto di raccolta senza l'ora del sensore non diventa una lettura nuova")
def publish_retained(topic,payload):
    p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",PORT);p.loop_start();p.publish(topic,payload,qos=1,retain=True).wait_for_publish(5);p.loop_stop();p.disconnect()
n_temp=count(TEMP);publish_retained("edificio/sala/clima",json.dumps({"t":19.5}));time.sleep(3)
check("la prima consegna (diretta, non marcata come trattenuta) e' una lettura",count(TEMP)==n_temp+1,(n_temp,count(TEMP)))
sec("Un collegamento nuovo e uno tolto valgono senza riavviare il programma")
HUM=point("UR-SALA","pct",fam=18)
c,j=capo.post("/api/fm/telemetry/live/bindings",{"portfolio_id":P1,"point_id":HUM,"topic":"edificio/sala/ur","value_key":"","min_interval_seconds":60,"evidence_ref":"Verbale posa"});check("collegamento umidità",c==200,(c,j))
def try_hum():
    publish([("edificio/sala/ur",msg(45,20-try_hum.n))]);try_hum.n+=2;time.sleep(1);return count(HUM)>=1
try_hum.n=0
check("il nuovo argomento viene ascoltato entro mezzo minuto",wait(try_hum,45),count(HUM))
c,j=capo.post(f"/api/fm/telemetry/live/bindings/{BIND}/retire",{"portfolio_id":P1,"evidence_ref":"Sensore tolto"});check("collegamento CO2 tolto",c==200,(c,j))
time.sleep(20);publish([("edificio/sala/co2",msg(900,5))]);time.sleep(4)
check("dopo averlo tolto non arriva più nulla su quel canale",count(CO2)==4,count(CO2))

sec("Stima degli occupanti")
c,j=capo.post("/api/fm/telemetry/occupancy-models",{"portfolio_id":P1,"co2_point_id":TEMP,"volume_m3":"120","air_changes_per_hour":"1.5","evidence_ref":"Piano"});check("su un canale che non è di CO2: 409",c==409 and j.get("code")=="OCC_NOT_CO2",(c,j))
c,j=capo.post("/api/fm/telemetry/occupancy-models",{"portfolio_id":P1,"co2_point_id":CO2,"volume_m3":"120","air_changes_per_hour":"1.5","evidence_ref":"Piano del locale"});OCC=j.get("target_point_id");check("stima creata, con l'avviso che è una stima",c==200 and "stima" in j.get("warning",""),(c,j))
check("le stime compaiono da sole entro un minuto e mezzo",wait(lambda:count(OCC)>=1,100),count(OCC))
c,j=capo.get(f"/api/fm/{P1}/telemetry/occupancy/building/{B1}");check("la pagina elenca la stima per chi può vederla",c==200 and len(j["models"])==1 and j["models"][0]["latest_milli"] is not None,(c,j))
c,j=lea.get(f"/api/fm/{P1}/telemetry/occupancy/building/{B1}");check("l'analista non vede la stima (canale riservato)",c==200 and j["models"]==[] and j["restricted"] is True,(c,j))

sec("Chiusura")
check("nessun errore 500 né eccezione non gestita nel registro del programma",not re.search(r"Unhandled|Request failed| 500 ",srvlog()),srvlog()[-800:])
print(f"\nTOTALE PASS={ok} FAIL={fail}");sys.exit(1 if fail else 0)
