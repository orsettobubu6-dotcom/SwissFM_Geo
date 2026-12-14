# v0.4.43.1 (correction cycle 1, check MAT-015) - an INDEPENDENT recomputation of «verdetto v1» and «verdetto v2» from the RAW readings, not from the CSV the program writes (the CSV rounds the energies to three
# decimals, so a comparison on it can only be approximate). Input: the cumulative readings of ONE meter (UTC instant, value in thousandths of kWh: what is stored in the database), the model energy of each
# hour (kWh), the period [da, a) in UTC and the zone. It uses nothing of the program: no library, no JSON, no CSV, no copy of its code; only the rules written in the design (analisi-telemetria.md, 24 and 26):
#   * hour energy = reading at the end of the hour minus reading at its start (both must exist), in kWh; an hour without both readings has no measure and is not counted;
#   * a local day (zone Europe/Zurich) counts when at least one hour is measured and the measured hours are at least half of the hours of the day; a month counts when at least half of its days count
#     (and at least one);
#   * monthly resolution: at least 3 counted months, limits NMBE ±5 %, CV(RMSE) 15 %; daily: at least 14 counted days, limits ±10 % and 30 %;
#   * NMBE = 100 · Σ(m − s) / Σm over the counted periods; CV(RMSE) = √(Σ(m − s)² / df) / (Σm / n) · 100 with df = n for v1 and n − 1 for v2;
#   * v1 compares the numbers rounded to one decimal (half away from zero) with the limits, v2 the exact numbers; v2 adds the coverage: counted-hour share of the theoretical hours, threshold 50 % (100 · x ≥ 50 · y,
#     integers), below it the answer is «non calcolabile».
# v0.4.43.2 (phase H): the recomputation also gives (from the same raw readings, with the definitions written in design 27) RMSE, MAE and bias of each resolution (df = n or n - 1, reported only), the hourly coverage of
# every local month and its class, the overall class and the downgrade rule: classes by integers (>= 95 alta, >= 80 buona, >= 50 parziale, else insufficiente), a counted month below 50 % lowers a good total to «parziale».
# Pure Python, stdlib only (zoneinfo and decimal). Exact numbers are returned as Decimal: the comparison with the program is made to 1e-6 percentage points (the square root goes through a float).
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import datetime as dt
import math
from decimal import Decimal, ROUND_HALF_UP
from zoneinfo import ZoneInfo

LIM = {"mese": (Decimal("5"), Decimal("15"), 3), "giorno": (Decimal("10"), Decimal("30"), 14)}
SOGLIA = 50


def un_decimale(x):
    return Decimal(x).quantize(Decimal("0.1"), rounding=ROUND_HALF_UP)


def _metriche(coppie, v2):
    n = len(coppie)
    sm = sum(m for m, _ in coppie)
    if sm <= 0:
        return None
    sd = sum(m - s for m, s in coppie)
    sd2 = sum((m - s) ** 2 for m, s in coppie)
    df = n - 1 if v2 else n
    nmbe = 100 * sd / sm
    cv = None if df <= 0 else Decimal(repr(math.sqrt(float(sd2 / df)))) / (sm / n) * 100
    return nmbe, cv


def indicatori(coppie, v2):
    """Reported figures on the n counted periods (kWh): RMSE = sqrt(sum d^2 / df), MAE = sum |d| / n, bias = sum d / n, df = n - p (p = 1 for v2)."""
    n = len(coppie)
    if n == 0:
        return {"n": 0, "gradi_liberta": 0, "parametri": 1 if v2 else 0, "rmse": None, "mae": None, "bias": None}
    df = n - (1 if v2 else 0)
    d = [m - s for m, s in coppie]
    rmse = None if df <= 0 else Decimal(repr(math.sqrt(float(sum(x * x for x in d) / df))))
    return {"n": n, "gradi_liberta": max(df, 0), "parametri": 1 if v2 else 0, "rmse": rmse, "mae": sum(abs(x) for x in d) / n, "bias": sum(d) / n}


def classe(comparabili, teoriche):
    """Class of a hourly coverage, decided on integers."""
    if teoriche <= 0:
        return "INSUFFICIENTE"
    c = 100 * comparabili
    return "ALTA" if c >= 95 * teoriche else "BUONA" if c >= 80 * teoriche else "PARZIALE" if c >= 50 * teoriche else "INSUFFICIENTE"


def _giudizio(nome, contati, v2):
    lim_n, lim_c, minimo = LIM[nome]
    ind = indicatori(contati, v2)
    if len(contati) < minimo:
        return {"contati": len(contati), "calcolabile": False, "esito": "non calcolabile", "indicatori": ind}
    met = _metriche(contati, v2)
    if met is None or met[1] is None:
        return {"contati": len(contati), "calcolabile": False, "esito": "non calcolabile", "indicatori": ind}
    nmbe, cv = met
    mn, mc = un_decimale(nmbe), un_decimale(cv)
    un, uc = (nmbe, cv) if v2 else (mn, mc)
    ok = abs(un) <= lim_n and uc <= lim_c
    return {"contati": len(contati), "calcolabile": True, "nmbe_mostrata": mn, "cv_mostrata": mc, "nmbe_esatta": nmbe, "cv_esatta": cv, "esito": "coerente" if ok else "da rivedere", "indicatori": ind}


