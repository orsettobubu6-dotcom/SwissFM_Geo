# v0.4.36 - "Uso semplice, secondo giro" (docs/designs/analisi-telemetria.md, sezione 18) del Raccoglitore, end to end: il programma costruito come processo vero (`dotnet <dll>`),
# un broker MQTT vero (amqtt, porta 18885), l'interfaccia HTTP sulla porta 18766 (le porte vietate non si usano mai), RACCOGLITORE_SENZA_BROWSER=1 sempre.
# Prova la rotta nuova POST /pagina/configurazione/ascolta-tutto («Ascolta tutto per 30 secondi», 18.4): i rifiuti con richieste costruite a mano (gettone, Origin, Sec-Fetch-Site, Host,
# Content-Type, dimensione, metodo, mai sotto /api, mai da un altro computer), i limiti (30 secondi, al massimo 200 indirizzi e poi «ce ne sono altri», indirizzi di sistema e non
# utilizzabili ignorati, ultimo messaggio di al massimo 200 caratteri), che non scrive NULLA (archivio, registro degli scarti, registro delle modifiche, file, copie), un ascolto alla
# volta (409), l'annullamento quando la pagina chiude la richiesta. Poi: la frase «su questo computer nessun punto di raccolta risponde» (18.7), i tre passi nello stato (18.10),
# il motivo dell'ultima lettura nello stato (18.3) con una lettura vera dopo un riavvio, il contratto GET /api/letture invariato, i segreti.
# Uso (serve un Raccoglitore Release costruito, `pip install amqtt paho-mqtt`):
#   python3 tools/test_uso_v0436.py <radice del repository> <cartella di lavoro vuota>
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
SEGRETA_SALVATA="SEGRETA-salvata-0436-5518";SEGRETA_FINTA="SEGRETA-nella-richiesta-0436"

A="/pagina/configurazione/ascolta-tutto"
def conta():
    return (sql("select count(*) from letture")[0][0],sql("select count(*) from scarti")[0][0],sql("select count(*) from modifiche")[0][0])
def passi():return stato().get("primi_passi")

# ============================================================ 0 · start without configuration
sec("0 · avvio senza configurazione: i tre passi nello stato (18.10), «Ascolta tutto» senza punto di raccolta")
check("il file di configurazione non esiste",not os.path.exists(CFG))
start()
check("il programma risponde",wait(up,40))
c=leggi_cfg();TOKEN=c["gettone"]
check("versione 0.4.44.24",stato().get("versione")=="0.4.44.24",stato().get("versione"))
check("18.10 nulla impostato: passo 1 in corso",passi()=={"punto":False,"sensore":False,"lettura":False,"in_corso":1},passi())
s,j=post("/ascolta-tutto",{})
check("18.4 senza punto di raccolta: 400 con una frase che dice cosa fare, nessun file creato",s==400 and "punto di raccolta" in j.get("frase","") and not os.path.exists(CFG),(s,j))

# ============================================================ 18.7
sec("18.7 · la prova di questo computer con la porta chiusa: la frase dice che nessuno risponde e che serve un punto di raccolta (Mosquitto)")
for h in ("localhost","127.0.0.1"):
    s,j=post("/prova-collegamento",{"indirizzo":h,"porta":CHIUSA})
    check("%s, porta chiusa: «Su questo computer nessun punto di raccolta risponde a quella porta», installare e avviare, Mosquitto"%h,
          s==200 and j["riuscita"] is False and j["esito"]=="irraggiungibile" and "Su questo computer nessun punto di raccolta risponde a quella porta" in j["frase"] and "installare e avviare" in j["frase"] and "Mosquitto" in j["frase"],(s,j))
    check("%s: solo testo, nessun collegamento esterno e nessun indirizzo nella frase"%h,"http" not in j.get("frase","") and "www." not in j.get("frase","") and h not in j.get("frase","") and str(CHIUSA) not in j.get("frase",""),j)
