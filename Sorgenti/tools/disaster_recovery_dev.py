#!/usr/bin/env python3
"""Offline operator backup and isolated recovery drill. Never installs live databases."""
import argparse
import json
import os
import pathlib
import re
import shutil
import sqlite3
import sys
import time
from contextlib import closing, ExitStack

sys.dont_write_bytecode = True
ROOT = pathlib.Path(__file__).resolve().parent
if any(p.name == '__pycache__' or p.suffix in ('.pyc', '.pyo') for p in ROOT.rglob('*')):
    raise SystemExit('NO-GO: unverified bytecode under tools')
sys.path.insert(0, str(ROOT))
from esporta_spool_dev import logical, sha
from checkpoint_collector_dev import report as checkpoint_report

FORMAT = 'swissfm_paired_recovery_dev_v1'
FILES = {'geo': 'geo.sqlite', 'collector': 'collector.sqlite'}
MAX_DB = 256 * 1024 * 1024
MAX_MANIFEST = 4 * 1024 * 1024
LIMITATIONS = [
    'Operator must stop Geo, Collector and other writers before export; no distributed atomicity or process lock.',
    'Only two SQLite databases; configuration, broker, external data, credentials and deployment not captured.',
    'Checkpoint anchor checks one row and high water only; no proof of historical ingestion completeness.',
    'SHA-256 detects changes relative to a trusted manifest, not authorship; keep an independent trusted digest.',
    'Private trusted local directory required; no protection against hostile concurrent filesystem mutation.',
    'No production restore authorization; isolated recovery rehearsal only; no power-loss guarantee.'
]

def regular(path, sealed=False):
    p = pathlib.Path(path)
    if p.is_symlink() or not p.is_file():
        raise ValueError('regular non-symlink file required: ' + str(p))
    if sealed and p.stat().st_nlink != 1:
        raise ValueError('hard-linked bundle file')
    return p.resolve(strict=True)

def ro(path):
    c = sqlite3.connect(path.as_uri() + '?mode=ro', uri=True, timeout=3)
    c.execute('PRAGMA query_only=ON')
    c.execute('PRAGMA trusted_schema=OFF')
    return c

def size(c):
    return c.execute('PRAGMA page_size').fetchone()[0] * c.execute('PRAGMA page_count').fetchone()[0]

def describe(c, role):
    if size(c) > MAX_DB:
        raise ValueError('database exceeds 256 MiB logical limit')
    # Refuse unsupported generated/hidden columns rather than silently omitting them.
    for (name,) in c.execute("SELECT name FROM sqlite_schema WHERE type='table'"):
        if any(r[6] for r in c.execute('PRAGMA table_xinfo("' + name.replace('"', '""') + '")')):
            raise ValueError('hidden/generated columns unsupported')
    if role == 'collector' and not c.execute("SELECT 1 FROM sqlite_schema WHERE type='table' AND name='identita_non_valide_mqtt_dev'").fetchone():
        raise ValueError('Collector quarantine schema missing')
    return {'logical': logical(c, role), 'user_version': c.execute('PRAGMA user_version').fetchone()[0],
            'application_id': c.execute('PRAGMA application_id').fetchone()[0]}

def fsync_file(p):
    with p.open('rb') as f:
        os.fsync(f.fileno())

def fsync_dir(p):
    if os.name == 'posix':
        fd = os.open(p, os.O_RDONLY | os.O_DIRECTORY)
        try: os.fsync(fd)
        finally: os.close(fd)

def empty_file(path):
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    os.close(fd)

def copy_sqlite(src, dst, expected, role):
    empty_file(dst)
    deadline = time.monotonic() + 120
    page = src.execute('PRAGMA page_size').fetchone()[0]
    def progress(status, remaining, total):
        if total * page > MAX_DB or time.monotonic() > deadline:
            raise TimeoutError('backup size/time limit exceeded')
    with closing(sqlite3.connect(dst, timeout=3)) as target:
        target.execute('PRAGMA trusted_schema=OFF')
        src.backup(target, pages=256, progress=progress, sleep=.05)
        if target.execute('PRAGMA journal_mode=DELETE').fetchone()[0] != 'delete':
            raise ValueError('cannot seal database journal mode')
        target.commit()
        if describe(target, role) != expected:
            raise ValueError('snapshot logical mismatch: ' + role)
    fsync_file(dst)
    return {'file': dst.name, 'sha256': sha(dst), 'bytes': dst.stat().st_size, **expected}

