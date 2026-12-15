#!/usr/bin/env python3
"""Development probe, never a gate approval: real Collector (ordinary MQTT mode) + real
Mosquitto + real faults (kill -9 under load, broker restart, locked archive, load).
Only synthetic events, in a fresh folder outside the source tree. Every expected reading
is reconciled individually; a matching count alone is never a PASS.
"""
import argparse, datetime as dt, hashlib, http.client, json, os, pathlib, random, re, shutil
import ctypes
import signal, socket, sqlite3, subprocess, sys, threading, time
from contextlib import closing
sys.dont_write_bytecode = True
import paho.mqtt.client as mqtt

TOPIC = 'swissfm/dev/qualification/temperature'
SOURCE = 'qualification-dev'
CODE = 'TEMP-DEV'
CLIENT = 'swissfm-qualification-dev'
KEY = 'dev-local-test-only-0123456789abcdef'


def require(ok, reason):
    if not ok:
        raise RuntimeError(reason)


def wait_for(fn, seconds, label):
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        try:
            if fn():
                return
        except (OSError, sqlite3.Error, http.client.HTTPException, ValueError):
            pass
        time.sleep(.2)
    raise RuntimeError('timeout: ' + label)


def free_ports():
    with socket.socket() as a, socket.socket() as b:
        a.bind(('127.0.0.1', 0)); b.bind(('127.0.0.1', 0))
        return a.getsockname()[1], b.getsockname()[1]


WINDOWS = os.name == 'nt'


