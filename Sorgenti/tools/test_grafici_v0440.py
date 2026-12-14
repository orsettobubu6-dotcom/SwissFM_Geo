# v0.4.40 - "Grafici in tempo reale, curva del modello, sensori di prova" (docs/designs/analisi-telemetria.md, sezione 22) del Raccoglitore, end to end: il programma costruito
# come processo vero (`dotnet <dll>`), l'interfaccia HTTP sulla porta 18766, un broker MQTT vero (amqtt, porta 18885) solo nella seconda parte (le porte vietate non
# si usano mai), RACCOGLITORE_SENZA_BROWSER=1 sempre.
#   Parte 1 (nessun file di configurazione, nessun broker): «Prova con sensori finti» dalla rotta della pagina; file separati; l'archivio vero byte per byte uguale prima e dopo;
#           la rotta dei grafici (primo disegno e aggiornamenti dal cursore); le quattro stranezze volute; le rotte /api/* non vedono i sensori finti senza «finti=si» e
#           GET /api/letture mai; i rifiuti delle due rotte di scrittura, costruiti a mano; rimozione (nessun file resta); riavvio (restano attivi).
#   Parte 2 (sensori veri con un broker vero, con la chiave): veri e finti insieme; sensori.json e l'archivio vero non cambiano; GET /api/letture restituisce solo letture vere;
#           modello nel formato di EnergyPlus accettato e disegnato, modello di CityEnergyAnalyst come prima; rapporto ed esportazione senza sensori finti, rapporto a parte;
#           prefisso PROVA- rifiutato; rimozione con sensori veri presenti.
#   Parte 3 (misure): 12 sensori x 7 giorni a una lettura al minuto (120'960 letture): tempo e byte del primo disegno e di un aggiornamento.
# Uso (serve un Raccoglitore Release costruito, `pip install amqtt paho-mqtt`):
#   python3 tools/test_grafici_v0440.py <radice del repository> <cartella di lavoro vuota>
# Esce con 1 se un controllo fallisce.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import http.client as _hc
import os,sys,time,subprocess,json,shutil,sqlite3,re,datetime,signal,threading,asyncio,zipfile,io,hashlib,urllib.parse,statistics
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2])
DLL=ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK+"/data")
DATA=WORK+"/data";CFG=DATA+"/sensori.json";DB=DATA+"/sensori.sqlite";PDB=DATA+"/prova.sqlite";LOG=WORK+"/raccoglitore.log"
MQTT_PORT=18885;HTTP_PORT=18766
HOSTP="127.0.0.1:%d"%HTTP_PORT
KEY="chiave-di-prova-0440-abcdefghijklmnop"
env=dict(os.environ,RACCOGLITORE_CONFIG=CFG,RACCOGLITORE_DB=DB,RACCOGLITORE_SENZA_BROWSER="1",RACCOGLITORE_PORTA=str(HTTP_PORT),NO_PROXY="*",DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_NOLOGO="1")
ok=fail=0
def sec(t):print("\n== "+t,flush=True)
def check(name,cond,detail=""):
    global ok,fail
    if cond:ok+=1
    else:fail+=1
    print(("  PASS " if cond else "  FAIL ")+name+((" | "+str(detail)[:1500]) if (detail!="" and not cond) else ""),flush=True)
def info(t):print("       "+t,flush=True)
UTC=datetime.timezone.utc
def iso(dt):return dt.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
def sql(db,qq,a=()):
    c=sqlite3.connect("file:"+db+"?mode=ro",uri=True,timeout=60)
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

USE_KEY=False
def http(method,path,body=None,headers=None,timeout=120,raw=None):
    h={"Host":HOSTP};h.update(headers or {})
    c=_hc.HTTPConnection("127.0.0.1",HTTP_PORT,timeout=timeout)
    try:
        data=raw if raw is not None else (json.dumps(body).encode() if body is not None else None)
        c.request(method,path,body=data,headers=h);r=c.getresponse();b=r.read()
        return r.status,{k.lower():v for k,v in r.getheaders()},b
    except Exception as e:return 0,{},repr(e).encode()
    finally:c.close()
def get(path,key=None):
    k=USE_KEY if key is None else key
    s,h,b=http("GET",path,headers={"X-Chiave":KEY} if k else None)
    try:return s,json.loads(b)
    except Exception:return s,None
TOKEN=None
PAGE={"Origin":"http://"+HOSTP,"Sec-Fetch-Site":"same-origin"}
def token():
    global TOKEN
    s,h,b=http("GET","/pagina/configurazione",headers=PAGE);TOKEN=json.loads(b)["gettone"];return TOKEN
def post(path,body,headers=None,raw=None):
    h=dict(PAGE);h.update({"Content-Type":"application/json","X-Gettone":TOKEN});h.update(headers or {})
    h={k:v for k,v in h.items() if v is not None}
    s,hh,b=http("POST",path,body=body,headers=h,raw=raw)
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
def up():return get("/pagina/stato",key=False)[0]==200
def q(**kw):return urllib.parse.urlencode(kw)
def sha(path):
    return hashlib.sha256(open(path,"rb").read()).hexdigest() if os.path.exists(path) else None
def real_bytes():return {n:sha(DATA+"/"+n) for n in ("sensori.json","sensori.sqlite","sensori.sqlite-wal")}
def real_dump():
    return {t:sql(DB,"SELECT * FROM "+t+" ORDER BY 1") for t in ("letture","scarti","modifiche","stime","archivio_meta")}
def files():return sorted(os.listdir(DATA))
AVVIA="/pagina/configurazione/sensori-finti/avvia";TOGLI="/pagina/configurazione/sensori-finti/togli"
FINTI=["PROVA-CO2","PROVA-TEMPERATURA","PROVA-POTENZA","PROVA-ENERGIA","PROVA-ENERGIA-CLIMA","PROVA-ENERGIA-LUCI","PROVA-ENERGIA-PRESE"]   # v0.4.41 (design 23.5): the four of 0.4.40 and three sub-counters
O=[0,0,0,0,0,0,0.05,0.30,0.70,0.90,1.00,0.95,0.50,0.85,1.00,0.90,0.70,0.40,0.15,0.05,0,0,0,0]

# =====================================================================================================================
sec("Parte 1 · primo avvio senza configurazione e senza broker: «Prova con sensori finti»")
start();check("il programma parte senza file di configurazione",wait(up,40))
s,st=get("/pagina/stato")
check("all'inizio nessun sensore finto: sensori_di_prova.attivi falso, nessun sensore, la riga delle viste non c'e'",s==200 and st["sensori_di_prova"]=={"attivi":False,"sensori":0,"frase":None,"avviso":None} and st["sensori"]==[] and st["in_alto"]["viste"] is False,st.get("sensori_di_prova"))
check("versione 0.4.44.24",st.get("versione")=="0.4.44.24",st.get("versione"))
check("all'inizio nella cartella dei dati c'e' solo l'archivio vero (nessun sensori.json, nessun file di prova)",all(f.startswith("sensori.sqlite") for f in files()) and not os.path.exists(CFG),files())
s,g0=get("/pagina/grafici")
check("GET /pagina/grafici senza sensori: 200, nessuna tessera, periodo 1h (quello d'apertura), ogni 5 secondi",s==200 and g0["tessere"]==[] and g0["periodo"]=="1h" and g0["ogni_secondi"]==5 and g0["metodo"]=="tessera v1" and g0["a_secondi"]-g0["da_secondi"]==3600,g0)
PRIMA=real_bytes();DUMP0=real_dump()
token()
t0=time.time();s,j=post(AVVIA,{});dt_avvia=time.time()-t0
check("POST …/sensori-finti/avvia con corpo {}: 200, sensori di prova attivi (7 dalla 0.4.41)",s==200 and j.get("ok") is True and j["sensori_di_prova"]["attivi"] is True and j["sensori_di_prova"]["sensori"]==7 and j["sensori_di_prova"]["frase"].startswith("DATI INVENTATI: sensori di prova attivi."),(s,j))
info("avvio dei sensori finti (21 giorni di passato generati): %.2f s"%dt_avvia)
CREATI=datetime.datetime.now(UTC)
check("22.C.3 file separati: prova.json, prova.sqlite, prova_modello.csv accanto all'archivio vero; nessun sensori.json e' stato creato",
      {"prova.json","prova.sqlite","prova_modello.csv"}<=set(files()) and not os.path.exists(CFG) and all(f.startswith(("prova","sensori.sqlite")) for f in files()),files())