def anchor(directory):
    result = checkpoint_report(directory / FILES['geo'], directory / FILES['collector'])
    if result['status'] != 'ANCHOR_MATCH_OBSERVED_DEV':
        raise ValueError('checkpoint not reconciled: ' + result['status'] + ' ' + str(result.get('errors', [])))
    return result

def write_manifest(dest, manifest):
    raw = (json.dumps(manifest, sort_keys=True, ensure_ascii=False, indent=2) + '\n').encode()
    if len(raw) > MAX_MANIFEST:
        raise ValueError('manifest too large')
    # Presence of a complete manifest is the commit marker; never trust a partial directory.
    tmp = dest / '.manifest.tmp'
    empty_file(tmp)
    with tmp.open('wb') as f:
        f.write(raw); f.flush(); os.fsync(f.fileno())
    os.replace(tmp, dest / 'manifest.json')
    fsync_dir(dest)
    fsync_dir(dest.parent)

def export(geo, collector, destination, *, services_stopped=False):
    if services_stopped is not True:
        raise ValueError('explicit stopped-services attestation required')
    sources = {'geo': regular(geo), 'collector': regular(collector)}
    if sources['geo'].samefile(sources['collector']):
        raise ValueError('distinct databases required')
    if any(p.stat().st_size > MAX_DB for p in sources.values()):
        raise ValueError('source exceeds 256 MiB')
    dest = pathlib.Path(destination).absolute()
    dest.mkdir(mode=0o700, exist_ok=False)
    try:
        with ExitStack() as stack:
            dbs = {role: stack.enter_context(closing(ro(p))) for role, p in sources.items()}
            versions = {role: c.execute('PRAGMA data_version').fetchone()[0] for role, c in dbs.items()}
            for c in dbs.values():
                c.execute('BEGIN'); c.execute('SELECT count(*) FROM sqlite_schema').fetchone()
            before = {role: describe(c, role) for role, c in dbs.items()}
            entries = {role: copy_sqlite(c, dest / FILES[role], before[role], role) for role, c in dbs.items()}
            cp = anchor(dest)
            for c in dbs.values(): c.rollback()
            for role, c in dbs.items():
                if c.execute('PRAGMA data_version').fetchone()[0] != versions[role] or describe(c, role) != before[role]:
                    raise ValueError('source changed during export: ' + role)
            if any(c.execute('PRAGMA data_version').fetchone()[0] != versions[role] for role, c in dbs.items()):
                raise ValueError('source changed during final validation')
        m = {'format': FORMAT, 'status': 'BACKUP_OBSERVED_DEV', 'restore_allowed': False,
             'operator_attested_stopped': True, 'databases': entries, 'checkpoint': cp, 'limitations': LIMITATIONS}
        write_manifest(dest, m)
        return verify(dest)
    except BaseException:
        shutil.rmtree(dest)
        raise

def unique(pairs):
    result = {}
    for k, v in pairs:
        if k in result: raise ValueError('duplicate JSON field')
        result[k] = v
    return result

