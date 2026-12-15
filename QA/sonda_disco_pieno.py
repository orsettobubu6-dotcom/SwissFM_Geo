#!/usr/bin/env python3
"""Development probe, never gate evidence (roadmap G02-C05: disk full, backpressure and visible alarm).
Real Collector in ordinary MQTT mode + real Mosquitto, and a REAL full disk: the archive lives on a small
dedicated filesystem (tmpfs mounted by the probe, Linux, root) that a ballast file fills to the last byte.
Configuration, logs and the broker stay outside it. While the disk is full QoS 1 readings arrive.
  D1  disk full, readings with producer ID, at least --full seconds; space freed, Collector never restarted
  D2  the same, but the Collector is killed (SIGKILL) while the disk is full and started after space is freed
  D3  as D1 without producer ID (payloads all different, with a time)
Sampled once a second while the disk is full: Collector alive, readings stored, free bytes, what /api/stato
says, what the Collector log says, what the broker log says (PUBLISH sent to the Collector, PUBACK received).
After the space is freed every reading is reconciled individually and the archive is checked (integrity_check).
Only synthetic events, fresh folder outside the source tree. The mount is removed in a finally block.
"""
import argparse, errno, hashlib, json, os, pathlib, random, re, sqlite3, subprocess, sys, threading, time
from contextlib import closing
sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from sonda_mqtt_ordinaria_rev7 import Bench, events, require, CLIENT

C = re.escape(CLIENT.encode())
PAGE_WORDS = ('non si lascia scrivere', 'disco', 'spazio', 'pieno')
LOG_WORDS = ('could not be stored', 'SQLite 13', 'disk', 'full', 'No space')
PRELOAD = 300


def mount(folder, megabytes):
    folder.mkdir(parents=True)
    r = subprocess.run(['mount', '-t', 'tmpfs', '-o', f'size={megabytes}m,mode=0777', 'tmpfs', str(folder)], capture_output=True, text=True)
    require(r.returncode == 0, 'tmpfs could not be mounted (root on Linux is needed): ' + r.stderr.strip())


def unmount(folder):
    if subprocess.run(['mountpoint', '-q', str(folder)]).returncode != 0:
        return 'not mounted'
    for args in (['umount', str(folder)], ['umount', '-l', str(folder)]):
        if subprocess.run(args, capture_output=True).returncode == 0:
            return ' '.join(args[:-1])
        time.sleep(1)
    return 'STILL MOUNTED'


def free_bytes(folder):
    s = os.statvfs(folder); return s.f_bavail * s.f_frsize


def fill(folder):
    """Writes a ballast file until the filesystem refuses one more byte. Returns the ballast size."""
    path = folder / 'ballast.bin'; size = 0
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_APPEND, 0o644)
    try:
        for chunk in (1 << 20, 1 << 12, 1):
            block = b'\0' * chunk
            while True:
                try:
                    n = os.write(fd, block)
                except OSError as exc:
                    require(exc.errno == errno.ENOSPC, f'unexpected error while filling: {exc}')
                    break
                size += n
                if n < chunk:
                    break
        os.fsync(fd)
    finally:
        os.close(fd)
    return path, size


def broker_counts(b, logs_from, offset):
    """What the broker logs say about the Collector's client from (index of the log, byte offset) on."""
    data = b''.join(p.read_bytes()[offset if i == logs_from else 0:] for i, p in enumerate(b.broker_logs) if i >= logs_from)
    return {'publish_sent_to_collector': len(re.findall(rb'Sending PUBLISH to ' + C + rb' \(', data)),
            'publish_sent_with_dup': len(re.findall(rb'Sending PUBLISH to ' + C + rb' \(d1,', data)),
            'puback_from_collector': len(re.findall(rb'Received PUBACK from ' + C + rb' ', data)),
            'connect_of_collector': len(re.findall(rb'New client connected from \S+ as ' + C + rb' ', data))}


def collector_log(b):
    return b''.join(p.read_bytes() for p in b.collector_logs).decode('utf-8', 'replace')


def normal(line):
    return re.sub(r'waiting now: \d+', 'waiting now: N', re.sub(r'^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d ', '', line.strip()))


