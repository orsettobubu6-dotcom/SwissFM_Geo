#!/usr/bin/env python3
"""Independent SQL-only check of the actual C# schema strings; not a .NET or MQTT test."""
import sys
sys.dont_write_bytecode = True
from pathlib import Path
import re, sqlite3, tempfile
root=Path(__file__).resolve().parents[1]
spool=(root/'src/SwissFm.Collector/Archivio/Spool.cs').read_text()
arch=(root/'src/SwissFm.Collector/Archivio/Archivio.cs').read_text()
reg=(root/'src/SwissFm.Domain/RegistroMetrologico.cs').read_text()
legacy=re.findall(r'new\("([^" ]+)","[^"]+",[^,]+,[^,]+,true(?:,true,-?\d+,-?\d+)?\)',reg)
schema=(root/'db/schema/schema_telemetry_v031.sql').read_text()
allowed=re.search(r'unit_code IN \(([^)]+)\)',schema).group(1)
checks=0
def ck(x,name):
    global checks
    assert x,name
    checks+=1
    print('PASS',name)
ck(legacy==re.findall(r"'([^']+)'",allowed),'17 legacy codes exactly match SQL constraint')
with tempfile.TemporaryDirectory() as d:
    path=Path(d)/'x.db'
    def connect():
        c=sqlite3.connect(path,isolation_level=None);c.execute('PRAGMA journal_mode=WAL');c.execute('PRAGMA synchronous=FULL');return c
    c=connect()
    for name in ('SchemaSpool','SchemaConflitti'):
        sql=re.search(name+r'="""(.*?)"""',spool,re.S).group(1)
        c.execute(sql);c.execute(sql)
    c.execute(re.search(r'"""\s*(CREATE TABLE IF NOT EXISTS letture\(.*?)"""',arch,re.S).group(1))
    ck(c.execute('PRAGMA integrity_check').fetchone()[0]=='ok','repeatable additive schema')
    insert='INSERT INTO spool_mqtt_dev(evento_id,topic,payload,ricevuta_ticks,ripetuta,sensori_json,bytes) VALUES(?,?,?,?,?,?,?)'
    row=('e1','test/1',b'10',1,0,'[]',128)
    c.execute(insert,row);c.close();c=connect()
    ck(c.execute('SELECT count(*) FROM spool_mqtt_dev').fetchone()[0]==1,'durable admission survives close/reopen')
    c.execute('BEGIN IMMEDIATE');c.execute("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES('s','test/1','','2026-12-01T00:00:00Z',10000,'VALID','2026-12-01T00:00:01Z')");c.execute("DELETE FROM spool_mqtt_dev WHERE evento_id='e1'");c.rollback()
    ck(c.execute('SELECT count(*) FROM letture').fetchone()[0]==0 and c.execute('SELECT count(*) FROM spool_mqtt_dev').fetchone()[0]==1,'rollback leaves queued record and no reading')
    c.execute('BEGIN IMMEDIATE');c.execute("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES('s','test/1','','2026-12-01T00:00:00Z',10000,'VALID','2026-12-01T00:00:01Z')");c.execute("DELETE FROM spool_mqtt_dev WHERE evento_id='e1'");c.commit();c.close();c=connect()
    ck(c.execute('SELECT count(*) FROM letture').fetchone()[0]==1 and c.execute('SELECT count(*) FROM spool_mqtt_dev').fetchone()[0]==0,'atomic consume persists after reopen')
    c.execute(insert,row)
    try:c.execute(insert,row);raise AssertionError('duplicate accepted')
    except sqlite3.IntegrityError:pass
    ck(c.execute('SELECT count(*) FROM spool_mqtt_dev').fetchone()[0]==1,'unique local spool event id')
    c.execute("INSERT INTO conflitti_letture(evento_id,codice,osservata_utc,ricevuta_utc,valore_originale_milli,valore_ricevuto_milli) VALUES('e1','s','t','r',10000,11000)")
    ck(c.execute('SELECT valore_milli FROM letture').fetchone()[0]==10000,'conflict preserves original')
    ck(c.execute('SELECT count(*) FROM conflitti_letture').fetchone()[0]==1,'quarantine persists conflicting value')
    c.close()
print(f'{checks}/{checks} SQL/contract checks; NOT a C# execution')
