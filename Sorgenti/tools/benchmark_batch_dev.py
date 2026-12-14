#!/usr/bin/env python3
"""Isolated SQLite benchmark of real receipt/checkpoint SQL, NOT the .NET service."""
import argparse, hashlib, json, pathlib, sqlite3, sys, tempfile, time
sys.dont_write_bytecode = True
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent))
import test_dev_v044416_checkpoint as cp
import test_dev_v044419_receipts as rc

TABLES=('sample','fm_collector_receipts_dev','fm_collector_dispositions_dev','fm_collector_checkpoint_dev')

def create(path):
    c=sqlite3.connect(path,timeout=.1)
    c.execute('PRAGMA journal_mode=WAL');c.execute('PRAGMA synchronous=FULL');c.execute('PRAGMA foreign_keys=ON');c.execute('PRAGMA wal_autocheckpoint=1000')
    c.executescript(cp.DDL);c.executescript(rc.DDL)
    c.execute('CREATE TABLE sample(id INTEGER PRIMARY KEY, val INTEGER)')
    c.execute(cp.INIT,dict(p0=cp.ENDPOINT,p1=cp.ARCHIVE,p2=cp.START));c.commit();return c

def anchor(row):return hashlib.sha256(str(row).encode('ascii')).hexdigest()

def insert(c,row,prev,high,*,bad=False,bindings=1):
    c.execute('INSERT INTO sample VALUES(?,?)',(row,row*1000))
    c.execute(rc.REC,rc.rec(row,prev,bindings,anchor(row)))
    for i in range(1,bindings+1):c.execute(rc.DIS,rc.dis(row,i,'STORED_VALID'))
    n=c.execute(cp.ADV,cp.args(row=row,anchor=anchor(row),high=high,old=prev,oldanchor=anchor(prev) if prev else '',oldhigh=high if prev else 0,stored=bindings+int(bad))).rowcount
    if n!=1:raise RuntimeError('CAS did not advance')

def batch(c,rows,previous,high,*,fail=None,bindings=1):
    if not 1<=len(rows)<=32 or any(a>=b for a,b in zip([previous,*rows],rows)):raise ValueError('invalid batch')
    c.execute('BEGIN IMMEDIATE')
    try:
        for row in rows:
            insert(c,row,previous,high,bad=row==fail,bindings=bindings);previous=row
        c.commit()
    except BaseException:
        c.rollback();raise
    return previous

def digest(c):
    h=hashlib.sha256()
    for table in TABLES:
        h.update(table.encode());h.update(b'\n')
        # Only the wall-clock checkpoint metadata is excluded; every other field is compared.
        columns=[r[1] for r in c.execute('PRAGMA table_info('+table+')') if not (table=='fm_collector_checkpoint_dev' and r[1]=='updated_utc')]
        for row in c.execute('SELECT '+','.join(columns)+' FROM '+table+' ORDER BY 1,2'):
            h.update(json.dumps(row,separators=(',',':')).encode());h.update(b'\n')
    return h.hexdigest()

def run(rows,bindings=1):
    if not 1<=rows<=20000 or not 1<=bindings<=50:raise ValueError('benchmark bounds')
    results=[]
    with tempfile.TemporaryDirectory(prefix='swissfm-bench-') as tmp:
        for size in (1,8,32):
            path=pathlib.Path(tmp)/f'{size}.sqlite';c=create(path)
            try:
                previous=0;commits=0;times=[];t=time.perf_counter()
                for start in range(1,rows+1,size):
                    a=time.perf_counter();previous=batch(c,list(range(start,min(start+size,rows+1))),previous,rows,bindings=bindings);times.append(time.perf_counter()-a);commits+=1
                sec=time.perf_counter()-t
                logical=digest(c); counts={tab:c.execute('SELECT count(*) FROM '+tab).fetchone()[0] for tab in TABLES}
                wal=path.with_name(path.name+'-wal');wal_bytes=wal.stat().st_size if wal.exists() else 0
                c.execute('PRAGMA wal_checkpoint(TRUNCATE)').fetchone()
                results.append(dict(batch_size=size,commits=commits,seconds=round(sec,6),rows_per_second=round(rows/sec,1),max_batch_ms=round(max(times)*1000,3),wal_bytes_before_truncate=wal_bytes,database_bytes=path.stat().st_size,logical_sha256=logical,counts=counts,checkpoint_updated_utc=c.execute("SELECT updated_utc FROM fm_collector_checkpoint_dev").fetchone()[0]))
            finally:c.close()
    if len({r['logical_sha256'] for r in results})!=1:raise RuntimeError('different logical outcomes')
    return dict(scope='synthetic sample table, production receipt/checkpoint SQL, local SQLite; no C# or network',sqlite=sqlite3.sqlite_version,synchronous='FULL',wal_autocheckpoint_pages=1000,digest_excludes=['fm_collector_checkpoint_dev.updated_utc'],rows=rows,bindings_per_row=bindings,results=results)

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--rows',type=int,default=2048);p.add_argument('--bindings',type=int,default=1);a=p.parse_args();print(json.dumps(run(a.rows,a.bindings),indent=2))