s,j=post("/prova-collegamento",{"indirizzo":"127.0.0.2","porta":CHIUSA})
check("un indirizzo che non e' il nome di questo computer (127.0.0.2) tiene la frase della 0.4.35 («non raggiungibile»)",s==200 and j["esito"]=="irraggiungibile" and "raggiungibile" in j["frase"] and "Su questo computer" not in j["frase"],(s,j))
s,j=post("/prova-collegamento",{"indirizzo":"localhost","porta":MQTT_PORT})
check("localhost con il broker vero: collegato",s==200 and j["riuscita"] is True,(s,j))
check("le prove non scrivono il file",not os.path.exists(CFG))

# ============================================================ save the point (with a password, to see that it never comes back)
sec("Il punto di raccolta salvato (con utente e password)")
s,j=post("/punto",{"indirizzo":"localhost","porta":MQTT_PORT,"utente":"mario","password_azione":"sostituisci","password":SEGRETA_SALVATA,"tls":False})
check("punto salvato",s==200 and j["configurazione"]["punto"]["impostato"] is True,(s,j))
check("il programma si collega da solo",wait(lambda:stato()["collegamento"]["stato"]=="CONNECTED",20),stato().get("collegamento"))
check("18.10 punto impostato, nessun sensore: passo 2 in corso",passi()=={"punto":True,"sensore":False,"lettura":False,"in_corso":2},passi())

# ============================================================ refusals
sec("18.4 · rifiuti di sicurezza sulla rotta nuova, con richieste costruite a mano (le stesse protezioni delle altre cinque)")
cfg0=open(CFG,"rb").read();n0=conta()
def rif(nome,atteso,**kw):
    t=time.time();s,h,b=http("POST",A,**kw)
    check(nome+" -> %s, subito (nessun ascolto e' partito)"%atteso,s==atteso and time.time()-t<3,(s,b[:200],time.time()-t))
    return s,b
def comp(token=True,**kw):return bons(token=token,**kw)
rif("senza gettone",403,body={},headers=comp(token=False))
rif("gettone sbagliato",403,body={},headers=comp(extra={"X-Gettone":"x"*len(TOKEN)}))
rif("gettone quasi giusto (un carattere diverso)",403,body={},headers=comp(extra={"X-Gettone":TOKEN[:-1]+("A" if TOKEN[-1]!="A" else "B")}))
rif("Origin di un altro sito",403,body={},headers=comp(extra={"Origin":"http://evil.example"}))
rif("senza Origin",403,body={},headers={k:v for k,v in comp().items() if k!="Origin"})
rif("Origin con un'altra porta",403,body={},headers=comp(extra={"Origin":"http://127.0.0.1:1"}))
rif("Sec-Fetch-Site cross-site",403,body={},headers=comp(extra={"Sec-Fetch-Site":"cross-site"}))
rif("Sec-Fetch-Site same-site",403,body={},headers=comp(extra={"Sec-Fetch-Site":"same-site"}))
rif("senza Sec-Fetch-Site",403,body={},headers={k:v for k,v in comp().items() if k!="Sec-Fetch-Site"})
rif("Host di un altro sito (DNS rebinding)",403,body={},headers=comp(extra={"Host":"evil.example:%d"%HTTP_PORT,"Origin":"http://evil.example:%d"%HTTP_PORT}))
rif("Host con la porta sbagliata",403,body={},headers=comp(extra={"Host":"127.0.0.1:9"}))
rif("Content-Type text/plain",415,body={},headers=comp(ctype="text/plain"))
rif("Content-Type form-urlencoded",415,raw_body=b"x=1",headers=comp(ctype="application/x-www-form-urlencoded"))
rif("senza Content-Type",415,body={},headers=comp(ctype=None))
rif("corpo di piu' di 64 KiB",413,raw_body=json.dumps({"x":"x"*(70*1024)}).encode(),headers=comp())
rif("corpo che non e' JSON",400,raw_body=b"{non json",headers=comp())
rif("corpo JSON che non e' un blocco",400,raw_body=b"[1,2]",headers=comp())
s,h,b=http("GET",A,headers=comp())
check("GET: 405, Allow: POST (nessuna GET fa partire un ascolto)",s==405 and h.get("allow")=="POST",(s,h))
for m in ("PUT","DELETE","PATCH"):
    s,h,b=http(m,A,body={},headers=comp());check("%s: 405"%m,s==405,s)
