# v0.4.38 - "Uso semplice, terzo giro" (docs/designs/analisi-telemetria.md, sezione 20) del Raccoglitore, end to end: il programma costruito come processo vero (`dotnet <dll>`),
# un broker MQTT vero (amqtt, porta 18885), l'interfaccia HTTP sulla porta 18766 (le porte vietate non si usano mai), RACCOGLITORE_SENZA_BROWSER=1 sempre.
# Prova le due rotte di scrittura nuove e la lettura nuova:
#   POST /pagina/configurazione/sensori            «Registra entrambi» (20.A, 20.1): i rifiuti con richieste costruite a mano, UNA scrittura (tutti o nessuno: file, copie, registro),
#                                                  i doppioni (codice, coppia indirizzo + valore) con il campo della riga, nulla scritto a ogni rifiuto;
#   POST /pagina/configurazione/avvio-automatico   «Avvia con Windows» (20.J, 20.3): gli stessi rifiuti, solo acceso/spento nel corpo, e su questo computer (non Windows) la risposta
#                                                  «non disponibile» senza scrivere nulla (le operazioni sui file sono provate in una cartella temporanea da V0438Checks1);
#   GET  /pagina/configurazione/controlla-indirizzo  la regola dell'indirizzo chiesta dalla pagina (20.G), con la frase del programma e il nome proposto (20.B).
# Poi: le parole del risultato senza «JSON» e con i numeri (20.D), la frase corta accanto a quella intera (20.H), che cosa si vede in alto (20.E), «stima_configurata» (20.I),
# che le correzioni della 0.4.37 e il contratto GET /api/letture non sono cambiati, i segreti.
# Uso (serve un Raccoglitore Release costruito, `pip install amqtt paho-mqtt`):
#   python3 tools/test_uso_v0438.py <radice del repository> <cartella di lavoro vuota>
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
SEGRETA_SALVATA="SEGRETA-salvata-0438-7731"


S="/pagina/configurazione/sensori";AV="/pagina/configurazione/avvio-automatico"
def conta():
    return (sql("select count(*) from letture")[0][0],sql("select count(*) from scarti")[0][0],sql("select count(*) from modifiche")[0][0])
def copie():return sorted(os.listdir(COPIE)) if os.path.isdir(COPIE) else []
def file_cfg():return open(CFG,"rb").read() if os.path.exists(CFG) else None
def fermo():return (file_cfg(),copie(),conta())
def due(ind="sala/prova/clima",**kw):
    d={"indirizzo":ind,"sensori":[{"nome":"CO₂ "+ind,"codice":"","valore":"co2","tipo_di_misura":"co2"},{"nome":"Temperatura "+ind,"codice":"","valore":"temperatura","tipo_di_misura":"temperatura"}]}
    d.update(kw);return d

# ============================================================ 0 · start without configuration
sec("0 · avvio senza configurazione: che cosa si vede in alto (20.E), l'avvio automatico nello stato della configurazione (20.J)")
check("il file di configurazione non esiste",not os.path.exists(CFG))
start()
check("il programma risponde",wait(up,40))
c=leggi_cfg();TOKEN=c["gettone"]
st=stato()
check("versione 0.4.44.24",st.get("versione")=="0.4.44.24",st.get("versione"))
check("20.E primo avvio: in_alto = riepilogo no, collegamento no, viste no; i passi di prima ci sono ancora (in corso: 1)",st.get("in_alto")=={"riepilogo":False,"collegamento":False,"viste":False} and st.get("primi_passi")=={"punto":False,"sensore":False,"lettura":False,"in_corso":1},(st.get("in_alto"),st.get("primi_passi")))
av=c.get("avvio_automatico")
check("20.J la lettura della configurazione porta lo stato dell'avvio automatico: su questo computer (non Windows) non disponibile, non attivo, una frase",
      isinstance(av,dict) and sorted(av)==["attivo","disponibile","frase"] and av["disponibile"] is False and av["attivo"] is False and "solo su Windows" in av["frase"],av)
check("20.J nello stato dell'avvio automatico nessun percorso",not re.search(r"[\\/]|\.exe|\.cmd",av["frase"]),av)
s,j=post("/sensori",due())
check("20.A senza file di configurazione la rotta scrive il file solo se tutto e' valido: qui lo e' (2 sensori), e il punto di raccolta resta non impostato",s==200 and j.get("codici")==["CO2-SALA-PROVA-CLIMA","TEMPERATURA-SALA-PROVA-CLIMA"] and os.path.exists(CFG) and copie()==[] and j["configurazione"]["punto"]["impostato"] is False,(s,j))
check("20.E con due sensori e nessun punto: in_alto = tutto visibile",stato().get("in_alto")=={"riepilogo":True,"collegamento":True,"viste":True},stato().get("in_alto"))
for cod in ("CO2-SALA-PROVA-CLIMA","TEMPERATURA-SALA-PROVA-CLIMA"):
    s,j=post("/sensore/togli",{"codice":cod});check("tolto %s (si riparte senza sensori)"%cod,s==200,(s,j))

