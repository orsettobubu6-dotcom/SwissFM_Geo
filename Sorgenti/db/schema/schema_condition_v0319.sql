-- SwissFM Geo v0.3.19 · completamento del blocco "Stato e investimenti". Additivo, applicato dallo stesso comando --upgrade-condition-copy.

-- Realizzazione di una voce del piano: una sola per voce, mai modificata. Il consuntivo è dichiarato, non calcolato.
CREATE TABLE IF NOT EXISTS fm_investment_completions_v0319 (
 item_id INTEGER PRIMARY KEY REFERENCES fm_investment_items_v0318(id),
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 completed_on TEXT NOT NULL CHECK(completed_on GLOB '????-??-??'),
 actual_rappen INTEGER CHECK(actual_rappen IS NULL OR actual_rappen>=0),
 work_order_id INTEGER REFERENCES fm_work_orders_v030(id),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 actor_id INTEGER NOT NULL REFERENCES fm_users(id),
 at_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE TRIGGER IF NOT EXISTS fm_investment_completions_no_update_v0319 BEFORE UPDATE ON fm_investment_completions_v0319 BEGIN
 SELECT RAISE(ABORT,'completions are append-only'); END;
CREATE TRIGGER IF NOT EXISTS fm_investment_completions_no_delete_v0319 BEFORE DELETE ON fm_investment_completions_v0319 BEGIN
 SELECT RAISE(ABORT,'completions are append-only'); END;
CREATE TRIGGER IF NOT EXISTS fm_investment_completions_scope_v0319 BEFORE INSERT ON fm_investment_completions_v0319 BEGIN
 SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM fm_investment_items_v0318 i WHERE i.id=NEW.item_id AND i.portfolio_id=NEW.portfolio_id AND i.status='APPROVED')
   THEN RAISE(ABORT,'only an approved line of the same portfolio can be completed') END;
END;

-- Saldi del fondo di rinnovamento, ora legati al portafoglio (la vecchia tabella renewals_fund_snapshots li legava solo all'edificio).
-- Un saldo sbagliato non si corregge: si ritira con un evento e se ne registra uno nuovo.
CREATE TABLE IF NOT EXISTS fm_fund_balances_v0319 (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
 as_of TEXT NOT NULL CHECK(as_of GLOB '????-??-??'),
 balance_rappen INTEGER NOT NULL,
 document_ref TEXT NOT NULL CHECK(length(trim(document_ref))>0),
 created_by INTEGER NOT NULL REFERENCES fm_users(id),
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE INDEX IF NOT EXISTS idx_fm_fund_balances_v0319 ON fm_fund_balances_v0319(portfolio_id,building_id,as_of,id);
CREATE TRIGGER IF NOT EXISTS fm_fund_balances_no_update_v0319 BEFORE UPDATE ON fm_fund_balances_v0319 BEGIN
 SELECT RAISE(ABORT,'fund balances are append-only; withdraw and record a new one'); END;
CREATE TRIGGER IF NOT EXISTS fm_fund_balances_no_delete_v0319 BEFORE DELETE ON fm_fund_balances_v0319 BEGIN
 SELECT RAISE(ABORT,'fund balances are append-only'); END;
CREATE TABLE IF NOT EXISTS fm_fund_withdrawals_v0319 (
 balance_id INTEGER PRIMARY KEY REFERENCES fm_fund_balances_v0319(id),
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 reason TEXT NOT NULL CHECK(length(trim(reason))>0),
 evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
 actor_id INTEGER NOT NULL REFERENCES fm_users(id),
 at_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE TRIGGER IF NOT EXISTS fm_fund_withdrawals_no_update_v0319 BEFORE UPDATE ON fm_fund_withdrawals_v0319 BEGIN
 SELECT RAISE(ABORT,'withdrawals are append-only'); END;
CREATE TRIGGER IF NOT EXISTS fm_fund_withdrawals_no_delete_v0319 BEFORE DELETE ON fm_fund_withdrawals_v0319 BEGIN
 SELECT RAISE(ABORT,'withdrawals are append-only'); END;

-- I saldi registrati con la v0.3.18 (di cui si conosce il portafoglio) vengono riportati una sola volta nella nuova tabella.
INSERT INTO fm_fund_balances_v0319(portfolio_id,building_id,as_of,balance_rappen,document_ref,created_by,created_at)
 SELECT l.portfolio_id,f.building_id,f.as_of,f.balance_rappen,f.document_ref,l.created_by,l.created_at
 FROM fm_fund_snapshot_log_v0318 l JOIN renewals_fund_snapshots f ON f.id=l.snapshot_id
 WHERE NOT EXISTS(SELECT 1 FROM fm_fund_balances_v0319 b
   WHERE b.portfolio_id=l.portfolio_id AND b.building_id=f.building_id AND b.as_of=f.as_of AND b.balance_rappen=f.balance_rappen);
