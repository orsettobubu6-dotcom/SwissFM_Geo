# v0.4.43.3 (phase H, design 28, rule G-16) - the QUALIFICATION RULE «v1» (0.4.43.2) against «v2» (default) on the REAL PROGRAM (a process, `dotnet <dll>`, page port 18766, no broker). MAT-0xx = the numbering of 0.4.43.2 reused
# for the checks that need the running program with the NEW default; G16-0xx = the new cases. Every figure is recomputed from the RAW cumulative readings with tools/ricalcolo_grezzo.py (regola v1 and v2), which uses
# nothing of the program. The verdict (numbers, word, sentence) must be the same with both rules: only the qualification (class «finale» and the lists of months) can differ.
# The table of the cases (v1 against v2) is printed at the end in lines «TABELLA|...» and written in docs/RAPPORTO_MATEMATICO.md.
# Use: python3 tools/test_matematica_v04433.py <repository root> <empty work folder>      exit 1 if a check fails
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True
import os, sys, json, shutil, sqlite3, datetime, urllib.parse, importlib.util
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from comune_v0443 import Prog, waitfor, iso, UTC
from decimal import Decimal
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2])
DLL = os.environ.get("SWISSFM_DLL") or ROOT + "/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK + "/data/modelli")
HP = 18766
sp = importlib.util.spec_from_file_location("ricalcolo_grezzo", ROOT + "/tools/ricalcolo_grezzo.py"); GRZ = importlib.util.module_from_spec(sp); sp.loader.exec_module(GRZ)
ok = fail = 0
def sec(t): print("\n== " + t, flush=True)
def check(name, cond, detail=""):
    global ok, fail
    if cond: ok += 1
    else: fail += 1
    print(("  PASS " if cond else "  FAIL ") + name + ((" | " + str(detail)[:1500]) if (detail != "" and not cond) else ""), flush=True)
    return bool(cond)
H = lambda n: datetime.timedelta(hours=n)
def D(y, mo, d, h=0): return datetime.datetime(y, mo, d, h, tzinfo=UTC)
STEP = datetime.timedelta(minutes=15)
def model_flat(path):
    with open(path, "w", encoding="utf-8") as f:
        f.write("Date/Time,Electricity:Facility [Wh](Hourly)\n"); d = datetime.date(2001, 1, 1)
        while d.year == 2001:
            for h in range(24): f.write(" %02d/%02d  %02d:00:00,1000\n" % (d.month, d.day, h + 1))
            d += datetime.timedelta(days=1)
model_flat(WORK + "/data/modelli/piatto.csv")
sensors = []; models = []
def add(code):
    sensors.append({"codice": code, "nome": "Contatore " + code, "indirizzo": "vero/" + code.lower(), "valore": "v", "unita": "kWh", "tipo": "CUMULATIVE", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 900})
    models.append({"codice": "M-" + code, "nome": "Modello " + code, "file": "modelli/piatto.csv", "colonna": "Electricity:Facility", "ora_del_modello": "solare", "sensori": [code]})
def daterange(a, b):
    t = a
    while t <= b: yield t; t += STEP
# --- the archives: «complete from X to Y» then a known tail of the last month ---
DIC = D(2025, 11, 30, 23)       # local 01.12.2025 00:00
CASI = {}                        # code -> (readings instants, da)
CASI["GA"] = (list(daterange(D(2025, 1, 1), DIC)), D(2025, 1, 1))                                     # Jan-Nov complete, December empty
CASI["GB"] = (list(daterange(D(2025, 1, 1), DIC + H(1))), D(2025, 1, 1))                              # + the first hour of December measured
def distribuito():
    out = list(daterange(D(2025, 1, 1), DIC))
    for g in range(31):
        out += list(daterange(DIC + H(24 * g), DIC + H(24 * g + 7))) if g > 0 else list(daterange(DIC + STEP, DIC + H(7)))
    return sorted(set(out))
