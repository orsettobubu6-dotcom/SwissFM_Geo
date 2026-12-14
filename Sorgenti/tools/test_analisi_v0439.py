# v0.4.39 - "Contatori, totali, freschezza, soglie con durata, grafici" (docs/designs/analisi-telemetria.md, sezione 21) del Raccoglitore, end to end: il programma costruito
# come processo vero (`dotnet <dll>`), un broker MQTT vero (amqtt, porta 18885), l'interfaccia HTTP sulla porta 18766 CON la chiave (le porte vietate non si usano mai),
# RACCOGLITORE_SENZA_BROWSER=1 sempre. Le letture hanno l'ora del sensore, scelta qui, in giorni svizzeri gia' finiti: i numeri attesi sono calcolati A MANO nei commenti.
#   21.1 contatore con un buco, un salto fuori limite e un azzeramento (l'esempio A del disegno): che cosa dice l'arrivo, che cosa dicono i dati certi e il raffronto;
#   21.2 il limite orario (dal file e dalla pagina), con la validazione del file;
#   21.3 GET /api/analisi/totali per giorno e per mese (contatori; minimo, media e massimo per gli altri), sotto il 50 % «non calcolabile»; aumento a cavallo della mezzanotte;
#   21.4 la freschezza di ogni sensore in GET /api/stato, d'accordo con «trasmette / muto / mai»;
#   21.5 eventi (pausa) accanto agli episodi, silenzi; GET /api/analisi/silenzio;
#   21.6 GET /api/serie?punti=…: ridotta, primo, ultimo e picco tenuti, il buco resta un buco; senza «punti» come prima;
#   il rapporto (--rapporto e lo zip della pagina) con i quattro file nuovi e la loro famiglia; una configurazione di prima resta valida; GET /api/letture non cambia;
#   nessuna lettura dell'archivio viene cambiata da un'analisi.
# Uso (serve un Raccoglitore Release costruito, `pip install amqtt paho-mqtt`):
#   python3 tools/test_analisi_v0439.py <radice del repository> <cartella di lavoro vuota>
# Esce con 1 se un controllo fallisce.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import http.client as _hc
import os,sys,time,subprocess,json,shutil,sqlite3,re,datetime,signal,threading,asyncio,zipfile,io,hashlib,urllib.parse
from zoneinfo import ZoneInfo
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2])
DLL=ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK+"/data")
CFG=WORK+"/data/sensori.json";DB=WORK+"/data/sensori.sqlite";LOG=WORK+"/raccoglitore.log"
MQTT_PORT=18885;HTTP_PORT=18766
HOSTP="127.0.0.1:%d"%HTTP_PORT
KEY="chiave-di-prova-0439-abcdefghijklmnop"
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
def sql(qq,a=()):
    c=sqlite3.connect(DB,timeout=60)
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
TOKEN=None
def post(path,body):
    s,h,b=http("POST","/pagina/configurazione"+path,body=body,headers={"Origin":"http://"+HOSTP,"Sec-Fetch-Site":"same-origin","Content-Type":"application/json","X-Gettone":TOKEN})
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
def msg(topic,dt,v):return (topic,json.dumps({"v":v,"ts":iso(dt)}))

# ---------------- the days: whole Swiss days that are over, each 24 hours long (a day of the change of the clock is tried by the contract checks, with fixed dates) ----------------
NOW=datetime.datetime.now(UTC).replace(microsecond=0)
def midnight(day):return datetime.datetime(day.year,day.month,day.day,tzinfo=ZH).astimezone(UTC)
today=NOW.astimezone(ZH).date()
back=3
while (midnight(today-datetime.timedelta(days=back-1))-midnight(today-datetime.timedelta(days=back))!=H(24)
       or midnight(today-datetime.timedelta(days=back-2))-midnight(today-datetime.timedelta(days=back-1))!=H(24)):back+=1
DA=today-datetime.timedelta(days=back);DB_=today-datetime.timedelta(days=back-1);DC=today-datetime.timedelta(days=back-2)   # day A, day B, and the day after (C)
MA=midnight(DA);MB=midnight(DB_);MC=midnight(DC)
GA=DA.strftime("%Y-%m-%d");GB=DB_.strftime("%Y-%m-%d")
info("giorno A = %s (da %s UTC), giorno B = %s; adesso %s"%(GA,iso(MA),GB,iso(NOW)))
assert NOW-MA<datetime.timedelta(days=6,hours=20),"the days must be inside the 7 days in which the clock of a sensor is believed"

def conf(extra_cnt=None,pausa=30):
    cnt={"codice":"CNT","nome":"Contatore di energia","indirizzo":"edificio/cnt","valore":"v","unita":"kWh","tipo":"CUMULATIVE","intervallo_minimo_secondi":1,"intervallo_atteso_secondi":3600,"limite_orario_max":20}
    if extra_cnt is not None:cnt.update(extra_cnt)
    soglia={"codice":"CO2-1000","nome":"CO₂ sopra 1000 ppm","confronto":"sopra","valore":1000,"durata_minima_minuti":10}
    if pausa is not None:soglia["pausa_minuti"]=pausa
    def fr(n):return {"codice":"F%d"%n,"nome":"Freschezza %d"%n,"indirizzo":"edificio/f%d"%n,"valore":"v","unita":"C","tipo":"INSTANT","intervallo_minimo_secondi":1,"intervallo_atteso_secondi":300}
    return {"punto_di_raccolta":{"indirizzo":"localhost","porta":MQTT_PORT},"ascolto":{"indirizzo":"localhost","porta":HTTP_PORT,"chiave":KEY},
        "sensori":[cnt,
            {"codice":"ACQUA","nome":"Contatore d'acqua","indirizzo":"edificio/acqua","valore":"v","unita":"m3","tipo":"CUMULATIVE","intervallo_minimo_secondi":1,"intervallo_atteso_secondi":3600},
            {"codice":"CO2","nome":"CO₂ sala","indirizzo":"edificio/co2","valore":"v","unita":"ppm","tipo":"INSTANT","intervallo_minimo_secondi":1,"intervallo_atteso_secondi":300,"soglie":[soglia]},
            {"codice":"TEMP","nome":"Temperatura sala","indirizzo":"edificio/temp","valore":"v","unita":"C","tipo":"INSTANT","intervallo_minimo_secondi":1,"intervallo_atteso_secondi":3600},
            {"codice":"SERIE","nome":"Serie lunga","indirizzo":"edificio/serie","valore":"v","unita":"W","tipo":"INSTANT","intervallo_minimo_secondi":1,"intervallo_atteso_secondi":60},
            fr(1),fr(2),fr(3),fr(4),fr(5),fr(6)]}
def write_conf(c):
    tmp=CFG+".tmp";open(tmp,"w",encoding="utf-8").write(json.dumps(c,ensure_ascii=False,indent=2));os.replace(tmp,CFG)

broker=BrokerT(MQTT_PORT);broker.start()

# ============================================================ 0 · configurations
sec("0 · una configurazione di prima resta valida; i campi nuovi sono controllati dal file (21.7)")
vecchia={"punto_di_raccolta":{"indirizzo":"localhost","porta":MQTT_PORT,"utente":"","password":"","tls":False,"nome_cliente":""},"ascolto":{"indirizzo":"localhost","porta":HTTP_PORT,"chiave":""},
    "sensori":[{"codice":"CO2-SALA","nome":"CO₂ sala riunioni","indirizzo":"edificio/sala/co2","valore":"","unita":"ppm","tipo":"INSTANT","intervallo_minimo_secondi":60,"locale":"Sala riunioni","in_servizio_dal":"2026-01-01",
        "intervallo_atteso_secondi":300,"soglie":[{"codice":"CO2-1000","nome":"CO₂ sopra 1000 ppm","confronto":"sopra","valore":1000,"durata_minima_minuti":10}]},
        {"codice":"ENERGIA","nome":"Energia","indirizzo":"edificio/energia","valore":"","unita":"kWh","tipo":"CUMULATIVE","intervallo_minimo_secondi":60}],
    "stime_occupanti":[{"codice_co2":"CO2-SALA","volume_m3":120,"ricambi_ora":1.5}],"modelli":[]}
write_conf(vecchia);rc,o=run(["--controlla"])
check("una configurazione scritta per la 0.4.38 (nessun campo nuovo): valida",rc==0 and "Configurazione valida: 2 sensori" in o,(rc,o))
def bad(change,needle,name):
    c=conf();change(c);write_conf(c);rc,o=run(["--controlla"])
    check(name,rc==2 and needle in o,(rc,o[-600:]))
