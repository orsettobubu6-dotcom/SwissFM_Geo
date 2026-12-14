# v0.3.21 - new installation end to end: one administrator, a second user, portfolio grants, a real four-eyes budget approval.
# Usage (Linux/macOS, needs a pty and a built Release API): python3 tools/test_users_four_eyes_v0321.py <repo root> <GeoPackage> <empty work folder>
# The server must not already be running on port 8765.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import pty,os,sys,time,subprocess,json,urllib.request,http.cookiejar,shutil,sqlite3
ROOT=sys.argv[1];WORK=sys.argv[3];DB=WORK+"/swissfm.sqlite";DLL=ROOT+"/src/SwissFm.Api/bin/Release/net10.0/SwissFm.Api.dll"
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK)
env=dict(os.environ,SWISSFM_GPKG=sys.argv[2],SWISSFM_DB=DB,NO_PROXY="localhost,127.0.0.1")
ok=fail=0
def check(name,cond,detail=""):
    global ok,fail
    if cond: ok+=1
    else: fail+=1
    print(("PASS " if cond else "FAIL ")+name+(" | "+str(detail)[:200] if (detail and not cond) else ""))
def cli(args,secrets=()):
    m,s=pty.openpty();p=subprocess.Popen(["dotnet",DLL]+args,stdin=s,stdout=s,stderr=s,env=env,cwd=ROOT);os.close(s)
    for x in secrets: time.sleep(2.5);os.write(m,(x+"\r").encode())
    out=b""
    try:
        while True:
            d=os.read(m,4096)
            if not d:break
            out+=d
    except OSError:pass
    return p.wait(),out.decode(errors="replace").replace("\r","")
class S:
    def __init__(s):s.o=urllib.request.build_opener(urllib.request.ProxyHandler({}),urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()));s.csrf=None
    def call(s,method,path,body=None):
        r=urllib.request.Request("http://localhost:8765"+path,method=method,data=None if body is None else json.dumps(body).encode(),headers={"Content-Type":"application/json",**({"X-CSRF-Token":s.csrf} if s.csrf else {})})
        try:
            with s.o.open(r) as x:return x.status,json.loads(x.read() or b"null")
        except urllib.error.HTTPError as e:
            t=e.read().decode(errors="replace")
            try:return e.code,json.loads(t)
            except Exception:return e.code,t
    def login(s,u,p):
        c,j=s.call("POST","/api/auth/login",{"username":u,"password":p});s.csrf=j.get("csrf") if isinstance(j,dict) else None;return c
