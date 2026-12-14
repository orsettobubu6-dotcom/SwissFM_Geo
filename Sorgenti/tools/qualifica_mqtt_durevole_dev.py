#!/usr/bin/env python3
"""Native Linux DEV probe: real Collector + isolated Mosquitto + HTTP; never G00 approval.
Only synthetic events and a fresh directory outside the source tree. Publisher PUBACK is
not Collector PUBACK. A crash after observing a receipt is not a forced pre-drain crash.
"""
import argparse
import datetime as dt
from decimal import Decimal
import hashlib
import http.client
import json
import os
import re
import pathlib
import shutil
import socket
import sqlite3
import subprocess
import sys
import time
from contextlib import closing
sys.dont_write_bytecode = True
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent))
from checkpoint_collector_dev import fingerprint, open_ro
from dev_parallel import prepare_out, write_json

ROOT=pathlib.Path(__file__).resolve().parents[1]
TOPIC='swissfm/dev/qualification/temperature'
SOURCE='qualification-dev'
CODE='TEMP-DEV'
CLIENT='swissfm-qualification-dev'
KEY='dev-local-test-only-0123456789abcdef'
MAX_EVENTS=20000


def require(ok, reason):
    if not ok: raise RuntimeError(reason)


def settings(cycles, events, pause):
    require(type(cycles) is int and 3<=cycles<=1000,'cycles must be 3..1000')
    require(type(events) is int and 2<=events<=256,'events must be 2..256')
    require(cycles*events<=MAX_EVENTS,'event limit exceeded')
    require(type(pause) is int and 0<=pause<=600,'pause must be 0..600 s')
    require((cycles-1)*pause<=172800,'planned pauses exceed 48 h')


def event(i, base):
    stamp=(base+dt.timedelta(seconds=i)).strftime('%Y-%m-%dT%H:%M:%SZ')
    val=15+i%10
    ident=f'event-{i:06d}'
    body={'swissfm_event_v1':{'source':SOURCE,'id':ident},'ts':stamp,'value':val}
    data=json.dumps(body,separators=(',',':')).encode('ascii')
    return ident,stamp,val*1000,data


def hash_payload(data): return hashlib.sha256(data).hexdigest().upper() # Collector Convert.ToHexString


def row_from_http(r):
    value=Decimal(str(r['valore']))*1000
    require(value.is_finite() and value==value.to_integral_value(),'nonintegral HTTP milli')
    require(type(r['id']) is int and r['id']>0,'invalid HTTP id')
    return (r['id'],r['indirizzo'],r['valore_chiave'],r['osservata_utc'],int(value),r['qualita'],r['motivo'],r['ora_fonte'])


def verify_http(fetch, archive, rows, limit=17):
    """Quiescent archive only: compare every row and every cursor anchor."""
    require(type(limit) is int and 1<=limit<=1000,'invalid page limit')
    after=0; anchor=''; offset=0; pages=0
    high=rows[-1][0] if rows else 0
    while True:
        page=fetch(after,limit); pages+=1
        require(page['archivio_id']==archive,'HTTP archive mismatch')
        require(type(page['massimo_id']) is int and page['massimo_id']==high,'HTTP high water mismatch')
        require(page['ancora_sha256']==anchor,'HTTP anchor mismatch')
        expected=rows[offset:offset+limit]
        actual=[row_from_http(r) for r in page['letture']]
        require(actual==expected,'HTTP row mismatch')
        last=expected[-1][0] if expected else after
        more=offset+len(expected)<len(rows)
        require(type(page['ultimo_id']) is int and page['ultimo_id']==last and page['altre'] is more,'HTTP pagination mismatch')
        if not expected: break
        offset+=len(expected);after=last;anchor=fingerprint(expected[-1])
        # Always verify a terminal empty page too.
    return pages


