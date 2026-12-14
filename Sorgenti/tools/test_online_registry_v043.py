# v0.4.3 - new installation WITHOUT GeoPackage: portfolio created by the administrator, a real building found in the federal
# register (geo.admin.ch) and added to the portfolio. Needs internet and the API running on localhost:8765 on an EMPTY database
# with one ADMIN and one MANAGER. Usage: python3 tools/test_online_registry_v043.py <admin> <admin password> <manager> <manager password>
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import json,sys,urllib.request,http.cookiejar,random
B="http://localhost:8765";ok=fail=0
class S:
    def __init__(s,u,p):
        s.o=urllib.request.build_opener(urllib.request.ProxyHandler({}),urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()));s.csrf=None
        c,j=s.call("/api/auth/login",{"username":u,"password":p});s.csrf=j.get("csrf") if isinstance(j,dict) else None;s.login=c
    def call(s,path,body=None):
        h={"Content-Type":"application/json"}
        if body is not None:
            h["Idempotency-Key"]="online-registry-%012d"%random.randrange(10**12)
            if s.csrf:h["X-CSRF-Token"]=s.csrf
        r=urllib.request.Request(B+path,data=None if body is None else json.dumps(body).encode(),headers=h)
        try:
            with s.o.open(r) as x:return x.status,json.loads(x.read() or b"null")
        except urllib.error.HTTPError as e:
            t=e.read().decode(errors="replace")
            try:return e.code,json.loads(t)
            except Exception:return e.code,t
def check(name,cond,detail=None):
    global ok,fail
    if cond:ok+=1
    else:fail+=1
    print(("PASS " if cond else "FAIL ")+name+("" if cond else " | "+json.dumps(detail,ensure_ascii=False,default=str)[:300]))
a=S(sys.argv[1],sys.argv[2]);m=S(sys.argv[3],sys.argv[4]);check("accesso dei due utenti",a.login==200 and m.login==200)
c,j=a.call("/api/registry/mode");check("modalità: registro online",c==200 and j.get("local") is False,j)
c,j=a.call("/api/geo/status");check("stato: ONLINE",c==200 and j.get("status")=="ONLINE",j)
c,j=a.call("/api/geo/viewport?bbox=8.9,45.8,9.0,45.9&zoom=14&limit=750");check("mappa: nessun punto REA di massa",c==200 and j.get("features")==[] and j["metadata"]["total_in_bbox"]==0,j)
c,j=a.call("/api/geo/search-v2?q=Via%20Municipio%2013%20Mendrisio&page=1&page_size=20");hit=[i for i in (j.get("items",[]) if c==200 else []) if i.get("street")=="Via Municipio" and i.get("house_number")=="13"]
check("ricerca per indirizzo: Via Municipio 13, Mendrisio",len(hit)==1 and hit[0]["postcode"]==6850 and 45<hit[0]["lat"]<46,(c,j));egid=hit[0]["egid"] if hit else 0
c,j=a.call(f"/api/geo/search-v2?q={egid}");check("ricerca per EGID",c==200 and len(j["items"])==1 and j["items"][0]["egid"]==egid,(c,j))
c,j=a.call(f"/api/geo/building-dossier?egid={egid}");check("scheda dell'edificio",c==200 and j["building"]["municipality"]=="Mendrisio" and j["provenance"]["live_federal_lookup"] is True and len(j["addresses"])>=1,(c,str(j)[:300]))
c,j=a.call("/api/geo/building-dossier?egid=999999999");check("EGID inesistente: 404 con frase chiara",c==404 and "non trovato" in j.get("error",""),(c,j))
c,j=a.call("/api/geo/search-v2?q=x");check("ricerca di un solo carattere: nessuna richiesta, elenco vuoto",c==200 and j["items"]==[],(c,j))
c,j=urllib.request.build_opener(urllib.request.ProxyHandler({})).open(B+"/api/geo/status").status,None
try:
    urllib.request.build_opener(urllib.request.ProxyHandler({})).open(B+"/api/geo/search-v2?q=Mendrisio");check("ricerca senza accesso rifiutata",False)
