#!/usr/bin/env python3
"""DEV: fixed-base hourly energy signature from validated CEA comparison reports.
No causal inference, automated fault diagnosis, savings certification or extrapolation.
"""
import argparse
import json
import pathlib
import re
import sys
from decimal import Decimal as D, InvalidOperation, localcontext

sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from baseline_cea_dev import canonical, sha, utc, HOUR, metrics, read_bounded

MAX_REPORT_BYTES = 4 * 1024 * 1024
MAX_REPORTS = 48
MAX_HOURS = 8784
MIN_TRAIN = 168
MIN_VALID = 72
MIN_REGIME = 24


def number(s, lo, hi):
    if not isinstance(s, str) or len(s) > 40 or not re.fullmatch(r'[+-]?[0-9]+(?:\.[0-9]+)?', s):
        raise ValueError('numero decimale esplicito richiesto')
    x = D(s)
    if not lo <= x <= hi:
        raise ValueError('numero fuori dominio')
    return x


def hash_ok(s):
    return isinstance(s, str) and re.fullmatch('[0-9a-f]{64}', s) is not None


def settings(s):
    if not isinstance(s, dict) or set(s) != {'mode', 'heating_base_c', 'cooling_base_c'}:
        raise ValueError('configurazione firma energetica non valida')
    if s['mode'] not in ('HEATING', 'HEATING_COOLING'):
        raise ValueError('modalità non supportata')
    h = number(s['heating_base_c'], 0, 30)
    c = None
    if s['mode'] == 'HEATING_COOLING':
        c = number(s['cooling_base_c'], 0, 40)
        if c < h:
            raise ValueError('temperature di equilibrio sovrapposte')
    elif s['cooling_base_c'] is not None:
        raise ValueError('base raffrescamento inattesa')
    return h, c


def unpack(report):
    # Hash detects accidental modification; it does not establish authenticity.
    if not isinstance(report, dict) or report.get('method') != 'cea_weather_meter_compare_dev_v1':
        raise ValueError('rapporto baseline v1 richiesto')
    digest = report.get('report_sha256')
    if not hash_ok(digest) or sha(canonical({k:v for k,v in report.items() if k != 'report_sha256'})) != digest:
        raise ValueError('hash rapporto non corrispondente')
    a, b = utc(report['start']), utc(report['end'])
    n = report['expected_hours']; rows = report['rows']
    if (type(n) is not int or not 1 <= n <= 744 or b-a != n*HOUR or a.minute or a.second
        or not isinstance(rows, list) or len(rows) != n or report['paired_hours'] != n
        or report['complete'] is not True or report['scope'] != 'FULL_PERIOD'):
        raise ValueError('periodo orario completo obbligatorio')
    meter, weather, model = report['meter'], report['weather'], report['model']
    if (meter['complete'] is not True or meter['unit_declared'] != 'kWh' or meter['start_utc'] != report['start']
        or meter['end_utc'] != report['end'] or meter['covered_seconds'] != n*3600
        or type(meter['total_milli']) is not int or not hash_ok(meter['config_sha256'])
        or not hash_ok(meter['rows_sha256']) or not hash_ok(weather['sha256']) or not hash_ok(weather['snapshot'])):
        raise ValueError('provenienza o bilancio non valido')
    s = model['settings']
    if s['carrier'] not in ('HEAT', 'ELECTRICITY', 'COOLING') or weather['mode'] not in ('SYNTHETIC','HTTPS_FETCHED','LOCAL_UNVERIFIED'):
        raise ValueError('vettore o provenienza non supportati')
    # The same mapping hash includes events, intentionally conservative until persistent identity history exists.
    identity = {k: s[k] for k in ('site_id','boundary','carrier','mapping_evidence')}
    identity.update({k: meter[k] for k in ('archive_id','sensor','config_sha256')})
    identity.update({'station':weather['station'], 'weather_mode':weather['mode']})
    if any(not isinstance(v,str) or not v.strip() for v in identity.values()):
        raise ValueError('identità mancante')
    observations=[]
    for i,row in enumerate(rows):
        t=a+i*HOUR
        if utc(row['start_utc'])!=t or utc(row['end_utc'])!=t+HOUR or row['excluded']!=[] or not hash_ok(row['meter_rows_sha256']):
            raise ValueError('ora non valida o non confrontabile')
        y=number(row['observed_kwh'],0,10**12); x=number(row['observed_temp_c'],-100,80)
        observations.append((t,x,y))
    total=sum((r[2] for r in observations),D(0))
    if total*1000 != meter['total_milli'] or total != number(report['full_period_observed_kwh'],0,10**15):
        raise ValueError('totale osservato incoerente')
    return identity, observations, digest


