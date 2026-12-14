import datetime as dt
import pathlib
import sqlite3
import sys
sys.dont_write_bytecode = True
import tempfile
import unittest
from decimal import Decimal
from contextlib import closing
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent))
import meteo_ch_dev as m
ROOT=pathlib.Path(__file__).resolve().parents[1]
RAW=(ROOT/'fixtures/meteo_ch_dev/hourly_synthetic.csv').read_bytes()
START='2025-01-01T00:00:00Z'; END='2025-01-01T04:00:00Z'
URL='https://data.geo.admin.ch/ch.meteoschweiz.ogd-smn/zzz/ogd-smn_zzz_h_recent.csv'

class Weather(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory();self.addCleanup(self.tmp.cleanup)
        self.db=pathlib.Path(self.tmp.name)/'weather.sqlite';m.init_db(self.db)
    def imp(self,raw=RAW): return m.import_snapshot(self.db,raw,'ZZZ','SYNTHETIC','fixture.csv')['snapshot']
    def report(self,sid=None, start=START,end=END,base='18'): return m.climate(self.db,sid or self.imp(),start,end,Decimal(base))
    def test_parse(self): self.assertEqual(len(m.load_hourly(RAW,'zzz')),4)
    def test_bom(self): self.assertEqual(m.load_hourly(b'\xef\xbb\xbf'+RAW,'zzz'),m.load_hourly(RAW,'zzz'))
    def test_wrong_station(self): self.assertRaises(ValueError,m.load_hourly,RAW,'lug')
    def test_old_timestamp(self): self.assertRaises(ValueError,m.load_hourly,RAW.replace(b'2025',b'2017'),'zzz')
    def test_wrong_minute(self): self.assertRaises(ValueError,m.load_hourly,RAW.replace(b'01:00',b'01:10'),'zzz')
    def test_duplicate_time(self): self.assertRaises(ValueError,m.load_hourly,RAW+RAW.splitlines()[-1]+b'\n','zzz')
    def test_missing_header(self): self.assertRaises(ValueError,m.load_hourly,RAW.replace(b'tre200h0',b'tre200s0'),'zzz')
    def test_nan(self): self.assertRaises(ValueError,m.load_hourly,RAW.replace(b';8;',b';NaN;'),'zzz')
    def test_comma(self): self.assertRaises(ValueError,m.load_hourly,RAW.replace(b';8;',b';8,5;'),'zzz')
    def test_bad_humidity(self): self.assertRaises(ValueError,m.load_hourly,RAW.replace(b';70;',b';101;'),'zzz')
    def test_complete(self): self.assertEqual(self.report()['degree_hours_total'],'28')
    def test_zero(self): self.assertEqual(self.report(base='0')['degree_hours_total'],'0')
    def test_missing(self):
        r=self.report(self.imp(RAW.replace(b';8;',b';;')));self.assertEqual(r['observed_hours'],3);self.assertIsNone(r['degree_hours_total']);self.assertEqual(r['degree_hours_partial'],'18')
    def test_no_rows_in_period(self): self.assertIsNone(self.report(start='2025-02-01T00:00:00Z',end='2025-02-01T04:00:00Z')['degree_hours_partial'])
    def test_wrong_period(self): self.assertRaises(ValueError,self.report,start='2025-01-01T00:30:00Z')
    def test_idempotent(self):
        self.assertEqual(self.imp(),self.imp())
        with closing(m.connect(self.db)) as c: self.assertEqual(c.execute('SELECT count(*) FROM snapshots').fetchone()[0],1)
    def test_revision(self):
        a,b=self.imp(),self.imp(RAW.replace(b';8;',b';9;'));self.assertNotEqual(a,b);self.assertEqual(self.report(a)['degree_hours_total'],'28');self.assertEqual(self.report(b)['degree_hours_total'],'27')
    def test_immutable(self):
        self.imp()
        with closing(m.connect(self.db,True)) as c,self.assertRaises(sqlite3.IntegrityError): c.execute('DELETE FROM observations')
    def test_altered_index(self):
        sid=self.imp()
        with closing(m.connect(self.db,True)) as c,c:
            c.execute('DROP TRIGGER observations_no_update');c.execute("UPDATE observations SET value='99' WHERE parameter='tre200h0'")
        self.assertRaises(ValueError,self.report,sid)
    def test_init_existing(self): self.assertRaises(FileExistsError,m.init_db,self.db)
    def test_wrong_db(self):
        p=self.db.with_name('other.sqlite')
        with closing(sqlite3.connect(p)) as c: c.execute('CREATE TABLE test(x)')
        self.assertRaises(ValueError,m.import_snapshot,p,RAW,'zzz','SYNTHETIC','fixture')
    def test_stac(self):
        item={'id':'zzz','collection':m.COLLECTION,'assets':{'hour':{'href':URL},'bad':{'href':'https://evil.example/a.csv'}}};self.assertEqual(m.discover('zzz',item),[URL])
    def test_reject_url(self):
        for url in (URL.replace('https:','http:'),URL.replace('zzz','lug'),URL+'?x=1',URL.replace('data.geo.admin.ch','data.geo.admin.ch.evil.example'),URL.replace('data.geo.admin.ch','bad@data.geo.admin.ch')):
            self.assertRaises(ValueError,m.asset_url,'zzz',url)
    def test_station_selection(self):
        site={'e':2700000,'n':1100000,'altitude':300};a=dict(site,station='aaa');b=dict(site,station='bbb',altitude=800);c=dict(site,station='ccc',e=2701000)
        self.assertEqual([s['station'] for s in m.select_stations(site,[c,b,a],2000,100)],['aaa','ccc'])
    def test_station_lv03(self): self.assertRaises(ValueError,m.select_stations,{'e':700000,'n':100000,'altitude':300},[],1000,100)
    def test_dst(self):
        # UTC duration of Zurich civil day on DST transition: 23 and 25 hours.
        from zoneinfo import ZoneInfo
        zone=ZoneInfo('Europe/Zurich')
        for day,hours in [(dt.date(2025,3,30),23),(dt.date(2025,10,26),25)]:
            start=dt.datetime.combine(day,dt.time(),zone).astimezone(dt.timezone.utc);end=dt.datetime.combine(day+dt.timedelta(days=1),dt.time(),zone).astimezone(dt.timezone.utc)
            rows=['station_abbr;reference_timestamp;tre200h0']+[(f'ZZZ;{(start+dt.timedelta(hours=i)).strftime("%d.%m.%Y %H:%M")};10') for i in range(1,hours+1)]
            sid=self.imp(('\n'.join(rows)+'\n').encode());r=self.report(sid,start.strftime('%Y-%m-%dT%H:%M:%SZ'),end.strftime('%Y-%m-%dT%H:%M:%SZ'));self.assertEqual(r['hours'],hours);self.assertEqual(Decimal(r['degree_hours_total']),hours*8)
    def counter(self,missing=False):
        p=self.db.with_name('collector.sqlite')
        with closing(sqlite3.connect(p)) as c,c:
            c.executescript('CREATE TABLE archivio_meta(chiave,valore);CREATE TABLE letture(codice,osservata_utc,valore_milli,qualita,indirizzo,valore_chiave);')
            c.execute("INSERT INTO archivio_meta VALUES('archivio_id','demo')")
            c.executemany('INSERT INTO letture VALUES(?,?,?,?,?,?)',[('heat',f'2025-01-01T0{i}:00:00Z',i*7000,'VALID','heat','') for i in range(5) if not(missing and i==2)])
        cfg={'archive_id':'demo','codice':'heat','topic':'heat','value_key':'','unita':'kWh','max_gap_seconds':3600,'modulo_milli':None,'max_rate_milli_hour':None,'events':[]};return p,cfg
    def test_counter_chain(self):
        p,cfg=self.counter();before=p.read_bytes();r=m.climate_counter(self.db,self.imp(),p,cfg,START,END,Decimal(18));self.assertEqual(r['kwh_per_degree_hour'],'1.000000');self.assertEqual(p.read_bytes(),before)
    def test_counter_gap(self):
        p,cfg=self.counter(True);r=m.climate_counter(self.db,self.imp(),p,cfg,START,END,Decimal(18));self.assertIsNone(r['kwh_per_degree_hour']);self.assertFalse(r['energy']['complete'])
    def test_no_degree_hours(self):
        p,cfg=self.counter();r=m.climate_counter(self.db,self.imp(),p,cfg,START,END,Decimal(0));self.assertIsNone(r['kwh_per_degree_hour'])

if __name__=='__main__': unittest.main(verbosity=2)
