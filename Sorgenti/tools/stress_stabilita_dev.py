#!/usr/bin/env python3
"""Bounded synthetic process stress of production receipt/checkpoint SQL; never uses live archives."""
import argparse
import hashlib
import json
import os
import pathlib
import sqlite3
import subprocess
import sys
import tempfile
import time
from contextlib import closing

sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import benchmark_batch_dev as baseline
import test_dev_v044416_checkpoint as cp
import test_dev_v044419_receipts as rc

OUTCOMES = ('STORED_VALID', 'STORED_SUSPECT', 'STORED_REJECTED', 'DUPLICATE',
            'CONFLICT', 'TOO_CLOSE', 'UNREADABLE', 'OUT_OF_SCOPE', 'HISTORICAL_SCOPE')
ROOT = pathlib.Path(__file__).resolve().parent


def expected(row, fanout):
    # Deterministic mixed workload, including unmatched rows and all nine dispositions.
    return () if row % 11 == 0 else tuple(OUTCOMES[(row + i) % 9] for i in range(fanout))


def anchor(row):
    return hashlib.sha256(f'synthetic-stress:{row}'.encode('ascii')).hexdigest()


def counters(outcomes):
    return (sum(x.startswith('STORED_') for x in outcomes),
            sum(x in ('DUPLICATE', 'CONFLICT') for x in outcomes), outcomes.count('CONFLICT'),
            outcomes.count('TOO_CLOSE'), outcomes.count('UNREADABLE'),
            sum(x in ('OUT_OF_SCOPE', 'HISTORICAL_SCOPE') for x in outcomes), int(not outcomes))


def connect(path):
    c = sqlite3.connect(path, timeout=0.15)
    c.execute('PRAGMA foreign_keys=ON')
    c.execute('PRAGMA synchronous=FULL')
    c.execute('PRAGMA wal_autocheckpoint=1000')
    return c


def cursor(c):
    return c.execute('SELECT last_id FROM fm_collector_checkpoint_dev').fetchone()[0]


def insert(c, row, previous, high, fanout):
    outcomes = expected(row, fanout)
    # Synthetic sample table stores only rows with at least one stored disposition.
    if any(x.startswith('STORED_') for x in outcomes):
        c.execute('INSERT INTO sample VALUES(?,?)', (row, row * 1000))
    if c.execute(rc.REC, rc.rec(row, previous, len(outcomes), anchor(row))).rowcount != 1:
        raise RuntimeError('stale receipt cursor')
    for i, outcome in enumerate(outcomes, 1):
        c.execute(rc.DIS, rc.dis(row, i, outcome))
    counts = dict(zip(('stored','dup','conflict','close','unreadable','scope','unmatched'), counters(outcomes)))
    if c.execute(cp.ADV, cp.args(row=row, anchor=anchor(row), high=high, old=previous,
                 oldanchor=anchor(previous) if previous else '', oldhigh=high if previous else 0,
                 **counts)).rowcount != 1:
        raise RuntimeError('stale checkpoint cursor')


def worker(path, start, stop, high, fanout, size, phase, marker, wal_limit):
    """Child process used only by the synthetic harness; phase pause is killed by parent."""
    def pause():
        pathlib.Path(marker).write_text('ready', encoding='ascii')
        while True:
            time.sleep(0.05)
    def wal_bytes():
        p = pathlib.Path(str(path) + '-wal')
        return p.stat().st_size if p.exists() else 0
    with closing(connect(path)) as c:
        previous = start - 1
        peak_wal = wal_bytes()
        commits = 0
        max_batch = 0.0
        for first in range(start, stop + 1, size):
            if wal_bytes() >= wal_limit:
                return {'status': 'WAL_LIMIT_OBSERVED', 'cursor': previous, 'commits': commits,
                        'peak_wal_bytes': max(peak_wal, wal_bytes())}
            end = min(first + size - 1, stop)
            t = time.perf_counter()
            c.execute('BEGIN IMMEDIATE')
            try:
                for row in range(first, end + 1):
                    insert(c, row, previous, high, fanout)
                    previous = row
                    if phase == 'before_commit' and row == first:
                        pause()
                c.commit()
            except BaseException:
                c.rollback()
                raise
            commits += 1
            max_batch = max(max_batch, time.perf_counter() - t)
            peak_wal = max(peak_wal, wal_bytes())
            if phase == 'after_commit':
                pause()
        rss = None
        if sys.platform.startswith('linux'):
            import resource
            rss = resource.getrusage(resource.RUSAGE_SELF).ru_maxrss * 1024
        return {'status': 'COMPLETE', 'cursor': previous, 'commits': commits,
                'peak_wal_bytes': peak_wal, 'max_batch_ms': round(max_batch * 1000, 3),
                'worker_peak_rss_bytes': rss}


