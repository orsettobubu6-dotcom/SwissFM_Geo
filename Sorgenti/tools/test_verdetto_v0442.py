# v0.4.42 - "Misure contro modello: il verdetto" (docs/designs/analisi-telemetria.md, sezione 24) del Raccoglitore, end to end: il programma costruito come processo
# vero (`dotnet <dll>`), l'interfaccia HTTP sulla porta 18766 (le porte vietate non si usano mai), nessun broker, RACCOGLITORE_SENZA_BROWSER=1.
#   - un archivio costruito di tre mesi (01.01-31.03.2026, ora svizzera) per un contatore vero letto ogni 15 minuti, +1.0 kWh all'ora, scritto direttamente nel file
#     (solo aggiunta) a programma fermo; un modello nel formato di EnergyPlus con 0.9 / 1.0 / 1.1 kWh all'ora in gennaio / febbraio / marzo: l'esempio E di 24.8
#     (mesi NMBE 0.0 %, CV(RMSE) 8.4 %, «coerente»; giorni 8.3 %); un secondo modello scritto in kWh ma mille volte piu' piccolo: «da rivedere» e l'indizio ×1000;
#   - rotte: /api/verdetto con la chiave, /pagina/verdetto, formato=csv, errori 400/404/401/405, periodo oltre 366 giorni;
#   - «confronto v1» uguale (stessi campi, numeri calcolati a mano); GET /api/letture invariata e mai una lettura finta; il rapporto senza verdetto.csv;
#   - sensori finti (v4, correzioni dopo l'audit): /api/verdetto senza finti=si 404, con finti=si 200 con dati_inventati e nota_finti; CSV con la riga «DATI INVENTATI»;
#     il verdetto sui giorni e' calcolabile subito (21 giorni di passato), con i numeri di un'implementazione indipendente in Python del fattore del giorno (SplitMix64);
#   - ST-1: un modello con «;=», «+», «-», «@» e tabulazione nel nome: ogni riga «#» del CSV e del confronto del rapporto e' UNA cella sicura;
#   - SP-4: un modello il cui file sparisce a programma acceso: JSON e CSV rispondono 200 «non calcolabile» con la stessa frase;
#   - «confronto v1»: la risposta INTERA di tre richieste e' uguale a un valore salvato (tools/data/confronto_v0442_atteso.json, prodotto con una costruzione della 0.4.41:
#     SWISSFM_DLL=<dll 0.4.41> SWISSFM_SALVA_CONFRONTO=<file> python3 tools/test_verdetto_v0442.py ...); /api/letture: TUTTE le pagine sono solo letture vere;
#   - nessuna rotta di scrittura nuova (POST sulle rotte nuove: 405); log senza eccezioni e senza la chiave.
# Uso (serve un Raccoglitore Release costruito): python3 tools/test_verdetto_v0442.py <radice del repository> <cartella di lavoro vuota>
# Esce con 1 se un controllo fallisce.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import http.client as _hc
import os,sys,time,subprocess,json,shutil,sqlite3,re,datetime,signal,io,zipfile,urllib.parse,csv
ROOT=os.path.abspath(sys.argv[1]);WORK=os.path.abspath(sys.argv[2])
DLL=os.environ.get("SWISSFM_DLL") or ROOT+"/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
SALVA=os.environ.get("SWISSFM_SALVA_CONFRONTO")   # only to produce the stored expected value with a build of 0.4.41
shutil.rmtree(WORK,ignore_errors=True);os.makedirs(WORK+"/data/modelli")
DATA=WORK+"/data";CFG=DATA+"/sensori.json";DB=DATA+"/sensori.sqlite";LOG=WORK+"/raccoglitore.log"
HTTP_PORT=18766;HOSTP="127.0.0.1:%d"%HTTP_PORT
KEY="chiave-di-prova-0442-abcdefghijklmnop"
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

# ---------------------------------------------------------------------------------------------------------------------
sec("Preparazione: configurazione, due modelli nel formato di EnergyPlus, archivio di tre mesi")
def model_file(path,unit,per_month):
    with open(path,"w",encoding="utf-8") as f:
        f.write("Date/Time,Electricity:Facility [%s](Hourly)\n"%unit)
        d=datetime.date(2001,1,1)
        while d.year==2001:
            for h in range(24):f.write(" %02d/%02d  %02d:00:00,%s\n"%(d.month,d.day,h+1,per_month(d.month)))
            d+=datetime.timedelta(days=1)
