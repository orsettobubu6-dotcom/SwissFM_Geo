"""Independent read-only SQLite SQL smoke test. Does NOT compile or execute C#.

Usage: py tools/check_viewport_sqlite.py
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import pathlib, sqlite3

root = pathlib.Path(__file__).resolve().parents[1]
path = root / 'data' / 'gestionale_fm_ticino.gpkg'
if not path.is_file():
    raise SystemExit('GeoPackage not found: ' + str(path))

# C# map-only approximate inverse transform, not suitable for cadastral work.
def lv95(lon: float, lat: float) -> tuple[float, float]:
    phi = (lat*3600 - 169028.66) / 10000
    lam = (lon*3600 - 26782.5) / 10000
    e = 2600072.37 + 211455.93*lam - 10938.51*lam*phi - .36*lam*phi**2 - 44.54*lam**3
    n = 1200147.07 + 308807.95*phi + 3745.25*lam**2 + 76.63*phi**2 - 194.56*lam**2*phi + 119.79*phi**3
    return e, n

bounds = [lv95(lon, lat) for lon, lat in ((8.85, 45.95), (8.85, 46.06), (9.05, 45.95), (9.05, 46.06))]
w, e = min(p[0] for p in bounds), max(p[0] for p in bounds)
s, n = min(p[1] for p in bounds), max(p[1] for p in bounds)
with sqlite3.connect('file:' + path.as_posix() + '?mode=ro', uri=True) as db:
    db.execute('PRAGMA query_only=ON')
    sql = '''SELECT e.coord_e, e.coord_n FROM edificio e
        JOIN territorio t ON t.id=e.id_territorio
        WHERE e.coord_e BETWEEN ? AND ? AND e.coord_n BETWEEN ? AND ?'''
    points = db.execute(sql, (w, e, s, n)).fetchall()
    total = db.execute('''SELECT COUNT(*) FROM edificio e
        JOIN territorio t ON t.id=e.id_territorio
        WHERE e.coord_e BETWEEN ? AND ? AND e.coord_n BETWEEN ? AND ?''', (w, e, s, n)).fetchone()[0]
    assert len(points) == total and total > 0, (len(points), total)
    cell = max(50., max(e-w, n-s)/24.)
    groups = {}
    for east, north in points:
        key = (int(east//cell), int(north//cell))
        groups[key] = groups.get(key, 0) + 1
    assert len(groups) <= 750, len(groups)
    assert sum(groups.values()) == total
    print(f'PASS independent SQLite viewport: {total} edifici / {len(groups)} clusters, no truncation')
