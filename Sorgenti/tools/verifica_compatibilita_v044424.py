#!/usr/bin/env python3
"""Offline check of extracted DDL/fixture; NOT a C# or product test."""
import re, sqlite3, subprocess, sys, tempfile, unittest, zipfile
sys.dont_write_bytecode = True
from contextlib import closing
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent))
from fixture_corruzione_v044424 import pagina_letture, danneggia_letture
ROOT=Path(__file__).resolve().parents[1]
REF=Path(sys.argv.pop(1))
ARCH='src/SwissFm.Collector/Archivio/Archivio.cs'
GEO='src/SwissFm.Infrastructure/Database.cs'

def old(p):
    with zipfile.ZipFile(REF) as z:return z.read(p).decode('utf-8-sig')
def new(p):return (ROOT/p).read_text(encoding='utf-8-sig')
def ddl(s):
    section=s.split('private static readonly string[] Schema=',1)[1].split('\n    };',1)[0]
    section=re.sub(r'(?m)^\s*//.*$','',section)
    items=re.findall(r'"""(.*?)"""|"([^"\n]*)"|\b(SchemaRipristini|TriggerRipristiniAggiorna|TriggerRipristiniCancella)\b',section,re.S)
    return [a or b or re.search(r'const string '+c+r'="([^"\n]*)"',s).group(1) for a,b,c in items]
def schema(c):return c.execute('SELECT type,name,tbl_name,sql FROM sqlite_master ORDER BY type,name').fetchall()
class Tests(unittest.TestCase):
    def test_collector_schema(self):
        self.assertEqual(ddl(old(ARCH)),ddl(new(ARCH)))
        with closing(sqlite3.connect(':memory:')) as a,closing(sqlite3.connect(':memory:')) as b:
            for sql in ddl(old(ARCH)):a.execute(sql)
            for sql in ddl(new(ARCH)):b.execute(sql)
            self.assertEqual(schema(a),schema(b))
            self.assertFalse(any('_dev' in row[1] for row in schema(b)))
    def test_geo_historical_ddl(self):
        a,b=old(GEO),new(GEO)
        self.assertEqual(re.search(r'LiveTelemetrySchemaSql="""(.*?)"""',a,re.S).group(1),re.search(r'LiveTelemetrySchemaSql="""(.*?)"""',b,re.S).group(1))
        # The schema body is identical; this doesn't execute startup/migrations.
        self.assertIn('if(Environment.GetEnvironmentVariable("SWISSFM_EXPERIMENTAL_LIVE_CONFLICTS")=="1"',b)
    def test_reflection_signature_source(self):
        p='src/SwissFm.Collector/Configurazione.cs'
        for name in ('Leggi','Analizza'):
            pattern=r'public static \(Configurazione\? Config,List<string> Errori\) '+name+r'\([^\n]*?\)'
            self.assertEqual(re.findall(pattern,old(p)),re.findall(pattern,new(p)))
    def test_corruption_with_wal(self):self.exercise(True)
    def test_corruption_without_wal(self):self.exercise(False)
    def exercise(self,wal):
        with tempfile.TemporaryDirectory() as folder:
            p=Path(folder)/'fixture.sqlite'; c=sqlite3.connect(p)
            for sql in ddl(new(ARCH)):c.execute(sql)
            c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc) VALUES('X','x','v',?,1,'VALID','2026-01-01T00:00:00Z')",[(str(i),) for i in range(5000)]);c.commit();c.close()
            layout=pagina_letture(p)
            if wal:
                code="import sqlite3,sys,os;c=sqlite3.connect(sys.argv[1]);c.execute('pragma journal_mode=wal');c.execute('pragma wal_autocheckpoint=0');c.execute('create table qa(x)');c.execute('insert into qa values(1)');c.commit();os._exit(0)"
                subprocess.run([sys.executable,'-c',code,str(p)],check=True)
                w=Path(str(p)+'-wal');data=w.read_bytes();self.assertGreater(len(data),32)
            damaged=danneggia_letture(p,layout,require_wal=wal);self.assertGreater(len(damaged),0)
            if wal:self.assertEqual(data,w.read_bytes())
            c=sqlite3.connect(p)
            try:
                try: self.assertNotEqual(c.execute('pragma integrity_check').fetchone()[0],'ok')
                except sqlite3.DatabaseError as e:self.assertEqual(e.sqlite_errorcode&255,sqlite3.SQLITE_CORRUPT)
            finally:c.close()
if __name__=='__main__':unittest.main(verbosity=2)