# M-EP: 900 / 1000 / 1100 Wh an hour in January / February / March (1000 the other months) -> 0.9 / 1.0 / 1.1 kWh
model_file(DATA+"/modelli/eplusout.csv","Wh",lambda m:{1:"900",2:"1000",3:"1100"}.get(m,"1000"))
# M-MILLE: the same written in kWh but a thousand times smaller (a unit mistake): 0.0009 / 0.001 / 0.0011 kWh
model_file(DATA+"/modelli/mille.csv","kWh",lambda m:{1:"0.0009",2:"0.001",3:"0.0011"}.get(m,"0.001"))
shutil.copy(DATA+"/modelli/eplusout.csv",DATA+"/modelli/gone.csv")   # M-GONE: its file is removed while the program runs (SP-4)
HOSTILE='X;=HYPERLINK("http://example.invalid";"x") +1 -2 @3\t=4'   # ST-1: «;=», «+», «-», «@», a tab
cfg={"ascolto":{"indirizzo":"localhost","porta":HTTP_PORT,"chiave":KEY},
     "sensori":[{"codice":"CNT","nome":"Contatore generale","indirizzo":"vero/cnt","valore":"v","unita":"kWh","tipo":"CUMULATIVE","intervallo_minimo_secondi":1,"intervallo_atteso_secondi":900}],
     "modelli":[{"codice":"M-EP","nome":"Edificio (EnergyPlus)","file":"modelli/eplusout.csv","colonna":"Electricity:Facility","ora_del_modello":"solare","sensori":["CNT"]},
                {"codice":"M-MILLE","nome":"Edificio (unita sbagliata)","file":"modelli/mille.csv","colonna":"Electricity:Facility","ora_del_modello":"solare","sensori":["CNT"]},
                {"codice":"M-INJ","nome":HOSTILE,"file":"modelli/eplusout.csv","colonna":"Electricity:Facility","ora_del_modello":"solare","sensori":["CNT"]},
                {"codice":"M-GONE","nome":"Edificio (file che sparisce)","file":"modelli/gone.csv","colonna":"Electricity:Facility","ora_del_modello":"solare","sensori":["CNT"]}]}
with open(CFG,"w",encoding="utf-8") as f:json.dump(cfg,f,ensure_ascii=False,indent=2)
start();check("il programma parte con la configurazione",wait(lambda:get("/api/stato")[0]==200,40));stop()
# 01.01.2026 00:00 Swiss = 2025-12-31T23:00Z; 01.04.2026 00:00 Swiss (summer time) = 2026-03-31T22:00Z. One valid reading every 15 minutes, +0.25 kWh.
A0=datetime.datetime(2025,12,31,23,tzinfo=UTC);A1=datetime.datetime(2026,3,31,22,tzinfo=UTC)
rows=[];t=A0;v=1000000
while t<=A1:
    rows.append(("CNT","vero/cnt","v",iso(t),v,"VALID",iso(t),"","SENSORE"));t+=datetime.timedelta(minutes=15);v+=250
# one SUSPECT reading in the middle of an hour (14.02.2026 10:07Z), far below: it is not in «solo valide», so the verdict must not move
rows.append(("CNT","vero/cnt","v","2026-02-14T10:07:00Z",5,"SUSPECT","2026-02-14T10:07:00Z","INDICE_IN_CALO","SENSORE"))
c=sqlite3.connect(DB,timeout=60);c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",rows);c.commit()
n=c.execute("SELECT COUNT(*) FROM letture").fetchone()[0];c.close()
check("archivio costruito: 2'159 ore x 4 + 1 letture valide e una da verificare (8'638)",n==8638,n)
start();check("il programma riparte",wait(lambda:get("/api/stato")[0]==200,40))
check("versione 0.4.44.24",get("/api/stato")[1].get("versione")=="0.4.44.24")
DA=iso(A0);AA=iso(A1)
CONFR={"anno":"/api/analisi/confronto?"+q(modello="M-EP",da=DA,a=AA),
       "giorno_29_03":"/api/analisi/confronto?"+q(modello="M-EP",da="2026-03-28T23:00:00Z",a="2026-03-29T22:00:00Z"),
       "mille":"/api/analisi/confronto?"+q(modello="M-MILLE",da=DA,a=AA)}
