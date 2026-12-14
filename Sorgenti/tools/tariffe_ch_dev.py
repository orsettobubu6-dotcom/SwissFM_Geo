#!/usr/bin/env python3
"""DEV: estimate CHF costs from actual segmented cumulative counter intervals, read-only."""
import argparse
import datetime as dt
import json
import pathlib
import re
import sqlite3
import sys
from contextlib import closing
from decimal import Decimal as D, localcontext, ROUND_HALF_UP
from zoneinfo import ZoneInfo, ZoneInfoNotFoundError

sys.dont_write_bytecode = True
if __name__=='__main__':
    if any(p.name=='__pycache__' or p.suffix in ('.pyc','.pyo') for p in pathlib.Path(__file__).resolve().parent.rglob('*')):
        sys.exit('NO-GO: rimuovere bytecode locale non coperto dal manifesto')
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent))
from bilancio_contatore_dev import balance_in_snapshot, utc
from baseline_cea_dev import canonical, sha, stamp

CATEGORIES={'ENERGY','GRID','METERING','PUBLIC_LEVY','FEDERAL_LEVY','WATER','WASTEWATER','OTHER'}
UNITS={'ELECTRICITY':'kWh','WATER':'m3'}
MAX_FILE=2*1024*1024


def fields(x, names):
    if not isinstance(x,dict) or set(x)!=set(names.split()): raise ValueError('schema contratto non valido: '+names)


def label(x):
    if not isinstance(x,str) or not x.strip() or len(x)>500 or any(ord(c)<32 for c in x): raise ValueError('identificativo/evidenza non valido')
    return x


def dec(x,limit):
    if not isinstance(x,str) or not re.fullmatch(r'[0-9]{1,9}(?:\.[0-9]{1,6})?',x): raise ValueError('decimale non negativo (stringa, max 6 decimali) richiesto')
    v=D(x)
    if v>limit: raise ValueError('valore fuori dominio')
    return v


def money(x): return format(x.quantize(D('.01'),rounding=ROUND_HALF_UP),'f')
def exact(x): return format(x,'f')


def component(x,monthly=False):
    fields(x,'id category rate_chf vat_percent kind' if monthly else 'id category rate_chf vat_percent')
    ident=label(x['id']); cat=x['category']
    if cat not in CATEGORIES: raise ValueError('categoria tariffaria non supportata')
    if monthly and x['kind'] not in ('FIXED','DEMAND_15MIN'): raise ValueError('voce mensile non supportata')
    return ident,cat,dec(x['rate_chf'],D(10**9)),dec(x['vat_percent'],D(100))


def mapping_hash(config):
    # Bind contract to physical counter identity, not period-specific reset evidence.
    return sha(canonical({k:config[k] for k in ('archive_id','codice','topic','value_key','unita')}))


def grid(t,step): return t.year>=2018 and not t.second and not t.microsecond and t.minute%step==0