class Bench:
    """One isolated broker + Collector + archive."""

    def __init__(self, root, out, persistence=False):
        self.root, self.out = root, out
        out.mkdir(parents=True)
        self.dll = root / 'src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll'
        self.mp, self.hp = free_ports()
        self.db = out / 'collector.sqlite'
        cfg = out / 'collector.json'
        cfg.write_text(json.dumps({
            'punto_di_raccolta': {'indirizzo': '127.0.0.1', 'porta': self.mp, 'utente': '', 'password': '', 'tls': False, 'nome_cliente': CLIENT},
            'ascolto': {'indirizzo': '127.0.0.1', 'porta': self.hp, 'chiave': KEY},
            'sensori': [{'codice': CODE, 'nome': 'Temperatura DEV', 'indirizzo': TOPIC, 'valore': 'value', 'unita': 'C', 'tipo': 'INSTANT', 'intervallo_minimo_secondi': 1}],
            'stime_occupanti': []}), encoding='utf-8')
        self.broker_cfg = out / 'mosquitto.conf'
        lines = [f'listener {self.mp} 127.0.0.1', 'allow_anonymous true', 'log_type all', 'max_queued_messages 0']
        if persistence:
            (out / 'broker-data').mkdir()
            # Started as root, Mosquitto switches to its own user: the folder must be writable for it.
            os.chmod(out / 'broker-data', 0o777)
            lines += ['persistence true', f'persistence_location {out.as_posix()}/broker-data/']
            if WINDOWS:
                # No graceful stop from another process on Windows: the broker saves every second and
                # stop_broker waits for a save before it ends the process.
                lines += ['autosave_interval 1']
            elif os.geteuid() == 0:
                lines += ['user root']
        else:
            lines += ['persistence false']
        self.broker_cfg.write_text('\n'.join(lines) + '\n', encoding='ascii')
        # Ordinary mode: the experimental switch must not be inherited.
        self.env = {k: v for k, v in os.environ.items() if k != 'SWISSFM_EXPERIMENTAL_DURABLE_MQTT'}
        self.env.update(RACCOGLITORE_CONFIG=str(cfg), RACCOGLITORE_DB=str(self.db), RACCOGLITORE_PORTA=str(self.hp),
                        RACCOGLITORE_SENZA_BROWSER='1', DOTNET_CLI_TELEMETRY_OPTOUT='1')
        self.broker = self.collector = None
        self.handles = []; self.broker_logs = []; self.collector_logs = []
        self.blog = None; self.kills = 0

    def get_json(self, path):
        with closing(http.client.HTTPConnection('127.0.0.1', self.hp, timeout=5)) as c:
            c.request('GET', path, headers={'X-Chiave': KEY}); r = c.getresponse()
            require(r.status == 200, 'HTTP status ' + str(r.status))
            return json.loads(r.read())

    def start_broker(self):
        self.blog = self.out / f'broker-{len(self.handles)}.log'; self.broker_logs.append(self.blog)
        f = self.blog.open('wb'); self.handles.append(f)
        self.broker = subprocess.Popen([shutil.which('mosquitto'), '-c', str(self.broker_cfg), '-v'], stdout=f, stderr=subprocess.STDOUT, cwd=self.out, stdin=subprocess.DEVNULL)

        def listening():
            require(self.broker.poll() is None, 'broker exited')
            with socket.create_connection(('127.0.0.1', self.mp), timeout=1):
                return True
        wait_for(listening, 30, 'broker listening')

    def stop_broker(self, force=False):
        if WINDOWS and not force:
            time.sleep(4)
        (self.broker.kill if force else self.broker.terminate)(); self.broker.wait(20); self.broker = None

    def subscribed(self, offset):
        require(self.collector is not None and self.collector.poll() is None, 'Collector exited')
        if b'Sending SUBACK to ' + CLIENT.encode() not in self.blog.read_bytes()[offset:]:
            return False
        return self.get_json('/api/stato')['collegamento']['stato'] == 'CONNECTED'

    def start_collector(self):
        offset = self.blog.stat().st_size
        log = self.out / f'collector-{len(self.handles)}.log'; self.collector_logs.append(log)
        f = log.open('wb'); self.handles.append(f)
        self.collector = subprocess.Popen([shutil.which('dotnet'), str(self.dll), '--senza-browser'], env=self.env, cwd=self.out, stdout=f, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL)
        wait_for(lambda: self.subscribed(offset), 120, 'Collector subscription')

    def freeze_collector(self):
        """The process stays alive with its connection open but runs no code: nothing gets acknowledged."""
        if WINDOWS:
            require(ctypes.windll.ntdll.NtSuspendProcess(ctypes.c_void_p(int(self.collector._handle))) == 0, 'NtSuspendProcess failed')
        else:
            self.collector.send_signal(signal.SIGSTOP)

    def resume_collector(self):
        if WINDOWS:
            require(ctypes.windll.ntdll.NtResumeProcess(ctypes.c_void_p(int(self.collector._handle))) == 0, 'NtResumeProcess failed')
        else:
            self.collector.send_signal(signal.SIGCONT)

    def kill_collector(self):
        self.collector.kill(); self.collector.wait(20); self.collector = None; self.kills += 1

    def send(self, payloads, pause=0.0):
        """Returns only after the broker acknowledged every message to the publisher."""
        ready = threading.Event(); accepted = []
        p = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2, protocol=mqtt.MQTTv311)
        p.on_connect = lambda client, userdata, flags, reason, properties: (accepted.append(not reason.is_failure), ready.set())
        p.connect('127.0.0.1', self.mp, keepalive=60); p.loop_start()
        try:
            require(ready.wait(15) and accepted == [True], 'publisher connection rejected')
            for payload in payloads:
                sent = p.publish(TOPIC, payload, qos=1); sent.wait_for_publish(20)
                require(sent.is_published(), 'publisher PUBACK timeout')
                if pause:
                    time.sleep(pause)
        finally:
            p.disconnect(); p.loop_stop()

    def ro(self):
        c = sqlite3.connect(self.db.as_uri() + '?mode=ro', uri=True, timeout=10)
        return c

    def count(self):
        with closing(self.ro()) as c:
            return c.execute('SELECT count(*) FROM letture').fetchone()[0]

    def reconcile(self, expected, anonymous=False):
        """expected: list of (stamp, milli). Individual comparison, both directions."""
        with closing(self.ro()) as c:
            integrity = c.execute('PRAGMA integrity_check').fetchone()[0]
            rows = [tuple(r) for r in c.execute('SELECT osservata_utc,valore_milli,indirizzo,valore_chiave,qualita,codice FROM letture ORDER BY id')]
            tables = {r[0] for r in c.execute("SELECT name FROM sqlite_master WHERE type='table'")}
            meta_rows = c.execute('SELECT count(*) FROM archivio_meta').fetchone()[0]
            receipts = quarantine = 0
            if 'consegne_mqtt' in tables:
                receipts = c.execute("SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.evento.*'").fetchone()[0]
                quarantine = c.execute("SELECT count(*) FROM consegne_mqtt WHERE chiave GLOB 'mqtt.v1.quarantena.*'").fetchone()[0]
            conflicts = c.execute('SELECT count(*) FROM conflitti_letture').fetchone()[0] if 'conflitti_letture' in tables else 0
            rejects = c.execute('SELECT count(*) FROM scarti').fetchone()[0] if 'scarti' in tables else 0
        want = {}
        for pair in expected:
            want[pair] = want.get(pair, 0) + 1
        got = {}
        for r in rows:
            got[(r[0], r[1])] = got.get((r[0], r[1]), 0) + 1
        lost = sum(max(0, n - got.get(k, 0)) for k, n in want.items())
        duplicated = sum(max(0, n - want.get(k, 0)) for k, n in got.items() if k in want)
        foreign = sum(n for k, n in got.items() if k not in want)
        bad_meta = sum(1 for r in rows if r[2:] != (TOPIC, 'value', 'VALID', CODE))
        dup_sent = sum(len(re.findall(rb'Sending PUBLISH to ' + CLIENT.encode() + rb' \(d1,', log.read_bytes())) for log in self.broker_logs)
        res = {'expected': len(expected), 'readings': len(rows), 'lost': lost, 'duplicated': duplicated, 'foreign': foreign,
               'bad_metadata': bad_meta, 'receipts': receipts, 'quarantine': quarantine, 'reading_conflicts': conflicts,
               'rejects': rejects, 'archivio_meta_rows': meta_rows, 'integrity': integrity,
               'broker_dup_redeliveries': dup_sent, 'collector_kills': self.kills}
        ok = (lost == 0 and duplicated == 0 and foreign == 0 and bad_meta == 0 and quarantine == 0 and conflicts == 0
              and rejects == 0 and integrity == 'ok' and len(rows) == len(expected) and meta_rows == 1
              and (anonymous or receipts == len(expected)))
        return ok, res

    def drain(self, n, seconds=240):
        wait_for(lambda: self.count() >= n, seconds, f'drain to {n} readings')
        time.sleep(3)  # let any late duplicate land before the comparison

    def close(self):
        for proc in (self.collector, self.broker):
            if proc is not None and proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(20)
                except subprocess.TimeoutExpired:
                    proc.kill(); proc.wait(10)
        for f in self.handles:
            f.close()


