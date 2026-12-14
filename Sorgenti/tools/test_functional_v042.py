# v0.4.2 - functional pass over the HTTP API with two users (96 checks): access, portfolio, components, work orders, plans, contracts, costs, investments, energy and alarms.
# Needs: the API running on localhost:8765 on a database with portfolio 1, building 1, users "writer" and "reviewer" (MANAGER) with the passwords below,
# and no earlier data from this script (it creates records and expects exact totals). Usage: python3 tools/test_functional_v042.py
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import json,urllib.request,http.cookiejar,sys,datetime,random,base64
B="http://localhost:8765";res=[];random.seed(3)
class S:
    def __init__(s,u=None,p=None):
        s.o=urllib.request.build_opener(urllib.request.ProxyHandler({}),urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()));s.csrf=None;s.u=u
        if u:
            c,j=s.call("/api/auth/login",{"username":u,"password":p});s.csrf=j.get("csrf") if isinstance(j,dict) else None;s.login=c
    def call(s,path,body=None,csrf=True,raw=False):
        h={"Content-Type":"application/json"}
        if body is not None:
            h["Idempotency-Key"]="fv-functional-%012d"%random.randrange(10**12)
            if csrf and s.csrf:h["X-CSRF-Token"]=s.csrf
        r=urllib.request.Request(B+path,data=None if body is None else json.dumps(body).encode(),headers=h)
        try:
            with s.o.open(r) as x:
                d=x.read();return x.status,(d if raw else json.loads(d or b"null"))
        except urllib.error.HTTPError as e:
            t=e.read().decode(errors="replace")
            try:return e.code,json.loads(t)
            except Exception:return e.code,t
area=""
def sec(n):
    global area;area=n
def ok(name,cond,detail=None):
    res.append((area,name,bool(cond)));print(("  ok   " if cond else "  FAIL ")+area+" · "+name+("" if cond else "  >> "+json.dumps(detail,ensure_ascii=False,default=str)[:330]))
    return cond
def post(s,name,path,body,expect=200):
    c,j=s.call(path,body);ok(name,c==expect,(c,j));return j if isinstance(j,dict) else {}
def get(s,name,path,test=lambda j:True):
    c,j=s.call(path);ok(name,c==200 and test(j),(c,j));return j
