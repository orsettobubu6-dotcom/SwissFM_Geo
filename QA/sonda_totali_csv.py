#!/usr/bin/env python3
"""Development probe, never gate evidence (roadmap G00-C05: reproduce or isolate the totali.csv intermittence
with a fixed snapshot).
History: in v0.4.41 the report zip from the page and the files written by the command differed now and then in
totali.csv when readings arrived in between; since v0.4.43 a report has ONE snapshot («# Istantanea» line,
header X-Istantanea) and --istantanea / ?istantanea= are meant to give the same report again, byte for byte.
Here: real Collector + real Mosquitto, a period that is still running (it ends today), and a publisher thread
that sends readings DURING THE WHOLE TEST (a counter, two instant sensors with the time of now, and one instant
sensor whose readings arrive late with a time in the past days of the period).
  A  --fixed iterations: zip from the page; the command with the SAME snapshot (program running, readings
     arriving); the page again with ?istantanea=. Every file is compared byte for byte.
  B  --control iterations WITHOUT passing the snapshot: how often the files differ, and where (shows that the
     probe can see the phenomenon).
  C  --reject iterations: an unreadable message is sent between the zip and the command; the product is
     allowed to refuse the snapshot with a sentence; a silent difference is not allowed.
Only synthetic readings, fresh folder outside the source tree.
"""
import argparse, datetime as dt, hashlib, http.client, io, json, pathlib, re, shutil, subprocess, sys, threading, time, urllib.parse, zipfile
from contextlib import closing
from zoneinfo import ZoneInfo
sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import paho.mqtt.client as mqtt
from sonda_mqtt_ordinaria_rev7 import Bench, require, CLIENT

UTC = dt.timezone.utc; ZH = ZoneInfo('Europe/Zurich')
T_CNT, T_TEMP, T_CO2, T_LATE = 'swissfm/dev/totali/cnt', 'swissfm/dev/totali/temp', 'swissfm/dev/totali/co2', 'swissfm/dev/totali/late'
INSTANT_LINES = ('# Prodotto il', '# Istantanea:', "# Identità dell'istantanea")


def iso(t):
    return t.astimezone(UTC).strftime('%Y-%m-%dT%H:%M:%SZ')


def sensors():
    def s(code, name, topic, unit, kind, extra=None):
        d = {'codice': code, 'nome': name, 'indirizzo': topic, 'valore': 'v', 'unita': unit, 'tipo': kind,
             'intervallo_minimo_secondi': 1, 'intervallo_atteso_secondi': 600}
        d.update(extra or {}); return d
    return [s('CNT', 'Contatore di energia DEV', T_CNT, 'kWh', 'CUMULATIVE'),
            s('TEMP', 'Temperatura DEV', T_TEMP, 'C', 'INSTANT'),
            s('CO2', 'CO2 DEV', T_CO2, 'ppm', 'INSTANT', {'soglie': [{'codice': 'CO2-1000', 'nome': 'CO2 sopra 1000 ppm', 'confronto': 'sopra', 'valore': 1000, 'durata_minima_minuti': 10}]}),
            s('LATE', 'Sensore in ritardo DEV', T_LATE, 'C', 'INSTANT')]


class Feed:
    """Publishes readings for the whole test. The counter value only grows."""

    def __init__(self, port, start_counter):
        self.port = port; self.counter = start_counter; self.stop = threading.Event(); self.sent = 0; self.err = []
        self.thread = threading.Thread(target=self.run, daemon=True)

    def run(self):
        try:
            p = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2, protocol=mqtt.MQTTv311)
            p.connect('127.0.0.1', self.port, keepalive=60); p.loop_start()
            n = 0
            while not self.stop.is_set():
                now = dt.datetime.now(UTC); n += 1
                self.counter += 0.01
                msgs = [(T_CNT, {'v': round(self.counter, 2), 'ts': iso(now)}),
                        (T_TEMP, {'v': 20 + (n % 50) / 10, 'ts': iso(now)}),
                        (T_CO2, {'v': 600 + (n * 37) % 900, 'ts': iso(now)}),
                        # late arrival: a time spread over the last two days, never twice the same second
                        (T_LATE, {'v': 10 + n % 7, 'ts': iso(now - dt.timedelta(seconds=60 + (n * 7919) % 170000))})]
                for topic, body in msgs:
                    p.publish(topic, json.dumps(body), qos=1).wait_for_publish(20); self.sent += 1
                self.stop.wait(1.05)
            p.disconnect(); p.loop_stop()
        except Exception as exc:
            self.err.append(repr(exc))


