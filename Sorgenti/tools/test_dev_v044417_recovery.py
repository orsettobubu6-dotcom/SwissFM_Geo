#!/usr/bin/env python3
"""Real SQLite backup/restore rehearsal with production schemas and synthetic data."""
import json
import os
import pathlib
import re
import sqlite3
import subprocess
import sys
import tempfile
import unittest
from contextlib import closing
from unittest.mock import patch
sys.dont_write_bytecode = True
ROOT=pathlib.Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'))
import disaster_recovery_dev as dr
import test_dev_v044416_checkpoint as cp
import test_dev_v04443_backup as spool
import test_dev_v04446_conflicts as geo

class Tests(unittest.TestCase):
    def setUp(self):
        # Reuse the production-DDL fixtures without inheriting their test methods.
        self.cf=spool.BackupTests();self.cf.setUp();self.addCleanup(self.cf.doCleanups)
        self.gf=geo.Tests();self.gf.setUp();self.addCleanup(self.gf.doCleanups)
        self.c=self.cf.c;self.g=self.gf.db;self.collector=self.cf.src;self.geo=self.gf.path
        self.root=self.cf.root;self.dest=self.root/'paired';self.rehearsal=self.root/'rehearsal'
        self.c.execute('INSERT INTO archivio_meta VALUES(?,?)',('archivio_id',cp.ARCHIVE))
        # Preserve both an older row and the checkpoint anchor in the actual Collector table.
        for i in (1,7,10):
            self.c.execute('INSERT INTO letture(id,codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?,?)',(i,'s'+str(i),cp.ROW[1],cp.ROW[2],cp.START,1234,'VALID',cp.START,'','SENSORE'))
        self.c.commit();self.g.executescript(cp.DDL);self.g.execute(cp.INIT,{'p0':cp.ENDPOINT,'p1':cp.ARCHIVE,'p2':cp.START});self.g.execute(cp.ADV,cp.args());self.gf.insert();self.g.commit()
    def export(self):return dr.export(self.geo,self.collector,self.dest,services_stopped=True)
    def change(self,c,sql,args=()):c.execute(sql,args);c.commit()
    def manifest(self,fn):
        p=self.dest/'manifest.json';m=json.loads(p.read_text());fn(m);p.write_text(json.dumps(m))
    def test_export_verify(self):
        m=self.export();self.assertEqual(dr.verify(self.dest),m);self.assertFalse(m['restore_allowed']);self.assertEqual(m['checkpoint']['last_id'],7)
    def test_real_tables_preserved(self):
        m=self.export();a=m['databases']['collector']['logical']['tables'];b=m['databases']['geo']['logical']['tables']
        self.assertEqual(a['letture']['rows'],3);self.assertEqual(a['spool_mqtt_dev']['rows'],1);self.assertEqual(a['ricevute_mqtt_dev']['rows'],1);self.assertEqual(a['identita_non_valide_mqtt_dev']['rows'],1);self.assertEqual(b['fm_live_conflicts_dev']['rows'],1);self.assertEqual(b['fm_collector_checkpoint_dev']['rows'],1)
    def test_drill(self):
        m=self.export();r=dr.drill(self.dest,self.rehearsal);self.assertEqual(r['status'],'ISOLATED_COPY_MATCH_DEV');self.assertEqual(dr.verify(self.rehearsal),m);self.assertFalse(r['restore_allowed'])
    def test_attestation_required(self):self.assertRaises(ValueError,dr.export,self.geo,self.collector,self.dest);self.assertFalse(self.dest.exists())
    def test_no_overwrite(self):self.dest.mkdir();p=self.dest/'keep';p.write_text('keep');self.assertRaises(FileExistsError,self.export);self.assertEqual(p.read_text(),'keep')
    def test_drill_no_overwrite(self):self.export();self.assertRaises(FileExistsError,dr.drill,self.dest,self.geo.parent)
    def test_same_file(self):self.assertRaises(ValueError,dr.export,self.geo,self.geo,self.dest,services_stopped=True)
    def test_hardlinked_source(self):
        p=self.root/'alias';os.link(self.geo,p);self.assertRaises(ValueError,dr.export,self.geo,p,self.dest,services_stopped=True)
    def test_swapped_roles(self):self.assertRaises(ValueError,dr.export,self.collector,self.geo,self.dest,services_stopped=True);self.assertFalse(self.dest.exists())
    def test_wrong_archive(self):self.change(self.c,"UPDATE archivio_meta SET valore='other' WHERE chiave='archivio_id'");self.assertRaises(ValueError,self.export);self.assertFalse(self.dest.exists())
    def test_changed_anchor(self):self.change(self.c,'UPDATE letture SET valore_milli=4 WHERE id=7');self.assertRaises(ValueError,self.export)
    def test_highwater_regression(self):self.change(self.c,'DELETE FROM letture WHERE id=10');self.assertRaises(ValueError,self.export)
    def test_source_readonly(self):
        self.c.execute('PRAGMA wal_checkpoint(TRUNCATE)');before=[dr.sha(p) for p in (self.geo,self.collector)];self.export();dr.drill(self.dest,self.rehearsal);self.assertEqual(before,[dr.sha(p) for p in (self.geo,self.collector)])
    def test_concurrent_write_detected(self):
        original=dr.copy_sqlite
        def hook(*a,**kw):
            result=original(*a,**kw)
            if a[3]=='geo':self.change(self.c,'UPDATE letture SET valore_milli=999 WHERE id=1')
            return result
        with patch.object(dr,'copy_sqlite',side_effect=hook):self.assertRaisesRegex(ValueError,'source changed',self.export)
        self.assertFalse(self.dest.exists())
    def test_old_row_tamper_with_new_file_hash(self):
        self.export();p=self.dest/'collector.sqlite'
        with closing(sqlite3.connect(p)) as c:
            c.execute('UPDATE letture SET valore_milli=888 WHERE id=1');c.commit()
        self.manifest(lambda m:m['databases']['collector'].update(sha256=dr.sha(p),bytes=p.stat().st_size));self.assertRaisesRegex(ValueError,'logical',dr.verify,self.dest)
    def test_corruption(self):
        self.export();p=self.dest/'geo.sqlite'
        with p.open('ab') as f:f.write(b'bad')
        self.assertRaises(ValueError,dr.verify,self.dest)
    def test_manifest_missing(self):self.export();(self.dest/'manifest.json').unlink();self.assertRaises(ValueError,dr.verify,self.dest)
    def test_manifest_claim_restore(self):self.export();self.manifest(lambda m:m.update(restore_allowed=True));self.assertRaises(ValueError,dr.verify,self.dest)
    def test_manifest_duplicates(self):self.export();p=self.dest/'manifest.json';p.write_text('{"format":1,"format":2}');self.assertRaises(ValueError,dr.verify,self.dest)
    def test_sidecars(self):self.export();(self.dest/'geo.sqlite-wal').touch();self.assertRaises(ValueError,dr.verify,self.dest)
    def test_symlink_bundle_file(self):self.export();p=self.dest/'geo.sqlite';p.unlink();p.symlink_to(self.geo);self.assertRaises(ValueError,dr.verify,self.dest)
    def test_hardlinked_bundle_file(self):self.export();os.link(self.dest/'geo.sqlite',self.root/'alias');self.assertRaises(ValueError,dr.verify,self.dest)
    def test_unconfigured_checkpoint(self):
        self.change(self.g,'DROP TABLE fm_collector_checkpoint_dev');self.g.executescript(cp.DDL);self.assertRaises(ValueError,self.export)
    def test_foreign_key_failure(self):
        self.g.execute('PRAGMA foreign_keys=OFF');self.g.execute('CREATE TABLE test_orphans(id INTEGER REFERENCES fm_telemetry_points_v031(id))');self.change(self.g,'INSERT INTO test_orphans VALUES(999999)');self.assertRaises(ValueError,self.export)
    def test_generated_column_refused(self):self.change(self.c,'CREATE TABLE generated(a INTEGER,b INTEGER GENERATED ALWAYS AS (a+1) STORED)');self.assertRaises(ValueError,self.export)
    def test_size_limit(self):
        with patch.object(dr,'MAX_DB',1024):self.assertRaises(ValueError,self.export)
    def test_crash_before_manifest(self):
        code='import os,sys;sys.path.insert(0,sys.argv[1]);import disaster_recovery_dev as d;d.write_manifest=lambda *a:os._exit(79);d.export(*sys.argv[2:],services_stopped=True)'
        r=subprocess.run([sys.executable,'-B','-I','-c',code,str(ROOT/'tools'),str(self.geo),str(self.collector),str(self.dest)],timeout=20);self.assertEqual(r.returncode,79);self.assertRaises(ValueError,dr.verify,self.dest);self.assertFalse((self.dest/'manifest.json').exists())
    def test_changed_source_after_export_preserves_package(self):self.export();self.change(self.c,'UPDATE letture SET valore_milli=777 WHERE id=1');self.assertEqual(dr.verify(self.dest)['checkpoint']['last_id'],7)
    def test_independent_manifest_digest(self):
        self.export();digest=dr.sha(self.dest/'manifest.json');self.assertEqual(dr.verify(self.dest,digest)['status'],'BACKUP_OBSERVED_DEV');self.assertEqual(dr.drill(self.dest,self.rehearsal,digest)['status'],'ISOLATED_COPY_MATCH_DEV')
    def test_independent_digest_wrong(self):
        self.export();self.assertRaisesRegex(ValueError,'independent',dr.verify,self.dest,'0'*64);self.assertRaises(ValueError,dr.drill,self.dest,self.rehearsal,'0'*64);self.assertFalse(self.rehearsal.exists())
    def test_partial_copy_failure(self):
        self.export();original=dr.shutil.copyfileobj
        def broken(a,b,**kw):b.write(a.read(100));raise OSError('simulated disk full')
        with patch.object(dr.shutil,'copyfileobj',side_effect=broken):self.assertRaises(OSError,dr.drill,self.dest,self.rehearsal)
        self.assertFalse(self.rehearsal.exists());self.assertEqual(dr.verify(self.dest)['status'],'BACKUP_OBSERVED_DEV')
if __name__=='__main__':unittest.main(verbosity=2)
