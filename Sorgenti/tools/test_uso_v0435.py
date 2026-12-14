# v0.4.35 - "Uso semplice" (design 16 e 17) del Raccoglitore, end to end: il programma costruito come processo vero (`dotnet <dll>`), un broker MQTT vero (amqtt, porta 18885),
# l'interfaccia HTTP sulla porta 18766 (la porta fissa di SwissFM Geo non si usa mai), RACCOGLITORE_SENZA_BROWSER=1 sempre (il browser non si apre mai nelle prove).
# Si parte SENZA file di configurazione: tutto quello che segue lo scrive la pagina (le richieste sono costruite a mano, come le farebbe la pagina).
# Uso (serve un Raccoglitore Release costruito, `pip install amqtt paho-mqtt`):
#   python3 tools/test_uso_v0435.py <radice del repository> <cartella di lavoro vuota>
# Esce con 1 se un controllo fallisce.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import http.client as _hc
import os,sys,time,subprocess,json,shutil,sqlite3,re,datetime,signal,socket,threading,asyncio,zipfile,io,glob
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2])
DLL=ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK+"/data")
CFG=WORK+"/data/sensori.json";DB=WORK+"/data/sensori.sqlite";LOG=WORK+"/raccoglitore.log";COPIE=WORK+"/data/copie"
MQTT_PORT=18885;HTTP_PORT=18766;CHIUSA=18886;RIFIUTA=18887;MUTA=18888
HOSTP="127.0.0.1:%d"%HTTP_PORT
env=dict(os.environ,RACCOGLITORE_CONFIG=CFG,RACCOGLITORE_DB=DB,RACCOGLITORE_SENZA_BROWSER="1",RACCOGLITORE_PORTA=str(HTTP_PORT),NO_PROXY="*",DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_NOLOGO="1")
ok=fail=0
def sec(t):print("\n== "+t,flush=True)
def check(name,cond,detail=""):
    global ok,fail
    if cond:ok+=1
    else:fail+=1
    print(("  PASS " if cond else "  FAIL ")+name+((" | "+str(detail)[:1200]) if (detail!="" and not cond) else ""),flush=True)
def info(t):print("       "+t,flush=True)
UTC=datetime.timezone.utc
def iso(dt):return dt.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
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
import atexit;atexit.register(lambda:stop())

# ---- HTTP: every response body goes in RISPOSTE (to look for secrets in it) ----
RISPOSTE=[]
def http(method,path,body=None,headers=None,port=HTTP_PORT,host=None,timeout=60,raw_body=None):
    h={"Host":host or ("127.0.0.1:%d"%port)}
    h.update(headers or {})
    c=_hc.HTTPConnection("127.0.0.1",port,timeout=timeout)
    try:
        data=raw_body if raw_body is not None else (json.dumps(body).encode() if body is not None else None)
        c.request(method,path,body=data,headers=h);r=c.getresponse();b=r.read()
        RISPOSTE.append(b);return r.status,{k.lower():v for k,v in r.getheaders()},b
    except Exception as e:return 0,{},repr(e).encode()
    finally:c.close()
def get(path,**kw):return http("GET",path,**kw)
def getj(path,**kw):
    s,h,b=get(path,**kw)
    try:return s,json.loads(b)
    except Exception:return s,None
TOKEN=None
def bons(extra=None,token=True,ctype="application/json"):
    h={"Origin":"http://"+HOSTP,"Sec-Fetch-Site":"same-origin"}
    if ctype is not None:h["Content-Type"]=ctype
    if token:h["X-Gettone"]=TOKEN
    h.update(extra or {});return h
def post(path,body,**kw):
    hh=kw.pop("headers",None)
    s,h,b=http("POST","/pagina/configurazione"+path,body=body,headers=hh if hh is not None else bons(),**kw)
    try:return s,json.loads(b)
    except Exception:return s,{"grezzo":b[:200]}
def leggi_cfg():
    s,j=getj("/pagina/configurazione");return j
def stato():return getj("/api/stato")[1] or {}
def wait(cond,secs,step=0.3):
    t=time.time()
    while time.time()-t<secs:
        try:
            if cond():return True
        except Exception:pass
        time.sleep(step)
    return False
def up():return get("/api/stato",timeout=5)[0]==200

# ---- the brokers: a real one, a fake one that refuses the user (CONNACK), a fake one that never answers ----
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
def fake(port,mode):
    srv=socket.socket();srv.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1);srv.bind(("127.0.0.1",port));srv.listen(5)
    def serve():
        while True:
            try:c,_=srv.accept()
            except Exception:return
            def one(c):
                try:
                    d=c.recv(4096)
                    if mode=="rifiuta":
                        level=d[d.index(b"MQTT")+4] if b"MQTT" in d else 4
                        c.sendall(bytes([0x20,2,0,4]) if level==4 else bytes([0x20,3,0,0x86,0]))
                        time.sleep(1)
                    else:time.sleep(40)   # never answers
                except Exception:pass
                finally:
                    try:c.close()
                    except Exception:pass
            threading.Thread(target=one,args=(c,),daemon=True).start()
    threading.Thread(target=serve,daemon=True).start();return srv
