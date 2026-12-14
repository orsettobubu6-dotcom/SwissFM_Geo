-- Estensione separata dal modello REA: servizi, contratti e controlli documentati.
PRAGMA foreign_keys=ON;
CREATE TABLE IF NOT EXISTS fm_contracts (
 id INTEGER PRIMARY KEY,
 building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
 service_code TEXT NOT NULL REFERENCES services(code),
 provider TEXT NOT NULL CHECK(length(trim(provider))>0),
 contract_ref TEXT NOT NULL CHECK(length(trim(contract_ref))>0),
 valid_from TEXT NOT NULL CHECK(valid_from GLOB '????-??-??'),
 valid_to TEXT CHECK(valid_to IS NULL OR valid_to GLOB '????-??-??'),
 document_ref TEXT NOT NULL CHECK(length(trim(document_ref))>0),
 notes TEXT NOT NULL DEFAULT '',
 CHECK(valid_to IS NULL OR valid_to >= valid_from),
 UNIQUE(building_id,provider,contract_ref)
);
CREATE INDEX IF NOT EXISTS idx_contracts_building ON fm_contracts(building_id,valid_from,valid_to);
CREATE TABLE IF NOT EXISTS fm_controls (
 id INTEGER PRIMARY KEY,
 building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
 asset_id INTEGER REFERENCES assets(id) ON DELETE RESTRICT,
 title TEXT NOT NULL CHECK(length(trim(title))>0),
 standard_ref TEXT NOT NULL DEFAULT '',
 checked_on TEXT CHECK(checked_on IS NULL OR checked_on GLOB '????-??-??'),
 due_on TEXT CHECK(due_on IS NULL OR due_on GLOB '????-??-??'),
 result TEXT NOT NULL CHECK(result IN ('NOT_ASSESSED','PASSED','ISSUES_RECORDED')),
 document_ref TEXT NOT NULL CHECK(length(trim(document_ref))>0),
 notes TEXT NOT NULL DEFAULT '',
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE INDEX IF NOT EXISTS idx_controls_building ON fm_controls(building_id, due_on);
CREATE TABLE IF NOT EXISTS fm_journal (
 id INTEGER PRIMARY KEY,
 action TEXT NOT NULL,
 entity TEXT NOT NULL,
 entity_id INTEGER NOT NULL,
 detail TEXT NOT NULL DEFAULT '',
 performed_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
-- Le attestazioni sono registrate localmente. Non costituiscono revisione esterna o firma digitale.
