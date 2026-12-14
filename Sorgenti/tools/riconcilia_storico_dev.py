#!/usr/bin/env python3
"""Audit sealed paired recovery archives. No writes, replay, restore or authorization."""
import argparse
import hashlib
import json
import pathlib
import sqlite3
import sys
from contextlib import closing
sys.dont_write_bytecode = True
ROOT = pathlib.Path(__file__).resolve().parent
if any(p.name == '__pycache__' or p.suffix in ('.pyc', '.pyo') for p in ROOT.rglob('*')):
    raise SystemExit('NO-GO: unverified bytecode under tools')
sys.path.insert(0, str(ROOT))
from disaster_recovery_dev import verify, ro, sha, unique
from riconcilia_dev import merge, utc

FORMAT = 'swissfm_historical_reconciliation_dev_v1'
MAX_ROWS = 200_000
MAX_MAPPING = 1000
FIELDS = {'codice','point_id','binding_id','portfolio_id','building_id','unit','topic','value_key'}


def canonical(obj):
    return json.dumps(obj, ensure_ascii=False, sort_keys=True, separators=(',', ':'), allow_nan=False).encode('utf-8')


def mappings(plan):
    if not isinstance(plan,list) or not 1 <= len(plan) <= MAX_MAPPING:
        raise ValueError('mapping count outside 1..1000')
    seen = [set() for _ in range(4)]
    for m in plan:
        if not isinstance(m,dict) or set(m) != FIELDS:
            raise ValueError('mapping fields invalid')
        for k in ('point_id','binding_id','portfolio_id','building_id'):
            if type(m[k]) is not int or not 0 < m[k] < 2**63:
                raise ValueError('invalid mapping identifier')
        for k,limit in [('codice',200),('unit',80),('topic',200),('value_key',80)]:
            v=m[k]
            if not isinstance(v,str) or len(v)>limit or (k!='value_key' and not v.strip()) or any(ord(x)<32 for x in v):
                raise ValueError('invalid mapping text')
        for s,v in zip(seen,(m['codice'],m['point_id'],m['binding_id'],(m['topic'],m['value_key']))):
            if v in s: raise ValueError('ambiguous mapping; explicit one-to-one only')
            s.add(v)
    return sorted(plan,key=lambda m:m['codice'])


def scope(g,m,start,end):
    p=g.execute('SELECT portfolio_id,building_id,unit_code FROM fm_telemetry_points_v031 WHERE id=?',(m['point_id'],)).fetchone()
    if p!=(m['portfolio_id'],m['building_id'],m['unit']): raise ValueError('point scope/unit mismatch')
    b=g.execute('SELECT portfolio_id,point_id,topic,value_key,state,created_at_utc,retired_at_utc FROM fm_telemetry_live_bindings_v0430 WHERE id=?',(m['binding_id'],)).fetchone()
    if b is None or b[:4]!=(m['portfolio_id'],m['point_id'],m['topic'],m['value_key']) or utc(b[5])>start:
        raise ValueError('binding mismatch or created after period start')
    if (b[4]=='ACTIVE' and b[6] is not None) or (b[4]=='RETIRED' and (b[6] is None or utc(b[6])<end)) or b[4] not in ('ACTIVE','RETIRED'):
        raise ValueError('binding does not cover full period')
    # Membership uses inclusive civil dates in existing schema; check all UTC dates touched.
    import datetime as dt
    last=(dt.datetime.strptime(end,'%Y-%m-%dT%H:%M:%SZ')-dt.timedelta(seconds=1)).date().isoformat()
    n=g.execute('SELECT count(*) FROM portfolio_buildings WHERE portfolio_id=? AND building_id=? AND valid_from<=? AND (valid_to IS NULL OR valid_to>=?)',(m['portfolio_id'],m['building_id'],start[:10],last)).fetchone()[0]
    overlaps=g.execute('SELECT count(*) FROM portfolio_buildings WHERE portfolio_id=? AND building_id=? AND valid_from<=? AND (valid_to IS NULL OR valid_to>=?)',(m['portfolio_id'],m['building_id'],last,start[:10])).fetchone()[0]
    if n!=1 or overlaps!=1: raise ValueError('unique full-period membership required')