bad(lambda c:c["sensori"][2].update(limite_orario_max=5),"«sensori[3].limite_orario_max»: il limite orario vale solo per un contatore","limite orario su un sensore che non e' un contatore: rifiutato, con il campo")
bad(lambda c:c["sensori"][0].update(limite_orario_min=30),"«sensori[1].limite_orario_min»: il minimo non può essere più grande del massimo","minimo piu' grande del massimo: rifiutato")
bad(lambda c:c["sensori"][0].update(limite_orario_max=-1),"«sensori[1].limite_orario_max»: non può essere negativo","limite negativo: rifiutato")
bad(lambda c:c["sensori"][2].update(silenzio_minuti=9),"«sensori[3].silenzio_minuti»: deve essere almeno il doppio dell'intervallo atteso del sensore (300 secondi), cioè almeno 10 minuti","silenzio piu' corto di 2·T: rifiutato, con il numero giusto")
bad(lambda c:c["sensori"][2]["soglie"][0].update(pausa_minuti=1441),"«sensori[3].soglie[1].pausa_minuti»: deve essere un numero intero da 0 a 1440","pausa oltre 1'440 minuti: rifiutata")
bad(lambda c:c["sensori"][2]["soglie"][0].update(durata_minuti=5),"«sensori[3].soglie[1].durata_minuti»: non esiste","«durata_minuti» non esiste: la durata e' «durata_minima_minuti», come prima")
write_conf(conf());rc,o=run(["--controlla"])
check("la configurazione della prova (limite orario, pausa) e' valida",rc==0 and "11 sensori" in o,(rc,o))
rc,o=run(["--aiuto"]);check("--aiuto: versione 0.4.43 e i file nuovi del rapporto",rc==0 and "0.4.43" in o and "totali.csv, totali_esclusi.csv, totali_raffronto.csv ed eventi.csv" in o,o)

# ============================================================ 1 · start and readings
sec("1 · avvio, letture con l'ora del sensore")
start()
check("il programma risponde (con la chiave)",wait(up,40))
check("collegato al punto di raccolta",wait(lambda:api("/api/stato")[1]["collegamento"]["stato"]=="CONNECTED",30),api("/api/stato")[1].get("collegamento"))
check("versione 0.4.44.24",api("/api/stato")[1].get("versione")=="0.4.44.24")
time.sleep(2)   # the subscriptions of all the sensors are in place

# CNT · the example A of the design on day A. k = hours after the Swiss midnight of day A (MA).
#   k=0 → 1000.0 · 1 → 1002.0 · 2 → 1004.5 · 3 → 1006.0 · (nothing at 4 and 5) · 6 → 1012.0 · 7 → 1013.0 · 8 → 1113.0 · 9 → 1114.0 · 10 → 5.0, then +2.0 every hour up to k=24 → 33.0
#   and on day B at k=10 the counter reads 1115.0 (it is above 1114.0 again).
cnt=[(0,1000.0),(1,1002.0),(2,1004.5),(3,1006.0),(6,1012.0),(7,1013.0),(8,1113.0),(9,1114.0)]+[(k,5.0+2.0*(k-10)) for k in range(10,25)]
m=[msg("edificio/cnt",MA+H(k),v) for k,v in cnt]+[msg("edificio/cnt",MB+H(10),1115.0)]
# ACQUA · day A: k=0 … 22, +0.5 each hour from 100.0 (the last is 111.0 at k=22); then nothing until day B k=3 → 113.5 (5 hours: a hole across the midnight); then k=4 … 24 of day B, +0.5 each (124.0 at k=24)
m+=[msg("edificio/acqua",MA+H(k),100.0+0.5*k) for k in range(0,23)]
m+=[msg("edificio/acqua",MB+H(3),113.5)]+[msg("edificio/acqua",MB+H(k),113.5+0.5*(k-3)) for k in range(4,25)]
# CO2 · the example F of the design on day B, from 07:00 to 11:55 Swiss time every 5 minutes at 900, except 1100 at 08:00, 08:05, 08:10, 08:15; 1300 at 08:35, 08:40, 08:45; 1100 at 10:00, 10:05, 10:10;
#   one more reading at 10:12 (900); then nothing until 14:00 and 14:05 (900)
over={}
for mi in (0,5,10,15):over[MB+H(8)+MIN(mi)]=1100
for mi in (35,40,45):over[MB+H(8)+MIN(mi)]=1300
for mi in (0,5,10):over[MB+H(10)+MIN(mi)]=1100
co2=[];t=MB+H(7)
while t<MB+H(12):co2.append((t,over.get(t,900)));t+=MIN(5)
co2+=[(MB+H(10)+MIN(12),900),(MB+H(14),900),(MB+H(14)+MIN(5),900)];co2.sort()
m+=[msg("edificio/co2",t,v) for t,v in co2]
# TEMP · day B, one reading at every hour k=0 … 23: 20 of 20.0, 3 of 22.0, 1 of 26.0
m+=[msg("edificio/temp",MB+H(k),20.0 if k<20 else 22.0 if k<23 else 26.0) for k in range(24)]
publish(m)
n_atteso=len(m)
check("le %d letture sono nell'archivio"%n_atteso,wait(lambda:sql("select count(*) from letture")[0][0]==n_atteso,60),sql("select codice,count(*) from letture group by 1"))

# freshness: F1 one minute ago, F2 20 minutes ago, F3 45 minutes ago, F4 three hours ago, F5 five minutes AHEAD, F6 never (T = 300 s for all)
T_FR=datetime.datetime.now(UTC).replace(microsecond=0)
publish([msg("edificio/f1",T_FR-MIN(1),21.0),msg("edificio/f2",T_FR-MIN(20),21.0),msg("edificio/f3",T_FR-MIN(45),21.0),msg("edificio/f4",T_FR-H(3),21.0),msg("edificio/f5",T_FR+MIN(5),21.0)])
# SERIE · 400 readings one minute apart from 13 hours ago, a hole of one hour, 300 more; one spike of 5000 at the 124th reading
S0=NOW-H(13);serie=[(S0+MIN(i),5000 if i==123 else 100+(i*37)%50) for i in range(400)]
S1=serie[-1][0]+H(1);serie+=[(S1+MIN(i),100+(i*13)%50) for i in range(300)]
publish([msg("edificio/serie",t,v) for t,v in serie])
n_atteso+=5+700
check("freschezza e serie: %d letture in tutto"%n_atteso,wait(lambda:sql("select count(*) from letture")[0][0]==n_atteso,120),sql("select codice,count(*) from letture group by 1"))
def impronta():
    rows=sql("select id,codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte from letture order by id")
    return len(rows),hashlib.sha256(repr(rows).encode()).hexdigest()
PRIMA=impronta()

# ============================================================ 2 · what the arrival says
sec("2 · 21.1 l'arrivo: il salto e' una lettura valida; dopo l'azzeramento le letture sono «da verificare» (regola della 0.4.30, non toccata)")
qual=dict(sql("select qualita,count(*) from letture where codice='CNT' group by 1"))
# 8 readings up to k=9 are valid, the 15 from k=10 to k=24 are lower than 1114.0 → SUSPECT, and 1115.0 on day B is valid again: 9 valid, 15 suspect
check("CNT: 9 valide e 15 «da verificare», nessuna rifiutata",qual=={"VALID":9,"SUSPECT":15},qual)
check("CNT: le 15 «da verificare» hanno il motivo INDICE_IN_CALO",sql("select distinct motivo from letture where codice='CNT' and qualita='SUSPECT'")==[("INDICE_IN_CALO",)])
check("CNT: la lettura del salto (1113.0) e' nell'archivio com'e', valida",sql("select valore_milli,qualita from letture where codice='CNT' and osservata_utc=?",(iso(MA+H(8)),))==[(1113000,"VALID")])
check("ACQUA: 45 letture tutte valide",dict(sql("select qualita,count(*) from letture where codice='ACQUA' group by 1"))=={"VALID":45})

# ============================================================ 3 · totals of the counters
sec("3 · 21.1–21.3 GET /api/analisi/totali, contatore CNT, giorno A (esempio A del disegno)")
PA=q(da=iso(MA),a=iso(MB))
s,j=api("/api/analisi/totali?codice=CNT&"+PA)
check("200, famiglia DATI_CERTI, tipo CONTATORE, passo giorno, metodo totali v1, fuso Europe/Zurich",s==200 and j["famiglia"]=="DATI_CERTI" and j["tipo"]=="CONTATORE" and j["passo"]=="giorno" and j["metodo"]=="totali v1" and j["fuso"]=="Europe/Zurich" and j["unita"]=="kWh",j)
p=j["periodi"][0] if s==200 else {}
check("un solo periodo: il giorno A intero, 24 ore",len(j["periodi"])==1 and p["periodo"]==GA and p["da_utc"]==iso(MA) and p["a_utc"]==iso(MB) and p["secondi"]==86400,p)
# VALID readings only: 2.0 + 2.5 + 1.5 (3 h) + 6.0 (the hole of 3 h, inside the day) + 1.0 + 1.0 = 14.0 kWh in 3 + 3 + 1 + 1 = 8 h; the jump of 100.0 in one hour is over the limit of 20.
# 8 h / 24 h = 0.3333 → 33.3 %: below 50 % → «non calcolabile»; what was found (14.0) is «parziale».
check("dati certi: «non calcolabile» (copertura 33.3 %), parziale 14 kWh, nessun totale, 6 aumenti contati",p.get("calcolabile") is False and p.get("parziale") is True and p.get("totale") is None and p.get("totale_parziale")=="14" and p.get("copertura_pct")==33.3 and p.get("aumenti_contati")==6 and "50 %" in (p.get("motivo") or ""),p)
ex=j["aumenti_esclusi"]
check("aumenti esclusi (famiglia ESCLUSE): 1 fuori dal limite orario, 100 kWh; nessun calo fra le valide",ex["famiglia"]=="ESCLUSE" and ex["etichetta"]=="aumenti esclusi" and ex["metodo"]=="contatore v1" and ex["per_motivo"]["INCREMENTO_FUORI_LIMITE"]=={"numero":1,"somma":"100"} and ex["per_motivo"]["INCREMENTO_DOPO_CALO"]["numero"]==0 and ex["per_motivo"]["INDICE_IN_CALO"]=={"numero":0},ex)
check("l'elenco dice quale: da 1013 a 1113 fra le 07:00 e le 08:00 del giorno A",ex["elenco"]==[{"motivo":"INCREMENTO_FUORI_LIMITE","da_utc":iso(MA+H(7)),"a_utc":iso(MA+H(8)),"da_valore":"1013","a_valore":"1113","aumento":"100"}] and ex["elenco_completo"] is True,ex["elenco"])
rf=j["raffronto"];rp=rf["periodi"][0]
# ALL the readings: 14.0 + the 14 increments of 2.0 after the reset (k=11 … 24) = 42.0 kWh in 8 + 14 = 22 h → 22/24 = 0.9166 → 91.6 %; one decrease (1114.0 → 5.0)
check("raffronto (famiglia RAFFRONTO): tutte le letture 42 kWh, copertura 91.6 %, 1 calo; solo valide non calcolabile; effetto «non calcolabile» con la frase",
      rf["famiglia"]=="RAFFRONTO" and rf["etichette"]=={"solo_valide":"solo valide","tutte":"tutte le letture","effetto":"effetto delle escluse"} and rp["tutte"]["calcolabile"] is True and rp["tutte"]["totale"]=="42" and rp["tutte"]["copertura_pct"]==91.6 and rp["tutte"]["cali"]==1
      and rp["tutte"]["fuori_limite"]=={"numero":1,"somma":"100"} and rp["solo_valide"]=={"calcolabile":False,"totale":None,"copertura_pct":33.3} and rp["effetto"]["calcolabile"] is False and rp["effetto"]["totale"] is None and "non è calcolabile" in rp["effetto"]["motivo"],rp)
