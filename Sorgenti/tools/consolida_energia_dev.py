#!/usr/bin/env python3
"""v0.4.44.14: one read-only electrical analysis on private SQLite snapshots.
Local operator CLI; never expose this executable as an HTTP command runner.
"""
import argparse
import csv
import json
import pathlib
import sqlite3
import sys
import tempfile
import time
from contextlib import closing
from decimal import DecimalException

sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import baseline_cea_dev as cea
import emissioni_ch_dev as carbon
import regressione_energia_dev as regression
from tariffe_ch_dev import read_json

MAX_DB = 256 * 1024 * 1024
MAX_PAYLOAD = 8 * 1024 * 1024
MODULES = ('consolida_energia_dev.py', 'baseline_cea_dev.py', 'emissioni_ch_dev.py',
           'tariffe_ch_dev.py', 'bilancio_contatore_dev.py', 'meteo_ch_dev.py', 'regressione_energia_dev.py')


def snapshot(source, target):
    """Online SQLite backup includes committed WAL; bounded private copy, not a raw file copy."""
    source = pathlib.Path(source).resolve(strict=True)
    if not source.is_file() or source.stat().st_size > MAX_DB:
        raise ValueError('archivio non regolare o oltre 256 MiB; usare un estratto verificato')
    deadline = time.monotonic() + 30
    with closing(sqlite3.connect(source.as_uri()+'?mode=ro', uri=True, timeout=2)) as src:
        src.execute('PRAGMA query_only=ON')
        page = src.execute('PRAGMA page_size').fetchone()[0]
        if page * src.execute('PRAGMA page_count').fetchone()[0] > MAX_DB:
            raise ValueError('archivio logico oltre limite')
        def progress(status, remaining, total):
            if total * page > MAX_DB or time.monotonic() > deadline:
                raise ValueError('snapshot oltre limite di dimensione o tempo')
        with closing(sqlite3.connect(target)) as dst:
            src.backup(dst, pages=256, progress=progress, sleep=.05)
            if dst.execute('PRAGMA quick_check(1)').fetchone() != ('ok',):
                raise ValueError('snapshot SQLite incoerente')
    if target.stat().st_size > MAX_DB:
        raise ValueError('snapshot oltre limite')