def dataset(reports):
    if not isinstance(reports,list) or not 1 <= len(reports) <= MAX_REPORTS:
        raise ValueError('numero rapporti fuori limite')
    parts=[unpack(r) for r in reports]
    parts.sort(key=lambda p:p[1][0][0]); identity=parts[0][0]; rows=[]; hashes=[]
    for ident, obs, digest in parts:
        if ident != identity:
            raise ValueError('sito, contatore, mapping o stazione discordanti')
        if rows and obs[0][0] <= rows[-1][0]:
            raise ValueError('periodi sovrapposti o duplicati')
        rows.extend(obs); hashes.append(digest)
        if len(rows)>MAX_HOURS: raise ValueError('massimo 8784 ore per insieme')
    return identity, rows, hashes


def features(t,h,c):
    return [max(D(0),h-t)] + ([] if c is None else [max(D(0),t-c)])


def regime(t,h,c):
    return 'HEATING' if t<h else 'COOLING' if c is not None and t>c else 'NEUTRAL'


def dot(a,b):
    return sum((x*y for x,y in zip(a,b)),D(0))


def fit(rows,h,c):
    """Centered/scaled modified Gram-Schmidt QR in 50-digit Decimal arithmetic."""
    n=len(rows); regimes={k:0 for k in ('HEATING','NEUTRAL','COOLING')}
    for _,t,_ in rows: regimes[regime(t,h,c)]+=1
    if min(regimes[k] for k in (('HEATING','NEUTRAL') if c is None else regimes)) < MIN_REGIME:
        raise ValueError('regime termico sottorappresentato in addestramento')
    columns=list(zip(*(features(t,h,c) for _,t,_ in rows)))
    means=[sum(x,D(0))/n for x in columns]
    centered=[[x-m for x in col] for col,m in zip(columns,means)]
    norms=[dot(x,x).sqrt() for x in centered]
    if any(x<=D('0.000001') for x in norms): raise ValueError('predittore costante o quasi costante')
    cols=[[v/norm for v in x] for x,norm in zip(centered,norms)]
    q=[]; R=[[D(0)]*len(cols) for _ in cols]
    for j,col in enumerate(cols):
        u=list(col)
        for i,qi in enumerate(q):
            R[i][j]=dot(qi,u);u=[v-R[i][j]*w for v,w in zip(u,qi)]
        R[j][j]=dot(u,u).sqrt()
        if R[j][j]<D('0.0001'): raise ValueError('predittori quasi collineari')
        q.append([v/R[j][j] for v in u])
    ymean=sum((y for _,_,y in rows),D(0))/n; yc=[y-ymean for _,_,y in rows]
    z=[dot(qi,yc) for qi in q]; scaled=[D(0)]*len(cols)
    for i in reversed(range(len(cols))):
        scaled[i]=(z[i]-sum((R[i][j]*scaled[j] for j in range(i+1,len(cols))),D(0)))/R[i][i]
    slopes=[s/norm for s,norm in zip(scaled,norms)]
    intercept=ymean-dot(slopes,means)
    coeff=[intercept]+slopes
    # Only suppress roundoff below the numerical tolerance, never fit a constrained model by clipping.
    if any(v < -D('1e-20') for v in coeff): raise ValueError('coefficienti negativi: modello fisicamente non plausibile')
    return [max(D(0),v) for v in coeff], regimes


def predict(t,coef,h,c):
    return coef[0]+dot(coef[1:],features(t,h,c))