def publish(port, msgs):
    p = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2, protocol=mqtt.MQTTv311)
    p.connect('127.0.0.1', port, keepalive=60); p.loop_start()
    for topic, payload in msgs:
        p.publish(topic, payload, qos=1).wait_for_publish(30)
    p.disconnect(); p.loop_stop()


def rejects(b):
    with closing(b.ro()) as c:
        return c.execute('SELECT count(*) FROM scarti').fetchone()[0]


def page_zip(b, da, a, snapshot=None):
    q = {'da': da, 'a': a}
    if snapshot is not None:
        q['istantanea'] = snapshot
    with closing(http.client.HTTPConnection('127.0.0.1', b.hp, timeout=120)) as c:
        c.request('GET', '/pagina/rapporto?' + urllib.parse.urlencode(q)); r = c.getresponse(); body = r.read()
        return r.status, r.getheader('X-Istantanea', ''), body


def unzip(body):
    z = zipfile.ZipFile(io.BytesIO(body))
    return {n: z.read(n) for n in z.namelist()}


def command(b, folder, da, a, snapshot=None):
    args = ['--rapporto', str(folder), '--da', da, '--a', a] + (['--istantanea', snapshot] if snapshot is not None else [])
    r = subprocess.run([shutil.which('dotnet'), str(b.dll), *args], env=b.env, cwd=b.out, capture_output=True, encoding='utf-8', errors='replace', timeout=300)
    files = {p.name: p.read_bytes() for p in sorted(folder.iterdir())} if folder.is_dir() else {}
    return r.returncode, (r.stdout + r.stderr).strip(), files


def differing(x, y):
    """Names of the files that are not byte-equal (a missing file counts)."""
    return sorted(n for n in set(x) | set(y) if x.get(n) != y.get(n))


def data_lines(raw):
    """A CSV without the three note lines that carry the instant of each report."""
    return [l for l in raw.decode('utf-8', 'replace').split('\n') if not l.startswith(INSTANT_LINES)]


