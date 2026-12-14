# v0.4.29 - portfolio: the manager adds buildings to his own portfolios only; «Togli dal portafoglio» (the building stays in the history);
# rules of the manager (own addition, no interventions, no costs), the administrator always; 409 with stable code and Italian sentence;
# idempotency; put back = reactivate; a removed building is absent from lists. No internet, no GeoPackage: only buildings already in the database.
# Usage (Linux/macOS, needs a pty and a built Release API):
#   python3 tools/test_api_v0429_portfolio.py <repo root> <empty work folder>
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
    def post(s,path,body,ctype="application/json",csrf=True,key=None):
        h={"Content-Type":ctype,"Idempotency-Key":key or idem()}
        if csrf and s.csrf:h["X-CSRF-Token"]=s.csrf
        c,hh,b=raw("POST",path,h,body if isinstance(body,bytes) else json.dumps(body).encode(),s)
        try:return c,json.loads(b or b"null")
        except Exception:return c,b.decode(errors="replace")
PW={"capo":"Passw0rd-lunga-capo!","anna":"Passw0rd-lunga-anna!","lea":"Passw0rd-lunga-lea!!","bruno":"Passw0rd-lunga-bruno!"}

sec("Preparazione")
c,o=cli(["--prepare"]);check("banca dati nuova",c==0,o)
c,o=cli(["--bootstrap-admin","capo"],[PW["capo"],PW["capo"]]);check("amministratore creato",c==0,o)
for u,role in(("anna","MANAGER"),("lea","ANALYST"),("bruno","MANAGER")):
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
T=datetime.date.today();D=lambda n:(T+datetime.timedelta(days=n)).isoformat();Y=T.year
c,j=capo.post("/api/portfolios",{"name":"Portafoglio 1"});P1=j.get("id") if isinstance(j,dict) else None
c,j=capo.post("/api/portfolios",{"name":"Portafoglio 2"});P2=j.get("id") if isinstance(j,dict) else None
check("due portafogli",P1==1 and P2==2,(P1,P2))
EG={}
for egid,name in((900000001,"Edificio Uno Via Prova 1"),(900000002,"Edificio Due Via Prova 2"),(900000003,"Edificio Tre Via Prova 3"),(900000004,"Edificio Quattro Via Prova 4"),(900000005,"Edificio Cinque Via Prova 5"),(900000006,"Edificio Sei Via Prova 6")):
    sql("INSERT INTO buildings(egid,name,municipality,canton,source) VALUES(?,?,'Mendrisio','TI','manual')",(egid,name));EG[egid]=sql("SELECT id FROM buildings WHERE egid=?",(egid,))[0][0]
# 900000001 is in portfolio 2 only (so adding it to portfolio 1 is «shared»); the others are in no portfolio
c,j=capo.post("/api/membership",{"portfolio_id":P2,"building_id":EG[900000001],"valid_from":f"{Y-1}-01-01","valid_to":None,"evidence_ref":"Prova"});check("edificio 1 nel portafoglio 2",c==200,(c,j))
for u,p in(("anna","1"),("lea","1"),("bruno","2")):
    c,o=cli(["--grant-portfolio",u,p]);check(f"{u} autorizzato sul portafoglio {p}",c==0,o)
anna=S("anna",PW["anna"]);lea=S("lea",PW["lea"]);bruno=S("bruno",PW["bruno"])
check("accesso di anna, lea, bruno",[anna.status,lea.status,bruno.status]==[200,200,200])
def add(who,pid,egid,key=None,**kw):return who.post("/api/buildings/add",{"portfolio_id":pid,"egid":egid,**kw},key=key)
def rem(who,pid,egid,key=None):return who.post("/api/buildings/remove",{"portfolio_id":pid,"building_id":EG[egid]},key=key)
def listed(who,pid,egid,year=None):
    c,j=who.get(f"/api/portfolio/{pid}/overview"+(f"?year={year}" if year else ""));
    return c==200 and any(b["id"]==EG[egid] for b in j["buildings"])
def code_of(j):return j.get("code") if isinstance(j,dict) else None

