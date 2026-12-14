# v0.4.43.2: the logs are written through the existing --cartella-log contract (stress_log.txt and stress_esiti.tsv, referenced by FILE NAME inside that folder: the folder can be moved); a profile above the product limit prints the marker line `LIMITE_NOTO STRESS-<n> NESSUNO <json>`.
# v0.4.43.1 (phase L) - STRESS RUN of the Raccoglitore on the real program: N simulated measuring points publish through the TEST broker (amqtt, in-process: NOT Mosquitto), profiles 10, 100, 500, 1000, 10000.
# NOT part of tools/baseline_g00.sh (separate command, minutes long):
#   python3 tools/stress_v04431.py <repository root> <empty work folder> [--evidence <file>] [--profili 10,100,500,1000,10000]
# For each profile it measures: CPU and memory (RSS, peak) of the program, rows written to SQLite (and WAL size), processing time (first message to last persisted), the time of a report (command and page),
# of a backup and of a restore, the latency of the API (p50/p95), and RECONCILES the counts: events published (acknowledged by the broker) = received = persisted + discarded (duplicates, too close, unreadable,
# repeated) + lost + still waiting. A difference that is not explained is a FAIL OF THE RECONCILIATION and is reported, never hidden.
# Bounds: each profile at most about 3 minutes (publishing stops at 100 s; the phases after it have timeouts), the whole run about 20 minutes (a profile that does not fit is NOT_RUN with the reason);
# the work folder of a profile is deleted when it ends; the evidence points to a LOG folder (--cartella-log, default <work folder>_log: stress_log.txt and stress_esiti.tsv with sha256) and its OVERALL result is NOT_RUN when a
# REQUIRED profile (10, 100, 500, 1000, 2000, 10000) was not run: the 10'000 one cannot run (the product accepts at most 2'000 sensors), so the overall result stays NOT_RUN (docs/RAPPORTO_STRESS_TEST.md); free disk space is checked first and the run stops below 5 GB. Ports 18885 (broker), 18766 (page).
# THIS DOES NOT QUALIFY THE SCALABILITY OF THE PLATFORM (gate G09): one machine, a Python test broker and Python publishers on the same two cores, no acceptance threshold. They are measurements.
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import os, sys, json, time, shutil, sqlite3, datetime, subprocess, threading, platform, re, math, statistics, signal
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from comune_v0443 import Broker, Prog, rows, waitfor, iso, UTC, logical
import stress_evidenza as se
ROOT = os.path.abspath(sys.argv[1]); WORK = os.path.abspath(sys.argv[2])
args = sys.argv[3:]
EVID = ROOT + "/evidence/stress_tests.json"; PROFILES = [10, 100, 500, 1000, 2000, 10000]
LIMITE_PRODOTTO = 2000   # v0.4.43.3: the most sensors the product accepts (one constant: the refusal logic, the marker line and the message all use it)
if "--evidence" in args: EVID = os.path.abspath(args[args.index("--evidence") + 1])
if "--profili" in args: PROFILES = [int(x) for x in args[args.index("--profili") + 1].split(",")]
# the folder of the LOGS of the evidence (stress_log.txt, stress_esiti.tsv): a NEW folder next to the work folder, never inside the repository; an existing non-empty folder is refused (nothing is overwritten)
LOGDIR = os.path.abspath(args[args.index("--cartella-log") + 1]) if "--cartella-log" in args else os.path.abspath(WORK).rstrip("/") + "_log"
if os.path.isdir(LOGDIR) and os.listdir(LOGDIR):
    print("La cartella dei log %s esiste e non e' vuota: indicarne un'altra con --cartella-log (non si sovrascrive nulla)." % LOGDIR, file=sys.stderr); sys.exit(2)
DLL = os.environ.get("SWISSFM_DLL") or ROOT + "/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll"
MQ, HP = 18885, 18766
T_START = time.time(); TOTAL_BUDGET = 20 * 60; PUB_LIMIT = 100
shutil.rmtree(WORK, ignore_errors=True); os.makedirs(WORK)
procs = []
import atexit
atexit.register(lambda: [p.kill() for p in procs if p.poll() is None])

def free_gb(path): s = os.statvfs(path); return s.f_bavail * s.f_frsize / 1e9
def pct(v, p):
    v = sorted(v); k = (len(v) - 1) * p / 100.0; f = math.floor(k); c = min(f + 1, len(v) - 1); return v[f] + (v[c] - v[f]) * (k - f)
CLK = os.sysconf("SC_CLK_TCK")
def proc_cpu(pid):
    try:
        f = open("/proc/%d/stat" % pid).read().rsplit(")", 1)[1].split(); return (int(f[11]) + int(f[12])) / CLK
    except Exception: return None
