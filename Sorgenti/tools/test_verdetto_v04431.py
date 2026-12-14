# v0.4.43.1 (fase D, design 26.3) - «verdetto v2» sul programma vero: il programma costruito come processo (`dotnet <dll>`), l'interfaccia HTTP sulla porta 18766, nessun broker, RACCOGLITORE_SENZA_BROWSER=1.
#   - la rotta /api/verdetto e /pagina/verdetto: il metodo predefinito e' «verdetto v2», «metodo=v1» da' i numeri della 0.4.42, un altro valore e' 400;
#   - D.1 (pagina, JSON e CSV): la risposta JSON porta la copertura (ore teoriche e comparabili, giorni e mesi contati, buchi, quota del buco maggiore, osservazioni utili, soglia DA CONFERMARE) e la versione del metodo;
#     il CSV porta la riga «# Copertura:» e «# Metodo: verdetto v2»;
#   - MAT431-015 (seconda meta'): i numeri sono ricalcolati da un programma indipendente (tools/ricalcolo_verdetto.py) SOLO dal CSV, per v1 e per v2: mesi, giorni, NMBE e CV(RMSE) mostrati uguali, esito uguale, copertura uguale;
#   - un archivio con soli 20 giorni di gennaio: v1 giudica sui giorni (copertura 22.2 %: il buco), v2 dice «non calcolabile» con la frase della copertura (soglia DA CONFERMARE DAL PROPRIETARIO).
# Uso: python3 tools/test_verdetto_v04431.py <radice del repository> <cartella di lavoro vuota>      Esce con 1 se un controllo fallisce.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import http.client as _hc
import os,sys,time,subprocess,json,shutil,sqlite3,re,datetime,signal,io,zipfile,urllib.parse,csv
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2])
DLL=os.environ.get("SWISSFM_DLL") or ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
SALVA=os.environ.get("SWISSFM_SALVA_CONFRONTO")   # only to produce the stored expected value with a build of 0.4.41
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK+"/data/modelli")
DATA=WORK+"/data";CFG=DATA+"/sensori.json";DB=DATA+"/sensori.sqlite";LOG=WORK+"/raccoglitore.log"
HTTP_PORT=18766;HOSTP="127.0.0.1:%d"%HTTP_PORT
KEY="chiave-di-prova-04431-abcdefghijklmnop"
env=dict(os.environ,RACCOGLITORE_CONFIG=CFG,RACCOGLITORE_DB=DB,RACCOGLITORE_SENZA_BROWSER="1",RACCOGLITORE_PORTA=str(HTTP_PORT),NO_PROXY="*",DOTNET_CLI_TELEMETRY_OPTOUT="1",DOTNET_NOLOGO="1")
ok=fail=0
def sec(t):print("\n== "+t,flush=True)
def check(name,cond,detail=""):
    global ok,fail
    if cond:ok+=1
    else:fail+=1
    print(("  PASS " if cond else "  FAIL ")+name+((" | "+str(detail)[:1500]) if (detail!="" and not cond) else ""),flush=True)
UTC=datetime.timezone.utc
def iso(dt):return dt.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
logf=open(LOG,"ab");prog=None
def start():
    global prog
    prog=subprocess.Popen(["dotnet",DLL],env=env,cwd=WORK,stdout=logf,stderr=logf,stdin=subprocess.DEVNULL)
def stop(limit=30):
    global prog
    if prog is None or prog.poll() is not None:prog=None;return
    prog.send_signal(signal.SIGTERM)
    try:prog.wait(limit)
    except Exception:prog.kill()
    prog=None
import atexit;atexit.register(lambda:stop())
def http(method,path,body=None,headers=None,timeout=120):
    h={"Host":HOSTP};h.update(headers or {})
    c=_hc.HTTPConnection("127.0.0.1",HTTP_PORT,timeout=timeout)
    try:
        c.request(method,path,body=body,headers=h);r=c.getresponse();b=r.read()
        return r.status,{k.lower():v for k,v in r.getheaders()},b
    except Exception as e:return 0,{},repr(e).encode()
    finally:c.close()
def get(path,key=True):
    s,h,b=http("GET",path,headers={"X-Chiave":KEY} if key else None)
    try:return s,json.loads(b)
    except Exception:return s,None