def prepare(contract, start, end):
    fields(contract,'contract_id supplier site_id boundary carrier currency timezone interval_minutes mapping_sha256 versions')
    for k in ('contract_id','supplier','site_id','boundary'): label(contract[k])
    if contract['currency']!='CHF' or contract['timezone']!='Europe/Zurich' or contract['carrier'] not in UNITS: raise ValueError('solo CHF / Europe/Zurich / elettricità o acqua')
    if not isinstance(contract['mapping_sha256'],str) or not re.fullmatch('[0-9a-f]{64}',contract['mapping_sha256']): raise ValueError('hash mapping obbligatorio')
    step=contract['interval_minutes']
    if type(step) is not int or step not in (15,60): raise ValueError('intervalli 15 o 60 minuti')
    if not grid(start,step) or not grid(end,step) or not dt.timedelta(0)<end-start<=dt.timedelta(days=32): raise ValueError('periodo allineato UTC, massimo 32 giorni, dal 2018')
    versions=contract['versions']
    if not isinstance(versions,list) or not 1<=len(versions)<=64: raise ValueError('versioni: 1..64')
    result=[]; ids=set()
    for v in versions:
        fields(v,'id valid_from_utc valid_until_utc evidence bands monthly_charges')
        vid=label(v['id']); label(v['evidence'])
        if vid in ids: raise ValueError('versione duplicata')
        ids.add(vid); a,b=utc(v['valid_from_utc']),utc(v['valid_until_utc'])
        if not grid(a,step) or not grid(b,step) or a>=b: raise ValueError('validità versione non allineata')
        if not isinstance(v['bands'],list) or not 1<=len(v['bands'])<=128: raise ValueError('fasce non valide')
        schedule={}; signature=None; band_ids=set()
        for band in v['bands']:
            fields(band,'id weekdays start_minute end_minute components'); bid=label(band['id'])
            if bid in band_ids: raise ValueError('fascia duplicata')
            band_ids.add(bid); days=band['weekdays']; lo,hi=band['start_minute'],band['end_minute']
            if not isinstance(days,list) or not days or any(type(d) is not int or not 0<=d<=6 for d in days) or len(days)!=len(set(days)): raise ValueError('giorni settimana non validi')
            if any(type(n) is not int or n%step for n in (lo,hi)) or not 0<=lo<hi<=1440: raise ValueError('confini fascia non allineati')
            if not isinstance(band['components'],list) or not 1<=len(band['components'])<=24: raise ValueError('componenti non valide')
            comps=[component(x) for x in band['components']]; keys=[x[0] for x in comps]
            if len(set(keys))!=len(keys): raise ValueError('componente duplicata')
            sig=sorted((i,c,t) for i,c,_,t in comps)
            if signature is not None and signature!=sig: raise ValueError('componenti/categorie/IVA incoerenti fra fasce (zero esplicito ammesso)')
            signature=sig
            for d in days:
                for m in range(lo,hi,step):
                    if (d,m) in schedule: raise ValueError('fasce sovrapposte')
                    schedule[d,m]=(bid,comps)
        if len(schedule)!=7*1440//step: raise ValueError('fasce incomplete')
        monthly=v['monthly_charges']
        if not isinstance(monthly,list) or len(monthly)>24: raise ValueError('voci mensili non valide')
        charges=[]; used={x[0] for x in signature}
        for x in monthly:
            c=component(x,True)
            if c[0] in used: raise ValueError('identificativo voce duplicato')
            used.add(c[0]); kind=x['kind']
            if kind=='DEMAND_15MIN' and (step!=15 or contract['carrier']!='ELECTRICITY'): raise ValueError('potenza: solo elettricità con intervalli di 15 minuti')
            charges.append((kind,c))
        result.append((a,b,vid,schedule,charges))
    result.sort(key=lambda x:x[0])
    if any(x[1]>y[0] for x,y in zip(result,result[1:])): raise ValueError('versioni sovrapposte')
    active=[v for v in result if v[0]<end and v[1]>start]
    if not active or active[0][0]>start or active[-1][1]<end or any(x[1]!=y[0] for x,y in zip(active,active[1:])): raise ValueError('periodo senza tariffa valida')
    tz=ZoneInfo('Europe/Zurich')
    if any(v[4] for v in active):
        local=start.astimezone(tz); nextmonth=local.replace(day=1,year=local.year+(local.month==12),month=1 if local.month==12 else local.month+1)
        if len(active)!=1 or (local.day,local.hour,local.minute,local.second)!=(1,0,0,0) or nextmonth.astimezone(dt.timezone.utc)!=end: raise ValueError('voci mensili: mese civile intero e versione unica obbligatori; nessun pro rata')
    return step,active,tz