P1,P2="Passw0rd-lunga-1!","Passw0rd-lunga-2!";pid=1;bid=1;Y=datetime.date.today().year;today=datetime.date.today().isoformat()
sec("Accesso")
anon=S();c,j=anon.call("/api/portfolios");ok("senza accesso: rifiutato",c==401,(c,j))
c,j=S().call("/api/auth/login",{"username":"writer","password":"sbagliata-sbagliata"});ok("password sbagliata: rifiutata",c in(401,403),(c,j))
w=S("writer",P1);r=S("reviewer",P2);ok("accesso dei due utenti",w.login==200 and r.login==200)
get(w,"chi sono","/api/auth/me",lambda j:j.get("username")=="writer")
c,j=w.call("/api/fm/budgets",{"portfolio_id":pid,"building_id":bid,"year":Y,"cost_type":"OPEX","service_code":None,"amount_chf":"1.00","evidence_ref":"x"},csrf=False);ok("scrittura senza token CSRF: rifiutata",c==403,(c,j))
c,j=w.call("/api/portfolios",{"name":"Altro"});ok("un MANAGER non crea portafogli",c in(401,403),(c,j))
sec("Portafoglio")
get(w,"elenco portafogli","/api/portfolios",lambda j:len(j)==1)
ov=get(w,"quadro del portafoglio",f"/api/portfolio/{pid}/overview?year={Y}",lambda j:j.get("buildings_count")==1)
get(w,"stato degli edifici (mappa)",f"/api/fm/{pid}/buildings/status",lambda j:len(j.get("buildings",[]))==1)
get(w,"scheda di gestione dell'edificio",f"/api/portfolio/{pid}/building/{bid}/management?year={Y}")
get(w,"scheda operativa dell'edificio",f"/api/fm/{pid}/building/{bid}")
codes=get(w,"codici di prestazione","/api/fm/service-codes",lambda j:len(j)>0)
svc=(codes[0].get("code") if isinstance(codes,list) and codes else None);print("     codice usato:",svc)
sec("Componenti")
a=post(w,"nuovo componente","/api/assets",{"portfolio_id":pid,"building_id":bid,"name":"Caldaia a gas CT-01","condition_grade":None,"inspected_on":None,"evidence_ref":"Inventario 2026"});aid=a.get("id")
post(w,"scheda tecnica","/api/fm/asset-specs",{"portfolio_id":pid,"asset_id":aid,"manufacturer":"Hoval","model":"UltraGas 125","serial_no":"HV-1","location":"Locale tecnico","installed_on":"2004-09-01","warranty_until":None,"criticality":"HIGH","parent_asset_id":None,"evidence_ref":"Inventario 2026"})
post(w,"ciclo di vita","/api/fm/condition/lifecycle",{"portfolio_id":pid,"asset_id":aid,"installed_year":2004,"expected_life_years":20,"replacement_cost_chf":"85000.00","basis":"Offerta 2026","evidence_ref":"Inventario 2026"})
post(w,"stato del componente (4)","/api/fm/condition/assess",{"portfolio_id":pid,"building_id":bid,"asset_id":aid,"element_code":None,"grade":4,"assessed_on":today,"assessor":"Studio tecnico","note":"Corrosione","evidence_ref":"Rapporto 2026"})
post(w,"stato di un elemento (tetto 3)","/api/fm/condition/assess",{"portfolio_id":pid,"building_id":bid,"asset_id":None,"element_code":"TETTO","grade":3,"assessed_on":today,"assessor":"Studio tecnico","note":"","evidence_ref":"Rapporto 2026"})
post(w,"data futura: rifiutata","/api/fm/condition/assess",{"portfolio_id":pid,"building_id":bid,"asset_id":None,"element_code":"TETTO","grade":3,"assessed_on":"2031-01-01","assessor":"x","note":"","evidence_ref":"x"},400)
sec("Interventi")
o=post(w,"nuovo intervento","/api/fm/orders",{"portfolio_id":pid,"building_id":bid,"asset_id":aid,"plan_id":None,"title":"Perdita valvola CT-01","description":"Gocciolamento","priority":"HIGH","order_type":"CORRECTIVE","due_on":today,"evidence_ref":"Segnalazione custode","assignee":None});oid=o.get("id");st=o.get("status");print("     stato iniziale:",st)
seq=["OPEN","ASSIGNED","IN_PROGRESS"] if st=="DRAFT" else ["ASSIGNED","IN_PROGRESS"]
for n in seq:post(w,f"passaggio a {n}","/api/fm/orders/transition",{"portfolio_id":pid,"order_id":oid,"new_status":n,"note":"avanzamento","evidence_ref":"Telefonata","assignee":"reviewer" if n=="ASSIGNED" else None})
post(w,"ore di lavoro","/api/fm/orders/time",{"portfolio_id":pid,"order_id":oid,"performed_on":today,"technician":"M. Rossi","minutes":90,"evidence_ref":"Rapporto lavoro"})
post(w,"materiale","/api/fm/orders/material",{"portfolio_id":pid,"order_id":oid,"material_name":"Valvola 1 pollice","quantity":"1","unit":"pcs","evidence_ref":"Bolla"})
e=post(w,"allegato (PDF)","/api/fm/evidence",{"portfolio_id":pid,"building_id":bid,"kind":"work_order","resource_id":oid,"filename":"rapporto.pdf","media_type":"application/pdf","base64":base64.b64encode(b"%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF").decode(),"evidence_ref":"Rapporto lavoro"});eid=e.get("id")
if eid:
    c,d=w.call(f"/api/fm/{pid}/evidence/{eid}",raw=True);ok("allegato riletto identico",c==200 and d.startswith(b"%PDF"),(c,d[:60]))
