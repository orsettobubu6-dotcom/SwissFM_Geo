#!/usr/bin/env python3
"""C01 DEV: reconcile a local consolidated report with an explicit Collector–Geo binding.
Read-only; no authorization, repair, report signing or claim of source authentication.
"""
import argparse
import datetime as dt
import hashlib
import json
import pathlib
import sqlite3
import sys
import tempfile
from contextlib import closing
from decimal import DecimalException
sys.dont_write_bytecode = True
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent))
from baseline_cea_dev import canonical, sha
from bilancio_contatore_dev import utc
from consolida_energia_dev import snapshot, MAX_PAYLOAD
from emissioni_ch_dev import combined, mapping_hash
from riconcilia_dev import merge, ro
from tariffe_ch_dev import read_json, label

FIELDS={'portfolio_id','building_id','egid','point_id','binding_id','channel_code','mapping_sha256','site_id','boundary','evidence'}


def strict_load(raw):
    def unique(pairs):
        out={}
        for k,v in pairs:
            if k in out: raise ValueError('chiave JSON duplicata')
            out[k]=v
        return out
    return json.loads(raw,object_pairs_hook=unique,parse_constant=lambda _: (_ for _ in ()).throw(ValueError('costante JSON non valida')))


def read_envelope(path):
    with open(path,'rb') as f: raw=f.read(2*MAX_PAYLOAD+1)
    if len(raw)>2*MAX_PAYLOAD: raise ValueError('file oltre limite')
    return strict_load(raw)


def unpack(env):
    if not isinstance(env,dict) or set(env)!={'format','payload','sha256'} or env['format']!='swissfm_energy_bundle_envelope_v1' or not isinstance(env['payload'],str):
        raise ValueError('envelope non valido')
    raw=env['payload'].encode('utf-8')
    if len(raw)>MAX_PAYLOAD or sha(raw)!=env['sha256']: raise ValueError('hash o dimensione non validi')
    p=strict_load(raw)
    if p['schema']!='swissfm_energy_bundle_v1' or p['not_verified'] is not True: raise ValueError('schema non valido')
    return p


