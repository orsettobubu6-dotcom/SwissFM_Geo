# v0.4.43 - gate G00 «Baseline e riproducibilita'» (docs/designs/analisi-telemetria.md, sezione 25), il programma vero come processo (`dotnet <dll>`), un broker MQTT vero
# (amqtt, porta 18885), l'interfaccia HTTP sulla porta 18766, RACCOGLITORE_SENZA_BROWSER=1.
#   Parte 1 · UNA istantanea per rapporto (G00-C05, E11): lo zip della pagina e i file del comando sulla STESSA istantanea sono uguali byte per byte anche se intanto il broker
#             consegna letture (anche mentre il rapporto si fa); un'istantanea nuova le vede; i rifiuti con la frase (formato, altro archivio, archivio con meno letture).
#   Parte 2 · copia di sicurezza mentre il programma gira e scrive (G00-C08): conteggi e impronta logica uguali a quelli dell'archivio nello stesso istante, calcolati QUI
#             da una seconda realizzazione della definizione (Python); il rapporto sulla copia e quello sull'originale con la stessa istantanea sono uguali; rifiuto di sovrascrivere.
#   Parte 3 · ripristino: con l'archivio in uso rifiutato (uscita 4, anche con un'altra configurazione e un'altra porta); a programma spento stesse righe (salvo l'identita', che e' NUOVA)
#             e stessa impronta per tabella; un archivio che esiste non si sostituisce senza --sovrascrivi e prima se ne tiene una copia; il programma riparte sull'archivio ripristinato.
#   Parte 4 · una copia rovinata o senza riferimento si rifiuta (byte cambiato, troncata, riferimento illeggibile o mancante); sensori.json non cambia di un byte in tutta la prova; i sensori
#             finti (prova.*) sono esclusi e il loro archivio, dopo la creazione, ha il file WAL vuoto (O-1: niente 53 MB); la copia non contiene mai letture PROVA-.
#   Parte 5 · il verificatore di pacchetti (tools/verifica_pacchetto.py): un pacchetto buono, uno con un byte cambiato nel contenuto, uno con il CRC rotto, uno senza manifest; voci doppie,
#             nomi che differiscono per le maiuscole, percorsi non sicuri, manifest di un'altra versione o con contenuto arbitrario (ST-1).
#   Parte 6 · l'inventario dei controlli saltati (esce con 1 se ci sono falliti: ST-2) e il filtro dei controlli (ogni controllo escluso stampa SKIP: ST-6); il testo del campo R (ST-7).
# Uso (serve un Raccoglitore Release costruito, `pip install amqtt paho-mqtt`):
#   python3 tools/test_base_v0443.py <radice del repository> <cartella di lavoro vuota>
# Porte 18885 e 18766 libere. Esce con 1 se un controllo fallisce.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import http.client as _hc
import os,sys,time,subprocess,json,shutil,sqlite3,re,datetime,signal,threading,asyncio,zipfile,io,hashlib,urllib.parse
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2])
DLL=ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK+"/data")
DATA=WORK+"/data";CFG=DATA+"/sensori.json";DB=DATA+"/sensori.sqlite";LOG=WORK+"/raccoglitore.log"
MQTT_PORT=18885;HTTP_PORT=18766;HOSTP="127.0.0.1:%d"%HTTP_PORT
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
from zoneinfo import ZoneInfo
ZH=ZoneInfo("Europe/Zurich")
def iso(dt):return dt.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
def H(n):return datetime.timedelta(hours=n)
def sql(db,qq,a=()):
    c=sqlite3.connect("file:"+db+"?mode=ro",uri=True,timeout=60)
    try:return c.execute(qq,a).fetchall()
    finally:c.close()
def sha(path):return hashlib.sha256(open(path,"rb").read()).hexdigest() if os.path.exists(path) else None

logf=open(LOG,"ab");prog=None
def start(e=None):
    global prog
    prog=subprocess.Popen(["dotnet",DLL],env=e or env,cwd=WORK,stdout=logf,stderr=logf,stdin=subprocess.DEVNULL);return prog
def stop(limit=30):
    global prog
    if prog is None or prog.poll() is not None:
        prog=None;return
    prog.send_signal(signal.SIGTERM)
    try:prog.wait(limit)
    except Exception:prog.kill()
    prog=None
def run(args,e=None,timeout=300):
    r=subprocess.run(["dotnet",DLL]+args,env=e or env,cwd=WORK,capture_output=True,text=True,timeout=timeout);return r.returncode,r.stdout+r.stderr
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
def get(path):
    s,h,b=http("GET",path)
    try:return s,json.loads(b)
    except Exception:return s,None
def wait(cond,secs,step=0.3):
    t=time.time()
    while time.time()-t<secs:
        try:
            if cond():return True
        except Exception:pass
        time.sleep(step)
    return False
def up():return http("GET","/pagina/stato",timeout=5)[0]==200
PAGE={"Origin":"http://"+HOSTP,"Sec-Fetch-Site":"same-origin"}
def post(path,body,token):
    h=dict(PAGE);h.update({"Content-Type":"application/json","X-Gettone":token})
    s,hh,b=http("POST",path,body=body,headers=h)
    try:return s,json.loads(b)
    except Exception:return s,{"grezzo":b[:200]}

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

# ---------------- the logical hash, written HERE from the definition of the design (25.3), not copied from the program ----------------
DEFN=[("letture",["id","codice","indirizzo","valore_chiave","osservata_utc","valore_milli","qualita","ricevuta_utc","motivo","ora_fonte"],"id"),
      ("scarti",["id","ricevuto_utc","indirizzo","motivo","contenuto"],"id"),
      ("stime",["codice_co2","osservata_utc","persone"],"codice_co2,osservata_utc"),
      ("cursori",["nome","ultimo_id"],"nome"),
      ("abbonamenti",["indirizzo"],"indirizzo"),
      ("archivio_meta",["chiave","valore"],"chiave"),
      ("modifiche",["id","quando_utc","cosa"],"id")]
def real_text(x):
    """The text of a REAL field (design 25.3, point 2), written here from the rule and not from the program: the shortest decimal digits that read back as the same binary64, positional (no exponent),
    with a point and at least one digit on each side, a minus for negatives and for minus zero."""
    from decimal import Decimal
    t=format(Decimal(repr(float(x))),"f")
    if "." not in t:t+=".0"
    if t.startswith("-.") or t.startswith("."):t=t.replace(".","0.",1)
    return t
def field(v):
    if v is None:return b"N0:"
    if isinstance(v,bool):v=int(v)
    if isinstance(v,int):b=str(v).encode();return b"I"+str(len(b)).encode()+b":"+b
    if isinstance(v,bytes):return b"B"+str(len(v)).encode()+b":"+v
    if isinstance(v,float):b=real_text(v).encode();return b"R"+str(len(b)).encode()+b":"+b
    b=v.encode("utf-8");return b"T"+str(len(b)).encode()+b":"+b
def logical(path):return logical_full(path)[:2]
def logical_full(path):
    c=sqlite3.connect("file:"+path+"?mode=ro",uri=True,timeout=60)
    try:
        lines=["impronta logica v1\n"];counts={};tabs={}
        for name,cols,order in DEFN:
            h=hashlib.sha256();h.update(("tabella %s\n"%name).encode());n=0
            if c.execute("select 1 from sqlite_master where type='table' and name=?",(name,)).fetchone():
                have={r[1] for r in c.execute("pragma table_info(%s)"%name)}
                for row in c.execute("select %s from %s order by %s"%(",".join(k if k in have else "''" for k in cols),name,order)):
                    h.update(b"".join(field(v) for v in row)+b"\n");n+=1
            h.update(("fine %s %d\n"%(name,n)).encode())
            lines.append("%s %d %s\n"%(name,n,h.hexdigest()));counts[name]=n;tabs[name]=h.hexdigest()
        return hashlib.sha256("".join(lines).encode()).hexdigest(),counts,tabs
    finally:c.close()

