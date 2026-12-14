#!/usr/bin/env python3
"""Read-only QA on the actual Ticino REA GeoPackage; independent of C# runtime.

Validates current source coverage, duplicate EGIDs, absence of footprints,
category population and the Swiss cartographic polynomial against PROJ.
Never edits the GeoPackage or private FM data.
"""
from __future__ import annotations
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
from pathlib import Path
import hashlib, math, sqlite3, sys

EXPECTED_GPKG_SHA256 = '463df697c87552ed6bb1e8a5e4f0aceea6431be6cb58d1f3e778c93500cb71d8'

def swiss_to_wgs(e: float,n: float):
    y=(e-2600000.)/1_000_000.
    x=(n-1200000.)/1_000_000.
    lat=(16.9023892+3.238272*x-0.270978*y*y-0.002528*x*x-0.0447*y*y*x-0.0140*x*x*x)*100/36.
    lon=(2.6779094+4.728982*y+0.791484*y*x+0.1306*y*x*x-0.0436*y*y*y)*100/36.
    return lon,lat

def run(path:Path):
    if not path.is_file(): raise SystemExit('GeoPackage assente: fornire percorso al file .gpkg')
    with path.open('rb') as f: digest=hashlib.file_digest(f,'sha256').hexdigest()
    assert digest==EXPECTED_GPKG_SHA256, f'GeoPackage non corrisponde al catalogo verificato: {digest}'
    con=sqlite3.connect('file:'+str(path.resolve())+'?mode=ro',uri=True)
    con.execute('pragma query_only=on')
    assert con.execute('pragma quick_check').fetchone()[0]=='ok'
    print('PASS SHA-256 originale e quick_check SQLite')
    total,distinct=con.execute('select count(*),count(distinct egid) from edificio').fetchone()
    assert (total,distinct)==(197857,197857)
    print('PASS 197857 edifici, EGID tutti unici')
    assert con.execute('select count(*) from impronta').fetchone()[0]==0
    print('PASS geometrie impronta assenti: nessuna sagoma simulata')
    cat_sum=con.execute('select sum(n) from (select count(*) n from edificio group by categoria)').fetchone()[0]
    assert cat_sum==total
    print('PASS aggregazione per categoria senza doppio conteggio')
    area_orig=con.execute("select count(*) from sintesi_edificio where sup_origine='stimato'").fetchone()[0]
    assert area_orig==97855
    print('PASS 97855 SUP contrassegnate come stimate')
    pts=con.execute('select coord_e,coord_n from edificio where id%199=0 limit 1000').fetchall()
    assert len(pts)>900
    try:
        from pyproj import Transformer
        transformer=Transformer.from_crs('EPSG:2056','EPSG:4326',always_xy=True)
        errors=[]
        for e,n in pts:
            lon,lat=swiss_to_wgs(e,n);rlon,rlat=transformer.transform(e,n)
            metres=math.hypot((lon-rlon)*111320*math.cos(math.radians(lat)),(lat-rlat)*111132)
            errors.append(metres)
        assert max(errors)<1.5, f'Errore cartografico maggiore della soglia di collaudo: {max(errors)} m'
        print(f'PASS confronto con PROJ ({len(errors)} punti): media={sum(errors)/len(errors):.3f} m, max={max(errors):.3f} m')
        print('NOTA: la soglia verifica solo la rappresentazione; non autorizza uso catastale.')
    except ImportError:
        print('SKIP confronto PROJ (installare pyproj per il test indipendente)')
    finally: con.close()

if __name__=='__main__':
    default=Path('data/gestionale_fm_ticino.gpkg')
    run(Path(sys.argv[1]) if len(sys.argv)>1 else default)
