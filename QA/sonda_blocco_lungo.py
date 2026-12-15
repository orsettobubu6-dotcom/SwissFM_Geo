#!/usr/bin/env python3
"""Development probe, never gate evidence (roadmap G02-C05: archive locked, backpressure and visible alarm).
Real Collector in ordinary MQTT mode + real Mosquitto. Another process holds a WRITE lock on the archive
(BEGIN IMMEDIATE) clearly longer than the busy timeout of the Collector, while QoS 1 readings arrive. The source asks
SQLite for 5 s (PRAGMA busy_timeout=5000 in Archivio.cs), but Microsoft.Data.Sqlite sets the busy timeout again before
each command from its «Default Timeout» (30 s; the source says so itself in Copia.cs): the probe therefore MEASURES after
how many seconds the first error appears and requires the lock to last at least twice that, and at least 90 s. Sampled once a second during the lock: readings stored, what
/api/stato says, what the Collector log says, what the broker log says (PUBLISH sent, PUBACK received, CONNECT).
  L1  readings with producer ID, lock held --hold seconds
  L2  the same without producer ID (payloads all different, with a time)
After the lock is released every reading is reconciled individually. Only synthetic events, fresh folder
outside the source tree.
"""
import argparse, hashlib, json, pathlib, random, re, sqlite3, subprocess, sys, threading, time
sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from sonda_mqtt_ordinaria_rev7 import Bench, events, require, CLIENT

BUSY_TIMEOUT_S = 5          # Sorgenti/src/SwissFm.Collector/Archivio/Archivio.cs: PRAGMA busy_timeout=5000 (what the source asks for)
DEFAULT_TIMEOUT_S = 30      # Microsoft.Data.Sqlite «Default Timeout», not set by Archivio.cs: the wait actually observed
PAGE_SENTENCE = 'non si lascia scrivere'
LOG_SENTENCE = 'could not be stored'
C = re.escape(CLIENT.encode())


def broker_counts(b, offset=0, end=None):
    """What the broker log says about the Collector's client between two byte offsets of the current log."""
    data = b.blog.read_bytes()[offset:end]
    return {'publish_sent_to_collector': len(re.findall(rb'Sending PUBLISH to ' + C + rb' \(', data)),
            'publish_sent_with_dup': len(re.findall(rb'Sending PUBLISH to ' + C + rb' \(d1,', data)),
            'puback_from_collector': len(re.findall(rb'Received PUBACK from ' + C + rb' ', data)),
            'connect_of_collector': len(re.findall(rb'New client connected from \S+ as ' + C + rb' ', data)),
            'pingreq_from_collector': len(re.findall(rb'Received PINGREQ from ' + C, data))}


def collector_log(b):
    return b''.join(p.read_bytes() for p in b.collector_logs).decode('utf-8', 'replace')


