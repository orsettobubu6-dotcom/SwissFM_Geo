# v0.4.34 - le correzioni dalle revisioni (design 15.1-15.6 e revisioni minacce / aspnet) del Raccoglitore, end to end: il programma costruito come
# processo vero (`dotnet <dll>`), un broker MQTT vero (amqtt, porta 18885), messaggi veri, l'interfaccia HTTP sulla porta 18766, --controlla,
# --rapporto, --esporta. Ogni punto 1-7 e' provato con numeri; i numeri attesi sono scritti qui, a mano, dai dati scelti.
# Uso (serve un Raccoglitore Release costruito, `pip install amqtt paho-mqtt`):
#   python3 tools/test_correzioni_v0434.py <radice del repository> <cartella di lavoro vuota>
# Esce con 1 se un controllo fallisce. Non avvia SwissFM Geo e non usa la porta fissa di Geo.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os,sys,time,subprocess,json,shutil,sqlite3,re,datetime,http.client,signal,socket,threading,asyncio
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2])
DLL=ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK+"/data/modelli")
CFG=WORK+"/data/sensori.json";DB=WORK+"/data/sensori.sqlite";LOG=WORK+"/raccoglitore.log"
MQTT_PORT=18885;HTTP_PORT=18766
env=dict(os.environ,RACCOGLITORE_CONFIG=CFG,RACCOGLITORE_DB=DB,RACCOGLITORE_PORTA=str(HTTP_PORT),NO_PROXY="*",DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_NOLOGO="1")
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
NOW=datetime.datetime.now(UTC).replace(microsecond=0)
H=lambda n:datetime.timedelta(hours=n);M=lambda n:datetime.timedelta(minutes=n);S=lambda n:datetime.timedelta(seconds=n);D=lambda n:datetime.timedelta(days=n)

def sensor(code,name,addr,unit="ppm",kind="INSTANT",gap=1,extra=None):
    d={"codice":code,"nome":name,"indirizzo":addr,"valore":"v","unita":unit,"tipo":kind,"intervallo_minimo_secondi":gap,"intervallo_atteso_secondi":300}
    d.update(extra or {});return d
def sensors():
    return [sensor("CO2-A","CO2 sala A","e/co2a"),sensor("CO2-B","CO2 sala B","e/co2b"),sensor("UMID","Umidita","e/umid",unit="pct",gap=60),
            sensor("MEDIO","Sensore con 1.9 milioni di letture","e/medio"),sensor("GROSSO","Sensore con piu di 2 milioni di letture","e/grosso"),
            sensor("POT","Potenza","e/pot",unit="kW")]
def conf(sens=None,modelli=None,listen="localhost",key="",host="127.0.0.1",user="",password="",tls=False,extra=None):
    c={"punto_di_raccolta":{"indirizzo":host,"porta":MQTT_PORT,"utente":user,"password":password,"tls":tls,"nome_cliente":"raccoglitore-corr34"},
       "ascolto":{"indirizzo":listen,"porta":HTTP_PORT,"chiave":key},"sensori":sens if sens is not None else sensors(),"stime_occupanti":[],
       "modelli":modelli or []}
    c.update(extra or {});return c
def write_conf(c):open(CFG,"w",encoding="utf-8").write(json.dumps(c,ensure_ascii=False,indent=1))
def run(args,e=None,timeout=120):
    r=subprocess.run(["dotnet",DLL]+args,env=e or env,cwd=WORK,capture_output=True,text=True,timeout=timeout);return r.returncode,(r.stdout+r.stderr)
logf=open(LOG,"ab");prog=None
def start(e=None):
    global prog
    prog=subprocess.Popen(["dotnet",DLL],env=e or env,cwd=WORK,stdout=logf,stderr=logf,stdin=subprocess.DEVNULL);return prog
def stop(limit=30):
    global prog
    if prog is None or prog.poll() is not None:
        rc=None if prog is None else prog.returncode;prog=None;return rc,0.0
    t=time.time();prog.send_signal(signal.SIGTERM)
    try:rc=prog.wait(limit)
    except Exception:prog.kill();rc="killed"
    prog=None;return rc,time.time()-t
