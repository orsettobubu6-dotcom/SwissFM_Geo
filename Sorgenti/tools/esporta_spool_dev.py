#!/usr/bin/env python3
"""Experimental read-only snapshot of a durable Collector DB. No restore, no overwrite."""
import sys
sys.dont_write_bytecode = True
import argparse, hashlib, json, os, pathlib, shutil, sqlite3, struct, time
from contextlib import closing

REQUIRED={'letture','archivio_meta','spool_mqtt_dev','ricevute_mqtt_dev','conflitti_letture','conflitti_identita_mqtt_dev'}

def ident(s): return '"'+s.replace('"','""')+'"'
def ro(path): return sqlite3.connect(path.resolve().as_uri()+'?mode=ro',uri=True,timeout=5)
def sha(path):
    with path.open('rb') as f: return hashlib.file_digest(f,'sha256').hexdigest()
def logical(c, role="collector"):
    if role not in ("collector", "geo"): raise ValueError("unsupported database role")
    if c.execute('PRAGMA integrity_check').fetchall()!=[('ok',)]: raise ValueError('integrity_check failed')
    if c.execute('PRAGMA foreign_key_check').fetchone() is not None: raise ValueError('foreign_key_check failed')
    schema=c.execute('SELECT type,name,tbl_name,sql FROM sqlite_schema ORDER BY type,name').fetchall()
    names={x[1] for x in schema if x[0]=='table'}
    required=REQUIRED if role=='collector' else {'portfolios','portfolio_buildings','buildings','fm_telemetry_points_v031','fm_telemetry_samples_v031','fm_telemetry_live_bindings_v0430','fm_live_conflicts_dev','fm_collector_checkpoint_dev'}
    if not required<=names: raise ValueError('not a supported '+role+' schema')
    if role=='collector' and c.execute("SELECT 1 FROM archivio_meta WHERE chiave='spool_durevole_sperimentale_v1'").fetchone() is None: raise ValueError('durable marker missing')
    # No custom virtual tables: avoid external extensions or non-deterministic table content.
    if any(x[0]=='table' and x[3] and x[3].upper().startswith('CREATE VIRTUAL TABLE') for x in schema): raise ValueError('virtual tables unsupported')
    out={'schema_sha256':hashlib.sha256(json.dumps(schema,ensure_ascii=False,separators=(',',':')).encode()).hexdigest(),'tables':{}}
    for name in sorted(names):
        cols=[x[1] for x in c.execute('PRAGMA table_info('+ident(name)+')')]
        if not cols: raise ValueError('no columns')
        # Explicit binary collation and storage-class ordering; exact duplicates hash identically.
        order=','.join('typeof('+ident(x)+'),'+ident(x)+' COLLATE BINARY' for x in cols)
        h=hashlib.sha256(); count=0
        for row in c.execute('SELECT '+','.join(map(ident,cols))+' FROM '+ident(name)+' ORDER BY '+order):
            for value in row:
                if value is None: kind,b=b'N',b''
                elif isinstance(value,int): kind,b=b'I',str(value).encode('ascii')
                elif isinstance(value,float): kind,b=b'F',struct.pack('>d',value)
                elif isinstance(value,str): kind,b=b'T',value.encode('utf-8')
                else: kind,b=b'B',bytes(value)
                h.update(kind+struct.pack('>Q',len(b))+b)
            count+=1
        out['tables'][name]={'rows':count,'sha256':h.hexdigest()}
    return out

def export(source,dest):
    source=pathlib.Path(source).resolve(strict=True); dest=pathlib.Path(dest).absolute()
    if not source.is_file(): raise ValueError('source must be a file')
    dest.mkdir(mode=0o700,parents=False,exist_ok=False) # never overwrite an existing directory
    try:
        db=dest/'archive.sqlite'; fd=os.open(db,os.O_WRONLY|os.O_CREAT|os.O_EXCL,0o600); os.close(fd)
        with closing(ro(source)) as src, closing(sqlite3.connect(db,timeout=5)) as dst:
            src.execute('BEGIN'); before=logical(src) # pin read snapshot, including WAL
            deadline=time.monotonic()+120
            def progress(status,remaining,total):
                if time.monotonic()>deadline: raise TimeoutError('SQLite backup timed out')
            src.backup(dst,pages=256,progress=progress,sleep=.05)
            dst.execute('PRAGMA journal_mode=DELETE'); dst.commit()
            after=logical(dst)
            if before!=after: raise ValueError('logical snapshot mismatch')
        with db.open('rb') as f: os.fsync(f.fileno())
        manifest={'format':'swissfm-durable-export-dev-v1','file':'archive.sqlite','sha256':sha(db),'logical':after,'restore_allowed':False}
        ref=dest/'manifest.json'; fd=os.open(ref,os.O_WRONLY|os.O_CREAT|os.O_EXCL,0o600)
        with os.fdopen(fd,'w',encoding='utf-8') as f: json.dump(manifest,f,indent=2);f.write('\n');f.flush();os.fsync(f.fileno())
        return manifest
    except BaseException:
        shutil.rmtree(dest); raise

def verify(dest):
    dest=pathlib.Path(dest); db=dest/'archive.sqlite'; ref=dest/'manifest.json'
    if db.is_symlink() or ref.is_symlink() or any((dest/('archive.sqlite'+suffix)).exists() for suffix in ('-wal','-shm','-journal')): raise ValueError('unexpected symlink or SQLite sidecar')
    m=json.loads(ref.read_text(encoding='utf-8'))
    if m.get('format')!='swissfm-durable-export-dev-v1' or m.get('file')!='archive.sqlite' or m.get('restore_allowed') is not False or m.get('sha256')!=sha(db): raise ValueError('invalid manifest or file hash')
    with closing(ro(db)) as c:
        if logical(c)!=m['logical']: raise ValueError('logical snapshot mismatch')
    return m

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);sub=p.add_subparsers(dest='command',required=True);a=sub.add_parser('export');a.add_argument('source');a.add_argument('destination');b=sub.add_parser('verify');b.add_argument('destination');ns=p.parse_args()
    try: print(json.dumps(export(ns.source,ns.destination) if ns.command=='export' else verify(ns.destination),indent=2))
    except (OSError,ValueError,sqlite3.Error,KeyError,TimeoutError) as e: p.exit(1,f'NO-GO: {e}\n')