def estimate(path, config, contract, start, end):
    a,b=utc(start),utc(end)
    with localcontext() as ctx:
        ctx.prec=60
        step,versions,tz=prepare(contract,a,b)
        if not isinstance(config,dict) or config.get('unita')!=UNITS[contract['carrier']] or mapping_hash(config)!=contract['mapping_sha256']: raise ValueError('mapping/unità non corrispondente al contratto')
        events=config.get('events')
        if not isinstance(events,list): raise ValueError('eventi non validi')
        path=pathlib.Path(path).resolve(strict=True)
        with closing(sqlite3.connect(path.as_uri()+'?mode=ro',uri=True,timeout=5)) as c:
            c.execute('PRAGMA query_only=ON');c.execute('BEGIN')
            full=balance_in_snapshot(c,config,start,end)
            event_times=sorted(((utc(ev['utc']),ev) for ev in events),key=lambda item:item[0]); event_index=0
            index=0; interval=dt.timedelta(minutes=step); t=a; rows=[]; totals={}; known=0; peak=None
            while t<b:
                u=t+interval
                while versions[index][1]<=t: index+=1
                _,_,vid,schedule,_=versions[index]; l=t.astimezone(tz)
                if l.second or l.minute%step: raise ValueError('confine locale non allineato')
                bid,comps=schedule[l.weekday(),l.hour*60+l.minute]
                first=event_index
                while event_index<len(event_times) and event_times[event_index][0]<=u: event_index+=1
                sub={**config,'events':[ev for _,ev in event_times[first:event_index]]}
                z=balance_in_snapshot(c,sub,stamp(t),stamp(u)); milli=z['total_milli']; amount=None
                if milli is not None:
                    known+=milli; q=D(milli)/1000; amount=D(0)
                    if step==15 and contract['carrier']=='ELECTRICITY': peak=max(peak if peak is not None else D(0),q*4)
                    for ident,cat,rate,tax in comps:
                        key=(vid,ident,cat,tax,'VARIABLE'); cost=q*rate; totals[key]=totals.get(key,D(0))+cost;amount+=cost
                rows.append({'start_utc':stamp(t),'end_utc':stamp(u),'local_start':l.isoformat(),'fold':l.fold,'version':vid,'band':bid,'quantity_milli':milli,'variable_net_chf_exact':exact(amount) if amount is not None else None,'meter_rows_sha256':z['rows_sha256']})
                t=u
            complete=all(r['quantity_milli'] is not None for r in rows)
            if complete and (not full['complete'] or known!=full['total_milli']): raise ValueError('bilancio segmentato non riconciliato')
            if complete:
                for kind,(ident,cat,rate,tax) in versions[0][4]:
                    totals[(versions[0][2],ident,cat,tax,kind)]=rate if kind=='FIXED' else peak*rate
            lines=[];tax_groups={};net=D(0)
            for (vid,ident,cat,tax,kind),amount in sorted(totals.items()):
                rounded=D(money(amount));net+=rounded;tax_groups[tax]=tax_groups.get(tax,D(0))+rounded
                lines.append({'version':vid,'component':ident,'category':cat,'kind':kind,'vat_percent':exact(tax),'net_chf_exact':exact(amount),'net_chf':money(rounded)})
            taxes=[{'vat_percent':exact(tax),'base_chf':money(base),'vat_chf':money(base*tax/100)} for tax,base in sorted(tax_groups.items())]
            vat=sum((D(x['vat_chf']) for x in taxes),D(0))
            report={'method':'tariff_ch_dev_v1','status':'ESTIMATE_COMPLETE' if complete else 'INCOMPLETE','not_invoice':True,'identity':{'contract_id':contract['contract_id'],'supplier':contract['supplier'],'site_id':contract['site_id'],'boundary':contract['boundary'],'carrier':contract['carrier'],'unit':config['unita'],'archive_id':config['archive_id'],'sensor':config['codice']},'start_utc':start,'end_utc':end,'interval_minutes':step,'expected_intervals':len(rows),'complete_intervals':sum(r['quantity_milli'] is not None for r in rows),'known_priced_quantity_milli':known,'total_quantity_milli':known if complete else None,'peak_15min_average_kw':exact(peak) if complete and peak is not None else None,'known_lines':lines,'known_net_chf':money(net),'vat_groups_on_known_lines':taxes,'net_chf':money(net) if complete else None,'vat_chf':money(vat) if complete else None,'gross_chf':money(net+vat) if complete else None,'contract_sha256':sha(canonical(contract)),'mapping_sha256':mapping_hash(config),'counter_config_sha256':sha(canonical(config)),'meter_period':full,'rows':rows,'limitations':['contratto, aliquote, perimetro e unità dichiarati; nessuna verifica metrologica o legale','stime non fatture; nessuna interpolazione, nessun pro rata','IVA su imponibili per aliquota dopo arrotondamento delle singole voci per versione al centesimo CHF (half-up); no arrotondamento contanti','fasce settimanali in ora civile, ore ripetute distinte in UTC; festività e tariffe dinamiche non supportate','potenza: massimo delle medie su 15 minuti, non picco istantaneo; nessun minimo contrattuale o ratchet','solo consumi cumulativi non negativi; niente esportazione, accumuli, scaglioni o compensazioni']}
            report['report_sha256']=sha(canonical(report));return report


def read_json(path):
    with open(path,'rb') as f: raw=f.read(MAX_FILE+1)
    if len(raw)>MAX_FILE: raise ValueError('JSON oltre limite')
    def unique(pairs):
        d={}
        for k,v in pairs:
            if k in d: raise ValueError('chiave JSON duplicata')
            d[k]=v
        return d
    return json.loads(raw,object_pairs_hook=unique,parse_constant=lambda _: (_ for _ in ()).throw(ValueError('costante JSON non valida')))


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('archive');p.add_argument('mapping');p.add_argument('contract');p.add_argument('--start',required=True);p.add_argument('--end',required=True);a=p.parse_args()
    try:
        r=estimate(a.archive,read_json(a.mapping),read_json(a.contract),a.start,a.end);print(json.dumps(r,ensure_ascii=False,indent=2));return 0 if r['gross_chf'] is not None else 2
    except (OSError,ValueError,TypeError,KeyError,sqlite3.Error,ZoneInfoNotFoundError) as e:
        print(f'NO-GO: {e}',file=sys.stderr);return 1

if __name__=='__main__':sys.exit(main())