def wait(cond,secs):
    t=time.time()
    while time.time()-t<secs:
        try:
            if cond():return True
        except Exception:pass
        time.sleep(0.3)
    return False
def q(**kw):return urllib.parse.urlencode(kw)
# v0.4.43.1 (design 26.3): this suite proves «verdetto v1» of v0.4.42 (numbers unchanged), so it asks for it by name; the default of the route is now «verdetto v2»,
# proved in tools/test_verdetto_v04431.py. The hand numbers below are the ones of v1.
def qv(**kw):
    kw.setdefault("metodo","v1");return urllib.parse.urlencode(kw)
def una_cella(line):
    """The line as a spreadsheet reads it with «;» as separator: the cells."""
    return next(csv.reader(io.StringIO(line),delimiter=";"))
def formula(c):return c[:1] in ("=","+","-","@","\t","\r")
def e_nota(l):return l.startswith("#") or l.startswith('"#')
PAGE={"Origin":"http://"+HOSTP,"Sec-Fetch-Site":"same-origin"}
import importlib.util
spec=importlib.util.spec_from_file_location("ricalcolo_verdetto",ROOT+"/tools/ricalcolo_verdetto.py");RIC=importlib.util.module_from_spec(spec);spec.loader.exec_module(RIC)
def qm(**kw):return urllib.parse.urlencode(kw)
def notes(text):
    """The «# …» lines of the CSV as the one cell they are (a line with «;» is written quoted)."""
    return [next(csv.reader(io.StringIO(l),delimiter=";"))[0] for l in text.split("\n") if l.startswith("#") or l.startswith('"#')]
sec("Preparazione: un modello nel formato di EnergyPlus (0.9 / 1.0 / 1.1 kWh all'ora in gennaio / febbraio / marzo), archivio di tre mesi")
def model_file(path,unit,per_month):
    with open(path,"w",encoding="utf-8") as f:
        f.write("Date/Time,Electricity:Facility [%s](Hourly)\n"%unit)
        d=datetime.date(2001,1,1)
        while d.year==2001:
            for h in range(24):f.write(" %02d/%02d  %02d:00:00,%s\n"%(d.month,d.day,h+1,per_month(d.month)))
            d+=datetime.timedelta(days=1)
model_file(DATA+"/modelli/eplusout.csv","Wh",lambda m:{1:"900",2:"1000",3:"1100"}.get(m,"1000"))
# two flat models at the edge of the monthly limit of the NMBE (5 %) for the readings below (1 kWh every hour): 0.95 kWh/h gives NMBE = 100 · (1 − 0.95) = 5.000 % EXACTLY; 0.94996 gives 5.004 %, which rounded to one decimal is 5.0
model_file(DATA+"/modelli/lim5.csv","Wh",lambda m:"950")
model_file(DATA+"/modelli/lim6.csv","Wh",lambda m:"949.96")
# correction cycle 2 (MAT431-015, the DAILY limits): 20 days of 1 kWh/h measured (24 kWh a day). Flat 0.9 kWh/h: NMBE = 10.000 % EXACTLY (limit 10), CV(RMSE) 10.0; 0.89996: 10.004 (shown 10.0).
# Days alternating 0.7 / 1.3 kWh/h (odd / even day of the month): NMBE 0, every deviation ±7.2 kWh, so CV(RMSE) of v1 (divisor n = 20) = 7.2 / 24 = 30.000 % EXACTLY (limit 30) and the one of v2 (n - 1 = 19) is 30.78 %;
# 0.6998 / 1.3002 gives 30.02 for v1 (shown 30.0).
def model_file_giorno(path,unit,per_day):
    with open(path,"w",encoding="utf-8") as f:
        f.write("Date/Time,Electricity:Facility [%s](Hourly)\n"%unit)
        d=datetime.date(2001,1,1)
        while d.year==2001:
            for h in range(24):f.write(" %02d/%02d  %02d:00:00,%s\n"%(d.month,d.day,h+1,per_day(d.month,d.day)))
            d+=datetime.timedelta(days=1)