sec("Aggiungere: il responsabile solo sul suo portafoglio")
c,j=add(anna,P1,900000001,valid_from=f"{Y-1}-01-01");check("manager aggiunge al suo portafoglio (edificio noto, in un altro portafoglio: shared)",c==200 and j.get("shared") is True and j.get("created") is False and j.get("reactivated") is False,(c,j))
check("added_by è il manager",sql("SELECT added_by FROM portfolio_buildings WHERE portfolio_id=1 AND building_id=?",(EG[900000001],))[0][0]==2)
c,j=add(anna,P2,900000002);check("manager su un portafoglio non suo: 403",c==403 and j.get("code")=="FORBIDDEN",(c,j))
c,j=add(bruno,P1,900000002);check("manager di un altro portafoglio su questo: 403",c==403,(c,j))
c,j=add(lea,P1,900000002);check("analyst: 403",c==403,(c,j))
c,j=add(anna,999,900000002);check("manager su un portafoglio inesistente: 403 (non si dice se esiste)",c==403,(c,j))
check("nessun edificio scritto dai rifiuti",sql("SELECT count(*) FROM portfolio_buildings WHERE building_id IN (?,?)",(EG[900000002],EG[900000003]))[0][0]==0)
c,j=anna.get("/api/portfolio/1/egid-status?egids=900000001,900000002,900000099");its={i["egid"]:i for i in j.get("items",[])} if c==200 else {}
check("egid-status per il manager sul suo portafoglio",c==200 and its.get(900000001,{}).get("in_portfolio") is True and its[900000002]["known"] is True and its[900000002]["in_portfolio"] is False and its[900000099]["known"] is False,(c,j))
check("egid-status: manager su un portafoglio non suo 403, analyst 403, altro manager 403",[anna.get("/api/portfolio/2/egid-status?egids=1")[0],lea.get("/api/portfolio/1/egid-status?egids=1")[0],bruno.get("/api/portfolio/1/egid-status?egids=1")[0]]==[403,403,403])
c,j=capo.get("/api/portfolio/1/egid-status?egids=900000001");check("egid-status per l'amministratore invariato",c==200 and j["items"][0]["in_portfolio"] is True,(c,j))
c,j=anna.get(f"/api/portfolio/1/building/{EG[900000001]}/membership");check("membership: il manager vede can_remove",c==200 and j.get("can_remove") is True and j.get("can_change") is False,(c,j))

sec("Togliere: il responsabile, edificio aggiunto da lui, senza interventi né costi")
c,j=add(anna,P1,900000002,valid_from=f"{Y-1}-01-01");check("anna aggiunge l'edificio 2",c==200,(c,j))
check("l'edificio 2 è nell'elenco del portafoglio 1",listed(anna,P1,900000002))
k1="rem-key-000000000001"
c,j=rem(anna,P1,900000002,key=k1);check("anna toglie l'edificio 2: 200, removed, valid_to ieri",c==200 and j.get("removed") is True and j.get("valid_to")==D(-1) and j.get("removed_on")==D(0),(c,j))
c2,j2=rem(anna,P1,900000002,key=k1);check("stessa chiave e stesso corpo: stessa risposta",c2==200 and j2==j,(c2,j2))
c2,j2=anna.post("/api/buildings/remove",{"portfolio_id":P1,"building_id":EG[900000003]},key=k1);check("stessa chiave e corpo diverso: 409",c2==409,(c2,j2))
c2,j2=rem(anna,P1,900000002);check("nuova chiave su un edificio già tolto: 409 BUILDING_NOT_IN_PORTFOLIO con frase",c2==409 and code_of(j2)=="BUILDING_NOT_IN_PORTFOLIO" and "non è in questo portafoglio" in j2.get("error",""),(c2,j2))
r=sql("SELECT valid_to,removed_at,removed_by FROM portfolio_buildings WHERE building_id=?",(EG[900000002],))
check("storico: legame chiuso con data e autore, edificio ancora in banca dati",r==[(D(-1),D(0),2)] and sql("SELECT count(*) FROM buildings WHERE id=?",(EG[900000002],))[0][0]==1,r)
check("un edificio tolto sparisce dall'elenco (overview)",not listed(anna,P1,900000002) and not listed(capo,P1,900000002))
check("... e la sua scheda gestionale non è più aperta (403)",anna.get(f"/api/portfolio/1/building/{EG[900000002]}/management")[0]==403)
c,j=anna.get("/api/portfolio/1/egid-status?egids=900000002");check("egid-status: noto, non nel portafoglio",c==200 and j["items"][0]["known"] and not j["items"][0]["in_portfolio"],(c,j))
check("registro di sicurezza e attività",sql("SELECT count(*) FROM fm_security_events WHERE event='NET_REMOVE_BUILDING' AND actor_user_id=2")[0][0]==1 and sql("SELECT count(*) FROM fm_activity_log_v030 WHERE operation='MEMBERSHIP_REMOVED' AND actor_id=2")[0][0]==1)
mid=sql("SELECT id FROM portfolio_buildings WHERE building_id=?",(EG[900000002],))[0][0]
c,j=add(anna,P1,900000002);check("rimettere = aggiungere di nuovo: riattiva lo stesso legame",c==200 and j.get("reactivated") is True and j.get("membership_id")==mid,(c,j))
check("nessun duplicato, di nuovo nell'elenco",sql("SELECT count(*) FROM portfolio_buildings WHERE building_id=?",(EG[900000002],))[0][0]==1 and listed(anna,P1,900000002) and sql("SELECT valid_to,removed_at,removed_by FROM portfolio_buildings WHERE id=?",(mid,))==[(None,None,None)])
c,j=add(anna,P1,900000002);check("aggiungere un edificio già nel portafoglio: 409 come prima",c==409 and "già in questo portafoglio" in j.get("error",""),(c,j))
c,j=rem(anna,P1,900000002);check("tolto una seconda volta (dopo il ritorno)",c==200,(c,j))