cali=[x for x in rf["non_contati_tutte"] if x["motivo"]=="INDICE_IN_CALO"]
check("il calo e' riferito: da 1114 a 5 alle 10:00 del giorno A (differenza −1109), mai contato come consumo",cali==[{"motivo":"INDICE_IN_CALO","da_utc":iso(MA+H(9)),"a_utc":iso(MA+H(10)),"da_valore":"1114","a_valore":"5","aumento":"-1109"}],cali)
check("la base dice il limite orario e i metodi",j["base"]["limite_orario_max"]=="20" and j["base"]["limite_orario_min"] is None and j["base"]["metodo_aumenti"]=="contatore v1" and j["base"]["letture_valide"]>=8 and j["base"]["copertura_minima_pct"]==50,j["base"])

sec("3b · 21.1 il giorno B di CNT: il primo aumento valido dopo la risalita e' «dopo un calo» e non conta")
s,j=api("/api/analisi/totali?codice=CNT&"+q(da=iso(MB),a=iso(MC)))
p=j["periodi"][0];ex=j["aumenti_esclusi"]
# valid readings: 1114.0 (day A, k=9) and 1115.0 (day B, k=10), with «da verificare» readings lower than 1114.0 in between: 1.0 kWh that is not the consumption
check("giorno B: nessun totale e nessun «parziale» (non c'e' nulla di certo); 1 aumento «dopo un calo» di 1 kWh",p["periodo"]==GB and p["calcolabile"] is False and p["parziale"] is False and p["totale"] is None and p["totale_parziale"] is None
      and ex["per_motivo"]["INCREMENTO_DOPO_CALO"]=={"numero":1,"somma":"1"} and ex["elenco"][0]["motivo"]=="INCREMENTO_DOPO_CALO" and ex["elenco"][0]["da_valore"]=="1114" and ex["elenco"][0]["a_valore"]=="1115",(p,ex))

sec("3c · 21.3 contatore ACQUA: giorni calcolabili, l'aumento a cavallo della mezzanotte riferito a parte")
s,j=api("/api/analisi/totali?codice=ACQUA&"+q(da=iso(MA),a=iso(MC)))
pa,pb=j["periodi"]
# day A: 22 increments of 0.5 (k=1 … 22) = 11.0 m³ in 22 h → 22/24 = 91.6 %. The increment 111.0 → 113.5 (2.5 m³, from k=22 of day A to k=3 of day B: 5 h > 2·T) crosses the midnight: apart.
check("giorno A: 11 m³, copertura 91.6 %, calcolabile; 1 aumento a cavallo (2.5 m³) a parte, non nel totale",pa["periodo"]==GA and pa["calcolabile"] is True and pa["totale"]=="11" and pa["copertura_pct"]==91.6 and pa["aumenti_contati"]==22 and pa["a_cavallo"]=={"numero":1,"somma":"2.5"},pa)
# day B: 21 increments of 0.5 (k=4 … 24) = 10.5 m³ in 21 h → 21/24 = 87.5 %; the same 2.5 m³ apart
check("giorno B: 10.5 m³, copertura 87.5 %; lo stesso aumento a cavallo a parte",pb["periodo"]==GB and pb["calcolabile"] is True and pb["totale"]=="10.5" and pb["copertura_pct"]==87.5 and pb["aumenti_contati"]==21 and pb["a_cavallo"]=={"numero":1,"somma":"2.5"},pb)
check("l'aumento a cavallo e' elencato una volta, con i suoi due istanti e il suo motivo",j["a_cavallo"]==[{"motivo":"INCREMENTO_A_CAVALLO","da_utc":iso(MA+H(22)),"a_utc":iso(MB+H(3)),"da_valore":"111","a_valore":"113.5","aumento":"2.5"}],j["a_cavallo"])
check("nessun aumento escluso: zero e' un risultato certo",all(v["numero"]==0 for v in j["aumenti_esclusi"]["per_motivo"].values()) and j["aumenti_esclusi"]["elenco"]==[])
check("raffronto: tutte le letture valide, quindi lo stesso totale e effetto 0",j["raffronto"]["periodi"][0]["effetto"]=={"calcolabile":True,"motivo":None,"totale":"0"} and j["raffronto"]["periodi"][0]["tutte"]["totale"]=="11")
s,jm=api("/api/analisi/totali?codice=ACQUA&passo=mese&"+q(da=iso(MA),a=iso(MC)))
mesi=jm["periodi"] if s==200 else []
if DA.month==DB_.month:
    # the month holds the whole hole: 11.0 + 2.5 + 10.5 = 24.0 m³ (a total, or «parziale» if the month is covered for less than half)
    pm=mesi[0]
    check("mese (intero, %s): l'aumento a cavallo della mezzanotte conta nel mese: 24 m³ (%s), nessun aumento a cavallo"%(pm["periodo"],"totale" if pm["calcolabile"] else "parziale"),
          len(mesi)==1 and pm["periodo"]==DA.strftime("%Y-%m") and (pm["totale"] if pm["calcolabile"] else pm["totale_parziale"])=="24" and pm["a_cavallo"]["numero"]==0 and pm["da_utc"]==iso(midnight(DA.replace(day=1))),pm)
else:
    info("i giorni A e B sono in due mesi diversi: il totale del mese non e' controllato in questa esecuzione")
    check("due mesi interi",len(mesi)==2,mesi)
check("passo=mese: metodo e passo dichiarati",s==200 and jm["passo"]=="mese" and jm["metodo"]=="totali v1")

sec("3d · 21.3 minimo, media e massimo (TEMP, CO2)")
s,j=api("/api/analisi/totali?codice=TEMP&"+q(da=iso(MB),a=iso(MC)))
p=j["periodi"][0]
# 24 readings: (20 × 20.0 + 3 × 22.0 + 26.0) / 24 = 492 / 24 = 20.5; coverage 100 % (one reading at every hour, each covers two hours)
check("TEMP giorno B: tipo VALORE, metodo min-media-max v1, 24 letture, minimo 20, media 20.5, massimo 26, copertura 100 %",s==200 and j["tipo"]=="VALORE" and j["metodo"]=="min-media-max v1" and p["periodo"]==GB and p["calcolabile"] is True and p["letture"]==24
      and p["minimo"]=="20" and p["media"]=="20.5" and p["massimo"]=="26" and p["copertura_pct"]==100.0,p)
s,j=api("/api/analisi/totali?codice=CO2&"+q(da=iso(MB),a=iso(MC)))
p=j["periodi"][0]
# CO2 on day B: first reading ever at 07:00 → useful period 07:00–24:00 = 1020 minutes; covered 07:00–12:05 (305 min) and 14:00–14:15 (15 min) = 320 min → 320/1020 = 0.3137 → 31.3 %: not computable.
# 63 readings; what was found: minimum 900, maximum 1300 («parziali»); no mean.
check("CO2 giorno B: copertura 31.3 % → «non calcolabile»; minimo e massimo trovati (900 e 1300) sono parziali, nessuna media",p["calcolabile"] is False and p["parziale"] is True and p["copertura_pct"]==31.3 and p["letture"]==63 and p["minimo"] is None and p["media"] is None and p["massimo"] is None
      and p["minimo_trovato"]=="900" and p["massimo_trovato"]=="1300",p)

