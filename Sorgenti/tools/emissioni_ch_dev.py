#!/usr/bin/env python3
"""DEV: traceable electricity carbon estimate, never an audited GHG inventory."""
import argparse
import datetime as dt
import json
import pathlib
import re
import sqlite3
import sys
from contextlib import closing
from decimal import Decimal as D, localcontext, DecimalException

sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from bilancio_contatore_dev import balance_in_snapshot, utc
from baseline_cea_dev import canonical, sha, stamp
from tariffe_ch_dev import mapping_hash, read_json, estimate as tariff_estimate

METHODS = {'GRID_CONSUMPTION_OPERATIONAL', 'GRID_CONSUMPTION_LIFECYCLE', 'SUPPLIER_OPERATIONAL'}
FACTOR_UNITS = {'gCO2e/kWh': D('0.001'), 'kgCO2e/kWh': D(1)}


def fields(obj, names):
    if not isinstance(obj, dict) or set(obj) != set(names.split()):
        raise ValueError('schema non valido: ' + names)


def label(value):
    if not isinstance(value, str) or not value.strip() or len(value) > 500 or any(ord(c) < 32 for c in value):
        raise ValueError('identificativo o fonte non valida')
    return value


def digest(value):
    if not isinstance(value, str) or not re.fullmatch('[0-9a-f]{64}', value):
        raise ValueError('SHA-256 richiesto')
    return value


def factor(value):
    if not isinstance(value, str) or not re.fullmatch(r'[0-9]{1,7}(?:\.[0-9]{1,9})?', value):
        raise ValueError('fattore decimale non negativo, stringa, max 9 decimali')
    return D(value)


def exact(value):
    return format(value, 'f') if value is not None else None


def aligned(t):
    return 2018 <= t.year <= 2100 and t.minute % 15 == 0 and t.second == 0


def prepare(plan, a, b):
    fields(plan, 'id site_id boundary carrier country method gwp_basis mapping_sha256 versions')
    for k in ('id', 'site_id', 'boundary', 'gwp_basis'): label(plan[k])
    digest(plan['mapping_sha256'])
    if plan['carrier'] != 'ELECTRICITY' or plan['country'] != 'CH' or plan['method'] not in METHODS:
        raise ValueError('solo consumo elettrico CH e metodo esplicito supportato')
    if not aligned(a) or not aligned(b) or not dt.timedelta(0) < b-a <= dt.timedelta(days=32):
        raise ValueError('periodo UTC allineato a 15 min, massimo 32 giorni')
    if not isinstance(plan['versions'], list) or not 1 <= len(plan['versions']) <= 4096:
        raise ValueError('numero versioni non valido')
    ids = set(); versions = []
    for v in plan['versions']:
        fields(v, 'id valid_from_utc valid_until_utc value unit source source_version reference_period evidence_kind supplier')
        ident = label(v['id'])
        if ident in ids: raise ValueError('versione duplicata')
        ids.add(ident)
        for k in ('source', 'source_version', 'reference_period'): label(v[k])
        if v['evidence_kind'] not in ('SYNTHETIC', 'DECLARED_DOCUMENT'):
            raise ValueError('tipo evidenza non supportato')
        if plan['method'] == 'SUPPLIER_OPERATIONAL': label(v['supplier'])
        elif v['supplier'] is not None: raise ValueError('fornitore non ammesso per mix di rete')
        if v['unit'] not in FACTOR_UNITS: raise ValueError('unità fattore non supportata')
        lo, hi = utc(v['valid_from_utc']), utc(v['valid_until_utc'])
        if not aligned(lo) or not aligned(hi) or lo >= hi: raise ValueError('validità non allineata')
        f = factor(v['value']) * FACTOR_UNITS[v['unit']]
        if f > 100: raise ValueError('fattore oltre dominio DEV di 100 kgCO2e/kWh')
        versions.append((lo, hi, f, v))
    if len({v[3]['evidence_kind'] for v in versions}) != 1:
        raise ValueError('non mescolare fattori sintetici e documentali')
    versions.sort(key=lambda v:v[0])
    if any(x[1] > y[0] for x,y in zip(versions, versions[1:])): raise ValueError('validità sovrapposte')
    active = [v for v in versions if v[0] < b and v[1] > a]
    if not active or active[0][0] > a or active[-1][1] < b or any(x[1] != y[0] for x,y in zip(active, active[1:])):
        raise ValueError('periodo senza fattore valido; nessun fallback')
    return active