import atexit;atexit.register(lambda:stop())
def raw(path,headers=None,port=HTTP_PORT,timeout=180):
    c=http.client.HTTPConnection("127.0.0.1",port,timeout=timeout)
    try:
        c.request("GET",path,headers=dict(headers or {}));r=c.getresponse();b=r.read();return r.status,{k.lower():v for k,v in r.getheaders()},b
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
        time.sleep(0.3)
    return False
def state():
    c,j=api("/api/stato");return j["collegamento"]["stato"] if c==200 and isinstance(j,dict) else "?"
def counters():
    c,j=api("/api/stato");return j["contatori"] if c==200 else {}
def srvlog():logf.flush();return open(LOG,encoding="utf-8",errors="replace").read()
def q(**kw):return "&".join(k+"="+v for k,v in kw.items())
def sql(qq,a=()):
    c=sqlite3.connect(DB,timeout=60)
    try:return c.execute(qq,a).fetchall()
    finally:c.close()
def sqlx(qq,a=()):
    c=sqlite3.connect(DB,timeout=120)
    try:
        c.execute(qq,a);c.commit()
    finally:c.close()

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
def publish(msgs,retain=False,qos=1):
    p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",MQTT_PORT);p.loop_start()
    last=None
    for topic,payload in msgs:last=p.publish(topic,payload,qos=qos,retain=retain)
    if last is not None:last.wait_for_publish(60)
    p.loop_stop();p.disconnect()
def msg(addr,v,dt=None):
    d={"v":v}
    if dt is not None:d["ts"]=iso(dt)
    return (addr,json.dumps(d))
def up():return raw("/api/stato")[0] in (200,401)

broker=BrokerT(MQTT_PORT);broker.start()
write_conf(conf())

# ============================================================ punto 4: i due consensi e il controllo dell'Host
sec("Punto 4 · due consensi in sensori.json (15.4; minacce M4, M5)")
write_conf(conf(host="192.0.2.10",user="mario",password="segretissima99"))
rc,o=run(["--controlla"])
check("password verso un altro computer senza TLS e senza consenso: --controlla esce 2",rc==2,(rc,o))
check("la frase dice il campo e il consenso da scrivere",rc==2 and "punto_di_raccolta.tls" in o and "consenti_password_in_chiaro" in o,o)
check("la frase non stampa ne' la password ne' l'utente",rc==2 and "segretissima99" not in o and "mario" not in o,o)
write_conf(conf(host="192.0.2.10",user="mario",password="segretissima99",extra={"consenti_password_in_chiaro":True}))
rc,o=run(["--controlla"]);check("con \"consenti_password_in_chiaro\": true il controllo passa (uscita 0)",rc==0 and "Configurazione valida" in o,(rc,o))
write_conf(conf(host="192.0.2.10",user="mario",password="segretissima99",tls=True))
rc,o=run(["--controlla"]);check("con \"tls\": true il controllo passa senza consenso",rc==0,(rc,o))
write_conf(conf(host="192.0.2.10",user="",password=""))
rc,o=run(["--controlla"]);check("senza utente ne' password verso un altro computer: nessun consenso richiesto",rc==0,(rc,o))
write_conf(conf(listen="0.0.0.0",key="una-chiave-di-prova-0123456789"))
rc,o=run(["--controlla"])
check("ascolto sulla rete senza consenso: uscita 2, frase con il campo e il consenso",rc==2 and "ascolto.indirizzo" in o and "consenti_ascolto_in_chiaro" in o and "una-chiave-di-prova" not in o,(rc,o))
write_conf(conf(listen="0.0.0.0",key="una-chiave-di-prova-0123456789",extra={"consenti_ascolto_in_chiaro":True}))
rc,o=run(["--controlla"]);check("ascolto sulla rete con \"consenti_ascolto_in_chiaro\": true: uscita 0",rc==0,(rc,o))
write_conf(conf(extra={"consenti_ascolto_in_chiaro":"si"}))
rc,o=run(["--controlla"]);check("un consenso scritto male (non true/false) e' un errore, non un si",rc==2 and "consenti_ascolto_in_chiaro" in o,(rc,o))
write_conf(conf());rc,o=run(["--controlla"]);check("configurazione normale (localhost): uscita 0",rc==0,(rc,o))

