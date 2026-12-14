#!/usr/bin/env python3
"""Evidence runner regression tests; no real product services or production archives."""
import hashlib
import json
import pathlib
import sys
import tempfile
import unittest
from unittest.mock import patch
sys.dont_write_bytecode = True
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent))
import dev_parallel as r

class Tests(unittest.TestCase):
    def setUp(self):
        t=tempfile.TemporaryDirectory(); self.addCleanup(t.cleanup)
        self.base=pathlib.Path(t.name); self.root=self.base/'root'; (self.root/'tools').mkdir(parents=True)
        self.out=self.base/'out'
    def add(self,name,code):
        (self.root/'tools'/name).write_text(code,encoding='utf-8'); return ('DEV',name)
    def run_jobs(self,*jobs,**kwargs):
        return r.run_all(self.out,jobs,root=self.root,**kwargs)
    def test_success(self):
        job=self.add('ok.py','print("OK")')
        report=self.run_jobs(job,source_hash='a'*64)
        self.assertEqual(report['status'],'PASS');self.assertTrue(report['complete'])
        row=report['results'][0];self.assertEqual(row['exit'],0)
        self.assertEqual(row['sha256'],hashlib.sha256((self.out/row['log']).read_bytes()).hexdigest())
        self.assertEqual(json.loads((self.out/'ok.py.result.json').read_text()),row)
        self.assertEqual(json.loads((self.out/'parallel_results.json').read_text()),report)
    def test_failed_exit(self):
        row=self.run_jobs(self.add('fail.py','print("OK");raise SystemExit(3)'))['results'][0]
        self.assertEqual((row['status'],row['exit']),('FAIL',3))
    def test_timeout(self):
        row=self.run_jobs(self.add('slow.py','import time;time.sleep(20)'),timeout=1)['results'][0]
        self.assertEqual((row['status'],row['exit']),('TIMEOUT',124))
    def test_skip(self):
        row=self.run_jobs(self.add('skip.py','print("OK (skipped=1)")'))['results'][0]
        self.assertEqual(row['status'],'INCOMPLETE')
    def test_italian_skip(self):
        self.assertEqual(r.classify(0,b'TOTALE: 25 prove, 0 fallite, 0 errori, 1 saltate'), 'INCOMPLETE')
        self.assertEqual(r.classify(0,b'TOTALE: 25 prove, 0 fallite, 0 errori, 0 saltate'), 'PASS')
    def test_oserror(self):
        self.out.mkdir()
        with patch.object(r.subprocess,'run',side_effect=OSError('missing interpreter')):
            row=r.run_suite(('DEV','x.py'),self.out,1,self.root)
        self.assertEqual((row['status'],row['exit']),('NOT_RUN',None))
    def test_existing_output(self):
        self.out.mkdir(); (self.out/'old.log').write_text('old')
        with self.assertRaises(ValueError):self.run_jobs(self.add('a.py','pass'))
        self.assertEqual((self.out/'old.log').read_text(),'old')
    def test_paths(self):
        for path in (self.base,self.root,self.root/'out'):
            with self.subTest(path=path),self.assertRaises(ValueError):r.prepare_out(path,self.root)
    def test_duplicate_jobs(self):
        job=self.add('a.py','pass')
        with self.assertRaises(ValueError):self.run_jobs(job,job)
    def test_incomplete_state(self):
        s=(('DEV','a.py'),('DEV','b.py'))
        report=r.report_state(s,{'a.py':{'status':'PASS'}},None,False)
        self.assertFalse(report['complete']);self.assertEqual(report['results'][1]['status'],'NOT_RUN')
        self.assertNotEqual(report['status'],'PASS')
    def test_order(self):
        jobs=[self.add('slow.py','import time;time.sleep(.2)'),self.add('fast.py','pass')]
        report=self.run_jobs(*jobs,workers=2)
        self.assertEqual([x['log'] for x in report['results']],['slow.py.log','fast.py.log'])
    def test_worker_exception_preserves_evidence(self):
        a=self.add('ok.py','pass'); b=self.add('boom.py','pass');real=r.run_suite
        def worker(job,*args):
            if job==b:raise RuntimeError('injected runner crash')
            return real(job,*args)
        with patch.object(r,'run_suite',side_effect=worker):
            with self.assertRaises(RuntimeError):self.run_jobs(a,b,workers=1)
        self.assertEqual(json.loads((self.out/'ok.py.result.json').read_text())['exit'],0)
        self.assertFalse(json.loads((self.out/'parallel_results.json').read_text())['complete'])

if __name__=='__main__':unittest.main(verbosity=2)