P1,P2="Passw0rd-lunga-1!","Passw0rd-lunga-2!"
c,o=cli(["--status"]);check("stato: database assente",("ASSENTE" in o),o)
c,o=cli(["--prepare"]);check("prepare crea il database nuovo",c==0 and "Creato" in o,o)
c,o=cli(["--status"]);check("stato: aggiornato",("AGGIORNATO" in o and "DA AGGIORNARE" not in o),o)
c,o=cli(["--add-user","revisore","MANAGER","tutti"],[P2,P2]);check("add-user rifiutato senza amministratore",c!=0 and "bootstrap" in o,o)
c,o=cli(["--bootstrap-admin","admin"],[P1,P1]);check("bootstrap admin",c==0,o)
srv=subprocess.Popen(["dotnet",DLL],env=env,cwd=ROOT,stdout=open(WORK+"/api.log","w"),stderr=subprocess.STDOUT);time.sleep(7)
try:
    check("avviso di avvio: un solo utente","un solo utente" in open(WORK+"/api.log").read())
    a=S();check("login admin",a.login("admin",P1)==200)
    c,j=a.call("POST","/api/portfolios",{"name":"Portafoglio di prova"});pid=j["id"] if c==200 else 0;check("admin crea portafoglio",c==200,j)
    Y=2026
    c,j=a.call("POST","/api/fm/budgets",{"portfolio_id":pid,"building_id":None,"year":Y,"cost_type":"OPEX","service_code":None,"amount_chf":"120000.00","evidence_ref":"Preventivo 2026 CdA"});bid=j.get("id",0) if c==200 else 0;check("admin crea budget in bozza",c==200,j)
    c,j=a.call("POST","/api/fm/budgets/approve",{"portfolio_id":pid,"budget_id":bid,"evidence_ref":"Verbale CdA"});check("admin NON può approvare il proprio budget (quattro occhi)",c in(400,403,409),(c,j))
    c,o=cli(["--add-user","revisore","MANAGER"],[P2,"altra-password-123"]*3);check("password ripetuta diversa tre volte: rifiuto",c!=0 and "coincidono" in o,o)
    c,o=cli(["--add-user","revisore","CAPO"],[P2,P2]);check("ruolo sconosciuto: rifiuto",c!=0,o)
    c,o=cli(["--add-user","revisore","MANAGER"],["corta"]*3);check("password corta tre volte: rifiuto",c!=0,o)
    c,o=cli(["--add-user","revisore","MANAGER"],[P2,P2]);check("add-user senza portafogli",c==0 and "nessuno" in o,o)
    c,o=cli(["--add-user","revisore","MANAGER"],[P2,P2]);check("nome doppio: rifiuto",c!=0 and "in uso" in o,o)
    r=S();check("login revisore",r.login("revisore",P2)==200)
    c,j=r.call("GET","/api/portfolios");check("revisore senza permesso non vede portafogli",c==200 and j==[],j)
    c,j=r.call("POST","/api/fm/budgets/approve",{"portfolio_id":pid,"budget_id":bid,"evidence_ref":"Verbale CdA"});check("revisore senza permesso non approva",c in(403,404),(c,j))
    c,o=cli(["--grant-portfolio","revisore","999"]);check("grant portafoglio inesistente: rifiuto",c!=0,o)
    c,o=cli(["--grant-portfolio","nessuno","tutti"]);check("grant utente inesistente: rifiuto",c!=0,o)
    c,o=cli(["--grant-portfolio","revisore","tutti"]);check("grant tutti: 1 aggiunto",c==0 and "aggiunti: 1" in o,o)
    c,o=cli(["--grant-portfolio","revisore","tutti"]);check("grant ripetuto: 0 aggiunti",c==0 and "aggiunti: 0" in o and "totale: 1" in o,o)
    c,j=r.call("GET","/api/portfolios");check("revisore ora vede il portafoglio",c==200 and len(j)==1,j)
    c,j=r.call("POST","/api/fm/budgets/approve",{"portfolio_id":pid,"budget_id":bid,"evidence_ref":"Verbale CdA 12.01.2026"});check("revisore approva il budget: doppia approvazione conclusa",c==200,(c,j))
    c,j=a.call("GET",f"/api/fm/{pid}/costs/board?year={Y}");check("pagina Costi mostra il budget approvato",c==200 and "120000" in json.dumps(j).replace(".0","").replace(",",""),json.dumps(j)[:300])
    c,o=cli(["--add-user","lettore","ANALYST","tutti"],[P2,P2]);check("add-user ANALYST con tutti",c==0 and "Portafoglio di prova" in o,o)
    c,o=cli(["--list-users"]);print(o.strip());check("elenco utenti",c==0 and o.count("\n")>=3 and "tutti (1)" in o,o)
    l=S();l.login("lettore",P2);c,j=l.call("POST","/api/fm/budgets",{"portfolio_id":pid,"building_id":None,"year":Y,"cost_type":"OPEX","service_code":None,"amount_chf":"1.00","evidence_ref":"x"});check("ANALYST resta in sola lettura",c in(401,403),(c,j))
finally:
    srv.terminate();srv.wait()
srv=subprocess.Popen(["dotnet",DLL],env=env,cwd=ROOT,stdout=open(WORK+"/api2.log","w"),stderr=subprocess.STDOUT);time.sleep(6);srv.terminate();srv.wait()
check("avviso di avvio sparito con due utenti","un solo utente" not in open(WORK+"/api2.log").read())
d=sqlite3.connect(DB);print(d.execute("select action,count(*) from fm_audit_log where action like 'NET_USER_CREATE' or action like 'NET_PORTFOLIO_GRANT' group by 1").fetchall() if d.execute("select 1 from sqlite_master where name='fm_audit_log'").fetchone() else "tabella registro con altro nome")
print(f"TOTALE PASS={ok} FAIL={fail}")