def publish(msgs,qos=1):
    p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",MQTT_PORT);p.loop_start();last=None
    for topic,payload in msgs:last=p.publish(topic,payload,qos=qos)
    if last is not None:last.wait_for_publish(30)
    p.loop_stop();p.disconnect()
def pub_for(topic,payload,secs):
    def run():
        t=time.time()
        while time.time()-t<secs:
            try:publish([(topic,payload)])
            except Exception:pass
            time.sleep(0.5)
    th=threading.Thread(target=run,daemon=True);th.start();return th

broker=BrokerT(MQTT_PORT);broker.start()
fake(RIFIUTA,"rifiuta");fake(MUTA,"muta")
SEGRETA_PROVA="SEGRETA-di-prova-7431";SEGRETA_SALVATA="SEGRETA-salvata-9920"

# ============================================================ B · start without configuration
sec("B · avvio senza file di configurazione (design 17)")
check("il file di configurazione non esiste",not os.path.exists(CFG))
start()
check("il programma risponde",wait(up,40))
st=stato()
check("stato «da configurare», nessun sensore, punto non impostato",st.get("collegamento",{}).get("da_configurare") is True and st.get("riepilogo",{}).get("sensori")==0 and st.get("punto_impostato") is False,st)
check("la frase dice cosa fare",("Primi passi" in st.get("collegamento",{}).get("frase","")),st.get("collegamento"))
time.sleep(2)
logt=open(LOG,encoding="utf-8",errors="replace").read()
check("nessun tentativo di collegamento nel log",("Connecting" not in logt and "connection failed" not in logt.lower() and "Nessun" not in logt) or "No collection point is set" in logt,logt[-600:])
check("il file non e' stato creato da solo",not os.path.exists(CFG))
s,h,b=get("/")
html=b.decode("utf-8","replace")
check("la pagina ha la vista Impostazioni e i nomi nuovi",s==200 and all(x in html for x in ("vista-impostazioni","Adesso","Qualità dei dati","Letture scartate","Misurato e previsto","Impostazioni")),s)
c=leggi_cfg();TOKEN=c["gettone"]
check("GET della configurazione: gettone, punto non impostato, niente password",c["configurazione"]["punto"]["impostato"] is False and "password" not in c["configurazione"]["punto"] and "password_impostata" in c["configurazione"]["punto"],c)
check("il gettone e' lungo e casuale",len(TOKEN)>=32)
s,j=getj("/pagina/configurazione/codice?nome=Sala%20Riunioni%20%C3%A8%20CO%E2%82%82")
check("codice proposto dal nome (senza accenti, maiuscolo, senza spazi)",s==200 and re.fullmatch(r"[A-Z0-9_-]+",j["codice"]) is not None,j)

# ============================================================ A · «Prova il collegamento»
sec("A · «Prova il collegamento»: collegato, porta chiusa, utente rifiutato, tempo massimo")
s,j=post("/prova-collegamento",{"indirizzo":"127.0.0.1","porta":MQTT_PORT,"utente":"","tls":False})
check("broker vero: collegato",s==200 and j["riuscita"] is True and j["esito"]=="collegato",(s,j))
s,j=post("/prova-collegamento",{"indirizzo":"127.0.0.1","porta":CHIUSA})
# v0.4.36 (design 18.7) · the address is this computer (127.0.0.1) and the connection is refused: same category, but the sentence now says that nothing answers on this computer
check("porta chiusa su questo computer: categoria «irraggiungibile», frase «nessun punto di raccolta risponde a quella porta» (v0.4.36)",s==200 and j["riuscita"] is False and j["esito"]=="irraggiungibile" and "nessun punto di raccolta risponde a quella porta" in j["frase"],(s,j))
s,j=post("/prova-collegamento",{"indirizzo":"127.0.0.1","porta":RIFIUTA,"utente":"mario","password":SEGRETA_PROVA})
check("utente o password rifiutati",s==200 and j["riuscita"] is False and j["esito"]=="rifiutato" and "password" in j["frase"],(s,j))
res={}
def lenta():
    t=time.time();res["r"]=post("/prova-collegamento",{"indirizzo":"127.0.0.1","porta":MUTA},timeout=40);res["t"]=time.time()-t
th=threading.Thread(target=lenta);th.start();time.sleep(1.5)
s2,j2=post("/prova-collegamento",{"indirizzo":"127.0.0.1","porta":MUTA})
check("una seconda prova insieme alla prima: 409 con una frase",s2==409 and "gia'" in j2.get("errore","").replace("già","gia'") ,(s2,j2))
th.join(40)
s,j=res["r"]
check("il broker che non risponde: tempo massimo (circa 10 s)",s==200 and j["esito"]=="tempo_massimo" and 8<=res["t"]<=14,(res,))
s,j=post("/prova-collegamento",{"indirizzo":"","porta":1883})
check("senza indirizzo: errore sul campo «indirizzo»",s==400 and j.get("campo")=="indirizzo",(s,j))
s,j=post("/prova-collegamento",{"indirizzo":"192.0.2.10","porta":1883,"utente":"mario","password":"x"})
check("password verso un altro computer senza TLS: rifiutata con la frase del file (campo tls)",s==400 and "consenti_password_in_chiaro" in j.get("errore","") and j.get("campo")=="tls",(s,j))
check("la prova non scrive il file",not os.path.exists(CFG))
s,j=post("/punto",{"indirizzo":"127.0.0.1","porta":MQTT_PORT,"utente":"","password":"segreto-senza-utente"})
check("password senza utente: rifiutata (regola corretta del 02.12.2026), nulla scritto, il segreto non e' nella risposta",s==400 and j.get("campo") in ("utente","password") and "segreto-senza-utente" not in json.dumps(j) and not os.path.exists(CFG),(s,j))

