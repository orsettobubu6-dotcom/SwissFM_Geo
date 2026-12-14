# v0.4.41 - "Collegare i sensori: albero dei contatori, bilancio, coerenza, zone" (docs/designs/analisi-telemetria.md, sezione 23) del Raccoglitore, end to end: il programma
# costruito come processo vero (`dotnet <dll>`), un broker MQTT vero (amqtt, porta 18885), l'interfaccia HTTP sulla porta 18766 CON la chiave (le porte vietate non
# si usano mai), RACCOGLITORE_SENZA_BROWSER=1 sempre. I sensori della prima parte sono VERI (non inventati): le loro letture sono pubblicate qui con l'ora del sensore, in
# giorni svizzeri gia' finiti; i numeri attesi sono calcolati A MANO nei commenti (gli esempi A, B, C, F della sezione 23.8).
#   Parte 0: una configurazione di prima resta valida; i rifiuti dei campi nuovi dal file (cicli, livelli, veri e finti insieme, unita', potenza, zona).
#   Parte 1: un albero con un resto noto; un sottocontatore reso non calcolabile; un resto negativo oltre e dentro la tolleranza; il gemello «tutte le letture»;
#            una coppia potenza-contatore dentro e fuori tolleranza e una non calcolabile; le rotte di lettura (chiave, 400, 404); zone nello stato.
#   Parte 2: i rifiuti dalla pagina (stessa validazione), i candidati, la rimozione rifiutata, il file riletto a caldo; rapporto (--rapporto e zip) con le famiglie;
#            GET /api/letture invariato.
#   Parte 3: i sensori finti: albero, finestra del 12 % visibile nel bilancio, coerenza, separazione, archivio di prima rifatto all'avvio, rimozione senza resti.
# Uso (serve un Raccoglitore Release costruito, `pip install amqtt paho-mqtt`):
#   python3 tools/test_collegare_v0441.py <radice del repository> <cartella di lavoro vuota>
# Esce con 1 se un controllo fallisce.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import http.client as _hc
import os,sys,time,subprocess,json,shutil,sqlite3,re,datetime,signal,threading,asyncio,zipfile,io,urllib.parse,hashlib
from zoneinfo import ZoneInfo
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2])
DLL=ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK+"/data")
DATA=WORK+"/data";CFG=DATA+"/sensori.json";DB=DATA+"/sensori.sqlite";PDB=DATA+"/prova.sqlite";LOG=WORK+"/raccoglitore.log"
MQTT_PORT=18885;HTTP_PORT=18766
HOSTP="127.0.0.1:%d"%HTTP_PORT
KEY="chiave-di-prova-0441-abcdefghijklmnop"
env=dict(os.environ,RACCOGLITORE_CONFIG=CFG,RACCOGLITORE_DB=DB,RACCOGLITORE_SENZA_BROWSER="1",RACCOGLITORE_PORTA=str(HTTP_PORT),NO_PROXY="*",DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_NOLOGO="1")
ok=fail=0
def sec(t):print("\n== "+t,flush=True)
def check(name,cond,detail=""):
    global ok,fail
    if cond:ok+=1
    else:fail+=1
    print(("  PASS " if cond else "  FAIL ")+name+((" | "+str(detail)[:1500]) if (detail!="" and not cond) else ""),flush=True)
def info(t):print("       "+t,flush=True)
UTC=datetime.timezone.utc;ZH=ZoneInfo("Europe/Zurich")
def iso(dt):return dt.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
H=lambda n:datetime.timedelta(hours=n)
MIN=lambda n:datetime.timedelta(minutes=n)
def sql(qq,a=(),db=None):
    c=sqlite3.connect("file:"+(db or DB)+"?mode=ro",uri=True,timeout=60)
    try:return c.execute(qq,a).fetchall()
    finally:c.close()
logf=open(LOG,"ab");prog=None
def start(e=None,args=()):
    global prog
    prog=subprocess.Popen(["dotnet",DLL]+list(args),env=e or env,cwd=WORK,stdout=logf,stderr=logf,stdin=subprocess.DEVNULL);return prog
def stop(limit=30):
    global prog
    if prog is None or prog.poll() is not None:
        prog=None;return
    prog.send_signal(signal.SIGTERM)
    try:prog.wait(limit)
    except Exception:prog.kill()
    prog=None
def run(args,e=None):
    r=subprocess.run(["dotnet",DLL]+args,env=e or env,cwd=WORK,capture_output=True,text=True,timeout=300);return r.returncode,r.stdout+r.stderr
import atexit;atexit.register(lambda:stop())
def http(method,path,body=None,headers=None,timeout=120):
    h={"Host":HOSTP};h.update(headers or {})
    c=_hc.HTTPConnection("127.0.0.1",HTTP_PORT,timeout=timeout)
    try:
        data=json.dumps(body).encode() if body is not None else None
        c.request(method,path,body=data,headers=h);r=c.getresponse();b=r.read()
        return r.status,{k.lower():v for k,v in r.getheaders()},b
    except Exception as e:return 0,{},repr(e).encode()
    finally:c.close()
def api(path,key=True):
    s,h,b=http("GET",path,headers={"X-Chiave":KEY} if key else None)
    try:return s,json.loads(b)
    except Exception:return s,None
def pagina(path):
    s,h,b=http("GET",path)
    try:return s,json.loads(b)
    except Exception:return s,None
PAGE={"Origin":"http://"+HOSTP,"Sec-Fetch-Site":"same-origin"}
TOKEN=None
def token():
    global TOKEN
    s,h,b=http("GET","/pagina/configurazione",headers=PAGE);j=json.loads(b);TOKEN=j["gettone"];return j
def post(path,body):
    s,h,b=http("POST","/pagina/configurazione"+path,body=body,headers=dict(PAGE,**{"Content-Type":"application/json","X-Gettone":TOKEN}))
    try:return s,json.loads(b)
    except Exception:return s,{"grezzo":b[:200]}
def wait(cond,secs,step=0.3):
    t=time.time()
    while time.time()-t<secs:
        try:
            if cond():return True
        except Exception:pass
        time.sleep(step)
    return False
def up():return http("GET","/api/stato",headers={"X-Chiave":KEY},timeout=5)[0]==200
def q(**kw):return urllib.parse.urlencode(kw)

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
def publish(msgs,qos=1):
    # one connection, in order, each message confirmed before the next: a counter needs its readings in time order
    p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",MQTT_PORT);p.loop_start()
    for topic,payload in msgs:
        p.publish(topic,payload,qos=qos).wait_for_publish(30)
    p.loop_stop();p.disconnect()
def msg(code,dt,v):return ("edificio/"+code.lower(),json.dumps({"v":v,"ts":iso(dt)}))

# ---------------- the days: whole Swiss days that are over, each 24 hours long ----------------
NOW=datetime.datetime.now(UTC).replace(microsecond=0)
def midnight(day):return datetime.datetime(day.year,day.month,day.day,tzinfo=ZH).astimezone(UTC)
today=NOW.astimezone(ZH).date()
back=3
while (midnight(today-datetime.timedelta(days=back-1))-midnight(today-datetime.timedelta(days=back))!=H(24)
       or midnight(today-datetime.timedelta(days=back-2))-midnight(today-datetime.timedelta(days=back-1))!=H(24)):back+=1
DA=today-datetime.timedelta(days=back);DB_=today-datetime.timedelta(days=back-1);DC=today-datetime.timedelta(days=back-2)
MA=midnight(DA);MB=midnight(DB_);MC=midnight(DC)
GA=DA.strftime("%Y-%m-%d");GB=DB_.strftime("%Y-%m-%d")
info("giorno A = %s (da %s UTC), giorno B = %s; adesso %s"%(GA,iso(MA),GB,iso(NOW)))
assert NOW-MA<datetime.timedelta(days=6,hours=20),"the days must be inside the 7 days in which the clock of a sensor is believed"
PAB=q(da=iso(MA),a=iso(MC))

def S(code,unit="kWh",kind="CUMULATIVE",t=3600,**more):
    d={"codice":code,"nome":"Sensore "+code,"indirizzo":"edificio/"+code.lower(),"valore":"v","unita":unit,"tipo":kind,"intervallo_minimo_secondi":1,"intervallo_atteso_secondi":t};d.update(more);return d
def conf():
    return {"punto_di_raccolta":{"indirizzo":"localhost","porta":MQTT_PORT},"ascolto":{"indirizzo":"localhost","porta":HTTP_PORT,"chiave":KEY},
        "sensori":[
            S("G",resto_massimo_percento=4,zona="Centrale termica"),S("S1",padre="G",zona="Piano 1"),S("S2",padre="G",zona="Piano 2"),S("S3",padre="G",zona="Piano 2"),
            S("N"),S("N1",padre="N"),S("N2",padre="N"),
            S("R"),S("R1",padre="R"),
            S("POT","kW","INSTANT",300,contatore_associato="CNTP",zona="Centrale termica"),S("CNTP",t=300),
            S("POT2","W","INSTANT",300,contatore_associato="G"),
            S("CO2","ppm","INSTANT",300)]}
def write_conf(c):
    tmp=CFG+".tmp";open(tmp,"w",encoding="utf-8").write(json.dumps(c,ensure_ascii=False,indent=2));os.replace(tmp,CFG)

broker=BrokerT(MQTT_PORT);broker.start()

# ============================================================ 0 · configurations
sec("0 · una configurazione di prima resta valida; i campi nuovi sono controllati dal file (23.1, 23.3, 23.4, 23.7)")
vecchia={"punto_di_raccolta":{"indirizzo":"localhost","porta":MQTT_PORT,"utente":"","password":"","tls":False,"nome_cliente":""},"ascolto":{"indirizzo":"localhost","porta":HTTP_PORT,"chiave":""},
    "sensori":[{"codice":"CO2-SALA","nome":"CO₂ sala riunioni","indirizzo":"edificio/sala/co2","valore":"","unita":"ppm","tipo":"INSTANT","intervallo_minimo_secondi":60,"locale":"Sala riunioni","in_servizio_dal":"2026-01-01",
        "intervallo_atteso_secondi":300,"soglie":[{"codice":"CO2-1000","nome":"CO₂ sopra 1000 ppm","confronto":"sopra","valore":1000,"durata_minima_minuti":10,"pausa_minuti":30}]},
        {"codice":"ENERGIA","nome":"Energia","indirizzo":"edificio/energia","valore":"","unita":"kWh","tipo":"CUMULATIVE","intervallo_minimo_secondi":60,"limite_orario_max":20,"silenzio_minuti":120}],
    "stime_occupanti":[{"codice_co2":"CO2-SALA","volume_m3":120,"ricambi_ora":1.5}],"modelli":[]}