for pth in ("/api/configurazione/ascolta-tutto","/api/ascolta-tutto","/api/pagina/configurazione/ascolta-tutto"):
    s,h,b=http("POST",pth,body={},headers=comp());check("POST %s: mai sotto /api (404 o 405)"%pth,s in (404,405),s)
check("dopo tutti i rifiuti: file identico, nulla nell'archivio e nei registri",open(CFG,"rb").read()==cfg0 and conta()==n0,(conta(),n0))
th=pub_for("e/prova/num","7",5)
t=time.time();s,j=post("/prova-indirizzo",{"indirizzo":"e/prova/num","valore":""});th.join()
check("nessun rifiuto ha lasciato un ascolto acceso: «Prova» risponde subito (non 409)",s==200 and j.get("esito")=="messaggio" and time.time()-t<8,(s,j,time.time()-t))

# ============================================================ the listening itself
sec("18.4 · l'ascolto vero: 30 secondi, l'elenco, i limiti (200 indirizzi), nulla scritto, uno alla volta")
publish([("e/ritenuto","41.5")],qos=1)   # placeholder so that the publisher below is not the first client
pr=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);pr.connect("127.0.0.1",MQTT_PORT);pr.loop_start()
pr.publish("e/ritenuto","42.5",qos=1,retain=True).wait_for_publish(10);pr.loop_stop();pr.disconnect()
LUNGO="L"*500;ENORME="9"*6000
fine_pub=threading.Event()
def pubblica():
    p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",MQTT_PORT);p.loop_start()
    time.sleep(3)   # the listening has started
    giro=0
    while not fine_pub.is_set() and giro<40:
        p.publish("e/uno","%d"%(400+giro),qos=0)
        p.publish("e/json",json.dumps({"co2":600+giro,"temperatura":21.5,"nota":"ciao"}),qos=0)
        if giro==0:
            p.publish("e/lungo",LUNGO,qos=0);p.publish("e/enorme",ENORME,qos=0);p.publish("e/controllo","riga1\nriga2\x07fine",qos=0)
            p.publish("con spazio/x","1",qos=0);p.publish("e/"+"t"*230,"1",qos=0)
            # an address of the system («$…»): from a client of its own, because this broker closes the connection of whoever publishes on one (MQTT-4.7.2-1); the rule that
            # ignores them is tried without a network in V0436Checks1
            try:
                q=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);q.connect("127.0.0.1",MQTT_PORT);q.loop_start();q.publish("$prova/sistema","1",qos=0);time.sleep(0.3);q.loop_stop();q.disconnect()
            except Exception:pass
        if giro==2:
            for k in range(230):p.publish("m/%03d"%k,"%d"%k,qos=0)   # more than 200 different addresses
        giro+=1;time.sleep(0.5)
    p.loop_stop();p.disconnect()
n1=conta();cfg1=open(CFG,"rb").read();copie1=sorted(os.listdir(COPIE)) if os.path.isdir(COPIE) else [];db1=os.path.getsize(DB)
tp=threading.Thread(target=pubblica,daemon=True);tp.start()
res={}
def ascolta():
    t=time.time()
    # the request tries to name another collection point and a password: they must be ignored (only the SAVED point is used)
    res["r"]=post("/ascolta-tutto",{"indirizzo":"127.0.0.1","porta":RIFIUTA,"utente":"altro","password":SEGRETA_FINTA,"secondi":1},timeout=60);res["t"]=time.time()-t