# ---------------- the sensors, the clock of the test ----------------
NOW=datetime.datetime.now(UTC).replace(microsecond=0)
T0=NOW-H(48)                        # first reading of the counter; one every hour up to NOW-1h (48 readings)
def val(t):return 1000+(t-T0).total_seconds()/3600.0
S_CNT={"codice":"CNT","nome":"Contatore","indirizzo":"t/cnt","valore":"v","unita":"kWh","tipo":"CUMULATIVE","intervallo_minimo_secondi":1,"intervallo_atteso_secondi":3600}
S_TMP={"codice":"TMP","nome":"Temperatura","indirizzo":"t/tmp","valore":"v","unita":"C","tipo":"INSTANT","intervallo_minimo_secondi":1,"intervallo_atteso_secondi":3600}
CONF={"punto_di_raccolta":{"indirizzo":"127.0.0.1","porta":MQTT_PORT,"utente":"","password":"","tls":False,"nome_cliente":"raccoglitore-base-0443"},
      "ascolto":{"indirizzo":"localhost","porta":HTTP_PORT,"chiave":""},"sensori":[S_CNT,S_TMP],"stime_occupanti":[]}
open(CFG,"w",encoding="utf-8").write(json.dumps(CONF,ensure_ascii=False,indent=1))
CFG_SHA=sha(CFG);CFG_STAT=os.stat(CFG).st_mtime_ns
DA=(NOW.astimezone(ZH).date()-datetime.timedelta(days=2)).strftime("%Y-%m-%d");A=NOW.astimezone(ZH).date().strftime("%Y-%m-%d")   # two days back to today: the running day and the running month are in it
def rows():return sql(DB,"select count(*) from letture")[0][0]
def zipfiles(b):
    z=zipfile.ZipFile(io.BytesIO(b));return {n:z.read(n) for n in z.namelist()}

# =====================================================================================================================
sec("Parte 1 · una sola istantanea per rapporto")
broker=BrokerT(MQTT_PORT);broker.start()
start();check("il programma parte e si collega al punto di raccolta",wait(up,60) and wait(lambda:get("/pagina/stato")[1]["collegamento"]["stato"]=="CONNECTED",60))
hist=[msg("t/cnt",T0+H(k),val(T0+H(k))) for k in range(48)]+[msg("t/tmp",T0+H(k),20+0.1*k) for k in range(48)]
publish(hist)
check("le 96 letture di partenza sono nell'archivio",wait(lambda:rows()==96,90),rows())
s,h,b1=http("GET","/pagina/rapporto?da=%s&a=%s"%(DA,A))
S1=h.get("x-istantanea","")
Z1=zipfiles(b1) if s==200 else {}
check("lo zip della pagina: 200, otto file CSV piu' istantanea.json (v0.4.43.1), intestazione X-Istantanea nella forma «identificativo:id_letture:id_scarti@istante»",s==200 and len(Z1)==9 and list(Z1)[-1]=="istantanea.json" and re.fullmatch(r"[0-9a-f-]{36}:96:0:0:[0-9a-f]{16}:[0-9a-f]{16}@\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ",S1) is not None,(s,list(Z1),S1))
check("ogni file dello zip ha la riga «# Istantanea» con quel testo subito dopo «Prodotto il», e «Prodotto il» e' l'istante dell'istantanea",
      all((lambda L:any(L[i].startswith("# Prodotto il: "+S1.split("@")[1]+" (UTC)") and L[i+1].startswith("# Istantanea: "+S1+" (") for i in range(len(L)-1)))(Z1[n].decode("utf-8").split("\n")) for n in Z1 if n.endswith(".csv")),S1)   # v0.4.43.1: istantanea.json is not a CSV; its identity is checked by V04431Checks1 (DET-IDENT)
# letture che arrivano DOPO l'istantanea: una in ritardo dentro il periodo (a meta' fra due orarie: 20.5 ore dopo T0), tre nuove di adesso, e due della temperatura
T_LATE=T0+H(20)+datetime.timedelta(minutes=30)
publish([msg("t/cnt",T_LATE,val(T_LATE)),msg("t/cnt",NOW-datetime.timedelta(minutes=50),val(NOW-datetime.timedelta(minutes=50))),msg("t/tmp",NOW-datetime.timedelta(minutes=40),25.0),msg("t/tmp",NOW-datetime.timedelta(minutes=20),26.0)])
check("le 4 letture in piu' (una in ritardo dentro il periodo, tre nuove) sono nell'archivio: 100",wait(lambda:rows()==100,60),rows())
s,h,b2=http("GET","/pagina/rapporto?da=%s&a=%s&istantanea=%s"%(DA,A,urllib.parse.quote(S1)))
Z2=zipfiles(b2) if s==200 else {}
check("la stessa istantanea chiesta DOPO le nuove letture: 200, la stessa istantanea nell'intestazione e gli stessi otto file, byte per byte",s==200 and h.get("x-istantanea")==S1 and Z2==Z1,(s,h.get("x-istantanea"),[n for n in Z1 if Z2.get(n)!=Z1[n]]))
out=WORK+"/cli";rc,o=run(["--rapporto",out,"--da",DA,"--a",A,"--istantanea",S1])
files_cli={n:open(out+"/"+n,"rb").read() for n in os.listdir(out)} if rc==0 else {}
check("--rapporto --istantanea con il programma acceso: uscita 0, stampa la stessa istantanea, e i file sono uguali a quelli dello zip byte per byte (nessuna tolleranza)",rc==0 and ("Istantanea: "+S1) in o and files_cli==Z1,(rc,o[-300:],[n for n in Z1 if files_cli.get(n)!=Z1[n]]))
s,h,b3=http("GET","/pagina/rapporto?da=%s&a=%s"%(DA,A));Z3=zipfiles(b3)
S3=h.get("x-istantanea","")
check("un'istantanea nuova vede le 4 letture: l'id sale a 100, il contenuto cambia (la copertura e i totali)",S3.split("@")[0].split(":")[1:3]==["100","0"] and S3!=S1 and Z3["totali.csv"]!=Z1["totali.csv"] and Z3["copertura.csv"]!=Z1["copertura.csv"],(S1,S3))
# the value of the late reading and of the new ones: the counter's total of the running month grew by exactly the increments they bring (hand: the late reading adds nothing new
# to the total of the days it sits in; the reading 50 minutes ago extends the series by 1 kWh x 0.17 h... checked as: the total of the day A of the NEW report is larger than the OLD one)
def mese(z):
    l=[x for x in z["totali.csv"].decode().split("\n") if x.startswith("CNT;") and ";mese;" in x];return l[0].split(";") if l else None
m1,m3=mese(Z1),mese(Z3)
check("totali.csv, mese in corso del contatore: il totale dell'istantanea nuova e' maggiore (arrivata una lettura nuova di adesso)",m1 is not None and m3 is not None and float(m3[10])>float(m1[10]),(m1,m3))
# the heart of E11: the readings keep arriving WHILE the reports are made; every report on S1 stays the same
stopw=threading.Event();written=[0];KK=[0]
def writer():
    # one new reading of each sensor about every 0.3 s, each with its own second (the instants never repeat, also across the runs of this function), always in the past of the clock
    p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",MQTT_PORT);p.loop_start()
    base=NOW-datetime.timedelta(minutes=30)
    while not stopw.is_set():
        KK[0]+=1;k=KK[0]
        t=base+datetime.timedelta(seconds=k)
        p.publish("t/tmp",json.dumps({"v":30+0.001*k,"ts":iso(t)}),qos=1).wait_for_publish(10)
        p.publish("t/cnt",json.dumps({"v":val(NOW-H(0))+0.0001*k,"ts":iso(t)}),qos=1).wait_for_publish(10)
        written[0]+=2;time.sleep(0.2)
    p.loop_stop();p.disconnect()