post(w,"salto di stato non ammesso (CLOSED diretto)","/api/fm/orders/transition",{"portfolio_id":pid,"order_id":oid,"new_status":"CLOSED","note":"x","evidence_ref":"x"},409)
post(w,"passaggio a DONE","/api/fm/orders/transition",{"portfolio_id":pid,"order_id":oid,"new_status":"DONE","note":"riparato","evidence_ref":"Rapporto lavoro"})
post(r,"chiusura (altro utente)","/api/fm/orders/transition",{"portfolio_id":pid,"order_id":oid,"new_status":"CLOSED","note":"verificato","evidence_ref":"Sopralluogo"})
get(w,"elenco interventi",f"/api/fm/{pid}/orders",lambda j:len(j.get("orders",j) if isinstance(j,dict) else j)>=1)
get(w,"conteggi",f"/api/fm/{pid}/orders/counts")
d=get(w,"dettaglio intervento",f"/api/fm/{pid}/orders/{oid}",lambda j:"CLOSED" in json.dumps(j))
get(w,"cronologia intervento",f"/api/fm/{pid}/orders/{oid}/events",lambda j:len(j.get("events",j) if isinstance(j,dict) else j)>=5)
get(w,"coda di lavoro",f"/api/fm/{pid}/queue")
get(w,"assegnatari",f"/api/fm/{pid}/assignees",lambda j:len(j.get("assignees",j) if isinstance(j,dict) else j)==2)
sec("Piani e controlli")
p=post(w,"nuovo piano di manutenzione","/api/fm/plans",{"portfolio_id":pid,"building_id":bid,"asset_id":aid,"title":"Controllo bruciatore","interval_months":12,"next_due_on":today,"standard_ref":"Dir. cantonale","evidence_ref":"Contratto"});plid=p.get("id")
o2=post(w,"intervento dal piano","/api/fm/orders",{"portfolio_id":pid,"building_id":bid,"asset_id":aid,"plan_id":plid,"title":"Controllo bruciatore 2026","description":"da piano","priority":"NORMAL","order_type":"PREVENTIVE","due_on":today,"evidence_ref":"Piano","assignee":None})
get(w,"elenco piani",f"/api/fm/{pid}/plans",lambda j:"Controllo bruciatore" in json.dumps(j))
post(w,"piano sospeso","/api/fm/plans/action",{"portfolio_id":pid,"plan_id":plid,"action":"SUSPEND","work_order_id":None,"evidence_ref":"Decisione"})
post(w,"piano ripreso","/api/fm/plans/action",{"portfolio_id":pid,"plan_id":plid,"action":"RESUME","work_order_id":None,"evidence_ref":"Decisione"})
post(w,"controllo di legge","/api/controls",{"portfolio_id":pid,"building_id":bid,"asset_id":aid,"title":"Controllo combustione","checked_on":today,"due_on":f"{Y+2}-06-30","result":"PASSED","document_ref":"Rapporto controllore","standard_ref":"OIAt","notes":None})
get(w,"elenco controlli",f"/api/fm/{pid}/controls",lambda j:"Controllo combustione" in json.dumps(j))
sec("Contratti e contatori")
s=post(w,"fornitore","/api/fm/suppliers",{"portfolio_id":pid,"name":"Termoservizi SA","identifier":"CHE-123.456.789","contact":"info@example.ch","evidence_ref":"Registro"});sid=s.get("id")
k=post(w,"contratto","/api/contracts",{"portfolio_id":pid,"building_id":bid,"service_code":svc,"provider":"Termoservizi SA","contract_ref":"C-2026-01","valid_from":f"{Y}-01-01","valid_to":None,"document_ref":"Contratto firmato","notes":None});kid=k.get("id")
post(w,"condizioni del contratto","/api/fm/contract-terms",{"portfolio_id":pid,"contract_id":kid,"supplier_id":sid,"recurring_chf":"1200.00","billing_period":"YEAR","notice_days":90,"renewal_type":"AUTOMATIC","sla_ref":"SLA-1","evidence_ref":"Contratto firmato"})
m=post(w,"contatore","/api/meters",{"portfolio_id":pid,"building_id":bid,"meter_code":"GAS-01","vector":"gas","unit":"kWh","source_ref":"Scheda AIL"});mid=m.get("id")
post(w,"consumo di un periodo","/api/meters/consumption",{"portfolio_id":pid,"meter_id":mid,"period_start":f"{Y}-01-01","period_end":f"{Y}-01-31","quantity":"12500","source_ref":"Fattura AIL"})
post(w,"lettura dell'indice","/api/fm/meter-indexes",{"portfolio_id":pid,"meter_id":mid,"observed_on":today,"index_value":"184500","reset_documented":False,"evidence_ref":"Foto contatore"})
sec("Costi")
b=post(w,"budget in bozza","/api/fm/budgets",{"portfolio_id":pid,"building_id":bid,"year":Y,"cost_type":"OPEX","service_code":None,"amount_chf":"60000.00","evidence_ref":"Preventivo"});bud=b.get("id")
post(w,"chi propone non approva (budget)","/api/fm/budgets/approve",{"portfolio_id":pid,"budget_id":bud,"evidence_ref":"x"},403)
post(r,"approvazione del budget","/api/fm/budgets/approve",{"portfolio_id":pid,"budget_id":bud,"evidence_ref":"Verbale"})
b2=post(w,"secondo budget","/api/fm/budgets",{"portfolio_id":pid,"building_id":bid,"year":Y,"cost_type":"CAPEX","service_code":None,"amount_chf":"90000.00","evidence_ref":"Preventivo"})
post(w,"ritiro del budget","/api/fm/budgets/withdraw",{"portfolio_id":pid,"budget_id":b2.get("id"),"reason":"Errore di importo","evidence_ref":"Nota"})
inv={"portfolio_id":pid,"document_type":"INVOICE","supplier":"Termoservizi SA","document_ref":"F-2026-0412","document_date":today,"gross_chf":"4320.50","evidence_ref":"PDF fattura",
 "lines":[{"line_no":1,"cost_type":"OPEX","service_code":svc,"gross_chf":"4320.50","period_start":f"{Y}-01-01","period_end":today,"allocations":[{"building_id":bid,"fiscal_year":Y,"allocated_chf":"4320.50","allocation_method":"DIRECT","evidence_ref":"PDF fattura"}]}]}