def full_disk(b, disk, rng, seconds, with_id, kill, burst_n):
    b.start_broker(); b.start_collector()
    first = events(1, PRELOAD, with_id); b.send([x[1] for x in first]); b.drain(PRELOAD)
    sizes_before = {p.name: p.stat().st_size for p in sorted(disk.iterdir())}
    ballast, ballast_size = fill(disk)
    free_full = free_bytes(disk)
    require(free_full == 0, f'the filesystem is not full after the ballast: {free_full} bytes free')
    burst = events(PRELOAD + 1, burst_n, with_id)                      # arrive at once on the full disk
    trickle = events(PRELOAD + burst_n + 1, seconds - 8, with_id)      # then one a second
    t0 = time.monotonic(); off0 = b.blog.stat().st_size; log0 = len(collector_log(b)); err = []

    def publisher():
        try:
            b.send([x[1] for x in burst]); b.send([x[1] for x in trickle], 1.0)
        except Exception as exc:
            err.append(str(exc))
    t = threading.Thread(target=publisher); t.start()
    timeline = []; first_log = first_page = None; page_text = ''; alive_all = True; http_errors = 0; sentences = {}
    try:
        while time.monotonic() - t0 < seconds or t.is_alive():
            time.sleep(1)
            now = round(time.monotonic() - t0, 1)
            alive = b.collector.poll() is None; alive_all &= alive
            try:
                full = b.get_json('/api/stato'); st = full['collegamento']; waiting = (full.get('contatori') or {}).get('in_attesa')
                text = json.dumps(full, ensure_ascii=False)
            except Exception as exc:
                http_errors += 1; st = {'stato': 'HTTP ERROR ' + str(exc)[:80], 'frase': ''}; waiting = None; text = ''
            frase = re.sub(r'\d[\d’]*', 'N', st.get('frase', '')); sentences[frase] = sentences.get(frase, 0) + 1
            if first_page is None and any(w in text.lower() for w in PAGE_WORDS[:1]):
                first_page = now; page_text = st.get('frase', '')
            if first_log is None and LOG_WORDS[0] in collector_log(b)[log0:]:
                first_log = now
            timeline.append({'t': now, 'alive': alive, 'stored': b.count() - PRELOAD, 'free_bytes': free_bytes(disk), 'state': st.get('stato'), 'in_attesa': waiting})
        t.join()
        during = broker_counts(b, len(b.broker_logs) - 1, off0)       # broker first, archive second: stored can only be ahead
        stored_while_full = b.count() - PRELOAD
        full = None
        try:
            full = b.get_json('/api/stato')
        except Exception:
            pass
        sizes_full = {p.name: p.stat().st_size for p in sorted(disk.iterdir())}
        max_free = max(x['free_bytes'] for x in timeline)
        killed_while_full = False
        if kill:
            b.kill_collector(); killed_while_full = True
    finally:
        t.join()
        ballast.unlink(missing_ok=True)                               # space is freed here, whatever happened
    t_free = time.monotonic(); full_for = round(t_free - t0, 1)
    require(not err, 'publisher: ' + '; '.join(err))
    integrity_before_restart = None
    if kill:
        with closing(sqlite3.connect(str(b.db), timeout=30)) as c:    # read-write: a WAL archive left by a killed process needs recovery
            integrity_before_restart = c.execute('PRAGMA integrity_check').fetchone()[0]
        b.start_collector()
    total = PRELOAD + len(burst) + len(trickle)
    end = time.monotonic() + 300
    while b.count() < total and time.monotonic() < end:
        time.sleep(.2)
    drained = round(time.monotonic() - t_free, 1) if b.count() >= total else None
    time.sleep(3)                                                     # let any late duplicate land before the comparison
    after_status = b.get_json('/api/stato') if b.collector is not None and b.collector.poll() is None else None
    new_log = collector_log(b)[log0:]
    log_lines = {}
    for l in new_log.splitlines():
        if any(w in l for w in LOG_WORDS) or ' fail: ' in l or ' crit: ' in l:
            log_lines[normal(l)] = log_lines.get(normal(l), 0) + 1
    page_all = json.dumps(full, ensure_ascii=False) if full else ''
    words_found = [w for w in PAGE_WORDS if w in page_all.lower()]
    extra = {'anonymous': not with_id, 'mechanism': 'tmpfs mounted by the probe, filled by a ballast file until ENOSPC',
             'filesystem_bytes': os.statvfs(disk).f_blocks * os.statvfs(disk).f_frsize, 'ballast_bytes': ballast_size,
             'free_bytes_when_full': free_full, 'max_free_bytes_seen_while_full': max_free, 'disk_full_for_s': full_for,
             'files_on_disk_before_fill': sizes_before, 'files_on_disk_end_of_full': sizes_full,
             'sent_while_full': len(burst) + len(trickle), 'stored_while_full': stored_while_full,
             'not_stored_while_full': len(burst) + len(trickle) - stored_while_full,
             'broker_log_while_full': during,
             'acknowledged_but_not_stored_while_full': max(0, during['puback_from_collector'] - stored_while_full),
             'collector_alive_whole_full_disk': alive_all, 'status_http_errors_while_full': http_errors,
             'killed_while_full': killed_while_full, 'integrity_after_full_before_restart': integrity_before_restart,
             'log_sentence_first_seen_s': first_log, 'log_lines': log_lines,
             'page_sentence_first_seen_s': first_page, 'page_sentence': page_text,
             'page_sentences_seen_while_full': sentences, 'page_words_found_end_of_full': words_found,
             'page_counters_end_of_full': (full or {}).get('contatori'),
             'page_sentence_after_drain': (after_status or {}).get('collegamento', {}).get('frase'),
             'page_counters_after_drain': (after_status or {}).get('contatori'),
             'drain_after_space_freed_s': drained, 'timeline_every_5s': timeline[4::5]}
    checks = {'alive': alive_all and b.collector is not None and b.collector.poll() is None,
              'writes_really_failed': stored_while_full < len(burst) + len(trickle) and first_log is not None,
              'nothing_acknowledged_that_was_not_stored': during['puback_from_collector'] <= stored_while_full,
              'alarm_in_log': first_log is not None,
              'alarm_on_status_page': first_page is not None,
              'full_long_enough': full_for >= 30,
              'backlog_drained': drained is not None,
              'archive_intact_before_restart': integrity_before_restart in (None, 'ok')}
    extra['checks'] = checks
    return [x[0] for x in first + burst + trickle], extra, all(checks.values())


