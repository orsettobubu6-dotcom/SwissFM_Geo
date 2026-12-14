-- SwissFM Geo C# v0.3.2: alarm decision engine (ADD-ONLY, private management DB).
-- Legacy fm_telemetry_rules_v031 stays untouched/inactive: it has no operating evaluator.
-- Event history remains append-only; devices are NEVER actuated by these rules.
PRAGMA foreign_keys=ON;

CREATE TABLE IF NOT EXISTS fm_alarm_rules_v032 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
 building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
 point_id INTEGER NOT NULL REFERENCES fm_telemetry_points_v031(id) ON DELETE RESTRICT,
 rule_code TEXT NOT NULL CHECK(length(trim(rule_code)) BETWEEN 1 AND 100),
 comparator TEXT NOT NULL CHECK(comparator IN ('GT','GE','LT','LE','EQ','NE','STALE')),
 threshold_milli INTEGER,
 consecutive_samples INTEGER NOT NULL CHECK(consecutive_samples BETWEEN 1 AND 12),
 max_gap_seconds INTEGER NOT NULL CHECK(max_gap_seconds BETWEEN 60 AND 86400),
 stale_after_seconds INTEGER CHECK(stale_after_seconds IS NULL OR stale_after_seconds BETWEEN 60 AND 2592000),
 severity TEXT NOT NULL CHECK(severity IN ('INFO','WARNING','HIGH','CRITICAL')),
 procedure_ref TEXT NOT NULL CHECK(length(trim(procedure_ref)) BETWEEN 1 AND 240),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref)) BETWEEN 1 AND 240),
 created_by INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE RESTRICT,
 created_at_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now')),
 UNIQUE(portfolio_id,point_id,rule_code),
 CHECK((comparator='STALE' AND threshold_milli IS NULL AND stale_after_seconds IS NOT NULL AND consecutive_samples=1)
     OR (comparator<>'STALE' AND threshold_milli IS NOT NULL AND stale_after_seconds IS NULL))
);
CREATE INDEX IF NOT EXISTS idx_fm_alarm_rules_v032 ON fm_alarm_rules_v032(portfolio_id,building_id,point_id);
CREATE TRIGGER IF NOT EXISTS fm_alarm_rules_scope_v032 BEFORE INSERT ON fm_alarm_rules_v032 BEGIN
 SELECT CASE WHEN NOT EXISTS (SELECT 1 FROM fm_telemetry_points_v031 p
    WHERE p.id=NEW.point_id AND p.portfolio_id=NEW.portfolio_id AND p.building_id=NEW.building_id AND p.state='ACTIVE')
    THEN RAISE(ABORT,'point outside alarm scope or inactive') END;
END;
CREATE TRIGGER IF NOT EXISTS fm_alarm_rules_no_update_v032 BEFORE UPDATE ON fm_alarm_rules_v032 BEGIN
 SELECT RAISE(ABORT,'rules immutable; create a versioned rule'); END;
CREATE TRIGGER IF NOT EXISTS fm_alarm_rules_no_delete_v032 BEFORE DELETE ON fm_alarm_rules_v032 BEGIN
 SELECT RAISE(ABORT,'rules immutable'); END;

