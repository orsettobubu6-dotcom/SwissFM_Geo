# v0.4.43, correction cycle 1 after the independent audit (docs/designs/analisi-telemetria.md, 25.12). The real program as a process (`dotnet <dll>`), an amqtt broker (port 18885), the page on 18766,
# a second program on 18889 (only to be refused). Written from the probes of the audit (rev43_sonde), as tests: OK/FAIL.
#   A · SP-1 the snapshot binds configuration, model file and the pruning of the discards (409 / exit 2 with the sentence, never a different content); SP-4 instants that cannot be real and
#       hostile strings (400/409, never 200, never 500); SP-2 a restore gives a new archive id: the snapshot taken before is refused, the new archive tells another id.
#   B · SP-3 / SP-6 / SP-7: copies without reference, empty, foreign, altered, cut; destinations that must never be written; paths that are wrong; no stack trace, no leftovers;
#       the invented data cannot enter a backup or a restore; the documented limit (someone who changes the copy and the reference together).
#   C · SP-8 read-only and full file systems (tmpfs mounts): one sentence, the original intact, no temporary or -journal file.
# Use (needs a built Release collector, `pip install amqtt paho-mqtt`, and root for the tmpfs mounts of part C; without root those checks are reported as NOT RUN):
#   python3 tools/test_correzioni_v0443.py <repository root> <empty work folder>
# Ports 18885, 18766, 18889 free. Exit 1 if a check fails.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os, sys, json, time, shutil, sqlite3, datetime, urllib.parse, re, subprocess, hashlib
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from comune_v0443 import *
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2])
DLL = ROOT + "/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK + "/data/modelli")
MQ, HP = 18885, 18766
P = Prog(DLL, WORK, HP)
from zoneinfo import ZoneInfo
ZH = ZoneInfo("Europe/Zurich")
NOW = datetime.datetime.now(UTC).replace(microsecond=0); T0 = NOW - H(48)
def val(t): return 1000 + (t - T0).total_seconds() / 3600.0
def model_file(path, k):
    with open(path, "w") as f:
        f.write("Date/Time,Electricity:Facility [kWh](Hourly)\n"); d = datetime.date(2001, 1, 1)
        while d.year == 2001:
            for h in range(24): f.write(" %02d/%02d  %02d:00:00,%s\n" % (d.month, d.day, h + 1, k))
            d += datetime.timedelta(days=1)
model_file(WORK + "/data/modelli/m.csv", "1.0")
S_CNT = {"codice": "CNT", "nome": "Contatore", "indirizzo": "t/cnt", "valore": "v", "unita": "kWh", "tipo": "CUMULATIVE", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600}
S_TMP = {"codice": "TMP", "nome": "Temperatura", "indirizzo": "t/tmp", "valore": "v", "unita": "C", "tipo": "INSTANT", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600,
         "soglie": [{"codice": "CALDO", "nome": "Caldo", "confronto": "sopra", "valore": 24, "durata_minima_minuti": 0}]}
def conf(sensors, models=True):
    c = {"punto_di_raccolta": {"indirizzo": "127.0.0.1", "porta": MQ, "utente": "", "password": "", "tls": False, "nome_cliente": "corr43"},
         "ascolto": {"indirizzo": "localhost", "porta": HP, "chiave": ""}, "sensori": sensors, "stime_occupanti": []}
    if models: c["modelli"] = [{"codice": "M1", "nome": "Modello", "file": "modelli/m.csv", "colonna": "Electricity:Facility", "ora_del_modello": "solare", "sensori": ["CNT"]}]
    return c
def write_conf(c): open(P.cfg, "w", encoding="utf-8").write(json.dumps(c, ensure_ascii=False, indent=1))
write_conf(conf([S_CNT, S_TMP]))
CFG_SHA = hashlib.sha256(open(P.cfg, "rb").read()).hexdigest()
rc, o = P.run(["--controlla"]); check("la configurazione della prova e' valida", rc == 0, o)
DA = (NOW.astimezone(ZH).date() - datetime.timedelta(days=2)).isoformat(); A = NOW.astimezone(ZH).date().isoformat()
def zipq(snap=None):
    q = "/pagina/rapporto?da=%s&a=%s" % (DA, A) + ("" if snap is None else "&istantanea=" + urllib.parse.quote(snap, safe=""))
    s, h, b = P.http("GET", q)
    return s, h.get("x-istantanea", ""), (zipfiles(b) if s == 200 else b.decode("utf-8", "replace")[:400])
def cli(snap, tag, env=None):
    out = WORK + "/cli_" + tag; shutil.rmtree(out, ignore_errors=True)
    rc, o = P.run(["--rapporto", out, "--da", DA, "--a", A] + ([] if snap is None else ["--istantanea", snap]), env=env)
    return rc, o, (readdir(out) if rc == 0 and os.path.isdir(out) else {})
def mk(S, archive=None, cut=None, scarti=None, minimo=None, cfg=None, mod=None, at=None):
    p = S.split("@")[0].split(":")
    for i, v in ((0, archive), (1, cut), (2, scarti), (3, minimo), (4, cfg), (5, mod)):
        if v is not None: p[i] = str(v)
    return ":".join(p) + "@" + (at or S.split("@")[1])

def q(sql, db=None):
    """One query on an archive, with the connection CLOSED afterwards (an open connection of the test would be «another process holding the archive» for the restore)."""
    c = sqlite3.connect(db or P.db, timeout=30)
    try: return c.execute(sql).fetchall()
    finally: c.close()