write_conf(vecchia);rc,o=run(["--controlla"])
check("una configurazione scritta per la 0.4.40 (nessun campo nuovo): valida",rc==0 and "Configurazione valida: 2 sensori" in o,(rc,o))
def bad(change,needle,name):
    c=conf();change(c);write_conf(c);rc,o=run(["--controlla"])
    check(name,rc==2 and needle in o,(rc,o[-700:]))
def sens(c,code):return [x for x in c["sensori"] if x["codice"]==code][0]
bad(lambda c:sens(c,"G").update(padre="S1"),"«sensori[1].padre»: seguendo i contatori principali da «S1» si torna a questo contatore (un ciclo)","un ciclo (G sotto il suo sottocontatore S1): rifiutato, con il campo")
bad(lambda c:sens(c,"G").update(padre="G"),"«sensori[1].padre»: un contatore non può essere il contatore principale di sé stesso","padre di se' stesso: rifiutato")
bad(lambda c:sens(c,"G").update(padre="NON-ESISTE"),"«sensori[1].padre»: nessun sensore ha il codice «NON-ESISTE»","padre che non esiste: rifiutato")
bad(lambda c:sens(c,"G").update(padre="PROVA-ENERGIA"),"«sensori[1].padre»: i sensori di prova (finti) non entrano mai nell'albero dei sensori veri","veri e finti nello stesso albero: rifiutato")
bad(lambda c:sens(c,"N").update(padre="CO2"),"«sensori[5].padre»: il sensore «CO2» non è un contatore che sale","padre che non e' un contatore: rifiutato")
bad(lambda c:(c["sensori"].append(S("ACQUA","m3")),sens(c,"N").update(padre="ACQUA")),"«sensori[5].padre»: il contatore principale «ACQUA» misura in «m3» e questo contatore in «kWh»: devono avere la stessa unità","unita' diversa: rifiutato")
bad(lambda c:sens(c,"CO2").update(padre="G"),"«sensori[13].padre»: il contatore principale si può indicare solo per un contatore che sale","padre su un sensore che non e' un contatore: rifiutato")
def profondo(c):
    sens(c,"N").update(padre="S1");sens(c,"R").update(padre="N1")   # G → S1 → N → N1 → R → R1: R is on level 5
bad(profondo,"«sensori[8].padre»: l'albero dei contatori può avere al più 4 livelli","un quinto livello: rifiutato")
bad(lambda c:sens(c,"G").update(resto_massimo_percento=0),"«sensori[1].resto_massimo_percento»: deve essere un numero maggiore di 0 e al più 100","resto massimo 0: rifiutato")
bad(lambda c:sens(c,"CO2").update(resto_massimo_percento=5),"«sensori[13].resto_massimo_percento»: il resto massimo vale solo per un contatore che sale","resto massimo su un sensore che non e' un contatore: rifiutato")
bad(lambda c:sens(c,"CO2").update(contatore_associato="G"),"«sensori[13].contatore_associato»: il contatore dello stesso circuito si può indicare solo per una potenza","contatore associato su un sensore che non e' una potenza: rifiutato")
bad(lambda c:sens(c,"POT2").update(contatore_associato="CNTP"),"«sensori[12].contatore_associato»: il contatore «CNTP» è già il contatore dello stesso circuito della potenza «POT»","due potenze sullo stesso contatore: rifiutato")
bad(lambda c:sens(c,"POT2").update(contatore_associato="PROVA-ENERGIA"),"«sensori[12].contatore_associato»: i sensori di prova (finti) non si collegano mai ai sensori veri","potenza vera e contatore finto: rifiutato")
bad(lambda c:(c["sensori"].append(S("ACQUA","m3")),sens(c,"POT2").update(contatore_associato="ACQUA")),"«sensori[12].contatore_associato»: il sensore «ACQUA» non è un contatore di energia","contatore associato che non e' in kWh: rifiutato")
bad(lambda c:sens(c,"CO2").update(zona="z"*81),"«sensori[13].zona»: troppo lungo (al massimo 80 caratteri)","zona di 81 caratteri: rifiutata")
bad(lambda c:sens(c,"CO2").update(zona="Piano\t2"),"«sensori[13].zona»: il nome della zona non può contenere caratteri di controllo","zona con una tabulazione: rifiutata")
write_conf(conf());rc,o=run(["--controlla"])
check("la configurazione della prova (tre alberi, due coppie, zone) e' valida",rc==0 and "13 sensori" in o,(rc,o))
rc,o=run(["--aiuto"]);check("--aiuto: versione 0.4.43 e i file nuovi del rapporto",rc==0 and "0.4.43" in o and "bilancio.csv, bilancio_raffronto.csv e coerenza.csv" in o,o)

# ============================================================ 1 · real sensors, known numbers
sec("1 · avvio; letture di sensori VERI con l'ora del sensore")
start()
check("il programma risponde (con la chiave)",wait(up,40))
check("collegato al punto di raccolta",wait(lambda:api("/api/stato")[1]["collegamento"]["stato"]=="CONNECTED",30),api("/api/stato")[1].get("collegamento"))
check("versione 0.4.44.24",api("/api/stato")[1].get("versione")=="0.4.44.24")
time.sleep(2)
m=[]
# G (main) · +10.0 kWh an hour from MA to MC (49 readings): 240.0 on day A and 240.0 on day B
m+=[msg("G",MA+H(k),1000.0+10.0*k) for k in range(49)]
# S1 +4.0, S3 +2.5 an hour on both days; S2 +3.0 an hour, but only up to 11:00 of day B (k = 0 … 35): on day B it has 11 increments = 11 h of 24 = 45.8 % → not computable
m+=[msg("S1",MA+H(k),4.0*k) for k in range(49)]
m+=[msg("S2",MA+H(k),500.0+3.0*k) for k in range(36)]
m+=[msg("S3",MA+H(k),70.0+2.5*k) for k in range(49)]
# N (main) +10.0 an hour; N1 +6.0 an hour; N2 +4.3 an hour on day A (103.2) and +4.1 an hour on day B (98.4)
m+=[msg("N",MA+H(k),10.0*k) for k in range(49)]
m+=[msg("N1",MA+H(k),6.0*k) for k in range(49)]
m+=[msg("N2",MA+H(k),round(4.3*k,1) if k<=24 else round(103.2+4.1*(k-24),1)) for k in range(49)]
# R (main) +10.0 an hour on day A; R1 100.0 + 3.0·k, but at k = 12 it reads 86.0 (50.0 lower: «da verificare» by the rule of arrival; the next one is valid again)
m+=[msg("R",MA+H(k),10.0*k) for k in range(25)]
m+=[msg("R1",MA+H(k),100.0+3.0*k-(50.0 if k==12 else 0)) for k in range(25)]
# POT / CNTP · the example F of the design on day A (T = 300 s): 1.2 kW all day plus 6 kW from 09:27 to 10:24 after the midnight; read at the 5-minute marks the power is 7.2 kW
# from 09:30 to 10:20; the counter rises by 0.100 every 5 minutes, plus 0.300 at 09:30, 0.500 at each mark from 09:35 to 10:20, 0.400 at 10:25 (34.500 kWh in the day).
# Day B: the power stays 1.2 kW (28.800 kWh), the counter rises by 0.110 every 5 minutes (31.680 kWh): they disagree.
idx=5000.0;t0930=MA+H(9)+MIN(30);t1020=MA+H(10)+MIN(20);t1025=MA+H(10)+MIN(25)
for i in range(577):
    t=MA+MIN(5*i)
    if i>0:idx+=(0.1+(0.3 if t==t0930 else 0.5 if t0930<t<=t1020 else 0.4 if t==t1025 else 0.0)) if i<=288 else 0.11
    m.append(msg("CNTP",t,round(idx,3)));m.append(msg("POT",t,7.2 if t0930<=t<=t1020 else 1.2))
# POT2 (in W, associated with G) · readings only in the first 2 hours of day A (25 readings: 7'200 s of 86'400 = 8.3 %): not computable
m+=[msg("POT2",MA+MIN(5*i),10000) for i in range(25)]
t0=time.time();publish(m);n_atteso=len(m)
check("le %d letture sono nell'archivio"%n_atteso,wait(lambda:sql("select count(*) from letture")[0][0]==n_atteso,90),sql("select codice,count(*) from letture group by 1"))
info("pubblicate %d letture in %.1f s"%(n_atteso,time.time()-t0))
check("una sola lettura non valida: R1 alle 12:00 del giorno A, «da verificare», INDICE_IN_CALO",sql("select codice,osservata_utc,qualita,motivo from letture where qualita<>'VALID'")==[("R1",iso(MA+H(12)),"SUSPECT","INDICE_IN_CALO")],sql("select codice,osservata_utc,qualita,motivo from letture where qualita<>'VALID'"))
def impronta():return sql("select count(*),sum(valore_milli),group_concat(distinct qualita) from letture")
PRIMA=impronta()

