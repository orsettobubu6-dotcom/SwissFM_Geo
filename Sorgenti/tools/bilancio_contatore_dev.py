#!/usr/bin/env python3
"""DEV read-only counter balance with explicit operator-confirmed events, no interpolation."""
import argparse, datetime, hashlib, json, pathlib, sqlite3, sys
sys.dont_write_bytecode = True
from contextlib import closing

LIMIT = 9_000_000_000_000_000
UNITS = frozenset(('kWh','m3','L','h','count'))
EVENTS = frozenset(('RESET','REPLACEMENT','ROLLOVER'))

def utc(s):
    if not isinstance(s,str) or len(s)!=20: raise ValueError('timestamp UTC canonico richiesto')
    d=datetime.datetime.strptime(s,'%Y-%m-%dT%H:%M:%SZ').replace(tzinfo=datetime.timezone.utc)
    if d.strftime('%Y-%m-%dT%H:%M:%SZ')!=s: raise ValueError('timestamp UTC canonico richiesto')
    return d

def positive(n): return type(n) is int and n>0

def balance(path, config, start, end):
    path=pathlib.Path(path).resolve(strict=True)
    if not path.is_file(): raise ValueError('archivio non valido')
    with closing(sqlite3.connect(path.as_uri()+'?mode=ro',uri=True,timeout=5)) as c:
        c.execute('PRAGMA query_only=ON');c.execute('BEGIN')
        return balance_in_snapshot(c,config,start,end)

def balance_in_snapshot(c, config, start, end):
    # Caller owns the read-only transaction; reuse one snapshot for multiple intervals.
    if not c.in_transaction or c.execute('PRAGMA query_only').fetchone()[0]!=1:
        raise ValueError('transazione di sola lettura obbligatoria')
    if not isinstance(config,dict) or set(config)!={'archive_id','codice','topic','value_key','unita','max_gap_seconds','modulo_milli','max_rate_milli_hour','events'}: raise ValueError('configurazione: campi obbligatori')
    for k in ('archive_id','codice','topic','value_key','unita'):
        if not isinstance(config[k],str) or (k!='value_key' and not config[k].strip()): raise ValueError('mapping non valido')
    if config['unita'] not in UNITS: raise ValueError('unità cumulativa non supportata')
    gap=config['max_gap_seconds']; modulo=config['modulo_milli']; rate=config['max_rate_milli_hour']
    if not positive(gap) or (modulo is not None and (not positive(modulo) or modulo>LIMIT)) or (rate is not None and (type(rate) is not int or rate<0 or rate>LIMIT)): raise ValueError('limiti non validi')
    da,a=utc(start),utc(end); duration=int((a-da).total_seconds())
    if duration<=0: raise ValueError('periodo non positivo')
    if not isinstance(config['events'],list) or len(config['events'])>200000: raise ValueError('eventi non validi')
    events={}
    for ev in config['events']:
        if not isinstance(ev,dict) or set(ev)!={'utc','kind','evidence'} or ev['kind'] not in EVENTS or not isinstance(ev['evidence'],str) or not ev['evidence'].strip(): raise ValueError('evento esplicito con evidenza obbligatorio')
        instant=utc(ev['utc'])
        if not da<instant<=a or ev['utc'] in events: raise ValueError('evento duplicato o fuori periodo (inizio escluso)')
        events[ev['utc']]=ev
    counts=dict.fromkeys(('known','rollover','reset','replacement','unexplained_drop','invalid','gap','rate','mapping'),0)
    seen=set(); total=covered=rows=0; prev=None; examples=[]; digest=hashlib.sha256()
    identity=c.execute("SELECT valore FROM archivio_meta WHERE chiave='archivio_id'").fetchone()
    if not identity or identity[0]!=config['archive_id']: raise ValueError('identità archivio non corrispondente')
    for row in c.execute('SELECT osservata_utc,valore_milli,qualita,indirizzo,valore_chiave FROM letture WHERE codice=? AND osservata_utc>=? AND osservata_utc<=? ORDER BY osservata_utc',(config['codice'],start,end)):
        rows+=1
        if rows>2_000_000: raise ValueError('limite letture: suddividere il periodo con confini misurati')
        ts,v,q,topic,key=row; t=utc(ts); ev=events.get(ts); kind=ev['kind'] if ev else None
        digest.update((json.dumps(row,ensure_ascii=False,separators=(',',':'))+'\n').encode('utf-8'))
        if ev: seen.add(ts)
        if prev is None and ev: raise ValueError('evento senza lettura precedente nel periodo')
        if prev is not None:
            pt,pv,pq,ptopic,pkey=prev; seconds=int((t-utc(pt)).total_seconds())
            if seconds<=0: raise ValueError('timestamp duplicato o fuori ordine')
            delta=None
            if (topic,key)!=(config['topic'],config['value_key']) or (ptopic,pkey)!=(config['topic'],config['value_key']): status='mapping'
            elif q!='VALID' or pq!='VALID' or any(type(x) is not int or not 0<=x<=LIMIT or (modulo is not None and x>=modulo) for x in (v,pv)): status='invalid'
            elif kind in ('RESET','REPLACEMENT'): status=kind.lower()
            elif kind=='ROLLOVER':
                if modulo is None or v>=pv: status='invalid'
                else: status='rollover';delta=modulo-pv+v
            elif v<pv: status='unexplained_drop'
            else: status='known';delta=v-pv
            if delta is not None:
                if seconds>gap: status='gap';delta=None
                elif rate is not None and delta*3600>rate*seconds: status='rate';delta=None
            counts[status]+=1
            if delta is not None: total+=delta;covered+=seconds
            elif len(examples)<30: examples.append({'from':pt,'to':ts,'status':status})
        prev=row
    if seen!=set(events): raise ValueError('evento senza lettura corrispondente')
    complete=covered==duration and sum(counts.values())==counts['known']+counts['rollover']
    return {'method':'counter_balance_dev_v1','archive_id':config['archive_id'],'sensor':config['codice'],'unit_declared':config['unita'],'start_utc':start,'end_utc':end,'rows':rows,'known_milli':total,'total_milli':total if complete else None,'covered_seconds':covered,'duration_seconds':duration,'complete':complete,'counts':counts,'excluded_examples':examples,'rows_sha256':digest.hexdigest(),'config_sha256':hashlib.sha256(json.dumps(config,sort_keys=True,ensure_ascii=False,separators=(',',':')).encode()).hexdigest(),'limitations':['unità e natura cumulativa dichiarate dall’operatore; eventi espliciti non autenticati','rollover singolo confermato, nessuna inferenza da un calo','nessuna interpolazione, nessuna modifica dei dati, nessuna qualifica G02']}

def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('archive');p.add_argument('config',type=pathlib.Path);p.add_argument('--start',required=True);p.add_argument('--end',required=True);a=p.parse_args()
    try:
        r=balance(a.archive,json.loads(a.config.read_text(encoding='utf-8')),a.start,a.end);print(json.dumps(r,ensure_ascii=False,indent=2));return 0 if r['complete'] else 2
    except (OSError,ValueError,TypeError,KeyError,sqlite3.Error) as e:
        print(f'NO-GO: {e}',file=sys.stderr);return 1
if __name__=='__main__':sys.exit(main())
