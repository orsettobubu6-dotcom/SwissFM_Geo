# v0.4.43.3 (phase G, RR-27) - the PRECONDITION of the configuration writes (header X-Impronta-Configurazione) on the REAL PROGRAM (process `dotnet <dll>`, page port 18766, no broker). PRE-001 ... PRE-015.
# The fingerprint is the first 32 hex characters of the SHA-256 of the text of sensori.json («vuota» when the file does not exist); GET /pagina/configurazione returns it; the four writes of the
# configuration (punto, sensore, sensori, sensore/togli) accept it: equal -> as before (and the answer carries the new one); different (or empty) -> 409 with conflitto=true, impronta_attuale and the
# configuration, nothing written. WITHOUT the header the writes behave exactly as in 0.4.43.2 (compatibility: the old pages, scripts and tests). Use: python3 tools/test_precondizione_v04433.py <root> <empty work folder>
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True
import os, sys, json, shutil, hashlib, http.client, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from comune_v0443 import Prog
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2])
DLL = os.environ.get("SWISSFM_DLL") or ROOT + "/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK + "/data")
HP = 18766; P = "/pagina/configurazione"; CFG = WORK + "/data/sensori.json"
ok = fail = 0
def check(name, cond, detail=""):
    global ok, fail
    if cond: ok += 1
    else: fail += 1
    print(("  PASS " if cond else "  FAIL ") + name + ("" if cond or detail == "" else " | " + str(detail)[:900]), flush=True)
def req(method, path, body=None, tok=None, imp=None, extra=None):
    h = {"Host": "127.0.0.1:%d" % HP}
    if method == "POST":
        h.update({"Origin": "http://127.0.0.1:%d" % HP, "Sec-Fetch-Site": "same-origin", "Content-Type": "application/json", "X-Gettone": tok or ""})
        if imp is not None: h["X-Impronta-Configurazione"] = imp
    if extra: h.update(extra)
    c = http.client.HTTPConnection("127.0.0.1", HP, timeout=60)
    try:
        c.request(method, path, body=json.dumps(body) if body is not None else None, headers=h); r = c.getresponse(); b = r.read()
        try: return r.status, json.loads(b)
        except Exception: return r.status, b
    finally: c.close()
def leggi():
    s, j = req("GET", P); return j
def file_hash():
    return hashlib.sha256(open(CFG, "rb").read()).hexdigest()[:32] if os.path.exists(CFG) else "vuota"
def punto(porta): return {"indirizzo": "localhost", "porta": str(porta), "utente": "", "tls": False, "password_azione": "mantieni"}
def sensore(codice, nome, ind):
    return {"nuovo": True, "codice": codice, "nome": nome, "indirizzo": ind, "valore": "", "tipo_di_misura": "co2", "unita": "ppm", "tipo": "INSTANT", "intervallo_minimo_secondi": "60",
            "intervallo_atteso_secondi": "300", "locale": "", "in_servizio_dal": "", "soglie": [], "silenzio_minuti": "", "limite_orario_min": "", "limite_orario_max": "", "zona": "", "padre": "",
            "resto_massimo_percento": "", "contatore_associato": ""}