def ricalcola_da_letture(letture, modello_kwh, da, a, versione, fuso="Europe/Zurich", regola="v1"):
    """letture: iterable of (datetime UTC aware, int thousandths of kWh); modello_kwh: function datetime UTC (start of the hour) -> Decimal kWh; da, a: datetime UTC aware (a - da is a whole number of
    hours); versione: 'v1' or 'v2'; regola (v0.4.43.3): 'v1' = qualification rule of 0.4.43.2 (default, so that the old callers do not change), 'v2' = rule of 0.4.43.3 (design 28). Returns the same shape as tools/ricalcolo_verdetto.ricalcola."""
    v2 = versione == "v2"
    z = ZoneInfo(fuso)
    lett = {t: v for t, v in letture}
    ore = []
    t = da
    while t + dt.timedelta(hours=1) <= a:
        t1 = t + dt.timedelta(hours=1)
        m = Decimal(lett[t1] - lett[t]) / 1000 if (t in lett and t1 in lett) else None
        ore.append((t, m, modello_kwh(t)))
        t = t1
    giorni = {}
    for t, m, s in ore:
        d = t.astimezone(z).date()
        g = giorni.setdefault(d, {"ore": 0, "usate": 0, "m": Decimal(0), "s": Decimal(0)})
        g["ore"] += 1
        if m is not None:
            g["usate"] += 1
            g["m"] += m
            g["s"] += s
    contati_g = {d: g for d, g in giorni.items() if g["usate"] > 0 and g["usate"] * 2 >= g["ore"]}
    mesi = {}
    for d in giorni:
        mesi.setdefault((d.year, d.month), []).append(d)
    contati_m = {}
    for ym, ds in mesi.items():
        dim = (dt.date(ym[0] + (ym[1] == 12), ym[1] % 12 + 1, 1) - dt.date(ym[0], ym[1], 1)).days
        c = [d for d in ds if d in contati_g]
        if c and len(c) * 2 >= dim:
            contati_m[ym] = (sum(contati_g[d]["m"] for d in c), sum(contati_g[d]["s"] for d in c))
    teoriche = len(ore)
    comparabili = sum(1 for _t, m, _s in ore if m is not None)
    cop = {"ore_teoriche": teoriche, "ore_comparabili": comparabili, "sopra_soglia": teoriche > 0 and 100 * comparabili >= SOGLIA * teoriche,
           "giorni_contati": len(contati_g), "mesi_contati": len(contati_m)}
    mensile = _giudizio("mese", list(contati_m.values()), v2)
    giornaliero = _giudizio("giorno", [(g["m"], g["s"]) for g in contati_g.values()], v2)
    if v2 and not cop["sopra_soglia"]:
        base, esito = "nessuna", "non calcolabile"
    elif mensile["calcolabile"]:
        base, esito = "mese", mensile["esito"]
    elif giornaliero["calcolabile"]:
        base, esito = "giorno", giornaliero["esito"]
    else:
        base, esito = "nessuna", "non calcolabile"
    # coverage qualification (design 27.2): hourly coverage of every local month and the downgrade of a good total by a counted month below 50 %
    per_mese = {}
    for t, m, _s in ore:
        d = t.astimezone(z).date()
        x = per_mese.setdefault((d.year, d.month), [0, 0])
        x[0] += 1
        x[1] += 0 if m is None else 1
    mesi = [{"nome": "%04d-%02d" % ym, "teoriche": x[0], "comparabili": x[1], "classe": classe(x[1], x[0]), "contato": ym in contati_m} for ym, x in sorted(per_mese.items())]
    complessiva = classe(comparabili, teoriche)
    male = [m["nome"] for m in mesi if m["contato"] and m["classe"] == "INSUFFICIENTE"]
    senza, non_contati, marginali = [], [], []
    if regola == "v1":
        # v0.4.43.2 correction cycle 1 (G-16, additive): a month with NO comparable hour (and at least 24 hours in the period) also limits a good total to PARZIALE
        senza = [m["nome"] for m in mesi if m["comparabili"] == 0 and m["teoriche"] >= 24 and m["nome"] not in male]
    else:
        # v0.4.43.3 (design 28): a month is judged when it counts or when at least half of its REAL hours (local midnight to local midnight, 743 / 745 with the clock change) are in the period;
        # a judged month whose own class is INSUFFICIENTE limits a good total; the others (edge slivers) are only named.
        def ore_mese(nome):
            y, mo = int(nome[:4]), int(nome[5:])
            a0 = dt.datetime(y, mo, 1, tzinfo=z).astimezone(dt.timezone.utc)
            a1 = dt.datetime(y + (mo == 12), mo % 12 + 1, 1, tzinfo=z).astimezone(dt.timezone.utc)
            return int((a1 - a0).total_seconds() // 3600)
        for m in mesi:
            giudicato = m["contato"] or 2 * m["teoriche"] >= ore_mese(m["nome"])
            if giudicato and not m["contato"] and m["classe"] == "INSUFFICIENTE":
                non_contati.append(m["nome"])
                if m["comparabili"] == 0:
                    senza.append(m["nome"])
            if not giudicato and m["classe"] == "INSUFFICIENTE":
                marginali.append(m["nome"])
    cattivi = male + (senza if regola == "v1" else non_contati)
    finale = "PARZIALE" if cattivi and complessiva in ("ALTA", "BUONA") else complessiva
    qual = {"regola": "qualificazione " + regola, "classe_complessiva": complessiva, "classe_finale": finale, "declassata": finale != complessiva, "mesi_contati_insufficienti": male, "mesi_senza_misure": senza,
            "mesi_non_contati_insufficienti": non_contati, "mesi_marginali": marginali, "mesi": mesi}
    return {"versione": versione, "copertura": cop, "mensile": mensile, "giornaliero": giornaliero, "base": base, "esito": esito, "qualificazione": qual}