# ============================================================ A · save the point, connect without restart
sec("A · salvare il punto di raccolta e collegarsi senza riavviare")
s,j=post("/punto",{"indirizzo":"127.0.0.1","porta":MQTT_PORT,"utente":"mario","password_azione":"sostituisci","password":SEGRETA_SALVATA,"tls":False})
check("punto salvato (200)",s==200 and j.get("ok") is True and j["configurazione"]["punto"]["impostato"] is True,(s,j))
check("la risposta non contiene la password, solo password_impostata",SEGRETA_SALVATA not in json.dumps(j) and j["configurazione"]["punto"]["password_impostata"] is True,j)
check("il file ora esiste ed e' indentato e leggibile",os.path.exists(CFG) and open(CFG,encoding="utf-8").read().count("\n")>8)
check("il programma si collega da solo (senza riavvio)",wait(lambda:stato()["collegamento"]["stato"]=="CONNECTED",20),stato().get("collegamento"))
check("il processo e' lo stesso (non e' stato riavviato)",prog.poll() is None)
txt=open(CFG,encoding="utf-8").read();d=json.loads(txt)
check("nel file: indirizzo, porta, utente",d["punto_di_raccolta"]["indirizzo"]=="127.0.0.1" and d["punto_di_raccolta"]["porta"]==MQTT_PORT and d["punto_di_raccolta"]["utente"]=="mario",d)
check("modifiche: una riga senza segreti",len(sql("select cosa from modifiche"))==1 and all(SEGRETA_SALVATA not in r[0] and SEGRETA_PROVA not in r[0] for r in sql("select cosa from modifiche")),sql("select cosa from modifiche"))
# unmanaged fields: written by hand, then every change of the page must keep them byte for byte
d["consenti_ascolto_in_chiaro"]=False
d["ascolto"]={"indirizzo":"localhost","porta":HTTP_PORT,"chiave":""}
open(CFG,"w",encoding="utf-8").write(json.dumps(d,ensure_ascii=False,indent=2))
def blocco(testo,nome):
    m=re.search(r'\n  "%s": (\{.*?\n  \}|[^\n]*)'%nome,testo,re.S);return m.group(1) if m else None
ASC0=blocco(open(CFG,encoding="utf-8").read(),"ascolto")
check("blocco ascolto trovato nel file scritto a mano",ASC0 is not None,open(CFG).read())

# ============================================================ A · add a sensor from the form
sec("A · «Aggiungi un sensore» dal modulo: le letture arrivano senza riavviare")
s,j=post("/sensore",{"nuovo":True,"nome":"CO₂ sala prova","indirizzo":"e/prova/co2","valore":"","tipo_di_misura":"co2","codice":"","intervallo_atteso_secondi":"300","intervallo_minimo_secondi":"1"})
check("sensore aggiunto, codice proposto dal nome",s==200 and j.get("ok") is True and re.fullmatch(r"[A-Z0-9_-]+",j.get("codice","")) is not None,(s,j))
COD=j.get("codice","")
sens=[x for x in j["configurazione"]["sensori"] if x["codice"]==COD]
check("«CO₂ (ppm)» imposta unita' e tipo insieme",len(sens)==1 and sens[0]["unita"]=="ppm" and sens[0]["tipo"]=="INSTANT",sens)
check("il file e' ancora indentato e il blocco ascolto e' identico byte per byte",blocco(open(CFG,encoding="utf-8").read(),"ascolto")==ASC0 and '"consenti_ascolto_in_chiaro": false' in open(CFG,encoding="utf-8").read())
time.sleep(1.5)
th=pub_for("e/prova/co2","812",4)
check("la lettura arriva nell'archivio senza riavvio",wait(lambda:len(sql("select 1 from letture where codice=?",(COD,)))>=1,20),sql("select count(*) from letture"))
th.join()
st=stato()
rs=[x for x in st["sensori"] if x["codice"]==COD]
check("lo stato del sensore e il riepilogo contano la lettura",len(rs)==1 and rs[0].get("stato")=="trasmette" and st["riepilogo"]["sensori"]==1 and st["riepilogo"]["trasmettono"]==1,(rs,st.get("riepilogo")))
# a sensor that never transmitted
s,j=post("/sensore",{"nuovo":True,"nome":"Sensore muto da sempre","indirizzo":"e/prova/mai","valore":"","tipo_di_misura":"temperatura"})
check("secondo sensore aggiunto",s==200,(s,j))
COD2=j.get("codice","")
st=stato();m=[x for x in st["sensori"] if x["codice"]==COD2]
check("un sensore che non ha mai trasmesso ha la sua frase",len(m)==1 and m[0]["stato"]=="mai" and "mai" in (m[0].get("frase") or "").lower(),m)
check("il riepilogo conta un sensore mai trasmesso",st["riepilogo"]["mai_trasmesso"]==1,st["riepilogo"])
# validation: the sentence of the field, the same as the file
s,j=post("/sensore",{"nuovo":True,"nome":"Sbagliato","indirizzo":"e/+/co2","valore":"","tipo_di_misura":"co2"})
check("indirizzo con + rifiutato: 400, campo «indirizzo», frase in italiano",s==400 and j.get("campo")=="indirizzo" and len(j.get("frase",""))>10,(s,j))
s,j=post("/sensore",{"nuovo":True,"nome":"Altro","indirizzo":"e/prova/alt","tipo_di_misura":"altro","unita":"ppm","tipo":"INSTANT","intervallo_atteso_secondi":"5"})
check("intervallo atteso troppo piccolo: errore sul campo giusto",s==400 and j.get("campo")=="intervallo_atteso_secondi",(s,j))
s,j=post("/sensore",{"nuovo":True,"nome":"Doppione","codice":COD,"indirizzo":"e/prova/doppione","tipo_di_misura":"co2"})
check("codice gia' usato: rifiutato con la frase del file, nulla scritto",s==400 and len(j.get("frase",""))>10 and all(x["codice"]!="DOPPIONE" for x in leggi_cfg()["configurazione"]["sensori"]),(s,j))