model_file(DATA+"/modelli/d10.csv","Wh",lambda m:"900")
model_file(DATA+"/modelli/d10p.csv","Wh",lambda m:"899.96")
model_file_giorno(DATA+"/modelli/dcv.csv","Wh",lambda m,g:"700" if g%2 else "1300")
model_file_giorno(DATA+"/modelli/dcvp.csv","Wh",lambda m,g:"699.8" if g%2 else "1300.2")
cfg={"ascolto":{"indirizzo":"localhost","porta":HTTP_PORT,"chiave":KEY},
     "sensori":[{"codice":"CNT","nome":"Contatore generale","indirizzo":"vero/cnt","valore":"v","unita":"kWh","tipo":"CUMULATIVE","intervallo_minimo_secondi":1,"intervallo_atteso_secondi":900}],
     "modelli":[{"codice":"M-D10","nome":"Giorni al limite","file":"modelli/d10.csv","colonna":"Electricity:Facility","ora_del_modello":"solare","sensori":["CNT"]},
               {"codice":"M-D10P","nome":"Giorni appena oltre","file":"modelli/d10p.csv","colonna":"Electricity:Facility","ora_del_modello":"solare","sensori":["CNT"]},
               {"codice":"M-DCV","nome":"Giorni CV al limite","file":"modelli/dcv.csv","colonna":"Electricity:Facility","ora_del_modello":"solare","sensori":["CNT"]},
               {"codice":"M-DCVP","nome":"Giorni CV appena oltre","file":"modelli/dcvp.csv","colonna":"Electricity:Facility","ora_del_modello":"solare","sensori":["CNT"]},
               {"codice":"M-EP","nome":"Edificio (EnergyPlus)","file":"modelli/eplusout.csv","colonna":"Electricity:Facility","ora_del_modello":"solare","sensori":["CNT"]},
               {"codice":"M-LIM5","nome":"Limite esatto","file":"modelli/lim5.csv","colonna":"Electricity:Facility","ora_del_modello":"solare","sensori":["CNT"]},
               {"codice":"M-LIM6","nome":"Appena oltre il limite","file":"modelli/lim6.csv","colonna":"Electricity:Facility","ora_del_modello":"solare","sensori":["CNT"]}]}
with open(CFG,"w",encoding="utf-8") as f:json.dump(cfg,f,ensure_ascii=False,indent=2)
start();check("il programma parte",wait(lambda:get("/api/stato")[0]==200,40));stop()
A0=datetime.datetime(2025,12,31,23,tzinfo=UTC);A1=datetime.datetime(2026,3,31,22,tzinfo=UTC)
def scrivi(db,fine):
    rows=[];t=A0;v=1000000
    while t<=fine:
        rows.append(("CNT","vero/cnt","v",iso(t),v,"VALID",iso(t),"","SENSORE"));t+=datetime.timedelta(minutes=15);v+=250
    c=sqlite3.connect(db,timeout=60);c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",rows);c.commit();c.close()
scrivi(DB,A1)
start();check("il programma riparte sull'archivio di tre mesi",wait(lambda:get("/api/stato")[0]==200,40))
DA=iso(A0);AA=iso(A1)

