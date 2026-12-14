-- SwissFM Geo C# v0.3.0, additive and empty: NO fake invoices, costs or inspections.
-- Private management DB only. Never execute against the REA GeoPackage.
PRAGMA foreign_keys=ON;
CREATE TABLE IF NOT EXISTS fm_suppliers_v030 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
 name TEXT NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND 180),
 identifier TEXT NOT NULL DEFAULT '', contact TEXT NOT NULL DEFAULT '',
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 UNIQUE(portfolio_id,name,identifier)
);
CREATE INDEX IF NOT EXISTS idx_fm_suppliers_v030 ON fm_suppliers_v030(portfolio_id,name);

CREATE TABLE IF NOT EXISTS fm_asset_specs_v030 (
 asset_id INTEGER PRIMARY KEY REFERENCES assets(id) ON DELETE RESTRICT,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 manufacturer TEXT NOT NULL DEFAULT '', model TEXT NOT NULL DEFAULT '', serial_no TEXT NOT NULL DEFAULT '',
 location TEXT NOT NULL DEFAULT '', installed_on TEXT, warranty_until TEXT,
 criticality TEXT NOT NULL DEFAULT 'UNASSESSED' CHECK(criticality IN ('UNASSESSED','LOW','MEDIUM','HIGH','CRITICAL')),
 parent_asset_id INTEGER REFERENCES assets(id) ON DELETE RESTRICT,
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 CHECK(installed_on IS NULL OR installed_on GLOB '????-??-??'),
 CHECK(warranty_until IS NULL OR warranty_until GLOB '????-??-??')
);
CREATE TABLE IF NOT EXISTS fm_asset_spec_events_v030 (
 id INTEGER PRIMARY KEY,
 asset_id INTEGER NOT NULL REFERENCES assets(id),portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 snapshot_json TEXT NOT NULL CHECK(length(snapshot_json)>0),
 action TEXT NOT NULL CHECK(action IN ('CREATE','REVISE')),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 actor_id INTEGER NOT NULL REFERENCES fm_users(id),at_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);

CREATE TABLE IF NOT EXISTS fm_maintenance_plans_v030 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 building_id INTEGER NOT NULL REFERENCES buildings(id),
 asset_id INTEGER REFERENCES assets(id),
 title TEXT NOT NULL CHECK(length(trim(title)) BETWEEN 1 AND 200),
 interval_months INTEGER NOT NULL CHECK(interval_months BETWEEN 1 AND 120),
 next_due_on TEXT NOT NULL CHECK(next_due_on GLOB '????-??-??'),
 status TEXT NOT NULL DEFAULT 'ACTIVE' CHECK(status IN ('ACTIVE','SUSPENDED','CLOSED')),
 standard_ref TEXT NOT NULL DEFAULT '',evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE INDEX IF NOT EXISTS idx_fm_plans_due_v030 ON fm_maintenance_plans_v030(portfolio_id,status,next_due_on);