def long_lock(b, rng, hold, with_id):
    b.start_broker(); b.start_collector()
    first = events(1, 20, with_id); b.send([x[1] for x in first]); b.drain(20)
    burst = events(21, 100, with_id)                       # arrive right after the lock is taken
    trickle = events(121, hold - 10, with_id)              # one a second for the rest of the lock
    lock = sqlite3.connect(str(b.db), timeout=30, isolation_level=None)
    lock.execute('BEGIN IMMEDIATE')
    t0 = time.monotonic(); off0 = b.blog.stat().st_size; log0 = len(collector_log(b))
    err = []

    def publisher():
        try:
            b.send([x[1] for x in burst]); b.send([x[1] for x in trickle], 1.0)
        except Exception as exc:
            err.append(str(exc))
    t = threading.Thread(target=publisher); t.start()
    timeline = []; first_log = first_page = None; log_line = page_text = ''; alive_all = True; max_waiting = 0
    try:
        while time.monotonic() - t0 < hold:
            time.sleep(1)
            now = round(time.monotonic() - t0, 1)
            alive = b.collector.poll() is None; alive_all &= alive
            try:
                full = b.get_json('/api/stato'); st = dict(full['collegamento'], contatori=full.get('contatori'))
            except Exception as exc:
                st = {'stato': 'HTTP ERROR ' + str(exc), 'frase': ''}
            new_log = collector_log(b)[log0:]
            if first_log is None and LOG_SENTENCE in new_log:
                first_log = now; log_line = next(l for l in new_log.splitlines() if LOG_SENTENCE in l).strip()
            sentence = st.get('frase', '')
            if first_page is None and PAGE_SENTENCE in json.dumps(st, ensure_ascii=False):
                first_page = now; page_text = sentence or json.dumps(st, ensure_ascii=False)
            waiting = (st.get('contatori') or {}).get('in_attesa', -1); max_waiting = max(max_waiting, waiting)
            timeline.append({'t': now, 'alive': alive, 'stored': b.count() - 20, 'state': st.get('stato'), 'in_attesa': waiting})
        t.join()
        off1 = b.blog.stat().st_size
        during = broker_counts(b, off0, off1)
        stored_while_locked = b.count() - 20
        last_state = b.get_json('/api/stato')['collegamento']; counters_locked = b.get_json('/api/stato').get('contatori')
    finally:
        lock.execute('ROLLBACK'); lock.close()
        t.join()
    held = round(time.monotonic() - t0, 1)
    require(not err, 'publisher: ' + '; '.join(err))
    t1 = time.monotonic(); total = 20 + len(burst) + len(trickle)
    b.drain(total)
    drained = round(time.monotonic() - t1 - 3, 1)          # drain() sleeps 3 s after the last reading
    after = broker_counts(b, off1)
    full = b.get_json('/api/stato'); state_after = dict(full['collegamento'], contatori=full.get('contatori'))
    log_lines = sorted({re.sub(r'waiting now: \d+', 'waiting now: N', l.strip()) for l in collector_log(b)[log0:].splitlines() if LOG_SENTENCE in l})
    extra = {'anonymous': not with_id, 'busy_timeout_pragma_in_source_s': BUSY_TIMEOUT_S, 'default_timeout_of_the_sqlite_library_s': DEFAULT_TIMEOUT_S, 'lock_held_s': held,
             'sent_while_locked': len(burst) + len(trickle), 'stored_while_locked': stored_while_locked,
             'collector_alive_whole_lock': alive_all, 'broker_log_during_lock': during, 'broker_log_after_release': after,
             'log_sentence_first_seen_s': first_log, 'log_line': log_line, 'log_lines_distinct': log_lines[:5],
             'log_lines_could_not_be_stored': collector_log(b)[log0:].count(LOG_SENTENCE),
             'page_sentence_first_seen_s': first_page, 'page_sentence': page_text, 'page_max_in_attesa': max_waiting,
             'page_state_end_of_lock': last_state.get('stato'), 'page_sentence_end_of_lock': last_state.get('frase'), 'page_counters_end_of_lock': counters_locked,
             'page_sentence_after_drain': state_after.get('frase'), 'page_counters_after_drain': state_after.get('contatori'),
             'drain_after_release_s': drained, 'timeline_every_10s': timeline[9::10]}
    checks = {'alive': alive_all and b.collector.poll() is None,
              'nothing_stored_while_locked': stored_while_locked == 0,
              'no_puback_while_locked': during['puback_from_collector'] == 0,
              'log_sentence_seen': first_log is not None,
              'page_sentence_seen': first_page is not None,
              'lock_long_enough': held >= max(90, 2 * DEFAULT_TIMEOUT_S, 2 * (first_log or 0))}
    extra['checks'] = checks
    return [x[0] for x in first + burst + trickle], extra, all(checks.values())


SCENARIOS = [('L1 archivio bloccato in scrittura a lungo, letture con ID', True),
             ('L2 archivio bloccato in scrittura a lungo, letture senza ID', False)]


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--root', type=pathlib.Path, required=True, help='Sorgenti folder with a Release build')
    ap.add_argument('--out', type=pathlib.Path, required=True, help='fresh folder outside the source tree')
    ap.add_argument('--seed', type=int, default=20261215)
    ap.add_argument('--hold', type=int, default=120, help='seconds the write lock is held (at least 90)')
    a = ap.parse_args()
    root = a.root.resolve(); out = a.out.resolve()
    require(not out.exists() and root not in out.parents, 'output folder must be new and outside the sources')
    require(a.hold >= 90, '--hold must be at least 90')
    out.mkdir(parents=True)
    dll = root / 'src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll'
    report = {'kind': 'development probe, not gate evidence', 'probe': 'long archive write lock', 'mode': 'ordinary MQTT (no experimental switch)',
              'platform': sys.platform,
              'broker': subprocess.run(['mosquitto', '-h'], capture_output=True, text=True).stdout.splitlines()[0],
              'source_tree_sha256': subprocess.check_output([sys.executable, '-B', '-I', 'tools/manifest_sorgente.py', '.'], cwd=root, text=True, timeout=60).strip().splitlines()[-1],
              'collector_dll_sha256': hashlib.sha256(dll.read_bytes()).hexdigest(), 'seed': a.seed, 'scenarios': []}
    failed = 0
    for i, (name, with_id) in enumerate(SCENARIOS, 1):
        b = Bench(root, out / f'l{i}'); entry = {'name': name}; t0 = time.monotonic()
        try:
            expected, extra, checks_ok = long_lock(b, random.Random(a.seed + i), a.hold, with_id)
            ok, res = b.reconcile(expected, anonymous=not with_id)
            entry.update(res); entry.update(extra); entry['reconciled'] = ok
            entry['status'] = 'PASS' if ok and checks_ok else 'FAIL'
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
        print(entry['status'], name, {k: v for k, v in entry.items() if k not in ('name', 'status', 'timeline_every_10s')}, flush=True)
        (out / 'report.json').write_text(json.dumps(report, indent=1, ensure_ascii=False), encoding='utf-8')
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
