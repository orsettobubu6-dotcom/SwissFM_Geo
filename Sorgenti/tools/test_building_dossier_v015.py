#!/usr/bin/env python3
"""Independent read-only SQL checks against the actual queries in BuildingDossierService.cs.
No C# compilation is performed; run dotnet contract tests on a machine with .NET 10.
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
from pathlib import Path
import hashlib
import re
import sqlite3
import sys

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / 'src/SwissFm.Geo/BuildingDossierService.cs'
GPKG = ROOT / 'data/gestionale_fm_ticino.gpkg'
EXPECTED_SHA = '463df697c87552ed6bb1e8a5e4f0aceea6431be6cb58d1f3e778c93500cb71d8'

def check(test: bool, name: str) -> None:
    if not test:
        raise AssertionError(name)
    print(f'PASS {name}')

def main() -> int:
    if not GPKG.exists():
        print('SKIP: GeoPackage non disponibile: usare pacchetto completo', file=sys.stderr)
        return 2
    with GPKG.open('rb') as source:
        digest = hashlib.file_digest(source, 'sha256').hexdigest()
    check(digest == EXPECTED_SHA, 'source GeoPackage unmodified SHA-256')
    text = SOURCE.read_text(encoding='utf-8')
    check('BeginTransaction(deferred:true)' in text, 'deferred read-only snapshot transaction')
    queries = re.findall(r'"""(.*?)"""', text, re.S)
    check(len(queries) == 5, 'five parametrized dossier SQL statements are extracted')
    with sqlite3.connect(f'file:{GPKG}?mode=ro', uri=True) as c:
        c.row_factory = sqlite3.Row
        c.execute('PRAGMA query_only=ON')
        c.execute('BEGIN')
        b = c.execute(queries[0], {'p0': 728736}).fetchone()
        check(b is not None and b['id'] == 404 and b['municipality'] == 'Lugano', 'REA EGID location')
        entrances = c.execute(queries[1], {'p0': b['id']}).fetchall()
        check(len(entrances) == 1 and entrances[0]['via'] == 'Via Casoro' and
              entrances[0]['numero'] == '14' and entrances[0]['ufficiale'] == 1,
              'authoritative civic address / entrance cardinality')
        areas = {row['code']: row for row in c.execute(queries[2], {'p0': b['id']})}
        check(len(areas) == 5, 'all five area types, including missing types')
        check(areas['SUP']['value_m2'] == 100.0 and areas['SUP']['origin'] == 'stimato',
              'SUP estimated and evidence not elevated to certified')
        check(areas['SP']['value_m2'] == 666.0 and areas['SP']['origin'] == 'stimato',
              'SP is a computed estimate')
        check(areas['SAB']['value_m2'] == 100.0 and areas['SAB']['origin'] == 'registro',
              'SAB is a registered dwelling-area aggregate')
        check(areas['SRE']['value_m2'] is None, 'no synthetic SRE filling')
        dwelling = c.execute(queries[3], {'p0': b['id']}).fetchone()
        check(dwelling['existing_count'] == 1 and dwelling['existing_area_sum_m2'] == 100.0,
              'only WSTAT 3004 dwellings count in registered area')
        rooms = c.execute(queries[4], {'p0': b['id']}).fetchall()
        check([(r['rooms'], r['dwellings']) for r in rooms] == [(3, 1)],
              'rooms aggregate, no EWID or dwelling personal details')
        check(c.execute('SELECT COUNT(*) FROM impronta WHERE id_edificio=?', (b['id'],)).fetchone()[0] == 0,
              'no building polygon falsely displayed')
        check(c.execute("SELECT etichetta_it FROM codice WHERE lista='GSTAT' AND codice=1004").fetchone() is not None,
              'status label from official data dictionary')
        check(c.execute("SELECT COUNT(*) FROM codice WHERE lista='GWAERZH1' AND codice=7432").fetchone()[0] == 1,
              'heating generator code recognized')
        check(c.execute('SELECT COUNT(*) FROM edificio WHERE egid=728736').fetchone()[0] == 1,
              'unique EGID parent relation')
        c.rollback()
    print('All SQL, provenance and fixture assertions passed; C# compilation still pending.')
    return 0

if __name__ == '__main__':
    raise SystemExit(main())
