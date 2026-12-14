#!/usr/bin/env python3
import copy, importlib.util, json, pathlib, subprocess, sys, unittest
sys.dont_write_bytecode = True
from decimal import Decimal
ROOT=pathlib.Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('loc',ROOT/'tools/copertura_energetica_dev.py');loc=importlib.util.module_from_spec(spec);spec.loader.exec_module(loc)
FIX=ROOT/'fixtures/loc_dev/piano_esempio.json'
def plan():return json.loads(FIX.read_text())
class Coverage(unittest.TestCase):
    def test_example(self):
        r=loc.calculate(plan());self.assertEqual((r['quota_fisica'],r['quota_con_virtuali'],r['loc_fisico'],r['loc_con_virtuali']),(Decimal('.5'),Decimal('.8'),Decimal('.25'),Decimal('.55')));self.assertEqual(r['rami_non_coperti'],['d'])
    def test_estimates(self):self.assertEqual(loc.calculate(plan())['energia_stimata'],600)
    def test_empty_monitoring(self):
        p=plan();p['gruppi']=[];r=loc.calculate(p);self.assertEqual(r['loc_con_virtuali'],0);self.assertEqual(len(r['rami_non_coperti']),4)
    def test_boundaries(self):
        for e,c in [('50','0'),('50.001','.25'),('75','.25'),('75.001','.5'),('100','1')]:
            with self.subTest(e=e):
                p=plan();p['riferimento']=100;p['rami']=p['rami'][:2];p['rami'][0]['energia']=Decimal(e);p['rami'][1]['energia']=100-Decimal(e);p['gruppi']=p['gruppi'][:1];self.assertEqual(loc.calculate(p)['loc_fisico'],Decimal(c))
    def test_same_use(self):
        p=plan();p['rami'][1]['uso']='HVAC';self.assertEqual(loc.calculate(p)['loc_fisico'],Decimal('.5'))
    def test_overlap(self):
        p=plan();p['gruppi'][1]['rami']=['a'];self.assertRaises(ValueError,loc.calculate,p)
    def test_duplicate_inside_group(self):
        p=plan();p['gruppi'][0]['rami']=['a','a'];self.assertRaises(ValueError,loc.calculate,p)
    def test_unknown_branch(self):
        p=plan();p['gruppi'][0]['rami']=['unknown'];self.assertRaises(ValueError,loc.calculate,p)
    def test_duplicate_branch(self):
        p=plan();p['rami'][1]['id']='a';self.assertRaises(ValueError,loc.calculate,p)
    def test_duplicate_group(self):
        p=plan();p['gruppi'][1]['id']='M1';self.assertRaises(ValueError,loc.calculate,p)
    def test_unreconciled(self):
        p=plan();p['riferimento']=1100;self.assertRaises(ValueError,loc.calculate,p)
    def test_zero_reference(self):
        p=plan();p['riferimento']=0;self.assertRaises(ValueError,loc.calculate,p)
    def test_negative(self):
        p=plan();p['rami'][0]['energia']=-1;self.assertRaises(ValueError,loc.calculate,p)
    def test_precision(self):
        p=plan();p['rami'][0]['energia']='400.0001';self.assertRaises(ValueError,loc.calculate,p)
    def test_nonfinite(self):
        p=plan();p['rami'][0]['energia']='NaN';self.assertRaises(ValueError,loc.calculate,p)
    def test_units(self):
        p=plan();p['unita']='kW';self.assertRaises(ValueError,loc.calculate,p)
    def test_bad_time(self):
        p=plan();p['da_utc']='2026-12-01T00:00:00+01:00';self.assertRaises(ValueError,loc.calculate,p)
    def test_order_invariant(self):
        p=plan();r=loc.calculate(p);p['gruppi'].reverse();p['rami'].reverse();self.assertEqual(r,loc.calculate(p))
    def test_cli(self):
        r=subprocess.run([sys.executable,'-B','-I',str(ROOT/'tools/copertura_energetica_dev.py'),str(FIX)],capture_output=True,text=True,check=True);self.assertEqual(json.loads(r.stdout)['loc_con_virtuali'],'0.55')
    def test_no_source_mutation(self):
        p=plan();before=copy.deepcopy(p);loc.calculate(p);self.assertEqual(p,before)
if __name__=='__main__':unittest.main(verbosity=2)