if SALVA:   # only to produce the stored expected value, with the build of 0.4.41 (SWISSFM_DLL): nothing else is tried
    json.dump({k:get(p)[1] for k,p in CONFR.items()},open(SALVA,"w",encoding="utf-8"),ensure_ascii=False,indent=1,sort_keys=True);print("  (valore atteso salvato in %s)"%SALVA);stop();sys.exit(0)

# ---------------------------------------------------------------------------------------------------------------------
sec("24.8 esempio E sul programma vero: /api/verdetto")
s,j=get("/api/verdetto?"+qv(modello="M-EP",da=DA,a=AA))
check("200, famiglia raffronto, metodo verdetto v1 su confronto v1",s==200 and j["famiglia"]=="RAFFRONTO" and j["metodo"]=="verdetto v1" and j["su"]=="confronto v1, solo letture valide",(s,j and {k:j[k] for k in list(j)[:5]}))
check("ore: 2'159 del periodo (744 + 672 + 743), tutte usate",j["base"]["ore_del_periodo"]==2159 and j["base"]["ore_usate"]==2159,j["base"])
mesi=j["mesi"]
check("tre mesi contati con i numeri a mano: misurato 744 / 672 / 743, modello 669.6 / 672 / 817.3, differenza 74.4 / 0 / -74.3",
      [m["nome"] for m in mesi]==["2026-01","2026-02","2026-03"] and all(m["contato"] for m in mesi) and [m["misurato_kwh"] for m in mesi]==["744","672","743"]
      and [m["modello_kwh"] for m in mesi]==["669.6","672","817.3"] and [m["differenza_kwh"] for m in mesi]==["74.4","0","-74.3"] and [m["parti"] for m in mesi]==[31,28,31],mesi)
me=j["mensile"]
check("mesi: NMBE 0.0 %, CV(RMSE) 8.4 %, limiti 5 e 15, «coerente»",me["calcolabile"] and me["nmbe_pct"]==0.0 and me["cv_rmse_pct"]==8.4 and me["limite_nmbe_pct"]==5.0 and me["limite_cv_rmse_pct"]==15.0 and me["esito"]=="COERENTE" and me["n"]==3,me)
gi=j["giornaliero"]
check("giorni: 90 contati, NMBE 0.0 %, CV(RMSE) 8.3 %, provvisorio",gi["calcolabile"] and gi["contati"]==90 and gi["nmbe_pct"]==0.0 and gi["cv_rmse_pct"]==8.3 and gi["provvisorio"] is True,gi)
d29=[g for g in j["giorni"] if g["nome"]=="2026-03-29"]
check("29.03.2026: 23 ore, misurato 23, modello 25.3",len(d29)==1 and d29[0]["parti"]==23 and d29[0]["misurato_kwh"]=="23" and d29[0]["modello_kwh"]=="25.3",d29)
check("verdetto complessivo: «coerente» sui mesi, con la frase dei mesi",j["esito"]=="COERENTE" and j["parola"]=="coerente" and j["base_del_giudizio"]=="mese" and j["provvisorio"] is False
      and j["frase"]=="Sui totali mensili di 3 mesi contati misure e modello concordano: NMBE 0.0 %, CV(RMSE) 8.4 %, entro i limiti (NMBE fra −5 % e +5 %, CV(RMSE) al più 15 %).",j["frase"])
check("nessun indizio (rapporto 1, nessun profilo, una sola stagione), limiti e arrotondamenti scritti, nessun dato inventato",j["indizi"]==[] and any("PROVVISORIA" in x for x in j["limiti"]) and "un decimale" in j["arrotondamenti"]
      and "dati_inventati" not in j and j["nota_finti"] is None and j["etichetta_indizi"]=="indizi: non cambiano il verdetto",j["indizi"])

