#!/usr/bin/env python3
import datetime as dt
import json
import pathlib
import sqlite3
import sys
import tempfile
import unittest
from contextlib import closing
from decimal import Decimal as D
sys.dont_write_bytecode = True
ROOT=pathlib.Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'))
import baseline_cea_dev as b
import meteo_ch_dev as m
from bilancio_contatore_dev import balance_in_snapshot
START='2025-01-01T00:00:00Z'; END='2025-01-01T04:00:00Z'
FIX=ROOT/'fixtures'/'cea_dev'; RAW=(FIX/'model_synthetic.csv').read_bytes()
class Tests(unittest.TestCase):
    def setUp(self):
        t=tempfile.TemporaryDirectory();self.addCleanup(t.cleanup);self.w=pathlib.Path(t.name)/'w.sqlite';self.c=self.w.with_name('c.sqlite');m.init_db(self.w)
        self.sid=m.import_snapshot(self.w,(ROOT/'fixtures/meteo_ch_dev/hourly_synthetic.csv').read_bytes(),'zzz','SYNTHETIC','fixture')['snapshot']
        with closing(sqlite3.connect(self.c)) as c,c:
            c.executescript('CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY,valore);CREATE TABLE letture(codice,osservata_utc,valore_milli,qualita,indirizzo,valore_chiave,UNIQUE(codice,osservata_utc));')
            c.execute("INSERT INTO archivio_meta VALUES('archivio_id','demo')")
            c.executemany('INSERT INTO letture VALUES(?,?,?,?,?,?)',[('heat',f'2025-01-01T0{i}:00:00Z',i*7000,'VALID','heat','') for i in range(5)])
        self.cfg={'archive_id':'demo','codice':'heat','topic':'heat','value_key':'','unita':'kWh','max_gap_seconds':3600,'modulo_milli':None,'max_rate_milli_hour':None,'events':[]}
        self.settings=json.loads((FIX/'settings_synthetic.json').read_text())
    def compare(self,raw=RAW,start=START,end=END):return b.compare(self.w,self.sid,self.c,self.cfg,raw,self.settings,start,end)
    def sql(self,q,args=()):
        with closing(sqlite3.connect(self.c)) as c,c:c.execute(q,args)
    def test_complete(self):
        r=self.compare();self.assertTrue(r['complete']);self.assertEqual(r['full_period_observed_kwh'],'28.000000');self.assertEqual(r['full_period_model_kwh'],'26.000000');self.assertEqual(r['paired_hours'],4)
    def test_metrics(self):
        r=self.compare()['energy_metrics_on_pairs_kwh'];self.assertEqual(r['bias_observed_minus_model'],'0.500000');self.assertEqual(r['mae'],'1.000000');self.assertEqual(r['rmse'],'1.224745');self.assertEqual(r['nmbe_percent'],'7.142857');self.assertEqual(r['cvrmse_percent'],'17.496355')
    def test_alignment(self):
        r=self.compare();self.assertEqual(r['rows'][0]['observed_temp_c'],'8');self.assertEqual(r['rows'][0]['model_temp_c'],'7');self.assertEqual(r['temperature_metrics_on_pairs_c']['mae'],'1.000000')
    def test_missing_meter(self):
        self.sql("DELETE FROM letture WHERE osservata_utc='2025-01-01T02:00:00Z'");r=self.compare();self.assertEqual(r['paired_hours'],2);self.assertIsNone(r['full_period_observed_kwh']);self.assertIn('METER_INCOMPLETE',r['rows'][1]['excluded'])
    def test_bad_quality(self):
        self.sql("UPDATE letture SET qualita='SUSPECT' WHERE osservata_utc='2025-01-01T02:00:00Z'");self.assertEqual(self.compare()['paired_hours'],2)
    def test_no_interpolation(self):
        self.cfg['max_gap_seconds']=7200;self.sql("DELETE FROM letture WHERE osservata_utc='2025-01-01T02:00:00Z'");r=self.compare();self.assertTrue(r['meter']['complete']);self.assertFalse(r['complete'])
    def test_missing_weather(self):
        raw=(ROOT/'fixtures/meteo_ch_dev/hourly_synthetic.csv').read_bytes();lines=raw.splitlines();self.sid=m.import_snapshot(self.w,b'\n'.join(lines[:2]+lines[3:])+b'\n','zzz','SYNTHETIC','missing')['snapshot'];r=self.compare();self.assertEqual(r['paired_hours'],3);self.assertIn('WEATHER_MISSING',r['rows'][1]['excluded'])
    def test_missing_model(self):
        r=self.compare(b'\n'.join(RAW.splitlines()[:-1])+b'\n');self.assertEqual(r['paired_hours'],3);self.assertIn('MODEL_MISSING',r['rows'][-1]['excluded']);self.assertIsNone(r['full_period_model_kwh'])
    def test_zero_energy(self):
        self.sql('UPDATE letture SET valore_milli=0');r=self.compare()['energy_metrics_on_pairs_kwh'];self.assertIsNone(r['nmbe_percent']);self.assertIsNone(r['cvrmse_percent']);self.assertGreater(D(r['rmse']),0)
    def test_reset(self):
        self.cfg['events']=[{'utc':'2025-01-01T02:00:00Z','kind':'RESET','evidence':'fixture'}];self.sql("UPDATE letture SET valore_milli=valore_milli-14000 WHERE osservata_utc>='2025-01-01T02:00:00Z'");r=self.compare();self.assertEqual(r['paired_hours'],3);self.assertEqual(r['meter']['counts']['reset'],1)
    def test_unknown_event(self):
        self.cfg['events']=[{'utc':'2025-01-01T02:30:00Z','kind':'RESET','evidence':'fixture'}];self.assertRaises(ValueError,self.compare)
    def test_wrong_mapping(self):
        self.cfg['archive_id']='wrong';self.assertRaises(ValueError,self.compare)
    def test_unit(self):
        self.cfg['unita']='m3';self.assertRaises(ValueError,self.compare)
    def test_metadata_required(self):
        del self.settings['mapping_evidence'];self.assertRaises(ValueError,self.compare)
    def test_fixed_offset(self):
        self.settings['time_mode']='EXACT_CH_STANDARD';r=self.compare();self.assertEqual(r['rows'][0]['model_kwh'],'6');self.assertEqual(r['paired_hours'],3)
    def test_exact_year(self):self.assertEqual(self.compare(RAW.replace(b'2025-',b'2005-'))['paired_hours'],0)
    def test_typical_year(self):
        self.settings['time_mode']='TYPICAL_CH_STANDARD';r=self.compare((ROOT/'fixtures/cea_demand_esempio.csv').read_bytes());self.assertEqual(r['paired_hours'],4);self.assertEqual(r['model']['year'],2005)
    def test_typical_partial(self):
        self.settings['time_mode']='TYPICAL_CH_STANDARD';self.assertRaises(ValueError,self.compare)
    def test_no_leap_alias(self):
        self.assertNotEqual(b.key(dt.datetime(2024,2,29), 'TYPICAL_CH_STANDARD'),b.key(dt.datetime(2024,2,28),'TYPICAL_CH_STANDARD'))
    def test_duplicate(self):self.assertRaises(ValueError,self.compare,RAW+RAW.splitlines()[1]+b'\n')
    def test_negative(self):self.assertRaises(ValueError,self.compare,RAW.replace(b',5,7',b',-5,7'))
    def test_nonfinite(self):self.assertRaises(ValueError,self.compare,RAW.replace(b',5,7',b',NaN,7'))
    def test_mixed_year(self):self.assertRaises(ValueError,self.compare,RAW.replace(b'2025-01-01 03',b'2024-01-01 03'))
    def test_wrong_time_mode(self):
        self.settings['time_mode']='Europe/Zurich';self.assertRaises(ValueError,self.compare)
    def test_nonhour(self):self.assertRaises(ValueError,self.compare,RAW,'2025-01-01T00:01:00Z',END)
    def test_reproducible(self):
        w=self.w.read_bytes();c=self.c.read_bytes();r=self.compare();self.assertEqual(r,self.compare());self.assertEqual(w,self.w.read_bytes());self.assertEqual(c,self.c.read_bytes());h=r.pop('report_sha256');self.assertEqual(h,b.sha(b.canonical(r)));self.assertNotEqual(h,self.compare(RAW.replace(b',5,7',b',4,7'))['report_sha256'])
    def test_snapshot_required(self):
        with closing(sqlite3.connect(self.c)) as c:self.assertRaises(ValueError,balance_in_snapshot,c,self.cfg,START,END)
    def test_snapshot_consistency(self):
        self.sql('PRAGMA journal_mode=WAL')
        with closing(sqlite3.connect(self.c)) as c:
            c.execute('PRAGMA query_only=ON');c.execute('BEGIN');r=balance_in_snapshot(c,self.cfg,START,END);self.sql("UPDATE letture SET valore_milli=35000 WHERE osservata_utc=?",(END,));self.assertEqual(r,balance_in_snapshot(c,self.cfg,START,END))
        self.assertNotEqual(r['total_milli'],self.compare()['meter']['total_milli'])
    def test_dst_days(self):
        from zoneinfo import ZoneInfo
        zone=ZoneInfo('Europe/Zurich')
        for day,hours in [(dt.date(2025,3,30),23),(dt.date(2025,10,26),25)]:
            a=dt.datetime.combine(day,dt.time(),zone).astimezone(dt.timezone.utc);e=a+hours*b.HOUR
            self.sql('DELETE FROM letture')
            for i in range(hours+1): self.sql('INSERT INTO letture VALUES(?,?,?,?,?,?)',('heat',b.stamp(a+i*b.HOUR),i*1000,'VALID','heat',''))
            w=['station_abbr;reference_timestamp;tre200h0']+[f'ZZZ;{(a+i*b.HOUR).strftime("%d.%m.%Y %H:%M")};10' for i in range(1,hours+1)]
            self.sid=m.import_snapshot(self.w,('\n'.join(w)+'\n').encode(),'zzz','SYNTHETIC','DST')['snapshot']
            model=['DATE,QH_sys_kWh,T_ext_C']+[f'{(a+i*b.HOUR).strftime("%Y-%m-%d %H:%M:%S")},1,10' for i in range(hours)]
            r=self.compare(('\n'.join(model)+'\n').encode(),b.stamp(a),b.stamp(e));self.assertEqual(r['paired_hours'],hours);self.assertTrue(r['complete'])
    def test_leap_day_excluded(self):
        self.settings['time_mode']='TYPICAL_CH_STANDARD';a=dt.datetime(2024,2,29,0,tzinfo=dt.timezone.utc);e=a+b.HOUR
        self.sql('DELETE FROM letture')
        for i in range(2): self.sql('INSERT INTO letture VALUES(?,?,?,?,?,?)',('heat',b.stamp(a+i*b.HOUR),i*1000,'VALID','heat',''))
        self.sid=m.import_snapshot(self.w,b'station_abbr;reference_timestamp;tre200h0\nZZZ;29.02.2024 01:00;10\n','zzz','SYNTHETIC','leap')['snapshot']
        r=self.compare((ROOT/'fixtures/cea_demand_esempio.csv').read_bytes(),b.stamp(a),b.stamp(e));self.assertEqual(r['paired_hours'],0);self.assertEqual(r['rows'][0]['excluded'],['MODEL_MISSING'])
    def test_zero_model_is_valid(self):
        r=self.compare(RAW.replace(b',5,7',b',0,7'));self.assertTrue(r['complete']);self.assertEqual(r['rows'][0]['model_kwh'],'0')
if __name__=='__main__':unittest.main(verbosity=2)