sec("1.A · albero v1 e bilancio v1, esempio A: principale 240.0, sottocontatori 96.0 + 72.0 + 60.0, resto 12.0 kWh, 5.0 %; «resto alto» (limite 4 %)")
s,alb=api("/api/analisi/albero")
check("GET /api/analisi/albero: 200, albero v1, 4 livelli al massimo, i tre alberi in ordine con i livelli, due coppie, nessun dato inventato",
      s==200 and alb["metodo"]=="albero v1" and alb["livelli_massimi"]==4 and [(n["codice"],n["livello"],n["padre"]) for n in alb["contatori"]]==[("G",1,None),("S1",2,"G"),("S2",2,"G"),("S3",2,"G"),("N",1,None),("N1",2,"N"),("N2",2,"N"),("R",1,None),("R1",2,"R")]
      and [(c["potenza"]["codice"],c["contatore"]["codice"]) for c in alb["coppie"]]==[("POT","CNTP"),("POT2","G")] and "dati_inventati" not in alb,alb if s!=200 else [(n["codice"],n["livello"]) for n in alb["contatori"]])
s,b=api("/api/analisi/bilancio?codice=G&"+PAB)
P=b["periodi"] if s==200 else [{}]*2
check("GET /api/analisi/bilancio: 200, famiglia DATI_CERTI, bilancio v1 su totali v1, due giorni, tre sottocontatori diretti, tolleranza 0.5 + 2 %",
      s==200 and b["famiglia"]=="DATI_CERTI" and b["etichetta"]=="dati certi" and b["metodo"]=="bilancio v1" and b["metodo_totali"]=="totali v1" and b["passo"]=="giorno" and [p["periodo"] for p in P]==[GA,GB]
      and [x["codice"] for x in b["sottocontatori"]]==["S1","S2","S3"] and b["tolleranza"]["assoluta"]=="0.5" and b["tolleranza"]["percento"]==2 and b["resto_massimo_percento"]==4,b)
a=P[0]
# by hand: 24 × 10.0 = 240.0; 24 × 4.0 = 96.0; 24 × 3.0 = 72.0; 24 × 2.5 = 60.0; sum 228.0; rest 12.0; 12.0 / 240.0 = 5.0 %; shares 40.0 %, 30.0 %, 25.0 %
check("giorno A: principale 240, sottocontatori 96 / 72 / 60 (40.0 %, 30.0 %, 25.0 %), somma 228, resto 12 kWh = 5.0 %, tolleranza 5.3",
      a.get("calcolabile") is True and a["principale"]["totale"]=="240" and [(x["totale"],x["quota_pct"]) for x in a["sottocontatori"]]==[("96",40.0),("72",30.0),("60",25.0)] and a["somma_sottocontatori"]=="228" and a["resto"]=="12" and a["quota_pct"]==5.0 and a["tolleranza"]=="5.3" and a["cause"]==[],a)
check("giorno A: rilievo «resto alto» (5.0 % > 4 %), nessun altro; copertura piu' bassa 100 %",[r["codice"] for r in a.get("rilievi",[])]==["RESTO_ALTO"] and a["rilievi"][0]["frase"].startswith("Resto alto") and a["copertura_minima_pct"]==100 and a["note"]==[],a.get("rilievi"))

sec("1.B · esempio B: un sottocontatore non calcolabile → bilancio «non calcolabile», causa dichiarata; mai da dati parziali, mai zero")
bb=P[1]
# day B: S2 has 11 increments (11 h of 24 = 45.8 %): not computable, partial 33.0. The balance is not computable: never 240 − 96 − 60 = 84, never 240 − 96 − 33 − 60 = 51
check("giorno B: «non calcolabile», causa S2 (45.8 %, parziale 33), nessun resto, nessuna quota, nessun rilievo",
      bb.get("calcolabile") is False and [c["codice"] for c in bb["cause"]]==["S2"] and "«S2»" in bb["motivo"] and "non si calcola da dati parziali" in bb["motivo"] and bb["resto"] is None and bb["quota_pct"] is None and bb["somma_sottocontatori"] is None and bb["rilievi"]==[]
      and bb["sottocontatori"][1]["calcolabile"] is False and bb["sottocontatori"][1]["totale"] is None and bb["sottocontatori"][1]["totale_parziale"]=="33" and bb["sottocontatori"][1]["copertura_pct"]==45.8,bb)
check("giorno B: i totali che ci sono restano scritti (principale 240, S1 96, S3 60) e nessuna quota dei sottocontatori",bb["principale"]["totale"]=="240" and bb["sottocontatori"][0]["totale"]=="96" and bb["sottocontatori"][2]["totale"]=="60" and all(x["quota_pct"] is None for x in bb["sottocontatori"]),bb)
check("nessun numero «84» o «51» in tutta la risposta del giorno B",not re.search(r'"(84|51)(\.0)?"',json.dumps(bb)),json.dumps(bb)[:400])

sec("1.C · esempio C: resto negativo oltre la tolleranza = rilievo, mai portato a zero; dentro la tolleranza resta negativo con la nota")
s,n=api("/api/analisi/bilancio?codice=N&"+PAB);PN=n["periodi"] if s==200 else [{}]*2
# day A: 240.0 − (144.0 + 103.2) = −7.2 kWh = −3.0 %; tolerance 0.5 + 2 % × 240.0 = 5.3 → beyond: finding
check("giorno A: resto −7.2 kWh (−3.0 %), rilievo «i sottocontatori superano il principale», resto scritto negativo",
      s==200 and PN[0]["calcolabile"] is True and PN[0]["resto"]=="-7.2" and PN[0]["quota_pct"]==-3.0 and PN[0]["tolleranza"]=="5.3" and [r["codice"] for r in PN[0]["rilievi"]]==["SOTTOCONTATORI_SUPERANO"] and PN[0]["rilievi"][0]["frase"].startswith("I sottocontatori superano il principale"),PN[0])
# day B: 240.0 − (144.0 + 98.4) = −2.4 kWh = −1.0 %: inside 5.3 → negative, a note, no finding
check("giorno B: resto −2.4 kWh (−1.0 %), dentro la tolleranza: nessun rilievo, la nota lo dice",PN[1].get("resto")=="-2.4" and PN[1]["quota_pct"]==-1.0 and PN[1]["rilievi"]==[] and PN[1]["note"]==["Resto negativo entro la tolleranza di misura."],PN[1])

sec("1.D · il gemello «tutte le letture» (famiglia raffronto) e la copertura piu' bassa scritta nella riga")
s,r=api("/api/analisi/bilancio?codice=R&"+q(da=iso(MA),a=iso(MB)));PR=r["periodi"][0] if s==200 else {}
# R1 valid: 23 pairs; the pair 11:00 → 13:00 has a «da verificare» lower reading in between (INCREMENTO_DOPO_CALO: 6.0 not counted): 22 × 3.0 = 66.0, coverage 22/24 = 91.6 %.
# rest (valid) 240.0 − 66.0 = 174.0 = 72.5 %. All the readings: 22 × 3.0 + (139.0 − 86.0 = 53.0) = 119.0 (the drop adds nothing): rest 121.0; effect 121.0 − 174.0 = −53.0
check("solo valide: R1 66 kWh con copertura 91.6 %, resto 174 kWh (72.5 %), nota sulla copertura piu' bassa e sull'aumento escluso",
      s==200 and PR["sottocontatori"][0]["totale"]=="66" and PR["sottocontatori"][0]["copertura_pct"]==91.6 and PR["resto"]=="174" and PR["quota_pct"]==72.5 and PR["copertura_minima_pct"]==91.6 and PR["copertura_minima_di"]=="R1"
      and any(x.startswith("Copertura più bassa 91.6 % («Sensore R1»): il resto può comprendere consumo non misurato") for x in PR["note"]) and any("1 aumento escluso o calo" in x for x in PR["note"]),PR)
rf=r["raffronto"] if s==200 else {}
check("raffronto: famiglia RAFFRONTO, etichette, resto 174 (solo valide) / 121 (tutte le letture), effetto delle escluse −53",
      rf.get("famiglia")=="RAFFRONTO" and rf["etichette"]=={"solo_valide":"solo valide","tutte":"tutte le letture","effetto":"effetto delle escluse"} and rf["periodi"][0]["solo_valide"]["resto"]=="174" and rf["periodi"][0]["tutte"]["resto"]=="121" and rf["periodi"][0]["effetto"]=={"calcolabile":True,"motivo":None,"resto":"-53"},rf)
rb=n["raffronto"]["periodi"] if n else []
s,g2=api("/api/analisi/bilancio?codice=G&"+PAB)
check("raffronto del giorno B di G: uno dei due non e' calcolabile → l'effetto e' «non calcolabile» con la frase",g2["raffronto"]["periodi"][1]["effetto"]["calcolabile"] is False and "non si può calcolare" in g2["raffronto"]["periodi"][1]["effetto"]["motivo"] and g2["raffronto"]["periodi"][1]["effetto"]["resto"] is None,g2["raffronto"]["periodi"][1])
s,mm=api("/api/analisi/bilancio?codice=G&passo=mese&"+PAB)
check("passo=mese: mesi interi (aaaa-mm), stesse voci",s==200 and mm["passo"]=="mese" and all(re.fullmatch(r"\d{4}-\d\d",p["periodo"]) for p in mm["periodi"]) and len(mm["periodi"][0]["sottocontatori"])==3,mm if s!=200 else [p["periodo"] for p in mm["periodi"]])

sec("1.E · coerenza v1, esempio F: dentro la tolleranza, fuori, non calcolabile")
s,c=api("/api/analisi/coerenza?codice=POT&"+PAB);PC=c["periodi"] if s==200 else [{}]*2
check("GET /api/analisi/coerenza: 200, famiglia RAFFRONTO, coerenza v1, potenza POT e contatore CNTP, regola dichiarata (2 %, fattore 4, 0.2 kWh, 50 %)",
      s==200 and c["famiglia"]=="RAFFRONTO" and c["etichetta"]=="raffronto" and c["metodo"]=="coerenza v1" and c["potenza"]["codice"]=="POT" and c["contatore"]["codice"]=="CNTP"
      and c["regola"]=={"strumenti_pct":2,"fattore_forma":4,"soglia_assoluta_kwh":"0.2","copertura_minima_pct":50,"tolleranza_letture":2},c)
