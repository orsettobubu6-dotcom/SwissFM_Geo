#!/usr/bin/env python3
import copy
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
import regressione_energia_dev as r

SETTINGS={'mode':'HEATING_COOLING','heating_base_c':'18','cooling_base_c':'24'}

def demo():
    # End-to-end: actual weather importer, SQLite segmented meter, baseline reports, regression.
    a=dt.datetime(2025,1,1,tzinfo=dt.timezone.utc); temps=[8,12,16,20,23,26,30]; n=240
    with tempfile.TemporaryDirectory() as tmp:
        w=pathlib.Path(tmp)/'w.sqlite';cpath=w.with_name('collector.sqlite');m.init_db(w)
        weather=['station_abbr;reference_timestamp;tre200h0']; model=['DATE,QH_sys_kWh,T_ext_C']; meter=[('heat',b.stamp(a),0,'VALID','heat','')]; total=0
        for i in range(n):
            t=temps[i%len(temps)]; start=a+i*b.HOUR;end=start+b.HOUR
            y=3+2*max(0,18-t)+max(0,t-24);total+=y*1000
            weather.append(f'ZZZ;{end.strftime("%d.%m.%Y %H:%M")};{t}')
            model.append(f'{start.strftime("%Y-%m-%d %H:%M:%S")},4,{t}')
            meter.append(('heat',b.stamp(end),total,'VALID','heat',''))
        sid=m.import_snapshot(w,('\n'.join(weather)+'\n').encode(),'zzz','SYNTHETIC','regression fixture')['snapshot']
        with closing(sqlite3.connect(cpath)) as c,c:
            c.executescript('CREATE TABLE archivio_meta(chiave TEXT PRIMARY KEY,valore);CREATE TABLE letture(codice,osservata_utc,valore_milli,qualita,indirizzo,valore_chiave,UNIQUE(codice,osservata_utc));')
            c.execute("INSERT INTO archivio_meta VALUES('archivio_id','regression-demo')");c.executemany('INSERT INTO letture VALUES(?,?,?,?,?,?)',meter)
        cfg={'archive_id':'regression-demo','codice':'heat','topic':'heat','value_key':'','unita':'kWh','max_gap_seconds':3600,'modulo_milli':None,'max_rate_milli_hour':None,'events':[]}
        s=json.loads((ROOT/'fixtures/cea_dev/settings_synthetic.json').read_text());raw=('\n'.join(model)+'\n').encode()
        # Synthetic aggregate demand, not a claim of physically simultaneous HVAC operation.
        s['carrier']='ELECTRICITY';s['boundary']='Synthetic combined demand'
        mid=a+168*b.HOUR;end=a+n*b.HOUR
        train=b.compare(w,sid,cpath,cfg,raw,s,b.stamp(a),b.stamp(mid));valid=b.compare(w,sid,cpath,cfg,raw,s,b.stamp(mid),b.stamp(end))
        return train,valid


def seal(x):
    x.pop('report_sha256',None);x['report_sha256']=b.sha(b.canonical(x));return x


def values(x,fn):
    for row in x['rows']: row['observed_kwh']=str(fn(D(row['observed_temp_c'])))
    total=sum(D(row['observed_kwh']) for row in x['rows']);x['meter']['total_milli']=int(total*1000);x['full_period_observed_kwh']=str(total);return seal(x)