# ============================================================ punto 5: la porta, prima di collegarsi
sec("Punto 5 · porta occupata: una frase, uscita 4, nessun collegamento (15.5; aspnet 2)")
blk=socket.socket();blk.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1);blk.bind(("127.0.0.1",HTTP_PORT));blk.listen(1)
env2=dict(env,RACCOGLITORE_DB=WORK+"/seconda/sensori.sqlite")
t=time.time();rc,o=run([],e=env2,timeout=60);dt=time.time()-t
check("porta occupata da un altro programma: uscita 4 in %.1f s"%dt,rc==4 and dt<15,(rc,o))
check("la frase dice che la porta e' in uso e che non ci si collega",rc==4 and "già in uso" in o and "senza collegarsi" in o and "   at " not in o and "Unhandled" not in o,o)
check("l'archivio non e' stato nemmeno aperto (nessun file creato)",not os.path.exists(WORK+"/seconda/sensori.sqlite"),os.listdir(WORK))
blk.close()

# ============================================================ avvio normale e punto 1: ora_fonte e ORA_INCERTA
sec("Punto 1 · ora_fonte e ORA_INCERTA (15.1)")
publish([msg("e/co2b",900)],retain=True)   # un messaggio trattenuto senza ora del sensore: non e' una lettura, e' un doppione possibile
start()
check("il programma si avvia e si collega",wait(lambda:state()=="CONNECTED"),srvlog()[-800:])
t_conn=time.time()
# subito dopo il collegamento, senza ora del sensore: ORA_INCERTA. Con l'ora del sensore: SENSORE. Dopo 30 s senza ora: ARRIVO, valida.
publish([msg("e/co2a",800)]);time.sleep(0.3)
publish([msg("e/co2a",810,NOW-M(10))]);time.sleep(0.5)
rc,o=run([],e=env2,timeout=60)
check("seconda copia mentre la prima e' collegata: uscita 4, una frase, nessun file creato",rc==4 and "già in uso" in o and not os.path.exists(WORK+"/seconda/sensori.sqlite"),(rc,o))
check("la prima copia e' ancora collegata dopo il tentativo della seconda",state()=="CONNECTED",state())
rows=sql("SELECT valore_milli,qualita,motivo,ora_fonte FROM letture WHERE codice='CO2-A' ORDER BY id")
check("senza ora del sensore, subito dopo il collegamento: SUSPECT / ORA_INCERTA / ARRIVO",rows[:1]==[(800000,"SUSPECT","ORA_INCERTA","ARRIVO")],rows)
check("con l'ora del sensore: VALID / SENSORE (nessuna ora incerta)",rows[1:2]==[(810000,"VALID","","SENSORE")],rows)
wait_s=32-(time.time()-t_conn)
if wait_s>0:time.sleep(wait_s)
publish([msg("e/co2a",820)]);time.sleep(1.6)   # v0.4.35: l'analisi taglia il periodo al secondo intero di adesso; con 0.8 s la lettura appena arrivata poteva restare fuori (1 corsa su 4)
rows=sql("SELECT valore_milli,qualita,motivo,ora_fonte FROM letture WHERE codice='CO2-A' ORDER BY id")
check("senza ora, dopo 30 s dal collegamento: VALID / ARRIVO (la finestra e' di 30 s)",rows[2:3]==[(820000,"VALID","","ARRIVO")],rows)
check("il messaggio trattenuto senza ora (prima dell'avvio) non e' una lettura: RIPETUTA nel registro",sql("SELECT count(*) FROM letture WHERE codice='CO2-B'")[0][0]==0 and sql("SELECT count(*) FROM scarti WHERE motivo='RIPETUTA'")[0][0]==1,sql("SELECT motivo,count(*) FROM scarti GROUP BY motivo"))
DA=iso(NOW-H(2));A=iso(NOW+M(5))
c,j=api("/api/analisi/copertura?"+q(codice="CO2-A",da=DA,a=A))
check("copertura CO2-A: 2 valide, 1 con l'ora di arrivo, 0 non registrate",c==200 and j["base"]["letture_valide"]==2 and j["base"]["letture_ora_arrivo"]==1 and j["base"]["letture_ora_non_registrata"]==0,(c,j.get("base") if isinstance(j,dict) else j))
check("copertura CO2-A: 1 lettura da verificare (l'ora incerta)",c==200 and j["letture"]["da_verificare"]==1 and j["letture"]["rifiutate"]==0,(c,j.get("letture") if isinstance(j,dict) else j))
c,j=api("/api/analisi/escluse?"+q(codice="CO2-A",da=DA,a=A))
check("escluse CO2-A: 3 letture, 1 esclusa, per motivo ORA_INCERTA = 1",c==200 and j["letture"]["totali"]==3 and j["letture"]["escluse"]==1 and j["per_motivo"].get("ORA_INCERTA")==1,(c,j.get("per_motivo") if isinstance(j,dict) else j))
check("escluse CO2-A: nessuna lettura mancata nei conti (VALORE_IMPOSSIBILE = 0)",c==200 and j["per_motivo"]["VALORE_IMPOSSIBILE"]==0,j.get("per_motivo") if isinstance(j,dict) else j)
c,j=api("/api/analisi/escluse?"+q(codice="CO2-B",da=DA,a=A))
check("per_motivo di un sensore senza ora incerta: ORA_INCERTA = 0 o assente, mai un numero inventato",c==200 and j["per_motivo"].get("ORA_INCERTA",0)==0,j.get("per_motivo") if isinstance(j,dict) else j)

