#!/usr/bin/env python3
"""Conservative pre-restore audit. Never writes or permits a restore, even when all rows match."""
import argparse,json,pathlib,sqlite3,sys
sys.dont_write_bytecode = True
from contextlib import closing
root=pathlib.Path(__file__).resolve().parent
if any(p.name=="__pycache__" or p.suffix in (".pyc",".pyo") for p in root.rglob("*")):
    raise SystemExit("NO-GO: bytecode sotto tools/ non verificato dal manifest")
sys.path.insert(0,str(root))
from esporta_spool_dev import verify,logical
from riconcilia_dev import ro,merge

TABLES={
 'letture':('codice','osservata_utc'), 'spool_mqtt_dev':('evento_id',),
 'ricevute_mqtt_dev':('sorgente','topic','id_produttore'),
 'conflitti_letture':('id',), 'conflitti_identita_mqtt_dev':('sorgente','topic','id_produttore','sha_payload'),
 'identita_non_valide_mqtt_dev':('topic','sha_payload')}

def audit(live,backup):
    backup=pathlib.Path(backup);manifest=verify(backup);candidate=backup/'archive.sqlite'
    if pathlib.Path(live).resolve()==candidate.resolve(): raise ValueError('archivi distinti obbligatori')
    result={'mode':'read_only_restore_audit','restore_allowed':False,'tables':{},'limitations':['nessuna autorizzazione al restore; confrontare copie offline','ricevute non dimostrano il completamento del messaggio o la consegna end-to-end','configurazione, broker e dati Geo non verificati']}
    with closing(ro(live)) as a,closing(ro(candidate)) as b:
        live_logical=logical(a); candidate_logical=logical(b)
        if candidate_logical!=manifest['logical']: raise ValueError('copia modificata dopo verifica')
        def ident(c):
            r=c.execute("SELECT valore FROM archivio_meta WHERE chiave='archivio_id'").fetchone()
            if not r or not r[0]: raise ValueError('identità archivio mancante')
            return r[0]
        result['same_archive']=ident(a)==ident(b)
        result['same_schema']=live_logical['schema_sha256']==candidate_logical['schema_sha256']
        result['same_logical_content']=live_logical==candidate_logical
        for t,keys in TABLES.items():
            def columns(c):return [r[1] for r in c.execute(f'PRAGMA table_info({t})')]
            ca,cb=columns(a),columns(b)
            if not ca or ca!=cb or any(k not in ca for k in keys): raise ValueError(f'schema incompatibile: {t}')
            # Keys are fixed schema identifiers. For expected schema all keys are TEXT or INTEGER and non-null.
            indexes=[ca.index(k) for k in keys];key=lambda row:tuple(row[i] for i in indexes)
            order=','.join(k+' COLLATE BINARY' for k in keys)
            counts=dict.fromkeys(('same','live_only','backup_only','changed'),0)
            for x,y in merge(a.execute(f'SELECT * FROM {t} ORDER BY {order}'),b.execute(f'SELECT * FROM {t} ORDER BY {order}'),key):
                status='backup_only' if x is None else 'live_only' if y is None else 'same' if x==y else 'changed'
                counts[status]+=1
            result['tables'][t]=counts
    result['protected_rows_differ']=any(v['live_only'] or v['backup_only'] or v['changed'] for v in result['tables'].values())
    result['decision']='DIFFERENCES' if result['protected_rows_differ'] or not result['same_archive'] or not result['same_schema'] or not result['same_logical_content'] else 'MATCH_OBSERVED_NOT_RESTORE_APPROVAL'
    return result

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('live');p.add_argument('backup');a=p.parse_args()
    try:
        r=audit(a.live,a.backup);print(json.dumps(r,ensure_ascii=False,indent=2));sys.exit(2 if r['decision']=='DIFFERENCES' else 0)
    except (OSError,ValueError,sqlite3.Error,KeyError,TypeError,TimeoutError) as e:p.exit(1,f'NO-GO: {e}\n')