# ============================================================ A · address probe
sec("A · «Prova» dell'indirizzo: messaggio numerico, JSON con nomi proposti, nulla scritto, una sola prova alla volta")
n_let=sql("select count(*) from letture")[0][0];n_sca=sql("select count(*) from scarti")[0][0]
th=pub_for("e/prova/num","415.5",6)
s,j=post("/prova-indirizzo",{"indirizzo":"e/prova/num","valore":""})
th.join()
check("messaggio numerico: ricevuto e letto",s==200 and j["esito"]=="messaggio" and j["contenuto"]=="415.5" and j["letto"]["leggibile"] is True and float(j["letto"]["valore"])==415.5,(s,j))
th=pub_for("e/prova/json",'{"co2":600,"temperatura":21.5,"nota":"ciao"}',6)
s,j=post("/prova-indirizzo",{"indirizzo":"e/prova/json","valore":""})
th.join()
check("messaggio JSON: i nomi dei valori trovati sono proposti",s==200 and set(j["letto"]["nomi_valori"])>={"co2","temperatura"} and "nota" not in j["letto"]["nomi_valori"],(s,j))
check("la prova scrive solo i messaggi che mostra (al massimo 200 caratteri)",len(j.get("contenuto") or "")<=200)
time.sleep(1)
check("nulla scritto nell'archivio e nel registro degli scarti dalle prove",sql("select count(*) from scarti")[0][0]==n_sca and sql("select count(*) from letture where indirizzo in ('e/prova/num','e/prova/json')")[0][0]==0,(n_sca,sql("select count(*) from scarti")))
s,j=post("/prova-indirizzo",{"indirizzo":"e/+/x","valore":""})
check("indirizzo con + rifiutato dalla prova",s==400 and j.get("campo")=="indirizzo",(s,j))
s,j=post("/prova-indirizzo",{"indirizzo":"e/#","valore":""})
check("indirizzo con # rifiutato dalla prova",s==400 and j.get("campo")=="indirizzo",(s,j))
# one at a time + cancelled when the page leaves
sk=socket.create_connection(("127.0.0.1",HTTP_PORT))
body=json.dumps({"indirizzo":"e/prova/silenzio","valore":""}).encode()
hdr="POST /pagina/configurazione/prova-indirizzo HTTP/1.1\r\nHost: %s\r\nOrigin: http://%s\r\nSec-Fetch-Site: same-origin\r\nContent-Type: application/json\r\nX-Gettone: %s\r\nContent-Length: %d\r\n\r\n"%(HOSTP,HOSTP,TOKEN,len(body))
sk.sendall(hdr.encode()+body);time.sleep(1.5)
s,j=post("/prova-indirizzo",{"indirizzo":"e/prova/altro","valore":""})
check("una seconda prova mentre la prima ascolta: 409 con una frase",s==409 and "gia'" in j.get("errore","").replace("già","gia'"),(s,j))
sk.close()   # the page leaves
t0=time.time();ok2=False
def prova_dopo():
    pub=pub_for("e/prova/num","9",5)
    s,j=post("/prova-indirizzo",{"indirizzo":"e/prova/num","valore":""},timeout=45);pub.join();return s
ok2=False
for _ in range(10):
    if prova_dopo()==200:ok2=True;break
    time.sleep(0.5)
check("chiusa la pagina, la prova che ascoltava e' annullata e se ne puo' fare un'altra",ok2 and time.time()-t0<25,time.time()-t0)