BASE = dt.datetime.now(dt.timezone.utc).replace(microsecond=0) - dt.timedelta(days=2)


def events(first, n, with_id=True):
    out = []
    for i in range(first, first + n):
        stamp = (BASE + dt.timedelta(seconds=i)).strftime('%Y-%m-%dT%H:%M:%SZ')
        val = 15 + i % 10
        body = {'ts': stamp, 'value': val}
        if with_id:
            body = {'swissfm_event_v1': {'source': SOURCE, 'id': f'event-{i:06d}'}, **body}
        out.append(((stamp, val * 1000), json.dumps(body, separators=(',', ':')).encode('ascii')))
    return out


def kills_under_load(b, batch, kills, pause, rng):
    """Publisher runs in a thread; the Collector is killed with SIGKILL while it runs."""
    err = []

    def run():
        try:
            b.send([x[1] for x in batch], pause)
        except Exception as exc:  # reported by the caller
            err.append(str(exc))
    t = threading.Thread(target=run); t.start()
    done = 0
    try:
        while done < kills and t.is_alive():
            time.sleep(rng.uniform(.4, 1.6))
            if not t.is_alive():
                break
            b.kill_collector(); done += 1
            time.sleep(rng.uniform(0, .8))
            b.start_collector()
    finally:
        t.join()   # also when the Collector does not come back: the publisher must not outlive the bench
    require(not err, 'publisher: ' + '; '.join(err))
    return done


def s1_base(b, rng):
    ev = events(1, 200); b.start_broker(); b.start_collector(); b.send([x[1] for x in ev]); b.drain(len(ev))
    return [x[0] for x in ev], {}


def s2_collector_down(b, rng):
    b.start_broker(); b.start_collector()
    first = events(1, 50); b.send([x[1] for x in first]); b.drain(50)
    b.kill_collector()
    queued = events(51, 300); b.send([x[1] for x in queued])
    b.start_collector(); b.drain(350)
    return [x[0] for x in first + queued], {}


def s3_kill_under_load(b, rng):
    b.start_broker(); b.start_collector()
    ev = events(1, 3000); done = kills_under_load(b, ev, 6, .004, rng); b.drain(len(ev))
    return [x[0] for x in ev], {'kills_during_publishing': done}


def s4_broker_restart_with_session(b, rng):
    """Collector frozen, messages in flight and queued, broker stopped and restarted from its
    persistence file, Collector resumed: the broker redelivers with DUP."""
    b.start_broker(); b.start_collector()
    first = events(1, 50); b.send([x[1] for x in first]); b.drain(50)
    b.freeze_collector()
    held = events(51, 300); b.send([x[1] for x in held])
    b.stop_broker(); b.start_broker()
    b.resume_collector()
    b.drain(350)
    after = events(351, 50); b.send([x[1] for x in after]); b.drain(400)
    return [x[0] for x in first + held + after], {}


def s5_broker_killed_session_lost(b, rng):
    b.start_broker(); b.start_collector()
    first = events(1, 100); b.send([x[1] for x in first]); b.drain(100)
    b.stop_broker(force=True)
    wait_for(lambda: b.get_json('/api/stato')['collegamento']['stato'] == 'WAITING', 90, 'broker loss observed')
    b.start_broker(); wait_for(lambda: b.subscribed(0), 120, 'automatic reconnection')
    after = events(101, 200); b.send([x[1] for x in after]); b.drain(300)
    return [x[0] for x in first + after], {}