# day A by hand: power held between the readings: 28.8 + 6 kW × 55 min (5.5) = 34.300; counter 34.500; difference −0.200 kWh = −0.6 %; coverage 100.0 %;
# tolerance 2 + 1.3889 + 1.3889 = 4.7778 → 4.8 %; 0.2 + 4.8 % × 34.500 = 1.856 kWh → «coerenti»
check("giorno A: 34.3 contro 34.5 kWh, differenza −0.2 kWh (−0.6 %), copertura 100 %, tolleranza 4.8 % = 1.856 kWh: «coerenti»",
      PC[0].get("esito")=="COERENTI" and PC[0]["parola"]=="coerenti" and PC[0]["energia_potenza"]=="34.3" and PC[0]["energia_contatore"]=="34.5" and PC[0]["differenza"]=="-0.2" and PC[0]["differenza_pct"]==-0.6
      and PC[0]["copertura_potenza_pct"]==100 and PC[0]["tolleranza_pct"]==4.8 and PC[0]["tolleranza"]=="1.856" and PC[0]["buchi"]==0,PC[0])
# day B by hand: power 1.2 kW × 24 h = 28.800; counter 288 × 0.110 = 31.680; difference −2.880 kWh = −9.09 → −9.1 %; tolerance 0.2 + 4.8 % × 31.680 (1.52064 → 1.520) = 1.720 → «da controllare»
check("giorno B: 28.8 contro 31.68 kWh, differenza −2.88 kWh (−9.1 %), tolleranza 1.72 kWh: «da controllare»",
      PC[1].get("esito")=="DA_CONTROLLARE" and PC[1]["parola"]=="da controllare" and PC[1]["energia_potenza"]=="28.8" and PC[1]["energia_contatore"]=="31.68" and PC[1]["differenza"]=="-2.88" and PC[1]["differenza_pct"]==-9.1 and PC[1]["tolleranza"]=="1.72",PC[1])
s,c2=api("/api/analisi/coerenza?codice=POT2&"+q(da=iso(MA),a=iso(MB)));p2=c2["periodi"][0] if s==200 else {}
# POT2 in W: 10'000 W = 10 kW for 2 hours = 20.000 kWh found; 7'200 s of 86'400 = 8.3 % → «non calcolabile»; the counter G is there (240)
check("POT2 (in W, 2 ore su 24 = 8.3 %): «non calcolabile», energia dalla potenza assente (parziale 20 kWh), contatore 240, nessuna differenza",
      s==200 and p2["esito"]=="NON_CALCOLABILE" and p2["parola"]=="non calcolabile" and p2["energia_potenza"] is None and p2["energia_potenza_parziale"]=="20" and p2["copertura_potenza_pct"]==8.3 and p2["energia_contatore"]=="240" and p2["differenza"] is None and "potenza" in p2["motivo"],p2)
check("nessuna lettura ha cambiato qualita' (la coerenza e il bilancio sono rilievi)",impronta()==PRIMA,(impronta(),PRIMA))

sec("1.F · le rotte: chiave, parametri, gemelle della pagina; zone nello stato")
check("senza chiave: 401 per le tre rotte",all(api(p,key=False)[0]==401 for p in ("/api/analisi/albero","/api/analisi/bilancio?codice=G&"+PAB,"/api/analisi/coerenza?codice=POT&"+PAB)))
check("le gemelle della pagina rispondono da questo computer senza chiave, con gli stessi numeri",pagina("/pagina/analisi/bilancio?codice=G&"+PAB)[1]["periodi"][0]["resto"]=="12" and pagina("/pagina/analisi/coerenza?codice=POT&"+PAB)[1]["periodi"][0]["esito"]=="COERENTI" and pagina("/pagina/analisi/albero")[0]==200)
for path,what in [("/api/analisi/bilancio?"+PAB,"«codice»"),("/api/analisi/bilancio?codice=G","«da»"),("/api/analisi/bilancio?codice=G&passo=ora&"+PAB,"«passo»"),("/api/analisi/bilancio?codice=S1&"+PAB,"non è un contatore principale"),("/api/analisi/bilancio?codice=CO2&"+PAB,"non è un contatore principale"),
                  ("/api/analisi/coerenza?"+PAB,"«codice»"),("/api/analisi/coerenza?codice=CO2&"+PAB,"non ha un contatore dello stesso circuito"),("/api/analisi/coerenza?codice=POT&passo=ora&"+PAB,"«passo»")]:
    s,j=api(path);check("400 con una frase: %s"%path.split("?")[0].split("/")[-1]+" "+what,s==400 and what in (j or {}).get("errore",""),(s,j))
check("404 per un codice sconosciuto (bilancio e coerenza)",api("/api/analisi/bilancio?codice=XX&"+PAB)[0]==404 and api("/api/analisi/coerenza?codice=XX&"+PAB)[0]==404)
check("nessuna scrittura: POST sulle rotte nuove → 405",all(http("POST",p,body={},headers={"X-Chiave":KEY,"Content-Type":"application/json"})[0]==405 for p in ("/api/analisi/albero","/api/analisi/bilancio","/api/analisi/coerenza")))
s,st=api("/api/stato");Z={x["codice"]:x for x in st["sensori"]}
check("lo stato porta la zona di ogni sensore (vuota se manca) e il gruppo della freschezza; nessun campo tolto",
      Z["G"]["zona"]=="Centrale termica" and Z["S2"]["zona"]=="Piano 2" and Z["CO2"]["zona"]=="" and Z["G"]["freschezza"]["gruppo"]=="fermo" and Z["CO2"]["freschezza"]["gruppo"]=="fermo" and Z["CO2"]["freschezza"]["stato"]=="MAI"
      and {"codice","nome","indirizzo","valore","unita","tipo","ultima","stima_occupanti","stima_configurata","stato","muto_da_utc","frase","freschezza","finto"}<=set(Z["G"]),Z["G"])
s,gr=api("/api/grafici?periodo=7g");TG={t["codice"]:t for t in gr["tessere"]}
check("le tessere portano la zona e il gruppo",s==200 and TG["S1"]["zona"]=="Piano 1" and TG["CO2"]["zona"]=="" and TG["G"]["freschezza"]["gruppo"]=="fermo",TG.get("S1"))
s,dt=api("/api/grafici/dettaglio?codice=G&periodo=7g")
check("tessera ingrandita di un contatore principale: «bilancio» con l'ultimo giorno intero (qui senza letture: «non calcolabile» con le cause), nulla per un sottocontatore",
      s==200 and dt["bilancio"]["famiglia"]=="DATI_CERTI" and dt["bilancio"]["metodo"]=="bilancio v1" and dt["bilancio"]["giorno"]["calcolabile"] is False and len(dt["bilancio"]["giorno"]["cause"])>=1 and dt["bilancio"]["giorno"]["resto"] is None
      and api("/api/grafici/dettaglio?codice=S1&periodo=7g")[1]["bilancio"] is None,dt.get("bilancio") if s==200 else dt)

# ============================================================ 2 · the page, the report, /api/letture
sec("2.A · la pagina: stessa validazione, candidati validi, rimozione rifiutata, file riletto a caldo")
cfg=token()["configurazione"];V={x["codice"]:x for x in cfg["sensori"]}
codes=lambda l:[x["codice"] for x in l]
check("la lettura della configurazione porta i campi nuovi e i candidati decisi dal programma",
      V["S1"]["padre"]=="G" and V["G"]["resto_massimo_percento"]=="4" and V["POT"]["contatore_associato"]=="CNTP" and V["G"]["zona"]=="Centrale termica"
      and codes(V["G"]["padri_possibili"])==["N","N1","N2","R","R1","CNTP"] and codes(V["S1"]["padri_possibili"])==["G","S2","S3","N","N1","N2","R","R1","CNTP"] and codes(V["CO2"]["padri_possibili"])==[]
      and codes(V["POT"]["contatori_possibili"])==["S1","S2","S3","N","N1","N2","R","R1","CNTP"] and cfg["collegamenti"]["zone"]==["Centrale termica","Piano 1","Piano 2"] and cfg["collegamenti"]["livelli_massimi"]==4,(V["G"]["padri_possibili"],cfg["collegamenti"]))
def req(code,**more):
    x=V[code];d={"nuovo":False,"codice":code,"nome":x["nome"],"indirizzo":x["indirizzo"],"valore":x["valore"],"tipo_di_misura":x["tipo_di_misura"],"unita":x["unita"],"tipo":x["tipo"],
        "intervallo_minimo_secondi":x["intervallo_minimo_secondi"],"intervallo_atteso_secondi":x["intervallo_atteso_secondi"],"soglie":[]};d.update(more);return d
