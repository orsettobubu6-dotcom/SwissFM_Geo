"""Read-only REA source profiling and independent filtered summaries.
The actual acceptance gate for parity between C# viewport and area-summary is in ContractChecks.
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import sqlite3, os, sys, collections, math
from pathlib import Path
root = Path(__file__).resolve().parents[1]
gpkg = Path(os.environ.get('SWISSFM_GPKG', str(root/'data'/'gestionale_fm_ticino.gpkg')))
if not gpkg.exists():
    sys.exit('GeoPackage absent; provide SWISSFM_GPKG')
c = sqlite3.connect(f'file:{gpkg}?mode=ro', uri=True)
c.execute('PRAGMA query_only=ON')
assert c.execute('PRAGMA quick_check').fetchone()[0]=='ok'
full=c.execute('SELECT COUNT(*) FROM edificio').fetchone()[0]
assert full==197857, full
stats=c.execute('SELECT count(anno_costruzione) FROM edificio').fetchone()[0]
sup=c.execute('SELECT count(sup_m2) FROM sintesi_edificio').fetchone()[0]
assert 85000<stats<100000 and sup==97855, (stats,sup)
base='''FROM edificio e LEFT JOIN sintesi_edificio s ON s.id=e.id
WHERE e.coord_e BETWEEN 2700000 AND 2750000 AND e.coord_n BETWEEN 1070000 AND 1130000'''
cases=[('',()),(' AND e.categoria=?',(1030,)),(' AND e.anno_costruzione BETWEEN ? AND ?',(1900,2026)),
(' AND s.sup_m2 BETWEEN ? AND ?',(100,500)),
(' AND e.categoria=? AND e.anno_costruzione BETWEEN ? AND ? AND s.sup_m2 BETWEEN ? AND ?',(1030,1900,2026,50,3000))]
for clause,args in cases:
    count=c.execute('SELECT COUNT(*) '+base+clause,args).fetchone()[0]
    categories=c.execute('SELECT COALESCE(e.categoria,-1),COUNT(*) '+base+clause+' GROUP BY e.categoria',args).fetchall()
    assert count==sum(row[1] for row in categories)
    print(f'PASS {clause or "no filters"}: {count} entities; grouped sum verified')
# Verify no qualifying row has missing filtered dimensions, and no duplicated joins.
check=c.execute('''SELECT COUNT(*), COUNT(DISTINCT e.id)
FROM edificio e LEFT JOIN sintesi_edificio s ON s.id=e.id
WHERE e.categoria=1030 AND e.anno_costruzione>=1900 AND s.sup_m2>=50''').fetchone()
assert check[0]==check[1],check
print(f'REA valid: {full} | years present {stats} | SUP present {sup} | join grain OK')
