-- SwissFM Geo v0.3.18 · stato di conservazione, ciclo di vita dei componenti, piano degli investimenti.
-- Additivo: nessuna tabella esistente viene modificata. Ogni riga è una dichiarazione con prova; nulla è stimato dal programma.
-- Scala del voto (1-5): 1 = ottimo/nuovo, 2 = buono, 3 = discreto (usura normale), 4 = scadente (intervento a breve), 5 = critico (fine vita).

CREATE TABLE IF NOT EXISTS fm_condition_assessments_v0318 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
 asset_id INTEGER REFERENCES assets(id) ON DELETE RESTRICT,
 element_code TEXT CHECK(element_code IS NULL OR element_code IN
   ('STRUTTURA','TETTO','FACCIATA','FINESTRE','INTERNI','RISCALDAMENTO','VENTILAZIONE','SANITARI','ELETTRICO','ASCENSORI','ESTERNI')),
 grade INTEGER NOT NULL CHECK(grade BETWEEN 1 AND 5),
 assessed_on TEXT NOT NULL CHECK(assessed_on GLOB '????-??-??'),
 assessor TEXT NOT NULL CHECK(length(trim(assessor))>0),
 note TEXT NOT NULL DEFAULT '',
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 -- A valuation is about one component OR one building element, never both and never neither.
 CHECK((asset_id IS NULL) <> (element_code IS NULL))
);
CREATE INDEX IF NOT EXISTS idx_fm_condition_asset_v0318 ON fm_condition_assessments_v0318(asset_id,assessed_on,id);
CREATE INDEX IF NOT EXISTS idx_fm_condition_building_v0318 ON fm_condition_assessments_v0318(portfolio_id,building_id,element_code,assessed_on,id);
CREATE TRIGGER IF NOT EXISTS fm_condition_no_update_v0318 BEFORE UPDATE ON fm_condition_assessments_v0318 BEGIN
 SELECT RAISE(ABORT,'assessments are append-only; record a new one'); END;
CREATE TRIGGER IF NOT EXISTS fm_condition_no_delete_v0318 BEFORE DELETE ON fm_condition_assessments_v0318 BEGIN
 SELECT RAISE(ABORT,'assessments are append-only'); END;
CREATE TRIGGER IF NOT EXISTS fm_condition_asset_scope_v0318 BEFORE INSERT ON fm_condition_assessments_v0318 WHEN NEW.asset_id IS NOT NULL BEGIN
 SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM assets a WHERE a.id=NEW.asset_id AND a.building_id=NEW.building_id)
   THEN RAISE(ABORT,'component outside the building') END;
END;

-- Stated life-cycle data of a component. The last row is the one in force; earlier rows stay as history.
CREATE TABLE IF NOT EXISTS fm_asset_lifecycle_v0318 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 asset_id INTEGER NOT NULL REFERENCES assets(id) ON DELETE RESTRICT,
 installed_year INTEGER NOT NULL CHECK(installed_year BETWEEN 1800 AND 2200),
 expected_life_years INTEGER NOT NULL CHECK(expected_life_years BETWEEN 1 AND 200),
 replacement_cost_rappen INTEGER CHECK(replacement_cost_rappen IS NULL OR replacement_cost_rappen>=0),
 -- Where the expected life and the cost come from (manufacturer sheet, offer, technical standard…): never a default of the program.
 basis TEXT NOT NULL CHECK(length(trim(basis))>0),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE INDEX IF NOT EXISTS idx_fm_lifecycle_asset_v0318 ON fm_asset_lifecycle_v0318(asset_id,id);
CREATE TRIGGER IF NOT EXISTS fm_lifecycle_no_update_v0318 BEFORE UPDATE ON fm_asset_lifecycle_v0318 BEGIN
 SELECT RAISE(ABORT,'life-cycle data are append-only; record a new row'); END;