check("22.C.3 l'archivio vero e' byte per byte quello di prima (file e registro WAL)",real_bytes()==PRIMA,(PRIMA,real_bytes()))
pj=json.load(open(DATA+"/prova.json",encoding="utf-8"))
check("prova.json: attivi, seme 4040, metodo, istanti; nessun elenco di sensori da modificare",pj.get("attivi") is True and pj.get("seme")==4040 and pj.get("metodo")=="sensori finti v4" and re.fullmatch(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ",pj.get("creati_utc","")) and pj.get("origine_utc","").endswith("T23:00:00Z") and "sensori" not in pj and "DATI INVENTATI" in pj.get("nota",""),pj)
s,st=get("/pagina/stato")
check("22.C.4/8 stato della pagina: 7 sensori (dalla 0.4.41), tutti «finto», nome con «(finto)»; il riepilogo conta 0 sensori veri; la riga delle viste c'e'; i primi passi restano da fare",
      s==200 and [x["codice"] for x in st["sensori"]]==FINTI and all(x["finto"] is True and x["nome"].endswith(" (finto)") for x in st["sensori"]) and st["riepilogo"]=={"sensori":0,"trasmettono":0,"muti":0,"mai_trasmesso":0}
      and st["in_alto"]["viste"] is True and st["primi_passi"]["in_corso"]==1 and st["sensori_di_prova"]["attivi"] is True,st.get("riepilogo"))
# v0.4.43.3 correction cycle 1 (root cause of the flaky «PROVA-POTENZA FERMO»): by design (oddity d, SensoriFinti.cs) the invented POWER sensor is silent from 02:00 to 02:19 SOLAR time (UTC+1: 01:00-01:19 UTC), live emission included.
# A run that starts in those 20 minutes finds it with a last reading that is minutes old: FERMO, correctly. The check does not depend on the program but on the HOUR the test is started: in that window the power sensor is only required
# to have a last reading (the past), every other sensor must be «aggiornato» as always.
_ora_s=datetime.datetime.now(UTC)+datetime.timedelta(hours=1)
_silenzio_potenza=_ora_s.hour==2 and _ora_s.minute<30   # the 20 silent minutes plus a margin for the time the test takes to reach this check
info("ora solare all'avvio della prova: %02d:%02d%s"%(_ora_s.hour,_ora_s.minute," (finestra di silenzio voluto della potenza: PROVA-POTENZA non e' richiesto «aggiornato»)" if _silenzio_potenza else ""))
check("i sensori finti hanno gia' un'ultima lettura e sono «aggiornato» (la potenza, tranne nei suoi 20 minuti di silenzio voluto delle 02:00 solari, per i quali basta l'ultima lettura del passato)",all(x["ultima"] is not None and (x["freschezza"]["stato"]=="AGGIORNATO" or (_silenzio_potenza and x["codice"]=="PROVA-POTENZA")) for x in st["sensori"]),[(x["codice"],x["freschezza"]["stato"]) for x in st["sensori"]])

sec("22.C.2 il passato di 21 giorni (v0.4.42, «sensori finti v4») e le quattro stranezze volute (lette dall'archivio di prova)")
# v0.4.41 (23.10): the past is made of the whole minutes observed before the creation: the live instants (every 5 seconds) that the generator writes in the same second as the creation, between the last
# whole minute and the creation, are not (they were 3 per sensor in one run on a busy machine: a flaky count, not a change of the program)
n=dict(sql(PDB,"SELECT codice,COUNT(*) FROM letture WHERE ricevuta_utc=(SELECT MIN(ricevuta_utc) FROM letture) AND osservata_utc<? AND substr(osservata_utc,18,2)='00' GROUP BY codice",(pj["creati_utc"],)))
# by hand (v4): 21 days = 30'240 minutes; the power is silent 20 minutes a day (02:00-02:19 solar) → 30'240 − 21 × 20 = 29'820; a sub-counter every 5 minutes: 21 × 288 = 6'048
check("passato di 21 giorni: 30'240 letture per sensore (una al minuto), 29'820 per la potenza (20 minuti di buco al giorno), 6'048 per ogni sottocontatore (una ogni 5 minuti)",n=={"PROVA-CO2":30240,"PROVA-TEMPERATURA":30240,"PROVA-ENERGIA":30240,"PROVA-POTENZA":29820,"PROVA-ENERGIA-CLIMA":6048,"PROVA-ENERGIA-LUCI":6048,"PROVA-ENERGIA-PRESE":6048},n)
qual=sql(PDB,"SELECT codice,qualita,motivo,COUNT(*) FROM letture WHERE qualita<>'VALID' GROUP BY 1,2,3 ORDER BY 1")
check("stranezze: una lettura «da verificare» del contatore (contatore che torna indietro) e una «rifiutata» della temperatura (valore impossibile) PER OGNI GIORNO del passato (21): qualita' e motivo dati dalla regola d'arrivo",
      qual==[("PROVA-ENERGIA","SUSPECT","INDICE_IN_CALO",21),("PROVA-TEMPERATURA","REJECTED","VALORE_IMPOSSIBILE",21)],qual)
odd=sql(PDB,"SELECT osservata_utc,valore_milli FROM letture WHERE qualita<>'VALID' ORDER BY codice,osservata_utc")
check("ogni giorno alle 03:17:00 e alle 04:42:00 dell'ora solare (02:17 e 03:42 UTC), in 21 giorni diversi; la temperatura rifiutata e' sempre 999 °C",len(odd)==42 and all(x[0].endswith("T02:17:00Z") for x in odd[:21]) and all(x[0].endswith("T03:42:00Z") and x[1]==999000 for x in odd[21:])
      and len({x[0][:10] for x in odd[:21]})==21 and len({x[0][:10] for x in odd[21:]})==21,odd[:3])
gap=sql(PDB,"SELECT COUNT(*) FROM letture WHERE codice='PROVA-POTENZA' AND substr(osservata_utc,12,2)='01' AND CAST(substr(osservata_utc,15,2) AS INTEGER)<20")[0][0]
check("buco della potenza: nessuna lettura fra le 02:00 e le 02:19 solari (01:00-01:19 UTC)",gap==0,gap)
mx=sql(PDB,"SELECT MAX(valore_milli),MIN(valore_milli) FROM letture WHERE codice='PROVA-CO2'")[0]
check("superamento: la CO₂ passa i 1000 ppm nelle 24 ore (massimo fra 1089 e 1271), minimo di notte fra 405 e 435",1089000<=mx[0]<=1271000 and 405000<=mx[1]<=435000,mx)
a_=CREATI;da_=a_-datetime.timedelta(hours=24)
s,sup=get("/pagina/analisi/superamenti?"+q(codice="PROVA-CO2",soglia="CO2-1000",da=iso(da_),a=iso(a_)))
check("la soglia «CO₂ sopra 1000 ppm (finto)» ha episodi nelle ultime 24 ore; la risposta dice «dati_inventati»",s==200 and sup["calcolabile"] and sup["totali"]["episodi"]>=1 and sup["dati_inventati"].startswith("DATI INVENTATI"),sup if s!=200 else (sup.get("totali"),sup.get("dati_inventati")))
# v0.4.43 (O-5) · independent of the time of day: the window is the 24 hours that end at the last 12:00 UTC before the creation (so it ALWAYS holds exactly one whole hole, 01:00-01:20 UTC of
# one day, and never half of one at an end; the last 24 hours before the creation would hold half a hole when the program is started between 02:00 and 02:20 solar time)
fine_=CREATI.replace(hour=12,minute=0,second=0,microsecond=0)
if fine_>CREATI:fine_-=datetime.timedelta(days=1)
fa_=fine_;fda_=fa_-datetime.timedelta(hours=24)
s,cov=get("/pagina/analisi/copertura?"+q(codice="PROVA-POTENZA",da=iso(fda_),a=iso(fa_)))
# by hand: 20 minutes of silence; covered until 2·T = 2 minutes after the last reading (01:59:00 + 2 min = 02:01): the hole is 02:01-02:20 = 19 minutes of 1'440 → 98.6 %
check("copertura della potenza in 24 ore intere (da 12:00 a 12:00 UTC): un buco di 19 minuti (20 di silenzio meno 2·T coperti, piu' il minuto fino alla lettura), 98.6 %",s==200 and cov["calcolabile"] and cov["buchi"]["numero"]==1 and cov["buchi"]["durata_totale_secondi"]==1140 and cov["base"]["copertura_pct"]==98.6,cov.get("buchi") if s==200 else cov)

sec("22.A la rotta dei grafici: primo disegno")
s,g=get("/pagina/grafici?periodo=1h")
T={t["codice"]:t for t in g["tessere"]} if s==200 else {}
check("sette tessere (quattro fino alla 0.4.40), nell'ordine dei sensori, tutte «finto», stesso asse (da/a), cursore, firma, «dati_inventati»",s==200 and list(T)==FINTI and all(t["finto"] for t in g["tessere"]) and g["a_secondi"]-g["da_secondi"]==3600 and g["cursore"].startswith("c1~") and len(g["firma"])==16 and g["dati_inventati"].startswith("DATI INVENTATI") and g["ricarica"] is False,list(T))
check("le colonne dei punti sono dichiarate",g.get("colonne_punti",[None])[0]=="secondi_unix" and len(g["colonne_punti"])==4 and len(g["colonne_gradini"])==3 and len(g["colonne_modello"])==2)
co=T["PROVA-CO2"]
check("tessera di un valore del momento: disegno «linea», punti [secondi, millesimi, qualita', inizio tratto] dentro la finestra e in ordine, soglia a 1000, ultima lettura, freschezza, conteggi",
      co["disegno"]=="linea" and len(co["punti"])>=60 and all(len(p)==4 and g["da_secondi"]<=p[0]<=g["a_secondi"] for p in co["punti"]) and [p[0] for p in co["punti"]]==sorted(p[0] for p in co["punti"]) and co["punti"][0][3]==1
      and co["soglie"]==[{"codice":"CO2-1000","nome":"CO₂ sopra 1000 ppm (finto)","confronto":"sopra","valore_milli":1000000,"valore":"1000"}] and co["ultima"]["qualita"]=="VALID" and co["freschezza"]["stato"]=="AGGIORNATO" and co["conteggi"]["valide"]==len(co["punti"]) and co["modello"] is None,
      (co["disegno"],len(co["punti"]),co["soglie"],co["conteggi"],co["modello"]))
en=T["PROVA-ENERGIA"]
check("tessera di un contatore: disegno «gradini» in kWh/h (consumo all'ora, non l'indice), gradini [da, a, millesimi all'ora] consecutivi di un minuto",
      en["disegno"]=="gradini" and en["unita_disegno"]=="kWh/h" and len(en["gradini"])>=55 and all(x[1]-x[0]==60 and x[2]>0 for x in en["gradini"]) and en["riduzione"]["metodo"]=="gradini v1" and "non_disegnati" in en,(en["disegno"],en.get("unita_disegno"),len(en.get("gradini",[])),en.get("gradini",[])[:3]))
# by hand (v3, a small office): an hour of the counter is 3.0 + 12.0·O[h]·f kWh with f between 0.90 and 1.10 → a step is between 3.0 + 10.8·O and 3.0 + 13.2·O kWh/h (± 0.07 for the thousandth in a minute)
def atteso(sec_,v):
    h=((sec_//3600)+1)%24;o=O[h];return 3000+10800*o-70<=v<=3000+13200*o+70
check("ogni gradino sta fra 3.0 + 10.8·O[h] e 3.0 + 13.2·O[h] kWh/h dell'ora solare in cui cade (il profilo del generatore)",all(atteso(x[0],x[2]) for x in en["gradini"]),[x for x in en["gradini"] if not atteso(x[0],x[2])][:5])
mo=en["modello"]
# by hand: the invented model expects 0.9·(3.0 + 12.0·O[h]) kWh for the solar hour h = (UTC hour + 1) mod 24, in thousandths
def modello_atteso(sec_):return round(900*(3.0+12.0*O[((sec_//3600)+1)%24]))
check("22.B curva del modello sul contatore: disegnata, «Previsto dal modello (anno tipo)», famiglia raffronto, formato EnergyPlus dichiarato, un gradino per ogni ora intera che tocca la finestra (2), valori = 0.9·(3.0 + 12.0·O[h])",
      mo is not None and mo["disegnata"] is True and mo["etichetta"]=="Previsto dal modello (anno tipo)" and mo["famiglia"]=="RAFFRONTO" and mo["etichetta_famiglia"]=="raffronto" and mo["metodo"]=="curva del modello v1" and mo["unita"]=="kWh/h"
      and mo["modello"]["codice"]=="PROVA-MODELLO" and mo["modello"]["formato"]=="ENERGYPLUS" and mo["modello"]["formato_frase"].startswith("Modello nel formato di EnergyPlus: colonna in J portata a kWh")
      and len(mo["curva"]) in (1,2) and all(c[0]%3600==0 and c[1]==modello_atteso(c[0]) for c in mo["curva"]) and mo["curva"][0][0]<=g["da_secondi"]<mo["curva"][0][0]+3600,mo)
check("22.B un sensore di CO₂, di temperatura (o una potenza senza modello) non ha curva e non e' un errore",all(T[c]["modello"] is None for c in FINTI[:3]))
s,g7=get("/pagina/grafici?periodo=7g&punti=100")
T7={t["codice"]:t for t in g7["tessere"]}
check("periodo lungo: le linee sono ridotte a 100 punti con «riduzione v1» e lo dicono («Grafico ridotto a N punti su M…»); i gradini del contatore sono uniti e lo dicono",
      s==200 and len(T7["PROVA-CO2"]["punti"])<=100 and T7["PROVA-CO2"]["riduzione"]["ridotto"] is True and T7["PROVA-CO2"]["riduzione"]["metodo"]=="riduzione v1" and T7["PROVA-CO2"]["riduzione"]["frase"].startswith("Grafico ridotto a ")
      and " punti su " in T7["PROVA-CO2"]["riduzione"]["frase"] and T7["PROVA-ENERGIA"]["riduzione"]["ridotto"] is True and len(T7["PROVA-ENERGIA"]["gradini"])<=100+sum(T7["PROVA-ENERGIA"]["non_disegnati"].values()) and "consumo medio di più aumenti consecutivi" in T7["PROVA-ENERGIA"]["riduzione"]["frase"],
      (T7["PROVA-CO2"]["riduzione"],T7["PROVA-ENERGIA"]["riduzione"]))
check("periodo lungo: il buco della potenza resta un buco (piu' di un tratto) e nel contatore la lettura «da verificare» lascia un vuoto contato (un aumento su un buco o dopo un calo)",
      T7["PROVA-POTENZA"]["riduzione"]["tratti"]>=2 and sum(p[3] for p in T7["PROVA-POTENZA"]["punti"])>=2 and sum(T7["PROVA-ENERGIA"]["non_disegnati"].values())>=1,(T7["PROVA-POTENZA"]["riduzione"],T7["PROVA-ENERGIA"]["non_disegnati"]))
check("periodo lungo: la lettura «da verificare» del contatore non e' un punto di un'altra tessera; la «rifiutata» della temperatura e' contata e non disegnata",T7["PROVA-TEMPERATURA"]["conteggi"]["rifiutate"]==7 and all(p[1]<100000 for p in T7["PROVA-TEMPERATURA"]["punti"]) and T7["PROVA-ENERGIA"]["conteggi"]["da_verificare"]==7,(T7["PROVA-TEMPERATURA"]["conteggi"],T7["PROVA-ENERGIA"]["conteggi"]))
for bad,what in (("periodo=2h","periodo"),("periodo=1h&punti=5","punti"),("periodo=1h&punti=501","punti"),("periodo=","periodo")):
    s,j=get("/pagina/grafici?"+bad);check("parametro errato «%s»: 400 con una frase"%bad,s==400 and what in j.get("errore",""),(s,j))

sec("22.A aggiornamento: solo cio' che e' nuovo dopo il cursore")
cur=g["cursore"];last_co=co["punti"][-1][0];last_en=en["gradini"][-1][1]
upd=None
def nuovo():
    global upd
    s,u=get("/pagina/grafici?periodo=1h&dopo="+urllib.parse.quote(cur))
    if s!=200 or u["ricarica"]:return False
    x={t["codice"]:t for t in u["tessere"]}
    if "punti_nuovi" in x["PROVA-CO2"] and len(x["PROVA-CO2"]["punti_nuovi"])>0:upd=u;return True
    return False
check("entro 20 secondi un aggiornamento porta punti nuovi senza ricaricare",wait(nuovo,20,0.5),upd)
U={t["codice"]:t for t in upd["tessere"]}
pn=U["PROVA-CO2"]["punti_nuovi"]
check("i punti nuovi sono tutti DOPO l'ultimo del primo disegno, multipli di 5 secondi, non sono un inizio di tratto; la risposta porta ultima lettura e freschezza di ogni sensore",
      all(p[0]>last_co and p[0]%5==0 and p[3]==0 for p in pn) and len(upd["tessere"])==7 and all("ultima" in t and "freschezza" in t for t in upd["tessere"]) and U["PROVA-CO2"]["conteggi_nuovi"]["valide"]==len(pn),pn)
check("l'aggiornamento e' piccolo: niente punti vecchi, niente curva del modello, niente soglie",all("punti" not in t and "modello" not in t and "soglie" not in t and "gradini" not in t for t in upd["tessere"]) and "colonne_punti" not in upd)
s,u2=get("/pagina/grafici?periodo=1h&dopo="+urllib.parse.quote(upd["cursore"]))
seen={p[0] for p in pn}
check("dal cursore nuovo nessun punto e' dato due volte",s==200 and u2["ricarica"] is False and all(p[0] not in seen for t in u2["tessere"] if t["codice"]=="PROVA-CO2" for p in t.get("punti_nuovi",[])),u2)
def gradino_nuovo():
    s,u=get("/pagina/grafici?periodo=1h&dopo="+urllib.parse.quote(cur))
    x={t["codice"]:t for t in u["tessere"]} if s==200 and not u["ricarica"] else {}
    gn=x.get("PROVA-ENERGIA",{}).get("gradini_nuovi")
    return bool(gn) and all(z[1]>last_en and z[1]-z[0]==60 for z in gn)
check("entro 75 secondi il contatore (una lettura al minuto) porta un gradino nuovo di un minuto, dopo l'ultimo gia' disegnato",wait(gradino_nuovo,75,1.0))
for bad in ("xyz","c1~a~b~c~d~e~f",cur.replace("~1h","~6h"),cur.rsplit("~",2)[0]+"~0000000000000000~1h"):
    s,u=get("/pagina/grafici?periodo=1h&dopo="+urllib.parse.quote(bad))
    check("un cursore non valido, di un altro periodo o di un'altra configurazione: «ricarica» vero, nessuna tessera",s==200 and u["ricarica"] is True and u["tessere"]==[],(bad,u))

sec("22.A tessera ingrandita")
s,d=get("/pagina/grafici/dettaglio?"+q(codice="PROVA-ENERGIA",periodo="24h"))
cf=d.get("confronto") or {}
check("contatore, 24 ore: tessera con al piu' 500 gradini, statistiche dell'indice (dati certi), copertura (copertura v1) calcolabile",
      s==200 and d["tessera"]["codice"]=="PROVA-ENERGIA" and len(d["tessera"]["gradini"])<=502 and d["statistiche"]["famiglia"]=="DATI_CERTI" and d["statistiche"]["letture_valide"]>=1439 and float(d["statistiche"]["minimo"])>=12000 and float(d["statistiche"]["massimo"])>float(d["statistiche"]["minimo"])
      and d["copertura"]["calcolabile"] and d["copertura"]["metodo"]=="copertura v1" and d["dati_inventati"].startswith("DATI INVENTATI"),d.get("statistiche"))
sv=cf.get("solo_valide",{})
# 24 hours that start at any instant hold 23 whole UTC hours (24 only when the window starts exactly on an hour)
# by hand: a day of the counter is 72.0 + 101.4·f kWh (163.3 … 183.5), the model expects 0.9·(72.0 + 101.4) = 156.06 kWh: the difference is between about +4.6 % and +17.6 %
check("22.B differenza misurato − previsto nei termini di «confronto v1»: famiglia raffronto, ore usate su ore intere della finestra, scarto fra 0 e +25 % del previsto, i limiti scritti",
      cf.get("famiglia")=="RAFFRONTO" and cf.get("metodo")=="confronto v1" and sv.get("calcolabile") is True and sv["ore_del_periodo"] in (23,24) and sv["ore_usate"]>=20 and 0<sv["totale"]["scarto_pct"]<25 and float(sv["totale"]["scarto_kwh"])>0 and len(cf["limiti"])>=3 and cf["modello"]["formato"]=="ENERGYPLUS",sv.get("totale") or cf)
s,d=get("/pagina/grafici/dettaglio?"+q(codice="PROVA-CO2",periodo="15m"))
# by hand: the sensors were created a moment ago: the 15 minutes hold the 15 readings of the past (one a minute) plus the live ones (one every five seconds since the creation):
# at least 15, at most 181 (15 minutes of five-second instants); mean between minimum and maximum
check("valore del momento, 15 minuti: minimo ≤ media ≤ massimo sulle valide, nessun confronto (non c'e' un modello), punti non ridotti",
      s==200 and d["confronto"] is None and 15<=d["statistiche"]["letture_valide"]<=181 and float(d["statistiche"]["minimo"])<=float(d["statistiche"]["media"])<=float(d["statistiche"]["massimo"]) and d["tessera"]["riduzione"]["ridotto"] is False,d.get("statistiche"))
s,j=get("/pagina/grafici/dettaglio?codice=NON-ESISTE&periodo=1h");check("sensore sconosciuto: 404",s==404,(s,j))
s,j=get("/pagina/grafici/dettaglio?periodo=1h");check("senza codice: 400",s==400,(s,j))

sec("22.C.5 che cosa esce dal programma: /api/* non vede i sensori finti senza «finti=si»; GET /api/letture mai")
s,l=get("/api/letture");s2,l2=get("/api/letture?finti=si");s3,l3=get("/api/letture?"+q(da=iso(da_),limite=1000))
check("GET /api/letture: nessuna lettura (l'archivio vero e' vuoto), anche con finti=si, anche con «da»; stesse chiavi di sempre",s==200 and l["letture"]==[] and l2["letture"]==[] and l3["letture"]==[] and set(l)=={"letture","ultimo_id","altre","archivio_id"} and l["ultimo_id"]==0,(l,l2))
s,a1=get("/api/stato");s2,a2=get("/api/stato?finti=si")
check("GET /api/stato: nessun sensore, ma dice che i sensori di prova sono attivi; con finti=si li elenca, segnati",s==200 and a1["sensori"]==[] and a1["sensori_di_prova"]["attivi"] is True and a1["sensori_di_prova"]["sensori"]==7 and [x["codice"] for x in a2["sensori"]]==FINTI and all(x["finto"] for x in a2["sensori"]),(a1.get("sensori"),a1.get("sensori_di_prova")))
per={"da":iso(da_),"a":iso(a_)}
for path,arg in (("/api/serie",{"codice":"PROVA-CO2"}),("/api/analisi/copertura",dict(per,codice="PROVA-CO2")),("/api/analisi/escluse",dict(per,codice="PROVA-CO2")),("/api/analisi/raffronto",dict(per,codice="PROVA-CO2")),
                 ("/api/analisi/totali",dict(per,codice="PROVA-ENERGIA")),("/api/analisi/silenzio",dict(per,codice="PROVA-CO2")),("/api/analisi/superamenti",dict(per,codice="PROVA-CO2",soglia="CO2-1000")),
                 ("/api/analisi/confronto",dict(per,modello="PROVA-MODELLO")),("/api/grafici/dettaglio",{"codice":"PROVA-CO2","periodo":"1h"})):
    s,j=get(path+"?"+q(**arg));s2,j2=get(path+"?"+q(finti="si",**arg))
    check("%s di un sensore finto: 404 senza «finti=si», 200 con"%path,s==404 and s2==200,(s,s2,j if s!=404 else j2))
    if s2==200 and path.startswith("/api/analisi"):check("  … e la risposta dice «dati_inventati»",str(j2.get("dati_inventati","")).startswith("DATI INVENTATI"),list(j2)[:8])
for path in ("/api/analisi/riepilogo?"+q(**per),"/api/analisi/escluse/riepilogo?"+q(**per),"/api/grafici?periodo=1h","/api/analisi/modelli"):
    s,j=get(path);s2,j2=get(path+("&" if "?" in path else "?")+"finti=si")
    chiave="tessere" if "grafici" in path else "modelli" if "modelli" in path else "sensori"
    check("%s: elenco vuoto senza «finti=si» (e nessun «dati_inventati»), con: i sensori finti, segnati"%path.split("?")[0],s==200 and j[chiave]==[] and "dati_inventati" not in j and s2==200 and len(j2[chiave])==(1 if chiave=="modelli" else 7) and str(j2.get("dati_inventati","")).startswith("DATI INVENTATI"),(j.get(chiave),list(j2)))
s,j=get("/api/analisi/modelli?finti=si")
check("il modello inventato dichiara il formato: ENERGYPLUS, «finto» vero",j["modelli"][0]["codice"]=="PROVA-MODELLO" and j["modelli"][0]["formato"]=="ENERGYPLUS" and j["modelli"][0]["finto"] is True and j["modelli"][0]["nome"]=="Modello di prova (finto)",j["modelli"])
s,h,b=http("GET","/pagina/rapporto?"+q(da=(CREATI-datetime.timedelta(days=1)).strftime("%Y-%m-%d"),a=CREATI.strftime("%Y-%m-%d")))
z=zipfile.ZipFile(io.BytesIO(b)) if s==200 else None
check("«Scarica il rapporto» (quello vero) non contiene nessun sensore finto",s==200 and "SENSORI-FINTI" not in h.get("content-disposition","") and all(not n.startswith("FINTO") and b"PROVA-" not in z.read(n) and b"finto" not in z.read(n) for n in z.namelist()),s)
s,h,b=http("GET","/pagina/rapporto?"+q(finti="si",da=(CREATI-datetime.timedelta(days=1)).strftime("%Y-%m-%d"),a=CREATI.strftime("%Y-%m-%d")))
z=zipfile.ZipFile(io.BytesIO(b)) if s==200 else None
check("rapporto dei sensori finti, a parte: nome «rapporto-SENSORI-FINTI-…zip», ogni file comincia con FINTO_ e con la riga «# DATI INVENTATI: …»; contiene PROVA-CO2",
      s==200 and "rapporto-SENSORI-FINTI-" in h.get("content-disposition","") and len(z.namelist())>=5 and all(n.startswith("FINTO_") for n in z.namelist()) and all(z.read(n).decode("utf-8").startswith("# DATI INVENTATI: sensori di prova, letture generate dal programma. Non sono misure.\n# ") for n in z.namelist() if n.endswith(".csv")) and "FINTO_istantanea.json" in z.namelist() and '"sensori_finti": true' in z.read("FINTO_istantanea.json").decode("utf-8") and b"PROVA-CO2" in z.read("FINTO_copertura.csv"),(s,h.get("content-disposition"),z.namelist() if z else b[:200]))
s,h,b=http("GET","/api/analisi/rapporto?finti=si");check("nessun rapporto sotto /api",s==404,s)

sec("22.C.9 rifiuti delle due rotte di scrittura, costruiti a mano (nulla cambia)")
prima_file=files();prima_stato=get("/pagina/stato")[1]["sensori_di_prova"]
def rif(nome,atteso,path,body=None,headers=None,raw=None,method="POST"):
    if method=="POST":s,j=post(path,body,headers=headers,raw=raw)
    else:
        s,h,b=http(method,path,headers=headers);j=b[:200]
    check("%s %s: %s → %d"%(method,path.split("/")[-1],nome,atteso),s==atteso,(s,j))
for path,buono in ((AVVIA,{}),(TOGLI,{"conferma":True})):
    rif("senza Origin",403,path,buono,headers={"Origin":None})
    rif("Origin di un altro sito",403,path,buono,headers={"Origin":"http://evil.example"})
    rif("senza Sec-Fetch-Site",403,path,buono,headers={"Sec-Fetch-Site":None})
    rif("Sec-Fetch-Site cross-site",403,path,buono,headers={"Sec-Fetch-Site":"cross-site"})
    rif("senza gettone",403,path,buono,headers={"X-Gettone":None})
    rif("gettone sbagliato",403,path,buono,headers={"X-Gettone":TOKEN[:-1]+("A" if TOKEN[-1]!="A" else "B")})
    rif("Host di un altro nome",403,path,buono,headers={"Host":"evil.example:%d"%HTTP_PORT})
    rif("Content-Type text/plain",415,path,buono,headers={"Content-Type":"text/plain"})
    rif("corpo che non e' JSON",400,path,raw=b"conferma=true")
    rif("corpo oltre 64 KiB",413,path,raw=b'{"x":"'+b"a"*70000+b'"}')
    rif("un campo in piu' (un percorso)",400,path,dict(buono,file="data/sensori.sqlite"))
    rif("con la chiave delle /api al posto del gettone",403,path,buono,headers={"X-Gettone":None,"X-Chiave":KEY})
    rif("GET",405,path,method="GET",headers=PAGE)
    rif("la stessa rotta sotto /api non esiste: li' si accettano solo letture (405)",405,path.replace("/pagina/configurazione","/api/configurazione"),buono)
rif("togli con corpo {}",400,TOGLI,{})
rif("togli con conferma falsa",400,TOGLI,{"conferma":False})
rif("togli con conferma scritta come testo",400,TOGLI,{"conferma":"true"})
rif("avvia con una conferma (un campo che non gli spetta)",400,AVVIA,{"conferma":True})
rif("avvia con i sensori gia' attivi",409,AVVIA,{})
check("dopo tutti i rifiuti: gli stessi file, i sensori finti ancora attivi, l'archivio vero intatto",files()==prima_file and get("/pagina/stato")[1]["sensori_di_prova"]==prima_stato and real_bytes()==PRIMA,files())

sec("22.C.6 rimozione: «Togli i sensori finti»")
s,j=post(TOGLI,{"conferma":True})
check("POST …/sensori-finti/togli con { conferma: true }: 200, la frase dice che cosa e' stato cancellato e che cosa no",s==200 and j.get("ok") is True and j["frase"]=="Sensori finti tolti: le letture finte sono state cancellate. Le letture vere non sono state toccate." and j["sensori_di_prova"]["attivi"] is False,(s,j))
check("nessun file dei sensori finti resta (stato, archivio con i suoi file di servizio, modello): nella cartella solo l'archivio vero",all(f.startswith("sensori.sqlite") for f in files()) and not any("prova" in f for f in files()),files())
check("l'archivio vero e' ancora byte per byte quello di prima dell'avvio dei sensori finti",real_bytes()==PRIMA,(PRIMA,real_bytes()))
s,st=get("/pagina/stato");s2,gg=get("/pagina/grafici");s3,j3=get("/pagina/serie?codice=PROVA-CO2");s4,j4=get("/api/stato?finti=si");s5,j5=get("/pagina/analisi/modelli")
check("nulla di inventato resta nello stato e nelle viste: nessun sensore, nessuna tessera, la serie di un sensore finto e' 404, nessun modello, la riga delle viste non c'e' piu'",
      st["sensori"]==[] and st["sensori_di_prova"]=={"attivi":False,"sensori":0,"frase":None,"avviso":None} and st["in_alto"]["viste"] is False and gg["tessere"]==[] and "dati_inventati" not in gg and s3==404 and j4["sensori"]==[] and j5["modelli"]==[],(st["sensori_di_prova"],s3))
s,j=post(TOGLI,{"conferma":True});check("togliere una seconda volta: 409 con una frase",s==409 and "Non ci sono sensori finti" in j.get("errore",""),(s,j))
time.sleep(6)
check("il generatore e' fermo: dopo 6 secondi non e' ricomparso nessun file",not any("prova" in f for f in files()),files())

sec("22.C.7 riavvio: i sensori finti restano attivi, l'avviso c'e' dalla prima risposta, il tempo spento resta un buco")
s,j=post(AVVIA,{});check("avviati di nuovo",s==200,(s,j))
time.sleep(7)
stato_file=open(DATA+"/prova.json","rb").read()
n_prima=sql(PDB,"SELECT COUNT(*),MAX(osservata_utc) FROM letture WHERE codice='PROVA-CO2'")[0]
stop();SPENTO=time.time();time.sleep(22)
start();check("il programma riparte",wait(up,40))
s,st=get("/pagina/stato")
check("alla prima risposta dopo il riavvio: sensori di prova attivi, i sette sensori segnati",s==200 and st["sensori_di_prova"]["attivi"] is True and [x["codice"] for x in st["sensori"]]==FINTI and all(x["finto"] for x in st["sensori"]),st.get("sensori_di_prova"))
check("prova.json non e' stato riscritto dal riavvio",open(DATA+"/prova.json","rb").read()==stato_file)
check("il generatore riprende: entro 15 secondi ci sono letture nuove",wait(lambda:sql(PDB,"SELECT COUNT(*) FROM letture WHERE codice='PROVA-CO2'")[0][0]>n_prima[0],15,0.5))
time.sleep(1)
ts=[datetime.datetime.strptime(r[0],"%Y-%m-%dT%H:%M:%SZ") for r in sql(PDB,"SELECT osservata_utc FROM letture WHERE codice='PROVA-CO2' AND osservata_utc>=? ORDER BY 1",(n_prima[1],))]
buco=max((b-a).total_seconds() for a,b in zip(ts,ts[1:]))
check("il tempo in cui il programma era spento resta un buco (almeno 20 secondi senza letture, non riempiti dopo)",buco>=20,buco)
info("buco lasciato dal riavvio: %d secondi"%buco)
log_so_far=open(LOG,"rb").read().decode("utf-8","replace")
check("il registro del programma (a console) dice INVENTED all'avvio, alla rimozione e al riavvio",log_so_far.count("INVENTED sensors started from the page")==2 and "INVENTED sensors removed from the page" in log_so_far and "INVENTED sensors are active" in log_so_far)
check("l'archivio vero non contiene nulla (nessuna lettura, nessuna riga nel registro delle modifiche)",real_dump()["letture"]==[] and real_dump()["modifiche"]==[] and real_dump()["scarti"]==[])
stop()

# =====================================================================================================================
sec("Parte 2 · sensori veri con un broker vero (con la chiave) e sensori finti insieme")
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
    p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",MQTT_PORT);p.loop_start()
    for topic,payload in msgs:p.publish(topic,payload,qos=qos).wait_for_publish(30)
    p.loop_stop();p.disconnect()
def msg(topic,dt,v):return (topic,json.dumps({"v":v,"ts":iso(dt)}))
broker=BrokerT(MQTT_PORT);broker.start();atexit.register(lambda:broker.stop())

# the invented sensors of part 1 are still there (their files): the program must start with them AND with the real configuration
os.makedirs(DATA+"/modelli",exist_ok=True)
# a model in the format of EnergyPlus for the real power sensor: the hour that STARTS at h (solar) holds (h + 1) kWh, written in Wh; the time is the END of the interval
with open(DATA+"/modelli/eplusout.csv","w",encoding="utf-8") as f:
    f.write("Date/Time,Electricity:Facility [Wh](Hourly),Zone Air Temperature [C](Hourly)\n")
    d=datetime.date(2013,1,1)
    while d.year==2013:
        for h in range(24):f.write(" %02d/%02d  %02d:00:00,%d,21.5\n"%(d.month,d.day,h+1,(h+1)*1000))
        d+=datetime.timedelta(days=1)
shutil.copy(ROOT+"/fixtures/cea_demand_esempio.csv",DATA+"/modelli/cea.csv")
def conf(extra=None):
    def se(code,name,topic,unit,kind):return {"codice":code,"nome":name,"indirizzo":topic,"valore":"v","unita":unit,"tipo":kind,"intervallo_minimo_secondi":1,"intervallo_atteso_secondi":60}
    c={"punto_di_raccolta":{"indirizzo":"localhost","porta":MQTT_PORT},"ascolto":{"indirizzo":"localhost","porta":HTTP_PORT,"chiave":KEY},
       "sensori":[se("CO2","CO₂ ufficio","vero/co2","ppm","INSTANT"),se("POT","Potenza vera","vero/pot","kW","INSTANT"),se("CNT","Contatore vero","vero/cnt","kWh","CUMULATIVE")],
       "modelli":[{"codice":"M-EP","nome":"Edificio (EnergyPlus)","file":"modelli/eplusout.csv","colonna":"Electricity:Facility","sensori":["POT"]},
                  {"codice":"M-CEA","nome":"Edificio (CEA)","file":"modelli/cea.csv","colonna":"E_sys_kWh","sensori":["CNT"]}]}
    if extra:c["sensori"].append(extra)
    return c
def scrivi(c):
    with open(CFG,"w",encoding="utf-8") as f:json.dump(c,f,ensure_ascii=False,indent=2)
bad=conf({"codice":"PROVA-MIO","nome":"x","indirizzo":"vero/x","valore":"v","unita":"C","tipo":"INSTANT","intervallo_minimo_secondi":1})
scrivi(bad);rc,o=run(["--controlla"])
check("22.C.3 --controlla rifiuta un sensore vero con il prefisso riservato, con la frase",rc==2 and "sensori[4].codice" in o and "i codici che cominciano con «PROVA-» sono riservati ai sensori di prova (finti)" in o,(rc,o))
scrivi(conf());rc,o=run(["--controlla"])
check("22.B la configurazione con un modello di EnergyPlus e uno di CityEnergyAnalyst e' valida",rc==0 and "3 sensori" in o,(rc,o))
with open(DATA+"/modelli/corto.csv","w",encoding="utf-8") as f:
    f.write("Date/Time,Electricity:Facility [J](Hourly)\n"+"".join(" 01/01  %02d:00:00,3600000\n"%(h+1) for h in range(24)))
c2=conf();c2["modelli"][0]["file"]="modelli/corto.csv";scrivi(c2);rc,o=run(["--controlla"])
check("22.B un file di EnergyPlus di un solo giorno e' rifiutato con la frase di sempre (24 ore valide, ne servono 8760)",rc==2 and "ha solo 24 ore valide: ne servono 8760" in o,(rc,o))
c2=conf();c2["modelli"][0]["colonna"]="Zone Air Temperature";scrivi(c2);rc,o=run(["--controlla"])
check("22.B una colonna senza unita' di energia e' rifiutata: nulla e' indovinato",rc==2 and "non dice la sua unità" in o,(rc,o))
scrivi(conf());SHA_CFG=sha(CFG)
USE_KEY=True
start();check("il programma parte con la configurazione vera (e trova i sensori finti lasciati dalla parte 1)",wait(lambda:get("/api/stato")[0]==200,40))
check("collegato al punto di raccolta",wait(lambda:get("/api/stato")[1]["collegamento"]["stato"]=="CONNECTED",30),get("/api/stato")[1].get("collegamento"))
time.sleep(31)   # past the 30 seconds after the connection (a reading without doubt on its time anyway: these carry the clock of the sensor)
ADESSO=datetime.datetime.now(UTC).replace(microsecond=0)
M=lambda n:datetime.timedelta(minutes=n)
veri=[]
for k in range(10,0,-1):
    t=ADESSO-M(k)
    veri+=[msg("vero/co2",t,600+10*k),msg("vero/pot",t,2.0+0.1*k),msg("vero/cnt",t,1000.0+0.05*(10-k))]
publish(veri)
check("30 letture vere arrivate (10 per sensore)",wait(lambda:sql(DB,"SELECT COUNT(*) FROM letture")[0][0]==30,20),sql(DB,"SELECT COUNT(*) FROM letture"))
s,st=get("/pagina/stato",key=False)
check("22.C.8 veri e finti insieme nella pagina: 10 sensori, prima i 3 veri (finto falso) poi i 7 finti (4 fino alla 0.4.40); il riepilogo conta SOLO i veri (3, che trasmettono)",
      [x["codice"] for x in st["sensori"]]==["CO2","POT","CNT"]+FINTI and [x["finto"] for x in st["sensori"]]==[False]*3+[True]*7 and st["riepilogo"]=={"sensori":3,"trasmettono":3,"muti":0,"mai_trasmesso":0} and st["sensori_di_prova"]["sensori"]==7,st.get("riepilogo"))
s,a1=get("/api/stato")
check("GET /api/stato (con la chiave): solo i 3 sensori veri",[x["codice"] for x in a1["sensori"]]==["CO2","POT","CNT"] and a1["riepilogo"]["sensori"]==3 and a1["sensori_di_prova"]["attivi"] is True)
time.sleep(6)   # the generator writes meanwhile
def tutte_le_letture(extra=""):
    rows=[];dopo=0
    while True:
        s,j=get("/api/letture?limite=1000&dopo=%d%s"%(dopo,extra))
        if s!=200:return None
        rows+=j["letture"];dopo=j["ultimo_id"]
        if not j["altre"]:return rows
L=tutte_le_letture();L2=tutte_le_letture("&finti=si")
n_finte=sql(PDB,"SELECT COUNT(*) FROM letture")[0][0]
check("22.C.5 GET /api/letture con veri e finti insieme: esattamente le 30 letture vere, solo indirizzi veri, nessuna «prova/…», anche con finti=si (intanto l'archivio di prova ne ha migliaia)",
      L is not None and len(L)==30 and {r["indirizzo"] for r in L}=={"vero/co2","vero/pot","vero/cnt"} and L2==L and [r["id"] for r in L]==list(range(1,31)) and n_finte>5000,(len(L or []),n_finte))
check("le chiavi di ogni lettura sono quelle del contratto",set(L[0])=={"id","indirizzo","valore_chiave","osservata_utc","valore","qualita","motivo","ora_fonte"},L[0])
check("nell'archivio vero non c'e' nessun codice riservato; nell'archivio di prova non c'e' nessun codice vero",sql(DB,"SELECT COUNT(*) FROM letture WHERE codice LIKE 'PROVA-%' OR indirizzo LIKE 'prova/%'")[0][0]==0 and sql(PDB,"SELECT COUNT(*) FROM letture WHERE codice NOT LIKE 'PROVA-%'")[0][0]==0)
DUMP=real_dump();token()
s,j=post(TOGLI,{"conferma":True});check("tolti i sensori finti della parte 1 (con i sensori veri presenti)",s==200,(s,j))
check("dopo la rimozione: sensori.json identico, archivio vero identico riga per riga, nessun file di prova",sha(CFG)==SHA_CFG and real_dump()==DUMP and not any(f.startswith("prova") for f in files()),files())
s,j=post(AVVIA,{});check("avviati di nuovo, con i sensori veri presenti",s==200,(s,j))
time.sleep(6)
check("22.C.3 dopo l'avvio (e 6 secondi di letture finte): sensori.json identico byte per byte, archivio vero identico riga per riga (letture, scarti, registro delle modifiche, stime), nessuna copia della configurazione",
      sha(CFG)==SHA_CFG and real_dump()==DUMP and not os.path.exists(DATA+"/copie"),files())
s,st=get("/pagina/stato",key=False)
fresh={x["codice"]:x["freschezza"]["stato"] for x in st["sensori"]}
check("i sensori veri non ne risentono: ancora «aggiornato», riepilogo 3 su 3",all(fresh[c]=="AGGIORNATO" for c in ("CO2","POT","CNT")) and st["riepilogo"]["trasmettono"]==3,fresh)

sec("22.A/22.B grafici con sensori veri: modello di EnergyPlus e di CityEnergyAnalyst")
s,g=get("/pagina/grafici?periodo=1h",key=False)
T={t["codice"]:t for t in g["tessere"]}
check("10 tessere (3 vere, 7 finte; 7 e 4 fino alla 0.4.40)",list(T)==["CO2","POT","CNT"]+FINTI and [t["finto"] for t in g["tessere"]]==[False]*3+[True]*7)
s,ga=get("/api/grafici?periodo=1h");s2,gb=get("/api/grafici?periodo=1h&finti=si");s3,gc=http("GET","/api/grafici?periodo=1h")[0],None
check("GET /api/grafici con la chiave: le 3 tessere vere e nessun «dati_inventati»; con finti=si tutte e 10; senza chiave 401",[t["codice"] for t in ga["tessere"]]==["CO2","POT","CNT"] and "dati_inventati" not in ga and len(gb["tessere"])==10 and s3==401,(s,s2,s3))
po=T["POT"];mo=po["modello"]
# by hand: the EnergyPlus file holds (h + 1) kWh for the solar hour h = (UTC hour + 1) mod 24; a power in kW: the same number, in thousandths
check("22.B potenza vera con un modello di EnergyPlus: curva disegnata in kW, formato dichiarato («colonna in Wh portata a kWh»), valori = ora solare + 1",
      mo is not None and mo["disegnata"] and mo["modello"]["codice"]=="M-EP" and mo["modello"]["formato"]=="ENERGYPLUS" and "colonna in Wh portata a kWh" in mo["modello"]["formato_frase"] and mo["unita"]=="kW"
      and all(c[1]==((((c[0]//3600)+1)%24)+1)*1000 for c in mo["curva"]) and len(po["punti"])==10,mo)
cn=T["CNT"];mc=cn["modello"]
# by hand: 0.05 kWh every minute = 3.000 kWh/h: nine steps
check("contatore vero: 9 gradini da 3.000 kWh/h; modello di CityEnergyAnalyst disegnato e dichiarato («Modello nel formato di CityEnergyAnalyst.»)",
      cn["disegno"]=="gradini" and [x[2] for x in cn["gradini"]]==[3000]*9 and mc["disegnata"] and mc["modello"]["formato"]=="CEA" and mc["modello"]["formato_frase"]=="Modello nel formato di CityEnergyAnalyst.",(cn.get("gradini"),mc))
check("22.B la CO₂ vera non ha curva e non e' un errore",T["CO2"]["modello"] is None and len(T["CO2"]["punti"])==10)
s,j=get("/api/analisi/modelli")
check("GET /api/analisi/modelli: i due modelli veri con il loro formato, nessun modello finto",[(m["codice"],m["formato"],m["finto"]) for m in j["modelli"]]==[("M-EP","ENERGYPLUS",False),("M-CEA","CEA",False)],j["modelli"])
ieri=ADESSO-datetime.timedelta(days=1)
s,j=get("/api/analisi/confronto?"+q(modello="M-EP",da=iso(ieri.replace(minute=0,second=0)),a=iso(ADESSO.replace(minute=0,second=0)+datetime.timedelta(hours=1))))
check("GET /api/analisi/confronto con il modello di EnergyPlus: 200, «confronto v1», formato nella descrizione del modello",s==200 and j["metodo"]=="confronto v1" and j["modello"]["formato"]=="ENERGYPLUS" and j["calcolabile"] is True and j["solo_valide"]["ore_del_periodo"]==24,(s,j if s!=200 else j["modello"]))
s,d=get("/pagina/grafici/dettaglio?"+q(codice="CO2",periodo="1h"),key=False)
# by hand: ten readings 610, 620 … 700 → minimum 610, maximum 700, mean 655
check("tessera ingrandita di un sensore vero: minimo 610, media 655, massimo 700 su 10 letture valide; nessun «dati_inventati»",s==200 and (d["statistiche"]["letture_valide"],d["statistiche"]["minimo"],d["statistiche"]["media"],d["statistiche"]["massimo"])==(10,"610","655","700") and "dati_inventati" not in d,d.get("statistiche"))

cur=g["cursore"]
publish([msg("vero/co2",ADESSO+datetime.timedelta(seconds=20),777)])
check("la lettura vera nuova e' nell'archivio",wait(lambda:sql(DB,"SELECT COUNT(*) FROM letture")[0][0]==31,15))
s,u=get("/pagina/grafici?periodo=1h&dopo="+urllib.parse.quote(cur),key=False)
U={t["codice"]:t for t in u["tessere"]}
check("aggiornamento con veri e finti: il punto vero nuovo (777 ppm) arriva alla sua tessera, gli altri sensori veri non hanno punti nuovi",s==200 and u["ricarica"] is False and [p[1] for p in U["CO2"]["punti_nuovi"]]==[777000] and "punti_nuovi" not in U["POT"] and "gradini_nuovi" not in U["CNT"] and U["CO2"]["ultima"]["valore"]=="777",U.get("CO2"))
cur2=u["cursore"]
publish([msg("vero/co2",ADESSO-M(5)+datetime.timedelta(seconds=30),640)])   # arrives late, with an older instant
check("una lettura arrivata in ritardo e' nell'archivio",wait(lambda:sql(DB,"SELECT COUNT(*) FROM letture")[0][0]==32,15))
s,u=get("/pagina/grafici?periodo=1h&dopo="+urllib.parse.quote(cur2),key=False)
check("una lettura arrivata in ritardo con un'ora piu' vecchia: «ricarica» vero (la pagina ridisegna tutto)",s==200 and u["ricarica"] is True and u["tessere"]==[],u)

sec("22.C.5 rapporto ed esportazione con veri e finti insieme")
G0=(ADESSO-datetime.timedelta(days=1)).strftime("%Y-%m-%d");G1=ADESSO.strftime("%Y-%m-%d")
out=WORK+"/rapporto";rc,o=run(["--rapporto",out,"--da",G0,"--a",G1])
testi={n:open(out+"/"+n,encoding="utf-8").read() for n in os.listdir(out)} if rc==0 else {}
check("--rapporto: nessun file nomina un sensore finto (ne' PROVA-, ne' «finto», ne' FINTO_), e i sensori veri ci sono",rc==0 and len(testi)>=8 and all("PROVA-" not in t and "finto" not in t.lower() for t in testi.values()) and not any(n.startswith("FINTO") for n in testi) and "CO2;" in testi["copertura.csv"],(rc,o,list(testi)))
exp=WORK+"/esporta";rc,o=run(["--esporta",exp])
check("--esporta: un file per sensore vero, nessuno per i sensori finti",rc==0 and sorted(os.listdir(exp))==["CNT.csv","CO2.csv","POT.csv"],(rc,o,os.listdir(exp) if os.path.isdir(exp) else None))
s,j=post("/pagina/configurazione/sensore",{"nuovo":True,"codice":"PROVA-MIO","nome":"Mio","indirizzo":"vero/mio","valore":"v","tipo_di_misura":"temperatura"})
check("22.C.3 dalla pagina un sensore vero con il prefisso riservato e' rifiutato con la frase accanto al campo; il file non cambia",s in (400,422) and "riservati ai sensori di prova" in json.dumps(j,ensure_ascii=False) and sha(CFG)==SHA_CFG,(s,j))

sec("22.C.6 rimozione con sensori veri presenti")
s,j=post(TOGLI,{"conferma":True})
check("tolti: 200",s==200 and j["sensori_di_prova"]["attivi"] is False,(s,j))
DUMP2=real_dump()
s,st=get("/pagina/stato",key=False);s2,g=get("/pagina/grafici?periodo=1h",key=False)
check("restano i 3 sensori veri (stato e grafici), nessun file di prova, sensori.json identico; le 32 letture vere ci sono tutte",[x["codice"] for x in st["sensori"]]==["CO2","POT","CNT"] and [t["codice"] for t in g["tessere"]]==["CO2","POT","CNT"] and "dati_inventati" not in g
      and not any(f.startswith("prova") for f in files()) and sha(CFG)==SHA_CFG and len(DUMP2["letture"])==32 and DUMP2["modifiche"]==DUMP["modifiche"] and DUMP2["letture"][:30]==DUMP["letture"],files())
ll=open(LOG,"rb").read().decode("utf-8","replace")
check("nessuna eccezione non gestita nel log",not re.search(r"Unhandled exception|fail: |Exception:|   at Swiss",ll),[l for l in ll.splitlines() if re.search(r"Unhandled|fail:|Exception:",l)][:5])
check("la chiave non e' nel log",KEY not in ll)
stop();broker.stop()

# =====================================================================================================================
sec("Parte 3 · misure: 12 sensori x 7 giorni a una lettura al minuto")
for f in os.listdir(DATA):
    p=DATA+"/"+f
    shutil.rmtree(p) if os.path.isdir(p) else os.remove(p)
def se(i,kind,unit):return {"codice":"S%02d"%i,"nome":"Sensore %d"%i,"indirizzo":"carico/s%d"%i,"valore":"v","unita":unit,"tipo":kind,"intervallo_minimo_secondi":1,"intervallo_atteso_secondi":60,
                            **({"soglie":[{"codice":"ALTA","nome":"Sopra 900","confronto":"sopra","valore":900}]} if i==1 else {})}
sens=[se(i,"CUMULATIVE","kWh") if i>9 else se(i,"INSTANT","ppm" if i<=5 else "kW") for i in range(1,13)]
scrivi({"ascolto":{"indirizzo":"localhost","porta":HTTP_PORT,"chiave":KEY},"sensori":sens})
start();assert wait(lambda:get("/api/stato")[0]==200,40);stop()   # the program creates the archive; the readings are then written straight into it (only added)
FINE=datetime.datetime.now(UTC).replace(second=0,microsecond=0);N=7*24*60
import math
c=sqlite3.connect(DB,timeout=60);t0=time.time()
for s_ in sens:
    rows=[]
    for k in range(N):
        t=FINE-datetime.timedelta(minutes=N-1-k)
        v=int(1000000+k*37) if s_["tipo"]=="CUMULATIVE" else int(600000+300000*math.sin(k/97.0)+(k*7919)%20000)
        rows.append((s_["codice"],s_["indirizzo"],"v",iso(t),v,"VALID",iso(t),"","SENSORE"))
    c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",rows)
c.commit();tot=c.execute("SELECT COUNT(*) FROM letture").fetchone()[0];c.close()
check("archivio di prova del carico: 12 sensori x 10'080 = 120'960 letture",tot==120960,tot)
start();assert wait(lambda:get("/api/stato")[0]==200,40)
def misura(path,n=7):
    tt=[];size=0;j=None
    for _ in range(n):
        t=time.perf_counter();s,h,b=http("GET",path,headers={"X-Chiave":KEY});tt.append(time.perf_counter()-t);size=len(b)
        assert s==200,(s,b[:200]);j=json.loads(b)
    return statistics.median(tt),max(tt),size,j
get("/api/grafici?periodo=7g")   # warm up (first request of the process)
m7,x7,b7,j7=misura("/api/grafici?periodo=7g")
check("primo disegno, 7 giorni: 12 tessere, ognuna ridotta (al piu' 240 punti o circa 240 gradini) e lo dice",len(j7["tessere"])==12 and all(t["riduzione"]["ridotto"] and t["riduzione"]["punti_totali"]>=10078 and (len(t.get("punti",[]))<=240 and len(t.get("gradini",[]))<=242) for t in j7["tessere"]),[(t["codice"],t["riduzione"]["punti_mostrati"],t["riduzione"]["punti_totali"]) for t in j7["tessere"]])
m1,x1,b1,j1=misura("/api/grafici?periodo=1h")
cur7=j7["cursore"]
mu,xu,bu,ju=misura("/api/grafici?periodo=7g&dopo="+urllib.parse.quote(cur7))
check("aggiornamento senza letture nuove: 12 tessere con sola ultima lettura e freschezza",ju["ricarica"] is False and len(ju["tessere"])==12 and all("punti_nuovi" not in t and "gradini_nuovi" not in t for t in ju["tessere"]))
c=sqlite3.connect(DB,timeout=60);tn=FINE+datetime.timedelta(minutes=1)
c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",
              [(s_["codice"],s_["indirizzo"],"v",iso(tn),(1000000+N*37) if s_["tipo"]=="CUMULATIVE" else 650000,"VALID",iso(tn),"","SENSORE") for s_ in sens]);c.commit();c.close()
mn,xn,bn,jn=misura("/api/grafici?periodo=7g&dopo="+urllib.parse.quote(cur7))
check("aggiornamento con UNA lettura nuova per ciascuno dei 12 sensori: 9 punti nuovi e 3 gradini nuovi (37 millesimi in un minuto = 2.220 kWh/h)",jn["ricarica"] is False and sum(len(t.get("punti_nuovi",[])) for t in jn["tessere"])==9 and [t["gradini_nuovi"] for t in jn["tessere"] if "gradini_nuovi" in t]==[[[int(FINE.timestamp()),int(tn.timestamp()),2220]]]*3,jn["tessere"][-1])
md,xd,bd,jd=misura("/api/grafici/dettaglio?codice=S01&periodo=7g",5)
info("MISURE (tempo visto dal cliente sulla stessa macchina, mediana e massimo di 7 richieste; byte del corpo):")
info("  primo disegno 7 giorni, 12 sensori, 120'960 letture: mediana %.0f ms, massimo %.0f ms, %d byte"%(m7*1000,x7*1000,b7))
info("  primo disegno 1 ora, 12 sensori:                     mediana %.0f ms, massimo %.0f ms, %d byte"%(m1*1000,x1*1000,b1))
info("  aggiornamento 7 giorni senza letture nuove:          mediana %.0f ms, massimo %.0f ms, %d byte"%(mu*1000,xu*1000,bu))
info("  aggiornamento 7 giorni, 12 letture nuove:            mediana %.0f ms, massimo %.0f ms, %d byte"%(mn*1000,xn*1000,bn))
info("  tessera ingrandita 7 giorni (un sensore, 500 punti): mediana %.0f ms, massimo %.0f ms, %d byte"%(md*1000,xd*1000,bd))
check("bilancio: il primo disegno di 7 giorni resta sotto 2 secondi (anche la richiesta piu' lenta)",x7<2.0,x7)
check("bilancio: un aggiornamento resta sotto 1 secondo (anche la richiesta piu' lenta)",max(xu,xn)<1.0,(xu,xn))
check("la tessera ingrandita di 7 giorni resta sotto 2 secondi",xd<2.0,xd)
s,l=get("/api/letture?limite=3")
check("GET /api/letture risponde come sempre sull'archivio del carico",s==200 and len(l["letture"])==3 and l["altre"] is True and set(l)=={"letture","ultimo_id","altre","archivio_id"})
stop()
ll=open(LOG,"rb").read().decode("utf-8","replace")
check("nessuna eccezione non gestita nel log (tutte le parti)",not re.search(r"Unhandled exception|fail: |Exception:|   at Swiss",ll),[l for l in ll.splitlines() if re.search(r"Unhandled|fail:|Exception:",l)][:5])
print("\nTOTALE: %d controlli, %d riusciti, %d FAIL"%(ok+fail,ok,fail))
sys.exit(1 if fail else 0)
