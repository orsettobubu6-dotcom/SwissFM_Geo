
CREATE TABLE IF NOT EXISTS fm_resource_scopes (
  resource_type TEXT NOT NULL CHECK(resource_type IN ('contract','asset','control','area','document','meter')),
  resource_id INTEGER NOT NULL CHECK(resource_id>0),
  portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
  created_by INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE RESTRICT,
  assigned_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
  assignment_evidence TEXT NOT NULL CHECK(length(trim(assignment_evidence))>0),
  PRIMARY KEY(resource_type,resource_id)
);
CREATE INDEX IF NOT EXISTS idx_scope_portfolio ON fm_resource_scopes(portfolio_id,resource_type,resource_id);
CREATE TABLE IF NOT EXISTS fm_document_reviews (
  document_id INTEGER PRIMARY KEY REFERENCES fm_documents(id) ON DELETE RESTRICT,
  portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
  reviewed_by INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE RESTRICT,
  review_evidence TEXT NOT NULL CHECK(length(trim(review_evidence))>0),
  reviewed_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE TABLE IF NOT EXISTS fm_ledger_reviews (
  portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
  building_id INTEGER NOT NULL REFERENCES buildings(id) ON DELETE RESTRICT,
  fiscal_year INTEGER NOT NULL,
  attested_by INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE RESTRICT,
  status TEXT NOT NULL DEFAULT 'INTERNALLY_ATTESTED' CHECK(status='INTERNALLY_ATTESTED'),
  attested_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY(portfolio_id,building_id,fiscal_year)
);