CREATE TABLE IF NOT EXISTS fm_work_orders_v030 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 building_id INTEGER NOT NULL REFERENCES buildings(id),
 asset_id INTEGER REFERENCES assets(id),
 maintenance_plan_id INTEGER REFERENCES fm_maintenance_plans_v030(id),
 title TEXT NOT NULL CHECK(length(trim(title)) BETWEEN 1 AND 200),
 description TEXT NOT NULL DEFAULT '',
 priority TEXT NOT NULL CHECK(priority IN ('LOW','NORMAL','HIGH','URGENT')),
 order_type TEXT NOT NULL CHECK(order_type IN ('PREVENTIVE','CORRECTIVE','INSPECTION')),
 status TEXT NOT NULL DEFAULT 'DRAFT' CHECK(status IN ('DRAFT','OPEN','ASSIGNED','IN_PROGRESS','DONE','CLOSED','CANCELLED')),
 due_on TEXT,assignee TEXT NOT NULL DEFAULT '',
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),closed_by INTEGER REFERENCES fm_users(id),
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,updated_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 CHECK(due_on IS NULL OR due_on GLOB '????-??-??')
);
CREATE INDEX IF NOT EXISTS idx_fm_orders_portfolio_v030 ON fm_work_orders_v030(portfolio_id,status,due_on,building_id);
CREATE TABLE IF NOT EXISTS fm_work_order_events_v030 (
 id INTEGER PRIMARY KEY,
 work_order_id INTEGER NOT NULL REFERENCES fm_work_orders_v030(id),
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 from_status TEXT, to_status TEXT NOT NULL,
 note TEXT NOT NULL CHECK(length(trim(note))>0),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 actor_id INTEGER NOT NULL REFERENCES fm_users(id),
 at_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE INDEX IF NOT EXISTS idx_fm_wo_events_v030 ON fm_work_order_events_v030(work_order_id,id);
CREATE TRIGGER IF NOT EXISTS fm_wo_events_no_update_v030 BEFORE UPDATE ON fm_work_order_events_v030 BEGIN SELECT RAISE(ABORT,'append-only work order events'); END;
CREATE TRIGGER IF NOT EXISTS fm_wo_events_no_delete_v030 BEFORE DELETE ON fm_work_order_events_v030 BEGIN SELECT RAISE(ABORT,'append-only work order events'); END;

CREATE TABLE IF NOT EXISTS fm_contract_terms_v030 (
 contract_id INTEGER PRIMARY KEY REFERENCES fm_contracts(id) ON DELETE RESTRICT,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 supplier_id INTEGER REFERENCES fm_suppliers_v030(id),
 recurring_amount_rappen INTEGER,
 billing_period TEXT NOT NULL DEFAULT 'UNSPECIFIED' CHECK(billing_period IN ('UNSPECIFIED','MONTH','QUARTER','YEAR','ONE_TIME')),
 notice_days INTEGER CHECK(notice_days BETWEEN 0 AND 3650),
 renewal_type TEXT NOT NULL DEFAULT 'UNKNOWN' CHECK(renewal_type IN ('UNKNOWN','AUTOMATIC','MANUAL','NO_RENEWAL')),
 sla_ref TEXT NOT NULL DEFAULT '',evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 CHECK(recurring_amount_rappen IS NULL OR recurring_amount_rappen >= 0)
);
CREATE TABLE IF NOT EXISTS fm_contract_term_events_v030 (
 id INTEGER PRIMARY KEY,contract_id INTEGER NOT NULL REFERENCES fm_contracts(id),
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),snapshot_json TEXT NOT NULL,
 actor_id INTEGER NOT NULL REFERENCES fm_users(id),evidence_ref TEXT NOT NULL,
 at_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE TRIGGER IF NOT EXISTS fm_contract_events_no_update_v030 BEFORE UPDATE ON fm_contract_term_events_v030 BEGIN SELECT RAISE(ABORT,'append-only contract events'); END;
CREATE TRIGGER IF NOT EXISTS fm_contract_events_no_delete_v030 BEFORE DELETE ON fm_contract_term_events_v030 BEGIN SELECT RAISE(ABORT,'append-only contract events'); END;

-- Files are downloaded as ATTACHMENT only, never from a static/public directory.
-- Bound at SQL layer by portfolio; service verifies the referenced business object's ownership.
CREATE TABLE IF NOT EXISTS fm_private_evidence_v030 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 building_id INTEGER NOT NULL REFERENCES buildings(id),
 resource_kind TEXT NOT NULL CHECK(resource_kind IN ('asset','contract','control','invoice','work_order')),
 resource_id INTEGER NOT NULL CHECK(resource_id>0),
 filename TEXT NOT NULL CHECK(length(trim(filename)) BETWEEN 1 AND 120),
 media_type TEXT NOT NULL CHECK(media_type IN ('application/pdf','image/png','image/jpeg')),
 sha256 TEXT NOT NULL CHECK(length(sha256)=64),
 byte_length INTEGER NOT NULL CHECK(byte_length BETWEEN 1 AND 524288),
 blob BLOB NOT NULL,
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 uploaded_by INTEGER NOT NULL REFERENCES fm_users(id),created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 CHECK(length(blob)=byte_length)
);
CREATE INDEX IF NOT EXISTS idx_fm_evidence_v030 ON fm_private_evidence_v030(portfolio_id,resource_kind,resource_id);
CREATE TRIGGER IF NOT EXISTS fm_evidence_no_update_v030 BEFORE UPDATE ON fm_private_evidence_v030 BEGIN SELECT RAISE(ABORT,'immutable evidence'); END;
CREATE TRIGGER IF NOT EXISTS fm_evidence_no_delete_v030 BEFORE DELETE ON fm_private_evidence_v030 BEGIN SELECT RAISE(ABORT,'immutable evidence'); END;

