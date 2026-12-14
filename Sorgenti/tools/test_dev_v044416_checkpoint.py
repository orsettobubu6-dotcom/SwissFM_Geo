#!/usr/bin/env python3
"""Exercise exact production SQL with SQLite and crash subprocesses; does not execute C# or HTTP."""
import hashlib
import os
import re
import sqlite3
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
sys.dont_write_bytecode = True
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'))
from checkpoint_collector_dev import report,fingerprint
SRC=(ROOT/'src/SwissFm.Infrastructure/Database.cs').read_text()
def raw(name):return re.search(name+r'="""(.*?)""";',SRC,re.S).group(1)
DDL=raw('CollectorCheckpointSchemaSql');INIT=raw('InsertCollectorCheckpointSql');ADV=raw('AdvanceCollectorCheckpointSql')
ENDPOINT='a'*64;ARCHIVE='00000000-0000-4000-8000-000000000001';START='2026-01-01T00:00:00Z'
ROW=(7,'é/s','t',START,1234,'VALID','','SENSORE');ANCHOR=fingerprint(ROW)
def args(row=7,anchor=ANCHOR,high=10,old=0,oldanchor='',oldhigh=0,stored=1,dup=0,conflict=0,close=0,unreadable=0,scope=0,unmatched=0):
    return {f'p{i}':v for i,v in enumerate([row,anchor,high,stored,dup,conflict,close,unreadable,scope,unmatched,ENDPOINT,ARCHIVE,START,old,oldanchor,oldhigh])}
