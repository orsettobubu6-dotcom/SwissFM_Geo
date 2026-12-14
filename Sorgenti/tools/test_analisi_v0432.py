# v0.4.32 - the analyses of the sensor collector end to end: the built program as a real process (`dotnet <dll>`), a real MQTT broker
# (amqtt, port 18885), real messages with chosen sensor times, the HTTP interface on port 18766, the page, and --rapporto.
# Usage (needs a built Release collector, `pip install amqtt paho-mqtt`):
#   python3 tools/test_analisi_v0432.py <repo root> <empty work folder>
# Exit code 1 if any check fails. Chrome (/usr/bin/google-chrome, headless) is used for the page if it exists.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os,sys,time,subprocess,json,shutil,sqlite3,re,datetime,http.client,signal,csv,io
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2])
DLL=ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK+"/data")
CFG=WORK+"/data/sensori.json";DB=WORK+"/data/sensori.sqlite";LOG=WORK+"/raccoglitore.log"
MQTT_PORT=18885;HTTP_PORT=18766
KEY="chiave-di-prova-0123456789abcdef"
env=dict(os.environ,RACCOGLITORE_CONFIG=CFG,RACCOGLITORE_DB=DB,RACCOGLITORE_PORTA=str(HTTP_PORT),NO_PROXY="*",DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_NOLOGO="1")
ok=fail=0
def sec(t):print("\n== "+t)
def check(name,cond,detail=""):
    global ok,fail
    if cond:ok+=1
    else:fail+=1
    print(("  PASS " if cond else "  FAIL ")+name+((" | "+str(detail)[:900]) if (detail!="" and not cond) else ""))
def iso(dt):return dt.strftime("%Y-%m-%dT%H:%M:%SZ")
NOW=datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0)
BASE=NOW-datetime.timedelta(minutes=200)           # the series start 200 minutes ago
def at(minutes):return BASE+datetime.timedelta(minutes=minutes)
def ts(minutes):return iso(at(minutes))

def sensor(code,name,extra=None,unit="ppm",kind="INSTANT"):
    d={"codice":code,"nome":name,"indirizzo":"edificio/"+code.lower(),"valore":"v","unita":unit,"tipo":kind,"intervallo_minimo_secondi":1}
    d.update(extra or {});return d
SOGLIA_ALTA={"codice":"CO2-1000","nome":"CO2 sopra 1000 ppm","confronto":"sopra","valore":1000,"durata_minima_minuti":10}
SOGLIA_BASSA={"codice":"CO2-BASSA","nome":"CO2 sotto 400 ppm","confronto":"sotto","valore":400,"durata_minima_minuti":0}
TOMORROW=(NOW+datetime.timedelta(days=1)).strftime("%Y-%m-%d")
def sensors_new():
    return [
        sensor("CO2-SALA","CO2 sala riunioni",{"locale":"Sala riunioni, primo piano","intervallo_atteso_secondi":300,"soglie":[SOGLIA_ALTA,SOGLIA_BASSA]}),
        sensor("PARZIALE","Sensore con pochi dati",{"locale":"Magazzino","soglie":[dict(SOGLIA_ALTA,codice="P-1000")]}),
        sensor("MUTO-1","Sensore senza letture",{"locale":"Cantina","soglie":[dict(SOGLIA_ALTA,codice="M-1")]}),
        sensor("ENERGIA","Energia",{"locale":"Quadro generale"},unit="kWh",kind="CUMULATIVE"),
        sensor("NUOVO","Sensore non ancora in servizio",{"in_servizio_dal":TOMORROW}),
    ]
def conf(sensori,key="",listen="localhost"):
    return {"punto_di_raccolta":{"indirizzo":"127.0.0.1","porta":MQTT_PORT,"utente":"","password":"","tls":False,"nome_cliente":"raccoglitore-analisi"},
            "ascolto":{"indirizzo":listen,"porta":HTTP_PORT,"chiave":key},"sensori":sensori,"stime_occupanti":[]}
def write_conf(c):open(CFG,"w",encoding="utf-8").write(json.dumps(c,ensure_ascii=False,indent=1))
def run(args,cwd=None,e=None):
    r=subprocess.run(["dotnet",DLL]+args,env=e or env,cwd=cwd or WORK,capture_output=True,text=True,timeout=90);return r.returncode,(r.stdout+r.stderr)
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
def raw(path,headers=None,method="GET"):
    c=http.client.HTTPConnection("127.0.0.1",HTTP_PORT,timeout=60);h=dict(headers or {})
    try:
        c.request(method,path,headers=h);r=c.getresponse();b=r.read();return r.status,{k.lower():v for k,v in r.getheaders()},b
    except Exception as e:return 0,{},repr(e).encode()
    finally:c.close()
def api(path,headers=None):
    c,h,b=raw(path,headers)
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
def srvlog():logf.flush();return open(LOG,encoding="utf-8",errors="replace").read()
def q(**kw):return "&".join(k+"="+v for k,v in kw.items())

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
def publish(msgs):
    p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",MQTT_PORT);p.loop_start()
    for topic,payload in msgs:p.publish(topic,payload,qos=1).wait_for_publish(5)
    p.loop_stop();p.disconnect()
def msg(code,minutes,v):return ("edificio/"+code.lower(),json.dumps({"v":v,"ts":ts(minutes)}))
def sql(qq,a=()):
    c=sqlite3.connect(DB,timeout=20)
    try:return c.execute(qq,a).fetchall()
    finally:c.close()

# ------------------------------------------------------------------------------------------------
sec("Configurazione: i campi nuovi, frasi chiare; un file v0.4.31 resta valido; --esempio")
write_conf(conf(sensors_new()));rc,o=run(["--controlla"])
check("configurazione con i campi nuovi: valida (5 sensori)",rc==0 and "Configurazione valida: 5 sensori" in o,(rc,o))
def bad(mod,needle,label):
    s=sensors_new();mod(s);write_conf(conf(s));rc,o=run(["--controlla"])
    check(label,rc==2 and needle in o,(rc,o))