def estimate(path, config, plan, start, end):
    a,b = utc(start),utc(end)
    with localcontext() as ctx:
        ctx.prec = 60
        versions = prepare(plan,a,b)
        if not isinstance(config,dict) or config.get('unita') != 'kWh' or mapping_hash(config) != plan['mapping_sha256']:
            raise ValueError('mapping o unità contatore incompatibile')
        path = pathlib.Path(path).resolve(strict=True)
        with closing(sqlite3.connect(path.as_uri()+'?mode=ro', uri=True, timeout=5)) as conn:
            conn.execute('PRAGMA query_only=ON'); conn.execute('BEGIN')
            full = balance_in_snapshot(conn,config,start,end)
            events = sorted(((utc(e['utc']),e) for e in config['events']),key=lambda x:x[0]); pos=0
            rows=[]; known=0; kg=D(0)
            for lo,hi,f,v in versions:
                lo,hi=max(a,lo),min(b,hi); first=pos
                while pos < len(events) and events[pos][0] <= hi: pos+=1
                sub={**config,'events':[e for _,e in events[first:pos]]}
                z=balance_in_snapshot(conn,sub,stamp(lo),stamp(hi)); q=z['total_milli']
                amount=None
                if q is not None:
                    known+=q; amount=D(q)/1000*f; kg+=amount
                rows.append({'start_utc':stamp(lo),'end_utc':stamp(hi),'factor_id':v['id'],'factor_kgco2e_per_kwh':exact(f),'quantity_milli':q,'kgco2e':exact(amount),'meter_rows_sha256':z['rows_sha256']})
            complete=all(r['quantity_milli'] is not None for r in rows)
            if complete and (not full['complete'] or known != full['total_milli']): raise ValueError('bilancio non riconciliato')
            report={'method':'carbon_ch_dev_v1','status':'ESTIMATE_COMPLETE' if complete else 'INCOMPLETE','not_verified_inventory':True,'identity':{'site_id':plan['site_id'],'boundary':plan['boundary'],'carrier':'ELECTRICITY','country':'CH','archive_id':config['archive_id'],'sensor':config['codice'],'unit':'kWh'},'accounting_basis':plan['method'],'gwp_basis':plan['gwp_basis'],'evidence_kind':versions[0][3]['evidence_kind'],'start_utc':start,'end_utc':end,'factor_plan_sha256':sha(canonical(plan)),'mapping_sha256':mapping_hash(config),'counter_config_sha256':sha(canonical(config)),'meter_period':full,'factors':[v[3] for v in versions],'rows':rows,'complete_segments':sum(r['quantity_milli'] is not None for r in rows),'known_quantity_milli':known,'known_kgco2e':exact(kg),'total_quantity_milli':known if complete else None,'total_kgco2e':exact(kg) if complete else None,'total_tco2e':exact(kg/1000) if complete else None,'weighted_factor_kgco2e_per_kwh':exact(kg*1000/known) if complete and known else None,'limitations':['fattori e base GWP dichiarati, non autenticati; nessuna certificazione Scope 2 o inventario GHG','nessuna imputazione, nessun credito per esportazione, nessuna sottrazione di emissioni evitate','fattori lifecycle e operativi alternativi, non sommabili; solo consumo elettrico non negativo','nessuna incertezza statistica stimata; precisione decimale non equivale ad accuratezza fisica']}
            report['report_sha256']=sha(canonical(report)); return report


def combined(path,config,plan,contract,start,end):
    # Independent read snapshots are accepted ONLY if the complete counter evidence matches.
    carbon=estimate(path,config,plan,start,end)
    cost=tariff_estimate(path,config,contract,start,end)
    if carbon['identity'] != {**{k:cost['identity'][k] for k in ('site_id','boundary','carrier','archive_id','sensor','unit')},'country':'CH'} or carbon['meter_period'] != cost['meter_period'] or carbon['counter_config_sha256'] != cost['counter_config_sha256']:
        raise ValueError('perimetri o snapshot contatore incompatibili fra costi ed emissioni')
    if plan['method']=='SUPPLIER_OPERATIONAL' and any(v['supplier'] != cost['identity']['supplier'] for v in carbon['factors']):
        raise ValueError('fornitore fattore diverso dal contratto')
    complete=carbon['total_kgco2e'] is not None and cost['gross_chf'] is not None
    report={'method':'cost_carbon_ch_dev_v1','status':'ESTIMATE_COMPLETE' if complete else 'INCOMPLETE','not_invoice_or_inventory':True,'carbon':carbon,'cost':cost,'joint_totals':{'quantity_milli':carbon['total_quantity_milli'],'gross_chf':cost['gross_chf'],'kgco2e':carbon['total_kgco2e']} if complete else None}
    report['report_sha256']=sha(canonical(report));return report


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('archive');p.add_argument('mapping');p.add_argument('factors');p.add_argument('--contract');p.add_argument('--start',required=True);p.add_argument('--end',required=True);a=p.parse_args()
    try:
        args=(a.archive,read_json(a.mapping),read_json(a.factors))
        r=combined(*args,read_json(a.contract),a.start,a.end) if a.contract else estimate(*args,a.start,a.end)
        print(json.dumps(r,ensure_ascii=False,indent=2));return 0 if r['status']=='ESTIMATE_COMPLETE' else 2
    except (OSError,ValueError,TypeError,KeyError,sqlite3.Error,DecimalException,OverflowError) as e:
        print(f'NO-GO: {e}',file=sys.stderr);return 1

if __name__=='__main__':sys.exit(main())
