-- SwissFM Geo v0.4: additive accounting integrity and tax provenance.
-- All amounts stored in integer centesimi (rappen). The application still uses
-- gross accounting costs; VAT recoverability is metadata, not silently deducted.
PRAGMA foreign_keys=ON;
CREATE TABLE IF NOT EXISTS fm_line_tax_details (
 line_id INTEGER PRIMARY KEY REFERENCES fm_document_lines(id) ON DELETE RESTRICT,
 vat_status TEXT NOT NULL CHECK(vat_status IN ('NOT_PROVIDED','DOCUMENTED','NOT_APPLICABLE')),
 net_rappen INTEGER,
 vat_rappen INTEGER,
 recoverability TEXT NOT NULL DEFAULT 'UNVERIFIED'
   CHECK(recoverability IN ('UNVERIFIED','NON_RECOVERABLE','RECOVERABLE','PARTIAL')),
 evidence_ref TEXT,
 CHECK((vat_status='NOT_PROVIDED' AND net_rappen IS NULL AND vat_rappen IS NULL)
    OR (vat_status IN ('DOCUMENTED','NOT_APPLICABLE') AND net_rappen IS NOT NULL
       AND vat_rappen IS NOT NULL AND length(trim(evidence_ref))>0)),
 CHECK(vat_status<>'NOT_APPLICABLE' OR vat_rappen=0)
);
CREATE TABLE IF NOT EXISTS fm_line_account_refs (
 line_id INTEGER PRIMARY KEY REFERENCES fm_document_lines(id) ON DELETE RESTRICT,
 source_system TEXT NOT NULL CHECK(length(trim(source_system))>0),
 account_code TEXT NOT NULL CHECK(length(trim(account_code))>0),
 mapping_evidence TEXT NOT NULL CHECK(length(trim(mapping_evidence))>0)
);
-- Snapshot is checked again every time a ledger is read. A new/modified row
-- cannot silently leave a previously attested annual total as COMPLETE.
CREATE TABLE IF NOT EXISTS fm_coverage_seals (
 portfolio_id INTEGER NOT NULL,
 building_id INTEGER NOT NULL,
 fiscal_year INTEGER NOT NULL,
 postings_sha256 TEXT NOT NULL CHECK(length(postings_sha256)=64),
 sealed_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 PRIMARY KEY(portfolio_id,building_id,fiscal_year),
 FOREIGN KEY(portfolio_id,building_id,fiscal_year)
   REFERENCES fm_ledger_coverage(portfolio_id,building_id,fiscal_year) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS fm_import_log (
 id INTEGER PRIMARY KEY,
 file_sha256 TEXT NOT NULL,
 source_system TEXT NOT NULL,
 source_evidence TEXT NOT NULL,
 document_count INTEGER NOT NULL CHECK(document_count>=0),
 imported_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 UNIQUE(file_sha256,source_system)
);
CREATE INDEX IF NOT EXISTS idx_fm_docs_supplier ON fm_documents(supplier,document_date);
CREATE INDEX IF NOT EXISTS idx_fm_allocation_line ON fm_cost_allocations(line_id,fiscal_year,building_id);

-- Enforce the normalized invoice identity at the database level, including concurrent writes.
CREATE UNIQUE INDEX IF NOT EXISTS idx_fm_doc_normalized_identity ON fm_documents (LOWER(TRIM(supplier)),LOWER(TRIM(document_ref)),document_type);

-- Actual metering, independent of legacy energy_readings. No estimated values.
CREATE TABLE IF NOT EXISTS fm_meters (
 id INTEGER PRIMARY KEY,
 building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
 meter_code TEXT NOT NULL CHECK(length(trim(meter_code))>0),
 vector TEXT NOT NULL CHECK(vector IN ('electricity','heat','water','gas','oil')),
 unit TEXT NOT NULL CHECK(unit IN ('kWh','m3','L')),
 source_ref TEXT NOT NULL CHECK(length(trim(source_ref))>0),
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 UNIQUE(building_id,meter_code)
);
CREATE TABLE IF NOT EXISTS fm_meter_consumption (
 id INTEGER PRIMARY KEY,
 meter_id INTEGER NOT NULL REFERENCES fm_meters(id) ON DELETE RESTRICT,
 period_start TEXT NOT NULL CHECK(period_start GLOB '????-??-??'),
 period_end TEXT NOT NULL CHECK(period_end GLOB '????-??-??'),
 quantity_milli INTEGER NOT NULL CHECK(quantity_milli BETWEEN 0 AND 9000000000000000),
 source_ref TEXT NOT NULL CHECK(length(trim(source_ref))>0),
 CHECK(period_end>=period_start),
 UNIQUE(meter_id,period_start,period_end)
);
CREATE INDEX IF NOT EXISTS idx_meters_building ON fm_meters(building_id);
CREATE INDEX IF NOT EXISTS idx_consumption_meter_period ON fm_meter_consumption(meter_id,period_start,period_end);

-- Older invoice rows had no VAT breakdown. Preserve uncertainty, not 0 CHF VAT.
INSERT OR IGNORE INTO fm_line_tax_details (line_id,vat_status)
  SELECT id,'NOT_PROVIDED' FROM fm_document_lines;