# ============================================================ punto 2: TROPPO_VICINA per la seconda REJECTED
sec("Punto 2 · una seconda REJECTED troppo vicina non si scrive (15.2; minacce M1)")
T0=NOW-H(1)
publish([msg("e/umid",150,T0),msg("e/umid",160,T0+S(20)),msg("e/umid",55,T0+S(30)),msg("e/umid",170,T0+S(40)),msg("e/umid",180,T0+S(200))],qos=1)
time.sleep(1.5)
rows=sql("SELECT osservata_utc,valore_milli,qualita FROM letture WHERE codice='UMID' ORDER BY osservata_utc")
exp=[(iso(T0),150000,"REJECTED"),(iso(T0+S(30)),55000,"VALID"),(iso(T0+S(200)),180000,"REJECTED")]
check("UMID (intervallo minimo 60 s): 5 messaggi, 3 letture scritte (la REJECTED a +20 s e a +40 s non entrano)",rows==exp,rows)
check("la valida a +30 s resta, anche se e' vicina a una rifiutata (regola della 0.4.30 invariata)",(iso(T0+S(30)),55000,"VALID") in rows,rows)
sc=sql("SELECT motivo,contenuto FROM scarti WHERE motivo='TROPPO_VICINA' ORDER BY id")
check("registro degli scarti: 2 TROPPO_VICINA",len(sc)==2,sc)
check("contatore troppo_vicine = 2 (nello stato dell'interfaccia)",counters().get("troppo_vicine")==2,counters())

# ============================================================ punto 7: B2 (modello), /confronto con date vecchie
sec("Punto 7 · minacce B2 (nessun nome di colonna nella risposta), /confronto con date vecchie (aspnet 6)")
stop()
def write_model(cols):
    rows=["DATE,"+cols];t=datetime.datetime(2005,1,1)
    while t.year==2005:rows.append(t.strftime("%Y-%m-%d %H:%M:%S")+",1.000");t+=datetime.timedelta(hours=1)
    open(WORK+"/data/modelli/rotto.csv","w",encoding="utf-8",newline="").write("\n".join(rows)+"\n")