-- Effective status is the LAST event: DRAFT if none, ACTIVE if APPROVE/ENABLE, DISABLED if DISABLE.
-- APPROVE may be inserted only by a user other than creator; service checks portfolio permissions.
CREATE TABLE IF NOT EXISTS fm_alarm_rule_events_v032 (
 id INTEGER PRIMARY KEY,
 rule_id INTEGER NOT NULL REFERENCES fm_alarm_rules_v032(id) ON DELETE RESTRICT,
 action TEXT NOT NULL CHECK(action IN ('APPROVE','DISABLE','ENABLE')),
 actor_id INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE RESTRICT,
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref)) BETWEEN 1 AND 240),
 happened_at_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now'))
);
CREATE INDEX IF NOT EXISTS idx_fm_alarm_rule_events_v032 ON fm_alarm_rule_events_v032(rule_id,id DESC);
CREATE TRIGGER IF NOT EXISTS fm_alarm_rule_approval_guard_v032 BEFORE INSERT ON fm_alarm_rule_events_v032 BEGIN
 SELECT CASE WHEN NEW.action='APPROVE' AND NEW.actor_id=(SELECT created_by FROM fm_alarm_rules_v032 WHERE id=NEW.rule_id)
  THEN RAISE(ABORT,'four-eyes rule approval required') END;
 SELECT CASE WHEN NEW.action='APPROVE' AND EXISTS(SELECT 1 FROM fm_alarm_rule_events_v032 WHERE rule_id=NEW.rule_id AND action='APPROVE')
  THEN RAISE(ABORT,'rule already approved') END;
 SELECT CASE WHEN NEW.action IN ('ENABLE','DISABLE') AND NOT EXISTS(SELECT 1 FROM fm_alarm_rule_events_v032
   WHERE rule_id=NEW.rule_id AND action='APPROVE')
  THEN RAISE(ABORT,'unapproved rule cannot be activated or disabled') END;
 SELECT CASE WHEN NEW.action='DISABLE' AND COALESCE((SELECT action FROM fm_alarm_rule_events_v032
   WHERE rule_id=NEW.rule_id ORDER BY id DESC LIMIT 1),'DRAFT') NOT IN ('APPROVE','ENABLE')
   THEN RAISE(ABORT,'only active rule may be disabled') END;
 SELECT CASE WHEN NEW.action='ENABLE' AND COALESCE((SELECT action FROM fm_alarm_rule_events_v032
   WHERE rule_id=NEW.rule_id ORDER BY id DESC LIMIT 1),'DRAFT')<>'DISABLE'
   THEN RAISE(ABORT,'only disabled rule may be enabled') END;
END;
CREATE TRIGGER IF NOT EXISTS fm_alarm_rule_events_no_update_v032 BEFORE UPDATE ON fm_alarm_rule_events_v032 BEGIN
 SELECT RAISE(ABORT,'append-only rule decisions'); END;
CREATE TRIGGER IF NOT EXISTS fm_alarm_rule_events_no_delete_v032 BEFORE DELETE ON fm_alarm_rule_events_v032 BEGIN
 SELECT RAISE(ABORT,'append-only rule decisions'); END;

-- Processing state: transactional rising-edge detection prevents duplicate cases on repeated evaluations.
CREATE TABLE IF NOT EXISTS fm_alarm_runtime_v032 (
 rule_id INTEGER PRIMARY KEY REFERENCES fm_alarm_rules_v032(id) ON DELETE RESTRICT,
 last_sample_id INTEGER REFERENCES fm_telemetry_samples_v031(id) ON DELETE RESTRICT,
 active_signal INTEGER NOT NULL DEFAULT 0 CHECK(active_signal IN (0,1)),
 evaluated_at_utc TEXT NOT NULL CHECK(evaluated_at_utc GLOB '????-??-??T??:??:??Z'),
 last_outcome TEXT NOT NULL CHECK(last_outcome IN ('NORMAL','BREACH','INSUFFICIENT','STALE','NO_DATA','BAD_QUALITY','DISABLED'))
);

CREATE TABLE IF NOT EXISTS fm_alarm_cases_v032 (
 id INTEGER PRIMARY KEY,
 rule_id INTEGER NOT NULL REFERENCES fm_alarm_rules_v032(id) ON DELETE RESTRICT,
 raised_sample_id INTEGER REFERENCES fm_telemetry_samples_v031(id) ON DELETE RESTRICT,
 raised_at_utc TEXT NOT NULL CHECK(raised_at_utc GLOB '????-??-??T??:??:??Z'),
 status TEXT NOT NULL DEFAULT 'RAISED' CHECK(status IN ('RAISED','ACKNOWLEDGED','RESOLVED','FALSE_POSITIVE')),
 closed_at_utc TEXT CHECK(closed_at_utc IS NULL OR closed_at_utc GLOB '????-??-??T??:??:??Z'),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 CHECK((status IN ('RESOLVED','FALSE_POSITIVE'))=(closed_at_utc IS NOT NULL))
);
CREATE UNIQUE INDEX IF NOT EXISTS idx_fm_alarm_one_open_v032 ON fm_alarm_cases_v032(rule_id)
 WHERE status IN ('RAISED','ACKNOWLEDGED');
CREATE INDEX IF NOT EXISTS idx_fm_alarm_cases_v032 ON fm_alarm_cases_v032(rule_id,raised_at_utc DESC);
CREATE TRIGGER IF NOT EXISTS fm_alarm_case_sample_scope_v032 BEFORE INSERT ON fm_alarm_cases_v032 BEGIN
 SELECT CASE WHEN NEW.raised_sample_id IS NOT NULL AND NOT EXISTS(
  SELECT 1 FROM fm_alarm_rules_v032 r JOIN fm_telemetry_samples_v031 s ON s.point_id=r.point_id
  WHERE r.id=NEW.rule_id AND s.id=NEW.raised_sample_id)
 THEN RAISE(ABORT,'alarm source outside point') END;
