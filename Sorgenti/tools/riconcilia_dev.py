#!/usr/bin/env python3
"""Offline DEV comparison, no writes to either database; no automatic repair or restore."""
import argparse, datetime, json, pathlib, sqlite3, sys
sys.dont_write_bytecode = True
from contextlib import closing

def ro(path):
    p=pathlib.Path(path).resolve(strict=True)
    if not p.is_file(): raise ValueError('database non valido')
    c=sqlite3.connect(p.as_uri()+'?mode=ro',uri=True,timeout=5)
    c.execute('PRAGMA query_only=ON');c.execute('BEGIN')
    return c

def utc(s):
    if not isinstance(s,str) or len(s)!=20: raise ValueError('timestamp UTC non canonico')
    d=datetime.datetime.strptime(s,'%Y-%m-%dT%H:%M:%SZ')
    if d.strftime('%Y-%m-%dT%H:%M:%SZ')!=s: raise ValueError('timestamp UTC non canonico')
    return s

def merge(a,b,key=lambda x:x[0]):
    a,b=iter(a),iter(b);x,y=next(a,None),next(b,None)
    while x is not None or y is not None:
        if y is None or (x is not None and key(x)<key(y)):
            yield x,None;x=next(a,None)
        elif x is None or key(y)<key(x):
            yield None,y;y=next(b,None)
        else:
            yield x,y;x,y=next(a,None),next(b,None)

def mapping_valid(m):
    if not isinstance(m,list) or not m: raise ValueError('mapping non vuoto obbligatorio')
    points=set(); codes=set()
    for r in m:
        if not isinstance(r,dict) or set(r)!={'codice','point_id','unita','topic','value_key'}: raise ValueError('mapping: campi obbligatori')
        if any(not isinstance(r[k],str) for k in ('codice','unita','topic','value_key')) or not all(r[k].strip() for k in ('codice','unita','topic')): raise ValueError('mapping non valido')
        if type(r['point_id']) is not int or r['point_id']<=0: raise ValueError('point_id non valido')
        if r['point_id'] in points or r['codice'] in codes: raise ValueError('mapping ambiguo: solo 1:1')
        points.add(r['point_id']);codes.add(r['codice'])

def reconcile(collector,geo,mapping,start,end,max_examples=20):
    mapping_valid(mapping);utc(start);utc(end)
    if start>=end or not 0<=max_examples<=1000: raise ValueError('intervallo o limite non valido')
    if pathlib.Path(collector).resolve()==pathlib.Path(geo).resolve(): raise ValueError('database distinti obbligatori')
    report={'mode':'read_only_diagnostic','start_inclusive':start,'end_exclusive':end,'points':[], 'repair_allowed':False,
            'limitations':['mapping storico e unità del Collector dichiarati dall’operatore; non memorizzati nelle letture','snapshot distinti: usare copie ferme e coerenti; nessuna atomicità tra database','solo confronto valore milli e qualità, non prova provenienza o perdita','Geo-only non significa lettura fantasma; può essere manuale o da altro produttore']}
    with closing(ro(collector)) as c,closing(ro(geo)) as g:
        # Pin each independently before reading any point. No claims of cross-database atomicity.
        archive=c.execute("SELECT valore FROM archivio_meta WHERE chiave='archivio_id'").fetchone()
        if not archive or not archive[0]: raise ValueError('identità archivio Collector mancante')
        report['archive_id']=archive[0]
        g.execute('SELECT count(*) FROM sqlite_schema').fetchone()
        for r in mapping:
            code,pid,unit,topic,vkey=(r[k] for k in ('codice','point_id','unita','topic','value_key'))
            target=g.execute('SELECT unit_code FROM fm_telemetry_points_v031 WHERE id=?',(pid,)).fetchone()
            if target is None or target[0]!=unit: raise ValueError(f'unità o punto Geo incompatibile: {pid}')
            counts=dict.fromkeys(('same','quality_diff','value_diff','collector_only','geo_only','mapping_mismatch'),0);examples=[]
            a=c.execute('SELECT osservata_utc,valore_milli,qualita,indirizzo,valore_chiave FROM letture WHERE codice=? AND osservata_utc>=? AND osservata_utc<? ORDER BY osservata_utc',(code,start,end))
            b=g.execute('SELECT observed_at_utc,value_milli,quality FROM fm_telemetry_samples_v031 WHERE point_id=? AND observed_at_utc>=? AND observed_at_utc<? ORDER BY observed_at_utc',(pid,start,end))
            for x,y in merge(a,b):
                if x is not None: utc(x[0])
                if y is not None: utc(y[0])
                if x is not None and (x[3],x[4])!=(topic,vkey): status='mapping_mismatch'
                elif x is None: status='geo_only'
                elif y is None: status='collector_only'
                elif x[1]!=y[1]: status='value_diff'
                elif x[2]!=y[2]: status='quality_diff'
                else: status='same'
                counts[status]+=1
                if status!='same' and len(examples)<max_examples: examples.append({'status':status,'utc':(x or y)[0],'collector_milli':x[1] if x else None,'geo_milli':y[1] if y else None,'collector_quality':x[2] if x else None,'geo_quality':y[2] if y else None})
            report['points'].append({'mapping':r,'counts':counts,'examples':examples,'has_data':bool(sum(counts.values()))})
    report['differences']=sum(sum(v for k,v in p['counts'].items() if k!='same') for p in report['points'])
    report['empty_points']=sum(not p['has_data'] for p in report['points'])
    report['decision']='DIFFERENCES' if report['differences'] else 'INCOMPLETE_NO_DATA' if report['empty_points'] else 'MATCH_OBSERVED'
    return report

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('collector');p.add_argument('geo');p.add_argument('mapping',type=pathlib.Path);p.add_argument('--start',required=True);p.add_argument('--end',required=True);p.add_argument('--max-examples',type=int,default=20);a=p.parse_args()
    try:
        r=reconcile(a.collector,a.geo,json.loads(a.mapping.read_text(encoding='utf-8')),a.start,a.end,a.max_examples);print(json.dumps(r,ensure_ascii=False,indent=2));sys.exit(0 if r['decision']=='MATCH_OBSERVED' else 2)
    except (OSError,ValueError,sqlite3.Error,KeyError,TypeError) as e:p.exit(1,f'NO-GO: {e}\n')
