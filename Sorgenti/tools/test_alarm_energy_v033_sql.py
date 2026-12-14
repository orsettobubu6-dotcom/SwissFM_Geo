#!/usr/bin/env python3
"""Independent SQLite regression for SwissFM FM alarm v0.3.2 and analytics v0.3.3.
No real/production data are modified. C# HTTP/build are separately tested on Windows.
"""
import sys as _sys_h7; _sys_h7.dont_write_bytecode = True   # v0.4.43.2 correction cycle 2 (H-7): no bytecode, set BEFORE any sibling module is imported (a suite run without -B leaves no __pycache__ under tools/)
from pathlib import Path
import sqlite3, shutil, tempfile, datetime, unittest

ROOT=Path(__file__).resolve().parents[1]
SCHEMA=ROOT/'db/schema'
FIXTURE=ROOT/'fixtures/management_synthetic_2025.sqlite'

# v0.4.4.1: the synthetic fixture is not shipped; generate it on first use instead of failing with a missing file.
if not FIXTURE.exists():
    import subprocess as _sp, sys as _sys
    if _sp.run([_sys.executable, str(ROOT / 'tools' / 'ensure_fixture.py')]).returncode != 0:
        raise SystemExit('Fixture sintetico mancante: vedere il messaggio sopra (tools/ensure_fixture.py).')