sec("Rotta: il metodo predefinito e' v2, metodo=v1 e' la 0.4.42, un altro valore e' 400")
s,j2=get("/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA))
s1,j1=get("/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA,metodo="v1"))
s2,jj=get("/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA,metodo="v2"))
check("predefinito: 200 e metodo «verdetto v2»",s==200 and j2["metodo"]=="verdetto v2" and j2["versione_metodo"]=="verdetto v2",(s,j2 and j2.get("metodo")))
check("metodo=v1: «verdetto v1»; metodo=v2 uguale al predefinito",s1==200 and j1["metodo"]=="verdetto v1" and s2==200 and jj==j2,(s1,s2))
check("metodo=altro: 400 con la frase",get("/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA,metodo="v3"))[0]==400)
s,e=http("GET","/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA,metodo="v3"),headers={"X-Chiave":KEY})[0::2]
check("la frase del 400 nomina «metodo» e i due valori",s==400 and "«metodo»" in e.decode() and "«v1»" in e.decode() and "«v2»" in e.decode(),e[:200])
check("/pagina/verdetto da' lo stesso verdetto v2 (senza chiave, dal computer)",get("/pagina/verdetto?"+qm(modello="M-EP",da=DA,a=AA),key=False)[1]==j2)

sec("D.1 la risposta JSON e il CSV portano la copertura e la versione del metodo")
c=j2["copertura"]
check("D1-JSON copertura: 2159 ore teoriche e comparabili, 100.0 %, 90 giorni su 90, 3 mesi su 3, nessun buco, soglia 50 % DA CONFERMARE",
      c["ore_teoriche"]==2159 and c["ore_comparabili"]==2159 and c["copertura_oraria_pct"]==100 and c["giorni_totali"]==90 and c["giorni_contati"]==90 and c["mesi_totali"]==3 and c["mesi_contati"]==3
      and c["buchi_numero"]==0 and c["buco_piu_lungo_ore"]==0 and c["quota_buco_maggiore_pct"] is None and c["osservazioni_utili"]==2159 and c["soglia_complessiva_pct"]==50 and c["sopra_soglia"] is True
      and c["soglia_da_confermare_dal_proprietario"] is True,c)
check("D1-JSON il divisore e i numeri esatti ci sono: mensile n-1, numero esatto accanto a quello arrotondato",j2["mensile"]["divisore_cv_rmse"]=="n−1" and j1["mensile"]["divisore_cv_rmse"]=="n"
      and isinstance(j2["mensile"]["cv_rmse_esatta_pct"],float) and abs(round(j2["mensile"]["cv_rmse_esatta_pct"],1)-j2["mensile"]["cv_rmse_pct"])<1e-9,(j2["mensile"],j1["mensile"]))
check("v2: CV(RMSE) mensile con n-1 = quello di v1 (n) per sqrt(3/2); NMBE uguale",abs(j2["mensile"]["cv_rmse_esatta_pct"]-j1["mensile"]["cv_rmse_esatta_pct"]*(3/2)**0.5)<1e-6 and j2["mensile"]["nmbe_pct"]==j1["mensile"]["nmbe_pct"],
      (j2["mensile"]["cv_rmse_esatta_pct"],j1["mensile"]["cv_rmse_esatta_pct"]))
check("i limiti di v2 dicono n - 1 e il confronto senza arrotondare; quelli di v1 no",any("(n − 1)" in x for x in j2["limiti"]) and any("NON arrotondati" in x for x in j2["limiti"]) and not any("(n − 1)" in x for x in j1["limiti"]))
s,h,b=http("GET","/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA,formato="csv"),headers={"X-Chiave":KEY});t2=b.decode("utf-8");lines2=notes(t2)
s,h,b=http("GET","/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA,formato="csv",metodo="v1"),headers={"X-Chiave":KEY});t1=b.decode("utf-8")
check("D1-JSON CSV v2: «# Metodo: verdetto v2», la riga «# Copertura:» con ore, giorni, mesi, buchi, soglia DA CONFERMARE",s==200 and any(l.startswith("# Metodo: verdetto v2") for l in lines2)
      and any(l.startswith("# Copertura: ore teoriche 2159, ore comparabili 2159") and "DA CONFERMARE DAL PROPRIETARIO" in l and "giorni contati 90 su 90" in l and "mesi contati 3 su 3" in l and "buchi 0" in l for l in lines2),[l for l in lines2 if l.startswith("# C") or l.startswith("# M")][:4])
check("D1-JSON CSV v1: «# Metodo: verdetto v1» e la stessa riga di copertura",any(l.startswith("# Metodo: verdetto v1") for l in notes(t1)) and any(l.startswith("# Copertura:") for l in notes(t1)))

sec("MAT431-015 ricalcolo indipendente dal solo CSV (tools/ricalcolo_verdetto.py), per v1 e per v2")
for ver,txt,jj_ in (("v1",t1,j1),("v2",t2,j2)):
    r=RIC.ricalcola(txt,ver)
    m,g=r["mensile"],r["giornaliero"]
    check("MAT431-015 %s mesi: contati, NMBE e CV(RMSE) mostrati, esito uguali al programma"%ver,m["contati"]==jj_["mensile"]["contati"] and float(m["nmbe_mostrata"])==jj_["mensile"]["nmbe_pct"] and float(m["cv_mostrata"])==jj_["mensile"]["cv_rmse_pct"] and m["esito"]==jj_["mensile"]["parola"],(m,jj_["mensile"]))
    check("MAT431-015 %s giorni: contati, NMBE e CV(RMSE) mostrati, esito uguali al programma"%ver,g["contati"]==jj_["giornaliero"]["contati"] and float(g["nmbe_mostrata"])==jj_["giornaliero"]["nmbe_pct"] and float(g["cv_mostrata"])==jj_["giornaliero"]["cv_rmse_pct"] and g["esito"]==jj_["giornaliero"]["parola"],(g,jj_["giornaliero"]))
    check("MAT431-015 %s numeri esatti dal CSV: scarto minore di 0.001 punti percentuali (le energie del CSV sono arrotondate a tre decimali), per v1 come per v2"%ver,abs(float(m["nmbe_esatta"])-jj_["mensile"]["nmbe_esatta_pct"])<1e-3 and abs(float(m["cv_esatta"])-jj_["mensile"]["cv_rmse_esatta_pct"])<1e-3 and abs(float(g["cv_esatta"])-jj_["giornaliero"]["cv_rmse_esatta_pct"])<1e-3,(m,g,jj_["mensile"],jj_["giornaliero"]))
    cc=r["copertura"];pc=jj_["copertura"]
    check("MAT431-015 %s copertura: ore, giorni e mesi contati, percentuale, soglia"%ver,cc["ore_teoriche"]==pc["ore_teoriche"] and cc["ore_comparabili"]==pc["ore_comparabili"] and float(cc["copertura_oraria_pct"])==pc["copertura_oraria_pct"]
          and cc["giorni_contati"]==pc["giorni_contati"] and cc["mesi_contati"]==pc["mesi_contati"] and cc["sopra_soglia"]==pc["sopra_soglia"],(cc,pc))
    check("MAT431-015 %s esito e base del giudizio uguali"%ver,r["esito"]==jj_["parola"] and r["base"]==jj_["base_del_giudizio"],(r["esito"],r["base"],jj_["parola"],jj_["base_del_giudizio"]))
sec("MAT431-015 ricalcolo indipendente dalle LETTURE GREZZE (tools/ricalcolo_grezzo.py): non dal CSV arrotondato, ma dai valori cumulativi che stanno nell'archivio e dal modello scritto qui sopra")
import importlib.util as _iu
_sp=_iu.spec_from_file_location("ricalcolo_grezzo",ROOT+"/tools/ricalcolo_grezzo.py");GRZ=_iu.module_from_spec(_sp);_sp.loader.exec_module(GRZ)
from decimal import Decimal
def letture_grezze(db):
    c=sqlite3.connect(db,timeout=60);r=c.execute("SELECT osservata_utc,valore_milli FROM letture WHERE codice='CNT' ORDER BY osservata_utc").fetchall();c.close()
    return [(datetime.datetime.strptime(x,"%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC),int(v)) for x,v in r]
RAW=letture_grezze(DB)
def modello_mensile(t):return Decimal({1:"0.9",2:"1.0",3:"1.1"}[(t+datetime.timedelta(hours=1)).month])   # the model file above, in solar time (UTC+1)
def confronta(nome,r,jj_,tol=1e-6):
    """r: the recomputation from raw readings; jj_: the JSON of the program. Shown numbers equal, exact numbers within tol, verdict, basis, coverage equal."""
    errs=[]
    for ris,k in (("mensile","mensile"),("giornaliero","giornaliero")):
        a,b=r[ris],jj_[k]
        if a["contati"]!=b["contati"]:errs.append((ris,"contati",a["contati"],b["contati"]))
        if a["calcolabile"]:
            if float(a["nmbe_mostrata"])!=b["nmbe_pct"] or float(a["cv_mostrata"])!=b["cv_rmse_pct"]:errs.append((ris,"mostrati",a["nmbe_mostrata"],a["cv_mostrata"],b["nmbe_pct"],b["cv_rmse_pct"]))
            if abs(float(a["nmbe_esatta"])-b["nmbe_esatta_pct"])>tol or abs(float(a["cv_esatta"])-b["cv_rmse_esatta_pct"])>tol:errs.append((ris,"esatti",float(a["nmbe_esatta"]),b["nmbe_esatta_pct"],float(a["cv_esatta"]),b["cv_rmse_esatta_pct"]))
            if a["esito"]!=b["parola"]:errs.append((ris,"esito",a["esito"],b["parola"]))
    if r["esito"]!=jj_["parola"] or r["base"]!=jj_["base_del_giudizio"]:errs.append(("esito/base",r["esito"],r["base"],jj_["parola"],jj_["base_del_giudizio"]))
    cp,pc=r["copertura"],jj_["copertura"]
    if (cp["ore_teoriche"],cp["ore_comparabili"],cp["sopra_soglia"],cp["giorni_contati"],cp["mesi_contati"])!=(pc["ore_teoriche"],pc["ore_comparabili"],pc["sopra_soglia"],pc["giorni_contati"],pc["mesi_contati"]):errs.append(("copertura",cp,pc))
    return errs
for ver,jj_ in (("v1",j1),("v2",j2)):
    r=GRZ.ricalcola_da_letture(RAW,modello_mensile,A0,A1,ver)
    e=confronta(ver,r,jj_)
    check("MAT431-015 %s dalle letture grezze: contati, numeri mostrati, numeri esatti (1e-6 punti), esito, base e copertura uguali al programma"%ver,not e,e)
    # the program's numbers are not trivially equal to the independent ones: the independent exact CV(RMSE) of v2 is the one of v1 times sqrt(3/2)
check("MAT431-015 dalle letture grezze: v2 = v1 per sqrt(3/2) sul CV(RMSE) mensile esatto, NMBE uguale (la differenza fra i due metodi e' reale)",
      abs(float(GRZ.ricalcola_da_letture(RAW,modello_mensile,A0,A1,"v2")["mensile"]["cv_esatta"])-float(GRZ.ricalcola_da_letture(RAW,modello_mensile,A0,A1,"v1")["mensile"]["cv_esatta"])*(3/2)**0.5)<1e-9)
# exactly at the limit: the monthly NMBE limit is 5 %
cost=lambda s:(lambda t:Decimal(s))
for cod,s,atteso in (("M-LIM5","0.95",{"v1":"coerente","v2":"coerente"}),("M-LIM6","0.94996",{"v1":"coerente","v2":"da rivedere"})):
    for ver in ("v1","v2"):
        r=GRZ.ricalcola_da_letture(RAW,cost(s),A0,A1,ver)
        _s,jl=get("/api/verdetto?"+qm(modello=cod,da=DA,a=AA,metodo=ver))
        e=confronta(ver,r,jl) if jl else [("nessuna risposta",_s)]
        check("MAT431-015 al limite %s (%s kWh/h su 1 kWh/h misurato) %s: il ricalcolo dalle letture dice «%s», il programma lo stesso; numeri uguali"%(cod,s,ver,atteso[ver]),not e and r["esito"]==atteso[ver] and jl["parola"]==atteso[ver],(e,r["esito"],jl and jl["parola"]))
_s,jl=get("/api/verdetto?"+qm(modello="M-LIM5",da=DA,a=AA,metodo="v2"))
check("MAT431-015 al limite esatto: NMBE mensile 5.0 (esatto 5.000), non «da rivedere» (|NMBE| <= 5)",jl["mensile"]["nmbe_pct"]==5.0 and abs(jl["mensile"]["nmbe_esatta_pct"]-5.0)<1e-9 and jl["parola"]=="coerente",jl["mensile"])
_s,jl=get("/api/verdetto?"+qm(modello="M-LIM6",da=DA,a=AA,metodo="v2"))
check("MAT431-015 appena oltre il limite: v2 mostra 5.0 ma lo giudica sul numero esatto 5.004: «da rivedere» con la frase dell'arrotondamento",jl["mensile"]["nmbe_pct"]==5.0 and 5.003<jl["mensile"]["nmbe_esatta_pct"]<5.005 and jl["parola"]=="da rivedere" and "non arrotondato" in jl["frase"],jl["frase"])
# the independent program uses n-1 for v2: its numbers differ from v1's, so the check above is not a copy of the program
check("il ricalcolo indipendente distingue v1 da v2 (CV(RMSE) mensile esatto diverso)",RIC.ricalcola(t1,"v1")["mensile"]["cv_esatta"]!=RIC.ricalcola(t2,"v2")["mensile"]["cv_esatta"])

sec("MAT431-019 riproducibilita' e MAT431-020 nessuna regressione sulla rotta")
s,j2b=get("/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA));s,j1b=get("/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA,metodo="v1"))
t2b=http("GET","/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA,formato="csv"),headers={"X-Chiave":KEY})[2].decode("utf-8")
strip=lambda t:"\n".join(l for l in t.split("\n") if "Prodotto il" not in l)
check("MAT431-019 due richieste uguali: stesso JSON (salvo l'istante di calcolo non presente) e stesso CSV (salvo la riga «Prodotto il»), per v2 e per v1",j2b==j2 and j1b==j1 and strip(t2b)==strip(t2),(j2b==j2,j1b==j1))
check("MAT431-020 con metodo=v1 i numeri sono quelli della 0.4.42 (esempio E: mesi NMBE 0.0 %, CV(RMSE) 8.4 %, giorni CV 8.3 %, «coerente», base mese); con v2 cambia solo il CV(RMSE) (10.3, 8.3 sui giorni diventa 8.4) e non cambia l'esito",
      j1["mensile"]["nmbe_pct"]==0.0 and j1["mensile"]["cv_rmse_pct"]==8.4 and j1["giornaliero"]["cv_rmse_pct"]==8.3 and j1["parola"]=="coerente" and j1["base_del_giudizio"]=="mese"
      and j2["mensile"]["nmbe_pct"]==0.0 and j2["mensile"]["cv_rmse_pct"]==10.3 and j2["parola"]=="coerente" and j2["base_del_giudizio"]=="mese" and j2["mensile"]["contati"]==j1["mensile"]["contati"] and j2["giornaliero"]["contati"]==j1["giornaliero"]["contati"],
      (j1["mensile"]["cv_rmse_pct"],j1["giornaliero"]["cv_rmse_pct"],j2["mensile"]["cv_rmse_pct"],j2["giornaliero"]["cv_rmse_pct"]))

sec("Buco della copertura sul programma vero: 20 giorni di gennaio su tre mesi chiesti")
stop()
DB2=DATA+"/sensori2.sqlite"
env["RACCOGLITORE_DB"]=DB2
start();check("il programma parte su un secondo archivio",wait(lambda:get("/api/stato")[0]==200,40));stop()
scrivi(DB2,A0+datetime.timedelta(days=20))
start();check("il programma riparte",wait(lambda:get("/api/stato")[0]==200,40))
s,w1=get("/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA,metodo="v1"));s,w2=get("/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA))
cw=w2["copertura"]
check("copertura: 481 ore comparabili su 2159 (20 giorni interi e l'ora 00:00 del ventunesimo senza energia) → 20 giorni contati, 1 mese su 3 non contato",cw["ore_teoriche"]==2159 and cw["giorni_contati"]==20 and cw["mesi_contati"]==1 and cw["mesi_totali"]==3 and cw["sopra_soglia"] is False and 20.0<cw["copertura_oraria_pct"]<24.0,cw)
check("v1 giudica comunque, sui giorni (il buco di v1: nessuna soglia complessiva)",w1["parola"] in ("coerente","da rivedere") and w1["base_del_giudizio"]=="giorno" and w1["provvisorio"] is True,(w1["parola"],w1["base_del_giudizio"]))
check("v2 dice «non calcolabile» con la frase della copertura e la soglia DA CONFERMARE",w2["parola"]=="non calcolabile" and w2["esito"]=="NON_CALCOLABILE" and "copertura oraria complessiva" in w2["frase"] and "DA CONFERMARE DAL PROPRIETARIO" in w2["frase"] and w2["base_del_giudizio"]=="nessuna",w2["frase"][:300])
check("il buco piu' lungo e' il tratto senza energia dopo il ventesimo giorno",cw["buchi_numero"]>=1 and cw["buco_piu_lungo_ore"]>=1500 and cw["quota_buco_maggiore_pct"]>=99.0,cw)
s,h,b=http("GET","/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA,formato="csv"),headers={"X-Chiave":KEY});tw=b.decode()
rr=RIC.ricalcola(tw,"v2")
check("MAT431-015 buco: il ricalcolo dal CSV dice «non calcolabile» e la stessa copertura",rr["esito"]=="non calcolabile" and rr["copertura"]["sopra_soglia"] is False and rr["copertura"]["ore_comparabili"]==cw["ore_comparabili"] and rr["copertura"]["giorni_contati"]==20,rr["copertura"])
rr1=RIC.ricalcola(get_csv:=http("GET","/api/verdetto?"+qm(modello="M-EP",da=DA,a=AA,formato="csv",metodo="v1"),headers={"X-Chiave":KEY})[2].decode(),"v1")
check("MAT431-015 buco: il ricalcolo dal CSV di v1 giudica sui giorni come il programma",rr1["base"]=="giorno" and rr1["esito"]==w1["parola"] and rr1["giornaliero"]["contati"]==20,(rr1["base"],rr1["esito"]))

# correction cycle 2 (MAT431-015): the DAILY limits at the edge, recomputed from the raw readings (20 whole days: 480 hours, all measured, so v2's coverage is 100 % and both versions judge on the days)
FINE20=A0+datetime.timedelta(days=20)
def modello_giorni(dispari,pari):return lambda t:Decimal(dispari if (t+datetime.timedelta(hours=1)).day%2 else pari)
RAW2=letture_grezze(DB2)
casi=(("M-D10","limite esatto NMBE giornaliera 10.000",lambda t:Decimal("0.9"),{"v1":"coerente","v2":"coerente"}),
      ("M-D10P","NMBE giornaliera 10.004 (mostrata 10.0)",lambda t:Decimal("0.89996"),{"v1":"coerente","v2":"da rivedere"}),
      ("M-DCV","CV(RMSE) giornaliero esatto 30.000 per v1 (n), 30.78 per v2 (n-1)",modello_giorni("0.7","1.3"),{"v1":"coerente","v2":"da rivedere"}),
      ("M-DCVP","CV(RMSE) giornaliero 30.02 per v1 (mostrato 30.0)",modello_giorni("0.6998","1.3002"),{"v1":"coerente","v2":"da rivedere"}))
for cod,desc,mod,atteso in casi:
    for ver in ("v1","v2"):
        r=GRZ.ricalcola_da_letture(RAW2,mod,A0,FINE20,ver)
        _s,jd=get("/api/verdetto?"+qm(modello=cod,da=DA,a=iso(FINE20),metodo=ver))
        e=confronta(ver,r,jd) if jd else [("nessuna risposta",_s)]
        check("MAT431-015 limiti GIORNALIERI %s %s: base «giorno», il ricalcolo dalle letture dice «%s», il programma lo stesso; numeri uguali"%(cod,ver,atteso[ver]),not e and jd and jd["base_del_giudizio"]=="giorno" and r["esito"]==atteso[ver] and jd["parola"]==atteso[ver],(desc,e,r["esito"],jd and jd["parola"]))
_s,jd=get("/api/verdetto?"+qm(modello="M-D10",da=DA,a=iso(FINE20),metodo="v1"))
check("MAT431-015 limite esatto giornaliero: NMBE 10.0 (esatta 10.000) e CV(RMSE) 10.0, «coerente»",jd["giornaliero"]["nmbe_pct"]==10.0 and abs(jd["giornaliero"]["nmbe_esatta_pct"]-10.0)<1e-9 and jd["giornaliero"]["cv_rmse_pct"]==10.0 and jd["parola"]=="coerente",jd["giornaliero"])
_s,jd=get("/api/verdetto?"+qm(modello="M-DCV",da=DA,a=iso(FINE20),metodo="v1"))
check("MAT431-015 limite esatto del CV(RMSE) giornaliero: v1 mostra 30.0 (esatto 30.000) con NMBE 0.0, «coerente»",jd["giornaliero"]["cv_rmse_pct"]==30.0 and abs(jd["giornaliero"]["cv_rmse_esatta_pct"]-30.0)<1e-6 and jd["giornaliero"]["nmbe_pct"]==0.0 and jd["parola"]=="coerente",jd["giornaliero"])
_s,jd=get("/api/verdetto?"+qm(modello="M-DCV",da=DA,a=iso(FINE20),metodo="v2"))
check("MAT431-015 stesso modello con v2 (divisore n-1): CV(RMSE) giornaliero 30.8 > 30: «da rivedere» (la differenza fra i due metodi e' reale anche sul limite giornaliero)",jd["giornaliero"]["cv_rmse_pct"]==30.8 and jd["parola"]=="da rivedere",jd["giornaliero"])

sec("Chiusura")
stop()
log=open(LOG,errors="replace").read()
check("il log non ha eccezioni e non ha la chiave",("Unhandled" not in log) and ("Exception" not in log) and KEY not in log)
print("\nTOTALE: %d superati, %d falliti"%(ok,fail));sys.exit(1 if fail else 0)
