# v0.4.29 - late notice (disdetta tardiva), over HTTP: received by the last day, last term passed only, reception date and proof, second person
# (four eyes), confirmation, invoices dated after the term, security log. Dates are taken from the program's own list (the server uses today's date).
# Usage (Linux/macOS, needs a pty and a built Release API; no internet, no GeoPackage):
#   python3 tools/test_api_v0429_disdetta.py <repo root> <empty work folder>
# The server must not already be running on port 8765. Exit code 1 if any check fails.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import pty,os,sys,time,subprocess,json,urllib.request,urllib.error,http.cookiejar,shutil,sqlite3,re,base64,datetime,http.client,socket,gzip,zoneinfo
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2]);DB=WORK+"/swissfm.sqlite";DLL=ROOT+"/src/SwissFm.Api/bin/Release/net10.0/SwissFm.Api.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK)
# The server runs from a small site folder: the real schema (symlink) and a synthetic web/dist, so that the static files can be tested without the web build.
SITE=WORK+"/site";os.makedirs(SITE+"/web/dist/assets");os.makedirs(WORK+"/tmp");os.symlink(ROOT+"/db",SITE+"/db")
open(SITE+"/web/dist/index.html","w").write("<!doctype html><title>t</title>")
open(SITE+"/web/dist/assets/index-AbCdEfGh.js","w").write("console.log('x');\n"*4000)
open(SITE+"/web/dist/assets/app-12345678.css","w").write("a{color:red}\n"*2000)
open(SITE+"/web/dist/assets/maplibre-gl-worker.mjs","w").write("export const w=1;\n"*2000)
open(SITE+"/web/dist/assets/style.json","w").write('{"version":8,"layers":[]}'+" "*5000)
env=dict(os.environ,SWISSFM_GPKG=WORK+"/nessun.gpkg",SWISSFM_DB=DB,NO_PROXY="localhost,127.0.0.1",HTTPS_PROXY="http://127.0.0.1:9",https_proxy="http://127.0.0.1:9",TMPDIR=WORK+"/tmp")
B="http://localhost:8765";ok=fail=0
def sec(t):print("\n== "+t)
def check(name,cond,detail=""):
    global ok,fail
    if cond: ok+=1
    else: fail+=1
    print(("  PASS " if cond else "  FAIL ")+name+(" | "+str(detail)[:600] if (detail!="" and not cond) else ""))
def cli(args,secrets=()):
    m,s=pty.openpty();p=subprocess.Popen(["dotnet",DLL]+args,stdin=s,stdout=s,stderr=s,env=env,cwd=SITE);os.close(s)
    for x in secrets: time.sleep(2.5);os.write(m,(x+"\r").encode())
    out=b""
    try:
        while True:
            d=os.read(m,4096)
            if not d:break
            out+=d
    except OSError:pass
    return p.wait(),out.decode(errors="replace").replace("\r","")
def sql(q,a=()):
    c=sqlite3.connect(DB,timeout=20)
    try:
        r=c.execute(q,a).fetchall();c.commit();return r
    finally:c.close()
seq=[0]
def idem():
    seq[0]+=1;return "v0429-test-key-%012d"%seq[0]
def raw(method,path,headers=None,data=None,opener=None):
    c=http.client.HTTPConnection("127.0.0.1",8765,timeout=60);h=dict(headers or {})
    if opener is not None:
        ck=[f"{k.name}={k.value}" for k in opener.jar]
        if ck:h["Cookie"]="; ".join(ck)
    try:
        c.request(method,path,body=data,headers=h);r=c.getresponse();b=r.read();return r.status,{k.lower():v for k,v in r.getheaders()},b
    except Exception as e:return 0,{},repr(e).encode()
    finally:c.close()