sec("Togliere: i casi riservati all'amministratore (409 con codice e frase)")
c,j=rem(anna,P1,900000001);check("edificio condiviso aggiunto da anna, senza nulla collegato: si toglie, resta nell'altro portafoglio",c==200 and listed(capo,P2,900000001) and not listed(capo,P1,900000001),(c,j))
check("storico dell'anno scorso ancora consultabile dopo la rimozione (stesso legame chiuso, nessuna riga cancellata)",listed(capo,P1,900000001,Y-1) and sql("SELECT count(*) FROM portfolio_buildings WHERE building_id=? AND portfolio_id=1",(EG[900000001],))[0][0]==1,sql("SELECT * FROM portfolio_buildings"))
c,j=add(capo,P1,900000003,valid_from=f"{Y-1}-01-01");check("capo aggiunge l'edificio 3",c==200,(c,j))
c,j=rem(anna,P1,900000003);check("manager su edificio aggiunto da altri: 409 REMOVE_NOT_ADDED_BY_YOU",c==409 and code_of(j)=="REMOVE_NOT_ADDED_BY_YOU" and j.get("error")=="Questo edificio non l'hai aggiunto tu: solo l'amministratore può toglierlo." and j.get("request_id"),(c,j))
c,j=add(anna,P1,900000004,valid_from=f"{Y-1}-01-01");check("anna aggiunge l'edificio 4",c==200)
for i in range(3):
    c,j=anna.post("/api/fm/orders",{"portfolio_id":1,"building_id":EG[900000004],"asset_id":None,"plan_id":None,"title":f"Intervento {i}","description":"x","priority":"NORMAL","order_type":"CORRECTIVE","due_on":None,"evidence_ref":"Segnalazione","assignee":None})
    if c!=200:break