def s6_archive_locked(b, rng):
    b.start_broker(); b.start_collector()
    first = events(1, 20); b.send([x[1] for x in first]); b.drain(20)
    lock = sqlite3.connect(str(b.db), timeout=30, isolation_level=None)
    lock.execute('BEGIN IMMEDIATE')
    try:
        held = events(21, 200); b.send([x[1] for x in held])
        time.sleep(12)
        stored_while_locked = b.count() - 20
        page = json.dumps(b.get_json('/api/stato'), ensure_ascii=False)
    finally:
        lock.execute('ROLLBACK'); lock.close()
    b.drain(220)
    log = b''.join(p.read_bytes() for p in b.collector_logs)
    return [x[0] for x in first + held], {'stored_while_locked': stored_while_locked,
                                          'log_could_not_be_stored': b'could not be stored' in log,
                                          'page_says_archive_not_writable': 'non si lascia scrivere' in page,
                                          'collector_alive': b.collector.poll() is None}


def s7_anonymous_kill_under_load(b, rng):
    """No producer identity; every payload differs (own timestamp)."""
    b.start_broker(); b.start_collector()
    ev = events(1, 2000, with_id=False); done = kills_under_load(b, ev, 5, .004, rng); b.drain(len(ev))
    return [x[0] for x in ev], {'kills_during_publishing': done, 'anonymous': True}


def s8_load(b, rng):
    b.start_broker(); b.start_collector()
    ev = events(1, 10300); t0 = time.monotonic()
    done = kills_under_load(b, ev, 3, 0, rng); b.drain(len(ev), 600)
    return [x[0] for x in ev], {'kills_during_publishing': done, 'seconds': round(time.monotonic() - t0, 1)}


SCENARIOS = [
    ('S1 consegna semplice, 200 letture con ID', s1_base, False),
    ('S2 Collector fermo (kill -9), 300 letture in coda al broker, riavvio', s2_collector_down, False),
    ('S3 kill -9 del Collector sotto carico, 3000 letture con ID', s3_kill_under_load, False),
    ('S4 riavvio del broker con sessione conservata e riconsegne DUP', s4_broker_restart_with_session, True),
    ('S5 broker ucciso, sessione persa, riconnessione automatica', s5_broker_killed_session_lost, False),
    ('S6 archivio bloccato in scrittura per 12 s', s6_archive_locked, False),
    ('S7 kill -9 sotto carico, 2000 letture senza ID (payload tutti diversi)', s7_anonymous_kill_under_load, False),
    ('S8 carico da 10300 letture con ID e kill -9', s8_load, False),
]


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--root', type=pathlib.Path, required=True, help='Sorgenti folder with a Release build')
    ap.add_argument('--out', type=pathlib.Path, required=True, help='fresh folder outside the source tree')
    ap.add_argument('--seed', type=int, default=20261215)
    ap.add_argument('--only', default='')
    a = ap.parse_args()
    root = a.root.resolve(); out = a.out.resolve()
    require(not out.exists() and root not in out.parents, 'output folder must be new and outside the sources')
    out.mkdir(parents=True)
    dll = root / 'src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll'
    report = {'kind': 'development probe, not gate evidence', 'mode': 'ordinary MQTT (no experimental switch)', 'platform': sys.platform,
              'broker': subprocess.run(['mosquitto', '-h'], capture_output=True, text=True).stdout.splitlines()[0],
              'source_tree_sha256': subprocess.check_output([sys.executable, '-B', '-I', 'tools/manifest_sorgente.py', '.'], cwd=root, text=True, timeout=60).strip(),
              'collector_dll_sha256': hashlib.sha256(dll.read_bytes()).hexdigest(), 'seed': a.seed, 'scenarios': []}
    failed = 0
    for i, (name, fn, persistence) in enumerate(SCENARIOS, 1):
        if a.only and f'S{i}' not in a.only.split(','):
            continue
        b = Bench(root, out / f's{i}', persistence); entry = {'name': name}; t0 = time.monotonic()
        try:
            expected, extra = fn(b, random.Random(a.seed + i))
            ok, res = b.reconcile(expected, anonymous=bool(extra.get('anonymous')))
            entry.update(res); entry.update(extra); entry['status'] = 'PASS' if ok else 'FAIL'
        except Exception as exc:
            entry['status'] = 'FAIL'; entry['error'] = str(exc)
            try:
                entry['readings'] = b.count()
            except Exception:
                pass
        finally:
            b.close()
        entry['elapsed_s'] = round(time.monotonic() - t0, 1)
        failed += entry['status'] != 'PASS'
        report['scenarios'].append(entry)
        print(entry['status'], name, {k: v for k, v in entry.items() if k not in ('name', 'status')}, flush=True)
        (out / 'report.json').write_text(json.dumps(report, indent=1, ensure_ascii=False), encoding='utf-8')
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
