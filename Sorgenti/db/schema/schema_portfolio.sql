-- SwissFM Geo v0.2 - ESTENSIONE ADDITIVA allo schema v0.1.
-- Non importa costi fittizi; non converte automaticamente expenses (legacy).
PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS portfolios (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL CHECK(length(trim(name)) > 0),
  created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);

CREATE TABLE IF NOT EXISTS portfolio_buildings (
  id INTEGER PRIMARY KEY,
  portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
  building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
  valid_from TEXT NOT NULL CHECK(valid_from GLOB '????-??-??'),
  valid_to TEXT CHECK(valid_to IS NULL OR valid_to GLOB '????-??-??'),
  evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref)) > 0),
  CHECK(valid_to IS NULL OR valid_to >= valid_from),
  UNIQUE(portfolio_id, building_id, valid_from)
);
CREATE INDEX IF NOT EXISTS idx_pb_scope
  ON portfolio_buildings(portfolio_id,valid_from,valid_to,building_id);

-- Il numero di documento e il fornitore formano la chiave naturale, nei limiti del sistema contabile.
-- In integrazioni reali prevedere anche identificativo univoco del sistema sorgente.
CREATE TABLE IF NOT EXISTS fm_documents (
  id INTEGER PRIMARY KEY,
  supplier TEXT NOT NULL CHECK(length(trim(supplier)) > 0),
  document_ref TEXT NOT NULL CHECK(length(trim(document_ref)) > 0),
  document_type TEXT NOT NULL CHECK(document_type IN ('INVOICE','CREDIT_NOTE')),
  document_date TEXT NOT NULL CHECK(document_date GLOB '????-??-??'),
  gross_rappen INTEGER NOT NULL,
  currency TEXT NOT NULL DEFAULT 'CHF' CHECK(currency = 'CHF'),
  verification_status TEXT NOT NULL DEFAULT 'PENDING'
    CHECK(verification_status IN ('PENDING','VERIFIED','REJECTED')),
  evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref)) > 0),
  CHECK((document_type='INVOICE' AND gross_rappen >= 0) OR
        (document_type='CREDIT_NOTE' AND gross_rappen <= 0)),
  UNIQUE(supplier,document_ref,document_type)
);

CREATE TABLE IF NOT EXISTS fm_document_lines (
  id INTEGER PRIMARY KEY,
  document_id INTEGER NOT NULL REFERENCES fm_documents(id) ON DELETE RESTRICT,
  line_no INTEGER NOT NULL CHECK(line_no > 0),
  service_code TEXT REFERENCES services(code),
  cost_type TEXT NOT NULL CHECK(cost_type IN ('OPEX','CAPEX','FINANCING','OTHER')),
  gross_rappen INTEGER NOT NULL,
  period_start TEXT NOT NULL CHECK(period_start GLOB '????-??-??'),
  period_end TEXT NOT NULL CHECK(period_end GLOB '????-??-??'),
  chargeability TEXT NOT NULL DEFAULT 'UNVERIFIED'
    CHECK(chargeability IN ('OWNER','RECOVERABLE','UNVERIFIED')),
  CHECK(period_end >= period_start),
  CHECK(cost_type <> 'OPEX' OR service_code IS NOT NULL),
  UNIQUE(document_id,line_no)
);
CREATE INDEX IF NOT EXISTS idx_fm_lines_doc ON fm_document_lines(document_id);

-- Una riga di documento si può ripartire su più edifici e anni.
-- L'anno di competenza deve essere esplicitamente approvato: niente pro-rata implicito.
CREATE TABLE IF NOT EXISTS fm_cost_allocations (
  id INTEGER PRIMARY KEY,
  line_id INTEGER NOT NULL REFERENCES fm_document_lines(id) ON DELETE RESTRICT,
  building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
  fiscal_year INTEGER NOT NULL CHECK(fiscal_year BETWEEN 1900 AND 2200),
  allocated_rappen INTEGER NOT NULL,
  allocation_method TEXT NOT NULL CHECK(length(trim(allocation_method)) > 0),
  approval_status TEXT NOT NULL DEFAULT 'PENDING'
    CHECK(approval_status IN ('PENDING','APPROVED','REJECTED')),
  evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref)) > 0),
  UNIQUE(line_id,building_id,fiscal_year)
);
CREATE INDEX IF NOT EXISTS idx_fm_alloc_year_building
  ON fm_cost_allocations(fiscal_year,building_id,approval_status);

-- Approvazione della COMPLETEZZA della contabilità annuale per immobile.
-- Un esercizio senza spese reali può essere COMPLETE con totale contabile pari a zero.
CREATE TABLE IF NOT EXISTS fm_ledger_coverage (
  portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
  building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
  fiscal_year INTEGER NOT NULL CHECK(fiscal_year BETWEEN 1900 AND 2200),
  coverage_status TEXT NOT NULL CHECK(coverage_status IN ('UNKNOWN','PARTIAL','COMPLETE')),
  gl_opex_total_rappen INTEGER,
  reconciliation_document TEXT,
  verified_at TEXT,
  CHECK(coverage_status <> 'COMPLETE' OR
        (gl_opex_total_rappen IS NOT NULL AND reconciliation_document IS NOT NULL
          AND length(trim(reconciliation_document)) > 0 AND verified_at IS NOT NULL)),
  PRIMARY KEY(portfolio_id,building_id,fiscal_year)
);

CREATE TABLE IF NOT EXISTS building_areas (
  id INTEGER PRIMARY KEY,
  building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
  area_code TEXT NOT NULL CHECK(area_code IN ('SIA416_GF','SIA416_NF','EBF')),
  area_m2 REAL NOT NULL CHECK(area_m2 > 0),
  valid_from TEXT NOT NULL CHECK(valid_from GLOB '????-??-??'),
  valid_to TEXT CHECK(valid_to IS NULL OR valid_to GLOB '????-??-??'),
  verification_status TEXT NOT NULL CHECK(verification_status IN ('PENDING','VERIFIED')),
  source_document TEXT NOT NULL CHECK(length(trim(source_document)) > 0),
  CHECK(valid_to IS NULL OR valid_to >= valid_from)
);
CREATE INDEX IF NOT EXISTS idx_areas_building
  ON building_areas(building_id,area_code,valid_from,valid_to);

-- Distinzione: 'buildings.footprint_m2' dal REA non è una superficie SIA 416 GF.
-- Nota sicurezza: l'ID del portafoglio deve essere validato dal server con ACL,
-- e non fidandosi di un semplice parametro passato dal browser.

-- Viste di riconciliazione globale. Ogni fattura e ogni riga devono quadrare
-- PRIMA di poter essere considerate nei KPI certificati.
CREATE VIEW IF NOT EXISTS vw_fm_document_balance AS
SELECT d.id AS document_id,d.gross_rappen AS header_rappen,
       COALESCE(SUM(l.gross_rappen),0) AS lines_rappen,
       COUNT(l.id) AS line_count
FROM fm_documents d LEFT JOIN fm_document_lines l ON l.document_id=d.id
GROUP BY d.id;

CREATE VIEW IF NOT EXISTS vw_fm_line_balance AS
SELECT l.id AS line_id,l.gross_rappen AS line_rappen,
       COALESCE(SUM(CASE WHEN a.approval_status='APPROVED'
                    THEN a.allocated_rappen ELSE 0 END),0) AS allocated_rappen,
       COUNT(a.id) AS allocation_count
FROM fm_document_lines l LEFT JOIN fm_cost_allocations a ON a.line_id=l.id
GROUP BY l.id;
