-- v0.8: provenienza e controlli espliciti, senza dati sintetici e senza valore economico stimato.
PRAGMA foreign_keys=ON;
CREATE TABLE IF NOT EXISTS fm_source_registry(
 id INTEGER PRIMARY KEY,
 source_code TEXT NOT NULL UNIQUE,
 publisher TEXT NOT NULL,
 source_url TEXT,
 dataset_version TEXT,
 retrieved_at TEXT,
 license_note TEXT,
 status TEXT NOT NULL CHECK(status IN ('REGISTERED','VERIFIED','UNAVAILABLE')),
 evidence_ref TEXT NOT NULL,
 updated_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE TABLE IF NOT EXISTS fm_data_quality_run(
 id INTEGER PRIMARY KEY,
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 check_name TEXT NOT NULL,
 scope TEXT NOT NULL,
 outcome TEXT NOT NULL CHECK(outcome IN ('PASS','FAIL','UNKNOWN')),
 source_ref TEXT NOT NULL,
 details TEXT NOT NULL DEFAULT ''
);
CREATE INDEX IF NOT EXISTS idx_quality_created ON fm_data_quality_run(created_at);
-- Fewer repeated lookups for portfolio filtering and aggregate drill-down.
CREATE INDEX IF NOT EXISTS idx_pb_building_portfolio ON portfolio_buildings(building_id,portfolio_id,valid_from,valid_to);
CREATE INDEX IF NOT EXISTS idx_fm_coverage_year ON fm_ledger_coverage(fiscal_year,portfolio_id,coverage_status);
CREATE INDEX IF NOT EXISTS idx_controls_due ON fm_controls(due_on,building_id);
CREATE INDEX IF NOT EXISTS idx_assets_state ON assets(building_id,condition_grade);