ta=threading.Thread(target=ascolta);ta.start();time.sleep(1.5)
s2,j2=post("/ascolta-tutto",{})
check("un secondo «Ascolta tutto» mentre il primo ascolta: 409 con una frase",s2==409 and "già in corso" in j2.get("errore",""),(s2,j2))
s3,j3=post("/prova-indirizzo",{"indirizzo":"e/uno","valore":""})
check("anche «Prova» dell'indirizzo mentre «Ascolta tutto» ascolta: 409 (un ascolto alla volta)",s3==409 and "già in corso" in j3.get("errore",""),(s3,j3))
ta.join(70);fine_pub.set();tp.join(10)
s,j=res.get("r",(0,{}))
check("risposta 200 con l'elenco",s==200 and j.get("esito")=="elenco",(s,str(j)[:300]))
check("dura 30 secondi (misurati: %.1f), non il «secondi: 1» scritto nella richiesta"%res.get("t",0),29<=res.get("t",0)<=36 and j.get("secondi")==30,res.get("t"))
ind=j.get("indirizzi",[]);per={x["indirizzo"]:x for x in ind}
check("al massimo 200 indirizzi nell'elenco (ne hanno trasmesso piu' di 230): esattamente 200",len(ind)==200 and j.get("massimo")==200,len(ind))
check("e dice che ce ne sono altri (campo e frase)",j.get("altri") is True and "Ce ne sono altri" in j.get("frase","") and "200" in j.get("frase",""),j.get("frase"))
check("l'elenco e' in ordine alfabetico e senza doppioni",[x["indirizzo"] for x in ind]==sorted(per) and len(per)==200)
check("nessun indirizzo di sistema («$…») e nessun indirizzo non utilizzabile (spazi, piu' di 200 caratteri) nell'elenco",not any(a.startswith("$") or " " in a or len(a)>200 for a in per),[a for a in per if a.startswith("$") or " " in a or len(a)>200][:3])
check("gli indirizzi ignorati sono contati a parte",j.get("ignorati",0)>=2,j.get("ignorati"))
check("i primi indirizzi sentiti ci sono tutti (e/uno, e/json, e/lungo, e/enorme, e/controllo, e/ritenuto)",all(k in per for k in ("e/uno","e/json","e/lungo","e/enorme","e/controllo","e/ritenuto")),sorted(per)[:8])
u=per.get("e/uno",{});check("e/uno: numero di messaggi contato (almeno 20), ultimo messaggio un numero letto con la regola di «Prova»",u.get("messaggi",0)>=20 and u.get("letto",{}).get("leggibile") is True and 400<=float(u["letto"]["valore"])<=440 and u.get("contenuto")==u["letto"]["valore"],u)
jj=per.get("e/json",{});check("e/json: i nomi dei valori proposti (co2, temperatura; non «nota») e il tipo di misura proposto per ciascuno",set(jj.get("letto",{}).get("nomi_valori",[]))=={"co2","temperatura"} and jj.get("tipi_proposti")=={"co2":"co2","temperatura":"temperatura"} and jj.get("tipo_proposto") is None,jj)
check("ogni ultimo messaggio mostrato ha al massimo 200 caratteri",all(len(x.get("contenuto") or "")<=200 for x in ind),max(len(x.get("contenuto") or "") for x in ind) if ind else None)
lg=per.get("e/lungo",{});check("e/lungo (500 caratteri): accorciato a 200",len(lg.get("contenuto",""))==200 and set(lg["contenuto"])=={"L"},lg)
en=per.get("e/enorme",{});check("e/enorme (6000 byte): mostrato accorciato e dichiarato «troppo lungo», non letto",len(en.get("contenuto",""))<=200 and en.get("letto",{}).get("leggibile") is False and "troppo lungo" in en.get("letto",{}).get("frase",""),en)
co=per.get("e/controllo",{});check("e/controllo: i caratteri di controllo non arrivano alla pagina",co.get("contenuto") is not None and not any(ord(ch)<32 for ch in co["contenuto"]),co)
ri=per.get("e/ritenuto",{});check("e/ritenuto: il messaggio conservato dal punto di raccolta e' dichiarato come tale",ri.get("ritenuto") is True and "conservato" in ri.get("frase","") and ri.get("contenuto")=="42.5",ri)
check("la richiesta non puo' scegliere il punto di raccolta: ha ascoltato quello SALVATO (l'altro avrebbe rifiutato)",s==200 and j.get("esito")=="elenco")
time.sleep(1.5)
check("NULLA scritto: letture, registro degli scarti e registro delle modifiche hanno gli stessi numeri di prima",conta()==n1,(n1,conta()))
check("NULLA scritto: il file di configurazione e' identico byte per byte e non ci sono copie nuove",open(CFG,"rb").read()==cfg1 and (sorted(os.listdir(COPIE)) if os.path.isdir(COPIE) else [])==copie1)
check("NULLA scritto: nessun indirizzo sentito e' finito nell'archivio",sql("select count(*) from letture")[0][0]==n1[0] and sql("select count(*) from scarti where indirizzo like 'm/%' or indirizzo like 'e/%'")[0][0]==sql("select count(*) from scarti where indirizzo='e/prova/num'")[0][0])
check("il programma e' ancora collegato con il suo collegamento di sempre (non e' stato disturbato)",stato()["collegamento"]["stato"]=="CONNECTED" and prog.poll() is None,stato().get("collegamento"))
check("la password salvata e quella scritta nella richiesta non sono nella risposta",SEGRETA_SALVATA not in json.dumps(j) and SEGRETA_FINTA not in json.dumps(j))