sec("3e · richieste sbagliate, chiave, solo lettura")
check("senza chiave: 401",api("/api/analisi/totali?codice=CNT&"+PA,key=False)[0]==401 and api("/api/analisi/silenzio?codice=CO2&"+PA,key=False)[0]==401)
check("senza «codice»: 400 con una frase; sensore sconosciuto: 404; «passo» sbagliato: 400; periodo mancante: 400",
      api("/api/analisi/totali?"+PA)[0]==400 and api("/api/analisi/totali?codice=XX&"+PA)[0]==404 and api("/api/analisi/totali?codice=CNT&passo=ora&"+PA)[0]==400 and "«passo»" in api("/api/analisi/totali?codice=CNT&passo=ora&"+PA)[1]["errore"] and api("/api/analisi/totali?codice=CNT")[0]==400)
check("POST su una rotta di lettura: 405",http("POST","/api/analisi/totali?codice=CNT&"+PA,body={},headers={"X-Chiave":KEY})[0]==405)
check("la gemella della pagina risponde senza chiave da questo computer, uguale",pagina("/pagina/analisi/totali?codice=ACQUA&"+q(da=iso(MA),a=iso(MC)))[1]["periodi"][0]["totale"]=="11")

# ============================================================ 4 · freshness
sec("4 · 21.4 freschezza in GET /api/stato, d'accordo con «trasmette / muto / mai»")
st=api("/api/stato")[1];S={x["codice"]:x for x in st["sensori"]}
def fr(c):return S[c]["freschezza"]["stato"],S[c]["freschezza"]["parola"],S[c]["stato"]
check("F1 (un minuto fa): AGGIORNATO, «aggiornato», trasmette",fr("F1")==("AGGIORNATO","aggiornato","trasmette"),S["F1"])
check("F2 (20 minuti fa, T = 5 minuti): IN_RITARDO, «in ritardo», muto",fr("F2")==("IN_RITARDO","in ritardo","muto"),S["F2"])
check("F3 (45 minuti fa): MOLTO_IN_RITARDO, «molto in ritardo», muto",fr("F3")==("MOLTO_IN_RITARDO","molto in ritardo","muto"),S["F3"])
check("F4 (3 ore fa): FERMO, «fermo», muto",fr("F4")==("FERMO","fermo","muto"),S["F4"])
check("F5 (5 minuti avanti): ORA_NEL_FUTURO, «ora nel futuro», trasmette",fr("F5")==("ORA_NEL_FUTURO","ora nel futuro","trasmette"),S["F5"])
check("F6 (mai): MAI, «mai trasmesso», mai, con la frase di prima",fr("F6")==("MAI","mai trasmesso","mai") and S["F6"]["frase"].startswith("Non ha ancora mai trasmesso") and S["F6"]["freschezza"]["frase"]==S["F6"]["frase"] and S["F6"]["freschezza"]["ritardo_secondi"] is None,S["F6"])
d2=S["F2"]["freschezza"]["ritardo_secondi"]
check("la frase e il ritardo vengono dal programma: F2 «Ultima lettura 2x minuti fa.», ritardo fra 1200 e 1500 secondi",re.fullmatch(r"Ultima lettura 2\d minuti fa\.",S["F2"]["freschezza"]["frase"]) is not None and 1200<=d2<=1500 and S["F2"]["freschezza"]["metodo"]=="freschezza v1",S["F2"]["freschezza"])
check("F4: «Ultima lettura 3 ore fa.»; F5: «… più avanti di adesso di N minuti: controllare l'orologio del sensore.», ritardo negativo",S["F4"]["freschezza"]["frase"]=="Ultima lettura 3 ore fa." and re.fullmatch(r"L'ultima lettura ha un'ora più avanti di adesso di [345] minuti: controllare l'orologio del sensore\.",S["F5"]["freschezza"]["frase"]) is not None and S["F5"]["freschezza"]["ritardo_secondi"]<0,(S["F4"]["freschezza"],S["F5"]["freschezza"]))
check("«muto da» resta quello di prima: l'ultima lettura piu' 2·T",S["F2"]["muto_da_utc"]==iso(T_FR-MIN(20)+MIN(10)) and S["F1"]["muto_da_utc"] is None,S["F2"])
tras=sum(1 for x in st["sensori"] if x["stato"]=="trasmette");muti=sum(1 for x in st["sensori"] if x["stato"]=="muto");mai=sum(1 for x in st["sensori"] if x["stato"]=="mai")
check("una sola fonte: la riga di sintesi conta gli stessi stati (%d trasmettono, %d muti, %d mai) e ogni sensore «trasmette» e' aggiornato o ha l'ora nel futuro"%(tras,muti,mai),
      st["riepilogo"]=={"sensori":11,"trasmettono":tras,"muti":muti,"mai_trasmesso":mai} and mai==1 and all((x["stato"]=="trasmette")==(x["freschezza"]["stato"] in ("AGGIORNATO","ORA_NEL_FUTURO")) for x in st["sensori"])
      and all((x["stato"]=="mai")==(x["freschezza"]["stato"]=="MAI") for x in st["sensori"]),st["riepilogo"])
check("i campi di prima dello stato ci sono tutti",set(S["F1"])>={"codice","nome","indirizzo","valore","unita","tipo","ultima","stima_occupanti","stima_configurata","stato","muto_da_utc","frase","freschezza"})

# ============================================================ 5 · thresholds with a pause, silences
sec("5 · 21.5 superamenti v2 (eventi) accanto a superamenti v1; silenzio v1")
PF=q(da=iso(MB+H(7)),a=iso(MB+H(12)))
s,j=api("/api/analisi/superamenti?codice=CO2&soglia=CO2-1000&"+PF)
# episodes: 08:00–08:20 (20 min), 08:35–08:50 (15 min), 10:00–10:12 (12 min) = 47 min = 2820 s
check("superamenti v1 non cambia: 3 episodi, 2'820 secondi oltre soglia, metodo superamenti v1",s==200 and j["metodo"]=="superamenti v1" and j["calcolabile"] is True and j["totali"]=={"episodi":3,"tempo_oltre_soglia_secondi":2820}
      and [(e["inizio_utc"],e["fine_utc"],e["durata_secondi"]) for e in j["episodi"]]==[(iso(MB+H(8)),iso(MB+H(8)+MIN(20)),1200),(iso(MB+H(8)+MIN(35)),iso(MB+H(8)+MIN(50)),900),(iso(MB+H(10)),iso(MB+H(10)+MIN(12)),720)],j)
ev=j["eventi"]
# pause 30 minutes: the second episode starts 15 minutes after the end of the first → one event 08:00–08:50 (3000 s, 2100 s over the threshold, 2 episodes, highest 1300); the third is 70 minutes later
check("superamenti v2, pausa 30 minuti: 2 eventi; il tempo oltre soglia resta 2'820 secondi",ev["metodo"]=="superamenti v2" and ev["pausa_minuti"]==30 and ev["calcolabile"] is True and ev["numero"]==2 and ev["tempo_oltre_soglia_secondi"]==2820 and ev["famiglia"]=="DATI_CERTI",ev)
check("primo evento 08:00–08:50: durata 3'000 s, 2'100 s oltre soglia, 2 episodi, estremo 1300; secondo 10:00–10:12",
      ev["elenco"]==[{"inizio_utc":iso(MB+H(8)),"fine_utc":iso(MB+H(8)+MIN(50)),"durata_secondi":3000,"tempo_oltre_soglia_secondi":2100,"episodi":2,"estremo":"1300","chiuso_da_buco":False,"in_corso":False},
                     {"inizio_utc":iso(MB+H(10)),"fine_utc":iso(MB+H(10)+MIN(12)),"durata_secondi":720,"tempo_oltre_soglia_secondi":720,"episodi":1,"estremo":"1100","chiuso_da_buco":False,"in_corso":False}],ev["elenco"])
check("la soglia dice la pausa, e la durata minima di sempre",j["soglia"]["pausa_minuti"]==30 and j["soglia"]["durata_minima_minuti"]==10)
s,j=api("/api/analisi/riepilogo?"+PF)
r=[x for x in j["sensori"] if x["codice"]=="CO2"][0]
check("il riepilogo porta gli eventi (solo i numeri) accanto ai campi di prima",r["soglie"][0]["totali"]=={"episodi":3,"tempo_oltre_soglia_secondi":2820} and r["soglie"][0]["eventi"]["numero"]==2 and r["soglie"][0]["eventi"]["trovati"]==2 and "elenco" not in r["soglie"][0]["eventi"] and r["soglie"][0]["pausa_minuti"]==30 and r["contatore"] is False,r["soglie"][0])
# silence: T = 300 s → N = 12 × 300 s = 60 minutes. Period 07:00–15:00: 11:55 → 14:00 is 125 minutes → a silence from 12:55 to 14:00 = 65 min = 3900 s; the tail 14:05 → 15:00 is 55 minutes: none.
PS=q(da=iso(MB+H(7)),a=iso(MB+H(15)))
s,j=api("/api/analisi/silenzio?codice=CO2&"+PS)
check("silenzio v1: un silenzio dalle 12:55 alle 14:00 (3'900 secondi), limite 3'600 secondi predefinito (12·T)",s==200 and j["metodo"]=="silenzio v1" and j["famiglia"]=="DATI_CERTI" and j["calcolabile"] is True and j["numero"]==1 and j["durata_totale_secondi"]==3900 and j["dopo_secondi"]==3600 and j["dopo_predefinito"] is True
      and j["elenco"]==[{"inizio_utc":iso(MB+H(12)+MIN(55)),"fine_utc":iso(MB+H(14)),"durata_secondi":3900,"in_corso":False}] and j["elenco_completo"] is True,j)
