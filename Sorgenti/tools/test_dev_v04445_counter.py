#!/usr/bin/env python3
from pathlib import Path
import sys, sqlite3, tempfile, unittest, re
sys.dont_write_bytecode = True
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'))
from bilancio_contatore_dev import balance
DDL=re.search(r'"""\s*(CREATE TABLE IF NOT EXISTS letture\(.*?)"""',(ROOT/'src/SwissFm.Collector/Archivio/Archivio.cs').read_text(),re.S).group(1)
class Tests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory();self.addCleanup(tmp.cleanup);self.path=Path(tmp.name)/'db.sqlite';self.c=sqlite3.connect(self.path);self.addCleanup(self.c.close)
        self.c.execute(DDL);self.c.execute('CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY,valore TEXT NOT NULL)');self.c.execute("INSERT INTO archivio_meta VALUES('archivio_id','A')");self.c.commit()
        self.cfg=dict(archive_id='A',codice='s',topic='topic',value_key='v',unita='kWh',max_gap_seconds=60,modulo_milli=None,max_rate_milli_hour=None,events=[])
    def ts(self,n):return f'2026-12-01T00:{n:02}:00Z'
    def row(self,n,v,q='VALID',topic='topic'):
        self.c.execute('INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES(?,?,?,?,?,?,?)',('s',topic,'v',self.ts(n),v,q,self.ts(n)));self.c.commit()
    def event(self,n,kind):self.cfg['events'].append(dict(utc=self.ts(n),kind=kind,evidence='fixture'))
    def runbal(self,n=3):return balance(self.path,self.cfg,self.ts(0),self.ts(n))
    def test_empty(self):self.assertIsNone(self.runbal()['total_milli'])
    def test_complete_and_zero(self):
        for n,v in enumerate([100,100,110,125]):self.row(n,v)
        r=self.runbal();self.assertTrue(r['complete']);self.assertEqual(r['total_milli'],25);self.assertEqual(r['covered_seconds'],180)
    def test_reset(self):
        for n,v in enumerate([990000,1000000,0,4000]):self.row(n,v)
        self.event(2,'RESET');r=self.runbal();self.assertEqual(r['known_milli'],14000);self.assertEqual(r['counts']['reset'],1);self.assertIsNone(r['total_milli'])
    def test_unconfirmed_drop(self):
        self.row(0,990);self.row(1,4);r=self.runbal(1);self.assertEqual(r['counts']['unexplained_drop'],1);self.assertIsNone(r['total_milli'])
    def test_rollover(self):
        self.row(0,990);self.row(1,4);self.event(1,'ROLLOVER');self.cfg['modulo_milli']=1000;self.assertEqual(self.runbal(1)['total_milli'],14)
    def test_rollover_without_modulo(self):
        self.row(0,990);self.row(1,4);self.event(1,'ROLLOVER');self.assertEqual(self.runbal(1)['counts']['invalid'],1)
    def test_rollover_without_decrease(self):
        self.row(0,2);self.row(1,4);self.event(1,'ROLLOVER');self.cfg['modulo_milli']=1000;self.assertIsNone(self.runbal(1)['total_milli'])
    def test_replacement_increase_excluded(self):
        self.row(0,2);self.row(1,900);self.event(1,'REPLACEMENT');self.assertEqual(self.runbal(1)['known_milli'],0)
    def test_suspect_never_bridged(self):
        self.row(0,100);self.row(1,1,'SUSPECT');self.row(2,120);self.row(3,125);r=self.runbal();self.assertEqual(r['known_milli'],5);self.assertEqual(r['counts']['invalid'],2)
    def test_gap(self):
        self.row(0,10);self.row(2,30);self.assertEqual(self.runbal(2)['counts']['gap'],1)
    def test_rate(self):
        self.row(0,10);self.row(1,30);self.cfg['max_rate_milli_hour']=1199;self.assertEqual(self.runbal(1)['counts']['rate'],1);self.cfg['max_rate_milli_hour']=1200;self.assertEqual(self.runbal(1)['total_milli'],20)
    def test_period_edges(self):
        self.row(1,10);self.row(2,30);r=self.runbal();self.assertEqual(r['known_milli'],20);self.assertIsNone(r['total_milli'])
    def test_mapping(self):
        self.row(0,10);self.row(1,30,topic='different');self.assertEqual(self.runbal(1)['counts']['mapping'],1)
    def test_wrong_archive(self):self.cfg['archive_id']='B';self.assertRaises(ValueError,self.runbal)
    def test_missing_event(self):self.row(0,10);self.event(1,'RESET');self.assertRaises(ValueError,self.runbal)
    def test_duplicate_event(self):self.event(1,'RESET');self.event(1,'ROLLOVER');self.assertRaises(ValueError,self.runbal)
    def test_event_without_previous(self):self.row(1,10);self.event(1,'RESET');self.assertRaises(ValueError,self.runbal)
    def test_unit(self):self.cfg['unita']='C';self.assertRaises(ValueError,self.runbal)
    def test_negative_counter(self):self.row(0,-1);self.row(1,0);self.assertEqual(self.runbal(1)['counts']['invalid'],1)
    def test_reproducible_read_only(self):
        self.row(0,0);self.row(1,10);before=self.path.read_bytes();r=self.runbal(1);self.assertEqual(r,self.runbal(1));self.assertEqual(before,self.path.read_bytes());self.cfg['max_gap_seconds']=61;self.assertNotEqual(r['config_sha256'],self.runbal(1)['config_sha256'])
    def test_23_and_25_hour_days(self):
        for start,end,secs in [('2026-03-28T23:00:00Z','2026-03-29T22:00:00Z',82800),('2026-10-24T22:00:00Z','2026-10-25T23:00:00Z',90000)]:
            self.cfg['max_gap_seconds']=secs
            for ts,v in [(start,0),(end,secs*1000//3600)]:self.c.execute('INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES(?,?,?,?,?,?,?)',('s','topic','v',ts,v,'VALID',ts))
            self.c.commit();r=balance(self.path,self.cfg,start,end);self.assertEqual(r['duration_seconds'],secs);self.assertEqual(r['total_milli'],secs*1000//3600)
if __name__=='__main__':unittest.main(verbosity=2)
