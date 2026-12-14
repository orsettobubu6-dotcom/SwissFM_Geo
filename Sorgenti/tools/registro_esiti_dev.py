#!/usr/bin/env python3
"""Audit immutable checkpoint receipts in a verified paired backup. No replay or restore."""
import argparse
import collections
import hashlib
import json
import pathlib
import sqlite3
import sys
from contextlib import closing
sys.dont_write_bytecode = True
ROOT=pathlib.Path(__file__).resolve().parent
if any(p.name=='__pycache__' or p.suffix in ('.pyc','.pyo') for p in ROOT.rglob('*')):
    raise SystemExit('NO-GO: unverified bytecode')
sys.path.insert(0,str(ROOT))
from disaster_recovery_dev import verify,ro
from checkpoint_collector_dev import fingerprint
from riconcilia_storico_dev import canonical

MAX_ROWS=200_000
OUTCOMES=('STORED_VALID','STORED_SUSPECT','STORED_REJECTED','DUPLICATE','CONFLICT','TOO_CLOSE','UNREADABLE','OUT_OF_SCOPE','HISTORICAL_SCOPE')

def audit_db(g,c,max_details=1000):
    if type(max_details) is not int or not 0<=max_details<=10000:raise ValueError('invalid detail limit')
    cp=g.execute('SELECT archive_id,from_utc,last_id,anchor_sha256,rows_seen,stored,duplicates,conflicts,too_close,unreadable,out_of_scope,unmatched FROM fm_collector_checkpoint_dev WHERE slot=1').fetchone()
    if cp is None:raise ValueError('checkpoint not configured')
    archive,start,last,anchor,seen,*totals=cp
    source=c.execute("SELECT valore FROM archivio_meta WHERE chiave='archivio_id'").fetchone()
    if source!=(archive,):raise ValueError('archive mismatch')
    tables={r[0] for r in g.execute("SELECT name FROM sqlite_master WHERE type='table'")}
    names={'fm_collector_receipts_dev','fm_collector_dispositions_dev','fm_collector_receipt_origin_dev'}
    if not names<=tables:
        if names&tables:raise ValueError('partial receipt schema')
        return {'status':'LEGACY_NO_LEDGER','checkpoint_rows_seen':seen,'undocumented_prefix':seen,'receipt_rows':0,'repair_allowed':False}
    n=g.execute('SELECT count(*) FROM fm_collector_receipts_dev').fetchone()[0]
    if n>MAX_ROWS:raise ValueError('receipt audit row limit exceeded')
    if g.execute('SELECT count(*) FROM fm_collector_dispositions_dev').fetchone()[0]>50*n:raise ValueError('invalid disposition count')
    if g.execute('SELECT 1 FROM fm_collector_dispositions_dev d LEFT JOIN fm_collector_receipts_dev r ON r.row_id=d.row_id WHERE r.row_id IS NULL LIMIT 1').fetchone():raise ValueError('orphan disposition')
    origin=g.execute('SELECT archive_id,last_id,rows_seen,stored,duplicates,conflicts,too_close,unreadable,out_of_scope,unmatched FROM fm_collector_receipt_origin_dev WHERE slot=1').fetchone()
    if origin is None or origin[0]!=archive:raise ValueError('missing or invalid receipt origin')
    _,before,prefix,*baseline=origin
    if not 0<=prefix<=seen or not 0<=before<=last or n!=seen-prefix:raise ValueError('invalid ledger origin or receipt count')
    if (prefix==0)!=(before==0):raise ValueError('inconsistent undocumented prefix')
    rows=c.execute('SELECT id,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,motivo,ora_fonte FROM letture WHERE id>? AND id<=? AND osservata_utc>=? ORDER BY id',(before,last,start))
    counts=collections.Counter({k:0 for k in OUTCOMES});unmatched=0;details=[];exceptions=0;digest=hashlib.sha256();previous=before;ordinal=prefix;last_hash=None
    for row_id,prev,seq,aid,fp,matched in g.execute('SELECT row_id,previous_id,ordinal,archive_id,anchor_sha256,matched FROM fm_collector_receipts_dev ORDER BY ordinal'):
        ordinal+=1
        if prev!=previous or seq!=ordinal or aid!=archive or not previous<row_id<=last:raise ValueError('receipt chain mismatch')
        original=rows.fetchone()
        if original is None or original[0]!=row_id or fingerprint(original)!=fp:raise ValueError('source row or fingerprint mismatch')
        dispositions=list(g.execute('SELECT binding_id,outcome FROM fm_collector_dispositions_dev WHERE row_id=? ORDER BY binding_id',(row_id,)))
        if len(dispositions)!=matched or not 0<=matched<=50 or len({d[0] for d in dispositions})!=matched:raise ValueError('disposition count mismatch')
        if not matched:unmatched+=1
        for binding,outcome in dispositions:
            if type(binding) is not int or binding<=0 or outcome not in OUTCOMES:raise ValueError('invalid disposition')
            counts[outcome]+=1
        exceptional=not matched or any(d[1]!='STORED_VALID' for d in dispositions)
        if exceptional:
            exceptions+=1
            if len(details)<max_details:details.append({'collector_id':row_id,'ordinal':seq,'anchor_sha256':fp,'dispositions':[{'binding_id':b,'outcome':o} for b,o in dispositions],'unmatched':not matched})
        digest.update(canonical([row_id,prev,seq,aid,fp,matched,dispositions])+b'\n');previous=row_id;last_hash=fp
    if rows.fetchone() is not None or ordinal!=seen or previous!=last or (n and last_hash!=anchor):raise ValueError('ledger does not reach checkpoint or source scope differs')
    actual=[sum(counts[k] for k in OUTCOMES[:3]),counts['DUPLICATE']+counts['CONFLICT'],counts['CONFLICT'],counts['TOO_CLOSE'],counts['UNREADABLE'],counts['OUT_OF_SCOPE']+counts['HISTORICAL_SCOPE'],unmatched]
    if [a+b for a,b in zip(actual,baseline)]!=totals:raise ValueError('checkpoint aggregate mismatch')
    return {'status':'PARTIAL_PREFIX' if prefix else 'LEDGER_MATCH_OBSERVED_DEV','checkpoint_rows_seen':seen,'undocumented_prefix':prefix,'receipt_rows':n,'outcomes':dict(counts),'unmatched':unmatched,'exception_rows':exceptions,'details':details,'omitted_details':exceptions-len(details),'ledger_sha256':digest.hexdigest(),'repair_allowed':False}

