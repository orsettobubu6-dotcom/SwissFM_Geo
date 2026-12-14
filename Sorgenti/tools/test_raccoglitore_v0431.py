# v0.4.31 - the sensor collector (Raccoglitore dei sensori) end to end: the built program as a real process (`dotnet <dll>`), a real MQTT
# broker (amqtt, in this process, port 18885), real messages, the HTTP interface on port 18766.
# Usage (needs a built Release collector, `pip install amqtt paho-mqtt`):
#   python3 tools/test_raccoglitore_v0431.py <repo root> <empty work folder>
# Ports 18885 and 18766 must be free. Exit code 1 if any check fails. Takes about six minutes (broker restart and estimates are real).
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os,sys,time,subprocess,json,shutil,sqlite3,re,datetime,http.client,signal,math,glob,csv
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2])
DLL=ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK+"/data")
CFG=WORK+"/data/sensori.json";DB=WORK+"/data/sensori.sqlite";LOG=WORK+"/raccoglitore.log"
MQTT_PORT=18885;HTTP_PORT=18766
PASSWORD="S3gretissima-Pwd-9z";KEY="chiave-di-prova-0123456789abcdef"
env=dict(os.environ,RACCOGLITORE_CONFIG=CFG,RACCOGLITORE_DB=DB,RACCOGLITORE_PORTA=str(HTTP_PORT),NO_PROXY="*",DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_NOLOGO="1")
ok=fail=0
def sec(t):print("\n== "+t)
def check(name,cond,detail=""):
    global ok,fail
    if cond:ok+=1
    else:fail+=1
    print(("  PASS " if cond else "  FAIL ")+name+((" | "+str(detail)[:700]) if (detail!="" and not cond) else ""))
S_CO2={"codice":"CO2-SALA","nome":"CO₂ sala riunioni","indirizzo":"edificio/sala/co2","valore":"","unita":"ppm","tipo":"INSTANT","intervallo_minimo_secondi":60}
S_T={"codice":"T-SALA","nome":"Temperatura sala","indirizzo":"edificio/sala/clima","valore":"t","unita":"C","tipo":"INSTANT","intervallo_minimo_secondi":60}
S_E={"codice":"ENERGIA","nome":"Energia","indirizzo":"edificio/energia","valore":"dati.kwh","unita":"kWh","tipo":"CUMULATIVE","intervallo_minimo_secondi":60}
S_P={"codice":"PORTA","nome":"Porta","indirizzo":"edificio/porta","valore":"","unita":"bool","tipo":"STATE","intervallo_minimo_secondi":1}
S_A={"codice":"CO2-AULA","nome":"CO₂ aula","indirizzo":"edificio/aula/co2","valore":"","unita":"ppm","tipo":"INSTANT","intervallo_minimo_secondi":60}
S_R={"codice":"TRATT","nome":"Trattenuto","indirizzo":"edificio/trattenuto","valore":"","unita":"W","tipo":"INSTANT","intervallo_minimo_secondi":60}
def conf(sensori,key="",listen="localhost",stime=None):
    c={"punto_di_raccolta":{"indirizzo":"127.0.0.1","porta":MQTT_PORT,"utente":"prova","password":PASSWORD,"tls":False,"nome_cliente":"raccoglitore-prova"},
            "ascolto":{"indirizzo":listen,"porta":HTTP_PORT,"chiave":key},"sensori":sensori,
            "stime_occupanti":stime if stime is not None else [{"codice_co2":"CO2-AULA","volume_m3":120,"ricambi_ora":1.5}]}
    # v0.4.34 (design 15.4): listening on the network needs the explicit consent to clear text; the checks of this file are about the other rules, so they give it.
    if listen not in ("localhost","127.0.0.1","::1"):c["consenti_ascolto_in_chiaro"]=True
    return c
def write_conf(c):open(CFG,"w",encoding="utf-8").write(json.dumps(c,ensure_ascii=False,indent=1))
def run(args):
    r=subprocess.run(["dotnet",DLL]+args,env=env,cwd=WORK,capture_output=True,text=True,timeout=60);return r.returncode,(r.stdout+r.stderr)
logf=open(LOG,"ab");prog=None
def start():
    global prog
    prog=subprocess.Popen(["dotnet",DLL],env=env,cwd=WORK,stdout=logf,stderr=logf,stdin=subprocess.DEVNULL);return prog