-- Explicit reference readings. Never overwrite the existing period-consumption source.
CREATE TABLE IF NOT EXISTS fm_meter_indexes_v030 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 meter_id INTEGER NOT NULL REFERENCES fm_meters(id),
 observed_on TEXT NOT NULL CHECK(observed_on GLOB '????-??-??'),
 index_milli INTEGER NOT NULL CHECK(index_milli BETWEEN 0 AND 9000000000000000),
 reset_documented INTEGER NOT NULL DEFAULT 0 CHECK(reset_documented IN (0,1)),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 recorded_by INTEGER NOT NULL REFERENCES fm_users(id),created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 UNIQUE(meter_id,observed_on)
);

-- Approved budgets remain separate from verified accounting entries. Amounts in Swiss rappen.
CREATE TABLE IF NOT EXISTS fm_budget_lines_v030 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 building_id INTEGER REFERENCES buildings(id),
 fiscal_year INTEGER NOT NULL CHECK(fiscal_year BETWEEN 2000 AND 2200),
 cost_type TEXT NOT NULL CHECK(cost_type IN ('OPEX','CAPEX')),
 service_code TEXT REFERENCES services(code),
 amount_rappen INTEGER NOT NULL CHECK(amount_rappen>=0),
 status TEXT NOT NULL DEFAULT 'DRAFT' CHECK(status IN ('DRAFT','APPROVED')),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),
 approved_by INTEGER REFERENCES fm_users(id),
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,approved_at TEXT,
 CHECK(status='DRAFT' OR (approved_by IS NOT NULL AND approved_by<>created_by AND approved_at IS NOT NULL))
);
CREATE INDEX IF NOT EXISTS idx_fm_budget_v030 ON fm_budget_lines_v030(portfolio_id,fiscal_year,status);
CREATE TABLE IF NOT EXISTS fm_budget_events_v030 (
 id INTEGER PRIMARY KEY,budget_id INTEGER NOT NULL REFERENCES fm_budget_lines_v030(id),
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),action TEXT NOT NULL,
 actor_id INTEGER NOT NULL REFERENCES fm_users(id),evidence_ref TEXT NOT NULL,
 at_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE TRIGGER IF NOT EXISTS fm_budget_events_no_update_v030 BEFORE UPDATE ON fm_budget_events_v030 BEGIN SELECT RAISE(ABORT,'append-only budget events'); END;
CREATE TRIGGER IF NOT EXISTS fm_budget_events_no_delete_v030 BEFORE DELETE ON fm_budget_events_v030 BEGIN SELECT RAISE(ABORT,'append-only budget events'); END;