def proc_rss_kb(pid):
    try:
        for l in open("/proc/%d/status" % pid):
            if l.startswith("VmRSS:"): rss = int(l.split()[1])
            if l.startswith("VmHWM:"): hwm = int(l.split()[1])
        return rss, hwm
    except Exception: return None, None
class Sampler(threading.Thread):
    def __init__(s, pid, db): super().__init__(daemon=True); s.pid = pid; s.db = db; s.stop = False; s.samples = []; s.wal_max = 0
    def run(s):
        last_c = proc_cpu(s.pid); last_t = time.time()
        while not s.stop:
            time.sleep(0.5); c = proc_cpu(s.pid); t = time.time(); rss, hwm = proc_rss_kb(s.pid)
            if c is None or last_c is None: break
            s.samples.append(((c - last_c) / (t - last_t) * 100.0, rss, hwm)); last_c, last_t = c, t
            try: s.wal_max = max(s.wal_max, os.path.getsize(s.db + "-wal"))
            except Exception: pass
def machine():
    cpu = "?"
    try: cpu = [l.split(":", 1)[1].strip() for l in open("/proc/cpuinfo") if l.startswith("model name")][0]
    except Exception: pass
    mem = [l for l in open("/proc/meminfo") if l.startswith("MemTotal")][0].split()[1]
    dn = subprocess.run(["dotnet", "--version"], capture_output=True, text=True).stdout.strip()
    return {"piattaforma": "linux", "sistema": platform.platform(), "cpu": cpu, "core_logici": os.cpu_count(), "ram_mb": int(mem) // 1024, "python": platform.python_version(), ".net": dn,
            "disco": "root filesystem %.0f GB liberi all'inizio" % free_gb(WORK), "broker": "amqtt %s (test, in-process, Python)" % subprocess.run([sys.executable, "-c", "import amqtt;print(amqtt.__version__)"], capture_output=True, text=True).stdout.strip(),
            "avvertenza": "broker di prova, pubblicatori e programma condividono gli stessi core: i tempi sono misure di questa macchina, non qualificano la scalabilita'"}

def http(P, path, timeout=180):
    t0 = time.time(); s, h, b = P.http("GET", path, timeout=timeout); return s, time.time() - t0, b
BASE_T = (datetime.datetime.now(UTC) - datetime.timedelta(days=3)).replace(microsecond=0, second=0, minute=0)