sec("Il modello mille volte piu' piccolo: «da rivedere» e l'indizio ×1000")
s,k=get("/api/verdetto?"+qv(modello="M-MILLE",da=DA,a=AA))
# NMBE = (2159 − 2.1589) / 2159 = 99.9 %; median of the daily ratios (31 × 1111.1, 28 × 1000, 31 × 909.1) by nearest rank: the 45th = 1000
check("«da rivedere», NMBE 99.9 %",s==200 and k["esito"]=="DA_RIVEDERE" and k["mensile"]["nmbe_pct"]==99.9 and k["parola"]=="da rivedere",(s,k and k["mensile"]))
check("indizio UNITA ×1000 con il rapporto mediano 1’000 sui 90 giorni contati",len(k["indizi"])==1 and k["indizi"][0]["codice"]=="UNITA" and "×1000: misure in Wh invece di kWh?" in k["indizi"][0]["frase"] and "sui 90 giorni contati è 1’000" in k["indizi"][0]["frase"],k["indizi"])

sec("Periodi corti, CSV, errori")
s,f=get("/api/verdetto?"+qv(modello="M-EP",da="2026-01-01T00:00:00Z",a="2026-01-10T00:00:00Z"))
check("nove giorni: «non calcolabile» con i due motivi; il 01.01 (23 ore nel periodo su 24) conta, il 10.01 no",s==200 and f["esito"]=="NON_CALCOLABILE" and f["base_del_giudizio"]=="nessuna"
      and f["frase"]=="Non calcolabile. Mesi: servono almeno 3 mesi contati: ne contano 0. Giorni: servono almeno 14 giorni contati: ne contano 9."
      and f["giorni"][0]["nome"]=="2026-01-01" and f["giorni"][0]["parti_usate"]==23 and f["giorni"][0]["contato"] and not f["giorni"][-1]["contato"],(s,f and f["frase"],f and [(g["nome"],g["parti_usate"]) for g in f["giorni"]]))
s,h,b=http("GET","/api/verdetto?"+qv(modello="M-EP",da=DA,a=AA,formato="csv"),headers={"X-Chiave":KEY})
txt=b.decode("utf-8")
raw=txt.split("\n")
lines=[una_cella(l)[0] if l.startswith('"#') else l for l in raw]   # a «#» line is ONE cell (quoted when it holds «;»): read it as a spreadsheet does
hdr=[l for l in raw if l and not e_nota(l)]
check("CSV: 200, text/csv, allegato verdetto-M-EP.csv, UTF-8 senza BOM, nessun CR",s==200 and h.get("content-type","").startswith("text/csv") and 'filename="verdetto-M-EP.csv"' in h.get("content-disposition","") and not txt.startswith("﻿") and "\r" not in txt,(s,h))
check("CSV: righe «#» con metodo, versione, famiglia, verdetto, limiti",any(l.startswith("# Metodo: verdetto v1") and "0.4.44.24" in l for l in lines) and any(l.startswith("# Famiglia: raffronto.") for l in lines)
      and any(l.startswith("# Verdetto: coerente (base: mese).") for l in lines) and any(l.startswith("# Mesi: coerente; contati 3 (minimo 3); NMBE 0.0 % (limite +/-5 %); CV(RMSE) 8.4 % (limite 15 %)") for l in lines),lines[:12])
rd=list(csv.reader(io.StringIO("\n".join(hdr)),delimiter=";"))
check("CSV: intestazione, 3 mesi e 90 giorni, numeri grezzi",rd[0]==["risoluzione","periodo","inizio_utc","fine_utc","parti","parti_usate","contato","misurato_kwh","modello_kwh","differenza_kwh","motivo"]
      and len(rd)==1+3+90 and rd[1]==["mese","2026-01","2025-12-31T23:00:00Z","2026-01-31T23:00:00Z","31","31","si","744","669.6","74.4",""] and rd[3][9]=="-74.3"
      and [r for r in rd if r[1]=="2026-03-29"][0][4:10]==["23","23","si","23","25.3","-2.3"],rd[:4])
for path,code,want in [("/api/verdetto?"+qv(da=DA,a=AA),400,"Manca il parametro «modello»"),("/api/verdetto?"+qv(modello="NESSUNO",da=DA,a=AA),404,"Modello non trovato"),
                       ("/api/verdetto?"+qv(modello="M-EP",da=DA),400,"Manca il parametro «a»"),("/api/verdetto?"+qv(modello="M-EP",da="2025-01-01T00:00:00Z",a="2026-01-03T00:00:00Z"),400,"più lungo di 366 giorni"),
                       ("/api/verdetto?"+qv(modello="M-EP",da=DA,a=AA,formato="xml"),400,"«formato»")]:
    s,e=get(path);check("errore %d: %s"%(code,want),s==code and want in (e or {}).get("errore",""),(s,e))
