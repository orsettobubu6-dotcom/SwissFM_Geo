#!/usr/bin/env python3
"""DEV regression only: durable per-suite exit codes, never a release qualification."""
import argparse
import concurrent.futures
import hashlib
import json
import os
import pathlib
import re
import subprocess
import sys
sys.dont_write_bytecode = True
import time

ROOT = pathlib.Path(__file__).resolve().parents[1]
SUITES=(('G00','test_fm_v030_sql.py'),('G00','test_telemetry_v031_sql.py'),('G00','test_alarm_energy_v033_sql.py'),('G00','test_verifica_roadmap.py'),('G00','test_ci_v04432.py'),('G01-G02','test_dev_g01_g02_sql.py'),('G02','test_dev_v04442_faults.py'),('G02','test_dev_v04443_backup.py'),('G02','test_dev_v04444_reconciliation.py'),('G02','test_dev_v04445_counter.py'),('G02','test_dev_v04446_conflicts.py'),('G03-G06-DEV','test_dev_v04447_loc.py'),('G03-G06-G08-DEV','test_dev_v04448_chain.py'),('G06-G10-DEV','test_dev_v04449_meteo.py'),('G06-G10-DEV','test_dev_v044410_cea.py'),('G06-G07-G10-DEV','test_dev_v044411_regression.py'),('G04-DEV','test_dev_v044412_tariffs.py'),('G06-G10-DEV','test_dev_v044413_carbon.py'),('INTEGRATION-DEV','test_dev_v044414_consolidation.py'),('C01-STABILITY-DEV','test_dev_v044415_stability.py'),('C01-STABILITY-DEV','test_dev_v044416_checkpoint.py'),('C01-STABILITY-DEV','test_dev_v044417_recovery.py'),('C01-STABILITY-DEV','test_dev_v044418_history.py'),('C01-STABILITY-DEV','test_dev_v044419_receipts.py'),('C01-STABILITY-DEV','test_dev_v044420_batch.py'),('C01-STABILITY-DEV','test_dev_v044421_stress.py'),('C05-QUALIFICATION-DEV','test_dev_v044422_runner.py'),('C05-QUALIFICATION-DEV','test_dev_v044423_native_probe.py'))

def atomic_write(path, data):
    tmp = path.with_name(path.name + '.tmp')
    with tmp.open('wb') as f:
        f.write(data)
        f.flush()
        os.fsync(f.fileno())
    os.replace(tmp, path)


def write_json(path, value):
    atomic_write(path, (json.dumps(value, indent=2, ensure_ascii=False)+'\n').encode('utf-8'))


def classify(rc, data):
    if rc is None:
        return 'NOT_RUN'
    if rc == 124:
        return 'TIMEOUT'
    if rc != 0:
        return 'FAIL'
    # These are actual summary formats used by unittest and the existing CI tests.
    if re.search(rb'^OK \(skipped=[1-9]\d*', data, re.M) or re.search(rb'^TOTALE: .* [1-9]\d* saltate', data, re.M):
        return 'INCOMPLETE'
    return 'PASS'


def run_suite(job, out, timeout, root=ROOT):
    gate, script = job
    cmd = [sys.executable, '-B', '-I', 'tools/'+script]
    t = time.monotonic()
    try:
        res = subprocess.run(cmd, cwd=root, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=timeout)
        data, rc = res.stdout, res.returncode
    except subprocess.TimeoutExpired as exc:
        data, rc = (exc.stdout or b'')+b'\nTIMEOUT\n', 124
    except OSError as exc:
        data, rc = str(exc).encode('utf-8', errors='replace'), None
    row = {'gate':gate,'command':cmd,'exit':rc,'status':classify(rc,data),
           'seconds':round(time.monotonic()-t,3),'log':script+'.log','sha256':hashlib.sha256(data).hexdigest()}
    atomic_write(out / row['log'], data)
    # Persist independently of the coordinator: completed jobs survive an interrupted run.
    write_json(out / (script+'.result.json'), row)
    return row


def prepare_out(out, root=ROOT):
    out = out.resolve()
    if out == root or root in out.parents or out in root.parents:
        raise ValueError('output must be outside the source tree and not its ancestor')
    out.mkdir(parents=True, exist_ok=True)
    if any(out.iterdir()):
        raise ValueError('output directory must be empty; use a new directory for each run')
    # Exclusive marker prevents two cooperating runners from sharing one directory.
    with (out/'run.lock').open('x', encoding='utf-8') as lock:
        lock.write(str(os.getpid())+'\n')
    return out

def report_state(suites, rows, source_hash, complete):
    return {'scope':'DEV only; C# and MQTT NOT_RUN unless separately executed',
            'source_hash':source_hash,'complete':complete,
            'status':('PASS' if complete and len(rows)==len(suites) and bool(suites) and all(r['status']=='PASS' for r in rows.values()) else 'INCOMPLETE_OR_FAILED'),
            'results':[rows.get(s, {'gate':g,'command':[sys.executable,'-B','-I','tools/'+s], 'exit':None,'status':'NOT_RUN'}) for g,s in suites]}


def run_all(out, suites=SUITES, workers=4, timeout=120, root=ROOT, source_hash=None):
    if not suites or len({s for _,s in suites}) != len(suites):
        raise ValueError('empty or duplicate suite list')
    out = prepare_out(out, root)
    rows = {}
    write_json(out/'parallel_results.json', report_state(suites,rows,source_hash,False))
    with concurrent.futures.ThreadPoolExecutor(max_workers=workers) as pool:
        futures = {pool.submit(run_suite,j,out,timeout,root):j for j in suites}
        for future in concurrent.futures.as_completed(futures):
            _, script = futures[future]
            rows[script] = future.result()
            write_json(out/'parallel_results.json', report_state(suites,rows,source_hash,False))
    report = report_state(suites,rows,source_hash,True)
    write_json(out/'parallel_results.json',report)
    return report


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--out',required=True,type=pathlib.Path)
    p.add_argument('--workers',type=int,choices=range(1,5),default=4)
    p.add_argument('--timeout',type=int,choices=range(1,1801),default=120)
    a=p.parse_args()
    try:
        source_hash = subprocess.check_output([sys.executable,'-B','-I','tools/manifest_sorgente.py','.'],cwd=ROOT,text=True,timeout=60).strip()
        if not re.fullmatch(r'[0-9a-f]{64}',source_hash):
            raise ValueError('invalid source hash')
        report=run_all(a.out,workers=a.workers,timeout=a.timeout,source_hash=source_hash)
    except (ValueError,OSError,subprocess.SubprocessError) as exc:
        p.exit(2,str(exc)+'\n')
    print(json.dumps(report,indent=2))
    return int(report['status']!='PASS')

if __name__=='__main__':
    sys.exit(main())