# ============================================================ the point
sec("Il punto di raccolta salvato (con utente e password); 20.H la frase corta accanto a quella intera")
for h in ("localhost","127.0.0.1"):
    s,j=post("/prova-collegamento",{"indirizzo":h,"porta":CHIUSA})
    check("20.H %s, porta chiusa: frase_breve «Nessuna risposta su questa porta.» e la frase intera di prima («Su questo computer nessun punto di raccolta risponde…»)"%h,
          s==200 and j["riuscita"] is False and j["esito"]=="irraggiungibile" and j.get("frase_breve")=="Nessuna risposta su questa porta." and j["frase"].startswith("Su questo computer nessun punto di raccolta risponde a quella porta.") and "Mosquitto" in j["frase"],(s,j))
s,j=post("/prova-collegamento",{"indirizzo":"127.0.0.2","porta":CHIUSA})
check("20.H un altro indirizzo, porta chiusa: «Nessuna risposta a questo indirizzo e a questa porta.» + la frase intera di prima",s==200 and j.get("frase_breve")=="Nessuna risposta a questo indirizzo e a questa porta." and j["frase"].startswith("Indirizzo non raggiungibile"),(s,j))
s,j=post("/prova-collegamento",{"indirizzo":"localhost","porta":RIFIUTA,"utente":"x","password":"y"})
check("20.H utente rifiutato: «Utente o password rifiutati.» + la frase intera",s==200 and j.get("frase_breve")=="Utente o password rifiutati." and j["frase"].startswith("Utente o password rifiutati: il punto di raccolta c'è"),(s,j))
t=time.time();s,j=post("/prova-collegamento",{"indirizzo":"localhost","porta":MUTA})
check("20.H nessuna risposta: «Nessuna risposta entro 10 secondi.» + la frase intera (dopo %.0f s)"%(time.time()-t),s==200 and j.get("frase_breve")=="Nessuna risposta entro 10 secondi." and j["frase"].startswith("Nessuna risposta entro 10 secondi: "),(s,j))
s,j=post("/prova-collegamento",{"indirizzo":"localhost","porta":MQTT_PORT})
check("20.H collegato: riuscita, con la frase di prima («Collegato: …») e una frase corta",s==200 and j["riuscita"] is True and j["frase"].startswith("Collegato: ") and j.get("frase_breve")=="Collegato.",(s,j))
s,j=post("/punto",{"indirizzo":"localhost","porta":MQTT_PORT,"utente":"mario","password_azione":"sostituisci","password":SEGRETA_SALVATA,"tls":False})
check("punto salvato",s==200 and j["configurazione"]["punto"]["impostato"] is True,(s,j))
check("il programma si collega da solo",wait(lambda:stato()["collegamento"]["stato"]=="CONNECTED",20),stato().get("collegamento"))
check("20.E punto impostato, nessun sensore: in_alto = riepilogo no, collegamento SI', viste no",stato().get("in_alto")=={"riepilogo":False,"collegamento":True,"viste":False},stato().get("in_alto"))

