"""Deterministic corruption of populated reading leaves in disposable test DBs."""
import sys
sys.dont_write_bytecode = True
import sqlite3
from contextlib import closing
from pathlib import Path


def pagina_letture(path):
    with closing(sqlite3.connect(path)) as c:
        page_size=c.execute('PRAGMA page_size').fetchone()[0]
        pages=[row[0] for row in c.execute("SELECT pageno FROM dbstat WHERE name='letture' AND pagetype='leaf' AND ncell>0 ORDER BY pageno")]
    if not pages:
        raise RuntimeError('Fixture without populated letture leaf')
    return page_size,pages


def danneggia_letture(path, layout=None, require_wal=False):
    p=Path(path)
    ps,pages=layout if layout is not None else pagina_letture(path)
    frames=set()
    if require_wal:
        data=Path(str(p)+'-wal').read_bytes()
        if len(data)<32+24+ps or int.from_bytes(data[8:12],'big')!=ps or (len(data)-32)%(24+ps):
            raise RuntimeError('Fixture WAL missing, empty or malformed')
        frames={int.from_bytes(data[i:i+4],'big') for i in range(32,len(data),24+ps)}
    candidates=[pg for pg in pages if pg>1 and pg not in frames]
    if not candidates:
        raise RuntimeError('No populated leaf outside WAL')
    with p.open('r+b') as f:
        for pg in candidates:
            f.seek((pg-1)*ps); f.write(b'\x00')
    return candidates