prog = Prog(DLL, WORK, HP)
try:
    check("PRE-000 il programma parte senza file di configurazione", prog.start())
    j = leggi(); tok = j["gettone"]
    check("PRE-001 senza file la lettura porta l'impronta «vuota»", j.get("impronta") == "vuota", j.get("impronta"))
    # compatibility: no header = as before
    s, r = req("POST", P + "/punto", punto(18885), tok)
    check("PRE-002 SENZA intestazione la scrittura funziona come nella 0.4.43.2 (200, ok)", s == 200 and r.get("ok") is True, (s, r))
    check("PRE-003 la risposta di una scrittura porta la nuova impronta, uguale a quella del file", r.get("impronta") == file_hash() and r.get("impronta") != "vuota", (r.get("impronta"), file_hash()))
    j = leggi(); check("PRE-004 la lettura dopo la scrittura porta la stessa impronta", j["impronta"] == r["impronta"])
    imp = j["impronta"]
    # equal fingerprint: as before
    s, r = req("POST", P + "/sensore", sensore("pre-a", "Sensore A", "pre/a"), tok, imp)
    check("PRE-005 con l'impronta uguale la scrittura funziona (200) e porta la nuova impronta", s == 200 and r.get("impronta") not in (None, imp) and r["impronta"] == file_hash(), (s, r.get("impronta"), imp))
    imp2 = r["impronta"]
    codici_file = [x.get("codice") for x in json.load(open(CFG, encoding="utf-8")).get("sensori", [])]
    check("PRE-015 (H-8) la configurazione e l'impronta della risposta sono la coppia del file appena scritto (presi sotto lo stesso blocco): i sensori della risposta sono quelli del file", [x.get("codice") for x in r["configurazione"]["sensori"]] == codici_file and "pre-a" in codici_file, (codici_file, r["configurazione"]["sensori"]))
    # old fingerprint: conflict, nothing written
    prima = open(CFG, "rb").read()
    s, r = req("POST", P + "/sensore", sensore("pre-b", "Sensore B", "pre/b"), tok, imp)
    check("PRE-006 con l'impronta VECCHIA: 409, conflitto=true, impronta_attuale e configurazione", s == 409 and r.get("conflitto") is True and r.get("impronta_attuale") == imp2 and "configurazione" in r, (s, r if not isinstance(r, dict) else {k: v for k, v in r.items() if k != "configurazione"}))
    check("PRE-007 il conflitto non scrive nulla (file identico, byte per byte)", open(CFG, "rb").read() == prima)
    check("PRE-008 il conflitto ha una frase che dice di ricaricare o di salvare lo stesso", isinstance(r, dict) and "ricaricare" in (r.get("frase") or "").lower() and "sovrascrivere" in (r.get("frase") or "").lower(), r.get("frase") if isinstance(r, dict) else r)
    # the other three writes
    for nome, rotta, corpo in (("punto", "/punto", punto(18886)), ("sensori", "/sensori", {"sensori": [{"nome": "Z", "indirizzo": "pre/z", "tipo_di_misura": "co2", "codice": "pre-z"}]}), ("togli", "/sensore/togli", {"codice": "pre-a"})):
        s, r = req("POST", P + rotta, corpo, tok, imp)
        check("PRE-009 %s: l'impronta vecchia da' 409 con conflitto=true" % nome, s == 409 and isinstance(r, dict) and r.get("conflitto") is True, (s, str(r)[:300]))
    check("PRE-009 nessuna delle tre ha scritto (file identico)", open(CFG, "rb").read() == prima)
    # empty header = mismatch
    s, r = req("POST", P + "/punto", punto(18887), tok, "")
    check("PRE-010 un'intestazione VUOTA e' una impronta diversa: 409", s == 409 and isinstance(r, dict) and r.get("conflitto") is True, (s, str(r)[:200]))
    # overwrite on purpose: the current fingerprint given by the conflict
    s, r = req("POST", P + "/sensore", sensore("pre-b", "Sensore B", "pre/b"), tok, imp2)
    check("PRE-011 con l'impronta attuale (quella data dal conflitto) si salva lo stesso", s == 200 and r.get("ok") is True and any(x.get("codice") == "pre-b" for x in r["configurazione"]["sensori"]), (s, str(r)[:300]))
    # a hand-edited file changes the fingerprint
    imp3 = leggi()["impronta"]
    txt = open(CFG, encoding="utf-8").read(); open(CFG, "w", encoding="utf-8", newline="").write(txt + " ")
    s, r = req("POST", P + "/punto", punto(18885), tok, imp3)
    check("PRE-012 un file cambiato a mano (anche solo uno spazio) cambia l'impronta: 409 con la nuova impronta", s == 409 and isinstance(r, dict) and r.get("impronta_attuale") == file_hash(), (s, str(r)[:200]))
    # a file that is not valid: the existing 409 (file not valid) stays first, and the answer is not a «conflitto»
    open(CFG, "w", encoding="utf-8").write("{ non valido")
    s, r = req("POST", P + "/punto", punto(18885), tok, imp3)
    check("PRE-013 un file non valido: resta il 409 di prima (nessuna scrittura), che non e' un conflitto di impronta", s == 409 and not (isinstance(r, dict) and r.get("conflitto")), (s, str(r)[:300]))
    s, r = req("POST", P + "/punto", punto(18885), tok)
    check("PRE-014 lo stesso senza intestazione: 409 come nella 0.4.43.2", s == 409 and not (isinstance(r, dict) and r.get("conflitto")), (s, str(r)[:300]))
finally:
    prog.stop()
print("\nTOTALE ok=%d FAIL=%d" % (ok, fail), flush=True)
sys.exit(1 if fail else 0)
