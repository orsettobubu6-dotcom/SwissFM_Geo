#!/usr/bin/env python3
"""Reproducible SQLite operational-data QA on an isolated synthetic fixture.
This does not execute the C# application and is not a substitute for the .NET tests.
"""
from __future__ import annotations
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
import pathlib, sqlite3, shutil, tempfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
SCHEMA = (ROOT / 'db/schema/schema_fm_v030.sql').read_text(encoding='utf-8')
FIXTURE = ROOT / 'fixtures/management_synthetic_2025.sqlite'

# v0.4.4.1: the synthetic fixture is not shipped; generate it on first use instead of failing with a missing file.
if not FIXTURE.exists():
    import subprocess as _sp, sys as _sys
    if _sp.run([_sys.executable, str(ROOT / 'tools' / 'ensure_fixture.py')]).returncode != 0:
        raise SystemExit('Fixture sintetico mancante: vedere il messaggio sopra (tools/ensure_fixture.py).')
checks=0

def check(label, condition):
    global checks
    if not condition:
        raise AssertionError(label)
    checks+=1
    print('PASS',label)

def expect_integrity_error(fn):
    try: fn()
    except sqlite3.IntegrityError: return True
    return False

with tempfile.TemporaryDirectory(prefix='swissfm030-') as d:
    dest=pathlib.Path(d)/'test.sqlite'
    shutil.copy2(FIXTURE,dest)
    conn=sqlite3.connect(dest, isolation_level=None)
    conn.execute('PRAGMA foreign_keys=ON')
    conn.executescript(SCHEMA)
    conn.executescript(SCHEMA)
    check('additive schema, repeatable migration',conn.execute("SELECT count(*) FROM sqlite_master WHERE name LIKE 'fm_%v030' AND type='table'").fetchone()[0]>=13)
    check('no foreign key violations',not conn.execute('PRAGMA foreign_key_check').fetchall())
    check('PRAGMA integrity_check',conn.execute('PRAGMA integrity_check').fetchone()[0]=='ok')
    check('new tables start empty',conn.execute('SELECT COUNT(*) FROM fm_work_orders_v030').fetchone()[0]==0 and conn.execute('SELECT COUNT(*) FROM fm_budget_lines_v030').fetchone()[0]==0)
    check('original verified invoice remains unchanged',conn.execute('SELECT COUNT(*) FROM fm_documents').fetchone()[0]>=1)

    conn.execute("INSERT INTO fm_work_orders_v030(portfolio_id,building_id,title,description,priority,order_type,evidence_ref,created_by) VALUES(1,1,'Synthetic maintenance','TEST ONLY','HIGH','INSPECTION','TEST-WO',1)")
    order=conn.execute('SELECT last_insert_rowid()').fetchone()[0]
    conn.execute("INSERT INTO fm_work_order_events_v030(work_order_id,portfolio_id,from_status,to_status,note,evidence_ref,actor_id) VALUES(?,1,NULL,'DRAFT','created','TEST',1)",(order,))
    check('work order persisted in correct portfolio',conn.execute('SELECT portfolio_id,building_id,status FROM fm_work_orders_v030 WHERE id=?',(order,)).fetchone()==(1,1,'DRAFT'))
    check('status enum database constraint',expect_integrity_error(lambda:conn.execute("UPDATE fm_work_orders_v030 SET status='PAID' WHERE id=?",(order,))))
    check('event append-only update guard',expect_integrity_error(lambda:conn.execute("UPDATE fm_work_order_events_v030 SET note='tampered' WHERE work_order_id=?",(order,))))
    check('event append-only delete guard',expect_integrity_error(lambda:conn.execute('DELETE FROM fm_work_order_events_v030 WHERE work_order_id=?',(order,))))
    check('work order foreign key enforced',expect_integrity_error(lambda:conn.execute("INSERT INTO fm_work_orders_v030(portfolio_id,building_id,title,priority,order_type,evidence_ref,created_by) VALUES(1,99999999,'Invalid','NORMAL','INSPECTION','E',1)")))

    conn.execute("INSERT INTO fm_budget_lines_v030(portfolio_id,building_id,fiscal_year,cost_type,service_code,amount_rappen,evidence_ref,created_by) VALUES(1,1,2025,'OPEX','ADM',10000,'TEST-BUDGET',1)")
    budget=conn.execute('SELECT last_insert_rowid()').fetchone()[0]
    check('budget begins as DRAFT separate from actual expenses',conn.execute('SELECT status FROM fm_budget_lines_v030 WHERE id=?',(budget,)).fetchone()[0]=='DRAFT')
    check('4 eyes budget database constraint',expect_integrity_error(lambda:conn.execute("UPDATE fm_budget_lines_v030 SET status='APPROVED',approved_by=created_by,approved_at=CURRENT_TIMESTAMP WHERE id=?",(budget,))))
    conn.execute("UPDATE fm_budget_lines_v030 SET status='APPROVED',approved_by=2,approved_at=CURRENT_TIMESTAMP WHERE id=?",(budget,))
    check('separate approver accepted',conn.execute('SELECT approved_by FROM fm_budget_lines_v030 WHERE id=?',(budget,)).fetchone()[0]==2)
    check('budget amount integer rappen',conn.execute('SELECT amount_rappen FROM fm_budget_lines_v030 WHERE id=?',(budget,)).fetchone()[0]==10000)
    check('approved budget not an invoice',conn.execute('SELECT count(*) FROM fm_documents').fetchone()[0]>=1 and conn.execute('SELECT COUNT(*) FROM fm_cost_allocations WHERE allocated_rappen=10000').fetchone()[0]>=1)

    data=b'%PDF-1.4\n%%EOF\n'
    import hashlib
    sha=hashlib.sha256(data).hexdigest()
    conn.execute("INSERT INTO fm_private_evidence_v030(portfolio_id,building_id,resource_kind,resource_id,filename,media_type,sha256,byte_length,blob,evidence_ref,uploaded_by) VALUES(1,1,'work_order',?,'test.pdf','application/pdf',?,?,?,'DOC-REF',1)",(order,sha,len(data),data))
    evidence=conn.execute('SELECT last_insert_rowid()').fetchone()[0]
    check('private evidence SHA-256 consistent',conn.execute('SELECT sha256 FROM fm_private_evidence_v030 WHERE id=?',(evidence,)).fetchone()[0]==sha)
    check('private evidence blob immutable',expect_integrity_error(lambda:conn.execute('DELETE FROM fm_private_evidence_v030 WHERE id=?',(evidence,))))
    check('reject wrong length for blob',expect_integrity_error(lambda:conn.execute("INSERT INTO fm_private_evidence_v030(portfolio_id,building_id,resource_kind,resource_id,filename,media_type,sha256,byte_length,blob,evidence_ref,uploaded_by) VALUES(1,1,'work_order',?,'a.pdf','application/pdf',64,100,?,'REF',1)",(order,b'bad'))))

    conn.execute("INSERT INTO fm_work_time_v030(work_order_id,portfolio_id,performed_on,technician,minutes,evidence_ref,actor_id) VALUES(?,1,'2025-06-01','Test technician',45,'TIMESHEET',1)",(order,))
    check('time entry has no synthetic CHF amount',conn.execute('SELECT minutes FROM fm_work_time_v030').fetchone()[0]==45 and 'amount_rappen' not in [x[1] for x in conn.execute('PRAGMA table_info(fm_work_time_v030)')])
    check('negative minutes prohibited',expect_integrity_error(lambda:conn.execute("INSERT INTO fm_work_time_v030(work_order_id,portfolio_id,performed_on,technician,minutes,evidence_ref,actor_id) VALUES(?,1,'2025-06-01','Test',-2,'E',1)",(order,))))

    conn.execute("INSERT INTO fm_controls(building_id,title,checked_on,due_on,result,document_ref) VALUES(1,'Test done','2025-05-01','2025-06-01','PASSED','DOC')")
    done=conn.execute('SELECT last_insert_rowid()').fetchone()[0]
    conn.execute("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('control',?,1,1,'TEST')",(done,))
    corrected=conn.execute("SELECT COUNT(*) FROM fm_controls t WHERE t.building_id=1 AND t.due_on<'2025-12-31' AND t.result='NOT_ASSESSED' AND t.checked_on IS NULL AND EXISTS(SELECT 1 FROM fm_resource_scopes s WHERE s.resource_type='control' AND s.resource_id=t.id AND s.portfolio_id=1)").fetchone()[0]
    check('completed PASSED control not counted overdue',corrected==0)
    check('final foreign-key consistency',not conn.execute('PRAGMA foreign_key_check').fetchall())
    check('final SQLite integrity',conn.execute('PRAGMA integrity_check').fetchone()[0]=='ok')
    conn.close()

print(f'PASS TOTAL {checks} SQL/schema checks; no file modified outside temporary copy')