s,e=get("/api/verdetto?"+qv(modello="M-EP",da=DA,a=AA),key=False);check("/api/verdetto senza chiave: 401",s==401,(s,e))
s,p=get("/pagina/verdetto?"+qv(modello="M-EP",da=DA,a=AA),key=False);check("/pagina/verdetto da questo computer senza chiave: 200, stesso verdetto",s==200 and p["esito"]=="COERENTE" and p["mensile"]["cv_rmse_pct"]==8.4,(s,p and p.get("esito")))
for path in ("/api/verdetto","/pagina/verdetto"):
    s,hh,b=http("POST",path+"?"+q(modello="M-EP",da=DA,a=AA),body=b"{}",headers=dict(PAGE,**{"Content-Type":"application/json","X-Chiave":KEY}))
    check("POST "+path+": 405 (nessuna rotta di scrittura nuova)",s==405,(s,b[:200]))

sec("24.9 «confronto v1» uguale, /api/letture invariata, rapporto senza verdetto.csv")
s,cf=get("/api/analisi/confronto?"+q(modello="M-EP",da=DA,a=AA))
check("confronto: gli stessi campi di prima (nessun campo nuovo)",s==200 and set(cf)=={"famiglia","modello","metodo","base","calcolabile","motivo","etichette","solo_valide","tutte_le_letture","effetto_delle_escluse","ore_con_escluse","limiti"},sorted(cf) if cf else s)
tv=cf["solo_valide"]["totale"]
check("confronto: solo valide 2'159 ore, misurato 2159, modello 2158.9, scarto 0.1 kWh (0.0 %)",cf["solo_valide"]["ore_usate"]==2159 and tv=={"misurato_kwh":"2159","modello_kwh":"2158.9","scarto_kwh":"0.1","scarto_pct":0.0},tv)
# the WHOLE answer of three requests against a stored expected value (made with a build of 0.4.41: «confronto v1» does not change by a byte of meaning)
got={k:get(p)[1] for k,p in CONFR.items()}
atteso=json.load(open(ROOT+"/tools/data/confronto_v0442_atteso.json",encoding="utf-8"))
for k in CONFR:check("confronto v1 «%s»: la risposta INTERA e' uguale al valore salvato"%k,got[k]==atteso[k],[x for x in atteso[k] if atteso[k][x]!=(got[k] or {}).get(x)])
s,l=get("/api/letture?limite=5")
check("/api/letture: gli stessi quattro campi, solo il contatore vero",s==200 and set(l)=={"letture","ultimo_id","altre","archivio_id"} and len(l["letture"])==5 and all(r["indirizzo"]=="vero/cnt" for r in l["letture"]),(s,l and sorted(l)))
def tutte_le_letture():
    """Every page of /api/letture (1'000 rows each) until «altre» is false: the rows of the real archive, nothing else."""
    rows=[];after=0;pages=0
    while True:
        s,l=get("/api/letture?limite=1000&dopo=%d"%after)
        if s!=200:return s,rows,pages
        rows+=l["letture"];pages+=1
        if not l["altre"]:return s,rows,pages
        after=l["ultimo_id"]
s,rows_all,pages=tutte_le_letture()
check("/api/letture, TUTTE le pagine (9): 8'638 letture, tutte del contatore vero, nessun «PROVA-»",s==200 and pages==9 and len(rows_all)==8638 and all(r["indirizzo"]=="vero/cnt" and not str(r.get("codice","")).startswith("PROVA-") for r in rows_all),(s,pages,len(rows_all)))
s,hh,b=http("GET","/pagina/rapporto?da=2026-01-01&a=2026-01-31")
names=sorted(zipfile.ZipFile(io.BytesIO(b)).namelist()) if s==200 else []
check("rapporto della pagina: nessun verdetto.csv; i file di prima",s==200 and "verdetto.csv" not in names and {"copertura.csv","superamenti.csv","confronto_M-EP.csv","totali.csv"}<=set(names),names)