def command(path, start, stop, high, fanout, size, phase, marker, wal_limit):
    return [sys.executable, '-B', '-I', '-c',
            'import sys,json;sys.path.insert(0,sys.argv[1]);import stress_stabilita_dev as s;'
            'print(json.dumps(s.worker(sys.argv[2],*map(int,sys.argv[3:8]),sys.argv[8],sys.argv[9],int(sys.argv[10]))))',
            str(ROOT), str(path), *map(str, (start, stop, high, fanout, size)), phase, str(marker), str(wal_limit)]


def execute(path, start, stop, high, fanout, size, wal_limit):
    r = subprocess.run(command(path,start,stop,high,fanout,size,'none','unused',wal_limit),
                       capture_output=True, text=True, timeout=90, check=True)
    return json.loads(r.stdout)


def kill_worker(path, start, stop, high, fanout, size, phase, wal_limit):
    marker = path.parent / 'child_ready'
    marker.unlink(missing_ok=True)
    with subprocess.Popen(command(path,start,stop,high,fanout,size,phase,marker,wal_limit),
                          stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, text=True) as p:
        try:
            deadline = time.monotonic() + 15
            while not marker.exists():
                if p.poll() is not None:
                    raise RuntimeError('child exited before fault marker: ' + p.stderr.read())
                if time.monotonic() >= deadline:
                    raise TimeoutError('fault marker timeout')
                time.sleep(0.01)
            p.kill()
            code = p.wait(timeout=10)
            if code == 0:
                raise RuntimeError('forced kill did not fail child')
            return code
        finally:
            if p.poll() is None:
                p.kill()
                p.wait(timeout=10)
            marker.unlink(missing_ok=True)


def require(ok, reason):
    if not ok:
        raise RuntimeError(reason)


def verify(c, end, high, fanout):
    """Independent row-by-row oracle, not a comparison only to another execution hash."""
    require(c.execute('PRAGMA integrity_check').fetchall() == [('ok',)], 'integrity_check')
    require(not c.execute('PRAGMA foreign_key_check').fetchone(), 'foreign_key_check')
    receipts = c.execute('SELECT row_id,previous_id,ordinal,archive_id,anchor_sha256,matched FROM fm_collector_receipts_dev ORDER BY row_id')
    dispositions = c.execute('SELECT row_id,binding_id,outcome FROM fm_collector_dispositions_dev ORDER BY row_id,binding_id')
    samples = c.execute('SELECT id,val FROM sample ORDER BY id')
    # Explicit independently aggregated classes (not the writer's counters function).
    classes = dict.fromkeys(OUTCOMES, 0)
    unmatched = 0
    stored_rows = 0
    for row in range(1, end + 1):
        outcomes = expected(row, fanout)
        require(receipts.fetchone() == (row,row-1,row,cp.ARCHIVE,anchor(row),len(outcomes)), 'receipt mismatch')
        unmatched += int(not outcomes)
        for binding, outcome in enumerate(outcomes, 1):
            require(dispositions.fetchone() == (row,binding,outcome), 'disposition mismatch')
            classes[outcome] += 1
        if set(outcomes).intersection(('STORED_VALID','STORED_SUSPECT','STORED_REJECTED')):
            require(samples.fetchone() == (row,row*1000), 'sample mismatch')
            stored_rows += 1
    require(not receipts.fetchone() and not dispositions.fetchone() and not samples.fetchone(), 'extra rows')
    totals = [classes['STORED_VALID']+classes['STORED_SUSPECT']+classes['STORED_REJECTED'],
              classes['DUPLICATE']+classes['CONFLICT'], classes['CONFLICT'], classes['TOO_CLOSE'],
              classes['UNREADABLE'], classes['OUT_OF_SCOPE']+classes['HISTORICAL_SCOPE'], unmatched]
    checkpoint = c.execute('SELECT last_id,anchor_sha256,high_water,rows_seen,stored,duplicates,conflicts,too_close,unreadable,out_of_scope,unmatched FROM fm_collector_checkpoint_dev').fetchone()
    require(checkpoint == (end,anchor(end) if end else '',high if end else 0,end,*totals), 'checkpoint mismatch')
    return {'receipts': end, 'dispositions': sum(classes.values()), 'sample_rows': stored_rows,
            'classes': classes, 'unmatched': unmatched, 'logical_sha256': baseline.digest(c)}


