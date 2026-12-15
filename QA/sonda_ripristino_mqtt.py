#!/usr/bin/env python3
"""Development probe, never gate evidence (roadmap B07: restore on a copy, real restart, reconciliation).
Real Collector in ordinary MQTT mode + real Mosquitto. A verified copy is made with the program running,
more readings arrive, the program is killed, the copy is restored over the archive with the program's own
command, the program is started again, and every reading is reconciled individually.
  R1  readings with producer ID: what the restore loses, and that sending again both the lost ones and the
      ones already in the copy gives every reading exactly once
  R2  readings with ID queued at the broker while the program is down and the archive is restored
  R3  the same as R2 without producer ID (payloads all different, with a time)
  R4  readings with ID IN FLIGHT (sent to the program, not yet acknowledged) when the program is killed:
      after the restore the broker redelivers them with DUP to an archive that has never seen that session
  R5  the same as R4 without producer ID
Only synthetic events, in a fresh folder outside the source tree.
"""
import argparse, hashlib, json, pathlib, random, shutil, subprocess, sys, time
sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import sonda_mqtt_ordinaria_rev7 as sonda
from sonda_mqtt_ordinaria_rev7 import Bench, events, require


def cli(b, *args):
    r = subprocess.run([shutil.which('dotnet'), str(b.dll), *args], env=b.env, cwd=b.out, capture_output=True, encoding='utf-8', errors='replace', timeout=300)
    return r.returncode, (r.stdout + r.stderr).strip()


def backup(b, name):
    copy = b.out / name
    rc, text = cli(b, '--copia-sicurezza', str(copy))
    require(rc == 0, f'--copia-sicurezza: exit {rc}: {text[-300:]}')
    rc, text = cli(b, '--verifica-copia', str(copy))
    require(rc == 0, f'--verifica-copia: exit {rc}: {text[-300:]}')
    return copy


def archive_id(b):
    from contextlib import closing
    with closing(b.ro()) as c:
        return c.execute('SELECT * FROM archivio_meta').fetchall()


def restore(b, copy):
    rc, text = cli(b, '--ripristina', str(copy), '--sovrascrivi')
    require(rc == 0, f'--ripristina: exit {rc}: {text[-400:]}')


def pairs(evs):
    return [x[0] for x in evs]


def payloads(evs):
    return [x[1] for x in evs]


def r1_restore_and_resend(b, rng):
    b.start_broker(); b.start_collector()
    a = events(1, 300); b.send(payloads(a)); b.drain(300)
    copy = backup(b, 'copia-r1.sqlite')                       # with the program running
    lost = events(301, 200); b.send(payloads(lost)); b.drain(500)
    id_before = archive_id(b)
    b.kill_collector()
    rc, text = cli(b, '--ripristina', str(copy))              # without --sovrascrivi: must refuse, nothing touched
    require(rc != 0, 'a restore without --sovrascrivi over an existing archive was accepted')
    restore(b, copy)
    ok, res = b.reconcile(pairs(a))
    require(ok, f'after the restore the archive is not exactly the copy: {res}')
    require(archive_id(b) != id_before, 'the restored archive kept the old identity')
    b.start_collector()                                       # real restart on the restored archive
    time.sleep(5)
    after_restart = b.count()
    require(after_restart == 300, f'readings appeared by themselves after the restart: {after_restart}')
    # the producer sends again what the restore lost, and also what the copy already holds
    b.send(payloads(lost)); b.send(payloads(a[:150]))
    new = events(501, 100); b.send(payloads(new)); b.drain(600)
    return pairs(a + lost + new), {'in_copy': 300, 'acknowledged_after_copy_and_gone_with_restore': 200, 'resent_already_in_copy': 150,
                                   'readings_right_after_restart': after_restart}


def queued_while_down(b, with_id):
    b.start_broker(); b.start_collector()
    a = events(1, 200, with_id); b.send(payloads(a)); b.drain(200)
    copy = backup(b, 'copia.sqlite')
    b.kill_collector()
    queued = events(201, 250, with_id); b.send(payloads(queued))   # the broker keeps them for the persistent session
    restore(b, copy)
    b.start_collector(); b.drain(450)
    return pairs(a + queued), ({} if with_id else {'anonymous': True})


def r2_queued_with_id(b, rng):
    return queued_while_down(b, True)


def r3_queued_anonymous(b, rng):
    return queued_while_down(b, False)


def in_flight_then_restore(b, with_id):
    b.start_broker(); b.start_collector()
    a = events(1, 200, with_id); b.send(payloads(a)); b.drain(200)
    copy = backup(b, 'copia.sqlite')
    b.freeze_collector()                     # frozen: what the broker sends now stays unacknowledged
    held = events(201, 250, with_id); b.send(payloads(held)); time.sleep(2)
    b.kill_collector()
    restore(b, copy)
    b.start_collector(); b.drain(450)
    extra = {} if with_id else {'anonymous': True}
    return pairs(a + held), extra


def r4_in_flight_with_id(b, rng):
    return in_flight_then_restore(b, True)


def r5_in_flight_anonymous(b, rng):
    return in_flight_then_restore(b, False)


SCENARIOS = [('R1 copia a programma acceso, altre letture, ripristino, riavvio, rinvio delle letture', r1_restore_and_resend),
             ('R2 letture con ID in coda al broker durante il ripristino', r2_queued_with_id),
             ('R3 letture senza ID in coda al broker durante il ripristino', r3_queued_anonymous),
             ('R4 letture con ID in volo al kill, riconsegnate con DUP dopo il ripristino', r4_in_flight_with_id),
             ('R5 letture senza ID in volo al kill, riconsegnate con DUP dopo il ripristino', r5_in_flight_anonymous)]


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--root', type=pathlib.Path, required=True); ap.add_argument('--out', type=pathlib.Path, required=True)
    ap.add_argument('--seed', type=int, default=20261215)
    a = ap.parse_args()
    root, out = a.root.resolve(), a.out.resolve()
    require(not out.exists() and root not in out.parents, 'output folder must be new and outside the sources')
    out.mkdir(parents=True)
    dll = root / 'src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll'
    report = {'kind': 'development probe, not gate evidence', 'roadmap': 'B07', 'mode': 'ordinary MQTT (no experimental switch)', 'platform': sys.platform,
              'broker': subprocess.run(['mosquitto', '-h'], capture_output=True, text=True).stdout.splitlines()[0],
              'source_tree_sha256': subprocess.check_output([sys.executable, '-B', '-I', 'tools/manifest_sorgente.py', '.'], cwd=root, text=True, timeout=60).strip(),
              'collector_dll_sha256': hashlib.sha256(dll.read_bytes()).hexdigest(), 'seed': a.seed, 'scenarios': []}
    failed = 0
    for i, (name, fn) in enumerate(SCENARIOS, 1):
        b = Bench(root, out / f'r{i}', False); entry = {'name': name}; t0 = time.monotonic()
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
