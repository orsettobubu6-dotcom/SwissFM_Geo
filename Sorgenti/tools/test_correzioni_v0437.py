# v0.4.37 - correzioni dopo la revisione del 03.12.2026 (rilievo SP-1): «Prova» dell'indirizzo e «Ascolta tutto» durano AL MASSIMO 30 secondi IN TUTTO, collegamento compreso.
# Il programma vero (`dotnet <dll>`), un broker MQTT vero (amqtt, porta 18885) e, davanti, un passaggio (porta 18889) che ritarda di 2,5 secondi la prima risposta del broker
# (il CONNACK): prima della correzione i due tempi si sommavano (32,5 s). HTTP sulla porta 18766 (le porte vietate non si usano mai).
# Uso (serve un Raccoglitore Release costruito, `pip install amqtt paho-mqtt`):
#   python3 tools/test_correzioni_v0437.py <radice del repository> <cartella di lavoro vuota>
# Esce con 1 se un controllo fallisce.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os,sys
ROOT=os.path.abspath(sys.argv[1])
# the same helpers as tools/test_uso_v0436.py (process, HTTP with the token, real broker): its lines from the imports to the last helper, nothing of its checks
src=open(ROOT+"/tools/test_uso_v0436.py",encoding="utf-8").read().split("\n")
first=next(i for i,l in enumerate(src) if l.startswith("import http.client"));last=next(i for i,l in enumerate(src) if l.startswith("broker=BrokerT("))
exec(compile("\n".join(src[first:last]),"helpers_v0436","exec"))
RITARDO=2.5;PASSAGGIO=18889
def passaggio():
    srv=socket.socket();srv.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1);srv.bind(("127.0.0.1",PASSAGGIO));srv.listen(20)
    def pipe(a,b,delay_first):
        first=True
        try:
            while True:
                d=a.recv(65536)
                if not d:break
                if first and delay_first:time.sleep(RITARDO)
                first=False;b.sendall(d)
        except Exception:pass
        finally:
            for x in (a,b):
                try:x.close()
                except Exception:pass
    def serve():
        while True:
            try:c,_=srv.accept()
            except Exception:return
            try:u=socket.create_connection(("127.0.0.1",MQTT_PORT),5)
            except Exception:
                c.close();continue
            threading.Thread(target=pipe,args=(c,u,False),daemon=True).start()
            threading.Thread(target=pipe,args=(u,c,True),daemon=True).start()   # broker -> program: the first answer (CONNACK) is late
    threading.Thread(target=serve,daemon=True).start();return srv
broker=BrokerT(MQTT_PORT);broker.start();passaggio()

sec("SP-1 · il limite di 30 secondi comprende il collegamento")
start();check("il programma risponde",wait(up,40))
TOKEN=leggi_cfg()["gettone"]
check("versione 0.4.44.24",stato().get("versione")=="0.4.44.24",stato().get("versione"))
s,j=post("/punto",{"indirizzo":"localhost","porta":PASSAGGIO,"utente":"","password_azione":"mantieni","tls":False})
check("punto di raccolta salvato dietro il passaggio lento",s==200,(s,j))
t=time.time();s,j=post("/prova-collegamento",{"indirizzo":"localhost","porta":PASSAGGIO,"utente":"","tls":False,"password":""},timeout=30);dt=time.time()-t
check("il passaggio ritarda davvero il collegamento (almeno %.1f s) e il collegamento riesce"%RITARDO,s==200 and j.get("riuscita") is True and dt>=RITARDO-0.2,(s,j,dt))
before=(sql("select count(*) from letture")[0][0],sql("select count(*) from scarti")[0][0],sql("select count(*) from modifiche")[0][0])
t=time.time();s,j=post("/ascolta-tutto",{},timeout=60);dt=time.time()-t
info("«Ascolta tutto» con CONNACK in ritardo di %.1f s: %.2f s, esito %s"%(RITARDO,dt,j.get("esito")))
check("«Ascolta tutto»: in tutto al massimo 30 secondi (piu' la chiusura: < 31 s), non 30 + il collegamento",s==200 and 27.0<=dt<31.0,(s,dt,j))
check("«Ascolta tutto»: nessun messaggio, detto con i 30 secondi",j.get("esito")=="nessun_messaggio" and "30 secondi" in j.get("frase",""),j)
t=time.time();s,j=post("/prova-indirizzo",{"indirizzo":"e/muto/x","valore":""},timeout=60);dt2=time.time()-t
info("«Prova» dell'indirizzo con CONNACK in ritardo: %.2f s, esito %s"%(dt2,j.get("esito")))
check("«Prova» dell'indirizzo: in tutto al massimo 30 secondi (< 31 s)",s==200 and 27.0<=dt2<31.0,(s,dt2,j))
check("«Prova» dell'indirizzo: nessun messaggio, detto con i 30 secondi",j.get("esito")=="nessun_messaggio" and "30 secondi" in j.get("frase",""),j)
th=pub_for("e/vivo/x","421",8)
t=time.time();s,j=post("/prova-indirizzo",{"indirizzo":"e/vivo/x","valore":""},timeout=60);dt3=time.time()-t;th.join()
check("«Prova» risponde ancora subito quando un messaggio arriva (ben prima dei 30 s)",s==200 and j.get("esito")=="messaggio" and dt3<12,(s,dt3,j))
after=(sql("select count(*) from letture")[0][0],sql("select count(*) from scarti")[0][0],sql("select count(*) from modifiche")[0][0])
check("le prove non hanno scritto nulla (letture, scarti, modifiche)",before==after,(before,after))
stop();broker.stop()
ll=open(LOG,"rb").read().decode("utf-8","replace")
check("nessuna eccezione non gestita nel log",not re.search(r"Unhandled exception|fail: |   at Swiss",ll),[l for l in ll.splitlines() if re.search(r"Unhandled|fail:",l)][:5])
print("\nTOTALE: %d controlli, %d riusciti, %d FAIL"%(ok+fail,ok,fail))
sys.exit(1 if fail else 0)
