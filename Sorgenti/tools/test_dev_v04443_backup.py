#!/usr/bin/env python3
import sys
sys.dont_write_bytecode = True
from pathlib import Path
import importlib.util,re,sqlite3,tempfile,unittest
from unittest.mock import patch
ROOT=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('backup',ROOT/'tools/esporta_spool_dev.py');mod=importlib.util.module_from_spec(spec);spec.loader.exec_module(mod)
sp=(ROOT/'src/SwissFm.Collector/Archivio/Spool.cs').read_text();arch=(ROOT/'src/SwissFm.Collector/Archivio/Archivio.cs').read_text()
class BackupTests(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory();self.addCleanup(self.tmp.cleanup);self.root=Path(self.tmp.name);self.src=self.root/'live.db';self.dest=self.root/'backup';self.c=sqlite3.connect(self.src);self.addCleanup(self.c.close);self.c.execute('PRAGMA journal_mode=WAL')
        for name in ('SchemaSpool','SchemaConflitti','SchemaRicevute','SchemaConflittiIdentita','SchemaIdentitaNonValide'):
            self.c.execute(re.search(name+r'="""(.*?)"""',sp,re.S).group(1))
        self.c.execute(re.search(r'"""\s*(CREATE TABLE IF NOT EXISTS letture\(.*?)"""',arch,re.S).group(1))
        self.c.execute('CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY,valore TEXT)');self.c.execute("INSERT INTO archivio_meta VALUES('spool_durevole_sperimentale_v1','1')")
        self.c.execute("INSERT INTO spool_mqtt_dev(evento_id,topic,payload,ricevuta_ticks,ripetuta,sensori_json,bytes) VALUES('e','test',x'00ff',1,0,'[]',128)")
        self.c.execute("INSERT INTO ricevute_mqtt_dev VALUES('gw','test','id','sha','e',1)")
        self.c.execute("INSERT INTO identita_non_valide_mqtt_dev VALUES('test','sha',x'ff00',1)");self.c.commit()
    def test_wal_snapshot(self):
        m=mod.export(self.src,self.dest);self.assertEqual(m,mod.verify(self.dest));self.assertEqual(m['logical']['tables']['spool_mqtt_dev']['rows'],1);self.assertEqual(m['logical']['tables']['ricevute_mqtt_dev']['rows'],1);self.assertEqual(m['logical']['tables']['identita_non_valide_mqtt_dev']['rows'],1)
    def test_no_overwrite(self):
        self.dest.mkdir();(self.dest/'keep').write_text('keep');self.assertRaises(FileExistsError,mod.export,self.src,self.dest);self.assertEqual((self.dest/'keep').read_text(),'keep')
    def test_mutation(self):
        mod.export(self.src,self.dest);p=self.dest/'archive.sqlite';with_file=p.open('ab');with_file.write(b'bad');with_file.close();self.assertRaises(ValueError,mod.verify,self.dest)
    def test_old_archive_rejected(self):
        self.c.execute('DELETE FROM archivio_meta');self.c.commit();self.assertRaises(ValueError,mod.export,self.src,self.dest);self.assertFalse(self.dest.exists())
    def test_after_backup_live_changes(self):
        m=mod.export(self.src,self.dest);self.c.execute('DELETE FROM spool_mqtt_dev');self.c.commit();self.assertEqual(mod.verify(self.dest),m)
    def test_writer_during_pinned_snapshot(self):
        original=mod.logical;calls=0
        def hook(c):
            nonlocal calls
            result=original(c);calls+=1
            if calls==1:
                self.c.execute("INSERT INTO spool_mqtt_dev(evento_id,topic,payload,ricevuta_ticks,ripetuta,sensori_json,bytes) VALUES('later','test',x'aa',2,0,'[]',128)");self.c.commit()
            return result
        with patch.object(mod,'logical',side_effect=hook): m=mod.export(self.src,self.dest)
        self.assertEqual(m['logical']['tables']['spool_mqtt_dev']['rows'],1)
        self.assertEqual(self.c.execute('SELECT count(*) FROM spool_mqtt_dev').fetchone()[0],2)
    def test_manifest_logical_tampering(self):
        import json
        mod.export(self.src,self.dest);p=self.dest/'manifest.json';m=json.loads(p.read_text());m['logical']['tables']['spool_mqtt_dev']['rows']=999;p.write_text(json.dumps(m));self.assertRaises(ValueError,mod.verify,self.dest)
    def test_sidecar_rejected(self):
        mod.export(self.src,self.dest);(self.dest/'archive.sqlite-wal').touch();self.assertRaises(ValueError,mod.verify,self.dest)
    def test_quarantine_rollback(self):
        self.c.execute("INSERT INTO identita_non_valide_mqtt_dev VALUES('test','new',x'00',1)");self.c.rollback();self.assertEqual(self.c.execute('SELECT count(*) FROM identita_non_valide_mqtt_dev').fetchone()[0],1)
    def test_quarantine_uniqueness(self):
        with self.assertRaises(sqlite3.IntegrityError): self.c.execute("INSERT INTO identita_non_valide_mqtt_dev VALUES('test','sha',x'ff00',1)")
if __name__=='__main__': unittest.main(verbosity=2)