def evaluate(train,validation,config):
    with localcontext() as ctx:
        ctx.prec=50
        h,c=settings(config); identity,tr,th=dataset(train); ident,va,vh=dataset(validation)
        if identity != ident or tr[-1][0]>=va[0][0]: raise ValueError('validazione deve essere successiva e sullo stesso perimetro')
        if len(tr)<MIN_TRAIN or len(va)<MIN_VALID: raise ValueError('campioni insufficienti: 168/72 ore minime')
        coef,regimes=fit(tr,h,c); lo=min(x for _,x,_ in tr);hi=max(x for _,x,_ in tr)
        training_pairs=[(y,predict(t,coef,h,c)) for _,t,y in tr]
        baseline=sum((y for _,_,y in tr),D(0))/len(tr)
        rows=[];pairs=[];naive=[]
        for stamp,t,y in va:
            p=predict(t,coef,h,c) if lo<=t<=hi else None
            if p is not None: pairs.append((y,p));naive.append((y,baseline))
            rows.append({'start_utc':stamp.strftime('%Y-%m-%dT%H:%M:%SZ'),'temp_c':str(t),'observed_kwh':str(y),
                         'predicted_kwh':format(p,'.12f') if p is not None else None,
                         'residual_kwh':format(y-p,'.12f') if p is not None else None,
                         'status':'IN_DOMAIN' if p is not None else 'OUTSIDE_TRAIN_TEMPERATURE_RANGE'})
        vm=metrics(pairs); nm=metrics(naive); validation_gaps=int((va[-1][0]-va[0][0])/HOUR)+1-len(va)
        complete=len(pairs)==len(va) and validation_gaps==0
        # Use full-precision squared residuals rather than rounded display metrics for comparison.
        better=None if not complete else sum(( (y-p)**2 for y,p in pairs),D(0)) < sum(((y-p)**2 for y,p in naive),D(0))
        result={'method':'fixed_base_hourly_energy_signature_dev_v1','settings':config,'identity':identity,
                'training_report_sha256':th,'validation_report_sha256':vh,
                'training_hours':len(tr),'validation_hours':len(va),'training_regimes':regimes,
                'temperature_domain_c':[str(lo),str(hi)],'coefficients':{'base_kwh_per_hour':format(coef[0],'.12f'),
                'heating_kwh_per_Kh':format(coef[1],'.12f'),'cooling_kwh_per_Kh':format(coef[2],'.12f') if c is not None else None},
                'coefficients_decimal': [format(v,'f') for v in coef],
                'training_start_utc':tr[0][0].strftime('%Y-%m-%dT%H:%M:%SZ'),
                'training_end_utc':(tr[-1][0]+HOUR).strftime('%Y-%m-%dT%H:%M:%SZ'),
                'validation_start_utc':va[0][0].strftime('%Y-%m-%dT%H:%M:%SZ'),
                'validation_end_utc':(va[-1][0]+HOUR).strftime('%Y-%m-%dT%H:%M:%SZ'),
                'training_missing_hours_between_reports':int((tr[-1][0]-tr[0][0])/HOUR)+1-len(tr),
                'validation_missing_hours_between_reports':int((va[-1][0]-va[0][0])/HOUR)+1-len(va),
                'training_metrics':metrics(training_pairs),'validation_metrics_on_domain':vm,'naive_training_mean_metrics_on_domain':nm,
                'validation_in_domain_hours':len(pairs),'validation_complete':complete,
                'validation_scope':'FULL_PERIOD' if complete else 'IN_DOMAIN_SUBSET_ONLY',
                'beats_constant_baseline_full_validation':better,'rows':rows,
                'limitations':['descriptive fixed-base regression; thresholds are DEV policy, not normative',
                               'no model selection on validation; no extrapolation; gaps between reports allowed',
                               'temperature alone cannot explain occupancy, solar gains or operating changes',
                               'no confidence or prediction intervals; autocorrelation not modeled',
                               'source identity is declared, hashes are not signatures; no savings or fault certification',
                               'CEA model values are not predictors; complete comparison reports are a conservative input prerequisite']}
        result['report_sha256']=sha(canonical(result));return result


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--train',nargs='+',required=True);p.add_argument('--validate',nargs='+',required=True);p.add_argument('--settings',required=True);a=p.parse_args()
    try:
        def load(paths):
            if len(paths)>MAX_REPORTS: raise ValueError('troppi rapporti')
            return [json.loads(read_bounded(x,MAX_REPORT_BYTES)) for x in paths]
        r=evaluate(load(a.train),load(a.validate),json.loads(read_bounded(a.settings,8192)))
        print(json.dumps(r,ensure_ascii=False,indent=2,allow_nan=False));return 0 if r['validation_complete'] and r['beats_constant_baseline_full_validation'] else 2
    except (OSError,ValueError,TypeError,KeyError,AttributeError,InvalidOperation,OverflowError) as e:
        print(f'NO-GO: {e}',file=sys.stderr);return 1
if __name__=='__main__':sys.exit(main())