def verify_db(db, expected, conflict=None):
    """Read-only independent expected event / value reconciliation; no count-only PASS."""
    with closing(open_ro(db)) as c:
        c.execute('BEGIN')
        require(c.execute('PRAGMA integrity_check').fetchone()[0]=='ok','SQLite integrity failure')
        require(not c.execute('PRAGMA foreign_key_check').fetchone(),'SQLite foreign key failure')
        meta=dict(map(tuple,c.execute('SELECT chiave,valore FROM archivio_meta')))
        require(meta.get('spool_durevole_sperimentale_v1')=='1','durable marker missing')
        require(bool(meta.get('archivio_id')),'archive identity missing')
        require(c.execute('SELECT count(*) FROM spool_mqtt_dev').fetchone()[0]==0,'spool not drained')
        require(c.execute('SELECT count(*) FROM letture WHERE codice<>? OR codice IS NULL',(CODE,)).fetchone()[0]==0,'sensor code mismatch')
        receipt_rows=[tuple(r) for r in c.execute('SELECT sorgente,topic,id_produttore,sha_payload FROM ricevute_mqtt_dev')]
        wanted={(SOURCE,TOPIC,i,hash_payload(data)) for i,_,_,data in expected}
        require(len(receipt_rows)==len(wanted) and set(receipt_rows)==wanted,'receipt identity or payload mismatch')
        rows=[tuple(r) for r in c.execute('SELECT id,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,motivo,ora_fonte FROM letture ORDER BY id')]
        actual={(r[3],r[4]) for r in rows}
        require(len(rows)==len(expected) and actual=={(stamp,val) for _,stamp,val,_ in expected},'reading mismatch')
        require(all(r[1:3]==(TOPIC,'value') and r[5]=='VALID' and r[7]=='SENSORE' for r in rows),'reading metadata mismatch')
        conflicts={tuple(r) for r in c.execute('SELECT sorgente,topic,id_produttore,sha_payload,payload FROM conflitti_identita_mqtt_dev')}
        wanted_conflicts=set() if conflict is None else {(SOURCE,TOPIC,conflict[0],hash_payload(conflict[1]),conflict[1])}
        require(conflicts==wanted_conflicts,'identity conflict mismatch')
        require(c.execute('SELECT count(*) FROM conflitti_letture').fetchone()[0]==0,'unexpected reading conflict')
        require(c.execute('SELECT count(*) FROM identita_non_valide_mqtt_dev').fetchone()[0]==0,'unexpected malformed identity')
        return meta['archivio_id'],rows


def wait_for(fn, seconds, label):
    end=time.monotonic()+seconds
    while time.monotonic()<end:
        try:
            if fn():return
        except (OSError,sqlite3.Error,http.client.HTTPException,ValueError):pass
        time.sleep(.2)
    raise RuntimeError('timeout: '+label)


def stop(proc, force=False):
    if proc is not None and proc.poll() is None:
        (proc.kill if force else proc.terminate)()
        try:proc.wait(20)
        except subprocess.TimeoutExpired:proc.kill();proc.wait(10)


def free_ports():
    with socket.socket() as a,socket.socket() as b:
        a.bind(('127.0.0.1',0));b.bind(('127.0.0.1',0))
        return a.getsockname()[1],b.getsockname()[1]


def rss_kib(pid):
    try:
        for line in pathlib.Path(f'/proc/{pid}/status').read_text().splitlines():
            if line.startswith('VmRSS:'):return int(line.split()[1])
    except OSError:pass
    return None