def profile(N):
    R = {"punti": N, "passi": [], "controlli": [], "righe": []}
    def ck(name, cond, detail=""):
        R["controlli"].append((name, bool(cond))); linea = "  %s %s%s" % ("PASS" if cond else "FAIL", name, "" if cond or detail == "" else " | " + str(detail)[:600]); R["righe"].append(linea); print(linea, flush=True); return bool(cond)
    rounds = {10: 300, 100: 60, 500: 20, 1000: 10, 2000: 5, 10000: 2}.get(N, max(1, 6000 // N))
    d = WORK + "/p%d" % N; os.makedirs(d + "/data")
    sensors = [{"codice": "P%05d" % i, "nome": "Punto %d" % i, "indirizzo": "s/p%05d" % i, "valore": "v", "unita": "C", "tipo": "INSTANT", "intervallo_minimo_secondi": 1, "intervallo_atteso_secondi": 3600} for i in range(N)]
    cfg = {"punto_di_raccolta": {"indirizzo": "127.0.0.1", "porta": MQ, "utente": "", "password": "", "tls": False, "nome_cliente": "stress43"}, "ascolto": {"indirizzo": "localhost", "porta": HP, "chiave": ""}, "sensori": sensors, "stime_occupanti": []}
    json.dump(cfg, open(d + "/data/sensori.json", "w"))
    B = Broker(MQ); P = Prog(DLL, d, HP); smp = None; t_prof = time.time()
    rc0, o0 = P.run(["--controlla"])
    if rc0 != 0 and N <= LIMITE_PRODOTTO:   # a refusal below the documented limit is NOT the product limit (e.g. the program is not built): a FAIL of this profile, never «limite del prodotto».
        # v0.4.43.3: it used to `sys.exit(2)` here, which threw away the profiles already measured and wrote no evidence at all; now the profile fails, the run goes on and the evidence is written.
        shutil.rmtree(d, ignore_errors=True)
        ck("--controlla accetta una configurazione con %d sensori (sotto il limite documentato di %d): uscita %d" % (N, LIMITE_PRODOTTO, rc0), False, " ".join(o0.split())[-300:])
        return R
    if rc0 != 0:   # the product refuses a configuration of this size (LIMITE_PRODOTTO sensors at most): NOT_RUN with the sentence of the program, never a PASS
        shutil.rmtree(d, ignore_errors=True)
        print("LIMITE_NOTO STRESS-%d NESSUNO %s" % (N, json.dumps({"punti": N, "massimo_del_prodotto": LIMITE_PRODOTTO, "controlla_uscita": rc0, "eseguito": False, "nota": "limite del prodotto, non della macchina: il profilo resta NOT_RUN e non e' una prova di scala"}, separators=(",", ":"), ensure_ascii=False)), flush=True)
        return {"punti": N, "nonEseguito": "limite del prodotto, non della macchina: la configurazione con %d sensori e' rifiutata da --controlla (uscita %d): %s" % (N, rc0, " ".join(o0.split())[-160:])}
    try:
        B.start(); t0 = time.time(); up = P.start()
        if not ck("il programma parte con %d sensori (in %.1f s)" % (N, time.time() - t0), up): return R
        R["avvio_s"] = round(time.time() - t0, 1)
        conn = waitfor(P.connected, 120)
        subs = waitfor(lambda: sqlite3.connect("file:%s?mode=ro" % P.db, uri=True, timeout=30).execute("select count(*) from abbonamenti").fetchone()[0] >= N, 170, 1.0)
        R["pronto_s"] = round(time.time() - t0, 1)
        if not ck("collegato al broker e %d indirizzi sottoscritti (in %.1f s)" % (N, time.time() - t0), conn and subs): return R
        rss0 = proc_rss_kb(P.p.pid)[0]; R["rss_a_riposo_mb"] = round(rss0 / 1024, 1)
        smp = Sampler(P.p.pid, P.db); smp.start()
        # ---- publishing: 4 threads, QoS 1, each message waited for until the broker acknowledged it
        import paho.mqtt.client as mqtt
        total = N * rounds; acked = [0] * 4; failed = [0] * 4; stopf = [False]; tp0 = time.time()
        def worker(w):
            c = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2, client_id="st%d_%d" % (N, w)); c.connect("127.0.0.1", MQ); c.loop_start()
            for k in range(w, total, 4):
                if stopf[0] or time.time() - tp0 > PUB_LIMIT: break
                r, i = divmod(k, N); t = BASE_T + datetime.timedelta(seconds=60 * r)
                try:
                    info = c.publish("s/p%05d" % i, json.dumps({"v": 20 + (i + r) % 10, "ts": iso(t)}), qos=1); info.wait_for_publish(30)
                    if info.is_published(): acked[w] += 1
                    else: failed[w] += 1
                except Exception: failed[w] += 1
            c.loop_stop(); c.disconnect()
        ths = [threading.Thread(target=worker, args=(w,), daemon=True) for w in range(4)]; [t.start() for t in ths]; [t.join(PUB_LIMIT + 60) for t in ths]
        tp1 = time.time(); pub = sum(acked); R["pubblicati_confermati"] = pub; R["pubblicazione_s"] = round(tp1 - tp0, 1); R["non_confermati_dal_broker"] = sum(failed); R["previsti"] = total
        def cnt(): return (P.status() or {}).get("contatori") or {}
        def done():
            c = cnt(); return (c.get("ricevute") or 0) >= pub
        okd = waitfor(done, 90, 0.5); td = time.time(); R["elaborazione_s"] = round(td - tp0, 1)
        time.sleep(1.0); smp.stop = True; smp.join(5)
        c = cnt(); R["contatori"] = c
        db = sqlite3.connect("file:%s?mode=ro" % P.db, uri=True, timeout=60)
        letture = db.execute("select count(*) from letture").fetchone()[0]; scarti = dict(db.execute("select motivo,count(*) from scarti group by motivo").fetchall()); db.close()
        R["letture_nel_file"] = letture; R["scarti_nel_file"] = scarti; R["dimensione_file_mb"] = round(os.path.getsize(P.db) / 1e6, 2); R["wal_massimo_mb"] = round(smp.wal_max / 1e6, 2)
        sc = sum(scarti.values()); lost = c.get("perse") or 0; wait = c.get("in_attesa") or 0
        R["riconciliazione"] = {"pubblicati_confermati": pub, "ricevuti_dal_programma": c.get("ricevute"), "persistiti_letture": letture, "scartati_nel_registro": sc, "persi": lost, "in_attesa": wait,
                                "differenza_non_spiegata": pub - (letture + sc + lost + wait)}
        ck("tutti i messaggi confermati dal broker sono stati ricevuti dal programma (%d su %d)" % (c.get("ricevute") or 0, pub), okd and (c.get("ricevute") == pub), R["riconciliazione"])
        ck("RICONCILIAZIONE: pubblicati = persistiti + scartati + persi + in attesa (%d = %d + %d + %d + %d), differenza %d" % (pub, letture, sc, lost, wait, R["riconciliazione"]["differenza_non_spiegata"]), R["riconciliazione"]["differenza_non_spiegata"] == 0, R["riconciliazione"])
        ck("nessun messaggio perso ne' in attesa (perse = 0, in_attesa = 0), nessuno scartato (carico valido)", lost == 0 and wait == 0 and sc == 0, (lost, wait, scarti))
        ck("il broker ha confermato tutti i messaggi previsti (%d su %d) entro %d s" % (pub, total, PUB_LIMIT), pub == total, (pub, total, sum(failed)))
        cpu = [x[0] for x in smp.samples]; rss = [x[1] for x in smp.samples if x[1]]; hwm = max([x[2] for x in smp.samples if x[2]] or [0])
        R["cpu_percento_del_programma_durante_il_carico"] = {"media": round(statistics.mean(cpu), 1) if cpu else None, "massimo": round(max(cpu), 1) if cpu else None, "nota": "100 = un core; la macchina ha %d core" % (os.cpu_count() or 0)}
        R["rss_mb"] = {"a_riposo": R["rss_a_riposo_mb"], "massimo_campionato": round(max(rss) / 1024, 1) if rss else None, "picco_VmHWM": round(hwm / 1024, 1)}
        R["scritture_sqlite"] = {"righe_scritte": letture, "transazioni_di_scrittura_approx": c.get("scritte"), "scritte_al_secondo": round(letture / max(1e-9, td - tp0), 1)}
        # ---- API latency
        lat = {}
        da, a = iso(BASE_T - datetime.timedelta(hours=1)), iso(BASE_T + datetime.timedelta(minutes=60 * rounds + 60))
        for name, path in (("/api/stato", "/api/stato"), ("/api/letture?limite=100", "/api/letture?dopo=0&limite=100"), ("/api/analisi/copertura (1 sensore)", "/api/analisi/copertura?codice=P00000&da=%s&a=%s" % (da, a)),
                           ("/api/analisi/riepilogo", "/api/analisi/riepilogo?da=%s&a=%s" % (da, a))):
            ts = []; bad = 0; n = 30 if N < 10000 else 8
            for _ in range(n):
                s, dt, b = http(P, path, 120)
                if s != 200: bad += 1
                ts.append(dt * 1000)
            lat[name] = {"p50_ms": round(pct(ts, 50), 1), "p95_ms": round(pct(ts, 95), 1), "richieste": n, "non_200": bad}
        R["latenza_api"] = lat; ck("l'API risponde 200 a tutte le richieste di misura della latenza", all(v["non_200"] == 0 for v in lat.values()), lat)
        # ---- reports (command and page)
        giorno_da = BASE_T.strftime("%Y-%m-%d"); giorno_a = (BASE_T + datetime.timedelta(minutes=60 * rounds)).strftime("%Y-%m-%d")
        t0 = time.time(); rc, o = P.run(["--rapporto", d + "/rap", "--da", giorno_da, "--a", giorno_a], timeout=240); R["rapporto_comando_s"] = round(time.time() - t0, 1)
        ck("rapporto dal comando (uscita 0) in %.1f s" % R["rapporto_comando_s"], rc == 0, o[-300:])
        s, dt, b = http(P, "/pagina/rapporto?da=%s&a=%s" % (giorno_da, giorno_a), 240); R["rapporto_pagina_s"] = round(dt, 1); R["rapporto_pagina_zip_mb"] = round(len(b) / 1e6, 2)
        ck("rapporto dalla pagina (200) in %.1f s" % dt, s == 200, b[:200])
        shutil.rmtree(d + "/rap", ignore_errors=True)
        # ---- backup (program running) and restore (program stopped)
        t0 = time.time(); rc, o = P.run(["--copia-sicurezza", d + "/copia.sqlite"], timeout=300); R["backup_s"] = round(time.time() - t0, 1); R["backup_mb"] = round(os.path.getsize(d + "/copia.sqlite") / 1e6, 2) if os.path.exists(d + "/copia.sqlite") else None
        ck("backup con il programma acceso (uscita 0) in %.1f s" % R["backup_s"], rc == 0, o[-300:])
        t0 = time.time(); rc2, o2 = P.run(["--verifica-copia", d + "/copia.sqlite"], timeout=300); R["verifica_copia_s"] = round(time.time() - t0, 1); ck("verifica della copia (uscita 0) in %.1f s" % R["verifica_copia_s"], rc2 == 0, o2[-300:])
        P.stop()
        env2 = dict(P.env, RACCOGLITORE_DB=d + "/ripristinato.sqlite")
        t0 = time.time(); r = subprocess.run(["dotnet", DLL, "--ripristina", d + "/copia.sqlite"], env=env2, cwd=d, capture_output=True, text=True, timeout=300); R["ripristino_s"] = round(time.time() - t0, 1)
        n_rest = sqlite3.connect("file:%s?mode=ro" % (d + "/ripristinato.sqlite"), uri=True).execute("select count(*) from letture").fetchone()[0] if r.returncode == 0 else -1
        ck("ripristino (uscita 0) in %.1f s: stesse righe della copia (%d)" % (R["ripristino_s"], letture), r.returncode == 0 and n_rest == letture, (r.returncode, n_rest, (r.stdout + r.stderr)[-300:]))
    except Exception as e:
        import traceback; ck("eccezione nel profilo", False, traceback.format_exc()[-800:])
    finally:
        if smp: smp.stop = True
        P.stop(); B.stop(); shutil.rmtree(d, ignore_errors=True)
        R["secondi_totali"] = round(time.time() - t_prof, 1)
    return R

def main():
    ambiente = machine(); print("Macchina:", json.dumps(ambiente, ensure_ascii=False), flush=True)
    results = []; stopped = None
    for N in PROFILES:
        el = time.time() - T_START
        if free_gb(WORK) < 5: stopped = "spazio libero sotto 5 GB (%.1f GB): corsa fermata" % free_gb(WORK); print("STOP: " + stopped); results.append({"punti": N, "nonEseguito": stopped}); continue
        need = {10: 90, 100: 120, 500: 150, 1000: 180, 2000: 200, 10000: 10}.get(N, 180)
        if el + need > TOTAL_BUDGET: results.append({"punti": N, "nonEseguito": "non entra nei 20 minuti (trascorsi %.0f s, servono circa %d s)" % (el, need)}); print("== profilo %d: NOT_RUN (budget)" % N); continue
        print("\n== PROFILO %d punti di misura (spazio libero %.1f GB, trascorsi %.0f s)" % (N, free_gb(WORK), el), flush=True); results.append(profile(N))
    allf = [n for r in results for n, c in r.get("controlli", []) if not c]
    # ---- the evidence (schema: tools/roadmap/SCHEMA_EVIDENZE.md)
    h = subprocess.run([sys.executable, ROOT + "/tools/manifest_sorgente.py", ROOT], capture_output=True, text=True).stdout.strip()
    ev, worst = se.costruisci(results, ambiente, h, LOGDIR, "python3 tools/stress_v04431.py <radice> <cartella di lavoro> --evidence evidence/stress_tests.json", richiesti=se.PROFILI_RICHIESTI, fermato=stopped)
    os.makedirs(os.path.dirname(EVID), exist_ok=True); json.dump(ev, open(EVID, "w"), indent=1, ensure_ascii=False)
    print("\nEvidenza scritta: %s (risultato complessivo %s; i profili richiesti non eseguiti la rendono NOT_RUN); log in %s" % (EVID, worst, LOGDIR))
    print("\nTABELLA"); print("punti | pubblicati | persistiti | persi | diff | CPU media/max % | RSS max MB | elab. s | rapp. cmd s | backup s | ripr. s | API p50/p95 ms (letture)")
    for r in results:
        if "nonEseguito" in r: print("%d | NOT_RUN: %s" % (r["punti"], r["nonEseguito"])); continue
        rc = r.get("riconciliazione", {}); cp = r.get("cpu_percento_del_programma_durante_il_carico", {}); la = r.get("latenza_api", {}).get("/api/letture?limite=100", {})
        print("%d | %s | %s | %s | %s | %s/%s | %s | %s | %s | %s | %s | %s/%s" % (r["punti"], rc.get("pubblicati_confermati"), rc.get("persistiti_letture"), rc.get("persi"), rc.get("differenza_non_spiegata"), cp.get("media"), cp.get("massimo"),
              r.get("rss_mb", {}).get("picco_VmHWM"), r.get("elaborazione_s"), r.get("rapporto_comando_s"), r.get("backup_s"), r.get("ripristino_s"), la.get("p50_ms"), la.get("p95_ms")))
    print("\nTOTALE ok=%d FAIL=%d" % (sum(1 for r in results for _, c in r.get("controlli", []) if c), len(allf)))
    return 1 if allf else 0
sys.exit(main())