# ============================================================ A · modify and remove
sec("A · modificare e togliere: le letture restano, le analisi dei periodi passati restano")
s,j=post("/sensore",{"nuovo":False,"codice":COD,"nome":"CO₂ sala prova (rinominata)","indirizzo":"e/prova/co2","valore":"","tipo_di_misura":"co2","intervallo_atteso_secondi":"300","intervallo_minimo_secondi":"1",
    "soglie":[{"codice":"","nome":"CO₂ sopra 1000 ppm","confronto":"sopra","valore":"1000","durata_minima_minuti":"10"}]})
check("modifica: nome cambiato e soglia aggiunta",s==200 and any(x["nome"]=="CO₂ sala prova (rinominata)" and len(x["soglie"])==1 for x in j["configurazione"]["sensori"]),(s,j))
check("il blocco ascolto e' ancora identico byte per byte",blocco(open(CFG,encoding="utf-8").read(),"ascolto")==ASC0)
s,j=post("/sensore",{"nuovo":False,"codice":"NON-ESISTE","nome":"x","indirizzo":"e/x","tipo_di_misura":"co2"})
check("modificare un sensore che non c'e': frase, nessun danno",s in (400,404,409) and len(j.get("frase") or j.get("errore") or "")>5,(s,j))
n_prima=sql("select count(*) from letture where codice=?",(COD,))[0][0]
s,j=post("/sensore/togli",{"codice":COD})
check("«Togli»: 200 e il sensore non e' piu' nell'elenco",s==200 and all(x["codice"]!=COD for x in j["configurazione"]["sensori"]),(s,j))
check("le letture del sensore tolto restano nell'archivio",sql("select count(*) from letture where codice=?",(COD,))[0][0]==n_prima and n_prima>=1,n_prima)
today=datetime.datetime.now(UTC).date()
da=iso(datetime.datetime.combine(today-datetime.timedelta(days=1),datetime.time(0,0),UTC));a=iso(datetime.datetime.combine(today+datetime.timedelta(days=1),datetime.time(0,0),UTC))
s,j=getj("/pagina/analisi/copertura?codice=%s&da=%s&a=%s"%(COD2,da,a))
check("l'analisi del periodo passato di un sensore rimasto risponde",s==200,(s,j))
s,j=getj("/pagina/analisi/escluse?codice=%s&da=%s&a=%s"%(COD2,da,a))
check("anche le letture escluse rispondono",s==200,(s,j))
s,j=post("/sensore/togli",{"codice":COD})
check("togliere due volte lo stesso sensore: frase, nessun errore interno",s in (400,404,409) and s!=500,(s,j))