def probe(out, cycles, events, pause):
    settings(cycles,events,pause)
    out=prepare_out(out)
    dotnet=shutil.which('dotnet');broker_exe=shutil.which('mosquitto')
    dll=ROOT/'src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll'
    result={'status':'NOT_RUN','qualification':'NONE','source':'synthetic native Collector only', 'cycles_requested':cycles,'events_per_cycle':events,'cycles_completed':0,'observations':[]}
    version=re.search(r'<VersionPrefix>([0-9.]+)</VersionPrefix>',(ROOT/'src/SwissFm.Collector/SwissFm.Collector.csproj').read_text()).group(1)
    result['expected_version']=version
    missing=[name for name,present in [('dotnet',dotnet),('mosquitto',broker_exe),('Release Collector DLL',dll.is_file())] if not present]
    try:
        import paho.mqtt.client as mqtt
    except ImportError: missing.append('paho-mqtt')
    if missing:
        result['blockers']=missing;write_json(out/'report.json',result);return 2
    result['collector_dll_sha256']=hashlib.sha256(dll.read_bytes()).hexdigest()
    result['source_tree_sha256']=subprocess.check_output([sys.executable,'-B','-I','tools/manifest_sorgente.py','.'],cwd=ROOT,text=True,timeout=60).strip()
    write_json(out/'report.json',result)
    broker=collector=None; handles=[]; expected=[];conflict=None; archive=None
    started=time.monotonic(); db=out/'collector.sqlite'; cfg=out/'collector.json'; broker_cfg=out/'mosquitto.conf'
    mp,hp=free_ports()
    cfg.write_text(json.dumps({'punto_di_raccolta':{'indirizzo':'127.0.0.1','porta':mp,'utente':'','password':'','tls':False,'nome_cliente':CLIENT},'ascolto':{'indirizzo':'127.0.0.1','porta':hp,'chiave':KEY},'sensori':[{'codice':CODE,'nome':'Temperatura DEV','indirizzo':TOPIC,'valore':'value','unita':'C','tipo':'INSTANT','intervallo_minimo_secondi':1}], 'stime_occupanti':[]}),encoding='utf-8')
    broker_cfg.write_text(f'listener {mp} 127.0.0.1\nallow_anonymous true\npersistence false\nlog_type all\n',encoding='ascii')
    env=dict(os.environ,RACCOGLITORE_CONFIG=str(cfg),RACCOGLITORE_DB=str(db),RACCOGLITORE_PORTA=str(hp),RACCOGLITORE_SENZA_BROWSER='1',SWISSFM_EXPERIMENTAL_DURABLE_MQTT='1',DOTNET_CLI_TELEMETRY_OPTOUT='1')
    def get_json(path):
        with closing(http.client.HTTPConnection('127.0.0.1',hp,timeout=5)) as c:
            c.request('GET',path,headers={'X-Chiave':KEY});r=c.getresponse()
            require(r.status==200,'HTTP status '+str(r.status))
            data=r.read(2*1024*1024+1);require(len(data)<=2*1024*1024,'HTTP response too large')
            return json.loads(data,parse_float=Decimal)
    def start_broker():
        nonlocal broker,blog
        blog=out/f'broker-{len(handles)}.log'; f=blog.open('wb');handles.append(f)
        broker=subprocess.Popen([broker_exe,'-c',str(broker_cfg),'-v'],stdout=f,stderr=subprocess.STDOUT,cwd=out,stdin=subprocess.DEVNULL)
        def listening():
            require(broker.poll() is None,'broker exited')
            with socket.create_connection(('127.0.0.1',mp),timeout=1):return True
        wait_for(listening,30,'broker listening')
    def ready_subscription(offset):
        require(collector is not None and collector.poll() is None,'Collector exited')
        if b'Sending SUBACK to '+CLIENT.encode() not in blog.read_bytes()[offset:]:return False
        state=get_json('/api/stato')
        require(state['versione']==version,'Collector version mismatch')
        return state['collegamento']['stato']=='CONNECTED'
    def start_collector():
        nonlocal collector
        offset=blog.stat().st_size
        f=(out/f'collector-{len(handles)}.log').open('wb');handles.append(f)
        collector=subprocess.Popen([dotnet,str(dll),'--senza-browser'],env=env,cwd=out,stdout=f,stderr=subprocess.STDOUT,stdin=subprocess.DEVNULL)
        wait_for(lambda:ready_subscription(offset),120,'Collector subscription')
    def send(payloads):
        import threading
        ready=threading.Event(); accepted=[]
        p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2,protocol=mqtt.MQTTv311)
        def connected(client,userdata,flags,reason,properties):
            accepted.append(not reason.is_failure);ready.set()
        p.on_connect=connected
        p.connect('127.0.0.1',mp,keepalive=20);p.loop_start()
        try:
            require(ready.wait(15) and accepted==[True],'publisher connection rejected')
            for payload in payloads:
                sent=p.publish(TOPIC,payload,qos=1);sent.wait_for_publish(10)
                require(sent.is_published(),'publisher PUBACK timeout')
        finally:p.disconnect();p.loop_stop()
    def counts_ready():
        with closing(open_ro(db)) as c:
            return (c.execute('SELECT count(*) FROM ricevute_mqtt_dev').fetchone()[0]>=len(expected) and c.execute('SELECT count(*) FROM letture').fetchone()[0]>=len(expected) and c.execute('SELECT count(*) FROM spool_mqtt_dev').fetchone()[0]==0 and (conflict is None or c.execute('SELECT count(*) FROM conflitti_identita_mqtt_dev').fetchone()[0]>=1))
    blog=None
    try:
        result['status']='RUNNING';write_json(out/'report.json',result)
        start_broker();start_collector()
        base=dt.datetime.now(dt.timezone.utc).replace(microsecond=0)-dt.timedelta(days=2)
        for cycle in range(cycles):
            batch=[event(i,base) for i in range(len(expected)+1,len(expected)+events+1)]
            expected.extend(batch)
            if cycle==1:
                # Broker remains running: queue messages for persistent subscriber while Collector is stopped.
                stop(collector,True);collector=None;send([x[3] for x in batch]);start_collector()
            elif cycle==2:
                # Broker restarts with empty session state. Wait for actual new SUBACK before publish.
                stop(broker,True);broker=None
                # Keep the Collector alive; require its automatic reconnection and new SUBACK.
                wait_for(lambda:get_json('/api/stato')['collegamento']['stato']=='WAITING',90,'broker disconnect observed')
                start_broker();wait_for(lambda:ready_subscription(0),120,'automatic broker reconnection')
                send([x[3] for x in batch])
            else:send([x[3] for x in batch])
            if cycle==0:
                wait_for(counts_ready,180,'initial drain')
                first=expected[0];body=json.loads(first[3]);body['value']=99
                conflict=(first[0],json.dumps(body,separators=(',',':')).encode('ascii'))
                send([first[3],conflict[1]])
            wait_for(counts_ready,180,'durable drain')
            identity,rows=verify_db(db,expected,conflict)
            require(archive is None or archive==identity,'archive changed on restart');archive=identity
            pages=verify_http(lambda after,limit:get_json(f'/api/letture?checkpoint=1&dopo={after}&limite={limit}'),archive,rows,limit=17 if len(rows)<=256 else 1000)
            result['observations'].append({'cycle':cycle+1,'receipts':len(expected),'readings':len(rows),'pages':pages,'collector_rss_kib':rss_kib(collector.pid),'database_bytes':db.stat().st_size,'wal_bytes':(db.with_name(db.name+'-wal').stat().st_size if db.with_name(db.name+'-wal').exists() else 0),'elapsed_s':round(time.monotonic()-started,3)})
            result['cycles_completed']=cycle+1;write_json(out/'report.json',result)
            if cycle+1<cycles:time.sleep(pause)
        result['status']='PASS';return 0
    except Exception as exc:
        result['status']='FAIL';result['error']=str(exc);return 1
    finally:
        stop(collector);stop(broker)
        for f in handles:f.close()
        result['elapsed_s']=round(time.monotonic()-started,3);write_json(out/'report.json',result)


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--out',type=pathlib.Path,required=True)
    p.add_argument('--cycles',type=int,default=3);p.add_argument('--events',type=int,default=32);p.add_argument('--pause-seconds',type=int,default=0)
    a=p.parse_args()
    try:return probe(a.out,a.cycles,a.events,a.pause_seconds)
    except (OSError,ValueError,RuntimeError) as exc:print(str(exc),file=sys.stderr);return 2

if __name__=='__main__':sys.exit(main())