def run(archive, config, contract, factors, start, end, *, weather=None, weather_id=None,
        model=None, model_settings=None, split=None, regression_settings=None):
    # Validate optional input groups before opening any database.
    a, b = cea.utc(start), cea.utc(end)
    if not 0 < (b-a).total_seconds() <= 31*86400:
        raise ValueError('periodo massimo 31 giorni')
    group = (weather, weather_id, model, model_settings)
    has_cea = all(v is not None for v in group)
    if any(v is not None for v in group) != has_cea:
        raise ValueError('meteo, snapshot, modello e configurazione CEA richiesti insieme')
    if (split is None) != (regression_settings is None) or (split is not None and not has_cea):
        raise ValueError('regressione richiede CEA, confine e configurazione')
    if split is not None:
        mid = cea.utc(split)
        if not a < mid < b or mid.minute or mid.second or config['events']:
            raise ValueError('regressione: confine orario interno, nessun evento contatore nel periodo')
    if has_cea:
        if pathlib.Path(archive).resolve() == pathlib.Path(weather).resolve():
            raise ValueError('archivi collector e meteo distinti obbligatori')
        if any(model_settings[k] != contract[k] for k in ('site_id','boundary','carrier')):
            raise ValueError('CEA e contratto devono dichiarare lo stesso sito, perimetro e vettore')
    with tempfile.TemporaryDirectory(prefix='swissfm-consolidated-') as tmp:
        meter = pathlib.Path(tmp)/'meter.sqlite'
        snapshot(archive,meter)
        # All downstream engines read the same private committed meter snapshot.
        joint = carbon.combined(meter,config,factors,contract,start,end)
        cost, em = joint['cost'], joint['carbon']
        whole = cost['meter_period']
        baseline = fit = None
        training = validation = None
        if has_cea:
            w = pathlib.Path(tmp)/'weather.sqlite'; snapshot(weather,w)
            def compare(lo,hi):
                return cea.compare(w,weather_id,meter,config,model,model_settings,lo,hi)
            baseline = compare(start,end)
            if baseline['meter'] != whole:
                raise ValueError('bilancio CEA e costi/emissioni non riconciliato')
            if split is not None:
                # Do not fit on incomplete inputs; fail closed instead of inventing observations.
                training, validation = compare(start,split), compare(split,end)
                fit = regression.evaluate([training],[validation],regression_settings)
                if (not baseline['complete'] or not whole['complete'] or
                    training['meter']['total_milli']+validation['meter']['total_milli'] != whole['total_milli']):
                    raise ValueError('periodi di regressione non riconciliati')
    statuses = {'meter':'COMPLETE' if whole['complete'] else 'INCOMPLETE',
                'cost':cost['status'],'carbon':em['status'],
                'cea':'NOT_REQUESTED' if baseline is None else 'COMPLETE' if baseline['complete'] else 'INCOMPLETE',
                'regression':'NOT_REQUESTED' if fit is None else 'VALIDATED_DEV' if fit['validation_complete'] and fit['beats_constant_baseline_full_validation'] else 'NOT_VALIDATED'}
    complete = joint['status']=='ESTIMATE_COMPLETE' and statuses['cea']!='INCOMPLETE' and statuses['regression']!='NOT_VALIDATED'
    # Only expose full totals from each engine; do not substitute partial subtotals or modelled energy.
    summary = {'site_id':cost['identity']['site_id'],'boundary':cost['identity']['boundary'],
               'sensor':whole['sensor'],'start_utc':start,'end_utc':end,
               'energy_kwh':str(whole['total_milli']//1000)+'.'+str(whole['total_milli']%1000).zfill(3) if whole['complete'] else None,
               'gross_chf':cost['gross_chf'],'kgco2e':em['total_kgco2e'],
               'carbon_basis':em['accounting_basis'],'factor_evidence':em['evidence_kind'],
               'weather_mode':baseline['weather']['mode'] if baseline else None,
               'cea_kwh':baseline['full_period_model_kwh'] if baseline else None,
               'regression_rmse_kwh':fit['validation_metrics_on_domain']['rmse'] if fit and fit['validation_complete'] and fit['validation_metrics_on_domain'] else None,
               'statuses':statuses}
    payload = {'schema':'swissfm_energy_bundle_v1','status':'COMPLETE_DEV' if complete else 'INCOMPLETE_DEV',
               'not_verified':True,'summary':summary,'reports':{'joint':joint,'cea':baseline,'training':training,'validation':validation,'regression':fit},
               'inputs':{'mapping':config,'contract':contract,'factors':factors,'model_settings':model_settings,'regression_settings':regression_settings},
               'engine_hashes':{name:cea.sha((pathlib.Path(__file__).parent/name).read_bytes()) for name in MODULES},
               'limitations':['local operator report; not a certified invoice, inventory, savings assessment or fault diagnosis',
                              'hashes detect modifications but do not authenticate sources or author',
                              'meter and weather are separate database snapshots; selected weather revision verified by existing importer',
                              'max 31 days, 256 MiB per DB, electrical consumption only; regression optional, no events in its period',
                              'contains internal meter identities and contract data: protect the exported file']}
    raw = cea.canonical(payload)
    if len(raw)>MAX_PAYLOAD: raise ValueError('rapporto oltre 8 MiB')
    return {'format':'swissfm_energy_bundle_envelope_v1','payload':raw.decode('utf-8'),'sha256':cea.sha(raw)}


def main():
    p=argparse.ArgumentParser(description=__doc__)
    for k in ('archive','mapping','contract','factors'): p.add_argument(k)
    for k in ('start','end'): p.add_argument('--'+k,required=True)
    for k in ('weather','weather-id','model','model-settings','split','regression-settings'): p.add_argument('--'+k)
    a=p.parse_args()
    try:
        out=run(a.archive,read_json(a.mapping),read_json(a.contract),read_json(a.factors),a.start,a.end,
                weather=a.weather,weather_id=a.weather_id,model=cea.read_bounded(a.model,cea.MAX_BYTES) if a.model else None,
                model_settings=read_json(a.model_settings) if a.model_settings else None,split=a.split,
                regression_settings=read_json(a.regression_settings) if a.regression_settings else None)
        print(json.dumps(out,ensure_ascii=False,allow_nan=False));return 0 if json.loads(out['payload'])['status']=='COMPLETE_DEV' else 2
    except (OSError,ValueError,TypeError,KeyError,AttributeError,sqlite3.Error,DecimalException,OverflowError,csv.Error) as e:
        print(f'NO-GO: {e}',file=sys.stderr);return 1

if __name__=='__main__':sys.exit(main())
