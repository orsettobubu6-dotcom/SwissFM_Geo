#!/usr/bin/env python3
"""Reconcile sealed paired backups on real production DDL, with synthetic readings."""
import hashlib
import pathlib
import sqlite3
import sys
import unittest
from unittest.mock import patch
sys.dont_write_bytecode = True
ROOT=pathlib.Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'))
import riconcilia_storico_dev as h
import disaster_recovery_dev as dr
import test_dev_v044416_checkpoint as cp
import test_dev_v04443_backup as spool
import test_dev_v04446_conflicts as geo

START='2026-12-01T00:00:00Z'; T1='2026-12-01T01:00:00Z'; T2='2026-12-01T02:00:00Z'; END='2026-12-01T03:00:00Z'
PLAN=[dict(codice='energy',point_id=103,binding_id=103,portfolio_id=1,building_id=1,unit='kWh',topic='meter',value_key='energy')]

class Tests(unittest.TestCase):
    def setUp(self):
        cf=spool.BackupTests();cf.setUp();self.addCleanup(cf.doCleanups)
        gf=geo.Tests();gf.setUp();self.addCleanup(gf.doCleanups)
        self.c,self.g=cf.c,gf.db;self.collector,self.geo=cf.src,gf.path;self.dest=cf.root/'sealed'
        self.c.execute('INSERT INTO archivio_meta VALUES(?,?)',('archivio_id',cp.ARCHIVE))
        self.g.execute("INSERT INTO fm_telemetry_points_v031(id,portfolio_id,building_id,device_id,channel_code,label,sensor_family,metric_code,unit_code,reading_kind,origin,evidence_ref,created_by) VALUES(103,1,1,100,'hist','test',1,'energy','kWh','CUMULATIVE','METER','test',1)")
        self.g.execute("INSERT INTO fm_telemetry_live_bindings_v0430(id,portfolio_id,point_id,topic,value_key,min_interval_seconds,evidence_ref,created_by,created_at_utc) VALUES(103,1,103,'meter','energy',1,'test',1,'2026-11-01T00:00:00Z')")
        self.g.executescript(cp.DDL);self.g.execute(cp.INIT,{'p0':cp.ENDPOINT,'p1':cp.ARCHIVE,'p2':cp.START})
        self.add_c(1,START,1000);self.add_c(7,T1,2000)
        a=self.anchor(1);b=self.anchor(7)
        self.g.execute(cp.ADV,cp.args(row=1,anchor=a,high=7));self.g.execute(cp.ADV,cp.args(row=7,anchor=b,high=7,old=1,oldanchor=a,oldhigh=7))
        self.add_g(START,1000);self.add_g(T1,2000)
    def anchor(self,i):return cp.fingerprint(tuple(self.c.execute('SELECT id,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,motivo,ora_fonte FROM letture WHERE id=?',(i,)).fetchone()))
    def add_c(self,i,t,v,code='energy',topic='meter',quality='VALID'):
        self.c.execute('INSERT INTO letture(id,codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?,?)',(i,code,topic,'energy',t,v,quality,t,'','SENSORE'))
    def add_g(self,t,v,quality='VALID',evidence='Lettura automatica, collegamento n. 103',reset=0):
        self.g.execute('INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality,evidence_ref,reset_flag) VALUES(103,?,?,?,?,?)',(t,v,quality,evidence,reset))
    def modify_sample(self,sql,args=()):
        # Synthetic fixture modification only; recreate production trigger before sealing.
        ddl=self.g.execute("SELECT sql FROM sqlite_schema WHERE name='fm_tel_samples_no_update_v031'").fetchone()[0]
        self.g.execute('DROP TRIGGER fm_tel_samples_no_update_v031');self.g.execute(sql,args);self.g.execute(ddl)
    def seal(self):
        self.c.commit();self.g.commit();dr.export(self.geo,self.collector,self.dest,services_stopped=True);return dr.sha(self.dest/'manifest.json')
    def run_audit(self,plan=None,start=START,end=END,**kw):
        d=self.seal();return h.audit(self.dest,PLAN if plan is None else plan,start,end,d,**kw)
    def test_match_noncontiguous_ids(self):
        r=self.run_audit();self.assertEqual(r['status'],'MATCH_OBSERVED_DEV');self.assertEqual(r['counts']['match_observed'],2);self.assertTrue(r['checkpoint_count_match']);self.assertFalse(r['repair_allowed'])
    def test_reproducible(self):
        d=self.seal();a=h.audit(self.dest,PLAN,START,END,d);b=h.audit(self.dest,PLAN,START,END,d);self.assertEqual(a,b)
    def test_pending_missing(self):
        self.add_c(10,T2,3000);r=self.run_audit();self.assertEqual(r['status'],'PENDING');self.assertEqual(r['counts']['collector_only_pending'],1);self.assertEqual(r['details'][0]['collector_id'],10)
    def test_pending_present(self):
        self.add_c(10,T2,3000);self.add_g(T2,3000);r=self.run_audit();self.assertEqual(r['status'],'PENDING');self.assertEqual(r['counts']['match_pending'],1)
    def test_traversed_missing(self):
        self.add_c(3,T2,3000);r=self.run_audit();self.assertEqual(r['counts']['collector_only_traversed'],1);self.assertFalse(r['checkpoint_count_match']);self.assertEqual(r['status'],'DIFFERENCES')
    def test_old_history_deleted_anchor_still_matches(self):
        self.c.execute('DELETE FROM letture WHERE id=1');r=self.run_audit();self.assertFalse(r['checkpoint_count_match']);self.assertEqual(r['counts']['geo_only'],1)
    def test_wrong_value(self):
        self.modify_sample('UPDATE fm_telemetry_samples_v031 SET value_milli=999 WHERE point_id=103 AND observed_at_utc=?',(START,));self.assertEqual(self.run_audit()['counts']['value_diff'],1)
    def test_wrong_quality(self):
        self.modify_sample("UPDATE fm_telemetry_samples_v031 SET quality='SUSPECT' WHERE point_id=103 AND observed_at_utc=?",(START,));self.assertEqual(self.run_audit()['counts']['quality_diff'],1)
    def test_wrong_evidence(self):
        self.modify_sample("UPDATE fm_telemetry_samples_v031 SET evidence_ref='manuale' WHERE point_id=103 AND observed_at_utc=?",(START,));self.assertEqual(self.run_audit()['counts']['binding_diff'],1)
    def test_reset_flag(self):
        self.modify_sample('UPDATE fm_telemetry_samples_v031 SET reset_flag=1 WHERE point_id=103 AND observed_at_utc=?',(START,));self.assertEqual(self.run_audit()['counts']['reset_flag'],1)
    def test_mapping_mismatch(self):
        self.c.execute("UPDATE letture SET indirizzo='other' WHERE id=1");self.assertEqual(self.run_audit()['counts']['mapping_diff'],1)
    def test_unmapped(self):
        self.add_c(10,T2,3,code='other');r=self.run_audit();self.assertEqual(r['status'],'INCOMPLETE_SCOPE');self.assertEqual(r['unmapped_collector_rows'],1)
    def test_geo_only(self):
        self.add_g(T2,3);r=self.run_audit();self.assertEqual(r['counts']['geo_only'],1)
    def test_collector_conflict(self):
        self.c.execute("INSERT INTO conflitti_letture(evento_id,codice,osservata_utc,ricevuta_utc,valore_originale_milli,valore_ricevuto_milli) VALUES('x','energy',?,?,1000,999)",(START,START));r=self.run_audit();self.assertEqual(r['conflicts'],1);self.assertEqual(r['status'],'DIFFERENCES')
    def test_geo_conflict(self):
        self.g.execute("INSERT INTO fm_live_conflicts_dev(sample_id,binding_id,candidate_milli,source_kind,first_received_utc) SELECT id,103,999,'COLLECTOR',? FROM fm_telemetry_samples_v031 WHERE point_id=103 AND observed_at_utc=?",(START,START));self.assertEqual(self.run_audit()['conflicts'],1)
    def test_duplicate_mapping(self):self.assertRaises(ValueError,h.mappings,PLAN*2)
    def test_duplicate_topic_key(self):self.assertRaises(ValueError,h.mappings,PLAN+[dict(PLAN[0],codice='b',point_id=104,binding_id=104)])
    def test_wrong_unit(self):self.assertRaisesRegex(ValueError,'scope',self.run_audit,[dict(PLAN[0],unit='m3')])
    def test_wrong_building(self):self.assertRaisesRegex(ValueError,'scope',self.run_audit,[dict(PLAN[0],building_id=2)])
    def test_retired_full_period(self):
        self.g.execute("UPDATE fm_telemetry_live_bindings_v0430 SET state='RETIRED',retired_by=1,retired_at_utc=? WHERE id=103",(END,));self.assertEqual(self.run_audit()['status'],'MATCH_OBSERVED_DEV')
    def test_retired_during_period(self):
        self.g.execute("UPDATE fm_telemetry_live_bindings_v0430 SET state='RETIRED',retired_by=1,retired_at_utc=? WHERE id=103",(T1,));self.assertRaisesRegex(ValueError,'full period',self.run_audit)
    def test_period_before_binding(self):self.assertRaisesRegex(ValueError,'created after',self.run_audit,start='2026-10-01T00:00:00Z')
    def test_before_checkpoint_start(self):self.assertRaisesRegex(ValueError,'precedes',self.run_audit,start='2025-12-01T00:00:00Z')
    def test_half_open_end(self):self.add_c(10,END,3000);self.assertEqual(self.run_audit()['status'],'MATCH_OBSERVED_DEV')
    def test_empty(self):self.assertEqual(self.run_audit(start=T2)['status'],'INCOMPLETE_SCOPE')
    def test_detail_cap(self):self.add_g(T2,3);r=self.run_audit(max_details=0);self.assertEqual(r['details'],[]);self.assertEqual(r['omitted_details'],1);self.assertEqual(r['status'],'DIFFERENCES')
    def test_budget(self):
        with patch.object(h,'MAX_ROWS',1):self.assertRaisesRegex(ValueError,'budget',self.run_audit)
    def test_manifest_digest(self):self.seal();self.assertRaisesRegex(ValueError,'digest mismatch',h.audit,self.dest,PLAN,START,END,'0'*64)
    def test_read_only(self):
        d=self.seal();before={p.name:dr.sha(p) for p in self.dest.iterdir()};h.audit(self.dest,PLAN,START,END,d);self.assertEqual(before,{p.name:dr.sha(p) for p in self.dest.iterdir()})
    def test_uncertain_time_marker_mismatch(self):
        self.modify_sample("UPDATE fm_telemetry_samples_v031 SET evidence_ref=evidence_ref||'; ORA_INCERTA' WHERE point_id=103 AND observed_at_utc=?",(START,));self.assertEqual(self.run_audit()['counts']['time_evidence_diff'],1)
    def test_manual_source_event(self):
        self.modify_sample("UPDATE fm_telemetry_samples_v031 SET source_event_id='manual-1' WHERE point_id=103 AND observed_at_utc=?",(START,));self.assertEqual(self.run_audit()['counts']['source_event_diff'],1)
    def test_overlapping_membership(self):
        self.g.execute("INSERT INTO portfolio_buildings(portfolio_id,building_id,valid_from,evidence_ref) VALUES(1,1,'2026-11-01','test')");self.assertRaisesRegex(ValueError,'membership',self.run_audit)
    def test_unmapped_detail(self):
        self.add_c(10,T2,3,code='other');r=self.run_audit();self.assertEqual(r['details'][0]['collector_id'],10);self.assertIsNone(r['details'][0]['geo_id']);self.assertEqual(r['collector_rows_beyond_checkpoint'],1)
    def test_report_hash(self):
        r=self.run_audit();digest=r.pop('report_sha256');self.assertEqual(digest,hashlib.sha256(h.canonical(r)).hexdigest())
if __name__=='__main__':unittest.main(verbosity=2)