CREATE TRIGGER IF NOT EXISTS fm_lifecycle_no_delete_v0318 BEFORE DELETE ON fm_asset_lifecycle_v0318 BEGIN
 SELECT RAISE(ABORT,'life-cycle data are append-only'); END;

-- Multi-year investment plan. A line is proposed by one person and approved by another; a wrong line is withdrawn by an event.
CREATE TABLE IF NOT EXISTS fm_investment_items_v0318 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
 asset_id INTEGER REFERENCES assets(id) ON DELETE RESTRICT,
 title TEXT NOT NULL CHECK(length(trim(title))>0),
 planned_year INTEGER NOT NULL CHECK(planned_year BETWEEN 2000 AND 2200),
 amount_rappen INTEGER NOT NULL CHECK(amount_rappen>0),
 priority TEXT NOT NULL CHECK(priority IN ('NECESSARY','RECOMMENDED','OPTIONAL')),
 reason TEXT NOT NULL DEFAULT '',
 status TEXT NOT NULL DEFAULT 'DRAFT' CHECK(status IN ('DRAFT','APPROVED')),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 approved_by INTEGER REFERENCES fm_users(id),
 approved_at TEXT,
 CHECK(status='DRAFT' OR (approved_by IS NOT NULL AND approved_by<>created_by AND approved_at IS NOT NULL))
);
CREATE INDEX IF NOT EXISTS idx_fm_investment_scope_v0318 ON fm_investment_items_v0318(portfolio_id,planned_year,building_id);
CREATE TRIGGER IF NOT EXISTS fm_investment_no_delete_v0318 BEFORE DELETE ON fm_investment_items_v0318 BEGIN
 SELECT RAISE(ABORT,'investment lines are never deleted; withdraw them'); END;
-- The only change allowed on a line is its approval; amount, year and title are fixed once written.
CREATE TRIGGER IF NOT EXISTS fm_investment_only_approval_v0318 BEFORE UPDATE ON fm_investment_items_v0318
 WHEN NOT (OLD.status='DRAFT' AND NEW.status='APPROVED' AND NEW.amount_rappen=OLD.amount_rappen AND NEW.planned_year=OLD.planned_year
   AND NEW.title=OLD.title AND NEW.building_id=OLD.building_id AND NEW.portfolio_id=OLD.portfolio_id AND NEW.created_by=OLD.created_by
   AND NEW.priority=OLD.priority AND COALESCE(NEW.asset_id,0)=COALESCE(OLD.asset_id,0)) BEGIN
 SELECT RAISE(ABORT,'investment lines are immutable except for approval'); END;
CREATE TABLE IF NOT EXISTS fm_investment_events_v0318 (
 id INTEGER PRIMARY KEY,
 item_id INTEGER NOT NULL REFERENCES fm_investment_items_v0318(id),
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 action TEXT NOT NULL CHECK(action IN ('DRAFT_CREATE','APPROVE','WITHDRAW')),
 actor_id INTEGER NOT NULL REFERENCES fm_users(id),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 at_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE INDEX IF NOT EXISTS idx_fm_investment_events_v0318 ON fm_investment_events_v0318(item_id,action);
CREATE TRIGGER IF NOT EXISTS fm_investment_events_no_update_v0318 BEFORE UPDATE ON fm_investment_events_v0318 BEGIN
 SELECT RAISE(ABORT,'events are append-only'); END;
CREATE TRIGGER IF NOT EXISTS fm_investment_events_no_delete_v0318 BEFORE DELETE ON fm_investment_events_v0318 BEGIN
 SELECT RAISE(ABORT,'events are append-only'); END;

-- Renewal fund: the table renewals_fund_snapshots already exists (schema.sql) and is reused as it is.
-- Who recorded each balance is kept here, without touching the old table.
CREATE TABLE IF NOT EXISTS fm_fund_snapshot_log_v0318 (
 snapshot_id INTEGER PRIMARY KEY REFERENCES renewals_fund_snapshots(id),
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
