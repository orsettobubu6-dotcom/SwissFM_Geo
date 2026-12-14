#!/usr/bin/env python3
"""Read-only local comparison of a DEV checkpoint with the exported row in a Collector archive.
Not a restore tool, full-history hash, authentication check or cross-database atomic snapshot.
"""
import argparse
import hashlib
import json
import pathlib
import sqlite3
import sys
sys.dont_write_bytecode = True


def fingerprint(fields):
    payload = bytearray(b'SWISSFM-EXPORTED-ROW-1:')
    for field in fields:
        data = str(field).encode('utf-8', errors='strict')
        payload.extend(str(len(data)).encode('ascii') + b':' + data)
    return hashlib.sha256(payload).hexdigest()


def open_ro(path):
    path = pathlib.Path(path).resolve(strict=True)
    if not path.is_file():
        raise ValueError('not a database file')
    c = sqlite3.connect(path.as_uri()+'?mode=ro', uri=True, timeout=5)
    c.row_factory = sqlite3.Row
    c.execute('PRAGMA query_only=ON')
    return c


def report(geo, collector):
    if pathlib.Path(geo).samefile(collector):
        raise ValueError('separate Geo and Collector files required')
    g, c = open_ro(geo), None
    try:
        c = open_ro(collector)
        g.execute('BEGIN'); c.execute('BEGIN')
        cp = g.execute('SELECT * FROM fm_collector_checkpoint_dev WHERE slot=1').fetchone()
        if cp is None:
            return {'status':'NOT_CONFIGURED','qualification':'NONE'}
        source = c.execute("SELECT valore FROM archivio_meta WHERE chiave='archivio_id'").fetchone()
        high = c.execute('SELECT COALESCE(MAX(id),0) FROM letture').fetchone()[0]
        row = c.execute('SELECT id,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,motivo,ora_fonte FROM letture WHERE id=?',(cp['last_id'],)).fetchone()
        anchor = '' if cp['last_id']==0 else fingerprint(tuple(row)) if row is not None else None
        errors=[]
        if source is None or source[0]!=cp['archive_id']:errors.append('ARCHIVE_ID_MISMATCH')
        if high<cp['high_water'] or high<cp['last_id']:errors.append('HIGH_WATER_REGRESSION')
        if anchor!=cp['anchor_sha256']:errors.append('ANCHOR_MISMATCH')
        return {'status':'MISMATCH' if errors else 'ANCHOR_MATCH_OBSERVED_DEV',
                'qualification':'NONE','errors':errors,'archive_id':cp['archive_id'],'from_utc':cp['from_utc'],
                'last_id':cp['last_id'],'checkpoint_high_water':cp['high_water'],'observed_high_water':high,
                'counts':{k:cp[k] for k in ('rows_seen','stored','duplicates','conflicts','too_close','unreadable','out_of_scope','unmatched')},
                'limitations':'Separate read transactions; last exported row only; not proof of historical completeness or authenticity.'}
    finally:
        if c is not None:c.close()
        g.close()


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('geo');p.add_argument('collector');a=p.parse_args()
    try:r=report(a.geo,a.collector)
    except (OSError,ValueError,sqlite3.Error) as e:
        print(f'Checkpoint audit failed: {e}',file=sys.stderr);return 2
    print(json.dumps(r,ensure_ascii=False,sort_keys=True,indent=2))
    return 0 if r['status']=='ANCHOR_MATCH_OBSERVED_DEV' else 2

if __name__=='__main__':sys.exit(main())
