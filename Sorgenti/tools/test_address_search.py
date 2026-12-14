#!/usr/bin/env python3
"""Independent read-only regression checks for the public FTS5 REA search index.
Usage: python tools/test_address_search.py [gpkg] [index]
This utility does not write any private FM or original REA data.
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
from pathlib import Path
import sqlite3, sys, hashlib, unicodedata, re

def civic_key(v):
    return ''.join(ch for ch in unicodedata.normalize('NFKC', v or '').upper() if ch.isalnum())

def build_index(gpkg, dest):
    src=sqlite3.connect(f'file:{Path(gpkg).resolve()}?mode=ro',uri=True)
    target=Path(dest);target.parent.mkdir(parents=True,exist_ok=True)
    if target.exists(): target.unlink()
    fingerprint='SwissFM-REA-search-v3:'+hashlib.file_digest(open(gpkg,'rb'),'sha256').hexdigest()
    db=sqlite3.connect(dest)
    try:
        db.executescript('''CREATE TABLE meta(key TEXT PRIMARY KEY,value TEXT NOT NULL);
        CREATE TABLE addresses(id INTEGER PRIMARY KEY,entrance_id INTEGER NOT NULL UNIQUE,egid INTEGER NOT NULL,
           edid INTEGER,via TEXT,numero TEXT,numero_key TEXT,npa INTEGER,localita TEXT,municipality TEXT,
           municipality_code TEXT,coord_e REAL NOT NULL,coord_n REAL NOT NULL,categoria INTEGER);
        CREATE TABLE municipalities(code TEXT PRIMARY KEY,name TEXT NOT NULL);
        CREATE INDEX ix_addresses_egid ON addresses(egid);
        CREATE INDEX ix_addresses_number ON addresses(numero_key);
        CREATE INDEX ix_addresses_comune ON addresses(municipality_code);
        CREATE VIRTUAL TABLE address_fts USING fts5(via,localita,municipality,postcode,
           content='',tokenize='unicode61 remove_diacritics 2',prefix='2 3');''')
        rows=src.execute('''SELECT i.id,i.edid,e.egid,i.via,i.numero,i.npa,i.localita,t.nome,t.codice,
                  COALESCE(i.coord_e,e.coord_e),COALESCE(i.coord_n,e.coord_n),e.categoria
             FROM ingresso i JOIN edificio e ON e.id=i.id_edificio
             JOIN territorio t ON t.id=e.id_territorio ORDER BY i.id''')
        with db:
            insert=db.cursor();fts=db.cursor()
            for id,edid,egid,via,numero,npa,localita,municipality,code,e,n,cat in rows:
                insert.execute('''INSERT INTO addresses(id,entrance_id,edid,egid,via,numero,numero_key,npa,localita,
                    municipality,municipality_code,coord_e,coord_n,categoria) VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?)''',
                    (id,id,edid,egid,via,numero,civic_key(numero),npa,localita,municipality,code,e,n,cat))
                fts.execute('INSERT INTO address_fts(rowid,via,localita,municipality,postcode) VALUES(?,?,?,?,?)',
                    (id,via or '',localita or '',municipality or '',str(npa) if npa is not None else ''))
            db.execute('INSERT INTO municipalities(code,name) SELECT municipality_code,MIN(municipality) FROM addresses WHERE municipality_code IS NOT NULL GROUP BY municipality_code')
            db.execute('INSERT INTO meta VALUES(?,?)',('fingerprint',fingerprint))
    finally:
        db.close();src.close()

def run_tests(gpkg,index):
    src=sqlite3.connect(f'file:{Path(gpkg).resolve()}?mode=ro',uri=True)
    db=sqlite3.connect(f'file:{Path(index).resolve()}?mode=ro',uri=True)
    get=lambda sql,args=():db.execute(sql,args).fetchall()
    def expect(condition,case):
        if not condition:raise AssertionError(case)
        print('PASS',case)
    indexed=get('SELECT COUNT(*) FROM addresses')[0][0]
    source=src.execute('SELECT COUNT(*) FROM ingresso').fetchone()[0]
    expect(indexed==source==203727, 'All 203727 entrances in index')
    expect(db.execute('pragma quick_check').fetchone()[0]=='ok','FTS database integrity')
    rows=get('''SELECT a.egid,a.via,a.numero,a.localita FROM address_fts
               JOIN addresses a ON a.id=address_fts.rowid
               WHERE address_fts MATCH ? AND a.numero_key=?''',('"Via" AND "Casoro"*','14'))
    expect(any(row[0]==728736 for row in rows),'Via Casoro 14 -> EGID 728736')
    rows=get('''SELECT a.egid,a.localita FROM address_fts
               JOIN addresses a ON a.id=address_fts.rowid
               WHERE address_fts MATCH ? AND a.numero_key=?''',('"Via" AND "Campagna" AND "Camorino"*','15'))
    expect(any(row[0]==690099 for row in rows),'Via Campagna 15 Camorino -> EGID 690099')
    rows=get('SELECT egid,via,numero FROM addresses WHERE egid=?',(728736,))
    expect(any(x[1]=='Via Casoro' and x[2]=='14' for x in rows),'Exact EGID returns street and number')
    rows=get('''SELECT a.egid FROM address_fts JOIN addresses a ON a.id=address_fts.rowid
          WHERE address_fts MATCH ? LIMIT 5''',('"Lugano"*',))
    expect(len(rows)>0,'Municipality search returns addresses')
    n15=get('SELECT count(*) FROM addresses WHERE numero_key=?',('15',))[0][0]
    n150=get('SELECT count(*) FROM addresses WHERE numero_key=?',('150',))[0][0]
    expect(n15>0 and n150>0 and n15!=n150,'Civic 15 distinct from 150')
    expect(db.execute("SELECT count(*) FROM sqlite_master WHERE name='address_fts'").fetchone()[0]==1,'FTS5 present')
    # Unicode accent normalization on a real road name.
    a=get('''SELECT a.egid FROM address_fts JOIN addresses a ON a.id=address_fts.rowid
               WHERE address_fts MATCH ? ORDER BY a.id LIMIT 10''',('"Camoghè"*',))
    b=get('''SELECT a.egid FROM address_fts JOIN addresses a ON a.id=address_fts.rowid
               WHERE address_fts MATCH ? ORDER BY a.id LIMIT 10''',('"Camoghe"*',))
    expect(bool(a) and a==b,'Accented street Camoghè found as Camoghe')
    expect(get('SELECT COUNT(*) FROM municipalities')[0][0]>=100,'Municipalities indexed independently')
    print('PASS ALL ADDRESS SEARCH REFERENCE TESTS')
    db.close();src.close()

if __name__=='__main__':
    path=sys.argv[1] if len(sys.argv)>1 else 'data/gestionale_fm_ticino.gpkg'
    index=sys.argv[2] if len(sys.argv)>2 else 'data/geo_search_v013.sqlite'
    if '--build' in sys.argv or not Path(index).exists():
        build_index(path,index)
    run_tests(path,index)