except urllib.error.HTTPError as e:check("ricerca senza accesso rifiutata (401)",e.code==401,e.code)
c,j=m.call("/api/portfolios",{"name":"Non permesso"});check("un MANAGER non crea portafogli",c==403,(c,j))
c,j=a.call("/api/portfolios",{"name":"Immobili di prova"});check("l'amministratore crea il portafoglio",c==200,(c,j));pid=j.get("id",0)
c,j=m.call("/api/buildings/add",{"portfolio_id":pid,"egid":egid});check("un MANAGER non aggiunge edifici",c==403,(c,j))
c,j=a.call("/api/buildings/add",{"portfolio_id":pid,"egid":egid});check("l'amministratore aggiunge l'edificio dal registro",c==200 and j.get("created") is True and j.get("located") is True,(c,j));bid=j.get("building_id",0)
c,j=a.call("/api/buildings/add",{"portfolio_id":pid,"egid":egid});check("stesso edificio due volte: rifiutato",c==409,(c,j))
c,j=a.call("/api/buildings/add",{"portfolio_id":pid,"egid":999999999});check("EGID inesistente: non aggiunto",c==404,(c,j))
c,j=a.call("/api/buildings/add",{"portfolio_id":pid,"egid":-5});check("EGID non valido: rifiutato",c==400,(c,j))
c,j=a.call("/api/buildings/add",{"portfolio_id":987654,"egid":egid});check("portafoglio inesistente: rifiutato",c==404,(c,j))
c,j=a.call(f"/api/portfolio/{pid}/overview?year=2026");b=(j.get("buildings") or [{}])[0] if c==200 else {}
check("l'edificio è nel portafoglio con coordinate",c==200 and j["buildings_count"]==1 and b.get("egid")==egid and b.get("lat") and b.get("lon"),(c,str(j)[:300]))
c,j=a.call(f"/api/fm/{pid}/buildings/status");check("l'edificio ha uno stato per la mappa",c==200 and len(j["buildings"])==1,(c,j))
c,j=a.call("/api/fm/orders",{"portfolio_id":pid,"building_id":bid,"asset_id":None,"plan_id":None,"title":"Primo intervento","description":"","priority":"NORMAL","order_type":"CORRECTIVE","due_on":None,"evidence_ref":"prova","assignee":None});check("si può lavorare sull'edificio: intervento creato",c==200,(c,j))
# ---- v0.4.4: entry date of the building and fiscal-year check
import datetime
Y=datetime.date.today().year
c,j=a.call(f"/api/portfolio/{pid}/building/{bid}/membership");check("data d'ingresso predefinita: 1 gennaio dell'anno in corso",c==200 and j.get("valid_from")==f"{Y}-01-01",(c,j))
bud=lambda y:a.call("/api/fm/budgets",{"portfolio_id":pid,"building_id":bid,"year":y,"cost_type":"OPEX","service_code":None,"amount_chf":"1000.00","evidence_ref":"prova"})
c,j=bud(Y-1);check("budget per l'anno prima dell'ingresso: rifiutato con spiegazione",c==400 and "non era in questo portafoglio" in j.get("error",""),(c,j))
svc=a.call("/api/fm/service-codes")[1][0]["code"]
inv=lambda y,ref:a.call("/api/documents",{"portfolio_id":pid,"document_type":"INVOICE","supplier":"Prova SA","document_ref":ref,"document_date":f"{y}-06-15","gross_chf":"100.00","evidence_ref":"PDF","lines":[{"line_no":1,"cost_type":"OPEX","service_code":svc,"gross_chf":"100.00","period_start":f"{y}-01-01","period_end":f"{y}-06-15","allocations":[{"building_id":bid,"fiscal_year":y,"allocated_chf":"100.00","allocation_method":"DIRECT","evidence_ref":"PDF"}]}]})
c,j=inv(Y-1,"ANNO-PRIMA-1");check("fattura per l'anno prima dell'ingresso: rifiutata",c==400 and "non era in questo portafoglio" in j.get("error",""),(c,j))
c,j=m.call("/api/buildings/membership-start",{"portfolio_id":pid,"building_id":bid,"valid_from":f"{Y-1}-03-01"});check("un MANAGER non cambia la data d'ingresso",c==403,(c,j))
c,j=a.call("/api/buildings/membership-start",{"portfolio_id":pid,"building_id":bid,"valid_from":"2999-01-01"});check("data d'ingresso nel futuro: rifiutata",c==400,(c,j))
c,j=a.call("/api/buildings/membership-start",{"portfolio_id":pid,"building_id":bid,"valid_from":f"{Y-1}-03-01"});check("l'amministratore anticipa la data d'ingresso",c==200 and j.get("valid_from")==f"{Y-1}-03-01",(c,j))
c,j=bud(Y-1);check("ora il budget dell'anno precedente è accettato",c==200,(c,j))
c,j=inv(Y-1,"ANNO-PRIMA-2");check("ora la fattura dell'anno precedente è accettata",c==200,(c,j))
c,j=a.call(f"/api/fm/{pid}/costs/board?year={Y-1}");check("e compaiono nella pagina Costi di quell'anno",c==200 and len(j["buildings"])==1 and j["totals"]["pending_chf"]==100 and j["totals"]["budget_draft_chf"]==1000,(c,j.get("totals") if isinstance(j,dict) else j))
c,j=bud(Y-2);check("due anni prima resta rifiutato",c==400,(c,j))
c,j=a.call("/api/buildings/membership-start",{"portfolio_id":pid,"building_id":bid,"valid_from":f"{Y}-01-01"});check("posticipare la data nasconderebbe costi: rifiutato, nulla cambia",c==409 and "non comparirebbero" in j.get("error",""),(c,j))
c,j=a.call(f"/api/portfolio/{pid}/building/{bid}/membership");check("la data è rimasta quella corretta",c==200 and j.get("valid_from")==f"{Y-1}-03-01",(c,j))
c,j=a.call("/api/buildings/add",{"portfolio_id":pid,"egid":egid+0,"valid_from":"2020-01-01"});check("aggiunta ripetuta con altra data: sempre rifiutata",c==409,(c,j))
print(f"TOTALE PASS={ok} FAIL={fail}");sys.exit(1 if fail else 0)