SCENARIOS = [('D1 disco pieno vero, letture con ID, spazio liberato senza riavvio', True, False),
             ('D2 disco pieno vero, letture con ID, kill -9 a disco pieno, riavvio dopo lo spazio liberato', True, True),
             ('D3 disco pieno vero, letture senza ID, spazio liberato senza riavvio', False, False)]


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--root', type=pathlib.Path, required=True, help='Sorgenti folder with a Release build')
    ap.add_argument('--out', type=pathlib.Path, required=True, help='fresh folder outside the source tree')
    ap.add_argument('--seed', type=int, default=20261215)
    ap.add_argument('--full', type=int, default=40, help='seconds the disk stays full (at least 30)')
    ap.add_argument('--megabytes', type=int, default=16, help='size of the dedicated filesystem')
    ap.add_argument('--burst', type=int, default=1500, help='readings sent at once on the full disk')
    ap.add_argument('--only', default='')
    a = ap.parse_args()
    root = a.root.resolve(); out = a.out.resolve()
    require(not out.exists() and root not in out.parents, 'output folder must be new and outside the sources')
    require(a.full >= 30, '--full must be at least 30')
    require(sys.platform == 'linux' and os.geteuid() == 0, 'this probe mounts a tmpfs: Linux and root are needed')
    out.mkdir(parents=True)
    dll = root / 'src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll'
    report = {'kind': 'development probe, not gate evidence', 'probe': 'real full disk under the archive', 'mode': 'ordinary MQTT (no experimental switch)',
              'platform': sys.platform,
              'broker': subprocess.run(['mosquitto', '-h'], capture_output=True, text=True).stdout.splitlines()[0],
              'source_tree_sha256': subprocess.check_output([sys.executable, '-B', '-I', 'tools/manifest_sorgente.py', '.'], cwd=root, text=True, timeout=60).strip().splitlines()[-1],
              'collector_dll_sha256': hashlib.sha256(dll.read_bytes()).hexdigest(), 'seed': a.seed, 'scenarios': []}
    failed = 0
    for i, (name, with_id, kill) in enumerate(SCENARIOS, 1):
        if a.only and f'D{i}' not in a.only.split(','):
            continue
        b = Bench(root, out / f'd{i}'); entry = {'name': name}; t0 = time.monotonic()
        disk = b.out / 'disk'
        try:
            mount(disk, a.megabytes)
            b.db = disk / 'collector.sqlite'; b.env['RACCOGLITORE_DB'] = str(b.db)   # only the archive lives on the small filesystem
            expected, extra, checks_ok = full_disk(b, disk, random.Random(a.seed + i), a.full, with_id, kill, a.burst)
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
            entry['unmount'] = unmount(disk)
        entry['elapsed_s'] = round(time.monotonic() - t0, 1)
        failed += entry['status'] != 'PASS'
        report['scenarios'].append(entry)
        print(entry['status'], name, {k: v for k, v in entry.items() if k not in ('name', 'status', 'timeline_every_5s')}, flush=True)
        (out / 'report.json').write_text(json.dumps(report, indent=1, ensure_ascii=False), encoding='utf-8')
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
