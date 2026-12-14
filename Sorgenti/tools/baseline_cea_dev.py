#!/usr/bin/env python3
"""DEV: pair CEA hourly simulation, SwissMetNet snapshot and cumulative meter data.
No interpolation, weather correction, model calibration or savings certification.
"""
import argparse
import csv
import datetime as dt
import hashlib
import io
import json
import pathlib
import re
import sqlite3
import sys
from contextlib import closing
from decimal import Decimal, InvalidOperation, localcontext

sys.dont_write_bytecode = True
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent))
from bilancio_contatore_dev import balance_in_snapshot, utc
from meteo_ch_dev import connect, read_snapshot

MAX_BYTES=20*1024*1024
HOUR=dt.timedelta(hours=1)
MODES=('EXACT_UTC','EXACT_CH_STANDARD','TYPICAL_CH_STANDARD')


def canonical(x):
    return json.dumps(x,sort_keys=True,separators=(',',':'),ensure_ascii=False,allow_nan=False).encode('utf-8')


def sha(x): return hashlib.sha256(x).hexdigest()


def stamp(x): return x.strftime('%Y-%m-%dT%H:%M:%SZ')


def number(x,lo,hi):
    if not isinstance(x,str) or len(x)>30 or not re.fullmatch(r'[+-]?[0-9]+(?:\.[0-9]+)?',x):
        raise ValueError('numero modello non valido')
    d=Decimal(x)
    if not lo<=d<=hi: raise ValueError('numero modello fuori dominio')
    return d


def key(t,mode):
    if mode=='TYPICAL_CH_STANDARD': return (t.month,t.day,t.hour)
    return (t.year,t.month,t.day,t.hour)


def load_model(raw,column,mode):
    if not isinstance(raw,bytes) or not 0<len(raw)<=MAX_BYTES or mode not in MODES:
        raise ValueError('file o convenzione temporale non supportata')
    if not isinstance(column,str) or not re.fullmatch(r'[A-Za-z0-9_]+_kWh',column):
        raise ValueError('colonna energia oraria esplicita in kWh obbligatoria')
    reader=csv.reader(io.StringIO(raw.decode('utf-8-sig'),newline=''),strict=True)
    header=next(reader,[])
    if len(header)>500 or len(header)!=len(set(header)) or not {'DATE',column,'T_ext_C'}<=set(header):
        raise ValueError('schema CEA atteso: DATE, colonna kWh, T_ext_C; separatore virgola')
    ix=[header.index(k) for k in ('DATE',column,'T_ext_C')]
    rows={};years=set()
    for n,row in enumerate(reader,1):
        if n>8784 or len(row)!=len(header): raise ValueError('numero righe o struttura CEA non valida')
        date=dt.datetime.strptime(row[ix[0]],'%Y-%m-%d %H:%M:%S')
        if date.strftime('%Y-%m-%d %H:%M:%S')!=row[ix[0]] or date.minute or date.second:
            raise ValueError('DATE senza offset, all’inizio dell’ora obbligatorio')
        if mode=='TYPICAL_CH_STANDARD' and date.month==2 and date.day==29:
            raise ValueError('anno tipo senza 29 febbraio richiesto')
        k=key(date,mode);years.add(date.year)
        if k in rows: raise ValueError('ora CEA duplicata')
        rows[k]=(number(row[ix[1]],0,10**9),number(row[ix[2]],-100,80))
    if len(years)!=1 or not rows: raise ValueError('un solo anno CEA non vuoto richiesto')
    if mode=='TYPICAL_CH_STANDARD' and len(rows)!=8760: raise ValueError('anno tipo completo (8760 ore) obbligatorio')
    return rows,years.pop()


def fmt(x): return format(x.quantize(Decimal('0.000001')),'f') if x is not None else None


def metrics(pairs):
    """Residual observed minus model; descriptive population RMSE, no fitted parameters."""
    n=len(pairs)
    if not n: return None
    with localcontext() as ctx:
        ctx.prec=60
        actual=sum((x for x,_ in pairs),Decimal(0));pred=sum((y for _,y in pairs),Decimal(0))
        residuals=[x-y for x,y in pairs]; rmse=(sum((v*v for v in residuals),Decimal(0))/n).sqrt()
        mae=sum((abs(v) for v in residuals),Decimal(0))/n
        return {'n':n,'observed_sum':fmt(actual),'model_sum':fmt(pred),'bias_observed_minus_model':fmt((actual-pred)/n),
                'mae':fmt(mae),'rmse':fmt(rmse),'nmbe_percent':fmt(100*(actual-pred)/actual) if actual>0 else None,
                'cvrmse_percent':fmt(100*rmse/(actual/n)) if actual>0 else None}