r=[x for x in api("/api/analisi/riepilogo?"+PS)[1]["sensori"] if x["codice"]=="CO2"][0]
check("il riepilogo porta il silenzio (solo i numeri)",r["silenzio"]["numero"]==1 and r["silenzio"]["durata_totale_secondi"]==3900 and "elenco" not in r["silenzio"],r["silenzio"])
# the coverage of the same period is a different thing: «buchi» start 2·T = 10 minutes after a reading
s,j=api("/api/analisi/copertura?codice=CO2&"+PS)
check("copertura v1 non cambia (i buchi restano buchi: qui 2, il silenzio e' uno)",s==200 and j["metodo"]=="copertura v1" and j["buchi"]["numero"]==2,j["buchi"])

# ============================================================ 6 · the page changes the new fields; the file by hand
sec("6 · 21.7 i campi nuovi dalla pagina (stessa validazione del file) e a mano nel file, senza riavvio")
c=pagina("/pagina/configurazione")[1];TOKEN=c["gettone"]
vc=[x for x in c["configurazione"]["sensori"] if x["codice"]=="CNT"][0];vco2=[x for x in c["configurazione"]["sensori"] if x["codice"]=="CO2"][0]
check("la lettura della configurazione porta i campi nuovi",vc["limite_orario_max"]=="20" and vc["limite_orario_min"]=="" and vc["silenzio_minuti"]=="" and vco2["soglie"][0]["pausa_minuti"]==30,(vc,vco2))
def richiesta(v,**kw):
    b={"nuovo":False,"codice":v["codice"],"nome":v["nome"],"indirizzo":v["indirizzo"],"valore":v["valore"],"tipo_di_misura":v["tipo_di_misura"],"unita":v["unita"],"tipo":v["tipo"],
       "intervallo_minimo_secondi":str(v["intervallo_minimo_secondi"]),"intervallo_atteso_secondi":str(v["intervallo_atteso_secondi"]),"locale":v["locale"],"in_servizio_dal":v["in_servizio_dal"],
       "soglie":[dict(t,valore=str(t["valore"])) for t in v["soglie"]],"silenzio_minuti":v["silenzio_minuti"],"limite_orario_min":v["limite_orario_min"],"limite_orario_max":v["limite_orario_max"]}
    b.update(kw);return b
prima_file=open(CFG,"rb").read();n_mod=sql("select count(*) from modifiche")[0][0]
s,j=post("/sensore",richiesta(vco2,limite_orario_max="5"))
check("dalla pagina: limite orario su un sensore che non e' un contatore → 400, la frase del file accanto al campo, nulla scritto",s==400 and j.get("campo")=="limite_orario_max" and "solo per un contatore" in j.get("errore","") and open(CFG,"rb").read()==prima_file and sql("select count(*) from modifiche")[0][0]==n_mod,(s,j))
s,j=post("/sensore",richiesta(vco2,silenzio_minuti="9"))
check("dalla pagina: silenzio di 9 minuti con T = 300 s → 400 con il campo",s==400 and j.get("campo")=="silenzio_minuti" and "almeno 10 minuti" in j.get("errore",""),(s,j))
s,j=post("/sensore",richiesta(vco2,soglie=[dict(vco2["soglie"][0],valore="1000",pausa_minuti="2000")]))
check("dalla pagina: pausa di 2'000 minuti → 400 con il campo della soglia",s==400 and j.get("campo")=="soglie.0.pausa_minuti",(s,j))
s,j=post("/sensore",richiesta(vco2,silenzio_minuti="30"))
check("dalla pagina: silenzio di 30 minuti salvato",s==200,(s,j))
# N = 30 minutes: 11:55 → 14:00 gives a silence from 12:25 to 14:00 = 95 min = 5700 s; the tail 14:05 → 15:00 (55 min) gives one from 14:35 to 15:00 = 25 min = 1500 s
ok_s=wait(lambda:api("/api/analisi/silenzio?codice=CO2&"+PS)[1]["dopo_secondi"]==1800,15)
j=api("/api/analisi/silenzio?codice=CO2&"+PS)[1]
check("vale subito, senza riavvio: con 30 minuti i silenzi sono 2 (5'700 + 1'500 secondi)",ok_s and j["numero"]==2 and j["durata_totale_secondi"]==7200 and j["dopo_predefinito"] is False and [x["durata_secondi"] for x in j["elenco"]]==[5700,1500],j)
s,j=post("/sensore",richiesta(vc,limite_orario_max="200",limite_orario_min="0"))
check("dalla pagina: limite orario del contatore portato a 200 (minimo 0)",s==200,(s,j))
# with a maximum of 200 the jump of 100.0 kWh counts. ALL the readings on day A: 42.0 + 100.0 = 142.0 kWh in 23 h → 23/24 = 0.9583 → 95.8 %
def tutte_a():return api("/api/analisi/totali?codice=CNT&"+PA)[1]
ok_l=wait(lambda:tutte_a()["base"]["limite_orario_max"]=="200",15);j=tutte_a()
check("vale subito: con il limite a 200 il salto conta (tutte le letture: 142 kWh, 95.8 %; nessun aumento fuori limite)",ok_l and j["raffronto"]["periodi"][0]["tutte"]["totale"]=="142" and j["raffronto"]["periodi"][0]["tutte"]["copertura_pct"]==95.8 and j["aumenti_esclusi"]["per_motivo"]["INCREMENTO_FUORI_LIMITE"]["numero"]==0 and j["base"]["limite_orario_min"]=="0",j["raffronto"]["periodi"][0])
# valid only: 14.0 + 100.0 = 114.0 kWh in 9 h → 9/24 = 37.5 %: still not computable
check("dati certi con il limite a 200: ancora «non calcolabile» (37.5 %), parziale 114 kWh",j["periodi"][0]["calcolabile"] is False and j["periodi"][0]["copertura_pct"]==37.5 and j["periodi"][0]["totale_parziale"]=="114",j["periodi"][0])
fil=json.loads(open(CFG,encoding="utf-8").read());fc=[x for x in fil["sensori"] if x["codice"]=="CNT"][0];fco=[x for x in fil["sensori"] if x["codice"]=="CO2"][0]
check("nel file: i campi scritti con i nomi di sempre; la pausa della soglia e' rimasta",fc["limite_orario_max"]==200 and fc["limite_orario_min"]==0 and fco["silenzio_minuti"]==30 and fco["soglie"][0]["pausa_minuti"]==30,(fc,fco))
s,j=post("/sensore",richiesta(vc,limite_orario_max="",limite_orario_min=""))
fil=json.loads(open(CFG,encoding="utf-8").read());fc=[x for x in fil["sensori"] if x["codice"]=="CNT"][0]
check("campi vuoti dalla pagina: i limiti sono tolti dal file (non scritti come null)",s==200 and "limite_orario_max" not in fc and "limite_orario_min" not in fc,fc)
# a request of an OLDER page (no new field at all): what the file has stays
vecchia_r=richiesta(vco2);[vecchia_r.pop(k) for k in ("silenzio_minuti","limite_orario_min","limite_orario_max")];vecchia_r["soglie"]=[{k:v for k,v in dict(vco2["soglie"][0],valore="1000").items() if k!="pausa_minuti"}]
s,j=post("/sensore",vecchia_r)
fil=json.loads(open(CFG,encoding="utf-8").read());fco=[x for x in fil["sensori"] if x["codice"]=="CO2"][0]
check("una richiesta senza i campi nuovi (pagina di prima): silenzio e pausa restano come sono nel file",s==200 and fco["silenzio_minuti"]==30 and fco["soglie"][0]["pausa_minuti"]==30,(s,fco))
check("il registro delle modifiche ha una riga per ogni salvataggio (4), nessuna per i rifiuti",sql("select count(*) from modifiche")[0][0]==n_mod+4,sql("select cosa from modifiche order by id desc limit 6"))
# by hand in the file: the pause of the threshold to 0, the limit of the counter back to 20, the silence limit away
write_conf(conf(pausa=0))
def eventi():return api("/api/analisi/superamenti?codice=CO2&soglia=CO2-1000&"+PF)[1]["eventi"]
check("a mano nel file, senza riavvio: con pausa 0 ogni episodio e' un evento (3)",wait(lambda:eventi()["pausa_minuti"]==0,20) and eventi()["numero"]==3 and len(eventi()["elenco"])==3 and eventi()["tempo_oltre_soglia_secondi"]==2820,eventi())
write_conf(conf())
check("a mano nel file: di nuovo pausa 30 (2 eventi) e limite orario 20",wait(lambda:eventi()["numero"]==2 and tutte_a()["base"]["limite_orario_max"]=="20",20),(eventi(),tutte_a()["base"]))

