#!/usr/bin/env python3
"""Inspect the persistent DEV conflict journal on an authorized local COPY of Geo, read-only."""
import argparse
from contextlib import closing
import json
import sqlite3
import sys
sys.dont_write_bytecode = True
from pathlib import Path

TABLE = 'fm_live_conflicts_dev'


def report(path: Path, portfolio: int, *, after: int = 0, limit: int = 100):
    if type(portfolio) is not int or portfolio <= 0 or type(after) is not int or after < 0 or type(limit) is not int or not 1 <= limit <= 1000:
        raise ValueError('portfolio > 0, after >= 0, limit 1..1000 required')
    path = Path(path).resolve(strict=True)
    with closing(sqlite3.connect(path.as_uri() + '?mode=ro', uri=True)) as db:
        db.row_factory = sqlite3.Row
        db.execute('PRAGMA query_only=ON')
        db.execute('BEGIN')
        if not db.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND name=?", (TABLE,)).fetchone():
            raise ValueError('DEV quarantine not installed; unknown, not zero conflicts')
        if not db.execute('SELECT 1 FROM portfolios WHERE id=?', (portfolio,)).fetchone():
            raise ValueError('portfolio not found')
        total = db.execute('SELECT count(*) FROM fm_live_conflicts_dev q JOIN fm_telemetry_live_bindings_v0430 b ON b.id=q.binding_id WHERE b.portfolio_id=?', (portfolio,)).fetchone()[0]
        rows = [dict(r) for r in db.execute('''SELECT q.id,q.binding_id,s.point_id,p.channel_code,p.unit_code,s.observed_at_utc,
            s.value_milli AS original_milli,s.quality AS original_quality,q.candidate_milli,q.source_kind,q.first_received_utc
            FROM fm_live_conflicts_dev q JOIN fm_telemetry_live_bindings_v0430 b ON b.id=q.binding_id
            JOIN fm_telemetry_samples_v031 s ON s.id=q.sample_id JOIN fm_telemetry_points_v031 p ON p.id=s.point_id
            WHERE b.portfolio_id=? AND q.id>? ORDER BY q.id LIMIT ?''', (portfolio, after, limit + 1))]
        more = len(rows) > limit
        rows = rows[:limit]
        db.rollback()
    return {'method': 'geo-conflict-journal-dev-v1', 'portfolio_id': portfolio, 'distinct_conflicts': total,
            'rows': rows, 'next_after': rows[-1]['id'] if rows else after, 'more': more,
            'repair_allowed': False, 'scope': 'local authorized copy; not a server authorization mechanism'}


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('archive', type=Path)
    p.add_argument('--portfolio', required=True, type=int)
    p.add_argument('--after', default=0, type=int)
    p.add_argument('--limit', default=100, type=int)
    a = p.parse_args()
    try:
        result = report(a.archive, a.portfolio, after=a.after, limit=a.limit)
    except (OSError, sqlite3.Error, ValueError) as e:
        print(str(e), file=sys.stderr)
        return 1
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 2 if result['distinct_conflicts'] else 0

if __name__ == '__main__':
    sys.exit(main())