def compare(weather_db,snapshot,collector,config,raw,settings,start,end):
    a,b=utc(start),utc(end);duration=(b-a).total_seconds()
    if a.year<2018 or a.minute or a.second or b.minute or b.second or not 0<duration<=31*86400:
        raise ValueError('periodo UTC orario massimo 31 giorni, dal 2018')
    if not isinstance(settings,dict) or set(settings)!={'column','time_mode','site_id','boundary','carrier','mapping_evidence','model_id'}:
        raise ValueError('dichiarazione esplicita di sito, perimetro, vettore e modello obbligatoria')
    for v in settings.values():
        if not isinstance(v,str) or not v.strip() or len(v)>500 or any(ord(c)<32 for c in v): raise ValueError('metadati modello non validi')
    if settings['carrier'] not in ('ELECTRICITY','HEAT','COOLING') or config.get('unita')!='kWh':
        raise ValueError('vettore energetico dichiarato e contatore cumulativo kWh richiesti')
    mode=settings['time_mode']; model,year=load_model(raw,settings['column'],mode)
    with closing(connect(weather_db)) as c:
        c.execute('BEGIN');weather,source=read_snapshot(c,snapshot)
    hours=int(duration//3600);rows=[];pairs=[];temperature_pairs=[]
    # The entire meter series is pinned to a single read transaction, even with concurrent ingestion.
    path=pathlib.Path(collector).resolve(strict=True)
    with closing(sqlite3.connect(path.as_uri()+'?mode=ro',uri=True,timeout=5)) as c:
        c.execute('PRAGMA query_only=ON');c.execute('BEGIN')
        whole=balance_in_snapshot(c,config,start,end)
        events={}
        for ev in config['events']:
            instant=utc(ev['utc']); index=int(((instant-a).total_seconds()-1)//3600)
            events.setdefault(index,[]).append(ev)
        for i in range(hours):
            t=a+i*HOUR; e=t+HOUR; ts,te=stamp(t),stamp(e)
            # CEA start-of-hour; weather end-of-hour UTC. No DST or leap-day borrowing.
            local=t if mode=='EXACT_UTC' else t+HOUR
            sim=model.get(key(local,mode)); temp=weather.get(te,{}).get('tre200h0')
            sub=balance_in_snapshot(c,dict(config,events=events.get(i,[])),ts,te)
            measured=Decimal(sub['total_milli'])/1000 if sub['complete'] else None
            reasons=[]
            if measured is None: reasons.append('METER_INCOMPLETE')
            if sim is None: reasons.append('MODEL_MISSING')
            if temp is None: reasons.append('WEATHER_MISSING')
            obs_temp=Decimal(temp) if temp is not None else None
            if not reasons:
                pairs.append((measured,sim[0]));temperature_pairs.append((obs_temp,sim[1]))
            rows.append({'start_utc':ts,'end_utc':te,'observed_kwh':str(measured) if measured is not None else None,
                         'model_kwh':str(sim[0]) if sim else None,'observed_temp_c':temp,'model_temp_c':str(sim[1]) if sim else None,
                         'excluded':reasons,'meter_rows_sha256':sub['rows_sha256']})
    m=metrics(pairs); n=len(pairs); complete=n==hours
    # Temperature is not energy: no summing/normalizing temperatures as a ratio.
    temp_metrics=metrics(temperature_pairs)
    if temp_metrics: temp_metrics={k:temp_metrics[k] for k in ('n','bias_observed_minus_model','mae','rmse')}
    if complete and (not whole['complete'] or sum(Decimal(x['observed_kwh']) for x in rows)*1000!=whole['total_milli']):
        raise ValueError('bilancio orario e bilancio di periodo incoerenti')
    result={'method':'cea_weather_meter_compare_dev_v1','start':start,'end':end,'expected_hours':hours,'paired_hours':n,
            'complete':complete,'scope':'FULL_PERIOD' if complete else 'PAIRED_SUBSET_ONLY',
            'model':{'sha256':sha(raw),'year':year,'kind':'SIMULATION','settings':settings},'weather':source,
            'meter':whole,'energy_metrics_on_pairs_kwh':m,'temperature_metrics_on_pairs_c':temp_metrics,
            'full_period_observed_kwh':m['observed_sum'] if complete else None,'full_period_model_kwh':m['model_sum'] if complete else None,
            'rows':rows,'limitations':['mapping and station relevance declared by operator, not verified','CEA output not generated here; no climate correction or savings claim','no interpolation; exact meter endpoints; partial metrics may be biased','fixed UTC+1 is standard time, not Swiss civil DST','n denominator, descriptive metrics, not ASHRAE qualification']}
    result['report_sha256']=sha(canonical(result))
    return result


def read_bounded(path,limit):
    with open(path,'rb') as f: raw=f.read(limit+1)
    if len(raw)>limit: raise ValueError('file troppo grande')
    return raw


def main():
    p=argparse.ArgumentParser(description=__doc__)
    for name in ('weather_db','snapshot','collector','counter_config','model_csv','settings'): p.add_argument(name)
    p.add_argument('--start',required=True);p.add_argument('--end',required=True);a=p.parse_args()
    try:
        r=compare(a.weather_db,a.snapshot,a.collector,json.loads(read_bounded(a.counter_config,4*1024*1024)),read_bounded(a.model_csv,MAX_BYTES),json.loads(read_bounded(a.settings,8192)),a.start,a.end)
        print(json.dumps(r,ensure_ascii=False,indent=2,allow_nan=False));return 0 if r['complete'] else 2
    except (OSError,ValueError,TypeError,KeyError,AttributeError,sqlite3.Error,csv.Error,InvalidOperation) as e:
        print(f'NO-GO: {e}',file=sys.stderr);return 1
if __name__=='__main__':sys.exit(main())