# ============================================================ 7 · the chart
sec("7 · 21.6 GET /api/serie con «punti»: ridotta, con il primo, l'ultimo e il picco; il buco resta un buco; senza «punti» come prima")
s,j=api("/api/serie?codice=SERIE&ore=24&punti=500")
pts=j["punti"] if s==200 else [];rid=j.get("riduzione",{}) if s==200 else {}
# 700 readings in two stretches (400 and 300): 2 points for each stretch, the other 496 in proportion to the points left (398 and 298 of 696):
# 496 × 398 / 696 = 283.6 → 283; 496 × 298 / 696 = 212.4 → 212 → 285 + 214 = 499 points
check("700 letture → 499 punti (285 + 214), mai piu' di 500; il programma lo dice",s==200 and len(pts)==499 and rid.get("ridotto") is True and rid.get("punti_mostrati")==499 and rid.get("punti_totali")==700 and rid.get("massimo")==500 and rid.get("tratti")==2 and rid.get("metodo")=="riduzione v1" and rid.get("rifiutate")==0 and rid.get("troncato") is False,(len(pts),rid))
check("la frase e' del programma: «Grafico ridotto a 499 punti su 700: …»",(rid.get("frase") or "").startswith("Grafico ridotto a 499 punti su 700: "),rid.get("frase"))
tempi=[x["osservata_utc"] for x in pts]
check("primo e ultimo punto tenuti, in ordine di tempo, nessuno due volte",tempi[0]==iso(serie[0][0]) and tempi[-1]==iso(serie[-1][0]) and tempi==sorted(set(tempi)),(tempi[:2],tempi[-2:]))
check("il picco (5000) c'e' ancora",any(x["valore"]=="5000" and x["osservata_utc"]==iso(serie[123][0]) for x in pts))
inizi=[x["osservata_utc"] for x in pts if x["inizio_tratto"]]
check("due tratti: il secondo comincia dopo il buco di un'ora, e l'ultimo punto del primo tratto e' quello vero (la linea non attraversa il buco)",inizi==[iso(serie[0][0]),iso(serie[400][0])] and iso(serie[399][0]) in tempi and sum(1 for t in tempi if t<iso(serie[400][0]))==285,inizi)
veri={iso(t):str(v) for t,v in serie}
check("ogni punto e' una lettura vera dell'archivio (mai una media)",all(veri.get(x["osservata_utc"])==x["valore"] for x in pts))
s,j=api("/api/serie?codice=SERIE&ore=24&punti=1000")
check("con «punti» = 1000 le 700 letture tornano tutte: non ridotta, nessuna frase, i due tratti segnati lo stesso",s==200 and len(j["punti"])==700 and j["riduzione"]["ridotto"] is False and j["riduzione"]["frase"] is None and sum(1 for x in j["punti"] if x["inizio_tratto"])==2)
s,j=api("/api/serie?codice=SERIE&ore=24")
check("senza «punti»: la risposta di prima (codice, unita, punti con tre campi), le 700 letture come sono",s==200 and set(j)=={"codice","unita","punti"} and len(j["punti"])==700 and set(j["punti"][0])=={"osservata_utc","valore","qualita"},(s,list(j) if j else None))
check("«punti» sbagliato: 400 con una frase",api("/api/serie?codice=SERIE&punti=1")[0]==400 and api("/api/serie?codice=SERIE&punti=abc")[0]==400 and api("/api/serie?codice=SERIE&punti=5001")[0]==400 and "punti" in api("/api/serie?codice=SERIE&punti=1")[1]["errore"])
s,j=api("/api/serie?codice=F1&ore=24&punti=500")
check("una serie di una lettura: un punto, non ridotta",s==200 and len(j["punti"])==1 and j["riduzione"]["ridotto"] is False and j["riduzione"]["tratti"]==1)

# ============================================================ 8 · the contract and the archive
sec("8 · GET /api/letture non cambia; le analisi non hanno cambiato nessuna lettura")
s,jj=api("/api/letture?limite=1000")
check("GET /api/letture: gli stessi campi di sempre, nello stesso ordine",s==200 and list(jj)==["letture","ultimo_id","altre","archivio_id"] and list(jj["letture"][0])==["id","indirizzo","valore_chiave","osservata_utc","valore","qualita","motivo","ora_fonte"] and len(jj["letture"])==n_atteso and jj["altre"] is False,(s,list(jj)))
r=[x for x in jj["letture"] if x["indirizzo"]=="edificio/cnt" and x["osservata_utc"]==iso(MA+H(10))][0]
check("la lettura dell'azzeramento e' offerta com'e': valore 5, SUSPECT, INDICE_IN_CALO, ora del SENSORE",r["valore"]=="5" and r["qualita"]=="SUSPECT" and r["motivo"]=="INDICE_IN_CALO" and r["ora_fonte"]=="SENSORE",r)
s,jj2=api("/api/letture?dopo=%d&limite=1000"%(jj["ultimo_id"]-3))
check("«dopo» e «limite» come sempre",s==200 and len(jj2["letture"])==3 and jj2["ultimo_id"]==jj["ultimo_id"])
check("nessuna lettura cambiata, aggiunta o tolta dalle analisi (stesso numero, stessa impronta di tutte le righe)",impronta()==PRIMA,(impronta(),PRIMA))
s,h,b=http("GET","/")
check("la politica dei contenuti e' quella di sempre, carattere per carattere",h.get("content-security-policy")=="default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'",h.get("content-security-policy"))

# ============================================================ 9 · the report
sec("9 · il rapporto: quattro file in piu', ciascuno con la sua famiglia")
s,h,b=http("GET","/pagina/rapporto?da=%s&a=%s"%(GA,GB))
nomi_zip=zipfile.ZipFile(io.BytesIO(b)).namelist() if s==200 else []
nomi=[n for n in nomi_zip if n!="istantanea.json"]   # v0.4.43.1: the zip also holds istantanea.json (identity «istantanea v2»); the eight CSV files are compared as before
check("«Scarica il rapporto»: lo zip ha gli otto file e, dalla 0.4.43.1, istantanea.json (ultimo)",s==200 and nomi_zip==["copertura.csv","superamenti.csv","escluse.csv","raffronto.csv","totali.csv","totali_esclusi.csv","totali_raffronto.csv","eventi.csv","istantanea.json"],(s,nomi_zip))
stop()
out=WORK+"/rapporto";rc,o=run(["--rapporto",out,"--da",GA,"--a",GB])
check("--rapporto: uscita 0 e la frase nomina tutti i file",rc==0 and "Scritti copertura.csv, superamenti.csv, escluse.csv, raffronto.csv, totali.csv, totali_esclusi.csv, totali_raffronto.csv, eventi.csv" in o,(rc,o))
def csv(name):
    txt=open(out+"/"+name,encoding="utf-8").read();lines=txt.split("\n")
    head=[l for l in lines if l.startswith("#")];body=[l for l in lines if l and not l.startswith("#")]
    cols=body[0].split(";");return head,[dict(zip(cols,l.split(";"))) for l in body[1:]],txt
# v0.4.43 (design 25.2) · the cause of the intermittent difference of 0.4.41 was the running month, measured up to an «adesso» that the zip and the command each took for themselves (proved
# by V0443Checks1: 97.9 against 97.8 for 7 seconds). Since 0.4.43 a report has ONE snapshot (one «adesso», one cut of the archive): the command is asked for the SAME snapshot as the zip
# (the header X-Istantanea) and every file must be identical to the byte, «Prodotto il» included (the 0.1-point tolerance of 0.4.42 is gone).
SNAP=h.get("x-istantanea","")
out2=WORK+"/rapporto_stessa_istantanea";rc2,o2=run(["--rapporto",out2,"--da",GA,"--a",GB,"--istantanea",SNAP])
zipf=zipfile.ZipFile(io.BytesIO(b)) if s==200 else None
check("--rapporto --istantanea con l'istantanea dello zip: uscita 0 e la stessa istantanea stampata",rc2==0 and SNAP!="" and ("Istantanea: "+SNAP) in o2,(rc2,SNAP,o2))
check("lo zip della pagina e i file del comando sulla STESSA istantanea hanno lo stesso contenuto, byte per byte (nessuna tolleranza; «Prodotto il» compreso)",
      zipf is not None and nomi and all(zipf.read(n)==open(out2+"/"+n,"rb").read() for n in nomi),[n for n in nomi if zipf.read(n)!=open(out2+"/"+n,"rb").read()])
check("ogni file ha la riga «# Istantanea» col testo dell'istantanea, subito dopo «Prodotto il»",
      zipf is not None and all((lambda L:any(L[i].startswith("# Prodotto il: ") and L[i+1].startswith("# Istantanea: "+SNAP+" (") for i in range(len(L)-1)))(zipf.read(n).decode("utf-8").split("\n")) for n in nomi),SNAP)
# v0.4.43.1 (design 26.1) · two INDEPENDENT reports of a closed period (no --istantanea, each takes its own snapshot) must be IDENTICAL to the byte. The running month used to need an exception (its coverage
# cells move with the «adesso» each report takes for itself, by a tenth of a point): the exception is gone, because the instant is PINNED now: both reports are made with the same «--prova-orologio» (the
# instant NOW of this test, in the past, so not rejected), a switch that exists only for the report command, only prints a warning and marks every file. The two reports still take two separate snapshots
# (own cut of the archive); with nothing arriving between them they are the same, in every cell of every file, «Prodotto il», «Istantanea» and the identity line included.
outA=WORK+"/rapporto_indip_a";outB=WORK+"/rapporto_indip_b"
rcA,oA=run(["--rapporto",outA,"--da",GA,"--a",GB,"--prova-orologio",iso(NOW)]);time.sleep(1.2);rcB,oB=run(["--rapporto",outB,"--da",GA,"--a",GB,"--prova-orologio",iso(NOW)])
check("il comando con --prova-orologio scrive un avviso a schermo e lo scrive in ogni file (riga di identità e istantanea.json)",rcA==0 and "ATTENZIONE: OROLOGIO DI PROVA" in oA and all("OROLOGIO DI PROVA" in open(outA+"/"+n,encoding="utf-8").read() for n in nomi) and '"orologio_di_prova": true' in open(outA+"/istantanea.json",encoding="utf-8").read(),oA[:300])
check("due rapporti INDIPENDENTI dello stesso periodo chiuso, con lo stesso orologio fissato, sono IDENTICI byte per byte in tutti gli otto file e in istantanea.json (nessuna eccezione, nemmeno per il mese in corso)",
      rcA==0 and rcB==0 and all(open(outA+"/"+n,"rb").read()==open(outB+"/"+n,"rb").read() for n in nomi+["istantanea.json"]),[n for n in nomi+["istantanea.json"] if open(outA+"/"+n,"rb").read()!=open(outB+"/"+n,"rb").read()])