class S:
    def __init__(s,user,pw):
        s.jar=http.cookiejar.CookieJar();s.csrf=None;s.status=s.login(user,pw)
    def login(s,u,p):
        c,h,b=raw("POST","/api/auth/login",{"Content-Type":"application/json"},json.dumps({"username":u,"password":p}).encode())
        if c==200:
            s.csrf=json.loads(b)["csrf"]
            m=re.search(r"swissfm_net_sid=([^;]+)",h.get("set-cookie",""));s.jar=[type("K",(),{"name":"swissfm_net_sid","value":m.group(1)})()]
        return c
    def get(s,path):
        c,h,b=raw("GET",path,{},None,s)
        try:return c,json.loads(b or b"null")
        except Exception:return c,b.decode(errors="replace")
    def post(s,path,body,ctype="application/json",csrf=True):
        h={"Content-Type":ctype,"Idempotency-Key":idem()}
        if csrf and s.csrf:h["X-CSRF-Token"]=s.csrf
        c,hh,b=raw("POST",path,h,body if isinstance(body,bytes) else json.dumps(body).encode(),s)
        try:return c,json.loads(b or b"null")
        except Exception:return c,b.decode(errors="replace")
PW={"capo":"Passw0rd-lunga-capo!","anna":"Passw0rd-lunga-anna!","lea":"Passw0rd-lunga-lea!!","ada":"Passw0rd-lunga-ada!!"}

sec("Preparazione")
c,o=cli(["--prepare"]);check("banca dati nuova",c==0,o)
c,o=cli(["--bootstrap-admin","capo"],[PW["capo"],PW["capo"]]);check("amministratore creato",c==0,o)
for u,role in(("anna","MANAGER"),("ada","MANAGER"),("lea","ANALYST")):
    c,o=cli(["--add-user",u,role],[PW[u],PW[u]]);check(f"utente {u} ({role})",c==0,o)
log=open(WORK+"/api.log","wb");server=subprocess.Popen(["dotnet",DLL],env=env,cwd=SITE,stdout=log,stderr=log,stdin=subprocess.DEVNULL)
def stop():
    server.terminate()
    try:server.wait(10)
    except Exception:server.kill()
import atexit;atexit.register(stop)
for _ in range(60):
    time.sleep(0.5)
    if raw("GET","/api/health")[0]==200:break
check("programma avviato",raw("GET","/api/health")[0]==200)
def srvlog():
    log.flush();return open(WORK+"/api.log",encoding="utf-8",errors="replace").read()
capo=S("capo",PW["capo"]);check("accesso amministratore",capo.status==200)
c,j=capo.post("/api/portfolios",{"name":"Portafoglio A"});check("portafoglio creato",c==200,(c,j))
sql("INSERT INTO buildings(egid,name,municipality,canton,source) VALUES(900000001,'Edificio A','Mendrisio','TI','manual')")
Y=datetime.datetime.now(zoneinfo.ZoneInfo("Europe/Zurich")).year
c,j=capo.post("/api/membership",{"portfolio_id":1,"building_id":1,"valid_from":f"{Y-1}-01-01","valid_to":None,"evidence_ref":"Prova"});check("edificio nel portafoglio",c==200,(c,j))
for u in("anna","ada","lea"):
    c,o=cli(["--grant-portfolio",u,"1"]);check(f"{u} autorizzato sul portafoglio 1",c==0,o)
anna=S("anna",PW["anna"]);ada=S("ada",PW["ada"]);lea=S("lea",PW["lea"]);check("accesso di anna, ada e lea",[anna.status,ada.status,lea.status]==[200,200,200])

import calendar
def addm(d,n):
    m=d.month-1+n;y=d.year+m//12;m=m%12+1;return datetime.date(y,m,min(d.day,calendar.monthrange(y,m)[1]))
TODAY=datetime.datetime.now().date()   # the server uses the local date of its own machine
SERVICE=sql("SELECT code FROM services ORDER BY code LIMIT 1")[0][0]