END;
CREATE TRIGGER IF NOT EXISTS fm_alarm_case_status_guard_v032 BEFORE UPDATE OF status ON fm_alarm_cases_v032 BEGIN
 SELECT CASE WHEN NOT ((OLD.status='RAISED' AND NEW.status='ACKNOWLEDGED') OR
   (OLD.status='ACKNOWLEDGED' AND NEW.status IN ('RESOLVED','FALSE_POSITIVE')))
   THEN RAISE(ABORT,'alarm case transition invalid') END;
END;
CREATE TRIGGER IF NOT EXISTS fm_alarm_case_scope_immutable_v032 BEFORE UPDATE OF rule_id,raised_sample_id,raised_at_utc,evidence_ref ON fm_alarm_cases_v032 BEGIN
 SELECT RAISE(ABORT,'alarm case origin immutable'); END;
CREATE TRIGGER IF NOT EXISTS fm_alarm_cases_no_delete_v032 BEFORE DELETE ON fm_alarm_cases_v032 BEGIN
 SELECT RAISE(ABORT,'alarm case deletion prohibited'); END;

CREATE TABLE IF NOT EXISTS fm_alarm_case_events_v032 (
 id INTEGER PRIMARY KEY,
 case_id INTEGER NOT NULL REFERENCES fm_alarm_cases_v032(id) ON DELETE RESTRICT,
 event TEXT NOT NULL CHECK(event IN ('RAISED','ACKNOWLEDGED','RESOLVED','FALSE_POSITIVE','WORK_ORDER_LINKED')),
 actor_id INTEGER REFERENCES fm_users(id) ON DELETE RESTRICT,
 note TEXT NOT NULL DEFAULT '' CHECK(length(note)<=1000),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 at_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now')),
 CHECK((event='RAISED' AND actor_id IS NULL) OR (event<>'RAISED' AND actor_id IS NOT NULL))
);
CREATE INDEX IF NOT EXISTS idx_fm_alarm_case_events_v032 ON fm_alarm_case_events_v032(case_id,id);
CREATE TRIGGER IF NOT EXISTS fm_alarm_case_events_no_update_v032 BEFORE UPDATE ON fm_alarm_case_events_v032 BEGIN
 SELECT RAISE(ABORT,'append-only alarm events'); END;
CREATE TRIGGER IF NOT EXISTS fm_alarm_case_events_no_delete_v032 BEFORE DELETE ON fm_alarm_case_events_v032 BEGIN
 SELECT RAISE(ABORT,'append-only alarm events'); END;

CREATE TABLE IF NOT EXISTS fm_alarm_work_orders_v032 (
 case_id INTEGER PRIMARY KEY REFERENCES fm_alarm_cases_v032(id) ON DELETE RESTRICT,
 work_order_id INTEGER NOT NULL UNIQUE REFERENCES fm_work_orders_v030(id) ON DELETE RESTRICT,
 linked_by INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE RESTRICT,
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 created_at_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now'))
);
CREATE TRIGGER IF NOT EXISTS fm_alarm_wo_scope_guard_v032 BEFORE INSERT ON fm_alarm_work_orders_v032 BEGIN
 SELECT CASE WHEN NOT EXISTS (
   SELECT 1 FROM fm_alarm_cases_v032 ca JOIN fm_alarm_rules_v032 r ON r.id=ca.rule_id
   JOIN fm_work_orders_v030 wo ON wo.id=NEW.work_order_id
   WHERE ca.id=NEW.case_id AND wo.portfolio_id=r.portfolio_id AND wo.building_id=r.building_id
 ) THEN RAISE(ABORT,'work order outside alarm portfolio or building') END;
END;
CREATE TRIGGER IF NOT EXISTS fm_alarm_wo_no_update_v032 BEFORE UPDATE ON fm_alarm_work_orders_v032 BEGIN
 SELECT RAISE(ABORT,'alarm order links immutable'); END;
CREATE TRIGGER IF NOT EXISTS fm_alarm_wo_no_delete_v032 BEFORE DELETE ON fm_alarm_work_orders_v032 BEGIN
 SELECT RAISE(ABORT,'alarm order links immutable'); END;