CASI["GC"] = (distribuito(), D(2025, 1, 1))                                                                   # December: only hours 0-6 of every local day
CASI["GD"] = (list(daterange(D(2025, 1, 1), DIC + H(480))), D(2025, 1, 1))                            # December: the first 20 days complete, the last 11 empty
LEAP = D(2024, 1, 31, 23)        # local 01.02.2024 00:00 (2024 is a leap year in the PAST: the program cuts a period at «now», so 2028 cannot be tried on the running program; the 2028 case is in ContractChecks G16-006)
CASI["GL"] = (list(daterange(D(2023, 2, 28, 23), LEAP)), D(2023, 2, 28, 23))                          # 11 months March 2023 - January 2024, February 2024 empty
MAR = D(2026, 2, 28, 23)         # local 01.03.2026 00:00
CASI["GM"] = (list(daterange(D(2025, 3, 31, 22), MAR)), D(2025, 3, 31, 22))                           # April 2025 - February 2026, March 2026 empty (743 hours)
OTT = D(2026, 9, 30, 22)         # local 01.10.2026 00:00
CASI["GO"] = (list(daterange(D(2025, 10, 31, 23), OTT)), D(2025, 10, 31, 23))                         # November 2025 - September 2026, October 2026 empty (745 hours)
STA = D(2025, 8, 31, 22); STB = D(2026, 3, 31, 22)           # local 01.09.2025 .. 01.04.2026 (seven months)
CASI["GS"] = (list(daterange(STA, STB)), STA)
CASI["GT"] = ([t for t in daterange(STA, STB) if not (D(2025, 12, 31, 23) < t < D(2026, 1, 31, 23))], STA)   # the same with January 2026 dead
for c in CASI: add(c)
json.dump({"ascolto": {"indirizzo": "localhost", "porta": HP, "chiave": ""}, "sensori": sensors, "modelli": models}, open(WORK + "/data/sensori.json", "w", encoding="utf-8"), ensure_ascii=False, indent=1)
P = Prog(DLL, WORK, HP)
def scrivi(db, code, instants, rate=250):
    rows = []; v = 1000000; prev = None
    for t in instants:
        if prev is not None: v += rate * int((t - prev).total_seconds() // 900)
        rows.append((code, "vero/" + code.lower(), "v", iso(t), v, "VALID", iso(t), "", "SENSORE")); prev = t
    c = sqlite3.connect(db, timeout=60)
    c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)", rows); c.commit(); c.close()