CREATE TABLE IF NOT EXISTS fm_activity_log_v030 (
 id INTEGER PRIMARY KEY,portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 resource_type TEXT NOT NULL,resource_id INTEGER NOT NULL,actor_id INTEGER NOT NULL REFERENCES fm_users(id),
 operation TEXT NOT NULL,evidence_ref TEXT NOT NULL,
 occurred_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE INDEX IF NOT EXISTS idx_fm_activity_v030 ON fm_activity_log_v030(portfolio_id,occurred_at,id);
CREATE TRIGGER IF NOT EXISTS fm_activity_no_update_v030 BEFORE UPDATE ON fm_activity_log_v030 BEGIN SELECT RAISE(ABORT,'append-only audit'); END;
CREATE TRIGGER IF NOT EXISTS fm_activity_no_delete_v030 BEFORE DELETE ON fm_activity_log_v030 BEGIN SELECT RAISE(ABORT,'append-only audit'); END;

-- Execution evidence, never inferred from accounting invoices and never interpreted as CHF costs.
CREATE TABLE IF NOT EXISTS fm_work_time_v030 (
 id INTEGER PRIMARY KEY,work_order_id INTEGER NOT NULL REFERENCES fm_work_orders_v030(id),
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 performed_on TEXT NOT NULL CHECK(performed_on GLOB '????-??-??'),
 technician TEXT NOT NULL CHECK(length(trim(technician)) BETWEEN 1 AND 160),
 minutes INTEGER NOT NULL CHECK(minutes BETWEEN 1 AND 1440),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 actor_id INTEGER NOT NULL REFERENCES fm_users(id),created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE TABLE IF NOT EXISTS fm_work_material_v030 (
 id INTEGER PRIMARY KEY,work_order_id INTEGER NOT NULL REFERENCES fm_work_orders_v030(id),
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 material_name TEXT NOT NULL CHECK(length(trim(material_name)) BETWEEN 1 AND 180),
 quantity_milli INTEGER NOT NULL CHECK(quantity_milli BETWEEN 1 AND 1000000000000),
 unit TEXT NOT NULL CHECK(unit IN ('pcs','m','m2','m3','L','kg')),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 actor_id INTEGER NOT NULL REFERENCES fm_users(id),created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE TRIGGER IF NOT EXISTS fm_time_no_update_v030 BEFORE UPDATE ON fm_work_time_v030 BEGIN SELECT RAISE(ABORT,'immutable time entries'); END;
CREATE TRIGGER IF NOT EXISTS fm_time_no_delete_v030 BEFORE DELETE ON fm_work_time_v030 BEGIN SELECT RAISE(ABORT,'immutable time entries'); END;
CREATE TRIGGER IF NOT EXISTS fm_material_no_update_v030 BEFORE UPDATE ON fm_work_material_v030 BEGIN SELECT RAISE(ABORT,'immutable materials'); END;
CREATE TRIGGER IF NOT EXISTS fm_material_no_delete_v030 BEFORE DELETE ON fm_work_material_v030 BEGIN SELECT RAISE(ABORT,'immutable materials'); END;

CREATE TABLE IF NOT EXISTS fm_plan_events_v030 (
 id INTEGER PRIMARY KEY,
 plan_id INTEGER NOT NULL REFERENCES fm_maintenance_plans_v030(id),
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 action TEXT NOT NULL CHECK(action IN ('ADVANCE','SUSPEND','RESUME','CLOSE')),
 work_order_id INTEGER REFERENCES fm_work_orders_v030(id),
 old_due_on TEXT NOT NULL,new_due_on TEXT NOT NULL,
 old_status TEXT NOT NULL,new_status TEXT NOT NULL,
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 actor_id INTEGER NOT NULL REFERENCES fm_users(id),created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE UNIQUE INDEX IF NOT EXISTS idx_fm_plan_order_unique_v030 ON fm_plan_events_v030(plan_id,work_order_id) WHERE work_order_id IS NOT NULL;
CREATE TRIGGER IF NOT EXISTS fm_plan_events_no_update_v030 BEFORE UPDATE ON fm_plan_events_v030 BEGIN SELECT RAISE(ABORT,'append-only plan events'); END;
CREATE TRIGGER IF NOT EXISTS fm_plan_events_no_delete_v030 BEFORE DELETE ON fm_plan_events_v030 BEGIN SELECT RAISE(ABORT,'append-only plan events'); END;
