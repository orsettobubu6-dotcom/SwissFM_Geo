#!/usr/bin/env python3
"""Independent SQLite transaction/fault tests using DDL extracted from C#. Not a C# or MQTT run."""
from pathlib import Path
import sqlite3, re, subprocess, sys, tempfile, hashlib
sys.dont_write_bytecode = True
ROOT=Path(__file__).resolve().parents[1]
S=(ROOT/'src/SwissFm.Collector/Archivio/Spool.cs').read_text()
A=(ROOT/'src/SwissFm.Collector/Archivio/Archivio.cs').read_text()
DDL=[re.search(n+r'="""(.*?)"""',S,re.S).group(1) for n in ('SchemaSpool','SchemaConflitti','SchemaRicevute','SchemaConflittiIdentita')]
DDL.append(re.search(r'"""\s*(CREATE TABLE IF NOT EXISTS letture\(.*?)"""',A,re.S).group(1))
N=0
def check(v,label):
    global N
    assert v,label
    N+=1;print('PASS',label,flush=True)
def connection(path):
    c=sqlite3.connect(path,isolation_level=None,timeout=.1);c.execute('PRAGMA journal_mode=WAL');c.execute('PRAGMA synchronous=FULL');return c
with tempfile.TemporaryDirectory() as d:
    db=Path(d)/'test.sqlite';c=connection(db)
    for sql in DDL:c.execute(sql);c.execute(sql)
    receipt="INSERT INTO ricevute_mqtt_dev VALUES(?,?,?,?,?,?)"
    event="INSERT INTO spool_mqtt_dev(evento_id,topic,payload,ricevuta_ticks,ripetuta,sensori_json,bytes) VALUES(?,?,?,?,?,?,?)"
    payload=b'{"value":12}';sha=hashlib.sha256(payload).hexdigest();row=('g1','t','p1',sha,'local1',1)
    c.execute('BEGIN IMMEDIATE');c.execute(receipt,row);c.execute(event,('local1','t',payload,1,0,'[]',100));c.rollback()
    check(c.execute('SELECT count(*) FROM ricevute_mqtt_dev').fetchone()[0]==0 and c.execute('SELECT count(*) FROM spool_mqtt_dev').fetchone()[0]==0,'receipt and spool rollback together')
    c.execute('BEGIN IMMEDIATE');c.execute(receipt,row);c.execute(event,('local1','t',payload,1,0,'[]',100));c.commit()
    c.close();c=connection(db)
    check(c.execute('SELECT sha_payload FROM ricevute_mqtt_dev').fetchone()[0]==sha,'receipt survives reopen')
    c.execute("DELETE FROM spool_mqtt_dev WHERE evento_id='local1'")
    try:c.execute(receipt,row);raise AssertionError('duplicate permitted')
    except sqlite3.IntegrityError:pass
    check(c.execute('SELECT count(*) FROM ricevute_mqtt_dev').fetchone()[0]==1,'receipt unique after spool consumed')
    c.execute(receipt,('g2','t','p1',sha,'local2',1))
    c.execute(receipt,('g1','t2','p1',sha,'local3',1))
    check(c.execute('SELECT count(*) FROM ricevute_mqtt_dev').fetchone()[0]==3,'source and topic namespaces')
    conflict=('g1','t','p1','other',b'different',2)
    c.execute('INSERT INTO conflitti_identita_mqtt_dev VALUES(?,?,?,?,?,?)',conflict)
    try:c.execute('INSERT INTO conflitti_identita_mqtt_dev VALUES(?,?,?,?,?,?)',conflict);raise AssertionError('duplicate conflict permitted')
    except sqlite3.IntegrityError:pass
    check(c.execute('SELECT count(*) FROM conflitti_identita_mqtt_dev').fetchone()[0]==1,'conflict stored once')
    check(c.execute("SELECT sha_payload FROM ricevute_mqtt_dev WHERE sorgente='g1' AND topic='t'").fetchone()[0]==sha,'original receipt unchanged')
    # Abrupt child exit before vs after transaction commit, not C# fault injection.
    child='''import sqlite3,sys,os\nc=sqlite3.connect(sys.argv[1],isolation_level=None);c.execute("PRAGMA synchronous=FULL");c.execute("BEGIN IMMEDIATE");c.execute("INSERT INTO spool_mqtt_dev(evento_id,topic,payload,ricevuta_ticks,ripetuta,sensori_json,bytes) VALUES(?,?,?,?,?,?,?)",(sys.argv[2],"t",b"test",1,0,"[]",100));\nif sys.argv[3]=="yes":c.commit()\nos._exit(73)'''
    for id,commit,expected in [('crash-before','no',0),('crash-after','yes',1)]:
        p=subprocess.run([sys.executable,'-I','-c',child,str(db),id,commit],timeout=10)
        check(p.returncode==73 and c.execute('SELECT count(*) FROM spool_mqtt_dev WHERE evento_id=?',(id,)).fetchone()[0]==expected,id)
    c.execute('BEGIN IMMEDIATE');other=connection(db)
    try:
        try:other.execute('BEGIN IMMEDIATE');raise AssertionError('second writer admitted')
        except sqlite3.OperationalError as exc:check('locked' in str(exc),'writer lock produces explicit failure')
    finally:other.close();c.rollback()
    # Force database capacity via SQLite page limit, not real filesystem ENOSPC.
    pages=c.execute('PRAGMA page_count').fetchone()[0];c.execute(f'PRAGMA max_page_count={pages}')
    try:c.execute(event,('full','t',b'x'*1048576,1,0,'[]',1048576));raise AssertionError('page limit ignored')
    except sqlite3.OperationalError as exc:check('full' in str(exc),'SQLite capacity limit produces FULL')
    check(c.execute("SELECT count(*) FROM spool_mqtt_dev WHERE evento_id='full'").fetchone()[0]==0,'failed admission absent')
    check(c.execute('PRAGMA integrity_check').fetchone()[0]=='ok','integrity after faults')
    c.close()
print(f'{N}/{N} SQLite checks; C# and broker NOT_RUN')
