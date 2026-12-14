#!/usr/bin/env python3
import copy
import datetime as dt
import json
import pathlib
import re
import sqlite3
import sys
import tempfile
import unittest
from decimal import Decimal as D
sys.dont_write_bytecode = True
ROOT=pathlib.Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'))
import tariffe_ch_dev as t
DDL=re.search(r'"""\s*(CREATE TABLE IF NOT EXISTS letture\(.*?)"""',(ROOT/'src/SwissFm.Collector/Archivio/Archivio.cs').read_text(),re.S).group(1)
START='2026-12-01T06:00:00Z'; END='2026-12-01T09:00:00Z'

def comp(id='energy',rate='0.20',vat='8.1',cat='ENERGY'):
    return dict(id=id,category=cat,rate_chf=rate,vat_percent=vat)

def configuration(step=60,carrier='ELECTRICITY'):
    cfg=dict(archive_id='A',codice='s',topic='topic',value_key='v',unita=t.UNITS[carrier],max_gap_seconds=step*60,modulo_milli=None,max_rate_milli_hour=None,events=[])
    contract=dict(contract_id='DEMO',supplier='SYNTHETIC',site_id='test-site',boundary='declared delivery point',carrier=carrier,currency='CHF',timezone='Europe/Zurich',interval_minutes=step,mapping_sha256=t.mapping_hash(cfg),versions=[dict(id='v1',valid_from_utc='2026-01-01T00:00:00Z',valid_until_utc='2027-01-01T00:00:00Z',evidence='synthetic fixture',bands=[dict(id='all',weekdays=list(range(7)),start_minute=0,end_minute=1440,components=[comp()])],monthly_charges=[])])
    return cfg,contract

