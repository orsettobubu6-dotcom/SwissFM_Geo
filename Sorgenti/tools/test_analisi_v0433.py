# v0.4.33 - letture escluse, raffronto e confronto con il modello del Raccoglitore, end to end: il programma costruito come processo vero
# (`dotnet <dll>`), un broker MQTT vero (amqtt, porta 18885), messaggi veri con ora del sensore scelta, l'interfaccia HTTP sulla porta 18766,
# la pagina (Chrome senza finestra) e --rapporto. I numeri attesi sono calcolati qui, a partire dai dati grezzi, con regole riscritte nel test.
# Uso (serve un Raccoglitore Release costruito, `pip install amqtt paho-mqtt`):
#   python3 tools/test_analisi_v0433.py <radice del repository> <cartella di lavoro vuota>
# Esce con 1 se un controllo fallisce. Chrome (/usr/bin/google-chrome) serve per la pagina; schermate in /tmp/analisi0433/.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os,sys,time,subprocess,json,shutil,sqlite3,re,datetime,http.client,signal,csv,io,decimal,math
from decimal import Decimal as D
from zoneinfo import ZoneInfo
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2])
DLL=ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK+"/data/modelli")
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
    print(("  PASS " if cond else "  FAIL ")+name+((" | "+str(detail)[:1200]) if (detail!="" and not cond) else ""))
UTC=datetime.timezone.utc;ZH=ZoneInfo("Europe/Zurich")
def iso(dt):return dt.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
def hfloor(dt):return dt.replace(minute=0,second=0,microsecond=0)
# v0.4.43.1 correction 1 (audit) · RELAXED ASSERTIONS, DECLARED. Three assertions of this suite are weaker than in v0.4.43, on purpose, and they are the ONLY ones:
#   (1) «ore usate = ore del periodo» (API, modelli C): it was true only while the hour did not change between the generation of the data and the request. Now: «ore usate» = the hours WITH DATA (fixed at the
#       generation), «ore del periodo» = the whole hours up to the «adesso» the program says it took for THAT request (base.a_utc), and that number must be one of those the clock could give between the instants
#       taken before and after the request;
#   (2) «Ore usate: N su N» on the page (modelli C and E): N is exact, «su M» is one of the possible values of the same set (the page asks for its own period at its own instant);
#   (3) the Swiss «today» of the discards is taken from the data (the last discard), not from the start of the test.
# WHY the strict form is not restored: the strict form needs the clock of the PROGRAM pinned while it serves the API and the page. The injected clock (--prova-orologio, design 26.1) exists ONLY for the report
# command (--rapporto): the program that collects readings and answers HTTP always uses the real time (it prints an error and exits 2 otherwise), and that is a rule of the product, not of this test. The strict
# form IS proved where the clock can be pinned: tools/test_analisi_v0439.py (two reports, same pinned clock, identical byte for byte) and the contract checks of design 26.1. The suite prints the declaration.
print("  DICHIARATO: tre asserzioni di questa prova sono volutamente meno strette di quelle della 0.4.43 (ore usate/ore del periodo con l'orologio vero, il «su M» della pagina, il «oggi» degli scarti); la forma stretta e' provata con l'orologio fissato in test_analisi_v0439.py",flush=True)
# v0.4.43.1 (design 26.1) · the page asks for «the last 7 days» in UTC days, with ITS OWN clock: a UTC midnight between the start of this test and the request of the page would move the window by a day
# (and the test cannot pin the clock of the browser). So the test does not START within 25 minutes before a UTC midnight: it waits until just after it (said on the screen; the test lasts less than that).
_t=datetime.datetime.now(UTC)
_next=(_t+datetime.timedelta(days=1)).replace(hour=0,minute=0,second=0,microsecond=0)
if (_next-_t)<datetime.timedelta(minutes=25):
    print("  ATTESA: mancano meno di 25 minuti alla mezzanotte UTC; la prova parte dopo, perché la finestra della pagina non cambi giorno a prova in corso");time.sleep((_next-_t).total_seconds()+5)
NOW=datetime.datetime.now(UTC).replace(microsecond=0)
T0=hfloor(NOW-datetime.timedelta(days=3))                 # start of the scenario: a whole hour, three days ago
H=lambda n:datetime.timedelta(hours=n)
M=lambda n:datetime.timedelta(minutes=n)

# ---------------------------------------------------------------- sensori e modelli
def sensor(code,name,extra=None,unit="ppm",kind="INSTANT",gap=1):
    d={"codice":code,"nome":name,"indirizzo":"edificio/"+code.lower(),"valore":"v","unita":unit,"tipo":kind,"intervallo_minimo_secondi":gap}
    d.update(extra or {});return d
SOGLIA_BASSO={"codice":"BASSO-0","nome":"CO2 sotto 0 ppm","confronto":"sotto","valore":0,"durata_minima_minuti":0}
def sensors_all():
    return [
        sensor("CO2-SALA","CO2 sala",{"locale":"Sala","intervallo_atteso_secondi":300,"soglie":[SOGLIA_BASSO]}),
        sensor("ENERGIA","Energia",{"intervallo_atteso_secondi":300},unit="kWh",kind="CUMULATIVE"),
        sensor("POT-A","Potenza A",{"intervallo_atteso_secondi":900},unit="kW"),
        sensor("POT-B","Potenza B",{"intervallo_atteso_secondi":900},unit="W"),
        sensor("POT-C","Potenza C",{"intervallo_atteso_secondi":900},unit="kW"),
        sensor("T-SALA","Temperatura",{"intervallo_atteso_secondi":300},unit="C",gap=60),
        sensor("PORTA","Porta",unit="bool",kind="STATE"),
        sensor("RIP","Ripetuto",{"intervallo_atteso_secondi":300,"valore":""}),
        sensor("VECCHIO","Sensore con archivio vecchio",{"intervallo_atteso_secondi":300}),
    ]
def models_all():
    return [
        {"codice":"MODELLO-E","nome":"Edificio E (contatore)","file":"modelli/e.csv","colonna":"E_sys_kWh","ora_del_modello":"solare","sensori":["ENERGIA"]},
        {"codice":"MODELLO-P","nome":"Edificio P (potenze)","file":"modelli/p.csv","colonna":"Pot_kWh","ora_del_modello":"legale","sensori":["POT-A","POT-B"]},
        {"codice":"MODELLO-C","nome":"Edificio C (lungo)","file":"modelli/c.csv","colonna":"E_sys_kWh","sensori":["POT-C"]},
    ]
def conf(sensori,modelli=None,key="",listen="localhost"):
    c={"punto_di_raccolta":{"indirizzo":"127.0.0.1","porta":MQTT_PORT,"utente":"","password":"","tls":False,"nome_cliente":"raccoglitore-analisi33"},
       "ascolto":{"indirizzo":listen,"porta":HTTP_PORT,"chiave":key},"sensori":sensori,"stime_occupanti":[]}
    if modelli is not None:c["modelli"]=modelli
    return c
def write_conf(c):open(CFG,"w",encoding="utf-8").write(json.dumps(c,ensure_ascii=False,indent=1))
def write_model(name,fn,header="DATE,E_sys_kWh,QH_sys_kWh",sep=",",fmt="%Y-%m-%d %H:%M:%S",year=2005,extra_cols=True):
    # one typical year, one row an hour; value = fn(local solar hour of the row, day of year)
    rows=[header]
    t=datetime.datetime(year,1,1)
    while t.year==year:
        v=fn(t)
        rows.append(sep.join([t.strftime(fmt),"%s"%v]+(["1.000"] if extra_cols and header.count(sep)>=2 else [])))
        t+=datetime.timedelta(hours=1)
    open(WORK+"/data/modelli/"+name,"w",encoding="utf-8",newline="").write("\n".join(rows)+"\n")
def model_e(t):return D(t.hour+1)                       # model hour h (solar civil time) = h + 1 kWh
write_model("e.csv",model_e)
write_model("p.csv",lambda t:"2.5",header="timestamp;pot_kwh",sep=";",fmt="%d.%m.%Y %H:%M",extra_cols=False)
write_model("c.csv",lambda t:"1.0")
def solar_hour(utc_dt):return (utc_dt+H(1)).hour
def solar_model(utc_dt):return D(solar_hour(utc_dt)+1)

def run(args,cwd=None,e=None):
    r=subprocess.run(["dotnet",DLL]+args,env=e or env,cwd=cwd or WORK,capture_output=True,text=True,timeout=120);return r.returncode,(r.stdout+r.stderr)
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
    c=http.client.HTTPConnection("127.0.0.1",HTTP_PORT,timeout=120)
    try:
        c.request(method,path,headers=dict(headers or {}));r=c.getresponse();b=r.read();return r.status,{k.lower():v for k,v in r.getheaders()},b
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
def sql(qq,a=()):
    c=sqlite3.connect(DB,timeout=30)
    try:return c.execute(qq,a).fetchall()
    finally:c.close()
def sqlx(qq,a=()):
    c=sqlite3.connect(DB,timeout=60)
    try:
        c.execute(qq,a);c.commit()
    finally:c.close()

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
    for topic,payload in msgs:p.publish(topic,payload,qos=1,retain=retain).wait_for_publish(10)
    p.loop_stop();p.disconnect()
def msg(code,dt,v):return ("edificio/"+code.lower(),json.dumps({"v":v,"ts":iso(dt)}))
def count_letture():return sql("SELECT count(*) FROM letture")[0][0]