def new_contract(ref,provider="Pulizie Ceresio SA"):
    """A tacit renewal every 12 months with one month's notice, started so that its running term ends in about five months: the term before it
    ended about seven months ago and its last day for a notice is long past (the situation of a late notice)."""
    first=addm(TODAY.replace(day=1),-19)
    c,j=capo.post("/api/contracts",{"portfolio_id":1,"building_id":1,"service_code":SERVICE,"provider":provider,"contract_ref":ref,"valid_from":first.isoformat(),
        "valid_to":(addm(first,12)-datetime.timedelta(days=1)).isoformat(),"document_ref":"Contratto "+ref,"notes":None})
    if c!=200:return None
    cid=j.get("id") or j.get("contract_id")
    c1,j1=capo.post("/api/fm/contract-terms",{"portfolio_id":1,"contract_id":cid,"supplier_id":None,"recurring_chf":None,"billing_period":"YEAR","notice_days":None,"renewal_type":"AUTOMATIC","sla_ref":"","evidence_ref":"Contratto"})
    c2,j2=capo.post("/api/fm/contract-notice",{"portfolio_id":1,"contract_id":cid,"contract_type":"SERVICE","notice_months":1,"renewal_months":12,"termination_rule":"TERM_END","evidence_ref":"art. 8"})
    return cid if (c1,c2)==(200,200) else None
def one(session,cid):
    c,j=session.get("/api/fm/1/contracts")
    for k in("dated","ended","insufficient"):
        for x in j.get(k,[]):
            if x["id"]==cid:return x
    return None
def invoice(ref,date,supplier="Pulizie Ceresio SA",rappen=100000,status="VERIFIED"):
    d=sql("INSERT INTO fm_documents(supplier,document_ref,document_type,document_date,gross_rappen,verification_status,evidence_ref) VALUES(?,?,'INVOICE',?,?,?,'prova') RETURNING id",(supplier,ref,date,rappen,status))[0][0]
    sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('document',?,1,1,'prova')",(d,))
    l=sql("INSERT INTO fm_document_lines(document_id,line_no,service_code,cost_type,gross_rappen,period_start,period_end) VALUES(?,1,?,'OPEX',?,?,?) RETURNING id",(d,SERVICE,rappen,date,date))[0][0]
    sql("INSERT INTO fm_cost_allocations(line_id,building_id,fiscal_year,allocated_rappen,allocation_method,approval_status,evidence_ref) VALUES(?,1,?,?,'DIRECT','APPROVED','prova')",(l,int(date[:4]),rappen))
    return d
def decide(session,cid,term,received=None,proof=None,sent=None,decision="TERMINATE",note=None):
    return session.post("/api/fm/contract-decision",{"portfolio_id":1,"contract_id":cid,"term_end":term,"decision":decision,"sent_on":sent,"note":note,"received_on":received,"proof":proof})
def resolve(session,cid,rid,action,note=None):
    return session.post("/api/fm/contract-late",{"portfolio_id":1,"contract_id":cid,"request_id":rid,"action":action,"note":note})
def iso(d):return d.isoformat()

sec("A. Il termine in corso: disdetta normale, nessuna conferma")
cA=new_contract("T-CORRENTE");check("contratto creato (rinnovo tacito 12 mesi, preavviso 1 mese)",cA is not None)
k=one(anna,cA);prev=k["previous_term"];run_end=k["ends_on"]
check("l'elenco dà il termine in corso e l'ultimo termine passato con il suo ultimo giorno utile",k["state"]=="TERMINABLE" and prev is not None and prev["ends_on"]<iso(TODAY) and prev["notice_by"]<prev["ends_on"],(k["state"],prev))
sent=iso(TODAY-datetime.timedelta(days=1))
c,j=decide(anna,cA,run_end,sent=sent,note="Raccomandata di prova")
k=one(anna,cA)
check("disdetta per il termine in corso: registrata subito (TERMINATED), senza richiesta in attesa",c==200 and k["state"]=="TERMINATED" and k["late_pending"] is None and k["late"] is None,(c,j,k["state"]))
c,j=decide(anna,cA,run_end,decision="REOPEN");check("annullata come ogni decisione",c==200 and one(anna,cA)["state"]=="TERMINABLE",(c,j))