# v0.4.43.1 correction 1 (audit): the pinned clock above proves the identity, but ONLY with a clock that does not move. The check of v0.4.43 with the REAL clock is back: two independent reports of a CLOSED period
# (the Swiss day A, over for days), each with its own snapshot and its own clock, NO switch, must have the same content in the eight files. Text that may differ, and nothing else:
#   (1) the INSTANT of each report, in the three lines that carry it («Prodotto il», «Istantanea», «Identità dell'istantanea»);
#   (2) ONLY IF the calendar month of the period is still RUNNING: the coverage cells of the monthly rows of that month. They are measured up to each report's own «adesso» (the month is not over, so its
#       coverage moves by a tenth of a point between two reports): a property of the product that this test DECLARES (it did exist in v0.4.43, and the pinned clock above is what proves the rest). When the month
#       of the period is closed the exception does not apply and the equality is EXACT; the check says which of the two cases it ran.
# No other cell is blanked, no other row is excepted, and the program raises no exception.
outC=WORK+"/rapporto_reale_a";outD=WORK+"/rapporto_reale_b"
rcC,oC=run(["--rapporto",outC,"--da",GA,"--a",GB]);time.sleep(1.2);rcD,oD=run(["--rapporto",outD,"--da",GA,"--a",GB])
MESI_IN_CORSO={datetime.datetime.now(ZH).strftime("%Y-%m")}&{DA.strftime("%Y-%m"),DB_.strftime("%Y-%m")}
def senza_istante_reale(path):
    import csv as _csv
    ist=r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ"
    out=[];header=None
    for raw in open(path,encoding="utf-8",newline="").read().split("\n"):
        if raw.startswith("# Prodotto il"):raw=re.sub(ist,"<istante>",raw)
        elif raw.startswith("# Istantanea:"):raw=re.sub("@"+ist,"@<istante>",raw)
        elif raw.startswith("# Identità dell'istantanea"):raw=re.sub(r"elaborato \(UTC\) "+ist,"elaborato (UTC) <istante>",raw)
        if raw.startswith("#") or raw=="":out.append(raw);continue
        row=next(_csv.reader([raw],delimiter=";"))
        if header is None:header=row;out.append(raw);continue
        if MESI_IN_CORSO and "passo" in header and "periodo" in header and row[header.index("passo")]=="mese" and row[header.index("periodo")] in MESI_IN_CORSO:
            if "copertura_pct" in header:row[header.index("copertura_pct")]="<copertura del mese in corso>"
            if "misura" in header and row[header.index("misura")]=="copertura_pct":
                for col in ("solo_valide","tutte_le_letture","effetto_delle_escluse"):row[header.index(col)]="<copertura del mese in corso>"
        out.append(";".join(row))
    return out
diversi=[n for n in nomi if rcC==0 and rcD==0 and senza_istante_reale(outC+"/"+n)!=senza_istante_reale(outD+"/"+n)]
info("caso eseguito: %s"%("il mese del periodo e' ancora in corso (%s): eccezione dichiarata, solo le celle di copertura delle righe di quel mese"%sorted(MESI_IN_CORSO) if MESI_IN_CORSO else "il mese del periodo e' chiuso: uguaglianza ESATTA, nessuna eccezione"))
check("due rapporti INDIPENDENTI dello stesso periodo CHIUSO con l'orologio VERO (nessun --prova-orologio): uscita 0, nessuna eccezione, uguali in tutti gli otto file salvo l'istante nelle tre righe che lo portano e, SE il mese e' ancora in corso, le sole celle di copertura delle sue righe mensili (dichiarato)",
      rcC==0 and rcD==0 and "Unhandled" not in oC+oD and "Exception" not in oC+oD and "OROLOGIO DI PROVA" not in oC+oD and not diversi and all(os.path.exists(outC+"/"+n) for n in nomi),(rcC,rcD,diversi,(oC+oD)[:300]))
check("i due rapporti con l'orologio vero non portano il segno dell'orologio di prova, e istantanea.json dice che l'orologio e' quello vero",
      all("OROLOGIO DI PROVA" not in open(o_+"/"+n,encoding="utf-8").read() for o_ in (outC,outD) for n in nomi+["istantanea.json"]) and '"orologio_di_prova": true' not in open(outC+"/istantanea.json",encoding="utf-8").read())
check("lo zip e il comando sulla stessa istantanea hanno anche lo stesso istantanea.json, byte per byte (stesso archivio, periodo, configurazione, modelli, algoritmi, dati)",
      zipf is not None and "istantanea.json" in nomi_zip and zipf.read("istantanea.json")==open(out2+"/istantanea.json","rb").read(),nomi_zip)
check("--prova-orologio fuori da --rapporto, o nel futuro, o scritto male: uscita 2 e una frase",run(["--controlla","--prova-orologio",iso(NOW)])[0]==2 and run(["--rapporto",WORK+"/x1","--da",GA,"--a",GB,"--prova-orologio","2999-01-01T00:00:00Z"])[0]==2 and run(["--rapporto",WORK+"/x2","--da",GA,"--a",GB,"--prova-orologio","ieri"])[0]==2)
# v0.4.43.1 correction cycle 2 (G-6): the branch «the month of the period is CLOSED -> EXACT equality» does not depend on the day this test runs. A copy of the archive gets readings of a Swiss day pair in a month
# that is over (5-6 January 2026) and two reports of that period are made with two DIFFERENT pinned instants T1 != T2, both after the end of January (and both in the past, so accepted): the data rows of the
# eight CSV files (the monthly rows included) must be BYTE-EQUAL; only the three lines that carry the instant of each report («Prodotto il», «Istantanea», «Identità dell'istantanea») and, in istantanea.json,
# the instant fields differ. No exception is made for any cell. (--rapporto starts no service: it reads the archive and exits.)
DB3=WORK+"/data/mese_chiuso.sqlite"
_s3=sqlite3.connect(DB);_d3=sqlite3.connect(DB3);_s3.backup(_d3);_s3.close();_d3.close()
_t=datetime.datetime(2026,1,4,23,tzinfo=UTC);_v=2000000;_righe=[]
while _t<=datetime.datetime(2026,1,6,23,tzinfo=UTC):
    _righe.append(("CNT","edificio/cnt","v",iso(_t),_v,"VALID",iso(_t),"","SENSORE"));_t+=datetime.timedelta(minutes=15);_v+=250
_c3=sqlite3.connect(DB3);_c3.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",_righe);_c3.commit();_c3.close()
env3=dict(env,RACCOGLITORE_DB=DB3)
T1,T2="2026-02-03T10:00:00Z","2026-02-20T15:30:00Z"
outE=WORK+"/rapporto_mese_chiuso_1";outF=WORK+"/rapporto_mese_chiuso_2"
rcE,oE=run(["--rapporto",outE,"--da","2026-01-05","--a","2026-01-06","--prova-orologio",T1],env3);rcF,oF=run(["--rapporto",outF,"--da","2026-01-05","--a","2026-01-06","--prova-orologio",T2],env3)
def righe_dati(path):
    return [l for l in open(path,encoding="utf-8",newline="").read().split("\n") if l and not l.startswith("#")]
def righe_nota_senza_istante(path):
    ist=r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ"
    return [re.sub(ist,"<istante>",l) for l in open(path,encoding="utf-8",newline="").read().split("\n") if l.startswith("#")]
check("due rapporti dello stesso periodo con DUE orologi di prova diversi (T1 %s, T2 %s), entrambi dopo la fine del mese (gennaio 2026), sullo stesso archivio: uscita 0 e il sigillo dell'orologio di prova"%(T1,T2),
      rcE==0 and rcF==0 and ("@"+T1) in oE and ("@"+T2) in oF and T1!=T2,(rcE,rcF,oE[:200],oF[:200]))
check("le RIGHE DI DATI degli otto file (anche quelle mensili, il mese e' chiuso) sono UGUALI byte per byte: nessuna eccezione, nessuna cella cambia con l'orologio",
      rcE==0 and rcF==0 and all(righe_dati(outE+"/"+n)==righe_dati(outF+"/"+n) and len(righe_dati(outE+"/"+n))>=1 for n in nomi),[n for n in nomi if righe_dati(outE+"/"+n)!=righe_dati(outF+"/"+n)])