bad(lambda s:s[0].update(intervallo_atteso_secondi=5),"intervallo_atteso_secondi","intervallo atteso 5: rifiutato con il campo nominato")
bad(lambda s:s[0].update(intervallo_atteso_secondi=86401),"da 10 a 86400","intervallo atteso 86401: rifiutato")
bad(lambda s:s[0].update(in_servizio_dal="31/12/2026"),"aaaa-mm-gg","data di servizio scritta male: frase con la forma giusta")
bad(lambda s:s[0].update(in_servizio_dal="2026-02-30"),"in_servizio_dal","data di servizio impossibile: rifiutata")
bad(lambda s:s[0].update(locale=5),"locale","locale non testo: rifiutato")
bad(lambda s:s[0].update(soglie=[SOGLIA_ALTA,dict(SOGLIA_BASSA,codice="CO2-1000")]),"già usato da un'altra soglia","codice di soglia doppio: frase")
bad(lambda s:s[0].update(soglie=[dict(SOGLIA_ALTA,confronto="uguale")]),"«sopra»","confronto sbagliato: frase che indica sopra/sotto")
bad(lambda s:s[0].update(soglie=[{k:v for k,v in SOGLIA_ALTA.items() if k!="valore"}]),"soglie[1].valore","valore mancante: frase con il campo")
bad(lambda s:s[0].update(soglie=[dict(SOGLIA_ALTA,valore=1.2345)]),"tre decimali","valore con quattro decimali: rifiutato")
bad(lambda s:s[0].update(soglie=[dict(SOGLIA_ALTA,durata_minima_minuti=1441)]),"da 0 a 1440","durata minima 1441: rifiutata")
bad(lambda s:s[0].update(soglie=[dict(SOGLIA_ALTA,colore="rosso")]),"non esiste","campo sconosciuto in una soglia: rifiutato")
# the same threshold code in two different sensors is fine (the code is unique per sensor)
s=sensors_new();s[1]["soglie"][0]["codice"]="CO2-1000";write_conf(conf(s));rc,o=run(["--controlla"])
check("lo stesso codice di soglia in due sensori diversi è ammesso (unico per sensore)",rc==0,(rc,o))
old=[{"codice":"CO2-SALA","nome":"CO2 sala","indirizzo":"edificio/co2-sala","valore":"v","unita":"ppm","tipo":"INSTANT","intervallo_minimo_secondi":1}]
write_conf(conf(old));rc,o=run(["--controlla"]);check("un file v0.4.31 senza i campi nuovi resta valido",rc==0 and "Configurazione valida: 1 sensore" in o,(rc,o))
ex=WORK+"/esempio";os.makedirs(ex)
rc,o=run(["--esempio"],e=dict(env,RACCOGLITORE_CONFIG=ex+"/sensori.json"))
t=open(ex+"/sensori.json",encoding="utf-8").read()
check("--esempio mostra i campi nuovi",rc==0 and all(x in t for x in ('"locale"','"in_servizio_dal"','"intervallo_atteso_secondi"','"soglie"','"confronto"','"durata_minima_minuti"')),t)
rc,o=run(["--controlla"],e=dict(env,RACCOGLITORE_CONFIG=ex+"/sensori.json"));check("il file d'esempio nuovo è valido",rc==0,(rc,o))
# v0.4.35: the version expected is 0.4.35 (the Collector and the library move together)
rc,o=run(["--aiuto"]);check("--aiuto nomina --rapporto",rc==0 and "--rapporto" in o and "0.4.43" in o,o)
for a,needle in ((["--rapporto",WORK+"/r"],"tre le indicazioni"),(["--rapporto",WORK+"/r","--da","2026-13-01","--a","2026-11-30"],"--da"),
                 (["--rapporto",WORK+"/r","--da","2026-11-30","--a","2026-11-01"],"non può venire prima"),(["--rapporto",WORK+"/r","--da","2025-01-01","--a","2026-11-30"],"366")):
    write_conf(conf(sensors_new()));rc,o=run(a);check("--rapporto con indicazioni sbagliate %s: frase e uscita 2"%" ".join(a[2:]) ,rc==2 and needle in o,(rc,o))

# ------------------------------------------------------------------------------------------------
sec("Archivio di prova: serie regolare con un buco noto, un tratto oltre soglia noto, letture rifiutate e da verificare")
write_conf(conf(sensors_new()));start();check("il programma risponde",wait(up,30))
broker=BrokerT(MQTT_PORT);broker.start();atexit.register(broker.stop)
check("il programma si collega al punto di raccolta",wait(lambda:state()=="CONNECTED",100),state())
time.sleep(1.5)
M=[]
for m in range(0,61,5):
    v={10:1050,30:1100,35:1200,40:1500,45:1300}.get(m,800);M.append(msg("CO2-SALA",m,v))
M.append(msg("CO2-SALA",22,-5));M.append(msg("CO2-SALA",23,-5))          # two rejected readings (impossible)
for m in range(100,181,5):
    if m in (170,175):continue                                             # the second hole
    v={160:1100,165:1100}.get(m,800);M.append(msg("CO2-SALA",m,v))
M+= [msg("PARZIALE",0,1100),msg("PARZIALE",5,1100),msg("PARZIALE",100,800)]
M+= [msg("ENERGIA",0,100),msg("ENERGIA",5,110),msg("ENERGIA",10,90),msg("ENERGIA",15,120)]   # 90 after 110: to be verified
M+= [msg("NUOVO",0,500),msg("NUOVO",5,500)]
publish(M)
check("tutti i messaggi sono stati scritti (%d)"%len(M),wait(lambda:counters().get("scritte")==len(M),60),counters())
check("quattro sensori con letture, uno senza",sorted(r[0] for r in sql("SELECT DISTINCT codice FROM letture"))==["CO2-SALA","ENERGIA","NUOVO","PARZIALE"],sql("SELECT DISTINCT codice FROM letture"))
check("le letture rifiutate (2) e da verificare (1) sono in archivio con la qualità giusta",
      sql("SELECT count(*) FROM letture WHERE codice='CO2-SALA' AND qualita='REJECTED'")[0][0]==2 and sql("SELECT count(*) FROM letture WHERE codice='ENERGIA' AND qualita='SUSPECT'")[0][0]==1)