# ============================================================ refusals on the two new write routes
def rifiuti(R,buono,titolo):
    sec(titolo)
    prima=fermo()
    def rif(nome,atteso,**kw):
        t=time.time();s,h,b=http("POST",R,**kw)
        check(nome+" -> %s, subito"%atteso,s==atteso and time.time()-t<3,(s,b[:200],time.time()-t))
        return s,b
    def comp(token=True,**kw):return bons(token=token,**kw)
    rif("senza gettone",403,body=buono,headers=comp(token=False))
    rif("gettone sbagliato",403,body=buono,headers=comp(extra={"X-Gettone":"x"*len(TOKEN)}))
    rif("gettone quasi giusto (un carattere diverso)",403,body=buono,headers=comp(extra={"X-Gettone":TOKEN[:-1]+("A" if TOKEN[-1]!="A" else "B")}))
    rif("Origin di un altro sito",403,body=buono,headers=comp(extra={"Origin":"http://evil.example"}))
    rif("senza Origin",403,body=buono,headers={k:v for k,v in comp().items() if k!="Origin"})
    rif("Origin con un'altra porta",403,body=buono,headers=comp(extra={"Origin":"http://127.0.0.1:1"}))
    rif("Sec-Fetch-Site cross-site",403,body=buono,headers=comp(extra={"Sec-Fetch-Site":"cross-site"}))
    rif("Sec-Fetch-Site same-site",403,body=buono,headers=comp(extra={"Sec-Fetch-Site":"same-site"}))
    rif("senza Sec-Fetch-Site",403,body=buono,headers={k:v for k,v in comp().items() if k!="Sec-Fetch-Site"})
    rif("Host di un altro sito (DNS rebinding)",403,body=buono,headers=comp(extra={"Host":"evil.example:%d"%HTTP_PORT,"Origin":"http://evil.example:%d"%HTTP_PORT}))
    rif("Host con la porta sbagliata",403,body=buono,headers=comp(extra={"Host":"127.0.0.1:9"}))
    rif("Content-Type text/plain",415,body=buono,headers=comp(ctype="text/plain"))
    rif("Content-Type form-urlencoded",415,raw_body=b"attivo=true",headers=comp(ctype="application/x-www-form-urlencoded"))
    rif("senza Content-Type",415,body=buono,headers=comp(ctype=None))
    rif("corpo di piu' di 64 KiB",413,raw_body=json.dumps(dict(buono,x="x"*(70*1024))).encode(),headers=comp())
    rif("corpo che non e' JSON",400,raw_body=b"{non json",headers=comp())
    rif("corpo JSON che non e' un blocco",400,raw_body=b"[1,2]",headers=comp())
    s,h,b=http("GET",R,headers=comp())
    check("GET: 405, Allow: POST (nessuna GET cambia stato)",s==405 and h.get("allow")=="POST",(s,h))
    for m in ("PUT","DELETE","PATCH"):
        s,h,b=http(m,R,body=buono,headers=comp());check("%s: 405"%m,s==405,s)
    nome=R.rsplit("/",1)[1]
    for pth in ("/api/configurazione/"+nome,"/api/"+nome,"/api"+R):
        s,h,b=http("POST",pth,body=buono,headers=comp());check("POST %s: mai sotto /api (404 o 405)"%pth,s in (404,405),s)
    check("dopo tutti i rifiuti: file identico, nessuna copia in piu', nulla nell'archivio e nei registri",fermo()==prima,(fermo()[1:],prima[1:]))
rifiuti(S,due(),"20.A · rifiuti di sicurezza su POST /pagina/configurazione/sensori, con richieste costruite a mano (le stesse protezioni delle altre rotte)")
rifiuti(AV,{"attivo":True},"20.J · rifiuti di sicurezza su POST /pagina/configurazione/avvio-automatico, con richieste costruite a mano")

# ============================================================ 20.J: only on/off, and here «not available»
sec("20.J · «Avvia con Windows»: dalla richiesta solo acceso/spento; su questo computer (non Windows) «non disponibile», senza scrivere nulla")
prima=fermo();home0=set(os.listdir(os.path.expanduser("~"))) if os.path.isdir(os.path.expanduser("~")) else set();work0=sorted(os.listdir(WORK))
for corpo in ({},{"attivo":"true"},{"attivo":1},{"attivo":None},{"attivo":True,"cartella":"C:\\Users\\x"},{"attivo":True,"nome":"x.cmd"},{"attivo":True,"percorso":"../../x"},{"attivo":True,"eseguibile":"C:\\Windows\\System32\\calc.exe"},{"Attivo":True},{"attivo":[True]}):
    s,j=post("/avvio-automatico",corpo)
    check("corpo %s: 400 (accettato solo esattamente acceso o spento; nessun percorso, nessun nome)"%json.dumps(corpo),s==400 and "soltanto" in j.get("errore",""),(s,j))
for v in (True,False):
    s,j=post("/avvio-automatico",{"attivo":v})
    check("corpo giusto {attivo:%s} su Linux: 409 con la frase «c'è solo su Windows: su questo computer non è disponibile» e lo stato vero"%v,s==409 and "solo su Windows" in j.get("frase","") and j.get("avvio_automatico")=={"disponibile":False,"attivo":False,"frase":j["frase"]},(s,j))
check("nessun file scritto da nessuna parte: configurazione, copie, registri, cartella di lavoro e cartella dell'utente identici",fermo()==prima and sorted(os.listdir(WORK))==work0 and (set(os.listdir(os.path.expanduser("~"))) if home0 else set())==home0,(sorted(os.listdir(WORK)),work0))
check("nessun file «Raccoglitore dei sensori.cmd» in giro (cartella di lavoro, cartella dell'utente, /tmp)",not any(glob.glob(d+"/**/Raccoglitore dei sensori.cmd",recursive=True) for d in (WORK,)) and not os.path.exists(os.path.expanduser("~/Raccoglitore dei sensori.cmd")) and not os.path.exists("/tmp/Raccoglitore dei sensori.cmd"))
check("il registro delle modifiche non ha righe sull'avvio (nulla e' cambiato)",not any("Avvio con Windows" in r[0] for r in sql("select cosa from modifiche")))

