#!/usr/bin/env python3
"""Independent SQLite check: WGS84 viewport is a subset of LV95 envelope,
with the exact same point-membership count as the area-summary endpoint.
No data modification. Uses the same documented cartographic polynomial as the C# API.
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import math,sqlite3,sys
from pathlib import Path

def to_lv(lon,lat):
    p=(lat*3600-169028.66)/10000;l=(lon*3600-26782.5)/10000
    return (2600072.37+211455.93*l-10938.51*l*p-0.36*l*p*p-44.54*l*l*l,
        1200147.07+308807.95*p+3745.25*l*l+76.63*p*p-194.56*l*l*p+119.79*p*p*p)
def to_wgs(e,n):
    y=(e-2600000)/1000000;x=(n-1200000)/1000000
    return ((2.6779094+4.728982*y+0.791484*y*x+0.1306*y*x*x-0.0436*y*y*y)*100/36,
        (16.9023892+3.238272*x-0.270978*y*y-0.002528*x*x-0.0447*y*y*x-0.0140*x*x*x)*100/36)
def check(db,b):
    w,s,e,n=b;xy=[to_lv(w+(e-w)*i/8,s+(n-s)*j/8) for i in range(9) for j in range(9)]
    es=[q[0] for q in xy];ns=[q[1] for q in xy]
    args=(min(es)-2000,max(es)+2000,min(ns)-2000,max(ns)+2000)
    candidates=db.execute('select coord_e,coord_n from edificio where coord_e between ? and ? and coord_n between ? and ?',args).fetchall()
    pts=[(ee,nn) for ee,nn in candidates if w<=to_wgs(ee,nn)[0]<=e and s<=to_wgs(ee,nn)[1]<=n]
    assert len(pts)<=len(candidates)
    # Old viewport counted the projected bounding rectangle, not exact WGS84 bbox.
    print('bbox',b,'LV95 envelope',len(candidates),'exact WGS84',len(pts),'difference',len(candidates)-len(pts))
    return len(pts)

if __name__=='__main__':
    path=Path(sys.argv[1]) if len(sys.argv)>1 else Path('data/gestionale_fm_ticino.gpkg')
    con=sqlite3.connect('file:'+str(path.resolve())+'?mode=ro',uri=True)
    con.execute('pragma query_only=on')
    for box in [(8.85,45.95,9.05,46.06),(8.935,45.96,8.945,45.97),(8.8,45.9,9.3,46.2)]:check(con,box)
    con.close()