# ============================================================ cancel
sec("18.4 · annullare: la pagina chiude la richiesta e l'ascolto si ferma subito")
sk=socket.create_connection(("127.0.0.1",HTTP_PORT))
bodyb=b"{}"
hdr="POST %s HTTP/1.1\r\nHost: %s\r\nOrigin: http://%s\r\nSec-Fetch-Site: same-origin\r\nContent-Type: application/json\r\nX-Gettone: %s\r\nContent-Length: %d\r\n\r\n"%(A,HOSTP,HOSTP,TOKEN,len(bodyb))
sk.sendall(hdr.encode()+bodyb);time.sleep(2)
s,j=post("/ascolta-tutto",{})
check("mentre ascolta: 409",s==409,(s,j))
sk.close();t0=time.time();libero=False
for _ in range(12):
    th=pub_for("e/prova/num","9",3);s,j=post("/prova-indirizzo",{"indirizzo":"e/prova/num","valore":""},timeout=45);th.join()
    if s==200:libero=True;break
    time.sleep(0.5)
check("chiusa la richiesta, l'ascolto e' annullato e il posto e' libero in pochi secondi (%.1f s, non 30)"%(time.time()-t0),libero and time.time()-t0<12,time.time()-t0)
check("anche l'annullamento non ha scritto nulla",conta()==n1 and open(CFG,"rb").read()==cfg1,(n1,conta()))

# ============================================================ nobody transmits / not connected
sec("18.4 · il punto di raccolta salvato non risponde: «Ascolta tutto» lo dice subito, con la frase di 18.7")
s,j=post("/punto",{"indirizzo":"localhost","porta":CHIUSA,"utente":"mario","password_azione":"mantieni"})
check("punto salvato con la porta chiusa (come «Salva lo stesso»: la validazione del programma non cambia)",s==200,(s,j))
t=time.time();s,j=post("/ascolta-tutto",{})
check("risposta in pochi secondi: non collegato, «Su questo computer nessun punto di raccolta risponde…», elenco vuoto",s==200 and j.get("esito")=="non_collegato" and "Su questo computer nessun punto di raccolta risponde" in j.get("frase","") and j.get("indirizzi")==[] and time.time()-t<8,(s,j,time.time()-t))
s,j=post("/punto",{"indirizzo":"localhost","porta":CHIUSA,"utente":"","password_azione":"mantieni"})
check("la validazione del programma non cambia: password salvata senza utente rifiutata (400), nulla scritto",s==400 and j.get("campo") in ("utente","password"),(s,j))
s,j=post("/punto",{"indirizzo":"localhost","porta":MQTT_PORT,"utente":"mario","password_azione":"mantieni"})
check("punto rimesso sul broker vero",s==200 and wait(lambda:stato()["collegamento"]["stato"]=="CONNECTED",30),(s,stato().get("collegamento")))

