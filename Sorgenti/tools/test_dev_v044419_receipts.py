#!/usr/bin/env python3
"""Tests exact SQLite production DDL and offline receipt audit, not C# runtime."""
import hashlib,json,pathlib,sqlite3,subprocess,sys,unittest
sys.dont_write_bytecode = True
ROOT=pathlib.Path(__file__).resolve().parent;sys.path.insert(0,str(ROOT))
import test_dev_v044416_checkpoint as cp
import test_dev_v044417_recovery as drtests
import disaster_recovery_dev as dr
import registro_esiti_dev as ledger
DDL=cp.raw('CollectorReceiptSchemaSql');REC=cp.raw('InsertCollectorReceiptSql');DIS=cp.raw('InsertCollectorDispositionSql')

def rec(row=7,prev=0,matched=1,anchor=cp.ANCHOR):return dict(zip(('p0','p1','p2','p3','p4'),(row,anchor,matched,cp.ARCHIVE,prev)))
def dis(row,binding,outcome):return dict(zip(('p0','p1','p2'),(row,binding,outcome)))
class Tests(unittest.TestCase):
    def setUp(self):
        f=cp.Tests();f.setUp();self.addCleanup(f.doCleanups);self.f=f;self.g=f.db
        self.g.executescript(DDL)
        self.c=sqlite3.connect(f.c);self.addCleanup(self.c.close)
    def record(self,outcomes=('STORED_VALID',),row=7,prev=0,oldanchor='',oldhigh=0):
        source=self.c.execute('SELECT * FROM letture WHERE id=?',(row,)).fetchone();fp=cp.fingerprint(source)
        self.g.execute(REC,rec(row,prev,len(outcomes),fp))
        for i,o in enumerate(outcomes,1):self.g.execute(DIS,dis(row,i,o))
        self.g.execute(cp.ADV,cp.args(row=row,anchor=fp,old=prev,oldanchor=oldanchor,oldhigh=oldhigh,stored=sum(o.startswith('STORED_') for o in outcomes),dup=sum(o in ('DUPLICATE','CONFLICT') for o in outcomes),conflict=outcomes.count('CONFLICT'),close=outcomes.count('TOO_CLOSE'),unreadable=outcomes.count('UNREADABLE'),scope=sum(o in ('OUT_OF_SCOPE','HISTORICAL_SCOPE') for o in outcomes),unmatched=int(not outcomes)))
        self.g.commit();return fp
    def audit(self,limit=1000):return ledger.audit_db(self.g,self.c,limit)
    def counts(self):return tuple(self.g.execute('SELECT count(*) FROM '+t).fetchone()[0] for t in ('sample','fm_collector_receipts_dev','fm_collector_dispositions_dev'))+(self.f.state()[0],)
    def test_repeat_migration(self):self.g.executescript(DDL);self.record();self.g.executescript(DDL);self.assertEqual(self.audit()['receipt_rows'],1)
    def test_all_outcomes(self):self.record(ledger.OUTCOMES);r=self.audit();self.assertEqual(r['outcomes'],dict.fromkeys(ledger.OUTCOMES,1));self.assertEqual(r['exception_rows'],1)
    def test_unmatched(self):self.record(());r=self.audit();self.assertEqual(r['unmatched'],1);self.assertTrue(r['details'][0]['unmatched'])
    def test_valid(self):self.record();self.assertEqual(self.audit()['status'],'LEDGER_MATCH_OBSERVED_DEV');self.assertEqual(self.audit()['details'],[])
    def test_two_rows_gap(self):fp=self.record();self.record(('TOO_CLOSE',),10,7,fp,10);self.assertEqual(self.audit()['receipt_rows'],2)
    def test_advance_without_receipt(self):self.assertRaises(sqlite3.IntegrityError,self.g.execute,cp.ADV,cp.args())
    def test_missing_disposition(self):self.g.execute(REC,rec());self.assertRaises(sqlite3.IntegrityError,self.g.execute,cp.ADV,cp.args())
    def test_extra_disposition(self):self.g.execute(REC,rec());self.g.execute(DIS,dis(7,1,'STORED_VALID'));self.g.execute(DIS,dis(7,2,'DUPLICATE'));self.assertRaises(sqlite3.IntegrityError,self.g.execute,cp.ADV,cp.args())
    def test_wrong_counter(self):self.g.execute(REC,rec());self.g.execute(DIS,dis(7,1,'CONFLICT'));self.assertRaises(sqlite3.IntegrityError,self.g.execute,cp.ADV,cp.args())
    def test_wrong_hash(self):self.g.execute(REC,rec(anchor='b'*64));self.g.execute(DIS,dis(7,1,'STORED_VALID'));self.assertRaises(sqlite3.IntegrityError,self.g.execute,cp.ADV,cp.args())
    def test_invalid_outcome(self):self.g.execute(REC,rec());self.assertRaises(sqlite3.IntegrityError,self.g.execute,DIS,dis(7,1,'OTHER'))
    def test_invalid_binding(self):self.g.execute(REC,rec());self.assertRaises(sqlite3.IntegrityError,self.g.execute,DIS,dis(7,0,'UNREADABLE'))
    def test_duplicate_receipt(self):self.g.execute(REC,rec());self.assertRaises(sqlite3.IntegrityError,self.g.execute,REC,rec())
    def test_duplicate_binding(self):self.g.execute(REC,rec());self.g.execute(DIS,dis(7,1,'STORED_VALID'));self.assertRaises(sqlite3.IntegrityError,self.g.execute,DIS,dis(7,1,'CONFLICT'))
    def test_orphan(self):self.assertRaises(sqlite3.IntegrityError,self.g.execute,DIS,dis(7,1,'STORED_VALID'))
    def test_late_disposition(self):self.record();self.assertRaises(sqlite3.IntegrityError,self.g.execute,DIS,dis(7,2,'CONFLICT'))
    def test_append_only(self):
        self.record();
        for sql in ('DELETE FROM fm_collector_receipts_dev','DELETE FROM fm_collector_dispositions_dev','UPDATE fm_collector_receipts_dev SET matched=0','UPDATE fm_collector_dispositions_dev SET outcome=\'CONFLICT\'','INSERT OR REPLACE INTO fm_collector_dispositions_dev VALUES(7,1,\'CONFLICT\')'):
            self.assertRaises(sqlite3.IntegrityError,self.g.execute,sql)
    def test_rollback(self):
        self.g.execute('INSERT INTO sample VALUES(7,1234)');self.g.execute(REC,rec());self.g.execute(DIS,dis(7,1,'CONFLICT'));self.assertRaises(sqlite3.IntegrityError,self.g.execute,cp.ADV,cp.args());self.g.rollback();self.assertEqual(self.counts(),(0,0,0,0))
    def crash(self,phase):
        script='''import os,sqlite3,sys,json\nc=sqlite3.connect(sys.argv[1]);c.execute("BEGIN IMMEDIATE");c.execute("INSERT INTO sample VALUES(7,1234)");c.execute(sys.argv[3],json.loads(sys.argv[4]));c.execute(sys.argv[5],json.loads(sys.argv[6]))\nif sys.argv[2]=="receipt":os._exit(81)\nc.execute(sys.argv[7],json.loads(sys.argv[8]))\nif sys.argv[2]=="checkpoint":os._exit(82)\nc.commit();os._exit(83)'''
        return subprocess.run([sys.executable,'-B','-I','-c',script,str(self.f.g),phase,REC,json.dumps(rec()),DIS,json.dumps(dis(7,1,'STORED_VALID')),cp.ADV,json.dumps(cp.args())],timeout=10).returncode
    def test_crash_receipt(self):self.assertEqual(self.crash('receipt'),81);self.assertEqual(self.counts(),(0,0,0,0))
    def test_crash_checkpoint(self):self.assertEqual(self.crash('checkpoint'),82);self.assertEqual(self.counts(),(0,0,0,0))
    def test_crash_commit(self):self.assertEqual(self.crash('commit'),83);self.assertEqual(self.counts(),(1,1,1,7));self.assertEqual(self.audit()['receipt_rows'],1)
    def test_source_modified(self):self.record();self.c.execute('UPDATE letture SET valore_milli=123 WHERE id=7');self.assertRaises(ValueError,self.audit)
    def test_source_deleted_old(self):fp=self.record();self.record((),10,7,fp,10);self.c.execute('DELETE FROM letture WHERE id=7');self.assertRaises(ValueError,self.audit)
    def test_source_missing_receipt(self):self.c.execute('INSERT INTO letture VALUES(?,?,?,?,?,?,?,?)',(3,*cp.ROW[1:]));self.record();self.assertRaises(ValueError,self.audit)
    def test_wrong_archive(self):self.record();self.c.execute("UPDATE archivio_meta SET valore='other'");self.assertRaises(ValueError,self.audit)
    def test_detail_cap(self):self.record(('TOO_CLOSE',));r=self.audit(0);self.assertEqual(r['omitted_details'],1);self.assertEqual(r['details'],[])
    def test_migration_legacy_prefix(self):
        self.g.execute('DROP TRIGGER fm_collector_checkpoint_receipt_dev');self.g.execute('DROP TRIGGER fm_collector_receipt_origin_no_delete_dev');self.g.execute('DELETE FROM fm_collector_receipt_origin_dev');self.g.execute(cp.ADV,cp.args());self.g.commit();self.g.executescript(DDL)
        self.assertEqual(self.audit()['undocumented_prefix'],1);self.record(('UNREADABLE',),10,7,cp.ANCHOR,10);r=self.audit();self.assertEqual(r['status'],'PARTIAL_PREFIX');self.assertEqual(r['receipt_rows'],1)
    def test_origin_immutable(self):
        for sql in ('DELETE FROM fm_collector_receipt_origin_dev','UPDATE fm_collector_receipt_origin_dev SET rows_seen=1','INSERT OR REPLACE INTO fm_collector_receipt_origin_dev SELECT * FROM fm_collector_receipt_origin_dev'):
            self.assertRaises(sqlite3.IntegrityError,self.g.execute,sql)
    def test_removed_first_receipt(self):
        fp=self.record();self.record((),10,7,fp,10);self.g.execute('DROP TRIGGER fm_collector_receipt_no_delete_dev');self.g.execute('DROP TRIGGER fm_collector_disposition_no_delete_dev');self.g.execute('DELETE FROM fm_collector_dispositions_dev WHERE row_id=7');self.g.execute('DELETE FROM fm_collector_receipts_dev WHERE row_id=7');self.assertRaises(ValueError,self.audit)
    def test_origin_initialized_after_schema(self):
        db=sqlite3.connect(':memory:');self.addCleanup(db.close);db.executescript(cp.DDL);db.executescript(DDL);db.execute(cp.INIT,{'p0':cp.ENDPOINT,'p1':cp.ARCHIVE,'p2':cp.START});self.assertEqual(db.execute('SELECT last_id,rows_seen FROM fm_collector_receipt_origin_dev').fetchone(),(0,0))
    def test_partial_schema(self):self.g.execute('DROP TABLE fm_collector_dispositions_dev');self.assertRaises(ValueError,self.audit)
    def test_uncommitted_receipt(self):self.g.execute(REC,rec());self.assertRaises(ValueError,self.audit)
    def test_backup_integration(self):
        f=drtests.Tests();f.setUp();self.addCleanup(f.doCleanups);f.g.executescript(DDL)
        fp=cp.fingerprint((10,*cp.ROW[1:]));f.g.execute(REC,rec(10,7,0,fp));f.g.execute(cp.ADV,cp.args(row=10,anchor=fp,old=7,oldanchor=cp.ANCHOR,oldhigh=10,stored=0,unmatched=1));f.g.commit()
        f.export();h=dr.sha(f.dest/'manifest.json');r=ledger.audit(f.dest,h);self.assertEqual(r['status'],'PARTIAL_PREFIX');self.assertEqual(r['receipt_rows'],1);self.assertEqual(r,ledger.audit(f.dest,h));self.assertRaises(ValueError,ledger.audit,f.dest,'0'*64)
if __name__=='__main__':unittest.main(verbosity=2)
