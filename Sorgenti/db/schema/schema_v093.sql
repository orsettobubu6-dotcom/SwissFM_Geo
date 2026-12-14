-- v0.9.3: HTTP write idempotency and bounded replay, all in the same write transaction.
CREATE TABLE IF NOT EXISTS fm_idempotency (
 actor_user_id INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE RESTRICT,
 action TEXT NOT NULL,
 request_key TEXT NOT NULL CHECK(length(request_key) BETWEEN 16 AND 96),
 request_hash TEXT NOT NULL CHECK(length(request_hash)=64),
 response_json TEXT NOT NULL,
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
 PRIMARY KEY(actor_user_id,action,request_key)
);
CREATE INDEX IF NOT EXISTS idx_idempotency_age ON fm_idempotency(created_at);
-- A persisted journal closes the gap between accounting writes and attribution to an account.
CREATE TABLE IF NOT EXISTS fm_journal_actors (
 journal_id INTEGER PRIMARY KEY REFERENCES fm_journal(id) ON DELETE RESTRICT,
 actor_user_id INTEGER REFERENCES fm_users(id) ON DELETE SET NULL,
 source TEXT NOT NULL CHECK(source IN ('HTTP','CLI','DIRECT')),
 recorded_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);

-- Append-only history for the human four-eyes ledger attestation.
CREATE TABLE IF NOT EXISTS fm_ledger_review_events (
 id INTEGER PRIMARY KEY,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id),
 building_id INTEGER NOT NULL REFERENCES buildings(id),
 fiscal_year INTEGER NOT NULL,
 previous_attested_by INTEGER REFERENCES fm_users(id),
 new_attested_by INTEGER NOT NULL REFERENCES fm_users(id),
 action TEXT NOT NULL CHECK(action IN ('FIRST_ATTEST','RE_ATTEST')),
 reason TEXT NOT NULL CHECK(length(trim(reason))>0),
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