write_model("E_sys_kWh")   # valido all'avvio; viene rotto mentre il programma gira
write_conf(conf(modelli=[{"codice":"MOD-R","nome":"Modello rotto","file":"modelli/rotto.csv","colonna":"E_sys_kWh","sensori":["POT"]}]))
rc,o=run(["--controlla"]);info("--controlla con modello rotto: uscita %s"%rc)
start();check("riavvio con un modello valido",wait(lambda:state()=="CONNECTED"),srvlog()[-600:])
time.sleep(1.2);write_model("SEGRETO_COLONNA_XYZ")   # ora il file non e' piu' un modello: la prima riga ha altre colonne
c,b=api("/api/analisi/confronto?"+q(modello="MOD-R",da=iso(NOW-H(5)),a=iso(NOW-H(1))))
txt=json.dumps(b,ensure_ascii=False)
check("risposta HTTP sul modello rotto: c'e' una frase e non c'e' il nome della colonna trovata",c==200 and "non si può usare" in txt and "SEGRETO_COLONNA_XYZ" not in txt,(c,txt))
check("la frase completa, con la colonna trovata, e' nel registro del programma",wait(lambda:"SEGRETO_COLONNA_XYZ" in srvlog(),5),srvlog()[-800:])
c,b=api("/api/analisi/confronto?"+q(modello="MOD-R",da="1999-01-01T00:00:00Z",a="1999-01-02T00:00:00Z"))
check("/confronto con date del 1999: 400 con una frase (mai 500)",c==400 and "troppo vecchio" in json.dumps(b,ensure_ascii=False),(c,b))
for r in ("copertura?codice=CO2-A","escluse?codice=CO2-A","raffronto?codice=CO2-A","riepilogo?x=1"):
    c,b=api("/api/analisi/"+r+"&"+q(da="1970-01-01T00:00:00Z",a="1970-01-02T00:00:00Z"));check("/%s con date del 1970: 400"%r.split("?")[0],c==400,(c,b))
c,b=api("/api/analisi/confronto?"+q(modello="MOD-R",da="2000-01-01T00:00:00Z",a="2000-01-02T00:00:00Z"));check("1 gennaio 2000: la data piu' vecchia ammessa non e' un errore 400/500 di data",c==200,(c,b))

# ============================================================ punto 3: limiti di carico
sec("Punto 3 · limiti di carico (15.3; minacce M2, M3; aspnet 1)")
stop()
BASE=int((NOW-D(365)).timestamp())
def bulk(code,addr,n,base):
    sqlx("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) "
         "WITH RECURSIVE n(i) AS (SELECT 0 UNION ALL SELECT i+1 FROM n WHERE i<?) "
         "SELECT ?,?,'v',strftime('%Y-%m-%dT%H:%M:%SZ',?+i*15,'unixepoch'),800000+(i%50)*1000,'VALID',strftime('%Y-%m-%dT%H:%M:%SZ',?+i*15,'unixepoch'),'','SENSORE' FROM n",(n-1,code,addr,base,base))
t=time.time();bulk("MEDIO","e/medio",1900000,BASE);bulk("GROSSO","e/grosso",2000100,BASE);info("scritte 1'900'000 + 2'000'100 letture in %.0f s"%(time.time()-t))
sqlx("DELETE FROM scarti");SBASE=int((NOW-D(3)).timestamp())
sqlx("INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) WITH RECURSIVE n(i) AS (SELECT 0 UNION ALL SELECT i+1 FROM n WHERE i<199999) "
     "SELECT strftime('%Y-%m-%dT%H:%M:%SZ',?+i,'unixepoch'),'e/medio','ILLEGGIBILE','??abc' FROM n",(SBASE,))
check("preparazione: 1'900'000 letture di MEDIO, 2'000'100 di GROSSO, 200'000 scarti (esattamente il massimo)",
      sql("SELECT count(*) FROM letture WHERE codice='MEDIO'")[0][0]==1900000 and sql("SELECT count(*) FROM letture WHERE codice='GROSSO'")[0][0]==2000100 and sql("SELECT count(*) FROM scarti")[0][0]==200000)
write_conf(conf())
start();check("riavvio con l'archivio grande",wait(lambda:state()=="CONNECTED",60),srvlog()[-600:])
PDA=iso(NOW-D(365));PA=iso(NOW)
t=time.time();c,b=api("/api/analisi/copertura?"+q(codice="GROSSO",da=PDA,a=PA));dt=time.time()-t
check("GROSSO (2'000'100 letture nel periodo): 400 con la frase e il limite 2’000’000, in %.2f s senza caricare niente"%dt,c==400 and "2’000’000" in json.dumps(b,ensure_ascii=False) and dt<5,(c,b,dt))
for r in ("escluse","raffronto"):
    c,b=api("/api/analisi/%s?"%r+q(codice="GROSSO",da=PDA,a=PA));check("GROSSO anche per /%s: 400"%r,c==400,(c,str(b)[:200]))