def stop():
    global prog
    if prog is None or prog.poll() is not None:
        rc=None if prog is None else prog.returncode;prog=None;return rc
    prog.send_signal(signal.SIGTERM)
    try:rc=prog.wait(30)
    except Exception:prog.kill();rc="killed"
    prog=None;return rc
import atexit;atexit.register(lambda:stop())
def raw(path,headers=None,host=None,method="GET"):
    c=http.client.HTTPConnection("127.0.0.1",HTTP_PORT,timeout=30);h=dict(headers or {})
    if host:h["Host"]=host
    try:
        c.request(method,path,headers=h);r=c.getresponse();b=r.read();return r.status,{k.lower():v for k,v in r.getheaders()},b
    except Exception as e:return 0,{},repr(e).encode()
    finally:c.close()
def api(path,headers=None,host=None):
    c,h,b=raw(path,headers,host)
    try:return c,json.loads(b)
    except Exception:return c,b.decode(errors="replace")
def wait(cond,seconds=40):
    end=time.time()+seconds
    while time.time()<end:
        try:
            if cond():return True
        except Exception:pass
        time.sleep(0.4)
    return False
def up():return raw("/api/stato")[0] in (200,401)
def state():
    c,j=api("/api/stato");return j["collegamento"]["stato"] if c==200 else "?"
def counters():
    c,j=api("/api/stato");return j["contatori"] if c==200 else {}
def sql(q,a=()):
    c=sqlite3.connect(DB,timeout=20)
    try:
        r=c.execute(q,a).fetchall();c.commit();return r
    finally:c.close()
def n(code):return sql("SELECT count(*) FROM letture WHERE codice=?",(code,))[0][0]
def srvlog():logf.flush();return open(LOG,encoding="utf-8",errors="replace").read()
def iso(dt):return dt.strftime("%Y-%m-%dT%H:%M:%SZ")
NOW=datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0)
def ts(minutes_ago,seconds=0):return iso(NOW-datetime.timedelta(minutes=minutes_ago)+datetime.timedelta(seconds=seconds))
def jmsg(v,minutes_ago,key="value",seconds=0):return json.dumps({key:v,"ts":ts(minutes_ago,seconds)})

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
        s.down=True
        try:asyncio.run_coroutine_threadsafe(s.b.shutdown(),s.loop).result(15)
        except Exception:pass
        s.loop.call_soon_threadsafe(s.loop.stop);s.t.join(10)
def publish(msgs,retain=False):
    p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",MQTT_PORT);p.loop_start()
    for topic,payload in msgs:p.publish(topic,payload,qos=1,retain=retain).wait_for_publish(5)
    p.loop_stop();p.disconnect()