DA=iso(at(-60));A=iso(at(190))
def hole(j,i):return j["buchi"]["piu_lunghi"][i]
sec("/api/analisi/copertura (CO2-SALA, periodo passato: i numeri sono quelli al secondo)")
c,j=api("/api/analisi/copertura?"+q(codice="CO2-SALA",da=DA,a=A))
# v0.4.34 (design 15.1): every «base» now also holds letture_ora_arrivo and letture_ora_non_registrata (here 0: every reading of this test has the clock of the sensor); the other keys are checked exactly as before.
check("200 e la base: periodo utile (dalla prima lettura), 28 letture valide, 81.5 %, metodo",c==200 and j["base"]=={"da_utc":ts(0),"a_utc":A,"letture_valide":28,"copertura_pct":81.5,"metodo":"copertura v1","letture_ora_arrivo":0,"letture_ora_non_registrata":0},(c,j))
check("anagrafica: nome, locale, unità, intervallo atteso",c==200 and j["codice"]=="CO2-SALA" and j["nome"]=="CO2 sala riunioni" and j["locale"]=="Sala riunioni, primo piano" and j["unita"]=="ppm" and j["intervallo_atteso_secondi"]==300,j)
check("calcolabile, classe CON_BUCHI, metodo, periodo utile 11400 s, coperto 9300 s",c==200 and j["calcolabile"] is True and j["motivo"] is None and j["classe"]=="CON_BUCHI" and j["metodo"]=="copertura v1" and j["periodo_utile_secondi"]==11400 and j["tempo_coperto_secondi"]==9300,j)
check("due buchi, 2100 s in tutto",c==200 and j["buchi"]["numero"]==2 and j["buchi"]["durata_totale_secondi"]==2100 and len(j["buchi"]["piu_lunghi"])==2,j)
check("il buco più lungo va da +70 a +100 minuti (1800 s) al secondo",c==200 and hole(j,0)=={"inizio_utc":ts(70),"fine_utc":ts(100),"durata_secondi":1800},j)
check("il secondo buco va da +175 a +180 minuti (300 s) al secondo",c==200 and hole(j,1)=={"inizio_utc":ts(175),"fine_utc":ts(180),"durata_secondi":300},j)
check("letture: 28 valide, 0 da verificare, 2 rifiutate, quota 6.7 %",c==200 and j["letture"]=={"valide":28,"da_verificare":0,"rifiutate":2,"quota_escluse_pct":6.7},j)
check("sensore muto: da +190 minuti (ultima valida +180, più 2·T), ultima lettura valida +180",c==200 and j["sensore_muto"]=={"muto":True,"da_utc":ts(190),"ultima_lettura_valida_utc":ts(180)},j)
c,j=api("/api/analisi/copertura?"+q(codice="CO2-SALA",da=ts(0),a=ts(65)))
check("periodo senza buchi (0..65 min): 100.0 %, classe BUONA, nessun buco",c==200 and j["base"]["copertura_pct"]==100.0 and j["classe"]=="BUONA" and j["buchi"]["numero"]==0 and j["buchi"]["piu_lunghi"]==[],j)
c,j=api("/api/analisi/copertura?"+q(codice="CO2-SALA",da=ts(66),a=ts(99)))
check("periodo dentro il buco: la lettura precedente copre l'inizio (fino a +70), 12.1 %, INSUFFICIENTE",c==200 and j["base"]["copertura_pct"]==12.1 and j["classe"]=="INSUFFICIENTE" and j["base"]["letture_valide"]==0 and hole(j,0)=={"inizio_utc":ts(70),"fine_utc":ts(99),"durata_secondi":1740},j)
c,j=api("/api/analisi/copertura?"+q(codice="CO2-SALA",da=iso(NOW+datetime.timedelta(hours=1)),a=iso(NOW+datetime.timedelta(hours=2))))
check("periodo nel futuro: non calcolabile con una frase, copertura nulla (mai zero)",c==200 and j["calcolabile"] is False and j["base"]["copertura_pct"] is None and j["classe"] is None and j["motivo"] and j["buchi"]["numero"] is None,j)
c,j=api("/api/analisi/copertura?"+q(codice="CO2-SALA",da=ts(0),a=iso(NOW+datetime.timedelta(hours=5))))
check("periodo che finisce nel futuro: tagliato ad adesso",c==200 and j["calcolabile"] and NOW<=datetime.datetime.strptime(j["base"]["a_utc"],"%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=datetime.timezone.utc)<=NOW+datetime.timedelta(minutes=30),j)
c,j=api("/api/analisi/copertura?"+q(codice="MUTO-1",da=DA,a=A))
check("sensore senza letture: non calcolabile con motivo, nessuno zero",c==200 and j["calcolabile"] is False and j["base"]["copertura_pct"] is None and "nessuna lettura" in j["motivo"] and j["base"]["letture_valide"]==0,j)
c,j=api("/api/analisi/copertura?"+q(codice="NUOVO",da=iso(NOW-datetime.timedelta(hours=1)),a=iso(NOW)))
check("«in servizio dal» domani: nel periodo il sensore non era in servizio, non calcolabile",c==200 and j["calcolabile"] is False and "in servizio" in j["motivo"],j)
c,j=api("/api/analisi/copertura?"+q(codice="ENERGIA",da=DA,a=ts(20)))
check("lettura da verificare: contata (1), non entra nel calcolo (3 valide), quota 25.0 %",c==200 and j["letture"]=={"valide":3,"da_verificare":1,"rifiutate":0,"quota_escluse_pct":25.0} and j["base"]["copertura_pct"]==100.0,j)

sec("/api/analisi/superamenti (CO2-SALA)")
c,j=api("/api/analisi/superamenti?"+q(codice="CO2-SALA",soglia="CO2-1000",da=DA,a=A))
E=j["episodi"] if c==200 else []
check("base con il metodo superamenti v1, 28 letture valide, copertura 81.5",c==200 and j["base"]=={"da_utc":ts(0),"a_utc":A,"letture_valide":28,"copertura_pct":81.5,"metodo":"superamenti v1","letture_ora_arrivo":0,"letture_ora_non_registrata":0},(c,j))
# v0.4.39 (design 21.5): the threshold also says its pause (0 when the file does not set one); the fields of before are unchanged
check("la soglia è descritta (valore come stringa, durata minima; dalla 0.4.39 anche la pausa, 0 se non scritta)",c==200 and j["soglia"]=={"codice":"CO2-1000","nome":"CO2 sopra 1000 ppm","confronto":"sopra","valore":"1000","durata_minima_minuti":10,"pausa_minuti":0} and j["unita"]=="ppm",j)
check("calcolabile, non parziale, totali: 2 episodi e 1800 s",c==200 and j["calcolabile"] is True and j["parziale"] is False and j["totali"]=={"episodi":2,"tempo_oltre_soglia_secondi":1800},j)
check("episodio 1: da +30 a +50 minuti, 1200 s, estremo «1500», 4 letture, chiuso da lettura sotto soglia",len(E)==2 and E[0]=={"inizio_utc":ts(30),"fine_utc":ts(50),"durata_secondi":1200,"estremo":"1500","letture":4,"chiuso_da_buco":False,"in_corso":False},E)
check("episodio 2: da +160 a +170 minuti, 600 s, estremo «1100», chiuso da un buco nei dati",len(E)==2 and E[1]=={"inizio_utc":ts(160),"fine_utc":ts(170),"durata_secondi":600,"estremo":"1100","letture":2,"chiuso_da_buco":True,"in_corso":False},E)
check("l'episodio breve (5 minuti, sotto i 10 della durata minima) è solo contato",c==200 and j["episodi_brevi"]==1,j)
c,j=api("/api/analisi/superamenti?"+q(codice="CO2-SALA",soglia="CO2-BASSA",da=DA,a=A))
check("nessun superamento con buona copertura: 0 episodi e 0 secondi (risultato certo, non un dato mancante)",c==200 and j["calcolabile"] is True and j["totali"]=={"episodi":0,"tempo_oltre_soglia_secondi":0} and j["episodi"]==[],j)
c,j=api("/api/analisi/superamenti?"+q(codice="CO2-SALA",soglia="CO2-1000",da=ts(66),a=ts(99)))
check("copertura sotto il 50 %: totali nulli (non zero), parziale, motivo",c==200 and j["calcolabile"] is False and j["parziale"] is True and j["totali"]=={"episodi":None,"tempo_oltre_soglia_secondi":None} and j["motivo"] and j["base"]["copertura_pct"]==12.1,j)
c,j=api("/api/analisi/superamenti?"+q(codice="PARZIALE",soglia="P-1000",da=ts(0),a=ts(105)))
check("sensore con pochi dati (19.0 %): totali nulli, ma l'episodio trovato è mostrato come parziale (chiuso da un buco, 600 s)",c==200 and j["parziale"] is True and j["totali"]["episodi"] is None and j["base"]["copertura_pct"]==19.0
      and len(j["episodi"])==1 and j["episodi"][0]=={"inizio_utc":ts(0),"fine_utc":ts(10),"durata_secondi":600,"estremo":"1100","letture":2,"chiuso_da_buco":True,"in_corso":False},(c,j))
c,j=api("/api/analisi/superamenti?"+q(codice="MUTO-1",soglia="M-1",da=DA,a=A))
check("sensore senza letture: non calcolabile, totali nulli, nessun episodio",c==200 and j["calcolabile"] is False and j["totali"]["episodi"] is None and j["episodi"]==[],j)
c,j=api("/api/analisi/superamenti?"+q(codice="CO2-SALA",soglia="CO2-1000",da=ts(155),a=ts(171)))
check("episodio in corso alla fine del periodo (a +171, ultima lettura oltre +165): fine = fine del periodo, 660 s, in_corso, non chiuso da un buco",c==200 and len(j["episodi"])==1 and j["episodi"][0]=={"inizio_utc":ts(160),"fine_utc":ts(171),"durata_secondi":660,"estremo":"1100","letture":2,"chiuso_da_buco":False,"in_corso":True},j)
c,j=api("/api/analisi/superamenti?"+q(codice="CO2-SALA",soglia="CO2-1000",da=ts(32),a=ts(48)))
check("episodio iniziato prima del periodo: tagliato sul periodo (da +32 a +48)",c==200 and len(j["episodi"])==1 and j["episodi"][0]["inizio_utc"]==ts(32) and j["episodi"][0]["fine_utc"]==ts(48) and j["episodi"][0]["durata_secondi"]==960 and j["episodi"][0]["in_corso"] is True,j)

sec("/api/analisi/riepilogo")
c,j=api("/api/analisi/riepilogo?"+q(da=DA,a=A))
S={s["codice"]:s for s in j["sensori"]} if c==200 else {}
check("un elemento per sensore, nell'ordine del file, con periodo e istante «adesso»",c==200 and [s["codice"] for s in j["sensori"]]==["CO2-SALA","PARZIALE","MUTO-1","ENERGIA","NUOVO"] and j["periodo"]=={"da_utc":DA,"a_utc":A} and re.fullmatch(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ",j["adesso_utc"]),j if c!=200 else list(S))
s=S.get("CO2-SALA",{})
check("anagrafica del sensore (nome, locale, unità, intervallo atteso)",s.get("nome")=="CO2 sala riunioni" and s.get("locale")=="Sala riunioni, primo piano" and s.get("unita")=="ppm" and s.get("intervallo_atteso_secondi")==300,s)
check("copertura con la base e senza l'elenco dei buchi",s.get("copertura",{}).get("base")=={"da_utc":ts(0),"a_utc":A,"letture_valide":28,"copertura_pct":81.5,"metodo":"copertura v1","letture_ora_arrivo":0,"letture_ora_non_registrata":0} and s["copertura"]["buchi"]=={"numero":2,"durata_totale_secondi":2100} and "piu_lunghi" not in s["copertura"]["buchi"] and s["copertura"]["classe"]=="CON_BUCHI",s.get("copertura"))
t0=s.get("soglie",[{}])[0]
check("per ogni soglia i totali, la base e il metodo (2 soglie)",len(s.get("soglie",[]))==2 and t0.get("codice")=="CO2-1000" and t0["totali"]=={"episodi":2,"tempo_oltre_soglia_secondi":1800} and t0["base"]["metodo"]=="superamenti v1" and t0["episodi_brevi"]==1 and "episodi" not in t0 and s["soglie"][1]["totali"]=={"episodi":0,"tempo_oltre_soglia_secondi":0},s.get("soglie"))
check("il sensore con pochi dati: soglia non calcolabile, totali nulli",S["PARZIALE"]["soglie"][0]["calcolabile"] is False and S["PARZIALE"]["soglie"][0]["totali"]=={"episodi":None,"tempo_oltre_soglia_secondi":None} and S["PARZIALE"]["soglie"][0]["episodi_trovati"]==1 if S else False,S.get("PARZIALE"))
check("il sensore senza letture: non calcolabile (nessuno zero)",S["MUTO-1"]["copertura"]["calcolabile"] is False and S["MUTO-1"]["copertura"]["base"]["copertura_pct"] is None if S else False,S.get("MUTO-1"))
check("un sensore senza soglie ha l'elenco delle soglie vuoto",S["ENERGIA"]["soglie"]==[] and S["ENERGIA"]["locale"]=="Quadro generale" if S else False)
check("tutti i valori decimali sono testi con il punto, gli istanti hanno la forma aaaa-mm-ggThh:mm:ssZ",not re.search(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?!Z)",json.dumps(j)) and isinstance(E[0]["estremo"],str) if E else False)
c,h,b=raw("/pagina/analisi/riepilogo?"+q(da=DA,a=A));c2,j2=api("/pagina/analisi/copertura?"+q(codice="CO2-SALA",da=DA,a=A));c3,j3=api("/pagina/analisi/superamenti?"+q(codice="CO2-SALA",soglia="CO2-1000",da=DA,a=A))
check("le rotte gemelle /pagina/analisi/* rispondono uguale",c==200 and c2==200 and c3==200 and j2["base"]["copertura_pct"]==81.5 and j3["totali"]["episodi"]==2 and json.loads(b)["sensori"][0]["codice"]=="CO2-SALA")
check("intestazioni di sicurezza e nessuna cache","default-src 'self'" in h.get("content-security-policy","") and h.get("cache-control")=="no-store" and "application/json" in h.get("content-type",""),h)

sec("Parametri non validi: 400 con una frase; sconosciuti: 404 con una frase; solo GET")
def err(path,code,needle,label):
    c,j=api(path);check(label,c==code and isinstance(j,dict) and needle in j.get("errore",""),(c,j))
err("/api/analisi/copertura?"+q(da=DA,a=A),400,"codice","copertura senza codice: 400")
err("/api/analisi/copertura?"+q(codice="CO2-SALA",a=A),400,"«da»","copertura senza da: 400")
err("/api/analisi/copertura?"+q(codice="CO2-SALA",da=DA),400,"«a»","copertura senza a: 400")
err("/api/analisi/copertura?"+q(codice="CO2-SALA",da="ieri",a=A),400,"aaaa-mm-ggThh:mm:ssZ","da non valido: 400 con la forma giusta")
err("/api/analisi/copertura?"+q(codice="CO2-SALA",da="2026-11-30",a=A),400,"aaaa-mm-ggThh:mm:ssZ","da senza ora: 400")
err("/api/analisi/copertura?"+q(codice="CO2-SALA",da=A,a=DA),400,"prima","da dopo a: 400")
err("/api/analisi/copertura?"+q(codice="CO2-SALA",da=A,a=A),400,"prima","da uguale a: 400")
err("/api/analisi/copertura?"+q(codice="CO2-SALA",da=iso(at(190)-datetime.timedelta(days=367)),a=A),400,"366","periodo di 367 giorni: 400 con «366»")
err("/api/analisi/riepilogo?"+q(da="2024-01-01T00:00:00Z",a="2026-11-01T00:00:00Z"),400,"366","riepilogo oltre 366 giorni: 400")
c,j=api("/api/analisi/copertura?"+q(codice="CO2-SALA",da=iso(at(190)-datetime.timedelta(days=366)),a=A))
check("periodo di esattamente 366 giorni: ammesso",c==200 and j["calcolabile"],(c,j if c!=200 else ""))
err("/api/analisi/superamenti?"+q(codice="CO2-SALA",da=DA,a=A),400,"soglia","superamenti senza soglia: 400")
err("/api/analisi/riepilogo",400,"«da»","riepilogo senza parametri: 400")
err("/api/analisi/copertura?"+q(codice="XX",da=DA,a=A),404,"Sensore non trovato","sensore sconosciuto: 404 con una frase")
err("/api/analisi/superamenti?"+q(codice="XX",soglia="CO2-1000",da=DA,a=A),404,"Sensore non trovato","superamenti con sensore sconosciuto: 404")
err("/api/analisi/superamenti?"+q(codice="CO2-SALA",soglia="NO",da=DA,a=A),404,"Soglia non trovata","soglia sconosciuta: 404 con una frase")
err("/api/analisi/superamenti?"+q(codice="ENERGIA",soglia="CO2-1000",da=DA,a=A),404,"Soglia non trovata","soglia di un altro sensore: 404")
check("POST sulle rotte nuove: 405",all(raw(p,method="POST")[0]==405 for p in ("/api/analisi/copertura","/api/analisi/superamenti","/api/analisi/riepilogo","/pagina/analisi/riepilogo")))

sec("La pagina «/» contiene la vista «Analisi»")
c,h,b=raw("/");html=b.decode()
# v0.4.35: the view «Analisi» is now named «Qualità dei dati» (the id b-analisi / vista-analisi are the same)
check("la pagina ha il pulsante e la vista «Analisi», i periodi e il titolo",c==200 and 'id="b-analisi"' in html and 'id="vista-analisi"' in html and ">Qualità dei dati<" in html and "Ultimi 7 giorni" in html and "Ultimi 30 giorni" in html and ">Oggi<" in html and ">Ieri<" in html,html[:400])
check("la vista di prima («Ultime letture») resta",'id="vista-letture"' in html and 'id="tabella"' in html and 'id="grafico"' in html)
cj=raw("/assets/analisi.js");cc=raw("/assets/analisi.css")
check("script e stile della vista serviti dal programma, con tipo giusto",cj[0]==200 and cc[0]==200 and "javascript" in cj[1]["content-type"] and "text/css" in cc[1]["content-type"])
alltext=html+cj[2].decode()+cc[2].decode()+raw("/assets/pagina.js")[2].decode()
check("nessun indirizzo esterno, nessuno stile o script in linea",not re.search(r"https?://",alltext.replace("http://www.w3.org/2000/svg","")) and not re.search(r"<style|style=|<script(?![^>]*src=)| on\w+=",html))
check("la CSP resta «default-src 'self'; script-src 'self'; style-src 'self'…»","script-src 'self'; style-src 'self'" in h.get("content-security-policy","") and "unsafe" not in h.get("content-security-policy",""),h)
js=cj[2].decode();css=cc[2].decode()
check("la vista usa solo <details> e pulsanti veri, il separatore ’ passa dall'aiuto comune, tema scuro e fuoco visibile",("el('details')" in js and "PaginaComune" in js and "type: 'button'" in js+raw("/")[2].decode().replace("type=\"button\"","type: 'button'")) and "prefers-color-scheme:dark" in css and "outline:3px" in raw("/assets/pagina.css")[2].decode().replace(" ",""),"")
check("forma e colore: cerchio, triangolo, rombo, quadrato con la parola accanto","'circle'" in js and "triangle" in js and "diamond" in js and "Buona" in js and "Con buchi" in js and "Insufficiente" in js and "non calcolabile" in js)

# ------------------------------------------------------------------------------------------------
sec("Chrome: la pagina mostra i numeri attesi")
CHROME="/usr/bin/google-chrome";SHOTS="/tmp/analisi0432";os.makedirs(SHOTS,exist_ok=True)
if not os.path.exists(CHROME):
    print("  NON PROVATO: Chrome non c'è");chrome_done=False
else:
    chrome_done=True
    cenv=dict(os.environ,TZ="UTC")
    def dom(url,extra=()):
        r=subprocess.run([CHROME,"--headless=new","--no-sandbox","--disable-gpu","--disable-dev-shm-usage","--virtual-time-budget=20000","--dump-dom",*extra,url],env=cenv,capture_output=True,text=True,timeout=90)
        return r.stdout
    d=dom("http://localhost:%d/#analisi"%HTTP_PORT)
    text=re.sub(r"\s+"," ",re.sub(r"<[^>]+>"," ",d))
    check("la vista Analisi è aperta (la vista delle letture è nascosta)",'id="vista-analisi"' in d and re.search(r'<div id="vista-analisi"(?! hidden)',d) is not None and re.search(r'<div id="vista-letture" hidden',d) is not None,d[:300])
    check("compaiono i cinque sensori con il locale",all(x in text for x in ("CO2 sala riunioni","Sala riunioni, primo piano","Sensore con pochi dati","Sensore senza letture","Energia","Sensore non ancora in servizio")),text[:600])
    check("copertura di CO2-SALA: «Con buchi», 28 letture valide, metodo e base",("Con buchi" in text) and "Base: 28 letture valide" in text and "metodo copertura v1" in text,text[:900])
    muto=at(190).strftime("%d.%m.%Y %H:%M")
    check("«Sensore muto da» con l'ora attesa (gg.mm.aaaa hh:mm)","Sensore muto da "+muto in text,text[:900])
    check("escluse: «2 escluse (0 da verificare, 2 rifiutate; 6.7 % del totale)»","2 escluse (0 da verificare, 2 rifiutate; 6.7 % del totale)" in text,text[:1200])
    check("soglia: tempo oltre soglia «30 min», 2 episodi, 1 episodio più breve non conta","Tempo oltre soglia: 30 min · Episodi: 2" in text and "1 episodio più breve di 10 min: non conta" in text,text[:1500])
    check("soglia a zero certo: «Tempo oltre soglia: 0 min · Episodi: 0»","Tempo oltre soglia: 0 min · Episodi: 0" in text,text[:1500])
    check("sensore senza letture: «non calcolabile» con il motivo, nessuno zero percento","non calcolabile" in text and "Il sensore non ha ancora nessuna lettura." in text and "0.0 %" not in text,text[:1800])
    check("sensore con pochi dati: «Episodi trovati (parziali): 1» e totali non calcolabili","Episodi trovati (parziali): 1" in text and "Tempo oltre soglia: non calcolabile" in text,text[:1800])
    check("numero di buchi e elenco apribile (<details>) con «buchi»","3 buchi" in text and d.count("<details")>=2 and "<summary" in d,text[:1200])
    check("durate leggibili («30 min»)","30 min" in text)
    check("nessun «NaN», «undefined» o «null» a schermo",not re.search(r"NaN|undefined|\bnull\b",text),text[:300])
    shot=SHOTS+"/analisi.png"
    subprocess.run([CHROME,"--headless=new","--no-sandbox","--disable-gpu","--disable-dev-shm-usage","--virtual-time-budget=20000","--window-size=1100,2400","--screenshot="+shot,"http://localhost:%d/#analisi"%HTTP_PORT],env=cenv,capture_output=True,text=True,timeout=90)
    check("uno schermo di prova è stato scritto in "+SHOTS,os.path.exists(shot) and os.path.getsize(shot)>5000,shot)
    dark=SHOTS+"/analisi_scuro.png"
    subprocess.run([CHROME,"--headless=new","--no-sandbox","--disable-gpu","--disable-dev-shm-usage","--virtual-time-budget=20000","--window-size=1100,2400","--force-dark-mode","--enable-features=WebContentsForceDark","--screenshot="+dark,"http://localhost:%d/#analisi"%HTTP_PORT],env=cenv,capture_output=True,text=True,timeout=90)
    print("    schermate: "+shot+" , "+dark+" (il tema scuro con --force-dark-mode è solo una prova indicativa)")

sec("Chiave: /api/analisi/* chiede X-Chiave, /pagina/analisi/* solo da questo computer")
stop();write_conf(conf(sensors_new(),key=KEY));start();check("il programma riparte con la chiave",wait(up,30))
P="/api/analisi/riepilogo?"+q(da=DA,a=A)
check("senza chiave: 401 su tutte e tre le rotte",raw(P)[0]==401 and raw("/api/analisi/copertura?"+q(codice="CO2-SALA",da=DA,a=A))[0]==401 and raw("/api/analisi/superamenti?"+q(codice="CO2-SALA",soglia="CO2-1000",da=DA,a=A))[0]==401)
check("chiave sbagliata: 401",raw(P,{"X-Chiave":KEY+"x"})[0]==401)
check("chiave giusta: 200",api(P,{"X-Chiave":KEY})[0]==200 and api("/api/analisi/copertura?"+q(codice="CO2-SALA",da=DA,a=A),{"X-Chiave":KEY})[0]==200)
check("la risposta d'errore con la chiave giusta resta 400/404",raw("/api/analisi/copertura?"+q(codice="XX",da=DA,a=A),{"X-Chiave":KEY})[0]==404 and raw("/api/analisi/copertura",{"X-Chiave":KEY})[0]==400)
check("/pagina/analisi/* da questo computer senza chiave: 200 (come /pagina/*)",api("/pagina/analisi/riepilogo?"+q(da=DA,a=A))[0]==200)
check("la chiave non compare nelle risposte",KEY not in raw(P,{"X-Chiave":KEY})[2].decode()+raw("/assets/analisi.js")[2].decode())
rc=stop();check("arresto pulito: uscita 0",rc==0,rc)

sec("Un file di configurazione v0.4.31 (senza i campi nuovi): il programma parte e risponde con i valori di prima")
write_conf(conf(old));start();check("parte",wait(up,30))
c,j=api("/api/analisi/riepilogo?"+q(da=DA,a=A))
s=j["sensori"][0] if c==200 else {}
check("risponde: locale vuoto, intervallo atteso 300, nessuna soglia, copertura calcolata (28 letture, 81.5 %)",c==200 and s.get("locale")=="" and s.get("intervallo_atteso_secondi")==300 and s.get("soglie")==[] and s["copertura"]["base"]["letture_valide"]==28 and s["copertura"]["base"]["copertura_pct"]==81.5,(c,j))
check("la vecchia configurazione resta valida; /api/letture ha i campi aggiuntivi compatibili",set(api("/api/letture?limite=1")[1])=={"letture","ultimo_id","altre","archivio_id"} and api("/api/stato")[1]["versione"]=="0.4.44.24")
rc=stop();check("arresto pulito: uscita 0",rc==0,rc)

# ------------------------------------------------------------------------------------------------
sec("--rapporto (senza avviare il servizio)")
write_conf(conf(sensors_new()))
out=WORK+"/rapporto";DAY0=(NOW-datetime.timedelta(days=2)).strftime("%Y-%m-%d");DAY1=(NOW+datetime.timedelta(days=1)).strftime("%Y-%m-%d")
rc,o=run(["--rapporto",out,"--da",DAY0,"--a",DAY1])
check("--rapporto: uscita 0 e frase con i due file",rc==0 and "copertura.csv" in o and "superamenti.csv" in o,(rc,o))
check("non ha avviato il servizio (la porta HTTP non risponde)",raw("/api/stato")[0]==0)
check("i due file ci sono, UTF-8 senza BOM",all(os.path.exists(out+"/"+f) for f in ("copertura.csv","superamenti.csv")) and not open(out+"/copertura.csv","rb").read().startswith(b"\xef\xbb\xbf"))
def readcsv(name):
    txt=open(out+"/"+name,encoding="utf-8").read()
    lines=txt.split("\n");head=[l for l in lines if l.startswith("#")]
    body="\n".join(l for l in lines if l and not l.startswith("#"))
    return txt,head,list(csv.DictReader(io.StringIO(body),delimiter=";"))
for name,method in (("copertura.csv","copertura v1"),("superamenti.csv","superamenti v1")):
    txt,head,rows=readcsv(name)
    check(name+": righe «#» in testa con periodo, metodo e versione, data di produzione, regola dei dati certi",
          len(head)==7 and all(l.startswith("# ") for l in head) and head[0].startswith("# ") and txt.startswith("#") and any("Periodo: dal "+DAY0+" al "+DAY1 in l for l in head) and any(method in l and l.rstrip().rstrip('"').endswith("versione del programma: 0.4.44.24") for l in head)
          and any(l.startswith("# Prodotto il: ") and re.search(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ",l) for l in head) and any("Regola dei dati certi" in l and "50 %" in l for l in head),head)
_,_,rows=readcsv("copertura.csv");R={r["codice"]:r for r in rows}
check("copertura.csv: una riga per sensore, nell'ordine del file",[r["codice"] for r in rows]==["CO2-SALA","PARZIALE","MUTO-1","ENERGIA","NUOVO"],[r["codice"] for r in rows])
r=R["CO2-SALA"]
check("riga CO2-SALA: nome, locale, intervallo 300, periodo utile dalla prima lettura, 28 valide, 0 da verificare, 2 rifiutate",r["nome"]=="CO2 sala riunioni" and r["locale"]=="Sala riunioni, primo piano" and r["intervallo_atteso_secondi"]=="300" and r["periodo_utile_da_utc"]==ts(0) and r["letture_valide"]=="28" and r["letture_da_verificare"]=="0" and r["letture_rifiutate"]=="2" and r["quota_escluse_pct"]=="6.7",r)
check("riga CO2-SALA: classe CON_BUCHI, tre buchi (due noti più la coda fino ad adesso), muto da +190 minuti, calcolabile",r["classe"]=="CON_BUCHI" and r["buchi_numero"]=="3" and r["sensore_muto"]=="si" and r["muto_da_utc"]==ts(190) and r["calcolabile"]=="si" and re.fullmatch(r"\d+\.\d",r["copertura_pct"]) is not None,r)
check("il punto decimale è un punto e il separatore è «;» (nessuna virgola nei numeri)",not re.search(r"\d,\d",open(out+"/copertura.csv",encoding="utf-8").read().split("\n",5)[-1].replace("Sala riunioni, primo piano","")))
check("MUTO-1 (nessuna lettura): «non calcolabile» in copertura, classe, buchi; mai uno zero",R["MUTO-1"]["copertura_pct"]=="non calcolabile" and R["MUTO-1"]["classe"]=="non calcolabile" and R["MUTO-1"]["buchi_numero"]=="non calcolabile" and R["MUTO-1"]["calcolabile"]=="no" and R["MUTO-1"]["motivo"],R["MUTO-1"])
check("NUOVO (in servizio da domani): «non calcolabile» con il motivo",R["NUOVO"]["copertura_pct"]=="non calcolabile" and "in servizio" in R["NUOVO"]["motivo"],R["NUOVO"])
check("ENERGIA: 3 valide, 1 da verificare",R["ENERGIA"]["letture_valide"]=="3" and R["ENERGIA"]["letture_da_verificare"]=="1",R["ENERGIA"])
_,_,rows=readcsv("superamenti.csv")
ep=[r for r in rows if r["codice"]=="CO2-SALA" and r["soglia"]=="CO2-1000" and r["riga"]=="episodio"];tot=[r for r in rows if r["codice"]=="CO2-SALA" and r["soglia"]=="CO2-1000" and r["riga"]=="totale"]
check("superamenti.csv: i due episodi di CO2-SALA con inizio, fine, durata, estremo, letture, chiuso da buco",len(ep)==2 and (ep[0]["inizio_utc"],ep[0]["fine_utc"],ep[0]["durata_secondi"],ep[0]["estremo"],ep[0]["letture"],ep[0]["chiuso_da_buco"])==(ts(30),ts(50),"1200","1500","4","no")
      and (ep[1]["inizio_utc"],ep[1]["fine_utc"],ep[1]["durata_secondi"],ep[1]["estremo"],ep[1]["letture"],ep[1]["chiuso_da_buco"])==(ts(160),ts(170),"600","1100","2","si"),ep)
check("riga di totale per soglia: 1800 s e 2 episodi, 1 episodio breve escluso, non parziale",len(tot)==1 and tot[0]["durata_secondi"]=="1800" and tot[0]["episodi"]=="2" and tot[0]["episodi_brevi_esclusi"]=="1" and tot[0]["parziale"]=="no",tot)
t2=[r for r in rows if r["codice"]=="CO2-SALA" and r["soglia"]=="CO2-BASSA" and r["riga"]=="totale"]
check("soglia senza superamenti con buona copertura: totale 0 s e 0 episodi (zero certo)",len(t2)==1 and t2[0]["durata_secondi"]=="0" and t2[0]["episodi"]=="0",t2)
tp=[r for r in rows if r["codice"]=="PARZIALE" and r["riga"]=="totale"];ep_p=[r for r in rows if r["codice"]=="PARZIALE" and r["riga"]=="episodio"]
check("sensore con pochi dati: totale «non calcolabile», episodio trovato segnato «parziale»",len(tp)==1 and tp[0]["durata_secondi"]=="non calcolabile" and tp[0]["episodi"]=="non calcolabile" and tp[0]["parziale"]=="si" and len(ep_p)==1 and ep_p[0]["parziale"]=="si" and "parziale" in ep_p[0]["nota"],(tp,ep_p))
tm=[r for r in rows if r["codice"]=="MUTO-1" and r["riga"]=="totale"]
check("sensore senza letture: totale «non calcolabile» e nessun episodio",len(tm)==1 and tm[0]["durata_secondi"]=="non calcolabile" and tm[0]["episodi"]=="non calcolabile" and not [r for r in rows if r["codice"]=="MUTO-1" and r["riga"]=="episodio"],tm)
shutil.rmtree(out);rc,o=run(["--rapporto",out,"--da",DAY0,"--a",DAY0])
txt,head,rows=readcsv("copertura.csv")
check("un giorno senza letture: tutti i sensori «non calcolabile», nessuno zero",rc==0 and all(r["copertura_pct"]=="non calcolabile" for r in rows) and len(rows)==5,(rc,o,[r["copertura_pct"] for r in rows]))
env_nodb=dict(env,RACCOGLITORE_DB=WORK+"/non_esiste.sqlite");rc,o=run(["--rapporto",WORK+"/r2","--da",DAY0,"--a",DAY1],e=env_nodb)
check("senza archivio: frase e uscita 1, nessun archivio creato",rc==1 and "non esiste" in o and not os.path.exists(WORK+"/non_esiste.sqlite"),(rc,o))

sec("Registro del programma e processi")
L=srvlog()
check("nessuna eccezione non gestita né errore 500 nel registro",not re.search(r"Unhandled|A request failed|^\s+at [A-Za-z]",L,re.M),[l for l in L.split("\n") if re.search(r"Unhandled|A request failed|^\s+at ",l)][:5])
check("la chiave non compare nel registro",KEY not in L)
broker.stop()
ps=subprocess.run(["ps","-eo","args"],capture_output=True,text=True).stdout
check("nessun processo del Raccoglitore rimasto acceso",not [l for l in ps.split("\n") if "SwissFm.Raccoglitore" in l],[l for l in ps.split("\n") if "SwissFm.Raccoglitore" in l])
print(f"\nTOTALE PASS={ok} FAIL={fail}"+("" if chrome_done else "  (Chrome non provato)"));sys.exit(1 if fail else 0)
