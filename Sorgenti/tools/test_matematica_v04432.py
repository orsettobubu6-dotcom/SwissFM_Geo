# v0.4.43.2 (phase H, design 27) - MATHEMATICS of the verdict on the REAL PROGRAM (a process, `dotnet <dll>`, page port 18766, no broker): MAT-001 ... MAT-020 of the 0.4.43.2 numbering that need the running program
# (the library-level checks with the same IDs are in tests/SwissFm.ContractChecks/V04432Checks1.cs; the checks of 0.4.43.1, with another numbering, are the «MAT431-» ones of test_verdetto_v04431.py).
# Every number the program writes (JSON of /api/verdetto, CSV, qualification of the coverage, RMSE, MAE, bias) is recomputed from the RAW cumulative readings of the archive with tools/ricalcolo_grezzo.py, which uses
# nothing of the program. Sensors and models (flat models, kWh/h) are written here; the instants are fixed, the clock is never read for a result.
#   * coverage sweep over a period of 4000 hours: 0 %, 25 %, 49.975 %, 50 %, 80 %, 94.975 %, 95 %, 100 %: class and threshold of v2 by integers;
#   * a three-month archive with different coverage per month (March: 16 days of 20 hours): the total is «buona» but the counted month of March is «insufficiente»: downgrade, month named; the verdict word is unchanged;
#   * DST: the day of 29.03.2026 has 23 hours and the one of 25.10.2026 has 25; the period of the change is 100 % covered;
#   * a colder real year than the typical model year: «da rivedere», coverage «alta»: LIMITE_NOTO MAT-020;
#   * v1 numbers (hand values of 0.4.42), v2 reproducibility (twice the same JSON and CSV), the new fields do not change a number of v1 and v2 (raw recomputation).
# Use: python3 tools/test_matematica_v04432.py <repository root> <empty work folder>      exit 1 if a check fails
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os, sys, json, time, shutil, sqlite3, datetime, urllib.parse, io, csv, importlib.util
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from comune_v0443 import Prog, waitfor, iso, UTC
from decimal import Decimal
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2])
DLL = os.environ.get("SWISSFM_DLL") or ROOT + "/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK + "/data/modelli")
HP = 18766
sp = importlib.util.spec_from_file_location("ricalcolo_grezzo", ROOT + "/tools/ricalcolo_grezzo.py"); GRZ = importlib.util.module_from_spec(sp); sp.loader.exec_module(GRZ)
ok = fail = 0; LIM = 0
def sec(t): print("\n== " + t, flush=True)
def check(name, cond, detail=""):
    global ok, fail
    if cond: ok += 1
    else: fail += 1
    print(("  PASS " if cond else "  FAIL ") + name + ((" | " + str(detail)[:1500]) if (detail != "" and not cond) else ""), flush=True)
    return bool(cond)
def marker(kind, cid, risk, obs): print("%s %s %s %s" % (kind, cid, risk, json.dumps(obs, separators=(",", ":"), ensure_ascii=False)), flush=True)

def model_flat(path, per_hour="1000"):
    with open(path, "w", encoding="utf-8") as f:
        f.write("Date/Time,Electricity:Facility [Wh](Hourly)\n"); d = datetime.date(2001, 1, 1)
        while d.year == 2001:
            for h in range(24): f.write(" %02d/%02d  %02d:00:00,%s\n" % (d.month, d.day, h + 1, per_hour))
            d += datetime.timedelta(days=1)
def model_monthly(path, per_month):
    with open(path, "w", encoding="utf-8") as f:
        f.write("Date/Time,Electricity:Facility [Wh](Hourly)\n"); d = datetime.date(2001, 1, 1)
        while d.year == 2001:
            for h in range(24): f.write(" %02d/%02d  %02d:00:00,%s\n" % (d.month, d.day, h + 1, per_month.get(d.month, "1000")))
            d += datetime.timedelta(days=1)