class Tests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory();self.addCleanup(tmp.cleanup);self.path=pathlib.Path(tmp.name)/'collector.sqlite';self.c=sqlite3.connect(self.path);self.addCleanup(self.c.close)
        self.c.execute(DDL);self.c.execute('CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY,valore TEXT NOT NULL)');self.c.execute("INSERT INTO archivio_meta VALUES('archivio_id','A')");self.c.commit();self.cfg,self.contract=configuration()
    @property
    def version(self):return self.contract['versions'][0]
    def seal(self):self.contract['mapping_sha256']=t.mapping_hash(self.cfg)
    def series(self,a=START,b=END,step=60,increment=1000):
        self.c.execute('DELETE FROM letture');x=t.utc(a);end=t.utc(b);rows=[];n=0
        while x<=end:
            s=t.stamp(x);rows.append(('s','topic','v',s,n*increment,'VALID',s));x+=dt.timedelta(minutes=step);n+=1
        self.c.executemany('INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES(?,?,?,?,?,?,?)',rows);self.c.commit()
    def calc(self,a=START,b=END):return t.estimate(self.path,self.cfg,self.contract,a,b)
    def change(self,sql,args=()):self.c.execute(sql,args);self.c.commit()
    def split(self):
        self.version['bands']=[dict(id='low',weekdays=list(range(7)),start_minute=0,end_minute=480,components=[comp(rate='0.10')]),dict(id='high',weekdays=list(range(7)),start_minute=480,end_minute=1440,components=[comp(rate='0.30')])]
    def test_basic(self):
        self.series();r=self.calc();self.assertEqual((r['total_quantity_milli'],r['net_chf'],r['vat_chf'],r['gross_chf']),(3000,'0.60','0.05','0.65'));self.assertTrue(r['not_invoice'])
    def test_tou_local(self):
        self.series();self.split();r=self.calc();self.assertEqual([x['band'] for x in r['rows']],['low','high','high']);self.assertEqual(r['net_chf'],'0.70')
    def test_components_and_vat(self):
        self.cfg,self.contract=configuration(carrier='WATER');self.version['bands'][0]['components']=[comp('water','2.50','2.6','WATER'),comp('sewer','3.50','8.1','WASTEWATER')];self.series();r=self.calc();self.assertEqual(r['net_chf'],'18.00');self.assertEqual(r['vat_chf'],'1.05');self.assertEqual(r['gross_chf'],'19.05')
    def test_rate_change(self):
        self.series();v=copy.deepcopy(self.version);self.version['valid_until_utc']='2026-12-01T08:00:00Z';v['valid_from_utc']=self.version['valid_until_utc'];v['id']='v2';v['bands'][0]['components'][0]['rate_chf']='0.50';self.contract['versions'].append(v);r=self.calc();self.assertEqual(r['net_chf'],'0.90');self.assertEqual([x['version'] for x in r['rows']],['v1','v1','v2'])
    def test_version_overlap(self):
        self.series();v=copy.deepcopy(self.version);v['id']='v2';self.contract['versions'].append(v);self.assertRaises(ValueError,self.calc)
    def test_version_gap(self):
        self.series();self.version['valid_until_utc']='2026-12-01T08:00:00Z';self.assertRaises(ValueError,self.calc)
    def test_duplicate_version(self):
        self.series();self.contract['versions'].append(copy.deepcopy(self.version));self.assertRaises(ValueError,self.calc)
    def test_schedule_gap(self):
        self.series();self.version['bands'][0]['end_minute']=1380;self.assertRaises(ValueError,self.calc)
    def test_schedule_overlap(self):
        self.series();b=copy.deepcopy(self.version['bands'][0]);b['id']='other';self.version['bands'].append(b);self.assertRaises(ValueError,self.calc)
    def test_schedule_alignment(self):
        self.series();self.version['bands'][0]['start_minute']=15;self.assertRaises(ValueError,self.calc)
    def test_missing_component(self):
        self.series();self.split();self.version['bands'][0]['components'].append(comp('grid','0.2',cat='GRID'));self.assertRaises(ValueError,self.calc)
    def test_duplicate_component(self):
        self.series();self.version['bands'][0]['components'].append(comp());self.assertRaises(ValueError,self.calc)
    def test_decimal_precision(self):
        self.series(increment=1);self.version['bands'][0]['components']=[comp(rate='1.666667',vat='0')];r=self.calc();self.assertEqual(r['known_lines'][0]['net_chf_exact'],'0.005000001');self.assertEqual(r['gross_chf'],'0.01')
    def test_round_after_sum(self):
        self.series(increment=10);self.version['bands'][0]['components']=[comp(rate='0.4',vat='0')];self.assertEqual(self.calc()['net_chf'],'0.01')
    def test_float_rejected(self):
        self.series();self.version['bands'][0]['components'][0]['rate_chf']=0.2;self.assertRaises(ValueError,self.calc)
    def test_negative_rate(self):
        self.series();self.version['bands'][0]['components'][0]['rate_chf']='-0.2';self.assertRaises(ValueError,self.calc)
    def test_vat_domain(self):
        self.series();self.version['bands'][0]['components'][0]['vat_percent']='101';self.assertRaises(ValueError,self.calc)
    def test_mapping_hash(self):
        self.series();self.cfg['topic']='wrong';self.assertRaises(ValueError,self.calc)
    def test_wrong_unit(self):
        self.series();self.cfg['unita']='L';self.seal();self.assertRaises(ValueError,self.calc)
    def test_wrong_archive(self):
        self.series();self.cfg['archive_id']='B';self.seal();self.assertRaises(ValueError,self.calc)
    def test_missing_boundary(self):
        self.series();self.change("DELETE FROM letture WHERE osservata_utc='2026-12-01T07:00:00Z'");self.cfg['max_gap_seconds']=7200;self.seal();r=self.calc();self.assertTrue(r['meter_period']['complete']);self.assertEqual(r['complete_intervals'],1);self.assertIsNone(r['gross_chf']);self.assertEqual(r['known_net_chf'],'0.20')
    def test_suspect(self):
        self.series();self.change("UPDATE letture SET qualita='SUSPECT' WHERE osservata_utc='2026-12-01T08:00:00Z'");self.assertIsNone(self.calc()['gross_chf'])
    def test_reset(self):
        self.series();self.cfg['events']=[dict(utc='2026-12-01T07:00:00Z',kind='RESET',evidence='test')];self.seal();r=self.calc();self.assertIsNone(r['gross_chf']);self.assertEqual(r['complete_intervals'],2)
    def test_rollover(self):
        self.series();self.change("UPDATE letture SET valore_milli=9000 WHERE osservata_utc=?",(START,));self.cfg['modulo_milli']=10000;self.cfg['events']=[dict(utc='2026-12-01T07:00:00Z',kind='ROLLOVER',evidence='test')];self.seal();self.assertEqual(self.calc()['total_quantity_milli'],4000)
    def test_event_missing(self):
        self.series();self.cfg['events']=[dict(utc='2026-12-01T06:30:00Z',kind='RESET',evidence='test')];self.seal();self.assertRaises(ValueError,self.calc)
    def test_dst_spring(self):
        a,b='2026-03-28T23:00:00Z','2026-03-29T22:00:00Z';self.series(a,b);r=self.calc(a,b);self.assertEqual(r['expected_intervals'],23);self.assertEqual(r['net_chf'],'4.60')
    def test_dst_fall(self):
        a,b='2026-10-24T22:00:00Z','2026-10-25T23:00:00Z';self.series(a,b);r=self.calc(a,b);self.assertEqual(r['expected_intervals'],25);self.assertEqual([x['fold'] for x in r['rows'] if 'T02:' in x['local_start']],[0,1]);self.assertEqual(r['net_chf'],'5.00')
    def test_monthly_fixed(self):
        a,b='2026-11-30T23:00:00Z','2026-12-31T23:00:00Z';self.series(a,b);self.version['monthly_charges']=[dict(**comp('meter','12','8.1','METERING'),kind='FIXED')];r=self.calc(a,b);self.assertEqual(r['net_chf'],'160.80')
    def test_fixed_partial_rejected(self):
        self.series();self.version['monthly_charges']=[dict(**comp('meter','12','8.1','METERING'),kind='FIXED')];self.assertRaises(ValueError,self.calc)
    def test_demand_15minute(self):
        self.cfg,self.contract=configuration(15);a,b='2026-10-31T23:00:00Z','2026-11-30T23:00:00Z';self.series(a,b,15,1000);self.version['monthly_charges']=[dict(**comp('peak','10','8.1','GRID'),kind='DEMAND_15MIN')];r=self.calc(a,b);self.assertEqual(r['peak_15min_average_kw'],'4');self.assertEqual(r['net_chf'],'616.00')
    def test_demand_hourly_rejected(self):
        self.series();self.version['monthly_charges']=[dict(**comp('peak','10','8.1','GRID'),kind='DEMAND_15MIN')];self.assertRaises(ValueError,self.calc)
    def test_monthly_incomplete(self):
        a,b='2026-11-30T23:00:00Z','2026-12-31T23:00:00Z';self.series(a,b);self.change('DELETE FROM letture WHERE osservata_utc=?',(a,));self.version['monthly_charges']=[dict(**comp('meter','12','8.1','METERING'),kind='FIXED')];r=self.calc(a,b);self.assertIsNone(r['gross_chf']);self.assertFalse(any(x['kind']=='FIXED' for x in r['known_lines']))
    def test_readonly_reproducible(self):
        self.series();before=self.path.read_bytes();r=self.calc();self.assertEqual(r,self.calc());self.assertEqual(before,self.path.read_bytes());self.assertEqual(r['report_sha256'],t.sha(t.canonical({k:v for k,v in r.items() if k!='report_sha256'})))
    def test_empty(self):
        r=self.calc();self.assertEqual(r['complete_intervals'],0);self.assertIsNone(r['gross_chf']);self.assertIsNone(r['total_quantity_milli'])
    def test_zero(self):
        self.series(increment=0);r=self.calc();self.assertEqual(r['gross_chf'],'0.00');self.assertEqual(r['total_quantity_milli'],0)
    def test_duplicate_json(self):
        p=self.path.with_name('x.json');p.write_text('{"a":1,"a":2}');self.assertRaises(ValueError,t.read_json,p)

    def test_mapping_policy_independent(self):
        self.series();before=self.calc();self.cfg['max_gap_seconds']=7200;r=self.calc();self.assertEqual(before['mapping_sha256'],r['mapping_sha256']);self.assertNotEqual(before['counter_config_sha256'],r['counter_config_sha256'])
    def test_dst_priced_twice(self):
        a,b='2026-10-24T22:00:00Z','2026-10-25T23:00:00Z';self.series(a,b)
        self.version['bands']=[dict(id=str(lo),weekdays=list(range(7)),start_minute=lo,end_minute=hi,components=[comp(rate=rate,vat='0')]) for lo,hi,rate in [(0,120,'0.10'),(120,180,'0.50'),(180,1440,'0.10')]]
        r=self.calc(a,b);self.assertEqual(r['net_chf'],'3.30');self.assertEqual(sum(x['band']=='120' for x in r['rows']),2)
    def test_weekend(self):
        a,b='2026-12-04T22:00:00Z','2026-12-05T01:00:00Z';self.series(a,b)
        self.version['bands']=[dict(id='weekday',weekdays=list(range(5)),start_minute=0,end_minute=1440,components=[comp(rate='0.30')]),dict(id='weekend',weekdays=[5,6],start_minute=0,end_minute=1440,components=[comp(rate='0.10')])]
        self.assertEqual(self.calc(a,b)['net_chf'],'0.50')
    def test_monthly_version_change_rejected(self):
        a,b='2026-11-30T23:00:00Z','2026-12-31T23:00:00Z';self.series(a,b);self.version['monthly_charges']=[dict(**comp('meter','12','8.1','METERING'),kind='FIXED')];v=copy.deepcopy(self.version);self.version['valid_until_utc']='2026-12-15T00:00:00Z';v['valid_from_utc']=self.version['valid_until_utc'];v['id']='v2';self.contract['versions'].append(v);self.assertRaises(ValueError,self.calc,a,b)
    def test_snapshot_concurrent_write(self):
        from unittest.mock import patch
        self.series();self.c.execute('PRAGMA journal_mode=WAL');self.c.commit();original=t.balance_in_snapshot;first=True
        def intercepted(*args):
            nonlocal first
            r=original(*args)
            if first:
                first=False;self.change("UPDATE letture SET valore_milli=valore_milli+1000 WHERE osservata_utc=?",(END,))
            return r
        with patch.object(t,'balance_in_snapshot',intercepted):r=self.calc()
        self.assertEqual(r['total_quantity_milli'],3000);self.assertEqual(self.calc()['total_quantity_milli'],4000)

if __name__=='__main__':unittest.main(verbosity=2)