# ============================================================ steps and the reason of the last reading
sec("18.10 e 18.3 · i passi e il motivo dell'ultima lettura nello stato, con letture vere")
s,j=post("/sensore",{"nuovo":True,"nome":"CO₂ sala prova","indirizzo":"e/uno","valore":"","tipo_di_misura":"co2","intervallo_minimo_secondi":"1"})
check("sensore aggiunto",s==200,(s,j));COD=j.get("codice","")
check("18.10 un sensore che non ha mai trasmesso: passi 1 e 2 fatti, passo 3 in attesa",passi()=={"punto":True,"sensore":True,"lettura":False,"in_corso":3},passi())
time.sleep(31)   # away from the connection: the next reading has a certain time
th=pub_for("e/uno","812",3)
check("la lettura arriva",wait(lambda:len(sql("select 1 from letture where codice=?",(COD,)))>=1,20));th.join()
check("18.10 con una lettura: tutti fatti, nessun passo in corso",passi()=={"punto":True,"sensore":True,"lettura":True,"in_corso":0},passi())
u=[x for x in stato()["sensori"] if x["codice"]==COD][0]["ultima"]
check("18.3 l'ultima lettura valida ha il motivo vuoto nello stato",u["qualita"]=="VALID" and u.get("motivo")=="",u)
s,j=post("/sensore",{"nuovo":True,"nome":"Mai","indirizzo":"e/mai","valore":"","tipo_di_misura":"temperatura"})
p=passi();r=stato()["riepilogo"]
check("18.10 lo stato della schermata 06 (uno trasmette, uno mai): passi 2 e 3 FATTI, riepilogo 1 + 1",p=={"punto":True,"sensore":True,"lettura":True,"in_corso":0} and r["trasmettono"]==1 and r["mai_trasmesso"]==1,(p,r))
s,st2=getj("/pagina/stato")
check("lo stato per la pagina ha gli stessi campi (primi_passi, motivo)",s==200 and st2.get("primi_passi")==p and "motivo" in [x for x in st2["sensori"] if x["codice"]==COD][0]["ultima"])
stop();time.sleep(1.5);start();check("riavvio",wait(up,40))
c=leggi_cfg();TOKEN=c["gettone"]
wait(lambda:stato()["collegamento"]["stato"]=="CONNECTED",20)
th=pub_for("e/uno","813",4)
ok_m=wait(lambda:[x for x in stato()["sensori"] if x["codice"]==COD][0]["ultima"].get("motivo")=="ORA_INCERTA",20);th.join()
u=[x for x in stato()["sensori"] if x["codice"]==COD][0]["ultima"]
check("18.3 la prima lettura dopo il riavvio (subito dopo il collegamento, senza l'ora del sensore): «da verificare» con motivo ORA_INCERTA nello stato",ok_m and u["qualita"]=="SUSPECT" and u["motivo"]=="ORA_INCERTA",u)
s,j=getj("/api/letture?limite=3")
check("il contratto GET /api/letture e' invariato (stessi nomi, stesso ordine)",s==200 and list(j.keys())==["letture","ultimo_id","altre","archivio_id"] and list(j["letture"][0].keys())==["id","indirizzo","valore_chiave","osservata_utc","valore","qualita","motivo","ora_fonte"],j if s!=200 else (list(j.keys()),list(j["letture"][0].keys())))
s,h,b=get("/")
check("la pagina servita dice le cose nuove: script e fogli propri, nessun codice in linea, la politica dei contenuti di sempre",s==200 and b"<script>" not in b and "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'"==h.get("content-security-policy"),h.get("content-security-policy"))
s,h,b=get("/assets/impostazioni.js");js=b.decode("utf-8","replace")
check("il file della pagina servito ha «Prova e salva», «Salva lo stesso», «Ascolta tutto per 30 secondi» e non ha piu' i due pulsanti",s==200 and all(x in js for x in ("'Prova e salva'","'Salva lo stesso'","'Ascolta tutto per 30 secondi'")) and "'Prova il collegamento'" not in js and "'Salva il punto di raccolta'" not in js)

# ============================================================ from another computer
sec("18.4 · da un indirizzo non loopback (ascolto in rete con chiave): la rotta nuova non risponde, nemmeno con la chiave")
ip=None
try:
    so=socket.socket(socket.AF_INET,socket.SOCK_DGRAM);so.connect(("192.0.2.1",9));ip=so.getsockname()[0];so.close()