th=threading.Thread(target=writer,daemon=True);th.start()
n0=rows();same=[];
for i in range(8):
    s,h,b=http("GET","/pagina/rapporto?da=%s&a=%s&istantanea=%s"%(DA,A,urllib.parse.quote(S1)));same.append(s==200 and zipfiles(b)==Z1)
    rc,o=run(["--rapporto",WORK+"/cli%d"%i,"--da",DA,"--a",A,"--istantanea",S1]);same.append(rc==0 and {n:open(WORK+"/cli%d/"%i+n,"rb").read() for n in os.listdir(WORK+"/cli%d"%i)}==Z1)
n1=rows();stopw.set();th.join(30)
check("8 zip e 8 comandi sulla stessa istantanea, fatti MENTRE il broker consegna letture di continuo: tutti i 16 uguali a quello di prima",all(same) and len(same)==16,same)
check("e le letture sono arrivate davvero durante la prova (almeno 10 nuove nell'archivio nello stesso tempo)",n1-n0>=10,(n0,n1,written[0]))
# the refusals
s,h,b=http("GET","/pagina/rapporto?da=%s&a=%s&istantanea=pippo"%(DA,A))
check("istantanea che non e' un'istantanea: 400 con la frase che dice la forma",s==400 and "L'istantanea deve avere la forma" in b.decode(),(s,b[:200]))
def snap_of(S,archive=None,cut=None,at=None):
    """A snapshot text made from another one: another archive id, another cut, another instant (the fingerprints stay)."""
    p=S.split("@")[0].split(":")
    if archive is not None:p[0]=archive
    if cut is not None:p[1]=str(cut)
    return ":".join(p)+"@"+(at or S.split("@")[1])
altro=snap_of(S1,archive="00000000-0000-0000-0000-000000000000",cut=5)
s,h,b=http("GET","/pagina/rapporto?da=%s&a=%s&istantanea=%s"%(DA,A,urllib.parse.quote(altro)))
check("istantanea di un altro archivio: 409 con la frase «l'istantanea è di un altro archivio»",s==409 and "L'istantanea è di un altro archivio" in b.decode(),(s,b[:200]))
futura=snap_of(S1,cut=999999)
s,h,b=http("GET","/pagina/rapporto?da=%s&a=%s&istantanea=%s"%(DA,A,urllib.parse.quote(futura)))
check("istantanea con piu' letture di quante ne ha l'archivio: 409 con la frase",s==409 and "più recente di questo archivio" in b.decode(),(s,b[:200]))
shutil.rmtree(WORK+"/cli_no",ignore_errors=True)
rc,o=run(["--rapporto",WORK+"/cli_no","--da",DA,"--a",A,"--istantanea",altro])
check("--rapporto con l'istantanea di un altro archivio: uscita 2, la frase, nessun file scritto",rc==2 and "L'istantanea è di un altro archivio" in o and not os.path.exists(WORK+"/cli_no"),(rc,o))
rc,o=run(["--rapporto",WORK+"/cli_no","--da",DA,"--a",A,"--istantanea","pippo"])
check("--rapporto con un testo che non e' un'istantanea: uscita 2 e la frase",rc==2 and "L'istantanea deve avere la forma" in o and not os.path.exists(WORK+"/cli_no"),(rc,o))
rc,o=run(["--istantanea",S1])
check("--istantanea senza --rapporto: uscita 2 e la frase",rc==2 and "--istantanea si usa insieme a --rapporto" in o,(rc,o))

# =====================================================================================================================
sec("Parte 2 · copia di sicurezza mentre il programma gira e scrive")
stopw=threading.Event()
th=threading.Thread(target=writer,daemon=True);th.start()
time.sleep(1.0)
COPIA=WORK+"/copie/sensori-copia.sqlite"
rc,o=run(["--copia-sicurezza",COPIA])
time.sleep(1.5)   # the writes go on after the copy: the archive must end up with MORE rows than the copy
stopw.set();th.join(30)
check("--copia-sicurezza mentre il broker consegna letture: uscita 0",rc==0 and os.path.exists(COPIA),(rc,o))
ref=json.load(open(COPIA+".verifica.json")) if os.path.exists(COPIA+".verifica.json") else {}
hc,cc=logical(COPIA)
check("l'impronta logica della copia, calcolata QUI da una seconda realizzazione della definizione, e' quella che il programma ha scritto nel riferimento e stampato",hc==ref.get("impronta") and ("impronta logica (impronta logica v1): "+hc) in o,(hc,ref.get("impronta")))
check("i conteggi della copia, per tabella, sono quelli del riferimento e la loro somma e' «righe_totali»; la copia ha le letture fino all'istantanea scritta",{k:v["righe"] for k,v in ref.get("tabelle",{}).items()}==cc and sum(cc.values())==ref.get("righe_totali") and cc["letture"]==int(ref["istantanea"].split(":")[2]) and cc["archivio_meta"]==1,(cc,ref.get("righe_totali"),ref.get("istantanea")))
check("l'archivio dopo la copia ha PIU' righe della copia (le scritture sono andate avanti) e la copia non ne ha di quelle scritte dopo l'istantanea",rows()>cc["letture"] and sql(COPIA.replace("\\","/"),"select max(id) from letture")[0][0]==cc["letture"],(rows(),cc))
check("la copia e' un solo file (nessun -wal, -shm o file parziale accanto) e il riferimento dice il programma e l'impronta del file",sorted(os.listdir(WORK+"/copie"))==["sensori-copia.sqlite","sensori-copia.sqlite.verifica.json"] and ref.get("programma")=="0.4.44.24" and ref.get("file_sha256")==sha(COPIA),sorted(os.listdir(WORK+"/copie")))
rc,o=run(["--verifica-copia",COPIA])
check("--verifica-copia: uscita 0 e la frase dice che dimensione, impronta del file, integrita', conteggi e impronta logica coincidono",rc==0 and "coincidono con quanto registrato" in o,(rc,o))
before=open(COPIA,"rb").read()
rc,o=run(["--copia-sicurezza",COPIA])
check("un file che esiste non si sostituisce senza --sovrascrivi: uscita 1, la frase nomina --sovrascrivi, il file e' uguale a prima",rc==1 and "--sovrascrivi" in o and open(COPIA,"rb").read()==before,(rc,o))
rc,o=run(["--copia-sicurezza",COPIA,"--sovrascrivi"])
check("con --sovrascrivi la copia e' rifatta (uscita 0) e ha almeno le righe di prima",rc==0 and logical(COPIA)[1]["letture"]>=cc["letture"],(rc,o))
# the report on the COPY and the report on the ORIGINAL (which went on writing), on the snapshot of the copy: the same files
ref=json.load(open(COPIA+".verifica.json"))
# the snapshot of the copy as a snapshot a report accepts: the archive id, the cut and the instant of the copy; the lowest discard of the copy (0: none) and the fingerprints of this configuration
_c=ref["istantanea"].split("@");_p=_c[0].split(":")   # copia:ID:letture:scarti@istante
_mn=sql(COPIA,"select coalesce(min(id),0) from scarti")[0][0]
SC=":".join([_p[1],_p[2],_p[3],str(_mn)]+S1.split("@")[0].split(":")[4:6])+"@"+_c[1]
outA=WORK+"/rapA";outB=WORK+"/rapB"
rc1,o1=run(["--rapporto",outA,"--da",DA,"--a",A,"--istantanea",SC])
e2=dict(env,RACCOGLITORE_DB=COPIA)
rc2,o2=run(["--rapporto",outB,"--da",DA,"--a",A,"--istantanea",SC],e2)
fa={n:open(outA+"/"+n,"rb").read() for n in os.listdir(outA)} if rc1==0 else {}
fb={n:open(outB+"/"+n,"rb").read() for n in os.listdir(outB)} if rc2==0 else {}
check("il rapporto dell'originale e quello della COPIA, sulla stessa istantanea (quella della copia), sono uguali byte per byte: la copia e' lo stato dell'archivio a quell'istante",rc1==0 and rc2==0 and fa==fb and len(fa)==9,(rc1,rc2,o1[-200:],o2[-200:],[n for n in fa if fb.get(n)!=fa[n]]))