# ============================================================ 20.G / 20.B: the check of an address
sec("20.G, 20.B · GET /pagina/configurazione/controlla-indirizzo: la regola e la frase del programma, il nome proposto; una lettura, con le condizioni delle letture")
def ctrl(ind,val=None,**kw):
    import urllib.parse as up_
    q="?indirizzo="+up_.quote(ind,safe="")+("&valore="+up_.quote(val,safe="") if val is not None else "")
    return getj("/pagina/configurazione/controlla-indirizzo"+q,**kw)
s,j=ctrl("edificio/sala-1/co2")
check("indirizzo valido: valido, nessuna frase, nome proposto «CO₂ edificio/sala-1/co2»",s==200 and j=={"valido":True,"frase":None,"nome_proposto":"CO₂ edificio/sala-1/co2"},(s,j))
s,j=ctrl("sala/prova/clima","temperatura")
check("con il nome del valore: «Temperatura sala/prova/clima»",s==200 and j["valido"] and j["nome_proposto"]=="Temperatura sala/prova/clima",(s,j))
s,j=ctrl("sala/prova/clima","non valido!")
check("un nome del valore non valido non entra nel nome proposto (resta l'indirizzo)",s==200 and j["valido"] and j["nome_proposto"]=="sala/prova/clima",(s,j))
FRASE_REGOLA=None
for bad in ("sala prova/x","a/+/b","a/#","/a","a/","a//b","$SYS/x","t"*201):
    s,j=ctrl(bad)
    check("indirizzo «%s»: non valido, con la frase del programma (senza spazi, senza + e #) e senza nome proposto"%bad[:30],s==200 and j["valido"] is False and j["nome_proposto"] is None and ("senza spazi e senza i segni + e #" in (j["frase"] or "") or "troppo lung" in (j["frase"] or "").lower() or len(bad)>200),(s,j))
    if bad=="a/#":FRASE_REGOLA=j["frase"]
s,j=ctrl("")
check("indirizzo vuoto: nessun errore (lo dice il motivo del pulsante), nessun nome",s==200 and j=={"valido":True,"frase":None,"nome_proposto":None},(s,j))
s,j2=post("/prova-indirizzo",{"indirizzo":"a/#","valore":""})
check("la frase e' la STESSA della rotta che prova e di quella che salva (una regola in un solo posto)",s==400 and j2.get("frase")==FRASE_REGOLA,(j2,FRASE_REGOLA))
s,j3=post("/sensore",{"nuovo":True,"nome":"x","indirizzo":"a/#","tipo_di_misura":"co2"})
check("…anche del salvataggio: 400 sul campo «indirizzo» con le stesse parole",s==400 and j3.get("campo")=="indirizzo" and "senza spazi e senza i segni + e #" in j3.get("frase",""),(s,j3))
s,h,b=http("GET","/pagina/configurazione/controlla-indirizzo?indirizzo=a",headers={"Host":"evil.example:%d"%HTTP_PORT})
check("con un Host di un altro sito: 403 (come la lettura della configurazione)",s==403,(s,b[:100]))
s,h,b=http("GET","/pagina/configurazione/controlla-indirizzo?indirizzo=a",headers={"Origin":"http://evil.example"})
check("con l'Origin di un altro sito: 403",s==403,(s,b[:100]))
s,h,b=http("POST","/pagina/configurazione/controlla-indirizzo?indirizzo=a",body={},headers=bons())
check("e' una lettura: una POST non e' accettata (405)",s==405,(s,b[:100]))
s,h,b=http("GET","/api/configurazione/controlla-indirizzo?indirizzo=a")
check("mai sotto /api (404)",s==404,(s,b[:100]))