sec("ST-1: un nome di modello ostile; SP-4: un modello il cui file sparisce a programma acceso")
s,hh,b=http("GET","/api/verdetto?"+qv(modello="M-INJ",da=DA,a=AA,formato="csv"),headers={"X-Chiave":KEY})
t_inj=b.decode("utf-8");l_inj=t_inj.rstrip("\n").split("\n");hi=[i for i,l in enumerate(l_inj) if l.startswith("risoluzione;")]
check("M-INJ: il CSV c'e' (200) e ha la sua intestazione di tabella",s==200 and len(hi)==1,(s,t_inj[:300]))
righe_nota=l_inj[:hi[0]] if hi else []
check("M-INJ: ogni riga «#» e' UNA sola cella e nessuna cella comincia come una formula (nome con ;= + - @ e tabulazione)",len(righe_nota)>=10 and all(len(una_cella(l))==1 and una_cella(l)[0].startswith("# ") and not formula(una_cella(l)[0]) for l in righe_nota),[l for l in righe_nota if len(una_cella(l))!=1][:3])
check("M-INJ: il titolo porta il nome intero (con la tabulazione come spazio)",any(una_cella(l)[0].startswith("# Misure contro modello «M-INJ» (X;=HYPERLINK(") and "+1 -2 @3 =4)" in una_cella(l)[0] for l in righe_nota),righe_nota[:2])
check("M-INJ: le righe dei dati hanno 11 celle e nessuna formula (a parte i numeri negativi)",all(len(una_cella(l))==11 and not any(formula(c) and not re.fullmatch(r"-?[0-9]+(\.[0-9]+)?",c) for c in una_cella(l)) for l in l_inj[hi[0]:]),l_inj[hi[0]:hi[0]+2])
s,hh,b=http("GET","/pagina/rapporto?da=2026-01-01&a=2026-01-31")
zr=zipfile.ZipFile(io.BytesIO(b)) if s==200 else None
conf=zr.read("confronto_M-INJ.csv").decode("utf-8").rstrip("\n").split("\n") if zr and "confronto_M-INJ.csv" in zr.namelist() else []
mod=[l for l in conf if l.startswith('"# Modello: ') or l.startswith("# Modello: ")]
check("rapporto: la riga «# Modello:» di confronto_M-INJ.csv e' UNA cella sicura (Rapporto.cs)",len(mod)==1 and len(una_cella(mod[0]))==1 and not formula(una_cella(mod[0])[0]) and "HYPERLINK" in mod[0],(s,mod))
check("rapporto: in confronto_M-INJ.csv nessuna cella di nessuna riga «#» comincia come una formula",all(not formula(c) for l in conf if e_nota(l) for c in una_cella(l)),[l for l in conf if e_nota(l) and any(formula(c) for c in una_cella(l))][:2])
# SP-4: the file of the model disappears while the program runs
s,pre=get("/api/verdetto?"+qv(modello="M-GONE",da=DA,a=AA))
check("M-GONE col file al suo posto: «coerente»",s==200 and pre["esito"]=="COERENTE",(s,pre and pre.get("esito")))
os.remove(DATA+"/modelli/gone.csv")
s,g=get("/api/verdetto?"+qv(modello="M-GONE",da=DA,a=AA))
check("M-GONE senza il file, JSON: 200, «non calcolabile» con la frase del lettore, nessun numero",s==200 and g["esito"]=="NON_CALCOLABILE" and g["parola"]=="non calcolabile" and g["frase"].startswith("Non calcolabile: ") and len(g["frase"])>25 and g["mensile"] is None and g["mesi"]==[],(s,g and g.get("frase")))
s,hh,b=http("GET","/api/verdetto?"+qv(modello="M-GONE",da=DA,a=AA,formato="csv"),headers={"X-Chiave":KEY})
cg=b.decode("utf-8");lg=cg.rstrip("\n").split("\n")
ver=[l for l in lg if "Verdetto: non calcolabile" in l]
check("M-GONE senza il file, CSV: 200 text/csv (non 400), la riga «# Verdetto: non calcolabile» con la STESSA frase del JSON, l'intestazione della tabella e nessuna riga",
      s==200 and hh.get("content-type","").startswith("text/csv") and len(ver)==1 and g["frase"].replace('"','""') in ver[0] and lg[-1].startswith("risoluzione;periodo;") and sum(1 for l in lg if not l.startswith("#") and not l.startswith('"#'))==1,(s,hh.get("content-type"),cg[:600]))