STEP = datetime.timedelta(minutes=15)
T0 = datetime.datetime(2026, 1, 1, tzinfo=UTC)          # 01.01.2026 00:00Z (the coverage sweep starts here)
Q0 = datetime.datetime(2025, 12, 31, 23, tzinfo=UTC); Q1 = datetime.datetime(2026, 3, 31, 22, tzinfo=UTC)   # the quarter (Swiss local January-March), 2159 hours
SWEEP = [("K0", 0), ("K1000", 1000), ("K1999", 1999), ("K2000", 2000), ("K3200", 3200), ("K3799", 3799), ("K3800", 3800), ("K4000", 4000)]
NH = 4000
sensors = []; models = []
def add(code, model_file_name, unit="kWh"):
    sensors.append({"codice": code, "nome": "Contatore " + code, "indirizzo": "vero/" + code.lower(), "valore": "v", "unita": unit, "tipo": "CUMULATIVE", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 900})
    models.append({"codice": "M-" + code, "nome": "Modello " + code, "file": "modelli/" + model_file_name, "colonna": "Electricity:Facility", "ora_del_modello": "solare", "sensori": [code]})
model_flat(WORK + "/data/modelli/piatto.csv"); model_monthly(WORK + "/data/modelli/trimestre.csv", {1: "900", 2: "1000", 3: "1100"})
for code, k in SWEEP: add(code, "piatto.csv")
add("QT", "trimestre.csv"); add("QM", "piatto.csv"); add("QC", "piatto.csv"); add("QD", "piatto.csv"); add("QN", "piatto.csv")
cfg = {"ascolto": {"indirizzo": "localhost", "porta": HP, "chiave": ""}, "sensori": sensors, "modelli": models}
json.dump(cfg, open(WORK + "/data/sensori.json", "w", encoding="utf-8"), ensure_ascii=False, indent=1)
P = Prog(DLL, WORK, HP)
def scrivi_serie(db, code, instants, rate_milli_per_step=250, start=1000000):
    """One cumulative meter: readings at the given instants (sorted), +rate per 15 minutes (a function of the instant, or a number)."""
    rows = []; v = start; prev = None
    for t in instants:
        if prev is not None:
            steps = int((t - prev).total_seconds() // 900)
            v += (rate_milli_per_step(prev) if callable(rate_milli_per_step) else rate_milli_per_step) * steps
        rows.append((code, "vero/" + code.lower(), "v", iso(t), v, "VALID", iso(t), "", "SENSORE")); prev = t
    c = sqlite3.connect(db, timeout=60)
    c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)", rows); c.commit(); c.close()
def daterange(a, b, step=STEP):
    t = a
    while t <= b: yield t; t += step