# ------------------------------------------------------------------------------------------------
sec("Configurazione: file non valido rifiutato con una frase, --controlla, --esempio")
bad=conf([dict(S_CO2)]);bad["punto_di_raccolta"]["utente"]="";write_conf(bad)
rc,o=run(["--controlla"]);check("password senza utente: uscita 2, entrambi i campi nominati, segreto non stampato",rc==2 and "punto_di_raccolta.utente" in o and "punto_di_raccolta.password" in o and PASSWORD not in o,(rc,o))
bad=conf([dict(S_CO2)]);del bad["sensori"][0]["unita"];write_conf(bad)
rc,o=run(["--controlla"]);check("campo mancante: uscita 2 e frase che nomina il campo",rc==2 and "sensori[1].unita" in o and "manca" in o,(rc,o))
check("--controlla non stampa «Configurazione valida» se il file non lo è","Configurazione valida" not in o,o)
write_conf(conf([S_CO2,dict(S_T,codice="CO2-SALA")]));rc,o=run(["--controlla"]);check("codice doppio: uscita 2 e frase",rc==2 and "già usato" in o,(rc,o))
write_conf(conf([S_CO2],listen="0.0.0.0",stime=[]));rc,o=run(["--controlla"]);check("ascolto in rete senza chiave: uscita 2 e frase con «almeno 24»",rc==2 and "almeno 24" in o and "ascolto.chiave" in o,(rc,o))
write_conf(conf([S_CO2],listen="0.0.0.0",key="corta",stime=[]));rc,o=run(["--controlla"]);check("ascolto in rete con chiave corta: rifiutato, e la chiave non è scritta nella frase",rc==2 and "corta" not in o and "ora ne ha 5" in o,(rc,o))
write_conf(conf([S_CO2],listen="0.0.0.0",key=KEY,stime=[]));rc,o=run(["--controlla"]);check("ascolto in rete con chiave di 24 caratteri o più: valido",rc==0 and "Configurazione valida: 1 sensore" in o,(rc,o))
write_conf(conf([dict(S_CO2,unita="xyz",tipo="AAA",indirizzo="a/+/b")],stime=[]));rc,o=run(["--controlla"]);check("unità, tipo e indirizzo sbagliati: tre frasi",rc==2 and "unita" in o and "tipo" in o and "indirizzo" in o,o)
write_conf(conf([S_CO2,S_T,S_E,S_P,S_A],stime=[{"codice_co2":"T-SALA","volume_m3":10,"ricambi_ora":1}]));rc,o=run(["--controlla"]);check("stima su un sensore che non è CO₂: rifiutata",rc==2 and "CO₂" in o,o)
open(CFG,"w").write("{ non json");rc,o=run(["--controlla"]);check("JSON rotto: frase con la riga",rc==2 and "riga" in o,(rc,o))
os.remove(CFG);rc,o=run(["--controlla"]);check("file mancante: frase che indica --esempio",rc==2 and "--esempio" in o,(rc,o))
rc,o=run(["--esempio"]);check("--esempio scrive il file",rc==0 and os.path.exists(CFG),(rc,o))
rc,o=run(["--controlla"]);check("il file d'esempio è valido: «Configurazione valida: 1 sensore»",rc==0 and "Configurazione valida: 1 sensore" in o,(rc,o))
before=open(CFG,encoding="utf-8").read();rc,o=run(["--esempio"]);check("--esempio non sovrascrive",rc==0 and open(CFG,encoding="utf-8").read()==before,o)
rc,o=run(["--non-esiste"]);check("opzione sconosciuta: uscita 2",rc==2,(rc,o))
write_conf(conf([S_CO2,S_T,S_E,S_P,S_A]));rc,o=run(["--controlla"]);check("configurazione di prova valida: 5 sensori",rc==0 and "Configurazione valida: 5 sensori" in o,(rc,o))
# v0.4.35: a MISSING file is no longer an error at start (the program starts «da configurare»); the proof now uses a file that exists but is not valid
open(WORK+"/rotto.json","w").write("{ non e' un json valido");p=subprocess.run(["dotnet",DLL],env=dict(env,RACCOGLITORE_CONFIG=WORK+"/rotto.json"),cwd=WORK,capture_output=True,text=True,timeout=60);check("l'avvio con configurazione non valida esce con 2 senza avviare nulla",p.returncode==2,p.stderr)
write_conf(conf([S_CO2],listen="0.0.0.0",stime=[]))
p=subprocess.run(["dotnet",DLL],env=env,cwd=WORK,capture_output=True,text=True,timeout=60);check("l'avvio in rete senza chiave: rifiutato, uscita 2",p.returncode==2 and "chiave" in p.stderr,(p.returncode,p.stderr))
write_conf(conf([S_CO2,S_T,S_E,S_P,S_A]))

# ------------------------------------------------------------------------------------------------
sec("Avvio senza punto di raccolta, poi il punto di raccolta parte")
start()
check("il programma risponde su HTTP",wait(up,30))
c,j=api("/api/stato")
check("stato WAITING con una frase in italiano",c==200 and j["collegamento"]["stato"]=="WAITING" and "non risponde" in j["collegamento"]["frase"],(c,j))
check("l'elenco dei sensori è quello del file e senza letture",c==200 and [s["codice"] for s in j["sensori"]]==["CO2-SALA","T-SALA","ENERGIA","PORTA","CO2-AULA"] and all(s["ultima"] is None for s in j["sensori"]),j)
# v0.4.35: the version expected below is now 0.4.35 (the Collector and the library move together); nothing else of these checks changed
check("versione e contatori presenti",c==200 and j["versione"]=="0.4.44.24" and set(j["contatori"])=={"ricevute","scritte","doppioni","troppo_vicine","illeggibili","ripetute","in_attesa","perse"},j)
broker=BrokerT(MQTT_PORT);broker.start();atexit.register(broker.stop)
check("il programma si collega da solo quando il punto di raccolta parte",wait(lambda:state()=="CONNECTED",100),state())
c,j=api("/api/stato");check("frase di collegamento in italiano",c==200 and "arrivano da sole" in j["collegamento"]["frase"],j)