check("M-GONE: ogni riga del CSV «#» e' una cella; la pagina (/pagina/verdetto) dice la stessa cosa",all(len(una_cella(l))==1 for l in lg[:-1]) and get("/pagina/verdetto?"+qv(modello="M-GONE",da=DA,a=AA),key=False)[1]["frase"]==g["frase"],lg[:3])
s,hh,b=http("GET","/pagina/rapporto?da=2026-01-01&a=2026-01-31")
zr=zipfile.ZipFile(io.BytesIO(b)) if s==200 else None
cgone=zr.read("confronto_M-GONE.csv").decode("utf-8") if zr and "confronto_M-GONE.csv" in zr.namelist() else ""
check("rapporto con il file sparito: 200 e la riga «# Non calcolabile:» e' una cella",s==200 and any("Non calcolabile:" in l and len(una_cella(l))==1 for l in cgone.split("\n") if l.startswith("#") or l.startswith('"#')),(s,cgone[:300]))

sec("Sensori finti (v4, 21 giorni di passato): il modello finto solo con finti=si sotto /api")
s,hh,b=http("GET","/pagina/configurazione",headers=PAGE);TOKEN=json.loads(b)["gettone"]
t_avvia0=time.time()
s,hh,b=http("POST","/pagina/configurazione/sensori-finti/avvia",body=b"{}",headers=dict(PAGE,**{"Content-Type":"application/json","X-Gettone":TOKEN}))
t_avvia=time.time()
check("sensori finti avviati",s==200 and json.loads(b)["sensori_di_prova"]["attivi"] is True,(s,b[:200]))
print("  (avvio dei sensori finti con 21 giorni di passato: %.2f s; file dell'archivio finto: %d byte)"%(time.time()-t_avvia0,sum(os.path.getsize(DATA+"/"+f) for f in os.listdir(DATA) if f.startswith("prova"))))
now=datetime.datetime.now(UTC);FD=iso(now-datetime.timedelta(days=30));FA=iso(now+datetime.timedelta(hours=1))
s,e=get("/api/verdetto?"+qv(modello="PROVA-MODELLO",da=FD,a=FA))
check("/api/verdetto PROVA-MODELLO senza finti=si: 404",s==404,(s,e))
s,fj=get("/api/verdetto?"+qv(modello="PROVA-MODELLO",da=FD,a=FA,finti="si"))
check("con finti=si: 200, dati_inventati, nota_finti (21 giorni), modello finto",s==200 and fj["dati_inventati"].startswith("DATI INVENTATI") and fj["nota_finti"].startswith("Sensori finti:") and "ultimi 21 giorni" in fj["nota_finti"] and fj["modello"]["finto"] is True,(s,fj and fj.get("nota_finti")))
check("il verdetto sui GIORNI e' calcolabile subito (almeno 14 giorni contati), provvisorio; quello sui MESI no (servono 3 mesi contati)",fj["esito"] in ("COERENTE","DA_RIVEDERE") and fj["base_del_giudizio"]=="giorno" and fj["provvisorio"] is True
      and fj["giornaliero"]["calcolabile"] and fj["giornaliero"]["contati"]>=14 and not fj["mensile"]["calcolabile"] and "servono almeno 3 mesi contati" in fj["mensile"]["motivo"],(fj["esito"],fj["giornaliero"]["contati"],fj["mensile"]["motivo"]))
# the numbers of an independent implementation: the factor of the solar day f = 0.90 + trunc4(0.20·u), u from SplitMix64 (seed 4040, type 0, day number); a whole day measured = 72.0 + 101.4·f, the model 0.9·(72.0 + 101.4) = 156.06
M64=(1<<64)-1
def mix(x):
    x=(x+0x9E3779B97F4A7C15)&M64;x=((x^(x>>30))*0xBF58476D1CE4E5B9)&M64;x=((x^(x>>27))*0x94D049BB133111EB)&M64;return x^(x>>31)
def fattore(day):
    u=(mix(mix(mix(4040)^0)^(day.toordinal()-1))%1000000)/1000000
    return 0.90+int(0.20*u*10000)/10000