prima_file=open(CFG,"rb").read()
s,j=post("/sensore",req("G",padre="S1"))
check("dalla pagina, un ciclo (G sotto S1): 400, campo «padre», la frase del file; nulla e' scritto",s==400 and j.get("campo")=="padre" and "un ciclo" in j.get("frase","") and open(CFG,"rb").read()==prima_file,(s,j))
s,j=post("/sensore",req("N",padre="PROVA-ENERGIA"))
check("dalla pagina, un padre finto per un sensore vero: 400, campo «padre»",s==400 and j.get("campo")=="padre" and "non entrano mai nell'albero dei sensori veri" in j.get("frase","") and open(CFG,"rb").read()==prima_file,(s,j))
s,j=post("/sensore",req("CO2",zona="x"*81))
check("dalla pagina, una zona troppo lunga: 400, campo «zona»",s==400 and j.get("campo")=="zona" and open(CFG,"rb").read()==prima_file,(s,j))
s,j=post("/sensore/togli",{"codice":"G"})
check("togliere G (principale di S1, S2, S3 e contatore di POT2): rifiutato con i nomi di chi lo usa; nulla e' scritto",s==400 and all(("«%s»"%x) in j.get("frase","") for x in ("S1","S2","S3","POT2")) and "prima togliere quel legame" in j.get("frase","") and open(CFG,"rb").read()==prima_file,(s,j))
s,j=post("/sensore",req("CO2",zona="  Piano 2  "))
check("dalla pagina, una zona: 200, scritta senza gli spazi ai capi, e lo stato la porta subito (senza riavvio)",s==200 and wait(lambda:{x["codice"]:x for x in api("/api/stato")[1]["sensori"]}["CO2"]["zona"]=="Piano 2",15) and json.load(open(CFG,encoding="utf-8"))["sensori"][12]["zona"]=="Piano 2",(s,j))
s,j=post("/sensore",req("N",padre="S1",resto_massimo_percento="12.5"))
check("dalla pagina, N sotto S1 con resto massimo 12.5: 200; l'albero ha N al livello 3 e i suoi sottocontatori al 4",s==200 and wait(lambda:[(x["codice"],x["livello"]) for x in api("/api/analisi/albero")[1]["contatori"]][:6]==[("G",1),("S1",2),("N",3),("N1",4),("N2",4),("S2",2)],15),(s,j,[(x["codice"],x["livello"]) for x in api("/api/analisi/albero")[1]["contatori"]]))
s,j=post("/sensore",req("R",padre="N1"))
check("dalla pagina, R sotto N1 sarebbe al livello 5 (con R1 al 6): 400, campo «padre», «al più 4 livelli»",s==400 and j.get("campo")=="padre" and "al più 4 livelli" in j.get("frase",""),(s,j))
s,b3=api("/api/analisi/bilancio?codice=S1&"+PAB)
# S1 is now a main counter too: 96.0 − N (240.0) = −144.0 on day A: far beyond the tolerance (0.5 + 2 % × 96.0 = 2.42)
check("un sottocontatore con figli ha il suo bilancio (S1 − N = −144 kWh, rilievo) e G usa ancora il totale di S1 (resto 12)",s==200 and b3["periodi"][0]["resto"]=="-144" and b3["periodi"][0]["tolleranza"]=="2.42" and [r["codice"] for r in b3["periodi"][0]["rilievi"]]==["SOTTOCONTATORI_SUPERANO"] and api("/api/analisi/bilancio?codice=G&"+PAB)[1]["periodi"][0]["resto"]=="12",b3 if s!=200 else b3["periodi"][0])
s,j=post("/sensore",req("N",padre="",resto_massimo_percento=""))
check("dalla pagina, legame tolto (campo vuoto): 200, il campo non resta nel file",s==200 and "padre" not in json.load(open(CFG,encoding="utf-8"))["sensori"][4] and "resto_massimo_percento" not in json.load(open(CFG,encoding="utf-8"))["sensori"][4],(s,j))
c=json.load(open(CFG,encoding="utf-8"));c["sensori"][8]["zona"]="Scritta a mano";write_conf(c)
check("file cambiato a mano (zona di R1): riletto a caldo, lo stato la porta",wait(lambda:{x["codice"]:x for x in api("/api/stato")[1]["sensori"]}["R1"]["zona"]=="Scritta a mano",20))
c["sensori"][0]["padre"]="S1";write_conf(c)
check("file cambiato a mano con un ciclo: resta in vigore la configurazione di prima e la pagina lo dice con la frase",wait(lambda:"un ciclo" in (api("/api/stato")[1].get("avviso_file") or ""),20) and api("/api/analisi/bilancio?codice=G&"+PAB)[1]["periodi"][0]["resto"]=="12",api("/api/stato")[1].get("avviso_file"))
del c["sensori"][0]["padre"];write_conf(c)
check("file corretto: l'avviso sparisce",wait(lambda:not api("/api/stato")[1].get("avviso_file"),20))
# 23.10 punto 3 (SP-3, ST-1) · the real route: the file names the main counter with spaces around the code (\" N2 \"): the program trims it as the validation does, so R1 IS under N2 and
# N2 cannot be taken away; the sentence is the intended one, not an error
c["sensori"][8]["padre"]=" N2 ";write_conf(c)
check("file con \"padre\": \" N2 \" (spazi): riletto a caldo, R1 e' sotto N2",wait(lambda:[x for x in api("/api/analisi/albero")[1]["contatori"] if x["codice"]=="R1"][0]["padre"]=="N2",20),[x for x in api("/api/analisi/albero")[1]["contatori"] if x["codice"]=="R1"])
prima_file=open(CFG,"rb").read()
s,j=post("/sensore/togli",{"codice":"N2"})
check("togliere N2 (padre di R1 scritto \" N2 \"): rifiutato con la frase prevista che nomina R1; nulla e' scritto",s==400 and "Questo sensore non si può togliere finché il sensore «R1» lo usa come contatore principale o come contatore dello stesso circuito" in j.get("frase","") and "prima togliere quel legame" in j.get("frase","") and open(CFG,"rb").read()==prima_file,(s,j))
c["sensori"][8]["padre"]="R";write_conf(c)
check("legame rimesso: R1 e' di nuovo sotto R",wait(lambda:[x for x in api("/api/analisi/albero")[1]["contatori"] if x["codice"]=="R1"][0]["padre"]=="R",20))
# 23.10 punti 5 e 10 · the zone from the page: «Senza zona» is reserved, no bidirectional or line-separator character; names like __proto__ are just names
prima_file=open(CFG,"rb").read()
for z in ("Senza zona","SENZA ZONA"):
    s,j=post("/sensore",req("CO2",zona=z))
    check("dalla pagina, la zona «%s»: 400, campo «zona», la frase dice che e' il nome del gruppo dei sensori senza zona; nulla e' scritto"%z,s==400 and j.get("campo")=="zona" and "è il nome del gruppo dei sensori senza zona" in j.get("frase","") and open(CFG,"rb").read()==prima_file,(s,j))
for ch in ("\u202e","\u2066","\u2069","\u2028","\u2029"):
    s,j=post("/sensore",req("CO2",zona="Piano"+ch+" 2"))
    check("dalla pagina, una zona con U+%04X: 400, campo «zona»"%ord(ch),s==400 and j.get("campo")=="zona" and "caratteri di controllo" in j.get("frase","") and open(CFG,"rb").read()==prima_file,(s,j))
for z in ("__proto__","constructor","toString"):
    s,j=post("/sensore",req("CO2",zona=z))
    check("dalla pagina, la zona «%s» e' un nome come gli altri: 200, e lo stato la porta"%z,s==200 and wait(lambda:{x["codice"]:x for x in api("/api/stato")[1]["sensori"]}["CO2"]["zona"]==z,15),(s,j))
s,j=post("/sensore",req("CO2",zona="Piano 2"))
check("zona rimessa a «Piano 2»",s==200 and wait(lambda:{x["codice"]:x for x in api("/api/stato")[1]["sensori"]}["CO2"]["zona"]=="Piano 2",15),(s,j))

sec("2.B · il rapporto: bilancio.csv (dati certi), bilancio_raffronto.csv e coerenza.csv (raffronto), ciascuno con la sua intestazione")
out=WORK+"/rapporto";rc,o=run(["--rapporto",out,"--da",GA,"--a",GB])
check("--rapporto: uscita 0, la frase nomina gli otto file di prima e i tre nuovi",rc==0 and "Scritti copertura.csv, superamenti.csv, escluse.csv, raffronto.csv, totali.csv, totali_esclusi.csv, totali_raffronto.csv, eventi.csv, bilancio.csv, bilancio_raffronto.csv, coerenza.csv" in o,(rc,o))
def csv(name):
    txt=open(out+"/"+name,encoding="utf-8").read();lines=txt.split("\n");head=[l for l in lines if l.startswith("#")];body=[l for l in lines if l and not l.startswith("#")]
    cols=body[0].split(";");return head,[dict(zip(cols,l.split(";"))) for l in body[1:]],txt
head,rows,txt=csv("bilancio.csv")
check("bilancio.csv: famiglia «dati certi», metodo bilancio v1 su totali v1 e albero v1, versione, periodo, la regola del resto",
      any(l.startswith("# Famiglia: dati certi.") for l in head) and any("bilancio v1" in l and "totali v1" in l and "albero v1" in l and l.rstrip().rstrip('"').endswith("versione del programma: 0.4.44.24") for l in head) and any("Periodo: dal "+GA+" al "+GB in l for l in head) and any("non si calcola mai da dati parziali" in l for l in head),head)
def riga(princ,periodo,tipo,codice="",passo="giorno"):
    x=[r for r in rows if r["principale"]==princ and r["periodo"]==periodo and r["riga"]==tipo and r["passo"]==passo and (codice=="" or r["codice"]==codice)];return x[0] if len(x)==1 else None
ra=riga("G",GA,"resto");rb_=riga("G",GB,"resto");rn=riga("N",GA,"resto")
check("bilancio.csv, G giorno A: principale 240, S1 96 (40.0 %), resto 12 (5.0 %), tolleranza 5.3, rilievo RESTO_ALTO",
      riga("G",GA,"principale")["consumo"]=="240" and riga("G",GA,"sottocontatore","S1")["consumo"]=="96" and riga("G",GA,"sottocontatore","S1")["quota_del_principale_pct"]=="40.0" and ra["consumo"]=="12" and ra["quota_del_principale_pct"]=="5.0" and ra["tolleranza"]=="5.3" and ra["rilievi"]=="RESTO_ALTO" and ra["stato"]=="calcolabile",ra)
check("bilancio.csv, G giorno B: resto «non calcolabile», causa S2; S2 «parziale» 33; mai uno zero",rb_["consumo"]=="non calcolabile" and rb_["stato"]=="non calcolabile" and rb_["causa"]=="S2" and rb_["quota_del_principale_pct"]=="non calcolabile" and riga("G",GB,"sottocontatore","S2")["stato"]=="parziale" and riga("G",GB,"sottocontatore","S2")["consumo"]=="33",rb_)
check("bilancio.csv, N giorno A: resto -7.2 (un numero, non una formula), rilievo SOTTOCONTATORI_SUPERANO",rn["consumo"]=="-7.2" and rn["rilievi"]=="SOTTOCONTATORI_SUPERANO" and ";-7.2;" in txt and "'-7.2" not in txt,rn)
check("bilancio.csv ha anche i mesi interi",any(r["passo"]=="mese" and re.fullmatch(r"\d{4}-\d\d",r["periodo"]) for r in rows))
head,rows2,_=csv("bilancio_raffronto.csv")
x=[r for r in rows2 if r["principale"]=="R" and r["periodo"]==GA and r["misura"]=="resto" and r["passo"]=="giorno"]
check("bilancio_raffronto.csv: famiglia «raffronto» con la sua regola; R giorno A: 174 / 121 / -53",any(l.startswith("# Famiglia: raffronto. Regola del raffronto") for l in head) and any("raffronto v1" in l and "bilancio v1" in l for l in head) and len(x)==1 and (x[0]["solo_valide"],x[0]["tutte_le_letture"],x[0]["effetto_delle_escluse"])==("174","121","-53"),x)
head,rows3,_=csv("coerenza.csv")
def cr(p,periodo):
    x=[r for r in rows3 if r["potenza"]==p and r["periodo"]==periodo and r["passo"]=="giorno"];return x[0] if len(x)==1 else None