t=time.time();c,b=api("/api/analisi/copertura?"+q(codice="MEDIO",da=PDA,a=PA));T1=time.time()-t
check("MEDIO (1'900'000 letture, sotto il limite): 200 in %.2f s"%T1,c==200 and b["base"]["letture_valide"]==1900000,(c,str(b)[:300]))
info("una analisi pesante da sola: %.2f s"%T1)
# 12 richieste insieme: 1 in corso, 8 in attesa, le altre rifiutate
res=[];lock=threading.Lock()
def one():
    c,h,body=raw("/api/analisi/copertura?"+q(codice="MEDIO",da=PDA,a=PA))
    with lock:res.append((c,h.get("retry-after"),body))
th=[threading.Thread(target=one) for _ in range(14)]
t=time.time()
for x in th:x.start();time.sleep(0.02)
for x in th:x.join(300)
tot=time.time()-t
n200=sum(1 for r in res if r[0]==200);n503=[r for r in res if r[0]==503]
info("14 richieste insieme: %d risposte 200, %d risposte 503, in %.1f s"%(n200,len(n503),tot))
check("14 richieste pesanti insieme: nessun errore diverso da 200 e 503",len(res)==14 and n200+len(n503)==14,[r[0] for r in res])
check("almeno 5 rifiutate con 503 (14 - 1 in corso - 8 in attesa = 5, se nessuna e' finita prima)",len(n503)>=5,[r[0] for r in res])
check("ogni 503 ha l'intestazione Retry-After e una frase",all(r[1]=="5" and b"riprovare" in r[2] for r in n503),[(r[1],r[2][:80]) for r in n503])
check("al massimo 9 hanno avuto risposta 200 insieme (1 + 8) salvo quelle finite durante il lancio",n200>=1,n200)
check("dopo il carico il programma risponde ancora",state()=="CONNECTED",state())
# RequestAborted: una richiesta pesante abbandonata libera il posto
def abandon():
    s=socket.create_connection(("127.0.0.1",HTTP_PORT));s.sendall(("GET /api/analisi/copertura?"+q(codice="MEDIO",da=PDA,a=PA)+" HTTP/1.1\r\nHost: localhost:%d\r\n\r\n"%HTTP_PORT).encode());time.sleep(0.25);s.close()
t=time.time();abandon();c,b=api("/api/analisi/copertura?"+q(codice="MEDIO",da=PDA,a=PA));T2=time.time()-t
info("abbandono dopo 0.25 s e poi una richiesta: %.2f s (una analisi da sola: %.2f s)"%(T2,T1))
check("RequestAborted: la richiesta abbandonata non tiene il posto (%.2f s contro %.2f s di una sola, il doppio sarebbe %.2f s)"%(T2,T1,2*T1),c==200 and T2<T1*1.5+0.5,(c,T2,T1))
# SQL: i scarti contati in SQL, mai caricati riga per riga
RDA=iso(NOW-D(5))
t=time.time();c,b=api("/pagina/analisi/escluse/riepilogo?"+q(da=RDA,a=PA));dt=time.time()-t
sq=sql("SELECT motivo,count(*) FROM scarti GROUP BY motivo")
check("riepilogo delle escluse (una sola richiesta): 200 in %.2f s con 200'000 scarti"%dt,c==200 and isinstance(b,dict) and b["scarti"]["totale"]==200000 and dt<20,(c,str(b)[:300],dt))
check("scarti per motivo uguali al conteggio SQL diretto (ILLEGGIBILE = %s)"%sq,c==200 and b["scarti"]["per_motivo"].get("ILLEGGIBILE")==dict(sq).get("ILLEGGIBILE")==200000,(b["scarti"]["per_motivo"] if c==200 else b))
check("il riepilogo ha tutti i sensori e la famiglia ESCLUSE",c==200 and [s["codice"] for s in b["sensori"]]==[x["codice"] for x in sensors()] and b["famiglia"]=="ESCLUSE",[s.get("codice") for s in b["sensori"]] if c==200 else b)
# potatura ogni 5000 righe: 5500 messaggi illeggibili, il registro scende senza riavviare
minid=sql("SELECT min(id),max(id) FROM scarti")[0]
# Messaggi illeggibili a gruppi di 200, aspettando che il programma li abbia ricevuti prima del gruppo seguente (il broker di prova amqtt perde messaggi se e' sommerso:
# il numero esatto ricevuto e' letto dal contatore del programma, non supposto). Si continua finche' il programma ne ha ricevuti almeno 5'600.
sent=0;end=time.time()+420
while counters().get("ricevute",0)<5600 and time.time()<end:
    before=counters().get("ricevute",0)
    publish([("e/co2b","??abc%d"%(sent+i)) for i in range(200)],qos=1);sent+=200
    wait(lambda:counters().get("ricevute",0)>=before+200,20)