sec("B. Disdetta tardiva: ultimo termine passato, rifiuti con frase chiara")
cB=new_contract("T-TARDIVA");k=one(anna,cB);prev=k["previous_term"];term=prev["ends_on"];lastday=prev["notice_by"];run_end=k["ends_on"]
before=sql("SELECT COUNT(*) FROM fm_contract_decision_v0410")[0][0]
late_recv=iso(datetime.date.fromisoformat(lastday)+datetime.timedelta(days=1))
c,j=decide(anna,cB,term,received=late_recv,proof="Raccomandata n. 98.123")
check("ricezione dopo l'ultimo giorno utile: 400 con «arrivata tardi» e la data che conta",c==400 and "arrivata tardi" in j.get("error","") and "ricevuta" in j.get("error","") and "non quella di spedizione" in j.get("error",""),(c,j))
c,j=decide(anna,cB,term,received=None,proof="Raccomandata n. 98.123")
check("senza data di ricezione: rifiutata, la frase dice che serve la ricezione",c in(400,409) and "ricevuta" in j.get("error",""),(c,j))
c,j=decide(anna,cB,term,received=lastday,proof=None)
check("senza prova: rifiutata, la frase chiede la prova",c==400 and "prova" in j.get("error","") and "10 caratteri" in j.get("error",""),(c,j))
c,j=decide(anna,cB,term,received=lastday,proof="breve")
check("prova troppo corta: rifiutata",c==400 and "10 caratteri" in j.get("error",""),(c,j))
c,j=decide(anna,cB,term,received=iso(TODAY+datetime.timedelta(days=1)),proof="Raccomandata n. 98.123")
check("ricezione futura: rifiutata",c==400 and "futura" in j.get("error",""),(c,j))
c,j=decide(anna,cB,term,received=lastday,proof="Raccomandata n. 98.123",sent=iso(datetime.date.fromisoformat(lastday)+datetime.timedelta(days=2)))
check("spedita dopo la ricezione: rifiutata",c==400 and "prima di essere spedita" in j.get("error",""),(c,j))
older=iso(addm(datetime.date.fromisoformat(term),-12))
c,j=decide(anna,cB,older,received=iso(addm(datetime.date.fromisoformat(lastday),-12)),proof="Raccomandata n. 98.123")
check("il termine prima dell'ultimo passato: rifiutato (resta chiuso), con la ragione vera",c==409 and "già passato" in j.get("error","") and "continuato" in j.get("error",""),(c,j))
c,j=decide(lea,cB,term,received=lastday,proof="Raccomandata n. 98.123");check("un ANALYST non può registrarla: 403",c==403,(c,j))
check("nessun rifiuto ha scritto qualcosa",sql("SELECT COUNT(*) FROM fm_contract_decision_v0410")[0][0]==before and sql("SELECT COUNT(*) FROM sqlite_master WHERE name='fm_contract_late_v0429'")[0][0]==0)