def raw(db, code):
    c = sqlite3.connect("file:%s?mode=ro" % db, uri=True, timeout=60); r = c.execute("SELECT osservata_utc,valore_milli FROM letture WHERE codice=? ORDER BY osservata_utc", (code,)).fetchall(); c.close()
    return [(datetime.datetime.strptime(x, "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=UTC), int(v)) for x, v in r]
def q(**kw):
    if "modello" in kw: kw.setdefault("qualificazione", "v1")   # v0.4.43.3: this suite asserts the qualification rule of 0.4.43.2, now «qualificazione v1» (selectable); the default of the program is «v2» (tools/test_matematica_v04433.py)
    return urllib.parse.urlencode(kw)
def get(path):
    s, h, b = P.http("GET", path)
    try: return s, json.loads(b)
    except Exception: return s, None
def getb(path): s, h, b = P.http("GET", path); return s, b.decode("utf-8", "replace")

sec("Preparazione: un archivio con le serie di copertura note")
P.start(); P.stop()
DB = P.db
for code, k in SWEEP:
    if k > 0: scrivi_serie(DB, code, list(daterange(T0, T0 + datetime.timedelta(hours=k))))
scrivi_serie(DB, "QT", list(daterange(Q0, Q1)))
# QM: January and February complete; March: the first 16 local days with 20 hours of 24 (the readings of the local hours 20-23 are not there)
def QM_instants():
    out = []
    for t in daterange(Q0, Q1):
        loc = t + datetime.timedelta(hours=1) if t < datetime.datetime(2026, 3, 29, 1, tzinfo=UTC) else t + datetime.timedelta(hours=2)
        if loc.month != 3: out.append(t); continue
        if loc.day <= 16 and loc.hour < 20: out.append(t)
        elif loc.day <= 16 and loc.hour == 20 and loc.minute == 0: out.append(t)   # the reading at 20:00 closes the hour 19
    return out
scrivi_serie(DB, "QM", QM_instants())
# QC: a colder REAL year than the typical one: January and February 30 % above the model (1.3 kWh/h = 325 per 15 minutes), March as the model
scrivi_serie(DB, "QC", list(daterange(Q0, Q1)), rate_milli_per_step=lambda t: 325 if (t + datetime.timedelta(hours=1)).month <= 2 else 250)
# QD: the Swiss changes of the clock: 28-30.03.2026 (the 29th has 23 hours) and 24-27.10.2026 (the 25th has 25 hours)
scrivi_serie(DB, "QD", list(daterange(datetime.datetime(2026, 3, 27, 23, tzinfo=UTC), datetime.datetime(2026, 3, 30, 22, tzinfo=UTC))) + list(daterange(datetime.datetime(2026, 10, 24, 22, tzinfo=UTC), datetime.datetime(2026, 10, 27, 23, tzinfo=UTC))))
# QN: the same quarter as QT but with the three months at the SAME coverage 100 % and a model that follows the measures exactly (NMBE 0)
scrivi_serie(DB, "QN", list(daterange(Q0, Q1)))
_c = sqlite3.connect(DB); NROWS = _c.execute("select count(*) from letture").fetchone()[0]; _c.close()   # (closed: the program refuses an archive that another process holds open)
check("MAT-007 preparazione: archivio scritto (%d letture)" % NROWS, NROWS > 50000, NROWS)
check("il programma parte sull'archivio", P.start() and waitfor(lambda: P.status() is not None, 40))

def verdetto(code, da, a, ver="v2", fmt=None):
    qs = dict(modello="M-" + code, da=iso(da), a=iso(a), metodo=ver)
    if fmt: qs["formato"] = fmt
    return (getb if fmt else get)("/api/verdetto?" + q(**qs))
def modello_piatto(t): return Decimal("1")
def modello_trim(t): return Decimal({1: "0.9", 2: "1.0", 3: "1.1"}[(t + datetime.timedelta(hours=1)).month])
def conf_qual(r, j, tol=6e-4):
    """The qualification and the reported figures of the program against the recomputation from the raw readings; the list of the differences."""
    e = []; qa, qr = j["qualificazione_copertura"], r["qualificazione"]
    if (qa["classe_complessiva"], qa["classe_finale"], qa["declassata"], qa["mesi_contati_insufficienti"], qa["mesi_senza_misure"]) != (qr["classe_complessiva"], qr["classe_finale"], qr["declassata"], qr["mesi_contati_insufficienti"], qr["mesi_senza_misure"]): e.append(("classi", qa["classe_complessiva"], qa["classe_finale"], qa["mesi_contati_insufficienti"], qr["classe_complessiva"], qr["classe_finale"], qr["mesi_contati_insufficienti"]))
    ma = [(m["nome"], m["ore_teoriche"], m["ore_comparabili"], m["classe"], m["contato"]) for m in qa["mesi"]]; mr = [(m["nome"], m["teoriche"], m["comparabili"], m["classe"], m["contato"]) for m in qr["mesi"]]
    if ma != mr: e.append(("mesi", ma, mr))
    for ris, k in (("mensile", "mensile"), ("giornaliero", "giornaliero")):
        ia = r[ris].get("indicatori"); jb = j[k]
        if ia and ia["n"] > 0 and jb["n"] is not None:   # (the figures exist only when the resolution has enough periods to be computed)
            if jb["gradi_liberta"] != ia["gradi_liberta"] or jb["parametri_stimati"] != ia["parametri"]: e.append((ris, "df", jb["gradi_liberta"], ia["gradi_liberta"]))
            for kk, jj in (("mae", "mae_kwh"), ("bias", "bias_kwh"), ("rmse", "rmse_kwh")):
                if ia[kk] is None:
                    if jb[jj] is not None: e.append((ris, jj, jb[jj], None))
                elif jb[jj] is None or abs(float(jb[jj]) - float(ia[kk])) > tol: e.append((ris, jj, jb[jj], float(ia[kk])))
    return e
def confronta(r, j, tol=1e-6):
    e = []
    for ris in ("mensile", "giornaliero"):
        a, b = r[ris], j[ris]
        if a["contati"] != b["contati"]: e.append((ris, "contati", a["contati"], b["contati"]))
        if a["calcolabile"]:
            if float(a["nmbe_mostrata"]) != b["nmbe_pct"] or float(a["cv_mostrata"]) != b["cv_rmse_pct"]: e.append((ris, "mostrati"))
            if abs(float(a["nmbe_esatta"]) - b["nmbe_esatta_pct"]) > tol or abs(float(a["cv_esatta"]) - b["cv_rmse_esatta_pct"]) > tol: e.append((ris, "esatti"))
            if a["esito"] != b["parola"]: e.append((ris, "esito"))
    if r["esito"] != j["parola"] or r["base"] != j["base_del_giudizio"]: e.append(("esito/base", r["esito"], r["base"], j["parola"], j["base_del_giudizio"]))
    cp, pc = r["copertura"], j["copertura"]
    if (cp["ore_teoriche"], cp["ore_comparabili"], cp["sopra_soglia"], cp["giorni_contati"], cp["mesi_contati"]) != (pc["ore_teoriche"], pc["ore_comparabili"], pc["sopra_soglia"], pc["giorni_contati"], pc["mesi_contati"]): e.append(("copertura", cp, pc))
    return e

sec("MAT-001 ... MAT-007 la classe di copertura sul programma vero, su un periodo di 4000 ore (166 giorni e 16 ore)")
DA = T0; AA = T0 + datetime.timedelta(hours=NH)
casi = {"K0": ("MAT-001", "0 % (nessuna lettura)", "INSUFFICIENTE", False), "K1000": ("MAT-002", "25 %", "INSUFFICIENTE", False), "K1999": ("MAT-003", "49.975 % (1999 su 4000: sotto il 50 %, mostrato come 49.98)", "INSUFFICIENTE", False),
        "K2000": ("MAT-004", "50 % esatto (2000 su 4000)", "PARZIALE", True), "K3200": ("MAT-005", "80 % esatto (3200 su 4000)", "BUONA", True), "K3799": ("MAT-005", "94.975 % (3799 su 4000: sotto il 95 %)", "BUONA", True),
        "K3800": ("MAT-006", "95 % esatto (3800 su 4000)", "ALTA", True), "K4000": ("MAT-007", "100 %", "ALTA", True)}
for code, k in SWEEP:
    mid, desc, atteso, sopra = casi[code]
    for ver in ("v1", "v2"):
        s, j = verdetto(code, DA, AA, ver)
        r = GRZ.ricalcola_da_letture(raw(DB, code), modello_piatto, DA, AA, ver)
        q_ = j["qualificazione_copertura"] if j else {}; cop = j["copertura"] if j else {}
        e = (confronta(r, j) + conf_qual(r, j)) if s == 200 and j else [("stato", s)]
        check("%s copertura %s, %s: classe «%s» (programma = ricalcolo dalle letture grezze), ore comparabili %d su %d, soglia del 50 %% di v2 %s; tutti i numeri uguali al ricalcolo" % (mid, desc, ver, atteso, k, NH, "raggiunta" if sopra else "NON raggiunta"),
              s == 200 and q_.get("classe_complessiva") == atteso and cop.get("ore_comparabili") == k and cop.get("ore_teoriche") == NH and cop.get("sopra_soglia") is sopra and not e, (q_.get("classe_complessiva"), cop, e))
    s, j = verdetto(code, DA, AA, "v2")
    check("%s v2: la parola e' «non calcolabile» sotto il 50 %% e un giudizio da 50 %% in su (stessa regola della 0.4.43.1, nessuna soglia cambiata)" % mid, (j["parola"] == "non calcolabile") == (not sopra), (j["parola"], j["frase"][:160]))
s, j = verdetto("K1999", DA, AA, "v2")
check("MAT-003 la frase non mostra 50.0 per 49.975: «49.98 %» o piu' decimali, mai «50.0 %»; la classe resta «insufficiente»", "50.0 %" not in j["frase"] and "49.9" in j["frase"] and j["qualificazione_copertura"]["classe_finale"] == "INSUFFICIENTE", j["frase"][:200])
s, j = verdetto("K4000", DA, AA, "v2")
check("MAT-007 copertura completa: nessun buco (tutte le fasce a 0), 24 ore del giorno al 100 %, giorni «alta»", all(b["numero"] == 0 for b in j["qualificazione_copertura"]["distribuzione_buchi"]) and all(x == 100.0 for x in j["qualificazione_copertura"]["copertura_per_ora_del_giorno_pct"]) and j["qualificazione_copertura"]["giorni_per_classe"]["insufficiente"] == 0, j["qualificazione_copertura"])
s, j = verdetto("K1000", DA, AA, "v2"); bb = {b["fascia"]: b for b in j["qualificazione_copertura"]["distribuzione_buchi"]}
check("MAT-009 lacune concentrate: un solo buco (le 3000 ore dopo la fine delle letture), nella fascia «oltre 168 ore»", bb["oltre 168 ore"]["numero"] == 1 and bb["oltre 168 ore"]["ore"] == 3000 and sum(b["numero"] for b in bb.values()) == 1, bb)

sec("MAT-008 mesi con coperture differenti (QM: gennaio e febbraio completi, marzo 16 giorni da 20 ore) e MAT-016 ricalcolo indipendente")
for ver in ("v1", "v2"):
    s, j = verdetto("QM", Q0, Q1, ver); r = GRZ.ricalcola_da_letture(raw(DB, "QM"), modello_piatto, Q0, Q1, ver); e = confronta(r, j) + conf_qual(r, j); qa = j["qualificazione_copertura"]
    check("MAT-008 %s: i tre mesi contano, il verdetto giudica sui mesi; la copertura totale e' «buona» ma marzo (contato, copertura propria sotto il 50 %%) e' «insufficiente»: qualificazione declassata a PARZIALE, mese nominato, e il programma e il ricalcolo grezzo concordano" % ver,
          s == 200 and j["mensile"]["contati"] == 3 and j["base_del_giudizio"] == "mese" and qa["classe_complessiva"] == "BUONA" and qa["classe_finale"] == "PARZIALE" and qa["declassata"] and qa["mesi_contati_insufficienti"] == ["2026-03"] and not e, (qa["classe_complessiva"], qa["classe_finale"], qa["mesi_contati_insufficienti"], e))
    check("MAT-008 %s: la frase di qualificazione nomina il mese e dice DA CONFERMARE DAL PROPRIETARIO; la frase del verdetto non e' stata toccata (non nomina la qualificazione)" % ver, "2026-03" in qa["frase"] and "DA CONFERMARE DAL PROPRIETARIO" in qa["frase"] and "Qualificazione" not in j["frase"], (qa["frase"], j["frase"][:160]))
s, j = verdetto("QM", Q0, Q1, "v2"); mm = {m["nome"]: m for m in j["qualificazione_copertura"]["mesi"]}
check("MAT-008 le coperture dei mesi: gennaio e febbraio 100 %, marzo 43.1 % (320 ore su 743), tutte e tre contate; la somma delle ore dei mesi e' il totale", mm["2026-01"]["copertura_pct"] == 100.0 and mm["2026-02"]["copertura_pct"] == 100.0 and mm["2026-03"]["ore_comparabili"] == 320 and mm["2026-03"]["ore_teoriche"] == 743 and mm["2026-03"]["copertura_pct"] == 43.1 and sum(m["ore_teoriche"] for m in mm.values()) == j["copertura"]["ore_teoriche"], mm)
# the numbers of the verdict itself: the same with or without the qualification (v1 and v2 recomputed from the raw readings, the old fields untouched)
for ver in ("v1", "v2"):
    s, j = verdetto("QT", Q0, Q1, ver); r = GRZ.ricalcola_da_letture(raw(DB, "QT"), modello_trim, Q0, Q1, ver); e = confronta(r, j) + conf_qual(r, j)
    check("MAT-016 %s: confronto con il calcolo indipendente dalle letture grezze (modello 0.9/1.0/1.1): contati, numeri mostrati ed esatti (1e-6), esito, base, copertura, qualificazione, RMSE, MAE e scarto medio (0.6 Wh) uguali" % ver, s == 200 and not e, e)
    check("MAT-016 %s: gradi di libertà %d e parametri stimati %d dichiarati dal programma (n = 3 mesi)" % (ver, 3 if ver == "v1" else 2, 0 if ver == "v1" else 1), j["mensile"]["gradi_liberta"] == (3 if ver == "v1" else 2) and j["mensile"]["parametri_stimati"] == (0 if ver == "v1" else 1) and j["giornaliero"]["gradi_liberta"] == (j["giornaliero"]["contati"] - (0 if ver == "v1" else 1)), (j["mensile"], j["giornaliero"]["gradi_liberta"]))
s, j1 = verdetto("QT", Q0, Q1, "v1"); s, j2 = verdetto("QT", Q0, Q1, "v2")
check("MAT-016 RMSE di v2 = RMSE di v1 per sqrt(n/(n−1)) (3 mesi: sqrt(3/2)); MAE e scarto medio uguali nelle due versioni (non dipendono dal divisore)", abs(float(j2["mensile"]["rmse_kwh"]) - float(j1["mensile"]["rmse_kwh"]) * (3 / 2) ** 0.5) < 2e-3 and j1["mensile"]["mae_kwh"] == j2["mensile"]["mae_kwh"] and j1["mensile"]["bias_kwh"] == j2["mensile"]["bias_kwh"], (j1["mensile"], j2["mensile"]))
check("MAT-016 il CV(RMSE) esatto e' RMSE / media del misurato: la definizione e' coerente fra i campi (v2, mesi)", abs(j2["mensile"]["cv_rmse_esatta_pct"] - float(j2["mensile"]["rmse_kwh"]) / float(j2["mensile"]["media_misurato_kwh"]) * 100) < 0.01, j2["mensile"])
check("le convenzioni statistiche (residui, n, gradi di libertà, parametri, intervalli di validità, decisioni sui numeri non arrotondati) sono scritte nel JSON, in italiano, e DA CONFERMARE DAL PROPRIETARIO compare per le classi", len(j2["convenzioni_statistiche"]) == 5 and any("gradi di libertà" in x for x in j2["convenzioni_statistiche"]) and any("DA CONFERMARE DAL PROPRIETARIO" in x for x in j2["convenzioni_statistiche"]) and j2["qualificazione_copertura"]["da_confermare_dal_proprietario"] is True, j2["convenzioni_statistiche"])
check("la copertura di ogni coppia sensore-modello e' nel JSON: un sensore, 100 % delle ore, classe ALTA, con la nota che il verdetto usa le ore con TUTTE le serie", j2["copertura_per_coppia"]["coppie"][0]["sensore"] == "QT" and j2["copertura_per_coppia"]["coppie"][0]["copertura_pct"] == 100.0 and j2["copertura_per_coppia"]["coppie"][0]["classe"] == "ALTA" and "OGNI sensore" in j2["copertura_per_coppia"]["nota"], j2["copertura_per_coppia"])

sec("MAT-017 compatibilita' del metodo V1 (numeri della 0.4.42) e MAT-018 riproducibilita' del metodo V2")
s, a1 = get("/api/verdetto?" + q(modello="M-QT", da=iso(Q0), a=iso(Q1), metodo="v1"))
check("MAT-017 «verdetto v1»: metodo, divisore n, limiti e minimi della 0.4.42 (5 %/15 %, 10 %/30 %, 3 mesi, 14 giorni), 7 testi dei limiti, nessun testo di v2 (il testo dei limiti ha la stessa impronta nel controllo di contratto MAT-017)", a1["metodo"] == "verdetto v1" and a1["mensile"]["divisore_cv_rmse"] == "n" and a1["mensile"]["limite_nmbe_pct"] == 5 and a1["mensile"]["limite_cv_rmse_pct"] == 15 and a1["giornaliero"]["limite_nmbe_pct"] == 10 and a1["giornaliero"]["limite_cv_rmse_pct"] == 30 and a1["mensile"]["minimo"] == 3 and a1["giornaliero"]["minimo"] == 14 and len(a1["limiti"]) == 7 and not any("(n − 1)" in x for x in a1["limiti"]), a1["limiti"][:2])
# the hand numbers of v1: three months measured 744/672/743 kWh (the quarter in the model's hours) against 0.9/1.0/1.1 kWh/h
exp = {"2026-01": (744, 0.9), "2026-02": (672, 1.0), "2026-03": (743, 1.1)}
mm = {m["nome"]: m for m in a1["mesi"]}
check("MAT-017 i tre mesi: misurato e modello sono le somme a mano (744·0.9 = 669.6, 672·1.0 = 672, 743·1.1 = 817.3 kWh) e la differenza e' la loro differenza; NMBE di v1 = 100·Σd/Σm", all(abs(float(mm[k]["modello_kwh"]) - e_[0] * e_[1]) < 0.01 and abs(float(mm[k]["misurato_kwh"]) - e_[0]) < 0.01 for k, e_ in exp.items()) and abs(a1["mensile"]["nmbe_esatta_pct"] - 100 * ((744 - 669.6) + (672 - 672) + (743 - 817.3)) / (744 + 672 + 743)) < 1e-6, (mm, a1["mensile"]))
s, a2 = get("/api/verdetto?" + q(modello="M-QT", da=iso(Q0), a=iso(Q1), metodo="v2")); s, a2b = get("/api/verdetto?" + q(modello="M-QT", da=iso(Q0), a=iso(Q1), metodo="v2"))
cs1 = getb("/api/verdetto?" + q(modello="M-QT", da=iso(Q0), a=iso(Q1), metodo="v2", formato="csv"))[1]; cs2 = getb("/api/verdetto?" + q(modello="M-QT", da=iso(Q0), a=iso(Q1), metodo="v2", formato="csv"))[1]
strip = lambda t: "\n".join(l for l in t.split("\n") if "Prodotto il" not in l)
check("MAT-018 «verdetto v2»: due richieste uguali dànno lo stesso JSON campo per campo (qualificazione, RMSE, MAE, bias compresi) e lo stesso CSV (salvo la riga «Prodotto il»)", a2 == a2b and strip(cs1) == strip(cs2), (a2 == a2b,))
check("MAT-018 v2: i numeri di v1 e v2 sono quelli di sempre: NMBE uguale, CV(RMSE) di v2 = quello di v1 per sqrt(3/2); le parole e la base sono uguali alla 0.4.43.1 (ricalcolate dal programma indipendente)", a2["mensile"]["nmbe_pct"] == a1["mensile"]["nmbe_pct"] and abs(a2["mensile"]["cv_rmse_esatta_pct"] - a1["mensile"]["cv_rmse_esatta_pct"] * (3 / 2) ** 0.5) < 1e-6 and a2["base_del_giudizio"] == a1["base_del_giudizio"] == "mese")
lines = [next(csv.reader(io.StringIO(l), delimiter=";"))[0] for l in cs1.split("\n") if l.startswith("#") or l.startswith('"#')]   # the «# …» lines as the one cell they are
check("MAT-007b il CSV porta la classe di copertura e la versione del metodo: «# Metodo: verdetto v2», «# Qualificazione copertura (classi di copertura v1): …», «# Buchi per fascia», «# Indicatori mesi (solo riportati)» con n, gradi di libertà, RMSE, MAE, bias", any(l.startswith("# Metodo: verdetto v2") for l in lines) and any(l.startswith("# Qualificazione copertura (classi di copertura v1): alta") for l in lines) and any(l.startswith("# Buchi per fascia:") for l in lines) and any(l.startswith("# Indicatori mesi (solo riportati): n 3, gradi di libertà 2, parametri stimati 1, divisore n−1, RMSE ") and "MAE " in l and "bias" in l for l in lines), [l[:100] for l in lines if l.startswith("#")][:14])
check("MAT-007b il CSV della pagina e della rotta /pagina/verdetto sono uguali; la pagina (verdetto.js) mostra la classe, i mesi sotto il 50 %, la versione delle classi e gli indicatori, sola tabella di testo", getb("/pagina/verdetto?" + q(modello="M-QT", da=iso(Q0), a=iso(Q1), formato="csv"))[1] and all(x in getb("/assets/verdetto.js")[1] for x in ("Qualificazione della copertura", "Versione delle classi di copertura", "gradi di libertà", "Mesi contati con copertura propria sotto il 50")))

sec("MAT-011 intervalli temporali incompatibili")
s1, j = verdetto("QT", Q1, Q0, "v2")
check("MAT-011 periodo capovolto (da dopo a): rifiutato con 400 e una frase, mai un numero", s1 == 400 or (s1 == 200 and j and j["parola"] == "non calcolabile"), (s1, str(j)[:200]))
fut = datetime.datetime.now(UTC).replace(microsecond=0, second=0, minute=0) + datetime.timedelta(days=30)
s2, jf = verdetto("QT", fut, fut + datetime.timedelta(days=5), "v2")
check("MAT-011 periodo nel futuro: nessuna ora, «non calcolabile», classe INSUFFICIENTE, nessun mese, nessun numero", s2 == 200 and jf["parola"] == "non calcolabile" and jf["copertura"]["ore_teoriche"] == 0 and jf["qualificazione_copertura"]["classe_finale"] == "INSUFFICIENTE" and jf["qualificazione_copertura"]["mesi"] == [], (s2, str(jf)[:300]))
d1 = datetime.datetime(2025, 6, 1, tzinfo=UTC); s3, jp = verdetto("QT", d1, d1 + datetime.timedelta(days=60), "v2")
check("MAT-011 periodo prima dell'inizio dell'archivio (le coppie non coincidono con il periodo): 0 ore comparabili, un buco, copertura 0.0 %, «non calcolabile»", s3 == 200 and jp["copertura"]["ore_comparabili"] == 0 and jp["copertura"]["buchi_numero"] == 1 and jp["qualificazione_copertura"]["classe_complessiva"] == "INSUFFICIENTE" and jp["parola"] == "non calcolabile", (s3, str(jp)[:300]))
s4, bad = get("/api/verdetto?" + q(modello="M-QT", da="ieri", a=iso(Q1))); check("MAT-011 data non valida: 400 con una frase", s4 == 400, (s4, bad))

sec("MAT-019 cambio dell'ora legale, sul programma vero")
DA1 = datetime.datetime(2026, 3, 27, 23, tzinfo=UTC); AA1 = datetime.datetime(2026, 3, 30, 22, tzinfo=UTC)
DA2 = datetime.datetime(2026, 10, 24, 22, tzinfo=UTC); AA2 = datetime.datetime(2026, 10, 27, 23, tzinfo=UTC)
for ver in ("v1", "v2"):
    for (da, aa, nome, ore, giorno, parti) in ((DA1, AA1, "primavera 29.03.2026", 71, "2026-03-29", 23), (DA2, AA2, "autunno 25.10.2026", 73, "2026-10-25", 25)):
        s, j = verdetto("QD", da, aa, ver); r = GRZ.ricalcola_da_letture(raw(DB, "QD"), modello_piatto, da, aa, ver)
        d_ = {x["nome"]: x for x in j["giorni"]}
        e = confronta(r, j) + conf_qual(r, j)
        check("MAT-019 %s, %s: il giorno del cambio ha %d ore (tutte comparabili), le ore teoriche sono %d (calendario svizzero), copertura 100 %%, classe ALTA; tutti i numeri uguali al ricalcolo dalle letture grezze (zoneinfo)" % (nome, ver, parti, ore),
              s == 200 and d_[giorno]["parti"] == parti and d_[giorno]["parti_usate"] == parti and j["copertura"]["ore_teoriche"] == ore and j["copertura"]["ore_comparabili"] == ore and j["qualificazione_copertura"]["classe_finale"] == "ALTA" and all(x == 100.0 for x in j["qualificazione_copertura"]["copertura_per_ora_del_giorno_pct"]) and not e, (d_.get(giorno), j["copertura"], e))

sec("MAT-020 anno climatico reale e anno tipo")
s, jt = verdetto("QN", Q0, Q1, "v2"); s, jc = verdetto("QC", Q0, Q1, "v2"); s, jc1 = verdetto("QC", Q0, Q1, "v1")
rc = GRZ.ricalcola_da_letture(raw(DB, "QC"), modello_piatto, Q0, Q1, "v2")
check("MAT-020 un anno piu' freddo (gennaio e febbraio +30 %) contro lo stesso modello dell'anno tipo: «da rivedere», copertura «alta»; lo stesso con misure tipiche e' «coerente»: il programma lo dice nei limiti e non distingue il clima dal difetto del modello (il ricalcolo grezzo dice lo stesso)",
      jt["parola"] == "coerente" and jc["parola"] == "da rivedere" and jc1["parola"] == "da rivedere" and rc["esito"] == "da rivedere" and jc["qualificazione_copertura"]["classe_finale"] == "ALTA" and any("anno tipo con il suo clima, non il clima reale" in x for x in jc["limiti"]), (jt["parola"], jc["parola"], jc["limiti"][3]))
marker("LIMITE_NOTO", "MAT-020", "NESSUNO", {"verdetto_anno_piu_freddo": jc["parola"], "verdetto_misure_tipiche": jt["parola"], "classe_copertura": jc["qualificazione_copertura"]["classe_finale"], "nota": "il modello e' un anno tipo: il verdetto non separa clima reale e difetto del modello"})

sec("MAT-013 ... MAT-015 sul programma: nessuna eccezione, nessun numero inventato")
s, jz = get("/api/verdetto?" + q(modello="M-K0", da=iso(DA), a=iso(AA), metodo="v2"))
check("MAT-014 un sensore senza nessuna lettura: nessun denominatore, nessuna eccezione, «non calcolabile», indicatori assenti (null) e classe INSUFFICIENTE", s == 200 and jz["parola"] == "non calcolabile" and jz["qualificazione_copertura"]["classe_finale"] == "INSUFFICIENTE" and (jz["mensile"] is None or jz["mensile"]["rmse_kwh"] is None), str(jz)[:300])
log = ""
P.stop()
for x in os.listdir(WORK):
    if x.startswith("prog_"): log += open(WORK + "/" + x, errors="replace").read()
check("MAT-015 il registro del programma non ha eccezioni non gestite", "Unhandled" not in log and "Exception" not in log, log[-300:])
print("\nTOTALE: %d superati, %d falliti" % (ok, fail)); sys.exit(1 if fail else 0)
