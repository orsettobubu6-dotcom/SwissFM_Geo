# v0.4.43.1 (phase D, design 26.3, check MAT-020) - an INDEPENDENT recomputation of «verdetto v1» and «verdetto v2» from the CSV that the program writes («Misure contro modello», route
# /pagina/verdetto?formato=csv). It uses nothing of the program but the file: no library, no JSON. Pure Python, no dependency. It reads the rows of the months and of the days (counted or not,
# measured and model in kWh), and recomputes: the NMBE and the CV(RMSE) (divisor n for v1, n - 1 for v2; NMBE n in both: Σd / Σm), the verdicts against the limits (v1: on the numbers rounded to one
# decimal, half away from zero; v2: on the exact numbers), the counted days and months, the theoretical and comparable hours, the coverage and the threshold (50 %, DA CONFERMARE DAL PROPRIETARIO).
# Rows of kWh in the CSV are rounded to three decimals: the recomputed exact numbers differ from the program's by less than 1e-4 percentage points in the cases used; the DISPLAYED numbers (one decimal)
# are compared exactly.
#   python3 tools/ricalcolo_verdetto.py <file.csv> [v1|v2]      prints the recomputed numbers as JSON
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import csv, io, json, math, sys
from decimal import Decimal, ROUND_HALF_UP

LIM = {"mese": (Decimal("5"), Decimal("15"), 3), "giorno": (Decimal("10"), Decimal("30"), 14)}
SOGLIA_COPERTURA = Decimal("50")

def un_decimale(x):
    return Decimal(repr(x)).quantize(Decimal("0.1"), rounding=ROUND_HALF_UP) if not isinstance(x, Decimal) else x.quantize(Decimal("0.1"), rounding=ROUND_HALF_UP)

def righe(testo):
    """The data rows of the CSV: the lines that are not «# ...» notes (a note is ONE quoted cell that starts with «#» or a plain «#» line); the first is the header."""
    out = []
    for r in csv.reader(io.StringIO(testo), delimiter=";"):
        if not r or (len(r) == 1 and r[0].startswith("#")) or (r[0].startswith("#")):
            continue
        out.append(r)
    head, body = out[0], out[1:]
    return [dict(zip(head, r)) for r in body]

def metriche(coppie, versione):
    n = len(coppie)
    if n == 0: return None
    sm = sum(m for m, s in coppie); sd = sum(m - s for m, s in coppie); sd2 = sum((m - s) ** 2 for m, s in coppie)
    if sm <= 0: return {"n": n, "nmbe": None, "cv": None}
    nmbe = 100 * sd / sm
    df = n - 1 if versione == "v2" else n
    cv = None if df <= 0 else Decimal(repr(math.sqrt(float(sd2 / df)))) / (sm / n) * 100
    return {"n": n, "nmbe": nmbe, "cv": cv}

def giudizio(risoluzione, periodi, versione):
    lim_n, lim_c, minimo = LIM[risoluzione]
    contati = [(Decimal(p["misurato_kwh"]), Decimal(p["modello_kwh"])) for p in periodi if p["contato"] == "si"]
    if len(contati) < minimo:
        return {"contati": len(contati), "calcolabile": False, "esito": "non calcolabile"}
    m = metriche(contati, versione)
    if m["nmbe"] is None or m["cv"] is None:
        return {"contati": len(contati), "calcolabile": False, "esito": "non calcolabile"}
    mostra_n, mostra_c = un_decimale(m["nmbe"]), un_decimale(m["cv"])
    usa_n, usa_c = (m["nmbe"], m["cv"]) if versione == "v2" else (mostra_n, mostra_c)
    ok = abs(usa_n) <= lim_n and usa_c <= lim_c
    return {"contati": len(contati), "calcolabile": True, "nmbe_mostrata": mostra_n, "cv_mostrata": mostra_c, "nmbe_esatta": m["nmbe"], "cv_esatta": m["cv"],
            "esito": "coerente" if ok else "da rivedere"}

def ricalcola(testo, versione):
    rr = righe(testo)
    mesi = [r for r in rr if r["risoluzione"] == "mese"]; giorni = [r for r in rr if r["risoluzione"] == "giorno"]
    teoriche = sum(int(g["parti"]) for g in giorni); comparabili = sum(int(g["parti_usate"]) for g in giorni)
    cop = {"ore_teoriche": teoriche, "ore_comparabili": comparabili,
           "copertura_oraria_pct": un_decimale(Decimal(100 * comparabili) / Decimal(teoriche)) if teoriche else Decimal("0.0"),
           "sopra_soglia": teoriche > 0 and 100 * comparabili >= teoriche * SOGLIA_COPERTURA,
           "giorni_totali": len(giorni), "giorni_contati": sum(1 for g in giorni if g["contato"] == "si"),
           "mesi_totali": len(mesi), "mesi_contati": sum(1 for m in mesi if m["contato"] == "si")}
    mensile, giornaliero = giudizio("mese", mesi, versione), giudizio("giorno", giorni, versione)
    if versione == "v2" and not cop["sopra_soglia"]: base, esito = "nessuna", "non calcolabile"
    elif mensile["calcolabile"]: base, esito = "mese", mensile["esito"]
    elif giornaliero["calcolabile"]: base, esito = "giorno", giornaliero["esito"]
    else: base, esito = "nessuna", "non calcolabile"
    return {"versione": versione, "copertura": cop, "mensile": mensile, "giornaliero": giornaliero, "base": base, "esito": esito}

if __name__ == "__main__":
    if len(sys.argv) < 2: print(__doc__); sys.exit(2)
    v = sys.argv[2] if len(sys.argv) > 2 else "v2"
    print(json.dumps(ricalcola(open(sys.argv[1], encoding="utf-8").read(), v), default=str, ensure_ascii=False, indent=1))