def line_diff(x, y, limit=6):
    lx, ly = x.decode('utf-8', 'replace').split('\n'), y.decode('utf-8', 'replace').split('\n')
    out = [{'line': i + 1, 'page': p, 'command': c} for i, (p, c) in enumerate(zip(lx, ly)) if p != c]
    if len(lx) != len(ly):
        out.append({'line_count_page': len(lx), 'line_count_command': len(ly)})
    return out[:limit]


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--root', type=pathlib.Path, required=True, help='Sorgenti folder with a Release build')
    ap.add_argument('--out', type=pathlib.Path, required=True, help='fresh folder outside the source tree')
    ap.add_argument('--seed', type=int, default=20261215)
    ap.add_argument('--fixed', type=int, default=60)
    ap.add_argument('--control', type=int, default=20)
    ap.add_argument('--reject', type=int, default=10)
    a = ap.parse_args()
    root = a.root.resolve(); out = a.out.resolve()
    require(not out.exists() and root not in out.parents, 'output folder must be new and outside the sources')
    require(a.fixed >= 1 and a.control >= 0 and a.reject >= 0, 'bad iteration counts')
    out.mkdir(parents=True)
    dll = root / 'src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll'
    report = {'kind': 'development probe, not gate evidence', 'probe': 'totali.csv with a fixed snapshot, readings arriving all the time',
              'mode': 'ordinary MQTT (no experimental switch)', 'platform': sys.platform,
              'broker': subprocess.run(['mosquitto', '-h'], capture_output=True, text=True).stdout.splitlines()[0],
              'source_tree_sha256': subprocess.check_output([sys.executable, '-B', '-I', 'tools/manifest_sorgente.py', '.'], cwd=root, text=True, timeout=60).strip().splitlines()[-1],
              'collector_dll_sha256': hashlib.sha256(dll.read_bytes()).hexdigest(), 'seed': a.seed, 'scenarios': []}
    b = Bench(root, out / 'bench')
    cfg = json.loads((b.out / 'collector.json').read_text(encoding='utf-8')); cfg['sensori'] = sensors()
    (b.out / 'collector.json').write_text(json.dumps(cfg), encoding='utf-8')
    work = out / 'reports'; work.mkdir(); saved = out / 'differences'; saved.mkdir()
    today = dt.datetime.now(ZH).date(); da = (today - dt.timedelta(days=3)).isoformat(); to = today.isoformat()
    report['period'] = {'da': da, 'a': to, 'note': 'ends today: the day and the month are still running'}
    feed = None; failed = 0

    def scenario(name, ok, measures):
        nonlocal failed
        failed += not ok
        report['scenarios'].append({'name': name, 'status': 'PASS' if ok else 'FAIL', **measures})
        print('PASS' if ok else 'FAIL', name, measures, flush=True)
        (out / 'report.json').write_text(json.dumps(report, indent=1, ensure_ascii=False), encoding='utf-8')

    def keep(tag, name, page, cmd):
        (saved / f'{tag}_{name}.page').write_bytes(page or b''); (saved / f'{tag}_{name}.command').write_bytes(cmd or b'')

    try:
        b.start_broker(); b.start_collector()
        # history: three days back, one reading every 10 minutes, in time order (a counter needs it)
        now = dt.datetime.now(UTC).replace(microsecond=0); t = now - dt.timedelta(days=3, hours=2); hist = []; counter = 1000.0; k = 0
        while t < now - dt.timedelta(minutes=10):
            k += 1; counter += 0.5 + (k % 5) / 10
            hist += [(T_CNT, json.dumps({'v': round(counter, 2), 'ts': iso(t)})), (T_TEMP, json.dumps({'v': 19 + (k % 40) / 10, 'ts': iso(t)})),
                     (T_CO2, json.dumps({'v': 500 + (k * 53) % 1100, 'ts': iso(t)}))]
            t += dt.timedelta(minutes=10)
        publish(b.mp, hist)
        end = time.monotonic() + 120
        while b.count() < len(hist) and time.monotonic() < end:
            time.sleep(.5)
        require(b.count() == len(hist), f'history not stored: {b.count()} of {len(hist)}')
        feed = Feed(b.mp, counter); feed.thread.start(); time.sleep(3)

        # ---- A · fixed snapshot ----
        same_cmd = diff_cmd = same_page = diff_page = refused = 0; refusals = {}; diffs = []; files_seen = set()
        grew = []; totali_same = totali_diff = 0; t0 = time.monotonic()
        for i in range(1, a.fixed + 1):
            n0 = b.count()
            st, snap, body = page_zip(b, da, to)
            require(st == 200 and snap, f'page report: HTTP {st} {body[:300]!r}')
            z = unzip(body); files_seen |= set(z)
            require('totali.csv' in z and 'istantanea.json' in z, f'unexpected zip content: {sorted(z)}')
            require(all(('# Istantanea: ' + snap) in z[n].decode('utf-8') for n in z if n.endswith('.csv')), 'a file of the zip does not carry the snapshot of the header')
            time.sleep(1.2)                                     # let readings arrive between the two reports
            folder = work / f'a{i:03d}'
            rc, text, files = command(b, folder, da, to, snap)
            n1 = b.count(); grew.append(n1 - n0)
            if rc != 0:
                refused += 1; key = f'exit {rc}: ' + re.sub(r'\d', 'N', text[-300:]); refusals[key] = refusals.get(key, 0) + 1
            else:
                d = differing(z, files)
                if d:
                    diff_cmd += 1
                    for n in d:
                        keep(f'a{i:03d}', n, z.get(n), files.get(n))
                    diffs.append({'iteration': i, 'snapshot': snap, 'files': d, 'lines': {n: line_diff(z.get(n, b''), files.get(n, b'')) for n in d}})
                else:
                    same_cmd += 1
                if z['totali.csv'] == files.get('totali.csv'):
                    totali_same += 1
                else:
                    totali_diff += 1
            st2, snap2, body2 = page_zip(b, da, to, snap)
            if st2 != 200:
                key = f'page HTTP {st2}: ' + re.sub(r'\d', 'N', body2.decode('utf-8', 'replace')[-300:]); refusals[key] = refusals.get(key, 0) + 1
            else:
                d2 = differing(z, unzip(body2))
                if d2 or snap2 != snap:
                    diff_page += 1; z2 = unzip(body2)
                    for n in d2:
                        keep(f'a{i:03d}_pagina2', n, z.get(n), z2.get(n))
                    diffs.append({'iteration': i, 'snapshot': snap, 'page_again_files': d2, 'lines': {n: line_diff(z.get(n, b''), z2.get(n, b'')) for n in d2}})
                else:
                    same_page += 1
            shutil.rmtree(folder, ignore_errors=True)
        scenario(f'A istantanea fissata: zip della pagina contro comando e contro pagina, {a.fixed} giri',
                 diff_cmd == 0 and diff_page == 0 and same_cmd + refused == a.fixed and min(grew) > 0,
                 {'iterations': a.fixed, 'command_identical': same_cmd, 'command_different': diff_cmd, 'command_refused': refused,
                  'totali_csv_identical': totali_same, 'totali_csv_different': totali_diff,
                  'page_again_identical': same_page, 'page_again_different': diff_page, 'refusals': refusals,
                  'files_compared': sorted(files_seen), 'readings_arrived_between_zip_and_command_min': min(grew), 'readings_arrived_between_zip_and_command_max': max(grew),
                  'differences': diffs[:10], 'seconds': round(time.monotonic() - t0, 1)})

        # ---- B · control: no snapshot passed ----
        if a.control:
            any_byte = data_diff_iter = 0; per_file_bytes = {}; per_file_data = {}; example = None; grew = []
            for i in range(1, a.control + 1):
                n0 = b.count()
                st, snap, body = page_zip(b, da, to); require(st == 200, f'page report: HTTP {st}')
                z = unzip(body); time.sleep(1.2)
                folder = work / f'b{i:03d}'
                rc, text, files = command(b, folder, da, to)
                require(rc == 0, f'command without snapshot: exit {rc}: {text[-300:]}')
                grew.append(b.count() - n0)
                d = differing(z, files); any_byte += bool(d); dd = []
                for n in d:
                    per_file_bytes[n] = per_file_bytes.get(n, 0) + 1
                    if n.endswith('.csv') and data_lines(z.get(n, b'')) != data_lines(files.get(n, b'')):
                        per_file_data[n] = per_file_data.get(n, 0) + 1; dd.append(n)
                data_diff_iter += bool(dd)
                if example is None and 'totali.csv' in dd:
                    lx, ly = data_lines(z['totali.csv']), data_lines(files['totali.csv'])
                    example = {'iteration': i, 'file': 'totali.csv', 'lines': [{'page': p, 'command': c} for p, c in zip(lx, ly) if p != c][:4]}
                    keep(f'b{i:03d}_controllo', 'totali.csv', z['totali.csv'], files['totali.csv'])
                shutil.rmtree(folder, ignore_errors=True)
            scenario(f'B controllo senza istantanea: la sonda vede il fenomeno, {a.control} giri', per_file_data.get('totali.csv', 0) > 0,
                     {'iterations': a.control, 'byte_identical': a.control - any_byte, 'byte_different': any_byte,
                      'different_beyond_the_instant_lines': data_diff_iter, 'identical_beyond_the_instant_lines': a.control - data_diff_iter,
                      'files_byte_different': per_file_bytes, 'files_different_beyond_the_instant_lines': per_file_data,
                      'readings_arrived_between_min': min(grew), 'example': example})

        # ---- C · a reject arrives between the zip and the command ----
        if a.reject:
            same = diff = refused = 0; refusals = {}; diffs = []; rejects0 = rejects(b)
            for i in range(1, a.reject + 1):
                st, snap, body = page_zip(b, da, to); require(st == 200, f'page report: HTTP {st}')
                z = unzip(body)
                publish(b.mp, [(T_TEMP, b'this is not a reading %d' % i)]); time.sleep(1.2)
                folder = work / f'c{i:03d}'
                rc, text, files = command(b, folder, da, to, snap)
                if rc != 0:
                    refused += 1; key = f'exit {rc}: ' + re.sub(r'\d', 'N', text[-400:]); refusals[key] = refusals.get(key, 0) + 1
                    require(not files, 'the command refused but wrote files')
                elif differing(z, files):
                    diff += 1; d = differing(z, files)
                    for n in d:
                        keep(f'c{i:03d}', n, z.get(n), files.get(n))
                    diffs.append({'iteration': i, 'files': d, 'lines': {n: line_diff(z.get(n, b''), files.get(n, b'')) for n in d}})
                else:
                    same += 1
                shutil.rmtree(folder, ignore_errors=True)
            scenario(f'C uno scarto arriva fra lo zip e il comando: rifiuto detto oppure file identici, {a.reject} giri', diff == 0,
                     {'iterations': a.reject, 'rejects_recorded_by_the_archive_meanwhile': rejects(b) - rejects0, 'identical': same, 'refused_with_a_sentence': refused, 'silently_different': diff, 'refusals': refusals, 'differences': diffs[:5]})
        require(not feed.err, 'feed: ' + '; '.join(feed.err))
        report['feed_messages_sent'] = feed.sent; report['readings_in_archive_at_end'] = b.count()
        log = b''.join(p.read_bytes() for p in b.collector_logs)
        report['collector_log_error_lines'] = sum(1 for l in log.splitlines() if b'fail:' in l or b'crit:' in l)
    except Exception as exc:
        scenario('probe aborted', False, {'error': str(exc)})
    finally:
        if feed is not None:
            feed.stop.set(); feed.thread.join(30)
        b.close()
        shutil.rmtree(work, ignore_errors=True)
        (out / 'report.json').write_text(json.dumps(report, indent=1, ensure_ascii=False), encoding='utf-8')
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