# =====================================================================================================================
sec("Parte 3 · ripristino")
NUOVO=WORK+"/ripristino/sensori.sqlite";e3=dict(env,RACCOGLITORE_DB=NUOVO)
# the archive IN USE (the one the running program holds): the restore finds the lock on the archive and touches nothing (exit 4)
db_before=sha(DB);rows_before=rows()
rc,o=run(["--ripristina",COPIA,"--sovrascrivi"])
check("con il programma acceso sull'archivio il ripristino e' rifiutato: uscita 4, la frase dice che un altro programma tiene l'archivio, l'archivio non e' toccato e nessuna copia «prima-del-ripristino» e' stata fatta",rc==4 and "tiene aperto l'archivio" in o and rows()>=rows_before and not [f for f in os.listdir(DATA) if "prima-del-ripristino" in f],(rc,o))
# the same with ANOTHER configuration and ANOTHER port (the old test looked at the port of the configuration: SP-5): the lock is on the archive, not on the port
os.makedirs(WORK+"/altra",exist_ok=True)
rc,o=run(["--ripristina",COPIA,"--sovrascrivi"],dict(env,RACCOGLITORE_CONFIG=WORK+"/altra/sensori.json",RACCOGLITORE_PORTA="18889"))
check("lo stesso con un'altra configurazione e un'altra porta: ancora uscita 4 (il blocco e' sull'archivio, non sulla porta della configurazione), nessuna lettura persa",rc==4 and "tiene aperto l'archivio" in o and rows()>=rows_before and not [f for f in os.listdir(DATA) if "prima-del-ripristino" in f],(rc,o))
rc,o=run(["--esporta",WORK+"/esp"]);rc2,o2=run(["--copia-sicurezza",WORK+"/copie/mentre-acceso.sqlite"])
check("una copia di sicurezza e un'esportazione sono invece possibili a programma acceso (leggono soltanto)",rc==0 and rc2==0,(rc,rc2,o,o2))
# a second program on the same archive with another port: it stops (exit 4) and the first one keeps going
e_dup=dict(env,RACCOGLITORE_PORTA="18889");rc,o=run([],dict(e_dup,RACCOGLITORE_CONFIG=WORK+"/altra/sensori.json"),timeout=60)
check("un secondo programma sullo STESSO archivio ma con un'altra porta e un'altra configurazione si ferma subito con uscita 4 e la frase (il primo resta in piedi)",rc==4 and "sta già usando questo archivio" in o and up(),(rc,o[-300:]))
stop();broker.stop()
rc,o=run(["--ripristina",COPIA],e3)
hr,cr=logical(NUOVO) if os.path.exists(NUOVO) else (None,None)
hc2,cc2,tc2=logical_full(COPIA);_hr,_cr,tr_=logical_full(NUOVO) if os.path.exists(NUOVO) else (None,None,{})
check("a programma spento: ripristino in un archivio nuovo, uscita 0; le righe e gli hash di ogni tabella (calcolati qui) sono quelli della copia, tranne archivio_meta, dove cambia solo l'identita'",rc==0 and cr==cc2 and all(tr_[t]==tc2[t] for t in tc2 if t!="archivio_meta") and tr_["archivio_meta"]!=tc2["archivio_meta"],(rc,o[-400:]))
_id=lambda f:sql(f,"select valore from archivio_meta where chiave='archivio_id'")[0][0]
check("l'archivio ripristinato ha un archivio_id NUOVO (diverso da quello della copia e da quello di prima) e il registro dei ripristini ne porta la riga (id di prima, id nuovo)",_id(NUOVO)!=_id(COPIA) and _id(NUOVO)!=S1.split(":")[0] and sql(NUOVO,"select archivio_id_dopo,archivio_id_copia from ripristini")==[(_id(NUOVO),_id(COPIA))],(_id(NUOVO),_id(COPIA)))
check("il ripristino stampa i conteggi per tabella e dice che le righe sono uguali a quelle della copia",rc==0 and "Righe ripristinate, uguali a quelle della copia" in o and "letture: " in o and "Nuova identità dell'archivio" in o,o[-600:])
b_nuovo=open(NUOVO,"rb").read()
rc,o=run(["--ripristina",COPIA],e3)
check("un archivio che esiste non si sostituisce senza --sovrascrivi: uscita 1, la frase nomina --sovrascrivi, l'archivio e' uguale a prima",rc==1 and "--sovrascrivi" in o and open(NUOVO,"rb").read()==b_nuovo,(rc,o))
open(NUOVO+"-wal","wb").write(b"\x37\x7f\x06\x82"+b"\0"*28)   # a journal left behind by the OLD file: it must not meet the new one
rc,o=run(["--ripristina",COPIA,"--sovrascrivi"],e3)
aside=[f for f in os.listdir(WORK+"/ripristino") if ".prima-del-ripristino-" in f]
check("con --sovrascrivi: uscita 0, prima si e' tenuta una copia dell'archivio che c'era (con il suo riferimento), il vecchio -wal non c'e' piu', le righe sono quelle della copia",
      rc==0 and len(aside)==2 and not os.path.exists(NUOVO+"-wal") and logical(NUOVO)[1]==logical(COPIA)[1] and "Copia dell'archivio che c'era" in o,(rc,aside,o[-300:]))
asideDB=[f for f in aside if not f.endswith(".json")][0]
check("la copia dell'archivio che c'era e' la stessa di quello sostituito (stessa impronta logica, e il vecchio -wal non l'ha toccata); il registro dei ripristini ne porta le DUE righe",logical(WORK+"/ripristino/"+asideDB)[0]==hr and len(sql(NUOVO,"select id from ripristini"))==2,asideDB)
# the program starts again on the restored archive and serves its readings
broker=BrokerT(MQTT_PORT);broker.start();start(e3)
check("il programma riparte sull'archivio ripristinato",wait(up,60))
s,j=get("/api/letture?limite=1000&dopo=%d"%(cc["letture"]-1))
check("GET /api/letture dall'archivio ripristinato: la prima lettura dopo «ultima della copia meno una» e' proprio l'ultima riga della copia (il programma serve l'archivio ripristinato con la sua identita' NUOVA, e le letture nuove, arrivate dopo la ripartenza, vengono dopo di lei)",s==200 and len(j["letture"])>=1 and j["letture"][0]["id"]==cc["letture"] and j["archivio_id"]==_id(NUOVO) and j["archivio_id"] not in (ref["archivio_id"],S1.split(":")[0]),(s,j and (j.get("ultimo_id"),[x["id"] for x in j.get("letture",[])][:2],j.get("archivio_id"))))
stop();broker.stop()

# =====================================================================================================================
sec("Parte 4 · copie rovinate, sensori.json, sensori finti")
good=WORK+"/copie/buona.sqlite";rc,o=run(["--copia-sicurezza",good])
check("una copia buona per le prove di rifiuto",rc==0,(rc,o))
def clone(name):
    d=WORK+"/copie/"+name;shutil.copy(good,d);shutil.copy(good+".verifica.json",d+".verifica.json");return d
