
CREATE TABLE IF NOT EXISTS fm_users (
 id INTEGER PRIMARY KEY,
 username TEXT NOT NULL COLLATE NOCASE UNIQUE,
 password_salt BLOB NOT NULL,
 password_hash BLOB NOT NULL,
 role TEXT NOT NULL CHECK(role IN ('ADMIN','MANAGER','ANALYST')),
 disabled INTEGER NOT NULL DEFAULT 0 CHECK(disabled IN (0,1)),
 display_name TEXT,
 created_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE TABLE IF NOT EXISTS fm_user_portfolios (
 user_id INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE CASCADE,
 portfolio_id INTEGER NOT NULL REFERENCES portfolios(id) ON DELETE CASCADE,
 PRIMARY KEY(user_id,portfolio_id)
);
CREATE TABLE IF NOT EXISTS fm_sessions (
 token_hash TEXT PRIMARY KEY,
 user_id INTEGER NOT NULL REFERENCES fm_users(id) ON DELETE CASCADE,
 csrf_hash TEXT NOT NULL,
 csrf_value TEXT NOT NULL,
 created_unix INTEGER NOT NULL,
 expires_unix INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS idx_fm_sessions_expiration ON fm_sessions(expires_unix);