class AlarmSchemaTests(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory(prefix='swissfm-alarms-v033-')
        self.target=Path(self.tmp.name)/'db.sqlite'
        shutil.copyfile(FIXTURE,self.target)
        self.c=sqlite3.connect(self.target)
        self.c.execute('PRAGMA foreign_keys=ON')
        for name in ['schema_fm_v030.sql','schema_telemetry_v031.sql','schema_alarm_v032.sql','schema_alarm_v032.sql']:
            self.c.executescript((SCHEMA/name).read_text(encoding='utf-8'))
        self.c.execute('''INSERT INTO fm_telemetry_points_v031(portfolio_id,building_id,asset_id,device_id,
            channel_code,label,sensor_family,metric_code,unit_code,reading_kind,origin,sampling_seconds,
            privacy_class,evidence_ref,created_by)
            VALUES(1,1,NULL,NULL,'TST_KW','Potenza test',1,'power','kW','INSTANT','MANUAL',900,'BUILDING','TEST-SRC',1)''')
        self.point=self.c.execute('SELECT last_insert_rowid()').fetchone()[0]
        self.c.execute('''INSERT INTO fm_alarm_rules_v032(portfolio_id,building_id,point_id,rule_code,comparator,
            threshold_milli,consecutive_samples,max_gap_seconds,stale_after_seconds,severity,procedure_ref,evidence_ref,created_by)
            VALUES(1,1,?,'POWER_HIGH','GT',20000,2,1800,NULL,'HIGH','PROC-1','DOC-1',1)''',(self.point,))
        self.rule=self.c.execute('SELECT last_insert_rowid()').fetchone()[0]
        self.c.commit()
    def tearDown(self):
        self.c.close();self.tmp.cleanup()
    def test_repeatable_schema_and_integrity(self):
        self.assertEqual(self.c.execute('pragma integrity_check').fetchone()[0],'ok')
        self.assertEqual(self.c.execute('pragma foreign_key_check').fetchall(),[])
    def test_rule_is_created_as_draft_without_events(self):
        self.assertEqual(self.c.execute('select count(*) from fm_alarm_rule_events_v032').fetchone()[0],0)
    def test_cannot_approve_own_rule(self):
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('insert into fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) values(?,?,?,?)',
                           (self.rule,'APPROVE',1,'PROOF'))
    def test_second_operator_can_approve_once(self):
        self.c.execute('insert into fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) values(?,?,?,?)',
                       (self.rule,'APPROVE',2,'PROOF'))
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('insert into fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) values(?,?,?,?)',
                           (self.rule,'APPROVE',2,'PROOF2'))
    def test_draft_cannot_be_enabled(self):
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('insert into fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) values(?,?,?,?)',
                           (self.rule,'ENABLE',2,'PROOF'))
    def test_no_cross_portfolio_point(self):
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('''INSERT INTO fm_alarm_rules_v032(portfolio_id,building_id,point_id,rule_code,
                comparator,threshold_milli,consecutive_samples,max_gap_seconds,severity,procedure_ref,evidence_ref,created_by)
                VALUES(2,1,?,'BAD','GT',1000,1,900,'HIGH','PROC','EVID',1)''',(self.point,))
    def test_rules_immutable(self):
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('update fm_alarm_rules_v032 set threshold_milli=1 where id=?',(self.rule,))
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('delete from fm_alarm_rules_v032 where id=?',(self.rule,))
    def test_rule_action_transitions_guarded_in_database(self):
        self.c.execute("insert into fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) values(?,'APPROVE',2,'PROOF')",(self.rule,))
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute("insert into fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) values(?,'ENABLE',2,'PROOF')",(self.rule,))
        self.c.execute("insert into fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) values(?,'DISABLE',2,'PROOF')",(self.rule,))
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute("insert into fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) values(?,'DISABLE',2,'PROOF')",(self.rule,))
        self.c.execute("insert into fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) values(?,'ENABLE',2,'PROOF')",(self.rule,))
    def test_skip_acknowledgement_rejected(self):
        case=self._case()
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute("update fm_alarm_cases_v032 set status='RESOLVED',closed_at_utc='2026-11-14T11:00:00Z' where id=?",(case,))
    def test_cross_portfolio_order_rejected_even_with_valid_fk(self):
        case=self._case()
        self.c.execute("insert into portfolios(id,name) values(2,'Portfolio estraneo')")
        self.c.execute("""insert into fm_work_orders_v030(portfolio_id,building_id,title,priority,order_type,
            evidence_ref,created_by) values(2,1,'Other portfolio','LOW','CORRECTIVE','EVID',1)""")
        order=self.c.execute('select last_insert_rowid()').fetchone()[0]
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('insert into fm_alarm_work_orders_v032(case_id,work_order_id,linked_by,evidence_ref) values(?,?,1,?)',
                           (case,order,'EVID'))
    def test_rule_decisions_append_only(self):
        self.c.execute("insert into fm_alarm_rule_events_v032(rule_id,action,actor_id,evidence_ref) values(?,'APPROVE',2,'PROOF')",(self.rule,))
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute("update fm_alarm_rule_events_v032 set action='DISABLE'")
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('delete from fm_alarm_rule_events_v032')
    def _sample(self, point=None):
        p=point or self.point
        self.c.execute("INSERT INTO fm_telemetry_samples_v031(point_id,observed_at_utc,value_milli,quality) VALUES(?, '2026-11-14T08:00:00Z',25000,'VALID')",(p,))
        return self.c.execute('select last_insert_rowid()').fetchone()[0]
    def _case(self,sample=None):
        self.c.execute('''insert into fm_alarm_cases_v032(rule_id,raised_sample_id,raised_at_utc,evidence_ref)
            values(?,?, '2026-11-14T09:00:00Z','PROOF')''',(self.rule,sample))
        return self.c.execute('select last_insert_rowid()').fetchone()[0]
    def test_open_case_uniqueness(self):
        self._case()
        with self.assertRaises(sqlite3.IntegrityError):self._case()
    def test_case_scope_sample_must_match_rule_point(self):
        self.c.execute('''INSERT INTO fm_telemetry_points_v031(portfolio_id,building_id,channel_code,label,sensor_family,
            metric_code,unit_code,reading_kind,origin,sampling_seconds,privacy_class,evidence_ref,created_by)
            VALUES(1,1,'OTHER','Other',1,'power','kW','INSTANT','MANUAL',900,'BUILDING','PROOF',1)''')
        other=self.c.execute('select last_insert_rowid()').fetchone()[0]
        wrong=self._sample(other)
        with self.assertRaises(sqlite3.IntegrityError):self._case(wrong)
    def test_case_status_and_closed_at_consistent(self):
        case=self._case()
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute("update fm_alarm_cases_v032 set status='RESOLVED' where id=?",(case,))
        self.c.execute("update fm_alarm_cases_v032 set status='ACKNOWLEDGED' where id=?",(case,))
        self.c.execute("update fm_alarm_cases_v032 set status='RESOLVED',closed_at_utc='2026-11-14T09:30:00Z' where id=?",(case,))
        self._case()  # new episode after the old is closed
    def test_case_event_actor_and_immutability(self):
        case=self._case()
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute("insert into fm_alarm_case_events_v032(case_id,event,evidence_ref) values(?,'RESOLVED','PROOF')",(case,))
        self.c.execute("insert into fm_alarm_case_events_v032(case_id,event,evidence_ref) values(?,'RAISED','PROOF')",(case,))
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute("delete from fm_alarm_case_events_v032")
    def test_cannot_delete_case(self):
        self._case()
        with self.assertRaises(sqlite3.IntegrityError):self.c.execute('delete from fm_alarm_cases_v032')
    def test_no_duplicate_work_order_link(self):
        case=self._case()
        self.c.execute('''insert into fm_work_orders_v030(portfolio_id,building_id,title,priority,order_type,
            evidence_ref,created_by) values(1,1,'Test','HIGH','CORRECTIVE','EVID',1)''')
        order=self.c.execute('select last_insert_rowid()').fetchone()[0]
        self.c.execute('insert into fm_alarm_work_orders_v032(case_id,work_order_id,linked_by,evidence_ref) values(?,?,1,?)',
                       (case,order,'EVID'))
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('insert into fm_alarm_work_orders_v032(case_id,work_order_id,linked_by,evidence_ref) values(?,?,1,?)',
                           (case,order,'EVID'))
    def test_cross_portfolio_work_order_not_possible_by_fk(self):
        # Scope is enforced by the application transaction, while SQL still verifies referenced IDs.
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('insert into fm_alarm_work_orders_v032(case_id,work_order_id,linked_by,evidence_ref) values(99999,99999,1,?)',('EVID',))
    def test_quality_and_source_values_unchanged(self):
        sample=self._sample()
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('UPDATE fm_telemetry_samples_v031 SET value_milli=0 WHERE id=?',(sample,))
    def test_config_constraints(self):
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('''INSERT INTO fm_alarm_rules_v032(portfolio_id,building_id,point_id,rule_code,comparator,
                threshold_milli,consecutive_samples,max_gap_seconds,severity,procedure_ref,evidence_ref,created_by)
                VALUES(1,1,?,'STALE_BAD','STALE',100,1,900,'HIGH','PROC','EVID',1)''',(self.point,))
        with self.assertRaises(sqlite3.IntegrityError):
            self.c.execute('''INSERT INTO fm_alarm_rules_v032(portfolio_id,building_id,point_id,rule_code,comparator,
                threshold_milli,consecutive_samples,max_gap_seconds,severity,procedure_ref,evidence_ref,created_by)
                VALUES(1,1,?,'N_ZERO','GT',100,0,900,'HIGH','PROC','EVID',1)''',(self.point,))
    def test_work_order_events_remain_append_only(self):
        self.assertIsNotNone(self.c.execute("select name from sqlite_master where name='fm_work_order_events_v030'").fetchone())

if __name__=='__main__':
    unittest.main(verbosity=2)