sec("Letture: numero puro, JSON annidato, doppione, illeggibile, valore impossibile, troppo vicina")
# v0.4.34 (design 15.1): a reading WITHOUT the clock of the sensor that arrives within 30 s of a connection is «ora incerta» (SUSPECT). The plain numbers below must be VALID,
# so they are sent more than 30 s after the connection (the rule itself is proved by tools/test_correzioni_v0434.py).
time.sleep(32)
publish([("edificio/sala/co2","812.5"),
         ("edificio/sala/clima",jmsg(21.5,40,"t")),
         ("edificio/energia",json.dumps({"dati":{"kwh":1000.25},"ts":ts(30)})),
         ("edificio/sala/clima",jmsg(21.5,40,"t")),
         ("edificio/sala/co2","abc"),
         ("edificio/sala/clima",jmsg(900,50,"t")),
         ("edificio/sala/clima",jmsg(22,40,"t",30)),
         ("edificio/porta","2"),
         ("edificio/porta","1"),
         ("edificio/energia",json.dumps({"dati":{"kwh":900},"ts":ts(10)}))])
check("tutti i messaggi sono stati esaminati",wait(lambda:counters().get("ricevute")==10),counters())
k=counters()
check("scritte 6, doppioni 1, troppo vicine 1, illeggibili 2",k.get("scritte")==6 and k.get("doppioni")==1 and k.get("troppo_vicine")==1 and k.get("illeggibili")==2 and k.get("ripetute")==0,k)
rows=sql("SELECT codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc FROM letture ORDER BY id")
by={(r[0],r[4]):r for r in rows}
check("numero puro «812.5» scritto: 812500 millesimi, VALID, ora di arrivo",("CO2-SALA",812500) in by and by[("CO2-SALA",812500)][5]=="VALID" and re.fullmatch(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ",by[("CO2-SALA",812500)][3]) is not None,rows)
check("JSON con chiave «t»: 21.5 con l'ora del sensore",("T-SALA",21500) in by and by[("T-SALA",21500)][3]==ts(40) and by[("T-SALA",21500)][2]=="t",rows)
check("JSON annidato «dati.kwh»: 1000.25",("ENERGIA",1000250) in by and by[("ENERGIA",1000250)][2]=="dati.kwh" and by[("ENERGIA",1000250)][5]=="VALID",rows)
check("valore impossibile (900 °C): scritto come REJECTED",("T-SALA",900000) in by and by[("T-SALA",900000)][5]=="REJECTED",rows)
check("contatore che scende (900 dopo 1000.25): SUSPECT",("ENERGIA",900000) in by and by[("ENERGIA",900000)][5]=="SUSPECT",rows)
check("interruttore: «2» non scritto, «1» scritto",n("PORTA")==1 and ("PORTA",1000) in by,rows)
check("la lettura troppo vicina (30 s dopo) e il doppione non sono scritti",n("T-SALA")==2,rows)
try:
    sql("UPDATE letture SET valore_milli=1");upd=False
except sqlite3.Error as e:upd="solo aggiungere" in str(e)
try:
    sql("DELETE FROM letture");dele=False
except sqlite3.Error as e:dele="solo aggiungere" in str(e)
check("l'archivio è solo aggiunta: UPDATE e DELETE rifiutati",upd and dele)
check("giornale WAL attivo",sql("PRAGMA journal_mode")[0][0]=="wal")

sec("L'archivio non si lascia scrivere: la lettura aspetta in memoria e viene scritta")
lock=sqlite3.connect(DB,timeout=1,isolation_level=None);lock.execute("BEGIN EXCLUSIVE")
publish([("edificio/sala/co2",jmsg(700,20))])
check("la scrittura fallisce: «in_attesa» 1 e frase nel registro",wait(lambda:counters().get("in_attesa")==1 and "could not be stored" in srvlog(),60),(counters(),srvlog()[-300:]))
c,j=api("/api/stato");check("la pagina dice che l'archivio non si lascia scrivere",c==200 and "non si lascia scrivere" in j["collegamento"]["frase"],j)
lock.execute("ROLLBACK");lock.close()
check("appena l'archivio torna libero la lettura viene scritta e l'attesa si svuota",wait(lambda:n("CO2-SALA")==2 and counters().get("in_attesa")==0,60),(n("CO2-SALA"),counters()))

sec("Stima degli occupanti (5 persone, 120 m³, 1.5 ricambi/ora, serie ogni 12 minuti)")
c_=420.0;series=[]
for i in range(11):
    minutes=132-12*i
    series.append((minutes,round(c_,2)))
    c_=920+(c_-920)*math.exp(-1.5*0.2)
t0=time.time()
publish([("edificio/aula/co2",jmsg(v,m)) for m,v in series])
check("le 11 letture della serie sono scritte",wait(lambda:n("CO2-AULA")==11,30),n("CO2-AULA"))
def stima():
    c,j=api("/api/stato");s=[x for x in j["sensori"] if x["codice"]=="CO2-AULA"][0] if c==200 else None
    return s["stima_occupanti"] if s else None
check("la stima compare entro 100 s",wait(lambda:stima() is not None,100),stima())
e=stima();print("    stima apparsa dopo %.0f s: %s"%(time.time()-t0,e))
check("valore plausibile: 5 persone ±1",e is not None and 4<=e["persone"]<=6 and re.fullmatch(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ",e["osservata_utc"]) is not None,e)
time.sleep(3)
ns=sql("SELECT count(*),min(persone),max(persone) FROM stime WHERE codice_co2='CO2-AULA'")[0]
check("le stime nell'archivio sono 10 (la prima lettura non ha riferimento), tutte fra 4 e 6",ns[0]==10 and ns[1]>=4 and ns[2]<=6,ns)
check("un sensore senza stima configurata non ha «stima_occupanti»",api("/api/stato")[1]["sensori"][0]["stima_occupanti"] is None)

sec("/api/letture: dopo, da, limite, altre")
c,j=api("/api/letture");total=sql("SELECT count(*) FROM letture")[0][0]
archive_id=j.get("archivio_id") if isinstance(j,dict) else None
check("identità dell'archivio: GUID stabile esposto a livello di pagina",isinstance(archive_id,str) and re.fullmatch(r"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}",archive_id) is not None,j if c!=200 else archive_id)
ids=[r["id"] for r in j["letture"]] if c==200 else []
check("senza parametri: tutte le letture in ordine di id, «altre» falso, ultimo_id coerente",c==200 and len(ids)==total and ids==sorted(ids) and j["altre"] is False and j["ultimo_id"]==ids[-1],(c,total,j if c!=200 else ""))
r0=j["letture"][0]
check("campi del contratto e valore come stringa decimale",set(r0)=={"id","indirizzo","valore_chiave","osservata_utc","valore","qualita","motivo","ora_fonte"} and r0["valore"]=="812.5" and r0["indirizzo"]=="edificio/sala/co2",r0)
c,j1=api("/api/letture?limite=3");check("limite=3: tre righe e altre=true",c==200 and len(j1["letture"])==3 and j1["altre"] is True and j1["ultimo_id"]==j1["letture"][2]["id"],j1)
c,j2=api("/api/letture?limite=3&dopo=%d"%j1["ultimo_id"]);check("dopo=ultimo_id: le tre successive, senza ripetizioni",c==200 and len(j2["letture"])==3 and j2["letture"][0]["id"]>j1["ultimo_id"],j2)
c,j3=api("/api/letture?dopo=%d"%ids[-1]);check("dopo l'ultima: vuoto, ultimo_id uguale a dopo, altre=false, stessa identità",c==200 and j3=={"letture":[],"ultimo_id":ids[-1],"altre":False,"archivio_id":archive_id},j3)
c,j4=api("/api/letture?limite=%d"%total);check("limite pari al numero di righe: altre=false",c==200 and j4["altre"] is False and len(j4["letture"])==total,(c,j4 if c!=200 else ""))
since=ts(100)
c,j5=api("/api/letture?da="+since);exp=sql("SELECT count(*) FROM letture WHERE osservata_utc>=?",(since,))[0][0]
check("da=: solo letture con osservata_utc >= da",c==200 and len(j5["letture"])==exp and 0<exp<total and all(x["osservata_utc"]>=since for x in j5["letture"]),(c,exp,total))
for q in("limite=0","limite=1001","limite=abc","dopo=-1","dopo=x","da=ieri"):
    c,j=api("/api/letture?"+q);check("parametro non valido «%s»: 400 con una frase"%q,c==400 and "errore" in j,(c,j))
c,j=api("/api/serie?codice=T-SALA&ore=24")
check("serie: codice, unità e punti in ordine di tempo (con la lettura rifiutata)",c==200 and j["codice"]=="T-SALA" and j["unita"]=="C" and len(j["punti"])==2 and [p["osservata_utc"] for p in j["punti"]]==sorted(p["osservata_utc"] for p in j["punti"]) and {p["qualita"] for p in j["punti"]}=={"VALID","REJECTED"},(c,j))
c,j=api("/api/serie?codice=CO2-AULA&ore=1");c2,j2=api("/api/serie?codice=CO2-AULA&ore=24");check("serie con ore=1: solo l'ultima ora (meno punti di ore=24, che ne ha 11)",c==200 and c2==200 and len(j2["punti"])==11 and 0<len(j["punti"])<11 and all(p["osservata_utc"]>=ts(61) for p in j["punti"]),(c,len(j["punti"]),len(j2["punti"])))
check("serie: ore=0 → 400, codice sconosciuto → 404",api("/api/serie?codice=T-SALA&ore=0")[0]==400 and api("/api/serie?codice=XX")[0]==404)
c,j=api("/api/stato");s=[x for x in j["sensori"] if x["codice"]=="ENERGIA"][0]
check("stato: «ultima» con valore decimale, qualità e ora",s["ultima"] is not None and s["ultima"]["valore"] in ("1000.25","900") and s["ultima"]["qualita"] in ("VALID","SUSPECT"),s)
check("solo GET: POST → 405",raw("/api/stato",method="POST")[0]==405)

sec("La pagina")
c,h,b=raw("/");html=b.decode()
check("«/» risponde con una pagina HTML in italiano",c==200 and "text/html" in h.get("content-type","") and 'lang="it"' in html and "Raccoglitore dei sensori" in html,(c,h))
check("Content-Security-Policy restrittiva e nosniff","default-src 'self'" in h.get("content-security-policy","") and h.get("x-content-type-options")=="nosniff",h)
cj=raw("/assets/pagina.js");cc=raw("/assets/pagina.css")
check("script e stile serviti dal programma stesso",cj[0]==200 and cc[0]==200 and "javascript" in cj[1]["content-type"] and "text/css" in cc[1]["content-type"])
alltext=html+cj[2].decode()+cc[2].decode()
check("nessun indirizzo esterno nella pagina",not re.search(r"https?://",alltext.replace("http://www.w3.org/2000/svg","")),re.findall(r"https?://\S+",alltext))
check("nessuno stile o script «inline» nella pagina",not re.search(r"<style|style=|<script(?![^>]*src=)| on\w+=",html),html)
check("tema chiaro e scuro, aggiornamento ogni 30 s, separatore ’ nella pagina","prefers-color-scheme:dark" in cc[2].decode() and "30000" in cj[2].decode() and "\u2019" in cj[2].decode(),cj[2][:200])
c,h,b=raw("/api/stato",host="evil.example:%d"%HTTP_PORT);check("intestazione Host di un altro nome rifiutata (400)",c==400,(c,b[:80]))
c,h,b=raw("/api/stato",host="localhost");check("Host senza la porta giusta rifiutato",c==400,c)
c,h,b=raw("/api/stato",host="localhost:%d"%HTTP_PORT);check("Host localhost:porta ammesso",c==200,c)
c,h,b=raw("/api/stato",host="127.0.0.1:%d"%HTTP_PORT);check("Host 127.0.0.1:porta ammesso",c==200,c)

sec("Il punto di raccolta si riavvia")
broker.stop();check("il programma se ne accorge (WAITING)",wait(lambda:state()=="WAITING",60),state())
broker=BrokerT(MQTT_PORT);broker.start();atexit.register(broker.stop)
check("e si ricollega da solo (CONNECTED)",wait(lambda:state()=="CONNECTED",100),state())
time.sleep(1.5);n0=n("CO2-SALA");publish([("edificio/sala/co2",jmsg(750,5))])
check("le letture riprendono dopo il riavvio del punto di raccolta (sottoscrizione rifatta)",wait(lambda:n("CO2-SALA")==n0+1),(n0,n("CO2-SALA")))

# ------------------------------------------------------------------------------------------------
sec("Riavvio del programma: le letture restano, i contatori ripartono, niente doppioni, trattenuto non riscritto")
before=sql("SELECT id,codice,osservata_utc,valore_milli FROM letture ORDER BY id")
rc=stop();check("arresto pulito con SIGTERM: uscita 0",rc==0,rc)
check("la porta HTTP è chiusa dopo l'arresto",raw("/api/stato")[0]==0)
# While the program is closed: a kept message (retain) without a clock on a topic nobody was subscribed to yet, and a message for a sensor
# that is about to leave the file.
publish([("edificio/trattenuto","333")],retain=True)
publish([("edificio/porta","1")])
write_conf(conf([S_CO2,S_T,S_E,S_A,S_R]))   # PORTA removed, TRATT added
start();check("il programma riparte",wait(up,30))
check("collegato di nuovo",wait(lambda:state()=="CONNECTED",100),state())
check("il messaggio trattenuto è arrivato ed è stato contato come ripetuto, non scritto",wait(lambda:counters().get("ripetute",0)>=1,30) and n("TRATT")==0,(counters(),n("TRATT")))
time.sleep(4)
after=sql("SELECT id,codice,osservata_utc,valore_milli FROM letture ORDER BY id")
check("le letture di prima sono ancora tutte lì, identiche",after[:len(before)]==before,(len(before),len(after)))
check("il sensore tolto dal file smette di ricevere (nulla di nuovo su PORTA) ma le sue letture restano",n("PORTA")==1 and "PORTA" not in [s["codice"] for s in api("/api/stato")[1]["sensori"]],n("PORTA"))
k=counters();check("i contatori sono ripartiti da zero (ricevute poche, scritte 0)",k.get("scritte")==0 and k.get("ricevute",99)<=3,k)
publish([("edificio/sala/clima",jmsg(21.5,40,"t"))])
# v0.4.33: the counters restart from the register of discards, so the doppione of before the restart counts too (1 + this one = 2).
check("un messaggio già scritto prima del riavvio è un doppione, non una riga in più",wait(lambda:counters().get("doppioni")==2) and n("T-SALA")==2,(counters(),n("T-SALA")))
publish([("edificio/trattenuto","50")])
check("un messaggio vivo (non trattenuto) sul nuovo sensore è scritto",wait(lambda:n("TRATT")==1),n("TRATT"))
check("il programma ha tolto l'abbonamento al sensore eliminato dal file","no longer in the configuration" in srvlog() and "edificio/porta" in srvlog())
stop()
start();check("secondo riavvio: il programma riparte",wait(up,30) and wait(lambda:state()=="CONNECTED",100))
check("il trattenuto viene consegnato di nuovo ma non diventa una lettura",wait(lambda:counters().get("ripetute",0)>=1,30) and n("TRATT")==1,(counters(),n("TRATT")))
c,j=api("/api/stato");check("la stima degli occupanti resta (nel file) dopo il riavvio",c==200 and [x for x in j["sensori"] if x["codice"]=="CO2-AULA"][0]["stima_occupanti"] is not None,j)
check("niente stime doppie dopo il riavvio",sql("SELECT count(*) FROM stime")[0][0]==10,sql("SELECT count(*) FROM stime"))

# ------------------------------------------------------------------------------------------------
sec("Chiave: /api/* chiede X-Chiave, la pagina resta visibile da localhost")
stop();write_conf(conf([S_CO2,S_T,S_E,S_A,S_R],key=KEY));start();check("il programma riparte con la chiave",wait(up,30))
check("senza intestazione: 401",raw("/api/stato")[0]==401 and raw("/api/letture")[0]==401 and raw("/api/serie?codice=T-SALA")[0]==401)
check("con chiave sbagliata: 401",raw("/api/letture",{"X-Chiave":KEY+"x"})[0]==401 and raw("/api/letture",{"X-Chiave":""})[0]==401 and raw("/api/letture",{"X-Chiave":KEY[:-1]})[0]==401)
check("con la chiave giusta: 200",api("/api/stato",{"X-Chiave":KEY})[0]==200 and api("/api/letture?limite=2",{"X-Chiave":KEY})[0]==200 and api("/api/serie?codice=T-SALA",{"X-Chiave":KEY})[0]==200)
c,j=api("/api/letture",{"X-Chiave":KEY});check("il contratto non cambia con la chiave e l'identità sopravvive ai riavvii",c==200 and set(j)=={"letture","ultimo_id","altre","archivio_id"} and j["archivio_id"]==archive_id,j)
c,h,b=raw("/");check("la pagina «/» resta visibile da localhost",c==200 and b"Raccoglitore dei sensori" in b,c)
c,j=api("/pagina/stato");check("la pagina legge i dati senza chiave da localhost",c==200 and j["versione"]=="0.4.44.24",(c,j))
txt=raw("/api/stato",{"X-Chiave":KEY})[2].decode()+raw("/",{})[2].decode()+raw("/assets/pagina.js")[2].decode()
check("né la chiave né la password MQTT compaiono nelle risposte HTTP",KEY not in txt and PASSWORD not in txt)
rc=stop();check("arresto pulito: uscita 0",rc==0,rc)

# ------------------------------------------------------------------------------------------------
sec("--esporta")
out=WORK+"/csv"
rc,o=run(["--esporta",out]);files=sorted(os.listdir(out)) if os.path.isdir(out) else []
check("--esporta: uscita 0 e un file per sensore con letture",rc==0 and files==["CO2-AULA.csv","CO2-SALA.csv","ENERGIA.csv","PORTA.csv","T-SALA.csv","TRATT.csv"],(rc,o,files))
raw_csv=open(out+"/T-SALA.csv","rb").read()
lines=raw_csv.decode("utf-8").split("\n")
check("intestazione esatta, UTF-8, separatore «;»",lines[0]=="observed_at_utc;value;quality;source_event_id;evidence_ref" and not raw_csv.startswith(b"\xef\xbb\xbf"),lines[:2])
cells=lines[1].split(";")
check("righe: ora UTC, valore con punto, qualità, id, «Raccoglitore dei sensori»",len(cells)==5 and cells[0]==ts(50) and cells[1]=="900" and cells[2]=="REJECTED" and cells[4]=="Raccoglitore dei sensori" and cells[3]!="",lines[:3])
check("valori decimali con punto e al massimo 3 decimali",open(out+"/ENERGIA.csv",encoding="utf-8").read().find(";1000.25;VALID;")>0)
# More than 500 readings for one sensor: numbered files of at most 500 rows.
c=sqlite3.connect(DB);base=datetime.datetime(2026,1,1)
c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES('GRANDE','x/y','',?,?,'VALID','2026-01-01T00:00:00Z')",
    [((base+datetime.timedelta(minutes=i)).strftime("%Y-%m-%dT%H:%M:%SZ"),i*1500) for i in range(1203)]);c.commit();c.close()
shutil.rmtree(out);rc,o=run(["--esporta",out]);big=sorted(f for f in os.listdir(out) if f.startswith("GRANDE"))
rows_=[len(open(out+"/"+f,encoding="utf-8").read().strip().split("\n"))-1 for f in big]
check("più di 500 letture: file numerati da al massimo 500 righe",rc==0 and big==["GRANDE_001.csv","GRANDE_002.csv","GRANDE_003.csv"] and rows_==[500,500,203],(rc,big,rows_))
check("ogni file numerato ha l'intestazione esatta",all(open(out+"/"+f,encoding="utf-8").readline().rstrip("\n")=="observed_at_utc;value;quality;source_event_id;evidence_ref" for f in big))
check("lo streaming conserva UTF-8 senza BOM, newline LF e newline finale",all((lambda b:not b.startswith(b"\xef\xbb\xbf") and b"\r\n" not in b and b.endswith(b"\n"))(open(out+"/"+f,"rb").read()) for f in big))
env_nodb=dict(env,RACCOGLITORE_DB=WORK+"/non_esiste.sqlite");p=subprocess.run(["dotnet",DLL,"--esporta",WORK+"/csv3"],env=env_nodb,cwd=WORK,capture_output=True,text=True,timeout=60)
check("--esporta senza archivio: frase e uscita 1, nessun archivio creato",p.returncode==1 and "non esiste" in p.stderr and not os.path.exists(WORK+"/non_esiste.sqlite"),(p.returncode,p.stderr))

sec("Registro del programma")
L=srvlog()
check("la password MQTT non compare nel registro",PASSWORD not in L)
check("la chiave non compare nel registro",KEY not in L)
check("nessuna eccezione non gestita né errore 500 nel registro",not re.search(r"Unhandled|A request failed|^\s+at [A-Za-z]",L,re.M),[l for l in L.split("\n") if re.search(r"Unhandled|A request failed|^\s+at ",l)][:5])
check("il registro è in inglese e dice che non si pubblica mai","subscribe only, nothing is published" in L)
print(f"\nTOTALE PASS={ok} FAIL={fail}");sys.exit(1 if fail else 0)