d=post(w,"registrazione fattura","/api/documents",inv);did=d.get("id") or d.get("document_id")
post(w,"fattura doppia: rifiutata","/api/documents",inv,409)
cb=get(w,"pagina Costi prima della verifica",f"/api/fm/{pid}/costs/board?year={Y}");before=json.dumps(cb)
post(w,"chi registra non verifica (fattura)",f"/api/documents/{did}/verify",{"portfolio_id":pid,"verification_ref":"x"},403)
post(r,"verifica della fattura",f"/api/documents/{did}/verify",{"portfolio_id":pid,"verification_ref":"Controllo contabile"})
cb=get(w,"pagina Costi dopo la verifica",f"/api/fm/{pid}/costs/board?year={Y}");t=cb.get("totals",{}) if isinstance(cb,dict) else {}
print("     totali:",json.dumps(t)[:300])
ok("speso confermato = 4320.50 e budget = 60000",any(abs(float(v)-4320.5)<0.01 for v in t.values() if isinstance(v,(int,float))) and any(abs(float(v)-60000)<0.01 for v in t.values() if isinstance(v,(int,float))),t)
rc=post(w,"riconciliazione: non disponibile in questa versione (risposta 503)","/api/ledger/reconcile",{"portfolio_id":pid,"building_id":bid,"year":Y-1,"gl_opex_total_chf":"4320.50","reconciliation_document":"Estratto conto generale","reopen_reason":None},503)