check("l'implementazione indipendente del fattore dà i numeri a mano della 0.4.41 (05.12.2026: 0.9745, 06.12.2026: 0.9344)",abs(fattore(datetime.date(2026,12,5))-0.9745)<1e-9 and abs(fattore(datetime.date(2026,12,6))-0.9344)<1e-9,(fattore(datetime.date(2026,12,5)),fattore(datetime.date(2026,12,6))))
intere=[g for g in fj["giorni"] if g["contato"] and g["parti"]==24 and g["parti_usate"]==24]
check("almeno 19 giorni interi contati, tutti con il modello 156.06 e il misurato 72.0 + 101.4·f (entro 0.03 kWh, 24 arrotondamenti al millesimo)",len(intere)>=19 and all(g["modello_kwh"]=="156.06" and abs(float(g["misurato_kwh"])-(72.0+101.4*fattore(datetime.date.fromisoformat(g["nome"]))))<=0.03 for g in intere),[(g["nome"],g["misurato_kwh"],72.0+101.4*fattore(datetime.date.fromisoformat(g["nome"]))) for g in intere][:3])
# NMBE and CV(RMSE) of the days: recomputed here from the counted days of the answer (Decimal, half away from zero)
from decimal import Decimal,ROUND_HALF_UP
cd=[(Decimal(g["misurato_kwh"]),Decimal(g["modello_kwh"])) for g in fj["giorni"] if g["contato"]]
sm=sum(m for m,_ in cd);nm=(sum(m-x for m,x in cd)/sm*100).quantize(Decimal("0.1"),ROUND_HALF_UP);cv=(Decimal(str((float(sum((m-x)**2 for m,x in cd))/len(cd))**0.5))/(sm/len(cd))*100).quantize(Decimal("0.1"),ROUND_HALF_UP)
check("NMBE e CV(RMSE) dei giorni: ricalcolati qui dai giorni contati della risposta (%s e %s)"%(nm,cv),len(cd)==fj["giornaliero"]["contati"] and Decimal(str(fj["giornaliero"]["nmbe_pct"]))==nm and Decimal(str(fj["giornaliero"]["cv_rmse_pct"]))==cv,(fj["giornaliero"]["nmbe_pct"],nm,fj["giornaliero"]["cv_rmse_pct"],cv))
s,pj=get("/pagina/verdetto?"+qv(modello="PROVA-MODELLO",da=FD,a=FA),key=False)
check("/pagina/verdetto vede il modello finto, segnato",s==200 and "dati_inventati" in pj,s)
s,hh,b=http("GET","/pagina/verdetto?"+qv(modello="PROVA-MODELLO",da=FD,a=FA,formato="csv"))
check("CSV del modello finto: prima riga «# DATI INVENTATI…», poi la nota",s==200 and b.decode("utf-8").startswith("# DATI INVENTATI: sensori di prova, letture generate dal programma. Non sono misure.\n# Sensori finti:"),b[:200])
s,rows_all,pages=tutte_le_letture()
check("/api/letture con i sensori finti accesi (circa 139'000 letture inventate nell'altro archivio): TUTTE le pagine, 8'638 letture, mai una «PROVA-»",s==200 and len(rows_all)==8638 and pages==9 and not any(("PROVA" in json.dumps(r)) for r in rows_all),(s,pages,len(rows_all)))
s,mm=get("/api/verdetto?"+qv(modello="M-EP",da=DA,a=AA))
check("il verdetto del modello vero non cambia con i sensori finti accesi",s==200 and mm["esito"]=="COERENTE" and mm["mensile"]["cv_rmse_pct"]==8.4 and "dati_inventati" not in mm,(s,mm and mm.get("esito")))

stop()
ll=open(LOG,"rb").read().decode("utf-8","replace")
check("nessuna eccezione non gestita nel log",not re.search(r"Unhandled exception|fail: |Exception:|   at Swiss",ll),[x for x in ll.splitlines() if re.search(r"Unhandled|fail:|Exception:",x)][:5])
check("la chiave non e' nel log",KEY not in ll)
print("\nTOTALE: %d superati, %d falliti"%(ok,fail))
sys.exit(1 if fail else 0)
