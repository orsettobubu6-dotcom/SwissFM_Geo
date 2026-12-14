#!/usr/bin/env python3
"""Offline checks of the native harness, not substitutes for actual MQTT/HTTP."""
import datetime as dt
import json
import pathlib
import sqlite3
import sys
import tempfile
import unittest
from contextlib import closing
from unittest.mock import patch
sys.dont_write_bytecode = True
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent))
import qualifica_mqtt_durevole_dev as q

class Tests(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory();self.addCleanup(self.tmp.cleanup)
        self.path=pathlib.Path(self.tmp.name)/'synthetic.sqlite'
        self.expected=[q.event(i,dt.datetime(2026,1,1,tzinfo=dt.timezone.utc)) for i in range(1,5)]
        self.rows=[(i,q.TOPIC,'value',stamp,val,'VALID','','SENSORE') for i,(_,stamp,val,_) in enumerate(self.expected,1)]
        with closing(sqlite3.connect(self.path)) as c:
            c.executescript('''CREATE TABLE archivio_meta(chiave TEXT,valore TEXT);
            CREATE TABLE spool_mqtt_dev(id INTEGER);CREATE TABLE ricevute_mqtt_dev(sorgente TEXT,topic TEXT,id_produttore TEXT,sha_payload TEXT);
            CREATE TABLE letture(codice TEXT,id INTEGER,indirizzo TEXT,valore_chiave TEXT,osservata_utc TEXT,valore_milli INTEGER,qualita TEXT,motivo TEXT,ora_fonte TEXT);
            CREATE TABLE conflitti_identita_mqtt_dev(sorgente TEXT,topic TEXT,id_produttore TEXT,sha_payload TEXT,payload BLOB);
            CREATE TABLE conflitti_letture(id INTEGER);CREATE TABLE identita_non_valide_mqtt_dev(id INTEGER);
            INSERT INTO archivio_meta VALUES('archivio_id','archive'),('spool_durevole_sperimentale_v1','1');''')
            c.executemany('INSERT INTO ricevute_mqtt_dev VALUES(?,?,?,?)',[(q.SOURCE,q.TOPIC,i,q.hash_payload(data)) for i,_,_,data in self.expected])
            c.executemany('INSERT INTO letture VALUES(?,?,?,?,?,?,?,?,?)',[(q.CODE,)+r for r in self.rows]);c.commit()
    def change(self,sql,args=()):
        with closing(sqlite3.connect(self.path)) as c:c.execute(sql,args);c.commit()
    def fetch(self,after,limit):
        rs=[r for r in self.rows if r[0]>after][:limit]
        anchor=next((q.fingerprint(r) for r in self.rows if r[0]==after),'')
        keys=['id','indirizzo','valore_chiave','osservata_utc','valore','qualita','motivo','ora_fonte']
        return dict(archivio_id='archive',massimo_id=4,ancora_sha256=anchor,ultimo_id=rs[-1][0] if rs else after,altre=bool(rs and rs[-1][0]<4),letture=[dict(zip(keys,r[:4]+(r[4]/1000,)+r[5:])) for r in rs])
    def test_settings(self):q.settings(289,32,300)
    def test_limits(self):
        for a in [(2,32,0),(3,0,0),(1000,256,0),(3,32,601),(True,32,0)]:
            with self.subTest(a=a),self.assertRaises(RuntimeError):q.settings(*a)
    def test_db(self):self.assertEqual(q.verify_db(self.path,self.expected),('archive',self.rows))
    def test_missing_receipt(self):
        self.change('DELETE FROM ricevute_mqtt_dev WHERE id_produttore=?',(self.expected[0][0],))
        with self.assertRaisesRegex(RuntimeError,'receipt'):q.verify_db(self.path,self.expected)
    def test_changed_payload(self):
        self.change("UPDATE ricevute_mqtt_dev SET sha_payload='wrong'")
        with self.assertRaisesRegex(RuntimeError,'receipt'):q.verify_db(self.path,self.expected)
    def test_changed_value(self):
        self.change('UPDATE letture SET valore_milli=0 WHERE id=2')
        with self.assertRaisesRegex(RuntimeError,'reading mismatch'):q.verify_db(self.path,self.expected)
    def test_wrong_quality(self):
        self.change("UPDATE letture SET qualita='SUSPECT' WHERE id=2")
        with self.assertRaisesRegex(RuntimeError,'metadata'):q.verify_db(self.path,self.expected)
    def test_pending(self):
        self.change('INSERT INTO spool_mqtt_dev VALUES(1)')
        with self.assertRaisesRegex(RuntimeError,'spool'):q.verify_db(self.path,self.expected)
    def test_legacy(self):
        self.change("DELETE FROM archivio_meta WHERE chiave='spool_durevole_sperimentale_v1'")
        with self.assertRaisesRegex(RuntimeError,'marker'):q.verify_db(self.path,self.expected)
    def test_conflict(self):
        i=self.expected[0][0];data=b'conflicting payload'
        self.change('INSERT INTO conflitti_identita_mqtt_dev VALUES(?,?,?,?,?)',(q.SOURCE,q.TOPIC,i,q.hash_payload(data),data))
        self.assertEqual(q.verify_db(self.path,self.expected,(i,data))[0],'archive')
        with self.assertRaisesRegex(RuntimeError,'conflict'):q.verify_db(self.path,self.expected)
    def test_http(self):self.assertEqual(q.verify_http(self.fetch,'archive',self.rows,2),3)
    def test_http_changed(self):
        def fetch(a,l):
            p=self.fetch(a,l)
            if p['letture']:p['letture'][0]['valore']=999
            return p
        with self.assertRaisesRegex(RuntimeError,'row'):q.verify_http(fetch,'archive',self.rows,2)
    def test_http_anchor(self):
        def fetch(a,l):
            p=self.fetch(a,l)
            if a:p['ancora_sha256']='bad'
            return p
        with self.assertRaisesRegex(RuntimeError,'anchor'):q.verify_http(fetch,'archive',self.rows,2)
    def test_http_highwater(self):
        def fetch(a,l):
            p=self.fetch(a,l);p['massimo_id']=3;return p
        with self.assertRaisesRegex(RuntimeError,'high water'):q.verify_http(fetch,'archive',self.rows,2)
    def test_http_terminal(self):
        def fetch(a,l):
            p=self.fetch(a,l)
            if not p['letture']:p['altre']=True
            return p
        with self.assertRaisesRegex(RuntimeError,'pagination'):q.verify_http(fetch,'archive',self.rows,2)
    def test_http_archive(self):
        with self.assertRaisesRegex(RuntimeError,'archive'):q.verify_http(self.fetch,'other',self.rows,2)
    def test_missing_native(self):
        out=pathlib.Path(self.tmp.name)/'run'
        with patch.object(q.shutil,'which',return_value=None):self.assertEqual(q.probe(out,3,2,0),2)
        self.assertEqual(json.loads((out/'report.json').read_text())['status'],'NOT_RUN')
    def test_payload_sha_case(self):
        self.assertEqual(q.hash_payload(b"abc"),"BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")
    def test_wrong_sensor(self):
        self.change("UPDATE letture SET codice='wrong'")
        with self.assertRaisesRegex(RuntimeError,"sensor code"):q.verify_db(self.path,self.expected)
    def test_event_unique(self):
        self.assertEqual(len({x[1] for x in self.expected}),4);self.assertEqual(len({x[0] for x in self.expected}),4)
        self.assertEqual(json.loads(self.expected[0][3])['swissfm_event_v1']['id'],self.expected[0][0])

if __name__=='__main__':unittest.main()