def audit(bundle,manifest_sha256,max_details=1000):
    if not isinstance(manifest_sha256,str) or len(manifest_sha256)!=64 or any(x not in '0123456789abcdef' for x in manifest_sha256):raise ValueError('trusted manifest digest required')
    d=pathlib.Path(bundle);m=verify(d,manifest_sha256)
    with closing(ro(d.resolve()/'geo.sqlite')) as g,closing(ro(d.resolve()/'collector.sqlite')) as c:
        g.execute('BEGIN');c.execute('BEGIN');r=audit_db(g,c,max_details)
    if verify(d,manifest_sha256)!=m:raise ValueError('backup changed during audit')
    r.update(schema='swissfm_receipt_audit_dev_v1',qualification='NONE',manifest_sha256=manifest_sha256,restore_allowed=False,limitations=['Only checkpointed rows since ledger migration; no retroactive attribution. Malformed pages rejected before processing have no receipt.', 'Receipt matches exported row fingerprint and reported binding disposition, not physical measurement, authentication or proof of sample persistence after later edits.', 'No automatic replay, no retention or deletion, trusted offline backup only.'])
    r['report_sha256']=hashlib.sha256(canonical(r)).hexdigest();return r

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('bundle');p.add_argument('--manifest-sha256',required=True);p.add_argument('--max-details',type=int,default=1000);a=p.parse_args()
    try:r=audit(a.bundle,a.manifest_sha256,a.max_details)
    except (OSError,ValueError,TypeError,KeyError,sqlite3.Error) as e:
        print(f'NO-GO: {e}',file=sys.stderr);return 1
    print(json.dumps(r,ensure_ascii=False,sort_keys=True,indent=2));return 0 if r['status']=='LEDGER_MATCH_OBSERVED_DEV' else 2
if __name__=='__main__':sys.exit(main())