class Tests(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.train,cls.valid=demo()
    def setUp(self): self.t=copy.deepcopy(self.train);self.v=copy.deepcopy(self.valid);self.s=copy.deepcopy(SETTINGS)
    def runfit(self): return r.evaluate([self.t],[self.v],self.s)
    def test_e2e(self):
        x=self.runfit();self.assertEqual(x['coefficients'],{'base_kwh_per_hour':'3.000000000000','heating_kwh_per_Kh':'2.000000000000','cooling_kwh_per_Kh':'1.000000000000'});self.assertEqual(x['validation_metrics_on_domain']['rmse'],'0.000000');self.assertTrue(x['beats_constant_baseline_full_validation']);self.assertEqual(x['identity']['weather_mode'],'SYNTHETIC')
    def test_no_leakage(self):
        a=self.runfit();values(self.v,lambda t:D(100));z=self.runfit();self.assertEqual(a['coefficients'],z['coefficients']);self.assertGreater(D(z['validation_metrics_on_domain']['rmse']),0)
    def test_reproducible(self):
        x=self.runfit();self.assertEqual(x,self.runfit());self.assertEqual(x['report_sha256'],b.sha(b.canonical({k:v for k,v in x.items() if k!='report_sha256'})))
    def test_hash(self): self.v['rows'][0]['observed_kwh']='0';self.assertRaises(ValueError,self.runfit)
    def test_missing(self): self.v['complete']=False;seal(self.v);self.assertRaises(ValueError,self.runfit)
    def test_row_excluded(self): self.v['rows'][0]['excluded']=['METER_INCOMPLETE'];seal(self.v);self.assertRaises(ValueError,self.runfit)
    def test_total(self): self.v['meter']['total_milli']+=1;seal(self.v);self.assertRaises(ValueError,self.runfit)
    def test_duplicate_hour(self): self.v['rows'][1]=copy.deepcopy(self.v['rows'][0]);seal(self.v);self.assertRaises(ValueError,self.runfit)
    def test_overlapping_reports(self): self.assertRaises(ValueError,r.evaluate,[self.t,self.t],[self.v],self.s)
    def test_temporal_split(self): self.assertRaises(ValueError,r.evaluate,[self.v],[self.t],self.s)
    def test_same_period(self): self.assertRaises(ValueError,r.evaluate,[self.t],[self.t],self.s)
    def test_site(self): self.v['model']['settings']['site_id']='other';seal(self.v);self.assertRaises(ValueError,self.runfit)
    def test_station(self): self.v['weather']['station']='other';seal(self.v);self.assertRaises(ValueError,self.runfit)
    def test_mode(self): self.v['weather']['mode']='LOCAL_UNVERIFIED';seal(self.v);self.assertRaises(ValueError,self.runfit)
    def test_mapping(self): self.v['meter']['config_sha256']='0'*64;seal(self.v);self.assertRaises(ValueError,self.runfit)
    def test_unit(self): self.v['meter']['unit_declared']='m3';seal(self.v);self.assertRaises(ValueError,self.runfit)
    def test_outside(self):
        self.v['rows'][0]['observed_temp_c']='-20';seal(self.v);x=self.runfit();self.assertFalse(x['validation_complete']);self.assertEqual(x['validation_in_domain_hours'],71);self.assertIsNone(x['rows'][0]['predicted_kwh']);self.assertIsNone(x['beats_constant_baseline_full_validation'])
    def test_all_outside(self):
        for row in self.v['rows']: row['observed_temp_c']='-20'
        seal(self.v);x=self.runfit();self.assertIsNone(x['validation_metrics_on_domain']);self.assertEqual(x['validation_in_domain_hours'],0)
    def test_insufficient(self):
        # Keep chronological order, but pass only 72 hours for training.
        self.t['rows']=self.t['rows'][-72:];self.t['start']=self.t['rows'][0]['start_utc'];self.t['meter']['start_utc']=self.t['start'];self.t['expected_hours']=self.t['paired_hours']=72;self.t['meter']['covered_seconds']=72*3600
        values(self.t,lambda t:3+2*max(D(0),18-t)+max(D(0),t-24));self.assertRaisesRegex(ValueError,'campioni insufficienti',self.runfit)
    def test_constant_temperature(self):
        for row in self.t['rows']: row['observed_temp_c']='20'
        seal(self.t);self.assertRaises(ValueError,self.runfit)
    def test_negative_slope(self): values(self.t,lambda t:D(100)-D(2)*max(D(0),18-t));self.assertRaises(ValueError,self.runfit)
    def test_negative_intercept(self):
        # Test fit directly: input values may be nonnegative yet fitted intercept can be negative.
        rows=[(None,D(t),D(y)) for t,y in [(10,7),(12,5),(20,0)]]*56
        with self.assertRaises(ValueError): r.fit(rows,D(18),None)
    def test_zero(self): values(self.t,lambda t:D(0));values(self.v,lambda t:D(0));x=self.runfit();self.assertFalse(x['beats_constant_baseline_full_validation']);self.assertIsNone(x['validation_metrics_on_domain']['nmbe_percent'])
    def test_heat_only(self):
        self.s={'mode':'HEATING','heating_base_c':'18','cooling_base_c':None};values(self.t,lambda t:D(4)+max(D(0),18-t));values(self.v,lambda t:D(4)+max(D(0),18-t));x=self.runfit();self.assertEqual(x['coefficients']['heating_kwh_per_Kh'],'1.000000000000');self.assertIsNone(x['coefficients']['cooling_kwh_per_Kh'])
    def test_bad_base(self): self.s['cooling_base_c']='17';self.assertRaises(ValueError,self.runfit)
    def test_nonfinite(self): self.v['rows'][0]['observed_temp_c']='NaN';seal(self.v);self.assertRaises(ValueError,self.runfit)
    def test_bool(self): self.v['expected_hours']=True;seal(self.v);self.assertRaises(ValueError,self.runfit)
    def test_number(self): self.assertRaises(ValueError,r.number,'1e2',0,1000)
    def test_naive_wins(self):
        mean=D(self.runfit()['training_metrics']['observed_sum'])/168
        values(self.v,lambda t:mean.quantize(D('.001')));self.assertFalse(self.runfit()['beats_constant_baseline_full_validation'])
    def test_noisy_validation(self):
        values(self.v,lambda t:4+2*max(D(0),18-t)+max(D(0),t-24));x=self.runfit();self.assertEqual(x['validation_metrics_on_domain']['mae'],'1.000000');self.assertEqual(x['validation_metrics_on_domain']['bias_observed_minus_model'],'1.000000')
    def test_simulation_not_predictor(self):
        a=self.runfit();self.t['rows'][0]['model_kwh']='9000';seal(self.t);self.assertEqual(a['coefficients'],self.runfit()['coefficients'])
    def test_three_regimes_constant_load(self):
        from decimal import localcontext
        # Three well-separated regimes with constant observed load.
        rows=[(None,D('17'),D(5))]*24+[(None,D('25'),D(5))]*24+[(None,D('20'),D(5))]*24
        with localcontext() as ctx:
            ctx.prec=50
            # Direct fit still succeeds for three well-separated regimes.
            coef,_=r.fit(rows,D(18),D(24));self.assertEqual(coef,[D(5),D(0),D(0)])
    def test_regime_counts(self): self.assertEqual(sum(self.runfit()['training_regimes'].values()),168)

if __name__=='__main__':unittest.main(verbosity=2)