class Tests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory();self.addCleanup(tmp.cleanup);self.g=Path(tmp.name)/'g.sqlite';self.c=Path(tmp.name)/'c.sqlite'
        self.db=sqlite3.connect(self.g);self.addCleanup(self.db.close);self.db.execute('PRAGMA journal_mode=WAL');self.db.executescript(DDL)
        self.db.execute('CREATE TABLE sample(id INTEGER PRIMARY KEY, val INTEGER)');self.db.execute(INIT,{'p0':ENDPOINT,'p1':ARCHIVE,'p2':START});self.db.commit()
        with sqlite3.connect(self.c) as c:
            c.execute('CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY,valore TEXT)');c.execute('INSERT INTO archivio_meta VALUES(?,?)',('archivio_id',ARCHIVE))
            c.execute('CREATE TABLE letture(id INTEGER PRIMARY KEY,indirizzo TEXT,valore_chiave TEXT,osservata_utc TEXT,valore_milli INTEGER,qualita TEXT,motivo TEXT,ora_fonte TEXT)')
            c.executemany('INSERT INTO letture VALUES(?,?,?,?,?,?,?,?)',[ROW,(10,*ROW[1:])])
    def state(self):return self.db.execute('SELECT last_id,anchor_sha256,high_water,rows_seen,stored,duplicates,conflicts,too_close,unreadable,out_of_scope,unmatched FROM fm_collector_checkpoint_dev').fetchone()
    def advance(self,**kw):return self.db.execute(ADV,args(**kw)).rowcount
    def committed(self):self.db.execute('INSERT INTO sample VALUES(7,1234)');self.assertEqual(self.advance(),1);self.db.commit()
    def test_initial(self):self.assertEqual(self.state(),(0,'',0,0,0,0,0,0,0,0,0))
    def test_repeat_migration(self):self.committed();s=self.state();self.db.executescript(DDL);self.assertEqual(s,self.state())
    def test_atomic_commit(self):self.committed();self.assertEqual(self.state()[:5],(7,ANCHOR,10,1,1));self.assertEqual(self.db.execute('SELECT * FROM sample').fetchall(),[(7,1234)])
    def test_transaction_rollback(self):self.db.execute('INSERT INTO sample VALUES(7,1234)');self.advance();self.db.rollback();self.assertEqual(self.state()[0],0);self.assertEqual(self.db.execute('SELECT COUNT(*) FROM sample').fetchone()[0],0)
    def test_stale_cas(self):self.committed();self.assertEqual(self.advance(row=8),0);self.assertEqual(self.state()[0],7)
    def test_stale_cas_rollback_sample(self):self.committed();self.db.execute('INSERT INTO sample VALUES(8,1234)');self.assertEqual(self.advance(row=8),0);self.db.rollback();self.assertEqual(self.db.execute('SELECT COUNT(*) FROM sample').fetchone()[0],1)
    def test_second_advance(self):self.committed();self.assertEqual(self.advance(row=10,old=7,oldanchor=ANCHOR,oldhigh=10,high=12),1);self.assertEqual(self.state()[:5],(10,ANCHOR,12,2,2))
    def test_bad_old_hash(self):self.committed();self.assertEqual(self.advance(row=10,old=7,oldanchor='b'*64,oldhigh=10),0)
    def test_bad_old_high_water(self):self.committed();self.assertEqual(self.advance(row=10,old=7,oldanchor=ANCHOR,oldhigh=9),0)
    def test_rewind(self):self.committed();self.assertRaises(sqlite3.IntegrityError,self.advance,row=6,old=7,oldanchor=ANCHOR,oldhigh=10)
    def test_high_water_rollback(self):self.committed();self.assertRaises(sqlite3.IntegrityError,self.advance,row=8,high=9,old=7,oldanchor=ANCHOR,oldhigh=10)
    def test_high_water_below_row(self):self.assertRaises(sqlite3.IntegrityError,self.advance,row=11)
    def test_missing_anchor(self):self.assertRaises(sqlite3.IntegrityError,self.advance,anchor='')
    def test_bad_anchor_hex(self):self.assertRaises(sqlite3.IntegrityError,self.advance,anchor='z'*64)
    def test_immutable_config(self):
        for col,val in [('endpoint_sha256','b'*64),('archive_id','00000000-0000-4000-8000-000000000002'),('from_utc','2026-02-01T00:00:00Z')]:
            with self.subTest(col=col):self.assertRaises(sqlite3.IntegrityError,self.db.execute,f'UPDATE fm_collector_checkpoint_dev SET {col}=?,last_id=7,anchor_sha256=?,high_water=10,rows_seen=1',(val,ANCHOR))
    def test_delete(self):self.assertRaises(sqlite3.IntegrityError,self.db.execute,'DELETE FROM fm_collector_checkpoint_dev')
    def test_replace(self):self.assertRaises(sqlite3.IntegrityError,self.db.execute,'INSERT OR REPLACE INTO fm_collector_checkpoint_dev(slot,endpoint_sha256,archive_id,from_utc) VALUES(1,?,?,?)',(ENDPOINT,ARCHIVE,START))
    def test_invalid_conflict_count(self):self.assertRaises(sqlite3.IntegrityError,self.advance,conflict=1,dup=0)
    def test_count_exclusions(self):self.advance(stored=0,scope=1,close=2,unreadable=3,dup=1,conflict=1);self.assertEqual(self.state()[4:],(0,1,1,2,3,1,0))
    def test_unknown_row(self):self.advance(stored=0,unmatched=1);self.assertEqual(self.state()[3:],(1,0,0,0,0,0,0,1))
    def test_lock(self):
        with sqlite3.connect(self.g,timeout=0.05) as other:
            self.db.execute('BEGIN IMMEDIATE');self.assertRaises(sqlite3.OperationalError,other.execute,ADV,args());self.db.rollback();self.assertEqual(self.state()[0],0)
    def crash(self,phase):
        # Actual process exit with SQLite transaction open; production SQL, synthetic sample table.
        script='''import os,sqlite3,sys,json\nc=sqlite3.connect(sys.argv[1]);c.execute("BEGIN IMMEDIATE");c.execute("INSERT INTO sample VALUES(7,1234)")\nif sys.argv[2]=="sample":os._exit(71)\nc.execute(sys.argv[3],json.loads(sys.argv[4]))\nif sys.argv[2]=="checkpoint":os._exit(72)\nc.commit();os._exit(73)'''
        import json
        return subprocess.run([sys.executable,'-B','-I','-c',script,str(self.g),phase,ADV,json.dumps(args())],timeout=10).returncode
    def test_crash_after_sample(self):self.assertEqual(self.crash('sample'),71);self.assertEqual(self.state()[0],0);self.assertEqual(self.db.execute('SELECT COUNT(*) FROM sample').fetchone()[0],0)
    def test_crash_after_checkpoint(self):self.assertEqual(self.crash('checkpoint'),72);self.assertEqual(self.state()[0],0);self.assertEqual(self.db.execute('SELECT COUNT(*) FROM sample').fetchone()[0],0)
    def test_crash_after_commit(self):self.assertEqual(self.crash('commit'),73);self.assertEqual(self.state()[0],7);self.assertEqual(self.db.execute('SELECT COUNT(*) FROM sample').fetchone()[0],1)
    def test_reopen(self):self.committed();other=sqlite3.connect(self.g);self.addCleanup(other.close);self.assertEqual(other.execute('SELECT last_id FROM fm_collector_checkpoint_dev').fetchone()[0],7)
    def test_backup_wal(self):self.committed();b=sqlite3.connect(':memory:');self.addCleanup(b.close);self.db.backup(b);self.assertEqual(b.execute('SELECT last_id FROM fm_collector_checkpoint_dev').fetchone()[0],7);self.assertEqual(b.execute('SELECT COUNT(*) FROM sample').fetchone()[0],1)
    def test_fingerprint_vector(self):self.assertEqual(ANCHOR,'9a23a50e57b2b4866d4d3bfee54b0a1e73bb10e8d3386a663e6220d66ee17234')
    def test_fingerprint_field_boundaries(self):self.assertNotEqual(fingerprint(['ab','c']),fingerprint(['a','bc']))
    def test_audit_match(self):self.committed();self.assertEqual(report(self.g,self.c)['status'],'ANCHOR_MATCH_OBSERVED_DEV')
    def test_audit_id_change(self):
        self.committed()
        with sqlite3.connect(self.c) as c:c.execute("UPDATE archivio_meta SET valore='other'")
        self.assertIn('ARCHIVE_ID_MISMATCH',report(self.g,self.c)['errors'])
    def test_audit_rollback(self):
        self.committed()
        with sqlite3.connect(self.c) as c:c.execute('DELETE FROM letture WHERE id=10')
        self.assertIn('HIGH_WATER_REGRESSION',report(self.g,self.c)['errors'])
    def test_audit_anchor_changed(self):
        self.committed()
        with sqlite3.connect(self.c) as c:c.execute('UPDATE letture SET valore_milli=999 WHERE id=7')
        self.assertIn('ANCHOR_MISMATCH',report(self.g,self.c)['errors'])
    def test_audit_missing_anchor(self):
        self.committed()
        with sqlite3.connect(self.c) as c:c.execute('DELETE FROM letture WHERE id=7')
        self.assertIn('ANCHOR_MISMATCH',report(self.g,self.c)['errors'])
    def test_audit_read_only(self):
        self.committed();self.db.execute('PRAGMA wal_checkpoint(TRUNCATE)');before=[hashlib.sha256(p.read_bytes()).hexdigest() for p in (self.g,self.c)];report(self.g,self.c);self.assertEqual(before,[hashlib.sha256(p.read_bytes()).hexdigest() for p in (self.g,self.c)])
    def test_audit_same_database(self):self.assertRaises(ValueError,report,self.g,self.g)
    def test_audit_missing_database(self):self.assertRaises(FileNotFoundError,report,self.g,self.c.parent/'missing.sqlite')
if __name__=='__main__':unittest.main(verbosity=2)
