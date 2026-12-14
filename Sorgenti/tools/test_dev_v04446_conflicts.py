#!/usr/bin/env python3
"""SQLite tests of the production DDL and insert statement, not a .NET execution."""
import re
import sqlite3
import sys
import tempfile
import unittest
from contextlib import closing
from pathlib import Path
sys.dont_write_bytecode = True
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'))
from conflitti_geo_dev import report
SRC=(ROOT/'src/SwissFm.Infrastructure/Database.cs').read_text()
def raw(name): return re.search(name+r'="""(.*?)""";',SRC,re.S).group(1)
DDL=raw('LiveConflictSchemaSql'); INSERT=raw('InsertLiveConflictSql')
class Tests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory();self.addCleanup(tmp.cleanup);self.path=Path(tmp.name)/'geo.sqlite'
        self.db=sqlite3.connect(self.path);self.addCleanup(self.db.close)
        with closing(sqlite3.connect(ROOT/'fixtures/management_synthetic_2025.sqlite')) as source:source.backup(self.db)
        self.db.execute('PRAGMA foreign_keys=ON')
        for name in ('schema_fm_v030.sql','schema_telemetry_v031.sql'): self.db.executescript((ROOT/'db/schema'/name).read_text())
        self.db.executescript(raw('LiveTelemetrySchemaSql'))
        self.db.execute("INSERT INTO fm_telemetry_devices_v031(id,portfolio_id,building_id,device_code,protocol,status,evidence_ref,created_by) VALUES(100,1,1,'ELEC','MANUAL','ACTIVE','test',1)")
        for n in (101,102):
            self.db.execute("INSERT INTO fm_telemetry_points_v031(id,portfolio_id,building_id,device_id,channel_code,label,sensor_family,metric_code,unit_code,reading_kind,origin,evidence_ref,created_by) VALUES(?,1,1,100,?,'test',1,'energy','kWh','CUMULATIVE','METER','test',1)",(n,str(n)))
            self.db.execute("INSERT INTO fm_telemetry_live_bindings_v0430(id,portfolio_id,point_id,topic,min_interval_seconds,evidence_ref,created_by) VALUES(?,1,?,'test',1,'test',1)",(n,n))
            self.db.execute("INSERT INTO fm_telemetry_samples_v031(id,point_id,observed_at_utc,value_milli,quality) VALUES(?,?,'2026-12-01T00:00:00Z',1000,'VALID')",(n,n))
        self.db.commit();self.db.executescript(DDL)
    def insert(self,v=2000,b=101,s=101,k='COLLECTOR'):
        self.db.execute(INSERT,dict(p0=s,p1=b,p2=v,p3=k,p4='2026-12-01T00:00:01Z'))
    def count(self):return self.db.execute('SELECT count(*) FROM fm_live_conflicts_dev').fetchone()[0]
    def test_additive_repeatable(self):
        self.insert();self.db.commit();self.db.executescript(DDL);self.assertEqual(self.count(),1);self.assertEqual(self.db.execute('SELECT count(*) FROM fm_telemetry_samples_v031').fetchone()[0],2)
    def test_idempotent(self):self.insert();self.insert();self.assertEqual(self.count(),1)
    def test_distinct_source(self):self.insert();self.insert(k='MQTT');self.assertEqual(self.count(),2)
    def test_distinct_value(self):self.insert();self.insert(3000);self.assertEqual(self.count(),2)
    def test_wrong_binding(self):self.assertRaises(sqlite3.IntegrityError,self.insert,b=102)
    def test_equal_value(self):self.assertRaises(sqlite3.IntegrityError,self.insert,v=1000)
    def test_invalid_source(self):self.assertRaises(sqlite3.IntegrityError,self.insert,k='OTHER')
    def test_invalid_range(self):self.assertRaises(sqlite3.IntegrityError,self.insert,v=9000000000000001)
    def test_retired_binding(self):
        self.db.execute("UPDATE fm_telemetry_live_bindings_v0430 SET state='RETIRED',retired_by=1,retired_at_utc='2026-12-01T00:00:00Z' WHERE id=101");self.assertRaises(sqlite3.IntegrityError,self.insert)
    def test_immutable(self):
        self.insert()
        for sql in ('UPDATE fm_live_conflicts_dev SET candidate_milli=5','DELETE FROM fm_live_conflicts_dev','INSERT OR REPLACE INTO fm_live_conflicts_dev SELECT id,sample_id,binding_id,candidate_milli+1,source_kind,first_received_utc FROM fm_live_conflicts_dev','INSERT OR REPLACE INTO fm_live_conflicts_dev(sample_id,binding_id,candidate_milli,source_kind,first_received_utc) SELECT sample_id,binding_id,candidate_milli,source_kind,first_received_utc FROM fm_live_conflicts_dev'):
            with self.assertRaises(sqlite3.IntegrityError):self.db.execute(sql)
        self.assertEqual(self.count(),1)
    def test_rollback(self):self.insert();self.db.rollback();self.assertEqual(self.count(),0)
    def test_preserves_original(self):self.insert();self.assertEqual(self.db.execute('SELECT value_milli FROM fm_telemetry_samples_v031 WHERE id=101').fetchone()[0],1000)
    def test_reopen(self):
        self.insert();self.db.commit()
        with sqlite3.connect(self.path) as other:self.assertEqual(other.execute('SELECT count(*) FROM fm_live_conflicts_dev').fetchone()[0],1)
    def test_capacity_boundary(self):
        self.db.execute("INSERT INTO fm_live_conflicts_dev VALUES(100000,101,101,2000,'COLLECTOR','2026-12-01T00:00:01Z')")
        self.insert();self.assertRaises(sqlite3.IntegrityError,self.insert,v=3000);self.assertEqual(self.count(),1)
    def test_fk_integrity(self):self.insert();self.assertEqual(self.db.execute('PRAGMA foreign_key_check').fetchall(),[])
    def test_report_pagination(self):
        self.insert();self.insert(v=3000);self.db.commit();a=report(self.path,1,limit=1);b=report(self.path,1,after=a['next_after'],limit=1)
        self.assertEqual(a['distinct_conflicts'],2);self.assertTrue(a['more']);self.assertFalse(b['more']);self.assertFalse(b['repair_allowed']);self.assertEqual(b['rows'][0]['candidate_milli'],3000)
    def test_report_no_mutation(self):
        self.insert();self.db.commit();before=self.path.read_bytes();report(self.path,1);self.assertEqual(before,self.path.read_bytes())
    def test_report_missing_schema(self):
        self.db.execute('DROP TABLE fm_live_conflicts_dev');self.db.commit();self.assertRaises(ValueError,report,self.path,1)
    def test_report_scope(self):
        self.db.execute("INSERT INTO portfolios(id,name) VALUES(2,'Altro portafoglio sintetico')");self.insert();self.db.commit();self.assertEqual(report(self.path,2)['distinct_conflicts'],0)
    def test_report_invalid_input(self):self.assertRaises(ValueError,report,self.path,1,limit=1001);self.assertRaises(ValueError,report,self.path,999999)
if __name__=='__main__':unittest.main(verbosity=2)