check("tre interventi sull'edificio 4",c==200 and sql("SELECT count(*) FROM fm_work_orders_v030 WHERE building_id=?",(EG[900000004],))[0][0]==3,(c,j))
c,j=rem(anna,P1,900000004);check("con 3 interventi: 409 REMOVE_HAS_INTERVENTIONS e la frase del proprietario",c==409 and code_of(j)=="REMOVE_HAS_INTERVENTIONS" and j.get("error")=="L'edificio ha già 3 interventi: solo l'amministratore può toglierlo.",(c,j))
check("l'edificio 4 è ancora nell'elenco",listed(anna,P1,900000004))
c,j=add(anna,P1,900000005,valid_from=f"{Y-1}-01-01");check("anna aggiunge l'edificio 5",c==200)
sql("INSERT INTO fm_contracts(building_id,service_code,provider,contract_ref,valid_from,document_ref) VALUES(?,'PUL','Fornitore SA','K-1',?, 'doc')",(EG[900000005],f"{Y-1}-01-01"))
sql("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('contract',(SELECT max(id) FROM fm_contracts),1,1,'test')")
c,j=rem(anna,P1,900000005);check("con un contratto: 409 REMOVE_HAS_COSTS con frase",c==409 and code_of(j)=="REMOVE_HAS_COSTS" and j.get("error")=="L'edificio ha già 1 contratto: solo l'amministratore può toglierlo.",(c,j))
c,j=rem(lea,P1,900000005);check("analyst: 403",c==403,(c,j))
c,j=rem(bruno,P1,900000005);check("manager di un altro portafoglio: 403",c==403,(c,j))
c,j=rem(anna,P1,900000006);check("edificio non nel portafoglio: 409 BUILDING_NOT_IN_PORTFOLIO",c==409 and code_of(j)=="BUILDING_NOT_IN_PORTFOLIO",(c,j))
c,j=anna.post("/api/buildings/remove",{"portfolio_id":P1,"building_id":987654});check("edificio inesistente: 404",c==404,(c,j))
c,j=anna.post("/api/buildings/remove",{"portfolio_id":P1,"building_id":EG[900000005]},key="short");check("senza chiave valida: 400",c==400,(c,j))
c,j=rem(capo,P1,900000004);check("l'amministratore toglie l'edificio 4 anche con 3 interventi",c==200 and j.get("removed") is True,(c,j))
check("gli interventi restano in banca dati; l'edificio 4 non è più nell'elenco",sql("SELECT count(*) FROM fm_work_orders_v030 WHERE building_id=?",(EG[900000004],))[0][0]==3 and not listed(capo,P1,900000004))
c,j=capo.get("/api/fm/1/orders?building="+str(EG[900000004]));check("... e non compare in «Oggi»/interventi del portafoglio",c in(200,403,404) and (c!=200 or not any(o.get("building_id")==EG[900000004] for o in (j.get("items") or j.get("orders") or []))),(c,str(j)[:300]))
c,j=rem(capo,P1,900000005);check("l'amministratore toglie l'edificio 5 con un contratto",c==200,(c,j))
c,j=add(capo,P1,900000005);check("l'amministratore lo rimette: riattivato",c==200 and j.get("reactivated") is True,(c,j))
c,j=add(capo,P1,900000006,valid_from=D(0));check("capo aggiunge l'edificio 6 con ingresso oggi",c==200,(c,j))
c,j=rem(capo,P1,900000006);check("tolto lo stesso giorno: periodo di lunghezza zero (ieri), edificio fuori dall'elenco",c==200 and not listed(capo,P1,900000006) and sql("SELECT valid_from,valid_to FROM portfolio_buildings WHERE building_id=?",(EG[900000006],))==[(D(-1),D(-1))],(c,j))
c,j=add(capo,P1,900000006);check("... e rimesso: stesso legame",c==200 and j.get("reactivated") is True and sql("SELECT count(*) FROM portfolio_buildings WHERE building_id=?",(EG[900000006],))[0][0]==1,(c,j))
c,j=lea.get("/api/portfolio/1/overview");check("l'analyst vede l'elenco senza i tolti",c==200 and not any(b["id"]==EG[900000004] for b in j["buildings"]),c)
check("senza Content-Type JSON: 415",capo.post("/api/buildings/remove",json.dumps({"portfolio_id":1,"building_id":1}).encode(),ctype="text/plain")[0]==415)
check("senza sessione: 401",raw("POST","/api/buildings/remove",{"Content-Type":"application/json","Idempotency-Key":"x"*20},b"{}")[0]==401)
check("nessun errore 500 né eccezione non gestita nel registro del programma",not re.search(r"Unhandled|Request failed| 500 ",srvlog()),srvlog()[-800:])

print(f"\nTOTALE PASS={ok} FAIL={fail}");sys.exit(1 if fail else 0)