check("coerenza.csv: famiglia «raffronto», metodo coerenza v1, la regola; POT giorno A «coerenti» (34.3 / 34.5 / -0.2 / -0.6 / 100.0 / 4.8 / 1.856), giorno B «da controllare», POT2 «non calcolabile» (parziale: 20)",
      any(l.startswith("# Famiglia: raffronto.") for l in head) and any("coerenza v1" in l for l in head) and any("un buco non si attraversa" in l for l in head)
      and [cr("POT",GA)[k] for k in ("esito","energia_dalla_potenza_kwh","energia_dal_contatore_kwh","differenza_kwh","differenza_pct","copertura_potenza_pct","tolleranza_pct","tolleranza_kwh")]==["coerenti","34.3","34.5","-0.2","-0.6","100.0","4.8","1.856"]
      and cr("POT",GB)["esito"]=="da controllare" and cr("POT2",GA)["esito"]=="non calcolabile" and cr("POT2",GA)["energia_dalla_potenza_kwh"]=="parziale: 20" and cr("POT2",GA)["differenza_kwh"]=="non calcolabile",(cr("POT",GA),cr("POT2",GA)))
s,h,bz=http("GET","/pagina/rapporto?da=%s&a=%s"%(GA,GB))
nomi=zipfile.ZipFile(io.BytesIO(bz)).namelist() if s==200 else []
check("«Scarica il rapporto»: lo zip ha gli otto file di prima e i tre nuovi, nello stesso ordine",s==200 and nomi==["copertura.csv","superamenti.csv","escluse.csv","raffronto.csv","totali.csv","totali_esclusi.csv","totali_raffronto.csv","eventi.csv","bilancio.csv","bilancio_raffronto.csv","coerenza.csv","istantanea.json"],(s,nomi))   # v0.4.43.1: the zip also holds istantanea.json (identity «istantanea v2»), always last
# the same archive read with a configuration WITHOUT links (the one of part 0, in a file of its own): the report is the one of before
open(WORK+"/vecchia.json","w",encoding="utf-8").write(json.dumps(vecchia,ensure_ascii=False,indent=2));os.makedirs(WORK+"/rapporto_vecchio")
rc,o=run(["--rapporto",WORK+"/rapporto_vecchio","--da",GA,"--a",GB],dict(env,RACCOGLITORE_CONFIG=WORK+"/vecchia.json"))
check("il rapporto di una configurazione senza legami ha gli stessi otto file di prima, piu' istantanea.json (nessun bilancio.csv, nessun coerenza.csv)",
      rc==0 and sorted(os.listdir(WORK+"/rapporto_vecchio"))==sorted(["copertura.csv","superamenti.csv","escluse.csv","raffronto.csv","totali.csv","totali_esclusi.csv","totali_raffronto.csv","eventi.csv","istantanea.json"]) and "bilancio" not in o and "coerenza" not in o,(rc,o,os.listdir(WORK+"/rapporto_vecchio")))
check("il rapporto non ha cambiato nessuna lettura",impronta()==PRIMA)

sec("2.C · GET /api/letture invariato")
s,l=api("/api/letture?limite=3")
check("GET /api/letture: gli stessi quattro campi e, per lettura, gli stessi campi di prima (nessuna zona, nessun padre)",s==200 and set(l)=={"letture","ultimo_id","altre","archivio_id"} and len(l["letture"])==3
      and set(l["letture"][0])=={"id","indirizzo","valore_chiave","osservata_utc","valore","qualita","motivo","ora_fonte"},l["letture"][0] if s==200 else l)

# ============================================================ 3 · the invented sensors
sec("2.D · 23.10 punto 1 (SP-1): un contatore che comincia a meta' giornata rende il periodo «non calcolabile»; la coerenza uguale")
# Q (main) +10.0 an hour over both days (240.0 each); Q1 (child of Q) +4.0 an hour but its first reading is at 12:00 of day A (k = 12): on day A it has 12 increments = 48.0 with 100 % coverage of ITS
# useful period (it began at noon): before the correction the balance of day A said rest 192.0 = 80 %. On day B it is whole: 24 × 4.0 = 96.0, rest 144.0 = 60.0 %.
# QP (power, T = 3600) 10 kW all day against Q1: day A power 240.0 vs counter 48.0 (not computable: begins late); day B 240.0 vs 96.0 → «da controllare».
c=json.load(open(CFG,encoding="utf-8"));c["sensori"]+= [S("Q"),S("Q1",padre="Q"),S("QP","kW","INSTANT",3600,contatore_associato="Q1")];write_conf(c)
check("file con Q, Q1 (sotto Q) e QP: riletto a caldo",wait(lambda:any(x["codice"]=="Q1" for x in api("/api/analisi/albero")[1]["contatori"]),20))
m2=[msg("Q",MA+H(k),10.0*k) for k in range(49)]+[msg("Q1",MA+H(k),4.0*(k-12)) for k in range(12,49)]+[msg("QP",MA+H(k),10.0) for k in range(49)]
publish(m2)
check("le %d letture nuove sono nell'archivio"%len(m2),wait(lambda:sql("select count(*) from letture where codice in ('Q','Q1','QP')")[0][0]==len(m2),60),sql("select codice,count(*) from letture group by 1"))
s,bq=api("/api/analisi/bilancio?codice=Q&"+PAB);PQ=bq["periodi"] if s==200 else [{}]*2
# v0.4.42 (correction cycle 1, SP-1): «totali v1» of Q1 alone still says 48 kWh and 100 % (it does not change); what the BALANCE shows for the voice of Q1 is «non calcolabile» with the cause: no number, no coverage
check("giorno A: il bilancio e' «non calcolabile» e la voce di Q1 anche: causa Q1, nessun totale e nessuna copertura (mai 48 kWh con il 100 %%), la frase dice «ha letture solo dalle 12:00 del %s»; nessun resto, nessuna quota"%DA.strftime("%d.%m.%Y"),
      s==200 and PQ[0]["calcolabile"] is False and [x["codice"] for x in PQ[0]["cause"]]==["Q1"] and ("il contatore «Q1» ha letture solo dalle 12:00 del %s: non copre tutto il periodo"%DA.strftime("%d.%m.%Y")) in PQ[0]["motivo"]
      and PQ[0]["resto"] is None and PQ[0]["quota_pct"] is None and PQ[0]["rilievi"]==[] and PQ[0]["sottocontatori"][0]["calcolabile"] is False and PQ[0]["sottocontatori"][0]["totale"] is None and PQ[0]["sottocontatori"][0]["copertura_pct"] is None
      and PQ[0]["sottocontatori"][0]["motivo"]==("il contatore «Q1» ha letture solo dalle 12:00 del %s: non copre tutto il periodo"%DA.strftime("%d.%m.%Y")) and PQ[0]["principale"]["calcolabile"] is True and PQ[0]["principale"]["totale"]=="240",PQ[0])
s,tq=api("/api/analisi/totali?codice=Q1&"+PAB+"&passo=giorno")
check("giorno A: i totali di Q1 da solo restano quelli di prima (48 kWh, copertura 100 % sul suo periodo utile: «totali v1» non cambia)",s==200 and tq["periodi"][0]["totale"]=="48" and tq["periodi"][0]["copertura_pct"]==100,tq["periodi"][0] if s==200 else (s,tq))
check("giorno A: nessun «192» (l'80 % di prima) in tutta la risposta",not re.search(r'"192(\.0)?"',json.dumps(PQ[0])),json.dumps(PQ[0])[:300])
check("giorno B: tutti coprono il giorno intero: principale 240, Q1 96, resto 144 kWh = 60.0 %",PQ[1].get("calcolabile") is True and PQ[1]["principale"]["totale"]=="240" and PQ[1]["sottocontatori"][0]["totale"]=="96" and PQ[1]["resto"]=="144" and PQ[1]["quota_pct"]==60.0,PQ[1])
s,cq=api("/api/analisi/coerenza?codice=QP&"+PAB);CQ=cq["periodi"] if s==200 else [{}]*2
check("coerenza giorno A: «non calcolabile», la frase dice che il contatore dello stesso circuito ha letture solo dalle 12:00; energia dalla potenza 240 scritta, nessuna differenza",
      s==200 and CQ[0]["esito"]=="NON_CALCOLABILE" and "il contatore dello stesso circuito ha letture solo dalle 12:00 del %s"%DA.strftime("%d.%m.%Y") in CQ[0]["motivo"] and CQ[0]["energia_potenza"]=="240" and CQ[0]["energia_contatore"] is None and CQ[0]["differenza"] is None,CQ[0])
check("coerenza giorno B: 240 contro 96 kWh, «da controllare»",CQ[1]["esito"]=="DA_CONTROLLARE" and CQ[1]["energia_potenza"]=="240" and CQ[1]["energia_contatore"]=="96" and CQ[1]["differenza"]=="144",CQ[1])
s,h,bz=http("GET","/pagina/rapporto?da=%s&a=%s"%(GA,GB));zq=zipfile.ZipFile(io.BytesIO(bz)) if s==200 else None
bq_csv=zq.read("bilancio.csv").decode("utf-8") if zq else ""
check("bilancio.csv: Q giorno A «non calcolabile» con la causa Q1 e la frase; giorno B 144",s==200 and any(l.startswith("Q;") and ";"+GA+";resto;" in l and "non calcolabile" in l and "Q1" in l and "ha letture solo dalle 12:00" in l for l in bq_csv.splitlines()) and any(l.startswith("Q;") and ";"+GB+";resto;" in l and ";144;" in l for l in bq_csv.splitlines()),bq_csv[-800:])
check("nessuna lettura e' cambiata",sql("select count(*) from letture where codice not in ('Q','Q1','QP')")[0][0]==n_atteso)

