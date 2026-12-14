#!/usr/bin/env python3
"""Synthetic stress harness verification, including real process kills."""
import pathlib
import sqlite3
import sys
import tempfile
import unittest
from contextlib import closing
sys.dont_write_bytecode = True
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent))
import stress_stabilita_dev as s

class Tests(unittest.TestCase):
    def setUp(self):
        t=tempfile.TemporaryDirectory();self.addCleanup(t.cleanup)
        self.path=pathlib.Path(t.name)/'geo.sqlite'
        self.c=s.baseline.create(self.path);self.addCleanup(self.c.close)
    def fill(self,n=20,fanout=9):
        self.c.execute('BEGIN IMMEDIATE')
        for i in range(1,n+1):s.insert(self.c,i,i-1,n,fanout)
        self.c.commit()
    def test_empty(self):self.assertEqual(s.verify(self.c,0,20,9)['receipts'],0)
    def test_classes(self):
        self.fill();r=s.verify(self.c,20,20,9)
        self.assertEqual(r['classes'],dict.fromkeys(s.OUTCOMES,19));self.assertEqual(r['unmatched'],1)
    def test_fanout(self):
        self.fill(20,50);self.assertEqual(s.verify(self.c,20,20,50)['dispositions'],950)
    def test_missing_sample(self):
        self.fill();self.c.execute('DELETE FROM sample WHERE id=1')
        with self.assertRaisesRegex(RuntimeError,'sample mismatch'):s.verify(self.c,20,20,9)
    def test_wrong_sample(self):
        self.fill();self.c.execute('UPDATE sample SET val=7 WHERE id=1')
        with self.assertRaisesRegex(RuntimeError,'sample mismatch'):s.verify(self.c,20,20,9)
    def test_extra_sample(self):
        self.fill();self.c.execute('INSERT INTO sample VALUES(999,1)')
        with self.assertRaisesRegex(RuntimeError,'extra rows'):s.verify(self.c,20,20,9)
    def test_wrong_checkpoint_expectation(self):
        self.fill()
        with self.assertRaisesRegex(RuntimeError,'checkpoint mismatch'):s.verify(self.c,20,21,9)
    def test_wrong_disposition(self):
        self.fill();self.c.execute('DROP TRIGGER fm_collector_disposition_no_update_dev');self.c.execute("UPDATE fm_collector_dispositions_dev SET outcome='CONFLICT' WHERE row_id=1 AND binding_id=1")
        with self.assertRaisesRegex(RuntimeError,'disposition mismatch'):s.verify(self.c,20,20,9)
    def test_missing_receipt(self):
        self.fill();self.c.execute('DROP TRIGGER fm_collector_disposition_no_delete_dev');self.c.execute('DROP TRIGGER fm_collector_receipt_no_delete_dev');self.c.execute('DELETE FROM fm_collector_dispositions_dev WHERE row_id=1');self.c.execute('DELETE FROM fm_collector_receipts_dev WHERE row_id=1')
        with self.assertRaisesRegex(RuntimeError,'receipt mismatch'):s.verify(self.c,20,20,9)
    def test_wal_guard(self):
        r=s.worker(self.path,1,10,10,9,1,'none','unused',1)
        self.assertEqual(r['status'],'WAL_LIMIT_OBSERVED');self.assertEqual(s.cursor(self.c),0)
    def test_bounds(self):
        for args in [(127,9,32,64),(128,51,32,64),(128,9,33,64),(128,9,32,3),(32768,50,32,64),(True,9,32,64)]:
            with self.subTest(args=args),self.assertRaises(ValueError):s.run(*args)
    def test_process_chain(self):
        r=s.run(128,9,16);self.assertEqual(r['status'],'SYNTHETIC_SQL_STRESS_PASS');self.assertEqual(r['final']['receipts'],128);self.assertEqual(r['final']['dispositions'],1053);self.assertNotEqual(r['killed_before_commit_exit'],0);self.assertNotEqual(r['killed_after_commit_exit'],0)
if __name__=='__main__':unittest.main(verbosity=2)