def audit(bundle,plan,start,end,manifest_digest,*,max_details=1000):
    if type(max_details) is not int or not 0<=max_details<=10000: raise ValueError('detail limit invalid')
    if utc(start)>=utc(end): raise ValueError('invalid half-open period')
    if not isinstance(manifest_digest,str) or len(manifest_digest)!=64: raise ValueError('independent manifest digest required')
    plan=mappings(plan); d=pathlib.Path(bundle)
    manifest=verify(d,manifest_digest); cp=manifest['checkpoint']; last=cp['last_id']; initial=utc(cp['from_utc'])
    if start<initial: raise ValueError('period precedes checkpoint configured start')
    counts=dict.fromkeys(('match_observed','collector_only_traversed','collector_only_pending','match_pending','geo_only','value_diff','quality_diff','binding_diff','reset_flag','mapping_diff','time_evidence_diff','source_event_diff','unmapped_collector'),0)
    details=[]; points=[]; digest=hashlib.sha256(); total=0
    with closing(ro(d/'collector.sqlite')) as c,closing(ro(d/'geo.sqlite')) as g:
        for conn in (c,g): conn.execute('BEGIN')
        # Same predicate as Collector Web.cs durable export; IDs need not be contiguous.
        traversed=c.execute('SELECT count(*) FROM letture WHERE id<=? AND osservata_utc>=?',(last,initial)).fetchone()[0]
        expected=cp['counts']['rows_seen']
        count_match=traversed==expected
        overall=c.execute('SELECT count(*) FROM letture WHERE osservata_utc>=? AND osservata_utc<?',(start,end)).fetchone()[0]
        if overall>MAX_ROWS: raise ValueError('Collector row budget exceeded; split period')
        mapped=0
        for m in plan:
            scope(g,m,start,end)
            local=dict.fromkeys(counts,0)
            a=c.execute('SELECT osservata_utc,id,valore_milli,qualita,indirizzo,valore_chiave,motivo,ora_fonte FROM letture WHERE codice=? AND osservata_utc>=? AND osservata_utc<? ORDER BY osservata_utc',(m['codice'],start,end))
            b=g.execute('SELECT observed_at_utc,id,value_milli,quality,evidence_ref,reset_flag,source_event_id FROM fm_telemetry_samples_v031 WHERE point_id=? AND observed_at_utc>=? AND observed_at_utc<? ORDER BY observed_at_utc',(m['point_id'],start,end))
            evidence='Lettura automatica, collegamento n. '+str(m['binding_id'])
            for x,y in merge(a,b):
                total+=1
                if total>MAX_ROWS: raise ValueError('combined row budget exceeded; split period')
                t=utc((x or y)[0]); mapped+=int(x is not None)
                if x is not None and (x[1]<=0 or type(x[2]) is not int or x[3] not in ('VALID','SUSPECT','REJECTED')): raise ValueError('invalid Collector row')
                if y is not None and (y[1]<=0 or type(y[2]) is not int or y[3] not in ('VALID','SUSPECT','REJECTED')): raise ValueError('invalid Geo row')
                if x is None: status='geo_only'
                elif x[4:6]!=(m['topic'],m['value_key']): status='mapping_diff'
                elif y is None: status='collector_only_traversed' if x[1]<=last else 'collector_only_pending'
                elif y[4] not in (evidence,evidence+'; ORA_INCERTA'): status='binding_diff'
                elif (y[4].endswith('; ORA_INCERTA')) != (x[3]=='SUSPECT' and x[6]=='ORA_INCERTA' and x[7]=='ARRIVO'): status='time_evidence_diff'
                elif y[6]!='': status='source_event_diff'
                elif y[5]!=0: status='reset_flag'
                elif x[2]!=y[2]: status='value_diff'
                elif x[3]!=y[3]: status='quality_diff'
                else: status='match_observed' if x[1]<=last else 'match_pending'
                local[status]+=1; counts[status]+=1
                digest.update(canonical([m['codice'],m['point_id'],status,x,y])+b'\n')
                if status!='match_observed' and len(details)<max_details:
                    details.append({'status':status,'code':m['codice'],'point_id':m['point_id'],'utc':t,'collector_id':x[1] if x else None,'geo_id':y[1] if y else None,'collector_milli':x[2] if x else None,'geo_milli':y[2] if y else None,'collector_quality':x[3] if x else None,'geo_quality':y[3] if y else None})
            cc=c.execute('SELECT count(*) FROM conflitti_letture WHERE codice=? AND osservata_utc>=? AND osservata_utc<?',(m['codice'],start,end)).fetchone()[0]
            gc=g.execute('SELECT count(*) FROM fm_live_conflicts_dev q JOIN fm_telemetry_samples_v031 s ON s.id=q.sample_id WHERE s.point_id=? AND s.observed_at_utc>=? AND s.observed_at_utc<?',(m['point_id'],start,end)).fetchone()[0]
            points.append({'mapping':m,'counts':local,'collector_conflicts':cc,'geo_conflicts':gc})
        unmapped=overall-mapped
        if unmapped<0: raise ValueError('mapping counted rows multiple times')
        codes={m['codice'] for m in plan}
        # Preserve individually identifiable unmapped exceptions as well, without guessing a Geo point.
        for x in c.execute('SELECT osservata_utc,id,valore_milli,qualita,codice,indirizzo,valore_chiave FROM letture WHERE osservata_utc>=? AND osservata_utc<? ORDER BY id',(start,end)):
            if x[4] in codes: continue
            total+=1
            if total>MAX_ROWS: raise ValueError('combined row budget exceeded; split period')
            utc(x[0]);counts['unmapped_collector']+=1
            digest.update(canonical(['unmapped_collector',x])+b'\n')
            if len(details)<max_details: details.append({'status':'unmapped_collector','code':x[4],'point_id':None,'utc':x[0],'collector_id':x[1],'geo_id':None,'collector_milli':x[2],'geo_milli':None,'collector_quality':x[3],'geo_quality':None})
        if counts['unmapped_collector']!=unmapped: raise ValueError('unmapped count mismatch')
        all_pending=c.execute('SELECT count(*) FROM letture WHERE id>? AND osservata_utc>=? AND osservata_utc<?',(last,start,end)).fetchone()[0]
    if verify(d,manifest_digest)!=manifest: raise ValueError('bundle changed during audit')
    differences=sum(v for k,v in counts.items() if k not in ('match_observed','match_pending','collector_only_pending','unmapped_collector'))
    pending=counts['match_pending']+counts['collector_only_pending']
    conflicts=sum(p['collector_conflicts']+p['geo_conflicts'] for p in points)
    empty=sum(not sum(p['counts'].values()) for p in points)
    status=('DIFFERENCES' if differences or conflicts or not count_match else 'INCOMPLETE_SCOPE' if unmapped or empty or not total else 'PENDING' if pending else 'MATCH_OBSERVED_DEV')
    out={'schema':FORMAT,'status':status,'qualification':'NONE','repair_allowed':False,'restore_allowed':False,
         'manifest_sha256':manifest_digest,'archive_id':cp['archive_id'],'last_id':last,'start_inclusive':start,'end_exclusive':end,
         'checkpoint_rows_seen':expected,'observed_traversed_rows':traversed,'checkpoint_count_match':count_match,
         'checkpoint_exclusion_counters':cp['counts'],'counts':counts,'points':points,'unmapped_collector_rows':unmapped,
         'pending_rows':pending,'collector_rows_beyond_checkpoint':all_pending,'empty_points':empty,'conflicts':conflicts,'details':details,'omitted_details':total-counts['match_observed']-len(details),
         'rows_sha256':digest.hexdigest(),'mapping_sha256':hashlib.sha256(canonical(plan)).hexdigest(),
         'limitations':['Local sealed backup and operator-supplied mapping only; current binding history and UTC membership checked, not historical configuration or unit proof in Collector.',
         'Checkpoint counts are global and aggregate; cannot assign exclusion reasons to individual rows or prove delivery. IDs may have gaps.',
         'Matching values and evidence text do not prove Collector origin; MQTT/manual events can coexist. Geo-only is not proof of corruption. Geo recomputes quality; a difference is a review item, not proof of corruption.',
         'No proof of measurement completeness, pre-acquisition loss, cryptographic authenticity or legal compliance; no automatic replay. Details capped; digest covers compared and unmapped rows, not conflict-table contents (covered by bundle manifest).']}
    out['report_sha256']=hashlib.sha256(canonical(out)).hexdigest()
    return out


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('bundle');p.add_argument('mapping',type=pathlib.Path);p.add_argument('--start',required=True);p.add_argument('--end',required=True);p.add_argument('--manifest-sha256',required=True);p.add_argument('--max-details',type=int,default=1000);a=p.parse_args()
    try:
        with a.mapping.open('rb') as f: raw=f.read(1024*1024+1)
        if len(raw)>1024*1024: raise ValueError('mapping file too large')
        r=audit(a.bundle,json.loads(raw,object_pairs_hook=unique),a.start,a.end,a.manifest_sha256,max_details=a.max_details)
        print(json.dumps(r,ensure_ascii=False,indent=2,sort_keys=True));return 0 if r['status']=='MATCH_OBSERVED_DEV' else 2
    except (OSError,ValueError,TypeError,KeyError,sqlite3.Error,RecursionError) as e:
        print(f'NO-GO: {e}',file=sys.stderr);return 1
if __name__=='__main__':sys.exit(main())