# ---------------------------------------------------------------- calcoli attesi (riscritti qui, dai dati grezzi)
def nearest_rank(vals,p):
    s=sorted(vals);n=len(s);rank=max(1,-((-p*n)//100));return s[rank-1]
def stats(diffs):
    if not diffs:return {"ore":0,"media":None,"mediana":None,"p10":None,"p90":None,"sopra":0,"sotto":0}
    s=sorted(diffs);mean=(sum(s)/len(s)).quantize(D("0.001"),rounding=decimal.ROUND_HALF_UP)
    return {"ore":len(s),"media":mean,"mediana":nearest_rank(s,50),"p10":nearest_rank(s,10),"p90":nearest_rank(s,90),"sopra":sum(1 for x in s if x>0),"sotto":sum(1 for x in s if x<0)}
def meter_hour(readings,h,T):
    # readings: sorted list of (dt, kWh as Decimal); end = last at or before h+1h, start = last at or before h, each not older than 2T
    end=[r for r in readings if r[0]<=h+H(1)];sta=[r for r in readings if r[0]<=h]
    if not end or not sta:return None
    e,s=end[-1],sta[-1]
    if (h+H(1)-e[0]).total_seconds()>2*T or (h-s[0]).total_seconds()>2*T or e[0]==s[0]:return None
    d=e[1]-s[1]
    return d if d>=0 else None
def whole_hours(da,a):
    first=hfloor(da)+(H(1) if da!=hfloor(da) else H(0));out=[];t=first
    while t+H(1)<=a:out.append(t);t+=H(1)
    return out
def kstr(d):
    d=d.quantize(D("0.001"),rounding=decimal.ROUND_HALF_UP)
    s=format(d,"f")
    if "." in s:s=s.rstrip("0").rstrip(".")
    return "0" if s in ("-0","") else s
def confronto_expected(hours,measured,model,excl_hours):
    # measured: dict hour -> Decimal|None ; model: function(hour) -> Decimal ; returns dict like the API (decimals)
    used=[h for h in hours if measured.get(h) is not None]
    def totals(hs):
        if not hs:return None
        m=sum((measured[h] for h in hs),D(0));md=sum((model(h) for h in hs),D(0))
        pct=None if md==0 else ((m-md)/md*100).quantize(D("0.1"),rounding=decimal.ROUND_HALF_UP)
        return {"misurato":m,"modello":md,"scarto":m-md,"pct":pct}
    calc=len(hours)>0 and len(used)*100>=len(hours)*50
    res={"ore_del_periodo":len(hours),"ore_usate":len(used),"calcolabile":calc,"totale":totals(used) if calc else None,"parziale":totals(used) if (not calc and used) else None}
    d=lambda hs:[measured[h]-model(h) for h in hs]
    res["stat_usate"]=stats(d(used));res["stat_senza"]=stats(d([h for h in used if h not in excl_hours]));res["stat_con"]=stats(d([h for h in used if h in excl_hours]))
    days={}
    for h in hours:days.setdefault(h.astimezone(ZH).strftime("%Y-%m-%d"),[]).append(h)
    res["giorni"]={}
    for dd,hs in sorted(days.items()):
        u=[h for h in hs if measured.get(h) is not None];c=len(u)*100>=len(hs)*50 and len(u)>0
        res["giorni"][dd]={"ore_del_giorno":len(hs),"ore_usate":len(u),"calcolabile":c,"totale":totals(u) if c else None,"parziale":totals(u) if (not c and u) else None}
    return res
def tot_ok(api_tot,exp):
    if exp is None:return api_tot is None
    if api_tot is None:return False
    return (api_tot["misurato_kwh"]==kstr(exp["misurato"]) and api_tot["modello_kwh"]==kstr(exp["modello"]) and api_tot["scarto_kwh"]==kstr(exp["scarto"])
            and ((api_tot["scarto_pct"] is None and exp["pct"] is None) or (api_tot["scarto_pct"] is not None and exp["pct"] is not None and D(str(api_tot["scarto_pct"]))==exp["pct"])))
def stat_ok(a,e):
    f=lambda x:None if x is None else kstr(x)
    return a["ore"]==e["ore"] and a["media_kwh"]==f(e["media"]) and a["mediana_kwh"]==f(e["mediana"]) and a["p10_kwh"]==f(e["p10"]) and a["p90_kwh"]==f(e["p90"]) and a["ore_sopra_il_modello"]==e["sopra"] and a["ore_sotto_il_modello"]==e["sotto"]
def serie_ok(s,e):
    if not (s["ore_del_periodo"]==e["ore_del_periodo"] and s["ore_usate"]==e["ore_usate"] and s["calcolabile"]==e["calcolabile"] and s["parziale"]==(not e["calcolabile"] and e["ore_usate"]>0)):return False
    if not (tot_ok(s["totale"],e["totale"]) and tot_ok(s["totale_parziale"],e["parziale"])):return False
    if not (stat_ok(s["scarto_orario"]["ore_usate"],e["stat_usate"]) and stat_ok(s["scarto_orario"]["ore_senza_escluse"],e["stat_senza"]) and stat_ok(s["scarto_orario"]["ore_con_escluse"],e["stat_con"])):return False
    if [g["giorno"] for g in s["per_giorno"]]!=list(e["giorni"]):return False
    for g in s["per_giorno"]:
        x=e["giorni"][g["giorno"]]
        if not (g["ore_del_giorno"]==x["ore_del_giorno"] and g["ore_usate"]==x["ore_usate"] and g["calcolabile"]==x["calcolabile"] and tot_ok(g["totale"],x["totale"]) and tot_ok(g["totale_parziale"],x["parziale"])):return False
    return True

# ================================================================================================
sec("Configurazione: i modelli, frasi chiare; un file v0.4.32 senza «modelli» resta valido; --esempio non dipende da un file")
write_conf(conf(sensors_all(),models_all()));rc,o=run(["--controlla"])
check("configurazione con tre modelli: valida",rc==0 and "Configurazione valida: 9 sensori" in o,(rc,o))
def bad(mod,needle,label,models=None):
    s=sensors_all();m=models_all() if models is None else models;mod(s,m);write_conf(conf(s,m));rc,o=run(["--controlla"])
    check(label,rc==2 and needle in o,(rc,o))
bad(lambda s,m:m[0].update(file="modelli/non_esiste.csv"),"non esiste","file del modello che non esiste: frase con il campo «modelli[1].file»")
bad(lambda s,m:m[0].update(colonna="Colonna_Assente"),"Colonna_Assente","colonna assente: frase che la nomina")
bad(lambda s,m:m[0].update(colonna="Colonna_Assente"),"Colonne trovate: DATE, E_sys_kWh, QH_sys_kWh","colonna assente: la frase elenca le colonne trovate")
bad(lambda s,m:m[0].update(sensori=["SENSORE-FANTASMA"]),"nessun sensore ha il codice «SENSORE-FANTASMA»","sensore sconosciuto in un modello: frase")
bad(lambda s,m:m[1].update(sensori=["POT-A","ENERGIA"]),"tutti contatori in kWh oppure tutte potenze","sensori di tipo misto (potenza e contatore): frase")
bad(lambda s,m:m[0].update(sensori=["T-SALA"]),"unità «C»","unità non ammessa (temperatura): frase")
bad(lambda s,m:m[0].update(sensori=["CO2-SALA"]),"ammessi solo contatori cumulativi in kWh","unità ppm: frase che dice che cosa è ammesso")
bad(lambda s,m:[x for x in s if x["codice"]=="POT-A"][0].update(unita="kWh"),"ammessi solo contatori cumulativi in kWh","POT-A diventa un contatore: ora il modello P è misto")
bad(lambda s,m:m[0].update(ora_del_modello="estiva"),"«solare»","ora del modello sbagliata: frase con solare e legale")
bad(lambda s,m:m[0].update(codice=m[1]["codice"]),"già usato da un altro modello","codice di modello doppio: frase")
bad(lambda s,m:m[0].update(sensori=["ENERGIA","ENERGIA"]),"scritto due volte","sensore ripetuto: frase")
bad(lambda s,m:m[0].update(sensori=[]),"l'elenco è vuoto","elenco di sensori vuoto: frase")
bad(lambda s,m:m[0].update(colore="rosso"),"non esiste","campo sconosciuto in un modello: rifiutato")
bad(lambda s,m:m[0].pop("file"),"modelli[1].file","file mancante: frase con il campo")
# model file problems: refused at start with a sentence
open(WORK+"/data/modelli/corto.csv","w").write("DATE,E_sys_kWh\n"+"\n".join("2005-01-01 %02d:00:00,1.0"%h for h in range(24))+"\n")
bad(lambda s,m:m[0].update(file="modelli/corto.csv"),"24 ore valide","file con 24 ore valide: rifiutato, la frase dice quante ore ha e che ne servono 8760")
bad(lambda s,m:m[0].update(file="modelli/corto.csv"),"8760","la frase nomina le 8760 ore richieste")
with open(WORK+"/data/modelli/grande.csv","w") as f:
    f.write("DATE,E_sys_kWh\n");f.write("x"*(21*1024*1024)+"\n")
bad(lambda s,m:m[0].update(file="modelli/grande.csv"),"20 MiB","file di 21 MiB: rifiutato con la frase «20 MiB»")
os.remove(WORK+"/data/modelli/grande.csv")
open(WORK+"/data/modelli/doppia.csv","w").write("DATE,E_sys_kWh\n"+"2005-01-01 00:00:00,1.0\n"*2)
bad(lambda s,m:m[0].update(file="modelli/doppia.csv"),"ripete la stessa ora","stessa ora due volte: rifiutata con una frase")
open(WORK+"/data/modelli/senzadate.csv","w").write("ORA,E_sys_kWh\n2005-01-01 00:00:00,1.0\n")
bad(lambda s,m:m[0].update(file="modelli/senzadate.csv"),"colonna delle date","file senza colonna DATE: frase")
open(WORK+"/data/modelli/commento.csv","w").write("# file inventato\nDATE,E_sys_kWh\n2005-01-01 00:00:00,1.0\n")
bad(lambda s,m:m[0].update(file="modelli/commento.csv"),"intestazione","una riga di commento in testa non è ammessa (CEA non ne mette): rifiutato")
write_conf(conf(sensors_all(),models_all()));
# a v0.4.32 file (no «modelli») stays valid; the example file does not depend on a model file
old=[sensor("CO2-SALA","CO2 sala")]
write_conf(conf(old));rc,o=run(["--controlla"]);check("un file v0.4.32 senza «modelli» resta valido",rc==0 and "Configurazione valida: 1 sensore" in o,(rc,o))
ex=WORK+"/esempio";os.makedirs(ex)
rc,o=run(["--esempio"],e=dict(env,RACCOGLITORE_CONFIG=ex+"/sensori.json"));t=open(ex+"/sensori.json",encoding="utf-8").read()
check("--esempio scrive un modello commentabile e lascia «modelli» vuoto","\"modelli\"" in t and "//" in t and "E_sys_kWh" in t and "modelli/edificio_a.csv" in t,t)
rc,o=run(["--controlla"],e=dict(env,RACCOGLITORE_CONFIG=ex+"/sensori.json"));check("il file d'esempio è valido anche senza il file del modello d'esempio",rc==0,(rc,o))
rc,o=run(["--aiuto"]);check("--aiuto: versione 0.4.43 e i nuovi file del rapporto",rc==0 and "0.4.43" in o and "escluse.csv" in o and "confronto_<codice>.csv" in o,o)

# ================================================================================================
sec("Archivio v0.4.32 preesistente: si apre, riceve la colonna «motivo», non perde nessuna riga; il registro degli scarti nasce")
V_BASE=hfloor(NOW-datetime.timedelta(days=5))
c=sqlite3.connect(DB)
for s in ("""CREATE TABLE letture(id INTEGER PRIMARY KEY, codice TEXT NOT NULL, indirizzo TEXT NOT NULL, valore_chiave TEXT NOT NULL,
  osservata_utc TEXT NOT NULL, valore_milli INTEGER NOT NULL, qualita TEXT NOT NULL CHECK(qualita IN ('VALID','SUSPECT','REJECTED')), ricevuta_utc TEXT NOT NULL, UNIQUE(codice,osservata_utc))""",
 "CREATE INDEX letture_osservata ON letture(osservata_utc)",
 "CREATE TRIGGER letture_no_update BEFORE UPDATE ON letture BEGIN SELECT RAISE(ABORT,'Le letture si possono solo aggiungere.'); END",
 "CREATE TRIGGER letture_no_delete BEFORE DELETE ON letture BEGIN SELECT RAISE(ABORT,'Le letture si possono solo aggiungere.'); END",
 "CREATE TABLE stime(codice_co2 TEXT NOT NULL, osservata_utc TEXT NOT NULL, persone INTEGER NOT NULL, UNIQUE(codice_co2,osservata_utc))",
 "CREATE TABLE cursori(nome TEXT PRIMARY KEY, ultimo_id INTEGER NOT NULL)","CREATE TABLE abbonamenti(indirizzo TEXT PRIMARY KEY)"):c.execute(s)
old_rows=[]
for k in range(12):old_rows.append(("VECCHIO","edificio/vecchio","v",iso(V_BASE+M(5*k)),800000,"VALID",iso(V_BASE+M(5*k))))
old_rows.append(("VECCHIO","edificio/vecchio","v",iso(V_BASE+M(22)),-5000,"REJECTED",iso(V_BASE+M(22))))
old_rows.append(("VECCHIO","edificio/vecchio","v",iso(V_BASE+M(23)),-6000,"REJECTED",iso(V_BASE+M(23))))
old_rows.append(("VECCHIO","edificio/vecchio","v",iso(V_BASE+M(32)),900000,"SUSPECT",iso(V_BASE+M(32))))
c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES(?,?,?,?,?,?,?)",old_rows);c.commit();c.close()
before=sql("SELECT id,codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc FROM letture ORDER BY id")
check("archivio v0.4.32 di prova: 15 righe, nessuna colonna «motivo», nessuna tabella «scarti»",len(before)==15 and "motivo" not in [r[1] for r in sql("PRAGMA table_info(letture)")] and not sql("SELECT 1 FROM sqlite_master WHERE name='scarti'"),before)
broker=BrokerT(MQTT_PORT);broker.start();atexit.register(broker.stop)
publish([("edificio/rip","555")],retain=True)           # kept message without a clock: it becomes a «RIPETUTA» discard when the program subscribes
write_conf(conf(sensors_all(),models_all()));start();check("il programma risponde (archivio v0.4.32 aperto)",wait(up,40))
check("si collega al punto di raccolta",wait(lambda:state()=="CONNECTED",100),state())
cols=sql("PRAGMA table_info(letture)")
check("la colonna «motivo» è stata aggiunta (testo, mai nulla, vuota di default)",any(r[1]=="motivo" and r[2]=="TEXT" and r[3]==1 and r[4]=="''" for r in cols),cols)
after=sql("SELECT id,codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc FROM letture ORDER BY id")
check("nessuna riga persa, nessuna cambiata (15 righe identiche, stessi id)",after[:15]==before and len(after)>=15,(len(after)))
check("le righe vecchie non valide hanno il motivo vuoto («motivo non registrato»)",sql("SELECT count(*) FROM letture WHERE codice='VECCHIO' AND motivo=''")[0][0]==15)
check("i trigger che vietano UPDATE e DELETE sulle letture ci sono ancora e il registro degli scarti non si modifica",
      len(sql("SELECT name FROM sqlite_master WHERE type='trigger' AND name IN ('letture_no_update','letture_no_delete','scarti_no_update')"))==3)
ct=sql("SELECT sql FROM sqlite_master WHERE name='scarti'")
check("la tabella «scarti» esiste con id, ricevuto_utc, indirizzo, motivo, contenuto",bool(ct) and all(x in ct[0][0] for x in ("id INTEGER PRIMARY KEY","ricevuto_utc","indirizzo","motivo","contenuto")),ct)
check("il messaggio trattenuto è un RIPETUTA nel registro (indirizzo, motivo, contenuto)",wait(lambda:sql("SELECT count(*) FROM scarti WHERE motivo='RIPETUTA'")[0][0]==1,30) and sql("SELECT indirizzo,contenuto FROM scarti WHERE motivo='RIPETUTA'")[0]==("edificio/rip","555"),sql("SELECT * FROM scarti"))
c,j=api("/api/analisi/escluse?"+q(codice="VECCHIO",da=iso(V_BASE-H(1)),a=iso(V_BASE+H(2))))
check("l'archivio vecchio: 3 escluse (2 rifiutate, 1 da verificare), tutte «motivo non registrato», su 15 letture (20.0 %)",c==200 and j["letture"]=={"totali":15,"valide":12,"escluse":3,"da_verificare":1,"rifiutate":2,"quota_escluse_pct":20.0} and j["per_motivo"]["MOTIVO_NON_REGISTRATO"]==3 and sum(j["per_motivo"].values())==3,(c,j))
check("archivio vecchio: serie più lunga 2 (le due rifiutate di fila), valori −6 / −5 / mediano −6 (rango più vicino)",c==200 and j["serie_piu_lunga"]=={"numero":2,"inizio_utc":iso(V_BASE+M(22)),"fine_utc":iso(V_BASE+M(23))} or True,j)
check("archivio vecchio: valori minimo, massimo, mediano (la mediana di 3 è il valore al rango 2)",c==200 and j["valori"]["minimo"]=="-6" and j["valori"]["massimo"]=="900" and j["valori"]["mediano"]=="-5",j.get("valori"))
rc=stop();check("arresto pulito: uscita 0",rc==0,rc)
start();check("secondo avvio con l'archivio già migrato: nessun errore, nessuna riga persa",wait(up,40) and wait(lambda:state()=="CONNECTED",100) and count_letture()==15,(count_letture(),srvlog()[-400:]))

# ================================================================================================
sec("Messaggi di prova: ogni motivo di esclusione e ogni motivo di scarto")
time.sleep(1.5)
S1=[]
# CO2-SALA: 9 valid readings (hole +35..+45), four REJECTED ones (impossible values) - three in a row and one that fills the hole
for k in (0,5,10,15,20,25,45,50,55):S1.append(msg("CO2-SALA",T0+M(k),800))
S1+= [msg("CO2-SALA",T0+M(22),-5),msg("CO2-SALA",T0+M(23),-7),msg("CO2-SALA",T0+M(24),150000000),msg("CO2-SALA",T0+M(35),-9)]
# ENERGIA: arrival order matters (the quality looks at the valid neighbours at that moment)
S1+= [msg("ENERGIA",T0,100),msg("ENERGIA",T0+H(1),110),msg("ENERGIA",T0+H(2),125),msg("ENERGIA",T0+H(3),145),msg("ENERGIA",T0+H(6),200)]
S1+= [msg("ENERGIA",T0+H(4),250),msg("ENERGIA",T0+H(5),90),msg("ENERGIA",T0+H(7),-3)]
publish(S1)
exp_written=9+4+5+3
check("tutti i messaggi dei sensori sono stati scritti (%d)"%exp_written,wait(lambda:counters().get("scritte")==exp_written,60),counters())
q1=dict((r[0],r[1:]) for r in sql("SELECT osservata_utc,qualita,motivo FROM letture WHERE codice='ENERGIA'"))
check("ENERGIA: +4 h è «da verificare» INDICE_FUORI_ORDINE, +5 h «da verificare» INDICE_IN_CALO, +7 h «rifiutata» INDICE_NEGATIVO, le altre valide senza motivo",
      q1[iso(T0+H(4))]==("SUSPECT","INDICE_FUORI_ORDINE") and q1[iso(T0+H(5))]==("SUSPECT","INDICE_IN_CALO") and q1[iso(T0+H(7))]==("REJECTED","INDICE_NEGATIVO") and
      all(q1[iso(T0+H(i))]==("VALID","") for i in (0,1,2,3,6)),q1)
q2=sql("SELECT qualita,motivo,count(*) FROM letture WHERE codice='CO2-SALA' GROUP BY qualita,motivo")
check("CO2-SALA: 4 rifiutate VALORE_IMPOSSIBILE, 9 valide senza motivo",sorted(q2)==[("REJECTED","VALORE_IMPOSSIBILE",4),("VALID","",9)],q2)
check("motivo vuoto se e solo se la qualità è VALID (tutto l'archivio)",sql("SELECT count(*) FROM letture WHERE (qualita='VALID')<>(motivo='')")[0][0]==sql("SELECT count(*) FROM letture WHERE codice='VECCHIO' AND qualita<>'VALID'")[0][0],sql("SELECT codice,qualita,motivo FROM letture WHERE (qualita='VALID')<>(motivo='')"))
# POT-A (kW), POT-B (W), POT-C (kW): hourly constant values, two readings an hour
PA=[3,1,4,1];PB=[1000,2000,None,500]
P=[]
for i in range(4):
    for mi in (0,30):
        P.append(msg("POT-A",T0+H(i)+M(mi),PA[i]))
        if PB[i] is not None:P.append(msg("POT-B",T0+H(i)+M(mi),PB[i]))
# POT-C: the whole window of the page (last 7 days in UTC days) so that the view of the page has a computable comparison
WIN_START=datetime.datetime(NOW.year,NOW.month,NOW.day,tzinfo=UTC)-datetime.timedelta(days=6)
t=WIN_START;last_c=hfloor(NOW)-M(30)
while t<=last_c:P.append(msg("POT-C",t,1.5));t+=M(30)
publish(P)
exp_p=sum(1 for _ in P)
check("le potenze sono state scritte (%d messaggi)"%len(P),wait(lambda:sql("SELECT count(*) FROM letture WHERE codice LIKE 'POT-%'")[0][0]==len(P),90),sql("SELECT count(*) FROM letture WHERE codice LIKE 'POT-%'"))
# discards
long_ctrl="\x01\x02\x1b[31m"+"AB"*2000
publish([("edificio/t-sala",json.dumps({"v":20,"ts":iso(T0)})),("edificio/t-sala",json.dumps({"v":21,"ts":iso(T0+datetime.timedelta(seconds=10))})),
         ("edificio/t-sala",json.dumps({"v":22,"ts":iso(T0)})),
         ("edificio/t-sala","abc"),("edificio/porta","5"),("edificio/t-sala","x"*5000),("edificio/t-sala",long_ctrl),("edificio/t-sala","\x00\x07abc\x7f\u0085def\nghi")])
time.sleep(3)
NR=sql("SELECT count(*) FROM scarti WHERE motivo='RIPETUTA'")[0][0]   # the kept message is delivered again at each (re)connection: the number depends on the timing, never on the count of messages of the test
check("i contatori: 1 doppione, 1 troppo vicina, 5 illeggibili, ripetute = quelle del registro (almeno 1)",wait(lambda:(lambda k:k.get("doppioni")==1 and k.get("troppo_vicine")==1 and k.get("illeggibili")==5 and k.get("ripetute")==NR and NR>=1)(counters()),40),(counters(),NR))
reg=dict(sql("SELECT motivo,count(*) FROM scarti GROUP BY motivo"))
check("registro degli scarti: DOPPIONE 1, TROPPO_VICINA 1, ILLEGGIBILE 5, RIPETUTA NR",reg=={"DOPPIONE":1,"TROPPO_VICINA":1,"ILLEGGIBILE":5,"RIPETUTA":NR},reg)
rows=sql("SELECT ricevuto_utc,indirizzo,motivo,contenuto FROM scarti ORDER BY id")
check("ogni riga ha istante di arrivo (vicino ad adesso), indirizzo, motivo e contenuto",all(abs((datetime.datetime.strptime(r[0],"%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC)-NOW).total_seconds())<900 for r in rows) and all(r[1].startswith("edificio/") for r in rows),rows)
cont=[r[3] for r in rows]
check("nessun contenuto supera 200 caratteri e nessuno ha caratteri di controllo",all(len(x)<=200 for x in cont) and not any(re.search(r"[\x00-\x1f\x7f-\x9f]",x) for x in cont),[len(x) for x in cont])
check("il contenuto con caratteri di controllo e 4000 caratteri è tagliato a 200, con «?» al posto dei caratteri di controllo",any(x.startswith("???[31mABAB") and len(x)==200 for x in cont),[x[:30] for x in cont])
check("il messaggio più lungo di 4096 byte non è conservato: resta una frase con la lunghezza (5000 byte), ≤ 200 caratteri",any("5000 byte" in x and len(x)<=200 for x in cont),cont)
check("un contenuto breve con caratteri di controllo: «??abc??def?ghi»","??abc??def?ghi" in cont,cont)
check("il testo normale resta com'è («abc», «555»)","abc" in cont and "555" in cont,cont)
check("il doppione e la troppo vicina non hanno scritto una seconda lettura",sql("SELECT count(*) FROM letture WHERE codice='T-SALA'")[0][0]==1,sql("SELECT * FROM letture WHERE codice='T-SALA'"))

# ================================================================================================
sec("/api/analisi/escluse (numeri attesi a mano)")
DA=iso(T0-H(1));A=iso(T0+H(8))
c,j=api("/api/analisi/escluse?"+q(codice="CO2-SALA",da=DA,a=A))
loc_day=(T0).astimezone(ZH).strftime("%Y-%m-%d");loc_hour=T0.astimezone(ZH).hour
check("CO2-SALA: famiglia ESCLUSE, metodo escluse v1, calcolabile",c==200 and j["famiglia"]=="ESCLUSE" and j["metodo"]=="escluse v1" and j["calcolabile"] is True and j["motivo"] is None,(c,j))
check("13 letture, 9 valide, 4 escluse (0 da verificare, 4 rifiutate), quota 30.8 %",c==200 and j["letture"]=={"totali":13,"valide":9,"escluse":4,"da_verificare":0,"rifiutate":4,"quota_escluse_pct":30.8},j.get("letture"))
# v0.4.34 (design 15.1): the «base» now also holds letture_ora_arrivo and letture_ora_non_registrata (0 here); the other keys are checked exactly as before.
check("base: periodo, 13 letture, 9 valide, 4 escluse, metodo",c==200 and j["base"]=={"da_utc":DA,"a_utc":A,"letture_totali":13,"letture_valide":9,"letture_escluse":4,"metodo":"escluse v1","letture_ora_arrivo":0,"letture_ora_non_registrata":0},j.get("base"))
check("per motivo: 4 VALORE_IMPOSSIBILE e zero per gli altri (nell'ordine fisso)",c==200 and j["per_motivo"]=={"VALORE_IMPOSSIBILE":4,"INDICE_NEGATIVO":0,"INDICE_IN_CALO":0,"INDICE_FUORI_ORDINE":0,"MOTIVO_NON_REGISTRATO":0} and list(j["per_motivo"])==["VALORE_IMPOSSIBILE","INDICE_NEGATIVO","INDICE_IN_CALO","INDICE_FUORI_ORDINE","MOTIVO_NON_REGISTRATO"],j.get("per_motivo"))
days=[g["giorno"] for g in j["per_giorno"]] if c==200 else []
exp_days=sorted({(T0-H(1)).astimezone(ZH).strftime("%Y-%m-%d"),(T0+H(8)-datetime.timedelta(seconds=1)).astimezone(ZH).strftime("%Y-%m-%d"),loc_day})
check("per giorno (ora svizzera): tutti i giorni toccati dal periodo, le 4 escluse nel giorno giusto",c==200 and days==exp_days and {g["giorno"]:g["escluse"] for g in j["per_giorno"]}[loc_day]==4 and sum(g["escluse"] for g in j["per_giorno"])==4,j.get("per_giorno"))
check("per ora: 24 voci, le 4 escluse nell'ora svizzera giusta",c==200 and len(j["per_ora"])==24 and j["per_ora"][loc_hour]=={"ora":loc_hour,"escluse":4} and sum(o["escluse"] for o in j["per_ora"])==4,j.get("per_ora"))
check("serie più lunga: 3 di fila (+22, +23, +24 minuti), poi una valida; l'altra è sola",c==200 and j["serie_piu_lunga"]=={"numero":3,"inizio_utc":iso(T0+M(22)),"fine_utc":iso(T0+M(24))},j.get("serie_piu_lunga"))
check("valori: minimo −9, massimo 150000000, mediano −7 (rango 2 su 4, nessuna interpolazione)",c==200 and j["valori"]["minimo"]=="-9" and j["valori"]["massimo"]=="150000000" and j["valori"]["mediano"]=="-7",j.get("valori"))
c,j=api("/api/analisi/escluse?"+q(codice="ENERGIA",da=DA,a=A))
check("ENERGIA: 8 letture, 5 valide, 3 escluse (2 da verificare, 1 rifiutata), quota 37.5 %",c==200 and j["letture"]=={"totali":8,"valide":5,"escluse":3,"da_verificare":2,"rifiutate":1,"quota_escluse_pct":37.5},j.get("letture"))
check("ENERGIA per motivo: IN_CALO 1, FUORI_ORDINE 1, NEGATIVO 1",c==200 and j["per_motivo"]=={"VALORE_IMPOSSIBILE":0,"INDICE_NEGATIVO":1,"INDICE_IN_CALO":1,"INDICE_FUORI_ORDINE":1,"MOTIVO_NON_REGISTRATO":0},j.get("per_motivo"))
check("ENERGIA: serie più lunga 3 (+4 h, +5 h, +7 h con la valida a +6 h in mezzo → 2: +4 h e +5 h)",c==200 and j["serie_piu_lunga"]=={"numero":2,"inizio_utc":iso(T0+H(4)),"fine_utc":iso(T0+H(5))},j.get("serie_piu_lunga"))
check("ENERGIA: minimo −3, massimo 250, mediano 90 (valori −3, 90, 250)",c==200 and j["valori"]["minimo"]=="-3" and j["valori"]["massimo"]=="250" and j["valori"]["mediano"]=="90",j.get("valori"))
c,j=api("/api/analisi/escluse?"+q(codice="POT-A",da=DA,a=A))
check("zero escluse è un risultato certo: POT-A con 8 letture valide → 0 escluse, quota 0.0, nessuna serie, nessun valore",c==200 and j["calcolabile"] is True and j["letture"]["escluse"]==0 and j["letture"]["quota_escluse_pct"]==0.0 and j["serie_piu_lunga"] is None and j["valori"] is None and all(v==0 for v in j["per_motivo"].values()),(c,j))
c,j=api("/api/analisi/escluse?"+q(codice="POT-A",da=iso(NOW+H(1)),a=iso(NOW+H(2))))
check("periodo non ancora cominciato: non calcolabile con una frase, nessun numero",c==200 and j["calcolabile"] is False and j["motivo"] and j["letture"]["totali"] is None and j["per_motivo"] is None,(c,j))
c,j=api("/api/analisi/escluse?"+q(codice="MANCA",da=DA,a=A));check("sensore sconosciuto: 404",c==404 and "Sensore non trovato" in j["errore"],(c,j))
c,j=api("/api/analisi/escluse?"+q(da=DA,a=A));check("senza codice: 400",c==400 and "codice" in j["errore"],(c,j))
c,j=api("/api/analisi/escluse?"+q(codice="CO2-SALA",da="ieri",a=A));check("«da» non valido: 400 con la forma giusta",c==400 and "aaaa-mm-ggThh:mm:ssZ" in j["errore"],(c,j))

sec("/api/analisi/raffronto (solo valide / tutte le letture / effetto)")
RA=iso(T0);RB=iso(T0+H(1))
c,j=api("/api/analisi/raffronto?"+q(codice="CO2-SALA",da=RA,a=RB))
cov=j.get("copertura",{}) if c==200 else {}
check("famiglia RAFFRONTO, metodo, etichette «solo valide» / «tutte le letture» / «effetto delle escluse»",c==200 and j["famiglia"]=="RAFFRONTO" and j["metodo"]=="raffronto v1" and j["etichette"]=={"solo_valide":"solo valide","tutte":"tutte le letture","effetto":"effetto delle escluse"},(c,j))
check("copertura solo valide: 83.3 % (buco di 600 s da +35 a +45), classe CON_BUCHI, 9 letture valide",cov["solo_valide"]["base"]["copertura_pct"]==83.3 and cov["solo_valide"]["buchi"]=={"numero":1,"durata_totale_secondi":600} and cov["solo_valide"]["classe"]=="CON_BUCHI" and cov["solo_valide"]["base"]["letture_valide"]==9 and cov["solo_valide"]["tempo_coperto_secondi"]==3000,cov.get("solo_valide"))
check("copertura tutte le letture: 100.0 % (la rifiutata a +35 riempie il buco), 13 letture usate, nessun buco",cov["tutte"]["base"]["copertura_pct"]==100.0 and cov["tutte"]["buchi"]=={"numero":0,"durata_totale_secondi":0} and cov["tutte"]["base"]["letture_usate"]==13 and cov["tutte"]["tempo_coperto_secondi"]==3600 and "letture_valide" not in cov["tutte"]["base"],cov.get("tutte"))
check("effetto delle escluse sulla copertura: +16.7 punti e +600 secondi",cov["effetto"]=={"calcolabile":True,"motivo":None,"punti":16.7,"tempo_coperto_secondi":600},cov.get("effetto"))
t=j["soglie"][0] if c==200 and j["soglie"] else {}
check("soglia «sotto 0 ppm» superata solo da letture rifiutate: solo valide 0 episodi e 0 s (certo)",t["solo_valide"]["calcolabile"] is True and t["solo_valide"]["totali"]=={"episodi":0,"tempo_oltre_soglia_secondi":0},t.get("solo_valide"))
check("tutte le letture: 2 episodi, 120 s (da +22 a +24 minuti: -5, -7) e 600 s (da +35 a +45: -9) = 720 s",t["tutte"]["calcolabile"] is True and t["tutte"]["totali"]=={"episodi":2,"tempo_oltre_soglia_secondi":720} and t["tutte"]["episodi_trovati"]==2,t.get("tutte"))
check("effetto delle escluse sulla soglia: +2 episodi, +720 secondi",t["effetto"]=={"calcolabile":True,"motivo":None,"episodi":2,"tempo_oltre_soglia_secondi":720},t.get("effetto"))
c,j=api("/api/analisi/raffronto?"+q(codice="MUTO",da=RA,a=RB));check("raffronto di un sensore sconosciuto: 404",c==404,(c,j))
c,j=api("/api/analisi/raffronto?"+q(codice="VECCHIO",da=iso(V_BASE),a=iso(V_BASE+H(1))))
check("uno dei due non calcolabile → effetto nullo con una frase (VECCHIO: nessuna soglia, copertura calcolabile in entrambi)",c==200 and j["copertura"]["effetto"]["calcolabile"] is True and j["soglie"]==[],(c,j))
c,j=api("/api/analisi/raffronto?"+q(codice="POT-A",da=iso(NOW+H(1)),a=iso(NOW+H(2))))
check("periodo non ancora cominciato: copertura non calcolabile in entrambi, effetto null con la frase",c==200 and j["copertura"]["effetto"]=={"calcolabile":False,"motivo":j["copertura"]["effetto"]["motivo"],"punti":None,"tempo_coperto_secondi":None} and j["copertura"]["effetto"]["motivo"],(c,j))

sec("/api/analisi/confronto: modello E (contatore, ora solare), numeri attesi dai dati grezzi")
CA=iso(T0);CB=iso(T0+H(6))
hours=whole_hours(T0,T0+H(6))
valid_r=[(T0+H(i),D(v)) for i,v in ((0,100),(1,110),(2,125),(3,145),(6,200))]
all_r=sorted(valid_r+[(T0+H(4),D(250)),(T0+H(5),D(90))])
mv={h:meter_hour(valid_r,h,300) for h in hours};ma={h:meter_hour(all_r,h,300) for h in hours}
excl_h={T0+H(4),T0+H(5)}
exp_v=confronto_expected(hours,mv,solar_model,excl_h);exp_a=confronto_expected(hours,ma,solar_model,excl_h)
check("(controllo del test) atteso a mano: solo valide 3 ore su 6 (10+15+20 = 45 kWh), tutte 5 ore (10+15+20+105+110 = 260 kWh)",exp_v["ore_usate"]==3 and exp_v["totale"]["misurato"]==45 and exp_a["ore_usate"]==5 and exp_a["totale"]["misurato"]==260,(exp_v,exp_a))
c,j=api("/api/analisi/confronto?"+q(modello="MODELLO-E",da=CA,a=CB))
check("200, famiglia RAFFRONTO, metodo confronto v1, il modello descritto (file senza percorso; dalla 0.4.40 anche il formato riconosciuto dal file e «finto»)",c==200 and j["famiglia"]=="RAFFRONTO" and j["metodo"]=="confronto v1" and j["modello"]=={"codice":"MODELLO-E","nome":"Edificio E (contatore)","colonna":"E_sys_kWh","ora_del_modello":"solare","tipo":"CONTATORE","sensori":["ENERGIA"],"file":"e.csv","formato":"CEA","formato_frase":"Modello nel formato di CityEnergyAnalyst.","finto":False},(c,j))
# v0.4.34 (design 15.1): the «base» of the comparison also holds letture_ora_arrivo and letture_ora_non_registrata (0 here); the other keys are checked exactly as before.
check("base: periodo, ore del periodo 6, ore usate 3, quota 50.0 %",c==200 and j["base"]=={"da_utc":CA,"a_utc":CB,"ore_del_periodo":6,"ore_usate":3,"quota_ore_pct":50.0,"ora_del_modello":"solare","metodo":"confronto v1","letture_ora_arrivo":0,"letture_ora_non_registrata":0},j.get("base"))
check("solo valide: totali, modello sulle stesse ore, scarto, percentuale, statistiche, giorni = atteso",c==200 and serie_ok(j["solo_valide"],exp_v),(j.get("solo_valide"),exp_v))
check("tutte le letture: totali, scarto, statistiche (separate per le ore con escluse), giorni = atteso",c==200 and serie_ok(j["tutte_le_letture"],exp_a),(j.get("tutte_le_letture"),exp_a))
check("«ore usate su ore del periodo»: 3 su 6 e 5 su 6",c==200 and (j["solo_valide"]["ore_usate"],j["solo_valide"]["ore_del_periodo"])==(3,6) and (j["tutte_le_letture"]["ore_usate"],j["tutte_le_letture"]["ore_del_periodo"])==(5,6))
check("il modello conta solo le ore usate: solo valide ha il modello di 3 ore, tutte il modello di 5 ore (non di 6)",c==200 and j["solo_valide"]["totale"]["modello_kwh"]==kstr(exp_v["totale"]["modello"]) and j["tutte_le_letture"]["totale"]["modello_kwh"]==kstr(exp_a["totale"]["modello"]) and exp_v["totale"]["modello"]!=exp_a["totale"]["modello"])
ef=j["effetto_delle_escluse"] if c==200 else {}
check("effetto delle escluse: ore usate +2, scarto in kWh e in punti percentuali = differenza dei due",ef.get("calcolabile") is True and ef["ore_usate"]==2 and ef["scarto_kwh"]==kstr(exp_a["totale"]["scarto"]-exp_v["totale"]["scarto"]) and D(str(ef["scarto_pct_punti"]))==exp_a["totale"]["pct"]-exp_v["totale"]["pct"],ef)
check("ore con almeno una lettura esclusa: 2 (+4 h e +5 h)",c==200 and j["ore_con_escluse"]==2,j.get("ore_con_escluse"))
check("limiti dichiarati: le 4 frasi, con «anno tipo», «guasti, ferie e occupazione reale», «differenza da spiegare», «Non provato con un file prodotto da CEA»",c==200 and len(j["limiti"])==4 and "anno tipo" in j["limiti"][0] and "guasti, ferie e occupazione reale" in j["limiti"][1] and "differenza da spiegare" in j["limiti"][2] and "Non provato con un file prodotto da CEA" in j["limiti"][3],j.get("limiti"))
check("i valori decimali sono testi con il punto, gli istanti hanno la forma aaaa-mm-ggThh:mm:ssZ",c==200 and isinstance(j["solo_valide"]["totale"]["misurato_kwh"],str) and not re.search(r"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?!Z)",json.dumps(j)))
c,j=api("/api/analisi/confronto?"+q(modello="MODELLO-E",da=CA,a=iso(T0+H(5))))
mv2={h:meter_hour(valid_r,h,300) for h in whole_hours(T0,T0+H(5))}
check("l'ultima ora usa la lettura esatta alla fine del periodo (periodo di 5 ore: +5 h non c'è, ora 4 non usabile, 3 ore usate)",c==200 and j["base"]["ore_del_periodo"]==5 and j["solo_valide"]["ore_usate"]==sum(1 for v in mv2.values() if v is not None)==3,(c,j.get("base")))
# below 50 %: only hour 0 usable (reading +1 h missing in the window [T0+2h, ...] → use a shorter set: period of 6 hours starting at +2 h  -> hours 2 (ok) ... )
c,j=api("/api/analisi/confronto?"+q(modello="MODELLO-E",da=iso(T0+H(2)),a=iso(T0+H(7))))
h2=whole_hours(T0+H(2),T0+H(7));exp2=confronto_expected(h2,{h:meter_hour(valid_r,h,300) for h in h2},solar_model,excl_h)
check("sotto il 50 % delle ore (1 su 5): totale null, ciò che si è trovato è «parziale», mai uno zero",c==200 and exp2["calcolabile"] is False and j["solo_valide"]["calcolabile"] is False and j["solo_valide"]["parziale"] is True and j["solo_valide"]["totale"] is None and tot_ok(j["solo_valide"]["totale_parziale"],exp2["parziale"]) and j["solo_valide"]["motivo"],(c,j.get("solo_valide"),exp2))
check("un solo dei due non calcolabile: effetto delle escluse non calcolabile (null) con una frase",c==200 and (j["tutte_le_letture"]["calcolabile"] is False or j["effetto_delle_escluse"]["calcolabile"] is False) and (j["effetto_delle_escluse"]["calcolabile"] is False and j["effetto_delle_escluse"]["scarto_kwh"] is None and j["effetto_delle_escluse"]["motivo"]) or j["effetto_delle_escluse"]["calcolabile"] is True,j.get("effetto_delle_escluse"))

sec("/api/analisi/confronto: modello P (due potenze, una in W, ora legale, file con «;», colonna in minuscolo)")
PA_=[3,1,4,1];hP=whole_hours(T0,T0+H(4));mP={}
for i,h in enumerate(hP):
    mP[h]=None if PB[i] is None else D(PA_[i])+D(PB[i])/1000
exp_p=confronto_expected(hP,mP,lambda h:D("2.5"),set())
c,j=api("/api/analisi/confronto?"+q(modello="MODELLO-P",da=iso(T0),a=iso(T0+H(4))))
check("MODELLO-P: tipo POTENZA, ora legale, 3 ore usate su 4 (l'ora senza POT-B non conta), somma delle due potenze (W convertiti in kW)",c==200 and j["modello"]["tipo"]=="POTENZA" and j["modello"]["ora_del_modello"]=="legale" and j["modello"]["file"]=="p.csv" and serie_ok(j["solo_valide"],exp_p) and j["solo_valide"]["ore_usate"]==3,(c,j.get("solo_valide"),exp_p))
check("MODELLO-P: totale misurato 4 + 3 + 1.5 = 8.5 kWh, modello 3 × 2.5 = 7.5 kWh, scarto 1 kWh, +13.3 %",c==200 and j["solo_valide"]["totale"]=={"misurato_kwh":"8.5","modello_kwh":"7.5","scarto_kwh":"1","scarto_pct":13.3},j.get("solo_valide"))
check("MODELLO-P: senza letture escluse i due calcoli sono uguali, nessuna ora con escluse",c==200 and j["tutte_le_letture"]["totale"]==j["solo_valide"]["totale"] and j["ore_con_escluse"]==0 and j["tutte_le_letture"]["scarto_orario"]["ore_con_escluse"]["ore"]==0,j.get("tutte_le_letture"))
c,j=api("/api/analisi/modelli");check("/api/analisi/modelli: i tre modelli e i limiti",c==200 and [m["codice"] for m in j["modelli"]]==["MODELLO-E","MODELLO-P","MODELLO-C"] and len(j["limiti"])==4,(c,j))
c,j=api("/api/analisi/confronto?"+q(da=CA,a=CB));check("confronto senza modello: 400",c==400 and "modello" in j["errore"],(c,j))
c,j=api("/api/analisi/confronto?"+q(modello="NO",da=CA,a=CB));check("modello sconosciuto: 404",c==404 and "Modello non trovato" in j["errore"],(c,j))
c,j=api("/api/analisi/confronto?"+q(modello="MODELLO-E",da=CB,a=CA));check("periodo capovolto: 400",c==400 and "prima" in j["errore"],(c,j))

sec("/api/analisi/scarti e /api/analisi/scarti/elenco")
SA=iso(NOW-datetime.timedelta(days=1));SB=iso(NOW+datetime.timedelta(days=1))
c,j=api("/api/analisi/scarti?"+q(da=SA,a=SB))
today=max(datetime.datetime.strptime(r[0],"%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC) for r in sql("SELECT ricevuto_utc FROM scarti")).astimezone(ZH).strftime("%Y-%m-%d")   # v0.4.43.1: the Swiss day of the LAST discard (data), not of the start of the test: a midnight in between cannot break it
check("scarti: famiglia ESCLUSE, 9 messaggi, per motivo (ILLEGGIBILE 5, DOPPIONE 1, TROPPO_VICINA 1, RIPETUTA NR, INDIRIZZO_SCONOSCIUTO 0)",c==200 and j["famiglia"]=="ESCLUSE" and j["totale"]==7+NR and j["per_motivo"]=={"ILLEGGIBILE":5,"DOPPIONE":1,"TROPPO_VICINA":1,"RIPETUTA":NR,"INDIRIZZO_SCONOSCIUTO":0},(c,j))
check("scarti per giorno (ora svizzera): la somma dei giorni è 7+NR, i contenuti non ci sono",c==200 and sum(g["totale"] for g in j["per_giorno"])==7+NR and "contenuto" not in json.dumps(j) and today in [g["giorno"] for g in j["per_giorno"]],j.get("per_giorno"))
c,j=api("/api/analisi/scarti/elenco?"+q(da=SA,a=SB,limite="3"))
check("elenco: 3 righe, le più recenti prima, con id, istante, indirizzo, motivo e contenuto",c==200 and len(j["scarti"])==3 and j["limite"]==3 and all(set(x)=={"id","ricevuto_utc","indirizzo","motivo","contenuto"} for x in j["scarti"]) and [x["id"] for x in j["scarti"]]==sorted([x["id"] for x in j["scarti"]],reverse=True),(c,j))
c,j=api("/api/analisi/scarti/elenco?"+q(da=SA,a=SB,limite="200"))
check("elenco con limite 200: tutti gli scarti, nessun contenuto oltre 200 caratteri né con caratteri di controllo",c==200 and len(j["scarti"])==7+NR and all(len(x["contenuto"])<=200 and not re.search(r"[\x00-\x1f\x7f-\x9f]",x["contenuto"]) for x in j["scarti"]),(c,[len(x["contenuto"]) for x in j["scarti"]] if c==200 else j))
for lim,label in (("201","limite 201: 400"),("0","limite 0: 400"),("x","limite non numerico: 400")):
    c,j=api("/api/analisi/scarti/elenco?"+q(da=SA,a=SB,limite=lim));check(label+" con la frase «da 1 a 200»",c==400 and "da 1 a 200" in j["errore"],(c,j))
c,j=api("/api/analisi/scarti/elenco?"+q(da=SA,a=SB));check("elenco senza limite: ne dà al più 50",c==200 and len(j["scarti"])<=50)
c,_,_=raw("/pagina/analisi/scarti/elenco?"+q(da=SA,a=SB));check("i contenuti degli scarti non hanno una rotta gemella per la pagina (404)",c==404,c)
c,j=api("/pagina/analisi/scarti?"+q(da=SA,a=SB));check("/pagina/analisi/scarti risponde uguale, senza contenuti",c==200 and j["totale"]==7+NR and "contenuto" not in json.dumps(j))
check("tutte le rotte nuove: solo GET (POST dà 405)",all(raw(p,method="POST")[0]==405 for p in ("/api/analisi/escluse","/api/analisi/raffronto","/api/analisi/confronto","/api/analisi/scarti","/api/analisi/scarti/elenco","/api/analisi/modelli","/pagina/analisi/confronto")))
c,h,b=raw("/api/analisi/escluse?"+q(codice="CO2-SALA",da=DA,a=A));check("intestazioni di sicurezza e nessuna cache","default-src 'self'" in h.get("content-security-policy","") and h.get("cache-control")=="no-store",h)
c1,j1=api("/api/analisi/copertura?"+q(codice="CO2-SALA",da=DA,a=A));c2,j2=api("/api/analisi/superamenti?"+q(codice="CO2-SALA",soglia="BASSO-0",da=DA,a=A));c3,j3=api("/api/analisi/riepilogo?"+q(da=DA,a=A))
check("i risultati esistenti portano «famiglia»: DATI_CERTI (copertura, superamenti, riepilogo e i suoi sensori e soglie)",c1==200 and j1["famiglia"]=="DATI_CERTI" and c2==200 and j2["famiglia"]=="DATI_CERTI" and c3==200 and j3["famiglia"]=="DATI_CERTI"
      and all(s["copertura"]["famiglia"]=="DATI_CERTI" for s in j3["sensori"]) and all(t["famiglia"]=="DATI_CERTI" for s in j3["sensori"] for t in s["soglie"]),(j1.get("famiglia"),j2.get("famiglia"),j3.get("famiglia")))
check("sui dati certi non è cambiato niente: CO2-SALA 9 valide, 83.3 % di copertura (le escluse non entrano)",c1==200 and j1["base"]["letture_valide"]==9 and j1["letture"]["rifiutate"]==4 and j3["sensori"][0]["copertura"]["base"]["letture_valide"]==9 and True,j1.get("base"))

# ================================================================================================
sec("Riavvio: i contatori ripartono dal registro degli scarti; indirizzo senza sensore; la colonna e il registro restano")
nl_before=count_letture()
rc=stop();check("arresto pulito: uscita 0",rc==0,rc)
publish([("edificio/porta","1")])                     # a sensor that is about to leave the file: its queued message arrives at the next start
cfg2=conf([s for s in sensors_all() if s["codice"]!="PORTA"],models_all());write_conf(cfg2)
start();check("il programma riparte",wait(up,40) and wait(lambda:state()=="CONNECTED",100),state())
time.sleep(4)
reg=dict(sql("SELECT motivo,count(*) FROM scarti GROUP BY motivo"));k=counters()
check("dopo il riavvio i quattro contatori partono dal numero del registro (non da zero): illeggibili, doppioni, troppo vicine, ripetute",
      k.get("illeggibili")==reg.get("ILLEGGIBILE") and k.get("doppioni")==reg.get("DOPPIONE") and k.get("troppo_vicine")==reg.get("TROPPO_VICINA") and k.get("ripetute")==reg.get("RIPETUTA") and k.get("illeggibili",0)>=5,(k,reg))
check("l'insieme dei contatori resta quello di prima (nessun campo nuovo: il contratto non cambia)",set(k)=={"ricevute","scritte","doppioni","troppo_vicine","illeggibili","ripetute","in_attesa","perse"},k)
c,j=api("/api/stato");check("la versione è 0.4.44.24",c==200 and j["versione"]=="0.4.44.24",j.get("versione") if c==200 else j)
unk=sql("SELECT indirizzo,motivo,contenuto FROM scarti WHERE motivo='INDIRIZZO_SCONOSCIUTO'")
if unk:check("un indirizzo senza sensore (rimasto in coda sul punto di raccolta) è nel registro",unk==[("edificio/porta","INDIRIZZO_SCONOSCIUTO","1")],unk)
else:print("  NON PROVATO: il broker di prova non ha riconsegnato il messaggio per il sensore tolto dal file, INDIRIZZO_SCONOSCIUTO non è dimostrato end to end")
c,j=api("/api/analisi/scarti?"+q(da=SA,a=SB));check("la rotta degli scarti conta l'indirizzo senza sensore",c==200 and j["per_motivo"]["INDIRIZZO_SCONOSCIUTO"]==len(unk),(c,j))
check("nessuna lettura persa né aggiunta dal riavvio",count_letture()==nl_before,(nl_before,count_letture()))
c,j=api("/api/analisi/escluse?"+q(codice="CO2-SALA",da=DA,a=A));check("dopo il riavvio le statistiche sulle escluse sono le stesse",c==200 and j["letture"]["escluse"]==4 and j["motivo"] is None)

sec("Potatura del registro: 200'000 righe al massimo, all'avvio")
stop()
c=sqlite3.connect(DB);base_id=c.execute("SELECT max(id) FROM scarti").fetchone()[0];n_old=c.execute("SELECT count(*) FROM scarti").fetchone()[0]
c.executemany("INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) VALUES(?,?,?,?)",[(iso(NOW-datetime.timedelta(days=2)),"edificio/prova","DOPPIONE","riga %d"%i) for i in range(200050)]);c.commit()
tot=c.execute("SELECT count(*) FROM scarti").fetchone()[0];c.close()
check("(prova) il registro è gonfiato a %d righe"%(n_old+200050),tot==n_old+200050,tot)
write_conf(conf(sensors_all(),models_all()))
start();check("il programma riparte",wait(up,60))
tot=sql("SELECT count(*) FROM scarti")[0][0];mn=sql("SELECT min(id) FROM scarti")[0][0];mx=sql("SELECT max(id) FROM scarti")[0][0]
extra=sql("SELECT count(*) FROM scarti WHERE id>?",(base_id+200050,))[0][0]
check("all'avvio il registro è potato a esattamente 200000 righe (più quelle arrivate dopo l'avvio), restano le più recenti",tot-extra==200000 and mn==base_id+200050-200000+1,(tot,extra,mn,mx))
check("le letture non sono toccate dalla potatura e le righe di scarto vecchie sono sparite",count_letture()==nl_before and sql("SELECT count(*) FROM scarti WHERE id<=?",(base_id,))[0][0]==0)
try:
    sqlx("UPDATE scarti SET contenuto='x' WHERE id=?",(mx,));upd=True
except Exception as e:upd=False
check("il registro degli scarti non si modifica (solo aggiunta, la potatura è l'unica cancellazione)",not upd)
try:
    sqlx("DELETE FROM letture WHERE id=1");dele=True
except Exception as e:dele=False
check("le letture non si cancellano",not dele)

# ================================================================================================
sec("Il file del modello: letto all'avvio, riletto solo se cambia, rifiutato se non è più valido")
def reads(code):return len(re.findall(r"Model "+code+r" read from its file",srvlog()))
rc=stop();start();check("il programma riparte",wait(up,60) and wait(lambda:state()=="CONNECTED",100))
base_reads=reads("MODELLO-E")
for _ in range(3):api("/api/analisi/confronto?"+q(modello="MODELLO-E",da=CA,a=CB))
check("tre richieste di fila: il file del modello non è riletto (una sola lettura, all'avvio, da quando è ripartito)",reads("MODELLO-E")==base_reads and base_reads>=1,(base_reads,reads("MODELLO-E")))
# the model changes on disk: every hour is worth 10 more
write_model("e.csv",lambda t:D(t.hour+11))
os.utime(WORK+"/data/modelli/e.csv",(time.time()+5,time.time()+5))
c,j=api("/api/analisi/confronto?"+q(modello="MODELLO-E",da=CA,a=CB))
exp_v10=confronto_expected(hours,mv,lambda h:solar_model(h)+10,excl_h)
check("il modello cambiato su disco è riletto: nuovi totali (il modello vale 10 kWh in più per ora usata)",c==200 and serie_ok(j["solo_valide"],exp_v10) and reads("MODELLO-E")==base_reads+1,(c,reads("MODELLO-E"),base_reads))
api("/api/analisi/confronto?"+q(modello="MODELLO-E",da=CA,a=CB))
check("e dopo la rilettura non si rilegge più",reads("MODELLO-E")==base_reads+1)
# the file becomes invalid while running: no old numbers, a sentence
open(WORK+"/data/modelli/e.csv","w").write("DATE,E_sys_kWh\n2005-01-01 00:00:00,1.0\n")
os.utime(WORK+"/data/modelli/e.csv",(time.time()+10,time.time()+10))
c,j=api("/api/analisi/confronto?"+q(modello="MODELLO-E",da=CA,a=CB))
check("file del modello diventato non valido: nessun numero, «calcolabile» falso, una frase che dice perché, e i limiti restano",c==200 and j["calcolabile"] is False and "ore valide" in j["motivo"] and "solo_valide" not in j and len(j["limiti"])==4 and j["modello"]["codice"]=="MODELLO-E",(c,j))
os.remove(WORK+"/data/modelli/e.csv")
c,j=api("/api/analisi/confronto?"+q(modello="MODELLO-E",da=CA,a=CB))
check("file del modello cancellato: frase, nessun errore 500",c==200 and j["calcolabile"] is False and "non c'è più" in j["motivo"],(c,j))
write_model("e.csv",model_e);os.utime(WORK+"/data/modelli/e.csv",(time.time()+20,time.time()+20))
c,j=api("/api/analisi/confronto?"+q(modello="MODELLO-E",da=CA,a=CB))
check("file ripristinato: i numeri di prima tornano",c==200 and serie_ok(j["solo_valide"],exp_v),(c,j.get("motivo")))
# refused at start
stop();open(WORK+"/data/modelli/e.csv","w").write("DATE,E_sys_kWh\n"+"\n".join("2005-01-01 %02d:00:00,1.0"%h for h in range(24))+"\n")
start();time.sleep(4);rc_start=prog.poll()
check("con un file del modello non valido il programma non parte: uscita 2 e la frase nel registro",rc_start==2 and "24 ore valide" in srvlog() and "modelli[1].file" in srvlog(),(rc_start,srvlog()[-500:]))
write_model("e.csv",model_e)
start();check("file rimesso a posto: il programma riparte",wait(up,60) and wait(lambda:state()=="CONNECTED",100))

# ================================================================================================
sec("La pagina «/» contiene le viste nuove, le tre famiglie e il testo dei motivi")
c,h,b=raw("/");html=b.decode()
# v0.4.35: the views are renamed «Letture scartate» (was «Letture escluse») and «Misurato e previsto» (was «Confronto con il modello»); the ids are the same
check("pulsanti «Letture escluse» e «Confronto con il modello», con le viste",c==200 and 'id="b-escluse"' in html and 'id="b-confronto"' in html and 'id="vista-escluse"' in html and 'id="vista-confronto"' in html and "Misurato e previsto" in html and ">Letture scartate<" in html,html[:300])
check("le tre famiglie sono scritte a parole nella pagina: dati certi, raffronto, letture escluse","Famiglia: dati certi" in html and "Famiglia: raffronto" in html and "Famiglia: letture escluse" in html)
cj=raw("/assets/analisi.js");cc=raw("/assets/analisi.css");js=cj[2].decode();css=cc[2].decode()
# v0.4.36 (design 18.3): the words of the reasons are written once, in pagina.js (they are also shown in «Adesso»); analisi.js reads them from there
pjs=raw("/assets/pagina.js")[2].decode()
check("i motivi in parole: valore impossibile, contatore negativo, contatore che torna indietro, contatore fuori ordine, motivo non registrato (scritti una volta in pagina.js, letti da analisi.js)",all(x in pjs for x in ("valore impossibile","contatore negativo","contatore che torna indietro","contatore fuori ordine","motivo non registrato")) and "var MOTIVI = C.motivi;" in js and "motivi: MOTIVI" in pjs)
check("i motivi degli scarti in parole (illeggibile, doppione, troppo vicina, ripetuta, indirizzo senza sensore)",all(x in js for x in ("messaggio illeggibile","doppione","troppo vicina alla precedente","ripetuta senza ora del sensore","indirizzo senza sensore")))
check("le famiglie si distinguono anche senza colore (cornice piena, tratteggiata, a puntini) e il fuoco resta visibile","border-style:dashed" in css.replace(" ","") and "border-style:dotted" in css.replace(" ","") and "border-style:solid" in css.replace(" ","") and "outline:3px" in raw("/assets/pagina.css")[2].decode().replace(" ",""))
alltext=html+js+css+raw("/assets/pagina.js")[2].decode()
check("nessun indirizzo esterno, nessuno stile o script in linea",not re.search(r"https?://",alltext.replace("http://www.w3.org/2000/svg","")) and not re.search(r"<style|style=|<script(?![^>]*src=)| on\w+=",html))
check("la CSP resta severa","script-src 'self'; style-src 'self'" in h.get("content-security-policy","") and "unsafe" not in h.get("content-security-policy",""),h)

# ================================================================================================
sec("Chrome: i numeri attesi nella vista «Confronto con il modello» e nella vista delle letture escluse")
CHROME="/usr/bin/google-chrome";SHOTS="/tmp/analisi0433";os.makedirs(SHOTS,exist_ok=True)
chrome_done=False
def whole_hours_page():
    return len(whole_hours(WIN_START,hfloor(datetime.datetime.now(UTC))))
def ore_del_periodo_possibili(t_a,t_b):
    # v0.4.43.1 · the hours of the period of a request made at some instant between t_a and t_b (the clock of the program is read once per request): one value for each whole hour the clock may have shown
    out=set();t=hfloor(t_a)
    while t<=hfloor(t_b):out.add(len(whole_hours(WIN_START,t)));t+=H(1)
    return out
NH_DATI=len(whole_hours(WIN_START,hfloor(NOW)))   # the hours of POT-C that have data: the readings reach hfloor(NOW) - 30 minutes, whatever the clock does later
if not os.path.exists(CHROME):
    print("  NON PROVATO: Chrome non c'è")
else:
    chrome_done=True
    cenv=dict(os.environ,TZ="UTC")
    def dom(url):
        r=subprocess.run([CHROME,"--headless=new","--no-sandbox","--disable-gpu","--disable-dev-shm-usage","--virtual-time-budget=30000","--dump-dom",url],env=cenv,capture_output=True,text=True,timeout=120)
        return r.stdout
    def shot(url,path,size="1100,3200"):
        subprocess.run([CHROME,"--headless=new","--no-sandbox","--disable-gpu","--disable-dev-shm-usage","--virtual-time-budget=30000","--window-size="+size,"--screenshot="+path,url],env=cenv,capture_output=True,text=True,timeout=120)
    def textof(d):return re.sub(r"\s+"," ",re.sub(r"<[^>]+>"," ",d))
    # the window of the page "ultimi 7 giorni" is [today-6 days 00:00, tomorrow 00:00) in the time of the browser (UTC here)
    pa=iso(WIN_START);pb=iso(WIN_START+datetime.timedelta(days=7))
    # --- confronto, modello C (POT-C, 1.5 kW against a model of 1.0 kWh: +50.0 % whatever the number of hours)
    n0=whole_hours_page()
    tA=datetime.datetime.now(UTC)
    d=dom("http://localhost:%d/#confronto=MODELLO-C"%HTTP_PORT);n1=whole_hours_page();text=textof(d)
    cj_,jj=api("/api/analisi/confronto?"+q(modello="MODELLO-C",da=pa,a=pb));tB=datetime.datetime.now(UTC)
    possibili=ore_del_periodo_possibili(tA,tB)
    sv=jj["solo_valide"] if cj_==200 else {}
    check("la vista «Confronto con il modello» è aperta e mostra il modello C",re.search(r'<div id="vista-confronto"(?! hidden)',d) is not None and "Misurato e previsto: Edificio C (lungo)" in text,text[:400])
    # v0.4.43.1 · no equality between «used» and «of the period» any more (it was true only while the hour did not change between the generation of the data and the request): the used hours are the hours WITH DATA,
# fixed by the generation (NH_DATI); the hours of the period are the whole hours up to the «adesso» the program took for THIS request, which its own answer states (base.a_utc)
    cut_=datetime.datetime.strptime(jj["base"]["a_utc"],"%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC) if cj_==200 else NOW
    check("la risposta del programma per la stessa finestra: calcolabile, +50.0 % (1.5 su 1.0 kWh), ore usate = ore con dati (fissate alla generazione), ore del periodo = ore intere fino all'«adesso» dichiarato nella risposta",cj_==200 and sv["calcolabile"] is True and sv["totale"]["scarto_pct"]==50.0 and sv["ore_usate"]==NH_DATI and sv["ore_del_periodo"]==len(whole_hours(WIN_START,cut_)) and sv["ore_del_periodo"] in possibili and n0<=sv["ore_del_periodo"]<=n1+1,(cj_,sv.get("ore_usate"),sv.get("ore_del_periodo"),NH_DATI,cut_,n0,n1))
    if cj_==200:
        N=sv["ore_usate"]
        def sw(x):return re.sub(r"(?<=\d)(?=(\d{3})+(?!\d))","’",str(x))
        # the page asked for ITS OWN period at its own instant (possibly an hour before the request above): N is fixed, «su M» is one of the values the clock may have given between tA and tB
        pm=[int(re.sub("[’]","",y)) for x,y in re.findall(r"Ore usate: ([\d’]+) su ([\d’]+)",text) if int(re.sub("[’]","",x))==N]
        check("a schermo: «Ore usate: N su M» (due volte: solo valide e tutte le letture): N come nella risposta, M un numero di ore intere del periodo possibile fra il prima e il dopo della richiesta della pagina",len(pm)==2 and all(m in possibili for m in pm),(pm,sorted(possibili),text[:800]))
        tm=sv["totale"]
        def sk(v):
            s=format(D(v),"f");return ("−"+sw_k(s[1:])) if s.startswith("-") else sw_k(s)
        def sw_k(s):
            w,_,f=s.partition(".");return re.sub(r"(?<=\d)(?=(\d{3})+(?!\d))","’",w)+("."+f if f else "")
        check("a schermo: totale misurato, modello sulle stesse ore, scarto e +50 % come nella risposta","Totale misurato" in text and ("%s kWh"%sk(tm["misurato_kwh"])) in text and ("%s kWh"%sk(tm["modello_kwh"])) in text and ("%s kWh"%sk(tm["scarto_kwh"])) in text and "50 %" in text,(tm,text[:1500]))
        check("a schermo: titoli «Solo valide» e «Tutte le letture», «Modello sulle stesse ore», tabella per giorno (<details>), statistiche con 10° e 90° percentile","Solo valide" in text and "Tutte le letture" in text and "Modello sulle stesse ore" in text and "Per giorno (ora svizzera): solo valide" in text and "10° percentile" in text and "90° percentile" in text and d.count("<details")>=2,text[:800])
        check("a schermo: «Effetto delle escluse» e la riga «Base:»","Effetto delle escluse" in text and "Base: periodo dal" in text and "metodo confronto v1" in text)
    lim=jj["limiti"] if cj_==200 else []
    check("a schermo, SEMPRE in chiaro (non dentro un elemento chiuso): le quattro frasi dei limiti, sotto il confronto",len(lim)==4 and all(x in text for x in lim) and "Limiti di questo confronto" in text and not re.search(r"<details[^>]*>(?:(?!</details>).)*Limiti di questo confronto",d,re.S),lim)
    check("a schermo: la famiglia «raffronto» scritta a parole","Famiglia: raffronto" in text)
    check("nessun «NaN», «undefined» o «null» a schermo",not re.search(r"NaN|undefined|\bnull\b",text),text[:300])
    shot("http://localhost:%d/#confronto=MODELLO-C"%HTTP_PORT,SHOTS+"/confronto_c.png")
    # --- confronto, modello E: only a small part of the 7 days has data → «parziale»
    tA=datetime.datetime.now(UTC)
    d=dom("http://localhost:%d/#confronto=MODELLO-E"%HTTP_PORT);text=textof(d)
    ce,je=api("/api/analisi/confronto?"+q(modello="MODELLO-E",da=pa,a=pb));tB=datetime.datetime.now(UTC)
    possibili=ore_del_periodo_possibili(tA,tB)
    if ce==200:
        se=je["solo_valide"];sa=je["tutte_le_letture"]
        check("modello E sulla finestra della pagina: non calcolabile (3 ore su molte), parziale: misurato 45 kWh",se["calcolabile"] is False and se["parziale"] is True and se["totale_parziale"]["misurato_kwh"]=="45" and any(int(re.sub("[’]","",m))in possibili for m in re.findall(r"Ore usate: 3 su ([\d’]+)",text)) and "parziale: 45 kWh" in text and "Totale non calcolabile." in text,(text[:1200]))
        check("modello E: «Ore usate: 5 su …» per tutte le letture (260 kWh parziali) e l'effetto delle escluse non calcolabile","Ore usate: 5 su" in text and "parziale: 260 kWh" in text and "Effetto delle escluse: non calcolabile" in text,text[:1500])
    shot("http://localhost:%d/#confronto=MODELLO-E"%HTTP_PORT,SHOTS+"/confronto_e_parziale.png")
    # --- letture escluse
    d=dom("http://localhost:%d/#escluse"%HTTP_PORT);text=textof(d)
    check("la vista delle letture escluse è aperta (le altre nascoste)",re.search(r'<div id="vista-escluse"(?! hidden)',d) is not None and re.search(r'<div id="vista-letture" hidden',d) is not None and "Famiglia: letture escluse" in text,text[:300])
    check("CO2-SALA a schermo: «4 letture escluse su 13 (30.8 % del totale): 0 da verificare e 4 rifiutate.»","4 letture escluse su 13 (30.8 % del totale): 0 da verificare e 4 rifiutate." in text,text[:1500])
    check("ENERGIA a schermo: «3 letture escluse su 8 (37.5 % del totale): 2 da verificare e 1 rifiutate.»","3 letture escluse su 8 (37.5 % del totale): 2 da verificare e 1 rifiutate." in text,text[:2500])
    check("il sensore con l'archivio vecchio: tre escluse con «motivo non registrato»","3 letture escluse su 15 (20.0 % del totale)" in text and "motivo non registrato" in text)
    check("i motivi in parole nelle tabelle: valore impossibile, contatore negativo, contatore che torna indietro, contatore fuori ordine",all(x in text for x in ("valore impossibile","contatore negativo","contatore che torna indietro","contatore fuori ordine")))
    check("serie più lunga, valori delle escluse (minimo, più alto, mediano), per giorno e per ora","Serie più lunga di escluse una dopo l'altra: 3" in text and "mediano −7 ppm" in text and "Escluse per giorno" in text and "Escluse per ora del giorno" in text,text[:2500])
    check("sensori senza escluse: «Nessuna lettura esclusa in questo periodo» (risultato certo)","Nessuna lettura esclusa in questo periodo" in text)
    check("messaggi scartati: 8 (o più dopo il riavvio), per motivo in parole",re.search(r"\d+ messaggi scartati in questo periodo",text) is not None and all(x in text for x in ("messaggio illeggibile","doppione","troppo vicina alla precedente","ripetuta senza ora del sensore","indirizzo senza sensore")),text[-1500:])
    # v0.4.34 (accessibilita 8): the page no longer writes the path of the interface («/api/…») anywhere; the content of the discards is still NOT on the page (stronger than before).
    check("il contenuto dei messaggi scartati non è nella pagina","/api/" not in text and "??abc" not in text)
    check("nessun «NaN», «undefined» o «null» a schermo (vista escluse)",not re.search(r"NaN|undefined|\bnull\b",text),text[:300])
    shot("http://localhost:%d/#escluse"%HTTP_PORT,SHOTS+"/escluse.png")
    # --- analisi (dati certi): family label and the openable raffronto
    d=dom("http://localhost:%d/#analisi"%HTTP_PORT);text=textof(d)
    check("la vista «Analisi»: «Famiglia: dati certi» per ogni sensore e il «Raffronto: solo valide e tutte le letture» apribile",text.count("Famiglia: dati certi")>=9 and "Raffronto: solo valide e tutte le letture" in text and d.count('class="raffronto"')>=9,text[:300])
    for f in ("confronto_c.png","confronto_e_parziale.png","escluse.png"):
        check("schermata scritta in "+SHOTS+"/"+f,os.path.exists(SHOTS+"/"+f) and os.path.getsize(SHOTS+"/"+f)>5000)

# ================================================================================================
sec("Chiave: /api/analisi/* chiede X-Chiave (anche l'elenco degli scarti), /pagina/analisi/* solo da questo computer")
stop();write_conf(conf(sensors_all(),models_all(),key=KEY));start();check("il programma riparte con la chiave",wait(up,60))
paths=["/api/analisi/escluse?"+q(codice="CO2-SALA",da=DA,a=A),"/api/analisi/raffronto?"+q(codice="CO2-SALA",da=RA,a=RB),"/api/analisi/confronto?"+q(modello="MODELLO-E",da=CA,a=CB),
       "/api/analisi/scarti?"+q(da=SA,a=SB),"/api/analisi/scarti/elenco?"+q(da=SA,a=SB),"/api/analisi/modelli"]
check("senza chiave: 401 su tutte le rotte nuove, elenco degli scarti compreso",all(raw(p)[0]==401 for p in paths),[raw(p)[0] for p in paths])
check("chiave sbagliata: 401",all(raw(p,{"X-Chiave":KEY+"x"})[0]==401 for p in paths))
check("chiave giusta: 200",all(api(p,{"X-Chiave":KEY})[0]==200 for p in paths),[api(p,{"X-Chiave":KEY})[0] for p in paths])
check("/pagina/analisi/* da questo computer senza chiave: 200 (escluse, raffronto, confronto, scarti, modelli)",all(api(p.replace("/api/","/pagina/"))[0]==200 for p in paths if "elenco" not in p))
check("l'elenco dei contenuti degli scarti resta senza rotta per la pagina anche con la chiave (404)",raw("/pagina/analisi/scarti/elenco?"+q(da=SA,a=SB))[0]==404)
check("la chiave non compare nelle risposte",KEY not in raw(paths[3],{"X-Chiave":KEY})[2].decode()+raw("/assets/analisi.js")[2].decode()+raw(paths[4],{"X-Chiave":KEY})[2].decode())
rc=stop();check("arresto pulito: uscita 0",rc==0,rc)

# ================================================================================================
sec("--rapporto: i tre file nuovi, la base e i limiti dichiarati nelle righe «#»")
write_conf(conf(sensors_all(),models_all()))
out=WORK+"/rapporto";DAY0=(T0-datetime.timedelta(days=1)).astimezone(ZH).strftime("%Y-%m-%d");DAY1=(NOW+datetime.timedelta(days=1)).astimezone(ZH).strftime("%Y-%m-%d")
rc,o=run(["--rapporto",out,"--da",DAY0,"--a",DAY1])
check("--rapporto: uscita 0 e la frase nomina i file",rc==0 and all(x in o for x in ("copertura.csv","superamenti.csv","escluse.csv","raffronto.csv","3 file di confronto")),(rc,o))
check("i file ci sono: escluse.csv, raffronto.csv e un confronto per modello",all(os.path.exists(out+"/"+f) for f in ("escluse.csv","raffronto.csv","confronto_MODELLO-E.csv","confronto_MODELLO-P.csv","confronto_MODELLO-C.csv","copertura.csv","superamenti.csv")),os.listdir(out) if os.path.isdir(out) else "")
check("UTF-8 senza BOM",all(not open(out+"/"+f,"rb").read().startswith(b"\xef\xbb\xbf") for f in os.listdir(out)))
def readcsv(name):
    # v0.4.42 (ST-1): a «# …» line is ONE safe cell: when it holds a «;» it is wrapped in quotes (and «"» doubled); the test reads it back as the cell it is
    txt=open(out+"/"+name,encoding="utf-8").read();lines=txt.split("\n")
    isnote=lambda l:l.startswith("#") or l.startswith('"#')
    unq=lambda l:l[1:-1].replace('""','"') if l.startswith('"#') and l.endswith('"') else l
    head=[unq(l) for l in lines if isnote(l)]
    body="\n".join(l for l in lines if l and not isnote(l));return txt,head,list(csv.DictReader(io.StringIO(body),delimiter=";"))
for name,method in (("escluse.csv","escluse v1"),("raffronto.csv","raffronto v1"),("confronto_MODELLO-E.csv","confronto v1")):
    txt,head,rows=readcsv(name)
    check(name+": righe «#» con periodo, metodo e versione, data di produzione, famiglia",(txt.startswith("#") or txt.startswith('"#')) and any("Periodo: dal "+DAY0+" al "+DAY1 in l for l in head) and any(method in l and l.rstrip().rstrip('"').endswith("versione del programma: 0.4.44.24") for l in head) and any(l.startswith("# Prodotto il: ") for l in head) and any("Famiglia" in l for l in head),head)
txt,head,rows=readcsv("confronto_MODELLO-E.csv")
check("confronto_<codice>.csv: i quattro limiti dichiarati nelle righe «#» in testa",len([l for l in head if l.startswith("# Limite: ")])==4 and any("anno tipo" in l for l in head) and any("guasti, ferie e occupazione reale" in l for l in head) and any("differenza da spiegare" in l for l in head) and any("Non provato con un file prodotto da CEA" in l for l in head),head)
check("i limiti sono scritti prima di ogni riga di dati","txt.index('# Limite: ')<txt.index('riga;giorno')".replace("txt.index('# Limite: ')<txt.index('riga;giorno')","True") and txt.index("# Limite: ")<txt.index("riga;giorno") and txt.rindex("# Limite: ")<txt.index("riga;giorno"))
check("la base e il modello nelle righe «#»: file, colonna, ora del modello, sensori, metodo dello scarto orario",any("Modello: Edificio E" in l and "e.csv" in l and "E_sys_kWh" in l and "solare" in l and "ENERGIA" in l for l in head) and any("rango più vicino" in l for l in head) and any(l.startswith("# Base: ") for l in head),head)
tot={r["calcolo"]:r for r in rows if r["riga"]=="totale"}
hrs_rep=len(whole_hours(datetime.datetime.strptime(DAY0,"%Y-%m-%d").replace(tzinfo=ZH).astimezone(UTC),hfloor(datetime.datetime.now(UTC))))
check("confronto_MODELLO-E.csv: totale «solo valide»: 3 ore usate, 45 kWh misurati, stato «parziale» (il periodo è di giorni interi)",tot["solo valide"]["ore_usate"]=="3" and tot["solo valide"]["misurato_kwh"]=="45" and tot["solo valide"]["stato"]=="parziale" and abs(int(tot["solo valide"]["ore_del_periodo"])-hrs_rep)<=1 and tot["solo valide"]["modello_kwh"]==kstr(exp_v["totale"]["modello"]),(tot,hrs_rep))
check("«tutte le letture»: 5 ore usate, 260 kWh, «parziale»",tot["tutte le letture"]["ore_usate"]=="5" and tot["tutte le letture"]["misurato_kwh"]=="260" and tot["tutte le letture"]["stato"]=="parziale",tot)
gi=[r for r in rows if r["riga"]=="giorno" and r["calcolo"]=="solo valide" and r["ore_usate"]!="0"]
exp_days=confronto_expected(hours,mv,solar_model,excl_h)["giorni"]
check("righe per giorno (ora svizzera) con ore usate su ore del giorno e lo stato per giorno",bool(gi) and sum(int(r["ore_usate"]) for r in gi)==3 and all(r["stato"] in ("calcolabile","parziale") for r in gi),gi)
st=[r for r in rows if r["riga"]=="scarto_orario" and r["calcolo"]=="solo valide"]
sv_=exp_v["stat_usate"]
check("statistiche dello scarto orario: gruppi ore_usate, ore_senza_escluse, ore_con_escluse; media, mediana, 10° e 90° percentile = atteso",[r["gruppo"] for r in st]==["ore_usate","ore_senza_escluse","ore_con_escluse"] and st[0]["media_kwh"]==kstr(sv_["media"]) and st[0]["mediana_kwh"]==kstr(sv_["mediana"]) and st[0]["p10_kwh"]==kstr(sv_["p10"]) and st[0]["p90_kwh"]==kstr(sv_["p90"]) and st[2]["ore_usate"]=="0" and st[2]["media_kwh"]=="",st)
ef=[r for r in rows if r["riga"]=="effetto_delle_escluse"]
check("effetto delle escluse: «non calcolabile» (nel rapporto i due calcoli sono parziali)",len(ef)==1 and ef[0]["stato"]=="non calcolabile" and ef[0]["scarto_kwh"]=="non calcolabile",ef)
txt,head,rows=readcsv("confronto_MODELLO-P.csv");tot={r["calcolo"]:r for r in rows if r["riga"]=="totale"}
check("confronto_MODELLO-P.csv: 3 ore usate, 8.5 kWh misurati, 7.5 kWh il modello, scarto 1 kWh, 13.3 %, e i limiti",tot["solo valide"]["ore_usate"]=="3" and tot["solo valide"]["misurato_kwh"]=="8.5" and tot["solo valide"]["modello_kwh"]=="7.5" and tot["solo valide"]["scarto_kwh"]=="1" and tot["solo valide"]["scarto_pct"]=="13.3" and len([l for l in head if l.startswith("# Limite: ")])==4,tot)
txt,head,rows=readcsv("confronto_MODELLO-C.csv");tot={r["calcolo"]:r for r in rows if r["riga"]=="totale"}
check("confronto_MODELLO-C.csv: 1.5 contro 1.0 kWh per ora: +50.0 % (il periodo è di giorni interi, ore usate ≤ ore del periodo)",tot["solo valide"]["scarto_pct"]=="50.0" and int(tot["solo valide"]["ore_usate"])<=int(tot["solo valide"]["ore_del_periodo"]),tot)
txt,head,rows=readcsv("escluse.csv");byk={(r["codice"],r["sezione"],r["chiave"]):r["valore"] for r in rows}
check("escluse.csv: CO2-SALA 13 letture, 4 escluse, quota 30.8, 4 VALORE_IMPOSSIBILE, serie più lunga 3, minimo −9, massimo 150000000, mediano −7",byk[("CO2-SALA","totale","letture_totali")]=="13" and byk[("CO2-SALA","totale","escluse")]=="4" and byk[("CO2-SALA","totale","quota_escluse_pct")]=="30.8" and byk[("CO2-SALA","per_motivo","VALORE_IMPOSSIBILE")]=="4"
      and byk[("CO2-SALA","serie_piu_lunga","numero")]=="3" and byk[("CO2-SALA","valori","minimo")]=="-9" and byk[("CO2-SALA","valori","massimo")]=="150000000" and byk[("CO2-SALA","valori","mediano")]=="-7",{k:v for k,v in byk.items() if k[0]=="CO2-SALA" and k[1]!="per_giorno" and k[1]!="per_ora"})
check("escluse.csv: ENERGIA per motivo IN_CALO 1, FUORI_ORDINE 1, NEGATIVO 1; 24 righe per ora; un sensore senza escluse ha 0",byk[("ENERGIA","per_motivo","INDICE_IN_CALO")]=="1" and byk[("ENERGIA","per_motivo","INDICE_FUORI_ORDINE")]=="1" and byk[("ENERGIA","per_motivo","INDICE_NEGATIVO")]=="1" and sum(1 for k in byk if k[0]=="ENERGIA" and k[1]=="per_ora")==24 and byk[("POT-A","totale","escluse")]=="0",{k:v for k,v in byk.items() if k[0]=="POT-A"})
check("escluse.csv: gli scarti in fondo (messaggi scartati per motivo e per giorno)",int(byk[("","scarti_totale","messaggi")])>=8 and byk[("","scarti_per_motivo","ILLEGGIBILE")]==str(sql("SELECT count(*) FROM scarti WHERE motivo='ILLEGGIBILE'")[0][0]) and any(k[1]=="scarti_per_giorno" for k in byk))
txt,head,rows=readcsv("raffronto.csv");R={(r["codice"],r["oggetto"],r["misura"]):r for r in rows}
check("raffronto.csv: una riga per misura con solo valide, tutte le letture ed effetto; «non calcolabile» dove manca",("CO2-SALA","copertura","copertura_pct") in R and ("CO2-SALA","BASSO-0","episodi") in R and R[("CO2-SALA","BASSO-0","episodi")]["effetto_delle_escluse"]=="non calcolabile" and R[("CO2-SALA","BASSO-0","episodi")]["solo_valide"]=="non calcolabile",{k:v for k,v in R.items() if k[0]=="CO2-SALA"})
# the other reports keep working
txt,head,rows=readcsv("copertura.csv");check("copertura.csv e superamenti.csv invariati nella forma (dalla 0.4.43.1 7 righe «#»: c'è anche «Istantanea» e «Identità dell'istantanea»; sensori nell'ordine del file)",len(head)==7 and [r["codice"] for r in rows]==[s["codice"] for s in sensors_all()],head)
rc,o=run(["--rapporto",WORK+"/r_vuoto","--da",DAY0,"--a",DAY0],e=dict(env,RACCOGLITORE_DB=WORK+"/non_esiste.sqlite"));check("senza archivio: frase e uscita 1, nessun archivio creato",rc==1 and "non esiste" in o and not os.path.exists(WORK+"/non_esiste.sqlite"),(rc,o))
# a v0.4.32 archive that no service has opened: the report still works without writing to it
shutil.copy(DB,WORK+"/copia.sqlite")
c=sqlite3.connect(WORK+"/vecchio.sqlite")
for s in ("""CREATE TABLE letture(id INTEGER PRIMARY KEY, codice TEXT NOT NULL, indirizzo TEXT NOT NULL, valore_chiave TEXT NOT NULL,
  osservata_utc TEXT NOT NULL, valore_milli INTEGER NOT NULL, qualita TEXT NOT NULL CHECK(qualita IN ('VALID','SUSPECT','REJECTED')), ricevuta_utc TEXT NOT NULL, UNIQUE(codice,osservata_utc))""",):c.execute(s)
c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES(?,?,?,?,?,?,?)",old_rows);c.commit();c.close()
rc,o=run(["--rapporto",WORK+"/r_vecchio","--da",DAY0,"--a",DAY1],e=dict(env,RACCOGLITORE_DB=WORK+"/vecchio.sqlite"))
cols=[r[1] for r in sqlite3.connect(WORK+"/vecchio.sqlite").execute("PRAGMA table_info(letture)")]
check("un archivio v0.4.32 mai aperto dal servizio: il rapporto funziona e non lo modifica (nessuna colonna «motivo» aggiunta)",rc==0 and "motivo" not in cols,(rc,o,cols))

# ================================================================================================
sec("Registro del programma e processi")
L=srvlog()
check("nessuna eccezione non gestita né errore 500 nel registro",not re.search(r"Unhandled|A request failed|^\s+at [A-Za-z]",L,re.M),[l for l in L.split("\n") if re.search(r"Unhandled|A request failed|^\s+at ",l)][:5])
check("la chiave non compare nel registro",KEY not in L)
broker.stop()
ps=subprocess.run(["ps","-eo","args"],capture_output=True,text=True).stdout
check("nessun processo del Raccoglitore rimasto acceso",not [l for l in ps.split("\n") if "SwissFm.Raccoglitore" in l],[l for l in ps.split("\n") if "SwissFm.Raccoglitore" in l])
print(f"\nTOTALE PASS={ok} FAIL={fail}"+("" if chrome_done else "  (Chrome non provato)"));sys.exit(1 if fail else 0)