flip=clone("un-byte.sqlite");bb=bytearray(open(flip,"rb").read());bb[len(bb)//2]^=1;open(flip,"wb").write(bytes(bb))
rc,o=run(["--verifica-copia",flip])
check("un byte cambiato a meta' file: --verifica-copia esce con 1 e dice che non e' piu' quella scritta",rc==1 and "non è più quella che è stata scritta" in o,(rc,o))
RIP=WORK+"/rifiuti/sensori.sqlite";e4=dict(env,RACCOGLITORE_DB=RIP)
rc,o=run(["--ripristina",flip],e4)
check("il ripristino da quella copia: uscita 1, nessun archivio scritto",rc==1 and not os.path.exists(RIP),(rc,o))
tr=clone("troncata.sqlite");open(tr,"wb").write(open(good,"rb").read()[:6000])
rc,o=run(["--verifica-copia",tr]);rc2,o2=run(["--ripristina",tr],e4)
check("una copia troncata: verifica e ripristino escono con 1, niente archivio",rc==1 and rc2==1 and not os.path.exists(RIP),(rc,rc2,o,o2))
nj=clone("riferimento-rotto.sqlite");open(nj+".verifica.json","w").write("{ non e' json")
rc,o=run(["--verifica-copia",nj])
check("un riferimento illeggibile: uscita 1 e la frase",rc==1 and "non è leggibile" in o,(rc,o))
spoglia=WORK+"/copie/senza-riferimento.sqlite";shutil.copy(good,spoglia)
rc,o=run(["--verifica-copia",spoglia])
check("senza file di riferimento: RIFIUTATA, uscita 1 e la frase dice che manca il riferimento (SP-3)",rc==1 and "Manca il file di riferimento" in o,(rc,o))
rc,o=run(["--ripristina",spoglia],e4)
check("e il ripristino da una copia senza riferimento e' rifiutato: uscita 1, nessun archivio scritto",rc==1 and not os.path.exists(RIP),(rc,o))
rc,o=run(["--verifica-copia",WORK+"/copie/non-esiste.sqlite"])
check("una copia che non esiste: uscita 1",rc==1,(rc,o))
rc,o=run(["--copia-sicurezza",WORK+"/copie/x.sqlite","--verifica-copia",good])
check("due operazioni insieme: uscita 2 e la frase",rc==2 and "Una sola operazione" in o,(rc,o))
# the invented sensors: by name, in every direction
rc,o=run(["--copia-sicurezza",WORK+"/copie/prova.copia.sqlite"])
check("una destinazione che comincia con «prova.» e' rifiutata (sensori finti): uscita 1, nessun file",rc==1 and "sensori finti" in o and not os.path.exists(WORK+"/copie/prova.copia.sqlite"),(rc,o))
rc,o=run(["--copia-sicurezza",WORK+"/copie/y.sqlite"],dict(env,RACCOGLITORE_DB=DATA+"/prova.sqlite"))
check("l'archivio dei sensori finti (prova.sqlite) come origine: uscita 1 e la frase",rc==1 and "sensori finti" in o,(rc,o))
rc,o=run(["--ripristina",good],dict(env,RACCOGLITORE_DB=DATA+"/prova.sqlite"))
check("il ripristino sopra prova.sqlite: uscita 1",rc==1 and not os.path.exists(DATA+"/prova.sqlite"),(rc,o))
# the sensori finti: creation, then the size on the disk (O-1)
broker=BrokerT(MQTT_PORT);broker.start();start();check("il programma riparte sull'archivio vero",wait(up,60))
s,h,b=http("GET","/pagina/configurazione",headers=PAGE);token=json.loads(b)["gettone"]
t0=time.time();s,j=post("/pagina/configurazione/sensori-finti/avvia",{},token);dt=time.time()-t0
PDB=DATA+"/prova.sqlite"
check("«Prova con sensori finti»: 200",s==200 and j.get("ok") is True,(s,j))
sz=os.path.getsize(PDB);wal=os.path.getsize(PDB+"-wal") if os.path.exists(PDB+"-wal") else 0
info("creazione dei sensori finti: %.1f s; prova.sqlite %.1f MB, prova.sqlite-wal %.3f MB (totale %.1f MB)"%(dt,sz/1e6,wal/1e6,(sz+wal)/1e6))
check("O-1: dopo la creazione l'archivio finto occupa circa il suo dato e non il doppio: il file WAL e' al piu' 2 MB (con la verifica a fine creazione e' vuoto; poi cresce di pochi KB ogni 5 secondi) e il totale sta sotto i 40 MB",wal<=2*1024*1024 and sz+wal<40*1024*1024,(sz,wal))
rc,o=run(["--copia-sicurezza",WORK+"/copie/z.sqlite"])
check("con i sensori finti attivi la copia dell'archivio vero (--copia-sicurezza) non contiene nessuna lettura finta: nessun codice PROVA- nella copia",rc==0 and not sql(WORK+"/copie/z.sqlite","select 1 from letture where upper(codice) like 'PROVA-%' limit 1"),(rc,o))
check("e il file dei sensori finti e il loro archivio non sono cambiati dalla copia (stesse dimensioni minime: il file esiste ancora)",os.path.exists(PDB),os.listdir(DATA))
s,j=post("/pagina/configurazione/sensori-finti/togli",{"conferma":True},token)
check("«Togli i sensori finti»: 200 e i loro file spariscono",s==200 and not any(f.startswith("prova") for f in os.listdir(DATA)),(s,os.listdir(DATA)))
stop();broker.stop()
check("sensori.json non e' cambiato di un byte (ne' modificato) in tutta la prova: stesso SHA-256 e stessa data di modifica",sha(CFG)==CFG_SHA and os.stat(CFG).st_mtime_ns==CFG_STAT,(sha(CFG),CFG_SHA))
L=open(LOG,encoding="utf-8",errors="replace").read()
check("nessuna eccezione non gestita nel log del programma",not re.search(r"Unhandled exception|fail: |Exception:|   at Swiss",L),[l for l in L.splitlines() if re.search(r"Unhandled|fail:|Exception:",l)][:5])

# =====================================================================================================================
sec("Parte 5 · il verificatore dei pacchetti (G00-C01)")
V=ROOT+"/tools/verifica_pacchetto.py"
def pv(*a):
    a=list(a)
    if a and a[0].endswith(".zip") and "--crea" not in a and "--versione" not in a:a+=["--versione","0.4.43"]   # the manifest of the version being verified is required (ST-1)
    r=subprocess.run([sys.executable,"-I",V]+a,capture_output=True,text=True,timeout=300);return r.returncode,r.stdout+r.stderr
src=WORK+"/sorgenti";os.makedirs(src+"/src/SwissFm.Collector");os.makedirs(src+"/docs")
open(src+"/src/SwissFm.Collector/SwissFm.Collector.csproj","w").write("<Project><PropertyGroup><VersionPrefix>0.4.43</VersionPrefix></PropertyGroup></Project>")
open(src+"/docs/a.txt","w").write("contenuto A\n");open(src+"/docs/b.txt","wb").write(bytes(range(256))*40);open(src+"/MANIFEST_V0434.txt","w").write("un vecchio manifest\n")
os.makedirs(src+"/obj");open(src+"/obj/x.dll","w").write("non entra")
PKG=WORK+"/pacchetto.zip"
rc,o=pv("--crea",src,PKG)
check("--crea: scrive il pacchetto con il suo manifest (MANIFEST_V0443.txt); bin, obj e simili restano fuori",rc==0 and "MANIFEST_V0443.txt" in o and "obj/x.dll" not in zipfile.ZipFile(PKG).namelist() and "MANIFEST_V0443.txt" in zipfile.ZipFile(PKG).namelist(),(rc,o))
rc,o=pv(PKG);m=re.search(r"hash sorgente \(.*\): ([0-9a-f]{64})",o)
# by hand: the source hash is the SHA-256 of the sorted manifest lines «sha256  path\n» (without the manifest itself): worked out here from the files
entries={p:hashlib.sha256(open(src+"/"+p,"rb").read()).hexdigest() for p in ("MANIFEST_V0434.txt","docs/a.txt","docs/b.txt","src/SwissFm.Collector/SwissFm.Collector.csproj")}
atteso=hashlib.sha256("".join("%s  %s\n"%(entries[p],p) for p in sorted(entries)).encode()).hexdigest()
check("un pacchetto buono: uscita 0, i CRC e gli SHA-256 sono verificati, il manifest e' quello del pacchetto, e l'hash sorgente stampato e' quello calcolato qui a mano",rc==0 and "pacchetto verificato" in o and "CRC-32 di tutti i 5 file dello zip: validi" in o and m is not None and m.group(1)==atteso,(rc,o,atteso))
# a byte of a file changed INSIDE the zip, manifest untouched: the SHA-256 differs (the CRC of the zip is rewritten by the writer, so only the manifest can tell)
def riscrivi(dest,cambia):
    zi=zipfile.ZipFile(PKG)
    with zipfile.ZipFile(dest,"w",zipfile.ZIP_DEFLATED) as zo:
        for i in zi.infolist():
            d=zi.read(i.filename);d=cambia(i.filename,d)
            if d is not None:zo.writestr(i.filename,d)
bad1=WORK+"/byte-cambiato.zip";riscrivi(bad1,lambda n,d:d.replace(b"contenuto A",b"contenuto B") if n=="docs/a.txt" else d)
rc,o=pv(bad1)
check("un contenuto cambiato (il manifest no): uscita 1, «SHA-256 diverso» per quel file, nessun hash sorgente",rc==1 and "SHA-256 diverso da quello del manifest: docs/a.txt" in o and "hash sorgente non calcolato" in o and not re.search(r"[0-9a-f]{64}$",o.strip().split("\n")[-2]),(rc,o))
bad2=WORK+"/crc-rotto.zip";raw=bytearray(open(PKG,"rb").read());z=zipfile.ZipFile(PKG);inf=z.getinfo("docs/b.txt");pos=inf.header_offset+30+len(inf.filename)+len(inf.extra)+10;raw[pos]^=0xFF;open(bad2,"wb").write(bytes(raw))
rc,o=pv(bad2)
check("un byte rovinato nei dati compressi dello zip (il CRC non torna): uscita 1 e la frase «CRC non valido»",rc==1 and ("CRC non valido" in o or "non e' uno zip leggibile" in o),(rc,o))
bad3=WORK+"/senza-manifest.zip";riscrivi(bad3,lambda n,d:None if n.startswith("MANIFEST_V0443") else d)
rc,o=pv(bad3)
check("un pacchetto senza il suo manifest: uscita 1 (restano solo i vecchi manifest: nessun elenco di questo pacchetto)",rc==1,(rc,o))
bad4=WORK+"/file-in-piu.zip";shutil.copy(PKG,bad4)
with zipfile.ZipFile(bad4,"a") as zo:zo.writestr("docs/estraneo.txt","non e' nel manifest")
rc,o=pv(bad4)
check("un file nello zip che il manifest non conosce: uscita 1 e la frase",rc==1 and "nello zip ma non nel manifest: docs/estraneo.txt" in o,(rc,o))
bad5=WORK+"/manca-un-file.zip";riscrivi(bad5,lambda n,d:None if n=="docs/b.txt" else d)
rc,o=pv(bad5)
check("un file del manifest che manca nello zip: uscita 1 e la frase",rc==1 and "manca nello zip: docs/b.txt" in o,(rc,o))
open(WORK+"/non-zip.zip","w").write("niente")
rc,o=pv(WORK+"/non-zip.zip")
check("un file che non e' uno zip: uscita 1 e la frase",rc==1 and "non e' uno zip leggibile" in o,(rc,o))
# ---- ST-1 (corrections after the audit): duplicate entries, names that differ by case, unsafe names, the manifest of the version, a manifest with arbitrary content ----
def zip_from(dest,entries,manifest_extra=None,drop_manifest=False):
    """A package made by hand from the files of «src» plus the given extra entries; the manifest of THIS package lists every ordinary file (and «manifest_extra» lines)."""
    items={}
    for root_,d_,fs_ in os.walk(src):
        d_[:]=[x for x in d_ if x not in ("obj","bin")]
        for f_ in fs_:items[os.path.relpath(os.path.join(root_,f_),src).replace(os.sep,"/")]=open(os.path.join(root_,f_),"rb").read()
    items.update({k:v for k,v in entries if not isinstance(k,tuple)} if isinstance(entries,list) else entries)
    lines=["SWISSFM - FILE MANIFEST"]+["%s  %s"%(hashlib.sha256(v).hexdigest(),k) for k,v in sorted(items.items()) if not k.startswith("MANIFEST_V0443")]+(manifest_extra or [])
    with zipfile.ZipFile(dest,"w",zipfile.ZIP_DEFLATED) as zo:
        if not drop_manifest:zo.writestr("MANIFEST_V0443.txt","\n".join(lines)+"\n")
        for k,v in sorted(items.items()):
            if not k.startswith("MANIFEST_V0443"):zo.writestr(k,v)
    return dest
def zip_with_dup(dest,name,first,last):
    """The zip is written with ONE name twice (the first content and the last): Python's writer warns but writes both."""
    import warnings
    zip_from(dest,{})
    with warnings.catch_warnings():
        warnings.simplefilter("ignore")
        with zipfile.ZipFile(dest,"a") as zo:zo.writestr(name,last)
    return dest
good_again=zip_from(WORK+"/ok-a-mano.zip",{})
rc,o=pv(good_again)
check("ST-1 il pacchetto fatto a mano (con il manifest che elenca anche il vecchio MANIFEST_V0434) e' verificato: uscita 0",rc==0 and "pacchetto verificato" in o,(rc,o))
d1=WORK+"/dup.zip";zip_with_dup(d1,"docs/a.txt",b"contenuto A\n",b"contenuto MALIGNO\n")
rc,o=pv(d1)
check("ST-1 una voce ripetuta nello zip (la prima buona, l'ultima no): uscita 1 e la frase «voce ripetuta», nessun hash sorgente",rc==1 and "voce ripetuta nello zip: docs/a.txt" in o and "hash sorgente non calcolato" in o,(rc,o))
d1b=WORK+"/dup-stesso.zip";zip_with_dup(d1b,"docs/a.txt",b"contenuto A\n",b"contenuto A\n")
rc,o=pv(d1b)
check("ST-1 anche una voce ripetuta con lo STESSO contenuto e' rifiutata (un estrattore potrebbe prendere l'altra)",rc==1 and "voce ripetuta" in o,(rc,o))
d2=zip_from(WORK+"/maiuscole.zip",{"docs/Leggimi.md":b"uno\n","docs/LEGGIMI.MD":b"due\n"})
rc,o=pv(d2)
check("ST-1 due nomi che differiscono solo per maiuscole (entrambi nel manifest): uscita 1 e la frase (su Windows uno sovrascrive l'altro)",rc==1 and "differiscono solo per maiuscole" in o,(rc,o))
for nome,voce,attesa in (("zip-slip","../evil.txt","non sicuro"),("assoluto","/etc/evil.txt","non sicuro"),("unita","C:evil.txt","non sicuro"),("punto","./x.txt","non sicuro"),("spazio","docs/x.txt ","non sicuro"),
                         ("barra","docs\\x.txt","non sicuro"),("doppia-barra","docs//x.txt","non sicuro"),("punto-finale","docs/x.txt.","non sicuro"),("due-punti","docs/a:b.txt","non sicuro")):
    dd=WORK+"/nome-%s.zip"%nome;zip_from(dd,{voce:b"x"})
    rc,o=pv(dd)
    check("ST-1 nome «%s» nello zip: uscita 1 e la frase «non sicuro»"%voce,rc==1 and attesa in o and "hash sorgente non calcolato" in o,(rc,o))
dm=zip_from(WORK+"/manifest-fuori.zip",{},manifest_extra=["%s  ../fuori.txt"%("0"*64),"%s  /assoluto.txt"%("0"*64),"%s  ./x.txt"%("0"*64),"%s  docs/y.txt "%("0"*64)])
rc,o=pv(dm)
check("ST-1 righe del manifest fuori dalla radice (../, assoluta, ./, spazio finale): uscita 1 e la frase per ognuna",rc==1 and o.count("percorso non sicuro nel manifest")==4,(rc,o))
dx=zip_from(WORK+"/in-piu-manifest.zip",{"docs/estraneo.txt":b"x"});rc,o=pv(dx)
# a file in the zip that the manifest does not list: add it to the zip only
shutil.copy(PKG,WORK+"/piu.zip")
with zipfile.ZipFile(WORK+"/piu.zip","a") as zo:zo.writestr("MANIFEST_V9999.txt","manifest arbitrario di un'altra versione\n")
rc,o=pv(WORK+"/piu.zip")
check("ST-1 un MANIFEST_V*.txt con contenuto arbitrario aggiunto allo zip e non elencato nel manifest: uscita 1 (prima passava perche' la regola ammetteva ogni MANIFEST_V*.txt)",rc==1 and "nello zip ma non nel manifest: MANIFEST_V9999.txt" in o,(rc,o))
alt=WORK+"/solo-vecchio.zip";riscrivi(alt,lambda n,d:None if n=="MANIFEST_V0443.txt" else d)
rc,o=pv(alt)
check("ST-1 un pacchetto che porta solo il manifest di un'altra versione (MANIFEST_V0434.txt) mentre si verifica la 0.4.43: uscita 1 e la frase «non c'e' il manifest della versione»",rc==1 and "non c'e' il manifest della versione che si verifica (MANIFEST_V0443.txt)" in o,(rc,o))
rc,o=pv(PKG,"--versione","0.4.44")
check("ST-1 lo stesso pacchetto verificato come 0.4.44: uscita 1 (manca MANIFEST_V0444.txt)",rc==1 and "MANIFEST_V0444.txt" in o,(rc,o))
r_=subprocess.run([sys.executable,"-I",V,PKG],capture_output=True,text=True)
check("senza --versione, con un nome di file senza versione e DUE manifest nello zip (quello della versione e un vecchio): uscita 1 e la frase «Indicare --versione» (prima: il piu' alto, in silenzio) (ciclo 2, N-8)",r_.returncode==1 and "Indicare --versione" in r_.stdout and "non se ne sceglie uno in silenzio" in r_.stdout,r_.stdout)
vn=WORK+"/SwissFM_Geo_v0.4.43_SORGENTI.zip";shutil.copy(PKG,vn);r_=subprocess.run([sys.executable,"-I",V,vn],capture_output=True,text=True)
check("con la versione nel nome del file (…_v0.4.43_…) il manifest richiesto e' quello della 0.4.43",r_.returncode==0 and "versione non indicata" not in r_.stdout,r_.stdout)
# ---- cycle 2 (N-8): what an extractor would do with these entries ----
import stat as _st, unicodedata as _ud
def zip_with(dest,specials,old_manifest=True):
    """The good package plus «specials» = [(name or ZipInfo, data, listed in the manifest)]; «old_manifest» False leaves the old MANIFEST_V0434.txt out (then there is ONE manifest)."""
    items={}
    for root_,d_,fs_ in os.walk(src):
        d_[:]=[x for x in d_ if x not in ("obj","bin")]
        for f_ in fs_:
            k=os.path.relpath(os.path.join(root_,f_),src).replace(os.sep,"/")
            if k=="MANIFEST_V0434.txt" and not old_manifest:continue
            items[k]=open(os.path.join(root_,f_),"rb").read()
    lines=["SWISSFM - FILE MANIFEST"]+["%s  %s"%(hashlib.sha256(v).hexdigest(),k) for k,v in sorted(items.items()) if not k.startswith("MANIFEST_V0443")]
    for zi,data,listed in specials:
        if listed:lines.append("%s  %s"%(hashlib.sha256(data).hexdigest(),zi.filename if isinstance(zi,zipfile.ZipInfo) else zi))
    with zipfile.ZipFile(dest,"w",zipfile.ZIP_DEFLATED) as zo:
        zo.writestr("MANIFEST_V0443.txt","\n".join(lines)+"\n")
        for k,v in sorted(items.items()):
            if not k.startswith("MANIFEST_V0443"):zo.writestr(k,v)
        for zi,data,listed in specials:zo.writestr(zi,data)
    return dest
evil=b"echo pwn\n"
zl=zipfile.ZipInfo("docs/link.txt");zl.create_system=3;zl.external_attr=(_st.S_IFLNK|0o777)<<16
rc,o=pv(zip_with(WORK+"/n8-symlink.zip",[(zl,b"/etc/passwd",True)]))
check("N-8 una voce collegamento simbolico elencata nel manifest (link.txt -> /etc/passwd): uscita 1, la frase «collegamento simbolico», nessun hash sorgente",rc==1 and "collegamento simbolico" in o and "hash sorgente non calcolato" in o,(rc,o))
zf=zipfile.ZipInfo("docs/dev.txt");zf.create_system=3;zf.external_attr=(_st.S_IFIFO|0o644)<<16
rc,o=pv(zip_with(WORK+"/n8-fifo.zip",[(zf,b"",True)]))
check("N-8 anche un file speciale (FIFO) e' rifiutato",rc==1 and "né una cartella" in o.replace("ne'","né"),(rc,o))
zr=zipfile.ZipInfo("docs/normale.txt");zr.create_system=3;zr.external_attr=(_st.S_IFREG|0o644)<<16
rc,o=pv(zip_with(WORK+"/n8-regolare.zip",[(zr,evil,True)]))
check("N-8 (controllo) una voce regolare con attributi Unix, elencata: verificato",rc==0 and "pacchetto verificato" in o,(rc,o))
a_=_ud.normalize("NFC","caffè.txt");b_=_ud.normalize("NFD","caffè.txt")
rc,o=pv(zip_with(WORK+"/n8-nfd.zip",[("docs/"+a_,evil,True),("docs/"+b_,evil,True)]))
check("N-8 «caffè.txt» in NFC e in NFD (stessa parola su macOS): uscita 1 e la frase NFC/NFD",rc==1 and "NFC/NFD" in o,(rc,o))
rc,o=pv(zip_with(WORK+"/n8-fd.zip",[("docs/xx",evil,True),("docs/xx/y",evil,True)]))
check("N-8 un file «xx» e un file «xx/y» (un nome è file e cartella): uscita 1 e la frase",rc==1 and "un file e anche una cartella" in o,(rc,o))
for nome in ("CON.txt","nul","COM1.txt","lpt9.log","AUX","prn.","Com3.x.y","COM\u00b9.txt"):
    rc,o=pv(zip_with(WORK+"/n8-res.zip",[("docs/"+nome,evil,True)]))
    check("N-8 il nome riservato di Windows «%s»: uscita 1 e la frase"%nome,rc==1 and ("riservato di Windows" in o or "spazio o punto" in o),(rc,o))
rc,o=pv(zip_with(WORK+"/n8-ok.zip",[("docs/console.txt",evil,True),("docs/connect.txt",evil,True),("docs/COM10.txt",evil,True),("docs/auxiliary.md",evil,True)]))
check("N-8 (controllo) «console.txt», «connect.txt», «COM10.txt», «auxiliary.md» non sono riservati: verificato",rc==0 and "pacchetto verificato" in o,(rc,o))
zd=zipfile.ZipInfo("docs/cartella/")
rc,o=pv(zip_with(WORK+"/n8-dir.zip",[(zd,b"contenuto nascosto",False)]))
check("N-8 una voce di cartella che contiene dati: uscita 1 e la frase",rc==1 and "contiene dati" in o,(rc,o))
one=zip_with(WORK+"/n8-un-manifest.zip",[],old_manifest=False)
r_=subprocess.run([sys.executable,"-I",V,one],capture_output=True,text=True)
check("N-8 senza --versione e con UN solo manifest nello zip: uscita 0 e lo dice (nessuna scelta da fare)",r_.returncode==0 and "un solo manifest" in r_.stdout,r_.stdout)
rc,o=pv()
check("senza argomenti: uscita 2 e l'uso",rc==2 and "Usage" in o,(rc,o))

sec("Parte 6 · l'inventario dei controlli saltati (G00-C04)")
INV=os.path.join(ROOT,"tools","inventario_skip.py") if "ROOT" in globals() else os.path.join(os.path.dirname(os.path.abspath(__file__)),"inventario_skip.py")
def inv(lines):
    f=WORK+"/cc.txt";open(f,"w",encoding="utf-8").write("\n".join(lines)+"\n")
    r=subprocess.run([sys.executable,"-I",INV,f,WORK+"/inv.md"],capture_output=True,text=True)
    return r.returncode,r.stdout+r.stderr,open(WORK+"/inv.md",encoding="utf-8").read() if os.path.exists(WORK+"/inv.md") else ""
G="trusted GeoPackage absent (source-only build)"
# v0.4.43.1 correction 1 (F-1): the class of a skip is a DATUM (tools/roadmap/skip_classificati.json, keyed by the EXACT name): after correction 2 (G-5) the only non-critical one is SK12; SK20 (a name with «: ») is critical
rc,o,md=inv(["PASS x","SKIP REA fuzzy Lugao proposes Lugano: "+G,"TOTAL PASSED=1 FAILED=0 SKIPPED=1"])
check("un saltato NON critico del registro (SK12): uscita 0, zero critici, id, nome intero e motivo intero nella tabella",rc==0 and "critici: **0**" in md and "| SK12 | REA fuzzy Lugao proposes Lugano | "+G in md,(rc,o))
rc,o,md=inv(["PASS x","SKIP Building dossier: idempotent GET and coherent address membership: "+G,"TOTAL PASSED=1 FAILED=0 SKIPPED=1"])
check("SK20 e' CRITICO dalla correzione 2 (nome con «: »): uscita 1, «critici: **1**», id e nome interi nella tabella",rc==1 and "critici: **1**" in md and "| SK20 | Building dossier: idempotent GET and coherent address membership | "+G in md,(rc,o))
rc,o,md=inv(["SKIP Building dossier: EGID, official Casoro 14 and municipal identity: "+G,"TOTAL PASSED=0 FAILED=0 SKIPPED=1"])
check("un saltato CRITICO del registro (SK14): uscita 1, «critici: **1**», nella tabella con il suo id",rc==1 and "critici: **1**" in md and "| SK14 | Building dossier: EGID, official Casoro 14 and municipal identity |" in md,(rc,o))
rc,o,md=inv(["SKIP Building dossier: EGID, official Casoro 14: "+G,"TOTAL PASSED=0 FAILED=0 SKIPPED=1"])
check("un nome TRONCATO (non quello esatto del registro) e' non classificato e quindi bloccante: uscita 1, «critici: **1**»",rc==1 and "critici: **1**" in md and "non_classificato" in md,(rc,o))
rc,o,md=inv(["SKIP A: motivo mai visto","TOTAL PASSED=0 FAILED=0 SKIPPED=1"])
check("un motivo non classificato e' CRITICO: uscita 1",rc==1 and "critici: **1**" in md and "| SI |" in md,(rc,o))
rc,o,md=inv(["SKIP A: "+G,"TOTAL PASSED=0 FAILED=0 SKIPPED=2"])
check("un controllo saltato senza dirlo (il totale dice 2, le righe sono 1): uscita 1 e la frase",rc==1 and "saltato senza dirlo" in o+md,(rc,o))

# ST-2: FAILED above zero is a failure of the inventory too
rc,o,md=inv(["SKIP A: "+G,"TOTAL PASSED=5 FAILED=3 SKIPPED=1","FAIL x: boom"])
check("ST-2 la riga TOTAL con FAILED=3 (e una riga FAIL): uscita 1 e la frase dice che i controlli sono falliti (prima: «saltati 20, critici 0», uscita 0)",rc==1 and "FALLITI" in o and "FALLITI" in md,(rc,o))
rc,o,md=inv(["PASS a","FAIL x: boom","TOTAL PASSED=1 FAILED=0 SKIPPED=0"])
check("ST-2 una riga FAIL con FAILED=0 (output incoerente): uscita 1",rc==1 and "righe FAIL" in o,(rc,o))
rc,o,md=inv(["PASS a","TOTAL PASSED=1 FAILED=0 SKIPPED=0"])
check("ST-2 nessun saltato e nessun fallito: uscita 0",rc==0,(rc,o))
# ST-6: a check left out by SWISSFM_CHECK_FILTER prints a SKIP line, and the inventory calls it critical
CCDLL=ROOT+"/tests/SwissFm.ContractChecks/bin/Release/net10.0/SwissFm.ContractChecks.dll"
r_=subprocess.run(["dotnet",CCDLL],env=dict(env,SWISSFM_CHECK_FILTER="CONTRACT v0.4.43 (ST-7)"),capture_output=True,text=True,cwd=ROOT,timeout=600);cco=r_.stdout+r_.stderr
tot=re.search(r"^TOTAL PASSED=(\d+) FAILED=(\d+) SKIPPED=(\d+)",cco,re.M)
nskip=len(re.findall(r"^SKIP .*: filtro SWISSFM_CHECK_FILTER$",cco,re.M))
check("ST-6 con SWISSFM_CHECK_FILTER ogni controllo escluso stampa una riga «SKIP <nome>: filtro SWISSFM_CHECK_FILTER», e il TOTAL le conta (nessuna scomparsa silenziosa); il controllo scelto e' passato",tot is not None and tot.group(1)=="1" and tot.group(2)=="0" and int(tot.group(3))==nskip and nskip>300,(tot and tot.groups(),nskip))
f_=WORK+"/cc_filtrato.txt";open(f_,"w",encoding="utf-8").write(cco)
r2=subprocess.run([sys.executable,"-I",INV,f_,WORK+"/inv_f.md"],capture_output=True,text=True)
check("ST-6 l'inventario dei saltati, su un'uscita filtrata, esce con 1: i saltati per filtro sono «critici» (un'uscita filtrata non e' un'evidenza)",r2.returncode==1 and "critici" in r2.stdout,(r2.returncode,r2.stdout[:200]))

# ST-7: the text of a REAL field, written here from the rule (shortest decimal digits, positional, a point with a digit on each side)
for x,t in ((1e-05,"0.00001"),(1e22,"10000000000000000000000.0"),(0.1,"0.1"),(5.0,"5.0"),(0.0,"0.0"),(-0.0,"-0.0"),(-2.5,"-2.5"),(123456789.125,"123456789.125"),(100.0,"100.0"),(1.5e-7,"0.00000015"),(0.30000000000000004,"0.30000000000000004")):
    check("ST-7 il testo di R per %r e' «%s» (regola indipendente dal linguaggio, scritta qui)"%(x,t),real_text(x)==t,real_text(x))
# the same rule on a real archive that has a REAL field: the hash of the program and the one written here agree (a column of the archive is made REAL for the test, in a copy)
rdb=WORK+"/reale.sqlite";shutil.copy(WORK+"/copie/buona.sqlite",rdb)
c_=sqlite3.connect(rdb);c_.execute("DROP TRIGGER letture_no_update");c_.execute("UPDATE letture SET valore_milli=valore_milli+0.5 WHERE id<=3");c_.execute("UPDATE letture SET valore_milli=1e-05 WHERE id=4");c_.commit();c_.close()
hh,cc_=logical(rdb)
rc,o=run(["--copia-sicurezza",WORK+"/copie/reale-copia.sqlite"],dict(env,RACCOGLITORE_DB=rdb))
ref_=json.load(open(WORK+"/copie/reale-copia.sqlite.verifica.json")) if rc==0 else {}
check("ST-7 un archivio con campi REAL veri (valore_milli reale in 4 righe): l'impronta che il PROGRAMMA scrive nel riferimento e quella calcolata QUI con la regola scritta qui sono uguali",rc==0 and ref_.get("impronta")==hh and field(0.5)==b"R3:0.5" and field(1e-05)==b"R7:0.00001",(rc,o[-200:],hh,ref_.get("impronta")))

print("\nTOTALE ok=%d FAIL=%d"%(ok,fail))
sys.exit(1 if fail else 0)