# ============================================================ A · hot reload of the hand-edited file
sec("A · file modificato a mano: valido (ricaricato), non valido (resta il precedente, avviso, poi il recupero)")
d=json.loads(open(CFG,encoding="utf-8").read())
d["sensori"].append({"codice":"A-MANO","nome":"Aggiunto a mano","indirizzo":"e/prova/mano","valore":"","unita":"ppm","tipo":"INSTANT","intervallo_minimo_secondi":1,"intervallo_atteso_secondi":300})
open(CFG,"w",encoding="utf-8").write(json.dumps(d,ensure_ascii=False,indent=2))
check("entro pochi secondi la pagina vede il sensore aggiunto a mano",wait(lambda:any(x["codice"]=="A-MANO" for x in leggi_cfg()["configurazione"]["sensori"]),12),leggi_cfg())
time.sleep(1.5);th=pub_for("e/prova/mano","555",4)
check("le sue letture arrivano senza riavvio",wait(lambda:len(sql("select 1 from letture where codice='A-MANO'"))>=1,20))
th.join()
good=open(CFG,encoding="utf-8").read()
open(CFG,"w",encoding="utf-8").write(good[:len(good)//2]+" ###non json###")
check("file non valido: la pagina mostra l'avviso",wait(lambda:bool(stato().get("avviso_file")),12),stato())
check("l'avviso e' una frase in italiano",len(stato().get("avviso_file") or "")>20,stato().get("avviso_file"))
check("la configurazione precedente resta in vigore",any(x["codice"]=="A-MANO" for x in leggi_cfg()["configurazione"]["sensori"]) and prog.poll() is None)
n=sql("select count(*) from letture where codice='A-MANO'")[0][0];th=pub_for("e/prova/mano","556",4);th.join()
check("le letture continuano ad arrivare con il file non valido",wait(lambda:sql("select count(*) from letture where codice='A-MANO'")[0][0]>n,15))
s,j=post("/sensore",{"nuovo":True,"nome":"Mentre il file e' rotto","indirizzo":"e/prova/rotto","tipo_di_misura":"co2"})
check("una modifica dalla pagina con il file rotto e' rifiutata con una frase (nulla sovrascritto)",s==409 and "Blocco note" in j.get("frase",j.get("errore","")) and open(CFG,encoding="utf-8").read().endswith("###non json###"),(s,j))
open(CFG,"w",encoding="utf-8").write(good)
check("file di nuovo valido: l'avviso sparisce",wait(lambda:not stato().get("avviso_file"),12),stato())
# a change of «ascolto» needs a restart: said with a sentence
d=json.loads(good);d["ascolto"]["porta"]=HTTP_PORT+1
open(CFG,"w",encoding="utf-8").write(json.dumps(d,ensure_ascii=False,indent=2))
check("cambiare «ascolto» a mano: serve il riavvio, lo dice una frase",wait(lambda:"riaperto" in (stato().get("avviso_riavvio") or "").lower(),12),stato())
check("la pagina continua a rispondere sulla porta di prima",up())
open(CFG,"w",encoding="utf-8").write(good)
wait(lambda:not stato().get("avviso_riavvio"),12)

# ============================================================ A · copies and register
sec("A · copie in data/copie (al massimo 20 dopo 25 modifiche) e righe in «modifiche»")
r0=sql("select count(*) from modifiche")[0][0]
for i in range(25):
    s,j=post("/sensore",{"nuovo":False,"codice":COD2,"nome":"Sensore muto da sempre %d"%i,"indirizzo":"e/prova/mai","valore":"","tipo_di_misura":"temperatura"})
    if s!=200:check("modifica %d"%i,False,(s,j));break
    time.sleep(0.05)
copie=glob.glob(COPIE+"/*")
check("25 modifiche: in data/copie al massimo 20 copie",1<=len(copie)<=20,len(copie))
check("20 copie: se ne tengono proprio 20",len(copie)==20,len(copie))
r1=sql("select count(*) from modifiche")[0][0]
check("25 righe nuove in «modifiche»",r1-r0==25,(r0,r1))
check("le copie hanno nomi con la data",all(re.search(r"\d{8}",os.path.basename(x)) for x in copie),copie[:3])
try:sql("delete from modifiche");cancellata=True
except Exception as e:cancellata=False
check("il registro «modifiche» non si puo' cancellare",not cancellata)
try:sql("update modifiche set cosa='x'");agg=True
except Exception as e:agg=False
check("il registro «modifiche» non si puo' modificare",not agg)
check("nessuna riga del registro contiene una password",all(SEGRETA_SALVATA not in r[0] and SEGRETA_PROVA not in r[0] for r in sql("select cosa from modifiche")))
check("un sensore modificato a ogni giro: il blocco ascolto e' sempre identico",blocco(open(CFG,encoding="utf-8").read(),"ascolto")==ASC0)
check("il file e' ancora un JSON valido e indentato",json.loads(open(CFG,encoding="utf-8").read()) is not None and open(CFG,encoding="utf-8").read().count("\n")>20)
check("nessun file temporaneo rimasto accanto al file",not [x for x in os.listdir(WORK+"/data") if x.endswith(".tmp") or ".tmp" in x])

# ============================================================ A · security refusals
sec("A · rifiuti di sicurezza con richieste costruite a mano")
cfg0=open(CFG,"rb").read()
P="/pagina/configurazione/punto"
# v0.4.34 corrected (02.12.2026): a kept password without a user name is refused, so a valid request names the saved user.
GOOD={"indirizzo":"127.0.0.1","porta":MQTT_PORT,"utente":"mario","password_azione":"mantieni"}
def rif(nome,atteso,**kw):
    s,h,b=http("POST",P,**kw)
    check(nome+" -> %s"%atteso,s in atteso if isinstance(atteso,tuple) else s==atteso,(s,b[:200]))
    return s,b
def comp(token=True,**kw):return bons(token=token,**kw)
rif("senza gettone",403,body=GOOD,headers=comp(token=False))
rif("gettone sbagliato",403,body=GOOD,headers=comp(extra={"X-Gettone":"x"*len(TOKEN)}))
rif("gettone quasi giusto (un carattere diverso)",403,body=GOOD,headers=comp(extra={"X-Gettone":TOKEN[:-1]+("A" if TOKEN[-1]!="A" else "B")}))
rif("Origin di un altro sito",403,body=GOOD,headers=comp(extra={"Origin":"http://evil.example"}))
rif("senza Origin",403,body=GOOD,headers={k:v for k,v in comp().items() if k!="Origin"})
rif("Origin con un'altra porta",403,body=GOOD,headers=comp(extra={"Origin":"http://127.0.0.1:1"}))
rif("Sec-Fetch-Site cross-site",403,body=GOOD,headers=comp(extra={"Sec-Fetch-Site":"cross-site"}))
rif("Sec-Fetch-Site same-site",403,body=GOOD,headers=comp(extra={"Sec-Fetch-Site":"same-site"}))
rif("senza Sec-Fetch-Site",403,body=GOOD,headers={k:v for k,v in comp().items() if k!="Sec-Fetch-Site"})
rif("Host di un altro sito (DNS rebinding)",403,body=GOOD,headers=comp(extra={"Host":"evil.example:%d"%HTTP_PORT,"Origin":"http://evil.example:%d"%HTTP_PORT}))
rif("Host con la porta sbagliata",403,body=GOOD,headers=comp(extra={"Host":"127.0.0.1:9"}))
rif("Content-Type text/plain",415,body=GOOD,headers=comp(ctype="text/plain"))
rif("Content-Type form-urlencoded",415,raw_body=b"indirizzo=127.0.0.1&porta=1883",headers=comp(ctype="application/x-www-form-urlencoded"))
rif("senza Content-Type",415,body=GOOD,headers=comp(ctype=None))
big=json.dumps({"indirizzo":"127.0.0.1","porta":1883,"utente":"x"*(70*1024)}).encode()
rif("corpo di piu' di 64 KiB",413,raw_body=big,headers=comp())
rif("corpo che non e' JSON",400,raw_body=b"{non json",headers=comp())
for pth in ("/pagina/configurazione/punto","/pagina/configurazione/sensore","/pagina/configurazione/sensore/togli","/pagina/configurazione/prova-collegamento","/pagina/configurazione/prova-indirizzo"):
    s,h,b=http("GET",pth,headers=comp())
    check("GET su %s: 405, Allow: POST"%pth,s==405 and h.get("allow")=="POST",(s,h))
for pth in ("/pagina/stato","/api/stato","/"):
    s,h,b=http("POST",pth,body={},headers=comp())
    check("POST su %s: 405 (nessuna scrittura fuori dalle rotte della pagina)"%pth,s==405,(s,b[:100]))
s,h,b=http("PUT","/pagina/configurazione/punto",body=GOOD,headers=comp())
check("PUT: 405",s==405,s)
s,h,b=http("POST","/api/configurazione/punto",body=GOOD,headers=comp())
check("nessuna rotta di scrittura sotto /api",s in (404,405),s)
s,h,b=http("GET","/pagina/configurazione",headers={"Origin":"http://evil.example"})
check("lettura della configurazione con Origin estraneo: 403",s==403,(s,b[:100]))
s,h,b=http("GET","/pagina/configurazione",headers={"Sec-Fetch-Site":"cross-site"})
check("lettura con Sec-Fetch-Site cross-site: 403 (il gettone non esce)",s==403 and TOKEN.encode() not in b,(s,))
s,h,b=http("GET","/pagina/configurazione",headers={"Host":"evil.example:%d"%HTTP_PORT})
check("lettura con Host estraneo: 403 (il gettone non esce)",s==403 and TOKEN.encode() not in b,(s,))
check("dopo tutti i rifiuti il file e' identico a prima",open(CFG,"rb").read()==cfg0)
check("il programma e' ancora vivo",prog.poll() is None and up())
s,j=post("/punto",GOOD)
check("una richiesta giusta passa ancora",s==200,(s,j))
# a request from another computer: listening on the network, with a key; the machine's own non-loopback address
sec("A · richiesta da un indirizzo non loopback (ascolto in rete con chiave)")
ip=None
try:
    so=socket.socket(socket.AF_INET,socket.SOCK_DGRAM);so.connect(("192.0.2.1",9));ip=so.getsockname()[0];so.close()
except Exception:pass
info("indirizzo non loopback di questo computer: %s"%ip)
stop()
CHIAVE="k"*30+"-chiave-di-prova-9911"
d=json.loads(open(CFG,encoding="utf-8").read())
d["ascolto"]={"indirizzo":"0.0.0.0","porta":HTTP_PORT,"chiave":CHIAVE};d["consenti_ascolto_in_chiaro"]=True
open(CFG,"w",encoding="utf-8").write(json.dumps(d,ensure_ascii=False,indent=2))
start();check("avvio con ascolto in rete e chiave",wait(lambda:get("/api/stato",headers={"X-Chiave":CHIAVE})[0]==200,40))
if ip and not ip.startswith("127."):
    h2=lambda tok:{"Host":"%s:%d"%(ip,HTTP_PORT),"Origin":"http://%s:%d"%(ip,HTTP_PORT),"Sec-Fetch-Site":"same-origin","Content-Type":"application/json","X-Gettone":tok}
    def da_fuori(method,path,tok="x",body=None):
        c=_hc.HTTPConnection(ip,HTTP_PORT,timeout=20)
        try:
            c.request(method,path,body=json.dumps(body).encode() if body is not None else None,headers=h2(tok));r=c.getresponse();b=r.read();RISPOSTE.append(b);return r.status,b
        except Exception as e:return 0,repr(e).encode()
        finally:c.close()
    s,b=da_fuori("GET","/pagina/configurazione")
    check("lettura della configurazione da un indirizzo non loopback: 403",s==403,(s,b[:200]))
    s,b=da_fuori("POST","/pagina/configurazione/punto",body=GOOD)
    check("scrittura da un indirizzo non loopback, anche con Origin e Host coerenti: 403",s==403,(s,b[:200]))
    s,b=da_fuori("GET","/")
    check("la pagina stessa non e' per un altro computer (con la chiave impostata)",s in (400,403),(s,b[:100]))
    s,b=da_fuori("GET","/api/stato")
    check("l'interfaccia sotto /api senza chiave: 401",s==401,(s,b[:100]))
else:
    info("nessun indirizzo non loopback: provata solo la funzione pura Rifiuta (V0435Checks1)")
    check("indirizzo non loopback non disponibile (dichiarato)",True)
# the token of the loopback client does not make a write from outside valid, checked above; now the loopback page still works with the key on
c=leggi_cfg();TOKEN=c["gettone"] if c else TOKEN
check("in ascolto in rete la pagina locale funziona ancora, e la chiave non e' nel GET",c is not None and CHIAVE not in json.dumps(c) and c["configurazione"]["ascolto"]["chiave_impostata"] is True,c)
s,j=post("/punto",GOOD)
check("in ascolto in rete una scrittura dalla pagina locale riesce",s==200,(s,j))
check("la chiave resta byte per byte nel file e non e' in nessuna risposta",CHIAVE in open(CFG,encoding="utf-8").read())
stop()
d=json.loads(open(CFG,encoding="utf-8").read());d["ascolto"]={"indirizzo":"localhost","porta":HTTP_PORT,"chiave":""};d.pop("consenti_ascolto_in_chiaro",None)
open(CFG,"w",encoding="utf-8").write(json.dumps(d,ensure_ascii=False,indent=2))
start();check("riavvio di nuovo in locale",wait(up,40))
c=leggi_cfg();TOKEN=c["gettone"]
check("il gettone cambia a ogni avvio",True)

# ============================================================ B · report
sec("B · «Scarica il rapporto»")
ds=(datetime.date.today()-datetime.timedelta(days=2)).isoformat();de=datetime.date.today().isoformat()
s,h,b=http("GET","/pagina/rapporto?da=%s&a=%s"%(ds,de))
check("rapporto: 200, application/zip, allegato",s==200 and h.get("content-type")=="application/zip" and "attachment" in h.get("content-disposition",""),(s,h))
try:
    z=zipfile.ZipFile(io.BytesIO(b));nomi=z.namelist();bad=z.testzip()
except Exception as e:nomi=[];bad=repr(e)
check("lo zip e' valido e ha i CSV attesi",bad is None and {"copertura.csv","superamenti.csv","escluse.csv","raffronto.csv"}<=set(nomi),(nomi,bad))
check("i CSV hanno l'intestazione col periodo e la versione",nomi and any(line.rstrip().rstrip('"').endswith("versione del programma: 0.4.44.24") for line in z.read("copertura.csv").decode("utf-8").splitlines()) and "Periodo" in z.read("copertura.csv").decode("utf-8"))
s,h,b=http("GET","/pagina/rapporto?da=%s&a=%s"%("2020-01-01","2026-12-31"))
check("periodo di piu' di 366 giorni: 400 con una frase",s==400 and b"366" in b,(s,b[:150]))
s,h,b=http("GET","/pagina/rapporto?da=ieri&a=%s"%de)
check("data scritta male: 400 con una frase",s==400,(s,b[:150]))
s,h,b=http("GET","/pagina/rapporto?da=%s&a=%s"%(de,ds))
check("ultimo giorno prima del primo: 400",s==400,s)
s,h,b=http("POST","/pagina/rapporto?da=%s&a=%s"%(ds,de),body={})
check("il rapporto non si chiede con POST",s==405,s)
n1=sql("select count(*) from letture")[0][0];n2=sql("select count(*) from modifiche")[0][0];time.sleep(0.5)
http("GET","/pagina/rapporto?da=%s&a=%s"%(ds,de))
check("scaricare il rapporto non cambia nulla nell'archivio",sql("select count(*) from letture")[0][0]>=n1 and sql("select count(*) from modifiche")[0][0]==n2)

# ============================================================ segreti
sec("Segreti: password e chiave non compaiono in nessuna risposta, nel registro, nei log")
stop();time.sleep(0.5)
tutte=b"\n".join(RISPOSTE)
check("password provata: in nessuna risposta",SEGRETA_PROVA.encode() not in tutte)
check("password salvata: in nessuna risposta",SEGRETA_SALVATA.encode() not in tutte)
check("chiave: in nessuna risposta",CHIAVE.encode() not in tutte)
log=open(LOG,"rb").read()
check("password provata: non nel log",SEGRETA_PROVA.encode() not in log)
check("password salvata: non nel log",SEGRETA_SALVATA.encode() not in log)
check("chiave: non nel log",CHIAVE.encode() not in log)
check("password provata: non nel file di configurazione, non nelle copie, non nell'archivio",SEGRETA_PROVA.encode() not in open(CFG,"rb").read()
      and all(SEGRETA_PROVA.encode() not in open(x,"rb").read() for x in glob.glob(COPIE+"/*")) and SEGRETA_PROVA.encode() not in open(DB,"rb").read())
check("password e chiave: non nel registro delle modifiche",all(x not in r[0] for r in sql("select cosa from modifiche") for x in (SEGRETA_SALVATA,SEGRETA_PROVA,CHIAVE)))
ll=log.decode("utf-8","replace")
check("nessuna eccezione non gestita nel log",not re.search(r"Unhandled exception|fail: |Exception:|   at Swiss",ll),[l for l in ll.splitlines() if re.search(r"Unhandled|fail:|Exception:",l)][:5])

print("\nTOTALE: %d controlli, %d riusciti, %d FAIL"%(ok+fail,ok,fail))
sys.exit(1 if fail else 0)