def raw(db, code):
    c = sqlite3.connect("file:%s?mode=ro" % db, uri=True, timeout=60); r = c.execute("SELECT osservata_utc,valore_milli FROM letture WHERE codice=? ORDER BY osservata_utc", (code,)).fetchall(); c.close()
    return [(datetime.datetime.strptime(x, "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC), int(v)) for x, v in r]
def get(path):
    s, h, b = P.http("GET", path)
    try: return s, json.loads(b)
    except Exception: return s, b.decode("utf-8", "replace")
def verdetto(code, da, a, ver="v2", regola=None, fmt=None):
    qs = dict(modello="M-" + code, da=iso(da), a=iso(a), metodo=ver)
    if regola: qs["qualificazione"] = regola
    if fmt: qs["formato"] = fmt
    return get("/api/verdetto?" + urllib.parse.urlencode(qs))
modello = lambda t: Decimal("1")
sec("Preparazione: un archivio con le serie dei casi")
P.start(); P.stop()
for c, (ist, _) in CASI.items(): scrivi(P.db, c, ist)
_c = sqlite3.connect(P.db); N = _c.execute("select count(*) from letture").fetchone()[0]; _c.close()
check("preparazione: archivio scritto (%d letture)" % N, N > 200000, N)
check("il programma parte sull'archivio", P.start() and waitfor(lambda: P.status() is not None, 60))
def qual_uguale(j, r):
    """The qualification of the program against the recomputation from the raw readings (rule included): the list of the differences."""
    qa, qr = j["qualificazione_copertura"], r["qualificazione"]; e = []
    for k_a, k_r in (("regola", "regola"), ("classe_complessiva", "classe_complessiva"), ("classe_finale", "classe_finale"), ("declassata", "declassata"), ("mesi_contati_insufficienti", "mesi_contati_insufficienti"),
                     ("mesi_senza_misure", "mesi_senza_misure"), ("mesi_non_contati_insufficienti", "mesi_non_contati_insufficienti"), ("mesi_marginali", "mesi_marginali")):
        if qa[k_a] != qr[k_r]: e.append((k_a, qa[k_a], qr[k_r]))
    ma = [(m["nome"], m["ore_teoriche"], m["ore_comparabili"], m["classe"], m["contato"]) for m in qa["mesi"]]; mr = [(m["nome"], m["teoriche"], m["comparabili"], m["classe"], m["contato"]) for m in qr["mesi"]]
    if ma != mr: e.append(("mesi", ma, mr))
    return e
def verdetto_uguale(j, r):
    e = []
    if r["esito"] != j["parola"] or r["base"] != j["base_del_giudizio"]: e.append(("esito/base", r["esito"], j["parola"], r["base"], j["base_del_giudizio"]))
    for ris in ("mensile", "giornaliero"):
        if r[ris]["contati"] != j[ris]["contati"]: e.append((ris, "contati"))
        if r[ris]["calcolabile"] and (float(r[ris]["nmbe_mostrata"]) != j[ris]["nmbe_pct"] or float(r[ris]["cv_mostrata"]) != j[ris]["cv_rmse_pct"]): e.append((ris, "numeri"))
    cp, pc = r["copertura"], j["copertura"]
    if (cp["ore_teoriche"], cp["ore_comparabili"], cp["sopra_soglia"]) != (pc["ore_teoriche"], pc["ore_comparabili"], pc["sopra_soglia"]): e.append(("copertura",))
    return e
TAB = []
def caso(gid, code, da, k_ore, nome, atteso1, atteso2, ver="v2"):
    """One period: «da» to the end of the archive of the month + k hours. The program (both rules) = the recomputation from the raw readings; the final class of both rules as expected; the verdict equal."""
    a = ({"GA": DIC, "GB": DIC, "GC": DIC, "GD": DIC, "GL": LEAP, "GM": MAR, "GO": OTT}[code]) + H(k_ore)
    res = {}
    for reg in ("v1", "v2"):
        s, j = verdetto(code, da, a, ver, reg)
        r = GRZ.ricalcola_da_letture(raw(P.db, code), modello, da, a, ver, regola=reg)
        e = (qual_uguale(j, r) + verdetto_uguale(j, r)) if s == 200 and isinstance(j, dict) else [("stato", s)]
        res[reg] = (j, r, e)
    j1, r1, e1 = res["v1"]; j2, r2, e2 = res["v2"]
    q1, q2 = (j1["qualificazione_copertura"] if e1 != [("stato", 0)] and isinstance(j1, dict) else {}), (j2["qualificazione_copertura"] if isinstance(j2, dict) else {})
    check("%s %s: classe complessiva %s; classe finale v1 «%s», v2 «%s»; programma = ricalcolo dalle letture grezze (regola v1 e v2), verdetto identico con le due regole" % (gid, nome, q2.get("classe_complessiva"), atteso1, atteso2),
          not e1 and not e2 and q1.get("classe_finale") == atteso1 and q2.get("classe_finale") == atteso2 and j1["parola"] == j2["parola"] and j1["frase"] == j2["frase"] and j1["base_del_giudizio"] == j2["base_del_giudizio"],
          (e1, e2, q1.get("classe_finale"), q2.get("classe_finale")))
    TAB.append((gid, nome, q2.get("classe_complessiva"), q1.get("classe_finale"), q2.get("classe_finale"), q2.get("mesi_non_contati_insufficienti"), q2.get("mesi_marginali")))
    return j1, j2

sec("G16-002 il gradino a 24 ore: undici mesi completi (gennaio-novembre 2025) e k ore vuote di dicembre")
for k in (23, 24, 25, 48):
    caso("G16-002", "GA", D(2025, 1, 1), k, "dicembre con %d ore vuote (scheggia al bordo)" % k, "ALTA" if k < 24 else "PARZIALE", "ALTA")
j1, j2 = caso("G16-002", "GA", D(2025, 1, 1), 48, "dicembre con 48 ore vuote: v2 lo nomina e non lo giudica", "PARZIALE", "ALTA")
check("G16-002 v2 nomina il mese ai margini nel campo e nella frase e non declassa; v1 lo dichiarava «senza misure» e declassava", j2["qualificazione_copertura"]["mesi_marginali"] == ["2025-12"] and "Ai margini del periodo" in j2["qualificazione_copertura"]["frase"]
      and j1["qualificazione_copertura"]["mesi_senza_misure"] == ["2025-12"] and j1["qualificazione_copertura"]["regola"] == "qualificazione v1" and j2["qualificazione_copertura"]["regola"] == "qualificazione v2", (j2["qualificazione_copertura"]["frase"],))
sec("G16-003 la soglia e' la meta' delle ore del mese (dicembre 744 ore: 371 no, 372 si)")
caso("G16-003", "GA", D(2025, 1, 1), 371, "dicembre con 371 ore vuote (meno della meta')", "PARZIALE", "ALTA")
caso("G16-003", "GA", D(2025, 1, 1), 372, "dicembre con 372 ore vuote (la meta')", "PARZIALE", "PARZIALE")
caso("G16-003", "GA", D(2025, 1, 1), 744, "dicembre intero vuoto (744 ore)", "PARZIALE", "PARZIALE")
sec("G16-004 il gradino fra 0 e 1 ora misurata")
caso("G16-004", "GB", D(2025, 1, 1), 372, "dicembre con 372 ore e UNA sola misurata", "ALTA", "PARZIALE")
sec("G16-005 buchi distribuiti e concentrati (dicembre intero)")
caso("G16-005", "GC", D(2025, 1, 1), 744, "dicembre con 7 ore al giorno misurate (distribuito)", "BUONA", "PARZIALE")
caso("G16-005", "GD", D(2025, 1, 1), 744, "dicembre con i primi 20 giorni pieni e gli ultimi 11 vuoti (concentrato)", "ALTA", "ALTA")
sec("G16-006 anno bisestile (febbraio 2024: 696 ore, meta' 348; il 2028 e' nel futuro del programma: vedi ContractChecks G16-006)")
caso("G16-006", "GL", D(2023, 2, 28, 23), 347, "febbraio 2024 (bisestile) con 347 ore vuote", "PARZIALE", "ALTA")
caso("G16-006", "GL", D(2023, 2, 28, 23), 348, "febbraio 2024 (bisestile) con 348 ore vuote (la meta')", "PARZIALE", "PARZIALE")
sec("G16-007 giorni di 23 e di 25 ore (marzo 2026: 743 ore, ottobre 2026: 745)")
caso("G16-007", "GM", D(2025, 3, 31, 22), 371, "marzo 2026 con 371 ore vuote (743 ore: meno della meta')", "PARZIALE", "ALTA")
caso("G16-007", "GM", D(2025, 3, 31, 22), 372, "marzo 2026 con 372 ore vuote (la meta' di 743)", "PARZIALE", "PARZIALE")
caso("G16-007", "GO", D(2025, 10, 31, 23), 372, "ottobre 2026 con 372 ore vuote (745 ore: meno della meta')", "PARZIALE", "ALTA")
caso("G16-007", "GO", D(2025, 10, 31, 23), 373, "ottobre 2026 con 373 ore vuote (la meta' di 745)", "PARZIALE", "PARZIALE")
sec("G16-008 intervallo stagionale (settembre-marzo)")
for code, nome, a1, a2 in (("GS", "settembre 2025 - marzo 2026, tutti i mesi misurati", "ALTA", "ALTA"), ("GT", "lo stesso con gennaio 2026 morto", "PARZIALE", "PARZIALE")):
    res = {}
    for reg in ("v1", "v2"):
        s, j = verdetto(code, STA, STB, "v2", reg); r = GRZ.ricalcola_da_letture(raw(P.db, code), modello, STA, STB, "v2", regola=reg); res[reg] = (j, qual_uguale(j, r) + verdetto_uguale(j, r))
    check("G16-008 %s: finale v1 «%s», v2 «%s»; programma = ricalcolo grezzo" % (nome, a1, a2), not res["v1"][1] and not res["v2"][1] and res["v1"][0]["qualificazione_copertura"]["classe_finale"] == a1 and res["v2"][0]["qualificazione_copertura"]["classe_finale"] == a2, (res["v1"][1], res["v2"][1]))
    TAB.append(("G16-008", nome, res["v2"][0]["qualificazione_copertura"]["classe_complessiva"], a1, a2, res["v2"][0]["qualificazione_copertura"]["mesi_non_contati_insufficienti"], res["v2"][0]["qualificazione_copertura"]["mesi_marginali"]))

sec("MAT-016/MAT-018/G16-010 il verdetto e' lo stesso con le due regole; il valore predefinito e' v2; riproducibilita'; parametro non valido; CSV")
a = DIC + H(372)
s, jd = verdetto("GA", D(2025, 1, 1), a); s1, jv1 = verdetto("GA", D(2025, 1, 1), a, "v2", "v1"); s2, jv2 = verdetto("GA", D(2025, 1, 1), a, "v2", "v2"); s3, jd2 = verdetto("GA", D(2025, 1, 1), a)
check("G16-010 senza il parametro la regola e' «qualificazione v2» (il valore predefinito); due richieste uguali dànno lo stesso JSON", jd["qualificazione_copertura"]["regola"] == "qualificazione v2" and jd == jv2 and jd == jd2, (jd["qualificazione_copertura"]["regola"],))
strip = lambda d: {k: v for k, v in d.items() if k != "qualificazione_copertura"}
check("G16-010 il JSON del verdetto con v1 e con v2 e' uguale in tutto salvo la qualificazione (numeri, parola, frase, copertura, convenzioni, mesi, giorni)", strip(jv1) == strip(jv2) and jv1["qualificazione_copertura"] != jv2["qualificazione_copertura"], [k for k in jv1 if jv1[k] != jv2[k]])
s4, bad = get("/api/verdetto?" + urllib.parse.urlencode(dict(modello="M-GA", da=iso(D(2025, 1, 1)), a=iso(a), qualificazione="v3")))
check("G16-010 «qualificazione=v3»: 400 con una frase che dice «v1» o «v2»", s4 == 400 and "«qualificazione»" in json.dumps(bad, ensure_ascii=False), (s4, bad))
def csv_(reg):
    s, b = verdetto("GA", D(2025, 1, 1), a, "v2", reg, "csv"); return b
c1, c2 = csv_("v1"), csv_("v2")
righe = lambda t: [l for l in t.split("\n") if not l.lstrip('"').startswith("#")]
check("G16-010 CSV: le righe dei dati sono uguali con le due regole; la riga «# Qualificazione copertura» e' quella di sempre; la riga «# Regola di qualificazione: qualificazione v2» c'e' solo con v2 (con v1 il CSV e' quello della 0.4.43.2)",
      righe(c1) == righe(c2) and "# Regola di qualificazione: qualificazione v2" in c2 and "Regola di qualificazione" not in c1 and "(classi di copertura v1): " in c1 and "(classi di copertura v1): " in c2, (len(righe(c1)), len(righe(c2))))
sec("G16-011 i quattro concetti restano separati nel JSON")
q = jv2["qualificazione_copertura"]
check("G16-011 qualita' della copertura (classi), affidabilita' statistica (mesi contati, contati_insufficienti), coerenza energetica (parola del verdetto) e disponibilita' dei dati (mesi senza misure, non contati, marginali) sono campi distinti",
      all(k in q for k in ("classe_complessiva", "classe_finale", "mesi_contati_insufficienti", "mesi_non_contati_insufficienti", "mesi_senza_misure", "mesi_marginali", "regola")) and "parola" in jv2 and "mensile" in jv2 and jv2["mensile"]["contati"] >= 0
      and q["mesi_senza_misure"] == ["2025-12"] and jv2["parola"] in ("coerente", "da rivedere", "non calcolabile"))
sec("MAT-020 e MAT-019 con la regola v2 (predefinita) sul programma vero: nessun numero del verdetto cambia, le classi di giorni e mesi sono quelle di prima")
check("MAT-019 le ore teoriche dei mesi con il cambio dell'ora sono quelle del calendario svizzero (marzo 2026: 743 ore, ottobre 2026: 745): i mesi del periodo di GM e GO",
      any(m["nome"] == "2026-03" for m in get("/api/verdetto?" + urllib.parse.urlencode(dict(modello="M-GM", da=iso(D(2025, 3, 31, 22)), a=iso(MAR + H(743)))))[1]["qualificazione_copertura"]["mesi"]) and
      next(m for m in get("/api/verdetto?" + urllib.parse.urlencode(dict(modello="M-GO", da=iso(D(2025, 10, 31, 23)), a=iso(OTT + H(745)))))[1]["qualificazione_copertura"]["mesi"] if m["nome"] == "2026-10")["ore_teoriche"] == 745)
log = ""
P.stop()
for x in os.listdir(WORK):
    if x.startswith("prog_"): log += open(WORK + "/" + x, errors="replace").read()
check("MAT-015 il registro del programma non ha eccezioni non gestite", "Unhandled" not in log and "Exception" not in log, log[-300:])
print("\nTABELLA|id|caso|classe complessiva|finale v1|finale v2|mesi non contati insufficienti (v2)|mesi marginali (v2)")
for r in TAB: print("TABELLA|" + "|".join(str(x) for x in r))
print("\nTOTALE: %d superati, %d falliti" % (ok, fail)); sys.exit(1 if fail else 0)