def audit(collector,geo,association,env):
    if not isinstance(association,dict) or set(association)!=FIELDS: raise ValueError('schema associazione non valido')
    for k in ('portfolio_id','building_id','point_id','binding_id'):
        if type(association[k]) is not int or not 0<association[k]<=2**63-1: raise ValueError('identificativo numerico non valido')
    if association['egid'] is not None and (type(association['egid']) is not int or association['egid']<=0): raise ValueError('EGID non valido')
    for k in ('channel_code','site_id','boundary','evidence'): label(association[k])
    p=unpack(env);s=p['summary'];inputs=p['inputs'];cfg=inputs['mapping'];contract=inputs['contract'];factors=inputs['factors']
    if association['mapping_sha256']!=mapping_hash(cfg) or any(association[k]!=s[k] or association[k]!=contract[k] for k in ('site_id','boundary')) or s['sensor']!=cfg['codice']:
        raise ValueError('identità dichiarata del rapporto incompatibile')
    start,end=s['start_utc'],s['end_utc'];a,b=utc(start),utc(end)
    if not dt.timedelta(0)<b-a<=dt.timedelta(days=31): raise ValueError('periodo non valido')
    cp,gp=map(lambda x:pathlib.Path(x).resolve(strict=True),(collector,geo))
    if cp.samefile(gp): raise ValueError('archivi distinti obbligatori')
    with tempfile.TemporaryDirectory(prefix='swissfm-scope-') as tmp:
        cpath=pathlib.Path(tmp)/'collector.sqlite';gpath=pathlib.Path(tmp)/'geo.sqlite'
        snapshot(cp,cpath);snapshot(gp,gpath)
        expected=combined(cpath,cfg,factors,contract,start,end)
        if expected!=p['reports']['joint']: raise ValueError('rapporto costi/emissioni non riproducibile sulle letture attuali')
        meter=expected['cost']['meter_period'];em=expected['carbon'];cost=expected['cost']
        qty=meter['total_milli'];energy=None if qty is None else f'{qty//1000}.{qty%1000:03d}'
        summary={'energy_kwh':energy,'gross_chf':cost['gross_chf'],'kgco2e':em['total_kgco2e'],'carbon_basis':em['accounting_basis'],'factor_evidence':em['evidence_kind']}
        if any(s[k]!=v for k,v in summary.items()): raise ValueError('riepilogo non riconciliato')
        statuses={'meter':'COMPLETE' if meter['complete'] else 'INCOMPLETE','cost':cost['status'],'carbon':em['status']}
        if any(s['statuses'][k]!=v for k,v in statuses.items()): raise ValueError('stati del rapporto non riconciliati')
        pid,bid,point,binding=(association[k] for k in ('portfolio_id','building_id','point_id','binding_id'))
        with closing(ro(cpath)) as c,closing(ro(gpath)) as g:
            target=g.execute('''SELECT p.portfolio_id,p.building_id,p.channel_code,p.unit_code,p.reading_kind,p.state,p.origin,b.egid
                FROM fm_telemetry_points_v031 p JOIN buildings b ON b.id=p.building_id JOIN portfolios f ON f.id=p.portfolio_id WHERE p.id=?''',(point,)).fetchone()
            if target is None or target[:6]!=(pid,bid,association['channel_code'],cfg['unita'],'CUMULATIVE','ACTIVE') or target[6] not in ('METER','SENSOR') or target[7]!=association['egid']:
                raise ValueError('punto Geo o scope incompatibile')
            link=g.execute('SELECT portfolio_id,point_id,topic,value_key,state,created_at_utc FROM fm_telemetry_live_bindings_v0430 WHERE id=?',(binding,)).fetchone()
            if link is None or link[:5]!=(pid,point,cfg['topic'],cfg['value_key'],'ACTIVE') or utc(link[5])>a:
                raise ValueError('collegamento Geo incompatibile o creato dopo inizio')
            memberships=g.execute('SELECT valid_from,valid_to FROM portfolio_buildings WHERE portfolio_id=? AND building_id=? AND valid_from<=? AND (valid_to IS NULL OR valid_to>=?)',(pid,bid,a.date().isoformat(),b.date().isoformat())).fetchall()
            if len(memberships)!=1: raise ValueError('membership unica valida per intero periodo UTC obbligatoria')
            # Both endpoint readings matter for cumulative energy. Compare inclusively, unlike the legacy half-open diagnostic.
            ar=c.execute('SELECT osservata_utc,valore_milli,qualita,indirizzo,valore_chiave FROM letture WHERE codice=? AND osservata_utc>=? AND osservata_utc<=? ORDER BY osservata_utc',(cfg['codice'],start,end))
            br=g.execute('SELECT observed_at_utc,value_milli,quality,evidence_ref,reset_flag FROM fm_telemetry_samples_v031 WHERE point_id=? AND observed_at_utc>=? AND observed_at_utc<=? ORDER BY observed_at_utc',(point,start,end))
            counts=dict.fromkeys(('match','collector_only','geo_only','value_diff','quality_diff','binding_diff','reset_flag','mapping_diff'),0)
            digest=hashlib.sha256();evidence='Lettura automatica, collegamento n. '+str(binding)
            for x,y in merge(ar,br):
                if sum(counts.values())>=2_000_000: raise ValueError('limite letture superato')
                utc((x or y)[0]);digest.update(canonical([x,y])+b'\n')
                if x is None: k='geo_only'
                elif y is None: k='collector_only'
                elif x[3:]!=(cfg['topic'],cfg['value_key']): k='mapping_diff'
                elif y[3] not in (evidence,evidence+'; ORA_INCERTA'): k='binding_diff'
                elif y[4]!=0: k='reset_flag'
                elif x[1]!=y[1]: k='value_diff'
                elif x[2]!=y[2]: k='quality_diff'
                else: k='match'
                counts[k]+=1
            conflicts_geo=g.execute('''SELECT count(*) FROM fm_live_conflicts_dev q JOIN fm_telemetry_samples_v031 t ON t.id=q.sample_id WHERE t.point_id=? AND t.observed_at_utc>=? AND t.observed_at_utc<=?''',(point,start,end)).fetchone()[0]
            conflict_table=c.execute("SELECT 1 FROM sqlite_schema WHERE type='table' AND name='conflitti_letture'").fetchone()
            conflicts_collector=None if conflict_table is None else c.execute('SELECT count(*) FROM conflitti_letture WHERE codice=? AND osservata_utc>=? AND osservata_utc<=?',(cfg['codice'],start,end)).fetchone()[0]
    differences=sum(v for k,v in counts.items() if k!='match')
    status='DIFFERENCES' if differences or conflicts_geo or conflicts_collector else 'INCOMPLETE' if not meter['complete'] or expected['status']!='ESTIMATE_COMPLETE' or not counts['match'] or conflicts_collector is None else 'MATCH_OBSERVED_DEV'
    out={'schema':'swissfm_scope_audit_dev_v1','status':status,'association':association,'association_sha256':sha(canonical(association)),
         'report_sha256':env['sha256'],'rows_comparison_sha256':digest.hexdigest(),'counts':counts,'conflicts_geo':conflicts_geo,'conflicts_collector':conflicts_collector,
         'start_utc':start,'end_utc':end,'energy_cost_carbon_reproduced':True,'cea_regression_verified':False,'authorization_granted':False,'repair_allowed':False,
         'limitations':['operator declaration; Geo has no verified instance identity; equal IDs do not authenticate database or origin',
                        'separate SQLite snapshots, no distributed atomicity; only current active binding and UTC membership coverage checked',
                        'automatic evidence text does not distinguish MQTT and Collector; matching observed rows only, no proof of delivery completeness',
                        'checks known reading conflict tables, not every quarantine or producer event; no legal billing or regulatory qualification',
                        'CEA and regression not recalculated; no access grant or server import']}
    out['audit_sha256']=sha(canonical(out));return out


def main():
    p=argparse.ArgumentParser(description=__doc__)
    for k in ('collector','geo','association','report'):p.add_argument(k)
    a=p.parse_args()
    try:
        r=audit(a.collector,a.geo,read_json(a.association),read_envelope(a.report));print(json.dumps(r,ensure_ascii=False,indent=2));return 0 if r['status']=='MATCH_OBSERVED_DEV' else 2
    except (OSError,ValueError,TypeError,KeyError,AttributeError,sqlite3.Error,DecimalException,OverflowError,RecursionError) as e:
        print(f'NO-GO: {e}',file=sys.stderr);return 1
if __name__=='__main__':sys.exit(main())
