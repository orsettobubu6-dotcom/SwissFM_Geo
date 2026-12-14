#!/usr/bin/env python3
from pathlib import Path
import sys, sqlite3, tempfile, unittest, re, hashlib
sys.dont_write_bytecode = True
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'))
from riconcilia_dev import reconcile
from confronta_ripristino_dev import audit
from esporta_spool_dev import export
A=(ROOT/'src/SwissFm.Collector/Archivio/Archivio.cs').read_text();S=(ROOT/'src/SwissFm.Collector/Archivio/Spool.cs').read_text();G=(ROOT/'db/schema/schema_telemetry_v031.sql').read_text()
class Tests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory();self.addCleanup(tmp.cleanup);self.dir=Path(tmp.name);self.cp=self.dir/'c.db';self.gp=self.dir/'g.db';self.back=self.dir/'backup';self.c=sqlite3.connect(self.cp);self.g=sqlite3.connect(self.gp);self.addCleanup(self.c.close);self.addCleanup(self.g.close)
        self.c.execute('PRAGMA journal_mode=WAL');self.c.execute(re.search(r'"""\s*(CREATE TABLE IF NOT EXISTS letture\(.*?)"""',A,re.S).group(1));self.c.execute('CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY,valore TEXT NOT NULL)');self.c.executemany('INSERT INTO archivio_meta VALUES(?,?)',[('archivio_id','archive-A'),('spool_durevole_sperimentale_v1','1')]);
        for n in ('SchemaSpool','SchemaConflitti','SchemaRicevute','SchemaConflittiIdentita','SchemaIdentitaNonValide'):self.c.execute(re.search(n+r'="""(.*?)"""',S,re.S).group(1))
        # Extract exact table DDL; no FK parent fixtures needed for this read-only isolated comparison.
        for n in ('points','samples'):self.g.execute(re.search(r'CREATE TABLE IF NOT EXISTS fm_telemetry_'+n+r'_v031 \(.*?\n\);',G,re.S).group())
        self.g.execute("INSERT INTO fm_telemetry_points_v031(id,portfolio_id,building_id,device_id,channel_code,label,sensor_family,metric_code,unit_code,reading_kind,origin,evidence_ref,created_by) VALUES(1,1,1,1,'code','label',1,'energy','kWh','CUMULATIVE','METER','fixture',1)");self.c.commit();self.g.commit()
        self.mapping=[dict(codice='s',point_id=1,unita='kWh',topic='test',value_key='')]
    def t(self,n):return f'2026-11-01T00:00:{n:02}Z'
    def col(self,n,value=10,quality='VALID',topic='test'):
        self.c.execute('INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES(?,?,?,?,?,?,?)',('s',topic,'',self.t(n),value,quality,self.t(n)));self.c.commit()
    def geo(self,n,value=10,quality='VALID'):
        self.g.execute('INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality) VALUES(1,?,?,?)',(self.t(n),value,quality));self.g.commit()
    def runrec(self,**kwargs):return reconcile(self.cp,self.gp,self.mapping,self.t(0),self.t(59),**kwargs)
    def test_empty_not_success(self):self.assertEqual(self.runrec()['decision'],'INCOMPLETE_NO_DATA')
    def test_exact_and_no_mutation(self):
        self.col(1);self.geo(1);before=(self.c.total_changes,self.g.total_changes);r=self.runrec();self.assertEqual(r['decision'],'MATCH_OBSERVED');self.assertEqual(before,(self.c.total_changes,self.g.total_changes));self.assertEqual(self.c.execute('SELECT count(*) FROM letture').fetchone()[0],1)
    def test_old_missing_and_geo_only(self):
        self.col(1);self.geo(2);r=self.runrec();self.assertEqual(r['points'][0]['counts']['collector_only'],1);self.assertEqual(r['points'][0]['counts']['geo_only'],1);self.assertFalse(r['repair_allowed'])
    def test_conflict_not_rewritten(self):
        self.col(1,10);self.geo(1,11);r=self.runrec();self.assertEqual(r['points'][0]['counts']['value_diff'],1);self.assertEqual(self.g.execute('SELECT value_milli FROM fm_telemetry_samples_v031').fetchone()[0],11)
    def test_quality_difference(self):self.col(1,quality='SUSPECT');self.geo(1);self.assertEqual(self.runrec()['points'][0]['counts']['quality_diff'],1)
    def test_wrong_topic(self):self.col(1,topic='changed');self.geo(1);self.assertEqual(self.runrec()['points'][0]['counts']['mapping_mismatch'],1)
    def test_wrong_unit(self):self.mapping[0]['unita']='L';self.assertRaises(ValueError,self.runrec)
    def test_duplicate_mapping(self):self.mapping.append(self.mapping[0].copy());self.assertRaises(ValueError,self.runrec)
    def test_bounds(self):self.col(0);self.geo(0);self.col(59);self.assertEqual(self.runrec()['points'][0]['counts']['same'],1);self.assertEqual(self.runrec()['differences'],0)
    def test_limited_examples_not_counts(self):
        for n in range(1,5):self.col(n)
        r=self.runrec(max_examples=1);self.assertEqual(r['differences'],4);self.assertEqual(len(r['points'][0]['examples']),1)
    def test_matching_backup_no_permission(self):
        self.col(1);export(self.cp,self.back);r=audit(self.cp,self.back);self.assertEqual(r['decision'],'MATCH_OBSERVED_NOT_RESTORE_APPROVAL');self.assertFalse(r['restore_allowed'])
    def test_live_new_receipt_and_reading(self):
        export(self.cp,self.back);self.col(1);self.c.execute("INSERT INTO ricevute_mqtt_dev VALUES('g','t','id','sha','evt',1)");self.c.commit();r=audit(self.cp,self.back);self.assertEqual(r['tables']['ricevute_mqtt_dev']['live_only'],1);self.assertEqual(r['tables']['letture']['live_only'],1);self.assertEqual(r['decision'],'DIFFERENCES')
    def test_old_spool_replay_risk(self):
        self.c.execute("INSERT INTO spool_mqtt_dev(evento_id,topic,payload,ricevuta_ticks,ripetuta,sensori_json,bytes) VALUES('e','test',x'00',1,0,'[]',128)");self.c.commit();export(self.cp,self.back);self.c.execute('DELETE FROM spool_mqtt_dev');self.c.commit();self.assertEqual(audit(self.cp,self.back)['tables']['spool_mqtt_dev']['backup_only'],1)
    def test_conflicting_receipt(self):
        self.c.execute("INSERT INTO ricevute_mqtt_dev VALUES('g','t','id','sha','evt',1)");self.c.commit();export(self.cp,self.back);self.c.execute("UPDATE ricevute_mqtt_dev SET sha_payload='other'");self.c.commit();self.assertEqual(audit(self.cp,self.back)['tables']['ricevute_mqtt_dev']['changed'],1)
    def test_wrong_archive(self):export(self.cp,self.back);self.c.execute("UPDATE archivio_meta SET valore='archive-B' WHERE chiave='archivio_id'");self.c.commit();self.assertFalse(audit(self.cp,self.back)['same_archive'])
    def test_other_metadata_changes(self):export(self.cp,self.back);self.c.execute("INSERT INTO archivio_meta VALUES('other','value')");self.c.commit();self.assertEqual(audit(self.cp,self.back)['decision'],'DIFFERENCES')
    def test_corrupt_backup(self):export(self.cp,self.back);p=self.back/'archive.sqlite';p.write_bytes(p.read_bytes()+b'bad');self.assertRaises(ValueError,audit,self.cp,self.back)
if __name__=='__main__':unittest.main(verbosity=2)
