PRAGMA foreign_keys=ON;
CREATE TABLE IF NOT EXISTS buildings (
  id INTEGER PRIMARY KEY,
  egid INTEGER UNIQUE CHECK(egid IS NULL OR egid > 0),
  name TEXT NOT NULL DEFAULT '',
  municipality TEXT NOT NULL DEFAULT '',
  canton TEXT NOT NULL DEFAULT '',
  construction_year INTEGER CHECK(construction_year IS NULL OR construction_year BETWEEN 1700 AND 2200),
  footprint_m2 REAL CHECK(footprint_m2 IS NULL OR footprint_m2 >= 0),
  lv95_e REAL CHECK(lv95_e IS NULL OR lv95_e BETWEEN 2400000 AND 2900000),
  lv95_n REAL CHECK(lv95_n IS NULL OR lv95_n BETWEEN 1000000 AND 1400000),
  lat REAL CHECK(lat IS NULL OR lat BETWEEN 45 AND 48),
  lon REAL CHECK(lon IS NULL OR lon BETWEEN 5 AND 12),
  source TEXT NOT NULL CHECK(source IN ('REA','manual')),
  source_imported_at TEXT,
  created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
  updated_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE INDEX IF NOT EXISTS idx_buildings_location ON buildings(lat,lon);
CREATE INDEX IF NOT EXISTS idx_buildings_canton ON buildings(canton);
CREATE TABLE IF NOT EXISTS services (
  code TEXT PRIMARY KEY,
  name TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS expenses (
  id INTEGER PRIMARY KEY,
  building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
  service_code TEXT NOT NULL REFERENCES services(code),
  incurred_on TEXT NOT NULL CHECK(incurred_on GLOB '????-??-??'),
  amount_rappen INTEGER NOT NULL CHECK(amount_rappen >= 0),
  supplier TEXT NOT NULL CHECK(length(trim(supplier)) > 0),
  invoice_ref TEXT NOT NULL CHECK(length(trim(invoice_ref)) > 0),
  invoice_line INTEGER NOT NULL DEFAULT 1 CHECK(invoice_line > 0),
  description TEXT NOT NULL DEFAULT '',
  source_file TEXT,
  created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
  UNIQUE (building_id, supplier, invoice_ref, invoice_line)
);
CREATE INDEX IF NOT EXISTS idx_expenses_building_date ON expenses(building_id, incurred_on);
CREATE TABLE IF NOT EXISTS assets (
  id INTEGER PRIMARY KEY,
  building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
  parent_asset_id INTEGER REFERENCES assets(id),
  name TEXT NOT NULL,
  eccc_e_code TEXT,
  condition_grade INTEGER CHECK(condition_grade BETWEEN 1 AND 5),
  inspected_on TEXT,
  evidence_ref TEXT,
  CHECK(parent_asset_id IS NULL OR parent_asset_id <> id)
);
CREATE TABLE IF NOT EXISTS energy_readings (
  id INTEGER PRIMARY KEY,
  building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
  vector TEXT NOT NULL CHECK(vector IN ('electricity','heat','water','gas','oil','other')),
  period_start TEXT NOT NULL,
  period_end TEXT NOT NULL,
  quantity REAL NOT NULL CHECK(quantity >= 0),
  unit TEXT NOT NULL,
  document_ref TEXT NOT NULL,
  CHECK(period_end >= period_start)
);
CREATE TABLE IF NOT EXISTS renewals_fund_snapshots (
  id INTEGER PRIMARY KEY,
  building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
  as_of TEXT NOT NULL,
  balance_rappen INTEGER NOT NULL,
  document_ref TEXT NOT NULL,
  UNIQUE (building_id, as_of)
);
CREATE TABLE IF NOT EXISTS import_log (
  id INTEGER PRIMARY KEY,
  dataset_name TEXT NOT NULL,
  source_path TEXT NOT NULL,
  imported_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
  inserted_or_updated INTEGER NOT NULL DEFAULT 0,
  skipped INTEGER NOT NULL DEFAULT 0,
  note TEXT NOT NULL DEFAULT ''
);
INSERT OR IGNORE INTO services(code,name) VALUES
 ('ADM','Amministrazione e gestione'),
 ('PUL','Pulizia e igiene'),
 ('CUS','Custodia e portineria'),
 ('RISC','Riscaldamento e climatizzazione'),
 ('ACQ','Acqua e sanitari'),
 ('ELE','Elettricità e illuminazione'),
 ('ASC','Ascensori e automazioni'),
 ('SIC','Sicurezza e protezione'),
 ('EXT','Aree esterne'),
 ('RIF','Rifiuti e ambiente'),
 ('EDI','Conservazione edilizia'),
 ('DIG','Servizi digitali');