# ============================================================ 20.D: the words of a result
sec("20.D · le parole del risultato: «Il sensore manda 2 numeri: co2 = 812, temperatura = 21,5. Quale registrare?», mai «JSON»; i valori e il riassunto nella risposta")
th=pub_for("sala/prova/clima",json.dumps({"co2":812,"temperatura":21.5}),6)
s,j=post("/prova-indirizzo",{"indirizzo":"sala/prova/clima","valore":""});th.join()
check("«Prova questo indirizzo»: la frase dice che cosa manda il sensore, con la virgola per i decimali",s==200 and j["esito"]=="messaggio" and j["frase"]=="È arrivato un messaggio. Il sensore manda 2 numeri: co2 = 812, temperatura = 21,5. Quale registrare?",(s,j))
check("nessun «JSON» in nessuna frase della risposta",all("JSON" not in str(x) for x in (j["frase"],j["letto"]["frase"])),j)
check("i valori in parole e il riassunto: [co2 = 812, temperatura = 21,5]; il messaggio grezzo resta a parte (al massimo 200 caratteri)",j["letto"]["valori"]==[{"nome":"co2","testo":"812","numero":True},{"nome":"temperatura","testo":"21,5","numero":True}] and j["letto"]["riassunto"]=="co2 = 812, temperatura = 21,5" and j["contenuto"]=='{"co2": 812, "temperatura": 21.5}' and len(j["contenuto"])<=200,j)
check("20.B/20.A i nomi proposti, i tipi proposti e il limite di «Registra entrambi» sono nella risposta",j["nomi_proposti"]=={"co2":"CO₂ sala/prova/clima","temperatura":"Temperatura sala/prova/clima"} and j["tipi_proposti"]=={"co2":"co2","temperatura":"temperatura"} and j["nome_proposto"]=="sala/prova/clima" and j["massimo_insieme"]==8,j)
check("la frase di un messaggio arrivato non ha una frase corta (non e' un guasto)",j.get("frase_breve") is None,j.get("frase_breve"))
th=pub_for("sala/prova/num","19.5",6)
s,j=post("/prova-indirizzo",{"indirizzo":"sala/prova/num","valore":""});th.join()
check("un numero solo: la frase di prima («Verrebbe letto il valore 19.5…»), riassunto «19,5», nome proposto = l'indirizzo",s==200 and j["letto"]["frase"].startswith("Verrebbe letto il valore 19.5, senza l'ora del sensore") and j["letto"]["riassunto"]=="19,5" and j["letto"]["valori"]==[] and j["nome_proposto"]=="sala/prova/num",(s,j))
th=pub_for("sala/prova/testo","ciao",6)
s,j=post("/prova-indirizzo",{"indirizzo":"sala/prova/testo","valore":""});th.join()
check("un testo che non e' un numero: la frase semplice di prima, nessun riassunto",s==200 and j["letto"]["frase"]=="Il programma non riesce a leggere un valore da questo messaggio." and j["letto"]["riassunto"] is None,(s,j))
t=time.time();s,j=post("/prova-indirizzo",{"indirizzo":"sala/prova/mai","valore":""},timeout=60);dur=time.time()-t
check("20.H nessun messaggio: dopo 30 secondi (misurati %.1f) frase_breve «Nessun messaggio in 30 secondi su questo indirizzo.» e la frase intera di prima"%dur,s==200 and 29<=dur<=33 and j["esito"]=="nessun_messaggio" and j.get("frase_breve")=="Nessun messaggio in 30 secondi su questo indirizzo." and j["frase"].startswith("Nessun messaggio in 30 secondi su questo indirizzo: controllare"),(s,j,dur))

# ============================================================ 20.A: the batch
sec("20.A · «Registra entrambi»: una scrittura sola, tutti o nessuno; i doppioni con il campo della riga")
s,j=post("/sensore",{"nuovo":True,"nome":"Vecchio","codice":"VECCHIO","indirizzo":"sala/vecchia","valore":"co2","tipo_di_misura":"co2"})
check("un sensore gia' presente (VECCHIO, indirizzo sala/vecchia, valore co2)",s==200,(s,j))
prima=fermo();v0=leggi_cfg()["versione"]
def no(nome,corpo,campo,parole):
    s,j=post("/sensori",corpo)
    check(nome+": 400 sul campo «%s», nulla scritto (file, copie, registro identici)"%campo,s==400 and j.get("campo")==campo and parole in (j.get("frase") or "") and fermo()==prima,(s,j,fermo()[1:]==prima[1:]))
    return j
