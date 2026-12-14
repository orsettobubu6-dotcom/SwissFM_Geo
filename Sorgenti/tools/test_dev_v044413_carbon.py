#!/usr/bin/env python3
import copy
import datetime as dt
import json
import pathlib
import sqlite3
import sys
import tempfile
import unittest
from decimal import Decimal as D
from unittest.mock import patch
sys.dont_write_bytecode = True
ROOT=pathlib.Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'))
import emissioni_ch_dev as e
import test_dev_v044412_tariffs as fixture
A,B=fixture.START,fixture.END

class Tests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory();self.addCleanup(tmp.cleanup);self.path=pathlib.Path(tmp.name)/'collector.sqlite';self.c=sqlite3.connect(self.path);self.addCleanup(self.c.close)
        self.c.execute(fixture.DDL);self.c.execute('CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY,valore TEXT NOT NULL)');self.c.execute("INSERT INTO archivio_meta VALUES('archivio_id','A')");self.c.commit()
        self.cfg,self.contract=fixture.configuration();self.plan=json.loads((ROOT/'fixtures/emissioni_dev/factors_synthetic.json').read_text());self.series()
    @property
    def v(self): return self.plan['versions'][0]
    def series(self,a=A,b=B,step=60,increment=1000):
        self.c.execute('DELETE FROM letture');x=e.utc(a);end=e.utc(b);rows=[];n=0
        while x<=end:
            s=e.stamp(x);rows.append(('s','topic','v',s,n*increment,'VALID',s));x+=dt.timedelta(minutes=step);n+=1
        self.c.executemany('INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES(?,?,?,?,?,?,?)',rows);self.c.commit()
    def change(self,sql,args=()):self.c.execute(sql,args);self.c.commit()
    def calc(self,a=A,b=B):return e.estimate(self.path,self.cfg,self.plan,a,b)
    def joint(self):return e.combined(self.path,self.cfg,self.plan,self.contract,A,B)
    def split(self,at='2026-12-01T08:00:00Z',rate='240'):
        v=copy.deepcopy(self.v);self.v['valid_until_utc']=at;v.update(id='v2',valid_from_utc=at,value=rate);self.plan['versions'].append(v)
    def test_basic(self):
        r=self.calc();self.assertEqual(D(r['total_kgco2e']),D('.36'));self.assertEqual(D(r['total_tco2e']),D('.00036'));self.assertEqual(D(r['weighted_factor_kgco2e_per_kwh']),D('.12'));self.assertTrue(r['not_verified_inventory'])
    def test_kg_conversion(self):
        self.v.update(value='0.12',unit='kgCO2e/kWh');self.assertEqual(D(self.calc()['total_kgco2e']),D('.36'))
    def test_factor_change(self):
        self.split();r=self.calc();self.assertEqual(D(r['total_kgco2e']),D('.48'));self.assertEqual(D(r['weighted_factor_kgco2e_per_kwh']),D('.16'))
    def test_constant_factor_no_internal_boundary_needed(self):
        self.change("DELETE FROM letture WHERE osservata_utc='2026-12-01T07:00:00Z'");self.cfg['max_gap_seconds']=7200;self.assertEqual(D(self.calc()['total_kgco2e']),D('.36'))
    def test_missing_factor_boundary(self):
        self.split();self.change("DELETE FROM letture WHERE osservata_utc='2026-12-01T08:00:00Z'");self.cfg['max_gap_seconds']=7200;r=self.calc();self.assertTrue(r['meter_period']['complete']);self.assertIsNone(r['total_kgco2e'])
    def test_partial_segment(self):
        self.split();self.change('DELETE FROM letture WHERE osservata_utc=?',(A,));r=self.calc();self.assertEqual(D(r['known_kgco2e']),D('.24'));self.assertIsNone(r['total_kgco2e']);self.assertEqual(r['complete_segments'],1)
    def test_zero_quantity(self):
        self.series(increment=0);r=self.calc();self.assertEqual(D(r['total_kgco2e']),0);self.assertIsNone(r['weighted_factor_kgco2e_per_kwh'])
    def test_zero_factor(self):
        self.v['value']='0';self.assertEqual(D(self.calc()['total_kgco2e']),0)
    def test_no_overlap(self):
        self.split();self.plan['versions'][1]['valid_from_utc']=A;self.assertRaises(ValueError,self.calc)
    def test_no_gap(self):
        self.split();self.plan['versions'][1]['valid_from_utc']=B;self.assertRaises(ValueError,self.calc)
    def test_duplicate_version(self):
        self.split();self.plan['versions'][1]['id']='v1';self.assertRaises(ValueError,self.calc)
    def test_negative_factor(self):
        self.v['value']='-1';self.assertRaises(ValueError,self.calc)
    def test_float_factor(self):
        self.v['value']=0.1;self.assertRaises(ValueError,self.calc)
    def test_bad_units(self):
        self.v['unit']='gCO2/kWh';self.assertRaises(ValueError,self.calc)
    def test_bad_method(self):
        self.plan['method']='PRODUCTION_MIX';self.assertRaises(ValueError,self.calc)
    def test_no_synthetic_mixing(self):
        self.split();self.plan['versions'][1]['evidence_kind']='DECLARED_DOCUMENT';self.assertRaises(ValueError,self.calc)
    def test_empty_source(self):
        self.v['source']='';self.assertRaises(ValueError,self.calc)
    def test_mapping(self):
        self.cfg['codice']='different';self.assertRaises(ValueError,self.calc)
    def test_unit(self):
        self.cfg['unita']='m3';self.plan['mapping_sha256']=e.mapping_hash(self.cfg);self.assertRaises(ValueError,self.calc)
    def test_suspect(self):
        self.change('UPDATE letture SET qualita=\'SUSPECT\' WHERE osservata_utc=?',(B,));self.assertIsNone(self.calc()['total_kgco2e'])
    def test_rollover_at_factor_change(self):
        self.split();self.change('UPDATE letture SET valore_milli=9000 WHERE osservata_utc=?',('2026-12-01T07:00:00Z',));self.cfg['modulo_milli']=10000;self.cfg['events']=[dict(utc='2026-12-01T08:00:00Z',kind='ROLLOVER',evidence='synthetic')];r=self.calc();self.assertEqual(r['total_quantity_milli'],13000);self.assertEqual(D(r['total_kgco2e']),D('1.68'))
    def test_reset(self):
        self.split();self.cfg['events']=[dict(utc='2026-12-01T08:00:00Z',kind='RESET',evidence='synthetic')];self.assertIsNone(self.calc()['total_kgco2e'])
    def test_dst(self):
        for a,b,n in [('2026-03-28T23:00:00Z','2026-03-29T22:00:00Z',23),('2026-10-24T22:00:00Z','2026-10-25T23:00:00Z',25)]:
            self.series(a,b);self.assertEqual(self.calc(a,b)['total_quantity_milli'],n*1000)
    def test_readonly_hash(self):
        before=self.path.read_bytes();r=self.calc();self.assertEqual(r,self.calc());self.assertEqual(before,self.path.read_bytes());h=r.pop('report_sha256');self.assertEqual(h,e.sha(e.canonical(r)))
    def test_joint(self):
        r=self.joint();self.assertEqual(r['joint_totals'],dict(quantity_milli=3000,gross_chf='0.65',kgco2e='0.360'))
    def test_joint_boundary(self):
        self.contract['boundary']='other';self.assertRaises(ValueError,self.joint)
    def test_joint_mutation_between_reads(self):
        orig=e.tariff_estimate
        def modified(*a):
            self.change('UPDATE letture SET valore_milli=4000 WHERE osservata_utc=?',(B,));return orig(*a)
        with patch.object(e,'tariff_estimate',modified):self.assertRaises(ValueError,self.joint)
    def test_joint_partial(self):
        self.change('DELETE FROM letture WHERE osservata_utc=?',(B,));self.assertIsNone(self.joint()['joint_totals'])
    def test_supplier(self):
        self.plan['method']='SUPPLIER_OPERATIONAL';self.assertRaises(ValueError,self.calc);self.v['supplier']='SYNTHETIC';self.assertIsNotNone(self.joint()['joint_totals']);self.v['supplier']='other';self.assertRaises(ValueError,self.joint)
    def test_decimals(self):
        self.series(increment=1);self.v['value']='0.123456789';self.v['unit']='gCO2e/kWh';self.assertEqual(D(self.calc()['total_kgco2e']),D('0.000000370370367'))
    def test_outside_limit(self):
        self.v.update(value='101',unit='kgCO2e/kWh');self.assertRaises(ValueError,self.calc)
    def test_bad_validity(self):
        self.v['valid_until_utc']='2026-12-01T08:01:00Z';self.assertRaises(ValueError,self.calc)
    def test_no_implicit_extrapolation(self):
        self.v['valid_from_utc']='2026-12-01T07:00:00Z';self.assertRaises(ValueError,self.calc)

if __name__=='__main__':unittest.main(verbosity=2)
