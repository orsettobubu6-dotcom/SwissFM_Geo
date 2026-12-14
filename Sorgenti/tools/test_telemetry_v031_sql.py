"""Standalone integration checks against a disposable copy of the v0.3.0 synthetic management fixture.
Python tests only the SQLite schema and constraints. C# business validation requires .NET.
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import sqlite3
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
FIXTURE = ROOT / 'fixtures' / 'management_synthetic_2025.sqlite'

# v0.4.4.1: the synthetic fixture is not shipped; generate it on first use instead of failing with a missing file.
if not FIXTURE.exists():
    import subprocess as _sp, sys as _sys
    if _sp.run([_sys.executable, str(ROOT / 'tools' / 'ensure_fixture.py')]).returncode != 0:
        raise SystemExit('Fixture sintetico mancante: vedere il messaggio sopra (tools/ensure_fixture.py).')
SCHEMA030 = (ROOT / 'db/schema/schema_fm_v030.sql').read_text()
SCHEMA031 = (ROOT / 'db/schema/schema_telemetry_v031.sql').read_text()
checks = 0

def ok(condition, description):
    global checks
    assert condition, description
    checks += 1
    print(f'PASS {checks:02d}: {description}')

def rejects(db, query, parameters=()):
    db.execute('SAVEPOINT reject_test')
    try:
        db.execute(query, parameters)
    except sqlite3.IntegrityError:
        db.execute('ROLLBACK TO SAVEPOINT reject_test')
        db.execute('RELEASE SAVEPOINT reject_test')
        return True
    db.execute('ROLLBACK TO SAVEPOINT reject_test')
    db.execute('RELEASE SAVEPOINT reject_test')
    return False

with sqlite3.connect(':memory:') as db, sqlite3.connect(FIXTURE) as source:
    source.backup(db)
    db.execute('PRAGMA foreign_keys=ON')
    db.executescript(SCHEMA030)
    count = db.execute('SELECT count(*) FROM buildings').fetchone()[0]
    db.executescript(SCHEMA031)
    db.executescript(SCHEMA031)  # repeatability, must not mutate existing rows
    ok(db.execute("SELECT count(*) FROM sqlite_master WHERE name LIKE '%_v031' AND type='table'").fetchone()[0] == 6,
       'six additive telemetry and weather tables')
    ok(db.execute('SELECT count(*) FROM buildings').fetchone()[0] == count,
       'building inventory remains untouched')
    db.execute("INSERT INTO fm_telemetry_devices_v031(portfolio_id,building_id,device_code,protocol,status,evidence_ref,created_by) VALUES (1,1,'ELEC','MANUAL','ACTIVE','doc:1',1)")
    did = db.execute('SELECT last_insert_rowid()').fetchone()[0]
    ok(did > 0, 'device created in authorized building')
    ok(rejects(db,"INSERT INTO fm_telemetry_devices_v031(portfolio_id,building_id,device_code,protocol,evidence_ref,created_by) VALUES(2,1,'BAD','MANUAL','evidence',1)"),
       'cross-portfolio device blocked')
    db.execute("INSERT INTO fm_telemetry_points_v031(portfolio_id,building_id,device_id,channel_code,label,sensor_family,metric_code,unit_code,reading_kind,origin,evidence_ref,created_by) VALUES(1,1,?,'MAIN','General',1,'electricity_import','kWh','CUMULATIVE','MANUAL','doc:2',1)",(did,))
    pid=db.execute('SELECT last_insert_rowid()').fetchone()[0]
    ok(pid > 0,'cumulative channel created')
    ok(rejects(db,"INSERT INTO fm_telemetry_points_v031(portfolio_id,building_id,device_id,channel_code,label,sensor_family,metric_code,unit_code,reading_kind,origin,evidence_ref,created_by) VALUES(1,1,9999,'BAD','invalid',1,'electricity_import','kWh','CUMULATIVE','METER','doc',1)"),
       'nonexistent physical device not allowed')
    ok(rejects(db,"UPDATE fm_telemetry_points_v031 SET portfolio_id=2 WHERE id=?",(pid,)),
       'immutable channel scope')
    db.execute("INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality,source_event_id,evidence_ref) VALUES(?, '2025-01-02T00:00:00Z',100000,'VALID','event-1','doc:3')",(pid,))
    ok(db.execute('SELECT count(*) FROM fm_telemetry_samples_v031').fetchone()[0] == 1,
       'first reading inserted')
    ok(rejects(db,"INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality,source_event_id) VALUES(?,'2025-01-02T00:00:00Z',101000,'VALID','event-2')",(pid,)),
       'timestamp duplicate rejected')
    ok(rejects(db,"INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality,source_event_id) VALUES(?,'2025-01-03T00:00:00Z',101000,'VALID','event-1')",(pid,)),
       'source-event replay rejected')
    ok(rejects(db,'UPDATE fm_telemetry_samples_v031 SET value_milli=0 WHERE point_id=?',(pid,)),
       'historical reading immutable')
    ok(rejects(db,'DELETE FROM fm_telemetry_samples_v031 WHERE point_id=?',(pid,)),
       'historical reading cannot be deleted')
    db.execute("INSERT INTO fm_weather_degree_days_v031(portfolio_id,building_id,weather_date,station_code,temp_avg_milli_c,base_temp_milli_c,heating_degree_days_milli,method_version,source_ref) VALUES(1,1,'2025-11-14','LUG',9000,18000,9000,'SIMPLE_18C_V1','doc:meteo')")
    ok(db.execute('SELECT heating_degree_days_milli FROM fm_weather_degree_days_v031').fetchone()[0] == 9000,
       'HDD derivation stored with source')
    ok(rejects(db,"INSERT INTO fm_weather_degree_days_v031(portfolio_id,building_id,weather_date,station_code,temp_avg_milli_c,base_temp_milli_c,heating_degree_days_milli,method_version,source_ref) VALUES(1,1,'2025-11-14','LUG',9000,18000,9000,'SIMPLE_18C_V1','doc:meteo')"),
       'duplicate weather observation rejected')
    ok(db.execute('PRAGMA integrity_check').fetchone()[0] == 'ok','SQLite integrity')
    ok(not db.execute('PRAGMA foreign_key_check').fetchall(), 'all foreign keys valid')

print(f'PASS: {checks}/{checks} checks (no user database modified)')