no("TUTTI O NESSUNO: il secondo sensore non e' valido (nome di 201 caratteri) e il primo e' valido",due(sensori=[{"nome":"Buono","codice":"","valore":"co2","tipo_di_misura":"co2"},{"nome":"N"*201,"codice":"","valore":"temperatura","tipo_di_misura":"temperatura"}]),"sensori.1.nome","roppo lungo")
check("…e il sensore valido NON e' stato aggiunto (ne' nel file ne' nella configurazione in vigore)",[x["codice"] for x in leggi_cfg()["configurazione"]["sensori"]]==["VECCHIO"] and leggi_cfg()["versione"]==v0,[x["codice"] for x in leggi_cfg()["configurazione"]["sensori"]])
no("il primo valido, l'ultimo di tre con un codice non ammesso",due(sensori=[{"nome":"a","codice":"","valore":"a","tipo_di_misura":"co2"},{"nome":"b","codice":"","valore":"b","tipo_di_misura":"co2"},{"nome":"c","codice":"non valido!","valore":"c","tipo_di_misura":"co2"}]),"sensori.2.codice","lettere senza accenti")
no("codice gia' usato da un sensore configurato",due(sensori=[{"nome":"a","codice":"VECCHIO","valore":"a","tipo_di_misura":"co2"}]),"sensori.0.codice","«VECCHIO» è già usato")
no("lo stesso codice due volte nella richiesta",due(sensori=[{"nome":"a","codice":"K1","valore":"a","tipo_di_misura":"co2"},{"nome":"b","codice":"K1","valore":"b","tipo_di_misura":"co2"}]),"sensori.1.codice","«K1» è già usato")
no("coppia indirizzo + valore gia' configurata (sala/vecchia, co2)",due(ind="sala/vecchia",sensori=[{"nome":"t","codice":"","valore":"temperatura","tipo_di_misura":"temperatura"},{"nome":"x","codice":"","valore":"co2","tipo_di_misura":"co2"}]),"sensori.1.valore","già registrato da un altro sensore")
no("lo stesso valore due volte nella richiesta",due(sensori=[{"nome":"a","codice":"","valore":"co2","tipo_di_misura":"co2"},{"nome":"b","codice":"","valore":"co2","tipo_di_misura":"co2"}]),"sensori.1.valore","scritto due volte")
no("nome del valore vuoto",due(sensori=[{"nome":"a","codice":"","valore":"","tipo_di_misura":"co2"}]),"sensori.0.valore","Manca il nome del valore")
no("nome del valore non ammesso (la regola del file)",due(sensori=[{"nome":"a","codice":"","valore":"non valido!","tipo_di_misura":"co2"}]),"sensori.0.valore","Nome del valore non valido")
no("«Che cosa misura» non scelto",due(sensori=[{"nome":"a","codice":"","valore":"a","tipo_di_misura":""}]),"sensori.0.tipo_di_misura","Scegliere che cosa misura")
no("«Altro…» non e' ammesso insieme",due(sensori=[{"nome":"a","codice":"","valore":"a","tipo_di_misura":"altro"}]),"sensori.0.tipo_di_misura","Scegliere che cosa misura")
no("nome vuoto",due(sensori=[{"nome":"  ","codice":"","valore":"a","tipo_di_misura":"co2"}]),"sensori.0.nome","Scrivere il nome")
no("indirizzo non valido (la regola del file): il campo e' l'indirizzo, uno per tutti",due(ind="a/#"),"indirizzo","senza spazi e senza i segni + e #")
no("indirizzo vuoto",due(ind=" "),"indirizzo","Manca l'indirizzo")
no("nessun sensore",due(sensori=[]),"sensori","da 1 a 8")
no("nove sensori (al massimo 8)",due(sensori=[{"nome":"n%d"%i,"codice":"","valore":"v%d"%i,"tipo_di_misura":"co2"} for i in range(9)]),"sensori","da 1 a 8")
no("«sensori» non e' un elenco",{"indirizzo":"sala/a","sensori":"tutti"},"sensori","Manca l'elenco")
no("un sensore che non e' un blocco",{"indirizzo":"sala/a","sensori":["co2"]},"sensori","non è scritto come previsto")
no("un nome che non e' un testo",due(sensori=[{"nome":7,"codice":"","valore":"a","tipo_di_misura":"co2"}]),"sensori.0.nome","non è un testo")
nmod0=sql("select count(*) from modifiche")[0][0];ncop0=len(copie())
s,j=post("/sensori",due())
check("la richiesta buona: 200, i due codici proposti dal nome, la configurazione con tre sensori",s==200 and j.get("ok") is True and j["codici"]==["CO2-SALA-PROVA-CLIMA","TEMPERATURA-SALA-PROVA-CLIMA"] and [x["codice"] for x in j["configurazione"]["sensori"]]==["VECCHIO","CO2-SALA-PROVA-CLIMA","TEMPERATURA-SALA-PROVA-CLIMA"],(s,j))
d=json.loads(open(CFG,encoding="utf-8").read())
nuovi=d["sensori"][1:]
check("nel file: stesso indirizzo, ciascuno il suo valore, unita' e tipo dalla misura, intervalli di sempre",[(x["indirizzo"],x["valore"],x["unita"],x["tipo"],x["intervallo_minimo_secondi"],x["intervallo_atteso_secondi"]) for x in nuovi]==[("sala/prova/clima","co2","ppm","INSTANT",60,300),("sala/prova/clima","temperatura","C","INSTANT",60,300)],nuovi)
check("UNA scrittura: una sola copia datata in piu' (%d -> %d), ed e' il file di prima con il solo sensore VECCHIO"%(ncop0,len(copie())),len(copie())==ncop0+1 and [x["codice"] for x in json.loads(open(COPIE+"/"+copie()[-1],encoding="utf-8").read())["sensori"]]==["VECCHIO"],copie())
righe=[r[0] for r in sql("select cosa from modifiche order by rowid")][nmod0:]
check("registro delle modifiche: UNA riga per la scrittura, con i due codici e l'indirizzo: «Sensori aggiunti insieme (2) dall'indirizzo sala/prova/clima: …»",righe==["Sensori aggiunti insieme (2) dall'indirizzo sala/prova/clima: CO2-SALA-PROVA-CLIMA, TEMPERATURA-SALA-PROVA-CLIMA"],righe)
check("la password del punto di raccolta e' rimasta nel file (i campi non gestiti dalla rotta non si perdono) e non e' tornata nella risposta",d["punto_di_raccolta"]["password"]==SEGRETA_SALVATA and SEGRETA_SALVATA not in json.dumps(j))
prima2=fermo()
s,j=post("/sensori",due())
check("la stessa richiesta una seconda volta: rifiutata (la coppia e' gia' configurata), nulla scritto",s==400 and j.get("campo")=="sensori.0.valore" and fermo()==prima2,(s,j))
s,j=post("/sensori",due(sensori=[{"nome":"Umidità sala","codice":"","valore":"umidita","tipo_di_misura":"umidita"}]))
check("un solo sensore (le altre righe senza spunta): accettato",s==200 and j["codici"]==["UMIDITA-SALA"],(s,j))
th=pub_for("sala/prova/clima",json.dumps({"co2":812,"temperatura":21.5,"umidita":40}),45)
arr=wait(lambda:all(x["ultima"] is not None for x in stato()["sensori"] if x["indirizzo"]=="sala/prova/clima"),40)
st=stato();ult={x["codice"]:(x["ultima"] or {}).get("valore") for x in st["sensori"]}
check("i sensori valgono subito, senza riavvio: da UN messaggio arrivano le tre prime letture (812, 21.5, 40)",arr and ult.get("CO2-SALA-PROVA-CLIMA")=="812" and ult.get("TEMPERATURA-SALA-PROVA-CLIMA")=="21.5" and ult.get("UMIDITA-SALA")=="40",ult)
check("20.E con i sensori: in_alto = tutto visibile; passo 3 arrivato",st.get("in_alto")=={"riepilogo":True,"collegamento":True,"viste":True} and st["primi_passi"]["lettura"] is True,(st.get("in_alto"),st.get("primi_passi")))