except Exception:pass
info("indirizzo non loopback di questo computer: %s"%ip)
stop()
CHIAVE="k"*30+"-chiave-di-prova-0436"
d=json.loads(open(CFG,encoding="utf-8").read())
d["ascolto"]={"indirizzo":"0.0.0.0","porta":HTTP_PORT,"chiave":CHIAVE};d["consenti_ascolto_in_chiaro"]=True
open(CFG,"w",encoding="utf-8").write(json.dumps(d,ensure_ascii=False,indent=2))
start();check("avvio con ascolto in rete e chiave",wait(lambda:get("/api/stato",headers={"X-Chiave":CHIAVE})[0]==200,40))
c=leggi_cfg();TOKEN=c["gettone"]
if ip and not ip.startswith("127."):
    def da_fuori(method,path,extra=None,body=None):
        hh={"Host":"%s:%d"%(ip,HTTP_PORT),"Origin":"http://%s:%d"%(ip,HTTP_PORT),"Sec-Fetch-Site":"same-origin","Content-Type":"application/json","X-Gettone":TOKEN}
        hh.update(extra or {})
        cc=_hc.HTTPConnection(ip,HTTP_PORT,timeout=20)
        try:
            cc.request(method,path,body=json.dumps(body).encode() if body is not None else None,headers=hh);r=cc.getresponse();b=r.read();RISPOSTE.append(b);return r.status,b
        except Exception as e:return 0,repr(e).encode()
        finally:cc.close()
    t=time.time();s,b=da_fuori("POST",A,body={})
    check("POST da un indirizzo non loopback, con il gettone giusto e Origin/Host coerenti: 403, subito",s==403 and time.time()-t<3,(s,b[:200]))
    t=time.time();s,b=da_fuori("POST",A,extra={"X-Chiave":CHIAVE},body={})
    check("lo stesso con la chiave dell'interfaccia: 403 (la chiave non da' il diritto)",s==403 and time.time()-t<3,(s,b[:200]))
    s,b=da_fuori("POST","/api/configurazione/ascolta-tutto",extra={"X-Chiave":CHIAVE},body={})
    check("sotto /api con la chiave: nessuna rotta (404 o 405)",s in (404,405),(s,b[:100]))
else:
    info("nessun indirizzo non loopback: provata solo la funzione pura Rifiuta (V0436Checks1)")
    check("indirizzo non loopback non disponibile (dichiarato)",True)
th=pub_for("e/uno","814",4)
t=time.time();s,j=post("/prova-indirizzo",{"indirizzo":"e/uno","valore":""});th.join()
check("dalla pagina locale, in ascolto in rete, l'ascolto funziona ancora (e nessun rifiuto ne ha lasciato uno acceso)",s==200 and j.get("esito")=="messaggio",(s,j))

# ============================================================ secrets and log
sec("Segreti e registro del programma")
stop();time.sleep(0.5)
tutte=b"\n".join(RISPOSTE)
check("password salvata: in nessuna risposta",SEGRETA_SALVATA.encode() not in tutte)
check("password scritta nella richiesta di «Ascolta tutto»: in nessuna risposta",SEGRETA_FINTA.encode() not in tutte)
check("chiave: in nessuna risposta",CHIAVE.encode() not in tutte)
log=open(LOG,"rb").read()
check("password salvata, password della richiesta e chiave: non nel log",SEGRETA_SALVATA.encode() not in log and SEGRETA_FINTA.encode() not in log and CHIAVE.encode() not in log)
check("password della richiesta: non nel file, non nelle copie, non nell'archivio",SEGRETA_FINTA.encode() not in open(CFG,"rb").read() and all(SEGRETA_FINTA.encode() not in open(x,"rb").read() for x in glob.glob(COPIE+"/*")) and SEGRETA_FINTA.encode() not in open(DB,"rb").read())
check("registro delle modifiche: nessuna riga parla di ascolto (non e' una modifica) e nessuna ha una password",all("scolt" not in r[0] and SEGRETA_SALVATA not in r[0] for r in sql("select cosa from modifiche")),sql("select cosa from modifiche"))
ll=log.decode("utf-8","replace")
check("gli indirizzi sentiti da «Ascolta tutto» non sono nel log (m/000 … e/json)",not re.search(r"\bm/\d{3}\b|e/json|e/enorme",ll),[l for l in ll.splitlines() if re.search(r"\bm/\d{3}\b|e/json|e/enorme",l)][:3])
check("nessuna eccezione non gestita nel log",not re.search(r"Unhandled exception|fail: |Exception:|   at Swiss",ll),[l for l in ll.splitlines() if re.search(r"Unhandled|fail:|Exception:",l)][:5])

print("\nTOTALE: %d controlli, %d riusciti, %d FAIL"%(ok+fail,ok,fail))
sys.exit(1 if fail else 0)
