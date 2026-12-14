#!/usr/bin/env python3
"""Batch integrity, lock contention, disk pressure and process exit on actual SQL."""
import pathlib, sqlite3, subprocess, sys, tempfile, unittest
sys.dont_write_bytecode = True
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent))
import benchmark_batch_dev as b
import pressione_archivio_dev as pressure
from unittest.mock import patch
from collections import namedtuple
class Tests(unittest.TestCase):
    def setUp(self):
        t=tempfile.TemporaryDirectory();self.addCleanup(t.cleanup);self.path=pathlib.Path(t.name)/'geo.sqlite';self.c=b.create(self.path);self.addCleanup(self.c.close)
    def state(self):return tuple(self.c.execute('SELECT count(*) FROM '+x).fetchone()[0] for x in b.TABLES[:3])+(self.c.execute('SELECT last_id FROM fm_collector_checkpoint_dev').fetchone()[0],)
    def test_single(self):b.batch(self.c,[1],0,4);self.assertEqual(self.state(),(1,1,1,1))
    def test_batch(self):b.batch(self.c,[1,2,4],0,4);self.assertEqual(self.state(),(3,3,3,4))
    def test_fanout(self):b.batch(self.c,[1,2],0,2,bindings=50);self.assertEqual(self.state(),(2,2,100,2))
    def test_fail_middle(self):
        with self.assertRaises(sqlite3.IntegrityError):b.batch(self.c,[1,2,3],0,3,fail=2)
        self.assertEqual(self.state(),(0,0,0,0))
    def test_fail_last_keeps_prior_batch(self):
        b.batch(self.c,[1,2],0,4)
        with self.assertRaises(sqlite3.IntegrityError):b.batch(self.c,[3,4],2,4,fail=4)
        self.assertEqual(self.state(),(2,2,2,2))
    def test_retry_after_rollback(self):
        with self.assertRaises(sqlite3.IntegrityError):b.batch(self.c,[1,2],0,2,fail=2)
        b.batch(self.c,[1,2],0,2);self.assertEqual(self.state(),(2,2,2,2))
    def test_stale_worker(self):
        b.batch(self.c,[1,2],0,4)
        with self.assertRaises(sqlite3.IntegrityError):b.batch(self.c,[3,4],0,4)
        self.assertEqual(self.state(),(2,2,2,2))
    def test_bounds(self):
        for rows in ([],list(range(1,34)),[2,1],[1,1]):
            with self.assertRaises(ValueError):b.batch(self.c,rows,0,40)
        self.assertEqual(self.state(),(0,0,0,0))
    def test_high_water(self):
        with self.assertRaises(sqlite3.IntegrityError):b.batch(self.c,[1,3],0,2)
        self.assertEqual(self.state(),(0,0,0,0))
    def test_writer_lock(self):
        other=sqlite3.connect(self.path,timeout=.05);self.addCleanup(other.close);self.c.execute('BEGIN IMMEDIATE')
        with self.assertRaises(sqlite3.OperationalError):b.batch(other,[1,2],0,2)
        self.c.rollback();self.assertEqual(self.state(),(0,0,0,0))
    def test_reader_snapshot(self):
        other=sqlite3.connect(self.path);self.addCleanup(other.close);other.execute('BEGIN');self.assertEqual(other.execute('SELECT count(*) FROM sample').fetchone()[0],0)
        b.batch(self.c,[1,2],0,2);self.assertEqual(other.execute('SELECT count(*) FROM sample').fetchone()[0],0)
        other.rollback();self.assertEqual(other.execute('SELECT count(*) FROM sample').fetchone()[0],2)
    def test_pinned_wal(self):
        other=sqlite3.connect(self.path);self.addCleanup(other.close);other.execute('BEGIN');other.execute('SELECT count(*) FROM sample').fetchone()
        b.batch(self.c,[1,2],0,2);busy,log,done=self.c.execute('PRAGMA wal_checkpoint(PASSIVE)').fetchone();self.assertGreater(log,done)
        other.rollback();self.assertEqual(self.c.execute('PRAGMA wal_checkpoint(TRUNCATE)').fetchone(),(0,0,0))
    def test_sqlite_full(self):
        # SQLite native page limit, not a real full filesystem. Force page growth in the batch.
        self.c.execute('CREATE TABLE pressure(data BLOB)');self.c.commit();n=self.c.execute('PRAGMA page_count').fetchone()[0];self.c.execute(f'PRAGMA max_page_count={n}')
        self.c.execute('BEGIN IMMEDIATE');b.insert(self.c,1,0,2)
        with self.assertRaises(sqlite3.OperationalError) as e:self.c.execute('INSERT INTO pressure VALUES(zeroblob(1048576))')
        self.assertEqual(e.exception.sqlite_errorcode,sqlite3.SQLITE_FULL);self.c.rollback();self.assertEqual(self.state(),(0,0,0,0))
    def crash(self,commit):
        script='import sys,os,sqlite3;sys.path.insert(0,sys.argv[1]);import benchmark_batch_dev as b;c=sqlite3.connect(sys.argv[2]);c.execute("BEGIN IMMEDIATE");b.insert(c,1,0,2);b.insert(c,2,1,2);'+('c.commit();' if commit else '')+'os._exit(77)'
        self.assertEqual(subprocess.run([sys.executable,'-B','-I','-c',script,str(b.__file__ and pathlib.Path(b.__file__).parent),str(self.path)],timeout=10).returncode,77)
    def test_crash_before_commit(self):self.crash(False);self.assertEqual(self.state(),(0,0,0,0))
    def test_crash_after_commit(self):self.crash(True);self.assertEqual(self.state(),(2,2,2,2))
    def test_logical_equivalence(self):
        r=b.run(65,2);self.assertEqual([x['commits'] for x in r['results']],[65,9,3]);self.assertEqual(len({x['logical_sha256'] for x in r['results']}),1)
    def test_no_change_ddl(self):
        # Static guard: batch path uses same receipt and checkpoint statements and no status update inside transaction body.
        root=pathlib.Path(__file__).resolve().parents[1];s=(root/'src/SwissFm.Application/LiveTelemetryService.cs').read_text();t=s.split('public CollectorBatchResult IngestCheckpointedBatch',1)[1];self.assertIn('outcomes.Add(IngestTransaction(c,tx',t);self.assertLess(t.index('return new CollectorBatchResult'),t.index('status.Count'));self.assertIn('CollectorCheckpointStore.Advance(c,tx,checkpoint,outcome,dispositions)',s)
    def test_pressure_inventory(self):
        before=b.digest(self.c);r=pressure.inventory(self.path,1,1024)
        self.assertGreater(r['sizes_bytes']['database'],0);self.assertEqual(b.digest(self.c),before)
    def test_pressure_low_space(self):
        usage=namedtuple('usage','total used free')
        with patch.object(pressure.shutil,'disk_usage',return_value=usage(10485760,10485759,1)):
            self.assertIn('LOW_FREE_SPACE',pressure.inventory(self.path,1,1024)['warnings'])
    def test_pressure_wal(self):
        other=self.path.parent/'dummy.sqlite';other.write_bytes(b'x');other.with_name(other.name+'-wal').write_bytes(b'x'*1048576)
        self.assertIn('LARGE_WAL',pressure.inventory(other,1,1)['warnings'])
    def test_pressure_thresholds(self):
        for n in (0,-1,True,1048577):
            with self.assertRaises(ValueError):pressure.inventory(self.path,n,1)
    def test_pressure_missing(self):
        with self.assertRaises(ValueError):pressure.inventory(self.path.parent/'missing',1,1)
    def test_pressure_symlink(self):
        link=self.path.parent/'link';link.symlink_to(self.path)
        with self.assertRaises(ValueError):pressure.inventory(link,1,1)
    def test_pressure_sidecar_symlink(self):
        other=self.path.parent/'dummy.sqlite';other.write_bytes(b'x');other.with_name(other.name+'-wal').symlink_to(self.path)
        with self.assertRaises(ValueError):pressure.inventory(other,1,1)
if __name__=='__main__':unittest.main(verbosity=2)
