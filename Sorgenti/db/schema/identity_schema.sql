
CREATE TABLE IF NOT EXISTS fm_invoice_identity (
  document_id INTEGER PRIMARY KEY REFERENCES fm_documents(id) ON DELETE RESTRICT,
  supplier_key TEXT NOT NULL,
  reference_key TEXT NOT NULL,
  document_type TEXT NOT NULL,
  UNIQUE(supplier_key,reference_key,document_type)
);
CREATE TABLE IF NOT EXISTS fm_invoice_identity_conflicts (
  document_id INTEGER PRIMARY KEY REFERENCES fm_documents(id) ON DELETE RESTRICT,
  conflicting_with INTEGER NOT NULL REFERENCES fm_documents(id) ON DELETE RESTRICT
);
CREATE TABLE IF NOT EXISTS fm_import_scope_log (
  import_id INTEGER PRIMARY KEY REFERENCES fm_import_log(id) ON DELETE RESTRICT,
  portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE RESTRICT,
  actor_user_id INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE RESTRICT,
  evidence_ref TEXT NOT NULL CHECK(length(trim(evidence_ref))>0),
  created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);