def verify(directory, manifest_sha256=None):
    d = pathlib.Path(directory)
    if d.is_symlink() or not d.is_dir(): raise ValueError('invalid bundle directory')
    if {p.name for p in d.iterdir()} != set(FILES.values()) | {'manifest.json'}:
        raise ValueError('incomplete bundle or unexpected file/SQLite sidecar')
    ref = regular(d / 'manifest.json', sealed=True)
    if ref.stat().st_size > MAX_MANIFEST: raise ValueError('manifest too large')
    if manifest_sha256 is not None and (not isinstance(manifest_sha256,str) or not re.fullmatch(r'[0-9a-f]{64}',manifest_sha256) or sha(ref)!=manifest_sha256):
        raise ValueError('independent manifest digest mismatch')
    m = json.loads(ref.read_text(encoding='utf-8'), object_pairs_hook=unique)
    if (not isinstance(m, dict) or set(m) != {'format','status','restore_allowed','operator_attested_stopped','databases','checkpoint','limitations'}
        or m['format'] != FORMAT or m['status'] != 'BACKUP_OBSERVED_DEV' or m['restore_allowed'] is not False
        or m['operator_attested_stopped'] is not True or m['limitations'] != LIMITATIONS or set(m['databases']) != set(FILES)):
        raise ValueError('invalid manifest contract')
    for role, name in FILES.items():
        p = regular(d / name, sealed=True)
        if p.stat().st_size > MAX_DB: raise ValueError('database too large')
        e = m['databases'][role]
        if e['file'] != name or e['bytes'] != p.stat().st_size or e['sha256'] != sha(p):
            raise ValueError('file hash/size mismatch: ' + role)
        with closing(ro(p)) as c:
            c.execute('BEGIN')
            if c.execute('PRAGMA journal_mode').fetchone()[0] != 'delete': raise ValueError('unsealed database')
            actual = describe(c, role)
        if e != {'file': name, 'bytes': p.stat().st_size, 'sha256': sha(p), **actual}:
            raise ValueError('logical or physical verification failed: ' + role)
    if anchor(d) != m['checkpoint']:
        raise ValueError('checkpoint report mismatch')
    if {p.name for p in d.iterdir()} != set(FILES.values()) | {'manifest.json'}:
        raise ValueError('bundle modified during verification')
    return m

def drill(bundle, destination, manifest_sha256=None):
    """Copy a verified package to a fresh private directory and verify again. No service startup."""
    m = verify(bundle, manifest_sha256)
    src = pathlib.Path(bundle).resolve(strict=True)
    dest = pathlib.Path(destination).absolute()
    dest.mkdir(mode=0o700, exist_ok=False)
    try:
        for name in FILES.values():
            p = dest / name; empty_file(p)
            with (src / name).open('rb') as a, p.open('wb') as b:
                shutil.copyfileobj(a, b, length=1024*1024); b.flush(); os.fsync(b.fileno())
        write_manifest(dest, m)
        if verify(dest) != m or verify(src, manifest_sha256) != m:
            raise ValueError('rehearsal mismatch')
        return {'status': 'ISOLATED_COPY_MATCH_DEV', 'restore_allowed': False,
                'checkpoint': m['checkpoint'], 'databases': {k: {'sha256': v['sha256'], 'bytes': v['bytes']} for k,v in m['databases'].items()},
                'limitations': LIMITATIONS}
    except BaseException:
        shutil.rmtree(dest)
        raise

def main():
    p = argparse.ArgumentParser(description=__doc__)
    sub = p.add_subparsers(dest='command', required=True)
    a = sub.add_parser('export'); a.add_argument('geo'); a.add_argument('collector'); a.add_argument('destination'); a.add_argument('--services-stopped', action='store_true')
    a = sub.add_parser('verify'); a.add_argument('bundle'); a.add_argument('--manifest-sha256')
    a = sub.add_parser('drill'); a.add_argument('bundle'); a.add_argument('destination'); a.add_argument('--manifest-sha256')
    a = p.parse_args()
    try:
        r = export(a.geo,a.collector,a.destination,services_stopped=a.services_stopped) if a.command=='export' else verify(a.bundle,a.manifest_sha256) if a.command=='verify' else drill(a.bundle,a.destination,a.manifest_sha256)
        if a.command=='export': print('manifest_sha256='+sha(pathlib.Path(a.destination)/'manifest.json'),file=sys.stderr)
        print(json.dumps(r,sort_keys=True,ensure_ascii=False,indent=2)); return 0
    except (OSError,ValueError,sqlite3.Error,KeyError,TypeError,OverflowError) as e:
        print('NO-GO: '+str(e),file=sys.stderr); return 2
if __name__=='__main__': sys.exit(main())