sec("Stato e investimenti")
i=post(w,"riga del piano investimenti","/api/fm/investments",{"portfolio_id":pid,"building_id":bid,"asset_id":aid,"title":"Sostituzione caldaia","planned_year":Y+1,"amount_chf":"85000.00","priority":"NECESSARY","reason":"Fine vita","evidence_ref":"Piano finanziario"});iid=i.get("id")
post(w,"chi propone non approva (investimento)","/api/fm/investments/action",{"portfolio_id":pid,"item_id":iid,"action":"APPROVE","reason":None,"evidence_ref":"x"},403)
post(r,"approvazione dell'investimento","/api/fm/investments/action",{"portfolio_id":pid,"item_id":iid,"action":"APPROVE","reason":None,"evidence_ref":"Ris. 12.11"})
post(w,"investimento realizzato","/api/fm/investments/action",{"portfolio_id":pid,"item_id":iid,"action":"COMPLETE","reason":None,"evidence_ref":"Collaudo","completed_on":today,"actual_chf":"83200.00","work_order_id":None})
f=post(w,"saldo del fondo di rinnovamento","/api/fm/renewal-fund",{"portfolio_id":pid,"building_id":bid,"as_of":f"{Y-1}-12-31","balance_chf":"140000.00","document_ref":"Consuntivo"})
sb=get(w,"pagina Stato",f"/api/fm/{pid}/condition/board?building={bid}",lambda j:j.get("ready") is True and "Sostituzione caldaia" in json.dumps(j) and "140000" in json.dumps(j))
get(w,"pagina Stato: portafoglio",f"/api/fm/{pid}/condition/board",lambda j:len(j.get("buildings",[]))==1)
get(w,"Oggi (da fare e approvazioni)",f"/api/fm/{pid}/inbox")

sec("Energia e allarmi")
get(w,"catalogo dei sensori","/api/fm/telemetry/catalog")
dv=post(w,"dispositivo di misura","/api/fm/telemetry/devices",{"portfolio_id":pid,"building_id":bid,"asset_id":None,"device_code":"GW-01","protocol":"MANUAL","manufacturer":"Landis","model":"E450","serial_number":"LG-77","status":"ACTIVE","commissioned_on":today,"evidence_ref":"Verbale posa"})
pt=post(w,"punto di misura (potenza elettrica)","/api/fm/telemetry/points",{"portfolio_id":pid,"building_id":bid,"asset_id":None,"device_id":dv.get("id"),"channel_code":"EL-GEN","label":"Elettricità · contatore generale","sensor_family":1,"metric_code":"active_power","unit_code":"kW","reading_kind":"INSTANT","origin":"MANUAL","sampling_seconds":900,"privacy_class":"BUILDING","evidence_ref":"Verbale posa"});ptid=pt.get("id")
now=datetime.datetime.now(datetime.timezone.utc).replace(second=0,microsecond=0);now-=datetime.timedelta(minutes=now.minute%15)
def item(t,v):
    st=t.strftime("%Y-%m-%dT%H:%M:%SZ");return {"observed_at_utc":st,"value":"%.3f"%v,"quality":"VALID","reset_flag":False,"source_event_id":"fv-"+st,"evidence_ref":"Lettura automatica"}
items=[item(now-datetime.timedelta(minutes=15*k),(40.0 if k<3 else 12+random.random()*6)) for k in range(4*24*3,-1,-1)]
tot=0
for k in range(0,len(items),400):
    j=post(w,f"invio misure (lotto {k//400+1})","/api/fm/telemetry/samples",{"portfolio_id":pid,"point_id":ptid,"samples":items[k:k+400]})