# ============================================================ 20.I
sec("20.I · lo stato dice per ogni sensore se la stima degli occupanti e' configurata")
check("senza stime: stima_configurata falso per tutti, e il campo stima_occupanti c'e' ancora",all(x.get("stima_configurata") is False and "stima_occupanti" in x for x in st["sensori"]),[(x["codice"],x.get("stima_configurata")) for x in st["sensori"]])
s,j=post("/sensore",{"nuovo":False,"codice":"CO2-SALA-PROVA-CLIMA","nome":"CO₂ sala/prova/clima","indirizzo":"sala/prova/clima","valore":"co2","tipo_di_misura":"co2","stima":{"volume_m3":"150","ricambi_ora":"1.5"}})
check("la stima aggiunta al sensore di CO₂",s==200,(s,j))
st=stato()
check("ora: vero solo per quel sensore",{x["codice"]:x["stima_configurata"] for x in st["sensori"]}=={"VECCHIO":False,"CO2-SALA-PROVA-CLIMA":True,"TEMPERATURA-SALA-PROVA-CLIMA":False,"UMIDITA-SALA":False},{x["codice"]:x["stima_configurata"] for x in st["sensori"]})
th.join()

# ============================================================ «Ascolta tutto»: the answer of 0.4.38
sec("20.D, 20.H · «Ascolta tutto»: il riassunto accanto a ogni indirizzo; senza punto che risponde la frase corta")
th=pub_for("sala/prova/clima",json.dumps({"co2":812,"temperatura":21.5}),33);th2=pub_for("sala/prova/num","19.5",33)
prima_asc=(file_cfg(),copie(),sql("select count(*) from modifiche")[0][0])
t=time.time();s,j=post("/ascolta-tutto",{},timeout=60);dur=time.time()-t;th.join();th2.join()
per={a["indirizzo"]:a for a in j.get("indirizzi",[])}
check("30 secondi in tutto (misurati %.1f): l'elenco, senza frase corta"%dur,s==200 and 29<=dur<=33 and j["esito"]=="elenco" and j.get("frase_breve") is None and "sala/prova/clima" in per and "sala/prova/num" in per,(s,dur,list(per)))
a=per.get("sala/prova/clima",{})
check("per l'indirizzo con due numeri: riassunto «co2 = 812, temperatura = 21,5», la frase senza «JSON», nomi e tipi proposti",a.get("letto",{}).get("riassunto")=="co2 = 812, temperatura = 21,5" and a["frase"].endswith("Il sensore manda 2 numeri: co2 = 812, temperatura = 21,5. Quale registrare?") and "JSON" not in a["frase"] and a["nomi_proposti"]["temperatura"]=="Temperatura sala/prova/clima" and a["massimo_insieme"]==8,a)
check("per l'indirizzo con un numero solo: riassunto «19,5»",per.get("sala/prova/num",{}).get("letto",{}).get("riassunto")=="19,5",per.get("sala/prova/num"))
check("«Ascolta tutto» non ha scritto nulla (file e copie identici, nessuna riga in piu' nel registro delle modifiche)",(file_cfg(),copie(),sql("select count(*) from modifiche")[0][0])==prima_asc and not any("scolt" in r[0] for r in sql("select cosa from modifiche")))