sec("C. Proposta tardiva: in attesa, quattro occhi, conferma")
c,j=decide(anna,cB,term,received=lastday,proof=" Raccomandata n. 98.123 ",sent=iso(datetime.date.fromisoformat(lastday)-datetime.timedelta(days=2)))
check("ricevuta l'ultimo giorno utile, dopo il termine: accettata in attesa",c==200 and j.get("late_status")=="PENDING" and "in attesa di conferma" in j.get("sentence",""),(c,j))
k=one(ada,cB);lp=k["late_pending"]
check("il contratto dice «disdetta tardiva in attesa di conferma» e continua",k["state"]=="TERMINABLE" and k["decision"] is None and k["ends_on"]==run_end and "Disdetta tardiva in attesa di conferma" in k["sentence"] and lp["received_on"]==lastday and lp["proof"]=="Raccomandata n. 98.123" and lp["proposed_by"]=="anna",(k["state"],k["sentence"],lp))
check("per un'altra persona con diritto: can_confirm; per chi l'ha proposta no",lp["can_confirm"] is True and one(anna,cB)["late_pending"]["can_confirm"] is False and one(anna,cB)["late_pending"]["proposed_by_you"] is True and one(lea,cB)["late_pending"]["can_confirm"] is False)
check("l'avviso di Oggi conta la richiesta in attesa",capo.get("/api/fm/1/contracts")[1]["alerts"]["late_pending"]==1)
c,j=decide(ada,cB,term,received=lastday,proof="Raccomandata n. 98.123");check("una seconda proposta mentre una attende: 409",c==409 and "già una disdetta tardiva in attesa" in j.get("error",""),(c,j))
rid=lp["id"]
c,j=resolve(anna,cB,rid,"CONFIRM");check("chi l'ha proposta non può confermarla: 403 «Quattro occhi»",c==403 and "Quattro occhi" in j.get("error",""),(c,j))
c,j=resolve(lea,cB,rid,"CONFIRM");check("un ANALYST non può confermare: 403",c==403,(c,j))
c,j=resolve(capo,cB,rid,"BOH");check("azione sconosciuta: 400",c==400,(c,j))
c,j=resolve(capo,cB,rid,"REJECT");check("rifiutare senza motivo: 400",c==400 and "motivo" in j.get("error",""),(c,j))
c,j=resolve(capo,cB,rid+99,"CONFIRM");check("richiesta inesistente: 409",c==409,(c,j))
check("i rifiuti non hanno scritto nessuna decisione",sql("SELECT COUNT(*) FROM fm_contract_decision_v0410 WHERE contract_id=?",(cB,))[0][0]==0)
for ref,date,sup,st in(("F-1",iso(datetime.date.fromisoformat(term)),"Pulizie Ceresio SA","VERIFIED"),("F-2",iso(datetime.date.fromisoformat(term)+datetime.timedelta(days=10)),"Pulizie Ceresio SA","VERIFIED"),
        ("F-3",iso(datetime.date.fromisoformat(term)+datetime.timedelta(days=40)),"Pulizie  Ceresio  SA","PENDING"),("F-4",iso(datetime.date.fromisoformat(term)+datetime.timedelta(days=15)),"Altro Fornitore SA","VERIFIED"),
        ("F-5",iso(datetime.date.fromisoformat(term)+datetime.timedelta(days=20)),"Pulizie Ceresio SA","REJECTED")):invoice(ref,date,sup,100000,st)
check("prima della conferma nessuna fattura è segnalata",one(capo,cB)["late_invoices"] is None)
c,j=resolve(ada,cB,rid,"CONFIRM","Controllato l'avviso di ritorno");check("un'altra persona conferma: 200",c==200 and j.get("late_status")=="CONFIRMED" and j.get("invoices_after_term")==2,(c,j))
k=one(capo,cB)
check("confermata: il contratto termina all'ultimo termine passato (ENDED) con la frase completa",k["state"]=="ENDED" and k["ends_on"]==term and k["running"] is False and k["late_pending"] is None and k["late"]["confirmed_by"]=="ada" and k["late"]["proposed_by"]=="anna" and "disdetta tardiva" in k["sentence"] and "proposta da anna e confermata da ada" in k["sentence"],(k["state"],k["sentence"]))
inv=k["late_invoices"]
check("fatture dopo il termine: 2 (stesso fornitore, anche scritto con spazi in più; non quelle prima, né di un altro fornitore, né rifiutate)",inv["count"]==2 and [i["document_ref"] for i in inv["items"]]==["F-2","F-3"] and inv["total_chf"]=="2000.00" and "da contestare o stornare" in inv["sentence"],inv)
check("l'avviso di Oggi conta il contratto con fatture da contestare e non c'è più la richiesta in attesa",capo.get("/api/fm/1/contracts")[1]["alerts"]["late_invoices"]==1 and capo.get("/api/fm/1/contracts")[1]["alerts"]["late_pending"]==0)
c,j=resolve(capo,cB,rid,"CONFIRM");check("una richiesta si risolve una volta sola: 409",c==409 and "non è più in attesa" in j.get("error",""),(c,j))
ev=[r[0] for r in sql("SELECT event FROM fm_security_events WHERE event LIKE 'NET_CONTRACT_LATE%' ORDER BY id")]
check("nel registro di sicurezza: proposta e conferma",ev==["NET_CONTRACT_LATE_PROPOSE","NET_CONTRACT_LATE_CONFIRM"],ev)
c,j=decide(ada,cB,term,decision="REOPEN",note="Prova non valida");k=one(capo,cB)
check("si annulla come ogni decisione: il contratto continua, il termine è di nuovo proponibile, niente fatture segnalate",c==200 and k["state"]=="TERMINABLE" and k["late"] is None and k["late_invoices"] is None and k["previous_term"]["ends_on"]==term,(c,j,k["state"]))