def run(rows, fanout, size, wal_mib=64):
    if any(type(x) is not int for x in (rows,fanout,size,wal_mib)) or not (128 <= rows <= 32768 and 1 <= fanout <= 50 and 1 <= size <= 32 and 4 <= wal_mib <= 128):
        raise ValueError('bounds: rows 128..32768, fanout 1..50, batch 1..32, WAL MiB 4..128')
    if rows * fanout > 500000:
        raise ValueError('maximum 500000 planned dispositions')
    t = time.perf_counter()
    limit = wal_mib * 1048576
    with tempfile.TemporaryDirectory(prefix='swissfm-stress-') as tmp:
        path = pathlib.Path(tmp) / 'geo.sqlite'
        with closing(baseline.create(path)) as init:
            pass
        with closing(connect(path)) as reader, closing(connect(path)) as monitor:
            reader.execute('PRAGMA query_only=ON')
            reader.execute('BEGIN')
            require(cursor(reader) == 0, 'initial snapshot')
            # Pinned reader only for first bounded chunk, to avoid unbounded WAL growth.
            first = min(rows//4, 512)
            r1 = execute(path,1,first,rows,fanout,size,limit)
            require(r1['status']=='COMPLETE' and r1['cursor']==first,'pinned workload incomplete')
            require(cursor(reader)==0,'reader snapshot changed')
            busy, frames, done = monitor.execute('PRAGMA wal_checkpoint(PASSIVE)').fetchone()
            require(frames > done, 'pinned WAL not observed')
            reader.rollback()
            require(cursor(reader)==first,'reader did not advance after release')
            require(monitor.execute('PRAGMA wal_checkpoint(TRUNCATE)').fetchone()==(0,0,0),'WAL truncate after release')
            pre = kill_worker(path,first+1,first+size,rows,fanout,size,'before_commit',limit)
            require(cursor(monitor)==first,'precommit kill advanced checkpoint')
            verify(monitor,first,rows,fanout)
            post = kill_worker(path,first+1,first+size,rows,fanout,size,'after_commit',limit)
            after = first+size
            require(cursor(monitor)==after,'postcommit kill lost checkpoint')
            verify(monitor,after,rows,fanout)
            # Another process attempts the same already committed interval.
            stale = subprocess.run(command(path,first+1,after,rows,fanout,size,'none','unused',limit),
                                   capture_output=True,text=True,timeout=15)
            require(stale.returncode!=0 and ('UNIQUE constraint failed' in stale.stderr or 'stale receipt cursor' in stale.stderr),'stale process not rejected as expected')
            require(cursor(monitor)==after,'stale process advanced checkpoint')
            # Independent competing writer is rejected while an immediate transaction holds the lock.
            monitor.execute('BEGIN IMMEDIATE')
            try:
                blocked = subprocess.run(command(path,after+1,after+1,rows,fanout,size,'none','unused',limit),
                                         capture_output=True,text=True,timeout=15)
                require(blocked.returncode!=0 and 'database is locked' in blocked.stderr,'writer contention not observed')
            finally:
                monitor.rollback()
            require(cursor(monitor)==after,'blocked process advanced checkpoint')
            r2 = execute(path,after+1,rows,rows,fanout,size,limit)
            require(r2['status']=='COMPLETE' and r2['cursor']==rows,'recovery incomplete or WAL limit observed')
            final = verify(monitor,rows,rows,fanout)
            require(monitor.execute('PRAGMA wal_checkpoint(TRUNCATE)').fetchone()==(0,0,0),'final WAL truncate')
            final['database_bytes'] = path.stat().st_size
        # Fresh connection after all workers and monitors have closed.
        with closing(connect(path)) as reopened:
            require(verify(reopened,rows,rows,fanout)['logical_sha256']==final['logical_sha256'],'reopen mismatch')
        return {'status':'SYNTHETIC_SQL_STRESS_PASS','scope':'synthetic sample table; actual receipt/checkpoint SQL; no .NET/HTTP/MQTT',
                'sqlite':sqlite3.sqlite_version,'rows':rows,'fanout':fanout,'batch_size':size,
                'wal_advisory_limit_bytes':limit,'elapsed_seconds':round(time.perf_counter()-t,3),
                'pinned_reader':{'frames':frames,'checkpointed':done,'busy':busy},
                'killed_before_commit_exit':pre,'killed_after_commit_exit':post,
                'stale_worker_exit':stale.returncode,'locked_worker_exit':blocked.returncode,
                'phases':[r1,r2],'final':final}


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--rows',type=int,default=8192)
    p.add_argument('--fanout',type=int,default=9)
    p.add_argument('--batch',type=int,default=32)
    p.add_argument('--wal-mib',type=int,default=64)
    a=p.parse_args()
    try:
        print(json.dumps(run(a.rows,a.fanout,a.batch,a.wal_mib),indent=2))
    except (ValueError,RuntimeError,sqlite3.Error,subprocess.SubprocessError,TimeoutError) as exc:
        p.exit(2,f'STRESS FAILED: {exc}\n')


if __name__=='__main__':
    main()