# ============================================================ v0.4.37 still holds; contract; secrets
sec("Le correzioni della 0.4.37 e il contratto non cambiano; segreti")
s,h,b=get("/api/letture?limite=1")
jj=json.loads(b)
check("GET /api/letture: gli stessi campi di sempre",s==200 and set(jj)=={"letture","ultimo_id","altre","archivio_id"} and set(jj["letture"][0])=={"id","indirizzo","valore_chiave","osservata_utc","valore","qualita","motivo","ora_fonte"},(s,list(jj),list(jj["letture"][0]) if jj.get("letture") else None))
s,h,b=get("/")
check("la politica dei contenuti e' quella di sempre, carattere per carattere",h.get("content-security-policy")=="default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'",h.get("content-security-policy"))
s,h,b=get("/assets/impostazioni.js");js=b.decode("utf-8")
check("il file della pagina servito ha «Registra entrambi», «Prova questo indirizzo», «Cosa fare», «Dettagli» e l'aiuto di una riga; non ha piu' le regole dell'indirizzo scritte",s==200 and all(x in js for x in ("'Registra entrambi'","'Prova questo indirizzo'","'Cosa fare'","'Dettagli'","Se non lo si conosce, premere «Ascolta tutto».")) and "Senza spazi e senza i segni" not in js)
s,j=post("/punto",{"indirizzo":"localhost","porta":CHIUSA,"utente":"mario","password_azione":"mantieni","tls":False})
check("punto di raccolta spostato su una porta chiusa (salvato lo stesso)",s==200,(s,j))
check("20.E il punto impostato non risponde: lo stato non e' CONNECTED e in_alto.collegamento resta vero (il guasto non e' nascosto)",wait(lambda:stato()["collegamento"]["stato"]=="WAITING",30) and stato()["in_alto"]["collegamento"] is True,stato().get("collegamento"))
t=time.time();s,j=post("/ascolta-tutto",{},timeout=60)
check("20.H «Ascolta tutto» senza punto che risponde: subito, frase_breve «Nessuna risposta su questa porta.» e la frase intera",s==200 and time.time()-t<8 and j["esito"]=="non_collegato" and j.get("frase_breve")=="Nessuna risposta su questa porta." and j["frase"].startswith("Su questo computer nessun punto di raccolta risponde"),(s,j))
t=time.time();s,j=post("/prova-indirizzo",{"indirizzo":"sala/prova/clima","valore":""},timeout=60)
check("20.H «Prova questo indirizzo» lo stesso",s==200 and time.time()-t<8 and j["esito"]=="non_collegato" and j.get("frase_breve")=="Nessuna risposta su questa porta.",(s,j))
brevi=[x for x in (json.loads(r).get("frase_breve") if r[:1]==b"{" else None for r in RISPOSTE) if x]
check("tutte le frasi corte viste (%d diverse) sono di al massimo 60 caratteri"%len(set(brevi)),len(set(brevi))>=6 and all(len(x)<=60 for x in brevi),sorted(set(brevi)))
stop()
tutte=b"\n".join(RISPOSTE)
check("password salvata: in nessuna risposta (%d risposte)"%len(RISPOSTE),SEGRETA_SALVATA.encode() not in tutte)
check("il gettone non e' in nessuna risposta diversa dalla lettura della configurazione",all(TOKEN.encode() not in r or b'"gettone"' in r for r in RISPOSTE))
log=open(LOG,"rb").read()
check("password salvata: non nel log",SEGRETA_SALVATA.encode() not in log)
check("registro delle modifiche: nessuna riga ha la password",all(SEGRETA_SALVATA not in r[0] for r in sql("select cosa from modifiche")))
ll=log.decode("utf-8","replace")
check("nessuna eccezione non gestita nel log",not re.search(r"Unhandled exception|fail: |Exception:|   at Swiss",ll),[l for l in ll.splitlines() if re.search(r"Unhandled|fail:|Exception:",l)][:5])
print("\nTOTALE: %d controlli, %d riusciti, %d FAIL"%(ok+fail,ok,fail))
sys.exit(1 if fail else 0)
