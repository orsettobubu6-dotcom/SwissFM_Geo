#!/usr/bin/env python3
"""Scope reconciliation tests with actual table DDL, real reports and isolated synthetic DBs."""
import copy
import json
import pathlib
import re
import sqlite3
import sys
import tempfile
import unittest
from unittest.mock import patch
sys.dont_write_bytecode = True
ROOT=pathlib.Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'))
import audit_associazione_dev as audit
import consolida_energia_dev as c
import test_dev_v044412_tariffs as fixture
from baseline_cea_dev import canonical,sha

class Tests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory();self.addCleanup(tmp.cleanup);self.root=pathlib.Path(tmp.name)
        self.cp=self.root/'collector.sqlite';self.gp=self.root/'geo.sqlite'
        self.c=sqlite3.connect(self.cp);self.g=sqlite3.connect(self.gp);self.addCleanup(self.c.close);self.addCleanup(self.g.close)
        self.c.execute(fixture.DDL);self.c.execute('CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY,valore TEXT NOT NULL)');self.c.execute("INSERT INTO archivio_meta VALUES('archivio_id','A')")
        spool=(ROOT/'src/SwissFm.Collector/Archivio/Spool.cs').read_text();self.c.execute(re.search(r'SchemaConflitti="""(.*?)"""',spool,re.S).group(1))
        schema=(ROOT/'db/schema/schema_telemetry_v031.sql').read_text();geo=(ROOT/'src/SwissFm.Infrastructure/Database.cs').read_text();port=(ROOT/'db/schema/schema_portfolio.sql').read_text();base=(ROOT/'db/schema/schema.sql').read_text()
        for source,name in [(base,'buildings'),(port,'portfolios'),(port,'portfolio_buildings'),(schema,'fm_telemetry_points_v031'),(schema,'fm_telemetry_samples_v031'),(geo,'fm_telemetry_live_bindings_v0430'),(geo,'fm_live_conflicts_dev')]:
            self.g.execute(re.search(r'CREATE TABLE IF NOT EXISTS '+name+r'\s*\(.*?\n\s*\);',source,re.S).group())
        self.g.execute("INSERT INTO buildings(id,egid,source) VALUES(1,12345,'REA')");self.g.execute("INSERT INTO portfolios(id,name) VALUES(1,'test')")
        self.g.execute("INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,evidence_ref) VALUES(1,1,'2026-01-01','test')")
        self.g.execute("INSERT INTO fm_telemetry_points_v031(id,portfolio_id,building_id,device_id,channel_code,label,sensor_family,metric_code,unit_code,reading_kind,origin,evidence_ref,created_by) VALUES(1,1,1,1,'E1','label',1,'energy','kWh','CUMULATIVE','METER','fixture',1)")
        self.g.execute("INSERT INTO fm_telemetry_live_bindings_v0430(id,portfolio_id,point_id,topic,value_key,min_interval_seconds,evidence_ref,created_by,created_at_utc) VALUES(1,1,1,'topic','v',1,'test',1,'2026-01-01T00:00:00Z')")
        self.cfg,self.contract=fixture.configuration();self.factors=json.loads((ROOT/'fixtures/emissioni_dev/factors_synthetic.json').read_text());self.start=fixture.START;self.end=fixture.END
        for i in range(4):
            ts=c.cea.stamp(c.cea.utc(self.start)+i*c.cea.HOUR);v=i*100000
            self.c.execute('INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES(?,?,?,?,?,?,?)',('s','topic','v',ts,v,'VALID',ts))
            self.g.execute('INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality,evidence_ref) VALUES(1,?,?,?,?)',(ts,v,'VALID','Lettura automatica, collegamento n. 1'))
        self.c.commit();self.g.commit();self.env=c.run(self.cp,self.cfg,self.contract,self.factors,self.start,self.end)
        self.assoc=dict(portfolio_id=1,building_id=1,egid=12345,point_id=1,binding_id=1,channel_code='E1',mapping_sha256=audit.mapping_hash(self.cfg),site_id=self.contract['site_id'],boundary=self.contract['boundary'],evidence='synthetic operator declaration')
    def runaudit(self): return audit.audit(self.cp,self.gp,self.assoc,self.env)
    def change(self,db,sql,params=()):db.execute(sql,params);db.commit()
    def edit(self,fn):
        p=json.loads(self.env['payload']);fn(p);raw=canonical(p);self.env.update(payload=raw.decode(),sha256=sha(raw))
    def test_match_including_end(self):
        r=self.runaudit();self.assertEqual(r['status'],'MATCH_OBSERVED_DEV');self.assertEqual(r['counts']['match'],4);self.assertFalse(r['authorization_granted']);self.assertFalse(r['cea_regression_verified'])
    def test_repeatable(self):self.assertEqual(self.runaudit(),self.runaudit())
    def test_readonly(self):
        before=(self.cp.read_bytes(),self.gp.read_bytes());self.runaudit();self.assertEqual(before,(self.cp.read_bytes(),self.gp.read_bytes()))
    def test_cross_portfolio(self):self.assoc['portfolio_id']=2;self.assertRaisesRegex(ValueError,'scope',self.runaudit)
    def test_wrong_building(self):self.assoc['building_id']=2;self.assertRaises(ValueError,self.runaudit)
    def test_wrong_egid(self):self.assoc['egid']=987;self.assertRaises(ValueError,self.runaudit)
    def test_wrong_channel(self):self.assoc['channel_code']='other';self.assertRaises(ValueError,self.runaudit)
    def test_wrong_binding(self):self.assoc['binding_id']=2;self.assertRaises(ValueError,self.runaudit)
    def test_wrong_unit(self):self.change(self.g,"UPDATE fm_telemetry_points_v031 SET unit_code='m3'");self.assertRaises(ValueError,self.runaudit)
    def test_inactive(self):self.change(self.g,"UPDATE fm_telemetry_points_v031 SET state='SUSPENDED'");self.assertRaises(ValueError,self.runaudit)
    def test_late_binding(self):self.change(self.g,'UPDATE fm_telemetry_live_bindings_v0430 SET created_at_utc=?',(self.end,));self.assertRaises(ValueError,self.runaudit)
    def test_wrong_topic(self):self.change(self.g,"UPDATE fm_telemetry_live_bindings_v0430 SET topic='other'");self.assertRaises(ValueError,self.runaudit)
    def test_membership(self):self.change(self.g,"UPDATE portfolio_buildings SET valid_to='2026-01-02'");self.assertRaises(ValueError,self.runaudit)
    def test_missing_end(self):self.change(self.g,'DELETE FROM fm_telemetry_samples_v031 WHERE observed_at_utc=?',(self.end,));r=self.runaudit();self.assertEqual(r['status'],'DIFFERENCES');self.assertEqual(r['counts']['collector_only'],1)
    def test_value_difference(self):self.change(self.g,'UPDATE fm_telemetry_samples_v031 SET value_milli=value_milli+1 WHERE observed_at_utc=?',(self.end,));self.assertEqual(self.runaudit()['counts']['value_diff'],1)
    def test_quality_difference(self):self.change(self.g,"UPDATE fm_telemetry_samples_v031 SET quality='SUSPECT' WHERE observed_at_utc=?",(self.end,));self.assertEqual(self.runaudit()['counts']['quality_diff'],1)
    def test_manual_not_automatic(self):self.change(self.g,"UPDATE fm_telemetry_samples_v031 SET evidence_ref='manual' WHERE observed_at_utc=?",(self.end,));self.assertEqual(self.runaudit()['counts']['binding_diff'],1)
    def test_reset_flag(self):self.change(self.g,'UPDATE fm_telemetry_samples_v031 SET reset_flag=1 WHERE observed_at_utc=?',(self.end,));self.assertEqual(self.runaudit()['counts']['reset_flag'],1)
    def test_geo_conflict(self):
        self.change(self.g,"INSERT INTO fm_live_conflicts_dev(sample_id,binding_id,candidate_milli,source_kind,first_received_utc) VALUES(4,1,333333,'MQTT',?)",(self.end,));r=self.runaudit();self.assertEqual(r['status'],'DIFFERENCES');self.assertEqual(r['conflicts_geo'],1)
    def test_collector_conflict(self):
        self.change(self.c,"INSERT INTO conflitti_letture(evento_id,codice,osservata_utc,ricevuta_utc,valore_originale_milli,valore_ricevuto_milli) VALUES('event','s',?,?,300000,333333)",(self.end,self.end));r=self.runaudit();self.assertEqual(r['status'],'DIFFERENCES');self.assertEqual(r['conflicts_collector'],1)
    def test_missing_conflict_schema(self):self.change(self.c,'DROP TABLE conflitti_letture');r=self.runaudit();self.assertEqual(r['status'],'INCOMPLETE');self.assertIsNone(r['conflicts_collector'])
    def test_stale_report(self):self.change(self.c,'UPDATE letture SET valore_milli=400000 WHERE osservata_utc=?',(self.end,));self.assertRaisesRegex(ValueError,'non riproducibile',self.runaudit)
    def test_tamper_summary_rehashed(self):self.edit(lambda p:p['summary'].update(gross_chf='0.01'));self.assertRaisesRegex(ValueError,'riepilogo',self.runaudit)
    def test_tamper_joint_rehashed(self):self.edit(lambda p:p['reports']['joint']['cost'].update(gross_chf='0.01'));self.assertRaisesRegex(ValueError,'non riproducibile',self.runaudit)
    def test_tamper_envelope(self):self.env['payload']+=' ';self.assertRaisesRegex(ValueError,'hash',self.runaudit)
    def test_wrong_mapping(self):self.assoc['mapping_sha256']='0'*64;self.assertRaises(ValueError,self.runaudit)
    def test_wrong_site(self):self.assoc['site_id']='other';self.assertRaises(ValueError,self.runaudit)
    def test_duplicate_json(self):self.assertRaises(ValueError,audit.strict_load,'{"a":1,"a":2}')
    def test_same_db(self):self.assertRaises(ValueError,audit.audit,self.cp,self.cp,self.assoc,self.env)
    def test_incomplete(self):
        self.change(self.c,'DELETE FROM letture WHERE osservata_utc=?',(self.end,));self.change(self.g,'DELETE FROM fm_telemetry_samples_v031 WHERE observed_at_utc=?',(self.end,));self.env=c.run(self.cp,self.cfg,self.contract,self.factors,self.start,self.end);self.assertEqual(self.runaudit()['status'],'INCOMPLETE')
    def test_snapshot_concurrent(self):
        original=audit.combined
        def mutate(*a,**kw):
            self.change(self.g,'UPDATE fm_telemetry_samples_v031 SET value_milli=400000 WHERE observed_at_utc=?',(self.end,));return original(*a,**kw)
        with patch.object(audit,'combined',side_effect=mutate):self.assertEqual(self.runaudit()['status'],'MATCH_OBSERVED_DEV')
        self.assertEqual(self.runaudit()['status'],'DIFFERENCES')

if __name__=='__main__':unittest.main(verbosity=2)