sec("D. Rifiuto, annullo e richiesta superata")
c,j=decide(anna,cB,term,received=lastday,proof="Raccomandata n. 98.123");rid2=one(anna,cB)["late_pending"]["id"]
c,j=resolve(ada,cB,rid2,"REJECT","Avviso di ritorno non trovato");k=one(anna,cB)
check("rifiutata con il motivo: il contratto continua, il termine è di nuovo proponibile",c==200 and j.get("late_status")=="REJECTED" and k["late_pending"] is None and k["state"]=="TERMINABLE" and k["previous_term"]["ends_on"]==term,(c,j))
c,j=decide(anna,cB,term,received=lastday,proof="Raccomandata n. 98.123");rid3=one(anna,cB)["late_pending"]["id"]
c,j=resolve(anna,cB,rid3,"REJECT","Data sbagliata, la rifaccio");check("chi l'ha proposta può rifiutarla",c==200 and j.get("late_status")=="REJECTED",(c,j))
c,j=decide(anna,cB,term,received=lastday,proof="Raccomandata n. 98.123");rid4=one(anna,cB)["late_pending"]["id"]
c,j=decide(anna,cB,term,decision="REOPEN",note="Proposta per errore");k=one(anna,cB)
check("«annulla la decisione» ritira la richiesta in attesa",c==200 and j.get("late_status")=="CANCELLED" and k["late_pending"] is None,(c,j))
check("storico: 2 rifiutate, 1 confermata poi ripresa, 1 annullata; nessuna cancellata",sql("SELECT status,COUNT(*) FROM fm_contract_late_v0429 GROUP BY status ORDER BY status")==[("CANCELLED",1),("CONFIRMED",1),("REJECTED",2)],sql("SELECT status,COUNT(*) FROM fm_contract_late_v0429 GROUP BY status"))
# a request overtaken by time: the term stops being the last one passed
c,j=decide(anna,cB,term,received=lastday,proof="Raccomandata n. 98.123");rid5=one(anna,cB)["late_pending"]["id"]
sql("UPDATE fm_contract_late_v0429 SET term_end=? WHERE id=?",(iso(addm(datetime.date.fromisoformat(term),-12)),rid5))   # as if the term had slipped back
k=one(anna,cB)
check("richiesta il cui termine non è più l'ultimo passato: segnata superata, non confermabile",k["late_pending"]["stale"] is True and k["late_pending"]["can_confirm"] is False and "non si può più confermare" in k["sentence"],k["late_pending"])
c,j=resolve(ada,cB,rid5,"CONFIRM");check("confermarla: 409 con la frase",c==409 and "non è più l'ultimo termine passato" in j.get("error",""),(c,j))
c,j=resolve(ada,cB,rid5,"REJECT","Superata dal tempo");check("rifiutarla invece si può",c==200,(c,j))

sec("E. Letture e isolamento")
c,j=lea.get("/api/fm/1/contracts");check("un ANALYST legge l'elenco con i campi nuovi",c==200 and all("late_pending" in x for x in j["dated"]),c)
c,j=capo.post("/api/fm/contract-late",{"portfolio_id":1,"contract_id":999999,"request_id":1,"action":"CONFIRM"});check("contratto inesistente: 403",c==403,(c,j))
c,j=capo.post("/api/fm/contract-late",b"{}",ctype="text/plain");check("Content-Type sbagliato: 415",c==415,(c,j))

print(f"\nTOTALE PASS={ok} FAIL={fail}");sys.exit(1 if fail else 0)