check("la prova non e' vuota: totali.csv ha le righe del giorno e del mese (2026-01) del contatore",
      any(";mese;" in l and "2026-01" in l for l in righe_dati(outE+"/totali.csv")) and any(";giorno;" in l and "2026-01-05" in l for l in righe_dati(outE+"/totali.csv")),righe_dati(outE+"/totali.csv")[:4])
check("le righe di nota sono uguali salvo l'istante (le tre righe che lo portano) e il file ha solo quelle diverse nel testo: «Prodotto il», «Istantanea», «Identità dell'istantanea»",
      all(righe_nota_senza_istante(outE+"/"+n)==righe_nota_senza_istante(outF+"/"+n) for n in nomi) and
      all(sorted(i for i,(x,y) in enumerate(zip(open(outE+"/"+n,encoding="utf-8").read().split("\n"),open(outF+"/"+n,encoding="utf-8").read().split("\n"))) if x!=y)==sorted(i for i,x in enumerate(open(outE+"/"+n,encoding="utf-8").read().split("\n")) if x.startswith("# Prodotto il") or x.startswith("# Istantanea:") or x.startswith("# Identità dell'istantanea")) for n in nomi),"le righe diverse non sono solo le tre dell'istante")
head,rows,txt=csv("totali.csv")
check("totali.csv: intestazione con periodo, metodi e versione, famiglia «dati certi», la regola dei totali; UTF-8 senza BOM, punto decimale",
      any("totali v1" in l and "min-media-max v1" in l and l.rstrip().rstrip('"').endswith("versione del programma: 0.4.44.24") for l in head) and any(l.startswith("# Famiglia: dati certi.") for l in head) and any("Periodo: dal "+GA+" al "+GB in l for l in head) and any("23 o 25 ore" in l for l in head) and not txt.startswith("﻿"),head)
def riga(rows,**kw):
    x=[r for r in rows if all(r.get(k)==v for k,v in kw.items())];return x[0] if len(x)==1 else None
r=riga(rows,codice="CNT",passo="giorno",periodo=GA)
check("totali.csv, CNT giorno A: stato «parziale», 14 trovati, copertura 33.3, 6 aumenti",r is not None and r["tipo"]=="contatore" and r["stato"]=="parziale" and r["totale"]=="14" and r["copertura_pct"]=="33.3" and r["letture_o_aumenti"]=="6" and "50 %" in r["nota"],r)
r=riga(rows,codice="CNT",passo="giorno",periodo=GB)
check("totali.csv, CNT giorno B: «non calcolabile» scritto in parole, mai uno zero",r is not None and r["stato"]=="non calcolabile" and r["totale"]=="non calcolabile",r)
r=riga(rows,codice="ACQUA",passo="giorno",periodo=GA);r2=riga(rows,codice="ACQUA",passo="giorno",periodo=GB)
check("totali.csv, ACQUA: giorno A 11 (91.6 %), giorno B 10.5 (87.5 %), calcolabili, ciascuno con 1 aumento a cavallo di 2.5",r is not None and r2 is not None and (r["stato"],r["totale"],r["copertura_pct"],r["a_cavallo_numero"],r["a_cavallo_somma"])==("calcolabile","11","91.6","1","2.5") and (r2["stato"],r2["totale"],r2["copertura_pct"],r2["a_cavallo_numero"])==("calcolabile","10.5","87.5","1"),(r,r2))
r=riga(rows,codice="TEMP",passo="giorno",periodo=GB)
check("totali.csv, TEMP giorno B: minimo 20, media 20.5, massimo 26, 24 letture",r is not None and (r["tipo"],r["stato"],r["minimo"],r["media"],r["massimo"],r["letture_o_aumenti"],r["totale"])==("valore","calcolabile","20","20.5","26","24",""),r)
check("totali.csv ha anche le righe per mese (mesi interi)",any(r["passo"]=="mese" and r["codice"]=="ACQUA" and r["periodo"]==DA.strftime("%Y-%m") for r in rows))
head,rows,txt=csv("totali_esclusi.csv")
r=riga(rows,codice="CNT",passo="giorno",periodo=GA,motivo="INCREMENTO_FUORI_LIMITE");r2=riga(rows,codice="CNT",passo="giorno",periodo=GB,motivo="INCREMENTO_DOPO_CALO");r3=riga(rows,codice="ACQUA",passo="giorno",periodo="tutti",motivo="INCREMENTO_FUORI_LIMITE")
check("totali_esclusi.csv: famiglia «letture escluse» con la sua regola; CNT giorno A 1 fuori limite (100), giorno B 1 dopo un calo (1); ACQUA zero (certo)",
      any(l.startswith("# Famiglia: letture escluse. Regola degli aumenti esclusi") for l in head) and any("contatore v1" in l for l in head) and r is not None and (r["numero"],r["somma"])==("1","100") and r2 is not None and (r2["numero"],r2["somma"])==("1","1") and r3 is not None and r3["numero"]=="0",(head[-1:],r,r2,r3))
head,rows,txt=csv("totali_raffronto.csv")
r=riga(rows,codice="CNT",passo="giorno",periodo=GA,misura="totale");r2=riga(rows,codice="CNT",passo="giorno",periodo=GA,misura="cali");r3=riga(rows,codice="CNT",passo="giorno",periodo=GA,misura="copertura_pct")
check("totali_raffronto.csv: famiglia «raffronto»; CNT giorno A: solo valide «non calcolabile», tutte 42, effetto «non calcolabile»; cali 0 e 1; copertura 33.3 e 91.6",
      any(l.startswith("# Famiglia: raffronto.") for l in head) and r is not None and (r["solo_valide"],r["tutte_le_letture"],r["effetto_delle_escluse"])==("non calcolabile","42","non calcolabile") and r2 is not None and (r2["solo_valide"],r2["tutte_le_letture"])==("0","1") and (r3["solo_valide"],r3["tutte_le_letture"])==("33.3","91.6"),(r,r2,r3))
r=riga(rows,codice="ACQUA",passo="giorno",periodo=GA,misura="totale")
check("totali_raffronto.csv, ACQUA giorno A: 11, 11, effetto 0",r is not None and (r["solo_valide"],r["tutte_le_letture"],r["effetto_delle_escluse"])==("11","11","0"),r)
head,rows,txt=csv("eventi.csv")
ev=[r for r in rows if r["codice"]=="CO2" and r["riga"]=="evento"];tot=riga(rows,codice="CO2",riga="totale_eventi");sil=[r for r in rows if r["codice"]=="CO2" and r["riga"]=="silenzio"];ts=riga(rows,codice="CO2",riga="totale_silenzi")
# the report is about WHOLE days: on days A and B the coverage of CO2 is far below 50 % → the events found are «parziali» and their number is «non calcolabile»
check("eventi.csv: famiglia «dati certi», metodi superamenti v2 e silenzio v1; i 2 eventi trovati di CO2 sono «parziali» (giorni interi: copertura sotto il 50 %) e il numero e' «non calcolabile»",
      any(l.startswith("# Famiglia: dati certi.") for l in head) and any("superamenti v2" in l and "silenzio v1" in l for l in head) and any("non manda avvisi" in l for l in head) and len(ev)==2 and all(r["parziale"]=="si" for r in ev)
      and (ev[0]["inizio_utc"],ev[0]["fine_utc"],ev[0]["durata_secondi"],ev[0]["tempo_oltre_soglia_secondi"],ev[0]["episodi"],ev[0]["estremo"])==(iso(MB+H(8)),iso(MB+H(8)+MIN(50)),"3000","2100","2","1300") and tot is not None and tot["numero"]=="non calcolabile" and "pausa 30 min" in tot["nota"],(ev,tot))
# silences of CO2 in days A and B (useful period from the first reading, 07:00 of day B, to the end of day B), N = 60 minutes:
# 12:55–14:00 = 3900 s, and from 15:05 (14:05 + 60 min) to midnight = 8 h 55 min = 32100 s → 2 silences, 36000 s
check("eventi.csv, silenzi di CO2: 2 (12:55–14:00 e 15:05–24:00), 36'000 secondi in tutto",len(sil)==2 and [(r["inizio_utc"],r["fine_utc"],r["durata_secondi"]) for r in sil]==[(iso(MB+H(12)+MIN(55)),iso(MB+H(14)),"3900"),(iso(MB+H(15)+MIN(5)),iso(MC),"32100")] and ts is not None and ts["numero"]=="2" and ts["durata_secondi"]=="36000" and "60 min" in ts["nota"],(sil,ts))
head0,rows0,_=csv("superamenti.csv")
check("i file di prima ci sono ancora, con le loro colonne (superamenti.csv: metodo superamenti v1)",any("superamenti v1" in l for l in head0) and os.path.exists(out+"/copertura.csv") and os.path.exists(out+"/escluse.csv") and os.path.exists(out+"/raffronto.csv"))
check("il rapporto non ha cambiato nessuna lettura",impronta()==PRIMA)

ll=open(LOG,"rb").read().decode("utf-8","replace")
check("nessuna eccezione non gestita nel log",not re.search(r"Unhandled exception|fail: |Exception:|   at Swiss",ll),[l for l in ll.splitlines() if re.search(r"Unhandled|fail:|Exception:",l)][:5])
check("la chiave non e' nel log",KEY not in ll)
broker.stop()
print("\nTOTALE: %d controlli, %d riusciti, %d FAIL"%(ok+fail,ok,fail))
sys.exit(1 if fail else 0)