sec("3.A · sensori finti: sette, in un archivio separato; albero, bilancio, finestra del 12 %, coerenza")
token()
veri_prima=sql("select count(*),max(id) from letture");cfg_prima=open(CFG,"rb").read()
s,h,b=http("POST","/pagina/configurazione/sensori-finti/avvia",body={},headers=dict(PAGE,**{"Content-Type":"application/json","X-Gettone":TOKEN}));j=json.loads(b)
check("«Prova con sensori finti»: 200, sette sensori di prova",s==200 and j["sensori_di_prova"]["attivi"] is True and j["sensori_di_prova"]["sensori"]==7,(s,j))
pj=json.load(open(DATA+"/prova.json",encoding="utf-8"))
check("prova.json dichiara il metodo «sensori finti v4» (21 giorni di passato; lo stesso piccolo ufficio di v3)",pj.get("metodo")=="sensori finti v4" and pj.get("seme")==4040,pj)
n=dict(sql("select codice,count(*) from letture where osservata_utc<? and substr(osservata_utc,18,2)='00' group by 1",(pj["creati_utc"],),db=PDB))
# the past of 21 days (v4): one reading a minute (30'240; the power 29'820 for its hole of 20 minutes a day) and, for the three sub-counters, one every 5 minutes (6'048): 138'684 in all
PASSATO21={"PROVA-CO2":30240,"PROVA-TEMPERATURA":30240,"PROVA-ENERGIA":30240,"PROVA-POTENZA":29820,"PROVA-ENERGIA-CLIMA":6048,"PROVA-ENERGIA-LUCI":6048,"PROVA-ENERGIA-PRESE":6048}
check("passato di 21 giorni: 30'240 letture per i quattro sensori di prima (29'820 la potenza), 6'048 per ogni sottocontatore: 138'684 in tutto",n==PASSATO21 and sum(n.values())==138684,n)
check("l'archivio vero e sensori.json non sono cambiati; nessuna lettura PROVA- nell'archivio vero",sql("select count(*),max(id) from letture")==veri_prima and open(CFG,"rb").read()==cfg_prima and sql("select count(*) from letture where codice like 'PROVA-%'")[0][0]==0)
s,al=pagina("/pagina/analisi/albero");FN=[x for x in al["contatori"] if x["finto"]]
check("la pagina vede i due insiemi di alberi, mai mescolati: i veri con padri veri, i finti con padri finti; «dati_inventati»",
      s==200 and "dati_inventati" in al and [(x["codice"],x["livello"],x["padre"]) for x in FN]==[("PROVA-ENERGIA",1,None),("PROVA-ENERGIA-CLIMA",2,"PROVA-ENERGIA"),("PROVA-ENERGIA-LUCI",2,"PROVA-ENERGIA"),("PROVA-ENERGIA-PRESE",2,"PROVA-ENERGIA")]
      and all((x["padre"] or "").startswith("PROVA-")==False for x in al["contatori"] if not x["finto"]) and [c["potenza"]["codice"] for c in al["coppie"] if c["finto"]]==["PROVA-POTENZA"],al if s!=200 else FN)
s1,a1=api("/api/analisi/albero");s2,a2=api("/api/analisi/albero?finti=si")
check("/api/analisi/albero: senza «finti=si» i sensori finti non esistono; con, ci sono e la risposta lo dice",s1==200 and all(not x["finto"] for x in a1["contatori"]) and "dati_inventati" not in a1 and all(not c["finto"] for c in a1["coppie"]) and s2==200 and any(x["finto"] for x in a2["contatori"]) and "dati_inventati" in a2)
ORA=datetime.datetime.now(UTC);PF=q(da=iso(ORA-H(48)),a=iso(ORA))
check("bilancio e coerenza di un sensore finto sotto /api: 404 senza «finti=si», 200 con",api("/api/analisi/bilancio?codice=PROVA-ENERGIA&"+PF)[0]==404 and api("/api/analisi/coerenza?codice=PROVA-POTENZA&"+PF)[0]==404 and api("/api/analisi/bilancio?finti=si&codice=PROVA-ENERGIA&"+PF)[0]==200 and api("/api/analisi/coerenza?finti=si&codice=PROVA-POTENZA&"+PF)[0]==200)
s,fb=pagina("/pagina/analisi/bilancio?codice=PROVA-ENERGIA&"+PF)
calc=[p for p in fb["periodi"] if p["calcolabile"]] if s==200 else []
check("bilancio dei sensori finti: almeno un giorno calcolabile, segnato «dati_inventati», tre sottocontatori",s==200 and "dati_inventati" in fb and fb["finto"] is True and len(calc)>=1 and [x["codice"] for x in fb["sottocontatori"]]==["PROVA-ENERGIA-CLIMA","PROVA-ENERGIA-LUCI","PROVA-ENERGIA-PRESE"],fb if s!=200 else [p["motivo"] for p in fb["periodi"]])
def f3(x):return round(float(x)*1000)
OGGI=ORA.astimezone(ZoneInfo("Europe/Zurich")).strftime("%Y-%m-%d")   # v0.4.43.1: «today» is the day of the instant ORA the periods were asked at (not a second reading of the clock, which could be past midnight)
# whole days: the quota is 4.5-12 %; «today» is only a part of a day (it may be a few minutes of night load): only the arithmetic and the sign are asked of it, never a share that depends on the hour
check("in ogni giorno calcolabile: resto = principale − somma dei tre sottocontatori (al millesimo), mai negativo; nei giorni interi la quota e' fra 4.5 % e 12 %",
      all(f3(p["resto"])==f3(p["principale"]["totale"])-sum(f3(x["totale"]) for x in p["sottocontatori"]) and f3(p["resto"])>=0 and (p["periodo"]==OGGI or 4.5<=p["quota_pct"]<=12) and p["rilievi"]==[] for p in calc),[(p["periodo"],p["resto"],p["quota_pct"]) for p in calc])
# the quota is 4.5-12 % over a whole day; "today" up to the early morning is the night load only (lower bound 3 %)
# 23.10 punto 1 (v4: 21 days of past): the last days are all covered from their start, so they are computable; «oggi» is a part of a day. Every computable day is, by hand, an office of tens of kWh: a whole
# day is about 173 kWh (72.0 + 12.0 × 8.45 × f)
for p in calc:
    intero=p["periodo"]!=OGGI
    check("giorno %s calcolabile: i contatori coprono tutto il periodo e il consumo e' quello di un piccolo ufficio (qualche kWh nelle prime ore, fino a circa 173 kWh in un giorno intero)"%p["periodo"],
          (p["copertura_minima_pct"]>=95 or not intero) and (150<float(p["principale"]["totale"])<200 if intero else 0<=float(p["principale"]["totale"])<200),p)