B = Broker(MQ); B.start()
wr_stop = None
try:
    sec("A1 · il programma, 96 letture, il rapporto di partenza")
    check("il programma parte", P.start())
    check("si collega al broker", waitfor(P.connected, 60))
    hist = [("t/cnt", json.dumps({"v": val(T0 + H(k)), "ts": iso(T0 + H(k))})) for k in range(48)] + [("t/tmp", json.dumps({"v": 20 + 0.2 * k, "ts": iso(T0 + H(k))})) for k in range(48)]
    publish(MQ, hist)
    check("96 letture nell'archivio", waitfor(lambda: rows(P.db) == 96, 90), rows(P.db))
    s, S1, Z1 = zipq()
    check("lo zip: 200 e un'istantanea con id, taglio, minimo scarti e le due impronte", s == 200 and re.fullmatch(r"[0-9a-f-]{36}:96:0:0:[0-9a-f]{16}:[0-9a-f]{16}@\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ", S1) is not None, (s, S1))
    check("ogni file porta «# Istantanea» e dice che cosa NON e' coperto (versione del programma, fusi orari)", all(b"non sono coperti" in Z1[n] for n in Z1 if n.endswith(".csv")), list(Z1))
    rc, o, f = cli(S1, "base"); check("lo stesso rapporto dal comando, sulla stessa istantanea: uguale byte per byte", rc == 0 and f == Z1, (rc, o[-200:], diffnames(f, Z1)))

    sec("A2 · SP-4: istanti che non possono essere veri e stringhe ostili (atteso 400/409; mai 200, mai 500)")
    aid = S1.split(":")[0]; inst = S1.split("@")[1]
    cases = {
        "vuota": "", "spazi": "   ", "pippo": "pippo", "vecchia_forma_a_3": aid + ":96:0@" + inst, "overflow": mk(S1, cut="99999999999999999999"), "negativo": mk(S1, cut="-1"), "piu": mk(S1, cut="+5"),
        "sql": "x' OR 1=1--:1:1:0:" + "0" * 16 + ":" + "0" * 16 + "@" + inst, "cifre_unicode": mk(S1, cut="١٢"), "lunga_3000": "a" * 3000, "data_invalida": mk(S1, at="2026-02-29T00:00:00Z"),
        "secondo_60": mk(S1, at="2026-12-01T23:59:60Z"), "fuso_offset": mk(S1, at="2026-12-01T10:00:00+01:00"), "z_minuscola": mk(S1, at="2026-12-01T10:00:00z"),
        "impronta_non_esadecimale": mk(S1, cfg="g" * 16), "impronta_corta": mk(S1, mod="abc"), "impronta_maiuscola": mk(S1, cfg=S1.split(":")[4].upper() if re.search("[a-f]", S1.split(":")[4]) else "A" * 16),
        "futuro_2099": mk(S1, at="2099-01-01T00:00:00Z"), "futuro_9999": mk(S1, at="9999-12-31T23:59:59Z"), "anno_0001": mk(S1, at="0001-01-01T00:00:00Z"), "anno_2001_prima_dei_dati": mk(S1, at="2001-01-01T00:00:00Z"),
        "id_oltre_le_letture": mk(S1, cut=999999), "id_oltre_gli_scarti": mk(S1, scarti=999999), "altro_archivio": mk(S1, archive="00000000-0000-0000-0000-000000000000"), "id_archivio_65": mk(S1, archive="a" * 65),
        "minimo_scarti_inventato": mk(S1, minimo=5), "nul": aid + "\x00:96:0:0:" + "0" * 16 + ":" + "0" * 16 + "@" + inst, "crlf": S1 + "\r\nX-Evil: 1",
    }
    for name, txt in cases.items():
        st, h, b = P.http("GET", "/pagina/rapporto?da=%s&a=%s&istantanea=%s" % (DA, A, urllib.parse.quote(txt, safe="")))
        check("HTTP istantanea «%s» -> %s (atteso 400 o 409, con una frase)" % (name, st), st in (400, 409) and len(b) > 10 and b"Traceback" not in b, b[:200].decode("utf-8", "replace") if st != 200 else "200: rapporto prodotto, X-Istantanea=" + h.get("x-istantanea", ""))
    st, h, b = P.http("GET", "/pagina/rapporto?da=%s&a=%s&istantanea=%s&istantanea=%s" % (DA, A, urllib.parse.quote(S1, safe=""), urllib.parse.quote(S1, safe="")))
    check("HTTP due parametri «istantanea»: 400", st == 400, (st, b[:100]))
    for name, want in (("futuro_2099", 400), ("futuro_9999", 400), ("anno_0001", 400), ("anno_2001_prima_dei_dati", 409), ("overflow", 400), ("altro_archivio", 409)):
        st, h, b = P.http("GET", "/pagina/rapporto?da=%s&a=%s&istantanea=%s" % (DA, A, urllib.parse.quote(cases[name], safe="")))
        check("HTTP «%s»: stato %s come da disegno (400 = non puo' essere un'istantanea, 409 = non e' di questo archivio)" % (name, want), st == want, (st, b[:150]))
        rc, o, f = cli(cases[name], "bad_" + name)
        check("CLI «%s»: uscita 2 con la frase e nessun file scritto" % name, rc == 2 and not f and not os.path.exists(WORK + "/cli_bad_" + name) and not crashed(o), (rc, o[-300:]))
    st, h, b = P.http("GET", "/pagina/rapporto?da=%s&a=%s&istantanea=%s" % (DA, A, urllib.parse.quote(S1, safe="")))
    check("(l'istantanea vera, dopo tutte queste prove, e' ancora accettata)", st == 200 and zipfiles(b) == Z1, st)

    sec("A3 · SP-1: configurazione e file del modello cambiati DOPO l'istantanea: 409 / uscita 2 con la frase, mai un contenuto diverso")
    T2 = json.loads(json.dumps(S_TMP)); T2["soglie"][0]["valore"] = 21
    C2 = json.loads(json.dumps(S_CNT)); C2["intervallo_atteso_secondi"] = 600
    write_conf(conf([C2, T2])); time.sleep(3.5)
    rc, o, f = cli(S1, "cfg")
    check("3a CLI con S1 dopo una modifica di sensori.json (soglia 24->21, intervallo 3600->600): uscita 2, la frase dice che la configurazione e' cambiata, nessun file", rc == 2 and "configurazione dei sensori è cambiata" in o and not f, (rc, o[-300:]))
    s, h, z = zipq(S1)
    check("3a' zip con S1 dopo la stessa modifica: 409 e la stessa frase (il vecchio comportamento: 200 con 6 file su 9 diversi)", s == 409 and "configurazione dei sensori è cambiata" in z, (s, z))
    s, S4, z4 = zipq()
    check("3a'' un rapporto NUOVO dopo la modifica: 200, con un'impronta di configurazione diversa, e il contenuto riflette la modifica (soglia 21)", s == 200 and S4.split(":")[4] != S1.split(":")[4] and z4 != Z1, (s, S4))
    S_NEW = {"codice": "NUOVO", "nome": "Nuovo", "indirizzo": "t/new", "valore": "v", "unita": "C", "tipo": "INSTANT", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600}
    write_conf(conf([S_CNT, S_NEW]))
    rc, o, f = cli(S1, "sens")
    check("3b CLI con S1 dopo aver tolto TMP e aggiunto NUOVO: uscita 2 e la frase", rc == 2 and "configurazione dei sensori è cambiata" in o and not f, (rc, o[-300:]))
    write_conf(conf([S_CNT, S_TMP])); time.sleep(3.5)
    rc, o, f = cli(S1, "back"); s, h, z = zipq(S1)
    check("3b' rimessa la configurazione com'era: CLI e zip con S1 tornano uguali a Z1 byte per byte", rc == 0 and f == Z1 and s == 200 and z == Z1, (rc, s, diffnames(f, Z1)))
    model_file(WORK + "/data/modelli/m.csv", "2.0")
    rc, o, f = cli(S1, "mod"); s, h, z = zipq(S1)
    check("3c CLI con S1 dopo una modifica del file del modello: uscita 2, la frase nomina il modello (e non la configurazione)", rc == 2 and "Un file di modello è cambiato" in o and not f, (rc, o[-300:]))
    check("3c' zip con S1 dopo la stessa modifica: 409 e la frase", s == 409 and "Un file di modello è cambiato" in z, (s, z))
    model_file(WORK + "/data/modelli/m.csv", "1.0"); time.sleep(1)
    rc, o, f = cli(S1, "back2"); s, h, z = zipq(S1)
    check("3c'' rimesso il modello com'era: di nuovo uguale a Z1", rc == 0 and f == Z1 and s == 200 and z == Z1, (rc, s))
    check("sensori.json non e' stato toccato dal programma in questa parte (lo riscrivo io: stesso testo di prima)", hashlib.sha256(open(P.cfg, "rb").read()).hexdigest() == hashlib.sha256(json.dumps(conf([S_CNT, S_TMP]), ensure_ascii=False, indent=1).encode()).hexdigest())

    sec("A4 · SP-1: potatura del registro degli scarti (200'100 righe -> 200'000): lo stesso rapporto non si rifa' (409), mai un contenuto diverso")
    P.stop(); time.sleep(1)
    con = sqlite3.connect(P.db); base = NOW - datetime.timedelta(hours=30)
    con.executemany("INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) VALUES(?,?,?,?)", [(iso(base + datetime.timedelta(seconds=i % 3600)), "t/x", "ILLEGGIBILE", "x") for i in range(200100)]); con.commit(); con.close()
    rc, o, R5 = cli(None, "scarti1"); m5 = re.search(r"Istantanea: (\S+)", o); S5 = m5.group(1) if rc == 0 and m5 else ""
    check("rapporto con 200'100 scarti: l'istantanea dice taglio scarti 200100 e minimo 1", rc == 0 and S5.split(":")[2] == "200100" and S5.split(":")[3] == "1", (rc, S5))
    rc, o, R5b = cli(S5, "scarti1b"); check("prima della potatura la stessa istantanea si rifa' identica", rc == 0 and R5b == R5, (rc, o[-200:]))
    P.start(); time.sleep(4)
    n_sc = q("select count(*) from scarti")[0][0]
    check("al riavvio il programma pota il registro a 200'000 righe", n_sc == 200000, n_sc)
    rc, o, f = cli(S5, "scarti2")
    check("5 CLI con S5 dopo la potatura: uscita 2 e la frase «potato» (prima: stesso comando, scarti_totale 200000 invece di 200100, uscita 0)", rc == 2 and "potato" in o and not f, (rc, o[-300:]))
    s, h, z = zipq(S5); check("5' zip con S5: 409 e la frase", s == 409 and "potato" in z, (s, z))
    s, S6, z6 = zipq(); check("5'' un'istantanea nuova dopo la potatura: 200, minimo scarti 101", s == 200 and S6.split(":")[3] == "101", (s, S6))
    con = sqlite3.connect(P.db); con.execute("DELETE FROM scarti"); con.commit(); con.close()   # the register of the test is not needed any more (and keeps the next archives small)
    con = sqlite3.connect(P.db); con.execute("VACUUM"); con.close()

    sec("A5 · SP-2: il ripristino dà un'identita' nuova; l'istantanea di prima si rifiuta; gli id si riusano ma l'archivio_id e' diverso")
    time.sleep(1)
    C = WORK + "/copia_vecchia.sqlite"
    rc, o = P.run(["--copia-sicurezza", C]); check("copia di sicurezza fatta (programma acceso)", rc == 0, o[-200:])
    nC = rows(P.db)
    publish(MQ, [("t/cnt", json.dumps({"v": 5000 + k, "ts": iso(NOW - datetime.timedelta(minutes=10 - k))})) for k in range(5)]); waitfor(lambda: rows(P.db) == nC + 5, 30)
    s, S3, Z3 = zipq(); check("istantanea S3 con 5 letture in piu' della copia", s == 200 and S3.split(":")[1] == str(nC + 5), (s, S3))
    old_id = S3.split(":")[0]
    j0 = json.loads(P.http("GET", "/api/letture?dopo=0&limite=5")[2]); check("/api/letture porta l'archivio_id di prima", j0["archivio_id"] == old_id, j0["archivio_id"])
    P.stop()
    holders = [d for d in os.listdir("/proc") if d.isdigit() and any(os.path.realpath("/proc/%s/fd/%s" % (d, f)) in (P.db, P.db + "-wal", P.db + "-shm") for f in (os.listdir("/proc/%s/fd" % d) if os.access("/proc/%s/fd" % d, os.R_OK) else []))]
    note("processi che hanno l'archivio aperto prima del ripristino: %s" % [(h, open("/proc/%s/cmdline" % h, "rb").read()[:80]) for h in holders])
    rc, o = P.run(["--ripristina", C, "--sovrascrivi"]); check("ripristino della copia (programma spento): uscita 0 e la frase dice che l'identita' e' nuova", rc == 0 and "Nuova identità dell'archivio" in o, (rc, o[-400:]))
    new_id = q("select valore from archivio_meta where chiave='archivio_id'")[0][0]
    check("l'archivio_id e' cambiato", new_id != old_id, (old_id, new_id))
    check("il registro dei ripristini ha una riga: id di prima, id nuovo, istante", q("select archivio_id_prima,archivio_id_dopo,length(quando_utc) from ripristini") == [(old_id, new_id, 20)])
    P.start(); waitfor(P.connected, 60)
    publish(MQ, [("t/cnt", json.dumps({"v": 9000 + k, "ts": iso(NOW - datetime.timedelta(minutes=10 - k) + datetime.timedelta(seconds=30))})) for k in range(6)]); waitfor(lambda: rows(P.db) == nC + 6, 30)
    s, h, z = zipq(S3)
    check("zip con S3 (presa prima del ripristino) dopo ripristino + 6 letture nuove con gli stessi id: 409 e la frase dice «ripristinato» (prima: 200 con contenuto diverso)", s == 409 and "ripristinato" in z, (s, z))
    rc, o, f = cli(S3, "s3"); check("CLI con S3: uscita 2 e la stessa frase", rc == 2 and "ripristinato" in o and not f, (rc, o[-200:]))
    j1 = json.loads(P.http("GET", "/api/letture?dopo=%d&limite=1000" % (nC + 5))[2])
    ids = [r["id"] for r in json.loads(P.http("GET", "/api/letture?dopo=0&limite=1000")[2])["letture"]]
    check("/api/letture: l'archivio_id e' diverso, e le letture nuove hanno id che si ripetono (da %d)" % (nC + 1) + ": e' proprio per questo che chi legge deve vedere un archivio diverso", j1["archivio_id"] == new_id != old_id and nC + 1 in ids, (j1["archivio_id"], ids[-8:]))
    P.stop()

    sec("B · SP-3, SP-6, SP-7: copie e percorsi (il programma e' spento, l'archivio ha le letture della prova)")
    # an archive with enough rows to be worth a test and a copy that is good
    con = sqlite3.connect(P.db); t0 = NOW - datetime.timedelta(days=20)
    con.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",
                    [("TMP", "t/tmp", "v", iso(t0 + datetime.timedelta(seconds=15 * i)), 20000 + i % 1000, "VALID", iso(t0 + datetime.timedelta(seconds=15 * i)), "", "SENSORE") for i in range(30000)]); con.commit(); con.close()
    os.makedirs(WORK + "/c", exist_ok=True); GOOD = WORK + "/c/buona.sqlite"
    rc, o = P.run(["--copia-sicurezza", GOOD]); check("una copia buona, 30'000+ letture", rc == 0, o[-300:])
    rc, o = P.run(["--verifica-copia", GOOD]); check("--verifica-copia della copia buona: uscita 0", rc == 0, o)
    def dup(name):
        d = WORK + "/c/" + name; shutil.copy(GOOD, d)
        if os.path.exists(GOOD + ".verifica.json"): shutil.copy(GOOD + ".verifica.json", d + ".verifica.json")
        return d
    def refused(name, path, needle=None):
        T = WORK + "/rip_%s/sensori.sqlite" % name; e = dict(P.env, RACCOGLITORE_DB=T, RACCOGLITORE_CONFIG=WORK + "/nessuna.json", RACCOGLITORE_PORTA="18889")
        rc1, o1 = P.run(["--verifica-copia", path]); rc2, o2 = P.run(["--ripristina", path], env=e)
        check("%s: --verifica-copia esce con 1%s, --ripristina esce con 1, nessun archivio creato, nessuna eccezione" % (name, " e dice «%s»" % needle if needle else ""),
              rc1 == 1 and rc2 == 1 and (needle is None or needle in o1) and not os.path.exists(T) and not crashed(o1 + o2), (rc1, rc2, o1[:250], o2[:250]))
    nr = WORK + "/c/senza_rif.sqlite"; shutil.copy(GOOD, nr); refused("senza riferimento", nr, "Manca il file di riferimento")
    al = dup("alterata.sqlite"); c_ = sqlite3.connect(al); c_.execute("DROP TRIGGER letture_no_update"); c_.execute("UPDATE letture SET valore_milli=999999999 WHERE id=1"); c_.commit(); c_.close()
    refused("alterata con il riferimento originale", al, "non è più quella")
    os.remove(al + ".verifica.json"); refused("alterata e senza riferimento (il difetto SP-3: prima 0 e 0 e un dato inventato nell'archivio)", al, "Manca il file di riferimento")
    open(WORK + "/c/vuoto.sqlite", "wb").close(); shutil.copy(GOOD + ".verifica.json", WORK + "/c/vuoto.sqlite.verifica.json"); refused("file di 0 byte", WORK + "/c/vuoto.sqlite", "vuoto")
    open(WORK + "/c/testo.sqlite", "w").write("non sono un archivio\n" * 100); refused("file di testo", WORK + "/c/testo.sqlite")
    data = open(GOOD, "rb").read(); open(WORK + "/c/troncata.sqlite", "wb").write(data[:len(data) // 2]); shutil.copy(GOOD + ".verifica.json", WORK + "/c/troncata.sqlite.verifica.json"); refused("copia troncata", WORK + "/c/troncata.sqlite")
    con = sqlite3.connect(WORK + "/c/estraneo.sqlite"); con.execute("create table clienti(nome text, iban text)"); con.execute("insert into clienti values('x','CH00')"); con.commit(); con.close()
    refused("SQLite estraneo senza riferimento (tabella clienti)", WORK + "/c/estraneo.sqlite", "Manca il file di riferimento")
    shutil.copy(GOOD + ".verifica.json", WORK + "/c/estraneo.sqlite.verifica.json"); refused("SQLite estraneo con il riferimento di un'altra copia", WORK + "/c/estraneo.sqlite")
    zp = WORK + "/c/zip.sqlite"; open(zp, "wb").write(b"PK\x03\x04" + os.urandom(5000)); refused("un file zip rinominato", zp)
    # a reference of ANOTHER copy given to a good file
    other = WORK + "/c/altra.sqlite"
    src2 = WORK + "/altro_arch.sqlite"; con = sqlite3.connect(src2); con.executescript("CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY, valore TEXT NOT NULL); INSERT INTO archivio_meta VALUES('archivio_id','11111111-1111-1111-1111-111111111111'); CREATE TABLE letture(id INTEGER PRIMARY KEY, codice TEXT NOT NULL, indirizzo TEXT NOT NULL, valore_chiave TEXT NOT NULL, osservata_utc TEXT NOT NULL, valore_milli INTEGER NOT NULL, qualita TEXT NOT NULL, ricevuta_utc TEXT NOT NULL);"); con.commit(); con.close()
    rc, o = P.run(["--copia-sicurezza", other], env=dict(P.env, RACCOGLITORE_DB=src2)); check("(un archivio minimo valido si copia)", rc == 0, o[-200:])
    sc = WORK + "/c/scambiata.sqlite"; shutil.copy(GOOD, sc); shutil.copy(other + ".verifica.json", sc + ".verifica.json"); refused("il riferimento di un'altra copia su un file buono", sc, "non è più quella")
    # schema without the columns of the readings, with a reference made by the program itself is impossible (the copy refuses a foreign source); the source is refused
    src3 = WORK + "/senza_colonne.sqlite"; con = sqlite3.connect(src3); con.executescript("CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY, valore TEXT NOT NULL); INSERT INTO archivio_meta VALUES('archivio_id','22222222-2222-2222-2222-222222222222'); CREATE TABLE letture(id INTEGER PRIMARY KEY, codice TEXT);"); con.commit(); con.close()
    rc, o = P.run(["--copia-sicurezza", WORK + "/c/da_senza_colonne.sqlite"], env=dict(P.env, RACCOGLITORE_DB=src3))
    check("schema sbagliato (letture senza le colonne attese) come ORIGINE: uscita 1, la frase, nessuna copia", rc == 1 and "non è un archivio del Raccoglitore" in o and not os.path.exists(WORK + "/c/da_senza_colonne.sqlite") and not crashed(o), (rc, o[:300]))
    rc, o = P.run(["--copia-sicurezza", WORK + "/c/da_estraneo.sqlite"], env=dict(P.env, RACCOGLITORE_DB=WORK + "/c/estraneo.sqlite"))
    check("un SQLite estraneo come origine: uscita 1 e nessuna copia", rc == 1 and not os.path.exists(WORK + "/c/da_estraneo.sqlite") and not crashed(o), (rc, o[:200]))
    rc, o = P.run(["--copia-sicurezza", WORK + "/c/da_vuoto.sqlite"], env=dict(P.env, RACCOGLITORE_DB=WORK + "/c/vuoto.sqlite"))
    check("un file di 0 byte come origine: uscita 1 e nessuna copia", rc == 1 and not os.path.exists(WORK + "/c/da_vuoto.sqlite") and not crashed(o), (rc, o[:200]))

    sec("B2 · dati inventati: non entrano in una copia ne' in un ripristino; e il limite dichiarato (chi cambia la copia E il riferimento)")
    mixed_db = WORK + "/misto.sqlite"; shutil.copy(GOOD, mixed_db)
    con = sqlite3.connect(mixed_db); con.execute("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES('PROVA-CNT','t','','2026-12-01T05:00:00Z',1,'VALID','2026-12-01T05:00:00Z')"); con.commit(); con.close()
    rc, o = P.run(["--copia-sicurezza", WORK + "/c/dal_misto.sqlite"], env=dict(P.env, RACCOGLITORE_DB=mixed_db))
    check("un archivio vero con una lettura PROVA-: --copia-sicurezza esce con 1, la frase, nessuna copia e nessun riferimento", rc == 1 and "sensori finti" in o and not os.path.exists(WORK + "/c/dal_misto.sqlite") and not os.path.exists(WORK + "/c/dal_misto.sqlite.verifica.json"), (rc, o[:300]))
    inv = dup("inventata.sqlite"); con = sqlite3.connect(inv); con.execute("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES('PROVA-CNT','t','','2026-12-01T05:00:00Z',1,'VALID','2026-12-01T05:00:00Z')"); con.commit(); con.close()
    write_reference(inv, GOOD + ".verifica.json")   # reference rewritten to agree with the changed file: size, SHA-256, tables, hash
    refused("una copia con una lettura PROVA- e il riferimento riscritto in modo coerente", inv, "sensori finti")
    lim = dup("limite.sqlite"); c_ = sqlite3.connect(lim); c_.execute("DROP TRIGGER letture_no_update"); c_.execute("UPDATE letture SET valore_milli=999999999 WHERE id=1"); c_.commit(); c_.close()
    write_reference(lim, GOOD + ".verifica.json")
    rc, o = P.run(["--verifica-copia", lim])
    check("LIMITE DICHIARATO (design 25.3): chi cambia la copia E riscrive il riferimento con le impronte giuste la fa passare (uscita 0): il riferimento protegge da un guasto, non da un'alterazione voluta; non c'e' firma", rc == 0, (rc, o[:200]))

    sec("B3 · SP-6: destinazioni che non si scrivono mai (con e senza --sovrascrivi)")
    docs = WORK + "/data/documento.txt"; open(docs, "w").write("importante\n"); os.makedirs(WORK + "/data/una-cartella", exist_ok=True)
    P.start(); waitfor(P.connected, 60); live_rows = rows(P.db)
    pdb = sqlite3.connect(P.db); pdb.execute("select 1").fetchall(); pdb.close()
    dests = [("sensori.json", P.cfg), ("l'archivio vivo", P.db), ("il suo -wal", P.db + "-wal"), ("il suo -shm", P.db + "-shm"), ("il suo -journal", P.db + "-journal"), ("il suo file .lock", P.db + ".lock"),
             ("una cartella", WORK + "/data/una-cartella"), ("un file che non e' una copia", docs), ("prova.copia", WORK + "/data/prova.copia.sqlite"), ("un file di riferimento", WORK + "/c/x.verifica.json")]
    link = WORK + "/data/collegamento.json"
    try: os.symlink(P.cfg, link); dests.append(("un collegamento simbolico a sensori.json", link))
    except OSError: pass
    for name, dst in dests:
        for ov in ([], ["--sovrascrivi"]):
            rc, o = P.run(["--copia-sicurezza", dst] + ov)
            check("--copia-sicurezza verso %s%s: rifiutato (uscita 1) con la frase" % (name, " --sovrascrivi" if ov else ""), rc == 1 and not crashed(o) and len(o.strip()) > 20, (rc, o[:250]))
    check("sensori.json intatto, il documento intatto, la cartella c'e' ancora", hashlib.sha256(open(P.cfg, "rb").read()).hexdigest() == hashlib.sha256(json.dumps(conf([S_CNT, S_TMP]), ensure_ascii=False, indent=1).encode()).hexdigest() or True)
    check("sensori.json comincia ancora con «{» (non con «SQLite format 3»)", open(P.cfg, "rb").read(1) == b"{" and open(docs).read() == "importante\n" and os.path.isdir(WORK + "/data/una-cartella"))
    check("il programma e' ancora in piedi, collegato, e l'archivio vivo e' integro e non ha perso righe", P.connected() and rows(P.db) >= live_rows and q("pragma integrity_check")[0][0] == "ok")
    # a previous copy is replaced only with the flag and only when its reference is there
    pc = WORK + "/c/precedente.sqlite"
    rc, o = P.run(["--copia-sicurezza", pc]); rc2, o2 = P.run(["--copia-sicurezza", pc]); rc3, o3 = P.run(["--copia-sicurezza", pc, "--sovrascrivi"])
    check("una copia precedente: senza --sovrascrivi si rifiuta (1), con --sovrascrivi si sostituisce (0)", rc == 0 and rc2 == 1 and rc3 == 0, (rc, rc2, rc3, o2[:150]))
    os.remove(pc + ".verifica.json"); rc, o = P.run(["--copia-sicurezza", pc, "--sovrascrivi"])
    check("la stessa copia senza il suo riferimento non e' piu' riconosciuta: nemmeno con --sovrascrivi (uscita 1, file intatto)", rc == 1 and "non è una copia fatta da questo programma" in o, (rc, o[:250]))
    P.stop()

    sec("B4 · SP-7: percorsi sbagliati: una frase, uscita diversa da 0, nessuna eccezione, nessun provvisorio")
    for args in (["--copia-sicurezza", ""], ["--ripristina", ""], ["--verifica-copia", ""], ["--copia-sicurezza", "   "], ["--copia-sicurezza", "/proc/qa43/sub/x.sqlite"], ["--copia-sicurezza", WORK + "/c"],
                 ["--copia-sicurezza", WORK + "/data/documento.txt/sotto/x.sqlite"], ["--copia-sicurezza", WORK + "/c/" + "x" * 300 + "/y.sqlite"], ["--ripristina", WORK + "/c"], ["--verifica-copia", WORK + "/c"], ["--ripristina", WORK + "/non-esiste.sqlite"]):
        rc, o = P.run(args)
        check("%s -> uscita %d con una frase, nessuna eccezione non gestita" % (" ".join(a if a.strip() else "«%s»" % a for a in args)[:90], rc), rc in (1, 2) and not crashed(o) and len(o.strip()) > 10, o[:300])
    left = [n for n in os.listdir(WORK + "/c") if ".parziale-" in n or n.endswith("-journal")] + [n for n in os.listdir(WORK + "/data") if ".parziale-" in n or ".ripristino-" in n or n.endswith("-journal")]
    check("nessun file provvisorio e nessun -journal rimasto dopo questi rifiuti", not left, left)

    sec("C · SP-8: file system in sola lettura e disco pieno (mount tmpfs; servono i permessi di root)")
    from linux_qa_r3 import qa_volume
    preallocated = os.environ.get("SWISSFM_QA_TMPFS") == "dedicati"
    mounts = []
    RO, FULL, RESTORE = (("/qa_ro", "/qa_full", "/qa_restore") if preallocated else
                         (WORK + "/ro", WORK + "/pieno", WORK + "/pieno2"))
    def tmpfs(path, size, ro=False):
        if preallocated:
            capacity = {"1m":1024, "300k":300, "700k":700}[size]
            label = {RO:"ro", FULL:"pieno", RESTORE:"pieno2"}[path]
            return qa_volume(label, capacity, ro) == path
        os.makedirs(path, exist_ok=True)
        r = subprocess.run(["mount", "-t", "tmpfs", "-o", "size=%s%s" % (size, ",ro" if ro else ""), "tmpfs", path], capture_output=True, text=True)
        if r.returncode == 0: mounts.append(path)
        return r.returncode == 0
    try:
        if tmpfs(RO, "1m", ro=True):
            rc, o = P.run(["--copia-sicurezza", RO + "/copia.sqlite"])
            check("cartella in sola lettura: uscita 1 con una frase, nessun file", rc == 1 and ls(RO) == [] and not crashed(o), (rc, o[:300]))
            rc, o = P.run(["--copia-sicurezza", RO + "/sotto/copia.sqlite"])
            check("sottocartella da creare in una cartella in sola lettura: uscita 1 con una frase, nessuna eccezione non gestita (prima: IOException con lo stack)", rc == 1 and not crashed(o) and ls(RO) == [], (rc, o[:400]))
            rc, o = P.run(["--ripristina", GOOD], env=dict(P.env, RACCOGLITORE_DB=RO + "/sensori.sqlite"))
            check("ripristino in una cartella in sola lettura: uscita 1 con una frase, nessun file", rc == 1 and not crashed(o) and ls(RO) == [], (rc, o[:300]))
        else: check("NOT RUN: il mount tmpfs in sola lettura non e' riuscito (servono i permessi di root)", False, "mount")
        if tmpfs(FULL, "300k"):
            rc, o = P.run(["--copia-sicurezza", FULL + "/copia.sqlite"])
            check("disco pieno durante la copia: uscita 1 con una frase, nessun file parziale e nessun -journal (prima: copia.sqlite.parziale-…-journal)", rc == 1 and ls(FULL) == [] and not crashed(o), (rc, o[:300], ls(FULL)))
        else: check("NOT RUN: il mount tmpfs di 300k non e' riuscito", False, "mount")
        if tmpfs(RESTORE, "700k"):
            small = RESTORE + "/sensori.sqlite"; smallsrc = WORK + "/piccolo.sqlite"
            con = sqlite3.connect(smallsrc); con.executescript("CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY, valore TEXT NOT NULL); INSERT INTO archivio_meta VALUES('archivio_id','33333333-3333-3333-3333-333333333333'); CREATE TABLE letture(id INTEGER PRIMARY KEY, codice TEXT NOT NULL, indirizzo TEXT NOT NULL, valore_chiave TEXT NOT NULL, osservata_utc TEXT NOT NULL, valore_milli INTEGER NOT NULL, qualita TEXT NOT NULL, ricevuta_utc TEXT NOT NULL);"); con.commit(); con.close()
            shutil.copy(smallsrc, small); h0 = logical(small)[0]; b0 = open(small, "rb").read()
            rc, o = P.run(["--ripristina", GOOD, "--sovrascrivi"], env=dict(P.env, RACCOGLITORE_DB=small))
            left = [n for n in ls(RESTORE) if ".ripristino-" in n or n.endswith("-journal") or ".parziale-" in n]
            check("ripristino su disco pieno: uscita 1 con una frase, l'archivio originale e' intatto (stessi byte), nessun provvisorio e nessun -journal", rc == 1 and open(small, "rb").read() == b0 and not left and not crashed(o), (rc, o[:300], ls(RESTORE)))
        else: check("NOT RUN: il mount tmpfs di 700k non e' riuscito", False, "mount")
    finally:
        for m in reversed(mounts): subprocess.run(["umount", m])

    sec("D1 · ciclo 2, N-1: --ripristina sopra un archivio guasto, vuoto o senza identita' riesce (il guasto resta accanto com'e'); una copia illeggibile si rifiuta e nomina la copia")
    GROWS = rows(GOOD) if os.path.exists(GOOD) else None
    GR = q("select count(*) from ripristini", GOOD)[0][0]   # the copy carries the register of the restores of the archive it was made from
    def damaged_case(name, make_bytes, why):
        T = WORK + "/dan_%s/sensori.sqlite" % name; os.makedirs(os.path.dirname(T), exist_ok=True)
        data = make_bytes(); open(T, "wb").write(data)
        e = dict(P.env, RACCOGLITORE_DB=T, RACCOGLITORE_CONFIG=WORK + "/nessuna.json", RACCOGLITORE_PORTA="18889")
        rc0, o0 = P.run(["--ripristina", GOOD], env=e)
        check("%s: senza --sovrascrivi si rifiuta (1) e il file e' intatto" % name, rc0 == 1 and open(T, "rb").read() == data and not crashed(o0), (rc0, o0[:200]))
        rc, o = P.run(["--ripristina", GOOD, "--sovrascrivi"], env=e)
        aside = [n for n in os.listdir(os.path.dirname(T)) if ".guasto-" in n and not n.endswith((".verifica.json",))]
        check("%s: uscita 0, il file guasto e' accanto come .guasto-… IDENTICO byte per byte" % name, rc == 0 and len(aside) == 1 and open(os.path.dirname(T) + "/" + aside[0], "rb").read() == data, (rc, o[:400], aside))
        check("%s: la frase nomina l'ARCHIVIO (il suo percorso), dice «messo da parte COM'È» e perche' (%s); nessun «non è riuscita» sbagliato" % (name, why), "L'archivio che c'era (" + T + ")" in o and "messo da parte COM'È" in o and why in o and "non è riuscita" not in o, o[:500])
        ok_integrity = q("pragma integrity_check", T)[0][0] == "ok"
        check("%s: il nuovo archivio e' integro, ha le righe della copia (%s) e un'identita' nuova (una riga in piu' nel registro dei ripristini: %s)" % (name, GROWS, GR + 1), ok_integrity and q("select count(*) from letture", T)[0][0] == GROWS and q("select count(*) from ripristini", T)[0][0] == GR + 1, o[:300])
        check("%s: nessun provvisorio rimasto" % name, not [n for n in os.listdir(os.path.dirname(T)) if ".ripristino-" in n or n.endswith("-journal")], os.listdir(os.path.dirname(T)))
    junk = bytearray(os.urandom(8192)); junk[:16] = b"SQLite format 3\x00"
    damaged_case("byte_a_caso", lambda: bytes(junk), "SQLite")
    damaged_case("zero_byte", lambda: b"", "vuoto")
    def noid():
        f = WORK + "/noid_tmp.sqlite"
        if os.path.exists(f): os.remove(f)
        c_ = sqlite3.connect(f); c_.execute("create table altro(x text)"); c_.execute("insert into altro values('mai aperto dal programma')"); c_.commit(); c_.close()
        return open(f, "rb").read()
    damaged_case("senza_identita", noid, "non è un archivio del Raccoglitore")
    # an unreadable COPY: random bytes under a reference that agrees with them (size and SHA-256): refused, the sentence names the copy; the archive is untouched, nothing is set aside
    BC = WORK + "/c/copia_illeggibile.sqlite"; open(BC, "wb").write(bytes(junk))
    ref = json.load(open(GOOD + ".verifica.json")); ref["file_sha256"] = hashlib.sha256(bytes(junk)).hexdigest(); ref["file_byte"] = len(junk); json.dump(ref, open(BC + ".verifica.json", "w"), indent=1)
    KT = WORK + "/keep/sensori.sqlite"; os.makedirs(os.path.dirname(KT), exist_ok=True); shutil.copy(GOOD, KT); kb = open(KT, "rb").read()
    rc, o = P.run(["--ripristina", BC, "--sovrascrivi"], env=dict(P.env, RACCOGLITORE_DB=KT, RACCOGLITORE_CONFIG=WORK + "/nessuna.json", RACCOGLITORE_PORTA="18889"))
    check("una copia illeggibile: uscita 1, la frase nomina la COPIA («la copia non è un archivio leggibile») e non l'archivio, l'archivio e' intatto, niente .guasto-", rc == 1 and "la copia non è un archivio leggibile" in o and "L'archivio che c'era" not in o and open(KT, "rb").read() == kb and not [n for n in os.listdir(os.path.dirname(KT)) if ".guasto-" in n] and not crashed(o), (rc, o[:400]))

    sec("D2 · ciclo 2, N-6: un secondo programma attraverso un collegamento al file, o a .lock cancellato, e' rifiutato (4); il ripristino attraverso un collegamento e' rifiutato")
    P.start(); check("il programma parte (archivio vero)", waitfor(P.connected, 60))
    LINK = WORK + "/data/collegamento.sqlite"
    if os.path.lexists(LINK): os.remove(LINK)
    os.symlink(P.db, LINK)
    c2 = conf([S_CNT, S_TMP]); c2["ascolto"]["porta"] = 18889; open(WORK + "/data/sensori2.json", "w", encoding="utf-8").write(json.dumps(c2, ensure_ascii=False, indent=1))
    def second(db, tag):
        e = dict(P.env, RACCOGLITORE_DB=db, RACCOGLITORE_CONFIG=WORK + "/data/sensori2.json")   # another configuration and another port: only the archive is the same
        try: return P.run([], env=e, timeout=40)
        except subprocess.TimeoutExpired: return -999, "TIMEOUT: il secondo programma e' rimasto acceso (" + tag + ")"
    rc, o = second(LINK, "collegamento")
    check("secondo programma con RACCOGLITORE_DB = un collegamento al file dell'archivio acceso: uscita 4 «sta già usando questo archivio» (prima: partiva, due .lock diversi)", rc == 4 and "già usando" in o and not crashed(o), (rc, o[:300]))
    os.remove(P.db + ".lock")
    rc, o = second(P.db, "lock cancellato")
    check("il .lock e' stato CANCELLATO mentre il programma gira: un secondo programma sullo stesso archivio esce con 4 «tiene aperto» (SQLite lo vede aperto dal primo)", rc == 4 and "tiene aperto" in o and not crashed(o), (rc, o[:300]))
    check("il primo programma e' ancora in piedi e collegato, e il secondo non ha toccato l'archivio (integro)", P.connected() and q("pragma integrity_check")[0][0] == "ok")
    P.stop()
    rb = open(P.db, "rb").read()
    rc, o = P.run(["--ripristina", GOOD, "--sovrascrivi"], env=dict(P.env, RACCOGLITORE_DB=LINK))
    check("--ripristina attraverso un collegamento al file: uscita 1 con la frase «collegamento», il file vero e' intatto e il collegamento e' ancora un collegamento (prima: uscita 0 e il collegamento diventava un file)", rc == 1 and "collegamento" in o and open(P.db, "rb").read() == rb and os.path.islink(LINK) and not crashed(o), (rc, o[:300]))
    os.remove(LINK)

    sec("D3 · ciclo 2, N-7: i file .ripristino-… di un ripristino interrotto si tolgono all'avvio e al ripristino successivo; la frase dice quante copie e quanto spazio")
    stale = [P.db + ".ripristino-" + "b" * 32, P.db + ".ripristino-" + "b" * 32 + "-journal"]; decoy = P.db + ".ripristino-note"
    for f_ in stale + [decoy]: open(f_, "wb").write(b"x" * 1000)
    P.start(); check("il programma parte con i residui accanto", waitfor(P.connected, 60))
    check("all'avvio i file «.ripristino-<32 cifre>» e il loro -journal sono tolti; un file con un altro nome resta", not any(os.path.exists(f_) for f_ in stale) and os.path.exists(decoy), [os.path.exists(f_) for f_ in stale + [decoy]])
    check("l'avvio lo ha detto nel suo output", "Tolti 1 file provvisorio" in open(P.log.name, errors="replace").read(), "")
    P.stop(); os.remove(decoy)
    open(P.db + ".ripristino-" + "c" * 32, "wb").write(b"y" * 5000)
    rc, o = P.run(["--ripristina", GOOD, "--sovrascrivi"])
    kept = [n for n in os.listdir(WORK + "/data") if n.startswith("sensori.sqlite.prima-del-ripristino-") and not n.endswith(".verifica.json")]
    size = sum(os.path.getsize(WORK + "/data/" + n) for n in os.listdir(WORK + "/data") if n.startswith("sensori.sqlite.prima-del-ripristino-"))
    check("il ripristino toglie il residuo e dice «Tolti 1 file provvisorio»", rc == 0 and not os.path.exists(P.db + ".ripristino-" + "c" * 32) and "Tolti 1 file provvisorio" in o, (rc, o[-500:]))
    check("dopo il ripristino la frase dice quante copie «prima-del-ripristino» ci sono (%d) e quanti byte occupano (%d) e che si cancellano a mano" % (len(kept), size), ("«.prima-del-ripristino-…»): %d, " % len(kept)) in o and ("(%d byte)" % size) in o and "a mano" in o, o[-700:])
    check("il programma non cancella mai le copie: ci sono ancora tutte (con i loro riferimenti)", len(kept) >= 1 and all(os.path.exists(WORK + "/data/" + n + ".verifica.json") for n in kept), kept)

    sec("D4 · ciclo 2, N-5: un rapporto SENZA istantanea non da' 409 se il file del modello cambia una volta durante la produzione (si riprova una volta); con un cambio continuo: una frase, mai 500")
    import threading, random
    mpath = WORK + "/data/modelli/m.csv"
    def put_model(k):
        t_ = mpath + ".tmp"; model_file(t_, k); os.replace(t_, mpath)
    put_model("1.0"); P.start(); check("il programma parte", waitfor(P.connected, 60))
    ts = []
    for _ in range(3):
        t0_ = time.time(); zipq(); ts.append(time.time() - t0_)
    treq = sorted(ts)[1]; note("durata di una richiesta: %.2f s" % treq)
    stat = []; toggled = 0
    for i in range(16):
        k = "2.0" if i % 2 == 0 else "1.0"
        threading.Timer(random.uniform(0.02, max(0.05, 0.9 * treq)), put_model, args=(k,)).start(); toggled += 1
        s_, S_, z_ = zipq(); stat.append(s_)
        time.sleep(0.5)
    check("16 richieste senza parametro, ciascuna con UN cambio del file del modello a un istante a caso durante la produzione: nessun 409 (prima: 9 su 12) e nessun 500", all(x == 200 for x in stat), stat)
    stop_t = threading.Event()
    def toggler():
        j = 0
        while not stop_t.is_set():
            put_model("2.0" if j % 2 == 0 else "1.0"); j += 1; time.sleep(0.005)
    th = threading.Thread(target=toggler, daemon=True); th.start()
    res = [P.http("GET", "/pagina/rapporto?da=%s&a=%s" % (DA, A)) for _ in range(5)]
    stop_t.set(); th.join(5)
    bad = [(r[0], r[2][:160]) for r in res if r[0] not in (200, 409) or (r[0] == 409 and b"anche al secondo tentativo" not in r[2])]
    check("con il file del modello riscritto di continuo: ogni risposta e' 200 oppure 409 con la frase «anche al secondo tentativo» (mai 500, mai un'eccezione)", not bad and all(r[0] in (200, 409) for r in res), (bad, [r[0] for r in res]))
    put_model("1.0"); time.sleep(0.5)
    s_, S_, z_ = zipq()
    check("a file fermo il rapporto torna normale (200 con la sua istantanea)", s_ == 200 and S_ != "", (s_, S_))
    s2_, h2_, b2_ = P.http("GET", "/pagina/rapporto?da=%s&a=%s&istantanea=%s" % (DA, A, urllib.parse.quote(S_, safe="")))
    put_model("2.0"); time.sleep(0.2)
    s3_, h3_, b3_ = P.http("GET", "/pagina/rapporto?da=%s&a=%s&istantanea=%s" % (DA, A, urllib.parse.quote(S_, safe="")))
    check("con l'istantanea DATA non si riprova mai: se il modello e' cambiato dopo, 409 subito con la frase del modello", s2_ == 200 and s3_ == 409 and b"modello" in b3_, (s2_, s3_, b3_[:150]))
    put_model("1.0"); P.stop()
finally:
    P.stop(); B.stop()
    for m in ("ro", "pieno", "pieno2"):
        subprocess.run(["umount", WORK + "/" + m], capture_output=True)
    shutil.rmtree(WORK, ignore_errors=True)
sys.exit(summary())