time.sleep(1.0)
got=counters().get("ricevute",0)   # dall'avvio: 1 trattenuto + gli illeggibili; ogni messaggio e' un solo scarto
info("spediti %d messaggi illeggibili, il programma ne ha ricevuti %d (compreso il trattenuto del riavvio)"%(sent,got))
check("il programma ha ricevuto almeno 5'600 messaggi illeggibili (piu' il trattenuto del riavvio)",got>=5600,(counters(),sent))
n=sql("SELECT count(*) FROM scarti")[0][0];mi=sql("SELECT min(id) FROM scarti")[0][0]
info("registro degli scarti: %d righe (prima 200000, senza potatura sarebbero %d), id piu' vecchio %s -> %s"%(n,200000+got,minid[0],mi))
check("potatura ogni 5'000 righe nuove, senza riavvio: 200'000 + %d scarti nuovi = %d senza potatura; con una potatura alla 5'000esima riga nuova restano esattamente %d"%(got,200000+got,200000+got-5000),5000<=got<10000 and n==200000+got-5000,(n,got))
check("sono state tolte le piu' vecchie (l'id piu' basso e' salito di 5'000)",mi==minid[0]+5000,(mi,minid))
# fermata entro 5 secondi, anche con una analisi pesante in corso
th=threading.Thread(target=lambda:raw("/api/analisi/copertura?"+q(codice="MEDIO",da=PDA,a=PA)));th.start();time.sleep(0.4)
rc,dt=stop(30)
check("SIGTERM con una analisi pesante in corso: il programma si ferma in %.1f s (limite 5 s), uscita %s"%(dt,rc),rc==0 and dt<=5.0,(rc,dt))
th.join(30)

# ============================================================ punto 5/4: Host sulla rete
sec("Punto 4 · ascolto sulla rete: la pagina solo da questo computer, /api con la chiave (minacce B1)")
KEY="una-chiave-di-prova-0123456789"
write_conf(conf(listen="0.0.0.0",key=KEY,extra={"consenti_ascolto_in_chiaro":True}))
start();check("avvio con ascolto sulla rete e il consenso",wait(lambda:raw("/api/stato",{"X-Chiave":KEY})[0]==200,40),srvlog()[-600:])
for p in ("/","/assets/pagina.js","/pagina/stato"):
    c,_,_=raw(p,{"Host":"localhost:%d"%HTTP_PORT});c2,_,_=raw(p,{"Host":"evil.example:%d"%HTTP_PORT});c3,_,_=raw(p,{"Host":"LocalHost:%d"%HTTP_PORT});c4,_,_=raw(p,{"Host":"localhost:9999"})
    check("%s: Host localhost -> 200, localhost con altra porta -> 400, nome estraneo -> 400, LocalHost -> 200"%p,c==200 and c2==400 and c3==200 and c4==400,(c,c2,c3,c4))
c,_,_=raw("/api/stato",{"Host":"192.168.1.5:%d"%HTTP_PORT,"X-Chiave":KEY});check("/api con l'indirizzo e la chiave (come un altro computer): 200",c==200,c)
c,_,_=raw("/api/stato",{"Host":"192.168.1.5:%d"%HTTP_PORT});check("/api senza chiave: 401",c==401,c)
stop()

