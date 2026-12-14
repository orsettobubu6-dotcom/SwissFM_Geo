#!/usr/bin/env python3
"""End-to-end tests for the report consolidation and cross-language import contract."""
import copy
import datetime as dt
import json
import pathlib
import sqlite3
import subprocess
import sys
import tempfile
import unittest
from contextlib import closing
from decimal import Decimal
from unittest.mock import patch
sys.dont_write_bytecode = True
ROOT=pathlib.Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'))
import consolida_energia_dev as c
import meteo_ch_dev as m
import baseline_cea_dev as b
import test_dev_v044412_tariffs as fixture

class Tests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory();self.addCleanup(tmp.cleanup);self.root=pathlib.Path(tmp.name)
        self.path=self.root/'collector.sqlite';self.conn=sqlite3.connect(self.path);self.addCleanup(self.conn.close)
        self.conn.execute(fixture.DDL);self.conn.execute('CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY,valore TEXT NOT NULL)');self.conn.execute("INSERT INTO archivio_meta VALUES('archivio_id','A')");self.conn.commit()
        self.cfg,self.contract=fixture.configuration();self.plan=json.loads((ROOT/'fixtures/emissioni_dev/factors_synthetic.json').read_text())
        self.start=fixture.START;self.end=fixture.END;self.kw={};self.series()
    def series(self,n=3,temperature=False):
        self.conn.execute('DELETE FROM letture');start=b.utc(self.start);self.end=b.stamp(start+n*b.HOUR);total=0
        rows=[]; weather=['station_abbr;reference_timestamp;tre200h0'];model=['DATE,QH_sys_kWh,T_ext_C']
        for i in range(n+1):
            ts=b.stamp(start+i*b.HOUR);rows.append(('s','topic','v',ts,total,'VALID',ts))
            if i<n:
                t=[8,12,16,20,23,26,30][i%7]; y=3+2*max(0,18-t)+max(0,t-24) if temperature else 100
                total+=1000*y;weather.append(f'ZZZ;{(start+(i+1)*b.HOUR).strftime("%d.%m.%Y %H:%M")};{t}')
                model.append(f'{(start+i*b.HOUR).strftime("%Y-%m-%d %H:%M:%S")},4,{t}')
        self.conn.executemany('INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES(?,?,?,?,?,?,?)',rows);self.conn.commit()
        if temperature:
            w=self.root/'weather.sqlite';m.init_db(w);sid=m.import_snapshot(w,('\n'.join(weather)+'\n').encode(),'zzz','SYNTHETIC','test consolidation')['snapshot']
            settings=json.loads((ROOT/'fixtures/cea_dev/settings_synthetic.json').read_text());settings.update({k:self.contract[k] for k in ('site_id','boundary','carrier')})
            self.kw=dict(weather=w,weather_id=sid,model=('\n'.join(model)+'\n').encode(),model_settings=settings)
    def runbundle(self):return c.run(self.path,self.cfg,self.contract,self.plan,self.start,self.end,**self.kw)
    def payload(self):return json.loads(self.runbundle()['payload'])
    def test_full(self):
        p=self.payload();s=p['summary'];self.assertEqual(p['status'],'COMPLETE_DEV');self.assertEqual((s['energy_kwh'],s['gross_chf'],Decimal(s['kgco2e'])),('300.000','64.86',Decimal(36)));self.assertTrue(p['not_verified']);self.assertIsNone(s['cea_kwh'])
    def test_reproduce(self):self.assertEqual(self.runbundle(),self.runbundle())
    def test_hash(self):
        x=self.runbundle();self.assertEqual(x['sha256'],b.sha(x['payload'].encode()));self.assertEqual(set(json.loads(x['payload'])['engine_hashes']),set(c.MODULES))
    def test_input_readonly(self):
        before=self.path.read_bytes();self.runbundle();self.assertEqual(before,self.path.read_bytes())
    def test_wal(self):
        self.conn.execute('PRAGMA journal_mode=WAL');self.conn.execute('UPDATE letture SET valore_milli=400000 WHERE osservata_utc=?',(self.end,));self.conn.commit();self.assertEqual(self.payload()['summary']['energy_kwh'],'400.000')
    def test_concurrent_after_snapshot(self):
        orig=c.carbon.combined
        def mutate(*a,**kw):
            self.conn.execute('UPDATE letture SET valore_milli=400000 WHERE osservata_utc=?',(self.end,));self.conn.commit();return orig(*a,**kw)
        with patch.object(c.carbon,'combined',side_effect=mutate):self.assertEqual(self.payload()['summary']['energy_kwh'],'300.000')
        self.assertEqual(self.payload()['summary']['energy_kwh'],'400.000')
    def test_incomplete(self):
        self.conn.execute('DELETE FROM letture WHERE osservata_utc=?',(self.end,));self.conn.commit();p=self.payload();self.assertEqual(p['status'],'INCOMPLETE_DEV');self.assertIsNone(p['summary']['energy_kwh']);self.assertIsNone(p['summary']['gross_chf']);self.assertIsNone(p['summary']['kgco2e'])
    def test_cost_missing_boundary(self):
        self.conn.execute('DELETE FROM letture WHERE osservata_utc=?',(b.stamp(b.utc(self.start)+b.HOUR),));self.conn.commit();self.cfg['max_gap_seconds']=7200;self.contract['mapping_sha256']=self.plan['mapping_sha256']=c.carbon.mapping_hash(self.cfg);p=self.payload();self.assertEqual(p['summary']['energy_kwh'],'300.000');self.assertIsNone(p['summary']['gross_chf']);self.assertEqual(Decimal(p['summary']['kgco2e']),36)
    def test_mismatch_site(self):self.plan['site_id']='other';self.assertRaises(ValueError,self.runbundle)
    def test_group_required(self):self.kw={'weather':self.root/'w.sqlite'};self.assertRaises(ValueError,self.runbundle)
    def test_cea(self):
        self.series(3,True);p=self.payload();self.assertEqual(p['summary']['statuses']['cea'],'COMPLETE');self.assertEqual(p['summary']['cea_kwh'],'12.000000');self.assertEqual(p['reports']['cea']['meter'],p['reports']['joint']['cost']['meter_period'])
    def test_cea_site(self):self.series(3,True);self.kw['model_settings']['site_id']='other';self.assertRaises(ValueError,self.runbundle)
    def test_cea_missing(self):
        self.series(3,True);self.kw['model']=b'\n'.join(self.kw['model'].splitlines()[:-1])+b'\n';p=self.payload();self.assertEqual(p['summary']['statuses']['cea'],'INCOMPLETE');self.assertIsNone(p['summary']['cea_kwh']);self.assertIsNotNone(p['summary']['gross_chf'])
    def test_regression(self):
        self.series(240,True);self.kw.update(split=b.stamp(b.utc(self.start)+168*b.HOUR),regression_settings={'mode':'HEATING_COOLING','heating_base_c':'18','cooling_base_c':'24'});p=self.payload();self.assertEqual(p['summary']['statuses']['regression'],'VALIDATED_DEV');self.assertEqual(p['summary']['regression_rmse_kwh'],'0.000000');self.assertEqual(p['reports']['regression']['training_hours'],168);self.assertEqual(p['reports']['regression']['validation_hours'],72)
    def test_regression_needs_cea(self):self.kw.update(split=b.stamp(b.utc(self.start)+b.HOUR),regression_settings={});self.assertRaises(ValueError,self.runbundle)
    def test_regression_event(self):self.series(240,True);self.kw.update(split=b.stamp(b.utc(self.start)+168*b.HOUR),regression_settings={});self.cfg['events']=[{}];self.assertRaisesRegex(ValueError,'nessun evento',self.runbundle)
    def test_cap(self):
        with patch.object(c,'MAX_DB',1):self.assertRaises(ValueError,self.runbundle)
    def test_payload_cap(self):
        with patch.object(c,'MAX_PAYLOAD',1):self.assertRaises(ValueError,self.runbundle)
    def test_long_period(self):self.end=b.stamp(b.utc(self.start)+32*24*b.HOUR);self.assertRaises(ValueError,self.runbundle)
    def test_same_archive(self):self.series(3,True);self.kw['weather']=self.path;self.assertRaises(ValueError,self.runbundle)
    def test_cross_language(self):
        # Python-produced payload must be consumed by the actual UI model, not a Python imitation.
        file=self.root/'bundle.json';file.write_text(json.dumps(self.runbundle()),encoding='utf-8')
        result=subprocess.run(['node','--experimental-strip-types','tools/test_energy_report_v044414.mjs',str(file)],cwd=ROOT,capture_output=True,text=True,timeout=30)
        self.assertEqual(result.returncode,0,result.stdout+result.stderr)
    def test_source_ui_connection(self):
        s=(ROOT/'web/src/energy-ui.ts').read_text();self.assertIn('energyReportContext(pid,bid)',s);self.assertIn('clearEnergyReport();board=null',s);self.assertIn('h=hooks;initEnergyReport()',s)

if __name__=='__main__':unittest.main(verbosity=2)