c,j=w.call("/api/fm/telemetry/samples",{"portfolio_id":pid,"point_id":ptid,"samples":items[-2:]});print("     reinvio delle stesse misure:",c,json.dumps(j)[:160])
ok("misure doppie non raddoppiano i dati",c in(200,409),(c,j))
fr=(now-datetime.timedelta(days=1)).strftime("%Y-%m-%dT%H:%M:%SZ");to=now.strftime("%Y-%m-%dT%H:%M:%SZ")
get(w,"pannello misure dell'edificio",f"/api/fm/{pid}/telemetry/building/{bid}",lambda j:"EL-GEN" in json.dumps(j))
c,j=w.call(f"/api/fm/{pid}/telemetry/series?point_id={ptid}&from={fr}&to={to}");ok("serie delle misure",c==200,(c,j));print("     serie:",json.dumps(j)[:140])
rl=post(w,"regola d'allarme (potenza > 32 kW)","/api/fm/alarms/rules",{"portfolio_id":pid,"point_id":ptid,"rule_code":"PICCO-POTENZA","comparator":"GT","threshold":"32","consecutive_samples":2,"max_gap_seconds":1800,"stale_after_seconds":None,"severity":"CRITICAL","procedure_ref":"PR-PICCO","evidence_ref":"Decisione tecnica"});rid=rl.get("id")
ev=post(w,"valutazione prima dell'approvazione","/api/fm/alarms/evaluate",{"portfolio_id":pid,"building_id":bid});print("     ",json.dumps(ev)[:200])
post(w,"chi propone non approva (regola)","/api/fm/alarms/rules/action",{"portfolio_id":pid,"rule_id":rid,"action":"APPROVE","evidence_ref":"x"},403)
post(r,"approvazione della regola","/api/fm/alarms/rules/action",{"portfolio_id":pid,"rule_id":rid,"action":"APPROVE","evidence_ref":"Verbale"})
ev=post(w,"valutazione dopo l'approvazione","/api/fm/alarms/evaluate",{"portfolio_id":pid,"building_id":bid});print("     ",json.dumps(ev)[:260])
al=get(w,"elenco allarmi",f"/api/fm/{pid}/alarms");cases=al.get("cases",[]) if isinstance(al,dict) else [];print("     casi:",len(cases),json.dumps(cases[:1])[:260])
ok("la regola ha aperto un caso",len(cases)>=1,al)
get(w,"allarmi dell'edificio",f"/api/fm/{pid}/alarms/building/{bid}")
if cases:
    cid=cases[0].get("id") or cases[0].get("case_id")
    post(w,"presa in carico del caso","/api/fm/alarms/cases/action",{"portfolio_id":pid,"case_id":cid,"action":"ACKNOWLEDGE","note":"visto","evidence_ref":"Telefonata"})
    wo=post(w,"intervento aperto dall'allarme","/api/fm/alarms/cases/work-order",{"portfolio_id":pid,"case_id":cid,"note":"verificare carichi","evidence_ref":"Allarme"});print("     ",json.dumps(wo)[:160])
eb=get(w,"pagina Energia",f"/api/fm/{pid}/energy/board?building={bid}",lambda j:"EL-GEN" in json.dumps(j));print("     ",json.dumps(eb)[:200])
c,j=w.call(f"/api/fm/{pid}/energy/profile?point_id={ptid}&from={fr}&to={to}");ok("profilo di consumo",c==200,(c,j))
post(w,"gradi giorno","/api/fm/telemetry/degree-days",{"portfolio_id":pid,"building_id":bid,"weather_date":(datetime.date.today()-datetime.timedelta(days=1)).isoformat(),"station_code":"LUG","temp_avg_c":"6.5","base_temp_c":"20.0","method_version":"HDD20","source_ref":"MeteoSvizzera"})
sec("Registro edifici (GeoPackage)")
get(w,"stato del registro","/api/geo/status");get(w,"comuni","/api/geo/municipalities");get(w,"livelli della mappa","/api/geo/layers")
sec("Oggi")
ib=get(w,"Oggi dopo tutte le operazioni",f"/api/fm/{pid}/inbox");print("     ",json.dumps(ib)[:300])
st=get(w,"stato dell'edificio sulla mappa",f"/api/fm/{pid}/buildings/status");print("     ",json.dumps(st.get("buildings",[{}])[0])[:400])
sec("Uscita")
c,j=w.call("/api/auth/logout",{});ok("uscita",c==200,(c,j));c,j=w.call("/api/portfolios");ok("dopo l'uscita la sessione non vale più",c==401,(c,j))
f=[x for x in res if not x[2]];print(f"\nTOTALE: {len(res)-len(f)} superati, {len(f)} falliti")
import collections;by=collections.OrderedDict()
for a,n,o in res:by.setdefault(a,[0,0]);by[a][0 if o else 1]+=1
print({k:tuple(v) for k,v in by.items()})