creati0=datetime.datetime.strptime(pj["creati_utc"],"%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC)
inizio=creati0-H(24*21)                                  # the first instant of the invented past
g21=inizio.astimezone(ZH).replace(hour=0,minute=0,second=0,microsecond=0)   # Swiss midnight of the day that holds it
mz=lambda d:d.astimezone(UTC)
PF2=q(da=iso(mz(g21-datetime.timedelta(days=1))),a=iso(mz(g21+datetime.timedelta(days=1))))
s2,fb2=pagina("/pagina/analisi/bilancio?codice=PROVA-ENERGIA&"+PF2)
pp=fb2["periodi"] if s2==200 else []
ritardo=(inizio-g21.astimezone(UTC)).total_seconds()   # seconds from the Swiss midnight to the first reading of the past
check("il giorno prima del passato non ha letture: «non calcolabile», nessun resto, la causa dice che i contatori non sono calcolabili (mai uno zero)",len(pp)==2 and pp[0]["calcolabile"] is False and pp[0]["resto"] is None and pp[0]["cause"] and pp[0]["principale"]["totale"] is None,pp[:1])
if ritardo>600:
    check("il giorno in cui il passato comincia a meta' giornata (alle %s ora svizzera) e' «non calcolabile»: dice quale contatore comincia tardi e da quando; il principale e i sottocontatori NON sono mostrati con un numero e un 100 %%"%inizio.astimezone(ZH).strftime("%H:%M"),
          len(pp)==2 and pp[1]["calcolabile"] is False and pp[1]["resto"] is None and "ha letture solo dalle" in pp[1]["motivo"] and "non copre tutto il periodo" in pp[1]["motivo"]
          and all(v["calcolabile"] is False and v["totale"] is None and v["copertura_pct"] is None and "ha letture solo dalle" in v["motivo"] for v in [pp[1]["principale"]]+pp[1]["sottocontatori"]),pp[1:] )
else:
    check("(la creazione e' stata subito dopo la mezzanotte svizzera: il giorno puo' essere intero o in ritardo, ma mai un numero con un 100 %% per un contatore in ritardo)",
          len(pp)==2 and all((v["calcolabile"] is True) or (v["totale"] is None and v["copertura_pct"] is None) for v in [pp[1]["principale"]]+pp[1]["sottocontatori"]),pp[1:])
info("giorni: "+", ".join("%s %s"%(p["periodo"],("%.1f %%"%p["quota_pct"]) if p["calcolabile"] else "non calcolabile") for p in fb["periodi"]))
# the deliberate rest is 0.05/1.05 = 4.76 % of the main counter; the window of «clima» (13:00–15:59 solar = 12:00–14:59 UTC) adds to it: a whole day about 6.1 %. When the computable day
# (up to now) already contains the whole window, its share is at least 5.5 % (without the oddity it would be 4.8 %)
for p in calc:
    giorno=datetime.datetime.strptime(p["periodo"],"%Y-%m-%d").date();w1=datetime.datetime(giorno.year,giorno.month,giorno.day,15,tzinfo=UTC)
    if w1<=ORA:check("giorno %s: la finestra del 12 %% e' tutta nel giorno: quota del resto almeno 5.5 %% (%.1f %%)"%(p["periodo"],p["quota_pct"]),p["quota_pct"]>=5.5,p)
s,fc=pagina("/pagina/analisi/coerenza?codice=PROVA-POTENZA&"+PF)
check("coerenza dei sensori finti: famiglia RAFFRONTO, «dati_inventati», ogni giorno con uno dei tre esiti e, se calcolabile, la sua tolleranza",
      s==200 and "dati_inventati" in fc and fc["famiglia"]=="RAFFRONTO" and all(p["esito"] in ("COERENTI","DA_CONTROLLARE","NON_CALCOLABILE") and (p["esito"]=="NON_CALCOLABILE" or (p["tolleranza"] is not None and p["differenza"] is not None)) for p in fc["periodi"]),fc)
# the hour of disagreement (10:00–10:59 solar = 09:00–09:59 UTC of an even day of the month): when it lies whole inside the part of a day that has readings, that day is «da controllare»
creati=datetime.datetime.strptime(pj["creati_utc"],"%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC)
for p in fc["periodi"] if s==200 else []:
    giorno=datetime.datetime.strptime(p["periodo"],"%Y-%m-%d").date();w0=datetime.datetime(giorno.year,giorno.month,giorno.day,9,tzinfo=UTC);w1=w0+H(1)
    dentro=giorno.day%2==0 and creati-H(24*21)<=w0 and w1<=ORA
    if p["esito"]!="NON_CALCOLABILE":
        check("giorno %s (%s, ora di disaccordo %s): «%s»"%(p["periodo"],"pari" if giorno.day%2==0 else "dispari","dentro le letture" if dentro else "non nelle letture","da controllare" if dentro else "coerenti"),p["esito"]==("DA_CONTROLLARE" if dentro else "COERENTI"),p)
s,st=pagina("/pagina/stato");ZF={x["codice"]:x["zona"] for x in st["sensori"] if x["finto"]}
check("i sette sensori finti hanno una zona (tre zone, ciascuna dice che e' finta)",len(ZF)==7 and len(set(ZF.values()))==3 and all("(fint" in z for z in ZF.values()),ZF)
s,l=api("/api/letture?limite=1000")
check("GET /api/letture non restituisce mai una lettura inventata",s==200 and len(l["letture"])==1000 and all(not x["indirizzo"].startswith("prova/") for x in l["letture"]) and b"prova/" not in json.dumps(l).encode() and http("GET","/api/letture?finti=si&limite=5",headers={"X-Chiave":KEY})[2].find(b"prova/")<0)
s,h,bz=http("GET","/pagina/rapporto?finti=si&da=%s&a=%s"%((ORA-H(24)).astimezone(ZH).strftime("%Y-%m-%d"),ORA.astimezone(ZH).strftime("%Y-%m-%d")))
z=zipfile.ZipFile(io.BytesIO(bz)) if s==200 else None
check("il rapporto dei sensori finti (a parte) ha FINTO_bilancio.csv, FINTO_bilancio_raffronto.csv e FINTO_coerenza.csv, ciascuno con la riga «DATI INVENTATI»",
      s==200 and all(("FINTO_"+x) in z.namelist() and z.read("FINTO_"+x).decode("utf-8").startswith("# DATI INVENTATI: sensori di prova") for x in ("bilancio.csv","bilancio_raffronto.csv","coerenza.csv")) and b"PROVA-ENERGIA-CLIMA" in z.read("FINTO_bilancio.csv"),(s,z.namelist() if z else None))
s,h,bz=http("GET","/pagina/rapporto?da=%s&a=%s"%(GA,GB));z=zipfile.ZipFile(io.BytesIO(bz))
check("il rapporto vero non contiene nessun sensore finto, nemmeno nel bilancio",all(b"PROVA-" not in z.read(x) for x in z.namelist()))

sec("3.B · un archivio finto di una versione precedente viene rifatto all'avvio; quello vero mai")
stop()
pj["metodo"]="sensori finti v2";open(DATA+"/prova.json","w",encoding="utf-8").write(json.dumps(pj,indent=2)+"\n")
vero_prima=sql("select count(*),max(id),sum(valore_milli) from letture");cfg_prima=open(CFG,"rb").read()
logf.flush();pos=os.path.getsize(LOG)
start();check("il programma riparte",wait(up,40))
pj2=json.load(open(DATA+"/prova.json",encoding="utf-8"))
check("prova.json di un metodo precedente (v2, la prima 0.4.41): l'archivio finto e' rifatto (metodo v4, nuova data di creazione), i sensori finti sono attivi (7)",
      wait(lambda:api("/api/stato")[1]["sensori_di_prova"]["attivi"] is True,20) and pj2["metodo"]=="sensori finti v4" and pj2["creati_utc"]>pj["creati_utc"] and api("/api/stato")[1]["sensori_di_prova"]["sensori"]==7,pj2)
n2=dict(sql("select codice,count(*) from letture where osservata_utc<? and substr(osservata_utc,18,2)='00' group by 1",(pj2["creati_utc"],),db=PDB))
check("l'archivio finto rifatto ha di nuovo il passato di 21 giorni (138'684 letture) e nulla di piu' vecchio",n2==PASSATO21 and sql("select min(osservata_utc) from letture",db=PDB)[0][0]>=iso(datetime.datetime.strptime(pj2["creati_utc"],"%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC)-H(24*21)),n2)
check("l'archivio vero e sensori.json non sono stati toccati dal rifacimento",sql("select count(*),max(id),sum(valore_milli) from letture")==vero_prima and open(CFG,"rb").read()==cfg_prima)
logf.flush();nuovo=open(LOG,"rb").read()[pos:].decode("utf-8","replace")
check("il registro del programma dice che l'archivio finto e' stato rifatto e che quello vero non e' toccato",re.search(r"older method.*rebuilt.*real archive is not touched",nuovo,re.S) is not None,nuovo[-600:])

sec("3.C · rimozione: nulla di inventato resta")
token()
s,h,b=http("POST","/pagina/configurazione/sensori-finti/togli",body={"conferma":True},headers=dict(PAGE,**{"Content-Type":"application/json","X-Gettone":TOKEN}))
check("«Togli i sensori finti»: 200",s==200,(s,b[:200]))
check("nessun file dei sensori finti resta; i file veri ci sono",not [f for f in os.listdir(DATA) if f.startswith("prova")] and os.path.exists(DB) and os.path.exists(CFG),os.listdir(DATA))
s,al=pagina("/pagina/analisi/albero")
check("dopo la rimozione l'albero ha solo i contatori veri, nessuna coppia finta, nessun «dati_inventati»; bilancio di PROVA-ENERGIA: 404",s==200 and all(not x["finto"] for x in al["contatori"]) and all(not c["finto"] for c in al["coppie"]) and "dati_inventati" not in al and pagina("/pagina/analisi/bilancio?codice=PROVA-ENERGIA&"+PF)[0]==404)
check("i numeri dei sensori veri sono quelli di prima (resto di G nel giorno A: 12 kWh)",api("/api/analisi/bilancio?codice=G&"+PAB)[1]["periodi"][0]["resto"]=="12" and sql("select count(*),max(id),sum(valore_milli) from letture")==vero_prima)

sec("3.D · 23.10 punto 4 (SP-4): il rifacimento dell'archivio finto che fallisce lo dice e non mostra i sensori finti attivi")
stop()
assert not [f for f in os.listdir(DATA) if f.startswith("prova")],os.listdir(DATA)
open(DATA+"/prova.json","w",encoding="utf-8").write(json.dumps({"metodo":"sensori finti v2","attivi":True,"seme":4040,"creati_utc":"2026-12-04T10:00:30Z","origine_utc":"2026-12-02T23:00:00Z"}))
os.makedirs(DATA+"/prova_modello.csv")   # a directory where the invented model file must be written: the new start cannot write it and fails
vero_prima=sql("select count(*),max(id),sum(valore_milli) from letture");cfg_prima=open(CFG,"rb").read()
logf.flush();pos=os.path.getsize(LOG)
start();check("il programma riparte anche se il rifacimento fallisce",wait(up,40))
st=api("/api/stato")[1]["sensori_di_prova"]
check("i sensori finti NON risultano attivi e la pagina dice che non si sono potuti rifare",st["attivi"] is False and "non si sono potuti rifare" in (st.get("avviso") or ""),st)
logf.flush();nuovo=open(LOG,"rb").read()[pos:].decode("utf-8","replace")
check("il registro dice che il rifacimento e' FALLITO e perche', e non dice «rebuilt»",re.search(r"could NOT be rebuilt",nuovo) is not None and "rebuilding FAILED" in nuovo and not re.search(r"their archive was rebuilt",nuovo),nuovo[-700:])
check("l'archivio vero e sensori.json non sono stati toccati",sql("select count(*),max(id),sum(valore_milli) from letture")==vero_prima and open(CFG,"rb").read()==cfg_prima)
stop();shutil.rmtree(DATA+"/prova_modello.csv")
for f in os.listdir(DATA):
    if f.startswith("prova"): os.remove(DATA+"/"+f)

stop()
ll=open(LOG,"rb").read().decode("utf-8","replace")
check("nessuna eccezione non gestita nel log",not re.search(r"Unhandled exception|fail: |Exception:|   at Swiss",re.sub(r"[^\n]*fail: Raccoglitore\[0\] The INVENTED sensors on the disk[^\n]*could NOT be rebuilt[^\n]*","",ll)),[l for l in ll.splitlines() if re.search(r"Unhandled|fail:|Exception:",l)][:5])
check("la chiave non e' nel log",KEY not in ll)
broker.stop()
print("\nTOTALE: %d controlli, %d riusciti, %d FAIL"%(ok+fail,ok,fail))
sys.exit(1 if fail else 0)
