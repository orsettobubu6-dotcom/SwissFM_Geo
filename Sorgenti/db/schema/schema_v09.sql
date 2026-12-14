CREATE TABLE IF NOT EXISTS fm_security_events(
 id INTEGER PRIMARY KEY,
 actor_user_id INTEGER REFERENCES fm_users(id) ON DELETE SET NULL,
 event TEXT NOT NULL,
 outcome TEXT NOT NULL,
 recorded_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP
);
CREATE INDEX IF NOT EXISTS idx_security_events_time ON fm_security_events(recorded_at);