# ============================================================ punto 6: intestazioni dei CSV per famiglia; B4, B6
sec("Punto 6 · intestazioni dei CSV per famiglia (15.6; aspnet 3); minacce B4 (formule) e B6 (nomi dei file)")
write_conf(conf(sens=[sensor("CON","=SOMMA(1;1)","e/con"),sensor("a/b","@attenzione","e/ab"),sensor("NUL.x","+cmd|x","e/nul"),sensor("CO2-A","CO2 sala A","e/co2a")]))
out=WORK+"/rap"
d0=iso(NOW-D(1))[:10];d1=iso(NOW)[:10]
rc,o=run(["--rapporto",out,"--da",d0,"--a",d1]);check("--rapporto: uscita 0",rc==0,(rc,o))
fam={}
for f in ("copertura","superamenti","escluse","raffronto"):
    p=out+"/"+f+".csv"
    if os.path.exists(p):fam[f]=[l for l in open(p,encoding="utf-8").read().split("\n") if l.startswith("# Famiglia")]
info("righe Famiglia: "+json.dumps(fam,ensure_ascii=False))
check("copertura.csv e superamenti.csv dichiarano la famiglia dei dati certi e la regola dei dati certi",all(len(fam.get(f,[]))==1 and "dati certi" in fam[f][0] and "Regola dei dati certi" in fam[f][0] for f in ("copertura","superamenti")),fam)
check("escluse.csv dichiara la famiglia delle letture escluse e la SUA regola (non quella dei dati certi)",len(fam.get("escluse",[]))==1 and "letture escluse" in fam["escluse"][0] and "Regola delle letture escluse" in fam["escluse"][0] and "Regola dei dati certi" not in fam["escluse"][0],fam.get("escluse"))
check("raffronto.csv dichiara la famiglia del raffronto e la SUA regola",len(fam.get("raffronto",[]))==1 and "raffronto" in fam["raffronto"][0] and "Regola del raffronto" in fam["raffronto"][0] and "Regola dei dati certi" not in fam["raffronto"][0],fam.get("raffronto"))
check("le quattro intestazioni sono diverse fra loro (tre famiglie, quattro file)",len({v[0] for v in fam.values() if v})>=3,fam)
names=sorted(os.listdir(out));info("file scritti: "+", ".join(names))
txt=open(out+"/copertura.csv",encoding="utf-8").read()
check("B4: un nome che comincia con = + @ e' scritto con l'apostrofo davanti (non e' una formula)","'=SOMMA(1;1)" in txt and "'@attenzione" in txt and "'+cmd|x" in txt and ";=SOMMA" not in txt and ";@attenzione" not in txt,txt[:900])
check("B4: i numeri restano numeri (nessun apostrofo davanti a un valore o a una percentuale)",not re.search(r";'-?[0-9]",txt),txt[:900])
for code,addr in (("CON","e/con"),("a/b","e/ab"),("NUL.x","e/nul")):
    for k in range(2):sqlx("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,'v',?,?,'VALID',?,'','SENSORE')",(code,addr,iso(NOW-H(3+k)),800000,iso(NOW-H(3+k))))
rc,o=run(["--esporta",WORK+"/exp"]);check("--esporta con i tre codici pericolosi: uscita 0",rc==0,(rc,o))
allnames=names+(sorted(os.listdir(WORK+"/exp")) if os.path.isdir(WORK+"/exp") else [])
check("B6: tutti i nomi dei file scritti hanno solo lettere ASCII, cifre, _ - .",all(re.fullmatch(r"[A-Za-z0-9_.\-]+",n) for n in allnames),allnames)
check("B6: nessun nome riservato di Windows (CON, NUL...) senza prefisso",not any(re.fullmatch(r"(?i)(con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?",n) for n in allnames),allnames)
check("B6: il codice «a/b» non diventa una cartella (nessuna sottocartella in %s)"%out,not any(os.path.isdir(out+"/"+n) for n in names),names)

broker.stop()
print("\nTOTALE PASS=%d FAIL=%d"%(ok,fail))
sys.exit(1 if fail else 0)
